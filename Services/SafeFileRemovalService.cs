namespace DarkClean.Services;

/// <summary>Removes only paths captured by an explicit scan. Refuses protected roots and reparse points.</summary>
public sealed class SafeFileRemovalService
{
    private sealed class DeleteStats
    {
        public int DeletedFiles { get; set; }
        public long DeletedBytes { get; set; }
        public int FailedCount { get; set; }
        public List<string> FailureExamples { get; } = [];
    }

    public Task<FileRemovalScanResult> ScanAsync(string inputPath, CancellationToken token = default) =>
        Task.Run(() =>
        {
            var path = ValidateTarget(inputPath);
            if (!File.Exists(path) && !Directory.Exists(path)) throw new FileNotFoundException("The selected file or folder does not exist.", path);
            long bytes = 0;
            var files = new List<string>();
            var folders = new List<string>();
            var skipped = 0;
            ScanNode(path, ref bytes, files, folders, ref skipped, token);
            return new FileRemovalScanResult(path, bytes, files.Count, folders.Count, skipped, files.ToArray(), folders.ToArray());
        }, token);

    /// <summary>
    /// Deletes only the exact files and folders captured by ScanAsync. New files that appear
    /// after scanning are never swept into this delete operation.
    /// </summary>
    public Task<FileRemovalDeleteResult> DeleteAsync(FileRemovalScanResult scan, CancellationToken token = default) =>
        Task.Run(() =>
        {
            if (scan is null) throw new ArgumentNullException(nameof(scan));
            var path = ValidateTarget(scan.Path);
            if (!File.Exists(path) && !Directory.Exists(path)) throw new FileNotFoundException("The selected file or folder no longer exists.", path);
            EnsureNotRunning(path);

            var stats = new DeleteStats();
            var normalizedRoot = Normalize(path);
            var isRootDirectory = Directory.Exists(path);
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                {
                    AddFailure(stats, path, "The selected root is a junction or symbolic link and was not deleted.");
                    return new FileRemovalDeleteResult(path, stats.DeletedFiles, stats.DeletedBytes, stats.FailedCount, stats.FailureExamples.ToArray());
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                AddFailure(stats, path, ex.Message);
                return new FileRemovalDeleteResult(path, stats.DeletedFiles, stats.DeletedBytes, stats.FailedCount, stats.FailureExamples.ToArray());
            }

            foreach (var filePath in scan.FilePaths)
            {
                token.ThrowIfCancellationRequested();
                if (!IsWithinScannedRoot(filePath, normalizedRoot, isRootDirectory))
                {
                    AddFailure(stats, filePath, "The file is outside the scanned path and was not deleted.");
                    continue;
                }
                DeleteScannedFile(filePath, stats);
            }

            // Delete only captured folders, deepest first, and never recursively.
            foreach (var folderPath in scan.FolderPaths.OrderByDescending(GetPathDepth))
            {
                token.ThrowIfCancellationRequested();
                if (!IsWithinScannedRoot(folderPath, normalizedRoot, isRootDirectory))
                {
                    AddFailure(stats, folderPath, "The folder is outside the scanned path and was not deleted.");
                    continue;
                }
                DeleteScannedFolder(folderPath, stats);
            }

            return new FileRemovalDeleteResult(path, stats.DeletedFiles, stats.DeletedBytes, stats.FailedCount, stats.FailureExamples.ToArray());
        }, token);

    private static void ScanNode(string path, ref long bytes, List<string> files, List<string> folders, ref int skipped, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        FileAttributes attributes;
        try { attributes = File.GetAttributes(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        { skipped++; return; }

        // Never traverse junctions, symlinks or other reparse points.
        if ((attributes & FileAttributes.ReparsePoint) != 0) { skipped++; return; }

        if ((attributes & FileAttributes.Directory) == 0)
        {
            try
            {
                var info = new FileInfo(path);
                bytes = SafeAdd(bytes, info.Length);
                files.Add(Path.GetFullPath(path));
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException) { skipped++; }
            return;
        }

        folders.Add(Path.GetFullPath(path));
        string[] children;
        try { children = Directory.EnumerateFileSystemEntries(path).ToArray(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        { skipped++; return; }

        foreach (var child in children)
        {
            token.ThrowIfCancellationRequested();
            ScanNode(child, ref bytes, files, folders, ref skipped, token);
        }
    }

    private static void DeleteScannedFile(string path, DeleteStats stats)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                AddFailure(stats, path, "The file became a junction or symbolic link after scanning.");
                return;
            }
            if ((attributes & FileAttributes.Directory) != 0)
            {
                AddFailure(stats, path, "The scanned file is now a directory; it was not deleted.");
                return;
            }

            var length = new FileInfo(path).Length;
            if ((attributes & FileAttributes.ReadOnly) != 0)
                File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
            File.Delete(path);
            stats.DeletedFiles++;
            stats.DeletedBytes = SafeAdd(stats.DeletedBytes, length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            AddFailure(stats, path, ex.Message);
        }
    }

    private static void DeleteScannedFolder(string path, DeleteStats stats)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                AddFailure(stats, path, "The folder became a junction or symbolic link after scanning.");
                return;
            }
            if ((attributes & FileAttributes.Directory) == 0)
            {
                AddFailure(stats, path, "The scanned folder is now a file; it was not deleted.");
                return;
            }
            // Non-recursive deletion prevents newly created/unscanned files from being removed.
            Directory.Delete(path, recursive: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            AddFailure(stats, path, ex.Message);
        }
    }

    private static bool IsWithinScannedRoot(string candidatePath, string normalizedRoot, bool rootIsDirectory)
    {
        try
        {
            var candidate = Normalize(candidatePath);
            return string.Equals(candidate, normalizedRoot, StringComparison.OrdinalIgnoreCase)
                || (rootIsDirectory && IsSameOrChild(candidate, normalizedRoot));
        }
        catch { return false; }
    }

    private static int GetPathDepth(string path)
    {
        try { return Path.GetFullPath(path).Count(c => c is '\\' or '/'); }
        catch { return 0; }
    }

    private static void AddFailure(DeleteStats stats, string path, string reason)
    {
        stats.FailedCount++;
        if (stats.FailureExamples.Count < 50) stats.FailureExamples.Add($"{path}: {reason}");
    }

    private static string ValidateTarget(string inputPath)
    {
        if (string.IsNullOrWhiteSpace(inputPath)) throw new ArgumentException("Choose a file or folder first.");
        var path = Path.GetFullPath(Environment.ExpandEnvironmentVariables(inputPath.Trim().Trim('"')));
        var root = Path.GetPathRoot(path);
        if (string.IsNullOrWhiteSpace(root) || string.Equals(path.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Drive roots cannot be deleted.");

        var protectedRoots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            Environment.GetFolderPath(Environment.SpecialFolder.SystemX86)
        }.Where(x => !string.IsNullOrWhiteSpace(x)).Select(Normalize).ToArray();
        var candidate = Normalize(path);
        foreach (var protectedRoot in protectedRoots)
        {
            if (IsSameOrChild(candidate, protectedRoot) || IsSameOrChild(protectedRoot, candidate))
                throw new InvalidOperationException("This path is inside a protected Windows or installed-program folder, or contains one. DarkClean will not remove it.");
        }

        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(profile) && IsSameOrChild(Normalize(profile), candidate))
            throw new InvalidOperationException("The current Windows profile and its parent folders are protected. Choose a specific file or subfolder instead.");

        var protectedUserFolders = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
            Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Path.Combine(profile, "Downloads")
        }.Where(x => !string.IsNullOrWhiteSpace(x)).Select(Normalize);
        if (protectedUserFolders.Any(x => string.Equals(candidate, x, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Choose a specific file or subfolder. DarkClean protects the main Desktop, Documents, Downloads, Pictures, Music, Videos and application-data folders.");
        return path;
    }

    private static void EnsureNotRunning(string selectedPath)
    {
        var target = Normalize(selectedPath);
        foreach (var process in System.Diagnostics.Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    var executable = process.MainModule?.FileName;
                    if (string.IsNullOrWhiteSpace(executable)) continue;
                    var normalized = Normalize(executable);
                    if (string.Equals(target, normalized, StringComparison.OrdinalIgnoreCase)
                        || (Directory.Exists(selectedPath) && IsSameOrChild(normalized, target)))
                        throw new InvalidOperationException("The selected path contains an executable that is currently running. Close that app normally, then scan and try again.");
                }
                catch (InvalidOperationException) { throw; }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or UnauthorizedAccessException or NotSupportedException or ArgumentException) { }
            }
        }
    }

    private static string Normalize(string path) => Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    private static bool IsSameOrChild(string path, string root) => string.Equals(path, root, StringComparison.OrdinalIgnoreCase)
        || path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    private static long SafeAdd(long a, long b) => a > long.MaxValue - b ? long.MaxValue : a + b;
}

public sealed record FileRemovalScanResult(string Path, long Bytes, int Files, int Folders, int SkippedEntries,
    IReadOnlyList<string> FilePaths, IReadOnlyList<string> FolderPaths);
public sealed record FileRemovalDeleteResult(string Path, int DeletedFiles, long DeletedBytes, int FailedCount, IReadOnlyList<string> FailureExamples);
