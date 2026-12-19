using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;

namespace Tune.DeveloperTools.Mcp
{
    /// <summary>
    /// Hosts the optional loopback Streamable HTTP MCP endpoint inside Tune and applies saved
    /// enable/port changes without restarting the player.
    /// </summary>
    public sealed class McpServerController : ObservableObject, IAsyncDisposable
    {
        private readonly DeveloperToolsService _options;
        private readonly TuneMcpTools _tools;
        private readonly SemaphoreSlim _gate = new(1, 1);
        private WebApplication? _application;
        private int? _runningPort;
        private bool _isRunning;
        private bool _disposed;
        private string? _lastError;

        public McpServerController(DeveloperToolsService options, TuneMcpTools tools)
        {
            _options = options;
            _tools = tools;
            _options.Changed += OnOptionsChanged;
        }

        /// <summary>Raised after the MCP server starts, stops, or fails to bind.</summary>
        public event EventHandler? StateChanged;

        /// <summary>Gets a value indicating whether the HTTP endpoint is accepting requests.</summary>
        public bool IsRunning
        {
            get => _isRunning;
            private set => SetProperty(ref _isRunning, value);
        }

        /// <summary>Gets the port currently bound, or null while stopped.</summary>
        public int? RunningPort
        {
            get => _runningPort;
            private set
            {
                if (SetProperty(ref _runningPort, value))
                    OnPropertyChanged(nameof(RunningEndpoint));
            }
        }

        /// <summary>Gets the endpoint of the running server or the configured endpoint while stopped.</summary>
        public string RunningEndpoint => RunningPort.HasValue
            ? $"http://127.0.0.1:{RunningPort.Value}/mcp"
            : _options.McpEndpoint;

        /// <summary>Gets the most recent startup error, or null when the last apply succeeded.</summary>
        public string? LastError
        {
            get => _lastError;
            private set
            {
                if (SetProperty(ref _lastError, value))
                    OnPropertyChanged(nameof(StatusText));
            }
        }

        /// <summary>Gets a concise status line for the settings page.</summary>
        public string StatusText => IsRunning
            ? "MCP server running · " + RunningEndpoint
            : LastError != null ? "MCP server error · " + LastError : "MCP server stopped";

        /// <summary>Applies persisted options or settings changes, restarting Kestrel when required.</summary>
        public async Task ApplySettingsAsync()
        {
            await _gate.WaitAsync();
            try
            {
                if (_disposed)
                    return;

                bool wanted = _options.IsMcpEnabled;
                int wantedPort = _options.McpPort;
                if (_application != null && wanted && RunningPort == wantedPort)
                    return;

                if (_application != null)
                    await StopCoreAsync();

                if (!wanted)
                {
                    LastError = null;
                    RaiseStateChanged();
                    return;
                }

                await StartCoreAsync(wantedPort);
                RaiseStateChanged();
            }
            finally
            {
                _gate.Release();
            }
        }

        private async Task StartCoreAsync(int port)
        {
            WebApplication? application = null;
            try
            {
                WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
                builder.Logging.ClearProviders();
                builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, port));
                builder.Services
                    .AddMcpServer()
                    .WithHttpTransport(options => options.Stateless = true)
                    .WithTools(_tools);

                application = builder.Build();
                application.MapMcp("/mcp");
                await application.StartAsync();

                _application = application;
                RunningPort = port;
                LastError = null;
                IsRunning = true;
            }
            catch (Exception ex)
            {
                LastError = ex.GetBaseException().Message;
                IsRunning = false;
                RunningPort = null;

                if (application != null)
                    await application.DisposeAsync();
            }
        }

        private async Task StopCoreAsync()
        {
            WebApplication? application = _application;
            _application = null;
            IsRunning = false;
            RunningPort = null;

            if (application == null)
                return;

            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                await application.StopAsync(timeout.Token);
            }
            catch
            {
                // The listener is disposed below even if graceful shutdown timed out.
            }

            await application.DisposeAsync();
        }

        private void OnOptionsChanged(object? sender, EventArgs e) => _ = ApplySettingsAsync();

        private void RaiseStateChanged() => StateChanged?.Invoke(this, EventArgs.Empty);

        public async ValueTask DisposeAsync()
        {
            if (_disposed)
                return;

            _disposed = true;
            _options.Changed -= OnOptionsChanged;
            await _gate.WaitAsync();
            try
            {
                await StopCoreAsync();
            }
            finally
            {
                _gate.Release();
                _gate.Dispose();
            }
        }
    }
}
