using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Screenshooter.Models;

namespace Screenshooter.Services;

/// <summary>2枚の違いを示した画像と、違う部分を囲む範囲。</summary>
internal sealed record DiffResult(BitmapSource Image, IReadOnlyList<Int32Rect> Regions);

/// <summary>2枚の画像を左上でそろえて比べる。</summary>
internal static class ImageDiff
{
    /// <summary>範囲がこれより多ければ、離れた違いもまとめて囲む。</summary>
    internal const int MaxRegions = 30;
    private const int FirstCell = 16;

    /// <summary>
    /// 後の画像を薄い灰色で描き、違う画素だけを赤くする。後の画像の明るさを残すので、変わった文字も読める。
    /// 片方にしかない部分も違いとみなす。違いがなければ null。
    /// </summary>
    public static DiffResult? Compare(BitmapSource before, BitmapSource after)
    {
        int bw = before.PixelWidth, bh = before.PixelHeight, aw = after.PixelWidth, ah = after.PixelHeight;
        int w = Math.Max(bw, aw), h = Math.Max(bh, ah);
        if (!CaptureDocument.IsValidOutputSize(w, h)) throw new InvalidDataException("画像が大きすぎて比較できません。");
        var (a, b) = (ImageProcessor.ToBgr32(before), ImageProcessor.ToBgr32(after));
        var (rowA, rowB, rowOut) = (new int[w], new int[w], new int[w]);
        var changed = new bool[w * h];
        bool any = false;
        var result = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgr32, null);
        for (int y = 0; y < h; y++)
        {
            if (y < bh) a.CopyPixels(new Int32Rect(0, y, bw, 1), rowA, bw * 4, 0);
            if (y < ah) b.CopyPixels(new Int32Rect(0, y, aw, 1), rowB, aw * 4, 0);
            for (int x = 0; x < w; x++)
            {
                bool inA = x < bw && y < bh, inB = x < aw && y < ah;
                int p = inB ? rowB[x] : 0xFFFFFF;
                int light = ImageProcessor.Luminance((byte)(p >> 16), (byte)(p >> 8), (byte)p);
                if (inA && inB && ShotComparer.IsClose(rowA[x], p) || !inA && !inB)
                {
                    int gray = 255 - (255 - light) * 45 / 100;
                    rowOut[x] = gray << 16 | gray << 8 | gray;
                }
                else
                {
                    any = changed[y * w + x] = true;
                    int other = light * 160 / 255;
                    rowOut[x] = 170 + light * 85 / 255 << 16 | other << 8 | other;
                }
            }
            result.WritePixels(new Int32Rect(0, y, w, 1), rowOut, w * 4, 0);
        }
        if (!any) return null;
        result.Freeze();

        List<Int32Rect> regions;
        int cell = FirstCell;
        do { regions = Regions(changed, w, h, cell); cell *= 2; } while (regions.Count > MaxRegions);
        return new(result, regions);
    }

    /// <summary>マス目に区切り、違いのある隣どうしのマスをつなげて、ぴったり囲む範囲にする。</summary>
    private static List<Int32Rect> Regions(bool[] changed, int w, int h, int cell)
    {
        int cw = (w + cell - 1) / cell, ch = (h + cell - 1) / cell;
        var bounds = new (int Left, int Top, int Right, int Bottom)?[cw * ch];
        static (int, int, int, int) Union((int Left, int Top, int Right, int Bottom) p, (int Left, int Top, int Right, int Bottom) q) =>
            (Math.Min(p.Left, q.Left), Math.Min(p.Top, q.Top), Math.Max(p.Right, q.Right), Math.Max(p.Bottom, q.Bottom));
        for (int y = 0, i = 0; y < h; y++)
            for (int x = 0; x < w; x++, i++)
            {
                if (!changed[i]) continue;
                ref var c = ref bounds[y / cell * cw + x / cell];
                c = c is { } old ? Union(old, (x, y, x + 1, y + 1)) : (x, y, x + 1, y + 1);
            }

        var found = new List<(int Left, int Top, int Right, int Bottom)>();
        var stack = new Stack<int>();
        for (int i = 0; i < bounds.Length; i++)
        {
            if (bounds[i] is not { } area) continue;
            bounds[i] = null;
            stack.Push(i);
            while (stack.TryPop(out int at))
                for (int y = Math.Max(0, at / cw - 1); y <= Math.Min(ch - 1, at / cw + 1); y++)
                    for (int x = Math.Max(0, at % cw - 1); x <= Math.Min(cw - 1, at % cw + 1); x++)
                    {
                        if (bounds[y * cw + x] is not { } next) continue;
                        area = Union(area, next);
                        bounds[y * cw + x] = null;
                        stack.Push(y * cw + x);
                    }
            found.Add(area);
        }
        if (found.Count > MaxRegions) return [.. found.Select(ToRect)];

        // かぎ形の違いなどで重なった範囲は、1つにまとめる
        for (int i = 0; i < found.Count; i++)
            for (int j = i + 1; j < found.Count; j++)
            {
                var (p, q) = (found[i], found[j]);
                if (p.Left >= q.Right || q.Left >= p.Right || p.Top >= q.Bottom || q.Top >= p.Bottom) continue;
                found[i] = Union(p, q);
                found.RemoveAt(j);
                i = -1;
                break;
            }
        return [.. found.OrderBy(r => r.Top).ThenBy(r => r.Left).Select(ToRect)];

        static Int32Rect ToRect((int Left, int Top, int Right, int Bottom) r) => new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
    }
}
