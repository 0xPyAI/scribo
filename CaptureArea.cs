using System.Windows;
using System.Windows.Media.Imaging;

namespace Scribo;

// All coordinates here are physical pixels. A secondary monitor may be to
// the left of or above the primary monitor, giving it a negative origin.
internal readonly record struct CaptureArea(int X, int Y, int Width, int Height)
{
    internal static CaptureArea Desktop => new(
        NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN),
        NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN),
        NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN),
        NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN));

    internal CaptureArea Crop(Int32Rect pixels)
    {
        if (pixels.Width <= 0 || pixels.Height <= 0 || pixels.X < 0 || pixels.Y < 0 ||
            pixels.X > Width - pixels.Width || pixels.Y > Height - pixels.Height)
            throw new ArgumentOutOfRangeException(nameof(pixels));
        return new CaptureArea(X + pixels.X, Y + pixels.Y, pixels.Width, pixels.Height);
    }

    internal bool Contains(int x, int y) => x >= X && x < X + Width && y >= Y && y < Y + Height;

    internal BitmapSource Capture() => ScreenCaptureHelper.CaptureRegion(X, Y, Width, Height) ??
        throw new InvalidOperationException("Windows could not capture the screen. Please try again.");
}
