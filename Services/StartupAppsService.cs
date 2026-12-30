using System.Diagnostics;
using DarkClean.Models;

namespace DarkClean.Services;

/// <summary>
/// Reads the sign-in startup entries Windows itself uses (the Run keys and the Startup folders)
/// and turns each of them on or off through the same StartupApproved values Task Manager writes,
/// so nothing is ever deleted from the registry or from disk.
/// </summary>
public sealed class StartupAppsService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunKeyWow64 = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedRun = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string ApprovedRun32 = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32";
    private const string ApprovedFolder = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder";

    public IReadOnlyList<StartupAppEntry> Load(Action<StartupAppEntry, bool>? onToggle = null)
    {
        var rows = new List<StartupAppEntry>();
        ReadRunKey(Microsoft.Win32.Registry.CurrentUser, RunKey, StartupAppSource.UserRegistry, onToggle, rows);
        ReadRunKey(Microsoft.Win32.Registry.LocalMachine, RunKey, StartupAppSource.MachineRegistry, onToggle, rows);
        ReadRunKey(Microsoft.Win32.Registry.LocalMachine, RunKeyWow64, StartupAppSource.MachineRegistryWow64, onToggle, rows);
        ReadStartupFolder(Environment.GetFolderPath(Environment.SpecialFolder.Startup), StartupAppSource.StartupFolder, onToggle, rows);
        ReadStartupFolder(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), StartupAppSource.CommonStartupFolder, onToggle, rows);
        return rows.OrderBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    /// <summary>
    /// Turns one entry on or off. Windows keeps the approval flag next to the entry's own hive: a
    /// per-user entry is approved in HKEY_CURRENT_USER, an all-users entry in HKEY_LOCAL_MACHINE.
    /// Writing the wrong one is why an all-users entry used to come back on after a refresh.
    /// </summary>
    public bool SetEnabled(StartupAppEntry entry, bool enabled)
    {
        try
        {
            var (root, keyPath) = ApprovedLocation(entry.Source);
            using var key = root.CreateSubKey(keyPath, writable: true);
            if (key is null) return false;

            // Task Manager stores a 12-byte binary value: 02/06 means enabled, 03 means disabled.
            var data = new byte[12];
            data[0] = enabled ? (byte)0x02 : (byte)0x03;
            key.SetValue(entry.KeyName, data, Microsoft.Win32.RegistryValueKind.Binary);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Where Windows keeps the on/off flag for an entry from this source.</summary>
    private static (Microsoft.Win32.RegistryKey Root, string Path) ApprovedLocation(StartupAppSource source) => source switch
    {
        StartupAppSource.MachineRegistry => (Microsoft.Win32.Registry.LocalMachine, ApprovedRun),
        StartupAppSource.MachineRegistryWow64 => (Microsoft.Win32.Registry.LocalMachine, ApprovedRun32),
        StartupAppSource.CommonStartupFolder => (Microsoft.Win32.Registry.LocalMachine, ApprovedFolder),
        StartupAppSource.StartupFolder => (Microsoft.Win32.Registry.CurrentUser, ApprovedFolder),
        _ => (Microsoft.Win32.Registry.CurrentUser, ApprovedRun)
    };

    private static void ReadRunKey(Microsoft.Win32.RegistryKey root, string keyPath, StartupAppSource source,
        Action<StartupAppEntry, bool>? onToggle, List<StartupAppEntry> rows)
    {
        try
        {
            using var key = root.OpenSubKey(keyPath, writable: false);
            if (key is null) return;
            foreach (var name in key.GetValueNames())
            {
                if (string.IsNullOrWhiteSpace(name) || IsNoise(name)) continue;
                var command = key.GetValue(name)?.ToString() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(command)) continue;
                var executable = ResolveExecutable(command);
                if (string.IsNullOrWhiteSpace(executable))
                {
                    var trimmed = Environment.ExpandEnvironmentVariables(command.Trim()).Trim('"');
                    executable = ResolveLinkTarget(trimmed);
                }

                rows.Add(new StartupAppEntry(FriendlyName(name, executable), name, command, ReadPublisher(executable), source,
                    ReadApprovedState(source, name), executable, onToggle));
            }
        }
        catch
        {
            // A locked or missing key simply contributes no rows.
        }
    }

    private static void ReadStartupFolder(string folder, StartupAppSource source,
        Action<StartupAppEntry, bool>? onToggle, List<StartupAppEntry> rows)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return;
            foreach (var file in Directory.EnumerateFiles(folder))
            {
                var name = Path.GetFileName(file);
                if (IsNoise(name)) continue;
                var target = ResolveLinkTarget(file);
                rows.Add(new StartupAppEntry(FriendlyName(Path.GetFileNameWithoutExtension(name), target), name, file,
                    ReadPublisher(target), source, ReadApprovedState(source, name), target, onToggle));
            }
        }
        catch
        {
            // Ignore unreadable folders.
        }
    }

    /// <summary>Files Windows or Explorer leave in the Startup folders that are not applications.</summary>
    private static bool IsNoise(string name) =>
        name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)
        || name.Equals("thumbs.db", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith('~');

    /// <summary>Prefers the name the program gives itself over a registry value name.</summary>
    private static string FriendlyName(string registryName, string executable)
    {
        if (IsNoise(registryName)) return registryName;
        try
        {
            if (!string.IsNullOrWhiteSpace(executable))
            {
                var description = FileVersionInfo.GetVersionInfo(executable).FileDescription?.Trim();
                if (!string.IsNullOrWhiteSpace(description) && !IsGenericName(description)) return description;
            }
        }
        catch
        {
            // Fall back to the registry name below.
        }
        return registryName;
    }

    /// <summary>Descriptions like "Update" say less than the name the entry is registered under.</summary>
    private static bool IsGenericName(string description)
    {
        string[] generic = { "update", "updater", "setup", "installer", "launcher", "application", "app", "tray" };
        return generic.Contains(description.Trim(), StringComparer.OrdinalIgnoreCase);
    }

    private static bool ReadApprovedState(StartupAppSource source, string valueName)
    {
        try
        {
            var (root, approvedPath) = ApprovedLocation(source);
            using var key = root.OpenSubKey(approvedPath, writable: false);
            if (key?.GetValue(valueName) is not byte[] data || data.Length == 0) return true;
            // 0x03 disables the entry; 0x02 and 0x06 leave it enabled.
            return data[0] != 0x03;
        }
        catch
        {
            return true;
        }
    }

    private static string ResolveExecutable(string command)
    {
        try
        {
            var text = Environment.ExpandEnvironmentVariables(command.Trim());
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;

            if (text.StartsWith('"'))
            {
                var end = text.IndexOf('"', 1);
                if (end > 1)
                {
                    var quoted = text[1..end];
                    if (File.Exists(quoted)) return quoted;
                }
            }

            // Unquoted commands often carry arguments after an exe path that itself has spaces,
            // so walk back through every ".exe" and take the longest one that really exists.
            var index = text.LastIndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            while (index > 0)
            {
                var candidate = text[..(index + 4)].Trim().Trim('"');
                if (File.Exists(candidate)) return candidate;
                if (index <= 1) break;
                index = text.LastIndexOf(".exe", index - 1, StringComparison.OrdinalIgnoreCase);
            }

            return string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    /// <summary>Follows a shortcut to the program it points at, so the row can show its real icon.</summary>
    private static string ResolveLinkTarget(string linkPath)
    {
        try
        {
            if (!linkPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || !File.Exists(linkPath))
                return string.Empty;
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null) return string.Empty;
            dynamic? shell = Activator.CreateInstance(shellType);
            if (shell is null) return string.Empty;
            dynamic shortcut = shell.CreateShortcut(linkPath);
            string target = shortcut.TargetPath;
            return File.Exists(target) ? target : string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string ReadPublisher(string executable)
    {
        if (string.IsNullOrWhiteSpace(executable)) return string.Empty;
        try
        {
            var signature = AuthenticodeVerifier.Inspect(executable);
            return signature.Publisher ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }
}
