using System.Windows;
using System.Windows.Threading;
using Tune.DeveloperTools;

namespace Tune.ExtendView.WebHosting
{
    /// <summary>A serializable snapshot of one live WebView2 plugin surface.</summary>
    public sealed record WebView2DebugTargetInfo(
        string TargetId,
        string PluginId,
        string PageId,
        string Title,
        bool IsApplicationPage,
        bool IsVisible,
        bool IsReady,
        string Url,
        string? RuntimeVersion,
        string? Error);

    /// <summary>
    /// Tracks every WebView2 plugin page and routes LLM/debug requests to the visible one. All
    /// operations marshal to the WPF dispatcher because CoreWebView2 is thread-affine.
    /// </summary>
    public sealed class WebView2DebugService : IDisposable
    {
        private readonly Dispatcher _dispatcher;
        private readonly DeveloperToolsService _developerTools;
        private readonly List<WebView2PluginHost> _targets = new();

        public WebView2DebugService(DeveloperToolsService developerTools)
        {
            _developerTools = developerTools ?? throw new ArgumentNullException(nameof(developerTools));
            _dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
            _developerTools.Changed += OnDeveloperToolsChanged;
        }

        /// <summary>Gets a value indicating whether F12 and debugger operations are allowed.</summary>
        public bool IsDebugEnabled => _developerTools.IsDebugEnabled;

        internal void Register(WebView2PluginHost target)
        {
            if (!_targets.Contains(target))
                _targets.Add(target);
        }

        internal void Unregister(WebView2PluginHost target) => _targets.Remove(target);

        /// <summary>Lists all WebView2 surfaces on the interface thread.</summary>
        public Task<IReadOnlyList<WebView2DebugTargetInfo>> GetTargetsAsync() =>
            RunOnUiAsync<IReadOnlyList<WebView2DebugTargetInfo>>(() =>
                Task.FromResult<IReadOnlyList<WebView2DebugTargetInfo>>(
                    _targets.Select(target => target.Snapshot()).ToArray()));

        /// <summary>Opens the browser developer tools for a target, or for the currently visible target.</summary>
        public Task<WebView2DebugTargetInfo> OpenDevToolsAsync(string? targetId = null) =>
            RunOnUiAsync(async () =>
            {
                WebView2PluginHost target = ResolveTarget(targetId);
                await target.OpenDevToolsAsync();
                return target.Snapshot();
            });

        /// <summary>Evaluates a JavaScript expression in the selected page and returns its value as JSON text.</summary>
        public Task<string> EvaluateAsync(string? targetId, string expression) =>
            RunOnUiAsync(() => ResolveTarget(targetId).EvaluateAsync(expression));

        /// <summary>Calls a Chrome DevTools Protocol method on the selected WebView2 target.</summary>
        public Task<string> CallDevToolsProtocolAsync(string? targetId, string method, string parametersJson = "{}") =>
            RunOnUiAsync(() => ResolveTarget(targetId).CallDevToolsProtocolAsync(method, parametersJson));

        private WebView2PluginHost ResolveTarget(string? targetId)
        {
            if (!_developerTools.IsDebugEnabled)
                throw new InvalidOperationException("Debugging is disabled. Enable debugging first.");

            WebView2PluginHost? target = null;
            if (!string.IsNullOrWhiteSpace(targetId))
            {
                target = _targets.FirstOrDefault(candidate =>
                    string.Equals(candidate.TargetId, targetId, StringComparison.Ordinal));
            }
            else
            {
                target = _targets.LastOrDefault(candidate => candidate.IsEffectivelyVisible)
                    ?? _targets.FirstOrDefault();
            }

            return target ?? throw new InvalidOperationException("No WebView2 plugin page is active.");
        }

        private void OnDeveloperToolsChanged(object? sender, EventArgs e)
        {
            void Apply()
            {
                foreach (WebView2PluginHost target in _targets.ToArray())
                    target.ApplyDebugState();
            }

            if (_dispatcher.CheckAccess())
                Apply();
            else
                _dispatcher.BeginInvoke(Apply);
        }

        private async Task<T> RunOnUiAsync<T>(Func<Task<T>> action)
        {
            if (_dispatcher.CheckAccess())
                return await action();

            return await await _dispatcher.InvokeAsync(action);
        }

        public void Dispose()
        {
            _developerTools.Changed -= OnDeveloperToolsChanged;
            _targets.Clear();
        }
    }
}
