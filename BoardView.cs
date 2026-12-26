using System.Windows;
using System.Windows.Media;

namespace Scribo;

// The view origin is the world coordinate at the top-left corner of the board.
// Keeping origin and scale separate from ink avoids accumulating rounding errors.
internal readonly record struct BoardView(double X, double Y, double Zoom)
{
    public static BoardView Home => new(0, 0, 1);
    internal const double MaxOffset = 800_000;
    public bool IsValid => Math.Abs(X) <= MaxOffset && Math.Abs(Y) <= MaxOffset && Zoom is >= 0.125 and <= 8;

    public BoardView Pan(Vector distance) => this with
    {
        X = Math.Clamp(X - distance.X / Zoom, -MaxOffset, MaxOffset),
        Y = Math.Clamp(Y - distance.Y / Zoom, -MaxOffset, MaxOffset)
    };

    public BoardView ZoomAt(Point anchor, double factor)
    {
        double scale = Math.Clamp(Zoom * factor, 0.125, 8);
        return new BoardView(
            Math.Clamp(X + anchor.X / Zoom - anchor.X / scale, -MaxOffset, MaxOffset),
            Math.Clamp(Y + anchor.Y / Zoom - anchor.Y / scale, -MaxOffset, MaxOffset), scale);
    }

    public ItemBounds ToWorld(ItemBounds local) => local with { Left = local.Left + X, Top = local.Top + Y };

    public Brush Paper(Brush source)
    {
        if (source is not DrawingBrush pattern || (X == 0 && Y == 0)) return source;
        var paper = pattern.Clone();
        paper.Transform = new TranslateTransform(-X % pattern.Viewport.Width, -Y % pattern.Viewport.Height);
        return paper;
    }

    public static BoardView Fit(CanvasPage page, Size viewport)
    {
        Rect bounds = Rect.Empty;
        foreach (var layer in page.AllLayers.Where(layer => layer.Visible))
        {
            foreach (var stroke in layer.Strokes)
            {
                Rect line = Rect.Empty;
                foreach (var p in stroke.Points) line.Union(new Point(p.X, p.Y));
                line.Inflate(stroke.Width / 2, stroke.Height / 2);
                bounds.Union(line);
            }
            foreach (var item in layer.Items)
            {
                var size = item.Bounds.Width is double width && item.Bounds.Height is double height
                    ? new Size(width, height) : Measure(item);
                bounds.Union(new Rect(new Point(item.Bounds.Left, item.Bounds.Top), size));
            }
        }
        if (bounds.IsEmpty || viewport.Width <= 0 || viewport.Height <= 0) return Home;
        bounds.Inflate(32, 32);
        var scale = Math.Clamp(Math.Min(viewport.Width / bounds.Width, viewport.Height / bounds.Height), 0.125, 8);
        return new BoardView(
            Math.Clamp(bounds.Left + (bounds.Width - viewport.Width / scale) / 2, -MaxOffset, MaxOffset),
            Math.Clamp(bounds.Top + (bounds.Height - viewport.Height / scale) / 2, -MaxOffset, MaxOffset), scale);
    }

    private static Size Measure(CanvasItem item)
    {
        var element = CanvasVisuals.CreateItem(item);
        element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return element.DesiredSize;
    }
}
