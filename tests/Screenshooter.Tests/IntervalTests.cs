using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Screenshooter.Capture;
using Screenshooter.Editing;
using Screenshooter.Models;
using Screenshooter.Services;
using Screenshooter.Views;
using CaptureMode = Screenshooter.Capture.CaptureMode;

namespace Screenshooter.Tests;

/// <summary>インターバル撮影のうち、画面を使わないもの。</summary>
internal static partial class Program
{
    /// <summary>画像の一部を塗る。</summary>
    internal static BitmapSource Paint(BitmapSource image, Color c, params Int32Rect[] areas)
    {
        var px = Px(image);
        foreach (var r in areas)
            for (int y = r.Y; y < r.Y + r.Height; y++)
                for (int x = r.X; x < r.X + r.Width; x++)
                {
                    int i = (y * image.PixelWidth + x) * 4;
                    (px[i], px[i + 1], px[i + 2]) = (c.B, c.G, c.R);
                }
        var b = BitmapSource.Create(image.PixelWidth, image.PixelHeight, 96, 96, PixelFormats.Bgr32, null, px, image.PixelWidth * 4);
        b.Freeze();
        return b;
    }

    private static void Diff()
    {
        BitmapSource Draw(int w, int h, params (int X, int Y, int W, int H, Brush Fill)[] boxes)
        {
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen())
            {
                dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, w, h));
                foreach (var b in boxes) dc.DrawRectangle(b.Fill, null, new Rect(b.X, b.Y, b.W, b.H));
            }
            var r = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            r.Render(v);
            r.Freeze();
            return r;
        }
        var plain = Draw(400, 300);
        Check(ImageDiff.Compare(plain, Draw(400, 300)) == null, "同じ画像に違いが出る");
        Check(ImageDiff.Compare(plain, Draw(400, 300, (0, 0, 400, 300, new SolidColorBrush(Color.FromRgb(245, 250, 255))))) == null, "ごく薄い色の違いを拾う");

        // 増えた黒は濃い赤、消えた黒は薄い赤、同じ部分は灰色
        var d = ImageDiff.Compare(Draw(400, 300, (20, 30, 40, 10, Brushes.Black), (200, 200, 50, 20, Brushes.Black)), Draw(400, 300, (200, 200, 50, 20, Brushes.Black), (300, 30, 7, 9, Brushes.Black)))!;
        Check(d.Regions.SequenceEqual([new Int32Rect(20, 30, 40, 10), new Int32Rect(300, 30, 7, 9)]), "範囲が違う: " + string.Join(" / ", d.Regions));
        Color gone = At(d.Image, 30, 35), added = At(d.Image, 303, 35), same = At(d.Image, 210, 210);
        Check(gone is { R: 255, G: 160, B: 160 } && added is { R: 170, G: 0, B: 0 } && same.R == same.G && same.G == same.B && same.R is > 100 and < 200 && At(d.Image, 0, 0) == Colors.White, $"色が違う: {gone} {added} {same}");

        // 大きさが違うときは、片方にしかない部分も違いになる
        d = ImageDiff.Compare(plain, Draw(420, 300))!;
        Check(d.Image is { PixelWidth: 420, PixelHeight: 300 } && d.Regions.Single() == new Int32Rect(400, 0, 20, 300), "広がった部分が違いにならない");
        d = ImageDiff.Compare(Draw(420, 300), Draw(400, 330))!;
        Check(d.Image is { PixelWidth: 420, PixelHeight: 330 } && At(d.Image, 410, 320) == Colors.White, "どちらにもない部分まで違いになる");

        // 細かな違いが多くても、枠を増やしすぎない
        var dots = Enumerable.Range(0, 400).Select(i => (i % 20 * 50, i / 20 * 50, 3, 3, (Brush)Brushes.Black)).ToArray();
        d = ImageDiff.Compare(Draw(1000, 1000), Draw(1000, 1000, dots))!;
        Check(d.Regions.Count is >= 1 and <= ImageDiff.MaxRegions, "枠が多すぎる: " + d.Regions.Count);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        ImageDiff.Compare(Solid(Colors.White, 3840, 2160), Noise(3840, 2160));
        Console.WriteLine($"     4K の比較: {clock.ElapsedMilliseconds} ミリ秒");
    }

    private static void ShotDuplicates()
    {
        var white = Solid(Colors.White, 400, 300);
        bool Same(BitmapSource a, BitmapSource b) => !ShotComparer.Differs(a, b) && !ShotComparer.Differs(b, a);
        Check(Same(white, Solid(Colors.White, 400, 300)), "同じ画像が重複にならない");
        Check(!Same(white, Solid(Colors.White, 401, 300)), "大きさの違う画像が重複になった");
        Check(Same(white, Paint(white, Colors.Black, new Int32Rect(50, 50, 2, 40))), "点滅する縦棒を無視しない");
        // クリックで縦棒の位置が移っただけ
        var caret = Paint(white, Colors.Black, new Int32Rect(50, 50, 2, 40));
        Check(Same(caret, Paint(white, Colors.Black, new Int32Rect(300, 200, 2, 40))), "縦棒の移動を無視しない");
        Check(Same(white, Paint(white, Color.FromRgb(245, 245, 245), new Int32Rect(50, 50, 200, 100))), "ごく薄い色の変化を無視しない");
        Check(!Same(white, Paint(white, Colors.Black, new Int32Rect(50, 50, 9, 9))), "チェックの印くらいの変化を見落とした");
        Check(!Same(white, Paint(white, Colors.Black, new Int32Rect(50, 50, 2, 200))), "長い線の変化を見落とした");
        // 縦棒と、離れた場所の小さな変化が同時にある
        Check(!Same(white, Paint(caret, Colors.Black, new Int32Rect(200, 100, 8, 8))), "縦棒と一緒に起きた変化を見落とした");
    }

    private static void IntervalFolder()
    {
        var before = Environment.GetEnvironmentVariable("SCREENSHOOTER_SETTINGS_DIR");
        Environment.SetEnvironmentVariable("SCREENSHOOTER_SETTINGS_DIR", Path.Combine(_temp, "interval-settings"));
        try
        {
            Check(IntervalSession.FindPending() == null, "撮っていないのに残りがある");
            var s = IntervalSession.Create("仕事", "窓");
            Check(IntervalSession.FindPending() == null && Directory.Exists(s.Folder), "撮り始めたばかりのフォルダを残りとみなすか、消した");
            var empty = s.Folder;
            s = IntervalSession.Create("仕事", "窓");
            Check(!Directory.Exists(empty), "空の一時フォルダが残る");
            var time = new DateTime(2026, 1, 2, 3, 4, 5, 678);
            var image = Noise(120, 90);
            s.Add(image, time, true, new ScreenCursor(CursorShape.Hand, 10, 20, 48));
            // 記録がほかのアプリに読まれている間も、待って保存する
            using (var held = File.OpenRead(Path.Combine(s.Folder, "session.json")))
            {
                var adding = Task.Run(() => s.Add(image, time.AddSeconds(3), false, null));
                Thread.Sleep(200);
                held.Dispose();
                adding.GetAwaiter().GetResult();
            }
            // 異常終了の後: ファイルから同じ内容を読み戻せる
            var again = IntervalSession.FindPending()!;
            Check(again.ProjectName == "仕事" && again.Title == "窓" && again.Shots.SequenceEqual(s.Shots) && again.Shots[0].Time == time, "読み戻した内容が違う");
            Check(SameRgb(Px(again.Load(again.Shots[0])), Px(image)), "保存した画像の画素が違う");
            // カーソルは、指した位置の近くだけを変える
            var drawn = Px(IntervalSession.DrawCursor(again.Load(again.Shots[0]), new ScreenCursor(CursorShape.Arrow, 60, 40, 24)));
            var plain = Px(image);
            int changed = 0;
            for (int i = 0; i < plain.Length; i += 4)
            {
                if (plain[i] == drawn[i] && plain[i + 1] == drawn[i + 1] && plain[i + 2] == drawn[i + 2]) continue;
                changed++;
                int x = i / 4 % 120, y = i / 4 / 120;
                Check(x is > 55 and < 90 && y is > 35 and < 70, $"カーソルから離れた画素が変わった: {x},{y}");
            }
            Check(changed > 50, "カーソルが描かれない");

            again.Remove(again.Shots[0]);
            Check(IntervalSession.FindPending()!.Shots.Single().File == "0002.png" && !File.Exists(Path.Combine(s.Folder, "0001.png")), "追加し終えた画像が残る");
            // 記録が壊れても、画像は見えないまま残らない
            File.WriteAllText(Path.Combine(s.Folder, "session.json"), "{");
            Check(IntervalSession.FindPending()!.Shots.Single().File == "0002.png", "記録が壊れると画像を見つけられない");
            IntervalSession.FindPending()!.Delete();
            Check(!Directory.Exists(s.Folder), "破棄しても残る");
        }
        finally { Environment.SetEnvironmentVariable("SCREENSHOOTER_SETTINGS_DIR", before); }
    }
}

/// <summary>インターバル撮影の通しの確認。画面の隅の小さな的を実際に撮る。</summary>
internal static class IntervalTest
{
    private static void Check(bool ok, string what) => Program.Check(ok, what);

    public static void Run()
    {
        Environment.SetEnvironmentVariable("SCREENSHOOTER_SETTINGS_DIR", Path.Combine(Program._temp, "interval-ui-settings"));
        var root = Path.Combine(Program._temp, "interval-ui-data");
        var store = new ProjectStore(root);
        store.CreateCapture(store.LoadProjects()[0], Program.Noise(), "前からある画像");
        UiTest.StartApplication();
        // 同時に動かすほかのテストや、起動中のアプリとぶつからないキーにする
        var settings = new AppSettings { RootFolder = root, RegionHotkey = "Ctrl+Alt+Shift+F21", WindowHotkey = "Ctrl+Alt+Shift+F22", ScreenHotkey = "Ctrl+Alt+Shift+F19" };
        var w = new MainWindow(settings) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            w.Show();
            UiTest.Pump();
            Steps(w, settings, store);
        }
        finally { w.DisposeServices(); w.Hide(); }
    }

    private static void Steps(MainWindow w, AppSettings settings, ProjectStore store)
    {
        var target = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ThemeMode = ThemeMode.None, ShowInTaskbar = false, ShowActivated = false, Topmost = true,
            Left = 440, Top = 40, Width = 160, Height = 120, Background = Brushes.Red, Title = "的",
        };
        target.Show();
        UiTest.Pump();
        var handle = new WindowInteropHelper(target).Handle;
        var bounds = ScreenSnapshot.CurrentArea(new CaptureResult(Program.Noise(), null, default, handle))!.Value;
        var byWindow = new CaptureResult(Program.Noise(), "的", bounds, handle);
        IntervalPanel? Panel() => Application.Current.Windows.OfType<IntervalPanel>().FirstOrDefault();
        void Color(Brush b) { target.Background = b; UiTest.WaitFor(() => false, 150); }

        Recorder(target, byWindow, Panel);

        // 通し: 撮る → 重複を外す → 新しいプロジェクトに、撮った時刻で追加する
        settings.IntervalKeepsDuplicates = false;
        w.IntervalLength = _ => TimeSpan.FromMilliseconds(700);
        w.SelectArea = (_, _) => Task.FromResult<CaptureResult?>(byWindow);
        IntervalReviewDialog? shown = null;
        w.ShowReview = d => shown = Open(d);
        var project = (Project)((ListBox)w.FindName("ProjectList")).SelectedItem;
        int before = store.LoadEntries(project).Count;
        var started = DateTime.Now;
        Color(Brushes.Red);
        var run = w.RecordAsync(CaptureMode.Window, 3, 0);
        UiTest.WaitFor(() => Panel() != null, 3000);
        Check(Panel() != null && !w.IsVisible, "撮影中の表示が出ない");
        int Shots() => IntervalSession.FindPending()?.Shots.Count ?? 0;
        UiTest.WaitFor(() => Shots() >= 2, 5000);
        UiTest.Shot(Panel()!, "interval-panel");
        Check(store.LoadEntries(project).Count == before, "撮影中の画像がプロジェクトに見える");
        Color(Brushes.Blue);
        int n = Shots();
        UiTest.WaitFor(() => Shots() >= n + 2, 5000);
        Panel()!.Close();
        UiTest.WaitFor(() => run.IsCompleted, 3000);
        Check(run.IsCompletedSuccessfully && shown != null && w.IsVisible, "終わっても選ぶ画面が出ない: " + run.Exception);

        // 「あとで選ぶ」では残り、もう一度開ける
        shown!.Close();
        Check(IntervalSession.FindPending() != null, "閉じただけで画像が消えた");
        var session = IntervalSession.FindPending()!;
        var times = session.Shots.Select(x => x.Time).ToList();
        Check(times.SequenceEqual(times.Order()) && times[0] > started, "撮影した時刻が違う");

        int added = 0;
        IntervalReviewDialog Dialog(Func<Project, IntervalShot, BitmapSource, Task<CaptureEntry>>? add = null) => Open(new IntervalReviewDialog(w, IntervalSession.FindPending()!, store.LoadProjects(), project, settings, null,
            new ReviewActions(n => store.ValidateProjectName(n), store.CreateProject, add ?? ((p, s, i) => { added++; return Task.FromResult(store.CreateCapture(p, i, "的", takenAt: s.Time)); }))));
        var d = Dialog();
        UiTest.WaitFor(() => d.Analysis.IsCompleted, 10000);
        var kept = d.Items.Where(x => x.Included).ToList();
        Check(d.Items.Count == session.Shots.Count && kept.Count is 2 && d.Items.All(x => x.Included != x.Duplicate), $"重複だけが外れない: {kept.Count}/{d.Items.Count}");
        d.KeepDuplicates = true;
        Check(d.Items.All(x => x.Included), "「重複も含める」で全部にチェックが付かない");
        d.KeepDuplicates = false;
        d.HideDuplicates = true;
        Check(d.List.Items.Count == 2 && d.Items.Count(x => x.Included) == 2, "重複を隠せない");
        d.HideDuplicates = false;
        d.List.SelectedIndex = 1;
        UiTest.WaitFor(() => d.Preview.Source != null, 3000);
        Check(d.Preview.Source is BitmapSource { PixelWidth: var pw } && pw == bounds.Width, "選んだ画像が拡大されない");
        UiTest.Shot(d, "interval-review");

        d.SelectTarget(null, "だめ/な名前");
        var adding = d.AddAsync();
        Check(adding.IsCompleted && d.IsVisible && added == 0, "使えない名前で追加した");
        d.SelectTarget(null, "手順の撮影");
        adding = d.AddAsync();
        UiTest.WaitFor(() => adding.IsCompleted, 5000);
        Check(adding.IsCompletedSuccessfully && !d.IsVisible && added == 2 && IntervalSession.FindPending() == null, $"追加後に閉じないか、一時フォルダが残る: {added} {string.Join(" / ", UiTest.Descendants<TextBlock>(d).Where(x => x.Foreground == Brushes.Firebrick).Select(x => x.Text))}");
        var made = store.LoadEntries(store.LoadProjects().Single(p => p.Name == "手順の撮影"));
        Check(made.Select(x => x.CreatedAt).Order().SequenceEqual(kept.Select(x => x.Shot.Time)), "実際に撮った時刻で追加されない");

        // 本体を通した追加: 一覧に並び、最初の1枚だけがタブで開く
        Ready(3);
        var tabs = (ListBox)w.FindName("Tabs");
        int open = tabs.Items.Count, entries = store.LoadEntries(project).Count;
        w.ShowReview = x =>
        {
            Open(x);
            UiTest.WaitFor(() => x.Analysis.IsCompleted, 10000);
            var t = x.AddAsync();
            UiTest.WaitFor(() => t.IsCompleted, 5000);
        };
        var menu = ((Button)w.FindName("TimerButton")).ContextMenu!;
        ((MenuItem)menu.Items[^1]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        UiTest.Pump();
        var view = (EditorView)w.FindName("Editor");
        var firstOfThree = store.LoadEntries(project).Where(x => x.Title.StartsWith("的 01.00")).OrderBy(x => x.CreatedAt).ToList();
        Check(firstOfThree.Count == 3 && store.LoadEntries(project).Count == entries + 3 && firstOfThree.All(x => File.Exists(x.ThumbnailPath)), $"本体から追加できない: {firstOfThree.Count}");
        Check(tabs.Items.Count == open + 1 && view.Session!.Entry.Id == firstOfThree[0].Id, "最初の1枚だけがタブで開かない");
        Check(((ListBox)w.FindName("EntryList")).Items.Count == entries + 3, "一覧に出ない");

        // 途中で失敗したら、残りだけを続けられる
        Ready(3);
        int tries = 0;
        d = Dialog((p, s, i) => ++tries == 2 ? throw new IOException("失敗") : Task.FromResult(store.CreateCapture(p, i, takenAt: s.Time)));
        UiTest.WaitFor(() => d.Analysis.IsCompleted, 10000);
        adding = d.AddAsync();
        UiTest.WaitFor(() => adding.IsCompleted, 5000);
        Check(d.IsVisible && d.Added.Count == 1 && d.Items.Count == 2 && IntervalSession.FindPending()!.Shots.Count == 2, "失敗したときに残りが正しくない");
        adding = d.AddAsync();
        UiTest.WaitFor(() => adding.IsCompleted, 5000);
        Check(!d.IsVisible && d.Added.Count == 3 && IntervalSession.FindPending() == null, "失敗の後に続けられない");

        // 破棄: 尋ねて、はいのときだけ消す
        Ready(1);
        d = Dialog();
        UiTest.WaitFor(() => d.Analysis.IsCompleted, 10000);
        d.ConfirmDiscard = () => false;
        d.Discard();
        Check(d.IsVisible && IntervalSession.FindPending() != null, "取り消したのに破棄した");
        d.ConfirmDiscard = () => true;
        d.Discard();
        Check(!d.IsVisible && d.Discarded && IntervalSession.FindPending() == null, "破棄できない");

        var ask = new IntervalDialog(w, new AppSettings { IntervalSeconds = 7, IntervalMinutes = 5, IntervalMode = CaptureMode.Window }) { ShowActivated = false };
        ask.Show();
        UiTest.Pump();
        Check(ask is { Seconds: 3, Minutes: 5, Mode: CaptureMode.Window }, "前回の選択が戻らない");
        UiTest.Shot(ask, "interval-dialog");
        ask.Close();
        target.Close();

        void Ready(int count)
        {
            var s = IntervalSession.Create(project.Name, "的");
            for (int i = 0; i < count; i++)
                s.Add(Program.Paint(Program.Noise(300, 200), Colors.White, new Int32Rect(i * 60, 20, 50, 50)), new DateTime(2026, 1, 2, 1, 0, i), false, null);
        }
    }

    private static IntervalReviewDialog Open(IntervalReviewDialog d)
    {
        d.ShowActivated = false;
        d.Show();
        UiTest.Pump();
        return d;
    }

    /// <summary>撮る部分だけを直接動かす。</summary>
    private static void Recorder(Window target, CaptureResult selected, Func<IntervalPanel?> panel)
    {
        (IntervalRecorder, IntervalSession, Task<IntervalEnd>) Start(CaptureResult what, double interval, double? seconds = null, Action<IntervalRecorder>? setup = null, ScreenCursor? cursor = null)
        {
            var s = IntervalSession.Create("a", null);
            var r = new IntervalRecorder(what, s, TimeSpan.FromSeconds(interval), seconds is { } x ? TimeSpan.FromSeconds(x) : null, () => cursor);
            setup?.Invoke(r);
            return (r, s, r.RunAsync());
        }
        void Ends(Task<IntervalEnd> run, IntervalEnd expected, int wait = 5000)
        {
            UiTest.WaitFor(() => run.IsCompleted, wait);
            Check(run.IsCompleted && run.Result == expected, $"{expected} で終わらない: {(run.IsCompleted ? run.Result : "続いている")}");
            Check(panel() == null && !Application.Current.Windows.OfType<AreaFrame>().Any(), "終わっても表示が残る");
        }

        // 時間の指定。最後の回も撮ってから終わる
        var (_, s, run) = Start(selected, 0.5, 1.5);
        Ends(run, IntervalEnd.TimeUp);
        Check(s.Shots.Count == 3, $"1.5秒を0.5秒ごとで {s.Shots.Count} 枚");
        s.Delete();

        // 撮影中の表示を範囲に重ねても写らない。カーソルの位置は、画像の左上から
        var area = selected.Area;
        (_, s, run) = Start(selected, 0.6, 1.3, cursor: new ScreenCursor(CursorShape.Hand, area.X + 30, area.Y + 40, 32));
        var h = new WindowInteropHelper(panel()!).Handle;
        NativeMethods.SetWindowPos(h, IntPtr.Zero, area.X, area.Y, area.Width, area.Height, NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
        Console.WriteLine($"     撮影から除外: {panel()!.Excluded}");
        Ends(run, IntervalEnd.TimeUp);
        foreach (var x in s.Shots)
        {
            var px = new byte[area.Width * area.Height * 4];
            ImageProcessor.ToBgr32(s.Load(x)).CopyPixels(px, area.Width * 4, 0);
            int c = (area.Height / 2 * area.Width + area.Width / 2) * 4;
            Check(px[c] == 0 && px[c + 1] == 0 && px[c + 2] == 255, "撮影中の表示が写り込んだ");
            Check(x.Cursor is { X: 30, Y: 40 }, "カーソルの位置が違う: " + x.Cursor);
        }
        s.Delete();

        // キーを押すとすぐ撮り、間隔を数え直す
        IntervalRecorder r;
        (r, s, run) = Start(selected, 1.2);
        UiTest.WaitFor(() => false, 700);
        r.ShootNow();
        UiTest.WaitFor(() => s.Shots.Count == 1, 1000);
        Check(s.Shots.Count == 1 && s.Shots[0].Manual, "キーですぐに撮れない");
        UiTest.WaitFor(() => false, 700); // 数え直さなければ、ここまでに2枚目を撮る
        Check(s.Shots.Count == 1, "間隔を数え直さない");
        UiTest.WaitFor(() => s.Shots.Count == 2, 2000);
        Check(s.Shots.Count == 2 && !s.Shots[1].Manual, "キーの後に続かない");
        // 最小化中は待ち、戻すと続ける
        target.WindowState = WindowState.Minimized;
        UiTest.WaitFor(() => false, 1600);
        int n = s.Shots.Count;
        Check(n == 2 && !run.IsCompleted, "最小化中に撮ったか、終わった: " + n);
        target.WindowState = WindowState.Normal;
        UiTest.WaitFor(() => s.Shots.Count > n, 3000);
        Check(s.Shots.Count > n, "元に戻しても続かない");
        panel()!.Close();
        Ends(run, IntervalEnd.Stopped);
        s.Delete();

        (_, s, run) = Start(selected, 0.2, setup: x => x.Limit = 2);
        Ends(run, IntervalEnd.Full);
        Check(s.Shots.Count == 2, "上限の枚数が違う");
        s.Delete();

        (_, s, run) = Start(selected, 0.2, setup: x => x.FreeBytes = () => 1000);
        Ends(run, IntervalEnd.DiskFull);
        s.Delete();

        (_, s, run) = Start(selected, 0.3);
        UiTest.WaitFor(() => s.Shots.Count > 0, 3000);
        // 記録の保存と重なると、Directory.Delete はエラーを出さずにフォルダを残す。消えるまで繰り返す
        UiTest.WaitFor(() =>
        {
            try { if (Directory.Exists(s.Folder)) Directory.Delete(s.Folder, true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return !Directory.Exists(s.Folder);
        }, 3000);
        Ends(run, IntervalEnd.SaveFailed);

        var other = new Window { WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false, Left = 440, Top = 200, Width = 120, Height = 80 };
        other.Show();
        UiTest.Pump();
        (_, s, run) = Start(selected with { Window = new WindowInteropHelper(other).Handle }, 0.3);
        UiTest.WaitFor(() => s.Shots.Count > 0, 3000);
        other.Close();
        Ends(run, IntervalEnd.WindowClosed);
        Check(s.Shots.Count > 0, "閉じる前の画像が残らない");
        s.Delete();
    }
}
