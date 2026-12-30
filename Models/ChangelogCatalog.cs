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
