using System.Globalization;

using EntityTracker.Theme;

namespace EntityTracker.Wpf.Services;

/// <summary>What the notification area menu shows depends on: read from the app when the menu opens.</summary>
/// <param name="WindowTitle">The window's title, which also names a test data folder.</param>
/// <param name="IsSyncing">Whether a Project sync is running.</param>
/// <param name="LastSyncedUtc">When a Project last synced successfully, or null when none has yet.</param>
/// <param name="UpdateVersion">The version of an available or required update, or null when there is none.</param>
/// <param name="HasProject">Whether a Project is selected, so its dashboard can open.</param>
/// <param name="HasTracker">Whether a Tracker is selected, so its overview can open.</param>
public sealed record NotificationAreaStatus(
    string WindowTitle,
    bool IsSyncing,
    DateTimeOffset? LastSyncedUtc,
    string? UpdateVersion,
    bool HasProject,
    bool HasTracker);

/// <summary>The notification area menu's changing labels and which items can be used.</summary>
public sealed record NotificationAreaMenuState(
    string ToolTip,
    string LastSyncedText,
    bool CanSyncNow,
    string UpdateText,
    bool HasUpdate,
    bool CanOpenProjectDashboard,
    bool CanOpenOverview);

/// <summary>
/// Works out the notification area menu from the app's state, without any WinForms or WPF types, so it can be
/// tested. <see cref="NotificationAreaIcon"/> draws the result.
/// </summary>
public static class NotificationAreaMenuModel
{
    public const string OpenText = "Open EntityTracker";
    public const string SyncNowText = "Sync now";
    public const string ProjectDashboardText = "Project dashboard";
    public const string OverviewText = "Overview";
    public const string SettingsText = "Settings";
    public const string HelpText = "Help";
    public const string CheckForUpdatesText = "Check for updates";
    public const string OpenDataFolderText = "Open data folder";
    public const string OpenLogFolderText = "Open log folder";
    public const string ExitText = "Exit";

    /// <summary>The longest tooltip Windows shows for a notification area icon.</summary>
    public const int MaxToolTipLength = 127;

    public static NotificationAreaMenuState Build(NotificationAreaStatus status, DateTimeOffset now, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(zone);
        bool hasUpdate = status.UpdateVersion is not null;
        string toolTip = hasUpdate ? $"{status.WindowTitle} – update available" : status.WindowTitle;
        if (toolTip.Length > MaxToolTipLength) toolTip = toolTip[..(MaxToolTipLength - 1)] + "…";
        return new NotificationAreaMenuState(
            toolTip,
            DescribeLastSync(status.IsSyncing, status.LastSyncedUtc, now, zone),
            !status.IsSyncing,
            hasUpdate ? $"Install update ({status.UpdateVersion})" : CheckForUpdatesText,
            hasUpdate,
            status.HasProject,
            status.HasTracker);
    }

    /// <summary>"Syncing now", "Last synced 14:32" today, "Last synced 21 Dec 14:32" before, or "Not synced yet".</summary>
    public static string DescribeLastSync(bool isSyncing, DateTimeOffset? lastSyncedUtc, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (isSyncing) return "Syncing now";
        if (lastSyncedUtc is not { } last) return "Not synced yet";
        DateTimeOffset local = TimeZoneInfo.ConvertTime(last, zone);
        DateTimeOffset today = TimeZoneInfo.ConvertTime(now, zone);
        string time = local.ToString("HH:mm", CultureInfo.InvariantCulture);
        return local.Date == today.Date
            ? $"Last synced {time}"
            : $"Last synced {local.ToString("d MMM", CultureInfo.InvariantCulture)} {time}";
    }
}

/// <summary>The notification area menu's colours, as hex strings from <see cref="ColorScheme"/>.</summary>
public sealed record NotificationAreaMenuPalette(
    string Background, string Text, string DisabledText, string Hover, string Separator, string Border)
{
    public static NotificationAreaMenuPalette Light { get; } = new(
        ColorScheme.App.NotificationAreaMenu.Light.Background,
        ColorScheme.App.NotificationAreaMenu.Light.Text,
        ColorScheme.App.NotificationAreaMenu.Light.DisabledText,
        ColorScheme.App.NotificationAreaMenu.Light.Hover,
        ColorScheme.App.NotificationAreaMenu.Light.Separator,
        ColorScheme.App.NotificationAreaMenu.Light.Border);

    public static NotificationAreaMenuPalette Dark { get; } = new(
        ColorScheme.App.NotificationAreaMenu.Dark.Background,
        ColorScheme.App.NotificationAreaMenu.Dark.Text,
        ColorScheme.App.NotificationAreaMenu.Dark.DisabledText,
        ColorScheme.App.NotificationAreaMenu.Dark.Hover,
        ColorScheme.App.NotificationAreaMenu.Dark.Separator,
        ColorScheme.App.NotificationAreaMenu.Dark.Border);

    public static NotificationAreaMenuPalette For(bool dark) => dark ? Dark : Light;
}

/// <summary>What closing the main window does.</summary>
public enum WindowCloseAction
{
    /// <summary>The window closes at once: an update or a choice to close without syncing.</summary>
    Close,

    /// <summary>The window syncs what isn't synced yet, then closes (#109).</summary>
    SyncThenClose,

    /// <summary>The window hides; EntityTracker keeps running in the notification area.</summary>
    HideToNotificationArea
}

public static class WindowCloseDecision
{
    /// <summary>
    /// Decides what closing the window does. An update or Close without syncing closes at once. With the
    /// notification area setting on, closing hides the window, unless Exit was chosen; otherwise it syncs, then
    /// closes.
    /// </summary>
    public static WindowCloseAction Decide(bool closeWithoutSync, bool updateRequired,
        bool keepRunningInNotificationArea, bool exitRequested) =>
        closeWithoutSync || updateRequired ? WindowCloseAction.Close :
        keepRunningInNotificationArea && !exitRequested ? WindowCloseAction.HideToNotificationArea :
        WindowCloseAction.SyncThenClose;
}
