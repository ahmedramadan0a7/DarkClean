using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Management;
using System.Runtime.InteropServices;
using DarkClean.Models;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Parsers.Kernel;
using Microsoft.Diagnostics.Tracing.Session;

namespace DarkClean.Services;

/// <summary>
/// Collects device-wide adapter counters without elevation and attributes TCP/UDP traffic to
/// processes through Windows ETW when the caller has permission to start a kernel trace.
/// The NetworkViewModel starts it automatically on DarkClean startup; it runs only while DarkClean is open.
/// </summary>
public sealed class NetworkMonitorService : IDisposable
{
    private sealed class ProcessCounters
    {
        private long _received;
        private long _sent;
        public void Add(long bytes, bool sent)
        {
            if (sent) Interlocked.Add(ref _sent, bytes);
            else Interlocked.Add(ref _received, bytes);
        }
        public (long Received, long Sent) Read() => (Interlocked.Read(ref _received), Interlocked.Read(ref _sent));
    }

    private sealed record PreviousProcessSample(string Key, long Received, long Sent);
    private sealed record AdapterTotals(long Received, long Sent, int ActiveAdapterCount);

    private readonly ProcessMonitorService _processService;
    private readonly NetworkHistoryStore _history = new();
    private readonly WindowsSrumUsageService _windowsSrum = new();
    private readonly ConcurrentDictionary<int, ProcessCounters> _processCounters = new();
    private readonly Dictionary<int, PreviousProcessSample> _previousProcessSamples = new();
    private readonly object _sampleGate = new();
    private TraceEventSession? _traceSession;
    private Task? _traceTask;
    private AdapterTotals? _lastAdapterTotals;
    private long _lastAdapterSampleTimestamp;
    private long _lastProcessSampleTimestamp;
    private int _isMonitoring;
    private int _perProcessAvailable;
    private string _traceStatus = "Per-application monitoring has not started.";

    public NetworkMonitorService(ProcessMonitorService processService) => _processService = processService;

    public bool IsMonitoring => Volatile.Read(ref _isMonitoring) == 1;
    public bool IsPerProcessMonitoringAvailable => Volatile.Read(ref _perProcessAvailable) == 1;
    public string TraceStatus => _traceStatus;

    public async Task<NetworkMonitorStartResult> StartMonitoringAsync(CancellationToken cancellationToken = default)
    {
        if (IsMonitoring)
            return new NetworkMonitorStartResult(true, IsPerProcessMonitoringAvailable, _traceStatus);

        if (_traceTask is { IsCompleted: false } previousTraceTask)
        {
            try { await previousTraceTask.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken); }
            catch (TimeoutException)
            {
                return new NetworkMonitorStartResult(false, false, "The previous ETW session is still stopping. Wait a moment, then start monitoring again.");
            }
        }

        lock (_sampleGate)
        {
            _processCounters.Clear();
            _previousProcessSamples.Clear();
            _lastAdapterTotals = ReadAdapterTotals();
            _lastAdapterSampleTimestamp = Stopwatch.GetTimestamp();
            _lastProcessSampleTimestamp = Stopwatch.GetTimestamp();
            Volatile.Write(ref _perProcessAvailable, 0);
            Volatile.Write(ref _isMonitoring, 1);
        }

        // Attempt ETW directly instead of relying on an administrator-only pre-check.
        // Windows also grants kernel tracing to members of Performance Log Users on some builds.
        // If the session is denied, the caller receives a clear status and can restart elevated.

        var started = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sessionName = $"DarkClean_Network_{Environment.ProcessId}_{Guid.NewGuid():N}";
        _traceTask = Task.Factory.StartNew(
            () => RunTraceSession(sessionName, started),
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);

        string? traceError;
        try
        {
            traceError = await started.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
        }
        catch (TimeoutException)
        {
            traceError = "Windows did not confirm the ETW capture session in time. Device-wide monitoring is still available.";
        }
        catch (OperationCanceledException)
        {
            StopMonitoring();
            throw;
        }

        if (string.IsNullOrWhiteSpace(traceError) && IsPerProcessMonitoringAvailable)
        {
            _traceStatus = "Per-application TCP/UDP monitoring is active through Windows ETW.";
            return new NetworkMonitorStartResult(true, true, _traceStatus);
        }

        traceError ??= _traceStatus;
        _traceStatus = "Device-wide monitoring is active. Per-application traffic could not be enabled: " + traceError;
        return new NetworkMonitorStartResult(true, false, _traceStatus);
    }

    private void RunTraceSession(string sessionName, TaskCompletionSource<string?> started)
    {
        try
        {
            using var session = new TraceEventSession(sessionName);
            _traceSession = session;
            if (!IsMonitoring)
            {
                started.TrySetResult("Monitoring was stopped before the ETW session became ready.");
                session.Stop();
                return;
            }

            // Enable the kernel network events first, then register all event handlers
            // before consuming the source. NetworkTCPIP carries per-operation byte counts
            // and the owning PID for TCP/UDP IPv4 and IPv6 events.
            session.EnableKernelProvider(KernelTraceEventParser.Keywords.NetworkTCPIP | KernelTraceEventParser.Keywords.Process);
            var kernel = session.Source.Kernel;
            kernel.TcpIpSend += data => AddProcessTraffic(data.ProcessID, data.size, sent: true);
            kernel.TcpIpRecv += data => AddProcessTraffic(data.ProcessID, data.size, sent: false);
            kernel.TcpIpSendIPV6 += data => AddProcessTraffic(data.ProcessID, data.size, sent: true);
            kernel.TcpIpRecvIPV6 += data => AddProcessTraffic(data.ProcessID, data.size, sent: false);
            kernel.UdpIpSend += data => AddProcessTraffic(data.ProcessID, data.size, sent: true);
            kernel.UdpIpRecv += data => AddProcessTraffic(data.ProcessID, data.size, sent: false);
            kernel.UdpIpSendIPV6 += data => AddProcessTraffic(data.ProcessID, data.size, sent: true);
            kernel.UdpIpRecvIPV6 += data => AddProcessTraffic(data.ProcessID, data.size, sent: false);

            Volatile.Write(ref _perProcessAvailable, 1);
            _traceStatus = "Per-application TCP/UDP monitoring is active through Windows ETW.";
            started.TrySetResult(null);
            session.Source.Process();
        }
        catch (Exception ex)
        {
            var errorMessage = ex switch
            {
                UnauthorizedAccessException => $"UnauthorizedAccessException: {ex.Message}",
                System.ComponentModel.Win32Exception native when native.NativeErrorCode == 5 => $"ERROR_ACCESS_DENIED (5): {native.Message}",
                _ => $"{ex.GetType().Name}: {ex.Message}"
            };
            started.TrySetResult(errorMessage);
            if (Volatile.Read(ref _perProcessAvailable) == 1)
            {
                Volatile.Write(ref _perProcessAvailable, 0);
                _traceStatus = "Per-application capture stopped: " + errorMessage;
            }
        }
        finally
        {
            _traceSession = null;
            if (IsMonitoring && IsPerProcessMonitoringAvailable)
            {
                Volatile.Write(ref _perProcessAvailable, 0);
                _traceStatus = "Per-application capture ended. Device-wide monitoring can continue.";
            }
        }
    }

    private void AddProcessTraffic(int processId, int byteCount, bool sent)
    {
        if (processId <= 0 || byteCount <= 0) return;
        _processCounters.GetOrAdd(processId, _ => new ProcessCounters()).Add(byteCount, sent);
    }

    public async Task<NetworkUsageSnapshot> GetSnapshotAsync(CancellationToken cancellationToken = default)
    {
        var monitoring = IsMonitoring;

        // Sample adapter counters before process discovery. WMI/signature inspection can be
        // slower on some PCs; it must not delay the device-wide throughput sampling interval.
        var now = Stopwatch.GetTimestamp();
        var currentAdapters = ReadAdapterTotals();
        double elapsedAdapter;
        long receivedDelta = 0;
        long sentDelta = 0;
        bool hasAdapterRateSample;
        lock (_sampleGate)
        {
            elapsedAdapter = _lastAdapterSampleTimestamp == 0
                ? 0
                : Math.Max(0, (now - _lastAdapterSampleTimestamp) / (double)Stopwatch.Frequency);
            // If the Network page was hidden for a while, discard the long interval and
            // establish a new baseline. Otherwise its return value would be an average of
            // the time spent away from the page rather than a live rate.
            hasAdapterRateSample = _lastAdapterTotals is not null
                && currentAdapters.ActiveAdapterCount > 0
                && elapsedAdapter is > 0 and <= 8;
            if (hasAdapterRateSample)
            {
                receivedDelta = PositiveDelta(currentAdapters.Received, _lastAdapterTotals!.Received);
                sentDelta = PositiveDelta(currentAdapters.Sent, _lastAdapterTotals!.Sent);
            }
            elapsedAdapter = Math.Max(0.001, elapsedAdapter);
            _lastAdapterTotals = currentAdapters;
            _lastAdapterSampleTimestamp = now;
        }

        // Windows connection tables are queried continuously so open applications are visible
        // as soon as they connect. ETW is started automatically by NetworkViewModel and supplies
        // per-process transfer-byte deltas; an open but idle connection correctly shows 0 B/s.
        var connectionKinds = ReadActiveNetworkProcessIds();
        var observedPids = (monitoring ? _processCounters.Keys : Enumerable.Empty<int>())
            .Concat(connectionKinds.Keys)
            .Where(id => id > 4)
            .Distinct()
            .ToArray();
        IReadOnlyList<ProcessInfo> processes = observedPids.Length > 0
            ? await _processService.GetNetworkProcessCandidatesAsync(observedPids, cancellationToken)
            : Array.Empty<ProcessInfo>();
        var currentByPid = processes
            .Where(p => p.Classification is ProcessClassification.ThirdParty or ProcessClassification.Unknown)
            .GroupBy(p => p.ProcessId)
            .ToDictionary(g => g.Key, g => g.First());

        var processRows = new List<NetworkProcessUsage>();
        var appDeltas = new List<NetworkAppDelta>();
        double elapsedProcess;
        bool processSampleFresh;
        lock (_sampleGate)
        {
            var elapsedProcessRaw = _lastProcessSampleTimestamp == 0
                ? 0
                : Math.Max(0, (now - _lastProcessSampleTimestamp) / (double)Stopwatch.Frequency);
            processSampleFresh = elapsedProcessRaw is > 0 and <= 8;
            elapsedProcess = Math.Max(0.001, elapsedProcessRaw);
            _lastProcessSampleTimestamp = now;

            foreach (var process in currentByPid.Values)
            {
                var pid = process.ProcessId;
                var key = GetAppKey(process);
                var hasCounters = _processCounters.TryGetValue(pid, out var counter);
                var traffic = hasCounters ? counter!.Read() : (Received: 0L, Sent: 0L);
                long downloadDelta = 0;
                long uploadDelta = 0;
                var hasStoredProcessSample = _previousProcessSamples.TryGetValue(pid, out var previousProcessSample);
                var hasPreviousProcessSample = processSampleFresh
                    && hasStoredProcessSample
                    && previousProcessSample!.Key == key;

                if (monitoring && hasCounters)
                {
                    // Establish a fresh baseline the first time a PID is observed. This prevents
                    // traffic from a previous process that reused the PID being attributed to it.
                    if (!hasPreviousProcessSample)
                    {
                        _previousProcessSamples[pid] = new PreviousProcessSample(key, traffic.Received, traffic.Sent);
                    }
                    else
                    {
                        downloadDelta = PositiveDelta(traffic.Received, previousProcessSample!.Received);
                        uploadDelta = PositiveDelta(traffic.Sent, previousProcessSample!.Sent);
                        _previousProcessSamples[pid] = new PreviousProcessSample(key, traffic.Received, traffic.Sent);
                    }
                }

                // Keep active-connection rows visible even if the current interval has no traffic.
                // The rates stay at zero; the UI does not claim that an idle TCP connection is
                // actively transferring data.
                processRows.Add(new NetworkProcessUsage
                {
                    Name = process.Name,
                    ProcessId = process.ProcessId,
                    ExecutablePath = process.ExecutablePath,
                    ApplicationIcon = process.ApplicationIcon ?? ProcessIconService.GetDefaultIcon(),
                    Classification = process.Classification,
                    ConnectionKind = connectionKinds.TryGetValue(pid, out var connectionKind)
                        ? connectionKind
                        : (hasCounters ? "Traffic observed" : "Observed connection"),
                    DownloadBytesPerSecond = downloadDelta / elapsedProcess,
                    UploadBytesPerSecond = uploadDelta / elapsedProcess,
                    SessionDownloadedBytes = traffic.Received,
                    SessionUploadedBytes = traffic.Sent,
                    IsMonitoring = monitoring,
                    IsPerAppCaptureAvailable = monitoring && IsPerProcessMonitoringAvailable,
                    HasPerAppTrafficSample = monitoring && IsPerProcessMonitoringAvailable && hasCounters && hasPreviousProcessSample
                });

                if (downloadDelta > 0 || uploadDelta > 0)
                    appDeltas.Add(new NetworkAppDelta(key, process.Name, process.ExecutablePath, downloadDelta, uploadDelta));
            }

            var activePids = currentByPid.Keys.ToHashSet();
            foreach (var stalePid in _previousProcessSamples.Keys.Where(pid => !activePids.Contains(pid)).ToArray())
                _previousProcessSamples.Remove(stalePid);
            foreach (var stalePid in _processCounters.Keys.Where(pid => !activePids.Contains(pid)).ToArray())
                _processCounters.TryRemove(stalePid, out _);
        }

        if (monitoring)
            _history.AddSample(receivedDelta, sentDelta, appDeltas);

        // Windows SRUM is the primary 30-day per-app history source. It already exists
        // independently of DarkClean, so old app usage can be shown without any manual recording.
        var windowsHistory = await _windowsSrum.GetLast30DaysAsync(_history.ResetAfterUtc, cancellationToken).ConfigureAwait(false);
        var localHistory = _history.GetLast30Days();
        var useWindowsHistory = windowsHistory.IsAvailable;
        var topApplications = useWindowsHistory
            ? windowsHistory.Apps
            : localHistory.Apps.Select(x => new NetworkAppHistoryUsage
            {
                Name = x.Name,
                ExecutablePath = x.ExecutablePath,
                ApplicationIcon = ProcessIconService.TryGetIcon(x.ExecutablePath) ?? ProcessIconService.GetDefaultIcon(),
                DownloadedBytes = x.BytesReceived,
                UploadedBytes = x.BytesSent
            }).ToArray();

        return new NetworkUsageSnapshot
        {
            DownloadBytesPerSecond = receivedDelta / elapsedAdapter,
            UploadBytesPerSecond = sentDelta / elapsedAdapter,
            HasAdapterRateSample = hasAdapterRateSample,
            ActiveAdapterCount = currentAdapters.ActiveAdapterCount,
            Last30DaysDownloadedBytes = useWindowsHistory ? windowsHistory.BytesReceived : localHistory.Received,
            Last30DaysUploadedBytes = useWindowsHistory ? windowsHistory.BytesSent : localHistory.Sent,
            FirstRecordedDate = useWindowsHistory ? windowsHistory.FirstDateUtc.ToLocalTime() : localHistory.FirstDate ?? DateTime.MinValue,
            LastRecordedDate = useWindowsHistory ? windowsHistory.LastDateUtc.ToLocalTime() : localHistory.LastDate ?? DateTime.MinValue,
            IsWindowsHistoryAvailable = useWindowsHistory,
            HistoryInterfaceName = useWindowsHistory ? windowsHistory.InterfaceName : string.Empty,
            UsageResetAtLocal = _history.ResetAfterUtc?.LocalDateTime,
            HistoryStatus = useWindowsHistory
                ? windowsHistory.Status
                : (localHistory.Apps.Count > 0 || localHistory.Received > 0 || localHistory.Sent > 0
                    ? windowsHistory.Status + " Showing DarkClean local session history as a fallback."
                    : windowsHistory.Status),
            ActiveProcesses = processRows.OrderByDescending(x => x.DownloadBytesPerSecond + x.UploadBytesPerSecond)
                .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToArray(),
            TopApplications = topApplications
        };
    }


    /// <summary>
    /// Resets DarkClean's displayed network usage baseline. Windows SRUM remains untouched;
    /// future reads are filtered to records newer than this timestamp.
    /// </summary>
    public DateTimeOffset ResetUsageHistory()
    {
        var resetAt = _history.Reset();
        lock (_sampleGate)
        {
            _processCounters.Clear();
            _previousProcessSamples.Clear();
            _lastAdapterTotals = ReadAdapterTotals();
            _lastAdapterSampleTimestamp = Stopwatch.GetTimestamp();
            _lastProcessSampleTimestamp = Stopwatch.GetTimestamp();
        }
        return resetAt;
    }

    public NetworkUsageSnapshot GetHistorySnapshot()
    {
        var monthly = _history.GetLast30Days();
        return new NetworkUsageSnapshot
        {
            Last30DaysDownloadedBytes = monthly.Received,
            Last30DaysUploadedBytes = monthly.Sent,
            FirstRecordedDate = monthly.FirstDate ?? DateTime.MinValue,
            LastRecordedDate = monthly.LastDate ?? DateTime.MinValue,
            HistoryStatus = "Windows SRUM history is loading during the first automatic network refresh.",
            UsageResetAtLocal = _history.ResetAfterUtc?.LocalDateTime,
            TopApplications = monthly.Apps.Select(x => new NetworkAppHistoryUsage
            {
                Name = x.Name,
                ExecutablePath = x.ExecutablePath,
                ApplicationIcon = ProcessIconService.TryGetIcon(x.ExecutablePath) ?? ProcessIconService.GetDefaultIcon(),
                DownloadedBytes = x.BytesReceived,
                UploadedBytes = x.BytesSent
            }).ToArray()
        };
    }

    public void StopMonitoring()
    {
        if (Interlocked.Exchange(ref _isMonitoring, 0) == 0) return;
        try { _traceSession?.Stop(); } catch { }
        _history.Save();
        Volatile.Write(ref _perProcessAvailable, 0);
        _traceStatus = "Monitoring stopped. Previously recorded usage remains available.";
    }

    private static string GetAppKey(ProcessInfo process)
    {
        if (!string.IsNullOrWhiteSpace(process.ExecutablePath))
        {
            try { return Path.GetFullPath(process.ExecutablePath).ToLowerInvariant(); }
            catch { }
        }
        return $"{process.Name.ToLowerInvariant()}#{process.ProcessId}";
    }

    private static long PositiveDelta(long current, long previous) => current >= previous ? current - previous : 0;

    private static Dictionary<int, string> ReadActiveNetworkProcessIds()
    {
        var kinds = new Dictionary<int, string>();

        // IP Helper owner-PID tables are native Windows connection tables. They work
        // without parsing localized netstat output and support both IPv4 and IPv6.
        ReadNativeTcpTable(kinds, ipv6: false);
        ReadNativeTcpTable(kinds, ipv6: true);
        ReadNativeUdpTable(kinds, ipv6: false);
        ReadNativeUdpTable(kinds, ipv6: true);

        // Retain the CIM/netstat fallback for unusual Windows builds where IP Helper
        // table access returns no data.
        if (kinds.Count == 0)
        {
            var tcpRead = ReadPidsFromCim(
                "SELECT OwningProcess FROM MSFT_NetTCPConnection WHERE State = 5",
                "Established TCP", kinds, out var tcpRows);
            var udpRead = ReadPidsFromCim(
                "SELECT OwningProcess FROM MSFT_NetUDPEndpoint",
                "UDP socket open", kinds, out var udpRows);
            if (!tcpRead || tcpRows == 0 || !udpRead || udpRows == 0)
                ReadNetstatEndpoints(kinds);
        }
        return kinds;
    }

    private const int AfInet = 2;
    private const int AfInet6 = 23;
    private const int TcpTableOwnerPidAll = 5;
    private const int UdpTableOwnerPid = 1;
    private const uint ErrorInsufficientBuffer = 122;

    private delegate uint IpHelperTableQuery(IntPtr table, ref int bufferSize, bool sort, int addressFamily, int tableClass, uint reserved);

    [DllImport("iphlpapi.dll", SetLastError = false)]
    private static extern uint GetExtendedTcpTable(IntPtr tcpTable, ref int outBufferLength, bool sort, int ipVersion, int tableClass, uint reserved);

    [DllImport("iphlpapi.dll", SetLastError = false)]
    private static extern uint GetExtendedUdpTable(IntPtr udpTable, ref int outBufferLength, bool sort, int ipVersion, int tableClass, uint reserved);

    [StructLayout(LayoutKind.Sequential)]
    private struct MibTcpRowOwnerPid
    {
        public uint State;
        public uint LocalAddress;
        public uint LocalPort;
        public uint RemoteAddress;
        public uint RemotePort;
        public uint OwningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MibTcp6RowOwnerPid
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)] public byte[] LocalAddress;
        public uint LocalScopeId;
        public uint LocalPort;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)] public byte[] RemoteAddress;
        public uint RemoteScopeId;
        public uint RemotePort;
        public uint State;
        public uint OwningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MibUdpRowOwnerPid
    {
        public uint LocalAddress;
        public uint LocalPort;
        public uint OwningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MibUdp6RowOwnerPid
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)] public byte[] LocalAddress;
        public uint LocalScopeId;
        public uint LocalPort;
        public uint OwningPid;
    }

    private static IntPtr ReadIpHelperTable(IpHelperTableQuery query, int family, int tableClass)
    {
        var size = 0;
        var status = query(IntPtr.Zero, ref size, true, family, tableClass, 0);
        if (status != ErrorInsufficientBuffer && status != 0) return IntPtr.Zero;
        if (size < sizeof(uint) || size > 64 * 1024 * 1024) return IntPtr.Zero;

        var buffer = Marshal.AllocHGlobal(size);
        status = query(buffer, ref size, true, family, tableClass, 0);
        if (status == 0) return buffer;
        Marshal.FreeHGlobal(buffer);
        return IntPtr.Zero;
    }

    private static void ReadNativeTcpTable(Dictionary<int, string> processKinds, bool ipv6)
    {
        IntPtr buffer = IntPtr.Zero;
        try
        {
            buffer = ReadIpHelperTable(GetExtendedTcpTable, ipv6 ? AfInet6 : AfInet, TcpTableOwnerPidAll);
            if (buffer == IntPtr.Zero) return;
            var count = unchecked((int)(uint)Marshal.ReadInt32(buffer));
            if (count < 0 || count > 1_000_000) return;
            var rowSize = ipv6 ? Marshal.SizeOf<MibTcp6RowOwnerPid>() : Marshal.SizeOf<MibTcpRowOwnerPid>();
            var rowPointer = IntPtr.Add(buffer, sizeof(uint));
            for (var i = 0; i < count; i++)
            {
                var pointer = IntPtr.Add(rowPointer, i * rowSize);
                uint pid;
                uint state;
                if (ipv6)
                {
                    var row = Marshal.PtrToStructure<MibTcp6RowOwnerPid>(pointer);
                    pid = row.OwningPid;
                    state = row.State;
                }
                else
                {
                    var row = Marshal.PtrToStructure<MibTcpRowOwnerPid>(pointer);
                    pid = row.OwningPid;
                    state = row.State;
                }
                // Include active TCP states (SYN, ESTABLISHED and closing states), not
                // only ESTABLISHED. LISTEN and TIME_WAIT are not counted as live app traffic.
                if (state is >= 3 and <= 10 && pid > 4 && pid <= int.MaxValue)
                    AddConnectionKind(processKinds, (int)pid, ipv6 ? "Active TCP/IPv6" : "Active TCP/IPv4");
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or ArgumentException or ExternalException or OverflowException)
        {
            // The CIM and netstat fallbacks below handle systems where IP Helper is unavailable.
        }
        finally { if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer); }
    }

    private static void ReadNativeUdpTable(Dictionary<int, string> processKinds, bool ipv6)
    {
        IntPtr buffer = IntPtr.Zero;
        try
        {
            buffer = ReadIpHelperTable(GetExtendedUdpTable, ipv6 ? AfInet6 : AfInet, UdpTableOwnerPid);
            if (buffer == IntPtr.Zero) return;
            var count = unchecked((int)(uint)Marshal.ReadInt32(buffer));
            if (count < 0 || count > 1_000_000) return;
            var rowSize = ipv6 ? Marshal.SizeOf<MibUdp6RowOwnerPid>() : Marshal.SizeOf<MibUdpRowOwnerPid>();
            var rowPointer = IntPtr.Add(buffer, sizeof(uint));
            for (var i = 0; i < count; i++)
            {
                var pointer = IntPtr.Add(rowPointer, i * rowSize);
                var pid = ipv6
                    ? Marshal.PtrToStructure<MibUdp6RowOwnerPid>(pointer).OwningPid
                    : Marshal.PtrToStructure<MibUdpRowOwnerPid>(pointer).OwningPid;
                if (pid > 4 && pid <= int.MaxValue)
                    AddConnectionKind(processKinds, (int)pid, ipv6 ? "UDP/IPv6 socket open" : "UDP/IPv4 socket open");
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or ArgumentException or ExternalException or OverflowException)
        {
            // The CIM and netstat fallbacks below handle systems where IP Helper is unavailable.
        }
        finally { if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer); }
    }

    private static void AddConnectionKind(Dictionary<int, string> processKinds, int processId, string kind)
    {
        if (processKinds.TryGetValue(processId, out var existing))
        {
            if (!existing.Contains(kind, StringComparison.OrdinalIgnoreCase))
                processKinds[processId] = existing + " + " + kind;
        }
        else processKinds[processId] = kind;
    }

    private static bool ReadPidsFromCim(string query, string kind, Dictionary<int, string> processKinds, out int rowsAdded)
    {
        rowsAdded = 0;
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\StandardCimv2", query);
            using var rows = searcher.Get();
            foreach (ManagementObject row in rows)
            {
                try
                {
                    if (uint.TryParse(Convert.ToString(row["OwningProcess"]), out var pid) && pid > 4 && pid <= int.MaxValue)
                    {
                        var id = (int)pid;
                        if (processKinds.TryGetValue(id, out var existing))
                        {
                            if (!existing.Contains(kind, StringComparison.OrdinalIgnoreCase))
                                processKinds[id] = existing + " + " + kind;
                        }
                        else processKinds[id] = kind;
                        rowsAdded++;
                    }
                }
                finally { row.Dispose(); }
            }
            return true;
        }
        catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or InvalidOperationException or System.Security.SecurityException)
        {
            return false;
        }
    }

    private static void ReadNetstatEndpoints(Dictionary<int, string> processKinds)
    {
        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "netstat.exe"),
                    Arguments = "-ano",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                }
            };
            if (!process.Start()) return;
            var outputTask = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(1800))
            {
                try { process.Kill(entireProcessTree: false); } catch { }
                return;
            }
            var output = outputTask.GetAwaiter().GetResult();
            foreach (var line in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 4 || !int.TryParse(parts[^1], out var pid) || pid <= 4) continue;

                string? kind = null;
                if (parts[0].Equals("TCP", StringComparison.OrdinalIgnoreCase)
                    && parts.Length >= 5
                    && parts[3].Equals("ESTABLISHED", StringComparison.OrdinalIgnoreCase))
                    kind = "Established TCP";
                else if (parts[0].Equals("UDP", StringComparison.OrdinalIgnoreCase))
                    kind = "UDP socket open";

                if (kind is null) continue;
                if (processKinds.TryGetValue(pid, out var existing))
                {
                    if (!existing.Contains(kind, StringComparison.OrdinalIgnoreCase))
                        processKinds[pid] = existing + " + " + kind;
                }
                else processKinds[pid] = kind;
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // Windows may restrict this fallback; ETW-observed processes can still appear while recording.
        }
    }

    private static AdapterTotals ReadAdapterTotals()
    {
        long received = 0;
        long sent = 0;
        var activeAdapters = 0;
        try
        {
            foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (adapter.OperationalStatus != OperationalStatus.Up || adapter.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                    continue;
                try
                {
                    // Read cumulative Windows IP interface byte counters for all active
                    // non-loopback interfaces, including VPN/virtual adapters when active.
                    var statistics = adapter.GetIPStatistics();
                    received = SafeAdd(received, statistics.BytesReceived);
                    sent = SafeAdd(sent, statistics.BytesSent);
                    activeAdapters++;
                }
                catch (Exception ex) when (ex is NetworkInformationException or InvalidOperationException or NotSupportedException) { }
            }
        }
        catch (Exception ex) when (ex is NetworkInformationException or InvalidOperationException) { }
        return new AdapterTotals(received, sent, activeAdapters);
    }

    private static long SafeAdd(long left, long right) => left > long.MaxValue - right ? long.MaxValue : left + right;

    public void Dispose()
    {
        StopMonitoring();
        try { _traceTask?.Wait(TimeSpan.FromSeconds(2)); } catch { }
    }
}

public sealed record NetworkMonitorStartResult(bool IsStarted, bool PerProcessAvailable, string Message);
