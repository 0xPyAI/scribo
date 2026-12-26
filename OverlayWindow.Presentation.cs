using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Scribo;

public partial class OverlayWindow
{
    internal int Magnification { get; private set; } = 2;
    internal int LensDiameter { get; private set; } = 240;
    internal bool PartialEraser { get; private set; }
    internal int EraserDiameter { get; private set; } = 18;
    internal bool RecognizeShapes { get; private set; }
    private bool _erasePending;

    internal void ConfigureTools(AppSettings options)
    {
        RecognizeShapes = options.RecognizeShapes;
        PartialEraser = options.PartialEraser;
        EraserDiameter = Math.Clamp(options.EraserDiameter, 4, 100);
        if (CurrentTool == ToolType.Eraser) UpdateDrawingAttributes();

        Magnification = Math.Clamp(options.Magnification, 2, 8);
        LensDiameter = Math.Clamp(options.LensDiameter, 120, 480);
        magnifierBorder.Width = magnifierBorder.Height = LensDiameter;
        magnifierBorder.CornerRadius = new CornerRadius(LensDiameter / 2.0);
        double radius = (LensDiameter - 7) / 2.0;
        lensClip.Center = new Point(radius, radius);
        lensClip.RadiusX = lensClip.RadiusY = radius;
        lensLabel.Text = $"{Magnification}× ZOOM";
    }

    private static Color HighlighterColor(Color color) => color.A < 255 ? color :
        Color.FromArgb(120, color.R, color.G, color.B);

    private void FinishErase()
    {
        if (!_erasePending) return;
        _erasePending = false;
        RecordCanvas();
    }

    internal void SetPresentationMessage(string text)
    {
        presentationLabel.Text = text;
        presentationHud.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        var side = CurrentBoardMode == BoardMode.Transparent ? BoardSplitMode.Full : SplitMode;
        presentationHud.HorizontalAlignment = side == BoardSplitMode.SplitLeft
            ? HorizontalAlignment.Left : HorizontalAlignment.Right;
    }

    // Rebuild a disposable visual from the immutable page. The actual ink and undo stack
    // are untouched, even if a user changes tools or closes the board during playback.
    private DispatcherTimer? _replayTimer;
    internal bool IsReplaying => _replayTimer != null;
    internal event Action? ReplayChanged;

    internal bool StartReplay(double speed = 1)
    {
        StopReplay();
        CommitActiveText();
        if (Page.Strokes.Count == 0 || inkCanvas.Visibility != Visibility.Visible) return false;
        var strokes = Page.Strokes;
        CanvasVisuals.Deselect(inkCanvas);
        CanvasVisuals.Display(replayCanvas, Page with { Strokes = [] }, View);
        replayCanvas.Visibility = Visibility.Visible;
        inkCanvas.Opacity = 0;
        laserLayer.Strokes.Clear();
        var watch = Stopwatch.StartNew();
        int index = 0, point = 0;
        double startMs = 0;
        Stroke? current = null;
        _replayTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(20) };
        _replayTimer.Tick += (_, _) =>
        {
            if (index >= strokes.Count)
            {
                StopReplay();
                return;
            }

            var stroke = strokes[index];
            double duration = Math.Clamp(stroke.Points.Length * 6.0, 250, 1800);
            double elapsed = watch.Elapsed.TotalMilliseconds * speed - startMs;
            if (current == null)
            {
                var first = stroke.Points[0];
                current = new Stroke(new StylusPointCollection { new StylusPoint(first.X - View.X, first.Y - View.Y, first.Pressure) },
                    CanvasVisuals.Attributes(stroke));
                replayCanvas.Strokes.Add(current);
                point = 1;
            }
            int target = Math.Min(stroke.Points.Length, (int)Math.Ceiling(stroke.Points.Length * elapsed / duration));
            while (point < target)
            {
                var p = stroke.Points[point++];
                current.StylusPoints.Add(new StylusPoint(p.X - View.X, p.Y - View.Y, p.Pressure));
            }
            if (elapsed >= duration + 100)
            {
                index++;
                current = null;
                startMs = watch.Elapsed.TotalMilliseconds * speed;
            }
        };
        _replayTimer.Start();
        ReplayChanged?.Invoke();
        return true;
    }

    internal void StopReplay()
    {
        if (_replayTimer == null) return;
        _replayTimer.Stop();
        _replayTimer = null;
        replayCanvas.Visibility = Visibility.Collapsed;
        replayCanvas.Strokes.Clear();
        replayCanvas.Children.Clear();
        inkCanvas.Opacity = 1;
        ReplayChanged?.Invoke();
    }
}
