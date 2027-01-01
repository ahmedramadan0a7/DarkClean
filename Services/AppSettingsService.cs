using System.Reflection;
using System.Text.Json;
using Microsoft.Win32;
using System.Windows;

namespace DarkClean.Services;

public sealed class AppSettingsService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private readonly string _settingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DarkClean", "settings.json");
    private AppPreferences _preferences = new();

    public AppPreferences Current => _preferences;

    public AppSettingsService()
    {
        try
        {
            var folder = Path.GetDirectoryName(_settingsPath)!;
            Directory.CreateDirectory(folder);
            if (File.Exists(_settingsPath))
                _preferences = JsonSerializer.Deserialize<AppPreferences>(File.ReadAllText(_settingsPath)) ?? new AppPreferences();
        }
        catch { _preferences = new AppPreferences(); }

        // A settings file written by an older build has no game list yet.
        _preferences.ManualGames ??= new List<string>();

        // Older builds stored a fixed Dark/Light choice because following Windows did not exist yet.
        // Move those settings over once so the interface starts matching the system light/dark mode.
        if (!_preferences.ThemeFollowsSystemMigration)
        {
            _preferences.Theme = "System";
            _preferences.ThemeFollowsSystemMigration = true;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
                var migrated = _settingsPath + ".tmp";
                File.WriteAllText(migrated, JsonSerializer.Serialize(_preferences, new JsonSerializerOptions { WriteIndented = true }));
                File.Move(migrated, _settingsPath, true);
            }
            catch { /* The in-memory value still applies for this session. */ }
        }

        // Treat the Windows per-user Run entry as the source of truth for this toggle,
        // so changes made from Windows Startup Apps are reflected in DarkClean.
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            _preferences.RunAtStartup = key?.GetValue("DarkClean") is not null;
        }
        catch { /* Keep the saved preference if registry access is restricted. */ }
    }

    public void ApplyPreferences()
    {
        ThemeService.Apply(_preferences.Theme);
    }

    public void Save(string theme, string language, bool runAtStartup, bool showCpuInTray, bool showRamInTray, bool showGpuInTray,
        bool ramHotkeyEnabled, uint ramHotkeyModifiers, uint ramHotkeyKey, bool showHotkeyNotification, bool combineTrayIcons,
        string trayNumberColor)
    {
        _preferences.Theme = ThemeService.Normalise(theme);
        _preferences.Language = language is "ar" ? "ar" : "en";
        _preferences.RunAtStartup = runAtStartup;
        _preferences.ShowCpuInTray = showCpuInTray;
        _preferences.ShowRamInTray = showRamInTray;
        _preferences.ShowGpuInTray = showGpuInTray;
        _preferences.RamHotkeyEnabled = ramHotkeyEnabled;
        _preferences.RamHotkeyModifiers = ramHotkeyModifiers;
        _preferences.RamHotkeyKey = ramHotkeyKey;
        _preferences.ShowHotkeyNotification = showHotkeyNotification;
        _preferences.CombineTrayIcons = combineTrayIcons;
        _preferences.TrayNumberColor = NormaliseColor(trayNumberColor);
        ThemeService.Apply(_preferences.Theme);
        ApplyStartup(_preferences.RunAtStartup);
        PersistPreferences();
    }

    /// <summary>Applies and remembers a theme straight away, so changing it in Settings is instant.</summary>
    public void SaveTheme(string theme)
    {
        _preferences.Theme = ThemeService.Normalise(theme);
        ThemeService.Apply(_preferences.Theme);
        PersistPreferences();
    }

    /// <summary>Remembers a game the user picked by hand, so it stays in the Game Mode list.</summary>
    public void AddManualGame(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath)) return;
        string full;
        try { full = Path.GetFullPath(executablePath); }
        catch { return; }
        if (_preferences.ManualGames.Any(path => string.Equals(path, full, StringComparison.OrdinalIgnoreCase))) return;
        _preferences.ManualGames.Add(full);
        PersistPreferences();
    }

    /// <summary>Remembers the automatic optimization switch and its threshold.</summary>
    public void SaveAutoOptimize(bool enabled, int thresholdPercent)
    {
        _preferences.AutoOptimizeEnabled = enabled;
        _preferences.AutoOptimizeThresholdPercent = Math.Clamp(thresholdPercent, 50, 95);
        PersistPreferences();
    }

    /// <summary>Stamps the last automatic pass so the settings page can show it.</summary>
    public void RecordAutoOptimizeRun()
    {
        _preferences.AutoOptimizeLastRunUtc = DateTime.UtcNow;
        PersistPreferences();
    }

    /// <summary>Drops a hand-added game again, for example when its executable was moved.</summary>
    public void RemoveManualGame(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath)) return;
        var removed = _preferences.ManualGames.RemoveAll(path => string.Equals(path, executablePath, StringComparison.OrdinalIgnoreCase));
        if (removed > 0) PersistPreferences();
    }

    private void PersistPreferences()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
            var temp = _settingsPath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_preferences, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, _settingsPath, true);
        }
        catch { /* A read-only profile keeps the choice for this session only. */ }
    }

    /// <summary>Keeps only a plain #RRGGBB value so a broken setting can never stop the icons drawing.</summary>
    private static string NormaliseColor(string? value)
    {
        var text = value?.Trim() ?? string.Empty;
        if (!text.StartsWith('#')) text = "#" + text;
        if (text.Length != 7) return "#0A1624";
        for (var i = 1; i < text.Length; i++)
            if (!Uri.IsHexDigit(text[i])) return "#0A1624";
        return text.ToUpperInvariant();
    }

    public void ApplyStartup(bool enabled)
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
        if (key is null) throw new InvalidOperationException("Could not open the current-user startup registry key.");
        if (!enabled)
        {
            key.DeleteValue("DarkClean", throwOnMissingValue: false);
            return;
        }

        var command = GetStartupCommand();
        key.SetValue("DarkClean", command, RegistryValueKind.String);
    }

    private static string GetStartupCommand()
    {
        var processPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath) && Path.GetFileNameWithoutExtension(processPath).Equals("DarkClean", StringComparison.OrdinalIgnoreCase))
            return $"\"{processPath}\"";

        var assemblyPath = Assembly.GetEntryAssembly()?.Location;
        if (string.IsNullOrWhiteSpace(assemblyPath) || !File.Exists(assemblyPath))
            throw new InvalidOperationException("Save the application as a Windows executable before enabling startup.");

        if (Path.GetExtension(assemblyPath).Equals(".dll", StringComparison.OrdinalIgnoreCase))
            return $"dotnet \"{assemblyPath}\"";
        return $"\"{assemblyPath}\"";
    }

}

public sealed class AppPreferences
{
    // "System" follows the Windows light/dark setting; "Dark"/"Light" pin the interface.
    public string Theme { get; set; } = "System";
    public bool ThemeFollowsSystemMigration { get; set; }
    public string Language { get; set; } = "en";
    public bool RunAtStartup { get; set; }
    public bool ShowCpuInTray { get; set; } = true;
    public bool ShowRamInTray { get; set; } = true;
    public bool ShowGpuInTray { get; set; } = true;
    public bool RamHotkeyEnabled { get; set; }
    // Shows a notification-area balloon with the result after the shortcut runs.
    public bool ShowHotkeyNotification { get; set; } = true;
    // Draws one tray icon with all enabled metrics so they move together in the notification area.
    public bool CombineTrayIcons { get; set; }
    // Colour of the numbers drawn inside the tray icons.
    public string TrayNumberColor { get; set; } = "#0A1624";
    // Win32 MOD_CONTROL | MOD_ALT; default shortcut is Ctrl+Alt+M (disabled until enabled).
    public uint RamHotkeyModifiers { get; set; } = 0x0002 | 0x0001;
    public uint RamHotkeyKey { get; set; } = 0x4D;
    // Optional override for the update manifest URL; empty means the built-in default is used.
    public string UpdateManifestUrl { get; set; } = "";
    // Games the user added by hand, for installs outside the known game library folders.
    public List<string> ManualGames { get; set; } = new();
    // Automatic memory optimization: run the one-click pass when usage stays above the threshold.
    public bool AutoOptimizeEnabled { get; set; }
    public int AutoOptimizeThresholdPercent { get; set; } = 80;
    public DateTime? AutoOptimizeLastRunUtc { get; set; }
}
