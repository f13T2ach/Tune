# Developer tools implementation map

This directory contains the host-side developer features described in
[the ExtendView plugin guide](../../docs/extendview-plugins.md).

- `DeveloperToolsOptionsStore.cs` persists debugging, MCP enabled, and MCP port in
  `%LOCALAPPDATA%\Tune\DeveloperTools\settings.json` using an atomic temporary-file replacement.
- `DeveloperToolsService.cs` is the single shared debug/MCP state. Settings UI and MCP both change
  the same properties, and `Changed` updates active WebView2 targets immediately.
- `UiDispatcher.cs` marshals MCP calls from Kestrel worker threads to Tune's WPF dispatcher.
- `Mcp/McpServerController.cs` owns the optional Kestrel listener. It binds `IPAddress.Loopback`
  only, starts/stops/restarts on option changes, reports startup errors without crashing Tune, and
  maps the official MCP SDK at `/mcp` using stateless Streamable HTTP.
- `Mcp/TuneMcpTools.cs` implements status, install/uninstall/enable/disable/reload, debug toggle,
  WebView target listing/open/inspect/evaluate/CDP forwarding, platform-page navigation, and exit.

WebView2-specific runtime code lives in `../ExtendView/WebHosting`:

- `WebView2EnvironmentProvider` creates one shared per-user browser environment and reports the
  installed Evergreen Runtime version.
- `WebView2PluginRenderer` turns a validated web manifest into one ExView control and zero or more
  application-page controls. It is replaceable by a fake in headless tests.
- `WebView2PluginHost` maps a private virtual host to the installed package folder, injects the
  bootstrap script, forwards keys and state messages, and exposes developer/evaluation operations.
- `WebView2DebugService` tracks hosts, resolves the visible target, and dispatches debug methods on
  the WPF UI thread. Debug calls fail closed while the debug toggle is off.

The package lifecycle, persistence, and compatibility rules remain in `../ExtendView/Hosting`.
