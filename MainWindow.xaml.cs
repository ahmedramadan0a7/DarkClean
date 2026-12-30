using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using DarkClean.Services;
using DarkClean.ViewModels;

namespace DarkClean;

public partial class MainWindow : Window
{
    private const int WmHotkey = 0x0312;
    private const int WmSettingChange = 0x001A;
    private const int RamHotkeyId = 0xDCA1;
    private const uint ModNoRepeat = 0x4000;
    private HwndSource? _windowSource;
    private bool _ramHotkeyRegistered;
    private readonly MainViewModel _viewModel;
    private readonly TrayMonitorService _trayMonitor;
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
        RegisterRamHotkey();
    }

    private void OnHotkeySettingsSaved(object? sender, EventArgs e)
    {
        RegisterRamHotkey();
        _trayMonitor.RefreshIcons();
    }
    private void OnHotkeyCaptureStarted(object? sender, EventArgs e) => UnregisterRamHotkey();
    private void OnHotkeyCaptureEnded(object? sender, EventArgs e) => RegisterRamHotkey();

    private void UnregisterRamHotkey()
    {
        if (_windowSource is null || !_ramHotkeyRegistered) return;
        _ = UnregisterHotKey(_windowSource.Handle, RamHotkeyId);
        _ramHotkeyRegistered = false;
    }

    private void RegisterRamHotkey()
    {
        if (_windowSource is null) return;
        UnregisterRamHotkey();

        var preferences = _viewModel.Preferences;
        if (!preferences.RamHotkeyEnabled)
        {
            _viewModel.Settings.SetHotkeyRegistrationStatus(false, false);
            return;
        }

        var registered = RegisterHotKey(_windowSource.Handle, RamHotkeyId,
            preferences.RamHotkeyModifiers | ModNoRepeat, preferences.RamHotkeyKey);
        var error = registered ? 0 : Marshal.GetLastWin32Error();
        _ramHotkeyRegistered = registered;
        _viewModel.Settings.SetHotkeyRegistrationStatus(true, registered, error);
    }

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
            return IntPtr.Zero;
        }

        if (message == WmHotkey && wParam.ToInt32() == RamHotkeyId)
        {
            handled = true;
            // The shortcut is a background action: it must never pull the window onto the screen.
            _ = RunHotkeyFreeUpRamAsync();
            return IntPtr.Zero;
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
        WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    private void ExitFromTray()
    {
        _allowExit = true;
        ShowInTaskbar = true;
        Close();
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private void OnClosed(object? sender, EventArgs e)
    {
        Application.Current.SessionEnding -= OnSessionEnding;
        ThemeService.ThemeChanged -= OnThemeChanged;
        _viewModel.Settings.HotkeySettingsSaved -= OnHotkeySettingsSaved;
        _viewModel.Settings.HotkeyCaptureStarted -= OnHotkeyCaptureStarted;
        _viewModel.Settings.HotkeyCaptureEnded -= OnHotkeyCaptureEnded;
        if (_windowSource is not null)
        {
            _windowSource.RemoveHook(WindowProc);
            if (_ramHotkeyRegistered) _ = UnregisterHotKey(_windowSource.Handle, RamHotkeyId);
        }
        _trayMonitor.Dispose();
        _viewModel.Dispose();
    }
}
