using System.Collections.ObjectModel;
using DarkClean.Helpers;
using DarkClean.Models;
using DarkClean.Services;

namespace DarkClean.ViewModels;

public sealed class HistoryViewModel : ObservableObject
{
    private readonly HistoryService _history;
    private readonly DialogService _dialogs;
    private bool _isLoading;
    private string _status = LocalizationManager.Instance.IsArabic ? "جارٍ تحميل سجل التنظيف…" : "Loading history…";
    private HistoryEntry? _selectedEntry;

    public HistoryViewModel(HistoryService history, DialogService dialogs)
    {
        _history = history;
        _dialogs = dialogs;
        Entries = new ObservableCollection<HistoryEntry>();
        RefreshCommand = new AsyncRelayCommand(LoadAsync, () => !IsLoading);
        ClearCommand = new AsyncRelayCommand(ClearAsync, () => !IsLoading && Entries.Count > 0);
        _ = LoadAsync();
    }

    public ObservableCollection<HistoryEntry> Entries { get; }
    public AsyncRelayCommand RefreshCommand { get; }
    public AsyncRelayCommand ClearCommand { get; }
    public bool IsLoading { get => _isLoading; private set { if (SetProperty(ref _isLoading, value)) { RefreshCommand.RaiseCanExecuteChanged(); ClearCommand.RaiseCanExecuteChanged(); } } }
    public string Status { get => _status; private set => SetProperty(ref _status, value); }
    public HistoryEntry? SelectedEntry { get => _selectedEntry; set { if (SetProperty(ref _selectedEntry, value)) OnPropertyChanged(nameof(SelectedFailureDetails)); } }
    public string SelectedFailureDetails => SelectedEntry?.FailureDetailsText ?? (LocalizationManager.Instance.IsArabic ? "اختر عملية تنظيف لمراجعة الملفات التي تعذّر حذفها." : "Select a cleanup session to inspect any files that were skipped.");
    public string TotalSavedText => HistoryEntry.FormatBytes(Entries.Sum(x => x.BytesFreed));
    public int TotalDeleted => Entries.Sum(x => x.FilesDeleted);

    public void NotifyLocalizationChanged()
    {
        OnPropertyChanged(nameof(SelectedFailureDetails));
        Status = LocalizationManager.Instance.IsArabic
            ? (Entries.Count == 0 ? "لا توجد عمليات تنظيف مسجلة حتى الآن." : $"عدد عمليات التنظيف المسجلة: {Entries.Count:N0}.")
            : (Entries.Count == 0 ? "No cleanup history yet." : $"{Entries.Count:N0} cleanup sessions recorded.");
    }

    public async Task LoadAsync()
    {
        if (IsLoading) return;
        IsLoading = true;
        try
        {
            var data = await _history.GetEntriesAsync();
            SelectedEntry = null;
            Entries.Clear();
            foreach (var entry in data) Entries.Add(entry);
            Status = LocalizationManager.Instance.IsArabic
                ? (Entries.Count == 0 ? "لا توجد عمليات تنظيف مسجلة حتى الآن." : $"عدد عمليات التنظيف المسجلة: {Entries.Count:N0}.")
                : (Entries.Count == 0 ? "No cleanup history yet." : $"{Entries.Count:N0} cleanup sessions recorded.");
            OnPropertyChanged(nameof(TotalSavedText)); OnPropertyChanged(nameof(TotalDeleted));
            ClearCommand.RaiseCanExecuteChanged();
        }
        catch (Exception ex)
        {
            Status = (LocalizationManager.Instance.IsArabic ? "تعذر تحميل السجل: " : "Unable to load history: ") + ex.Message;
        }
        finally { IsLoading = false; }
    }

    private async Task ClearAsync()
    {
        var isArabic = LocalizationManager.Instance.IsArabic;
        if (!_dialogs.Confirm(isArabic ? "مسح سجل التنظيف" : "Clear history",
            isArabic ? "هل تريد حذف جميع سجلات التنظيف المحفوظة في DarkClean نهائيًا؟ لن يؤثر ذلك على الملفات الموجودة في الكمبيوتر." : "Permanently remove all DarkClean cleanup history entries? This does not change files on your computer.")) return;
        try
        {
            await _history.ClearAsync();
            Entries.Clear();
            SelectedEntry = null;
            Status = isArabic ? "تم مسح سجل التنظيف." : "History cleared.";
            OnPropertyChanged(nameof(TotalSavedText)); OnPropertyChanged(nameof(TotalDeleted));
            ClearCommand.RaiseCanExecuteChanged();
        }
        catch (Exception ex)
        {
            _dialogs.Error(isArabic ? "تعذر مسح السجل" : "Unable to clear history", ex.Message);
        }
    }
}
