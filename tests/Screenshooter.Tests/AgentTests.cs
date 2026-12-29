using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Screenshooter.Agent;
using Screenshooter.Editing;
using Screenshooter.Models;
using Screenshooter.Services;

namespace Screenshooter.Tests;

/// <summary>AI エージェント（MCP）からの操作。</summary>
internal static partial class Program
{
    private sealed class FakeHost(ProjectStore store) : IAgentHost
    {
        public List<Project> Projects { get; } = [];
        public Dictionary<string, EditorSession> Sessions { get; } = [];
        public bool Typing { get; set; }
        public string Notified { get; private set; } = "";
        public IEnumerable<Project> AgentProjects => Projects.Where(p => p.OpenToAi);
        public ShapeItem AgentStyle { get; } = new();
        public List<CaptureEntry> AgentEntries(Project project) => ProjectStore.InOrder(project, store.LoadEntries(project));
        public EditorSession AgentOpen(CaptureEntry entry, bool write) => Sessions.TryGetValue(entry.Id, out var s) ? s : Sessions[entry.Id] = new EditorSession(store, entry);
        public void AgentWriteText(EditorSession s, string? title, string? description)
        {
            if (title != null) s.Rename(title);
            if (description != null) s.Describe(description);
        }
        public (string Inbox, string Root)? AgentFolders { get; set; }
        public CaptureEntry AgentAdd(Project project, BitmapSource image, string title, string? description) => store.CreateCapture(project, image, title, description);
        public bool IsTypingDescription(EditorSession session) => Typing;
        public void AgentNotify(string text, bool changed) => Notified = text;
    }

    private static JsonObject Json(string text) => JsonNode.Parse(text)!.AsObject();
    internal static bool IsError(JsonObject reply) => (bool)reply["isError"]!;
    internal static string ReplyText(JsonObject reply) => (string)reply["content"]![0]!["text"]!;
    internal static JsonObject Info(JsonObject reply) => !IsError(reply) ? Json(ReplyText(reply)) : throw new Exception("断られた: " + ReplyText(reply));

    internal static BitmapSource Picture(JsonObject reply)
    {
        using var png = new MemoryStream(Convert.FromBase64String((string)reply["content"]![1]!["data"]!));
        return BitmapFrame.Create(png, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
    }

    private static (FakeHost Host, EditorSession Session, Func<string, string, JsonObject> Call) NewAgent(BitmapSource image)
    {
        var store = NewStore();
        var host = new FakeHost(store);
        var open = store.CreateProject("公開");
        open.OpenToAi = true;
        host.Projects.AddRange([store.CreateProject("秘密"), open]);
        var entry = store.CreateCapture(open, image, "画面");
        store.CreateCapture(host.Projects[0], image, "見せない");
        var session = host.AgentOpen(entry, true);
        var tools = new AgentTools(host);
        JsonObject Call(string tool, string args)
        {
            var a = Json("{" + args + "}");
            a.TryAdd("project", "公開");
            a.TryAdd("image", entry.Id);
            return tools.Call(tool, a);
        }
        return (host, session, Call);
    }

    private static void AgentAccess()
    {
        var (host, session, call) = NewAgent(Solid(Colors.White));
        var list = Info(call("list_projects", ""))["projects"]!.AsArray();
        Check(list.Count == 1 && (string)list[0]!["project"]! == "公開" && (int)list[0]!["images"]! == 1, "公開していないプロジェクトが見える");
        Check((string)Info(call("list_images", ""))["images"]![0]!["image"]! == session.Entry.Id, "画像の一覧が違う");
        var secret = host.AgentEntries(host.Projects[0])[0].Id;
        foreach (var tool in new[] { "list_images", "get_image", "set_image_text", "add_shapes", "update_shape", "delete_shapes" })
        {
            var reply = call(tool, $"\"project\":\"秘密\",\"image\":\"{secret}\",\"title\":\"x\"");
            Check(IsError(reply) && ReplyText(reply).Contains("公開されていません") && reply["content"]!.AsArray().Count == 1, tool + ": 公開していないプロジェクトを使える");
        }
        Check(IsError(call("get_image", $"\"image\":\"{secret}\"")), "別のプロジェクトの画像が見える");
        Check(IsError(call("get_image", "\"image\":\"..\"")), "フォルダの外を指せる");
        host.Projects[1].OpenToAi = false;
        Check(IsError(call("get_image", "")) && IsError(call("list_projects", "")), "公開をやめても使える");
        host.Projects[1].OpenToAi = true;

        // 読めないときの理由にはファイルの場所が入るので、AI には渡さない
        host.Sessions.Clear();
        File.WriteAllText(session.Entry.DocumentPath, "{");
        var broken = call("get_image", "");
        Check(IsError(broken) && !ReplyText(broken).Contains('\\') && host.Notified.Contains("失敗"), "失敗の伝え方が違う: " + ReplyText(broken));
    }

    private static void AgentHidesRedacted()
    {
        // 左半分が赤、右半分が青。赤い部分をモザイク等で隠し、青い部分だけにトリミングする
        var image = Solid(Colors.Blue, 400, 200);
        var noise = Noise(400, 200);
        foreach (var mode in Enum.GetValues<RedactionMode>())
        {
            var (_, session, call) = NewAgent(noise);
            session.Edit(() =>
            {
                var s = Shape(ShapeKind.Redaction, 40, 40, 240, 140);
                s.Redaction = mode;
                session.Doc.Shapes.Add(s);
                var hidden = Shape(ShapeKind.Text, 260, 40, 260, 40);
                hidden.Text = "利用者の秘密";
                session.Doc.Shapes.Add(hidden);
            });
            var reply = call("get_image", "");
            var info = Info(reply);
            Check(SameRgb(Px(Picture(reply)), Px(session.Render())), mode + ": 反映後の画像と違う");
            byte[] seen = Px(new CroppedBitmap(Picture(reply), new Int32Rect(60, 60, 160, 60))), raw = Px(new CroppedBitmap(noise, new Int32Rect(60, 60, 160, 60)));
            int same = 0;
            for (int i = 0; i < raw.Length; i += 4) if (seen[i] == raw[i] && seen[i + 1] == raw[i + 1] && seen[i + 2] == raw[i + 2]) same++;
            Check(same < 20, $"{mode}: 元の画素が渡った ({same})");
            Check(!ReplyText(reply).Contains("利用者の秘密"), "利用者の文字の中身が渡った");
            // 隠した図形も利用者の図形も、変えたり消したりできない
            foreach (var s in info["shapes"]!.AsArray())
            {
                Check(!(bool)s!["editable"]!, "変更できることになっている");
                var before = session.Doc.ToJson();
                Check(IsError(call("update_shape", $"\"view\":\"{info["view"]}\",\"shape\":\"{s["id"]}\",\"x\":1,\"y\":1")), "利用者の図形を動かせる");
                Check(IsError(call("delete_shapes", $"\"shapes\":[\"{s["id"]}\"]")) && session.Doc.ToJson() == before, "利用者の図形を消せる");
            }
        }

        var (_, cropped, callCropped) = NewAgent(image);
        cropped.Edit(() =>
        {
            cropped.Doc.Shapes.Add(Shape(ShapeKind.Rectangle, 10, 10, 60, 60));
            cropped.Doc.SetCrop(new Rect(200, 0, 200, 200));
        });
        var after = callCropped("get_image", "");
        Check(Picture(after).PixelWidth == 200 && Info(after)["shapes"]!.AsArray().Count == 0, "トリミングで外した部分が渡った");
    }

    private static void AgentRegion()
    {
        // 縦長のページ。全体は 251x1568 に縮むが、一部分なら原寸で見える
        var noise = Noise(1280, 8000);
        var (_, session, call) = NewAgent(noise);
        var full = call("get_image", "");
        var info = Info(full);
        Check(Picture(full) is { PixelWidth: 251, PixelHeight: 1568 } && Math.Abs((double)info["scale"]! - 0.196) < 0.001 && ((string)info["note"]!).Contains("region"), "縮めたことが伝わらない");
        string Region(double x, double y, double w, double h) => FormattableString.Invariant($"\"region\":{{\"x\":{x},\"y\":{y},\"width\":{w},\"height\":{h}}}");
        var part = call("get_image", Region(50, 784, 100, 98));
        info = Info(part);
        var seen = Picture(part);
        var at = ((string)info["view"]!).Split('#')[1].Split(',').Select(int.Parse).ToArray();
        Check(Math.Abs(at[0] - 255) <= 1 && at[1] == 4000 && Math.Abs(at[2] - 510) <= 2 && at[3] == 500 && info["scale"] == null, "範囲が違う: " + info["view"]);
        Check(seen.PixelWidth == at[2] && seen.PixelHeight == at[3] && SameRgb(Px(seen), Px(new CroppedBitmap(noise, new Int32Rect(at[0], at[1], at[2], at[3])))), "原寸で見えない");

        // 一部分の座標のまま描け、同じ範囲で返る。ほかの範囲の図形は一覧に出ない
        var reply = call("add_shapes", $$"""
            "view":"{{info["view"]}}","shapes":[{"type":"rectangle","x":100,"y":50,"width":200,"height":80,"strokeWidth":4},{"type":"step","x":400,"y":300,"size":30}]
            """);
        info = Info(reply);
        var s = session.Doc.Shapes[0];
        Check(s.X1 == at[0] + 100 && s.Y1 == at[1] + 50 && s.X2 == at[0] + 300 && s.Y2 == at[1] + 130 && s.StrokeWidth == 4 && session.Doc.Shapes[1].FontSize == 30, "描いた位置が違う");
        Check(Picture(reply).PixelHeight == 500 && (double)info["shapes"]![0]!["x"]! == 100 && (double)info["shapes"]![0]!["y"]! == 50, "同じ範囲で返らない");
        Check(Info(call("get_image", Region(0, 0, 251, 200)))["shapes"]!.AsArray().Count == 0, "見えない図形が一覧に出る");
        Info(call("update_shape", $"\"view\":\"{info["view"]}\",\"shape\":\"{s.Id}\",\"x\":120"));
        Check(session.Doc.Shapes[0].X1 == at[0] + 120 && session.Doc.Shapes[0].Y1 == at[1] + 50, "一部分の座標で直せない");

        // はみ出した分は切り、外と誤った指定は断る
        Check(Picture(call("get_image", Region(200, 1500, 500, 500))) is { PixelHeight: >= 340 and <= 350 }, "はみ出した範囲を切らない");
        foreach (var bad in new[] { Region(251, 0, 10, 10), Region(-1, 0, 10, 10), Region(0, 0, 0, 10), "\"region\":{\"x\":1}", "\"region\":5" }) Check(IsError(call("get_image", bad)), "誤った範囲を断らない: " + bad);
        var token = ((string)info["view"]!).Split('#')[0];
        foreach (var bad in new[] { "#", "#0,0,10", "#-5,0,10,10", "#1279,0,10,10", "#0,0,2147483647,1", "#a,b,c,d", "x" })
            Check(IsError(call("add_shapes", $"\"view\":\"{token}{bad}\",\"shapes\":[{{\"type\":\"step\",\"x\":1,\"y\":1}}]")), "誤った view を断らない: " + bad);
        session.Edit(() => session.Doc.SetCrop(new Rect(0, 0, 1280, 7000)));
        Check(IsError(call("add_shapes", $"\"view\":\"{info["view"]}\",\"shapes\":[{{\"type\":\"step\",\"x\":1,\"y\":1}}]")), "トリミングの後も古い範囲で描ける");

        // 大きく見ても、モザイクの下と、縮めて出す画像の元の細部は見せない
        (_, session, call) = NewAgent(noise);
        session.Edit(() =>
        {
            foreach (var (mode, i) in Enum.GetValues<RedactionMode>().Select((m, i) => (m, i)))
            {
                var r = Shape(ShapeKind.Redaction, 100, 1000 + i * 300, 500, 1200 + i * 300);
                r.Redaction = mode;
                session.Doc.Shapes.Add(r);
            }
        });
        double k = 1568.0 / 8000;
        for (int i = 0; i < 3; i++)
        {
            part = call("get_image", Region(120 * k, (1020 + i * 300) * k, 200 * k, 100 * k));
            at = ((string)Info(part)["view"]!).Split('#')[1].Split(',').Select(int.Parse).ToArray();
            byte[] shown = Px(Picture(part)), raw = Px(new CroppedBitmap(noise, new Int32Rect(at[0], at[1], at[2], at[3])));
            int same = 0;
            for (int j = 0; j < raw.Length; j += 4) if (shown[j] == raw[j] && shown[j + 1] == raw[j + 1] && shown[j + 2] == raw[j + 2]) same++;
            Check(same < 20, $"一部分を見ると、隠した画素が渡る ({same})");
            Check(SameRgb(shown, Px(new CroppedBitmap(session.Render(), new Int32Rect(at[0], at[1], at[2], at[3])))), "一部分が、出力する画像と違う");
        }
        session.Edit(() => session.Doc.SetOutputSize(320, 2000));
        Check(Picture(call("get_image", Region(0, 0, 100, 100))) is { PixelWidth: <= 130, PixelHeight: <= 130 }, "縮めて出す画像を、元の細かさで見せる");
    }

    private static void AgentCoordinates()
    {
        // 3200x1800 を (400,200) から 2400x1200 に切り抜き、1800x900 に縮める。AI には 1568x784 で見える
        var (_, session, call) = NewAgent(Solid(Colors.White, 3200, 1800));
        session.Edit(() => { session.Doc.SetCrop(new Rect(400, 200, 2400, 1200)); session.Doc.SetOutputSize(1800, 900); });
        var got = call("get_image", "");
        var view = (string)Info(got)["view"]!;
        Check(Picture(got) is { PixelWidth: AgentTools.MaxSide, PixelHeight: 784 }, "渡す画像の大きさが違う");

        var reply = call("add_shapes", $$"""
            "view":"{{view}}","shapes":[
              {"type":"rectangle","x":100,"y":200,"width":300,"height":100,"color":"#FF0000","strokeWidth":4},
              {"type":"arrow","x1":900,"y1":100,"x2":700,"y2":400,"color":"#0000ff"},
              {"type":"arrow","x1":100,"y1":700,"x2":500,"y2":700,"viaX":300,"viaY":600},
              {"type":"step","x":1000,"y":500,"color":"#00AA00","size":30},
              {"type":"step","x":1100,"y":500},
              {"type":"text","x":1200,"y":600,"text":"ここを\nクリック","size":24}]
            """);
        var info = Info(reply);
        var shapes = session.Doc.Shapes;
        Check(shapes.Count == 6 && info["added"]!.AsArray().Count == 6 && shapes.All(s => s.ByAi == true), "図形が追加されない");
        Check(shapes[3].Number == 1 && shapes[4].Number == 2 && shapes[5].Text == "ここを\nクリック" && shapes[5].Fill != null, "番号か文字が違う");
        // 返る画像の、頼んだ位置に描かれている
        var seen = Picture(reply);
        Color red = Color.FromRgb(255, 0, 0), blue = Color.FromRgb(0, 0, 255);
        foreach (var (x, y) in new[] { (100, 250), (400, 250), (250, 200), (250, 300) }) Check(Near(At(seen, x, y), red, 40), $"矩形の線が {x},{y} にない: {At(seen, x, y)}");
        Check(Near(At(seen, 250, 250), Colors.White) && Near(At(seen, 92, 250), Colors.White) && Near(At(seen, 408, 250), Colors.White), "矩形の線の位置がずれている");
        var tip = Marked(seen, blue);
        Check(Math.Abs(tip.Left - 700) <= 3 && Math.Abs(tip.Bottom - 400) <= 3, "矢印の先端が違う: " + tip);
        // 一覧の座標は、頼んだ値に戻る
        var told = info["shapes"]!.AsArray();
        void Same(int i, string name, double value) => Check(Math.Abs((double)told[i]![name]! - value) <= 0.1, $"{i} の {name} が違う: {told[i]![name]}");
        Same(0, "x", 100); Same(0, "y", 200); Same(0, "width", 300); Same(0, "height", 100); Same(0, "strokeWidth", 4);
        Same(1, "x2", 700); Same(1, "y2", 400); Same(2, "viaX", 300); Same(2, "viaY", 600); Same(3, "x", 1000); Same(3, "size", 30); Same(5, "y", 600);

        // 蛍光ペン: 色を指定でき、線の太さは受け付けない
        var marked = call("add_shapes", $"\"view\":\"{view}\",\"shapes\":[{{\"type\":\"highlight\",\"x\":600,\"y\":600,\"width\":200,\"height\":40,\"color\":\"#00FF00\"}}]");
        var mark = Info(marked)["shapes"]!.AsArray()[6]!;
        Check((string)mark["type"]! == "highlight" && (string)mark["color"]! == "#00FF00" && Math.Abs((double)mark["width"]! - 200) <= 0.1 && mark["strokeWidth"] == null, "蛍光ペンの一覧が違う: " + mark);
        Check(At(Picture(marked), 700, 620) is { G: 255, R: < 200 } && Near(At(Picture(marked), 700, 660), Colors.White), "蛍光ペンが頼んだ位置にない");
        session.Undo();
        Check(IsError(call("add_shapes", $"\"view\":\"{view}\",\"shapes\":[{{\"type\":\"highlight\",\"x\":1,\"y\":1,\"width\":9,\"height\":9,\"strokeWidth\":3}}]")) && session.Doc.Shapes.Count == 6, "蛍光ペンに線の太さを指定できる");

        // 一部だけの修正、元に戻す
        var id = shapes[0].Id;
        told = Info(call("update_shape", $"\"view\":\"{view}\",\"shape\":\"{id}\",\"x\":150"))["shapes"]!.AsArray();
        Same(0, "x", 150); Same(0, "y", 200); Same(0, "width", 300);
        session.Undo();
        Check(Math.Abs(session.Doc.Shapes[0].X1 - (400 + 100 * 2400 / 1568.0)) < 0.01, "修正を元に戻せない");
        Check(Info(call("delete_shapes", $"\"shapes\":[\"{session.Doc.Shapes[3].Id}\"]"))["shapes"]!.AsArray().Count == 5 && session.Doc.Shapes[3].Number == 1, "消せないか、番号が詰まらない");
        session.Undo();
        session.Undo();
        Check(session.Doc.Shapes.Count == 0, "まとめて追加した図形を1回で戻せない");

        // 1つでも誤りがあれば何も追加しない
        void Refused(string args, string reason)
        {
            var r = call("add_shapes", args);
            Check(IsError(r) && ReplyText(r).Contains(reason) && session.Doc.Shapes.Count == 0, $"断らないか、理由が違う: {ReplyText(r)}");
        }
        const string good = "{\"type\":\"step\",\"x\":1,\"y\":1}";
        Refused($"\"view\":\"{view}\",\"shapes\":[{good},{{\"type\":\"step\",\"x\":1600,\"y\":1}}]", "2番目");
        Refused($"\"view\":\"{view}\",\"shapes\":[{{\"type\":\"redaction\",\"x\":1,\"y\":1}}]", "type");
        Refused($"\"view\":\"{view}\",\"shapes\":[{{\"type\":\"step\",\"x\":1,\"y\":1,\"width\":5}}]", "width");
        Refused($"\"view\":\"{view}\",\"shapes\":[{{\"type\":\"step\",\"x\":\"1\",\"y\":1}}]", "数で");
        Refused($"\"view\":\"{view}\",\"shapes\":[{{\"type\":\"step\",\"x\":1,\"y\":1,\"color\":\"red\"}}]", "#RRGGBB");
        Refused($"\"view\":\"{view}\",\"shapes\":[{{\"type\":\"rectangle\",\"x\":1,\"y\":1}}]", "width が必要");
        Refused($"\"shapes\":[{good}]", "view");
        session.Edit(() => session.Doc.SetCrop(null));
        Refused($"\"view\":\"{view}\",\"shapes\":[{good}]", "get_image");
        view = (string)Info(call("get_image", ""))["view"]!;
        session.BeginGesture();
        Refused($"\"view\":\"{view}\",\"shapes\":[{good}]", "操作中");
        session.CancelGesture();
        Info(call("add_shapes", $"\"view\":\"{view}\",\"shapes\":[{good}]"));

        // 保存しても印が残り、AI が描いていない図形の JSON は変わらない
        session.Selected = session.Doc.Shapes[0];
        session.DuplicateSelected();
        session.Save();
        var json = File.ReadAllText(session.Entry.DocumentPath);
        Check(CaptureDocument.FromJson(json).Shapes.Select(s => s.ByAi == true).SequenceEqual([true, false]) && json.Split("byAi").Length == 2, "AI が描いた印の保存が違う");
    }

    /// <summary>指定した色に近い画素の範囲。</summary>
    private static Rect Marked(BitmapSource image, Color color)
    {
        var px = Px(image);
        var r = Rect.Empty;
        for (int i = 0; i < px.Length; i += 4)
            if (Near(Color.FromRgb(px[i + 2], px[i + 1], px[i]), color, 60)) r.Union(new Point(i / 4 % image.PixelWidth, i / 4 / image.PixelWidth));
        return r;
    }

    private static void AgentText()
    {
        var (host, session, call) = NewAgent(Solid(Colors.White));
        var info = Info(call("set_image_text", "\"title\":\"連絡先を入力\",\"description\":\"一行目\\n二行目\""));
        Check(session.Entry.Title == "連絡先を入力" && session.Doc.Description == "一行目\r\n二行目" && (string)info["previousTitle"]! == "画面", "名前か説明が書かれない");
        Check(!IsError(call("set_image_text", "\"description\":\"一行目\\n二行目\"")), "同じ説明を断った");
        var refused = call("set_image_text", "\"title\":\"別\",\"description\":\"上書き\"");
        Check(IsError(refused) && ReplyText(refused).Contains("二行目") && session.Entry.Title == "連絡先を入力" && session.Doc.Description!.StartsWith("一行目"), "説明を黙って上書きした");
        host.Typing = true;
        Check(IsError(call("set_image_text", "\"description\":\"上書き\",\"overwrite\":true")), "入力中の説明を書き換えた");
        host.Typing = false;
        Check((string)Info(call("set_image_text", "\"description\":\"上書き\",\"overwrite\":true"))["previousDescription"]! == "一行目\r\n二行目" && session.Doc.Description == "上書き", "頼まれた上書きができない");
        Check(IsError(call("set_image_text", "\"title\":\" \"")) && IsError(call("set_image_text", "\"title\":\"a\\nb\"")) && IsError(call("set_image_text", "")), "使えない名前を断らない");
    }

    private static void AgentAddsImages()
    {
        var user = ProjectStore.CurrentUser;
        var (host, _, call) = NewAgent(Solid(Colors.White));
        var root = Path.GetDirectoryName(host.Projects[0].Folder)!;
        var inbox = root + "-inbox";
        Directory.CreateDirectory(Path.Combine(inbox, "sub"));
        int Count() => host.AgentEntries(host.Projects[1]).Count;
        JsonObject Add(string file, string more = "") => call("add_image", $"\"file\":{JsonValue.Create(file)!.ToJsonString()}{more}");
        void Refused(string file, string reason)
        {
            int before = Count();
            var r = Add(file);
            Check(IsError(r) && ReplyText(r).Contains(reason) && Count() == before, $"断らないか、理由が違う: {file}: {ReplyText(r)}");
        }
        try
        {
            ProjectStore.CurrentUser = () => "今の 利用者";
            var shot = Path.Combine(inbox, "ログイン画面.png");
            ImageFiles.SavePng(Noise(320, 200), shot);
            File.SetLastWriteTime(shot, new DateTime(2020, 1, 1));

            // 許可するまで使えず、置き場所も知らせない
            Refused(shot, "許可されていません");
            Check(Info(call("list_projects", ""))["inboxFolder"] == null, "許可していないのに場所が渡った");
            host.AgentFolders = (inbox, root);
            Check((string)Info(call("list_projects", ""))["inboxFolder"]! == inbox, "置き場所を知らせない");

            // 画素はそのまま。日時は受け取った時点、撮影者は今のユーザー
            var start = DateTime.Now;
            var info = Info(Add(shot));
            var added = host.AgentEntries(host.Projects[1]).Single(e => e.Id == (string)info["image"]!);
            Check(SameRgb(Px(ImageFiles.Load(added.OriginalPath)), Px(Noise(320, 200))) && added.Title == "ログイン画面" && File.Exists(shot), "追加した画像か名前が違う");
            Check(added.CreatedAt >= start.AddSeconds(-1) && added.CreatedAt <= DateTime.Now && EvidenceBand.Describe(added) is var band && band.Time.StartsWith("撮影日時: " + added.CreatedAt.ToString("yyyy/MM/dd HH:mm:ss")) && band.User == "撮影者: 今の 利用者", "撮影情報が違う");
            info = Info(Add(@"sub\..\ログイン画面.png", ",\"title\":\"手順1\",\"description\":\"一行目\\n二行目\""));
            added = host.AgentEntries(host.Projects[1]).Single(e => e.Id == (string)info["image"]!);
            Check(added.Title == "手順1" && added.Description == "一行目\r\n二行目", "名前か説明が入らない");
            Check(!IsError(call("get_image", $"\"image\":\"{added.Id}\"")), "追加した画像を見られない");
            Check(IsError(Add(shot, ",\"project\":\"秘密\"")) && IsError(Add(shot, ",\"title\":\"a\\nb\"")), "公開していないプロジェクトか、使えない名前を断らない");

            // 透明な部分は白、JPEG は向きの情報どおりに回す
            var clear = BitmapSource.Create(2, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 0, 0, 255, 0, 0, 0, 255, 255 }, 8);
            ImageFiles.SavePng(clear, Path.Combine(inbox, "clear.png"));
            BitmapSource Original(JsonObject r) => ImageFiles.Load(host.AgentEntries(host.Projects[1]).Single(e => e.Id == (string)Info(r)["image"]!).OriginalPath);
            var flat = Original(Add("clear.png"));
            Check(At(flat, 0, 0) == Colors.White && At(flat, 1, 0) == Color.FromRgb(255, 0, 0), "透明な部分が白にならない");
            var meta = new BitmapMetadata("jpg");
            meta.SetQuery("/app1/ifd/{ushort=274}", (ushort)6);
            var jpeg = new JpegBitmapEncoder { QualityLevel = 95 };
            jpeg.Frames.Add(BitmapFrame.Create(Solid(Colors.Green, 120, 80), null, meta, null));
            using (var f = File.Create(Path.Combine(inbox, "photo.jpg"))) jpeg.Save(f);
            Check(Original(Add("photo.jpg")) is { PixelWidth: 80, PixelHeight: 120 }, "JPEG の向きが違う");

            // フォルダの外、リンクの先、画像でないもの
            var outside = Path.Combine(root + "-outside");
            Directory.CreateDirectory(outside);
            ImageFiles.SavePng(Noise(), Path.Combine(outside, "x.png"));
            ImageFiles.SavePng(Noise(), Path.Combine(root + "-inbox2.png"));
            var secret = host.AgentEntries(host.Projects[0])[0].OriginalPath;
            foreach (var f in new[] { secret, Path.Combine(outside, "x.png"), @"..\" + Path.GetFileName(outside) + @"\x.png", root + "-inbox2.png", @"\\localhost\c$\x.png", @"\\?\" + shot, inbox, "ログイン画面.png:a" })
                Refused(f, "中の画像だけ");
            var link = Path.Combine(inbox, "link");
            using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{outside}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!) p.WaitForExit();
            Check(File.Exists(Path.Combine(link, "x.png")), "確認用のリンクを作れない");
            Refused(@"link\x.png", "中の画像だけ");
            Directory.Delete(link);
            Refused("ない.png", "見つかりません");
            Refused("", "場所を指定"); Check(IsError(Add("CON")) && IsError(Add("NUL.png")), "機器の名前を断らない");
            File.WriteAllText(Path.Combine(inbox, "text.png"), "これは画像ではありません");
            Refused("text.png", "PNG と JPEG");
            File.WriteAllBytes(Path.Combine(inbox, "broken.png"), File.ReadAllBytes(shot)[..40]);
            Refused("broken.png", "読めません");
            using (File.Open(shot, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite)) Refused(shot, "開けません");
            var wide = new PngBitmapEncoder();
            wide.Frames.Add(BitmapFrame.Create(BitmapSource.Create(CaptureDocument.MaxOutputSide + 1, 1, 96, 96, PixelFormats.Gray8, null, new byte[CaptureDocument.MaxOutputSide + 1], CaptureDocument.MaxOutputSide + 1)));
            using (var f = File.Create(Path.Combine(inbox, "wide.png"))) wide.Save(f);
            Refused("wide.png", "大きすぎ");

            // 保存先と重なるフォルダは使えない
            Check(AgentInbox.Problem(inbox, root) == null && AgentInbox.Problem(root, root) != null && AgentInbox.Problem(host.Projects[0].Folder, root) != null && AgentInbox.Problem(Path.GetDirectoryName(root)!, root) != null, "保存先との重なりの判定が違う");
            host.AgentFolders = (root, root);
            Refused(secret, "重ならない");
        }
        finally { ProjectStore.CurrentUser = user; }
    }

    private static void McpProtocol()
    {
        var calls = new List<string>();
        McpServer Server() => new((tool, args) => { calls.Add(tool + args.ToJsonString()); return Task.FromResult(new JsonObject { ["content"] = new JsonArray(), ["isError"] = false }); });
        List<JsonObject> Talk(params string[] lines)
        {
            var output = new MemoryStream();
            Server().RunAsync(new MemoryStream(Encoding.UTF8.GetBytes(string.Join("\n", lines) + "\n")), output).Wait();
            var bytes = output.ToArray();
            Check(bytes.Length == 0 || bytes[0] == (byte)'{', "先頭に余計なものがある");
            return [.. Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(Json)];
        }
        const string meta = "\"_meta\":{\"io.modelcontextprotocol/protocolVersion\":\"2026-07-28\",\"io.modelcontextprotocol/clientCapabilities\":{}}";
        string Modern(int id, string method, string more = "") => $"{{\"jsonrpc\":\"2.0\",\"id\":{id},\"method\":\"{method}\",\"params\":{{{meta}{more}}}}}";

        // これまでの版: initialize で始める
        var old = Talk("""{"jsonrpc":"2.0","id":"a","method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"t","version":"1"}}}""",
            """{"jsonrpc":"2.0","method":"notifications/initialized"}""",
            """{"jsonrpc":"2.0","id":2,"method":"tools/list"}""",
            """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"list_images","arguments":{"project":"日本語"}}}""",
            """{"jsonrpc":"2.0","id":4,"method":"resources/list"}""");
        Check(old.Count == 4 && (string)old[0]["id"]! == "a" && (string)old[0]["result"]!["protocolVersion"]! == "2025-06-18" && old[0]["result"]!["serverInfo"] != null, "initialize の返事が違う");
        var tools = old[1]["result"]!["tools"]!.AsArray();
        Check(tools.Count == 8 && tools.All(t => (string)t!["inputSchema"]!["type"]! == "object" && t["description"] != null) && old[1]["result"]!["resultType"] == null, "道具の一覧が違う");
        Check(calls.Single().StartsWith("list_images") && (bool)old[2]["result"]!["isError"]! == false && (int)old[3]["error"]!["code"]! == -32601, "呼び出しか、ない命令の返事が違う");
        Check((string)Talk("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"1999-01-01"}}""")[0]["result"]!["protocolVersion"]! == "2025-11-25", "知らない版への返事が違う");

        // 新しい版: 要求ごとに版を示す
        var now = Talk(Modern(1, "server/discover"), Modern(2, "tools/list"), Modern(3, "tools/call", ",\"name\":\"list_projects\""), Modern(4, "tools/call", ",\"name\":\"capture\""),
            Modern(5, "tools/list").Replace("2026-07-28", "2099-01-01"), Modern(6, "tools/list").Replace("clientCapabilities", "x"), """{"jsonrpc":"2.0","id":7,"method":"tools/list"}""");
        Check((string)now[0]["result"]!["supportedVersions"]![0]! == "2026-07-28" && now.Take(3).All(r => (string)r["result"]!["resultType"]! == "complete"), "新しい版の返事が違う");
        Check(now[1]["result"]!["ttlMs"] != null && now[1]["result"]!["cacheScope"] != null && (int)now[3]["error"]!["code"]! == -32602, "一覧の期限か、ない道具の返事が違う");
        Check((int)now[4]["error"]!["code"]! == -32022 && (string)now[4]["error"]!["data"]!["supported"]![0]! == "2026-07-28", "合わない版の返事が違う");
        Check((int)now[5]["error"]!["code"]! == -32602 && (int)now[6]["error"]!["code"]! == -32602, "足りない _meta を断らない");
        var broken = Talk("こわれた", "[]", "{\"id\":1,\"id\":2,\"method\":\"ping\"}", """{"jsonrpc":"2.0","id":9,"method":"ping"}""");
        Check((int)broken[0]["error"]!["code"]! == -32700 && (int)broken[1]["error"]!["code"]! == -32600 && (int)broken[^1]["id"]! == 9, "壊れた行で止まる");
    }

    private static void AgentPipeConnection()
    {
        var name = "Screenshooter-Test-" + Guid.NewGuid().ToString("N");
        var none = AgentPipe.SendAsync("x", [], name).GetAwaiter().GetResult();
        Check(IsError(none) && ReplyText(none).Contains("接続できません"), "つながらないことを伝えない");
        var big = new string('あ', 300_000);
        using (var pipe = new AgentPipe((tool, args) => Task.FromResult(AgentTools.Failure(tool + (string)args["a"]! + big)), name))
        {
            var replies = Task.WhenAll(Enumerable.Range(0, 5).Select(i => AgentPipe.SendAsync("道具", new JsonObject { ["a"] = "改行\n" + i }, name))).GetAwaiter().GetResult();
            for (int i = 0; i < 5; i++) Check(ReplyText(replies[i]) == "道具改行\n" + i + big, "同時の依頼か、大きな返事が壊れる");
        }
        Thread.Sleep(200);
        Check(IsError(AgentPipe.SendAsync("x", [], name).GetAwaiter().GetResult()), "止めた後もつながる");
    }
}
