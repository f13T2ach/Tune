using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Tune.ExtendView.Contracts;
using Tune.ExtendView.Hosting;
using Tune.Models.Messages;

namespace Tune.ExtendView.WebHosting
{
    /// <summary>
    /// One self-contained WebView2 plugin surface. It serves only files from the installed package
    /// through a private virtual host, bridges host state with web messages, and owns its browser.
    /// </summary>
    public sealed class WebView2PluginHost : UserControl, IDisposable
    {
        private const string BootstrapScript = """
            (() => {
              const post = (type, extra) => window.chrome.webview.postMessage(Object.assign({ source: 'tune-plugin', type }, extra || {}));
              window.tuneHost = {
                requestState: () => post('requestState'),
                navigate: (pageId) => post('navigate', { pageId }),
                exit: () => post('exit'),
                openDevTools: () => post('openDevTools')
              };
              window.addEventListener('keydown', event => {
                if (event.key === 'Escape') post('key', { key: 'Escape' });
                if (event.key === 'F12' || event.code === 'F12') {
                  event.preventDefault();
                  post('key', { key: 'F12' });
                }
              }, true);
              post('ready');
            })();
            """;

        private readonly ExtendViewManifest _manifest;
        private readonly string _packageDirectory;
        private readonly IExtendViewContext _context;
        private readonly WebView2EnvironmentProvider _environments;
        private readonly WebView2DebugService _debug;
        private readonly DeveloperTools.DeveloperToolsService _developerTools;
        private readonly WebView2AnalysisBridge _analysisBridge;
        private readonly Grid _root = new();
        private readonly WebView2 _browser = new();
        private readonly TextBlock _errorText = new();
        private Task? _initialization;
        private bool _isReady;
        private bool _disposed;
        private string _url = string.Empty;
        private string? _runtimeVersion;
        private string? _errorMessage;
        private string _startupStage = "runtime";

        public WebView2PluginHost(
            ExtendViewManifest manifest,
            string pageId,
            string title,
            bool isApplicationPage,
            string entry,
            string packageDirectory,
            IExtendViewContext context,
            WebView2EnvironmentProvider environments,
            WebView2DebugService debug,
            DeveloperTools.DeveloperToolsService developerTools)
        {
            _manifest = manifest;
            _packageDirectory = packageDirectory;
            _context = context;
            _environments = environments;
            _debug = debug;
            _developerTools = developerTools;
            _analysisBridge = new WebView2AnalysisBridge(context.Analysis, context.Playback, packageDirectory);
            PageId = pageId;
            Title = title;
            IsApplicationPage = isApplicationPage;
            Entry = entry;
            TargetId = manifest.Id + "::" + pageId;

            _errorText.Foreground = Brushes.White;
            _errorText.FontSize = 22;
            _errorText.TextWrapping = TextWrapping.Wrap;
            _errorText.Margin = new Thickness(24);
            _errorText.TextAlignment = TextAlignment.Center;
            _errorText.Visibility = Visibility.Collapsed;
            _browser.DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 12, 15, 20);

            _root.Background = new SolidColorBrush(Color.FromRgb(12, 15, 20));
            _root.Children.Add(_browser);
            _root.Children.Add(_errorText);
            Content = _root;

            Loaded += OnLoaded;
            _context.Levels.PropertyChanged += OnContextPropertyChanged;
            _context.OutputLimiter.PropertyChanged += OnContextPropertyChanged;
            _context.Playback.PropertyChanged += OnContextPropertyChanged;
            _debug.Register(this);
        }

        public string TargetId { get; }

        public string PageId { get; }

        public string Title { get; }

        public bool IsApplicationPage { get; }

        public string Entry { get; }

        public string PluginId => _manifest.Id;

        public bool IsEffectivelyVisible => !_disposed && IsVisible && IsLoaded && _browser.Visibility == Visibility.Visible;

        public WebView2DebugTargetInfo Snapshot() => new(
            TargetId,
            _manifest.Id,
            PageId,
            Title,
            IsApplicationPage,
            IsEffectivelyVisible,
            _isReady,
            _url,
            _runtimeVersion,
            _errorMessage);

        public Task EnsureReadyAsync()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _initialization ??= InitializeAsync();
            return _initialization;
        }

        /// <summary>Applies the single debug toggle to the CoreWebView2 developer-tools switch.</summary>
        internal void ApplyDebugState()
        {
            if (_disposed || !_isReady || _browser.CoreWebView2 == null)
                return;

            _browser.CoreWebView2.Settings.AreDevToolsEnabled = _developerTools.IsDebugEnabled;
            _browser.CoreWebView2.Settings.AreDefaultContextMenusEnabled = _developerTools.IsDebugEnabled;
        }

        internal async Task OpenDevToolsAsync()
        {
            if (!_developerTools.IsDebugEnabled)
                throw new InvalidOperationException("Debugging is disabled. Enable debugging first.");

            await EnsureReadyAsync();
            ApplyDebugState();
            _browser.CoreWebView2.OpenDevToolsWindow();
        }

        internal async Task<string> EvaluateAsync(string expression)
        {
            if (string.IsNullOrWhiteSpace(expression))
                throw new ArgumentException("A JavaScript expression is required.", nameof(expression));

            await EnsureReadyAsync();
            return await _browser.CoreWebView2.ExecuteScriptAsync(expression);
        }

        internal async Task<string> CallDevToolsProtocolAsync(string method, string parametersJson)
        {
            if (string.IsNullOrWhiteSpace(method))
                throw new ArgumentException("A CDP method name is required.", nameof(method));

            using JsonDocument parameters = JsonDocument.Parse(string.IsNullOrWhiteSpace(parametersJson) ? "{}" : parametersJson);
            await EnsureReadyAsync();
            return await _browser.CoreWebView2.CallDevToolsProtocolMethodAsync(method, parameters.RootElement.GetRawText());
        }

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            try
            {
                await EnsureReadyAsync();
            }
            catch
            {
                // InitializeAsync already turned the failure into the page-local error message.
            }
        }

        private async Task InitializeAsync()
        {
            try
            {
                _startupStage = "runtime";
                _runtimeVersion = _environments.GetRuntimeVersion();
                _startupStage = "environment";
                CoreWebView2Environment environment = await _environments.GetAsync();
                if (_disposed)
                    return;

                _startupStage = "browser-control";
                await _browser.EnsureCoreWebView2Async(environment);
                if (_disposed)
                    return;

                _startupStage = "configuration";
                CoreWebView2 core = _browser.CoreWebView2;
                core.Settings.IsStatusBarEnabled = false;
                core.Settings.IsWebMessageEnabled = true;
                core.Settings.AreDefaultScriptDialogsEnabled = false;
                ApplyDebugState();

                string virtualHost = "plugin-" + SanitizeHostLabel(_manifest.Id) + ".tune.local";
                core.SetVirtualHostNameToFolderMapping(
                    virtualHost,
                    Path.GetFullPath(_packageDirectory),
                    CoreWebView2HostResourceAccessKind.DenyCors);
                core.WebMessageReceived += OnWebMessageReceived;
                core.NavigationCompleted += OnNavigationCompleted;
                await core.AddScriptToExecuteOnDocumentCreatedAsync(BootstrapScript);
                if (_disposed)
                    return;

                _startupStage = "navigation";
                _url = BuildEntryUrl(virtualHost, Entry);
                core.Navigate(_url);
            }
            catch (Exception ex)
            {
                _environments.LogFailure(_startupStage, _environments.UserDataFolder, 1, ex);
                _errorMessage = ex.GetBaseException().Message;
                if (!string.IsNullOrWhiteSpace(_environments.RootSelectionDiagnostics))
                    _errorMessage += Environment.NewLine + _environments.RootSelectionDiagnostics;
                ShowError(_errorMessage);
                throw;
            }
        }

        private static string SanitizeHostLabel(string value)
        {
            char[] characters = value.ToLowerInvariant().Select(character =>
                char.IsAsciiLetterOrDigit(character) || character == '-' ? character : '-').ToArray();
            return new string(characters).Trim('-');
        }

        private static string BuildEntryUrl(string virtualHost, string entry)
        {
            string path = string.Join("/", entry.Split('/').Select(Uri.EscapeDataString));
            return $"https://{virtualHost}/{path}";
        }

        private void ShowError(string message)
        {
            _isReady = false;
            _browser.Visibility = Visibility.Collapsed;
            _errorText.Text = "WebView2 plugin could not start\n" + message;
            _errorText.Visibility = Visibility.Visible;
        }

        private void OnContextPropertyChanged(object? sender, PropertyChangedEventArgs e) => PostState();

        private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            try
            {
                using JsonDocument document = JsonDocument.Parse(e.WebMessageAsJson);
                JsonElement root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object ||
                    !root.TryGetProperty("source", out JsonElement source) ||
                    source.GetString() != "tune-plugin")
                {
                    return;
                }

                string? type = root.TryGetProperty("type", out JsonElement typeElement) ? typeElement.GetString() : null;
                switch (type)
                {
                    case "ready":
                    case "requestState":
                        PostState();
                        break;
                    case "navigate":
                        string? requestedPage = root.TryGetProperty("pageId", out JsonElement pageElement)
                            ? pageElement.GetString()
                            : null;
                        if (requestedPage != null &&
                            _manifest.Web?.ApplicationPages.Any(page => string.Equals(page.Id, requestedPage, StringComparison.Ordinal)) == true)
                        {
                            WeakReferenceMessenger.Default.Send(new PluginApplicationNavigationMessage(_manifest.Id, requestedPage));
                        }
                        break;
                    case "exit":
                        if (IsApplicationPage)
                            WeakReferenceMessenger.Default.Send(new PluginApplicationExitMessage(_manifest.Id));
                        break;
                    case "openDevTools":
                        _ = OpenDevToolsFromMessageAsync();
                        break;
                    case "analysis":
                        _ = HandleAnalysisMessageAsync(root.Clone());
                        break;
                    case "key":
                        string? key = root.TryGetProperty("key", out JsonElement keyElement) ? keyElement.GetString() : null;
                        if (key == "Escape" && IsApplicationPage)
                            WeakReferenceMessenger.Default.Send(new PluginApplicationExitMessage(_manifest.Id));
                        else if (key == "F12")
                            _ = OpenDevToolsFromMessageAsync();
                        break;
                }
            }
            catch (JsonException)
            {
                // Ignore malformed messages from page scripts.
            }
        }

        private async Task HandleAnalysisMessageAsync(JsonElement message)
        {
            string response;
            try
            {
                response = await _analysisBridge.HandleAsync(message);
            }
            catch
            {
                return;
            }

            void Send()
            {
                if (_disposed || _browser.CoreWebView2 == null)
                    return;
                try
                {
                    _browser.CoreWebView2.PostWebMessageAsJson(response);
                }
                catch
                {
                    // The page can be navigating or closing while host work completes.
                }
            }

            if (Dispatcher.CheckAccess())
                Send();
            else
                await Dispatcher.InvokeAsync(Send);
        }

        private async Task OpenDevToolsFromMessageAsync()
        {
            try
            {
                await OpenDevToolsAsync();
            }
            catch
            {
                // F12 and bridge requests are ignored while debugging is disabled or startup failed.
            }
        }

        private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            if (e.IsSuccess)
            {
                _isReady = true;
                PostState();
            }
        }

        private void PostState()
        {
            if (_disposed || !_isReady || _browser.CoreWebView2 == null)
                return;

            try
            {
                IAudioLevels levels = _context.Levels;
                string json = JsonSerializer.Serialize(new
                {
                    source = "tune-host",
                    type = "state",
                    payload = new
                    {
                        pluginId = _manifest.Id,
                        pageId = PageId,
                        playback = new
                        {
                            isPlaying = _context.Playback.IsPlaying,
                            playlistRevision = _context.Playback.PlaylistRevision,
                            trackRevision = _context.Playback.TrackRevision,
                            hasTrack = !string.IsNullOrWhiteSpace(_context.Playback.MusicPath),
                            title = _context.Playback.TrackTitle,
                            artist = _context.Playback.TrackArtist,
                            fileName = _context.Playback.TrackFileName,
                            positionSeconds = _context.Playback.PositionSeconds,
                            durationSeconds = _context.Playback.DurationSeconds
                        },
                        levels = new
                        {
                            leftLevel = levels.LeftLevel,
                            rightLevel = levels.RightLevel,
                            leftAverage = levels.LeftAverage,
                            rightAverage = levels.RightAverage,
                            leftPeak = levels.LeftPeak,
                            rightPeak = levels.RightPeak,
                            leftWindowPeak = levels.LeftWindowPeak,
                            rightWindowPeak = levels.RightWindowPeak,
                            isClipping = levels.IsClipping,
                            spectrumBands = levels.SpectrumBands
                        },
                        limiter = new
                        {
                            isOutputLimited = _context.OutputLimiter.IsOutputLimited,
                            outputLimitDecibels = _context.OutputLimiter.OutputLimitDecibels
                        }
                    }
                });
                _browser.CoreWebView2.PostWebMessageAsJson(json);
            }
            catch
            {
                // The browser may be closing while a final audio notification arrives.
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            _isReady = false;
            _analysisBridge.Dispose();
            _context.Levels.PropertyChanged -= OnContextPropertyChanged;
            _context.OutputLimiter.PropertyChanged -= OnContextPropertyChanged;
            _context.Playback.PropertyChanged -= OnContextPropertyChanged;
            _debug.Unregister(this);

            if (_browser.CoreWebView2 != null)
            {
                _browser.CoreWebView2.WebMessageReceived -= OnWebMessageReceived;
                _browser.CoreWebView2.NavigationCompleted -= OnNavigationCompleted;
            }

            _browser.Dispose();
        }
    }
}
