using System.Collections.Concurrent;
using DarkClean.Helpers;
using DarkClean.Models;

namespace DarkClean.Services;

/// <summary>
/// Read-only disk space analysis. Each top-level folder is walked on its own thread, folder sizes
/// are then summed bottom-up, and the result is turned into a tree the window can expand.
/// It never deletes, moves or modifies anything.
/// </summary>
public sealed class DiskSpaceAnalyzerService
{
    private const int MaxDepth = 64;
    private const int LargestFileLimit = 100;
    private const int TypeLimit = 12;

    public Task<DiskScanResult> ScanAsync(string rootPath, IProgress<DiskScanProgress>? progress, CancellationToken token) =>
        Task.Run(() => Scan(rootPath, progress, token), token);

    private static DiskScanResult Scan(string rootPath, IProgress<DiskScanProgress>? progress, CancellationToken token)
    {
        var root = Path.GetFullPath(rootPath);
        var folders = new ConcurrentDictionary<string, FolderAgg>(StringComparer.OrdinalIgnoreCase);
        var types = new ConcurrentDictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var typeCounts = new ConcurrentDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var tracker = new FileTracker();
        var counters = new CounterBox();
        var throttle = new ProgressThrottle();
        var cancelled = false;

        var rootAgg = new FolderAgg { Path = root, Depth = 0 };
        folders[root] = rootAgg;
        var topLevel = new List<string>();

        try
        {
            var rootInfo = new DirectoryInfo(root);
            rootAgg.LastWrite = rootInfo.LastWriteTime;
            foreach (var entry in Enumerate(rootInfo))
            {
                token.ThrowIfCancellationRequested();
                if (entry is DirectoryInfo directory) topLevel.Add(directory.FullName);
                else if (entry is FileInfo file) RegisterFile(rootAgg, file, types, typeCounts, tracker, counters);
            }

            var options = new ParallelOptions
            {
                MaxDegreeOfParallelism = Math.Max(2, Math.Min(8, Environment.ProcessorCount)),
                CancellationToken = token
            };

            Parallel.ForEach(topLevel, options, path =>
            {
                try
                {
                    Walk(path, 1, folders, types, typeCounts, tracker, counters, throttle, progress, token);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception) { }
            });

            progress?.Report(new DiskScanProgress(root, Interlocked.Read(ref counters.Bytes), Volatile.Read(ref counters.Files)));
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }
        catch (Exception)
        {
            // Whatever was measured is still returned.
        }

        SumUpwards(folders);
        var childrenByParent = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in folders.Values)
        {
            if (folder.Depth == 0) continue;
            var parentPath = Path.GetDirectoryName(folder.Path);
            if (string.IsNullOrEmpty(parentPath)) continue;
            if (!childrenByParent.TryGetValue(parentPath, out var list)) childrenByParent[parentPath] = list = new List<string>();
            list.Add(folder.Path);
        }

        var tree = BuildTree(root, 0, folders, childrenByParent, token);
        tree.SortChildren();
        tree.LoadRoot();

        var largest = tracker.Largest()
            .Select(f => new DiskNode
            {
                Name = Path.GetFileName(f.Path),
                FullPath = f.Path,
                IsFolder = false,
                SizeBytes = f.Size,
                FileCount = 1,
                SizeText = "\u2066" + HistoryEntry.FormatBytes(f.Size) + "\u2069",
                KindText = LocalizationManager.Instance.IsArabic ? "ملف" : "File",
                SharePercent = tree.SizeBytes > 0 ? f.Size * 100d / tree.SizeBytes : 0d,
                ShareText = tree.SizeBytes > 0 ? "\u2066" + (f.Size * 100d / tree.SizeBytes).ToString("0.0") + "%\u2069" : "-"
            })
            .ToArray();

        var summaries = types
            .OrderByDescending(pair => pair.Value)
            .Take(TypeLimit)
            .Select(pair => new DiskTypeSummary
            {
                Extension = pair.Key,
                SizeBytes = pair.Value,
                FileCount = typeCounts.TryGetValue(pair.Key, out var count) ? count : 0,
                SizeText = "\u2066" + HistoryEntry.FormatBytes(pair.Value) + "\u2069",
                SharePercent = tree.SizeBytes > 0 ? pair.Value * 100d / tree.SizeBytes : 0d,
                CountText = (typeCounts.TryGetValue(pair.Key, out var c2) ? c2 : 0).ToString("N0")
            })
            .ToArray();

        return new DiskScanResult
        {
            RootPath = root,
            Root = tree,
            TotalBytes = tree.SizeBytes,
            TotalFiles = tree.FileCount,
            TotalFolders = tree.FolderCount,
            TotalText = HistoryEntry.FormatBytes(tree.SizeBytes),
            LargestFiles = largest,
            FileTypes = summaries,
            WasCancelled = cancelled
        };
    }

    /// <summary>Walks one folder subtree on the calling thread, recording every folder it meets.</summary>
    private static void Walk(string start, int startDepth, ConcurrentDictionary<string, FolderAgg> folders,
        ConcurrentDictionary<string, long> types, ConcurrentDictionary<string, int> typeCounts, FileTracker tracker,
        CounterBox counters, ProgressThrottle throttle, IProgress<DiskScanProgress>? progress, CancellationToken token)
    {
        var stack = new Stack<(string Path, int Depth)>();
        stack.Push((start, startDepth));

        while (stack.Count > 0)
        {
            token.ThrowIfCancellationRequested();
            var (path, depth) = stack.Pop();
            var info = new DirectoryInfo(path);
            var agg = new FolderAgg { Path = path, Depth = depth };
            try { agg.LastWrite = info.LastWriteTime; }
            catch (Exception) { }
            folders[path] = agg;

            throttle.Report(progress, path, Interlocked.Read(ref counters.Bytes), Volatile.Read(ref counters.Files));

            foreach (var entry in Enumerate(info))
            {
                try
                {
                    if (entry is DirectoryInfo directory)
                    {
                        if (depth + 1 <= MaxDepth) stack.Push((directory.FullName, depth + 1));
                    }
                    else if (entry is FileInfo file)
                    {
                        var length = file.Length;
                        agg.DirectBytes += length;
                        agg.DirectFiles++;
                        Interlocked.Add(ref counters.Bytes, length);
                        Interlocked.Increment(ref counters.Files);
                        tracker.Add(file.FullName, length);
                        var extension = Path.GetExtension(file.FullName);
                        if (string.IsNullOrWhiteSpace(extension)) extension = LocalizationManager.Instance.IsArabic ? "(بدون امتداد)" : "(no extension)";
                        types.AddOrUpdate(extension, length, (_, current) => current + length);
                        typeCounts.AddOrUpdate(extension, 1, (_, current) => current + 1);
                    }
                }
                catch (Exception) { }
            }
        }
    }

    private static void RegisterFile(FolderAgg folder, FileInfo file, ConcurrentDictionary<string, long> types,
        ConcurrentDictionary<string, int> typeCounts, FileTracker tracker, CounterBox counters)
    {
        try
        {
            var length = file.Length;
            folder.DirectBytes += length;
            folder.DirectFiles++;
            Interlocked.Add(ref counters.Bytes, length);
            Interlocked.Increment(ref counters.Files);
            tracker.Add(file.FullName, length);
            var extension = Path.GetExtension(file.FullName);
            if (string.IsNullOrWhiteSpace(extension)) extension = LocalizationManager.Instance.IsArabic ? "(بدون امتداد)" : "(no extension)";
            types.AddOrUpdate(extension, length, (_, current) => current + length);
            typeCounts.AddOrUpdate(extension, 1, (_, current) => current + 1);
        }
        catch (Exception) { }
    }

    private static IEnumerable<FileSystemInfo> Enumerate(DirectoryInfo directory)
    {
        var options = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = false,
            ReturnSpecialDirectories = false,
            AttributesToSkip = FileAttributes.ReparsePoint
        };
        return directory.EnumerateFileSystemInfos("*", options);
    }

    /// <summary>Sums direct folder sizes into their parents, deepest paths first.</summary>
    private static void SumUpwards(ConcurrentDictionary<string, FolderAgg> folders)
    {
        var ordered = folders.Values.OrderByDescending(f => f.Path.Length).ToArray();
        foreach (var folder in ordered)
        {
            folder.TotalBytes += folder.DirectBytes;
            folder.TotalFiles += folder.DirectFiles;
            if (folder.Depth == 0) continue;
            var parentPath = Path.GetDirectoryName(folder.Path);
            if (string.IsNullOrEmpty(parentPath) || !folders.TryGetValue(parentPath, out var parent)) continue;
            parent.TotalBytes += folder.TotalBytes;
            parent.TotalFiles += folder.TotalFiles;
            parent.TotalFolders += 1 + folder.TotalFolders;
        }
    }

    private static DiskTreeNode BuildTree(string path, int depth, ConcurrentDictionary<string, FolderAgg> folders,
        IReadOnlyDictionary<string, List<string>> childrenByParent, CancellationToken token)
    {
        var node = new DiskTreeNode
        {
            Name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar)) is { Length: > 0 } name ? name : path,
            FullPath = path,
            IsFolder = true
        };

        if (depth > MaxDepth || !folders.TryGetValue(path, out var folder)) return node;
        node.LastModified = folder.LastWrite;
        node.SizeBytes = folder.TotalBytes;
        node.FileCount = folder.TotalFiles;
        node.FolderCount = folder.TotalFolders;

        if (childrenByParent.TryGetValue(path, out var children))
        {
            foreach (var childPath in children)
            {
                token.ThrowIfCancellationRequested();
                node.AddChild(BuildTree(childPath, depth + 1, folders, childrenByParent, token));
            }
        }

        return node;
    }

    private sealed class CounterBox
    {
        public long Bytes;
        public int Files;
    }

    /// <summary>Lets many scan threads share one progress report without flooding the UI thread.</summary>
    private sealed class ProgressThrottle
    {
        private long _lastTicks;

        public void Report(IProgress<DiskScanProgress>? progress, string path, long bytes, int files)
        {
            if (progress is null) return;
            var now = Environment.TickCount64;
            var last = Interlocked.Read(ref _lastTicks);
            if (now - last < 400) return;
            if (Interlocked.CompareExchange(ref _lastTicks, now, last) != last) return;
            progress.Report(new DiskScanProgress(path, bytes, files));
        }
    }

    private sealed class FolderAgg
    {
        public string Path { get; init; } = string.Empty;
        public int Depth { get; init; }
        public DateTime LastWrite { get; set; }
        public long DirectBytes;
        public int DirectFiles;
        public long TotalBytes;
        public int TotalFiles;
        public int TotalFolders;
    }

    /// <summary>Keeps only the largest files so a full-drive scan does not hold every entry in memory.</summary>
    private sealed class FileTracker
    {
        private readonly object _gate = new();
        private readonly List<(string Path, long Size)> _items = new();

        public void Add(string path, long size)
        {
            lock (_gate)
            {
                _items.Add((path, size));
                if (_items.Count > 20000)
                {
                    var keep = _items.OrderByDescending(x => x.Size).Take(400).ToList();
                    _items.Clear();
                    _items.AddRange(keep);
                }
            }
        }

        public IEnumerable<(string Path, long Size)> Largest()
        {
            lock (_gate)
            {
                return _items.OrderByDescending(x => x.Size).Take(LargestFileLimit).ToArray();
            }
        }
    }
}
