using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Screenshooter.Models;

namespace Screenshooter.Services;

/// <summary>編集内容の描画。画面表示と画像出力の両方で使う。</summary>
public static class DocumentRenderer
{
    private const double TextPadding = 6;

    /// <summary>出力サイズで描画した画像を返す。サイズを指定すると、その大きさに縮める。範囲（元画像の座標）を指定すると、そこだけを描く。</summary>
    public static BitmapSource Render(CaptureDocument doc, BitmapSource baseImage, int? width = null, int? height = null, Int32Rect? area = null)
    {
        int w = width ?? doc.FinalWidth, h = height ?? doc.FinalHeight;
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
        {
            var crop = area ?? doc.CropRect;
            dc.PushTransform(new ScaleTransform((double)w / crop.Width, (double)h / crop.Height));
            dc.PushTransform(new TranslateTransform(-crop.X, -crop.Y));
            DrawContent(dc, doc, baseImage);
        }
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        var result = new FormatConvertedBitmap(rtb, PixelFormats.Bgr24, null, 0);
        result.Freeze();
        return result;
    }

    public static BitmapSource RenderThumbnail(CaptureDocument doc, BitmapSource baseImage, int maxW = 320, int maxH = 200)
    {
        double k = Math.Min(1, Math.Min((double)maxW / doc.FinalWidth, (double)maxH / doc.FinalHeight));
        return Render(doc, baseImage, Math.Max(1, (int)(doc.FinalWidth * k)), Math.Max(1, (int)(doc.FinalHeight * k)));
    }

    /// <summary>元画像のピクセル座標系で、画像と図形を描く。</summary>
    public static void DrawContent(DrawingContext dc, CaptureDocument doc, BitmapSource baseImage, string? hiddenId = null)
    {
        var c = doc.CropRect;
        dc.DrawImage(baseImage, new Rect(c.X, c.Y, c.Width, c.Height));
        foreach (var s in doc.Shapes)
            if (s.Id != hiddenId) DrawShape(dc, s, doc.Gray == GrayMode.All);
    }

    private static void DrawShape(DrawingContext dc, ShapeItem s, bool gray)
    {
        var stroke = MakeBrush(s.Stroke, gray);
        var fill = s.Fill == null ? null : MakeBrush(s.Fill, gray);
        switch (s.Kind)
        {
            case ShapeKind.Rectangle:
            case ShapeKind.Ellipse:
                var pen = new Pen(stroke, s.StrokeWidth) { LineJoin = PenLineJoin.Round };
                dc.DrawGeometry(fill, pen, Outline(s));
                break;
            case ShapeKind.Arrow:
                dc.DrawGeometry(stroke, null, ArrowGeometry(s));
                break;
            case ShapeKind.Text:
                if (fill != null) dc.DrawRoundedRectangle(fill, null, Bounds(s), 4, 4);
                ColorEmoji.DrawText(dc, MakeText(s, stroke), new Point(s.X1, s.Y1), gray);
                break;
            case ShapeKind.Step:
                double r = StepRadius(s);
                var c = ParseColor(s.Stroke, gray);
                bool light = ImageProcessor.Luminance(c.R, c.G, c.B) > 160;
                dc.DrawEllipse(stroke, new Pen(light ? Brushes.Black : Brushes.White, Math.Max(1.5, r * 0.1)),
                    new Point(s.X1, s.Y1), r, r);
                var t = MakeText(s.Number.ToString(), "Segoe UI", s.FontSize * (s.Number > 99 ? 0.65 : s.Number > 9 ? 0.85 : 1),
                    light ? Brushes.Black : Brushes.White, FontWeights.Bold);
                dc.DrawText(t, new Point(s.X1 - t.Width / 2, s.Y1 - t.Height / 2));
                break;
            case ShapeKind.Cursor:
                CursorArt.Draw(dc, s.Cursor, new Point(s.X1, s.Y1), CursorSize(s));
                break;
            // Redaction、Image、Highlight は画像側に焼き込み済み
        }
    }

    // ---- 形状 ----

    public static double StepRadius(ShapeItem s) => s.FontSize * 0.85;

    private static double CursorSize(ShapeItem s) => Math.Clamp(s.CursorSize, 8, 2000);

    public static Rect Bounds(ShapeItem s)
    {
        switch (s.Kind)
        {
            case ShapeKind.Text:
                var t = MakeText(s, Brushes.Black);
                var r = new Rect(s.X1, s.Y1, Math.Max(t.WidthIncludingTrailingWhitespace, 8), t.Height);
                r.Inflate(TextPadding, TextPadding / 2);
                return r;
            case ShapeKind.Step:
                double radius = StepRadius(s);
                return new Rect(s.X1 - radius, s.Y1 - radius, radius * 2, radius * 2);
            case ShapeKind.Cursor:
                return CursorArt.Bounds(s.Cursor, new Point(s.X1, s.Y1), CursorSize(s));
            default:
                return s.Box;
        }
    }

    private static Geometry Outline(ShapeItem s) =>
        s.Kind == ShapeKind.Ellipse ? new EllipseGeometry(s.Box) : new RectangleGeometry(s.Box);

    /// <summary>矢印の軸。from から制御点を経て to までの2次曲線。</summary>
    private static PathGeometry Curve(Point from, Point control, Point to) =>
        new([new PathFigure(from, [new QuadraticBezierSegment(control, to, true)], false)]);

    private static Point CurveControl(ShapeItem s)
    {
        var m = s.MidPoint;
        return new(2 * m.X - (s.X1 + s.X2) / 2, 2 * m.Y - (s.Y1 + s.Y2) / 2);
    }

    private static Geometry CurvedArrowGeometry(ShapeItem s)
    {
        const int steps = 100;
        Point a = new(s.X1, s.Y1), b = new(s.X2, s.Y2), c = CurveControl(s);
        Point At(double t) => new((1 - t) * (1 - t) * a.X + 2 * t * (1 - t) * c.X + t * t * b.X,
                                  (1 - t) * (1 - t) * a.Y + 2 * t * (1 - t) * c.Y + t * t * b.Y);
        double len = 0;
        for (int i = 0; i < steps; i++) len += (At((i + 1.0) / steps) - At((double)i / steps)).Length;
        if (len < 0.5) return Geometry.Empty;
        double head = Math.Min(len, Math.Max(12, s.StrokeWidth * 4)), half = head * 0.5;

        // 先端の三角の付け根を曲線の上に置き、三角の向きを曲線に合わせる
        double reach = head * 0.85, near = 1, far = 1;
        while (far > 0 && (b - At(far)).Length < reach) { near = far; far = Math.Max(0, far - 1.0 / steps); }
        for (int i = 0; i < 20; i++)
        {
            double mid = (near + far) / 2;
            if ((b - At(mid)).Length < reach) near = mid; else far = mid;
        }
        var neck = At(far);
        var v = b - neck;
        if (v.Length < 0.01) return Geometry.Empty;
        v.Normalize();
        var n = new Vector(-v.Y, v.X);

        var tip = new StreamGeometry();
        using (var ctx = tip.Open())
        {
            ctx.BeginFigure(b, true, true);
            ctx.PolyLineTo([b - v * head + n * half, neck, b - v * head - n * half], true, false);
        }
        // 半透明の色でも重なりが濃くならないよう、1つの形にまとめる
        var shaft = Curve(a, a + (c - a) * far, neck)
            .GetWidenedPathGeometry(new Pen(Brushes.Black, Math.Min(s.StrokeWidth, head)) { LineJoin = PenLineJoin.Round }, 0.05, ToleranceType.Absolute);
        return Geometry.Combine(shaft, tip, GeometryCombineMode.Union, null, 0.05, ToleranceType.Absolute);
    }

    private static Geometry ArrowGeometry(ShapeItem s)
    {
        if (s.IsCurved) return CurvedArrowGeometry(s);
        Point a = new(s.X1, s.Y1), b = new(s.X2, s.Y2);
        var v = b - a;
        double len = v.Length;
        if (len < 0.5) return Geometry.Empty;
        v /= len;
        var n = new Vector(-v.Y, v.X);
        double head = Math.Min(len, Math.Max(12, s.StrokeWidth * 4));
        double half = head * 0.5, w = Math.Min(s.StrokeWidth / 2, half);
        var neck = b - v * head * 0.85;

        var g = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(a + n * w, true, true);
            ctx.LineTo(neck + n * w, true, false);
            ctx.LineTo(b - v * head + n * half, true, false);
            ctx.LineTo(b, true, false);
            ctx.LineTo(b - v * head - n * half, true, false);
            ctx.LineTo(neck - n * w, true, false);
            ctx.LineTo(a - n * w, true, false);
        }
        return g;
    }

    /// <summary>点が図形に当たるか。strict でなければ、塗りのない図形の内側も当たりとする。</summary>
    public static bool HitTest(ShapeItem s, Point p, double tolerance, bool strict)
    {
        switch (s.Kind)
        {
            case ShapeKind.Rectangle:
            case ShapeKind.Ellipse:
                var g = Outline(s);
                if ((s.Fill != null || !strict) && g.FillContains(p)) return true;
                return g.StrokeContains(new Pen(Brushes.Black, s.StrokeWidth + tolerance * 2), p);
            case ShapeKind.Arrow:
                var line = Curve(new Point(s.X1, s.Y1), CurveControl(s), new Point(s.X2, s.Y2));
                return line.StrokeContains(new Pen(Brushes.Black, s.StrokeWidth + tolerance * 2), p)
                       || ArrowGeometry(s).FillContains(p);
            case ShapeKind.Step:
                return (p - new Point(s.X1, s.Y1)).Length <= StepRadius(s) + tolerance;
            case ShapeKind.Cursor:
                return Rect.Inflate(Bounds(s), tolerance, tolerance).Contains(p);
            default:
                return Bounds(s).Contains(p);
        }
    }

    // ---- 色と文字 ----

    public static Color ParseColor(string? text, bool gray = false)
    {
        Color c;
        try { c = (Color)ColorConverter.ConvertFromString(text ?? "#FFE53935"); }
        catch (Exception ex) when (ex is FormatException or NotSupportedException or NullReferenceException) { c = Colors.Red; }
        if (!gray) return c;
        byte y = ImageProcessor.Luminance(c.R, c.G, c.B);
        return Color.FromArgb(c.A, y, y, y);
    }

    private static SolidColorBrush MakeBrush(string color, bool gray)
    {
        var b = new SolidColorBrush(ParseColor(color, gray));
        b.Freeze();
        return b;
    }

    private static FormattedText MakeText(ShapeItem s, Brush brush)
    {
        var text = MakeText(s.Text ?? "", s.FontFamily, s.FontSize, brush, FontWeights.SemiBold);
        ColorEmoji.ApplyFont(text, s.Text ?? "");
        return text;
    }

    private static FormattedText MakeText(string text, string font, double size, Brush brush, FontWeight weight) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily(font), FontStyles.Normal, weight, FontStretches.Normal),
            Math.Clamp(size, 1, 2000), brush, 1.0);
}
