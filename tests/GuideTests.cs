using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static Scribo.Tests.CanvasTests;

namespace Scribo.Tests;

public class GuideTests
{
    [Fact]
    public void OnlyFreshClicksInsideTheAreaAreRecorded()
    {
        var pointer = new GuidePointer();
        Assert.Null(pointer.Sample(true, false, true, 100));
        Assert.Null(pointer.Sample(false, false, true, 150));
        Assert.Null(pointer.Sample(true, false, false, 200));
        Assert.Null(pointer.Sample(true, false, true, 300));
        Assert.Null(pointer.Sample(false, false, true, 400));
        Assert.Equal(GuideClick.Left, pointer.Sample(true, false, true, 500));
        Assert.Null(pointer.Sample(false, false, true, 510));
        Assert.Null(pointer.Sample(true, false, true, 620));
        Assert.Null(pointer.Sample(true, false, true, 1500));
        Assert.Null(pointer.Sample(false, false, false, 1700));
        Assert.Null(pointer.Sample(false, true, false, 1800));
        Assert.Null(pointer.Sample(false, true, true, 2100));
        Assert.Null(pointer.Sample(false, false, true, 2250));
        Assert.Equal(GuideClick.Right, pointer.Sample(false, true, true, 2300));
    }

    [Fact]
    public async Task GuideQueuePreservesClickOrderAndBoundsWork()
    {
        BitmapSource? bitmap = null;
        await OnSta(() => bitmap = CaptureTests.Sample());
        var guide = new GuideSession();
        Assert.True(guide.Enqueue(bitmap!, new Point(49, 12), GuideClick.Left));
        Assert.True(guide.Enqueue(bitmap!, new Point(245, 24), GuideClick.Right));
        Assert.True(guide.Enqueue(bitmap!, new Point(392, 85), GuideClick.Left));
        Assert.False(guide.Enqueue(bitmap!, new Point(0, 0), GuideClick.Left));
        await guide.FinishAsync();
        Assert.Null(guide.Problem);
        Assert.Equal(3, guide.Count);
        Assert.Equal(new[] { 0.1, 0.5, 0.8 }, guide.Steps.Select(s => s.X));
        Assert.StartsWith("Right-click", guide.Steps[1].Caption);
        var crop = guide.Steps[0].AroundClick();
        Assert.Equal(240, crop.PixelWidth);
        Assert.Equal(52, crop.PixelHeight);
    }

    [Fact]
    public Task HtmlContainsOnlyReviewedImagesAndEscapedText() => OnSta(() =>
    {
        var first = GuideStep.Create(CaptureTests.Sample(), new Point(24, 21), GuideClick.Left);
        var editor = new PrivacyEditor(ImageData.FromPng(first.Image));
        editor.Apply(new Int32Rect(0, 0, 489, 100), PrivacyTool.Redact);
        var reviewed = first with
        {
            Image = ImageData.Encode(editor.Finish()),
            Caption = "Click <Send> & 'Post'",
            X = 0.125
        };
        var temp = Directory.CreateTempSubdirectory();
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var output = Path.Combine(temp.FullName, "Guide.html");
            GuideFile.Write(output, "A <script>alert(1)</script> test", [reviewed]);
            var html = File.ReadAllText(output);
            Assert.Contains("&lt;script&gt;", html);
            Assert.DoesNotContain("<script>", html);
            Assert.Contains("&lt;Send&gt; &amp;", html);
            Assert.Contains("left:12.500%", html);
            Assert.Contains("data:image/png;base64," + reviewed.Image, html);
            Assert.DoesNotContain(first.Image, html);
            Assert.DoesNotContain("https:", html);
            Assert.Throws<InvalidDataException>(() => GuideFile.Write(output, "Injected", [reviewed with { Image = "iVBORw0KGgo\"" }]));
            Assert.Throws<InvalidDataException>(() => GuideFile.Write(output, "Outside", [reviewed with { X = double.NaN }]));
            Assert.Throws<InvalidDataException>(() => GuideFile.Write(output, "Empty", []));
            Assert.Equal(html, File.ReadAllText(output));
            Assert.Single(temp.GetFiles());
        }
        finally { CultureInfo.CurrentCulture = culture; temp.Delete(true); }
    });

    [Fact]
    public Task GuideResizesLargeScreensAndKeepsMarkersProportional() => OnSta(() =>
    {
        var wide = new RenderTargetBitmap(2400, 1200, 96, 96, PixelFormats.Pbgra32);
        wide.Freeze();
        var step = GuideStep.Create(wide, new Point(1800, 300), GuideClick.Right);
        var bitmap = ImageData.FromPng(step.Image);
        Assert.Equal(1920, bitmap.PixelWidth);
        Assert.Equal(960, bitmap.PixelHeight);
        Assert.Equal(0.75, step.X);
        Assert.Equal(0.25, step.Y);
        Assert.Throws<InvalidDataException>(() => GuideStep.Create(wide, new Point(-1, 0), GuideClick.Left));
    });
}
