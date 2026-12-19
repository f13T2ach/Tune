using Tune.ExtendView.Contracts;

namespace Tune.ExtendView.Hosting
{
    /// <summary>The host-side implementation handed to each activated plugin.</summary>
    public sealed class ExtendViewContext : IExtendViewContext
    {
        private readonly IPluginNavigation? _navigation;
        private readonly IPluginNavigationFactory? _navigationFactory;
        private readonly string? _scopedPluginId;

        public ExtendViewContext(
            IAudioLevels levels,
            IAudioOutputLimiter outputLimiter,
            IPlaybackStatus playback,
            IPluginNavigationFactory? navigationFactory = null)
        {
            Levels = levels ?? throw new ArgumentNullException(nameof(levels));
            OutputLimiter = outputLimiter ?? throw new ArgumentNullException(nameof(outputLimiter));
            Playback = playback ?? throw new ArgumentNullException(nameof(playback));
            _navigationFactory = navigationFactory;
            _navigation = navigationFactory?.Create(string.Empty);
        }

        private ExtendViewContext(ExtendViewContext source, string pluginId)
        {
            Levels = source.Levels;
            OutputLimiter = source.OutputLimiter;
            Playback = source.Playback;
            _navigationFactory = source._navigationFactory;
            _scopedPluginId = pluginId;
            _navigation = _navigationFactory?.Create(pluginId);
        }

        public IAudioLevels Levels { get; }

        public IAudioOutputLimiter OutputLimiter { get; }

        public IPlaybackStatus Playback { get; }

        public IPluginNavigation Navigation => _navigation ?? NullPluginNavigation.Instance;

        /// <summary>Returns a context whose navigation can only address one plugin's application pages.</summary>
        public IExtendViewContext ForPlugin(string pluginId)
        {
            if (_navigationFactory == null || string.Equals(_scopedPluginId, pluginId, StringComparison.Ordinal))
                return this;

            return new ExtendViewContext(this, pluginId);
        }
    }
}
