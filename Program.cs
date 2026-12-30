using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.EntityFrameworkCore;
using MIS.KPI.Data;
using MIS.KPI.Models;
using MIS.KPI.Models.Users;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage;


var builder = WebApplication.CreateBuilder(args);

ConfigureServices(builder.Services, builder.Configuration);

var app = builder.Build();

InitializeDatabase(app);

ConfigurePipeline(app);

app.Run();

static void InitializeDatabase(WebApplication app)
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

    ApplyMigrations(db);

    EnsureUsersTable(db);
    EnsureDashboardWidgetTable(db);
    EnsureDashboardWidgetPageAssignmentColumn(db);
    EnsureDashboardWidgetFieldWellColumns(db);
    EnsureLogActivityTable(db);
    EnsureGlobalRelationTables(db);
    EnsureMisKpiMasterDatabaseTables(db);
    EnsureCalculatedFieldsTable(db);
    EnsureReportEditsTable(db);
    EnsureSavedChartDatasetColumn(db);
    EnsureDashboardIndexes(db);
    EnsureAdminSeeded(db, app.Configuration, app.Logger);

    var workbookCatalog = scope.ServiceProvider.GetRequiredService<WorkbookCatalogService>();
    workbookCatalog.EnsureSchemaAsync().GetAwaiter().GetResult();
    scope.ServiceProvider.GetRequiredService<ImportedRowTracker>().EnsureSchemaAsync().GetAwaiter().GetResult();
}

/// <summary>
/// Two mechanisms build this schema: EF migrations, and the idempotent
/// Ensure*Table() scripts below (plus WorkbookCatalogService.EnsureSchemaAsync).
/// The Ensure scripts are guarded with IF OBJECT_ID(...) IS NULL and can never
/// fail. A migration's CreateTable is not guarded, so it throws "There is
/// already an object named X" the moment a table it owns was created by any
/// other route - which is exactly how the CalculatedFields and FormulaJson
/// incidents happened. This bridges the two: a migration that only creates
/// tables, all of which already exist, is recorded as applied instead of being
/// replayed. Anything that alters existing objects still runs for real.
/// </summary>
static void ApplyMigrations(AppDbContext db)
{
    var creator = db.GetService<IRelationalDatabaseCreator>();

    // Brand-new database: nothing to reconcile, migrations build everything.
    if (!creator.Exists())
    {
        db.Database.Migrate();
        return;
    }

    db.Database.ExecuteSqlRaw(
        """
        IF OBJECT_ID(N'[__EFMigrationsHistory]', N'U') IS NULL
        BEGIN
            CREATE TABLE [__EFMigrationsHistory]
            (
                [MigrationId] NVARCHAR(150) NOT NULL
                    CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY,
                [ProductVersion] NVARCHAR(32) NOT NULL
            );
        END;
        """);

    var assembly = db.GetService<IMigrationsAssembly>();
    var activeProvider = db.GetService<IDatabaseProvider>().Name;
    var productVersion = typeof(DbContext).Assembly.GetName().Version?.ToString(3) ?? "8.0.10";

    foreach (var migrationId in db.Database.GetPendingMigrations().ToList())
    {
        if (!assembly.Migrations.TryGetValue(migrationId, out var migrationType))
            continue;

        var operations = assembly.CreateMigration(migrationType, activeProvider).UpOperations;

        // Only a pure "create these tables" migration can be baselined safely.
        // AddColumn, DropColumn or raw Sql still has genuine work to do.
        var onlyCreates = operations.All(op =>
            op is CreateTableOperation
               or CreateIndexOperation
               or AddPrimaryKeyOperation
               or AddForeignKeyOperation
               or AddUniqueConstraintOperation);

        var createdTables = operations
            .OfType<CreateTableOperation>()
            .Select(x => x.Name)
            .ToList();

        if (!onlyCreates || createdTables.Count == 0)
            continue;

        if (!createdTables.All(name => TableExists(db, name)))
            continue;

        db.Database.ExecuteSqlRaw(
            "INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion]) VALUES ({0}, {1});",
            migrationId,
            productVersion);
    }

    db.Database.Migrate();
}

static bool TableExists(AppDbContext db, string tableName) =>
    db.Database
        .SqlQueryRaw<int>(
            "SELECT CASE WHEN OBJECT_ID(QUOTENAME({0}), N'U') IS NULL THEN 0 ELSE 1 END AS [Value]",
            tableName)
        .Single() == 1;

static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
{
    // Response compression is useful in Production, but it conflicts with
    // ASP.NET Core Browser Link/Browser Refresh script injection during
    // Development (especially when the response is Brotli-compressed).
    // Keep compression registered for Production only.
    services.AddResponseCompression(options =>
    {
        options.EnableForHttps = true;
    });

    // Razor Pages (Pages/) is the UI. The only controllers left are the
    // JSON APIs in Controllers/Api, which the pages' JavaScript calls.
    services.AddControllersWithViews();
    services.AddRazorPages(options =>
    {
        // "/" is Pages/Index.cshtml; keep /Home and /Home/Index working too.
        options.Conventions.AddPageRoute("/Index", "Home");
        options.Conventions.AddPageRoute("/Index", "Home/Index");
    });
    services.AddHttpContextAccessor();
    services.AddDataProtection();

    services.AddDbContext<AppDbContext>(options =>
        options.UseSqlServer(configuration.GetConnectionString("DefaultConnection")));

    services.AddDistributedMemoryCache();
    services.AddSession(options =>
    {
        options.IdleTimeout = TimeSpan.FromHours(8);
        options.Cookie.Name = "MIS.KPI.Session";
        options.Cookie.HttpOnly = true;
        options.Cookie.IsEssential = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    });

    services.AddScoped<UserStore>();

    // Company (Active Directory) sign-in. Registered unconditionally so the
    // sign-in page can ASK whether it is available; the service reports
    // IsEnabled = false off Windows or when it is not configured, and the
    // page then offers local sign-in only.
    services.AddScoped<ActiveDirectoryService>();
    services.AddSingleton<LogService>();

    services.AddScoped<ScoringService>();
    services.AddScoped<WeightedKpiService>();
    services.AddScoped<LiveKpiScoringService>();
    services.AddScoped<ImportedRowTracker>();
    services.AddScoped<DynamicSheetImportService>();
    services.AddScoped<ExcelImportService>();
    services.AddHttpClient(); // used by SharePointSyncService for anonymous "anyone with the link" downloads
    services.AddScoped<SharePointSyncService>();
    services.AddSingleton<SharePointSyncState>();
    services.AddHostedService<SharePointAutoSyncService>();
    services.AddScoped<DataCatalogService>();
    services.AddScoped<CalculatedFieldService>();
    services.AddScoped<WorkbookCatalogService>();
    services.AddScoped<DataLineageService>();
    services.AddScoped<DashboardWidgetService>();
    services.AddScoped<MisDashboardService>();
    services.AddScoped<WorkbookDataPageService>();
    services.AddScoped<GlobalRelationService>();
    services.AddScoped<AutoLinkService>();
}


// Migrate(), not EnsureCreated(). EnsureCreated builds the schema directly
// and never writes to __EFMigrationsHistory, so EF sees a fully populated
// database as having zero migrations applied - which is why adding the
// FormulaJson column meant hand-baselining the history in SQL. Migrate()
// creates the database when absent and applies pending migrations when
// present, so the two mechanisms stop fighting.


// Nothing is auto-imported or seeded here. The dashboards read only what is
// in SQL, so data that has been cleared stays cleared after a restart.

static void ConfigurePipeline(WebApplication app)
{
    if (!app.Environment.IsDevelopment())
    {
        app.UseExceptionHandler("/Error");
        app.UseHsts();

        // Force HTTPS in Production only. In Development this is deliberately
        // off so the app is reachable over plain HTTP as well as HTTPS -
        // otherwise every HTTP request bounces to HTTPS and the HTTP launch
        // profile is unusable, which also trips up anyone whose local dev
        // certificate is not trusted yet.
        app.UseHttpsRedirection();
    }

    app.UseStaticFiles();

    // Do not compress Development responses. Browser Link and Browser Refresh
    // need to modify the response body, which cannot reliably happen after
    // Brotli/Gzip compression. Compression remains enabled for Production.
    if (!app.Environment.IsDevelopment())
    {
        app.UseResponseCompression();
    }

    app.UseRouting();
    app.UseSession();
    app.UseAuthorization();

    // Pages first - they are the whole UI.
    app.MapRazorPages();

    // Remaining conventional route serves only the JSON API controllers
    // (ChartData, SavedChart); ReportEdit routes itself with [Route].
    app.MapControllerRoute(
        name: "api",
        pattern: "{controller}/{action}/{id?}");
}


/// <summary>
/// Adds the Users table to an EXISTING database that predates it (see the
/// same note on EnsureMisKpiMasterDatabaseTables - db.Database.EnsureCreated()
/// only builds schema for a brand-new, empty database, so any installation
/// that already has a database needs this to self-heal on startup).
/// </summary>
static void EnsureUsersTable(AppDbContext db)
{
    db.Database.ExecuteSqlRaw(
        """
        IF OBJECT_ID(N'[Users]', N'U') IS NULL
        BEGIN
            CREATE TABLE [Users]
            (
                [Id] INT IDENTITY(1,1) NOT NULL
                    CONSTRAINT [PK_Users] PRIMARY KEY,
                [Username] NVARCHAR(100) NOT NULL,
                [PasswordHash] NVARCHAR(200) NOT NULL,
                [Role] NVARCHAR(30) NOT NULL,
                [FullName] NVARCHAR(200) NOT NULL,
                [CreatedAtUtc] DATETIME2 NOT NULL
            );

            CREATE UNIQUE INDEX [IX_Users_Username] ON [Users] ([Username]);
        END;
        """);
}

/// <summary>
/// Creates the first administrator from configuration (SeedAdmin:Username and
/// SeedAdmin:Password), only while no administrator exists. No password is
/// kept in source control: when none is configured, nothing is created and
/// the log says which setting is missing.
/// </summary>
static void EnsureAdminSeeded(AppDbContext db, IConfiguration configuration, ILogger logger)
{
    if (db.Users.Any(x => x.Role == Roles.Admin))
        return;

    var username = (configuration["SeedAdmin:Username"] ?? "admin").Trim();
    var password = configuration["SeedAdmin:Password"];

    if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
    {
        logger.LogWarning(
            "No administrator account exists. Set SeedAdmin:Password (user secrets or the "
            + "SeedAdmin__Password environment variable) and restart to create one.");
        return;
    }

    if (db.Users.Any(x => x.Username == username))
    {
        logger.LogWarning(
            "SeedAdmin:Username is already taken by a non-administrator account. "
            + "Choose another username and restart.");
        return;
    }

    db.Users.Add(new User
    {
        Username = username,
        PasswordHash = UserStore.HashPassword(password),
        Role = Roles.Admin,
        FullName = "System Administrator",
        CreatedAtUtc = DateTime.UtcNow
    });

    db.SaveChanges();
}

static void EnsureDashboardWidgetTable(AppDbContext db)
{
    db.Database.ExecuteSqlRaw(
        """
        IF OBJECT_ID(N'[DashboardWidgets]', N'U') IS NULL
        BEGIN
            CREATE TABLE [DashboardWidgets]
            (
                [Id] INT IDENTITY(1,1) NOT NULL
                CONSTRAINT [PK_DashboardWidgets] PRIMARY KEY,
                [PageKey] NVARCHAR(100) NOT NULL,
                [PageKeysCsv] NVARCHAR(1000) NOT NULL,
                [Title] NVARCHAR(200) NOT NULL,
                [WidgetType] NVARCHAR(40) NOT NULL,
                [DatasetKey] NVARCHAR(150) NOT NULL,
                [XField] NVARCHAR(200) NOT NULL,
                [YFieldsCsv] NVARCHAR(1000) NOT NULL,
                [Aggregation] NVARCHAR(30) NOT NULL,
                [FilterField] NVARCHAR(200) NOT NULL,
                [FilterOperator] NVARCHAR(20) NOT NULL,
                [FilterValue] NVARCHAR(500) NOT NULL,
                [TopN] INT NOT NULL,
                [IsShared] BIT NOT NULL,
                [OwnerUserName] NVARCHAR(100) NOT NULL,
                [Width] INT NOT NULL,
                [DisplayOrder] INT NOT NULL,
                [CreatedAtUtc] DATETIME2 NOT NULL,
                [UpdatedAtUtc] DATETIME2 NOT NULL
            );

            CREATE INDEX [IX_DashboardWidgets_PageKey_Owner_DisplayOrder]
                ON [DashboardWidgets]
                ([PageKey], [OwnerUserName], [DisplayOrder]);
        END
        """);
}

static void EnsureDashboardWidgetPageAssignmentColumn(AppDbContext db)
{
    db.Database.ExecuteSqlRaw(
        """
        IF COL_LENGTH(N'[DashboardWidgets]', N'PageKeysCsv') IS NULL
        BEGIN
            ALTER TABLE [DashboardWidgets]
            ADD [PageKeysCsv] NVARCHAR(1000) NOT NULL
                CONSTRAINT [DF_DashboardWidgets_PageKeysCsv]
                DEFAULT N'Dashboard';

            EXEC(N'
                UPDATE [DashboardWidgets]
                SET [PageKeysCsv] =
                    CASE
                        WHEN [PageKey] IS NULL
                             OR LTRIM(RTRIM([PageKey])) = N''''
                        THEN N''Dashboard''
                        ELSE [PageKey]
                    END;');
        END
        """);
}

/// <summary>A saved chart has to remember its dataset, or it cannot be reopened.</summary>
static void EnsureSavedChartDatasetColumn(AppDbContext db)
{
    db.Database.ExecuteSqlRaw(
        """
        IF OBJECT_ID(N'[SavedCharts]', N'U') IS NOT NULL
           AND COL_LENGTH(N'[SavedCharts]', N'DatasetKey') IS NULL
            ALTER TABLE [SavedCharts]
            ADD [DatasetKey] NVARCHAR(150) NOT NULL
                CONSTRAINT [DF_SavedCharts_DatasetKey] DEFAULT N'';
        """);
}

static void EnsureReportEditsTable(AppDbContext db)
{
    // Created explicitly rather than by EnsureCreated, which only builds the
    // schema for a database that does not exist yet - an installation that
    // already has MisKpiDb would otherwise never get this table.
    db.Database.ExecuteSqlRaw(
        """
        IF OBJECT_ID(N'[ReportEdits]', N'U') IS NULL
        BEGIN
            CREATE TABLE [ReportEdits]
            (
                [Id]          INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                [PageKey]     NVARCHAR(200)  NOT NULL,
                [ElementId]   NVARCHAR(400)  NOT NULL,
                [PayloadJson] NVARCHAR(MAX)  NOT NULL,
                [UpdatedUtc]  DATETIME2      NOT NULL,
                [UpdatedBy]   NVARCHAR(100)  NOT NULL CONSTRAINT [DF_ReportEdits_By] DEFAULT N''
            );

            CREATE UNIQUE INDEX [IX_ReportEdits_Page_Element]
                ON [ReportEdits] ([PageKey], [ElementId]);
        END;
        """);
}

/// <summary>
/// Adds the CalculatedFields table - the formulas built in Data Explorer's
/// Formulas tab, applied to every dataset read by DataCatalogService.
///
/// Same reasoning as EnsureReportEditsTable: there is no migration for this
/// table, and EnsureCreated only builds schema for a database that does not
/// exist yet, so an installation that already has a database would never get it.
/// </summary>
static void EnsureCalculatedFieldsTable(AppDbContext db)
{
    db.Database.ExecuteSqlRaw(
        """
        IF OBJECT_ID(N'[CalculatedFields]', N'U') IS NULL
        BEGIN
            CREATE TABLE [CalculatedFields]
            (
                [Id]             INT IDENTITY(1,1) NOT NULL
                CONSTRAINT [PK_CalculatedFields] PRIMARY KEY,
                [DatasetKey]     NVARCHAR(150)  NOT NULL,
                [Name]           NVARCHAR(150)  NOT NULL,
                [Description]    NVARCHAR(300)  NOT NULL CONSTRAINT [DF_CalculatedFields_Desc] DEFAULT N'',
                [ExpressionJson] NVARCHAR(4000) NOT NULL,
                [Unit]           NVARCHAR(20)   NOT NULL CONSTRAINT [DF_CalculatedFields_Unit] DEFAULT N'',
                [Decimals]       INT            NOT NULL CONSTRAINT [DF_CalculatedFields_Dec]  DEFAULT 2,
                [BlankAsZero]    BIT            NOT NULL CONSTRAINT [DF_CalculatedFields_Zero] DEFAULT 0,
                [IsActive]       BIT            NOT NULL CONSTRAINT [DF_CalculatedFields_Act]  DEFAULT 1,
                [CreatedBy]      NVARCHAR(100)  NOT NULL CONSTRAINT [DF_CalculatedFields_By]   DEFAULT N'',
                [CreatedAtUtc]   DATETIME2      NOT NULL,
                [UpdatedAtUtc]   DATETIME2      NOT NULL
            );

            CREATE UNIQUE INDEX [IX_CalculatedFields_Dataset_Name]
                ON [CalculatedFields] ([DatasetKey], [Name]);
        END;
        """);
}

static void EnsureLogActivityTable(AppDbContext db)
{
    db.Database.ExecuteSqlRaw(
        """
        IF OBJECT_ID(N'[Logs]', N'U') IS NOT NULL
        BEGIN
            IF COL_LENGTH(N'[Logs]', N'SessionId') IS NULL
            BEGIN
                ALTER TABLE [Logs]
                ADD [SessionId] NVARCHAR(100) NOT NULL
                    CONSTRAINT [DF_Logs_SessionId] DEFAULT N'';
            END;

            IF NOT EXISTS
            (
                SELECT 1
                FROM sys.indexes
                WHERE name = N'IX_Logs_SessionId'
                  AND object_id = OBJECT_ID(N'[Logs]')
            )
            BEGIN
                CREATE INDEX [IX_Logs_SessionId]
                    ON [Logs] ([SessionId], [TimestampUtc]);
            END;
        END
        """);
}


static void EnsureGlobalRelationTables(AppDbContext db)
{
    db.Database.ExecuteSqlRaw(
        """
        IF OBJECT_ID(N'[DatabaseConnections]', N'U') IS NULL
        BEGIN
            CREATE TABLE [DatabaseConnections]
            (
                [Id] INT IDENTITY(1,1) NOT NULL
                    CONSTRAINT [PK_DatabaseConnections] PRIMARY KEY,
                [Name] NVARCHAR(120) NOT NULL,
                [Provider] NVARCHAR(40) NOT NULL,
                [ProtectedConnectionString] NVARCHAR(MAX) NOT NULL,
                [IsActive] BIT NOT NULL,
                [CreatedAtUtc] DATETIME2 NOT NULL,
                [UpdatedAtUtc] DATETIME2 NOT NULL
            );

            CREATE UNIQUE INDEX [IX_DatabaseConnections_Name]
                ON [DatabaseConnections] ([Name]);
        END;

        IF OBJECT_ID(N'[GlobalRelations]', N'U') IS NULL
        BEGIN
            CREATE TABLE [GlobalRelations]
            (
                [Id] INT IDENTITY(1,1) NOT NULL
                    CONSTRAINT [PK_GlobalRelations] PRIMARY KEY,
                [Name] NVARCHAR(150) NOT NULL,
                [GlobalTableName] NVARCHAR(150) NOT NULL,
                [CreatedBy] NVARCHAR(100) NOT NULL,
                [CreatedAtUtc] DATETIME2 NOT NULL,
                [UpdatedAtUtc] DATETIME2 NOT NULL
            );

            CREATE UNIQUE INDEX [IX_GlobalRelations_Name]
                ON [GlobalRelations] ([Name]);

            CREATE UNIQUE INDEX [IX_GlobalRelations_GlobalTableName]
                ON [GlobalRelations] ([GlobalTableName]);
        END;

        IF OBJECT_ID(N'[GlobalRelationEndpoints]', N'U') IS NULL
        BEGIN
            CREATE TABLE [GlobalRelationEndpoints]
            (
                [Id] INT IDENTITY(1,1) NOT NULL
                    CONSTRAINT [PK_GlobalRelationEndpoints] PRIMARY KEY,
                [GlobalRelationId] INT NOT NULL,
                [DatabaseConnectionId] INT NOT NULL,
                [Alias] NVARCHAR(80) NOT NULL,
                [SchemaName] NVARCHAR(128) NOT NULL,
                [TableName] NVARCHAR(128) NOT NULL,
                [KeyColumn] NVARCHAR(128) NOT NULL,
                [DisplayOrder] INT NOT NULL,
                CONSTRAINT [FK_GlobalRelationEndpoints_GlobalRelations]
                    FOREIGN KEY ([GlobalRelationId])
                    REFERENCES [GlobalRelations]([Id])
                    ON DELETE CASCADE,
                CONSTRAINT [FK_GlobalRelationEndpoints_DatabaseConnections]
                    FOREIGN KEY ([DatabaseConnectionId])
                    REFERENCES [DatabaseConnections]([Id])
            );

            CREATE INDEX [IX_GlobalRelationEndpoints_Relation_Order]
                ON [GlobalRelationEndpoints] ([GlobalRelationId], [DisplayOrder]);
        END;
        """);
}

/// <summary>
/// Adds the tables introduced for the main workbook workbook
/// (dim_kpi_master, fact_kpi_score_snapshot, fact_helpdesk_ticket) to an
/// EXISTING database that was created before these tables existed.
/// db.Database.EnsureCreated() only builds the schema on a brand-new,
/// empty database - it does nothing once a database already exists - so
/// this runs on every startup and self-heals any database that predates
/// these tables, without ever touching existing data.
/// </summary>
static void EnsureMisKpiMasterDatabaseTables(AppDbContext db)
{
    db.Database.ExecuteSqlRaw(
        """
        IF OBJECT_ID(N'[KpiMaster]', N'U') IS NULL
        BEGIN
            CREATE TABLE [KpiMaster]
            (
                [Id] INT IDENTITY(1,1) NOT NULL
                    CONSTRAINT [PK_KpiMaster] PRIMARY KEY,
                [KpiId] INT NOT NULL,
                [FiscalYear] NVARCHAR(MAX) NOT NULL DEFAULT N'',
                [MainTask] NVARCHAR(MAX) NOT NULL DEFAULT N'',
                [FocusArea] NVARCHAR(MAX) NOT NULL DEFAULT N'',
                [ActionPlan] NVARCHAR(MAX) NOT NULL DEFAULT N'',
                [KpiNameDetailed] NVARCHAR(MAX) NOT NULL DEFAULT N'',
                [TargetDetailed] NVARCHAR(MAX) NOT NULL DEFAULT N'',
                [KpiName] NVARCHAR(MAX) NOT NULL DEFAULT N'',
                [Target] NVARCHAR(MAX) NOT NULL DEFAULT N'',
                [WeightagePct] FLOAT NULL,
                [CriticalityPriority] NVARCHAR(MAX) NOT NULL DEFAULT N'',
                [CriticalityGroup] NVARCHAR(MAX) NOT NULL DEFAULT N'',
                [ReasonForWeightage] NVARCHAR(MAX) NOT NULL DEFAULT N''
            );
        END;

        IF OBJECT_ID(N'[KpiScoreSnapshots]', N'U') IS NULL
        BEGIN
            CREATE TABLE [KpiScoreSnapshots]
            (
                [Id] INT IDENTITY(1,1) NOT NULL
                    CONSTRAINT [PK_KpiScoreSnapshots] PRIMARY KEY,
                [KpiId] INT NOT NULL,
                [SnapshotLabel] NVARCHAR(MAX) NOT NULL DEFAULT N'',
                [Mark] FLOAT NULL,
                [WeightagePct] FLOAT NULL,
                [TotalScore] FLOAT NULL
            );
        END;

        IF OBJECT_ID(N'[HelpdeskTickets]', N'U') IS NULL
        BEGIN
            CREATE TABLE [HelpdeskTickets]
            (
                [Id] INT IDENTITY(1,1) NOT NULL
                    CONSTRAINT [PK_HelpdeskTickets] PRIMARY KEY,
                [TicketSeqNo] INT NOT NULL,
                [TrackingId] NVARCHAR(MAX) NOT NULL DEFAULT N'',
                [CreatedDate] NVARCHAR(MAX) NOT NULL DEFAULT N'',
                [UpdatedDate] NVARCHAR(MAX) NOT NULL DEFAULT N'',
                [ResolvedDate] NVARCHAR(MAX) NOT NULL DEFAULT N'',
                [RequesterName] NVARCHAR(MAX) NOT NULL DEFAULT N'',
                [RequesterEmail] NVARCHAR(MAX) NOT NULL DEFAULT N'',
                [Category] NVARCHAR(MAX) NOT NULL DEFAULT N'',
                [Priority] NVARCHAR(MAX) NOT NULL DEFAULT N'',
                [Status] NVARCHAR(MAX) NOT NULL DEFAULT N'',
                [Subject] NVARCHAR(MAX) NOT NULL DEFAULT N'',
                [Message] NVARCHAR(MAX) NOT NULL DEFAULT N'',
                [Owner] NVARCHAR(MAX) NOT NULL DEFAULT N'',
                [TimeWorked] NVARCHAR(MAX) NOT NULL DEFAULT N'',
                [ContactNo] NVARCHAR(MAX) NOT NULL DEFAULT N'',
                [Department] NVARCHAR(MAX) NOT NULL DEFAULT N'',
                [TicketPriorityExt] NVARCHAR(MAX) NOT NULL DEFAULT N'',
                [TicketGroupExt] NVARCHAR(MAX) NOT NULL DEFAULT N'',
                [TicketGroupCategoryExt] NVARCHAR(MAX) NOT NULL DEFAULT N'',
                [TicketGroupCategoryDetail] NVARCHAR(MAX) NOT NULL DEFAULT N'',
                [TicketUrl] NVARCHAR(MAX) NOT NULL DEFAULT N''
            );
        END;
        """);
}

/// <summary>
/// Adds the Values-well and Legend columns to an EXISTING DashboardWidgets
/// table. Both are optional: a widget with neither falls back to YFieldsCsv
/// plus the single Aggregation, which is exactly how it behaved before.
/// </summary>
static void EnsureDashboardWidgetFieldWellColumns(AppDbContext db)
{
    db.Database.ExecuteSqlRaw(
        """
        IF COL_LENGTH(N'[DashboardWidgets]', N'ValueFieldsJson') IS NULL
        BEGIN
            ALTER TABLE [DashboardWidgets]
            ADD [ValueFieldsJson] NVARCHAR(2000) NOT NULL
                CONSTRAINT [DF_DashboardWidgets_ValueFieldsJson] DEFAULT N'';
        END;

        IF COL_LENGTH(N'[DashboardWidgets]', N'LegendField') IS NULL
        BEGIN
            ALTER TABLE [DashboardWidgets]
            ADD [LegendField] NVARCHAR(200) NOT NULL
                CONSTRAINT [DF_DashboardWidgets_LegendField] DEFAULT N'';
        END;
        """);
}

/// <summary>
/// Indexes for the columns the dashboards filter by. Without them SQL Server
/// scans each table end to end on every page load.
///
/// The FY columns were scaffolded as NVARCHAR(MAX) because the entities declare
/// a plain string, and SQL Server refuses to index a MAX column at all - the
/// first version of this helper threw "Column 'FY' ... is of a type that is
/// invalid for use as a key column in an index" and took the app down on
/// startup. So each column is narrowed to NVARCHAR(20) first; a fiscal year is
/// "FY26/27", seven characters.
///
/// Every step is guarded three ways - the column exists, it is still MAX, and
/// no row would be truncated - so this can run on any database, repeatedly,
/// and never throw. A column that fails a guard is simply left alone and its
/// index skipped.
///
/// AppDbContext declares HasMaxLength(20) for the same columns, so the EF model
/// and the database agree and the next scaffolded migration does not try to
/// widen them back to MAX.
/// </summary>
static void EnsureDashboardIndexes(AppDbContext db)
{
    // Step 1: narrow the FY columns. Separate from the CREATE INDEX batch
    // below so the indexes are never compiled against a column being altered
    // in the same statement.
    foreach (var table in new[]
             {
                 "MisMonthly", "MisCMonthly", "MisProjects",
                 "MisKaizens", "MisSecurityThreats", "MisHighlights"
             })
    {
        db.Database.ExecuteSqlRaw($"""
            IF COL_LENGTH(N'[{table}]', N'FY') IS NOT NULL
               AND EXISTS (SELECT 1 FROM sys.columns
                           WHERE object_id = OBJECT_ID(N'[{table}]')
                             AND name = N'FY'
                             AND max_length = -1)
               AND NOT EXISTS (SELECT 1 FROM [{table}] WHERE LEN([FY]) > 20)
            BEGIN
                ALTER TABLE [{table}] ALTER COLUMN [FY] NVARCHAR(20) NOT NULL;
            END;
            """);
    }

    // Step 2: the indexes. The max_length check means a column that could not
    // be narrowed above (because a row is too long) is skipped rather than
    // throwing.
    foreach (var (table, index, columns) in new[]
             {
                 ("MisMonthly",         "IX_MisMonthly_FY",         "[FY]"),
                 ("MisCMonthly",        "IX_MisCMonthly_FY",        "[FY]"),
                 ("MisProjects",        "IX_MisProjects_FY",        "[FY]"),
                 ("MisKaizens",         "IX_MisKaizens_FY",         "[FY]"),
                 ("MisSecurityThreats", "IX_MisSecurityThreats_FY", "[FY]"),
                 ("MisHighlights",      "IX_MisHighlights_FY_No",   "[FY], [No] DESC")
             })
    {
        db.Database.ExecuteSqlRaw($"""
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'{index}')
               AND EXISTS (SELECT 1 FROM sys.columns
                           WHERE object_id = OBJECT_ID(N'[{table}]')
                             AND name = N'FY'
                             AND max_length <> -1)
            BEGIN
                CREATE INDEX [{index}] ON [{table}] ({columns});
            END;
            """);
    }

    // KpiId is an int, so it needs no narrowing.
    db.Database.ExecuteSqlRaw(
        """
        IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_KpiScoreSnapshots_KpiId')
            CREATE INDEX [IX_KpiScoreSnapshots_KpiId] ON [KpiScoreSnapshots] ([KpiId]);
        """);
}
