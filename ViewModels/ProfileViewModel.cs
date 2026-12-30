using System.Diagnostics;
using DarkClean.Helpers;
using DarkClean.Services;

namespace DarkClean.ViewModels;

/// <summary>
/// About page: who makes DarkClean and where to follow the project.
/// </summary>
public sealed class ProfileViewModel : ObservableObject
{
    private string _status = string.Empty;

    public ProfileViewModel()
    {
        OpenSocialCommand = new RelayCommand(parameter => OpenSocial(parameter as string));
    }

    public RelayCommand OpenSocialCommand { get; }
    public string Status { get => _status; private set => SetProperty(ref _status, value); }

    /// <summary>The version badge, taken from the build itself.</summary>
    public string VersionBadgeText =>
        (LocalizationManager.Instance.IsArabic ? "الإصدار " : "VERSION ") + UpdateService.CurrentVersionText;

    /// <summary>Rebuilds the visible text after the interface language changes.</summary>
    public void NotifyLocalizationChanged() => OnPropertyChanged(nameof(VersionBadgeText));

    /// <summary>Opens one of the social profiles in the user's default browser.</summary>
    private void OpenSocial(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Status = (LocalizationManager.Instance.IsArabic ? "تعذر فتح اللينك: " : "Could not open the link: ") + ex.Message;
        }
    }
}
