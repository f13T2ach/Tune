using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using Tune.ExtendView.Contracts;
using Tune.ExtendView.Widgets;

namespace Tune.ExtendView.Hosting
{
    /// <summary>
    /// A collectible load context that reads plugin assemblies from memory. Keeping package files
    /// out of the loader's file mapping means an installed plugin can be removed from disk even
    /// while the runtime is still collecting its collectible context.
    /// </summary>
    internal sealed class PluginLoadContext : AssemblyLoadContext
    {
        private static readonly Assembly ContractAssembly = typeof(IExtendViewPlugin).Assembly;
        private static readonly Assembly WidgetAssembly = typeof(LampButton).Assembly;
        private readonly Dictionary<string, byte[]> _assemblies =
            new(StringComparer.OrdinalIgnoreCase);

        public PluginLoadContext(string pluginId, IEnumerable<string> assemblyPaths)
            : base("TuneExtendView:" + pluginId + ":" + Guid.NewGuid().ToString("N"), isCollectible: true)
        {
            foreach (string path in assemblyPaths)
            {
                try
                {
                    AssemblyName name = AssemblyName.GetAssemblyName(path);
                    if (!string.IsNullOrEmpty(name.Name) && !_assemblies.ContainsKey(name.Name))
                        _assemblies.Add(name.Name, File.ReadAllBytes(path));
                }
                catch (BadImageFormatException)
                {
                    // Native files are left for the runtime's normal probing rules.
                }
            }
        }

        public Assembly LoadEntryAssembly(string path) => LoadFromBytes(File.ReadAllBytes(path));

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (string.Equals(assemblyName.Name, ContractAssembly.GetName().Name, StringComparison.OrdinalIgnoreCase))
                return ContractAssembly;
            if (string.Equals(assemblyName.Name, WidgetAssembly.GetName().Name, StringComparison.OrdinalIgnoreCase))
                return WidgetAssembly;

            if (!string.IsNullOrEmpty(assemblyName.Name) &&
                _assemblies.TryGetValue(assemblyName.Name, out byte[]? bytes))
            {
                return LoadFromBytes(bytes);
            }

            return null;
        }

        private Assembly LoadFromBytes(byte[] bytes)
        {
            using var stream = new MemoryStream(bytes, writable: false);
            return LoadFromStream(stream);
        }
    }
}
