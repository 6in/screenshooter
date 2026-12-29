using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using Screenshooter.Capture;
using Screenshooter.Editing;
using Screenshooter.Models;
using Screenshooter.Services;
using CaptureMode = Screenshooter.Capture.CaptureMode;
using Forms = System.Windows.Forms;

namespace Screenshooter.Views;

public partial class MainWindow : Window
{
    private readonly AppSettings _settings;
    private readonly HotkeyService _hotkeys = new();
    private readonly Forms.NotifyIcon _tray;
    private readonly DispatcherTimer _autoSave = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private readonly Dictionary<Project, ObservableCollection<EditorSession>> _sessions = [];
    private readonly ObservableCollection<Project> _projects = [];
    private readonly ObservableCollection<CaptureEntry> _entries = [];

    private ProjectStore _store = null!;
    private EditorSession? _current;
    private bool _loading;     // 画面側の値を設定中で、変更イベントを無視する
    private bool _capturing;
    private CountdownWindow? _countdown;

    /// <summary>範囲やウィンドウを選ばせる処理。テストでは画面を占有しないものに差し替える。</summary>
    internal Func<CaptureMode, int, Task<CaptureResult?>> SelectArea { get; set; }

    /// <summary>画像に含めるカーソルを取得する処理。テストでは位置を固定したものに差し替える。</summary>
    internal Func<ScreenCursor?> ReadCursor { get; set; } = ScreenCursor.Current;

    internal ListReorder<CaptureEntry> EntryReorder { get; }

    private bool _exiting;

    private Project? CurrentProject => ProjectList.SelectedItem as Project;

    public MainWindow(AppSettings settings)
    {
        _settings = settings;
        // タイマーでは後で撮り直すので、選択中の画面にはカーソルを入れない
        SelectArea = (mode, delay) => CaptureOverlay.RunAsync(mode, delay, delay == 0 ? CursorToInclude() : null);
        _loading = true;
        InitializeComponent();
        _loading = false;

        ProjectList.ItemsSource = _projects;
        EntryList.ItemsSource = _entries;
        EntryReorder = new ListReorder<CaptureEntry>(EntryList, _entries, CanReorder, SaveOrder);
        EntryList.PreviewMouseLeftButtonUp += EntryList_MouseUp; // 並べ替えのドラッグでは開かないよう、後から登録する
        if (settings.Style.CursorSize <= 0) settings.Style.CursorSize = ScreenCursor.CurrentSize(); // 最初は画面と同じ大きさ
        Editor.Canvas.ShapeStyle = settings.Style;
        FontBox.ItemsSource = Fonts.SystemFontFamilies.Select(DisplayFontName).Distinct().Order().ToList();

        StrokeButton.Picked += c =>
        {
            bool highlight = CurrentKind() == ShapeKind.Highlight;
            ApplyStyle(s => { if (highlight) s.HighlightColor = c ?? s.HighlightColor; else s.Stroke = c ?? s.Stroke; });
        };
        FillButton.Picked += c => ApplyStyle(s => s.Fill = c);
        Editor.ZoomChanged += UpdateStatusBar;
        Editor.OutsideClicked += () => SelectTool(Tool.Select);

        _tray = new Forms.NotifyIcon
        {
            Text = "Screenshooter",
            Icon = new System.Drawing.Icon(Application.GetResourceStream(new Uri("pack://application:,,,/Screenshooter;component/Assets/app.ico")).Stream),
            ContextMenuStrip = new Forms.ContextMenuStrip(),
            Visible = true,
        };
        _tray.ContextMenuStrip.Items.Add("矩形キャプチャ", TrayIcon("\uE7A8"), (_, _) => StartCapture(CaptureMode.Region, false));
        _tray.ContextMenuStrip.Items.Add("ウィンドウキャプチャ", TrayIcon("\uE737"), (_, _) => StartCapture(CaptureMode.Window, false));
        _tray.ContextMenuStrip.Items.Add("画面全体をキャプチャ", TrayIcon("\uE7F4"), (_, _) => StartCapture(CaptureMode.Screen, false, menuOpen: true));
        var timer = new Forms.ToolStripMenuItem("タイマー", TrayIcon("\uE916"));
        foreach (var (text, mode, seconds) in TimerChoices)
        {
            timer.DropDownItems.Add(text, null, (_, _) => StartCapture(mode, false, seconds));
            var item = new MenuItem { Header = text };
            item.Click += (_, _) => StartCapture(mode, true, seconds);
            TimerButton.ContextMenu.Items.Add(item);
        }
        AddIntervalMenu(timer);
        InitPlayback();
        _tray.ContextMenuStrip.Items.Add(timer);
        _tray.ContextMenuStrip.Items.Add(new Forms.ToolStripSeparator());
        _tray.ContextMenuStrip.Items.Add("編集画面を開く", TrayIcon("\uE70F"), (_, _) => ShowToFront());
        _tray.ContextMenuStrip.Items.Add("終了", TrayIcon("\uE7E8"), (_, _) => ExitApp());
        _tray.DoubleClick += (_, _) => ShowToFront();

        _autoSave.Tick += (_, _) => { _autoSave.Stop(); SaveDirty(false); };
        _incomingTimer.Tick += AddIncoming;

        OpenStore(settings.RootFolder);
        RegisterHotkeys();
    }

    // ==== 起動・終了 ====

    private void OpenStore(string root)
    {
        try { _store = new ProjectStore(root); LoadProjects(); }
        catch (Exception ex) when (IsFileError(ex) && root != AppSettings.DefaultRoot)
        {
            Error($"保存先「{root}」を開けません。今回は既定の保存先を使います。\n\n{ex.Message}");
            _store = new ProjectStore(AppSettings.DefaultRoot);
            LoadProjects();
        }
    }

    private void LoadProjects()
    {
        _sessions.Clear();
        _projects.Clear();
        foreach (var p in _store.LoadProjects()) _projects.Add(p);
        ProjectList.SelectedItem = _projects.FirstOrDefault(p => p.Name == _settings.LastProject) ?? _projects[0];
    }

    public void ShowToFront()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_exiting) return;
        e.Cancel = true;
        StopPlayback();
        if (!_settings.CloseToTray) { ExitApp(); return; }
        SaveAll();
        Hide();
        if (!_settings.TrayTipShown)
        {
            _settings.TrayTipShown = true;
            SaveSettings();
            _tray.ShowBalloonTip(4000, "Screenshooter", "トレイに常駐しています。終了するには、トレイアイコンの右クリックメニューから「終了」を選んでください。", Forms.ToolTipIcon.Info);
        }
    }

    private void ExitApp()
    {
        if (!SaveAll() && MessageBox.Show(this, "保存できていない編集があります。破棄して終了しますか？", "Screenshooter",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        _exiting = true;
        Application.Current.Shutdown();
    }

    public void DisposeServices()
    {
        StopAgentPipe();
        _filePipe?.Dispose();
        _incomingTimer.Stop();
        _tray.Visible = false;
        _tray.Dispose();
        _hotkeys.Dispose();
    }

    // ==== 保存 ====

    /// <summary>編集内容・タブ・設定をすべて保存する。編集内容を保存できなければ false。</summary>
    public bool SaveAll()
    {
        Editor.CommitText();
        bool ok = SaveDirty(true);
        SaveTabs();
        SaveSettings();
        return ok;
    }

    private bool SaveDirty(bool showDialog)
    {
        bool ok = true;
        foreach (var s in _sessions.Values.SelectMany(x => x).Where(s => s.Dirty && !s.InGesture).ToList())
        {
            try { s.Save(); }
            catch (Exception ex) when (IsFileError(ex))
            {
                ok = false;
                Status.Text = $"「{s.Entry.Title}」を保存できません: {ex.Message}";
                if (showDialog) Error(Status.Text);
            }
        }
        if (!ok) _autoSave.Start(); // 一時的なロックなどに備えて再試行する
        return ok;
    }

    private void SaveTabs()
    {
        foreach (var (project, tabs) in _sessions)
        {
            project.Data.OpenTabs = [.. tabs.Select(t => t.Entry.Id)];
            if (project == CurrentProject) project.Data.ActiveTab = (Tabs.SelectedItem as EditorSession)?.Entry.Id;
            try { _store.SaveProject(project); }
            catch (Exception ex) when (IsFileError(ex)) { Status.Text = "タブの状態を保存できません: " + ex.Message; }
        }
    }

    private void SaveSettings()
    {
        try { _settings.Save(); }
        catch (Exception ex) when (IsFileError(ex)) { Status.Text = "設定を保存できません: " + ex.Message; }
    }

    // ==== プロジェクト ====

    private void ProjectList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CurrentProject is not { } project) return;
        StopPlayback();
        Editor.CommitText();
        SaveDirty(false);
        if (e.RemovedItems.Count > 0 && e.RemovedItems[0] is Project old && _sessions.ContainsKey(old))
            old.Data.ActiveTab = _current?.Entry.Id;

        _settings.LastProject = project.Name;
        ReloadEntries(project);

        var tabs = TabsOf(project, () => _entries);
        Tabs.ItemsSource = tabs;
        Tabs.SelectedItem = tabs.FirstOrDefault(t => t.Entry.Id == project.Data.ActiveTab) ?? tabs.LastOrDefault();
        if (Tabs.SelectedItem == null) SetCurrent(null);
        SaveTabs();
    }

    /// <summary>プロジェクトのタブ。まだ読み込んでいなければ、前回開いていたタブを復元する。</summary>
    private ObservableCollection<EditorSession> TabsOf(Project project, Func<IEnumerable<CaptureEntry>> entries)
    {
        if (_sessions.TryGetValue(project, out var tabs)) return tabs;
        tabs = [];
        if (project.Data.OpenTabs.Count > 0)
        {
            var list = entries().ToList();
            foreach (var id in project.Data.OpenTabs)
                if (list.Find(x => x.Id == id) is { } entry && TryOpenSession(entry, false) is { } s) tabs.Add(s);
        }
        return _sessions[project] = tabs;
    }

    /// <summary>画像を新しい順に読む。開いているタブがあれば同じ Entry を使い、名前やサムネイルの更新を一覧にも反映する。</summary>
    private List<CaptureEntry> LoadEntries(Project project)
    {
        var open = _sessions.TryGetValue(project, out var tabs) ? tabs.ToDictionary(t => t.Entry.Id, t => t.Entry) : [];
        return [.. _store.LoadEntries(project).Select(x => open.GetValueOrDefault(x.Id, x))];
    }

    private void ReloadEntries(Project project)
    {
        _loading = true;
        OrderBox.SelectedIndex = project.Data.ShowInOrder ? 1 : 0;
        _loading = false;
        _entries.Clear();
        try
        {
            var list = LoadEntries(project);
            foreach (var x in project.Data.ShowInOrder ? ProjectStore.InOrder(project, list) : list) _entries.Add(x);
        }
        catch (Exception ex) when (IsFileError(ex)) { Status.Text = "画像の一覧を読み込めません: " + ex.Message; }
        UpdateEntryHeader();
    }

    private void UpdateEntryHeader() => EntryHeader.Text = $"画像（{_entries.Count}）";

    /// <summary>新しい画像を一覧に加える。出力順では最後か、複製元のすぐ後に置く。</summary>
    private void AddEntry(CaptureEntry entry, CaptureEntry? after = null, bool scroll = true)
    {
        bool ordered = entry.Project.Data.ShowInOrder;
        int source = after == null ? -1 : _entries.IndexOf(after);
        _entries.Insert(!ordered ? 0 : source >= 0 ? source + 1 : _entries.Count, entry);
        if (ordered) SaveOrder();
        UpdateEntryHeader();
        if (scroll) EntryList.ScrollIntoView(entry);
    }

    private void Order_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || CurrentProject is not { } p) return;
        p.Data.ShowInOrder = OrderBox.SelectedIndex == 1;
        ReloadEntries(p);
        SelectCurrentEntry();
        SaveTabs();
    }

    private bool CanReorder()
    {
        if (CurrentProject?.Data.ShowInOrder == true) return true;
        Notify("並べ替えるには、一覧の並べ方を「出力順」にしてください。", false);
        return false;
    }

    private void SaveOrder()
    {
        if (CurrentProject is not { } p) return;
        p.Data.Order = [.. _entries.Select(x => x.Id)];
        SelectCurrentEntry();
        SaveTabs();
    }

    private void SelectCurrentEntry() => EntryList.SelectedItem = _current == null ? null : _entries.FirstOrDefault(x => x.Id == _current.Entry.Id);

    private void ExportProject_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentProject is not { } p) return;
        Editor.CommitText();
        Editor.Canvas.AbortGesture();
        if (_entries.Count == 0) { Notify("出力する画像がありません。", false); return; }
        var d = new ExportDialog(this, p, ProjectStore.InOrder(p, _entries), _settings, RenderEntry);
        if (d.ShowDialog() != true || d.Result is not { } folder) return;
        FinishExport(p, d, folder);
        if (d.OpenAfter) OpenFolder(folder);
    }

    internal void FinishExport(Project p, ExportDialog d, string folder)
    {
        d.Remember(_settings);
        SaveSettings();
        ReloadEntries(p);
        SelectCurrentEntry();
        SaveTabs();
        Notify("プロジェクトを出力しました。");
        Status.Text = "出力しました: " + folder;
    }

    /// <summary>開いている画像は、まだ保存していない編集まで含める。</summary>
    internal System.Windows.Media.Imaging.BitmapSource RenderEntry(CaptureEntry entry) => (FindSession(entry) ?? new EditorSession(_store, entry)).Render();

    private void NewProject_Click(object sender, RoutedEventArgs e)
    {
        var name = DateTime.Now.ToString("yyyy-MM-dd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        var d = new PromptDialog(this, "新しいプロジェクト", "プロジェクト名（フォルダ名になります）", name, n => _store.ValidateProjectName(n));
        if (d.ShowDialog() != true) return;
        Try("プロジェクトを作成できません", () =>
        {
            var p = _store.CreateProject(d.Value);
            _projects.Add(p);
            ProjectList.SelectedItem = p;
        });
    }

    /// <summary>操作は選択中のプロジェクトに対して行うので、ボタンのあるプロジェクトを選んでから開く。</summary>
    private void ProjectMenu_Click(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        ProjectList.SelectedItem = button.DataContext;
        var menu = ProjectList.ContextMenu;
        menu.PlacementTarget = button;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    /// <summary>右クリックでは、これまでどおりマウスの位置に出す。</summary>
    private void ProjectMenu_Closed(object sender, RoutedEventArgs e)
    {
        var menu = (ContextMenu)sender;
        menu.ClearValue(ContextMenu.PlacementTargetProperty);
        menu.ClearValue(ContextMenu.PlacementProperty);
    }

    private void RenameProject_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentProject is not { } p) return;
        var d = new PromptDialog(this, "プロジェクト名の変更", "新しい名前（フォルダ名も変わります）", p.Name, n => _store.ValidateProjectName(n, p));
        if (d.ShowDialog() != true || !SaveAll()) return;
        Try("名前を変更できません", () =>
        {
            _store.RenameProject(p, d.Value);
            _settings.LastProject = p.Name;
            SaveSettings();
            UpdateTitle();
        });
    }

    private void DeleteProject_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentProject is not { } p) return;
        if (!Confirm($"プロジェクト「{p.Name}」と画像 {_entries.Count} 件をごみ箱へ移動しますか？")) return;
        Try("削除できません", () =>
        {
            SaveAll();
            _store.DeleteProject(p);
            _sessions.Remove(p);
            SetCurrent(null);
            int index = _projects.IndexOf(p);
            _projects.Remove(p);
            if (_projects.Count == 0) _projects.Add(_store.CreateProject(ProjectStore.DefaultProjectName));
            ProjectList.SelectedIndex = Math.Min(index, _projects.Count - 1);
        });
    }

    private void OpenProjectFolder_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentProject is { } p) OpenFolder(p.Folder);
    }

    // ==== 画像一覧 ====

    private void EntryList_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (ItemUnder<CaptureEntry>(e.OriginalSource) is { } entry) OpenEntry(entry);
    }

    private void EntryList_KeyDown(object sender, KeyEventArgs e)
    {
        if (EntryList.SelectedItem is not CaptureEntry entry) return;
        if (e.Key == Key.Enter) OpenEntry(entry);
        else if (e.Key == Key.Delete) DeleteEntry(entry);
        else return;
        e.Handled = true;
    }

    private void EntryMenu_Opened(object sender, RoutedEventArgs e)
    {
        var menu = (ContextMenu)sender;
        if (EntryList.SelectedItem is not CaptureEntry entry) { menu.IsOpen = false; return; }
        MoveMenu.Items.Clear();
        foreach (var p in _projects.Where(p => p != entry.Project))
        {
            var item = new MenuItem { Header = new TextBlock { Text = p.Name } };
            item.Click += (_, _) => MoveEntry(entry, p);
            MoveMenu.Items.Add(item);
        }
        MoveMenu.IsEnabled = MoveMenu.Items.Count > 0;
    }

    private void OpenEntry_Click(object sender, RoutedEventArgs e)
    {
        if (EntryList.SelectedItem is CaptureEntry entry) OpenEntry(entry);
    }

    private void OpenEntryFolder_Click(object sender, RoutedEventArgs e)
    {
        if (EntryList.SelectedItem is CaptureEntry entry) OpenFolder(entry.Folder);
    }

    private void DeleteEntry_Click(object sender, RoutedEventArgs e)
    {
        if (EntryList.SelectedItem is CaptureEntry entry) DeleteEntry(entry);
    }

    private void RenameEntry_Click(object sender, RoutedEventArgs e)
    {
        if (EntryList.SelectedItem is not CaptureEntry entry) return;
        var d = new PromptDialog(this, "画像名の変更", "新しい名前", entry.Title, n => n.Length is > 0 and <= 200 ? null : "名前は1～200文字で入力してください。");
        if (d.ShowDialog() != true) return;
        Try("名前を変更できません", () =>
        {
            if (FindSession(entry) is { } s)
            {
                s.Rename(d.Value);
                s.Save();
            }
            else
            {
                var doc = _store.LoadDocument(entry);
                doc.Title = d.Value;
                _store.SaveDocument(entry, doc);
                entry.Title = d.Value;
            }
            UpdateTitle();
        });
    }

    private void DuplicateImage_Click(object sender, RoutedEventArgs e)
    {
        if (_current != null) DuplicateImage(_current.Entry);
    }

    private void DuplicateEntry_Click(object sender, RoutedEventArgs e)
    {
        if (EntryList.SelectedItem is CaptureEntry entry) DuplicateImage(entry);
    }

    /// <summary>元画像と図形をまとめて複製し、新しいタブで開く。</summary>
    private void DuplicateImage(CaptureEntry entry)
    {
        Try("画像を複製できません", () =>
        {
            Editor.CommitText();
            if (FindSession(entry) is { Dirty: true } s) s.Save(); // 直前の編集まで複製に含める
            var copy = _store.DuplicateCapture(entry);
            AddEntry(copy, entry);
            OpenEntry(copy);
            FindSession(copy)?.Save(); // サムネイルを作る
            Status.Text = $"「{entry.Title}」を複製しました。";
        });
    }

    private void DeleteEntry(CaptureEntry entry)
    {
        if (!Confirm($"「{entry.Title}」をごみ箱へ移動しますか？")) return;
        Try("削除できません", () =>
        {
            Editor.CommitText();
            _store.DeleteEntry(entry);
            RemoveTab(FindSession(entry), false);
            _entries.Remove(entry);
            UpdateEntryHeader();
            SaveTabs();
        });
    }

    private void MoveEntry(CaptureEntry entry, Project target)
    {
        Try("移動できません", () =>
        {
            if (FindSession(entry) is { } s && !RemoveTab(s, true)) return;
            _store.MoveEntry(entry, target);
            _entries.Remove(entry);
            UpdateEntryHeader();
            SaveTabs();
            Status.Text = $"「{entry.Title}」を「{target.Name}」へ移動しました。";
        });
    }

    private void OpenEntry(CaptureEntry entry)
    {
        var tabs = _sessions[entry.Project];
        var s = FindSession(entry);
        if (s == null)
        {
            s = TryOpenSession(entry, true);
            if (s == null) return;
            tabs.Add(s);
        }
        Tabs.SelectedItem = s;
        Tabs.ScrollIntoView(s);
        SaveTabs();
    }

    /// <summary>プロジェクトの画像をすべてタブに出し、出力順に並べる。開いていたタブは編集の履歴ごと残し、表示中の画像も変えない。</summary>
    private void OpenAll_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentProject is not { } p || !_sessions.TryGetValue(p, out var tabs)) return;
        if (_entries.Count == 0) { Notify("表示する画像がありません。", false); return; }
        StopPlayback();
        int next = 0, failed = 0;
        foreach (var entry in ProjectStore.InOrder(p, _entries))
        {
            if (FindSession(entry) is { } open)
            {
                // 表示中のタブを動かすと選択が外れるので、手前のタブを後ろへ回して位置を合わせる
                if (open == Tabs.SelectedItem) while (tabs.IndexOf(open) > next) tabs.Move(next, tabs.Count - 1);
                else tabs.Move(tabs.IndexOf(open), next);
                next++;
            }
            else if (TryOpenSession(entry, false) is { } s) tabs.Insert(next++, s);
            else failed++;
        }
        if (Tabs.SelectedItem == null && tabs.Count > 0) Tabs.SelectedItem = tabs[0];
        if (Tabs.SelectedItem != null) Tabs.ScrollIntoView(Tabs.SelectedItem);
        SaveTabs();
        if (failed > 0) Notify($"{failed}枚の画像を開けませんでした。", false);
    }

    private EditorSession? FindSession(CaptureEntry entry) =>
        _sessions.TryGetValue(entry.Project, out var tabs) ? tabs.FirstOrDefault(t => t.Entry.Id == entry.Id) : null;

    private EditorSession? TryOpenSession(CaptureEntry entry, bool showError)
    {
        try { return NewSession(entry); }
        catch (Exception ex) when (IsFileError(ex))
        {
            if (showError) Error($"「{entry.Title}」を開けません。\n\n{ex.Message}");
            return null;
        }
    }

    private EditorSession NewSession(CaptureEntry entry)
    {
        var s = new EditorSession(_store, entry);
        s.Changed += () =>
        {
            if (s == _current) UpdateEditorState();
            if (s.Dirty) { _autoSave.Stop(); _autoSave.Start(); }
        };
        s.SelectionChanged += () => { if (s == _current) UpdateProperties(); };
        return s;
    }

    // ==== タブ ====

    private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.OriginalSource == Tabs && Tabs.SelectedItem is EditorSession s) SetCurrent(s);
        else if (Tabs.SelectedItem == null) SetCurrent(null);
    }

    private void SetCurrent(EditorSession? s)
    {
        if (s != null)
        {
            try { _ = s.BaseImage; }
            catch (Exception ex) when (IsFileError(ex))
            {
                Error($"「{s.Entry.Title}」の画像を読み込めません。\n\n{ex.Message}");
                // 選択変更の処理中なので、一覧の変更は後で行う
                Dispatcher.BeginInvoke(() => RemoveTab(s, false));
                s = null;
            }
        }
        _current = s;
        Editor.Session = s;
        SelectCurrentEntry();
        ShowDescription();
        UpdateTitle();
        UpdateEditorState();
        UpdateProperties();
    }

    private void ShowDescription()
    {
        _loading = true;
        DescriptionBox.Text = _current?.Entry.Description ?? "";
        DescriptionBox.IsUndoEnabled = false; // 前の画像の説明まで元に戻せないよう、履歴を消す
        DescriptionBox.IsUndoEnabled = true;
        _loading = false;
    }

    internal bool CloseTab(EditorSession s) => RemoveTab(s, true);

    private void CloseTab_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is EditorSession s && CloseTab(s)) SaveTabs();
    }

    /// <summary>表示中のタブは最後に閉じる。先に閉じると、残りのタブを1つずつ表示してしまう。保存できないタブがあれば、そこでやめる。</summary>
    private void CloseAllTabs_Click(object sender, RoutedEventArgs e)
    {
        if (Tabs.ItemsSource is not IEnumerable<EditorSession> tabs) return;
        StopPlayback();
        foreach (var s in tabs.OrderBy(t => t == _current).ToList())
            if (!RemoveTab(s, true)) break;
        SaveTabs();
    }

    private void Tabs_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle || ItemUnder<EditorSession>(e.OriginalSource) is not { } s) return;
        e.Handled = true;
        if (RemoveTab(s, true)) SaveTabs();
    }

    /// <summary>タブを取り除く。保存に失敗したときは残して false を返す。</summary>
    private bool RemoveTab(EditorSession? s, bool save)
    {
        if (s == null || !_sessions.TryGetValue(s.Entry.Project, out var tabs)) return true;
        if (save)
        {
            if (s == _current) Editor.CommitText();
            if (s.Dirty)
            {
                try { s.Save(); }
                catch (Exception ex) when (IsFileError(ex))
                {
                    Error($"「{s.Entry.Title}」を保存できないため、タブを閉じませんでした。\n\n{ex.Message}");
                    return false;
                }
            }
        }
        int index = tabs.IndexOf(s);
        if (index < 0) return true;
        bool wasCurrent = Tabs.SelectedItem == s;
        tabs.RemoveAt(index);
        if (wasCurrent && Tabs.ItemsSource == tabs && tabs.Count > 0) Tabs.SelectedItem = tabs[Math.Min(index, tabs.Count - 1)];
        if (tabs.Count == 0 && Tabs.ItemsSource == tabs) SetCurrent(null);
        return true;
    }

    private void Tabs_Wheel(object sender, MouseWheelEventArgs e)
    {
        if (FindChild<ScrollViewer>(Tabs) is not { } sv) return;
        sv.ScrollToHorizontalOffset(sv.HorizontalOffset - e.Delta);
        e.Handled = true;
    }

    // ==== キャプチャ ====

    private void CaptureRegion_Click(object sender, RoutedEventArgs e) => StartCapture(CaptureMode.Region, true);
    private void CaptureWindow_Click(object sender, RoutedEventArgs e) => StartCapture(CaptureMode.Window, true);
    private void CaptureScreen_Click(object sender, RoutedEventArgs e) => StartCapture(CaptureMode.Screen, true);

    private static readonly (string Text, CaptureMode Mode, int Seconds)[] TimerChoices =
    [
        .. new[] { 3, 5, 10 }.Select(s => ($"{s}秒後に矩形キャプチャ", CaptureMode.Region, s)),
        .. new[] { 3, 5, 10 }.Select(s => ($"{s}秒後にウィンドウキャプチャ", CaptureMode.Window, s)),
        .. new[] { 3, 5, 10 }.Select(s => ($"{s}秒後に画面全体をキャプチャ", CaptureMode.Screen, s)),
    ];

    private void Timer_Click(object sender, RoutedEventArgs e)
    {
        UpdateIntervalMenu();
        TimerButton.ContextMenu.PlacementTarget = TimerButton;
        TimerButton.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        TimerButton.ContextMenu.IsOpen = true;
    }

    /// <param name="hideSelf">編集画面が写り込まないよう、撮影の間だけ隠すか。</param>
    /// <param name="delaySeconds">範囲を選んでから撮影するまでの秒数。待つ間に、撮りたい画面の準備ができる。</param>
    /// <param name="menuOpen">トレイのメニューから始めたか。メニューが写り込まないよう、消えるのを待つ。</param>
    private async void StartCapture(CaptureMode mode, bool hideSelf, int delaySeconds = 0, bool menuOpen = false)
    {
        if (_recorder != null)
        {
            // インターバル撮影中のホットキーは、間隔を待たずに1枚撮る
            if (delaySeconds == 0) _recorder.ShootNow();
            return;
        }
        if (_countdown != null && delaySeconds == 0)
        {
            // カウントダウン中にホットキーを押したら、選んである範囲を待たずに撮影する
            _countdown.SkipToEnd();
            return;
        }
        // 確認画面などを表示中は始めない（IsEnabled はモーダル表示中も true のため、所有ウィンドウで見る）
        if (_capturing || OwnedWindows.Count > 0) return;
        StopPlayback();
        _capturing = true;
        bool hidden = false;
        try
        {
            Editor.CommitText();
            Editor.Canvas.AbortGesture();
            if (hideSelf && IsVisible)
            {
                hidden = true;
                Hide();
                await Task.Delay(250); // 画面から消えるのを待つ
            }
            else if (menuOpen) await Task.Delay(250);
            var result = await SelectArea(mode, delaySeconds);
            if (result != null && delaySeconds > 0) result = await CaptureLater(result, delaySeconds);
            if (result == null) return;

            if (CurrentProject is not { } project) return;
            try
            {
                var entry = _store.CreateCapture(project, result.Image, result.Title);
                AddEntry(entry);
                OpenEntry(entry);
                FindSession(entry)?.Save(); // サムネイルを作る
                hidden = false;
                ShowToFront();
                Status.Text = $"「{project.Name}」に追加しました。";
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                await TryCopy(result.Image);
                ShowToFront();
                Error($"キャプチャを保存できませんでした。画像はクリップボードにコピーしてあります。\n\n{ex.Message}");
            }
        }
        catch (Exception ex)
        {
            Error("キャプチャできませんでした。\n\n" + ex.Message);
        }
        finally
        {
            if (hidden && !_exiting) Show();
            _capturing = false;
        }
    }

    private ScreenCursor? CursorToInclude() => _settings.IncludeCursor ? ReadCursor() : null;

    /// <summary>選択済みの範囲を、指定の秒数が過ぎてから撮影する。中止や失敗のときは null。</summary>
    private async Task<CaptureResult?> CaptureLater(CaptureResult selected, int seconds)
    {
        // 選んだウィンドウが隠れていたら手前に出す（以後は、重なったメニューなども含めて見えたまま撮る）
        if (selected.Window != IntPtr.Zero) NativeMethods.SetForegroundWindow(selected.Window);

        var frame = new AreaFrame(() => ScreenSnapshot.CurrentArea(selected));
        _countdown = new CountdownWindow(TimeSpan.FromSeconds(seconds));
        try
        {
            frame.Show();
            _countdown.Show();
            if (!await _countdown.Result) return null;
        }
        finally
        {
            _countdown = null;
            frame.Close();
        }
        await Task.Delay(120); // 枠と秒数の表示が消えるのを待つ

        var image = ScreenSnapshot.CurrentArea(selected) is { } area ? ScreenSnapshot.Take(CursorToInclude()).Crop(area) : null;
        if (image != null) return selected with { Image = image };
        Error("選んだウィンドウが閉じられたか、画面の外にあるため、キャプチャできませんでした。");
        return null;
    }

    private void RegisterHotkeys()
    {
        _hotkeys.Clear();
        var failed = new List<string>();
        void Add(int id, string text, CaptureMode mode)
        {
            if (!Hotkey.TryParse(text, out var h) || !_hotkeys.Register(id, h, () => StartCapture(mode, false))) failed.Add(text);
        }
        Add(1, _settings.RegionHotkey, CaptureMode.Region);
        Add(2, _settings.WindowHotkey, CaptureMode.Window);
        Add(3, _settings.ScreenHotkey, CaptureMode.Screen);

        RegionButton.ToolTip = $"矩形キャプチャ ({_settings.RegionHotkey})　範囲を選んで撮る";
        WindowButton.ToolTip = $"ウィンドウキャプチャ ({_settings.WindowHotkey})　ウィンドウを選んで撮る";
        ScreenButton.ToolTip = $"画面全体をキャプチャ ({_settings.ScreenHotkey})　カーソルのある画面を、すぐに撮る";
        EmptyHint.Text = $"{_settings.RegionHotkey} で矩形、{_settings.WindowHotkey} でウィンドウ、{_settings.ScreenHotkey} で画面全体をキャプチャします。\n画像ファイルをここにドロップしても追加できます。\n左の一覧から、以前の画像も開けます。";

        bool usesPrintScreen = _settings.RegionHotkey.Contains("PrintScreen") || _settings.WindowHotkey.Contains("PrintScreen") || _settings.ScreenHotkey == "PrintScreen";
        if (failed.Count > 0)
            NoticeText.Text = $"ホットキー {string.Join("、", failed)} は、ほかのアプリが使用中のため登録できませんでした。右上の設定から別のキーに変更できます。";
        else if (usesPrintScreen && !_settings.HidePrintScreenNotice && !HotkeyService.IsSnippingToolKeyDisabled())
            NoticeText.Text = "PrintScreen を押すと Windows の Snipping Tool が開く場合は、Windows の設定で「PrintScreen キーを使用して画面キャプチャを開く」をオフにしてください。";
        else NoticeText.Text = "";
        Notice.Visibility = NoticeText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void NoticeOpen_Click(object sender, RoutedEventArgs e) =>
        Try("設定を開けません", () => Process.Start(new ProcessStartInfo("ms-settings:easeofaccess-keyboard") { UseShellExecute = true }));

    private void NoticeClose_Click(object sender, RoutedEventArgs e)
    {
        _settings.HidePrintScreenNotice = true;
        SaveSettings();
        Notice.Visibility = Visibility.Collapsed;
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        _hotkeys.Clear(); // 入力欄でホットキー自体を押せるようにする
        try
        {
            var d = new SettingsDialog(this, _settings);
            if (d.ShowDialog() != true) return;
            _settings.RegionHotkey = d.RegionHotkey;
            _settings.WindowHotkey = d.WindowHotkey;
            _settings.ScreenHotkey = d.ScreenHotkey;
            _settings.IncludeCursor = d.IncludeCursor;
            _settings.Evidence = d.Evidence;
            _settings.AddWatermark = d.AddWatermark;
            _settings.WatermarkText = d.WatermarkText;
            _settings.WatermarkColor = d.WatermarkColor;
            _settings.WatermarkStrength = d.WatermarkStrength;
            _settings.CloseToTray = d.CloseToTray;
            _settings.AllowAgents = d.AllowAgents;
            _settings.AllowAgentImages = d.AllowAgentImages;
            _settings.AgentInbox = d.AgentInbox;
            if (d.OpenWith != OpenWithEntry.IsRegistered) Try("エクスプローラーの「プログラムから開く」の登録を変えられません", () => OpenWithEntry.Set(d.OpenWith));
            if (d.SendTo != SendToShortcut.IsRegistered) Try("エクスプローラーの「送る」の登録を変えられません", () => SendToShortcut.Set(d.SendTo));
            UpdateAgentPipe();
            if (!string.Equals(Path.GetFullPath(d.RootFolder), _store.Root, StringComparison.OrdinalIgnoreCase))
            {
                if (!SaveAll()) return;
                SetCurrent(null);
                _settings.RootFolder = d.RootFolder;
                OpenStore(d.RootFolder);
            }
            SaveSettings();
        }
        finally { RegisterHotkeys(); }
    }

    // ==== 出力 ====

    private async void Copy_Click(object sender, RoutedEventArgs e)
    {
        Editor.CommitText();
        if (_current is { } s && await TryCopy(RenderForOutput(s))) Notify($"クリップボードにコピーしました{OutputNote}。");
    }

    private System.Windows.Media.Imaging.BitmapSource RenderForOutput(EditorSession s)
    {
        var image = s.Render();
        if (_settings.AddWatermark) image = Watermark.Add(image, _settings.WatermarkText, _settings.WatermarkColor, _settings.WatermarkStrength);
        return EvidenceBand.Add(image, s.Entry, _settings.Evidence);
    }

    /// <summary>帯や透かしを付けたことに気付けるよう、結果の知らせに添える。</summary>
    private string OutputNote => (_settings.Evidence != EvidencePosition.None, _settings.AddWatermark) switch
    {
        (true, true) => "（撮影情報と透かし付き）",
        (true, false) => "（撮影情報付き）",
        (false, true) => "（透かし付き）",
        _ => "",
    };

    /// <summary>クリップボードの画像を読む処理。テストでは実際のクリップボードに触れないものに差し替える。</summary>
    internal Func<Task<System.Windows.Media.Imaging.BitmapSource?>> ReadClipboard { get; set; } = ExportService.ReadClipboardAsync;

    /// <summary>クリップボードへ画像を書く処理。テストで差し替える。</summary>
    internal Func<System.Windows.Media.Imaging.BitmapSource, Task> WriteClipboard { get; set; } = ExportService.CopyAsync;

    /// <summary>操作の結果をトーストと状態表示で知らせる。続けて呼ぶと、最初から表示し直す。</summary>
    private void Notify(string text, bool ok = true)
    {
        Status.Text = text;
        ToastText.Text = text;
        ToastIcon.Text = ok ? "\uE73E" : "\uE7BA";
        ToastIcon.Foreground = new SolidColorBrush(ok ? Color.FromRgb(0x6C, 0xDC, 0x8C) : Color.FromRgb(0xFF, 0xC8, 0x57));
        // 失敗の文は長いので、読めるように長く出す
        var end = TimeSpan.FromSeconds(ok ? 2 : 4.5);
        Toast.BeginAnimation(OpacityProperty, new DoubleAnimationUsingKeyFrames
        {
            KeyFrames =
            {
                new DiscreteDoubleKeyFrame(0, TimeSpan.Zero),
                new LinearDoubleKeyFrame(1, TimeSpan.FromMilliseconds(120)),
                new DiscreteDoubleKeyFrame(1, end),
                new LinearDoubleKeyFrame(0, end + TimeSpan.FromMilliseconds(300)),
            },
        });
        // 画面読み上げにも伝える
        System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(ToastText)?
            .RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged);
    }

    private async void Paste_Click(object sender, RoutedEventArgs e)
    {
        Editor.CommitText();
        Editor.Canvas.AbortGesture();
        if (_current is not { } s) return;
        try
        {
            var image = await ReadClipboard();
            if (s != _current || s.InGesture) return; // 待つ間に別の画像へ切り替えた
            if (image == null) { Notify("クリップボードに画像がありません。", false); return; }
            if (!CaptureDocument.IsValidOutputSize(image.PixelWidth, image.PixelHeight)) { Notify("画像が大きすぎるため貼り付けられません。", false); return; }
            s.AddImage(image, Editor.VisibleCenter());
            SelectTool(Tool.Select); // すぐに動かせるようにする
            Status.Text = "画像を貼り付けました。";
        }
        catch (System.Runtime.InteropServices.ExternalException) { Notify("貼り付けできませんでした。ほかのアプリがクリップボードを使用中です。", false); }
        catch (Exception ex) when (IsFileError(ex)) { Error($"画像を貼り付けられません。\n\n{ex.Message}"); }
    }

    private void ResetImage_Click(object sender, RoutedEventArgs e) => _current?.ResetImageSize();

    private async Task<bool> TryCopy(System.Windows.Media.Imaging.BitmapSource image)
    {
        try { await WriteClipboard(image); return true; }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            Notify("コピーできませんでした。ほかのアプリがクリップボードを使用中です。", false);
            return false;
        }
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        Editor.CommitText();
        if (_current is not { } s) return;
        var d = new SaveFileDialog
        {
            Title = "画像として保存",
            Filter = "PNG 画像 (*.png)|*.png|JPEG 画像 (*.jpg)|*.jpg",
            FileName = ExportService.SafeFileName(s.Entry.Title),
            AddExtension = true,
        };
        if (Directory.Exists(_settings.LastExportFolder)) d.InitialDirectory = _settings.LastExportFolder;
        if (d.ShowDialog(this) != true) return;
        if (string.Equals(Path.GetFullPath(d.FileName), Path.GetFullPath(s.Entry.OriginalPath), StringComparison.OrdinalIgnoreCase))
        {
            Error("元画像には上書きできません。別の場所か名前を選んでください。");
            return;
        }
        Try("保存できません", () =>
        {
            ExportService.SaveImage(RenderForOutput(s), d.FileName);
            _settings.LastExportFolder = Path.GetDirectoryName(d.FileName);
            SaveSettings();
            Notify($"「{Path.GetFileName(d.FileName)}」を保存しました{OutputNote}。");
            Status.Text = "保存しました: " + d.FileName;
        });
    }

    // ==== 編集操作 ====

    private void Undo_Click(object sender, RoutedEventArgs e) { Editor.CommitText(); _current?.Undo(); }
    private void Redo_Click(object sender, RoutedEventArgs e) { Editor.CommitText(); _current?.Redo(); }
    private void ToFront_Click(object sender, RoutedEventArgs e) => _current?.Reorder(true);
    private void ToBack_Click(object sender, RoutedEventArgs e) => _current?.Reorder(false);
    private void Duplicate_Click(object sender, RoutedEventArgs e) => _current?.DuplicateSelected();
    private void DeleteShape_Click(object sender, RoutedEventArgs e) => _current?.DeleteSelected();
    private void Uncrop_Click(object sender, RoutedEventArgs e) => _current?.Edit(() => _current.Doc.SetCrop(null));

    private void Resize_Click(object sender, RoutedEventArgs e)
    {
        Editor.CommitText();
        if (_current is not { } s) return;
        var d = new ResizeDialog(this, s.Doc);
        if (d.ShowDialog() == true) s.Edit(() => s.Doc.SetOutputSize(d.ResultWidth, d.ResultHeight));
    }

    private void Description_Changed(object sender, TextChangedEventArgs e)
    {
        DescriptionHint.Visibility = DescriptionBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_loading || _current is not { } s) return;
        s.Describe(DescriptionBox.Text);
        _autoSave.Stop();
        _autoSave.Start();
    }

    private void Gray_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _current is not { } s || GrayBox.SelectedIndex < 0) return;
        s.Edit(() => s.Doc.Gray = (GrayMode)GrayBox.SelectedIndex);
    }

    private void Tool_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || Editor == null) return;
        Editor.CommitText();
        Editor.Canvas.Tool = Enum.Parse<Tool>(((FrameworkElement)sender).Name["Tool".Length..]);
        UpdateProperties();
    }

    private void SelectTool(Tool t) => ((RadioButton)FindName("Tool" + t)).IsChecked = true;

    /// <summary>次に描く図形の初期値と、選択中の図形の両方に設定を反映する。</summary>
    private void ApplyStyle(Action<ShapeItem> change, string? mergeKey = null)
    {
        if (_loading) return;
        change(_settings.Style);
        if (_current is { Selected: { } } s) s.Edit(() => change(s.Selected!), mergeKey);
        UpdateProperties();
    }

    private void Redaction_Changed(object sender, SelectionChangedEventArgs e) => ApplyStyle(s => s.Redaction = (RedactionMode)Math.Max(0, RedactionBox.SelectedIndex));
    private void Strength_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) => ApplyStyle(s => s.Strength = (int)Math.Round(e.NewValue), "strength");
    private void Width_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) => ApplyStyle(s => s.StrokeWidth = Math.Round(e.NewValue), "width");
    private void FontSize_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) => ApplyStyle(s => s.FontSize = Math.Round(e.NewValue), "fontsize");
    private void Cursor_Changed(object sender, SelectionChangedEventArgs e) => ApplyStyle(s => s.Cursor = (CursorShape)Math.Max(0, CursorBox.SelectedIndex));
    private void CursorSize_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) => ApplyStyle(s => s.CursorSize = Math.Round(e.NewValue), "cursorsize");
    private void Font_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (FontBox.SelectedItem is string name) ApplyStyle(s => s.FontFamily = name);
    }

    // ==== 表示の更新 ====

    private void UpdateTitle() =>
        Title = (_current != null ? _current.Entry.Title + " - " : "") + (CurrentProject?.Name ?? "") + " - Screenshooter";

    private void UpdateEditorState()
    {
        bool open = _current != null;
        EditorArea.Visibility = open ? Visibility.Visible : Visibility.Hidden;
        EmptyView.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        DocActions.IsEnabled = open;
        UndoButton.IsEnabled = _current?.CanUndo == true;
        RedoButton.IsEnabled = _current?.CanRedo == true;
        UncropButton.IsEnabled = _current?.Doc.Crop != null;
        _loading = true;
        GrayBox.SelectedIndex = (int)(_current?.Doc.Gray ?? GrayMode.None);
        _loading = false;
        UpdateStatusBar();
    }

    private void UpdateStatusBar()
    {
        SizeText.Text = _current == null ? "" : $"{_current.Doc.FinalWidth} × {_current.Doc.FinalHeight} px";
        ZoomButton.Content = _current == null ? "" : $"{Editor.Canvas.Zoom * 100:0}%";
    }

    /// <summary>設定を変える対象。選択中の図形、なければ選択中のツールで描く図形の種類。</summary>
    private ShapeKind? CurrentKind() =>
        _current?.Selected?.Kind ?? Editor.Canvas.Tool switch
        {
            Tool.Rectangle => ShapeKind.Rectangle,
            Tool.Ellipse => ShapeKind.Ellipse,
            Tool.Arrow => ShapeKind.Arrow,
            Tool.Highlight => ShapeKind.Highlight,
            Tool.Text => ShapeKind.Text,
            Tool.Step => ShapeKind.Step,
            Tool.Cursor => ShapeKind.Cursor,
            Tool.Redaction => ShapeKind.Redaction,
            _ => null,
        };

    /// <summary>選択中の図形、なければ選択中のツールに合う設定だけを表示する。</summary>
    private void UpdateProperties()
    {
        var selected = _current?.Selected;
        var kind = CurrentKind();
        var v = selected ?? _settings.Style;

        static void Show(UIElement e, bool visible) => e.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        bool redaction = kind == ShapeKind.Redaction;
        Show(PropRedaction, redaction);
        Show(PropStrength, redaction && v.Redaction != RedactionMode.Fill);
        Show(PropStroke, kind is not (null or ShapeKind.Cursor or ShapeKind.Image) && (!redaction || v.Redaction == RedactionMode.Fill));
        Show(PropFill, kind is ShapeKind.Rectangle or ShapeKind.Ellipse or ShapeKind.Text);
        Show(PropWidth, kind is ShapeKind.Rectangle or ShapeKind.Ellipse or ShapeKind.Arrow);
        Show(PropFont, kind == ShapeKind.Text);
        Show(PropFontSize, kind is ShapeKind.Text or ShapeKind.Step);
        Show(PropCursor, kind == ShapeKind.Cursor);
        Show(PropImage, kind == ShapeKind.Image);
        Show(PropActions, selected != null);
        Show(PropHint, kind == null);
        PropHint.Text = Editor.Canvas.Tool == Tool.Crop ? "残したい範囲をドラッグしてください。" : "図形をクリックすると、色や太さを変更できます。";
        FillLabel.Text = kind == ShapeKind.Text ? "背景" : "塗り";

        _loading = true;
        RedactionBox.SelectedIndex = (int)v.Redaction;
        StrengthSlider.Value = v.Strength;
        StrengthText.Text = v.Strength.ToString();
        StrokeButton.SelectedColor = kind == ShapeKind.Highlight ? v.HighlightColor : v.Stroke;
        FillButton.SelectedColor = v.Fill;
        WidthSlider.Value = v.StrokeWidth;
        WidthText.Text = $"{v.StrokeWidth:0}";
        CursorBox.SelectedIndex = (int)v.Cursor;
        CursorSizeSlider.Value = v.CursorSize;
        CursorSizeText.Text = $"{v.CursorSize:0}";
        FontBox.SelectedItem = v.FontFamily;
        FontSizeSlider.Value = v.FontSize;
        FontSizeText.Text = $"{v.FontSize:0}";
        _loading = false;
    }

    private void ZoomIn_Click(object sender, RoutedEventArgs e) => Editor.SetZoom(Editor.Canvas.Zoom * 1.25);
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => Editor.SetZoom(Editor.Canvas.Zoom / 1.25);
    private void ZoomActual_Click(object sender, RoutedEventArgs e) => Editor.SetZoom(1);
    private void ZoomFit_Click(object sender, RoutedEventArgs e) => Editor.SetZoom(null);

    // ==== キー操作 ====

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (!e.Handled && PlaybackKey(e)) { e.Handled = true; return; }
        if (!e.Handled && e.Key == Key.F6 && Keyboard.Modifiers == ModifierKeys.None) { if (!e.IsRepeat) CompareWithNext(); e.Handled = true; return; }
        if (e.Handled || _current is not { } s || Keyboard.FocusedElement is TextBox) return;
        bool inList = Keyboard.FocusedElement is ListBoxItem or ComboBoxItem or MenuItem or ListBox;
        e.Handled = Keyboard.Modifiers switch
        {
            ModifierKeys.Control => ControlKey(e.Key, s),
            ModifierKeys.Control | ModifierKeys.Shift when e.Key == Key.Z => Do(() => s.Redo()),
            ModifierKeys.Control | ModifierKeys.Shift when e.Key == Key.D => Do(() => DuplicateImage(s.Entry)),
            ModifierKeys.None when !inList => PlainKey(e.Key, s, 1),
            ModifierKeys.Shift when !inList && e.Key is Key.Left or Key.Right or Key.Up or Key.Down => PlainKey(e.Key, s, 10),
            _ => false,
        };
    }

    private static bool Do(Action a) { a(); return true; }

    private bool ControlKey(Key key, EditorSession s)
    {
        switch (key)
        {
            case Key.Z: s.Undo(); return true;
            case Key.Y: s.Redo(); return true;
            case Key.C: Copy_Click(this, new RoutedEventArgs()); return true;
            case Key.V: Paste_Click(this, new RoutedEventArgs()); return true;
            case Key.S: Export_Click(this, new RoutedEventArgs()); return true;
            case Key.D: s.DuplicateSelected(); return true;
            case Key.W: if (RemoveTab(s, true)) SaveTabs(); return true;
            case Key.D0 or Key.NumPad0: Editor.SetZoom(null); return true;
            case Key.D1 or Key.NumPad1: Editor.SetZoom(1); return true;
            default: return false;
        }
    }

    private bool PlainKey(Key key, EditorSession s, double step)
    {
        switch (key)
        {
            case Key.V: SelectTool(Tool.Select); return true;
            case Key.R: SelectTool(Tool.Rectangle); return true;
            case Key.E: SelectTool(Tool.Ellipse); return true;
            case Key.A: SelectTool(Tool.Arrow); return true;
            case Key.H: SelectTool(Tool.Highlight); return true;
            case Key.T: SelectTool(Tool.Text); return true;
            case Key.N: SelectTool(Tool.Step); return true;
            case Key.P: SelectTool(Tool.Cursor); return true;
            case Key.M: SelectTool(Tool.Redaction); return true;
            case Key.C: SelectTool(Tool.Crop); return true;
            case Key.Delete or Key.Back: s.DeleteSelected(); return true;
            case Key.Escape:
                if (!Editor.Canvas.AbortGesture())
                {
                    if (s.Selected != null) s.Selected = null;
                    else SelectTool(Tool.Select);
                }
                return true;
            case Key.Left: return Nudge(s, -step, 0);
            case Key.Right: return Nudge(s, step, 0);
            case Key.Up: return Nudge(s, 0, -step);
            case Key.Down: return Nudge(s, 0, step);
            default: return false;
        }
    }

    private static bool Nudge(EditorSession s, double dx, double dy)
    {
        if (s.Selected is not { } shape) return false;
        s.Edit(() => shape.Offset(dx, dy), "nudge");
        return true;
    }

    // ==== 補助 ====

    private static bool IsFileError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or ArgumentException
            or NotSupportedException or OperationCanceledException or FileFormatException
            or System.Runtime.InteropServices.COMException;

    private void Try(string message, Action action)
    {
        try { action(); }
        catch (Exception ex) when (IsFileError(ex) || ex is Win32Exception) { Error($"{message}。\n\n{ex.Message}"); }
    }

    private void Error(string text)
    {
        if (IsVisible) MessageBox.Show(this, text, "Screenshooter", MessageBoxButton.OK, MessageBoxImage.Warning);
        else MessageBox.Show(text, "Screenshooter", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private bool Confirm(string text) =>
        MessageBox.Show(this, text, "Screenshooter", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) == MessageBoxResult.OK;

    private void OpenFolder(string path) =>
        Try("フォルダを開けません", () => Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { path } }));

    /// <summary>トレイメニュー用に、アイコンフォントの1文字を画像にする。</summary>
    private static System.Drawing.Bitmap TrayIcon(string glyph)
    {
        var bmp = new System.Drawing.Bitmap(32, 32);
        using var g = System.Drawing.Graphics.FromImage(bmp);
        using var font = new System.Drawing.Font("Segoe Fluent Icons", 24, System.Drawing.GraphicsUnit.Pixel);
        using var format = new System.Drawing.StringFormat { Alignment = System.Drawing.StringAlignment.Center, LineAlignment = System.Drawing.StringAlignment.Center };
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.DrawString(glyph, font, System.Drawing.Brushes.Black, new System.Drawing.RectangleF(0, 0, 32, 32), format);
        return bmp;
    }

    private static string DisplayFontName(FontFamily f) => f.Source;

    private static T? ItemUnder<T>(object source) where T : class
    {
        for (var d = source as DependencyObject; d != null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is ListBoxItem item) return item.DataContext as T;
        return null;
    }

    private static T? FindChild<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t || (t = FindChild<T>(c)!) != null) return t;
        }
        return null;
    }
}
