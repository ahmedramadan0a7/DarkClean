using System.Collections.Concurrent;
using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using DarkClean.Models;
using DarkClean.Helpers;

namespace DarkClean.Services;

public sealed class ProcessMonitorService
{
    private sealed record CpuSample(TimeSpan CpuTime, long Timestamp);
    private sealed record ServiceProcessSnapshot(HashSet<int> ProcessIds, bool QuerySucceeded);
    private readonly ConcurrentDictionary<int, CpuSample> _samples = new();
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private readonly object _serviceCacheGate = new();
    private ServiceProcessSnapshot? _cachedServiceSnapshot;
    private DateTime _serviceSnapshotCachedAtUtc;
    private readonly string _windowsRoot = Path.GetFullPath(Environment.GetFolderPath(Environment.SpecialFolder.Windows)).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

    public async Task<IReadOnlyList<ProcessInfo>> GetProcessesAsync(CancellationToken cancellationToken = default)
    {
        await _refreshGate.WaitAsync(cancellationToken);
        try
        {
            return await Task.Run<IReadOnlyList<ProcessInfo>>(() => GetProcesses(cancellationToken), cancellationToken);
        }
        finally { _refreshGate.Release(); }
    }

    /// <summary>
    /// Resolves only the PIDs that have emitted network events. This avoids a full process,
    /// signature, CPU, RAM and icon scan every time the network page refreshes.
    /// </summary>
    public async Task<IReadOnlyList<ProcessInfo>> GetNetworkProcessCandidatesAsync(
        IEnumerable<int> processIds, CancellationToken cancellationToken = default)
    {
        var ids = processIds.Where(id => id > 4).Distinct().ToArray();
        if (ids.Length == 0) return Array.Empty<ProcessInfo>();

        return await Task.Run<IReadOnlyList<ProcessInfo>>(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var serviceSnapshot = GetCachedRunningServiceProcessIds();

            var results = new List<ProcessInfo>(ids.Length);
            foreach (var processId in ids)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (serviceSnapshot.ProcessIds.Contains(processId)) continue;

                try
                {
                    using var process = Process.GetProcessById(processId);
                    if (process.Id <= 4) continue;

                    var sessionKnown = true;
                    var sessionId = -1;
                    try { sessionId = process.SessionId; }
                    catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or UnauthorizedAccessException)
                    {
                        sessionKnown = false;
                    }
                    if (sessionKnown && sessionId == 0) continue;

                    string name;
                    try { name = process.ProcessName; }
                    catch { name = $"Unknown application ({processId})"; }
                    var path = GetExecutablePath(process);
                    var classification = sessionKnown ? Classify(path, serviceSnapshot.QuerySucceeded) : ProcessClassification.Unknown;
                    if (classification == ProcessClassification.Windows) continue;

                    results.Add(new ProcessInfo
                    {
                        ProcessId = process.Id,
                        Name = name,
                        ExecutablePath = path,
                        ApplicationIcon = ProcessIconService.TryGetIcon(path) ?? ProcessIconService.GetDefaultIcon(),
                        Classification = classification
                    });
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException
                    or System.ComponentModel.Win32Exception or UnauthorizedAccessException or NotSupportedException)
                {
                    // Keep a placeholder for an observed PID if Windows blocks process inspection.
                    // It is explicitly Unknown and only provides identity, never an actionable target.
                    results.Add(new ProcessInfo
                    {
                        ProcessId = processId,
                        Name = $"Unknown application ({processId})",
                        ExecutablePath = string.Empty,
                        ApplicationIcon = ProcessIconService.GetDefaultIcon(),
                        Classification = ProcessClassification.Unknown
                    });
                }
            }

            return results;
        }, cancellationToken);
    }

    private IReadOnlyList<ProcessInfo> GetProcesses(CancellationToken cancellationToken)
    {
        var serviceSnapshot = GetRunningServiceProcessIds();
        var servicePids = serviceSnapshot.ProcessIds;
        var now = Stopwatch.GetTimestamp();
        var results = new List<ProcessInfo>();
        foreach (var process in Process.GetProcesses())
        {
            cancellationToken.ThrowIfCancellationRequested();
            using (process)
            {
                try
                {
                    if (process.Id <= 4 || servicePids.Contains(process.Id)) continue;
                    var sessionId = -1;
                    var sessionKnown = true;
                    try { sessionId = process.SessionId; }
                    catch { sessionKnown = false; /* Retain an uncertain item as Unknown, never allow End Task. */ }
                    if (sessionId == 0) continue; // Session 0 is reserved for services and system processes.

                    string name;
                    try { name = process.ProcessName; }
                    catch { name = $"Process {process.Id}"; }
                    var path = GetExecutablePath(process);
                    var classification = sessionKnown ? Classify(path, serviceSnapshot.QuerySucceeded) : ProcessClassification.Unknown;
                    if (classification == ProcessClassification.Windows) continue;

                    var cpu = 0d;
                    TimeSpan currentCpu;
                    try { currentCpu = process.TotalProcessorTime; }
                    catch { currentCpu = TimeSpan.Zero; classification = ProcessClassification.Unknown; }
                    if (_samples.TryGetValue(process.Id, out var previous))
                    {
                        var elapsedMs = (now - previous.Timestamp) * 1000d / Stopwatch.Frequency;
                        var cpuMs = (currentCpu - previous.CpuTime).TotalMilliseconds;
                        if (elapsedMs > 0 && cpuMs >= 0)
                            cpu = Math.Clamp(cpuMs / (elapsedMs * Math.Max(1, Environment.ProcessorCount)) * 100d, 0d, 100d);
                    }
                    _samples[process.Id] = new CpuSample(currentCpu, now);

                    long memory;
                    try { memory = process.WorkingSet64; }
                    catch { memory = 0; classification = ProcessClassification.Unknown; }
                    var signature = string.IsNullOrWhiteSpace(path) ? new SignatureInfo(false, "Unavailable") : AuthenticodeVerifier.Inspect(path);
                    results.Add(new ProcessInfo
                    {
                        ProcessId = process.Id,
                        Name = name,
                        ExecutablePath = path,
                        Publisher = signature.Publisher,
                        ApplicationIcon = ProcessIconService.TryGetIcon(path) ?? ProcessIconService.GetDefaultIcon(),
                        CpuPercent = cpu,
                        MemoryBytes = memory,
                        Classification = classification
                    });
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or UnauthorizedAccessException or NotSupportedException)
                {
                    // Processes that exit during enumeration may disappear between individual reads.
                }
            }
        }
        var activeIds = results.Select(p => p.ProcessId).ToHashSet();
        foreach (var staleId in _samples.Keys.Where(id => !activeIds.Contains(id)).ToArray()) _samples.TryRemove(staleId, out _);
        return results.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <summary>
    /// Trims only the resident working set of a verified third-party background process.
    /// This does not close the process or release its private allocations. Windows may page
    /// the data out and the application may incur page faults when used again.
    /// </summary>
    public async Task<WorkingSetTrimResult> TrimWorkingSetAsync(ProcessInfo item, CancellationToken cancellationToken = default)
    {
        return await Task.Run(() => TrimCore(item, GetRunningServiceProcessIds()), cancellationToken);
    }

    /// <summary>
    /// Trims a whole batch in one pass. Windows service membership is queried once instead of once
    /// per process, which is what kept the CPU busy during a full Free Up RAM pass.
    /// </summary>
    public async Task<IReadOnlyList<WorkingSetTrimResult>> TrimWorkingSetsAsync(IReadOnlyList<ProcessInfo> items,
        CancellationToken cancellationToken = default)
    {
        return await Task.Run<IReadOnlyList<WorkingSetTrimResult>>(() =>
        {
            var snapshot = GetRunningServiceProcessIds();
            var results = new List<WorkingSetTrimResult>(items.Count);
            foreach (var item in items)
            {
                cancellationToken.ThrowIfCancellationRequested();
                results.Add(TrimCore(item, snapshot));
            }
            return results;
        }, cancellationToken);
    }

    private WorkingSetTrimResult TrimCore(ProcessInfo item, ServiceProcessSnapshot serviceSnapshot)
    {
        if (item.Classification != ProcessClassification.ThirdParty)
            return new WorkingSetTrimResult(false, 0, "Only verified third-party processes can be optimized.");
        if (item.ProcessId == Environment.ProcessId)
            return new WorkingSetTrimResult(false, 0, "DarkClean cannot optimize its own process.");

        if (!serviceSnapshot.QuerySucceeded)
            return new WorkingSetTrimResult(false, 0, "Windows service status could not be verified. The process was left unchanged.");
        if (serviceSnapshot.ProcessIds.Contains(item.ProcessId))
            return new WorkingSetTrimResult(false, 0, "The process is used by a Windows service and was protected.");

        var foregroundWindow = GetForegroundWindow();
        if (foregroundWindow == IntPtr.Zero || GetWindowThreadProcessId(foregroundWindow, out var foregroundPid) == 0)
            return new WorkingSetTrimResult(false, 0, "The active application could not be verified. The process was left unchanged.");
        if (foregroundPid == (uint)item.ProcessId)
            return new WorkingSetTrimResult(false, 0, "This is the active foreground application. Switch to another window before optimizing it.");

        try
        {
            using var process = Process.GetProcessById(item.ProcessId);
            if (process.Id <= 4 || process.SessionId == 0)
                return new WorkingSetTrimResult(false, 0, "System and service processes are protected.");
            if (!string.Equals(process.ProcessName, item.Name, StringComparison.OrdinalIgnoreCase))
                return new WorkingSetTrimResult(false, 0, "The process identity changed after the list was refreshed.");

            var currentPath = GetExecutablePath(process);
            if (string.IsNullOrWhiteSpace(currentPath) || string.IsNullOrWhiteSpace(item.ExecutablePath)
                || !string.Equals(Path.GetFullPath(currentPath), Path.GetFullPath(item.ExecutablePath), StringComparison.OrdinalIgnoreCase)
                || Classify(currentPath, serviceSnapshot.QuerySucceeded) != ProcessClassification.ThirdParty)
                return new WorkingSetTrimResult(false, 0, "The executable could not be re-verified as a third-party application.");
            var currentSignature = AuthenticodeVerifier.Inspect(currentPath);
            if (ProcessSafetyClassifier.IsProtectedSecurityProduct(process.ProcessName, currentPath, currentSignature.Publisher))
                return new WorkingSetTrimResult(false, 0, "A recognized security product is protected from memory optimization.");

            process.Refresh();
            var before = Math.Max(0, process.WorkingSet64);
            const uint ProcessSetQuota = 0x0100;
            const uint ProcessQueryInformation = 0x0400;
            var handle = OpenProcess(ProcessSetQuota | ProcessQueryInformation, false, item.ProcessId);
            if (handle == IntPtr.Zero)
                return new WorkingSetTrimResult(false, 0, new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()).Message);

            try
            {
                if (!EmptyWorkingSet(handle))
                    return new WorkingSetTrimResult(false, 0, new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()).Message);
            }
            finally { CloseHandle(handle); }

            process.Refresh();
            var after = Math.Max(0, process.WorkingSet64);
            return new WorkingSetTrimResult(true, Math.Max(0, before - after), "Working-set trim request completed.");
        }
        catch (ArgumentException)
        {
            return new WorkingSetTrimResult(false, 0, "The process exited before it could be optimized.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or UnauthorizedAccessException or NotSupportedException)
        {
            return new WorkingSetTrimResult(false, 0, ex.Message);
        }
    }

    public async Task<bool> EndProcessAsync(ProcessInfo item, CancellationToken cancellationToken = default)
    {
        if (!item.CanEnd) return false;
        return await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var process = Process.GetProcessById(item.ProcessId);
            var serviceSnapshot = GetRunningServiceProcessIds();
            if (!serviceSnapshot.QuerySucceeded || process.SessionId == 0 || serviceSnapshot.ProcessIds.Contains(item.ProcessId)) return false;
            if (!string.Equals(process.ProcessName, item.Name, StringComparison.OrdinalIgnoreCase)) return false;
            var currentPath = GetExecutablePath(process);
            if (string.IsNullOrWhiteSpace(currentPath) || Classify(currentPath, serviceSnapshot.QuerySucceeded) != ProcessClassification.ThirdParty) return false;
            if (!string.Equals(Path.GetFullPath(currentPath), Path.GetFullPath(item.ExecutablePath), StringComparison.OrdinalIgnoreCase)) return false;
            var signature = AuthenticodeVerifier.Inspect(currentPath);
            if (ProcessSafetyClassifier.IsProtectedSecurityProduct(process.ProcessName, currentPath, signature.Publisher)) return false;
            process.Kill(entireProcessTree: false);
            process.WaitForExit(3000);
            return true;
        }, cancellationToken);
    }

    private ProcessClassification Classify(string path, bool serviceEnumerationSucceeded)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return ProcessClassification.Unknown;
        string full;
        try { full = Path.GetFullPath(path); }
        catch { return ProcessClassification.Unknown; }
        var isUnderWindows = full.StartsWith(_windowsRoot, StringComparison.OrdinalIgnoreCase);
        if (isUnderWindows)
        {
            var signature = AuthenticodeVerifier.Inspect(full);
            return signature.IsTrusted && signature.Publisher.Contains("Microsoft", StringComparison.OrdinalIgnoreCase)
                ? ProcessClassification.Windows : ProcessClassification.Unknown;
        }
        // If service enumeration failed, retain external executables as Unknown rather than risk
        // presenting a Windows service as a user app or enabling End Task for it.
        return serviceEnumerationSucceeded ? ProcessClassification.ThirdParty : ProcessClassification.Unknown;
    }

    private static string GetExecutablePath(Process process)
    {
        try { return process.MainModule?.FileName ?? string.Empty; }
        catch { return string.Empty; }
    }

    private ServiceProcessSnapshot GetCachedRunningServiceProcessIds()
    {
        lock (_serviceCacheGate)
        {
            if (_cachedServiceSnapshot is not null
                && DateTime.UtcNow - _serviceSnapshotCachedAtUtc < TimeSpan.FromSeconds(30))
                return _cachedServiceSnapshot;

            // The network page refreshes every few seconds. Re-querying every running
            // Windows service through WMI on every tick can stall live rate updates.
            // Cache classification for 30 seconds; safety-sensitive actions still query fresh.
            _cachedServiceSnapshot = GetRunningServiceProcessIds();
            _serviceSnapshotCachedAtUtc = DateTime.UtcNow;
            return _cachedServiceSnapshot;
        }
    }

    private static ServiceProcessSnapshot GetRunningServiceProcessIds()
    {
        var ids = new HashSet<int>();
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT ProcessId FROM Win32_Service WHERE State='Running'");
            using var services = searcher.Get();
            foreach (ManagementObject service in services)
            {
                try
                {
                    var value = service["ProcessId"];
                    if (value is not null && uint.TryParse(value.ToString(), out var id) && id > 0)
                        ids.Add(unchecked((int)id));
                }
                finally { service.Dispose(); }
            }
            return new ServiceProcessSnapshot(ids, true);
        }
        catch
        {
            // When WMI cannot verify services, external processes remain Unknown and cannot be ended.
            return new ServiceProcessSnapshot(ids, false);
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyWorkingSet(IntPtr process);

}

public sealed record WorkingSetTrimResult(bool Success, long EstimatedBytesTrimmed, string Message);
