using System.Runtime.InteropServices;
using Microsoft.Win32;
using Gdi = System.Drawing;
using Gdi2D = System.Drawing.Drawing2D;

namespace Screenshooter.Capture;

internal enum CursorShape { Arrow, Hand, Text, ResizeHorizontal, ResizeVertical, ResizeDiagonalDown, ResizeDiagonalUp, Move }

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
        var state = g.Save();
        g.SmoothingMode = Gdi2D.SmoothingMode.AntiAlias;
        g.PixelOffsetMode = Gdi2D.PixelOffsetMode.HighQuality;
        g.TranslateTransform(X - left, Y - top);
        g.ScaleTransform(Size / 32f, Size / 32f);

        // 縁をまとめて描いてから中を塗ると、重なった部品が1つの形に見える
        var parts = Parts();
        using (var edge = new Gdi.Pen(Gdi.Color.Black, 2.2f) { LineJoin = Gdi2D.LineJoin.Round })
            foreach (var p in parts) g.DrawPath(edge, p);
        foreach (var p in parts) g.FillPath(Gdi.Brushes.White, p);
        if (Shape == CursorShape.Hand)
        {
            using var line = new Gdi.Pen(Gdi.Color.Black, 0.9f) { StartCap = Gdi2D.LineCap.Round, EndCap = Gdi2D.LineCap.Round };
            foreach (var x in new[] { 2.1f, 5.5f, 8.8f }) g.DrawLine(line, x, 9.5f, x, 13.5f);
        }
        foreach (var p in parts) p.Dispose();
        g.Restore(state);
    }

    /// <summary>指す位置を原点とし、標準の大きさ（32）で表した形。</summary>
    private List<Gdi2D.GraphicsPath> Parts() => Shape switch
    {
        CursorShape.Hand =>
        [
            Bar(-1.4f, 1, 3.5f, 16), Bar(2.1f, 7, 3.4f, 10), Bar(5.5f, 7.8f, 3.3f, 10), Bar(8.8f, 9.2f, 3, 9),
            Bar(-1.4f, 11, 13.2f, 11.5f, 3.5f), Turned(-40, 1.2f, 18, Bar(-1.6f, -9, 3.4f, 10)),
        ],
        CursorShape.Text => [Polygon(-3.5f, -9, 3.5f, -9, 3.5f, -7.8f, 0.7f, -7.8f, 0.7f, 7.8f, 3.5f, 7.8f, 3.5f, 9, -3.5f, 9, -3.5f, 7.8f, -0.7f, 7.8f, -0.7f, -7.8f, -3.5f, -7.8f)],
        CursorShape.ResizeHorizontal => [DoubleArrow(0)],
        CursorShape.ResizeVertical => [DoubleArrow(90)],
        CursorShape.ResizeDiagonalDown => [DoubleArrow(45)],
        CursorShape.ResizeDiagonalUp => [DoubleArrow(-45)],
        CursorShape.Move => [DoubleArrow(0), DoubleArrow(90)],
        _ => [Polygon(1, 1.8f, 1, 18, 4.8f, 14.5f, 7.4f, 20.4f, 10.1f, 19.2f, 7.6f, 13.4f, 12.7f, 13.4f)],
    };

    private static Gdi2D.GraphicsPath DoubleArrow(float angle) =>
        Turned(angle, 0, 0, Polygon(-10.5f, 0, -6, -4.5f, -6, -1.1f, 6, -1.1f, 6, -4.5f, 10.5f, 0, 6, 4.5f, 6, 1.1f, -6, 1.1f, -6, 4.5f));

    private static Gdi2D.GraphicsPath Polygon(params float[] xy)
    {
        var p = new Gdi2D.GraphicsPath();
        p.AddPolygon(xy.Chunk(2).Select(a => new Gdi.PointF(a[0], a[1])).ToArray());
        return p;
    }

    /// <summary>角の丸い棒。半径を省くと、端が半円になる。</summary>
    private static Gdi2D.GraphicsPath Bar(float x, float y, float w, float h, float? radius = null)
    {
        float d = (radius ?? w / 2) * 2;
        var p = new Gdi2D.GraphicsPath();
        p.AddArc(x, y, d, d, 180, 90);
        p.AddArc(x + w - d, y, d, d, 270, 90);
        p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        p.AddArc(x, y + h - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    private static Gdi2D.GraphicsPath Turned(float angle, float x, float y, Gdi2D.GraphicsPath path)
    {
        using var m = new Gdi2D.Matrix();
        m.Translate(x, y);
        m.Rotate(angle);
        path.Transform(m);
        return path;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CURSORINFO { public int Size, Flags; public IntPtr Cursor; public NativeMethods.POINT Position; }

    [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CURSORINFO info);
    [DllImport("user32.dll")] internal static extern IntPtr LoadCursor(IntPtr instance, int id);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(NativeMethods.POINT p, uint flags);
    [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
}