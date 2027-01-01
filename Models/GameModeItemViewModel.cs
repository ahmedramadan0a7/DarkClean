using DarkClean.Helpers;
using DarkClean.Models;

namespace DarkClean.ViewModels;

public sealed class GameModeItemViewModel : ObservableObject
{
    private bool _isSelected;
    private bool _isLowerPrioritySelected;
    private bool _isSelectedGame;

    public GameModeItemViewModel(ProcessInfo process, bool isManual = false, bool isAvailable = true)
    {
        Process = process;
        IsManual = isManual;
        IsAvailable = isAvailable;
    }

    public ProcessInfo Process { get; }

    /// <summary>True when the user added this game by hand instead of it being detected.</summary>
    public bool IsManual { get; }

    /// <summary>False for a hand-added game that is not running right now.</summary>
    public bool IsAvailable { get; }

    public int ProcessId => Process.ProcessId;
    public string Name => Process.Name;
    public string DisplayName => IsAvailable
        ? Name
        : Name + (LocalizationManager.Instance.IsArabic ? " — مش شغالة" : " — not running");
    public string ExecutablePath => Process.ExecutablePath;
    public string Publisher => Process.Publisher;
    public System.Windows.Media.ImageSource? Icon => Process.ApplicationIcon;

    /// <summary>Requests a normal WM_CLOSE from the selected app.</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (!SetProperty(ref _isSelected, value && !IsSelectedGame)) return;
            if (value) IsLowerPrioritySelected = false;
        }
    }

    /// <summary>Temporarily lowers the selected app's priority; its original value is restored.</summary>
    public bool IsLowerPrioritySelected
    {
        get => _isLowerPrioritySelected;
        set
        {
            if (!SetProperty(ref _isLowerPrioritySelected, value && !IsSelectedGame)) return;
            if (value) IsSelected = false;
        }
    }

    public bool IsSelectedGame
    {
        get => _isSelectedGame;
        set
        {
            if (!SetProperty(ref _isSelectedGame, value)) return;
            if (value)
            {
                IsSelected = false;
                IsLowerPrioritySelected = false;
            }
            OnPropertyChanged(nameof(IsCloseEligible));
        }
    }

    public bool IsCloseEligible => !IsSelectedGame;
    public string SelectionRoleText => IsSelectedGame ? LocalizationManager.Instance.Translate("Selected game") : string.Empty;
    public void NotifyLocalizationChanged() => OnPropertyChanged(nameof(SelectionRoleText));
}
