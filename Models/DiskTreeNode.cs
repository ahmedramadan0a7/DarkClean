using System.Collections.ObjectModel;
using System.Windows;
using DarkClean.Helpers;

namespace DarkClean.Models;

/// <summary>
/// One row in the disk space tree. Children are built during the scan and only materialised
/// in the observable collection when the row is expanded, so large drives stay responsive.
/// </summary>
public sealed class DiskTreeNode : ObservableObject
{
    private readonly List<DiskTreeNode> _children = new();
    private bool _isExpanded;
    private bool _isLoaded;

    public string Name { get; init; } = string.Empty;
    public string FullPath { get; init; } = string.Empty;
    public bool IsFolder { get; init; }
    public long SizeBytes { get; set; }
    public int FileCount { get; set; }
    public int FolderCount { get; set; }
    public DateTime LastModified { get; set; }
    public double ShareOfParent { get; set; }

    public string SizeText => Ltr(HistoryEntry.FormatBytes(SizeBytes));
    public string AllocatedText => Ltr(HistoryEntry.FormatBytes(SizeBytes));
    public string FilesText => IsFolder ? Ltr(FileCount.ToString("N0")) : "-";
    public string FoldersText => IsFolder ? Ltr(FolderCount.ToString("N0")) : "-";
    public string ShareText => ShareOfParent > 0 ? Ltr(ShareOfParent.ToString("0.0") + "%") : "-";
    public string ModifiedText => LastModified == default ? "-" : Ltr(LastModified.ToString("dd/MM/yyyy"));

    /// <summary>Keeps a number run left-to-right inside right-to-left text.</summary>
    private static string Ltr(string value) => "\u2066" + value + "\u2069";

    public ObservableCollection<DiskTreeNode> Children { get; } = new();

    private int _level;
    public int Level
    {
        get => _level;
        set
        {
            if (!SetProperty(ref _level, value)) return;
            OnPropertyChanged(nameof(Indent));
        }
    }

    /// <summary>Left indent for the flattened tree row, one step per depth level.</summary>
    public Thickness Indent => new(Level * 14, 0, 0, 0);

    public string ExpanderGlyph => !HasChildren ? string.Empty : IsExpanded ? "▾" : "▸";

    public bool HasChildren => _children.Count > 0;

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (!SetProperty(ref _isExpanded, value)) return;
            if (value) EnsureLoaded();
            OnPropertyChanged(nameof(ExpanderGlyph));
        }
    }

    public void AddChild(DiskTreeNode child) => _children.Add(child);

    public void SortChildren()
    {
        _children.Sort((a, b) =>
        {
            if (a.IsFolder != b.IsFolder) return a.IsFolder ? -1 : 1;
            return b.SizeBytes.CompareTo(a.SizeBytes);
        });
    }

    public void EnsureLoaded()
    {
        if (_isLoaded) return;
        _isLoaded = true;
        SortChildren();
        foreach (var child in _children)
        {
            if (child.SizeBytes > 0 && SizeBytes > 0) child.ShareOfParent = child.SizeBytes * 100d / SizeBytes;
            Children.Add(child);
        }
    }

    public void LoadRoot()
    {
        ShareOfParent = 100d;
        SortChildren();
        foreach (var child in _children)
        {
            if (child.SizeBytes > 0 && SizeBytes > 0) child.ShareOfParent = child.SizeBytes * 100d / SizeBytes;
            Children.Add(child);
        }
        _isLoaded = true;
    }
}
