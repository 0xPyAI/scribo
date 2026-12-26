using System.Windows;
using System.Windows.Media.Imaging;

namespace Scribo;

internal enum PrivacyTool { Redact, Pixelate, Blur }

internal sealed class PrivacyEditor
{
    private readonly BitmapSource _original;
    private readonly LinkedList<(Int32Rect Area, byte[] Before)> _edits = new();
    private long _savedBytes;
    public WriteableBitmap Preview { get; }
    public bool CanUndo => _edits.Count > 0;

    public PrivacyEditor(BitmapSource image)
    {
        _original = ImageData.Pixels(image);
        Preview = new WriteableBitmap(_original);
    }

    public BitmapSource Finish() => ImageData.Pixels(Preview);

    public void Reset()
    {
        _edits.Clear();
        _savedBytes = 0;
        var area = new Int32Rect(0, 0, Preview.PixelWidth, Preview.PixelHeight);
        byte[] pixels = new byte[area.Width * area.Height * 4];
        _original.CopyPixels(pixels, area.Width * 4, 0);
        Preview.WritePixels(area, pixels, area.Width * 4, 0);
    }

    public void Undo()
    {
        if (_edits.Count == 0) return;
        var (area, before) = _edits.Last!.Value;
        _edits.RemoveLast();
        _savedBytes -= before.Length;
        Preview.WritePixels(area, before, area.Width * 4, 0);
    }

    public void Apply(Int32Rect area, PrivacyTool tool)
    {
        int w = area.Width, h = area.Height;
        if (w <= 0 || h <= 0 || area.X < 0 || area.Y < 0 ||
            area.X > Preview.PixelWidth - w || area.Y > Preview.PixelHeight - h) return;
        byte[] before = new byte[w * h * 4];
        Preview.CopyPixels(area, before, w * 4, 0);
        byte[] after = new byte[before.Length];
        switch (tool)
        {
            case PrivacyTool.Redact:
                // Replace every byte, including alpha. No overlay, hidden layer or
                // original bitmap is passed on to the session, clipboard or export.
                for (int i = 3; i < after.Length; i += 4) after[i] = 255;
                break;
            case PrivacyTool.Pixelate:
                Mosaic(before, after, w, h);
                break;
            case PrivacyTool.Blur:
                byte[] temp = new byte[before.Length];
                BlurPass(before, temp, w, h, 4, w * 4);
                BlurPass(temp, after, h, w, w * 4, 4);
                break;
            default: throw new ArgumentOutOfRangeException(nameof(tool));
        }
        Preview.WritePixels(area, after, w * 4, 0);
        _edits.AddLast((area, before));
        _savedBytes += before.Length;
        while (_edits.Count > 40 || _savedBytes > 96 * 1024 * 1024)
        {
            _savedBytes -= _edits.First!.Value.Before.Length;
            _edits.RemoveFirst();
        }
    }

    private static void Mosaic(byte[] source, byte[] target, int w, int h)
    {
        const int block = 16;
        for (int y = 0; y < h; y += block)
            for (int x = 0; x < w; x += block)
            {
                int right = Math.Min(x + block, w), bottom = Math.Min(y + block, h);
                int count = (right - x) * (bottom - y);
                for (int c = 0; c < 4; c++)
                {
                    int sum = 0;
                    for (int j = y; j < bottom; j++)
                        for (int i = x; i < right; i++) sum += source[(j * w + i) * 4 + c];
                    byte average = (byte)(sum / count);
                    for (int j = y; j < bottom; j++)
                        for (int i = x; i < right; i++) target[(j * w + i) * 4 + c] = average;
                }
            }
    }

    // Two sliding windows bound the blur to the selection in linear time.
    private static void BlurPass(byte[] input, byte[] output, int length, int lines, int step, int pitch)
    {
        const int radius = 11;
        for (int line = 0; line < lines; line++)
            for (int c = 0; c < 4; c++)
            {
                int start = line * pitch + c, first = 0, end = 0, sum = 0;
                for (int i = 0; i < length; i++)
                {
                    while (end < length && end <= i + radius) sum += input[start + end++ * step];
                    while (first < i - radius) sum -= input[start + first++ * step];
                    output[start + i * step] = (byte)(sum / (end - first));
                }
            }
    }
}
