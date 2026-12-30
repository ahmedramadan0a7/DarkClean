using System.Windows.Media;
using DarkClean.Helpers;
using DarkClean.Services;

namespace DarkClean.Models;

/// <summary>A packaged app that Windows allows to run in the background.</summary>
public sealed class BackgroundAppEntry : ObservableObject
{
    private bool _isEnabled;
    private Brush? _avatarBrush;
    private ImageSource? _icon;
    private bool _iconResolved;
    private readonly string _appId;

    public BackgroundAppEntry(string name, string packageFamilyName, bool isEnabled, string appId = "",
        Action<BackgroundAppEntry, bool>? onToggle = null)
    {
        Name = name;
        PackageFamilyName = packageFamilyName;
        _appId = appId;
        _isEnabled = isEnabled;
        OnToggle = onToggle;
    }

    public string Name { get; }
    /// <summary>The app's own tile icon, asked from the shell the first time the row is drawn.</summary>
    public ImageSource? Icon
    {
        get
        {
            if (_iconResolved) return _icon;
            if (!string.IsNullOrWhiteSpace(_appId))
                _icon = ShellIconService.FromShellItem(@"shell:AppsFolder\" + _appId);
            _iconResolved = true;
            return _icon;
        }
    }

    /// <summary>Built the first time the row is drawn, so it is always created on the UI thread.</summary>
    public Brush AvatarBrush => _avatarBrush ??= ShellIconService.AvatarBrush(Name);
    public string Initial => string.IsNullOrWhiteSpace(Name) ? "?" : Name.Trim()[..1].ToUpperInvariant();
    public string PackageFamilyName { get; }
    public Action<BackgroundAppEntry, bool>? OnToggle { get; }

    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (!SetProperty(ref _isEnabled, value)) return;
            OnToggle?.Invoke(this, value);
        }
    }
}
