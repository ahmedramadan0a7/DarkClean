using System.Windows.Media;
using DarkClean.Helpers;
using DarkClean.Services;

namespace DarkClean.Models;

/// <summary>How much a service can be switched off without losing something.</summary>
public enum ServiceRisk
{
    /// <summary>Nothing most people use depends on it.</summary>
    Safe,

    /// <summary>Fine to switch off only when the matching feature is not used.</summary>
    Conditional
}

/// <summary>The localised words a service row needs, so the row itself stays language-agnostic.</summary>
public sealed record ServiceTexts(string What, string Impact, string Running, string Stopped, string PendingStop,
    string Start, string Stop);

/// <summary>One Windows service on the page, with the explanation shown when the mouse rests on it.</summary>
public sealed class ServiceEntry : ObservableObject
{
    private static readonly Brush[] Palette =
    {
        Frozen("#2E6BE6"), Frozen("#1F9D74"), Frozen("#B4622A"), Frozen("#7A4FD1"),
        Frozen("#0F8AA8"), Frozen("#A8433F"), Frozen("#4B5A6B"), Frozen("#8A6A1F")
    };

    private readonly Action<ServiceEntry, bool> _onToggle;
    private bool _isEnabled;
    private bool _isRunning;
    private bool _canStop;
    private bool _reverting;

    public ServiceEntry(string key, string title, string summary, string impact, ServiceRisk risk,
        bool isEnabled, bool isRunning, bool canStop, ServiceTexts texts, Action<ServiceEntry, bool> onToggle)
    {
        Key = key;
        Title = title;
        Summary = summary;
        Impact = impact;
        Risk = risk;
        Texts = texts;
        _isEnabled = isEnabled;
        _isRunning = isRunning;
        _canStop = canStop;
        _onToggle = onToggle;
        AvatarBrush = Palette[(key.GetHashCode() & 0x7FFFFFFF) % Palette.Length];
        RunCommand = new RelayCommand(_ => RunToggle?.Invoke(this));
    }

    public string Key { get; }
    public string Title { get; }
    public string Summary { get; }
    public string Impact { get; }
    public ServiceRisk Risk { get; }
    public ServiceTexts Texts { get; }
    public string WhatLabel => Texts.What;
    public string ImpactLabel => Texts.Impact;
    public string RunningText => Texts.Running;
    public string StoppedText => Texts.Stopped;
    public string StartAction => Texts.Start;
    public string StopAction => Texts.Stop;
    public RelayCommand RunCommand { get; }

    /// <summary>Set by the page; runs the service now without touching its start mode.</summary>
    public Action<ServiceEntry>? RunToggle { get; set; }

    public string RunActionLabel => IsRunning ? StopAction : StartAction;

    /// <summary>False for the Windows services that refuse to stop while they are running.</summary>
    public bool CanStop
    {
        get => _canStop;
        set
        {
            if (_canStop == value) return;
            _canStop = value;
            OnPropertyChanged();
            RunCommand.RaiseCanExecuteChanged();
        }
    }
    public Brush AvatarBrush { get; }
    public string Initial => string.IsNullOrWhiteSpace(Title) ? "?" : Title.Trim()[..1].ToUpperInvariant();
    /// <summary>Running but already switched off for the next start: it stops when Windows restarts.</summary>
    public bool IsPendingStop => IsRunning && !IsEnabled;

    public string StateText => IsRunning ? (IsEnabled ? RunningText : Texts.PendingStop) : StoppedText;

    /// <summary>On means the service keeps its normal start mode; off writes the Disabled start mode.</summary>
    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (_isEnabled == value) return;
            _isEnabled = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StateText));
            OnPropertyChanged(nameof(IsPendingStop));
            if (_reverting) return;
            _onToggle(this, value);
        }
    }

    public bool IsRunning
    {
        get => _isRunning;
        set
        {
            if (!SetProperty(ref _isRunning, value)) return;
            OnPropertyChanged(nameof(StateText));
            OnPropertyChanged(nameof(RunActionLabel));
            RunCommand.RaiseCanExecuteChanged();
        }
    }

    /// <summary>Puts the switch back where it was when the change could not be applied.</summary>
    public void Revert(bool enabled)
    {
        _reverting = true;
        try
        {
            IsEnabled = enabled;
        }
        finally
        {
            _reverting = false;
        }
    }

    private static Brush Frozen(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}
