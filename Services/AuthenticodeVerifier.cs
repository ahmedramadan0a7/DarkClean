using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace DarkClean.Services;

public sealed record SignatureInfo(bool IsTrusted, string Publisher);

public static class AuthenticodeVerifier
{
    private static readonly Guid VerifyAction = new("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SignatureInfo> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static SignatureInfo Inspect(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return new SignatureInfo(false, "Unavailable");
        return Cache.GetOrAdd(filePath, InspectUncached);
    }

    private static SignatureInfo InspectUncached(string filePath)
    {
        string publisher = "Unsigned / unknown";
        try
        {
            using var certificate = new X509Certificate2(X509Certificate.CreateFromSignedFile(filePath));
            publisher = certificate.GetNameInfo(X509NameType.SimpleName, forIssuer: false);
        }
        catch { return new SignatureInfo(false, publisher); }

        IntPtr pathPtr = IntPtr.Zero;
        IntPtr fileInfoPtr = IntPtr.Zero;
        try
        {
            pathPtr = Marshal.StringToCoTaskMemUni(filePath);
            var fileInfo = new WinTrustFileInfo { Size = (uint)Marshal.SizeOf<WinTrustFileInfo>(), FilePath = pathPtr };
            fileInfoPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFileInfo>());
            Marshal.StructureToPtr(fileInfo, fileInfoPtr, false);
            var data = new WinTrustData
            {
                Size = (uint)Marshal.SizeOf<WinTrustData>(),
                UiChoice = 2,             // WTD_UI_NONE
                RevocationChecks = 0,     // Do not trigger network revocation lookups.
                UnionChoice = 1,          // WTD_CHOICE_FILE
                FileInfo = fileInfoPtr,
                StateAction = 0,          // WTD_STATEACTION_IGNORE
                ProviderFlags = 0x00001000 // WTD_CACHE_ONLY_URL_RETRIEVAL
            };
            var actionId = VerifyAction;
            var status = WinVerifyTrust(IntPtr.Zero, ref actionId, ref data);
            return new SignatureInfo(status == 0, publisher);
        }
        catch { return new SignatureInfo(false, publisher); }
        finally
        {
            if (fileInfoPtr != IntPtr.Zero) Marshal.FreeHGlobal(fileInfoPtr);
            if (pathPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(pathPtr);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustFileInfo
    {
        public uint Size;
        public IntPtr FilePath;
        public IntPtr FileHandle;
        public IntPtr KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustData
    {
        public uint Size;
        public IntPtr PolicyCallbackData;
        public IntPtr SipClientData;
        public uint UiChoice;
        public uint RevocationChecks;
        public uint UnionChoice;
        public IntPtr FileInfo;
        public uint StateAction;
        public IntPtr StateData;
        public IntPtr UrlReference;
        public uint ProviderFlags;
        public uint UiContext;
    }

    [DllImport("wintrust.dll", ExactSpelling = true, PreserveSig = true, SetLastError = true)]
    private static extern uint WinVerifyTrust(IntPtr hwnd, ref Guid actionId, ref WinTrustData trustData);
}
