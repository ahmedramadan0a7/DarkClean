using System.Collections.ObjectModel;
using DarkClean.Helpers;
using DarkClean.Models;
using DarkClean.Services;

namespace DarkClean.ViewModels;

/// <summary>Lists the apps Windows starts at sign-in and lets each one be switched off.</summary>
public sealed class StartupAppsViewModel : ObservableObject
{
    private readonly StartupAppsService _service;
    private bool _isLoading;
    private string _status = string.Empty;

    public StartupAppsViewModel(StartupAppsService service)
    {
        _service = service;
        Items = new ObservableCollection<StartupAppEntry>();
        RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => !IsLoading);
        _ = RefreshAsync();
    }

    public ObservableCollection<StartupAppEntry> Items { get; }
    public AsyncRelayCommand RefreshCommand { get; }

    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (SetProperty(ref _isLoading, value)) RefreshCommand.RaiseCanExecuteChanged();
        }
    }

    public string Status { get => _status; private set => SetProperty(ref _status, value); }
    public string CountText => LocalizationManager.Instance.IsArabic
        ? $"{Items.Count:N0} برنامج • {Items.Count(x => x.IsEnabled):N0} مفعّل"
        : $"{Items.Count:N0} apps • {Items.Count(x => x.IsEnabled):N0} enabled";

    public async Task RefreshAsync()
    {
        if (IsLoading) return;
        IsLoading = true;
        try
        {
            var rows = await Task.Run(() => _service.Load(OnToggle));
            Items.Clear();
            foreach (var row in rows) Items.Add(row);
            OnPropertyChanged(nameof(CountText));
            Status = LocalizationManager.Instance.IsArabic
                ? "الإيقاف من هنا بيوقف تشغيل البرنامج مع Windows بس، ومش بيحذفه ومش بيمسح مفتاحه من الريجستري."
                : "Switching an app off only stops it starting with Windows. Nothing is deleted and no registry entry is removed.";
        }
        catch (Exception ex)
        {
            Status = (LocalizationManager.Instance.IsArabic ? "تعذر قراءة برامج بدء التشغيل: " : "Could not read startup apps: ") + ex.Message;
        }
        finally { IsLoading = false; }
    }

    private void OnToggle(StartupAppEntry entry, bool enabled)
    {
        var applied = _service.SetEnabled(entry, enabled);
        if (!applied)
        {
            Status = LocalizationManager.Instance.IsArabic
                ? $"تعذر تغيير حالة {entry.Name}."
                : $"Could not change the state of {entry.Name}.";
            return;
        }

        Status = LocalizationManager.Instance.IsArabic
            ? (enabled ? $"تم تفعيل {entry.Name} مع بدء التشغيل." : $"تم إيقاف {entry.Name} من بدء التشغيل.")
            : (enabled ? $"{entry.Name} will start with Windows." : $"{entry.Name} will no longer start with Windows.");
        OnPropertyChanged(nameof(CountText));
    }

    public void NotifyLocalizationChanged()
    {
        OnPropertyChanged(nameof(CountText));
        _ = RefreshAsync();
    }
}
