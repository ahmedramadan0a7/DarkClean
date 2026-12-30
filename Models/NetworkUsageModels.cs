using System.Windows.Media;
using DarkClean.Helpers;

namespace DarkClean.Models;

public sealed class NetworkProcessUsage
{
    public string Name { get; init; } = string.Empty;
    public int ProcessId { get; init; }
    public string ExecutablePath { get; init; } = string.Empty;
    public ImageSource? ApplicationIcon { get; init; }
    public ProcessClassification Classification { get; init; } = ProcessClassification.Unknown;
    public string ClassificationText => LocalizationManager.Instance.Translate(Classification == ProcessClassification.ThirdParty ? "Third-party" : "Unknown");
    public string ConnectionKind { get; init; } = "Observed connection";
    public string ConnectionKindText => LocalizationManager.Instance.Translate(ConnectionKind);
    public double DownloadBytesPerSecond { get; init; }
    public double UploadBytesPerSecond { get; init; }
    public long SessionDownloadedBytes { get; init; }
    public long SessionUploadedBytes { get; init; }
    public bool IsMonitoring { get; init; }
    public bool IsPerAppCaptureAvailable { get; init; }
    public bool HasPerAppTrafficSample { get; init; }
    public string DownloadRateText => !IsPerAppCaptureAvailable
        ? AttributionUnavailableText
        : !HasPerAppTrafficSample ? LocalizationManager.Instance.Translate("Waiting for traffic") : FormatRate(DownloadBytesPerSecond);
    public string UploadRateText => !IsPerAppCaptureAvailable
        ? AttributionUnavailableText
        : !HasPerAppTrafficSample ? LocalizationManager.Instance.Translate("Waiting for traffic") : FormatRate(UploadBytesPerSecond);
    public string SessionDownloadedText => IsPerAppCaptureAvailable && HasPerAppTrafficSample ? HistoryEntry.FormatBytes(SessionDownloadedBytes) : "—";
    public string SessionUploadedText => IsPerAppCaptureAvailable && HasPerAppTrafficSample ? HistoryEntry.FormatBytes(SessionUploadedBytes) : "—";
    private string AttributionUnavailableText => LocalizationManager.Instance.Translate("Run as admin");

    private static string FormatRate(double value)
    {
        if (!double.IsFinite(value) || value <= 0) return "0 B/s";
        if (value < 1024) return $"{value:0.##} B/s";
        var units = new[] { "KB/s", "MB/s", "GB/s", "TB/s" };
        var scaled = value;
        foreach (var unit in units)
        {
            scaled /= 1024d;
            if (scaled < 1024d || unit == units[^1]) return $"{scaled:0.##} {unit}";
        }
        return $"{value:0.##} B/s";
    }
}

public sealed class NetworkAppHistoryUsage
{
    public string Name { get; init; } = string.Empty;
    public string ExecutablePath { get; init; } = string.Empty;
    public ImageSource? ApplicationIcon { get; init; }
    public long DownloadedBytes { get; init; }
    public long UploadedBytes { get; init; }
    public long TotalBytes => DownloadedBytes + UploadedBytes;
    public string DownloadedText => HistoryEntry.FormatBytes(DownloadedBytes);
    public string UploadedText => HistoryEntry.FormatBytes(UploadedBytes);
    public string TotalText => HistoryEntry.FormatBytes(TotalBytes);
}

public sealed class NetworkUsageSnapshot
{
    public double DownloadBytesPerSecond { get; init; }
    public double UploadBytesPerSecond { get; init; }
    public bool HasAdapterRateSample { get; init; }
    public int ActiveAdapterCount { get; init; }
    public long Last30DaysDownloadedBytes { get; init; }
    public long Last30DaysUploadedBytes { get; init; }
    public DateTime FirstRecordedDate { get; init; }
    public DateTime LastRecordedDate { get; init; }
    public bool IsWindowsHistoryAvailable { get; init; }
    public string HistoryInterfaceName { get; init; } = string.Empty;
    public DateTime? UsageResetAtLocal { get; init; }
    public string HistoryStatus { get; init; } = string.Empty;
    public IReadOnlyList<NetworkProcessUsage> ActiveProcesses { get; init; } = Array.Empty<NetworkProcessUsage>();
    public IReadOnlyList<NetworkAppHistoryUsage> TopApplications { get; init; } = Array.Empty<NetworkAppHistoryUsage>();

    public static NetworkUsageSnapshot Empty { get; } = new();
}

public sealed record PingTestResult(
    string Host,
    int Sent,
    int Received,
    double AverageMs,
    long MinimumMs,
    long MaximumMs,
    double JitterMs,
    IReadOnlyList<long> SuccessfulRoundTrips,
    string Summary)
{
    public double PacketLossPercent => Sent <= 0 ? 0 : (Sent - Received) * 100d / Sent;
}
