using System.IO;
using System.Threading;
using System.Windows;

namespace EraLauncher.Host;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "WPF releases the mutex in OnExit.")]
public partial class App : Application
{
    private Mutex? _singleInstanceMutex;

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
        _singleInstanceMutex = new Mutex(true, mutexName, out var createdNew);
        if (!createdNew)
        {
            MessageBox.Show("纪元启动器（Era Launcher）已在运行中。", "Era Launcher", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown(0);
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show($"发生未预期错误：{args.Exception.Message}", "Era Launcher", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            _singleInstanceMutex?.ReleaseMutex();
            _singleInstanceMutex?.Dispose();
        }
        catch { }
        base.OnExit(e);
    }
}
