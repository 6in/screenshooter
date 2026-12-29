using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Screenshooter.Editing;
using Screenshooter.Models;
using Screenshooter.Services;
using Screenshooter.Views;

namespace Screenshooter.Tests;

/// <summary>README 用のスクリーンショットを撮る。写っている内容はすべて架空のもの。</summary>
internal static class ReadmeShot
{
    public static void Save(string path, string temp)
    {
        Environment.SetEnvironmentVariable("SCREENSHOOTER_SETTINGS_DIR", Path.Combine(temp, "settings"));
        ProjectStore.CurrentUser = () => "sample";
        var root = Path.Combine(temp, "data");
        var store = new ProjectStore(root);
        store.LoadProjects(); // 「未分類」を作る
        store.CreateProject("不具合報告");
        var project = store.CreateProject("操作マニュアル");

        Add(store, project, "注文一覧", Sample("注文一覧", "注文番号", "A-0001", "商品", "コーヒー豆 200g", "数量", "2"), d => d.Gray = GrayMode.ImageOnly);
        Add(store, project, "お客様情報の登録", Sample("お客様情報", "お名前", "見本 太郎", "メール", "taro@example.com", "電話番号", "090-0000-0000"), d =>
        {
            d.Shapes.Add(new() { Kind = ShapeKind.Redaction, X1 = 388, Y1 = 218, X2 = 640, Y2 = 258, Strength = 12 });
            d.Shapes.Add(new() { Kind = ShapeKind.Redaction, X1 = 388, Y1 = 298, X2 = 640, Y2 = 338, Strength = 12 });
            d.Shapes.Add(new() { Kind = ShapeKind.Rectangle, X1 = 366, Y1 = 384, X2 = 534, Y2 = 452, StrokeWidth = 5 });
            d.Shapes.Add(new() { Kind = ShapeKind.Arrow, X1 = 690, Y1 = 470, X2 = 546, Y2 = 422, StrokeWidth = 7 });
            d.Shapes.Add(new() { Kind = ShapeKind.Text, X1 = 640, Y1 = 478, X2 = 640, Y2 = 478, Text = "入力したら保存", FontSize = 30, Fill = "#FFFFFFFF" });
            d.Shapes.Add(new() { Kind = ShapeKind.Step, X1 = 236, Y1 = 158, Number = 1, FontSize = 26, Stroke = "#FF1E6FEB" });
            d.Shapes.Add(new() { Kind = ShapeKind.Step, X1 = 236, Y1 = 238, Number = 2, FontSize = 26, Stroke = "#FF1E6FEB" });
            d.Shapes.Add(new() { Kind = ShapeKind.Step, X1 = 236, Y1 = 318, Number = 3, FontSize = 26, Stroke = "#FF1E6FEB" });
            d.Shapes.Add(new() { Kind = ShapeKind.Cursor, X1 = 492, Y1 = 420, Cursor = CursorShape.Hand, CursorSize = 44 });
        });
        project.Data.ActiveTab = project.Data.OpenTabs[^1];
        store.SaveProject(project);

        _ = new Application { ThemeMode = ThemeMode.Light, ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var w = new MainWindow(new AppSettings { RootFolder = root, LastProject = project.Name, RegionHotkey = "Ctrl+Alt+Shift+F23", WindowHotkey = "Ctrl+Alt+Shift+F24", ScreenHotkey = "Ctrl+Alt+Shift+F20" })
        {
            Width = 1300, Height = 800, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false,
        };
        try
        {
            w.Show();
            UiTest.Pump();
            var session = ((EditorView)w.FindName("Editor")).Session!;
            session.Selected = session.Doc.Shapes.Find(s => s.Kind == ShapeKind.Rectangle);
            UiTest.Pump();

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            ImageFiles.SavePng(Capture((FrameworkElement)w.Content, 1.5), path);
        }
        finally
        {
            w.DisposeServices();
            w.Hide();
        }
    }

    internal static BitmapSource Capture(FrameworkElement content, double scale)
    {
        var rtb = new RenderTargetBitmap((int)(content.ActualWidth * scale), (int)(content.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        rtb.Render(content);
        return rtb;
    }

    internal static void Add(ProjectStore store, Project project, string title, BitmapSource image, Action<CaptureDocument> edit)
    {
        var s = new EditorSession(store, store.CreateCapture(project, image, title));
        s.Edit(() => edit(s.Doc));
        _ = s.BaseImage;
        s.Save();
        project.Data.OpenTabs.Add(s.Entry.Id);
    }

    /// <summary>入力欄が3つ並ぶ、架空の管理画面。</summary>
    internal static BitmapSource Sample(string heading, params string[] fields)
    {
        static Brush B(string c) => (Brush)new BrushConverter().ConvertFromString(c)!;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            void Text(string t, double x, double y, double size, string color, bool bold = false) =>
                dc.DrawText(new FormattedText(t, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface(new FontFamily("Yu Gothic UI"), FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal), size, B(color), 1), new Point(x, y));

            dc.DrawRectangle(B("#F2F5FA"), null, new Rect(0, 0, 960, 560));
            dc.DrawRectangle(B("#24405F"), null, new Rect(0, 0, 960, 56));
            Text("見本ストア 管理画面", 22, 13, 21, "#FFFFFF", true);
            dc.DrawRectangle(B("#FFFFFF"), null, new Rect(0, 56, 180, 504));
            string[] menu = ["ホーム", "注文", "お客様", "商品", "設定"];
            for (int i = 0; i < menu.Length; i++) Text(menu[i], 28, 82 + i * 46, 17, "#44546A");
            Text(heading, 212, 80, 25, "#1F2D3D", true);
            for (int i = 0; i < 3; i++)
            {
                double y = 140 + i * 80;
                Text(fields[i * 2], 268, y + 7, 17, "#44546A");
                dc.DrawRoundedRectangle(B("#FFFFFF"), new Pen(B("#C3CCD8"), 1), new Rect(380, y - 2, 480, 40), 5, 5);
                Text(fields[i * 2 + 1], 394, y + 5, 18, "#1F2D3D");
            }
            dc.DrawRoundedRectangle(B("#2F7D5B"), null, new Rect(380, 396, 140, 44), 6, 6);
            Text("保存", 431, 405, 18, "#FFFFFF", true);
        }
        var rtb = new RenderTargetBitmap(960, 560, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        var image = ImageProcessor.ToBgr32(rtb);
        image.Freeze();
        return image;
    }
}
