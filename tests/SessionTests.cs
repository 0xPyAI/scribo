using System.IO;
using static Scribo.OverlayWindow;

namespace Scribo.Tests;

public sealed class SessionTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("ScriboTests-");
    private string PathToFile => Path.Combine(_dir.FullName, "notes.scribo");

    public void Dispose() => _dir.Delete(recursive: true);

    internal static readonly CanvasPage MixedPage = new(
        [new InkStroke([new InkPoint(1, 2, 0.2f), new InkPoint(150, 55, 0.8f)],
            0x78FFE600, 12.5, 12.5, true, true, false, false)],
        [
            new TextNote(new ItemBounds(30, 50, null, null), 0xFF111122, "குறிப்பு\nExample", "Consolas",
                24, true, true, true),
            new StepBadge(new ItemBounds(-4, -7, 28, 28), 0xFFFFCC33, 4),
            new FilledShape(new ItemBounds(100, 70, 60, 80), 0xFF00AACC, true, 5),
            new FilledShape(new ItemBounds(170, 60, 90, 40), 0xFF444444, false, 4)
        ], 5);

    [Fact]
    public void RoundTripPreservesAllPagesAndAnnotationTypes()
    {
        var session = ScriboSession.Empty with
        {
            Desktop = MixedPage,
            Boards = [CanvasPage.Empty, MixedPage],
            BoardActive = true,
            PageIndex = 1,
            BoardStyle = BoardMode.Dots,
            Layout = BoardSplitMode.SplitLeft
        };
        SessionFile.Write(PathToFile, ScriboSession.Empty);
        SessionFile.Write(PathToFile, session);
        var original = File.ReadAllBytes(PathToFile);
        var loaded = SessionFile.Read(PathToFile);
        Assert.Equal(2, loaded.Boards.Length);
        Assert.Equal(5, loaded.Boards[1].NextBadge);
        Assert.Equal(MixedPage.Items, loaded.Desktop.Items);
        Assert.Equal(MixedPage.Strokes[0].Points.ToArray(), loaded.Boards[1].Strokes[0].Points.ToArray());
        Assert.Equal(BoardMode.Dots, loaded.BoardStyle);
        Assert.Equal(BoardSplitMode.SplitLeft, loaded.Layout);
        Assert.True(loaded.BoardActive);
        Assert.Equal(1, loaded.PageIndex);
        SessionFile.Write(PathToFile, loaded);
        Assert.Equal(original, File.ReadAllBytes(PathToFile));
        Assert.Single(_dir.GetFiles());
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{")]
    [InlineData("{}")]
    [InlineData("{\"version\":1,\"desktop\":null}")]
    public void MalformedInputIsRejected(string json)
    {
        File.WriteAllText(PathToFile, json);
        Assert.Throws<InvalidDataException>(() => SessionFile.Read(PathToFile));
    }

    [Theory]
    [InlineData("\"version\":1", "\"version\":5")]
    [InlineData("\"pageIndex\":0", "\"pageIndex\":2")]
    [InlineData("\"Whiteboard\"", "\"Transparent\"")]
    [InlineData("\"Full\"", "99")]
    [InlineData("\"nextBadge\":5", "\"nextBadge\":0")]
    [InlineData("\"Consolas\"", "\"https://example.org/#Font\"")]
    [InlineData("\"pressure\":0.2", "\"pressure\":1.5")]
    [InlineData("\"fontSize\":24", "\"fontSize\":-1")]
    [InlineData("\"$type\":\"text\"", "\"$type\":\"other\"")]
    public void InvalidMetadataAndObjectsAreRejected(string find, string replace)
    {
        SessionFile.Write(PathToFile, ScriboSession.Empty with { Desktop = MixedPage });
        string json = File.ReadAllText(PathToFile);
        Assert.Contains(find, json);
        File.WriteAllText(PathToFile, json.Replace(find, replace));
        Assert.Throws<InvalidDataException>(() => SessionFile.Read(PathToFile));
    }

    [Fact]
    public void FileSizeLimitIsCheckedBeforeParsing()
    {
        using (var file = File.Create(PathToFile)) file.SetLength(SessionFile.MaxBytes + 1);
        var error = Assert.Throws<InvalidDataException>(() => SessionFile.Read(PathToFile));
        Assert.Contains("64 MB", error.Message);
    }

    [Fact]
    public void FailedWritePreservesPreviousFileAndCleansUp()
    {
        SessionFile.Write(PathToFile, ScriboSession.Empty);
        var original = File.ReadAllBytes(PathToFile);
        Assert.Throws<IOException>(() => AtomicFile.Write(PathToFile, stream =>
        {
            stream.WriteByte(7);
            throw new IOException("Simulated full disk");
        }));
        Assert.Equal(original, File.ReadAllBytes(PathToFile));
        Assert.Single(_dir.GetFiles());
    }

    [Fact]
    public void LockedDestinationPreservesOriginalAndCleansUp()
    {
        SessionFile.Write(PathToFile, ScriboSession.Empty);
        using var locked = File.OpenRead(PathToFile);
        var error = Record.Exception(() => SessionFile.Write(PathToFile,
            ScriboSession.Empty with { Desktop = MixedPage }));
        Assert.True(error is IOException or UnauthorizedAccessException);
        Assert.True(SessionFile.Read(PathToFile).Desktop.IsEmpty);
        Assert.Single(_dir.GetFiles());
    }

    [Fact]
    public void PageHistoryIsBoundedAndBranchingDiscardsRedo()
    {
        var history = new PageHistory(CanvasPage.Empty);
        for (int n = 2; n <= PageHistory.Capacity + 3; n++)
            history.Record(CanvasPage.Empty with { NextBadge = n });
        for (int i = 0; i < PageHistory.Capacity; i++) Assert.True(history.Undo());
        Assert.False(history.Undo());
        Assert.Equal(3, history.Current.NextBadge);
        Assert.True(history.Redo());
        history.Record(history.Current);
        Assert.True(history.CanRedo);
        history.Record(MixedPage);
        Assert.False(history.Redo());
    }

    [Fact]
    public void SavedStateFollowsUndoAndSurvivesNavigationAndDelayedSave()
    {
        var doc = new DrawingDocument(ScriboSession.Empty);
        doc.Active.Record(MixedPage);
        var save = doc.Snapshot();
        doc.Active.Record(CanvasPage.Empty);
        doc.MarkSaved(save);
        Assert.True(doc.HasChanges);
        doc.Active.Undo();
        Assert.False(doc.HasChanges);
        doc.SetMode(BoardMode.Whiteboard);
        Assert.False(doc.HasChanges);
        Assert.False(doc.ChangePage(-1));
        doc.ChangePage(1);
        Assert.True(doc.HasChanges);
        doc.Active.Record(MixedPage);
        doc.MarkSaved(doc.Snapshot());
        doc.ChangePage(-1);
        Assert.False(doc.HasChanges);
        doc.ChangePage(1, insert: true);
        Assert.True(doc.Active.Current.IsEmpty);
        Assert.Equal(3, doc.PageCount);
        doc.ChangePage(1);
        Assert.Same(MixedPage, doc.Active.Current);
        doc.SetMode(BoardMode.Transparent);
        Assert.Same(MixedPage, doc.Active.Current);
        Assert.False(doc.ChangePage(1));
    }
}
