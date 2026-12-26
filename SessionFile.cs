using System.Collections.Immutable;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using static Scribo.OverlayWindow;

namespace Scribo;

internal sealed record WindowSheet(Guid Id, string Name, CanvasPage Page);

internal sealed record ScriboSession(int Version, CanvasPage Desktop, ImmutableArray<CanvasPage> Boards,
    int PageIndex, bool BoardActive, BoardMode BoardStyle, BoardSplitMode Layout)
{
    public const int CurrentVersion = 3;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableList<WindowSheet>? Windows { get; init; }
    public static ScriboSession Empty { get; } = new(1, CanvasPage.Empty, [CanvasPage.Empty],
        0, false, BoardMode.Whiteboard, BoardSplitMode.Full);

    internal bool SameSnapshot(ScriboSession? other) => other != null &&
        (this with { Boards = other.Boards, Windows = other.Windows }) == other &&
        Boards.SequenceEqual(other.Boards) && (Windows ?? []).SequenceEqual(other.Windows ?? []);

    internal IEnumerable<CanvasPage> Pages() => Boards.Prepend(Desktop).Concat((Windows ?? []).Select(w => w.Page));

    internal ScriboSession WithFormatVersion() => this with
    {
        Version = Windows != null ? CurrentVersion :
            Boards.Prepend(Desktop).Any(page => page.View != null || page.Layers != null ||
                page.Items.Any(item => item is Picture)) ? 2 : 1
    };
}

internal static class SessionFile
{
    internal const int MaxBytes = 64 * 1024 * 1024;
    internal const int MaxBoards = 500;
    internal const int MaxWindows = 64;
    private const int MaxItems = 50_000;
    private const int MaxPoints = 1_000_000;
    internal const int MaxTextLength = 100_000;
    private const int MaxCoordinate = 1_000_000;

    // Deserialize only data. Never load XAML, a font URI, or an arbitrary CLR type from a file.
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 16,
        Converters = { new JsonStringEnumConverter<BoardMode>(), new JsonStringEnumConverter<BoardSplitMode>() }
    };

    public static ScriboSession Read(string path)
    {
        using var input = File.OpenRead(path);
        CheckSize(input);
        try
        {
            var data = JsonSerializer.Deserialize<ScriboSession>(input, Options)
                ?? throw new InvalidDataException("The session is empty.");
            Validate(data);
            return data;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            throw new InvalidDataException("This is not a valid Scribo session.", ex);
        }
    }

    public static void Write(string path, ScriboSession data)
    {
        Validate(data);
        AtomicFile.Write(path, stream =>
        {
            JsonSerializer.Serialize(stream, data, Options);
            CheckSize(stream);
        });
    }

    private static void CheckSize(Stream stream)
    {
        if (stream.Length > MaxBytes)
            throw new InvalidDataException("Scribo sessions are limited to 64 MB.");
    }

    private static void Validate(ScriboSession data)
    {
        if (data.Version is < 1 or > ScriboSession.CurrentVersion)
            throw new InvalidDataException($"Unsupported Scribo session version {data.Version}.");
        if (data.Boards.IsDefaultOrEmpty || data.Boards.Length > MaxBoards ||
            data.PageIndex < 0 || data.PageIndex >= data.Boards.Length ||
            !Enum.IsDefined(data.BoardStyle) || data.BoardStyle == BoardMode.Transparent || !Enum.IsDefined(data.Layout))
            throw new InvalidDataException("Invalid board layout or page number.");

        if (data.Windows is { } windows && (data.Version < 3 || windows.Count is < 1 or > MaxWindows ||
            windows.Any(w => w == null || w.Id == Guid.Empty || string.IsNullOrWhiteSpace(w.Name) ||
                w.Name.Length > 60 || w.Page?.View is { Zoom: not 1 }) ||
            windows.Select(w => w.Id).Distinct().Count() != windows.Count))
            throw new InvalidDataException("Invalid window annotations.");
        int items = 0, points = 0;
        foreach (var page in data.Pages())
        {
            if (page == null || page.NextBadge is < 1 or > 1_000_000)
                throw new InvalidDataException("Invalid page or badge number.");
            if (page.View is BoardView view && (!view.IsValid || ReferenceEquals(page, data.Desktop)) ||
                page.Layers != null && (page.Layers.Count is < 1 or > CanvasPage.MaxLayers ||
                    page.Strokes.Count != 0 || page.Items.Count != 0) ||
                data.Version == 1 && (page.View != null || page.Layers != null))
                throw new InvalidDataException("Invalid page view or layer stack.");

            foreach (var layer in page.AllLayers)
            {
                if (layer == null || string.IsNullOrWhiteSpace(layer.Name) || layer.Name.Length > 60)
                    throw new InvalidDataException("Invalid drawing layer.");
                items += layer.Strokes.Count + layer.Items.Count;
                if (items > MaxItems)
                    throw new InvalidDataException("A session can contain up to 50,000 annotations.");

                foreach (var stroke in layer.Strokes)
                {
                    if (stroke == null || stroke.Points.IsDefaultOrEmpty ||
                        stroke.Width is not (>= 0.01 and <= 1000) || stroke.Height is not (>= 0.01 and <= 1000))
                        throw new InvalidDataException("Invalid ink stroke.");
                    points += stroke.Points.Length;
                    if (points > MaxPoints)
                        throw new InvalidDataException("A session can contain up to one million ink points.");
                    foreach (var p in stroke.Points)
                    {
                        if (!Coordinate(p.X) || !Coordinate(p.Y) || p.Pressure is not (>= 0 and <= 1))
                            throw new InvalidDataException("Invalid ink point.");
                    }
                }

                foreach (var item in layer.Items)
                {
                    if (item == null || !ValidItem(item) || item is Picture && data.Version < 2)
                        throw new InvalidDataException("Invalid drawing object.");
                }
            }
        }
        CheckPictures(data, []);
    }

    internal static void CheckPictures(ScriboSession data, IEnumerable<Picture> added)
    {
        long pixels = 0, bytes = 0;
        foreach (var picture in data.Pages().SelectMany(page => page.Pictures()).Concat(added))
        {
            pixels += ImageData.PixelCount(picture.Png);
            bytes += picture.Png.Length;
            if (pixels > 64_000_000 || bytes > 50 * 1024 * 1024)
                throw new InvalidDataException("This session has too many images. Use a smaller image or start a new session.");
        }
    }

    private static bool Coordinate(double value) => Math.Abs(value) <= MaxCoordinate;

    private static bool ValidItem(CanvasItem item)
    {
        var bounds = item.Bounds;
        if (!Coordinate(bounds.Left) || !Coordinate(bounds.Top) ||
            bounds.Width is not (null or >= 0 and <= MaxCoordinate) ||
            bounds.Height is not (null or >= 0 and <= MaxCoordinate)) return false;

        return item switch
        {
            Picture picture => bounds.Width is > 0 && bounds.Height is > 0 && picture.Png.Length > 0,
            TextNote note => note.Text.Length is > 0 and <= MaxTextLength &&
                note.FontSize is >= 1 and <= 1000 &&
                note.Font is "Segoe UI" or "Arial" or "Calibri" or "Consolas" or "Comic Sans MS" or
                    "Impact" or "Times New Roman" or "Georgia" or "Trebuchet MS" or "Verdana",
            StepBadge badge => badge.Number is >= 1 and <= 1_000_000 &&
                bounds.Width != null && bounds.Height != null,
            FilledShape shape => shape.Thickness is > 0 and <= 1000 &&
                bounds.Width != null && bounds.Height != null,
            _ => false
        };
    }
}
