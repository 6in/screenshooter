using System.Windows.Media;
using System.Windows.Media.Imaging;
using Screenshooter.Editing;
using Screenshooter.Models;
using Screenshooter.Services;

namespace Screenshooter.Tests;

/// <summary>画像の説明と並び順、プロジェクトの出力。</summary>
internal static partial class Program
{
    private static void DescriptionAndOrder()
    {
        var store = NewStore();
        var p = store.LoadProjects()[0];
        for (int i = 0; i < 4; i++)
        {
            var e = store.CreateCapture(p, Noise(), "画像" + i);
            var d = store.LoadDocument(e);
            d.CreatedAt = new DateTime(2026, 1, 1).AddMinutes(i);
            store.SaveDocument(e, d);
        }
        string Titles(IEnumerable<CaptureEntry> x) => string.Concat(x.Select(e => e.Title[^1]));
        var list = store.LoadEntries(p);
        Check(Titles(list) == "3210" && Titles(ProjectStore.InOrder(p, list)) == "0123", "最初の並びが違う");
        p.Data.Order = [list[1].Id, "消えた画像", list[3].Id, list[1].Id];
        store.SaveProject(p);
        p = store.LoadProjects()[0];
        Check(Titles(ProjectStore.InOrder(p, store.LoadEntries(p))) == "2013", "決めた順、続いて撮った順にならない");

        // 以前の版の project.json や document.json も読める
        File.WriteAllText(Path.Combine(p.Folder, "project.json"), "{\"openTabs\":[],\"order\":null}");
        Check(store.LoadProjects()[0].Data is { Order.Count: 0, OutputExcluded.Count: 0 }, "以前の project.json を読めない");
        Check(!File.ReadAllText(list[0].DocumentPath).Contains("description") && list[0].Description == "", "説明がないときの保存内容が変わった");

        var s = new EditorSession(store, list[0]);
        s.AddShape(Shape(ShapeKind.Rectangle, 1, 1, 50, 50));
        s.Describe("一行目\r\n二行目");
        s.Undo();
        s.Save();
        Check(s.Doc.Shapes.Count == 0 && store.LoadEntries(p)[0].Description == "一行目\r\n二行目", "図形の取り消しで説明が消えた");
        Check(store.DuplicateCapture(list[0]).Description == "一行目\r\n二行目", "説明が複製されない");
    }

    private static void ExportProject()
    {
        var store = NewStore();
        var p = store.LoadProjects()[0];
        var target = Path.Combine(_temp, "出力");
        Directory.CreateDirectory(target);
        CaptureEntry Entry(string title, string text) { var e = store.CreateCapture(p, Noise(), title); e.Description = text; return e; }
        var parent = new string('.', 2) + "/";
        CaptureEntry[] entries =
        [
            Entry("お客様 登録 (1/2) #1 100%", "<script>alert(1)</script> & \"引用\"\r\n二行目\r\n\r\n- 項目_1_\r\n# 見出しではない\r\nhttps://example.com/a_b?x=1&y=2 を参照"),
            Entry("<b>*太字*</b> [x](y)", ""),
            Entry("...", ""),
            Entry(parent + parent + "外へ", ""),
            Entry(string.Concat(Enumerable.Repeat("👨‍👩‍👧", 40)), ""),
        ];
        var image = Noise(80, 50);
        string Run(ExportRequest r, Func<CaptureEntry, BitmapSource>? render = null, CancellationToken cancel = default) =>
            ProjectExporter.ExportAsync(r, render ?? (_ => image), null, cancel).GetAwaiter().GetResult();
        ExportRequest Request(bool html = false, bool markdown = false, bool slideshow = false, bool gif = false) =>
            new("未分類", "手順 <1>", entries, target, html, markdown, slideshow, gif, 1.5);
        static List<string> Files(string folder) =>
            [.. Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(folder, f).Replace('\\', '/')).Order(StringComparer.Ordinal)];

        var folder = Run(Request(true, true, true, true));
        Check(Path.GetDirectoryName(folder) == target && Path.GetFileName(folder).StartsWith("未分類_"), "出力先が違う: " + folder);
        var files = Files(folder);
        var images = files.Where(f => f.StartsWith("images/")).ToList();
        Check(files.Except(images).SequenceEqual(["README.md", "animation.gif", "index.html", "slideshow.html"]), "ファイルが違う: " + string.Join(", ", files));
        Check(images.Count == 5 && images.All(f => !f.Any(c => " #%()[]<>&".Contains(c))) && images[0].StartsWith("images/01_お客様_登録"), "画像の名前: " + string.Join(", ", images));
        Check(SameRgb(Px(image), Px(ImageFiles.Load(Path.Combine(folder, images[0])))), "出力した画素が違う");

        string Read(string name) => File.ReadAllText(Path.Combine(folder, name));
        string html = Read("index.html"), md = Read("README.md"), show = Read("slideshow.html");
        foreach (var f in images) Check(html.Contains($"src=\"{f}\"") && show.Contains($"src=\"{f}\"") && md.Contains($"]({f})"), "リンクがない: " + f);
        foreach (var page in new[] { html, show })
        {
            Check(!page.Contains("<script>alert") && !page.Contains("<b>*") && page.Contains("&lt;script&gt;") && page.Contains("<title>手順 &lt;1&gt;</title>"), "HTML の文字が無害になっていない");
            Check(page.Contains("二行目\n\n- 項目") && !page.Contains('\r'), "HTML の改行");
        }
        Check(show.Contains(", 1500)"), "切り替えの時間が違う");
        Check(md.Contains("\\<script\\>") && md.Contains("\n- 項目\\_1\\_") && md.Contains("\n\\# 見出しではない") && md.Contains("https://example.com/a_b?x=1&y=2 を参照"), "Markdown の文字: " + md);
        Check(md.Contains("## 2. \\<b\\>\\*太字\\*\\</b\\> \\[x\\](y)"), "Markdown の見出し: " + md);

        // 毎回新しいフォルダに出力し、前の出力には触れない
        var second = Run(Request(html: true));
        Check(second != folder && Files(second).Count == 6 && Files(folder).SequenceEqual(files), "2回目の出力");
        Check(Files(Run(Request())) is { Count: 5 } only && only.All(f => !f.Contains('/')), "画像だけの出力");

        // 失敗や中止では何も残さない
        Throws<IOException>(() => Run(Request(true), e => e == entries[2] ? throw new InvalidDataException("壊れている") : image));
        using var cancel = new CancellationTokenSource();
        int count = 0;
        Throws<OperationCanceledException>(() => Run(Request(true), _ => { if (++count == 2) cancel.Cancel(); return image; }, cancel.Token));
        Check(count == 2 && Directory.GetFileSystemEntries(target).Length == 3, "作りかけが残った");
        Check(ProjectExporter.ImageName(7, 120, "a") == "007_a.png", "番号の桁数");
    }

    private static void Gif()
    {
        // 読む側は WPF の復号器。大きさ・枚数・色・表示時間・繰り返しを確かめる
        (byte[] Bytes, GifBitmapDecoder Decoder) Make(double seconds, params BitmapSource[] frames)
        {
            var s = new MemoryStream();
            AnimatedGif.Write(s, [.. frames.Select(f => (f.PixelWidth, f.PixelHeight))], i => frames[i], seconds);
            s.Position = 0;
            return (s.ToArray(), new GifBitmapDecoder(s, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad));
        }
        var (bytes, gif) = Make(1.5, Solid(Colors.Red), Solid(Colors.Blue, 100, 60), Noise(200, 120));
        Check(gif.Frames.Count == 3 && gif.Frames.All(f => f is { PixelWidth: 200, PixelHeight: 120 }), "枚数か大きさが違う");
        Check(Near(At(gif.Frames[0], 5, 5), Colors.Red, 8), "1枚目の色が違う");
        Check(Near(At(gif.Frames[1], 100, 60), Colors.Blue, 8) && Near(At(gif.Frames[1], 5, 5), Colors.White, 8), "小さい画像が中央にない");
        Check(gif.Frames.All(f => f.Metadata is BitmapMetadata m && m.GetQuery("/grctlext/Delay") is ushort and 150), "表示時間が違う");
        Check(System.Text.Encoding.ASCII.GetString(bytes).Contains("NETSCAPE2.0"), "繰り返さない");

        // 圧縮の桁上がりと作り直しの境目: 長さを1画素ずつ変えても、最後まで同じ画素に戻る
        var random = new Random(3);
        for (int n = 1; n < 700; n += n is > 240 and < 270 or > 500 and < 530 ? 1 : 13)
        {
            var px = new byte[n * 4];
            for (int i = 0; i < n; i++) px[i * 4] = px[i * 4 + 1] = px[i * 4 + 2] = random.Next(2) == 0 ? (byte)0 : (byte)255;
            Same(BitmapSource.Create(n, 1, 96, 96, PixelFormats.Bgr32, null, px, n * 4));
        }
        var large = new byte[300 * 300 * 4];
        for (int i = 0; i < large.Length; i += 4) large[i] = large[i + 1] = large[i + 2] = random.Next(2) == 0 ? (byte)0 : (byte)255;
        Same(BitmapSource.Create(300, 300, 96, 96, PixelFormats.Bgr32, null, large, 1200));
        void Same(BitmapSource source)
        {
            source.Freeze();
            byte[] a = Px(source), b = Px(Make(1, source).Decoder.Frames[0]);
            for (int i = 0; i < a.Length; i++) if (i % 4 != 3 && Math.Abs(a[i] - b[i]) > 8) throw new Exception($"{source.PixelWidth}x{source.PixelHeight} の {i / 4} 画素目が違う");
        }

        // 色数が多くても、単色の面はそのままの色で残る。写真のような部分も平均の色は変わらない
        var mixed = Px(Noise(200, 120));
        for (int y = 0; y < 60; y++) for (int x = 0; x < 200; x++) (mixed[(y * 200 + x) * 4], mixed[(y * 200 + x) * 4 + 1], mixed[(y * 200 + x) * 4 + 2]) = (0xF9, 0xF5, 0xF1);
        var reduced = Px(Make(1, BitmapSource.Create(200, 120, 96, 96, PixelFormats.Bgr32, null, mixed, 800)).Decoder.Frames[0]);
        Check(SameRgb(mixed[..(800 * 60)], reduced[..(800 * 60)]), "単色の面がざらつく");
        for (int k = 0; k < 3; k++)
        {
            double Mean(byte[] p) => Enumerable.Range(200 * 60, 200 * 60).Average(i => p[i * 4 + k]);
            Check(Math.Abs(Mean(mixed) - Mean(reduced)) < 4, $"平均の色がずれた: {Mean(mixed)} → {Mean(reduced)}");
        }

        var big = Make(1, Solid(Colors.Lime, 2560, 1000), Solid(Colors.Red, 1280, 500)).Decoder;
        Check(big.Frames[0] is { PixelWidth: 1280, PixelHeight: 500 } && Near(At(big.Frames[1], 640, 250), Colors.Red, 8) && Near(At(big.Frames[1], 200, 250), Colors.White, 8), "大きい画像が同じ率で縮まない");
    }
}
