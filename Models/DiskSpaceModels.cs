namespace DarkClean.Models;

/// <summary>One folder or file row in the disk space analyzer.</summary>
public sealed class DiskNode
{
    private static string Ltr(string value) => "\u2066" + value + "\u2069";

    public string Name { get; init; } = string.Empty;
    public string FullPath { get; init; } = string.Empty;
    public bool IsFolder { get; init; }
    public long SizeBytes { get; init; }
    public int FileCount { get; init; }
    public string SizeText { get; init; } = string.Empty;
    public string ShareText { get; init; } = string.Empty;
    public double SharePercent { get; init; }
    public string KindText { get; init; } = string.Empty;
}

/// <summary>Aggregated size for one file extension.</summary>
public sealed class DiskTypeSummary
{
    private static string Ltr(string value) => "\u2066" + value + "\u2069";

    public string Extension { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public int FileCount { get; init; }
    public string SizeText { get; init; } = string.Empty;
    public double SharePercent { get; init; }
    public string CountText { get; init; } = string.Empty;
}

/// <summary>Result of one disk space scan.</summary>
public sealed class DiskScanResult
{
    public string RootPath { get; init; } = string.Empty;
    public DiskTreeNode? Root { get; init; }
    public long TotalBytes { get; init; }
    public int TotalFiles { get; init; }
    public int TotalFolders { get; init; }
    public string TotalText { get; init; } = string.Empty;
    public IReadOnlyList<DiskNode> LargestFiles { get; init; } = Array.Empty<DiskNode>();
    public IReadOnlyList<DiskTypeSummary> FileTypes { get; init; } = Array.Empty<DiskTypeSummary>();
    public bool WasCancelled { get; init; }
    public int SkippedFolderCount { get; init; }
}

public sealed record DiskScanProgress(string CurrentPath, long BytesScanned, int FilesScanned);
