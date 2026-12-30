using System.Windows.Media;
using DarkClean.Helpers;
using DarkClean.Models;

namespace DarkClean.ViewModels;

public sealed class MemoryProcessItemViewModel : ObservableObject
{
    private bool _isSelected;

    public MemoryProcessItemViewModel(ProcessInfo process, bool isSelected = false)
    {
        Process = process;
        _isSelected = isSelected && CanOptimize;
    }

    public ProcessInfo Process { get; }
    public int ProcessId => Process.ProcessId;
    public string Name => Process.Name;
    public string MemoryText => Process.MemoryText;
    public long MemoryBytes => Process.MemoryBytes;
    public string ClassificationText => Process.ClassificationText;
    public ImageSource? ApplicationIcon => Process.ApplicationIcon;
    public bool CanOptimize => Process.CanEnd && Process.ProcessId != Environment.ProcessId;
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, CanOptimize && value);
    }
}
