using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Scribo;

internal enum CaptureAction { Cancel, Copy, Save, Board, Recognize, Apply }

internal sealed class CaptureReview
{
    private readonly ToolDialog _dialog;
    private readonly Button _undo;
    private readonly Dictionary<PrivacyTool, Button> _tools = [];
    private PrivacyTool _tool;
    private CaptureAction _result;

    internal PrivacyEditor Editor { get; }

    internal CaptureReview(Window owner, BitmapSource image, bool editStep = false)
    {
        Editor = new PrivacyEditor(image);
        _dialog = new ToolDialog(owner, editStep ? "Edit step image" : "Review capture",
            "Choose a tool and drag over the image. Redact replaces pixels with black. Blur and pixelation may leave details readable.", 848);
        var actions = _dialog.Add(new WrapPanel { Margin = new Thickness(0, 0, 0, 10) });
        foreach (PrivacyTool tool in Enum.GetValues<PrivacyTool>())
        {
            var button = ToolDialog.ActionButton(tool.ToString(), () => Choose(tool));
            actions.Children.Add(button);
            _tools.Add(tool, button);
        }
        Choose(PrivacyTool.Redact);
        _undo = ToolDialog.ActionButton("Undo", Undo);
        _undo.IsEnabled = false;
        _undo.Margin = new Thickness(14, 3, 6, 3);
        actions.Children.Add(_undo);
        actions.Children.Add(ToolDialog.ActionButton("Reset", () => { Editor.Reset(); _undo.IsEnabled = false; }));
        actions.Children.Add(new TextBlock
        {
            Text = $"{image.PixelWidth} × {image.PixelHeight} px",
            Margin = new Thickness(9, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = Brushes.SlateGray
        });

        var view = _dialog.Add(new Border
        {
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Color.FromRgb(241, 245, 249)),
            Padding = new Thickness(6),
            BorderBrush = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
            BorderThickness = new Thickness(1)
        });
        double scale = Math.Min((_dialog.Width - 80) / image.PixelWidth,
            Math.Max(120, SystemParameters.WorkArea.Height - 320) / image.PixelHeight);
        var canvas = new Grid
        {
            Width = image.PixelWidth * scale,
            Height = image.PixelHeight * scale,
            HorizontalAlignment = HorizontalAlignment.Center,
            Cursor = Cursors.Cross,
            Background = Brushes.White,
            ClipToBounds = true
        };
        view.Child = canvas;
        canvas.Children.Add(new Image { Source = Editor.Preview, Stretch = Stretch.Fill });
        var outline = new Rectangle
        {
            Stroke = ToolDialog.Accent,
            StrokeThickness = 2,
            Visibility = Visibility.Hidden,
            Fill = new SolidColorBrush(Color.FromArgb(65, 79, 70, 229)),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top
        };
        canvas.Children.Add(outline);
        Point? start = null;
        Point Position(MouseEventArgs e)
        {
            var p = e.GetPosition(canvas);
            return new Point(Math.Clamp(p.X, 0, canvas.ActualWidth), Math.Clamp(p.Y, 0, canvas.ActualHeight));
        }
        canvas.MouseLeftButtonDown += (_, e) =>
        {
            if (canvas.CaptureMouse()) start = Position(e);
        };
        canvas.MouseMove += (_, e) =>
        {
            if (start is not Point p) return;
            var rect = new Rect(p, Position(e));
            outline.Visibility = Visibility.Visible;
            outline.Margin = new Thickness(rect.X, rect.Y, 0, 0);
            outline.Width = rect.Width;
            outline.Height = rect.Height;
        };
        canvas.LostMouseCapture += (_, _) => { start = null; outline.Visibility = Visibility.Hidden; };
        canvas.MouseLeftButtonUp += (_, e) =>
        {
            if (start is not Point p) return;
            var area = RegionWindow.ToPixels(new Rect(p, Position(e)), canvas.RenderSize, image.PixelWidth, image.PixelHeight);
            canvas.ReleaseMouseCapture();
            Editor.Apply(area, _tool);
            _undo.IsEnabled = Editor.CanUndo;
        };
        _dialog.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Z || Keyboard.Modifiers != ModifierKeys.Control) return;
            Undo();
            e.Handled = true;
        };
        _dialog.Command("Cancel", _dialog.Close);
        if (editStep)
            _dialog.Command("Apply changes", () => Finish(CaptureAction.Apply), true);
        else
        {
            _dialog.Command("Extract text", () => Finish(CaptureAction.Recognize));
            _dialog.Command("Copy", () => Finish(CaptureAction.Copy));
            _dialog.Command("Save PNG…", () => Finish(CaptureAction.Save));
            _dialog.Command("New board", () => Finish(CaptureAction.Board), true);
        }
    }

    private void Undo()
    {
        Editor.Undo();
        _undo.IsEnabled = Editor.CanUndo;
    }

    private void Choose(PrivacyTool tool)
    {
        _tool = tool;
        foreach (var (key, button) in _tools)
        {
            button.Background = key == tool ? ToolDialog.Ink : Brushes.White;
            button.Foreground = key == tool ? Brushes.White : ToolDialog.Ink;
        }
    }

    private void Finish(CaptureAction action)
    {
        _result = action;
        _dialog.Close();
    }

    internal CaptureAction Show()
    {
        _dialog.ShowDialog();
        return _result;
    }
}
