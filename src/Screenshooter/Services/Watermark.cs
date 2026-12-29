using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Screenshooter.Models;

namespace Screenshooter.Services;

/// <summary>「社外秘」などの文字を、斜めに傾けて画像全体に薄く並べる。</summary>
public static class Watermark
{
    public const int MaxLength = 40;
    private const double Angle = -30;

    internal static double Opacity(WatermarkStrength strength) =>
        strength switch { WatermarkStrength.Light => 0.14, WatermarkStrength.Strong => 0.42, _ => 0.26 };

    public static BitmapSource Add(BitmapSource image, string text, string color, WatermarkStrength strength)
    {
        text = text.Trim();
        if (text.Length == 0) return image;
        int w = image.PixelWidth, h = image.PixelHeight;
        var c = DocumentRenderer.ParseColor(color);
        var ink = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));
        ink.Freeze();

        // 縦や横に長い画像でも大きくなりすぎないよう、短い辺に合わせる。長い文言は、1つは全体が入る大きさに縮める
        double size = Math.Clamp(Math.Min(w, h) / 20.0, 12, 96);
        var t = Text(text, size, ink);
        double cos = Math.Cos(Angle * Math.PI / 180), sin = Math.Abs(Math.Sin(Angle * Math.PI / 180));
        double fit = Math.Min(w * 0.94 / (t.Width * cos + t.Height * sin), h * 0.94 / (t.Width * sin + t.Height * cos));
        if (fit < 1) t = Text(text, size = Math.Max(6, size * fit), ink);

        double stepX = t.Width + size * 3, stepY = t.Height + size * 3.2, reach = Math.Sqrt((double)w * w + (double)h * h) / 2;
        int rows = (int)Math.Ceiling(reach / stepY), columns = (int)Math.Ceiling(reach / stepX) + 1;
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.NearestNeighbor); // 文字のないところの画素を変えない
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(image, new Rect(0, 0, w, h));
            dc.PushOpacity(Opacity(strength));
            dc.PushTransform(new TranslateTransform(w / 2.0, h / 2.0));
            dc.PushTransform(new RotateTransform(Angle));
            // 中央に1つ置き、そこから広げる。隙間が縦に並ばないよう、1行おきに半分ずらす
            for (int y = -rows; y <= rows; y++)
                for (int x = -columns; x <= columns; x++)
                    dc.DrawText(t, new Point((x + (y % 2 == 0 ? 0 : 0.5)) * stepX - t.Width / 2, y * stepY - t.Height / 2));
        }
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        var result = new FormatConvertedBitmap(rtb, PixelFormats.Bgr24, null, 0);
        result.Freeze();
        return result;
    }

    private static FormattedText Text(string text, double size, Brush ink) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Yu Gothic UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), size, ink, 1);
}
