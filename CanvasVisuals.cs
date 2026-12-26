using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Scribo;

internal static class CanvasVisuals
{
    // Only strokes modified by a selection operation need new point arrays.
    private static readonly ConditionalWeakTable<Stroke, InkStroke> Recorded = new();

    internal static uint Pack(Color color) =>
        ((uint)color.A << 24) | ((uint)color.R << 16) | ((uint)color.G << 8) | color.B;

    private static Color Unpack(uint color) =>
        Color.FromArgb((byte)(color >> 24), (byte)(color >> 16), (byte)(color >> 8), (byte)color);

    private static uint Pack(Brush brush) => Pack(((SolidColorBrush)brush).Color);

    private static void Track(Stroke stroke, InkStroke data)
    {
        Recorded.Add(stroke, data);
        stroke.Invalidated += Invalidate;
    }

    private static void Invalidate(object? sender, EventArgs args)
    {
        if (sender is not Stroke stroke) return;
        stroke.Invalidated -= Invalidate;
        Recorded.Remove(stroke);
    }

    public static InkStroke ReadStroke(Stroke stroke)
    {
        if (Recorded.TryGetValue(stroke, out var cached)) return cached;
        var attributes = stroke.DrawingAttributes;
        var data = new InkStroke(
            [.. stroke.StylusPoints.Select(p => new InkPoint(p.X, p.Y, p.PressureFactor))],
            Pack(attributes.Color), attributes.Width, attributes.Height, attributes.IsHighlighter,
            attributes.FitToCurve, attributes.IgnorePressure, attributes.StylusTip == StylusTip.Rectangle);
        Track(stroke, data);
        return data;
    }

    internal static DrawingAttributes Attributes(InkStroke data) => new()
    {
        Color = Unpack(data.Color),
        Width = data.Width,
        Height = data.Height,
        IsHighlighter = data.Highlighter,
        FitToCurve = data.FitToCurve,
        IgnorePressure = data.IgnorePressure,
        StylusTip = data.RectangularTip ? StylusTip.Rectangle : StylusTip.Ellipse
    };

    private static Stroke CreateStroke(InkStroke data)
    {
        var attributes = Attributes(data);
        var points = new StylusPointCollection(data.Points.Length);
        foreach (var p in data.Points)
            points.Add(new StylusPoint(p.X, p.Y, p.Pressure));
        var stroke = new Stroke(points, attributes);
        Track(stroke, data);
        return stroke;
    }

    internal static ItemBounds Bounds(FrameworkElement element) => new(
        InkCanvas.GetLeft(element), InkCanvas.GetTop(element),
        double.IsNaN(element.Width) ? null : element.Width,
        double.IsNaN(element.Height) ? null : element.Height);

    public static CanvasItem ReadItem(FrameworkElement element)
    {
        var bounds = Bounds(element);
        return element switch
        {
            Border { Tag: int number } badge => new StepBadge(bounds, Pack(badge.Background), number),
            Border { Child: TextBlock text } => new TextNote(bounds, Pack(text.Foreground), text.Text,
                text.FontFamily.Source, text.FontSize, text.FontWeight == FontWeights.Bold,
                text.FontStyle == FontStyles.Italic, text.TextDecorations?.Count > 0),
            Shape shape when shape is Rectangle or Ellipse =>
                new FilledShape(bounds, Pack(shape.Stroke), shape is Ellipse, shape.StrokeThickness),
            _ => throw new InvalidOperationException("Unsupported annotation.")
        };
    }

    public static FrameworkElement CreateItem(CanvasItem item)
    {
        var color = Unpack(item.Color);
        FrameworkElement element = item switch
        {
            TextNote text => new Border
            {
                Background = Brushes.Transparent,
                Padding = new Thickness(2),
                Child = new TextBlock
                {
                    Text = text.Text,
                    FontFamily = new FontFamily(text.Font),
                    FontSize = text.FontSize,
                    FontWeight = text.Bold ? FontWeights.Bold : FontWeights.Normal,
                    FontStyle = text.Italic ? FontStyles.Italic : FontStyles.Normal,
                    TextDecorations = text.Underline ? TextDecorations.Underline : null,
                    Foreground = new SolidColorBrush(color)
                }
            },
            StepBadge badge => new Border
            {
                Tag = badge.Number,
                CornerRadius = new CornerRadius(14),
                Background = new SolidColorBrush(color),
                BorderBrush = new SolidColorBrush(Color.FromRgb(15, 23, 42)),
                BorderThickness = new Thickness(2),
                Child = new TextBlock
                {
                    Text = badge.Number.ToString(),
                    FontSize = 13,
                    FontWeight = FontWeights.Bold,
                    Foreground = BadgeForeground(color),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            },
            FilledShape shape => CreateShape(shape, color),
            _ => throw new InvalidOperationException("Unsupported annotation.")
        };

        InkCanvas.SetLeft(element, item.Bounds.Left);
        InkCanvas.SetTop(element, item.Bounds.Top);
        element.Width = item.Bounds.Width ?? double.NaN;
        element.Height = item.Bounds.Height ?? double.NaN;
        return element;
    }

    private static Shape CreateShape(FilledShape data, Color color)
    {
        Shape shape = data.Ellipse ? new Ellipse() : new Rectangle();
        shape.StrokeThickness = data.Thickness;
        SetShapeColor(shape, color);
        return shape;
    }

    internal static void SetShapeColor(Shape shape, Color color)
    {
        shape.Stroke = new SolidColorBrush(color);
        shape.Fill = new SolidColorBrush(Color.FromArgb((byte)(60 * color.A / 255), color.R, color.G, color.B));
    }

    internal static Brush BadgeForeground(Color color) =>
        0.2126 * color.ScR + 0.7152 * color.ScG + 0.0722 * color.ScB > 0.18 ? Brushes.Black : Brushes.White;

    public static CanvasPage ReadPage(InkCanvas canvas, CanvasPage previous)
    {
        var strokes = canvas.Strokes.Select(ReadStroke).ToImmutableList();
        var items = canvas.Children.OfType<FrameworkElement>().Where(c => c is not TextBox)
            .Select(ReadItem).ToImmutableList();
        return previous with
        {
            Strokes = previous.Strokes.SequenceEqual(strokes) ? previous.Strokes : strokes,
            Items = previous.Items.SequenceEqual(items) ? previous.Items : items
        };
    }

    public static void Deselect(InkCanvas canvas)
    {
        // Even an empty InkCanvas.Select switches the active tool to Select.
        if (canvas.EditingMode == InkCanvasEditingMode.Select)
            canvas.Select(new StrokeCollection());
    }

    public static void Display(InkCanvas canvas, CanvasPage page)
    {
        var strokes = new StrokeCollection(page.Strokes.Select(CreateStroke));
        var items = page.Items.Select(CreateItem).ToList();
        Deselect(canvas);
        canvas.Strokes = strokes;
        canvas.Children.Clear();
        foreach (var item in items)
            canvas.Children.Add(item);
    }

    public static BitmapSource Render(CanvasPage page, Brush background, Size size, DpiScale dpi)
    {
        int width = (int)Math.Round(size.Width * dpi.DpiScaleX);
        int height = (int)Math.Round(size.Height * dpi.DpiScaleY);
        if (width <= 0 || height <= 0 || (long)width * height > 64_000_000)
            throw new InvalidOperationException("The canvas is empty or too large to export.");

        // An independent canvas excludes the desktop, toolbar, selection handles and effects.
        var canvas = new InkCanvas { Background = background, EditingMode = InkCanvasEditingMode.None };
        Display(canvas, page);
        canvas.Measure(size);
        canvas.Arrange(new Rect(size));
        canvas.UpdateLayout();
        var image = new RenderTargetBitmap(width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        image.Render(canvas);
        image.Freeze();
        return image;
    }
}
