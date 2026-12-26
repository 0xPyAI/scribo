using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace Scribo;

public enum ToolType
{
    Cursor,
    Select,
    Pen,
    Highlighter,
    Laser,
    Arrow,
    DoubleArrow,
    Line,
    Rectangle,
    Circle,
    Text,
    StepBadge,
    Eraser
}

public partial class OverlayWindow : Window
{
    public event Action? ShapeDrawn;

    private ToolType _currentTool = ToolType.Cursor;
    public ToolType CurrentTool => _currentTool;
    private Color _currentColor = (Color)ColorConverter.ConvertFromString("#FFE600");
    public Color CurrentColor => _currentColor;
    private double _currentSize = 5.0;

    private DrawingDocument _document = new(ScriboSession.Empty);
    private PageHistory History => _document.Active;
    private CanvasPage Page => History.Current.Contents(History.LayerIndex);
    internal BoardView View => History.View;
    internal bool HasUnsavedChanges => _document.HasChanges;
    public bool CanUndo => _document.Active.CanUndo;
    public bool CanRedo => _document.Active.CanRedo;
    public event Action? DocumentChanged;

    // Shape drawing
    private bool _isDrawingShape;
    private Point _shapeStartPoint;
    private Point _lastMovePoint;
    private Shape? _previewShape;

    // Board Mode (Transparent, Whiteboard, Grid, Ruled, Dots, Greenboard, Frosted)
    public enum BoardMode
    {
        Transparent,
        Whiteboard,
        Grid,
        Ruled,
        Dots,
        Greenboard,
        Frosted
    }

    public enum BoardSplitMode
    {
        Full,
        SplitRight,
        SplitLeft
    }

    public BoardMode CurrentBoardMode => _document.Mode;
    public BoardMode LastBoardStyle => _document.BoardStyle;
    public BoardSplitMode SplitMode => _document.Layout;
    public int CurrentBoardPage => _document.PageIndex + 1;
    public int TotalBoardPages => _document.PageCount;
    public event Action<Color>? PenColorAutoChanged;

    public void ResetStepBadgeNumber() => Record(Page with { NextBadge = 1 });

    // Inline Text Tool & Typography Formatting
    private TextBox? _activeTextBox;
    private Border? _originalNote;
    public bool IsEditingText => _activeTextBox != null && _activeTextBox.IsKeyboardFocusWithin;
    private FontFamily _textFontFamily = new FontFamily("Segoe UI");
    private double _textFontSize = 24.0;
    private bool _isTextBold = true;
    private bool _isTextItalic = false;
    private bool _isTextUnderline = false;
    public event Action<FontFamily, double, bool, bool, bool>? TextFormattingChanged;

    public FontFamily CurrentFontFamily => _textFontFamily;
    public double CurrentFontSize => _textFontSize;
    public bool IsTextBold => _isTextBold;
    public bool IsTextItalic => _isTextItalic;
    public bool IsTextUnderline => _isTextUnderline;

    // Toolbar exclusion zone (screen coordinates)
    private Rect _exclusionZone = Rect.Empty;
    private bool _hasWindowRegion = false;

    // Presentation Aids & Focus Tools State
    private bool _isSpotlightActive;
    public bool IsSpotlightActive
    {
        get => _isSpotlightActive;
        set
        {
            if (_isSpotlightActive == value) return;
            _isSpotlightActive = value;
            spotlightCanvas.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            if (value) EnsureCursorTracking();
            else CheckCursorTracking();
        }
    }

    private bool _isMagnifierActive;
    public bool IsMagnifierActive
    {
        get => _isMagnifierActive;
        set
        {
            if (_isMagnifierActive == value) return;
            _isMagnifierActive = value;
            magnifierCanvas.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            if (value) EnsureCursorTracking();
            else CheckCursorTracking();
        }
    }

    private bool _isCursorHaloEnabled;
    public bool IsCursorHaloEnabled
    {
        get => _isCursorHaloEnabled;
        set
        {
            if (_isCursorHaloEnabled == value) return;
            _isCursorHaloEnabled = value;
            cursorHalo.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            if (value)
            {
                cursorEffectsCanvas.Visibility = Visibility.Visible;
                EnsureCursorTracking();
            }
            else
            {
                CheckCursorTracking();
            }
        }
    }

    public bool IsShapeFilled { get; set; } = false;
    public bool IsVanishingLaserEnabled { get; set; } = true;

    public OverlayWindow()
    {
        InitializeComponent();
        InitializeNavigation();

        Loaded += (s, e) =>
        {
            Left = SystemParameters.VirtualScreenLeft;
            Top = SystemParameters.VirtualScreenTop;
            Width = SystemParameters.VirtualScreenWidth;
            Height = SystemParameters.VirtualScreenHeight;

            // Start in cursor / pass-through mode until a drawing tool is chosen
            SetInteractive(false);
            ApplyBoardMode();
        };

        inkCanvas.StrokeCollected += InkCanvas_StrokeCollected;
        inkCanvas.LostMouseCapture += (s, e) => { CancelShape(); FinishErase(); };
        inkCanvas.LostStylusCapture += (s, e) => FinishErase();
        inkCanvas.StrokeErased += (s, e) =>
        {
            if (inkCanvas.IsMouseCaptureWithin || inkCanvas.IsStylusCaptureWithin) _erasePending = true;
            else RecordCanvas();
        };
        inkCanvas.SelectionMoved += (s, e) => RecordCanvas();
        inkCanvas.SelectionResized += (s, e) => RecordCanvas();
        // Native cut/paste commands do not raise StrokeCollected or StrokeErased.
        inkCanvas.AddHandler(CommandManager.ExecutedEvent, new ExecutedRoutedEventHandler((s, e) =>
        {
            if (_activeTextBox == null && (e.Command == ApplicationCommands.Cut ||
                e.Command == ApplicationCommands.Paste || e.Command == ApplicationCommands.Delete))
                RecordCanvas();
        }), handledEventsToo: true);

        SizeChanged += (s, e) => ApplyBoardMode();
        DpiChanged += (s, e) => ApplyBoardMode();
        IsVisibleChanged += (s, e) =>
        {
            if (!IsVisible)
            {
                _viewTimer.Stop();
                viewHud.Visibility = Visibility.Collapsed;
                StopReplay();
                _cursorTrackingTimer?.Stop();
                _cursorTrackingTimer = null;
                _keystrokeHideTimer?.Stop();
                keystrokeHud.Visibility = Visibility.Collapsed;
                magnifierImage.Source = null;
            }
            else if (_isSpotlightActive || _isMagnifierActive || _isCursorHaloEnabled)
            {
                EnsureCursorTracking();
            }
        };

        Closed += (s, e) =>
        {
            _cursorTrackingTimer?.Stop();
            _cursorTrackingTimer = null;
            _keystrokeHideTimer?.Stop();
            _keystrokeHideTimer = null;
        };
    }

    /// <summary>
    /// Sets the toolbar exclusion zone by punching a real hole in the overlay window
    /// using Win32 SetWindowRgn. The OS itself won't deliver mouse events to this area.
    /// The rect is in screen coordinates.
    /// </summary>
    public void SetExclusionZone(Rect toolbarScreenRect)
    {
        _exclusionZone = toolbarScreenRect;
        ApplyWindowRegion();
    }

    private void ApplyWindowRegion()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        bool split = CurrentBoardMode != BoardMode.Transparent && SplitMode != BoardSplitMode.Full;
        bool excludeToolbar = CurrentBoardMode == BoardMode.Transparent &&
            !_exclusionZone.IsEmpty && _exclusionZone.Width > 0 && _exclusionZone.Height > 0;
        if (!split && !excludeToolbar)
        {
            if (_hasWindowRegion && NativeMethods.SetWindowRgn(hwnd, IntPtr.Zero, true) != 0)
                _hasWindowRegion = false;
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        int width = (int)Math.Round(ActualWidth * dpi.DpiScaleX);
        int height = (int)Math.Round(ActualHeight * dpi.DpiScaleY);
        if (width <= 0 || height <= 0) return;

        // The other half of a split must remain clickable even with presentation effects on.
        int left = split && SplitMode == BoardSplitMode.SplitRight ? width / 2 : 0;
        int right = split && SplitMode == BoardSplitMode.SplitLeft ? width / 2 : width;
        var region = NativeMethods.CreateRectRgn(left, 0, right, height);
        if (region == IntPtr.Zero) return;
        try
        {
            if (excludeToolbar)
            {
                var hole = NativeMethods.CreateRectRgn(
                    (int)((_exclusionZone.Left - Left) * dpi.DpiScaleX),
                    (int)((_exclusionZone.Top - Top) * dpi.DpiScaleY),
                    (int)((_exclusionZone.Right - Left) * dpi.DpiScaleX),
                    (int)((_exclusionZone.Bottom - Top) * dpi.DpiScaleY));
                if (hole == IntPtr.Zero) return;
                try
                {
                    if (NativeMethods.CombineRgn(region, region, hole, NativeMethods.RGN_DIFF) == 0) return;
                }
                finally { NativeMethods.DeleteObject(hole); }
            }

            if (NativeMethods.SetWindowRgn(hwnd, region, true) != 0)
            {
                region = IntPtr.Zero; // Windows owns the region on success.
                _hasWindowRegion = true;
            }
        }
        finally
        {
            if (region != IntPtr.Zero) NativeMethods.DeleteObject(region);
        }
    }

    public void SetInteractive(bool interactive)
    {
        _interactive = interactive;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        long style = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();

        if (interactive)
        {
            long newStyle = style & ~NativeMethods.WS_EX_TRANSPARENT;
            NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(newStyle));
            NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_FRAMECHANGED);

            inkCanvas.IsHitTestVisible = CanEditLayer;
            inkCanvas.Background = new SolidColorBrush(Color.FromArgb(1, 255, 255, 255));
        }
        else
        {
            // Cursor / Pass-through mode:
            // Mouse clicks pass straight through to desktop and underlying apps!
            long newStyle = style | NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_LAYERED;
            NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(newStyle));
            NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_FRAMECHANGED);

            inkCanvas.IsHitTestVisible = false;
            inkCanvas.Background = Brushes.Transparent;
            shapePreviewCanvas.Children.Clear();
            _isDrawingShape = false;
        }
    }

    #region Board Mode (Transparent, Whiteboard, Grid, Ruled, Dots, Greenboard, Frosted)
    private static Brush? _gridBrush;
    private static Brush? _ruledBrush;
    private static Brush? _dotBrush;

    private static Brush GetGridBrush()
    {
        if (_gridBrush != null) return _gridBrush;
        var db = new DrawingBrush
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, 32, 32),
            ViewportUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(0, 0, 32, 32),
            ViewboxUnits = BrushMappingMode.Absolute
        };
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(0, 0, 32, 32))));
        var linePen = new Pen(new SolidColorBrush(Color.FromRgb(203, 213, 225)), 1.0); // Slate-300 (#CBD5E1) - crisp & visible
        linePen.Freeze();
        var geom = new GeometryGroup();
        geom.Children.Add(new LineGeometry(new Point(0, 0), new Point(32, 0)));
        geom.Children.Add(new LineGeometry(new Point(0, 0), new Point(0, 32)));
        geom.Freeze();
        group.Children.Add(new GeometryDrawing(null, linePen, geom));
        group.Freeze();
        db.Drawing = group;
        db.Freeze();
        _gridBrush = db;
        return db;
    }

    private static Brush GetRuledBrush()
    {
        if (_ruledBrush != null) return _ruledBrush;
        var db = new DrawingBrush
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, 100, 36),
            ViewportUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(0, 0, 100, 36),
            ViewboxUnits = BrushMappingMode.Absolute
        };
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(0, 0, 100, 36))));
        var linePen = new Pen(new SolidColorBrush(Color.FromRgb(147, 197, 253)), 1.2); // Notebook soft blue (#93C5FD)
        linePen.Freeze();
        group.Children.Add(new GeometryDrawing(null, linePen, new LineGeometry(new Point(0, 0), new Point(100, 0))));
        group.Freeze();
        db.Drawing = group;
        db.Freeze();
        _ruledBrush = db;
        return db;
    }

    private static Brush GetDotBrush()
    {
        if (_dotBrush != null) return _dotBrush;
        var db = new DrawingBrush
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, 28, 28),
            ViewportUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(0, 0, 28, 28),
            ViewboxUnits = BrushMappingMode.Absolute
        };
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(0, 0, 28, 28))));
        var dotGeom = new EllipseGeometry(new Point(14, 14), 2.0, 2.0);
        dotGeom.Freeze();
        var dotBrush = new SolidColorBrush(Color.FromRgb(148, 163, 184)); // Slate-400 (#94A3B8)
        dotBrush.Freeze();
        group.Children.Add(new GeometryDrawing(dotBrush, null, dotGeom));
        group.Freeze();
        db.Drawing = group;
        db.Freeze();
        _dotBrush = db;
        return db;
    }

    public void SetBoardMode(BoardMode mode)
    {
        SetPanMode(false);
        CommitActiveText();
        var previous = _document.Active;
        _document.SetMode(mode);
        if (previous != _document.Active)
            DisplayPage();
        else
            CanvasVisuals.Deselect(inkCanvas);

        ApplyBoardMode();
        ApplySmartPenColor(mode);
        DocumentChanged?.Invoke();
    }

    public void SetBoardSplitMode(BoardSplitMode splitMode)
    {
        CommitActiveText();
        CancelShape();
        _document.Layout = splitMode;
        ApplyBoardMode();
        DocumentChanged?.Invoke();
    }

    private static Brush BoardBrush(BoardMode mode) => mode switch
    {
        BoardMode.Whiteboard => Brushes.White,
        BoardMode.Grid => GetGridBrush(),
        BoardMode.Ruled => GetRuledBrush(),
        BoardMode.Dots => GetDotBrush(),
        BoardMode.Greenboard => new SolidColorBrush(Color.FromRgb(27, 77, 62)),
        BoardMode.Frosted => new SolidColorBrush(Color.FromArgb(220, 248, 250, 252)),
        _ => Brushes.Transparent
    };

    public void ApplyBoardMode()
    {
        bool split = CurrentBoardMode != BoardMode.Transparent && SplitMode != BoardSplitMode.Full;
        bool left = SplitMode == BoardSplitMode.SplitLeft;
        drawingSurface.HorizontalAlignment = !split ? HorizontalAlignment.Stretch :
            left ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        drawingSurface.Width = split ? ActualWidth / 2 : double.NaN;
        UpdateView();
        boardBackdrop.BorderThickness = !split ? new Thickness(0) :
            left ? new Thickness(0, 0, 2, 0) : new Thickness(2, 0, 0, 0);
        ApplyWindowRegion();
    }

    private void ApplySmartPenColor(BoardMode mode)
    {
        if (mode == BoardMode.Greenboard)
        {
            // If pen color is dark, auto switch to clean white
            double brightness = (_currentColor.R * 0.299 + _currentColor.G * 0.587 + _currentColor.B * 0.114) / 255.0;
            if (brightness < 0.45)
            {
                SetColor(Colors.White);
                PenColorAutoChanged?.Invoke(Colors.White);
            }
        }
        else if (mode != BoardMode.Transparent)
        {
            // Whiteboard, Grid, Ruled, Dots, Frosted: if pen is pure white, auto switch to carbon black
            if (_currentColor.R > 230 && _currentColor.G > 230 && _currentColor.B > 230)
            {
                var darkColor = Color.FromRgb(15, 23, 42); // Carbon Black
                SetColor(darkColor);
                PenColorAutoChanged?.Invoke(darkColor);
            }
        }
    }

    private void ChangePage(int offset, bool insert = false)
    {
        CommitActiveText();
        if (!_document.ChangePage(offset, insert)) return;
        DisplayPage();
        DocumentChanged?.Invoke();
    }

    public void NextBoardPage() => ChangePage(1);
    public void PreviousBoardPage() => ChangePage(-1);
    public void AddBoardPage() => ChangePage(1, insert: true);
    #endregion

    #region Text & Step Badges
    public void CommitActiveText()
    {
        FinishErase();
        FinishText(cancel: false);
    }

    private static TextNote EditorNote(TextBox editor, Border? original)
    {
        var bounds = original == null ? CanvasVisuals.Bounds(editor) : CanvasVisuals.Bounds(original);
        return new TextNote(bounds, CanvasVisuals.Pack(((SolidColorBrush)editor.Foreground).Color),
            editor.Text, editor.FontFamily.Source, editor.FontSize, editor.FontWeight == FontWeights.Bold,
            editor.FontStyle == FontStyles.Italic, editor.TextDecorations?.Count > 0);
    }

    internal void FinishText(bool cancel)
    {
        var editor = _activeTextBox;
        if (editor == null) return;
        // Removing a focused editor can synchronously raise LostFocus.
        _activeTextBox = null;
        var original = _originalNote;
        _originalNote = null;
        int index = inkCanvas.Children.IndexOf(editor);
        inkCanvas.Children.Remove(editor);

        if (cancel)
        {
            if (original != null) inkCanvas.Children.Insert(index, original);
            return;
        }

        if (!string.IsNullOrWhiteSpace(editor.Text))
            inkCanvas.Children.Insert(index, CanvasVisuals.CreateItem(EditorNote(editor, original)));
        RecordCanvas();
    }

    internal void ShowInlineTextInput(Point pt, Border? original = null)
    {
        if (!CanEditLayer) return;
        CommitActiveText();

        var existing = original?.Child as TextBlock;
        if (existing != null)
        {
            _textFontFamily = existing.FontFamily;
            _textFontSize = existing.FontSize;
            _isTextBold = existing.FontWeight == FontWeights.Bold;
            _isTextItalic = existing.FontStyle == FontStyles.Italic;
            _isTextUnderline = existing.TextDecorations?.Count > 0;
            TextFormattingChanged?.Invoke(_textFontFamily, _textFontSize, _isTextBold, _isTextItalic, _isTextUnderline);
        }

        var brush = existing?.Foreground ?? new SolidColorBrush(_currentColor);
        var tb = new TextBox
        {
            Text = existing?.Text ?? "",
            FontFamily = _textFontFamily,
            FontSize = _textFontSize,
            FontWeight = _isTextBold ? FontWeights.Bold : FontWeights.Normal,
            FontStyle = _isTextItalic ? FontStyles.Italic : FontStyles.Normal,
            TextDecorations = _isTextUnderline ? TextDecorations.Underline : null,
            Foreground = brush,
            CaretBrush = brush,
            Background = Brushes.Transparent,
            BorderBrush = new SolidColorBrush(Color.FromArgb(160, 59, 130, 246)),
            BorderThickness = new Thickness(1.5),
            Padding = new Thickness(2),
            MinWidth = 80,
            MaxLength = SessionFile.MaxTextLength,
            AcceptsReturn = true
        };

        InkCanvas.SetLeft(tb, original == null ? pt.X : InkCanvas.GetLeft(original));
        InkCanvas.SetTop(tb, original == null ? pt.Y : InkCanvas.GetTop(original));
        tb.PreviewKeyDown += (s, e) =>
        {
            if (e.Key == Key.Escape || (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0))
            {
                FinishText(cancel: e.Key == Key.Escape);
                e.Handled = true;
            }
            else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.B or Key.I or Key.U)
            {
                SetTextFormatting(_textFontFamily, _textFontSize,
                    _isTextBold ^ (e.Key == Key.B), _isTextItalic ^ (e.Key == Key.I), _isTextUnderline ^ (e.Key == Key.U));
                TextFormattingChanged?.Invoke(_textFontFamily, _textFontSize, _isTextBold, _isTextItalic, _isTextUnderline);
                e.Handled = true;
            }
        };

        tb.LostFocus += (s, e) =>
        {
            if (ReferenceEquals(tb, _activeTextBox)) CommitActiveText();
        };

        _activeTextBox = tb;
        _originalNote = original;
        if (original == null)
            inkCanvas.Children.Add(tb);
        else
        {
            int index = inkCanvas.Children.IndexOf(original);
            inkCanvas.Children.Remove(original);
            inkCanvas.Children.Insert(index, tb);
            tb.SelectAll();
        }
        tb.Focus();
    }

    public void SetTextFormatting(FontFamily fontFamily, double fontSize, bool isBold, bool isItalic, bool isUnderline)
    {
        _textFontFamily = fontFamily;
        _textFontSize = fontSize;
        _isTextBold = isBold;
        _isTextItalic = isItalic;
        _isTextUnderline = isUnderline;

        if (_activeTextBox != null)
        {
            _activeTextBox.FontFamily = _textFontFamily;
            _activeTextBox.FontSize = _textFontSize;
            _activeTextBox.FontWeight = _isTextBold ? FontWeights.Bold : FontWeights.Normal;
            _activeTextBox.FontStyle = _isTextItalic ? FontStyles.Italic : FontStyles.Normal;
            _activeTextBox.TextDecorations = _isTextUnderline ? TextDecorations.Underline : null;
        }

        bool updated = false;
        foreach (var elem in inkCanvas.GetSelectedElements())
        {
            if (elem is Border { Tag: null, Child: TextBlock tb })
            {
                tb.FontFamily = _textFontFamily;
                tb.FontSize = _textFontSize;
                tb.FontWeight = _isTextBold ? FontWeights.Bold : FontWeights.Normal;
                tb.FontStyle = _isTextItalic ? FontStyles.Italic : FontStyles.Normal;
                tb.TextDecorations = _isTextUnderline ? TextDecorations.Underline : null;
                updated = true;
            }
        }
        if (updated) RecordCanvas();
    }

    internal void PlaceBadge(Point position)
    {
        if (!CanEditLayer) return;
        var badge = new StepBadge(View.ToWorld(new ItemBounds(position.X - 14, position.Y - 14, 28, 28)),
            CanvasVisuals.Pack(_currentColor), Page.NextBadge);
        inkCanvas.Children.Add(CanvasVisuals.CreateItem(badge, View));
        Record(Page with { Items = Page.Items.Add(badge), NextBadge = Page.NextBadge + 1 });
    }
    #endregion

    public void SetTool(ToolType tool)
    {
        SetPanMode(false);
        StopReplay();
        FinishErase();
        CommitActiveText();
        CancelShape();
        _currentTool = tool;
        if (tool != ToolType.Select) CanvasVisuals.Deselect(inkCanvas);
        SetInteractive(tool != ToolType.Cursor);
        UpdateDrawingAttributes();
    }

    public void SetColor(Color color)
    {
        _currentColor = color;
        UpdateDrawingAttributes();

        bool updated = false;
        foreach (var stroke in inkCanvas.GetSelectedStrokes())
        {
            var da = stroke.DrawingAttributes;
            var newColor = da.IsHighlighter ? HighlighterColor(color) : color;
            if (da.Color == newColor) continue;
            da.Color = newColor;
            updated = true;
        }
        foreach (var element in inkCanvas.GetSelectedElements())
        {
            switch (element)
            {
                case Border { Tag: int, Child: TextBlock label } badge:
                    badge.Background = new SolidColorBrush(color);
                    label.Foreground = CanvasVisuals.BadgeForeground(color);
                    break;
                case Border { Child: TextBlock text }:
                    text.Foreground = new SolidColorBrush(color);
                    break;
                case Shape shape:
                    CanvasVisuals.SetShapeColor(shape, color);
                    break;
            }
            updated = true;
        }
        if (updated) RecordCanvas();

        if (_activeTextBox != null)
        {
            _activeTextBox.Foreground = new SolidColorBrush(color);
            _activeTextBox.CaretBrush = new SolidColorBrush(color);
        }
    }

    public void SetSize(double size, bool preview = false)
    {
        _currentSize = size;
        UpdateDrawingAttributes();

        bool updated = false;
        foreach (var stroke in inkCanvas.GetSelectedStrokes())
        {
            var da = stroke.DrawingAttributes;
            double width = da.IsHighlighter ? size * 2.5 : size;
            if (da.Width == width && da.Height == width) continue;
            da.Width = da.Height = width;
            updated = true;
        }
        foreach (var element in inkCanvas.GetSelectedElements())
        {
            if (element is Shape shape)
            {
                shape.StrokeThickness = size;
                updated = true;
            }
        }
        if (updated && !preview) RecordCanvas();
    }

    internal void CommitSizeChange() => RecordCanvas();

    private void UpdateDrawingAttributes()
    {
        var da = new DrawingAttributes
        {
            Color = _currentColor,
            Width = _currentSize,
            Height = _currentSize,
            FitToCurve = true,
            IsHighlighter = _currentTool == ToolType.Highlighter && _currentColor.A == 255
        };

        if (_currentTool == ToolType.Highlighter)
        {
            da.Color = HighlighterColor(_currentColor);
            da.StylusTip = StylusTip.Rectangle;
            da.Width = _currentSize * 2.5;
            da.Height = _currentSize * 2.5;
        }
        else if (_currentTool == ToolType.Laser)
        {
            da.Color = Color.FromArgb(230, 244, 63, 94);
            da.Width = Math.Max(4.0, _currentSize);
            da.Height = Math.Max(4.0, _currentSize);
        }

        inkCanvas.DefaultDrawingAttributes = da;

        if (_currentTool == ToolType.Cursor)
        {
            inkCanvas.EditingMode = InkCanvasEditingMode.None;
        }
        else if (_currentTool == ToolType.Eraser)
        {
            inkCanvas.EraserShape = new EllipseStylusShape(EraserDiameter, EraserDiameter);
            inkCanvas.EditingMode = PartialEraser ? InkCanvasEditingMode.EraseByPoint : InkCanvasEditingMode.EraseByStroke;
        }
        else if (_currentTool == ToolType.Select)
        {
            inkCanvas.EditingMode = InkCanvasEditingMode.Select;
        }
        else if (_currentTool == ToolType.Arrow || _currentTool == ToolType.DoubleArrow ||
                 _currentTool == ToolType.Line || _currentTool == ToolType.Rectangle ||
                 _currentTool == ToolType.Circle || _currentTool == ToolType.Text ||
                 _currentTool == ToolType.StepBadge)
        {
            inkCanvas.EditingMode = InkCanvasEditingMode.None;
        }
        else
        {
            inkCanvas.EditingMode = InkCanvasEditingMode.Ink;
        }
    }

    #region Shape & Interaction Drawing
    private void InkCanvas_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        StopReplay();
        // Guard against strokes or clicks starting over the toolbar area
        if (_exclusionZone != Rect.Empty)
        {
            var pos = e.GetPosition(this);
            var screenPt = new Point(Left + pos.X, Top + pos.Y);
            if (_exclusionZone.Contains(screenPt))
            {
                e.Handled = true;
                return;
            }
        }


        if (_currentTool == ToolType.Text)
        {
            if (_activeTextBox?.IsMouseOver == true) return; // Let the editor position the caret.
            var note = inkCanvas.Children.OfType<Border>().LastOrDefault(b =>
                b.IsMouseOver && b.Tag == null && b.Child is TextBlock);
            if (note == null || e.ClickCount == 2)
                ShowInlineTextInput(e.GetPosition(inkCanvas), note);
            else
                CommitActiveText();
            e.Handled = true;
            return;
        }

        if (_currentTool == ToolType.StepBadge)
        {
            PlaceBadge(e.GetPosition(inkCanvas));
            e.Handled = true;
            return;
        }

        bool isShape = _currentTool == ToolType.Arrow || _currentTool == ToolType.DoubleArrow ||
                       _currentTool == ToolType.Line || _currentTool == ToolType.Rectangle ||
                       _currentTool == ToolType.Circle;

        if (!isShape) return;

        if (!inkCanvas.CaptureMouse()) return;
        _isDrawingShape = true;
        _shapeStartPoint = e.GetPosition(shapePreviewCanvas);
        _lastMovePoint = _shapeStartPoint;

        shapePreviewCanvas.Children.Clear();
        var brush = new SolidColorBrush(_currentColor);
        var fillBrush = IsShapeFilled
            ? new SolidColorBrush(Color.FromArgb((byte)(60 * _currentColor.A / 255), _currentColor.R, _currentColor.G, _currentColor.B))
            : Brushes.Transparent;

        if (_currentTool == ToolType.Rectangle)
        {
            _previewShape = new System.Windows.Shapes.Rectangle
            {
                Stroke = brush,
                StrokeThickness = _currentSize,
                Fill = fillBrush,
                RadiusX = 0,
                RadiusY = 0
            };
        }
        else if (_currentTool == ToolType.Circle)
        {
            _previewShape = new System.Windows.Shapes.Ellipse
            {
                Stroke = brush,
                StrokeThickness = _currentSize,
                Fill = fillBrush
            };
        }
        else if (_currentTool == ToolType.Arrow || _currentTool == ToolType.DoubleArrow || _currentTool == ToolType.Line)
        {
            _previewShape = new System.Windows.Shapes.Line
            {
                Stroke = brush,
                StrokeThickness = _currentSize,
                X1 = _shapeStartPoint.X,
                Y1 = _shapeStartPoint.Y,
                X2 = _shapeStartPoint.X,
                Y2 = _shapeStartPoint.Y
            };
        }

        if (_previewShape != null)
        {
            shapePreviewCanvas.Children.Add(_previewShape);
        }
        e.Handled = true;
    }

    private void InkCanvas_PreviewMouseMove(object sender, MouseEventArgs e)
    {

        if (!_isDrawingShape || _previewShape == null) return;

        Point current = e.GetPosition(shapePreviewCanvas);

        if (Keyboard.IsKeyDown(Key.Space))
        {
            double deltaX = current.X - _lastMovePoint.X;
            double deltaY = current.Y - _lastMovePoint.Y;
            _shapeStartPoint.X += deltaX;
            _shapeStartPoint.Y += deltaY;
        }
        _lastMovePoint = current;

        if ((_currentTool == ToolType.Arrow || _currentTool == ToolType.DoubleArrow || _currentTool == ToolType.Line)
            && _previewShape is System.Windows.Shapes.Line line)
        {
            line.X1 = _shapeStartPoint.X;
            line.Y1 = _shapeStartPoint.Y;
            line.X2 = current.X;
            line.Y2 = current.Y;
        }
        else
        {
            double x = Math.Min(_shapeStartPoint.X, current.X);
            double y = Math.Min(_shapeStartPoint.Y, current.Y);
            double w = Math.Abs(current.X - _shapeStartPoint.X);
            double h = Math.Abs(current.Y - _shapeStartPoint.Y);

            System.Windows.Controls.Canvas.SetLeft(_previewShape, x);
            System.Windows.Controls.Canvas.SetTop(_previewShape, y);
            _previewShape.Width = Math.Max(1, w);
            _previewShape.Height = Math.Max(1, h);
        }
    }

    private void CancelShape()
    {
        if (!_isDrawingShape) return;
        _isDrawingShape = false;
        shapePreviewCanvas.Children.Clear();
        _previewShape = null;
        inkCanvas.ReleaseMouseCapture();
    }

    private void InkCanvas_PreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDrawingShape) return;
        var endPoint = e.GetPosition(shapePreviewCanvas);
        CancelShape();
        e.Handled = true;
        var rect = new Rect(_shapeStartPoint, endPoint);
        if (_currentTool is ToolType.Rectangle or ToolType.Circle)
        {
            if (rect.Width <= 3 || rect.Height <= 3) return;
        }
        else if ((endPoint - _shapeStartPoint).Length <= 3) return;

        if (IsShapeFilled && _currentTool is ToolType.Rectangle or ToolType.Circle)
        {
            var bounds = new ItemBounds(rect.X, rect.Y, rect.Width, rect.Height);
            var shape = new FilledShape(View.ToWorld(bounds), CanvasVisuals.Pack(_currentColor),
                _currentTool == ToolType.Circle, _currentSize);
            inkCanvas.Children.Add(CanvasVisuals.CreateItem(shape, View));
            Record(Page with { Items = Page.Items.Add(shape) });
        }
        else
        {
            var da = inkCanvas.DefaultDrawingAttributes;
            var stroke = _currentTool switch
            {
                ToolType.Arrow => ShapeHelper.CreateArrowStroke(_shapeStartPoint, endPoint, da),
                ToolType.DoubleArrow => ShapeHelper.CreateDoubleArrowStroke(_shapeStartPoint, endPoint, da),
                ToolType.Line => ShapeHelper.CreateLineStroke(_shapeStartPoint, endPoint, da),
                ToolType.Rectangle => ShapeHelper.CreateRectangleStroke(_shapeStartPoint, endPoint, da),
                ToolType.Circle => ShapeHelper.CreateEllipseStroke(_shapeStartPoint, endPoint, da),
                _ => null
            };
            if (stroke == null) return;
            inkCanvas.Strokes.Add(stroke);
            RecordStroke(stroke);
        }
        ShapeDrawn?.Invoke();
    }

    public bool DeleteSelectedStrokes()
    {
        var selected = inkCanvas.GetSelectedStrokes();
        var elements = inkCanvas.GetSelectedElements().ToList();
        if (selected.Count == 0 && elements.Count == 0) return false;

        CanvasVisuals.Deselect(inkCanvas);
        inkCanvas.Strokes.Remove(selected);
        foreach (var element in elements) inkCanvas.Children.Remove(element);
        RecordCanvas();
        return true;
    }
    #endregion

    #region Stroke Events & Laser Pointer
    private void InkCanvas_StrokeCollected(object sender, InkCanvasStrokeCollectedEventArgs e)
    {
        if (_currentTool == ToolType.Laser && IsVanishingLaserEnabled)
        {
            // Temporary trails never participate in selection, snapshots, or page history.
            inkCanvas.Strokes.Remove(e.Stroke);
            laserLayer.Strokes.Add(e.Stroke);
            FadeAndRemoveLaserStroke(e.Stroke);
            return;
        }
        var stroke = e.Stroke;
        if (RecognizeShapes && _currentTool == ToolType.Pen && ShapeRecognition.Recognize(stroke) is Stroke shape)
        {
            inkCanvas.Strokes.Replace(stroke, new StrokeCollection { shape });
            stroke = shape;
        }
        RecordStroke(stroke);
    }

    private void FadeAndRemoveLaserStroke(Stroke stroke)
    {
        var delayTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1400) };
        delayTimer.Tick += (s, args) =>
        {
            delayTimer.Stop();
            if (!laserLayer.Strokes.Contains(stroke)) return;
            var fadeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(35) };
            int steps = 18; // ~630ms smooth fade
            int currentStep = 0;
            var originalColor = stroke.DrawingAttributes.Color;

            fadeTimer.Tick += (fs, fargs) =>
            {
                currentStep++;
                if (currentStep >= steps)
                {
                    fadeTimer.Stop();
                    if (laserLayer.Strokes.Contains(stroke))
                    {
                        laserLayer.Strokes.Remove(stroke);
                    }
                }
                else
                {
                    double ratio = 1.0 - ((double)currentStep / steps);
                    byte newAlpha = (byte)Math.Clamp(originalColor.A * ratio, 0, 255);
                    var da = stroke.DrawingAttributes.Clone();
                    da.Color = Color.FromArgb(newAlpha, originalColor.R, originalColor.G, originalColor.B);
                    stroke.DrawingAttributes = da;
                }
            };
            fadeTimer.Start();
        };
        delayTimer.Start();
    }
    #endregion

    #region Global Cursor Tracking (Spotlight, Magnifier, Cursor Halo & Ripple)
    private DispatcherTimer? _cursorTrackingTimer;
    private bool _wasLButtonDown = false;

    private void EnsureCursorTracking()
    {
        if (!IsVisible || _cursorTrackingTimer != null) return;
        _cursorTrackingTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(20) // 50 FPS
        };
        _cursorTrackingTimer.Tick += CursorTrackingTimer_Tick;
        _cursorTrackingTimer.Start();
    }

    private void CheckCursorTracking()
    {
        if (!_isSpotlightActive && !_isMagnifierActive && !_isCursorHaloEnabled)
        {
            _cursorTrackingTimer?.Stop();
            _cursorTrackingTimer = null;
        }
    }

    private void CursorTrackingTimer_Tick(object? sender, EventArgs e)
    {
        if (!NativeMethods.GetCursorPos(out var pt)) return;

        var source = PresentationSource.FromVisual(this);
        double dpiX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double dpiY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

        double localX = (pt.X - Left * dpiX) / dpiX;
        double localY = (pt.Y - Top * dpiY) / dpiY;

        // 1. Spotlight Tracking
        if (_isSpotlightActive)
        {
            spotlightScreenRect.Rect = new Rect(0, 0, ActualWidth, ActualHeight);
            spotlightHole.Center = new Point(localX, localY);
            Canvas.SetLeft(spotlightRing, localX - 140);
            Canvas.SetTop(spotlightRing, localY - 140);
        }

        // 2. Magnifier / Live Zoom Loupe Tracking
        if (_isMagnifierActive)
        {
            double sample = (double)LensDiameter / Magnification;
            int w = (int)Math.Round(sample * dpiX);
            int h = (int)Math.Round(sample * dpiY);
            var bmp = ScreenCaptureHelper.CaptureRegion(pt.X - w / 2, pt.Y - h / 2, w, h);
            if (bmp != null)
            {
                magnifierImage.Source = bmp;
            }

            double gap = sample / 2 + 12;
            double loupeX = localX + gap;
            double loupeY = localY - LensDiameter / 2;
            if (loupeX + LensDiameter + 10 > ActualWidth) loupeX = localX - LensDiameter - gap;
            Canvas.SetLeft(magnifierBorder, Math.Clamp(loupeX, 10, Math.Max(10, ActualWidth - LensDiameter - 10)));
            Canvas.SetTop(magnifierBorder, Math.Clamp(loupeY, 10, Math.Max(10, ActualHeight - LensDiameter - 10)));
        }

        // 3. Cursor Halo & Click Ripple Tracking
        if (_isCursorHaloEnabled)
        {
            Canvas.SetLeft(cursorHalo, localX - 22);
            Canvas.SetTop(cursorHalo, localY - 22);

            bool isDown = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_LBUTTON) & 0x8000) != 0;
            if (isDown && !_wasLButtonDown)
            {
                TriggerClickRipple(localX, localY);
            }
            _wasLButtonDown = isDown;
        }
    }

    public void TriggerClickRipple(double x, double y)
    {
        cursorEffectsCanvas.Visibility = Visibility.Visible;
        clickRipple.Visibility = Visibility.Visible;
        Canvas.SetLeft(clickRipple, x - 10);
        Canvas.SetTop(clickRipple, y - 10);

        var scaleAnim = new DoubleAnimation(1.0, 3.5, TimeSpan.FromMilliseconds(320))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        var opacityAnim = new DoubleAnimation(0.9, 0.0, TimeSpan.FromMilliseconds(320))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        opacityAnim.Completed += (s, e) =>
        {
            clickRipple.Visibility = Visibility.Collapsed;
        };

        rippleScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
        rippleScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
        clickRipple.BeginAnimation(UIElement.OpacityProperty, opacityAnim);
    }

    #endregion

    #region Keystroke Visualizer HUD
    private DispatcherTimer? _keystrokeHideTimer;

    public void ShowKeystrokes(IReadOnlyList<string> keys)
    {
        if (keys == null || keys.Count == 0) return;

        keystrokeBadgesPanel.Children.Clear();

        for (int i = 0; i < keys.Count; i++)
        {
            if (i > 0)
            {
                var plusText = new TextBlock
                {
                    Text = "+",
                    FontSize = 14,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), // #94A3B8
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(6, 0, 6, 0)
                };
                keystrokeBadgesPanel.Children.Add(plusText);
            }

            var keyBadge = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(30, 41, 59)), // #1E293B
                BorderBrush = new SolidColorBrush(Color.FromRgb(71, 85, 105)), // #475569
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 6, 12, 6),
                Effect = new DropShadowEffect
                {
                    BlurRadius = 0,
                    ShadowDepth = 3,
                    Direction = 270,
                    Color = Color.FromRgb(15, 23, 42),
                    Opacity = 0.6
                },
                Child = new TextBlock
                {
                    Text = keys[i],
                    FontSize = 14,
                    FontWeight = FontWeights.ExtraBold,
                    Foreground = new SolidColorBrush(Color.FromRgb(248, 250, 252)), // #F8FAFC
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            keystrokeBadgesPanel.Children.Add(keyBadge);
        }

        keystrokeHud.Visibility = Visibility.Visible;
        var fadeIn = new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(150));
        keystrokeHud.BeginAnimation(UIElement.OpacityProperty, fadeIn);

        _keystrokeHideTimer?.Stop();
        _keystrokeHideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1800) };
        _keystrokeHideTimer.Tick += (s, e) =>
        {
            _keystrokeHideTimer.Stop();
            var fadeOut = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(300));
            fadeOut.Completed += (fs, fe) => keystrokeHud.Visibility = Visibility.Collapsed;
            keystrokeHud.BeginAnimation(UIElement.OpacityProperty, fadeOut);
        };
        _keystrokeHideTimer.Start();
    }
    #endregion

    #region History and sessions
    private void Record(CanvasPage page)
    {
        StopReplay();
        if (page == Page || !CanEditLayer) return;
        History.Record(History.Current.ReplaceContents(History.LayerIndex, page));
        DocumentChanged?.Invoke();
    }

    private void RecordStroke(Stroke stroke) =>
        Record(Page with { Strokes = Page.Strokes.Add(CanvasVisuals.ReadStroke(stroke, View)) });

    private void RecordCanvas() => Record(CanvasVisuals.ReadPage(inkCanvas, Page, View));

    private void DisplayPage()
    {
        CancelPan();
        StopReplay();
        CancelShape();
        laserLayer.Strokes.Clear();
        RenderLayers();
    }

    public void Undo() => NavigateHistory(redo: false);
    public void Redo() => NavigateHistory(redo: true);

    private void NavigateHistory(bool redo)
    {
        CommitActiveText();
        bool changed = redo ? _document.Active.Redo() : _document.Active.Undo();
        if (!changed) return;
        DisplayPage();
        DocumentChanged?.Invoke();
    }

    public void ClearCanvas()
    {
        CommitActiveText();
        CancelShape();
        laserLayer.Strokes.Clear();
        if (!CanEditLayer || (Page.IsEmpty && Page.NextBadge == 1)) return;
        CanvasVisuals.Display(inkCanvas, CanvasPage.Empty);
        Record(History.Current.Layers?.Count > 1 ? CanvasPage.Empty with { NextBadge = Page.NextBadge } : CanvasPage.Empty);
    }

    internal ScriboSession CaptureSession()
    {
        CommitActiveText();
        return _document.Snapshot();
    }

    internal ScriboSession? RecoverySnapshot()
    {
        // Project the in-progress text edit into a copy. Autosave must never take
        // focus, commit the text, end a pen gesture or add an undo record.
        if (_activeTextBox is TextBox editor)
        {
            int index = inkCanvas.Children.IndexOf(editor);
            var items = Page.Items;
            if (_originalNote != null && (uint)index < items.Count)
                items = items.RemoveAt(index);
            if (!string.IsNullOrWhiteSpace(editor.Text))
            {
                var note = EditorNote(editor, _originalNote);
                items = items.Insert(Math.Clamp(index, 0, items.Count), note with { Bounds = View.ToWorld(note.Bounds) });
            }
            if (!items.SequenceEqual(Page.Items)) return _document.Snapshot(Page with { Items = items });
        }
        return HasUnsavedChanges ? _document.Snapshot() : null;
    }

    internal BitmapSource RenderDrawing()
    {
        CommitActiveText();
        UpdateLayout();
        return CanvasVisuals.Render(History.Snapshot(), BoardBrush(CurrentBoardMode),
            drawingSurface.RenderSize, VisualTreeHelper.GetDpi(this));
    }

    internal void MarkSessionSaved(ScriboSession session)
    {
        _document.MarkSaved(session);
        DocumentChanged?.Invoke();
    }

    internal void LoadSession(ScriboSession session, bool recovered = false)
    {
        SetPanMode(false);
        StopReplay();
        var next = new DrawingDocument(session);
        if (recovered) next.MarkRecovered();
        CommitActiveText();
        CancelShape();
        var prepared = PrepareLayers(next.Active);
        _document = next;
        laserLayer.Strokes.Clear();
        _inkVisible = true;
        RenderLayers(prepared);
        ApplyBoardMode();
        ApplySmartPenColor(CurrentBoardMode);
        DocumentChanged?.Invoke();
    }

    public bool ToggleInkVisibility()
    {
        StopReplay();
        CommitActiveText();
        CancelShape();
        laserLayer.Strokes.Clear();
        _inkVisible = !_inkVisible;
        ApplyLayerVisibility();
        return _inkVisible;
    }
    #endregion
}
