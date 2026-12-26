# Scribo ✍️

[![.NET](https://img.shields.io/badge/.NET-9.0--windows-512BD4?style=flat-square&logo=dotnet)](https://dotnet.microsoft.com/)
[![Download the latest Scribo.exe for Windows x64](https://img.shields.io/github/v/release/0xPyAI/scribo?label=Download%20.EXE&style=flat-square&color=2ea44f&logo=windows)](https://github.com/0xPyAI/scribo/releases/latest/download/Scribo.exe)
[![Platform](https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011-0078D4?style=flat-square&logo=windows)](https://microsoft.com/)
[![Architecture](https://img.shields.io/badge/Architecture-WPF%20%2F%20Win32-blue?style=flat-square)](#architecture)
[![License](https://img.shields.io/badge/License-MIT-green?style=flat-square)](#license)

**Scribo** lets you draw over Windows apps and teach on a multi-page whiteboard. Capture an area, hide sensitive details, extract text offline, record a walkthrough or turn clicks into a step-by-step guide. Reopen your drawings later with their layers and images intact.

**[Download Scribo.exe for Windows x64](https://github.com/0xPyAI/scribo/releases/download/v1.1.0/Scribo.exe)** · [ZIP with examples](https://github.com/0xPyAI/scribo/releases/download/v1.1.0/Scribo-v1.1.0-win-x64.zip) · [v1.1.0 release notes](https://github.com/0xPyAI/scribo/releases/tag/v1.1.0)

[![Scribo showing the editable quick-start board and the open session menu](assets/session-preview.png)](assets/session-preview.png)

[Get started](#get-started) · [Screenshots](#screenshots) · [Tools](#tools) · [Capture and annotate](#capture-and-annotate) · [Save and share](#save-and-share) · [Keyboard shortcuts](#keyboard-shortcuts) · [Build and test](#build-and-test)

## Get started

On **Windows 10 or 11 (x64)**, download and double-click `Scribo.exe`. It includes the .NET Desktop Runtime and the English OCR model. No installer or SDK is needed. For the sample boards and tutorial, download the ZIP above, extract it, then open `Scribo.exe` from that folder.

1. Pick **Pen** (`P`) and draw. Press `Esc` to interact with the app underneath.
2. Press `B` to switch between desktop ink and the board. Right-click the board button for paper styles and split layouts.
3. Click the **yellow folder** or press `Ctrl+O` and open [examples/Quick-start.scribo](examples/Quick-start.scribo). You can also drag one `.scribo` file onto the toolbar.
4. Press `S` to move an object. Press `T` and double-click a label to edit it. Use `Ctrl+Shift+S` to save your own copy.
5. Press `F7` for Tools or `C` for the capture menu. Try `Ctrl+Shift+B` to capture an area on a new board.

### Download details

- The v1.1.0 executable is unsigned. To check a download, run `Get-FileHash .\Scribo.exe -Algorithm SHA256` in PowerShell and compare the hash with [SHA256SUMS.txt](https://github.com/0xPyAI/scribo/releases/download/v1.1.0/SHA256SUMS.txt). The ZIP contains the same EXE.
- [Video recording](#record-a-video) requires FFmpeg. If offline text extraction reports a missing runtime, install the [Microsoft Visual C++ v14 Redistributable for x64](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist).
- To upgrade, save your work and exit Scribo before replacing the EXE. Keep any portable `settings.json` and `ScriboData` folder beside it.

## Screenshots

### Annotate a chart

The yellow note, arrow and circle are Scribo drawings over a sample chart. Use the camera (`C`) to capture the chart with your annotations. Use `Ctrl+E` to export just the yellow marks on a transparent background.

[![Scribo highlighting 240 Saturday library visits on a chart, with the camera menu open](assets/screen-annotations.png)](assets/screen-annotations.png)

### Teach beside a slide

Right-click the board button, choose **Classroom Greenboard** and select the right-hand split. The slide stays interactive on the left while you work through the problem on the right.

[![A triangle on the left and a split greenboard on the right showing three numbered steps to find the missing side](assets/split-board.png)](assets/split-board.png)

### Try the drawing tools

Open the [Venn diagram](examples/Venn-diagram.scribo) with `Ctrl+O` and press `S` to move a filled ellipse. In [Field notes](examples/Field-notes.scribo), press `T` and double-click the heading to edit it. Click either screenshot for a closer look.

<p align="center">
  <a href="assets/shapes.png"><img src="assets/shapes.png" width="380" alt="Shapes menu with ellipse and fill selected above a Venn diagram of even and prime numbers"></a>
  <a href="assets/text-editing.png"><img src="assets/text-editing.png" width="380" alt="Editing the Field notes heading in bold italic Georgia on a ruled board with the formatting menu open"></a>
</p>

## Tools

Click the four blue tiles or press `F7`. Right-click anywhere on the drawing surface or press `F2` for a tool wheel at the pointer.

<p align="center">
  <a href="assets/tools.png"><img src="assets/tools.png" width="352" alt="Scribo Tools menu with drawing, presentation and capture controls"></a>
  <a href="assets/wheel.png"><img src="assets/wheel.png" width="280" alt="Circular tool wheel with pen, marker, laser, text, steps, shapes, eraser and selection"></a>
</p>

- **Custom color** accepts RGB sliders, opacity and hex values such as `#1464EF`. Save up to eight favorites, right-click one to remove it and choose Apply. **Eyedropper** freezes the screen so you can click a color. Press `Esc` to cancel.
- **Smart shapes** straightens single pen strokes that resemble lines, arrows, rectangles or ellipses. Toggle it off for handwriting. The setting is off by default.
- **Eraser options** switches between removing whole strokes and erasing only the touched area. Set the diameter from 4 to 100 pixels. You can also right-click the eraser.
- **Magnifier** adjusts the lens from 2× to 8× and its diameter from 120 to 480 pixels. Right-click the magnifier for its controls.
- **Replay ink** draws the current strokes in order over the existing objects. Playback uses a steady pace. `Esc`, a tool change or a new stroke ends playback without changing history.
- **Timer & breaks** counts down a talk and optionally starts a break. Reopen the controls to pause, resume, restart or dismiss the timer.
- **Quick save** writes a timestamped PNG of all displays and visible marks. Pick a folder on first use. Change it in Tools or the camera menu.

### Organize a board

- **Pages** (`Ctrl+G`) shows thumbnails in groups of six. Select a page, jump to a number, insert a blank page, duplicate the current one, or move it earlier or later. A duplicate starts with fresh history. Deleting a page also deletes its history and requires confirmation.
- **Layers** (`Ctrl+L`) works on desktop ink and each board page. Select a row to edit it. Create, rename, duplicate, lock, hide or reorder layers. Upper rows draw in front. Erase, select, clear and replay operate on the selected layer. Undo also restores removed layers.
- **Pan board** lets you drag with the left mouse button until you press `Esc` or change tools. With a drawing tool active, middle-drag also pans. Hold `Ctrl` and scroll to zoom around the pointer. **Zoom & fit** can fit all visible objects or reset the view. Each page remembers its position and zoom when saved.

<p align="center">
  <a href="assets/pages.png"><img src="assets/pages.png" width="380" alt="Board page thumbnails and controls for adding, moving or duplicating a page"></a>
  <a href="assets/layers.png"><img src="assets/layers.png" width="360" alt="An editable presenter notes layer above a locked layer"></a>
</p>

### Link ink to a window

Open **Tools → Window ink** (`Ctrl+W`). Name the sheet, choose **Link next window** and switch to the target app within 20 seconds. Pick a drawing tool and annotate. Use the cursor or hold `F6` to interact with other apps. Scribo brings back each linked window’s ink when it comes forward, and shows normal desktop ink for other windows.

Each sheet has its own layers and history. Ink follows the window’s top-left corner when it moves. It does not track scrolling, changes to the app’s content or individual browser tabs. Use **Show** to view a sheet manually, **Desktop** for shared ink or **Unlink** to keep the drawing without the live connection. Show and Desktop pause automatic switching. Re-enable it in Window ink.

Sessions keep the drawings and your labels. The live links stay in memory and expire when a session closes. After reopening, choose a sheet and **Link again** to reconnect it to an app.

## Capture and annotate

Open the camera (`C`) and choose an area action. Drag across the frozen screen, press `Enter` for all displays or `Esc` to cancel.

- **Capture to board** creates a new page with the screenshot on a locked layer and an empty drawing layer on top. Open Layers to unlock the capture if you want to resize it.
- **Crop & redact** opens a preview. Choose Redact, Pixelate or Blur, then drag across the image. Undo the last edit with `Ctrl+Z`. Copy the result, save a PNG or send it to a new board. To start with a local file, choose **Tools → Edit image**.
- **Extract text** reads English locally using the bundled OCR model. Correct any mistakes in the preview, then click **Copy text**. Small or stylized text may need a closer view.
- **Insert image** (`Ctrl+I`) adds a PNG, JPEG or BMP to the active layer. You can also drop one image on Scribo or paste a bitmap with `Ctrl+V`. Use Select (`S`) to move, resize or delete the image. The session embeds a copy of its pixels.

[![Reviewing three sample email addresses with solid redaction, pixelation and blur](assets/review.png)](assets/review.png)

**Use Redact for sensitive details.** It replaces the selected pixels with solid black before output. Check every edge. Blur and pixelation can leave details readable. Editing a copy does not change the original file, other board pages or previous clipboard entries.

### Record a video

Recording uses a separately installed [FFmpeg Windows build](https://ffmpeg.org/download.html#build-windows) with `gdigrab`, DirectShow, `libx264` and AAC. Add its `bin` folder to `PATH` before launching Scribo or choose the installed `ffmpeg.exe` in the recording dialog. Only video recording needs FFmpeg.

1. Choose **Camera → Record screen** (`Ctrl+Shift+R`). Drag over the area or press `Enter` for all displays. Select 15 or 30 fps and optionally limit the video to 1920 × 1080.
2. Leave both devices **Off** for a silent screen recording. To narrate or add a webcam inset, choose **Find devices** and select the inputs. The camera appears in the lower right. Only the selected audio input is recorded.
3. Choose the MP4 destination. A three-second countdown gives you time to cancel. The recording includes visible apps and ink in the selected rectangle. Move the toolbar outside it if needed.
4. Click **Stop** on the floating bar. When available, `Ctrl+Shift+F10` also works from another app. Minimizing or closing Scribo ends the recording. Wait for saving to finish.

<p align="center">
  <a href="assets/recording.png"><img src="assets/recording.png" width="430" alt="Recording settings with the pointer on, 30 fps video and both optional devices off"></a>
</p>

Choose an area from 64 × 64 pixels up to 32 megapixels. Video dimensions round down to even numbers for H.264. Protected content can appear blank. A crash can leave an unfinished recording in the destination folder. Drawing recovery covers session data only.

### Create a step-by-step guide

Use **Camera → Create guide** (`Ctrl+Shift+G`) to turn clicks into a walkthrough. [Download the sample HTML](examples/Invite-a-teammate.html) and open it locally to try a three-step guide with fictional data.

1. Name the guide, then drag over the app you want to show. Scribo hides its toolbar and drawings. Each left or right click inside the area captures a screenshot and marks the clicked position. The counter shows how many steps are ready.
2. Pause before entering private details. The guide tool does not log keystrokes, but any visible text can appear in a screenshot. Click **Review** or use `Ctrl+Shift+F10` when shown on the bar.
3. Review each step. Edit its caption, move it earlier or later, click the image to move the marker, or remove a step. **Read label near click** uses local English OCR to suggest a caption. **Redact image** changes the screenshot, so check the caption separately.
4. Save one self-contained HTML file with the reviewed images and captions. Hover over a screenshot or focus it to see the details under the numbered marker. No web service or FFmpeg installation is required.

[![Scribo guide editor with step ordering, screenshot redaction, caption editing and offline HTML export](assets/guide.png)](assets/guide.png)

The guide stays in memory until export. It is separate from drawing recovery. Capture is limited to 80 steps or 64 MiB of encoded image data. Screenshots fit within 1920 × 1080. Rapid clicks within 300 ms are grouped and very brief clicks can be missed. A drag records its starting point.

## Save and share

| What you want | Where to find it | What the file contains |
| --- | --- | --- |
| Keep editing later | Folder → **Save session** (`Ctrl+S`) | A local `.scribo` file with desktop ink, window sheets, all board pages, layers, images, view positions, ink pressure, colors, fonts, badge counters, board style, layout and current page. |
| Share just the drawing | Folder → **Export drawing** (`Ctrl+E`) | A PNG of the active canvas at display resolution. Desktop ink has a transparent background. Boards include their paper. Split mode exports the board half. |
| Include visible apps | Camera (`C`) → **Copy to Clipboard** or **Save to PC** | A screenshot of all displays with visible annotations and effects. Save as PNG or JPEG, or paste the clipboard image into another app. |
| Share an edited region | Camera → **Crop & redact** (`Ctrl+Shift+A`) | A clipboard image or a PNG of just the selected area with edits applied. |
| Show a process | Camera → **Record screen** or **Create guide** | An MP4 recording or a standalone HTML guide with annotated screenshots. |

**Before sharing**, check which output you chose. Session files are readable JSON and can contain images, notes on other pages and hidden layers. Drawing export uses the current view and visible layers regardless of the eye toggle. Both include images you added, including screen captures. Neither takes a fresh screenshot. A full screenshot can include private information on any display.

A purple dot on the folder marks unsaved changes. Scribo prompts before closing, creating a new session or opening another one when there are unsaved edits. Cancel keeps your current work. Saves write a temporary file beside the destination before replacing it.

### Recent sessions and recovery

Open the folder → **Recent & recovery** (`Ctrl+Shift+O`) to reopen a saved file, clear cached previews or change either of these defaults.

- **Recovery** saves a separate local draft every 15 seconds when work has changed. It includes notes you are still typing. After an interruption, Scribo offers to restore the draft as an untitled session. Save it with `Ctrl+S` or choose **Keep for later** to leave a draft in the list. Closing with a save or an intentional discard removes the current draft. Changes after the last successful snapshot can be lost.
- **Recent sessions** stores up to ten file paths and thumbnail previews. Clearing the list leaves your drawings in place. Turning off future previews leaves the existing list available until you clear it.

These files can contain private material. Scribo stores them in `%LOCALAPPDATA%\Scribo\Sessions` or in `ScriboData` alongside portable settings. There is no cloud backup.

<p align="center">
  <a href="assets/library.png"><img src="assets/library.png" width="510" alt="Restore an unsaved draft or reopen a recent board from its thumbnail"></a>
</p>

## Annotate and present

[![Scribo toolbar with board navigation, the session folder and the screenshot camera](assets/toolbar-preview.png)](assets/toolbar-preview.png)

- **Tools.** Click an active drawing tool again to return to the cursor. Select a color from the palette and set the stroke thickness from 1 to 40 pixels. The fine, medium and bold presets use 2, 5 and 12 pixels.
- **Select.** Click or lasso annotations to move, resize, recolor or delete them. Hold `Alt` while drawing to select temporarily. Change the hold key in Settings. Hold `F6` to interact with the app under desktop ink and release to continue drawing. Use Select and Delete for notes, badges and filled shapes.
- **Shapes.** Open the shape dropdown or right-click the tool. Choose a rectangle, ellipse, line, arrow or double arrow. Fill applies to rectangles and ellipses. After drawing a shape, Scribo returns to the cursor.
- **Text.** Click to type. `Enter` commits, `Shift+Enter` inserts a line break and `Esc` cancels the edit. With Text active, double-click a note to reopen it. The typography menu has ten fonts, size presets from 14 to 96 pixels and bold, italic and underline controls.
- **Numbered steps.** Click to stamp badges. Each canvas has its own sequence. Right-click the badge tool to restart at 1.
- **Boards.** Choose white, grid, ruled, dots, greenboard or frosted glass. All pages use the same paper and split layout. The exposed half of a split stays available for other apps. Switching sides moves the canvas with the paper. Switch to Full to reveal ink outside the split width.
- **History.** The desktop and each page keep up to 100 edits independently, including text, filled shapes, badges, moves, formatting, deletion and clearing. Switching pages preserves history. Opening a file starts fresh history.
- **Presentation.** Use spotlight, an adjustable magnifier, cursor halo, click rings and laser trails. Laser ink fades after about two seconds by default. Disable vanishing ink in Settings to keep laser marks as ordinary ink.

## Keyboard shortcuts

These are the defaults while the toolbar or drawing surface has focus. Scribo requests global restore shortcuts only while minimized. If another app already uses both shortcuts, click the tray icon or taskbar button. The floating capture bar requests a global stop shortcut only while open and shows it when available. Single-key tools stay inactive while you type a note.

| Shortcut | Action |
| --- | --- |
| `Alt+S` or `F8` | Restore Scribo from the tray or taskbar |
| `F2`, `F7` | Tool wheel, Tools menu |
| `Ctrl+G`, `Ctrl+L` | Pages, layers |
| `Ctrl+W` | Link or switch window-specific ink |
| Middle-drag, `Ctrl` + wheel | Pan, zoom on a board |
| `Ctrl+0`, `Ctrl+1` | Reset the board view, fit visible content |
| Hold `F6` | Temporarily click through desktop ink |
| `Ctrl+Shift+C` | Quick save a screenshot of all displays |
| `Ctrl+Shift+A`, `Ctrl+Shift+B` | Capture and review an area, capture directly to a new board |
| `Ctrl+Shift+T` | Select an area to recognize English text |
| `Ctrl+Shift+R`, `Ctrl+Shift+F10` | Start or stop a video, stop from another app when shown on the bar |
| `Ctrl+Shift+G` | Capture a step-by-step guide |
| `Ctrl+I`, `Ctrl+V` | Insert or paste an image outside text editing |
| `Ctrl+N`, `Ctrl+O` | New session, open session |
| `Ctrl+Shift+O` | Recent sessions and recovery |
| `Ctrl+S`, `Ctrl+Shift+S` | Save, save as |
| `Ctrl+E`, `C` | Export drawing as PNG, open screenshot menu |
| `P`, `H`, `L`, `E` | Pen, highlighter, laser, stroke eraser |
| `S`, `T`, `N` | Select, text, numbered badge |
| `R`, `A`, `D`, `I` | Current shape, arrow, double arrow, line |
| `B` | Toggle desktop and last board style |
| `Ctrl+Page Up`, `Ctrl+Page Down` | Previous or next board page. Next appends a page at the end. |
| `Ctrl+Enter` | Insert a blank page after the current board page |
| `F`, `M`, `V` | Toggle spotlight, magnifier, drawing visibility |
| `Ctrl+Z`, `Ctrl+Y` or `Ctrl+Shift+Z` | Undo, redo |
| `Delete` or `Backspace` | Delete selected annotations |
| `K` or `Ctrl+K` | Clear the active canvas |
| `Ctrl+B`, `Ctrl+I`, `Ctrl+U` | Toggle bold, italic or underline while editing text |
| `Esc` | Cancel a text edit, or dismiss menus and return to the cursor |

## Settings and limits

Use the gear to change the toolbar orientation, one-key shortcuts, hold-to-select key, tray behavior, notifications and presentation aids. The optional keystroke visualizer shows Ctrl, Alt and Windows shortcuts plus navigation and function keys. Ordinary typing stays hidden. Disable it before presenting sensitive shortcuts. Minimizing hides the overlay, pauses cursor tracking and releases the keyboard hook. The hook also stays off when both hold-to-select and the visualizer are disabled.

Settings normally live in `%APPDATA%\Scribo\settings.json`. To use portable settings, put a writable `settings.json` containing `{}` beside the executable before launch.

- Coordinates use WPF logical units. A smaller screen or split view can clip content. The file retains the original positions.
- Scribo opens version 1 sessions. Layers, embedded images and saved board views use version 2. Window sheets use version 3. Limits are 500 board pages, 64 window sheets, 32 layers per canvas, 50,000 annotations, one million ink points, 100,000 characters per note and 64 MiB per file. PNG drawing export is capped at 64 million pixels.
- Each imported image is limited to 20 million pixels, 32,768 pixels per side and 32 MiB before and after PNG conversion. A session can contain up to 64 million image pixels and 50 MiB of Base64 image data, counting duplicates.
- Boards pan in both directions within 800,000 logical units of the origin, with 12.5% to 800% zoom. Panning alone doesn’t mark a file as changed. Use Save to remember a new view.
- Scribo uses the Windows desktop for screenshots. Protected windows may appear blank.

## Build and test

For development, install the [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) on Windows. Double-click `run.bat` in the source checkout to build and run Scribo, or use PowerShell.

```powershell
dotnet build Scribo.csproj -c Release
dotnet test tests/Scribo.Tests.csproj -c Release
dotnet publish Scribo.csproj -c Release -r win-x64 --self-contained true
```

The build goes to `bin\Release\net9.0-windows\`. The publish command creates a compressed, self-contained `bin\Release\net9.0-windows\win-x64\publish\Scribo.exe`.

## Architecture

| Source | Responsibility |
| --- | --- |
| `App.xaml.cs`, `AppSettings.cs`, `Logger.cs` | Startup, single-instance behavior, preferences and logs |
| `MainWindow.xaml`, `MainWindow.xaml.cs`, `MainWindow.Sessions.cs` | Toolbar, shortcuts, file dialogs and save prompts |
| `MainWindow.Toolkit.cs`, `MainWindow.Colors.cs`, `ToolDialog.xaml` | Tools menu, radial picker, colors and shared dialogs |
| `BoardView.cs`, `MainWindow.Boards.cs`, `OverlayWindow.Boards.cs` | Layer management, thumbnails, pan and zoom |
| `ShapeRecognition.cs`, `OverlayWindow.Presentation.cs`, `PresentationClock.cs` | Shape detection, eraser options, replay, lens and countdown |
| `OverlayWindow.xaml`, `OverlayWindow.xaml.cs`, `ShapeHelper.cs` | InkCanvas, editing gestures, boards, shapes and effects |
| `CanvasState.cs`, `DrawingDocument.cs`, `CanvasVisuals.cs` | Immutable annotations, per-page history, WPF rendering and PNG export |
| `SessionFile.cs`, `AtomicFile.cs` | Versioned JSON, validation and file replacement |
| `SessionLibrary.cs`, `MainWindow.Library.cs` | Recent previews, draft storage and restoration |
| `WindowInk.cs`, `MainWindow.WindowInk.cs` | Foreground window links and position tracking |
| `RegionWindow.cs`, `MainWindow.Capture.cs`, `CaptureReview.cs`, `PrivacyEditor.cs` | Selection, import, privacy edits and output |
| `ImageData.cs`, `TextExtraction.cs` | Embedded images and offline English OCR |
| `RecordingSetup.cs`, `VideoEncoder.cs`, `Mp4Recorder.cs`, `EncoderJob.cs` | Optional capture devices, video encoding and process lifetime |
| `GuideCapture.cs`, `GuideSession.cs`, `GuideReview.cs`, `GuideFile.cs` | Click capture, step editing and self-contained HTML guides |
| `NativeMethods.cs`, `ScreenCaptureHelper.cs`, `TrayHelper.cs` | Win32 integration, screen capture and system tray |

## License

This project is open-source and available under the [MIT License](LICENSE).

NuGet restores the Windows libraries from [TesseractOCR](https://www.nuget.org/packages/TesseractOCR/5.5.11) and the [English model](https://www.nuget.org/packages/TesseractOCR.Languages.English/1.0.0). Tesseract and its English model use Apache 2.0. The application embeds the native license texts for Tesseract and Leptonica.
