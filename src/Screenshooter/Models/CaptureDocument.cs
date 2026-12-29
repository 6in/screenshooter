using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media.Imaging;

namespace Screenshooter.Models;

public enum ShapeKind { Rectangle, Ellipse, Arrow, Text, Step, Redaction, Cursor, Image, Highlight }

public enum CursorShape { Arrow, Hand, Text, ResizeHorizontal, ResizeVertical, ResizeDiagonalDown, ResizeDiagonalUp, Move }

public enum RedactionMode { Mosaic, Blur, Fill }

public enum GrayMode { None, ImageOnly, All }

/// <summary>1つの図形。座標はすべて元画像のピクセル座標。</summary>
public sealed class ShapeItem
{
    public string Id { get; set; } = NewId();
    public ShapeKind Kind { get; set; }

    // 矩形・楕円・蛍光ペン・モザイク・貼り付けた画像: 対角の2点 / 矢印: 始点と終点 / テキスト: 左上(1のみ) / 連番: 中心(1のみ) / カーソル: 指す位置(1のみ)
    public double X1 { get; set; }
    public double Y1 { get; set; }
    public double X2 { get; set; }
    public double Y2 { get; set; }

    // 矢印の曲がり。両端の中点から曲線の中央までのずれを、矢印の長さに対する比率で持つ（両端を動かしても形が変わらない）
    /// <summary>進行方向に直角なずれ。0 はまっすぐ。</summary>
    public double Bend { get; set; }
    /// <summary>進行方向のずれ。</summary>
    public double BendShift { get; set; }

    public string Stroke { get; set; } = "#FFE53935";
    /// <summary>蛍光ペンの色。線の色とは別に覚える。</summary>
    public string HighlightColor { get; set; } = "#FFFFEB3B";
    /// <summary>塗り。null は塗りなし。テキストでは背景色。</summary>
    public string? Fill { get; set; }
    public double StrokeWidth { get; set; } = 4;

    public string? Text { get; set; }
    public string FontFamily { get; set; } = "Yu Gothic UI";
    public double FontSize { get; set; } = 28;

    /// <summary>連番スタンプの番号。</summary>
    public int Number { get; set; }

    public RedactionMode Redaction { get; set; }
    /// <summary>モザイクの1マス、またはぼかし半径（ピクセル）。</summary>
    public int Strength { get; set; } = 24;

    /// <summary>貼り付けた画像のファイル名。画像フォルダの中に置く。</summary>
    public string? ImageFile { get; set; }

    public CursorShape Cursor { get; set; }
    /// <summary>カーソルの大きさ（ピクセル）。Windows の標準は 32。</summary>
    public double CursorSize { get; set; }

    /// <summary>AI が描いた図形なら true。AI が後から変更できるのは、この図形だけ。</summary>
    public bool? ByAi { get; set; }

    [JsonIgnore]
    public Rect Box => new(new Point(X1, Y1), new Point(X2, Y2));

    [JsonIgnore]
    public bool IsCurved => Kind == ShapeKind.Arrow && (Bend != 0 || BendShift != 0);

    /// <summary>矢印の線の中央。動かすと、曲線がその点を通る。</summary>
    [JsonIgnore]
    public Point MidPoint
    {
        get
        {
            double dx = X2 - X1, dy = Y2 - Y1;
            return new((X1 + X2) / 2 + dx * BendShift - dy * Bend, (Y1 + Y2) / 2 + dy * BendShift + dx * Bend);
        }
        set
        {
            double dx = X2 - X1, dy = Y2 - Y1, square = dx * dx + dy * dy;
            if (square < 1) return;
            double mx = value.X - (X1 + X2) / 2, my = value.Y - (Y1 + Y2) / 2;
            BendShift = (mx * dx + my * dy) / square;
            Bend = (my * dx - mx * dy) / square;
        }
    }

    public ShapeItem Clone(bool newId = false)
    {
        var copy = (ShapeItem)MemberwiseClone();
        if (newId) copy.Id = NewId();
        return copy;
    }

    public void Offset(double dx, double dy)
    {
        X1 += dx; X2 += dx; Y1 += dy; Y2 += dy;
    }

    public void Normalize()
    {
        if (Kind == ShapeKind.Arrow) return;
        var b = Box;
        X1 = b.Left; Y1 = b.Top; X2 = b.Right; Y2 = b.Bottom;
    }

    private static string NewId() => Guid.NewGuid().ToString("N")[..12];
}

public sealed class CropArea
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
}

/// <summary>document.json の内容。元画像に対する編集内容をすべて持つ。</summary>
public sealed class CaptureDocument
{
    public const int CurrentVersion = 1;
    public const int MaxOutputSide = 16000;
    public const long MaxOutputPixels = 100_000_000;

    public int Version { get; set; } = CurrentVersion;
    public string Title { get; set; } = "";
    /// <summary>画像の説明。プロジェクトの出力で、画像と一緒に載せる。</summary>
    public string? Description { get; set; }
    /// <summary>撮影か複製をした日時。</summary>
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    /// <summary>撮影か複製をした人の Windows のユーザー名。記録する前の版で作った画像では null。</summary>
    public string? Author { get; set; }
    /// <summary>複製して作った画像なら true。</summary>
    public bool? Duplicated { get; set; }
    public int ImageWidth { get; set; }
    public int ImageHeight { get; set; }

    public GrayMode Gray { get; set; }
    public CropArea? Crop { get; set; }
    /// <summary>出力サイズ。null は切り抜き範囲と等倍。</summary>
    public int? OutputWidth { get; set; }
    public int? OutputHeight { get; set; }
    public List<ShapeItem> Shapes { get; set; } = [];

    [JsonIgnore]
    public Int32Rect CropRect => Crop is { } c
        ? new Int32Rect(c.X, c.Y, c.Width, c.Height)
        : new Int32Rect(0, 0, ImageWidth, ImageHeight);

    /// <summary>貼り付けた画像をファイル名から取得する。読み込めなければ null を返す。</summary>
    [JsonIgnore] public Func<string, BitmapSource?>? ImageSource { get; set; }

    [JsonIgnore] public int FinalWidth => OutputWidth ?? CropRect.Width;
    [JsonIgnore] public int FinalHeight => OutputHeight ?? CropRect.Height;
    [JsonIgnore] public double ScaleX => (double)FinalWidth / CropRect.Width;
    [JsonIgnore] public double ScaleY => (double)FinalHeight / CropRect.Height;

    /// <summary>トリミング範囲を設定する（null で解除）。拡大縮小率は維持する。</summary>
    public void SetCrop(Rect? area)
    {
        double sx = ScaleX, sy = ScaleY;
        bool scaled = OutputWidth != null || OutputHeight != null;

        if (area is { } r)
        {
            int x = Math.Clamp((int)Math.Round(r.Left), 0, ImageWidth - 1);
            int y = Math.Clamp((int)Math.Round(r.Top), 0, ImageHeight - 1);
            int right = Math.Clamp((int)Math.Round(r.Right), x + 1, ImageWidth);
            int bottom = Math.Clamp((int)Math.Round(r.Bottom), y + 1, ImageHeight);
            Crop = new CropArea { X = x, Y = y, Width = right - x, Height = bottom - y };
        }
        else
        {
            Crop = null;
        }

        if (scaled)
        {
            int w = Math.Max(1, (int)Math.Round(CropRect.Width * sx));
            int h = Math.Max(1, (int)Math.Round(CropRect.Height * sy));
            if (IsValidOutputSize(w, h)) SetOutputSize(w, h);
            else { OutputWidth = null; OutputHeight = null; }
        }
    }

    public void SetOutputSize(int width, int height)
    {
        bool same = width == CropRect.Width && height == CropRect.Height;
        OutputWidth = same ? null : width;
        OutputHeight = same ? null : height;
    }

    public static bool IsValidOutputSize(int width, int height) =>
        width is >= 1 and <= MaxOutputSide && height is >= 1 and <= MaxOutputSide
        && (long)width * height <= MaxOutputPixels;

    public int NextStepNumber() =>
        Shapes.Where(s => s.Kind == ShapeKind.Step).Select(s => s.Number).DefaultIfEmpty(0).Max() + 1;

    public void RemoveShape(ShapeItem shape)
    {
        Shapes.Remove(shape);
        if (shape.Kind != ShapeKind.Step) return;
        int n = 1;
        foreach (var s in Shapes.Where(s => s.Kind == ShapeKind.Step).OrderBy(s => s.Number).ToList())
            s.Number = n++;
    }

    public string ToJson() => JsonSerializer.Serialize(this, JsonDefaults.Options);

    public static CaptureDocument FromJson(string json)
    {
        var doc = JsonSerializer.Deserialize<CaptureDocument>(json, JsonDefaults.Options)
                  ?? throw new InvalidDataException("document.json が空です。");
        if (doc.Version > CurrentVersion)
            throw new InvalidDataException("新しいバージョンのアプリで作成されたデータです。");
        if (doc.ImageWidth < 1 || doc.ImageHeight < 1)
            throw new InvalidDataException("画像サイズが不正です。");
        doc.Shapes ??= [];
        if (doc.Crop is { } c &&
            (c.X < 0 || c.Y < 0 || c.Width < 1 || c.Height < 1
             || (long)c.X + c.Width > doc.ImageWidth || (long)c.Y + c.Height > doc.ImageHeight))
            throw new InvalidDataException("トリミング範囲が不正です。");
        if (!IsValidOutputSize(doc.FinalWidth, doc.FinalHeight)
            && (doc.OutputWidth != null || doc.OutputHeight != null))
            throw new InvalidDataException("出力サイズが不正です。");
        return doc;
    }
}

public static class JsonDefaults
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };
}
