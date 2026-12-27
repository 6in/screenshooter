using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Screenshooter.Capture;

/// <summary>これから撮影する範囲を囲む枠。範囲の外側に描き、マウス操作は下のアプリへ通す。</summary>
internal sealed class AreaFrame : Window
{
    private const int Gap = 4; // 物理ピクセル。この幅の内側に枠を描く
    private readonly Func<Int32Rect?> _area;
    private readonly Border _border = new() { BorderBrush = new SolidColorBrush(Color.FromRgb(255, 87, 34)) };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(100) };

    /// <param name="area">現在の撮影範囲（物理ピクセル）。ウィンドウが動いたら追いかける。</param>
    public AreaFrame(Func<Int32Rect?> area)
    {
        _area = area;
        Title = "Screenshooter 撮影範囲";
        ThemeMode = ThemeMode.None;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Width = Height = 1;
        Content = _border;
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            const int transparent = 0x20, toolWindow = 0x80, noActivate = 0x08000000;
            SetWindowLong(h, NativeMethods.GWL_EXSTYLE, NativeMethods.GetWindowLong(h, NativeMethods.GWL_EXSTYLE) | transparent | toolWindow | noActivate);
            Place();
        };
        _timer.Tick += (_, _) => Place();
        Closed += (_, _) => _timer.Stop();
        _timer.Start();
    }

    private void Place()
    {
        var h = new WindowInteropHelper(this).Handle;
        if (h == IntPtr.Zero) return;
        if (_area() is not { } a) { Opacity = 0; return; }
        Opacity = 1;
        _border.BorderThickness = new Thickness((Gap - 1) / VisualTreeHelper.GetDpi(this).DpiScaleX);
        NativeMethods.SetWindowPos(h, IntPtr.Zero, a.X - Gap, a.Y - Gap, a.Width + Gap * 2, a.Height + Gap * 2,
            NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
    }

    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hwnd, int index, int value);
}
