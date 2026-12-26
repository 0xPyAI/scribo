using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Scribo;

public partial class MainWindow
{
    private void CustomColor_Click(object sender, RoutedEventArgs e) => RunTool(PickCustomColor);
    private void SampleColor_Click(object sender, RoutedEventArgs e) => RunToolAsync(SampleColorAsync);

    internal static bool TryHex(string input, out Color color)
    {
        var value = input.Trim().TrimStart('#');
        color = default;
        if (value.Length is not (6 or 8) ||
            !uint.TryParse(value, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint argb))
            return false;
        color = Color.FromArgb(value.Length == 8 ? (byte)(argb >> 24) : (byte)255,
            (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
        return color.A != 0;
    }

    private void UseCustomColor(Color color)
    {
        foreach (var swatch in FindVisualChildren<RadioButton>(colorStyleBorder))
            swatch.IsChecked = false;
        _overlayWindow!.SetColor(color);
        OnPenColorAutoChanged(color);
        if (_overlayWindow.CurrentTool is ToolType.Cursor or ToolType.Eraser or ToolType.Laser)
        {
            toolPen.IsChecked = true;
            _overlayWindow.SetTool(ToolType.Pen);
        }
    }

    private async Task SampleColorAsync()
    {
        var image = await CaptureDesktopAsync();
        var screen = new RegionWindow(this, image, pickColor: true);
        if (screen.ShowDialog() == true) UseCustomColor(screen.SampledColor);
    }

    private void PickCustomColor()
    {
        var dialog = new ToolDialog(this, "Custom color", "Enter a hex color or mix one with the sliders. Favorites keep the opacity too.");
        var line = dialog.Add(new DockPanel { Margin = new Thickness(0, 4, 0, 2) });
        var preview = new Border { Width = 108, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 12, 0) };
        line.Children.Add(preview);
        var hex = new TextBox { MaxLength = 9, FontFamily = new FontFamily("Consolas"), ToolTip = "#RRGGBB or #AARRGGBB" };
        line.Children.Add(hex);
        var red = dialog.Range("Red", 0, 255, 0);
        var green = dialog.Range("Green", 0, 255, 0);
        var blue = dialog.Range("Blue", 0, 255, 0);
        var opacity = dialog.Range("Opacity", 1, 100, 100, "%");
        dialog.Label("Favorites   ·   right-click to remove");
        var row = dialog.Add(new WrapPanel());
        var colors = (_settings.FavoriteColors ?? []).Where(s => s != null && TryHex(s, out _)).Distinct().Take(8).ToList();
        bool syncing = false;
        Color chosen = _overlayWindow!.CurrentColor;

        void SetColor(Color value, bool typing = false)
        {
            if (syncing) return;
            syncing = true;
            chosen = value;
            preview.Background = new SolidColorBrush(value);
            red.Value = value.R;
            green.Value = value.G;
            blue.Value = value.B;
            opacity.Value = Math.Round(value.A * 100.0 / 255);
            if (!typing) hex.Text = $"#{value.R:X2}{value.G:X2}{value.B:X2}";
            syncing = false;
            dialog.Error("");
        }

        bool Check()
        {
            if (TryHex(hex.Text, out _)) return true;
            dialog.Error("Enter a visible color such as #1464EF.");
            return false;
        }

        void Favorites()
        {
            row.Children.Clear();
            foreach (string entry in colors)
            {
                if (!TryHex(entry, out var value)) continue;
                var swatch = ToolDialog.ActionButton("", () => SetColor(value));
                swatch.Width = swatch.Height = 34;
                swatch.ToolTip = entry;
                swatch.Background = new SolidColorBrush(value);
                swatch.PreviewMouseRightButtonUp += (_, e) =>
                {
                    e.Handled = true;
                    colors.Remove(entry);
                    Favorites();
                };
                row.Children.Add(swatch);
            }
        }

        foreach (var slider in new[] { red, green, blue, opacity })
            slider.ValueChanged += (_, _) => SetColor(Color.FromArgb((byte)Math.Round(opacity.Value * 255 / 100),
                (byte)red.Value, (byte)green.Value, (byte)blue.Value));
        hex.TextChanged += (_, _) =>
        {
            if (syncing || !TryHex(hex.Text, out var value)) return;
            if (hex.Text.Trim().TrimStart('#').Length == 6) value.A = chosen.A;
            SetColor(value, typing: true);
        };
        SetColor(chosen);
        Favorites();
        dialog.Command("Add favorite", () =>
        {
            if (!Check()) return;
            string entry = $"#{CanvasVisuals.Pack(chosen):X8}";
            colors.Remove(entry);
            colors.Insert(0, entry);
            if (colors.Count > 8) colors.RemoveAt(8);
            Favorites();
        });
        dialog.Command("Cancel", dialog.Close);
        dialog.Command("Apply", () =>
        {
            if (!Check()) return;
            _settings.FavoriteColors = [.. colors];
            _settings.Save();
            UseCustomColor(chosen);
            dialog.Close();
        }, true).IsDefault = true;
        dialog.ShowDialog();
    }
}
