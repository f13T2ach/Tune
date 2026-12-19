using Microsoft.Win32;

namespace Tune.Services.FileDialog
{
    public class FileDialogService : IFileDialogService
    {
        public string? OpenMusicFile()
        {
            var dialog = new OpenFileDialog
            {
                Filter =
                    "Music File|*.mp3;*.wav;*.flac;*.m4a|All Files|*.*"
            };

            return dialog.ShowDialog() == true
                ? dialog.FileName
                : null;
        }

        public string? OpenPluginPackage()
        {
            var dialog = new OpenFileDialog
            {
                Title = "Install ExtendView plugin",
                Filter = "Tune native plugin (*.tuneplugin)|*.tuneplugin",
                CheckFileExists = true,
                Multiselect = false
            };

            return dialog.ShowDialog() == true
                ? dialog.FileName
                : null;
        }

        public string? OpenWebPluginPackage()
        {
            var dialog = new OpenFileDialog
            {
                Title = "Import WebView plugin (.zip)",
                Filter = "Tune WebView plugin (*.zip)|*.zip",
                CheckFileExists = true,
                Multiselect = false
            };

            return dialog.ShowDialog() == true
                ? dialog.FileName
                : null;
        }
    }
}
