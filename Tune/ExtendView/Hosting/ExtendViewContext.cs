using Tune.ExtendView.Contracts;
using Tune.Analysis;

namespace Tune.ExtendView.Hosting
{
    /// <summary>The host-side implementation handed to each activated plugin.</summary>
    public sealed class ExtendViewContext : IExtendViewContext, IDisposable
    {
        private readonly IPluginNavigation? _navigation;
        private readonly IPluginNavigationFactory? _navigationFactory;
        private readonly IAudioAnalysisSessionFactory? _analysisFactory;
        private readonly IAudioAnalysisHost? _analysis;
        private readonly string? _scopedPluginId;
        private int _disposed;

        public ExtendViewContext(
            IAudioLevels levels,
            IAudioOutputLimiter outputLimiter,
            IPlaybackStatus playback,
            IPluginNavigationFactory? navigationFactory = null,
            IAudioAnalysisSessionFactory? analysisFactory = null)
        {
            Levels = levels ?? throw new ArgumentNullException(nameof(levels));
            OutputLimiter = outputLimiter ?? throw new ArgumentNullException(nameof(outputLimiter));
            Playback = playback ?? throw new ArgumentNullException(nameof(playback));
            _navigationFactory = navigationFactory;
            _analysisFactory = analysisFactory;
            _navigation = navigationFactory?.Create(string.Empty);
        }

        private ExtendViewContext(ExtendViewContext source, string pluginId, string? pluginDirectory)
        {
            Levels = source.Levels;
            OutputLimiter = source.OutputLimiter;
            Playback = source.Playback;
            _navigationFactory = source._navigationFactory;
            _analysisFactory = source._analysisFactory;
            _scopedPluginId = pluginId;
            PluginDirectory = pluginDirectory ?? source.PluginDirectory;
            _navigation = _navigationFactory?.Create(pluginId);
            _analysis = _analysisFactory?.CreateSession(pluginId, PluginDirectory);
        }

        public IAudioLevels Levels { get; }

        public IAudioOutputLimiter OutputLimiter { get; }

        public IPlaybackStatus Playback { get; }

        public IPluginNavigation Navigation => _navigation ?? NullPluginNavigation.Instance;

        public IAudioAnalysisHost Analysis => _analysis ?? NullAudioAnalysisHost.Instance;

        public string? PluginDirectory { get; }

        /// <summary>Gets a value indicating whether this context is scoped to one plugin activation.</summary>
        public bool IsPluginScoped => _scopedPluginId != null;

        /// <summary>Returns a context whose navigation can only address one plugin's application pages.</summary>
        public ExtendViewContext ForPlugin(string pluginId, string? pluginDirectory = null)
        {
            if (string.Equals(_scopedPluginId, pluginId, StringComparison.Ordinal))
                return this;
            if (_navigationFactory == null && _analysisFactory == null)
                return this;

            return new ExtendViewContext(this, pluginId, pluginDirectory);
        }

        /// <summary>Releases only the analysis session owned by this scoped context.</summary>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                (_analysis as IDisposable)?.Dispose();
        }
    }
}
