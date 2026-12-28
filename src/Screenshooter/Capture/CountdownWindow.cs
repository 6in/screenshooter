using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Screenshooter.Capture;

/// <summary>
/// 撮影までの残り秒数を画面の右下に表示する。
/// 開いているメニューなどを閉じさせないよう、操作中のアプリからフォーカスを奪わない。
/// </summary>
internal sealed class CountdownWindow : CornerWindow
{
    private readonly TaskCompletionSource<bool> _done = new();
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly DateTime _end;
    private readonly TextBlock _number = new()
    {
        FontSize = 54, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center,
    };

    /// <summary>時間が来たら true、中止されたら false。</summary>
    public Task<bool> Result => _done.Task;

    public CountdownWindow(TimeSpan delay) : base("Screenshooter タイマー", 170, 124)
    {
        _end = DateTime.UtcNow + delay;
        Content = new Border { Background = new SolidColorBrush(Color.FromRgb(24, 28, 36)), Child = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                _number,
                new TextBlock { Text = "クリックで中止", Foreground = Brushes.LightGray, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center },
            },
        } };
        UpdateNumber();

        MouseLeftButtonUp += (_, _) => Finish(false);
        Closed += (_, _) => Finish(false);
        _timer.Tick += (_, _) =>
        {
            if (DateTime.UtcNow >= _end) Finish(true);
            else UpdateNumber();
        };
        _timer.Start();
    }

    /// <summary>残り時間を待たずに撮影へ進む。</summary>
    public void SkipToEnd() => Finish(true);

    private void UpdateNumber() => _number.Text = Math.Max(1, (int)Math.Ceiling((_end - DateTime.UtcNow).TotalSeconds)).ToString();

    private void Finish(bool completed)
    {
        if (!_done.TrySetResult(completed)) return;
        _timer.Stop();
        Close();
    }
}
