using System.Reflection;
using System.Text.Json;

namespace DarkClean.Services;

public sealed record UpdateCheckResult(
    bool Succeeded,
    string? LatestVersion,
    string? DownloadUrl,
    IReadOnlyList<string> Notes,
    string? Error);

/// <summary>
/// Asks a small JSON manifest whether a newer DarkClean build exists.
/// Manifest shape:
/// { "version": "1.0.1", "download_url": "https://.../DarkClean-1.0.1.zip", "notes": ["...", "..."] }
/// </summary>
public sealed class UpdateService
{
    // ← غيّر اللينك ده لملف version.json بتاعك (GitHub raw أو أي استضافة بتدي ملف ثابت).
    public const string DefaultManifestUrl =
        "https://raw.githubusercontent.com/ahmedramadan0a7/DarkClean/main/version.json";

    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(10) };
    private readonly string _manifestUrl;

    public UpdateService(string? manifestUrl = null) =>
        _manifestUrl = string.IsNullOrWhiteSpace(manifestUrl) ? DefaultManifestUrl : manifestUrl.Trim();

    public static Version CurrentVersion { get; } = ReadCurrentVersion();

    public static string CurrentVersionText => CurrentVersion.ToString(3);

    /// <summary>True when the manifest version is newer than the running build.</summary>
    public static bool IsNewerThanCurrent(string? versionText)
    {
        var parsed = ParseVersion(versionText);
        return parsed is not null && parsed > CurrentVersion;
    }

    private static Version? ParseVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var cleaned = text.Trim().TrimStart('v', 'V');
        var cut = cleaned.IndexOfAny(new[] { '-', '+', ' ' });
        if (cut > 0) cleaned = cleaned[..cut];
        return Version.TryParse(cleaned, out var parsed) ? Normalise(parsed) : null;
    }

    private static Version Normalise(Version version) =>
        new(version.Major, version.Minor, Math.Max(version.Build, 0));

    private static Version ReadCurrentVersion()
    {
        try
        {
            var assembly = Assembly.GetExecutingAssembly();
            var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            var parsed = ParseVersion(informational?.Split('+')[0]);
            if (parsed is not null) return parsed;

            var fileVersion = assembly.GetName().Version;
            if (fileVersion is not null) return Normalise(fileVersion);
        }
        catch
        {
            // A missing version attribute only means the built-in default is used.
        }
        return new Version(1, 0, 0);
    }

    public async Task<UpdateCheckResult> CheckAsync(CancellationToken token = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, _manifestUrl);
            request.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };
            using var response = await Client.SendAsync(request, token);
            if (!response.IsSuccessStatusCode)
                return new UpdateCheckResult(false, null, null, Array.Empty<string>(), "HTTP " + (int)response.StatusCode);

            var json = await response.Content.ReadAsStringAsync(token);
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;

            var version = GetString(root, "version") ?? GetString(root, "latest_version") ?? GetString(root, "tag");
            var download = GetString(root, "download_url") ?? GetString(root, "url") ?? GetString(root, "download");
            return new UpdateCheckResult(true, version, download, ReadNotes(root), null);
        }
        catch (TaskCanceledException)
        {
            return new UpdateCheckResult(false, null, null, Array.Empty<string>(), "timeout");
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(false, null, null, Array.Empty<string>(), ex.Message);
        }
    }

    private static string? GetString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static IReadOnlyList<string> ReadNotes(JsonElement root)
    {
        if (!root.TryGetProperty("notes", out var notes)) return Array.Empty<string>();

        if (notes.ValueKind == JsonValueKind.Array)
            return notes.EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.String)
                .Select(item => item.GetString() ?? string.Empty)
                .Where(text => !string.IsNullOrWhiteSpace(text))
                .ToList();

        if (notes.ValueKind == JsonValueKind.String)
            return (notes.GetString() ?? string.Empty)
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return Array.Empty<string>();
    }

    /// <summary>
    /// Pulls the update package straight into the user's Downloads folder and reports progress,
    /// so pressing Download update never opens a browser.
    /// </summary>
    public static async Task<string> DownloadToDownloadsAsync(
        string url,
        string version,
        IProgress<double>? progress = null,
        CancellationToken token = default)
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();

        var total = response.Content.Headers.ContentLength ?? -1L;
        var fileName = ResolveFileName(response, url, version);

        var folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, fileName);

        await using var source = await response.Content.ReadAsStreamAsync(token);
        await using var target = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);

        var buffer = new byte[81920];
        long received = 0;
        int read;
        while ((read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), token)) > 0)
        {
            await target.WriteAsync(buffer.AsMemory(0, read), token);
            received += read;
            if (total > 0) progress?.Report(received * 100d / total);
        }

        progress?.Report(100d);
        return path;
    }

    private static string ResolveFileName(HttpResponseMessage response, string url, string version)
    {
        var name = response.Content.Headers.ContentDisposition?.FileNameStar
                   ?? response.Content.Headers.ContentDisposition?.FileName;
        name = name?.Trim().Trim('"');

        if (string.IsNullOrWhiteSpace(name))
        {
            var clean = url.Split('?')[0].TrimEnd('/');
            var last = clean[(clean.LastIndexOf('/') + 1)..];
            name = Uri.UnescapeDataString(last);
        }

        if (string.IsNullOrWhiteSpace(name) || !name.Contains('.'))
            name = "DarkClean-" + (string.IsNullOrWhiteSpace(version) ? "update" : version.Trim()) + "-win-x64.zip";

        foreach (var invalid in Path.GetInvalidFileNameChars())
            name = name.Replace(invalid, '_');

        return name;
    }
}
