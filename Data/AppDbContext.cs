using Microsoft.EntityFrameworkCore;
using MIS.KPI.Models.Dashboard;
using MIS.KPI.Models.Data;
using MIS.KPI.Models.KPI;
using MIS.KPI.Models.Logging;
using MIS.KPI.Models.MIS;
using MIS.KPI.Models.Relations;
using MIS.KPI.Models.Reports;
using MIS.KPI.Models.Support;
using MIS.KPI.Models.Users;

namespace MIS.KPI.Data;

// EF Core database context = the app's gateway to SQL Server.
// Each DbSet<T> below maps one entity class (Models/*Entity.cs) to one table.
// To add a table: create the entity in Models/, add a DbSet here, and add a matching
// Ensure...Table() script in Program.cs so existing databases get it too.
public sealed class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    // --- Core MIS report tables (filled by the Excel import) ---
    public DbSet<MisMonthlyEntity> MisMonthly => Set<MisMonthlyEntity>();
    public DbSet<MisCMonthlyEntity> MisCMonthly => Set<MisCMonthlyEntity>();
    public DbSet<MisProjectEntity> MisProjects => Set<MisProjectEntity>();
    public DbSet<MisHighlightEntity> MisHighlights => Set<MisHighlightEntity>();
    public DbSet<MisKaizenEntity> MisKaizens => Set<MisKaizenEntity>();
    public DbSet<MisTargetEntity> MisTargets => Set<MisTargetEntity>();
    public DbSet<MisScoreCardEntity> MisScoreCards => Set<MisScoreCardEntity>();
    public DbSet<MisSecurityEntity> MisSecurities => Set<MisSecurityEntity>();
    public DbSet<MisSecurityThreatEntity> MisSecurityThreats => Set<MisSecurityThreatEntity>();
    public DbSet<MisSumKaizenEntity> MisSumKaizens => Set<MisSumKaizenEntity>();

    // --- Tables that feed the live KPI marks (see LiveKpiScoringService) ---
    public DbSet<MisGovernanceEntity> MisGovernance => Set<MisGovernanceEntity>();
    public DbSet<MisSafetyEntity> MisSafety => Set<MisSafetyEntity>();
    public DbSet<MisDigitalAdoptionEntity> MisDigitalAdoption => Set<MisDigitalAdoptionEntity>();
    public DbSet<MisOpexEntity> MisOpex => Set<MisOpexEntity>();
    public DbSet<MisKpiWeightEntity> MisKpiWeights => Set<MisKpiWeightEntity>();
    public DbSet<MisStageGateEntity> MisStageGates => Set<MisStageGateEntity>();

    // main workbook (v1 workbook) additions.
    public DbSet<KpiMasterEntity> KpiMaster => Set<KpiMasterEntity>();
    public DbSet<KpiScoreSnapshotEntity> KpiScoreSnapshots => Set<KpiScoreSnapshotEntity>();
    public DbSet<HelpdeskTicketEntity> HelpdeskTickets => Set<HelpdeskTicketEntity>();

    // --- Catalog of tables created on the fly from unknown Excel sheets, plus UI features ---
    // DynamicTables : registry of Excel_* / Dyn_* tables (DynamicSheetImportService)
    // SavedCharts / DashboardWidgets : user-built charts & widgets
    // Logs : user activity log
    public DbSet<DynamicTableCatalogEntity> DynamicTables => Set<DynamicTableCatalogEntity>();
    public DbSet<SavedChartEntity> SavedCharts => Set<SavedChartEntity>();
    public DbSet<DashboardWidgetEntity> DashboardWidgets => Set<DashboardWidgetEntity>();

    // Formulas built in Data Explorer. Applied by DataCatalogService.ReadAsync,
    // so they reach every chart, table, card and field picker as plain columns.
    public DbSet<CalculatedFieldEntity> CalculatedFields => Set<CalculatedFieldEntity>();
    public DbSet<LogActivityEntity> Logs => Set<LogActivityEntity>();

    // ReportEdits : in-page edits from report-editor.js
    // Users : login accounts
    // DatabaseConnections / GlobalRelations / GlobalRelationEndpoints : cross-database relations
    public DbSet<ReportEditEntity> ReportEdits => Set<ReportEditEntity>();
    public DbSet<User> Users => Set<User>();
    public DbSet<DatabaseConnectionEntity> DatabaseConnections => Set<DatabaseConnectionEntity>();
    public DbSet<GlobalRelationEntity> GlobalRelations => Set<GlobalRelationEntity>();
    public DbSet<GlobalRelationEndpointEntity> GlobalRelationEndpoints => Set<GlobalRelationEndpointEntity>();

    // SyncRuns : one row per SharePoint sync attempt, manual or scheduled.
    // History used to live only in the in-memory SharePointSyncState, so every
    // restart erased it and "how long has the sync been failing" could not be
    // answered. Read by the System health page.
    public DbSet<SyncRunEntity> SyncRuns => Set<SyncRunEntity>();

    // Extra model rules that attributes on the entities do not cover: indexes and relationships.
    // Unique indexes prevent duplicates (usernames, table names, relation names).
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // FY is a short code ("FY26/27"). Left as a plain string it scaffolds as
        // NVARCHAR(MAX), which SQL Server cannot index - and the dashboards
        // filter on it on every page load. EnsureDashboardIndexes in Program.cs
        // narrows the existing columns to match this.
        modelBuilder.Entity<MisMonthlyEntity>().Property(x => x.FY).HasMaxLength(20);
        modelBuilder.Entity<MisCMonthlyEntity>().Property(x => x.FY).HasMaxLength(20);
        modelBuilder.Entity<MisProjectEntity>().Property(x => x.FY).HasMaxLength(20);
        modelBuilder.Entity<MisKaizenEntity>().Property(x => x.FY).HasMaxLength(20);
        modelBuilder.Entity<MisSecurityThreatEntity>().Property(x => x.FY).HasMaxLength(20);
        modelBuilder.Entity<MisHighlightEntity>().Property(x => x.FY).HasMaxLength(20);

        modelBuilder.Entity<User>()
            .HasIndex(x => x.Username)
            .IsUnique();

        modelBuilder.Entity<DynamicTableCatalogEntity>()
            .HasIndex(x => x.TableName)
            .IsUnique();

        modelBuilder.Entity<SavedChartEntity>()
            .HasIndex(x => x.PageKey);

        // Speeds up loading a page's widgets for one owner in display order.
        modelBuilder.Entity<DashboardWidgetEntity>()
            .HasIndex(x => new { x.PageKey, x.OwnerUserName, x.DisplayOrder });

        modelBuilder.Entity<CalculatedFieldEntity>()
            .HasIndex(x => new { x.DatasetKey, x.Name })
            .IsUnique();

        // Index on time so the log page can sort/filter by date quickly.
        modelBuilder.Entity<LogActivityEntity>()
            .HasIndex(x => x.TimestampUtc);

        modelBuilder.Entity<DatabaseConnectionEntity>()
            .HasIndex(x => x.Name)
            .IsUnique();

        // A Global Relation owns many endpoints; deleting the relation deletes its endpoints.
        modelBuilder.Entity<GlobalRelationEntity>()
            .HasIndex(x => x.Name)
            .IsUnique();

        modelBuilder.Entity<GlobalRelationEntity>()
            .HasIndex(x => x.GlobalTableName)
            .IsUnique();

        modelBuilder.Entity<GlobalRelationEndpointEntity>()
            .HasIndex(x => new { x.GlobalRelationId, x.DisplayOrder });

        modelBuilder.Entity<GlobalRelationEntity>()
            .HasMany(x => x.Endpoints)
            .WithOne(x => x.GlobalRelation)
            .HasForeignKey(x => x.GlobalRelationId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
