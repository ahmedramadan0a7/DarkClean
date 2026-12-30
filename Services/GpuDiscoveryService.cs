using System.Management;

namespace DarkClean.Services;

public sealed record GpuAdapter(string Name, string Vendor);

public sealed class GpuDiscoveryService
{
    public IReadOnlyList<GpuAdapter> DetectAdapters()
    {
        var results = new List<GpuAdapter>();
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name, AdapterCompatibility FROM Win32_VideoController");
            using var collection = searcher.Get();
            foreach (ManagementObject item in collection)
            {
                var name = Convert.ToString(item["Name"])?.Trim();
                var vendorText = Convert.ToString(item["AdapterCompatibility"])?.Trim() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(name)) continue;
                var normalized = $"{vendorText} {name}".ToLowerInvariant();
                var vendor = normalized.Contains("nvidia") ? "NVIDIA"
                    : normalized.Contains("advanced micro") || normalized.Contains("amd") || normalized.Contains("radeon") ? "AMD"
                    : normalized.Contains("intel") ? "Intel" : "Other";
                results.Add(new GpuAdapter(name, vendor));
            }
        }
        catch
        {
            // WMI can be unavailable on restricted systems; callers display an honest fallback.
        }
        return results.DistinctBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
