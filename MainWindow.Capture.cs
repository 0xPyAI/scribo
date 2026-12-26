using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Scribo;

public partial class MainWindow
{
    private enum AreaTask { Review, Board, Recognize }

    internal static string? DroppedImage(IDataObject data) =>
        data.GetData(DataFormats.FileDrop, autoConvert: false) is string[] { Length: 1 } files &&
        ImageData.IsSupported(files[0]) ? files[0] : null;

    private void Area_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && Enum.TryParse<AreaTask>(tag, out var task))
            RunToolAsync(() => CaptureAreaAsync(task));
    }

    private async Task<RegionWindow?> SelectAreaAsync()
    {
        var selector = new RegionWindow(this, await CaptureDesktopAsync());
        return selector.ShowDialog() == true ? selector : null;
    }

    private async Task CaptureAreaAsync(AreaTask task)
    {
        var selection = await SelectAreaAsync();
        if (selection == null) return;
        var image = selection.Crop();
        switch (task)
        {
            case AreaTask.Board: await InsertImageAsync(image, true); break;
            case AreaTask.Recognize: await RecognizeAsync(image); break;
            case AreaTask.Review: await ReviewImageAsync(image); break;
        }
    }

    private async Task ReviewImageAsync(BitmapSource image)
    {
        // Keep the edited bitmap available if the user cancels the file picker.
        while (true)
        {
            var review = new CaptureReview(this, image);
            var action = review.Show();
            if (action == CaptureAction.Cancel) return;
            image = review.Editor.Finish();
            try
            {
                switch (action)
                {
                    case CaptureAction.Copy:
                        await ScreenCaptureHelper.CopyToClipboardAsync(image);
                        _overlayWindow!.ShowViewHint("Image copied");
                        break;
                    case CaptureAction.Save:
                        var picker = new SaveFileDialog
                        {
                            Title = "Save edited image",
                            Filter = "PNG image (*.png)|*.png",
                            DefaultExt = ".png",
                            FileName = $"Capture_{DateTime.Now:yyyyMMdd_HHmmss}.png"
                        };
                        if (picker.ShowDialog(this) != true) continue;
                        string path = picker.FileName;
                        if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("Choose a file with the .png extension.");
                        await WithBusyUi(() => ScreenCaptureHelper.SaveImage(image, path));
                        _overlayWindow!.ShowViewHint("Image saved");
                        break;
                    case CaptureAction.Board:
                        await InsertImageAsync(image, true);
                        break;
                    case CaptureAction.Recognize:
                        await RecognizeAsync(image);
                        continue;
                }
                return;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Scribo", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }

    private async Task RecognizeAsync(BitmapSource image)
    {
        string text = await WithBusyUi(() => TextExtraction.Read(image));
        var dialog = new ToolDialog(this, "Extract text", "English · Processed on this PC. Check the text and make corrections before copying.", 596);
        dialog.Add(new Image { Source = image, MaxHeight = 170, Margin = new Thickness(0, 0, 0, 10) });
        var editor = dialog.Add(new TextBox
        {
            Text = text,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Height = 180,
            VerticalContentAlignment = VerticalAlignment.Top,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        });
        if (text.Length == 0) dialog.Error("No text found. Try a larger or higher contrast selection.");
        dialog.Command("Close", dialog.Close);
        var copy = dialog.Command("Copy text", () =>
        {
            try { Clipboard.SetText(editor.Text); dialog.Close(); }
            catch (System.Runtime.InteropServices.COMException) { dialog.Error("The clipboard is busy. Try copying again."); }
        }, true);
        copy.IsEnabled = text.Length > 0;
        editor.TextChanged += (_, _) => copy.IsEnabled = editor.Text.Length > 0;
        dialog.Loaded += (_, _) => editor.Focus();
        dialog.ShowDialog();
    }

    private async Task ImportImageAsync(string? path = null, bool review = false)
    {
        if (path == null)
        {
            var picker = new OpenFileDialog
            {
                Title = review ? "Review an image" : "Insert an image",
                Filter = "Images (*.png, *.jpg, *.jpeg, *.bmp)|*.png;*.jpg;*.jpeg;*.bmp"
            };
            if (picker.ShowDialog(this) != true) return;
            path = picker.FileName;
        }
        var image = await WithBusyUi(() => ImageData.Load(path));
        if (review) await ReviewImageAsync(image);
        else await InsertImageAsync(image);
    }

    private async Task PasteImageAsync()
    {
        if (Clipboard.GetImage() is not BitmapSource bitmap)
            throw new InvalidOperationException("Copy an image to the clipboard first.");
        await InsertImageAsync(ImageData.Pixels(bitmap));
    }

    private async Task InsertImageAsync(BitmapSource image, bool newBoard = false)
    {
        string png = await WithBusyUi(() => ImageData.Encode(image));
        _overlayWindow!.InsertPicture(png, newBoard);
        eyeIcon.Opacity = 1;
        (newBoard ? toolPen : toolSelect).IsChecked = true;
        UpdateBoardUi(_overlayWindow.CurrentBoardMode);
        _overlayWindow.Activate();
    }
}
