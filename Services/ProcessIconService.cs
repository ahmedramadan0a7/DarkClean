using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DarkClean.Services;

/// <summary>Extracts the associated large (32px) application icon without launching the executable.</summary>
public static class ProcessIconService
{
    private const uint ShgfiIcon = 0x000000100;
    private const uint ShgfiLargeIcon = 0x000000000;
    private const uint ShgfiUseFileAttributes = 0x000000010;
    private const uint FileAttributeNormal = 0x00000080;
    private static ImageSource? _fallbackIcon;
    private static readonly ConcurrentDictionary<string, ImageSource> Cache = new(StringComparer.OrdinalIgnoreCase);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShellFileInfo
    {
        public IntPtr IconHandle;
        public int IconIndex;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string? DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string? TypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string path, uint fileAttributes, ref ShellFileInfo info,
        uint fileInfoSize, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr handle);

    public static ImageSource GetDefaultIcon()
    {
        if (_fallbackIcon is not null) return _fallbackIcon;
        ShellFileInfo info = new();
        try
        {
            _ = SHGetFileInfo(".exe", FileAttributeNormal, ref info,
                (uint)Marshal.SizeOf<ShellFileInfo>(), ShgfiIcon | ShgfiLargeIcon | ShgfiUseFileAttributes);
            if (info.IconHandle != IntPtr.Zero)
            {
                var bitmap = Imaging.CreateBitmapSourceFromHIcon(info.IconHandle, Int32Rect.Empty,
                    BitmapSizeOptions.FromWidthAndHeight(32, 32));
                bitmap.Freeze();
                _fallbackIcon = bitmap;
                return bitmap;
            }
        }
        catch { }
        finally { if (info.IconHandle != IntPtr.Zero) _ = DestroyIcon(info.IconHandle); }
        var drawing = new DrawingGroup();
        drawing.Children.Add(new GeometryDrawing(Brushes.SlateGray, null, new RectangleGeometry(new Rect(1, 1, 22, 22), 5, 5)));
        drawing.Children.Add(new GeometryDrawing(Brushes.White, null, Geometry.Parse("M7,6 L17,6 L17,18 L7,18 Z M9,9 L15,9 M9,12 L15,12 M9,15 L13,15")));
        var image = new DrawingImage(drawing);
        image.Freeze();
        _fallbackIcon = image;
        return image;
    }

    public static ImageSource? TryGetIcon(string? executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath)) return null;
        string path;
        try { path = Path.GetFullPath(executablePath); }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        { return null; }

        if (!File.Exists(path)) return null;
        if (Cache.TryGetValue(path, out var cached)) return cached;

        ShellFileInfo info = new();
        try
        {
            _ = SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<ShellFileInfo>(), ShgfiIcon | ShgfiLargeIcon);
            if (info.IconHandle == IntPtr.Zero) return null;

            var bitmap = Imaging.CreateBitmapSourceFromHIcon(
                info.IconHandle, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(32, 32));
            bitmap.Freeze();
            return Cache.GetOrAdd(path, bitmap);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or ExternalException or OutOfMemoryException)
        {
            return null;
        }
        finally
        {
            if (info.IconHandle != IntPtr.Zero) _ = DestroyIcon(info.IconHandle);
        }
    }
}
