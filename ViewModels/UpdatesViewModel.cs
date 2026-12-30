using System.Collections.ObjectModel;
using System.Diagnostics;
using DarkClean.Helpers;
using DarkClean.Models;
using DarkClean.Services;

namespace DarkClean.ViewModels;

/// <summary>
/// Updates page: the release history, plus a check for a newer build.
/// </summary>
public sealed class UpdatesViewModel : ObservableObject
{
    private enum StatusState
    {
        Idle,
        Checking,
        UpToDate,
        UpdateAvailable,
        Failed
    }

    private readonly UpdateService _service;
    private StatusState _state = StatusState.Idle;
    private string _status = string.Empty;
    private string _latestVersion = string.Empty;
    private string _latestNotes = string.Empty;
    private string _downloadUrl = string.Empty;
    private bool _isChecking;
    private bool _checkedThisSession;

    public UpdatesViewModel(AppSettingsService settings)
    {
        _service = new UpdateService(settings.Current.UpdateManifestUrl);
        CheckCommand = new AsyncRelayCommand(() => CheckAsync());
        OpenDownloadCommand = new RelayCommand(_ => OpenDownload());
        BuildReleases();
        ApplyStatus();
    }

    public ObservableCollection<UpdateRelease> Releases { get; } = new();

    public AsyncRelayCommand CheckCommand { get; }
    public RelayCommand OpenDownloadCommand { get; }

    public string CurrentVersionText => UpdateService.CurrentVersionText;

    public string Status
    {
        get => _status;
        private set => SetProperty(ref _status, value);
    }

    public bool IsChecking
    {
        get => _isChecking;
        private set
        {
            if (!SetProperty(ref _isChecking, value)) return;
            OnPropertyChanged(nameof(CheckButtonText));
        }
    }

    public string CheckButtonText =>
        LocalizationManager.Instance.Translate(IsChecking ? "Checking..." : "Check for updates");

    /// <summary>True when the manifest reports a build newer than this one, so the sidebar can show a dot.</summary>
    public bool HasUpdate => _state == StatusState.UpdateAvailable;

    public string LatestVersion => _latestVersion;

    public string LatestNotes => _latestNotes;

    public bool HasLatestNotes => !string.IsNullOrWhiteSpace(_latestNotes);

    public bool HasDownloadUrl => !string.IsNullOrWhiteSpace(_downloadUrl);

    /// <summary>Runs once when the window opens, so a new build is noticed without pressing anything.</summary>
    public async Task CheckOnStartupAsync()
    {
        if (_checkedThisSession) return;
        await CheckAsync();
    }

    public async Task CheckAsync()
    {
        if (IsChecking) return;

        IsChecking = true;
        _state = StatusState.Checking;
        ApplyStatus();

        try
        {
            var result = await _service.CheckAsync();
            _checkedThisSession = true;

            if (!result.Succeeded)
            {
                SetUpdate(null, string.Empty, string.Empty);
                _state = StatusState.Failed;
            }
            else if (UpdateService.IsNewerThanCurrent(result.LatestVersion))
            {
                SetUpdate(result.LatestVersion!, result.DownloadUrl ?? string.Empty, string.Join("\n", result.Notes));
                _state = StatusState.UpdateAvailable;
            }
            else
            {
                SetUpdate(null, string.Empty, string.Empty);
                _state = StatusState.UpToDate;
            }
        }
        catch (Exception)
        {
            SetUpdate(null, string.Empty, string.Empty);
            _state = StatusState.Failed;
        }
        finally
        {
            IsChecking = false;
            ApplyStatus();
            BuildReleases();
        }

    }

    /// <summary>Rebuilds the visible text after the interface language changes.</summary>
    public void NotifyLocalizationChanged()
    {
        ApplyStatus();
        BuildReleases();
        OnPropertyChanged(nameof(CheckButtonText));
    }

    private void SetUpdate(string? version, string downloadUrl, string notes)
    {
        _latestVersion = version ?? string.Empty;
        _downloadUrl = downloadUrl;
        _latestNotes = notes;
        OnPropertyChanged(nameof(LatestVersion));
        OnPropertyChanged(nameof(LatestNotes));
        OnPropertyChanged(nameof(HasLatestNotes));
        OnPropertyChanged(nameof(HasDownloadUrl));
        OnPropertyChanged(nameof(HasUpdate));
    }

    private void BuildReleases()
    {
        var arabic = LocalizationManager.Instance.IsArabic;
        var items = ChangelogCatalog.Build(arabic, UpdateService.CurrentVersionText, _latestVersion);
        Releases.Clear();
        foreach (var item in items) Releases.Add(item);
    }

    private void ApplyStatus()
    {
        var arabic = LocalizationManager.Instance.IsArabic;
        Status = _state switch
        {
            StatusState.Checking => arabic ? "بيدور على تحديث..." : "Checking for updates...",
            StatusState.UpToDate => arabic ? "عندك أحدث إصدار." : "You are on the latest version.",
            StatusState.UpdateAvailable => arabic
                ? "في إصدار جديد " + _latestVersion + " متاح."
                : "Version " + _latestVersion + " is available.",
            StatusState.Failed => arabic
                ? "مش قادر أوصل لسيرفر التحديثات. اتأكد من النت وجرب تاني."
                : "Could not reach the update server. Check your connection and try again.",
            _ => arabic
                ? "اضغط تحقق من التحديثات تشوف إذا في إصدار أحدث."
                : "Press check for updates to see if a newer build exists."
        };
        OnPropertyChanged(nameof(HasUpdate));
    }

    private void OpenDownload()
    {
        if (string.IsNullOrWhiteSpace(_downloadUrl)) return;
        try
        {
            Process.Start(new ProcessStartInfo(_downloadUrl) { UseShellExecute = true });
        }
        catch (Exception)
        {
            // A link that cannot be opened leaves the page untouched.
        }
    }
}
