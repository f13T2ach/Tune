using System.Collections.ObjectModel;
using System.IO;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;
using Tune.ExtendView.Contracts;

namespace Tune.ExtendView.Hosting
{
    /// <summary>
    /// Owns the installed ExtendView packages. Packages are discovered from disk, activated into
    /// collectible load contexts, and can be installed or uninstalled while the application runs.
    /// No plugin type is referenced or registered by the host code.
    /// </summary>
    public sealed class ExtendViewPluginManager : ObservableObject, IDisposable
    {
        /// <summary>The file name suffix accepted by the install dialog.</summary>
        public const string PackageExtension = ".tuneplugin";

        /// <summary>WebView plugins are plain zip archives, not binary native plugin packages.</summary>
        public const string WebPackageExtension = ".zip";

        private const int MaxPackageEntries = 1024;
        private const long MaxPackageFileBytes = 64L * 1024 * 1024;
        private const long MaxEntryBytes = 64L * 1024 * 1024;
        private const long MaxExpandedBytes = 128L * 1024 * 1024;
        private const string MarkerFileName = ".initialized";
        private const string DisabledMarkerFileName = ".disabled";

        private readonly string _storeDirectory;
        private readonly string _bundledDirectory;
        private readonly IExtendViewContext _context;
        private readonly IWebViewPluginRenderer? _webRenderer;
        private readonly List<PluginSlot> _slots = new();
        private readonly List<string> _startupErrors = new();
        private bool _isDisposed;

        public ExtendViewPluginManager(
            string storeDirectory,
            string bundledDirectory,
            IExtendViewContext context,
            IWebViewPluginRenderer? webRenderer = null)
        {
            if (string.IsNullOrWhiteSpace(storeDirectory))
                throw new ArgumentException("A plugin store directory is required.", nameof(storeDirectory));

            _storeDirectory = Path.GetFullPath(storeDirectory);
            _bundledDirectory = string.IsNullOrWhiteSpace(bundledDirectory)
                ? string.Empty
                : Path.GetFullPath(bundledDirectory);
            _context = context ?? throw new ArgumentNullException(nameof(context));
            _webRenderer = webRenderer;

            Directory.CreateDirectory(_storeDirectory);
            CleanupTransientDirectories();

            string marker = Path.Combine(_storeDirectory, MarkerFileName);

            if (!File.Exists(marker))
            {
                SeedBundledPackages();
                File.WriteAllText(marker, ExtendViewManifest.CurrentApiVersion.ToString());
            }

            // Successful seed installs are already in memory; this also recovers packages left
            // behind if an earlier first run stopped partway through seeding.
            LoadInstalledPackages();

            RebuildPublishedList();
        }

        /// <summary>Gets the writable directory that holds installed packages.</summary>
        public string StoreDirectory => _storeDirectory;

        /// <summary>Gets the plugins found in the store, including packages that failed to activate.</summary>
        public ObservableCollection<ExtendViewPluginInfo> InstalledPlugins { get; } = new();

        /// <summary>Gets the errors from seeding bundled packages during this run.</summary>
        public IReadOnlyList<string> StartupErrors => _startupErrors;

        /// <summary>Gets the currently active pages in their deterministic display order.</summary>
        public IReadOnlyList<ExtendViewRuntimePage> ActivePages => _slots
            .Where(slot => slot.Loaded != null)
            .OrderBy(slot => slot.Loaded!.Manifest.Order)
            .ThenBy(slot => slot.Loaded!.Manifest.Id, StringComparer.Ordinal)
            .Select(slot => new ExtendViewRuntimePage(
                    slot.Loaded!.Manifest.Id,
                    slot.Loaded.Page.Title,
                    slot.Loaded.Manifest.Order,
                    slot.Loaded.Page.View)
                {
                    ApplicationPages = slot.Loaded.Page.ApplicationPages
                })
            .ToArray();

        /// <summary>Raised on the interface thread after installed pages change.</summary>
        public event EventHandler? PagesChanged;

        /// <summary>Gets the per-user store used by the application.</summary>
        public static string GetDefaultStoreDirectory() => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Tune",
            "ExtendViewPlugins");

        /// <summary>Gets the packages shipped next to the application that seed a brand-new store.</summary>
        public static string GetDefaultBundledDirectory() =>
            Path.Combine(AppContext.BaseDirectory, "BundledPlugins");

        /// <summary>Validates, activates, and installs a .tuneplugin archive into the store.</summary>
        public ExtendViewPluginOperationResult InstallPackage(string packagePath)
            => InstallPackage(packagePath, expectedKind: null);

        /// <summary>Installs and activates a native managed plugin archive.</summary>
        public ExtendViewPluginOperationResult InstallNativePackage(string packagePath) =>
            InstallPackage(packagePath, ExtendViewPluginKind.Native);

        /// <summary>Installs and activates a packaged WebView2 plugin archive.</summary>
        public ExtendViewPluginOperationResult InstallWebPackage(string packagePath) =>
            InstallPackage(packagePath, ExtendViewPluginKind.WebView2);

        private ExtendViewPluginOperationResult InstallPackage(string packagePath, ExtendViewPluginKind? expectedKind)
        {
            if (_isDisposed)
                return ExtendViewPluginOperationResult.Failure("The plugin manager has been disposed.");

            ExtendViewPluginOperationResult result = InstallCore(packagePath, expectedKind, out PluginSlot? slot);
            if (!result.Succeeded)
                return result;

            RebuildPublishedList();
            PagesChanged?.Invoke(this, EventArgs.Empty);
            return result;
        }

        /// <summary>Removes a plugin from the live panel, unloads its context, and deletes its package.</summary>
        public ExtendViewPluginOperationResult UninstallPackage(string pluginId)
        {
            if (_isDisposed)
                return ExtendViewPluginOperationResult.Failure("The plugin manager has been disposed.");
            if (string.IsNullOrWhiteSpace(pluginId))
                return ExtendViewPluginOperationResult.Failure("No plugin was selected.");

            PluginSlot? slot = _slots.FirstOrDefault(candidate =>
                string.Equals(candidate.Info.Id, pluginId, StringComparison.Ordinal));

            if (slot == null)
                return ExtendViewPluginOperationResult.Failure($"Plugin '{pluginId}' is not installed.");

            ILoadedExtendViewPlugin? loaded = slot.Loaded;
            string displayName = slot.Info.Name;
            string folderName = slot.FolderName;

            slot.Loaded = null;
            _slots.Remove(slot);

            RebuildPublishedList();
            PagesChanged?.Invoke(this, EventArgs.Empty);

            if (loaded != null)
                ReleaseLoadedPlugin(loaded);

            string directory = Path.Combine(_storeDirectory, folderName);
            string? deletionError = RemovePackageDirectory(directory, folderName);

            return deletionError == null
                ? ExtendViewPluginOperationResult.Success($"Uninstalled {displayName}.", pluginId)
                : ExtendViewPluginOperationResult.Failure(
                    $"{displayName} was removed from the panel, but its files could not be deleted: {deletionError}");
        }

        /// <summary>Unloads every active plugin; installed files stay in the store for the next run.</summary>
        public void Dispose()
        {
            if (_isDisposed)
                return;

            _isDisposed = true;

            ILoadedExtendViewPlugin[] loaded = _slots
                .Where(slot => slot.Loaded != null)
                .Select(slot => slot.Loaded!)
                .ToArray();

            foreach (PluginSlot slot in _slots)
                slot.Loaded = null;

            _slots.Clear();
            InstalledPlugins.Clear();

            foreach (ILoadedExtendViewPlugin plugin in loaded)
                ReleaseLoadedPlugin(plugin);
        }

        /// <summary>Reactivates an installed package and removes its persisted disabled marker.</summary>
        public ExtendViewPluginOperationResult EnablePackage(string pluginId)
        {
            if (_isDisposed)
                return ExtendViewPluginOperationResult.Failure("The plugin manager has been disposed.");

            PluginSlot? slot = FindSlot(pluginId);
            if (slot == null)
                return ExtendViewPluginOperationResult.Failure($"Plugin '{pluginId}' is not installed.");
            if (slot.Loaded != null)
                return ExtendViewPluginOperationResult.Success($"{slot.Info.Name} is already enabled.", pluginId);
            if (slot.Manifest == null)
                return ExtendViewPluginOperationResult.Failure("The package manifest cannot be read; reinstall the package.");

            string disabledMarker = Path.Combine(slot.Directory, DisabledMarkerFileName);
            bool wasDisabled = File.Exists(disabledMarker);
            ILoadedExtendViewPlugin? loaded = null;

            try
            {
                loaded = CreateLoadedPlugin(slot.Directory, slot.Manifest);
                if (wasDisabled)
                    File.Delete(disabledMarker);

                slot.Loaded = loaded;
                loaded = null;
                slot.Info = CreateLoadedInfo(slot.Manifest, slot.Loaded.Page);
                RebuildPublishedList();
                PagesChanged?.Invoke(this, EventArgs.Empty);
                return ExtendViewPluginOperationResult.Success($"Enabled {slot.Manifest.Name}.", pluginId);
            }
            catch (Exception ex)
            {
                try
                {
                    loaded?.Dispose();
                }
                catch
                {
                    // Keep the load error as the useful diagnostic.
                }

                slot.Loaded = null;
                slot.Info = CreateBrokenInfo(slot.Manifest, Describe(ex), enabled: !wasDisabled);
                RebuildPublishedList();
                PagesChanged?.Invoke(this, EventArgs.Empty);
                return ExtendViewPluginOperationResult.Failure(Describe(ex));
            }
        }

        /// <summary>Stops a package and persists its disabled state without deleting its files.</summary>
        public ExtendViewPluginOperationResult DisablePackage(string pluginId)
        {
            if (_isDisposed)
                return ExtendViewPluginOperationResult.Failure("The plugin manager has been disposed.");

            PluginSlot? slot = FindSlot(pluginId);
            if (slot == null)
                return ExtendViewPluginOperationResult.Failure($"Plugin '{pluginId}' is not installed.");
            if (!slot.Info.IsEnabled && slot.Loaded == null)
                return ExtendViewPluginOperationResult.Success($"{slot.Info.Name} is already disabled.", pluginId);

            ILoadedExtendViewPlugin? loaded = slot.Loaded;
            string disabledMarker = Path.Combine(slot.Directory, DisabledMarkerFileName);

            try
            {
                File.WriteAllText(disabledMarker, "disabled");
            }
            catch (Exception ex)
            {
                return ExtendViewPluginOperationResult.Failure("Could not persist the disabled state: " + ex.Message);
            }

            slot.Loaded = null;
            slot.Info = slot.Manifest != null
                ? CreateDisabledInfo(slot.Manifest)
                : slot.Info with { IsEnabled = false, IsLoaded = false, Error = null };
            RebuildPublishedList();
            PagesChanged?.Invoke(this, EventArgs.Empty);

            if (loaded != null)
                ReleaseLoadedPlugin(loaded);

            return ExtendViewPluginOperationResult.Success($"Disabled {slot.Info.Name}.", pluginId);
        }

        /// <summary>Unloads and activates an enabled package again from its installed files.</summary>
        public ExtendViewPluginOperationResult ReloadPackage(string pluginId)
        {
            if (_isDisposed)
                return ExtendViewPluginOperationResult.Failure("The plugin manager has been disposed.");

            PluginSlot? slot = FindSlot(pluginId);
            if (slot == null)
                return ExtendViewPluginOperationResult.Failure($"Plugin '{pluginId}' is not installed.");
            if (!slot.Info.IsEnabled)
                return ExtendViewPluginOperationResult.Failure("The plugin is disabled. Enable it before reloading.");

            ILoadedExtendViewPlugin? previous = slot.Loaded;
            slot.Loaded = null;
            if (previous != null)
            {
                PagesChanged?.Invoke(this, EventArgs.Empty);
                ReleaseLoadedPlugin(previous);
            }

            try
            {
                ExtendViewManifest manifest = ReadManifest(slot.Directory);
                if (!string.Equals(manifest.Id, slot.FolderName, StringComparison.Ordinal))
                    throw new InvalidDataException("The package id no longer matches its store folder.");

                ILoadedExtendViewPlugin loaded = CreateLoadedPlugin(slot.Directory, manifest);
                slot.Manifest = manifest;
                slot.Loaded = loaded;
                slot.Info = CreateLoadedInfo(manifest, loaded.Page);
                RebuildPublishedList();
                PagesChanged?.Invoke(this, EventArgs.Empty);
                return ExtendViewPluginOperationResult.Success($"Reloaded {manifest.Name}.", pluginId);
            }
            catch (Exception ex)
            {
                slot.Loaded = null;
                slot.Info = slot.Manifest != null
                    ? CreateBrokenInfo(slot.Manifest, Describe(ex), enabled: true)
                    : new ExtendViewPluginInfo(slot.FolderName, slot.FolderName, "?", string.Empty, string.Empty,
                        string.Empty, int.MaxValue, false, Describe(ex)) { IsEnabled = true };
                RebuildPublishedList();
                PagesChanged?.Invoke(this, EventArgs.Empty);
                return ExtendViewPluginOperationResult.Failure(Describe(ex));
            }
        }

        private PluginSlot? FindSlot(string pluginId) => _slots.FirstOrDefault(candidate =>
            string.Equals(candidate.Info.Id, pluginId, StringComparison.Ordinal));

        private ExtendViewPluginOperationResult InstallCore(
            string packagePath,
            ExtendViewPluginKind? expectedKind,
            out PluginSlot? installed)
        {
            installed = null;

            if (string.IsNullOrWhiteSpace(packagePath) || !File.Exists(packagePath))
                return ExtendViewPluginOperationResult.Failure("The plugin package file was not found.");

            string staging = Path.Combine(_storeDirectory, ".staging-" + Guid.NewGuid().ToString("N"));
            string? finalDirectory = null;
            ILoadedExtendViewPlugin? loaded = null;

            try
            {
                Directory.CreateDirectory(staging);
                ExtractPackage(packagePath, staging);

                ExtendViewManifest manifest = ReadManifest(staging);
                if (manifest.Kind == ExtendViewPluginKind.WebView2 &&
                    !packagePath.EndsWith(WebPackageExtension, StringComparison.OrdinalIgnoreCase))
                {
                    return ExtendViewPluginOperationResult.Failure(
                        "WebView2 plugins are zip packages and must use the .zip extension.");
                }
                if (manifest.Kind == ExtendViewPluginKind.Native &&
                    !packagePath.EndsWith(PackageExtension, StringComparison.OrdinalIgnoreCase))
                {
                    return ExtendViewPluginOperationResult.Failure(
                        "Native plugins must use the .tuneplugin extension.");
                }

                if (expectedKind.HasValue && manifest.Kind != expectedKind.Value)
                {
                    string expected = expectedKind.Value == ExtendViewPluginKind.WebView2
                        ? "WebView2"
                        : "native";
                    return ExtendViewPluginOperationResult.Failure($"This is not a {expected} plugin package.");
                }

                if (_slots.Any(slot => string.Equals(slot.Info.Id, manifest.Id, StringComparison.OrdinalIgnoreCase)))
                {
                    return ExtendViewPluginOperationResult.Failure(
                        $"Plugin '{manifest.Id}' is already installed. Uninstall it before installing another version.");
                }

                finalDirectory = Path.Combine(_storeDirectory, manifest.Id);
                if (Directory.Exists(finalDirectory) || File.Exists(finalDirectory))
                {
                    return ExtendViewPluginOperationResult.Failure(
                        $"The plugin store already contains an entry for '{manifest.Id}'. Uninstall or remove it first.");
                }

                Directory.Move(staging, finalDirectory);
                loaded = CreateLoadedPlugin(finalDirectory, manifest);

                installed = new PluginSlot(finalDirectory, manifest.Id, manifest, loaded);
                loaded = null;
                _slots.Add(installed);

                return ExtendViewPluginOperationResult.Success(
                    $"Installed {manifest.Name} {manifest.Version}.",
                    manifest.Id);
            }
            catch (Exception ex)
            {
                try
                {
                    loaded?.Dispose();
                }
                catch
                {
                    // Cleanup must not replace the activation error with a disposal error.
                }

                if (finalDirectory != null && Directory.Exists(finalDirectory))
                    TryDeleteDirectory(finalDirectory);

                return ExtendViewPluginOperationResult.Failure(Describe(ex));
            }
            finally
            {
                if (Directory.Exists(staging))
                    TryDeleteDirectory(staging);
            }
        }

        private void SeedBundledPackages()
        {
            if (string.IsNullOrEmpty(_bundledDirectory) || !Directory.Exists(_bundledDirectory))
                return;

            string[] packages = Directory
                .GetFiles(_bundledDirectory, "*" + PackageExtension, SearchOption.TopDirectoryOnly)
                .Concat(Directory.GetFiles(_bundledDirectory, "*" + WebPackageExtension, SearchOption.TopDirectoryOnly))
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            foreach (string package in packages)
            {
                ExtendViewPluginOperationResult result = InstallCore(package, expectedKind: null, out _);
                if (!result.Succeeded)
                    _startupErrors.Add(Path.GetFileName(package) + ": " + result.Message);
            }
        }

        private void LoadInstalledPackages()
        {
            string[] directories = Directory
                .GetDirectories(_storeDirectory, "*", SearchOption.TopDirectoryOnly)
                .Where(path => !Path.GetFileName(path).StartsWith('.'))
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            foreach (string directory in directories)
            {
                string folderName = Path.GetFileName(directory);
                if (_slots.Any(slot => string.Equals(slot.FolderName, folderName, StringComparison.OrdinalIgnoreCase)))
                    continue;

                ExtendViewManifest? manifest = null;
                bool disabled = File.Exists(Path.Combine(directory, DisabledMarkerFileName));

                try
                {
                    manifest = ReadManifest(directory);
                    if (!string.Equals(manifest.Id, folderName, StringComparison.Ordinal))
                    {
                        throw new InvalidDataException(
                            $"The store folder '{folderName}' does not match manifest id '{manifest.Id}'.");
                    }

                    if (disabled)
                    {
                        _slots.Add(new PluginSlot(directory, folderName, manifest, CreateDisabledInfo(manifest)));
                        continue;
                    }

                    ILoadedExtendViewPlugin loaded = CreateLoadedPlugin(directory, manifest);
                    _slots.Add(new PluginSlot(directory, folderName, manifest, loaded));
                }
                catch (Exception ex)
                {
                    ExtendViewPluginInfo broken = manifest != null
                        ? CreateBrokenInfo(manifest, Describe(ex), enabled: !disabled)
                        : new(
                            folderName,
                            folderName,
                            "?",
                            string.Empty,
                            string.Empty,
                            string.Empty,
                            int.MaxValue,
                            false,
                            Describe(ex))
                        {
                            IsEnabled = !disabled
                        };

                    _slots.Add(new PluginSlot(directory, folderName, manifest, broken));
                }
            }
        }

        private ILoadedExtendViewPlugin CreateLoadedPlugin(string directory, ExtendViewManifest manifest)
        {
            ExtendViewContext? scopedContext = null;
            IExtendViewContext scoped = _context;
            if (_context is ExtendViewContext hostContext)
            {
                ExtendViewContext candidate = hostContext.ForPlugin(manifest.Id, directory);
                if (!ReferenceEquals(candidate, hostContext))
                {
                    scopedContext = candidate;
                    scoped = candidate;
                }
            }

            try
            {
                if (manifest.Kind == ExtendViewPluginKind.WebView2)
                {
                    if (_webRenderer == null)
                        throw new InvalidDataException("WebView2 plugin rendering is not available in this host.");

                    ExtendViewPage page = _webRenderer.CreatePage(
                        new WebViewPluginRenderRequest(manifest, directory, scoped))
                        ?? throw new InvalidDataException("The WebView2 renderer returned no page.");
                    if (!string.Equals(page.Id, manifest.Id, StringComparison.Ordinal))
                    {
                        page.Dispose();
                        throw new InvalidDataException("The WebView2 page id does not match the manifest id.");
                    }

                    return new LoadedWebExtendViewPlugin(manifest, page, scopedContext);
                }

                return LoadedExtendViewPlugin.Load(directory, manifest, scoped, scopedContext);
            }
            catch
            {
                scopedContext?.Dispose();
                throw;
            }
        }

        private static ExtendViewPluginInfo CreateLoadedInfo(ExtendViewManifest manifest, ExtendViewPage page) =>
            new(
                manifest.Id,
                manifest.Name,
                manifest.Version,
                manifest.Description,
                manifest.Author,
                manifest.PageTitle,
                manifest.Order,
                true,
                null)
            {
                Kind = manifest.Kind,
                IsEnabled = true,
                HasApplicationPages = page.ApplicationPages.Count > 0
            };

        private static ExtendViewPluginInfo CreateDisabledInfo(ExtendViewManifest manifest) =>
            new(
                manifest.Id,
                manifest.Name,
                manifest.Version,
                manifest.Description,
                manifest.Author,
                manifest.PageTitle,
                manifest.Order,
                false,
                null)
            {
                Kind = manifest.Kind,
                IsEnabled = false,
                HasApplicationPages = manifest.Web?.ApplicationPages.Count > 0
            };

        private static ExtendViewPluginInfo CreateBrokenInfo(
            ExtendViewManifest manifest,
            string error,
            bool enabled) =>
            new(
                manifest.Id,
                manifest.Name,
                manifest.Version,
                manifest.Description,
                manifest.Author,
                manifest.PageTitle,
                manifest.Order,
                false,
                error)
            {
                Kind = manifest.Kind,
                IsEnabled = enabled,
                HasApplicationPages = manifest.Web?.ApplicationPages.Count > 0
            };

        private static ExtendViewManifest ReadManifest(string packageDirectory)
        {
            string manifestPath = Path.Combine(packageDirectory, ExtendViewManifest.FileName);
            if (!File.Exists(manifestPath))
                throw new InvalidDataException($"The package has no {ExtendViewManifest.FileName} at its root.");

            return ExtendViewManifest.Parse(File.ReadAllText(manifestPath));
        }

        private static void ExtractPackage(string packagePath, string destination)
        {
            var file = new FileInfo(packagePath);
            if (file.Length > MaxPackageFileBytes)
                throw new InvalidDataException("The plugin package is larger than 64 MB.");

            using ZipArchive archive = ZipFile.OpenRead(packagePath);
            if (archive.Entries.Count == 0)
                throw new InvalidDataException("The plugin package is empty.");
            if (archive.Entries.Count > MaxPackageEntries)
                throw new InvalidDataException("The plugin package contains too many entries.");

            string root = Path.GetFullPath(destination);
            string rootPrefix = root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            long expandedBytes = 0;

            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                string normalized = entry.FullName.Replace('\\', '/');
                if (string.IsNullOrEmpty(normalized))
                    continue;

                bool isDirectory = normalized.EndsWith('/');
                string pathPart = isDirectory ? normalized.TrimEnd('/') : normalized;
                string[] segments = pathPart.Split('/');
                if (normalized.StartsWith('/') ||
                    normalized.Contains(':') ||
                    pathPart.Length == 0 ||
                    segments.Any(segment => segment is ".." or "." or ""))
                {
                    throw new InvalidDataException($"Unsafe path in plugin package: '{entry.FullName}'.");
                }

                string target = Path.GetFullPath(Path.Combine(root, pathPart.Replace('/', Path.DirectorySeparatorChar)));
                if (!target.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Path escapes the plugin directory: '{entry.FullName}'.");

                if (isDirectory)
                {
                    Directory.CreateDirectory(target);
                    continue;
                }

                if (entry.Length > MaxEntryBytes)
                    throw new InvalidDataException($"Package entry '{entry.FullName}' is larger than 64 MB.");

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                using Stream input = entry.Open();
                using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                byte[] buffer = new byte[81920];
                int read;

                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    expandedBytes += read;
                    if (expandedBytes > MaxExpandedBytes)
                        throw new InvalidDataException("The expanded plugin package is larger than 128 MB.");

                    output.Write(buffer, 0, read);
                }
            }
        }

        private string? RemovePackageDirectory(string directory, string folderName)
        {
            if (!Directory.Exists(directory))
                return null;

            for (int attempt = 0; attempt < 6; attempt++)
            {
                if (TryDeleteDirectory(directory))
                    return null;

                Thread.Sleep(40);
            }

            string trash = Path.Combine(_storeDirectory, ".trash-" + Guid.NewGuid().ToString("N") + "-" + folderName);
            try
            {
                Directory.Move(directory, trash);
                TryDeleteDirectory(trash);
                return null;
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }

        private void CleanupTransientDirectories()
        {
            foreach (string directory in Directory.GetDirectories(_storeDirectory, ".*", SearchOption.TopDirectoryOnly))
            {
                string name = Path.GetFileName(directory);
                if (name.StartsWith(".staging-", StringComparison.Ordinal) ||
                    name.StartsWith(".trash-", StringComparison.Ordinal))
                {
                    TryDeleteDirectory(directory);
                }
            }
        }

        private void RebuildPublishedList()
        {
            ExtendViewPluginInfo[] ordered = _slots
                .Select(slot => slot.Info)
                .OrderBy(info => info.Order)
                .ThenBy(info => info.Id, StringComparer.Ordinal)
                .ToArray();

            InstalledPlugins.Clear();
            foreach (ExtendViewPluginInfo info in ordered)
                InstalledPlugins.Add(info);
        }

        private static bool TryDeleteDirectory(string directory)
        {
            try
            {
                if (Directory.Exists(directory))
                    Directory.Delete(directory, recursive: true);

                return true;
            }
            catch
            {
                return false;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ReleaseLoadedPlugin(ILoadedExtendViewPlugin loaded)
        {
            try
            {
                loaded.Dispose();
            }
            catch
            {
                // A badly behaved plugin must not prevent removal of its files or its peers.
            }

            loaded = null!;

            for (int pass = 0; pass < 3; pass++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
        }

        private static string Describe(Exception exception)
        {
            Exception current = exception;
            while (current is System.Reflection.TargetInvocationException { InnerException: { } innerException })
                current = innerException;

            return current.Message;
        }

        private sealed class PluginSlot
        {
            public PluginSlot(
                string directory,
                string folderName,
                ExtendViewManifest manifest,
                ILoadedExtendViewPlugin loaded)
            {
                Directory = directory;
                FolderName = folderName;
                Manifest = manifest;
                Loaded = loaded;
                Info = CreateLoadedInfo(manifest, loaded.Page);
            }

            public PluginSlot(
                string directory,
                string folderName,
                ExtendViewManifest? manifest,
                ExtendViewPluginInfo info)
            {
                Directory = directory;
                FolderName = folderName;
                Manifest = manifest;
                Info = info;
            }

            public string Directory { get; }

            public string FolderName { get; }

            public ExtendViewManifest? Manifest { get; set; }

            public ExtendViewPluginInfo Info { get; set; }

            public ILoadedExtendViewPlugin? Loaded { get; set; }
        }
    }
}
