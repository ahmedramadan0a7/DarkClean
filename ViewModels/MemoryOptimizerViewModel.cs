using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows.Threading;
using System.Windows;
using DarkClean.Helpers;
using DarkClean.Models;
using DarkClean.Services;

namespace DarkClean.ViewModels;

public sealed class MemoryOptimizerViewModel : ObservableObject, IDisposable
{
    private readonly ProcessMonitorService _processes;
    private readonly MemoryStatusService _memory;
    private readonly DialogService _dialogs;
    private readonly StandbyListService _standby;
    private readonly SystemFileCacheService _fileCache = new();
    private readonly DispatcherTimer _timer;
    private MemoryStatusSnapshot _snapshot = new(0, 0, 0, 0);
    private bool _isBusy;
    private bool _silentHotkeyRun;
    private string _status = LocalizationManager.Instance.IsArabic ? "جارٍ قراءة حالة الذاكرة من Windows…" : "Reading Windows memory status…";
    private string _operationSummary = string.Empty;
    private string _details = string.Empty;
    private long _lastFreedBytes;
    private bool _elevationPromptShown;
    private bool _lastPassNeedsAdmin;
    // Trimming very small processes frees almost nothing but still costs page faults later,
    // so the pass skips them; everything above this is trimmed.
    private const long MinTrimBytes = 16L * 1024 * 1024;

    public MemoryOptimizerViewModel(ProcessMonitorService processes, MemoryStatusService memory, DialogService dialogs,
        StandbyListService standby)
    {
        _processes = processes;
        _memory = memory;
        _dialogs = dialogs;
        _standby = standby;
        Items = new ObservableCollection<MemoryProcessItemViewModel>();
        RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => !IsBusy);
        FreeUpRamCommand = new AsyncRelayCommand(FreeUpRamAsync, () => !IsBusy);
        OptimizeNowCommand = new AsyncRelayCommand(OptimizeNowAsync, () => !IsBusy);
        PurgeStandbyCommand = new AsyncRelayCommand(PurgeStandbyAsync, () => !IsBusy);
        OptimizeCommand = new AsyncRelayCommand(OptimizeSelectedAsync, () => !IsBusy && SelectedCount > 0);
        SelectEligibleCommand = new RelayCommand(_ => SelectEligible(), _ => !IsBusy && EligibleCount > 0);
        ClearSelectionCommand = new RelayCommand(_ => ClearSelection(), _ => !IsBusy && SelectedCount > 0);
        OpenWiseWebsiteCommand = new RelayCommand(_ => OpenWiseWebsite());

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        _timer.Tick += async (_, _) => await RefreshMemoryStatusAsync();
    }

    public void StartLiveRefresh()
    {
        if (_timer.IsEnabled) return;
        _timer.Start();
        _ = RefreshAsync();
    }

    public void StopLiveRefresh() => _timer.Stop();

    public ObservableCollection<MemoryProcessItemViewModel> Items { get; }
    public AsyncRelayCommand RefreshCommand { get; }
    public AsyncRelayCommand FreeUpRamCommand { get; }
    public AsyncRelayCommand OptimizeNowCommand { get; }
    public AsyncRelayCommand PurgeStandbyCommand { get; }
    public AsyncRelayCommand OptimizeCommand { get; }
    public RelayCommand SelectEligibleCommand { get; }
    public RelayCommand ClearSelectionCommand { get; }
    public RelayCommand OpenWiseWebsiteCommand { get; }

    public string TotalMemoryText => _snapshot.TotalText;
    public string UsedMemoryText => _snapshot.UsedText;
    public string AvailableMemoryText => _snapshot.AvailableText;
    public string UsageText => _snapshot.UsageText;
    public string CachedMemoryText => _snapshot.CachedText;
    public double UsagePercent => _snapshot.UsagePercent;
    public int EligibleCount => Items.Count(x => x.CanOptimize);
    public int SelectedCount => Items.Count(x => x.IsSelected && x.CanOptimize);
    public string SelectedCountText => LocalizationManager.Instance.IsArabic ? $"المحدد: {SelectedCount:N0}" : $"Selected: {SelectedCount:N0}";
    public string SelectedMemorySummaryText => LocalizationManager.Instance.IsArabic ? $"حجم الذاكرة للعمليات المحددة: {SelectedMemoryText}" : $"Selected working set: {SelectedMemoryText}";
    public string SelectedMemoryText => HistoryEntry.FormatBytes(Items.Where(x => x.IsSelected && x.CanOptimize).Sum(x => x.MemoryBytes));
    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                RefreshCommand.RaiseCanExecuteChanged();
                FreeUpRamCommand.RaiseCanExecuteChanged();
                OptimizeNowCommand.RaiseCanExecuteChanged();
                PurgeStandbyCommand.RaiseCanExecuteChanged();
                OptimizeCommand.RaiseCanExecuteChanged();
                SelectEligibleCommand.RaiseCanExecuteChanged();
                ClearSelectionCommand.RaiseCanExecuteChanged();
            }
        }
    }
    public string Status { get => _status; private set => SetProperty(ref _status, value); }
    public string OperationSummary { get => _operationSummary; private set => SetProperty(ref _operationSummary, value); }
    public string Details { get => _details; private set => SetProperty(ref _details, value); }

    private async Task RefreshMemoryStatusAsync()
    {
        if (IsBusy) return;
        try
        {
            _snapshot = await Task.Run(_memory.GetSnapshot);
            OnPropertyChanged(nameof(TotalMemoryText));
            OnPropertyChanged(nameof(UsedMemoryText));
            OnPropertyChanged(nameof(AvailableMemoryText));
            OnPropertyChanged(nameof(UsageText));
            OnPropertyChanged(nameof(UsagePercent));
        OnPropertyChanged(nameof(CachedMemoryText));
            OnPropertyChanged(nameof(CachedMemoryText));
        }
        catch (Exception ex)
        {
            Status = (LocalizationManager.Instance.IsArabic ? "تنبيه في قراءة الذاكرة: " : "Memory status warning: ") + ex.Message;
        }
    }

    public async Task RefreshAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            var selectedIds = Items.Where(x => x.IsSelected).Select(x => x.ProcessId).ToHashSet();
            var statusTask = Task.Run(_memory.GetSnapshot);
            var processTask = _processes.GetProcessesAsync();
            await Task.WhenAll(statusTask, processTask);
            _snapshot = await statusTask;
            OnPropertyChanged(nameof(TotalMemoryText));
            OnPropertyChanged(nameof(UsedMemoryText));
            OnPropertyChanged(nameof(AvailableMemoryText));
            OnPropertyChanged(nameof(UsageText));
            OnPropertyChanged(nameof(UsagePercent));
        OnPropertyChanged(nameof(CachedMemoryText));
            OnPropertyChanged(nameof(CachedMemoryText));

            Items.Clear();
            foreach (var item in (await processTask)
                .Where(x => x.ProcessId != Environment.ProcessId)
                .OrderByDescending(x => x.MemoryBytes)
                .Select(x => new MemoryProcessItemViewModel(x, selectedIds.Contains(x.ProcessId))))
            {
                item.PropertyChanged += OnItemPropertyChanged;
                Items.Add(item);
            }
            NotifySelection();
            Status = LocalizationManager.Instance.IsArabic
                ? $"مراقبة الذاكرة • آخر تحديث {DateTime.Now:HH:mm:ss} • يتم تحديث البيانات كل 5 ثوانٍ"
                : $"Memory monitor • Updated {DateTime.Now:HH:mm:ss} • Refreshes every 5 seconds";
        }
        catch (Exception ex)
        {
            Status = (LocalizationManager.Instance.IsArabic ? "تنبيه في مراقبة الذاكرة: " : "Memory monitor warning: ") + ex.Message;
        }
        finally { IsBusy = false; }
    }

    private void OnItemPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MemoryProcessItemViewModel.IsSelected)) NotifySelection();
    }

    private void NotifySelection()
    {
        OnPropertyChanged(nameof(EligibleCount));
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(SelectedCountText));
        OnPropertyChanged(nameof(SelectedMemorySummaryText));
        OnPropertyChanged(nameof(SelectedMemoryText));
        FreeUpRamCommand.RaiseCanExecuteChanged();
        OptimizeCommand.RaiseCanExecuteChanged();
        SelectEligibleCommand.RaiseCanExecuteChanged();
        ClearSelectionCommand.RaiseCanExecuteChanged();
    }

    private void SelectEligible()
    {
        foreach (var item in Items.Where(x => x.CanOptimize)) item.IsSelected = true;
        NotifySelection();
    }

    private void ClearSelection()
    {
        foreach (var item in Items) item.IsSelected = false;
        NotifySelection();
    }

    public async Task<string> ExecuteFreeUpRamFromHotkeyAsync()
    {
        if (IsBusy) return string.Empty;
        _silentHotkeyRun = true;
        try
        {
            await RefreshAsync();
            var candidates = Items.Where(x => x.CanOptimize && x.MemoryBytes >= MinTrimBytes).ToArray();
            await RunFreeUpRamPassAsync(candidates);
            return BuildShortSummary();
        }
        catch (Exception)
        {
            return LocalizationManager.Instance.IsArabic
                ? "تعذر إكمال تحسين الذاكرة."
                : "Memory optimization did not complete.";
        }
        finally { _silentHotkeyRun = false; }
    }

    /// <summary>
    /// The pass the automatic watchdog runs: the same work as Free Up RAM, with no dialogs and no
    /// settings chatter, returning what happened so the watchdog can log and report it.
    /// </summary>
    public async Task<AutoMemoryPassResult> RunAutomaticPassAsync()
    {
        if (IsBusy) return new AutoMemoryPassResult(false, false, 0, string.Empty);
        _silentHotkeyRun = true;
        try
        {
            await RefreshAsync();
            var candidates = Items.Where(x => x.CanOptimize && x.MemoryBytes >= MinTrimBytes).ToArray();
            await RunFreeUpRamPassAsync(candidates);
            return new AutoMemoryPassResult(true, _lastPassNeedsAdmin, _lastFreedBytes, BuildShortSummary());
        }
        catch (Exception)
        {
            return new AutoMemoryPassResult(false, false, 0, string.Empty);
        }
        finally { _silentHotkeyRun = false; }
    }

    /// <summary>One short line for the tray notification: only what the pass actually did.</summary>
    private string BuildShortSummary()
    {
        var isArabic = LocalizationManager.Instance.IsArabic;
        if (_lastFreedBytes <= 0)
            return isArabic
                ? "تحسين الذاكرة خلص، مفيش فرق ملحوظ في المتاح."
                : "Memory pass finished with no noticeable change in available RAM.";
        return isArabic
            ? $"تم تحرير {HistoryEntry.FormatBytes(_lastFreedBytes)} من الذاكرة"
            : $"Freed {HistoryEntry.FormatBytes(_lastFreedBytes)} of RAM";
    }

    /// <summary>
    /// Drops the standby page list, which is what Windows counts as cached memory in Task Manager.
    /// Clean cached pages are released, so Available RAM rises without touching any app.
    /// </summary>
    private async Task PurgeStandbyAsync()
    {
        if (IsBusy) return;
        var isArabic = LocalizationManager.Instance.IsArabic;
        IsBusy = true;
        OperationSummary = string.Empty;
        Details = string.Empty;
        Status = isArabic ? "جارٍ تفريغ كاش الرامات (قائمة Standby)…" : "Purging cached RAM (standby list)…";
        try
        {
            var before = _memory.GetSnapshot();
            var result = await Task.Run(_standby.Purge);
            await Task.Delay(500);
            var after = _memory.GetSnapshot();
            _snapshot = after;
            OnPropertyChanged(nameof(TotalMemoryText));
            OnPropertyChanged(nameof(UsedMemoryText));
            OnPropertyChanged(nameof(AvailableMemoryText));
            OnPropertyChanged(nameof(UsageText));
            OnPropertyChanged(nameof(UsagePercent));
            OnPropertyChanged(nameof(CachedMemoryText));

            if (result.Success)
            {
                OperationSummary = isArabic
                    ? $"كاش الرامات: {before.CachedText} ← {after.CachedText}. المتاح زاد {HistoryEntry.FormatBytes(Math.Max(0, after.AvailablePhysicalBytes - before.AvailablePhysicalBytes))}."
                    : $"Cached RAM: {before.CachedText} → {after.CachedText}. Available RAM increased by {HistoryEntry.FormatBytes(Math.Max(0, after.AvailablePhysicalBytes - before.AvailablePhysicalBytes))}.";
                Status = isArabic
                    ? "تم تفريغ كاش الرامات. Windows هيرجع يستخدم الكاش تدريجيًا مع الاستخدام العادي."
                    : "Cached RAM purged. Windows will rebuild the cache as you keep working.";
            }
            else
            {
                OperationSummary = isArabic
                    ? "تعذر تفريغ كاش الرامات."
                    : "Could not purge cached RAM.";
                Details = result.Message;
                Status = isArabic ? "المحاولة لم تكتمل. راجع التفاصيل أدناه." : "The attempt did not complete. See the details below.";

                if (result.RequiresAdministrator && !_silentHotkeyRun)
                {
                    IsBusy = false;
                    var question = isArabic
                        ? "تفريغ كاش الرامات محتاج صلاحية مسؤول. تحب أعيد تشغيل DarkClean كمسؤول؟"
                        : "Purging cached RAM needs administrator rights. Restart DarkClean as Administrator?";
                    if (_dialogs.Confirm(isArabic ? "مطلوب إذن المسؤول" : "Administrator permission required", question))
                    {
                        if (ElevationHelper.TryRestartAsAdministrator())
                        {
                            if (Application.Current is App app) app.RequestShutdown();
                            else Application.Current.Shutdown();
                        }
                        else Status = isArabic ? "لم تتم إعادة التشغيل بصلاحية المسؤول." : "Administrator restart was not completed.";
                    }
                }
            }

            await RefreshAsyncAfterOperation();
        }
        catch (Exception ex)
        {
            Status = isArabic ? "تعذر تفريغ كاش الرامات." : "Cached RAM purge failed.";
            if (!_silentHotkeyRun)
                _dialogs.Error(isArabic ? "خطأ في تفريغ الكاش" : "Cache purge error", ex.Message);
        }
        finally { IsBusy = false; }
    }

    /// <summary>
    /// The full pass a dedicated memory optimizer runs: trim the working sets of eligible apps,
    /// purge the Windows standby page list, then report what Windows actually released
    /// instead of a made-up figure.
    /// </summary>
    private async Task OptimizeNowAsync()
    {
        if (IsBusy) return;
        var isArabic = LocalizationManager.Instance.IsArabic;
        await RefreshAsync();

        IsBusy = true;
        OperationSummary = string.Empty;
        Details = string.Empty;
        Status = isArabic
            ? "جارٍ التحسين: تقليل الأجزاء المقيمة وتفريغ قائمة Standby…"
            : "Optimizing: trimming working sets and purging standby pages…";
        try
        {
            var before = _memory.GetSnapshot();

            // Purge the standby list first: dropping cached pages costs no CPU, while trimming
            // afterwards leaves the trimmed pages in standby so apps fault them back in cheaply
            // instead of reading them from disk.
            var standby = await Task.Run(_standby.Purge);
            var fileCache = await Task.Run(_fileCache.Trim);

            var candidates = Items.Where(x => x.CanOptimize && x.MemoryBytes >= MinTrimBytes).ToArray();
            var results = await _processes.TrimWorkingSetsAsync(candidates.Select(x => x.Process).ToArray());
            var trimmed = results.Count(result => result.Success);
            var trimmedBytes = results.Where(result => result.Success).Sum(result => result.EstimatedBytesTrimmed);
            await Task.Delay(700);

            var after = _memory.GetSnapshot();
            _snapshot = after;
            OnPropertyChanged(nameof(TotalMemoryText));
            OnPropertyChanged(nameof(UsedMemoryText));
            OnPropertyChanged(nameof(AvailableMemoryText));
            OnPropertyChanged(nameof(UsageText));
            OnPropertyChanged(nameof(UsagePercent));
        OnPropertyChanged(nameof(CachedMemoryText));
            OnPropertyChanged(nameof(CachedMemoryText));

            var freed = after.AvailablePhysicalBytes - before.AvailablePhysicalBytes;
            OperationSummary = isArabic
                ? $"قبل: مستخدم {before.UsedText} ({before.UsageText}) — بعد: مستخدم {after.UsedText} ({after.UsageText}). الذاكرة المتاحة {(freed >= 0 ? "زادت" : "قلّت")} {HistoryEntry.FormatBytes(Math.Abs(freed))}."
                : $"Before: {before.UsedText} used ({before.UsageText}) — after: {after.UsedText} used ({after.UsageText}). Available RAM {(freed >= 0 ? "increased" : "decreased")} by {HistoryEntry.FormatBytes(Math.Abs(freed))}.";

            var steps = new List<string>
            {
                isArabic
                    ? $"تقليل الأجزاء المقيمة: {trimmed:N0} من {candidates.Length:N0} تطبيقًا (انخفاض تقديري {HistoryEntry.FormatBytes(trimmedBytes)})"
                    : $"Working-set trim: {trimmed:N0} of {candidates.Length:N0} app(s) (about {HistoryEntry.FormatBytes(trimmedBytes)} released)",
                (isArabic ? "قائمة Standby: " : "Standby list: ") + (standby.Success
                    ? (isArabic ? "تم تفريغها" : "purged")
                    : (isArabic ? "لم تُفرَّغ — " : "not purged — ") + standby.Message),
                (isArabic ? "كاش ملفات النظام: " : "System file cache: ") + (fileCache.Success
                    ? (isArabic ? "تم تقليمه" : "trimmed")
                    : (isArabic ? "لم يُقلَّم — " : "not trimmed — ") + fileCache.Message)
            };
            Details = string.Join(Environment.NewLine, steps);
            Status = isArabic
                ? "انتهى التحسين. الأرقام دي من Windows نفسه بعد العملية، مش تقدير من البرنامج."
                : "Optimization finished. These figures come from Windows after the pass, not from an estimate.";

            await RefreshAsyncAfterOperation();

            if ((standby.RequiresAdministrator || fileCache.RequiresAdministrator) && !_silentHotkeyRun)
            {
                var question = isArabic
                    ? "تفريغ قائمة Standby محتاج صلاحية مسؤول. تحب أعيد تشغيل DarkClean كمسؤول وأعمل التحسين الكامل؟"
                    : "Purging the standby list needs administrator rights. Restart DarkClean as Administrator and run the full pass?";
                IsBusy = false;
                if (_dialogs.Confirm(isArabic ? "مطلوب إذن المسؤول" : "Administrator permission required", question))
                {
                    if (ElevationHelper.TryRestartAsAdministrator())
                    {
                        if (Application.Current is App app) app.RequestShutdown();
                        else Application.Current.Shutdown();
                    }
                    else Status = isArabic ? "لم تتم إعادة التشغيل بصلاحية المسؤول." : "Administrator restart was not completed.";
                }
            }
        }
        catch (Exception ex)
        {
            Status = isArabic ? "تعذر إكمال التحسين الكامل للذاكرة." : "The full memory optimization did not complete.";
            if (!_silentHotkeyRun)
                _dialogs.Error(isArabic ? "خطأ في تحسين الذاكرة" : "Memory optimization error", ex.Message);
        }
        finally { IsBusy = false; }
    }

    private async Task FreeUpRamAsync()
    {
        if (IsBusy) return;
        // Refresh process classification and memory figures immediately before the one-click action.
        await RefreshAsync();
        var candidates = Items.Where(x => x.CanOptimize && x.MemoryBytes >= MinTrimBytes).ToArray();
        await RunFreeUpRamPassAsync(candidates);
    }

    /// <summary>
    /// The one-click pass used by the button and the global shortcut. It does what a dedicated
    /// memory optimizer does, in the order that actually moves the figure Windows reports:
    /// trim the eligible working sets, drop the standby page list, trim the system file cache,
    /// then show what Windows itself reports before and after instead of an estimate.
    /// Trimming alone barely moves "Available", because the released pages land on the standby
    /// list, which is why the earlier version looked weaker than Wise Memory Optimizer.
    /// </summary>
    private async Task RunFreeUpRamPassAsync(MemoryProcessItemViewModel[] candidates)
    {
        var isArabic = LocalizationManager.Instance.IsArabic;
        IsBusy = true;
        OperationSummary = string.Empty;
        Details = string.Empty;
        Status = isArabic
            ? "جارٍ تحرير الذاكرة: تقليل الأجزاء المقيمة، تفريغ قائمة Standby، وتقليم كاش ملفات النظام…"
            : "Freeing RAM: trimming working sets, purging the standby list and trimming the system file cache…";
        try
        {
            var before = _memory.GetSnapshot();

            var results = new List<WorkingSetTrimResult>();
            if (candidates.Length > 0)
                results.AddRange(await _processes.TrimWorkingSetsAsync(candidates.Select(x => x.Process).ToArray()));
            var trimmed = results.Count(result => result.Success);
            var trimmedBytes = results.Where(result => result.Success).Sum(result => result.EstimatedBytesTrimmed);

            var standby = await Task.Run(_standby.Purge);
            var fileCache = await Task.Run(_fileCache.Trim);
            _lastPassNeedsAdmin = standby.RequiresAdministrator || fileCache.RequiresAdministrator;

            // Give Windows a moment to move the released pages before reading the counters again.
            await Task.Delay(900);
            var after = _memory.GetSnapshot();
            _snapshot = after;
            NotifyMemoryStatusChanged();

            var freed = after.AvailablePhysicalBytes - before.AvailablePhysicalBytes;
            _lastFreedBytes = freed;
            var changeText = isArabic
                ? (freed > 0 ? $"زاد المتاح {HistoryEntry.FormatBytes(Math.Abs(freed))}"
                    : freed < 0 ? $"انخفض المتاح {HistoryEntry.FormatBytes(Math.Abs(freed))}" : "مفيش تغير ملحوظ في المتاح")
                : (freed > 0 ? $"+{HistoryEntry.FormatBytes(Math.Abs(freed))} available"
                    : freed < 0 ? $"-{HistoryEntry.FormatBytes(Math.Abs(freed))} available" : "no measurable change in available RAM");
            OperationSummary = isArabic
                ? $"قبل: مستخدم {before.UsedText} ({before.UsageText}) — بعد: مستخدم {after.UsedText} ({after.UsageText}). {changeText}."
                : $"Before: {before.UsedText} used ({before.UsageText}) — after: {after.UsedText} used ({after.UsageText}). {changeText}.";

            var steps = new List<string>
            {
                isArabic
                    ? $"تقليل الأجزاء المقيمة: {trimmed:N0} من {candidates.Length:N0} تطبيقًا (انخفاض تقديري {HistoryEntry.FormatBytes(trimmedBytes)})"
                    : $"Working-set trim: {trimmed:N0} of {candidates.Length:N0} app(s) (about {HistoryEntry.FormatBytes(trimmedBytes)} released)",
                (isArabic ? "قائمة Standby: " : "Standby list: ") + (standby.Success
                    ? (isArabic ? $"تم تفريغها ({before.CachedText} ← {after.CachedText})" : $"purged ({before.CachedText} → {after.CachedText})")
                    : (isArabic ? "لم تُفرَّغ — " : "not purged — ") + standby.Message),
                (isArabic ? "كاش ملفات النظام: " : "System file cache: ") + (fileCache.Success
                    ? (isArabic ? "تم تقليمه" : "trimmed")
                    : (isArabic ? "لم يُقلَّم — " : "not trimmed — ") + fileCache.Message)
            };
            Details = string.Join(Environment.NewLine, steps);
            Status = isArabic
                ? "انتهى تحرير الذاكرة. الأرقام دي من Windows نفسه بعد العملية، مش تقدير من البرنامج."
                : "Free Up RAM finished. These figures come from Windows after the pass, not from an estimate.";

            await RefreshAsyncAfterOperation();

            if ((standby.RequiresAdministrator || fileCache.RequiresAdministrator) && !_silentHotkeyRun)
                PromptForElevation(isArabic);
        }
        catch (Exception ex)
        {
            Status = isArabic ? "تعذر إكمال تحرير الذاكرة." : "Free Up RAM did not complete.";
            if (!_silentHotkeyRun) _dialogs.Error(isArabic ? "خطأ في تحرير الذاكرة" : "Free Up RAM error", ex.Message);
        }
        finally { IsBusy = false; }
    }

    /// <summary>
    /// Without administrator rights Windows refuses the standby purge and the file-cache trim,
    /// which is where most of the released RAM comes from. Offer the elevated restart once per
    /// session instead of quietly reporting a pass that could not run its two biggest steps.
    /// </summary>
    private void PromptForElevation(bool isArabic)
    {
        if (_elevationPromptShown) return;
        _elevationPromptShown = true;
        IsBusy = false;
        var question = isArabic
            ? "أكبر جزء من تحرير الذاكرة — تفريغ قائمة Standby وتقليم كاش ملفات النظام — محتاج صلاحية مسؤول. تحب أعيد تشغيل DarkClean كمسؤول؟"
            : "The biggest part of freeing RAM (the standby purge and the system file cache trim) needs administrator rights. Restart DarkClean as Administrator?";
        if (!_dialogs.Confirm(isArabic ? "مطلوب إذن المسؤول" : "Administrator permission required", question)) return;
        if (ElevationHelper.TryRestartAsAdministrator())
        {
            if (Application.Current is App app) app.RequestShutdown();
            else Application.Current.Shutdown();
        }
        else Status = isArabic ? "لم تتم إعادة التشغيل بصلاحية المسؤول." : "Administrator restart was not completed.";
    }

    private void NotifyMemoryStatusChanged()
    {
        OnPropertyChanged(nameof(TotalMemoryText));
        OnPropertyChanged(nameof(UsedMemoryText));
        OnPropertyChanged(nameof(AvailableMemoryText));
        OnPropertyChanged(nameof(UsageText));
        OnPropertyChanged(nameof(UsagePercent));
        OnPropertyChanged(nameof(CachedMemoryText));
    }

    private async Task OptimizeSelectedAsync()
    {
        var selected = Items.Where(x => x.IsSelected && x.CanOptimize).ToArray();
        if (selected.Length == 0)
        {
            _dialogs.Info(LocalizationManager.Instance.IsArabic ? "لم تحدد أي تطبيق" : "No applications selected",
                LocalizationManager.Instance.IsArabic ? "حدد تطبيقًا خارجيًا واحدًا أو أكثر بعد التحقق من بياناته." : "Select one or more verified third-party applications first.");
            return;
        }

        await RunOptimizationAsync(selected, isFreeUpRam: false);
    }

    private async Task RunOptimizationAsync(MemoryProcessItemViewModel[] selected, bool isFreeUpRam)
    {
        // Free Up RAM is intentionally a one-click action: the user explicitly invoked
        // the command (button or configured hotkey), so do not interrupt it with a modal dialog.
        // The more targeted "Optimize selected" action keeps its confirmation because it can
        // affect a user-curated set of individual applications.
        var isArabic = LocalizationManager.Instance.IsArabic;
        if (!isFreeUpRam)
        {
            var selectedBytes = selected.Sum(x => x.MemoryBytes);
            var warning = isArabic
                ? "سيطلب DarkClean من Windows تقليل الجزء المقيم في الذاكرة من التطبيقات الخارجية التي اجتازت التحقق من مسار التشغيل والخدمات. لن يغلق البرنامج أو يحذف بياناته أو يمسح ذاكرة النظام. قد ينقل Windows بعض البيانات إلى الذاكرة الافتراضية، وقد تلاحظ بطئًا مؤقتًا عند فتح التطبيق مجددًا. لا يضمن هذا الإجراء زيادة الذاكرة المتاحة؛ فـWindows يدير الذاكرة تلقائيًا."
                : "DarkClean asks Windows to trim the resident working sets of third-party background processes that pass the executable-path and Windows-service checks. It does not close apps, delete data, or clear Windows' system cache. Windows may page data out, so apps can stutter briefly when used again. This is not guaranteed to increase Available RAM; Windows normally manages memory itself.";
            var confirmText = isArabic
                ? $"عدد التطبيقات المحددة: {selected.Length:N0}\nحجم الذاكرة الحالي لها: {HistoryEntry.FormatBytes(selectedBytes)}\n\n{warning}\n\nهل تريد المتابعة؟"
                : $"Selected applications: {selected.Length:N0}\nTheir current combined working set: {HistoryEntry.FormatBytes(selectedBytes)}\n\n{warning}\n\nContinue?";
            if (!_dialogs.Confirm(isArabic ? "تأكيد تحسين الذاكرة" : "Confirm Memory Optimization", confirmText)) return;
        }

        var isArabicStatus = LocalizationManager.Instance.IsArabic;
        IsBusy = true;
        OperationSummary = string.Empty;
        Details = string.Empty;
        Status = isArabicStatus
            ? (isFreeUpRam ? "جارٍ تحرير الذاكرة للتطبيقات المؤهلة…" : "جارٍ طلب تحسين الذاكرة للتطبيقات المحددة…")
            : (isFreeUpRam ? "Freeing memory for eligible apps…" : "Requesting safe working-set trims…");
        try
        {
            var before = _memory.GetSnapshot();
            var success = 0;
            var estimatedTrimmed = 0L;
            var messages = new List<string>();
            var results = await _processes.TrimWorkingSetsAsync(selected.Select(x => x.Process).ToArray());
            for (var index = 0; index < selected.Length && index < results.Count; index++)
            {
                var result = results[index];
                if (result.Success)
                {
                    success++;
                    estimatedTrimmed += result.EstimatedBytesTrimmed;
                }
                else messages.Add($"{selected[index].Name} (PID {selected[index].ProcessId}): {result.Message}");
            }

            await Task.Delay(500);
            var after = _memory.GetSnapshot();
            _snapshot = after;
            OnPropertyChanged(nameof(TotalMemoryText));
            OnPropertyChanged(nameof(UsedMemoryText));
            OnPropertyChanged(nameof(AvailableMemoryText));
            OnPropertyChanged(nameof(UsageText));
            OnPropertyChanged(nameof(UsagePercent));
        OnPropertyChanged(nameof(CachedMemoryText));
            OnPropertyChanged(nameof(CachedMemoryText));
            var availableChange = after.AvailablePhysicalBytes - before.AvailablePhysicalBytes;
            _lastFreedBytes = availableChange;
            var changeText = isArabic
                ? (availableChange > 0 ? $"زاد المتاح بمقدار {HistoryEntry.FormatBytes(Math.Abs(availableChange))}"
                    : availableChange < 0 ? $"انخفض المتاح بمقدار {HistoryEntry.FormatBytes(Math.Abs(availableChange))}" : "لم يظهر تغير ملحوظ في الذاكرة المتاحة")
                : (availableChange > 0 ? $"+{HistoryEntry.FormatBytes(Math.Abs(availableChange))} available"
                    : availableChange < 0 ? $"-{HistoryEntry.FormatBytes(Math.Abs(availableChange))} available" : "no measurable change in available RAM");
            OperationSummary = isArabic
                ? (isFreeUpRam ? $"انتهت محاولة تحرير الذاكرة بنجاح مع {success} من أصل {selected.Length:N0} تطبيقات مؤهلة. {changeText}." : $"اكتمل التحسين لـ {success} من أصل {selected.Length:N0} تطبيقات محددة. {changeText}.")
                : (isFreeUpRam ? $"Free Up RAM pass completed for {success} of {selected.Length:N0} eligible app(s). {changeText}." : $"Completed for {success} of {selected.Length:N0} selected app(s). {changeText}.");
            Details = messages.Count == 0
                ? (isArabic ? $"الانخفاض الفوري المقدر في الجزء المقيم من الذاكرة: {HistoryEntry.FormatBytes(estimatedTrimmed)}. هذا لا يعني تحرير المقدار نفسه من الرامات الفعلية؛ فـWindows يعيد تنظيم الذاكرة تلقائيًا." : $"Estimated working-set reduction immediately observed: {HistoryEntry.FormatBytes(estimatedTrimmed)}. This is not the same as guaranteed physical RAM freed; Windows manages the memory balance.")
                : string.Join(Environment.NewLine, messages.Take(40));
            Status = isArabic ? "انتهت محاولة التحسين. راجع التطبيقات التي تم تخطيها أدناه." : "Optimization pass finished. Review skipped applications below.";
            await RefreshAsyncAfterOperation();
        }
        catch (Exception ex)
        {
            Status = LocalizationManager.Instance.IsArabic ? "تعذر إكمال تحسين الذاكرة." : "Memory optimization failed.";
            if (!_silentHotkeyRun)
                _dialogs.Error(LocalizationManager.Instance.IsArabic ? "خطأ في تحسين الذاكرة" : "Memory optimization error", ex.Message);
        }
        finally { IsBusy = false; }
    }

    // Refresh data without changing the busy state owned by RunOptimizationAsync.
    private async Task RefreshAsyncAfterOperation()
    {
        var selectedIds = Items.Where(x => x.IsSelected).Select(x => x.ProcessId).ToHashSet();
        var statusTask = Task.Run(_memory.GetSnapshot);
        var processTask = _processes.GetProcessesAsync();
        await Task.WhenAll(statusTask, processTask);
        _snapshot = await statusTask;
        OnPropertyChanged(nameof(TotalMemoryText));
        OnPropertyChanged(nameof(UsedMemoryText));
        OnPropertyChanged(nameof(AvailableMemoryText));
        OnPropertyChanged(nameof(UsageText));
        OnPropertyChanged(nameof(UsagePercent));
        OnPropertyChanged(nameof(CachedMemoryText));
        Items.Clear();
        foreach (var item in (await processTask)
            .Where(x => x.ProcessId != Environment.ProcessId)
            .OrderByDescending(x => x.MemoryBytes)
            .Select(x => new MemoryProcessItemViewModel(x, selectedIds.Contains(x.ProcessId))))
        {
            item.PropertyChanged += OnItemPropertyChanged;
            Items.Add(item);
        }
        NotifySelection();
    }

    private static void OpenWiseWebsite()
    {
        try
        {
            Process.Start(new ProcessStartInfo("https://www.wisecleaner.com/wise-memory-optimizer.html") { UseShellExecute = true });
        }
        catch { /* The in-app optimizer remains available if a browser cannot be opened. */ }
    }

    public void NotifyLocalizationChanged()
    {
        OnPropertyChanged(nameof(SelectedCountText));
        OnPropertyChanged(nameof(SelectedMemorySummaryText));
        if (!IsBusy)
        {
            Status = LocalizationManager.Instance.IsArabic
                ? "تم تحديث لغة الواجهة. حدّث قائمة التطبيقات لعرض أحدث بيانات الذاكرة."
                : "Interface language updated. Refresh the app list for current memory data.";
            OperationSummary = string.Empty;
            Details = string.Empty;
        }
    }

    public void Dispose()
    {
        _timer.Stop();
    }
}
