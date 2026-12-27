using System.Security.Cryptography;
using System.Text;
using System.Windows;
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

        // 二重起動したら、起動済みの画面を表示して終わる
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(AppSettings.SettingsFolder.ToLowerInvariant())))[..16];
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
        if (!e.Args.Contains("--tray")) _main.Show();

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
