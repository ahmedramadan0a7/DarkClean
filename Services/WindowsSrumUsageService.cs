using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using DarkClean.Helpers;
using DarkClean.Models;
using SrumData;

namespace DarkClean.Services;

/// <summary>
/// Reads Windows' own System Resource Usage Monitor (SRUM) network table.
/// Windows retains per-application sent/received counters for roughly 30 days and
/// periodically flushes them. SrumData reads a working copy and does not modify SRUDB.dat.
/// </summary>
public sealed class WindowsSrumUsageService
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(10);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private WindowsSrumHistorySnapshot? _cached;
    private DateTime _cachedAtUtc;
    private ulong? _cachedInterfaceLuid;
    private long? _cachedResetAfterUtcTicks;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint QueryDosDevice(string deviceName, StringBuilder targetPath, int maxChars);

    public async Task<WindowsSrumHistorySnapshot> GetLast30DaysAsync(DateTimeOffset? resetAfterUtc = null, CancellationToken cancellationToken = default)
    {
        var activeAdapter = WindowsNetworkAdapterResolver.ResolveDefaultRouteAdapter();
        var activeLuid = activeAdapter?.InterfaceLuid;
        var resetTicks = resetAfterUtc?.UtcDateTime.Ticks;
        if (_cached is not null && _cachedInterfaceLuid == activeLuid && _cachedResetAfterUtcTicks == resetTicks && DateTime.UtcNow - _cachedAtUtc < CacheDuration)
            return _cached;

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_cached is not null && _cachedInterfaceLuid == activeLuid && _cachedResetAfterUtcTicks == resetTicks && DateTime.UtcNow - _cachedAtUtc < CacheDuration)
                return _cached;

            var result = await Task.Run(() => ReadLast30Days(activeAdapter, resetAfterUtc), cancellationToken).ConfigureAwait(false);
            _cached = result;
            _cachedInterfaceLuid = activeLuid;
            _cachedResetAfterUtcTicks = resetTicks;
            _cachedAtUtc = DateTime.UtcNow;
            return result;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static WindowsSrumHistorySnapshot ReadLast30Days(WindowsNetworkAdapterIdentity? activeAdapter, DateTimeOffset? resetAfterUtc)
    {
        if (activeAdapter is null)
            return WindowsSrumHistorySnapshot.Unavailable("Windows could not identify the active network adapter. The report was not allowed to sum all adapters because that can overstate the value shown by Windows Settings.");

        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var databasePath = Path.Combine(windows, "System32", "sru", "SRUDB.dat");
        var softwareHivePath = Path.Combine(windows, "System32", "config", "SOFTWARE");

        if (!File.Exists(databasePath))
            return WindowsSrumHistorySnapshot.Unavailable("Windows SRUM database was not found.");

        string? workingFolder = null;
        try
        {
            // SrumData copies SRUDB.dat and its transaction logs to this temporary folder,
            // then deletes its private workspace. The live Windows database stays untouched.
            var localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var tempRoot = Path.Combine(localData, "DarkClean", "SrumReader");
            Directory.CreateDirectory(tempRoot);
            var scanFolder = Path.Combine(tempRoot, $"scan-{Environment.ProcessId}-{Guid.NewGuid():N}");
            workingFolder = scanFolder;
            Directory.CreateDirectory(scanFolder);

            var softwareHive = File.Exists(softwareHivePath) ? softwareHivePath : null;
            var srum = new Srum(databasePath, softwareHive!, scanFolder);
            var nowUtc = DateTimeOffset.UtcNow;
            var rollingCutoffUtc = nowUtc.AddDays(-30);
            // Reset applies only to DarkClean's report. The protected Windows SRUM database is never modified.
            var cutoffUtc = resetAfterUtc.HasValue && resetAfterUtc.Value > rollingCutoffUtc
                ? resetAfterUtc.Value
                : rollingCutoffUtc;
            var totals = new Dictionary<string, AppTotals>(StringComparer.OrdinalIgnoreCase);
            long receivedTotal = 0;
            long sentTotal = 0;
            DateTime? first = null;
            DateTime? last = null;
            var entriesRead = 0;

            // NetworkUsages is a public readonly Dictionary<int, NetworkUsage> field,
            // not a property. Each row already contains the AppMap-resolved executable identity.
            foreach (var row in srum.NetworkUsages.Values)
            {
                // SRUM stores one application's counters separately for each interface LUID.
                // Windows Settings shows usage for a selected adapter, not the sum of every
                // Wi-Fi/Ethernet/VPN/virtual adapter on the machine.
                var rowInterfaceLuid = ReadUInt64Member(row, "InterfaceLuid");
                if (!rowInterfaceLuid.HasValue || rowInterfaceLuid.Value != activeAdapter.InterfaceLuid)
                    continue;

                var timestamp = row.Timestamp;
                if (timestamp < cutoffUtc || timestamp > nowUtc.AddHours(2))
                    continue;

                var received = Math.Max(0L, row.BytesReceived);
                var sent = Math.Max(0L, row.BytesSent);
                if (received == 0 && sent == 0)
                    continue;

                var exeInfo = row.ExeInfo ?? string.Empty;
                var description = row.ExeInfoDescription ?? string.Empty;
                var executablePath = ResolveDevicePath(ExtractExecutablePath(exeInfo));
                var displayName = ResolveDisplayName(description, executablePath, exeInfo, row.AppId);
                var key = !string.IsNullOrWhiteSpace(executablePath)
                    ? executablePath.ToLowerInvariant()
                    : $"{displayName.ToLowerInvariant()}#{row.AppId.ToString(CultureInfo.InvariantCulture)}";

                if (!totals.TryGetValue(key, out var app))
                    totals[key] = app = new AppTotals(displayName, executablePath);

                app.Received = SafeAdd(app.Received, received);
                app.Sent = SafeAdd(app.Sent, sent);
                receivedTotal = SafeAdd(receivedTotal, received);
                sentTotal = SafeAdd(sentTotal, sent);
                var utc = timestamp.UtcDateTime;
                first = !first.HasValue || utc < first.Value ? utc : first;
                last = !last.HasValue || utc > last.Value ? utc : last;
                entriesRead++;
            }

            var apps = totals.Values
                .Where(x => x.Received > 0 || x.Sent > 0)
                .OrderByDescending(x => SafeAdd(x.Received, x.Sent))
                .Take(30)
                .Select(x => new NetworkAppHistoryUsage
                {
                    Name = x.Name,
                    ExecutablePath = x.Path,
                    ApplicationIcon = ProcessIconService.TryGetIcon(x.Path) ?? ProcessIconService.GetDefaultIcon(),
                    DownloadedBytes = x.Received,
                    UploadedBytes = x.Sent
                })
                .ToArray();

            var resetUtc = resetAfterUtc.GetValueOrDefault();
            var resetLocalTime = resetAfterUtc?.ToLocalTime();
            var isSinceReset = resetAfterUtc.HasValue && resetUtc > rollingCutoffUtc;
            var periodLabel = isSinceReset && resetLocalTime.HasValue
                ? $"since DarkClean reset at {resetLocalTime.Value:g}"
                : "in the last 30 days";
            var status = entriesRead > 0
                ? $"Windows SRUM history loaded for adapter '{activeAdapter.Name}' ({entriesRead:N0} records) {periodLabel}."
                : $"Windows SRUM was read successfully, but adapter '{activeAdapter.Name}' has no per-application network records {periodLabel}.";

            if (srum.SoftwareHiveNotAccessed)
                status += " App friendly names may be incomplete because Windows denied access to the SOFTWARE registry hive.";
            if (srum.Warnings.Count > 0)
                status += $" Windows reported {srum.Warnings.Count:N0} SRUM parsing warning(s).";

            return new WindowsSrumHistorySnapshot(
                true,
                receivedTotal,
                sentTotal,
                first ?? DateTime.MinValue,
                last ?? DateTime.MinValue,
                apps,
                status)
            {
                InterfaceName = activeAdapter.Name
            };
        }
        catch (Exception ex)
        {
            var message = ex switch
            {
                UnauthorizedAccessException => "Windows denied access to SRUM. Administrator permission is required to read Windows application usage history on this PC.",
                FileNotFoundException => "The Windows SRUM database or one of its required files is missing.",
                FileLoadException or TypeLoadException => "The SRUM reader library could not be loaded. Restore NuGet packages and try again.",
                _ => $"Could not read Windows SRUM history: {ex.Message}"
            };
            return WindowsSrumHistorySnapshot.Unavailable(message);
        }
        finally
        {
            if (!string.IsNullOrWhiteSpace(workingFolder))
            {
                try { if (Directory.Exists(workingFolder)) Directory.Delete(workingFolder, recursive: true); }
                catch { /* Leave temporary files if another process is still releasing a handle. */ }
            }
        }
    }

    private static string ResolveDisplayName(string description, string executablePath, string raw, int appId)
    {
        if (!string.IsNullOrWhiteSpace(description)
            && !description.Contains('\\')
            && !description.Contains(".exe", StringComparison.OrdinalIgnoreCase))
            return description.Trim();

        if (!string.IsNullOrWhiteSpace(executablePath))
        {
            try
            {
                var version = FileVersionInfo.GetVersionInfo(executablePath);
                if (!string.IsNullOrWhiteSpace(version.FileDescription)) return version.FileDescription.Trim();
                if (!string.IsNullOrWhiteSpace(version.ProductName)) return version.ProductName.Trim();
            }
            catch { }

            return Path.GetFileNameWithoutExtension(executablePath);
        }

        return ExtractReadableName(raw, appId);
    }

    private static string ResolveDevicePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return path;
        if (path.StartsWith(@"\??\", StringComparison.OrdinalIgnoreCase))
            path = path[4..];
        if (path.StartsWith(@"\\?\", StringComparison.OrdinalIgnoreCase))
            path = path[4..];
        if (!path.StartsWith(@"\Device\", StringComparison.OrdinalIgnoreCase)) return path;

        foreach (var drive in DriveInfo.GetDrives())
        {
            var name = drive.Name.Length >= 2 ? drive.Name[..2] : drive.Name;
            if (name.Length != 2 || name[1] != ':') continue;
            try
            {
                var target = new StringBuilder(1024);
                if (QueryDosDevice(name, target, target.Capacity) == 0) continue;
                var devicePrefix = target.ToString();
                if (path.StartsWith(devicePrefix, StringComparison.OrdinalIgnoreCase))
                    return name + path[devicePrefix.Length..];
            }
            catch { }
        }
        return path;
    }

    private static string ExtractExecutablePath(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var candidates = raw.Split('!', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var candidate in candidates)
        {
            var value = candidate.Trim().Trim('"');
            var match = Regex.Match(value, @"(?i)(?:[a-z]:\\|\\\\\?\\|\\Device\\)[^!\r\n]*?\.exe");
            if (match.Success) return match.Value.Trim('"');
            if (value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                && (value.Contains('\\') || value.Contains('/')))
                return value;
        }
        return string.Empty;
    }

    private static string ExtractReadableName(string raw, int appId)
    {
        if (!string.IsNullOrWhiteSpace(raw))
        {
            var parts = raw.Split('!', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var readable = parts.FirstOrDefault(x => !x.Contains(':') && !x.Contains('\\') && x.Length is > 1 and < 100);
            if (!string.IsNullOrWhiteSpace(readable)) return readable;
        }
        return appId <= 0 ? "Unknown application" : $"Application {appId}";
    }

    private static ulong? ReadUInt64Member(object instance, string memberName)
    {
        try
        {
            var type = instance.GetType();
            var value = type.GetProperty(memberName, BindingFlags.Instance | BindingFlags.Public)?.GetValue(instance)
                ?? type.GetField(memberName, BindingFlags.Instance | BindingFlags.Public)?.GetValue(instance);
            return value switch
            {
                ulong unsignedValue => unsignedValue,
                long signedValue => unchecked((ulong)signedValue),
                uint unsignedValue => unsignedValue,
                int signedValue => unchecked((ulong)signedValue),
                null => null,
                _ => Convert.ToUInt64(value, CultureInfo.InvariantCulture)
            };
        }
        catch { return null; }
    }

    private static long SafeAdd(long left, long right) => left > long.MaxValue - right ? long.MaxValue : left + right;

    private sealed class AppTotals(string name, string path)
    {
        public string Name { get; } = name;
        public string Path { get; } = path;
        public long Received { get; set; }
        public long Sent { get; set; }
    }
}

public sealed record WindowsSrumHistorySnapshot(
    bool IsAvailable,
    long BytesReceived,
    long BytesSent,
    DateTime FirstDateUtc,
    DateTime LastDateUtc,
    IReadOnlyList<NetworkAppHistoryUsage> Apps,
    string Status)
{
    public string InterfaceName { get; init; } = string.Empty;

    public static WindowsSrumHistorySnapshot Unavailable(string status) =>
        new(false, 0, 0, DateTime.MinValue, DateTime.MinValue, Array.Empty<NetworkAppHistoryUsage>(), status);
}
