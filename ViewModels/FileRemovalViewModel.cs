using Microsoft.Win32;
using System.Collections.ObjectModel;
using DarkClean.Helpers;
using DarkClean.Services;
using DarkClean.Models;

namespace DarkClean.ViewModels;

public sealed class FileRemovalViewModel : ObservableObject
{
    private readonly SafeFileRemovalService _service;
    private readonly DialogService _dialogs;
    private string _path = string.Empty;
    private bool _isBusy;
    private string _status = LocalizationManager.Instance.IsArabic
        ? "حدد ملفًا أو مجلدًا شخصيًا لفحص محتوياته."
        : "Select a personal file or folder to inspect its contents.";
    private string _scanSummary = string.Empty;
    private string _sizeText = "—";
    private int _fileCount;
    private int _folderCount;
    private int _skippedCount;
    private bool _hasScan;
    private FileRemovalScanResult? _lastScan;

    public FileRemovalViewModel(SafeFileRemovalService service, DialogService dialogs)
    {
        _service = service; _dialogs = dialogs;
        BrowseCommand = new RelayCommand(_ => BrowseFile());
        BrowseFolderCommand = new RelayCommand(_ => BrowseFolder());
        ScanCommand = new AsyncRelayCommand(ScanAsync, () => !IsBusy && !string.IsNullOrWhiteSpace(Path));
        DeleteCommand = new AsyncRelayCommand(DeleteAsync, () => !IsBusy && HasScan);
    }

    public string Path { get => _path; set { if (SetProperty(ref _path, value)) { _lastScan = null; HasScan = false; ScanSummary = string.Empty; ScanCommand.RaiseCanExecuteChanged(); DeleteCommand.RaiseCanExecuteChanged(); } } }
    public bool IsBusy { get => _isBusy; private set { if (SetProperty(ref _isBusy, value)) { ScanCommand.RaiseCanExecuteChanged(); DeleteCommand.RaiseCanExecuteChanged(); } } }
    public string Status { get => _status; private set => SetProperty(ref _status, value); }
    public string ScanSummary { get => _scanSummary; private set => SetProperty(ref _scanSummary, value); }
    public string SizeText { get => _sizeText; private set => SetProperty(ref _sizeText, value); }
    public int FileCount { get => _fileCount; private set => SetProperty(ref _fileCount, value); }
    public int FolderCount { get => _folderCount; private set => SetProperty(ref _folderCount, value); }
    public int SkippedCount { get => _skippedCount; private set => SetProperty(ref _skippedCount, value); }
    public bool HasScan { get => _hasScan; private set { if (SetProperty(ref _hasScan, value)) DeleteCommand.RaiseCanExecuteChanged(); } }
    public RelayCommand BrowseCommand { get; }
    public RelayCommand BrowseFolderCommand { get; }
    public AsyncRelayCommand ScanCommand { get; }
    public AsyncRelayCommand DeleteCommand { get; }

    private void BrowseFile()
    {
        var dialog = new OpenFileDialog { Title = LocalizationManager.Instance.IsArabic ? "اختر ملفًا" : "Choose a file", Filter = "All files (*.*)|*.*", CheckFileExists = true };
        if (dialog.ShowDialog() == true) Path = dialog.FileName;
    }

    private void BrowseFolder()
    {
        var dialog = new OpenFolderDialog { Title = LocalizationManager.Instance.IsArabic ? "اختر مجلدًا" : "Choose a folder", Multiselect = false };
        if (dialog.ShowDialog() == true) Path = dialog.FolderName;
    }

    private async Task ScanAsync()
    {
        IsBusy = true; HasScan = false;
        try
        {
            var requestedPath = Path;
            var result = await _service.ScanAsync(requestedPath);
            if (!string.Equals(Path, requestedPath, StringComparison.OrdinalIgnoreCase))
            {
                _lastScan = null;
                Status = LocalizationManager.Instance.IsArabic
                    ? "تم تغيير المسار أثناء الفحص. أعد الفحص للمسار الجديد."
                    : "The path changed while scanning. Run a new scan for the selected path.";
                return;
            }
            _lastScan = result;
            SizeText = HistoryEntry.FormatBytes(result.Bytes);
            FileCount = result.Files; FolderCount = result.Folders; SkippedCount = result.SkippedEntries;
            ScanSummary = LocalizationManager.Instance.IsArabic
                ? $"{result.Files:N0} ملفًا • {result.Folders:N0} مجلدًا • {result.SkippedEntries:N0} عناصر تعذّر فحصها"
                : $"{result.Files:N0} files • {result.Folders:N0} folders • {result.SkippedEntries:N0} inaccessible items";
            Status = LocalizationManager.Instance.IsArabic ? "اكتمل الفحص. راجع المسار والحجم قبل الحذف." : "Scan complete. Review the path and size before deleting.";
            HasScan = true;
        }
        catch (Exception ex) { Status = (LocalizationManager.Instance.IsArabic ? "فشل الفحص: " : "Scan failed: ") + ex.Message; }
        finally { IsBusy = false; }
    }

    public void NotifyLocalizationChanged()
    {
        if (!IsBusy)
            Status = LocalizationManager.Instance.IsArabic
                ? (HasScan ? "اكتمل الفحص. راجع المسار والحجم قبل الحذف." : "حدد ملفًا أو مجلدًا شخصيًا لفحص محتوياته.")
                : (HasScan ? "Scan complete. Review the path and size before deleting." : "Select a personal file or folder to inspect its contents.");
        if (HasScan)
            ScanSummary = LocalizationManager.Instance.IsArabic
                ? $"{FileCount:N0} ملفًا • {FolderCount:N0} مجلدًا • {SkippedCount:N0} عناصر تعذّر فحصها"
                : $"{FileCount:N0} files • {FolderCount:N0} folders • {SkippedCount:N0} inaccessible items";
    }

    private async Task DeleteAsync()
    {
        var scanSnapshot = _lastScan;
        if (!HasScan || scanSnapshot is null) return;
        var isArabic = LocalizationManager.Instance.IsArabic;
        var message = isArabic
            ? $"هل تريد حذف المسار الذي حددته ومحتوياته نهائيًا؟\n\n{Path}\n{FileCount:N0} ملف • {SizeText}\n\nلن يتجاوز DarkClean قفل الملفات، ولن يوقف البرامج أو يتبع روابط المجلدات أو يحذف مجلدات Windows والبرامج. قد تظل الملفات قيد الاستخدام دون حذف."
            : $"Delete the selected personal path and its contents?\n\n{Path}\n{FileCount:N0} files • {SizeText}\n\nDarkClean will not bypass file locks, stop processes, follow junctions, or delete Windows/program folders. Files currently in use may remain and be reported.";
        if (!_dialogs.Confirm(isArabic ? "تأكيد الحذف النهائي" : "Confirm permanent deletion", message)) return;
        IsBusy = true;
        try
        {
            var result = await _service.DeleteAsync(scanSnapshot);
            if (result.FailedCount == 0)
            {
                Status = LocalizationManager.Instance.IsArabic
                    ? $"اكتمل حذف {result.DeletedFiles:N0} ملفًا. الحجم الذي تم حذفه: {HistoryEntry.FormatBytes(result.DeletedBytes)}."
                    : $"Deleted {result.DeletedFiles:N0} file(s). Bytes removed: {HistoryEntry.FormatBytes(result.DeletedBytes)}.";
            }
            else
            {
                var examples = string.Join(Environment.NewLine, result.FailureExamples.Take(5));
                Status = LocalizationManager.Instance.IsArabic
                    ? $"اكتمل الحذف جزئيًا. تم حذف {result.DeletedFiles:N0} ملفًا، وتعذّر حذف {result.FailedCount:N0} عنصرًا. قد تكون الملفات قيد الاستخدام أو محمية بصلاحيات Windows.\n{examples}"
                    : $"Partial deletion completed. {result.DeletedFiles:N0} file(s) removed; {result.FailedCount:N0} item(s) could not be removed. Files may be in use or protected by Windows permissions.\n{examples}";
            }
            _lastScan = null;
            HasScan = false; ScanSummary = string.Empty; SizeText = "—";
        }
        catch (Exception ex) { Status = (LocalizationManager.Instance.IsArabic ? "توقف الحذف أو لم يكتمل: " : "Deletion stopped or incomplete: ") + ex.Message; _lastScan = null; HasScan = false; }
        finally { IsBusy = false; }
    }
}
