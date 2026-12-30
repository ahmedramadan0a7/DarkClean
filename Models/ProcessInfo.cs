using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using DarkClean.Helpers;

namespace DarkClean.Models;

public enum ProcessClassification
{
    ThirdParty,
    Unknown,
    Windows
}

public sealed class ProcessInfo : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public void NotifyLocalizationChanged() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ClassificationText)));

    public int ProcessId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string ExecutablePath { get; init; } = string.Empty;
    public string Publisher { get; init; } = "Unavailable";
    public ImageSource? ApplicationIcon { get; init; }
    public double CpuPercent { get; init; }
    public long MemoryBytes { get; init; }
    public ProcessClassification Classification { get; init; }
    public bool IsProtectedSecurityProduct => ProcessSafetyClassifier.IsProtectedSecurityProduct(Name, ExecutablePath, Publisher);
    public bool CanEnd => Classification == ProcessClassification.ThirdParty && !IsProtectedSecurityProduct;
    public string MemoryText => HistoryEntry.FormatBytes(MemoryBytes);
    public string CpuText => $"{CpuPercent:0.0}%";
    public string ClassificationText => LocalizationManager.Instance.Translate(Classification == ProcessClassification.ThirdParty ? "Third-party" : "Unknown");
}
