using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using Screenshooter.Capture;
using Screenshooter.Editing;
using Screenshooter.Models;
using Screenshooter.Services;

namespace Screenshooter.Tests;

internal static partial class Program
{
    private static int _failed;
    internal static string _temp = "";

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        _temp = Path.Combine(Path.GetTempPath(), "screenshooter-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_temp);
        try
        {
            if (args is ["--readme-shot", var shot])
            {
                ReadmeShot.Save(shot, _temp);
                return 0;
            }
            if (args is ["--guide-shots", var folder])
            {
                GuideShot.Save(folder, _temp);
                return 0;
            }
            if (args is ["--part", "core" or "screen" or "interval"]) _part = args[1];
            else if (args.Length > 0) { Console.WriteLine("使い方が違います: " + string.Join(' ', args)); return 2; }
            Test("無編集の出力は元画像と画素が一致する", UneditedIsIdentical);
            Test("プロジェクト配下に画像フォルダができる", FolderLayout);
            Test("プロジェクト名の検証", ProjectNames);
            Test("プロジェクト名の変更と画像の移動", RenameAndMove);
            Test("図形を保存して読み戻せる", RoundTrip);
            Test("壊れたJSONや新しい版は開かない", RejectsBadDocuments);
            Test("矩形・矢印・テキスト・連番が描かれる", ShapesAreDrawn);
            Test("曲がった矢印", CurvedArrow);
            Test("カラー絵文字", Emoji);
            Test("白黒化の3モード", GrayModes);
            Test("蛍光ペンは文字を隠さず、暗い画面でも見える", Highlights);
            Test("カーソルのある画面全体を撮る", CaptureScreen, true);
            Test("モザイク・ぼかし・塗りつぶしで元の画素が残らない", Redactions);
            Test("縮小してもモザイクの下が透けない", RedactionSurvivesResize);
            Test("トリミングと解除", Crop);
            Test("サイズ変更で図形も拡大縮小する", ResizeScalesShapes);
            Test("連番は削除で振り直し、重ね順では変わらない", StepNumbers);
            Test("Undo / Redo", UndoRedo);
            Test("PNG / JPEG の保存", Export);
            Test("ホットキーの解析", Hotkeys);
            Test("Win+Shift+S を Windows より先に受け取る", WinHotkey, true);
            Test("画像と図形の複製", DuplicateImage);
            Test("画像の貼り付け", PasteImage);
            Test("画像の説明と並び順", DescriptionAndOrder);
            Test("プロジェクトの出力", ExportProject);
            Test("アニメ GIF", Gif);
            Test("撮影情報の帯", Evidence);
            Test("透かし", Watermarks);
            Test("インターバル撮影の重複の判定", ShotDuplicates);
            Test("2枚の画像の比較", Diff);
            Test("インターバル撮影の一時フォルダ", IntervalFolder);
            Test("画像ファイルの読み込み", ImportFiles);
            Test("「送る」への登録", SendTo);
            Test("「プログラムから開く」への登録", OpenWith);
            Test("AI に見せるのは公開したプロジェクトだけ", AgentAccess);
            Test("AI に隠した部分を渡さず、利用者の図形も変えさせない", AgentHidesRedacted);
            Test("AI が指定した位置に図形が描かれる", AgentCoordinates);
            Test("AI が一部分を大きく見る", AgentRegion);
            Test("AI が書く名前と説明", AgentText);
            Test("AI が追加する画像", AgentAddsImages);
            Test("MCP のやり取り（新旧の版）", McpProtocol);
            Test("AI のプロセスとアプリの接続", AgentPipeConnection);
            Test("編集画面の操作と表示", UiTest.Run, true);
            Test("インターバル撮影の通し操作", IntervalTest.Run, true, "interval");
        }
        finally { Directory.Delete(_temp, true); }
        Console.WriteLine(_failed == 0 ? "\nすべて成功" : $"\n{_failed} 件失敗");
        return _failed == 0 ? 0 : 1;
    }

    /// <summary>--part core は画面やキー入力を使わないもの、--part screen は使うもの、--part interval はインターバル撮影の通し操作。別々のプロセスで同時に実行できる。</summary>
    private static string? _part;

    private static void Test(string name, Action body, bool screen = false, string? part = null)
    {
        if (_part != null && _part != (part ?? (screen ? "screen" : "core"))) return;
        try { body(); Console.WriteLine("OK   " + name); }
        catch (Exception ex) { _failed++; Console.WriteLine($"FAIL {name}\n     {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}"); }
    }

    internal static void Check(bool ok, string what) { if (!ok) throw new Exception(what); }

    private static void Throws<T>(Action a) where T : Exception
    {
        try { a(); } catch (T) { return; }
        throw new Exception(typeof(T).Name + " が発生しない");
    }

    // ---- 準備 ----

    /// <summary>隣り合う画素が大きく違う、色付きの画像。</summary>
    internal static BitmapSource Noise(int w = 200, int h = 120)
    {
        var px = new byte[w * h * 4];
        new Random(1).NextBytes(px);
        var b = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, px, w * 4);
        b.Freeze();
        return b;
    }

    private static BitmapSource Solid(Color c, int w = 200, int h = 120)
    {
        var px = new byte[w * h * 4];
        for (int i = 0; i < px.Length; i += 4) { px[i] = c.B; px[i + 1] = c.G; px[i + 2] = c.R; }
        var b = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, px, w * 4);
        b.Freeze();
        return b;
    }

    private static CaptureDocument Doc(BitmapSource b, params ShapeItem[] shapes) =>
        new() { ImageWidth = b.PixelWidth, ImageHeight = b.PixelHeight, Shapes = [.. shapes] };

    private static BitmapSource Render(BitmapSource src, CaptureDocument d) => DocumentRenderer.Render(d, ImageProcessor.BuildBase(src, d));

    private static byte[] Px(BitmapSource b)
    {
        var px = new byte[b.PixelWidth * b.PixelHeight * 4];
        ImageProcessor.ToBgr32(b).CopyPixels(px, b.PixelWidth * 4, 0);
        return px;
    }

    private static Color At(BitmapSource b, int x, int y)
    {
        var px = Px(b);
        int i = (y * b.PixelWidth + x) * 4;
        return Color.FromRgb(px[i + 2], px[i + 1], px[i]);
    }

    private static bool SameRgb(byte[] a, byte[] b)
    {
        for (int i = 0; i < a.Length; i++) if (i % 4 != 3 && a[i] != b[i]) return false;
        return a.Length == b.Length;
    }

    private static bool Near(Color a, Color b, int tol = 3) =>
        Math.Abs(a.R - b.R) <= tol && Math.Abs(a.G - b.G) <= tol && Math.Abs(a.B - b.B) <= tol;

    private static ShapeItem Shape(ShapeKind k, double x1, double y1, double x2, double y2) => new() { Kind = k, X1 = x1, Y1 = y1, X2 = x2, Y2 = y2 };

    private static ProjectStore NewStore() => new(Path.Combine(_temp, Guid.NewGuid().ToString("N")));

    private static readonly Color Red = Color.FromRgb(0xE5, 0x39, 0x35);

    // ---- テスト ----

    private static void UneditedIsIdentical()
    {
        var src = Noise();
        Check(SameRgb(Px(src), Px(Render(src, Doc(src)))), "画素が変化した");
    }

    private static void FolderLayout()
    {
        var store = NewStore();
        var projects = store.LoadProjects();
        Check(projects.Count == 1 && projects[0].Name == "未分類", "既定のプロジェクトがない");
        var p = store.CreateProject("案件A");
        var src = Noise();
        var e = store.CreateCapture(p, src, "ウィンドウ名");
        Check(File.Exists(Path.Combine(store.Root, "案件A", e.Id, "original.png")), "original.png がない");
        Check(File.Exists(Path.Combine(store.Root, "案件A", e.Id, "document.json")), "document.json がない");
        Check(SameRgb(Px(src), Px(ImageFiles.Load(e.OriginalPath))), "保存した元画像が違う");
        Directory.CreateDirectory(Path.Combine(store.Root, "無関係"));
        Check(store.LoadProjects().Count == 2, "無関係なフォルダがプロジェクトになった");
        var list = store.LoadEntries(p);
        Check(list.Count == 1 && list[0].Title == "ウィンドウ名", "一覧に出ない");
    }

    private static void ProjectNames()
    {
        var store = NewStore();
        store.CreateProject("abc");
        foreach (var bad in new[] { "", " ", "a/b", "..", "a.", " a", "CON", "com1.txt", "ABC", new string('x', 81) })
            Check(store.ValidateProjectName(bad) != null, $"「{bad}」が通った");
        Check(store.ValidateProjectName("2026年 資料 v1.2") == null, "正しい名前が拒否された");
        Throws<ArgumentException>(() => store.CreateProject("..\\x"));
    }

    private static void RenameAndMove()
    {
        var store = NewStore();
        var a = store.CreateProject("a");
        var b = store.CreateProject("b");
        var e = store.CreateCapture(a, Noise());
        store.RenameProject(a, "A");
        Check(a.Name == "A" && File.Exists(e.DocumentPath), "大文字への変更に失敗");
        store.RenameProject(a, "新しい名前");
        Check(File.Exists(e.DocumentPath), "名前変更後にパスが追従しない");
        store.MoveEntry(e, b);
        Check(store.LoadEntries(a).Count == 0 && store.LoadEntries(b).Count == 1 && File.Exists(e.OriginalPath), "移動に失敗");
    }

    private static void RoundTrip()
    {
        var store = NewStore();
        var e = store.CreateCapture(store.LoadProjects()[0], Noise());
        var s = new EditorSession(store, e);
        var before = File.ReadAllBytes(e.OriginalPath);
        var text = Shape(ShapeKind.Text, 10, 10, 10, 10);
        text.Text = "日本語\n2行目";
        s.AddShape(text);
        var arrow = Shape(ShapeKind.Arrow, 5, 5, 90, 90);
        arrow.MidPoint = new Point(70, 30);
        s.AddShape(arrow);
        var cursor = Shape(ShapeKind.Cursor, 40, 40, 40, 40);
        (cursor.Cursor, cursor.CursorSize) = (CursorShape.Hand, 48);
        s.AddShape(cursor);
        s.Edit(() => { s.Doc.Gray = GrayMode.ImageOnly; s.Doc.SetCrop(new Rect(10, 10, 100, 50)); s.Doc.SetOutputSize(200, 100); });
        _ = s.BaseImage;
        s.Save();
        Check(!s.Dirty, "保存後も未保存のまま");
        var d = store.LoadDocument(e);
        Check(d.ToJson() == s.Doc.ToJson(), "読み戻した内容が違う");
        Check(d.Shapes[0].Text == "日本語\n2行目", "文字が違う");
        Check((d.Shapes[1].MidPoint - new Point(70, 30)).Length < 0.001, "矢印の曲がりが違う");
        Check(d.Shapes[2] is { Kind: ShapeKind.Cursor, Cursor: CursorShape.Hand, CursorSize: 48 }, "カーソルが違う");
        Check(File.Exists(e.ThumbnailPath), "サムネイルがない");
        Check(before.SequenceEqual(File.ReadAllBytes(e.OriginalPath)), "元画像が変わった");
    }

    private static void RejectsBadDocuments()
    {
        Throws<InvalidDataException>(() => CaptureDocument.FromJson("""{"version":99,"imageWidth":1,"imageHeight":1}"""));
        Throws<InvalidDataException>(() => CaptureDocument.FromJson("""{"version":1,"imageWidth":10,"imageHeight":10,"crop":{"x":5,"y":0,"width":9,"height":5}}"""));
        Throws<System.Text.Json.JsonException>(() => CaptureDocument.FromJson("{"));
    }

    private static void ShapesAreDrawn()
    {
        var src = Solid(Colors.White);
        var r = Render(src, Doc(src, Shape(ShapeKind.Rectangle, 20, 20, 100, 80)));
        Check(Near(At(r, 20, 50), Red) && At(r, 60, 50) == Colors.White, "矩形");
        r = Render(src, Doc(src, Shape(ShapeKind.Arrow, 20, 60, 180, 60)));
        Check(Near(At(r, 60, 60), Red) && Near(At(r, 172, 60), Red), "矢印");
        var t = Shape(ShapeKind.Text, 20, 20, 20, 20);
        t.Text = "テスト";
        Check(!SameRgb(Px(src), Px(Render(src, Doc(src, t)))), "テキスト");
        var n = Shape(ShapeKind.Step, 100, 60, 100, 60);
        n.Number = 1;
        Check(Near(At(Render(src, Doc(src, n)), 84, 60), Red), "連番");
        var red = Solid(Red);
        var c = Shape(ShapeKind.Cursor, 100, 60, 100, 60);
        c.CursorSize = 64;
        r = Render(red, Doc(red, c));
        Check(At(r, 106, 80) == Colors.White && Near(At(r, 96, 60), Red) && Near(At(r, 110, 60), Red), "カーソル");
    }

    private static void CurvedArrow()
    {
        var src = Solid(Colors.White);
        var s = Shape(ShapeKind.Arrow, 20, 90, 180, 90);
        s.StrokeWidth = 6;
        s.MidPoint = new Point(100, 30);
        var r = Render(src, Doc(src, s));
        Check(Near(At(r, 100, 30), Red) && At(r, 100, 90) == Colors.White, "指定した点を通らない");
        // 先端は曲線に沿って右下を向く
        Check(Near(At(r, 175, 84), Red) && At(r, 165, 90) == Colors.White, "先端の向きが違う");
        Check(DocumentRenderer.HitTest(s, new Point(100, 32), 2, true) && !DocumentRenderer.HitTest(s, new Point(100, 90), 2, true), "当たり判定が曲線に沿わない");

        // 端を動かすと、同じ形のまま向きと大きさが変わる
        (s.X1, s.Y1, s.X2, s.Y2) = (50, 10, 50, 90);
        Check((s.MidPoint - new Point(80, 50)).Length < 0.001, "形が保たれない: " + s.MidPoint);
        s.Offset(5, 7);
        Check((s.MidPoint - new Point(85, 57)).Length < 0.001, "移動で形が変わる");

        // 半透明でも、軸と先端の重なりが濃くならない
        s = Shape(ShapeKind.Arrow, 20, 90, 180, 90);
        (s.StrokeWidth, s.Stroke, s.MidPoint) = (6, "#80000000", new Point(100, 30));
        Check(Px(Render(src, Doc(src, s))).Where((_, i) => i % 4 != 3).Min() >= 125, "重なりが濃い");

        // 極端な形でも描ける
        foreach (var (x, y) in new[] { (100.0, 90.5), (5000, 90), (-300, 90), (100, -4000), (180, 90), (20, 90) })
        {
            s.MidPoint = new Point(x, y);
            _ = Render(src, Doc(src, s));
        }
        s = Shape(ShapeKind.Arrow, 50, 50, 50, 50);
        s.MidPoint = new Point(90, 90);
        Check(SameRgb(Px(Render(src, Doc(src, s))), Px(src)), "長さのない矢印");

        if (Environment.GetEnvironmentVariable("SCREENSHOOTER_UI_SHOT") is not { Length: > 0 } dir) return;
        Directory.CreateDirectory(dir);
        var sheet = Doc(Solid(Colors.White, 1000, 560));
        double[] bends = [0, 0.03, 0.15, 0.4, 0.9, -0.3];
        for (int i = 0; i < bends.Length; i++)
        {
            double x = 40 + 160 * i;
            sheet.Shapes.Add(new() { Kind = ShapeKind.Arrow, X1 = x, Y1 = 180, X2 = x + 110, Y2 = 130, StrokeWidth = 4, Bend = bends[i] });
            sheet.Shapes.Add(new() { Kind = ShapeKind.Arrow, X1 = x, Y1 = 350, X2 = x + 110, Y2 = 350, StrokeWidth = 12, Bend = bends[i], Stroke = "#801E88E5" });
            sheet.Shapes.Add(new() { Kind = ShapeKind.Arrow, X1 = x, Y1 = 500, X2 = x + 110, Y2 = 500, StrokeWidth = 6, Bend = bends[i], BendShift = 0.3 });
        }
        ImageFiles.SavePng(Render(Solid(Colors.White, 1000, 560), sheet), Path.Combine(dir, "arrows.png"));
    }

    private static void Emoji()
    {
        var src = Solid(Colors.White, 400, 120);
        ShapeItem Item(string text, string color = "#FF000000") => new() { Kind = ShapeKind.Text, X1 = 20, Y1 = 20, X2 = 20, Y2 = 20, Text = text, FontSize = 48, Stroke = color };
        // 色の付いた画素の数。黒い文字と白い背景なら 0 になる
        int Colored(CaptureDocument d)
        {
            var px = Px(Render(src, d));
            return Enumerable.Range(0, px.Length / 4).Count(i => Math.Max(px[i * 4], Math.Max(px[i * 4 + 1], px[i * 4 + 2])) - Math.Min(px[i * 4], Math.Min(px[i * 4 + 1], px[i * 4 + 2])) > 60);
        }
        foreach (var t in new[] { "😀", "⭐", "✅", "❤️", "⚠️", "👍🏽", "👩‍💻", "👨‍👩‍👧", "1️⃣" })
            Check(Colored(Doc(src, Item(t))) > 100, t + " がカラーにならない");
        foreach (var t in new[] { "日本語 ABC 123 ①→※", "❤\uFE0E", "#*" })
            Check(Colored(Doc(src, Item(t))) == 0, t + " に色が付いた");

        // 前後の文字の色と位置は変わらない
        var before = Px(Render(src, Doc(src, Item("手順", "#FF0000FF"))));
        var after = Px(Render(src, Doc(src, Item("手順😀", "#FF0000FF"))));
        int left = 400;
        for (int i = 0; i < before.Length; i++) if (before[i] != after[i]) left = Math.Min(left, i / 4 % 400);
        Check(left is > 100 and < 400, "絵文字の前の文字が変わった: " + left);

        var gray = Doc(src, Item("😀"));
        gray.Gray = GrayMode.All;
        Check(Colored(gray) == 0, "白黒にならない");

        // 半透明の文字色は、絵文字全体に効く
        int Darkest(string color) => Px(Render(src, Doc(src, Item("😀", color)))).Where((_, i) => i % 4 != 3).Min();
        Check(Darkest("#80000000") >= 120 && Darkest("#FF000000") < 100, "半透明にならない");

        if (Environment.GetEnvironmentVariable("SCREENSHOOTER_UI_SHOT") is not { Length: > 0 } dir) return;
        Directory.CreateDirectory(dir);
        var sheet = Doc(Solid(Color.FromRgb(0xF2, 0xF5, 0xFA), 900, 420));
        sheet.Shapes.Add(new() { Kind = ShapeKind.Text, X1 = 20, Y1 = 20, Text = "完了しました 🎉✨ 確認OK👍", FontSize = 44, Stroke = "#FF1E6FEB" });
        sheet.Shapes.Add(new() { Kind = ShapeKind.Text, X1 = 20, Y1 = 110, Text = "😀😂🥺😭🔥❤️⭐✅❌⚠️1️⃣2️⃣", FontSize = 44, Fill = "#FFFFFFFF" });
        sheet.Shapes.Add(new() { Kind = ShapeKind.Text, X1 = 20, Y1 = 200, Text = "👍🏽 👩‍💻 👨‍👩‍👧 🐱‍👤 🇯🇵 ☀ ☀️ 半角ABC", FontSize = 44 });
        sheet.Shapes.Add(new() { Kind = ShapeKind.Text, X1 = 20, Y1 = 290, Text = "小さい文字でも読める 🚀📌\n2行目 💡 改行しても揃う", FontSize = 22 });
        ImageFiles.SavePng(Render(Solid(Color.FromRgb(0xF2, 0xF5, 0xFA), 900, 420), sheet), Path.Combine(dir, "emoji.png"));
    }

    private static void GrayModes()
    {
        var src = Solid(Color.FromRgb(200, 50, 20));
        var d = Doc(src, Shape(ShapeKind.Rectangle, 20, 20, 100, 80));
        static bool IsGray(Color c) => Math.Abs(c.R - c.G) <= 1 && Math.Abs(c.G - c.B) <= 1;
        Check(!IsGray(At(Render(src, d), 150, 100)), "なし");
        d.Gray = GrayMode.ImageOnly;
        var r = Render(src, d);
        Check(IsGray(At(r, 150, 100)) && Near(At(r, 20, 50), Red), "画像だけ");
        d.Gray = GrayMode.All;
        r = Render(src, d);
        Check(IsGray(At(r, 150, 100)) && IsGray(At(r, 20, 50)), "図形も含む");
    }

    private static void Highlights()
    {
        static ShapeItem Pen(double x1, double x2) => new() { Kind = ShapeKind.Highlight, X1 = x1, Y1 = 20, X2 = x2, Y2 = 80, HighlightColor = "#FFFFEB3B" };
        // 地の色の上に、文字に見立てた縦線を引く
        static BitmapSource Page(Color paper, Color ink)
        {
            var px = Px(Solid(paper));
            for (int y = 0; y < 120; y++) for (int x = 60; x < 64; x++) { int i = (y * 200 + x) * 4; px[i] = ink.B; px[i + 1] = ink.G; px[i + 2] = ink.R; }
            return BitmapSource.Create(200, 120, 96, 96, PixelFormats.Bgr32, null, px, 800);
        }
        static int Light(Color c) => ImageProcessor.Luminance(c.R, c.G, c.B);
        var light = Page(Colors.White, Colors.Black);
        var r = Render(light, Doc(light, Pen(100, 20))); // 右から左へ描いても同じ
        Check(At(r, 62, 50) == Colors.Black && At(r, 40, 50) is { R: 255, G: > 230, B: < 150 }, $"明るい画面: 文字 {At(r, 62, 50)}、地 {At(r, 40, 50)}");
        Check(At(r, 19, 50) == Colors.White && At(r, 100, 50) == Colors.White && At(r, 40, 19) == Colors.White && At(r, 40, 80) == Colors.White, "範囲の外が変わった");
        var night = Color.FromRgb(30, 30, 30);
        var dark = Page(night, Colors.White);
        r = Render(dark, Doc(dark, Pen(20, 100)));
        Check(At(r, 62, 50) == Colors.White && Light(At(r, 40, 50)) is > 90 and < 160, $"暗い画面: 文字 {At(r, 62, 50)}、地 {At(r, 40, 50)}");

        // ほかの図形の下になり、モザイク等で隠したところは隠れたまま
        var line = Shape(ShapeKind.Rectangle, 20, 40, 100, 60);
        var hide = Shape(ShapeKind.Redaction, 50, 20, 80, 80);
        hide.Redaction = RedactionMode.Fill;
        hide.Stroke = "#FFFFFFFF";
        r = Render(light, Doc(light, line, hide, Pen(20, 100)));
        Check(Near(At(r, 30, 40), Red) && At(r, 62, 50) == At(r, 90, 50), "重なりの順が違う");
        var gray = Doc(light, Pen(20, 100));
        gray.Gray = GrayMode.All;
        Check(At(Render(light, gray), 40, 50) is var g && g.R == g.G && g.G == g.B && g.R < 255, "白黒にならないか、見えない");

        // 色を変えると描き直す
        var pen = Pen(20, 100);
        var doc = Doc(light, pen);
        var cache = new BaseImageCache(light);
        var first = cache.Get(doc);
        Check(cache.Get(doc) == first, "同じ内容で作り直した");
        pen.HighlightColor = "#FF43A047";
        Check(cache.Get(doc) != first, "色の変更が反映されない");
    }

    private static void CaptureScreen()
    {
        var shot = CaptureOverlay.RunAsync(Screenshooter.Capture.CaptureMode.Screen, 0, null);
        Check(shot.IsCompletedSuccessfully && shot.Result is { Title: null } r && r.Window == IntPtr.Zero, "選ばせずに撮れない");
        var got = shot.Result!;
        Check(System.Windows.Forms.Screen.AllScreens.Any(s => s.Bounds.X == got.Area.X && s.Bounds.Y == got.Area.Y && s.Bounds.Width == got.Area.Width && s.Bounds.Height == got.Area.Height)
              && got.Image.PixelWidth == got.Area.Width && got.Image.PixelHeight == got.Area.Height, "1つのモニターの全体になっていない");
    }

    private static void Redactions()
    {
        var src = Noise();
        var orig = Px(src);
        foreach (var mode in Enum.GetValues<RedactionMode>())
        {
            var s = Shape(ShapeKind.Redaction, 30.4, 20.6, 90.2, 70.1);
            s.Redaction = mode;
            var px = Px(Render(src, Doc(src, s)));
            int same = 0;
            for (int y = 0; y < 120; y++)
                for (int x = 0; x < 200; x++)
                {
                    int i = (y * 200 + x) * 4;
                    bool eq = px[i] == orig[i] && px[i + 1] == orig[i + 1] && px[i + 2] == orig[i + 2];
                    bool inside = x is >= 30 and < 91 && y is >= 20 and < 71;
                    if (!inside) Check(eq, $"{mode}: 範囲外 ({x},{y}) が変わった");
                    else if (eq) same++;
                }
            Check(same < 5, $"{mode}: 元の画素が {same} 個残っている");
        }
    }

    private static void RedactionSurvivesResize()
    {
        // 白地の中央だけ黒。黒を白で塗りつぶして縮小したとき、黒が少しも混ざらないこと
        var black = Solid(Colors.White);
        var px = Px(black);
        for (int y = 40; y < 80; y++) for (int x = 60; x < 140; x++) { int i = (y * 200 + x) * 4; px[i] = px[i + 1] = px[i + 2] = 0; }
        var src = BitmapSource.Create(200, 120, 96, 96, PixelFormats.Bgr32, null, px, 800);
        var s = Shape(ShapeKind.Redaction, 60, 40, 140, 80);
        s.Redaction = RedactionMode.Fill;
        s.Stroke = "#FFFFFFFF";
        var d = Doc(src, s);
        d.SetOutputSize(77, 41);
        var r = Px(Render(src, d));
        for (int i = 0; i < r.Length; i++) Check(i % 4 == 3 || r[i] >= 254, "塗りつぶしの下が混ざった");
    }

    private static void Crop()
    {
        var src = Noise();
        var d = Doc(src);
        d.SetCrop(new Rect(50, 30, 60, 40));
        var r = Render(src, d);
        Check(r.PixelWidth == 60 && r.PixelHeight == 40, "大きさが違う");
        Check(At(r, 0, 0) == At(src, 50, 30) && At(r, 59, 39) == At(src, 109, 69), "位置がずれた");
        d.SetOutputSize(30, 20);
        d.SetCrop(null);
        Check(d.Crop == null && d.FinalWidth == 100 && d.FinalHeight == 60, "解除で縮小率が維持されない");
        d.SetCrop(new Rect(-50, -50, 5000, 5000));
        Check(d.CropRect == new Int32Rect(0, 0, 200, 120), "画像の外にはみ出した");
    }

    private static void ResizeScalesShapes()
    {
        var src = Solid(Colors.White);
        var d = Doc(src, Shape(ShapeKind.Rectangle, 20, 20, 100, 80));
        d.SetOutputSize(400, 240);
        var r = Render(src, d);
        Check(r.PixelWidth == 400 && Near(At(r, 40, 100), Red) && At(r, 20, 50) == Colors.White, "図形が追従しない");
        Check(!CaptureDocument.IsValidOutputSize(16000, 16000) && !CaptureDocument.IsValidOutputSize(0, 5), "上限が効かない");
    }

    private static void StepNumbers()
    {
        var store = NewStore();
        var s = new EditorSession(store, store.CreateCapture(store.LoadProjects()[0], Noise()));
        for (int i = 1; i <= 4; i++)
        {
            var n = Shape(ShapeKind.Step, i * 10, 10, i * 10, 10);
            n.Number = s.Doc.NextStepNumber();
            s.AddShape(n);
        }
        s.Selected = s.Doc.Shapes[0];
        s.Reorder(true);
        Check(s.Doc.Shapes[^1].Number == 1, "重ね順で番号が変わった");
        s.Selected = s.Doc.Shapes.Single(x => x.Number == 2);
        s.DeleteSelected();
        Check(s.Doc.Shapes.OrderBy(x => x.X1).Select(x => x.Number).SequenceEqual([1, 2, 3]), "振り直しが違う");
        s.Undo();
        Check(s.Doc.Shapes.OrderBy(x => x.X1).Select(x => x.Number).SequenceEqual([1, 2, 3, 4]), "取り消しで戻らない");
    }

    private static void UndoRedo()
    {
        var store = NewStore();
        var s = new EditorSession(store, store.CreateCapture(store.LoadProjects()[0], Noise()));
        var empty = s.Doc.ToJson();
        s.AddShape(Shape(ShapeKind.Rectangle, 1, 1, 50, 50));
        s.Edit(() => s.Selected!.StrokeWidth = 5, "w");
        s.Edit(() => s.Selected!.StrokeWidth = 9, "w");
        s.BeginGesture();
        s.Selected!.Offset(10, 10);
        s.CommitGesture();
        var full = s.Doc.ToJson();
        s.BeginGesture();
        s.Selected!.Offset(99, 99);
        s.CancelGesture();
        Check(s.Doc.ToJson() == full, "ドラッグの取り消し");
        s.Undo(); s.Undo();
        Check(s.Selected?.StrokeWidth == 4, "連続した変更が1回にまとまらない");
        s.Undo();
        Check(s.Doc.ToJson() == empty && !s.CanUndo, "最初まで戻らない");
        s.Redo(); s.Redo(); s.Redo();
        Check(s.Doc.ToJson() == full && !s.CanRedo, "やり直し");
    }

    private static void Export()
    {
        var img = Render(Noise(), Doc(Noise()));
        var png = Path.Combine(_temp, "a.png");
        var jpg = Path.Combine(_temp, "a.jpg");
        ExportService.SaveImage(img, png);
        ExportService.SaveImage(img, jpg);
        Check(SameRgb(Px(img), Px(ImageFiles.Load(png))), "PNG の画素が違う");
        var head = File.ReadAllBytes(jpg);
        Check(head[0] == 0xFF && head[1] == 0xD8, "JPEG ではない");
        Check(ExportService.SafeFileName("a:b/c?") == "a_b_c_" && ExportService.SafeFileName("...") == "capture", "ファイル名");
    }

    private static void DuplicateImage()
    {
        var store = NewStore();
        var e = store.CreateCapture(store.LoadProjects()[0], Noise(), "元");
        var s = new EditorSession(store, e);
        s.AddShape(Shape(ShapeKind.Rectangle, 1, 1, 50, 50));
        s.Save();
        var c = store.DuplicateCapture(e);
        Check(c.Id != e.Id && c.Project == e.Project && c.Title == "元 のコピー", "別の画像として追加されない");
        Check(File.ReadAllBytes(c.OriginalPath).SequenceEqual(File.ReadAllBytes(e.OriginalPath)), "元画像が違う");
        var t = new EditorSession(store, c);
        Check(t.Doc.Shapes.Count == 1, "図形が複製されない");
        t.Edit(() => t.Doc.Shapes.Clear());
        t.Save();
        Check(store.LoadDocument(e).Shapes.Count == 1, "複製の編集が元に影響した");
    }

    private static void PasteImage()
    {
        var store = NewStore();
        var e = store.CreateCapture(store.LoadProjects()[0], Solid(Colors.White));
        var s = new EditorSession(store, e);
        string[] Files() => Directory.GetFiles(e.Folder, "image-*.png");
        var small = Noise(60, 40);
        var expected = Px(small);
        byte[] Part(BitmapSource image, int x, int y) => Px(new CroppedBitmap(image, new Int32Rect(x, y, 60, 40)));

        s.AddImage(small, new Point(100, 60));
        Check(s.Selected is { X1: 70, Y1: 40, X2: 130, Y2: 80 } && Files().Length == 1, "中央に等倍で貼り付かない");
        Check(SameRgb(Part(s.Render(), 70, 40), expected) && At(s.Render(), 69, 60) == Colors.White, "貼り付けた画素が違う");
        s.Undo();
        Check(At(s.Render(), 100, 60) == Colors.White, "元に戻せない");
        s.Redo();
        Check(SameRgb(Part(s.Render(), 70, 40), expected), "やり直せない");

        // モザイク等は、図形の順番に関係なく貼り付けた画像も隠す
        foreach (var mode in Enum.GetValues<RedactionMode>())
        {
            var hide = Shape(ShapeKind.Redaction, 60, 30, 140, 90);
            hide.Redaction = mode;
            s.Edit(() => s.Doc.Shapes.Insert(0, hide));
            var px = Part(s.Render(), 70, 40);
            int same = Enumerable.Range(0, 60 * 40).Count(i => px[i * 4] == expected[i * 4] && px[i * 4 + 1] == expected[i * 4 + 1] && px[i * 4 + 2] == expected[i * 4 + 2]);
            Check(same < 5, $"{mode}: 貼り付けた画像の画素が {same} 個残っている");
            s.Undo();
        }
        s.Edit(() => s.Doc.Gray = GrayMode.ImageOnly);
        var gray = At(s.Render(), 80, 50);
        Check(gray.R == gray.G && gray.G == gray.B, "白黒にならない");
        s.Undo();

        s.Save();
        var copy = store.DuplicateCapture(e);
        Check(SameRgb(Part(new EditorSession(store, e).Render(), 70, 40), expected), "読み戻せない");
        Check(SameRgb(Part(new EditorSession(store, copy).Render(), 70, 40), expected), "画像の複製に含まれない");

        // 削除しても元に戻せる間は残し、次に開いたときに片付ける
        s.Selected = s.Doc.Shapes.Single();
        s.DeleteSelected();
        s.Save();
        Check(Files().Length == 1, "元に戻せるうちにファイルが消えた");
        _ = new EditorSession(store, e);
        Check(Files().Length == 0 && Directory.GetFiles(copy.Folder, "image-*.png").Length == 1, "不要なファイルが残るか、複製のファイルまで消えた");

        s.AddImage(Noise(2000, 300), new Point(100, 60));
        Check(s.Selected is { X1: 20, X2: 180, Y1: 48, Y2: 72 }, "大きい画像が収まらない");
        Check(store.LoadPastedImage(e, @"..\original.png") == null && store.LoadPastedImage(e, "original.png") == null, "ほかのファイルを読めてしまう");

        // クリップボードの形式。透明な部分は下が透ける
        var clear = BitmapSource.Create(2, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 0, 0, 255, 255, 0, 0, 0, 0 }, 8);
        var png = new MemoryStream();
        var enc = new PngBitmapEncoder { Frames = { BitmapFrame.Create(clear) } };
        enc.Save(png);
        var data = new DataObject();
        data.SetData("PNG", png, false);
        var t = new EditorSession(store, copy);
        t.AddImage(ExportService.ImageFrom(data)!, new Point(21, 20.5));
        Check(At(t.Render(), 20, 20) == Colors.Red && At(t.Render(), 21, 20) == Colors.White, "透明な部分が正しくない");
        data = new DataObject();
        data.SetImage(small);
        Check(SameRgb(Px(ExportService.ImageFrom(data)!), expected), "通常のビットマップを読めない");
        Check(ExportService.ImageFrom(new DataObject("文字")) == null, "文字を画像として読んだ");
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    internal static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

    /// <summary>実際にキーを送る。後ろに置いた監視役に届かなければ、Windows にも渡っていない。</summary>
    private static void WinHotkey()
    {
        Hotkey.TryParse("Win+Shift+S", out var hotkey);
        int fired = 0, leaked = 0;
        // 後から付けたフックほど先に呼ばれる。漏れた場合もここで止め、Snipping Tool は開かせない
        using var probe = new KeyboardHook(h => { if (h != hotkey) return false; Interlocked.Increment(ref leaked); return true; });
        Check(probe.IsActive, "フックを設定できない");
        using var service = new HotkeyService();

        void Press()
        {
            byte[] keys = [0x5B, 0xA0, 0x53];
            foreach (var k in keys) keybd_event(k, 0, 0, UIntPtr.Zero);
            keybd_event(0x53, 0, 0, UIntPtr.Zero); // 押しっぱなしの繰り返し
            foreach (var k in keys.Reverse()) keybd_event(k, 0, 2, UIntPtr.Zero);
            var until = DateTime.UtcNow.AddMilliseconds(500);
            while (DateTime.UtcNow < until) { UiTest.Pump(); Thread.Sleep(10); }
        }

        Check(service.Register(1, hotkey, () => fired++), "登録できない");
        Press();
        Check(fired == 1, $"{fired} 回動いた（1回のはず）");
        Check(leaked == 0, "Windows 側にもキーが渡った");
        service.Clear();
        Press();
        Check(fired == 1 && leaked == 1, "解除後も横取りしている");
    }

    private static void Hotkeys()
    {
        foreach (var t in new[] { "PrintScreen", "Ctrl+PrintScreen", "Ctrl+Shift+1", "Alt+F9", "Win+Shift+S", "Ctrl+Alt+S" })
            Check(Hotkey.TryParse(t, out var h) && h.ToString() == t, t);
        Check(Hotkey.TryParse("Win+Shift+S", out var win) && win.IsUsable && win.NeedsHook, "Win+Shift+S が使えない");
        Check(Hotkey.TryParse("Win+L", out var l) && !l.IsUsable, "Win+L が使えてしまう");
        Check(Hotkey.TryParse("A", out var a) && !a.IsUsable, "文字だけのキーが使えてしまう");
        Check(!Hotkey.TryParse("Ctrl+", out _) && !Hotkey.TryParse("", out _), "不正な文字列");
        Check(new Hotkey(ModifierKeys.None, Key.Snapshot).IsUsable, "PrintScreen");
    }
}
