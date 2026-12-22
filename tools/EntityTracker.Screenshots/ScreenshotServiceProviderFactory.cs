using EntityTracker.Application.Dependencies;
using EntityTracker.Application.History;
using EntityTracker.Application.Lifecycle;
using EntityTracker.Application.ManualCreation;
using EntityTracker.Application.ManualOverrides;
using EntityTracker.Application.Overview;
using EntityTracker.Application.Persistence;
using EntityTracker.Application.Planning;
using EntityTracker.Application.Projects;
using EntityTracker.Application.Ranking;
using EntityTracker.Application.Tracking;
using EntityTracker.Application.Workflow;
using EntityTracker.Application.GitSync;
using EntityTracker.Application.Snapshots;
using EntityTracker.Infrastructure.Configuration;
using EntityTracker.Infrastructure.Persistence;
using EntityTracker.Infrastructure.GitSync;
using EntityTracker.Infrastructure.Snapshots;
using EntityTracker.Reporting;
using EntityTracker.Wpf;
using EntityTracker.Wpf.Services;
using EntityTracker.Wpf.ViewModels;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EntityTracker.Screenshots;

internal static class ScreenshotServiceProviderFactory
{
    internal static ServiceProvider Create(
        ApplicationDataPaths paths,
        TimeProvider timeProvider,
        ApplicationAppearance appearance = ApplicationAppearance.Light)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(timeProvider);

        ServiceCollection services = new();
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton(paths);
        EntityTrackerSettingsStore settingsStore = new(paths.SettingsPath);
        ApplicationThemeService themeService = new();
        themeService.Apply(appearance);
        services.AddSingleton(settingsStore);
        services.AddSingleton(new EntityTrackerSettings(appearance));
        services.AddSingleton<IApplicationThemeService>(themeService);
        services.AddSingleton(provider => new AppearanceViewModel(
            settingsStore,
            themeService,
            appearance));
        services.AddSingleton(new SqliteDatabase(paths.DatabasePath, timeProvider));
        services.AddSingleton(provider => new SqliteBackupService(
            provider.GetRequiredService<SqliteDatabase>(),
            paths.BackupsDirectory));
        services.AddSingleton<IProjectSyncBackup>(provider => provider.GetRequiredService<SqliteBackupService>());
        services.AddSingleton<IPersistenceInitializer, SqlitePersistenceInitializer>();
        services.AddSingleton<IEntityRepository, SqliteEntityRepository>();
        services.AddSingleton<IEntityAuditReader, SqliteEntityAuditReader>();
        services.AddSingleton<IDependencyRepository, SqliteDependencyRepository>();
        services.AddSingleton<SqliteTrackedStateStore>();
        services.AddSingleton<ITrackedStateStore>(static provider =>
            provider.GetRequiredService<SqliteTrackedStateStore>());
        services.AddSingleton<ITrackerSyncStore>(static provider =>
            provider.GetRequiredService<SqliteTrackedStateStore>());
        services.AddSingleton<IProgressHistoryRepository, SqliteProgressHistoryRepository>();
        services.AddSingleton<IProjectRepository, SqliteProjectRepository>();
        services.AddSingleton<IProjectDeveloperStore, SqliteProjectDeveloperStore>();
        services.AddSingleton<IResponsibilityPeriodRepository, SqliteResponsibilityPeriodRepository>();
        services.AddSingleton<ITrackerRepository, SqliteTrackerRepository>();
        services.AddSingleton<IProjectTrackerStore, SqliteProjectTrackerStore>();
        services.AddSingleton<ISchemaStore, SqliteSchemaStore>();
        services.AddSingleton<ISchemaLinkStore, SqliteSchemaLinkStore>();
        services.AddSingleton<IProjectSnapshotStore, SqliteProjectSnapshotStore>();
        services.AddSingleton<IProjectSnapshotCodec, ProjectSnapshotJsonCodec>();
        services.AddSingleton<IProjectSyncLinkStore>(new JsonProjectSyncLinkStore(
            Path.Combine(paths.RootDirectory, "git-sync-links.v1.json")));
        services.AddSingleton<ILocalGitTransport, SystemGitTransport>();
        services.AddSingleton<IOutboundDeletionApproval, ScreenshotOutboundDeletionApproval>();
        services.AddSingleton<IProjectRepositoryFolderPicker, ScreenshotRepositoryFolderPicker>();
        services.AddSingleton<ProjectGitSyncService>();
        services.AddSingleton(provider => new ProjectAutoSyncService(
            provider.GetRequiredService<IProjectSyncLinkStore>(),
            (projectId, token) => provider.GetRequiredService<ProjectGitSyncService>()
                .SyncNowAsync(projectId, token, mode: ProjectSyncMode.Automatic),
            enabled: false));
        services.AddSingleton(provider => new AutoSyncSettingsViewModel(settingsStore,
            provider.GetRequiredService<ProjectAutoSyncService>(),
            provider.GetRequiredService<EntityTrackerSettings>()));
        // A typical log folder, so the About screenshot shows no temporary path.
        services.AddSingleton(provider => new DiagnosticsSettingsViewModel(
            settingsStore,
            provider.GetRequiredService<EntityTrackerSettings>(),
            new LogLevelSwitch(),
            @"C:\Users\you\AppData\Local\EntityTracker\logs",
            openFolder: static _ => { }));
        services.AddSingleton(provider => new ResponsibilitySearchSettingsViewModel(
            settingsStore,
            provider.GetRequiredService<EntityTrackerSettings>()));
        services.AddSingleton(provider => new DueDateSettingsViewModel(
            settingsStore, provider.GetRequiredService<EntityTrackerSettings>()));
        services.AddSingleton(provider => new NotRelevantSettingsViewModel(
            settingsStore, provider.GetRequiredService<EntityTrackerSettings>()));
        services.AddSingleton(provider => new NotificationAreaSettingsViewModel(
            settingsStore, provider.GetRequiredService<EntityTrackerSettings>()));
        services.AddSingleton(provider => new OverviewExportSettingsViewModel(
            settingsStore, provider.GetRequiredService<EntityTrackerSettings>()));
        services.AddSingleton(provider => new DependencyGraphSettingsViewModel(
            settingsStore, provider.GetRequiredService<EntityTrackerSettings>()));
        services.AddSingleton<NotificationCenter>();
        services.AddSingleton<OverviewExportService>();
        services.AddSingleton<IOverviewExportFilePicker, OverviewExportFilePicker>();
        services.AddSingleton<ProjectRepositoryCardViewModelFactory>();
        services.AddSingleton<ProjectSyncIndicators>();

        services.AddSingleton<IDependencyRankingService, DependencyRanker>();
        services.AddSingleton<EffectiveDependencyResolver>();
        services.AddSingleton<PriorityPlanningService>();
        services.AddSingleton<WorkflowReadinessEvaluator>();
        services.AddSingleton<ProgressSnapshotCalculator>();
        services.AddSingleton<EntityOverviewService>();
        services.AddSingleton<BulkEntityUpdateService>();
        services.AddSingleton<ProgressHistoryInitializer>();
        services.AddSingleton<ProgressDashboardBuilder>();
        services.AddSingleton<AggregateProgressDashboardBuilder>();
        // Local, as in the app: the report view model counts days from the local date, and with UTC
        // the two disagree between local midnight and UTC midnight.
        services.AddSingleton(provider => new ProgressReportingService(
            provider.GetRequiredService<IProgressHistoryRepository>(),
            TimeZoneInfo.Local,
            provider.GetRequiredService<ProgressDashboardBuilder>()));
        services.AddSingleton(provider => new AggregateProgressReportingService(
            provider.GetRequiredService<IProjectRepository>(),
            provider.GetRequiredService<ITrackerRepository>(),
            provider.GetRequiredService<IProgressHistoryRepository>(),
            TimeZoneInfo.Utc,
            provider.GetRequiredService<AggregateProgressDashboardBuilder>(),
            timeProvider));
        services.AddSingleton<ProgressChartPresentationBuilder>();
        services.AddSingleton(provider => new EntityTracker.Reporting.ProjectReports.ProjectReportBuilder(
            provider.GetRequiredService<IProjectRepository>(),
            provider.GetRequiredService<ITrackerRepository>(),
            provider.GetRequiredService<ProgressReportingService>(),
            provider.GetRequiredService<AggregateProgressReportingService>(),
            provider.GetRequiredService<EntityOverviewService>(),
            timeProvider: timeProvider));
        services.AddSingleton<IProjectReportFiles, ScreenshotReportFiles>();
        services.AddSingleton<ProgressChartPngExporter>();
        services.AddSingleton<IProgressChartFilePicker, ScreenshotChartFilePicker>();
        services.AddSingleton<IClipboardService, ScreenshotClipboard>();
        services.AddSingleton<IContextDiscardConfirmation,
            ScreenshotContextDiscardConfirmation>();
        services.AddSingleton<ManualEntityCreationService>();
        services.AddSingleton<EntityDependencyEditorService>();
        services.AddSingleton<EntityLifecycleService>();
        services.AddSingleton<ProjectManagementService>();
        services.AddSingleton<ProjectDeveloperService>();
        services.AddSingleton<LocalProjectIdentityService>();
        services.AddSingleton<LocalProjectIdentitySettingsViewModel>();
        services.AddSingleton<TrackerManagementService>();
        services.AddSingleton<EntityTracker.Application.Schemas.SchemaManagementService>();
        services.AddSingleton<EntityTracker.Application.Schemas.SchemaEditingService>();
        services.AddSingleton<EntityTracker.Application.Schemas.SchemaTrackerService>();
        services.AddSingleton<EntityTracker.Application.Schemas.SchemaConversionService>();
        services.AddSingleton<EntityTracker.Application.Schemas.ISchemaImportFileReader,
            EntityTracker.Infrastructure.Schemas.SchemaImportFileReader>();
        services.AddSingleton<EntityTracker.Application.Schemas.SchemaImportService>();
        services.AddSingleton<ScreenshotSchemaImportFiles>();
        services.AddSingleton<ISchemaImportFilePicker>(static provider =>
            provider.GetRequiredService<ScreenshotSchemaImportFiles>());
        services.AddSingleton<EntityTracker.Application.Schemas.ISchemaExportFileWriter,
            EntityTracker.Infrastructure.Schemas.SchemaExportFileWriter>();
        services.AddSingleton<ISchemaExportFilePicker, ScreenshotSchemaExportFiles>();
        services.AddSingleton<CatalogNameValidationService>();
        services.AddSingleton<PortfolioQueryService>();
        services.AddSingleton<ProjectEntityComparisonQueryService>();
        services.AddSingleton<CatalogPurgeImpactService>();
        services.AddSingleton<TrackerWorkspaceViewModelFactory>();
        services.AddSingleton<DashboardViewModelFactory>();
        services.AddSingleton<CatalogManagementViewModel>();
        services.AddSingleton<ShellViewModel>();

        return services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true
        });
    }
}

/// <summary>Opens no file dialog: returns the file the generator put in place, once.</summary>
internal sealed class ScreenshotSchemaImportFiles : ISchemaImportFilePicker
{
    public string? NextPath { get; set; }

    public string? SelectFile(IReadOnlyList<string> patterns)
    {
        string? path = NextPath;
        NextPath = null;
        return path;
    }
}

/// <summary>Opens no save dialog while screenshots are taken: every export is cancelled.</summary>
internal sealed class ScreenshotSchemaExportFiles : ISchemaExportFilePicker
{
    public string? SelectPath(EntityTracker.Application.Schemas.SchemaExportFormat format, string suggestedFileName) =>
        null;
}

/// <summary>Never opens dialogs or a browser while screenshots are taken.</summary>
internal sealed class ScreenshotReportFiles : IProjectReportFiles
{
    public string? SelectExportPath(string suggestedFileName) => null;

    public void OpenPreview(string html, string fileName)
    {
    }

    public string? SelectChartPath(string suggestedFileName) => null;

    public void CopyChart(byte[] png)
    {
    }
}
