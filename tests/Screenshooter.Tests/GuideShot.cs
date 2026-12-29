using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Screenshooter.Capture;
using Screenshooter.Editing;
using Screenshooter.Models;
using Screenshooter.Services;
using Screenshooter.Views;

namespace Screenshooter.Tests;

/// <summary>docs/guide.md 用の画像を作る。画面は架空のもので、実際の画面は写さない。</summary>
internal static class GuideShot
{
    private const string Blue = "#FF1E6FEB", White = "#FFFFFFFF";
    private static string _folder = "";

    public static void Save(string folder, string temp)
    {
        _folder = folder;
        Directory.CreateDirectory(folder);
        Environment.SetEnvironmentVariable("SCREENSHOOTER_SETTINGS_DIR", Path.Combine(temp, "settings"));
        ProjectStore.CurrentUser = () => "sample";
        SendToShortcut.Folder = temp; // 本物の登録の有無が写らないようにする
        OpenWithEntry.Root = @"Software\Screenshooter-Tests-None";
        var root = Path.Combine(temp, "data");
        var store = new ProjectStore(root);
        store.LoadProjects();
        store.CreateProject("不具合報告");
        var project = store.CreateProject("操作マニュアル");

        var customer = ReadmeShot.Sample("お客様情報", "お名前", "見本 太郎", "メール", "taro@example.com", "電話番号", "090-0000-0000");
        var order = ReadmeShot.Sample("注文一覧", "注文番号", "A-0001", "商品", "コーヒー豆 200g", "数量", "2");
        ReadmeShot.Add(store, project, "図形", customer, d =>
        {
            d.Shapes.Add(new() { Kind = ShapeKind.Rectangle, X1 = 366, Y1 = 124, X2 = 874, Y2 = 192, StrokeWidth = 5 });
            d.Shapes.Add(new() { Kind = ShapeKind.Ellipse, X1 = 352, Y1 = 378, X2 = 548, Y2 = 458, StrokeWidth = 5, Stroke = Blue });
            d.Shapes.Add(new() { Kind = ShapeKind.Step, X1 = 236, Y1 = 158, Number = 1, FontSize = 26 });
            d.Shapes.Add(new() { Kind = ShapeKind.Step, X1 = 326, Y1 = 418, Number = 2, FontSize = 26, Stroke = Blue });
            d.Shapes.Add(new() { Kind = ShapeKind.Text, X1 = 580, Y1 = 398, X2 = 580, Y2 = 398, Text = "最後に保存を押す", FontSize = 28, Stroke = Blue, Fill = White });
        });
        ReadmeShot.Add(store, project, "矢印", customer, d =>
        {
            d.Shapes.Add(new() { Kind = ShapeKind.Arrow, X1 = 700, Y1 = 500, X2 = 530, Y2 = 432, StrokeWidth = 7, Stroke = Blue });
            var a = new ShapeItem { Kind = ShapeKind.Arrow, X1 = 300, Y1 = 170, X2 = 366, Y2 = 418, StrokeWidth = 7 };
            a.MidPoint = new Point(250, 320);
            d.Shapes.Add(a);
        });
        ReadmeShot.Add(store, project, "カーソル", customer, d =>
        {
            d.Shapes.Add(new() { Kind = ShapeKind.Cursor, X1 = 600, Y1 = 146, Cursor = CursorShape.Text, CursorSize = 52 });
            d.Shapes.Add(new() { Kind = ShapeKind.Cursor, X1 = 90, Y1 = 186, Cursor = CursorShape.Arrow, CursorSize = 52 });
            d.Shapes.Add(new() { Kind = ShapeKind.Cursor, X1 = 470, Y1 = 422, Cursor = CursorShape.Hand, CursorSize = 72 });
        });
        ReadmeShot.Add(store, project, "トリミング", order, _ => { });
        ReadmeShot.Add(store, project, "貼り付け", order, _ => { });
        ReadmeShot.Add(store, project, "絵文字", customer, d =>
        {
            d.Shapes.Add(new() { Kind = ShapeKind.Text, X1 = 560, Y1 = 78, X2 = 560, Y2 = 78, Text = "ここを確認 👀", FontSize = 28, Fill = White });
            d.Shapes.Add(new() { Kind = ShapeKind.Text, X1 = 690, Y1 = 220, X2 = 690, Y2 = 220, Text = "⚠️ 要確認", FontSize = 26, Fill = White });
            d.Shapes.Add(new() { Kind = ShapeKind.Text, X1 = 540, Y1 = 396, X2 = 540, Y2 = 396, Text = "保存できたら完了 🎉👍", FontSize = 28, Stroke = Blue, Fill = White });
        });
        var steps = store.CreateProject("お客様の登録手順");
        ReadmeShot.Add(store, steps, "お名前を入力", customer, d =>
        {
            d.Description = "お客様情報の画面を開き、お名前を入力します。";
            d.Shapes.Add(new() { Kind = ShapeKind.Rectangle, X1 = 366, Y1 = 124, X2 = 874, Y2 = 192, StrokeWidth = 5 });
            d.Shapes.Add(new() { Kind = ShapeKind.Step, X1 = 236, Y1 = 158, Number = 1, FontSize = 26 });
        });
        ReadmeShot.Add(store, steps, "連絡先を入力", customer, d =>
        {
            d.Description = "メールと電話番号を入力します。\n- メールは確認の連絡に使います\n- 電話番号は省略できます";
            d.Shapes.Add(new() { Kind = ShapeKind.Rectangle, X1 = 366, Y1 = 204, X2 = 874, Y2 = 352, StrokeWidth = 5 });
            d.Shapes.Add(new() { Kind = ShapeKind.Step, X1 = 236, Y1 = 278, Number = 2, FontSize = 26 });
        });
        ReadmeShot.Add(store, steps, "保存する", customer, d =>
        {
            d.Description = "最後に保存を押すと、登録が完了します。";
            d.Shapes.Add(new() { Kind = ShapeKind.Ellipse, X1 = 352, Y1 = 378, X2 = 548, Y2 = 458, StrokeWidth = 5 });
            d.Shapes.Add(new() { Kind = ShapeKind.Step, X1 = 326, Y1 = 418, Number = 3, FontSize = 26 });
            d.Shapes.Add(new() { Kind = ShapeKind.Cursor, X1 = 470, Y1 = 422, Cursor = CursorShape.Hand, CursorSize = 60 });
        });
        var forAi = store.CreateProject("注文の確認手順");
        ReadmeShot.Add(store, forAi, "注文一覧", order, _ => { });
        store.SaveProject(forAi);
        steps.Data.ActiveTab = steps.Data.OpenTabs[1];
        store.SaveProject(steps);
        project.Data.ActiveTab = project.Data.OpenTabs[0];
        store.SaveProject(project);

        _ = new Application { ThemeMode = ThemeMode.Light, ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var options = new AppSettings { RootFolder = root, LastProject = project.Name, RegionHotkey = "Ctrl+Alt+Shift+F23", WindowHotkey = "Ctrl+Alt+Shift+F24", ScreenHotkey = "Ctrl+Alt+Shift+F20" };
        var w = new MainWindow(options)
        {
            Width = 1240, Height = 760, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false,
        };
        try
        {
            w.Show();
            UiTest.Pump();
            var view = (EditorView)w.FindName("Editor");
            var tabs = (ListBox)w.FindName("Tabs");
            var area = (FrameworkElement)w.FindName("EditorArea");
            EditorSession Open(int tab, string tool)
            {
                tabs.SelectedIndex = tab;
                UiTest.Pump();
                ((RadioButton)w.FindName("Tool" + tool)).IsChecked = true;
                UiTest.Pump();
                return view.Session!;
            }

            var s = Open(0, "Select");
            s.Selected = s.Doc.Shapes[0];
            UiTest.Pump();
            SavePart(w, area, "shapes");
            SavePart(w, (FrameworkElement)VisualTreeHelper.GetChild((Grid)w.Content, 0), "projects");

            s = Open(1, "Select");
            s.Selected = s.Doc.Shapes[1];
            UiTest.Pump();
            SavePart(w, area, "arrow");

            s = Open(2, "Cursor");
            s.Selected = s.Doc.Shapes[2];
            UiTest.Pump();
            SavePart(w, area, "cursor");

            Open(3, "Crop");
            view.Canvas.PointerDown(view.Canvas.ToView(new Point(196, 68)));
            view.Canvas.PointerMove(view.Canvas.ToView(new Point(890, 460)));
            UiTest.Pump();
            SavePart(w, area, "crop");
            view.Canvas.AbortGesture();

            s = Open(4, "Select");
            s.AddImage(Message(), new Point(640, 330));
            UiTest.Pump();
            SavePart(w, area, "paste");

            s = Open(5, "Select");
            s.Selected = s.Doc.Shapes[2];
            UiTest.Pump();
            SavePart(w, area, "emoji");

            // 利用者のクリップボードには書かず、表示だけを出す
            s.Selected = null;
            w.WriteClipboard = _ => Task.CompletedTask;
            UiTest.Descendants<Button>(w).Single(b => b.ToolTip is string t && t.Contains("(Ctrl+C)")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            UiTest.WaitFor(() => false, 400);
            SavePart(w, area, "toast");

            var settings = new AppSettings { RootFolder = @"C:\Users\sample\Screenshooter" };
            foreach (var (tab, name) in new[] { (0, "settings"), (1, "settings-save"), (2, "settings-watermark"), (3, "settings-ai") })
            {
                var d = new SettingsDialog(w, settings);
                d.Tabs.SelectedIndex = tab;
                SaveDialog(d, name);
            }
            SaveDialog(new ResizeDialog(w, s.Doc), "resize");

            // インターバル撮影: 入力が進む画面と、変化のなかった画面
            var session = IntervalSession.Create(steps.Name, null);
            var frames = new[] { ("", ""), ("見本 太郎", ""), ("見本 太郎", ""), ("見本 太郎", "taro@example.com"), ("見本 太郎", "taro@example.com") }
                .Select(x => ReadmeShot.Sample("お客様情報", "お名前", x.Item1, "メール", x.Item2, "電話番号", "")).ToList();
            for (int i = 0; i < frames.Count; i++) session.Add(frames[i], new DateTime(2026, 1, 15, 10, 30, 3 + i * 3), false, null);
            var review = new IntervalReviewDialog(w, session, store.LoadProjects(), project, settings, null, new ReviewActions(_ => null, store.CreateProject, (_, _, _) => throw new NotSupportedException())) { ShowActivated = false };
            review.Show();
            UiTest.WaitFor(() => review.Analysis.IsCompleted && review.Items.Count == frames.Count, 10000);
            review.List.SelectedIndex = 3;
            UiTest.WaitFor(() => false, 500);
            SaveDialog(review, "interval");
            session.Delete();

            var entries = ProjectStore.InOrder(steps, store.LoadEntries(steps));
            foreach (var entry in entries)
            {
                var opened = new EditorSession(store, entry);
                _ = opened.BaseImage; // 読み込んでおくと、サムネイルも作られる
                opened.Save();
            }
            BitmapSource Render(CaptureEntry entry) => new EditorSession(store, entry).Render();
            SaveDialog(new ExportDialog(w, steps, entries, settings, Render) { Folder = @"C:\Users\sample\Documents", Slideshow = true, Gif = true }, "export");

            // 出力の見本。GIF はそのまま、HTML は Edge で表示した画面を載せる。指定があればフォルダごと残す
            var output = ProjectExporter.ExportAsync(new ExportRequest(steps.Name, steps.Name, entries, temp, true, true, true, true), Render);
            UiTest.WaitFor(() => output.IsCompleted, 20000);
            File.Copy(Path.Combine(output.Result, "animation.gif"), Path.Combine(folder, "animation.gif"), true);
            SavePage(Path.Combine(output.Result, "index.html"), 1000, 960, temp, "export-html");
            SavePage(Path.Combine(output.Result, "slideshow.html"), 1000, 760, temp, "export-slideshow");
            if (Environment.GetEnvironmentVariable("SCREENSHOOTER_SAMPLE_OUTPUT") is { Length: > 0 } sample) Directory.Move(output.Result, sample);

            var projects = (ListBox)w.FindName("ProjectList");
            projects.SelectedItem = projects.Items.Cast<Project>().Single(x => x.Name == steps.Name);
            ((ComboBox)w.FindName("OrderBox")).SelectedIndex = 1;
            UiTest.WaitFor(() => ((Border)w.FindName("Toast")).Opacity == 0, 4000);
            SavePart(w, (FrameworkElement)w.Content, "description");
            SavePlayback(w);
            var dragged = new DataObject(DataFormats.FileDrop, new[] { "sample.png" });
            UiTest.Drag(view, DragDrop.PreviewDragOverEvent, dragged);
            UiTest.Pump();
            SavePart(w, (FrameworkElement)w.Content, "drop");
            UiTest.Drag(view, DragDrop.PreviewDragLeaveEvent, dragged);
            SaveProjectMenu(w);

            // AI の操作: 本物の処理を通して書き込む
            options.AllowAgents = true;
            var target = projects.Items.Cast<Project>().Single(x => x.Name == forAi.Name);
            target.OpenToAi = true;
            projects.SelectedItem = target;
            UiTest.Pump();
            var image = view.Session!.Entry.Id;
            System.Text.Json.Nodes.JsonObject Ai(string tool, string more = "") => Program.Info(w.CallAgentTool(tool,
                System.Text.Json.Nodes.JsonNode.Parse($"{{\"project\":\"{target.Name}\",\"image\":\"{image}\"{more}}}")!.AsObject()));
            Ai("set_image_text", ",\"title\":\"注文の内容を確かめる\",\"description\":\"注文番号と数量が合っているかを確かめ、保存を押します。\"");
            Ai("add_shapes", $$"""
                ,"view":"{{Ai("get_image")["view"]}}","shapes":[
                  {"type":"rectangle","x":366,"y":124,"width":508,"height":68,"strokeWidth":5},
                  {"type":"rectangle","x":366,"y":284,"width":508,"height":68,"strokeWidth":5},
                  {"type":"step","x":236,"y":158,"size":26},
                  {"type":"step","x":236,"y":318,"size":26},
                  {"type":"arrow","x1":690,"y1":480,"x2":530,"y2":424,"strokeWidth":7},
                  {"type":"text","x":640,"y":488,"text":"合っていたら保存","size":28}]
                """);
            UiTest.WaitFor(() => false, 400);
            UiTest.WaitFor(() => ((Border)w.FindName("Toast")).Opacity == 0, 4000); // お知らせが説明の欄に重なるため
            SavePart(w, (FrameworkElement)w.Content, "ai");

            // 2枚の比較: 入力の前と後
            ((Button)w.FindName("CloseAllButton")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            var pair = Directory.CreateDirectory(Path.Combine(temp, "pair")).FullName;
            ImageFiles.SavePng(ReadmeShot.Sample("お客様情報", "お名前", "見本 太郎", "メール", "", "電話番号", "090-0000-0000"), Path.Combine(pair, "変更前.png"));
            ImageFiles.SavePng(ReadmeShot.Sample("お客様情報", "お名前", "見本 太郎", "メール", "taro@example.com", "電話番号", ""), Path.Combine(pair, "変更後.png"));
            w.ReceiveFiles([Path.Combine(pair, "変更前.png")]);
            UiTest.WaitFor(() => tabs.Items.Count == 1, 5000);
            w.ReceiveFiles([Path.Combine(pair, "変更後.png")]);
            UiTest.WaitFor(() => tabs.Items.Count == 2, 5000);
            tabs.SelectedIndex = 0;
            w.CompareWithNext();
            UiTest.WaitFor(() => false, 400);
            UiTest.WaitFor(() => ((Border)w.FindName("Toast")).Opacity == 0, 4000);
            SavePart(w, area, "compare");
        }
        finally
        {
            w.DisposeServices();
            w.Hide();
        }

        // 同じ画像を、設定だけ変えて並べる
        var part = new Int32Rect(196, 120, 694, 230);
        SaveSet("redaction", part, customer, Enum.GetValues<RedactionMode>().Select(m => (m switch { RedactionMode.Mosaic => "モザイク", RedactionMode.Blur => "ぼかし", _ => "塗りつぶし" }, (Action<CaptureDocument>)(d =>
        {
            foreach (double y in new[] { 218.0, 298 })
                d.Shapes.Add(new() { Kind = ShapeKind.Redaction, Redaction = m, X1 = 388, Y1 = y, X2 = 640, Y2 = y + 40, Strength = 12, Stroke = "#FF24405F" });
        }))));
        SaveSet("gray", new Int32Rect(196, 60, 694, 400), customer, Enum.GetValues<GrayMode>().Select(m => (m switch { GrayMode.None => "なし", GrayMode.ImageOnly => "画像だけ", _ => "図形も含む" }, (Action<CaptureDocument>)(d =>
        {
            d.Gray = m;
            d.Shapes.Add(new() { Kind = ShapeKind.Rectangle, X1 = 360, Y1 = 378, X2 = 540, Y2 = 456, StrokeWidth = 7 });
        }))));

        // 蛍光ペン: 明るい画面と暗い画面
        var pages = ImageProcessor.ToBgr32(Draw(900, 220, dc =>
        {
            dc.DrawRectangle(B("#F3F5F8"), null, new Rect(0, 0, 900, 220));
            for (int i = 0; i < 2; i++)
            {
                dc.DrawRectangle(B(i == 0 ? "#FFFFFF" : "#1E1E1E"), new Pen(B("#9AA5B3"), 1), new Rect(i * 450 + 10, 10, 430, 200));
                string[] lines = i == 0 ? ["受付時間は 10:00～17:00 です。", "土曜と日曜は休みです。", "お急ぎの方は電話でご連絡ください。"] : ["ビルドを開始しました…", "エラー: ファイルが見つかりません", "1 個のエラーで終了しました"];
                for (int n = 0; n < 3; n++) Text(dc, lines[n], i * 450 + 36, 36 + n * 54, 21, i == 0 ? "#222222" : "#E6E6E6");
            }
        }));
        var marked = new CaptureDocument { ImageWidth = 900, ImageHeight = 220 };
        marked.Shapes.Add(new() { Kind = ShapeKind.Highlight, X1 = 142, Y1 = 34, X2 = 318, Y2 = 68 });
        marked.Shapes.Add(new() { Kind = ShapeKind.Highlight, X1 = 480, Y1 = 88, X2 = 742, Y2 = 122 });
        Write(DocumentRenderer.Render(marked, ImageProcessor.BuildBase(pages, marked)), "highlight");

        // 撮影情報の帯
        var evidence = new CaptureEntry(project, "x", "", new DateTime(2026, 12, 28, 15, 30, 12)) { Author = "sample" };
        Write(EvidenceBand.Add(customer, evidence, EvidencePosition.Footer), "evidence");
        Write(Watermark.Add(customer, "社外秘", "#FF808080", WatermarkStrength.Normal), "watermark");

        SaveCapture();
    }

    // ---- キャプチャ ----

    private static void SaveCapture()
    {
        var app = ReadmeShot.Sample("お客様情報", "お名前", "見本 太郎", "メール", "taro@example.com", "電話番号", "090-0000-0000");
        var appBounds = new Int32Rect(90, 70, 960, 592);
        var memoBounds = new Int32Rect(890, 572, 340, 130);
        var screen = new Int32Rect(0, 0, 1280, 760);
        BitmapSource Desktop(bool menu) => Draw(screen.Width, screen.Height, dc =>
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x7F, 0xA8, 0xC9), Color.FromRgb(0xD5, 0xE3, 0xEA), 60), null, new Rect(0, 0, 1280, 760));
            DrawWindow(dc, appBounds, "見本ストア");
            dc.DrawImage(app, new Rect(appBounds.X, appBounds.Y + 32, 960, 560));
            if (!menu) DrawWindow(dc, memoBounds, "メモ");
            if (!menu) Text(dc, "・登録画面の説明を書く\n・画像を3枚用意する", memoBounds.X + 18, memoBounds.Y + 50, 17, "#333333");
            dc.DrawRectangle(B("#E9EEF4"), null, new Rect(0, 720, 1280, 40));
            if (!menu) return;
            dc.DrawRoundedRectangle(B("#FFFFFF"), new Pen(B("#B8C0CC"), 1), new Rect(225, 176, 190, 150), 6, 6);
            dc.DrawRectangle(B("#DCE9FB"), null, new Rect(230, 222, 180, 42));
            string[] items = ["お客様の一覧", "お客様の登録", "グループ"];
            for (int i = 0; i < items.Length; i++) Text(dc, items[i], 244, 188 + i * 44, 16, "#1F2D3D");
        });
        BitmapSource Overlay(CaptureMode mode, int x, int y, Int32Rect selection)
        {
            var snap = new ScreenSnapshot
            {
                Bounds = screen, Image = Desktop(false), Monitors = [screen],
                Windows = [new WindowInfo(1, "メモ", memoBounds), new WindowInfo(2, "見本ストア", appBounds)],
            };
            var overlay = new CaptureOverlay(snap, mode, 0) { Cursor = new NativeMethods.POINT { X = x, Y = y }, Selection = selection };
            if (mode == CaptureMode.Region) overlay._dragStart = new NativeMethods.POINT { X = selection.X, Y = selection.Y };
            var surface = new OverlaySurface(overlay, screen);
            VisualTreeHelper.SetRootDpi(surface, new DpiScale(1, 1));
            Arrange(surface, screen.Width, screen.Height);
            var rtb = new RenderTargetBitmap(screen.Width, screen.Height, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(surface);
            return rtb;
        }
        Write(Overlay(CaptureMode.Region, 960, 545, new Int32Rect(286, 168, 675, 378)), "capture-region");
        Write(Overlay(CaptureMode.Window, 760, 180, appBounds), "capture-window");

        // タイマー: 範囲の枠と残り秒数は、アプリと同じ見た目を画面の絵に重ねる
        var count = new CountdownWindow(TimeSpan.FromSeconds(3));
        var number = (FrameworkElement)count.Content;
        count.Content = null;
        Arrange(number, 170, 124);
        Write(Draw(screen.Width, screen.Height, dc =>
        {
            dc.DrawImage(Desktop(true), new Rect(0, 0, screen.Width, screen.Height));
            dc.DrawRectangle(null, new Pen(B("#FF5722"), 3), new Rect(88.5, 100.5, 500, 300));
            dc.DrawRectangle(new VisualBrush(number), null, new Rect(1280 - 170 - 24, 720 - 124 - 24, 170, 124));
            CursorArt.Draw(dc, CursorShape.Hand, new Point(372, 246), 32);
        }), "timer");
        count.Close();
    }

    private static void DrawWindow(DrawingContext dc, Int32Rect r, string title)
    {
        dc.DrawRectangle(B("#30000000"), null, new Rect(r.X + 4, r.Y + 6, r.Width, r.Height));
        dc.DrawRectangle(B("#FFFFFF"), new Pen(B("#9AA5B3"), 1), new Rect(r.X, r.Y, r.Width, r.Height));
        Text(dc, title, r.X + 12, r.Y + 6, 14, "#333333");
        Text(dc, "✕", r.X + r.Width - 26, r.Y + 6, 14, "#333333");
    }

    /// <summary>貼り付ける、架空の完了メッセージ。</summary>
    private static BitmapSource Message()
    {
        var b = Draw(360, 170, dc =>
        {
            DrawWindow(dc, new Int32Rect(0, 0, 360, 170), "見本ストア");
            Text(dc, "注文を保存しました。", 30, 62, 20, "#1F2D3D");
            dc.DrawRoundedRectangle(B("#2F7D5B"), null, new Rect(236, 116, 96, 36), 5, 5);
            Text(dc, "OK", 271, 122, 16, "#FFFFFF");
        });
        var image = ImageProcessor.ToBgr32(b);
        image.Freeze();
        return image;
    }

    // ---- 描画と保存 ----

    private static Brush B(string color) => (Brush)new BrushConverter().ConvertFromString(color)!;

    private static void Text(DrawingContext dc, string text, double x, double y, double size, string color) =>
        dc.DrawText(new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Yu Gothic UI"), size, B(color), 1), new Point(x, y));

    private static BitmapSource Draw(int width, int height, Action<DrawingContext> draw)
    {
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen()) draw(dc);
        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();
        return rtb;
    }

    private static void Arrange(FrameworkElement e, double width, double height)
    {
        e.Measure(new Size(width, height));
        e.Arrange(new Rect(0, 0, width, height));
        e.UpdateLayout();
    }

    private static void Write(BitmapSource image, string name) =>
        ImageFiles.SavePng(new FormatConvertedBitmap(image, PixelFormats.Bgr24, null, 0), Path.Combine(_folder, name + ".png"));

    /// <summary>ウィンドウの一部を切り出して保存する。</summary>
    private static void SavePart(Window w, FrameworkElement part, string name)
    {
        const double scale = 1.25;
        var content = (FrameworkElement)w.Content;
        var r = part.TransformToAncestor(content).TransformBounds(new Rect(part.RenderSize));
        var all = ReadmeShot.Capture(content, scale);
        int x = Math.Max(0, (int)(r.X * scale)), y = Math.Max(0, (int)(r.Y * scale));
        Write(new CroppedBitmap(all, new Int32Rect(x, y, Math.Min(all.PixelWidth - x, (int)(r.Width * scale)), Math.Min(all.PixelHeight - y, (int)(r.Height * scale)))), name);
    }

    /// <summary>「再生」のメニューを開いたところ。メニューは別のウィンドウなので、ボタンの下に重ねて描く。</summary>
    private static void SavePlayback(MainWindow w)
    {
        var play = (Button)w.FindName("PlayButton");
        SaveMenu(w, play, play.ContextMenu, new Rect(((FrameworkElement)w.FindName("Tabs")).TranslatePoint(new Point(), (UIElement)w.Content).X - 6, 0, 10000, 10000), "playback");
    }

    /// <summary>選択中のプロジェクトの「…」を押したところ。</summary>
    private static void SaveProjectMenu(MainWindow w)
    {
        var projects = (ListBox)w.FindName("ProjectList");
        var button = UiTest.Descendants<Button>(projects.ItemContainerGenerator.ContainerFromItem(projects.SelectedItem)).Single();
        SaveMenu(w, button, projects.ContextMenu, new Rect(0, 0, 620, 400), "project-menu");
    }

    /// <summary>ボタンを押してメニューを出し、画面に重ねた絵にして、一部を切り出す。</summary>
    private static void SaveMenu(MainWindow w, Button button, ContextMenu shown, Rect part, string name)
    {
        const double scale = 1.25;
        button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        UiTest.WaitFor(() => false, 500); // 開く動きが終わるのを待つ
        var popup = (FrameworkElement)PresentationSource.FromVisual(shown).RootVisual;
        var menu = new RenderTargetBitmap((int)(popup.ActualWidth * scale), (int)(popup.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        menu.Render(popup);
        shown.IsOpen = false;
        UiTest.Pump();

        var content = (FrameworkElement)w.Content;
        var all = ReadmeShot.Capture(content, scale);
        var at = button.TranslatePoint(new Point(0, button.ActualHeight), content);
        var image = Draw(all.PixelWidth, all.PixelHeight, dc =>
        {
            dc.DrawImage(all, new Rect(0, 0, all.PixelWidth, all.PixelHeight));
            dc.DrawImage(menu, new Rect(at.X * scale, at.Y * scale, menu.PixelWidth, menu.PixelHeight));
        });
        int left = (int)(part.X * scale), top = (int)(part.Y * scale);
        Write(new CroppedBitmap(image, new Int32Rect(left, top, Math.Min((int)(part.Width * scale), all.PixelWidth - left), Math.Min((int)(part.Height * scale), all.PixelHeight - top))), name);
    }

    private static void SaveDialog(Window d, string name)
    {
        d.ShowActivated = false;
        d.Show();
        UiTest.Pump();
        var content = (FrameworkElement)d.Content;
        const double scale = 1.25;
        double width = content.ActualWidth + content.Margin.Left + content.Margin.Right, height = content.ActualHeight + content.Margin.Top + content.Margin.Bottom;
        var image = new RenderTargetBitmap((int)(width * scale), (int)(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        image.Render(content);
        Write(Draw(image.PixelWidth, image.PixelHeight, dc =>
        {
            var all = new Rect(0, 0, image.PixelWidth, image.PixelHeight);
            dc.DrawRectangle(B("#F7F8FA"), new Pen(B("#C9D0D9"), 2), all);
            dc.DrawImage(image, all);
        }), name);
        d.Close();
    }

    /// <summary>HTML を、画面を出さない Edge で表示して保存する。利用者のブラウザーとは別の設定で動かす。</summary>
    private static void SavePage(string file, int width, int height, string temp, string name)
    {
        var edge = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\Edge\Application\msedge.exe");
        if (!File.Exists(edge)) { Console.WriteLine($"Edge がないため {name} は撮り直していません"); return; }
        var shot = Path.Combine(temp, name + ".png");
        using var p = System.Diagnostics.Process.Start(edge,
        [
            "--headless=new", "--disable-gpu", "--no-first-run", "--hide-scrollbars", "--user-data-dir=" + Path.Combine(temp, "edge-" + name),
            $"--window-size={width},{height}", "--virtual-time-budget=2500", "--screenshot=" + shot, new Uri(file).AbsoluteUri,
        ]);
        if (!p.WaitForExit(30000)) { p.Kill(true); throw new TimeoutException("Edge が終わらない"); }
        Write(ImageFiles.Load(shot), name);
    }

    private static void SaveSet(string name, Int32Rect part, BitmapSource source, IEnumerable<(string Title, Action<CaptureDocument> Edit)> items)
    {
        var list = items.ToList();
        const int width = 420, gap = 16, top = 34;
        int height = width * part.Height / part.Width;
        Write(Draw(list.Count * (width + gap) - gap, height + top, dc =>
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 2000, 1000));
            for (int i = 0; i < list.Count; i++)
            {
                var d = new CaptureDocument { ImageWidth = source.PixelWidth, ImageHeight = source.PixelHeight };
                list[i].Edit(d);
                d.SetCrop(new Rect(part.X, part.Y, part.Width, part.Height));
                double x = i * (width + gap);
                Text(dc, list[i].Title, x + 2, 4, 18, "#1F2D3D");
                dc.DrawImage(DocumentRenderer.Render(d, ImageProcessor.BuildBase(source, d)), new Rect(x, top, width, height));
                dc.DrawRectangle(null, new Pen(B("#C9D0D9"), 1), new Rect(x + 0.5, top + 0.5, width - 1, height - 1));
            }
        }), name);
    }
}
