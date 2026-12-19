using System.IO;
using Microsoft.Web.WebView2.Core;

namespace Tune.ExtendView.WebHosting
{
    /// <summary>Creates one shared WebView2 environment backed by Tune's per-user data directory.</summary>
    public sealed class WebView2EnvironmentProvider
    {
        private Task<CoreWebView2Environment>? _environment;

        /// <summary>Gets the directory used for browser profile, cache, and local storage.</summary>
        public string UserDataFolder => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Tune",
            "WebView2");

        /// <summary>Returns the WebView2 runtime version or throws when the runtime is missing.</summary>
        public string GetRuntimeVersion()
        {
            try
            {
                string version = CoreWebView2Environment.GetAvailableBrowserVersionString();
                if (string.IsNullOrWhiteSpace(version))
                    throw new InvalidOperationException("Microsoft Edge WebView2 Runtime was not found. Install the Evergreen Runtime to use web plugins.");

                return version;
            }
            catch (WebView2RuntimeNotFoundException ex)
            {
                throw new InvalidOperationException(
                    "Microsoft Edge WebView2 Runtime was not found. Install the Evergreen Runtime to use web plugins.", ex);
            }
        }

        /// <summary>Lazily creates the shared environment on the calling interface thread.</summary>
        public Task<CoreWebView2Environment> GetAsync()
        {
            _environment ??= CreateAsync();
            return _environment;
        }

        private async Task<CoreWebView2Environment> CreateAsync()
        {
            GetRuntimeVersion();
            Directory.CreateDirectory(UserDataFolder);
            return await CoreWebView2Environment.CreateAsync(
                browserExecutableFolder: null,
                userDataFolder: UserDataFolder,
                options: null);
        }
    }
}
