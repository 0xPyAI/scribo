using System.Collections.Immutable;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Scribo;

public partial class OverlayWindow
{
    private bool _interactive;
    private bool _inkVisible = true;
    private readonly DispatcherTimer _viewTimer = new() { Interval = TimeSpan.FromSeconds(1.8) };
    private Point? _panStart;
    internal bool PanMode { get; private set; }

    internal int LayerIndex => History.LayerIndex;
    internal ImmutableList<DrawingLayer> Layers => History.Current.AllLayers;
    internal bool CanEditLayer => History.Current.Layers == null ||
        History.Current.Layers[LayerIndex] is { Visible: true, Locked: false };

    internal enum LayerAction { Select, Add, Delete, Duplicate, Up, Down, Lock, Hide, Rename }
    internal enum PageAction { Select, Insert, Duplicate, Delete, Move }

    private void InitializeNavigation()
    {
        _viewTimer.Tick += (_, _) => DismissHint();
        drawingSurface.PreviewMouseWheel += (_, e) =>
        {
            if (CurrentBoardMode == BoardMode.Transparent || Keyboard.Modifiers != ModifierKeys.Control) return;
            ZoomAt(e.GetPosition(drawingSurface), e.Delta > 0 ? 1.25 : 0.8);
            e.Handled = true;
        };
        drawingSurface.PreviewMouseDown += (_, e) =>
        {
            if (CurrentBoardMode != BoardMode.Transparent &&
                (e.ChangedButton == MouseButton.Middle || PanMode && e.ChangedButton == MouseButton.Left))
            {
                CommitActiveText();
                CancelShape();
                StopReplay();
                if (drawingSurface.CaptureMouse())
                {
                    _panStart = e.GetPosition(drawingSurface);
                    drawingSurface.Cursor = Cursors.ScrollAll;
                }
                e.Handled = true;
            }
            else if (!CanEditLayer && e.ChangedButton == MouseButton.Left)
            {
                ShowViewHint("This layer is hidden or locked. Open Layers with Ctrl+L.");
                e.Handled = true;
            }
        };
        drawingSurface.PreviewMouseMove += (_, e) =>
        {
            if (_panStart is not Point origin) return;
            var move = e.GetPosition(drawingSurface) - origin;
            world.RenderTransform = new TranslateTransform(move.X, move.Y);
            e.Handled = true;
        };
        drawingSurface.PreviewMouseUp += (_, e) =>
        {
            if (_panStart is not Point origin || e.ChangedButton is not (MouseButton.Middle or MouseButton.Left)) return;
            var move = e.GetPosition(drawingSurface) - origin;
            CancelPan();
            SetView(View.Pan(move));
            e.Handled = true;
        };
        drawingSurface.LostMouseCapture += (_, _) =>
        {
            if (_panStart != null && !drawingSurface.IsMouseCaptured) CancelPan();
        };
    }

    internal void DismissHint()
    {
        _viewTimer.Stop();
        viewHud.Visibility = Visibility.Collapsed;
        viewLabel.Text = "";
    }

    internal void ShowViewHint(string text)
    {
        viewLabel.Text = text;
        viewHud.HorizontalAlignment = CurrentBoardMode == BoardMode.Transparent ? HorizontalAlignment.Center :
            SplitMode switch
            {
                BoardSplitMode.SplitLeft => HorizontalAlignment.Left,
                BoardSplitMode.SplitRight => HorizontalAlignment.Right,
                _ => HorizontalAlignment.Center
            };
        viewHud.Visibility = Visibility.Visible;
        _viewTimer.Stop();
        _viewTimer.Start();
    }

    internal void SetPanMode(bool active)
    {
        CancelPan();
        PanMode = active && CurrentBoardMode != BoardMode.Transparent;
        drawingSurface.Cursor = PanMode ? Cursors.Hand : null;
        drawingSurface.ForceCursor = PanMode;
        if (PanMode) ShowViewHint("Pan mode   ·   drag to move   ·   Esc to exit");
    }

    private void CancelPan()
    {
        _panStart = null;
        world.RenderTransform = Transform.Identity;
        drawingSurface.Cursor = PanMode ? Cursors.Hand : null;
        if (drawingSurface.IsMouseCaptured) drawingSurface.ReleaseMouseCapture();
    }

    internal void ZoomAt(Point anchor, double factor) => SetView(View.ZoomAt(anchor, factor));

    internal void SetView(BoardView view)
    {
        if (!view.IsValid || CurrentBoardMode == BoardMode.Transparent || _panStart != null) return;
        CommitActiveText();
        History.View = view;
        DisplayPage();
        ShowViewHint($"{view.Zoom:P0}   ·   Ctrl+0 to reset");
    }

    internal void FitBoard() => SetView(BoardView.Fit(History.Current, drawingSurface.RenderSize));

    private void UpdateView()
    {
        world.LayoutTransform = View.Zoom == 1 ? Transform.Identity : new ScaleTransform(View.Zoom, View.Zoom);
        boardBackdrop.Background = View.Paper(BoardBrush(CurrentBoardMode));
    }

    private sealed record LayerVisuals(CanvasVisuals.Prepared Active, List<InkCanvas> Below, List<InkCanvas> Above);

    private static LayerVisuals PrepareLayers(PageHistory history)
    {
        var layers = history.Current.AllLayers;
        var result = new LayerVisuals(CanvasVisuals.Prepare(history.Current.Contents(history.LayerIndex), history.View), [], []);
        for (int i = 0; i < layers.Count; i++)
        {
            if (i == history.LayerIndex || !layers[i].Visible) continue;
            var target = i < history.LayerIndex ? result.Below : result.Above;
            target.Add(CanvasVisuals.StaticLayer(layers[i], history.View));
        }
        return result;
    }

    private void RenderLayers(LayerVisuals? prepared = null)
    {
        var visuals = prepared ?? PrepareLayers(History);
        CanvasVisuals.Apply(inkCanvas, visuals.Active);
        lowerLayers.Children.Clear();
        upperLayers.Children.Clear();
        foreach (var layer in visuals.Below) lowerLayers.Children.Add(layer);
        foreach (var layer in visuals.Above) upperLayers.Children.Add(layer);
        ApplyLayerVisibility();
        UpdateView();
    }

    private void ApplyLayerVisibility()
    {
        lowerLayers.Visibility = upperLayers.Visibility = _inkVisible ? Visibility.Visible : Visibility.Hidden;
        inkCanvas.Visibility = _inkVisible && (History.Current.Layers?[LayerIndex].Visible ?? true)
            ? Visibility.Visible : Visibility.Hidden;
        inkCanvas.IsHitTestVisible = _interactive && CanEditLayer;
        inkCanvas.IsEnabled = CanEditLayer;
    }

    internal bool EditLayer(LayerAction action, int index, string? name = null)
    {
        CommitActiveText();
        var layers = Layers;
        if ((uint)index >= layers.Count) return false;
        var current = layers[index];
        switch (action)
        {
            case LayerAction.Select:
                History.LayerIndex = index;
                DisplayPage();
                DocumentChanged?.Invoke();
                return true;
            case LayerAction.Duplicate:
            case LayerAction.Add:
                if (layers.Count >= CanvasPage.MaxLayers) return false;
                if (action == LayerAction.Duplicate) SessionFile.CheckPictures(_document.Snapshot(), current.Items.OfType<Picture>());
                var next = action == LayerAction.Add
                    ? new DrawingLayer($"Layer {layers.Count + 1}", true, false, [], [])
                    : current with { Name = current.Name[..Math.Min(current.Name.Length, 55)] + " copy", Locked = false, Visible = true };
                layers = layers.Insert(++index, next);
                break;
            case LayerAction.Delete:
                if (layers.Count == 1 || current.Locked) return false;
                layers = layers.RemoveAt(index);
                index = Math.Min(index, layers.Count - 1);
                break;
            case LayerAction.Up:
            case LayerAction.Down:
                int target = index + (action == LayerAction.Up ? 1 : -1);
                if ((uint)target >= layers.Count) return false;
                layers = layers.RemoveAt(index).Insert(target, current);
                index = target;
                break;
            case LayerAction.Hide:
                layers = layers.SetItem(index, current with { Visible = !current.Visible });
                break;
            case LayerAction.Lock:
                layers = layers.SetItem(index, current with { Locked = !current.Locked });
                break;
            case LayerAction.Rename:
                name = name?.Trim();
                if (string.IsNullOrEmpty(name) || name.Length > 60 || current.Name == name) return false;
                layers = layers.SetItem(index, current with { Name = name });
                break;
            default: return false;
        }
        History.Record(new CanvasPage([], [], Page.NextBadge) { Layers = layers });
        History.LayerIndex = index;
        DisplayPage();
        DocumentChanged?.Invoke();
        return true;
    }

    internal bool EditPage(PageAction action, int index, int target = 0)
    {
        CommitActiveText();
        if ((uint)index >= _document.PageCount) return false;
        if (action == PageAction.Duplicate) SessionFile.CheckPictures(_document.Snapshot(), _document.BoardAt(index).Pictures());
        bool changed = action switch
        {
            PageAction.Select => _document.GoTo(index),
            PageAction.Move => _document.Move(index, target),
            PageAction.Duplicate => _document.Duplicate(index),
            PageAction.Delete => _document.Delete(index),
            PageAction.Insert when TotalBoardPages < SessionFile.MaxBoards =>
                _document.GoTo(index) && _document.ChangePage(1, insert: true),
            _ => false
        };
        if (!changed) return false;
        DisplayPage();
        ApplyBoardMode();
        ApplySmartPenColor(CurrentBoardMode);
        DocumentChanged?.Invoke();
        return true;
    }

    internal void InsertPicture(string png, bool newBoard)
    {
        CommitActiveText();
        if (!newBoard && !CanEditLayer)
            throw new InvalidOperationException("Select an unlocked, visible layer to insert a picture.");
        var image = ImageData.FromPng(png);
        SessionFile.CheckPictures(_document.Snapshot(), [new Picture(default, png)]);
        if (newBoard && !EditPage(PageAction.Insert, CurrentBoardPage - 1))
            throw new InvalidOperationException("The board has reached its page limit.");
        SetPanMode(false);
        StopReplay();
        _inkVisible = true;
        UpdateLayout();
        double width = (drawingSurface.ActualWidth > 0 ? drawingSurface.ActualWidth : 1280) / View.Zoom;
        double height = (drawingSurface.ActualHeight > 0 ? drawingSurface.ActualHeight : 720) / View.Zoom;
        double fit = Math.Min(width / image.PixelWidth, height / image.PixelHeight);
        double scale = newBoard ? fit * 0.95 : Math.Min(fit * 0.78, 1 / View.Zoom);
        double w = image.PixelWidth * scale, h = image.PixelHeight * scale;
        var picture = new Picture(View.ToWorld(new ItemBounds((width - w) / 2, (height - h) / 2, w, h)), png);
        if (newBoard)
        {
            History.Record(CanvasPage.Empty with
            {
                Layers = [
                    new DrawingLayer("Capture", true, true, [], [picture]),
                    new DrawingLayer("Annotations", true, false, [], [])
                ]
            });
            History.LayerIndex = 1;
            DisplayPage();
            SetTool(ToolType.Pen);
            DocumentChanged?.Invoke();
            ShowViewHint("Draw on top   ·   Ctrl+L to unlock the capture");
        }
        else
        {
            Record(Page with { Items = Page.Items.Insert(0, picture) });
            DisplayPage();
            SetTool(ToolType.Select);
            inkCanvas.Select(new[] { inkCanvas.Children[0] });
        }
    }

    internal BitmapSource BoardThumbnail(int index, int width)
    {
        var size = new Size(ActualWidth > 0 ? ActualWidth : 1280, ActualHeight > 0 ? ActualHeight : 720);
        if (SplitMode != BoardSplitMode.Full) size.Width /= 2;
        var scale = Math.Min(width / size.Width, 124 / size.Height);
        return CanvasVisuals.Render(_document.BoardAt(index), BoardBrush(LastBoardStyle), size, new DpiScale(scale, scale));
    }

    internal BitmapSource RecentThumbnail(ScriboSession session)
    {
        var window = session.Windows?.FirstOrDefault(w => w.Id == WindowId);
        var page = window?.Page ?? session.Desktop;
        bool board = session.BoardActive || page.IsEmpty;
        if (board) page = session.Boards[session.PageIndex];
        if (page.IsEmpty && session.Windows?.FirstOrDefault(w => !w.Page.IsEmpty) is { } first)
        {
            board = false;
            page = first.Page;
        }
        var size = new Size(ActualWidth > 0 ? ActualWidth : 1280, ActualHeight > 0 ? ActualHeight : 720);
        if (board && session.Layout != BoardSplitMode.Full) size.Width /= 2;
        var scale = Math.Min(192 / size.Width, 112 / size.Height);
        return CanvasVisuals.Render(page, board ? BoardBrush(session.BoardStyle) : Brushes.SlateGray,
            size, new DpiScale(scale, scale));
    }
}
