using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;

namespace DarkClean.Services;

/// <summary>
/// Owns the global RAM shortcut for the whole life of the application.
/// The registration lives on a message-only window of its own instead of the main window, so the
/// shortcut does not depend on that window being created, visible or on screen. A registration that
/// fails because another program already owns the combination (ERROR_HOTKEY_ALREADY_REGISTERED,
/// 1409) is retried for a minute instead of staying dead until the settings are saved again.
/// </summary>
public sealed class GlobalHotkeyService : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const int HotkeyId = 0xDCA1;
    private const uint ModNoRepeat = 0x4000;
    private const int ErrorHotkeyAlreadyRegistered = 1409;
    private static readonly IntPtr MessageOnlyParent = new(-3);
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(5);
    private const int MaxRetryAttempts = 12;

    private readonly Action _onPressed;
    private readonly DispatcherTimer _retryTimer;
    private HwndSource? _source;
    private bool _enabled;
    private bool _suspended;
    private bool _registered;
    private bool _hasReported;
    private bool _lastReportedRegistered;
    private int _lastReportedError;
    private int _attempts;
    private uint _modifiers;
    private uint _key;
    private bool _disposed;

    public GlobalHotkeyService(Action onPressed, Dispatcher dispatcher)
    {
        _onPressed = onPressed;
        _retryTimer = new DispatcherTimer(DispatcherPriority.Normal, dispatcher) { Interval = RetryInterval };
        _retryTimer.Tick += (_, _) => TryRegister();
    }

    /// <summary>Raised when the registration state changes, with the Win32 error when it failed.</summary>
    public event Action<bool, int>? RegistrationChanged;

    /// <summary>Registers the shortcut, or releases it when it is turned off.</summary>
    public void Apply(bool enabled, uint modifiers, uint key)
    {
        _enabled = enabled;
        _modifiers = modifiers;
        _key = key;
        _attempts = 0;
        TryRegister();
    }

    /// <summary>Releases the combination while the user is recording a new one.</summary>
    public void Suspend()
    {
        _suspended = true;
        _retryTimer.Stop();
        Unregister();
    }

    /// <summary>Takes the shortcut back once the user finished recording one.</summary>
    public void Resume()
    {
        _suspended = false;
        _attempts = 0;
        TryRegister();
    }

    private void TryRegister()
    {
        if (_disposed || _suspended) return;

        Unregister();
        if (!_enabled)
        {
            _retryTimer.Stop();
            Report(false, 0);
            return;
        }

        var source = EnsureSource();
        if (source is null) return;

        var registered = RegisterHotKey(source.Handle, HotkeyId, _modifiers | ModNoRepeat, _key);
        var error = registered ? 0 : Marshal.GetLastWin32Error();
        _registered = registered;
        Report(registered, error);

        if (registered)
        {
            _attempts = 0;
            _retryTimer.Stop();
            return;
        }

        // Another program can release the combination at any time, so keep trying for a while.
        if (error == ErrorHotkeyAlreadyRegistered && _attempts++ < MaxRetryAttempts) _retryTimer.Start();
        else _retryTimer.Stop();
    }

    private HwndSource? EnsureSource()
    {
        if (_source is not null) return _source;

        try
        {
            _source = new HwndSource(new HwndSourceParameters("DarkCleanHotkeyWindow")
            {
                ParentWindow = MessageOnlyParent,
                WindowStyle = 0,
                ExtendedWindowStyle = 0,
                Width = 0,
                Height = 0
            });
        }
        catch (Exception)
        {
            // Some systems refuse a message-only window; an ordinary hidden one works the same
            // way for RegisterHotKey, so the shortcut still gets a home.
            try { _source = new HwndSource(new HwndSourceParameters("DarkCleanHotkeyWindow") { Width = 0, Height = 0 }); }
            catch (Exception) { return null; }
        }

        _source.AddHook(WindowProc);
        return _source;
    }

    private IntPtr WindowProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == WmHotkey && wParam.ToInt32() == HotkeyId)
        {
            handled = true;
            try { _onPressed(); }
            catch (Exception)
            {
                // A failed pass must never take the message loop down with it.
            }
        }
        return IntPtr.Zero;
    }

    private void Report(bool registered, int error)
    {
        if (_hasReported && _lastReportedRegistered == registered && _lastReportedError == error) return;
        _hasReported = true;
        _lastReportedRegistered = registered;
        _lastReportedError = error;
        RegistrationChanged?.Invoke(registered, error);
    }

    private void Unregister()
    {
        if (_source is null || !_registered) return;
        _ = UnregisterHotKey(_source.Handle, HotkeyId);
        _registered = false;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _retryTimer.Stop();
        Unregister();
        if (_source is null) return;
        _source.RemoveHook(WindowProc);
        _source.Dispose();
        _source = null;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
