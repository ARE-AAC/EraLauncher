namespace EraLauncher.Core.Bridge;

public sealed record NativeDialogHooks
{
    public Func<string, string, Task<string?>>? PickFileAsync { get; init; }
    public Func<string, string, Task<string[]>>? PickFilesAsync { get; init; }
    public Func<string, Task<string?>>? PickFolderAsync { get; init; }
    public Func<string, string, string, Task<string?>>? SaveFileAsync { get; init; }
    public Action<string>? WindowCommand { get; init; }
    public Action<string, string?>? BrowserCommand { get; init; }
}
