using System.IO;
using System.Text;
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

        /// <summary>
        /// Writes the single canonical settings file in place. No sibling temporary file or fallback
        /// location is used: if this exact file cannot be written, the caller gets an explicit error
        /// and the in-memory options are not changed.
        /// </summary>
        public void Save(DeveloperToolsOptions options)
        {
            string json = JsonSerializer.Serialize(options, JsonOptions);
            try
            {
                string directory = Path.GetDirectoryName(FilePath)!;
                Directory.CreateDirectory(directory);
                using var stream = new FileStream(FilePath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read);
                stream.SetLength(0);
                using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), leaveOpen: true);
                writer.Write(json);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException)
            {
                throw new DeveloperToolsSettingsException(
                    $"Could not save developer settings to '{FilePath}'. The change was not applied. Check write permission for this file and its directory. {ex.Message}",
                    FilePath,
                    ex);
            }
        }
    }

    /// <summary>Reports a failed write to Tune's one canonical developer-settings file.</summary>
    public sealed class DeveloperToolsSettingsException : IOException
    {
        public DeveloperToolsSettingsException(string message, string settingsPath, Exception innerException)
            : base(message, innerException)
        {
            SettingsPath = settingsPath;
        }

        /// <summary>Gets the single settings file that could not be written.</summary>
        public string SettingsPath { get; }
    }
}
