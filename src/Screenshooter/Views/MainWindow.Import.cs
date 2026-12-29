using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Threading;
using Screenshooter.Agent;
using Screenshooter.Models;
using Screenshooter.Services;

namespace Screenshooter.Views;

/// <summary>エクスプローラーの「プログラムから開く」や「送る」、ドロップで渡された画像ファイルを、選択中のプロジェクトに追加する。</summary>
public partial class MainWindow
{
    private readonly Queue<string> _incoming = new();
    private readonly DispatcherTimer _incomingTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private AgentPipe? _filePipe;

    /// <summary>後から起動されたアプリが受け取ったファイルを、こちらで引き受ける。</summary>
    internal void ListenForFiles()
    {
        _filePipe = new AgentPipe((_, args) => Dispatcher.InvokeAsync(() =>
        {
            ReceiveFiles([.. args["files"]!.AsArray().Select(x => (string)x!)]);
            return new JsonObject { ["ok"] = true };
        }).Task, AgentPipe.FilesName);
    }

    /// <summary>ファイルを名前順に追加する。撮影中や、ほかの画面を開いている間は、終わるまで待つ。</summary>
    internal void ReceiveFiles(IReadOnlyList<string> files)
    {
        if (files.Count == 0) return;
        // 「プログラムから開く」では、選んだ数だけアプリが起動して1つずつ届く。少し待って、まとめて並べる
        var all = ImageImport.InNameOrder([.. _incoming, .. files]);
        _incoming.Clear();
        foreach (var f in all) _incoming.Enqueue(f);
        if (!_capturing) ShowToFront();
        _incomingTimer.Stop(); // 続けて届いたら、待ち直す
        _incomingTimer.Start();
    }

    // ---- ドラッグ＆ドロップ ----

    private static string[]? DroppedFiles(DragEventArgs e) =>
        e.AllowedEffects.HasFlag(DragDropEffects.Copy) && e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files ? files : null;

    /// <summary>ファイルのときだけ引き受ける。入力欄への文字のドラッグなどは、そのまま通す。</summary>
    private void Files_DragOver(object sender, DragEventArgs e)
    {
        if (DroppedFiles(e) == null) return;
        e.Handled = true;
        e.Effects = OwnedWindows.Count > 0 ? DragDropEffects.None : DragDropEffects.Copy;
        if (e.Effects == DragDropEffects.None) return;
        DropText.Text = $"ここにドロップして「{CurrentProject?.Name}」に追加";
        DropHint.Visibility = Visibility.Visible;
    }

    private void Files_DragLeave(object sender, DragEventArgs e) => DropHint.Visibility = Visibility.Collapsed;

    private void Files_Drop(object sender, DragEventArgs e)
    {
        DropHint.Visibility = Visibility.Collapsed;
        if (DroppedFiles(e) is not { } files) return;
        e.Handled = true;
        if (OwnedWindows.Count == 0) ReceiveFiles(files);
    }

    private async void AddIncoming(object? sender, EventArgs e)
    {
        if (_capturing || OwnedWindows.Count > 0 || CurrentProject is not { } project) return;
        _incomingTimer.Stop();
        StopPlayback();
        Editor.CommitText();
        Editor.Canvas.AbortGesture();

        // 途中でプロジェクトや保存先を変えられないよう、終わるまで操作を止める
        _capturing = true;
        var content = (UIElement)Content;
        content.IsEnabled = false;
        var added = new List<CaptureEntry>();
        var failed = new List<(string Name, string Reason)>();
        try
        {
            int total = _incoming.Count;
            while (!_exiting && _incoming.TryDequeue(out var file))
            {
                var name = Path.GetFileName(file);
                Status.Text = $"画像を追加しています… {added.Count + failed.Count + 1} / {Math.Max(total, added.Count + failed.Count + 1)}";
                try
                {
                    var entry = await Task.Run(() => _store.CreateCapture(project, ImageImport.Read(file), Path.GetFileNameWithoutExtension(file)));
                    AddEntry(entry);
                    var s = NewSession(entry);
                    _ = s.BaseImage; // 読み込んでから保存すると、サムネイルも作られる
                    s.Save();
                    s.ReleaseImage();
                    _sessions[project].Add(s);
                    added.Add(entry);
                }
                catch (Exception ex) when (IsFileError(ex)) { failed.Add((name, ex is InvalidDataException ? ex.Message : "ファイルを開けないか、保存できません。")); }
            }
        }
        finally
        {
            content.IsEnabled = true;
            _capturing = false;
        }
        if (_exiting) return;
        if (added.Count > 0) OpenEntry(added[0]);
        var done = added.Count > 0 ? $"「{project.Name}」に{added.Count}枚を追加しました。" : "";
        if (failed.Count == 0) Notify(done);
        else Notify($"{done}「{failed[0].Name}」{(failed.Count > 1 ? $"など{failed.Count}個" : "")}は追加できませんでした。{failed[0].Reason}", false);
        if (_incoming.Count > 0) _incomingTimer.Start();
    }
}
