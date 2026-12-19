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
using Xunit;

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
                Root = Path.Combine(Path.GetTempPath(), "Tune.Mcp.Tests." + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(Root);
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
