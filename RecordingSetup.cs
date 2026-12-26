using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace Scribo;

internal sealed class RecordingSetup
{
    private readonly ToolDialog _dialog;
    private readonly ComboBox _camera;
    private readonly ComboBox _microphone;
    private readonly ComboBox _rate;
    private readonly CheckBox _cursor;
    private readonly CheckBox _hd;
    private readonly TextBlock _binary;
    private readonly TextBlock _size;
    private readonly Button _start;
    private readonly Button _devices;
    private readonly Button _choose;
    private static readonly string[] Rates = ["30 fps", "15 fps"];
    private CancellationToken _closed;
    private readonly CaptureArea _area;

    internal string? Encoder { get; private set; }

    internal RecordingSetup(Window owner, CaptureArea area, string? executable)
    {
        _area = area;
        _dialog = new ToolDialog(owner, "Record screen",
            "Capture this area, including visible apps and annotations. Choose where to save the MP4. Recording starts after a three-second countdown.", 536);
        _size = _dialog.Label("");
        _rate = _dialog.Add(new ComboBox { ItemsSource = Rates, SelectedIndex = 0, Padding = new Thickness(7) });
        _cursor = _dialog.Add(new CheckBox { Content = "Include mouse pointer", IsChecked = true });
        _hd = _dialog.Add(new CheckBox { Content = "Fit within 1920 × 1080", IsChecked = true });
        _hd.Click += (_, _) => ShowSize();

        var inputs = _dialog.Add(new Grid { Margin = new Thickness(0, 4, 0, 5) });
        inputs.ColumnDefinitions.Add(new ColumnDefinition());
        inputs.ColumnDefinitions.Add(new ColumnDefinition());
        _microphone = Input(inputs, "Microphone", 0);
        _camera = Input(inputs, "Webcam inset", 1);
        _devices = _dialog.Add(ToolDialog.ActionButton("Find devices…"));
        _devices.HorizontalAlignment = HorizontalAlignment.Left;
        _devices.Click += async (_, _) => await FindDevicesAsync();

        _dialog.Label("FFmpeg");
        _binary = _dialog.Add(new TextBlock
        {
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = Brushes.SlateGray,
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 4)
        });
        _choose = _dialog.Add(ToolDialog.ActionButton("Choose ffmpeg.exe…", () =>
        {
            var picker = new OpenFileDialog { Title = "Choose an installed FFmpeg executable", Filter = "FFmpeg|ffmpeg.exe" };
            if (picker.ShowDialog(_dialog) == true) SetEncoder(picker.FileName);
        }));
        _choose.HorizontalAlignment = HorizontalAlignment.Left;
        _dialog.Command("Cancel", _dialog.Close);
        _start = _dialog.Command("Choose file & start…", () => _dialog.DialogResult = true, true);
        SetEncoder(executable);
        ShowSize();
    }

    private static ComboBox Input(Grid columns, string label, int index)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 6, 0) };
        Grid.SetColumn(panel, index);
        columns.Children.Add(panel);
        panel.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 7) });
        var combo = new ComboBox { Padding = new Thickness(7), IsEnabled = false };
        panel.Children.Add(combo);
        System.Windows.Automation.AutomationProperties.SetName(combo, label);
        return combo;
    }

    private void SetEncoder(string? path)
    {
        Encoder = path != null && Path.GetFileName(path).Equals("ffmpeg.exe", StringComparison.OrdinalIgnoreCase)
            && File.Exists(path) ? path : null;
        _binary.Text = Encoder == null ? "Install FFmpeg or locate a Windows build with libx264." :
            "Using ffmpeg.exe   ·   Hover for location";
        _binary.ToolTip = Encoder ?? _binary.Text;
        _start.IsEnabled = _devices.IsEnabled = Encoder != null;
        Fill(_microphone, []);
        Fill(_camera, []);
        _dialog.Error("");
    }

    private static void Fill(ComboBox combo, string[] inputs)
    {
        combo.ItemsSource = inputs.Prepend("Off").ToArray();
        combo.SelectedIndex = 0;
        combo.IsEnabled = inputs.Length != 0;
    }

    private async Task FindDevicesAsync()
    {
        if (Encoder == null) return;
        _start.IsEnabled = _choose.IsEnabled = _devices.IsEnabled = false;
        _devices.Content = "Looking for devices…";
        try
        {
            var inputs = await VideoEncoder.DevicesAsync(Encoder, _closed);
            Fill(_microphone, inputs.Microphones);
            Fill(_camera, inputs.Cameras);
            _dialog.Error(!_camera.IsEnabled && !_microphone.IsEnabled ? "No DirectShow microphones or cameras found." : "");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _dialog.Error(ex.Message); }
        finally
        {
            _start.IsEnabled = _choose.IsEnabled = _devices.IsEnabled = true;
            _devices.Content = "Refresh devices";
        }
    }

    private void ShowSize()
    {
        var (w, h) = Options.VideoSize();
        _size.Text = $"Area   {_area.Width} × {_area.Height} px       Video   {w} × {h} px";
    }

    internal RecordingOptions Options => new(_area, _rate.SelectedIndex == 0 ? 30 : 15, _cursor.IsChecked == true,
        _hd.IsChecked == true, _camera.SelectedIndex > 0 ? _camera.SelectedItem as string : null,
        _microphone.SelectedIndex > 0 ? _microphone.SelectedItem as string : null);

    internal bool Show()
    {
        using var closing = new CancellationTokenSource();
        _closed = closing.Token;
        try { return _dialog.ShowDialog() == true; }
        finally { closing.Cancel(); }
    }
}
