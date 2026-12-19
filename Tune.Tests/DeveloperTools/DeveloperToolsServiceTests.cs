using System.IO;
using Tune.DeveloperTools;
using Xunit;

namespace Tune.Tests.DeveloperTools
{
    /// <summary>Checks persistence and validation of the single debug flag and loopback MCP endpoint.</summary>
    public class DeveloperToolsServiceTests
    {
        #region ==== Success ====

        /// <summary>Proves defaults keep debugging and MCP disabled on a fresh profile.</summary>
        [Fact]
        public void Construction_WithoutSettingsFile_StartsSafeAndDisabled()
        {
            using var temp = new TemporarySettingsDirectory();
            var service = new DeveloperToolsService(new DeveloperToolsOptionsStore(temp.FilePath));

            Assert.False(service.IsDebugEnabled);
            Assert.False(service.IsMcpEnabled);
            Assert.Equal(DeveloperToolsService.DefaultMcpPort, service.McpPort);
            Assert.Equal("http://127.0.0.1:37821/mcp", service.McpEndpoint);
        }

        /// <summary>Proves debug and MCP changes are persisted and raised for live consumers.</summary>
        [Fact]
        public void Changes_WhenSaved_AreReloadedByANewService()
        {
            using var temp = new TemporarySettingsDirectory();
            var store = new DeveloperToolsOptionsStore(temp.FilePath);
            var first = new DeveloperToolsService(store);
            int changed = 0;
            first.Changed += (_, _) => changed++;

            first.IsDebugEnabled = true;
            first.SetMcpConfiguration(true, 38999);

            Assert.Equal(2, changed);
            var second = new DeveloperToolsService(store);
            Assert.True(second.IsDebugEnabled);
            Assert.True(second.IsMcpEnabled);
            Assert.Equal(38999, second.McpPort);
            Assert.Equal("http://127.0.0.1:38999/mcp", second.McpEndpoint);
        }

        #endregion

        #region ==== Failure ====

        /// <summary>Proves invalid ports cannot be saved through the service.</summary>
        [Theory]
        [InlineData(0)]
        [InlineData(80)]
        [InlineData(70000)]
        public void McpPort_WithUnsafeValue_Throws(int port)
        {
            using var temp = new TemporarySettingsDirectory();
            var service = new DeveloperToolsService(new DeveloperToolsOptionsStore(temp.FilePath));

            Assert.Throws<ArgumentOutOfRangeException>(() => service.McpPort = port);
            Assert.Equal(DeveloperToolsService.DefaultMcpPort, service.McpPort);
        }

        #endregion

        private sealed class TemporarySettingsDirectory : IDisposable
        {
            public TemporarySettingsDirectory()
            {
                Root = Path.Combine(Path.GetTempPath(), "Tune.DevTools.Tests." + Guid.NewGuid().ToString("N"));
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
