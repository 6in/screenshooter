using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Screenshooter.Editing;

namespace Screenshooter.Views;

/// <summary>タブの再生。開いているタブを一定の間隔で切り替え、簡単なアニメーションとして見せる。</summary>
public partial class MainWindow
{
    private static readonly double[] PlaybackChoices = [0.5, 1, 2, 3, 5];

    private readonly DispatcherTimer _playTimer = new(DispatcherPriority.Input);
    /// <summary>再生のために読み込んだ画像。止めたら手放し、開いているだけのタブがメモリを使い続けないようにする。</summary>
    private readonly HashSet<EditorSession> _playLoaded = [];
    private readonly List<MenuItem> _playSpeeds = [];
    /// <summary>交互に表示する2つのタブ。すべてのタブを表示するときは null。</summary>
    private EditorSession[]? _playPair;
    private EditorSession? _playShown;

    internal bool IsPlaying => _playShown != null;

    private void InitPlayback()
    {
        _playTimer.Tick += (_, _) => PlayNext();
        var menu = PlayButton.ContextMenu;
        void Add(string text, string key, bool pair)
        {
            var item = new MenuItem { Header = text, InputGestureText = key };
            item.Click += (_, _) => StartPlayback(pair);
            menu.Items.Add(item);
        }
        Add("すべてのタブを順に表示", "F5", false);
        Add("このタブと次のタブを交互に表示", "Shift+F5", true);
        menu.Items.Add(new Separator());
        foreach (var seconds in PlaybackChoices)
        {
            var item = new MenuItem { Header = $"{seconds}秒ごとに切り替え", Tag = seconds, IsCheckable = true, StaysOpenOnClick = true };
            item.Click += (_, _) =>
            {
                _settings.PlaybackSeconds = seconds;
                SaveSettings();
                UpdatePlaybackMenu();
            };
            _playSpeeds.Add(item);
            menu.Items.Add(item);
        }
    }

    private void UpdatePlaybackMenu()
    {
        foreach (var item in _playSpeeds)
        {
            item.IsChecked = (double)item.Tag == _settings.PlaybackSeconds;
            item.FontWeight = item.IsChecked ? FontWeights.SemiBold : FontWeights.Normal;
        }
    }

    private void Play_Click(object sender, RoutedEventArgs e)
    {
        if (IsPlaying) { StopPlayback(); return; }
        UpdatePlaybackMenu();
        PlayButton.ContextMenu.PlacementTarget = PlayButton;
        PlayButton.ContextMenu.Placement = PlacementMode.Bottom;
        PlayButton.ContextMenu.IsOpen = true;
    }

    /// <param name="pair">表示中のタブと次のタブだけを切り替えるか。</param>
    internal void StartPlayback(bool pair)
    {
        StopPlayback();
        if (_capturing || OwnedWindows.Count > 0 || _current is not { } current || Tabs.ItemsSource is not IList<EditorSession> tabs) return;
        if (tabs.Count < 2) { Notify("再生するには、タブを2つ以上開いてください。", false); return; }
        Editor.CommitText();
        Editor.Canvas.AbortGesture();
        _playPair = pair ? [current, tabs[(tabs.IndexOf(current) + 1) % tabs.Count]] : null;
        PlayIcon.Text = "\uE71A";
        AutomationProperties.SetName(PlayButton, "停止");
        PlayButton.ToolTip = "停止 (Esc)";
        ShowPlayed(pair ? current : tabs[0]);
    }

    private void PlayNext()
    {
        _playTimer.Stop(); // 読み込みに時間がかかっても、次の切り替えがたまらないようにする
        if (_playShown is not { } shown) return;
        // 利用者がほかのことを始めていたら、画像を切り替えない
        if (!IsVisible || WindowState == WindowState.Minimized || OwnedWindows.Count > 0 || Tabs.SelectedItem != shown
            || Tabs.ItemsSource is not IList<EditorSession> tabs || tabs.Count < 2 || _playPair?.All(tabs.Contains) == false)
        {
            StopPlayback();
            return;
        }
        ShowPlayed(_playPair != null ? _playPair[shown == _playPair[0] ? 1 : 0] : tabs[(tabs.IndexOf(shown) + 1) % tabs.Count]);
    }

    private void ShowPlayed(EditorSession s)
    {
        _playShown = s;
        if (!s.IsImageLoaded) _playLoaded.Add(s);
        s.Selected = null; // 枠やハンドルを見せない
        Tabs.SelectedItem = s;
        if (_current != s) { StopPlayback(); return; } // 画像を読み込めなかった
        Tabs.ScrollIntoView(s);
        var list = _playPair ?? (IList<EditorSession>)Tabs.ItemsSource;
        Status.Text = $"再生中 {list.IndexOf(s) + 1} / {list.Count}　Esc かクリックで停止";
        _playTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(_settings.PlaybackSeconds, 0.05, 60));
        _playTimer.Start();
    }

    private void StopPlayback()
    {
        if (!IsPlaying) return;
        _playTimer.Stop();
        _playShown = null;
        _playPair = null;
        foreach (var s in _playLoaded.Where(s => s != _current)) s.ReleaseImage();
        _playLoaded.Clear();
        PlayIcon.Text = "\uE768";
        AutomationProperties.SetName(PlayButton, "再生");
        PlayButton.ToolTip = PlayTip;
        Status.Text = "";
    }

    private const string PlayTip = "再生 (F5)　開いているタブを自動で切り替えて表示";

    /// <summary>再生中のキーは止めるためだけに使い、切り替わる途中の画像を編集させない。</summary>
    private bool PlaybackKey(KeyEventArgs e)
    {
        if (IsPlaying)
        {
            if (e.Key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System) return false;
            StopPlayback();
            return true;
        }
        if (e.Key != Key.F5 || Keyboard.Modifiers is not (ModifierKeys.None or ModifierKeys.Shift)) return false;
        if (!e.IsRepeat) StartPlayback(Keyboard.Modifiers == ModifierKeys.Shift);
        return true;
    }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseDown(e);
        if (!IsPlaying || IsInside(e.OriginalSource, PlayButton)) return; // ボタンは、押し終えたときに止める
        StopPlayback();
        // 画像の上では、止めるだけにする。ほかのボタンやタブは、そのまま働かせる
        if (IsInside(e.OriginalSource, Editor)) e.Handled = true;
    }

    private static bool IsInside(object source, DependencyObject parent)
    {
        for (var d = source as DependencyObject; d != null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d == parent) return true;
        return false;
    }
}
