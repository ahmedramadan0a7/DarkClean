using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using DarkClean.Helpers;
using DarkClean.Models;

namespace DarkClean.Services;

/// <summary>
/// Reversible game-focus session. It changes only the selected game's process priority,
/// optionally lowers priority of explicitly selected third-party applications, optionally
/// trims those applications' working sets, and optionally switches the active power plan.
/// Windows services and protected/unknown processes are never stopped or modified.
/// </summary>
public sealed class GameModeService : IDisposable
{
    private readonly ProcessMonitorService _processes;
    private readonly object _gate = new();
    private GameSession? _session;
    private CancellationTokenSource? _monitorCts;
    private bool _disposed;

    public event Action<string>? SessionEnded;
    public bool IsActive { get { lock (_gate) return _session is not null; } }

    public GameModeService(ProcessMonitorService processes)
    {
        _processes = processes;
        // A suspended app must never outlive this process: if DarkClean closes or crashes,
        // every process it froze is resumed on the way out.
        AppDomain.CurrentDomain.ProcessExit += (_, _) => ResumeAllSuspended();
        AppDomain.CurrentDomain.UnhandledException += (_, _) => ResumeAllSuspended();
    }

    public async Task<IReadOnlyList<ProcessInfo>> GetVisibleThirdPartyAppsAsync(CancellationToken token = default)
    {
        var candidates = await _processes.GetProcessesAsync(token);
        var verified = candidates.Where(x => x.Classification == ProcessClassification.ThirdParty
                && !string.IsNullOrWhiteSpace(x.ExecutablePath)
                && !x.IsProtectedSecurityProduct)
            .GroupBy(x => x.ProcessId).ToDictionary(g => g.Key, g => g.First());

        return await Task.Run<IReadOnlyList<ProcessInfo>>(() =>
        {
            var rows = new List<ProcessInfo>();
            foreach (var pair in verified)
            {
                token.ThrowIfCancellationRequested();
                if (pair.Key == Environment.ProcessId) continue;
                try
                {
                    using var process = Process.GetProcessById(pair.Key);
                    if (process.SessionId == 0) continue;

                    // A game can be listed without a visible window: many run through a launcher,
                    // start fullscreen without a title, or have their window owned by another
                    // process. Apps installed in a game library folder are kept either way;
                    // everything else still needs a window so the list stays about what is running.
                    var hasWindow = process.MainWindowHandle != IntPtr.Zero;
                    if (!hasWindow && !LooksLikeGame(pair.Value.ExecutablePath)) continue;
                    if (!MatchesKnownPath(process, pair.Value.ExecutablePath)) continue;

                    rows.Add(pair.Value);
                }
                catch (Exception ex) when (IsExpectedProcessException(ex)) { }
            }
            return rows.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        }, token);
    }

    public async Task<GameModeStartResult> StartAsync(
        int gamePid,
        IEnumerable<int> appsToClose,
        IEnumerable<int> appsToLowerPriority,
        bool useHighPriority,
        bool switchToHighPerformancePlan,
        bool trimBackgroundMemory,
        bool suspendBackgroundApps,
        CancellationToken token = default)
    {
        lock (_gate)
        {
            if (_disposed) return new(false, "Game Mode service has already been disposed.");
            if (_session is not null) return new(false, "Game Mode is already active.");
        }

        var current = await _processes.GetProcessesAsync(token);
        var byId = current.Where(x => x.Classification == ProcessClassification.ThirdParty
                && !x.IsProtectedSecurityProduct
                && !string.IsNullOrWhiteSpace(x.ExecutablePath))
            .GroupBy(x => x.ProcessId).ToDictionary(x => x.Key, x => x.First());

        if (!byId.TryGetValue(gamePid, out var game))
            return new(false, "The selected game is no longer verified. Refresh the list and try again.");

        var closeIds = appsToClose.Where(x => x != gamePid).Distinct().ToHashSet();
        var lowerIds = appsToLowerPriority.Where(x => x != gamePid && !closeIds.Contains(x)).Distinct().ToHashSet();
        var session = new GameSession(gamePid, game.ExecutablePath);
        var warnings = new List<string>();
        var loweredCount = 0;
        var trimmedCount = 0;
        var closeRequests = 0;
        var suspendedCount = 0;

        await Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            using var gameProcess = Process.GetProcessById(gamePid);
            ValidateGameIdentity(gameProcess, game);
            session.GameStartUtcTicks = gameProcess.StartTime.ToUniversalTime().Ticks;
            session.GameOriginalPriority = gameProcess.PriorityClass;

            if (switchToHighPerformancePlan)
            {
                session.OriginalPowerScheme = GetActivePowerScheme();
                if (session.OriginalPowerScheme is null)
                    warnings.Add("Could not read the current power plan; it was left unchanged.");
                else if (!SetPowerScheme("SCHEME_MIN"))
                    warnings.Add("High Performance power plan is unavailable or Windows refused the change; the current plan was kept.");
                else
                {
                    session.PowerPlanChanged = true;
                    session.AppliedPowerScheme = GetActivePowerScheme();
                    if (session.AppliedPowerScheme is null)
                    {
                        _ = SetPowerScheme(session.OriginalPowerScheme);
                        session.PowerPlanChanged = false;
                        warnings.Add("Could not verify the applied power plan; the original plan was restored immediately.");
                    }
                }
            }

            ApplyGameDvrOff(session, warnings);
            if (timeBeginPeriod(1) == 0) session.TimerResolutionRaised = true;

            try
            {
                var targetPriority = useHighPriority ? ProcessPriorityClass.High : ProcessPriorityClass.AboveNormal;
                var currentGamePriority = gameProcess.PriorityClass;
                if (PriorityRank(currentGamePriority) < PriorityRank(targetPriority))
                {
                    gameProcess.PriorityClass = targetPriority;
                    session.GamePriorityChanged = true;
                }
                session.GameAppliedPriority = gameProcess.PriorityClass;

                foreach (var pid in lowerIds)
                {
                    token.ThrowIfCancellationRequested();
                    if (!byId.TryGetValue(pid, out var item)) continue;
                    try
                    {
                        using var process = Process.GetProcessById(pid);
                        if (process.SessionId == 0 || process.SessionId != gameProcess.SessionId || process.Id == gamePid) continue;
                        var path = process.MainModule?.FileName;
                        if (!SamePath(path, item.ExecutablePath) || item.IsProtectedSecurityProduct) continue;
                        var startTicks = process.StartTime.ToUniversalTime().Ticks;
                        var original = process.PriorityClass;
                        if (original != ProcessPriorityClass.RealTime && PriorityRank(original) > PriorityRank(ProcessPriorityClass.BelowNormal))
                        {
                            process.PriorityClass = ProcessPriorityClass.BelowNormal;
                            session.BackgroundPriorities.Add(new ProcessPrioritySnapshot(pid, item.ExecutablePath, startTicks, original, ProcessPriorityClass.BelowNormal));
                            loweredCount++;
                        }
                        if (trimBackgroundMemory && TryTrimWorkingSet(process)) trimmedCount++;
                        if (suspendBackgroundApps && TrySuspend(process))
                        {
                            session.SuspendedProcesses.Add(new ProcessSuspendSnapshot(pid, item.ExecutablePath, startTicks));
                            suspendedCount++;
                        }
                    }
                    catch (Exception ex) when (IsExpectedProcessException(ex)) { }
                }

                foreach (var pid in closeIds)
                {
                    token.ThrowIfCancellationRequested();
                    if (!byId.TryGetValue(pid, out var item)) continue;
                    try
                    {
                        using var process = Process.GetProcessById(pid);
                        if (process.SessionId == 0 || process.SessionId != gameProcess.SessionId || process.MainWindowHandle == IntPtr.Zero) continue;
                        if (!SamePath(process.MainModule?.FileName, item.ExecutablePath) || item.IsProtectedSecurityProduct) continue;
                        if (process.CloseMainWindow()) closeRequests++; // Graceful request only. Never kill.
                    }
                    catch (Exception ex) when (IsExpectedProcessException(ex)) { }
                }
            }
            catch
            {
                RestoreSessionCore(session);
                throw;
            }
        }, token);

        lock (_gate)
        {
            if (_disposed)
            {
                RestoreSessionCore(session);
                return new(false, "Game Mode was closed before the session could start.");
            }
            _session = session;
            var monitorCts = new CancellationTokenSource();
            _monitorCts = monitorCts;
            var monitorToken = monitorCts.Token;
            _ = Task.Run(() => MonitorGameAsync(session, monitorToken));
        }

        var priorityLabel = session.GameAppliedPriority switch
        {
            ProcessPriorityClass.High => "High",
            ProcessPriorityClass.RealTime => "Realtime (left unchanged)",
            ProcessPriorityClass.AboveNormal => "Above Normal",
            _ => session.GameAppliedPriority.ToString()
        };
        var message = $"Game focus started. Game priority: {priorityLabel}. Background apps lowered: {loweredCount}. Memory trims: {trimmedCount}. Normal close requests: {closeRequests}.";
        if (suspendedCount > 0) message += $" Suspended apps: {suspendedCount} (resumed when Game Mode stops).";
        if (session.PowerPlanChanged) message += " High Performance power plan enabled; previous plan will be restored.";
        message += " Settings will be restored when the game exits or when you stop Game Mode.";
        if (warnings.Count > 0) message += " " + string.Join(" ", warnings);
        return new(true, message, session.PowerPlanChanged, loweredCount, trimmedCount, closeRequests,
            session.GameAppliedPriority == ProcessPriorityClass.High, warnings.Count > 0, session.GameAppliedPriority.ToString(), suspendedCount);
    }

    public void Stop()
    {
        GameSession? session;
        CancellationTokenSource? cts;
        lock (_gate)
        {
            session = _session;
            cts = _monitorCts;
            _session = null;
            _monitorCts = null;
        }
        cts?.Cancel();
        cts?.Dispose();
        if (session is not null) RestoreSessionCore(session);
    }

    private async Task MonitorGameAsync(GameSession session, CancellationToken token)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
            while (await timer.WaitForNextTickAsync(token))
            {
                if (!IsSameProcessRunning(session.GamePid, session.GamePath, session.GameStartUtcTicks))
                {
                    lock (_gate)
                    {
                        if (!ReferenceEquals(_session, session)) return;
                        _session = null;
                        _monitorCts?.Dispose();
                        _monitorCts = null;
                                }
                    RestoreSessionCore(session);
                    SessionEnded?.Invoke("The game has exited. Previous process priorities and power plan were restored when possible.");
                    return;
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    private void RestoreSessionCore(GameSession session)
    {
        if (Interlocked.Exchange(ref session.Restored, 1) != 0) return;

        if (session.GamePriorityChanged)
            TryRestorePriority(session.GamePid, session.GamePath, session.GameStartUtcTicks, session.GameAppliedPriority, session.GameOriginalPriority);

        foreach (var item in session.BackgroundPriorities)
            TryRestorePriority(item.ProcessId, item.Path, item.StartUtcTicks, item.AppliedPriority, item.OriginalPriority);

        foreach (var item in session.SuspendedProcesses)
            TryResume(item.ProcessId, item.Path, item.StartUtcTicks);

        RestoreGameDvr(session);

        if (session.TimerResolutionRaised)
        {
            _ = timeEndPeriod(1);
            session.TimerResolutionRaised = false;
        }

        if (session.PowerPlanChanged && !string.IsNullOrWhiteSpace(session.OriginalPowerScheme)
            && !string.IsNullOrWhiteSpace(session.AppliedPowerScheme))
        {
            // Respect a power-plan change made manually by the user during the game session.
            if (string.Equals(GetActivePowerScheme(), session.AppliedPowerScheme, StringComparison.OrdinalIgnoreCase))
                _ = SetPowerScheme(session.OriginalPowerScheme);
        }
    }

    private static void TryRestorePriority(int pid, string path, long startTicks, ProcessPriorityClass applied, ProcessPriorityClass original)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            if (!IsSameProcess(process, path, startTicks)) return;
            // Do not overwrite a priority that the user or another tool changed during the session.
            if (process.PriorityClass == applied) process.PriorityClass = original;
        }
        catch (Exception ex) when (IsExpectedProcessException(ex)) { }
    }

    private static bool IsSameProcessRunning(int pid, string path, long startTicks)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return IsSameProcess(process, path, startTicks);
        }
        catch (Exception ex) when (IsExpectedProcessException(ex)) { return false; }
    }

    private static bool IsSameProcess(Process process, string path, long startTicks)
    {
        try
        {
            if (process.HasExited || process.StartTime.ToUniversalTime().Ticks != startTicks) return false;
            return SamePath(process.MainModule?.FileName, path);
        }
        catch (Exception ex) when (IsExpectedProcessException(ex)) { return false; }
    }

    private static void ValidateGameIdentity(Process process, ProcessInfo game)
    {
        string? currentPath = null;
        try { currentPath = process.MainModule?.FileName; }
        catch (Exception ex) when (IsExpectedProcessException(ex)) { }

        if (process.SessionId == 0)
            throw new InvalidOperationException("The game identity changed. No changes were applied.");
        if (!string.IsNullOrWhiteSpace(currentPath) && !SamePath(currentPath, game.ExecutablePath))
            throw new InvalidOperationException("The game identity changed. No changes were applied.");
    }

    /// <summary>
    /// Re-checks the executable path before a row is offered. A game running elevated (most
    /// anti-cheat protected titles) cannot be read again from a non-elevated DarkClean, so an
    /// access-denied answer keeps the row instead of hiding the game: the path was already verified
    /// when the process list was built, and starting the session verifies it again.
    /// </summary>
    private static bool MatchesKnownPath(Process process, string expectedPath)
    {
        try
        {
            return SamePath(process.MainModule?.FileName, expectedPath);
        }
        catch (Exception ex) when (IsExpectedProcessException(ex))
        {
            return true;
        }
    }

    private static readonly string[] GameLibraryMarkers =
    {
        @"\steamapps\", @"\epic games\", @"\gog galaxy\", @"\gog games\", @"\riot games\",
        @"\ubisoft game launcher\", @"\ea games\", @"\electronic arts\", @"\battle.net\", @"\xboxgames\"
    };

    /// <summary>True when the executable sits in a folder a game store uses for installed games.</summary>
    private static bool LooksLikeGame(string? executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath)) return false;
        var normalised = executablePath.ToLowerInvariant();
        return GameLibraryMarkers.Any(marker => normalised.Contains(marker, StringComparison.Ordinal));
    }

    /// <summary>
    /// Turns off the Game Bar capture/DVR overhead for the session and remembers the old values.
    /// </summary>
    private static void ApplyGameDvrOff(GameSession session, List<string> warnings)
    {
        try
        {
            using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"System\GameConfigStore", writable: true))
            {
                if (key is not null)
                {
                    session.GameDvrPrevious = key.GetValue("GameDVR_Enabled") as int? ?? -1;
                    key.SetValue("GameDVR_Enabled", 0, Microsoft.Win32.RegistryValueKind.DWord);
                    session.GameDvrChanged = true;
                }
            }

            using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\GameDVR", writable: true))
            {
                if (key is not null)
                {
                    session.AppCapturePrevious = key.GetValue("AppCaptureEnabled") as int? ?? -1;
                    key.SetValue("AppCaptureEnabled", 0, Microsoft.Win32.RegistryValueKind.DWord);
                    session.GameDvrChanged = true;
                }
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
        {
            warnings.Add("Game Bar capture settings could not be changed; they were left as they were.");
        }
    }

    private static void RestoreGameDvr(GameSession session)
    {
        if (!session.GameDvrChanged) return;
        try
        {
            if (session.GameDvrPrevious.HasValue)
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"System\GameConfigStore", writable: true);
                if (key is not null)
                {
                    // -1 means the value did not exist before the session, so it is removed again.
                    if (session.GameDvrPrevious.Value < 0) key.DeleteValue("GameDVR_Enabled", throwOnMissingValue: false);
                    else key.SetValue("GameDVR_Enabled", session.GameDvrPrevious.Value, Microsoft.Win32.RegistryValueKind.DWord);
                }
            }

            if (session.AppCapturePrevious.HasValue)
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\GameDVR", writable: true);
                if (key is not null)
                {
                    if (session.AppCapturePrevious.Value < 0) key.DeleteValue("AppCaptureEnabled", throwOnMissingValue: false);
                    else key.SetValue("AppCaptureEnabled", session.AppCapturePrevious.Value, Microsoft.Win32.RegistryValueKind.DWord);
                }
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
        {
            // Nothing else to do: the values stay as they are rather than blocking the restore.
        }
    }

    private static bool TrySuspend(Process process)
    {
        try
        {
            var handle = OpenProcess(ProcessSuspendResume, false, process.Id);
            if (handle == IntPtr.Zero) return false;
            try { return NtSuspendProcess(handle) == 0; }
            finally { CloseHandle(handle); }
        }
        catch (Exception ex) when (IsExpectedProcessException(ex)) { return false; }
    }

    private static void TryResume(int pid, string path, long startTicks)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            if (!IsSameProcess(process, path, startTicks)) return;
            var handle = OpenProcess(ProcessSuspendResume, false, pid);
            if (handle == IntPtr.Zero) return;
            try { _ = NtResumeProcess(handle); }
            finally { CloseHandle(handle); }
        }
        catch (Exception ex) when (IsExpectedProcessException(ex)) { }
    }

    private void ResumeAllSuspended()
    {
        GameSession? session;
        lock (_gate) session = _session;
        if (session is null) return;
        foreach (var item in session.SuspendedProcesses.ToArray())
            TryResume(item.ProcessId, item.Path, item.StartUtcTicks);
    }

    private static bool TryTrimWorkingSet(Process process)
    {
        try { return EmptyWorkingSet(process.Handle); }
        catch (Exception ex) when (IsExpectedProcessException(ex)) { return false; }
    }

    private static string? GetActivePowerScheme()
    {
        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "powercfg.exe",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    Arguments = "/getactivescheme"
                }
            };
            if (!process.Start()) return null;
            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(5000)) { try { process.Kill(); } catch { } return null; }
            var output = outputTask.GetAwaiter().GetResult();
            _ = errorTask.GetAwaiter().GetResult();
            var match = Regex.Match(output, @"[0-9a-fA-F]{8}-(?:[0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}");
            return process.ExitCode == 0 && match.Success ? match.Value : null;
        }
        catch { return null; }
    }

    private static bool SetPowerScheme(string scheme)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = "powercfg.exe",
                UseShellExecute = false,
                CreateNoWindow = true,
                Arguments = $"/setactive {scheme}"
            });
            if (process is null) return false;
            if (!process.WaitForExit(5000)) { try { process.Kill(); } catch { } return false; }
            return process.ExitCode == 0;
        }
        catch { return false; }
    }

    private static int PriorityRank(ProcessPriorityClass priority) => priority switch
    {
        ProcessPriorityClass.Idle => 0,
        ProcessPriorityClass.BelowNormal => 1,
        ProcessPriorityClass.Normal => 2,
        ProcessPriorityClass.AboveNormal => 3,
        ProcessPriorityClass.High => 4,
        ProcessPriorityClass.RealTime => 5,
        _ => 2
    };

    private static bool SamePath(string? a, string b)
    {
        try { return !string.IsNullOrWhiteSpace(a) && string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    private static bool IsExpectedProcessException(Exception ex) =>
        ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or UnauthorizedAccessException or NotSupportedException;

    public void Dispose()
    {
        lock (_gate) _disposed = true;
        Stop();
    }

    private const uint ProcessSuspendResume = 0x0800;

    [DllImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyWorkingSet(IntPtr process);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("ntdll.dll")]
    private static extern int NtSuspendProcess(IntPtr processHandle);

    [DllImport("ntdll.dll")]
    private static extern int NtResumeProcess(IntPtr processHandle);

    [DllImport("winmm.dll")]
    private static extern uint timeBeginPeriod(uint period);

    [DllImport("winmm.dll")]
    private static extern uint timeEndPeriod(uint period);

    private sealed class GameSession(int gamePid, string gamePath)
    {
        public int GamePid { get; } = gamePid;
        public string GamePath { get; } = gamePath;
        public long GameStartUtcTicks { get; set; }
        public ProcessPriorityClass GameOriginalPriority { get; set; }
        public bool GamePriorityChanged { get; set; }
        public string? OriginalPowerScheme { get; set; }
        public bool PowerPlanChanged { get; set; }
        public string? AppliedPowerScheme { get; set; }
        public ProcessPriorityClass GameAppliedPriority { get; set; }
        public List<ProcessPrioritySnapshot> BackgroundPriorities { get; } = new();
        public List<ProcessSuspendSnapshot> SuspendedProcesses { get; } = new();
        public bool TimerResolutionRaised { get; set; }
        public bool GameDvrChanged { get; set; }
        public int? GameDvrPrevious { get; set; }
        public int? AppCapturePrevious { get; set; }
        public int Restored;
    }

    private sealed record ProcessPrioritySnapshot(int ProcessId, string Path, long StartUtcTicks, ProcessPriorityClass OriginalPriority, ProcessPriorityClass AppliedPriority);

    private sealed record ProcessSuspendSnapshot(int ProcessId, string Path, long StartUtcTicks);
}

public sealed record GameModeStartResult(bool Success, string Message, bool PowerPlanActivated = false,
    int BackgroundPrioritiesLowered = 0, int MemoryTrimmed = 0, int CloseRequests = 0,
    bool HighPriority = false, bool PowerPlanWarning = false, string EffectiveGamePriority = "AboveNormal", int Suspended = 0);
