using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Scribo;

// Immutable values are shared by history entries and can be saved off the UI thread.
internal readonly record struct InkPoint(double X, double Y, float Pressure);

internal sealed record InkStroke(ImmutableArray<InkPoint> Points, uint Color, double Width,
    double Height, bool Highlighter, bool FitToCurve, bool IgnorePressure, bool RectangularTip);

internal readonly record struct ItemBounds(double Left, double Top, double? Width, double? Height);

[JsonDerivedType(typeof(TextNote), "text")]
[JsonDerivedType(typeof(StepBadge), "badge")]
[JsonDerivedType(typeof(FilledShape), "shape")]
internal abstract record CanvasItem(ItemBounds Bounds, uint Color);

internal sealed record TextNote(ItemBounds Bounds, uint Color, string Text, string Font,
    double FontSize, bool Bold, bool Italic, bool Underline) : CanvasItem(Bounds, Color);

internal sealed record StepBadge(ItemBounds Bounds, uint Color, int Number) : CanvasItem(Bounds, Color);

internal sealed record FilledShape(ItemBounds Bounds, uint Color, bool Ellipse, double Thickness)
    : CanvasItem(Bounds, Color);

internal sealed record CanvasPage(ImmutableList<InkStroke> Strokes, ImmutableList<CanvasItem> Items, int NextBadge)
{
    public static CanvasPage Empty { get; } = new([], [], 1);

    [JsonIgnore]
    public bool IsEmpty => Strokes.Count == 0 && Items.Count == 0;
}

internal sealed class PageHistory
{
    internal const int Capacity = 100;
    private readonly LinkedList<CanvasPage> _undo = new();
    private readonly Stack<CanvasPage> _redo = new();

    public PageHistory(CanvasPage initial) => Current = initial;

    public CanvasPage Current { get; private set; }
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public void Record(CanvasPage page)
    {
        if (page == Current) return;
        _undo.AddLast(Current);
        if (_undo.Count > Capacity) _undo.RemoveFirst();
        _redo.Clear();
        Current = page;
    }

    public bool Undo()
    {
        if (_undo.Last == null) return false;
        _redo.Push(Current);
        Current = _undo.Last.Value;
        _undo.RemoveLast();
        return true;
    }

    public bool Redo()
    {
        if (!_redo.TryPop(out var next)) return false;
        _undo.AddLast(Current);
        Current = next;
        return true;
    }
}
