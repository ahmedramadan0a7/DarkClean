using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace DarkClean.Services;

/// <summary>
/// Resolves the interface theme from the Windows personalisation settings and swaps the
/// application resource dictionary, so the whole window follows the system light/dark mode.
/// </summary>
public static class ThemeService
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private static bool _watching;
    private static string _preference = "System";
    private static string _applied = string.Empty;

    /// <summary>Raised after the resource dictionary changed, so windows can repaint their chrome.</summary>
    public static event Action<string>? ThemeChanged;

    /// <summary>"System", "Dark" or "Light" — what the user picked in Settings.</summary>
    public static string Preference
    {
        get => _preference;
        set => _preference = Normalise(value);
    }

    public static string Normalise(string? value) => value switch
    {
        "Dark" => "Dark",
        "Light" => "Light",
        _ => "System"
    };

    /// <summary>True when Windows itself is in its light mode (AppsUseLightTheme = 1).</summary>
    public static bool IsSystemLightTheme()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(PersonalizeKey, writable: false);
            if (key?.GetValue("AppsUseLightTheme") is int apps) return apps != 0;
            if (key?.GetValue("SystemUsesLightTheme") is int system) return system != 0;
        }
        catch
        {
            // A restricted registry keeps the dark interface instead of failing.
        }
        return false;
    }

    /// <summary>Turns a stored preference into the theme that should actually be shown.</summary>
    public static string Resolve(string? preference) => Normalise(preference) switch
    {
        "Dark" => "Dark",
        "Light" => "Light",
        _ => IsSystemLightTheme() ? "Light" : "Dark"
    };

    public static string Applied => _applied;

    /// <summary>Stores the preference and applies the resolved theme to the whole application.</summary>
    public static void Apply(string? preference)
    {
        Preference = preference ?? "System";
        var theme = Resolve(_preference);
        ApplyResources(theme);
        var changed = !string.Equals(theme, _applied, StringComparison.Ordinal);
        _applied = theme;
        if (changed) ThemeChanged?.Invoke(theme);
    }

    private static void ApplyResources(string theme)
    {
        var app = Application.Current;
        if (app is null) return;
        var dictionaries = app.Resources.MergedDictionaries;
        var old = dictionaries.FirstOrDefault(d => d.Source?.OriginalString.Contains("Theme.xaml", StringComparison.OrdinalIgnoreCase) == true);
        var uri = new Uri($"pack://application:,,,/DarkClean;component/Resources/{(theme == "Light" ? "LightTheme.xaml" : "DarkTheme.xaml")}", UriKind.Absolute);
        var replacement = new ResourceDictionary { Source = uri };
        if (old is null) dictionaries.Insert(0, replacement);
        else
        {
            var index = dictionaries.IndexOf(old);
            dictionaries.Remove(old);
            dictionaries.Insert(Math.Max(0, index), replacement);
        }
    }

    /// <summary>Matches the Windows title bar to the theme so the frame never stays white over a dark page.</summary>
    public static void ApplyWindowChrome(Window? window)
    {
        if (window is null) return;
        try
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero) return;
            var dark = Resolve(_preference) == "Light" ? 0 : 1;
            // 20 is DWMWA_USE_IMMERSIVE_DARK_MODE on Windows 10 2004+; 19 on older builds.
            if (DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int)) != 0)
                DwmSetWindowAttribute(handle, 19, ref dark, sizeof(int));
            // Windows keeps painting the old frame colour until the non-client area is refreshed.
            SetWindowPos(handle, IntPtr.Zero, 0, 0, 0, 0,
                SwpNoMove | SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
        }
        catch
        {
            // Older Windows builds simply keep the default frame colour.
        }
    }

    /// <summary>Re-reads the system setting and repaints when it now resolves to a different theme.</summary>
    public static void Refresh()
    {
        var theme = Resolve(_preference);
        if (string.Equals(theme, _applied, StringComparison.Ordinal)) return;
        ApplyResources(theme);
        _applied = theme;
        ThemeChanged?.Invoke(theme);
    }

    /// <summary>Starts listening for Windows theme changes; safe to call more than once.</summary>
    public static void StartWatching()
    {
        if (_watching) return;
        _watching = true;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    private static void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is not (UserPreferenceCategory.General or UserPreferenceCategory.VisualStyle)) return;
        var app = Application.Current;
        if (app is null) return;
        app.Dispatcher.BeginInvoke(new Action(Refresh));
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;
}
