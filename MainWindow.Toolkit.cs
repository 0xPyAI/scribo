using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Scribo;

public partial class MainWindow
{
    private readonly DispatcherTimer _ghostTimer = new() { Interval = TimeSpan.FromMilliseconds(30) };
    private readonly DispatcherTimer _clockTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly PresentationClock _clock = new();
    private bool _ghost;
    private bool _toolBusy;

    private void InitializeToolkit()
    {
        var overlay = _overlayWindow!;
        overlay.ConfigureTools(_settings);
        overlay.AllowDrop = true;
        overlay.PreviewDragOver += Session_DragOver;
        overlay.PreviewDrop += Session_Drop;
        _windowTimer.Tick += (_, _) => FollowWindow();
        txtBoardPage.Cursor = Cursors.Hand;
        txtBoardPage.ToolTip = "Manage pages (Ctrl+G)";
        txtBoardPage.MouseLeftButtonUp += (_, _) => RunTool(PageManager);
        overlay.PreviewMouseRightButtonUp += (_, e) =>
        {
            if (overlay.IsEditingText || _fileBusy || _toolBusy) return;
            ShowWheel();
            e.Handled = true;
        };
        overlay.IsVisibleChanged += (_, _) =>
        {
            if (!overlay.IsVisible) { EndGhost(); EndLinkRequest(); RequestRecordingStop(); }
            else if (_following) _windowTimer.Start();
        };
        overlay.ReplayChanged += RefreshPresentation;
        overlay.DocumentChanged += RefreshPresentation;
        btnMagnifier.PreviewMouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            RunTool(MagnifierOptions);
        };
        _ghostTimer.Tick += (_, _) =>
        {
            if ((NativeMethods.GetAsyncKeyState(KeyInterop.VirtualKeyFromKey(Key.F6)) & 0x8000) == 0) EndGhost();
        };
        _clockTimer.Tick += (_, _) =>
        {
            if (_clock.Update() && _settings.ShowNotification)
                _trayHelper?.ShowBalloon("Scribo timer", _clock.Message);
            RefreshPresentation();
            if (!_clock.Running) _clockTimer.Stop();
        };
    }

    private void StopToolkit()
    {
        _ghostTimer.Stop();
        _clockTimer.Stop();
        _following = false;
        _windowTimer.Stop();
        _overlayWindow?.StopReplay();
        toolsPopup.IsOpen = radialPopup.IsOpen = false;
    }

    private bool HandleToolShortcut(Key key, ModifierKeys modifiers, bool repeat)
    {
        if (_toolBusy || _ghost) return true;
        if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.G)
        {
            if (!repeat) StartGuide();
            return true;
        }
        if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.R)
        {
            if (!repeat) ToggleRecording();
            return true;
        }
        if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && key is Key.A or Key.B or Key.T)
        {
            var task = key == Key.A ? AreaTask.Review : key == Key.B ? AreaTask.Board : AreaTask.Recognize;
            if (!repeat) RunToolAsync(() => CaptureAreaAsync(task));
            return true;
        }
        if (modifiers == ModifierKeys.Control)
        {
            switch (key)
            {
                case Key.I: if (!repeat) RunToolAsync(() => ImportImageAsync()); return true;
                case Key.W: if (!repeat) RunTool(WindowInkOptions); return true;
                case Key.V:
                    try { if (!Clipboard.ContainsImage()) return false; }
                    catch (System.Runtime.InteropServices.COMException) { return true; }
                    if (!repeat) RunToolAsync(PasteImageAsync);
                    return true;
                case Key.L: if (!repeat) RunTool(LayerManager); return true;
                case Key.G: if (!repeat) RunTool(PageManager); return true;
                case Key.D0 or Key.NumPad0: _overlayWindow!.SetView(BoardView.Home); return true;
                case Key.D1 or Key.NumPad1: _overlayWindow!.FitBoard(); return true;
            }
        }
        if (modifiers != ModifierKeys.None) return false;
        switch (key)
        {
            case Key.F2:
                if (!repeat) ShowWheel();
                return true;
            case Key.F6:
                if (!repeat && _overlayWindow?.CurrentTool != ToolType.Cursor)
                {
                    CloseAllPopupsImmediately();
                    _ghost = true;
                    _overlayWindow?.SetInteractive(false);
                    RefreshPresentation();
                    _ghostTimer.Start();
                }
                return true;
            case Key.F7:
                if (!repeat) ShowTools();
                return true;
            case Key.Escape when _linkRequest != null:
                EndLinkRequest();
                return true;
            case Key.Escape when _overlayWindow?.PanMode == true:
                _overlayWindow.SetPanMode(false);
                return true;
            case Key.Escape when _overlayWindow?.IsReplaying == true:
                _overlayWindow.StopReplay();
                return true;
            default: return false;
        }
    }

    private void EndGhost()
    {
        if (!_ghost) return;
        _ghost = false;
        _ghostTimer.Stop();
        if (_overlayWindow != null) _overlayWindow.SetInteractive(_overlayWindow.CurrentTool != ToolType.Cursor);
        RefreshPresentation();
    }

    private void RefreshPresentation()
    {
        if (_overlayWindow == null) return;
        _overlayWindow.SetPresentationMessage(_ghost ? "Click through   ·   release F6 to draw" :
            _linkRequest != null ? "Switch to the window to link it   ·   Esc to cancel" :
            _overlayWindow.IsReplaying ? "Replaying ink   ·   Esc to stop" : _clock.Message);
    }

    private void CommitOptions()
    {
        _settings.Save();
        _overlayWindow!.ConfigureTools(_settings);
        UpdateTooltipsWithHotkeys();
    }

    private void RunTool(Action action) => RunToolAsync(() => { action(); return Task.CompletedTask; });

    private async void RunToolAsync(Func<Task> action)
    {
        if (_toolBusy || _fileBusy || _draggingSize || _overlayWindow == null) return;
        _toolBusy = true;
        try
        {
            CloseAllPopupsImmediately();
            _overlayWindow.CommitActiveText();
            await action();
        }
        catch (Exception ex)
        {
            Logger.LogException("Tool", ex);
            MessageBox.Show(this, ex.Message, "Scribo", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { _toolBusy = false; }
    }

    private void Tools_Click(object sender, RoutedEventArgs e) => ShowTools();

    private record Tile(string Name, string Icon, Action Click, string? Hint = null, bool Active = false);

    private void Section(string title, params Tile[] items)
    {
        toolsList.Children.Add(new TextBlock
        {
            Text = title,
            FontWeight = FontWeights.Bold,
            FontSize = 11,
            Foreground = ToolDialog.Accent,
            Margin = new Thickness(6, 9, 4, 4)
        });
        var rows = new UniformGrid { Columns = 2 };
        foreach (var item in items)
        {
            var content = new DockPanel();
            content.Children.Add(new TextBlock
            {
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 15,
                Foreground = ToolDialog.Accent,
                Text = item.Icon,
                VerticalAlignment = VerticalAlignment.Center,
                Width = 24
            });
            content.Children.Add(new TextBlock
            {
                Text = item.Name,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = ToolDialog.Ink,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 12
            });
            var button = new Button
            {
                Content = content,
                ToolTip = item.Hint ?? item.Name,
                Style = (Style)FindResource("ShapeMenuItemStyle"),
                Margin = new Thickness(3),
                Padding = new Thickness(9, 8, 5, 8)
            };
            if (item.Active) button.Background = ToolDialog.Yellow;
            AutomationProperties.SetName(button, item.Name);
            button.Click += (_, _) =>
            {
                toolsPopup.IsOpen = false;
                item.Click();
            };
            rows.Children.Add(button);
        }
        toolsList.Children.Add(rows);
    }

    private void ShowTools()
    {
        if (_overlayWindow == null || _fileBusy || _toolBusy) return;
        CloseAllPopupsImmediately();
        toolsList.Children.Clear();
        toolsList.Children.Add(new TextBlock
        {
            Text = "Tools",
            Foreground = ToolDialog.Ink,
            FontWeight = FontWeights.Bold,
            FontSize = 18,
            Margin = new Thickness(5, 0, 0, 0)
        });
        Section("DRAW",
            new Tile("Custom color", "\uE790", () => RunTool(PickCustomColor)),
            new Tile("Eyedropper", "\uEF3C", () => RunToolAsync(SampleColorAsync)),
            new Tile("Smart shapes", "\uE7C1", () => { _settings.RecognizeShapes = !_settings.RecognizeShapes; CommitOptions(); },
                "Toggle freehand shape recognition for the pen", _settings.RecognizeShapes),
            new Tile("Eraser options", "\uE75C", () => RunTool(EraserOptions), "Choose partial or whole-stroke erasing", _settings.PartialEraser));
        Section("ORGANIZE",
            new Tile("Pages", "\uE8FD", () => RunTool(PageManager), "Browse, duplicate and move pages · Ctrl+G"),
            new Tile("Layers", "\uE81E", () => RunTool(LayerManager), "Switch, hide or lock layers · Ctrl+L"),
            new Tile("Pan board", "\uE7C2", PanBoard, "Pan the board by dragging", _overlayWindow.PanMode),
            new Tile("Zoom & fit", "\uE8A3", () => RunTool(BoardZoom), "Zoom the board or fit all content"),
            new Tile("Window ink", "\uE8A7", () => RunTool(WindowInkOptions), "Link drawings to windows · Ctrl+W", _following),
            new Tile("Recent sessions", "\uE81C", () => _ = RunSessionActionAsync(SessionAction.Recent), "Recent sessions and recovery · Ctrl+Shift+O"));
        Section("PRESENT",
            new Tile("Magnifier", "\uE71E", () => RunTool(MagnifierOptions), "Lens size and magnification", _overlayWindow.IsMagnifierActive),
            new Tile("Timer & breaks", "\uE916", () => RunTool(TimerOptions), Active: _clock.Active),
            new Tile(_overlayWindow.IsReplaying ? "Stop replay" : "Replay ink", "\uE768", () => RunTool(Replay), Active: _overlayWindow.IsReplaying),
            new Tile("Tool wheel", "\uECA5", ShowWheel, "Right-click a drawing surface or press F2"));
        Section("CAPTURE",
            new Tile(_recordBar == null ? "Record screen" : "Stop recording", "\uE714", ToggleRecording,
                "Record an area with optional camera and microphone · Ctrl+Shift+R", _recordBar != null),
            new Tile("Create guide", "\uE8A5", StartGuide, "Make a guide from screenshots of clicks · Ctrl+Shift+G"),
            new Tile("To board", "\uE8B9", () => RunToolAsync(() => CaptureAreaAsync(AreaTask.Board)), "Capture an area on a new board · Ctrl+Shift+B"),
            new Tile("Area & redact", "\uE722", () => RunToolAsync(() => CaptureAreaAsync(AreaTask.Review)), "Select, redact, pixelate or blur · Ctrl+Shift+A"),
            new Tile("Extract text", "\uE8D2", () => RunToolAsync(() => CaptureAreaAsync(AreaTask.Recognize)), "Extract English text offline · Ctrl+Shift+T"),
            new Tile("Edit image", "\uE70F", () => RunToolAsync(() => ImportImageAsync(review: true)), "Redact or extract text from an image file"),
            new Tile("Insert image", "\uEB9F", () => RunToolAsync(() => ImportImageAsync()), "Place an image on the selected layer · Ctrl+I"),
            new Tile("Paste image", "\uE77F", () => RunToolAsync(PasteImageAsync), "Paste an image from the clipboard · Ctrl+V"),
            new Tile("Quick save", "\uE74E", () => _ = RunSessionActionAsync(SessionAction.QuickSave), "Save all displays · Ctrl+Shift+C"),
            new Tile("Save folder", "\uE838", () => RunTool(() => ChooseQuickFolder()), _settings.QuickSaveFolder));
        toolsList.Children.Add(new TextBlock
        {
            Text = "Hold F6 to click through ink  ·  F7 opens Tools",
            Foreground = Brushes.SlateGray,
            FontSize = 12,
            Margin = new Thickness(6, 12, 4, 3)
        });
        toolsScroll.MaxHeight = Math.Max(150, SystemParameters.WorkArea.Height - 140);
        toolsScroll.ScrollToTop();
        toolsPopup.Placement = _isVertical ? PlacementMode.Right : PlacementMode.Bottom;
        toolsPopup.HorizontalOffset = _isVertical ? 10 : -180;
        toolsPopup.VerticalOffset = _isVertical ? -180 : 10;
        toolsPopup.IsOpen = true;
    }

    private void ShowWheel()
    {
        if (_overlayWindow == null) return;
        CloseAllPopupsImmediately();
        radialWheel.Children.Clear();
        radialWheel.Children.Add(new System.Windows.Shapes.Ellipse
        {
            Width = 300,
            Height = 300,
            Fill = ToolDialog.Ink,
            Opacity = 0.96
        });
        void Add(string text, string glyph, double x, double y, Action choose, bool active)
        {
            var label = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            label.Children.Add(new TextBlock
            {
                Text = glyph,
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                Foreground = ToolDialog.Ink,
                TextAlignment = TextAlignment.Center,
                FontSize = 16,
                FontWeight = FontWeights.Normal
            });
            label.Children.Add(new TextBlock { Text = text, Margin = new Thickness(0, 4, 0, 0), TextAlignment = TextAlignment.Center });
            var b = new Button
            {
                Content = label,
                Width = 62,
                Height = 53,
                Padding = new Thickness(0),
                Margin = new Thickness(0),
                Style = (Style)FindResource("ShapeMenuItemStyle"),
                FontWeight = FontWeights.SemiBold,
                FontSize = 12,
                Foreground = ToolDialog.Ink
            };
            if (active) b.Background = ToolDialog.Yellow;
            b.Click += (_, _) => { radialPopup.IsOpen = false; choose(); };
            AutomationProperties.SetName(b, text);
            Canvas.SetLeft(b, x - b.Width / 2);
            Canvas.SetTop(b, y - b.Height / 2);
            radialWheel.Children.Add(b);
        }
        var tools = new (string Title, RadioButton Button, ToolType Tool)[]
        {
            ("Pen", toolPen, ToolType.Pen), ("Marker", toolHighlighter, ToolType.Highlighter),
            ("Laser", toolLaser, ToolType.Laser), ("Text", toolText, ToolType.Text),
            ("Step", toolBadge, ToolType.StepBadge), ("Shape", toolShapes, _currentShapeTool),
            ("Eraser", toolEraser, ToolType.Eraser), ("Select", toolSelect, ToolType.Select)
        };
        string[] icons = ["\uE70F", "\uE7E6", "\uE945", "\uE8D2", "\uE8EF", "\uE7C1", "\uE75C", "\uE7C2"];
        for (int i = 0; i < tools.Length; i++)
        {
            var entry = tools[i];
            double angle = i * Math.PI / 4;
            Add(entry.Title, icons[i], 150 + 103 * Math.Sin(angle), 150 - 103 * Math.Cos(angle),
                () => { entry.Button.IsChecked = true; _overlayWindow.SetTool(entry.Tool); },
                _overlayWindow.CurrentTool == entry.Tool);
        }
        Add("Cursor", "\uE962", 150, 150, SwitchToCursorMode, _overlayWindow.CurrentTool == ToolType.Cursor);
        radialPopup.VerticalOffset = radialPopup.HorizontalOffset = -150;
        radialPopup.IsOpen = true;
    }

    private void EraserOptions_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        RunTool(EraserOptions);
    }

    private void EraserOptions()
    {
        var dialog = new ToolDialog(this, "Eraser", "Erase a section of a line or remove the whole stroke. Select objects to delete them.");
        var partial = dialog.Add(new CheckBox { Content = "Erase only the part I touch", IsChecked = _settings.PartialEraser });
        var width = dialog.Range("Diameter", 4, 100, _settings.EraserDiameter, " px");
        dialog.Command("Cancel", dialog.Close);
        dialog.Command("Use eraser", () =>
        {
            _settings.PartialEraser = partial.IsChecked == true;
            _settings.EraserDiameter = (int)width.Value;
            CommitOptions();
            toolEraser.IsChecked = true;
            _overlayWindow!.SetTool(ToolType.Eraser);
            dialog.Close();
        }, true).IsDefault = true;
        dialog.ShowDialog();
    }

    private void MagnifierOptions()
    {
        var dialog = new ToolDialog(this, "Magnifier", $"Use {_settings.KeyMagnifier} to turn the lens on or off.");
        var zoom = dialog.Range("Magnification", 2, 8, _settings.Magnification, "×");
        var diameter = dialog.Range("Lens diameter", 120, 480, _settings.LensDiameter, " px", 20);
        dialog.Command("Cancel", dialog.Close);
        dialog.Command("Show magnifier", () =>
        {
            _settings.Magnification = (int)zoom.Value;
            _settings.LensDiameter = (int)diameter.Value;
            CommitOptions();
            btnMagnifier.IsChecked = true;
            _overlayWindow!.IsMagnifierActive = true;
            dialog.Close();
        }, true).IsDefault = true;
        dialog.ShowDialog();
    }

    private void Replay()
    {
        if (_overlayWindow!.IsReplaying) _overlayWindow.StopReplay();
        else if (!_overlayWindow.StartReplay())
            MessageBox.Show(this, "Draw a pen stroke or show hidden drawings first.", "Replay ink");
    }

    private void TimerOptions()
    {
        var dialog = new ToolDialog(this, "Presentation timer", "Count down a talk, then start an optional break. Set the break to zero to finish after the talk.");
        var minutes = dialog.Range("Talk", 1, 180, _settings.TimerMinutes, " min");
        var rest = dialog.Range("Break", 0, 30, _settings.BreakMinutes, " min");
        if (_clock.Active)
        {
            dialog.Command("Stop", () => { _clock.Stop(); _clockTimer.Stop(); RefreshPresentation(); dialog.Close(); });
            if (!_clock.Finished)
                dialog.Command(_clock.Running ? "Pause" : "Resume", () =>
                {
                    _clock.TogglePause();
                    _clockTimer.IsEnabled = _clock.Running;
                    RefreshPresentation();
                    dialog.Close();
                });
        }
        dialog.Command("Cancel", dialog.Close);
        dialog.Command(_clock.Active ? "Restart" : "Start", () =>
        {
            _settings.TimerMinutes = (int)minutes.Value;
            _settings.BreakMinutes = (int)rest.Value;
            _settings.Save();
            _clock.Start(TimeSpan.FromMinutes(minutes.Value), TimeSpan.FromMinutes(rest.Value));
            _clockTimer.Start();
            RefreshPresentation();
            dialog.Close();
        }, true);
        dialog.ShowDialog();
    }
}
