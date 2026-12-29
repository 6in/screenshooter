using System.Windows.Media.Imaging;

namespace Screenshooter.Services;

/// <summary>2枚の画面が、見た目としてほぼ同じかを調べる。</summary>
internal static class ShotComparer
{
    /// <summary>色の差がこれ以下の画素は同じとみなす。マウスを重ねたときの、ごく薄い色の変化を無視する。</summary>
    private const int Tolerance = 16;
    /// <summary>文字入力位置の縦棒とみなす幅と高さの上限。</summary>
    private const int CaretWidth = 4, CaretHeight = 120;
    /// <summary>これだけ離れた画素までは、ひと続きの変化とみなす。</summary>
    private const int Gap = 2;

    /// <summary>2つの画素の色が、見分けられないほど近いか。</summary>
    internal static bool IsClose(int x, int y) =>
        Math.Abs((x & 255) - (y & 255)) <= Tolerance && Math.Abs((x >> 8 & 255) - (y >> 8 & 255)) <= Tolerance
        && Math.Abs((x >> 16 & 255) - (y >> 16 & 255)) <= Tolerance;

    /// <summary>変化が、点滅する縦棒くらいの細い線だけなら false。チェックの印のような小さな変化は true。</summary>
    public static bool Differs(BitmapSource a, BitmapSource b)
    {
        int w = a.PixelWidth, h = a.PixelHeight;
        if (w != b.PixelWidth || h != b.PixelHeight) return true;
        var (pa, pb) = (Pixels(a), Pixels(b));
        var changed = new bool[w * h];
        bool any = false;
        for (int i = 0; i < pa.Length; i++)
        {
            int x = pa[i], y = pb[i];
            if (x == y) continue;
            if (IsClose(x, y)) continue;
            any = changed[i] = true;
        }
        if (!any) return false;
        var stack = new Stack<int>();
        for (int i = 0; i < changed.Length; i++)
            if (changed[i] && !IsCaret(changed, w, h, i, stack)) return true;
        return false;
    }

    /// <summary>つながった変化を1つたどる。縦棒より大きいと分かったところで false を返す。</summary>
    private static bool IsCaret(bool[] changed, int w, int h, int start, Stack<int> stack)
    {
        int left = w, right = 0, top = h, bottom = 0;
        stack.Clear();
        stack.Push(start);
        changed[start] = false;
        while (stack.TryPop(out int i))
        {
            int x = i % w, y = i / w;
            (left, right, top, bottom) = (Math.Min(left, x), Math.Max(right, x), Math.Min(top, y), Math.Max(bottom, y));
            if (right - left >= CaretWidth || bottom - top >= CaretHeight) return false;
            for (int ny = Math.Max(0, y - Gap); ny <= Math.Min(h - 1, y + Gap); ny++)
                for (int nx = Math.Max(0, x - Gap); nx <= Math.Min(w - 1, x + Gap); nx++)
                    if (changed[ny * w + nx]) { changed[ny * w + nx] = false; stack.Push(ny * w + nx); }
        }
        return true;
    }

    private static int[] Pixels(BitmapSource b)
    {
        var px = new int[b.PixelWidth * b.PixelHeight];
        ImageProcessor.ToBgr32(b).CopyPixels(px, b.PixelWidth * 4, 0);
        return px;
    }
}
