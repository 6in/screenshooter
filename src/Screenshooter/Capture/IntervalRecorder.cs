using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using Screenshooter.Services;

namespace Screenshooter.Capture;

/// <summary>インターバル撮影が終わった理由。</summary>
internal enum IntervalEnd { Stopped, TimeUp, Full, WindowClosed, DiskFull, SaveFailed }

/// <summary>選んだ範囲を一定の間隔で撮り、一時フォルダに保存する。比較や選別は、終わってから別に行う。</summary>
/// <param name="duration">撮り続ける時間。null なら、止めるか上限まで。</param>
internal sealed class IntervalRecorder(CaptureResult selected, IntervalSession session, TimeSpan interval, TimeSpan? duration, Func<ScreenCursor?> readCursor)
{
    public const int MaxShots = 300;
    /// <summary>空きがこれより少なくなったら終える。ディスクを使い切ると、ほかのアプリも困るため。</summary>
    internal const long MinFreeBytes = 500L * 1024 * 1024;

    private bool _shootNow;

    /// <summary>保存先の空き容量を調べる処理。テストで差し替える。</summary>
    internal Func<long> FreeBytes { get; set; } = () => new DriveInfo(Path.GetPathRoot(session.Folder)!).AvailableFreeSpace;

    /// <summary>終える枚数。テストで減らす。</summary>
    internal int Limit { get; set; } = MaxShots;

    /// <summary>間隔を待たずに1枚撮り、そこから間隔を数え直す。</summary>
    public void ShootNow() => _shootNow = true;

    public async Task<IntervalEnd> RunAsync()
    {
        var frame = new AreaFrame(() => ScreenSnapshot.CurrentArea(selected));
        var panel = new IntervalPanel(duration != null);
        try
        {
            frame.Show();
            panel.Show();
            var clock = Stopwatch.StartNew(); // PC の時刻合わせに影響されないよう、経過時間で数える
            var next = interval;
            while (true)
            {
                if (panel.Stopped) return IntervalEnd.Stopped;
                if (selected.Window != IntPtr.Zero && !NativeMethods.IsWindow(selected.Window)) return IntervalEnd.WindowClosed;

                var now = clock.Elapsed;
                if (_shootNow || now >= next)
                {
                    bool manual = _shootNow;
                    _shootNow = false;
                    try
                    {
                        if (FreeBytes() < MinFreeBytes) return IntervalEnd.DiskFull;
                        await ShootAsync(panel, manual);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return IntervalEnd.SaveFailed; }
                    if (session.Shots.Count >= Limit) return IntervalEnd.Full;
                    if (manual) next = now + interval;
                    else while (next <= clock.Elapsed) next += interval; // 保存が間に合わなければ、その回は飛ばす
                }
                if (now >= duration) return IntervalEnd.TimeUp;
                panel.Update(session.Shots.Count, next - clock.Elapsed, duration - clock.Elapsed);
                await Task.Delay(50);
            }
        }
        finally
        {
            panel.Close();
            frame.Close();
        }
    }

    /// <summary>最小化中や、画面のロック中など撮れないときは、何もせず次の回を待つ。</summary>
    private async Task ShootAsync(IntervalPanel panel, bool manual)
    {
        if (ScreenSnapshot.CurrentArea(selected) is not { } area) return;
        if (!panel.Excluded)
        {
            panel.Opacity = 0;
            await Task.Delay(120); // 表示が消えるのを待つ
        }
        try
        {
            var time = DateTime.Now;
            var cursor = readCursor();
            var v = System.Windows.Forms.SystemInformation.VirtualScreen;
            var visible = ScreenSnapshot.Intersect(area, new Int32Rect(v.X, v.Y, v.Width, v.Height));
            var image = await Task.Run(() => ScreenSnapshot.Grab(area));
            if (image == null) return;
            panel.Opacity = 1;
            // カーソルの位置は、画像の左上からに直して持つ
            if (cursor != null) cursor = cursor with { X = cursor.X - visible.X, Y = cursor.Y - visible.Y };
            await Task.Run(() => session.Add(image, time, manual, cursor));
        }
        catch (Win32Exception) { }
        finally { panel.Opacity = 1; }
    }
}
