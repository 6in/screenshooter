using System.ComponentModel;
using System.Windows;
using System.Windows.Media.Imaging;
using Screenshooter.Models;
using Screenshooter.Services;

namespace Screenshooter.Editing;

/// <summary>開いているタブ1つ分の編集状態。</summary>
public sealed class EditorSession : INotifyPropertyChanged
{
    private const int MaxHistory = 200;

    private readonly ProjectStore _store;
    private readonly List<string> _undo = [];
    private readonly List<string> _redo = [];
    private readonly Dictionary<string, BitmapSource?> _images = [];
    private BaseImageCache? _cache;
    private ShapeItem? _selected;
    private string? _gestureStart;
    private string? _lastMergeKey;
    private DateTime _lastEdit;

    public CaptureEntry Entry { get; }
    public CaptureDocument Doc { get; private set; }

    /// <summary>表示倍率。null は画面に合わせる。</summary>
    public double? Zoom { get; set; }
    public bool Dirty { get; private set; }
    public bool InGesture => _gestureStart != null;
    public bool CanUndo => _undo.Count > 0 && !InGesture;
    public bool CanRedo => _redo.Count > 0 && !InGesture;

    public ShapeItem? Selected
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            _selected = value;
            _lastMergeKey = null;
            SelectionChanged?.Invoke();
        }
    }

    public event Action? Changed;
    public event Action? SelectionChanged;
    public event PropertyChangedEventHandler? PropertyChanged;

    public EditorSession(ProjectStore store, CaptureEntry entry)
    {
        _store = store;
        Entry = entry;
        Doc = store.LoadDocument(entry);
        Doc.ImageSource = PastedImage;
        store.RemoveUnusedImages(entry, Doc);
    }

    /// <summary>元画像は、タブを最初に表示するときに読み込む。</summary>
    public BitmapSource BaseImage
    {
        get
        {
            if (_cache == null)
            {
                var source = ImageFiles.Load(Entry.OriginalPath);
                if (source.PixelWidth != Doc.ImageWidth || source.PixelHeight != Doc.ImageHeight)
                    throw new InvalidDataException("original.png の大きさが document.json の記録と一致しません。");
                _cache = new BaseImageCache(source);
            }
            return _cache.Get(Doc);
        }
    }

    public bool IsImageLoaded => _cache != null;

    /// <summary>読み込んだ画像を手放す。次に使うときに読み直す。サムネイルの更新に要るので、保存前の編集があれば残す。</summary>
    public void ReleaseImage()
    {
        if (!Dirty) _cache = null;
    }

    public BitmapSource Render() => DocumentRenderer.Render(Doc, BaseImage);

    // ---- 編集と履歴 ----

    /// <summary>変更を1回の操作として記録する。mergeKey が同じ連続操作は1回にまとめる。</summary>
    public void Edit(Action change, string? mergeKey = null)
    {
        if (InGesture) return;
        var before = Doc.ToJson();
        change();
        if (Doc.ToJson() == before) return;
        bool merge = mergeKey != null && mergeKey == _lastMergeKey && DateTime.UtcNow - _lastEdit < TimeSpan.FromSeconds(1);
        if (!merge) Push(_undo, before);
        _redo.Clear();
        _lastMergeKey = mergeKey;
        _lastEdit = DateTime.UtcNow;
        Touch();
    }

    public void BeginGesture() => _gestureStart = Doc.ToJson();

    /// <summary>ドラッグ中の途中経過を表示に反映する。</summary>
    public void NotifyGesture() => Changed?.Invoke();

    public void CommitGesture()
    {
        var before = _gestureStart;
        _gestureStart = null;
        if (before == null) return;
        if (Doc.ToJson() != before)
        {
            Push(_undo, before);
            _redo.Clear();
            _lastMergeKey = null;
            Touch();
        }
        else Changed?.Invoke();
    }

    public void CancelGesture()
    {
        var before = _gestureStart;
        _gestureStart = null;
        if (before == null) return;
        Restore(before);
        Changed?.Invoke();
    }

    public void Undo() => Step(_undo, _redo, CanUndo);
    public void Redo() => Step(_redo, _undo, CanRedo);

    private void Step(List<string> from, List<string> to, bool allowed)
    {
        if (!allowed) return;
        Push(to, Doc.ToJson());
        var json = from[^1];
        from.RemoveAt(from.Count - 1);
        Restore(json);
        _lastMergeKey = null;
        Touch();
    }

    private void Restore(string json)
    {
        var id = _selected?.Id;
        var title = Doc.Title; // 名前と説明の変更は、図形の取り消しの対象にしない
        var description = Doc.Description;
        Doc = CaptureDocument.FromJson(json);
        Doc.Title = title;
        Doc.Description = description;
        Doc.ImageSource = PastedImage;
        _selected = Doc.Shapes.Find(s => s.Id == id);
        SelectionChanged?.Invoke();
    }

    private static void Push(List<string> stack, string json)
    {
        stack.Add(json);
        if (stack.Count > MaxHistory) stack.RemoveAt(0);
    }

    private void Touch()
    {
        Dirty = true;
        Changed?.Invoke();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }

    // ---- よく使う操作 ----

    public void AddShape(ShapeItem s)
    {
        Edit(() => Doc.Shapes.Add(s));
        Selected = s;
    }

    private BitmapSource? PastedImage(string name)
    {
        if (!_images.TryGetValue(name, out var image)) _images[name] = image = _store.LoadPastedImage(Entry, name);
        return image;
    }

    /// <summary>画像を、中心を合わせて貼り付ける。大きすぎる場合は、表示範囲に収まるよう縮める。</summary>
    public void AddImage(BitmapSource image, Point center)
    {
        if (InGesture) return;
        var name = _store.SavePastedImage(Entry, image);
        _images[name] = image;
        double k = Math.Min(1, 0.8 * Math.Min((double)Doc.CropRect.Width / image.PixelWidth, (double)Doc.CropRect.Height / image.PixelHeight));
        double w = Math.Max(1, Math.Round(image.PixelWidth * k)), h = Math.Max(1, Math.Round(image.PixelHeight * k));
        double x = Math.Round(center.X - w / 2), y = Math.Round(center.Y - h / 2);
        AddShape(new ShapeItem { Kind = ShapeKind.Image, ImageFile = name, X1 = x, Y1 = y, X2 = x + w, Y2 = y + h });
    }

    /// <summary>選択中の貼り付け画像を、左上の位置を変えずに等倍へ戻す。</summary>
    public void ResetImageSize()
    {
        if (_selected is not { Kind: ShapeKind.Image, ImageFile: { } name } s || PastedImage(name) is not { } image) return;
        Edit(() => { s.X2 = s.X1 + image.PixelWidth; s.Y2 = s.Y1 + image.PixelHeight; });
    }

    public void DeleteSelected()
    {
        if (_selected is not { } s || InGesture) return;
        Edit(() => Doc.RemoveShape(s));
        Selected = null;
    }

    public void DuplicateSelected()
    {
        if (_selected is not { } s || InGesture) return;
        var copy = s.Clone(true);
        copy.Offset(16, 16);
        copy.ByAi = null; // 複製は利用者が作った図形として扱う
        if (copy.Kind == ShapeKind.Step) copy.Number = Doc.NextStepNumber();
        AddShape(copy);
    }

    public void Reorder(bool toFront)
    {
        if (_selected is not { } s) return;
        Edit(() =>
        {
            Doc.Shapes.Remove(s);
            Doc.Shapes.Insert(toFront ? Doc.Shapes.Count : 0, s);
        });
    }

    public void Rename(string title)
    {
        Doc.Title = title;
        Entry.Title = title;
        Dirty = true;
    }

    public void Describe(string text)
    {
        Doc.Description = text.Length > 0 ? text : null;
        Entry.Description = text;
        Dirty = true;
    }

    /// <summary>document.json とサムネイルを書き出す。</summary>
    public void Save()
    {
        _store.SaveDocument(Entry, Doc);
        Dirty = false;
        if (_cache == null) return;
        var thumb = DocumentRenderer.RenderThumbnail(Doc, BaseImage);
        ImageFiles.SavePng(thumb, Entry.ThumbnailPath);
        Entry.Thumbnail = thumb;
    }
}
