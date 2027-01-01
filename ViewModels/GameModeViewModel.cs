using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using DarkClean.Helpers;
using DarkClean.Models;
using DarkClean.Services;

namespace DarkClean.ViewModels;

public sealed class GameModeViewModel : ObservableObject, IDisposable
{
    private readonly GameModeService _service;
    private readonly DialogService _dialogs;
    private readonly AppSettingsService _settings;
    private readonly SynchronizationContext? _uiContext;
    private bool _isWorking;
    private bool _isActive;
    private bool _useHighPriority;
    private bool _switchToHighPerformancePlan = true;
    private bool _trimBackgroundMemory;
    private bool _suspendBackgroundApps;
    private GameModeItemViewModel? _selectedGame;
    private string _status = LocalizationManager.Instance.IsArabic
        ? "اختر اللعبة وحدد ما تريد تحسينه قبل بدء وضع اللعب."
        : "Select a game and choose which optimizations to apply.";

    public GameModeViewModel(GameModeService service, DialogService dialogs, AppSettingsService settings)
    {
        _service = service;
        _dialogs = dialogs;
        _settings = settings;
        _uiContext = SynchronizationContext.Current;
        _service.SessionEnded += OnSessionEnded;
        Games = new ObservableCollection<GameModeItemViewModel>();
        BackgroundApps = new ObservableCollection<GameModeItemViewModel>();
        RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => !IsWorking && !IsActive);
        StartCommand = new AsyncRelayCommand(StartAsync, () => !IsWorking && !IsActive && SelectedGame is { IsAvailable: true });
        StopCommand = new RelayCommand(_ => Stop(), _ => IsActive && !IsWorking);
        AddGameCommand = new RelayCommand(_ => AddGame(), _ => !IsWorking && !IsActive);
        RemoveGameCommand = new RelayCommand(_ => RemoveGame(), _ => !IsWorking && !IsActive && SelectedGame is { IsManual: true });
        OpenWindowsSettingsCommand = new RelayCommand(_ => OpenWindowsSettings());
        OpenGraphicsSettingsCommand = new RelayCommand(_ => OpenGraphicsSettings());
        _ = RefreshAsync();
    }

    public ObservableCollection<GameModeItemViewModel> Games { get; }
    public ObservableCollection<GameModeItemViewModel> BackgroundApps { get; }

    public GameModeItemViewModel? SelectedGame
    {
        get => _selectedGame;
        set
        {
            if (!SetProperty(ref _selectedGame, value)) return;
            foreach (var app in BackgroundApps) app.IsSelectedGame = value is not null && app.ProcessId == value.ProcessId;
            StartCommand.RaiseCanExecuteChanged();
            RemoveGameCommand.RaiseCanExecuteChanged();
            if (value is { IsAvailable: false })
                Status = LocalizationManager.Instance.IsArabic
                    ? "اللعبة دي مش شغالة دلوقتي. شغّلها الأول واضغط «تحديث قائمة التطبيقات»."
                    : "That game is not running right now. Start it, then refresh the apps list.";
        }
    }

    public string Status { get => _status; private set => SetProperty(ref _status, value); }
    public bool IsWorking { get => _isWorking; private set { if (SetProperty(ref _isWorking, value)) UpdateCommands(); } }
    public bool IsActive { get => _isActive; private set { if (SetProperty(ref _isActive, value)) { OnPropertyChanged(nameof(StateText)); UpdateCommands(); } } }
    public bool UseHighPriority { get => _useHighPriority; set => SetProperty(ref _useHighPriority, value); }
    public bool SwitchToHighPerformancePlan { get => _switchToHighPerformancePlan; set => SetProperty(ref _switchToHighPerformancePlan, value); }
    public bool TrimBackgroundMemory { get => _trimBackgroundMemory; set => SetProperty(ref _trimBackgroundMemory, value); }
    public bool SuspendBackgroundApps { get => _suspendBackgroundApps; set => SetProperty(ref _suspendBackgroundApps, value); }
    public string StateText => LocalizationManager.Instance.Translate(IsActive ? "Game focus mode is active" : "Game focus mode is off");

    public AsyncRelayCommand RefreshCommand { get; }
    public AsyncRelayCommand StartCommand { get; }
    public RelayCommand StopCommand { get; }
    public RelayCommand OpenWindowsSettingsCommand { get; }
    public RelayCommand OpenGraphicsSettingsCommand { get; }
    public RelayCommand AddGameCommand { get; }
    public RelayCommand RemoveGameCommand { get; }

    public async Task RefreshAsync()
    {
        if (IsWorking || IsActive) return;
        IsWorking = true;
        try
        {
            var rows = await _service.GetVisibleThirdPartyAppsAsync();

            // Hand-added games are merged with the detected ones, so a game installed outside every
            // known library folder still has a place in the list.
            var manual = _settings.Current.ManualGames
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var manualSet = new HashSet<string>(manual, StringComparer.OrdinalIgnoreCase);
            var covered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            Games.Clear();
            BackgroundApps.Clear();
            foreach (var process in rows)
            {
                var isManual = manualSet.Contains(process.ExecutablePath);
                if (isManual) covered.Add(process.ExecutablePath);
                Games.Add(new GameModeItemViewModel(process, isManual));
                BackgroundApps.Add(new GameModeItemViewModel(process, isManual));
            }

            // A hand-added game keeps its row even when it is not running or its file was moved,
            // so it can be seen and removed instead of silently disappearing.
            foreach (var path in manual)
            {
                if (covered.Contains(path)) continue;
                var name = Path.GetFileNameWithoutExtension(path);
                Games.Add(new GameModeItemViewModel(new ProcessInfo
                {
                    ProcessId = 0,
                    Name = string.IsNullOrWhiteSpace(name) ? path : name,
                    ExecutablePath = path,
                    Classification = ProcessClassification.ThirdParty
                }, isManual: true, isAvailable: false));
            }
            SelectedGame = null;
            Status = LocalizationManager.Instance.IsArabic
                ? $"تم العثور على {Games.Count:N0} تطبيقًا خارجيًا. الألعاب المثبتة في مكتبات Steam وEpic وغيرها بتظهر حتى لو ملهاش نافذة ظاهرة. ولو اللعبة شغالة بصلاحية مسؤول، شغّل DarkClean كمسؤول عشان تظهر في القائمة. تم استبعاد خدمات النظام والعمليات غير المعروفة وبرامج الحماية المعروفة."
                : $"Found {Games.Count:N0} third-party apps. Games installed in Steam, Epic and similar libraries are listed even without a visible window. If a game runs as administrator, start DarkClean as administrator so it can appear here. Windows services, unknown processes and recognized security products are excluded.";
        }
        catch (Exception ex)
        {
            Status = (LocalizationManager.Instance.IsArabic ? "تعذر تحديث قائمة التطبيقات: " : "Could not refresh apps: ") + ex.Message;
        }
        finally { IsWorking = false; }
    }

    private async Task StartAsync()
    {
        if (SelectedGame is null) return;
        var isArabic = LocalizationManager.Instance.IsArabic;
        var close = BackgroundApps.Where(x => x.IsSelected && x.ProcessId != SelectedGame.ProcessId).ToArray();
        var lower = BackgroundApps.Where(x => x.IsLowerPrioritySelected && x.ProcessId != SelectedGame.ProcessId && !x.IsSelected).ToArray();
        var text = isArabic
            ? "سيحفظ DarkClean خطة الطاقة وأولويات العمليات قبل التغيير. سترتفع أولوية اللعبة إلى أعلى من العادي أو عالية حسب اختيارك، ويمكن خفض أولوية التطبيقات التي تحددها. يمكن إرسال طلب إغلاق عادي للتطبيقات المحددة في عمود الإغلاق. يمكن أيضًا تقليل الجزء المقيم في الذاكرة للتطبيقات المختارة، أو تجميدها تمامًا أثناء اللعب (وترجع تلقائيًا عند إيقاف وضع اللعب). سيوقف DarkClean تسجيل Game Bar ويرفع دقة مؤقت النظام أثناء الجلسة، ويُعاد كل شيء عند الإيقاف. لن يتم إيقاف خدمات Windows أو برامج الحماية. ستُستعاد خطة الطاقة والأولويات عند إغلاق اللعبة أو إيقاف وضع اللعب. هل تريد المتابعة؟"
            : "DarkClean will save the current power plan and process priorities before changing them. The game will be set to Above Normal or High priority. Selected background apps can be lowered to Below Normal, optionally have their working sets trimmed, be frozen completely for the session (they resume automatically), and/or receive a normal close request. Game Bar capture is switched off and the system timer resolution is raised for the session; everything is restored when it stops. Windows services and security products are never stopped. Previous priorities and the power plan are restored when the game exits or you stop Game Mode. Continue?";
        if (!_dialogs.Confirm(isArabic ? "بدء وضع اللعب" : "Start Game Mode", text)) return;

        IsWorking = true;
        try
        {
            var result = await _service.StartAsync(
                SelectedGame.ProcessId,
                close.Select(x => x.ProcessId),
                lower.Select(x => x.ProcessId),
                UseHighPriority,
                SwitchToHighPerformancePlan,
                TrimBackgroundMemory,
                SuspendBackgroundApps);
            IsActive = result.Success;
            Status = result.Success
                ? (isArabic ? BuildArabicResult(result) : result.Message)
                : (isArabic ? TranslateServiceError(result.Message) : result.Message);
        }
        catch (Exception ex)
        {
            Status = (isArabic ? "تعذر بدء وضع اللعب: " : "Could not start Game Mode: ") + ex.Message;
        }
        finally { IsWorking = false; }
    }

    private static string BuildArabicResult(GameModeStartResult result)
    {
        var priorityText = result.EffectiveGamePriority switch
        {
            "High" => "عالية",
            "AboveNormal" => "أعلى من العادي",
            "Normal" => "عادية (لم يتم تغييرها)",
            "BelowNormal" => "أقل من العادي (لم يتم تغييرها)",
            "RealTime" => "الوقت الحقيقي (لم يتم تغييره)",
            _ => "كما كانت قبل وضع اللعب"
        };
        var text = $"بدأ وضع اللعب. أولوية اللعبة: {priorityText}. تم خفض أولوية {result.BackgroundPrioritiesLowered} تطبيقًا، وإرسال طلب إغلاق عادي إلى {result.CloseRequests} تطبيقًا.";
        if (result.MemoryTrimmed > 0) text += $" تمت محاولة تقليل الذاكرة المقيمة لعدد {result.MemoryTrimmed} تطبيقات.";
        if (result.Suspended > 0) text += $" تم تجميد {result.Suspended} تطبيقًا مؤقتًا، وسيتم استئنافها عند إيقاف وضع اللعب.";
        text += " تم إيقاف تسجيل Game Bar ورفع دقة المؤقت أثناء الجلسة، وسيُعاد كل شيء كما كان.";
        if (result.PowerPlanActivated) text += " تم تفعيل خطة الطاقة عالية الأداء.";
        else if (result.PowerPlanWarning) text += " لم يتم تغيير خطة الطاقة؛ استمر Windows على خطته الحالية.";
        text += " ستُستعاد الإعدادات السابقة عند إغلاق اللعبة أو إيقاف وضع اللعب.";
        return text;
    }

    private void Stop()
    {
        _service.Stop();
        IsActive = false;
        Status = LocalizationManager.Instance.IsArabic
            ? "تم إيقاف وضع اللعب ومحاولة استعادة الأولويات وخطة الطاقة السابقة."
            : "Game Mode stopped. Previous process priorities and power plan were restored when possible.";
    }

    private void OnSessionEnded(string message)
    {
        void UpdateUi()
        {
            IsActive = false;
            Status = LocalizationManager.Instance.IsArabic
                ? "انتهت اللعبة. تمت استعادة الأولويات وخطة الطاقة السابقة متى أمكن."
                : message;
        }
        if (_uiContext is not null) _uiContext.Post(_ => UpdateUi(), null);
        else Application.Current?.Dispatcher.BeginInvoke((Action)UpdateUi);
    }

    /// <summary>Lets the user point at a game executable the automatic detection cannot find.</summary>
    private void AddGame()
    {
        var isArabic = LocalizationManager.Instance.IsArabic;
        try
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = isArabic ? "اختار ملف اللعبة" : "Choose the game executable",
                Filter = isArabic ? "ملفات التشغيل (*.exe)|*.exe" : "Applications (*.exe)|*.exe",
                CheckFileExists = true,
                Multiselect = false
            };
            if (dialog.ShowDialog() != true) return;
            _settings.AddManualGame(dialog.FileName);
            _ = RefreshAsync();
        }
        catch (Exception ex)
        {
            Status = (isArabic ? "تعذر إضافة اللعبة: " : "Could not add the game: ") + ex.Message;
        }
    }

    private void RemoveGame()
    {
        if (SelectedGame is not { IsManual: true } selected) return;
        _settings.RemoveManualGame(selected.ExecutablePath);
        _ = RefreshAsync();
    }

    private void OpenWindowsSettings()
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:gaming-gamemode") { UseShellExecute = true }); }
        catch (Exception ex) { Status = (LocalizationManager.Instance.IsArabic ? "تعذر فتح إعدادات وضع اللعب في Windows: " : "Could not open Windows Game Mode settings: ") + ex.Message; }
    }

    private void OpenGraphicsSettings()
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:display-advancedgraphics") { UseShellExecute = true }); }
        catch (Exception ex) { Status = (LocalizationManager.Instance.IsArabic ? "تعذر فتح إعدادات الرسومات: " : "Could not open graphics settings: ") + ex.Message; }
    }

    private static string TranslateServiceError(string message)
    {
        if (message.Contains("no longer verified", StringComparison.OrdinalIgnoreCase)) return "تعذر التحقق من اللعبة المحددة. حدّث القائمة واختر اللعبة مرة أخرى.";
        if (message.Contains("identity changed", StringComparison.OrdinalIgnoreCase)) return "تغيرت هوية ملف تشغيل اللعبة. لم يتم تطبيق أي تغييرات.";
        if (message.Contains("visible window", StringComparison.OrdinalIgnoreCase)) return "لم تعد للعبة نافذة ظاهرة. افتح اللعبة ثم حدّث القائمة.";
        if (message.Contains("already active", StringComparison.OrdinalIgnoreCase)) return "وضع اللعب مفعّل بالفعل.";
        return "تعذر تفعيل وضع اللعب: " + message;
    }

    public void NotifyLocalizationChanged()
    {
        OnPropertyChanged(nameof(StateText));
        foreach (var item in Games) item.NotifyLocalizationChanged();
        foreach (var item in BackgroundApps) item.NotifyLocalizationChanged();
        if (!IsWorking && !IsActive)
            Status = LocalizationManager.Instance.IsArabic
                ? "اختر اللعبة وحدد التطبيقات التي تريد خفض أولويتها أو إغلاقها اختياريًا."
                : "Select a game and choose optional apps to lower or close.";
    }

    public void Dispose()
    {
        _service.SessionEnded -= OnSessionEnded;
        _service.Dispose();
        IsActive = false;
    }

    private void UpdateCommands()
    {
        RefreshCommand.RaiseCanExecuteChanged();
        StartCommand.RaiseCanExecuteChanged();
        StopCommand.RaiseCanExecuteChanged();
        AddGameCommand.RaiseCanExecuteChanged();
        RemoveGameCommand.RaiseCanExecuteChanged();
    }
}
