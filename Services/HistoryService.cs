using System.Text.Json;
using DarkClean.Models;

namespace DarkClean.Services;

public sealed class HistoryService
{
    private readonly string _filePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DarkClean", "history.json");
    private readonly SemaphoreSlim _gate = new(1, 1);
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public async Task<IReadOnlyList<HistoryEntry>> GetEntriesAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (!File.Exists(_filePath)) return [];
            await using var stream = File.OpenRead(_filePath);
            return (await JsonSerializer.DeserializeAsync<List<HistoryEntry>>(stream, JsonOptions))?
                .OrderByDescending(x => x.Date).ToArray() ?? [];
        }
        catch { return []; }
        finally { _gate.Release(); }
    }

    public async Task AddEntryAsync(HistoryEntry entry)
    {
        await _gate.WaitAsync();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
            List<HistoryEntry> entries = [];
            if (File.Exists(_filePath))
            {
                try
                {
                    await using var read = File.OpenRead(_filePath);
                    entries = await JsonSerializer.DeserializeAsync<List<HistoryEntry>>(read, JsonOptions) ?? [];
                }
                catch { entries = []; }
            }
            entries.Add(entry);
            await using var write = File.Create(_filePath);
            await JsonSerializer.SerializeAsync(write, entries.OrderByDescending(x => x.Date).Take(500).ToList(), JsonOptions);
        }
        finally { _gate.Release(); }
    }

    public async Task ClearAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (File.Exists(_filePath)) File.Delete(_filePath);
        }
        finally { _gate.Release(); }
    }
}
