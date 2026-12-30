namespace DarkClean.Services;

/// <summary>Reads the processor and graphics vendors so the tray icons can show their mark.</summary>
public static class HardwareVendors
{
    /// <summary>Returns "Intel", "AMD", "NVIDIA" or null when the vendor is not recognised.</summary>
    public static string? Cpu()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            var name = key?.GetValue("ProcessorNameString")?.ToString() ?? string.Empty;
            return Normalise(name);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static string? Gpu()
    {
        try
        {
            var adapters = new GpuDiscoveryService().DetectAdapters();
            return adapters.Select(a => Normalise(a.Vendor) ?? Normalise(a.Name)).FirstOrDefault(v => v is not null);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string? Normalise(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (text.Contains("nvidia", StringComparison.OrdinalIgnoreCase) || text.Contains("geforce", StringComparison.OrdinalIgnoreCase) || text.Contains("rtx", StringComparison.OrdinalIgnoreCase) || text.Contains("quadro", StringComparison.OrdinalIgnoreCase)) return "NVIDIA";
        if (text.Contains("amd", StringComparison.OrdinalIgnoreCase) || text.Contains("ryzen", StringComparison.OrdinalIgnoreCase) || text.Contains("radeon", StringComparison.OrdinalIgnoreCase) || text.Contains("athlon", StringComparison.OrdinalIgnoreCase)) return "AMD";
        if (text.Contains("intel", StringComparison.OrdinalIgnoreCase) || text.Contains("core", StringComparison.OrdinalIgnoreCase) || text.Contains("pentium", StringComparison.OrdinalIgnoreCase) || text.Contains("celeron", StringComparison.OrdinalIgnoreCase)) return "Intel";
        return null;
    }
}
