using System.Windows;
using System.Windows.Ink;

namespace Scribo;

// Conservative geometry tests for one continuous pen stroke. A miss keeps the original ink.
internal static class ShapeRecognition
{
    internal static Stroke? Recognize(Stroke stroke)
    {
        var points = stroke.StylusPoints;
        if (points.Count < 3 || points.Count > 20_000) return null;
        Point start = points[0].ToPoint(), end = points[^1].ToPoint();
        double length = 0;
        var bounds = new Rect(start, start);
        Point previous = start;
        foreach (var pt in points)
        {
            Point p = pt.ToPoint();
            bounds.Union(p);
            length += (p - previous).Length;
            previous = p;
        }

        double size = Math.Max(bounds.Width, bounds.Height);
        if (size < 34 || length > 5 * size) return null;
        var pen = stroke.DrawingAttributes;
        var delta = end - start;
        if (delta.Length > size * 0.2)
        {
            if (length < delta.Length * 1.09 &&
                points.All(p => Math.Abs(Vector.CrossProduct(p.ToPoint() - start, delta)) /
                    delta.Length <= Math.Max(2.8, delta.Length * 0.035)))
                return ShapeHelper.CreateLineStroke(start, end, pen);

            // A shaft followed by two short wings on opposite sides of the tip.
            if (points.Count < 5) return null;
            var samples = points.Select(p => p.ToPoint()).ToArray();
            var tip = samples.MaxBy(p => (p - start).LengthSquared);
            var axis = tip - start;
            if (axis.Length < 45) return null;
            int index = Array.IndexOf(samples, tip);
            if (index == 0 || index > samples.Length - 4) return null;
            double scale = axis.Length;
            axis.Normalize();
            if (samples.Take(index).Any(p => Math.Abs(Vector.CrossProduct(axis, p - start)) > scale * 0.06))
                return null;

            bool Wing(Point p)
            {
                var v = p - tip;
                double back = -(v * axis);
                double across = Math.Abs(Vector.CrossProduct(axis, v));
                return back > scale * 0.04 && back < scale * 0.5 && across >= 3 &&
                    across > back * 0.18 && across < back * 1.5;
            }

            if (!Wing(end)) return null;
            double side = Vector.CrossProduct(axis, end - tip);
            bool opposite = false;
            for (int i = index + 1; i < samples.Length - 1; i++)
            {
                var v = samples[i] - tip;
                if (v.Length > scale * 0.55) return null;
                if (opposite && v.Length < Math.Max(4, scale * 0.07))
                    return ShapeHelper.CreateArrowStroke(start, tip, pen);
                if (Wing(samples[i]) && Vector.CrossProduct(axis, v) * side < 0) opposite = true;
            }
            return null;
        }

        if (Math.Min(bounds.Width, bounds.Height) < 20) return null;
        double perimeter = 2 * (bounds.Width + bounds.Height);
        if (length < 0.66 * perimeter || length > 1.22 * perimeter) return null;

        // Normalize the axes so the same tolerances apply to narrow ellipses and circles.
        double boxError = 0, ovalError = 0, area = 0;
        Vector? previousUnit = null;
        foreach (var pt in points)
        {
            var p = new Vector((pt.X - bounds.Left) * 2 / bounds.Width - 1,
                (pt.Y - bounds.Top) * 2 / bounds.Height - 1);
            if (previousUnit is Vector prev)
            {
                double d = (p - prev).Length;
                area += Vector.CrossProduct(prev, p);
                // Sparse input may give us only corners. Sample all along each edge.
                int samples = Math.Max(1, (int)Math.Ceiling(d * 8));
                for (int i = 0; i < samples; i++)
                {
                    var mid = prev + (p - prev) * ((i + 0.5) / samples);
                    boxError += (d / samples) * (1 - Math.Max(Math.Abs(mid.X), Math.Abs(mid.Y)));
                    ovalError += (d / samples) * Math.Abs(mid.Length - 1);
                }
            }
            previousUnit = p;
        }
        if (Math.Abs(area) < 4.5) return null;
        if (boxError < 0.75 && boxError < ovalError)
            return ShapeHelper.CreateRectangleStroke(bounds.TopLeft, bounds.BottomRight, pen);
        if (ovalError < 0.65)
            return ShapeHelper.CreateEllipseStroke(bounds.TopLeft, bounds.BottomRight, pen);
        return null;
    }
}
