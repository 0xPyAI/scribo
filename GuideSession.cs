using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Scribo;

internal enum GuideClick { Left, Right }

// Only button transitions during an explicit capture count. A button already
// held at startup, during a pause or outside the area cannot create a step.
internal sealed class GuidePointer
{
    private bool _held = true;
    private long _next;

    internal GuideClick? Sample(bool left, bool right, bool eligible, long now)
    {
        if (!left && !right) { _held = false; return null; }
        if (_held) return null;
        _held = true;
        if (!eligible || now < _next) return null;
        _next = now + 300;
        return right ? GuideClick.Right : GuideClick.Left;
    }
}

internal sealed record GuideStep(string Image, double X, double Y, GuideClick Button, string Caption)
{
    internal string Action => Button == GuideClick.Right ? "Right-click" : "Click";

    internal static GuideStep Create(BitmapSource image, Point point, GuideClick button)
    {
        double x = point.X / image.PixelWidth, y = point.Y / image.PixelHeight;
        if (x is not (>= 0 and < 1) || y is not (>= 0 and < 1))
            throw new InvalidDataException("The click must fall within the image.");
        double scale = Math.Min(1, Math.Min(1920d / image.PixelWidth, 1080d / image.PixelHeight));
        if (scale < 1) image = new TransformedBitmap(image, new ScaleTransform(scale, scale));
        string verb = button == GuideClick.Right ? "Right-click" : "Click";
        string vertical = y < 0.33 ? "top" : y > 0.67 ? "bottom" : "";
        string horizontal = x < 0.33 ? "left" : x > 0.67 ? "right" : "";
        string position = (vertical + " " + horizontal).Trim();
        if (position.Length == 0) position = "center";
        return new GuideStep(ImageData.Encode(image), x, y, button, $"{verb} the highlighted item near the {position}.");
    }

    internal BitmapSource AroundClick()
    {
        var bitmap = ImageData.FromPng(Image);
        int w = Math.Min(240, bitmap.PixelWidth), h = Math.Min(52, bitmap.PixelHeight);
        int x = Math.Clamp((int)(X * bitmap.PixelWidth) - w / 2, 0, bitmap.PixelWidth - w);
        int y = Math.Clamp((int)(Y * bitmap.PixelHeight) - h / 2, 0, bitmap.PixelHeight - h);
        return ImageData.Pixels(bitmap, new Int32Rect(x, y, w, h));
    }
}

internal sealed class GuideSession
{
    internal const int MaxSteps = 80;
    private const int MaxCharacters = 64 * 1024 * 1024;
    private readonly Queue<Task<GuideStep>> _pending = new();
    private int _characters;
    internal List<GuideStep> Steps { get; } = [];
    internal int Count => Steps.Count + _pending.Count;
    internal string? Problem { get; private set; }

    internal bool Enqueue(BitmapSource frame, Point point, GuideClick click)
    {
        if (Count >= MaxSteps || Problem != null || _pending.Count >= 3) return false;
        if (!frame.IsFrozen) throw new InvalidOperationException("A guide needs a frozen frame.");
        _pending.Enqueue(Task.Run(() => GuideStep.Create(frame, point, click)));
        return true;
    }

    // Preserve click order even when the second image encodes faster.
    internal void Collect()
    {
        while (_pending.TryPeek(out var next) && next.IsCompleted)
        {
            _pending.Dequeue();
            try
            {
                var item = next.GetAwaiter().GetResult();
                if (Problem != null) continue;
                if (_characters + item.Image.Length > MaxCharacters)
                {
                    Problem = "The guide reached its image storage limit. The last click was not added.";
                    continue;
                }
                _characters += item.Image.Length;
                Steps.Add(item);
            }
            catch (Exception ex) { Problem = ex.Message; }
        }
    }

    internal async Task FinishAsync()
    {
        while (_pending.TryPeek(out var next))
        {
            await Task.WhenAny(next); // Collect reports errors in capture order.
            Collect();
        }
    }
}
