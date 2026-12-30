namespace DarkClean.Models;

public sealed class SystemSnapshot
{
    public string DeviceName { get; init; } = "Unknown";
    public string WindowsVersion { get; init; } = "Windows";
    public string CpuName { get; init; } = "Unknown";
    public string GpuName { get; init; } = "Not detected";
    public string MemoryText { get; init; } = "Unknown";
    public int ThirdPartyProcessCount { get; init; }
    public string CleanableSizeText { get; init; } = "Not scanned";
    public string LastCleanedText { get; init; } = "Never";
    public IReadOnlyList<DriveSnapshot> Drives { get; init; } = Array.Empty<DriveSnapshot>();
}
