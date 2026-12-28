using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace HostsPal.Infrastructure;

/// <summary>Light and dark colors (Themes\Light.xaml, Themes\Dark.xaml), switchable while running.</summary>
public static partial class Theme
{
    public const string Auto = "auto";
    public const string Light = "light";
    public const string Dark = "dark";

    private static string _setting = Auto;
    private static bool _watching;

    public static bool IsDark { get; private set; }

    /// <summary>Colors that are not part of the resource dictionaries (tray menu) have to follow.</summary>
    public static event Action? Changed;

    /// <summary>Applies "auto" (as set in Windows), "light" or "dark".</summary>
    public static void Apply(string? setting)
    {
        _setting = Normalize(setting);
        Refresh();
        if (_watching) return;
        _watching = true;
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category == UserPreferenceCategory.General)
                Application.Current?.Dispatcher.BeginInvoke(() => Refresh());
        };
    }

    public static string Normalize(string? setting) => setting is Light or Dark ? setting : Auto;

    private static void Refresh()
    {
        bool dark = _setting == Dark || (_setting == Auto && WindowsUsesDark());
        if (dark == IsDark) return;
        IsDark = dark;
        Application.Current.Resources.MergedDictionaries[0] = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/Themes/{(dark ? "Dark" : "Light")}.xaml")
        };
        foreach (Window w in Application.Current.Windows) SetTitleBar(w);
        Changed?.Invoke();
    }

    private static bool WindowsUsesDark()
    {
        try
        {
            return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1) is 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Set by the window style: the title bar follows the theme.</summary>
    public static readonly DependencyProperty TitleBarProperty = DependencyProperty.RegisterAttached(
        "TitleBar", typeof(bool), typeof(Theme), new PropertyMetadata(false, (d, e) =>
        {
            if (d is Window w && e.NewValue is true) w.SourceInitialized += (_, _) => SetTitleBar(w);
        }));

    public static bool GetTitleBar(DependencyObject d) => (bool)d.GetValue(TitleBarProperty);
    public static void SetTitleBar(DependencyObject d, bool value) => d.SetValue(TitleBarProperty, value);

    private static void SetTitleBar(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == 0) return;
        int dark = IsDark ? 1 : 0;
        _ = DwmSetWindowAttribute(hwnd, 20 /* DWMWA_USE_IMMERSIVE_DARK_MODE */, ref dark, sizeof(int));
    }

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);
}
