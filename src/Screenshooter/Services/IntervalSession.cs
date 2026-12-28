using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Screenshooter.Capture;
using Screenshooter.Models;

namespace Screenshooter.Services;

/// <summary>インターバル撮影の1枚。</summary>
/// <param name="Manual">ホットキーを押して撮った。同じ内容でも重複にしない。</param>
/// <param name="Cursor">撮った瞬間のカーソル。位置は画像の左上から。画像には描き込んでいない。</param>
internal sealed record IntervalShot(string File, DateTime Time, bool Manual, ScreenCursor? Cursor);

/// <summary>
/// インターバル撮影1回分の一時フォルダ。追加するか破棄するまで残す。
/// 選ぶ前の画像がプロジェクトの一覧や AI に見えないよう、画像の保存先ではなく設定の置き場所に作る。
/// </summary>
internal sealed class IntervalSession
{
    private sealed record Info(string Project, string? Title, List<IntervalShot> Shots);

    private readonly Info _info;

    public string Folder { get; }
    /// <summary>撮影を始めたときのプロジェクトの名前。</summary>
    public string ProjectName => _info.Project;
    /// <summary>選んだウィンドウの名前。範囲を選んだときは null。</summary>
    public string? Title => _info.Title;
    /// <summary>撮った順。</summary>
    public IReadOnlyList<IntervalShot> Shots => _info.Shots;

    private static string Root => Path.Combine(AppSettings.SettingsFolder, "Interval");
    private string InfoPath => Path.Combine(Folder, "session.json");

    private IntervalSession(string folder, Info info) => (Folder, _info) = (folder, info);

    public static IntervalSession Create(string project, string? title)
    {
        RemoveEmpty();
        var folder = Path.Combine(Root, $"{DateTime.Now:yyyy-MM-dd_HHmmss}_{Guid.NewGuid().ToString("N")[..4]}");
        Directory.CreateDirectory(folder);
        var s = new IntervalSession(folder, new Info(project, title, []));
        s.Save();
        return s;
    }

    /// <summary>1枚も撮らないうちに落ちたときの、空のフォルダを片付ける。</summary>
    private static void RemoveEmpty()
    {
        try
        {
            foreach (var folder in Directory.GetDirectories(Root))
                if (Directory.GetFiles(folder, "*.png*").Length == 0) Directory.Delete(folder, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>まだ選び終えていない撮影。なければ null。撮影中にも呼ばれるので、何も消さない。</summary>
    public static IntervalSession? FindPending()
    {
        try
        {
            if (!Directory.Exists(Root)) return null;
            return Directory.GetDirectories(Root).OrderDescending().Select(Open).FirstOrDefault(s => s.Shots.Count > 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return null;
    }

    private static IntervalSession Open(string folder)
    {
        Info? info = null;
        try { info = JsonSerializer.Deserialize<Info>(File.ReadAllText(Path.Combine(folder, "session.json")), JsonDefaults.Options); }
        catch (Exception ex) when (ex is IOException or JsonException) { }
        // 記録を読めなくても、写ったものが見えないまま残らないよう、画像から組み立て直す
        info ??= new Info("", null, [.. Directory.GetFiles(folder, "*.png").Order().Select(f => new IntervalShot(Path.GetFileName(f), File.GetLastWriteTime(f), false, null))]);
        info.Shots.RemoveAll(x => x.File != Path.GetFileName(x.File) || !File.Exists(Path.Combine(folder, x.File)));
        return new IntervalSession(folder, info);
    }

    public void Add(BitmapSource image, DateTime time, bool manual, ScreenCursor? cursor)
    {
        var file = $"{_info.Shots.Count + 1:0000}.png";
        ImageFiles.SavePng(image, PathOf(file));
        _info.Shots.Add(new IntervalShot(file, time, manual, cursor));
        Save();
    }

    /// <summary>プロジェクトに追加し終えた1枚を除く。途中で失敗しても、残りだけを選び直せる。</summary>
    public void Remove(IntervalShot shot)
    {
        _info.Shots.Remove(shot);
        Save();
        File.Delete(PathOf(shot.File));
    }

    public byte[] ReadBytes(IntervalShot shot) => File.ReadAllBytes(PathOf(shot.File));

    /// <summary>読み込んだスレッド以外でも保存に使えるよう、画素だけの画像にして返す。</summary>
    public BitmapSource Load(IntervalShot shot)
    {
        var image = ImageProcessor.ToBgr32(ImageFiles.Load(PathOf(shot.File)));
        int w = image.PixelWidth, h = image.PixelHeight;
        var px = new byte[w * h * 4];
        image.CopyPixels(px, w * 4, 0);
        var plain = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, px, w * 4);
        plain.Freeze();
        return plain;
    }

    public void Delete() => Directory.Delete(Folder, true);

    private string PathOf(string file) => Path.Combine(Folder, file);

    /// <summary>ウイルス対策ソフトなどが記録を読んでいる間は置き換えられない。それだけで撮影を終えないよう、少し待ってやり直す。</summary>
    private void Save()
    {
        var text = JsonSerializer.Serialize(_info, JsonDefaults.Options);
        for (int tries = 1; ; tries++)
        {
            try { AtomicFile.WriteText(InfoPath, text); return; }
            catch (Exception ex) when (tries < 10 && ex is (IOException or UnauthorizedAccessException)) { Thread.Sleep(50); }
        }
    }

    /// <summary>撮影時に記録したカーソルを描き込む。</summary>
    public static BitmapSource DrawCursor(BitmapSource image, ScreenCursor cursor)
    {
        int w = image.PixelWidth, h = image.PixelHeight;
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.NearestNeighbor);
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(image, new Rect(0, 0, w, h));
            CursorArt.Draw(dc, cursor.Shape, new Point(cursor.X, cursor.Y), cursor.Size);
        }
        var result = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        result.Render(visual);
        var plain = ImageProcessor.ToBgr32(result);
        plain.Freeze();
        return plain;
    }
}
