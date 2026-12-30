using System.Text.Json;

namespace DarkClean.Services;

internal sealed class NetworkHistoryStore
{
    private readonly object _gate = new();
    private readonly string _path;
    private readonly Dictionary<string, NetworkDailyRecord> _days = new(StringComparer.Ordinal);
    private DateTime _lastSavedUtc = DateTime.MinValue;
    private DateTimeOffset? _resetAfterUtc;

    public DateTimeOffset? ResetAfterUtc { get { lock (_gate) return _resetAfterUtc; } }

    public NetworkHistoryStore()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DarkClean");
        Directory.CreateDirectory(folder);
        _path = Path.Combine(folder, "network-usage.json");
        Load();
    }

    public void AddSample(long receivedBytes, long sentBytes, IEnumerable<NetworkAppDelta> appDeltas)
    {
        var deltas = appDeltas.ToArray();
        if (receivedBytes <= 0 && sentBytes <= 0 && deltas.Length == 0) return;
        lock (_gate)
        {
            var today = DateTime.Now.ToString("yyyy-MM-dd");
            if (!_days.TryGetValue(today, out var day))
            {
                day = new NetworkDailyRecord { Date = today };
                _days[today] = day;
            }

            day.BytesReceived = SafeAdd(day.BytesReceived, Math.Max(0, receivedBytes));
            day.BytesSent = SafeAdd(day.BytesSent, Math.Max(0, sentBytes));

            foreach (var delta in deltas.Where(x => x.ReceivedBytes > 0 || x.SentBytes > 0))
            {
                if (!day.Apps.TryGetValue(delta.Key, out var app))
                {
                    app = new NetworkDailyAppRecord { Name = delta.Name, ExecutablePath = delta.ExecutablePath };
                    day.Apps[delta.Key] = app;
                }
                else
                {
                    app.Name = delta.Name;
                    app.ExecutablePath = delta.ExecutablePath;
                }
                app.BytesReceived = SafeAdd(app.BytesReceived, Math.Max(0, delta.ReceivedBytes));
                app.BytesSent = SafeAdd(app.BytesSent, Math.Max(0, delta.SentBytes));
            }

            var cutoff = DateTime.Now.Date.AddDays(-89).ToString("yyyy-MM-dd");
            foreach (var old in _days.Keys.Where(x => string.CompareOrdinal(x, cutoff) < 0).ToArray())
                _days.Remove(old);
        }
        SaveIfDue();
    }

    public (long Received, long Sent, DateTime? FirstDate, DateTime? LastDate, IReadOnlyList<NetworkAppSummary> Apps) GetLast30Days()
    {
        lock (_gate)
        {
            var cutoff = DateTime.Now.Date.AddDays(-29);
            var entries = _days.Values
                .Select(x => (Record: x, Date: DateTime.TryParse(x.Date, out var date) ? date.Date : DateTime.MinValue))
                .Where(x => x.Date >= cutoff && x.Date <= DateTime.Now.Date)
                .OrderBy(x => x.Date)
                .ToArray();

            var received = entries.Sum(x => x.Record.BytesReceived);
            var sent = entries.Sum(x => x.Record.BytesSent);
            var appTotals = new Dictionary<string, NetworkAppSummary>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in entries)
            {
                foreach (var pair in entry.Record.Apps)
                {
                    if (!appTotals.TryGetValue(pair.Key, out var current))
                        current = new NetworkAppSummary(pair.Key, pair.Value.Name, pair.Value.ExecutablePath, 0, 0);
                    appTotals[pair.Key] = current with
                    {
                        Name = pair.Value.Name,
                        ExecutablePath = pair.Value.ExecutablePath,
                        BytesReceived = SafeAdd(current.BytesReceived, pair.Value.BytesReceived),
                        BytesSent = SafeAdd(current.BytesSent, pair.Value.BytesSent)
                    };
                }
            }

            var apps = appTotals.Values
                .OrderByDescending(x => x.BytesReceived + x.BytesSent)
                .Take(20)
                .ToArray();
            return (received, sent, entries.Length == 0 ? null : entries[0].Date, entries.Length == 0 ? null : entries[^1].Date, apps);
        }
    }

    public DateTimeOffset Reset()
    {
        DateTimeOffset resetAt;
        lock (_gate)
        {
            _days.Clear();
            resetAt = DateTimeOffset.UtcNow;
            _resetAfterUtc = resetAt;
        }
        SaveCore();
        return resetAt;
    }

    public void Save() => SaveCore();

    private void SaveIfDue()
    {
        if (DateTime.UtcNow - _lastSavedUtc >= TimeSpan.FromSeconds(15)) SaveCore();
    }

    private void SaveCore()
    {
        lock (_gate)
        {
            try
            {
                var json = JsonSerializer.Serialize(new NetworkHistoryDocument { Days = _days.Values.OrderBy(x => x.Date).ToList(), ResetAfterUtc = _resetAfterUtc }, new JsonSerializerOptions { WriteIndented = true });
                var temporary = _path + ".tmp";
                File.WriteAllText(temporary, json);
                File.Move(temporary, _path, true);
                _lastSavedUtc = DateTime.UtcNow;
            }
            catch
            {
                // A history write failure must not interrupt live network monitoring.
            }
        }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_path)) return;
            var document = JsonSerializer.Deserialize<NetworkHistoryDocument>(File.ReadAllText(_path));
            if (document is null) return;
            _resetAfterUtc = document.ResetAfterUtc;
            document.Days ??= [];
            foreach (var day in document.Days.Where(x => !string.IsNullOrWhiteSpace(x.Date)))
            {
                day.Apps ??= new Dictionary<string, NetworkDailyAppRecord>(StringComparer.OrdinalIgnoreCase);
                _days[day.Date] = day;
            }
        }
        catch
        {
            // Keep monitoring usable; a damaged history file starts a fresh history.
        }
    }

    private static long SafeAdd(long left, long right) => left > long.MaxValue - right ? long.MaxValue : left + right;
}

internal sealed class NetworkHistoryDocument
{
    public List<NetworkDailyRecord> Days { get; set; } = [];
    public DateTimeOffset? ResetAfterUtc { get; set; }
}

internal sealed class NetworkDailyRecord
{
    public string Date { get; set; } = string.Empty;
    public long BytesReceived { get; set; }
    public long BytesSent { get; set; }
    public Dictionary<string, NetworkDailyAppRecord> Apps { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

internal sealed class NetworkDailyAppRecord
{
    public string Name { get; set; } = string.Empty;
    public string ExecutablePath { get; set; } = string.Empty;
    public long BytesReceived { get; set; }
    public long BytesSent { get; set; }
}

internal sealed record NetworkAppDelta(string Key, string Name, string ExecutablePath, long ReceivedBytes, long SentBytes);
internal sealed record NetworkAppSummary(string Key, string Name, string ExecutablePath, long BytesReceived, long BytesSent);
