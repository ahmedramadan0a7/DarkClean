namespace DarkClean.Models;

/// <summary>
/// The release history shown on the Updates page. Add a new entry here when a version ships;
/// the newest entry is marked as the current build automatically.
/// </summary>
public static class ChangelogCatalog
{
    public static IReadOnlyList<UpdateRelease> Build(bool arabic, string currentVersion, string? newVersion = null)
    {
        var releases = new List<UpdateRelease>
        {
            new()
            {
                Version = "1.0.2",
                Title = arabic ? "استجابة أسرع وتحسين ذاكرة أقوى" : "Snappier gauges and stronger memory optimization",
                Date = arabic ? "يناير 2027" : "January 2027",
                Highlights = arabic ? Arabic102 : English102
            },
            new()
            {
                Version = "1.0.1",
                Title = arabic ? "هوية A7 Studio وتنزيل التحديث" : "A7 Studio branding and in-app updates",
                Date = arabic ? "ديسمبر 2026" : "December 2026",
                Highlights = arabic ? Arabic101 : English101
            },
            new()
            {
                Version = "1.0.0",
                Title = arabic ? "الإصدار الأول" : "First release",
                Date = arabic ? "ديسمبر 2026" : "December 2026",
                Highlights = arabic ? Arabic100 : English100
            }
        };

        return releases
            .Select(release => new UpdateRelease
            {
                Version = release.Version,
                Title = release.Title,
                Date = release.Date,
                Highlights = release.Highlights,
                BadgeText = SameVersion(release.Version, currentVersion)
                    ? (arabic ? "الحالي" : "Current")
                    : SameVersion(release.Version, newVersion) ? (arabic ? "جديد" : "New") : string.Empty
            })
            .ToList();
    }

    private static bool SameVersion(string left, string? right) =>
        !string.IsNullOrWhiteSpace(right) &&
        string.Equals(left.Trim().TrimStart('v', 'V'), right!.Trim().TrimStart('v', 'V'), StringComparison.OrdinalIgnoreCase);

    private static readonly string[] English102 =
    {
        "Automatic memory optimization: pick a threshold in Settings and DarkClean runs the same pass by itself when usage stays high, with a cooldown, hysteresis and a log of every run.",
        "The CPU percentage now comes from the same Windows counter Task Manager reads, so turbo and throttling no longer make the two numbers disagree.",
        "The CPU, RAM and GPU gauges refresh every second on a worker thread, so the dashboard stays responsive while they update.",
        "Free Up RAM now trims working sets, purges the standby list and trims the system file cache in one pass, and reports what Windows itself shows before and after.",
        "Clicking a tray number brings the DarkClean window to the front instead of leaving it behind the active window.",
        "The Ctrl+Alt+A shortcut is owned by the application rather than the window, so it works with DarkClean in the tray, and it retries when another program holds the combination.",
        "Game Mode lists games installed in Steam, Epic, GOG, Riot and similar libraries even when they have no visible window.",
        "Game Mode has an Add game… button for titles installed outside the Steam, Epic and other library folders; the choice is remembered and a game that is not running stays listed so it can be removed.",
        "The DarkClean logo renders again in the About panel.",
        "New A7 Studio accounts block on the About panel, next to the personal accounts."
    };

    private static readonly string[] Arabic102 =
    {
        "تحسين ذاكرة تلقائي: اختار حد من الإعدادات وDarkClean بيعمل نفس التحسين لوحده لما الاستخدام يفضل عالي، مع فترة انتظار وسجل لكل مرة.",
        "نسبة المعالج بقت من نفس العداد اللي Task Manager بيقرأ منه، فالتيربو والتهدئة مش هيخلوا الرقمين يختلفوا.",
        "مؤشرات المعالج والذاكرة وكارت الشاشة بتتحدث كل ثانية على خيط منفصل، فالواجهة بتفضل سريعة وهي بتتحدث.",
        "تحرير الذاكرة بقى بيعمل التلاتة في مرة واحدة: تقليل الأجزاء المقيمة، تفريغ قائمة Standby، وتقليم كاش ملفات النظام، وبيعرض أرقام Windows نفسه قبل وبعد.",
        "الضغط على أرقام شريط النظام بيرجّع نافذة DarkClean للمقدمة بدل ما تفضل ورا النافذة الشغالة.",
        "اختصار Ctrl+Alt+A بقى ملك البرنامج مش النافذة، فبيشتغل وانت في شريط النظام، وبيعيد المحاولة لو برنامج تاني واخد نفس الاختصار.",
        "وضع اللعب بيعرض الألعاب المثبتة في مكتبات Steam وEpic وGOG وRiot وغيرها حتى لو ملهاش نافذة ظاهرة.",
        "وضع اللعب فيه زر «أضف لعبة…» للألعاب المتثبتة برة مجلدات Steam وEpic وغيرها؛ الاختيار بيتحفظ، واللعبة اللي مش شغالة بتفضل في القائمة عشان تقدر تشيلها.",
        "لوجو DarkClean رجع يظهر في صفحة «عن DarkClean».",
        "قسم جديد لحسابات A7 Studio في صفحة «عن DarkClean» جنب الحسابات الشخصية."
    };

    private static readonly string[] English101 =
    {
        "Published by A7 Studio.",
        "Copyright notice and a proprietary license added.",
        "The installer and the exe now show A7 Studio as the publisher.",
        "The Download update button now fetches the package inside DarkClean, with a progress bar and no browser window."
    };

    private static readonly string[] Arabic101 =
    {
        "البرنامج بقى باسم A7 Studio.",
        "إشعار حقوق النشر وترخيص خاص.",
        "الـ installer والـ exe بيعرضوا A7 Studio كالناشر.",
        "زر تحميل التحديث بينزّل الملف جوه البرنامج من غير متصفح، مع شريط تقدم."
    };

    private static readonly string[] Arabic100 =
    {
        "تنظيف آمن للملفات المؤقتة والكاش ومخلفات Windows، مع معاينة الحجم قبل الحذف.",
        "تحسين الذاكرة: انت اللي تختار البرامج اللي تتحرر، والنتيجة تظهر قبل وبعد.",
        "مؤشرات المعالج والذاكرة وكارت الشاشة جنب الساعة، وأيقونة واحدة تجمعهم.",
        "اختصار Ctrl+Alt+M يحرر الرام من أي مكان وانت شغال.",
        "مراقبة العمليات والشبكة لحظة بلحظة، مع سجل استهلاك لكل تطبيق.",
        "وضع اللعب: أولوية أعلى للعبة وخطة طاقة عالية الأداء، وكل حاجة ترجع زي ما كانت بعد اللعب.",
        "الخصوصية: مين استخدم الكاميرا والمايك والموقع، وسجل الوصول.",
        "إدارة تطبيقات بدء التشغيل وتطبيقات الخلفية وخدمات Windows.",
        "تحليل المساحة: أكبر المجلدات والملفات وأنواع الملفات على الهارد.",
        "حذف ملف أو مجلد بعد فحصه، مع حماية مجلدات Windows والبرامج المثبتة.",
        "واجهة عربي وإنجليزي، وبتتبع وضع Windows الفاتح والداكن فورًا.",
        "صفحة تابعني بحساباتي، ودعم مادي من PayPal.",
        "صفحة التحديثات: سجل الإصدارات، وبتدور لوحدها لو في نسخة أحدث أول ما تفتح البرنامج."
    };

    private static readonly string[] English100 =
    {
        "Safe cleaning of temporary files, caches and Windows leftovers, with the size shown before anything is removed.",
        "Memory optimizer: you choose which apps are trimmed, and the result is shown before and after.",
        "CPU, RAM and GPU indicators next to the clock, with one combined tray icon.",
        "Ctrl+Alt+M frees RAM from anywhere while you work.",
        "Live process and network monitoring, with a usage log for every application.",
        "Game Mode: higher priority for the game and the High Performance plan, with everything restored when the game exits.",
        "Privacy: which apps used the camera, microphone and location, with an access history.",
        "Manage startup apps, background apps and Windows services.",
        "Disk analysis: the largest folders, files and file types on the drive.",
        "Remove a file or folder after inspecting it, with Windows and installed-program folders protected.",
        "Arabic and English interface that follows the Windows light/dark setting instantly.",
        "A Follow me page with my accounts, plus PayPal support.",
        "Updates page: the release history, and an automatic check for a newer build when DarkClean opens."
    };
}
