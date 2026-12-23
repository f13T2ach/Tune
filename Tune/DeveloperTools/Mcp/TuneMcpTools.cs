using System.ComponentModel;
using System.IO;
using System.Text.Json;
using CommunityToolkit.Mvvm.Messaging;
using ModelContextProtocol.Server;
using Tune.ExtendView.Hosting;
using Tune.ExtendView.WebHosting;
using Tune.Models.Messages;

namespace Tune.DeveloperTools.Mcp
{
    /// <summary>
    /// Tools exposed to an LLM client for plugin lifecycle management, application-page navigation,
    /// debugging switches, and inspecting the current WebView2 page through DevTools.
    /// </summary>
    [McpServerToolType]
    public sealed class TuneMcpTools
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };

        private readonly ExtendViewPluginManager _plugins;
        private readonly DeveloperToolsService _developerTools;
        private readonly WebView2DebugService _webViews;
        private readonly IUiDispatcher _ui;

        public TuneMcpTools(
            ExtendViewPluginManager plugins,
            DeveloperToolsService developerTools,
            WebView2DebugService webViews,
            IUiDispatcher ui)
        {
            _plugins = plugins;
            _developerTools = developerTools;
            _webViews = webViews;
            _ui = ui;
        }

        [McpServerTool(Name = "tune_status")]
        [Description("Returns debugging state, loopback MCP endpoint, loaded ExtendView pages, and their application pages.")]
        public async Task<string> GetStatusAsync()
        {
            ExtendViewRuntimePage[] pages = await _ui.InvokeAsync(() => _plugins.ActivePages.ToArray());
            return Serialize(new
            {
                debugEnabled = _developerTools.IsDebugEnabled,
                mcpEndpoint = _developerTools.McpEndpoint,
                pluginStore = _plugins.StoreDirectory,
                pages = pages.Select(page => new
                {
                    pluginId = page.PluginId,
                    title = page.Title,
                    order = page.Order,
                    applicationPages = page.ApplicationPages.Select(application => new { id = application.Id, title = application.Title })
                })
            });
        }

        [McpServerTool(Name = "plugins_list")]
        [Description("Lists installed native and WebView2 packages with enabled, loaded, and error state.")]
        public async Task<string> ListPluginsAsync()
        {
            ExtendViewPluginInfo[] plugins = await _ui.InvokeAsync(() => _plugins.InstalledPlugins.ToArray());
            return Serialize(plugins.Select(plugin => new
            {
                plugin.Id,
                plugin.Name,
                plugin.Version,
                kind = plugin.KindLabel,
                plugin.PageTitle,
                plugin.Order,
                plugin.IsEnabled,
                plugin.IsLoaded,
                plugin.HasApplicationPages,
                plugin.Error
            }));
        }

        [McpServerTool(Name = "plugin_install")]
        [Description("Installs a native .tuneplugin or WebView2 .zip archive from a local path and activates it immediately. Use the absolute package path on the Tune machine; .tuneplugin and .zip extensions are checked against the manifest.")]
        public async Task<string> InstallPluginAsync(
            [Description("Absolute path to the .tuneplugin or .zip package on the machine running Tune.")] string packagePath)
        {
            if (string.IsNullOrWhiteSpace(packagePath))
                return Serialize(ExtendViewPluginOperationResult.Failure("packagePath is required."));

            string fullPath;
            try
            {
                string trimmed = packagePath.Trim().Trim('"');
                if (string.IsNullOrWhiteSpace(trimmed))
                    return Serialize(ExtendViewPluginOperationResult.Failure("packagePath is required."));
                fullPath = Path.GetFullPath(trimmed);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException)
            {
                return Serialize(ExtendViewPluginOperationResult.Failure("Invalid package path: " + ex.Message));
            }

            if (!File.Exists(fullPath))
                return Serialize(ExtendViewPluginOperationResult.Failure($"Plugin package was not found: {fullPath}"));

            ExtendViewPluginOperationResult result = await _ui.InvokeAsync(() => _plugins.InstallPackage(fullPath));
            return Serialize(result);
        }

        [McpServerTool(Name = "plugin_uninstall")]
        [Description("Removes an installed plugin page and deletes its package from the Tune plugin store.")]
        public async Task<string> UninstallPluginAsync(
            [Description("Manifest id, for example tune.extendview.spectrum.")] string pluginId) =>
            Serialize(await _ui.InvokeAsync(() => _plugins.UninstallPackage(pluginId)));

        [McpServerTool(Name = "plugin_enable")]
        [Description("Enables and activates an installed plugin, restores its ExtendView page, and removes its persisted disabled marker.")]
        public async Task<string> EnablePluginAsync(
            [Description("Manifest id from plugins_list, for example tune.extendview.spectrum.")] string pluginId) =>
            Serialize(await _ui.InvokeAsync(() => _plugins.EnablePackage(pluginId)));

        [McpServerTool(Name = "plugin_disable")]
        [Description("Disables an installed plugin, hides its ExtendView page, and unloads its live contribution without deleting package files. It can be re-enabled later.")]
        public async Task<string> DisablePluginAsync(
            [Description("Manifest id from plugins_list, for example tune.extendview.spectrum.")] string pluginId) =>
            Serialize(await _ui.InvokeAsync(() => _plugins.DisablePackage(pluginId)));

        [McpServerTool(Name = "plugin_reload")]
        [Description("Unloads and reactivates an enabled plugin package from the installed files.")]
        public async Task<string> ReloadPluginAsync(string pluginId) =>
            Serialize(await _ui.InvokeAsync(() => _plugins.ReloadPackage(pluginId)));

        [McpServerTool(Name = "plugin_reload_all")]
        [Description("Reloads every enabled plugin and reports the outcome for each id.")]
        public async Task<string> ReloadAllPluginsAsync()
        {
            string[] ids = await _ui.InvokeAsync(() => _plugins.InstalledPlugins
                .Where(plugin => plugin.IsEnabled)
                .Select(plugin => plugin.Id)
                .ToArray());
            var results = new List<ExtendViewPluginOperationResult>();
            foreach (string id in ids)
                results.Add(await _ui.InvokeAsync(() => _plugins.ReloadPackage(id)));
            return Serialize(results);
        }

        [McpServerTool(Name = "debug_set_enabled")]
        [Description("Sets the single debugging toggle. When enabled, F12 opens DevTools for the current WebView2 plugin page and WebView debugging tools become available.")]
        public async Task<string> SetDebugEnabledAsync(
            [Description("True to enable debugging, false to disable it.")] bool enabled)
        {
            await _ui.InvokeAsync(() =>
            {
                _developerTools.IsDebugEnabled = enabled;
                return true;
            });
            return Serialize(new { debugEnabled = _developerTools.IsDebugEnabled, status = _developerTools.DebugStatusText });
        }

        [McpServerTool(Name = "webview_list_targets")]
        [Description("Lists the live WebView2 surfaces of installed web plugins for both ExtendView and application pages.")]
        public async Task<string> ListWebViewTargetsAsync() => Serialize(await _webViews.GetTargetsAsync());

        [McpServerTool(Name = "webview_open_devtools")]
        [Description("Opens browser developer tools for a WebView2 target, or for the currently visible page when targetId is omitted. Requires debugging enabled.")]
        public async Task<string> OpenWebViewDevToolsAsync(
            [Description("Optional target id from webview_list_targets, such as tune.web.livestage::view.")] string? targetId = null) =>
            Serialize(await _webViews.OpenDevToolsAsync(targetId));

        [McpServerTool(Name = "webview_inspect")]
        [Description("Returns the selected WebView2 target snapshot plus document title, URL, ready state, and visible text. Requires debugging enabled.")]
        public async Task<string> InspectWebViewAsync(string? targetId = null)
        {
            string script = "JSON.stringify({title:document.title,url:location.href,readyState:document.readyState,bodyText:(document.body&&document.body.innerText||'').slice(0,6000)})";
            string raw = await _webViews.EvaluateAsync(targetId, script);
            try
            {
                string? inner = JsonSerializer.Deserialize<string>(raw);
                if (!string.IsNullOrWhiteSpace(inner))
                {
                    using JsonDocument document = JsonDocument.Parse(inner);
                    return Serialize(new { inspection = document.RootElement.Clone() });
                }
            }
            catch (JsonException)
            {
                // Fall through to the raw ExecuteScriptAsync result for non-JSON custom responses.
            }

            return Serialize(new { inspectionRaw = raw });
        }

        [McpServerTool(Name = "webview_evaluate")]
        [Description("Evaluates a JavaScript expression in a WebView2 page and returns ExecuteScriptAsync's JSON result. Requires debugging enabled.")]
        public async Task<string> EvaluateWebViewAsync(
            [Description("JavaScript expression to evaluate in the page.")] string expression,
            [Description("Optional target id; omit to use the currently visible WebView2 page.")] string? targetId = null) =>
            await _webViews.EvaluateAsync(targetId, expression);

        [McpServerTool(Name = "webview_devtools_call")]
        [Description("Calls any Chrome DevTools Protocol method on a WebView2 target, for example Runtime.evaluate or DOM.getDocument. Requires debugging enabled.")]
        public async Task<string> CallWebViewDevToolsAsync(
            [Description("CDP domain method such as DOM.getDocument or Network.getAllCookies.")] string method,
            [Description("JSON object string with CDP parameters. Defaults to an empty object.")] string parametersJson = "{}",
            [Description("Optional target id; omit to use the currently visible page.")] string? targetId = null) =>
            await _webViews.CallDevToolsProtocolAsync(targetId, method, parametersJson);

        [McpServerTool(Name = "app_navigate_plugin_page")]
        [Description("Mounts one of a plugin's application pages in Tune's main application area, like clicking its page action.")]
        public async Task<string> NavigateToPluginApplicationPageAsync(
            [Description("Plugin id, for example tune.extendview.loudness or tune.web.livestage.")] string pluginId,
            [Description("Application page id advertised by tune_status or plugin manifest, for example workbench or console.")] string pageId)
        {
            bool exists = await _ui.InvokeAsync(() => _plugins.ActivePages.Any(page =>
                string.Equals(page.PluginId, pluginId, StringComparison.Ordinal) &&
                page.ApplicationPages.Any(application => string.Equals(application.Id, pageId, StringComparison.Ordinal))));
            if (!exists)
                return Serialize(new { success = false, error = $"Application page '{pluginId}::{pageId}' is not active." });

            await _ui.InvokeAsync(() =>
            {
                WeakReferenceMessenger.Default.Send(new PluginApplicationNavigationMessage(pluginId, pageId));
                return true;
            });
            await Task.Delay(150);
            return Serialize(new { success = true, pluginId, pageId, webViews = await _webViews.GetTargetsAsync() });
        }

        [McpServerTool(Name = "app_navigate_host_page")]
        [Description("Navigates Tune to a built-in host page so an LLM can inspect or return to the main player. Values: Main, Playlists, CurrentPlaylist, Settings, SoundEffect.")]
        public async Task<string> NavigateToHostPageAsync(
            [Description("Built-in PageKind name, for example Main or Settings.")] string page)
        {
            if (!Enum.TryParse(page, ignoreCase: true, out PageKind kind))
                return Serialize(new { success = false, error = "Unknown host page: " + page });

            await _ui.InvokeAsync(() =>
            {
                WeakReferenceMessenger.Default.Send(new NavigationMessage(kind));
                return true;
            });
            await Task.Delay(250);
            return Serialize(new { success = true, page = kind.ToString(), webViews = await _webViews.GetTargetsAsync() });
        }

        [McpServerTool(Name = "app_exit_plugin_page")]
        [Description("Leaves plugin application navigation and restores the host page that was showing before it.")]
        public async Task<string> ExitPluginApplicationPageAsync()
        {
            await _ui.InvokeAsync(() =>
            {
                WeakReferenceMessenger.Default.Send(new PluginApplicationExitMessage());
                return true;
            });
            return Serialize(new { success = true });
        }

        private static string Serialize<T>(T value) => JsonSerializer.Serialize(value, JsonOptions);
    }
}
