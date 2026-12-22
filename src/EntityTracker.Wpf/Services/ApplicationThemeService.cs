using System.Windows;

using EntityTracker.Infrastructure.Configuration;

namespace EntityTracker.Wpf.Services;

public sealed class ApplicationThemeService : IApplicationThemeService
{
    public ApplicationAppearance CurrentAppearance { get; private set; } =
        ApplicationAppearance.System;

    /// <summary>
    /// Raised after an appearance is applied: when the Appearance setting changes, and when Windows changes its
    /// app theme while Appearance is System.
    /// </summary>
    public event EventHandler? Applied;

    /// <summary>Whether the app is dark now: Dark, or System while Windows uses its dark app theme.</summary>
    public bool IsDark => CurrentAppearance switch
    {
        ApplicationAppearance.Dark => true,
        ApplicationAppearance.Light => false,
        _ => !WindowsAppsUseLightTheme()
    };

    /// <summary>Reads the Windows app theme: light unless Windows says dark.</summary>
    internal static bool WindowsAppsUseLightTheme()
    {
        try
        {
            using Microsoft.Win32.RegistryKey? key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is not int value || value != 0;
        }
        catch (Exception exception) when (exception is System.Security.SecurityException or System.IO.IOException or UnauthorizedAccessException)
        {
            // Not logged: an unreadable theme key only means the menu is drawn light, as in Windows' default.
            return true;
        }
    }

    public void Apply(ApplicationAppearance appearance)
    {
        if (!Enum.IsDefined(appearance))
        {
            throw new ArgumentOutOfRangeException(nameof(appearance));
        }

#pragma warning disable WPF0001
        if (System.Windows.Application.Current is { } application)
        {
            application.ThemeMode = Map(appearance);
            RefreshEntityTrackerResources(application);
        }
#pragma warning restore WPF0001
        CurrentAppearance = appearance;
        Applied?.Invoke(this, EventArgs.Empty);
    }

#pragma warning disable WPF0001
    internal static ThemeMode Map(ApplicationAppearance appearance) => appearance switch
    {
        ApplicationAppearance.Light => ThemeMode.Light,
        ApplicationAppearance.Dark => ThemeMode.Dark,
        ApplicationAppearance.System => ThemeMode.System,
        _ => throw new ArgumentOutOfRangeException(nameof(appearance))
    };
#pragma warning restore WPF0001

    private static void RefreshEntityTrackerResources(System.Windows.Application application)
    {
        var dictionaries = application.Resources.MergedDictionaries;
        for (int index = 0; index < dictionaries.Count; index++)
        {
            Uri? source = dictionaries[index].Source;
            if (source is null || !source.OriginalString.EndsWith(
                    "Themes/EntityTrackerTheme.xaml",
                    StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            dictionaries[index] = new ResourceDictionary { Source = source };
            return;
        }
    }
}
