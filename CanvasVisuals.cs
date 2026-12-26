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

    public static InkStroke ReadStroke(Stroke stroke, BoardView view = default)
    {
        if (Recorded.TryGetValue(stroke, out var cached)) return cached;
        var attributes = stroke.DrawingAttributes;
        var data = new InkStroke(
            [.. stroke.StylusPoints.Select(p => new InkPoint(p.X + view.X, p.Y + view.Y, p.PressureFactor))],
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

    private static Stroke CreateStroke(InkStroke data, BoardView view)
    {
        var attributes = Attributes(data);
        var points = new StylusPointCollection(data.Points.Length);
        foreach (var p in data.Points)
            points.Add(new StylusPoint(p.X - view.X, p.Y - view.Y, p.Pressure));
        var stroke = new Stroke(points, attributes);
        Track(stroke, data);
        return stroke;
    }

    internal static ItemBounds Bounds(FrameworkElement element) => new(
        InkCanvas.GetLeft(element), InkCanvas.GetTop(element),
        double.IsNaN(element.Width) ? null : element.Width,
        double.IsNaN(element.Height) ? null : element.Height);

    public static CanvasItem ReadItem(FrameworkElement element, BoardView view = default)
    {
        var bounds = view.ToWorld(Bounds(element));
        return element switch
        {
            Image { Tag: Picture picture } => picture with { Bounds = bounds },
            Border { Tag: int number } badge => new StepBadge(bounds, Pack(badge.Background), number),
            Border { Child: TextBlock text } => new TextNote(bounds, Pack(text.Foreground), text.Text,
                text.FontFamily.Source, text.FontSize, text.FontWeight == FontWeights.Bold,
                text.FontStyle == FontStyles.Italic, text.TextDecorations?.Count > 0),
            Shape shape when shape is Rectangle or Ellipse =>
                new FilledShape(bounds, Pack(shape.Stroke), shape is Ellipse, shape.StrokeThickness),
            _ => throw new InvalidOperationException("Unsupported annotation.")
        };
    }

    public static FrameworkElement CreateItem(CanvasItem item, BoardView view = default)
    {
        var color = Unpack(item.Color);
        FrameworkElement element = item switch
        {
            Picture picture => new Image
            {
                Source = ImageData.FromPng(picture.Png),
                Stretch = Stretch.Fill,
                Tag = picture
            },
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

        InkCanvas.SetLeft(element, item.Bounds.Left - view.X);
        InkCanvas.SetTop(element, item.Bounds.Top - view.Y);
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

    public static CanvasPage ReadPage(InkCanvas canvas, CanvasPage previous, BoardView view = default)
    {
        var strokes = canvas.Strokes.Select(s => ReadStroke(s, view)).ToImmutableList();
        var items = canvas.Children.OfType<FrameworkElement>().Where(c => c is not TextBox)
            .Select(element => ReadItem(element, view)).ToImmutableList();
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

    internal sealed record Prepared(StrokeCollection Ink, List<FrameworkElement> Items);

    public static Prepared Prepare(CanvasPage page, BoardView view) =>
        new(new StrokeCollection(page.Strokes.Select(s => CreateStroke(s, view))),
            page.Items.Select(item => CreateItem(item, view)).ToList());

    public static void Display(InkCanvas canvas, CanvasPage page, BoardView view = default) =>
        Apply(canvas, Prepare(page, view));

    public static void Apply(InkCanvas canvas, Prepared prepared)
    {
        Deselect(canvas);
        canvas.Strokes = prepared.Ink;
        canvas.Children.Clear();
        foreach (var item in prepared.Items)
            canvas.Children.Add(item);
    }

    public static BitmapSource Render(CanvasPage page, Brush background, Size size, DpiScale dpi)
    {
        int width = (int)Math.Round(size.Width * dpi.DpiScaleX);
        int height = (int)Math.Round(size.Height * dpi.DpiScaleY);
        if (width <= 0 || height <= 0 || (long)width * height > 64_000_000)
            throw new InvalidOperationException("The canvas is empty or too large to export.");

        // An independent canvas excludes the desktop, toolbar, selection handles and effects.
        var view = page.View ?? BoardView.Home;
        var surface = new Grid { ClipToBounds = true };
        var world = new Grid { Background = view.Paper(background), LayoutTransform = new ScaleTransform(view.Zoom, view.Zoom) };
        surface.Children.Add(world);
        foreach (var layer in page.AllLayers.Where(layer => layer.Visible))
            world.Children.Add(StaticLayer(layer, view));
        surface.Measure(size);
        surface.Arrange(new Rect(size));
        surface.UpdateLayout();
        var image = new RenderTargetBitmap(width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        image.Render(surface);
        image.Freeze();
        return image;
    }

    public static InkCanvas StaticLayer(DrawingLayer layer, BoardView view)
    {
        var canvas = new InkCanvas
        {
            Background = Brushes.Transparent,
            EditingMode = InkCanvasEditingMode.None,
            IsHitTestVisible = false
        };
        Display(canvas, layer.Contents(1), view);
        return canvas;
    }
}
