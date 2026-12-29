using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Screenshooter.Capture;
using Screenshooter.Editing;
using Screenshooter.Models;
using Screenshooter.Services;
using Screenshooter.Views;

namespace Screenshooter.Tests;

/// <summary>編集画面を画面の外に開き、実際の部品を操作する。SCREENSHOOTER_UI_SHOT に保存先を指定すると画面を画像で残す。</summary>
internal static class UiTest
{
    private static void Check(bool ok, string what) => Program.Check(ok, what);

    public static void Run()
    {
        Environment.SetEnvironmentVariable("SCREENSHOOTER_SETTINGS_DIR", Path.Combine(Program._temp, "ui-settings"));
        SendToShortcut.Folder = Directory.CreateDirectory(Path.Combine(Program._temp, "ui-sendto")).FullName; // 本物の「送る」に触れない
        OpenWithEntry.Root = @"Software\Screenshooter-Tests-" + Guid.NewGuid().ToString("N");
        var root = Path.Combine(Program._temp, "ui-data");
        var store = new ProjectStore(root);
        var project = store.LoadProjects()[0];
        var entry = store.CreateCapture(project, Program.Noise(600, 400), "テスト画像");
        project.Data.OpenTabs.Add(entry.Id);
        store.SaveProject(project);

        // App を使うと本物の起動処理が走り、実際の保存先に触れてしまう
        StartApplication();
        // 起動中のアプリとぶつからないキーにする
        var settings = new AppSettings { RootFolder = root, RegionHotkey = "Ctrl+Alt+Shift+F23", WindowHotkey = "Ctrl+Alt+Shift+F24", ScreenHotkey = "Ctrl+Alt+Shift+F20" };
        var w = new MainWindow(settings)
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false,
        };
        try
        {
            w.Show();
            Pump();
            var view = (EditorView)w.FindName("Editor");
            var canvas = view.Canvas;
            var session = view.Session ?? throw new Exception("前回のタブが復元されない");
            Point P(double x, double y) => canvas.ToView(new Point(x, y));
            void Drag(Point a, Point b) { canvas.PointerDown(a); canvas.PointerMove(b); canvas.PointerUp(); Pump(); }
            void Pick(string tool) { ((RadioButton)w.FindName("Tool" + tool)).IsChecked = true; Pump(); }
            var outside = new Point(5, 5);

            foreach (var tool in Descendants<RadioButton>(w))
                Check(Descendants<System.Windows.Shapes.Path>(tool).Any(p => p.Data is { } d && !d.IsEmpty()), tool.Name + " のアイコンがない");

            Pick("Rectangle");
            Drag(P(50, 50), P(250, 200));
            Check(session.Doc.Shapes.Count == 1 && Math.Abs(session.Doc.Shapes[0].X2 - 250) < 1, "矩形を描けない");
            Shot(w, "selected");

            foreach (var tool in new[] { "Select", "Rectangle", "Arrow", "Highlight", "Text", "Step", "Cursor", "Redaction", "Crop" })
            {
                session.Selected = session.Doc.Shapes[0];
                Pick(tool);
                canvas.PointerDown(outside); canvas.PointerUp(); Pump();
                Check(canvas.Tool == Tool.Select && session.Selected == null, tool + ": 画像外クリックで選択に戻らない");
                Check(session.Doc.Shapes.Count == 1 && session.Doc.Crop == null, tool + ": 画像外クリックで内容が変わった");
            }

            // 蛍光ペン: 色は線の色と別に覚え、太さは出さない
            Pick("Highlight");
            var color = (ColorButton)w.FindName("StrokeButton");
            Check(color.SelectedColor == settings.Style.HighlightColor && color.IsVisible && !((UIElement)w.FindName("PropWidth")).IsVisible, "蛍光ペンの設定が違う");
            Drag(P(60, 220), P(260, 250));
            Check(session.Selected is { Kind: ShapeKind.Highlight } pen && Math.Abs(pen.X2 - 260) < 1, "蛍光ペンを描けない");
            Shot(w, "highlight");
            Pick("Select");
            canvas.PointerDown(P(150, 235)); canvas.PointerUp(); Pump();
            Check(session.Selected?.Kind == ShapeKind.Highlight, "蛍光ペンを選べない");
            session.Undo();
            Pick("Rectangle");
            Check(session.Doc.Shapes.Count == 1 && color.SelectedColor == settings.Style.Stroke, "線の色に戻らない");

            Pick("Redaction");
            Drag(outside, P(40, 40));
            Check(session.Doc.Shapes.Count == 2 && canvas.Tool == Tool.Redaction, "画像外から始めたドラッグで描けない");
            Pick("Arrow");
            Drag(P(400, 300), P(280, 220));
            // 中央をドラッグすると曲がり、まっすぐに近づけると直線に戻る
            var arrow = session.Selected!;
            Drag(P(340, 260), P(300, 320));
            Check(session.Doc.Shapes.Count == 3 && (arrow.MidPoint - new Point(300, 320)).Length < 1, "矢印を曲げられない: " + arrow.MidPoint);
            Shot(w, "curved");
            Drag(P(280, 220), P(460, 200));
            Check(arrow.IsCurved && Math.Abs(arrow.X2 - 460) < 1, "曲げた矢印の端を動かせない");
            session.Undo();
            arrow = session.Selected!;
            Drag(P(300, 320), P(341, 261));
            Check(!arrow.IsCurved, "直線に戻らない");
            session.Undo();
            Check(session.Selected!.IsCurved, "曲げる操作を元に戻せない");
            Pick("Step");
            canvas.PointerDown(P(450, 100)); canvas.PointerUp(); Pump();
            Check(session.Doc.Shapes.Count == 4, "矢印か連番を描けない");

            var button = Descendants<Button>(w).Single(b => b.ToolTip is string t && t.Contains("Ctrl+Shift+D"));
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Pump();
            Check(view.Session != session && view.Session!.Doc.Shapes.Count == 4, "複製が新しいタブで開かない");
            Check(store.LoadEntries(project).Count == 2, "複製がプロジェクトに追加されない");
            Shot(w, "duplicated");
            var copied = view.Session!;
            ComboBox kinds = (ComboBox)w.FindName("CursorBox");
            Slider size = (Slider)w.FindName("CursorSizeSlider");
            Pick("Cursor");
            kinds.SelectedIndex = (int)CursorShape.Hand;
            size.Value = 48;
            canvas.PointerDown(P(120, 250)); canvas.PointerUp(); Pump();
            canvas.PointerDown(P(300, 330)); canvas.PointerUp(); Pump();
            var cursors = copied.Doc.Shapes.Where(s => s.Kind == ShapeKind.Cursor).ToList();
            Check(cursors.Count == 2 && Math.Abs(cursors[0].X1 - 120) < 1 && Math.Abs(cursors[1].Y1 - 330) < 1, "カーソルを2つ置けない");
            kinds.SelectedIndex = (int)CursorShape.Move;
            size.Value = 96;
            Check(cursors[0] is { Cursor: CursorShape.Hand, CursorSize: 48 } && cursors[1] is { Cursor: CursorShape.Move, CursorSize: 96 }, "選択中のカーソルだけが変わらない");
            Pick("Select");
            Drag(P(122, 262), P(152, 272));
            Check(copied.Selected == cursors[0] && Math.Abs(cursors[0].X1 - 150) < 1 && kinds.SelectedIndex == (int)CursorShape.Hand, "カーソルを選んで動かせない");
            Shot(w, "cursor-tool");
            // 貼り付け: 見えている範囲の中央に置き、角のドラッグでは縦横比を保つ
            var paste = (Button)w.FindName("PasteButton");
            int count = copied.Doc.Shapes.Count;
            w.ReadClipboard = () => Task.FromResult<BitmapSource?>(null);
            paste.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check(copied.Doc.Shapes.Count == count && ((TextBlock)w.FindName("Status")).Text.Contains("画像がありません"), "画像がないときの案内が出ない");
            var toast = (Border)w.FindName("Toast");
            string ToastText() => ((TextBlock)w.FindName("ToastText")).Text;
            WaitFor(() => toast.Opacity > 0.95, 1000);
            Check(toast.Opacity > 0.95 && ToastText().Contains("画像がありません"), "貼り付けられないことがトーストに出ない");
            Shot(w, "toast-failed");
            var copyButton = Descendants<Button>(w).Single(b => b.ToolTip is string t && t.Contains("(Ctrl+C)"));
            BitmapSource? copiedImage = null;
            w.WriteClipboard = image => { copiedImage = image; return Task.CompletedTask; };
            copyButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            // 直前のトーストが消える前に押しても、新しい内容で出し直す
            WaitFor(() => false, 250);
            Check(copiedImage?.PixelWidth == copied.Doc.FinalWidth && toast.Opacity > 0.95 && ToastText().Contains("コピーしました"), "コピーのトーストが出ない");
            Check(!toast.IsHitTestVisible, "トーストがマウス操作を妨げる");
            Shot(w, "toast-copied");
            WaitFor(() => toast.Opacity == 0, 4000);
            Check(toast.Opacity == 0, "トーストが消えない");
            w.WriteClipboard = _ => throw new System.Runtime.InteropServices.COMException("使用中");
            copyButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check(ToastText().Contains("コピーできませんでした"), "コピーの失敗を知らせない");
            Pick("Rectangle");
            w.ReadClipboard = () => Task.FromResult<BitmapSource?>(Program.Noise(200, 100));
            paste.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Pump();
            var pasted = copied.Selected!;
            Check(pasted.Kind == ShapeKind.Image && canvas.Tool == Tool.Select && Math.Abs(pasted.X1 - 200) <= 1 && Math.Abs(pasted.Y1 - 150) <= 1, $"貼り付けの位置が違う: {pasted.X1},{pasted.Y1}");
            Drag(P(pasted.X2, pasted.Y2), P(pasted.X1 + 300, pasted.Y1 + 60));
            Check(Math.Abs(pasted.Box.Width - 300) < 1 && Math.Abs(pasted.Box.Height - 150) < 1, "縦横比が保たれない: " + pasted.Box);
            Drag(P(pasted.X1 + 290, pasted.Y1 + 140), P(pasted.X1 + 310, pasted.Y1 + 150));
            Check(Math.Abs(pasted.X1 - 220) <= 1 && Math.Abs(pasted.Box.Width - 300) < 1, "貼り付けた画像を動かせない: " + pasted.Box);
            Shot(w, "pasted");
            ((Button)w.FindName("ResetImageButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check(Math.Abs(pasted.Box.Width - 200) < 1 && Math.Abs(pasted.Box.Height - 100) < 1, "元の大きさに戻らない");
            // 利用者のクリップボードを書き換えないよう、実物を使う確認は GitHub 上だけで行う
            if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true")
            {
                var copy = ExportService.CopyAsync(Program.Noise(30, 20));
                WaitFor(() => copy.IsCompleted, 3000);
                var read = ExportService.ReadClipboardAsync();
                WaitFor(() => read.IsCompleted, 3000);
                Check(read.Result is { PixelWidth: 30, PixelHeight: 20 }, "クリップボードから読めない");
                Console.WriteLine("     実際のクリップボード: OK");
            }
            else Console.WriteLine("     実際のクリップボード: 省略");
            // アイコンだけのボタンには、必ずヒントと読み上げの名前がある
            foreach (var b in Descendants<ButtonBase>((DependencyObject)w.Content).Where(b => b.IsVisible && !Descendants<TextBlock>(b).Any(t => t.Text.Any(c => c < 0xE000 && !char.IsWhiteSpace(c)))).Where(b => b is RadioButton or Button { Content: System.Windows.Shapes.Path or TextBlock }))
                Check(b.ToolTip is string { Length: > 0 }, "ヒントのないボタンがある: " + b.Name);
            foreach (var name in new[] { "矩形キャプチャ", "ウィンドウキャプチャ", "タイマー", "画像を複製", "コピー", "貼り付け", "画像として保存", "再生", "トリミング解除", "サイズ変更…", "最前面へ", "最背面へ", "図形を複製", "削除" })
                Check(Descendants<Button>(w).Count(b => System.Windows.Automation.AutomationProperties.GetName(b) == name && b.ToolTip is string) == 1, "名前かヒントがない: " + name);
            // 撮影情報: 設定画面で選んだ位置に帯が付き、知らせにも出る
            void SetEvidence(EvidencePosition value, bool watermark = false)
            {
                w.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
                {
                    var d = Application.Current.Windows.OfType<SettingsDialog>().Single();
                    d.Evidence = value;
                    d.AddWatermark = watermark;
                    d.WatermarkText = " Confidential ";
                    Descendants<Button>(d).Single(b => b.IsDefault).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                });
                Descendants<Button>(w).Single(b => b.ToolTip is "設定").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            }
            w.WriteClipboard = image => { copiedImage = image; return Task.CompletedTask; };
            SetEvidence(EvidencePosition.Footer);
            copyButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check(copiedImage!.PixelWidth == copied.Doc.FinalWidth && copiedImage.PixelHeight > copied.Doc.FinalHeight && ToastText().Contains("撮影情報付き"), "コピーに撮影情報が付かない");
            Check(AppSettings.Load().Evidence == EvidencePosition.Footer, "撮影情報の選択が保存されない");
            Shot(w, "evidence");
            // 透かし: 設定で選ぶとコピーに入り、知らせにも出る。編集中の画像と、AI に渡す画像には入らない
            static byte[] Rgb(BitmapSource i) { var px = new byte[i.PixelWidth * i.PixelHeight * 4]; ImageProcessor.ToBgr32(i).CopyPixels(px, i.PixelWidth * 4, 0); return px; }
            SetEvidence(EvidencePosition.Header, true);
            copyButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check(ToastText().Contains("（撮影情報と透かし付き）") && AppSettings.Load() is { AddWatermark: true, WatermarkText: "Confidential" }, "透かしの選択が残らないか、知らせに出ない: " + ToastText());
            SetEvidence(EvidencePosition.None, true);
            copyButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check(ToastText().Contains("（透かし付き）") && !Rgb(copiedImage!).SequenceEqual(Rgb(copied.Render())) && copiedImage!.PixelHeight == copied.Doc.FinalHeight, "コピーに透かしが入らない");
            Check(Rgb(copiedImage!).SequenceEqual(Rgb(Watermark.Add(copied.Render(), "Confidential", settings.WatermarkColor, settings.WatermarkStrength))), "透かしの内容が設定と違う");
            SetEvidence(EvidencePosition.None);
            copyButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check(copiedImage.PixelHeight == copied.Doc.FinalHeight && !ToastText().Contains("付き") && Rgb(copiedImage).SequenceEqual(Rgb(copied.Render())), "なしにしても帯が付く");
            Settings(w);
            ProjectMenu(w, settings);
            ProjectOutput(w, settings, store);
            Agent(w, settings, store);
            Timer(w, settings);
            Playback(w, settings);
            AllTabs(w, settings);
            Receive(w);
            Compare(w);
        }
        finally
        {
            w.SaveAll();
            w.DisposeServices();
            w.Hide();
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(OpenWithEntry.Root, false);
        }
    }

    /// <summary>タブの再生。順番どおりに切り替わり、操作を始めると止まる。</summary>
    private static void Playback(MainWindow w, AppSettings settings)
    {
        var tabs = (ListBox)w.FindName("Tabs");
        var editor = (EditorView)w.FindName("Editor");
        var play = (Button)w.FindName("PlayButton");
        var items = play.ContextMenu!.Items.OfType<MenuItem>().ToList();
        EditorSession Tab(int i) => (EditorSession)tabs.Items[i];
        void Click(MenuItem x) => x.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        void Key(Key key) => w.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w)!, 0, key) { RoutedEvent = UIElement.PreviewKeyDownEvent });
        MouseButtonEventArgs Press(UIElement on)
        {
            var e = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseDownEvent };
            on.RaiseEvent(e);
            return e;
        }
        List<EditorSession> Watch(int count)
        {
            var seen = new List<EditorSession> { editor.Session! };
            WaitFor(() => { if (editor.Session != seen[^1]) seen.Add(editor.Session!); return seen.Count >= count; }, 4000);
            return seen;
        }

        Click(items.Single(x => x.Tag is 3.0));
        Check(settings.PlaybackSeconds == 3 && AppSettings.Load().PlaybackSeconds == 3 && items.Count(x => x.IsChecked) == 1, "間隔を選べない");
        // 選んである間隔だけに、目に見えるチェックが付く
        play.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Pump();
        var bmp = new RenderTargetBitmap((int)play.ContextMenu.ActualWidth, (int)play.ContextMenu.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(play.ContextMenu);
        if (Environment.GetEnvironmentVariable("SCREENSHOOTER_UI_SHOT") is { Length: > 0 } dir) ImageFiles.SavePng(bmp, Path.Combine(dir, "playback-menu.png"));
        Check(items.Where(x => x.Tag is double).All(x => x.IsCheckable && x.IsChecked == (x.Tag is 3.0)), "選んだ間隔にチェックが付かない");
        play.ContextMenu.IsOpen = false;
        Pump();

        while (tabs.Items.Count < 3) { Descendants<Button>(w).Single(b => b.ToolTip is string t && t.Contains("Ctrl+Shift+D")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Pump(); }
        int n = tabs.Items.Count;
        var all = tabs.Items.Cast<EditorSession>().ToList();
        var shapes = all.Select(s => s.Doc.Shapes.Count).ToList();
        settings.PlaybackSeconds = 5;
        Click(items[0]);
        Pump();
        Shot(w, "playback");
        play.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        settings.PlaybackSeconds = 0.1;

        // すべて: 途中のタブから始めても左端から順に進み、右端の次は左端に戻る
        tabs.SelectedItem = Tab(1);
        Check(all[0].Doc.Shapes.Count > 0, "図形のあるタブで試していない");
        all[0].Selected = all[0].Doc.Shapes[0];
        Click(items[0]);
        Check(w.IsPlaying && editor.Session == Tab(0) && Tab(0).Selected == null, "左端のタブから始まらないか、選択の枠が残る");
        Check(System.Windows.Automation.AutomationProperties.GetName(play) == "停止", "停止ボタンに変わらない");
        Check(Watch(n + 2).SequenceEqual([.. all, all[0], all[1]]), "タブが順番に切り替わらない");
        play.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        var stopped = editor.Session;
        WaitFor(() => false, 250);
        Check(!w.IsPlaying && editor.Session == stopped && System.Windows.Automation.AutomationProperties.GetName(play) == "再生", "ボタンで止まらない");
        Check(all.All(s => s.Render().PixelWidth == s.Doc.FinalWidth), "止めた後に画像を使えない");

        // 交互: 右端では左端が相手になる
        tabs.SelectedItem = Tab(1);
        Click(items[1]);
        Check(Watch(4).SequenceEqual([all[1], all[2], all[1], all[2]]), "次のタブと交互に切り替わらない");
        Key(System.Windows.Input.Key.Delete);
        Check(!w.IsPlaying, "キーで止まらない");
        tabs.SelectedItem = Tab(n - 1);
        Click(items[1]);
        Check(Watch(3).SequenceEqual([all[n - 1], all[0], all[n - 1]]), "右端のタブで、左端と交互にならない");
        Check(Press(editor.Canvas).Handled && !w.IsPlaying, "画像の上のクリックで止まらないか、編集が始まる");

        Key(System.Windows.Input.Key.F5);
        Check(w.IsPlaying && editor.Session == all[0], "F5 で始まらない");
        Check(!Press(tabs).Handled && !w.IsPlaying, "タブのクリックで止まらないか、選べない");
        Key(System.Windows.Input.Key.F5);
        tabs.SelectedItem = Tab(2);
        WaitFor(() => !w.IsPlaying, 1000);
        Check(!w.IsPlaying && editor.Session == all[2], "タブを選んでも再生が続く");
        Check(all.Select(s => s.Doc.Shapes.Count).SequenceEqual(shapes), "再生で図形が変わった");

        // 交互に表示しているタブを閉じたら止まる
        tabs.SelectedItem = Tab(0);
        Click(items[1]);
        w.CloseTab(all[1]);
        WaitFor(() => !w.IsPlaying, 1000);
        Check(!w.IsPlaying, "相手のタブを閉じても再生が続く");
        while (tabs.Items.Count > 1) w.CloseTab(Tab(tabs.Items.Count - 1));
        Click(items[0]);
        Check(!w.IsPlaying && ((TextBlock)w.FindName("ToastText")).Text.Contains("2つ以上"), "タブが1つのときの案内が出ない");
    }

    /// <summary>一覧の「…」ボタンは、そのプロジェクトを選んで操作のメニューを開く。</summary>
    /// <summary>すべての画像を出力順でタブに出し、まとめて閉じる。</summary>
    private static void AllTabs(MainWindow w, AppSettings settings)
    {
        var tabs = (ListBox)w.FindName("Tabs");
        var editor = (EditorView)w.FindName("Editor");
        var close = (Button)w.FindName("CloseAllButton");
        var list = (ListBox)w.FindName("EntryList");
        var project = (Project)((ListBox)w.FindName("ProjectList")).SelectedItem;
        void OpenAll() { ((MenuItem)w.FindName("OpenAllMenu")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Pump(); }
        void CloseAll() { close.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Pump(); }
        string[] Ids() => [.. tabs.Items.Cast<EditorSession>().Select(s => s.Entry.Id)];
        string[] Saved() => [.. new ProjectStore(settings.RootFolder).LoadProjects().Single(p => p.Name == project.Name).Data.OpenTabs];

        var ids = list.Items.Cast<CaptureEntry>().Select(x => x.Id).ToList();
        Check(ids.Count >= 3 && tabs.Items.Count == 1 && close.IsVisible, "試す画像が足りないか、閉じるボタンがない");
        // 一覧の並びとも撮影順とも違う出力順にする。開いているタブは途中に来る
        var kept = (EditorSession)tabs.Items[0];
        var order = ids.Where(x => x != kept.Entry.Id).ToList();
        order.Insert(1, kept.Entry.Id);
        project.Data.Order = order;
        OpenAll();
        Check(Ids().SequenceEqual(order) && Saved().SequenceEqual(order), "出力順でタブに並ばない");
        Check(tabs.Items[1] == kept && tabs.SelectedItem == kept && editor.Session == kept, "開いていたタブか、表示中の画像が変わった");
        Check(tabs.Items.Cast<EditorSession>().Where(s => s != kept).All(s => !s.IsImageLoaded), "表示していない画像まで読み込む");
        Shot(w, "all-tabs");

        // 順番がばらばらでも、もう一度選べば出力順に直る。同じ画像は増えない
        order.Reverse();
        var before = tabs.Items.Cast<EditorSession>().ToHashSet();
        OpenAll();
        Check(Ids().SequenceEqual(order) && before.SetEquals(tabs.Items.Cast<EditorSession>()) && editor.Session == kept, "開いているタブが出力順に並び直らない");

        // まとめて閉じる: 保存前の編集は残り、画像も消えない
        var edited = tabs.Items.Cast<EditorSession>().First(s => s != kept);
        edited.Edit(() => edited.Doc.Description = "閉じる前の編集");
        CloseAll();
        Check(tabs.Items.Count == 0 && editor.Session == null && !close.IsVisible && Saved().Length == 0, "すべてのタブが閉じない");
        Check(list.Items.Count == ids.Count && new ProjectStore(settings.RootFolder).LoadDocument(edited.Entry).Description == "閉じる前の編集", "閉じると画像か編集が失われる");
        Check(before.Where(s => s != kept).All(s => !s.IsImageLoaded || s == edited), "閉じる途中で、ほかの画像を読み込む");
        OpenAll();
        Check(Ids().SequenceEqual(order) && editor.Session == tabs.Items[0], "何も開いていないとき、最初の画像が表示されない");
    }

    /// <summary>表示中のタブと次のタブの比較。</summary>
    private static void Compare(MainWindow w)
    {
        var tabs = (ListBox)w.FindName("Tabs");
        var list = (ListBox)w.FindName("EntryList");
        var toast = (TextBlock)w.FindName("ToastText");
        var editor = (EditorView)w.FindName("Editor");
        var folder = Directory.CreateDirectory(Path.Combine(Program._temp, "compare")).FullName;
        ((Button)w.FindName("CloseAllButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        var before = ReadmeShot.Sample("お客様情報", "お名前", "見本 太郎", "メール", "", "電話番号", "090-0000-0000");
        var after = ReadmeShot.Sample("お客様情報", "お名前", "見本 太郎", "メール", "taro@example.com", "電話番号", "");
        ImageFiles.SavePng(before, Path.Combine(folder, "1前.png"));
        ImageFiles.SavePng(after, Path.Combine(folder, "2後.png"));
        ImageFiles.SavePng(before, Path.Combine(folder, "3同じ.png"));
        int entries = list.Items.Count;
        w.ReceiveFiles(Directory.GetFiles(folder));
        WaitFor(() => tabs.Items.Count == 3 && toast.Text.Contains("3枚"), 5000);
        EditorSession Tab(int i) => (EditorSession)tabs.Items[i];
        void Press() => ((Button)w.FindName("CompareButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

        // 右端のタブは左端と比べる。同じなら何も作らない
        tabs.SelectedIndex = 2;
        Press();
        Check(tabs.Items.Count == 3 && list.Items.Count == entries + 3 && toast.Text.Contains("違いはありません"), "同じ画像から比較画像を作る");

        tabs.SelectedIndex = 0;
        var sources = new[] { Tab(0).Doc.ToJson(), Tab(1).Doc.ToJson() };
        w.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w)!, 0, Key.F6) { RoutedEvent = UIElement.PreviewKeyDownEvent });
        Pump();
        var made = editor.Session!;
        Check(tabs.Items.Count == 4 && list.Items.Count == entries + 4 && made == Tab(3), "比較画像がタブに出ない");
        Check(made.Entry.Title == "比較: 1前 と 2後" && made.Doc.Description!.Contains("2か所"), "名前か説明が違う: " + made.Doc.Description);
        Check(made.Doc.Shapes.Count == 2 && made.Doc.Shapes.All(x => x.Kind == ShapeKind.Rectangle), "違いが枠で囲まれない");
        Check(File.Exists(Path.Combine(made.Entry.Folder, "thumbnail.png")) && sources.SequenceEqual([Tab(0).Doc.ToJson(), Tab(1).Doc.ToJson()]), "サムネイルがないか、比べた画像が変わった");
        Shot(w, "compare");
        made.Undo();
        Check(made.Doc.Shapes.Count == 0, "元に戻すで枠が消えない");
        made.Redo();

        // 隠した部分の違いは、比較画像に出さない
        foreach (int i in new[] { 0, 1 }) Tab(i).Edit(() => Tab(i).Doc.Shapes.Add(new() { Kind = ShapeKind.Redaction, Redaction = RedactionMode.Fill, X1 = 0, Y1 = 0, X2 = before.PixelWidth, Y2 = before.PixelHeight }));
        tabs.SelectedIndex = 0;
        Press();
        Check(tabs.Items.Count == 4 && toast.Text.Contains("違いはありません"), "塗りつぶした部分の違いが出る");
    }

    /// <summary>ドラッグ中とドロップのイベントを送る。</summary>
    internal static DragEventArgs Drag(UIElement target, RoutedEvent ev, IDataObject data)
    {
        var e = (DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null,
            [data, DragDropKeyStates.None, DragDropEffects.All, target, new Point(500, 400)], null)!;
        e.RoutedEvent = ev;
        target.RaiseEvent(e);
        return e;
    }

    /// <summary>「送る」で渡されたファイルを追加する。</summary>
    private static void Receive(MainWindow w)
    {
        var tabs = (ListBox)w.FindName("Tabs");
        var list = (ListBox)w.FindName("EntryList");
        var toast = (TextBlock)w.FindName("ToastText");
        var editor = (EditorView)w.FindName("Editor");
        var folder = Directory.CreateDirectory(Path.Combine(Program._temp, "sent")).FullName;
        string File_(string name) => Path.Combine(folder, name);
        foreach (var n in new[] { "手順1", "手順2", "手順10" }) ImageFiles.SavePng(Program.Noise(80, 50), File_(n + ".png"));
        File.WriteAllText(File_("メモ.txt"), "画像ではない");
        int entries = list.Items.Count, open = tabs.Items.Count;

        // 別のプロセスから渡されたときと同じ道を通す。ほかの画面を開いている間は待つ
        w.ListenForFiles();
        var dialog = new Window { Owner = w, Left = -20000, Top = -20000, Width = 100, Height = 100, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false };
        dialog.Show();
        var args = new System.Text.Json.Nodes.JsonObject { ["files"] = new System.Text.Json.Nodes.JsonArray(File_("手順10.png"), File_("手順2.png"), File_("メモ.txt"), File_("手順1.png")) };
        var sent = Task.Run(() => Screenshooter.Agent.AgentPipe.SendAsync("add", args, Screenshooter.Agent.AgentPipe.FilesName));
        WaitFor(() => sent.IsCompleted, 5000);
        Check(sent.IsCompletedSuccessfully && sent.Result["ok"] != null, "ファイルを渡せない");
        WaitFor(() => false, 500);
        Check(list.Items.Count == entries, "ほかの画面を開いている間に追加する");
        dialog.Close();
        WaitFor(() => toast.Text.Contains("追加しました"), 5000);
        Check(list.Items.Count == entries + 3 && tabs.Items.Count == open + 3, "3枚が追加されない");
        Check(tabs.Items.Cast<EditorSession>().Skip(open).Select(s => s.Entry.Title).SequenceEqual(["手順1", "手順2", "手順10"]), "名前順にならない");
        Check(tabs.SelectedIndex == open && editor.Session!.Entry.Title == "手順1" && ((UIElement)w.Content).IsEnabled, "最初の画像が表示されないか、操作できないまま");
        Check(toast.Text.Contains("3枚") && toast.Text.Contains("メモ.txt") && toast.Text.Contains("画像ではない"), "結果の知らせが違う: " + toast.Text);
        Check(tabs.Items.Cast<EditorSession>().Skip(open).All(s => File.Exists(Path.Combine(s.Entry.Folder, "thumbnail.png"))) && File.Exists(File_("手順1.png")), "サムネイルがないか、元のファイルが消えた");
        Shot(w, "received");

        // 「プログラムから開く」では1つずつ届く。届いた順ではなく名前順に並ぶ
        entries = list.Items.Count;
        foreach (var n in new[] { "手順10", "手順1", "手順2" }) w.ReceiveFiles([File_(n + ".png")]);
        WaitFor(() => list.Items.Count == entries + 3 && toast.Text.Contains("3枚"), 5000);
        Check(tabs.Items.Cast<EditorSession>().TakeLast(3).Select(s => s.Entry.Title).SequenceEqual(["手順1", "手順2", "手順10"]), "1つずつ届くと名前順にならない");

        // ドロップ: ファイルだけを引き受ける
        var hint = (UIElement)w.FindName("DropHint");
        var files = new DataObject(DataFormats.FileDrop, new[] { File_("手順2.png"), File_("手順1.png") });
        Check(!Drag(editor, DragDrop.PreviewDragOverEvent, new DataObject("文字")).Handled && !hint.IsVisible, "文字のドラッグまで引き受ける");
        var over = Drag(editor, DragDrop.PreviewDragOverEvent, files);
        Pump();
        Check(over.Handled && over.Effects == DragDropEffects.Copy && hint.IsVisible, "ファイルのドラッグを引き受けない");
        Shot(w, "drop");
        Drag(editor, DragDrop.PreviewDragLeaveEvent, files);
        Check(!hint.IsVisible, "外へ出ても案内が残る");
        Drag(editor, DragDrop.PreviewDragOverEvent, files);
        entries = list.Items.Count;
        Check(Drag(editor, DragDrop.PreviewDropEvent, files).Handled && !hint.IsVisible, "ドロップを受け取らない");
        WaitFor(() => list.Items.Count == entries + 2 && toast.Text.Contains("2枚"), 5000);
        Check(editor.Session!.Entry.Title == "手順1" && list.Items.Count == entries + 2, "ドロップした画像が追加されない");

        // 設定画面で「送る」と「プログラムから開く」への登録を切り替える
        foreach (var on in new[] { true, false })
        {
            w.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
            {
                var d = Application.Current.Windows.OfType<SettingsDialog>().Single();
                d.Tabs.SelectedIndex = 1;
                Pump();
                Descendants<CheckBox>(d).Single(x => ((string)x.Content).Contains("「送る」")).IsChecked = on;
                Descendants<CheckBox>(d).Single(x => ((string)x.Content).Contains("「プログラムから開く」")).IsChecked = on;
                Descendants<Button>(d).Single(b => b.IsDefault).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            });
            Descendants<Button>(w).Single(b => b.ToolTip is "設定").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check(SendToShortcut.IsRegistered == on && OpenWithEntry.IsRegistered == on, "設定で右クリックメニューの登録が変わらない");
        }
    }

    private static void ProjectMenu(MainWindow w, AppSettings settings)
    {
        var projects = (ListBox)w.FindName("ProjectList");
        var first = (Project)projects.SelectedItem;
        var added = new ProjectStore(settings.RootFolder).CreateProject("とても長い名前のプロジェクトでも操作のボタンが隠れないこと");
        ((System.Collections.ObjectModel.ObservableCollection<Project>)projects.ItemsSource).Add(added);
        Pump();
        var buttons = Descendants<Button>(projects).ToList();
        Check(buttons.Count == 2, "項目ごとに操作のボタンがない");
        foreach (var b in buttons)
        {
            double right = b.TranslatePoint(new Point(b.ActualWidth, 0), projects).X;
            Check(b.ActualWidth > 15 && right <= projects.ActualWidth, "ボタンが隠れている: " + right);
        }
        Shot(w, "project-menu");
        var menu = projects.ContextMenu!;
        foreach (var b in buttons.AsEnumerable().Reverse())
        {
            b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Pump();
            Check(projects.SelectedItem == b.DataContext && menu.IsOpen && menu.PlacementTarget == b, "そのプロジェクトのメニューが開かない");
            menu.IsOpen = false;
            WaitFor(() => menu.PlacementTarget != b, 2000);
            Check(menu.Placement == PlacementMode.MousePoint, "右クリックの表示位置に戻らない: " + menu.Placement);
        }
        Check(projects.SelectedItem == first, "元のプロジェクトに戻らない");

        // 「＋」では、今の日時が名前として入り、そのまま作れる
        string offered = "", selected = "";
        var from = DateTime.Now.AddSeconds(-1);
        w.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            var d = Application.Current.Windows.OfType<PromptDialog>().Single();
            var box = Descendants<TextBox>(d).Single();
            (offered, selected) = (box.Text, box.SelectedText);
            Descendants<Button>(d).Single(b => b.Content is "OK").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        });
        ((Button)w.FindName("NewProjectButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Pump();
        Check(DateTime.TryParseExact(offered, "yyyy-MM-dd-HHmmss", System.Globalization.CultureInfo.InvariantCulture, default, out var time) && time >= from && time <= DateTime.Now, "日時の名前が入っていない: " + offered);
        Check(selected == offered && ((Project)projects.SelectedItem).Name == offered && Directory.Exists(Path.Combine(settings.RootFolder, offered)), "日時の名前で作れない");
        projects.SelectedItem = first;
        Pump();
    }

    /// <summary>説明の入力、並べ替え、出力。</summary>
    private static void ProjectOutput(MainWindow w, AppSettings settings, ProjectStore store)
    {
        var project = (Project)((ListBox)w.FindName("ProjectList")).SelectedItem;
        var list = (ListBox)w.FindName("EntryList");
        var tabs = (ListBox)w.FindName("Tabs");
        var order = (ComboBox)w.FindName("OrderBox");
        var box = (TextBox)w.FindName("DescriptionBox");
        var view = (EditorView)w.FindName("Editor");
        string Ids() => string.Join(",", list.Items.Cast<CaptureEntry>().Select(x => x.Id));

        // 説明は画像ごとに分かれ、元に戻しても別の画像の説明は出ない
        const string text = "説明A\r\n二行目";
        var a = view.Session!;
        box.Text = text;
        var b = tabs.Items.Cast<EditorSession>().First(x => x != a);
        tabs.SelectedItem = b;
        Pump();
        Check(box.Text == "" && !box.CanUndo && b.Entry.Description == "", "別の画像に説明が残った");
        tabs.SelectedItem = a;
        Pump();
        Check(box.Text == text && a.Dirty, "説明が戻らない");
        w.SaveAll();
        Check(store.LoadDocument(a.Entry).Description == text, "説明が保存されない");
        Shot(w, "description");

        // 新しい順のままでは並べ替えない
        double Row(int i) { var r = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(i); return r.TranslatePoint(new Point(0, r.ActualHeight / 2), list).Y; }
        void DragRow(int from, int to)
        {
            w.EntryReorder.Press((CaptureEntry)list.Items[from], new Point(30, Row(from)));
            w.EntryReorder.Move(new Point(30, Row(to)));
            w.EntryReorder.Release();
            Pump();
        }
        var newest = Ids();
        DragRow(0, 1);
        Check(Ids() == newest && ((TextBlock)w.FindName("ToastText")).Text.Contains("出力順"), "新しい順で並べ替わったか、案内が出ない");
        order.SelectedIndex = 1;
        Pump();
        var oldest = Ids();
        Check(oldest == string.Join(",", newest.Split((char)44).Reverse()), "出力順が撮った順で始まらない");
        DragRow(0, 1);
        Check(Ids() == newest && list.SelectedItem == a.Entry, "ドラッグで並べ替わらない");
        w.EntryReorder.Press((CaptureEntry)list.Items[0], new Point(30, Row(0)));
        Check(!w.EntryReorder.Move(new Point(33, Row(0) + 3)) && !w.EntryReorder.Release(), "クリックがドラッグになる");
        list.SelectedItem = list.Items[0];
        w.EntryReorder.Shift(1);
        Check(Ids() == oldest, "キーで並べ替わらない");
        var saved = store.LoadProjects().Single(x => x.Name == project.Name).Data;
        Check(saved.ShowInOrder && string.Join(",", saved.Order) == oldest, "並び順が保存されない");
        Shot(w, "ordered");

        // 出力画面
        var target = Path.Combine(Program._temp, "ui-output");
        ExportDialog Open()
        {
            var x = new ExportDialog(w, project, ProjectStore.InOrder(project, list.Items.Cast<CaptureEntry>()), settings, w.RenderEntry) { ShowActivated = false, Folder = target };
            x.Show();
            Pump();
            return x;
        }
        var d = Open();
        Check(d.Items.Count == 2 && d.Items.All(x => x.Included) && string.Join(",", d.Items.Select(x => x.Entry.Id)) == oldest, "出力画面の並びが違う");
        d.Slideshow = d.Gif = true;
        d.Folder = "相対";
        var run = d.RunAsync();
        WaitFor(() => run.IsCompleted, 3000);
        Check(d.Result == null && d.IsVisible, "相対パスへ出力した");
        Console.WriteLine($"     出力画面の高さ: {d.ActualHeight:0}");
        Shot(d, "export");
        d.Folder = target;
        var check = Descendants<CheckBox>(d.List).First();
        check.IsChecked = false;
        check.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        d.List.SelectedItem = d.Items[0];
        d.Reorder.Shift(1);
        Check(!d.Items[1].Included && Descendants<TextBlock>(d).Any(t => t.Text == "出力する画像: 1 / 2"), "選んだ数が合わない");
        run = d.RunAsync();
        WaitFor(() => run.IsCompleted, 10000);
        Check(d.Result != null && !d.IsVisible, "出力が終わっても閉じない");
        var expected = w.RenderEntry(d.Items[0].Entry);
        var actual = ImageFiles.Load(Directory.GetFiles(Path.Combine(d.Result!, "images")).Single());
        byte[] Pixels(BitmapSource i) { var px = new byte[i.PixelWidth * i.PixelHeight * 4]; ImageProcessor.ToBgr32(i).CopyPixels(px, i.PixelWidth * 4, 0); return px; }
        Check(Pixels(expected).SequenceEqual(Pixels(actual)) && File.Exists(Path.Combine(d.Result!, "animation.gif")), "図形を反映した画像か GIF が出力されない");
        Check(actual.PixelHeight == expected.PixelHeight && !d.AddWatermark, "選んでいないのに撮影情報が付いた");
        w.FinishExport(project, d, d.Result!);
        Check(Ids() == newest && project.Data.OutputExcluded.Single() == d.Items[1].Entry.Id && settings is { ExportGif: true } && settings.LastProjectExportFolder == target, "出力の選択が残らない");
        var again = Open();
        Check(!again.Items[1].Included && again.Items[0].Included && again.Gif, "前回の選択で開かない");
        // 撮影情報を選ぶと、出力した画像に付き、次の出力でも選ばれている。コピーと保存の設定は変えない
        again.Evidence = EvidencePosition.Header;
        run = again.RunAsync();
        WaitFor(() => run.IsCompleted, 10000);
        Check(ImageFiles.Load(Directory.GetFiles(Path.Combine(again.Result!, "images")).Single()).PixelHeight > expected.PixelHeight, "出力に撮影情報が付かない");
        w.FinishExport(project, again, again.Result!);
        Check(settings is { Evidence: EvidencePosition.None, ExportEvidence: EvidencePosition.Header }, "出力での選択が、コピーと保存にも及んだ");
        again = Open();
        Check(again.Evidence == EvidencePosition.Header, "撮影情報の選択を引き継がない");
        Shot(again, "export-evidence");
        again.Evidence = EvidencePosition.None;
        again.AddWatermark = true;
        run = again.RunAsync();
        WaitFor(() => run.IsCompleted, 10000);
        var stamped = ImageFiles.Load(Directory.GetFiles(Path.Combine(again.Result!, "images")).Single());
        Check(Pixels(stamped).SequenceEqual(Pixels(Watermark.Add(expected, settings.WatermarkText, settings.WatermarkColor, settings.WatermarkStrength))), "出力に透かしが入らない");
        w.FinishExport(project, again, again.Result!);
        again = Open();
        Check(again.AddWatermark && settings is { AddWatermark: false, ExportWatermark: true }, "透かしの選択を引き継がないか、コピーと保存にも及んだ");
        again.AddWatermark = false;
        // 共通の設定だった版から上げたときは、その選択を引き継ぐ
        var old = new ExportDialog(w, project, [], new AppSettings { Evidence = EvidencePosition.Footer }, w.RenderEntry);
        Check(old.Evidence == EvidencePosition.Footer, "以前の版の選択を引き継がない");
        old.Close();
        // 出力できない理由は、その画面に出る
        File.WriteAllText(Path.Combine(Program._temp, "file"), "");
        again.Folder = Path.Combine(Program._temp, "file", "x");
        run = again.RunAsync();
        WaitFor(() => run.IsCompleted, 3000);
        Check(again.Result == null && again.IsVisible && Descendants<TextBlock>(again).Any(t => t.Text.StartsWith("出力できませんでした")), "失敗を知らせない");
        again.Close();

        // 実際と同じモーダル表示: ボタンで出力すると OK で閉じ、出力中のキャンセルは出力だけを止める
        bool? Modal(bool cancel, out ExportDialog dialog)
        {
            int folders = Directory.GetFileSystemEntries(target).Length;
            ExportDialog x = null!;
            x = new ExportDialog(w, project, ProjectStore.InOrder(project, list.Items.Cast<CaptureEntry>()), settings, entry =>
            {
                if (cancel) x.Close();
                return w.RenderEntry(entry);
            }) { ShowActivated = false, Folder = target };
            bool stopped = false;
            x.ContentRendered += async (_, _) =>
            {
                Descendants<Button>(x).Single(b => b.Content is "出力する").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                if (!cancel) return;
                await Task.Delay(1000);
                stopped = x.IsVisible && x.Result == null && Descendants<TextBox>(x).All(b => b.IsEnabled);
                x.Close();
            };
            var result = x.ShowDialog();
            dialog = x;
            Check(!cancel || stopped, "出力中のキャンセルで画面が閉じたか、操作できないまま");
            Check(Directory.GetFileSystemEntries(target).Length == folders + (cancel ? 0 : 1), "出力したフォルダの数が違う");
            return result;
        }
        Check(Modal(false, out var done) == true && Directory.Exists(done.Result), "出力後に OK で閉じない");
        Check(Modal(true, out _) != true, "中止が成功扱いになる");
    }

    /// <summary>AI の操作が、開いている画面にその場で反映され、利用者の表示を切り替えない。</summary>
    private static void Agent(MainWindow w, AppSettings settings, ProjectStore store)
    {
        var projects = (ListBox)w.FindName("ProjectList");
        var tabs = (ListBox)w.FindName("Tabs");
        var box = (TextBox)w.FindName("DescriptionBox");
        var view = (EditorView)w.FindName("Editor");
        var project = (Project)projects.SelectedItem;
        var other = projects.Items.Cast<Project>().First(p => p != project);
        var entry = store.CreateCapture(other, Program.Noise(300, 200), "別の画面");

        // 実際のアプリと同じ、名前付きパイプ越しに呼ぶ
        System.Text.Json.Nodes.JsonObject Call(string tool, Project p, string image, string more = "")
        {
            var args = System.Text.Json.Nodes.JsonNode.Parse("{" + more + "}")!.AsObject();
            args["project"] = p.Name;
            args["image"] = image;
            var task = Screenshooter.Agent.AgentPipe.SendAsync(tool, args);
            WaitFor(() => task.IsCompleted, 8000);
            return task.Result;
        }
        project.OpenToAi = true;
        Check(!settings.AllowAgents && Program.IsError(Call("list_projects", project, "")), "初期状態で AI がつながる");
        settings.AllowAgents = true;
        w.UpdateAgentPipe();

        var current = view.Session!;
        int count = current.Doc.Shapes.Count, open = tabs.Items.Count;
        var token = Program.Info(Call("get_image", project, current.Entry.Id))["view"];
        var added = Call("add_shapes", project, current.Entry.Id, $"\"view\":\"{token}\",\"shapes\":[{{\"type\":\"rectangle\",\"x\":20,\"y\":20,\"width\":80,\"height\":40}},{{\"type\":\"text\",\"x\":30,\"y\":90,\"text\":\"AIの説明\"}}]");
        Check(!Program.IsError(added) && view.Session == current && current.Doc.Shapes.Count == count + 2 && ((Button)w.FindName("UndoButton")).IsEnabled, "AI の図形が画面に出ない");
        Check(((TextBlock)w.FindName("ToastText")).Text.Contains("図形を2個描きました"), "AI の操作を知らせない");
        Program.Info(Call("set_image_text", project, current.Entry.Id, "\"title\":\"AIの名前\",\"description\":\"AIの説明\\n二行目\",\"overwrite\":true"));
        Check(box.Text == "AIの説明\r\n二行目" && !box.CanUndo && w.Title.StartsWith("AIの名前"), "AI の説明が画面に出ない: " + box.Text);
        Shot(w, "agent");
        WaitFor(() => !current.Dirty, 3000);
        Check(store.LoadDocument(current.Entry) is { Title: "AIの名前" } saved && saved.Shapes.Count == count + 2, "AI の変更が自動で保存されない");
        current.Undo();
        Check(current.Doc.Shapes.Count == count && current.Entry.Title == "AIの名前", "AI の図形を元に戻せない");

        // 表示していないプロジェクト: 公開するまで使えず、書いても表示は変わらない
        Check(Program.IsError(Call("get_image", other, entry.Id)), "公開していないプロジェクトが見える");
        other.OpenToAi = true;
        token = Program.Info(Call("get_image", other, entry.Id))["view"];
        Program.Info(Call("add_shapes", other, entry.Id, $"\"view\":\"{token}\",\"shapes\":[{{\"type\":\"step\",\"x\":50,\"y\":60}}]"));
        Program.Info(Call("set_image_text", other, entry.Id, "\"title\":\"裏で変更\""));
        Check(projects.SelectedItem == project && view.Session == current && tabs.Items.Count == open, "AI の操作で表示が切り替わった");
        projects.SelectedItem = other;
        Pump();
        Check(view.Session?.Entry.Id == entry.Id && view.Session.CanUndo && ((ListBox)w.FindName("EntryList")).Items.Cast<CaptureEntry>().Any(x => x.Title == "裏で変更"), "裏で書いた内容がタブに残らない");
        view.Session!.Undo();
        Check(view.Session.Doc.Shapes.Count == 0, "裏で描いた図形を元に戻せない");
        Shot(w, "agent-projects");
        projects.SelectedItem = project;
        Pump();

        // 画像の追加: 許可するまで断り、許可すると一覧にだけ増える
        var inbox = store.Root + "-ui-inbox";
        Directory.CreateDirectory(inbox);
        ImageFiles.SavePng(Program.Noise(300, 200), Path.Combine(inbox, "shot.png"));
        settings.AgentInbox = inbox;
        Check(Program.IsError(Call("add_image", project, "", "\"file\":\"shot.png\"")), "許可していないのに画像を追加できる");
        settings.AllowAgentImages = true;
        var entries = ((ListBox)w.FindName("EntryList")).Items;
        int images = entries.Count, hidden = store.LoadEntries(other).Count;
        current = view.Session!;
        open = tabs.Items.Count;
        var id = (string)Program.Info(Call("add_image", project, "", "\"file\":\"shot.png\",\"title\":\"届いた画像\""))["image"]!;
        Pump();
        Check(entries.Count == images + 1 && entries.Cast<CaptureEntry>().Single(x => x.Id == id) is { Title: "届いた画像", Thumbnail: not null }, "追加した画像が一覧に出ない");
        Check(view.Session == current && tabs.Items.Count == open && ((TextBlock)w.FindName("ToastText")).Text.Contains("届いた画像"), "画像の追加で表示が切り替わったか、知らせない");
        Shot(w, "agent-image");
        Program.Info(Call("add_image", other, "", "\"file\":\"shot.png\""));
        Check(entries.Count == images + 1 && store.LoadEntries(other).Count == hidden + 1, "表示していないプロジェクトへの追加が違う");
        settings.AllowAgentImages = false;

        w.SaveAll();
        Check(store.LoadProjects().Count(p => p.OpenToAi) == 2, "公開の設定が保存されない");

        settings.AllowAgents = false;
        w.UpdateAgentPipe();
        Check(Program.IsError(w.CallAgentTool("list_projects", [])) && Program.IsError(Call("list_projects", project, "")), "オフにしても使える");
    }

    private static void Settings(MainWindow owner)
    {
        var d = new SettingsDialog(owner, new AppSettings()) { ShowActivated = false };
        d.Show();
        Pump();
        void Open(string tab) { d.Tabs.SelectedItem = d.Tabs.Items.Cast<TabItem>().Single(t => (string)t.Header == tab); Pump(); }
        double height = d.ActualHeight;
        Shot(d, "settings");
        var boxes = Descendants<HotkeyBox>(d).ToList();
        var menus = Descendants<Button>(d).Where(b => b.ContextMenu != null).Select(b => b.ContextMenu!).ToList();
        Check(boxes.Count == 3 && menus.Count == 3 && d.ScreenHotkey == "Shift+PrintScreen", "ホットキーの欄か候補がない");
        menus[1].Items.Cast<MenuItem>().Single(m => (string)m.Header == "Ctrl+Alt+S").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Check(d.WindowHotkey == "Ctrl+Alt+S" && boxes[1].Value!.Value.IsUsable, "候補から選べない");

        // 欄を選んだ状態にして、実際に Win+Shift+S を押す
        void Focus(RoutedEvent ev) => boxes[0].RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, ev == Keyboard.GotKeyboardFocusEvent ? null : boxes[0], ev == Keyboard.GotKeyboardFocusEvent ? boxes[0] : null) { RoutedEvent = ev });
        Focus(Keyboard.GotKeyboardFocusEvent);
        byte[] keys = [0x5B, 0xA0, 0x53];
        foreach (var k in keys) Program.keybd_event(k, 0, 0, UIntPtr.Zero);
        foreach (var k in keys.Reverse()) Program.keybd_event(k, 0, 2, UIntPtr.Zero);
        for (int i = 0; i < 50 && d.RegionHotkey != "Win+Shift+S"; i++) { Thread.Sleep(10); Pump(); }
        Focus(Keyboard.LostKeyboardFocusEvent);
        Check(d.RegionHotkey == "Win+Shift+S", "Win+Shift+S を入力できない: " + d.RegionHotkey);
        var include = Descendants<CheckBox>(d).Single(x => ((string)x.Content).Contains("カーソル"));
        Check(!d.IncludeCursor, "カーソルが初期状態で含まれる");
        include.IsChecked = true;
        Check(d.IncludeCursor, "カーソルの設定を切り替えられない");
        Open("保存とコピー");
        Check(Descendants<ComboBox>(d).Count() == 1 && d.Evidence == EvidencePosition.None && d.ActualHeight == height, "保存のタブの中身か高さが違う");
        Shot(d, "settings-save");
        Open("透かし");
        Check(!d.AddWatermark && d.WatermarkText == "社外秘" && d.ActualHeight == height, "透かしの初期値か高さが違う");
        var sample = Descendants<Image>(d).Single();
        var shown = sample.Source;
        Shot(d, "settings-watermark");
        d.WatermarkText = "Confidential";
        Pump();
        Check(sample.Source != shown, "見本が文言に合わせて変わらない");
        shown = sample.Source;
        d.WatermarkStrength = WatermarkStrength.Strong;
        Check(sample.Source != shown, "見本が濃さに合わせて変わらない");
        Open("AI 連携");
        // AI の接続: 初期状態はオフで、登録用の文をコピーできる
        Check(!d.AllowAgents && !d.AllowAgentImages, "AI の操作が初期状態で許可されている");
        var texts = new List<string>();
        d.WriteText = texts.Add;
        foreach (var b in Descendants<Button>(d).Where(b => b.Content is string t && t.EndsWith("をコピー"))) b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Pump();
        Check(texts.Count == 2 && texts[0].StartsWith("claude mcp add ") && texts[0].EndsWith(" --mcp"), "Claude Code のコマンドが違う");
        var server = System.Text.Json.Nodes.JsonNode.Parse(texts[1])!["mcpServers"]!["screenshooter"]!;
        Check((string)server["command"]! == Environment.ProcessPath && (string)server["args"]![0]! == "--mcp", "接続用の設定が違う");
        Shot(d, "settings-ai");
        // 画像の追加は、AI の操作を許可したときだけ選べる
        var allow = Descendants<CheckBox>(d).Single(x => ((string)x.Content).Contains("AI エージェント"));
        var images = Descendants<CheckBox>(d).Single(x => ((string)x.Content).Contains("画像の追加"));
        Check(!images.IsEnabled, "AI がオフなのに画像の追加を選べる");
        allow.IsChecked = images.IsChecked = true;
        Pump();
        Check(images.IsEnabled && d.AllowAgentImages && d.AgentInbox == AppSettings.DefaultInbox, "画像の追加を選べない");
        Check(d.ActualHeight == height && Descendants<ScrollViewer>(d.Tabs).All(x => x.ScrollableHeight == 0), "タブで高さが変わるか、中身が収まらない");
        Console.WriteLine($"     設定画面の高さ: {d.ActualHeight:0}");
        Shot(d, "settings-inbox");
        // 入力の誤りは、開いていないタブの欄でも、そのタブを開いて知らせる
        Descendants<TextBox>(d).Single(x => x.Text == AppSettings.DefaultInbox).Text = "inbox";
        Open("撮影");
        Descendants<Button>(d).Single(b => b.IsDefault).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Pump();
        Check(d.IsVisible && (string)((TabItem)d.Tabs.SelectedItem).Header == "AI 連携", "誤りのある欄のタブが開かない");
        d.Close();
    }

    private static ScreenCursor Arrow(int x, int y, int size = 32) => new(CursorShape.Arrow, x, y, size);

    /// <summary>背景色でない画素の範囲。なければ空。</summary>
    private static Int32Rect Marks(BitmapSource image, Color back)
    {
        int w = image.PixelWidth, l = int.MaxValue, t = int.MaxValue, r = -1, b = -1;
        var px = new byte[w * image.PixelHeight * 4];
        ImageProcessor.ToBgr32(image).CopyPixels(px, w * 4, 0);
        for (int i = 0; i < px.Length; i += 4)
        {
            if (px[i] == back.B && px[i + 1] == back.G && px[i + 2] == back.R) continue;
            int x = i / 4 % w, y = i / 4 / w;
            l = Math.Min(l, x); r = Math.Max(r, x); t = Math.Min(t, y); b = Math.Max(b, y);
        }
        return r < 0 ? Int32Rect.Empty : new Int32Rect(l, t, r - l + 1, b - t + 1);
    }

    private static void CheckArrow(Int32Rect marks, int x, int y, string what) =>
        Check(!marks.IsEmpty && Math.Abs(marks.X - x) <= 3 && Math.Abs(marks.Y - y) <= 3 && marks.Width is > 5 and < 100 && marks.Height is > 8 and < 100, $"{what}: 期待 {x},{y} 実際 {marks}");

    private static void Timer(MainWindow w, AppSettings settings)
    {
        // 時間が来る・早送り・閉じる
        var c = new CountdownWindow(TimeSpan.FromMilliseconds(1200));
        var start = DateTime.UtcNow;
        c.Show();
        Pump();
        Check(!c.IsActive && !c.Result.IsCompleted, "カウントダウンがフォーカスを奪うか、すぐ終わる");
        Shot(c, "countdown");
        WaitFor(() => c.Result.IsCompleted, 4000);
        Check(c.Result is { IsCompleted: true, Result: true } && DateTime.UtcNow - start >= TimeSpan.FromMilliseconds(1150), "時間どおりに終わらない");
        c = new CountdownWindow(TimeSpan.FromSeconds(30));
        c.Show();
        c.SkipToEnd();
        Check(c.Result.Result && !c.IsVisible, "早送りできない");

        // 画面の隅に小さな的を出し、選んだ後に色と位置を変える
        var target = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ThemeMode = ThemeMode.None, ShowInTaskbar = false, ShowActivated = false, Topmost = true,
            Left = 40, Top = 40, Width = 160, Height = 120, Background = Brushes.Red,
        };
        target.Show();
        Pump();
        var handle = new System.Windows.Interop.WindowInteropHelper(target).Handle;
        var dummy = Program.Noise();
        var bounds = ScreenSnapshot.CurrentArea(new CaptureResult(dummy, null, default, handle)) ?? throw new Exception("的の位置が分からない");
        var inner = new Int32Rect(bounds.X + 20, bounds.Y + 20, bounds.Width - 40, bounds.Height - 40);

        var view = (EditorView)w.FindName("Editor");
        var menu = ((Button)w.FindName("TimerButton")).ContextMenu!;
        Check(menu.Items.OfType<MenuItem>().Count(x => x.Header is string t && t.Contains("秒後")) == 9, "タイマーの候補が足りない");
        T? Shown<T>() where T : Window => Application.Current.Windows.OfType<T>().FirstOrDefault(x => x.IsVisible);
        void Start(int item, CaptureResult selected)
        {
            w.SelectArea = (_, _) => Task.FromResult<CaptureResult?>(selected);
            ((MenuItem)menu.Items[item]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            WaitFor(() => Shown<CountdownWindow>() != null, 3000);
            Check(Shown<CountdownWindow>() != null && Shown<AreaFrame>() != null && !w.IsVisible, "選択後に、枠とカウントダウンが出ない");
        }
        void Settle() { var until = DateTime.UtcNow.AddMilliseconds(250); while (DateTime.UtcNow < until) { Pump(); Thread.Sleep(10); } }
        bool IsAll(BitmapSource image, Color c)
        {
            var px = new byte[image.PixelWidth * image.PixelHeight * 4];
            ImageProcessor.ToBgr32(image).CopyPixels(px, image.PixelWidth * 4, 0);
            for (int i = 0; i < px.Length; i += 4) if (px[i] != c.B || px[i + 1] != c.G || px[i + 2] != c.R) return false;
            return true;
        }

        // 中止すると編集画面に戻り、画像は増えない
        var before = view.Session;
        Start(2, new CaptureResult(dummy, null, inner, IntPtr.Zero));
        Shown<CountdownWindow>()!.Close();
        WaitFor(() => w.IsVisible, 2000);
        Check(w.IsVisible && view.Session == before && Shown<AreaFrame>() == null, "中止しても元に戻らない");

        // 範囲: 選んだ後の画面が撮れる
        Start(0, new CaptureResult(dummy, null, inner, IntPtr.Zero));
        target.Background = Brushes.Blue;
        Settle();
        Shown<CountdownWindow>()!.SkipToEnd();
        WaitFor(() => view.Session != before, 4000);
        var doc = view.Session!.Doc;
        Check(view.Session != before && doc.ImageWidth == inner.Width && doc.ImageHeight == inner.Height, "選んだ範囲が追加されない");
        Check(IsAll(view.Session.BaseImage, Colors.Blue), "選んだ後の画面が撮れていないか、枠が写り込んだ");

        // ウィンドウ: 動かしても追いかける
        before = view.Session;
        Start(3, new CaptureResult(dummy, "的", bounds, handle));
        target.Left += 120;
        target.Background = Brushes.Lime;
        Settle();
        Shown<CountdownWindow>()!.SkipToEnd();
        WaitFor(() => view.Session != before, 4000);
        doc = view.Session!.Doc;
        Check(view.Session != before && doc.Title == "的" && doc.ImageWidth == bounds.Width, "選んだウィンドウが追加されない");
        Check(IsAll(new CroppedBitmap(view.Session.BaseImage, new Int32Rect(20, 20, bounds.Width - 40, bounds.Height - 40)), Colors.Lime), "動いたウィンドウを撮れていない");

        // カーソル: 設定がオンのときだけ、指した位置に写る（ここまではオフで、写っていないことを確認済み）
        w.ReadCursor = () => Arrow(inner.X + 15, inner.Y + 12);
        target.Left -= 120;
        foreach (bool include in new[] { false, true })
        {
            settings.IncludeCursor = include;
            before = view.Session;
            Start(0, new CaptureResult(dummy, null, inner, IntPtr.Zero));
            Settle();
            Shown<CountdownWindow>()!.SkipToEnd();
            WaitFor(() => view.Session != before, 4000);
            var marks = Marks(view.Session!.BaseImage, Colors.Lime);
            if (include) CheckArrow(marks, 15, 12, "カーソルの位置が違う");
            else Check(view.Session != before && marks.IsEmpty, "オフなのにカーソルが写った");
        }
        if (Environment.GetEnvironmentVariable("SCREENSHOOTER_UI_SHOT") is { Length: > 0 } dir) ImageFiles.SavePng(view.Session!.BaseImage, Path.Combine(dir, "cursor.png"));

        // ポインターサイズを大きくしていれば、その大きさで写る
        Int32Rect Sized(int size) => Marks(ScreenSnapshot.Take(Arrow(inner.X + 15, inner.Y + 12, size)).Crop(inner)!, Colors.Lime);
        var (small, large) = (Sized(32), Sized(64));
        CheckArrow(large, 15, 12, "大きいカーソルの位置が違う");
        Check(large.Height > small.Height * 1.6 && large.Height < small.Height * 2.4, $"カーソルの大きさが変わらない: {small} → {large}");
        if (Environment.GetEnvironmentVariable("SCREENSHOOTER_UI_SHOT") is { Length: > 0 } dir2)
        {
            ImageFiles.SavePng(ScreenSnapshot.Take(Arrow(inner.X + 15, inner.Y + 12, 64)).Crop(inner)!, Path.Combine(dir2, "cursor64.png"));
            Console.WriteLine($"     現在のカーソル: {ScreenCursor.Current()}");
            using var sheet = new System.Drawing.Bitmap(880, 260);
            using (var g = System.Drawing.Graphics.FromImage(sheet))
            {
                g.Clear(System.Drawing.Color.LightSteelBlue);
                foreach (var shape in Enum.GetValues<CursorShape>())
                {
                    new ScreenCursor(shape, 40 + 105 * (int)shape, 40, 32).Draw(g, 0, 0);
                    new ScreenCursor(shape, 40 + 105 * (int)shape, 140, 96).Draw(g, 0, 0);
                }
            }
            sheet.Save(Path.Combine(dir2, "cursors.png"));
        }

        // 種類の見分けと、どの種類も指す位置に描かれること
        foreach (var (id, shape) in new[] { (32512, CursorShape.Arrow), (32649, CursorShape.Hand), (32513, CursorShape.Text), (32644, CursorShape.ResizeHorizontal), (32514, CursorShape.Arrow) })
            Check(ScreenCursor.ShapeOf(ScreenCursor.LoadCursor(IntPtr.Zero, id)) == shape, $"カーソルの種類が違う: {id}");
        foreach (var shape in Enum.GetValues<CursorShape>())
        {
            var m = Marks(ScreenSnapshot.Take(new ScreenCursor(shape, inner.X + 60, inner.Y + 40, 32)).Crop(inner)!, Colors.Lime);
            Check(!m.IsEmpty && m.X <= 61 && m.X + m.Width >= 60 && m.Y <= 41 && m.Y + m.Height >= 40 && m.Width < 32 && m.Height < 32, $"{shape} の位置か大きさが違う: {m}");
        }

        // 一部が隠れたウィンドウ: 指しているウィンドウにだけ写る
        target.Content = new System.Windows.Shapes.Rectangle { Width = 6, Height = 6, Fill = Brushes.Black, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom };
        var cover = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ThemeMode = ThemeMode.None, ShowInTaskbar = false, ShowActivated = false, Topmost = true,
            Left = target.Left + 80, Top = target.Top, Width = 160, Height = 120, Background = Brushes.Red,
        };
        cover.Show();
        Settle();
        Int32Rect InWindow(ScreenCursor cursor)
        {
            var snap = ScreenSnapshot.Take(cursor);
            var image = snap.CropWindow(snap.Windows.Single(x => x.Handle == handle))!;
            return Marks(new CroppedBitmap(image, new Int32Rect(10, 10, image.PixelWidth - 20, image.PixelHeight - 30)), Colors.Lime);
        }
        CheckArrow(InWindow(Arrow(bounds.X + 20, bounds.Y + 25)), 10, 15, "隠れたウィンドウのカーソルの位置が違う");
        var other = InWindow(Arrow(bounds.X + bounds.Width - 40, bounds.Y + 25));
        Check(other.IsEmpty, "手前の別ウィンドウを指すカーソルが写った: " + other);
        cover.Close();
        target.Close();
    }

    /// <summary>Application は1つのプロセスに1つしか作れない。</summary>
    internal static void StartApplication() => _ = Application.Current ?? new Application { ThemeMode = ThemeMode.Light, ShutdownMode = ShutdownMode.OnExplicitShutdown };

    internal static void WaitFor(Func<bool> done, int milliseconds)
    {
        var until = DateTime.UtcNow.AddMilliseconds(milliseconds);
        while (!done() && DateTime.UtcNow < until) { Pump(); Thread.Sleep(10); }
    }

    internal static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => frame.Continue = false);
        Dispatcher.PushFrame(frame);
    }

    internal static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t) yield return t;
            foreach (var x in Descendants<T>(c)) yield return x;
        }
    }

    internal static void Shot(Window w, string name)
    {
        if (Environment.GetEnvironmentVariable("SCREENSHOOTER_UI_SHOT") is not { Length: > 0 } dir) return;
        Directory.CreateDirectory(dir);
        var content = (FrameworkElement)w.Content;
        var rtb = new RenderTargetBitmap((int)content.ActualWidth, (int)content.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(content);
        ImageFiles.SavePng(rtb, Path.Combine(dir, name + ".png"));
    }
}