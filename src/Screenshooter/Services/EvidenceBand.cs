using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Screenshooter.Models;

namespace Screenshooter.Services;

/// <summary>テストの証跡などに使えるよう、日時とユーザー名の帯を画像の外側に付ける。</summary>
public static class EvidenceBand
{
    private static readonly Brush Back = Frozen(0xE9, 0xED, 0xF2), Line = Frozen(0x9A, 0xA5, 0xB3), Ink = Frozen(0x1F, 0x2D, 0x3D);

    /// <summary>帯に書く内容。撮影者を記録していない以前の画像では、撮影か複製かも分からないので「作成」とし、出力した人を載せる。</summary>
    internal static (string Time, string User) Describe(CaptureEntry e)
    {
        var time = e.CreatedAt.ToString("yyyy/MM/dd HH:mm:ss", CultureInfo.InvariantCulture);
        if (string.IsNullOrWhiteSpace(e.Author)) return ("作成日時: " + time, "出力者: " + ProjectStore.CurrentUser());
        var kind = e.Duplicated ? "複製" : "撮影";
        return ($"{kind}日時: {time}", $"{kind}者: {e.Author}");
    }

    public static BitmapSource Add(BitmapSource image, CaptureEntry entry, EvidencePosition position)
    {
        if (position == EvidencePosition.None) return image;
        int w = image.PixelWidth, h = image.PixelHeight;
        double size = Math.Clamp(w / 64.0, 14, 40), pad = Math.Round(size * 0.7);
        var (timeText, userText) = Describe(entry);
        FormattedText time = Text(timeText, size), user = Text(userText, size);

        // 横に並ばなければ2行にし、それでも入らない小さな画像では、読めるように横幅を広げる
        bool oneLine = time.Width + user.Width + pad * 4 <= w;
        int width = oneLine ? w : Math.Max(w, (int)Math.Ceiling(Math.Max(time.Width, user.Width) + pad * 2));
        int band = (int)Math.Ceiling(pad * 1.2 + time.Height + (oneLine ? 0 : user.Height));
        int top = position == EvidencePosition.Header ? 0 : h, imageTop = position == EvidencePosition.Header ? band : 0;

        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.NearestNeighbor); // 画像の画素を変えない
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, h + band));
            dc.DrawImage(image, new Rect((width - w) / 2, imageTop, w, h));
            dc.DrawRectangle(Back, null, new Rect(0, top, width, band));
            dc.DrawRectangle(Line, null, new Rect(0, position == EvidencePosition.Header ? band - 1 : h, width, 1));
            double y = top + pad * 0.6;
            dc.DrawText(time, new Point(pad, y));
            dc.DrawText(user, oneLine ? new Point(width - pad - user.Width, y) : new Point(pad, y + time.Height));
        }
        var rtb = new RenderTargetBitmap(width, h + band, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        var result = new FormatConvertedBitmap(rtb, PixelFormats.Bgr24, null, 0);
        result.Freeze();
        return result;
    }

    private static FormattedText Text(string text, double size) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Yu Gothic UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), size, Ink, 1)
        { MaxTextWidth = size * 40, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };

    private static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
