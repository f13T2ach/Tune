using System.ComponentModel;

namespace Tune.ExtendView.Contracts
{
    /// <summary>
    /// The complete set of host capabilities offered to plugins. It deliberately contains data
    /// contracts only: no controllers, view models, windows, or engine types leak across the boundary.
    /// </summary>
    public interface IExtendViewContext
    {
        /// <summary>Gets the live levels and spectrum bands of the audio output.</summary>
        IAudioLevels Levels { get; }

        /// <summary>Gets the output limiter settings shown by the loudness plugin.</summary>
        IAudioOutputLimiter OutputLimiter { get; }

        /// <summary>Gets the playback state needed by animated plugins.</summary>
        IPlaybackStatus Playback { get; }

        /// <summary>Gets navigation limited to the application pages owned by this plugin.</summary>
        IPluginNavigation Navigation => NullPluginNavigation.Instance;

        /// <summary>Gets the host-owned music, DSP, and ONNX analysis boundary for this plugin.</summary>
        IAudioAnalysisHost Analysis => NullAudioAnalysisHost.Instance;

        /// <summary>Gets the installed package directory for this plugin activation, when hosted by Tune.</summary>
        string? PluginDirectory => null;
    }

    /// <summary>The read-only metering data a plugin may render.</summary>
    public interface IAudioLevels : INotifyPropertyChanged
    {
        /// <summary>Gets the smoothed peak level of the left channel in decibels.</summary>
        double LeftLevel { get; }

        /// <summary>Gets the smoothed peak level of the right channel in decibels.</summary>
        double RightLevel { get; }

        /// <summary>Gets the smoothed loudness of the left channel in decibels.</summary>
        double LeftAverage { get; }

        /// <summary>Gets the smoothed loudness of the right channel in decibels.</summary>
        double RightAverage { get; }

        /// <summary>Gets the rolling left-channel peak in decibels.</summary>
        double LeftPeak { get; }

        /// <summary>Gets the rolling right-channel peak in decibels.</summary>
        double RightPeak { get; }

        /// <summary>Gets the loudest left sample of the last metering window in decibels.</summary>
        double LeftWindowPeak { get; }

        /// <summary>Gets the loudest right sample of the last metering window in decibels.</summary>
        double RightWindowPeak { get; }

        /// <summary>Gets a value indicating whether the last window went above full scale.</summary>
        bool IsClipping { get; }

        /// <summary>Gets the current level of every spectrum band in decibels, low to high.</summary>
        IReadOnlyList<float> SpectrumBands { get; }
    }

    /// <summary>The output limiter controls exposed as a replaceable UI capability.</summary>
    public interface IAudioOutputLimiter : INotifyPropertyChanged
    {
        /// <summary>Gets or sets the output ceiling in decibels, between -60 and 0.</summary>
        double OutputLimitDecibels { get; set; }

        /// <summary>Gets or sets a value indicating whether the output limiter is active.</summary>
        bool IsOutputLimited { get; set; }
    }

    /// <summary>A small, implementation-neutral view of what the player is doing.</summary>
    public interface IPlaybackStatus : INotifyPropertyChanged
    {
        /// <summary>Gets a value indicating whether audio is currently playing.</summary>
        bool IsPlaying { get; }

        /// <summary>Gets a number that changes whenever another playlist becomes current.</summary>
        long PlaylistRevision { get; }

        /// <summary>Gets the path of the track currently loaded by Tune, or an empty string when none is loaded.</summary>
        string MusicPath { get; }

        /// <summary>Gets a number that increases when the loaded track changes.</summary>
        long TrackRevision { get; }

        /// <summary>Gets the title metadata of the loaded track, or an empty string when unavailable.</summary>
        string TrackTitle { get; }

        /// <summary>Gets the artist metadata of the loaded track, or an empty string when unavailable.</summary>
        string TrackArtist { get; }

        /// <summary>Gets the file name of the loaded track, or an empty string when none is loaded.</summary>
        string TrackFileName { get; }

        /// <summary>Gets the current playback position in seconds.</summary>
        double PositionSeconds { get; }

        /// <summary>Gets the duration reported by the playback engine in seconds.</summary>
        double DurationSeconds { get; }
    }

    /// <summary>Lets a plugin ask the shell to mount or leave one of its own application pages.</summary>
    public interface IPluginNavigation
    {
        /// <summary>Opens one of the calling plugin's application pages in the main application area.</summary>
        void OpenApplicationPage(string pageId);

        /// <summary>Leaves plugin application navigation and restores the host page that was showing.</summary>
        void ExitApplicationPage();
    }

    /// <summary>The safe default used when a host does not provide plugin navigation.</summary>
    public sealed class NullPluginNavigation : IPluginNavigation
    {
        /// <summary>The shared no-op instance.</summary>
        public static NullPluginNavigation Instance { get; } = new();

        private NullPluginNavigation()
        {
        }

        public void OpenApplicationPage(string pageId)
        {
        }

        public void ExitApplicationPage()
        {
        }
    }
}
