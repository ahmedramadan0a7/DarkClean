using System.Text.Json.Serialization;

namespace DarkClean.Models;

public sealed class HistoryEntry
{
    public DateTimeOffset Date { get; set; }
    public string Sections { get; set; } = string.Empty;
    public int FilesDeleted { get; set; }
    public long BytesFreed { get; set; }
    public int FailedFiles { get; set; }
    public List<string> FailureDetails { get; set; } = [];

    [JsonIgnore]
    public string DateText => Date.ToLocalTime().ToString("dd MMM yyyy  •  HH:mm");
    [JsonIgnore]
    public string SizeText => FormatBytes(BytesFreed);
    [JsonIgnore]
    public string FailureDetailsText => FailureDetails.Count == 0 ? "No skipped files were recorded for this session." : string.Join(Environment.NewLine, FailureDetails);

    public static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double size = Math.Max(0, bytes);
        var index = 0;
        while (size >= 1024 && index < units.Length - 1)
        {
            size /= 1024;
            index++;
        }
        return $"{size:0.##} {units[index]}";
    }
}
