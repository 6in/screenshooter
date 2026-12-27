using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace Screenshooter.Capture;

/// <summary>
/// 撮影までの残り秒数を画面の右下に表示する。
/// 開いているメニューなどを閉じさせないよう、操作中のアプリからフォーカスを奪わない。
/// </summary>
internal sealed class CountdownWindow : Window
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

    public CountdownWindow(TimeSpan delay)
    {
        _end = DateTime.UtcNow + delay;
        Title = "Screenshooter タイマー";
        ThemeMode = ThemeMode.None;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        Topmost = true;
        Width = 170;
        Height = 124;
        Cursor = Cursors.Hand;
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

        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            SetWindowLong(h, NativeMethods.GWL_EXSTYLE, NativeMethods.GetWindowLong(h, NativeMethods.GWL_EXSTYLE) | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
            Place();
        };
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(Place);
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

    private void Place()
    {
        var h = new WindowInteropHelper(this).Handle;
        if (h == IntPtr.Zero) return;
        var area = Forms.Screen.FromPoint(Forms.Cursor.Position).WorkingArea;
        double k = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int w = (int)(Width * k), ht = (int)(Height * k), gap = (int)(24 * k);
        NativeMethods.SetWindowPos(h, IntPtr.Zero, area.Right - w - gap, area.Bottom - ht - gap, w, ht,
            NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
    }

    private const int WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;

    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hwnd, int index, int value);
}
