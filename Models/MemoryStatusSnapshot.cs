namespace DarkClean.Models;

public sealed record MemoryStatusSnapshot(
    long TotalPhysicalBytes,
    long AvailablePhysicalBytes,
    long UsedPhysicalBytes,
    int UsagePercent,
    long CachedBytes = 0,
    long StandbyBytes = 0)
{
    public string CachedText => HistoryEntry.FormatBytes(CachedBytes);
    public string StandbyText => HistoryEntry.FormatBytes(StandbyBytes);
    public string TotalText => HistoryEntry.FormatBytes(TotalPhysicalBytes);
    public string AvailableText => HistoryEntry.FormatBytes(AvailablePhysicalBytes);
    public string UsedText => HistoryEntry.FormatBytes(UsedPhysicalBytes);
    public string UsageText => $"{UsagePercent}%";
}
