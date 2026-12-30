using DarkClean.Models;

namespace DarkClean.Services;

public sealed class CleanupService
{
    private readonly GpuDiscoveryService _gpuDiscovery;
    private readonly string _windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    private readonly string _localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private readonly string _localLowAppData = Path.Combine(Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)) ?? string.Empty, "LocalLow");
    private readonly string _programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
    private IReadOnlyList<GpuAdapter>? _detectedAdapters;
    private IReadOnlyList<CleanupTarget>? _targets;

    public CleanupService(GpuDiscoveryService gpuDiscovery) => _gpuDiscovery = gpuDiscovery;

    public IReadOnlyList<GpuAdapter> DetectedAdapters => _detectedAdapters ??= _gpuDiscovery.DetectAdapters();

    public IReadOnlyList<CleanupTarget> GetTargets()
    {
        if (_targets is not null) return _targets;
        var temp = Path.GetTempPath();
        var targets = new List<CleanupTarget>
        {
            new() { Id = "windows-temp", Name = "Windows Temp", Description = "Temporary files created by Windows and installers.", Paths = [Path.Combine(_windows, "Temp")] },
            new() { Id = "user-temp", Name = "User Temp", Description = "Temporary files created by applications in your user profile.", Paths = [temp] },
            new() { Id = "prefetch", Name = "Prefetch", Description = "Windows application startup optimization data.", Paths = [Path.Combine(_windows, "Prefetch")], IsOptional = true,
                Warning = "Not recommended for frequent cleaning. Windows manages Prefetch automatically and may need to rebuild these files." },
            new() { Id = "directx-cache", Name = "DirectX Shader Cache", Description = "Rebuildable DirectX shader cache managed by Windows and graphics drivers.", Paths = [Path.Combine(_localAppData, "D3DSCache")] }
        };

        var adapters = DetectedAdapters;
        var gpuPaths = new List<string>();
        foreach (var vendor in adapters.Select(a => a.Vendor).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            switch (vendor)
            {
                case "NVIDIA":
                    gpuPaths.Add(Path.Combine(_localAppData, "NVIDIA", "DXCache"));
                    gpuPaths.Add(Path.Combine(_localAppData, "NVIDIA", "GLCache"));
                    gpuPaths.Add(Path.Combine(_localLowAppData, "NVIDIA", "DXCache"));
                    gpuPaths.Add(Path.Combine(_localLowAppData, "NVIDIA", "PerDriverVersion", "DXCache"));
                    gpuPaths.Add(Path.Combine(_localLowAppData, "NVIDIA", "PerDriverCache", "DXCache"));
                    gpuPaths.Add(Path.Combine(_programData, "NVIDIA Corporation", "NV_Cache"));
                    break;
                case "AMD":
                    gpuPaths.Add(Path.Combine(_localAppData, "AMD", "DxCache"));
                    gpuPaths.Add(Path.Combine(_localAppData, "AMD", "GLCache"));
                    gpuPaths.Add(Path.Combine(_localAppData, "AMD", "VkCache"));
                    gpuPaths.Add(Path.Combine(_localAppData, "AMD", "DxcCache"));
                    gpuPaths.Add(Path.Combine(_localAppData, "AMD", "DX9Cache"));
                    break;
                case "Intel":
                    gpuPaths.Add(Path.Combine(_localAppData, "Intel", "ShaderCache"));
                    gpuPaths.Add(Path.Combine(_localLowAppData, "Intel", "ShaderCache"));
                    break;
            }
        }
        targets.Add(new CleanupTarget
        {
            Id = "gpu-cache", Name = "GPU Shader Cache",
            Description = adapters.Count == 0 ? "No supported GPU vendor was positively detected." : $"Detected: {string.Join(", ", adapters.Select(a => a.Name).Distinct())}",
            Paths = gpuPaths.Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
        });
        _targets = targets;
        return _targets;
    }

    public Task<CleanupScanResult> ScanAsync(IEnumerable<CleanupTarget> targets, IProgress<CleanupProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        var targetArray = targets.ToArray();
        return Task.Run(() =>
        {
            var result = new CleanupScanResult();
            foreach (var target in targetArray)
            {
                cancellationToken.ThrowIfCancellationRequested();
                foreach (var root in GetValidatedRoots(target))
                {
                    try
                    {
                        // File.GetAttributes distinguishes a missing folder from an access-denied folder;
                        // Directory.Exists may simply return false for either case.
                        var rootAttributes = File.GetAttributes(root);
                        if ((rootAttributes & FileAttributes.Directory) == 0)
                        {
                            result.MissingRoots.Add(root);
                            result.ScanWarnings.Add($"{root}: The approved path exists but is not a directory.");
                            continue;
                        }
                        if ((rootAttributes & FileAttributes.ReparsePoint) != 0)
                        {
                            result.ScanWarnings.Add($"{root}: Skipped because the approved cache root is a reparse point.");
                            continue;
                        }
                    }
                    catch (DirectoryNotFoundException)
                    {
                        result.MissingRoots.Add(root);
                        result.ScanWarnings.Add($"{root}: Folder not found.");
                        continue;
                    }
                    catch (FileNotFoundException)
                    {
                        result.MissingRoots.Add(root);
                        result.ScanWarnings.Add($"{root}: Folder not found.");
                        continue;
                    }
                    catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
                    {
                        result.AccessDeniedPaths.Add(root);
                        result.ScanWarnings.Add($"{root}: Access denied — {ex.Message}");
                        continue;
                    }
                    catch (IOException ex)
                    {
                        result.ScanWarnings.Add($"{root}: {ex.Message}");
                        continue;
                    }

                    WalkFiles(root, file =>
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        try
                        {
                            var info = new FileInfo(file);
                            if (!info.Exists) return;
                            result.FileCount++;
                            result.TotalBytes += info.Length;
                            result.Files.Add(file);
                            if (result.FileCount % 100 == 0)
                                progress?.Report(new CleanupProgress { TargetName = target.Name, CompletedFiles = result.FileCount, CurrentPath = file });
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                        {
                            if (ex is UnauthorizedAccessException or System.Security.SecurityException)
                                result.AccessDeniedPaths.Add(file);
                            result.ScanWarnings.Add($"{file}: {ex.Message}");
                        }
                    }, (path, ex) =>
                    {
                        if (ex is UnauthorizedAccessException or System.Security.SecurityException)
                            result.AccessDeniedPaths.Add(path);
                        result.ScanWarnings.Add($"{path}: {ex.Message}");
                    }, cancellationToken);
                }
            }
            progress?.Report(new CleanupProgress { TargetName = "Scan complete", CompletedFiles = result.FileCount, TotalFiles = result.FileCount });
            return result;
        }, cancellationToken);
    }

    public Task<CleanupOperationResult> CleanAsync(IReadOnlyList<CleanupFileSet> fileSets, IProgress<CleanupProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            var result = new CleanupOperationResult();
            var allFiles = new List<(CleanupTarget Target, string Root, string File)>();
            foreach (var fileSet in fileSets)
            {
                cancellationToken.ThrowIfCancellationRequested();
                foreach (var root in GetValidatedRoots(fileSet.Target))
                {
                    if (!Directory.Exists(root)) continue;
                    foreach (var candidate in fileSet.Files)
                        if (IsContainedPath(root, candidate)) allFiles.Add((fileSet.Target, root, candidate));
                }
            }

            var completed = 0;
            foreach (var item in allFiles)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    if (!IsContainedPath(item.Root, item.File) || !File.Exists(item.File)) continue;
                    if (HasReparsePointInPath(item.Root, item.File))
                    {
                        result.Failures.Add(new CleanupFailure { Path = item.File, Reason = "Skipped because the root or a parent folder became a reparse point (safety check)." });
                        continue;
                    }
                    var attributes = File.GetAttributes(item.File);
                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        result.Failures.Add(new CleanupFailure { Path = item.File, Reason = "Skipped reparse point (safety check)." });
                        continue;
                    }
                    var size = new FileInfo(item.File).Length;
                    File.Delete(item.File); // No force-delete, attribute reset, or process termination.
                    if (!File.Exists(item.File))
                    {
                        result.DeletedFiles++;
                        result.FreedBytes += size;
                    }
                }
                catch (UnauthorizedAccessException ex)
                {
                    result.Failures.Add(new CleanupFailure { Path = item.File, Reason = $"Access denied: {ex.Message}" });
                }
                catch (IOException ex)
                {
                    result.Failures.Add(new CleanupFailure { Path = item.File, Reason = $"File may be in use or locked: {ex.Message}" });
                }
                catch (Exception ex)
                {
                    result.Failures.Add(new CleanupFailure { Path = item.File, Reason = ex.Message });
                }
                completed++;
                if (completed % 20 == 0 || completed == allFiles.Count)
                    progress?.Report(new CleanupProgress { TargetName = item.Target.Name, CompletedFiles = completed, TotalFiles = allFiles.Count, CurrentPath = item.File });
            }

            // Remove only empty child directories; never remove the approved root itself.
            foreach (var target in fileSets.Select(f => f.Target).DistinctBy(t => t.Id))
                foreach (var root in GetValidatedRoots(target))
                    RemoveEmptyChildDirectories(root, result.Failures);

            result.CleanedSections.AddRange(fileSets.Select(f => f.Target.Name).Distinct());
            progress?.Report(new CleanupProgress { TargetName = "Cleanup complete", CompletedFiles = allFiles.Count, TotalFiles = allFiles.Count });
            return result;
        }, cancellationToken);
    }

    private IEnumerable<string> GetValidatedRoots(CleanupTarget target)
    {
        // Only paths generated internally for these known target IDs are accepted.
        var approved = GetTargets().FirstOrDefault(t => t.Id == target.Id);
        if (approved is null) yield break;
        foreach (var path in target.Paths)
        {
            string full;
            try { full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
            catch { continue; }
            if (approved.Paths.Any(p => string.Equals(Path.GetFullPath(p).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), full, StringComparison.OrdinalIgnoreCase)))
                yield return full;
        }
    }

    private static bool IsContainedPath(string root, string file)
    {
        try
        {
            var fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var fullFile = Path.GetFullPath(file);
            return fullFile.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private static bool HasReparsePointInPath(string root, string file)
    {
        try
        {
            if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0) return true;
            var parent = Path.GetDirectoryName(Path.GetFullPath(file));
            if (string.IsNullOrWhiteSpace(parent) || !IsContainedPath(root, parent + Path.DirectorySeparatorChar + "_probe_")) return true;
            var relative = Path.GetRelativePath(root, parent);
            var current = root;
            if (relative == ".") return false;
            foreach (var segment in relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
            {
                current = Path.Combine(current, segment);
                if (!Directory.Exists(current)) return true;
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return true;
            }
            return false;
        }
        catch { return true; }
    }

    private static void WalkFiles(string root, Action<string> onFile, Action<string, Exception> onError, CancellationToken token)
    {
        try
        {
            if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
            {
                onError(root, new IOException("Approved cache root is a reparse point; traversal was blocked."));
                return;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            onError(root, ex);
            return;
        }

        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            token.ThrowIfCancellationRequested();
            var current = pending.Pop();
            try
            {
                foreach (var file in Directory.EnumerateFiles(current, "*", SearchOption.TopDirectoryOnly))
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        if (!IsContainedPath(root, file)) continue;
                        if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) == 0) onFile(file);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                    { onError(file, ex); }
                }
                foreach (var directory in Directory.EnumerateDirectories(current, "*", SearchOption.TopDirectoryOnly))
                {
                    try
                    {
                        if (!IsContainedPath(root, directory)) continue;
                        if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) == 0) pending.Push(directory);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                    { onError(directory, ex); }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            { onError(current, ex); }
        }
    }

    private static void RemoveEmptyChildDirectories(string root, List<CleanupFailure> failures)
    {
        if (!Directory.Exists(root)) return;
        try { if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0) return; }
        catch { return; }
        var directories = new List<string>();
        WalkDirectories(root, directories, failures);
        foreach (var directory in directories.OrderByDescending(d => d.Length))
        {
            try
            {
                if (IsContainedPath(root, directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
                    Directory.Delete(directory, recursive: false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { failures.Add(new CleanupFailure { Path = directory, Reason = ex.Message }); }
        }
    }

    private static void WalkDirectories(string root, List<string> results, List<CleanupFailure> failures)
    {
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            try
            {
                foreach (var child in Directory.EnumerateDirectories(current, "*", SearchOption.TopDirectoryOnly))
                {
                    try
                    {
                        if (!IsContainedPath(root, child) || (File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0) continue;
                        results.Add(child);
                        pending.Push(child);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    { failures.Add(new CleanupFailure { Path = child, Reason = ex.Message }); }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { failures.Add(new CleanupFailure { Path = current, Reason = ex.Message }); }
        }
    }
}
