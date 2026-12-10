using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using EntityTracker.Infrastructure.Configuration;
using EntityTracker.Wpf.Commands;
using EntityTracker.Wpf.Services;
using EntityTracker.Application.Diagnostics;
using Microsoft.Extensions.Logging;

namespace EntityTracker.Wpf.ViewModels;

/// <summary>Whether Tracker overviews and the dependency graph hide Not relevant entities.</summary>
public sealed class NotRelevantSettingsViewModel : INotifyPropertyChanged
{
    private static readonly ILogger Logger = AppLogging.CreateLogger<NotRelevantSettingsViewModel>();

    private readonly EntityTrackerSettingsStore _store;
    private readonly AsyncCommand _toggle;
    private bool _isEnabled;
    private bool _isBusy;
    private readonly NotificationCenter? _notifications;
    private string? _errorMessage;

    public NotRelevantSettingsViewModel(EntityTrackerSettingsStore store,
        EntityTrackerSettings initial,
        NotificationCenter? notifications = null)
    {
        _notifications = notifications;
        _store = store;
        _isEnabled = initial.HideNotRelevantEntities;
        _toggle = new AsyncCommand(ToggleAsync, () => !IsBusy);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler<bool>? Changed;
    public bool IsEnabled => _isEnabled;
    public bool IsBusy => _isBusy;
    public bool HasError => !string.IsNullOrWhiteSpace(_errorMessage);
    public ICommand ToggleCommand => _toggle;

    private async Task ToggleAsync()
    {
        _isBusy = true;
        _errorMessage = null;
        NotifyState();
        try
        {
            bool next = !_isEnabled;
            await _store.SaveHideNotRelevantEntitiesAsync(next);
            _isEnabled = next;
            Changed?.Invoke(this, next);
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "The hide Not relevant entities setting could not be saved.");
            ReportError("Hiding Not relevant entities could not be saved. Check the settings file and retry.");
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
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(HasError));
        _toggle.NotifyCanExecuteChanged();
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    private void ReportError(string message)
    {
        _errorMessage = message;
        _notifications?.Show("Settings", message, NotificationKind.Failure);
    }
}
