using System.IO;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Tune.ExtendView.Contracts;

namespace Tune.ExtendView.Hosting
{
    /// <summary>Common contract for native and WebView2 contributions held by a plugin slot.</summary>
    internal interface ILoadedExtendViewPlugin : IDisposable
    {
        ExtendViewManifest Manifest { get; }

        ExtendViewPage Page { get; }
    }

    /// <summary>Owns the load context, plugin instance, and page of one activated package.</summary>
    internal sealed class LoadedExtendViewPlugin : ILoadedExtendViewPlugin
    {
        private PluginLoadContext? _loadContext;
        private IExtendViewPlugin? _plugin;
        private IDisposable? _contextLifetime;
        private bool _isDisposed;

        private LoadedExtendViewPlugin(
            ExtendViewManifest manifest,
            ExtendViewPage page,
            IExtendViewPlugin plugin,
            PluginLoadContext loadContext,
            IDisposable? contextLifetime)
        {
            Manifest = manifest;
            Page = page;
            _plugin = plugin;
            _loadContext = loadContext;
            _contextLifetime = contextLifetime;
        }

        public ExtendViewManifest Manifest { get; }

        public ExtendViewPage Page { get; }

        public static LoadedExtendViewPlugin Load(
            string packageDirectory,
            ExtendViewManifest manifest,
            IExtendViewContext context,
            IDisposable? contextLifetime = null)
        {
            string entryPath = Path.Combine(packageDirectory, manifest.EntryAssembly);
            if (!File.Exists(entryPath))
                throw new InvalidDataException($"The entry assembly '{manifest.EntryAssembly}' is missing from the package.");

            string[] assemblies = Directory.GetFiles(packageDirectory, "*.dll", SearchOption.TopDirectoryOnly);
            var loadContext = new PluginLoadContext(manifest.Id, assemblies);
            IExtendViewPlugin? plugin = null;

            try
            {
                Assembly assembly = loadContext.LoadEntryAssembly(entryPath);
                Type? entryType = assembly.GetType(manifest.EntryType, throwOnError: false, ignoreCase: false);

                if (entryType == null)
                    throw new InvalidDataException($"The entry type '{manifest.EntryType}' was not found in '{manifest.EntryAssembly}'.");
                if (!typeof(IExtendViewPlugin).IsAssignableFrom(entryType) || entryType.IsAbstract || entryType.IsInterface)
                {
                    throw new InvalidDataException(
                        $"The entry type '{manifest.EntryType}' must implement {nameof(IExtendViewPlugin)} and must not be abstract.");
                }
                if (entryType.GetConstructor(Type.EmptyTypes) == null)
                    throw new InvalidDataException("The plugin entry type needs a public parameterless constructor.");

                plugin = (IExtendViewPlugin?)Activator.CreateInstance(entryType)
                    ?? throw new InvalidDataException("The plugin entry type could not be constructed.");

                ExtendViewPage page = plugin.CreatePage(context)
                    ?? throw new InvalidDataException("The plugin returned no page.");

                if (!string.Equals(page.Id, manifest.Id, StringComparison.Ordinal))
                {
                    throw new InvalidDataException(
                        $"The plugin returned page id '{page.Id}', which does not match manifest id '{manifest.Id}'.");
                }

                if (page.View == null)
                    throw new InvalidDataException("The plugin returned a page without a view.");

                return new LoadedExtendViewPlugin(manifest, page, plugin, loadContext, contextLifetime);
            }
            catch (Exception ex)
            {
                if (plugin != null)
                {
                    try
                    {
                        plugin.Dispose();
                    }
                    catch
                    {
                        // The original activation error is the useful one.
                    }
                }

                loadContext.Unload();
                contextLifetime?.Dispose();

                if (ex is TargetInvocationException { InnerException: { } innerException })
                    ExceptionDispatchInfo.Capture(innerException).Throw();

                throw;
            }
        }

        public void Dispose()
        {
            if (_isDisposed)
                return;

            _isDisposed = true;

            try
            {
                Page.Dispose();
            }
            finally
            {
                try
                {
                    _plugin?.Dispose();
                }
                finally
                {
                    _plugin = null;
                    _loadContext?.Unload();
                    _loadContext = null;
                    _contextLifetime?.Dispose();
                    _contextLifetime = null;
                }
            }
        }
    }

    /// <summary>Wraps pages created by a WebView2 renderer as an unloadable plugin contribution.</summary>
    internal sealed class LoadedWebExtendViewPlugin : ILoadedExtendViewPlugin
    {
        private bool _isDisposed;
        private IDisposable? _contextLifetime;

        public LoadedWebExtendViewPlugin(ExtendViewManifest manifest, ExtendViewPage page, IDisposable? contextLifetime = null)
        {
            Manifest = manifest;
            Page = page;
            _contextLifetime = contextLifetime;
        }

        public ExtendViewManifest Manifest { get; }

        public ExtendViewPage Page { get; }

        public void Dispose()
        {
            if (_isDisposed)
                return;

            _isDisposed = true;
            try
            {
                Page.Dispose();
            }
            finally
            {
                _contextLifetime?.Dispose();
                _contextLifetime = null;
            }
        }
    }
}
