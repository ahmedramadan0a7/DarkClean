using System.Collections.ObjectModel;
using System.Windows;
using DarkClean.Helpers;
using DarkClean.Models;
using DarkClean.Services;

namespace DarkClean.ViewModels;

/// <summary>The services page: what each one does, and a switch for the ones nobody needs.</summary>
public sealed class ServicesViewModel : ObservableObject
{
    private readonly WindowsServicesService _service;
    private bool _isLoading;
    private bool _isBulkRunning;
    private string _status = string.Empty;

    public ServicesViewModel(WindowsServicesService service)
    {
        _service = service;
        SafeItems = new ObservableCollection<ServiceEntry>();
        ConditionalItems = new ObservableCollection<ServiceEntry>();
        RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => !IsLoading);
        RestoreAllCommand = new RelayCommand(_ => RestoreAll(), _ => HasBackup);
        ElevateCommand = new RelayCommand(_ => Elevate());
        _ = RefreshAsync();
    }

    public ObservableCollection<ServiceEntry> SafeItems { get; }
    public ObservableCollection<ServiceEntry> ConditionalItems { get; }
    public AsyncRelayCommand RefreshCommand { get; }
    public RelayCommand RestoreAllCommand { get; }
    public RelayCommand ElevateCommand { get; }

    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (SetProperty(ref _isLoading, value)) RefreshCommand.RaiseCanExecuteChanged();
        }
    }

    public bool IsElevated => _service.IsElevated;
    public bool ShowElevationNote => !IsElevated;
    public bool HasBackup => _service.HasBackup;

    public string SafeLabel => LocalizationManager.Instance.IsArabic ? "مفيش منها فايدة" : "Nothing you use";
    public string ConditionalLabel => LocalizationManager.Instance.IsArabic ? "قفلها لو مش بتستخدمها" : "Only if you do not use it";
    public string ElevationNote => LocalizationManager.Instance.IsArabic
        ? "التغيير محتاج صلاحية مدير. البرنامج هيطلبها منك مرة واحدة."
        : "Changing a service needs administrator rights. Windows will ask once.";
    public string ElevateLabel => LocalizationManager.Instance.IsArabic ? "أعد التشغيل كمدير" : "Restart as administrator";
    public string SelectAllText => LocalizationManager.Instance.IsArabic ? "تحديد الكل" : "Select all";

    /// <summary>The tick at the top of the first card, reflecting that whole group.</summary>
    public bool AllSafeSelected
    {
        get => SafeItems.Count > 0 && SafeItems.All(row => row.IsEnabled);
        set
        {
            if (value == AllSafeSelected) return;
            _ = SetGroupAsync(SafeItems.ToList(), value);
        }
    }

    /// <summary>The tick at the top of the second card.</summary>
    public bool AllConditionalSelected
    {
        get => ConditionalItems.Count > 0 && ConditionalItems.All(row => row.IsEnabled);
        set
        {
            if (value == AllConditionalSelected) return;
            _ = SetGroupAsync(ConditionalItems.ToList(), value);
        }
    }

    public string RestoreLabel => LocalizationManager.Instance.IsArabic ? "رجّع كل حاجة" : "Restore all";

    public string CountText
    {
        get
        {
            var all = SafeItems.Concat(ConditionalItems).ToList();
            var stopped = all.Count(row => !row.IsEnabled);
            return LocalizationManager.Instance.IsArabic
                ? $"{all.Count:N0} خدمة • {stopped:N0} مقفولة"
                : $"{all.Count:N0} services • {stopped:N0} switched off";
        }
    }

    public string Status { get => _status; private set => SetProperty(ref _status, value); }

    public async Task RefreshAsync()
    {
        if (IsLoading) return;
        IsLoading = true;
        try
        {
            var rows = await Task.Run(() => _service.Load(OnToggle));
            SafeItems.Clear();
            ConditionalItems.Clear();
            foreach (var row in rows)
            {
                row.RunToggle = OnRunToggle;
                if (row.Risk == ServiceRisk.Safe) SafeItems.Add(row);
                else ConditionalItems.Add(row);
            }

            OnPropertyChanged(nameof(CountText));
            OnPropertyChanged(nameof(AllSafeSelected));
            OnPropertyChanged(nameof(AllConditionalSelected));
            OnPropertyChanged(nameof(IsElevated));
            OnPropertyChanged(nameof(ShowElevationNote));
            OnPropertyChanged(nameof(HasBackup));
            RestoreAllCommand.RaiseCanExecuteChanged();
            Status = LocalizationManager.Instance.IsArabic
                ? "قفل الخدمة بيوقف تشغيلها، ومش بيمسحها. زرار «رجّع كل حاجة» بيرجّعها زي ما كانت."
                : "Switching a service off only stops it starting. Nothing is deleted, and Restore all puts it back.";
        }
        catch (Exception ex)
        {
            Status = (LocalizationManager.Instance.IsArabic ? "تعذر قراءة الخدمات: " : "Could not read services: ") + ex.Message;
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void OnToggle(ServiceEntry entry, bool enabled)
    {
        var result = _service.SetEnabled(entry, enabled);
        if (result == ServiceChangeResult.Applied)
        {
            Status = LocalizationManager.Instance.IsArabic
                ? (enabled ? $"{entry.Title} هتشتغل زي الأول." : $"{entry.Title} اتقفلت.")
                : (enabled ? $"{entry.Title} is back on." : $"{entry.Title} is switched off.");
            OnPropertyChanged(nameof(CountText));
            OnPropertyChanged(nameof(HasBackup));
            RestoreAllCommand.RaiseCanExecuteChanged();
            return;
        }

        entry.Revert(!enabled);
        Status = result == ServiceChangeResult.NeedsAdministrator
            ? (LocalizationManager.Instance.IsArabic
                ? "محتاج صلاحية مدير عشان تغيّر الخدمة دي."
                : "This change needs administrator rights.")
            : (LocalizationManager.Instance.IsArabic ? "تعذر تغيير الخدمة دي." : "Could not change this service.");
    }

    private void OnRunToggle(ServiceEntry entry)
    {
        var arabic = LocalizationManager.Instance.IsArabic;

        if (entry.IsRunning)
        {
            var stopResult = _service.SetRunning(entry.Key, false);
            if (stopResult == ServiceChangeResult.Applied)
            {
                entry.IsRunning = _service.IsRunning(entry.Key);
                Status = arabic ? $"{entry.Title} اتوقفت." : $"{entry.Title} is stopped.";
                return;
            }

            if (stopResult == ServiceChangeResult.NotStoppable)
            {
                ForceStop(entry);
                return;
            }

            Status = stopResult == ServiceChangeResult.NeedsAdministrator
                ? (arabic ? "إيقاف الخدمة محتاج صلاحية مدير." : "Stopping a service needs administrator rights.")
                : (arabic ? "تعذر إيقاف الخدمة دي." : "Could not stop this service.");
            return;
        }

        var startResult = _service.SetRunning(entry.Key, true);
        entry.IsRunning = _service.IsRunning(entry.Key);
        if (startResult == ServiceChangeResult.Applied && entry.IsRunning)
        {
            entry.Revert(true);
            Status = arabic ? $"{entry.Title} اشتغلت." : $"{entry.Title} is running.";
            OnPropertyChanged(nameof(CountText));
            return;
        }

        Status = startResult == ServiceChangeResult.NeedsAdministrator
            ? (arabic ? "تشغيل الخدمة محتاج صلاحية مدير." : "Starting a service needs administrator rights.")
            : (arabic ? "تعذر تشغيل الخدمة دي." : "Could not start this service.");
    }

    /// <summary>Windows refused a normal stop, so the service is forced off instead.</summary>
    private void ForceStop(ServiceEntry entry)
    {
        var arabic = LocalizationManager.Instance.IsArabic;
        var result = _service.ForceStop(entry);

        switch (result)
        {
            case ServiceForceResult.WaitsForRestart:
                entry.Revert(false);
                entry.IsRunning = _service.IsRunning(entry.Key);
                Status = arabic
                    ? $"{entry.Title} ويندوز مش بيسمح بإيقافها وهي شغالة. قفلتها من التشغيل مع ويندوز، وهتفضل شغالة لحد ما تعيد تشغيل الجهاز وبعدها مش هترجع."
                    : $"{entry.Title} cannot be stopped while it runs. It is switched off for the next start, keeps running until Windows restarts, and does not come back after that.";
                break;

            case ServiceForceResult.NeedsAdministrator:
                Status = arabic ? "الإيقاف بالقوة محتاج صلاحية مدير." : "Forcing a service off needs administrator rights.";
                break;

            default:
                Status = arabic ? "تعذر إيقاف الخدمة دي بالقوة." : "Could not force this service off.";
                break;
        }

        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(HasBackup));
        RestoreAllCommand.RaiseCanExecuteChanged();
    }

    /// <summary>Applies one state to every service in a card, off the UI thread.</summary>
    private async Task SetGroupAsync(IReadOnlyList<ServiceEntry> group, bool enable)
    {
        if (_isBulkRunning || group.Count == 0) return;
        _isBulkRunning = true;
        try
        {
            var result = ServiceChangeResult.Applied;
            await Task.Run(() =>
            {
                foreach (var row in group)
                {
                    if (row.IsEnabled == enable) continue;
                    var outcome = _service.SetStartMode(row.Key, enable);
                    if (outcome != ServiceChangeResult.Applied) result = outcome;
                }
            });

            await RefreshAsync();
            Status = result == ServiceChangeResult.NeedsAdministrator
                ? (LocalizationManager.Instance.IsArabic
                    ? "بعض التغييرات محتاجة صلاحية مدير."
                    : "Some of those changes need administrator rights.")
                : (LocalizationManager.Instance.IsArabic
                    ? (enable ? "فعّلت كل الخدمات في القسم ده." : "قفلت كل الخدمات في القسم ده. تقدر ترجّعها بزرار رجّع كل حاجة.")
                    : (enable ? "Every service in this card is switched on." : "Every service in this card is switched off. Restore all puts them back."));
        }
        finally
        {
            _isBulkRunning = false;
        }
    }

    private void RestoreAll()
    {
        var result = _service.RestoreAll();
        Status = result switch
        {
            ServiceChangeResult.Applied => LocalizationManager.Instance.IsArabic
                ? "رجّعت كل الخدمات زي ما كانت."
                : "Every service is back to how it was.",
            ServiceChangeResult.NeedsAdministrator => LocalizationManager.Instance.IsArabic
                ? "محتاج صلاحية مدير عشان يرجّع الخدمات."
                : "Restoring services needs administrator rights.",
            _ => LocalizationManager.Instance.IsArabic ? "مفيش حاجة أرجّعها." : "There is nothing to restore."
        };
        _ = RefreshAsync();
    }

    private void Elevate()
    {
        if (ElevationHelper.TryRestartAsAdministrator())
        {
            Application.Current.Shutdown();
            return;
        }

        Status = LocalizationManager.Instance.IsArabic ? "تم إلغاء طلب الصلاحية." : "The elevation prompt was cancelled.";
    }

    public void NotifyLocalizationChanged()
    {
        OnPropertyChanged(nameof(SafeLabel));
        OnPropertyChanged(nameof(ConditionalLabel));
        OnPropertyChanged(nameof(ElevationNote));
        OnPropertyChanged(nameof(ElevateLabel));
        OnPropertyChanged(nameof(RestoreLabel));
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(SelectAllText));
        _ = RefreshAsync();
    }
}
