using System.Windows.Media;
using DarkClean.Helpers;
using DarkClean.Services;

namespace DarkClean.Models;

/// <summary>Where Windows picked up a sign-in startup entry.</summary>
public enum StartupAppSource
{
    UserRegistry,
    MachineRegistry,
    MachineRegistryWow64,
    StartupFolder,
    CommonStartupFolder
}

/// <summary>One application Windows starts when the user signs in.</summary>
public sealed class StartupAppEntry : ObservableObject
{
    private bool _isEnabled;
    private readonly string? _executablePath;
    private ImageSource? _icon;
    private bool _iconResolved;
    private Brush? _avatarBrush;

    public StartupAppEntry(string name, string keyName, string command, string publisher, StartupAppSource source,
        bool isEnabled, string? executablePath = null, Action<StartupAppEntry, bool>? onToggle = null)
    {
        _executablePath = executablePath;
        Name = name;
        KeyName = keyName;
        Command = command;
        Publisher = publisher;
        Source = source;
        _isEnabled = isEnabled;
        OnToggle = onToggle;
    }

    public string Name { get; }

    /// <summary>
    /// The name Windows stores for this entry: the registry value name, or the shortcut's file name.
    /// The approval flag is written under this, never under the friendly name shown on the row.
    /// </summary>
    public string KeyName { get; }

    /// <summary>Built the first time the row is drawn, so it is always created on the UI thread.</summary>
    public ImageSource? Icon
    {
        get
        {
            if (_iconResolved) return _icon;
            _icon = ShellIconService.FromFile(_executablePath);
            _iconResolved = true;
            return _icon;
        }
    }

    /// <summary>Same rule as the icon: created on demand, never on the loading thread.</summary>
    public Brush AvatarBrush => _avatarBrush ??= ShellIconService.AvatarBrush(Name);
    public string Initial => string.IsNullOrWhiteSpace(Name) ? "?" : Name.Trim()[..1].ToUpperInvariant();
    public string Command { get; }
    public string Publisher { get; }
    public StartupAppSource Source { get; }
    public Action<StartupAppEntry, bool>? OnToggle { get; }

    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (!SetProperty(ref _isEnabled, value)) return;
            OnToggle?.Invoke(this, value);
        }
    }

    public string SourceText => LocalizationManager.Instance.Translate(Source switch
    {
        StartupAppSource.UserRegistry => "Current user",
        StartupAppSource.MachineRegistry => "All users",
        StartupAppSource.MachineRegistryWow64 => "All users (32-bit)",
        _ => "Startup folder"
    });
}
