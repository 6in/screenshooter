using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Screenshooter.Models;
using Screenshooter.Services;

namespace Screenshooter.Views;

/// <summary>出力する画像の候補1つ。</summary>
public sealed class ExportItem(CaptureEntry entry, bool included)
{
    public CaptureEntry Entry { get; } = entry;
    public bool Included { get; set; } = included;
    public string Note => Entry.Description.Trim().Length > 0 ? Entry.Description.ReplaceLineEndings(" ").Trim() : "（説明なし）";
}

/// <summary>プロジェクトの画像を選んで並べ、HTML や Markdown と一緒に出力する。</summary>
public sealed class ExportDialog : DialogBase
{
    private readonly Project _project;
    private readonly AppSettings _settings;
    private readonly Func<CaptureEntry, BitmapSource> _render;
    private readonly TextBox _heading, _folder;
    private static readonly double[] SecondChoices = [0.5, 1, 1.5, 2, 3, 5, 10];

    private readonly CheckBox _html, _markdown, _slideshow, _gif, _open, _watermark;
    private readonly ComboBox _seconds = new() { Width = 96 };
    private readonly ComboBox _evidence = new() { Width = 150, ItemsSource = EvidenceChoices };
    private readonly TextBlock _count = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly ProgressBar _progress = new() { Height = 6, Margin = new Thickness(0, 14, 0, 0), Visibility = Visibility.Collapsed };
    private CancellationTokenSource? _running;

    /// <summary>EvidencePosition の順。</summary>
    internal static readonly string[] EvidenceChoices = ["なし", "ヘッダー（上）", "フッター（下）"];

    internal ObservableCollection<ExportItem> Items { get; }
    internal ListBox List { get; }
    internal ListReorder<ExportItem> Reorder { get; }

    public string Heading => _heading.Text.Trim();
    public string Folder { get => _folder.Text.Trim(); internal set => _folder.Text = value; }
    public bool Html { get => _html.IsChecked == true; internal set => _html.IsChecked = value; }
    public bool Markdown { get => _markdown.IsChecked == true; internal set => _markdown.IsChecked = value; }
    public bool Slideshow { get => _slideshow.IsChecked == true; internal set => _slideshow.IsChecked = value; }
    public bool Gif { get => _gif.IsChecked == true; internal set => _gif.IsChecked = value; }
    public double Seconds => SecondChoices[Math.Max(0, _seconds.SelectedIndex)];
    public EvidencePosition Evidence { get => (EvidencePosition)Math.Max(0, _evidence.SelectedIndex); internal set => _evidence.SelectedIndex = (int)value; }
    public bool AddWatermark { get => _watermark.IsChecked == true; internal set => _watermark.IsChecked = value; }
    public bool OpenAfter => _open.IsChecked == true;

    /// <summary>出力したフォルダ。終わっていなければ null。</summary>
    public string? Result { get; private set; }

    /// <param name="entries">出力する順に並べた画像。</param>
    public ExportDialog(Window owner, Project project, IEnumerable<CaptureEntry> entries, AppSettings settings, Func<CaptureEntry, BitmapSource> render)
        : base(owner, "プロジェクトを出力", 620)
    {
        _project = project;
        _render = render;
        _settings = settings;
        Items = [.. entries.Select(e => new ExportItem(e, !project.Data.OutputExcluded.Contains(e.Id)))];

        _heading = new TextBox { Text = project.Data.OutputHeading ?? project.Name, MaxLength = 200 };
        Body.Children.Add(Label("見出し"));
        Body.Children.Add(_heading);

        var all = new Button { Content = "すべて選ぶ", Padding = new Thickness(10, 4, 10, 4) };
        var none = new Button { Content = "すべて外す", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(6, 0, 0, 0) };
        all.Click += (_, _) => IncludeAll(true);
        none.Click += (_, _) => IncludeAll(false);
        var row = new DockPanel { Margin = new Thickness(0, 16, 0, 6) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { all, none } };
        DockPanel.SetDock(buttons, Dock.Right);
        row.Children.Add(buttons);
        row.Children.Add(_count);
        Body.Children.Add(row);

        List = new ListBox
        {
            ItemsSource = Items, Height = Math.Clamp(SystemParameters.WorkArea.Height - 685, 120, 268), HorizontalContentAlignment = HorizontalAlignment.Stretch, ItemTemplate = ItemTemplate(),
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(List, ScrollBarVisibility.Disabled);
        List.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler((_, _) => UpdateCount()));
        Reorder = new ListReorder<ExportItem>(List, Items, () => _running == null, () => { });
        Body.Children.Add(List);
        Body.Children.Add(Note("上から順に番号を付けて出力します。ドラッグ（または Alt+↑↓）で並べ替えられます。"));

        _html = new CheckBox { Content = "HTML（ブラウザーで見る、印刷する）", IsChecked = settings.ExportHtml };
        _markdown = new CheckBox { Content = "Markdown（GitHub や Wiki に置く）", IsChecked = settings.ExportMarkdown };
        _slideshow = new CheckBox { Content = "スライドショー（HTML、自動で切り替え）", IsChecked = settings.ExportSlideshow };
        _gif = new CheckBox { Content = "アニメ GIF（256色）", IsChecked = settings.ExportGif };
        Body.Children.Add(Label("一緒に作るもの", 16));
        Body.Children.Add(new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Children = { _html, _markdown, _slideshow, _gif } });

        foreach (var x in SecondChoices) _seconds.Items.Add($"{x} 秒");
        _seconds.SelectedIndex = Math.Max(0, Array.IndexOf(SecondChoices, SecondChoices.MinBy(x => Math.Abs(x - settings.ExportSeconds))));
        var time = new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0),
            Children = { new TextBlock { Text = "1枚の表示時間", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) }, _seconds },
        };
        void UpdateTime() => time.Visibility = Slideshow || Gif ? Visibility.Visible : Visibility.Collapsed;
        foreach (var c in new[] { _slideshow, _gif }) { c.Checked += (_, _) => UpdateTime(); c.Unchecked += (_, _) => UpdateTime(); }
        UpdateTime();
        Body.Children.Add(time);

        Evidence = settings.ExportEvidence ?? settings.Evidence;
        Body.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0),
            Children =
            {
                new TextBlock { Text = "撮影情報", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) }, _evidence,
                new TextBlock { Text = "日時とユーザー名を画像の外側に付ける", FontSize = 12, Foreground = System.Windows.Media.Brushes.DimGray, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) },
            },
        });

        _watermark = new CheckBox { Content = $"透かしを入れる（{settings.WatermarkText}）", IsChecked = settings.ExportWatermark ?? settings.AddWatermark };
        Body.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0),
            Children =
            {
                _watermark,
                new TextBlock { Text = "文言と色は、設定の「透かし」で変える", FontSize = 12, Foreground = System.Windows.Media.Brushes.DimGray, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) },
            },
        });

        _folder = new TextBox { Text = settings.LastProjectExportFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) };
        var browse = new Button { Content = "参照…", Margin = new Thickness(8, 0, 0, 0) };
        browse.Click += (_, _) =>
        {
            var d = new OpenFolderDialog { Title = "出力先フォルダ" };
            if (Directory.Exists(Folder)) d.InitialDirectory = Folder;
            if (d.ShowDialog(this) == true) Folder = d.FolderName;
        };
        DockPanel.SetDock(browse, Dock.Right);
        Body.Children.Add(Label("出力先", 16));
        Body.Children.Add(new DockPanel { Children = { browse, _folder } });
        Body.Children.Add(Note("この中に、プロジェクト名と日時を付けた新しいフォルダを作ります。モザイクなどで隠す前の画像は含めません。"));
        _open = new CheckBox { Content = "出力したフォルダを開く", IsChecked = settings.OpenAfterExport, Margin = new Thickness(0, 12, 0, 0) };
        Body.Children.Add(_open);
        Body.Children.Add(_progress);

        OkButton.Content = "出力する";
        UpdateCount();
    }

    private void IncludeAll(bool value)
    {
        foreach (var x in Items) x.Included = value;
        List.Items.Refresh();
        UpdateCount();
    }

    private void UpdateCount() => _count.Text = $"出力する画像: {Items.Count(x => x.Included)} / {Items.Count}";

    protected override bool Accept()
    {
        _ = RunAsync();
        return false; // 閉じるのは、出力が終わってから
    }

    internal async Task RunAsync()
    {
        if (_running != null) return;
        var entries = Items.Where(x => x.Included).Select(x => x.Entry).ToList();
        if (entries.Count == 0) { ShowError("出力する画像を1つ以上選んでください。"); return; }
        if (!Path.IsPathFullyQualified(Folder)) { ShowError("出力先は C:\\... のような完全なパスで指定してください。"); return; }

        HideError();
        using var cancel = _running = new CancellationTokenSource();
        Body.IsEnabled = OkButton.IsEnabled = false;
        var request = new ExportRequest(_project.Name, Heading.Length > 0 ? Heading : _project.Name, entries, Folder, Html, Markdown, Slideshow, Gif, Seconds);
        var (evidence, watermark) = (Evidence, AddWatermark);
        BitmapSource Render(CaptureEntry x)
        {
            var image = _render(x);
            if (watermark) image = Watermark.Add(image, _settings.WatermarkText, _settings.WatermarkColor, _settings.WatermarkStrength);
            return EvidenceBand.Add(image, x, evidence);
        }
        (_progress.Maximum, _progress.Value, _progress.Visibility) = (request.Steps, 0, Visibility.Visible);
        try
        {
            await Dispatcher.Yield(DispatcherPriority.Background); // 進み具合を表示してから始める
            Directory.CreateDirectory(Folder);
            Result = await ProjectExporter.ExportAsync(request, Render, new Progress<int>(n => _progress.Value = n), cancel.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) // 待たずに呼ばれるので、どの失敗もここで知らせる
        {
            ShowError("出力できませんでした。" + ex.Message);
        }
        finally
        {
            _running = null;
            Body.IsEnabled = OkButton.IsEnabled = true;
            _progress.Visibility = Visibility.Collapsed;
        }
        if (Result != null) Finish();
    }

    /// <summary>次に出力するときのために、選択と順番を覚える。</summary>
    internal void Remember(AppSettings settings)
    {
        _project.Data.Order = [.. Items.Select(x => x.Entry.Id)];
        _project.Data.OutputExcluded = [.. Items.Where(x => !x.Included).Select(x => x.Entry.Id)];
        _project.Data.OutputHeading = Heading.Length > 0 && Heading != _project.Name ? Heading : null;
        settings.ExportHtml = Html;
        settings.ExportMarkdown = Markdown;
        settings.ExportSlideshow = Slideshow;
        settings.ExportGif = Gif;
        settings.ExportSeconds = Seconds;
        settings.OpenAfterExport = OpenAfter;
        settings.ExportEvidence = Evidence;
        settings.ExportWatermark = AddWatermark;
        settings.LastProjectExportFolder = Folder;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_running == null) return;
        // 出力中のキャンセルでは、画面を閉じずに出力だけを止める
        e.Cancel = true;
        _running.Cancel();
    }

    private static DataTemplate ItemTemplate() => (DataTemplate)XamlReader.Parse("""
        <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
          <DockPanel>
            <CheckBox IsChecked="{Binding Included}" MinWidth="0" VerticalAlignment="Center" Margin="0,0,6,0" AutomationProperties.Name="{Binding Entry.Title}"/>
            <Border Width="72" Height="46" Background="#E1E5EB" CornerRadius="3">
              <Image Source="{Binding Entry.Thumbnail}" Stretch="Uniform" RenderOptions.BitmapScalingMode="HighQuality"/>
            </Border>
            <StackPanel Margin="10,0,0,0" VerticalAlignment="Center">
              <TextBlock Text="{Binding Entry.Title}" TextTrimming="CharacterEllipsis"/>
              <TextBlock Text="{Binding Note}" FontSize="12" Foreground="#6B7280" Margin="0,2,0,0" TextTrimming="CharacterEllipsis"/>
            </StackPanel>
          </DockPanel>
        </DataTemplate>
        """);
}
