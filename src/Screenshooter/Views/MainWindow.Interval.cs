using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Screenshooter.Capture;
using Screenshooter.Services;
using CaptureMode = Screenshooter.Capture.CaptureMode;
using Forms = System.Windows.Forms;

namespace Screenshooter.Views;

/// <summary>インターバル撮影。撮っている間は一時フォルダにため、終わってから選んだものだけをプロジェクトに加える。</summary>
public partial class MainWindow
{
    private IntervalRecorder? _recorder;
    private readonly MenuItem _pendingMenu = new() { Header = "撮り終えた画像を選ぶ…" };

    /// <summary>撮る間隔。テストでは短くする。</summary>
    internal Func<int, TimeSpan> IntervalLength { get; set; } = s => TimeSpan.FromSeconds(s);

    /// <summary>選ぶ画面を表示する処理。テストでは、操作を代わりに行うものに差し替える。</summary>
    internal Action<IntervalReviewDialog> ShowReview { get; set; } = d => d.ShowDialog();

    private void AddIntervalMenu(Forms.ToolStripMenuItem tray)
    {
        tray.DropDownItems.Add(new Forms.ToolStripSeparator());
        tray.DropDownItems.Add("一定間隔で撮影…", null, (_, _) => AskInterval());
        var item = new MenuItem { Header = "一定間隔で撮影…" };
        item.Click += (_, _) => AskInterval();
        _pendingMenu.Click += (_, _) => ReviewPending();
        TimerButton.ContextMenu.Items.Add(new Separator());
        TimerButton.ContextMenu.Items.Add(item);
        TimerButton.ContextMenu.Items.Add(_pendingMenu);
    }

    private void UpdateIntervalMenu() => _pendingMenu.Visibility = !_capturing && IntervalSession.FindPending() != null ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>前回選び終えていない画像があれば、編集画面を初めて開いたときに選んでもらう。</summary>
    internal void ResumeIntervalWhenShown()
    {
        void Shown(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (!IsVisible) return;
            IsVisibleChanged -= Shown;
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, ReviewPending);
        }
        IsVisibleChanged += Shown;
    }

    private void ReviewPending()
    {
        if (_capturing || OwnedWindows.Count > 0 || !IsVisible) return;
        if (IntervalSession.FindPending() is { } s) Review(s, "選び終えていない画像があります。");
    }

    private void AskInterval()
    {
        if (_capturing || OwnedWindows.Count > 0) return;
        ShowToFront();
        if (IntervalSession.FindPending() is { } left)
        {
            var answer = MessageBox.Show(this, $"前回撮った画像が{left.Shots.Count}枚、選び終えないまま残っています。先に選びますか？\n\n「いいえ」を押すと、残っている画像を消して、新しく撮影します。元には戻せません。",
                "Screenshooter", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Yes);
            if (answer == MessageBoxResult.Yes) Review(left, null);
            if (answer != MessageBoxResult.No) return;
            try { left.Delete(); }
            catch (Exception ex) when (IsFileError(ex)) { Error("残っている画像を消せません。\n\n" + ex.Message); return; }
        }
        var d = new IntervalDialog(this, _settings);
        if (d.ShowDialog() != true) return;
        d.Remember(_settings);
        SaveSettings();
        _ = RecordAsync(d.Mode, d.Seconds, d.Minutes);
    }

    /// <param name="minutes">撮り続ける分数。0 は指定なし。</param>
    internal async Task RecordAsync(CaptureMode mode, int seconds, int minutes)
    {
        if (_capturing || CurrentProject is not { } project) return;
        StopPlayback();
        _capturing = true;
        IntervalSession? session = null;
        var end = IntervalEnd.Stopped;
        try
        {
            Editor.CommitText();
            Editor.Canvas.AbortGesture();
            Hide();
            await Task.Delay(250); // 画面から消えるのを待つ
            if (await SelectArea(mode, seconds) is not { } selected) return;
            if (selected.Window != IntPtr.Zero) NativeMethods.SetForegroundWindow(selected.Window);

            session = IntervalSession.Create(project.Name, selected.Title);
            _recorder = new IntervalRecorder(selected, session, IntervalLength(seconds), minutes > 0 ? TimeSpan.FromMinutes(minutes) : null, ReadCursor);
            end = await _recorder.RunAsync();
        }
        catch (Exception ex)
        {
            Error("撮影を続けられませんでした。\n\n" + ex.Message);
        }
        finally
        {
            _recorder = null;
            _capturing = false;
            // アプリの終了で止まったときは、次に起動したときに選んでもらう
            if (!_exiting && !Dispatcher.HasShutdownStarted) ShowToFront();
        }
        if (session == null || _exiting || Dispatcher.HasShutdownStarted) return;
        var reason = end switch
        {
            IntervalEnd.TimeUp => $"{minutes}分たったので、撮影を終えました。",
            IntervalEnd.Full => $"{IntervalRecorder.MaxShots}枚に達したので、撮影を終えました。",
            IntervalEnd.WindowClosed => "選んだウィンドウが閉じられたので、撮影を終えました。",
            IntervalEnd.DiskFull => "ディスクの空きが少ないので、撮影を終えました。",
            IntervalEnd.SaveFailed => "画像を保存できなくなったので、撮影を終えました。",
            _ => null,
        };
        if (session.Shots.Count > 0) { Review(session, reason); return; }
        try { session.Delete(); }
        catch (Exception ex) when (IsFileError(ex)) { }
        Notify((reason ?? "撮影を終えました。") + "画像は1枚も撮っていません。", false);
    }

    private void Review(IntervalSession session, string? reason)
    {
        var d = new IntervalReviewDialog(this, session, _projects, CurrentProject, _settings, reason, new ReviewActions(
            n => _store.ValidateProjectName(n),
            n => { var p = _store.CreateProject(n); _projects.Add(p); return p; },
            (project, shot, image) => AddShotAsync(session, project, shot, image)));
        ShowReview(d);
        SaveSettings();
        if (d.Added.Count == 0)
        {
            if (!d.Discarded) Notify("画像は残してあります。「タイマー」のメニューから選べます。");
            else Notify("撮った画像を破棄しました。");
            return;
        }

        var target = d.Added[0].Project;
        if (target != CurrentProject) ProjectList.SelectedItem = target;
        else ReloadEntries(target);
        if (_entries.FirstOrDefault(x => x.Id == d.Added[0].Id) is { } first) OpenEntry(first);
        Notify($"「{target.Name}」に{d.Added.Count}枚を追加しました。");
    }

    private async Task<CaptureEntry> AddShotAsync(IntervalSession session, Project project, IntervalShot shot, System.Windows.Media.Imaging.BitmapSource image)
    {
        // 同じウィンドウの画像が並ぶので、見分けられるよう時刻を添える
        var title = string.IsNullOrWhiteSpace(session.Title) ? null : $"{session.Title.Trim()} {shot.Time:HH.mm.ss}";
        var entry = await Task.Run(() => _store.CreateCapture(project, image, title, takenAt: shot.Time));
        var s = NewSession(entry);
        _ = s.BaseImage; // 読み込んでから保存すると、サムネイルも作られる
        s.Save();
        return entry;
    }
}
