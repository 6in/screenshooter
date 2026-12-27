using System.Runtime.InteropServices;
using System.Windows;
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

    public static string SafeFileName(string title)
    {
        var name = string.Concat(title.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim(' ', '.');
        if (name.Length > 100) name = name[..100].Trim();
        return name.Length == 0 ? "capture" : name;
    }
}
