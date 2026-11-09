using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ManagedShell.Common.Helpers;
using ManagedShell.Common.Logging;

namespace MultiBar.Core.Tasks;

/// <summary>
/// Resolves the icon Windows shows for an app on the taskbar: the Start menu entry for its AppUserModelID
/// (shell:AppsFolder), else its executable's icon. Window icons change with content (File Explorer shows the
/// current folder's icon), so they are only a last resort.
/// </summary>
public static class AppIconResolver
{
    private static readonly ConcurrentDictionary<(string GroupKey, int Pixels), Task<ImageSource?>> Cache = new();

    /// <summary>
    /// Gets the app icon for a group key (see <see cref="AppIdentity"/>) at exactly <paramref name="pixels"/>
    /// square, or null if none can be found. Asking for the size it is drawn at lets Windows pick the icon's own
    /// frame for that size, which is sharper than scaling a bigger one down.
    /// </summary>
    public static Task<ImageSource?> GetIconAsync(string groupKey, string? appUserModelId, string? executablePath, int pixels)
    {
        return Cache.GetOrAdd((groupKey.ToUpperInvariant(), pixels), _ => Task.Factory.StartNew(
            () => Resolve(appUserModelId, executablePath, pixels),
            CancellationToken.None, TaskCreationOptions.None, IconHelper.IconScheduler));
    }

    /// <summary>
    /// Drops a cached icon (at every size) so the next request resolves it again. An app updated while running
    /// (Discord) can resolve to a blank placeholder until Windows catches up, so a closed app shouldn't keep that icon.
    /// </summary>
    public static void Forget(string groupKey)
    {
        string key = groupKey.ToUpperInvariant();
        foreach ((string GroupKey, int Pixels) cached in Cache.Keys.Where(k => k.GroupKey == key))
        {
            Cache.TryRemove(cached, out _);
        }
    }

    private static ImageSource? Resolve(string? appUserModelId, string? executablePath, int pixels)
    {
        if (!string.IsNullOrWhiteSpace(appUserModelId))
        {
            ImageSource? appsFolderIcon = LoadShellItemIcon(@"shell:AppsFolder\" + appUserModelId, pixels);
            if (appsFolderIcon != null)
            {
                return appsFolderIcon;
            }
        }

        if (!string.IsNullOrWhiteSpace(executablePath) && File.Exists(executablePath))
        {
            return LoadShellItemIcon(executablePath, pixels);
        }

        return null;
    }

    /// <summary>
    /// Loads a shell item's icon at <paramref name="pixels"/> square through IShellItemImageFactory.
    /// </summary>
    public static ImageSource? LoadShellItemIcon(string parsingName, int pixels)
    {
        IntPtr hBitmap = IntPtr.Zero;
        try
        {
            Guid iid = typeof(IShellItemImageFactory).GUID;
            if (SHCreateItemFromParsingName(parsingName, IntPtr.Zero, ref iid, out IShellItemImageFactory factory) != 0 || factory == null)
            {
                return null;
            }

            try
            {
                var size = new SIZE { cx = pixels, cy = pixels };
                if (factory.GetImage(size, SIIGBF_ICONONLY, out hBitmap) != 0 || hBitmap == IntPtr.Zero)
                {
                    return null;
                }
            }
            finally
            {
                Marshal.ReleaseComObject(factory);
            }

            return BitmapFromHBitmap(hBitmap);
        }
        catch (Exception e) when (e is COMException or ArgumentException or InvalidCastException)
        {
            ShellLogger.Debug($"AppIconResolver: No icon for {parsingName}: {e.Message}");
            return null;
        }
        finally
        {
            if (hBitmap != IntPtr.Zero)
            {
                DeleteObject(hBitmap);
            }
        }
    }

    // Imaging.CreateBitmapSourceFromHBitmap drops alpha, so copy the 32-bpp premultiplied pixels ourselves
    private static BitmapSource? BitmapFromHBitmap(IntPtr hBitmap)
    {
        if (GetObject(hBitmap, Marshal.SizeOf<BITMAP>(), out BITMAP bitmap) == 0 || bitmap.bmBitsPixel != 32)
        {
            return null;
        }

        int width = bitmap.bmWidth;
        int height = Math.Abs(bitmap.bmHeight);
        int stride = width * 4;
        byte[] pixels = new byte[stride * height];

        var header = new BITMAPINFOHEADER
        {
            biSize = Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = width,
            biHeight = -height, // top-down
            biPlanes = 1,
            biBitCount = 32
        };

        IntPtr hdc = GetDC(IntPtr.Zero);
        try
        {
            if (GetDIBits(hdc, hBitmap, 0, (uint)height, pixels, ref header, 0) == 0)
            {
                return null;
            }
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, hdc);
        }

        BitmapSource source = BitmapSource.Create(width, height, 96, 96, PixelFormatOf(pixels), null, pixels, stride);
        source.Freeze();
        return source;
    }

    /// <summary>
    /// The shell hands back premultiplied pixels for some icons and straight alpha for others (Chromium at 24 px).
    /// Premultiplied colors never exceed their alpha, so any that does means straight alpha; drawn as premultiplied
    /// it gives light, jagged edges.
    /// </summary>
    internal static PixelFormat PixelFormatOf(byte[] bgra)
    {
        for (int i = 0; i < bgra.Length; i += 4)
        {
            byte alpha = bgra[i + 3];
            if (bgra[i] > alpha || bgra[i + 1] > alpha || bgra[i + 2] > alpha)
            {
                return PixelFormats.Bgra32;
            }
        }

        return PixelFormats.Pbgra32;
    }

    private const int SIIGBF_ICONONLY = 0x4;

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE
    {
        public int cx;
        public int cy;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP
    {
        public int bmType;
        public int bmWidth;
        public int bmHeight;
        public int bmWidthBytes;
        public ushort bmPlanes;
        public ushort bmBitsPixel;
        public IntPtr bmBits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public int biSize;
        public int biWidth;
        public int biHeight;
        public short biPlanes;
        public short biBitCount;
        public int biCompression;
        public int biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public int biClrUsed;
        public int biClrImportant;
    }

    [ComImport]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(SIZE size, int flags, out IntPtr phbm);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr pbc, ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory factory);

    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObject);
    [DllImport("gdi32.dll")] private static extern int GetObject(IntPtr hObject, int size, out BITMAP bitmap);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr hdc, IntPtr hBitmap, uint start, uint lines, [Out] byte[] bits, ref BITMAPINFOHEADER info, uint usage);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hdc);
}
