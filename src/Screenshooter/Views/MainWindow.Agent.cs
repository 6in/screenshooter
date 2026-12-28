using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using Screenshooter.Agent;
using Screenshooter.Editing;
using Screenshooter.Models;
using Screenshooter.Services;

namespace Screenshooter.Views;

/// <summary>AI エージェントからの操作の受け口。</summary>
public partial class MainWindow : IAgentHost
{
    private AgentPipe? _agentPipe;

    /// <summary>設定に合わせて、AI からの接続を受け付けるか止める。</summary>
    internal void UpdateAgentPipe()
    {
        if (!_settings.AllowAgents) StopAgentPipe();
        else _agentPipe ??= new AgentPipe((tool, args) => Dispatcher.InvokeAsync(() => CallAgentTool(tool, args)).Task);
    }

    private void StopAgentPipe()
    {
        _agentPipe?.Dispose();
        _agentPipe = null;
    }

    internal JsonObject CallAgentTool(string tool, JsonObject args) =>
        _settings.AllowAgents ? new AgentTools(this).Call(tool, args) : AgentTools.Failure("設定で、AI からの操作が許可されていません。");

    private void ProjectMenu_Opened(object sender, RoutedEventArgs e) => AgentMenu.IsChecked = CurrentProject?.OpenToAi == true;

    private void AgentProject_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentProject is not { } p) return;
        bool open = !p.OpenToAi;
        if (open && !Confirm($"プロジェクト「{p.Name}」を AI に公開しますか？\n\n接続した AI が、このプロジェクトの画像と説明を見て、説明や図形を書き込めるようになります。"
                + "画像と説明は、お使いの AI サービスへ送られます。これから追加する画像も対象です。\n\nモザイクなどで隠した部分は、隠した後の画像だけが渡ります。")) return;
        p.OpenToAi = open;
        SaveTabs();
        Notify(!open ? $"「{p.Name}」の AI への公開をやめました。"
            : _settings.AllowAgents ? $"「{p.Name}」を AI に公開しました。"
            : "公開しました。使うには、設定で AI からの操作も許可してください。");
    }

    // ---- IAgentHost ----

    IEnumerable<Project> IAgentHost.AgentProjects => _projects.Where(p => p.OpenToAi);

    List<CaptureEntry> IAgentHost.AgentEntries(Project project) =>
        ProjectStore.InOrder(project, project == CurrentProject ? _entries : LoadEntries(project));

    ShapeItem IAgentHost.AgentStyle => _settings.Style;

    (string Inbox, string Root)? IAgentHost.AgentFolders => _settings.AllowAgentImages ? (_settings.AgentInbox, _store.Root) : null;

    CaptureEntry IAgentHost.AgentAdd(Project project, System.Windows.Media.Imaging.BitmapSource image, string title, string? description)
    {
        var entry = _store.CreateCapture(project, image, title, description);
        if (project == CurrentProject) AddEntry(entry, scroll: false);
        var s = NewSession(entry);
        _ = s.BaseImage; // 読み込んでから保存すると、サムネイルも作られる
        s.Save();
        return entry;
    }

    EditorSession IAgentHost.AgentOpen(CaptureEntry entry, bool write)
    {
        if (FindSession(entry) is { } open) return open;
        var s = NewSession(entry);
        _ = s.BaseImage; // 読めない画像なら、タブに加える前に失敗させる
        if (!write) return s;
        var tabs = TabsOf(entry.Project, () => LoadEntries(entry.Project));
        if (FindSession(entry) is { } restored) return restored; // 前回開いていたタブとして復元された
        tabs.Add(s);
        // 利用者が見ている画像は切り替えない。何も開いていなければ表示する
        if (Tabs.ItemsSource == tabs && Tabs.SelectedItem == null) Tabs.SelectedItem = s;
        SaveTabs();
        return s;
    }

    bool IAgentHost.IsTypingDescription(EditorSession session) => session == _current && DescriptionBox.IsKeyboardFocusWithin;

    void IAgentHost.AgentWriteText(EditorSession s, string? title, string? description)
    {
        if (title != null) s.Rename(title);
        if (description != null) s.Describe(description);
        if (s == _current && description != null) ShowDescription();
        UpdateTitle();
        _autoSave.Stop();
        _autoSave.Start();
    }

    void IAgentHost.AgentNotify(string text, bool changed)
    {
        if (changed) Notify(text);
        else Status.Text = text;
    }
}
