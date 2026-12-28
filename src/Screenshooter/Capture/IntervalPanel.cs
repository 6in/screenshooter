using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace Screenshooter.Capture;

/// <summary>インターバル撮影の枚数と残り時間。クリックで撮影を終える。画像には写り込まない。</summary>
internal sealed class IntervalPanel : CornerWindow
{
    private readonly TextBlock _count = new() { FontSize = 30, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
    private readonly TextBlock _next = Line(), _left = Line();

    /// <summary>クリックされたか、閉じられた。</summary>
    public bool Stopped { get; private set; }

    /// <summary>画面の取得から除外できた。できなければ、撮る瞬間だけ隠す必要がある。</summary>
    public bool Excluded { get; private set; }

    public IntervalPanel(bool hasEnd) : base("Screenshooter インターバル撮影", 200, hasEnd ? 142 : 122)
    {
        _left.Visibility = hasEnd ? Visibility.Visible : Visibility.Collapsed;
        var stop = Line();
        stop.Text = "クリックで終了";
        stop.Margin = new Thickness(0, 6, 0, 0);
        _count.HorizontalAlignment = HorizontalAlignment.Center;
        Content = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(24, 28, 36)),
            Child = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _count, _next, _left, stop } },
        };
        SourceInitialized += (_, _) => Excluded = NativeMethods.SetWindowDisplayAffinity(new WindowInteropHelper(this).Handle, NativeMethods.WDA_EXCLUDEFROMCAPTURE);
        MouseLeftButtonUp += (_, _) => Stopped = true;
        Closed += (_, _) => Stopped = true;
    }

    /// <param name="left">終わるまでの時間。指定がなければ null。</param>
    public void Update(int count, TimeSpan next, TimeSpan? left)
    {
        _count.Text = $"{count} 枚";
        _next.Text = $"次の撮影まで {Math.Max(1, (int)Math.Ceiling(next.TotalSeconds))} 秒";
        if (left is { } t) _left.Text = $"残り {TimeSpan.FromSeconds(Math.Max(0, Math.Ceiling(t.TotalSeconds))):m\\:ss}";
    }

    private static TextBlock Line() => new() { Foreground = Brushes.LightGray, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0) };
}
