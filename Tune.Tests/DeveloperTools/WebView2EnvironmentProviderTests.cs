using System.IO;
using Tune.ExtendView.WebHosting;
using Xunit;

namespace Tune.Tests.DeveloperTools
{
    /// <summary>Verifies that WebView2 browser profiles cannot collide between Tune processes.</summary>
    public class WebView2EnvironmentProviderTests
    {
        #region ==== Success ====

        /// <summary>Each provider owns a fresh prefixed session directory directly below the existing temp root.</summary>
        [Fact]
        public void UserDataFolder_ForSeparateProviders_UsesDistinctProcessSessions()
        {
            using var first = new WebView2EnvironmentProvider();
            using var second = new WebView2EnvironmentProvider();

            Assert.NotEqual(first.UserDataFolder, second.UserDataFolder);
            Assert.Equal(
                Path.TrimEndingDirectorySeparator(Path.GetDirectoryName(first.UserDataFolder)!),
                Path.TrimEndingDirectorySeparator(first.RootDataFolder),
                ignoreCase: true);
            Assert.StartsWith(
                $"Tune-WebView2-{Environment.ProcessId}-",
                Path.GetFileName(first.UserDataFolder),
                StringComparison.Ordinal);
            Assert.False(Directory.Exists(first.UserDataFolder));
        }

        #endregion
    }
}
