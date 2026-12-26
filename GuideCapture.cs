using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace Scribo;

internal sealed class GuideCapture(CaptureArea area)
{
    private readonly GuideSession _session = new();
    private readonly GuidePointer _pointer = new();
    private readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly CaptureArea _desktop = CaptureArea.Desktop;
    private CaptureBar? _bar;
    private bool _paused;
    private int _shown = -1;
    private string? _issue;

    internal void Finish()
    {
        _timer.Stop();
        _done.TrySetResult();
    }

    private void TogglePause()
    {
        _paused = !_paused;
        _bar!.SetPaused(_paused);
        _shown = -1;
        UpdateBar();
    }

    private void UpdateBar()
    {
        int count = _session.Count;
        if (_shown == count) return;
        _shown = count;
        _bar!.status.Text = $"{(_paused ? "Paused" : "Guide")}   ·   {count} {(count == 1 ? "step" : "steps")}";
    }

    private void Tick(object? sender, EventArgs e)
    {
        try
        {
            _session.Collect();
            if (_session.Problem != null || _session.Count >= GuideSession.MaxSteps)
            {
                Finish();
                return;
            }
            bool left = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_LBUTTON) & 0x8000) != 0;
            bool right = (NativeMethods.GetAsyncKeyState(2) & 0x8000) != 0;
            var point = new NativeMethods.POINT();
            bool eligible = !_paused && (left || right) && NativeMethods.GetCursorPos(out point) &&
                area.Contains(point.X, point.Y) && WindowIdentity.Read(WindowFromPoint(point)) is { IsScribo: false };
            var click = _pointer.Sample(left, right, eligible, Environment.TickCount64);
            if (click == null) return;
            if (_desktop != CaptureArea.Desktop)
                throw new InvalidOperationException("The display layout changed. Review the steps already captured.");
            var offset = new Point(point.X - area.X, point.Y - area.Y);
            if (!_session.Enqueue(area.Capture(), offset, click.Value))
                throw new InvalidOperationException("Image processing could not keep up. Review the steps already captured.");
            UpdateBar();
        }
        catch (Exception ex) { _issue = ex.Message; Finish(); }
    }

    internal async Task<(List<GuideStep> Steps, string? Problem)> RunAsync()
    {
        _bar = new CaptureBar("Guide", "Capturing clicks", Finish, TogglePause);
        _timer.Tick += Tick;
        try
        {
            UpdateBar();
            _bar.Show();
            _timer.Start();
            await _done.Task;
            _bar.Finishing("Preparing steps…");
            await _session.FinishAsync();
            return (_session.Steps, _issue ?? _session.Problem);
        }
        finally
        {
            _timer.Stop();
            _timer.Tick -= Tick;
            _bar.Dismiss();
        }
    }

    [DllImport("user32.dll")]
    private static extern nint WindowFromPoint(NativeMethods.POINT point);
}
