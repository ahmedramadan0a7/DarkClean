namespace DarkClean.Models;

/// <summary>
/// One entry in the updates list: a released version and what changed in it.
/// </summary>
public sealed class UpdateRelease
{
    public string Version { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Date { get; init; } = string.Empty;
    public IReadOnlyList<string> Highlights { get; init; } = Array.Empty<string>();

    /// <summary>"الحالي" / "جديد" or empty when the entry needs no badge.</summary>
    public string BadgeText { get; init; } = string.Empty;

    public bool HasBadge => !string.IsNullOrEmpty(BadgeText);
}
