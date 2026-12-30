using System.Diagnostics;
using System.Text.Json;
using DarkClean.Helpers;
using DarkClean.Models;

namespace DarkClean.Services;

/// <summary>Result of trying to change one service.</summary>
public enum ServiceChangeResult
{
    Applied,
    NeedsAdministrator,
    Failed,

    /// <summary>Windows refuses to stop this service while it is running.</summary>
    NotStoppable
}

/// <summary>What forcing a service off actually achieved.</summary>
public enum ServiceForceResult
{
    /// <summary>Its host process was frozen, so it is not running now.</summary>
    SuspendedNow,

    /// <summary>It is switched off for the next start; it keeps running until Windows restarts.</summary>
    WaitsForRestart,

    NeedsAdministrator,
    Failed
}

/// <summary>
/// Reads the Windows services on this PC, shows the ones most people never need, and switches a
/// service between its normal start mode and Disabled. The original start mode of every service it
/// touches is kept in a small backup file, so everything can be put back exactly as it was.
/// </summary>
public sealed class WindowsServicesService
{
    private const string ServicesKey = @"SYSTEM\CurrentControlSet\Services";
    private const int StartDisabled = 4;

    private static readonly string BackupFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DarkClean");

    private static readonly string BackupPath = Path.Combine(BackupFolder, "service-backup.json");

    private sealed record Definition(string Key, string English, string Arabic, string EnglishSummary,
        string ArabicSummary, string EnglishImpact, string ArabicImpact, ServiceRisk Risk);

    private static readonly Definition[] Catalog =
    {
        new("Fax", "Fax", "الفاكس",
            "Sends and receives faxes through a fax modem.",
            "بتبعت وتستقبل فاكس من خلال مودم فاكس.",
            "Nothing. It only runs when you send a fax from Windows.",
            "مفيش. مش بتشتغل إلا لو بتبعت فاكس من ويندوز.", ServiceRisk.Safe),

        new("RemoteRegistry", "Remote Registry", "الريجستري عن بعد",
            "Lets another computer read and change this PC's registry over the network.",
            "بتسمح لجهاز تاني يقرأ ويعدّل ريجستري الجهاز ده عبر الشبكة.",
            "Nothing you use, and closing it shuts a door attackers look for.",
            "مفيش حاجة بتستخدمها، وقفلها بيقفل باب بيدور عليه الهاكرز.", ServiceRisk.Safe),

        new("AJRouter", "AllJoyn Router", "موجّه AllJoyn",
            "Connects old Internet-of-Things devices that speak AllJoyn.",
            "بتوصل أجهزة إنترنت الأشياء القديمة اللي بتتكلم AllJoyn.",
            "Nothing unless you own AllJoyn smart devices.",
            "مفيش إلا لو عندك أجهزة ذكية قديمة بتستخدم AllJoyn.", ServiceRisk.Safe),

        new("RetailDemo", "Retail Demo", "وضع العرض",
            "Runs the demo mode used on PCs standing in shops.",
            "بتشغّل وضع العرض على الأجهزة اللي واقفة في المحلات.",
            "Nothing. It only matters on a store display unit.",
            "مفيش. بتفرق بس في جهاز معروض في محل.", ServiceRisk.Safe),

        new("MapsBroker", "Downloaded Maps Manager", "مدير الخرايط المحمّلة",
            "Keeps the offline maps used by the Maps app up to date.",
            "بتحدّث الخرايط المحمّلة اللي بيستخدمها تطبيق الخرايط.",
            "Offline maps stop updating. Maps still work online.",
            "الخرايط أوفلاين مش هتتحدث. الخرايط أونلاين شغالة عادي.", ServiceRisk.Safe),

        new("wisvc", "Windows Insider Service", "خدمة Windows Insider",
            "Delivers preview builds if you joined the Insider programme.",
            "بتوصلك نسخ تجريبية لو مشترك في برنامج Insider.",
            "You cannot join or receive Insider builds.",
            "مش هتقدر تشترك أو تستقبل نسخ Insider.", ServiceRisk.Safe),

        new("TabletInputService", "Touch Keyboard and Handwriting", "الكيبورد اللمسي والكتابة اليدوية",
            "Shows the on-screen keyboard and the handwriting panel for touch screens.",
            "بتظهر الكيبورد اللي على الشاشة ولوحة الكتابة اليدوية للشاشات اللمس.",
            "The on-screen keyboard stops appearing. No effect on a normal monitor.",
            "الكيبورد اللي على الشاشة مش هيظهر. مفيش تأثير على شاشة عادية.", ServiceRisk.Safe),

        new("SensorService", "Sensor Service", "خدمة الحساسات",
            "Reads light, rotation and other hardware sensors.",
            "بتقرأ الحساسات زي الإضاءة والدوران.",
            "Nothing on a desktop, which has no sensors.",
            "مفيش على ديسكتوب لأن مفيهوش حساسات.", ServiceRisk.Safe),

        new("SensorDataService", "Sensor Data Service", "بيانات الحساسات",
            "Collects the readings coming from those sensors.",
            "بتجمع القراءات اللي جاية من الحساسات دي.",
            "Nothing on a desktop.",
            "مفيش على ديسكتوب.", ServiceRisk.Safe),

        new("WalletService", "Wallet Service", "خدمة المحفظة",
            "Supports the old Windows Wallet for cards and payment details.",
            "بتدعم محفظة ويندوز القديمة للكروت وبيانات الدفع.",
            "Nothing. Nothing in Windows 10 uses it any more.",
            "مفيش. مفيش حاجة في ويندوز 10 بتستخدمها دلوقتي.", ServiceRisk.Safe),

        new("WMPNetworkSvc", "Media Player Network Sharing", "مشاركة الميديا على الشبكة",
            "Shares Windows Media Player libraries with other devices on the network.",
            "بتشارك مكتبة Windows Media Player مع أجهزة تانية على الشبكة.",
            "You cannot stream your library to other devices. Playing on this PC is fine.",
            "مش هتقدر تبث المكتبة لأجهزة تانية. التشغيل على الجهاز نفسه شغال.", ServiceRisk.Safe),

        new("dmwappushservice", "Device Management WAP Push", "إدارة رسائل الأجهزة",
            "Handles old mobile-operator management messages and a telemetry channel.",
            "بتتعامل مع رسائل إدارة قديمة من شركات المحمول وقناة تليمتري.",
            "Nothing you use. It is a telemetry channel.",
            "مفيش حاجة بتستخدمها. دي قناة تليمتري.", ServiceRisk.Safe),

        new("DiagTrack", "Connected User Experiences and Telemetry", "التليمتري وتجربة المستخدم",
            "Sends diagnostic data about Windows to Microsoft.",
            "بتبعت بيانات تشخيص عن ويندوز لمايكروسوفت.",
            "Windows sends no usage data. Some Feedback Hub reports stop working.",
            "ويندوز مش هيبعت بيانات استخدام. بعض تقارير Feedback Hub مش هتشتغل.", ServiceRisk.Safe),

        new("XblAuthManager", "Xbox Live Auth Manager", "تسجيل دخول Xbox Live",
            "Signs you in to Xbox Live for the Xbox app and Game Pass.",
            "بتسجّل دخولك Xbox Live لتطبيق Xbox وGame Pass.",
            "The Xbox app and Game Pass cannot sign in. Some Store games need it too.",
            "تطبيق Xbox وGame Pass مش هيعرفوا يسجّلوا دخول. بعض ألعاب المتجر محتاجاها.", ServiceRisk.Safe),

        new("XblGameSave", "Xbox Live Game Save", "حفظ ألعاب Xbox",
            "Syncs game saves to the cloud for Xbox titles.",
            "بترفع حفظ الألعاب على السحابة لألعاب Xbox.",
            "Cloud saves stop syncing.",
            "الحفظ على السحابة مش هيتزامن.", ServiceRisk.Safe),

        new("XboxNetApiSvc", "Xbox Live Networking", "شبكة Xbox Live",
            "Handles multiplayer networking for Xbox titles.",
            "بتدير شبكة اللعب الجماعي لألعاب Xbox.",
            "Multiplayer in Xbox titles stops working.",
            "اللعب الجماعي في ألعاب Xbox مش هيشتغل.", ServiceRisk.Safe),

        new("XboxGipSvc", "Xbox Accessory Management", "إدارة إكسسوارات Xbox",
            "Supports Xbox controllers and headsets.",
            "بتدعم دراعات وسماعات Xbox.",
            "An Xbox controller may stop working.",
            "الدراع ممكن ميشتغلش.", ServiceRisk.Safe),

        new("Spooler", "Print Spooler", "خدمة الطباعة",
            "Queues print jobs and talks to your printer.",
            "بتنظّم طلبات الطباعة وبتكلم الطابعة.",
            "You cannot print at all. Only switch it off when there is no printer.",
            "مش هتقدر تطبع خالص. اقفلها بس لو مفيش طابعة.", ServiceRisk.Conditional),

        new("bthserv", "Bluetooth Support", "دعم البلوتوث",
            "Lets Windows find and connect Bluetooth devices.",
            "بتخلي ويندوز يلاقي ويتوصل بأجهزة البلوتوث.",
            "No Bluetooth at all. Only switch it off when the PC has none.",
            "مفيش بلوتوث خالص. اقفلها بس لو الجهاز مفيهوش بلوتوث.", ServiceRisk.Conditional),

        new("BTAGService", "Bluetooth Audio Gateway", "بوابة صوت البلوتوث",
            "Routes sound to Bluetooth headsets and speakers.",
            "بتوصّل الصوت لسماعات البلوتوث.",
            "Bluetooth headphones stop working.",
            "سماعات البلوتوث مش هتشتغل.", ServiceRisk.Conditional),

        new("PhoneSvc", "Phone Service", "خدمة الهاتف",
            "Manages the phone modem and call features.",
            "بتدير مودم التليفون ومزايا المكالمات.",
            "Nothing unless the PC has a modem or a call app.",
            "مفيش إلا لو الجهاز فيه مودم أو تطبيق مكالمات.", ServiceRisk.Conditional),

        new("icssvc", "Windows Mobile Hotspot", "نقطة اتصال ويندوز",
            "Shares this PC's internet connection as a Wi-Fi hotspot.",
            "بتشارك نت الجهاز كنقطة اتصال Wi-Fi.",
            "You cannot share internet from this PC.",
            "مش هتقدر تشارك النت من الجهاز.", ServiceRisk.Conditional),

        new("WerSvc", "Windows Error Reporting", "تقارير الأخطاء",
            "Collects crash reports and offers fixes for them.",
            "بتجمع تقارير الأعطال وبتقترح حلول ليها.",
            "Crashes stop sending reports to Microsoft. Nothing else changes.",
            "الأعطال مش هتبعت تقارير لمايكروسوفت. مفيش أي حاجة تانية بتتغير.", ServiceRisk.Conditional)
    };

    private static ServiceTexts Texts(bool arabic) => arabic
        ? new ServiceTexts("بتعمل إيه", "لو قفلتها", "يعمل", "متوقف", "هيقف بعد الريستارت", "تشغيل", "إيقاف")
        : new ServiceTexts("What it does", "If you switch it off", "Running", "Stopped", "Stops on restart", "Start", "Stop");

    public bool IsElevated => ElevationHelper.IsRunningElevated();

    public bool HasBackup
    {
        get
        {
            try
            {
                return File.Exists(BackupPath) && ReadBackup().Count > 0;
            }
            catch
            {
                return false;
            }
        }
    }

    public IReadOnlyList<ServiceEntry> Load(Action<ServiceEntry, bool> onToggle)
    {
        var arabic = LocalizationManager.Instance.IsArabic;
        var statuses = ReadStatuses();
        var rows = new List<ServiceEntry>();

        foreach (var definition in Catalog)
        {
            var start = ReadStartMode(definition.Key);
            if (start is null) continue;

            rows.Add(new ServiceEntry(
                definition.Key,
                arabic ? definition.Arabic : definition.English,
                arabic ? definition.ArabicSummary : definition.EnglishSummary,
                arabic ? definition.ArabicImpact : definition.EnglishImpact,
                definition.Risk,
                start != StartDisabled,
                statuses.TryGetValue(definition.Key, out var status) && status.Running,
                !statuses.TryGetValue(definition.Key, out var stopCheck) || stopCheck.CanStop,
                Texts(arabic),
                onToggle));
        }

        return rows.OrderBy(row => row.Title, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    public ServiceChangeResult SetEnabled(ServiceEntry entry, bool enabled)
    {
        var result = SetStartMode(entry.Key, enabled);
        if (result == ServiceChangeResult.Applied) entry.IsRunning = IsRunningNow(entry.Key);
        return result;
    }

    /// <summary>
    /// Writes the start mode for one service and stops or starts it, without touching any row, so a
    /// bulk change can run off the UI thread.
    /// </summary>
    public ServiceChangeResult SetStartMode(string serviceKey, bool enabled)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(ServicesKey + "\\" + serviceKey, writable: true);
            if (key is null) return ServiceChangeResult.Failed;

            var current = key.GetValue("Start") is int value ? value : 3;
            if (enabled)
            {
                var original = TakeOriginal(serviceKey) ?? 3;
                key.SetValue("Start", original, Microsoft.Win32.RegistryValueKind.DWord);
            }
            else
            {
                RememberOriginal(serviceKey, current);
                key.SetValue("Start", StartDisabled, Microsoft.Win32.RegistryValueKind.DWord);
            }

            RunSc(enabled ? "start" : "stop", serviceKey);
            return ServiceChangeResult.Applied;
        }
        catch (UnauthorizedAccessException)
        {
            return ServiceChangeResult.NeedsAdministrator;
        }
        catch (System.Security.SecurityException)
        {
            return ServiceChangeResult.NeedsAdministrator;
        }
        catch
        {
            return ServiceChangeResult.Failed;
        }
    }

    /// <summary>Starts or stops a service right now. The start mode is left exactly as it is.</summary>
    public ServiceChangeResult SetRunning(string serviceKey, bool run)
    {
        try
        {
            if (run)
            {
                // A disabled service refuses to start (error 1058), so allow it to run again first.
                var startMode = ReadStartMode(serviceKey);
                if (startMode is null) return ServiceChangeResult.Failed;
                if (startMode == StartDisabled)
                {
                    WriteStart(serviceKey, TakeOriginal(serviceKey) ?? 3);
                }
            }

            var output = Run(run ? "start" : "stop", "\"" + serviceKey + "\"");

            if (output.Contains("denied", StringComparison.OrdinalIgnoreCase)
                || output.Contains("error 5", StringComparison.OrdinalIgnoreCase))
                return ServiceChangeResult.NeedsAdministrator;

            if (!run && (output.Contains("1061", StringComparison.Ordinal)
                         || output.Contains("1062", StringComparison.Ordinal)
                         || output.Contains("cannot accept control", StringComparison.OrdinalIgnoreCase)
                         || output.Contains("not valid for this service", StringComparison.OrdinalIgnoreCase)))
                return ServiceChangeResult.NotStoppable;

            if (WaitForState(serviceKey, run)) return ServiceChangeResult.Applied;
            return ServiceChangeResult.Failed;
        }
        catch (UnauthorizedAccessException)
        {
            return ServiceChangeResult.NeedsAdministrator;
        }
        catch (System.Security.SecurityException)
        {
            return ServiceChangeResult.NeedsAdministrator;
        }
        catch
        {
            return ServiceChangeResult.Failed;
        }
    }

    /// <summary>
    /// Switches off a service that refuses a normal stop. Freezing its host process is not an option:
    /// the service manager notices an unresponsive host and starts the service again, which is why a
    /// frozen service comes back on its own. Disabling it is what actually keeps it off.
    /// </summary>
    public ServiceForceResult ForceStop(ServiceEntry entry)
    {
        try
        {
            var startMode = ReadStartMode(entry.Key);
            if (startMode is null) return ServiceForceResult.Failed;
            if (startMode != StartDisabled)
            {
                RememberOriginal(entry.Key, startMode.Value);
                WriteStart(entry.Key, StartDisabled);
            }

            entry.IsRunning = IsRunningNow(entry.Key);
            return ServiceForceResult.WaitsForRestart;
        }
        catch (UnauthorizedAccessException)
        {
            return ServiceForceResult.NeedsAdministrator;
        }
        catch (System.Security.SecurityException)
        {
            return ServiceForceResult.NeedsAdministrator;
        }
        catch
        {
            return ServiceForceResult.Failed;
        }
    }

    /// <summary>True when the service is running at this moment.</summary>
    public bool IsRunning(string serviceKey) => IsRunningNow(serviceKey);

    /// <summary>A stop or start is not instant, so give it a moment before calling it a failure.</summary>
    private static bool WaitForState(string serviceKey, bool run)
    {
        for (var attempt = 0; attempt < 12; attempt++)
        {
            if (IsRunningNow(serviceKey) == run) return true;
            Thread.Sleep(250);
        }

        return IsRunningNow(serviceKey) == run;
    }

    /// <summary>Puts every service this app changed back to the start mode it had before.</summary>
    public ServiceChangeResult RestoreAll()
    {
        try
        {
            var backup = ReadBackup();
            if (backup.Count == 0) return ServiceChangeResult.Failed;
            var failed = false;

            foreach (var pair in backup)
            {
                using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(ServicesKey + "\\" + pair.Key, writable: true);
                if (key is null)
                {
                    failed = true;
                    continue;
                }

                key.SetValue("Start", pair.Value, Microsoft.Win32.RegistryValueKind.DWord);
            }

            TryDeleteBackup();
            return failed ? ServiceChangeResult.Failed : ServiceChangeResult.Applied;
        }
        catch (UnauthorizedAccessException)
        {
            return ServiceChangeResult.NeedsAdministrator;
        }
        catch (System.Security.SecurityException)
        {
            return ServiceChangeResult.NeedsAdministrator;
        }
        catch
        {
            return ServiceChangeResult.Failed;
        }
    }

    private static void WriteStart(string serviceKey, int startMode)
    {
        using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(ServicesKey + "\\" + serviceKey, writable: true);
        key?.SetValue("Start", startMode, Microsoft.Win32.RegistryValueKind.DWord);
    }

    private static int? ReadStartMode(string key)
    {
        try
        {
            using var service = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(ServicesKey + "\\" + key, writable: false);
            return service?.GetValue("Start") is int value ? value : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Live state of one service, plus whether Windows lets it be stopped on demand.</summary>
    private readonly record struct ServiceStatus(bool Running, bool CanStop);

    /// <summary>
    /// One pass over every service, so the page does not start a process per row. CanStop matters
    /// because some Windows services refuse to stop while they run, and the page says so instead of
    /// offering a button that cannot work.
    /// </summary>
    private static Dictionary<string, ServiceStatus> ReadStatuses()
    {
        var map = new Dictionary<string, ServiceStatus>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var output = RunPowerShell("Get-Service | ForEach-Object { $_.Name + '|' + $_.Status + '|' + $_.CanStop }");
            foreach (var line in output.Split('\n'))
            {
                var parts = line.Trim().Split('|');
                if (parts.Length != 3) continue;
                var running = parts[1].Equals("Running", StringComparison.OrdinalIgnoreCase);
                var canStop = parts[2].Equals("True", StringComparison.OrdinalIgnoreCase);
                map[parts[0].Trim()] = new ServiceStatus(running, canStop);
            }
        }
        catch
        {
            // Fall back to sc.exe below.
        }

        if (map.Count > 0) return map;

        try
        {
            var output = Run("query", "type= service state= all");
            string? current = null;
            foreach (var line in output.Split('\n'))
            {
                var trimmed = line.Trim();
                if (trimmed.StartsWith("SERVICE_NAME:", StringComparison.OrdinalIgnoreCase))
                {
                    current = trimmed["SERVICE_NAME:".Length..].Trim();
                }
                else if (current is not null && trimmed.StartsWith("STATE", StringComparison.OrdinalIgnoreCase))
                {
                    map[current] = new ServiceStatus(trimmed.Contains("RUNNING", StringComparison.OrdinalIgnoreCase), true);
                }
            }
        }
        catch
        {
            // Without sc.exe the list simply shows every service as stopped.
        }

        return map;
    }

    private static string RunPowerShell(string command)
    {
        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = "-NoProfile -NonInteractive -Command \"" + command + "\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        });
        if (process is null) return string.Empty;
        var output = process.StandardOutput.ReadToEnd();
        _ = process.StandardError.ReadToEnd();
        process.WaitForExit(10000);
        return output;
    }

    private static bool IsRunningNow(string serviceKey)
    {
        try
        {
            var output = Run("query", "\"" + serviceKey + "\"");
            return output.Contains("RUNNING", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static void RunSc(string verb, string serviceKey)
    {
        try
        {
            Run(verb, "\"" + serviceKey + "\"");
        }
        catch
        {
            // The start mode is what matters; a service that refuses to stop still stops at reboot.
        }
    }

    private static string Run(string arguments, string tail)
    {
        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = "sc.exe",
            Arguments = arguments + " " + tail,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        });
        if (process is null) return string.Empty;
        var output = process.StandardOutput.ReadToEnd();
        _ = process.StandardError.ReadToEnd();
        process.WaitForExit(8000);
        return output;
    }

    private static void RememberOriginal(string serviceKey, int startMode)
    {
        var backup = ReadBackup();
        if (backup.ContainsKey(serviceKey)) return;
        backup[serviceKey] = startMode;
        WriteBackup(backup);
    }

    private static int? TakeOriginal(string serviceKey)
    {
        var backup = ReadBackup();
        if (!backup.TryGetValue(serviceKey, out var original)) return null;
        backup.Remove(serviceKey);
        if (backup.Count == 0) TryDeleteBackup();
        else WriteBackup(backup);
        return original;
    }

    private static Dictionary<string, int> ReadBackup()
    {
        try
        {
            if (!File.Exists(BackupPath)) return new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var json = File.ReadAllText(BackupPath);
            var parsed = JsonSerializer.Deserialize<Dictionary<string, int>>(json);
            return parsed is null
                ? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, int>(parsed, StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static void WriteBackup(Dictionary<string, int> backup)
    {
        try
        {
            Directory.CreateDirectory(BackupFolder);
            File.WriteAllText(BackupPath, JsonSerializer.Serialize(backup, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // A missing backup only costs the exact original value on restore.
        }
    }

    private static void TryDeleteBackup()
    {
        try
        {
            if (File.Exists(BackupPath)) File.Delete(BackupPath);
        }
        catch
        {
            // Nothing to do; an old backup is harmless.
        }
    }
}
