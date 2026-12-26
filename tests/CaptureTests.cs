using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static Scribo.Tests.BoardTests;
using static Scribo.Tests.CanvasTests;

namespace Scribo.Tests;

public class CaptureTests
{
    internal static BitmapSource Sample()
    {
        var visual = new DrawingVisual();
        using (var ctx = visual.RenderOpen())
        {
            ctx.DrawRectangle(Brushes.White, null, new Rect(0, 0, 490, 112));
            ctx.DrawText(new FormattedText("SCRIBO 123", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Arial"), 62, Brushes.Black, 1), new Point(22, 14));
        }
        var bitmap = new RenderTargetBitmap(490, 112, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    [Fact]
    public Task EnglishOcrReadsPixelsOffline() => OnSta(() =>
    {
        Assert.Equal("SCRIBO 123", TextExtraction.Read(Sample()));
    });

    [Fact]
    public Task NewSessionDismissesTransientCaptureHints() => OnSta(() =>
    {
        var overlay = new OverlayWindow();
        overlay.ShowViewHint("A previous capture");
        Assert.Equal(Visibility.Visible, overlay.viewHud.Visibility);
        overlay.LoadSession(ScriboSession.Empty);
        Assert.Equal(Visibility.Collapsed, overlay.viewHud.Visibility);
        Assert.Empty(overlay.viewLabel.Text);
        overlay.Close();
    });

    [Fact]
    public Task RedactionIsBakedIntoSessionWithoutTheOriginal() => OnSta(() =>
    {
        var sample = Sample();
        var editor = new PrivacyEditor(sample);
        editor.Apply(new Int32Rect(0, 0, 410, 112), PrivacyTool.Redact);
        var finished = editor.Finish();
        editor.Undo();
        Assert.Equal(Colors.White, Pixel(editor.Preview, 0, 0));
        Assert.Equal(Colors.Black, Pixel(finished, 0, 0));
        var overlay = new OverlayWindow();
        overlay.InsertPicture(ImageData.Encode(finished), true);
        Assert.Equal(2, overlay.TotalBoardPages);
        Assert.True(overlay.Layers[0].Locked);
        Assert.Equal(1, overlay.LayerIndex);
        Assert.True(overlay.CanEditLayer);
        overlay.PlaceBadge(new Point(20, 30));
        var data = RoundTrip(overlay.CaptureSession());
        var board = data.Boards[1];
        Assert.IsType<StepBadge>(Assert.Single(board.AllLayers[1].Items));
        var saved = ImageData.FromPng(Assert.Single(board.Pictures()).Png);
        Assert.IsNotType<CroppedBitmap>(saved);
        Assert.Null(saved.Metadata);
        Assert.Equal(Colors.White, Pixel(saved, 415, 4));
        for (int y = 0; y < 112; y += 5)
            for (int x = 0; x < 410; x += 5) Assert.Equal(Colors.Black, Pixel(saved, x, y));
        overlay.Undo();
        Assert.Single(overlay.CaptureSession().Boards[1].Pictures());
        overlay.Close();
    });

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public Task PixelEffectsOnlyChangeSelectionAndCanReset(int mode) => OnSta(() =>
    {
        var original = ImageData.Pixels(Sample());
        var edit = new PrivacyEditor(original);
        Assert.False(edit.CanUndo);
        edit.Apply(new Int32Rect(22, 12, 67, 73), (PrivacyTool)mode);
        Assert.True(edit.CanUndo);
        Assert.Equal(Pixel(original, 96, 55), Pixel(edit.Preview, 96, 55));
        Assert.Contains(Enumerable.Range(22, 67), x => Pixel(original, x, 52) != Pixel(edit.Preview, x, 52));
        var first = Pixel(edit.Preview, 42, 52);
        edit.Apply(new Int32Rect(20, 15, 67, 73), PrivacyTool.Redact);
        edit.Undo();
        Assert.Equal(first, Pixel(edit.Preview, 42, 52));
        edit.Reset();
        Assert.False(edit.CanUndo);
        Assert.Equal(Pixel(original, 42, 52), Pixel(edit.Preview, 42, 52));
    });

    [Fact]
    public Task PenStrokesRemainVisibleOverImportedPictures() => OnSta(() =>
    {
        var image = new Picture(new ItemBounds(0, 0, 490, 112), ImageData.Encode(Sample()));
        var line = new InkStroke([new InkPoint(10, 94, 0.5f), new InkPoint(470, 94, 0.5f)],
            0xFFFF0000, 8, 8, false, false, true, false);
        var data = CanvasPage.Empty with { Items = [image], Strokes = [line] };
        var rendering = CanvasVisuals.Render(data, Brushes.Transparent, new Size(490, 112), new DpiScale(1, 1));
        Assert.Equal(Colors.Red, Pixel(rendering, 200, 94));
        Assert.Equal(Colors.White, Pixel(rendering, 200, 108));
    });

    [Fact]
    public Task EmbeddedPicturesSelectResizeUndoAndExport() => OnSta(() =>
    {
        var overlay = new OverlayWindow();
        string png = ImageData.Encode(Sample());
        overlay.InsertPicture(png, false);
        var image = Assert.IsType<Image>(Assert.Single(overlay.inkCanvas.GetSelectedElements()));
        image.Width = 130;
        image.Height = 42;
        InkCanvas.SetLeft(image, 11);
        InkCanvas.SetTop(image, 6);
        var page = CanvasVisuals.ReadPage(overlay.inkCanvas, overlay.CaptureSession().Desktop);
        var picture = Assert.Single(page.Pictures());
        Assert.Equal(new ItemBounds(11, 6, 130, 42), picture.Bounds);
        var data = RoundTrip(overlay.CaptureSession() with { Desktop = page });
        Assert.Equal(2, data.Version);
        Assert.Equal(picture, Assert.Single(data.Desktop.Pictures()));
        var result = CanvasVisuals.Render(data.Desktop, Brushes.Transparent, new Size(190, 80), new DpiScale(1, 1));
        Assert.Equal(Colors.White, Pixel(result, 13, 10));
        Assert.Equal(0, Pixel(result, 155, 10).A);
        Assert.True(overlay.DeleteSelectedStrokes());
        Assert.True(overlay.CaptureSession().Desktop.IsEmpty);
        overlay.Undo();
        Assert.Single(overlay.CaptureSession().Desktop.Pictures());
        overlay.Undo();
        Assert.True(overlay.CaptureSession().Desktop.IsEmpty);
        overlay.Redo();
        Assert.Single(overlay.CaptureSession().Desktop.Pictures());
        overlay.Close();
    });

    [Fact]
    public Task ImageFilesAreDecodedWithoutHoldingTheFileOpen() => OnSta(() =>
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            foreach (var ext in new[] { ".png", ".jpg", ".bmp" })
            {
                string file = Path.Combine(temp.FullName, "source" + ext);
                var data = new DataObject(DataFormats.FileDrop, new[] { file });
                Assert.Equal(file, MainWindow.DroppedImage(data));
                BitmapEncoder writer = ext switch
                {
                    ".jpg" => new JpegBitmapEncoder(),
                    ".png" => new PngBitmapEncoder(),
                    _ => new BmpBitmapEncoder()
                };
                writer.Frames.Add(BitmapFrame.Create(Sample()));
                using (var stream = File.Create(file)) writer.Save(stream);
                var image = ImageData.Load(file);
                File.Delete(file);
                Assert.True(image.IsFrozen);
                Assert.Equal(490, image.PixelWidth);
                var part = ImageData.Pixels(image, new Int32Rect(12, 3, 20, 80));
                Assert.Equal(20, part.PixelWidth);
                Assert.Equal(80, part.PixelHeight);
            }
            Assert.Null(MainWindow.DroppedImage(new DataObject(DataFormats.FileDrop, new[] { "a.png", "b.png" })));
            Assert.Null(MainWindow.DroppedImage(new DataObject(DataFormats.FileDrop, new[] { "a.svg" })));
        }
        finally { temp.Delete(true); }
    });

    [Fact]
    public Task InvalidPicturesCannotReplaceTheDrawing() => OnSta(() =>
    {
        var bad = new Picture(new ItemBounds(0, 0, 3, 4), "not a png");
        var page = CanvasPage.Empty with { Items = [bad] };
        Assert.Throws<InvalidDataException>(() => RoundTrip(ScriboSession.Empty with { Version = 2, Boards = [CanvasPage.Empty, page] }));
        Assert.Throws<InvalidDataException>(() => ImageData.FromPng("AQID"));
        Assert.Throws<InvalidDataException>(() => RoundTrip(ScriboSession.Empty with { Desktop = page }));
    });
}
