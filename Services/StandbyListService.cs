using System.ComponentModel;
using System.Runtime.InteropServices;

namespace DarkClean.Services;

public sealed record StandbyPurgeResult(bool Success, bool RequiresAdministrator, int Status, string Message);

/// <summary>
/// Purges the Windows standby page list through
/// NtSetSystemInformation(SystemMemoryListInformation, MemoryPurgeStandbyList).
/// This is the call memory-optimizer utilities run after trimming process working sets:
/// standby pages are clean cached pages Windows keeps for reuse, so dropping them makes
/// more RAM show as available without touching any running application.
/// </summary>
public sealed class StandbyListService
{
    private const int SystemMemoryListInformation = 0x50;
    private const int MemoryPurgeStandbyList = 4;
    private const uint TokenQuery = 0x0008;
    private const uint TokenAdjustPrivileges = 0x0020;
    private const uint SePrivilegeEnabled = 0x00000002;
    private const int ErrorNotAllAssigned = 1300;
    private const int ErrorAccessDenied = 5;
    private const int StatusAccessDenied = unchecked((int)0xC0000022);
    private const int StatusPrivilegeNotHeld = unchecked((int)0xC0000061);

    public StandbyPurgeResult Purge()
    {
        IntPtr token = IntPtr.Zero;
        try
        {
            if (!OpenProcessToken(GetCurrentProcess(), TokenQuery | TokenAdjustPrivileges, out token))
                return Failure(Marshal.GetLastWin32Error());

            if (!TryEnablePrivilege(token, "SeProfileSingleProcessPrivilege", out var privilegeError))
                return Failure(privilegeError);

            var command = MemoryPurgeStandbyList;
            var status = NtSetSystemInformation(SystemMemoryListInformation, ref command, sizeof(int));
            if (status != 0)
            {
                var requiresAdmin = status is StatusAccessDenied or StatusPrivilegeNotHeld;
                return new StandbyPurgeResult(false, requiresAdmin, status,
                    "Windows rejected the standby-list purge (0x" + status.ToString("X8") + ").");
            }

            return new StandbyPurgeResult(true, false, 0, "Windows purged the standby page list.");
        }
        catch (Exception ex)
        {
            return new StandbyPurgeResult(false, false, 0, ex.Message);
        }
        finally
        {
            if (token != IntPtr.Zero) _ = CloseHandle(token);
        }
    }

    private static StandbyPurgeResult Failure(int error)
    {
        var requiresAdmin = error is ErrorAccessDenied or ErrorNotAllAssigned;
        var message = error == 0
            ? "Windows did not complete the standby-list request."
            : new Win32Exception(error).Message;
        return new StandbyPurgeResult(false, requiresAdmin, error, message);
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
    private static extern int NtSetSystemInformation(int systemInformationClass, ref int systemInformation, int systemInformationLength);
}
