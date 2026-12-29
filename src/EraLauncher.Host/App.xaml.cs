using System.IO;
using System.Threading;
using System.Windows;

namespace EraLauncher.Host;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "WPF releases the mutex in OnExit.")]
public partial class App : Application
{
    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _wake;
    private RegisteredWaitHandle? _listener;

    protected override void OnStartup(StartupEventArgs e)
    {
        // A release smoke test runs the normal main window from a fresh, isolated
        // extraction. Never share the production instance's accounts or registry.
        var mutexName = @"Local\EraLauncher_SingleInstance_Mutex_v1";
        if (e.Args is ["--smoke-test"])
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            if (dir.Parent == null || !Path.TrimEndingDirectorySeparator(Path.GetTempPath()).Equals(
                    dir.Parent.FullName, StringComparison.OrdinalIgnoreCase) ||
                !dir.Name.StartsWith("EraSmoke-", StringComparison.Ordinal) ||
                !Guid.TryParseExact(dir.Name[9..], "N", out _) || dir.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                Directory.Exists(Path.Combine(dir.FullName, "data")))
            {
                Shutdown(2);
                return;
            }
            mutexName = @"Local\EraLauncher_ReleaseSmoke_v1";
        }
        // Create the mailbox first, so a double click during XAML loading cannot lose the signal.
        _wake = new EventWaitHandle(false, EventResetMode.AutoReset, mutexName + "_Wake");
        var mutex = new Mutex(true, mutexName, out var createdNew);
        if (!createdNew)
        {
            mutex.Dispose();
            _wake.Set();
            Shutdown(0);
            return;
        }
        _singleInstanceMutex = mutex;
        _listener = ThreadPool.RegisterWaitForSingleObject(_wake, (_, _) =>
        {
            if (Dispatcher.HasShutdownStarted) return;
            _ = Dispatcher.BeginInvoke(() =>
            {
                if (MainWindow is EraLauncher.Host.MainWindow main && !main.IsClosed)
                    main.RestoreFromTray();
                else if (MainWindow is null || (MainWindow is EraLauncher.Host.MainWindow closedMain && closedMain.IsClosed))
                    Shutdown(0);
            });
        }, null, Timeout.Infinite, false);

        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show($"发生未预期错误：{args.Exception.Message}", "浮星启动器", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _listener?.Unregister(null); } catch { }
        try { _wake?.Dispose(); } catch { }
        try { _singleInstanceMutex?.ReleaseMutex(); } catch { }
        try { _singleInstanceMutex?.Dispose(); } catch { }
        _singleInstanceMutex = null;
        base.OnExit(e);
        // Guarantee no stray WebView2/COM helper window or thread can keep a zombie process holding the mutex.
        Environment.Exit(e.ApplicationExitCode);
    }
}
