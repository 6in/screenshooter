using System.Globalization;
using System.Text;

namespace Screenshooter.Services;

/// <summary>画像を自動で切り替える HTML を作る。画質は元のままで、止めたり戻したりできる。</summary>
internal static class Slideshow
{
    public static string Html(string heading, IReadOnlyList<ProjectExporter.Page> pages, double seconds)
    {
        static string H(string s) => ProjectExporter.H(s);
        var slides = new StringBuilder();
        foreach (var p in pages)
        {
            slides.Append($"<figure>\n<img src=\"{H(p.File)}\" alt=\"{H(p.Title)}\">\n<figcaption><b>{p.Number}. {H(p.Title)}</b>");
            if (p.Description.Length > 0) slides.Append($"<span>{H(p.Description)}</span>");
            slides.Append("</figcaption>\n</figure>\n");
        }
        var time = ((int)Math.Round(seconds * 1000)).ToString(CultureInfo.InvariantCulture);
        return $$"""
            <!DOCTYPE html>
            <html lang="ja">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>{{H(heading)}}</title>
            <style>
            * { box-sizing: border-box; }
            body { margin: 0; height: 100vh; display: flex; flex-direction: column; background: #f4f6f9; color: #1f2937; font-family: "Yu Gothic UI", "Hiragino Sans", "Noto Sans JP", sans-serif; line-height: 1.6; overflow-wrap: anywhere; }
            main { flex: 1; min-height: 0; padding: 16px 16px 0; }
            figure { display: none; height: 100%; margin: 0; flex-direction: column; align-items: center; gap: 12px; }
            figure.on { display: flex; }
            img { flex: 0 1 auto; min-height: 0; max-width: 100%; object-fit: contain; }
            figcaption { flex: none; width: 100%; max-width: 960px; height: 6.6em; overflow: auto; }
            figcaption b { display: block; }
            figcaption span { white-space: pre-wrap; }
            nav { display: flex; justify-content: center; align-items: center; gap: 8px; padding: 10px 16px 16px; }
            button { font: inherit; min-width: 84px; padding: 6px 14px; border: 1px solid #b8c2cf; border-radius: 6px; background: #fff; color: inherit; cursor: pointer; }
            button:hover { background: #e8eef6; }
            output { min-width: 72px; text-align: center; }
            </style>
            </head>
            <body>
            <main>
            {{slides}}</main>
            <nav>
            <button id="prev">前へ</button>
            <button id="play">停止</button>
            <button id="next">次へ</button>
            <output id="count"></output>
            </nav>
            <script>
            const slides = [...document.querySelectorAll("figure")], play = document.getElementById("play");
            let at = 0, timer = 0;
            function show(i) {
              slides[at].classList.remove("on");
              at = (i + slides.length) % slides.length;
              slides[at].classList.add("on");
              document.getElementById("count").textContent = (at + 1) + " / " + slides.length;
            }
            function run(on) {
              clearInterval(timer);
              timer = on ? setInterval(() => show(at + 1), {{time}}) : 0;
              play.textContent = on ? "停止" : "再生";
            }
            function move(step) { show(at + step); run(timer !== 0); }
            document.getElementById("prev").onclick = () => move(-1);
            document.getElementById("next").onclick = () => move(1);
            play.onclick = () => run(timer === 0);
            document.onkeydown = e => {
              if (e.key === "ArrowLeft") move(-1);
              else if (e.key === "ArrowRight") move(1);
            };
            show(0);
            run(slides.length > 1 && !matchMedia("(prefers-reduced-motion: reduce)").matches);
            </script>
            </body>
            </html>

            """.ReplaceLineEndings("\n");
    }
}
