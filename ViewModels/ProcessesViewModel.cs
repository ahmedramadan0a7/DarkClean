using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using System.Windows.Threading;
using DarkClean.Helpers;
using DarkClean.Models;
using DarkClean.Services;

namespace DarkClean.ViewModels;

public sealed class ProcessesViewModel : ObservableObject, IDisposable
{
    private readonly ProcessMonitorService _service;
    private readonly DialogService _dialogs;
    private readonly DispatcherTimer _timer;
    private bool _isRefreshing;
    private string _searchText = string.Empty;
    private string _sortOption = "cpu";
    private string _status = "Starting process monitor…";

    public ProcessesViewModel(ProcessMonitorService service, DialogService dialogs)
    {
        _service = service;
        _dialogs = dialogs;
        Processes = new ObservableCollection<ProcessInfo>();
        ProcessView = CollectionViewSource.GetDefaultView(Processes);
        ProcessView.Filter = FilterProcess;
        ApplySort();
        RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => !IsRefreshing);
        EndProcessCommand = new AsyncRelayCommand<ProcessInfo>(EndProcessAsync, item => !IsRefreshing && item?.CanEnd == true);
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        _timer.Tick += async (_, _) => await RefreshAsync();
    }

    public void StartLiveRefresh()
    {
        if (_timer.IsEnabled) return;
        _timer.Start();
        _ = RefreshAsync();
    }

    public void StopLiveRefresh() => _timer.Stop();

    public ObservableCollection<ProcessInfo> Processes { get; }
    public IReadOnlyList<string> SortOptions => LocalizationManager.Instance.IsArabic
        ? ["استهلاك المعالج (CPU) — من الأعلى إلى الأقل", "استهلاك الذاكرة (RAM) — من الأعلى إلى الأقل", "اسم العملية — من أ إلى ي"]
        : ["CPU usage — highest first", "RAM usage — highest first", "Process name — A to Z"];
    public ICollectionView ProcessView { get; }
    public AsyncRelayCommand RefreshCommand { get; }
    public AsyncRelayCommand<ProcessInfo> EndProcessCommand { get; }

    public bool IsRefreshing { get => _isRefreshing; private set { if (SetProperty(ref _isRefreshing, value)) { RefreshCommand.RaiseCanExecuteChanged(); EndProcessCommand.RaiseCanExecuteChanged(); } } }
    public string SearchText { get => _searchText; set { if (SetProperty(ref _searchText, value)) { ProcessView.Refresh(); OnPropertyChanged(nameof(ProcessCountText)); } } }
    public string SortOption
    {
        get => _sortOption switch
        {
            "ram" => SortOptions[1],
            "name" => SortOptions[2],
            _ => SortOptions[0]
        };
        set
        {
            var next = value == SortOptions[1] ? "ram" : value == SortOptions[2] ? "name" : "cpu";
            if (SetProperty(ref _sortOption, next)) ApplySort();
        }
    }
    public string Status { get => _status; private set => SetProperty(ref _status, value); }
    public int ProcessCount => Processes.Count;
    public string ProcessCountText => LocalizationManager.Instance.IsArabic
        ? $"{ProcessView.Cast<object>().Count():N0} عملية ظاهرة من أصل {ProcessCount:N0} تم اكتشافها"
        : $"{ProcessView.Cast<object>().Count():N0} shown / {ProcessCount:N0} detected";

    public async Task RefreshAsync()
    {
        if (IsRefreshing) return;
        IsRefreshing = true;
        try
        {
            var data = await _service.GetProcessesAsync();
            var selectedId = (ProcessView.CurrentItem as ProcessInfo)?.ProcessId;
            Processes.Clear();
            foreach (var process in data) Processes.Add(process);
            ApplySort();
            if (selectedId.HasValue)
            {
                var match = Processes.FirstOrDefault(p => p.ProcessId == selectedId.Value);
                if (match is not null) ProcessView.MoveCurrentTo(match);
            }
            Status = LocalizationManager.Instance.IsArabic
                ? $"تحديث تلقائي كل 4 ثوانٍ • آخر تحديث {DateTime.Now:HH:mm:ss}"
                : $"Auto-refresh every 4 seconds • Last updated {DateTime.Now:HH:mm:ss}";
            OnPropertyChanged(nameof(ProcessCount)); OnPropertyChanged(nameof(ProcessCountText));
        }
        catch (Exception ex) { Status = (LocalizationManager.Instance.IsArabic ? "تنبيه في مراقبة العمليات: " : "Process monitor warning: ") + ex.Message; }
        finally { IsRefreshing = false; }
    }

    private bool FilterProcess(object item)
    {
        if (item is not ProcessInfo process) return false;
        if (string.IsNullOrWhiteSpace(SearchText)) return true;
        var search = SearchText.Trim();
        return process.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
            || process.ProcessId.ToString().Contains(search, StringComparison.OrdinalIgnoreCase)
            || process.Publisher.Contains(search, StringComparison.OrdinalIgnoreCase)
            || process.ExecutablePath.Contains(search, StringComparison.OrdinalIgnoreCase);
    }

    private void ApplySort()
    {
        ProcessView.SortDescriptions.Clear();
        switch (SortOption)
        {
            case "ram": ProcessView.SortDescriptions.Add(new SortDescription(nameof(ProcessInfo.MemoryBytes), ListSortDirection.Descending)); break;
            case "name": ProcessView.SortDescriptions.Add(new SortDescription(nameof(ProcessInfo.Name), ListSortDirection.Ascending)); break;
            default: ProcessView.SortDescriptions.Add(new SortDescription(nameof(ProcessInfo.CpuPercent), ListSortDirection.Descending)); break;
        }
        ProcessView.Refresh();
        OnPropertyChanged(nameof(ProcessCountText));
    }

    private async Task EndProcessAsync(ProcessInfo? selected)
    {
        if (selected is null) return;
        if (!selected.CanEnd)
        {
            _dialogs.Info(LocalizationManager.Instance.IsArabic ? "عملية محمية" : "Protected classification",
                LocalizationManager.Instance.IsArabic ? "لا يتيح DarkClean إنهاء العملية إلا إذا تأكد أنها تابعة لتطبيق خارجي. العمليات غير المعروفة تظل محمية." : "DarkClean only enables End Task for a process classified as third-party. Unknown processes are intentionally protected.");
            return;
        }
        var isArabic = LocalizationManager.Instance.IsArabic;
        var confirmText = isArabic
            ? $"هل تريد إنهاء العملية {selected.Name} (رقم العملية {selected.ProcessId})؟\n\nقد تفقد أي عمل لم تحفظه داخل التطبيق. سيتحقق DarkClean مرة أخرى من مسار البرنامج ومن أنه ليس خدمة نظام قبل الإنهاء."
            : $"End {selected.Name} (PID {selected.ProcessId})?\n\nUnsaved work in this application may be lost. DarkClean will re-check its path and service status before terminating it.";
        if (!_dialogs.Confirm(isArabic ? "تأكيد إنهاء العملية" : "End process", confirmText)) return;
        try
        {
            var ended = await _service.EndProcessAsync(selected);
            if (!ended) _dialogs.Info(isArabic ? "لم يتم إنهاء العملية" : "Process not ended",
                isArabic ? "لم تعد العملية مصنفة كتطبيق خارجي موثوق، أو أنها محمية." : "The process no longer qualifies as a third-party application or is protected.");
            await RefreshAsync();
        }
        catch (Exception ex) { _dialogs.Error(isArabic ? "تعذر إنهاء العملية" : "Unable to end process", ex.Message); }
    }

    public void NotifyLocalizationChanged()
    {
        OnPropertyChanged(nameof(SortOptions)); OnPropertyChanged(nameof(SortOption));
        OnPropertyChanged(nameof(ProcessCountText));
        foreach (var process in Processes) process.NotifyLocalizationChanged();
    }

    public void Dispose()
    {
        _timer.Stop();
    }
}
