namespace DarkClean.Models;

public sealed class CleanupTarget
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required IReadOnlyList<string> Paths { get; init; }
    public string? Warning { get; init; }
    public string Description { get; init; } = string.Empty;
    public bool IsOptional { get; init; }
}

public sealed class CleanupScanResult
{
    public int FileCount { get; set; }
    public long TotalBytes { get; set; }
    public List<string> ScanWarnings { get; } = [];
    public List<string> Files { get; } = [];
    public List<string> MissingRoots { get; } = [];
    public List<string> AccessDeniedPaths { get; } = [];
}

public sealed record CleanupFileSet(CleanupTarget Target, IReadOnlyList<string> Files);

public sealed class CleanupFailure
{
    public required string Path { get; init; }
    public required string Reason { get; init; }
}

public sealed class CleanupProgress
{
    public required string TargetName { get; init; }
    public int CompletedFiles { get; init; }
    public int TotalFiles { get; init; }
    public string CurrentPath { get; init; } = string.Empty;
}

public sealed class CleanupOperationResult
{
    public int DeletedFiles { get; set; }
    public long FreedBytes { get; set; }
    public List<CleanupFailure> Failures { get; } = [];
    public List<string> CleanedSections { get; } = [];
}
