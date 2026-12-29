using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Screenshooter.Editing;
using Screenshooter.Models;
using Screenshooter.Services;

namespace Screenshooter.Views;

/// <summary>表示中のタブと次のタブを比べ、違いを示した画像を作る。</summary>
public partial class MainWindow
{
    private const string FrameColor = "#FF1E88E5"; // 違いの赤と見分けられる色

    private void Compare_Click(object sender, RoutedEventArgs e) => CompareWithNext();

    internal void CompareWithNext()
    {
        StopPlayback();
        if (_capturing || OwnedWindows.Count > 0 || _current is not { } current || Tabs.ItemsSource is not IList<EditorSession> tabs) return;
        if (tabs.Count < 2) { Notify("比較するには、タブを2つ以上開いてください。", false); return; }
        Editor.CommitText();
        Editor.Canvas.AbortGesture();
        var next = tabs[(tabs.IndexOf(current) + 1) % tabs.Count];
        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            Try("比較画像を作れません", () =>
            {
                // 元画像ではなく、見えているとおりの画像を比べる。モザイクで隠した部分の違いを表に出さない
                bool loaded = next.IsImageLoaded;
                DiffResult? diff;
                bool resized;
                try
                {
                    var (before, after) = (current.Render(), next.Render());
                    resized = before.PixelWidth != after.PixelWidth || before.PixelHeight != after.PixelHeight;
                    diff = ImageDiff.Compare(before, after);
                }
                finally { if (!loaded) next.ReleaseImage(); }
                var (a, b) = (current.Entry.Title, next.Entry.Title);
                if (diff == null) { Notify($"「{a}」と「{b}」に違いはありません。"); return; }

                var entry = _store.CreateCapture(next.Entry.Project, diff.Image, $"比較: {a} と {b}",
                    $"「{a}」から「{b}」への変化を赤で示しています（{diff.Regions.Count}か所）。" + (resized ? "大きさが違うため、左上をそろえて比べています。" : ""));
                AddEntry(entry, next.Entry);
                OpenEntry(entry);
                if (FindSession(entry) is not { } s) return;
                s.Edit(() => s.Doc.Shapes.AddRange(diff.Regions.Select(r => Frame(r, diff.Image.PixelWidth, diff.Image.PixelHeight))));
                s.Save();
                Notify($"「{a}」と「{b}」の違い{diff.Regions.Count}か所を示した画像を追加しました。");
            });
        }
        finally { Mouse.OverrideCursor = null; }
    }

    /// <summary>違いに重ならないよう、少し外側を囲む。</summary>
    private static ShapeItem Frame(Int32Rect r, int width, int height)
    {
        const int margin = 6, edge = 2;
        return new()
        {
            Kind = ShapeKind.Rectangle, Stroke = FrameColor, StrokeWidth = 3,
            X1 = Math.Max(Math.Min(edge, r.X), r.X - margin), Y1 = Math.Max(Math.Min(edge, r.Y), r.Y - margin),
            X2 = Math.Min(Math.Max(width - edge, r.X + r.Width), r.X + r.Width + margin), Y2 = Math.Min(Math.Max(height - edge, r.Y + r.Height), r.Y + r.Height + margin),
        };
    }
}
