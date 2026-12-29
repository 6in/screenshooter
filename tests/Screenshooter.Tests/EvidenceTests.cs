using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Screenshooter.Models;
using Screenshooter.Services;

namespace Screenshooter.Tests;

/// <summary>日時とユーザー名の帯と、透かし。</summary>
internal static partial class Program
{
    private static void Watermarks()
    {
        var dir = Environment.GetEnvironmentVariable("SCREENSHOOTER_UI_SHOT");
        static double Changed(BitmapSource a, BitmapSource b)
        {
            byte[] x = Px(a), y = Px(b);
            int n = 0;
            for (int i = 0; i < x.Length; i += 4) if (Math.Abs(x[i] - y[i]) + Math.Abs(x[i + 1] - y[i + 1]) + Math.Abs(x[i + 2] - y[i + 2]) > 6) n++;
            return n / (x.Length / 4.0);
        }
        const string gray = "#FF808080";
        foreach (var (w, h) in new[] { (40, 30), (400, 200), (1920, 1080), (900, 6000), (3000, 300) })
            foreach (var text in new[] { "社外秘", "Internal Use Only", new string("長"[0], Watermark.MaxLength) })
                foreach (var paper in new[] { Colors.White, Color.FromRgb(0x20, 0x22, 0x28) })
                {
                    var image = Solid(paper, w, h);
                    var r = Watermark.Add(image, text, gray, WatermarkStrength.Normal);
                    Check(r.PixelWidth == w && r.PixelHeight == h, "大きさが変わった");
                    double all = Changed(image, r);
                    Check(all is > 0.01 and < 0.35, $"文字の量が違う: {w}x{h} {text} {all:0.000}");
                    // どの4分の1を切り取っても、文字が残る
                    if (Math.Min(w, h) < 200 || text.Length > 20) continue;
                    foreach (var (x, y) in new[] { (0, 0), (w / 2, 0), (0, h / 2), (w / 2, h / 2) })
                    {
                        var part = new Int32Rect(x, y, w / 2, h / 2);
                        Check(Changed(new CroppedBitmap(image, part), new CroppedBitmap(r, part)) > 0.01, $"文字のない部分がある: {w}x{h} {text} ({x},{y})");
                    }
                }

        // 濃さと色。文字のない画素は変わらない
        var white = Solid(Colors.White, 600, 400);
        int last = 256;
        foreach (var strength in Enum.GetValues<WatermarkStrength>())
        {
            int dark = Px(Watermark.Add(white, "社外秘", gray, strength)).Where((_, i) => i % 4 != 3).Min();
            Check(dark < last - 10 && dark > 150, $"濃さが違う: {strength} {dark}");
            last = dark;
        }
        var red = Px(Watermark.Add(white, "社外秘", "#FFE53935", WatermarkStrength.Strong));
        Check(Enumerable.Range(0, red.Length / 4).All(i => red[i * 4 + 2] >= red[i * 4]) && red.Where((_, i) => i % 4 == 0).Min() < 190, "色が違う");
        var noise = Noise(600, 400);
        Check(Changed(noise, Watermark.Add(noise, "社外秘", gray, WatermarkStrength.Strong)) is > 0.01 and < 0.35, "文字のないところの画素が変わった");
        Check(ReferenceEquals(Watermark.Add(noise, "  ", gray, WatermarkStrength.Strong), noise), "文言がないのに画像が変わる");
        if (dir is { Length: > 0 }) ImageFiles.SavePng(Watermark.Add(Solid(Colors.White, 1920, 1080), "社外秘", gray, WatermarkStrength.Normal), Path.Combine(Directory.CreateDirectory(dir).FullName, "watermark.png"));
    }

    private static void Evidence()
    {
        var user = ProjectStore.CurrentUser;
        try
        {
            // 撮影者は撮った人、複製では複製した人と日時。出力する人が変わっても変わらない
            ProjectStore.CurrentUser = () => "撮影 花子";
            var store = NewStore();
            var p = store.LoadProjects()[0];
            var shot = store.CreateCapture(p, Noise(), "a");
            ProjectStore.CurrentUser = () => "複製 次郎";
            var copy = store.DuplicateCapture(shot);
            ProjectStore.CurrentUser = () => "出力 三郎";
            string Time(CaptureEntry e) => e.CreatedAt.ToString("yyyy/MM/dd HH:mm:ss");
            foreach (var e in store.LoadEntries(p).Concat([shot, copy]))
            {
                var expected = e.Id == shot.Id ? ("撮影日時: " + Time(shot), "撮影者: 撮影 花子") : ("複製日時: " + Time(copy), "複製者: 複製 次郎");
                Check(EvidenceBand.Describe(e) == expected, "帯の内容が違う: " + EvidenceBand.Describe(e));
            }
            // 記録のない以前の画像
            var doc = store.LoadDocument(shot);
            doc.Author = null;
            store.SaveDocument(shot, doc);
            var old = store.LoadEntries(p).Single(e => e.Id == shot.Id);
            Check(EvidenceBand.Describe(old) == ("作成日時: " + Time(shot), "出力者: 出力 三郎"), "以前の画像の帯が違う");

            // 画像は1画素も変えず、帯は外側に付く。小さい画像では横幅を広げる
            var dir = Environment.GetEnvironmentVariable("SCREENSHOOTER_UI_SHOT");
            var longName = new CaptureEntry(p, "x", "", DateTime.Now) { Author = new string('名', 200) };
            foreach (var (w, h) in new[] { (40, 30), (400, 200), (960, 540), (2560, 400) })
                foreach (var entry in new[] { copy, longName })
                    foreach (var at in new[] { EvidencePosition.Header, EvidencePosition.Footer })
                    {
                        var image = Noise(w, h);
                        var r = EvidenceBand.Add(image, entry, at);
                        int band = r.PixelHeight - h, x = (r.PixelWidth - w) / 2;
                        Check(band is > 20 and < 150 && r.PixelWidth >= w && (w < 960 || r.PixelWidth == w), $"帯の大きさが違う: {w}x{h} → {r.PixelWidth}x{r.PixelHeight}");
                        var part = new CroppedBitmap(r, new Int32Rect(x, at == EvidencePosition.Header ? band : 0, w, h));
                        Check(SameRgb(Px(part), Px(image)), $"画像の画素が変わった: {w}x{h} {at}");
                        var strip = Px(new CroppedBitmap(r, new Int32Rect(0, at == EvidencePosition.Header ? 0 : h, r.PixelWidth, band)));
                        Check(strip.Where((_, i) => i % 4 != 3).Min() < 80, "帯に文字がない");
                        if (dir is { Length: > 0 } && w < 2000 && at == EvidencePosition.Footer)
                        {
                            Directory.CreateDirectory(dir);
                            ImageFiles.SavePng(r, Path.Combine(dir, $"band-{w}-{(entry == copy ? "copy" : "long")}.png"));
                        }
                    }
            var same = Noise();
            Check(ReferenceEquals(EvidenceBand.Add(same, copy, EvidencePosition.None), same), "なしで画像が変わる");
        }
        finally { ProjectStore.CurrentUser = user; }
    }
}
