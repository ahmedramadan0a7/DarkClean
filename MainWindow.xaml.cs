using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using DarkClean.Services;
using DarkClean.ViewModels;

namespace DarkClean;

public partial class MainWindow : Window
{
    private const int WmSettingChange = 0x001A;
    private const int SwShow = 5;
    private const int SwRestore = 9;
    private HwndSource? _windowSource;
    private readonly MainViewModel _viewModel;
    private readonly TrayMonitorService _trayMonitor;
    private readonly GlobalHotkeyService _hotkey;
    private bool _allowExit;

    public MainWindow()
    {
        InitializeComponent();
        _viewModel = new MainViewModel();
        DataContext = _viewModel;

        _trayMonitor = new TrayMonitorService(
            () => _viewModel.Preferences,
            RestoreFromTray,
            ExitFromTray,
            Dispatcher);

        // The RAM shortcut belongs to the application, not to this window, so it keeps working
        // while DarkClean sits in the notification area with no window on screen.
        _hotkey = new GlobalHotkeyService(() => _ = RunHotkeyFreeUpRamAsync(), Dispatcher);
        _hotkey.RegistrationChanged += OnHotkeyRegistrationChanged;

        SourceInitialized += OnSourceInitialized;
        Loaded += (_, _) => ThemeService.ApplyWindowChrome(this);
        ThemeService.ThemeChanged += OnThemeChanged;
        _viewModel.Settings.HotkeySettingsSaved += OnHotkeySettingsSaved;
        _viewModel.Settings.HotkeyCaptureStarted += OnHotkeyCaptureStarted;
        _viewModel.Settings.HotkeyCaptureEnded += OnHotkeyCaptureEnded;
        Closing += OnClosing;
        StateChanged += OnStateChanged;
        Closed += OnClosed;
        Application.Current.SessionEnding += OnSessionEnding;
    }

    private void OnThemeChanged(string theme)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => ThemeService.ApplyWindowChrome(this)));
            return;
        }
        ThemeService.ApplyWindowChrome(this);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var handle = new WindowInteropHelper(this).Handle;
        _windowSource = HwndSource.FromHwnd(handle);
        _windowSource?.AddHook(WindowProc);
        ThemeService.ApplyWindowChrome(this);
        ApplyRamHotkey();
    }

    private void OnHotkeySettingsSaved(object? sender, EventArgs e)
    {
        ApplyRamHotkey();
        _trayMonitor.RefreshIcons();
    }

    private void OnHotkeyCaptureStarted(object? sender, EventArgs e) => _hotkey.Suspend();
    private void OnHotkeyCaptureEnded(object? sender, EventArgs e) => _hotkey.Resume();

    private void ApplyRamHotkey()
    {
        var preferences = _viewModel.Preferences;
        _hotkey.Apply(preferences.RamHotkeyEnabled, preferences.RamHotkeyModifiers, preferences.RamHotkeyKey);
    }

    private void OnHotkeyRegistrationChanged(bool registered, int errorCode) =>
        _viewModel.Settings.SetHotkeyRegistrationStatus(_viewModel.Preferences.RamHotkeyEnabled, registered, errorCode);

    private IntPtr WindowProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == WmSettingChange)
        {
            // Windows broadcasts this when the user flips between light and dark mode.
            if (IsImmersiveColorSet(lParam))
            {
                handled = true;
                Dispatcher.BeginInvoke(new Action(ThemeService.Refresh));
            }
        }
        return IntPtr.Zero;
    }

    private static bool IsImmersiveColorSet(IntPtr lParam)
    {
        if (lParam == IntPtr.Zero) return false;
        try
        {
            var name = Marshal.PtrToStringUni(lParam);
            // An empty name means "everything changed", which includes the theme.
            return string.IsNullOrEmpty(name) || name.Contains("ImmersiveColorSet", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private async Task RunHotkeyFreeUpRamAsync()
    {
        var summary = await _viewModel.MemoryOptimizer.ExecuteFreeUpRamFromHotkeyAsync();
        if (_viewModel.Preferences.ShowHotkeyNotification && !string.IsNullOrWhiteSpace(summary))
            _trayMonitor.ShowBalloon("DarkClean", summary);
    }

    private void OnSessionEnding(object? sender, SessionEndingCancelEventArgs e)
    {
        _allowExit = true;
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_allowExit || (Application.Current is App app && app.IsExplicitShutdownRequested)) return;
        e.Cancel = true;
        HideToTray();
    }

    private void OnStateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized && !_allowExit)
            HideToTray();
    }

    private void HideToTray()
    {
        // Nothing on screen is being read while the window is hidden, so the polling stops too.
        _viewModel.PauseLiveRefresh();
        ShowInTaskbar = false;
        Hide();
        WindowState = WindowState.Normal;
    }

    private void RestoreFromTray()
    {
        if (!IsVisible) Show();
        _viewModel.ResumeLiveRefresh();
        ShowInTaskbar = true;
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        BringToForeground();
    }

    /// <summary>
    /// Windows only lets a process take the foreground when it owns the foreground window or
    /// received the last input event. A click on a notification-area icon gives DarkClean neither,
    /// so Show() and Activate() alone leave the restored window behind whatever is on screen.
    /// Attaching to the foreground thread for the duration of the call is the documented way to
    /// hand the foreground over from a tray click.
    /// </summary>
    private void BringToForeground()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;

        _ = ShowWindow(handle, IsIconic(handle) ? SwRestore : SwShow);

        var foreground = GetForegroundWindow();
        var foregroundThread = foreground == IntPtr.Zero ? 0 : GetWindowThreadProcessId(foreground, out _);
        var currentThread = GetCurrentThreadId();
        var attached = foregroundThread != 0 && foregroundThread != currentThread
            && AttachThreadInput(foregroundThread, currentThread, true);
        try
        {
            _ = BringWindowToTop(handle);
            _ = SetForegroundWindow(handle);
        }
        finally
        {
            if (attached) _ = AttachThreadInput(foregroundThread, currentThread, false);
        }

        Activate();
        Focus();

        // Last resort for the rare case Windows still refuses the handover.
        if (GetForegroundWindow() != handle)
        {
            Topmost = true;
            Topmost = false;
            Activate();
        }
    }

    private void ExitFromTray()
    {
        _allowExit = true;
        ShowInTaskbar = true;
        Close();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        Application.Current.SessionEnding -= OnSessionEnding;
        ThemeService.ThemeChanged -= OnThemeChanged;
        _viewModel.Settings.HotkeySettingsSaved -= OnHotkeySettingsSaved;
        _viewModel.Settings.HotkeyCaptureStarted -= OnHotkeyCaptureStarted;
        _viewModel.Settings.HotkeyCaptureEnded -= OnHotkeyCaptureEnded;
        _hotkey.RegistrationChanged -= OnHotkeyRegistrationChanged;
        _hotkey.Dispose();
        if (_windowSource is not null) _windowSource.RemoveHook(WindowProc);
        _trayMonitor.Dispose();
        _viewModel.Dispose();
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachThreadInput(uint attach, uint attachTo, bool attachFlag);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BringWindowToTop(IntPtr window);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr window, int command);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr window);
}
