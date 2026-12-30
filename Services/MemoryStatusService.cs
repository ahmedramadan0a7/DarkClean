using System.Runtime.InteropServices;
using DarkClean.Models;

namespace DarkClean.Services;

/// <summary>Reads physical-memory statistics reported by Windows.</summary>
public sealed class MemoryStatusService
{
    public MemoryStatusSnapshot GetSnapshot()
    {
        var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (!GlobalMemoryStatusEx(ref status))
        {
            var error = Marshal.GetLastWin32Error();
            throw new System.ComponentModel.Win32Exception(error, "Windows could not report physical memory status.");
        }

        var total = ClampToInt64(status.TotalPhysical);
        var available = Math.Min(total, ClampToInt64(status.AvailablePhysical));
        var used = Math.Max(0, total - available);
        var (cached, standby) = GetCacheBytes();
        return new MemoryStatusSnapshot(total, available, used, (int)Math.Clamp(status.MemoryLoad, 0, 100), cached, standby);
    }

    /// <summary>
    /// Reads the standby and modified page lists through NtQuerySystemInformation so the page can
    /// show the same "Cached" figure Task Manager shows (standby + modified pages).
    /// </summary>
    private static (long Cached, long Standby) GetCacheBytes()
    {
        try
        {
            // SYSTEM_MEMORY_LIST_INFORMATION: 5 counters, 8 priority buckets, 8 repurposed
            // buckets and one trailing counter, each a SIZE_T.
            const int entries = 22;
            var size = entries * IntPtr.Size;
            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                if (NtQuerySystemInformation(SystemMemoryListInformation, buffer, size, out _) != 0)
                    return (0, 0);

                long Value(int index) => IntPtr.Size == 8
                    ? Marshal.ReadInt64(buffer, index * IntPtr.Size)
                    : Marshal.ReadInt32(buffer, index * IntPtr.Size);

                var modified = Value(2);
                long standby = 0;
                for (var bucket = 0; bucket < 8; bucket++) standby += Value(5 + bucket);

                var pageSize = Environment.SystemPageSize;
                return ((modified + standby) * pageSize, standby * pageSize);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch
        {
            return (0, 0);
        }
    }

    private static long ClampToInt64(ulong value) => value > long.MaxValue ? long.MaxValue : (long)value;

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

    private const int SystemMemoryListInformation = 0x50;

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    [DllImport("ntdll.dll")]
    private static extern int NtQuerySystemInformation(int systemInformationClass, IntPtr systemInformation, int systemInformationLength, out int returnLength);
}
