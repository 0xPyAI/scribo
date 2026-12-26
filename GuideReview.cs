using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace Scribo;

internal sealed class GuideReview
{
    private readonly ToolDialog _dialog;
    private readonly List<GuideStep> _steps;
    private readonly TextBox _title;
    private readonly TextBox _caption;
    private readonly TextBlock _number;
    private readonly Button _previous, _next, _earlier, _later, _remove;
    private readonly Canvas _preview;
    private readonly Image _image = new();
    private readonly Border _marker;
    private readonly TextBlock _markerNumber;
    private int _index;
    private bool _accepted;
    private bool _working;
    private GuideStep Step
    {
        get => _steps[_index];
        set => _steps[_index] = value;
    }

    internal GuideReview(Window owner, string title, List<GuideStep> steps)
    {
        _steps = steps;
        _dialog = new ToolDialog(owner, "Review guide",
            "Check every screenshot and caption for private details. Click the image to move its marker. Saved guides open offline in a browser.", 814);
        _title = _dialog.Add(new TextBox { Text = title, MaxLength = 140, FontSize = 17, FontWeight = FontWeights.SemiBold });
        System.Windows.Automation.AutomationProperties.SetName(_title, "Guide title");
        var navigation = _dialog.Add(new WrapPanel { Margin = new Thickness(0, 8, 0, 6) });
        _previous = ToolDialog.ActionButton("‹  Previous", () => GoTo(_index - 1));
        _next = ToolDialog.ActionButton("Next  ›", () => GoTo(_index + 1));
        navigation.Children.Add(_previous);
        _number = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            Foreground = ToolDialog.Accent,
            Width = 108,
            FontWeight = FontWeights.SemiBold
        };
        navigation.Children.Add(_number);
        navigation.Children.Add(_next);
        _earlier = ToolDialog.ActionButton("Move earlier", () => Move(-1));
        _earlier.Margin = new Thickness(18, 3, 6, 3);
        _later = ToolDialog.ActionButton("Move later", () => Move(1));
        _remove = ToolDialog.ActionButton("Remove", () =>
        {
            if (_steps.Count < 2 || MessageBox.Show(_dialog, "Remove this step from the guide?", "Scribo",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            _steps.RemoveAt(_index);
            GoTo(Math.Min(_index, _steps.Count - 1));
        });
        navigation.Children.Add(_earlier);
        navigation.Children.Add(_later);
        navigation.Children.Add(_remove);

        var border = _dialog.Add(new Border
        {
            BorderThickness = new Thickness(1),
            BorderBrush = Brushes.LightSlateGray,
            Background = new SolidColorBrush(Color.FromRgb(241, 245, 249)),
            Padding = new Thickness(7)
        });
        _preview = new Canvas { Cursor = Cursors.Cross, HorizontalAlignment = HorizontalAlignment.Center, Background = Brushes.White };
        border.Child = _preview;
        _image.Stretch = Stretch.Fill;
        _preview.Children.Add(_image);
        _markerNumber = new TextBlock
        {
            FontWeight = FontWeights.Bold,
            Foreground = ToolDialog.Ink,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        _marker = new Border
        {
            Width = 28,
            Height = 28,
            Background = ToolDialog.Yellow,
            BorderBrush = ToolDialog.Ink,
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(14),
            IsHitTestVisible = false,
            Child = _markerNumber
        };
        _preview.Children.Add(_marker);
        _preview.MouseLeftButtonDown += (_, e) => MoveMarker(e.GetPosition(_preview));
        _caption = _dialog.Add(new TextBox
        {
            TextWrapping = TextWrapping.Wrap,
            AcceptsReturn = true,
            Height = 60,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalContentAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 10, 0, 5),
            MaxLength = 1500
        });
        _caption.TextChanged += (_, _) => Step = Step with { Caption = _caption.Text };
        System.Windows.Automation.AutomationProperties.SetName(_caption, "Step caption");
        var edits = _dialog.Add(new WrapPanel());
        edits.Children.Add(ToolDialog.ActionButton("Redact image…", EditImage));
        var label = ToolDialog.ActionButton("Read label near click");
        label.ToolTip = "Replace this caption with an English OCR suggestion from around the marker.";
        label.Click += async (_, _) => await WorkAsync(async () =>
        {
            var image = Step.AroundClick();
            string text = await Task.Run(() => TextExtraction.Read(image));
            text = string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (text.Length == 0) { _dialog.Error("No text detected near the marker."); return; }
            _caption.Text = $"{Step.Action} “{text[..Math.Min(110, text.Length)]}”.";
            _caption.SelectAll();
        });
        edits.Children.Add(label);

        _dialog.Command("Discard", _dialog.Close);
        _dialog.Command("Save HTML…", async () => await ExportAsync(), true);
        _dialog.Closing += (_, e) =>
        {
            if (_accepted) return;
            e.Cancel = _working || MessageBox.Show(_dialog, "Discard this guide and all captured steps?", "Scribo",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes;
        };
        GoTo(0);
    }

    private void MoveMarker(Point point)
    {
        Step = Step with { X = Math.Clamp(point.X / _preview.Width, 0, 1), Y = Math.Clamp(point.Y / _preview.Height, 0, 1) };
        PlaceMarker();
    }

    private void PlaceMarker()
    {
        Canvas.SetLeft(_marker, Step.X * _preview.Width - 14);
        Canvas.SetTop(_marker, Step.Y * _preview.Height - 14);
    }

    private void GoTo(int index)
    {
        if ((uint)index >= _steps.Count) return;
        _index = index;
        _number.Text = $"Step {index + 1} of {_steps.Count}";
        _markerNumber.Text = $"{index + 1}";
        _caption.Text = Step.Caption;
        _previous.IsEnabled = _earlier.IsEnabled = index > 0;
        _next.IsEnabled = _later.IsEnabled = index + 1 < _steps.Count;
        _remove.IsEnabled = _steps.Count > 1;
        var image = ImageData.FromPng(Step.Image);
        var scale = Math.Min((_dialog.Width - 84) / image.PixelWidth,
            Math.Clamp(SystemParameters.WorkArea.Height - 442, 140, 390) / image.PixelHeight);
        _image.Source = image;
        _image.Width = _preview.Width = scale * image.PixelWidth;
        _image.Height = _preview.Height = scale * image.PixelHeight;
        PlaceMarker();
        _dialog.Error("");
    }

    private void Move(int direction)
    {
        int destination = _index + direction;
        if ((uint)destination >= _steps.Count) return;
        (_steps[_index], _steps[destination]) = (_steps[destination], _steps[_index]);
        GoTo(destination);
    }

    private void EditImage()
    {
        var review = new CaptureReview(_dialog, ImageData.FromPng(Step.Image), editStep: true);
        if (review.Show() != CaptureAction.Apply) return;
        try
        {
            Step = Step with { Image = ImageData.Encode(review.Editor.Finish()) };
            GoTo(_index);
        }
        catch (Exception ex) { _dialog.Error(ex.Message); }
    }

    private async Task WorkAsync(Func<Task> work)
    {
        if (_working) return;
        _working = true;
        _dialog.Error("");
        _dialog.IsEnabled = false;
        Mouse.OverrideCursor = Cursors.Wait;
        try { await work(); }
        catch (Exception ex) { _dialog.Error(ex.Message); }
        finally
        {
            _working = false;
            Mouse.OverrideCursor = null;
            _dialog.IsEnabled = true;
        }
    }

    private async Task ExportAsync()
    {
        if (string.IsNullOrWhiteSpace(_title.Text)) { _dialog.Error("Enter a title first."); return; }
        var picker = new SaveFileDialog
        {
            Title = "Save standalone guide",
            DefaultExt = ".html",
            Filter = "HTML guide (*.html)|*.html",
            FileName = $"Guide_{DateTime.Now:yyyyMMdd_HHmmss}.html"
        };
        if (picker.ShowDialog(_dialog) != true) return;
        string file = picker.FileName, title = _title.Text;
        await WorkAsync(async () =>
        {
            await Task.Run(() => GuideFile.Write(file, title, _steps));
            _accepted = true;
        });
        if (_accepted) _dialog.Close();
    }

    internal bool Show()
    {
        _dialog.ShowDialog();
        return _accepted;
    }
}
