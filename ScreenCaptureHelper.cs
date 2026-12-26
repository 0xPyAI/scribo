using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace Scribo;

internal static class ScreenCaptureHelper
{
    public static BitmapSource CaptureScreen()
    {
        // BitBlt uses physical device pixels. WPF's SystemParameters are in logical units.
        return CaptureRegion(
            NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN),
            NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN),
            NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN),
            NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN))
            ?? throw new InvalidOperationException("Windows could not capture the screen. Please try again.");
    }

    public static BitmapSource? CaptureRegion(int x, int y, int width, int height)
    {
        if (width <= 0 || height <= 0) return null;

        var screen = NativeMethods.GetDC(IntPtr.Zero);
        if (screen == IntPtr.Zero) return null;
        IntPtr memory = IntPtr.Zero, bitmap = IntPtr.Zero, previous = IntPtr.Zero;
        try
        {
            memory = NativeMethods.CreateCompatibleDC(screen);
            if (memory == IntPtr.Zero) return null;
            bitmap = NativeMethods.CreateCompatibleBitmap(screen, width, height);
            if (bitmap == IntPtr.Zero) return null;
            previous = NativeMethods.SelectObject(memory, bitmap);
            if (previous == IntPtr.Zero || previous == new IntPtr(-1)) return null;

            if (!NativeMethods.BitBlt(memory, 0, 0, width, height, screen, x, y,
                    NativeMethods.SRCCOPY | NativeMethods.CAPTUREBLT)) return null;
            NativeMethods.SelectObject(memory, previous);
            previous = IntPtr.Zero;

            var source = Imaging.CreateBitmapSourceFromHBitmap(bitmap,
                IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        finally
        {
            if (previous != IntPtr.Zero && previous != new IntPtr(-1))
                NativeMethods.SelectObject(memory, previous);
            if (memory != IntPtr.Zero) NativeMethods.DeleteDC(memory);
            if (bitmap != IntPtr.Zero) NativeMethods.DeleteObject(bitmap);
            NativeMethods.ReleaseDC(IntPtr.Zero, screen);
        }
    }

    public static async Task CopyToClipboardAsync(BitmapSource bitmap)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                Clipboard.SetImage(bitmap);
                return;
            }
            catch (ExternalException) when (attempt < 5)
            {
                await Task.Delay(50);
            }
        }
    }

    internal static void SaveImage(BitmapSource bitmap, string path, bool overwrite = true)
    {
        BitmapEncoder encoder = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => new JpegBitmapEncoder { QualityLevel = 95 },
            ".png" => new PngBitmapEncoder(),
            _ => throw new InvalidDataException("Choose a PNG or JPEG image file.")
        };
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        AtomicFile.Write(path, encoder.Save, overwrite);
    }
}
