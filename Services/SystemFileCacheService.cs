using System.ComponentModel;
using System.Runtime.InteropServices;

namespace DarkClean.Services;

public sealed record SystemFileCacheTrimResult(bool Success, bool RequiresAdministrator, int Status, string Message);

/// <summary>
/// Trims the Windows system file cache working set through
/// NtSetSystemInformation(SystemFileCacheInformation) with -1 working-set bounds. This is the step
/// dedicated memory optimizers run next to the standby purge: the pages released here are cached
/// file contents Windows can read back from disk, so no application loses data. The first reads of
/// those files afterwards are slower because Windows has to load them again, which is why this is
/// only part of the explicit Free Up RAM pass and never a background action.
/// </summary>
public sealed class SystemFileCacheService
{
    private const int SystemFileCacheInformation = 0x15;
    private const uint TokenQuery = 0x0008;
    private const uint TokenAdjustPrivileges = 0x0020;
    private const uint SePrivilegeEnabled = 0x00000002;
    private const int ErrorNotAllAssigned = 1300;
    private const int ErrorAccessDenied = 5;
    private const int StatusAccessDenied = unchecked((int)0xC0000022);
    private const int StatusPrivilegeNotHeld = unchecked((int)0xC0000061);

    private static readonly UIntPtr MaxSize = new(ulong.MaxValue);

    public SystemFileCacheTrimResult Trim()
    {
        IntPtr token = IntPtr.Zero;
        try
        {
            if (!OpenProcessToken(GetCurrentProcess(), TokenQuery | TokenAdjustPrivileges, out token))
                return Failure(Marshal.GetLastWin32Error());

            // Trimming the cache working set is a quota change, so Windows asks for this privilege.
            if (!TryEnablePrivilege(token, "SeIncreaseQuotaPrivilege", out var privilegeError))
                return Failure(privilegeError);

            var information = new SystemFileCacheInformationBuffer
            {
                CurrentSize = MaxSize,
                PeakSize = MaxSize,
                MinimumWorkingSet = MaxSize,
                MaximumWorkingSet = MaxSize
            };

            var size = Marshal.SizeOf<SystemFileCacheInformationBuffer>();
            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(information, buffer, false);
                var status = NtSetSystemInformation(SystemFileCacheInformation, buffer, size);
                if (status != 0)
                {
                    var requiresAdmin = status is StatusAccessDenied or StatusPrivilegeNotHeld;
                    return new SystemFileCacheTrimResult(false, requiresAdmin, status,
                        "Windows rejected the file-cache trim (0x" + status.ToString("X8") + ").");
                }

                return new SystemFileCacheTrimResult(true, false, 0, "Windows trimmed the system file cache.");
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch (Exception ex)
        {
            return new SystemFileCacheTrimResult(false, false, 0, ex.Message);
        }
        finally
        {
            if (token != IntPtr.Zero) _ = CloseHandle(token);
        }
    }

    private static SystemFileCacheTrimResult Failure(int error)
    {
        var requiresAdmin = error is ErrorAccessDenied or ErrorNotAllAssigned;
        var message = error == 0
            ? "Windows did not complete the file-cache request."
            : new Win32Exception(error).Message;
        return new SystemFileCacheTrimResult(false, requiresAdmin, error, message);
    }

    private static bool TryEnablePrivilege(IntPtr token, string name, out int error)
    {
        error = 0;
        if (!LookupPrivilegeValue(null, name, out var luid))
        {
            error = Marshal.GetLastWin32Error();
            return false;
        }

        var requested = new TokenPrivileges
        {
            PrivilegeCount = 1,
            Privilege = new LuidAndAttributes { Luid = luid, Attributes = SePrivilegeEnabled }
        };

        if (!AdjustTokenPrivileges(token, false, ref requested, (uint)Marshal.SizeOf<TokenPrivileges>(), out _, out _))
        {
            error = Marshal.GetLastWin32Error();
            return false;
        }

        // AdjustTokenPrivileges succeeds even when the privilege is not held; the error says so.
        error = Marshal.GetLastWin32Error();
        return error != ErrorNotAllAssigned;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Luid
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LuidAndAttributes
    {
        public Luid Luid;
        public uint Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TokenPrivileges
    {
        public uint PrivilegeCount;
        public LuidAndAttributes Privilege;
    }

    /// <summary>SYSTEM_FILECACHE_INFORMATION as Windows defines it for the current builds.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct SystemFileCacheInformationBuffer
    {
        public UIntPtr CurrentSize;
        public UIntPtr PeakSize;
        public uint PageFaultCount;
        public UIntPtr MinimumWorkingSet;
        public UIntPtr MaximumWorkingSet;
        public UIntPtr CurrentSizeIncludingTransitionInPages;
        public UIntPtr PeakSizeIncludingTransitionInPages;
        public uint TransitionRePurposeCount;
        public uint Flags;
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LookupPrivilegeValue(string? systemName, string name, out Luid luid);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AdjustTokenPrivileges(IntPtr tokenHandle, [MarshalAs(UnmanagedType.Bool)] bool disableAllPrivileges,
        ref TokenPrivileges newState, uint bufferLength, out TokenPrivileges previousState, out uint returnLength);

    [DllImport("ntdll.dll")]
    private static extern int NtSetSystemInformation(int systemInformationClass, IntPtr systemInformation, int systemInformationLength);
}
