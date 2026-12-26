using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Scribo;

public partial class MainWindow
{
    private readonly DispatcherTimer _windowTimer = new() { Interval = TimeSpan.FromMilliseconds(160) };
    private WindowLinks _links = new();
    private bool _following;
    private long _nextLinkCheck;
    private record LinkRequest(Guid? Sheet, string Name, long Deadline);
    private LinkRequest? _linkRequest;

    private void ResetWindowLinks()
    {
        _links = new WindowLinks();
        _following = false;
        EndLinkRequest();
    }

    private void EndLinkRequest()
    {
        _linkRequest = null;
        if (!_links.Any) _following = false;
        _windowTimer.IsEnabled = _following && _overlayWindow?.IsVisible == true;
        RefreshPresentation();
    }

    private void BeginLink(Guid? sheet, string name)
    {
        SetBoardMode(OverlayWindow.BoardMode.Transparent);
        SwitchToCursorMode();
        _linkRequest = new LinkRequest(sheet, name, Environment.TickCount64 + 20_000);
        RefreshPresentation();
        _windowTimer.Start();
    }

    private void FollowWindow()
    {
        if (_linkRequest != null && Environment.TickCount64 >= _linkRequest.Deadline)
        {
            EndLinkRequest();
            _overlayWindow?.ShowViewHint("Window link cancelled");
        }
        if (_overlayWindow is not { IsVisible: true } overlay || _toolBusy || _fileBusy ||
            _draggingSize || overlay.CurrentBoardMode != OverlayWindow.BoardMode.Transparent ||
            overlay.IsEditingText || Mouse.Captured != null || Stylus.Captured != null) return;
        if (_following && Environment.TickCount64 >= _nextLinkCheck)
        {
            _nextLinkCheck = Environment.TickCount64 + 2_000;
            _links.ForgetClosed();
            if (overlay.WindowId is Guid id && !_links.IsLinked(id)) overlay.SelectWindowSheet(null);
            if (!_links.Any)
            {
                _following = false;
                if (_linkRequest == null) _windowTimer.Stop();
            }
        }
        if (WindowIdentity.Foreground() is not { IsScribo: false, Position: Point position } active) return;
        var offset = overlay.PointFromScreen(position);
        ShowLinkedWindow(active, new BoardView(-offset.X, -offset.Y, 1));
    }

    private void ShowLinkedWindow(WindowIdentity active, BoardView origin)
    {
        if (_overlayWindow == null || active.IsScribo || !origin.IsValid || origin.Zoom != 1 ||
            _overlayWindow.CurrentBoardMode != OverlayWindow.BoardMode.Transparent) return;
        if (_linkRequest is { } request)
        {
            if (_links.Find(active) is Guid duplicate && duplicate != request.Sheet)
            {
                EndLinkRequest();
                _overlayWindow.SelectWindowSheet(duplicate, origin);
                _overlayWindow.ShowViewHint("Already linked   ·   " + _overlayWindow.SheetName);
                return;
            }
            var id = request.Sheet ?? _overlayWindow.AddWindowSheet(request.Name);
            _links.Link(id, active);
            _following = true;
            EndLinkRequest();
        }
        if (!_following) return;
        var sheet = _links.Find(active);
        _overlayWindow.SelectWindowSheet(sheet, sheet == null ? null : origin);
    }

    private void WindowInkOptions()
    {
        var overlay = _overlayWindow!;
        EndLinkRequest();
        _links.ForgetClosed();
        if (!_links.Any) _following = false;
        var dialog = new ToolDialog(this, "Window ink",
            "Name a sheet, choose Link next window, then switch to that app within 20 seconds. Scribo restores its ink when the window comes forward.", 550);
        var follow = dialog.Add(new CheckBox { Content = "Follow linked windows automatically", IsChecked = _following && _links.Any });
        follow.IsEnabled = _links.Any;
        follow.Click += (_, _) =>
        {
            _following = follow.IsChecked == true;
            _windowTimer.IsEnabled = _following;
        };
        var sheets = overlay.WindowNames.ToArray();

        void Show(Guid? id)
        {
            _following = false;
            _windowTimer.Stop();
            SetBoardMode(OverlayWindow.BoardMode.Transparent);
            overlay.SelectWindowSheet(id);
            dialog.Close();
        }

        if (sheets.Length > 0)
        {
            dialog.Label("Saved sheets");
            var list = dialog.Add(new ListBox { MaxHeight = 145, Padding = new Thickness(3) });
            foreach (var item in sheets)
            {
                var row = new ListBoxItem
                {
                    Content = item.Name + (_links.IsLinked(item.Id) ? "    ·    Linked" : "    ·    Unlinked"),
                    Padding = new Thickness(9, 6, 3, 6)
                };
                list.Items.Add(row);
                if (overlay.WindowId == item.Id) list.SelectedItem = row;
            }
            if (list.SelectedIndex < 0) list.SelectedIndex = 0;
            var buttons = dialog.Add(new WrapPanel { Margin = new Thickness(0, 5, 0, 4) });
            buttons.Children.Add(ToolDialog.ActionButton("Show", () => Show(sheets[list.SelectedIndex].Id)));
            buttons.Children.Add(ToolDialog.ActionButton("Link again", () =>
            {
                var item = sheets[list.SelectedIndex];
                dialog.Close();
                BeginLink(item.Id, item.Name);
            }));
            var unlink = ToolDialog.ActionButton("Unlink", () =>
            {
                var item = sheets[list.SelectedIndex];
                _links.Unlink(item.Id);
                if (overlay.WindowId == item.Id) Show(null);
                else dialog.Close();
                EndLinkRequest();
            });
            unlink.IsEnabled = _links.IsLinked(sheets[list.SelectedIndex].Id);
            list.SelectionChanged += (_, _) => unlink.IsEnabled = list.SelectedIndex >= 0 && _links.IsLinked(sheets[list.SelectedIndex].Id);
            buttons.Children.Add(unlink);
            buttons.Children.Add(ToolDialog.ActionButton("Delete", () =>
            {
                var item = sheets[list.SelectedIndex];
                if (MessageBox.Show(dialog, $"Delete “{item.Name}” and its ink history?", "Scribo",
                    MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                _links.Unlink(item.Id);
                overlay.RemoveWindowSheet(item.Id);
                EndLinkRequest();
                dialog.Close();
            }));
            dialog.Label("Show and Desktop pause automatic switching. Links last until you open another session or quit.");
        }

        int number = 1;
        while (sheets.Any(x => x.Name == $"Window {number}")) number++;
        dialog.Label("New sheet");
        var name = dialog.Add(new TextBox { Text = $"Window {number}", MaxLength = 60 });
        dialog.Loaded += (_, _) => { name.Focus(); name.SelectAll(); };
        dialog.Command("Desktop", () => Show(null));
        dialog.Command("Done", dialog.Close);
        var link = dialog.Command("Link next window", () =>
        {
            if (string.IsNullOrWhiteSpace(name.Text)) { dialog.Error("Name the sheet first."); return; }
            dialog.Close();
            BeginLink(null, name.Text.Trim());
        }, true);
        link.IsDefault = true;
        link.IsEnabled = sheets.Length < SessionFile.MaxWindows;
        dialog.ShowDialog();
    }
}
