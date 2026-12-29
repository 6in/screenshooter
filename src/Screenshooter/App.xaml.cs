using System.Text.Json.Nodes;
using System.Windows;
using Screenshooter.Agent;
using Screenshooter.Capture;
using Screenshooter.Models;
using Screenshooter.Views;

namespace Screenshooter;

public partial class App : Application
{
    private Mutex? _mutex;
    private Mutex? _runningMark;
    private EventWaitHandle? _showSignal;
    private MainWindow? _main;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // AI エージェントから起動されたとき: 画面は出さず、起動中のアプリへの中継だけをする
        if (e.Args.Contains("--mcp"))
        {
            Task.Run(AgentPipe.RunBridgeAsync).Wait();
            Shutdown();
            return;
        }

        // エクスプローラーの「送る」では、選んだファイルの場所が渡される
        string[] files = [.. e.Args.Where(a => !a.StartsWith("--")).Select(Path.GetFullPath)];

        // 二重起動したら、起動済みの画面を表示するか、ファイルを渡して終わる
        var id = AppSettings.InstanceId;
        _mutex = new Mutex(true, $"Screenshooter-{id}", out bool first);
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, $"Screenshooter-Show-{id}");
        if (!first)
        {
            NativeMethods.AllowSetForegroundWindow(-1); // 起動済みの画面が前に出られるようにする
            if (files.Length == 0) _showSignal.Set();
            else if (!SendFiles(files)) MessageBox.Show("起動中の Screenshooter に画像を渡せませんでした。もう一度試してください。", "Screenshooter", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown();
            return;
        }

        // セットアップが起動中かどうかを調べるための目印（installer/Screenshooter.iss の AppMutex）
        _runningMark = new Mutex(false, "Screenshooter-Running");

        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
            MessageBox.Show("予期しないエラーが発生しました。\n\n" + args.Exception.Message, "Screenshooter", MessageBoxButton.OK, MessageBoxImage.Error);
        };

        _main = new MainWindow(AppSettings.Load());
        MainWindow = _main;
        _main.ResumeIntervalWhenShown();
        if (!e.Args.Contains("--tray")) _main.Show();
        _main.UpdateAgentPipe();
        _main.ListenForFiles();
        _main.ReceiveFiles(files);

        ThreadPool.RegisterWaitForSingleObject(_showSignal, (_, _) => Dispatcher.BeginInvoke(() => _main.ShowToFront()), null, -1, false);
    }

    /// <summary>起動した直後のアプリはまだ受け取れないことがあるので、長めに待つ。</summary>
    private static bool SendFiles(string[] files)
    {
        var args = new JsonObject { ["files"] = new JsonArray([.. files.Select(f => (JsonNode)f)]) };
        return Task.Run(() => AgentPipe.SendAsync("add", args, AgentPipe.FilesName, 15000)).Result["ok"] != null;
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        _main?.SaveAll();
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _main?.DisposeServices();
        base.OnExit(e);
    }
}
