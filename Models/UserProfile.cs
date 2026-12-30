using DarkClean.Helpers;

namespace DarkClean.Models;

/// <summary>One personal link shown on the About me page.</summary>
public sealed class ProfileLink : ObservableObject
{
    private string _label = string.Empty;
    private string _url = string.Empty;

    public string Label { get => _label; set => SetProperty(ref _label, value); }
    public string Url { get => _url; set => SetProperty(ref _url, value); }
}

/// <summary>What the user writes about themselves: a name, a short line, a longer note and links.</summary>
public sealed class UserProfile
{
    public string DisplayName { get; set; } = string.Empty;
    public string Tagline { get; set; } = string.Empty;
    public string About { get; set; } = string.Empty;
    public List<ProfileLink> Links { get; set; } = new();
}
