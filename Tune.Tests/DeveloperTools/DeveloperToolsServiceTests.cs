using System.IO;
using Tune.DeveloperTools;
using Tune.Tests.Helpers;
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
            Assert.Equal(temp.FilePath, store.FilePath);
            Assert.Equal(new[] { temp.FilePath }, Directory.GetFiles(temp.Root).ToArray());
            Assert.False(File.Exists(temp.FilePath + ".tmp"));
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

        /// <summary>A failed write is explicit and leaves both live state and listeners unchanged; no fallback file is created.</summary>
        [Fact]
        public void Save_WhenCanonicalFileCannotBeWritten_ThrowsAndDoesNotApplyOrCreateSecondConfig()
        {
            using var temp = new TemporarySettingsDirectory();
            string blocker = Path.Combine(temp.Root, "not-a-directory");
            File.WriteAllText(blocker, "blocker");
            string impossiblePath = Path.Combine(blocker, "settings.json");
            var service = new DeveloperToolsService(new DeveloperToolsOptionsStore(impossiblePath));
            int changed = 0;
            service.Changed += (_, _) => changed++;

            DeveloperToolsSettingsException error = Assert.Throws<DeveloperToolsSettingsException>(
                () => service.SetMcpConfiguration(true, 38999));

            Assert.Equal(impossiblePath, error.SettingsPath);
            Assert.Contains(impossiblePath, error.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("not applied", error.Message, StringComparison.OrdinalIgnoreCase);
            Assert.False(service.IsMcpEnabled);
            Assert.Equal(DeveloperToolsService.DefaultMcpPort, service.McpPort);
            Assert.Equal(0, changed);
            Assert.True(File.Exists(blocker));
            Assert.Equal(new[] { blocker }, Directory.GetFiles(temp.Root).ToArray());
            Assert.Throws<DeveloperToolsSettingsException>(() => service.IsDebugEnabled = true);
            Assert.False(service.IsDebugEnabled);
        }

        #endregion

        private sealed class TemporarySettingsDirectory : IDisposable
        {
            public TemporarySettingsDirectory()
            {
                Root = TestStorage.CreateDirectory("Tune.DevTools.Tests");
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
