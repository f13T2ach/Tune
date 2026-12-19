using System.IO;

namespace Tune.Tests.ExtendView.Hosting
{
    /// <summary>Creates an isolated temporary plugin store and removes it after a test.</summary>
    internal sealed class TemporaryPluginStore : IDisposable
    {
        public TemporaryPluginStore()
        {
            Root = Path.Combine(Path.GetTempPath(), "Tune.Tests." + Guid.NewGuid().ToString("N"));
            Store = Path.Combine(Root, "store");
            Bundled = Path.Combine(Root, "bundled");
            Directory.CreateDirectory(Root);
        }

        public string Root { get; }

        public string Store { get; }

        public string Bundled { get; }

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
