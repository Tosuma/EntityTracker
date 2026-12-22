using System.IO;
using System.Security;
using EntityTracker.Application.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace EntityTracker.Wpf.Services;

/// <summary>What a Windows notification says, and whether it stays on screen until it is dismissed.</summary>
public sealed record WindowsNotice(string Title, string Message, string ActionText, bool StaysUntilDismissed)
{
    /// <summary>
    /// A new version found by an automatic check. A required one stays until it is dismissed, as Project sync
    /// waits for it; an optional one goes after Windows' notification time, into the Notification Center.
    /// </summary>
    public static WindowsNotice ForUpdate(string version, bool required) => required
        ? new($"EntityTracker {version} is required",
            "Project sync waits until it is installed. Open EntityTracker to update.",
            "Open EntityTracker", StaysUntilDismissed: true)
        : new($"EntityTracker {version} is available",
            "Install it now, or later from Settings › About.",
            "Install update", StaysUntilDismissed: false);

    /// <summary>Exit was chosen with the window hidden, and syncing the changes first is taking a while.</summary>
    public static WindowsNotice SyncingBeforeExit { get; } = new("Syncing before EntityTracker exits",
        "EntityTracker exits when your changes are synced. If they can't be, it opens to say why.",
        "Exit without syncing", StaysUntilDismissed: false);
}

/// <summary>
/// Windows notifications (toasts) from EntityTracker, such as for a new or required update. They don't need the
/// notification area icon. EntityTracker isn't a packaged app, so it registers its name and icon for its
/// notifications under the current user, as Windows asks such apps to.
/// </summary>
public sealed class WindowsNotifications : IDisposable
{
    /// <summary>The ID Windows knows EntityTracker's notifications by. The uninstaller removes its registration.</summary>
    public const string AppId = "EntityTracker";

    private const string RegistrationKey = @"Software\Classes\AppUserModelId\" + AppId;
    private const string ActionArgument = "action";
    private const string OpenArgument = "open";
    private static readonly ILogger Logger = AppLogging.CreateLogger<WindowsNotifications>();

    private readonly Action _open;
    private Action? _act;
    private readonly System.Windows.Threading.Dispatcher _dispatcher;
    private ToastNotifier? _notifier;
    private ToastNotification? _shown;
    private bool _disposed;

    /// <param name="open">Clicking a notification opens the window.</param>
    public WindowsNotifications(Action open)
    {
        ArgumentNullException.ThrowIfNull(open);
        _open = open;
        _dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
    }

    /// <summary>
    /// Shows a notification in place of the last one; <paramref name="act"/> is its button, such as Install update.
    /// A failure is logged; the app notices still show.
    /// </summary>
    public void Show(WindowsNotice notice, Action act)
    {
        ArgumentNullException.ThrowIfNull(notice);
        ArgumentNullException.ThrowIfNull(act);
        if (_disposed) return;
        _act = act;
        try
        {
            _notifier ??= CreateNotifier();
            if (_shown is not null) _notifier.Hide(_shown);
            XmlDocument content = new();
            content.LoadXml(NotificationXml.Build(notice, ActionArgument, OpenArgument));
            ToastNotification toast = new(content);
            toast.Activated += OnActivated;
            _shown = toast;
            _notifier.Show(toast);
            Logger.LogInformation("Showed the Windows notification \"{Title}\".", notice.Title);
        }
        catch (Exception exception)
        {
            Logger.LogWarning(exception, "The Windows notification \"{Title}\" could not be shown.", notice.Title);
        }
    }

    /// <summary>Removes EntityTracker's notifications from the screen and the Notification Center.</summary>
    public void Clear()
    {
        if (_notifier is null) return;
        try
        {
            ToastNotificationManager.History.Clear(AppId);
            _shown = null;
        }
        catch (Exception exception)
        {
            Logger.LogWarning(exception, "EntityTracker's Windows notifications could not be cleared.");
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        // A notification about an update would be out of date once EntityTracker has quit.
        Clear();
        _disposed = true;
    }

    private void OnActivated(ToastNotification sender, object args)
    {
        string arguments = (args as ToastActivatedEventArgs)?.Arguments ?? string.Empty;
        // Windows raises this on a thread of its own.
        _dispatcher.BeginInvoke(() =>
        {
            if (_disposed) return;
            if (arguments == ActionArgument) _act?.Invoke();
            else _open();
        });
    }

    private static ToastNotifier CreateNotifier()
    {
        Register();
        return ToastNotificationManager.CreateToastNotifier(AppId);
    }

    /// <summary>Gives Windows the name and icon to show on EntityTracker's notifications.</summary>
    private static void Register()
    {
        try
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(RegistrationKey);
            key.SetValue("DisplayName", "EntityTracker");
            string icon = Path.Combine(AppContext.BaseDirectory, "Assets", "v2", "EntityTracker.png");
            if (File.Exists(icon)) key.SetValue("IconUri", icon);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or SecurityException or IOException)
        {
            // Not fatal: Windows then shows the notification without EntityTracker's name and icon.
            Logger.LogWarning(exception, "EntityTracker's notification name and icon could not be registered.");
        }
    }
}

/// <summary>The XML Windows builds a notification from.</summary>
public static class NotificationXml
{
    public static string Build(WindowsNotice notice, string actionArgument, string openArgument)
    {
        ArgumentNullException.ThrowIfNull(notice);
        // A reminder stays on screen until it is dismissed; Windows needs one button for that.
        string scenario = notice.StaysUntilDismissed ? " scenario=\"reminder\"" : string.Empty;
        return $"""
            <toast launch="{Escape(openArgument)}"{scenario}>
              <visual>
                <binding template="ToastGeneric">
                  <text>{Escape(notice.Title)}</text>
                  <text>{Escape(notice.Message)}</text>
                </binding>
              </visual>
              <actions>
                <action content="{Escape(notice.ActionText)}" arguments="{Escape(actionArgument)}" activationType="foreground" />
                <action content="" arguments="dismiss" activationType="system" />
              </actions>
            </toast>
            """;
    }

    private static string Escape(string text) => SecurityElement.Escape(text) ?? string.Empty;
}
