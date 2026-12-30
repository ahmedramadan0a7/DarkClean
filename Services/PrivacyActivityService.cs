using Microsoft.Win32;
using System.Diagnostics;
using DarkClean.Models;

namespace DarkClean.Services;

/// <summary>
/// Reads Windows CapabilityAccessManager access-history metadata. These timestamps are an
/// OS-maintained activity hint, not a guaranteed hardware-live sensor or per-process kill switch.
/// </summary>
public sealed class PrivacyActivityService
{
    private const string UserRoot = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore";
    private const string MachineRoot = @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore";

    public Task<IReadOnlyList<PrivacyAccessItem>> ReadAsync(CancellationToken cancellationToken = default) =>
        Task.Run<IReadOnlyList<PrivacyAccessItem>>(() =>
        {
            var results = new List<PrivacyAccessItem>();
            var runningApps = BuildRunningAppPathMap();
            ReadRoot(Microsoft.Win32.Registry.CurrentUser, UserRoot, "Current user", results, cancellationToken, runningApps);
            ReadRoot(Microsoft.Win32.Registry.LocalMachine, MachineRoot, "Device", results, cancellationToken, runningApps);
            return results
                .GroupBy(x => (x.Capability, x.ApplicationId, x.RegistrySource), StringTupleComparer.Instance)
                .Select(x => x.OrderByDescending(y => y.LastStarted).First())
                .OrderByDescending(x => x.LooksActive)
                .ThenByDescending(x => x.LastStarted)
                .ThenBy(x => x.ApplicationName, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }, cancellationToken);

    private static void ReadRoot(RegistryKey hive, string rootPath, string source, List<PrivacyAccessItem> results, CancellationToken token, IReadOnlyDictionary<string, string> runningApps)
    {
        ReadCapability(hive, rootPath + @"\microphone", PrivacyCapability.Microphone, source, results, token, runningApps);
        ReadCapability(hive, rootPath + @"\webcam", PrivacyCapability.Camera, source, results, token, runningApps);
    }

    private static void ReadCapability(RegistryKey hive, string path, PrivacyCapability capability, string source, List<PrivacyAccessItem> results, CancellationToken token, IReadOnlyDictionary<string, string> runningApps)
    {
        try
        {
            using var root = hive.OpenSubKey(path, writable: false);
            if (root is null) return;
            Walk(root, capability, source, results, token, runningApps, depth: 0);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException or ObjectDisposedException) { }
    }

    private static void Walk(RegistryKey key, PrivacyCapability capability, string source, List<PrivacyAccessItem> results, CancellationToken token, IReadOnlyDictionary<string, string> runningApps, int depth)
    {
        token.ThrowIfCancellationRequested();
        if (depth > 8) return;
        try
        {
            var name = key.Name;
            var leaf = name.Split('\\').LastOrDefault() ?? "Unknown";
            if (!leaf.Equals("microphone", StringComparison.OrdinalIgnoreCase)
                && !leaf.Equals("webcam", StringComparison.OrdinalIgnoreCase)
                && key.GetValue("LastUsedTimeStart") is not null)
            {
                var start = ReadFileTime(key.GetValue("LastUsedTimeStart"));
                var stop = ReadFileTime(key.GetValue("LastUsedTimeStop"));
                var permissionValue = (key.GetValue("Value") as string) ?? "Allow";
                var executablePath = ResolveExecutablePath(leaf, FriendlyName(leaf), runningApps);
                var applicationName = ResolveDisplayName(leaf, executablePath);
                var hasRecent = start.HasValue && DateTime.UtcNow - start.Value < TimeSpan.FromDays(7) && start.Value <= DateTime.UtcNow.AddMinutes(2);
                // Windows sets LastUsedTimeStop to zero while access is ongoing and writes the
                // stop timestamp when the app releases the capability. Do not expire an active
                // session after an arbitrary three-minute window (calls/meetings can last longer).
                var active = start.HasValue && (!stop.HasValue || start.Value > stop.Value)
                    && start.Value <= DateTime.UtcNow.AddMinutes(2);
                results.Add(new PrivacyAccessItem
                {
                    Capability = capability,
                    ApplicationName = applicationName,
                    ApplicationId = leaf,
                    ExecutablePath = executablePath,
                    ApplicationIcon = ProcessIconService.TryGetIcon(executablePath) ?? ProcessIconService.GetDefaultIcon(),
                    RegistrySource = source,
                    LastStarted = start,
                    LastStopped = stop,
                    IsAllowed = !permissionValue.Equals("Deny", StringComparison.OrdinalIgnoreCase),
                    HasRecentActivity = hasRecent,
                    LooksActive = active
                });
            }

            foreach (var childName in key.GetSubKeyNames())
            {
                token.ThrowIfCancellationRequested();
                try { using var child = key.OpenSubKey(childName, writable: false); if (child is not null) Walk(child, capability, source, results, token, runningApps, depth + 1); }
                catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException or ObjectDisposedException) { }
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException or ObjectDisposedException) { }
    }

    private static IReadOnlyDictionary<string, string> BuildRunningAppPathMap()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    var path = process.MainModule?.FileName;
                    if (!string.IsNullOrWhiteSpace(path)) map[process.ProcessName] = path;
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or UnauthorizedAccessException or NotSupportedException) { }
            }
        }
        return map;
    }

    private static string ResolveExecutablePath(string registryLeaf, string applicationName, IReadOnlyDictionary<string, string> runningApps)
    {
        if (Path.IsPathFullyQualified(registryLeaf) && File.Exists(registryLeaf)) return registryLeaf;

        // NonPackaged entries often encode path separators as '#'. Try the decoded path before
        // falling back to a process-name map (which is useful while the application is running).
        var nonPackaged = registryLeaf.StartsWith("NonPackaged", StringComparison.OrdinalIgnoreCase)
            ? registryLeaf["NonPackaged".Length..].TrimStart('\\', '!', '#', '_')
            : registryLeaf;
        var decoded = nonPackaged.Replace('#', Path.DirectorySeparatorChar);
        if (Path.IsPathFullyQualified(decoded) && File.Exists(decoded)) return decoded;

        var candidates = new[] { registryLeaf, applicationName, Path.GetFileNameWithoutExtension(decoded), Path.GetFileNameWithoutExtension(registryLeaf) }
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in candidates)
            if (runningApps.TryGetValue(candidate, out var path)) return path;
        return string.Empty;
    }

    private static string ResolveDisplayName(string registryLeaf, string executablePath)
    {
        if (!string.IsNullOrWhiteSpace(executablePath))
        {
            try
            {
                var version = FileVersionInfo.GetVersionInfo(executablePath);
                var friendly = !string.IsNullOrWhiteSpace(version.ProductName) ? version.ProductName
                    : !string.IsNullOrWhiteSpace(version.FileDescription) ? version.FileDescription
                    : Path.GetFileNameWithoutExtension(executablePath);
                if (!string.IsNullOrWhiteSpace(friendly)) return friendly.Trim();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException) { }
        }
        return FriendlyName(registryLeaf);
    }

    private static DateTime? ReadFileTime(object? raw)
    {
        try
        {
            if (raw is long value && value > 0) return DateTime.FromFileTimeUtc(value);
            if (raw is int intValue && intValue > 0) return DateTime.FromFileTimeUtc(intValue);
            if (raw is byte[] bytes && bytes.Length >= 8)
            {
                var fileTimeValue = BitConverter.ToInt64(bytes, 0);
                if (fileTimeValue > 0) return DateTime.FromFileTimeUtc(fileTimeValue);
            }
            if (long.TryParse(raw?.ToString(), out var parsed) && parsed > 0) return DateTime.FromFileTimeUtc(parsed);
        }
        catch (ArgumentOutOfRangeException) { }
        return null;
    }

    private static string FriendlyName(string id)
    {
        if (id.StartsWith("NonPackaged", StringComparison.OrdinalIgnoreCase))
        {
            var suffix = id["NonPackaged".Length..].TrimStart('\\', '!', '#', '_').Replace('#', Path.DirectorySeparatorChar);
            var pathName = Path.GetFileNameWithoutExtension(suffix);
            return !string.IsNullOrWhiteSpace(pathName) ? pathName : "Desktop application";
        }

        var package = id.Split('_', 2)[0];
        var known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Microsoft.WindowsCamera"] = "Camera",
            ["Microsoft.SkypeApp"] = "Skype",
            ["MicrosoftTeams"] = "Microsoft Teams",
            ["Microsoft.YourPhone"] = "Phone Link",
            ["Microsoft.WindowsSoundRecorder"] = "Sound Recorder",
            ["Microsoft.Windows.Photos"] = "Photos",
            ["Microsoft.WindowsStore"] = "Microsoft Store",
            ["Microsoft.MicrosoftEdge"] = "Microsoft Edge"
        };
        if (known.TryGetValue(package, out var displayName)) return displayName;
        return package.Replace('.', ' ').Replace('_', ' ').Trim();
    }

    private sealed class StringTupleComparer : IEqualityComparer<(PrivacyCapability Capability, string ApplicationId, string RegistrySource)>
    {
        public static readonly StringTupleComparer Instance = new();
        public bool Equals((PrivacyCapability Capability, string ApplicationId, string RegistrySource) x, (PrivacyCapability Capability, string ApplicationId, string RegistrySource) y) =>
            x.Capability == y.Capability && string.Equals(x.ApplicationId, y.ApplicationId, StringComparison.OrdinalIgnoreCase) && string.Equals(x.RegistrySource, y.RegistrySource, StringComparison.OrdinalIgnoreCase);
        public int GetHashCode((PrivacyCapability Capability, string ApplicationId, string RegistrySource) obj) => HashCode.Combine(obj.Capability, StringComparer.OrdinalIgnoreCase.GetHashCode(obj.ApplicationId), StringComparer.OrdinalIgnoreCase.GetHashCode(obj.RegistrySource));
    }
}
