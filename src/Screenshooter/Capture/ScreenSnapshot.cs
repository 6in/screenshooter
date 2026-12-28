using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;
using Gdi = System.Drawing;

namespace Screenshooter.Capture;

public sealed record WindowInfo(IntPtr Handle, string Title, Int32Rect Bounds);

/// <summary>ある瞬間の全モニターの画像とウィンドウ配置。座標は仮想スクリーンの物理ピクセル。</summary>
public sealed class ScreenSnapshot
{
    public required Int32Rect Bounds { get; init; }
    public required BitmapSource Image { get; init; }
    public required List<WindowInfo> Windows { get; init; }
    public required List<Int32Rect> Monitors { get; init; }

    /// <summary>画像に描き込んだカーソル。含めない場合は null。</summary>
    internal ScreenCursor? Cursor { get; private init; }

    internal static ScreenSnapshot Take(ScreenCursor? cursor = null)
    {
        var v = Forms.SystemInformation.VirtualScreen;
        var windows = ListWindows();
        using var bmp = new Gdi.Bitmap(v.Width, v.Height, Gdi.Imaging.PixelFormat.Format32bppRgb);
        using (var g = Gdi.Graphics.FromImage(bmp))
        {
            g.CopyFromScreen(v.Left, v.Top, 0, 0, v.Size, Gdi.CopyPixelOperation.SourceCopy);
            cursor?.Draw(g, v.Left, v.Top);
        }
        return new ScreenSnapshot
        {
            Bounds = new Int32Rect(v.X, v.Y, v.Width, v.Height),
            Image = ToBitmapSource(bmp),
            Windows = windows,
            Cursor = cursor,
            Monitors = [.. Forms.Screen.AllScreens.Select(s => new Int32Rect(s.Bounds.X, s.Bounds.Y, s.Bounds.Width, s.Bounds.Height))],
        };
    }

    /// <summary>範囲だけを撮る。繰り返し撮るときのため、全画面やウィンドウの一覧は取らない。画面の外なら null。</summary>
    internal static BitmapSource? Grab(Int32Rect area)
    {
        var v = Forms.SystemInformation.VirtualScreen;
        var r = Intersect(area, new Int32Rect(v.X, v.Y, v.Width, v.Height));
        if (r.IsEmpty) return null;
        using var bmp = new Gdi.Bitmap(r.Width, r.Height, Gdi.Imaging.PixelFormat.Format32bppRgb);
        using (var g = Gdi.Graphics.FromImage(bmp)) g.CopyFromScreen(r.X, r.Y, 0, 0, bmp.Size, Gdi.CopyPixelOperation.SourceCopy);
        return ToBitmapSource(bmp);
    }

    public BitmapSource? Crop(Int32Rect area)
    {
        var r = Intersect(area, Bounds);
        if (r.IsEmpty) return null;
        var cropped = new CroppedBitmap(Image, new Int32Rect(r.X - Bounds.X, r.Y - Bounds.Y, r.Width, r.Height));
        // 全画面分のメモリを抱え続けないよう、画素をコピーして切り離す
        int stride = r.Width * 4;
        var px = new byte[stride * r.Height];
        cropped.CopyPixels(px, stride, 0);
        var result = BitmapSource.Create(r.Width, r.Height, 96, 96, PixelFormats.Bgr32, null, px, stride);
        result.Freeze();
        return result;
    }

    public WindowInfo? WindowAt(int x, int y) => Windows.FirstOrDefault(w => Contains(w.Bounds, x, y));

    public Int32Rect MonitorAt(int x, int y) => Monitors.FirstOrDefault(m => Contains(m, x, y), Monitors[0]);

    /// <summary>ウィンドウを画像にする。ほかのウィンドウに隠れている場合は、本体から直接描画を取得する。</summary>
    public BitmapSource? CropWindow(WindowInfo w)
    {
        bool offScreen = Intersect(w.Bounds, Bounds) != w.Bounds;
        bool covered = Windows.TakeWhile(o => o.Handle != w.Handle).Any(o => !Intersect(o.Bounds, w.Bounds).IsEmpty);
        return (covered || offScreen ? PrintWindow(w) : null) ?? Crop(w.Bounds);
    }

    private BitmapSource? PrintWindow(WindowInfo w)
    {
        if (NativeMethods.IsHungAppWindow(w.Handle) || !NativeMethods.GetWindowRect(w.Handle, out var full)) return null;
        int fw = full.Right - full.Left, fh = full.Bottom - full.Top;
        int ox = w.Bounds.X - full.Left, oy = w.Bounds.Y - full.Top;
        if (fw <= 0 || fh <= 0 || ox < 0 || oy < 0 || ox + w.Bounds.Width > fw || oy + w.Bounds.Height > fh) return null;

        using var bmp = new Gdi.Bitmap(fw, fh, Gdi.Imaging.PixelFormat.Format32bppRgb);
        using (var g = Gdi.Graphics.FromImage(bmp))
        {
            var hdc = g.GetHdc();
            try { if (!NativeMethods.PrintWindow(w.Handle, hdc, NativeMethods.PW_RENDERFULLCONTENT)) return null; }
            finally { g.ReleaseHdc(hdc); }
        }
        using var cut = bmp.Clone(new Gdi.Rectangle(ox, oy, w.Bounds.Width, w.Bounds.Height), bmp.PixelFormat);
        var image = ToBitmapSource(cut);
        if (IsSingleColor(image)) return null; // 描画に対応しないウィンドウは真っ黒になる
        // 手前の別ウィンドウを指しているカーソルは、このウィンドウには描かない
        if (Cursor == null || WindowAt(Cursor.X, Cursor.Y)?.Handle != w.Handle) return image;
        using (var g = Gdi.Graphics.FromImage(cut)) Cursor.Draw(g, w.Bounds.X, w.Bounds.Y);
        return ToBitmapSource(cut);
    }

    private static bool IsSingleColor(BitmapSource image)
    {
        int stride = image.PixelWidth * 4;
        var px = new byte[stride * image.PixelHeight];
        image.CopyPixels(px, stride, 0);
        var ints = MemoryMarshal.Cast<byte, int>(px);
        int first = ints[0] & 0xFFFFFF;
        foreach (var v in ints)
            if ((v & 0xFFFFFF) != first) return false;
        return true;
    }

    /// <summary>影を除いた、見た目どおりのウィンドウの範囲。</summary>
    private static Int32Rect? FrameBounds(IntPtr h)
    {
        if (NativeMethods.DwmGetWindowAttribute(h, NativeMethods.DWMWA_EXTENDED_FRAME_BOUNDS, out NativeMethods.RECT r, Marshal.SizeOf<NativeMethods.RECT>()) != 0
            && !NativeMethods.GetWindowRect(h, out r)) return null;
        return r.Right > r.Left && r.Bottom > r.Top ? new Int32Rect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top) : null;
    }

    /// <summary>選択済みの範囲が今どこにあるか。ウィンドウなら現在の位置。閉じたか最小化されていれば null。</summary>
    public static Int32Rect? CurrentArea(CaptureResult selected)
    {
        if (selected.Window == IntPtr.Zero) return selected.Area;
        return NativeMethods.IsWindowVisible(selected.Window) && !NativeMethods.IsIconic(selected.Window) ? FrameBounds(selected.Window) : null;
    }

    /// <summary>見えているウィンドウを手前から順に返す。</summary>
    private static List<WindowInfo> ListWindows()
    {
        var list = new List<WindowInfo>();
        NativeMethods.EnumWindows((h, _) =>
        {
            if (!NativeMethods.IsWindowVisible(h) || NativeMethods.IsIconic(h)) return true;
            if (NativeMethods.DwmGetWindowAttribute(h, NativeMethods.DWMWA_CLOAKED, out int cloaked, 4) == 0 && cloaked != 0) return true;
            if ((NativeMethods.GetWindowLong(h, NativeMethods.GWL_EXSTYLE) & NativeMethods.WS_EX_TRANSPARENT) != 0) return true;

            var cls = new StringBuilder(256);
            NativeMethods.GetClassName(h, cls, cls.Capacity);
            if (cls.ToString() is "Progman" or "WorkerW") return true; // デスクトップ。モニター全体として扱う

            if (FrameBounds(h) is not { Width: >= 8, Height: >= 8 } bounds) return true;

            var title = new StringBuilder(512);
            NativeMethods.GetWindowText(h, title, title.Capacity);
            list.Add(new WindowInfo(h, title.ToString(), bounds));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    private static BitmapSource ToBitmapSource(Gdi.Bitmap bmp)
    {
        var data = bmp.LockBits(new Gdi.Rectangle(0, 0, bmp.Width, bmp.Height), Gdi.Imaging.ImageLockMode.ReadOnly, Gdi.Imaging.PixelFormat.Format32bppRgb);
        try
        {
            var image = BitmapSource.Create(bmp.Width, bmp.Height, 96, 96, PixelFormats.Bgr32, null, data.Scan0, data.Stride * data.Height, data.Stride);
            image.Freeze();
            return image;
        }
        finally { bmp.UnlockBits(data); }
    }

    private static bool Contains(Int32Rect r, int x, int y) => x >= r.X && y >= r.Y && x < r.X + r.Width && y < r.Y + r.Height;

    public static Int32Rect Intersect(Int32Rect a, Int32Rect b)
    {
        int x = Math.Max(a.X, b.X), y = Math.Max(a.Y, b.Y);
        int r = Math.Min(a.X + a.Width, b.X + b.Width), t = Math.Min(a.Y + a.Height, b.Y + b.Height);
        return r > x && t > y ? new Int32Rect(x, y, r - x, t - y) : Int32Rect.Empty;
    }
}
