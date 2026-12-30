using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DarkClean.Services;

/// <summary>Turns an executable's own icon into a WPF image for the list rows.</summary>
public static class ShellIconService
{
    public static ImageSource? FromFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        try
        {
            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
            if (icon is null) return null;
            using var bitmap = icon.ToBitmap();
            var handle = bitmap.GetHbitmap();
            try
            {
                var source = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(handle, IntPtr.Zero,
                    System.Windows.Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                source.Freeze();
                return source;
            }
            finally
            {
                _ = DeleteObject(handle);
            }
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// The icon Explorer shows for a shell item. Packaged apps have no loose executable to read an
    /// icon from, so their tile picture is asked for through the shell by app user model id.
    /// </summary>
    public static ImageSource? FromShellItem(string parsingName, int size = 32)
    {
        if (string.IsNullOrWhiteSpace(parsingName)) return null;
        var bitmapHandle = IntPtr.Zero;
        try
        {
            var iid = typeof(IShellItemImageFactory).GUID;
            SHCreateItemFromParsingName(parsingName, IntPtr.Zero, ref iid, out var factory);
            if (factory is null) return null;
            try
            {
                var request = new NativeSize { Width = size, Height = size };
                if (factory.GetImage(request, SIIGBF.ICONONLY | SIIGBF.BIGGERSIZEOK, out bitmapHandle) != 0)
                    return null;
            }
            finally
            {
                _ = Marshal.ReleaseComObject(factory);
            }

            if (bitmapHandle == IntPtr.Zero) return null;
            var source = Imaging.CreateBitmapSourceFromHBitmap(bitmapHandle, IntPtr.Zero,
                System.Windows.Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (bitmapHandle != IntPtr.Zero) _ = DeleteObject(bitmapHandle);
        }
    }

    /// <summary>A calm tile colour derived from the name, used when no icon is available.</summary>
    public static Brush AvatarBrush(string name)
    {
        string[] palette = { "#2E6BE6", "#1F9D74", "#B4622A", "#7A4FD1", "#0F8AA8", "#A8433F", "#4B5A6B", "#8A6A1F" };
        var hash = 0;
        foreach (var character in name) hash = unchecked(hash * 31 + character);
        var index = (hash & 0x7FFFFFFF) % palette.Length;
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(palette[index]));
        // Built off the UI thread, so it has to be frozen before the rows bind to it.
        brush.Freeze();
        return brush;
    }

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool DeleteObject(IntPtr handle);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string parsingName, IntPtr bindContext, ref Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory factory);

    [ComImport]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(NativeSize size, SIIGBF flags, out IntPtr bitmapHandle);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSize
    {
        public int Width;
        public int Height;
    }

    [Flags]
    private enum SIIGBF
    {
        RESIZETOFIT = 0x00,
        BIGGERSIZEOK = 0x01,
        MEMORYONLY = 0x02,
        ICONONLY = 0x04,
        THUMBNAILONLY = 0x08,
        INCACHEONLY = 0x10,
        CROPTOSQUARE = 0x20,
        WIDETHUMBNAILS = 0x40,
        ICONBACKGROUND = 0x80,
        SCALEUP = 0x100
    }
}
