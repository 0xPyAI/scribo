using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Scribo;

public partial class MainWindow
{
    private const string SessionFilter = "Scribo session (*.scribo)|*.scribo";
    private string? _sessionPath;
    private bool _fileBusy;
    private bool _closingConfirmed;

    private enum SessionAction { New, Open, Recent, Save, SaveAs, Export, CopyScreenshot, SaveScreenshot, QuickSave, Exit }

    internal static string? DroppedSession(IDataObject data) =>
        data.GetData(DataFormats.FileDrop, autoConvert: false) is string[] { Length: 1 } files &&
        files[0].EndsWith(".scribo", StringComparison.OrdinalIgnoreCase) ? files[0] : null;

    private void Session_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = !_fileBusy && !_toolBusy && (DroppedSession(e.Data) != null || DroppedImage(e.Data) != null)
            ? e.AllowedEffects & DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void Session_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (DroppedSession(e.Data) is string path)
            await RunSessionActionAsync(SessionAction.Open, path);
        else if (DroppedImage(e.Data) is string image)
            RunToolAsync(() => ImportImageAsync(image));
    }

    private void BtnSession_Click(object sender, RoutedEventArgs e)
    {
        CloseAllPopupsImmediately();
        if (!_isVertical)
            sessionPopup.HorizontalOffset = (btnSession.ActualWidth - sessionPopupBorder.Width) / 2 -
                sessionPopupBorder.Margin.Left;
        sessionPopup.IsOpen = true;
    }

    private async void SessionAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && Enum.TryParse<SessionAction>(tag, out var action))
            await RunSessionActionAsync(action);
    }

    private void UpdateSessionStatus()
    {
        if (_overlayWindow == null) return;
        bool changed = _overlayWindow.HasUnsavedChanges;
        int count = _overlayWindow.TotalBoardPages;
        string name = Path.GetFileName(_sessionPath) ?? "Untitled session";
        string pages = count == 1 ? "1 board page" : $"{count} board pages";
        string status = changed ? "Unsaved changes" : _sessionPath == null ? "Desktop" : "Saved";
        if (_draftError != null) status = "Recovery unavailable";
        if (_overlayWindow.CurrentBoardMode == OverlayWindow.BoardMode.Transparent && _overlayWindow.SheetName is string sheet)
            pages = sheet;
        Title = $"{(changed ? "*" : "")}{name} — Scribo";
        sessionName.Text = name;
        sessionName.ToolTip = _sessionPath;
        sessionStatus.Text = $"{status}  ·  {pages}";
        unsavedDot.Visibility = changed ? Visibility.Visible : Visibility.Collapsed;
        btnSession.ToolTip = $"{name} ({status})\nNew, open, save (Ctrl+S), or export a drawing";
        exportHint.Text = _overlayWindow.CurrentBoardMode == OverlayWindow.BoardMode.Transparent
            ? "Transparent PNG without the desktop"
            : $"Board page {_overlayWindow.CurrentBoardPage} as PNG without the desktop";
    }

    private async Task RunSessionActionAsync(SessionAction action, string? path = null)
    {
        if (_fileBusy || _toolBusy || _overlayWindow == null || _draggingSize) return;
        _fileBusy = true;
        bool replacing = action is SessionAction.New or SessionAction.Open or SessionAction.Exit or SessionAction.Recent;
        try
        {
            CloseAllPopupsImmediately();
            _overlayWindow.CommitActiveText();
            if (replacing)
            {
                toolbarPanel.IsEnabled = false;
                _overlayWindow.IsEnabled = false;
            }
            Guid? recovery = null;
            if (action == SessionAction.Recent)
            {
                bool recovering = _settings.AutoRecover;
                (path, recovery) = ShowLibrary();
                if (recovering && !_settings.AutoRecover && _journal.Active.HasValue) await FinishDraftAsync();
                if (path == null) return;
                action = SessionAction.Open;
            }
            if (action is SessionAction.Save or SessionAction.SaveAs)
            {
                await SaveSessionAsync(action == SessionAction.SaveAs);
                return;
            }
            if (action == SessionAction.Export)
            {
                await ExportDrawingAsync();
                return;
            }
            if (action is SessionAction.CopyScreenshot or SessionAction.SaveScreenshot or SessionAction.QuickSave)
            {
                await ScreenshotAsync(action);
                return;
            }

            if (action == SessionAction.Open && path == null)
            {
                var dialog = new OpenFileDialog { Title = "Open Scribo session", Filter = SessionFilter };
                if (dialog.ShowDialog(this) != true) return;
                path = dialog.FileName;
            }

            if (_overlayWindow.HasUnsavedChanges)
            {
                if (!IsVisible || WindowState == WindowState.Minimized) RestoreWindow();
                var choice = MessageBox.Show(this,
                    $"Save changes to {sessionName.Text}?\n\nThis includes desktop ink, window sheets and all board pages.",
                    "Scribo", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Yes);
                if (choice == MessageBoxResult.Cancel) return;
                if (choice == MessageBoxResult.Yes && !await SaveSessionAsync(saveAs: false)) return;
            }

            if (action == SessionAction.Exit)
            {
                _closingConfirmed = true;
                await FinishDraftAsync();
                _ = Dispatcher.BeginInvoke(Close);
                return;
            }

            // Read and validate the entire replacement before changing any live canvases.
            var session = path == null ? ScriboSession.Empty : await WithBusyUi(() => SessionFile.Read(path));
            _overlayWindow.LoadSession(session, recovered: recovery != null);
            ResetWindowLinks();
            _sessionPath = recovery == null ? path : null;
            eyeIcon.Opacity = 1;
            SwitchToCursorMode();
            UpdateBoardUi(_overlayWindow.CurrentBoardMode);
            UpdateSessionStatus();
            await FinishDraftAsync();
            if (recovery is Guid id) _journal.Adopt(id);
            else if (path != null) await RememberAsync(path, session);
        }
        catch (Exception ex)
        {
            Logger.LogException("Session file", ex);
            MessageBox.Show(this, ex.Message, "Scribo could not complete the file operation",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            if (replacing)
            {
                toolbarPanel.IsEnabled = true;
                _overlayWindow.IsEnabled = true;
            }
            _fileBusy = false;
        }
    }

    private async Task<bool> SaveSessionAsync(bool saveAs)
    {
        string? path = _sessionPath;
        if (path == null || saveAs)
        {
            var dialog = new SaveFileDialog
            {
                Title = "Save Scribo session",
                Filter = SessionFilter,
                DefaultExt = ".scribo",
                FileName = path == null ? $"Scribo_{DateTime.Now:yyyyMMdd_HHmmss}.scribo" : Path.GetFileName(path)
            };
            if (dialog.ShowDialog(this) != true) return false;
            path = dialog.FileName;
        }

        if (!path.EndsWith(".scribo", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a file with the .scribo extension.");
        if (_library.IsDraft(path))
            throw new InvalidDataException("Choose a location outside the recovery folder.");
        var session = _overlayWindow!.CaptureSession();
        await WithBusyUi(() => SessionFile.Write(path, session));
        _sessionPath = path;
        _overlayWindow.MarkSessionSaved(session);
        await FinishDraftAsync();
        await RememberAsync(path, session);
        return true;
    }

    private async Task ExportDrawingAsync()
    {
        var dialog = new SaveFileDialog
        {
            Title = "Export drawing without desktop",
            Filter = "PNG image (*.png)|*.png",
            DefaultExt = ".png",
            FileName = $"Drawing_{DateTime.Now:yyyyMMdd_HHmmss}.png"
        };
        if (dialog.ShowDialog(this) != true) return;
        string path = dialog.FileName;
        if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a file with the .png extension.");
        var image = _overlayWindow!.RenderDrawing();
        await WithBusyUi(() => ScreenCaptureHelper.SaveImage(image, path));
        if (_settings.ShowNotification)
            _trayHelper?.ShowBalloon("Drawing exported", "Saved the current canvas without capturing the desktop.");
    }

    private async Task<BitmapSource> CaptureDesktopAsync()
    {
        double previousOpacity = Opacity;
        try
        {
            // Restore the ink under the toolbar, then let WPF and the compositor present the frame.
            _overlayWindow!.DismissHint();
            _overlayWindow.SetExclusionZone(Rect.Empty);
            Opacity = 0;
            await Dispatcher.Yield(DispatcherPriority.Background);
            if (NativeMethods.DwmFlush() != 0) await Task.Delay(50);
            return ScreenCaptureHelper.CaptureScreen();
        }
        finally
        {
            Opacity = previousOpacity;
            UpdateOverlayExclusionZone();
        }
    }

    private void ChooseQuickFolder_Click(object sender, RoutedEventArgs e)
    {
        CloseAllPopupsImmediately();
        ChooseQuickFolder();
    }

    private bool ChooseQuickFolder()
    {
        var picker = new OpenFolderDialog { Title = "Choose a folder for full-screen screenshots" };
        if (Directory.Exists(_settings.QuickSaveFolder)) picker.InitialDirectory = _settings.QuickSaveFolder;
        if (picker.ShowDialog(this) != true) return false;
        _settings.QuickSaveFolder = picker.FolderName;
        _settings.Save();
        return true;
    }

    private async Task ScreenshotAsync(SessionAction action)
    {
        if (action == SessionAction.QuickSave && !Directory.Exists(_settings.QuickSaveFolder) && !ChooseQuickFolder()) return;
        var image = await CaptureDesktopAsync();
        if (action == SessionAction.QuickSave)
        {
            string name = $"Scribo_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png";
            string target = Path.Combine(_settings.QuickSaveFolder, name);
            await WithBusyUi(() => ScreenCaptureHelper.SaveImage(image, target, overwrite: false));
            if (_settings.ShowNotification) _trayHelper?.ShowBalloon("Screenshot saved", target);
            return;
        }
        if (action == SessionAction.CopyScreenshot)
        {
            await ScreenCaptureHelper.CopyToClipboardAsync(image);
            if (_settings.ShowNotification)
                _trayHelper?.ShowBalloon("Screenshot copied", "Your screenshot is ready to paste.");
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Save screenshot",
            Filter = "PNG image (*.png)|*.png|JPEG image (*.jpg, *.jpeg)|*.jpg;*.jpeg",
            DefaultExt = ".png",
            FileName = $"Scribo_{DateTime.Now:yyyyMMdd_HHmmss}",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)
        };
        if (dialog.ShowDialog(this) != true) return;
        string path = dialog.FileName;
        await WithBusyUi(() => ScreenCaptureHelper.SaveImage(image, path));
        if (_settings.ShowNotification)
            _trayHelper?.ShowBalloon("Screenshot saved", "Your screenshot has been saved to your PC.");
    }

    private Task WithBusyUi(Action work) => WithBusyUi(() => { work(); return true; });

    private async Task<T> WithBusyUi<T>(Func<T> work)
    {
        bool toolbarEnabled = toolbarPanel.IsEnabled;
        bool overlayEnabled = _overlayWindow!.IsEnabled;
        toolbarPanel.IsEnabled = false;
        _overlayWindow.IsEnabled = false;
        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            return await Task.Run(work);
        }
        finally
        {
            Mouse.OverrideCursor = null;
            _overlayWindow.IsEnabled = overlayEnabled;
            toolbarPanel.IsEnabled = toolbarEnabled;
        }
    }
}
