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
[JsonDerivedType(typeof(Picture), "image")]
internal abstract record CanvasItem(ItemBounds Bounds, uint Color);

internal sealed record Picture(ItemBounds Bounds, string Png) : CanvasItem(Bounds, 0);

internal sealed record TextNote(ItemBounds Bounds, uint Color, string Text, string Font,
    double FontSize, bool Bold, bool Italic, bool Underline) : CanvasItem(Bounds, Color);

internal sealed record StepBadge(ItemBounds Bounds, uint Color, int Number) : CanvasItem(Bounds, Color);

internal sealed record FilledShape(ItemBounds Bounds, uint Color, bool Ellipse, double Thickness)
    : CanvasItem(Bounds, Color);

internal sealed record DrawingLayer(string Name, bool Visible, bool Locked,
    ImmutableList<InkStroke> Strokes, ImmutableList<CanvasItem> Items)
{
    public CanvasPage Contents(int nextBadge) => new(Strokes, Items, nextBadge);
}

internal sealed record CanvasPage(ImmutableList<InkStroke> Strokes, ImmutableList<CanvasItem> Items, int NextBadge)
{
    public static CanvasPage Empty { get; } = new([], [], 1);
    public const int MaxLayers = 32;

    // A plain page keeps its original format. A multi-layer page stores all drawing
    // content in bottom-to-top order in Layers, leaving the two root arrays empty.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableList<DrawingLayer>? Layers { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BoardView? View { get; init; }

    [JsonIgnore]
    public ImmutableList<DrawingLayer> AllLayers => Layers ??
        [new DrawingLayer("Layer 1", true, false, Strokes, Items)];

    internal IEnumerable<Picture> Pictures() =>
        Layers == null ? Items.OfType<Picture>() : Layers.SelectMany(l => l.Items).OfType<Picture>();

    public CanvasPage Contents(int index) => Layers == null ? this : Layers[index].Contents(NextBadge);

    public CanvasPage ReplaceContents(int index, CanvasPage edit)
    {
        if (Layers == null) return edit with { View = View };
        var layer = Layers[index];
        if (!layer.Visible || layer.Locked) return this;
        var updated = layer with { Strokes = edit.Strokes, Items = edit.Items };
        return this with { Layers = Layers.SetItem(index, updated), NextBadge = edit.NextBadge };
    }

    [JsonIgnore]
    public bool IsEmpty => Strokes.Count == 0 && Items.Count == 0 &&
        (Layers == null || Layers.All(layer => layer.Strokes.Count == 0 && layer.Items.Count == 0));
}

internal sealed class PageHistory
{
    internal const int Capacity = 100;
    private readonly LinkedList<CanvasPage> _undo = new();
    private readonly Stack<CanvasPage> _redo = new();

    public PageHistory(CanvasPage initial)
    {
        Current = initial;
        View = initial.View ?? BoardView.Home;
        LayerIndex = initial.Layers?.FindLastIndex(layer => layer.Visible && !layer.Locked) ?? 0;
    }

    public CanvasPage Current { get; private set; }
    public BoardView View { get; set; }
    private int _layerIndex;
    public int LayerIndex
    {
        get => Math.Clamp(_layerIndex, 0, (Current.Layers?.Count ?? 1) - 1);
        set => _layerIndex = Math.Max(0, value);
    }
    public CanvasPage Snapshot() => (Current.View ?? BoardView.Home) == View ? Current :
        Current with { View = View == BoardView.Home ? null : View };
    public bool DiffersFrom(CanvasPage saved) =>
        Current != (Current.View == saved.View ? saved : saved with { View = Current.View });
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
