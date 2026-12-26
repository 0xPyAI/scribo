using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using static Scribo.OverlayWindow;

namespace Scribo;

public partial class MainWindow
{
    private void EnsureBoard()
    {
        if (_overlayWindow!.CurrentBoardMode == BoardMode.Transparent)
            SetBoardMode(_overlayWindow.LastBoardStyle);
        if (_overlayWindow.CurrentTool == ToolType.Cursor)
        {
            toolPen.IsChecked = true;
            _overlayWindow.SetTool(ToolType.Pen);
        }
    }

    private void PanBoard()
    {
        EnsureBoard();
        _overlayWindow!.SetPanMode(!_overlayWindow.PanMode);
    }

    private void BoardZoom()
    {
        EnsureBoard();
        var overlay = _overlayWindow!;
        var dialog = new ToolDialog(this, "Board view", "Drag with the middle button to pan. Hold Ctrl and scroll to zoom around the pointer.");
        var zoom = dialog.Range("Zoom", 13, 800, (int)Math.Round(overlay.View.Zoom * 100), "%");
        dialog.Command("Reset", () => { overlay.SetView(BoardView.Home); dialog.Close(); });
        dialog.Command("Fit all", () => { overlay.FitBoard(); dialog.Close(); });
        dialog.Command("Cancel", dialog.Close);
        dialog.Command("Apply", () =>
        {
            var size = overlay.drawingSurface.RenderSize;
            overlay.ZoomAt(new Point(size.Width / 2, size.Height / 2), zoom.Value / (100 * overlay.View.Zoom));
            dialog.Close();
        }, true).IsDefault = true;
        dialog.ShowDialog();
    }

    private void PageManager()
    {
        var overlay = _overlayWindow!;
        var dialog = new ToolDialog(this, "Board pages", "Select a thumbnail to open it. Use the page controls to arrange your board.", 656);
        const int batch = 6;
        int selected = overlay.CurrentBoardPage - 1;
        int offset = selected / batch * batch;
        var top = dialog.Add(new WrapPanel { VerticalAlignment = VerticalAlignment.Center });
        var previous = ToolDialog.ActionButton("‹   Previous");
        var next = ToolDialog.ActionButton("Next   ›");
        var field = new TextBox { Width = 58, MaxLength = 3, Margin = new Thickness(10, 4, 6, 4) };
        var count = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        top.Children.Add(previous);
        top.Children.Add(next);
        top.Children.Add(field);
        top.Children.Add(count);
        var jump = ToolDialog.ActionButton("Go");
        jump.IsDefault = true;
        top.Children.Add(jump);
        var pages = dialog.Add(new UniformGrid { Columns = 3, Margin = new Thickness(0, 12, 0, 4) });
        var controls = dialog.Add(new WrapPanel());
        var add = ToolDialog.ActionButton("Insert blank");
        var copy = ToolDialog.ActionButton("Duplicate");
        var back = ToolDialog.ActionButton("Move earlier");
        var forward = ToolDialog.ActionButton("Move later");
        var remove = ToolDialog.ActionButton("Delete");
        foreach (var button in new[] { add, copy, back, forward, remove }) controls.Children.Add(button);
        dialog.Command("Done", dialog.Close, true);

        previous.Click += (_, _) => Apply(PageAction.Select, offset - batch);
        next.Click += (_, _) => Apply(PageAction.Select, offset + batch);
        add.Click += (_, _) => Apply(PageAction.Insert, selected);
        copy.Click += (_, _) => Apply(PageAction.Duplicate, selected);
        back.Click += (_, _) => Apply(PageAction.Move, selected, selected - 1);
        forward.Click += (_, _) => Apply(PageAction.Move, selected, selected + 1);
        jump.Click += (_, _) =>
        {
            if (int.TryParse(field.Text, out int number) && number >= 1 && number <= overlay.TotalBoardPages)
                Apply(PageAction.Select, number - 1);
            else dialog.Error($"Enter a page from 1 to {overlay.TotalBoardPages}.");
        };

        remove.Click += (_, _) =>
        {
            if (MessageBox.Show(dialog, $"Delete page {selected + 1} and its history? This can’t be undone.",
                "Scribo", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
                Apply(PageAction.Delete, selected);
        };

        void Apply(PageAction action, int index, int target = 0)
        {
            try { if (!overlay.EditPage(action, index, target)) return; }
            catch (System.IO.InvalidDataException ex) { dialog.Error(ex.Message); return; }
            dialog.Error("");
            UpdateBoardUi(overlay.CurrentBoardMode);
            selected = overlay.CurrentBoardPage - 1;
            offset = selected / batch * batch;
            Refresh();
        }

        void Refresh()
        {
            dialog.Error("");
            int total = overlay.TotalBoardPages;
            previous.IsEnabled = offset >= batch;
            next.IsEnabled = offset + batch < total;
            field.Text = (selected + 1).ToString();
            count.Text = $"of {total}";
            add.IsEnabled = copy.IsEnabled = total < SessionFile.MaxBoards;
            back.IsEnabled = selected > 0;
            forward.IsEnabled = selected + 1 < total;
            remove.IsEnabled = total > 1;
            pages.Children.Clear();
            for (int i = offset; i < Math.Min(offset + batch, total); i++)
            {
                int index = i;
                var preview = ToolDialog.ActionButton("", () => Apply(PageAction.Select, index), selected == index);
                preview.Margin = new Thickness(3);
                preview.Padding = new Thickness(4, 6, 4, 4);
                var stack = new StackPanel();
                stack.Children.Add(new Image { Width = 168, Height = 98, Source = overlay.BoardThumbnail(i, 250) });
                stack.Children.Add(new TextBlock
                {
                    Text = $"Page {i + 1}",
                    TextAlignment = TextAlignment.Center,
                    Margin = new Thickness(0, 4, 0, 0)
                });
                preview.Content = stack;
                pages.Children.Add(preview);
            }
        }

        Refresh();
        dialog.ShowDialog();
    }

    private void LayerManager()
    {
        var overlay = _overlayWindow!;
        var dialog = new ToolDialog(this, "Layers", "Draw on the selected layer. Upper rows appear in front. Hidden layers stay in the session and are excluded from drawing exports.", 590);
        var list = dialog.Add(new ListBox
        {
            Height = 154,
            FontSize = 14,
            BorderBrush = Brushes.LightSlateGray,
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        });
        dialog.Label("Layer name");
        var rename = dialog.Add(new DockPanel());
        var name = new TextBox { MaxLength = 60, Margin = new Thickness(0, 3, 8, 3) };
        var saveName = ToolDialog.ActionButton("Rename");
        DockPanel.SetDock(saveName, Dock.Right);
        rename.Children.Add(saveName);
        rename.Children.Add(name);
        var actions = dialog.Add(new WrapPanel { Margin = new Thickness(0, 10, 0, 4) });
        var create = ToolDialog.ActionButton("New");
        var copy = ToolDialog.ActionButton("Duplicate");
        var up = ToolDialog.ActionButton("Move up");
        var down = ToolDialog.ActionButton("Move down");
        var hide = ToolDialog.ActionButton("");
        var protect = ToolDialog.ActionButton("");
        var delete = ToolDialog.ActionButton("Delete");
        saveName.Click += (_, _) => Apply(LayerAction.Rename);
        create.Click += (_, _) => Apply(LayerAction.Add);
        copy.Click += (_, _) => Apply(LayerAction.Duplicate);
        up.Click += (_, _) => Apply(LayerAction.Up);
        down.Click += (_, _) => Apply(LayerAction.Down);
        hide.Click += (_, _) => Apply(LayerAction.Hide);
        protect.Click += (_, _) => Apply(LayerAction.Lock);
        delete.Click += (_, _) => Apply(LayerAction.Delete);
        foreach (var button in new[] { create, copy, up, down, hide, protect, delete }) actions.Children.Add(button);
        dialog.Command("Done", dialog.Close, true);
        bool updating = false;
        list.SelectionChanged += (_, _) =>
        {
            if (updating || list.SelectedIndex < 0) return;
            overlay.EditLayer(LayerAction.Select, overlay.Layers.Count - 1 - list.SelectedIndex);
            RefreshActions();
        };

        void Apply(LayerAction action)
        {
            if (action == LayerAction.Rename && string.IsNullOrWhiteSpace(name.Text))
            {
                dialog.Error("Enter a name for the layer.");
                return;
            }
            try { if (overlay.EditLayer(action, overlay.LayerIndex, name.Text)) Refresh(); }
            catch (System.IO.InvalidDataException ex) { dialog.Error(ex.Message); }
        }

        void RefreshActions()
        {
            dialog.Error("");
            var layer = overlay.Layers[overlay.LayerIndex];
            name.Text = layer.Name;
            create.IsEnabled = copy.IsEnabled = overlay.Layers.Count < CanvasPage.MaxLayers;
            up.IsEnabled = overlay.LayerIndex < overlay.Layers.Count - 1;
            down.IsEnabled = overlay.LayerIndex > 0;
            hide.Content = layer.Visible ? "Hide" : "Show";
            protect.Content = layer.Locked ? "Unlock" : "Lock";
            delete.IsEnabled = !layer.Locked && overlay.Layers.Count > 1;
        }

        void Refresh()
        {
            updating = true;
            list.Items.Clear();
            foreach (var layer in overlay.Layers.Reverse())
            {
                var row = new DockPanel { Margin = new Thickness(8, 6, 8, 6) };
                int count = layer.Items.Count + layer.Strokes.Count;
                var tag = new TextBlock
                {
                    Text = (layer.Visible ? "" : "Hidden   ") + (layer.Locked ? "Locked   " : "") +
                        (count == 1 ? "1 object" : $"{count} objects"),
                    Foreground = ToolDialog.Accent,
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center
                };
                DockPanel.SetDock(tag, Dock.Right);
                row.Children.Add(tag);
                row.Children.Add(new TextBlock { Text = layer.Name, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeights.SemiBold });
                list.Items.Add(row);
            }
            list.SelectedIndex = overlay.Layers.Count - 1 - overlay.LayerIndex;
            list.ScrollIntoView(list.SelectedItem);
            updating = false;
            RefreshActions();
        }

        Refresh();
        dialog.ShowDialog();
    }
}
