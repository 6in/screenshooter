using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace Screenshooter.Services;

/// <summary>
/// 絵文字をカラーで描く。WPF の文字描画は単色なので、Windows の絵文字フォントから色ごとの輪郭を取り出して重ねる。
/// 文字の並びと組み合わせ（肌の色など）の解決は WPF に任せる。読めないフォントでは単色のまま描く。
/// </summary>
internal static class ColorEmoji
{
    private const string FontName = "Segoe UI Emoji";
    private const double Em = 100;
    private const char AsText = '\uFE0E'; // 直前の文字を、絵文字ではなく単色の記号として表示する指定

    private static readonly Lazy<Font?> Emoji = new(Load);
    private static readonly Dictionary<(ushort Glyph, Color Text, bool Gray), Drawing> Cache = [];

    /// <summary>U+1F000 より前で、何も付けなければ絵文字として表示する文字の範囲。</summary>
    private static readonly (int First, int Last)[] EmojiByDefault =
    [
        (0x231A, 0x231B), (0x23E9, 0x23EC), (0x23F0, 0x23F0), (0x23F3, 0x23F3), (0x25FD, 0x25FE), (0x2614, 0x2615), (0x2648, 0x2653),
        (0x267F, 0x267F), (0x2693, 0x2693), (0x26A1, 0x26A1), (0x26AA, 0x26AB), (0x26BD, 0x26BE), (0x26C4, 0x26C5), (0x26CE, 0x26CE),
        (0x26D4, 0x26D4), (0x26EA, 0x26EA), (0x26F2, 0x26F3), (0x26F5, 0x26F5), (0x26FA, 0x26FA), (0x26FD, 0x26FD), (0x2705, 0x2705),
        (0x270A, 0x270B), (0x2728, 0x2728), (0x274C, 0x274C), (0x274E, 0x274E), (0x2753, 0x2755), (0x2757, 0x2757), (0x2795, 0x2797),
        (0x27B0, 0x27B0), (0x27BF, 0x27BF), (0x2B1B, 0x2B1C), (0x2B50, 0x2B50), (0x2B55, 0x2B55),
    ];

    /// <summary>絵文字の部分だけ、絵文字フォントを使うようにする。</summary>
    public static void ApplyFont(FormattedText formatted, string text)
    {
        if (Ascii.IsValid(text) || Emoji.Value is not { } font) return;
        var e = StringInfo.GetTextElementEnumerator(text);
        while (e.MoveNext())
        {
            var part = e.GetTextElement();
            if (part.Contains(AsText)) formatted.SetFontFamily("Segoe UI Symbol", e.ElementIndex, part.Length);
            if (!IsEmoji(part, font)) continue;
            formatted.SetFontFamily(FontName, e.ElementIndex, part.Length);
            formatted.SetFontWeight(FontWeights.Normal, e.ElementIndex, part.Length); // 太字の加工で輪郭が崩れるのを防ぐ
        }
    }

    private static bool IsEmoji(string part, Font font)
    {
        const char asEmoji = '\uFE0F', keycap = '\u20E3';
        if (Rune.DecodeFromUtf16(part, out var first, out _) != System.Buffers.OperationStatus.Done) return false;
        if (part.Contains(AsText) || !font.Face.CharacterToGlyphMap.TryGetValue(first.Value, out ushort glyph)) return false;
        if (first.IsAscii) return part.Contains(keycap);
        if (part.Contains(asEmoji)) return true;
        return font.Glyphs.ContainsKey(glyph)
               && (first.Value >= 0x1F000 || EmojiByDefault.Any(r => first.Value >= r.First && first.Value <= r.Last));
    }

    public static void DrawText(DrawingContext dc, FormattedText text, Point origin, bool gray)
    {
        if (Ascii.IsValid(text.Text) || Emoji.Value is not { } font) { dc.DrawText(text, origin); return; }
        var group = new DrawingGroup();
        using (var inner = group.Open()) inner.DrawText(text, origin);
        Draw(dc, group, font, gray);
    }

    private static void Draw(DrawingContext dc, DrawingGroup group, Font font, bool gray)
    {
        if (group.Transform != null) dc.PushTransform(group.Transform);
        foreach (var child in group.Children)
        {
            if (child is DrawingGroup inner) Draw(dc, inner, font, gray);
            else if (child is GlyphRunDrawing { GlyphRun: var run, ForegroundBrush: SolidColorBrush brush }
                     && run.GlyphTypeface.FontUri == font.Face.FontUri && run.BidiLevel % 2 == 0
                     && run.GlyphIndices.Any(font.Glyphs.ContainsKey)) DrawRun(dc, run, brush, font, gray);
            else dc.DrawDrawing(child);
        }
        if (group.Transform != null) dc.Pop();
    }

    private static void DrawRun(DrawingContext dc, GlyphRun run, SolidColorBrush brush, Font font, bool gray)
    {
        double x = run.BaselineOrigin.X, k = run.FontRenderingEmSize / Em;
        // 文字色の透明度は、絵文字全体に効かせる
        var solid = Color.FromRgb(brush.Color.R, brush.Color.G, brush.Color.B);
        dc.PushOpacity(brush.Color.A / 255.0);
        for (int i = 0; i < run.GlyphIndices.Count; i++)
        {
            var offset = run.GlyphOffsets is { Count: > 0 } o ? o[i] : default;
            dc.PushTransform(new MatrixTransform(k, 0, 0, k, x + offset.X, run.BaselineOrigin.Y - offset.Y));
            dc.DrawDrawing(Glyph(run.GlyphIndices[i], solid, font, gray));
            dc.Pop();
            x += run.AdvanceWidths[i];
        }
        dc.Pop();
    }

    private static Drawing Glyph(ushort glyph, Color text, Font font, bool gray)
    {
        if (Cache.TryGetValue((glyph, text, gray), out var drawing)) return drawing;
        var group = new DrawingGroup();
        foreach (var (part, color) in font.Glyphs.GetValueOrDefault(glyph) ?? [(glyph, null)])
        {
            var c = color ?? text;
            if (gray)
            {
                byte y = ImageProcessor.Luminance(c.R, c.G, c.B);
                c = Color.FromArgb(c.A, y, y, y);
            }
            group.Children.Add(new GeometryDrawing(new SolidColorBrush(c), null, font.Face.GetGlyphOutline(part, Em, Em)));
        }
        group.Freeze();
        if (Cache.Count >= 500) Cache.Clear();
        return Cache[(glyph, text, gray)] = group;
    }

    // ---- フォントの読み込み ----

    /// <param name="Glyphs">グリフごとの、下から順に重ねる輪郭と色。色が null なら文字色。</param>
    private sealed record Font(GlyphTypeface Face, Dictionary<ushort, (ushort Glyph, Color? Color)[]> Glyphs);

    private static Font? Load()
    {
        try
        {
            if (!new Typeface(FontName).TryGetGlyphTypeface(out var face)) return null;
            using var memory = new MemoryStream();
            using (var stream = face.GetFontStream()) stream.CopyTo(memory);
            var glyphs = ReadLayers(memory.ToArray());
            return glyphs.Count > 0 ? new Font(face, glyphs) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException
                                       or IndexOutOfRangeException or OverflowException)
        {
            return null;
        }
    }

    /// <summary>OpenType の COLR 表（色ごとの輪郭）と CPAL 表（色）を読む。</summary>
    private static Dictionary<ushort, (ushort, Color?)[]> ReadLayers(byte[] data)
    {
        ushort U16(int at) => BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(at));
        int I32(int at) => BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(at));

        int colr = 0, cpal = 0;
        for (int i = 0, n = U16(4); i < n; i++)
        {
            int record = 12 + i * 16;
            var tag = Encoding.ASCII.GetString(data, record, 4);
            if (tag == "COLR") colr = I32(record + 8);
            else if (tag == "CPAL") cpal = I32(record + 8);
        }
        var result = new Dictionary<ushort, (ushort, Color?)[]>();
        if (colr == 0 || cpal == 0) return result;

        int colors = cpal + I32(cpal + 8) + U16(cpal + 12) * 4; // 先頭の配色
        int bases = colr + I32(colr + 4), layers = colr + I32(colr + 8);
        for (int i = 0, n = U16(colr + 2); i < n; i++)
        {
            int entry = bases + i * 6, first = U16(entry + 2);
            var list = new (ushort, Color?)[U16(entry + 4)];
            for (int j = 0; j < list.Length; j++)
            {
                int layer = layers + (first + j) * 4, index = U16(layer + 2), at = colors + index * 4;
                list[j] = (U16(layer), index == 0xFFFF ? null : Color.FromArgb(data[at + 3], data[at + 2], data[at + 1], data[at]));
            }
            result[U16(entry)] = list;
        }
        return result;
    }
}
