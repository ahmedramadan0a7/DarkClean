using System.Net.NetworkInformation;
using System.Windows.Threading;
using DarkClean.Helpers;
using DarkClean.Models;
using DarkClean.Services;

namespace DarkClean.ViewModels;

public sealed class DashboardViewModel : ObservableObject, IDisposable
{
    private readonly CleanupService _cleanup;
    private readonly ProcessMonitorService _processes;
    private readonly SystemInfoService _systemInfo;
    private readonly HistoryService _history;
    private readonly DispatcherTimer _liveTimer;
    private SystemSnapshot _snapshot = new();
    private bool _isRefreshing;
    private bool _disposed;
    private double _cpuPercent;
    private double _ramPercent;
    private double _gpuPercent;
    private string _cpuUsageText = "--";
    private string _ramUsageText = "--";
    private string _gpuUsageText = "--";
    private string _downloadText = "--";
    private string _uploadText = "--";
    private bool _gpuAvailable = true;
    private int _gpuTick;

    public DashboardViewModel(CleanupService cleanup, ProcessMonitorService processes, SystemInfoService systemInfo, HistoryService history)
    {
        _cleanup = cleanup;
        _processes = processes;
        _systemInfo = systemInfo;
        _history = history;
        RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => !IsRefreshing);
        // Only ticks while the dashboard is the page on screen; a hidden page must not burn CPU.
        _liveTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(5) };
        _liveTimer.Tick += OnLiveTick;
        UpdateHardwareMetrics();
        UpdateNetworkMetrics();
    }

    public string DeviceName => _snapshot.DeviceName;
    public string WindowsVersion => _snapshot.WindowsVersion;
    public string CpuName => _snapshot.CpuName;
    public string GpuName => _snapshot.GpuName;
    public string MemoryText => _snapshot.MemoryText;
    public string ThirdPartyProcessCount => _snapshot.ThirdPartyProcessCount.ToString();
    public string CleanableSizeText => _snapshot.CleanableSizeText;
    public string LastCleanedText => _snapshot.LastCleanedText;
    public IReadOnlyList<DriveSnapshot> Drives => _snapshot.Drives;
    public string DriveCountText
    {
        get
        {
            var count = _snapshot.Drives.Count;
            if (LocalizationManager.Instance.IsArabic)
                return count == 1 ? "قرص واحد" : $"{count} أقراص";
            return count == 1 ? "1 drive" : $"{count} drives";
        }
    }

    public double CpuPercent { get => _cpuPercent; private set => SetProperty(ref _cpuPercent, value); }
    public double RamPercent { get => _ramPercent; private set => SetProperty(ref _ramPercent, value); }
    public double GpuPercent { get => _gpuPercent; private set => SetProperty(ref _gpuPercent, value); }
    public string CpuUsageText { get => _cpuUsageText; private set => SetProperty(ref _cpuUsageText, value); }
    public string RamUsageText { get => _ramUsageText; private set => SetProperty(ref _ramUsageText, value); }
    public string GpuUsageText { get => _gpuUsageText; private set => SetProperty(ref _gpuUsageText, value); }
    public string DownloadText { get => _downloadText; private set => SetProperty(ref _downloadText, value); }
    public string UploadText { get => _uploadText; private set => SetProperty(ref _uploadText, value); }
    public bool GpuAvailable { get => _gpuAvailable; private set => SetProperty(ref _gpuAvailable, value); }

    public bool IsRefreshing { get => _isRefreshing; private set { if (SetProperty(ref _isRefreshing, value)) RefreshCommand.RaiseCanExecuteChanged(); } }
    public AsyncRelayCommand RefreshCommand { get; }

    public void StartLiveRefresh()
    {
        if (_liveTimer.IsEnabled) return;
        _liveTimer.Start();
        UpdateHardwareMetrics();
        UpdateNetworkMetrics();
    }

    public void StopLiveRefresh() => _liveTimer.Stop();

    private void OnLiveTick(object? sender, EventArgs e)
    {
        UpdateHardwareMetrics();
        UpdateNetworkMetrics();
    }

    private void UpdateHardwareMetrics()
    {
        try
        {
            var cpu = HardwareUsageReader.ReadCpuPercent();
            if (cpu is double cpuValue)
            {
                CpuPercent = cpuValue;
                CpuUsageText = $"{Math.Round(cpuValue):0}%";
            }

            var ram = HardwareUsageReader.ReadRamPercent();
            if (ram is double ramValue)
            {
                RamPercent = ramValue;
                RamUsageText = $"{Math.Round(ramValue):0}%";
            }

            // GPU counters come from WMI and are comparatively expensive, so they refresh every fourth tick.
            _gpuTick++;
            if (_gpuTick % 4 != 0) return;

            var gpu = HardwareUsageReader.ReadGpuPercent();
            if (gpu is double gpuValue)
            {
                GpuAvailable = true;
                GpuPercent = gpuValue;
                GpuUsageText = $"{Math.Round(gpuValue):0}%";
            }
            else
            {
                GpuAvailable = false;
                GpuUsageText = LocalizationManager.Instance.IsArabic ? "غير متاح" : "--";
            }
        }
        catch (Exception)
        {
            // Live hardware counters can be unavailable; the dashboard keeps its last values.
        }
    }

    private long _lastReceivedBytes;
    private long _lastSentBytes;
    private DateTime _lastRateSampleUtc = DateTime.MinValue;

    private void UpdateNetworkMetrics()
    {
        try
        {
            long received = 0;
            long sent = 0;
            foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (adapter.OperationalStatus != OperationalStatus.Up) continue;
                if (adapter.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                try
                {
                    var stats = adapter.GetIPv4Statistics();
                    received += stats.BytesReceived;
                    sent += stats.BytesSent;
                }
                catch (Exception) { }
            }

            var now = DateTime.UtcNow;
            if (_lastRateSampleUtc != DateTime.MinValue)
            {
                var seconds = (now - _lastRateSampleUtc).TotalSeconds;
                if (seconds > 0.5)
                {
                    var download = Math.Max(0, received - _lastReceivedBytes) / seconds;
                    var upload = Math.Max(0, sent - _lastSentBytes) / seconds;
                    DownloadText = HistoryEntry.FormatBytes((long)Math.Round(download)) + "/s";
                    UploadText = HistoryEntry.FormatBytes((long)Math.Round(upload)) + "/s";
                }
            }

            _lastReceivedBytes = received;
            _lastSentBytes = sent;
            _lastRateSampleUtc = now;
        }
        catch (Exception)
        {
            // Device-wide throughput is best effort on the dashboard.
        }
    }

    public async Task RefreshAsync()
    {
        if (IsRefreshing) return;
        IsRefreshing = true;
        try
        {
            var processTask = _processes.GetProcessesAsync();
            var scanTask = _cleanup.ScanAsync(_cleanup.GetTargets());
            var historyTask = _history.GetEntriesAsync();
            await Task.WhenAll(processTask, scanTask, historyTask);
            var history = await historyTask;
            var last = history.FirstOrDefault();
            var scan = await scanTask;
            var neverCleaned = LocalizationManager.Instance.IsArabic ? "لم يتم التنظيف بعد" : "Never";
            var lastCleaned = last is null ? neverCleaned : last.Date.ToLocalTime().ToString("dd MMM yyyy, HH:mm");
            _snapshot = _systemInfo.GetSnapshot((await processTask).Count, HistoryEntry.FormatBytes(scan.TotalBytes), lastCleaned);
            NotifySnapshot();
        }
        catch (Exception)
        {
            // Dashboard remains usable when one information provider is unavailable.
            OnPropertyChanged(nameof(CleanableSizeText));
            var unavailable = LocalizationManager.Instance.IsArabic ? "غير متاح" : "Unavailable";
            _snapshot = _systemInfo.GetSnapshot(0, unavailable, unavailable);
            NotifySnapshot();
        }
        finally { IsRefreshing = false; }
    }

    public void NotifyLocalizationChanged()
    {
        // Re-scan formatted summary text so dates and empty-state labels are refreshed in the chosen language.
        _ = RefreshAsync();
        UpdateHardwareMetrics();
    }

    private void NotifySnapshot()
    {
        OnPropertyChanged(nameof(DeviceName)); OnPropertyChanged(nameof(WindowsVersion));
        OnPropertyChanged(nameof(CpuName)); OnPropertyChanged(nameof(GpuName));
        OnPropertyChanged(nameof(MemoryText)); OnPropertyChanged(nameof(ThirdPartyProcessCount));
        OnPropertyChanged(nameof(CleanableSizeText)); OnPropertyChanged(nameof(LastCleanedText));
        OnPropertyChanged(nameof(Drives)); OnPropertyChanged(nameof(DriveCountText));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _liveTimer.Stop();
        _liveTimer.Tick -= OnLiveTick;
    }
}
