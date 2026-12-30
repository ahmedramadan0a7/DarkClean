using System.Diagnostics;
using DarkClean.Models;

namespace DarkClean.Services;

/// <summary>
/// Reads and changes the per-user background permission Windows gives to packaged apps.
/// The global switch is GlobalUserDisabled; each app is controlled by its own
/// BackgroundAccessApplications subkey, which is exactly what the Windows settings page writes.
/// </summary>
public sealed class BackgroundAppsService
{
    private const string Root = @"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications";

    public bool GetGlobalDisabled()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Root, writable: false);
            return key?.GetValue("GlobalUserDisabled") is int value && value != 0;
        }
        catch
        {
            return false;
        }
    }

    public bool SetGlobalDisabled(bool disabled)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Root, writable: true);
            if (key is null) return false;
            key.SetValue("GlobalUserDisabled", disabled ? 1 : 0, Microsoft.Win32.RegistryValueKind.DWord);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public IReadOnlyList<BackgroundAppEntry> Load(Action<BackgroundAppEntry, bool>? onToggle = null)
    {
        var names = ReadStartMenuEntries();
        var rows = new List<BackgroundAppEntry>();
        try
        {
            using var root = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Root, writable: false);
            if (root is null) return rows;

            foreach (var packageFamily in root.GetSubKeyNames())
            {
                if (string.IsNullOrWhiteSpace(packageFamily)) continue;
                // With Start-menu data available, only user-facing apps are listed, the same way the
                // Windows page leaves out the broker and helper packages nobody controls.
                if (names.Count > 0 && !names.ContainsKey(packageFamily)) continue;
                bool enabled;
                try
                {
                    using var appKey = root.OpenSubKey(packageFamily, writable: false);
                    enabled = !(appKey?.GetValue("Disabled") is int disabled && disabled != 0);
                }
                catch
                {
                    enabled = true;
                }

                names.TryGetValue(packageFamily, out var startEntry);
                var display = string.IsNullOrWhiteSpace(startEntry.Name) ? ShortName(packageFamily) : startEntry.Name;
                rows.Add(new BackgroundAppEntry(display, packageFamily, enabled, startEntry.AppId, onToggle));
            }
        }
        catch
        {
            // A locked registry root simply yields an empty list.
        }

        return rows.OrderBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    public bool SetAppDisabled(BackgroundAppEntry entry, bool disabled)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Root + "\\" + entry.PackageFamilyName, writable: true);
            if (key is null) return false;
            key.SetValue("Disabled", disabled ? 1 : 0, Microsoft.Win32.RegistryValueKind.DWord);
            key.SetValue("DisabledByUser", 1, Microsoft.Win32.RegistryValueKind.DWord);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Turns a package family name into something readable when no display name is known.</summary>
    private static string ShortName(string packageFamily)
    {
        var name = packageFamily;
        var underscore = name.IndexOf('_');
        if (underscore > 0) name = name[..underscore];
        if (name.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase)) name = name["Microsoft.".Length..];
        var dot = name.LastIndexOf('.');
        if (dot > 0 && dot < name.Length - 1) name = name[(dot + 1)..];
        return string.IsNullOrWhiteSpace(name) ? packageFamily : name;
    }

    /// <summary>What the Start menu knows about a packaged app: its display name and its app user model id.</summary>
    private readonly record struct StartMenuEntry(string Name, string AppId);

    /// <summary>
    /// Asks the Start menu for the display name and app id of every packaged app, keyed by package
    /// family name. The app id is what lets the shell hand back the app's own tile icon.
    /// </summary>
    private static Dictionary<string, StartMenuEntry> ReadStartMenuEntries()
    {
        var map = new Dictionary<string, StartMenuEntry>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = "-NoProfile -NonInteractive -Command \"Get-StartApps | ForEach-Object { $_.Name + '|' + $_.AppID }\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            if (process is null) return map;
            var output = process.StandardOutput.ReadToEnd();
            _ = process.StandardError.ReadToEnd();
            if (!process.WaitForExit(8000))
            {
                try { process.Kill(); } catch { }
                return map;
            }

            foreach (var line in output.Split('\n'))
            {
                var trimmed = line.Trim();
                var separator = trimmed.LastIndexOf('|');
                if (separator <= 0 || separator >= trimmed.Length - 1) continue;
                var name = trimmed[..separator].Trim();
                var appId = trimmed[(separator + 1)..].Trim();
                var bang = appId.IndexOf('!');
                if (bang <= 0) continue;
                var packageFamily = appId[..bang];
                if (string.IsNullOrWhiteSpace(name)) continue;
                map[packageFamily] = new StartMenuEntry(name, appId);
            }
        }
        catch
        {
            // Fall back to the package family names.
        }
        return map;
    }
}
