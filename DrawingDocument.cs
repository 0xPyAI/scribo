using static Scribo.OverlayWindow;

namespace Scribo;

internal sealed class DrawingDocument(ScriboSession session)
{
    private readonly PageHistory _desktop = new(session.Desktop);
    private readonly List<PageHistory> _boards = session.Boards.Select(page => new PageHistory(page)).ToList();
    private ScriboSession _saved = session;

    public BoardMode Mode { get; private set; } = session.BoardActive ? session.BoardStyle : BoardMode.Transparent;
    public BoardMode BoardStyle { get; private set; } = session.BoardStyle;
    public BoardSplitMode Layout { get; set; } = session.Layout;
    public int PageIndex { get; private set; } = session.PageIndex;
    public int PageCount => _boards.Count;
    public PageHistory Active => Mode == BoardMode.Transparent ? _desktop : _boards[PageIndex];

    // Viewing another page alone should never trigger a save prompt.
    public bool HasChanges
    {
        get
        {
            if (_desktop.Current != _saved.Desktop || _boards.Count != _saved.Boards.Length) return true;
            for (int i = 0; i < _boards.Count; i++)
                if (_boards[i].Current != _saved.Boards[i]) return true;
            return (BoardStyle != _saved.BoardStyle || Layout != _saved.Layout) &&
                _boards.Any(board => !board.Current.IsEmpty);
        }
    }

    public ScriboSession Snapshot() => new(ScriboSession.CurrentVersion, _desktop.Current,
        [.. _boards.Select(page => page.Current)], PageIndex, Mode != BoardMode.Transparent, BoardStyle, Layout);

    public void MarkSaved(ScriboSession saved) => _saved = saved;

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
