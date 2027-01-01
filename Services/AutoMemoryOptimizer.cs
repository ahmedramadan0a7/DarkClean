using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using DarkClean.Helpers;
using DarkClean.Models;

namespace DarkClean.Services;

public sealed record AutoMemoryPassResult(bool Ran, bool NeedsAdministrator, long FreedBytes, string Summary);

/// <summary>
/// Runs the one-click memory pass by itself when Windows reports high RAM usage.
/// The watchdog never fights the user: it waits until usage has stayed at or above the chosen
/// threshold, keeps a ten minute cooldown between runs, only re-arms after usage drops below the
/// threshold by a margin, and never starts while a full-screen game or video owns the screen.
/// Without administrator rights it still runs the parts that work and says once that the full
/// pass needs elevation, instead of failing silently or asking every time.
/// </summary>
public sealed class AutoMemoryOptimizer : IDisposable
{
    private const int HysteresisPoints = 5;
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan AdminNoticeInterval = TimeSpan.FromHours(6);

    private readonly MemoryStatusService _memory;
    private readonly AppSettingsService _settings;
    private readonly Func<Task<AutoMemoryPassResult>> _runPass;
    private readonly Func<bool> _isGameModeActive;
    private readonly DispatcherTimer _timer;
    private readonly string _logPath;
    private bool _armed = true;
    private bool _running;
    private bool _disposed;
    private DateTime _lastRunUtc = DateTime.MinValue;
    private DateTime _lastAdminNoticeUtc = DateTime.MinValue;

    public AutoMemoryOptimizer(MemoryStatusService memory, AppSettingsService settings,
        Func<Task<AutoMemoryPassResult>> runPass, Func<bool> isGameModeActive, Dispatcher dispatcher)
    {
        _memory = memory;
        _settings = settings;
        _runPass = runPass;
        _isGameModeActive = isGameModeActive;
        _logPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DarkClean", "logs", "auto-optimize.log");
        _timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = CheckInterval };
        _timer.Tick += OnTick;
    }

    /// <summary>Raised after an automatic pass so the interface can show what happened.</summary>
    public event Action<string>? PassCompleted;

    public void Start()
    {
        if (_disposed) return;
        if (!_timer.IsEnabled) _timer.Start();
    }

    private async void OnTick(object? sender, EventArgs e)
    {
        if (_disposed || _running) return;

        var preferences = _settings.Current;
        if (!preferences.AutoOptimizeEnabled)
        {
            _armed = true;
            return;
        }

        var threshold = Math.Clamp(preferences.AutoOptimizeThresholdPercent, 50, 95);
        int usage;
        try { usage = _memory.GetSnapshot().UsagePercent; }
        catch (Exception) { return; }

        // Hysteresis: after a pass, do not re-arm until usage actually fell by a margin.
        if (!_armed)
        {
            if (usage < threshold - HysteresisPoints) _armed = true;
            return;
        }

        if (usage < threshold) return;
        if (DateTime.UtcNow - _lastRunUtc < Cooldown) return;
        if (_isGameModeActive() || IsForegroundFullScreen()) return;

        _running = true;
        try
        {
            var result = await _runPass();
            if (!result.Ran) return;

            _lastRunUtc = DateTime.UtcNow;
            _armed = false;
            _settings.RecordAutoOptimizeRun();
            AppendLog(usage, result);

            var isArabic = LocalizationManager.Instance.IsArabic;
            var message = isArabic
                ? $"تحسين تلقائي: الاستخدام كان {usage}% وتم تحرير {HistoryEntry.FormatBytes(Math.Max(0, result.FreedBytes))}."
                : $"Automatic pass: usage was {usage}% and {HistoryEntry.FormatBytes(Math.Max(0, result.FreedBytes))} was released.";

            if (result.NeedsAdministrator && DateTime.UtcNow - _lastAdminNoticeUtc > AdminNoticeInterval)
            {
                _lastAdminNoticeUtc = DateTime.UtcNow;
                message += isArabic
                    ? " التحسين الكامل (قائمة Standby وكاش ملفات النظام) محتاج صلاحية مسؤول."
                    : " The full pass (standby list and system file cache) needs administrator rights.";
            }

            PassCompleted?.Invoke(message);
        }
        catch (Exception)
        {
            // A failed automatic pass must never break the timer.
        }
        finally { _running = false; }
    }

    private void AppendLog(int usagePercent, AutoMemoryPassResult result)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_logPath)!);
            var line = new StringBuilder()
                .Append('[').Append(DateTimeOffset.Now.ToString("O")).Append("] ")
                .Append("usage ").Append(usagePercent).Append("%, released ")
                .Append(HistoryEntry.FormatBytes(Math.Max(0, result.FreedBytes)))
                .Append(result.NeedsAdministrator ? ", partial (no administrator rights)" : ", full pass")
                .AppendLine()
                .ToString();
            File.AppendAllText(_logPath, line, Encoding.UTF8);
        }
        catch
        {
            // Logging is a courtesy; a read-only profile must not stop the pass.
        }
    }

    /// <summary>True when the foreground window covers the whole desktop, which means a game or a full-screen video.</summary>
    private static bool IsForegroundFullScreen()
    {
        try
        {
            var foreground = GetForegroundWindow();
            var desktop = GetDesktopWindow();
            if (foreground == IntPtr.Zero || desktop == IntPtr.Zero) return false;
            if (!GetClientRect(desktop, out var screen)) return false;
            if (!GetWindowRect(foreground, out var window)) return false;
            return window.Left <= screen.Left && window.Top <= screen.Top
                && window.Right >= screen.Right && window.Bottom >= screen.Bottom;
        }
        catch { return false; }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
        _timer.Tick -= OnTick;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetDesktopWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr window, out WindowRect rect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetClientRect(IntPtr window, out WindowRect rect);
}
