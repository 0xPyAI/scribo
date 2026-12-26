using System.IO;
using System.Windows;
using System.Windows.Controls;
using static Scribo.OverlayWindow;
using static Scribo.Tests.CanvasTests;
using static Scribo.Tests.BoardTests;

namespace Scribo.Tests;

public class WindowInkTests
{
    [Fact]
    public void LinksArePerWindowAndCanBeReassigned()
    {
        var first = new WindowIdentity(20, 200, 100);
        var second = first with { Handle = 30 };
        Guid a = Guid.NewGuid(), b = Guid.NewGuid();
        var links = new WindowLinks();
        links.Link(a, first);
        links.Link(b, second);
        Assert.Equal(a, links.Find(first));
        Assert.Equal(b, links.Find(second));
        Assert.Null(links.Find(first with { Process = 202 }));
        links.Link(b, first);
        Assert.Null(links.Find(second));
        Assert.False(links.IsLinked(a));
        Assert.Equal(b, links.Find(first));
        links.Unlink(b);
        Assert.False(links.Any);
    }

    [Fact]
    public Task MovingAWindowDoesNotMixInkOrUndoHistory() => OnSta(() =>
    {
        var overlay = new OverlayWindow();
        overlay.PlaceBadge(new Point(34, 34));
        var one = overlay.AddWindowSheet("Demo");
        var two = overlay.AddWindowSheet("Notes");
        overlay.SelectWindowSheet(one, new BoardView(-100, -100, 1));
        overlay.PlaceBadge(new Point(120, 140));
        overlay.SelectWindowSheet(two, new BoardView(-30, 0, 1));
        Assert.False(overlay.CanUndo);
        Assert.Empty(overlay.inkCanvas.Children);
        overlay.PlaceBadge(new Point(89, 50));
        overlay.SetBoardMode(BoardMode.Whiteboard);
        overlay.SelectWindowSheet(one);
        Assert.Empty(overlay.inkCanvas.Children);
        overlay.SetBoardMode(BoardMode.Transparent);
        Assert.Equal(two, overlay.WindowId);
        overlay.Undo();
        Assert.Empty(overlay.inkCanvas.Children);
        overlay.SelectWindowSheet(one, new BoardView(-150, -190, 1));
        Assert.Equal(156, InkCanvas.GetLeft(overlay.inkCanvas.Children[0]));
        Assert.Equal(216, InkCanvas.GetTop(overlay.inkCanvas.Children[0]));
        var save = overlay.CaptureSession();
        Assert.True(save.SameSnapshot(overlay.CaptureSession()));
        overlay.MarkSessionSaved(save);
        overlay.SelectWindowSheet(one, new BoardView(-300, -50, 1));
        Assert.False(overlay.HasUnsavedChanges);
        overlay.SelectWindowSheet(null);
        Assert.Equal(20, InkCanvas.GetLeft(overlay.inkCanvas.Children[0]));
        overlay.SelectWindowSheet(two);
        overlay.Redo();
        Assert.True(overlay.HasUnsavedChanges);
        var data = RoundTrip(overlay.CaptureSession());
        Assert.Equal(3, data.Version);
        Assert.Single(data.Desktop.Items);
        Assert.Single(data.Windows![0].Page.Items);
        Assert.Single(data.Windows[1].Page.Items);
        overlay.LoadSession(data);
        Assert.Null(overlay.WindowId);
        Assert.Equal(2, overlay.WindowNames.Count());
        overlay.SelectWindowSheet(one);
        Assert.Equal("Demo", overlay.SheetName);
        Assert.False(overlay.CanUndo);
        overlay.RemoveWindowSheet(one);
        Assert.Null(overlay.WindowId);
        Assert.True(overlay.HasUnsavedChanges);
        Assert.Single(overlay.WindowNames);
        overlay.Close();
    });

    [Fact]
    public Task WindowOnlySessionsGetARecentPreview() => OnSta(() =>
    {
        var overlay = new OverlayWindow();
        var id = overlay.AddWindowSheet("Demo");
        overlay.SelectWindowSheet(id);
        overlay.InsertPicture(ImageData.Encode(CaptureTests.Sample()), false);
        var data = RoundTrip(overlay.CaptureSession());
        overlay.LoadSession(data);
        Assert.Null(overlay.WindowId);
        var preview = overlay.RecentThumbnail(data);
        Assert.Equal(System.Windows.Media.Colors.White, Pixel(preview, 63, 60));
        overlay.Close();
    });

    [Fact]
    public Task SessionChecksAllWindowContentAndIdentifiers() => OnSta(() =>
    {
        var sheet = new WindowSheet(Guid.NewGuid(), "Example", CanvasPage.Empty);
        var data = ScriboSession.Empty with { Windows = [sheet] };
        Assert.Throws<InvalidDataException>(() => RoundTrip(data));
        data = data.WithFormatVersion();
        Assert.Throws<InvalidDataException>(() => RoundTrip(data with { Windows = [sheet, sheet] }));
        Assert.Throws<InvalidDataException>(() => RoundTrip(data with { Windows = [sheet with { Name = " " }] }));
        var bad = CanvasPage.Empty with { View = new BoardView(0, 0, 2) };
        Assert.Throws<InvalidDataException>(() => RoundTrip(data with { Windows = [sheet with { Page = bad }] }));
        var invalid = CanvasPage.Empty with { NextBadge = 0 };
        Assert.Throws<InvalidDataException>(() => RoundTrip(data with { Windows = [sheet with { Page = invalid }] }));
        var doc = new DrawingDocument(data);
        doc.SelectWindow(sheet.Id);
        Assert.False(doc.HasChanges);
        doc.AddWindow("Second");
        Assert.True(doc.HasChanges);
    });
}
