using static Scribo.OverlayWindow;

namespace Scribo;

internal sealed class DrawingDocument(ScriboSession session)
{
    private readonly PageHistory _desktop = new(session.Desktop);
    private readonly List<PageHistory> _boards = session.Boards.Select(page => new PageHistory(page)).ToList();
    private sealed record Sheet(Guid Id, string Name, PageHistory History);
    private readonly List<Sheet> _windows = (session.Windows ?? [])
        .Select(w => new Sheet(w.Id, w.Name, new PageHistory(w.Page))).ToList();
    private Sheet? _selected;
    private ScriboSession _saved = session;
    private bool _recovered;

    public BoardMode Mode { get; private set; } = session.BoardActive ? session.BoardStyle : BoardMode.Transparent;
    public BoardMode BoardStyle { get; private set; } = session.BoardStyle;
    public BoardSplitMode Layout { get; set; } = session.Layout;
    public int PageIndex { get; private set; } = session.PageIndex;
    public int PageCount => _boards.Count;
    public PageHistory Active => Mode == BoardMode.Transparent ? _selected?.History ?? _desktop : _boards[PageIndex];
    internal Guid? SelectedWindow => _selected?.Id;
    internal string? WindowName => _selected?.Name;
    internal IEnumerable<(Guid Id, string Name)> WindowNames => _windows.Select(w => (w.Id, w.Name));

    // Viewing another page alone should never trigger a save prompt.
    public bool HasChanges
    {
        get
        {
            if (_recovered || _desktop.DiffersFrom(_saved.Desktop) || _boards.Count != _saved.Boards.Length) return true;
            if (_windows.Count != (_saved.Windows?.Count ?? 0)) return true;
            for (int i = 0; i < _windows.Count; i++)
            {
                var window = _windows[i];
                var saved = _saved.Windows![i];
                if (window.Id != saved.Id || window.Name != saved.Name || window.History.DiffersFrom(saved.Page)) return true;
            }
            for (int i = 0; i < _boards.Count; i++)
                if (_boards[i].DiffersFrom(_saved.Boards[i])) return true;
            return (BoardStyle != _saved.BoardStyle || Layout != _saved.Layout) &&
                _boards.Any(board => !board.Current.IsEmpty);
        }
    }

    public ScriboSession Snapshot(CanvasPage? edit = null)
    {
        CanvasPage Capture(PageHistory page) => edit != null && ReferenceEquals(page, Active)
            ? page.Snapshot().ReplaceContents(page.LayerIndex, edit) : page.Snapshot();
        var data = new ScriboSession(1, Capture(_desktop), [.. _boards.Select(Capture)],
            PageIndex, Mode != BoardMode.Transparent, BoardStyle, Layout)
        {
            Windows = _windows.Count == 0 ? null :
                [.. _windows.Select(w => new WindowSheet(w.Id, w.Name, Capture(w.History)))]
        };
        return data.WithFormatVersion();
    }

    internal Guid AddWindow(string name)
    {
        if (_windows.Count >= SessionFile.MaxWindows || string.IsNullOrWhiteSpace(name) || name.Length > 60)
            throw new InvalidOperationException("Use a name up to 60 characters and at most 64 window sheets.");
        var added = new Sheet(Guid.NewGuid(), name.Trim(), new PageHistory(CanvasPage.Empty));
        _windows.Add(added);
        return added.Id;
    }

    internal bool SelectWindow(Guid? id, BoardView? origin = null)
    {
        if (Mode != BoardMode.Transparent || origin is BoardView view && (!view.IsValid || view.Zoom != 1)) return false;
        var sheet = id == null ? null : _windows.FirstOrDefault(w => w.Id == id);
        if (id != null && sheet == null) return false;
        if (_selected == sheet && (origin == null || sheet == null || sheet.History.View == origin)) return false;
        _selected = sheet;
        if (sheet != null && origin.HasValue) sheet.History.View = origin.Value;
        return true;
    }

    internal void RemoveWindow(Guid id)
    {
        if (_selected?.Id == id) _selected = null;
        _windows.RemoveAll(w => w.Id == id);
    }

    public CanvasPage BoardAt(int index) => _boards[index].Snapshot();

    public bool GoTo(int index)
    {
        if ((uint)index >= _boards.Count) return false;
        SetMode(BoardStyle);
        PageIndex = index;
        return true;
    }

    public bool Duplicate(int index)
    {
        if ((uint)index >= _boards.Count || _boards.Count >= SessionFile.MaxBoards) return false;
        _boards.Insert(index + 1, new PageHistory(BoardAt(index)));
        return GoTo(index + 1);
    }

    public bool Move(int index, int target)
    {
        if ((uint)index >= _boards.Count || (uint)target >= _boards.Count || target == index) return false;
        var page = _boards[index];
        _boards.RemoveAt(index);
        _boards.Insert(target, page);
        return GoTo(target);
    }

    public bool Delete(int index)
    {
        if (_boards.Count <= 1 || (uint)index >= _boards.Count) return false;
        _boards.RemoveAt(index);
        return GoTo(Math.Min(index, _boards.Count - 1));
    }

    public void MarkRecovered() => _recovered = true;

    public void MarkSaved(ScriboSession saved)
    {
        _recovered = false;
        _saved = saved;
    }

    public void SetMode(BoardMode mode)
    {
        Mode = mode;
        if (mode != BoardMode.Transparent) BoardStyle = mode;
    }

    public bool ChangePage(int offset, bool insert = false)
    {
        if (Mode == BoardMode.Transparent) return false;
        int target = PageIndex + offset;
        if (target < 0 || target > _boards.Count) return false;
        if (insert || target == _boards.Count)
        {
            if (_boards.Count == SessionFile.MaxBoards) return false;
            _boards.Insert(target, new PageHistory(CanvasPage.Empty));
        }
        PageIndex = target;
        return true;
    }
}
