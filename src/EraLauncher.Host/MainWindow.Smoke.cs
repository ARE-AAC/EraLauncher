using System.IO;
using Microsoft.Web.WebView2.Core;

namespace EraLauncher.Host;

public partial class MainWindow
{
    // App.OnStartup accepts this mode only inside a fresh isolated smoke extraction.
    private async void CheckSmokeUi(object? sender, CoreWebView2NavigationCompletedEventArgs args)
    {
        if (!args.IsSuccess || WebView.Source?.AbsoluteUri != "https://app.era.local/index.html") return;
        try
        {
            var ready = await WebView.ExecuteScriptAsync(
                "Boolean(document.querySelector('#app[data-v-app] main > *') && window.chrome?.webview)");
            if (ready == "true")
                File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "smoke.ready"), "Vue mounted");
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            // An absent marker makes the smoke script fail even when an error dialog owns a valid HWND.
        }
    }
}
