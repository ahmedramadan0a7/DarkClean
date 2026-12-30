using System.Windows;
using System.Collections.ObjectModel;
using System.Windows.Threading;
using DarkClean.Helpers;
using DarkClean.Models;
using DarkClean.Services;

namespace DarkClean.ViewModels;

public sealed class NetworkViewModel : ObservableObject, IDisposable
{
    private readonly NetworkMonitorService _monitor;
    private readonly PingDiagnosticService _ping;
    private readonly DialogService _dialogs;
    private readonly DispatcherTimer _timer;
    private bool _isMonitoring;
    private bool _isWorking;
    private bool _isPingRunning;
    private bool _isPerAppAvailable;
    private bool _isAdminRestartVisible;
    private bool _autoElevationPromptShown;
    private PingTestResult? _lastPingResult;
    private string _pingHost = "1.1.1.1";
    private string _status = LocalizationManager.Instance.IsArabic ? "تبدأ مراقبة الشبكة تلقائيًا عند تشغيل DarkClean." : "Network monitoring starts automatically with DarkClean.";
    private string _pingStatus = LocalizationManager.Instance.IsArabic ? "أدخل عنوان خادم اللعبة أو اسمه للحصول على نتيجة أقرب لواقع اللعب." : "Enter your game server IP/host for the most relevant result.";
    private string _pingAverage = "—";
    private string _pingMinimum = "—";
    private string _pingMaximum = "—";
    private string _pingJitter = "—";
    private string _pingLoss = "—";
    private string _pingInsight = LocalizationManager.Instance.IsArabic ? "يقيس اختبار Ping زمن الوصول إلى العنوان المحدد. لا يستطيع البرنامج إجبار خادم اللعبة أو شركة الإنترنت على تقليل زمن الاستجابة." : "A ping test measures the route to the selected host. It cannot force the game server or ISP to reduce latency.";
    private string _downloadSpeed = LocalizationManager.Instance.IsArabic ? "جارٍ القياس…" : "Measuring…";
    private string _uploadSpeed = LocalizationManager.Instance.IsArabic ? "جارٍ القياس…" : "Measuring…";
    private string _monthDownload = "0 B";
    private string _monthUpload = "0 B";
    private string _monthTotal = "0 B";
    private string _historyRange = LocalizationManager.Instance.IsArabic ? "جارٍ قراءة سجل استخدام الشبكة من Windows…" : "Loading Windows network usage history…";
    private string _historyTitle = LocalizationManager.Instance.Translate("Last 30 days — data usage");
    private string _monitoringState = LocalizationManager.Instance.IsArabic ? "المراقبة التلقائية قيد البدء…" : "Starting automatic monitoring…";

    public NetworkViewModel(NetworkMonitorService monitor, PingDiagnosticService ping, DialogService dialogs)
    {
        _monitor = monitor;
        _ping = ping;
        _dialogs = dialogs;
        CurrentApplications = new ObservableCollection<NetworkProcessUsage>();
        MonthlyApplications = new ObservableCollection<NetworkAppHistoryUsage>();

        PingCommand = new AsyncRelayCommand(RunPingAsync, () => !IsPingRunning && !IsWorking);
        RefreshCommand = new AsyncRelayCommand(() => RefreshAsync(), () => !IsWorking);
        RestartAsAdministratorCommand = new RelayCommand(_ => RestartAsAdministrator());
        ResetUsageCommand = new RelayCommand(_ => ResetUsage());

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _timer.Tick += async (_, _) =>
        {
            if (!IsWorking)
                await RefreshAsync(silent: true);
        };

        ApplySnapshot(_monitor.GetHistorySnapshot());

        // Always-on monitoring: no manual recording button is required. ETW captures
        // per-process traffic while DarkClean is running; Windows SRUM supplies the history.
        _timer.Start();
        _ = StartMonitoringAfterWindowLoadsAsync();
    }

    public ObservableCollection<NetworkProcessUsage> CurrentApplications { get; }
    public ObservableCollection<NetworkAppHistoryUsage> MonthlyApplications { get; }
    public bool IsCurrentApplicationsEmpty => CurrentApplications.Count == 0;
    public bool IsMonthlyApplicationsEmpty => MonthlyApplications.Count == 0;
    public string CurrentApplicationsInfoText
    {
        get
        {
            var ar = LocalizationManager.Instance.IsArabic;
            if (!IsMonitoring)
                return ar
                    ? "تُحدَّث اتصالات البرامج تلقائيًا. تعذر بدء مراقبة بيانات كل تطبيق؛ راجع صلاحيات تتبع Windows أو أعد تشغيل DarkClean كمسؤول."
                    : "Application connections refresh automatically. Per-app byte capture could not start; check Windows tracing permissions or restart DarkClean as Administrator.";
            if (!IsPerAppAvailable)
                return ar
                    ? "مراقبة سرعة الجهاز تعمل تلقائيًا، لكن Windows لم يسمح بقراءة حركة كل تطبيق. أعد تشغيل DarkClean كمسؤول لتمكين القياس المباشر للتطبيقات."
                    : "Device rates are monitored automatically, but Windows denied per-app capture. Restart DarkClean as Administrator to enable live application rates.";
            return ar
                ? "مراقبة التطبيقات تعمل تلقائيًا. تظهر سرعة التنزيل والرفع لكل برنامج أثناء نقل البيانات دون الحاجة إلى بدء تسجيل يدوي."
                : "Per-app monitoring is automatic. Each application's download and upload rates appear while data is moving; no manual recording is needed.";
        }
    }
    public string CurrentApplicationsEmptyText => LocalizationManager.Instance.IsArabic
        ? (IsPerAppAvailable
            ? "لا توجد تطبيقات تنقل بيانات في هذه اللحظة. ستظهر هنا تلقائيًا عند بدء أي برنامج في التنزيل أو الرفع."
            : "لم يتمكن Windows من تفعيل قياس حركة كل تطبيق. افتح DarkClean كمسؤول لتمكين القياس المباشر.")
        : (IsPerAppAvailable
            ? "No applications are transferring data right now. They will appear automatically when an app starts downloading or uploading."
            : "Windows did not allow per-app byte capture. Run DarkClean as Administrator to enable live rates.");
    public string MonthlyApplicationsEmptyText => LocalizationManager.Instance.IsArabic
        ? (IsWindowsHistoryAvailable
            ? "قرأ DarkClean سجل Windows بنجاح، لكن لا توجد سجلات استخدام تطبيقات خلال آخر 30 يومًا. يحفظ Windows هذه البيانات على دفعات، غالبًا كل ساعة."
            : "تعذر قراءة سجل Windows حتى الآن. قد تحتاج إلى تشغيل DarkClean كمسؤول لقراءة قاعدة SRUM المحمية.")
        : (IsWindowsHistoryAvailable
            ? "Windows history was read successfully, but it contains no per-app records for the last 30 days. Windows writes these records in batches, typically hourly."
            : "Windows history is not available yet. Run DarkClean as Administrator if access to the protected SRUM database is denied.");
    public AsyncRelayCommand PingCommand { get; }
    public AsyncRelayCommand RefreshCommand { get; }
    public RelayCommand RestartAsAdministratorCommand { get; }
    public RelayCommand ResetUsageCommand { get; }

    public string PingHost { get => _pingHost; set => SetProperty(ref _pingHost, value); }
    public string Status { get => _status; private set => SetProperty(ref _status, value); }
    public string PingStatus { get => _pingStatus; private set => SetProperty(ref _pingStatus, value); }
    public string PingAverage { get => _pingAverage; private set => SetProperty(ref _pingAverage, value); }
    public string PingMinimum { get => _pingMinimum; private set => SetProperty(ref _pingMinimum, value); }
    public string PingMaximum { get => _pingMaximum; private set => SetProperty(ref _pingMaximum, value); }
    public string PingJitter { get => _pingJitter; private set => SetProperty(ref _pingJitter, value); }
    public string PingLoss { get => _pingLoss; private set => SetProperty(ref _pingLoss, value); }
    public string PingInsight { get => _pingInsight; private set => SetProperty(ref _pingInsight, value); }
    public string DownloadSpeed { get => _downloadSpeed; private set => SetProperty(ref _downloadSpeed, value); }
    public string UploadSpeed { get => _uploadSpeed; private set => SetProperty(ref _uploadSpeed, value); }
    public string MonthDownload { get => _monthDownload; private set => SetProperty(ref _monthDownload, value); }
    public string MonthUpload { get => _monthUpload; private set => SetProperty(ref _monthUpload, value); }
    public string MonthTotal { get => _monthTotal; private set => SetProperty(ref _monthTotal, value); }
    public string HistoryRange { get => _historyRange; private set => SetProperty(ref _historyRange, value); }
    public string HistoryTitle { get => _historyTitle; private set => SetProperty(ref _historyTitle, value); }
    public string MonitoringState { get => _monitoringState; private set => SetProperty(ref _monitoringState, value); }
    public bool IsMonitoring { get => _isMonitoring; private set { if (SetProperty(ref _isMonitoring, value)) UpdateCommandStates(); } }
    public bool IsWorking { get => _isWorking; private set { if (SetProperty(ref _isWorking, value)) UpdateCommandStates(); } }
    public bool IsPingRunning { get => _isPingRunning; private set { if (SetProperty(ref _isPingRunning, value)) UpdateCommandStates(); } }
    public bool IsPerAppAvailable { get => _isPerAppAvailable; private set => SetProperty(ref _isPerAppAvailable, value); }
    public bool IsAdminRestartVisible { get => _isAdminRestartVisible; private set => SetProperty(ref _isAdminRestartVisible, value); }
    public bool IsWindowsHistoryAvailable { get; private set; }

    public async Task RefreshAsync(bool silent = false)
    {
        if (IsWorking) return;
        IsWorking = true;
        try
        {
            var snapshot = await _monitor.GetSnapshotAsync();
            if (!snapshot.IsWindowsHistoryAvailable && IsAccessDenied(snapshot.HistoryStatus))
            {
                if (TryPromptForElevation()) return;
            }
            ApplySnapshot(snapshot);
            IsPerAppAvailable = IsMonitoring && _monitor.IsPerProcessMonitoringAvailable;
            IsAdminRestartVisible = !IsPerAppAvailable;
            OnPropertyChanged(nameof(CurrentApplicationsInfoText));
            if (!IsMonitoring || !IsPerAppAvailable)
            {
                MonitoringState = LocalizationManager.Instance.IsArabic
                    ? (IsMonitoring ? "مراقبة الجهاز نشطة • صلاحية تفاصيل التطبيقات مطلوبة" : "تعذر بدء المراقبة التلقائية")
                    : (IsMonitoring ? "Device monitoring active • app tracing permission needed" : "Automatic monitoring could not start");
                if (!silent && snapshot.ActiveProcesses.Count == 0)
                    Status = LocalizationManager.Instance.IsArabic
                        ? "لا توجد اتصالات تطبيقات ظاهرة الآن. ستُحدَّث القائمة تلقائيًا عند اتصال البرامج بالشبكة."
                        : "No application connections are visible right now. The list updates automatically as apps connect.";
            }
            else
            {
                MonitoringState = LocalizationManager.Instance.IsArabic
                    ? "مراقبة التطبيقات تلقائيًا • نشطة"
                    : "Automatic app monitoring • active";
                Status = FormatTraceStatus(_monitor.TraceStatus);
            }
        }
        catch (Exception ex)
        {
            Status = (LocalizationManager.Instance.IsArabic ? "تنبيه في مراقبة الشبكة: " : "Network monitoring warning: ") + ex.Message;
        }
        finally { IsWorking = false; }
    }

    public void StartLiveRefresh()
    {
        if (!_timer.IsEnabled) _timer.Start();
        _ = RefreshAsync(silent: true);
    }

    public void StopLiveRefresh()
    {
        // Keep the always-on ETW session and sampler running when the user navigates away.
        // This preserves current-session totals until DarkClean closes.
    }

    private async Task StartMonitoringAfterWindowLoadsAsync()
    {
        // Let MainWindow finish loading before a possible UAC consent dialog is shown.
        await Task.Delay(650);
        await StartMonitoringAsync();
    }

    private async Task StartMonitoringAsync()
    {
        if (IsWorking || IsMonitoring) return;
        var isArabic = LocalizationManager.Instance.IsArabic;
        IsWorking = true;
        try
        {
            var result = await _monitor.StartMonitoringAsync();
            if (!result.PerProcessAvailable && IsAccessDenied(result.Message))
            {
                if (TryPromptForElevation()) return;
            }
            IsMonitoring = result.IsStarted;
            IsPerAppAvailable = result.PerProcessAvailable;
            IsAdminRestartVisible = result.IsStarted && !result.PerProcessAvailable;
            MonitoringState = isArabic
                ? (result.PerProcessAvailable ? "مراقبة التطبيقات تلقائيًا • نشطة" : "مراقبة الجهاز نشطة • تفاصيل التطبيقات تحتاج صلاحية")
                : (result.PerProcessAvailable ? "Automatic per-app monitoring • active" : "Device monitor active • per-app permission required");
            Status = isArabic
                ? (result.PerProcessAvailable
                    ? "بدأت مراقبة الشبكة تلقائيًا. ستظهر سرعة كل تطبيق عند انتقال البيانات."
                    : "بدأت مراقبة الشبكة تلقائيًا، لكن Windows منع إسناد البيانات لكل تطبيق. أعد تشغيل DarkClean كمسؤول لتمكين هذه الميزة.")
                : (result.PerProcessAvailable
                    ? "Network monitoring started automatically. App rates appear as data moves."
                    : "Network monitoring started automatically, but Windows denied per-app attribution. Restart DarkClean as Administrator to enable it.");
            OnPropertyChanged(nameof(CurrentApplicationsInfoText));
            OnPropertyChanged(nameof(CurrentApplicationsEmptyText));
        }
        catch (Exception ex)
        {
            IsMonitoring = false;
            IsPerAppAvailable = false;
            IsAdminRestartVisible = true;
            Status = (isArabic ? "تعذر بدء المراقبة التلقائية: " : "Automatic monitoring could not start: ") + ex.Message;
        }
        finally { IsWorking = false; }
    }

    private async Task RunPingAsync()
    {
        IsPingRunning = true;
        var isArabic = LocalizationManager.Instance.IsArabic;
        PingStatus = isArabic ? "جارٍ اختبار 10 حزم بيانات…" : "Testing 10 packets…";
        try
        {
            var result = await _ping.RunAsync(PingHost, count: 10, timeoutMs: 1500);
            _lastPingResult = result;
            PingAverage = result.Received == 0 ? (isArabic ? "انتهت المهلة" : "Timeout") : $"{result.AverageMs:0.0} ms";
            PingMinimum = result.Received == 0 ? "—" : $"{result.MinimumMs} ms";
            PingMaximum = result.Received == 0 ? "—" : $"{result.MaximumMs} ms";
            PingJitter = result.Received < 2 ? "—" : $"{result.JitterMs:0.0} ms";
            PingLoss = $"{result.PacketLossPercent:0.#}%";
            PingStatus = isArabic
                ? $"{result.Host} • وصل {result.Received} من أصل {result.Sent} ردود"
                : $"{result.Host} • {result.Received}/{result.Sent} replies";
            PingInsight = FormatPingInsight(result, isArabic);
        }
        catch (Exception ex)
        {
            _lastPingResult = null;
            PingStatus = isArabic ? "تعذر إكمال اختبار Ping" : "Ping test failed";
            PingInsight = isArabic && ex is ArgumentException ? "أدخل عنوان IP أو اسم مضيف صحيحًا، وليس رابط موقع كاملًا." : ex.Message;
        }
        finally { IsPingRunning = false; }
    }

    private async void ResetUsage()
    {
        if (IsWorking) return;
        var isArabic = LocalizationManager.Instance.IsArabic;
        var accepted = _dialogs.Confirm(
            isArabic ? "إعادة ضبط استهلاك الإنترنت في DarkClean" : "Reset network usage in DarkClean",
            isArabic
                ? "سيتم تصفير أرقام الاستهلاك والسجل الذي يعرضه DarkClean، وسيبدأ الحساب من الآن. لن يتم حذف قاعدة بيانات Windows أو تغيير سجلها الأصلي. هل تريد المتابعة؟"
                : "DarkClean's displayed usage totals and local history will be reset, and counting will start from now. The original Windows SRUM database will not be deleted or modified. Continue?");
        if (!accepted) return;

        try
        {
            IsWorking = true;
            _monitor.ResetUsageHistory();
            var snapshot = await _monitor.GetSnapshotAsync();
            ApplySnapshot(snapshot);
            Status = isArabic
                ? "تمت إعادة ضبط استهلاك الإنترنت في DarkClean. بدأ الحساب من الآن."
                : "DarkClean network usage has been reset. Counting starts now.";
        }
        catch (Exception ex)
        {
            Status = (isArabic ? "تعذرت إعادة ضبط الاستهلاك: " : "Could not reset network usage: ") + ex.Message;
        }
        finally
        {
            IsWorking = false;
            UpdateCommandStates();
        }
    }

    private void RestartAsAdministrator()
    {
        var isArabic = LocalizationManager.Instance.IsArabic;
        if (!_dialogs.Confirm(
            isArabic ? "إعادة تشغيل DarkClean كمسؤول" : "Restart DarkClean as administrator",
            isArabic
                ? "تحتاج مراقبة استهلاك كل تطبيق إلى صلاحيات تتبع Windows. سيُعاد تشغيل DarkClean بصلاحية المسؤول لتفعيل المراقبة تلقائيًا."
                : "Per-application traffic monitoring needs Windows tracing permissions. DarkClean will restart elevated to enable automatic monitoring."))
            return;

        if (ElevationHelper.TryRestartAsAdministrator())
            Application.Current?.Shutdown();
        else
            Status = isArabic ? "تم إلغاء طلب صلاحية المسؤول أو تعذر تنفيذه." : "The Administrator request was cancelled or could not be started.";
    }

    private bool TryPromptForElevation()
    {
        if (_autoElevationPromptShown || ElevationHelper.IsRunningElevated())
            return false;

        _autoElevationPromptShown = true;
        var isArabic = LocalizationManager.Instance.IsArabic;
        var accepted = _dialogs.Confirm(
            isArabic ? "تفعيل مراقبة استهلاك كل تطبيق" : "Enable automatic per-app network monitoring",
            isArabic
                ? "لم يسمح Windows ببدء تتبع حركة الشبكة لكل تطبيق. تحتاج هذه الميزة إلى صلاحية المسؤول أو عضوية مجموعة Performance Log Users. يمكن لـ DarkClean إعادة تشغيل نفسه عبر نافذة تأكيد Windows لتفعيل المراقبة تلقائيًا. لن يبدأ تسجيل يدوي، ولن تُجمع محتويات التصفح. هل تريد المتابعة؟"
                : "Windows denied per-application network tracing. This feature requires Administrator rights or Performance Log Users membership. DarkClean can restart itself through the Windows UAC prompt and start monitoring automatically. No manual recording is required and no browsing contents are collected. Continue?");

        if (!accepted)
            return false;

        if (ElevationHelper.TryRestartAsAdministrator())
        {
            Application.Current?.Shutdown();
            return true;
        }

        Status = isArabic
            ? "لم تُمنح صلاحية المسؤول. سيظل إجمالي استهلاك الجهاز ظاهرًا، ويمكنك إعادة المحاولة من زر الصلاحيات."
            : "Administrator permission was not granted. Device-wide usage remains available; you can retry using the permission button.";
        return false;
    }

    private static bool IsAccessDenied(string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return false;
        return message.Contains("access is denied", StringComparison.OrdinalIgnoreCase)
            || message.Contains("access denied", StringComparison.OrdinalIgnoreCase)
            || message.Contains("denied access", StringComparison.OrdinalIgnoreCase)
            || message.Contains("requires elevation", StringComparison.OrdinalIgnoreCase)
            || message.Contains("privilege is not held", StringComparison.OrdinalIgnoreCase)
            || message.Contains("0x80070005", StringComparison.OrdinalIgnoreCase)
            || message.Contains("UnauthorizedAccessException", StringComparison.OrdinalIgnoreCase)
            || message.Contains("ERROR_ACCESS_DENIED", StringComparison.OrdinalIgnoreCase)
            || message.Contains("Win32Exception: Access is denied", StringComparison.OrdinalIgnoreCase);
    }

    public void NotifyLocalizationChanged()
    {
        var isArabic = LocalizationManager.Instance.IsArabic;

        // Reformat the saved network snapshot so date ranges and labels follow the new language.
        _ = RefreshAsync(silent: true);

        MonitoringState = !IsMonitoring
            ? (isArabic ? "المراقبة التلقائية غير متاحة" : "Automatic monitoring unavailable")
            : (isArabic
                ? (IsPerAppAvailable ? "مراقبة التطبيقات تلقائيًا • نشطة" : "مراقبة الجهاز نشطة • تفاصيل التطبيقات تحتاج صلاحية")
                : (IsPerAppAvailable ? "Automatic app monitoring • active" : "Device monitoring active • per-app permission required"));

        if (!IsWorking)
        {
            Status = IsMonitoring
                ? FormatTraceStatus(_monitor.TraceStatus)
                : (isArabic
                    ? "لم تبدأ المراقبة التلقائية. تحقق من حالة تتبع Windows."
                    : "Automatic monitoring has not started. Check Windows tracing status.");
        }

        if (_lastPingResult is { } result)
        {
            PingAverage = result.Received == 0
                ? (isArabic ? "انتهت المهلة" : "Timeout")
                : $"{result.AverageMs:0.0} ms";
            PingMinimum = result.Received == 0 ? "—" : $"{result.MinimumMs} ms";
            PingMaximum = result.Received == 0 ? "—" : $"{result.MaximumMs} ms";
            PingJitter = result.Received < 2 ? "—" : $"{result.JitterMs:0.0} ms";
            PingLoss = $"{result.PacketLossPercent:0.#}%";
            PingStatus = isArabic
                ? $"{result.Host} • وصل {result.Received} من أصل {result.Sent} ردود"
                : $"{result.Host} • {result.Received}/{result.Sent} replies";
            PingInsight = FormatPingInsight(result, isArabic);
        }
        else if (!IsPingRunning)
        {
            PingStatus = isArabic
                ? "أدخل عنوان خادم اللعبة أو اسمه للحصول على نتيجة أقرب لواقع اللعب."
                : "Enter your game server IP/host for the most relevant result.";
            PingInsight = isArabic
                ? "يقيس اختبار Ping زمن الوصول إلى العنوان المحدد. لا يستطيع البرنامج إجبار خادم اللعبة أو شركة الإنترنت على تقليل زمن الاستجابة."
                : "A ping test measures the route to the selected host. It cannot force the game server or ISP to reduce latency.";
        }

        OnPropertyChanged(nameof(PingHost));
        OnPropertyChanged(nameof(CurrentApplicationsInfoText));
        OnPropertyChanged(nameof(CurrentApplicationsEmptyText));
        OnPropertyChanged(nameof(MonthlyApplicationsEmptyText));
        UpdateCommandStates();
    }

    private void ApplySnapshot(NetworkUsageSnapshot snapshot)
    {
        if (snapshot.ActiveAdapterCount == 0)
        {
            var unavailable = LocalizationManager.Instance.IsArabic ? "لم يتم العثور على محول شبكة نشط" : "No active adapter";
            DownloadSpeed = unavailable;
            UploadSpeed = unavailable;
        }
        else if (!snapshot.HasAdapterRateSample)
        {
            var measuring = LocalizationManager.Instance.IsArabic ? "جارٍ القياس…" : "Measuring…";
            DownloadSpeed = measuring;
            UploadSpeed = measuring;
        }
        else
        {
            DownloadSpeed = FormatRate(snapshot.DownloadBytesPerSecond);
            UploadSpeed = FormatRate(snapshot.UploadBytesPerSecond);
        }
        MonthDownload = HistoryEntry.FormatBytes(snapshot.Last30DaysDownloadedBytes);
        MonthUpload = HistoryEntry.FormatBytes(snapshot.Last30DaysUploadedBytes);
        MonthTotal = HistoryEntry.FormatBytes(SafeAdd(snapshot.Last30DaysDownloadedBytes, snapshot.Last30DaysUploadedBytes));
        var resetIsWithinRollingWindow = snapshot.UsageResetAtLocal.HasValue
            && snapshot.UsageResetAtLocal.Value > DateTime.Now.AddDays(-30);
        HistoryTitle = resetIsWithinRollingWindow
            ? (LocalizationManager.Instance.IsArabic ? "استهلاك الإنترنت منذ إعادة الضبط" : "NETWORK USAGE SINCE RESET")
            : LocalizationManager.Instance.Translate("Last 30 days — data usage");
        IsWindowsHistoryAvailable = snapshot.IsWindowsHistoryAvailable;
        OnPropertyChanged(nameof(IsWindowsHistoryAvailable));
        if (snapshot.IsWindowsHistoryAvailable)
        {
            if (snapshot.FirstRecordedDate == DateTime.MinValue)
            {
                HistoryRange = resetIsWithinRollingWindow
                    ? (LocalizationManager.Instance.IsArabic
                        ? $"تمت إعادة الضبط في {snapshot.UsageResetAtLocal:dd MMM yyyy HH:mm}. لا توجد بيانات أحدث من وقت إعادة الضبط حتى الآن."
                        : $"Reset on {snapshot.UsageResetAtLocal:dd MMM yyyy HH:mm}. No newer usage records are available yet.")
                    : (LocalizationManager.Instance.IsArabic
                        ? "تمت قراءة سجل Windows بنجاح، لكن لا توجد بيانات استخدام تطبيقات في آخر 30 يومًا. يُحدّث Windows هذا السجل عادةً على دفعات تقارب الساعة."
                        : "Windows history was read successfully, but it contains no per-app records for the last 30 days. Windows updates this history in hourly batches.");
            }
            else
            {
                HistoryRange = resetIsWithinRollingWindow
                    ? (LocalizationManager.Instance.IsArabic
                        ? $"المصدر: سجل Windows • محول الشبكة: {snapshot.HistoryInterfaceName} • منذ إعادة الضبط في {snapshot.UsageResetAtLocal:dd MMM yyyy HH:mm} • آخر سجل: {snapshot.LastRecordedDate:dd MMM yyyy}"
                        : $"Source: Windows history • Adapter: {snapshot.HistoryInterfaceName} • Since reset on {snapshot.UsageResetAtLocal:dd MMM yyyy HH:mm} • latest record: {snapshot.LastRecordedDate:dd MMM yyyy}")
                    : (LocalizationManager.Instance.IsArabic
                        ? $"المصدر: سجل Windows • محول الشبكة: {snapshot.HistoryInterfaceName} • من {snapshot.FirstRecordedDate:dd MMM yyyy} إلى {snapshot.LastRecordedDate:dd MMM yyyy} • آخر 30 يومًا"
                        : $"Source: Windows history • Adapter: {snapshot.HistoryInterfaceName} • {snapshot.FirstRecordedDate:dd MMM yyyy} to {snapshot.LastRecordedDate:dd MMM yyyy} • last 30 days");
            }
        }
        else if (snapshot.FirstRecordedDate != DateTime.MinValue)
        {
            HistoryRange = LocalizationManager.Instance.IsArabic
                ? $"المعروض حاليًا: سجل DarkClean المحلي • {snapshot.FirstRecordedDate:dd MMM yyyy} – {snapshot.LastRecordedDate:dd MMM yyyy}. تعذر قراءة سجل Windows: {snapshot.HistoryStatus}"
                : $"Currently showing DarkClean's local session history • {snapshot.FirstRecordedDate:dd MMM yyyy} to {snapshot.LastRecordedDate:dd MMM yyyy}. Windows history unavailable: {snapshot.HistoryStatus}";
        }
        else
        {
            HistoryRange = LocalizationManager.Instance.IsArabic
                ? $"لم يتمكن DarkClean من قراءة سجل Windows. قد تحتاج إلى تشغيله كمسؤول. التفاصيل: {snapshot.HistoryStatus}"
                : $"DarkClean could not read Windows history. Run as Administrator if access is denied. Details: {snapshot.HistoryStatus}";
        }

        CurrentApplications.Clear();
        foreach (var app in snapshot.ActiveProcesses) CurrentApplications.Add(app);
        MonthlyApplications.Clear();
        foreach (var app in snapshot.TopApplications) MonthlyApplications.Add(app);
        OnPropertyChanged(nameof(IsCurrentApplicationsEmpty));
        OnPropertyChanged(nameof(IsMonthlyApplicationsEmpty));
        OnPropertyChanged(nameof(CurrentApplicationsInfoText));
        OnPropertyChanged(nameof(CurrentApplicationsEmptyText));
        OnPropertyChanged(nameof(MonthlyApplicationsEmptyText));
    }


    private static string FormatTraceStatus(string status)
    {
        if (!LocalizationManager.Instance.IsArabic) return status;
        if (status.StartsWith("Per-application TCP/UDP monitoring is active", StringComparison.OrdinalIgnoreCase))
            return "مراقبة حركة TCP/UDP لكل تطبيق مفعّلة عبر أدوات تتبع Windows.";
        if (status.StartsWith("Device-wide monitoring is active", StringComparison.OrdinalIgnoreCase))
            return "مراقبة إجمالي استهلاك الجهاز مفعّلة. تعذر تفعيل تفاصيل كل تطبيق: " + status[(status.IndexOf(':') + 1)..].Trim();
        if (status.StartsWith("Monitoring stopped", StringComparison.OrdinalIgnoreCase))
            return "تم إيقاف المراقبة. لا يزال السجل السابق متاحًا.";
        return status;
    }

    private static string FormatPingInsight(PingTestResult result, bool isArabic)
    {
        if (isArabic)
        {
            if (result.Received == 0) return "لم يصل أي رد. قد يحجب الخادم طلبات Ping، أو يكون غير متاح، أو قد يكون الاتصال بالإنترنت منقطعًا.";
            if (result.Received < result.Sent) return $"فُقدت {result.Sent - result.Received} من أصل {result.Sent} حزم. قارن نتيجة البوابة المحلية بعنوان خادم اللعبة قبل تغيير الإعدادات.";
            if (result.JitterMs >= 20) return "زمن الاستجابة متذبذب. افحص جودة إشارة Wi‑Fi وتأكد من عدم وجود رفع أو تنزيل كثيف في الخلفية.";
            if (result.AverageMs >= 100) return "زمن الاستجابة إلى هذا العنوان مرتفع. اختبر البوابة المحلية ثم قارن النتيجة بخادم اللعبة الفعلي وبشبكة أخرى.";
            return "لم يظهر فقد للحزم في هذا الاختبار القصير. اختبر عنوان خادم اللعبة نفسه للحصول على نتيجة أدق للألعاب.";
        }
        return result.Summary;
    }

    private static string FormatRate(double value)
    {
        if (!double.IsFinite(value) || value <= 0) return "0 B/s";
        if (value < 1024) return $"{value:0.##} B/s";
        var units = new[] { "KB/s", "MB/s", "GB/s", "TB/s" };
        var scaled = value;
        foreach (var unit in units)
        {
            scaled /= 1024d;
            if (scaled < 1024d || unit == units[^1]) return $"{scaled:0.##} {unit}";
        }
        return $"{value:0.##} B/s";
    }
    private static long SafeAdd(long a, long b) => a > long.MaxValue - b ? long.MaxValue : a + b;


    private void UpdateCommandStates()
    {
        PingCommand.RaiseCanExecuteChanged();
        RefreshCommand.RaiseCanExecuteChanged();
    }

    public void Dispose()
    {
        _timer.Stop();
        _monitor.Dispose();
    }
}
