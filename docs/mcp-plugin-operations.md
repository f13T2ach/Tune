# Tune MCP plugin operations — LLM quick reference

This is the concise operating contract for an LLM using Tune's embedded MCP server to manage
ExtendView plugins. Tune's default MCP endpoint is `http://127.0.0.1:37821/mcp` (Streamable HTTP,
loopback only). Enable **Settings > Developer tools > LLM support > Enable MCP server** in Tune or
confirm it is already running with the client.

## Tools and exact semantics

Call these tools through MCP `tools/call`. Every result's `content[0].text` is JSON text. Parse it
and check `succeeded` before continuing. For plugin install and lifecycle calls the JSON shape is:

```json
{ "succeeded": true, "message": "...", "pluginId": "tune.extendview.spectrum" }
```

| Tool | Arguments | What it does |
| --- | --- | --- |
| `plugins_list` | `{}` | Read the installed manifest IDs and `isEnabled` / `isLoaded` / `error` state. Always identify a plugin by its manifest **`id`**, never by the archive filename. |
| `plugin_install` | `{ "packagePath": "D:\\absolute\\path\\package.tuneplugin" }` or a `.zip` path | Installs from the specified **absolute local path on the machine running Tune**, validates it, copies it into Tune's per-user plugin store, and activates it immediately. Native binary packages use `.tuneplugin`; WebView2 packages use `.zip`. The manifest must match the extension. A duplicate ID is rejected until uninstalled; a missing/invalid path returns `succeeded: false`. |
| `plugin_disable` | `{ "pluginId": "tune.extendview.spectrum" }` | **Hides this page**: unloads the plugin's live ExtendView / application contribution, removes it from `tune_status.pages` and the pager, and persists a `.disabled` marker. Package files stay installed. If its application page was open, Tune returns to the previous host page. |
| `plugin_enable` | `{ "pluginId": "tune.extendview.spectrum" }` | **Undoes disable**: removes the `.disabled` marker, reloads the plugin from its installed files, and restores its ExtendView page. |
| `plugin_uninstall` | `{ "pluginId": "tune.extendview.spectrum" }` | Removes the live page/resources **and deletes the installed package directory**. Use only when the plugin should actually be removed; to merely hide a page use `plugin_disable`. |
| `plugin_reload` | `{ "pluginId": "..." }` | Unloads and reactivates one enabled plugin from its installed files (useful after updating its files). |
| `plugin_reload_all` | `{}` | Reloads every enabled plugin and reports each result. |
| `tune_status` | `{}` | Inspect current debug state and the active ExtendView pages/application pages (for example verify a disabled page is gone and an enabled page is back). |

All normal operation failures (missing file, wrong extension, duplicate ID, unknown plugin ID,
disabled reload, invalid manifest) are reported as JSON with `"succeeded": false` and a `message`.

## Safe operating sequence

1. Call `plugins_list` to learn the current state and the exact manifest IDs.
2. To install from a specified location, call:

   ```json
   {
     "name": "plugin_install",
     "arguments": {
       "packagePath": "D:\\Tune\\Tune\\SampleWebPlugins\\tune.web.livestage-1.0.0.zip"
     }
   }
   ```

   Check the returned `succeeded` and `pluginId`.
3. Verify with `plugins_list` (`isEnabled: true`, `isLoaded: true`) and `tune_status`
   (`pages` contains the page).
4. To hide the page without removing its files, call `plugin_disable` with the returned manifest
   ID. Verify `isEnabled: false`, `isLoaded: false` in `plugins_list`, absence from
   `tune_status.pages`, and that the package folder still exists.
5. To restore it, call `plugin_enable` with the same ID. Verify `isEnabled: true`,
   `isLoaded: true`, and that the page is back in `tune_status.pages`.
6. To actually remove it, call `plugin_uninstall` with the same ID. Verify it disappears from
   `plugins_list` and `tune_status.pages`. This deletes the installed package.

Example native package path:

```json
{ "packagePath": "D:\\Tune\\Tune\\BundledPlugins\\tune.extendview.spectrum-1.0.0.tuneplugin" }
```

Example WebView2 package path:

```json
{ "packagePath": "D:\\Tune\\Tune\\SampleWebPlugins\\tune.web.livestage-1.0.0.zip" }
```

## Rules for the LLM

- Use only the manifest `id` returned by `plugins_list` or `plugin_install` in lifecycle calls.
- `plugin_disable` means **hide this page, keep the package**; `plugin_uninstall` means **delete
  the installed package**. Do not uninstall when the user only asked to hide/disable a page.
- Paths passed to `plugin_install` are paths on the Tune machine, not URLs or plugin IDs. Prefer
  absolute paths. Both native `.tuneplugin` and WebView2 `.zip` packages are accepted, but their
  manifest type and suffix must agree.
- Lifecycle operations are live: Tune's UI updates immediately via its UI dispatcher and no
  restart is needed. Verify each step with `plugins_list` and `tune_status`.
- After installation, a plugin's pages may be opened with `app_navigate_plugin_page`; WebView2
  inspection/debugging tools require the single debugging toggle (`debug_set_enabled`) to be on.
- Never guess a plugin ID from a filename; if `plugins_list` is unavailable, report that the Tune
  MCP server is not reachable instead of inventing state.

## Copy-ready prompt for an LLM

```text
你是 Tune 的插件管理与开发助手。Tune 内嵌的 MCP 服务器默认地址为
http://127.0.0.1:37821/mcp（仅在 Tune 的“设置 → 开发工具 → LLM 支持”中启用后监听）。

请先阅读以下绝对路径的文档，再调用 MCP 工具：
- D:\Tune\docs\mcp-plugin-operations.md（工具参数、禁用/启用/卸载/安装的语义与验证步骤）
- D:\Tune\docs\extendview-plugins.md（插件包格式和运行模型）
- D:\Tune\docs\plugin-analysis.md（插件音频分析、NWaves STFT/iSTFT 与 ONNX 宿主接入）

操作规则：
1. 先用 plugins_list 读取已安装插件，并用返回的 manifest id（不是文件名）调用生命周期工具。
2. 安装指定位置插件用 plugin_install，参数 packagePath 必须是 Tune 所在机器上的绝对路径；
   原生包为 .tuneplugin，WebView2 包为 .zip。检查返回的 succeeded 和 pluginId。
3. 用户说“禁用（不显示此页）”时调用 plugin_disable：保留已安装包，只隐藏并卸载页面贡献。
4. 用户说“解除禁用/恢复”时调用 plugin_enable：重新加载并恢复页面。
5. 只有用户明确要删除插件时才调用 plugin_uninstall，因为它会删除已安装的包目录。
6. 每个操作后用 plugins_list 和 tune_status 验证状态；出错时把 succeeded:false 的 message
   原样报告，不要编造成功或插件状态。
```
