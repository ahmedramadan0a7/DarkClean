using Microsoft.Win32;
using System.Runtime.InteropServices;
using DarkClean.Models;
using DarkClean.Helpers;

namespace DarkClean.Services;

public sealed class SystemInfoService(GpuDiscoveryService gpuDiscovery)
{
    public SystemSnapshot GetSnapshot(int processCount, string cleanableSize, string lastCleaned)
    {
        var version = "Windows 10/11";
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            var product = key?.GetValue("ProductName")?.ToString();
            var display = key?.GetValue("DisplayVersion")?.ToString();
            var build = key?.GetValue("CurrentBuild")?.ToString();
            var buildNumber = int.TryParse(build, out var parsedBuild) ? parsedBuild : 0;
            var family = buildNumber >= 22000 ? "Windows 11" : buildNumber >= 10240 ? "Windows 10" : "Windows";
            var edition = (product ?? string.Empty).Replace("Windows 10", string.Empty, StringComparison.OrdinalIgnoreCase)
                .Replace("Windows 11", string.Empty, StringComparison.OrdinalIgnoreCase).Trim();
            version = string.Join(" • ", new[] { string.IsNullOrWhiteSpace(edition) ? family : $"{family} {edition}", display, string.IsNullOrWhiteSpace(build) ? null : $"Build {build}" }.Where(x => !string.IsNullOrWhiteSpace(x)));
        }
        catch { }

        var cpu = "Unknown CPU";
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            cpu = key?.GetValue("ProcessorNameString")?.ToString()?.Trim() ?? cpu;
        }
        catch { }

        var isArabic = LocalizationManager.Instance.IsArabic;
        var memory = isArabic ? "غير معروف" : "Unknown";
        try
        {
            var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
            if (GlobalMemoryStatusEx(ref status))
                memory = HistoryEntry.FormatBytes(unchecked((long)status.TotalPhysical)) + (isArabic ? " ذاكرة RAM" : " RAM");
        }
        catch { }

        var drives = ReadDrives();

        var adapters = gpuDiscovery.DetectAdapters();
        var gpu = adapters.Count == 0 ? (isArabic ? "لم يتم اكتشافه" : "Not detected") : string.Join(" / ", adapters.Select(a => a.Name).Distinct());
        return new SystemSnapshot
        {
            DeviceName = Environment.MachineName,
            WindowsVersion = string.IsNullOrWhiteSpace(version) ? "Windows 10/11" : version,
            CpuName = cpu == "Unknown CPU" && isArabic ? "معالج غير معروف" : cpu,
            GpuName = gpu,
            MemoryText = memory,
            ThirdPartyProcessCount = processCount,
            CleanableSizeText = cleanableSize,
            LastCleanedText = lastCleaned,
            Drives = drives
        };
    }

    /// <summary>Reads the fixed local drives so the dashboard can show space and free room.</summary>
    private static IReadOnlyList<DriveSnapshot> ReadDrives()
    {
        var drives = new List<DriveSnapshot>();
        try
        {
            var systemRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
                    var total = drive.TotalSize;
                    if (total <= 0) continue;
                    var free = drive.AvailableFreeSpace;
                    drives.Add(new DriveSnapshot
                    {
                        Name = drive.Name.TrimEnd('\\'),
                        Label = drive.VolumeLabel ?? string.Empty,
                        TotalText = HistoryEntry.FormatBytes(total),
                        FreeText = HistoryEntry.FormatBytes(free),
                        UsedPercent = Math.Clamp((total - free) * 100d / total, 0d, 100d),
                        IsSystemDrive = string.Equals(drive.Name, systemRoot, StringComparison.OrdinalIgnoreCase)
                    });
                }
                catch (Exception) { }
            }
        }
        catch (Exception) { }
        return drives.OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
}
