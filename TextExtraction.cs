using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Scribo;

internal static class TextExtraction
{
    // The stable C interface accepts both a model and raw pixels in memory. There
    // is no temporary screenshot, language download or external OCR process.
    internal static string Read(BitmapSource image)
    {
        if ((long)image.PixelWidth * image.PixelHeight > ImageData.MaxPixels)
            throw new InvalidOperationException("Select a smaller area to recognize text.");
        var gray = new FormatConvertedBitmap(image, PixelFormats.Gray8, null, 0);
        int stride = gray.PixelWidth;
        byte[] pixels = new byte[stride * gray.PixelHeight];
        gray.CopyPixels(pixels, stride, 0);

        using var stream = typeof(TextExtraction).Assembly.GetManifestResourceStream("eng.traineddata")
            ?? throw new InvalidOperationException("The English OCR model is missing.");
        byte[] model = new byte[stream.Length];
        stream.ReadExactly(model);

        var engine = TessBaseAPICreate();
        if (engine == 0) throw new InvalidOperationException("Could not start text recognition.");
        try
        {
            const int lstm = 1;
            if (TessBaseAPIInit5(engine, model, model.Length, "eng", lstm, 0, 0, 0, 0, 0, 0) != 0)
                throw new InvalidOperationException("Could not load the English OCR model.");
            TessBaseAPISetImage(engine, pixels, stride, gray.PixelHeight, 1, stride);
            var result = TessBaseAPIGetUTF8Text(engine);
            if (result == 0) throw new InvalidOperationException("Text recognition failed. Try a smaller area.");
            try { return Marshal.PtrToStringUTF8(result)?.Trim() ?? ""; }
            finally { TessDeleteText(result); }
        }
        finally { TessBaseAPIDelete(engine); }
    }

    private const string Native = "tesseract55";
    private const DllImportSearchPath Search = DllImportSearchPath.SafeDirectories |
        DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.UseDllDirectoryForDependencies;

    [DefaultDllImportSearchPaths(Search), DllImport(Native, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint TessBaseAPICreate();

    [DefaultDllImportSearchPaths(Search), DllImport(Native, CallingConvention = CallingConvention.Cdecl)]
    private static extern void TessBaseAPIDelete(nint handle);

    [DefaultDllImportSearchPaths(Search), DllImport(Native, CallingConvention = CallingConvention.Cdecl)]
    private static extern int TessBaseAPIInit5(nint handle, byte[] data, int size,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string language, int mode, nint configs, int count,
        nint variables, nint values, nuint variableCount, int nonDebugOnly);

    [DefaultDllImportSearchPaths(Search), DllImport(Native, CallingConvention = CallingConvention.Cdecl)]
    private static extern void TessBaseAPISetImage(nint handle, byte[] pixels, int width, int height, int bytesPerPixel, int stride);

    [DefaultDllImportSearchPaths(Search), DllImport(Native, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint TessBaseAPIGetUTF8Text(nint handle);

    [DefaultDllImportSearchPaths(Search), DllImport(Native, CallingConvention = CallingConvention.Cdecl)]
    private static extern void TessDeleteText(nint text);
}
