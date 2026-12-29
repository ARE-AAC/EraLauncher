using EraLauncher.Core.Bridge;
using Microsoft.Win32;

namespace EraLauncher.Host;

public partial class MainWindow
{
    private NativeDialogHooks CreateDialogs() => new()
    {
        PickFileAsync = (title, filter) => Dispatcher.InvokeAsync(() =>
        {
            var dlg = new OpenFileDialog { Title = title, Filter = filter };
            return dlg.ShowDialog(this) == true ? dlg.FileName : null;
        }).Task,
        PickFilesAsync = (title, filter) => Dispatcher.InvokeAsync(() =>
        {
            var dlg = new OpenFileDialog { Title = title, Filter = filter, Multiselect = true };
            return dlg.ShowDialog(this) == true ? dlg.FileNames : Array.Empty<string>();
        }).Task,
        PickFolderAsync = title => Dispatcher.InvokeAsync(() =>
        {
            var dlg = new OpenFolderDialog { Title = title };
            return dlg.ShowDialog(this) == true ? dlg.FolderName : null;
        }).Task,
        SaveFileAsync = (title, defaultName, filter) => Dispatcher.InvokeAsync(() =>
        {
            var dlg = new SaveFileDialog { Title = title, FileName = defaultName, Filter = filter };
            return dlg.ShowDialog(this) == true ? dlg.FileName : null;
        }).Task,
        WindowCommand = action =>
        {
            if (action.Equals("close", StringComparison.OrdinalIgnoreCase) ||
                action.Equals("force-close", StringComparison.OrdinalIgnoreCase))
            {
                _ = Dispatcher.BeginInvoke(() => HandleWindowCommand(action));
            }
            else
            {
                Dispatcher.Invoke(() => HandleWindowCommand(action));
            }
        },
        BrowserCommand = (action, url) => _ = Dispatcher.BeginInvoke(() => _browser?.HandleCommand(action, url))
    };
}
