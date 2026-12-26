using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Scribo;

internal partial class CaptureBar : Window
{
    private readonly Action _stop;
    private bool _finished;
    private const int StopHotkey = 9173;
    private HwndSource? _source;
    internal bool GlobalStop { get; private set; }

    internal CaptureBar(string label, string hint, Action stop, Action? toggle = null)
    {
        InitializeComponent();
        Title = $"Scribo · {label}";
        _stop = stop;
        status.Text = label;
        detail.Text = hint;
        finish.Click += (_, _) => _stop();
        if (toggle != null)
        {
            pause.Visibility = Visibility.Visible;
            pause.Click += (_, _) => toggle();
            finish.Content = "Review";
        }
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            _source = HwndSource.FromHwnd(handle);
            _source?.AddHook(Hotkey);
            GlobalStop = NativeMethods.RegisterHotKey(handle, StopHotkey,
                NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT | NativeMethods.MOD_NOREPEAT, 0x79);
            if (GlobalStop) detail.Text += "   ·   Ctrl+Shift+F10";
            // Keep controls visible to the presenter. On supported Windows
            // versions, ask the compositor to leave them out of captures.
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
                SetWindowDisplayAffinity(handle, 0x11);
        };
        Loaded += (_, _) =>
        {
            var work = SystemParameters.WorkArea;
            Left = work.Left + (work.Width - ActualWidth) / 2;
            Top = work.Bottom - ActualHeight - 24;
        };
    }

    private nint Hotkey(nint handle, int message, nint word, nint data, ref bool handled)
    {
        if (message == NativeMethods.WM_HOTKEY && word.ToInt32() == StopHotkey)
        {
            handled = true;
            Dispatcher.InvokeAsync(_stop);
        }
        return 0;
    }

    internal void SetPaused(bool paused)
    {
        pause.Content = paused ? "Resume" : "Pause";
        detail.Text = (paused ? "Clicks ignored" : "Capturing clicks") + (GlobalStop ? "   ·   Ctrl+Shift+F10" : "");
        indicator.Fill = paused ? ToolDialog.Yellow : Brushes.Tomato;
    }

    internal void Finishing(string label)
    {
        pause.IsEnabled = finish.IsEnabled = false;
        status.Text = label;
        detail.Text = "Please wait";
    }

    internal void Dismiss()
    {
        _finished = true;
        if (GlobalStop) NativeMethods.UnregisterHotKey(new WindowInteropHelper(this).Handle, StopHotkey);
        _source?.RemoveHook(Hotkey);
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_finished)
        {
            e.Cancel = true;
            Dispatcher.InvokeAsync(_stop);
        }
        base.OnClosing(e);
    }

    private void Handle_Down(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    [DllImport("user32.dll")]
    private static extern bool SetWindowDisplayAffinity(nint handle, uint affinity);
}
