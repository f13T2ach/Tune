using System.IO;
using Microsoft.Web.WebView2.Core;

namespace Tune.ExtendView.WebHosting
{
    /// <summary>
    /// Creates one shared WebView2 environment for this Tune process. Each process owns a separate
    /// browser profile because Chromium locks a user-data folder for its lifetime: sharing one
    /// folder between Tune instances, or reusing a folder held by a lingering browser process,
    /// makes CoreWebView2 startup fail with ERROR_BUSY (0x800700AA).
    /// </summary>
    public sealed class WebView2EnvironmentProvider : IDisposable
    {
        private const string SessionPrefix = "Tune-WebView2-";
        private const int StartupAttempts = 3;
        private readonly object _gate = new();
        private Task<CoreWebView2Environment>? _environment;
        private string _sessionFolderName = CreateSessionFolderName();

        public WebView2EnvironmentProvider()
        {
            // Use the system temporary directory itself. Do not add an intermediate folder that an
            // earlier tool or elevated process might own with an ACL the debuggee cannot inherit.
            RootDataFolder = SelectWritableTempRoot();
            CleanupAbandonedSessions();
        }

        /// <summary>Gets the existing system temporary directory that contains session profiles.</summary>
        public string RootDataFolder { get; }

        /// <summary>Gets why non-default roots were rejected, for display when every root is denied.</summary>
        public string RootSelectionDiagnostics { get; private set; } = string.Empty;

        /// <summary>Gets the isolated profile directory owned by this Tune process.</summary>
        public string UserDataFolder => Path.Combine(RootDataFolder, _sessionFolderName);

        /// <summary>Gets the existing per-user directory used for developer diagnostics.</summary>
        public string DiagnosticsDirectory => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Tune",
            "DeveloperTools");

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

        /// <summary>Lazily creates the process-wide environment, retrying with a new isolated profile after a failed start.</summary>
        public Task<CoreWebView2Environment> GetAsync()
        {
            lock (_gate)
            {
                if (_environment == null || _environment.IsFaulted || _environment.IsCanceled)
                {
                    _sessionFolderName = CreateSessionFolderName();
                    _environment = CreateAsync();
                }

                return _environment;
            }
        }

        private string SelectWritableTempRoot()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string localTemp = string.IsNullOrWhiteSpace(localAppData) ? string.Empty : Path.Combine(localAppData, "Temp");
            string[] candidates = new[] { localTemp, Path.GetTempPath(), AppContext.BaseDirectory }
                .Where(path => !string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var failures = new List<string>();

            foreach (string candidate in candidates)
            {
                try
                {
                    string probe = Path.Combine(candidate, $"{SessionPrefix}probe-{Environment.ProcessId}-{Guid.NewGuid():N}");
                    Directory.CreateDirectory(probe);
                    File.WriteAllText(Path.Combine(probe, "write.tmp"), string.Empty);
                    Directory.Delete(probe, recursive: true);
                    return candidate;
                }
                catch (Exception ex)
                {
                    failures.Add($"{candidate}: {ex.GetType().Name} 0x{ex.HResult:X8} {ex.Message}");
                }
            }

            RootSelectionDiagnostics = string.Join(Environment.NewLine, failures);
            // Startup reports the original directory error with its stage and HRESULT.
            return candidates.Length > 0 ? candidates[0] : Path.GetTempPath();
        }

        private async Task<CoreWebView2Environment> CreateAsync()
        {
            GetRuntimeVersion();
            Exception? lastFailure = null;

            for (int attempt = 1; attempt <= StartupAttempts; attempt++)
            {
                string folder = UserDataFolder;
                try
                {
                    Directory.CreateDirectory(folder);
                    return await CoreWebView2Environment.CreateAsync(
                        browserExecutableFolder: null,
                        userDataFolder: folder,
                        options: null);
                }
                catch (Exception ex)
                {
                    lastFailure = ex;
                    LogFailure("create-environment", folder, attempt, ex);
                    _sessionFolderName = CreateSessionFolderName();
                    await Task.Delay(150 * attempt);
                }
            }

            throw new InvalidOperationException(
                $"WebView2 could not create an isolated browser profile after {StartupAttempts} attempts.", lastFailure);
        }

        private static string CreateSessionFolderName() =>
            $"{SessionPrefix}{Environment.ProcessId}-{Guid.NewGuid():N}";

        /// <summary>Removes old per-process profiles whose Tune process no longer exists.</summary>
        private void CleanupAbandonedSessions()
        {
            try
            {
                System.Diagnostics.Process[] processes = System.Diagnostics.Process.GetProcessesByName("Tune");
                int[] running;
                try
                {
                    running = processes.Select(process => process.Id).ToArray();
                }
                finally
                {
                    foreach (System.Diagnostics.Process process in processes)
                        process.Dispose();
                }

                foreach (string directory in Directory.EnumerateDirectories(RootDataFolder, SessionPrefix + "*"))
                {
                    string name = Path.GetFileName(directory);
                    int start = SessionPrefix.Length;
                    int separator = name.IndexOf('-', start);
                    if (separator <= start ||
                        !int.TryParse(name.AsSpan(start, separator - start), out int ownerProcessId) ||
                        ownerProcessId == Environment.ProcessId ||
                        running.Contains(ownerProcessId))
                    {
                        continue;
                    }

                    try
                    {
                        Directory.Delete(directory, recursive: true);
                    }
                    catch
                    {
                        // A helper from the abandoned process may still be flushing its files.
                    }
                }
            }
            catch
            {
                // Optional housekeeping must not prevent creation of a fresh session profile.
            }
        }

        /// <summary>Records the failing startup stage and profile without ever exposing it in plugin content.</summary>
        internal void LogFailure(string stage, string profile, int attempt, Exception ex)
        {
            string line = $"[{DateTimeOffset.Now:O}] stage={stage} attempt={attempt} profile={profile} hresult=0x{ex.HResult:X8}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}";
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string[] directories = new[]
            {
                DiagnosticsDirectory,
                Path.Combine(localAppData, "Tune", "ExtendViewPlugins"),
                AppContext.BaseDirectory
            };

            foreach (string directory in directories.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    File.AppendAllText(Path.Combine(directory, "webview2.log"), line);
                    return;
                }
                catch
                {
                    // Try another existing, user-owned directory; never hide the original failure.
                }
            }
        }

        /// <summary>Best-effort removal of this process's profile after its browser controls are disposed.</summary>
        public void Dispose()
        {
            try
            {
                if (Directory.Exists(UserDataFolder))
                    Directory.Delete(UserDataFolder, recursive: true);
            }
            catch
            {
                // A browser helper can still be flushing when Tune exits; an unused session folder is harmless.
            }
        }
    }
}
