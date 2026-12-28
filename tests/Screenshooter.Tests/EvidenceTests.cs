using System.Windows;
using System.Windows.Media.Imaging;
using Screenshooter.Models;
using Screenshooter.Services;

namespace Screenshooter.Tests;

/// <summary>日時とユーザー名の帯。</summary>
internal static partial class Program
{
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
