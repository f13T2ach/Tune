using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Tune.DeveloperTools
{
    /// <summary>Owns the live debug toggle and MCP server options shared by settings, WebView2 and MCP.</summary>
    public sealed class DeveloperToolsService : ObservableObject
    {
        /// <summary>The default loopback MCP port.</summary>
        public const int DefaultMcpPort = 37821;

        private const int MinimumPort = 1024;
        private const int MaximumPort = 65535;
        private readonly DeveloperToolsOptionsStore _store;
        private bool _isDebugEnabled;
        private bool _isMcpEnabled;
        private int _mcpPort;

        public DeveloperToolsService(DeveloperToolsOptionsStore store)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            DeveloperToolsOptions options = _store.Load();
            _isDebugEnabled = options.DebugEnabled;
            _isMcpEnabled = options.McpEnabled;
            _mcpPort = IsValidPort(options.McpPort) ? options.McpPort : DefaultMcpPort;
        }

        /// <summary>Raised after the debug toggle or MCP endpoint options change.</summary>
        public event EventHandler? Changed;

        /// <summary>Gets or sets the single option that enables F12 developer tools for WebView plugins.</summary>
        public bool IsDebugEnabled
        {
            get => _isDebugEnabled;
            set
            {
                if (_isDebugEnabled == value)
                    return;

                SaveCandidate(options => options.DebugEnabled = value);
                _isDebugEnabled = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DebugStatusText));
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }

        /// <summary>Gets or sets a value indicating whether the embedded MCP server should run.</summary>
        public bool IsMcpEnabled
        {
            get => _isMcpEnabled;
            set
            {
                if (_isMcpEnabled == value)
                    return;

                SaveCandidate(options => options.McpEnabled = value);
                _isMcpEnabled = value;
                OnPropertyChanged();
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }

        /// <summary>Gets or sets the loopback TCP port used by the MCP server.</summary>
        public int McpPort
        {
            get => _mcpPort;
            set
            {
                if (!IsValidPort(value))
                    throw new ArgumentOutOfRangeException(nameof(value), $"The MCP port must be between {MinimumPort} and {MaximumPort}.");
                if (_mcpPort == value)
                    return;

                SaveCandidate(options => options.McpPort = value);
                _mcpPort = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(McpEndpoint));
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }

        /// <summary>Gets the Streamable HTTP endpoint an MCP client should connect to.</summary>
        public string McpEndpoint => $"http://127.0.0.1:{McpPort}/mcp";

        /// <summary>Gets a human-readable statement of the WebView developer-tools state.</summary>
        public string DebugStatusText => IsDebugEnabled
            ? "Debugging enabled · F12 opens developer tools for the current WebView plugin page"
            : "Debugging disabled";

        /// <summary>Validates and applies both MCP options with one persisted change.</summary>
        public void SetMcpConfiguration(bool enabled, int port)
        {
            if (!IsValidPort(port))
                throw new ArgumentOutOfRangeException(nameof(port), $"The MCP port must be between {MinimumPort} and {MaximumPort}.");

            bool changed = _isMcpEnabled != enabled || _mcpPort != port;
            if (!changed)
                return;

            // Persist first. A failed write leaves both the live state and listeners untouched.
            SaveCandidate(options =>
            {
                options.McpEnabled = enabled;
                options.McpPort = port;
            });
            _isMcpEnabled = enabled;
            _mcpPort = port;
            OnPropertyChanged(nameof(IsMcpEnabled));
            OnPropertyChanged(nameof(McpPort));
            OnPropertyChanged(nameof(McpEndpoint));
            Changed?.Invoke(this, EventArgs.Empty);
        }

        private void SaveCandidate(Action<DeveloperToolsOptions> change)
        {
            var options = new DeveloperToolsOptions
            {
                DebugEnabled = _isDebugEnabled,
                McpEnabled = _isMcpEnabled,
                McpPort = _mcpPort
            };
            change(options);
            _store.Save(options);
        }

        private static bool IsValidPort(int port) => port is >= MinimumPort and <= MaximumPort;
    }
}
