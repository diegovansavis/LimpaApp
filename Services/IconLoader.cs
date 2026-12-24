using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LimpaApp.Services;

public static class IconLoader
{
    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    public static ImageSource? Load(string? displayIcon)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(displayIcon)) return null;
            string p = displayIcon.Trim().Trim('"');
            int comma = p.LastIndexOf(',');
            if (comma > 2 && int.TryParse(p[(comma + 1)..].Trim(), out _)) p = p[..comma].Trim().Trim('"');
            try { p = Environment.ExpandEnvironmentVariables(p); } catch { }
            if (!File.Exists(p)) return null;
            string ext = Path.GetExtension(p).ToLowerInvariant();
            if (ext == ".ico")
            {
                using var fs = File.OpenRead(p);
                var dec = new IconBitmapDecoder(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                var frame = dec.Frames.OrderByDescending(f => f.PixelWidth).FirstOrDefault();
                frame?.Freeze();
                return frame;
            }
            if (ext == ".exe" || ext == ".dll")
            {
                using var ico = System.Drawing.Icon.ExtractAssociatedIcon(p);
                if (ico == null) return null;
                using var bmp = ico.ToBitmap();
                IntPtr h = bmp.GetHbitmap();
                try
                {
                    var src = Imaging.CreateBitmapSourceFromHBitmap(h, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    src.Freeze();
                    return src;
                }
                finally { DeleteObject(h); }
            }
        }
        catch { }
        return null;
    }
}
