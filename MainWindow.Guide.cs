using System.Windows;
using System.Windows.Controls;

namespace Scribo;

public partial class MainWindow
{
    private GuideCapture? _guide;

    private void Guide_Click(object sender, RoutedEventArgs e) => StartGuide();

    private void StartGuide()
    {
        if (_recordBar != null)
        {
            _overlayWindow?.ShowViewHint("Stop recording before creating a guide.");
            return;
        }
        RunToolAsync(CreateGuideAsync);
    }

    private async Task CreateGuideAsync()
    {
        var dialog = new ToolDialog(this, "Create a guide",
            "Choose a screen area, then use your app. Each left or right click inside the area adds a screenshot and a numbered marker. Scribo hides the toolbar and drawings while you capture.", 500);
        dialog.Label("Guide title");
        var title = dialog.Add(new TextBox { Text = "My walkthrough", MaxLength = 140 });
        dialog.Add(new TextBlock
        {
            Text = "Pause before entering private details. Screenshots can include typed text. Click Review to stop and edit up to 80 steps. Nothing is saved until you export.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 16, 0, 0)
        });
        dialog.Command("Cancel", dialog.Close);
        dialog.Command("Select area & start", () => dialog.DialogResult = true, true);
        dialog.Loaded += (_, _) => { title.Focus(); title.SelectAll(); };
        if (dialog.ShowDialog() != true) return;

        var overlay = _overlayWindow!;
        double opacity = overlay.Opacity;
        RegionWindow? selector;
        try
        {
            overlay.Opacity = 0;
            selector = await SelectAreaAsync();
        }
        finally { overlay.Opacity = opacity; }
        if (selector == null) return;
        var area = CaptureArea.Desktop.Crop(selector.Pixels);
        if (area.Width < 32 || area.Height < 32 || (long)area.Width * area.Height > ImageData.MaxPixels)
            throw new InvalidOperationException("Choose an area at least 32 × 32 pixels and up to 20 megapixels.");
        selector = null;
        _guide = new GuideCapture(area);
        List<GuideStep> steps;
        string? issue;
        try
        {
            Hide();
            overlay.Hide();
            if (NativeMethods.DwmFlush() != 0) await Task.Delay(50);
            (steps, issue) = await _guide.RunAsync();
        }
        finally
        {
            _guide = null;
            RestoreWindow();
        }
        if (issue != null) MessageBox.Show(this, issue, "Guide capture", MessageBoxButton.OK, MessageBoxImage.Warning);
        if (steps.Count == 0)
        {
            overlay.ShowViewHint("No steps captured");
            return;
        }
        if (new GuideReview(this, title.Text, steps).Show())
            overlay.ShowViewHint("Guide saved");
    }
}
