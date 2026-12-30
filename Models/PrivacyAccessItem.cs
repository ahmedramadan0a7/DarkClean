using System.Windows.Media;

namespace DarkClean.Models;

public enum PrivacyCapability { Microphone, Camera }

public sealed class PrivacyAccessItem
{
    public PrivacyCapability Capability { get; init; }
    public string ApplicationName { get; init; } = "Unknown application";
    public string ApplicationId { get; init; } = string.Empty;
    public string ExecutablePath { get; init; } = string.Empty;
    public ImageSource? ApplicationIcon { get; init; }
    public string RegistrySource { get; init; } = string.Empty;
    public DateTime? LastStarted { get; init; }
    public DateTime? LastStopped { get; init; }
    public bool IsAllowed { get; init; }
    public bool HasRecentActivity { get; init; }
    public bool LooksActive { get; init; }
    public string StateText => DarkClean.Helpers.LocalizationManager.Instance.Translate(!IsAllowed ? "Blocked" : LooksActive ? "Windows indicates active use" : HasRecentActivity ? "Used recently" : "Allowed");
    public string LastAccessText => LastStarted is null ? DarkClean.Helpers.LocalizationManager.Instance.Translate("Not recorded") : LastStarted.Value.ToLocalTime().ToString("g");
}
