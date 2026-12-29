using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Screenshooter.Models;

namespace Screenshooter.Services;

/// <summary>利用者が選んだ画像ファイルの読み込み。</summary>
public static class ImageImport
{
    /// <summary>画像を読む。形式は Windows が読めるものすべて。動く画像は最初の1枚だけを使う。読めなければ InvalidDataException。</summary>
    public static BitmapSource Read(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        try
        {
            // 大きすぎる画像を展開しないよう、先に大きさだけを読む
            var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
            if (!CaptureDocument.IsValidOutputSize(frame.PixelWidth, frame.PixelHeight))
                throw new InvalidDataException($"画像が大きすぎます。幅と高さは {CaptureDocument.MaxOutputSide} まで、合計1億画素までです。");
            return Flatten(frame);
        }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException or COMException or ArgumentException or OverflowException or InvalidOperationException)
        {
            throw new InvalidDataException("画像ではないか、対応していない形式です。", ex);
        }
    }

    /// <summary>元のファイルの情報を含まない、不透明な画像にする。カメラで撮った写真は、向きの情報どおりに回す。</summary>
    internal static BitmapSource Flatten(BitmapFrame frame)
    {
        BitmapSource image = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        if (Rotation(frame) is var angle and not 0) image = new TransformedBitmap(image, new RotateTransform(angle));

        int w = image.PixelWidth, h = image.PixelHeight;
        var px = new byte[w * h * 4];
        image.CopyPixels(px, w * 4, 0);
        // 透明な部分は白にする
        for (int i = 0; i < px.Length; i += 4)
        {
            int a = px[i + 3];
            if (a == 255) continue;
            for (int c = 0; c < 3; c++) px[i + c] = (byte)((px[i + c] * a + 255 * (255 - a) + 127) / 255);
            px[i + 3] = 255;
        }
        var result = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, px, w * 4);
        result.Freeze();
        return result;
    }

    /// <summary>JPEG に付いている、向きの情報。</summary>
    private static int Rotation(BitmapFrame frame)
    {
        if (frame.Decoder is not JpegBitmapDecoder) return 0;
        try
        {
            return (frame.Metadata as BitmapMetadata)?.GetQuery("/app1/ifd/{ushort=274}") is ushort v ? v switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 } : 0;
        }
        catch (Exception ex) when (ex is NotSupportedException or IOException or COMException or ArgumentException or InvalidOperationException) { return 0; }
    }

    /// <summary>「手順2」が「手順10」より前に来る、エクスプローラーと同じ名前順。</summary>
    internal static List<string> InNameOrder(IEnumerable<string> files) =>
        [.. files.OrderBy(Path.GetFileName, Comparer<string?>.Create((a, b) => StrCmpLogicalW(a ?? "", b ?? "")))];

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int StrCmpLogicalW(string a, string b);
}
