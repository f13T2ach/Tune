using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Tune.DeveloperTools;
using Tune.DeveloperTools.Mcp;
using Tune.ExtendView.Hosting;
using Tune.ExtendView.WebHosting;
using Tune.Tests.ExtendView;
using Tune.Tests.ExtendView.Hosting;
using Tune.Tests.Helpers;
using Xunit;

#pragma warning disable xUnit1051 // This test awaits MCP calls directly instead of analyzer-supplied tokens.

namespace Tune.Tests.DeveloperTools
{
    /// <summary>Starts the real loopback Streamable HTTP server and speaks MCP JSON-RPC to it.</summary>
    public class McpServerControllerTests
    {
        #region ==== Success ====

        /// <summary>Proves the enabled controller binds loopback and advertises the complete developer tool family.</summary>
        [Fact]
        public async Task ApplySettings_WhenEnabled_ServesInitializedMcpAndTuneTools()
        {
            using var temp = new TemporaryPluginStore();
            using var settings = new TemporarySettingsFile();
            int port = FindFreePort();
            var developer = new DeveloperToolsService(new DeveloperToolsOptionsStore(settings.FilePath));
            developer.SetMcpConfiguration(enabled: true, port);
            ExtendViewPluginManager manager = StaRunner.Run(() =>
                new ExtendViewPluginManager(temp.Store, Path.Combine(AppContext.BaseDirectory, "BundledPlugins"), new FakeExtendViewContext()));
            using var webDebug = new WebView2DebugService(developer);
            var tools = new TuneMcpTools(manager, developer, webDebug, new ImmediateDispatcher());
            await using var controller = new McpServerController(developer, tools);

            try
            {
                await controller.ApplySettingsAsync();

                Assert.True(controller.IsRunning, controller.StatusText);
                Assert.Equal(port, controller.RunningPort);
                Assert.Equal($"http://127.0.0.1:{port}/mcp", controller.RunningEndpoint);

                using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
                JsonElement initialize = await CallRpcAsync(client, port,
                    """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"Tune.Tests","version":"1.0"}}}""");
                Assert.Equal("2025-06-18", initialize.GetProperty("result").GetProperty("protocolVersion").GetString());

                JsonElement list = await CallRpcAsync(client, port,
                    """{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}""");
                string[] names = list.GetProperty("result").GetProperty("tools")
                    .EnumerateArray().Select(tool => tool.GetProperty("name").GetString()!).ToArray();
                foreach (string required in new[]
                         {
                             "tune_status", "plugins_list", "plugin_install", "plugin_uninstall", "plugin_enable",
                             "plugin_disable", "plugin_reload", "debug_set_enabled", "webview_list_targets",
                             "webview_open_devtools", "webview_inspect", "webview_evaluate", "webview_devtools_call",
                             "app_navigate_plugin_page", "app_navigate_host_page", "app_exit_plugin_page"
                         })
                {
                    Assert.Contains(required, names);
                }

                JsonElement status = await CallRpcAsync(client, port,
                    """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"tune_status","arguments":{}}}""");
                JsonElement statusResult = status.GetProperty("result");
                Assert.False(statusResult.TryGetProperty("isError", out JsonElement errorElement) && errorElement.GetBoolean());
                string statusJson = status.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!;
                using JsonDocument statusDocument = JsonDocument.Parse(statusJson);
                Assert.Equal(3, statusDocument.RootElement.GetProperty("pages").GetArrayLength());
                Assert.Equal(port, int.Parse(controller.RunningEndpoint.Split(':')[2].Split('/')[0]));
            }
            finally
            {
                await controller.DisposeAsync();
                StaRunner.Run(manager.Dispose);
            }
        }

        /// <summary>
        /// Drives the real MCP server over HTTP: install an archive at an explicit path, hide its page
        /// with plugin_disable, restore it with plugin_enable, then remove it with plugin_uninstall.
        /// </summary>
        [Fact]
        public async Task HttpTools_InstallAtPath_DisableEnableAndUninstall_UpdateStoreAndPages()
        {
            using var temp = new TemporaryPluginStore();
            using var settings = new TemporarySettingsFile();
            using var dispatcher = new StaDispatcher();
            int port = FindFreePort();
            var developer = new DeveloperToolsService(new DeveloperToolsOptionsStore(settings.FilePath));
            developer.SetMcpConfiguration(enabled: true, port);

            string externalDirectory = TestStorage.CreateDirectory("Tune.Mcp.External");
            string externalPackage = Path.Combine(externalDirectory, "from-agent.tuneplugin");
            string bundledPackage = Path.Combine(AppContext.BaseDirectory, "BundledPlugins", "tune.extendview.spectrum-1.0.0.tuneplugin");
            File.Copy(bundledPackage, externalPackage);
            const string pluginId = "tune.extendview.spectrum";
            string installedDirectory = Path.Combine(temp.Store, pluginId);

            ExtendViewPluginManager manager = await dispatcher.InvokeAsync(() =>
                new ExtendViewPluginManager(temp.Store, bundledDirectory: string.Empty, new FakeExtendViewContext()));
            using var webDebug = new WebView2DebugService(developer);
            var tools = new TuneMcpTools(manager, developer, webDebug, dispatcher);
            await using var controller = new McpServerController(developer, tools);

            try
            {
                await controller.ApplySettingsAsync();
                Assert.True(controller.IsRunning, controller.StatusText);
                using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };

                // A problem path should be a structured tool result, not a protocol failure.
                JsonElement missing = await CallToolAsync(client, port, "plugin_install",
                    new { packagePath = Path.Combine(externalDirectory, "missing.tuneplugin") }, id: 20);
                Assert.False(missing.GetProperty("succeeded").GetBoolean());
                Assert.Contains("not found", missing.GetProperty("message").GetString(), StringComparison.OrdinalIgnoreCase);

                JsonElement install = await CallToolAsync(client, port, "plugin_install",
                    new { packagePath = externalPackage }, id: 21);
                Assert.True(install.GetProperty("succeeded").GetBoolean(), install.ToString());
                Assert.Equal(pluginId, install.GetProperty("pluginId").GetString());
                Assert.True(File.Exists(Path.Combine(installedDirectory, "plugin.json")));
                Assert.Equal(1, (await ReadStatusAsync(client, port, id: 22)).GetProperty("pages").GetArrayLength());

                JsonElement installedList = await CallToolAsync(client, port, "plugins_list", new { }, id: 23);
                JsonElement installed = Assert.Single(installedList.EnumerateArray());
                Assert.Equal(pluginId, installed.GetProperty("id").GetString());
                Assert.True(installed.GetProperty("isEnabled").GetBoolean());
                Assert.True(installed.GetProperty("isLoaded").GetBoolean());

                JsonElement disable = await CallToolAsync(client, port, "plugin_disable",
                    new { pluginId }, id: 24);
                Assert.True(disable.GetProperty("succeeded").GetBoolean(), disable.ToString());
                Assert.True(File.Exists(Path.Combine(installedDirectory, ".disabled")));
                Assert.True(Directory.Exists(installedDirectory));
                JsonElement disabledList = await CallToolAsync(client, port, "plugins_list", new { }, id: 25);
                JsonElement disabled = Assert.Single(disabledList.EnumerateArray());
                Assert.False(disabled.GetProperty("isEnabled").GetBoolean());
                Assert.False(disabled.GetProperty("isLoaded").GetBoolean());
                Assert.Equal(0, (await ReadStatusAsync(client, port, id: 26)).GetProperty("pages").GetArrayLength());

                JsonElement enable = await CallToolAsync(client, port, "plugin_enable",
                    new { pluginId }, id: 27);
                Assert.True(enable.GetProperty("succeeded").GetBoolean(), enable.ToString());
                Assert.False(File.Exists(Path.Combine(installedDirectory, ".disabled")));
                JsonElement enabledList = await CallToolAsync(client, port, "plugins_list", new { }, id: 28);
                JsonElement enabled = Assert.Single(enabledList.EnumerateArray());
                Assert.True(enabled.GetProperty("isEnabled").GetBoolean());
                Assert.True(enabled.GetProperty("isLoaded").GetBoolean());
                Assert.Equal(1, (await ReadStatusAsync(client, port, id: 29)).GetProperty("pages").GetArrayLength());

                JsonElement uninstall = await CallToolAsync(client, port, "plugin_uninstall",
                    new { pluginId }, id: 30);
                Assert.True(uninstall.GetProperty("succeeded").GetBoolean(), uninstall.ToString());
                Assert.False(Directory.Exists(installedDirectory));
                JsonElement uninstalledList = await CallToolAsync(client, port, "plugins_list", new { }, id: 31);
                Assert.Empty(uninstalledList.EnumerateArray());
                Assert.Equal(0, (await ReadStatusAsync(client, port, id: 32)).GetProperty("pages").GetArrayLength());

                JsonElement disableMissing = await CallToolAsync(client, port, "plugin_disable",
                    new { pluginId }, id: 33);
                Assert.False(disableMissing.GetProperty("succeeded").GetBoolean());
            }
            finally
            {
                await controller.DisposeAsync();
                await dispatcher.InvokeAsync(() =>
                {
                    manager.Dispose();
                    return true;
                });
                try
                {
                    Directory.Delete(externalDirectory, recursive: true);
                }
                catch
                {
                }
            }
        }

        /// <summary>Proves the same MCP lifecycle path accepts a WebView2 .zip package and its application page.</summary>
        [Fact]
        public async Task HttpTools_InstallWebZipAtPath_DisableEnableAndUninstall()
        {
            using var temp = new TemporaryPluginStore();
            using var settings = new TemporarySettingsFile();
            using var dispatcher = new StaDispatcher();
            int port = FindFreePort();
            var developer = new DeveloperToolsService(new DeveloperToolsOptionsStore(settings.FilePath));
            developer.SetMcpConfiguration(enabled: true, port);

            string externalDirectory = TestStorage.CreateDirectory("Tune.Mcp.WebExternal");
            string externalPackage = Path.Combine(externalDirectory, "from-agent.zip");
            File.Copy(
                Path.Combine(AppContext.BaseDirectory, "SampleWebPlugins", "tune.web.livestage-1.0.0.zip"),
                externalPackage);
            const string pluginId = "tune.web.livestage";
            string installedDirectory = Path.Combine(temp.Store, pluginId);

            ExtendViewPluginManager manager = await dispatcher.InvokeAsync(() =>
                new ExtendViewPluginManager(
                    temp.Store,
                    bundledDirectory: string.Empty,
                    new FakeExtendViewContext(),
                    new FakeWebViewPluginRenderer()));
            using var webDebug = new WebView2DebugService(developer);
            var tools = new TuneMcpTools(manager, developer, webDebug, dispatcher);
            await using var controller = new McpServerController(developer, tools);

            try
            {
                await controller.ApplySettingsAsync();
                using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };

                JsonElement install = await CallToolAsync(client, port, "plugin_install",
                    new { packagePath = externalPackage }, id: 40);
                Assert.True(install.GetProperty("succeeded").GetBoolean(), install.ToString());
                Assert.Equal(pluginId, install.GetProperty("pluginId").GetString());
                JsonElement installed = Assert.Single(
                    (await CallToolAsync(client, port, "plugins_list", new { }, id: 41)).EnumerateArray());
                Assert.Equal("WebView2", installed.GetProperty("kind").GetString());
                Assert.True(installed.GetProperty("isLoaded").GetBoolean());
                JsonElement status = await ReadStatusAsync(client, port, id: 42);
                Assert.Equal(1, status.GetProperty("pages").GetArrayLength());
                Assert.Equal("console", status.GetProperty("pages")[0].GetProperty("applicationPages")[0].GetProperty("id").GetString());

                Assert.True((await CallToolAsync(client, port, "plugin_disable", new { pluginId }, id: 43))
                    .GetProperty("succeeded").GetBoolean());
                Assert.True(File.Exists(Path.Combine(installedDirectory, ".disabled")));
                Assert.Equal(0, (await ReadStatusAsync(client, port, id: 44)).GetProperty("pages").GetArrayLength());

                Assert.True((await CallToolAsync(client, port, "plugin_enable", new { pluginId }, id: 45))
                    .GetProperty("succeeded").GetBoolean());
                Assert.Equal(1, (await ReadStatusAsync(client, port, id: 46)).GetProperty("pages").GetArrayLength());

                Assert.True((await CallToolAsync(client, port, "plugin_uninstall", new { pluginId }, id: 47))
                    .GetProperty("succeeded").GetBoolean());
                Assert.False(Directory.Exists(installedDirectory));
                Assert.Empty((await CallToolAsync(client, port, "plugins_list", new { }, id: 48)).EnumerateArray());
            }
            finally
            {
                await controller.DisposeAsync();
                await dispatcher.InvokeAsync(() =>
                {
                    manager.Dispose();
                    return true;
                });
                try
                {
                    Directory.Delete(externalDirectory, recursive: true);
                }
                catch
                {
                }
            }
        }

        #endregion

        private static async Task<JsonElement> CallRpcAsync(HttpClient client, int port, string json)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{port}/mcp")
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
            request.Headers.TryAddWithoutValidation("Accept", "application/json, text/event-stream");
            using HttpResponseMessage response = await client.SendAsync(request);
            string body = await response.Content.ReadAsStringAsync();
            Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {body}");
            string data = body.Split('\n')
                .Select(line => line.TrimEnd('\r'))
                .First(line => line.StartsWith("data:", StringComparison.Ordinal))
                .Substring("data:".Length)
                .Trim();
            using JsonDocument document = JsonDocument.Parse(data);
            return document.RootElement.Clone();
        }

        private static async Task<JsonElement> CallToolAsync(
            HttpClient client,
            int port,
            string name,
            object arguments,
            int id)
        {
            string payload = JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                id,
                method = "tools/call",
                @params = new { name, arguments }
            });
            JsonElement response = await CallRpcAsync(client, port, payload);
            JsonElement result = response.GetProperty("result");
            Assert.False(
                result.TryGetProperty("isError", out JsonElement isError) && isError.GetBoolean(),
                result.ToString());
            string text = result.GetProperty("content")[0].GetProperty("text").GetString()!;
            using JsonDocument document = JsonDocument.Parse(text);
            return document.RootElement.Clone();
        }

        private static async Task<JsonElement> ReadStatusAsync(HttpClient client, int port, int id) =>
            await CallToolAsync(client, port, "tune_status", new { }, id);

        private static int FindFreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        private sealed class ImmediateDispatcher : IUiDispatcher
        {
            public Task<T> InvokeAsync<T>(Func<T> action) => Task.FromResult(action());
        }

        private sealed class TemporarySettingsFile : IDisposable
        {
            public TemporarySettingsFile()
            {
                Root = TestStorage.CreateDirectory("Tune.Mcp.Tests");
                FilePath = Path.Combine(Root, "settings.json");
            }

            public string Root { get; }

            public string FilePath { get; }

            public void Dispose()
            {
                try
                {
                    if (Directory.Exists(Root))
                        Directory.Delete(Root, recursive: true);
                }
                catch
                {
                }
            }
        }
    }
}
