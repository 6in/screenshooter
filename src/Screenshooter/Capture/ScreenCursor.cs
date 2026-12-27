using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Screenshooter.Models;
using Screenshooter.Services;
using Gdi = System.Drawing;

namespace Screenshooter.Capture;

/// <summary>
/// ある瞬間のマウスカーソルの種類と位置。画面の取得では写らないため、後から描き込む。
/// 取得できる実物の絵は標準の大きさしかなく、引き伸ばすと粗くなるので、同じ種類の絵をなめらかに描く。
/// </summary>
/// <param name="X">指している位置（物理ピクセル）。</param>
/// <param name="Y">指している位置（物理ピクセル）。</param>
/// <param name="Size">カーソルの大きさ（物理ピクセル）。標準は 32。</param>
internal sealed record ScreenCursor(CursorShape Shape, int X, int Y, int Size)
{
    /// <summary>現在のカーソル。アプリが隠しているときなど、表示されていなければ null。</summary>
    public static ScreenCursor? Current()
    {
        var info = new CURSORINFO { Size = Marshal.SizeOf<CURSORINFO>() };
        const int showing = 1;
        return GetCursorInfo(ref info) && info.Flags == showing
            ? new ScreenCursor(ShapeOf(info.Cursor), info.Position.X, info.Position.Y, DisplayedSize(info.Position)) : null;
    }

    /// <summary>Windows 標準のカーソルの種類。アプリ独自のものや待機中などは矢印とする。</summary>
    internal static CursorShape ShapeOf(IntPtr cursor)
    {
        foreach (var (id, shape) in new[]
        {
            (32649, CursorShape.Hand), (32513, CursorShape.Text), (32644, CursorShape.ResizeHorizontal), (32645, CursorShape.ResizeVertical),
            (32642, CursorShape.ResizeDiagonalDown), (32643, CursorShape.ResizeDiagonalUp), (32646, CursorShape.Move),
        })
            if (LoadCursor(IntPtr.Zero, id) == cursor) return shape;
        return CursorShape.Arrow;
    }

    /// <summary>今いるモニターでの、カーソルの表示上の大きさ。</summary>
    public static int CurrentSize()
    {
        NativeMethods.GetCursorPos(out var p);
        return DisplayedSize(p);
    }

    /// <summary>画面に表示される大きさを、Windows のポインターサイズと拡大率から求める。</summary>
    private static int DisplayedSize(NativeMethods.POINT p)
    {
        const int nearest = 2, cxCursor = 13;
        if (GetDpiForMonitor(MonitorFromPoint(p, nearest), 0, out uint dpi, out _) != 0) dpi = 96;
        int chosen = Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Cursors", "CursorBaseSize", null) is int v ? Math.Clamp(v, 32, 256) : 32;
        return GetSystemMetricsForDpi(cxCursor, dpi) * chosen / 32;
    }

    /// <param name="left">画像の左上にあたる画面上の位置。</param>
    /// <param name="top">画像の左上にあたる画面上の位置。</param>
    public void Draw(Gdi.Graphics g, int left, int top)
    {
        // 指す位置を中心にした、カーソルが必ず収まる大きさの透明な画像に描いてから重ねる
        int side = Size * 2;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) CursorArt.Draw(dc, Shape, new System.Windows.Point(Size, Size), Size);
        var image = new RenderTargetBitmap(side, side, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);

        using var bmp = new Gdi.Bitmap(side, side, Gdi.Imaging.PixelFormat.Format32bppPArgb);
        var area = new Gdi.Rectangle(0, 0, side, side);
        var data = bmp.LockBits(area, Gdi.Imaging.ImageLockMode.WriteOnly, bmp.PixelFormat);
        try { image.CopyPixels(System.Windows.Int32Rect.Empty, data.Scan0, data.Stride * side, data.Stride); }
        finally { bmp.UnlockBits(data); }
        g.DrawImage(bmp, new Gdi.Rectangle(X - Size - left, Y - Size - top, side, side), area, Gdi.GraphicsUnit.Pixel);
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct CURSORINFO { public int Size, Flags; public IntPtr Cursor; public NativeMethods.POINT Position; }

    [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CURSORINFO info);
    [DllImport("user32.dll")] internal static extern IntPtr LoadCursor(IntPtr instance, int id);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(NativeMethods.POINT p, uint flags);
    [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
}