using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media.Imaging;
using Screenshooter.Editing;
using Screenshooter.Models;
using Screenshooter.Services;

namespace Screenshooter.Agent;

/// <summary>AI の操作を受けるアプリ側。すべて画面のスレッドで呼ばれる。</summary>
internal interface IAgentHost
{
    /// <summary>AI に公開しているプロジェクト。</summary>
    IEnumerable<Project> AgentProjects { get; }
    /// <summary>出力する順の画像。</summary>
    List<CaptureEntry> AgentEntries(Project project);
    /// <summary>編集状態を開く。書き込むときは、利用者が元に戻せるようタブに開く。</summary>
    EditorSession AgentOpen(CaptureEntry entry, bool write);
    /// <summary>AI が追加できる画像の置き場所と、画像の保存先。追加を許可していなければ null。</summary>
    (string Inbox, string Root)? AgentFolders { get; }
    /// <summary>画像をプロジェクトに加える。利用者の表示は切り替えない。</summary>
    CaptureEntry AgentAdd(Project project, BitmapSource image, string title, string? description);
    /// <summary>名前と説明を書く。null は変えない。</summary>
    void AgentWriteText(EditorSession session, string? title, string? description);
    /// <summary>利用者が説明を入力している途中か。</summary>
    bool IsTypingDescription(EditorSession session);
    /// <summary>利用者が選んでいる色やフォント。</summary>
    ShapeItem AgentStyle { get; }
    /// <param name="changed">画像や説明を変えたか。見ただけなら false。</param>
    void AgentNotify(string text, bool changed);
}

/// <summary>AI に理由を伝えて断る。</summary>
internal sealed class AgentException(string message) : Exception(message);

/// <summary>AI から使える操作。元画像、モザイクの下、利用者の図形には触れさせない。</summary>
internal sealed partial class AgentTools(IAgentHost host)
{
    /// <summary>AI に渡す画像の長辺の上限。これより大きいと AI 側で縮められ、座標がずれるおそれがある。</summary>
    internal const int MaxSide = 1568;

    /// <summary>AI が画像を追加できる、プロジェクトの画像の数の上限。</summary>
    internal const int MaxImages = 500;

    private static readonly JsonSerializerOptions Readable = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static JsonObject Failure(string text) => new() { ["content"] = new JsonArray(TextBlock(text)), ["isError"] = true };

    private static JsonObject TextBlock(string text) => new() { ["type"] = "text", ["text"] = text };

    public JsonObject Call(string tool, JsonObject args)
    {
        try
        {
            return new JsonObject
            {
                ["content"] = tool switch
                {
                    "list_projects" => ListProjects(),
                    "list_images" => ListImages(args),
                    "get_image" => GetImage(args),
                    "add_image" => AddImage(args),
                    "set_image_text" => SetText(args),
                    "add_shapes" => AddShapes(args),
                    "update_shape" => UpdateShape(args),
                    "delete_shapes" => DeleteShapes(args),
                    _ => throw new AgentException("ない道具です: " + tool),
                },
                ["isError"] = false,
            };
        }
        catch (AgentException ex) { return Failure(ex.Message); }
        catch (Exception ex)
        {
            // 例外の文にはファイルの場所などが入るので、AI には渡さず画面に出す
            host.AgentNotify("AI の操作に失敗しました: " + ex.Message, false);
            return Failure("操作できませんでした。詳しい理由は、Screenshooter の画面の下に表示しています。");
        }
    }

    // ---- 見る ----

    private JsonArray ListProjects()
    {
        var list = new JsonArray();
        foreach (var p in host.AgentProjects) list.Add((JsonNode)new JsonObject { ["project"] = p.Name, ["images"] = host.AgentEntries(p).Count });
        var info = new JsonObject { ["projects"] = list };
        if (host.AgentFolders is { } folders) info["inboxFolder"] = folders.Inbox;
        return list.Count > 0 ? Reply(info)
            : throw new AgentException("公開されているプロジェクトがありません。Screenshooter のプロジェクトの「…」で「AI に公開」を選ぶよう、利用者に伝えてください。");
    }

    private JsonArray ListImages(JsonObject args)
    {
        var project = FindProject(args);
        var list = new JsonArray();
        foreach (var e in host.AgentEntries(project))
            list.Add((JsonNode)new JsonObject { ["image"] = e.Id, ["order"] = list.Count + 1, ["title"] = e.Title, ["description"] = e.Description, ["createdAt"] = e.CreatedText });
        host.AgentNotify($"AI が「{project.Name}」の一覧を見ました。", false);
        return Reply(new JsonObject { ["images"] = list });
    }

    private JsonArray GetImage(JsonObject args)
    {
        var s = host.AgentOpen(FindEntry(args), false);
        var view = new ViewMap(s.Doc);
        if (args["region"] is { } region)
            view = view.Zoom(region as JsonObject ?? throw new AgentException("region は x、y、width、height で指定してください。"));
        var reply = Picture(s, view);
        host.AgentNotify($"AI が「{s.Entry.Title}」{(args["region"] == null ? "" : "の一部")}を見ました。", false);
        return reply;
    }

    /// <summary>今の画像と、そこに見えている図形の一覧。</summary>
    private static JsonArray Picture(EditorSession s, ViewMap view, JsonObject? extra = null)
    {
        using var png = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(DocumentRenderer.Render(s.Doc, s.BaseImage, view.Width, view.Height, view.Area)));
        encoder.Save(png);

        // トリミングや region で外れている図形は知らせない
        var area = new Rect(view.Area.X, view.Area.Y, view.Area.Width, view.Area.Height);
        var shapes = new JsonArray();
        foreach (var x in s.Doc.Shapes.Where(x => area.IntersectsWith(DocumentRenderer.Bounds(x)))) shapes.Add((JsonNode)view.Describe(x));
        var info = extra ?? new JsonObject();
        info["title"] = s.Entry.Title;
        info["description"] = s.Entry.Description;
        info["view"] = view.Token;
        info["width"] = view.Width;
        info["height"] = view.Height;
        if (view.Shrink < 1)
        {
            info["scale"] = Math.Round(view.Shrink, 3);
            info["note"] = "縮小した画像です。小さな文字を読むときや、正確な位置が要るときは、get_image の region で一部分を見てください。";
        }
        info["shapes"] = shapes;
        var reply = Reply(info);
        reply.Add((JsonNode)new JsonObject { ["type"] = "image", ["data"] = Convert.ToBase64String(png.ToArray()), ["mimeType"] = "image/png" });
        return reply;
    }

    // ---- 書く ----

    /// <summary>ほかの手段で撮った画像を加える。受け取った時点を撮影日時、今のユーザーを撮影者とする。</summary>
    private JsonArray AddImage(JsonObject args)
    {
        var project = FindProject(args);
        if (host.AgentFolders is not { } folders)
            throw new AgentException("画像の追加は許可されていません。必要なら、Screenshooter の設定で「画像の追加も許可する」をオンにするよう、利用者に伝えてください。");
        var file = Text(args, "file") ?? throw new AgentException("file が必要です。");
        var (title, description) = Words(args);
        if (host.AgentEntries(project).Count >= MaxImages) throw new AgentException($"「{project.Name}」の画像が{MaxImages}枚あるため、これ以上は追加できません。");

        var image = AgentInbox.Read(folders.Inbox, folders.Root, file);
        title ??= Path.GetFileNameWithoutExtension(file).Trim() is { Length: > 0 } name ? name : "画像";
        var entry = host.AgentAdd(project, image, title, description?.ReplaceLineEndings("\r\n"));
        host.AgentNotify($"AI が「{project.Name}」に「{entry.Title}」を追加しました。", true);
        return Reply(new JsonObject
        {
            ["image"] = entry.Id, ["title"] = entry.Title, ["description"] = entry.Description, ["createdAt"] = entry.CreatedText,
            ["width"] = image.PixelWidth, ["height"] = image.PixelHeight,
        });
    }

    /// <summary>名前と説明。指定がなければ null。</summary>
    private static (string? Title, string? Description) Words(JsonObject args)
    {
        var title = Text(args, "title")?.Trim();
        var description = Text(args, "description")?.ReplaceLineEndings("\n").Trim();
        if (title != null && (title.Length is 0 or > 200 || title.Any(char.IsControl))) throw new AgentException("名前は1行で、1～200文字にしてください。");
        if (description?.Length > 10000) throw new AgentException("説明は10000文字以内にしてください。");
        return (title, description);
    }

    private JsonArray SetText(JsonObject args)
    {
        var entry = FindEntry(args);
        var (title, description) = Words(args);
        if (title == null && description == null) throw new AgentException("title か description を指定してください。");

        var s = OpenForWrite(entry);
        string oldTitle = s.Entry.Title, oldDescription = s.Entry.Description;
        if (description != null)
        {
            if (host.IsTypingDescription(s)) throw new AgentException("利用者がこの画像の説明を入力中です。後でもう一度試してください。");
            bool overwrite = args["overwrite"] is JsonValue v && v.TryGetValue(out bool yes) && yes;
            if (!overwrite && oldDescription.Trim().Length > 0 && oldDescription.ReplaceLineEndings("\n").Trim() != description)
                throw new AgentException("この画像には説明がすでにあります。利用者が書き直しを頼んだときだけ、overwrite を true にしてください。今の説明:\n" + oldDescription);
        }
        // 説明の欄は Windows の改行で扱う
        host.AgentWriteText(s, title, description?.ReplaceLineEndings("\r\n"));
        host.AgentNotify($"AI が「{s.Entry.Title}」の{(description == null ? "名前" : title == null ? "説明" : "名前と説明")}を書きました。", true);
        return Reply(new JsonObject
        {
            ["title"] = s.Entry.Title, ["description"] = s.Entry.Description, ["previousTitle"] = oldTitle, ["previousDescription"] = oldDescription,
        });
    }

    private JsonArray AddShapes(JsonObject args)
    {
        var entry = FindEntry(args);
        if (args["shapes"] is not JsonArray { Count: >= 1 and <= 50 } list) throw new AgentException("shapes には、1～50個の図形を指定してください。");
        var s = OpenForWrite(entry);
        var view = CheckView(args, s);
        var added = new List<ShapeItem>();
        int number = s.Doc.NextStepNumber();
        for (int i = 0; i < list.Count; i++)
        {
            try
            {
                var a = list[i] as JsonObject ?? throw new AgentException("図形の形式が違います。");
                var kind = Text(a, "type") switch
                {
                    "rectangle" => ShapeKind.Rectangle,
                    "ellipse" => ShapeKind.Ellipse,
                    "arrow" => ShapeKind.Arrow,
                    "highlight" => ShapeKind.Highlight,
                    "text" => ShapeKind.Text,
                    "step" => ShapeKind.Step,
                    _ => throw new AgentException("type は rectangle、ellipse、arrow、highlight、text、step のどれかにしてください。"),
                };
                var style = host.AgentStyle;
                var x = new ShapeItem
                {
                    Kind = kind, ByAi = true, Stroke = style.Stroke, HighlightColor = style.HighlightColor, StrokeWidth = style.StrokeWidth, FontFamily = style.FontFamily, FontSize = style.FontSize,
                    Number = kind == ShapeKind.Step ? number++ : 0,
                };
                view.Apply(x, a, true);
                if (kind == ShapeKind.Text && a["fill"] == null)
                {
                    // 画面の文字に重なっても読めるよう、背景を付けておく
                    var c = DocumentRenderer.ParseColor(x.Stroke);
                    x.Fill = ImageProcessor.Luminance(c.R, c.G, c.B) > 170 ? "#FF282C34" : "#FFFFFFFF";
                }
                added.Add(x);
            }
            catch (AgentException ex) { throw new AgentException($"{i + 1}番目の図形: {ex.Message}どの図形も追加していません。"); }
        }
        s.Edit(() => s.Doc.Shapes.AddRange(added));
        host.AgentNotify($"AI が「{s.Entry.Title}」に図形を{added.Count}個描きました。", true);
        return Picture(s, view, new JsonObject { ["added"] = new JsonArray([.. added.Select(x => (JsonNode)x.Id)]) });
    }

    private JsonArray UpdateShape(JsonObject args)
    {
        var s = OpenForWrite(FindEntry(args));
        var view = CheckView(args, s);
        var old = FindShape(s, Text(args, "shape"));
        var x = old.Clone();
        view.Apply(x, args, false);
        bool selected = s.Selected == old;
        s.Edit(() => s.Doc.Shapes[s.Doc.Shapes.IndexOf(old)] = x);
        if (selected) s.Selected = x;
        host.AgentNotify($"AI が「{s.Entry.Title}」の図形を直しました。", true);
        return Picture(s, view);
    }

    private JsonArray DeleteShapes(JsonObject args)
    {
        var entry = FindEntry(args);
        if (args["shapes"] is not JsonArray { Count: >= 1 } ids) throw new AgentException("shapes に、消す図形の id を指定してください。");
        var s = OpenForWrite(entry);
        var found = ids.Select(id => FindShape(s, id is JsonValue v && v.TryGetValue(out string? t) ? t : null)).Distinct().ToList();
        s.Edit(() => found.ForEach(s.Doc.RemoveShape));
        if (s.Selected != null && found.Contains(s.Selected)) s.Selected = null;
        host.AgentNotify($"AI が「{s.Entry.Title}」の図形を{found.Count}個消しました。", true);
        return Picture(s, new ViewMap(s.Doc));
    }

    // ---- 補助 ----

    private static JsonArray Reply(JsonObject info) => new(TextBlock(info.ToJsonString(Readable)));

    private static string? Text(JsonObject a, string name) => a[name] switch
    {
        null => null,
        JsonValue v when v.TryGetValue(out string? s) => s,
        _ => throw new AgentException($"{name} は文字列で指定してください。"),
    };

    private Project FindProject(JsonObject args)
    {
        var name = Text(args, "project");
        return host.AgentProjects.FirstOrDefault(p => p.Name == name)
            ?? throw new AgentException($"「{name}」というプロジェクトは公開されていません。list_projects で確かめてください。");
    }

    private CaptureEntry FindEntry(JsonObject args)
    {
        var project = FindProject(args);
        var id = Text(args, "image");
        return host.AgentEntries(project).FirstOrDefault(e => e.Id == id)
            ?? throw new AgentException($"「{project.Name}」に id「{id}」の画像はありません。list_images で確かめてください。");
    }

    private EditorSession OpenForWrite(CaptureEntry entry)
    {
        var s = host.AgentOpen(entry, true);
        return !s.InGesture ? s : throw new AgentException("利用者がこの画像を操作中です。少し待ってから、もう一度試してください。");
    }

    /// <summary>利用者が描いた図形や、モザイクは変更させない。</summary>
    private static ShapeItem FindShape(EditorSession s, string? id)
    {
        var x = s.Doc.Shapes.Find(x => x.Id == id) ?? throw new AgentException($"id「{id}」の図形はありません。get_image で確かめてください。");
        return x.ByAi == true ? x : throw new AgentException($"図形「{id}」は AI が描いたものではないため、変更できません。");
    }

    private static ViewMap CheckView(JsonObject args, EditorSession s)
    {
        return ViewMap.Parse(s.Doc, Text(args, "view")) ?? throw new AgentException("view が今の画像と合いません。get_image で見直し、その結果の座標と view を使ってください。");
    }

    /// <summary>AI が見る画像の座標と、元画像の座標を変換する。</summary>
    private sealed partial class ViewMap
    {
        private readonly CaptureDocument _doc;
        private Int32Rect _crop;

        public int Width { get; private set; }
        public int Height { get; private set; }
        /// <summary>見せる範囲。元画像の座標で持つ。</summary>
        public Int32Rect Area => _crop;
        /// <summary>出力の大きさに対する縮小率。1なら原寸。</summary>
        public double Shrink { get; private set; }
        /// <summary>座標の前提。トリミングやサイズ変更をすると変わる。一部分なら「#」の後にその範囲が続く。</summary>
        public string Token { get; private set; }

        private double ScaleX => (double)_crop.Width / Width;
        private double ScaleY => (double)_crop.Height / Height;
        /// <summary>太さや文字の大きさに使う率。</summary>
        private double Scale => (ScaleX + ScaleY) / 2;

        public ViewMap(CaptureDocument doc)
        {
            _doc = doc;
            Token = "";
            Show(doc.CropRect);
            Token = $"{Width}x{Height}@{_crop.X},{_crop.Y},{_crop.Width},{_crop.Height}";
        }

        /// <summary>範囲を、長辺の上限に収まる大きさで見せる。出力より大きくはしない（縮めて出す画像の、元の細部を見せないため）。</summary>
        private void Show(Int32Rect area)
        {
            _crop = area;
            double w = area.Width * _doc.ScaleX, h = area.Height * _doc.ScaleY;
            Shrink = Math.Min(1, MaxSide / Math.Max(w, h));
            Width = Math.Max(1, (int)Math.Round(w * Shrink));
            Height = Math.Max(1, (int)Math.Round(h * Shrink));
        }

        /// <summary>一部分を大きく見せる。範囲は、全体を見たときの座標で受け取る。はみ出した分は切る。</summary>
        public ViewMap Zoom(JsonObject region)
        {
            double Get(string name) => region[name] is JsonValue n && n.TryGetValue(out double v) && double.IsFinite(v) ? v : throw new AgentException($"region の {name} を数で指定してください。");
            double x = Get("x"), y = Get("y"), w = Get("width"), h = Get("height");
            if (x < 0 || y < 0 || x >= Width || y >= Height) throw new AgentException($"region が画像の外です。x は 0～{Width}、y は 0～{Height} の範囲で、region を付けずに見た画像の座標で指定してください。");
            if (w < 1 || h < 1) throw new AgentException("region の width と height は1以上にしてください。");
            int left = (int)Math.Floor(DocX(x)), top = (int)Math.Floor(DocY(y));
            int right = (int)Math.Ceiling(DocX(Math.Min(Width, x + w))), bottom = (int)Math.Ceiling(DocY(Math.Min(Height, y + h)));
            return Part(new Int32Rect(left, top, Math.Min(right, _crop.X + _crop.Width) - left, Math.Min(bottom, _crop.Y + _crop.Height) - top));
        }

        private ViewMap Part(Int32Rect area)
        {
            var part = new ViewMap(_doc);
            part.Token += $"#{area.X},{area.Y},{area.Width},{area.Height}";
            part.Show(area);
            return part;
        }

        /// <summary>前に返した view から、座標の前提を戻す。今の画像と合わなければ null。</summary>
        public static ViewMap? Parse(CaptureDocument doc, string? token)
        {
            var full = new ViewMap(doc);
            if (token == full.Token) return full;
            if (token == null || !token.StartsWith(full.Token + "#", StringComparison.Ordinal)) return null;
            var n = token[(full.Token.Length + 1)..].Split(',').Select(t => int.TryParse(t, out int v) ? v : -1).ToArray();
            var c = full._crop;
            if (n.Length != 4 || n[0] < c.X || n[1] < c.Y || n[2] < 1 || n[3] < 1 || (long)n[0] + n[2] > c.X + c.Width || (long)n[1] + n[3] > c.Y + c.Height) return null;
            return full.Part(new Int32Rect(n[0], n[1], n[2], n[3]));
        }

        private double ViewX(double x) => (x - _crop.X) / ScaleX;
        private double ViewY(double y) => (y - _crop.Y) / ScaleY;
        private double DocX(double x) => _crop.X + x * ScaleX;
        private double DocY(double y) => _crop.Y + y * ScaleY;

        public JsonObject Describe(ShapeItem s)
        {
            static JsonNode R(double v) => Math.Round(v, 1);
            bool own = s.ByAi == true;
            var o = new JsonObject { ["id"] = s.Id, ["type"] = s.Kind.ToString().ToLowerInvariant(), ["editable"] = own };
            switch (s.Kind)
            {
                case ShapeKind.Arrow:
                    o["x1"] = R(ViewX(s.X1));
                    o["y1"] = R(ViewY(s.Y1));
                    o["x2"] = R(ViewX(s.X2));
                    o["y2"] = R(ViewY(s.Y2));
                    if (!s.IsCurved) break;
                    o["viaX"] = R(ViewX(s.MidPoint.X));
                    o["viaY"] = R(ViewY(s.MidPoint.Y));
                    break;
                case ShapeKind.Step or ShapeKind.Cursor:
                    o["x"] = R(ViewX(s.X1));
                    o["y"] = R(ViewY(s.Y1));
                    if (s.Kind == ShapeKind.Step) o["number"] = s.Number;
                    break;
                default:
                    var b = DocumentRenderer.Bounds(s);
                    var at = s.Kind == ShapeKind.Text ? new Point(s.X1, s.Y1) : b.TopLeft;
                    o["x"] = R(ViewX(at.X));
                    o["y"] = R(ViewY(at.Y));
                    o["width"] = R(b.Width / ScaleX);
                    o["height"] = R(b.Height / ScaleY);
                    // 利用者の文字は、塗りつぶしの下に隠している場合があるので渡さない。見えていれば画像で読める
                    if (s.Kind == ShapeKind.Text && own) o["text"] = s.Text;
                    break;
            }
            if (!own) return o;
            o["color"] = "#" + (s.Kind == ShapeKind.Highlight ? s.HighlightColor : s.Stroke)[^6..];
            if (s.Kind is ShapeKind.Text or ShapeKind.Step) o["size"] = R(s.FontSize / Scale);
            else if (s.Kind != ShapeKind.Highlight) o["strokeWidth"] = R(s.StrokeWidth / Scale);
            return o;
        }

        /// <summary>指定された項目だけを図形に反映する。</summary>
        /// <param name="create">新しい図形なら、位置をすべて必須にする。</param>
        public void Apply(ShapeItem s, JsonObject a, bool create)
        {
            var allowed = s.Kind switch
            {
                ShapeKind.Rectangle or ShapeKind.Ellipse => "x y width height color fill strokeWidth",
                ShapeKind.Highlight => "x y width height color",
                ShapeKind.Arrow => "x1 y1 x2 y2 viaX viaY color strokeWidth",
                ShapeKind.Text => "x y text size color fill",
                _ => "x y size color",
            };
            foreach (var (name, _) in a)
                if (!allowed.Split(' ').Contains(name) && name is not ("type" or "project" or "image" or "view" or "shape"))
                    throw new AgentException($"{s.Kind.ToString().ToLowerInvariant()} では {name} を使えません。使えるのは {allowed.Replace(" ", "、")} です。");

            double Position(string name, double current, double max)
            {
                if (a[name] == null) return create ? throw new AgentException($"{name} が必要です。") : current;
                double v = Number(name);
                return v >= 0 && v <= max ? v : throw new AgentException($"{name} が画像の外です（0～{max}）。");
            }
            double Number(string name) => a[name] is JsonValue n && n.TryGetValue(out double v) && double.IsFinite(v) ? v : throw new AgentException($"{name} は数で指定してください。");
            double Ranged(string name, double min, double max) => Number(name) is var v && v >= min && v <= max ? v : throw new AgentException($"{name} は {min}～{max} にしてください。");

            switch (s.Kind)
            {
                case ShapeKind.Rectangle or ShapeKind.Ellipse or ShapeKind.Highlight:
                    var b = s.Box;
                    double x = Position("x", ViewX(b.X), Width), y = Position("y", ViewY(b.Y), Height);
                    double w = Position("width", b.Width / ScaleX, Width), h = Position("height", b.Height / ScaleY, Height);
                    if (w < 2 || h < 2) throw new AgentException("width と height は2以上にしてください。");
                    s.X1 = DocX(x);
                    s.Y1 = DocY(y);
                    s.X2 = DocX(x + w);
                    s.Y2 = DocY(y + h);
                    break;
                case ShapeKind.Arrow:
                    double x1 = Position("x1", ViewX(s.X1), Width), y1 = Position("y1", ViewY(s.Y1), Height);
                    double x2 = Position("x2", ViewX(s.X2), Width), y2 = Position("y2", ViewY(s.Y2), Height);
                    if (Math.Abs(x1 - x2) + Math.Abs(y1 - y2) < 4) throw new AgentException("矢印が短すぎます。");
                    if (a["viaX"] == null != (a["viaY"] == null)) throw new AgentException("viaX と viaY は一緒に指定してください。");
                    s.X1 = DocX(x1);
                    s.Y1 = DocY(y1);
                    s.X2 = DocX(x2);
                    s.Y2 = DocY(y2);
                    if (a["viaX"] != null) s.MidPoint = new Point(DocX(Position("viaX", 0, Width)), DocY(Position("viaY", 0, Height)));
                    break;
                default:
                    s.X1 = s.X2 = DocX(Position("x", ViewX(s.X1), Width));
                    s.Y1 = s.Y2 = DocY(Position("y", ViewY(s.Y1), Height));
                    break;
            }
            if (s.Kind == ShapeKind.Text && (create || a["text"] != null))
            {
                var text = (Text(a, "text") ?? "").ReplaceLineEndings("\n").TrimEnd();
                s.Text = text.Length is > 0 and <= 1000 ? text : throw new AgentException("text は1～1000文字にしてください。");
            }
            if (a["size"] != null) s.FontSize = Ranged("size", 8, 300) * Scale;
            if (a["strokeWidth"] != null) s.StrokeWidth = Ranged("strokeWidth", 1, 60) * Scale;
            if (Text(a, "color") is { } color)
            {
                if (s.Kind == ShapeKind.Highlight) s.HighlightColor = Opaque(color);
                else s.Stroke = Opaque(color);
            }
            if (Text(a, "fill") is { } fill) s.Fill = fill == "none" ? null : Opaque(fill);
        }

        private static string Opaque(string color) =>
            HexColor().IsMatch(color) ? "#FF" + color[1..].ToUpperInvariant() : throw new AgentException($"色「{color}」は #RRGGBB で指定してください。");

        [GeneratedRegex(@"^#[0-9A-Fa-f]{6}\z")] private static partial Regex HexColor();
    }
}
