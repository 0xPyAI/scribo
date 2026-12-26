using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static Scribo.OverlayWindow;
using static Scribo.Tests.CanvasTests;

namespace Scribo.Tests;

public class BoardTests
{
    internal static Color Pixel(BitmapSource bitmap, int x, int y)
    {
        var p = new byte[4];
        bitmap.CopyPixels(new Int32Rect(x, y, 1, 1), p, 4, 0);
        return Color.FromArgb(p[3], p[2], p[1], p[0]);
    }

    internal static ScriboSession RoundTrip(ScriboSession session)
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(temp.FullName, "drawing.scribo");
            SessionFile.Write(path, session);
            return SessionFile.Read(path);
        }
        finally { temp.Delete(true); }
    }

    [Fact]
    public Task LayerVisibilityOrderAndLockAreRespected() => OnSta(() =>
    {
        var overlay = new OverlayWindow();
        overlay.SetColor(Colors.Red);
        overlay.PlaceBadge(new Point(60, 60));
        Assert.True(overlay.EditLayer(LayerAction.Add, 0));
        overlay.SetColor(Colors.Blue);
        overlay.PlaceBadge(new Point(60, 60));
        Assert.True(overlay.EditLayer(LayerAction.Rename, 1, "Blue"));
        Color Front()
        {
            var page = overlay.CaptureSession().Desktop;
            var bitmap = CanvasVisuals.Render(page, Brushes.Transparent, new Size(100, 100), new DpiScale(1, 1));
            return Pixel(bitmap, 52, 60);
        }
        Assert.Equal(Colors.Blue, Front());
        overlay.EditLayer(LayerAction.Down, 1);
        Assert.Equal(Colors.Red, Front());
        overlay.EditLayer(LayerAction.Hide, 1);
        Assert.Equal(Colors.Blue, Front());
        overlay.EditLayer(LayerAction.Lock, 0);
        Assert.False(overlay.CanEditLayer);
        overlay.ClearCanvas();
        overlay.PlaceBadge(new Point(100, 100));
        Assert.Single(overlay.Layers[0].Items);
        Assert.False(overlay.EditLayer(LayerAction.Delete, 0));
        var saved = RoundTrip(overlay.CaptureSession());
        Assert.Equal(2, saved.Version);
        overlay.LoadSession(saved);
        Assert.True(overlay.Layers[0].Locked);
        Assert.False(overlay.Layers[1].Visible);
        Assert.Equal("Blue", overlay.Layers[0].Name);
        Assert.Equal(Colors.Blue, Front());
        overlay.EditLayer(LayerAction.Hide, 1);
        Assert.Equal(Colors.Red, Front());
        overlay.Undo();
        Assert.Equal(Colors.Blue, Front());
        Assert.False(overlay.HasUnsavedChanges);
        overlay.Close();
    });

    [Fact]
    public Task PageOperationsKeepIndependentHistory() => OnSta(() =>
    {
        var overlay = new OverlayWindow();
        overlay.SetBoardMode(BoardMode.Grid);
        overlay.PlaceBadge(new Point(90, 90));
        Assert.False(overlay.EditPage(PageAction.Delete, 0));
        Assert.True(overlay.EditPage(PageAction.Duplicate, 0));
        Assert.False(overlay.CanUndo);
        overlay.ClearCanvas();
        Assert.True(overlay.EditPage(PageAction.Move, 1, 0));
        Assert.Empty(overlay.inkCanvas.Children);
        overlay.Undo();
        Assert.Single(overlay.inkCanvas.Children);
        Assert.True(overlay.EditPage(PageAction.Select, 1));
        overlay.Undo();
        Assert.Empty(overlay.inkCanvas.Children);
        Assert.True(overlay.EditPage(PageAction.Delete, 1));
        Assert.Single(overlay.inkCanvas.Children);
        Assert.False(overlay.EditPage(PageAction.Move, 0, -1));
        Assert.True(overlay.EditPage(PageAction.Insert, 0));
        Assert.Empty(overlay.inkCanvas.Children);
        Assert.Equal(2, overlay.TotalBoardPages);
        overlay.Close();
    });

    [Fact]
    public Task ZoomAnchorAndPannedEditsSurviveSerialization() => OnSta(() =>
    {
        var overlay = new OverlayWindow();
        overlay.SetBoardMode(BoardMode.Whiteboard);
        overlay.ZoomAt(new Point(90, 55), 2);
        Assert.Equal(45, overlay.View.X);
        Assert.Equal(27.5, overlay.View.Y);
        overlay.SetView(new BoardView(-200, 520, 2));
        Assert.False(overlay.HasUnsavedChanges);
        overlay.SetColor(Colors.Blue);
        overlay.PlaceBadge(new Point(40, 40));
        overlay.SetTool(ToolType.Pen);
        var stroke = new Stroke(new StylusPointCollection { new StylusPoint(12, 66), new StylusPoint(60, 66) });
        overlay.inkCanvas.Strokes.Add(stroke);
        overlay.inkCanvas.RaiseEvent(new InkCanvasStrokeCollectedEventArgs(stroke));
        overlay.ShowInlineTextInput(new Point(10, 85));
        ((TextBox)overlay.inkCanvas.Children[1]).Text = "At the edge";
        overlay.CommitActiveText();
        var session = RoundTrip(overlay.CaptureSession());
        var page = session.Boards[0];
        Assert.Equal(-188, page.Strokes[0].Points[0].X);
        Assert.Equal(586, page.Strokes[0].Points[0].Y);
        Assert.Equal(605, page.Items[1].Bounds.Top);
        Assert.Equal(-174, page.Items[0].Bounds.Left);
        overlay.LoadSession(session);
        Assert.Equal(new BoardView(-200, 520, 2), overlay.View);
        Assert.Equal(26, InkCanvas.GetLeft(overlay.inkCanvas.Children[0]));
        var png = CanvasVisuals.Render(page, Brushes.White, new Size(200, 200), new DpiScale(1, 1));
        Assert.Equal(Colors.Blue, Pixel(png, 66, 80));
        overlay.NextBoardPage();
        Assert.Equal(BoardView.Home, overlay.View);
        overlay.PreviousBoardPage();
        Assert.Equal(page.View, overlay.View);
        overlay.SetView(BoardView.Home);
        Assert.Equal(-174, InkCanvas.GetLeft(overlay.inkCanvas.Children[0]));
        Assert.False(overlay.CanUndo);
        overlay.Close();
    });

    [Fact]
    public void InvalidLayerDataAndViewAreRejected()
    {
        var layer = new DrawingLayer("Ink", true, false, [], []);
        foreach (var page in new[]
        {
            CanvasPage.Empty with { View = new BoardView(0, 0, 0) },
            CanvasPage.Empty with { View = new BoardView(0, 1e9, 2) },
            CanvasPage.Empty with { Layers = [] },
            CanvasPage.Empty with { Layers = [layer with { Name = "  " }] },
            CanvasPage.Empty with { Layers = [.. Enumerable.Repeat(layer, CanvasPage.MaxLayers + 1)] },
            SessionTests.MixedPage with { Layers = [layer] }
        })
            Assert.Throws<InvalidDataException>(() => RoundTrip(ScriboSession.Empty with { Version = 2, Boards = [page] }));
    }
}
