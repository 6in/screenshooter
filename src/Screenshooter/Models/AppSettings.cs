using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Screenshooter.Services;

namespace Screenshooter.Models;

/// <summary>出力する画像に付ける、撮影情報の帯の位置。</summary>
public enum EvidencePosition { None, Header, Footer }

/// <summary>透かしの濃さ。</summary>
public enum WatermarkStrength { Light, Normal, Strong }

public sealed class AppSettings
{
    public string RootFolder { get; set; } = DefaultRoot;
    public string RegionHotkey { get; set; } = "PrintScreen";
    public string WindowHotkey { get; set; } = "Ctrl+PrintScreen";
    public string ScreenHotkey { get; set; } = "Shift+PrintScreen";
    /// <summary>マウスカーソルを画像に含める。</summary>
    public bool IncludeCursor { get; set; }
    public bool CloseToTray { get; set; } = true;
    public bool TrayTipShown { get; set; }
    public bool HidePrintScreenNotice { get; set; }
    public string? LastProject { get; set; }
    public string? LastExportFolder { get; set; }
    /// <summary>プロジェクトの出力で、前回選んだ内容。</summary>
    public string? LastProjectExportFolder { get; set; }
    public bool ExportHtml { get; set; } = true;
    public bool ExportMarkdown { get; set; } = true;
    public bool ExportSlideshow { get; set; }
    public bool ExportGif { get; set; }
    /// <summary>スライドショーと GIF で、1枚を表示する秒数。</summary>
    public double ExportSeconds { get; set; } = 2;
    public bool OpenAfterExport { get; set; } = true;
    /// <summary>コピーと画像の保存で、日時とユーザー名の帯を付ける。</summary>
    public EvidencePosition Evidence { get; set; }
    /// <summary>プロジェクトの出力で前回選んだ、帯の位置。null は、まだ選んでいないか、Evidence と共通だった版の設定。</summary>
    public EvidencePosition? ExportEvidence { get; set; }
    /// <summary>コピーと画像の保存で、透かしを入れる。</summary>
    public bool AddWatermark { get; set; }
    /// <summary>プロジェクトの出力で前回選んだ、透かしの有無。null は、まだ選んでいない。</summary>
    public bool? ExportWatermark { get; set; }
    public string WatermarkText { get; set; } = DefaultWatermark;
    public string WatermarkColor { get; set; } = "#FF808080";
    public WatermarkStrength WatermarkStrength { get; set; } = WatermarkStrength.Normal;
    /// <summary>インターバル撮影で、前回選んだ内容。</summary>
    public Capture.CaptureMode IntervalMode { get; set; }
    public int IntervalSeconds { get; set; } = 3;
    /// <summary>インターバル撮影を続ける分数。0 は指定なし。</summary>
    public int IntervalMinutes { get; set; }
    /// <summary>インターバル撮影で、直前とほぼ同じ画像にも初めからチェックを付ける。</summary>
    public bool IntervalKeepsDuplicates { get; set; }
    /// <summary>タブの再生で、切り替える間隔の秒数。</summary>
    public double PlaybackSeconds { get; set; } = 1;
    /// <summary>AI エージェント（MCP）からの接続を受け付ける。</summary>
    public bool AllowAgents { get; set; }
    /// <summary>ほかの手段で撮った画像を、AI が追加することも許す。</summary>
    public bool AllowAgentImages { get; set; }
    /// <summary>AI が追加できる画像の置き場所。</summary>
    public string AgentInbox { get; set; } = DefaultInbox;
    /// <summary>次に描く図形の色や線幅。</summary>
    public ShapeItem Style { get; set; } = new();

    public const string DefaultWatermark = "社外秘";

    public static string DefaultRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Screenshooter");

    public static string DefaultInbox => DefaultRoot + "-Inbox";

    /// <summary>設定ファイルの置き場所。環境変数で変更できる（動作確認用）。</summary>
    public static string SettingsFolder =>
        Environment.GetEnvironmentVariable("SCREENSHOOTER_SETTINGS_DIR") is { Length: > 0 } dir
            ? dir
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Screenshooter");

    /// <summary>同じ設定を使うアプリ同士を見分ける印。設定の置き場所ごとに違う。</summary>
    public static string InstanceId => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(SettingsFolder.ToLowerInvariant())))[..16];

    private static string FilePath => Path.Combine(SettingsFolder, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), JsonDefaults.Options);
                if (s != null)
                {
                    s.Style ??= new ShapeItem();
                    if (string.IsNullOrWhiteSpace(s.RootFolder)) s.RootFolder = DefaultRoot;
                    if (string.IsNullOrWhiteSpace(s.AgentInbox)) s.AgentInbox = DefaultInbox;
                    if (string.IsNullOrWhiteSpace(s.WatermarkText)) s.WatermarkText = DefaultWatermark;
                    return s;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // 壊れた設定は控えを残し、初期値で起動する
            try { File.Copy(FilePath, FilePath + ".broken", true); } catch (Exception) { }
        }
        return new AppSettings();
    }

    public void Save()
    {
        Directory.CreateDirectory(SettingsFolder);
        AtomicFile.WriteText(FilePath, JsonSerializer.Serialize(this, JsonDefaults.Options));
    }
}
