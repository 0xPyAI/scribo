using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using static Scribo.Tests.CanvasTests;

namespace Scribo.Tests;

public class ToolkitTests
{
    private static Stroke Stroke(params (double x, double y)[] points) => new(
        new StylusPointCollection(points.Select(p => new StylusPoint(p.x, p.y))));

    [Fact]
    public Task ShapeHintsPreserveOrdinaryInk() => OnSta(() =>
    {
        Assert.Null(ShapeRecognition.Recognize(Stroke((1, 1), (2, 2), (4, 3))));
        Assert.Null(ShapeRecognition.Recognize(Stroke((0, 0), (20, 42), (19, 4), (52, 30), (45, 18), (65, 38))));
        var line = ShapeRecognition.Recognize(Stroke((0, 0), (31, 1), (61, 2), (120, 1)));
        Assert.Equal(2, line!.StylusPoints.Count);
        var arrow = ShapeRecognition.Recognize(Stroke((0, 0), (55, 1), (100, 0), (82, -10), (99, 2), (83, 9)));
        Assert.Equal(5, arrow!.StylusPoints.Count);
        var box = ShapeRecognition.Recognize(Stroke((1, 2), (120, 1), (121, 85), (0, 87), (1, 0)));
        Assert.Equal(5, box!.StylusPoints.Count);
        Assert.Equal(box.StylusPoints[0].ToPoint(), box.StylusPoints[^1].ToPoint());
        var oval = ShapeRecognition.Recognize(Stroke(Enumerable.Range(0, 37).Select(i =>
            (80 * Math.Cos(i * Math.PI / 18) + Math.Sin(i), 49 * Math.Sin(i * Math.PI / 18))).ToArray()));
        Assert.Equal(49, oval!.StylusPoints.Count);
    });

    [Fact]
    public Task SmartPenAndPartialEraserRoundTrip() => OnSta(() =>
    {
        var overlay = new OverlayWindow();
        var canvas = overlay.inkCanvas;
        overlay.ConfigureTools(new AppSettings { RecognizeShapes = true, PartialEraser = true, EraserDiameter = 12 });
        overlay.SetTool(ToolType.Pen);
        var raw = Stroke((5, 20), (25, 19), (41, 20), (98, 20));
        canvas.Strokes.Add(raw);
        canvas.RaiseEvent(new InkCanvasStrokeCollectedEventArgs(raw));
        Assert.Equal(2, overlay.CaptureSession().Desktop.Strokes[0].Points.Length);
        overlay.SetTool(ToolType.Eraser);
        Assert.Equal(InkCanvasEditingMode.EraseByPoint, canvas.EditingMode);
        Assert.Equal(12, canvas.EraserShape.Width);
        canvas.Strokes.Erase(new Point[] { new(50, 2), new(50, 40) }, canvas.EraserShape);
        canvas.RaiseEvent(new RoutedEventArgs(InkCanvas.StrokeErasedEvent));
        Assert.Equal(2, overlay.CaptureSession().Desktop.Strokes.Count);
        overlay.Undo();
        Assert.Single(canvas.Strokes);
        overlay.Undo();
        Assert.Empty(canvas.Strokes);
        overlay.Close();
    });

    [Fact]
    public Task ReplayDoesNotMutatePageOrSelectionHistory() => OnSta(() =>
    {
        var overlay = new OverlayWindow();
        Assert.False(overlay.StartReplay());
        overlay.LoadSession(ScriboSession.Empty with { Desktop = SessionTests.MixedPage });
        Assert.True(overlay.StartReplay());
        Assert.Equal(0, overlay.inkCanvas.Opacity);
        Assert.Equal(SessionTests.MixedPage.Items.Count, overlay.replayCanvas.Children.Count);
        overlay.SetTool(ToolType.Pen);
        Assert.False(overlay.IsReplaying);
        Assert.Equal(1, overlay.inkCanvas.Opacity);
        Assert.Empty(overlay.replayCanvas.Children);
        Assert.Equal(SessionTests.MixedPage, overlay.CaptureSession().Desktop);
        Assert.False(overlay.HasUnsavedChanges);
        Assert.False(overlay.CanUndo);
        overlay.Close();
    });

    [Fact]
    public Task LensSettingsClampOutOfRangeOptions() => OnSta(() =>
    {
        var overlay = new OverlayWindow();
        overlay.ConfigureTools(new AppSettings { Magnification = 99, LensDiameter = 0 });
        Assert.Equal(8, overlay.Magnification);
        Assert.Equal(120, overlay.LensDiameter);
        Assert.Equal("8× ZOOM", overlay.lensLabel.Text);
        Assert.Equal(56.5, overlay.lensClip.RadiusX);
        overlay.Close();
    });

    [Fact]
    public void HexAndAlphaParsing()
    {
        Assert.True(MainWindow.TryHex("#1188EE", out var color));
        Assert.Equal(Color.FromRgb(17, 136, 238), color);
        Assert.True(MainWindow.TryHex("801188ee", out var translucent));
        Assert.Equal(128, translucent.A);
        Assert.False(MainWindow.TryHex("001188EE", out _));
        Assert.False(MainWindow.TryHex("Scribo", out _));
    }

    [Fact]
    public void CropBoundsScaleWithoutIncludingOutsidePixels()
    {
        Assert.Equal(new Int32Rect(0, 50, 500, 400),
            RegionWindow.ToPixels(new Rect(-20, 40, 420, 320), new Size(1280, 720), 1600, 900));
        Assert.Equal(new Int32Rect(0, 0, 1920, 1080),
            RegionWindow.ToPixels(new Rect(0, 0, 1280, 720), new Size(1280, 720), 1920, 1080));
    }

    private sealed class Clock : TimeProvider
    {
        public long Seconds { get; set; }
        public override long GetTimestamp() => Seconds;
        public override long TimestampFrequency => 1;
    }

    [Fact]
    public void TimerPauseBreakAndSleep()
    {
        var time = new Clock();
        var clock = new PresentationClock(time);
        clock.Start(TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(1));
        time.Seconds = 80;
        clock.TogglePause();
        time.Seconds = 200;
        Assert.Contains("00:40", clock.Message);
        clock.TogglePause();
        time.Seconds += 45;
        Assert.True(clock.Update());
        Assert.Contains("Break", clock.Message);
        Assert.Contains("00:55", clock.Message);
        time.Seconds += 1000;
        Assert.True(clock.Update());
        Assert.True(clock.Finished);
        Assert.False(clock.Update());
        clock.Stop();
        Assert.Empty(clock.Message);
    }

    [Fact]
    public void QuickSaveNeverReplacesAnExistingCapture()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            string file = Path.Combine(directory.FullName, "quick.png");
            File.WriteAllText(file, "existing");
            Assert.Throws<IOException>(() => AtomicFile.Write(file, s => s.WriteByte(1), overwrite: false));
            Assert.Equal("existing", File.ReadAllText(file));
            Assert.Single(directory.GetFiles());
        }
        finally { directory.Delete(true); }
    }
}
