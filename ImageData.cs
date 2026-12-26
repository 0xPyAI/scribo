using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Scribo;

// Drawings carry normalized pixels, never a link to the source file. Reusing a
// string instance across undo snapshots also reuses its decoded, frozen image.
internal static class ImageData
{
    internal const int MaxPixels = 20_000_000;
    private const int MaxBytes = 32 * 1024 * 1024;
    // Deleted images can remain in undo history. Keep their compressed data
    // available without pinning all of the corresponding full-size bitmaps.
    private sealed class Cached(BitmapSource bitmap)
    {
        internal readonly long Pixels = (long)bitmap.PixelWidth * bitmap.PixelHeight;
        internal readonly WeakReference<BitmapSource> Source = new(bitmap);
    }
    private static readonly ConditionalWeakTable<string, Cached> Cache = new();

    internal static bool IsSupported(string name) =>
        Path.GetExtension(name).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".bmp";

    internal static BitmapSource Load(string path)
    {
        if (!IsSupported(path)) throw new InvalidDataException("Choose a PNG, JPEG or BMP image.");
        using var file = File.OpenRead(path);
        return Decode(file, pngOnly: false);
    }

    private static BitmapSource Decode(Stream input, bool pngOnly)
    {
        CheckBytes(input.Length);
        using var reader = new BinaryReader(input, System.Text.Encoding.UTF8, leaveOpen: true);
        var header = reader.ReadBytes(8);
        input.Position = 0;
        var options = BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile;
        var mode = BitmapCacheOption.OnDemand;
        try
        {
            BitmapDecoder decoder = header switch
            {
                [137, 80, 78, 71, 13, 10, 26, 10] => new PngBitmapDecoder(input, options, mode),
                [255, 216, 255, ..] when !pngOnly => new JpegBitmapDecoder(input, options, mode),
                [66, 77, ..] when !pngOnly => new BmpBitmapDecoder(input, options, mode),
                _ => throw new InvalidDataException("Invalid image format.")
            };
            return Pixels(decoder.Frames[0]);
        }
        catch (Exception ex) when (ex is FileFormatException or NotSupportedException or ArgumentException or
            System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            throw new InvalidDataException("The image could not be decoded.", ex);
        }
    }

    private static void CheckBytes(long length)
    {
        if (length is < 1 or > MaxBytes)
            throw new InvalidDataException("Choose a non-empty image up to 32 MB.");
    }

    internal static BitmapSource Pixels(BitmapSource image, Int32Rect? area = null)
    {
        int width = area?.Width ?? image.PixelWidth;
        int height = area?.Height ?? image.PixelHeight;
        if (width <= 0 || height <= 0 || width > 32768 || height > 32768 || (long)width * height > MaxPixels)
            throw new InvalidDataException("Choose an image up to 20 megapixels and 32,768 pixels per side.");
        var argb = image.Format == PixelFormats.Bgra32 ? image :
            new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        int stride = width * 4;
        byte[] pixels = new byte[stride * height];
        argb.CopyPixels(area ?? Int32Rect.Empty, pixels, stride, 0);
        // Copying severs file, crop and metadata references, even for a CroppedBitmap.
        var result = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        result.Freeze();
        return result;
    }

    internal static string Encode(BitmapSource source)
    {
        var bitmap = Pixels(source);
        using var output = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        encoder.Save(output);
        CheckBytes(output.Length);
        string encoded = Convert.ToBase64String(output.GetBuffer(), 0, (int)output.Length);
        Cache.Add(encoded, new Cached(bitmap));
        return encoded;
    }

    internal static long PixelCount(string encoded)
    {
        if (Cache.TryGetValue(encoded, out var value)) return value.Pixels;
        var image = FromPng(encoded);
        return (long)image.PixelWidth * image.PixelHeight;
    }

    internal static BitmapSource FromPng(string key)
    {
        if (Cache.TryGetValue(key, out var existing) && existing.Source.TryGetTarget(out var cached)) return cached;
        if (key.Length > (MaxBytes + 2) / 3 * 4) throw new InvalidDataException("Embedded image too large.");
        try
        {
            using var input = new MemoryStream(Convert.FromBase64String(key), writable: false);
            var result = Decode(input, pngOnly: true);
            Cache.GetValue(key, _ => new Cached(result)).Source.SetTarget(result);
            return result;
        }
        catch (FormatException ex) { throw new InvalidDataException("Invalid embedded image.", ex); }
    }
}
