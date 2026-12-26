using System.IO;
using System.Windows;
using System.Windows.Controls;
using static Scribo.Tests.CanvasTests;

namespace Scribo.Tests;

public sealed class LibraryTests : IDisposable
{
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory();
    private SessionLibrary Library => new(_temp.FullName);
    public void Dispose() => _temp.Delete(true);

    [Fact]
    public async Task RecoveryStaysSeparateAndCanBeRestoredAfterRestart()
    {
        var library = Library;
        var journal = new RecoveryJournal(library);
        string original = Path.Combine(_temp.FullName, "Original.scribo");
        SessionFile.Write(original, ScriboSession.Empty);
        var edited = ScriboSession.Empty with { Desktop = SessionTests.MixedPage };
        await journal.SaveAsync(edited);
        var startup = Library;
        var draft = Assert.Single(startup.Drafts());
        Assert.True(SessionFile.Read(original).Desktop.IsEmpty);
        var restored = SessionFile.Read(startup.DraftPath(draft.Id));
        Assert.Equal(edited.Desktop.Items, restored.Desktop.Items);
        var reopened = new RecoveryJournal(startup);
        reopened.Adopt(draft.Id);
        await reopened.SaveAsync(restored with { Boards = [SessionTests.MixedPage] });
        Assert.Equal(draft.Id, Assert.Single(startup.Drafts()).Id);
        await reopened.ClearAsync();
        Assert.Empty(startup.Drafts());
        Assert.True(File.Exists(original));
    }

    [Fact]
    public async Task LateSaveCannotResurrectDiscardedDrafts()
    {
        var library = Library;
        var journal = new RecoveryJournal(library);
        var write = journal.SaveAsync(ScriboSession.Empty with { Boards = [SessionTests.MixedPage] });
        var clear = journal.ClearAsync();
        await Task.WhenAll(write, clear);
        Assert.Null(journal.Active);
        Assert.Empty(library.Drafts());
        Assert.False(journal.Busy);
    }

    [Fact]
    public async Task InvalidChangesCannotCorruptThePreviousDraft()
    {
        var library = Library;
        var journal = new RecoveryJournal(library);
        var good = ScriboSession.Empty with { Desktop = SessionTests.MixedPage };
        await journal.SaveAsync(good);
        var path = library.DraftPath(journal.Active!.Value);
        var before = await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<InvalidDataException>(() => journal.SaveAsync(good with { PageIndex = -1 }));
        Assert.Equal(before, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
        await journal.SaveAsync(good with { BoardActive = true });
        Assert.True(SessionFile.Read(path).BoardActive);
    }

    [Fact]
    public Task DraftIncludesInlineEditorWithoutCommittingOrLosingPan() => OnSta(() =>
    {
        var overlay = new OverlayWindow();
        Assert.Null(overlay.RecoverySnapshot());
        overlay.LoadSession(ScriboSession.Empty with { BoardActive = true });
        overlay.SetView(new BoardView(300, 100, 2));
        overlay.ShowInlineTextInput(new Point(30, 40));
        var editor = Assert.IsType<TextBox>(overlay.inkCanvas.Children[0]);
        editor.Text = "Work in progress";
        var data = overlay.RecoverySnapshot()!;
        var note = Assert.IsType<TextNote>(Assert.Single(data.Boards[0].Items));
        Assert.Equal(editor.Text, note.Text);
        Assert.Equal(330, note.Bounds.Left);
        Assert.Equal(140, note.Bounds.Top);
        Assert.Same(editor, overlay.inkCanvas.Children[0]);
        Assert.False(overlay.CanUndo);
        overlay.FinishText(true);
        Assert.Null(overlay.RecoverySnapshot());
        overlay.LoadSession(data, recovered: true);
        Assert.True(overlay.HasUnsavedChanges);
        overlay.MarkSessionSaved(overlay.CaptureSession());
        Assert.False(overlay.HasUnsavedChanges);
        var original = Assert.IsType<Border>(overlay.inkCanvas.Children[0]);
        overlay.ShowInlineTextInput(new Point(0, 0), original);
        Assert.IsType<TextBox>(overlay.inkCanvas.Children[0]).Text = "Replacing";
        var replaced = Assert.IsType<TextNote>(Assert.Single(overlay.RecoverySnapshot()!.Boards[0].Items));
        Assert.Equal("Replacing", replaced.Text);
        Assert.Equal(note.Bounds, replaced.Bounds);
        overlay.FinishText(true);
        Assert.Null(overlay.RecoverySnapshot());
        overlay.Close();
    });

    [Fact]
    public Task RecentSessionsAreLocalDeduplicatedAndBounded() => OnSta(() =>
    {
        var library = Library;
        var preview = ImageData.Encode(CaptureTests.Sample());
        string Name(int i) => Path.Combine(_temp.FullName, $"Page {i}.scribo");
        for (int i = 0; i < 12; i++) library.Remember(Name(i), i + 1, preview);
        library.Remember(Name(8).ToUpperInvariant(), 99, null);
        var list = library.Recent();
        Assert.Equal(SessionLibrary.Limit, list.Count);
        Assert.Equal(99, list[0].Pages);
        Assert.Equal(Name(11), list[1].File);
        Assert.Equal(490, ImageData.FromPng(list[1].Preview!).PixelWidth);
        library.Remember(library.DraftPath(Guid.NewGuid()), 1, preview);
        Assert.Equal(list, library.Recent());
        string keep = Name(5);
        SessionFile.Write(keep, ScriboSession.Empty);
        library.ClearRecent();
        Assert.Empty(library.Recent());
        Assert.True(File.Exists(keep));
    });
}
