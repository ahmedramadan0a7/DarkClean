using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;
using Drawing2D = System.Drawing.Drawing2D;
using DrawingText = System.Drawing.Text;
using DarkClean.Helpers;

namespace DarkClean.Services;

/// <summary>
/// Keeps DarkClean available in the Windows notification area. Each enabled hardware
/// metric is represented by its own numeric icon (CPU, RAM and GPU), not only a tooltip.
/// </summary>
public sealed class TrayMonitorService : IDisposable
{
    private readonly Func<AppPreferences> _getPreferences;
    private readonly Action _restoreWindow;
    private readonly Action _exitApplication;
    private readonly Dispatcher _dispatcher;
    private readonly Forms.ContextMenuStrip _menu;
    private readonly Forms.ToolStripMenuItem _cpuItem;
    private readonly Forms.ToolStripMenuItem _ramItem;
    private readonly Forms.ToolStripMenuItem _gpuItem;
    private readonly Forms.ToolStripMenuItem _noneItem;
    private readonly Forms.ToolStripMenuItem _openItem;
    private readonly Forms.ToolStripMenuItem _exitItem;
    private readonly string? _cpuVendor = HardwareVendors.Cpu();
    private readonly string? _gpuVendor = HardwareVendors.Gpu();
    private Drawing.Icon? _combinedIcon;
    private string? _combinedDisplay;

    private readonly Forms.NotifyIcon _cpuNotifyIcon;
    private readonly Forms.NotifyIcon _ramNotifyIcon;
    private readonly Forms.NotifyIcon _gpuNotifyIcon;
    private readonly Forms.NotifyIcon _fallbackNotifyIcon;
    private readonly DispatcherTimer _timer;

    private readonly object _gpuLock = new();
    private bool _gpuQueryRunning;
    private DateTime _nextGpuQueryUtc = DateTime.MinValue;
    private double? _gpuPercent;
    private double? _cpuPercent;
    private double? _ramPercent;
    private string? _cpuIconValue;
    private string? _ramIconValue;
    private string? _gpuIconValue;
    private Drawing.Icon? _cpuIcon;
    private Drawing.Icon? _ramIcon;
    private Drawing.Icon? _gpuIcon;
    private bool _disposed;

    public TrayMonitorService(Func<AppPreferences> getPreferences, Action restoreWindow, Action exitApplication, Dispatcher dispatcher)
    {
        _getPreferences = getPreferences;
        _restoreWindow = restoreWindow;
        _exitApplication = exitApplication;
        _dispatcher = dispatcher;

        _menu = new Forms.ContextMenuStrip();
        _cpuItem = CreateMetricItem();
        _ramItem = CreateMetricItem();
        _gpuItem = CreateMetricItem();
        _noneItem = new Forms.ToolStripMenuItem(Text("No hardware metrics enabled")) { Enabled = false, Visible = false };
        _openItem = new Forms.ToolStripMenuItem(Text("Open DarkClean"));
        _exitItem = new Forms.ToolStripMenuItem(Text("Exit DarkClean"));
        _menu.Items.AddRange(new Forms.ToolStripItem[]
        {
            _cpuItem, _ramItem, _gpuItem, _noneItem,
            new Forms.ToolStripSeparator(), _openItem, _exitItem
        });

        _openItem.Click += (_, _) => _dispatcher.BeginInvoke(new Action(_restoreWindow));
        _exitItem.Click += (_, _) => _dispatcher.BeginInvoke(new Action(_exitApplication));

        _cpuNotifyIcon = CreateNotifyIcon("DarkClean CPU");
        _ramNotifyIcon = CreateNotifyIcon("DarkClean RAM");
        _gpuNotifyIcon = CreateNotifyIcon("DarkClean GPU");
        _fallbackNotifyIcon = CreateNotifyIcon("DarkClean");
        _fallbackNotifyIcon.Icon = LoadAppIcon();

        _timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _timer.Tick += OnTimerTick;

        SampleCpuAndRam();
        UpdatePresentation();
        _timer.Start();
        StartGpuQuery();
    }

    /// <summary>Uses the DarkClean application icon in the notification area.</summary>
    private static Drawing.Icon? _appIconCache;

    private static Drawing.Icon LoadAppIcon()
    {
        if (_appIconCache is not null) return _appIconCache;
        try
        {
            var stream = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Assets/DarkClean.ico"))?.Stream;
            if (stream is not null)
            {
                _appIconCache = new Drawing.Icon(stream);
                return _appIconCache;
            }
        }
        catch (Exception) { }
        return Drawing.SystemIcons.Application;
    }

    private Forms.NotifyIcon CreateNotifyIcon(string description)
    {
        var icon = new Forms.NotifyIcon
        {
            Icon = LoadAppIcon(),
            Visible = false,
            Text = description,
            ContextMenuStrip = _menu
        };
        icon.MouseClick += OnTrayMouseClick;
        return icon;
    }

    /// <summary>
    /// Shows a short notification-area balloon without opening the main window, so actions
    /// started from a global shortcut can report their result quietly.
    /// </summary>
    public void ShowBalloon(string title, string text)
    {
        if (_disposed) return;
        try
        {
            var icon = _cpuNotifyIcon.Visible ? _cpuNotifyIcon
                : _ramNotifyIcon.Visible ? _ramNotifyIcon
                : _gpuNotifyIcon.Visible ? _gpuNotifyIcon
                : _fallbackNotifyIcon;

            // Windows draws the notification with the icon of the notify icon that raised it, so a
            // metric icon would put "83" in the header. Swap in the DarkClean icon for the balloon
            // and put the metric icon back a moment later.
            var swapped = icon != _fallbackNotifyIcon;
            if (swapped) icon.Icon = LoadAppIcon();

            icon.BalloonTipTitle = title;
            icon.BalloonTipText = text;
            icon.BalloonTipIcon = Forms.ToolTipIcon.Info;
            icon.ShowBalloonTip(4000);
            if (swapped) RestoreMetricIconAfterBalloon();
        }
        catch (Exception)
        {
            // A balloon is a courtesy; never let it break the tray service.
        }
    }

    /// <summary>Puts the numeric metric icon back once Windows has taken the balloon's icon.</summary>
    private void RestoreMetricIconAfterBalloon()
    {
        var timer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(1200)
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (!_disposed) RefreshIcons();
        };
        timer.Start();
    }

    private static Forms.ToolStripMenuItem CreateMetricItem() => new() { Enabled = false };
    private static string Text(string key) => LocalizationManager.Instance.Translate(key);

    private void OnTrayMouseClick(object? sender, Forms.MouseEventArgs e)
    {
        if (e.Button == Forms.MouseButtons.Left)
            _dispatcher.BeginInvoke(new Action(_restoreWindow));
    }

    private void OnTimerTick(object? sender, EventArgs e)
    {
        if (_disposed) return;
        SampleCpuAndRam();
        UpdatePresentation();
        StartGpuQuery();
    }

    private void SampleCpuAndRam()
    {
        _cpuPercent = HardwareUsageReader.ReadCpuPercent();
        _ramPercent = HardwareUsageReader.ReadRamPercent();
    }

    private void StartGpuQuery()
    {
        // Nothing reads the GPU number when the tray is not showing it, so do not ask Windows for it.
        if (!_getPreferences().ShowGpuInTray) return;

        lock (_gpuLock)
        {
            if (_gpuQueryRunning || _disposed || DateTime.UtcNow < _nextGpuQueryUtc) return;
            _gpuQueryRunning = true;
            _nextGpuQueryUtc = DateTime.UtcNow.AddSeconds(10);
        }

        _ = Task.Run(() =>
        {
            double? result = null;
            try { result = HardwareUsageReader.ReadGpuPercent(); }
            catch { /* Some graphics drivers do not expose GPU engine counters. */ }

            if (_dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished)
            {
                lock (_gpuLock) _gpuQueryRunning = false;
                return;
            }

            _dispatcher.BeginInvoke(new Action(() =>
            {
                lock (_gpuLock) _gpuQueryRunning = false;
                if (_disposed) return;
                _gpuPercent = result;
                UpdatePresentation();
            }));
        });
    }

    private void UpdatePresentation()
    {
        try
        {
            UpdatePresentationCore();
        }
        catch (Exception)
        {
            // Never let a tray refresh take the icons down; the previous icons stay visible.
        }
    }

    private void UpdatePresentationCore()
    {
        var preferences = _getPreferences();
        var numberColor = ParseNumberColor(preferences.TrayNumberColor);
        var showCpu = preferences.ShowCpuInTray;
        var showRam = preferences.ShowRamInTray;
        var showGpu = preferences.ShowGpuInTray;
        var anyMetric = showCpu || showRam || showGpu;

        var combine = preferences.CombineTrayIcons && anyMetric;
        _cpuNotifyIcon.Visible = showCpu && !combine;
        _ramNotifyIcon.Visible = showRam && !combine;
        _gpuNotifyIcon.Visible = showGpu && !combine;
        _fallbackNotifyIcon.Visible = !anyMetric || combine;

        _noneItem.Visible = !anyMetric;
        _openItem.Text = Text("Open DarkClean");
        _exitItem.Text = Text("Exit DarkClean");
        _noneItem.Text = Text("No hardware metrics enabled");

        _cpuItem.Visible = showCpu;
        _ramItem.Visible = showRam;
        _gpuItem.Visible = showGpu;
        _cpuItem.Text = $"{Text("CPU usage")}: {FormatPercent(_cpuPercent)}";
        _ramItem.Text = $"{Text("RAM usage")}: {FormatPercent(_ramPercent)}";
        _gpuItem.Text = $"{Text("GPU usage")}: {(_gpuPercent.HasValue ? FormatPercent(_gpuPercent) : Text("Not available"))}";

        if (showCpu)
        {
            var display = FormatIconValue(_cpuPercent);
            UpdateNumericIcon(_cpuNotifyIcon, ref _cpuIcon, ref _cpuIconValue, display, Drawing.Color.FromArgb(46, 230, 168), "CPU", _cpuPercent, _cpuVendor, numberColor);
        }
        if (showRam)
        {
            var display = FormatIconValue(_ramPercent);
            UpdateNumericIcon(_ramNotifyIcon, ref _ramIcon, ref _ramIconValue, display, Drawing.Color.FromArgb(74, 150, 255), "RAM", _ramPercent, null, numberColor);
        }
        if (showGpu)
        {
            var display = FormatIconValue(_gpuPercent);
            UpdateNumericIcon(_gpuNotifyIcon, ref _gpuIcon, ref _gpuIconValue, display, Drawing.Color.FromArgb(209, 139, 32), "GPU", _gpuPercent, _gpuVendor, numberColor);
        }
        if (!combine && _fallbackNotifyIcon.Visible) _fallbackNotifyIcon.Icon = LoadAppIcon();
        if (combine) UpdateCombinedIcon(showCpu ? _cpuPercent : null, showRam ? _ramPercent : null, showGpu ? _gpuPercent : null);
    }

    private static void UpdateNumericIcon(
        Forms.NotifyIcon notifyIcon,
        ref Drawing.Icon? currentIcon,
        ref string? currentDisplay,
        string display,
        Drawing.Color accent,
        string metricName,
        double? rawValue,
        string? vendor,
        Drawing.Color numberColor)
    {
        var tooltipValue = rawValue.HasValue ? FormatPercent(rawValue) : "Not available";
        var vendorSuffix = string.IsNullOrEmpty(vendor) ? string.Empty : $" ({vendor})";
        var tooltip = $"DarkClean {metricName}{vendorSuffix}: {tooltipValue}";
        notifyIcon.Text = tooltip.Length <= 63 ? tooltip : tooltip[..63];

        if (string.Equals(currentDisplay, display, StringComparison.Ordinal)) return;

        var newIcon = CreateNumericIcon(display, accent, vendor, numberColor);
        var oldIcon = currentIcon;
        notifyIcon.Icon = newIcon;
        currentIcon = newIcon;
        currentDisplay = display;
        oldIcon?.Dispose();
    }

    private static string FormatIconValue(double? value)
    {
        if (!value.HasValue) return "--";
        var rounded = Math.Clamp((int)Math.Round(value.Value, MidpointRounding.AwayFromZero), 0, 100);
        return rounded.ToString(CultureInfo.InvariantCulture);
    }

    private static string FormatPercent(double? value) => value.HasValue
        ? value.Value.ToString("0.0", CultureInfo.InvariantCulture) + "%"
        : "—";

    private void UpdateCombinedIcon(double? cpu, double? ram, double? gpu)
    {
        var display = $"{FormatIconValue(cpu)}|{FormatIconValue(ram)}|{FormatIconValue(gpu)}";
        var tooltip = $"DarkClean — CPU {FormatPercent(cpu)} · RAM {FormatPercent(ram)} · GPU {FormatPercent(gpu)}";
        _fallbackNotifyIcon.Text = tooltip.Length <= 63 ? tooltip : tooltip[..63];
        if (string.Equals(_combinedDisplay, display, StringComparison.Ordinal)) return;

        Drawing.Icon newIcon;
        try
        {
            newIcon = CreateCombinedIcon(cpu, ram, gpu);
        }
        catch (Exception)
        {
            _fallbackNotifyIcon.Icon = LoadAppIcon();
            return;
        }

        var oldIcon = _combinedIcon;
        _fallbackNotifyIcon.Icon = newIcon;
        _combinedIcon = newIcon;
        _combinedDisplay = display;
        oldIcon?.Dispose();
    }

    /// <summary>One icon holding a small bar for each enabled metric, so the tray shows a single item.</summary>
    private static Drawing.Icon CreateCombinedIcon(double? cpu, double? ram, double? gpu)
    {
        using var bitmap = new Drawing.Bitmap(32, 32, Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var graphics = Drawing.Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias;
            graphics.Clear(Drawing.Color.Transparent);

            using var backgroundPath = CreateRoundedRectangle(1, 1, 30, 30, 7);
            using var backgroundBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(24, 26, 32));
            graphics.FillPath(backgroundBrush, backgroundPath);
            using var borderPen = new Drawing.Pen(Drawing.Color.FromArgb(90, Drawing.Color.White), 1f);
            graphics.DrawPath(borderPen, backgroundPath);

            var colors = new[]
            {
                Drawing.Color.FromArgb(46, 230, 168),
                Drawing.Color.FromArgb(74, 150, 255),
                Drawing.Color.FromArgb(209, 139, 32)
            };
            var values = new[] { cpu, ram, gpu };

            for (var index = 0; index < 3; index++)
            {
                var value = Math.Clamp(values[index] ?? 0d, 0d, 100d);
                var height = 4 + (int)Math.Round(value / 100d * 18);
                var x = 5 + index * 8;
                var y = 26 - height;
                using var barPath = CreateRoundedRectangle(x, y, 6, height, 2);
                using var barBrush = new Drawing.SolidBrush(colors[index]);
                graphics.FillPath(barBrush, barPath);
            }
        }

        var handle = bitmap.GetHicon();
        try
        {
            using var temporaryIcon = Drawing.Icon.FromHandle(handle);
            return (Drawing.Icon)temporaryIcon.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    private static Drawing.Icon CreateNumericIcon(string text, Drawing.Color accent, string? vendor, Drawing.Color numberColor)
    {
        using var bitmap = new Drawing.Bitmap(32, 32, Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var graphics = Drawing.Graphics.FromImage(bitmap)) DrawTile(graphics, text, accent, numberColor, BandColor(vendor));

        var handle = bitmap.GetHicon();
        try
        {
            using var temporaryIcon = Drawing.Icon.FromHandle(handle);
            return (Drawing.Icon)temporaryIcon.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    /// <summary>The vendor mark colour for the bottom band, or black when the part has no mark.</summary>
    private static Drawing.Color BandColor(string? vendor) => vendor switch
    {
        "NVIDIA" => Drawing.Color.FromArgb(118, 185, 0),
        "AMD" => Drawing.Color.FromArgb(237, 28, 36),
        "Intel" => Drawing.Color.FromArgb(0, 113, 197),
        _ => Drawing.Color.Black
    };

    /// <summary>Draws one 32px tray tile: accent background, vendor band, number.</summary>
    private static void DrawTile(Drawing.Graphics graphics, string text, Drawing.Color accent, Drawing.Color numberColor, Drawing.Color bandColor)
    {
        graphics.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias;
        graphics.TextRenderingHint = DrawingText.TextRenderingHint.AntiAliasGridFit;
        graphics.Clear(Drawing.Color.Transparent);

        using var tile = CreateRoundedRectangle(0, 0, 31, 31, 8);
        using var background = new Drawing.SolidBrush(accent);
        graphics.FillPath(background, tile);

        // The band under the number carries the vendor mark colour (Intel, AMD, NVIDIA) and stays
        // black for parts without one, such as RAM.
        var clip = graphics.Save();
        graphics.SetClip(tile);
        using (var band = new Drawing.SolidBrush(bandColor)) graphics.FillRectangle(band, 0, 25, 32, 7);
        graphics.Restore(clip);

        // The number is the whole point of the icon, so it fills the tile. Windows draws the
        // tray at 16px, so anything smaller than this ends up unreadable.
        var fontSize = text.Length >= 3 ? 18f : text.Length == 2 ? 25f : 28f;
        using var font = new Drawing.Font("Segoe UI", fontSize, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Pixel);
        using var textBrush = new Drawing.SolidBrush(numberColor);
        using var format = new Drawing.StringFormat
        {
            Alignment = Drawing.StringAlignment.Center,
            LineAlignment = Drawing.StringAlignment.Center,
            Trimming = Drawing.StringTrimming.None,
            FormatFlags = Drawing.StringFormatFlags.NoWrap
        };
        graphics.DrawString(text, font, textBrush, new Drawing.RectangleF(0, -1, 32, 26), format);
    }

    /// <summary>Renders the three tiles side by side so the settings page can preview a colour.</summary>
    public static System.Windows.Media.ImageSource? RenderPreviewStrip(Drawing.Color numberColor)
    {
        var accents = new[]
        {
            Drawing.Color.FromArgb(46, 230, 168),
            Drawing.Color.FromArgb(74, 150, 255),
            Drawing.Color.FromArgb(209, 139, 32)
        };
        var samples = new[] { "9", "70", "0" };
        var vendors = new[] { HardwareVendors.Cpu(), null, HardwareVendors.Gpu() };

        using var strip = new Drawing.Bitmap(112, 32, Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var graphics = Drawing.Graphics.FromImage(strip))
        {
            graphics.Clear(Drawing.Color.FromArgb(32, 32, 32));
            for (var index = 0; index < samples.Length; index++)
            {
                using var tile = new Drawing.Bitmap(32, 32, Drawing.Imaging.PixelFormat.Format32bppArgb);
                using (var tileGraphics = Drawing.Graphics.FromImage(tile))
                    DrawTile(tileGraphics, samples[index], accents[index], numberColor, BandColor(vendors[index]));
                graphics.DrawImageUnscaled(tile, 4 + index * 36, 0);
            }
        }

        var handle = strip.GetHbitmap();
        try
        {
            var source = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(handle, IntPtr.Zero,
                System.Windows.Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch
        {
            return null;
        }
        finally
        {
            DeleteObject(handle);
        }
    }

    /// <summary>Reads the configured #RRGGBB number colour, falling back to the dark default.</summary>
    public static Drawing.Color ParseNumberColor(string? hex)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(hex) && hex.Length == 7 && hex[0] == '#')
            {
                return Drawing.Color.FromArgb(
                    Convert.ToInt32(hex.Substring(1, 2), 16),
                    Convert.ToInt32(hex.Substring(3, 2), 16),
                    Convert.ToInt32(hex.Substring(5, 2), 16));
            }
        }
        catch { /* Fall through to the default colour. */ }
        return Drawing.Color.FromArgb(10, 22, 36);
    }

    /// <summary>Forces the next refresh to redraw the icons, for example after the colour changed.</summary>
    public void RefreshIcons()
    {
        _cpuIconValue = null;
        _ramIconValue = null;
        _gpuIconValue = null;
        _combinedDisplay = null;
        UpdatePresentation();
    }

    private static Drawing2D.GraphicsPath CreateRoundedRectangle(float x, float y, float width, float height, float radius)
    {
        var path = new Drawing2D.GraphicsPath();
        var diameter = radius * 2;
        path.AddArc(x, y, diameter, diameter, 180, 90);
        path.AddArc(x + width - diameter, y, diameter, diameter, 270, 90);
        path.AddArc(x + width - diameter, y + height - diameter, diameter, diameter, 0, 90);
        path.AddArc(x, y + height - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr handle);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool DeleteObject(IntPtr handle);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
        _timer.Tick -= OnTimerTick;

        _combinedIcon?.Dispose();
        _combinedIcon = null;
        DisposeNotifyIcon(_cpuNotifyIcon);
        DisposeNotifyIcon(_ramNotifyIcon);
        DisposeNotifyIcon(_gpuNotifyIcon);
        DisposeNotifyIcon(_fallbackNotifyIcon);

        _cpuIcon?.Dispose();
        _ramIcon?.Dispose();
        _gpuIcon?.Dispose();
        _menu.Dispose();
    }

    private void DisposeNotifyIcon(Forms.NotifyIcon icon)
    {
        icon.MouseClick -= OnTrayMouseClick;
        icon.Visible = false;
        icon.Dispose();
    }
}

internal static class HardwareUsageReader
{
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeFileTime
    {
        public uint Low;
        public uint High;
        public readonly ulong Value => ((ulong)High << 32) | Low;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    private static readonly object CpuLock = new();
    private static ulong _lastIdle;
    private static ulong _lastKernel;
    private static ulong _lastUser;
    private static bool _hasCpuSample;

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out NativeFileTime idle, out NativeFileTime kernel, out NativeFileTime user);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    private const uint PdhFmtDouble = 0x00000200;

    [StructLayout(LayoutKind.Sequential)]
    private struct PdhFmtCounterValue
    {
        public uint CStatus;
        public double DoubleValue;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern int PdhOpenQuery(string? dataSource, IntPtr userData, out IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern int PdhAddEnglishCounter(IntPtr query, string fullCounterPath, IntPtr userData, out IntPtr counter);

    [DllImport("pdh.dll")]
    private static extern int PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern int PdhGetFormattedCounterValue(IntPtr counter, uint format, out uint type, out PdhFmtCounterValue value);

    [DllImport("pdh.dll")]
    private static extern int PdhCloseQuery(IntPtr query);

    /// <summary>
    /// The same number Task Manager shows. Task Manager reads Processor Information(_Total)
    /// \% Processor Utility, which weighs processor time by the frequency the cores actually run
    /// at, so it follows turbo and throttling. The GetSystemTimes maths below only counts time and
    /// is kept as the fallback for systems where the counter set is unavailable.
    /// </summary>
    public static double? ReadCpuPercent()
    {
        var utility = ReadProcessorUtility();
        if (utility is double utilityValue) return utilityValue;
        return ReadProcessorTimePercent();
    }

    private static readonly object PdhLock = new();
    private static IntPtr _pdhQuery;
    private static IntPtr _pdhCounter;
    private static bool _pdhUnavailable;
    private static double _pdhCachedValue;
    private static DateTime _pdhCachedUtc = DateTime.MinValue;
    // The formatted counter needs two collections with time between them, and both the dashboard
    // and the tray ask for it, so one value is shared for most of a second.
    private static readonly TimeSpan PdhCacheWindow = TimeSpan.FromMilliseconds(900);

    private static double? ReadProcessorUtility()
    {
        lock (PdhLock)
        {
            if (_pdhUnavailable) return null;

            if (_pdhCachedUtc != DateTime.MinValue && DateTime.UtcNow - _pdhCachedUtc < PdhCacheWindow)
                return _pdhCachedValue;

            try
            {
                if (_pdhQuery == IntPtr.Zero)
                {
                    if (PdhOpenQuery(null, IntPtr.Zero, out _pdhQuery) != 0)
                    {
                        _pdhUnavailable = true;
                        return null;
                    }

                    // The English counter path works on every interface language, unlike the
                    // localised names PdhAddCounter expects.
                    if (PdhAddEnglishCounter(_pdhQuery, @"\Processor Information(_Total)\% Processor Utility", IntPtr.Zero, out _pdhCounter) != 0)
                    {
                        ResetPdhQuery();
                        _pdhUnavailable = true;
                        return null;
                    }

                    // The first collection only primes the counter; a rate needs two samples.
                    _ = PdhCollectQueryData(_pdhQuery);
                    return null;
                }

                if (PdhCollectQueryData(_pdhQuery) != 0)
                {
                    ResetPdhQuery();
                    return null;
                }

                if (PdhGetFormattedCounterValue(_pdhCounter, PdhFmtDouble, out _, out var value) != 0) return null;
                _pdhCachedValue = Math.Clamp(value.DoubleValue, 0d, 100d);
                _pdhCachedUtc = DateTime.UtcNow;
                return _pdhCachedValue;
            }
            catch (Exception)
            {
                ResetPdhQuery();
                _pdhUnavailable = true;
                return null;
            }
        }
    }

    private static void ResetPdhQuery()
    {
        if (_pdhQuery != IntPtr.Zero) _ = PdhCloseQuery(_pdhQuery);
        _pdhQuery = IntPtr.Zero;
        _pdhCounter = IntPtr.Zero;
    }

    private static double? ReadProcessorTimePercent()
    {
        lock (CpuLock)
        {
            if (!GetSystemTimes(out var idle, out var kernel, out var user)) return null;
            var currentIdle = idle.Value;
            var currentKernel = kernel.Value;
            var currentUser = user.Value;
            if (!_hasCpuSample)
            {
                _lastIdle = currentIdle;
                _lastKernel = currentKernel;
                _lastUser = currentUser;
                _hasCpuSample = true;
                return null;
            }

            var idleDelta = currentIdle - _lastIdle;
            var kernelDelta = currentKernel - _lastKernel;
            var userDelta = currentUser - _lastUser;
            _lastIdle = currentIdle;
            _lastKernel = currentKernel;
            _lastUser = currentUser;
            var total = kernelDelta + userDelta;
            if (total == 0) return 0;
            var busy = total > idleDelta ? total - idleDelta : 0;
            return Math.Clamp(busy * 100d / total, 0d, 100d);
        }
    }

    public static double? ReadRamPercent()
    {
        var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        return GlobalMemoryStatusEx(ref status) ? status.MemoryLoad : null;
    }

    private static readonly object GpuLock = new();
    private static double? _gpuCachedValue;
    private static DateTime _gpuCachedUtc = DateTime.MinValue;
    private static bool _gpuQueryRunning;
    // A WMI query for the GPU engine counters is the most expensive sample in the app,
    // so every caller shares one result instead of each asking Windows again. The window is short
    // enough for the dashboard gauge to follow the GPU, which asks every other second.
    private const int GpuCacheSeconds = 2;

    public static double? ReadGpuPercent()
    {
        lock (GpuLock)
        {
            if (_gpuQueryRunning) return _gpuCachedValue;
            if (_gpuCachedUtc != DateTime.MinValue && (DateTime.UtcNow - _gpuCachedUtc).TotalSeconds < GpuCacheSeconds)
                return _gpuCachedValue;
            _gpuQueryRunning = true;
        }

        try
        {
            var value = QueryGpuPercent();
            lock (GpuLock)
            {
                _gpuCachedValue = value;
                _gpuCachedUtc = DateTime.UtcNow;
            }
            return value;
        }
        finally
        {
            lock (GpuLock) _gpuQueryRunning = false;
        }
    }

    private static double? QueryGpuPercent()
    {
        // Uses Windows GPU Engine performance counters when the display driver exposes them.
        using var searcher = new ManagementObjectSearcher(
            @"root\CIMV2",
            "SELECT UtilizationPercentage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine");
        using var results = searcher.Get();
        double max = 0;
        var found = false;
        foreach (ManagementObject item in results)
        {
            using (item)
            {
                var raw = item["UtilizationPercentage"];
                if (raw is null) continue;
                double value;
                try { value = Convert.ToDouble(raw, CultureInfo.InvariantCulture); }
                catch { continue; }
                max = Math.Max(max, value);
                found = true;
            }
        }
        return found ? Math.Clamp(max, 0d, 100d) : null;
    }
}
