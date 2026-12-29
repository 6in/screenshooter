using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using Screenshooter.Capture;
using Screenshooter.Models;
using Screenshooter.Services;

namespace Screenshooter.Views;

/// <summary>「OK / キャンセル」を持つ小さなダイアログの共通部分。</summary>
public abstract class DialogBase : Window
{
    protected StackPanel Body { get; } = new();
    protected Button OkButton { get; } = new() { Content = "OK", MinWidth = 96, IsDefault = true };
    protected Button CancelButton { get; } = new() { Content = "キャンセル", MinWidth = 96, IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };
    protected StackPanel Buttons { get; } = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
    private readonly TextBlock _error = new()
    {
        Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed,
    };

    protected DialogBase(Window owner, string title, double width)
    {
        Owner = owner;
        Title = title;
        Width = width;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        OkButton.Click += (_, _) => { if (Accept()) DialogResult = true; };
        Buttons.Children.Add(OkButton);
        Buttons.Children.Add(CancelButton);
        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Children =
            {
                Body, _error,
                Buttons,
            },
        };
    }

    /// <summary>入力を確定する。問題があれば ShowError して false を返す。</summary>
    protected abstract bool Accept();

    protected bool ShowError(string text)
    {
        _error.Text = text;
        _error.Visibility = Visibility.Visible;
        return false;
    }

    protected void HideError() => _error.Visibility = Visibility.Collapsed;

    /// <summary>後から終わる処理が済んだときに、OK として閉じる。</summary>
    protected void Finish()
    {
        if (System.Windows.Interop.ComponentDispatcher.IsThreadModal) DialogResult = true;
        else Close();
    }

    protected static TextBlock Label(string text, double top = 0) => new() { Text = text, Margin = new Thickness(0, top, 0, 6), TextWrapping = TextWrapping.Wrap };

    protected static TextBlock Note(string text) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = Brushes.DimGray, Margin = new Thickness(0, 6, 0, 0),
    };
}

/// <summary>名前などを1つ入力する。</summary>
public sealed class PromptDialog : DialogBase
{
    private readonly TextBox _box;
    private readonly Func<string, string?> _validate;

    public string Value => _box.Text.Trim();

    public PromptDialog(Window owner, string title, string label, string initial, Func<string, string?> validate) : base(owner, title, 420)
    {
        _validate = validate;
        _box = new TextBox { Text = initial };
        Body.Children.Add(Label(label));
        Body.Children.Add(_box);
        Loaded += (_, _) => { _box.Focus(); _box.SelectAll(); };
    }

    protected override bool Accept() => _validate(Value) is not { } error || ShowError(error);
}

/// <summary>出力サイズの変更。</summary>
public sealed class ResizeDialog : DialogBase
{
    private readonly CaptureDocument _doc;
    private readonly TextBox _w = new() { Width = 110 }, _h = new() { Width = 110 };
    private readonly CheckBox _lock = new() { Content = "縦横比を固定する", IsChecked = true, Margin = new Thickness(0, 12, 0, 0) };
    private readonly double _ratio;
    private bool _updating;

    public int ResultWidth { get; private set; }
    public int ResultHeight { get; private set; }

    public ResizeDialog(Window owner, CaptureDocument doc) : base(owner, "サイズ変更", 420)
    {
        _doc = doc;
        _ratio = (double)doc.FinalWidth / doc.FinalHeight;
        Set(doc.FinalWidth, doc.FinalHeight);

        Body.Children.Add(Label($"元のサイズ: {doc.CropRect.Width} × {doc.CropRect.Height} px"));
        Body.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                new TextBlock { Text = "幅", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) }, _w,
                new TextBlock { Text = "高さ", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 8, 0) }, _h,
            },
        });
        Body.Children.Add(_lock);

        var presets = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        foreach (int p in new[] { 25, 50, 75, 100, 200 })
        {
            var b = new Button { Content = p + "%", Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(10, 5, 10, 5) };
            b.Click += (_, _) => Set(Math.Max(1, (int)Math.Round(doc.CropRect.Width * p / 100.0)), Math.Max(1, (int)Math.Round(doc.CropRect.Height * p / 100.0)));
            presets.Children.Add(b);
        }
        Body.Children.Add(presets);
        Body.Children.Add(Note("図形も一緒に拡大縮小します。いつでも元のサイズに戻せます。"));

        _w.TextChanged += (_, _) => Link(_w, _h, 1 / _ratio);
        _h.TextChanged += (_, _) => Link(_h, _w, _ratio);
        Loaded += (_, _) => { _w.Focus(); _w.SelectAll(); };
    }

    private void Set(int w, int h)
    {
        _updating = true;
        _w.Text = w.ToString();
        _h.Text = h.ToString();
        _updating = false;
    }

    private void Link(TextBox from, TextBox to, double factor)
    {
        if (_updating || _lock.IsChecked != true || !int.TryParse(from.Text, out int v)) return;
        _updating = true;
        to.Text = Math.Max(1, (int)Math.Round(v * factor)).ToString();
        _updating = false;
    }

    protected override bool Accept()
    {
        if (!int.TryParse(_w.Text, out int w) || !int.TryParse(_h.Text, out int h) || !CaptureDocument.IsValidOutputSize(w, h))
            return ShowError($"幅と高さは 1～{CaptureDocument.MaxOutputSide} の整数で、合計1億画素以内にしてください。");
        ResultWidth = w;
        ResultHeight = h;
        return true;
    }
}

/// <summary>ホットキーをそのまま押して入力する欄。</summary>
public sealed class HotkeyBox : TextBox
{
    private KeyboardHook? _hook;

    private static readonly string[] Presets =
        ["PrintScreen", "Ctrl+PrintScreen", "Shift+PrintScreen", "Win+Shift+S", "Ctrl+Alt+S", "Ctrl+Alt+W", "Ctrl+Shift+1", "Ctrl+Shift+2"];

    public Hotkey? Value { get; private set; }

    /// <summary>この欄と、よく使うキーを一覧から選ぶボタンを横に並べる。</summary>
    public DockPanel WithPresets()
    {
        var menu = new ContextMenu();
        foreach (var p in Presets)
        {
            var item = new MenuItem { Header = p };
            item.Click += (_, _) => { if (Hotkey.TryParse(p, out var h)) Set(h); };
            menu.Items.Add(item);
        }
        var button = new Button { Content = "候補から選ぶ", Margin = new Thickness(8, 0, 0, 0), ContextMenu = menu };
        button.Click += (_, _) =>
        {
            menu.PlacementTarget = button;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        };
        DockPanel.SetDock(button, Dock.Right);
        return new DockPanel { Children = { button, this } };
    }

    public HotkeyBox(string initial)
    {
        SetResourceReference(StyleProperty, typeof(TextBox));
        IsReadOnly = true;
        IsReadOnlyCaretVisible = false;
        InputMethod.SetIsInputMethodEnabled(this, false);
        if (Hotkey.TryParse(initial, out var h)) Set(h);
        Unloaded += (_, _) => StopHook();
    }

    // Win キーの組み合わせは Windows が先に処理してしまうので、この欄を選んでいる間だけ横取りする
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        _hook ??= new KeyboardHook(h =>
        {
            if (!h.NeedsHook || !h.IsUsable) return false;
            Dispatcher.BeginInvoke(() => Set(h));
            return true;
        });
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        StopHook();
    }

    private void StopHook()
    {
        _hook?.Dispose();
        _hook = null;
    }

    private void Set(Hotkey h)
    {
        Value = h;
        Text = h.ToString();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.Tab or Key.Escape or Key.Enter) { base.OnPreviewKeyDown(e); return; }
        e.Handled = true;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin or Key.None or Key.ImeProcessed or Key.DeadCharProcessed) return;
        Set(new Hotkey(Keyboard.Modifiers, key));
    }

    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        // PrintScreen は KeyDown が届かない
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key != Key.Snapshot) return;
        e.Handled = true;
        Set(new Hotkey(Keyboard.Modifiers, key));
    }
}

public sealed class SettingsDialog : DialogBase
{
    private readonly TextBox _root, _inbox;
    private readonly HotkeyBox _region, _window, _screen;
    private readonly CheckBox _watermark = new() { Content = "コピーと保存に透かしを入れる" };
    private readonly ComboBox _watermarkText = new() { Width = 260, IsEditable = true, IsTextSearchEnabled = false, ItemsSource = new[] { "社外秘", "関係者外秘", "取扱注意", "Confidential", "Internal Use Only", "DRAFT" } };
    private readonly ColorButton _watermarkColor = new();
    private readonly ComboBox _watermarkStrength = new() { Width = 110, ItemsSource = new[] { "薄い", "ふつう", "濃い" } }; // WatermarkStrength の順
    private readonly CheckBox _cursor, _tray, _openWith, _sendTo, _agents, _images;
    private readonly ComboBox _evidence = new() { Width = 150, ItemsSource = ExportDialog.EvidenceChoices, Margin = new Thickness(10, 0, 0, 0) };

    /// <summary>「撮影」「保存とコピー」「透かし」「AI 連携」のタブ。</summary>
    internal TabControl Tabs { get; } = new();
    private const double PageHeight = 440;
    private const int CaptureTab = 0, SaveTab = 1, WatermarkTab = 2, AgentTab = 3;

    public string RootFolder => _root.Text.Trim();
    public string RegionHotkey => _region.Text;
    public string WindowHotkey => _window.Text;
    public string ScreenHotkey => _screen.Text;
    public bool IncludeCursor => _cursor.IsChecked == true;
    /// <summary>コピーと画像の保存で付ける、撮影情報の帯の位置。</summary>
    public EvidencePosition Evidence { get => (EvidencePosition)Math.Max(0, _evidence.SelectedIndex); internal set => _evidence.SelectedIndex = (int)value; }
    public bool AddWatermark { get => _watermark.IsChecked == true; internal set => _watermark.IsChecked = value; }
    public string WatermarkText { get => _watermarkText.Text.Trim(); internal set => _watermarkText.Text = value; }
    public string WatermarkColor { get => _watermarkColor.SelectedColor ?? "#FF808080"; internal set => _watermarkColor.SelectedColor = value; }
    public WatermarkStrength WatermarkStrength { get => (WatermarkStrength)Math.Max(0, _watermarkStrength.SelectedIndex); internal set => _watermarkStrength.SelectedIndex = (int)value; }
    public bool CloseToTray => _tray.IsChecked == true;
    /// <summary>エクスプローラーの「プログラムから開く」に出す。</summary>
    public bool OpenWith => _openWith.IsChecked == true;
    /// <summary>エクスプローラーの「送る」に出す。</summary>
    public bool SendTo => _sendTo.IsChecked == true;
    public bool AllowAgents => _agents.IsChecked == true;
    public bool AllowAgentImages => _images.IsChecked == true;
    public string AgentInbox => _inbox.Text.Trim();

    /// <summary>クリップボードへ文字を書く処理。テストで差し替える。</summary>
    internal Action<string> WriteText { get; set; } = text => Clipboard.SetDataObject(text, true);

    private static string ExePath => Environment.ProcessPath ?? "Screenshooter.exe";

    /// <summary>「--」は、PowerShell に取り除かれないよう引用符で囲む。</summary>
    internal static string ClaudeCodeCommand(string exe) => $"claude mcp add --scope user screenshooter \"--\" \"{exe}\" --mcp";

    internal static string McpJson(string exe) => new System.Text.Json.Nodes.JsonObject
    {
        ["mcpServers"] = new System.Text.Json.Nodes.JsonObject
        {
            ["screenshooter"] = new System.Text.Json.Nodes.JsonObject { ["command"] = exe, ["args"] = new System.Text.Json.Nodes.JsonArray("--mcp") },
        },
    }.ToJsonString(new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    public SettingsDialog(Window owner, AppSettings s) : base(owner, "設定", 540)
    {
        _root = new TextBox { Text = s.RootFolder };
        _region = new HotkeyBox(s.RegionHotkey);
        _window = new HotkeyBox(s.WindowHotkey);
        _screen = new HotkeyBox(s.ScreenHotkey);
        _cursor = new CheckBox { Content = "マウスカーソルを画像に含める", IsChecked = s.IncludeCursor, Margin = new Thickness(0, 22, 0, 0) };
        _tray = new CheckBox { Content = "ウィンドウを閉じても、トレイに常駐してホットキーを使えるようにする", IsChecked = s.CloseToTray, Margin = new Thickness(0, 18, 0, 0) };
        _openWith = new CheckBox { Content = "エクスプローラーの「プログラムから開く」に出す", IsChecked = OpenWithEntry.IsRegistered, Margin = new Thickness(0, 22, 0, 0) };
        _sendTo = new CheckBox { Content = "エクスプローラーの「送る」に出す", IsChecked = SendToShortcut.IsRegistered, Margin = new Thickness(0, 8, 0, 0) };

        _agents = new CheckBox { Content = "AI エージェントからの操作を許可する（MCP）", IsChecked = s.AllowAgents, Margin = new Thickness(0, 0, 0, 0) };
        var copied = Note("");
        copied.Visibility = Visibility.Collapsed;
        Button CopyButton(string text, Func<string> value, string done)
        {
            var b = new Button { Content = text, Margin = new Thickness(0, 8, 8, 0) };
            b.Click += (_, _) =>
            {
                try { WriteText(value()); copied.Text = done; }
                catch (System.Runtime.InteropServices.ExternalException) { copied.Text = "コピーできませんでした。ほかのアプリがクリップボードを使用中です。"; }
                copied.Visibility = Visibility.Visible;
            };
            return b;
        }

        DockPanel FolderRow(TextBox box, string title)
        {
            var browse = new Button { Content = "参照…", Margin = new Thickness(8, 0, 0, 0) };
            browse.Click += (_, _) =>
            {
                var d = new OpenFolderDialog { Title = title };
                if (Directory.Exists(box.Text.Trim())) d.InitialDirectory = box.Text.Trim();
                if (d.ShowDialog(this) == true) box.Text = d.FolderName;
            };
            DockPanel.SetDock(browse, Dock.Right);
            return new DockPanel { Children = { browse, box } };
        }

        // AI からの画像の追加。フォルダの欄は、許可したときだけ出す
        _inbox = new TextBox { Text = s.AgentInbox };
        _images = new CheckBox { Content = "画像の追加も許可する（ほかの手段で撮った画像）", IsChecked = s.AllowAgentImages, Margin = new Thickness(0, 18, 0, 0) };
        var inbox = new StackPanel
        {
            Margin = new Thickness(24, 0, 0, 0),
            Children = { Label("受け取り用フォルダ", 8), FolderRow(_inbox, "受け取り用フォルダ"), Note("AI が追加できるのは、この中の PNG と JPEG だけです。関係のない画像は置かないでください。") },
        };
        void UpdateImages()
        {
            _images.IsEnabled = AllowAgents;
            inbox.Visibility = AllowAgents && AllowAgentImages ? Visibility.Visible : Visibility.Collapsed;
        }
        foreach (var c in new[] { _agents, _images }) { c.Checked += (_, _) => UpdateImages(); c.Unchecked += (_, _) => UpdateImages(); }
        UpdateImages();

        // よく使う順に並べる。閉じた後の動きは、ホットキーを使い続けるかどうかなので「撮影」に置く
        AddTab("撮影",
            Label("矩形キャプチャのホットキー（欄を選んでキーを押す）"),
            _region.WithPresets(),
            Label("ウィンドウキャプチャのホットキー", 12),
            _window.WithPresets(),
            Label("画面全体のキャプチャのホットキー", 12),
            _screen.WithPresets(),
            Note("Win+Shift+S など Windows が使っているキーも選べます。このアプリの起動中は、Windows 側の機能の代わりに動きます。Win キーを使う場合は、キー入力を監視して判定します（記録はしません）。"),
            _tray,
            _cursor,
            Note("キャプチャを始めた瞬間（タイマーでは撮影の瞬間）のカーソルを、見やすい絵で描き込みます。画像の一部になるので、後から消したり動かしたりはできません。"));

        Evidence = s.Evidence;
        System.Windows.Automation.AutomationProperties.SetName(_evidence, "コピーと保存に撮影情報を付ける");
        AddTab("保存とコピー",
            Label("保存先フォルダ"),
            FolderRow(_root, "保存先フォルダ"),
            Note("変更しても、今の保存先にあるプロジェクトは移動しません。OneDrive などの同期フォルダを選ぶと、モザイクで隠す前の元画像も同期されます。"),
            new StackPanel
            {
                Orientation = Orientation.Horizontal, Margin = new Thickness(0, 22, 0, 0),
                Children = { new TextBlock { Text = "コピーと保存に撮影情報を付ける", VerticalAlignment = VerticalAlignment.Center }, _evidence },
            },
            Note("撮影した日時とユーザー名の帯を、画像の外側に付けます。プロジェクトの出力で付けるかどうかは、出力の画面で選びます。"),
            _openWith,
            _sendTo,
            Note("画像ファイルを右クリックして Screenshooter を選ぶと、選択中のプロジェクトに追加します。元のファイルと、画像を開く既定のアプリは変わりません。「送る」は、Windows 11 では「その他のオプションを確認」の中にあります。"));

        (AddWatermark, WatermarkText, WatermarkColor, WatermarkStrength) = (s.AddWatermark, s.WatermarkText, s.WatermarkColor, s.WatermarkStrength);
        System.Windows.Automation.AutomationProperties.SetName(_watermarkText, "透かしの文言");
        System.Windows.Automation.AutomationProperties.SetName(_watermarkColor, "透かしの色");
        System.Windows.Automation.AutomationProperties.SetName(_watermarkStrength, "透かしの濃さ");
        var preview = new Image { Width = PreviewWidth, Height = PreviewHeight, Stretch = System.Windows.Media.Stretch.Fill };
        void UpdatePreview() => preview.Source = new System.Windows.Media.Imaging.CroppedBitmap(
            Watermark.Add(PreviewPage(), WatermarkText, WatermarkColor, WatermarkStrength), new Int32Rect(0, PreviewHeight, PreviewWidth * 2, PreviewHeight * 2));
        _watermarkText.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => UpdatePreview()));
        _watermarkColor.Picked += _ => UpdatePreview();
        _watermarkStrength.SelectionChanged += (_, _) => UpdatePreview();
        UpdatePreview();
        static StackPanel Field(string label, FrameworkElement input, double left)
        {
            input.HorizontalAlignment = HorizontalAlignment.Left;
            return new StackPanel { Margin = new Thickness(left, 0, 0, 0), Children = { Label(label), input } };
        }
        AddTab("透かし",
            _watermark,
            Note("プロジェクトの出力で入れるかどうかは、出力の画面で選びます。文言、色、濃さは共通です。"),
            new StackPanel
            {
                Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0),
                Children = { Field("文言", _watermarkText, 0), Field("色", _watermarkColor, 14), Field("濃さ", _watermarkStrength, 14) },
            },
            Label("見本", 14),
            new Border { BorderBrush = System.Windows.Media.Brushes.LightGray, BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Left, Child = preview },
            Note("透かしは、取り扱いに注意してもらうための表示です。コピーや持ち出しは防げません。見せたくない内容は「塗りつぶし」で隠してください。"));

        AddTab("AI 連携",
            _agents,
            Note("AI が使えるのは、プロジェクトの「…」で「AI に公開」を選んだプロジェクトだけです。"),
            _images,
            inbox,
            Label("AI のアプリへの登録", 22),
            Note("接続するには、次のどちらかを AI のアプリに登録します。"),
            new WrapPanel
            {
                Children =
                {
                    CopyButton("Claude Code のコマンドをコピー", () => ClaudeCodeCommand(ExePath), "コピーしました。ターミナルに貼り付けて実行してください。"),
                    CopyButton("設定（JSON）をコピー", () => McpJson(ExePath), "コピーしました。AI のアプリの MCP 設定に貼り付けてください。"),
                },
            },
            copied);
        Body.Children.Add(Tabs);
    }

    private const int PreviewWidth = 440, PreviewHeight = 150;

    /// <summary>透かしの見え方を確かめる見本。左は白い画面、右は暗い画面。2倍の大きさで作り、縦は中央の半分だけを見せる（透かしの文字を読める大きさにするため）。</summary>
    private static System.Windows.Media.Imaging.BitmapSource PreviewPage()
    {
        const int scale = 2;
        var visual = new System.Windows.Media.DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new System.Windows.Media.ScaleTransform(scale, scale));
            for (int i = 0; i < 2; i++)
            {
                var (paper, ink) = i == 0 ? ("#FFFFFF", "#303030") : ("#252830", "#E6E6E6");
                System.Windows.Media.Brush Brush(string color) => new System.Windows.Media.SolidColorBrush(DocumentRenderer.ParseColor(color));
                dc.DrawRectangle(Brush(paper), null, new Rect(i * PreviewWidth / 2, 0, PreviewWidth / 2, PreviewHeight * 2));
                for (int n = 0; n < 4; n++)
                    dc.DrawText(new System.Windows.Media.FormattedText("画面の文字の見本です。", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                        new System.Windows.Media.Typeface("Yu Gothic UI"), 13, Brush(ink), 1), new Point(i * PreviewWidth / 2 + 16, PreviewHeight / 2 + 16 + n * 32));
            }
        }
        var image = new System.Windows.Media.Imaging.RenderTargetBitmap(PreviewWidth * scale, PreviewHeight * 2 * scale, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        image.Render(visual);
        return image;
    }

    /// <summary>タブを足す。切り替えてもウィンドウの大きさが変わらないよう、中身の高さはどのタブも同じにする。</summary>
    private void AddTab(string title, params UIElement[] items)
    {
        var panel = new StackPanel { Margin = new Thickness(16) };
        foreach (var item in items) panel.Children.Add(item);
        Tabs.Items.Add(new TabItem
        {
            Header = title,
            Content = new ScrollViewer
            {
                Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false,
                Height = Math.Clamp(SystemParameters.WorkArea.Height - 210, 200, PageHeight),
            },
        });
    }

    /// <summary>問題のある欄のタブを開いてから、理由を出す。</summary>
    private bool ShowError(int tab, string text)
    {
        Tabs.SelectedIndex = tab;
        return ShowError(text);
    }

    protected override bool Accept()
    {
        if (!Path.IsPathFullyQualified(RootFolder)) return ShowError(SaveTab, "保存先は C:\\... のような完全なパスで指定してください。");
        try { Directory.CreateDirectory(RootFolder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return ShowError(SaveTab, "保存先を作成できません: " + ex.Message);
        }
        if (WatermarkText.Length is 0 or > Watermark.MaxLength) return ShowError(WatermarkTab, $"透かしの文言は、1～{Watermark.MaxLength}文字で入力してください。");
        if (AllowAgents && AllowAgentImages)
        {
            if (!Path.IsPathFullyQualified(AgentInbox)) return ShowError(AgentTab, "受け取り用フォルダは C:\\... のような完全なパスで指定してください。");
            try
            {
                Directory.CreateDirectory(AgentInbox);
                if (Screenshooter.Agent.AgentInbox.Problem(AgentInbox, RootFolder) is { } problem) return ShowError(AgentTab, problem);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return ShowError(AgentTab, "受け取り用フォルダを使えません: " + ex.Message);
            }
        }
        if (_region.Value is not { } r || _window.Value is not { } w || _screen.Value is not { } f) return ShowError(CaptureTab, "ホットキーを設定してください。");
        if (!r.IsUsable || !w.IsUsable || !f.IsUsable) return ShowError(CaptureTab, "ホットキーは PrintScreen、F1～F24、または Ctrl / Alt / Win との組み合わせにしてください。");
        if (r == w || r == f || w == f) return ShowError(CaptureTab, "複数のホットキーに同じキーは使えません。");
        return true;
    }
}
