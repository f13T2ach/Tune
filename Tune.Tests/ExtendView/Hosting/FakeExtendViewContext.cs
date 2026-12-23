using System.ComponentModel;
using System.Runtime.CompilerServices;
using Tune.ExtendView.Contracts;

namespace Tune.Tests.ExtendView.Hosting
{
    /// <summary>Provides minimal live contracts for loading real plugin packages in tests.</summary>
    internal sealed class FakeExtendViewContext : IExtendViewContext
    {
        public FakeLevels Levels { get; } = new();

        public FakeLimiter OutputLimiter { get; } = new();

        public FakePlayback Playback { get; } = new();

        IAudioLevels IExtendViewContext.Levels => Levels;

        IAudioOutputLimiter IExtendViewContext.OutputLimiter => OutputLimiter;

        IPlaybackStatus IExtendViewContext.Playback => Playback;
    }

    /// <summary>Stands in for the host metering adapter.</summary>
    internal sealed class FakeLevels : IAudioLevels
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        public double LeftLevel => -12;
        public double RightLevel => -10;
        public double LeftAverage => -20;
        public double RightAverage => -18;
        public double LeftPeak => -6;
        public double RightPeak => -5;
        public double LeftWindowPeak => -6;
        public double RightWindowPeak => -5;
        public bool IsClipping => false;
        public IReadOnlyList<float> SpectrumBands { get; } = new float[] { -10, -20, -30 };

        public void Raise([CallerMemberName] string? property = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
    }

    /// <summary>Stands in for the host output limiter adapter.</summary>
    internal sealed class FakeLimiter : IAudioOutputLimiter
    {
        private double _outputLimitDecibels = -3;
        private bool _isOutputLimited = true;

        public event PropertyChangedEventHandler? PropertyChanged;

        public double OutputLimitDecibels
        {
            get => _outputLimitDecibels;
            set
            {
                _outputLimitDecibels = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(OutputLimitDecibels)));
            }
        }

        public bool IsOutputLimited
        {
            get => _isOutputLimited;
            set
            {
                _isOutputLimited = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsOutputLimited)));
            }
        }
    }

    /// <summary>Stands in for the host playback state adapter.</summary>
    internal sealed class FakePlayback : IPlaybackStatus
    {
        private bool _isPlaying;
        private long _playlistRevision;

        public event PropertyChangedEventHandler? PropertyChanged;

        public bool IsPlaying
        {
            get => _isPlaying;
            set
            {
                _isPlaying = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsPlaying)));
            }
        }

        public long PlaylistRevision
        {
            get => _playlistRevision;
            set
            {
                _playlistRevision = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PlaylistRevision)));
            }
        }

        public string MusicPath { get; set; } = string.Empty;

        public long TrackRevision { get; set; }

        public string TrackTitle { get; set; } = string.Empty;

        public string TrackArtist { get; set; } = string.Empty;

        public string TrackFileName { get; set; } = string.Empty;

        public double PositionSeconds { get; set; }

        public double DurationSeconds { get; set; }
    }
}
