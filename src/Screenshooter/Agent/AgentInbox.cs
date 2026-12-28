using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32.SafeHandles;
using Screenshooter.Models;

namespace Screenshooter.Agent;

/// <summary>ほかの手段で撮った画像の受け取り。AI が指定したファイルを、受け取り用フォルダの中に限って読む。</summary>
internal static class AgentInbox
{
    public const long MaxBytes = 50_000_000;

    /// <summary>受け取り用フォルダとして使えない理由。使えるなら null。</summary>
    public static string? Problem(string inbox, string root)
    {
        // 保存先と重なると、公開していない画像や、モザイクで隠す前の元画像を取り込めてしまう
        string a = RealPath(inbox), b = RealPath(root);
        return IsInside(a, b) || IsInside(b, a) ? "受け取り用フォルダは、画像の保存先と重ならない場所にしてください。" : null;
    }

    /// <summary>画像を読み、元のファイルの情報を含まない不透明な画像にして返す。</summary>
    public static BitmapSource Read(string inbox, string root, string file)
    {
        inbox = Path.TrimEndingDirectorySeparator(Path.GetFullPath(inbox));
        var outside = new AgentException($"受け取り用フォルダ（{inbox}）の中の画像だけを追加できます。画像をそこに保存してから、もう一度試してください。");
        if (file.Trim().Length == 0 || file.Any(char.IsControl)) throw new AgentException("file には、画像ファイルの場所を指定してください。");
        // 開く前に文字の上で確かめる。ネットワーク上の場所や機器の名前を開かせないため
        var path = Path.GetFullPath(Path.Combine(inbox, file));
        if (!IsInside(path, inbox) || path.Length <= inbox.Length + 1 || path[(inbox.Length + 1)..].Contains(':')) throw outside;
        if (!Directory.Exists(inbox)) throw new AgentException($"受け取り用フォルダ（{inbox}）がありません。設定を確かめるよう、利用者に伝えてください。");
        if (Problem(inbox, root) is { } problem) throw new AgentException(problem + "設定を直すよう、利用者に伝えてください。");

        FileStream stream;
        try { stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { throw new AgentException($"「{file}」が見つかりません。"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new AgentException($"「{file}」を開けません。保存が終わってから、もう一度試してください。"); }
        using (stream)
        {
            // リンクで外を指していないか、開いたファイルの本当の場所で確かめる
            if (!IsInside(RealPath(stream.SafeFileHandle), RealPath(inbox))) throw outside;
            if (stream.Length > MaxBytes) throw new AgentException($"画像ファイルが大きすぎます。{MaxBytes / 1_000_000}MB までにしてください。");
            return Decode(stream);
        }
    }

    private static BitmapSource Decode(Stream stream)
    {
        var head = new byte[8];
        int read = stream.ReadAtLeast(head, head.Length, false);
        stream.Position = 0;
        bool png = head.AsSpan().SequenceEqual((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        bool jpeg = head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF;
        if (read < head.Length || !png && !jpeg) throw new AgentException("追加できるのは、PNG と JPEG の画像だけです。");
        try
        {
            // 大きすぎる画像を展開しないよう、先に大きさだけを読む
            BitmapDecoder decoder = png
                ? new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.DelayCreation, BitmapCacheOption.None)
                : new JpegBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            var frame = decoder.Frames[0];
            if (!CaptureDocument.IsValidOutputSize(frame.PixelWidth, frame.PixelHeight))
                throw new AgentException($"画像が大きすぎます。幅と高さは {CaptureDocument.MaxOutputSide} まで、合計1億画素までにしてください。");
            BitmapSource image = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
            if (jpeg && Rotation(frame) is var angle and not 0) image = new TransformedBitmap(image, new RotateTransform(angle));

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
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException or IOException or COMException or ArgumentException or OverflowException or InvalidOperationException)
        {
            throw new AgentException("画像を読めません。ファイルが壊れているか、対応していない形式です。");
        }
    }

    /// <summary>カメラで撮った JPEG に付いている、向きの情報。</summary>
    private static int Rotation(BitmapFrame frame)
    {
        try
        {
            return (frame.Metadata as BitmapMetadata)?.GetQuery("/app1/ifd/{ushort=274}") is ushort v ? v switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 } : 0;
        }
        catch (Exception ex) when (ex is NotSupportedException or IOException or COMException or ArgumentException or InvalidOperationException) { return 0; }
    }

    private static bool IsInside(string path, string folder) =>
        (Path.TrimEndingDirectorySeparator(path) + Path.DirectorySeparatorChar).StartsWith(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <summary>リンクをたどった先の場所。</summary>
    private static string RealPath(string folder)
    {
        using var handle = CreateFile(folder, 0, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero); // 属性だけ、フォルダも開く
        return handle.IsInvalid ? throw new IOException("フォルダを確かめられません: " + folder) : RealPath(handle);
    }

    private static string RealPath(SafeFileHandle handle)
    {
        var text = new StringBuilder(1024);
        int length = GetFinalPathNameByHandle(handle, text, text.Capacity, 0);
        if (length > text.Capacity)
        {
            text.EnsureCapacity(length + 1);
            length = GetFinalPathNameByHandle(handle, text, text.Capacity, 0);
        }
        return length > 0 ? text.ToString() : throw new IOException("ファイルの場所を確かめられません。");
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetFinalPathNameByHandle(SafeFileHandle handle, StringBuilder path, int length, uint flags);
}
