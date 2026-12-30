using System.Collections.ObjectModel;
using DarkClean.Helpers;
using DarkClean.Models;
using DarkClean.Services;

namespace DarkClean.ViewModels;

public sealed class CleanerViewModel : ObservableObject
{
    private readonly CleanupService _cleanup;
    private readonly HistoryService _history;
    private readonly DialogService _dialogs;
    private readonly Func<Task> _refreshDashboard;
    private bool _isBusy;
    private bool _hasScan;
    private double _progress;
    private string _status = LocalizationManager.Instance.IsArabic ? "اختر أقسام الكاش التي تريد فحصها، ثم اضغط فحص." : "Choose the cache areas you want to inspect, then run a scan.";
    private string _operationSummary = string.Empty;
    private string _failureDetails = string.Empty;
    private string _scanWarnings = string.Empty;
    private CleanupScanResult? _lastScan;

    public CleanerViewModel(CleanupService cleanup, HistoryService history, DialogService dialogs, Func<Task> refreshDashboard)
    {
        _cleanup = cleanup;
        _history = history;
        _dialogs = dialogs;
        _refreshDashboard = refreshDashboard;
        Categories = new ObservableCollection<CleanerCategoryViewModel>(_cleanup.GetTargets().Select(t => new CleanerCategoryViewModel(t)));

        // Create commands before subscribing to category changes. WPF may push the initial
        // CheckBox state back through a two-way binding while the view is being created.
        // The previous ordering could invoke CleanCommand before it had been initialized.
        ScanCommand = new AsyncRelayCommand(ScanAsync, () => !IsBusy);
        CleanCommand = new AsyncRelayCommand(CleanAsync, () => !IsBusy && HasSelectedFiles);

        foreach (var category in Categories)
        {
            category.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(CleanerCategoryViewModel.IsSelected))
                {
                    OnPropertyChanged(nameof(SelectedSizeText));
                    CleanCommand.RaiseCanExecuteChanged();
                }
            };
        }
    }

    public ObservableCollection<CleanerCategoryViewModel> Categories { get; }
    public AsyncRelayCommand ScanCommand { get; }
    public AsyncRelayCommand CleanCommand { get; }
    public bool IsBusy { get => _isBusy; private set { if (SetProperty(ref _isBusy, value)) { ScanCommand.RaiseCanExecuteChanged(); CleanCommand.RaiseCanExecuteChanged(); } } }
    public bool HasScan { get => _hasScan; private set => SetProperty(ref _hasScan, value); }
    public double Progress { get => _progress; private set => SetProperty(ref _progress, value); }
    public string Status { get => _status; private set => SetProperty(ref _status, value); }
    public string OperationSummary { get => _operationSummary; private set => SetProperty(ref _operationSummary, value); }
    public string FailureDetails { get => _failureDetails; private set => SetProperty(ref _failureDetails, value); }
    public string ScanWarnings { get => _scanWarnings; private set => SetProperty(ref _scanWarnings, value); }
    public string TotalSizeText => HistoryEntry.FormatBytes(Categories.Sum(c => c.Bytes));
    public int TotalFiles => Categories.Sum(c => c.FileCount);
    public string SelectedSizeText => HistoryEntry.FormatBytes(Categories.Where(c => c.IsSelected).Sum(c => c.Bytes));
    public bool HasSelectedFiles => Categories.Any(c => c.IsSelected && c.FileCount > 0);

    public void NotifyLocalizationChanged()
    {
        OnPropertyChanged(nameof(TotalSizeText));
        OnPropertyChanged(nameof(TotalFiles));
        OnPropertyChanged(nameof(SelectedSizeText));
        if (!IsBusy && !HasScan)
            Status = LocalizationManager.Instance.IsArabic
                ? "اختر أقسام الملفات المؤقتة التي تريد فحصها، ثم اضغط على زر الفحص."
                : "Choose the temporary-file categories you want to inspect, then scan.";
    }

    public async Task ScanAsync()
    {
        var selected = Categories.Where(c => c.IsSelected).ToArray();
        if (selected.Length == 0)
        {
            _dialogs.Info(LocalizationManager.Instance.IsArabic ? "لم تحدد أي قسم" : "Nothing selected",
                LocalizationManager.Instance.IsArabic ? "حدد قسمًا واحدًا على الأقل قبل بدء الفحص." : "Select at least one cleanup category before scanning.");
            return;
        }
        IsBusy = true;
        HasScan = false;
        Progress = 0;
        OperationSummary = string.Empty;
        FailureDetails = string.Empty;
        ScanWarnings = string.Empty;
        foreach (var category in Categories.Where(c => !c.IsSelected))
        {
            category.FileCount = 0;
            category.Bytes = 0;
            category.ScannedFiles = Array.Empty<string>();
            category.Status = category.Target.IsOptional ? "Optional — select to scan" : "Not scanned";
        }
        foreach (var category in selected) { category.Status = "Scanning…"; category.ScannedFiles = Array.Empty<string>(); }
        Status = LocalizationManager.Instance.IsArabic ? "جارٍ فحص مجلدات الكاش المعروفة. لن يتم حذف أي ملف الآن." : "Inspecting known cache folders. No files will be deleted.";
        try
        {
            _lastScan = new CleanupScanResult();
            var warnings = new List<string>();
            var accessDenied = false;
            var scannedCategories = 0;
            foreach (var category in selected)
            {
                var progress = new Progress<CleanupProgress>(p =>
                {
                    Status = LocalizationManager.Instance.IsArabic
                        ? $"جارٍ فحص {category.Name}: {p.CurrentPath}"
                        : $"Scanning {category.Name}: {p.CurrentPath}";
                });
                var result = await _cleanup.ScanAsync([category.Target], progress);
                category.FileCount = result.FileCount;
                category.Bytes = result.TotalBytes;
                category.ScannedFiles = result.Files.ToArray();
                category.Status = GetScanStatus(result, category.Target.Paths.Count);
                _lastScan.FileCount += result.FileCount;
                _lastScan.TotalBytes += result.TotalBytes;
                accessDenied |= result.AccessDeniedPaths.Count > 0;
                warnings.AddRange(result.ScanWarnings.Select(w => $"{category.Name}: {w}"));
                scannedCategories++;
                Progress = scannedCategories * 100d / selected.Length;
            }
            ScanWarnings = string.Join(Environment.NewLine, warnings.Take(30));
            HasScan = true;
            Status = LocalizationManager.Instance.IsArabic
                ? $"اكتمل الفحص — تم العثور على {_lastScan.FileCount:N0} ملفًا في المجلدات المحددة."
                : $"Scan complete — {_lastScan.FileCount:N0} files discovered across selected folders.";
            if (accessDenied
                && _dialogs.Confirm(
                    LocalizationManager.Instance.IsArabic ? "قد تحتاج إلى صلاحية المسؤول" : "Administrator permission may be required",
                    LocalizationManager.Instance.IsArabic
                        ? "منع Windows الوصول إلى مجلد أو أكثر من المجلدات المحددة. هل تريد إعادة تشغيل DarkClean كمسؤول ثم إعادة الفحص؟ ستظل الملفات المستخدمة قيد التشغيل مستثناة."
                        : "Windows denied access to one or more selected cache folders. Restart DarkClean as Administrator and scan again? Files in use will still be skipped."))
            {
                if (ElevationHelper.TryRestartAsAdministrator())
                {
                    System.Windows.Application.Current.Shutdown();
                    return;
                }
            }
            OnPropertyChanged(nameof(TotalSizeText)); OnPropertyChanged(nameof(TotalFiles)); OnPropertyChanged(nameof(SelectedSizeText));
        }
        catch (OperationCanceledException) { Status = LocalizationManager.Instance.IsArabic ? "تم إلغاء الفحص." : "Scan cancelled."; }
        catch (Exception ex)
        {
            Status = LocalizationManager.Instance.IsArabic ? "تعذر إكمال الفحص." : "Scan failed.";
            _dialogs.Error(LocalizationManager.Instance.IsArabic ? "خطأ أثناء الفحص" : "Scan error", ex.Message);
        }
        finally { IsBusy = false; CleanCommand.RaiseCanExecuteChanged(); }
    }

    private static string GetScanStatus(CleanupScanResult result, int configuredRootCount)
    {
        var ar = LocalizationManager.Instance.IsArabic;
        if (result.FileCount > 0)
            return result.AccessDeniedPaths.Count > 0
                ? (ar ? "اكتمل الفحص — تعذر الوصول إلى بعض العناصر" : "Scan complete — some items were blocked")
                : "Scan complete";
        if (result.AccessDeniedPaths.Count > 0)
            return ar ? "تم رفض الوصول — جرّب التشغيل كمسؤول" : "Access denied — try Run as administrator";
        if (result.MissingRoots.Count >= configuredRootCount && configuredRootCount > 0)
            return "Folder not found";
        return ar ? "اكتمل الفحص — لم يتم العثور على ملفات" : "Scanned — no files found";
    }

    public async Task CleanAsync()
    {
        if (!HasScan)
        {
            _dialogs.Info(LocalizationManager.Instance.IsArabic ? "الفحص مطلوب أولًا" : "Scan required",
                LocalizationManager.Instance.IsArabic ? "ابدأ بالفحص حتى يعرض DarkClean عدد الملفات وحجمها قبل الحذف." : "Run a scan first so DarkClean can show the size and file count before deletion.");
            return;
        }
        var selected = Categories.Where(c => c.IsSelected && c.FileCount > 0).ToArray();
        if (selected.Length == 0)
        {
            _dialogs.Info(LocalizationManager.Instance.IsArabic ? "لا توجد ملفات محددة للتنظيف" : "Nothing to clean",
                LocalizationManager.Instance.IsArabic ? "لا توجد ملفات تم فحصها ضمن الأقسام المحددة." : "No scanned files are selected for cleaning.");
            return;
        }
        var files = selected.Sum(c => c.FileCount);
        var bytes = selected.Sum(c => c.Bytes);
        var prefetch = selected.Any(c => c.Target.Id == "prefetch");
        var isArabic = LocalizationManager.Instance.IsArabic;
        var warning = prefetch
            ? (isArabic ? "\n\nتنبيه Prefetch: لا يُنصح بمسح هذه الملفات باستمرار. يدير Windows هذا المجلد وقد يحتاج إلى إعادة إنشاء محتوياته." : "\n\nPREFETCH WARNING: Frequent cleaning is not recommended. Windows manages Prefetch and may need to recreate its data.")
            : string.Empty;
        var message = isArabic
            ? $"سيحذف DarkClean ما يصل إلى {files:N0} ملفًا (بحجم {HistoryEntry.FormatBytes(bytes)}) من الأقسام التالية:\n\n{string.Join("\n", selected.Select(c => "• " + c.Name))}\n\nسيقتصر الحذف على الملفات الموجودة داخل مجلدات الكاش المعروفة. سيتم تخطي الملفات المستخدمة أو التي يمنع Windows حذفها.{warning}\n\nهل تريد المتابعة؟"
            : $"DarkClean is about to delete up to {files:N0} files ({HistoryEntry.FormatBytes(bytes)}) from:\n\n{string.Join("\n", selected.Select(c => "• " + c.Name))}\n\nOnly files inside the listed known cache folders will be considered. Files in use or denied by Windows will be skipped.{warning}\n\nContinue?";
        if (!_dialogs.Confirm(isArabic ? "تأكيد التنظيف" : "Confirm cleanup", message)) return;

        IsBusy = true;
        Progress = 0;
        OperationSummary = string.Empty;
        FailureDetails = string.Empty;
        Status = isArabic ? "جارٍ تنظيف مجلدات الكاش المحددة…" : "Cleaning selected cache folders…";
        try
        {
            var progress = new Progress<CleanupProgress>(p =>
            {
                Progress = p.TotalFiles <= 0 ? 0 : Math.Min(100, p.CompletedFiles * 100d / p.TotalFiles);
                Status = p.TargetName == "Cleanup complete"
                    ? (isArabic ? "جارٍ إنهاء العملية…" : "Finalizing…")
                    : (isArabic ? $"جارٍ تنظيف {p.TargetName} — {p.CompletedFiles:N0}/{p.TotalFiles:N0}" : $"Cleaning {p.TargetName} — {p.CompletedFiles:N0}/{p.TotalFiles:N0}");
            });
            var fileSets = selected.Select(c => new CleanupFileSet(c.Target, c.ScannedFiles)).ToArray();
            var result = await _cleanup.CleanAsync(fileSets, progress);
            var historyEntry = new HistoryEntry
            {
                Date = DateTimeOffset.Now,
                Sections = string.Join(", ", result.CleanedSections.Select(LocalizationManager.Instance.Translate)),
                FilesDeleted = result.DeletedFiles,
                BytesFreed = result.FreedBytes,
                FailedFiles = result.Failures.Count,
                FailureDetails = result.Failures.Select(f => $"{f.Path} — {f.Reason}").Take(200).ToList()
            };
            await _history.AddEntryAsync(historyEntry);
            foreach (var category in selected)
            {
                category.FileCount = 0;
                category.Bytes = 0;
                category.ScannedFiles = Array.Empty<string>();
                category.Status = "Cleaned / refreshed required";
            }
            OperationSummary = isArabic
                ? $"تم توفير {HistoryEntry.FormatBytes(result.FreedBytes)} • حُذف {result.DeletedFiles:N0} ملفًا • تم تخطي {result.Failures.Count:N0}"
                : $"Freed {HistoryEntry.FormatBytes(result.FreedBytes)} • Deleted {result.DeletedFiles:N0} files • Skipped {result.Failures.Count:N0}";
            FailureDetails = string.Join(Environment.NewLine, result.Failures.Take(80).Select(f => $"{f.Path}\n  {f.Reason}"));
            Status = isArabic
                ? (result.Failures.Count == 0 ? "اكتمل التنظيف بنجاح." : "اكتمل التنظيف مع تخطي بعض الملفات. راجع تفاصيل العناصر التي لم تُحذف.")
                : (result.Failures.Count == 0 ? "Cleanup completed successfully." : "Cleanup completed with skipped files. Review the details below.");
            if (result.Failures.Any(f => f.Reason.StartsWith("Access denied", StringComparison.OrdinalIgnoreCase))
                && _dialogs.Confirm(
                    isArabic ? "قد تحتاج إلى صلاحية المسؤول" : "Administrator permission may be required",
                    isArabic ? "منع Windows حذف بعض ملفات الكاش. هل تريد إعادة تشغيل DarkClean كمسؤول لمحاولة الوصول إلى هذه المواقع مجددًا؟ سيستمر البرنامج في تخطي الملفات قيد الاستخدام."
                        : "Some cache files were protected by Windows. Restart DarkClean as Administrator to retry protected locations? DarkClean will still skip files in use."))
            {
                if (ElevationHelper.TryRestartAsAdministrator())
                {
                    System.Windows.Application.Current.Shutdown();
                    return;
                }
            }
            HasScan = false; // A new scan is required before another cleaning pass.
            OnPropertyChanged(nameof(TotalSizeText)); OnPropertyChanged(nameof(TotalFiles)); OnPropertyChanged(nameof(SelectedSizeText));
            await _refreshDashboard();
        }
        catch (OperationCanceledException) { Status = LocalizationManager.Instance.IsArabic ? "تم إلغاء التنظيف." : "Cleanup cancelled."; }
        catch (Exception ex)
        {
            Status = LocalizationManager.Instance.IsArabic ? "تعذر إكمال التنظيف." : "Cleanup failed.";
            _dialogs.Error(LocalizationManager.Instance.IsArabic ? "خطأ أثناء التنظيف" : "Cleanup error", ex.Message);
        }
        finally { IsBusy = false; CleanCommand.RaiseCanExecuteChanged(); }
    }

    public void RefreshSelectionState()
    {
        OnPropertyChanged(nameof(SelectedSizeText));
        CleanCommand.RaiseCanExecuteChanged();
    }
}
