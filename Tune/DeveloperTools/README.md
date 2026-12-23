# Developer tools implementation map

This directory contains the host-side developer features described in
[the ExtendView plugin guide](../../docs/extendview-plugins.md).

- `DeveloperToolsOptionsStore.cs` persists debugging, MCP enabled, and MCP port in the single
  canonical file `%LOCALAPPDATA%\Tune\DeveloperTools\settings.json` using an in-place write. No
  sibling `.tmp` file or fallback location is used: if this file cannot be written, saving throws
  `DeveloperToolsSettingsException`, the in-memory/live settings remain unchanged, and the settings
  page shows the explicit path and permission error.
- `DeveloperToolsService.cs` is the single shared debug/MCP state. Settings UI and MCP both change
  the same properties, and `Changed` updates active WebView2 targets immediately.
- `UiDispatcher.cs` marshals MCP calls from Kestrel worker threads to Tune's WPF dispatcher.
- `Mcp/McpServerController.cs` owns the optional Kestrel listener. It binds `IPAddress.Loopback`
  only, starts/stops/restarts on option changes, reports startup errors without crashing Tune, and
  maps the official MCP SDK at `/mcp` using stateless Streamable HTTP.
- `Mcp/TuneMcpTools.cs` implements status, install/uninstall/enable/disable/reload, debug toggle,
  WebView target listing/open/inspect/evaluate/CDP forwarding, platform-page navigation, and exit.

The copy-ready LLM prompt and exact plugin lifecycle semantics are documented in
[`docs/mcp-plugin-operations.md`](../../docs/mcp-plugin-operations.md).

WebView2-specific runtime code lives in `../ExtendView/WebHosting`:

- `WebView2EnvironmentProvider` creates one browser environment shared by the controls of the
  current Tune process, gives every process a unique `Tune-WebView2-<pid>-<guid>` session profile
  directly inside the existing system temporary directory, retries failed environment creation
  with a fresh profile, and reports the installed Evergreen Runtime version. Startup diagnostics
  go to the per-user Tune `DeveloperTools\webview2.log`.
- `WebView2PluginRenderer` turns a validated web manifest into one ExView control and zero or more
  application-page controls. It is replaceable by a fake in headless tests.
- `WebView2PluginHost` maps a private virtual host to the installed package folder, injects the
  bootstrap script, forwards keys and state messages, and exposes developer/evaluation operations.
- `WebView2DebugService` tracks hosts, resolves the visible target, and dispatches debug methods on
  the WPF UI thread. Debug calls fail closed while the debug toggle is off.

The package lifecycle, persistence, and compatibility rules remain in `../ExtendView/Hosting`.
