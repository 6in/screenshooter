using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Forms = System.Windows.Forms;

namespace Screenshooter.Capture;

/// <summary>撮影の状況を画面の右下に出す小さな窓の共通部分。操作中のアプリからフォーカスを奪わない。</summary>
internal abstract class CornerWindow : Window
{
    protected CornerWindow(string title, double width, double height)
    {
        Title = title;
        ThemeMode = ThemeMode.None;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        Topmost = true;
        Width = width;
        Height = height;
        Cursor = Cursors.Hand;
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            SetWindowLong(h, NativeMethods.GWL_EXSTYLE, NativeMethods.GetWindowLong(h, NativeMethods.GWL_EXSTYLE) | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
            Place();
        };
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(Place);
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
