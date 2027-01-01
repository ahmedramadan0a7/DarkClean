using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Data;
using System.Windows.Markup;

namespace DarkClean.Helpers;

public sealed class LocalizationManager : INotifyPropertyChanged
{
    private string _language = "en";
    private int _languageVersion;
    private static readonly Lazy<LocalizationManager> LazyInstance = new(() => new LocalizationManager());
    public static LocalizationManager Instance => LazyInstance.Value;

    private readonly Dictionary<string, string> _arabic = new(StringComparer.Ordinal)
    {
        ["Dashboard"] = "لوحة المعلومات", ["System Cleaner"] = "تنظيف النظام", ["Running Processes"] = "العمليات الجارية",
        ["Memory Optimizer"] = "تحسين الذاكرة", ["Network Monitor"] = "مراقبة الشبكة", ["Cleaning History"] = "سجل التنظيف",
        ["Privacy"] = "الخصوصية", ["Game Mode"] = "وضع اللعب", ["File Removal"] = "حذف الملفات", ["Settings"] = "الإعدادات",
        ["WORKSPACE"] = "مساحة العمل",
        ["BETA 1.3"] = "نسخة تجريبية", ["Windows monitor ready"] = "مراقبة Windows جاهزة",
        ["Personalize DarkClean"] = "تخصيص DarkClean", ["Choose how the application looks, the language used by its interface, and whether it starts with Windows."] = "اختر مظهر البرنامج ولغة الواجهة، وحدد ما إذا كان سيعمل عند تسجيل الدخول إلى Windows.",
        ["About DarkClean and where to follow it."] = "نبذة عن DarkClean و A7 Studio وفين تتابعهم.", ["Windows cleanup, performance and privacy tools by A7 Studio."] = "أدوات تنظيف وتحسين وخصوصية لـ Windows، من تطوير A7 Studio.", ["Follow me"] = "تابعني", ["Facebook"] = "فيسبوك", ["Instagram"] = "إنستجرام", ["TikTok"] = "تيك توك", ["YouTube"] = "يوتيوب", ["Discord"] = "ديسكورد", ["Discord server"] = "سيرفر ديسكورد",
        ["My accounts on social media."] = "حساباتي على السوشيال ميديا.",
        ["Automatic optimization"] = "التحسين التلقائي",
        ["Let DarkClean free RAM by itself when usage stays high."] = "خلي DarkClean يحرر الذاكرة لوحده لما الاستخدام يفضل عالي.",
        ["Optimize RAM automatically"] = "تحسين الذاكرة تلقائيًا",
        ["Threshold"] = "الحد",
        ["Runs the same pass as Free Up RAM: working sets, standby list and system file cache. It waits ten minutes between runs, only starts when usage stays above the threshold, and never runs over a full-screen game or video."] = "بيعمل نفس اللي بيعمله «تحرير الذاكرة»: تقليل الأجزاء المقيمة، تفريغ قائمة Standby، وتقليم كاش ملفات النظام. بيستنى عشر دقايق بين كل مرة، وبيبدأ بس لما الاستخدام يفضل فوق الحد، ومش بيشتغل أبدًا فوق لعبة أو فيديو ملء الشاشة.",
        ["The standby purge and the file-cache trim need administrator rights; without them the pass only trims working sets."] = "تفريغ قائمة Standby وتقليم كاش ملفات النظام محتاجين صلاحية مسؤول؛ من غيرها التحسين بيعمل تقليل الأجزاء المقيمة بس.",
        ["Add game…"] = "أضف لعبة…", ["Remove"] = "إزالة",
        ["Add a game installed outside the Steam, Epic and other library folders."] = "أضف لعبة متثبتة برة مجلدات Steam وEpic وغيرها.",
        ["Remove the game you added by hand from the list."] = "شيل اللعبة اللي ضفتها بإيدك من القائمة.",
        ["A7 Studio accounts"] = "حسابات A7 Studio", ["The studio accounts, separate from my personal ones."] = "حسابات الاستوديو، منفصلة عن حساباتي الشخصية.", ["X (Twitter)"] = "إكس (تويتر)",
        ["Appearance"] = "المظهر", ["Theme"] = "سمة البرنامج", ["Dark"] = "داكن", ["Light"] = "فاتح", ["Same as Windows"] = "زي الويندوز", ["Language"] = "اللغة",
        ["English"] = "الإنجليزية", ["العربية"] = "العربية", ["Startup"] = "بدء التشغيل", ["Start DarkClean when I sign in to Windows"] = "تشغيل DarkClean عند تسجيل الدخول إلى Windows",
        ["This setting applies to your Windows user account only. You can turn it off here or in Windows Startup Apps."] = "يُطبّق هذا الخيار على حساب Windows الحالي فقط. يمكنك إيقافه من هنا أو من تطبيقات بدء التشغيل في Windows.",
        ["System tray monitor"] = "مؤشرات شريط النظام",
        ["Choose which hardware indicators appear in the tray menu and tooltip."] = "اختر مؤشرات العتاد التي تريد عرضها بجوار الساعة وفي تلميح الأيقونة.",
        ["Show CPU usage"] = "إظهار استهلاك المعالج",
        ["Show RAM usage"] = "إظهار استهلاك الذاكرة",
        ["Show GPU usage"] = "إظهار استهلاك كارت الشاشة",
        ["Open DarkClean"] = "فتح DarkClean",
        ["Exit DarkClean"] = "إنهاء DarkClean",
        ["No hardware metrics enabled"] = "لم يتم اختيار أي مؤشرات للعرض",
        ["Not available"] = "غير متاح",
        ["Number colour"] = "لون الأرقام",
        ["Optimize now"] = "تحسين الآن",
        ["Appearance"] = "المظهر",
        ["Theme and interface language."] = "السمة ولغة الواجهة.",
        ["Tray icons"] = "أيقونات الشريط",
        ["Which indicators appear next to the clock, and how they look."] = "المؤشرات اللي بتظهر جنب الساعة وشكلها.",
        ["Shortcut"] = "الاختصار",
        ["A global key to free up RAM."] = "مفتاح سريع لتحرير الذاكرة من أي مكان.",
        ["Start DarkClean when you sign in to Windows."] = "تشغيل DarkClean أول ما تدخل على Windows.",
        ["One icon keeps CPU, RAM and GPU together."] = "أيقونة واحدة بتجمع المعالج والذاكرة وكارت الشاشة مع بعض.",
        ["Startup apps"] = "تطبيقات بدء التشغيل",
        ["Background apps"] = "تطبيقات الخلفية",
        ["Services"] = "الخدمات",
        ["Windows services you can switch off without losing anything you use. Rest the mouse on any service to see what it does."] = "خدمات في Windows تقدر تقفلها من غير ما تخسر حاجة بتستخدمها. ريّح الماوس على أي خدمة تشوف بتعمل إيه.",

        ["Apps Windows starts when you sign in. Turning one off keeps it installed and only stops it launching."] = "البرامج اللي Windows بيشغّلها أول ما تدخل. لما توقف واحد منهم بيفضل متثبت وبيتوقف عن التشغيل التلقائي بس.",
        ["Current user"] = "المستخدم الحالي",
        ["All users"] = "كل المستخدمين",
        ["All users (32-bit)"] = "كل المستخدمين (32 بت)",
        ["Startup folder"] = "مجلد بدء التشغيل",
        ["Choose which apps may receive info, send notifications and stay up to date while you are not using them."] = "اختار التطبيقات اللي مسموح لها تستقبل بيانات وتبعت إشعارات وتفضل متحدثة وانت مش بتستخدمها.",
        ["Let apps run in the background"] = "السماح للتطبيقات بالعمل في الخلفية",
        ["Turning this off blocks background activity for every app, the same as the Windows setting."] = "إيقاف الخيار ده بيمنع نشاط كل التطبيقات في الخلفية، زي إعداد Windows بالظبط.",
        ["Choose which apps can run in the background"] = "اختار التطبيقات المسموح لها بالعمل في الخلفية",
        ["Appearance and language"] = "المظهر واللغة",
        ["Choose the theme, the interface language and whether DarkClean starts with Windows."] = "اختر سمة البرنامج ولغة الواجهة، وحدد ما إذا كان DarkClean يعمل عند تسجيل الدخول إلى Windows.",
        ["Freeze selected apps while the game runs"] = "تجميد التطبيقات المحددة أثناء اللعب",
        ["Suspends the selected background apps completely instead of only lowering their priority. They resume when Game Mode stops."] = "يوقف التطبيقات المحددة تمامًا بدل خفض أولويتها بس، وترجع تعمل أول ما وضع اللعب يتوقف.",
        ["Cached"] = "الكاش",
        ["Standby + modified pages"] = "Standby + صفحات معدّلة",
        ["Clear RAM cache"] = "تنظيف كاش الرامات",
        ["Drops the standby page list Windows counts as cached memory."] = "يفرّغ قائمة Standby اللي Windows بيحسبها كذاكرة كاش.",
        ["Trims app working sets and purges the standby page list."] = "يقلّل الجزء المقيم من التطبيقات ويفرّغ قائمة Standby في Windows.",
        ["Preview"] = "معاينة",
        ["Custom"] = "مخصص",
        ["The colour of the numbers inside the tray icons."] = "لون الأرقام داخل أيقونات شريط النظام.",
        ["Custom colour…"] = "لون مخصص…",
        ["Choose a colour"] = "اختر لونًا",
        ["Dark ink"] = "كحلي غامق",
        ["White"] = "أبيض",
        ["Black"] = "أسود",
        ["Save settings"] = "حفظ الإعدادات", ["Open Windows startup settings"] = "فتح إعدادات بدء التشغيل في Windows", ["Open Windows network settings"] = "فتح إعدادات الشبكة في Windows", ["Open Windows data usage"] = "عرض استهلاك البيانات في Windows", ["Windows Data Usage opens the native Windows report. DarkClean app history starts only after monitoring is enabled."] = "يعرض DarkClean سجل استهلاك التطبيقات الذي يحتفظ به Windows داخل البرنامج، دون الحاجة إلى فتح الإعدادات.", ["Settings saved."] = "تم حفظ الإعدادات.", ["Could not save settings: "] = "تعذر حفظ الإعدادات: ",
        ["Last 30 days — data usage"] = "استهلاك البيانات خلال آخر 30 يومًا",
        ["Reset network usage"] = "إعادة ضبط استهلاك الإنترنت",
        ["Start monitoring"] = "مراقبة الشبكة تلقائيًا", ["Run as admin"] = "يلزم تشغيل DarkClean بصلاحية المسؤول", ["Waiting for traffic"] = "بانتظار حركة بيانات",
        ["Active TCP/IPv4"] = "اتصال TCP نشط عبر IPv4", ["Active TCP/IPv6"] = "اتصال TCP نشط عبر IPv6",
        ["Active TCP/IPv4 + UDP/IPv4 socket open"] = "اتصال TCP نشط ومقبس UDP مفتوح عبر IPv4",
        ["Active TCP/IPv6 + UDP/IPv6 socket open"] = "اتصال TCP نشط ومقبس UDP مفتوح عبر IPv6",
        ["Established TCP"] = "اتصال TCP قائم", ["UDP socket open"] = "مقبس UDP مفتوح (ليس دليل نقل بيانات)", ["Established TCP + UDP socket open"] = "اتصال TCP ومقبس UDP مفتوح", ["Traffic observed"] = "تم رصد حركة بيانات", ["Observed connection"] = "اتصال مرصود",
        ["Game focus mode is active"] = "وضع التركيز على اللعبة مفعّل", ["Game focus mode is off"] = "وضع التركيز على اللعبة متوقف", ["Third-party"] = "تطبيق خارجي", ["Unknown"] = "غير معروف", ["Selected game"] = "اللعبة المحددة",
        ["Windows Temp"] = "ملفات Windows المؤقتة", ["User Temp"] = "الملفات المؤقتة للتطبيقات", ["Prefetch"] = "ملفات تحسين بدء تشغيل التطبيقات", ["DirectX Shader Cache"] = "ذاكرة DirectX المؤقتة للتظليل", ["GPU Shader Cache"] = "ذاكرة التظليل المؤقتة لكارت الشاشة",
        ["Temporary files created by Windows and installers."] = "ملفات مؤقتة ينشئها Windows وبرامج التثبيت.", ["Temporary files created by applications in your user profile."] = "ملفات مؤقتة تنشئها التطبيقات أثناء عملها على حسابك.", ["Windows application startup optimization data."] = "بيانات يستخدمها Windows لتسريع بدء تشغيل التطبيقات.", ["Rebuildable DirectX shader cache managed by Windows and graphics drivers."] = "ملفات مؤقتة يعيد Windows وتعريف كارت الشاشة إنشاءها عند الحاجة.", ["No supported GPU vendor was positively detected."] = "لم يتم التعرف على شركة كارت الشاشة بشكل مؤكد.",
        ["No supported cache path detected"] = "لم يتم العثور على مسار كاش مدعوم", ["Ready to scan"] = "جاهز للفحص", ["Optional — select to scan"] = "اختياري — حدده لإجراء الفحص", ["Not scanned"] = "لم يتم فحصه", ["Not selected"] = "غير محدد", ["Scanning…"] = "جارٍ الفحص…", ["Scan complete"] = "اكتمل الفحص", ["Not recommended for frequent cleaning. Windows manages Prefetch automatically and may need to rebuild these files."] = "لا يُنصح بمسح هذه الملفات باستمرار. يدير Windows ملفات Prefetch تلقائيًا وقد يحتاج إلى إعادة إنشائها.", ["Scan complete — some items were blocked"] = "اكتمل الفحص — تعذر الوصول إلى بعض العناصر", ["Access denied — try Run as administrator"] = "تم رفض الوصول — جرّب التشغيل كمسؤول", ["Folder not found"] = "المجلد غير موجود", ["Scanned — no files found"] = "اكتمل الفحص — لم يتم العثور على ملفات", ["Cleaned / refreshed required"] = "تم التنظيف — أعد الفحص للتحديث",
        ["Microphone & camera activity"] = "نشاط الميكروفون والكاميرا", ["Refresh activity"] = "تحديث النشاط", ["MICROPHONE"] = "الميكروفون", ["CAMERA"] = "الكاميرا",
        ["Manage microphone permissions in Windows"] = "إدارة صلاحية الميكروفون في Windows", ["Manage camera permissions in Windows"] = "إدارة صلاحية الكاميرا في Windows",
        ["APPLICATION"] = "التطبيق", ["WINDOWS STATUS"] = "حالة الاستخدام", ["LAST ACCESS"] = "آخر استخدام",
        ["Possible recent use"] = "سجل يشير إلى استخدام حديث محتمل", ["Windows indicates active use"] = "Windows يسجل أن التطبيق يستخدم الصلاحية حاليًا", ["Used recently"] = "استُخدم مؤخرًا", ["Allowed"] = "مسموح", ["Blocked"] = "محظور", ["Not recorded"] = "لا توجد بيانات مسجلة",
        ["Reads Windows access-history timestamps. When the recorded start is newer than the stop (or no stop is recorded), Windows still marks the access as active. This can be stale if an app crashed, so treat it as an OS indicator rather than a guaranteed hardware-live feed."] = "يعرض أوقات الوصول التي يسجلها Windows. إذا كان وقت البداية أحدث من وقت الإيقاف أو لم يُسجل وقت إيقاف، فيظل Windows يعتبر الوصول نشطًا. قد تبقى هذه الحالة قديمة إذا تعطل التطبيق؛ لذلك فهي مؤشر من النظام وليست بثًا مباشرًا مضمونًا للمستشعر.",
        ["Desktop EXE apps cannot generally have their microphone or camera permission switched off individually from a third-party desktop app. Use the Windows privacy page above; Windows provides per-app controls for supported Store apps and global controls for desktop apps."] = "تختلف خيارات التحكم في الميكروفون والكاميرا حسب إصدار Windows ونوع التطبيق. افتح صفحات الخصوصية بالأعلى لمراجعة خيارات التحكم المتاحة لكل تطبيق على جهازك؛ وقد تظل صلاحية تطبيقات سطح المكتب مُدارة بمفتاح عام في بعض الإصدارات.",
        ["Focus your PC on the game"] = "خصص موارد الكمبيوتر للعبة", ["Refresh apps"] = "تحديث قائمة التطبيقات", ["GAME"] = "اللعبة",
        ["Start Game Mode"] = "بدء وضع اللعب", ["Stop"] = "إيقاف", ["OPTIONAL BACKGROUND APPS TO CLOSE"] = "تطبيقات اختيارية لإغلاقها",
        ["Only checked apps receive a normal close request. They may ask you to save work and remain open."] = "سيُرسل طلب إغلاق عادي للتطبيقات المحددة فقط. قد يطلب التطبيق حفظ عملك أو يظل مفتوحًا.",
        ["CLOSE"] = "إغلاق", ["PID"] = "معرّف العملية", ["EXECUTABLE"] = "مسار التشغيل",
        ["Open Windows Game Mode settings"] = "فتح إعدادات وضع اللعب في Windows",
        ["Set game priority to High (advanced)"] = "رفع أولوية اللعبة إلى عالية (متقدم)",
        ["Switch to High Performance power plan"] = "تفعيل خطة الطاقة عالية الأداء أثناء اللعب",
        ["Trim memory of selected background apps"] = "تقليل الذاكرة المقيمة للتطبيقات المحددة",
        ["Reduce priority"] = "خفض الأولوية",
        ["Open Windows graphics preferences"] = "فتح تفضيلات الرسومات في Windows",
        ["GPU settings are managed by Windows and the graphics driver. Choose the game in Windows Graphics settings; driver-specific profiles are not changed automatically."] = "تُدار إعدادات كارت الشاشة من Windows وتعريف الشركة. يمكنك اختيار اللعبة من إعدادات الرسومات في Windows؛ ولا يغيّر DarkClean ملفات تعريف التعريف تلقائيًا.",
        ["Close selected app"] = "إغلاق التطبيق المحدد",
        ["Lower priority for selected apps"] = "خفض أولوية التطبيقات المحددة",
        ["High priority may reduce responsiveness of other tasks. Realtime priority is never used."] = "قد تؤثر الأولوية العالية في استجابة المهام الأخرى. لا يستخدم DarkClean أولوية الوقت الحقيقي نهائيًا.",
        ["Game focus safely prioritizes the selected game. Selected app changes and the power plan are restored when the game exits."] = "يرفع وضع اللعب أولوية اللعبة بأمان. تتم استعادة تغييرات التطبيقات وخطة الطاقة عند إغلاق اللعبة.",
        ["Select a game and the optional apps you want to close."] = "اختر لعبة والتطبيقات الاختيارية التي ترغب في إغلاقها.",
        ["Remove a selected file or folder"] = "حذف ملف أو مجلد تحدده", ["FILE OR FOLDER PATH"] = "مسار الملف أو المجلد", ["Browse file"] = "استعراض ملف", ["Scan"] = "فحص", ["ESTIMATED SIZE"] = "الحجم التقديري", ["FILES"] = "الملفات", ["FOLDERS"] = "المجلدات",
        ["SAFE REMOVAL RULES"] = "قواعد الحذف الآمن", ["Delete selected path permanently"] = "حذف المسار المحدد نهائيًا",
        ["Inspect a path before permanent removal. Windows, installed-program folders, junctions and symbolic links are protected."] = "افحص المسار قبل الحذف النهائي. مجلدات Windows والبرامج المثبتة وروابط المجلدات محمية.",
        ["DarkClean does not bypass file locks, terminate applications, take ownership, or force-delete protected Windows files. If another program is using a file, close that program normally and scan again. Removal can be permanent; check the selected path carefully."] = "لا يتجاوز DarkClean قفل الملفات، ولا ينهي البرامج، ولا يستولي على صلاحية الملفات، ولا يجبر Windows على حذف ملفاته المحمية. إذا كان ملف مستخدمًا، أغلق البرنامج بالطريقة المعتادة ثم أعد الفحص. الحذف نهائي؛ راجع المسار جيدًا.",
        ["Updates"] = "التحديثات", ["Version history, and a check for a newer build."] = "سجل الإصدارات، والتأكد إن عندك أحدث نسخة.", ["Current version"] = "الإصدار الحالي", ["Check for updates"] = "تحقق من التحديثات", ["Checking..."] = "بيدور...", ["Download update"] = "حمّل التحديث", ["Release history"] = "سجل الإصدارات",
    };

    private readonly Dictionary<string, string> _englishIds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _arabicIds = new(StringComparer.Ordinal);

    public event PropertyChangedEventHandler? PropertyChanged;
    public string Language => _language;
    public int LanguageVersion => _languageVersion;
    public bool IsArabic => _language == "ar";

    public void SetLanguage(string language)
    {
        var next = language == "ar" ? "ar" : "en";
        if (_language == next) return;
        _language = next;
        _languageVersion++;
        OnPropertyChanged(nameof(Language));
        OnPropertyChanged(nameof(LanguageVersion));
        OnPropertyChanged(nameof(IsArabic));
    }

    public string Translate(string key)
    {
        if (_language == "ar")
        {
            if (_arabicIds.TryGetValue(key, out var idText)) return idText;
            if (_arabic.TryGetValue(key, out var value)) return value;
        }
        else if (_englishIds.TryGetValue(key, out var englishText)) return englishText;
        return key;
    }

    public void AddIdTranslations(IEnumerable<KeyValuePair<string, string>> english, IEnumerable<KeyValuePair<string, string>> arabic)
    {
        _englishIds.Clear(); _arabicIds.Clear();
        foreach (var entry in english) _englishIds[entry.Key] = entry.Value;
        foreach (var entry in arabic) _arabicIds[entry.Key] = entry.Value;
        _languageVersion++;
        OnPropertyChanged(nameof(LanguageVersion));
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class TranslateExtension : MarkupExtension
{
    public string Key { get; set; } = string.Empty;
    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        // A markup extension that creates another markup extension must return
        // the inner extension's provided value, not the Binding object itself.
        // Returning the Binding directly makes WPF try to assign a Binding
        // instance to TextBlock.Text, which causes a XamlParseException at startup.
        var binding = new Binding(nameof(LocalizationManager.LanguageVersion))
        {
            Source = LocalizationManager.Instance,
            Mode = BindingMode.OneWay,
            Converter = new TranslateConverter(),
            ConverterParameter = Key,
            UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged
        };

        return binding.ProvideValue(serviceProvider);
    }
}

public sealed class TranslateConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
        LocalizationManager.Instance.Translate(parameter?.ToString() ?? string.Empty);
    public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => Binding.DoNothing;
}
