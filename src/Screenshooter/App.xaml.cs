using System.Windows;
using Screenshooter.Agent;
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

        // 二重起動したら、起動済みの画面を表示して終わる
        var id = AppSettings.InstanceId;
        _mutex = new Mutex(true, $"Screenshooter-{id}", out bool first);
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, $"Screenshooter-Show-{id}");
        if (!first)
        {
            _showSignal.Set();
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

        ThreadPool.RegisterWaitForSingleObject(_showSignal, (_, _) => Dispatcher.BeginInvoke(() => _main.ShowToFront()), null, -1, false);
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
