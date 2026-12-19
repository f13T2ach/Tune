using System.IO;
using System.Text.Json;

namespace Tune.DeveloperTools
{
    /// <summary>The persisted developer-only options.</summary>
    public sealed class DeveloperToolsOptions
    {
        /// <summary>Gets or sets a value indicating whether F12 developer tools are enabled for WebView plugins.</summary>
        public bool DebugEnabled { get; set; }

        /// <summary>Gets or sets a value indicating whether the local MCP server should start.</summary>
        public bool McpEnabled { get; set; }

        /// <summary>Gets or sets the loopback TCP port used by the MCP server.</summary>
        public int McpPort { get; set; } = DeveloperToolsService.DefaultMcpPort;
    }

    /// <summary>Reads and atomically writes developer options below the per-user Tune data directory.</summary>
    public sealed class DeveloperToolsOptionsStore
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        public DeveloperToolsOptionsStore(string filePath)
        {
            FilePath = Path.GetFullPath(filePath);
        }

        /// <summary>Gets the settings file path.</summary>
        public string FilePath { get; }

        /// <summary>Gets the default per-user settings file path.</summary>
        public static string DefaultFilePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Tune",
            "DeveloperTools",
            "settings.json");

        /// <summary>Loads options, returning defaults when the file is absent or unreadable.</summary>
        public DeveloperToolsOptions Load()
        {
            try
            {
                if (!File.Exists(FilePath))
                    return new DeveloperToolsOptions();

                return JsonSerializer.Deserialize<DeveloperToolsOptions>(File.ReadAllText(FilePath), JsonOptions)
                    ?? new DeveloperToolsOptions();
            }
            catch
            {
                return new DeveloperToolsOptions();
            }
        }

        /// <summary>Writes options through a sibling temporary file so a crash cannot leave half a document.</summary>
        public void Save(DeveloperToolsOptions options)
        {
            string directory = Path.GetDirectoryName(FilePath)!;
            Directory.CreateDirectory(directory);
            string temporary = FilePath + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(options, JsonOptions));
            File.Move(temporary, FilePath, overwrite: true);
        }
    }
}
