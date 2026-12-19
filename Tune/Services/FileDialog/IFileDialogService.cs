namespace Tune.Services.FileDialog
{
    public interface IFileDialogService
    {
        string? OpenMusicFile();

        /// <summary>Opens the picker for an ExtendView plugin package.</summary>
        string? OpenPluginPackage();

        /// <summary>Opens the dedicated picker for a packaged WebView2 plugin.</summary>
        string? OpenWebPluginPackage();
    }
}
