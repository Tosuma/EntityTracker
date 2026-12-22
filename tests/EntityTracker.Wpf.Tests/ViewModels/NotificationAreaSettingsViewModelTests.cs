using System.IO;
using EntityTracker.Infrastructure.Configuration;
using EntityTracker.Wpf.ViewModels;

namespace EntityTracker.Wpf.Tests.ViewModels;

public sealed class NotificationAreaSettingsViewModelTests
{
    [Fact]
    public async Task ToggleWindowsNotificationsCommand_DefaultsOnAndPersistsWithoutTouchingTheIcon()
    {
        string directory = NewDirectory();
        try
        {
            EntityTrackerSettingsStore store = new(Path.Combine(directory, "settings.json"));
            NotificationAreaSettingsViewModel viewModel = new(store, (await store.LoadAsync()).Settings);
            int iconChanges = 0;
            viewModel.Changed += (_, _) => iconChanges++;
            Assert.True(viewModel.ShowWindowsNotifications);

            viewModel.ToggleWindowsNotificationsCommand.Execute(null);
            await WaitUntilAsync(() => !viewModel.IsBusy && !viewModel.ShowWindowsNotifications);
            EntityTrackerSettings saved = (await store.LoadAsync()).Settings;
            Assert.False(saved.ShowWindowsNotifications);
            Assert.True(saved.KeepRunningInNotificationArea);
            Assert.True(viewModel.IsEnabled);
            Assert.Equal(0, iconChanges);

            viewModel.ToggleWindowsNotificationsCommand.Execute(null);
            await WaitUntilAsync(() => !viewModel.IsBusy && viewModel.ShowWindowsNotifications);
            Assert.True((await store.LoadAsync()).Settings.ShowWindowsNotifications);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ToggleCommand_DefaultsOnPersistsAndPublishesChanges()
    {
        string directory = NewDirectory();
        try
        {
            EntityTrackerSettingsStore store = new(Path.Combine(directory, "settings.json"));
            NotificationAreaSettingsViewModel viewModel = new(store, (await store.LoadAsync()).Settings);
            List<bool> changes = [];
            viewModel.Changed += (_, enabled) => changes.Add(enabled);
            Assert.True(viewModel.IsEnabled);

            viewModel.ToggleCommand.Execute(null);
            await WaitUntilAsync(() => !viewModel.IsBusy && changes.Count == 1);
            Assert.False(viewModel.IsEnabled);
            Assert.False((await store.LoadAsync()).Settings.KeepRunningInNotificationArea);

            viewModel.ToggleCommand.Execute(null);
            await WaitUntilAsync(() => !viewModel.IsBusy && changes.Count == 2);
            Assert.True(viewModel.IsEnabled);
            Assert.Equal([false, true], changes);
            Assert.True((await store.LoadAsync()).Settings.KeepRunningInNotificationArea);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task TakeFirstHideNotice_IsTrueOnceAndIsRemembered()
    {
        string directory = NewDirectory();
        try
        {
            EntityTrackerSettingsStore store = new(Path.Combine(directory, "settings.json"));
            NotificationAreaSettingsViewModel viewModel = new(store, (await store.LoadAsync()).Settings);

            Assert.True(await viewModel.TakeFirstHideNoticeAsync());
            Assert.False(await viewModel.TakeFirstHideNoticeAsync());
            EntityTrackerSettings saved = (await store.LoadAsync()).Settings;
            Assert.True(saved.TrayNoticeShown);

            NotificationAreaSettingsViewModel nextStart = new(store, saved);
            Assert.False(await nextStart.TakeFirstHideNoticeAsync());
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    private static string NewDirectory() => Path.Combine(Path.GetTempPath(),
        "EntityTracker.NotificationAreaSettingsTests", Guid.NewGuid().ToString("N"));

    private static Task WaitUntilAsync(Func<bool> condition,
        [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string description = "") =>
        TestWait.UntilAsync(condition, description);
}
