using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows.Input;
using System.Windows.Media;
using DarkClean.Helpers;
using DarkClean.Services;

namespace DarkClean.ViewModels;

public sealed class SettingsViewModel : ObservableObject, IDisposable
{
    private readonly AppSettingsService _settings;
    private string _selectedTheme;
    private string _selectedLanguage;
    private bool _runAtStartup;
    private bool _showCpuInTray;
    private bool _showRamInTray;
    private bool _showGpuInTray;
    private bool _ramHotkeyEnabled;
    private bool _showHotkeyNotification;
    private bool _combineTrayIcons;
    private bool _autoOptimizeEnabled;
    private int _autoOptimizeThresholdPercent;
    private string _trayNumberColor;
    private uint _ramHotkeyModifiers;
    private uint _ramHotkeyKey;
    private string _ramShortcutDisplay = string.Empty;
    private string _ramHotkeyStatus = string.Empty;
    private string _status = string.Empty;
    private int _statusVersion;
    private SettingSection? _selectedSection;
    private bool _suppressThemeApply;

    public SettingsViewModel(AppSettingsService settings)
    {
        _settings = settings;
        _selectedTheme = settings.Current.Theme;
        _selectedLanguage = settings.Current.Language;
        _runAtStartup = settings.Current.RunAtStartup;
        _showCpuInTray = settings.Current.ShowCpuInTray;
        _showRamInTray = settings.Current.ShowRamInTray;
        _showGpuInTray = settings.Current.ShowGpuInTray;
        _ramHotkeyEnabled = settings.Current.RamHotkeyEnabled;
        _showHotkeyNotification = settings.Current.ShowHotkeyNotification;
        _combineTrayIcons = settings.Current.CombineTrayIcons;
        _autoOptimizeEnabled = settings.Current.AutoOptimizeEnabled;
        _autoOptimizeThresholdPercent = Math.Clamp(settings.Current.AutoOptimizeThresholdPercent, 50, 95);
        _trayNumberColor = settings.Current.TrayNumberColor;
        _ramHotkeyModifiers = settings.Current.RamHotkeyModifiers;
        _ramHotkeyKey = settings.Current.RamHotkeyKey;
        _ramShortcutDisplay = FormatShortcut(_ramHotkeyModifiers, _ramHotkeyKey);
        _ramHotkeyStatus = LocalizationManager.Instance.IsArabic ? "عطّل الاختصار حتى تحفظه وتفعّله." : "Configure the shortcut, then save and enable it.";
        ThemeOptions = new ObservableCollection<SettingOption>();
        LanguageOptions = new ObservableCollection<SettingOption>();
        Sections = new ObservableCollection<SettingSection>();
        RefreshOptionLabels();
        LocalizationManager.Instance.PropertyChanged += OnLanguageChanged;
        SaveCommand = new RelayCommand(_ => Save());
        SetTrayColorCommand = new RelayCommand(parameter =>
        {
            if (parameter is string hex) TrayNumberColor = hex;
        });
        OpenWindowsStartupCommand = new RelayCommand(_ => OpenWindowsStartup());
    }

    public ObservableCollection<SettingOption> ThemeOptions { get; }
    public ObservableCollection<TrayColorOption> TrayColorOptions { get; } = new();
    public ObservableCollection<SettingSection> Sections { get; }
    public ObservableCollection<SettingOption> LanguageOptions { get; }
    public RelayCommand SaveCommand { get; }
    public RelayCommand SetTrayColorCommand { get; }
    public RelayCommand OpenWindowsStartupCommand { get; }
    public SettingSection? SelectedSection
    {
        get => _selectedSection;
        set
        {
            if (!SetProperty(ref _selectedSection, value)) return;
            OnPropertyChanged(nameof(ShowAppearance));
            OnPropertyChanged(nameof(ShowStartup));
            OnPropertyChanged(nameof(ShowTray));
            OnPropertyChanged(nameof(ShowHotkey));
            OnPropertyChanged(nameof(ShowAutoOptimize));
        }
    }

    public bool ShowAppearance => SelectedSection?.Key == "appearance";
    public bool ShowStartup => SelectedSection?.Key == "startup";
    public bool ShowTray => SelectedSection?.Key == "tray";
    public bool ShowHotkey => SelectedSection?.Key == "hotkey";
    public bool ShowAutoOptimize => SelectedSection?.Key == "auto";
    public string SelectedTheme
    {
        get => _selectedTheme;
        set
        {
            if (!SetProperty(ref _selectedTheme, value)) return;
            // Switching the theme should take effect at once, not only after Save.
            if (_suppressThemeApply || string.IsNullOrWhiteSpace(value)) return;
            _settings.SaveTheme(value);
        }
    }
    public string SelectedLanguage { get => _selectedLanguage; set => SetProperty(ref _selectedLanguage, value); }
    public bool RunAtStartup { get => _runAtStartup; set => SetProperty(ref _runAtStartup, value); }
    public bool ShowCpuInTray { get => _showCpuInTray; set => SetProperty(ref _showCpuInTray, value); }
    public bool ShowRamInTray { get => _showRamInTray; set => SetProperty(ref _showRamInTray, value); }
    public bool ShowGpuInTray { get => _showGpuInTray; set => SetProperty(ref _showGpuInTray, value); }
    public string Status { get => _status; private set => SetProperty(ref _status, value); }

    /// <summary>Shows a message, then clears it so the page does not keep a stale line on screen.</summary>
    private void ShowStatus(string message, bool autoClear = false)
    {
        Status = message;
        if (!autoClear) return;
        var version = ++_statusVersion;
        _ = Task.Delay(TimeSpan.FromSeconds(3.5)).ContinueWith(_ =>
        {
            if (version != _statusVersion) return;
            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
            {
                if (version == _statusVersion) Status = string.Empty;
            });
        }, TaskScheduler.Default);
    }
    public bool RamHotkeyEnabled { get => _ramHotkeyEnabled; set => SetProperty(ref _ramHotkeyEnabled, value); }
    public bool ShowHotkeyNotification { get => _showHotkeyNotification; set => SetProperty(ref _showHotkeyNotification, value); }
    public bool CombineTrayIcons { get => _combineTrayIcons; set => SetProperty(ref _combineTrayIcons, value); }
    public bool AutoOptimizeEnabled { get => _autoOptimizeEnabled; set => SetProperty(ref _autoOptimizeEnabled, value); }
    public int AutoOptimizeThresholdPercent
    {
        get => _autoOptimizeThresholdPercent;
        set
        {
            if (!SetProperty(ref _autoOptimizeThresholdPercent, Math.Clamp(value, 50, 95))) return;
            OnPropertyChanged(nameof(AutoOptimizeThresholdText));
        }
    }
    public string AutoOptimizeThresholdText => $"{AutoOptimizeThresholdPercent}%";

    /// <summary>When the watchdog last ran on its own, so the setting is not a black box.</summary>
    public string AutoOptimizeLastRunText
    {
        get
        {
            var last = _settings.Current.AutoOptimizeLastRunUtc;
            var isArabic = LocalizationManager.Instance.IsArabic;
            if (last is null) return isArabic ? "لسه ما اشتغلش تلقائيًا." : "Has not run automatically yet.";
            return (isArabic ? "آخر تحسين تلقائي: " : "Last automatic pass: ") + last.Value.ToLocalTime().ToString("dd MMM yyyy, HH:mm");
        }
    }
    public string TrayNumberColor
    {
        get => _trayNumberColor;
        set
        {
            // The ComboBox-style list clears its selection when a custom colour is active,
            // which would otherwise overwrite the stored value with null.
            if (string.IsNullOrWhiteSpace(value)) return;
            var normalised = value.StartsWith('#') ? value.ToUpperInvariant() : ("#" + value.ToUpperInvariant());
            if (SetProperty(ref _trayNumberColor, normalised))
            {
                OnPropertyChanged(nameof(TrayColorBrush));
                OnPropertyChanged(nameof(TrayColorPreview));
                SyncCustomColorOption();
            }
        }
    }

    /// <summary>The stored colour as a brush, used for the swatch on the custom button.</summary>
    public Brush TrayColorBrush => ToBrush(_trayNumberColor);

    /// <summary>A live sample of the three tray icons in the colour chosen so far, before saving.</summary>
    public System.Windows.Media.ImageSource? TrayColorPreview =>
        TrayMonitorService.RenderPreviewStrip(TrayMonitorService.ParseNumberColor(_trayNumberColor));
    public string RamShortcutDisplay { get => _ramShortcutDisplay; private set => SetProperty(ref _ramShortcutDisplay, value); }
    public string RamHotkeyStatus { get => _ramHotkeyStatus; private set => SetProperty(ref _ramHotkeyStatus, value); }
    public event EventHandler? HotkeySettingsSaved;
    public event EventHandler? HotkeyCaptureStarted;
    public event EventHandler? HotkeyCaptureEnded;

    public void BeginRamShortcutCapture()
    {
        RamHotkeyStatus = LocalizationManager.Instance.IsArabic
            ? "وضع تسجيل الاختصار نشط. اضغط المفاتيح المطلوبة ثم احفظ الإعدادات."
            : "Shortcut capture is active. Press the desired keys, then save settings.";
        HotkeyCaptureStarted?.Invoke(this, EventArgs.Empty);
    }

    public void EndRamShortcutCapture() => HotkeyCaptureEnded?.Invoke(this, EventArgs.Empty);

    public bool CaptureRamShortcut(ModifierKeys modifiers, Key key)
    {
        var supported = modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift);
        var modifierCount = ((supported & ModifierKeys.Control) != 0 ? 1 : 0)
            + ((supported & ModifierKeys.Alt) != 0 ? 1 : 0)
            + ((supported & ModifierKeys.Shift) != 0 ? 1 : 0);
        if (modifierCount < 2)
        {
            RamHotkeyStatus = LocalizationManager.Instance.IsArabic
                ? "استخدم مفتاحين معدّلين على الأقل، مثل Ctrl + Alt، مع حرف أو رقم."
                : "Use at least two modifiers, such as Ctrl + Alt, with a letter or number.";
            return false;
        }

        if (key is Key.None or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift
            or Key.LWin or Key.RWin or Key.Tab or Key.Escape or Key.Enter or Key.Delete or Key.Back)
        {
            RamHotkeyStatus = LocalizationManager.Instance.IsArabic ? "اختر حرفًا أو رقمًا أو مفتاح وظيفة مناسبًا." : "Choose a letter, number, or function key.";
            return false;
        }

        var virtualKey = KeyInterop.VirtualKeyFromKey(key);
        if (virtualKey <= 0)
        {
            RamHotkeyStatus = LocalizationManager.Instance.IsArabic ? "تعذر قراءة المفتاح المحدد." : "Could not read the selected key.";
            return false;
        }

        _ramHotkeyModifiers = (uint)supported;
        _ramHotkeyKey = (uint)virtualKey;
        RamShortcutDisplay = FormatShortcut(_ramHotkeyModifiers, _ramHotkeyKey);
        RamHotkeyStatus = LocalizationManager.Instance.IsArabic
            ? "تم اختيار الاختصار. اضغط «حفظ الإعدادات» لتسجيله."
            : "Shortcut selected. Press Save settings to register it.";
        return true;
    }

    /// <summary>Applies a colour picked from the custom colour dialog.</summary>
    public void SetTrayNumberColor(string hex) => TrayNumberColor = hex;

    /// <summary>Keeps a custom colour visible in the swatch list, selected like the presets.</summary>
    private void SyncCustomColorOption()
    {
        var custom = TrayColorOptions.FirstOrDefault(option => option.IsCustom);
        var isPreset = TrayColorOptions.Any(option => !option.IsCustom
            && string.Equals(option.Value, _trayNumberColor, StringComparison.OrdinalIgnoreCase));
        if (custom is not null) TrayColorOptions.Remove(custom);
        if (isPreset) return;
        TrayColorOptions.Add(new TrayColorOption(_trayNumberColor, LocalizationManager.Instance.Translate("Custom"),
            ToBrush(_trayNumberColor), ToBrush("#2EE6A8"), isCustom: true));
    }

    public void SetHotkeyRegistrationStatus(bool enabled, bool registered, int errorCode = 0)
    {
        if (!enabled)
            RamHotkeyStatus = LocalizationManager.Instance.IsArabic ? "اختصار تحرير الذاكرة غير مفعّل." : "RAM shortcut is disabled.";
        else if (registered)
            RamHotkeyStatus = LocalizationManager.Instance.IsArabic ? $"الاختصار يعمل: {RamShortcutDisplay}" : $"Shortcut is active: {RamShortcutDisplay}";
        else
            RamHotkeyStatus = LocalizationManager.Instance.IsArabic
                ? $"تعذر تسجيل الاختصار ({errorCode}). قد يكون مستخدمًا من برنامج آخر. جرّب تركيبة مختلفة."
                : $"Could not register shortcut ({errorCode}). Another app may be using it; choose a different combination.";
    }

    private static string FormatShortcut(uint modifiers, uint virtualKey)
    {
        var parts = new List<string>();
        if ((modifiers & 0x0002) != 0) parts.Add("Ctrl");
        if ((modifiers & 0x0001) != 0) parts.Add("Alt");
        if ((modifiers & 0x0004) != 0) parts.Add("Shift");
        var key = KeyInterop.KeyFromVirtualKey((int)virtualKey);
        var keyCode = (int)key;
        var keyText = keyCode >= (int)Key.D0 && keyCode <= (int)Key.D9
            ? (keyCode - (int)Key.D0).ToString()
            : keyCode >= (int)Key.NumPad0 && keyCode <= (int)Key.NumPad9
                ? "Num " + (keyCode - (int)Key.NumPad0).ToString()
                : key.ToString();
        parts.Add(keyText);
        return string.Join(" + ", parts);
    }

    private void OnLanguageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LocalizationManager.Language)) RefreshOptionLabels();
    }

    private void RefreshOptionLabels()
    {
        // Rebuilding the option lists clears the ComboBox selection, so the chosen values are
        // restored afterwards instead of leaving the boxes empty.
        var theme = string.IsNullOrWhiteSpace(SelectedTheme) ? _settings.Current.Theme : SelectedTheme;
        var language = string.IsNullOrWhiteSpace(SelectedLanguage) ? _settings.Current.Language : SelectedLanguage;

        ThemeOptions.Clear();
        ThemeOptions.Add(new SettingOption("System", LocalizationManager.Instance.Translate("Same as Windows")));
        ThemeOptions.Add(new SettingOption("Dark", LocalizationManager.Instance.Translate("Dark")));
        ThemeOptions.Add(new SettingOption("Light", LocalizationManager.Instance.Translate("Light")));
        LanguageOptions.Clear();
        LanguageOptions.Add(new SettingOption("en", LocalizationManager.Instance.Translate("English")));
        LanguageOptions.Add(new SettingOption("ar", LocalizationManager.Instance.Translate("العربية")));

        TrayColorOptions.Clear();
        TrayColorOptions.Add(new TrayColorOption("#0A1624", LocalizationManager.Instance.Translate("Dark ink"), ToBrush("#0A1624"), ToBrush("#2EE6A8")));
        TrayColorOptions.Add(new TrayColorOption("#FFFFFF", LocalizationManager.Instance.Translate("White"), ToBrush("#FFFFFF"), ToBrush("#4A96FF")));
        TrayColorOptions.Add(new TrayColorOption("#000000", LocalizationManager.Instance.Translate("Black"), ToBrush("#000000"), ToBrush("#D18B20")));
        SyncCustomColorOption();

        var sectionKey = SelectedSection?.Key ?? "appearance";
        Sections.Clear();
        Sections.Add(new SettingSection("appearance", LocalizationManager.Instance.Translate("Appearance")));
        Sections.Add(new SettingSection("startup", LocalizationManager.Instance.Translate("Startup")));
        Sections.Add(new SettingSection("tray", LocalizationManager.Instance.Translate("Tray icons")));
        Sections.Add(new SettingSection("hotkey", LocalizationManager.Instance.Translate("Shortcut")));
        Sections.Add(new SettingSection("auto", LocalizationManager.Instance.Translate("Automatic optimization")));
        SelectedSection = Sections.FirstOrDefault(section => section.Key == sectionKey) ?? Sections[0];

        _suppressThemeApply = true;
        try
        {
            SelectedTheme = theme;
            SelectedLanguage = language;
        }
        finally { _suppressThemeApply = false; }
        OnPropertyChanged(nameof(SelectedTheme));
        OnPropertyChanged(nameof(SelectedLanguage));
    }

    private void OpenWindowsStartup()
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:startupapps") { UseShellExecute = true }); }
        catch (Exception ex) { Status = (SelectedLanguage == "ar" ? "تعذر فتح إعدادات بدء التشغيل: " : "Could not open Startup Apps: ") + ex.Message; }
    }

    public void Dispose() => LocalizationManager.Instance.PropertyChanged -= OnLanguageChanged;

    /// <summary>Called when the watchdog ran, so the page shows when it last happened.</summary>
    public void NotifyAutoOptimizeRan(string? message = null)
    {
        OnPropertyChanged(nameof(AutoOptimizeLastRunText));
        if (!string.IsNullOrWhiteSpace(message)) Status = message;
    }

    private static Brush ToBrush(string hex)
    {
        try
        {
            return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        }
        catch
        {
            return new SolidColorBrush(Colors.White);
        }
    }

    private void Save()
    {
        try
        {
            _settings.Save(SelectedTheme, SelectedLanguage, RunAtStartup, ShowCpuInTray, ShowRamInTray, ShowGpuInTray,
                RamHotkeyEnabled, _ramHotkeyModifiers, _ramHotkeyKey, ShowHotkeyNotification, CombineTrayIcons, TrayNumberColor);
            _settings.SaveAutoOptimize(AutoOptimizeEnabled, AutoOptimizeThresholdPercent);
            LocalizationManager.Instance.SetLanguage(SelectedLanguage);
            ShowStatus(SelectedLanguage == "ar" ? "تم حفظ الإعدادات." : "Settings saved.", autoClear: true);
            HotkeySettingsSaved?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            ShowStatus((SelectedLanguage == "ar" ? "تعذر حفظ الإعدادات: " : "Could not save settings: ") + ex.Message);
        }
    }
}

public sealed record SettingSection(string Key, string Label);

public sealed class TrayColorOption(string value, string label, Brush numberBrush, Brush previewBackground, bool isCustom = false)
{
    public string Value { get; } = value;
    public string Label { get; } = label;
    public Brush NumberBrush { get; } = numberBrush;
    public Brush PreviewBackground { get; } = previewBackground;
    public bool IsCustom { get; } = isCustom;
}

public sealed record SettingOption(string Value, string Label)
{
    // Some custom ComboBox templates render the selected object through ToString().
    // Keep the selected value readable even when SelectionBoxItemTemplate is not applied.
    public override string ToString() => Label;
}
