using System.Collections.ObjectModel;
using DarkClean.Helpers;
using DarkClean.Models;
using DarkClean.Services;

namespace DarkClean.ViewModels;

/// <summary>
/// Disk space analyzer: shows what takes room inside a folder, the largest files and a
/// breakdown by file type. Read-only; it never deletes or changes anything.
/// </summary>
public sealed class DiskAnalyzerViewModel : ObservableObject, IDisposable
{
    private readonly DiskSpaceAnalyzerService _service = new();
    private CancellationTokenSource? _cts;
    private string _selectedRoot = string.Empty;
    private string _currentPath = string.Empty;
    private string _status = string.Empty;
    private string _summary = string.Empty;
    private string _progressText = string.Empty;
    private bool _isBusy;
    private bool _disposed;
    private int _selectedTab;
    private long _lastTotalBytes;
    private int _lastFolders;
    private int _lastFiles;
    private bool _lastCancelled;
    private bool _hasResult;

    public DiskAnalyzerViewModel()
    {
        Roots = new ObservableCollection<string>();
        Items = new ObservableCollection<DiskNode>();
        LargestFiles = new ObservableCollection<DiskNode>();
        FileTypes = new ObservableCollection<DiskTypeSummary>();
        ScanCommand = new AsyncRelayCommand(() => ScanAsync(SelectedRoot), () => !IsBusy && !string.IsNullOrWhiteSpace(SelectedRoot));
        CancelCommand = new RelayCommand(_ => Cancel(), _ => IsBusy);
        UpCommand = new RelayCommand(_ => GoUp(), _ => !IsBusy && !string.IsNullOrEmpty(CurrentPath));
        SelectTabCommand = new RelayCommand(parameter =>
        {
            if (parameter is string text && int.TryParse(text, out var index)) SelectedTab = index;
        });
        RefreshRoots();
    }

    public ObservableCollection<string> Roots { get; }
    private DiskTreeNode? _root;
    public DiskTreeNode? Root { get => _root; private set { if (SetProperty(ref _root, value)) OnPropertyChanged(nameof(HasResults)); } }
    public ObservableCollection<DiskNode> Items { get; }
    public ObservableCollection<DiskTreeNode> Rows { get; } = new();
    public ObservableCollection<DiskNode> LargestFiles { get; }
    public ObservableCollection<DiskTypeSummary> FileTypes { get; }

    public AsyncRelayCommand ScanCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand UpCommand { get; }
    public RelayCommand SelectTabCommand { get; }

    public string SelectedRoot
    {
        get => _selectedRoot;
        set
        {
            if (SetProperty(ref _selectedRoot, value))
            {
                ScanCommand.RaiseCanExecuteChanged();
                if (!IsBusy) CurrentPath = value;
            }
        }
    }

    public string CurrentPath { get => _currentPath; private set { if (SetProperty(ref _currentPath, value)) UpCommand.RaiseCanExecuteChanged(); } }
    public string Status { get => _status; private set => SetProperty(ref _status, value); }
    public string Summary { get => _summary; private set => SetProperty(ref _summary, value); }
    public string ProgressText { get => _progressText; private set => SetProperty(ref _progressText, value); }
    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!SetProperty(ref _isBusy, value)) return;
            ScanCommand.RaiseCanExecuteChanged();
            CancelCommand.RaiseCanExecuteChanged();
            UpCommand.RaiseCanExecuteChanged();
        }
    }

    public bool HasResults => Root is not null;

    public int SelectedTab
    {
        get => _selectedTab;
        set
        {
            if (!SetProperty(ref _selectedTab, value)) return;
            OnPropertyChanged(nameof(IsFoldersTab));
            OnPropertyChanged(nameof(IsLargestTab));
            OnPropertyChanged(nameof(IsTypesTab));
        }
    }

    public bool IsFoldersTab => _selectedTab == 0;
    public bool IsLargestTab => _selectedTab == 1;
    public bool IsTypesTab => _selectedTab == 2;

    public void RefreshRoots()
    {
        Roots.Clear();
        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (!drive.IsReady) continue;
                    if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable)) continue;
                    Roots.Add(drive.Name);
                }
                catch (Exception) { }
            }
        }
        catch (Exception) { }

        if (Roots.Count > 0 && string.IsNullOrWhiteSpace(SelectedRoot)) SelectedRoot = Roots[0];
    }

    /// <summary>Expands or collapses one tree row and rebuilds the flattened row list.</summary>
    public void ToggleNode(DiskTreeNode? node)
    {
        if (node is null || !node.HasChildren) return;
        node.IsExpanded = !node.IsExpanded;
        RebuildRows();
    }

    /// <summary>Opens a folder by rescanning it as the new root.</summary>
    public void OpenNode(DiskTreeNode? node)
    {
        if (node is null || !node.IsFolder || IsBusy) return;
        _ = ScanAsync(node.FullPath);
    }

    private void RebuildRows()
    {
        Rows.Clear();
        if (Root is null) return;
        Root.Level = 0;
        Rows.Add(Root);
        if (!Root.IsExpanded) return;
        foreach (var child in Root.Children) AddRow(child, 1);
    }

    private void AddRow(DiskTreeNode node, int level)
    {
        node.Level = level;
        Rows.Add(node);
        if (!node.IsExpanded) return;
        foreach (var child in node.Children) AddRow(child, level + 1);
    }

    private void GoUp()
    {
        if (IsBusy) return;
        try
        {
            var parent = Directory.GetParent(CurrentPath)?.FullName;
            if (string.IsNullOrEmpty(parent)) return;
            var root = Path.GetPathRoot(CurrentPath) ?? CurrentPath;
            if (parent.Length < root.Length) return;
            _ = ScanAsync(parent);
        }
        catch (Exception) { }
    }

    public void Cancel()
    {
        try { _cts?.Cancel(); } catch (Exception) { }
    }

    public async Task ScanAsync(string? path)
    {
        if (IsBusy || string.IsNullOrWhiteSpace(path)) return;
        var target = path!;
        IsBusy = true;
        Status = LocalizationManager.Instance.IsArabic ? "جارٍ تحليل المجلد…" : "Analyzing the folder…";
        ProgressText = string.Empty;
        _cts = new CancellationTokenSource();
        var lastReport = DateTime.MinValue;
        var progress = new Progress<DiskScanProgress>(p =>
        {
            var now = DateTime.UtcNow;
            if ((now - lastReport).TotalMilliseconds < 300) return;
            lastReport = now;
            var size = HistoryEntry.FormatBytes(p.BytesScanned);
            var files = p.FilesScanned.ToString("N0");
            ProgressText = LocalizationManager.Instance.IsArabic
                ? $"الحجم {Isolate(size)} • الملفات {Isolate(files)}"
                : $"Size {size} • {files} files";
        });
        try
        {
            var result = await _service.ScanAsync(target, progress, _cts.Token);
            CurrentPath = result.RootPath;
            Root = result.Root;
            if (Root is not null) Root.IsExpanded = true;
            RebuildRows();
            Items.Clear();
            LargestFiles.Clear();
            foreach (var file in result.LargestFiles) LargestFiles.Add(file);
            FileTypes.Clear();
            foreach (var type in result.FileTypes) FileTypes.Add(type);
            _lastTotalBytes = result.TotalBytes;
            _lastFolders = result.TotalFolders;
            _lastFiles = result.TotalFiles;
            _lastCancelled = result.WasCancelled;
            _hasResult = true;
            RefreshSummaryText();
            RefreshStatusText();
            OnPropertyChanged(nameof(HasResults));
        }
        catch (OperationCanceledException)
        {
            Status = LocalizationManager.Instance.IsArabic ? "تم إلغاء التحليل." : "Scan cancelled.";
        }
        catch (Exception ex)
        {
            Status = (LocalizationManager.Instance.IsArabic ? "تعذر تحليل المجلد: " : "Could not analyze the folder: ") + ex.Message;
        }
        finally
        {
            ProgressText = string.Empty;
            IsBusy = false;
            _cts?.Dispose();
            _cts = null;
        }
    }

    public void NotifyLocalizationChanged()
    {
        RefreshRoots();
        if (_hasResult)
        {
            RefreshSummaryText();
            RefreshStatusText();
        }
    }

    private void RefreshSummaryText()
    {
        var size = HistoryEntry.FormatBytes(_lastTotalBytes);
        var folders = _lastFolders.ToString("N0");
        var files = _lastFiles.ToString("N0");
        Summary = LocalizationManager.Instance.IsArabic
            ? $"الحجم {Isolate(size)} • {Isolate(folders)} مجلد • {Isolate(files)} ملف"
            : $"{size} • {folders} folders • {files} files";
    }

    private void RefreshStatusText()
    {
        if (!_hasResult) return;
        Status = _lastCancelled
            ? (LocalizationManager.Instance.IsArabic ? "تم إيقاف التحليل، دي النتائج اللي اتجمعت." : "Scan stopped; these are the partial results.")
            : (LocalizationManager.Instance.IsArabic ? "التحليل خلص." : "Analysis complete.");
    }

    /// <summary>Keeps a number-and-unit run in left-to-right order inside right-to-left text.</summary>
    private static string Isolate(string value) => "\u2066" + value + "\u2069";

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Cancel();
    }
}
