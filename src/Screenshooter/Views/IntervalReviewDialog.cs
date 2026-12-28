using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Screenshooter.Models;
using Screenshooter.Services;

namespace Screenshooter.Views;

/// <summary>インターバル撮影の1枚。</summary>
internal sealed class ReviewItem(IntervalShot shot, BitmapSource thumbnail, bool duplicate, bool included) : INotifyPropertyChanged
{
    private bool _included = included;

    public IntervalShot Shot { get; } = shot;
    public BitmapSource Thumbnail { get; } = thumbnail;
    /// <summary>直前に残した画像と、ほぼ同じ。</summary>
    public bool Duplicate { get; } = duplicate;
    public string Time => Shot.Time.ToString("HH:mm:ss");
    public string Note => Duplicate ? "重複" : Shot.Manual ? "キーで撮影" : "";
    public double Shade => Duplicate ? 0.45 : 1;

    public bool Included
    {
        get => _included;
        set { _included = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Included))); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>選ぶ画面が、本体に頼む処理。</summary>
/// <param name="Validate">新しいプロジェクトの名前を調べ、使えなければ理由を返す。</param>
/// <param name="Add">画像1枚をプロジェクトに追加する。</param>
internal sealed record ReviewActions(Func<string, string?> Validate, Func<string, Project> Create, Func<Project, IntervalShot, BitmapSource, Task<CaptureEntry>> Add);

/// <summary>インターバル撮影で撮った画像から、プロジェクトに追加するものを選ぶ。閉じただけなら、後で選べるように残す。</summary>
internal sealed class IntervalReviewDialog : DialogBase
{
    private const string NewProjectText = "（新しいプロジェクト）";

    private readonly IntervalSession _session;
    private readonly ReviewActions _actions;
    private readonly bool _withCursor;
    private readonly List<Project> _projects;
    private readonly ObservableCollection<ReviewItem> _items = [];
    private readonly ICollectionView _view;
    private readonly TextBlock _count = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly CheckBox _keep = new() { Content = "重複も含める", VerticalAlignment = VerticalAlignment.Center }, _hide = new() { Content = "重複を隠す", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 12, 0) };
    private readonly ComboBox _target = new() { Width = 260 };
    private readonly TextBox _name = new() { Width = 260, Margin = new Thickness(8, 0, 0, 0) };
    private readonly Image _preview = new() { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
    private readonly ProgressBar _progress = new() { Height = 6, Margin = new Thickness(0, 14, 0, 0) };
    private readonly Button _discard = new() { Content = "すべて破棄…", Margin = new Thickness(0, 0, 24, 0) };
    private bool _busy, _closed;
    private Task _previewing = Task.CompletedTask;

    internal IReadOnlyList<ReviewItem> Items => _items;
    internal ListBox List { get; }
    internal Image Preview => _preview;
    internal bool KeepDuplicates { get => _keep.IsChecked == true; set => _keep.IsChecked = value; }
    internal bool HideDuplicates { get => _hide.IsChecked == true; set => _hide.IsChecked = value; }

    /// <summary>追加した画像。途中で失敗したときは、そこまでの分。</summary>
    public List<CaptureEntry> Added { get; } = [];
    public bool Discarded { get; private set; }
    /// <summary>重複を調べ終えると完了する。</summary>
    internal Task Analysis { get; private set; } = Task.CompletedTask;
    /// <summary>破棄してよいかを尋ねる処理。テストで差し替える。</summary>
    internal Func<bool> ConfirmDiscard { get; set; }

    public IntervalReviewDialog(Window owner, IntervalSession session, IEnumerable<Project> projects, Project? current, AppSettings settings, string? reason, ReviewActions actions)
        : base(owner, "追加する画像を選ぶ", Math.Min(1080, SystemParameters.WorkArea.Width - 40))
    {
        _session = session;
        _actions = actions;
        _withCursor = settings.IncludeCursor;
        _projects = [.. projects];
        _keep.IsChecked = settings.IntervalKeepsDuplicates;
        ConfirmDiscard = () => MessageBox.Show(this, $"撮った{_session.Shots.Count}枚をすべて消します。元には戻せません。", "Screenshooter",
            MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK;

        if (reason != null) Body.Children.Add(Label(reason));

        var all = new Button { Content = "すべて選ぶ", Padding = new Thickness(10, 4, 10, 4) };
        var none = new Button { Content = "すべて外す", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(6, 0, 0, 0) };
        all.Click += (_, _) => Include(_ => true);
        none.Click += (_, _) => Include(_ => false);
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Children = { _keep, _hide, all, none } };
        DockPanel.SetDock(tools, Dock.Right);
        Body.Children.Add(new DockPanel { Margin = new Thickness(0, 0, 0, 8), Children = { tools, _count } });

        _view = CollectionViewSource.GetDefaultView(_items);
        List = new ListBox { ItemsSource = _view, Width = 270, HorizontalContentAlignment = HorizontalAlignment.Stretch, ItemTemplate = ItemTemplate() };
        ScrollViewer.SetHorizontalScrollBarVisibility(List, ScrollBarVisibility.Disabled);
        List.SelectionChanged += (_, _) => _previewing = Task.WhenAll(_previewing, ShowPreviewAsync());
        List.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Space || e.OriginalSource is CheckBox || List.SelectedItem is not ReviewItem x) return;
            x.Included = !x.Included;
            e.Handled = true;
        };
        DockPanel.SetDock(List, Dock.Left);
        Body.Children.Add(new DockPanel
        {
            Height = Math.Clamp(SystemParameters.WorkArea.Height - 380, 220, 540),
            Children = { List, new Border { Background = new SolidColorBrush(Color.FromRgb(0xE1, 0xE5, 0xEB)), CornerRadius = new CornerRadius(4), Margin = new Thickness(12, 0, 0, 0), Padding = new Thickness(8), Child = _preview } },
        });
        Body.Children.Add(Note("↑↓ で画像を送り、Space でチェックを切り替えます。「重複」は、直前に残した画像とほぼ同じものです。"));

        foreach (var p in _projects) _target.Items.Add(p.Name);
        _target.Items.Add(NewProjectText);
        var start = _projects.Find(p => p.Name == session.ProjectName) ?? current;
        _target.SelectedIndex = start == null ? _projects.Count : _projects.IndexOf(start);
        _name.Text = DateTime.Now.ToString("yyyy-MM-dd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        void UpdateTarget() => _name.Visibility = _target.SelectedIndex == _projects.Count ? Visibility.Visible : Visibility.Collapsed;
        _target.SelectionChanged += (_, _) => UpdateTarget();
        UpdateTarget();
        Body.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0),
            Children = { new TextBlock { Text = "追加先", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) }, _target, _name },
        });
        Body.Children.Add(_progress);

        _keep.Click += (_, _) => settings.IntervalKeepsDuplicates = KeepDuplicates;
        _keep.Checked += (_, _) => IncludeDuplicates(true);
        _keep.Unchecked += (_, _) => IncludeDuplicates(false);
        _hide.Checked += (_, _) => _view.Filter = x => !((ReviewItem)x).Duplicate;
        _hide.Unchecked += (_, _) => _view.Filter = null;

        OkButton.Content = "追加";
        CancelButton.Content = "あとで選ぶ";
        Buttons.Children.Insert(0, _discard);
        _discard.Click += (_, _) => Discard();
        Loaded += (_, _) => Analysis = AnalyzeAsync();
        Closed += (_, _) => _closed = true;
        SetBusy(true, session.Shots.Count);
    }

    internal void SelectTarget(string? project, string? newName = null)
    {
        _target.SelectedIndex = newName != null ? _projects.Count : _projects.FindIndex(p => p.Name == project);
        if (newName != null) _name.Text = newName;
    }

    private void SetBusy(bool busy, int steps = 0)
    {
        _busy = busy;
        OkButton.IsEnabled = _discard.IsEnabled = !busy;
        _progress.Visibility = busy ? Visibility.Visible : Visibility.Hidden;
        if (busy) (_progress.Maximum, _progress.Value) = (Math.Max(1, steps), 0);
        UpdateCount();
    }

    private void UpdateCount() => _count.Text = _busy && Added.Count == 0 && _items.Count < _session.Shots.Count
        ? $"重複を調べています… {_items.Count} / {_session.Shots.Count}"
        : $"追加する画像: {_items.Count(x => x.Included)} / {_items.Count}（重複 {_items.Count(x => x.Duplicate)}）";

    private void Include(Func<ReviewItem, bool> value)
    {
        foreach (ReviewItem x in _view) x.Included = value(x);
    }

    private void IncludeDuplicates(bool value)
    {
        foreach (var x in _items.Where(x => x.Duplicate)) x.Included = value;
    }

    /// <summary>撮った順に、直前に残した画像と比べながら一覧に加える。</summary>
    private async Task AnalyzeAsync()
    {
        byte[]? keptBytes = null;
        BitmapSource? kept = null, keptThumbnail = null;
        int unreadable = 0;
        foreach (var shot in _session.Shots.ToList())
        {
            if (_closed) return;
            try
            {
                var (bytes, image, thumbnail, duplicate) = await Task.Run(() =>
                {
                    var data = _session.ReadBytes(shot);
                    // ファイルまで同じなら、画素を読むまでもない
                    if (keptBytes != null && data.AsSpan().SequenceEqual(keptBytes)) return (data, kept!, keptThumbnail!, !shot.Manual);
                    var x = _session.Load(shot);
                    return (data, x, Shrink(x), !shot.Manual && kept != null && !ShotComparer.Differs(kept, x));
                });
                if (_closed) return;
                if (!duplicate) (keptBytes, kept, keptThumbnail) = (bytes, image, thumbnail);
                var item = new ReviewItem(shot, thumbnail, duplicate, !duplicate || KeepDuplicates);
                item.PropertyChanged += (_, _) => UpdateCount();
                _items.Add(item);
                if (List.SelectedItem == null) List.SelectedIndex = 0;
            }
            catch (Exception ex) when (IsReadError(ex)) { unreadable++; }
            _progress.Value++;
            UpdateCount();
        }
        SetBusy(false);
        if (unreadable > 0) ShowError($"{unreadable}枚は、ファイルが壊れているため読めませんでした。");
    }

    private static bool IsReadError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or System.Runtime.InteropServices.COMException or ArgumentException;

    private static BitmapSource Shrink(BitmapSource image)
    {
        double k = Math.Min(1, Math.Min(240.0 / image.PixelWidth, 150.0 / image.PixelHeight));
        // 元の大きな画像を抱え続けないよう、縮めた画素だけを持つ
        var small = new CachedBitmap(new TransformedBitmap(image, new ScaleTransform(k, k)), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        small.Freeze();
        return small;
    }

    private async Task ShowPreviewAsync()
    {
        if (List.SelectedItem is not ReviewItem item) { _preview.Source = null; return; }
        List.ScrollIntoView(item);
        try
        {
            var image = await LoadAsync(item.Shot);
            if (List.SelectedItem == item) _preview.Source = image;
        }
        catch (Exception ex) when (IsReadError(ex)) { _preview.Source = item.Thumbnail; }
    }

    /// <summary>追加するときと同じ見た目の画像。</summary>
    private async Task<BitmapSource> LoadAsync(IntervalShot shot)
    {
        var image = await Task.Run(() => _session.Load(shot));
        return _withCursor && shot.Cursor is { } c ? IntervalSession.DrawCursor(image, c) : image;
    }

    protected override bool Accept()
    {
        _ = AddAsync();
        return false; // 閉じるのは、追加が終わってから
    }

    internal async Task AddAsync()
    {
        if (_busy) return;
        var chosen = _items.Where(x => x.Included).ToList();
        if (chosen.Count == 0) { ShowError("追加する画像を1つ以上選んでください。"); return; }
        var name = _name.Text.Trim();
        bool isNew = _target.SelectedIndex == _projects.Count;
        if (isNew && _actions.Validate(name) is { } problem) { ShowError(problem); return; }

        HideError();
        Body.IsEnabled = CancelButton.IsEnabled = false;
        SetBusy(true, chosen.Count);
        bool done = false;
        try
        {
            var project = isNew ? _actions.Create(name) : _projects[_target.SelectedIndex];
            if (isNew)
            {
                // 途中で失敗してやり直すときに、もう一度作ろうとしないようにする
                _projects.Add(project);
                _target.Items.Insert(_projects.Count - 1, project.Name);
                _target.SelectedIndex = _projects.Count - 1;
            }
            // 表示のために開いているファイルは消せないので、読み終わるのを待つ
            List.SelectedItem = null;
            await _previewing;
            foreach (var x in chosen)
            {
                Added.Add(await _actions.Add(project, x.Shot, await LoadAsync(x.Shot)));
                _session.Remove(x.Shot);
                _items.Remove(x);
                _progress.Value++;
            }
            done = true;
            _session.Delete();
        }
        catch (Exception ex) // 待たずに呼ばれるので、どの失敗もここで知らせる
        {
            ShowError(done ? "画像は追加しましたが、一時フォルダを消せませんでした。" + ex.Message : $"{Added.Count}枚を追加したところで失敗しました。残りは、もう一度「追加」で続けられます。{ex.Message}");
        }
        finally
        {
            Body.IsEnabled = CancelButton.IsEnabled = true;
            SetBusy(false);
        }
        if (!done && _items.Count > 0) List.SelectedIndex = 0;
        if (done && !Directory.Exists(_session.Folder)) Finish();
    }

    internal void Discard()
    {
        if (_busy || !ConfirmDiscard()) return;
        try { _session.Delete(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ShowError("消せませんでした。" + ex.Message); return; }
        Discarded = true;
        Finish();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!Body.IsEnabled) e.Cancel = true; // 追加している途中では閉じない
    }

    private static DataTemplate ItemTemplate() => (DataTemplate)XamlReader.Parse("""
        <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
          <DockPanel>
            <CheckBox IsChecked="{Binding Included}" MinWidth="0" VerticalAlignment="Center" Margin="0,0,6,0" AutomationProperties.Name="{Binding Time}"/>
            <Border Width="112" Height="70" Background="#E1E5EB" CornerRadius="3" Opacity="{Binding Shade}">
              <Image Source="{Binding Thumbnail}" Stretch="Uniform" RenderOptions.BitmapScalingMode="HighQuality"/>
            </Border>
            <StackPanel Margin="10,0,0,0" VerticalAlignment="Center" Opacity="{Binding Shade}">
              <TextBlock Text="{Binding Time}"/>
              <TextBlock Text="{Binding Note}" FontSize="12" Foreground="#4B5563" Margin="0,2,0,0"/>
            </StackPanel>
          </DockPanel>
        </DataTemplate>
        """);
}
