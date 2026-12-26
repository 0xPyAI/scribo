using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Scribo;

// One frozen desktop frame. All crops use the bitmap's pixel coordinates, independently
// of the DPI or virtual-desktop origin Windows assigned to the selector window.
internal sealed class RegionWindow : Window
{
    private readonly BitmapSource _screen;
    private readonly bool _pickColor;
    private readonly TextBlock _hint = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
    private readonly Border _banner;
    private readonly Rectangle _outline;
    private readonly RectangleGeometry _hole = new();
    private readonly RectangleGeometry _all = new();
    private Point? _start;
    internal Color SampledColor { get; private set; }
    internal Int32Rect Pixels { get; private set; }

    internal RegionWindow(Window owner, BitmapSource screen, bool pickColor = false)
    {
        Owner = owner;
        _screen = screen;
        _pickColor = pickColor;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        ShowInTaskbar = false;
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;
        Cursor = Cursors.Cross;
        var root = new Grid();
        root.Children.Add(new Image { Source = screen, Stretch = Stretch.Fill });
        if (!pickColor)
            root.Children.Add(new Path
            {
                Data = new CombinedGeometry(GeometryCombineMode.Exclude, _all, _hole),
                Fill = new SolidColorBrush(Color.FromArgb(118, 15, 23, 42))
            });
        _outline = new Rectangle
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Stroke = ToolDialog.Yellow,
            StrokeThickness = 2,
            Visibility = Visibility.Hidden
        };
        root.Children.Add(_outline);
        _hint.Text = pickColor ? "Click a color   ·   Esc to cancel" :
            "Drag to select   ·   Enter for all displays   ·   Esc to cancel";
        _banner = new Border
        {
            Background = ToolDialog.Ink,
            Margin = new Thickness(15),
            Padding = new Thickness(18, 12, 18, 12),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            CornerRadius = new CornerRadius(14),
            Child = _hint,
            IsHitTestVisible = false
        };
        root.Children.Add(_banner);
        Content = root;
        SizeChanged += (_, _) => _all.Rect = new Rect(RenderSize);
        ContentRendered += (_, _) => NativeMethods.SetWindowPos(new WindowInteropHelper(this).Handle, IntPtr.Zero,
            NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN),
            NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN), screen.PixelWidth, screen.PixelHeight,
            NativeMethods.SWP_NOZORDER);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) DialogResult = false;
            else if (e.Key == Key.Enter && !pickColor)
            {
                Pixels = new Int32Rect(0, 0, screen.PixelWidth, screen.PixelHeight);
                DialogResult = true;
            }
        };
        MouseRightButtonDown += (_, _) => DialogResult = false;
        MouseLeftButtonDown += (_, e) =>
        {
            var p = e.GetPosition(this);
            if (pickColor)
            {
                SampledColor = Sample(p);
                DialogResult = true;
                return;
            }
            _start = p;
            CaptureMouse();
        };
        MouseMove += (_, e) => UpdateRegion(e.GetPosition(this));
        MouseLeftButtonUp += (_, e) =>
        {
            if (_start == null) return;
            UpdateRegion(e.GetPosition(this));
            _start = null;
            ReleaseMouseCapture();
            if (Pixels.Width >= 2 && Pixels.Height >= 2) DialogResult = true;
        };
    }

    internal BitmapSource Crop() => ImageData.Pixels(_screen, Pixels);

    internal static Int32Rect ToPixels(Rect area, Size view, int width, int height)
    {
        int X(double v) => Math.Clamp((int)Math.Round(v * width / view.Width), 0, width);
        int Y(double v) => Math.Clamp((int)Math.Round(v * height / view.Height), 0, height);
        int x = X(area.Left), y = Y(area.Top);
        return new Int32Rect(x, y, X(area.Right) - x, Y(area.Bottom) - y);
    }

    private Color Sample(Point p)
    {
        int x = Math.Clamp((int)(p.X * _screen.PixelWidth / ActualWidth), 0, _screen.PixelWidth - 1);
        int y = Math.Clamp((int)(p.Y * _screen.PixelHeight / ActualHeight), 0, _screen.PixelHeight - 1);
        var pixel = new CroppedBitmap(_screen, new Int32Rect(x, y, 1, 1));
        var rgb = new FormatConvertedBitmap(pixel, PixelFormats.Bgr32, null, 0);
        byte[] bytes = new byte[4];
        rgb.CopyPixels(bytes, 4, 0);
        return Color.FromRgb(bytes[2], bytes[1], bytes[0]);
    }

    private void UpdateRegion(Point p)
    {
        _banner.VerticalAlignment = p.Y < 85 ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        if (_pickColor)
        {
            var c = Sample(p);
            _hint.Text = $"#{c.R:X2}{c.G:X2}{c.B:X2}    ·    Click to pick    ·    Esc to cancel";
        }
        else if (_start is Point start)
        {
            var rect = new Rect(p, start);
            _hole.Rect = rect;
            _outline.Visibility = Visibility.Visible;
            _outline.Margin = new Thickness(rect.Left, rect.Top, 0, 0);
            _outline.Width = rect.Width;
            _outline.Height = rect.Height;
            Pixels = ToPixels(rect, RenderSize, _screen.PixelWidth, _screen.PixelHeight);
            _hint.Text = $"{Pixels.Width} × {Pixels.Height} px   ·   Release to use this area";
        }
    }
}
