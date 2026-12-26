using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Scribo;

public partial class MainWindow
{
    private readonly SessionLibrary _library = SessionLibrary.Default();
    private RecoveryJournal _journal = null!;
    private readonly DispatcherTimer _draftTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    private string? _draftError;

    private void InitializeLibrary()
    {
        _journal = new RecoveryJournal(_library);
        _draftTimer.Tick += async (_, _) => await UpdateDraftAsync();
        _draftTimer.Start();
        Dispatcher.InvokeAsync(() =>
        {
            try
            {
                if (_library.Drafts().Count != 0 && IsVisible)
                    _ = RunSessionActionAsync(SessionAction.Recent);
            }
            catch (Exception ex) { DraftError(ex); }
        }, DispatcherPriority.ContextIdle);
    }

    private void DraftError(Exception ex)
    {
        Logger.LogException("Session recovery", ex);
        if (_draftError == null) _overlayWindow?.ShowViewHint("Recovery unavailable   ·   save with Ctrl+S");
        _draftError = ex.Message;
        sessionStatus.ToolTip = ex.Message;
        UpdateSessionStatus();
    }

    private async Task UpdateDraftAsync()
    {
        if (!_settings.AutoRecover || _fileBusy || _closingConfirmed || _journal.Busy || _overlayWindow == null) return;
        try
        {
            var data = _overlayWindow.RecoverySnapshot();
            if (data != null)
                await _journal.SaveAsync(data);
            else if (_journal.Active.HasValue)
                await _journal.ClearAsync();
            else return;
            _draftError = null;
            sessionStatus.ToolTip = null;
            UpdateSessionStatus();
        }
        catch (Exception ex) { DraftError(ex); }
    }

    private async Task FinishDraftAsync()
    {
        try
        {
            await _journal.ClearAsync();
            if (_draftError != null)
            {
                _draftError = null;
                sessionStatus.ToolTip = null;
                UpdateSessionStatus();
            }
        }
        catch (Exception ex) { DraftError(ex); }
    }

    private async Task RememberAsync(string file, ScriboSession data)
    {
        if (!_settings.RememberSessions) return;
        try
        {
            BitmapSource? image = null;
            try { image = _overlayWindow!.RecentThumbnail(data); }
            catch (Exception ex) { Logger.LogException("Recent preview", ex); }
            await Task.Run(() => _library.Remember(file, data.Boards.Length, image == null ? null : ImageData.Encode(image)));
        }
        catch (Exception ex)
        {
            Logger.LogException("Recent session", ex);
            _overlayWindow?.ShowViewHint("Could not update the recent session list");
        }
    }

    private static Button RecentRow(RecentSession recent, Action open)
    {
        var row = new DockPanel();
        if (recent.Preview != null)
        {
            try
            {
                row.Children.Add(new Image
                {
                    Source = ImageData.FromPng(recent.Preview),
                    Width = 104,
                    Height = 60,
                    Margin = new Thickness(0, 0, 16, 0)
                });
            }
            catch (Exception ex) { Logger.LogException("Recent preview", ex); }
        }
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(new TextBlock
        {
            Text = Path.GetFileName(recent.File),
            TextTrimming = TextTrimming.CharacterEllipsis,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold
        });
        info.Children.Add(new TextBlock
        {
            Text = $"{recent.Used.ToLocalTime():dd MMM yyyy  HH:mm}   ·   {recent.Pages} board {(recent.Pages == 1 ? "page" : "pages")}",
            FontSize = 12,
            Foreground = ToolDialog.Accent,
            Margin = new Thickness(0, 2, 0, 2)
        });
        info.Children.Add(new TextBlock
        {
            Text = recent.File,
            TextTrimming = TextTrimming.CharacterEllipsis,
            FontWeight = FontWeights.Normal,
            FontSize = 12,
            Foreground = Brushes.SlateGray
        });
        row.Children.Add(info);
        var button = ToolDialog.ActionButton("", open);
        button.Content = row;
        button.ToolTip = recent.File;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        System.Windows.Automation.AutomationProperties.SetName(button, "Open " + recent.File);
        return button;
    }

    private (string? File, Guid? Recovery) ShowLibrary()
    {
        string? file = null;
        Guid? restore = null;
        var entries = _library.Recent();
        var drafts = _library.Drafts().Where(d => d.Id != _journal.Active).ToList();
        var dialog = new ToolDialog(this, drafts.Count == 0 ? "Recent sessions" : "Recover unsaved work",
            drafts.Count == 0 ? "Open a saved session or change what Scribo keeps on this PC." :
            "Scribo found unsaved work. Restore a draft as an untitled session or keep it here for later.", 600);
        if (_draftError != null) dialog.Error(_draftError);
        if (drafts.Count != 0)
        {
            dialog.Label("Available drafts");
            var pending = dialog.Add(new StackPanel());
            foreach (var draft in drafts)
            {
                var row = new DockPanel();
                var discard = ToolDialog.ActionButton("Discard", () =>
                {
                    if (MessageBox.Show(dialog, "Permanently delete this recovery draft?", "Scribo",
                        MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                    try { _library.DeleteDraft(draft.Id); pending.Children.Remove(row); }
                    catch (Exception ex) { dialog.Error(ex.Message); }
                });
                DockPanel.SetDock(discard, Dock.Right);
                row.Children.Add(discard);
                row.Children.Add(ToolDialog.ActionButton($"Restore draft    ·    {draft.Modified.ToLocalTime():dd MMM yyyy  HH:mm}", () =>
                {
                    restore = draft.Id;
                    file = _library.DraftPath(draft.Id);
                    dialog.Close();
                }, true));
                pending.Children.Add(row);
            }
        }

        dialog.Label("On this PC");
        var recovery = dialog.Add(new CheckBox
        {
            Content = "Save a recovery copy of unsaved work every 15 seconds",
            IsChecked = _settings.AutoRecover
        });
        recovery.Click += (_, _) =>
        {
            if (recovery.IsChecked != true && _journal.Active.HasValue &&
                MessageBox.Show(dialog, "Stop autosave and remove the current recovery copy? Your drawing stays open.",
                    "Scribo", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                recovery.IsChecked = true;
                return;
            }
            _settings.AutoRecover = recovery.IsChecked == true;
            _settings.Save();
        };
        var remember = dialog.Add(new CheckBox
        {
            Content = "Remember up to 10 file paths and thumbnail previews",
            IsChecked = _settings.RememberSessions
        });
        remember.Click += (_, _) =>
        {
            _settings.RememberSessions = remember.IsChecked == true;
            _settings.Save();
        };

        dialog.Label("Recently opened or saved");
        var recent = dialog.Add(new StackPanel());
        void Refresh()
        {
            recent.Children.Clear();
            if (entries.Count == 0)
                recent.Children.Add(new TextBlock { Text = "No recent files.", Foreground = Brushes.SlateGray });
            foreach (var item in entries)
                recent.Children.Add(RecentRow(item, () => { file = item.File; dialog.Close(); }));
        }
        Refresh();
        var clear = dialog.Command("Clear recent list", () =>
        {
            try { _library.ClearRecent(); entries.Clear(); Refresh(); }
            catch (Exception ex) { dialog.Error(ex.Message); }
        });
        clear.ToolTip = "Remove the list and cached previews. Saved drawings are kept.";
        clear.IsEnabled = entries.Count > 0;
        clear.Click += (_, _) => clear.IsEnabled = entries.Count > 0;
        dialog.Command(drafts.Count == 0 ? "Done" : "Keep for later", dialog.Close);
        dialog.ShowDialog();
        return (file, restore);
    }
}
