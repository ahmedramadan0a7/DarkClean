using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows.Threading;
using DarkClean.Helpers;
using DarkClean.Models;
using DarkClean.Services;

namespace DarkClean.ViewModels;

public sealed class PrivacyViewModel : ObservableObject, IDisposable
{
    private readonly PrivacyActivityService _service;
    private readonly DispatcherTimer _timer;
    private bool _isRefreshing;
    private string _status = "Refresh to read Windows privacy activity records.";

    public PrivacyViewModel(PrivacyActivityService service)
    {
        _service = service;
        MicrophoneApps = new ObservableCollection<PrivacyAccessItem>();
        CameraApps = new ObservableCollection<PrivacyAccessItem>();
        RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => !IsRefreshing);
        OpenMicrophoneSettingsCommand = new RelayCommand(_ => OpenSettings("ms-settings:privacy-microphone"));
        OpenCameraSettingsCommand = new RelayCommand(_ => OpenSettings("ms-settings:privacy-webcam"));
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        _timer.Tick += async (_, _) => await RefreshAsync();
    }

    public void StartLiveRefresh()
    {
        if (_timer.IsEnabled) return;
        _timer.Start();
        _ = RefreshAsync();
    }

    public void StopLiveRefresh() => _timer.Stop();

    public ObservableCollection<PrivacyAccessItem> MicrophoneApps { get; }
    public ObservableCollection<PrivacyAccessItem> CameraApps { get; }
    public AsyncRelayCommand RefreshCommand { get; }
    public RelayCommand OpenMicrophoneSettingsCommand { get; }
    public RelayCommand OpenCameraSettingsCommand { get; }
    public bool IsRefreshing { get => _isRefreshing; private set { if (SetProperty(ref _isRefreshing, value)) RefreshCommand.RaiseCanExecuteChanged(); } }
    public string Status { get => _status; private set => SetProperty(ref _status, value); }
    public bool IsMicrophoneEmpty => MicrophoneApps.Count == 0;
    public bool IsCameraEmpty => CameraApps.Count == 0;
    public string MicrophoneEmptyText => LocalizationManager.Instance.IsArabic
        ? "لا توجد سجلات وصول للميكروفون في سجل الخصوصية الذي أتاحه Windows. هذا لا يثبت أن الميكروفون غير مستخدم؛ افتح إعدادات الخصوصية للتحقق."
        : "Windows did not provide microphone access-history entries. This does not prove the microphone is unused; check Windows privacy settings.";
    public string CameraEmptyText => LocalizationManager.Instance.IsArabic
        ? "لا توجد سجلات وصول للكاميرا في سجل الخصوصية الذي أتاحه Windows. هذا لا يثبت أن الكاميرا غير مستخدمة؛ افتح إعدادات الخصوصية للتحقق."
        : "Windows did not provide camera access-history entries. This does not prove the camera is unused; check Windows privacy settings.";

    public async Task RefreshAsync()
    {
        if (IsRefreshing) return;
        IsRefreshing = true;
        try
        {
            var results = await _service.ReadAsync();
            MicrophoneApps.Clear(); CameraApps.Clear();
            foreach (var item in results.Where(x => x.Capability == PrivacyCapability.Microphone)) MicrophoneApps.Add(item);
            foreach (var item in results.Where(x => x.Capability == PrivacyCapability.Camera)) CameraApps.Add(item);
            OnPropertyChanged(nameof(IsMicrophoneEmpty)); OnPropertyChanged(nameof(IsCameraEmpty));
            Status = LocalizationManager.Instance.IsArabic
                ? $"تم تحديث سجل خصوصية Windows • {DateTime.Now:HH:mm:ss} • هذه مؤشرات من سجل النظام وليست قراءة مباشرة مضمونة للمستشعر."
                : $"Read Windows privacy history • {DateTime.Now:HH:mm:ss} • These are Windows usage records, not a guaranteed live sensor feed.";
        }
        catch (Exception ex) { Status = (LocalizationManager.Instance.IsArabic ? "تعذر قراءة سجل الخصوصية: " : "Could not read Windows privacy activity: ") + ex.Message; }
        finally { IsRefreshing = false; }
    }

    public void NotifyLocalizationChanged()
    {
        // Rebind the rows so their computed StateText values are read again in the new language.
        var microphone = MicrophoneApps.ToArray();
        var camera = CameraApps.ToArray();
        MicrophoneApps.Clear(); CameraApps.Clear();
        foreach (var item in microphone) MicrophoneApps.Add(item);
        foreach (var item in camera) CameraApps.Add(item);
        OnPropertyChanged(nameof(IsMicrophoneEmpty)); OnPropertyChanged(nameof(IsCameraEmpty));
        OnPropertyChanged(nameof(MicrophoneEmptyText)); OnPropertyChanged(nameof(CameraEmptyText));
        Status = LocalizationManager.Instance.IsArabic
            ? "هذه مؤشرات من سجل Windows وليست قراءة مباشرة مضمونة للمستشعر. استخدم أزرار إعدادات الخصوصية لمراجعة الصلاحيات."
            : "These are Windows history indicators, not a guaranteed live sensor feed. Use the Windows privacy buttons to review permissions.";
    }

    public void Dispose()
    {
        _timer.Stop();
    }

    private static void OpenSettings(string uri)
    {
        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); }
        catch (Exception ex)
        {
            var prefix = LocalizationManager.Instance.IsArabic ? "تعذر فتح إعدادات Windows. " : "Windows Settings could not be opened. ";
            System.Windows.MessageBox.Show(prefix + ex.Message, "DarkClean", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
        }
    }
}
