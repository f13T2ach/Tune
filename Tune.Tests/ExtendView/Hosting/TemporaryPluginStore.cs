using System.IO;

namespace Tune.Tests.ExtendView.Hosting
{
    /// <summary>Creates an isolated temporary plugin store and removes it after a test.</summary>
    internal sealed class TemporaryPluginStore : IDisposable
    {
            public TemporaryPluginStore()
            {
                string name = "Tune.Tests." + Guid.NewGuid().ToString("N");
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
                        string candidate = Path.Combine(parent, name);
                        Directory.CreateDirectory(candidate);
                        Root = candidate;
                        Store = Path.Combine(Root, "store");
                        Bundled = Path.Combine(Root, "bundled");
                        return;
                    }
                    catch (UnauthorizedAccessException)
                    {
                    }
                    catch (DirectoryNotFoundException)
                    {
                    }
                }

                throw new IOException("No writable directory is available for plugin test fixtures.");
            }

            public string Root { get; } = string.Empty;

            public string Store { get; } = string.Empty;

            public string Bundled { get; } = string.Empty;

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Root))
                    Directory.Delete(Root, recursive: true);
            }
            catch
            {
                // A failed cleanup should not hide the assertion that failed first.
            }
        }
    }
}
