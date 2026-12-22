using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;

using EntityTracker.Application.Diagnostics;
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
using EntityTracker.Domain;
using EntityTracker.Infrastructure.Configuration;
using EntityTracker.Infrastructure.Persistence;
using EntityTracker.Infrastructure.GitSync;
using EntityTracker.Reporting;
using EntityTracker.Wpf.Services;
using EntityTracker.Wpf.ViewModels;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace EntityTracker.Wpf;

public partial class App : System.Windows.Application
{
    private ServiceProvider? _serviceProvider;
    private ILogger<App>? _logger;
    // Logs crashes even before the service provider exists.
    private ILogger? _crashLogger;
    private IApplicationThemeService? _themeService;
    private SingleInstanceCoordinator? _singleInstance;
    private SyncPowerWatcher? _powerWatcher;
    private NotificationAreaIcon? _notificationArea;
    private WindowsNotifications? _windowsNotifications;

    /// <summary>How long closing the app waits for a running sync before stopping it.</summary>
    private static readonly TimeSpan ExitSyncWait = TimeSpan.FromSeconds(3);

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        ApplicationDataPathResolver dataPathResolver = new();
        ApplicationDataPaths dataPaths = dataPathResolver.ResolvePaths();
        _singleInstance = new SingleInstanceCoordinator(dataPaths.RootDirectory);
        if (!_singleInstance.TryBecomePrimary(() =>
            Dispatcher.BeginInvoke(() => (MainWindow as MainWindow)?.ShowFromNotificationArea())))
        {
            Shutdown();
            return;
        }
        LogLevelSwitch logLevel = new();
        RollingFileLoggerProvider fileLoggerProvider = new(dataPaths.LogsDirectory, levelSwitch: logLevel);
        ILogger bootstrapLogger = fileLoggerProvider.CreateLogger("EntityTracker.Startup");
        _crashLogger = bootstrapLogger;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        EntityTrackerSettingsStore settingsStore = new(dataPaths.SettingsPath);

        try
        {
            SettingsLoadResult settings = await settingsStore.LoadAsync();
            ApplicationThemeService themeService = new();
            themeService.Apply(settings.Settings.Appearance);
            _themeService = themeService;
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            logLevel.MinimumLevel = LoggingLevels.Resolve(settings.Settings.DetailedLogging, LoggingLevels.ReadOverride());
            bootstrapLogger.LogInformation(
                "Starting EntityTracker {Version} on {OperatingSystem}, {Runtime}; data folder {DataFolder}; {Logging}.",
                typeof(App).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown",
                RuntimeInformation.OSDescription, RuntimeInformation.FrameworkDescription,
                dataPaths.RootDirectory,
                LoggingLevels.Describe(settings.Settings.DetailedLogging, LoggingLevels.ReadOverride()));
            if (dataPaths.IsTestDataFolder)
                bootstrapLogger.LogWarning("The data folder is set by {Variable}, so this instance runs on test data.",
                    ApplicationDataPathResolver.OverrideVariable);
            _ = LogGitVersionAsync(bootstrapLogger);

            ServiceCollection services = new();
            services.AddLogging(builder =>
            {
                builder.ClearProviders();
                builder.AddProvider(fileLoggerProvider);
                // The provider filters by the level switch, so detailed logging can change while running.
                builder.SetMinimumLevel(LogLevel.Trace);
            });
            services.AddSingleton(logLevel);
            services.AddSingleton(fileLoggerProvider);
            services.AddSingleton(dataPathResolver);
            services.AddSingleton(dataPaths);
            services.AddSingleton(settingsStore);
            services.AddSingleton(settings.Settings);
            services.AddSingleton<IApplicationThemeService>(themeService);
            services.AddSingleton(provider => new AppearanceViewModel(
                settingsStore,
                themeService,
                settings.Settings.Appearance,
                provider.GetRequiredService<ILogger<AppearanceViewModel>>(),
                provider.GetRequiredService<NotificationCenter>()));
            ConfigurePersistence(services, dataPaths);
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
            services.AddSingleton(serviceProvider => new ProgressReportingService(
                serviceProvider.GetRequiredService<IProgressHistoryRepository>(),
                TimeZoneInfo.Local,
                serviceProvider.GetRequiredService<ProgressDashboardBuilder>()));
            services.AddSingleton(serviceProvider => new AggregateProgressReportingService(
                serviceProvider.GetRequiredService<IProjectRepository>(),
                serviceProvider.GetRequiredService<ITrackerRepository>(),
                serviceProvider.GetRequiredService<IProgressHistoryRepository>(),
                TimeZoneInfo.Local,
                serviceProvider.GetRequiredService<AggregateProgressDashboardBuilder>()));
            services.AddSingleton<ProgressChartPresentationBuilder>();
            // Project reports use the built-in sections; a new section provider is added to
            // ProjectReportBuilder.DefaultProviders.
            services.AddSingleton(serviceProvider => new EntityTracker.Reporting.ProjectReports.ProjectReportBuilder(
                serviceProvider.GetRequiredService<IProjectRepository>(),
                serviceProvider.GetRequiredService<ITrackerRepository>(),
                serviceProvider.GetRequiredService<ProgressReportingService>(),
                serviceProvider.GetRequiredService<AggregateProgressReportingService>(),
                serviceProvider.GetRequiredService<EntityOverviewService>()));
            services.AddSingleton<IProjectReportFiles, ProjectReportFiles>();
            services.AddSingleton<ProgressChartPngExporter>();
            services.AddSingleton<IProgressChartFilePicker, ProgressChartFilePicker>();
            services.AddSingleton<IOverviewExportFilePicker, OverviewExportFilePicker>();
            services.AddSingleton<OverviewExportService>();
            services.AddSingleton<IClipboardService, WpfClipboardService>();
            services.AddSingleton<IContextDiscardConfirmation, WpfContextDiscardConfirmation>();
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
            services.AddSingleton<EntityTracker.Application.Schemas.ISchemaImportFileReader,
                EntityTracker.Infrastructure.Schemas.SchemaImportFileReader>();
            services.AddSingleton<EntityTracker.Application.Schemas.SchemaImportService>();
            services.AddSingleton<ISchemaImportFilePicker, SchemaImportFilePicker>();
            services.AddSingleton<EntityTracker.Application.Schemas.ISchemaExportFileWriter,
                EntityTracker.Infrastructure.Schemas.SchemaExportFileWriter>();
            services.AddSingleton<ISchemaExportFilePicker, SchemaExportFilePicker>();
            services.AddSingleton<EntityTracker.Application.Schemas.SchemaConversionService>();
            services.AddSingleton<CatalogNameValidationService>();
            services.AddSingleton<PortfolioQueryService>();
            services.AddSingleton<ProjectEntityComparisonQueryService>();
            services.AddSingleton<CatalogPurgeImpactService>();
            services.AddSingleton<TrackerWorkspaceViewModelFactory>();
            services.AddSingleton<DashboardViewModelFactory>();
            services.AddSingleton<IProjectSyncLinkStore>(provider => new JsonProjectSyncLinkStore(
                System.IO.Path.Combine(dataPaths.RootDirectory, "git-sync-links.v1.json"),
                provider.GetRequiredService<ILogger<JsonProjectSyncLinkStore>>()));
            services.AddSingleton<ILocalGitTransport>(provider => new SystemGitTransport(
                provider.GetRequiredService<ILogger<SystemGitTransport>>(),
                System.IO.Path.Combine(dataPaths.RootDirectory, "sync-recovery")));
            services.AddSingleton<InAppDialogs>();
            services.AddSingleton<IOutboundDeletionApproval, WpfOutboundDeletionApproval>();
            services.AddSingleton<IProjectMergeReview, WpfProjectMergeReview>();
            services.AddSingleton<WpfProjectUnsavedEditsGate>();
            services.AddSingleton<IProjectUnsavedEditsGate>(provider =>
                provider.GetRequiredService<WpfProjectUnsavedEditsGate>());
            services.AddSingleton<IProjectRepositoryFolderPicker, ProjectRepositoryFolderPicker>();
            services.AddSingleton<AppUpdateService>();
            services.AddSingleton<IProjectSyncVersionGate>(provider =>
                provider.GetRequiredService<AppUpdateService>());
            services.AddSingleton<ProjectGitSyncService>();
            services.AddSingleton(provider => new ProjectAutoSyncService(
                provider.GetRequiredService<IProjectSyncLinkStore>(),
                (projectId, token) => provider.GetRequiredService<ProjectGitSyncService>()
                    .SyncNowAsync(projectId, token, mode: ProjectSyncMode.Automatic),
                settings.Settings.AutoSyncEnabled,
                settings.Settings.AutoSyncIntervalMinutes,
                provider.GetRequiredService<IProjectUnsavedEditsGate>(),
                logger: provider.GetRequiredService<ILogger<ProjectAutoSyncService>>()));
            services.AddSingleton(provider => new AutoSyncSettingsViewModel(
                settingsStore, provider.GetRequiredService<ProjectAutoSyncService>(),
                settings.Settings, provider.GetRequiredService<NotificationCenter>()));
            services.AddSingleton(provider => new DiagnosticsSettingsViewModel(
                settingsStore, settings.Settings, logLevel, dataPaths.LogsDirectory,
                provider.GetRequiredService<ILogger<DiagnosticsSettingsViewModel>>(),
                provider.GetRequiredService<NotificationCenter>(),
                levelOverride: LoggingLevels.ReadOverride(),
                testDataFolder: dataPaths.IsTestDataFolder ? dataPaths.RootDirectory : null));
            services.AddSingleton(provider => new ResponsibilitySearchSettingsViewModel(
                settingsStore, settings.Settings, provider.GetRequiredService<NotificationCenter>()));
            services.AddSingleton(provider => new DueDateSettingsViewModel(
                settingsStore, settings.Settings, provider.GetRequiredService<NotificationCenter>()));
            services.AddSingleton(provider => new NotRelevantSettingsViewModel(
                settingsStore, settings.Settings, provider.GetRequiredService<NotificationCenter>()));
            services.AddSingleton(provider => new NotificationAreaSettingsViewModel(
                settingsStore, settings.Settings, provider.GetRequiredService<NotificationCenter>()));
            services.AddSingleton(provider => new OverviewExportSettingsViewModel(
                settingsStore, settings.Settings, provider.GetRequiredService<NotificationCenter>()));
            services.AddSingleton(provider => new DependencyGraphSettingsViewModel(
                settingsStore, settings.Settings, provider.GetRequiredService<NotificationCenter>()));
            // Leaving notices stay until the window has slid them out and closed their space.
            services.AddSingleton(new NotificationCenter(exitDuration: EntityTracker.Wpf.MainWindow.NotificationExitDuration));
            services.AddSingleton<ProjectRepositoryCardViewModelFactory>();
            services.AddSingleton<ProjectSyncIndicators>();
            services.AddSingleton<CatalogManagementViewModel>();
            services.AddSingleton<ShellViewModel>();

            _serviceProvider = services.BuildServiceProvider(new ServiceProviderOptions
            {
                ValidateOnBuild = true,
                ValidateScopes = true
            });

            AppLogging.Factory = _serviceProvider.GetRequiredService<ILoggerFactory>();
            _logger = _serviceProvider.GetRequiredService<ILogger<App>>();
            _crashLogger = _logger;
            DispatcherUnhandledException += OnDispatcherUnhandledException;

            IPersistenceInitializer persistenceInitializer =
                _serviceProvider.GetRequiredService<IPersistenceInitializer>();
            PersistenceInitializationResult initialization =
                await persistenceInitializer.InitializeAsync();
            string[] startupWarnings = settings.Warnings
                .Concat(initialization.Warnings)
                .ToArray();
            foreach (string warning in startupWarnings)
            {
                _logger.LogWarning("Startup warning: {Warning}", warning);
            }

            // Every sync icon (header, Portfolio, Project dashboard) finds the Projects' states here.
            Resources[ProjectSyncIndicators.ResourceKey] = _serviceProvider.GetRequiredService<ProjectSyncIndicators>();
            ShellViewModel shellViewModel =
                _serviceProvider.GetRequiredService<ShellViewModel>();
            MainWindow mainWindow = new(shellViewModel,
                _serviceProvider.GetRequiredService<AppUpdateService>());
            mainWindow.Title = dataPaths.WindowTitle;
            MainWindow = mainWindow;
            mainWindow.Show();
            _powerWatcher = new SyncPowerWatcher(_serviceProvider.GetRequiredService<ProjectAutoSyncService>(),
                _serviceProvider.GetRequiredService<ILogger<SyncPowerWatcher>>());
            _powerWatcher.Attach();
            AttachNotificationArea(mainWindow, shellViewModel, themeService, dataPaths);

            if (startupWarnings.Length > 0)
            {
                MessageBox.Show(
                    mainWindow,
                    string.Join(Environment.NewLine + Environment.NewLine, startupWarnings),
                    "EntityTracker startup warning",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }

            _logger.LogInformation("EntityTracker started successfully.");
        }
        catch (Exception exception)
        {
            bootstrapLogger.LogCritical(exception, "EntityTracker startup failed.");
            MessageBox.Show(
                $"EntityTracker could not start.{Environment.NewLine}{Environment.NewLine}" +
                exception.Message,
                "EntityTracker startup failed",
                MessageBoxButton.OK,
                MessageBoxImage.Error);

            _serviceProvider?.Dispose();
            _serviceProvider = null;
            Shutdown(-1);
        }
    }

    /// <summary>
    /// Puts EntityTracker's icon in the notification area while Settings › General asks for it, so closing the
    /// window hides it there and automatic sync goes on. Turning the setting on or off adds or removes the icon.
    /// </summary>
    private void AttachNotificationArea(MainWindow window, ShellViewModel shell,
        ApplicationThemeService themeService, ApplicationDataPaths dataPaths)
    {
        if (shell.NotificationArea is not { } setting) return;
        System.Windows.Forms.Integration.WindowsFormsHost.EnableWindowsFormsInterop();
        NotificationAreaActions actions = new(
            Open: window.ShowFromNotificationArea,
            SyncNow: shell.SyncAllProjectsNowAsync,
            OpenProjectDashboard: () => OpenPageAsync(window, shell, ShellDestination.ProjectDashboard),
            OpenOverview: () => OpenPageAsync(window, shell, ShellDestination.Overview),
            OpenSettings: () => OpenPageAsync(window, shell, ShellDestination.Settings),
            OpenHelp: () => OpenPageAsync(window, shell, ShellDestination.Help),
            CheckForUpdates: window.CheckForUpdatesFromNotificationAreaAsync,
            InstallUpdate: window.InstallUpdateFromNotificationAreaAsync,
            OpenDataFolder: () => OpenFolder(dataPaths.RootDirectory, "data"),
            OpenLogFolder: () => OpenFolder(dataPaths.LogsDirectory, "log"),
            Exit: window.ExitFromNotificationArea);
        NotificationAreaIcon icon = new(() => new NotificationAreaStatus(
                window.Title,
                shell.HasActiveProjectSync,
                shell.LastProjectSyncUtc,
                window.PendingUpdateVersion,
                shell.SelectedProject is not null,
                shell.SelectedTracker is not null),
            actions, themeService.IsDark)
        {
            IsVisible = setting.IsEnabled
        };
        _notificationArea = icon;
        window.NotificationAreaIcon = icon;
        // The notification's button installs an optional update; a required one shows its screen in the window.
        _windowsNotifications = new WindowsNotifications(window.ShowFromNotificationArea,
            () => _ = window.InstallUpdateFromNotificationAreaAsync());
        window.WindowsNotifications = _windowsNotifications;
        themeService.Applied += (_, _) => icon.ApplyTheme(themeService.IsDark);
        setting.Changed += (_, enabled) =>
        {
            icon.IsVisible = enabled;
            // Without the icon a hidden window could not be opened again.
            if (!enabled && !window.IsVisible) window.ShowFromNotificationArea();
        };
    }

    private static async Task OpenPageAsync(MainWindow window, ShellViewModel shell, ShellDestination destination)
    {
        window.ShowFromNotificationArea();
        if (!shell.IsModalOpen && !shell.IsBusy) await shell.NavigateAsync(destination);
    }

    private void OpenFolder(string folder, string name)
    {
        try
        {
            System.IO.Directory.CreateDirectory(folder);
            DiagnosticsSettingsViewModel.OpenInExplorer(folder);
        }
        catch (Exception exception)
        {
            _logger?.LogError(exception, "The {Name} folder {Folder} could not be opened.", name, folder);
            (MainWindow as MainWindow)?.ShowFromNotificationArea();
            _serviceProvider?.GetService<NotificationCenter>()?.Show("Notification area",
                $"The {name} folder could not be opened. It is {folder}.", NotificationKind.Failure);
        }
    }

    private static void ConfigurePersistence(
        IServiceCollection services,
        ApplicationDataPaths dataPaths)
    {
        // A first start is empty: no default Project.
        services.AddSingleton(new SqliteDatabase(dataPaths.DatabasePath) { StartNewDatabaseWithoutProjects = true });
        services.AddSingleton(provider => new SqliteBackupService(
            provider.GetRequiredService<SqliteDatabase>(),
            dataPaths.BackupsDirectory));
        services.AddSingleton<IProjectSyncBackup>(provider => provider.GetRequiredService<SqliteBackupService>());
        services.AddSingleton<IProjectSyncBackup>(provider => provider.GetRequiredService<SqliteBackupService>());
        services.AddSingleton<IPersistenceInitializer, SqlitePersistenceInitializer>();
        services.AddSingleton<IEntityRepository, SqliteEntityRepository>();
        services.AddSingleton<IResponsibilityPeriodRepository, SqliteResponsibilityPeriodRepository>();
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
        services.AddSingleton<IProjectDeveloperStore, SqliteProjectDeveloperStore>();
        services.AddSingleton<ITrackerRepository, SqliteTrackerRepository>();
        services.AddSingleton<IProjectTrackerStore, SqliteProjectTrackerStore>();
        services.AddSingleton<ISchemaStore, SqliteSchemaStore>();
        services.AddSingleton<ISchemaLinkStore, SqliteSchemaLinkStore>();
        services.AddSingleton<EntityTracker.Application.Snapshots.IProjectSnapshotStore, SqliteProjectSnapshotStore>();
        services.AddSingleton<EntityTracker.Application.Snapshots.IProjectSnapshotCodec,
            EntityTracker.Infrastructure.Snapshots.ProjectSnapshotJsonCodec>();
    }

    private void OnDispatcherUnhandledException(
        object sender,
        System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
    {
        _logger?.LogCritical(e.Exception, "An unhandled UI exception occurred.");
        MessageBox.Show(
            $"EntityTracker encountered an unexpected error.{Environment.NewLine}" +
            e.Exception.Message,
            "EntityTracker error",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
        Shutdown(-1);
    }

    /// <summary>A crash on a thread other than the UI thread; the process may be ending.</summary>
    private void OnUnhandledException(object sender, UnhandledExceptionEventArgs e) =>
        _crashLogger?.LogCritical(e.ExceptionObject as Exception,
            "An unhandled exception occurred on a background thread (ending the app: {IsTerminating}).",
            e.IsTerminating);

    /// <summary>A background task failed and nothing awaited it.</summary>
    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        _crashLogger?.LogError(e.Exception, "A background task failed and nothing waited for its result.");
        e.SetObserved();
    }

    /// <summary>Records which Git the app will use, without delaying start-up.</summary>
    private static async Task LogGitVersionAsync(ILogger logger)
    {
        try
        {
            using Process git = new()
            {
                StartInfo = new ProcessStartInfo("git", "--version")
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };
            git.Start();
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
            string version = (await git.StandardOutput.ReadToEndAsync(timeout.Token)).Trim();
            await git.WaitForExitAsync(timeout.Token);
            logger.LogInformation("Git: {GitVersion}", version);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Git could not be run; Project Git sync will not work until Git is installed.");
        }
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (_themeService?.CurrentAppearance != ApplicationAppearance.System ||
            Dispatcher.HasShutdownStarted)
        {
            return;
        }

        _ = Dispatcher.BeginInvoke(
            () => _themeService.Apply(ApplicationAppearance.System),
            System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    /// <summary>
    /// Windows is shutting down, restarting or logging off. The window's Closing event doesn't come then, so a
    /// running sync gets its time here (<see cref="SessionEndSyncGuard"/>). The dispatcher keeps running
    /// while it waits, since a manual sync reports back on the UI thread.
    /// </summary>
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        if (_serviceProvider?.GetService<ProjectAutoSyncService>() is not { } autoSync) return;
        IntPtr window = MainWindow is null ? IntPtr.Zero : new System.Windows.Interop.WindowInteropHelper(MainWindow).Handle;
        SessionEndSyncGuard guard = new(autoSync, _logger);
        _logger?.LogInformation("Windows is ending the session ({Reason}).", e.ReasonSessionEnding);
        System.Windows.Threading.DispatcherFrame frame = new();
        Task finished = guard.FinishSyncAsync(reason => ShutdownBlock.Create(window, reason),
            () => ShutdownBlock.Destroy(window));
        finished.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
        if (!finished.IsCompleted) System.Windows.Threading.Dispatcher.PushFrame(frame);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _notificationArea?.Dispose();
        _windowsNotifications?.Dispose();
        _powerWatcher?.Dispose();
        if (_serviceProvider?.GetService<ProjectAutoSyncService>() is { } autoSync)
        {
            // Closing stops a running sync; give it a moment to finish first, so it isn't cut off part-way.
            autoSync.Pause("EntityTracker is closing");
            if (autoSync.HasActiveSync &&
                !Task.Run(() => autoSync.WaitUntilIdleAsync(ExitSyncWait)).GetAwaiter().GetResult())
                _logger?.LogWarning("A Project sync was still running when EntityTracker closed.");
        }
        _serviceProvider?.GetService<ProjectAutoSyncService>()?.Dispose();
        _serviceProvider?.GetService<AppUpdateService>()?.Dispose();
        _singleInstance?.Dispose();
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        DispatcherUnhandledException -= OnDispatcherUnhandledException;
        _logger?.LogInformation("EntityTracker stopped (exit code {ExitCode}).", e.ApplicationExitCode);
        AppDomain.CurrentDomain.UnhandledException -= OnUnhandledException;
        TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
        AppLogging.Factory = null!;
        _serviceProvider?.Dispose();
        base.OnExit(e);
    }
}
