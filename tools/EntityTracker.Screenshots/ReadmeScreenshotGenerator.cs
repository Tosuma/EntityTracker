using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

using EntityTracker.Application;
using EntityTracker.Application.History;
using EntityTracker.Application.Lifecycle;
using EntityTracker.Application.ManualCreation;
using EntityTracker.Application.Persistence;
using EntityTracker.Application.Projects;
using EntityTracker.Application.Schemas;
using EntityTracker.Application.Tracking;
using EntityTracker.Application.GitSync;
using EntityTracker.Wpf.Views;
using EntityTracker.Domain;
using EntityTracker.Infrastructure.Configuration;
using EntityTracker.Wpf;
using EntityTracker.Wpf.Controls;
using EntityTracker.Wpf.Services;
using EntityTracker.Wpf.ViewModels;
using EntityTracker.Wpf.ViewModels.DependencyGraph;

using Microsoft.Extensions.DependencyInjection;

namespace EntityTracker.Screenshots;

internal sealed class ReadmeScreenshotGenerator
{
    internal async Task GenerateAsync(
        string repositoryRoot,
        ScreenshotWorkspace workspace,
        ApplicationAppearance appearance,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRoot);
        ArgumentNullException.ThrowIfNull(workspace);
        if (appearance is not (ApplicationAppearance.Light or ApplicationAppearance.Dark))
        {
            throw new ArgumentOutOfRangeException(nameof(appearance));
        }

        CultureInfo english = CultureInfo.GetCultureInfo("en-US");
        CultureInfo.CurrentCulture = english;
        CultureInfo.CurrentUICulture = english;

        await ScreenshotDataSeeder.SeedAsync(repositoryRoot, workspace, cancellationToken);

        FixedTimeProvider captureTime = new(ScreenshotDataSeeder.FixedNow);
        await using ServiceProvider provider = ScreenshotServiceProviderFactory.Create(
            workspace.Paths,
            captureTime,
            appearance);
        await provider.GetRequiredService<IPersistenceInitializer>()
            .InitializeAsync(cancellationToken);
        Project project = (await provider.GetRequiredService<IProjectRepository>()
                .GetAllAsync(cancellationToken))
            .Single(static item => item.Name == ScreenshotDataSeeder.PrimaryProjectName);
        Tracker tracker = (await provider.GetRequiredService<ITrackerRepository>()
                .GetAllAsync(cancellationToken))
            .Single(static item => item.Name == ScreenshotDataSeeder.PrimaryTrackerName);
        await provider.GetRequiredService<ProgressHistoryInitializer>()
            .EnsureInitializedAsync(tracker.Id, cancellationToken);

        // The demo Project is linked to an illustrative repository and synced, so the Portfolio and the
        // header show its sync icon. Presentation fixture only; the folder stays in the workspace.
        string repositoryFixturePath = Directory.CreateDirectory(
            Path.Combine(workspace.RootDirectory, "example-repository")).FullName;
        IProjectSyncLinkStore linkStore = provider.GetRequiredService<IProjectSyncLinkStore>();
        ProjectSyncIndicators syncIndicators = provider.GetRequiredService<ProjectSyncIndicators>();
        System.Windows.Application.Current.Resources[ProjectSyncIndicators.ResourceKey] = syncIndicators;
        DateTimeOffset lastSynced = new(2026, 8, 24, 12, 24, 0, TimeSpan.Zero);
        async Task<ProjectSyncLink> SyncedLinkAsync() => new(
            project.Id.Value,
            repositoryFixturePath,
            "main",
            "origin/main:illustrative-upstream",
            null,
            await provider.GetRequiredService<EntityTracker.Application.Snapshots.IProjectSnapshotStore>().GetRevisionAsync(project.Id, cancellationToken),
            null,
            "Snapshot pushed",
            "Current",
            LastSyncedAtUtc: lastSynced);
        await linkStore.SaveAsync(await SyncedLinkAsync(), cancellationToken);
        await syncIndicators.RefreshAsync(cancellationToken);

        ShellViewModel shell = provider.GetRequiredService<ShellViewModel>();
        MainWindow window = new(shell);
        ConfigureWindow(window);
        System.Windows.Application.Current.MainWindow = window;
        window.Show();

        try
        {
            await WaitUntilAsync(
                () => !shell.IsBusy &&
                      shell.PortfolioReporting.Dashboard?.Projects.Count == 2 &&
                      shell.PortfolioReporting.Progress.HasReport,
                "The screenshot window did not finish loading.",
                cancellationToken);
            await ExerciseLiveThemeSwitchAsync(provider, appearance, cancellationToken);

            // The fixture's real folder is in the user's temp folder; screenshots show an example path.
            WpfScreenshotRenderer renderer = new(window, workspace.StagingDirectory,
                new Dictionary<string, string> { [repositoryFixturePath] = @"C:\Projects\order-platform" });
            await renderer.CaptureAsync("portfolio.png");

            await shell.OpenProjectAsync(project.Id);
            await WaitUntilAsync(
                () => shell.ProjectReporting?.Dashboard?.Trackers.Count == 2 &&
                      shell.ProjectReporting.Progress.HasReport &&
                      shell.ProjectReporting.Comparison is not null,
                "The project dashboard did not finish loading.",
                cancellationToken);
            await renderer.CaptureAsync("project-dashboard.png", settleMilliseconds: 900);
            ProjectDeveloperService developerService = provider.GetRequiredService<ProjectDeveloperService>();
            await developerService.CreateAsync(project.Id, "AB", "Alice Brown", cancellationToken);
            await developerService.CreateAsync(project.Id, "CD", "Chris Davis", cancellationToken);
            await shell.NavigateAsync(ShellDestination.Developers, cancellationToken);
            await renderer.CaptureAsync("project-developers.png", settleMilliseconds: 500);
            ProjectDeveloper alice = (await developerService.ListAsync(project.Id, cancellationToken))
                .Single(developer => developer.Initials == "AB");
            shell.Developers!.BeginRetirement(alice);
            await renderer.CaptureAsync("project-developer-retirement.png", settleMilliseconds: 500);
            shell.Developers.CancelRetirement();
            ProjectDeveloper chris = (await developerService.ListAsync(project.Id, cancellationToken))
                .Single(developer => developer.Initials == "CD");
            await developerService.SetRetiredAsync(project.Id, chris.Id, true, cancellationToken);
            await shell.Developers.RefreshAsync(cancellationToken);
            shell.Developers.OpenRetired();
            await renderer.CaptureAsync("project-developers-retired.png", settleMilliseconds: 500);
            shell.Developers.CloseRetired();

            // The Project report page, plus a client and an internal export kept for review.
            await shell.NavigateAsync(ShellDestination.ProjectReport, cancellationToken);
            ProjectProgressChartsViewModel reportCharts = shell.ProjectReport!.Charts;
            await WaitUntilAsync(
                () => !reportCharts.IsBusy && reportCharts.Presentation is not null,
                "The Project report charts did not load.",
                cancellationToken);
            await renderer.CaptureAsync("project-report.png", settleMilliseconds: 500);
            await renderer.BringNamedElementIntoViewAndCaptureAsync("ReportProgressCharts", "project-report-charts.png");
            string samples = Directory.CreateDirectory(Path.Combine(repositoryRoot, "artifacts", "report-samples")).FullName;
            foreach (EntityTracker.Reporting.ProjectReports.ReportAudience audience in
                     Enum.GetValues<EntityTracker.Reporting.ProjectReports.ReportAudience>())
            {
                shell.ProjectReport!.Audience = audience;
                EntityTracker.Reporting.ProjectReports.ProjectReport sample =
                    await shell.ProjectReport.BuildAsync(cancellationToken);
                await File.WriteAllTextAsync(Path.Combine(samples, $"{appearance}-{audience}.html".ToLowerInvariant()),
                    EntityTracker.Reporting.ProjectReports.ProjectReportHtmlWriter.Write(sample), cancellationToken);
            }

            shell.ProjectReport!.Audience = EntityTracker.Reporting.ProjectReports.ReportAudience.Client;

            // The Schemas page, and a schema open in its editor and as a graph, with changes to push to the
            // trackers made from it. Those trackers are purged afterwards, so later pages don't show them.
            SchemaId orderModel = await SeedSchemasAsync(provider, project.Id, cancellationToken);
            IReadOnlyList<TrackerId> schemaTrackerIds = await SeedSchemaChangesAsync(provider, orderModel, cancellationToken);
            await shell.NavigateAsync(ShellDestination.Schemas, cancellationToken);
            await renderer.CaptureAsync("project-schemas.png", settleMilliseconds: 500);
            await shell.SchemasPage!.OpenAsync(orderModel, cancellationToken);
            SchemaEditorViewModel schemaEditor = shell.SchemasPage.Editor!;
            schemaEditor.SelectedRow = schemaEditor.Rows.Single(row => row.Name == "Order line");
            await renderer.CaptureAsync("schema-editor.png", settleMilliseconds: 500);
            schemaEditor.SelectedViewIndex = 1;
            await renderer.CaptureAsync("schema-graph.png", settleMilliseconds: 1500);
            schemaEditor.SelectedViewIndex = 0;
            schemaEditor.EditCommand.Execute(null);
            await renderer.CaptureAsync("schema-entity-edit.png", settleMilliseconds: 500);
            schemaEditor.Form.CancelCommand.Execute(null);
            await CaptureSchemaPushAsync(schemaEditor.Push!, renderer);
            await CaptureSchemaImportAsync(provider, shell.SchemasPage, workspace.RootDirectory, renderer,
                cancellationToken);
            shell.SchemasPage.CloseEditor();
            TrackerManagementService schemaTrackers = provider.GetRequiredService<TrackerManagementService>();
            foreach (TrackerId schemaTracker in schemaTrackerIds)
            {
                await schemaTrackers.RecycleAsync(schemaTracker, cancellationToken);
                await schemaTrackers.PurgeAsync(new PurgeTrackerRequest(schemaTracker), cancellationToken);
            }
            await shell.NavigateAsync(ShellDestination.ProjectDashboard, cancellationToken);
            // Synced as of now, so the card shows the synced icon after the earlier screenshots' edits.
            ProjectSyncLink repositoryFixture = await SyncedLinkAsync();
            await linkStore.SaveAsync(repositoryFixture, cancellationToken);
            await syncIndicators.RefreshAsync(cancellationToken);
            await shell.ProjectReporting!.RepositoryCard!.RefreshAsync(cancellationToken);
            shell.ProjectReporting.RepositoryCard.ShowTiming(new ProjectSyncTiming(
                TimeSpan.FromSeconds(18.4),
                new Dictionary<ProjectSyncPhase, TimeSpan>
                {
                    [ProjectSyncPhase.Fetching] = TimeSpan.FromSeconds(11.7),
                    [ProjectSyncPhase.Exporting] = TimeSpan.FromSeconds(2.1),
                    [ProjectSyncPhase.Validating] = TimeSpan.FromSeconds(4.6)
                },
                TimeSpan.FromSeconds(8.2), TimeSpan.FromSeconds(3.5), 142, 1, 0,
                "Completed"));
            // A synced card is one status row; its details are what this screenshot shows.
            shell.ProjectReporting.RepositoryCard.ToggleDetailsCommand.Execute(null);
            await renderer.CaptureWithTextOverrideAsync(
                "project-git-repository.png", repositoryFixturePath,
                @"C:\Projects\order-platform", settleMilliseconds: 900);
            NotificationCenter notifications = provider.GetRequiredService<NotificationCenter>();
            NotificationItem syncNotice = notifications.BeginProgress("Project sync",
                "Fetching upstream changes…");
            await renderer.CaptureWithTextOverrideAsync(
                "project-sync-progress.png", repositoryFixturePath,
                @"C:\Projects\order-platform", settleMilliseconds: 900);
            await linkStore.SaveAsync(repositoryFixture with
            {
                LastResult = "Upstream advanced during sync; validation pending",
                SyncStatus = "PendingRemote"
            }, cancellationToken);
            await syncIndicators.RefreshAsync(cancellationToken);
            await shell.ProjectReporting.RepositoryCard.RefreshAsync(cancellationToken);
            shell.ProjectReporting.RepositoryCard.ShowTiming(new ProjectSyncTiming(
                TimeSpan.FromSeconds(21.2),
                new Dictionary<ProjectSyncPhase, TimeSpan>
                {
                    [ProjectSyncPhase.Rechecking] = TimeSpan.FromSeconds(15.2),
                    [ProjectSyncPhase.Fetching] = TimeSpan.FromSeconds(4.0),
                    [ProjectSyncPhase.Validating] = TimeSpan.FromSeconds(2.0)
                },
                TimeSpan.FromSeconds(18.0), TimeSpan.FromSeconds(1.2), 142, 1, 0,
                "Action needed"));
            notifications.NeedAction(syncNotice,
                "The upstream advanced during sync. Retry to validate its changes.",
                "Retry", () => Task.CompletedTask);
            await renderer.CaptureWithTextOverrideAsync(
                "project-sync-action-needed.png", repositoryFixturePath,
                @"C:\Projects\order-platform", settleMilliseconds: 900);
            notifications.Dismiss(syncNotice);
            // Closing syncs the changes not synced yet first, with a way out.
            NotificationItem closingNotice = notifications.BeginProgress("Closing EntityTracker",
                "Syncing your changes before closing…");
            notifications.SetAction(closingNotice, "Close without syncing", () => Task.CompletedTask);
            await renderer.CaptureWithTextOverrideAsync(
                "closing-sync.png", repositoryFixturePath,
                @"C:\Projects\order-platform", settleMilliseconds: 900);
            notifications.Dismiss(closingNotice);
            // The notification area menu, drawn as it looks open with Sync now under the mouse.
            using (NotificationAreaIcon trayIcon = new(
                       () => new NotificationAreaStatus("EntityTracker", false, lastSynced, null, true, true),
                       new NotificationAreaActions(() => { }, () => Task.CompletedTask, () => Task.CompletedTask,
                           () => Task.CompletedTask, () => Task.CompletedTask, () => Task.CompletedTask,
                           () => Task.FromResult(UpdateCheckOutcome.UpToDate), () => Task.CompletedTask,
                           () => { }, () => { }, () => { }),
                       dark: appearance == ApplicationAppearance.Dark))
            {
                await renderer.CaptureImageAsync(
                    trayIcon.RenderMenuPng(lastSynced.AddMinutes(8), TimeZoneInfo.Utc, highlightedIndex: 3),
                    "notification-area-menu.png");
            }
            await linkStore.SaveAsync(repositoryFixture, cancellationToken);
            await shell.ProjectReporting.RepositoryCard.RefreshAsync(cancellationToken);
            // The questions sync and import ask are dialogs in the main window.
            // A conflict of each kind, so every section of the merge review shows; one is already chosen.
            var mergeReview = shell.Dialogs.ReviewMergeAsync([
                new ProjectMergeConflict("Tracker/00000000-0000-0000-0000-000000000001/Entity/Shipment label",
                    ProjectConflictKind.Deletion, "Shipment label", null, "Shipment label")
                {
                    Display = new ProjectMergeConflictDisplay("Delivery: Shipment label",
                        "Shipment label (group Fulfilment)",
                        "Not present: deleted on this computer",
                        "Shipment label (group Shipping)")
                },
                new ProjectMergeConflict("Tracker/00000000-0000-0000-0000-000000000001/Entity/Orders/Notes",
                    ProjectConflictKind.Field, "Check stock levels", "Local notes", "Remote notes")
                {
                    Display = new ProjectMergeConflictDisplay("Delivery: Orders: internal notes",
                        "Check stock levels",
                        "Add invoice validation before release",
                        "Coordinate rollout with the fulfillment team")
                },
                new ProjectMergeConflict("Tracker/00000000-0000-0000-0000-000000000001/Entity/Payment/DueDate",
                    ProjectConflictKind.Field, "2027-01-15", "2027-01-22", "2027-01-29")
                {
                    Display = new ProjectMergeConflictDisplay("Delivery: Payment: due date",
                        "15 January 2027", "22 January 2027", "29 January 2027")
                },
                new ProjectMergeConflict("Tracker/00000000-0000-0000-0000-000000000002",
                    ProjectConflictKind.Addition, null, "Local Tracker snapshot", "Remote Tracker snapshot")
                {
                    Display = new ProjectMergeConflictDisplay("Tracker: Returns",
                        "Not present",
                        "Entity: Refund / Internal notes: Refunds go back to the original payment method",
                        "Entity: Refund / Internal notes: Refunds are paid out as store credit")
                }
            ], cancellationToken);
            shell.Dialogs.MergeReview!.Rows[1].IsLocal = true;
            await renderer.CaptureAsync("project-merge-review.png", settleMilliseconds: 900);
            shell.Dialogs.AnswerMergeReview(null);
            await mergeReview;
            await CaptureDeletionApprovalAsync(shell, renderer);
            await CaptureGitIdentityDialogAsync(shell, renderer);
            await CaptureSyncStatesAsync(window, workspace.StagingDirectory);
            await renderer.BringNamedElementIntoViewAndCaptureAsync(
                "ComparisonGrid",
                "project-comparison.png");

            await CaptureTrackerLifecycleAsync(shell, renderer, cancellationToken);

            shell.Catalog.OpenCreateTracker(project);
            await WaitUntilAsync(
                () => shell.Catalog.HasSchemaOptions,
                "The schemas to create a tracker from did not finish loading.",
                cancellationToken);
            shell.Catalog.CreationMode = TrackerCreationMode.Schema;
            shell.Catalog.Name = "Storefront rollout";
            shell.Catalog.SelectedSchema = shell.Catalog.SchemaOptions.Single(
                schema => schema.Name == "Order platform model");
            await renderer.CaptureAsync("create-tracker-schema.png");
            shell.Catalog.CancelCommand.Execute(null);

            EntityId featuredEntity = (await provider.GetRequiredService<IEntityRepository>()
                    .GetAllAsync(tracker.Id, cancellationToken))
                .Single(entity => entity.SourceName == "customer_preference").Id;
            ProjectDeveloper platform = (await developerService.ListAsync(project.Id, cancellationToken))
                .Single(developer => developer.Initials == "PT");
            ITrackedStateStore responsibilityStore = provider.GetRequiredService<ITrackedStateStore>();
            await responsibilityStore.ApplyAsync(tracker.Id,
                new TrackedStateChangeSet([], [], [],
                    responsibilitySelections: [new ResponsibilitySelection(featuredEntity,
                        [alice.Id])]), cancellationToken);
            captureTime.Advance(TimeSpan.FromMinutes(1));
            await responsibilityStore.ApplyAsync(tracker.Id,
                new TrackedStateChangeSet([], [], [],
                    responsibilitySelections: [new ResponsibilitySelection(featuredEntity,
                        [alice.Id, platform.Id])]), cancellationToken);
            captureTime.Advance(TimeSpan.FromMinutes(1));
            await responsibilityStore.ApplyAsync(tracker.Id,
                new TrackedStateChangeSet([], [], [],
                    responsibilitySelections: [new ResponsibilitySelection(featuredEntity,
                        [platform.Id])]), cancellationToken);

            captureTime.Advance(TimeSpan.FromMinutes(1));
            await responsibilityStore.ApplyAsync(tracker.Id,
                new TrackedStateChangeSet([], [], [],
                    responsibilitySelections: [new ResponsibilitySelection(featuredEntity,
                        [alice.Id, platform.Id])]), cancellationToken);
            captureTime.Advance(TimeSpan.FromMinutes(1));
            await responsibilityStore.ApplyAsync(tracker.Id,
                new TrackedStateChangeSet([], [], [],
                    responsibilitySelections: [new ResponsibilitySelection(featuredEntity,
                        [platform.Id])]), cancellationToken);

            captureTime.Advance(TimeSpan.FromMinutes(1));
            await responsibilityStore.ApplyAsync(tracker.Id,
                new TrackedStateChangeSet([], [], [],
                    responsibilitySelections: [new ResponsibilitySelection(featuredEntity,
                        [alice.Id, platform.Id])]), cancellationToken);
            captureTime.Advance(TimeSpan.FromMinutes(1));
            await responsibilityStore.ApplyAsync(tracker.Id,
                new TrackedStateChangeSet([], [], [],
                    responsibilitySelections: [new ResponsibilitySelection(featuredEntity,
                        [platform.Id])]), cancellationToken);

            // Show two separate current Developers in the overview and filter screenshots.
            captureTime.Advance(TimeSpan.FromMinutes(1));
            await responsibilityStore.ApplyAsync(tracker.Id,
                new TrackedStateChangeSet([], [], [],
                    responsibilitySelections: [new ResponsibilitySelection(featuredEntity,
                        [alice.Id, platform.Id])]), cancellationToken);

            await shell.OpenTrackerAsync(tracker.Id);
            MainWindowViewModel viewModel = shell.CurrentWorkspace
                ?? throw new InvalidOperationException("The tracker workspace was not created.");
            await WaitUntilAsync(
                () => !viewModel.IsBusy &&
                      viewModel.TotalEntityCount == 125,
                "The tracker workspace did not finish loading.",
                cancellationToken);
            await CaptureOverviewAsync(viewModel, window, renderer, cancellationToken);
            await CaptureDependencyGraphAsync(shell, viewModel, window, renderer, cancellationToken);

            await shell.NavigateAsync(ShellDestination.Overview, cancellationToken);
            viewModel.OpenCreateEntityCommand.Execute(null);
            await PopulateManualCreationAsync(viewModel, cancellationToken);
            await renderer.CaptureAsync("add-entity.png");

            viewModel.ManualCreation.Reset();
            await CaptureEditorAsync(shell, viewModel, window, renderer, cancellationToken);

            await CaptureArchivedEntityAsync(
                provider,
                shell,
                viewModel,
                renderer,
                cancellationToken);

            await shell.NavigateAsync(ShellDestination.Help, cancellationToken);
            await renderer.CaptureAsync("help.png");

            shell.SelectedSettingsCategory = SettingsCategory.General;
            await shell.NavigateAsync(ShellDestination.Settings, cancellationToken);
            await renderer.CaptureAsync("settings.png");
            shell.SelectedSettingsCategory = SettingsCategory.Project;
            await renderer.CaptureAsync("settings-project.png");
            shell.SelectedSettingsCategory = SettingsCategory.Tracker;
            await renderer.CaptureAsync("settings-tracker.png");
            shell.SelectedSettingsCategory = SettingsCategory.Sync;
            await renderer.CaptureAsync("settings-sync.png");
            shell.SelectedSettingsCategory = SettingsCategory.About;
            await renderer.CaptureAsync("settings-about.png");
            // A newer minor version is offered: the notice, the dot on Settings, and About's Update button
            // with What's new (every version after the installed one).
            shell.OfferUpdate("1.1.0", () => Task.CompletedTask);
            shell.WhatsNew.ShowComing(SampleVersion(1, 1, 0), SampleReleaseNotes);
            NotificationItem updateNotice = provider.GetRequiredService<NotificationCenter>().Show("Update available",
                $"EntityTracker 1.1.0 is available: {SampleReleaseNotes[0].Headline}. Update now, or see what's new in Settings › About.",
                "Update", () => Task.CompletedTask);
            await renderer.CaptureAsync("update-available.png", settleMilliseconds: 900);
            provider.GetRequiredService<NotificationCenter>().Dismiss(updateNotice);
            shell.OfferUpdate(null, null);

            // After an update: the notice once, and About's What's new since the version used before.
            shell.WhatsNew.ShowSince(SampleVersion(1, 0, 0), SampleReleaseNotes);
            NotificationItem updatedNotice = provider.GetRequiredService<NotificationCenter>().Show(
                "Updated to EntityTracker 1.1.0", SampleReleaseNotes[0].Headline + ".",
                "What's new", () => Task.CompletedTask);
            await renderer.CaptureAsync("app-updated.png", settleMilliseconds: 900);
            provider.GetRequiredService<NotificationCenter>().Dismiss(updatedNotice);
            shell.WhatsNew.ShowComing(SampleVersion(2, 0, 0), SampleRequiredNotes);
            await CaptureTrackerConversionAsync(provider, shell, tracker, renderer, cancellationToken);

            window.ShowUpdatePreview("app-v2.0.0");
            await renderer.CaptureAsync("app-update-required.png");
        }
        finally
        {
            window.Close();
            if (ReferenceEquals(System.Windows.Application.Current.MainWindow, window))
            {
                System.Windows.Application.Current.MainWindow = null;
            }
        }
    }

    private static AppReleaseVersion SampleVersion(int major, int minor, int patch) => new(major, minor, patch);

    // Release notes as the release tags carry them, for What's new in the update captures.
    private static readonly IReadOnlyList<ReleaseNote> SampleReleaseNotes =
    [
        new(SampleVersion(1, 1, 0), new DateOnly(2026, 8, 24),
            "Implemented now shows what it counts: every entity whose development finished at least once. " +
            "A thin bar under each Implemented number shows those parts in their status colours, and pointing " +
            "at the number lists their counts."),
        new(SampleVersion(1, 0, 1), new DateOnly(2026, 8, 20),
            "Work status badges no longer show a grey border, and a status card can be clicked again to go back to Total.")
    ];

    private static readonly IReadOnlyList<ReleaseNote> SampleRequiredNotes =
    [
        new(SampleVersion(2, 0, 0), new DateOnly(2026, 8, 26),
            "A new \"Not relevant\" status, and everyone must update before syncing. Mark an entity Not relevant " +
            "when it does not apply in one Tracker but stays relevant in another."),
        .. SampleReleaseNotes
    ];

    /// <summary>
    /// Changes Core schema after Release readiness was copied from it, then shows the sync dialog.
    /// It runs last because it changes Core schema.
    /// </summary>
    private static async Task CaptureTrackerConversionAsync(
        IServiceProvider provider,
        ShellViewModel shell,
        Tracker source,
        WpfScreenshotRenderer renderer,
        CancellationToken cancellationToken)
    {
        TrackedEntity[] entities = (await provider.GetRequiredService<IEntityRepository>()
            .GetAllAsync(source.Id, cancellationToken)).ToArray();
        TrackedEntity customer = entities.Single(entity => entity.SourceName == "customer_account");
        TrackedEntity currency = entities.Single(entity => entity.SourceName == "currency_code");
        customer.ChangeRequestedPriority(2);
        customer.ChangeGroupName("Billing");
        customer.ChangeFilterActive("Active customers only, by region");
        TrackedEntity reminder = new(EntityId.New(), source.Id, "payment_reminder",
            requestedPriority: 3, groupName: "Billing");
        await provider.GetRequiredService<ITrackedStateStore>().ApplyAsync(source.Id,
            new TrackedStateChangeSet([reminder], [], [], [reminder.Id],
                [
                    new EntityDependency(reminder.Id, customer.Id),
                    new EntityDependency(reminder.Id, currency.Id)
                ],
                entitiesWithProgressToUpdate: [customer],
                entitiesWithRequestedPriorityToUpdate: [customer],
                entitiesWithGroupNameToUpdate: [customer]),
            cancellationToken);

        // The source changed after its copy last synced; converting it shows what happens to the copies.
        await shell.NavigateAsync(ShellDestination.ProjectDashboard, cancellationToken);
        await shell.Catalog.OpenConvertToSchemaAsync(source);
        await WaitUntilAsync(
            () => !shell.Catalog.IsBusy && shell.Catalog.ConversionLines.Count > 0,
            "The Convert to schema preview did not finish loading.",
            cancellationToken);
        await renderer.CaptureAsync("convert-to-schema.png", settleMilliseconds: 400);
        shell.Catalog.CancelCommand.Execute(null);
    }

    private static async Task CaptureTrackerLifecycleAsync(
        ShellViewModel shell,
        WpfScreenshotRenderer renderer,
        CancellationToken cancellationToken)
    {
        Tracker tracker = shell.Trackers.Single(static item => item.Name == "Release readiness");
        shell.Catalog.RequestRecycle(tracker);
        await renderer.CaptureAsync("tracker-recycle-confirmation.png");

        shell.Catalog.ConfirmRecycleCommand.Execute(null);
        await WaitUntilAsync(
            () => !shell.Catalog.IsOpen &&
                  !shell.IsBusy &&
                  shell.SelectedDestination == ShellDestination.ProjectDashboard &&
                  shell.ProjectDashboard?.Trackers.Count == 1,
            "The Tracker recycle did not return to the Project dashboard.",
            cancellationToken);

        await shell.Catalog.OpenRecycleBinAsync(shell.SelectedProject);
        await WaitUntilAsync(
            () => shell.Catalog.RecycledTrackers.Any(item => item.Id == tracker.Id),
            "The recycled Tracker did not appear in its Project recycle bin.",
            cancellationToken);
        await renderer.CaptureAsync("tracker-recycle-bin.png");

        Tracker recycled = shell.Catalog.RecycledTrackers.Single(item => item.Id == tracker.Id);
        await shell.Catalog.RequestPurgeAsync(recycled);
        await renderer.CaptureAsync("tracker-permanent-delete-confirmation.png");
        shell.Catalog.CancelCommand.Execute(null);

        await shell.Catalog.OpenRecycleBinAsync(shell.SelectedProject);
        recycled = shell.Catalog.RecycledTrackers.Single(item => item.Id == tracker.Id);
        await shell.Catalog.RestoreAsync(recycled);
        await WaitUntilAsync(
            () => !shell.Catalog.IsOpen &&
                  !shell.IsBusy &&
                  shell.SelectedDestination == ShellDestination.ProjectDashboard &&
                  shell.ProjectDashboard?.Trackers.Count == 2,
            "The Tracker restore did not return to the Project dashboard.",
            cancellationToken);
        await renderer.CaptureAsync("project-dashboard-tracker-restored.png");
    }

    /// <summary>The approval of repository deletions: a small one, and a large one that needs its number typed.</summary>
    private static async Task CaptureDeletionApprovalAsync(ShellViewModel shell, WpfScreenshotRenderer renderer)
    {
        static EntityNameText Entity(string name, string owned) => new("Entity ", EntityNameText.Name(name), $", with its {owned}");

        var small = shell.Dialogs.ApproveDeletionAsync(new OutboundDeletions(
        [
            new("Tracker Delivery", "1 entity, 1 dependency",
            [
                Entity("legacy_orders", "2 dependencies, 3 status changes"),
                new("Dependency: ", EntityNameText.Name("invoice_lines"), " depends on ", EntityNameText.Name("legacy_orders"))
            ]),
            new("Tracker Reporting", "1 entity", [Entity("sales_summary_old", "1 dependency")])
        ], new(0, 2), new(2, 246), new(4, 512), new(0, 2)));
        await renderer.CaptureAsync("deletion-approval.png", settleMilliseconds: 500);
        shell.Dialogs.AnswerDeletionApproval(false);
        await small;

        var large = shell.Dialogs.ApproveDeletionAsync(new OutboundDeletions(
        [
            new("Tracker Delivery", "64 entities, 12 dependencies",
                Enumerable.Range(1, 64).Select(number => Entity($"orders_{number}", "1 dependency")).ToArray()),
            new("Tracker Reporting", "The whole Tracker, with its 38 entities, 71 dependencies",
                Enumerable.Range(1, 38).Select(number => Entity($"report_{number}", "1 dependency")).ToArray())
        ], new(1, 2), new(102, 246), new(147, 512), new(0, 2)));
        await renderer.CaptureAsync("deletion-approval-large.png", settleMilliseconds: 500);
        shell.Dialogs.AnswerDeletionApproval(false);
        await large;
    }

    /// <summary>
    /// Import's Git name and email dialog, as it opens with the name already set, and after Cancel was
    /// pressed once.
    /// </summary>
    private static async Task CaptureGitIdentityDialogAsync(ShellViewModel shell, WpfScreenshotRenderer renderer)
    {
        var question = shell.Dialogs.AskGitIdentityAsync("Alice Brown", null);
        await renderer.CaptureAsync("git-identity.png", settleMilliseconds: 500);
        shell.Dialogs.GitIdentity!.RequestCancel();
        await renderer.CaptureAsync("git-identity-confirm-cancel.png", settleMilliseconds: 300);
        shell.Dialogs.AnswerGitIdentity(null);
        await question;
    }

    private static async Task CaptureOverviewAsync(
        MainWindowViewModel viewModel,
        MainWindow window,
        WpfScreenshotRenderer renderer,
        CancellationToken cancellationToken)
    {
        viewModel.SelectedTab = MainWindowTab.Overview;
        viewModel.ActiveTable.ClearAllFiltersAndSort();
        await renderer.CaptureAsync("overview.png");
        if (window.FindWorkspaceElement("OverviewExportButton") is not Button)
            throw new InvalidOperationException("The Overview export button was not rendered.");
        Popup exportPopup = (Popup)(window.FindWorkspaceElement("OverviewExportPopup")
            ?? throw new InvalidOperationException("The Overview export menu was not rendered."));
        exportPopup.IsOpen = true;
        await renderer.CapturePopupAsync(exportPopup, "overview-export-menu.png");
        exportPopup.IsOpen = false;

        EntityOverviewRow detailsRow = viewModel.OverviewItems.Single(static item =>
            item.SourceName == "customer_preference");
        DataGrid overview = (DataGrid)(window.FindWorkspaceElement("OverviewDataGrid")
            ?? throw new InvalidOperationException("The overview table was not rendered."));
        overview.SelectedItem = detailsRow;
        viewModel.OpenEntityDetailsCommand.Execute(detailsRow);
        await WaitUntilAsync(() => viewModel.SelectedEntityDetails?.ResponsibilityTimeline.Count > 0,
            "Responsibility details did not load.", cancellationToken);
        await renderer.CaptureAsync("overview-details.png");
        viewModel.ShowFullResponsibilityHistoryCommand.Execute(null);
        await renderer.CaptureAsync("responsibility-history.png");
        viewModel.CloseEntityDetails();
        overview.UnselectAll();

        viewModel.OpenOverviewSearchCommand.Execute(null);
        viewModel.OverviewSearchQuery = "unit";
        await WaitUntilAsync(
            () => viewModel.OverviewItems.Count is > 0 and < 125,
            "The deterministic overview search did not complete.",
            cancellationToken);
        await renderer.CaptureAsync("overview-search.png");

        viewModel.CloseOverviewSearchCommand.Execute(null);
        await Task.Delay(300, cancellationToken);
        OverviewColumnFilterState responsibleFilter = viewModel.ActiveTable.ResponsibleDeveloperFilter;
        responsibleFilter.OpenCommand.Execute(null);
        if (responsibleFilter.Options.Count == 0 ||
            responsibleFilter.Options.Any(static option => option.IsSelected))
            throw new InvalidDataException(
                "The responsible filter did not open with unchecked choices.");
        responsibleFilter.Options.Single(static option =>
            option.DisplayName == "AB — Alice Brown").IsSelected = true;
        responsibleFilter.ApplyCommand.Execute(null);
        await Task.Delay(300, cancellationToken);
        responsibleFilter.OpenCommand.Execute(null);
        responsibleFilter.ClearFilterCommand.Execute(null);
        if (!responsibleFilter.IsOpen || responsibleFilter.IsApplied ||
            responsibleFilter.Options.Any(static option => option.IsSelected))
            throw new InvalidDataException(
                "Clearing the responsible filter did not leave the menu open and unchecked.");
        await renderer.CaptureOpenPopupAsync("overview-filter-flyout.png");
        responsibleFilter.CloseWithoutApplying();
        OverviewColumnFilterState workStatusFilter = viewModel.ActiveTable.WorkStatusFilter!;
        workStatusFilter.OpenCommand.Execute(null);
        foreach (OverviewFilterOption option in workStatusFilter.Options)
        {
            option.IsSelected = option.DisplayName == "Blocked";
        }

        workStatusFilter.ApplyCommand.Execute(null);
        await renderer.CaptureGraphIssueAsync(
            "overview-missing-entities-as-dependencies.png");
        viewModel.ActiveTable.ClearAllFiltersAndSort();
    }

    private static async Task CaptureDependencyGraphAsync(
        ShellViewModel shell,
        MainWindowViewModel viewModel,
        MainWindow window,
        WpfScreenshotRenderer renderer,
        CancellationToken cancellationToken)
    {
        // The graph opens on the tree by default; the first screenshots show the solar system, as if chosen.
        // Chosen first: a settings change re-applies all graph settings, including rotation.
        DependencyGraphSettingsViewModel graphSettings = shell.GraphSettings
            ?? throw new InvalidOperationException("The screenshot shell has no graph settings.");
        await graphSettings.SetViewAsync(DependencyGraphView.SolarSystem);
        // A still map keeps the captures deterministic.
        viewModel.DependencyGraph.IsAnimationEnabled = false;
        await shell.NavigateAsync(ShellDestination.DependencyGraph, cancellationToken);
        DependencyGraphViewModel graph = viewModel.DependencyGraph;
        for (int attempt = 0; attempt < 25 && !graph.Layout.IsSettled; attempt++)
            graph.Layout.Settle();
        if (!graph.Layout.IsSettled)
            throw new InvalidDataException("The deterministic dependency graph did not settle.");
        graph.FitToViewCommand.Execute(null);
        await renderer.CaptureAsync("dependency-graph.png", settleMilliseconds: 500);

        // Feature a readable, mid-sized dependency chain; ties resolve by name.
        DependencyGraphNode featured = graph.Model.Nodes
            .Where(static node => !node.IsPlaceholder)
            .Select(node => { graph.SelectedNode = node; return (node, graph.HighlightedNodes.Count); })
            .OrderBy(static pair => Math.Abs(pair.Count - 10))
            .ThenBy(static pair => pair.node.Label, StringComparer.Ordinal)
            .First().node;
        graph.SelectedNode = featured;
        await renderer.CaptureAsync("dependency-graph-selected.png", settleMilliseconds: 500);

        // Hover the most referenced landmark to show its info card.
        graph.SelectedNode = null;
        DependencyGraphCanvas canvas = (DependencyGraphCanvas)(window.FindWorkspaceElement("DependencyGraphCanvas")
            ?? throw new InvalidOperationException("The dependency graph was not rendered."));
        DependencyGraphNode hovered = graph.Landmarks
            .OrderByDescending(static node => node.DependentCount)
            .ThenBy(static node => node.Label, StringComparer.Ordinal)
            .First();
        canvas.ShowHover(hovered);
        await renderer.CaptureAsync("dependency-graph-hover.png", settleMilliseconds: 500);
        canvas.ShowHover(null);

        // The search suggests entities word by word, like the dependency search: "cust a" finds
        // customer_address, customer_account and the like.
        ComboBox graphSearch = (ComboBox)(window.FindWorkspaceElement("DependencyGraphSearchBox")
            ?? throw new InvalidOperationException("The dependency graph search box is missing."));
        graph.SearchText = "cust a";
        if (!graph.IsSuggestionsOpen)
            throw new InvalidOperationException("The graph search did not suggest any entity for 'cust a'.");
        graphSearch.ApplyTemplate();
        Popup suggestions = (Popup)(graphSearch.Template.FindName("PART_Popup", graphSearch)
            ?? throw new InvalidOperationException("The graph search has no suggestion popup."));
        // The ComboBox template places its list relative to itself without naming a target.
        suggestions.PlacementTarget ??= graphSearch;
        await renderer.CapturePopupAsync(suggestions, "dependency-graph-search.png");
        graph.IsSuggestionsOpen = false;
        graph.SearchText = string.Empty;

        // The same Tracker as a top-to-bottom tree, whole and with the featured chain highlighted.
        graph.View = DependencyGraphView.Tree;
        graph.FitToViewCommand.Execute(null);
        await renderer.CaptureAsync("dependency-graph-tree.png", settleMilliseconds: 500);
        // Zoom in on the featured chain so the wrapped names and status bands are readable.
        graph.SearchText = featured.Label;
        graph.FindCommand.Execute(null);
        await renderer.CaptureAsync("dependency-graph-tree-selected.png", settleMilliseconds: 500);
        graph.SearchText = string.Empty;
        graph.View = DependencyGraphView.SolarSystem;

        // Two entities Ctrl-selected with everything that depends on them highlighted.
        DependencyGraphNode[] roots = graph.Model.Nodes
            .Where(static node => node.EntityId is not null && node.TransitiveDependentCount is >= 4 and <= 20)
            .OrderBy(static node => Math.Abs(node.TransitiveDependentCount - 10))
            .ThenBy(static node => node.Label, StringComparer.Ordinal)
            .Take(2).ToArray();
        if (roots.Length < 2)
            throw new InvalidOperationException("The sample graph has no entities with a moderate number of dependents.");
        graph.HighlightMode = DependencyHighlightMode.Dependents;
        graph.SelectedNode = roots[0];
        graph.ToggleSelection(roots[1]);
        // Zoom in around the highlighted entities so their names and links are readable.
        Point[] highlighted = graph.HighlightedNodes.Select(canvas.ScreenPositionOf).ToArray();
        canvas.PointerWheel(new Point(highlighted.Average(static point => point.X),
            highlighted.Average(static point => point.Y)), 400);
        await renderer.CaptureAsync("dependency-graph-dependents.png", settleMilliseconds: 500);
        graph.HighlightMode = DependencyHighlightMode.Dependencies;
        graph.SelectedNode = featured;

        if (!graph.OpenDetails(featured))
            throw new InvalidOperationException("The featured graph entity has no details.");
        await WaitUntilAsync(() => viewModel.SelectedEntityDetails is not null && !viewModel.IsBusy,
            "Entity details did not open from the dependency graph.", cancellationToken);
        await renderer.CaptureAsync("dependency-graph-details.png", settleMilliseconds: 500);
        viewModel.CloseEntityDetails();
        graph.SelectedNode = null;
        viewModel.SelectedTab = MainWindowTab.Overview;
    }

    private static async Task CaptureEditorAsync(
        ShellViewModel shell,
        MainWindowViewModel viewModel,
        MainWindow window,
        WpfScreenshotRenderer renderer,
        CancellationToken cancellationToken)
    {
        await shell.NavigateAsync(ShellDestination.Overview, cancellationToken);
        viewModel.ActiveTable.ClearAllFiltersAndSort();
        EntityOverviewRow row = viewModel.OverviewItems.Single(static item =>
            item.SourceName == "customer_preference");
        await viewModel.Editor.BeginStandaloneAsync(row.EntityId, cancellationToken);
        viewModel.Editor.SelectedRequestedPriority = 2;
        await renderer.CaptureAsync("edit-entity.png");

        viewModel.Editor.DependencyQuery = "future_customer_profile";
        await WaitUntilAsync(
            () => viewModel.Editor.CanAddAsUnresolved,
            "The editor unresolved dependency action did not become available.",
            cancellationToken);
        viewModel.Editor.AddUnresolvedCommand.Execute(null);
        await renderer.ScrollSectionIntoViewAndCaptureAsync(
            window.FindWorkspaceElement("EditorDependenciesSection")
                ?? throw new InvalidOperationException("Editor dependencies section not found."),
            (ScrollViewer)(window.FindWorkspaceElement("EditorScrollViewer")
                ?? throw new InvalidOperationException("Editor scroll viewer not found.")),
            "edit-entity-dependencies.png");

        viewModel.Editor.RequestArchiveCommand.Execute(null);
        await renderer.CaptureAsync("archive-entity-confirmation.png");
        viewModel.Editor.CancelArchiveCommand.Execute(null);
        viewModel.Editor.CancelCommand.Execute(null);

        // Bulk edit: four selected entities get a priority and one more responsible developer.
        await WaitUntilAsync(() => !viewModel.Editor.IsOpen && !viewModel.IsBusy,
            "The editor did not close before the bulk edit.", cancellationToken);
        // Select the rows in the grid, as a user would, so they show as selected behind the panel.
        DataGrid overviewGrid = (DataGrid)(window.FindWorkspaceElement("OverviewDataGrid")
            ?? throw new InvalidOperationException("The Overview grid was not rendered."));
        foreach (EntityOverviewRow selected in viewModel.OverviewItems.Take(4))
            overviewGrid.SelectedItems.Add(selected);
        if (viewModel.SelectedActiveEntityCount != 4)
            throw new InvalidOperationException("Selecting Overview rows did not select them for the bulk edit.");
        await viewModel.OpenBulkEditAsync(cancellationToken);
        BulkEditViewModel bulkEdit = viewModel.BulkEdit;
        bulkEdit.SelectedPriority = bulkEdit.PriorityOptions.Single(static option => option.Value?.Value == 1);
        bulkEdit.SelectedResponsibilityMode = bulkEdit.ResponsibilityModeOptions
            .Single(static option => option.Value == BulkResponsibilityMode.Add);
        bulkEdit.SelectedDeveloper = bulkEdit.DeveloperOptions.FirstOrDefault()
            ?? throw new InvalidOperationException("The sample Project has no developer to add.");
        await renderer.CaptureAsync("bulk-edit.png");
        bulkEdit.Close();
        viewModel.ClearOverviewSelection();
    }

    private static async Task PopulateManualCreationAsync(
        MainWindowViewModel viewModel,
        CancellationToken cancellationToken)
    {
        viewModel.ManualCreation.EntityName = "shipment_schedule";
        viewModel.ManualCreation.DeveloperPicker!.Choices
            .Single(choice => choice.Developer.Initials == "PT").IsSelected = true;
        viewModel.ManualCreation.GroupName = "Operations";
        viewModel.ManualCreation.SelectedRequestedPriority = 2;
        viewModel.ManualCreation.SelectedDueDate = new DateTime(2026, 9, 30);

        viewModel.ManualCreation.DependencyQuery = "time_zone";
        await viewModel.ManualCreation.SearchDependenciesAsync(cancellationToken);
        ManualDependencySuggestion existing = viewModel.ManualCreation.Suggestions
            .Single(static suggestion => suggestion.SourceName == "time_zone");
        viewModel.ManualCreation.AddExistingCommand.Execute(existing);

        viewModel.ManualCreation.DependencyQuery = "future_carrier_feed";
        await viewModel.ManualCreation.SearchDependenciesAsync(cancellationToken);
        if (!viewModel.ManualCreation.CanAddAsUnresolved)
        {
            throw new InvalidDataException(
                "The deterministic Add Entity screenshot could not stage an unresolved dependency.");
        }

        viewModel.ManualCreation.AddUnresolvedCommand.Execute(null);
    }

    private static async Task CaptureArchivedEntityAsync(
        IServiceProvider provider,
        ShellViewModel shell,
        MainWindowViewModel viewModel,
        WpfScreenshotRenderer renderer,
        CancellationToken cancellationToken)
    {
        Tracker tracker = (await provider.GetRequiredService<ITrackerRepository>()
                .GetAllAsync(cancellationToken))
            .Single(static item => item.Name == ScreenshotDataSeeder.PrimaryTrackerName);
        IEntityRepository entityRepository = provider.GetRequiredService<IEntityRepository>();
        IDependencyRepository dependencyRepository = provider.GetRequiredService<IDependencyRepository>();
        IReadOnlyList<TrackedEntity> entities = await entityRepository.GetAllAsync(
            tracker.Id,
            cancellationToken);
        HashSet<EntityId> dependencyTargets = (await dependencyRepository.GetAllAsync(
                tracker.Id,
                cancellationToken))
            .Where(static dependency => dependency.DependencyEntityId is not null)
            .Select(static dependency => dependency.DependencyEntityId!)
            .ToHashSet();
        TrackedEntity leaf = entities
            .Where(static entity => entity.LifecycleState == EntityLifecycleState.Active)
            .Where(entity => !dependencyTargets.Contains(entity.Id))
            .OrderBy(static entity => entity.SourceName, StringComparer.Ordinal)
            .First();

        ProjectDeveloper platform = (await provider.GetRequiredService<ProjectDeveloperService>()
                .ListAsync(tracker.ProjectId, cancellationToken))
            .Single(developer => developer.Initials == "PT");
        await provider.GetRequiredService<ITrackedStateStore>().ApplyAsync(tracker.Id,
            new TrackedStateChangeSet([], [], [],
                responsibilitySelections: [new ResponsibilitySelection(leaf.Id, [platform.Id])]),
            cancellationToken);

        bool archived = await provider.GetRequiredService<EntityLifecycleService>()
            .TryArchiveAsync(tracker.Id, leaf.Id, cancellationToken);
        if (!archived)
        {
            throw new InvalidDataException("The deterministic archived entity could not be created.");
        }

        await viewModel.RefreshAsync(cancellationToken);
        await shell.NavigateAsync(ShellDestination.Archived, cancellationToken);
        EntityOverviewRow archivedRow = viewModel.ArchivedItems.Single(item => item.EntityId == leaf.Id);
        viewModel.OpenEntityDetailsCommand.Execute(archivedRow);
        await WaitUntilAsync(() => viewModel.SelectedEntityDetails?.ResponsibilityTimeline.Count > 0,
            "Archived responsibility details did not load.", cancellationToken);
        await renderer.CaptureAsync("archived-details.png");
        viewModel.CloseEntityDetails();
        await viewModel.Editor.BeginArchivedAsync(archivedRow.EntityId, cancellationToken);
        await renderer.CaptureAsync("archived-entity.png");
        viewModel.Editor.CancelCommand.Execute(null);
    }

    /// <summary>
    /// The sync state icons, each with what it means, drawn by the app's own SyncStatusIcon. The
    /// syncing icon is shown upright, without its turning.
    /// </summary>
    private static async Task CaptureSyncStatesAsync(Window owner, string outputDirectory)
    {
        (ProjectSyncIndicatorKind Kind, string Meaning)[] states =
        [
            (ProjectSyncIndicatorKind.Synced, "Synced"),
            (ProjectSyncIndicatorKind.Unsynced, "Changes not synced yet"),
            (ProjectSyncIndicatorKind.Syncing, "Syncing"),
            (ProjectSyncIndicatorKind.NeedsAttention, "Sync needs attention"),
            (ProjectSyncIndicatorKind.Paused, "Sync paused until EntityTracker is updated")
        ];
        StackPanel rows = new();
        foreach ((ProjectSyncIndicatorKind kind, string meaning) in states)
        {
            SyncStatusIcon icon = new()
            {
                Size = 20,
                VerticalAlignment = VerticalAlignment.Center,
                Indicator = new ProjectSyncIndicator(kind, meaning)
            };
            StackPanel row = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4) };
            row.Children.Add(icon);
            TextBlock label = new() { Text = meaning, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            label.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Text.Primary");
            row.Children.Add(label);
            rows.Children.Add(row);
        }
        Window legend = new()
        {
            Owner = owner,
            Title = "Sync states",
            SizeToContent = SizeToContent.WidthAndHeight,
            ShowInTaskbar = false,
            ShowActivated = false,
            Content = new Border { Padding = new Thickness(20, 16, 28, 16), Child = rows }
        };
        legend.SetResourceReference(Control.BackgroundProperty, "Brush.Surface.Page");
        legend.Show();
        try
        {
            await new WpfScreenshotRenderer(legend, outputDirectory).CaptureAsync("sync-states.png", settleMilliseconds: 400);
        }
        finally { legend.Close(); }
    }

    private static void ConfigureWindow(MainWindow window)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.WindowStyle = WindowStyle.None;
        window.ResizeMode = ResizeMode.NoResize;
        window.ShowInTaskbar = false;
        window.Left = -32000;
        window.Top = -32000;
        ScreenshotWindowSize.Apply(window);
    }

    private static async Task ExerciseLiveThemeSwitchAsync(
        IServiceProvider provider,
        ApplicationAppearance appearance,
        CancellationToken cancellationToken)
    {
        IApplicationThemeService themeService =
            provider.GetRequiredService<IApplicationThemeService>();
        ApplicationAppearance opposite = appearance == ApplicationAppearance.Dark
            ? ApplicationAppearance.Light
            : ApplicationAppearance.Dark;

        themeService.Apply(opposite);
        await Dispatcher.Yield(DispatcherPriority.Render);
        themeService.Apply(appearance);
        await Dispatcher.Yield(DispatcherPriority.Render);
        await Task.Delay(100, cancellationToken);
    }

    /// <summary>Two schemas for the Schemas page; returns the larger one, which the editor shows.</summary>
    private static async Task<SchemaId> SeedSchemasAsync(IServiceProvider provider, ProjectId projectId,
        CancellationToken cancellationToken)
    {
        SchemaManagementService schemas = provider.GetRequiredService<SchemaManagementService>();
        SchemaEditingService editing = provider.GetRequiredService<SchemaEditingService>();
        Schema orderModel = await schemas.CreateAsync(projectId, "Order platform model",
            cancellationToken: cancellationToken);
        (string Name, string Group, string[] Dependencies)[] entities =
        [
            ("Country", "Reference data", []),
            ("Currency", "Reference data", []),
            ("Customer", "Sales", ["Country"]),
            ("Address", "Sales", ["Country"]),
            ("Product", "Catalogue", ["Currency"]),
            ("Price list", "Catalogue", ["Product", "Currency"]),
            ("Order", "Sales", ["Customer", "Address", "Product"]),
            ("Order line", "Sales", ["Order", "Product", "Price list"]),
            ("Invoice", "Finance", ["Order", "Customer"]),
            ("Payment", "Finance", ["Invoice", "Currency"])
        ];
        foreach ((string name, string group, string[] dependencies) in entities)
            await editing.SaveEntityAsync(orderModel.Id, new SchemaEntityEdit(null, name, group, dependencies),
                cancellationToken);

        Schema reporting = await schemas.CreateAsync(projectId, "Reporting model", cancellationToken: cancellationToken);
        await editing.SaveEntityAsync(reporting.Id,
            new SchemaEntityEdit(null, "Sales summary", "Reports", ["Order export", "Invoice export"]), cancellationToken);
        return orderModel.Id;
    }

    /// <summary>
    /// Three trackers made from the schema, then later changes on both sides. The schema renames Price list,
    /// regroups Payment and changes what it depends on, adds Refund and removes Gift card. Storefront rollout
    /// regroups Payment too, which the push marks as a conflict; Back office pilot already renamed Price list
    /// itself, so it isn't asked about that; Warehouse pilot has taken every change, so it is up to date.
    /// </summary>
    private static async Task<IReadOnlyList<TrackerId>> SeedSchemaChangesAsync(IServiceProvider provider,
        SchemaId schemaId, CancellationToken cancellationToken)
    {
        SchemaTrackerService trackers = provider.GetRequiredService<SchemaTrackerService>();
        SchemaEditingService editing = provider.GetRequiredService<SchemaEditingService>();
        IEntityRepository entities = provider.GetRequiredService<IEntityRepository>();
        ITrackedStateStore state = provider.GetRequiredService<ITrackedStateStore>();
        // Gift card is in the schema only while the trackers are made, so a push offers its removal.
        await editing.SaveEntityAsync(schemaId, new SchemaEntityEdit(null, "Gift card", "Finance", ["Currency"]),
            cancellationToken);
        Tracker storefront = await trackers.CreateTrackerAsync(schemaId, "Storefront rollout", cancellationToken);
        Tracker backOffice = await trackers.CreateTrackerAsync(schemaId, "Back office pilot", cancellationToken);
        Tracker warehouse = await trackers.CreateTrackerAsync(schemaId, "Warehouse pilot", cancellationToken);

        async Task<TrackedEntity> EntityAsync(Tracker tracker, string name) =>
            (await entities.GetAllAsync(tracker.Id, cancellationToken)).Single(entity => entity.SourceName == name);
        TrackedEntity payment = await EntityAsync(storefront, "Payment");
        payment.ChangeGroupName("Billing");
        await state.ApplyAsync(storefront.Id,
            new TrackedStateChangeSet([], [], [], entitiesWithGroupNameToUpdate: [payment]), cancellationToken);
        TrackedEntity priceList = await EntityAsync(backOffice, "Price list");
        priceList.ChangeSourceName("Price book");
        await state.ApplyAsync(backOffice.Id, new TrackedStateChangeSet([], [priceList], []), cancellationToken);

        SchemaContent content = await editing.GetContentAsync(schemaId, cancellationToken);
        SchemaEntity Find(string name) => content.Entities.Single(entity => entity.Name == name);
        await editing.SaveEntityAsync(schemaId,
            new SchemaEntityEdit(Find("Price list").Id, "Price book", "Catalogue", ["Product", "Currency"]),
            cancellationToken);
        await editing.SaveEntityAsync(schemaId,
            new SchemaEntityEdit(Find("Payment").Id, "Payment", "Payments", ["Invoice", "Customer"]),
            cancellationToken);
        await editing.SaveEntityAsync(schemaId,
            new SchemaEntityEdit(null, "Refund", "Payments", ["Payment"]), cancellationToken);
        await editing.RemoveEntityAsync(schemaId, Find("Gift card").Id, cancellationToken);

        // Warehouse pilot takes every change, the others none yet.
        SchemaPushReview review = await trackers.ReviewPushAsync(schemaId, cancellationToken);
        foreach (SchemaPushChange change in review.Trackers.Single(plan => plan.Tracker.Id == warehouse.Id).Changes)
            change.Choice = SchemaPushChoice.Schema;
        await trackers.ApplyPushAsync(review, cancellationToken);
        return [storefront.Id, backOffice.Id, warehouse.Id];
    }

    /// <summary>
    /// The push review, part decided: Back office pilot is decided and folded, Storefront rollout is open with
    /// a change in every section and some decided, and Warehouse pilot is folded away as up to date; then the
    /// same review scrolled to its end. Cancelled afterwards.
    /// </summary>
    private static async Task CaptureSchemaPushAsync(SchemaPushViewModel push, WpfScreenshotRenderer renderer)
    {
        await push.OpenReviewAsync();
        SchemaPushTrackerItem backOffice = push.ReviewTrackers.Single(tracker => tracker.TrackerName == "Back office pilot");
        backOffice.ApplyAllCommand.Execute(null);
        backOffice.IsExpanded = false;
        SchemaPushTrackerItem storefront = push.ReviewTrackers.Single(tracker => tracker.TrackerName == "Storefront rollout");
        storefront.Sections.Single(section => section.Title == "New entities").ApplyAllCommand.Execute(null);
        storefront.Sections.Single(section => section.Title == "Changed dependencies").Changes.First().IsApplied = true;
        storefront.Sections.Single(section => section.Title == "Renamed and regrouped").Changes.First().IsSkipped = true;
        await renderer.CaptureAsync("schema-push.png", settleMilliseconds: 500);
        // Further down: what an entity depends on each side, a new entity, and the trackers already up to date.
        await renderer.BringNamedElementIntoViewAndCaptureAsync("SchemaPushUpToDate", "schema-push-sections.png");
        push.CancelReviewCommand.Execute(null);
        push.CancelReviewCommand.Execute(null);
    }

    /// <summary>
    /// The import's first step, with the file's format, a file chosen and Full schema picked; then the
    /// review of that full import into the open schema, part decided: a removed entity, changed dependencies, a new
    /// entity, and names the file spells differently among the unchanged ones. Cancelled afterwards.
    /// </summary>
    private static async Task CaptureSchemaImportAsync(IServiceProvider provider, ProjectSchemasViewModel page,
        string rootDirectory, WpfScreenshotRenderer renderer, CancellationToken cancellationToken)
    {
        string path = Path.Combine(rootDirectory, "order-platform.csv");
        await File.WriteAllTextAsync(path, """
            Entity,Depends on
            Country,
            Currency,
            Customer,Country
            Address,Country
            Product,Currency
            Price Book,Product; Currency
            Order,Customer; Address; Product
            OrderLine,Order; Product; Price Book
            Invoice,Order; Customer; Address
            Payment,Invoice
            Shipment,Order; Address
            """, cancellationToken);
        provider.GetRequiredService<ScreenshotSchemaImportFiles>().NextPath = path;
        SchemaImportViewModel import = page.Import!;
        import.Start(page.Editor!.Schema);
        import.ChooseFileCommand.Execute(null);
        await WaitUntilAsync(() => import.HasFile, "The schema import file was not read.", cancellationToken);
        import.IsFullMode = true;
        await renderer.CaptureAsync("schema-import-file.png", settleMilliseconds: 500);
        import.ContinueCommand.Execute(null);
        await WaitUntilAsync(() => import.IsReviewStep, "The schema import review did not open.", cancellationToken);
        import.Sections.Single(section => section.Title == "New entities").ApplyAllCommand.Execute(null);
        import.Sections.Single(section => section.Title == "Changed dependencies").Changes.First().IsApplied = true;
        await renderer.CaptureAsync("schema-import-review.png", settleMilliseconds: 500);
        import.CancelCommand.Execute(null);
        import.CancelCommand.Execute(null);
        File.Delete(path);
    }

    private static async Task WaitUntilAsync(
        Func<bool> condition,
        string failureMessage,
        CancellationToken cancellationToken)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(20);
        while (!condition())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (DateTimeOffset.UtcNow >= deadline)
            {
                throw new TimeoutException(failureMessage);
            }

            await Dispatcher.Yield(DispatcherPriority.Background);
            await Task.Delay(25, cancellationToken);
        }
    }
}
