using System.IO;

using System.Windows.Threading;

using EntityTracker.Application.Dependencies;
using EntityTracker.Application.GitSync;
using EntityTracker.Application.History;
using EntityTracker.Application.Lifecycle;
using EntityTracker.Application.ManualCreation;
using EntityTracker.Application.ManualOverrides;
using EntityTracker.Application.Overview;
using EntityTracker.Application.Persistence;
using EntityTracker.Application.Planning;
using EntityTracker.Application.Projects;
using EntityTracker.Application.Snapshots;
using EntityTracker.Application.Ranking;
using EntityTracker.Application.Schemas;
using EntityTracker.Application.Tracking;
using EntityTracker.Application.Workflow;
using EntityTracker.Domain;
using EntityTracker.Infrastructure.Configuration;
using EntityTracker.Infrastructure.Persistence;
using EntityTracker.Reporting;
using EntityTracker.Wpf.Services;
using EntityTracker.Wpf.ViewModels;
using EntityTracker.Wpf.ViewModels.DependencyGraph;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;

namespace EntityTracker.Wpf.Tests.ViewModels;

public sealed class ShellViewModelTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    public async Task StartupOnOverview_DoesNotPrepareChartsUntilEachDashboardIsOpened()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        await harness.AddEntityAsync(harness.DefaultTracker.Id, "First entity");
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
            lastProjectId: harness.DefaultProject.Id, lastTrackerId: harness.DefaultTracker.Id),
            new RecordingDiscardConfirmation(true));
        await shell.InitializeAsync();
        Assert.Null(shell.Portfolio);
        Assert.Null(shell.PortfolioReporting.Progress.Report);
        Assert.Null(shell.PortfolioReporting.Progress.Presentation);
        Assert.Empty(shell.PortfolioReporting.Progress.CurrentStatusSeries);
        Assert.Null(shell.ProjectReporting);
        Assert.Empty(shell.CurrentWorkspace!.DependencyGraph.Model.Nodes);

        Assert.True(await shell.NavigateAsync(ShellDestination.ProjectDashboard));
        Assert.NotNull(shell.ProjectReporting!.Progress.Report);
        Assert.NotNull(shell.ProjectReporting.Progress.Presentation);
        Assert.NotEmpty(shell.ProjectReporting.Progress.CurrentStatusSeries);
        Assert.Null(shell.PortfolioReporting.Progress.Presentation);
        var projectPresentation = shell.ProjectReporting.Progress.Presentation;

        Assert.True(await shell.NavigateAsync(ShellDestination.Portfolio));
        Assert.NotNull(shell.PortfolioReporting.Progress.Report);
        Assert.NotNull(shell.PortfolioReporting.Progress.Presentation);
        Assert.NotEmpty(shell.PortfolioReporting.Progress.CurrentStatusSeries);
        Assert.Same(projectPresentation, shell.ProjectReporting.Progress.Presentation);
    }

    [Fact]
    public async Task TrackerSwitch_ReusesUnchangedRowsButReloadsAfterEditsAndIncomingSnapshots()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        Tracker second = await harness.TrackerManagement.CreateBlankAsync(harness.DefaultProject.Id, "Second tracker");
        await harness.AddEntityAsync(harness.DefaultTracker.Id, "First entity");
        await harness.AddEntityAsync(second.Id, "Second entity");
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
            lastProjectId: harness.DefaultProject.Id, lastTrackerId: harness.DefaultTracker.Id),
            new RecordingDiscardConfirmation(true));
        await shell.InitializeAsync();
        MainWindowViewModel first = shell.CurrentWorkspace!;
        IReadOnlyList<EntityOverviewRow> originalRows = first.ActiveTable.SourceItems;
        Tracker firstSelection = shell.Trackers.Single(tracker => tracker.Id == harness.DefaultTracker.Id);
        Tracker secondSelection = shell.Trackers.Single(tracker => tracker.Id == second.Id);

        Assert.True(await shell.SelectTrackerAsync(secondSelection));
        Assert.True(await shell.SelectTrackerAsync(firstSelection));
        Assert.Same(originalRows, first.ActiveTable.SourceItems);

        Assert.True(await shell.SelectTrackerAsync(secondSelection));
        await harness.AddEntityAsync(harness.DefaultTracker.Id, "Added while inactive");
        Assert.True(await shell.SelectTrackerAsync(firstSelection));
        Assert.NotSame(originalRows, first.ActiveTable.SourceItems);
        Assert.Equal(2, first.ActiveTable.SourceItems.Count);
        IReadOnlyList<EntityOverviewRow> afterEdit = first.ActiveTable.SourceItems;
        Assert.True(await shell.SelectTrackerAsync(secondSelection));

        // Git sync applies its incoming data through this same snapshot store.
        IProjectSnapshotStore snapshots = harness.Snapshots;
        ProjectSnapshotRead read = await snapshots.ReadAsync(harness.DefaultProject.Id);
        ProjectSnapshot incoming = read.Snapshot! with
        {
            Trackers = read.Snapshot!.Trackers.Select(tracker => tracker.Id == firstSelection.Id.Value
                ? tracker with { Entities = tracker.Entities.Select(entity =>
                    entity with { Notes = "Updated by a colleague" }).ToArray() }
                : tracker).ToArray()
        };
        await snapshots.ApplyAsync(incoming, read.Revision);
        Assert.True(await shell.SelectTrackerAsync(firstSelection));
        Assert.NotSame(afterEdit, first.ActiveTable.SourceItems);
        Assert.All(first.ActiveTable.SourceItems, row => Assert.Equal("Updated by a colleague", row.Notes));

        IReadOnlyList<EntityOverviewRow> afterSync = first.ActiveTable.SourceItems;
        Assert.True(await shell.SelectTrackerAsync(secondSelection));
        Assert.True(await shell.SelectTrackerAsync(firstSelection));
        Assert.Same(afterSync, first.ActiveTable.SourceItems);

        Assert.True(await shell.SelectTrackerAsync(secondSelection));
        await harness.CreateDeveloperAsync("AL");
        Assert.True(await shell.SelectTrackerAsync(firstSelection));
        Assert.NotSame(afterSync, first.ActiveTable.SourceItems);
    }

    [Fact]
    public async Task SyncWithIncomingData_UpdatesTheOpenOverviewKeepingDetailsAndSelection()
    {
        // #169: a sync that brings in changes updates the page that is open, without Refresh or navigation.
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        EntityId first = await harness.AddEntityAndReturnIdAsync(harness.DefaultTracker.Id, "First entity");
        EntityId second = await harness.AddEntityAndReturnIdAsync(harness.DefaultTracker.Id, "Second entity");
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
            lastProjectId: harness.DefaultProject.Id, lastTrackerId: harness.DefaultTracker.Id),
            new RecordingDiscardConfirmation(true));
        await shell.InitializeAsync();
        MainWindowViewModel workspace = shell.CurrentWorkspace!;
        IReadOnlyList<EntityOverviewRow> beforeSync = workspace.ActiveTable.SourceItems;
        workspace.OpenEntityDetailsCommand.Execute(beforeSync.Single(row => row.EntityId == first));
        workspace.UpdateOverviewSelection(beforeSync);
        IReadOnlyList<EntityId>? restored = null;
        workspace.OverviewSelectionRestoreRequested += (_, ids) => restored = ids;

        await ApplyIncomingNotesAsync(harness, "Updated by a colleague");
        await shell.RefreshVisiblePageAfterSyncAsync(harness.DefaultProject.Id);

        Assert.NotSame(beforeSync, workspace.ActiveTable.SourceItems);
        Assert.All(workspace.ActiveTable.SourceItems, row => Assert.Equal("Updated by a colleague", row.Notes));
        Assert.Equal(first, workspace.SelectedEntityDetails?.EntityId);
        Assert.Equal("Updated by a colleague", workspace.SelectedEntityDetails?.Notes);
        Assert.Equal(2, workspace.SelectedActiveEntityCount);
        Assert.Equal(new HashSet<EntityId> { first, second }, restored?.ToHashSet());
    }

    [Fact]
    public async Task SyncWithNothingNewOrAnOpenEditor_KeepsTheCachedRowsUntilTheyCanReload()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        await harness.AddEntityAsync(harness.DefaultTracker.Id, "First entity");
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
            lastProjectId: harness.DefaultProject.Id, lastTrackerId: harness.DefaultTracker.Id),
            new RecordingDiscardConfirmation(true));
        await shell.InitializeAsync();
        MainWindowViewModel workspace = shell.CurrentWorkspace!;
        IReadOnlyList<EntityOverviewRow> cached = workspace.ActiveTable.SourceItems;

        await shell.RefreshVisiblePageAfterSyncAsync(harness.DefaultProject.Id);
        Assert.Same(cached, workspace.ActiveTable.SourceItems);

        workspace.EditOverviewEntityCommand.Execute(Assert.Single(cached));
        Assert.True(workspace.Editor.IsOpen);
        await ApplyIncomingNotesAsync(harness, "Updated while editing");
        await shell.RefreshVisiblePageAfterSyncAsync(harness.DefaultProject.Id);
        Assert.Same(cached, workspace.ActiveTable.SourceItems);

        workspace.Editor.DiscardAndClose();
        await shell.RefreshVisiblePageAfterSyncAsync(harness.DefaultProject.Id);
        Assert.Equal("Updated while editing", Assert.Single(workspace.ActiveTable.SourceItems).Notes);
    }

    [Fact]
    public async Task SyncWithIncomingData_RefreshesTheVisibleDashboardButNotTheHiddenTracker()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        await harness.AddEntityAsync(harness.DefaultTracker.Id, "First entity");
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
            lastProjectId: harness.DefaultProject.Id, lastTrackerId: harness.DefaultTracker.Id),
            new RecordingDiscardConfirmation(true));
        await shell.InitializeAsync();
        MainWindowViewModel workspace = shell.CurrentWorkspace!;
        IReadOnlyList<EntityOverviewRow> cached = workspace.ActiveTable.SourceItems;
        Assert.True(await shell.NavigateAsync(ShellDestination.ProjectDashboard));
        object? dashboard = shell.ProjectDashboard;

        await ApplyIncomingNotesAsync(harness, "Updated by a colleague");
        await shell.RefreshVisiblePageAfterSyncAsync(harness.DefaultProject.Id);

        Assert.NotNull(shell.ProjectDashboard);
        Assert.NotSame(dashboard, shell.ProjectDashboard);
        Assert.Same(cached, workspace.ActiveTable.SourceItems);

        // A further sync that brought nothing in leaves the dashboard as it is.
        object? afterSync = shell.ProjectDashboard;
        await shell.RefreshVisiblePageAfterSyncAsync(harness.DefaultProject.Id);
        Assert.Same(afterSync, shell.ProjectDashboard);
        Assert.True(await shell.NavigateAsync(ShellDestination.Overview));
        Assert.Equal("Updated by a colleague", Assert.Single(workspace.ActiveTable.SourceItems).Notes);
    }

    [Fact]
    public async Task AFinishedSync_UpdatesTheOpenOverviewThroughTheSyncStateEvent()
    {
        // The whole path: the sync service reports a sync starting and finishing, from a background
        // thread as automatic sync does, and the Overview on the UI thread shows what it applied.
        (Dispatcher dispatcher, Thread _) = StartUiThread();
        try
        {
            await dispatcher.InvokeAsync(async () =>
            {
                await using ShellHarness harness = await ShellHarness.CreateAsync();
                await harness.AddEntityAsync(harness.DefaultTracker.Id, "First entity");
                using ProjectAutoSyncService autoSync = new(new NoLinks(),
                    (_, _) => throw new InvalidOperationException("Only reported syncs run in this test."));
                using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
                    lastProjectId: harness.DefaultProject.Id, lastTrackerId: harness.DefaultTracker.Id),
                    new RecordingDiscardConfirmation(true), autoSync: autoSync);
                await shell.InitializeAsync();
                MainWindowViewModel workspace = shell.CurrentWorkspace!;
                ProjectId project = harness.DefaultProject.Id;

                await Task.Run(() => autoSync.ReportManual(project,
                    new ProjectSyncState(ProjectSyncStateKind.Syncing, "Syncing")));
                await ApplyIncomingNotesAsync(harness, "Updated by a colleague");
                await Task.Run(() => autoSync.ReportManual(project,
                    new ProjectSyncState(ProjectSyncStateKind.UpToDate, "Fast-forwarded")));

                DateTime deadline = DateTime.UtcNow.AddSeconds(10);
                while (workspace.ActiveTable.SourceItems.Single().Notes != "Updated by a colleague" &&
                       DateTime.UtcNow < deadline)
                    await Task.Delay(20);
                Assert.Equal("Updated by a colleague", Assert.Single(workspace.ActiveTable.SourceItems).Notes);
            }).Task.Unwrap();
        }
        finally
        {
            dispatcher.InvokeShutdown();
        }
    }

    private static (Dispatcher Dispatcher, Thread Thread) StartUiThread()
    {
        TaskCompletionSource<Dispatcher> started = new();
        Thread thread = new(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            started.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return (started.Task.GetAwaiter().GetResult(), thread);
    }

    private sealed class NoLinks : IProjectSyncLinkStore
    {
        public Task<IReadOnlyList<ProjectSyncLink>> ReadAllAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ProjectSyncLink>>([]);

        public Task SaveAsync(ProjectSyncLink link, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task RemoveAsync(Guid projectId, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    // Git sync applies its incoming data through this same snapshot store.
    private static async Task ApplyIncomingNotesAsync(ShellHarness harness, string notes)
    {
        ProjectSnapshotRead read = await harness.Snapshots.ReadAsync(harness.DefaultProject.Id);
        ProjectSnapshot incoming = read.Snapshot! with
        {
            Trackers = read.Snapshot!.Trackers.Select(tracker => tracker with
            {
                Entities = tracker.Entities.Select(entity => entity with { Notes = notes }).ToArray()
            }).ToArray()
        };
        await harness.Snapshots.ApplyAsync(incoming, read.Revision);
    }

    [Fact]
    public async Task BulkEdit_AddsAndRemovesADeveloperOnEverySelectedEntityAsAPageDialog()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        ProjectDeveloper developer = await harness.CreateDeveloperAsync("AL");
        EntityId first = await harness.AddEntityAndReturnIdAsync(harness.DefaultTracker.Id, "First entity");
        EntityId second = await harness.AddEntityAndReturnIdAsync(harness.DefaultTracker.Id, "Second entity");
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
            lastProjectId: harness.DefaultProject.Id, lastTrackerId: harness.DefaultTracker.Id),
            new RecordingDiscardConfirmation(true));
        await shell.InitializeAsync();
        MainWindowViewModel workspace = shell.CurrentWorkspace!;
        workspace.UpdateOverviewSelection(workspace.ActiveTable.SourceItems);

        await workspace.OpenBulkEditAsync();
        Assert.True(shell.IsPageDialogOpen);
        Assert.True(workspace.BulkEdit.CanChangeResponsibility);
        workspace.BulkEdit.SelectedResponsibilityMode = workspace.BulkEdit.ResponsibilityModeOptions
            .Single(static option => option.Value == BulkResponsibilityMode.Add);
        workspace.BulkEdit.SelectedDeveloper = Assert.Single(workspace.BulkEdit.DeveloperOptions);
        await workspace.ApplyBulkEditAsync();

        Assert.False(shell.IsPageDialogOpen);
        IReadOnlyList<ResponsibilityPeriod> periods = await harness.Periods.GetByTrackerAsync(harness.DefaultTracker.Id);
        Assert.Equal(
            new HashSet<EntityId> { first, second },
            periods.Where(period => period.IsCurrent && period.DeveloperId == developer.Id)
                .Select(static period => period.EntityId).ToHashSet());
        Assert.All(workspace.ActiveTable.SourceItems, row => Assert.Contains("AL", row.ResponsibleDeveloper));

        workspace.UpdateOverviewSelection(workspace.ActiveTable.SourceItems.Where(row => row.EntityId == first));
        await workspace.OpenBulkEditAsync();
        workspace.BulkEdit.SelectedResponsibilityMode = workspace.BulkEdit.ResponsibilityModeOptions
            .Single(static option => option.Value == BulkResponsibilityMode.Remove);
        workspace.BulkEdit.SelectedDeveloper = Assert.Single(workspace.BulkEdit.DeveloperOptions);
        await workspace.ApplyBulkEditAsync();

        periods = await harness.Periods.GetByTrackerAsync(harness.DefaultTracker.Id);
        Assert.Equal(
            second,
            Assert.Single(periods, period => period.IsCurrent && period.DeveloperId == developer.Id).EntityId);
    }

    [Fact]
    public async Task TrackerPages_KeepRowsAfterOwnEditsButRetryAReloadTheWorkspaceSkipped()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        Tracker second = await harness.TrackerManagement.CreateBlankAsync(harness.DefaultProject.Id, "Second tracker");
        await harness.AddEntityAsync(harness.DefaultTracker.Id, "First entity");
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
            lastProjectId: harness.DefaultProject.Id, lastTrackerId: harness.DefaultTracker.Id),
            new RecordingDiscardConfirmation(true));
        await shell.InitializeAsync();
        MainWindowViewModel first = shell.CurrentWorkspace!;
        Tracker firstSelection = shell.Trackers.Single(tracker => tracker.Id == harness.DefaultTracker.Id);
        Tracker secondSelection = shell.Trackers.Single(tracker => tracker.Id == second.Id);

        first.UpdateOverviewSelection(first.ActiveTable.SourceItems);
        first.SelectedBulkStatus = DevelopmentStatus.DevelopmentCompleted;
        await first.ApplyBulkStatusAsync();
        IReadOnlyList<EntityOverviewRow> afterOwnEdit = first.ActiveTable.SourceItems;
        Assert.True(await shell.NavigateAsync(ShellDestination.DependencyGraph));
        Assert.Same(afterOwnEdit, first.ActiveTable.SourceItems);
        Assert.True(await shell.NavigateAsync(ShellDestination.Overview));

        first.EditOverviewEntityCommand.Execute(Assert.Single(first.ActiveTable.SourceItems));
        Assert.True(first.Editor.IsOpen);
        Assert.True(await shell.SelectTrackerAsync(secondSelection));
        await harness.AddEntityAsync(harness.DefaultTracker.Id, "Added while the editor was open");
        Assert.True(await shell.SelectTrackerAsync(firstSelection));
        Assert.Single(first.ActiveTable.SourceItems);

        first.Editor.DiscardAndClose();
        Assert.True(await shell.SelectTrackerAsync(secondSelection));
        Assert.True(await shell.SelectTrackerAsync(firstSelection));
        Assert.Equal(2, first.ActiveTable.SourceItems.Count);
    }

    [Fact]
    public async Task DependencyGraph_BuildsOnlyWhenVisibleAndUsesTheLatestTrackerData()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        Tracker second = await harness.TrackerManagement.CreateBlankAsync(harness.DefaultProject.Id, "Second tracker");
        await harness.AddEntityAsync(harness.DefaultTracker.Id, "First entity");
        await harness.AddEntityAsync(second.Id, "Second entity");
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
            lastProjectId: harness.DefaultProject.Id, lastTrackerId: harness.DefaultTracker.Id),
            new RecordingDiscardConfirmation(true));
        await shell.InitializeAsync();
        MainWindowViewModel first = shell.CurrentWorkspace!;
        Assert.Empty(first.DependencyGraph.Model.Nodes);
        Assert.True(await shell.NavigateAsync(ShellDestination.DependencyGraph));
        DependencyGraphModel originalGraph = first.DependencyGraph.Model;
        Assert.Equal("First entity", Assert.Single(originalGraph.Nodes).Label);

        Assert.True(await shell.NavigateAsync(ShellDestination.Overview));
        await harness.AddEntityAsync(harness.DefaultTracker.Id, "Added while graph hidden");
        await first.RefreshAsync();
        Assert.Same(originalGraph, first.DependencyGraph.Model);
        Assert.True(await shell.NavigateAsync(ShellDestination.DependencyGraph));
        Assert.NotSame(originalGraph, first.DependencyGraph.Model);
        Assert.Equal(2, first.DependencyGraph.Model.Nodes.Count);

        Assert.True(await shell.NavigateAsync(ShellDestination.Overview));
        Assert.True(await shell.SelectTrackerAsync(shell.Trackers.Single(tracker => tracker.Id == second.Id)));
        MainWindowViewModel next = shell.CurrentWorkspace!;
        Assert.Empty(next.DependencyGraph.Model.Nodes);
        Assert.True(await shell.NavigateAsync(ShellDestination.DependencyGraph));
        Assert.Equal("Second entity", Assert.Single(next.DependencyGraph.Model.Nodes).Label);
        await harness.AddEntityAsync(harness.DefaultTracker.Id, "Added while Tracker inactive");
        int rebuilds = 0;
        first.DependencyGraph.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(DependencyGraphViewModel.Model)) rebuilds++;
        };
        Assert.True(await shell.SelectTrackerAsync(shell.Trackers.Single(tracker => tracker.Id == harness.DefaultTracker.Id)));
        Assert.Equal(1, rebuilds);
        Assert.Equal(3, first.DependencyGraph.Model.Nodes.Count);
        Assert.Equal(MainWindowTab.DependencyGraph, first.SelectedTab);
    }

    [Fact]
    public async Task TrackerSwitch_LargeTrackersKeepTheirOwnRowsAcrossRepeatedSwitches()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        Tracker second = await harness.TrackerManagement.CreateBlankAsync(harness.DefaultProject.Id, "Second tracker");
        foreach (Tracker tracker in new[] { harness.DefaultTracker, second })
            for (int i = 0; i < 125; i++)
                await harness.AddEntityAsync(tracker.Id,
                    $"{(tracker.Id == second.Id ? "Second" : "First")}{i:D3}");
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
            lastProjectId: harness.DefaultProject.Id, lastTrackerId: harness.DefaultTracker.Id),
            new RecordingDiscardConfirmation(true));
        await shell.InitializeAsync();
        List<double> milliseconds = [];
        foreach (TrackerId id in new[] { second.Id, harness.DefaultTracker.Id, second.Id,
            harness.DefaultTracker.Id, second.Id, harness.DefaultTracker.Id })
        {
            System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
            Assert.True(await shell.SelectTrackerAsync(shell.Trackers.Single(tracker => tracker.Id == id)));
            milliseconds.Add(watch.Elapsed.TotalMilliseconds);
            Assert.Equal(125, shell.CurrentWorkspace!.ActiveTable.SourceItems.Count);
            Assert.All(shell.CurrentWorkspace.ActiveTable.SourceItems, row =>
                Assert.StartsWith(id == second.Id ? "Second" : "First", row.SourceName));
        }
        output.WriteLine("Switch times in ms (first visit, then five cached visits): {0}",
            string.Join(", ", milliseconds.Select(value => value.ToString("F1", System.Globalization.CultureInfo.InvariantCulture))));
    }

    [Fact]
    public async Task ComingBackToADashboard_ReloadsItOnlyWhenItsProjectChanged()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        await harness.AddEntityAsync(harness.DefaultTracker.Id, "First entity");
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
            lastProjectId: harness.DefaultProject.Id, lastTrackerId: harness.DefaultTracker.Id),
            new RecordingDiscardConfirmation(true));
        await shell.InitializeAsync();
        Assert.True(await shell.NavigateAsync(ShellDestination.ProjectDashboard));
        ProjectDashboard? loaded = shell.ProjectDashboard;
        Assert.NotNull(loaded);

        // Nothing changed: the same dashboard is shown again, without a reload.
        Assert.True(await shell.NavigateAsync(ShellDestination.Developers));
        Assert.True(await shell.NavigateAsync(ShellDestination.ProjectDashboard));
        Assert.Same(loaded, shell.ProjectDashboard);
        Assert.False(shell.ProjectReporting!.IsBusy);

        // A change to the Project reloads it the next time.
        Assert.True(await shell.NavigateAsync(ShellDestination.Developers));
        await harness.AddEntityAsync(harness.DefaultTracker.Id, "Added elsewhere");
        Assert.True(await shell.NavigateAsync(ShellDestination.ProjectDashboard));
        Assert.NotSame(loaded, shell.ProjectDashboard);
        Assert.Contains(shell.ProjectReporting!.Comparison!.Rows, static row => row.DisplayName == "Added elsewhere");
    }

    [Fact]
    public async Task ComingBackToThePortfolio_ReloadsItOnlyWhenAProjectChanged()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        await harness.AddEntityAsync(harness.DefaultTracker.Id, "First entity");
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
            lastProjectId: harness.DefaultProject.Id, lastTrackerId: harness.DefaultTracker.Id),
            new RecordingDiscardConfirmation(true));
        await shell.InitializeAsync();
        Assert.True(await shell.NavigateAsync(ShellDestination.Portfolio));
        PortfolioDashboard? loaded = shell.Portfolio;
        Assert.NotNull(loaded);

        Assert.True(await shell.NavigateAsync(ShellDestination.Help));
        Assert.True(await shell.NavigateAsync(ShellDestination.Portfolio));
        Assert.Same(loaded, shell.Portfolio);

        Assert.True(await shell.NavigateAsync(ShellDestination.Help));
        await harness.AddEntityAsync(harness.DefaultTracker.Id, "Added elsewhere");
        Assert.True(await shell.NavigateAsync(ShellDestination.Portfolio));
        Assert.NotSame(loaded, shell.Portfolio);
    }

    [Fact]
    public async Task TrackerSwitch_RefreshesTrackerDataAndDefersHiddenProjectPagesUntilNavigation()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        Tracker second = await harness.TrackerManagement.CreateBlankAsync(harness.DefaultProject.Id, "Second tracker");
        await harness.AddEntityAsync(harness.DefaultTracker.Id, "First entity");
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
            lastProjectId: harness.DefaultProject.Id, lastTrackerId: harness.DefaultTracker.Id),
            new RecordingDiscardConfirmation(true));
        await shell.InitializeAsync();
        Assert.True(await shell.NavigateAsync(ShellDestination.ProjectDashboard));
        Assert.True(await shell.NavigateAsync(ShellDestination.Overview));
        PortfolioDashboard? portfolio = shell.Portfolio;
        ProjectDashboard? project = shell.ProjectDashboard;
        ProjectDevelopersViewModel? developers = shell.Developers;
        Assert.NotNull(project);
        Assert.True(await shell.SelectTrackerAsync(shell.Trackers.Single(tracker => tracker.Id == second.Id)));
        await harness.AddEntityAsync(harness.DefaultTracker.Id, "Added while inactive");

        Assert.True(await shell.SelectTrackerAsync(shell.Trackers.Single(tracker => tracker.Id == harness.DefaultTracker.Id)));

        Assert.Equal(2, shell.CurrentWorkspace!.ActiveTable.SourceItems.Count);
        Assert.Same(portfolio, shell.Portfolio);
        Assert.Same(project, shell.ProjectDashboard);
        Assert.Same(developers, shell.Developers);
        Assert.True(await shell.NavigateAsync(ShellDestination.ProjectDashboard));
        Assert.NotSame(project, shell.ProjectDashboard);
        Assert.Contains(shell.ProjectReporting!.Comparison!.Rows,
            row => row.DisplayName == "Added while inactive");
        Assert.True(await shell.NavigateAsync(ShellDestination.Overview));
        await harness.CreateDeveloperAsync("AL");
        Assert.True(await shell.NavigateAsync(ShellDestination.Developers));
        Assert.Same(developers, shell.Developers);
        Assert.Equal("AL", Assert.Single(shell.Developers!.Available).Initials);

        Assert.True(await shell.NavigateAsync(ShellDestination.Overview));
        MainWindowViewModel workspace = shell.CurrentWorkspace!;
        workspace.UpdateOverviewSelection(workspace.ActiveTable.SourceItems);
        await workspace.OpenBulkEditAsync();
        workspace.BulkEdit.SelectedStatus = workspace.BulkEdit.StatusOptions.Single(static option =>
            option.Value == DevelopmentStatus.DevelopmentCompleted);
        await workspace.ApplyBulkEditAsync();
        Assert.Equal(0, shell.ProjectDashboard!.Progress.DevelopmentCompletedCount);
        Assert.Null(shell.PortfolioReporting.Progress.Presentation);
        Assert.True(await shell.NavigateAsync(ShellDestination.ProjectDashboard));
        Assert.Equal(2, shell.ProjectDashboard!.Progress.DevelopmentCompletedCount);
        Assert.Null(shell.PortfolioReporting.Progress.Presentation);
        Assert.True(await shell.NavigateAsync(ShellDestination.Portfolio));
        Assert.Equal(2, shell.Portfolio!.Progress.DevelopmentCompletedCount);
    }

    [Fact]
    public async Task AnOfferedUpdateShowsInAboutAndPutsADotOnSettingsUntilItIsGone()
    {
        // #129: a newer minor or patch version is offered, not forced.
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(), new RecordingDiscardConfirmation(true));
        ShellNavigationEntry settings = shell.UtilityItems.Single(entry => entry.Destination == ShellDestination.Settings);
        int updates = 0;

        shell.OfferUpdate("3.7.1", () => { updates++; return Task.CompletedTask; });

        Assert.True(shell.IsUpdateAvailable);
        Assert.Equal("3.7.1", shell.AvailableUpdateVersion);
        Assert.True(settings.HasBadge);
        Assert.Equal("EntityTracker 3.7.1 is available", settings.ToolTip);
        shell.UpdateAppCommand.Execute(null);
        await WaitUntilAsync(() => updates == 1);
        // #214: with no sync running the button just updates; Check for updates runs what it was given.
        Assert.False(shell.IsProjectSyncRunning);
        Assert.Equal("Update", shell.UpdateLabel);
        int checks = 0;
        shell.OfferUpdateCheck(() => { checks++; return Task.CompletedTask; });
        shell.CheckForUpdatesCommand.Execute(null);
        await WaitUntilAsync(() => checks == 1);

        shell.OfferUpdate(null, null);

        Assert.False(shell.IsUpdateAvailable);
        Assert.False(settings.HasBadge);
        Assert.Null(settings.ToolTip);
    }

    [Fact]
    public async Task AssignMe_TogglesDetailsAndStagesEditorChangesUntilSave()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        ProjectDeveloper alice = await harness.CreateDeveloperAsync("AL");
        ProjectDeveloper bob = await harness.CreateDeveloperAsync("BO");
        EntityId entityId = await harness.AddEntityAndReturnIdAsync(harness.DefaultTracker.Id, "Feature");
        await harness.Identity.SetAsync(harness.DefaultProject.Id, alice.Id);
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
            lastProjectId: harness.DefaultProject.Id, lastTrackerId: harness.DefaultTracker.Id),
            new RecordingDiscardConfirmation(true));
        await shell.InitializeAsync();
        MainWindowViewModel workspace = Assert.IsType<MainWindowViewModel>(shell.CurrentWorkspace);
        Assert.True(workspace.OpenEntityDetails(entityId));
        workspace.AssignMeCommand.Execute(null);
        await WaitUntilAsync(async () => (await harness.Periods.GetByEntityAsync(entityId))
            .Count(period => period.IsCurrent) == 1);
        Assert.Equal(alice.Id, Assert.Single(await harness.Periods.GetByEntityAsync(entityId)).DeveloperId);
        await WaitUntilAsync(() => Task.FromResult(
            workspace.SelectedEntityDetails?.SelfAssignmentActionLabel == "Remove me" && !workspace.IsBusy));
        workspace.AssignMeCommand.Execute(null);
        await WaitUntilAsync(async () => (await harness.Periods.GetByEntityAsync(entityId))
            .All(period => !period.IsCurrent));
        Assert.NotNull(Assert.Single(await harness.Periods.GetByEntityAsync(entityId)).EndedAtUtc);
        await WaitUntilAsync(() => Task.FromResult(
            workspace.SelectedEntityDetails?.SelfAssignmentActionLabel == "Assign me" && !workspace.IsBusy));
        workspace.AssignMeCommand.Execute(null);
        await WaitUntilAsync(async () => (await harness.Periods.GetByEntityAsync(entityId))
            .Count(period => period.IsCurrent) == 1);
        Assert.Equal(2, (await harness.Periods.GetByEntityAsync(entityId)).Count);
        await WaitUntilAsync(() => Task.FromResult(!workspace.IsBusy));

        await harness.Identity.SetAsync(harness.DefaultProject.Id, bob.Id);
        workspace.EditOverviewEntityCommand.Execute(workspace.ActiveTable.SourceItems.Single(item =>
            item.EntityId == entityId));
        await WaitUntilAsync(() => Task.FromResult(workspace.Editor.IsOpen && !workspace.Editor.IsBusy));
        workspace.Editor.AssignMeCommand.Execute(null);
        await WaitUntilAsync(() => Task.FromResult(workspace.Editor.DeveloperPicker?.SelectedIds.Contains(bob.Id) == true));
        Assert.Equal("Remove me", workspace.Editor.SelfAssignmentActionLabel);
        Assert.True(workspace.Editor.IsDirty);
        workspace.Editor.CancelCommand.Execute(null);
        Assert.Equal(2, (await harness.Periods.GetByEntityAsync(entityId)).Count);

        workspace.EditOverviewEntityCommand.Execute(workspace.ActiveTable.SourceItems.Single(item =>
            item.EntityId == entityId));
        await WaitUntilAsync(() => workspace.Editor.IsOpen && !workspace.Editor.IsBusy);
        workspace.Editor.AssignMeCommand.Execute(null);
        await WaitUntilAsync(() => workspace.Editor.DeveloperPicker?.SelectedIds.Contains(bob.Id) == true);
        workspace.Editor.AssignMeCommand.Execute(null);
        await WaitUntilAsync(() => workspace.Editor.DeveloperPicker?.SelectedIds.Contains(bob.Id) == false);
        Assert.Equal("Assign me", workspace.Editor.SelfAssignmentActionLabel);
        workspace.Editor.AssignMeCommand.Execute(null);
        await WaitUntilAsync(() => workspace.Editor.DeveloperPicker?.SelectedIds.Contains(bob.Id) == true);
        Assert.DoesNotContain(await harness.Periods.GetByEntityAsync(entityId), period =>
            period.DeveloperId == bob.Id);
        DateTimeOffset beforeSave = DateTimeOffset.UtcNow;
        workspace.Editor.SaveCommand.Execute(null);
        await WaitUntilAsync(async () => (await harness.Periods.GetByEntityAsync(entityId))
            .Any(period => period.DeveloperId == bob.Id));
        ResponsibilityPeriod savedBob = Assert.Single(await harness.Periods.GetByEntityAsync(entityId),
            period => period.DeveloperId == bob.Id);
        Assert.True(savedBob.StartedAtUtc >= beforeSave);

        await WaitUntilAsync(() => Task.FromResult(!workspace.Editor.IsOpen && !workspace.IsBusy));
        workspace.EditOverviewEntityCommand.Execute(workspace.ActiveTable.SourceItems.Single(item =>
            item.EntityId == entityId));
        await WaitUntilAsync(() => workspace.Editor.IsOpen && !workspace.Editor.IsBusy);
        Assert.Equal("Remove me", workspace.Editor.SelfAssignmentActionLabel);
        workspace.Editor.AssignMeCommand.Execute(null);
        await WaitUntilAsync(() => workspace.Editor.DeveloperPicker?.SelectedIds.Contains(bob.Id) == false);
        workspace.Editor.CancelCommand.Execute(null);
        Assert.True(Assert.Single(await harness.Periods.GetByEntityAsync(entityId),
            period => period.DeveloperId == bob.Id).IsCurrent);

        workspace.EditOverviewEntityCommand.Execute(workspace.ActiveTable.SourceItems.Single(item =>
            item.EntityId == entityId));
        await WaitUntilAsync(() => workspace.Editor.IsOpen && !workspace.Editor.IsBusy);
        workspace.Editor.AssignMeCommand.Execute(null);
        await WaitUntilAsync(() => workspace.Editor.DeveloperPicker?.SelectedIds.Contains(bob.Id) == false);
        workspace.Editor.SaveCommand.Execute(null);
        await WaitUntilAsync(async () => (await harness.Periods.GetByEntityAsync(entityId))
            .Any(period => period.DeveloperId == bob.Id && !period.IsCurrent));
        Assert.Contains(await harness.Periods.GetByEntityAsync(entityId),
            period => period.DeveloperId == alice.Id && period.IsCurrent);

        await harness.Identity.SetAsync(harness.DefaultProject.Id, null);
        Assert.True(workspace.OpenEntityDetails(entityId));
        workspace.AssignMeCommand.Execute(null);
        await WaitUntilAsync(() => Task.FromResult(workspace.HasAssignmentGuidance));
        workspace.OpenIdentitySettingsCommand.Execute(null);
        await WaitUntilAsync(() => Task.FromResult(shell.SelectedDestination == ShellDestination.Settings));
        Assert.Equal(SettingsCategory.Project, shell.SelectedSettingsCategory);
    }

    [Fact]
    public async Task DependencyGraph_FollowsTheOverviewAndOpensTheRealDetailsPane()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        await harness.AddEntityAsync(harness.DefaultTracker.Id, "customer");
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
            lastProjectId: harness.DefaultProject.Id, lastTrackerId: harness.DefaultTracker.Id),
            new RecordingDiscardConfirmation(true));
        await shell.InitializeAsync();
        Assert.True(await shell.NavigateAsync(ShellDestination.DependencyGraph));
        MainWindowViewModel workspace = Assert.IsType<MainWindowViewModel>(shell.CurrentWorkspace);
        Assert.Contains(workspace.DependencyGraph.Model.Nodes, node => node.Label == "customer");

        EntityId added = await harness.AddEntityAndReturnIdAsync(harness.DefaultTracker.Id, "invoice");
        await workspace.RefreshAsync();
        DependencyGraphNode invoice = Assert.Single(workspace.DependencyGraph.Model.Nodes,
            node => node.Label == "invoice");
        Assert.Equal(added, invoice.EntityId);
        Assert.Equal(workspace.OverviewItems.Count, workspace.DependencyGraph.Model.Nodes.Count);

        Assert.True(workspace.DependencyGraph.OpenDetails(invoice));
        Assert.Equal("invoice", workspace.SelectedEntityDetails?.SourceName);
        Assert.Equal(MainWindowTab.DependencyGraph, workspace.SelectedTab);
    }

    [Fact]
    public async Task GraphView_OpensOnTheTreeTheFirstTime()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        DependencyGraphSettingsViewModel graphSettings = new(harness.SettingsStore,
            (await harness.SettingsStore.LoadAsync()).Settings);
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
            lastProjectId: harness.DefaultProject.Id, lastTrackerId: harness.DefaultTracker.Id),
            new RecordingDiscardConfirmation(true), graphSettings);

        await shell.InitializeAsync();

        Assert.Equal(DependencyGraphView.Tree,
            Assert.IsType<MainWindowViewModel>(shell.CurrentWorkspace).DependencyGraph.View);
    }

    [Fact]
    public async Task HideNotRelevant_OpensAsSavedAndAChangeReachesTheOpenTracker()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        await harness.SettingsStore.SaveHideNotRelevantEntitiesAsync(true);
        NotRelevantSettingsViewModel notRelevant = new(harness.SettingsStore,
            (await harness.SettingsStore.LoadAsync()).Settings);
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
            lastProjectId: harness.DefaultProject.Id, lastTrackerId: harness.DefaultTracker.Id),
            new RecordingDiscardConfirmation(true), notRelevant: notRelevant);
        await shell.InitializeAsync();
        MainWindowViewModel workspace = Assert.IsType<MainWindowViewModel>(shell.CurrentWorkspace);
        Assert.True(workspace.ActiveTable.HideNotRelevant);
        Assert.True(workspace.DependencyGraph.HideNotRelevant);

        notRelevant.ToggleCommand.Execute(null);
        await WaitUntilAsync(() => !notRelevant.IsBusy && !workspace.ActiveTable.HideNotRelevant);
        Assert.False(workspace.ArchivedTable.HideNotRelevant);
        Assert.False(workspace.DependencyGraph.HideNotRelevant);
        Assert.False((await harness.SettingsStore.LoadAsync()).Settings.HideNotRelevantEntities);
    }

    [Fact]
    public async Task GraphView_OpensAsSavedAndRemembersAChangeMadeInTheGraph()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        await harness.SettingsStore.SaveDependencyGraphViewAsync(DependencyGraphView.Tree);
        DependencyGraphSettingsViewModel graphSettings = new(harness.SettingsStore,
            (await harness.SettingsStore.LoadAsync()).Settings);
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
            lastProjectId: harness.DefaultProject.Id, lastTrackerId: harness.DefaultTracker.Id),
            new RecordingDiscardConfirmation(true), graphSettings);
        await shell.InitializeAsync();
        MainWindowViewModel workspace = Assert.IsType<MainWindowViewModel>(shell.CurrentWorkspace);
        Assert.Equal(DependencyGraphView.Tree, workspace.DependencyGraph.View);

        workspace.DependencyGraph.View = DependencyGraphView.SolarSystem;
        await WaitUntilAsync(async () =>
            (await harness.SettingsStore.LoadAsync()).Settings.DependencyGraphView == DependencyGraphView.SolarSystem);
        Assert.Equal(DependencyGraphView.SolarSystem, graphSettings.View);
    }

    [Fact]
    public async Task HighlightModes_OpenAsSavedAndAChangeIsSavedPerView()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        await harness.SettingsStore.SaveDependencyHighlightModeAsync(DependencyGraphView.Tree, DependencyHighlightMode.Dependents);
        // Open on the solar system, so HighlightMode below is the solar system's.
        await harness.SettingsStore.SaveDependencyGraphViewAsync(DependencyGraphView.SolarSystem);
        DependencyGraphSettingsViewModel graphSettings = new(harness.SettingsStore,
            (await harness.SettingsStore.LoadAsync()).Settings);
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
            lastProjectId: harness.DefaultProject.Id, lastTrackerId: harness.DefaultTracker.Id),
            new RecordingDiscardConfirmation(true), graphSettings);
        await shell.InitializeAsync();
        MainWindowViewModel workspace = Assert.IsType<MainWindowViewModel>(shell.CurrentWorkspace);
        Assert.Equal(DependencyHighlightMode.Dependents, workspace.DependencyGraph.TreeHighlightMode);
        Assert.Equal(DependencyHighlightMode.Dependencies, workspace.DependencyGraph.HighlightMode);

        workspace.DependencyGraph.HighlightMode = DependencyHighlightMode.DirectLinks;
        // The settings view model takes the mode once the save has finished, after the file is written.
        await WaitUntilAsync(async () =>
            (await harness.SettingsStore.LoadAsync()).Settings.SolarHighlightMode == DependencyHighlightMode.DirectLinks &&
            graphSettings.SolarHighlightMode == DependencyHighlightMode.DirectLinks);

        EntityTrackerSettings saved = (await harness.SettingsStore.LoadAsync()).Settings;
        Assert.Equal(DependencyHighlightMode.Dependents, saved.TreeHighlightMode);
        Assert.Equal(DependencyHighlightMode.DirectLinks, graphSettings.SolarHighlightMode);
    }

    [Fact]
    public async Task GraphSettings_ReachTrackerWorkspacesAndFollowChanges()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        await harness.SettingsStore.SaveAnimateDependencyGraphAsync(false);
        DependencyGraphSettingsViewModel graphSettings = new(harness.SettingsStore,
            (await harness.SettingsStore.LoadAsync()).Settings);
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
            lastProjectId: harness.DefaultProject.Id, lastTrackerId: harness.DefaultTracker.Id),
            new RecordingDiscardConfirmation(true), graphSettings);
        await shell.InitializeAsync();
        MainWindowViewModel workspace = Assert.IsType<MainWindowViewModel>(shell.CurrentWorkspace);
        Assert.Same(graphSettings, shell.GraphSettings);
        Assert.False(workspace.DependencyGraph.IsAnimationEnabled);
        Assert.False(workspace.DependencyGraph.ShowRings);

        graphSettings.ToggleAnimationCommand.Execute(null);
        await WaitUntilAsync(() => Task.FromResult(workspace.DependencyGraph.IsAnimationEnabled && !graphSettings.IsBusy));
        graphSettings.ToggleRingsCommand.Execute(null);
        await WaitUntilAsync(() => Task.FromResult(workspace.DependencyGraph.ShowRings));
        EntityTrackerSettings saved = (await harness.SettingsStore.LoadAsync()).Settings;
        Assert.True(saved.AnimateDependencyGraph);
        Assert.True(saved.ShowDependencyGraphRings);
    }

    [Fact]
    public async Task SettingsProject_EditsLocalIdentityWithoutChangingContext()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        ProjectDeveloper alice = await harness.CreateDeveloperAsync("AL");
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(),
            new RecordingDiscardConfirmation(true));
        await shell.InitializeAsync();
        Assert.Equal(SettingsCategory.General, shell.SelectedSettingsCategory);
        Assert.False(shell.NavigateCommand.CanExecute(ShellDestination.DependencyGraph));
        Assert.Equal(Enum.GetValues<SettingsCategory>(), shell.SettingsCategories);

        Assert.True(await shell.NavigateAsync(ShellDestination.Settings));
        Assert.Null(shell.SettingsProject);
        LocalProjectIdentitySettingsViewModel identity = Assert.IsType<LocalProjectIdentitySettingsViewModel>(shell.LocalIdentity);
        Assert.False(identity.HasProject);

        shell.SettingsProject = shell.Projects.Single(project => project.Id == harness.DefaultProject.Id);
        await WaitUntilAsync(() => Task.FromResult(identity.HasAvailableDevelopers && !identity.IsBusy));
        Assert.Null(shell.SelectedProject);
        Assert.Equal(harness.DefaultProject.Name, identity.ProjectName);

        identity.SelectedDeveloper = Assert.Single(identity.AvailableDevelopers);
        await WaitUntilAsync(async () =>
            (await harness.Identity.ResolveAsync(harness.DefaultProject.Id))?.Id == alice.Id);
    }

    [Fact]
    public async Task InitializeAsync_RestoresValidContextAndUsesTypedNavigation()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        RecordingDiscardConfirmation confirmation = new(true);
        using ShellViewModel shell = harness.CreateShell(
            new EntityTrackerSettings(
                lastProjectId: harness.DefaultProject.Id,
                lastTrackerId: harness.DefaultTracker.Id),
            confirmation);

        await shell.InitializeAsync();

        Assert.Equal(harness.DefaultProject.Id, shell.SelectedProject?.Id);
        Assert.Equal(harness.DefaultTracker.Id, shell.SelectedTracker?.Id);
        Assert.Equal(ShellDestination.Overview, shell.SelectedDestination);
        Assert.True(shell.IsTrackerWorkspace);
        Assert.True(shell.NavigateCommand.CanExecute(ShellDestination.Archived));

        Assert.True(await shell.NavigateAsync(ShellDestination.Archived));
        Assert.Equal(MainWindowTab.Archived, shell.CurrentWorkspace?.SelectedTab);
        Assert.True(await shell.NavigateAsync(ShellDestination.DependencyGraph));
        Assert.Equal(MainWindowTab.DependencyGraph, shell.CurrentWorkspace?.SelectedTab);
        Assert.True(shell.IsDependencyGraph);
        Assert.True(shell.IsTrackerWorkspace);
        Assert.True(await shell.NavigateAsync(ShellDestination.Settings));
        Assert.False(shell.IsTrackerWorkspace);
        Assert.Equal(harness.DefaultTracker.Id, shell.SelectedTracker?.Id);

        Assert.True(await shell.NavigateAsync(ShellDestination.Portfolio));
        Assert.Equal(harness.DefaultProject.Id, shell.SelectedProject?.Id);
        Assert.Equal(harness.DefaultTracker.Id, shell.SelectedTracker?.Id);
        Assert.True(shell.NavigateCommand.CanExecute(ShellDestination.Overview));

        await shell.OpenProjectAsync(harness.DefaultProject.Id);
        Assert.Equal(ShellDestination.ProjectDashboard, shell.SelectedDestination);
        Assert.Equal(harness.DefaultTracker.Id, shell.SelectedTracker?.Id);
        await shell.OpenTrackerAsync(harness.DefaultTracker.Id);
        Assert.Equal(ShellDestination.Overview, shell.SelectedDestination);
    }

    [Fact]
    public async Task Sidebar_ListsDestinationsAndShowsWhatCanBeOpened()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        using ShellViewModel shell = harness.CreateShell(
            new EntityTrackerSettings(lastProjectId: harness.DefaultProject.Id),
            new RecordingDiscardConfirmation(true));
        await shell.InitializeAsync();

        Assert.Equal(
            [ShellDestination.Portfolio, ShellDestination.ProjectDashboard, ShellDestination.Overview,
             ShellDestination.DependencyGraph, ShellDestination.Archived],
            shell.SidebarItems.Select(static entry => entry.Destination));
        Assert.Equal([ShellDestination.Help, ShellDestination.Settings],
            shell.UtilityItems.Select(static entry => entry.Destination));
        Assert.Equal(ShellDestination.ProjectDashboard, shell.SelectedSidebarEntry?.Destination);
        Assert.Null(shell.SelectedUtilityEntry);

        ShellNavigationEntry overview = shell.SidebarItems.Single(entry => entry.Destination == ShellDestination.Overview);
        Assert.False(overview.IsEnabled);
        Assert.Equal("Select a Tracker to open Overview.", overview.ToolTip);

        await shell.OpenTrackerAsync(harness.DefaultTracker.Id);
        Assert.True(overview.IsEnabled);
        Assert.Equal("Overview (Ctrl+1)", overview.ToolTip);
        Assert.Same(overview, shell.SelectedSidebarEntry);

        shell.SelectedUtilityEntry = shell.UtilityItems.Single(entry => entry.Destination == ShellDestination.Help);
        await WaitUntilAsync(() => Task.FromResult(shell.SelectedDestination == ShellDestination.Help));
        Assert.Null(shell.SelectedSidebarEntry);
        Assert.Equal(ShellDestination.Help, shell.SelectedUtilityEntry?.Destination);
    }

    [Fact]
    public async Task Sidebar_ProjectPagesKeepProjectDashboardSelected()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        using ShellViewModel shell = harness.CreateShell(
            new EntityTrackerSettings(lastProjectId: harness.DefaultProject.Id),
            new RecordingDiscardConfirmation(true));
        await shell.InitializeAsync();

        Assert.True(await shell.NavigateAsync(ShellDestination.Developers));
        Assert.Equal(ShellDestination.ProjectDashboard, shell.SelectedSidebarEntry?.Destination);
    }

    [Fact]
    public async Task Sidebar_RefusedNavigationKeepsTheCurrentLocation()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        RecordingDiscardConfirmation confirmation = new(false);
        using ShellViewModel shell = harness.CreateShell(
            new EntityTrackerSettings(
                lastProjectId: harness.DefaultProject.Id,
                lastTrackerId: harness.DefaultTracker.Id),
            confirmation);
        await shell.InitializeAsync();
        MainWindowViewModel workspace = Assert.IsType<MainWindowViewModel>(shell.CurrentWorkspace);
        workspace.OpenCreateEntityCommand.Execute(null);
        workspace.ManualCreation.EntityName = "Pending entity";
        Assert.True(shell.IsModalOpen);
        Assert.True(shell.IsPageDialogOpen);

        shell.SelectedSidebarEntry = shell.SidebarItems.Single(entry => entry.Destination == ShellDestination.Archived);
        await WaitUntilAsync(() => Task.FromResult(confirmation.CallCount == 1));

        Assert.Equal(ShellDestination.Overview, shell.SelectedDestination);
        Assert.Equal(ShellDestination.Overview, shell.SelectedSidebarEntry?.Destination);
        Assert.True(workspace.ManualCreation.IsOpen);
    }

    [Fact]
    public async Task WorkspaceInitiatedTabChangesKeepShellDestinationInSync()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        using ShellViewModel shell = harness.CreateShell(
            new EntityTrackerSettings(
                lastProjectId: harness.DefaultProject.Id,
                lastTrackerId: harness.DefaultTracker.Id),
            new RecordingDiscardConfirmation(true));
        await shell.InitializeAsync();
        MainWindowViewModel workspace = Assert.IsType<MainWindowViewModel>(shell.CurrentWorkspace);

        workspace.SelectedTab = MainWindowTab.Archived;
        Assert.Equal(ShellDestination.Archived, shell.SelectedDestination);
        Assert.Same(shell.SidebarItems.Single(entry => entry.Destination == ShellDestination.Archived),
            shell.SelectedSidebarEntry);

        workspace.SelectedTab = MainWindowTab.Overview;
        Assert.Equal(ShellDestination.Overview, shell.SelectedDestination);
    }

    [Fact]
    public async Task ComparisonCellNavigation_GuardsDirtyStateAndOpensTargetDetails()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        Tracker second = await harness.TrackerManagement.CreateBlankAsync(
            harness.DefaultProject.Id,
            "Second tracker");
        await harness.AddEntityAsync(harness.DefaultTracker.Id, "First only");
        await harness.AddEntityAsync(second.Id, "Second only");
        RecordingDiscardConfirmation confirmation = new(false);
        using ShellViewModel shell = harness.CreateShell(
            new EntityTrackerSettings(
                lastProjectId: harness.DefaultProject.Id,
                lastTrackerId: harness.DefaultTracker.Id),
            confirmation);
        await shell.InitializeAsync();
        Assert.True(await shell.NavigateAsync(ShellDestination.ProjectDashboard));
        await WaitUntilAsync(() => shell.ProjectReporting?.Comparison is not null);
        Assert.Equal(2, shell.ProjectReporting!.MissingCount);
        Assert.True(shell.ProjectReporting.SelectCategoryCommand.CanExecute(
            ProjectComparisonCategory.Missing));
        shell.ProjectReporting.SelectCategoryCommand.Execute(ProjectComparisonCategory.Missing);
        await WaitUntilAsync(() =>
            shell.ProjectReporting.SelectedCategories == ProjectComparisonCategory.Missing &&
            shell.ProjectReporting.Comparison?.Rows.Count == 2);
        Assert.All(
            shell.ProjectReporting.Comparison!.Rows,
            static row => Assert.True(
                (row.Categories & ProjectComparisonCategory.Missing) != 0));
        shell.ProjectReporting.SelectCategoryCommand.Execute(ProjectComparisonCategory.Missing);
        await WaitUntilAsync(() =>
            shell.ProjectReporting.SelectedCategories == ProjectComparisonCategory.None &&
            shell.ProjectReporting.Comparison?.SelectedCategories == ProjectComparisonCategory.None);
        ProjectComparisonCell cell = shell.ProjectReporting!.Comparison!.Rows
            .Single(static row => row.DisplayName == "Second only")
            .Cells.Single(candidate => candidate.TrackerId == second.Id);

        shell.CurrentWorkspace!.ManualCreation.EntityName = "Unsaved draft";
        Assert.False(await shell.OpenComparisonCellAsync(cell));
        Assert.Equal(harness.DefaultTracker.Id, shell.SelectedTracker?.Id);
        Assert.Equal(ShellDestination.ProjectDashboard, shell.SelectedDestination);
        Assert.Equal(1, confirmation.CallCount);

        confirmation.Result = true;
        Assert.True(await shell.OpenComparisonCellAsync(cell));
        Assert.Equal(second.Id, shell.SelectedTracker?.Id);
        Assert.Equal(ShellDestination.Overview, shell.SelectedDestination);
        Assert.True(shell.CurrentWorkspace?.IsEntityDetailsOpen);
        Assert.Equal(cell.EntityId, shell.CurrentWorkspace?.SelectedEntityDetails?.EntityId);
    }

    [Fact]
    public async Task ComparisonCards_OpenOnEveryEntityAddCategoriesAndTotalClearsThem()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        Tracker second = await harness.TrackerManagement.CreateBlankAsync(
            harness.DefaultProject.Id,
            "Second tracker");
        await harness.AddEntityAsync(harness.DefaultTracker.Id, "shared");
        await harness.AddEntityAsync(second.Id, "shared");
        await harness.AddEntityAsync(harness.DefaultTracker.Id, "first_only");
        await harness.AddEntityAsync(harness.DefaultTracker.Id, "blocked", status: DevelopmentStatus.Blocked);
        await harness.AddEntityAsync(second.Id, "blocked");
        using ShellViewModel shell = harness.CreateShell(
            new EntityTrackerSettings(
                lastProjectId: harness.DefaultProject.Id,
                lastTrackerId: harness.DefaultTracker.Id),
            new RecordingDiscardConfirmation(true));
        await shell.InitializeAsync();
        Assert.True(await shell.NavigateAsync(ShellDestination.ProjectDashboard));
        ProjectDashboardViewModel reporting = shell.ProjectReporting!;

        // Like the Overview, it opens on every entity, with Total chosen.
        await WaitUntilAsync(() => reporting.Comparison?.Rows.Count == 3 && reporting.BlockedCount == 1);
        Assert.True(reporting.IsTotalSelected);
        Assert.Equal(3, reporting.TotalEntityCount);
        Assert.Equal(1, reporting.MissingCount);

        // Cards add up: Missing, then Blocked, shows the entities in either.
        reporting.SelectCategoryCommand.Execute(ProjectComparisonCategory.Missing);
        await WaitUntilAsync(() => reporting.Comparison?.SelectedCategories == ProjectComparisonCategory.Missing);
        reporting.SelectCategoryCommand.Execute(ProjectComparisonCategory.Blocked);
        await WaitUntilAsync(() =>
            reporting.Comparison?.SelectedCategories ==
                (ProjectComparisonCategory.Missing | ProjectComparisonCategory.Blocked));
        Assert.Equal(["blocked", "first_only"], reporting.Comparison!.Rows.Select(static row => row.DisplayName));
        Assert.True(reporting.IsMissingSelected);
        Assert.True(reporting.IsBlockedSelected);
        Assert.False(reporting.IsTotalSelected);

        // Choosing a card again takes its entities away.
        reporting.SelectCategoryCommand.Execute(ProjectComparisonCategory.Missing);
        await WaitUntilAsync(() => reporting.Comparison?.SelectedCategories == ProjectComparisonCategory.Blocked);
        Assert.Equal("blocked", Assert.Single(reporting.Comparison!.Rows).DisplayName);

        // Total clears every card.
        reporting.ClearCategoryCommand.Execute(null);
        await WaitUntilAsync(() =>
            reporting.Comparison?.SelectedCategories == ProjectComparisonCategory.None &&
            reporting.Comparison.Rows.Count == 3);
        Assert.True(reporting.IsTotalSelected);
        Assert.Equal("Showing all 3 entities", reporting.ComparisonSummary);

        // Search narrows by name together with the cards; Total clears only the cards.
        reporting.SearchQuery = "first";
        Assert.Equal("first_only", Assert.Single(reporting.ComparisonRows).DisplayName);
        Assert.Equal("Showing 1 of 3 entities", reporting.ComparisonSummary);
        reporting.SelectCategoryCommand.Execute(ProjectComparisonCategory.Blocked);
        await WaitUntilAsync(() =>
            reporting.Comparison?.SelectedCategories == ProjectComparisonCategory.Blocked &&
            reporting.ComparisonRows.Count == 0);
        Assert.True(reporting.ShowNoMatchingRows);
        reporting.ClearCategoryCommand.Execute(null);
        await WaitUntilAsync(() =>
            reporting.Comparison?.SelectedCategories == ProjectComparisonCategory.None &&
            reporting.ComparisonRows.Count == 1);
        Assert.Equal("first", reporting.SearchQuery);
        Assert.False(reporting.ShowNoMatchingRows);
    }

    [Fact]
    public async Task InitializeAsync_InvalidSavedContextFallsBackToPortfolioAndClearsIt()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        using ShellViewModel shell = harness.CreateShell(
            new EntityTrackerSettings(
                lastProjectId: ProjectId.New(),
                lastTrackerId: TrackerId.New()),
            new RecordingDiscardConfirmation(true));

        await shell.InitializeAsync();

        Assert.Equal(ShellDestination.Portfolio, shell.SelectedDestination);
        Assert.Null(shell.SelectedProject);
        Assert.Null(shell.SelectedTracker);
        SettingsLoadResult persisted = await harness.SettingsStore.LoadAsync();
        Assert.Null(persisted.Settings.LastProjectId);
        Assert.Null(persisted.Settings.LastTrackerId);
    }

    [Fact]
    public async Task TrackerSwitch_CarriesAnOpenSearchToTheNextTracker()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        Tracker second = await harness.TrackerManagement.CreateBlankAsync(harness.DefaultProject.Id, "Second tracker");
        await harness.AddEntityAsync(harness.DefaultTracker.Id, "legal_entity");
        await harness.AddEntityAsync(second.Id, "legalEntityType");
        await harness.AddEntityAsync(second.Id, "invoice");
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
            lastProjectId: harness.DefaultProject.Id, lastTrackerId: harness.DefaultTracker.Id),
            new RecordingDiscardConfirmation(true));
        await shell.InitializeAsync();
        MainWindowViewModel first = Assert.IsType<MainWindowViewModel>(shell.CurrentWorkspace);
        first.ActiveTable.OpenSearchCommand.Execute(null);
        first.ActiveTable.SearchQuery = "legalentity";
        first.DependencyGraph.SearchText = "legal";

        Assert.True(await shell.SelectTrackerAsync(shell.Trackers.Single(item => item.Id == second.Id)));

        MainWindowViewModel next = Assert.IsType<MainWindowViewModel>(shell.CurrentWorkspace);
        Assert.NotSame(first, next);
        Assert.True(next.ActiveTable.IsSearchOpen);
        Assert.Equal("legalentity", next.ActiveTable.SearchQuery);
        // Filtered straight away, without waiting for the search's short typing delay.
        Assert.Equal(["legalEntityType"], next.ActiveTable.Items.Select(row => row.SourceName));
        Assert.Equal("legal", next.DependencyGraph.SearchText);
        Assert.False(next.DependencyGraph.IsSuggestionsOpen);

        next.ActiveTable.SearchQuery = "invoice";
        await WaitUntilAsync(() => !next.ActiveTable.IsSearchPending);
        Assert.True(await shell.SelectTrackerAsync(shell.Trackers.Single(item => item.Id == harness.DefaultTracker.Id)));
        Assert.Same(first, shell.CurrentWorkspace);
        Assert.Equal("invoice", first.ActiveTable.SearchQuery);
        Assert.Empty(first.ActiveTable.Items);
    }

    [Fact]
    public async Task TrackerSwitch_CarriesClearedSearchToACachedWorkspace()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        Tracker second = await harness.TrackerManagement.CreateBlankAsync(harness.DefaultProject.Id, "Second tracker");
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
            lastProjectId: harness.DefaultProject.Id, lastTrackerId: harness.DefaultTracker.Id),
            new RecordingDiscardConfirmation(true));
        await shell.InitializeAsync();
        MainWindowViewModel first = Assert.IsType<MainWindowViewModel>(shell.CurrentWorkspace);
        Tracker secondSelection = shell.Trackers.Single(item => item.Id == second.Id);
        Tracker firstSelection = shell.Trackers.Single(item => item.Id == harness.DefaultTracker.Id);
        Assert.True(await shell.SelectTrackerAsync(secondSelection));
        MainWindowViewModel next = Assert.IsType<MainWindowViewModel>(shell.CurrentWorkspace);
        next.ArchivedTable.OpenSearchCommand.Execute(null);
        next.ArchivedTable.SearchQuery = "kept";
        Assert.True(await shell.SelectTrackerAsync(firstSelection));
        first.ArchivedTable.CloseSearchCommand.Execute(null);

        Assert.True(await shell.SelectTrackerAsync(secondSelection));

        Assert.False(next.ArchivedTable.IsSearchOpen);
        Assert.Equal(string.Empty, next.ArchivedTable.SearchQuery);
    }

    [Fact]
    public async Task TrackerSwitch_AppliesCurrentFiltersAndSortToNewAndCachedWorkspaces()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        Tracker second = await harness.TrackerManagement.CreateBlankAsync(harness.DefaultProject.Id, "Second tracker");
        await harness.AddEntityAsync(harness.DefaultTracker.Id, "first");
        await harness.AddEntityAsync(second.Id, "second");
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
            lastProjectId: harness.DefaultProject.Id, lastTrackerId: harness.DefaultTracker.Id),
            new RecordingDiscardConfirmation(true));
        await shell.InitializeAsync();
        MainWindowViewModel first = Assert.IsType<MainWindowViewModel>(shell.CurrentWorkspace);
        first.ActiveTable.SetSingleStatusFilter(DevelopmentStatus.InProgress);
        first.ActiveTable.WorkStatusFilter!.SortDescendingCommand.Execute(null);
        first.ArchivedTable.SetSingleStatusFilter(DevelopmentStatus.Reconciled);
        first.ArchivedTable.StatusFilter.SortAscendingCommand.Execute(null);

        Assert.True(await shell.SelectTrackerAsync(shell.Trackers.Single(item => item.Id == second.Id)));
        MainWindowViewModel next = Assert.IsType<MainWindowViewModel>(shell.CurrentWorkspace);
        Assert.True(next.ActiveTable.IncludesStatus(DevelopmentStatus.InProgress));
        Assert.Equal(first.ActiveTable.Sort, next.ActiveTable.Sort);
        Assert.Empty(next.ActiveTable.Items);
        Assert.True(next.ArchivedTable.IncludesStatus(DevelopmentStatus.Reconciled));
        Assert.Equal(first.ArchivedTable.Sort, next.ArchivedTable.Sort);

        next.ActiveTable.ClearAllFiltersCommand.Execute(null);
        next.ArchivedTable.ClearAllFiltersCommand.Execute(null);
        Assert.True(await shell.SelectTrackerAsync(shell.Trackers.Single(item => item.Id == harness.DefaultTracker.Id)));
        Assert.Same(first, shell.CurrentWorkspace);
        Assert.False(first.ActiveTable.HasFiltersOrSort);
        Assert.False(first.ArchivedTable.HasFiltersOrSort);
        Assert.Equal("first", Assert.Single(first.ActiveTable.Items).SourceName);

        first.ActiveTable.SetSingleStatusFilter(DevelopmentStatus.Reconciled);
        Assert.True(await shell.SelectTrackerAsync(null));
        Assert.Null(shell.CurrentWorkspace);
        Assert.True(await shell.SelectTrackerAsync(shell.Trackers.Single(item => item.Id == second.Id)));
        Assert.True(next.ActiveTable.IncludesStatus(DevelopmentStatus.Reconciled));
        Assert.Empty(next.ActiveTable.Items);
    }

    [Fact]
    public async Task ProjectReport_ExportsTheChosenTrackersForTheClientWithoutInternalNotes()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        Tracker second = await harness.TrackerManagement.CreateBlankAsync(harness.DefaultProject.Id, "Second tracker");
        Tracker third = await harness.TrackerManagement.CreateBlankAsync(harness.DefaultProject.Id, "Third tracker");
        await harness.AddEntityAsync(harness.DefaultTracker.Id, "customer_account",
            notes: "Internal: vendor contract expires", filterActive: "Only active customers",
            sharedNotes: "Agreed: migrate in June");
        await harness.AddEntityAsync(second.Id, "invoice_line");
        await harness.AddEntityAsync(third.Id, "not_in_the_report");
        string exportPath = Path.Combine(Path.GetTempPath(), $"report-{Guid.NewGuid():N}.html");
        harness.ReportFiles.ExportPath = exportPath;
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
            lastProjectId: harness.DefaultProject.Id, lastTrackerId: harness.DefaultTracker.Id),
            new RecordingDiscardConfirmation(true));
        await shell.InitializeAsync();
        try
        {
            Assert.True(await shell.NavigateAsync(ShellDestination.ProjectReport));
            ProjectReportViewModel report = Assert.IsType<ProjectReportViewModel>(shell.ProjectReport);
            Assert.True(shell.IsProjectReport);
            Assert.Equal(3, report.Trackers.Count);
            report.Trackers.Single(choice => choice.Tracker.Id == third.Id).IsSelected = false;

            report.ExportCommand.Execute(null);
            // The success notice is posted once the file has been written completely.
            await WaitUntilAsync(() => Task.FromResult(shell.Notifications.Items.Any(item => item.Title == "Project report")));

            string html = await File.ReadAllTextAsync(exportPath);
            Assert.Contains("customer_account", html, StringComparison.Ordinal);
            Assert.Contains("invoice_line", html, StringComparison.Ordinal);
            Assert.Contains("Only active customers", html, StringComparison.Ordinal);
            Assert.Contains("Agreed: migrate in June", html, StringComparison.Ordinal);
            Assert.DoesNotContain("not_in_the_report", html, StringComparison.Ordinal);
            Assert.DoesNotContain("vendor contract", html, StringComparison.Ordinal);
            // Each chosen Tracker is a scope of its own, and the unchosen one isn't; the report has no
            // dependency graph or ready vs waiting chart, and explains its figures (#178).
            Assert.Contains("\"" + EntityTracker.Reporting.ProjectReports.ReportContext.ScopeKey(second.Id) + "\"", html, StringComparison.Ordinal);
            Assert.DoesNotContain("\"kind\":\"graph\"", html, StringComparison.Ordinal);
            Assert.DoesNotContain("\"ready-vs-blocked\"", html, StringComparison.Ordinal);
            Assert.Contains("technical implementation only", html, StringComparison.Ordinal);
            Assert.DoesNotContain(EntityTracker.Reporting.ProjectReports.ReportContext.ScopeKey(third.Id), html, StringComparison.Ordinal);
            Assert.Contains("Client report", harness.ReportFiles.SuggestedName, StringComparison.Ordinal);
            Assert.Contains(shell.Notifications.Items, item => item.Title == "Project report" && item.Kind == NotificationKind.Success);

            report.Audience = EntityTracker.Reporting.ProjectReports.ReportAudience.Internal;
            report.PreviewCommand.Execute(null);
            await WaitUntilAsync(() => Task.FromResult(harness.ReportFiles.PreviewHtml is not null));
            Assert.Contains("vendor contract", harness.ReportFiles.PreviewHtml, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(exportPath);
        }
    }

    [Fact]
    public async Task ProjectReport_TheReportsProgressLinesStartFromReportForAndGoIntoTheReport()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        await harness.AddEntityAsync(harness.DefaultTracker.Id, "customer_account");
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
            lastProjectId: harness.DefaultProject.Id, lastTrackerId: harness.DefaultTracker.Id),
            new RecordingDiscardConfirmation(true));
        await shell.InitializeAsync();
        Assert.True(await shell.NavigateAsync(ShellDestination.ProjectReport));
        ProjectReportViewModel report = shell.ProjectReport!;
        await WaitUntilAsync(() => Task.FromResult(report.Charts.HasHistoricalData && !report.Charts.IsBusy));

        // A client report starts with two lines, the team's with all five.
        Assert.Equal(EntityTracker.Reporting.ProgressOverTimeLines.Client, report.SelectedReportLines);
        report.Audience = EntityTracker.Reporting.ProjectReports.ReportAudience.Internal;
        Assert.Equal(EntityTracker.Reporting.ProgressOverTimeLines.All, report.SelectedReportLines);
        report.Audience = EntityTracker.Reporting.ProjectReports.ReportAudience.Client;
        report.ReportLines.Single(line => line.Name == "Blocked").IsIncluded = true;

        EntityTracker.Reporting.ProjectReports.ProjectReport built = await report.BuildAsync();
        EntityTracker.Reporting.ProjectReports.ChartSection progress = built.Sections
            .OfType<EntityTracker.Reporting.ProjectReports.ChartSection>()
            .Single(section => section.Title == EntityTracker.Reporting.ProgressChartPresentationBuilder.GetTitle(
                EntityTracker.Reporting.ProgressChartKind.ImplementedOverTime));
        Assert.Equal(["Implemented", "Blocked", "Active entities"],
            progress.ByScope.Values.First().Series.Select(series => series.Name));
        // The page's own chart keeps all five lines.
        Assert.Equal(5, report.Charts.Presentation.ImplementedSeries.Length);

        // Without a line the report can't be made, and the page says why.
        foreach (ChartLineOption line in report.ReportLines) line.IsIncluded = false;
        Assert.True(report.HasReportLinesError);
        Assert.Equal("Choose at least one line.", report.ReportLinesMessage);
        Assert.False(report.ExportCommand.CanExecute(null));
        Assert.False(report.PreviewCommand.CanExecute(null));
    }

    [Fact]
    public async Task ProjectReport_LeavesNotRelevantEntitiesOutUntilTheyAreIncluded()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        await harness.AddEntityAsync(harness.DefaultTracker.Id, "customer_account");
        await harness.AddEntityAsync(harness.DefaultTracker.Id, "legacy_fax", status: DevelopmentStatus.NotRelevant);
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
            lastProjectId: harness.DefaultProject.Id, lastTrackerId: harness.DefaultTracker.Id),
            new RecordingDiscardConfirmation(true));
        await shell.InitializeAsync();
        Assert.True(await shell.NavigateAsync(ShellDestination.ProjectReport));
        ProjectReportViewModel report = shell.ProjectReport!;

        // Off for the client and for the team.
        Assert.False(report.IncludeNotRelevant);
        Assert.Equal(["customer_account"], await EntitiesAsync());
        report.Audience = EntityTracker.Reporting.ProjectReports.ReportAudience.Internal;
        Assert.False(report.IncludeNotRelevant);
        Assert.Equal(["customer_account"], await EntitiesAsync());

        report.IncludeNotRelevant = true;
        Assert.Equal(["customer_account", "legacy_fax"], await EntitiesAsync());
        report.Audience = EntityTracker.Reporting.ProjectReports.ReportAudience.Client;
        Assert.True(report.IncludeNotRelevant);

        async Task<IEnumerable<string>> EntitiesAsync() => (await report.BuildAsync()).Sections
            .OfType<EntityTracker.Reporting.ProjectReports.TableSection>().Single()
            .Rows.Select(row => row["entity"]).Order(StringComparer.Ordinal);
    }

    [Fact]
    public async Task ProjectReport_ChartLinesStartFromTheReportsAudienceAndCancelExportsNothing()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        await harness.AddEntityAsync(harness.DefaultTracker.Id, "customer_account");
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
            lastProjectId: harness.DefaultProject.Id, lastTrackerId: harness.DefaultTracker.Id),
            new RecordingDiscardConfirmation(true));
        await shell.InitializeAsync();
        Assert.True(await shell.NavigateAsync(ShellDestination.ProjectReport));
        ProjectReportViewModel report = shell.ProjectReport!;
        ProjectProgressChartsViewModel charts = report.Charts;
        await WaitUntilAsync(() => Task.FromResult(charts.HasHistoricalData && !charts.IsBusy));

        report.Audience = EntityTracker.Reporting.ProjectReports.ReportAudience.Internal;
        charts.CopyChartCommand.Execute(EntityTracker.Reporting.ProgressChartKind.ImplementedOverTime);
        Assert.Equal("Copy image", charts.LineChoice.Title);
        Assert.Equal(EntityTracker.Reporting.ProgressOverTimeLines.All, charts.LineChoice.Selected);
        foreach (ChartLineOption line in charts.LineChoice.Lines) line.IsIncluded = false;
        Assert.False(charts.LineChoice.ConfirmCommand.CanExecute(null));

        charts.LineChoice.CancelCommand.Execute(null);
        Assert.False(charts.LineChoice.IsOpen);
        Assert.False(shell.IsModalOpen);
        Assert.Null(harness.ReportFiles.CopiedChart);
    }

    [Fact]
    public async Task ProjectReport_SavesAndCopiesChartImagesForTheChosenTrackers()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        await harness.AddEntityAsync(harness.DefaultTracker.Id, "customer_account");
        string chartPath = Path.Combine(Path.GetTempPath(), $"chart-{Guid.NewGuid():N}.png");
        harness.ReportFiles.ChartPath = chartPath;
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
            lastProjectId: harness.DefaultProject.Id, lastTrackerId: harness.DefaultTracker.Id),
            new RecordingDiscardConfirmation(true));
        await shell.InitializeAsync();
        try
        {
            Assert.True(await shell.NavigateAsync(ShellDestination.ProjectReport));
            ProjectProgressChartsViewModel charts = shell.ProjectReport!.Charts;
            await WaitUntilAsync(() => Task.FromResult(charts.HasHistoricalData && !charts.IsBusy));
            Assert.NotNull(charts.Presentation);
            Assert.NotEmpty(charts.Presentation!.ImplementedSeries);

            // Progress over time first asks which lines the image shows, starting from a client's two lines.
            charts.SaveChartCommand.Execute(EntityTracker.Reporting.ProgressChartKind.ImplementedOverTime);
            Assert.True(charts.LineChoice.IsOpen);
            Assert.Equal("Save image", charts.LineChoice.Title);
            Assert.Equal(EntityTracker.Reporting.ProgressOverTimeLines.Client, charts.LineChoice.Selected);
            Assert.True(shell.IsModalOpen);
            charts.LineChoice.Lines.Single(line => line.Name == "Blocked").IsIncluded = true;
            charts.LineChoice.ConfirmCommand.Execute(null);
            Assert.False(charts.LineChoice.IsOpen);
            await WaitUntilAsync(() => Task.FromResult(shell.Notifications.Items.Any(item => item.Title == "Chart image")));

            Assert.Contains(shell.Notifications.Items, item => item.Title == "Chart image" && item.Kind == NotificationKind.Success);
            // Named after the Project, the chart and the date of its data.
            Assert.Matches(@"-progress-over-time-[0-9]{8}\.png$", harness.ReportFiles.SuggestedChartName);
            Assert.Equal([0x89, 0x50, 0x4E, 0x47], (await File.ReadAllBytesAsync(chartPath)).Take(4).ToArray());

            // The other charts have no lines to choose, so they copy at once.
            charts.CopyChartCommand.Execute(EntityTracker.Reporting.ProgressChartKind.CurrentStatus);
            Assert.False(charts.LineChoice.IsOpen);
            await WaitUntilAsync(() => Task.FromResult(harness.ReportFiles.CopiedChart is not null));
            Assert.Equal(0x89, harness.ReportFiles.CopiedChart![0]);
        }
        finally
        {
            File.Delete(chartPath);
        }
    }

    [Fact]
    public async Task ProjectReport_ChartsShowAllChosenTrackersOrOneAndFollowTheTicks()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        Tracker second = await harness.TrackerManagement.CreateBlankAsync(harness.DefaultProject.Id, "Second tracker");
        await harness.AddEntityAsync(harness.DefaultTracker.Id, "customer_account");
        await harness.AddEntityAsync(second.Id, "invoice_line");
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
            lastProjectId: harness.DefaultProject.Id, lastTrackerId: harness.DefaultTracker.Id),
            new RecordingDiscardConfirmation(true));
        await shell.InitializeAsync();
        Assert.True(await shell.NavigateAsync(ShellDestination.ProjectReport));
        ProjectReportViewModel report = shell.ProjectReport!;
        ProjectProgressChartsViewModel charts = report.Charts;
        await WaitUntilAsync(() => Task.FromResult(charts.Presentation is not null && !charts.IsBusy));

        Assert.Equal(["All chosen Trackers", "Second tracker"],
            charts.ScopeOptions.Select(option => option.Name).Where(name => name != harness.DefaultTracker.Name));
        Assert.Equal(3, charts.ScopeOptions.Count);
        Assert.Null(charts.SelectedScope.Tracker);

        charts.SelectedScope = charts.ScopeOptions.Single(option => option.Tracker?.Id == second.Id);
        await WaitUntilAsync(() => Task.FromResult(!charts.IsBusy));
        Assert.Equal(second.Id, charts.SelectedScope.Tracker?.Id);

        // Unticking the shown Tracker goes back to all chosen Trackers; one Tracker left needs no choice.
        report.Trackers.Single(choice => choice.Tracker.Id == second.Id).IsSelected = false;
        Assert.Null(charts.SelectedScope.Tracker);
        Assert.Single(charts.ScopeOptions);
        await WaitUntilAsync(() => Task.FromResult(!charts.IsBusy && charts.Presentation is not null));
    }

    [Fact]
    public async Task ProjectReport_CustomRangeStartsAtTheLast30DaysAndMustBeValid()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        await harness.AddEntityAsync(harness.DefaultTracker.Id, "customer_account");
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
            lastProjectId: harness.DefaultProject.Id, lastTrackerId: harness.DefaultTracker.Id),
            new RecordingDiscardConfirmation(true));
        await shell.InitializeAsync();
        Assert.True(await shell.NavigateAsync(ShellDestination.ProjectReport));
        ProjectReportViewModel report = shell.ProjectReport!;

        report.Range = ProgressRangePreset.Custom;

        Assert.True(report.IsCustomRange);
        Assert.Equal(DateTime.Today, report.CustomTo);
        Assert.Equal(DateTime.Today.AddDays(-30), report.CustomFrom);
        Assert.True(report.ExportCommand.CanExecute(null));

        report.CustomFrom = DateTime.Today.AddDays(1);
        Assert.True(report.HasRangeValidationError);
        Assert.False(report.ExportCommand.CanExecute(null));
        Assert.Null(report.Charts.Presentation);

        report.CustomFrom = DateTime.Today.AddDays(-7);
        Assert.False(report.HasRangeValidationError);
        Assert.True(report.PreviewCommand.CanExecute(null));
        report.PreviewCommand.Execute(null);
        await WaitUntilAsync(() => Task.FromResult(harness.ReportFiles.PreviewHtml is not null));
    }

    [Fact]
    public void TheShellNoLongerOffersTheTrackerReportsPage()
    {
        Assert.DoesNotContain(Enum.GetNames<ShellDestination>(), name => name == "Reports");
        Assert.DoesNotContain(Enum.GetNames<MainWindowTab>(), name => name == "Reports");
    }

    [Fact]
    public async Task ProjectReport_NeedsAtLeastOneTracker()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
            lastProjectId: harness.DefaultProject.Id, lastTrackerId: harness.DefaultTracker.Id),
            new RecordingDiscardConfirmation(true));
        await shell.InitializeAsync();
        Assert.True(await shell.NavigateAsync(ShellDestination.ProjectReport));
        ProjectReportViewModel report = shell.ProjectReport!;

        report.SelectNoneCommand.Execute(null);

        Assert.False(report.HasSelection);
        Assert.False(report.ExportCommand.CanExecute(null));
        Assert.False(report.PreviewCommand.CanExecute(null));
        Assert.Equal("No Tracker selected · Client report", report.IncludedSummary);
        report.SelectAllCommand.Execute(null);
        Assert.True(report.ExportCommand.CanExecute(null));
    }

    [Fact]
    public async Task OverviewExport_StatesItsRowsAndInternalContentBeforeChoosingAFormat()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        await harness.AddEntityAsync(harness.DefaultTracker.Id, "customer");
        await harness.AddEntityAsync(harness.DefaultTracker.Id, "invoice");
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
            lastProjectId: harness.DefaultProject.Id, lastTrackerId: harness.DefaultTracker.Id),
            new RecordingDiscardConfirmation(true));
        await shell.InitializeAsync();
        MainWindowViewModel workspace = Assert.IsType<MainWindowViewModel>(shell.CurrentWorkspace);

        Assert.StartsWith("The 2 shown entities, with internal notes and developer names.",
            workspace.ExportScopeSummary, StringComparison.Ordinal);
        Assert.Contains("Project report", workspace.ExportScopeSummary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TrackerSwitch_CarriesCurrentSearchClearsSelectionAndGuardsDirtyWork()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        Tracker second = await harness.TrackerManagement.CreateBlankAsync(
            harness.DefaultProject.Id,
            "Second tracker");
        await harness.AddEntityAsync(harness.DefaultTracker.Id, "First entity");
        await harness.AddEntityAsync(second.Id, "Second entity");
        RecordingDiscardConfirmation confirmation = new(false);
        using ShellViewModel shell = harness.CreateShell(
            new EntityTrackerSettings(
                lastProjectId: harness.DefaultProject.Id,
                lastTrackerId: harness.DefaultTracker.Id),
            confirmation);
        await shell.InitializeAsync();
        Assert.Empty(shell.Notifications.Items);
        MainWindowViewModel firstWorkspace = Assert.IsType<MainWindowViewModel>(
            shell.CurrentWorkspace);
        firstWorkspace.ActiveTable.SearchQuery = "First";
        firstWorkspace.UpdateOverviewSelection(firstWorkspace.OverviewItems);
        firstWorkspace.ManualCreation.EntityName = "Unfinished entity";
        Tracker secondSelection = shell.Trackers.Single(item => item.Id == second.Id);

        Assert.False(await shell.SelectTrackerAsync(secondSelection));
        Assert.Equal(harness.DefaultTracker.Id, shell.SelectedTracker?.Id);
        Assert.True(firstWorkspace.HasUnsavedWork);
        Assert.Equal(1, confirmation.CallCount);

        confirmation.Result = true;
        Assert.True(await shell.SelectTrackerAsync(secondSelection));
        Assert.False(firstWorkspace.HasUnsavedWork);
        Assert.Equal(0, firstWorkspace.SelectedActiveEntityCount);
        MainWindowViewModel secondWorkspace = Assert.IsType<MainWindowViewModel>(
            shell.CurrentWorkspace);
        secondWorkspace.ActiveTable.SearchQuery = "Second";

        Tracker firstSelection = shell.Trackers.Single(
            item => item.Id == harness.DefaultTracker.Id);
        Assert.True(await shell.SelectTrackerAsync(firstSelection));
        Assert.Same(firstWorkspace, shell.CurrentWorkspace);
        Assert.Equal("Second", firstWorkspace.ActiveTable.SearchQuery);
        Assert.Equal("Second", secondWorkspace.ActiveTable.SearchQuery);
    }

    [Fact]
    public async Task HelpNavigation_GuardsAndDiscardsAnUnsavedNewEntity()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        RecordingDiscardConfirmation confirmation = new(false);
        using ShellViewModel shell = harness.CreateShell(
            new EntityTrackerSettings(
                lastProjectId: harness.DefaultProject.Id,
                lastTrackerId: harness.DefaultTracker.Id),
            confirmation);
        await shell.InitializeAsync();
        MainWindowViewModel workspace = Assert.IsType<MainWindowViewModel>(shell.CurrentWorkspace);
        workspace.OpenCreateEntityCommand.Execute(null);
        workspace.ManualCreation.EntityName = "Pending entity";
        Assert.True(workspace.HasUnsavedWork);

        Assert.False(await shell.NavigateAsync(ShellDestination.Help));
        Assert.Equal(ShellDestination.Overview, shell.SelectedDestination);
        Assert.True(workspace.ManualCreation.IsOpen);
        Assert.True(workspace.HasUnsavedWork);

        confirmation.Result = true;
        Assert.True(await shell.NavigateAsync(ShellDestination.Help));
        Assert.Equal(ShellDestination.Help, shell.SelectedDestination);
        Assert.False(workspace.HasUnsavedWork);
        Assert.False(workspace.ManualCreation.IsOpen);
        Assert.Equal(2, confirmation.CallCount);
    }

    [Fact]
    public async Task CatalogDialogs_ValidateReservedNamesCancelSafelyAndRequireExactPurgeName()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        using ShellViewModel shell = harness.CreateShell(
            new EntityTrackerSettings(),
            new RecordingDiscardConfirmation(true));
        CatalogManagementViewModel catalog = shell.Catalog;
        int initialProjectCount = await harness.GetProjectCountAsync();

        catalog.OpenCreateProject();
        catalog.Name = $" {harness.DefaultProject.Name.ToUpperInvariant()} ";
        catalog.SubmitNameCommand.Execute(null);
        await WaitUntilAsync(() => catalog.ErrorMessage is not null);

        Assert.Contains("reserved", catalog.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(initialProjectCount, await harness.GetProjectCountAsync());

        catalog.CancelCommand.Execute(null);
        Assert.False(catalog.IsOpen);
        catalog.OpenCreateProject();
        catalog.Name = "Canceled project";
        catalog.CancelCommand.Execute(null);
        Assert.Equal(initialProjectCount, await harness.GetProjectCountAsync());

        await catalog.RequestPurgeAsync(harness.DefaultProject);
        catalog.TypedConfirmation = harness.DefaultProject.Name.ToUpperInvariant();
        Assert.False(catalog.ConfirmPurgeCommand.CanExecute(null));
        catalog.TypedConfirmation = harness.DefaultProject.Name;
        Assert.True(catalog.ConfirmPurgeCommand.CanExecute(null));
        catalog.CancelCommand.Execute(null);

        Assert.Equal(initialProjectCount, await harness.GetProjectCountAsync());
    }

    [Fact]
    public async Task DefaultNamePrompt_IdentifiesEachRemainingDefaultAndClearsAfterBothRenames()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        using ShellViewModel shell = harness.CreateShell(
            new EntityTrackerSettings(
                lastProjectId: harness.DefaultProject.Id,
                lastTrackerId: harness.DefaultTracker.Id),
            new RecordingDiscardConfirmation(true));
        await shell.InitializeAsync();

        Assert.True(shell.ShowDefaultNamePrompt);
        Assert.Contains("Tracker", shell.DefaultNamePromptMessage, StringComparison.Ordinal);
        Assert.Equal("Rename tracker", shell.DefaultNamePromptActionLabel);

        shell.Catalog.OpenRenameTracker(shell.SelectedTracker!);
        shell.Catalog.Name = "Named tracker";
        shell.Catalog.SubmitNameCommand.Execute(null);
        await WaitUntilAsync(() =>
            shell.SelectedTracker?.Name == "Named tracker" &&
            !shell.IsBusy &&
            !shell.Catalog.IsBusy);

        Assert.True(shell.ShowDefaultNamePrompt);
        Assert.Contains("Project", shell.DefaultNamePromptMessage, StringComparison.Ordinal);
        Assert.Equal("Rename project", shell.DefaultNamePromptActionLabel);

        shell.Catalog.OpenRenameProject(shell.SelectedProject!);
        shell.Catalog.Name = "Named project";
        shell.Catalog.SubmitNameCommand.Execute(null);
        await WaitUntilAsync(() =>
            shell.SelectedProject?.Name == "Named project" &&
            !shell.IsBusy &&
            !shell.Catalog.IsBusy);

        Assert.False(shell.ShowDefaultNamePrompt);
        Assert.Equal(string.Empty, shell.DefaultNamePromptMessage);
    }

    [Fact]
    public async Task TrackerRecycleAndRestore_ReturnToOwningProjectDashboard()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        await harness.TrackerManagement.CreateBlankAsync(
            harness.DefaultProject.Id,
            "Second tracker");
        using ShellViewModel shell = harness.CreateShell(
            new EntityTrackerSettings(
                lastProjectId: harness.DefaultProject.Id,
                lastTrackerId: harness.DefaultTracker.Id),
            new RecordingDiscardConfirmation(true));
        await shell.InitializeAsync();
        await shell.NavigateAsync(ShellDestination.ProjectDashboard);

        shell.Catalog.RequestRecycle(shell.SelectedTracker!);
        shell.Catalog.ConfirmRecycleCommand.Execute(null);
        await WaitUntilAsync(() =>
            !shell.Catalog.IsOpen &&
            !shell.IsBusy &&
            shell.SelectedDestination == ShellDestination.ProjectDashboard &&
            shell.SelectedTracker is null &&
            shell.ProjectDashboard?.Trackers.Count == 1);

        Assert.Equal(harness.DefaultProject.Id, shell.SelectedProject?.Id);

        await shell.Catalog.OpenRecycleBinAsync(shell.SelectedProject);
        Tracker recycled = Assert.Single(shell.Catalog.RecycledTrackers);
        await shell.Catalog.RestoreAsync(recycled);
        await WaitUntilAsync(() =>
            !shell.Catalog.IsOpen &&
            !shell.IsBusy &&
            shell.SelectedDestination == ShellDestination.ProjectDashboard &&
            shell.ProjectDashboard?.Trackers.Count == 2);

        Assert.Equal(harness.DefaultProject.Id, shell.SelectedProject?.Id);
        Assert.Null(shell.SelectedTracker);
    }

    [Fact]
    public async Task Rename_KeepsProgressAndDependenciesThatNameTheEntity()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        TrackerId trackerId = harness.DefaultTracker.Id;
        await harness.AddEntityAsync(trackerId, "custmer", notes: "Checked with finance");
        EntityId invoice = await harness.AddEntityAndReturnIdAsync(trackerId, "invoice");
        await harness.AddDependencyByNameAsync(trackerId, invoice, "custmer");
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
            lastProjectId: harness.DefaultProject.Id, lastTrackerId: trackerId),
            new RecordingDiscardConfirmation(true));
        await shell.InitializeAsync();
        MainWindowViewModel workspace = Assert.IsType<MainWindowViewModel>(shell.CurrentWorkspace);

        workspace.EditOverviewEntityCommand.Execute(workspace.ActiveTable.SourceItems.Single(item =>
            item.SourceName == "custmer"));
        await WaitUntilAsync(() => workspace.Editor.IsOpen && !workspace.Editor.IsBusy);
        workspace.Editor.EditedName = "invoice";
        await WaitUntilAsync(() => workspace.Editor.HasNameError);
        Assert.False(workspace.Editor.SaveCommand.CanExecute(null));
        workspace.Editor.EditedName = "customer";
        Assert.True(workspace.Editor.SaveCommand.CanExecute(null));
        workspace.Editor.SaveCommand.Execute(null);
        await WaitUntilAsync(() => !workspace.Editor.IsOpen && !workspace.IsBusy &&
            workspace.ActiveTable.SourceItems.Any(item => item.SourceName == "customer"));

        Assert.DoesNotContain(workspace.ActiveTable.SourceItems, item => item.SourceName == "custmer");
        Assert.True(workspace.OpenEntityDetails(
            workspace.ActiveTable.SourceItems.Single(item => item.SourceName == "customer").EntityId));
        Assert.Equal("Checked with finance", workspace.SelectedEntityDetails?.Notes);
        workspace.EditOverviewEntityCommand.Execute(workspace.ActiveTable.SourceItems.Single(item =>
            item.EntityId == invoice));
        await WaitUntilAsync(() => workspace.Editor.IsOpen && !workspace.Editor.IsBusy);
        Assert.Equal("customer", Assert.Single(workspace.Editor.Dependencies).SourceName);
        workspace.Editor.CancelCommand.Execute(null);
    }

    private static Task WaitUntilAsync(Func<bool> condition,
        [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string description = "") =>
        TestWait.UntilAsync(condition, description);

    private static Task WaitUntilAsync(Func<Task<bool>> condition,
        [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string description = "") =>
        TestWait.UntilAsync(condition, description);

    /// <summary>Saves exported and previewed reports in memory instead of on disk or in a browser.</summary>
    private sealed class RecordingReportFiles : IProjectReportFiles
    {
        public string? ExportPath { get; set; }
        public string? SuggestedName { get; private set; }
        public string? PreviewHtml { get; private set; }

        public string? SelectExportPath(string suggestedFileName)
        {
            SuggestedName = suggestedFileName;
            return ExportPath;
        }

        public void OpenPreview(string html, string fileName) => PreviewHtml = html;

        public string? ChartPath { get; set; }
        public string? SuggestedChartName { get; private set; }
        public byte[]? CopiedChart { get; private set; }

        public string? SelectChartPath(string suggestedFileName)
        {
            SuggestedChartName = suggestedFileName;
            return ChartPath;
        }

        public void CopyChart(byte[] png) => CopiedChart = png;
    }

    [Fact]
    public async Task Schemas_AreCreatedEditedAndRecycledFromTheirPages()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        RecordingDiscardConfirmation confirmation = new(false);
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
            lastProjectId: harness.DefaultProject.Id), confirmation);
        await shell.InitializeAsync();
        Assert.True(shell.CanManageSchemas);
        Assert.True(await shell.NavigateAsync(ShellDestination.Schemas));
        Assert.True(shell.IsSchemas);
        // The page is reached from the dashboard, which the sidebar keeps as the location.
        Assert.Equal(ShellDestination.ProjectDashboard, shell.SelectedSidebarEntry?.Destination);
        ProjectSchemasViewModel page = Assert.IsType<ProjectSchemasViewModel>(shell.SchemasPage);
        Assert.True(page.ShowEmptyState);

        // Creating a schema opens it on its Entities tab; the sidebar still shows the dashboard.
        page.CreateSchemaCommand.Execute(null);
        Assert.Equal("Create schema", shell.Catalog.DialogTitle);
        shell.Catalog.Name = "Core model";
        shell.Catalog.SubmitNameCommand.Execute(null);
        await WaitUntilAsync(() => Task.FromResult(page.Editor?.SchemaName == "Core model"));
        SchemaEditorViewModel editor = page.Editor!;
        Assert.Equal(0, editor.SelectedViewIndex);
        Assert.Equal(ShellDestination.ProjectDashboard, shell.SelectedSidebarEntry?.Destination);
        Assert.Equal("Core model", Assert.Single(page.Schemas).Name);

        // New entity works from the Dependency graph tab too: it opens the dialog. A dependency on a
        // name the schema doesn't have adds it on save, and Create and add another keeps the dialog open.
        editor.SelectedViewIndex = 1;
        Assert.True(editor.IsGraphView);
        editor.NewEntityCommand.Execute(null);
        SchemaEntityFormViewModel form = editor.Form;
        Assert.True(form.IsOpen);
        Assert.Equal("New entity", form.Title);
        Assert.Equal("Create entity", form.SaveLabel);
        form.Name = "Order";
        form.Group = "Sales";
        form.NewDependencyText = "Customer";
        Assert.Equal("Add Customer to the schema", form.AddDependencyLabel);
        form.AddDependencyCommand.Execute(null);
        Assert.Equal(["Customer"], form.Dependencies);
        Assert.Equal("Saving also adds Customer to the schema.", form.NewDependencyNamesText);
        form.CreateAnotherCommand.Execute(null);
        await WaitUntilAsync(() => Task.FromResult(editor.Rows.Count == 2 && form.HasOperationMessage));
        Assert.True(form.IsOpen);
        Assert.Equal("Created Order and Customer. Add the next entity.", form.OperationMessage);
        Assert.Equal(string.Empty, form.Name);
        Assert.Empty(form.Dependencies);
        form.CancelCommand.Execute(null);
        Assert.False(form.IsOpen);
        Assert.Equal(["Customer", "Order"], editor.Rows.Select(row => row.Name));

        // The search says how many entities it shows, as on a Tracker's Overview, and can be cleared.
        Assert.Equal("2 entities", editor.SearchResultText);
        editor.SearchText = "cust";
        Assert.Equal("1 of 2 entities", editor.SearchResultText);
        editor.SearchText = "invoice";
        Assert.True(editor.ShowNoMatches);
        editor.ClearSearchCommand.Execute(null);
        Assert.False(editor.ShowNoMatches);

        // Esc steps out of the search as on the Overview: it leaves the box and keeps the search, closes
        // the details, then clears the search. On the Dependency graph tab its own search is the one cleared.
        Assert.Equal(SchemaSearchEscape.None, editor.Escape(searchBoxFocused: false));
        editor.SelectedViewIndex = 0;
        editor.SearchText = "order";
        editor.SelectedRow = editor.Rows.Single(row => row.Name == "Order");
        Assert.Equal(SchemaSearchEscape.LeaveSearchBox, editor.Escape(searchBoxFocused: true));
        Assert.Equal("order", editor.SearchText);
        Assert.Equal(SchemaSearchEscape.CloseDetails, editor.Escape(searchBoxFocused: false));
        Assert.False(editor.IsDetailsOpen);
        Assert.Equal(SchemaSearchEscape.ClearSearch, editor.Escape(searchBoxFocused: false));
        Assert.Equal(string.Empty, editor.SearchText);
        Assert.Equal(SchemaSearchEscape.None, editor.Escape(searchBoxFocused: false));
        Assert.Equal("2 entities", editor.SearchResultText);

        // Selecting an entity shows its details, read-only; Edit opens the dialog.
        editor.SelectedViewIndex = 0;
        Assert.False(editor.IsGraphView);
        editor.SelectedRow = editor.Rows.Single(row => row.Name == "Customer");
        SchemaEntityDetails details = Assert.IsType<SchemaEntityDetails>(editor.Details);
        Assert.Equal(["Order"], details.UsedBy);
        Assert.True(details.ShowNoDependsOn);
        Assert.False(form.IsOpen);
        editor.EditCommand.Execute(null);
        Assert.Equal("Edit Customer", form.Title);
        Assert.Equal("Save", form.SaveLabel);

        // A cycle is refused with a message, and unsaved changes keep the page until discarded.
        form.NewDependencyText = "order";
        Assert.Equal("Add", form.AddDependencyLabel);
        form.AddDependencyCommand.Execute(null);
        form.SaveCommand.Execute(null);
        await WaitUntilAsync(() => Task.FromResult(form.HasError));
        Assert.Contains("Order already depends on Customer", form.ErrorMessage);
        Assert.True(page.HasUnsavedChanges);
        Assert.False(await shell.NavigateAsync(ShellDestination.ProjectDashboard));
        Assert.Equal(1, confirmation.CallCount);
        Assert.True(shell.IsSchemas);
        form.CancelCommand.Execute(null);
        Assert.False(page.HasUnsavedChanges);

        // Saving an edit closes the dialog and shows the details.
        editor.EditCommand.Execute(null);
        form.Group = "Customers";
        form.SaveCommand.Execute(null);
        await WaitUntilAsync(() => Task.FromResult(!form.IsOpen && editor.Details?.GroupName == "Customers"));

        // Removing an entity others depend on names them first.
        editor.EditCommand.Execute(null);
        form.RequestRemoveCommand.Execute(null);
        Assert.True(form.IsRemoveConfirmationOpen);
        Assert.Equal("Order depends on Customer. Removing Customer also removes that dependency.",
            form.RemoveConfirmationText);
        form.ConfirmRemoveCommand.Execute(null);
        await WaitUntilAsync(() => Task.FromResult(editor.Rows.Count == 1 && !form.IsOpen));
        Assert.Equal(0, editor.Rows.Single().DependencyCount);
        Assert.False(editor.IsDetailsOpen);

        // Recycling moves the schema to the project's recycle bin.
        page.BackToListCommand.Execute(null);
        Assert.True(page.IsListing);
        page.RecycleSchema(page.Schemas.Single().Schema);
        Assert.Equal("Recycle schema?", shell.Catalog.DialogTitle);
        shell.Catalog.ConfirmRecycleCommand.Execute(null);
        await WaitUntilAsync(() => Task.FromResult(page.Schemas.Count == 0 && page.ShowEmptyState));
        await shell.Catalog.OpenRecycleBinAsync(harness.DefaultProject);
        Assert.True(shell.Catalog.ShowsRecycledSchemas);
        Assert.Equal("Core model", Assert.Single(shell.Catalog.RecycledSchemas).Name);
        shell.Catalog.CancelCommand.Execute(null);
    }

    [Fact]
    public async Task NamingStyle_IsChosenWhenASchemaIsCreated_SpellsNewEntities_AndCanBeChanged()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
            lastProjectId: harness.DefaultProject.Id), new RecordingDiscardConfirmation(true));
        await shell.InitializeAsync();
        Assert.True(await shell.NavigateAsync(ShellDestination.Schemas));
        ProjectSchemasViewModel page = Assert.IsType<ProjectSchemasViewModel>(shell.SchemasPage);

        // Create schema asks for the style, As written first; renaming doesn't.
        page.CreateSchemaCommand.Execute(null);
        Assert.True(shell.Catalog.ShowsNamingStyle);
        Assert.Equal(EntityNamingStyle.AsWritten, shell.Catalog.SelectedNamingStyle.Style);
        Assert.Equal(["As written", "PascalCase", "camelCase", "snake_case", "SCREAMING_SNAKE_CASE", "kebab-case"],
            shell.Catalog.NamingStyleOptions.Select(option => option.Label));
        shell.Catalog.Name = "Core model";
        shell.Catalog.SelectedNamingStyle = NamingStyleOption.For(EntityNamingStyle.SnakeCase);
        Assert.Equal("Order line becomes order_line", shell.Catalog.SelectedNamingStyle.Example);
        shell.Catalog.SubmitNameCommand.Execute(null);
        await WaitUntilAsync(() => Task.FromResult(page.Editor?.SchemaName == "Core model"));
        SchemaEditorViewModel editor = page.Editor!;
        Assert.Equal(EntityNamingStyle.SnakeCase, editor.Schema.NamingStyle);

        // The entity dialog says how a new name will be saved, and adds new dependencies in the style.
        editor.NewEntityCommand.Execute(null);
        SchemaEntityFormViewModel form = editor.Form;
        form.Name = "Customer order";
        Assert.Equal("Saved as customer_order", form.SavedAsText);
        form.Name = "customer_order";
        Assert.False(form.HasSavedAsText);
        form.NewDependencyText = "Price List";
        Assert.Equal("Add price_list to the schema", form.AddDependencyLabel);
        form.AddDependencyCommand.Execute(null);
        Assert.Equal(["price_list"], form.Dependencies);
        form.SaveCommand.Execute(null);
        await WaitUntilAsync(() => Task.FromResult(editor.Rows.Count == 2 && !form.IsOpen));
        Assert.Equal(["customer_order", "price_list"], editor.Rows.Select(row => row.Name));

        // An existing entity is found in any spelling, and editing it says nothing about the style.
        editor.NewEntityCommand.Execute(null);
        form.NewDependencyText = "CustomerOrder";
        Assert.Equal("Add", form.AddDependencyLabel);
        form.AddDependencyCommand.Execute(null);
        Assert.Equal(["customer_order"], form.Dependencies);
        form.CancelCommand.Execute(null);
        editor.SelectedRow = editor.Rows.Single(row => row.Name == "customer_order");
        editor.EditCommand.Execute(null);
        form.Name = "Customer Order";
        Assert.False(form.HasSavedAsText);
        form.CancelCommand.Execute(null);

        // The card's Naming style… changes it; existing names stay.
        page.BackToListCommand.Execute(null);
        page.ChangeNamingStyle(page.Schemas.Single().Schema);
        Assert.Equal("Naming style", shell.Catalog.DialogTitle);
        Assert.True(shell.Catalog.ShowsNamingStyle);
        Assert.False(shell.Catalog.IsNameDialog);
        Assert.True(shell.Catalog.ShowsSave);
        Assert.Equal(EntityNamingStyle.SnakeCase, shell.Catalog.SelectedNamingStyle.Style);
        shell.Catalog.SelectedNamingStyle = NamingStyleOption.For(EntityNamingStyle.PascalCase);
        shell.Catalog.SubmitNameCommand.Execute(null);
        await WaitUntilAsync(() => Task.FromResult(
            !shell.Catalog.IsOpen && page.Schemas.Single().Schema.NamingStyle == EntityNamingStyle.PascalCase));
        page.RenameSchema(page.Schemas.Single().Schema);
        Assert.False(shell.Catalog.ShowsNamingStyle);
        shell.Catalog.CancelCommand.Execute(null);
    }

    [Fact]
    public async Task SchemaExport_WritesTheOpenSchemaAsAFileImportReads_AndReportsTheOutcome()
    {
        string folder = Directory.CreateTempSubdirectory("entitytracker-export-").FullName;
        try
        {
            await using ShellHarness harness = await ShellHarness.CreateAsync();
            Schema schema = await harness.SchemaManagement.CreateAsync(harness.DefaultProject.Id, "Core: model");
            Assert.True((await harness.SchemaEditing.SaveEntityAsync(schema.Id,
                new SchemaEntityEdit(null, "Order", "Sales", ["Customer"]))).Succeeded);

            // Without a writer and a file picker, export isn't offered.
            using (ShellViewModel plain = harness.CreateShell(new EntityTrackerSettings(
                       lastProjectId: harness.DefaultProject.Id), new RecordingDiscardConfirmation(true)))
            {
                await plain.InitializeAsync();
                Assert.True(await plain.NavigateAsync(ShellDestination.Schemas));
                Assert.False(plain.SchemasPage!.CanExport);
            }

            string written = Path.Combine(folder, "core.xlsx");
            string unreachable = Path.Combine(folder, "missing", "core.csv");
            QueuedExportFiles files = new(null, written, unreachable);
            using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
                    lastProjectId: harness.DefaultProject.Id), new RecordingDiscardConfirmation(true),
                schemaExportFiles: files);
            await shell.InitializeAsync();
            Assert.True(await shell.NavigateAsync(ShellDestination.Schemas));
            ProjectSchemasViewModel page = shell.SchemasPage!;
            Assert.True(page.CanExport);
            // Only an open schema is exported.
            Assert.False(page.ExportCommand.CanExecute(SchemaExportFormat.Excel));
            await page.OpenAsync(schema.Id);
            Assert.True(page.ExportCommand.CanExecute(SchemaExportFormat.Excel));

            // Cancelling the save dialog writes nothing and says nothing.
            page.ExportCommand.Execute(SchemaExportFormat.Excel);
            Assert.Equal((SchemaExportFormat.Excel, "Core- model.xlsx"), Assert.Single(files.Requests));
            Assert.DoesNotContain(shell.Notifications.Items, static item => item.Title == "Schema export");

            page.ExportCommand.Execute(SchemaExportFormat.Excel);
            await WaitUntilAsync(() => Task.FromResult(shell.Notifications.Items.Any(static item =>
                item.Title == "Schema export" && item.Kind == NotificationKind.Success)));
            Assert.Contains(shell.Notifications.Items, static item =>
                item.Title == "Schema export" && item.Message == "Exported 2 entities to core.xlsx.");
            SchemaImportFile file = await harness.SchemaImport.ReadAsync(written);
            Assert.Equal(["Customer:", "Order:Customer"],
                file.Rows.Select(static row => $"{row.Name}:{string.Join("|", row.DependencyNames!)}"));

            page.ExportCommand.Execute(SchemaExportFormat.Csv);
            Assert.Equal((SchemaExportFormat.Csv, "Core- model.csv"), files.Requests[^1]);
            await WaitUntilAsync(() => Task.FromResult(shell.Notifications.Items.Any(static item =>
                item.Title == "Schema export" && item.Kind == NotificationKind.Failure)));
            Assert.Contains(shell.Notifications.Items, static item => item.Kind == NotificationKind.Failure &&
                item.Message == "Schema export failed. Check the destination and try again.");
            Assert.True(page.ExportCommand.CanExecute(SchemaExportFormat.Csv));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task SchemaImport_CreatesASchemaFromAFileWithoutAReview_ThenReviewsAFullImportChangeByChange()
    {
        string folder = Directory.CreateTempSubdirectory("entitytracker-import-").FullName;
        (Dispatcher dispatcher, Thread _) = StartUiThread();
        try
        {
            // On a UI thread, as in the app: the open editor reloads after the import.
            await dispatcher.InvokeAsync(async () =>
            {
                string first = Path.Combine(folder, "Sales model.csv");
                await File.WriteAllTextAsync(first, "Entity,Depends on\nOrder Line,\"Order, Product\"\nOrder,Customer\n");
                string second = Path.Combine(folder, "sales.csv");
                await File.WriteAllTextAsync(second, "Entity,Depends on\nOrderLine,Order\nOrder,\nCustomer,\nInvoice,Order\n");
                await using ShellHarness harness = await ShellHarness.CreateAsync();
                string bad = Path.Combine(folder, "bad.csv");
                await File.WriteAllTextAsync(bad, "Order,Customer\n");
                string loop = Path.Combine(folder, "loop.csv");
                await File.WriteAllTextAsync(loop, "Entity,Depends on\nOrder,Customer\nCustomer,Order\n");
                QueuedImportFiles files = new(loop, first, first, bad, second);
                using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
                    lastProjectId: harness.DefaultProject.Id), new RecordingDiscardConfirmation(true),
                    schemaImportFiles: files);
                await shell.InitializeAsync();
                Assert.True(await shell.NavigateAsync(ShellDestination.Schemas));
                ProjectSchemasViewModel page = Assert.IsType<ProjectSchemasViewModel>(shell.SchemasPage);
                SchemaImportViewModel import = Assert.IsType<SchemaImportViewModel>(page.Import);
                Assert.True(page.CanImport);

                // As a new schema: named after the file, in the style chosen here.
                // The dialog opens first, with the format, and the file is chosen from it.
                page.ImportSchemaCommand.Execute(null);
                Assert.True(import.IsOptionsStep);
                Assert.Equal(("No file chosen", "Choose file", false), (import.FileText, import.ChooseFileLabel, import.CanContinue));
                Assert.Equal(("Create schema", "Choose a file in the format below. Nothing changes until you select Create schema."),
                    (import.ContinueLabel, import.Description));
                // A file with a problem opens the review to show it, and can't be imported.
                import.ChooseFileCommand.Execute(null);
                await WaitUntilAsync(() => import.HasFile);
                Assert.Equal(["*.csv", "*.xlsx"], files.Patterns);
                Assert.Equal("loop", import.NewSchemaName);
                import.ContinueCommand.Execute(null);
                await WaitUntilAsync(() => import.IsReviewStep);
                Assert.Contains("form a loop", Assert.Single(import.Problems));
                Assert.Empty(import.Sections);
                Assert.False(import.CanImport);
                import.BackCommand.Execute(null);
                Assert.True(import.IsOptionsStep);

                // A file without problems makes the schema at once: everything in it is new, so there is nothing to review.
                import.ChooseFileCommand.Execute(null);
                await WaitUntilAsync(() => import.FileText == "Sales model.csv");
                Assert.Equal(("Sales model.csv", "Choose another file"), (import.FileText, import.ChooseFileLabel));
                Assert.True(page.IsDialogOpen);
                Assert.True(import.IsNewSchema);
                Assert.Equal(("Import schema", "Sales model", "Create schema"),
                    (import.Title, import.NewSchemaName, import.ImportLabel));
                import.SelectedNamingStyle = NamingStyleOption.For(EntityNamingStyle.SnakeCase);
                import.ContinueCommand.Execute(null);
                await WaitUntilAsync(() => page.Editor?.SchemaName == "Sales model" && page.Editor.Rows.Count == 4);
                Assert.False(import.IsOpen);
                SchemaEditorViewModel editor = page.Editor!;
                Assert.Equal(EntityNamingStyle.SnakeCase, editor.Schema.NamingStyle);
                Assert.Equal(["customer", "order", "order_line", "product"], editor.Rows.Select(static row => row.Name).Order(StringComparer.Ordinal));
                SchemaContent created = await harness.SchemaEditing.GetContentAsync(editor.Schema.Id);
                Dictionary<SchemaEntityId, string> createdNames = created.Entities.ToDictionary(static e => e.Id, static e => e.Name);
                Assert.Equal(["order>customer", "order_line>order", "order_line>product"], created.Dependencies
                    .Select(d => $"{createdNames[d.DependentEntityId]}>{createdNames[d.DependencyEntityId]}").Order(StringComparer.Ordinal));

                // A name already in use is refused on the first step, where it can be changed.
                page.ImportSchemaCommand.Execute(null);
                import.ChooseFileCommand.Execute(null);
                await WaitUntilAsync(() => import.HasFile);
                import.ContinueCommand.Execute(null);
                await WaitUntilAsync(() => import.HasError);
                Assert.Contains("already reserved", import.ErrorMessage);
                Assert.Equal((true, true, false), (import.IsOpen, import.IsOptionsStep, import.CanImport));
                import.CancelCommand.Execute(null);
                Assert.False(import.IsOpen);

                // Into the schema, as a full schema: the mode must be chosen; the schema's style is used.
                page.ImportIntoSchemaCommand.Execute(null);
                Assert.True(import.IsOptionsStep);
                Assert.False(import.HasFile);
                // A file that can't be read says why, above the format, and can't be imported.
                import.ChooseFileCommand.Execute(null);
                await WaitUntilAsync(() => import.HasFileProblem);
                Assert.Contains("one called Entity", import.FileProblem);
                import.ChooseFileCommand.Execute(null);
                await WaitUntilAsync(() => import.FileText == "sales.csv");
                Assert.False(import.HasFileProblem);
                Assert.False(import.CanContinue);
                import.IsFullMode = true;
                Assert.True(import.CanContinue);
                Assert.True(import.IsExistingSchema);
                Assert.Equal("Import into Sales model", import.Title);
                Assert.Equal("New entities are named in the schema's style: snake_case.", import.StyleNote);
                import.ContinueCommand.Execute(null);
                await WaitUntilAsync(() => import.IsReviewStep);
                Assert.Equal(["Removed entities", "Changed dependencies", "New entities"],
                    import.Sections.Select(static section => section.Title));
                SchemaImportUnchanged customer = Assert.Single(import.Unchanged);
                Assert.Equal(("customer", "Customer"), (customer.Name, customer.WrittenAs));
                Assert.Equal("Unchanged (1)", import.UnchangedHeader);
                // A card of changed dependencies shows them now and in the file, to compare with the changes.
                SchemaImportCard orderCard = Assert.Single(import.Sections[1].Cards, static card => card.Title == "order");
                Assert.True(orderCard.HasComparison);
                Assert.Equal(("Now: customer (removed)", "In the file: Nothing"),
                    (orderCard.NowText!.PlainText, orderCard.InFileText!.PlainText));
                Assert.Equal("customer", Assert.Single(orderCard.NowText.Parts, static part => part.IsEntityName).Text);
                Assert.All(import.Sections.Where(static section => section.Title != "Changed dependencies")
                    .SelectMany(static section => section.Cards), static card => Assert.False(card.HasComparison));

                SchemaImportChangeItem Item(SchemaImportChangeKind kind, string entity, string? dependency = null) =>
                    import.Sections.SelectMany(static section => section.Changes).Single(item =>
                        item.Change.Kind == kind && item.Change.Entity.Name == entity &&
                        item.Change.Dependency?.Name == dependency);

                // Skipping a new entity skips the dependency on it; removing an entity removes the ones on it.
                Item(SchemaImportChangeKind.AddEntity, "invoice").IsSkipped = true;
                // Once something is decided, Cancel asks to be pressed again; a new decision takes that back.
                import.CancelCommand.Execute(null);
                Assert.Equal(("Confirm cancel", true), (import.CancelLabel, import.IsOpen));
                Item(SchemaImportChangeKind.AddEntity, "invoice").IsSkipped = true;
                Assert.Equal("Cancel", import.CancelLabel);
                SchemaImportChangeItem invoiceOnOrder = Item(SchemaImportChangeKind.AddDependency, "invoice", "order");
                Assert.Equal((true, true, "Skipped because invoice is skipped."),
                    (invoiceOnOrder.IsLocked, invoiceOnOrder.IsSkipped, invoiceOnOrder.LockReason));
                Assert.Equal("invoice", Assert.Single(invoiceOnOrder.LockReasonText!.Parts, part => part.IsEntityName).Text);
                Item(SchemaImportChangeKind.RemoveEntity, "product").IsApplied = true;
                SchemaImportChangeItem lineOnProduct = Item(SchemaImportChangeKind.RemoveDependency, "order_line", "product");
                Assert.Equal((true, true, "Applied because product is removed."),
                    (lineOnProduct.IsLocked, lineOnProduct.IsApplied, lineOnProduct.LockReason));
                Assert.Equal("product", Assert.Single(lineOnProduct.SentenceText.Parts, part => part.IsEntityName).Text);
                lineOnProduct.IsSkipped = true;
                Assert.True(lineOnProduct.IsApplied);
                Assert.False(import.CanImport);
                Item(SchemaImportChangeKind.RemoveDependency, "order", "customer").IsSkipped = true;
                Assert.True(import.CanImport);

                import.ImportCommand.Execute(null);
                await WaitUntilAsync(() => !import.IsOpen && page.Editor?.Rows.Count == 3);
                Assert.Equal(["customer", "order", "order_line"], page.Editor!.Rows.Select(static row => row.Name).Order(StringComparer.Ordinal));
                SchemaContent content = await harness.SchemaEditing.GetContentAsync(page.Editor.Schema.Id);
                Dictionary<SchemaEntityId, string> names = content.Entities.ToDictionary(static e => e.Id, static e => e.Name);
                Assert.Equal(["order>customer", "order_line>order"], content.Dependencies
                    .Select(d => $"{names[d.DependentEntityId]}>{names[d.DependencyEntityId]}").Order(StringComparer.Ordinal));

                // Closing the file dialog without a file leaves the import as it was; Cancel closes it.
                page.ImportIntoSchemaCommand.Execute(null);
                import.ChooseFileCommand.Execute(null);
                Assert.Equal((true, false), (import.IsOpen, import.HasFile));
                import.CancelCommand.Execute(null);
                Assert.False(import.IsOpen);
            }).Task.Unwrap();
        }
        finally
        {
            dispatcher.InvokeShutdown();
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task ConvertToSchema_ListsWhatHappensAndConvertsOnConfirm()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
            lastProjectId: harness.DefaultProject.Id), new RecordingDiscardConfirmation(true));
        await shell.InitializeAsync();
        await harness.AddEntityAsync(harness.DefaultTracker.Id, "Order");
        Tracker copy = await harness.TrackerManagement.CopyAsync(harness.DefaultTracker.Id,
            harness.DefaultProject.Id, "Team A");
        await shell.OpenProjectAsync(harness.DefaultProject.Id);
        Assert.True(shell.Catalog.CanConvertToSchema);

        await shell.Catalog.OpenConvertToSchemaAsync(harness.DefaultTracker);
        await WaitUntilAsync(() => !shell.Catalog.IsBusy && shell.Catalog.ConversionLines.Count > 0);
        Assert.True(shell.Catalog.IsConvertConfirmation);
        Assert.Equal($"Convert {harness.DefaultTracker.Name} to a schema?", shell.Catalog.DialogTitle);
        Assert.StartsWith($"A schema called {harness.DefaultTracker.Name} is made from {harness.DefaultTracker.Name}'s 1 active entity",
            shell.Catalog.ConversionLines[0]);
        Assert.Contains(shell.Catalog.ConversionLines, line => line.StartsWith("Team A is linked to the schema", StringComparison.Ordinal));
        Assert.True(shell.Catalog.ConfirmConvertCommand.CanExecute(null));

        shell.Catalog.ConfirmConvertCommand.Execute(null);
        await WaitUntilAsync(async () => !shell.Catalog.IsOpen && !shell.IsBusy &&
            (await harness.Trackers.GetAsync(copy.Id))?.SchemaId is not null);
        Assert.Equal(CatalogLifecycleState.Recycled,
            (await harness.Trackers.GetAsync(harness.DefaultTracker.Id))!.LifecycleState);
        Assert.Equal(ShellDestination.ProjectDashboard, shell.SelectedDestination);
    }

    [Fact]
    public async Task Trackers_AreCreatedFromASchemaPushedToAndDetached()
    {
        await using ShellHarness harness = await ShellHarness.CreateAsync();
        using ShellViewModel shell = harness.CreateShell(new EntityTrackerSettings(
            lastProjectId: harness.DefaultProject.Id), new RecordingDiscardConfirmation(true));
        await shell.InitializeAsync();
        Schema schema = await harness.SchemaManagement.CreateAsync(harness.DefaultProject.Id, "Core model");
        Assert.True((await harness.SchemaEditing.SaveEntityAsync(schema.Id,
            new SchemaEntityEdit(null, "Order", "Sales", ["Customer"]))).Succeeded);

        // Create tracker offers the Project's schemas as a starting point.
        shell.Catalog.OpenCreateTracker(harness.DefaultProject);
        await WaitUntilAsync(() => shell.Catalog.HasSchemaOptions);
        shell.Catalog.Name = "Team A";
        shell.Catalog.CreationMode = TrackerCreationMode.Schema;
        Assert.Equal("Choose the schema the tracker starts from.", shell.Catalog.SchemaPreview);
        shell.Catalog.SelectedSchema = Assert.Single(shell.Catalog.SchemaOptions);
        Assert.StartsWith("The tracker gets Core model's entities", shell.Catalog.SchemaPreview);
        shell.Catalog.PrepareTrackerCommand.Execute(null);
        await WaitUntilAsync(() => shell.SelectedTracker?.Name == "Team A" && !shell.Catalog.IsOpen && !shell.IsBusy);
        Tracker teamA = shell.SelectedTracker!;
        Assert.Equal(schema.Id, teamA.SchemaId);
        Assert.Equal(["Customer", "Order"],
            (await harness.Entities.GetAllAsync(teamA.Id)).Select(e => e.SourceName).Order());

        // The schema editor shows what isn't pushed yet, and the review asks only about the conflict.
        Assert.True(await shell.NavigateAsync(ShellDestination.Schemas));
        ProjectSchemasViewModel page = shell.SchemasPage!;
        await page.OpenAsync(schema.Id);
        SchemaEditorViewModel editor = page.Editor!;
        SchemaPushViewModel push = Assert.IsType<SchemaPushViewModel>(editor.Push);
        Assert.Equal("The tracker made from this schema is up to date.", push.Summary);
        Assert.False(push.OpenReviewCommand.CanExecute(null));

        await harness.SetGroupAsync(teamA.Id, "Order", "Billing");
        editor.SelectedRow = editor.Rows.Single(row => row.Name == "Order");
        editor.EditCommand.Execute(null);
        editor.Form.Group = "Commerce";
        editor.Form.SaveCommand.Execute(null);
        await WaitUntilAsync(() => !editor.Form.IsOpen && push.HasPendingChanges);
        Assert.Equal("1 change not yet pushed to 1 tracker", push.Summary);
        Assert.Equal(["Moved Order to group Commerce"], push.PendingChanges);

        push.OpenReviewCommand.Execute(null);
        await WaitUntilAsync(() => push.IsReviewOpen);
        SchemaPushTrackerItem tracker = Assert.Single(push.ReviewTrackers);
        Assert.Equal("Team A", tracker.TrackerName);
        Assert.True(tracker.IsExpanded);
        Assert.False(push.HasUpToDate);
        SchemaPushSection section = Assert.Single(tracker.Sections);
        Assert.Equal("Renamed and regrouped", section.Title);
        SchemaPushChangeItem change = Assert.Single(Assert.Single(section.Cards).Changes);
        Assert.Equal("Use group Commerce", change.UseSchemaLabel);
        Assert.Equal("Keep group Billing", change.KeepTrackerLabel);
        Assert.Equal(" This tracker changed it too.", change.ConflictNote);
        // Nothing is preselected: undecided, the tracker is left for a later push.
        Assert.False(change.IsApplied || change.IsSkipped);
        Assert.Equal("Nothing decided: this tracker is left for a later push.", tracker.DecidedText);
        Assert.StartsWith("0 of 1 change decided.", push.ReviewSummary);
        Assert.False(push.ApplyCommand.CanExecute(null));
        tracker.SkipAllCommand.Execute(null);
        Assert.True(change.IsSkipped);
        Assert.Equal("1 of 1 decided", tracker.DecidedText);
        Assert.True(push.ApplyCommand.CanExecute(null));
        // Once something is decided, Cancel asks to confirm first; a new choice takes the question back.
        push.CancelReviewCommand.Execute(null);
        Assert.True(push.IsReviewOpen && push.IsConfirmingCancel);
        Assert.Equal("Confirm cancel", push.CancelLabel);
        tracker.DecideLaterCommand.Execute(null);
        Assert.False(push.IsConfirmingCancel);
        Assert.False(push.ApplyCommand.CanExecute(null));
        push.ApplyAllCommand.Execute(null);
        Assert.True(change.IsApplied);
        Assert.Equal("All 1 change decided.", push.ReviewSummary);
        push.ApplyCommand.Execute(null);
        await WaitUntilAsync(() => !push.IsReviewOpen && !push.HasPendingChanges);
        Assert.Equal("Commerce", (await harness.Entities.GetAllAsync(teamA.Id)).Single(e => e.SourceName == "Order").GroupName);
        Assert.Equal("The tracker made from this schema is up to date.", push.Summary);

        // Detaching asks first, then leaves the tracker independent.
        shell.Catalog.RequestDetach(teamA, "Core model");
        Assert.Equal("Detach from schema?", shell.Catalog.DialogTitle);
        Assert.Contains("can't be attached to a schema again", shell.Catalog.DetachText);
        shell.Catalog.ConfirmDetachCommand.Execute(null);
        await WaitUntilAsync(async () => !shell.Catalog.IsOpen &&
            (await harness.SchemaTrackers.GetPendingChangesAsync(schema.Id)).LinkedTrackerCount == 0);
        Assert.Equal(2, (await harness.Entities.GetAllAsync(teamA.Id)).Count);
        await page.OpenAsync(schema.Id);
        await WaitUntilAsync(() => page.Editor?.Push?.Summary.StartsWith("No trackers", StringComparison.Ordinal) == true);
    }

    private sealed class ShellHarness : IAsyncDisposable
    {
        private readonly string _directory;
        private readonly SqliteTrackedStateStore _stateStore;
        private readonly IProjectRepository _projects;
        private readonly ITrackerRepository _trackers;
        private readonly DashboardViewModelFactory _dashboardFactory;
        private readonly ProgressHistoryInitializer _historyInitializer;
        private readonly TrackerWorkspaceViewModelFactory _workspaceFactory;
        private readonly CatalogManagementViewModel _catalog;
        private readonly AppearanceViewModel _appearance;
        private readonly TestAdapters _adapters;
        private readonly ProjectDeveloperService _developers;
        public LocalProjectIdentityService Identity { get; }
        public SqliteResponsibilityPeriodRepository Periods { get; }

        private ShellHarness(
            string directory,
            SqliteTrackedStateStore stateStore,
            IProjectRepository projects,
            ITrackerRepository trackers,
            Project defaultProject,
            Tracker defaultTracker,
            TrackerManagementService trackerManagement,
            DashboardViewModelFactory dashboardFactory,
            ProgressHistoryInitializer historyInitializer,
            TrackerWorkspaceViewModelFactory workspaceFactory,
            CatalogManagementViewModel catalog,
            EntityTrackerSettingsStore settingsStore,
            AppearanceViewModel appearance,
            TestAdapters adapters,
            ProjectDeveloperService developers,
            LocalProjectIdentityService identity,
            SqliteResponsibilityPeriodRepository periods)
        {
            _directory = directory;
            _stateStore = stateStore;
            _projects = projects;
            _trackers = trackers;
            DefaultProject = defaultProject;
            DefaultTracker = defaultTracker;
            TrackerManagement = trackerManagement;
            _dashboardFactory = dashboardFactory;
            _historyInitializer = historyInitializer;
            _workspaceFactory = workspaceFactory;
            _catalog = catalog;
            SettingsStore = settingsStore;
            _appearance = appearance;
            _adapters = adapters;
            _developers = developers;
            Identity = identity;
            Periods = periods;
        }

        public Project DefaultProject { get; }
        public Tracker DefaultTracker { get; }
        public TrackerManagementService TrackerManagement { get; }
        public ITrackerRepository Trackers => _trackers;
        public EntityTrackerSettingsStore SettingsStore { get; }

        public async Task<int> GetProjectCountAsync() =>
            (await _projects.GetAllAsync()).Count;

        public static async Task<ShellHarness> CreateAsync()
        {
            string directory = Path.Combine(
                Path.GetTempPath(),
                "EntityTracker.ShellTests",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            SqliteDatabase database = new(Path.Combine(directory, "entity-tracker.db"));
            await database.InitializeAsync();
            SqliteProjectRepository projects = new(database);
            SqliteTrackerRepository trackers = new(database);
            SqliteEntityRepository entities = new(database);
            SqliteDependencyRepository dependencies = new(database);
            SqliteTrackedStateStore stateStore = new(database);
            SqliteProgressHistoryRepository history = new(database);
            SqliteProjectTrackerStore catalogStore = new(database);
            ProjectDeveloperService developers = new(new SqliteProjectDeveloperStore(database),
                trackers: trackers);
            SqliteResponsibilityPeriodRepository periods = new(database);
            EntityTrackerSettingsStore settings = new(Path.Combine(directory, "settings.json"));
            LocalProjectIdentityService identity = new(settings, developers);
            EffectiveDependencyResolver resolver = new();
            DependencyRanker ranker = new();
            PriorityPlanningService priorities = new();
            ProgressSnapshotCalculator snapshots = new();
            EntityDependencyEditorService editor = new(
                entities,
                dependencies,
                resolver,
                ranker,
                stateStore,
                priorities,
                snapshots);
            EntityOverviewService overview = new(
                entities,
                new SqliteEntityAuditReader(database),
                dependencies,
                ranker,
                resolver,
                new WorkflowReadinessEvaluator(),
                priorities, periods, developers);
            TrackerManagementService trackerManagement = new(
                projects,
                trackers,
                entities,
                dependencies,
                catalogStore,
                resolver,
                snapshots);
            ProjectManagementService projectManagement = new(projects, catalogStore);
            PortfolioQueryService portfolio = new(
                projects,
                trackers,
                entities,
                dependencies,
                history,
                resolver,
                snapshots,
                new SqliteSchemaStore(database));
            SchemaTrackerService schemaTrackers = new(projects, trackers, entities, dependencies,
                new SqliteSchemaStore(database), new SqliteSchemaLinkStore(database), catalogStore,
                resolver, snapshots, ranker);
            ProgressHistoryInitializer historyInitializer = new(
                entities,
                dependencies,
                stateStore,
                resolver,
                snapshots);
            ProgressChartPresentationBuilder chartPresentation = new();
            AggregateProgressReportingService aggregateReporting = new(
                projects,
                trackers,
                history,
                TimeZoneInfo.Utc,
                timeProvider: TimeProvider.System);
            ProjectEntityComparisonQueryService comparison = new(
                projects,
                trackers,
                overview);
            DashboardViewModelFactory dashboardFactory = new(
                portfolio,
                comparison,
                aggregateReporting,
                chartPresentation);
            TestAdapters adapters = new();
            TrackerWorkspaceViewModelFactory workspaceFactory = new(
                overview,
                new BulkEntityUpdateService(
                    entities,
                    dependencies,
                    resolver,
                    stateStore,
                    periods),
                new ManualEntityCreationService(
                    entities,
                    dependencies,
                    ranker,
                    resolver,
                    stateStore),
                editor,
                new EntityLifecycleService(
                    entities,
                    dependencies,
                    stateStore,
                    resolver,
                    ranker),
                adapters,
                adapters,
                NullLoggerFactory.Instance, developers, periods, stateStore, identity);
            CatalogManagementViewModel catalog = new(
                projectManagement,
                trackerManagement,
                new CatalogNameValidationService(projects, trackers),
                new CatalogPurgeImpactService(trackers, entities, history),
                portfolio,
                projects,
                trackers,
                schemaService: new SchemaManagementService(projects, new SqliteSchemaStore(database)),
                schemaTrackers: schemaTrackers,
                schemaConversion: new SchemaConversionService(projects, trackers, entities, dependencies,
                    new SqliteSchemaStore(database), stateStore, new SqliteSchemaLinkStore(database)));
            AppearanceViewModel appearance = new(
                settings,
                new TestThemeService());
            Tracker defaultTracker = Assert.Single(await trackers.GetAllAsync());
            Project defaultProject = Assert.IsType<Project>(
                await projects.GetAsync(defaultTracker.ProjectId));
            ShellHarness harness = new(
                directory,
                stateStore,
                projects,
                trackers,
                defaultProject,
                defaultTracker,
                trackerManagement,
                dashboardFactory,
                historyInitializer,
                workspaceFactory,
                catalog,
                settings,
                appearance,
                adapters, developers, identity, periods);
            harness.Entities = entities;
            harness.SchemaManagement = new SchemaManagementService(projects, new SqliteSchemaStore(database));
            harness.SchemaEditing = new SchemaEditingService(new SqliteSchemaStore(database));
            harness.SchemaTrackers = schemaTrackers;
            harness.SchemaImport = new SchemaImportService(new SqliteSchemaStore(database),
                new EntityTracker.Infrastructure.Schemas.SchemaImportFileReader());
            harness.ReportBuilder = new EntityTracker.Reporting.ProjectReports.ProjectReportBuilder(
                // Local, as in the app: the report view model counts days from the local date.
                projects, trackers, new ProgressReportingService(history, TimeZoneInfo.Local),
                aggregateReporting, overview);
            return harness;
        }

        public EntityTracker.Reporting.ProjectReports.ProjectReportBuilder? ReportBuilder { get; private set; }

        public SqliteEntityRepository Entities { get; private set; } = null!;

        public SchemaManagementService SchemaManagement { get; private set; } = null!;

        public SchemaEditingService SchemaEditing { get; private set; } = null!;

        public SchemaTrackerService SchemaTrackers { get; private set; } = null!;

        public SchemaImportService SchemaImport { get; private set; } = null!;

        public async Task SetGroupAsync(TrackerId trackerId, string name, string group)
        {
            TrackedEntity entity = (await Entities.GetAllAsync(trackerId)).Single(item => item.SourceName == name);
            entity.ChangeGroupName(group);
            await _stateStore.ApplyAsync(trackerId, new TrackedStateChangeSet([], [], [],
                entitiesWithGroupNameToUpdate: [entity]));
        }

        public async Task SetFilterActiveAsync(TrackerId trackerId, string name, string filterActive)
        {
            TrackedEntity entity = (await Entities.GetAllAsync(trackerId)).Single(item => item.SourceName == name);
            entity.ChangeFilterActive(filterActive);
            await _stateStore.ApplyAsync(trackerId, new TrackedStateChangeSet([], [], [],
                entitiesWithProgressToUpdate: [entity]));
        }

        public RecordingReportFiles ReportFiles { get; } = new();

        public IProjectSnapshotStore Snapshots => new SqliteProjectSnapshotStore(
            new SqliteDatabase(Path.Combine(_directory, "entity-tracker.db")));

        public ShellViewModel CreateShell(
            EntityTrackerSettings initialSettings,
            IContextDiscardConfirmation confirmation,
            DependencyGraphSettingsViewModel? graphSettings = null,
            ProjectAutoSyncService? autoSync = null,
            ISchemaImportFilePicker? schemaImportFiles = null,
            ISchemaExportFilePicker? schemaExportFiles = null,
            NotRelevantSettingsViewModel? notRelevant = null) => new(
                _projects,
                _trackers,
                _dashboardFactory,
                _historyInitializer,
                SettingsStore,
                _workspaceFactory,
                confirmation,
                _catalog,
                _appearance,
                initialSettings,
                developerService: _developers,
                localIdentitySettings: new LocalProjectIdentitySettingsViewModel(Identity),
                graphSettings: graphSettings,
                reportBuilder: ReportBuilder,
                reportFiles: ReportFiles,
                projectSnapshots: Snapshots,
                autoSync: autoSync,
                schemaManagement: SchemaManagement,
                schemaEditing: SchemaEditing,
                schemaTrackers: SchemaTrackers,
                schemaImport: schemaImportFiles is null ? null : SchemaImport,
                schemaImportFiles: schemaImportFiles,
                schemaExportWriter: schemaExportFiles is null
                    ? null
                    : new EntityTracker.Infrastructure.Schemas.SchemaExportFileWriter(),
                schemaExportFiles: schemaExportFiles,
                notRelevant: notRelevant);

        public Task<ProjectDeveloper> CreateDeveloperAsync(string initials) =>
            _developers.CreateAsync(DefaultProject.Id, initials);

        public async Task<EntityId> AddEntityAndReturnIdAsync(TrackerId trackerId, string name)
        {
            EntityId id = EntityId.New();
            await _stateStore.ApplyAsync(trackerId, new TrackedStateChangeSet(
                [new TrackedEntity(id, trackerId, name)], [], [],
                progressSnapshotAfterChanges: new ProgressSnapshotState(1, 0, 0, 0, 0, 0)));
            return id;
        }

        public async Task AddDependencyByNameAsync(TrackerId trackerId, EntityId owner, string dependencyName)
        {
            TrackedEntity target = (await new SqliteEntityRepository(
                    new SqliteDatabase(Path.Combine(_directory, "entity-tracker.db"))).GetAllAsync(trackerId))
                .Single(entity => entity.SourceName == dependencyName);
            await _stateStore.ApplyAsync(trackerId, new TrackedStateChangeSet([], [], [],
                [owner], [new EntityDependency(owner, target.Id)]));
        }

        public Task AddEntityAsync(TrackerId trackerId, string name, string notes = "", string filterActive = "",
            string sharedNotes = "", DevelopmentStatus status = DevelopmentStatus.NotStarted) =>
            _stateStore.ApplyAsync(
                trackerId,
                new TrackedStateChangeSet(
                    [new TrackedEntity(EntityId.New(), trackerId, name, status, notes: notes, filterActive: filterActive,
                        sharedNotes: sharedNotes)],
                    [], [],
                    progressSnapshotAfterChanges:
                        new ProgressSnapshotState(1, 0, 0, 0, 0, 0)));

        public async ValueTask DisposeAsync()
        {
            for (int attempt = 0; attempt < 30; attempt++)
            {
                SqliteConnection.ClearAllPools();
                if (!Directory.Exists(_directory)) return;
                try
                {
                    Directory.Delete(_directory, recursive: true);
                    return;
                }
                catch (IOException) when (attempt < 29)
                {
                    await Task.Delay(100);
                }
            }
        }
    }

    private sealed class QueuedExportFiles(params string?[] paths) : ISchemaExportFilePicker
    {
        private readonly Queue<string?> _paths = new(paths);

        public List<(SchemaExportFormat Format, string SuggestedName)> Requests { get; } = [];

        public string? SelectPath(SchemaExportFormat format, string suggestedFileName)
        {
            Requests.Add((format, suggestedFileName));
            return _paths.Count > 0 ? _paths.Dequeue() : null;
        }
    }

    private sealed class QueuedImportFiles(params string[] paths) : ISchemaImportFilePicker
    {
        private readonly Queue<string> _paths = new(paths);

        public IReadOnlyList<string>? Patterns { get; private set; }

        public string? SelectFile(IReadOnlyList<string> patterns)
        {
            Patterns = patterns;
            return _paths.Count > 0 ? _paths.Dequeue() : null;
        }
    }

    private sealed class RecordingDiscardConfirmation(bool result) : IContextDiscardConfirmation
    {
        public bool Result { get; set; } = result;
        public int CallCount { get; private set; }

        public bool ConfirmDiscard(string description)
        {
            CallCount++;
            return Result;
        }
    }

    private sealed class TestAdapters :
        IProgressChartFilePicker,
        IContextDiscardConfirmation
    {
        public string? SelectPngPath(string suggestedFileName) => null;
        public bool ConfirmDiscard(string description) => true;
    }

    private sealed class TestThemeService : IApplicationThemeService
    {
        public ApplicationAppearance CurrentAppearance { get; private set; } =
            ApplicationAppearance.System;

        public void Apply(ApplicationAppearance appearance) => CurrentAppearance = appearance;
    }
}
