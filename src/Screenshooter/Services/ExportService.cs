using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Screenshooter.Services;

public static class ExportService
{
    public static void SaveImage(BitmapSource image, string path)
    {
        BitmapEncoder enc = Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg"
            ? new JpegBitmapEncoder { QualityLevel = 92 }
            : new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(image));
        AtomicFile.Write(path, enc.Save);
    }

    /// <summary>通常のビットマップと PNG の両形式でコピーする。</summary>
    public static async Task CopyAsync(BitmapSource image)
    {
        var png = new MemoryStream();
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(image));
        enc.Save(png);

        var data = new DataObject();
        data.SetImage(image);
        data.SetData("PNG", png, false);

        // ほかのアプリがクリップボードを使用中のことがあるので、少し待って再試行する
        for (int attempt = 0; ; attempt++)
        {
            try { Clipboard.SetDataObject(data, true); return; }
            catch (ExternalException) when (attempt < 8) { await Task.Delay(60); }
        }
    }

    /// <summary>クリップボードの画像。なければ null。</summary>
    public static async Task<BitmapSource?> ReadClipboardAsync()
    {
        for (int attempt = 0; ; attempt++)
        {
            try { return Clipboard.GetDataObject() is { } data ? ImageFrom(data) : null; }
            catch (ExternalException) when (attempt < 8) { await Task.Delay(60); }
        }
    }

    internal static BitmapSource? ImageFrom(IDataObject data)
    {
        // PNG なら透明な部分も正しく受け取れる
        if (data.GetDataPresent("PNG") && data.GetData("PNG") is Stream png)
        {
            try
            {
                png.Position = 0;
                return Frozen(BitmapFrame.Create(png, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad), PixelFormats.Bgra32);
            }
            catch (Exception ex) when (ex is NotSupportedException or FileFormatException or IOException) { } // 通常の形式を使う
        }
        // 通常の形式では透明度が正しく入っていないことが多いので無視する
        return data.GetDataPresent(DataFormats.Bitmap, true) && data.GetData(DataFormats.Bitmap, true) is BitmapSource image ? Frozen(image, PixelFormats.Bgr32) : null;
    }

    private static BitmapSource Frozen(BitmapSource image, PixelFormat format)
    {
        // クリップボードの元データから切り離す
        var copy = new WriteableBitmap(new FormatConvertedBitmap(image, format, null, 0));
        copy.Freeze();
        return copy;
    }

    public static string SafeFileName(string title)
    {
        var name = string.Concat(title.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim(' ', '.');
        if (name.Length > 100) name = name[..100].Trim();
        return name.Length == 0 ? "capture" : name;
    }
}
