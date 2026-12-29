using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Screenshooter.Models;
using Screenshooter.Services;

namespace Screenshooter.Editing;

public enum Tool { Select, Rectangle, Ellipse, Arrow, Highlight, Text, Step, Cursor, Redaction, Crop }

/// <summary>画像と図形を表示し、マウスで編集する領域。</summary>
public sealed class EditorCanvas : FrameworkElement
{
    public const double Pad = 24;
    private const double HandleSize = 9;
    private const int BendHandle = 2;

    private enum Gesture { None, Create, Move, Resize, Crop }

    private EditorSession? _session;
    private Tool _tool;
    private Gesture _gesture;
    private Point _start, _last;
    private int _handle;
    private ShapeItem? _before;
    private Rect _cropDraft;
    private bool _startedOutside;
    private double _zoom = 1;

    /// <summary>新しい図形に使う色や線幅。</summary>
    public ShapeItem ShapeStyle { get; set; } = new();
    /// <summary>文字入力中で、描画を隠す図形。</summary>
    public string? HiddenShapeId { get; set; }

    public event Action<ShapeItem?, Point>? TextEditRequested;
    /// <summary>画像の外側がクリックされた。</summary>
    public event Action? OutsideClicked;

    public EditorCanvas()
    {
        Focusable = true;
        FocusVisualStyle = null;
        InputMethod.SetIsInputMethodEnabled(this, false);
    }

    public EditorSession? Session
    {
        get => _session;
        set
        {
            AbortGesture();
            if (_session != null) { _session.Changed -= Refresh; _session.SelectionChanged -= InvalidateVisual; }
            _session = value;
            if (_session != null) { _session.Changed += Refresh; _session.SelectionChanged += InvalidateVisual; }
            HiddenShapeId = null;
            Refresh();
        }
    }

    public Tool Tool
    {
        get => _tool;
        set
        {
            AbortGesture();
            _tool = value;
            Cursor = value == Tool.Select ? Cursors.Arrow : value == Tool.Text ? Cursors.IBeam : Cursors.Cross;
            InvalidateVisual();
        }
    }

    public double Zoom
    {
        get => _zoom;
        set { _zoom = value; Refresh(); }
    }

    private void Refresh()
    {
        InvalidateMeasure();
        InvalidateVisual();
    }

    // ---- 座標変換 ----

    private double Dpi => VisualTreeHelper.GetDpi(this).DpiScaleX;
    public double ViewScaleX => (_session?.Doc.ScaleX ?? 1) * _zoom / Dpi;
    public double ViewScaleY => (_session?.Doc.ScaleY ?? 1) * _zoom / Dpi;

    public Point ToImage(Point p)
    {
        var c = _session!.Doc.CropRect;
        return new Point((p.X - Pad) / ViewScaleX + c.X, (p.Y - Pad) / ViewScaleY + c.Y);
    }

    public Point ToView(Point p)
    {
        var c = _session!.Doc.CropRect;
        return new Point((p.X - c.X) * ViewScaleX + Pad, (p.Y - c.Y) * ViewScaleY + Pad);
    }

    private Rect ToView(Rect r) => new(ToView(r.TopLeft), ToView(r.BottomRight));

    protected override Size MeasureOverride(Size available)
    {
        if (_session == null) return default;
        var d = _session.Doc;
        return new Size(d.FinalWidth * _zoom / Dpi + Pad * 2, d.FinalHeight * _zoom / Dpi + Pad * 2);
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Refresh();
    }

    // ---- 描画 ----

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // 余白でもクリックを受ける
        if (_session == null) return;
        var doc = _session.Doc;
        RenderOptions.SetBitmapScalingMode(this, _zoom * doc.ScaleX >= 2 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);

        var page = ToView(new Rect(doc.CropRect.X, doc.CropRect.Y, doc.CropRect.Width, doc.CropRect.Height));
        dc.PushClip(new RectangleGeometry(page));
        dc.PushTransform(new MatrixTransform(ViewScaleX, 0, 0, ViewScaleY,
            Pad - doc.CropRect.X * ViewScaleX, Pad - doc.CropRect.Y * ViewScaleY));
        DocumentRenderer.DrawContent(dc, doc, _session.BaseImage, HiddenShapeId);
        dc.Pop();
        dc.Pop();
        dc.DrawRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(60, 0, 0, 0)), 1), page);

        if (_gesture == Gesture.Crop)
        {
            var r = ToView(_cropDraft);
            var shade = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(page), new RectangleGeometry(r));
            dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(130, 0, 0, 0)), null, shade);
            dc.DrawRectangle(null, new Pen(Brushes.White, 1.5), r);
        }

        if (_session.Selected is { } s && s.Id != HiddenShapeId) DrawSelection(dc, s);
    }

    private void DrawSelection(DrawingContext dc, ShapeItem s)
    {
        var accent = new SolidColorBrush(Color.FromRgb(31, 111, 235));
        if (s.Kind != ShapeKind.Arrow)
        {
            var r = ToView(DocumentRenderer.Bounds(s));
            dc.DrawRectangle(null, new Pen(Brushes.White, 2), r);
            dc.DrawRectangle(null, new Pen(accent, 1) { DashStyle = DashStyles.Dash }, r);
        }
        var handles = Handles(s);
        for (int i = 0; i < handles.Count; i++)
        {
            var p = handles[i];
            if (s.Kind == ShapeKind.Arrow && i == BendHandle)
                dc.DrawEllipse(Brushes.White, new Pen(accent, 1.5), p, HandleSize / 2 + 0.5, HandleSize / 2 + 0.5);
            else
                dc.DrawRectangle(Brushes.White, new Pen(accent, 1.5),
                    new Rect(p.X - HandleSize / 2, p.Y - HandleSize / 2, HandleSize, HandleSize));
        }
    }

    /// <summary>サイズ変更ハンドルの表示位置。矢印は両端と曲げるための中央、箱形は左上から時計回りに8点。</summary>
    private List<Point> Handles(ShapeItem s)
    {
        switch (s.Kind)
        {
            case ShapeKind.Arrow:
                Point a = ToView(new Point(s.X1, s.Y1)), b = ToView(new Point(s.X2, s.Y2));
                // 短い矢印では、つかんで動かす場所が残るように中央を省く
                return s.IsCurved || (b - a).Length >= 60 ? [a, b, ToView(s.MidPoint)] : [a, b];
            case ShapeKind.Text:
            case ShapeKind.Step:
            case ShapeKind.Cursor:
                return [];
            default:
                var r = ToView(s.Box);
                double mx = (r.Left + r.Right) / 2, my = (r.Top + r.Bottom) / 2;
                return [r.TopLeft, new(mx, r.Top), r.TopRight, new(r.Right, my), r.BottomRight, new(mx, r.Bottom), r.BottomLeft, new(r.Left, my)];
        }
    }

    private int HandleAt(Point view)
    {
        if (_session?.Selected is not { } s) return -1;
        return Handles(s).FindIndex(h => Math.Abs(h.X - view.X) <= HandleSize && Math.Abs(h.Y - view.Y) <= HandleSize);
    }

    private ShapeItem? ShapeAt(Point p)
    {
        double tol = 5 / ViewScaleX;
        var shapes = _session!.Doc.Shapes;
        // 描かれる順は、貼り付けた画像、モザイク等、蛍光ペン、そのほかの図形。手前から探す
        var order = shapes.AsEnumerable().Reverse()
            .OrderBy(s => s.Kind switch { ShapeKind.Image => 3, ShapeKind.Redaction => 2, ShapeKind.Highlight => 1, _ => 0 }).ToList();
        return order.Find(s => DocumentRenderer.HitTest(s, p, tol, true))
               ?? order.Find(s => DocumentRenderer.HitTest(s, p, tol, false));
    }

    // ---- マウス ----

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        if (_session == null) return;
        e.Handled = true;
        PointerDown(e.GetPosition(this), e.ClickCount);
        if (_gesture != Gesture.None) CaptureMouse();
    }

    internal void PointerDown(Point view, int clicks = 1)
    {
        if (_session == null || _session.InGesture) return;
        _start = _last = ToImage(view);
        var page = _session.Doc.CropRect;
        _startedOutside = !new Rect(page.X, page.Y, page.Width, page.Height).Contains(_start);

        if (_tool != Tool.Crop && (_handle = HandleAt(view)) >= 0)
        {
            Begin(Gesture.Resize);
            return;
        }

        // 描画とトリミングは画像の外からドラッグを始められるよう、離したときに判定する
        if (_startedOutside && (_tool is Tool.Select or Tool.Text or Tool.Step or Tool.Cursor))
        {
            OutsideClicked?.Invoke();
            return;
        }

        switch (_tool)
        {
            case Tool.Select:
                var hit = ShapeAt(_start);
                _session.Selected = hit;
                if (hit == null) return;
                if (clicks == 2 && hit.Kind == ShapeKind.Text) TextEditRequested?.Invoke(hit, _start);
                else Begin(Gesture.Move);
                break;

            case Tool.Text:
                var text = ShapeAt(_start);
                TextEditRequested?.Invoke(text?.Kind == ShapeKind.Text ? text : null, _start);
                break;

            case Tool.Step:
                var step = NewShape(ShapeKind.Step);
                step.Number = _session.Doc.NextStepNumber();
                _session.AddShape(step);
                break;

            case Tool.Cursor:
                _session.AddShape(NewShape(ShapeKind.Cursor));
                break;

            case Tool.Crop:
                _session.Selected = null;
                _cropDraft = new Rect(_start, _start);
                _gesture = Gesture.Crop;
                break;

            default:
                Begin(Gesture.Create);
                var s = NewShape(_tool switch
                {
                    Tool.Rectangle => ShapeKind.Rectangle,
                    Tool.Ellipse => ShapeKind.Ellipse,
                    Tool.Arrow => ShapeKind.Arrow,
                    Tool.Highlight => ShapeKind.Highlight,
                    _ => ShapeKind.Redaction,
                });
                _session.Doc.Shapes.Add(s);
                _session.Selected = s;
                break;
        }
    }

    private void Begin(Gesture g)
    {
        _session!.BeginGesture();
        _before = _session.Selected?.Clone();
        _gesture = g;
    }

    public ShapeItem NewShape(ShapeKind kind)
    {
        var s = ShapeStyle.Clone(true);
        s.Kind = kind;
        s.X1 = s.X2 = _start.X;
        s.Y1 = s.Y2 = _start.Y;
        s.Text = null;
        s.Number = 0;
        s.Bend = s.BendShift = 0;
        return s;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        PointerMove(e.GetPosition(this), Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
    }

    internal void PointerMove(Point view, bool shift = false)
    {
        if (_session == null) return;
        if (_gesture == Gesture.None)
        {
            if (_tool != Tool.Crop) UpdateCursor(view);
            return;
        }

        var p = ToImage(view);
        var s = _session.Selected;
        switch (_gesture)
        {
            case Gesture.Crop:
                var c = _session.Doc.CropRect;
                _cropDraft = Rect.Intersect(new Rect(_start, p), new Rect(c.X, c.Y, c.Width, c.Height));
                if (_cropDraft.IsEmpty) _cropDraft = new Rect(_start, new Size(0, 0));
                InvalidateVisual();
                return;
            case Gesture.Create when s != null:
                var end = shift ? Constrain(s.Kind, _start, p) : p;
                s.X2 = end.X; s.Y2 = end.Y;
                break;
            case Gesture.Move when s != null:
                s.Offset(p.X - _last.X, p.Y - _last.Y);
                break;
            case Gesture.Resize when s != null && _before != null:
                Resize(s, _before, p, shift);
                break;
        }
        _last = p;
        _session.NotifyGesture();
    }

    private void Resize(ShapeItem s, ShapeItem before, Point p, bool shift)
    {
        if (s.Kind == ShapeKind.Arrow)
        {
            if (_handle == BendHandle)
            {
                s.MidPoint = p;
                if (shift) s.BendShift = 0;
                // まっすぐに近ければ直線に戻す
                Point from = ToView(new Point(s.X1, s.Y1)), to = ToView(new Point(s.X2, s.Y2));
                if (Math.Abs(s.Bend) * (to - from).Length < 6) s.Bend = s.BendShift = 0;
                return;
            }
            var fixedPoint = _handle == 0 ? new Point(before.X2, before.Y2) : new Point(before.X1, before.Y1);
            if (shift) p = Constrain(s.Kind, fixedPoint, p);
            if (_handle == 0) { s.X1 = p.X; s.Y1 = p.Y; } else { s.X2 = p.X; s.Y2 = p.Y; }
            return;
        }
        bool left = _handle is 0 or 6 or 7, right = _handle is 2 or 3 or 4;
        bool top = _handle is 0 or 1 or 2, bottom = _handle is 4 or 5 or 6;
        if (s.Kind == ShapeKind.Image)
        {
            // 角では縦横比を保ち、辺では伸び縮みさせる。裏返らないよう、反対側は越えない
            double w = Math.Max(1, before.X2 - before.X1), h = Math.Max(1, before.Y2 - before.Y1);
            double sx = (left ? before.X2 - p.X : p.X - before.X1) / w, sy = (top ? before.Y2 - p.Y : p.Y - before.Y1) / h;
            double min = 8 / Math.Min(w, h);
            if ((left || right) && (top || bottom)) sx = sy = Math.Max(min, Math.Max(sx, sy));
            else { sx = Math.Max(8 / w, sx); sy = Math.Max(8 / h, sy); }
            p = new Point(left ? before.X2 - w * sx : before.X1 + w * sx, top ? before.Y2 - h * sy : before.Y1 + h * sy);
        }
        else if (shift && (left || right) && (top || bottom))
            p = Constrain(s.Kind, new Point(left ? before.X2 : before.X1, top ? before.Y2 : before.Y1), p);
        if (left) s.X1 = p.X;
        if (right) s.X2 = p.X;
        if (top) s.Y1 = p.Y;
        if (bottom) s.Y2 = p.Y;
    }

    /// <summary>Shift 中の制限。矢印は45度刻み、それ以外は正方形・正円。</summary>
    private static Point Constrain(ShapeKind kind, Point origin, Point p)
    {
        var v = p - origin;
        if (kind == ShapeKind.Arrow)
        {
            double angle = Math.Round(Math.Atan2(v.Y, v.X) / (Math.PI / 4)) * (Math.PI / 4);
            return origin + new Vector(Math.Cos(angle), Math.Sin(angle)) * v.Length;
        }
        double side = Math.Max(Math.Abs(v.X), Math.Abs(v.Y));
        return new Point(origin.X + (v.X < 0 ? -side : side), origin.Y + (v.Y < 0 ? -side : side));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        PointerUp();
    }

    internal void PointerUp()
    {
        if (_session == null || _gesture == Gesture.None) return;
        var g = _gesture;
        _gesture = Gesture.None; // 先に戻し、マウス解放時の取り消し処理を動かさない
        ReleaseMouseCapture();

        if (g == Gesture.Crop)
        {
            if (_cropDraft.Width >= 2 && _cropDraft.Height >= 2)
            {
                var area = _cropDraft;
                _session.Edit(() => _session.Doc.SetCrop(area));
            }
            else if (_startedOutside) OutsideClicked?.Invoke();
            InvalidateVisual();
            return;
        }

        if (g == Gesture.Create && _session.Selected is { } s
            && Math.Abs(s.X2 - s.X1) * ViewScaleX < 4 && Math.Abs(s.Y2 - s.Y1) * ViewScaleY < 4)
        {
            // 描画ツールでのクリックだけなら、図形の選択として扱う
            _session.CancelGesture();
            if (_startedOutside) OutsideClicked?.Invoke();
            else _session.Selected = ShapeAt(_start);
            return;
        }
        _session.Selected?.Normalize();
        _session.CommitGesture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        AbortGesture();
    }

    /// <summary>ドラッグ中なら取り消して true を返す。</summary>
    public bool AbortGesture()
    {
        if (_gesture == Gesture.None) return false;
        var g = _gesture;
        _gesture = Gesture.None;
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (g != Gesture.Crop) _session?.CancelGesture();
        InvalidateVisual();
        return true;
    }

    private void UpdateCursor(Point view)
    {
        int h = HandleAt(view);
        if (h >= 0)
        {
            Cursor = _session!.Selected!.Kind == ShapeKind.Arrow ? Cursors.SizeAll : (h % 4) switch
            {
                0 => Cursors.SizeNWSE,
                1 => Cursors.SizeNS,
                2 => Cursors.SizeNESW,
                _ => Cursors.SizeWE,
            };
            return;
        }
        Cursor = _tool switch
        {
            Tool.Select => ShapeAt(ToImage(view)) != null ? Cursors.SizeAll : Cursors.Arrow,
            Tool.Text => Cursors.IBeam,
            _ => Cursors.Cross,
        };
    }
}
