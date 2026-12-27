using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using Gdi = System.Drawing;

namespace Screenshooter.Capture;

/// <summary>ある瞬間のマウスカーソルの形と位置。画面の取得では写らないため、後から描き込む。</summary>
internal sealed class ScreenCursor : SafeHandleZeroOrMinusOneIsInvalid
{
    private int _hotX, _hotY;

    /// <summary>指している位置（物理ピクセル）。</summary>
    public int X { get; private init; }
    public int Y { get; private init; }

    private ScreenCursor() : base(true) { }

    /// <summary>現在のカーソル。アプリが隠しているときなど、表示されていなければ null。</summary>
    public static ScreenCursor? Current()
    {
        var info = new CURSORINFO { Size = Marshal.SizeOf<CURSORINFO>() };
        const int showing = 1;
        return GetCursorInfo(ref info) && info.Flags == showing ? From(info.Cursor, info.Position.X, info.Position.Y, DisplayedSize(info.Position)) : null;
    }

    /// <summary>画面に表示される大きさ。取得できるカーソルは標準の大きさなので、Windows のポインターサイズと拡大率から求める。</summary>
    private static int DisplayedSize(NativeMethods.POINT p)
    {
        const int nearest = 2, cxCursor = 13;
        if (GetDpiForMonitor(MonitorFromPoint(p, nearest), 0, out uint dpi, out _) != 0) dpi = 96;
        int chosen = Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Cursors", "CursorBaseSize", null) is int v ? Math.Clamp(v, 32, 256) : 32;
        return GetSystemMetricsForDpi(cxCursor, dpi) * chosen / 32;
    }

    /// <summary>元のアプリが破棄しても使えるよう、カーソルを複製して持つ。</summary>
    /// <param name="size">幅と高さ（物理ピクセル）。</param>
    public static ScreenCursor? From(IntPtr cursor, int x, int y, int size)
    {
        const uint imageCursor = 2, copyFromResource = 0x4000; // 可能なら、引き伸ばさずに合う大きさの絵を読み直す
        var c = new ScreenCursor { X = x, Y = y };
        c.SetHandle(CopyImage(cursor, imageCursor, size, size, copyFromResource));
        if (c.IsInvalid) c.SetHandle(CopyImage(cursor, imageCursor, size, size, 0));
        if (c.IsInvalid || !GetIconInfo(c.handle, out var icon)) { c.Dispose(); return null; }
        if (icon.Mask != IntPtr.Zero) DeleteObject(icon.Mask);
        if (icon.Color != IntPtr.Zero) DeleteObject(icon.Color);
        (c._hotX, c._hotY) = (icon.HotX, icon.HotY);
        return c;
    }

    /// <param name="left">画像の左上にあたる画面上の位置。</param>
    /// <param name="top">画像の左上にあたる画面上の位置。</param>
    public void Draw(Gdi.Graphics g, int left, int top)
    {
        const uint normal = 3;
        var hdc = g.GetHdc();
        try { DrawIconEx(hdc, X - _hotX - left, Y - _hotY - top, handle, 0, 0, 0, IntPtr.Zero, normal); }
        finally { g.ReleaseHdc(hdc); }
    }

    protected override bool ReleaseHandle() => DestroyIcon(handle);

    [StructLayout(LayoutKind.Sequential)]
    private struct CURSORINFO { public int Size, Flags; public IntPtr Cursor; public NativeMethods.POINT Position; }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO { public int IsIcon, HotX, HotY; public IntPtr Mask, Color; }

    [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CURSORINFO info);
    [DllImport("user32.dll")] private static extern IntPtr CopyImage(IntPtr image, uint type, int w, int h, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(NativeMethods.POINT p, uint flags);
    [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
    [DllImport("user32.dll")] private static extern bool GetIconInfo(IntPtr icon, out ICONINFO info);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll")] private static extern bool DrawIconEx(IntPtr hdc, int x, int y, IntPtr icon, int w, int h, uint step, IntPtr brush, uint flags);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
}
