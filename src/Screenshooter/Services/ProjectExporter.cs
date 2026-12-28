using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace Screenshooter.Services;

/// <param name="Folder">この中に、出力のたびに新しいフォルダを作る。</param>
public sealed record ExportRequest(string Name, string Heading, IReadOnlyList<CaptureEntry> Entries, string Folder, bool Html, bool Markdown,
    bool Slideshow = false, bool Gif = false, double Seconds = 2)
{
    /// <summary>進み具合の全体の数。GIF は、画像の後にもう一度全部を処理する。</summary>
    public int Steps => Entries.Count * (Gif ? 2 : 1);
}

/// <summary>プロジェクトの画像を書き出し、それを並べた HTML と Markdown を作る。</summary>
public static partial class ProjectExporter
{
    internal sealed record Page(int Number, string Title, string Description, string File, int Width, int Height);

    /// <summary>出力したフォルダの場所を返す。途中で失敗か中止をしたら、作りかけのフォルダは残さない。</summary>
    /// <param name="render">書き込みを反映した画像を作る。画面のスレッドで呼ぶ。</param>
    public static async Task<string> ExportAsync(ExportRequest request, Func<CaptureEntry, BitmapSource> render, IProgress<int>? progress = null, CancellationToken cancel = default)
    {
        var target = NewFolder(request);
        var temp = Path.Combine(request.Folder, ".tmp-" + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(temp);
        try
        {
            // 文書を作らないなら、画像だけをそのまま置く
            var sub = request.Html || request.Markdown || request.Slideshow || request.Gif ? "images/" : "";
            Directory.CreateDirectory(Path.Combine(temp, sub));
            var pages = new List<Page>();
            foreach (var entry in request.Entries)
            {
                cancel.ThrowIfCancellationRequested();
                int number = pages.Count + 1;
                var file = sub + ImageName(number, request.Entries.Count, entry.Title);
                try
                {
                    var image = render(entry);
                    await Task.Run(() => ImageFiles.SavePng(image, Path.Combine(temp, file)), CancellationToken.None);
                    pages.Add(new Page(number, OneLine(entry.Title), entry.Description.ReplaceLineEndings("\n").Trim(), file, image.PixelWidth, image.PixelHeight));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or NotSupportedException or FileFormatException)
                {
                    throw new IOException($"「{entry.Title}」を出力できません。{ex.Message}", ex);
                }
                progress?.Report(number);
            }
            cancel.ThrowIfCancellationRequested();
            if (request.Html) AtomicFile.WriteText(Path.Combine(temp, "index.html"), Html(OneLine(request.Heading), pages));
            if (request.Markdown) AtomicFile.WriteText(Path.Combine(temp, "README.md"), Markdown(OneLine(request.Heading), pages));
            if (request.Slideshow) AtomicFile.WriteText(Path.Combine(temp, "slideshow.html"), Slideshow.Html(OneLine(request.Heading), pages, request.Seconds));
            if (request.Gif)
                await Task.Run(() => AtomicFile.Write(Path.Combine(temp, "animation.gif"), s =>
                    AnimatedGif.Write(s, [.. pages.Select(p => (p.Width, p.Height))], i => ImageFiles.Load(Path.Combine(temp, pages[i].File)),
                        request.Seconds, n => progress?.Report(pages.Count + n), cancel)), CancellationToken.None);
            Directory.Move(temp, target);
            return target;
        }
        catch
        {
            try { Directory.Delete(temp, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    private static string NewFolder(ExportRequest request)
    {
        var path = Path.Combine(request.Folder, $"{ExportService.SafeFileName(request.Name)}_{DateTime.Now:yyyyMMdd-HHmmss}");
        var result = path;
        for (int i = 2; Path.Exists(result); i++) result = $"{path}_{i}";
        return result;
    }

    /// <summary>並び順の番号と名前。HTML や Markdown のリンクで特別な意味を持つ文字は使わない。</summary>
    internal static string ImageName(int number, int total, string title)
    {
        var clean = UnsafeInLink().Replace(ExportService.SafeFileName(title), "_").Trim('_', '.');
        var text = new StringBuilder();
        var e = StringInfo.GetTextElementEnumerator(clean);
        while (e.MoveNext() && text.Length + e.GetTextElement().Length <= 60) text.Append(e.GetTextElement()); // 絵文字の途中で切らない
        var digits = number.ToString("D" + Math.Max(2, total.ToString().Length));
        return text.Length > 0 ? $"{digits}_{text}.png" : digits + ".png";
    }

    private static string OneLine(string text) => WhiteSpace().Replace(text, " ").Trim();

    // ---- HTML ----

    /// <summary>WebUtility.HtmlEncode は絵文字まで数値にして読みにくくするので、必要な文字だけを置き換える。</summary>
    internal static string H(string s) =>
        s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#39;");

    private static string Html(string heading, List<Page> pages)
    {
        var b = new StringBuilder();
        b.Append($$"""
            <!DOCTYPE html>
            <html lang="ja">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>{{H(heading)}}</title>
            <style>
            body { margin: 0; background: #f4f6f9; color: #1f2937; font-family: "Yu Gothic UI", "Hiragino Sans", "Noto Sans JP", sans-serif; line-height: 1.75; overflow-wrap: anywhere; }
            main { max-width: 960px; margin: 0 auto; padding: 40px 24px 64px; }
            h1 { font-size: 1.9rem; line-height: 1.4; margin: 0 0 24px; }
            nav, section { background: #fff; border: 1px solid #dde3ea; border-radius: 8px; padding: 20px 24px; margin-bottom: 24px; }
            nav ol { margin: 0; padding-left: 1.6em; }
            a { color: #1f5fbf; }
            h2 { font-size: 1.25rem; line-height: 1.5; margin: 0 0 8px; }
            p { white-space: pre-wrap; margin: 0 0 16px; }
            img { display: block; max-width: 100%; height: auto; margin: 0 auto; border: 1px solid #dde3ea; }
            @media print {
              body { background: #fff; }
              main { max-width: none; padding: 0; }
              nav, section { border: 0; padding: 0; }
              section { break-inside: avoid; }
              h2, p { break-after: avoid; }
              img { max-height: 85vh; width: auto; }
            }
            </style>
            </head>
            <body>
            <main>
            <h1>{{H(heading)}}</h1>

            """);
        if (pages.Count > 1)
        {
            b.Append("<nav aria-label=\"目次\">\n<ol>\n");
            foreach (var p in pages) b.Append($"<li><a href=\"#p{p.Number}\">{H(p.Title)}</a></li>\n");
            b.Append("</ol>\n</nav>\n");
        }
        foreach (var p in pages)
        {
            b.Append($"<section id=\"p{p.Number}\">\n<h2>{p.Number}. {H(p.Title)}</h2>\n");
            if (p.Description.Length > 0) b.Append($"<p>{H(p.Description)}</p>\n");
            b.Append($"<a href=\"{H(p.File)}\"><img src=\"{H(p.File)}\" width=\"{p.Width}\" height=\"{p.Height}\" alt=\"{H(p.Title)}\"></a>\n</section>\n");
        }
        b.Append("</main>\n</body>\n</html>\n");
        return b.ToString().ReplaceLineEndings("\n");
    }

    // ---- Markdown ----

    private static string Markdown(string heading, List<Page> pages)
    {
        var b = new StringBuilder($"# {Escape(heading)}\n");
        foreach (var p in pages)
        {
            b.Append($"\n## {p.Number}. {Escape(p.Title)}\n");
            if (p.Description.Length > 0) b.Append('\n').Append(Paragraphs(p.Description)).Append('\n');
            b.Append($"\n![{Escape(p.Title)}]({p.File})\n");
        }
        return b.ToString();
    }

    /// <summary>改行を保つ。行頭の「- 」や「1. 」は、箇条書きとして生かす。</summary>
    private static string Paragraphs(string text)
    {
        var lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            var line = Escape(lines[i].TrimEnd());
            line = BlockMark().Replace(line, m => m.Groups[1].Value + "\\" + m.Groups[2].Value); // 見出しや区切り線になるのを防ぐ
            bool more = i + 1 < lines.Length && line.Length > 0 && lines[i + 1].Trim().Length > 0;
            lines[i] = more ? line + "  " : line;
        }
        return string.Join('\n', lines);
    }

    /// <summary>書いたとおりの文字で表示されるようにする。URL はリンクとして働くよう、そのまま残す。</summary>
    private static string Escape(string text) =>
        UrlOrMark().Replace(text, m => m.Value.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? m.Value : "\\" + m.Value);

    [GeneratedRegex(@"[\s#%&()\[\]<>'`!{}+;,=@~^$]+")] private static partial Regex UnsafeInLink();
    [GeneratedRegex(@"\s+")] private static partial Regex WhiteSpace();
    [GeneratedRegex(@"https?://[!-;=?-_a-z~]+|[\\`*_\[\]<>&~]", RegexOptions.IgnoreCase)] private static partial Regex UrlOrMark();
    [GeneratedRegex(@"^(\s*)(#|(?:-\s*){3,}$|=+$|\+(?=\s))")] private static partial Regex BlockMark();
}
