namespace DarkClean.Models;

/// <summary>Read-only summary of one fixed local drive for the dashboard storage card.</summary>
public sealed class DriveSnapshot
{
    public string Name { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public string TotalText { get; init; } = string.Empty;
    public string FreeText { get; init; } = string.Empty;
    public double UsedPercent { get; init; }
    public bool IsSystemDrive { get; init; }
}
