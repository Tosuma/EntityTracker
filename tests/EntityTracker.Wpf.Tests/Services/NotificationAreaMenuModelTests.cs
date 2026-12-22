using EntityTracker.Theme;
using EntityTracker.Wpf.Services;

namespace EntityTracker.Wpf.Tests.Services;

public sealed class NotificationAreaMenuModelTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 13, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Build_WithoutAnUpdate_OffersCheckForUpdatesAndNamesTheWindow()
    {
        NotificationAreaMenuState state = NotificationAreaMenuModel.Build(
            new NotificationAreaStatus("EntityTracker", false, null, null, HasProject: false, HasTracker: false), Now, TimeZoneInfo.Utc);

        Assert.Equal("EntityTracker", state.ToolTip);
        Assert.Equal("Check for updates", state.UpdateText);
        Assert.False(state.HasUpdate);
        Assert.True(state.CanSyncNow);
        Assert.False(state.CanOpenProjectDashboard);
        Assert.False(state.CanOpenOverview);
        Assert.Equal("Not synced yet", state.LastSyncedText);
    }

    [Fact]
    public void Build_WithAnUpdate_OffersToInstallItAndSaysSoInTheToolTip()
    {
        NotificationAreaMenuState state = NotificationAreaMenuModel.Build(
            new NotificationAreaStatus("EntityTracker", false, null, "1.4.0", HasProject: true, HasTracker: false), Now, TimeZoneInfo.Utc);

        Assert.Equal("Install update (1.4.0)", state.UpdateText);
        Assert.True(state.HasUpdate);
        Assert.Equal("EntityTracker – update available", state.ToolTip);
        Assert.True(state.CanOpenProjectDashboard);
        Assert.False(state.CanOpenOverview);
    }

    [Theory]
    [InlineData(UpdateCheckState.Idle, "Check for updates", true)]
    [InlineData(UpdateCheckState.Checking, "Checking for updates", false)]
    [InlineData(UpdateCheckState.UpToDate, "EntityTracker is up to date", false)]
    [InlineData(UpdateCheckState.Failed, "Couldn't check for updates", true)]
    [InlineData(UpdateCheckState.NotAvailable, "No updates for this build", false)]
    public void Build_SaysWhereACheckForUpdatesIs(UpdateCheckState check, string text, bool canUse)
    {
        NotificationAreaMenuState state = NotificationAreaMenuModel.Build(
            new NotificationAreaStatus("EntityTracker", false, null, null, true, true), Now, TimeZoneInfo.Utc, check);

        Assert.Equal(text, state.UpdateText);
        Assert.Equal(canUse, state.CanUseUpdate);
        Assert.False(state.HasUpdate);
    }

    [Fact]
    public void Build_OffersToInstallAnUpdateTheCheckFound()
    {
        NotificationAreaMenuState state = NotificationAreaMenuModel.Build(
            new NotificationAreaStatus("EntityTracker", false, null, "1.4.0", true, true), Now, TimeZoneInfo.Utc,
            NotificationAreaMenuModel.StateAfter(UpdateCheckOutcome.Available));

        Assert.Equal("Install update (1.4.0)", state.UpdateText);
        Assert.True(state.CanUseUpdate);
    }

    [Theory]
    [InlineData(UpdateCheckOutcome.Available, UpdateCheckState.Idle)]
    [InlineData(UpdateCheckOutcome.UpToDate, UpdateCheckState.UpToDate)]
    [InlineData(UpdateCheckOutcome.Failed, UpdateCheckState.Failed)]
    [InlineData(UpdateCheckOutcome.NotAvailable, UpdateCheckState.NotAvailable)]
    public void StateAfter_TurnsACheckResultIntoWhatTheItemSays(UpdateCheckOutcome outcome, UpdateCheckState expected) =>
        Assert.Equal(expected, NotificationAreaMenuModel.StateAfter(outcome));

    [Fact]
    public void Build_WhileExitingInTheBackground_SaysSoAndOffersToExitWithoutSyncing()
    {
        NotificationAreaMenuState state = NotificationAreaMenuModel.Build(
            new NotificationAreaStatus("EntityTracker", true, Now.AddMinutes(-5), "1.4.0", true, true, IsExiting: true),
            Now, TimeZoneInfo.Utc);

        Assert.Equal("EntityTracker – syncing before exit", state.ToolTip);
        Assert.Equal("Syncing before exit", state.LastSyncedText);
        Assert.False(state.CanSyncNow);
        Assert.Equal("Exit without syncing", state.ExitText);
    }

    [Fact]
    public void Build_NotExiting_OffersExit()
    {
        NotificationAreaMenuState state = NotificationAreaMenuModel.Build(
            new NotificationAreaStatus("EntityTracker", false, null, null, true, true), Now, TimeZoneInfo.Utc);

        Assert.Equal("Exit", state.ExitText);
        Assert.True(state.CanSyncNow);
    }

    [Fact]
    public void Build_WhileSyncing_DisablesSyncNow()
    {
        NotificationAreaMenuState state = NotificationAreaMenuModel.Build(
            new NotificationAreaStatus("EntityTracker", true, Now.AddMinutes(-3), null, true, true), Now, TimeZoneInfo.Utc);

        Assert.False(state.CanSyncNow);
        Assert.Equal("Syncing now", state.LastSyncedText);
    }

    [Fact]
    public void Build_KeepsTheToolTipWithinWhatWindowsShows()
    {
        NotificationAreaMenuState state = NotificationAreaMenuModel.Build(
            new NotificationAreaStatus(new string('x', 200), false, null, "1.4.0", false, false), Now, TimeZoneInfo.Utc);

        Assert.Equal(NotificationAreaMenuModel.MaxToolTipLength, state.ToolTip.Length);
        Assert.EndsWith("…", state.ToolTip);
    }

    [Fact]
    public void DescribeLastSync_GivesTheTimeTodayAndTheDateBefore()
    {
        TimeZoneInfo zone = TimeZoneInfo.CreateCustomTimeZone("Test+1", TimeSpan.FromHours(1), "Test+1", "Test+1");

        Assert.Equal("Last synced 13:32",
            NotificationAreaMenuModel.DescribeLastSync(false, Now.AddMinutes(-28), Now, zone));
        Assert.Equal("Last synced 21 Dec 09:15",
            NotificationAreaMenuModel.DescribeLastSync(false, new DateTimeOffset(2026, 12, 21, 8, 15, 0, TimeSpan.Zero), Now, zone));
    }

    [Fact]
    public void Palettes_UseTheColorSchemeAndDifferBetweenLightAndDark()
    {
        Assert.Same(NotificationAreaMenuPalette.Light, NotificationAreaMenuPalette.For(dark: false));
        Assert.Same(NotificationAreaMenuPalette.Dark, NotificationAreaMenuPalette.For(dark: true));
        Assert.Equal(ColorScheme.App.NotificationAreaMenu.Light.Background, NotificationAreaMenuPalette.Light.Background);
        Assert.Equal(ColorScheme.App.NotificationAreaMenu.Dark.Text, NotificationAreaMenuPalette.Dark.Text);
        Assert.NotEqual(NotificationAreaMenuPalette.Light.Background, NotificationAreaMenuPalette.Dark.Background);
        Assert.NotEqual(NotificationAreaMenuPalette.Light.Text, NotificationAreaMenuPalette.Dark.Text);
        Assert.NotEqual(NotificationAreaMenuPalette.Light.Hover, NotificationAreaMenuPalette.Dark.Hover);
    }

    [Theory]
    [InlineData(false, false, true, false, WindowCloseAction.HideToNotificationArea)]
    [InlineData(false, false, true, true, WindowCloseAction.SyncThenClose)]
    [InlineData(false, false, false, false, WindowCloseAction.SyncThenClose)]
    [InlineData(true, false, true, false, WindowCloseAction.Close)]
    [InlineData(false, true, true, false, WindowCloseAction.Close)]
    [InlineData(true, false, false, true, WindowCloseAction.Close)]
    public void WindowCloseDecision_HidesOnlyWhenTheSettingIsOnAndExitWasNotChosen(bool closeWithoutSync,
        bool updateRequired, bool keepRunning, bool exitRequested, WindowCloseAction expected) =>
        Assert.Equal(expected, WindowCloseDecision.Decide(closeWithoutSync, updateRequired, keepRunning, exitRequested));
}
