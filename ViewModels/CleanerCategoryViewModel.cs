using DarkClean.Helpers;
using DarkClean.Models;

namespace DarkClean.ViewModels;

public sealed class CleanerCategoryViewModel : ObservableObject
{
    private bool _isSelected;
    private int _fileCount;
    private long _bytes;
    private string _status = "Ready to scan";

    public CleanerCategoryViewModel(CleanupTarget target)
    {
        Target = target;
        _isSelected = !target.IsOptional;
        _status = target.IsOptional ? "Optional — select to scan" : "Ready to scan";
    }

    public CleanupTarget Target { get; }
    public IReadOnlyList<string> ScannedFiles { get; set; } = Array.Empty<string>();
    public string Name => LocalizationManager.Instance.Translate(Target.Name);
    public string Description => Target.Description.StartsWith("Detected: ", StringComparison.OrdinalIgnoreCase)
        ? (LocalizationManager.Instance.IsArabic ? "تم اكتشاف: " : "Detected: ") + Target.Description["Detected: ".Length..]
        : LocalizationManager.Instance.Translate(Target.Description);
    public string Warning => LocalizationManager.Instance.Translate(Target.Warning ?? string.Empty);
    public bool HasWarning => !string.IsNullOrWhiteSpace(Target.Warning);
    public string PathsText => Target.Paths.Count == 0 ? LocalizationManager.Instance.Translate("No supported cache path detected") : string.Join(Environment.NewLine, Target.Paths);
    public bool IsAvailable => Target.Paths.Any(path =>
    {
        try { return !string.IsNullOrWhiteSpace(path) && Directory.Exists(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException)
        { return false; }
    });
    public int FileCount { get => _fileCount; set => SetProperty(ref _fileCount, value); }
    public long Bytes { get => _bytes; set { if (SetProperty(ref _bytes, value)) OnPropertyChanged(nameof(SizeText)); } }
    public string SizeText => HistoryEntry.FormatBytes(Bytes);
    public string Status { get => LocalizationManager.Instance.Translate(_status); set { if (SetProperty(ref _status, value)) OnPropertyChanged(); } }

    public void NotifyLocalizationChanged()
    {
        OnPropertyChanged(nameof(Name)); OnPropertyChanged(nameof(Description)); OnPropertyChanged(nameof(Warning));
        OnPropertyChanged(nameof(PathsText)); OnPropertyChanged(nameof(Status));
    }
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (!SetProperty(ref _isSelected, value)) return;
            if (value && (_status == "Optional — select to scan" || _status == "Not scanned"))
                Status = "Ready to scan";
            else if (!value && _status == "Ready to scan")
                Status = Target.IsOptional ? "Optional — select to scan" : "Not selected";
        }
    }
}
