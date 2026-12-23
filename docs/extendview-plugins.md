# ExtendView plugins

ExtendView is the right-hand page area of Tune's main screen. Every page comes from an installed
package: native .NET plugins and WebView2 web plugins use the same host area, the same lifecycle,
and the same optional **application pages** mounted in Tune's main content area.

The three bundled native pages are independent packages:

| Package id | Kind | ExtendView title | Order |
| --- | --- | --- | --- |
| `tune.extendview.jogwheel` | Native | DDJ-1000 WHEEL | 10 |
| `tune.extendview.loudness` | Native | PEAK METER | 20 |
| `tune.extendview.spectrum` | Native | SPECTRUM | 30 |

A fourth sample, `tune.web.livestage`, is a WebView2 package shipped in `SampleWebPlugins`. It is
not installed automatically; import it from **Settings > Developer tools > Import WebView plugin**
or install it through MCP.

## Installing, enabling, navigating, and removing

Open **Settings > Plugins**. **Install plugin** accepts native `.tuneplugin` archives. Selecting an
entry lets the user press **Disable (hide this page)** without deleting files, or uninstall it
completely. Disabling removes that plugin's ExtendView page from the switcher immediately, updates
the page counter, and leaves the package listed as disabled so **Enable page** can activate it
again. If the plugin's application page was open, the shell returns to its previous host page.
Uninstall removes the live page first, disposes its subscriptions/views, requests collectible-context
unload, and deletes its store directory.

WebView2 packages are installed from their dedicated entry at **Settings > Developer tools > Import
WebView plugin**. Because a web plugin is HTML/CSS/JavaScript rather than a binary .NET plugin, its
archive has the ordinary `.zip` extension. The picker accepts `.zip`, and the manifest's `type`
identifies it as a WebView2 plugin. Native install and web install refuse a package of the other
kind; a web package renamed to `.tuneplugin` or a native package renamed to `.zip` is rejected.

The shared store is `%LOCALAPPDATA%\Tune\ExtendViewPlugins`. A `.disabled` file inside an installed
package persists the disabled state across launches. The first launch of a new store installs the
archives in `BundledPlugins` and writes an initialization marker, so uninstalling a bundled native
plugin is persistent. Disabled and broken entries remain visible in the plugin list; a broken entry
carries its activation error and can still be uninstalled or reloaded after repair.

Page turning is host chrome and owns the top layer: the title and both triangles share one dedicated
header row above the page content, so a native WebView2 HWND cannot cover the corner controls. The
header is never replaced or displaced by plugin content. Plugins that expose application pages place
their own entry controls inside their ExView below that chrome. For example, the Loudness ExView
has a `LAB` button in its own bottom control row, and Live Stage has an in-page `Open Web Console`
button.
Clicking either mounts the plugin-owned view in the main page container. `Esc` leaves plugin
application navigation and restores the host page that was showing before. If the owning plugin is
disabled, reloaded, or uninstalled while its application page is mounted, the shell immediately
restores that previous host page.

## Architecture

- `Tune.ExtendView.Contracts` is the only native plugin contract assembly.
  `IExtendViewPlugin.CreatePage(IExtendViewContext)` returns an `ExtendViewPage` with its own view,
  optional `ExtendViewApplicationPage` entries, and a cleanup hook. The context publishes only
  metering, output-limiter, playback, plugin-scoped navigation, and the audio/ONNX analysis
  contracts. It never exposes `MainViewModel`, controllers, windows, engine objects, `Music`, NAudio
  readers, NWaves transforms, or ONNX Runtime types.
- `Tune.ExtendView.Widgets` is a generic plugin UI toolkit shared by the host. The bundled native
  plugins use its illuminated button and slider instead of referencing host controls or resources.
- `Tune/ExtendView/Hosting` owns manifests, extraction, validation, collectible load contexts,
  lifecycle, and the host `ExtendViewHost`. `MainViewModel` has no Wheel, AudioLevel, or plugin page
  parameters; the main XAML instantiates only `ExtendViewHost`.
- `Tune/ExtendView/WebHosting` renders web packages with `Microsoft.Web.WebView2.Wpf`. Each web
  package gets a private virtual host mapped to its installed directory with `DenyCors`. Files are
  loaded only from that directory; there is no external CDN dependency in the sample.
- Native assemblies load into one collectible `AssemblyLoadContext` per package from memory, so DLL
  file locks do not block removal. Contracts and the generic widget toolkit are intentionally shared.
- WPF pack URI resource lookup is process-global. Automated WPF plugin-manager tests therefore run
  serially instead of activating the same resource assembly name in parallel contexts.
- `Tune/Analysis` owns the analysis task stack and the only implementations that touch NAudio,
  NWaves, and Microsoft.ML.OnnxRuntime. Each plugin activation receives a scoped
  `IAudioAnalysisHost`; disabling, reloading, or unloading the plugin disposes its attached music
  buffers and ONNX sessions. See the [plugin audio analysis and ONNX guide](plugin-analysis.md).

## Native package format

A `.tuneplugin` is a ZIP archive with `plugin.json` at its root:

```json
{
  "id": "tune.example.scope",
  "name": "Oscilloscope",
  "version": "1.0.0",
  "description": "A small live scope.",
  "author": "Example",
  "apiVersion": 1,
  "entryAssembly": "Example.Scope.dll",
  "entryType": "Example.Scope.ScopePlugin",
  "page": { "title": "SCOPE", "order": 40 }
}
```

- `id` uses lower-case letters, digits, dots, underscores, or hyphens; it equals the page id and
  store folder name.
- `version` is numeric, such as `1.0.0`. Installing another copy of an existing id is refused.
- `apiVersion` must equal `ExtendViewManifest.CurrentApiVersion` (`1`).
- `entryAssembly` is a managed DLL at the archive root. `entryType` is a public non-abstract class
  with a public parameterless constructor implementing `IExtendViewPlugin`.
- Missing `type` means `native`. Private dependency DLLs may sit beside the entry DLL; contracts
  and the shared widget toolkit come from the host. Additional content copied to the plugin build
  output (for example `models/*.onnx`, tokenizer data, or image/audio assets) is packed
  recursively with its relative path; plugins access it through `context.PluginDirectory`.

A native plugin can return its ExView and optional application pages in one call:

```csharp
public sealed class LoudnessPlugin : IExtendViewPlugin
{
    public ExtendViewPage CreatePage(IExtendViewContext context)
    {
        var viewModel = new LoudnessViewModel(context.Levels, context.OutputLimiter);
        var exView = new PeakMeterView { DataContext = viewModel };
        var workbench = new LoudnessWorkbench
        {
            DataContext = viewModel,
            Navigation = context.Navigation
        };

        var appPages = new[]
        {
            new ExtendViewApplicationPage("workbench", "PEAK METER LAB", workbench)
        };

        return new ExtendViewPage(
            "tune.extendview.loudness", "PEAK METER", exView,
            applicationPages: appPages);
    }

    public void Dispose() { }
}
```

Inside a plugin application page, `context.Navigation.OpenApplicationPage("page-id")` opens another
application page owned by the same plugin. `context.Navigation.ExitApplicationPage()` behaves like
`Esc`. The context is scoped per plugin, so one plugin cannot ask the host to open another plugin's
page. Both calls are harmless no-ops when a headless test context does not supply navigation.

`ExtendViewPage.Dispose` releases its ExtendView and every application page exactly once. Plugin
authors must unsubscribe from context events and release timers there.

The bundled native sources are under `Plugins/`. From the repository root:

```powershell
dotnet build Tune.slnx -c Debug
powershell -NoProfile -ExecutionPolicy Bypass -File tools/pack-extendview-plugins.ps1 -Configuration Debug -NoBuild
dotnet build Tune/Tune.csproj -c Debug
```

The script packs native DLLs into `Tune/BundledPlugins` and packs the sample web source under
`WebPlugins/` into `Tune/SampleWebPlugins`. Building the host copies both directories to output.

## WebView2 package format

A WebView2 plugin is a `.zip` archive with `plugin.json` at its root and an HTML/CSS/JavaScript tree:

```json
{
  "id": "tune.web.livestage",
  "name": "Live Stage",
  "version": "1.0.0",
  "description": "A live WebView2 ExtendView and application page.",
  "author": "Tune",
  "apiVersion": 1,
  "type": "web",
  "web": {
    "entry": "web/index.html",
    "pages": [
      { "id": "console", "title": "WEB CONSOLE", "entry": "web/console.html" }
    ]
  },
  "page": { "title": "LIVE STAGE", "order": 40 }
}
```

- `type` is `web` (or `webview2`). `web.entry` and each `web.pages[].entry` must be relative `.html`
  or `.htm` files inside the package. Absolute paths, drive letters, `.` and `..` segments are
  rejected before extraction completes.
- Application page ids are lower-case identifiers and must be unique within the package.
- Every HTML page gets its own WebView2 control, lazily initialized when first shown. All controls of
  a package share one environment for the lifetime of the Tune process. Each process gets a private
  browser profile created directly inside the existing system temporary directory as
  `<temp>\Tune-WebView2-<process-id>-<guid>` and a package-scoped virtual host such as
  `https://plugin-tune-web-livestage.tune.local/web/index.html`. Tune probes directory creation in
  the standard local temp folder first and may use its own executable directory as a last-resort
  writable root under restricted launch tokens. No intermediate owned folder is needed, and a
  profile is never shared with another Tune instance or a previous run. This avoids
  Chromium's `ERROR_BUSY` (`0x800700AA`) startup failure when another browser still holds the
  directory lock. Startup failures are appended to `webview2.log` under the per-user Tune
  `DeveloperTools` directory with the failing stage.
- The native WebView2 Evergreen Runtime is required. This machine has `159.0.4402.55`; importing on
  a machine without the runtime fails with an actionable message and leaves the store unchanged.
- Archive limits are 1024 entries, 64 MB compressed/entry, and 128 MB expanded.

### Web host bridge

The host injects a small script before page scripts run. It defines `window.chrome.webview` message
handling and `window.tuneHost`:

```javascript
window.chrome.webview.addEventListener('message', event => {
  const message = event.data;
  if (message.source !== 'tune-host' || message.type !== 'state') return;
  // message.payload contains pluginId, pageId, playback, levels and limiter.
});

window.tuneHost.requestState();          // ask for a fresh tune-host/state message
window.tuneHost.navigate('console');     // open this plugin's application page
window.tuneHost.exit();                  // leave an application page, like Esc
window.tuneHost.openDevTools();          // no-op unless debugging is enabled
```

The host posts initial and live state snapshots with playback (`isPlaying`, `playlistRevision`,
`trackRevision`, `hasTrack`, `title`, `artist`, `fileName`, the 50 ms `positionSeconds` clock and
`durationSeconds`), stereo smoothed/average/peak/window values, clipping, the 16 spectrum bands, and
output-limiter settings. The local file path stays in the host. The same scoped context also backs a
request/response native analysis bridge (`type: "analysis"`): native ONNX inference, WDL mono resampling
and FFT/chroma run on Tune's task stack, with attachments, models and tensors kept as host-side handles.
See [plugin-analysis.md](plugin-analysis.md#webview2-host-analysis-bridge) for the protocol.
Web pages can also send raw `chrome.webview.postMessage` messages with `source: "tune-plugin"` and
`type: "navigate" | "exit" | "requestState" | "openDevTools" | "key" | "analysis"`.
Messages from other sources, malformed analysis handles and navigation to ids not declared in that
manifest are ignored or rejected.

`Esc` and `F12` keydown events in an application page are forwarded to the host. The host also
handles them at the window level when focus is outside the browser surface. Disabling debugging
sets `CoreWebView2.Settings.AreDevToolsEnabled` to false, so browser accelerators cannot bypass the
single developer option.

## Developer tools and MCP

**Settings > Developer tools** contains three subpages:

1. **Import WebView plugin** — the dedicated `.zip` installer and sample path.
2. **LLM support** — enable/disable the embedded MCP server, edit its loopback port (1024-65535),
   apply live, inspect running/stopped/error status, and copy the JSON client configuration.
3. **Debug** — one **Enable debugging** checkbox. It is the same state changed by the MCP
   `debug_set_enabled` tool. When on, F12 opens the current WebView2 ExView or plugin application
   page in Edge DevTools. Native pages have no WebView2 DevTools and ignore F12.

Developer settings persist in the single canonical file
`%LOCALAPPDATA%\Tune\DeveloperTools\settings.json`; a failed write is reported explicitly and is
never redirected to a second configuration file. The MCP server
binds only `127.0.0.1`, defaults to port `37821`, is disabled by default, and starts automatically on
later launches when left enabled. Its Streamable HTTP endpoint is `http://127.0.0.1:37821/mcp`.
An MCP client entry looks like:

```json
{"mcpServers":{"tune":{"type":"http","url":"http://127.0.0.1:37821/mcp"}}}
```

The server uses the official `ModelContextProtocol.AspNetCore` SDK and exposes these tools:

| Area | Tools |
| --- | --- |
| Status | `tune_status`, `plugins_list`, `webview_list_targets` |
| Install/lifecycle | `plugin_install`, `plugin_uninstall`, `plugin_enable`, `plugin_disable`, `plugin_reload`, `plugin_reload_all` |
| Debug switch | `debug_set_enabled` |
| WebView/DevTools | `webview_open_devtools`, `webview_inspect`, `webview_evaluate`, `webview_devtools_call` |
| Navigation | `app_navigate_plugin_page`, `app_navigate_host_page`, `app_exit_plugin_page` |

`plugin_install` accepts either archive type by absolute local path: native `.tuneplugin` or
WebView2 `.zip`; it validates the suffix against the manifest and activates the package immediately.
`plugin_disable` hides the plugin's page without deleting its files, and `plugin_enable` restores it;
only `plugin_uninstall` deletes the installed package. Lifecycle calls marshal to the WPF dispatcher,
so pages appear, disappear, and restore the current navigation on the UI thread. WebView tools accept
an optional `targetId` from `webview_list_targets`; when omitted they pick the currently visible
WebView2 surface. `webview_devtools_call` forwards any Chrome DevTools Protocol method and parameters
JSON. The debug switch, WebView2 API evaluation, DOM inspect, and CDP call are local developer
capabilities: leave MCP disabled when another process should not have them.

For a copy-ready LLM operating prompt, exact tool arguments, and the disable/enable/uninstall
verification sequence, see the [MCP plugin operations quick reference](mcp-plugin-operations.md).

See [Developer tools and MCP](../Tune/DeveloperTools/README.md) for the implementation map.
