using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Screenshooter.Services;

/// <summary>画像を順に切り替える、繰り返し再生の GIF を書く。WPF の GifBitmapEncoder は表示時間と繰り返しを書けないため、自前で作る。</summary>
public static class AnimatedGif
{
    /// <summary>これより大きい画像は、すべて同じ率で縮める。</summary>
    public const int MaxSide = 1280;

    /// <param name="sizes">画像の大きさ。全部が収まる広さを、先に決めるために使う。</param>
    /// <param name="load">番号の画像を読む。1枚ずつ処理して、メモリを使いすぎないようにする。</param>
    public static void Write(Stream output, IReadOnlyList<(int Width, int Height)> sizes, Func<int, BitmapSource> load, double seconds, Action<int>? done = null, CancellationToken cancel = default)
    {
        int maxW = sizes.Max(s => s.Width), maxH = sizes.Max(s => s.Height);
        double scale = Math.Min(1, (double)MaxSide / Math.Max(maxW, maxH));
        int width = Math.Max(1, (int)Math.Round(maxW * scale)), height = Math.Max(1, (int)Math.Round(maxH * scale));
        int delay = Math.Clamp((int)Math.Round(seconds * 100), 2, 65535);

        using var w = new BinaryWriter(output, System.Text.Encoding.ASCII, true);
        w.Write("GIF89a"u8);
        w.Write((ushort)width);
        w.Write((ushort)height);
        w.Write([0x70, 0, 0]);
        w.Write([0x21, 0xFF, 11]);
        w.Write("NETSCAPE2.0"u8);
        w.Write([3, 1, 0, 0, 0]); // 終わりなく繰り返す

        for (int i = 0; i < sizes.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            var frame = Fit(load(i), scale, width, height);
            var (palette, pixels) = Reduce(frame);

            w.Write([0x21, 0xF9, 4, 4]);
            w.Write((ushort)delay);
            w.Write([0, 0]);
            w.Write((byte)0x2C);
            w.Write(0); // 左上の位置
            w.Write((ushort)width);
            w.Write((ushort)height);
            w.Write((byte)0x87); // この画像だけの256色
            for (int c = 0; c < 256; c++)
            {
                var color = c < palette.Count ? palette[c] : Colors.Black;
                w.Write([color.R, color.G, color.B]);
            }
            WriteLzw(w, pixels);
            done?.Invoke(i + 1);
        }
        w.Write((byte)0x3B);
    }

    /// <summary>大きさの違う画像は、白地の中央に置く。</summary>
    private static BitmapSource Fit(BitmapSource image, double scale, int width, int height)
    {
        BitmapSource scaled = scale < 1 ? new TransformedBitmap(image, new ScaleTransform(scale, scale)) : image;
        scaled = new FormatConvertedBitmap(scaled, PixelFormats.Bgr32, null, 0);
        int w = Math.Min(width, scaled.PixelWidth), h = Math.Min(height, scaled.PixelHeight), stride = width * 4;
        var px = new byte[stride * height];
        Array.Fill(px, (byte)255);
        scaled.CopyPixels(new Int32Rect(0, 0, w, h), px, stride, (height - h) / 2 * stride + (width - w) / 2 * 4);
        var result = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, px, stride);
        result.Freeze();
        return result;
    }

    /// <summary>
    /// 256色に減らす。画面の画像に多い単色の面がざらつかないよう、よく使われる色はそのままの色で残し、
    /// 残りの色だけを誤差拡散で近い色にする。
    /// </summary>
    private static (List<Color> Palette, byte[] Pixels) Reduce(BitmapSource frame)
    {
        int width = frame.PixelWidth, height = frame.PixelHeight;
        var source = new int[width * height];
        frame.CopyPixels(source, width * 4, 0);
        var counts = new Dictionary<int, int>();
        for (int i = 0; i < source.Length; i++)
        {
            source[i] &= 0xFFFFFF;
            counts[source[i]] = counts.GetValueOrDefault(source[i]) + 1;
        }
        bool all = counts.Count <= 256;
        var kept = all ? [.. counts.Keys] : counts.Where(c => c.Value >= source.Length / 2000.0).OrderByDescending(c => c.Value).Take(128).Select(c => c.Key).ToList();
        var palette = kept.Select(c => Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c)).ToList();
        if (!all) palette.AddRange(new BitmapPalette(frame, 256 - kept.Count).Colors);

        var exact = new Dictionary<int, byte>();
        for (int i = 0; i < kept.Count; i++) exact[kept[i]] = (byte)i;
        var near = new short[32 * 32 * 32];
        Array.Fill(near, (short)-1);
        var result = new byte[source.Length];
        // 今の行と次の行へ配る誤差（両端に1画素ずつ余白）
        var now = new double[(width + 2) * 3];
        var below = new double[(width + 2) * 3];
        Span<double> want = stackalloc double[3];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int i = y * width + x, c = source[i], e = (x + 1) * 3;
                if (exact.TryGetValue(c, out var index)) { result[i] = index; continue; } // 誤差は持ち越さない
                for (int k = 0; k < 3; k++) want[k] = Math.Clamp((c >> (16 - k * 8) & 0xFF) + now[e + k], 0, 255);
                int key = (int)want[0] >> 3 << 10 | (int)want[1] >> 3 << 5 | (int)want[2] >> 3;
                if (near[key] < 0) near[key] = Nearest(palette, want[0], want[1], want[2]);
                result[i] = (byte)near[key];
                var p = palette[near[key]];
                for (int k = 0; k < 3; k++)
                {
                    double error = want[k] - (k == 0 ? p.R : k == 1 ? p.G : p.B);
                    now[e + 3 + k] += error * 7 / 16;
                    below[e - 3 + k] += error * 3 / 16;
                    below[e + k] += error * 5 / 16;
                    below[e + 3 + k] += error / 16;
                }
            }
            (now, below) = (below, now);
            Array.Clear(below);
        }
        return (palette, result);
    }

    private static short Nearest(List<Color> palette, double r, double g, double b)
    {
        int best = 0;
        double min = double.MaxValue;
        for (int i = 0; i < palette.Count; i++)
        {
            double dr = palette[i].R - r, dg = palette[i].G - g, db = palette[i].B - b, d = dr * dr * 3 + dg * dg * 6 + db * db;
            if (d < min) (min, best) = (d, i);
        }
        return (short)best;
    }

    private static void WriteLzw(BinaryWriter w, byte[] pixels)
    {
        const int clear = 256, end = 257;
        var table = new ushort[4096 * 256]; // [今までの並びの番号, 次の色] → 並びの番号
        var block = new byte[255];
        int used = 0, bits = 0, bitCount = 0, next = 258, size = 9;

        void Emit(int code)
        {
            bits |= code << bitCount;
            for (bitCount += size; bitCount >= 8; bitCount -= 8, bits >>= 8) Put((byte)bits);
        }
        void Put(byte b)
        {
            block[used++] = b;
            if (used == 255) Flush();
        }
        void Flush()
        {
            if (used == 0) return;
            w.Write((byte)used);
            w.Write(block, 0, used);
            used = 0;
        }

        w.Write((byte)8);
        Emit(clear);
        int prefix = pixels[0];
        for (int i = 1; i < pixels.Length; i++)
        {
            int key = prefix << 8 | pixels[i];
            if (table[key] != 0) { prefix = table[key]; continue; }
            Emit(prefix);
            if (next < 4096)
            {
                table[key] = (ushort)next;
                if (next == 1 << size) size++;
                next++;
            }
            else
            {
                Emit(clear);
                Array.Clear(table);
                (next, size) = (258, 9);
            }
            prefix = pixels[i];
        }
        Emit(prefix);
        if (next == 1 << size && size < 12) size++; // 読む側は、ここで桁を増やしている
        Emit(end);
        if (bitCount > 0) Put((byte)bits);
        Flush();
        w.Write((byte)0);
    }
}
