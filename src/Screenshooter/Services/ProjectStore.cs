using System.ComponentModel;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;
using Microsoft.VisualBasic.FileIO;
using Screenshooter.Models;

namespace Screenshooter.Services;

public static class AtomicFile
{
    /// <summary>書き込み途中で落ちても元のファイルを壊さないよう、一時ファイル経由で置き換える。</summary>
    public static void Write(string path, Action<Stream> write)
    {
        var temp = path + ".tmp";
        using (var fs = File.Create(temp)) write(fs);
        File.Move(temp, path, true);
    }

    public static void WriteText(string path, string text) =>
        Write(path, s => s.Write(System.Text.Encoding.UTF8.GetBytes(text)));
}

/// <summary>project.json の内容。</summary>
public sealed class ProjectData
{
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public List<string> OpenTabs { get; set; } = [];
    public string? ActiveTab { get; set; }

    /// <summary>出力する順に並べた画像の ID。ここにない画像は、撮った順で最後に続く。</summary>
    public List<string> Order { get; set; } = [];
    /// <summary>一覧も出力する順で表示する。false は新しい順。</summary>
    public bool ShowInOrder { get; set; }
    /// <summary>出力から外した画像の ID。</summary>
    public List<string> OutputExcluded { get; set; } = [];
    /// <summary>出力する文書の見出し。null はプロジェクト名。</summary>
    public string? OutputHeading { get; set; }
    /// <summary>AI エージェントに見せて、書き込ませる。</summary>
    public bool OpenToAi { get; set; }
}

public sealed class Project(string folder, ProjectData data) : INotifyPropertyChanged
{
    public string Folder { get; private set; } = folder;
    public ProjectData Data { get; } = data;
    public string Name => Path.GetFileName(Folder);

    public bool OpenToAi
    {
        get => Data.OpenToAi;
        set
        {
            Data.OpenToAi = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(OpenToAi)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    internal void MoveTo(string folder)
    {
        Folder = folder;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));
    }
}

/// <summary>画像フォルダ1つ。</summary>
public sealed class CaptureEntry(Project project, string id, string title, DateTime createdAt, string description = "") : INotifyPropertyChanged
{
    private BitmapSource? _thumbnail;
    private string _title = title;

    public Project Project { get; internal set; } = project;
    public string Id { get; } = id;
    public DateTime CreatedAt { get; } = createdAt;
    public string CreatedText => CreatedAt.ToString("yyyy/MM/dd HH:mm");
    public string Folder => Path.Combine(Project.Folder, Id);
    public string OriginalPath => Path.Combine(Folder, "original.png");
    public string DocumentPath => Path.Combine(Folder, "document.json");
    public string ThumbnailPath => Path.Combine(Folder, "thumbnail.png");

    public string Title
    {
        get => _title;
        set { _title = value; Raise(nameof(Title)); }
    }

    public string Description { get; set; } = description;

    /// <summary>撮影か複製をした人。記録がなければ null。</summary>
    public string? Author { get; init; }
    public bool Duplicated { get; init; }

    public BitmapSource? Thumbnail
    {
        get
        {
            if (_thumbnail == null && File.Exists(ThumbnailPath))
            {
                try { _thumbnail = ImageFiles.Load(ThumbnailPath); }
                catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException or UnauthorizedAccessException) { }
            }
            return _thumbnail;
        }
        set { _thumbnail = value; Raise(nameof(Thumbnail)); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public static class ImageFiles
{
    /// <summary>ファイルをロックしないよう、すべて読み込んでから返す。</summary>
    public static BitmapSource Load(string path)
    {
        using var fs = File.OpenRead(path);
        var frame = BitmapFrame.Create(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        frame.Freeze();
        return frame;
    }

    public static void SavePng(BitmapSource image, string path) => AtomicFile.Write(path, s =>
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(image));
        enc.Save(s);
    });
}

/// <summary>プロジェクトと画像フォルダの読み書き。</summary>
public sealed class ProjectStore
{
    public const string DefaultProjectName = "未分類";
    private const string ProjectFile = "project.json";

    /// <summary>撮影者として記録する名前。テストや説明用の画像では差し替える。</summary>
    internal static Func<string> CurrentUser { get; set; } = () => Environment.UserName;

    public string Root { get; }

    public ProjectStore(string root)
    {
        Root = Path.GetFullPath(root);
        Directory.CreateDirectory(Root);
    }

    // ---- プロジェクト ----

    /// <summary>project.json のあるフォルダだけをプロジェクトとして扱う。1つもなければ「未分類」を作る。</summary>
    public List<Project> LoadProjects()
    {
        var list = new List<Project>();
        foreach (var dir in Directory.EnumerateDirectories(Root))
        {
            var file = Path.Combine(dir, ProjectFile);
            if (!File.Exists(file)) continue;
            ProjectData data;
            try
            {
                data = JsonSerializer.Deserialize<ProjectData>(File.ReadAllText(file), JsonDefaults.Options) ?? new();
                data.OpenTabs ??= [];
                data.Order ??= [];
                data.OutputExcluded ??= [];
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                data = new ProjectData(); // タブの記憶だけなので、壊れていても画像は開ける
            }
            list.Add(new Project(dir, data));
        }
        if (list.Count == 0) list.Add(CreateProject(DefaultProjectName));
        return [.. list.OrderBy(p => p.Name != DefaultProjectName).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>使えない名前なら理由を返す。問題なければ null。</summary>
    public string? ValidateProjectName(string name, Project? renaming = null)
    {
        if (string.IsNullOrWhiteSpace(name)) return "名前を入力してください。";
        if (name.Length > 80) return "名前は80文字以内にしてください。";
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return "名前に \\ / : * ? \" < > | は使えません。";
        if (name.StartsWith('.') || name.EndsWith('.') || name != name.Trim()) return "名前の前後に空白やピリオドは使えません。";
        var stem = name.Split('.')[0].TrimEnd().ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL"
            || (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsDigit(stem[3])))
            return "この名前は Windows で予約されているため使えません。";
        bool sameFolder = renaming != null && string.Equals(renaming.Name, name, StringComparison.OrdinalIgnoreCase);
        if (!sameFolder && Path.Exists(Path.Combine(Root, name))) return "同じ名前のプロジェクトまたはファイルが既にあります。";
        return null;
    }

    public Project CreateProject(string name)
    {
        if (ValidateProjectName(name) is { } error) throw new ArgumentException(error);
        var project = new Project(Path.Combine(Root, name), new ProjectData());
        Directory.CreateDirectory(project.Folder);
        SaveProject(project);
        return project;
    }

    public void SaveProject(Project p) =>
        AtomicFile.WriteText(Path.Combine(p.Folder, ProjectFile), JsonSerializer.Serialize(p.Data, JsonDefaults.Options));

    public void RenameProject(Project p, string name)
    {
        if (ValidateProjectName(name, p) is { } error) throw new ArgumentException(error);
        if (p.Name == name) return;
        var target = Path.Combine(Root, name);
        Directory.Move(p.Folder, target);
        p.MoveTo(target);
    }

    public void DeleteProject(Project p) => Recycle(p.Folder);

    // ---- 画像 ----

    public List<CaptureEntry> LoadEntries(Project project)
    {
        var list = new List<CaptureEntry>();
        foreach (var dir in Directory.EnumerateDirectories(project.Folder))
        {
            var id = Path.GetFileName(dir);
            if (id.StartsWith('.')) continue;
            var docPath = Path.Combine(dir, "document.json");
            if (!File.Exists(docPath) || !File.Exists(Path.Combine(dir, "original.png"))) continue;
            string title = "（読み込めません）" + id, description = "";
            string? author = null;
            bool duplicated = false;
            DateTime created = Directory.GetCreationTime(dir);
            try
            {
                var doc = CaptureDocument.FromJson(File.ReadAllText(docPath));
                title = doc.Title;
                description = doc.Description ?? "";
                created = doc.CreatedAt;
                (author, duplicated) = (doc.Author, doc.Duplicated == true);
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException or UnauthorizedAccessException) { }
            list.Add(new CaptureEntry(project, id, title, created, description) { Author = author, Duplicated = duplicated });
        }
        return [.. list.OrderByDescending(e => e.CreatedAt).ThenByDescending(e => e.Id)];
    }

    /// <summary>出力する順に並べる。</summary>
    public static List<CaptureEntry> InOrder(Project project, IEnumerable<CaptureEntry> entries)
    {
        var index = new Dictionary<string, int>();
        foreach (var id in project.Data.Order) index.TryAdd(id, index.Count);
        return [.. entries.OrderBy(e => index.GetValueOrDefault(e.Id, int.MaxValue)).ThenBy(e => e.CreatedAt).ThenBy(e => e.Id)];
    }

    /// <summary>キャプチャ画像から新しい画像フォルダを作る。</summary>
    /// <param name="takenAt">撮影した日時。省くと現在。</param>
    public CaptureEntry CreateCapture(Project project, BitmapSource image, string? title = null, string? description = null, DateTime? takenAt = null)
    {
        var now = takenAt ?? DateTime.Now;
        var id = NewCaptureId(project, now);

        var doc = new CaptureDocument
        {
            Title = string.IsNullOrWhiteSpace(title) ? now.ToString("yyyy-MM-dd HH.mm.ss") : title.Trim(),
            CreatedAt = now,
            Description = description,
            Author = CurrentUser(),
            ImageWidth = image.PixelWidth,
            ImageHeight = image.PixelHeight,
        };

        return AddFolder(project, id, doc, path => ImageFiles.SavePng(image, path));
    }

    /// <summary>元画像と編集内容をコピーし、同じプロジェクトの新しい画像にする。</summary>
    public CaptureEntry DuplicateCapture(CaptureEntry source)
    {
        var doc = LoadDocument(source);
        doc.Title += " のコピー";
        doc.CreatedAt = DateTime.Now;
        doc.Author = CurrentUser();
        doc.Duplicated = true;
        return AddFolder(source.Project, NewCaptureId(source.Project, doc.CreatedAt), doc, path =>
        {
            File.Copy(source.OriginalPath, path);
            foreach (var name in ImageNames(doc))
                if (PastedImagePath(source, name) is { } from && File.Exists(from)) File.Copy(from, Path.Combine(Path.GetDirectoryName(path)!, name));
        });
    }

    // ---- 貼り付けた画像 ----

    private static IEnumerable<string> ImageNames(CaptureDocument doc) => doc.Shapes.Select(s => s.ImageFile).OfType<string>().Distinct();

    /// <summary>このアプリが付けた名前なら場所を返す。フォルダの外などを指す名前は使わない。</summary>
    private static string? PastedImagePath(CaptureEntry e, string name) =>
        Regex.IsMatch(name, @"^image-[0-9a-f]{12}\.png\z") ? Path.Combine(e.Folder, name) : null;

    public string SavePastedImage(CaptureEntry e, BitmapSource image)
    {
        var name = $"image-{Guid.NewGuid().ToString("N")[..12]}.png";
        ImageFiles.SavePng(image, Path.Combine(e.Folder, name));
        return name;
    }

    public BitmapSource? LoadPastedImage(CaptureEntry e, string name)
    {
        try { return PastedImagePath(e, name) is { } path ? ImageFiles.Load(path) : null; }
        catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>図形の削除で使われなくなった、貼り付け画像のファイルを消す。元に戻す履歴のない、開いた直後に呼ぶ。</summary>
    public void RemoveUnusedImages(CaptureEntry e, CaptureDocument doc)
    {
        try
        {
            var used = ImageNames(doc).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var path in Directory.GetFiles(e.Folder, "image-*.png"))
                if (PastedImagePath(e, Path.GetFileName(path)) != null && !used.Contains(Path.GetFileName(path))) File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // 次に開いたときに消す
    }

    private static string NewCaptureId(Project project, DateTime time)
    {
        string id;
        do id = $"{time:yyyy-MM-dd_HHmmss}_{Guid.NewGuid().ToString("N")[..4]}";
        while (Path.Exists(Path.Combine(project.Folder, id)));
        return id;
    }

    private static CaptureEntry AddFolder(Project project, string id, CaptureDocument doc, Action<string> writeOriginal)
    {
        // 作りかけのフォルダが一覧に出ないよう、別名で作ってから確定する
        var temp = Path.Combine(project.Folder, ".new-" + id);
        Directory.CreateDirectory(temp);
        try
        {
            writeOriginal(Path.Combine(temp, "original.png"));
            AtomicFile.WriteText(Path.Combine(temp, "document.json"), doc.ToJson());
            Directory.Move(temp, Path.Combine(project.Folder, id));
        }
        catch
        {
            try { Directory.Delete(temp, true); } catch (Exception) { }
            throw;
        }
        return new CaptureEntry(project, id, doc.Title, doc.CreatedAt, doc.Description ?? "") { Author = doc.Author, Duplicated = doc.Duplicated == true };
    }

    public CaptureDocument LoadDocument(CaptureEntry e) => CaptureDocument.FromJson(File.ReadAllText(e.DocumentPath));

    public void SaveDocument(CaptureEntry e, CaptureDocument doc) => AtomicFile.WriteText(e.DocumentPath, doc.ToJson());

    public void MoveEntry(CaptureEntry e, Project target)
    {
        Directory.Move(e.Folder, Path.Combine(target.Folder, e.Id));
        e.Project = target;
    }

    public void DeleteEntry(CaptureEntry e) => Recycle(e.Folder);

    private static void Recycle(string folder) =>
        FileSystem.DeleteDirectory(folder, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
}
