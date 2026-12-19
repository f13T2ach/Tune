using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using Tune.ExtendView.Contracts;

namespace Tune.Plugins.JogWheel
{
    /// <summary>
    /// Animates the wheel from render frames. It subscribes to its own frame source and only keeps
    /// the weak data contract supplied by the host context.
    /// </summary>
    public sealed class WheelPresenter : INotifyPropertyChanged, IDisposable
    {
        private readonly IPlaybackStatus _playback;
        private readonly WheelRotation _rotation = new();
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private long _playlistRevision;
        private TimeSpan _last;
        private bool _isListening;

        public WheelPresenter(IPlaybackStatus playback)
        {
            _playback = playback ?? throw new ArgumentNullException(nameof(playback));
            _playlistRevision = _playback.PlaylistRevision;
            _last = _clock.Elapsed;

            CompositionTarget.Rendering += OnRendering;
            _isListening = true;
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        /// <summary>Gets the angle to draw, from 0 up to 360 degrees.</summary>
        public double Angle => _rotation.Angle;

        /// <summary>Gets how many full turns the wheel has made since the playlist was chosen.</summary>
        public int Turns => _rotation.Turns;

        private void OnRendering(object? sender, EventArgs e)
        {
            TimeSpan now = _clock.Elapsed;
            TimeSpan elapsed = now - _last;
            _last = now;

            if (_playback.PlaylistRevision != _playlistRevision)
            {
                _playlistRevision = _playback.PlaylistRevision;
                _rotation.Reset();
                OnPropertyChanged(nameof(Angle));
                OnPropertyChanged(nameof(Turns));
                return;
            }

            if (!_rotation.Advance(elapsed, _playback.IsPlaying))
                return;

            OnPropertyChanged(nameof(Angle));
            OnPropertyChanged(nameof(Turns));
        }

        private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

        public void Dispose()
        {
            if (!_isListening)
                return;

            CompositionTarget.Rendering -= OnRendering;
            _isListening = false;
            PropertyChanged = null;
        }
    }
}
