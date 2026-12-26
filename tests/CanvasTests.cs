using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using System.IO;
using System.Windows.Threading;
using static Scribo.OverlayWindow;

// WPF shares a process-wide BAML schema cache across all STA dispatchers.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Scribo.Tests;

public class CanvasTests
{
    // Each WPF test runs on an isolated dispatcher without installing global hooks.
    internal static Task OnSta(Action run)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                run();
                done.SetResult();
            }
            catch (Exception ex) { done.SetException(ex); }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        })
        { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    private static void Draw(OverlayWindow overlay)
    {
        var stroke = new Stroke(new StylusPointCollection
        {
            new StylusPoint(3, 4, 0.4f), new StylusPoint(100, 120, 0.9f)
        }, overlay.inkCanvas.DefaultDrawingAttributes.Clone());
        overlay.inkCanvas.Strokes.Add(stroke);
        overlay.inkCanvas.RaiseEvent(new InkCanvasStrokeCollectedEventArgs(stroke));
    }

    private static OverlayWindow WithAnnotations()
    {
        var overlay = new OverlayWindow();
        overlay.LoadSession(ScriboSession.Empty with { Desktop = SessionTests.MixedPage });
        return overlay;
    }

    [Fact]
    public Task ReadmeExampleOpensEditsAndNavigates() => OnSta(() =>
    {
        var file = Path.Combine(AppContext.BaseDirectory, "Quick-start.scribo");
        var overlay = new OverlayWindow();
        overlay.LoadSession(SessionFile.Read(file));
        Assert.Equal(BoardMode.Grid, overlay.CurrentBoardMode);
        Assert.Equal(2, overlay.TotalBoardPages);
        Assert.False(overlay.HasUnsavedChanges);
        overlay.PlaceBadge(new Point(150, 120));
        Assert.True(overlay.HasUnsavedChanges);
        overlay.NextBoardPage();
        Assert.Equal(2, overlay.CurrentBoardPage);
        Assert.False(overlay.CanUndo);
        overlay.PreviousBoardPage();
        overlay.Undo();
        Assert.False(overlay.HasUnsavedChanges);
        overlay.Close();
    });

    [Fact]
    public Task ToolbarOnlyAcceptsOneSessionPerDrop() => OnSta(() =>
    {
        static DataObject Drop(params string[] files) => new(DataFormats.FileDrop, files);
        Assert.Equal("Example.SCRIBO", MainWindow.DroppedSession(Drop("Example.SCRIBO")));
        Assert.Null(MainWindow.DroppedSession(Drop("a.scribo", "b.scribo")));
        Assert.Null(MainWindow.DroppedSession(Drop("a.scribo.png")));
        Assert.Null(MainWindow.DroppedSession(new DataObject(DataFormats.Text, "a.scribo")));
    });

    [Fact]
    public void VisualizerSkipsOrdinaryTypingAndKeepsPresentationKeys()
    {
        foreach (var key in new uint[] { 0x41, 0x5A, 0x31, 0x20, 0xBE, 0x08, 0x0D })
            Assert.False(MainWindow.ShouldShowShortcut(key, false, false, false));
        Assert.True(MainWindow.ShouldShowShortcut(0x50, true, false, false));
        Assert.True(MainWindow.ShouldShowShortcut(0x09, false, true, false));
        Assert.True(MainWindow.ShouldShowShortcut(0x44, false, false, true));
        Assert.True(MainWindow.ShouldShowShortcut(0x74, false, false, false));
        Assert.True(MainWindow.ShouldShowShortcut(0x22, false, false, false));
    }

    [DllImport("user32.dll")]
    private static extern int GetWindowRgn(IntPtr window, IntPtr region);

    [DllImport("gdi32.dll")]
    private static extern bool PtInRegion(IntPtr region, int x, int y);

    [Fact]
    public Task SplitBoardRestrictsNativeHitTestingAndExportsOnlyItsHalf() => OnSta(() =>
    {
        // A real but invisible, non-activating window is required to inspect its Win32 region.
        var overlay = new OverlayWindow
        {
            Opacity = 0,
            ShowActivated = false,
            Topmost = false,
            Left = -32000,
            Top = -32000,
            Width = 800,
            Height = 600
        };
        var hwnd = new WindowInteropHelper(overlay).EnsureHandle();
        var region = NativeMethods.CreateRectRgn(0, 0, 0, 0);
        try
        {
            overlay.Show();
            overlay.SetInteractive(false);
            overlay.Width = 800;
            overlay.Height = 600;
            overlay.UpdateLayout();
            var dpi = VisualTreeHelper.GetDpi(overlay);
            overlay.SetBoardMode(BoardMode.Grid);
            overlay.PlaceBadge(new Point(80, 60));
            foreach (var layout in new[] { BoardSplitMode.SplitLeft, BoardSplitMode.SplitRight })
            {
                overlay.SetBoardSplitMode(layout);
                overlay.UpdateLayout();
                Assert.NotEqual(0, GetWindowRgn(hwnd, region));
                Assert.Equal(layout == BoardSplitMode.SplitLeft, PtInRegion(region, (int)(200 * dpi.DpiScaleX), 10));
                Assert.Equal(layout == BoardSplitMode.SplitRight, PtInRegion(region, (int)(600 * dpi.DpiScaleX), 10));
                var image = overlay.RenderDrawing();
                Assert.Equal((int)Math.Round(400 * dpi.DpiScaleX), image.PixelWidth);
                Assert.Equal((int)Math.Round(600 * dpi.DpiScaleY), image.PixelHeight);
            }
            overlay.SetBoardSplitMode(BoardSplitMode.Full);
            overlay.UpdateLayout();
            Assert.Equal(0, GetWindowRgn(hwnd, region)); // no custom window region
            Assert.Equal((int)Math.Round(800 * dpi.DpiScaleX), overlay.RenderDrawing().PixelWidth);
            Assert.Single(overlay.inkCanvas.Children);
        }
        finally
        {
            NativeMethods.DeleteObject(region);
            overlay.Close();
        }
    });

    [Fact]
    public Task ClearAndRedoRestoreAllTypesAndBadgeSequence() => OnSta(() =>
    {
        var overlay = WithAnnotations();
        Assert.False(overlay.CanUndo);
        var canvas = overlay.inkCanvas;
        Assert.Equal(4, canvas.Children.Count);
        Assert.Single(canvas.Strokes);
        overlay.ClearCanvas();
        Assert.Empty(canvas.Strokes);
        Assert.Empty(canvas.Children);
        Assert.Equal(1, overlay.CaptureSession().Desktop.NextBadge);
        Assert.True(overlay.HasUnsavedChanges);
        overlay.Undo();
        Assert.False(overlay.HasUnsavedChanges);
        Assert.Equal(4, canvas.Children.Count);
        Assert.Single(canvas.Strokes);
        Assert.Equal(5, overlay.CaptureSession().Desktop.NextBadge);
        overlay.Redo();
        Assert.Empty(canvas.Children);
        Assert.Empty(canvas.Strokes);
        overlay.Undo();
        overlay.PlaceBadge(new Point(50, 60));
        Assert.Equal(5, ((Border)canvas.Children[4]).Tag);
        Assert.False(overlay.CanRedo);
        overlay.ResetStepBadgeNumber();
        overlay.PlaceBadge(new Point(100, 60));
        Assert.Equal(1, ((Border)canvas.Children[5]).Tag);
        overlay.Undo();
        overlay.Undo();
        Assert.Equal(6, overlay.CaptureSession().Desktop.NextBadge);
        overlay.Close();
    });

    [Fact]
    public Task EditingExistingTextIsOneCancelableUndoableAction() => OnSta(() =>
    {
        var overlay = WithAnnotations();
        var canvas = overlay.inkCanvas;
        var note = (Border)canvas.Children[0];
        overlay.ShowInlineTextInput(default, note);
        var editor = Assert.IsType<TextBox>(canvas.Children[0]);
        Assert.Equal(SessionFile.MaxTextLength, editor.MaxLength);
        editor.Text = "Discard me";
        overlay.FinishText(cancel: true);
        Assert.Same(note, canvas.Children[0]);
        Assert.False(overlay.CanUndo);
        overlay.ShowInlineTextInput(default, note);
        ((TextBox)canvas.Children[0]).Text = "  Edited text";
        overlay.CommitActiveText();
        var edited = Assert.IsType<TextNote>(overlay.CaptureSession().Desktop.Items[0]);
        var original = Assert.IsType<TextNote>(SessionTests.MixedPage.Items[0]);
        Assert.Equal(original with { Text = "  Edited text" }, edited);
        overlay.Undo();
        Assert.Equal(original, overlay.CaptureSession().Desktop.Items[0]);
        overlay.Redo();
        overlay.ShowInlineTextInput(default, (Border)canvas.Children[0]);
        ((TextBox)canvas.Children[0]).Clear();
        overlay.CommitActiveText();
        Assert.Equal(3, canvas.Children.Count);
        overlay.Undo();
        Assert.Equal(edited, overlay.CaptureSession().Desktop.Items[0]);
        overlay.Close();
    });

    [Fact]
    public Task DesktopAndBoardHaveIndependentHistoryAndEditorsCommitBeforeLeaving() => OnSta(() =>
    {
        var overlay = new OverlayWindow();
        overlay.SetTool(ToolType.Pen);
        Draw(overlay);
        overlay.SetBoardMode(BoardMode.Grid);
        Assert.False(overlay.CanUndo);
        overlay.ShowInlineTextInput(new Point(25, 40));
        ((TextBox)overlay.inkCanvas.Children[0]).Text = "Page 1";
        overlay.AddBoardPage();
        overlay.PlaceBadge(new Point(100, 100));
        overlay.PreviousBoardPage();
        Assert.Equal("Page 1", ((TextBlock)((Border)overlay.inkCanvas.Children[0]).Child).Text);
        overlay.Undo();
        Assert.Empty(overlay.inkCanvas.Children);
        overlay.NextBoardPage();
        Assert.Single(overlay.inkCanvas.Children);
        overlay.SetBoardMode(BoardMode.Transparent);
        Assert.Single(overlay.inkCanvas.Strokes);
        overlay.Undo();
        Assert.Empty(overlay.inkCanvas.Strokes);
        overlay.SetBoardMode(BoardMode.Dots);
        overlay.PreviousBoardPage();
        Assert.True(overlay.CanRedo);
        overlay.Redo();
        Assert.Single(overlay.inkCanvas.Children);
        overlay.Close();
    });

    [Fact]
    public Task LaserTrailsStayOutOfHistoryWhilePermanentInkSurvives() => OnSta(() =>
    {
        var overlay = new OverlayWindow();
        overlay.SetTool(ToolType.Laser);
        Draw(overlay);
        Assert.Single(overlay.laserLayer.Strokes);
        Assert.True(overlay.CaptureSession().Desktop.IsEmpty);
        Assert.False(overlay.CanUndo);
        overlay.IsVanishingLaserEnabled = false;
        Draw(overlay);
        Assert.Single(overlay.CaptureSession().Desktop.Strokes);
        overlay.Undo();
        Assert.Empty(overlay.laserLayer.Strokes);
        overlay.Redo();
        Assert.Single(overlay.inkCanvas.Strokes);
        overlay.Close();
    });

    [Fact]
    public Task DrawingExportIsTransparentAtDeviceResolutionAndCanBeEncodedOffThread() => OnSta(() =>
    {
        var image = CanvasVisuals.Render(SessionTests.MixedPage, Brushes.Transparent,
            new Size(320, 180), new DpiScale(1.5, 1.5));
        Assert.True(image.IsFrozen);
        Assert.Equal(480, image.PixelWidth);
        Assert.Equal(270, image.PixelHeight);
        var pixels = new byte[image.PixelWidth * image.PixelHeight * 4];
        image.CopyPixels(pixels, image.PixelWidth * 4, 0);
        Assert.Equal(0, pixels[^1]);
        Assert.Equal(255, pixels[(10 * image.PixelWidth + 10) * 4 + 3]); // Badge

        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.png");
        try
        {
            Task.Run(() => ScreenCaptureHelper.SaveImage(image, path)).GetAwaiter().GetResult();
            using var input = File.OpenRead(path);
            var png = new PngBitmapDecoder(input, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            Assert.Equal(image.PixelWidth, png.Frames[0].PixelWidth);
            Assert.Equal(image.PixelHeight, png.Frames[0].PixelHeight);
        }
        finally { File.Delete(path); }
    });

    [Fact]
    public Task UndoAndNavigationDoNotChangeTheSelectedTool() => OnSta(() =>
    {
        var overlay = new OverlayWindow();
        overlay.SetTool(ToolType.Pen);
        Draw(overlay);
        overlay.Undo();
        Assert.Equal(InkCanvasEditingMode.Ink, overlay.inkCanvas.EditingMode);
        overlay.SetBoardMode(BoardMode.Whiteboard);
        Assert.Equal(InkCanvasEditingMode.Ink, overlay.inkCanvas.EditingMode);
        overlay.SetTool(ToolType.Eraser);
        overlay.NextBoardPage();
        Assert.Equal(InkCanvasEditingMode.EraseByStroke, overlay.inkCanvas.EditingMode);
        overlay.SetTool(ToolType.Cursor);
        Assert.Equal(InkCanvasEditingMode.None, overlay.inkCanvas.EditingMode);
        overlay.Close();
    });

    [Fact]
    public Task ThicknessDragAndErasingEachTakeOneUndo() => OnSta(() =>
    {
        var overlay = WithAnnotations();
        overlay.SetTool(ToolType.Select);
        var canvas = overlay.inkCanvas;
        canvas.Select(canvas.Strokes);
        for (int i = 1; i <= 12; i++) overlay.SetSize(i, preview: true);
        Assert.False(overlay.CanUndo);
        overlay.CommitSizeChange();
        Assert.True(overlay.CanUndo);
        Assert.Equal(30, overlay.CaptureSession().Desktop.Strokes[0].Width);
        overlay.SetTool(ToolType.Eraser);
        canvas.Strokes.Clear();
        canvas.RaiseEvent(new RoutedEventArgs(InkCanvas.StrokeErasedEvent));
        Assert.Empty(overlay.CaptureSession().Desktop.Strokes);
        overlay.Undo();
        Assert.Equal(30, canvas.Strokes[0].DrawingAttributes.Width);
        overlay.Undo();
        Assert.False(overlay.CanUndo);
        Assert.Equal(12.5, canvas.Strokes[0].DrawingAttributes.Width);
        overlay.Close();
    });

    [Fact]
    public Task MovingInkAndResizingNotesLeavesEarlierSnapshotsIntact() => OnSta(() =>
    {
        var overlay = WithAnnotations();
        var canvas = overlay.inkCanvas;
        var before = overlay.CaptureSession().Desktop;
        var transform = Matrix.Identity;
        transform.Translate(45, 60);
        canvas.Strokes[0].Transform(transform, applyToStylusTip: false);
        InkCanvas.SetLeft(canvas.Children[0], 120);
        ((Border)canvas.Children[0]).Width = 250;
        var after = CanvasVisuals.ReadPage(canvas, before);
        Assert.Equal(46, after.Strokes[0].Points[0].X);
        Assert.Equal(62, after.Strokes[0].Points[0].Y);
        Assert.Equal(120, after.Items[0].Bounds.Left);
        Assert.Equal(250, after.Items[0].Bounds.Width);
        Assert.Equal(1, before.Strokes[0].Points[0].X);
        Assert.Equal(30, before.Items[0].Bounds.Left);
        Assert.Null(before.Items[0].Bounds.Width);
        overlay.Close();
    });

    [Fact]
    public Task BoardExportIncludesPaperAndExcludesLaserTrails() => OnSta(() =>
    {
        var overlay = new OverlayWindow();
        overlay.SetBoardMode(BoardMode.Greenboard);
        overlay.SetTool(ToolType.Laser);
        Draw(overlay);
        var area = new Size(320, 160);
        overlay.drawingSurface.Measure(area);
        overlay.drawingSurface.Arrange(new Rect(area));
        var image = overlay.RenderDrawing();
        var dpi = VisualTreeHelper.GetDpi(overlay);
        Assert.Equal((int)Math.Round(area.Width * dpi.DpiScaleX), image.PixelWidth);
        Assert.Equal((int)Math.Round(area.Height * dpi.DpiScaleY), image.PixelHeight);
        var pixels = new uint[image.PixelWidth * image.PixelHeight];
        image.CopyPixels(pixels, image.PixelWidth * 4, 0);
        Assert.True(pixels.All(pixel => pixel == 0xFF1B4D3E));
        Assert.Single(overlay.laserLayer.Strokes);
        overlay.Close();
    });

    [Fact]
    public Task ClipboardCommandsRecordChangesWithoutUsingTheSystemClipboard() => OnSta(() =>
    {
        var overlay = WithAnnotations();
        var canvas = overlay.inkCanvas;
        var line = canvas.Strokes[0];
        // Use local command bindings to exercise the routed events without touching the user's clipboard.
        canvas.CommandBindings.Add(new CommandBinding(ApplicationCommands.Cut, (_, _) => canvas.Strokes.Clear()));
        canvas.CommandBindings.Add(new CommandBinding(ApplicationCommands.Paste, (_, _) => canvas.Strokes.Add(line)));
        ApplicationCommands.Cut.Execute(null, canvas);
        Assert.Empty(overlay.CaptureSession().Desktop.Strokes);
        ApplicationCommands.Paste.Execute(null, canvas);
        Assert.Single(overlay.CaptureSession().Desktop.Strokes);
        overlay.Undo();
        Assert.Empty(canvas.Strokes);
        overlay.Undo();
        Assert.Single(canvas.Strokes);
        overlay.Close();
    });

    [Fact]
    public Task NoOpFormattingLeavesRedoAvailable() => OnSta(() =>
    {
        var overlay = WithAnnotations();
        overlay.PlaceBadge(new Point(30, 40));
        overlay.Undo();
        var canvas = overlay.inkCanvas;
        overlay.SetTool(ToolType.Select);
        canvas.Select(canvas.Children.Cast<UIElement>().ToList());
        overlay.SetTextFormatting(new FontFamily("Consolas"), 24, true, true, true);
        Assert.False(overlay.CanUndo);
        Assert.True(overlay.CanRedo);
        overlay.SetTextFormatting(new FontFamily("Segoe UI"), 18, false, false, false);
        var page = overlay.CaptureSession().Desktop;
        Assert.Equal("Segoe UI", ((TextNote)page.Items[0]).Font);
        Assert.Equal(SessionTests.MixedPage.Items[1], page.Items[1]);
        Assert.False(overlay.CanRedo);
        overlay.Close();
    });

    [Fact]
    public Task MixedSelectionRecolorsResizesAndDeletesAsSingleEdits() => OnSta(() =>
    {
        var overlay = WithAnnotations();
        overlay.SetTool(ToolType.Select);
        var canvas = overlay.inkCanvas;
        canvas.Select(canvas.Strokes, canvas.Children.Cast<UIElement>().ToList());
        overlay.SetColor(Colors.Salmon);
        var recolored = overlay.CaptureSession().Desktop;
        Assert.All(recolored.Items, item => Assert.Equal(0xFFFA8072u, item.Color));
        Assert.Equal(0x78FA8072u, recolored.Strokes[0].Color);
        overlay.SetSize(12);
        var resized = overlay.CaptureSession().Desktop;
        Assert.Equal(30, resized.Strokes[0].Width);
        Assert.Equal(12, ((FilledShape)resized.Items[2]).Thickness);
        Assert.Equal(24, ((TextNote)resized.Items[0]).FontSize);
        Assert.True(overlay.DeleteSelectedStrokes());
        Assert.True(overlay.CaptureSession().Desktop.IsEmpty);
        overlay.Undo();
        Assert.Equal(resized, overlay.CaptureSession().Desktop);
        overlay.Undo();
        Assert.Equal(recolored, overlay.CaptureSession().Desktop);
        overlay.Undo();
        Assert.False(overlay.HasUnsavedChanges);
        overlay.Redo();
        Assert.Equal(Colors.Salmon, ((SolidColorBrush)((Border)canvas.Children[1]).Background).Color);
        overlay.Close();
    });
}
