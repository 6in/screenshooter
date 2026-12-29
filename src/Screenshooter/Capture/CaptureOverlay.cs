using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Screenshooter.Capture;

/// <summary>Screen は、カーソルのあるモニター全体を、選ばせずに撮る。</summary>
public enum CaptureMode { Region, Window, Screen }

/// <param name="Area">選ばれた範囲（物理ピクセル）。</param>
/// <param name="Window">選ばれたウィンドウ。範囲選択のときは 0。</param>
public sealed record CaptureResult(BitmapSource Image, string? Title, Int32Rect Area, IntPtr Window);

/// <summary>
/// 静止画にした画面を各モニターに重ねて表示し、範囲やウィンドウを選ばせる。
/// 拡大率の異なるモニターをまたげるよう、選択範囲は物理ピクセルで持つ。
/// </summary>
public sealed class CaptureOverlay
{
    private readonly ScreenSnapshot _snap;
    private readonly List<OverlayWindow> _windows = [];
    private readonly TaskCompletionSource<CaptureResult?> _done = new();
    private bool _finished;
    internal NativeMethods.POINT? _dragStart;

    internal CaptureMode Mode { get; private set; }
    internal NativeMethods.POINT Cursor { get; set; }
    internal Int32Rect Selection { get; set; } = Int32Rect.Empty;
    internal ScreenSnapshot Snapshot => _snap;
    internal bool Dragging => _dragStart != null;

    /// <summary>選んでから撮影するまでの秒数。0 ならすぐ撮影する。</summary>
    internal int DelaySeconds { get; }

    internal CaptureOverlay(ScreenSnapshot snap, CaptureMode mode, int delaySeconds)
    {
        DelaySeconds = delaySeconds;
        _snap = snap;
        Mode = mode;
    }

    /// <param name="cursor">画像に含めるカーソル。</param>
    internal static Task<CaptureResult?> RunAsync(CaptureMode mode, int delaySeconds, ScreenCursor? cursor)
    {
        var snap = ScreenSnapshot.Take(cursor);
        if (mode == CaptureMode.Screen)
        {
            NativeMethods.GetCursorPos(out var p);
            var monitor = snap.MonitorAt(p.X, p.Y);
            return Task.FromResult(snap.Crop(monitor) is { } image ? new CaptureResult(image, null, monitor, IntPtr.Zero) : null);
        }
        var overlay = new CaptureOverlay(snap, mode, delaySeconds);
        overlay.Show();
        return overlay._done.Task;
    }

    private void Show()
    {
        try
        {
            foreach (var m in _snap.Monitors)
            {
                var w = new OverlayWindow(this, m);
                _windows.Add(w);
                w.Show();
            }
            NativeMethods.GetCursorPos(out var p);
            Cursor = p;
            var active = _windows.Find(w => w.Monitor == _snap.MonitorAt(p.X, p.Y)) ?? _windows[0];
            active.Activate();
            NativeMethods.SetForegroundWindow(new WindowInteropHelper(active).Handle);
            active.Focus();
            PointerMoved();
        }
        catch
        {
            Finish(null);
            throw;
        }
    }

    internal void PointerMoved()
    {
        if (_finished) return;
        NativeMethods.GetCursorPos(out var p);
        Cursor = p;
        if (Mode == CaptureMode.Window)
            Selection = _snap.WindowAt(p.X, p.Y) is { } w
                ? ScreenSnapshot.Intersect(w.Bounds, _snap.Bounds)
                : _snap.MonitorAt(p.X, p.Y);
        else if (_dragStart is { } s)
            Selection = new Int32Rect(Math.Min(s.X, p.X), Math.Min(s.Y, p.Y), Math.Abs(p.X - s.X) + 1, Math.Abs(p.Y - s.Y) + 1);
        Redraw();
    }

    internal void PointerDown()
    {
        PointerMoved();
        if (Mode == CaptureMode.Region) { _dragStart = Cursor; PointerMoved(); }
    }

    internal void PointerUp()
    {
        if (_finished) return;
        PointerMoved();
        if (Mode == CaptureMode.Window)
        {
            var w = _snap.WindowAt(Cursor.X, Cursor.Y);
            var image = w != null ? _snap.CropWindow(w) : _snap.Crop(Selection);
            Finish(image == null ? null : new CaptureResult(image, w?.Title, w?.Bounds ?? Selection, w?.Handle ?? IntPtr.Zero));
            return;
        }
        if (_dragStart == null) return;
        _dragStart = null;
        if (Selection.Width < 4 || Selection.Height < 4) // クリックだけなら選び直し
        {
            Selection = Int32Rect.Empty;
            Redraw();
            return;
        }
        var region = _snap.Crop(Selection);
        Finish(region == null ? null : new CaptureResult(region, null, Selection, IntPtr.Zero));
    }

    internal void KeyPressed(Key key)
    {
        if (key == Key.Escape) Finish(null);
        else if (key == Key.Space && _dragStart == null)
        {
            Mode = Mode == CaptureMode.Region ? CaptureMode.Window : CaptureMode.Region;
            Selection = Int32Rect.Empty;
            PointerMoved();
        }
    }

    internal void Cancel() => Finish(null);

    private void Redraw()
    {
        foreach (var w in _windows) w.Redraw();
    }

    private void Finish(CaptureResult? result)
    {
        if (_finished) return;
        _finished = true;
        foreach (var w in _windows.ToList()) w.Close();
        _done.TrySetResult(result);
    }

    internal void WindowClosed(OverlayWindow window)
    {
        _windows.Remove(window);
        Finish(null);
    }
}

internal sealed class OverlayWindow : Window
{
    private readonly CaptureOverlay _owner;
    private readonly OverlaySurface _surface;

    public Int32Rect Monitor { get; }

    public OverlayWindow(CaptureOverlay owner, Int32Rect monitor)
    {
        _owner = owner;
        Monitor = monitor;
        Title = "Screenshooter キャプチャ";
        ThemeMode = ThemeMode.None;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Black;
        Cursor = Cursors.Cross;
        Focusable = true;
        InputMethod.SetIsInputMethodEnabled(this, false);
        Left = monitor.X; Top = monitor.Y; Width = 100; Height = 100;
        Content = _surface = new OverlaySurface(owner, monitor);
        SourceInitialized += (_, _) => Place();
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(Place);
        ContentRendered += (_, _) => Place();
    }

    /// <summary>WPF の単位変換を通さず、物理ピクセルでモニターに合わせる。</summary>
    private void Place()
    {
        var h = new WindowInteropHelper(this).Handle;
        if (h == IntPtr.Zero) return;
        NativeMethods.SetWindowPos(h, IntPtr.Zero, Monitor.X, Monitor.Y, Monitor.Width, Monitor.Height,
            NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
        _surface.InvalidateVisual();
    }

    public void Redraw() => _surface.InvalidateVisual();

    protected override void OnMouseMove(MouseEventArgs e) => _owner.PointerMoved();

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        CaptureMouse();
        _owner.PointerDown();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        ReleaseMouseCapture();
        _owner.PointerUp();
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e) => _owner.Cancel();

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        _owner.KeyPressed(e.Key);
        e.Handled = true;
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _owner.WindowClosed(this); // Alt+F4 などで1枚だけ閉じられた場合も全体を終える
    }
}

internal sealed class OverlaySurface(CaptureOverlay owner, Int32Rect monitor) : FrameworkElement
{
    private static readonly Brush Shade = Frozen(Color.FromArgb(110, 0, 0, 0));
    private static readonly Brush LabelBack = Frozen(Color.FromArgb(220, 24, 28, 36));
    private static readonly Brush Accent = Frozen(Color.FromRgb(74, 158, 255));

    private readonly BitmapSource? _image = CropMonitor(owner.Snapshot, monitor);

    private static BitmapSource? CropMonitor(ScreenSnapshot s, Int32Rect m)
    {
        var c = new CroppedBitmap(s.Image, new Int32Rect(m.X - s.Bounds.X, m.Y - s.Bounds.Y, m.Width, m.Height));
        c.Freeze();
        return c;
    }

    private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    protected override void OnRender(DrawingContext dc)
    {
        double k = VisualTreeHelper.GetDpi(this).DpiScaleX;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
        var all = new Rect(0, 0, monitor.Width / k, monitor.Height / k);
        dc.DrawImage(_image, all);

        var sel = ScreenSnapshot.Intersect(owner.Selection, monitor);
        Geometry shade = new RectangleGeometry(all);
        Rect r = default;
        if (!sel.IsEmpty)
        {
            r = new Rect((sel.X - monitor.X) / k, (sel.Y - monitor.Y) / k, sel.Width / k, sel.Height / k);
            shade = new CombinedGeometry(GeometryCombineMode.Exclude, shade, new RectangleGeometry(r));
        }
        dc.DrawGeometry(Shade, null, shade);
        if (!sel.IsEmpty) dc.DrawRectangle(null, new Pen(Accent, 2), r);

        double cx = (owner.Cursor.X - monitor.X) / k, cy = (owner.Cursor.Y - monitor.Y) / k;
        bool here = all.Contains(cx, cy);

        if (here && owner.Mode == CaptureMode.Region && !owner.Dragging)
        {
            var pen = new Pen(Accent, 1);
            dc.DrawLine(pen, new Point(cx, 0), new Point(cx, all.Height));
            dc.DrawLine(pen, new Point(0, cy), new Point(all.Width, cy));
        }
        if (here && !owner.Selection.IsEmpty)
            Label(dc, all, $"{owner.Selection.Width} × {owner.Selection.Height}", cx + 16, cy + 20, 13);
        if (here && !owner.Dragging)
        {
            var hint = owner.Mode == CaptureMode.Region
                ? "ドラッグで範囲を選択　｜　Space: ウィンドウ選択に切替　｜　Esc: 取り消し"
                : "クリックでウィンドウを選択　｜　Space: 範囲選択に切替　｜　Esc: 取り消し";
            if (owner.DelaySeconds > 0) hint = $"選んでから {owner.DelaySeconds} 秒後に撮影　｜　" + hint;
            var t = Text(hint, 14);
            Label(dc, all, hint, (all.Width - t.Width) / 2, cy < 90 ? all.Height - 80 : 28, 14);
        }
    }

    private void Label(DrawingContext dc, Rect all, string text, double x, double y, double size)
    {
        var t = Text(text, size);
        x = Math.Clamp(x, 10, Math.Max(10, all.Width - t.Width - 20));
        y = Math.Clamp(y, 10, Math.Max(10, all.Height - t.Height - 20));
        dc.DrawRoundedRectangle(LabelBack, null, new Rect(x - 8, y - 5, t.Width + 16, t.Height + 10), 5, 5);
        dc.DrawText(t, new Point(x, y));
    }

    private FormattedText Text(string text, double size) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Yu Gothic UI"), size,
            Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
}
