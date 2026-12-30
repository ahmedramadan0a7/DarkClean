using System.Collections.ObjectModel;
using DarkClean.Helpers;
using DarkClean.Models;
using DarkClean.Services;

namespace DarkClean.ViewModels;

/// <summary>Mirrors the Windows background-apps page: one global switch plus a switch per app.</summary>
public sealed class BackgroundAppsViewModel : ObservableObject
{
    private readonly BackgroundAppsService _service;
    private bool _isLoading;
    private bool _globalEnabled = true;
    private string _status = string.Empty;

    public BackgroundAppsViewModel(BackgroundAppsService service)
    {
        _service = service;
        Items = new ObservableCollection<BackgroundAppEntry>();
        RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => !IsLoading);
        _ = RefreshAsync();
    }

    public ObservableCollection<BackgroundAppEntry> Items { get; }
    public AsyncRelayCommand RefreshCommand { get; }

    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (SetProperty(ref _isLoading, value)) RefreshCommand.RaiseCanExecuteChanged();
        }
    }

    /// <summary>The master switch. Off means Windows blocks background activity for every app.</summary>
    public bool GlobalEnabled
    {
        get => _globalEnabled;
        set
        {
            if (!SetProperty(ref _globalEnabled, value)) return;
            var applied = _service.SetGlobalDisabled(!value);
            Status = applied
                ? (LocalizationManager.Instance.IsArabic
                    ? (value ? "تم السماح للتطبيقات بالعمل في الخلفية." : "تم منع كل التطبيقات من العمل في الخلفية.")
                    : (value ? "Apps can run in the background." : "Background activity is turned off for all apps."))
                : (LocalizationManager.Instance.IsArabic ? "تعذر تغيير الإعداد العام." : "Could not change the global setting.");
            OnPropertyChanged(nameof(IsListEnabled));
        }
    }

    public bool IsListEnabled => GlobalEnabled;

    public string Status { get => _status; private set => SetProperty(ref _status, value); }
    public string CountText => LocalizationManager.Instance.IsArabic
        ? $"{Items.Count:N0} تطبيق • {Items.Count(x => x.IsEnabled):N0} مسموح"
        : $"{Items.Count:N0} apps • {Items.Count(x => x.IsEnabled):N0} allowed";

    public async Task RefreshAsync()
    {
        if (IsLoading) return;
        IsLoading = true;
        try
        {
            var globalEnabled = await Task.Run(() => !_service.GetGlobalDisabled());
            var rows = await Task.Run(() => _service.Load(OnToggle));
            _globalEnabled = globalEnabled;
            OnPropertyChanged(nameof(GlobalEnabled));
            OnPropertyChanged(nameof(IsListEnabled));
            Items.Clear();
            foreach (var row in rows) Items.Add(row);
            OnPropertyChanged(nameof(CountText));
            Status = LocalizationManager.Instance.IsArabic
                ? "ده نفس الإعداد اللي في Windows: التطبيقات الممنوعة مش بتستقبل إشعارات ولا بتتحدث وهي مقفولة."
                : "This is the same setting Windows uses: blocked apps cannot receive notifications or update while closed.";
        }
        catch (Exception ex)
        {
            Status = (LocalizationManager.Instance.IsArabic ? "تعذر قراءة تطبيقات الخلفية: " : "Could not read background apps: ") + ex.Message;
        }
        finally { IsLoading = false; }
    }

    private void OnToggle(BackgroundAppEntry entry, bool enabled)
    {
        var applied = _service.SetAppDisabled(entry, !enabled);
        Status = applied
            ? (LocalizationManager.Instance.IsArabic
                ? (enabled ? $"{entry.Name} مسموح له بالعمل في الخلفية." : $"{entry.Name} ممنوع من العمل في الخلفية.")
                : (enabled ? $"{entry.Name} can run in the background." : $"{entry.Name} is blocked from running in the background."))
            : (LocalizationManager.Instance.IsArabic ? $"تعذر تغيير حالة {entry.Name}." : $"Could not change the state of {entry.Name}.");
        OnPropertyChanged(nameof(CountText));
    }

    public void NotifyLocalizationChanged()
    {
        OnPropertyChanged(nameof(CountText));
        _ = RefreshAsync();
    }
}
