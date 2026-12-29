using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Screenshooter.Models;

namespace Screenshooter.Services;

/// <summary>画像の貼り付け、白黒化、モザイク等、画素に対する処理。</summary>
public static class ImageProcessor
{
    /// <summary>元画像に貼り付けた画像を重ね、白黒化とモザイク等と蛍光ペンを焼き込み、トリミングした画像を作る。</summary>
    public static BitmapSource BuildBase(BitmapSource source, CaptureDocument doc)
    {
        int w = source.PixelWidth, h = source.PixelHeight, stride = w * 4;
        var redactions = doc.Shapes.Where(s => s.Kind == ShapeKind.Redaction).ToList();
        var images = doc.Shapes.Where(s => s.Kind == ShapeKind.Image).ToList();
        var highlights = doc.Shapes.Where(s => s.Kind == ShapeKind.Highlight).ToList();
        BitmapSource result = source;

        if (doc.Gray != GrayMode.None || redactions.Count > 0 || images.Count > 0 || highlights.Count > 0)
        {
            var px = new byte[stride * h];
            ToBgr32(source).CopyPixels(px, stride, 0);
            // モザイク等で隠せるよう、貼り付けた画像を先に重ねる
            foreach (var s in images) Paste(px, w, h, s, s.ImageFile == null ? null : doc.ImageSource?.Invoke(s.ImageFile));
            if (doc.Gray != GrayMode.None) ToGray(px);
            foreach (var r in redactions) Redact(px, w, h, r, doc.Gray == GrayMode.All);
            foreach (var s in highlights) Highlight(px, w, h, s, doc.Gray == GrayMode.All);
            result = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, px, stride);
        }

        if (doc.Crop != null) result = new CroppedBitmap(result, doc.CropRect);
        if (result.CanFreeze) result.Freeze();
        return result;
    }

    public static BitmapSource ToBgr32(BitmapSource source) =>
        source.Format == PixelFormats.Bgr32 ? source : new FormatConvertedBitmap(source, PixelFormats.Bgr32, null, 0);

    public static byte Luminance(byte r, byte g, byte b) => (byte)((r * 299 + g * 587 + b * 114 + 500) / 1000);

    private static void Paste(byte[] px, int w, int h, ShapeItem s, BitmapSource? image)
    {
        // 等倍のときにぼやけないよう、画素の境目に合わせる
        double left = Math.Round(s.Box.X), top = Math.Round(s.Box.Y), width = Math.Round(s.Box.Width), height = Math.Round(s.Box.Height);
        int x0 = (int)Math.Clamp(left, 0, w), x1 = (int)Math.Clamp(left + width, 0, w);
        int y0 = (int)Math.Clamp(top, 0, h), y1 = (int)Math.Clamp(top + height, 0, h);
        if (x1 <= x0 || y1 <= y0) return;

        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
        {
            var box = new Rect(left - x0, top - y0, width, height);
            if (image != null) dc.DrawImage(image, box);
            else dc.DrawRectangle(Brushes.Silver, null, box); // ファイルを読み込めない
        }
        int rw = x1 - x0, rh = y1 - y0;
        var part = new RenderTargetBitmap(rw, rh, 96, 96, PixelFormats.Pbgra32);
        part.Render(visual);
        var over = new byte[rw * rh * 4];
        part.CopyPixels(over, rw * 4, 0);

        Parallel.For(0, rh, y =>
        {
            for (int x = 0; x < rw; x++)
            {
                int from = (y * rw + x) * 4, to = ((y + y0) * w + x + x0) * 4, rest = 255 - over[from + 3];
                for (int ch = 0; ch < 3; ch++) px[to + ch] = (byte)Math.Min(255, over[from + ch] + (px[to + ch] * rest + 127) / 255);
            }
        });
    }

    private static void ToGray(byte[] px)
    {
        for (int i = 0; i < px.Length; i += 4)
            px[i] = px[i + 1] = px[i + 2] = Luminance(px[i + 2], px[i + 1], px[i]);
    }

    private static void Redact(byte[] px, int w, int h, ShapeItem s, bool grayFill)
    {
        // 少しでも掛かった画素は隠す
        var b = s.Box;
        int x0 = (int)Math.Clamp(Math.Floor(b.Left), 0, w), x1 = (int)Math.Clamp(Math.Ceiling(b.Right), 0, w);
        int y0 = (int)Math.Clamp(Math.Floor(b.Top), 0, h), y1 = (int)Math.Clamp(Math.Ceiling(b.Bottom), 0, h);
        if (x1 <= x0 || y1 <= y0) return;

        int strength = Math.Clamp(s.Strength, 4, 200);
        switch (s.Redaction)
        {
            case RedactionMode.Fill: Fill(px, w, x0, y0, x1, y1, s, grayFill); break;
            case RedactionMode.Blur: Blur(px, w, x0, y0, x1, y1, strength); break;
            default: Mosaic(px, w, x0, y0, x1, y1, strength); break;
        }
    }

    /// <summary>
    /// 蛍光ペン。明るい画面では色を掛け合わせ、黒い文字を黒いまま残す。
    /// 暗い画面では掛けても見えないので、逆に明るくして、白い文字を白いまま残す。
    /// </summary>
    private static void Highlight(byte[] px, int w, int h, ShapeItem s, bool gray)
    {
        var b = s.Box;
        int x0 = (int)Math.Clamp(Math.Round(b.Left), 0, w), x1 = (int)Math.Clamp(Math.Round(b.Right), 0, w);
        int y0 = (int)Math.Clamp(Math.Round(b.Top), 0, h), y1 = (int)Math.Clamp(Math.Round(b.Bottom), 0, h);
        if (x1 <= x0 || y1 <= y0) return;

        long sum = 0;
        for (int y = y0; y < y1; y++)
            for (int i = (y * w + x0) * 4, end = (y * w + x1) * 4; i < end; i += 4) sum += Luminance(px[i + 2], px[i + 1], px[i]);
        bool dark = sum / ((long)(x1 - x0) * (y1 - y0)) < 100;

        var c = DocumentRenderer.ParseColor(s.HighlightColor, gray);
        // 濃い色を選んでも文字が読めるよう、色を薄めて使う
        var tables = new[] { c.B, c.G, c.R }.Select(v => Enumerable.Range(0, 256).Select(p => (byte)Math.Round(
            dark ? 255 - (255 - p) * (1 - v / 255.0 * 0.45) : p * (1 - (1 - v / 255.0) * 0.65))).ToArray()).ToArray();
        for (int y = y0; y < y1; y++)
            for (int i = (y * w + x0) * 4, end = (y * w + x1) * 4; i < end; i += 4)
                for (int ch = 0; ch < 3; ch++) px[i + ch] = tables[ch][px[i + ch]];
    }

    private static void Fill(byte[] px, int w, int x0, int y0, int x1, int y1, ShapeItem s, bool gray)
    {
        var c = DocumentRenderer.ParseColor(s.Stroke, gray); // 透けないよう不透明度は無視する
        for (int y = y0; y < y1; y++)
            for (int i = (y * w + x0) * 4, end = (y * w + x1) * 4; i < end; i += 4)
            {
                px[i] = c.B; px[i + 1] = c.G; px[i + 2] = c.R;
            }
    }

    private static void Mosaic(byte[] px, int w, int x0, int y0, int x1, int y1, int size)
    {
        for (int by = y0; by < y1; by += size)
            for (int bx = x0; bx < x1; bx += size)
            {
                int ex = Math.Min(bx + size, x1), ey = Math.Min(by + size, y1);
                long b = 0, g = 0, r = 0;
                for (int y = by; y < ey; y++)
                    for (int x = bx; x < ex; x++)
                    {
                        int i = (y * w + x) * 4;
                        b += px[i]; g += px[i + 1]; r += px[i + 2];
                    }
                int n = (ex - bx) * (ey - by);
                byte bb = (byte)(b / n), gg = (byte)(g / n), rr = (byte)(r / n);
                for (int y = by; y < ey; y++)
                    for (int x = bx; x < ex; x++)
                    {
                        int i = (y * w + x) * 4;
                        px[i] = bb; px[i + 1] = gg; px[i + 2] = rr;
                    }
            }
    }

    /// <summary>移動平均を3回かけてガウスぼかしに近づける。範囲外の画素は使わない。</summary>
    private static void Blur(byte[] px, int w, int x0, int y0, int x1, int y1, int radius)
    {
        int rw = x1 - x0, rh = y1 - y0;
        for (int pass = 0; pass < 3; pass++)
        {
            Parallel.For(y0, y1, y => BoxLine(px, (y * w + x0) * 4, 4, rw, radius));
            Parallel.For(x0, x1, x => BoxLine(px, (y0 * w + x) * 4, w * 4, rh, radius));
        }
    }

    private static void BoxLine(byte[] px, int start, int step, int n, int radius)
    {
        var src = new byte[n];
        for (int ch = 0; ch < 3; ch++)
        {
            for (int k = 0; k < n; k++) src[k] = px[start + ch + k * step];
            int sum = 0, count = 0;
            for (int k = 0; k <= Math.Min(radius, n - 1); k++) { sum += src[k]; count++; }
            for (int k = 0; k < n; k++)
            {
                px[start + ch + k * step] = (byte)(sum / count);
                if (k + radius + 1 < n) { sum += src[k + radius + 1]; count++; }
                if (k - radius >= 0) { sum -= src[k - radius]; count--; }
            }
        }
    }
}

/// <summary>焼き込み済みの画像を、内容が変わらない限り使い回す。</summary>
public sealed class BaseImageCache(BitmapSource source)
{
    private string? _key;
    private BitmapSource? _image;

    public BitmapSource Get(CaptureDocument doc)
    {
        var key = $"{doc.Gray}|{doc.CropRect}|" + string.Join(";", doc.Shapes
            .Where(s => s.Kind is ShapeKind.Redaction or ShapeKind.Image or ShapeKind.Highlight)
            .Select(s => FormattableString.Invariant($"{s.X1},{s.Y1},{s.X2},{s.Y2},{s.Redaction},{s.Strength},{s.Stroke},{s.HighlightColor},{s.Kind},{s.ImageFile}")));
        if (_image == null || key != _key)
        {
            _image = ImageProcessor.BuildBase(source, doc);
            _key = key;
        }
        return _image;
    }
}
