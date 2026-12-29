using System.Windows.Media;
using System.Windows.Media.Imaging;
using Screenshooter.Models;
using Screenshooter.Services;

namespace Screenshooter.Tests;

/// <summary>エクスプローラーの「送る」で受け取る画像。</summary>
internal static partial class Program
{
    private static void ImportFiles()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_temp, "import")).FullName;
        string Save(string name, BitmapEncoder encoder, BitmapFrame frame)
        {
            encoder.Frames.Add(frame);
            var path = Path.Combine(folder, name);
            using var f = File.Create(path);
            encoder.Save(f);
            return path;
        }
        var noise = BitmapFrame.Create(Noise(90, 60));
        foreach (var path in new[] { Save("a.png", new PngBitmapEncoder(), noise), Save("a.bmp", new BmpBitmapEncoder(), noise), Save("a.tif", new TiffBitmapEncoder(), noise) })
            Check(SameRgb(Px(ImageImport.Read(path)), Px(Noise(90, 60))), "画素が変わる: " + path);
        Check(ImageImport.Read(Save("a.gif", new GifBitmapEncoder(), noise)) is { PixelWidth: 90, PixelHeight: 60 }, "GIF を読めない");

        var clear = BitmapSource.Create(2, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 0, 0, 255, 0, 0, 0, 255, 255 }, 8);
        var flat = ImageImport.Read(Save("clear.png", new PngBitmapEncoder(), BitmapFrame.Create(clear)));
        Check(At(flat, 0, 0) == Colors.White && At(flat, 1, 0) == Color.FromRgb(255, 0, 0), "透明な部分が白にならない");
        var meta = new BitmapMetadata("jpg");
        meta.SetQuery("/app1/ifd/{ushort=274}", (ushort)6);
        Check(ImageImport.Read(Save("photo.jpg", new JpegBitmapEncoder(), BitmapFrame.Create(Solid(Colors.Green, 120, 80), null, meta, null))) is { PixelWidth: 80, PixelHeight: 120 }, "写真の向きが違う");

        var text = Path.Combine(folder, "text.png");
        File.WriteAllText(text, "これは画像ではありません");
        Throws<InvalidDataException>(() => ImageImport.Read(text));
        int side = CaptureDocument.MaxOutputSide + 1;
        var wide = Save("wide.png", new PngBitmapEncoder(), BitmapFrame.Create(BitmapSource.Create(side, 1, 96, 96, PixelFormats.Gray8, null, new byte[side], side)));
        Throws<InvalidDataException>(() => ImageImport.Read(wide));
        Throws<FileNotFoundException>(() => ImageImport.Read(Path.Combine(folder, "ない.png")));

        Check(ImageImport.InNameOrder([@"C:\b\手順10.png", @"C:\b\手順2.png", @"C:\b\手順1.png"]).Select(Path.GetFileName).SequenceEqual(["手順1.png", "手順2.png", "手順10.png"]), "名前順が違う");
    }

    private static void OpenWith()
    {
        var before = OpenWithEntry.Root;
        var root = OpenWithEntry.Root = @"Software\Screenshooter-Tests-" + Guid.NewGuid().ToString("N");
        var user = Microsoft.Win32.Registry.CurrentUser;
        string[] Names(string extension) { using var k = user.OpenSubKey($@"{root}\{extension}\OpenWithProgids"); return k?.GetValueNames() ?? []; }
        try
        {
            // ほかのアプリの登録と、既定のアプリには触れない
            using (var png = user.CreateSubKey(root + @"\.png")) png.SetValue(null, "既定のアプリ");
            using (var k = user.CreateSubKey(root + @"\.png\OpenWithProgids")) k.SetValue("Other.Image", "");
            Check(!OpenWithEntry.IsRegistered, "登録する前から登録済みになる");
            OpenWithEntry.Set(true);
            using (var k = user.OpenSubKey(root + @"\Screenshooter.Image\shell\open\command")) Check((string)k!.GetValue(null)! == $"\"{Environment.ProcessPath}\" \"%1\"", "起動のしかたが違う");
            Check(OpenWithEntry.IsRegistered && OpenWithEntry.Extensions.All(x => Names(x).Contains("Screenshooter.Image")), "登録できない");
            OpenWithEntry.Set(false);
            using (var k = user.OpenSubKey(root + @"\Screenshooter.Image")) Check(k == null && !OpenWithEntry.IsRegistered && OpenWithEntry.Extensions.All(x => !Names(x).Contains("Screenshooter.Image")), "登録を消せない");
            using (var png = user.OpenSubKey(root + @"\.png")) Check((string)png!.GetValue(null)! == "既定のアプリ" && Names(".png").SequenceEqual(["Other.Image"]), "ほかのアプリの登録が変わった");
            OpenWithEntry.Set(false);
        }
        finally { user.DeleteSubKeyTree(root, false); OpenWithEntry.Root = before; }
    }

    private static void SendTo()
    {
        var before = SendToShortcut.Folder;
        SendToShortcut.Folder = Directory.CreateDirectory(Path.Combine(_temp, "送る")).FullName;
        try
        {
            var link = Path.Combine(SendToShortcut.Folder, "Screenshooter.lnk");
            Check(!SendToShortcut.IsRegistered, "登録する前から登録済みになる");
            SendToShortcut.Set(true);
            Check(File.Exists(link) && SendToShortcut.IsRegistered, "登録できない");
            SendToShortcut.Set(true);
            Check(SendToShortcut.IsRegistered, "登録し直せない");
            SendToShortcut.Set(false);
            Check(!File.Exists(link) && !SendToShortcut.IsRegistered, "登録を消せない");
            SendToShortcut.Set(false);
            File.WriteAllText(link, "壊れた登録");
            Check(!SendToShortcut.IsRegistered, "壊れた登録を登録済みとみなす");
        }
        finally { SendToShortcut.Folder = before; }
    }
}
