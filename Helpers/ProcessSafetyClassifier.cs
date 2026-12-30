namespace DarkClean.Helpers;

/// <summary>
/// Conservative exclusion list for well-known endpoint security products.
/// This is a safety backstop, not a complete antivirus inventory.
/// </summary>
public static class ProcessSafetyClassifier
{
    private static readonly HashSet<string> ProtectedProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "MsMpEng", "NisSrv", "SecurityHealthService", "SecurityHealthSystray",
        "avp", "ekrn", "egui", "bdagent", "vsserv", "aswEngSrv", "AvastUI",
        "AVGSvc", "avgui", "McShield", "mcsvchost", "NortonSecurity", "NortonUI",
        "SophosFileScanner", "SophosHealth", "TmListen", "NTRtScan", "mbamservice",
        "Malwarebytes", "Avira.ServiceHost", "avguard", "WRSA", "WRCoreService",
        "cmdagent", "PavFnSvr", "PandaSecurityTb", "F-Secure", "fsav32",
        "EmsisoftSecurity", "Comodo", "cis", "cavwp", "WebrootSecureAnywhere"
    };

    private static readonly string[] ProtectedPublishers =
    [
        "Microsoft Windows Defender", "ESET", "Bitdefender", "Kaspersky", "McAfee",
        "Norton", "Gen Digital", "Avast", "AVG Technologies", "Sophos", "Trend Micro",
        "Malwarebytes", "Avira", "F-Secure", "Emsisoft", "Comodo", "Panda Security", "Webroot"
    ];

    public static bool IsProtectedSecurityProduct(string? processName, string? executablePath, string? publisher)
    {
        var name = Path.GetFileNameWithoutExtension(processName ?? string.Empty);
        var pathName = Path.GetFileNameWithoutExtension(executablePath ?? string.Empty);
        if (ProtectedProcessNames.Contains(name) || ProtectedProcessNames.Contains(pathName)) return true;

        var normalizedPublisher = publisher ?? string.Empty;
        return ProtectedPublishers.Any(vendor => normalizedPublisher.Contains(vendor, StringComparison.OrdinalIgnoreCase));
    }
}
