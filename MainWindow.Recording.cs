using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Scribo;

public partial class MainWindow
{
    private Mp4Recorder? _recorder;
    private CaptureBar? _recordBar;
    private string? _encoder;
    private bool _stopRequested;
    private bool _closeAfterRecording;

    private void Record_Click(object sender, RoutedEventArgs e) => ToggleRecording();

    private void ToggleRecording()
    {
        CloseAllPopupsImmediately();
        if (_recordBar != null) RequestRecordingStop();
        else RunToolAsync(ConfigureRecordingAsync);
    }

    private async Task ConfigureRecordingAsync()
    {
        var selection = await SelectAreaAsync();
        if (selection == null) return;
        var area = CaptureArea.Desktop.Crop(selection.Pixels);
        var setup = new RecordingSetup(this, area, _encoder ?? VideoEncoder.Find());
        if (!setup.Show()) return;
        _encoder = setup.Encoder!;
        var picker = new SaveFileDialog
        {
            Title = "Save MP4 and start recording",
            Filter = "MP4 video (*.mp4)|*.mp4",
            DefaultExt = ".mp4",
            FileName = $"Scribo_{DateTime.Now:yyyyMMdd_HHmmss}.mp4"
        };
        if (picker.ShowDialog(this) != true) return;
        if (!picker.FileName.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a file with the .mp4 extension.");

        var options = setup.Options;
        var description = "Screen" + (options.Camera == null ? "" : " + camera") + (options.Microphone == null ? "" : " + mic");
        _stopRequested = false;
        _recordBar = new CaptureBar("Get ready", description, RequestRecordingStop);
        try
        {
            _recordBar.Show();
            _recordBar.finish.Content = "Cancel";
            for (int second = 3; second > 0; second--)
            {
                _recordBar.status.Text = $"Recording in {second}…";
                await Task.Delay(1000);
                if (_stopRequested || !IsVisible || WindowState == WindowState.Minimized) return;
            }
            _recordBar.finish.Content = "Stop";
            _recordBar.status.Text = "Starting…";
            _recorder = new Mp4Recorder(_encoder, picker.FileName, options);
            _ = MonitorRecordingAsync(_recorder, _recordBar);
        }
        finally
        {
            if (_recorder == null) RecordingFinished();
        }
    }

    private void RequestRecordingStop()
    {
        if (_recordBar == null || _stopRequested) return;
        _stopRequested = true;
        _recordBar.Finishing(_recorder == null ? "Cancelling…" : "Saving MP4…");
        if (_recorder != null) _ = _recorder.StopAsync();
    }

    private async Task MonitorRecordingAsync(Mp4Recorder recorder, CaptureBar bar)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        timer.Tick += (_, _) =>
        {
            if (recorder.Started && !_stopRequested)
                bar.status.Text = $@"Recording  {recorder.Elapsed:hh\:mm\:ss}";
        };
        timer.Start();
        Exception? error = null;
        try { await recorder.Completion; }
        catch (Exception ex) { error = ex; }
        finally
        {
            timer.Stop();
            RecordingFinished();
        }
        if (error != null)
            MessageBox.Show(this, error.Message, "Recording failed", MessageBoxButton.OK, MessageBoxImage.Warning);
        else
        {
            _overlayWindow?.ShowViewHint("Recording saved");
            if (_settings.ShowNotification) _trayHelper?.ShowBalloon("Recording saved", recorder.Destination);
        }
    }

    private void RecordingFinished()
    {
        _recordBar?.Dismiss();
        _recordBar = null;
        _recorder = null;
        _stopRequested = false;
        if (_closeAfterRecording)
        {
            _closeAfterRecording = false;
            Dispatcher.InvokeAsync(Close, DispatcherPriority.Background);
        }
    }
}
