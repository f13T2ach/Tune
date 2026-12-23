using System.IO;

namespace Tune.Tests.Helpers
{
    /// <summary>
    /// Creates fixture paths in the first writable location. Normal test runners use the OS temp
    /// directory; constrained sandboxes can fall back to the test output directory.
    /// </summary>
    internal static class TestStorage
    {
        private static readonly string Root = ChooseRoot();

        public static string CreateDirectory(string prefix)
        {
            string path = Path.Combine(Root, prefix + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }

        public static string CreateFilePath(string prefix, string extension) =>
            Path.Combine(Root, prefix + "-" + Guid.NewGuid().ToString("N") + extension);

        private static string ChooseRoot()
        {
            string[] parents =
            {
                Path.GetTempPath(),
                Path.Combine(AppContext.BaseDirectory, "test-temp"),
                Path.Combine(Directory.GetCurrentDirectory(), "test-temp")
            };
            foreach (string parent in parents.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    string candidate = Path.Combine(parent, "Tune.Tests." + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(candidate);
                    return candidate;
                }
                catch (UnauthorizedAccessException)
                {
                }
                catch (DirectoryNotFoundException)
                {
                }
            }

            throw new IOException("No writable directory is available for test fixtures.");
        }
    }
}
