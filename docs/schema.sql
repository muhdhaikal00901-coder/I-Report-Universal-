IF OBJECT_ID(N'[__EFMigrationsHistory]') IS NULL
BEGIN
    CREATE TABLE [__EFMigrationsHistory] (
        [MigrationId] nvarchar(150) NOT NULL,
        [ProductVersion] nvarchar(32) NOT NULL,
        CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])
    );
END;
GO

BEGIN TRANSACTION;
GO

CREATE TABLE [CalculatedFields] (
    [Id] int NOT NULL IDENTITY,
    [DatasetKey] nvarchar(150) NOT NULL,
    [Name] nvarchar(150) NOT NULL,
    [Description] nvarchar(300) NOT NULL,
    [ExpressionJson] nvarchar(4000) NOT NULL,
    [Unit] nvarchar(20) NOT NULL,
    [Decimals] int NOT NULL,
    [BlankAsZero] bit NOT NULL,
    [IsActive] bit NOT NULL,
    [CreatedBy] nvarchar(100) NOT NULL,
    [CreatedAtUtc] datetime2 NOT NULL,
    [UpdatedAtUtc] datetime2 NOT NULL,
    CONSTRAINT [PK_CalculatedFields] PRIMARY KEY ([Id])
);
GO

CREATE TABLE [DashboardWidgets] (
    [Id] int NOT NULL IDENTITY,
    [PageKey] nvarchar(100) NOT NULL,
    [PageKeysCsv] nvarchar(1000) NOT NULL,
    [Title] nvarchar(200) NOT NULL,
    [WidgetType] nvarchar(40) NOT NULL,
    [DatasetKey] nvarchar(150) NOT NULL,
    [DatasetKeysCsv] nvarchar(2000) NOT NULL,
    [XField] nvarchar(200) NOT NULL,
    [YFieldsCsv] nvarchar(1000) NOT NULL,
    [Aggregation] nvarchar(30) NOT NULL,
    [ValueFieldsJson] nvarchar(2000) NOT NULL,
    [LegendField] nvarchar(200) NOT NULL,
    [FormulaJson] nvarchar(600) NOT NULL,
    [FilterField] nvarchar(200) NOT NULL,
    [FilterOperator] nvarchar(20) NOT NULL,
    [FilterValue] nvarchar(500) NOT NULL,
    [TopN] int NOT NULL,
    [IsShared] bit NOT NULL,
    [OwnerUserName] nvarchar(100) NOT NULL,
    [Width] int NOT NULL,
    [DisplayOrder] int NOT NULL,
    [CreatedAtUtc] datetime2 NOT NULL,
    [UpdatedAtUtc] datetime2 NOT NULL,
    CONSTRAINT [PK_DashboardWidgets] PRIMARY KEY ([Id])
);
GO

CREATE TABLE [DatabaseConnections] (
    [Id] int NOT NULL IDENTITY,
    [Name] nvarchar(120) NOT NULL,
    [Provider] nvarchar(40) NOT NULL,
    [ProtectedConnectionString] nvarchar(max) NOT NULL,
    [IsActive] bit NOT NULL,
    [CreatedAtUtc] datetime2 NOT NULL,
    [UpdatedAtUtc] datetime2 NOT NULL,
    CONSTRAINT [PK_DatabaseConnections] PRIMARY KEY ([Id])
);
GO

CREATE TABLE [DynamicTables] (
    [Id] int NOT NULL IDENTITY,
    [SheetName] nvarchar(max) NOT NULL,
    [TableName] nvarchar(450) NOT NULL,
    [ColumnsCsv] nvarchar(max) NOT NULL,
    [RowCount] int NOT NULL,
    [ImportedAtUtc] datetime2 NOT NULL,
    CONSTRAINT [PK_DynamicTables] PRIMARY KEY ([Id])
);
GO

CREATE TABLE [GlobalRelations] (
    [Id] int NOT NULL IDENTITY,
    [Name] nvarchar(150) NOT NULL,
    [GlobalTableName] nvarchar(150) NOT NULL,
    [CreatedBy] nvarchar(100) NOT NULL,
    [CreatedAtUtc] datetime2 NOT NULL,
    [UpdatedAtUtc] datetime2 NOT NULL,
    CONSTRAINT [PK_GlobalRelations] PRIMARY KEY ([Id])
);
GO

CREATE TABLE [HelpdeskTickets] (
    [Id] int NOT NULL IDENTITY,
    [TicketSeqNo] int NOT NULL,
    [TrackingId] nvarchar(max) NOT NULL,
    [CreatedDate] nvarchar(max) NOT NULL,
    [UpdatedDate] nvarchar(max) NOT NULL,
    [ResolvedDate] nvarchar(max) NOT NULL,
    [RequesterName] nvarchar(max) NOT NULL,
    [RequesterEmail] nvarchar(max) NOT NULL,
    [Category] nvarchar(max) NOT NULL,
    [Priority] nvarchar(max) NOT NULL,
    [Status] nvarchar(max) NOT NULL,
    [Subject] nvarchar(max) NOT NULL,
    [Message] nvarchar(max) NOT NULL,
    [Owner] nvarchar(max) NOT NULL,
    [TimeWorked] nvarchar(max) NOT NULL,
    [ContactNo] nvarchar(max) NOT NULL,
    [Department] nvarchar(max) NOT NULL,
    [TicketPriorityExt] nvarchar(max) NOT NULL,
    [TicketGroupExt] nvarchar(max) NOT NULL,
    [TicketGroupCategoryExt] nvarchar(max) NOT NULL,
    [TicketGroupCategoryDetail] nvarchar(max) NOT NULL,
    [TicketUrl] nvarchar(max) NOT NULL,
    CONSTRAINT [PK_HelpdeskTickets] PRIMARY KEY ([Id])
);
GO

CREATE TABLE [KpiMaster] (
    [Id] int NOT NULL IDENTITY,
    [KpiId] int NOT NULL,
    [FiscalYear] nvarchar(max) NOT NULL,
    [MainTask] nvarchar(max) NOT NULL,
    [FocusArea] nvarchar(max) NOT NULL,
    [ActionPlan] nvarchar(max) NOT NULL,
    [KpiNameDetailed] nvarchar(max) NOT NULL,
    [TargetDetailed] nvarchar(max) NOT NULL,
    [KpiName] nvarchar(max) NOT NULL,
    [Target] nvarchar(max) NOT NULL,
    [WeightagePct] float NULL,
    [CriticalityPriority] nvarchar(max) NOT NULL,
    [CriticalityGroup] nvarchar(max) NOT NULL,
    [ReasonForWeightage] nvarchar(max) NOT NULL,
    CONSTRAINT [PK_KpiMaster] PRIMARY KEY ([Id])
);
GO

CREATE TABLE [KpiScoreSnapshots] (
    [Id] int NOT NULL IDENTITY,
    [KpiId] int NOT NULL,
    [SnapshotLabel] nvarchar(max) NOT NULL,
    [Mark] float NULL,
    [WeightagePct] float NULL,
    [TotalScore] float NULL,
    CONSTRAINT [PK_KpiScoreSnapshots] PRIMARY KEY ([Id])
);
GO

CREATE TABLE [Logs] (
    [Id] int NOT NULL IDENTITY,
    [TimestampUtc] datetime2 NOT NULL,
    [UserName] nvarchar(max) NOT NULL,
    [Action] nvarchar(max) NOT NULL,
    [Detail] nvarchar(max) NOT NULL,
    [SessionId] nvarchar(100) NOT NULL,
    CONSTRAINT [PK_Logs] PRIMARY KEY ([Id])
);
GO

CREATE TABLE [MisCMonthly] (
    [Id] int NOT NULL IDENTITY,
    [No] int NOT NULL,
    [FY] nvarchar(max) NOT NULL,
    [DataDescription] nvarchar(max) NOT NULL,
    [ReportingMonth] nvarchar(max) NOT NULL,
    [Cumulative] float NULL,
    [Average] float NULL,
    [Column1] float NULL,
    [Column2] float NULL,
    CONSTRAINT [PK_MisCMonthly] PRIMARY KEY ([Id])
);
GO

CREATE TABLE [MisDigitalAdoption] (
    [Id] int NOT NULL IDENTITY,
    [FY] nvarchar(max) NOT NULL,
    [Month] nvarchar(max) NOT NULL,
    [UserId] nvarchar(max) NOT NULL,
    [MessageCount] int NOT NULL,
    CONSTRAINT [PK_MisDigitalAdoption] PRIMARY KEY ([Id])
);
GO

CREATE TABLE [MisGovernance] (
    [Id] int NOT NULL IDENTITY,
    [FY] nvarchar(max) NOT NULL,
    [Category] nvarchar(max) NOT NULL,
    [Owner] nvarchar(max) NOT NULL,
    [TargetValue] float NULL,
    [ActualValue] float NULL,
    [Status] nvarchar(max) NOT NULL,
    CONSTRAINT [PK_MisGovernance] PRIMARY KEY ([Id])
);
GO

CREATE TABLE [MisHighlights] (
    [Id] int NOT NULL IDENTITY,
    [No] int NOT NULL,
    [FY] nvarchar(max) NOT NULL,
    [Group] nvarchar(max) NOT NULL,
    [Highlight] nvarchar(max) NOT NULL,
    [Description] nvarchar(max) NOT NULL,
    [Date] nvarchar(max) NOT NULL,
    [Note] nvarchar(max) NOT NULL,
    [Status] nvarchar(max) NOT NULL,
    CONSTRAINT [PK_MisHighlights] PRIMARY KEY ([Id])
);
GO

CREATE TABLE [MisKaizens] (
    [Id] int NOT NULL IDENTITY,
    [No] int NOT NULL,
    [Date] nvarchar(max) NOT NULL,
    [FY] nvarchar(max) NOT NULL,
    [KaizenNo] nvarchar(max) NOT NULL,
    [Group] nvarchar(max) NOT NULL,
    [Pic] nvarchar(max) NOT NULL,
    [Status] nvarchar(max) NOT NULL,
    [Description] nvarchar(max) NOT NULL,
    [Purpose] nvarchar(max) NOT NULL,
    [SystemEnhancement] nvarchar(max) NOT NULL,
    [Security] nvarchar(max) NOT NULL,
    [FiveS] nvarchar(max) NOT NULL,
    [Safety] nvarchar(max) NOT NULL,
    [Quality] nvarchar(max) NOT NULL,
    [Delivery] nvarchar(max) NOT NULL,
    [Cost] nvarchar(max) NOT NULL,
    [Digital] nvarchar(max) NOT NULL,
    CONSTRAINT [PK_MisKaizens] PRIMARY KEY ([Id])
);
GO

CREATE TABLE [MisKpiWeights] (
    [Id] int NOT NULL IDENTITY,
    [FY] nvarchar(max) NOT NULL,
    [Month] nvarchar(max) NOT NULL,
    [KpiName] nvarchar(max) NOT NULL,
    [Weight] float NOT NULL,
    [RawResult] float NULL,
    [Score] int NULL,
    [HasMajorIncident] bit NOT NULL,
    [RecoveredLate] bit NOT NULL,
    [Evidence] nvarchar(max) NOT NULL,
    CONSTRAINT [PK_MisKpiWeights] PRIMARY KEY ([Id])
);
GO

CREATE TABLE [MisMonthly] (
    [Id] int NOT NULL IDENTITY,
    [Title] int NOT NULL,
    [Group] nvarchar(max) NOT NULL,
    [Category] nvarchar(max) NOT NULL,
    [FY] nvarchar(max) NOT NULL,
    [Date] nvarchar(max) NOT NULL,
    [Column1] nvarchar(max) NOT NULL,
    [Issue] nvarchar(max) NOT NULL,
    [TargetObj] float NULL,
    [NotAchieve] float NULL,
    [Achieve] float NULL,
    [TotalItemMonthly] float NULL,
    [AccumulativeMISMonthly] float NULL,
    [Column2] nvarchar(max) NOT NULL,
    [Rootcause] nvarchar(max) NOT NULL,
    [Impact] nvarchar(max) NOT NULL,
    [Solution] nvarchar(max) NOT NULL,
    CONSTRAINT [PK_MisMonthly] PRIMARY KEY ([Id])
);
GO

CREATE TABLE [MisOpex] (
    [Id] int NOT NULL IDENTITY,
    [FY] nvarchar(max) NOT NULL,
    [Month] nvarchar(max) NOT NULL,
    [CostCategory] nvarchar(max) NOT NULL,
    [BudgetRM] float NULL,
    [ActualRM] float NULL,
    [Controllable] bit NOT NULL,
    CONSTRAINT [PK_MisOpex] PRIMARY KEY ([Id])
);
GO

CREATE TABLE [MisProjects] (
    [Id] int NOT NULL IDENTITY,
    [No] int NOT NULL,
    [FY] nvarchar(max) NOT NULL,
    [Group] nvarchar(max) NOT NULL,
    [Budgetted] nvarchar(max) NOT NULL,
    [Period] nvarchar(max) NOT NULL,
    [Project] nvarchar(max) NOT NULL,
    [DateStart] nvarchar(max) NOT NULL,
    [DateEnd] nvarchar(max) NOT NULL,
    [INT] nvarchar(max) NOT NULL,
    [EXT] nvarchar(max) NOT NULL,
    [CostSaving] nvarchar(max) NOT NULL,
    [Kaizen] nvarchar(max) NOT NULL,
    [PlanPercentage] float NULL,
    [Progress] float NULL,
    [Status] nvarchar(max) NOT NULL,
    [ProgressNote] nvarchar(max) NOT NULL,
    [Currency] nvarchar(max) NOT NULL,
    [Cost] float NULL,
    [Pic] nvarchar(max) NOT NULL,
    [Priority] nvarchar(max) NOT NULL,
    CONSTRAINT [PK_MisProjects] PRIMARY KEY ([Id])
);
GO

CREATE TABLE [MisSafety] (
    [Id] int NOT NULL IDENTITY,
    [FY] nvarchar(max) NOT NULL,
    [Month] nvarchar(max) NOT NULL,
    [Type] nvarchar(max) NOT NULL,
    [Employee] nvarchar(max) NOT NULL,
    [Count] int NOT NULL,
    [Status] nvarchar(max) NOT NULL,
    CONSTRAINT [PK_MisSafety] PRIMARY KEY ([Id])
);
GO

CREATE TABLE [MisScoreCards] (
    [Id] int NOT NULL IDENTITY,
    [No] int NOT NULL,
    [FY] nvarchar(max) NOT NULL,
    [Category] nvarchar(max) NOT NULL,
    [Group] nvarchar(max) NOT NULL,
    [Date] nvarchar(max) NOT NULL,
    [ScorecardIndicator] float NULL,
    [Finding] float NULL,
    [Note] nvarchar(max) NOT NULL,
    CONSTRAINT [PK_MisScoreCards] PRIMARY KEY ([Id])
);
GO

CREATE TABLE [MisSecurities] (
    [Id] int NOT NULL IDENTITY,
    [No] int NOT NULL,
    [FY] nvarchar(max) NOT NULL,
    [Group] nvarchar(max) NOT NULL,
    [Description] nvarchar(max) NOT NULL,
    [Remark] nvarchar(max) NOT NULL,
    [Note] nvarchar(max) NOT NULL,
    [Date] nvarchar(max) NOT NULL,
    [Target] float NULL,
    [MonthlyAchievement] float NULL,
    CONSTRAINT [PK_MisSecurities] PRIMARY KEY ([Id])
);
GO

CREATE TABLE [MisSecurityThreats] (
    [Id] int NOT NULL IDENTITY,
    [No] int NOT NULL,
    [FY] nvarchar(max) NOT NULL,
    [Category] nvarchar(max) NOT NULL,
    [Group] nvarchar(max) NOT NULL,
    [Threat] nvarchar(max) NOT NULL,
    [Date] nvarchar(max) NOT NULL,
    [Point] float NULL,
    [Severity] nvarchar(max) NOT NULL,
    CONSTRAINT [PK_MisSecurityThreats] PRIMARY KEY ([Id])
);
GO

CREATE TABLE [MisStageGates] (
    [Id] int NOT NULL IDENTITY,
    [FY] nvarchar(max) NOT NULL,
    [Gate] nvarchar(max) NOT NULL,
    [Status] nvarchar(max) NOT NULL,
    [DecisionDate] nvarchar(max) NOT NULL,
    [Decision] nvarchar(max) NOT NULL,
    [Approver] nvarchar(max) NOT NULL,
    CONSTRAINT [PK_MisStageGates] PRIMARY KEY ([Id])
);
GO

CREATE TABLE [MisSumKaizens] (
    [Id] int NOT NULL IDENTITY,
    [No] int NOT NULL,
    [FY] nvarchar(max) NOT NULL,
    [Status] nvarchar(max) NOT NULL,
    [Plan] float NULL,
    [Actual] float NULL,
    [Percentage] float NULL,
    CONSTRAINT [PK_MisSumKaizens] PRIMARY KEY ([Id])
);
GO

CREATE TABLE [MisTargets] (
    [Id] int NOT NULL IDENTITY,
    [Target] float NULL,
    [FY] nvarchar(max) NOT NULL,
    [TargetValue] float NULL,
    CONSTRAINT [PK_MisTargets] PRIMARY KEY ([Id])
);
GO

CREATE TABLE [ReportEdits] (
    [Id] int NOT NULL IDENTITY,
    [PageKey] nvarchar(200) NOT NULL,
    [ElementId] nvarchar(400) NOT NULL,
    [PayloadJson] nvarchar(max) NOT NULL,
    [UpdatedUtc] datetime2 NOT NULL,
    [UpdatedBy] nvarchar(100) NOT NULL,
    CONSTRAINT [PK_ReportEdits] PRIMARY KEY ([Id])
);
GO

CREATE TABLE [SavedCharts] (
    [Id] int NOT NULL IDENTITY,
    [PageKey] nvarchar(450) NOT NULL,
    [Title] nvarchar(max) NOT NULL,
    [ChartType] nvarchar(max) NOT NULL,
    [DatasetKey] nvarchar(150) NOT NULL,
    [XField] nvarchar(max) NOT NULL,
    [YFieldsCsv] nvarchar(max) NOT NULL,
    [CreatedBy] nvarchar(max) NOT NULL,
    [CreatedAtUtc] datetime2 NOT NULL,
    CONSTRAINT [PK_SavedCharts] PRIMARY KEY ([Id])
);
GO

CREATE TABLE [SyncRuns] (
    [Id] int NOT NULL IDENTITY,
    [StartedUtc] datetime2 NOT NULL,
    [FinishedUtc] datetime2 NOT NULL,
    [Trigger] nvarchar(20) NOT NULL,
    [RunBy] nvarchar(200) NOT NULL,
    [Success] bit NOT NULL,
    [Skipped] bit NOT NULL,
    [SourceCount] int NOT NULL,
    [RowsImported] int NOT NULL,
    [WarningCount] int NOT NULL,
    [Message] nvarchar(2000) NOT NULL,
    CONSTRAINT [PK_SyncRuns] PRIMARY KEY ([Id])
);
GO

CREATE TABLE [Users] (
    [Id] int NOT NULL IDENTITY,
    [Username] nvarchar(100) NOT NULL,
    [PasswordHash] nvarchar(200) NOT NULL,
    [Role] nvarchar(30) NOT NULL,
    [FullName] nvarchar(200) NOT NULL,
    [CreatedAtUtc] datetime2 NOT NULL,
    CONSTRAINT [PK_Users] PRIMARY KEY ([Id])
);
GO

CREATE TABLE [GlobalRelationEndpoints] (
    [Id] int NOT NULL IDENTITY,
    [GlobalRelationId] int NOT NULL,
    [DatabaseConnectionId] int NOT NULL,
    [Alias] nvarchar(80) NOT NULL,
    [SchemaName] nvarchar(128) NOT NULL,
    [TableName] nvarchar(128) NOT NULL,
    [KeyColumn] nvarchar(128) NOT NULL,
    [DisplayOrder] int NOT NULL,
    CONSTRAINT [PK_GlobalRelationEndpoints] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_GlobalRelationEndpoints_DatabaseConnections_DatabaseConnectionId] FOREIGN KEY ([DatabaseConnectionId]) REFERENCES [DatabaseConnections] ([Id]) ON DELETE CASCADE,
    CONSTRAINT [FK_GlobalRelationEndpoints_GlobalRelations_GlobalRelationId] FOREIGN KEY ([GlobalRelationId]) REFERENCES [GlobalRelations] ([Id]) ON DELETE CASCADE
);
GO

CREATE UNIQUE INDEX [IX_CalculatedFields_DatasetKey_Name] ON [CalculatedFields] ([DatasetKey], [Name]);
GO

CREATE INDEX [IX_DashboardWidgets_PageKey_OwnerUserName_DisplayOrder] ON [DashboardWidgets] ([PageKey], [OwnerUserName], [DisplayOrder]);
GO

CREATE UNIQUE INDEX [IX_DatabaseConnections_Name] ON [DatabaseConnections] ([Name]);
GO

CREATE UNIQUE INDEX [IX_DynamicTables_TableName] ON [DynamicTables] ([TableName]);
GO

CREATE INDEX [IX_GlobalRelationEndpoints_DatabaseConnectionId] ON [GlobalRelationEndpoints] ([DatabaseConnectionId]);
GO

CREATE INDEX [IX_GlobalRelationEndpoints_GlobalRelationId_DisplayOrder] ON [GlobalRelationEndpoints] ([GlobalRelationId], [DisplayOrder]);
GO

CREATE UNIQUE INDEX [IX_GlobalRelations_GlobalTableName] ON [GlobalRelations] ([GlobalTableName]);
GO

CREATE UNIQUE INDEX [IX_GlobalRelations_Name] ON [GlobalRelations] ([Name]);
GO

CREATE INDEX [IX_Logs_TimestampUtc] ON [Logs] ([TimestampUtc]);
GO

CREATE INDEX [IX_SavedCharts_PageKey] ON [SavedCharts] ([PageKey]);
GO

CREATE UNIQUE INDEX [IX_Users_Username] ON [Users] ([Username]);
GO

INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261005042723_InitialCreate', N'8.0.10');
GO

COMMIT;
GO

