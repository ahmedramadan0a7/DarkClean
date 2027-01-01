using System.Windows;
using DarkClean.Helpers;
using DarkClean.Services;

namespace DarkClean.ViewModels;

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private object _currentPage;
    private string _currentPageTitle = "Dashboard";
    private FlowDirection _currentFlowDirection = FlowDirection.LeftToRight;
    private readonly ProcessMonitorService _processService;
    private readonly AppSettingsService _appSettings;

    public MainViewModel()
    {
        _appSettings = new AppSettingsService();
        _appSettings.ApplyPreferences();
        // Keep the interface in step when Windows switches between light and dark mode.
        ThemeService.StartWatching();
        LocalizationManager.Instance.SetLanguage(_appSettings.Current.Language);
        LocalizationManager.Instance.AddIdTranslations(LegacyTranslations.English, LegacyTranslations.Arabic);
        LocalizationManager.Instance.PropertyChanged += OnLanguageChanged;

        var gpu = new GpuDiscoveryService();
        var cleanup = new CleanupService(gpu);
        var history = new HistoryService();
        var dialogs = new DialogService();
        _processService = new ProcessMonitorService();
        var systemInfo = new SystemInfoService(gpu);
        var memoryStatus = new MemoryStatusService();
        var networkMonitor = new NetworkMonitorService(_processService);
        var pingDiagnostics = new PingDiagnosticService();

        Dashboard = new DashboardViewModel(cleanup, _processService, systemInfo, history);
        MemoryOptimizer = new MemoryOptimizerViewModel(_processService, memoryStatus, dialogs, new StandbyListService());
        Cleaner = new CleanerViewModel(cleanup, history, dialogs, Dashboard.RefreshAsync);
        Processes = new ProcessesViewModel(_processService, dialogs);
        History = new HistoryViewModel(history, dialogs);
        Network = new NetworkViewModel(networkMonitor, pingDiagnostics, dialogs);
        Privacy = new PrivacyViewModel(new PrivacyActivityService());
        GameMode = new GameModeViewModel(new GameModeService(_processService), dialogs, _appSettings);
        FileRemoval = new FileRemovalViewModel(new SafeFileRemovalService(), dialogs);
        Settings = new SettingsViewModel(_appSettings);
        DiskAnalyzer = new DiskAnalyzerViewModel();
        StartupApps = new StartupAppsViewModel(new StartupAppsService());
        BackgroundApps = new BackgroundAppsViewModel(new BackgroundAppsService());
        Services = new ServicesViewModel(new WindowsServicesService());
        Profile = new ProfileViewModel();
        Updates = new UpdatesViewModel(_appSettings);
        _currentPage = Dashboard;
        UpdateLanguageProperties();

        NavigateDashboardCommand = new RelayCommand(_ => ShowPage(Dashboard, "Dashboard"));
        NavigateCleanerCommand = new RelayCommand(_ => ShowPage(Cleaner, "System Cleaner"));
        NavigateProcessesCommand = new RelayCommand(_ => ShowPage(Processes, "Running Processes"));
        NavigateMemoryOptimizerCommand = new RelayCommand(_ => ShowPage(MemoryOptimizer, "Memory Optimizer"));
        NavigateHistoryCommand = new RelayCommand(_ => ShowPage(History, "Cleaning History"));
        NavigateNetworkCommand = new RelayCommand(_ => ShowPage(Network, "Network Monitor"));
        NavigatePrivacyCommand = new RelayCommand(_ => ShowPage(Privacy, "Privacy"));
        NavigateGameModeCommand = new RelayCommand(_ => ShowPage(GameMode, "Game Mode"));
        NavigateFileRemovalCommand = new RelayCommand(_ => ShowPage(FileRemoval, "File Removal"));
        NavigateDiskAnalyzerCommand = new RelayCommand(_ => ShowPage(DiskAnalyzer, "Disk Analyzer"));
        NavigateStartupAppsCommand = new RelayCommand(_ => ShowPage(StartupApps, "Startup apps"));
        NavigateBackgroundAppsCommand = new RelayCommand(_ => ShowPage(BackgroundApps, "Background apps"));
        NavigateServicesCommand = new RelayCommand(_ => ShowPage(Services, "Services"));
        NavigateSettingsCommand = new RelayCommand(_ => ShowPage(Settings, "Settings"));
        NavigateProfileCommand = new RelayCommand(_ => ShowPage(Profile, "My profile"));
        NavigateUpdatesCommand = new RelayCommand(_ => ShowPage(Updates, "Updates"));
        // Watches RAM usage in the background, independently of the page on screen, so the
        // automatic pass also works while DarkClean sits in the notification area.
        AutoOptimize = new AutoMemoryOptimizer(memoryStatus, _appSettings,
            () => MemoryOptimizer.RunAutomaticPassAsync(),
            () => GameMode.IsActive,
            System.Windows.Threading.Dispatcher.CurrentDispatcher);
        AutoOptimize.PassCompleted += message => Settings.NotifyAutoOptimizeRan(message);
        AutoOptimize.Start();

        _ = Updates.CheckOnStartupAsync();
        Dashboard.StartLiveRefresh();
        _ = Dashboard.RefreshAsync();
    }

    public DashboardViewModel Dashboard { get; }
    public CleanerViewModel Cleaner { get; }
    public ProcessesViewModel Processes { get; }
    public MemoryOptimizerViewModel MemoryOptimizer { get; }
    public HistoryViewModel History { get; }
    public NetworkViewModel Network { get; }
    public PrivacyViewModel Privacy { get; }
    public GameModeViewModel GameMode { get; }
    public FileRemovalViewModel FileRemoval { get; }
    public SettingsViewModel Settings { get; }
    public DiskAnalyzerViewModel DiskAnalyzer { get; }
    public StartupAppsViewModel StartupApps { get; }
    public BackgroundAppsViewModel BackgroundApps { get; }
    public ServicesViewModel Services { get; }
    public ProfileViewModel Profile { get; }
    public UpdatesViewModel Updates { get; }
    public AutoMemoryOptimizer AutoOptimize { get; }
    public AppPreferences Preferences => _appSettings.Current;
    public object CurrentPage { get => _currentPage; private set => SetProperty(ref _currentPage, value); }
    public string CurrentPageTitle { get => _currentPageTitle; private set => SetProperty(ref _currentPageTitle, value); }
    public FlowDirection CurrentFlowDirection { get => _currentFlowDirection; private set => SetProperty(ref _currentFlowDirection, value); }

    /// <summary>The version badge beside the page title, taken from the build itself.</summary>
    public string VersionBadgeText =>
        (LocalizationManager.Instance.IsArabic ? "الإصدار " : "VERSION ") + UpdateService.CurrentVersionText;

    public RelayCommand NavigateDashboardCommand { get; }
    public RelayCommand NavigateCleanerCommand { get; }
    public RelayCommand NavigateProcessesCommand { get; }
    public RelayCommand NavigateMemoryOptimizerCommand { get; }
    public RelayCommand NavigateHistoryCommand { get; }
    public RelayCommand NavigateNetworkCommand { get; }
    public RelayCommand NavigatePrivacyCommand { get; }
    public RelayCommand NavigateGameModeCommand { get; }
    public RelayCommand NavigateFileRemovalCommand { get; }
    public RelayCommand NavigateDiskAnalyzerCommand { get; }
    public RelayCommand NavigateStartupAppsCommand { get; }
    public RelayCommand NavigateBackgroundAppsCommand { get; }
    public RelayCommand NavigateServicesCommand { get; }
    public RelayCommand NavigateSettingsCommand { get; }
    public RelayCommand NavigateProfileCommand { get; }
    public RelayCommand NavigateUpdatesCommand { get; }

    /// <summary>Stops every live timer while the window sits in the notification area.</summary>
    public void PauseLiveRefresh()
    {
        Dashboard.StopLiveRefresh();
        Processes.StopLiveRefresh();
        Privacy.StopLiveRefresh();
        MemoryOptimizer.StopLiveRefresh();
        Network.StopLiveRefresh();
    }

    /// <summary>Restarts only the timer that belongs to the page currently on screen.</summary>
    public void ResumeLiveRefresh()
    {
        if (CurrentPage == Dashboard) Dashboard.StartLiveRefresh();
        else if (CurrentPage == Processes) Processes.StartLiveRefresh();
        else if (CurrentPage == Privacy) Privacy.StartLiveRefresh();
        else if (CurrentPage == MemoryOptimizer) MemoryOptimizer.StartLiveRefresh();
        else if (CurrentPage == Network) Network.StartLiveRefresh();
    }

    private void ShowPage(object page, string title)
    {
        // Only the page on screen keeps a refresh timer running.
        if (_currentPage == Network && page != Network) Network.StopLiveRefresh();
        if (_currentPage == Dashboard && page != Dashboard) Dashboard.StopLiveRefresh();
        if (_currentPage == Processes && page != Processes) Processes.StopLiveRefresh();
        if (_currentPage == Privacy && page != Privacy) Privacy.StopLiveRefresh();
        if (_currentPage == MemoryOptimizer && page != MemoryOptimizer) MemoryOptimizer.StopLiveRefresh();
        CurrentPage = page;
        CurrentPageTitle = LocalizationManager.Instance.Translate(title);
        if (page == Dashboard) { Dashboard.StartLiveRefresh(); _ = Dashboard.RefreshAsync(); }
        if (page == Processes) Processes.StartLiveRefresh();
        if (page == MemoryOptimizer) { MemoryOptimizer.StartLiveRefresh(); _ = MemoryOptimizer.RefreshAsync(); }
        if (page == History) _ = History.LoadAsync();
        if (page == Network) Network.StartLiveRefresh();
        if (page == Privacy) { Privacy.StartLiveRefresh(); _ = Privacy.RefreshAsync(); }
        if (page == Services) _ = Services.RefreshAsync();
        if (page == GameMode) _ = GameMode.RefreshAsync();
        if (page == DiskAnalyzer) DiskAnalyzer.RefreshRoots();
        if (page == StartupApps) _ = StartupApps.RefreshAsync();
        if (page == BackgroundApps) _ = BackgroundApps.RefreshAsync();
        if (page == Updates) _ = Updates.CheckOnStartupAsync();
    }

    private void OnLanguageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LocalizationManager.LanguageVersion))
        {
            UpdateLanguageProperties();
            Dashboard.NotifyLocalizationChanged();
            FileRemoval.NotifyLocalizationChanged();
            foreach (var category in Cleaner.Categories) category.NotifyLocalizationChanged();
            Cleaner.NotifyLocalizationChanged();
            Processes.NotifyLocalizationChanged();
            MemoryOptimizer.NotifyLocalizationChanged();
            Network.NotifyLocalizationChanged();
            Privacy.NotifyLocalizationChanged();
            GameMode.NotifyLocalizationChanged();
            History.NotifyLocalizationChanged();
            DiskAnalyzer.NotifyLocalizationChanged();
            StartupApps.NotifyLocalizationChanged();
            BackgroundApps.NotifyLocalizationChanged();
            Services.NotifyLocalizationChanged();
            Updates.NotifyLocalizationChanged();
            Profile.NotifyLocalizationChanged();
            OnPropertyChanged(nameof(VersionBadgeText));
        }
    }

    private void UpdateLanguageProperties()
    {
        CurrentFlowDirection = LocalizationManager.Instance.IsArabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        CurrentPageTitle = LocalizationManager.Instance.Translate(CurrentPage switch
        {
            var page when page == Dashboard => "Dashboard",
            var page when page == Cleaner => "System Cleaner",
            var page when page == Processes => "Running Processes",
            var page when page == MemoryOptimizer => "Memory Optimizer",
            var page when page == History => "Cleaning History",
            var page when page == Network => "Network Monitor",
            var page when page == Privacy => "Privacy",
            var page when page == GameMode => "Game Mode",
            var page when page == FileRemoval => "File Removal",
            var page when page == DiskAnalyzer => "Disk Analyzer",
            var page when page == StartupApps => "Startup apps",
            var page when page == BackgroundApps => "Background apps",
            var page when page == Profile => "My profile",
            var page when page == Updates => "Updates",
            _ => "Settings"
        });
    }

    public void Dispose()
    {
        LocalizationManager.Instance.PropertyChanged -= OnLanguageChanged;
        Dashboard.Dispose();
        Processes.Dispose();
        MemoryOptimizer.Dispose();
        Network.Dispose();
        GameMode.Dispose();
        Privacy.Dispose();
        DiskAnalyzer.Dispose();
        AutoOptimize.Dispose();
        Settings.Dispose();
    }
}
