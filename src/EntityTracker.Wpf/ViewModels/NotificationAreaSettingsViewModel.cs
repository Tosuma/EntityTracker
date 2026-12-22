using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using EntityTracker.Infrastructure.Configuration;
using EntityTracker.Wpf.Commands;
using EntityTracker.Wpf.Services;
using EntityTracker.Application.Diagnostics;
using Microsoft.Extensions.Logging;

namespace EntityTracker.Wpf.ViewModels;

/// <summary>
/// Whether EntityTracker keeps running in the notification area (an icon there while it runs, and closing the
/// window hides it instead of quitting), and whether it shows Windows notifications.
/// </summary>
public sealed class NotificationAreaSettingsViewModel : INotifyPropertyChanged
{
    private static readonly ILogger Logger = AppLogging.CreateLogger<NotificationAreaSettingsViewModel>();

    private readonly EntityTrackerSettingsStore _store;
    private readonly AsyncCommand _toggle;
    private readonly AsyncCommand _toggleWindowsNotifications;
    private bool _showWindowsNotifications;
    private readonly NotificationCenter? _notifications;
    private bool _isEnabled;
    private bool _isBusy;
    private bool _noticeShown;
    private string? _errorMessage;

    public NotificationAreaSettingsViewModel(EntityTrackerSettingsStore store,
        EntityTrackerSettings initial,
        NotificationCenter? notifications = null)
    {
        _notifications = notifications;
        _store = store;
        _isEnabled = initial.KeepRunningInNotificationArea;
        _noticeShown = initial.TrayNoticeShown;
        _showWindowsNotifications = initial.ShowWindowsNotifications;
        _toggle = new AsyncCommand(ToggleAsync, () => !IsBusy);
        _toggleWindowsNotifications = new AsyncCommand(ToggleWindowsNotificationsAsync, () => !IsBusy);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler<bool>? Changed;
    public bool IsEnabled => _isEnabled;
    public bool IsBusy => _isBusy;
    public bool HasError => !string.IsNullOrWhiteSpace(_errorMessage);
    public ICommand ToggleCommand => _toggle;

    /// <summary>Whether EntityTracker shows Windows notifications, such as for a new or required update.</summary>
    public bool ShowWindowsNotifications => _showWindowsNotifications;
    public ICommand ToggleWindowsNotificationsCommand => _toggleWindowsNotifications;

    /// <summary>
    /// Takes the one-time "still running" notice: true the first time the window hides to the notification
    /// area, and records that it was shown. False after that.
    /// </summary>
    public async Task<bool> TakeFirstHideNoticeAsync()
    {
        if (_noticeShown) return false;
        _noticeShown = true;
        try
        {
            await _store.SaveTrayNoticeShownAsync();
        }
        catch (Exception exception)
        {
            // Not worth a notice of its own: at worst the hint shows once more on the next start.
            Logger.LogWarning(exception, "The notification area notice could not be recorded as shown.");
        }
        return true;
    }

    private async Task ToggleAsync()
    {
        _isBusy = true;
        _errorMessage = null;
        NotifyState();
        try
        {
            bool next = !_isEnabled;
            await _store.SaveKeepRunningInNotificationAreaAsync(next);
            _isEnabled = next;
            Logger.LogInformation("Keep running in the notification area turned {State}.", next ? "on" : "off");
            Changed?.Invoke(this, next);
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "The notification area setting could not be saved.");
            ReportError("Keeping EntityTracker in the notification area could not be saved. Check the settings file and retry.");
        }
        finally
        {
            _isBusy = false;
            NotifyState();
        }
    }

    private async Task ToggleWindowsNotificationsAsync()
    {
        _isBusy = true;
        _errorMessage = null;
        NotifyState();
        try
        {
            bool next = !_showWindowsNotifications;
            await _store.SaveShowWindowsNotificationsAsync(next);
            _showWindowsNotifications = next;
            Logger.LogInformation("Windows notifications turned {State}.", next ? "on" : "off");
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "The Windows notifications setting could not be saved.");
            ReportError("Showing Windows notifications could not be saved. Check the settings file and retry.");
        }
        finally
        {
            _isBusy = false;
            NotifyState();
        }
    }

    private void NotifyState()
    {
        OnPropertyChanged(nameof(IsEnabled));
        OnPropertyChanged(nameof(ShowWindowsNotifications));
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(HasError));
        _toggle.NotifyCanExecuteChanged();
        _toggleWindowsNotifications.NotifyCanExecuteChanged();
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    private void ReportError(string message)
    {
        _errorMessage = message;
        _notifications?.Show("Settings", message, NotificationKind.Failure);
    }
}
