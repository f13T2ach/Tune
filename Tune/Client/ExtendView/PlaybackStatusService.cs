using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Tune.Client.Controllers;
using Tune.ExtendView.Contracts;

namespace Tune.Client.ExtendView
{
    /// <summary>
    /// Publishes a data-only snapshot of the loaded track and playback clock without exposing
    /// the player, music model, playlist objects, or controllers across the plugin boundary.
    /// </summary>
    public partial class PlaybackStatusService : ObservableObject, IPlaybackStatus, IDisposable
    {
        private readonly PlayerController _player;
        private readonly ListController _list;
        private readonly MusicPlaybackController _musicPlayback;

        [ObservableProperty]
        private bool _isPlaying;

        [ObservableProperty]
        private long _playlistRevision;

        [ObservableProperty]
        private string _musicPath = string.Empty;

        [ObservableProperty]
        private long _trackRevision;

        [ObservableProperty]
        private string _trackTitle = string.Empty;

        [ObservableProperty]
        private string _trackArtist = string.Empty;

        [ObservableProperty]
        private string _trackFileName = string.Empty;

        [ObservableProperty]
        private double _positionSeconds;

        [ObservableProperty]
        private double _durationSeconds;

        public PlaybackStatusService(
            PlayerController player,
            ListController list,
            MusicPlaybackController musicPlayback)
        {
            _player = player ?? throw new ArgumentNullException(nameof(player));
            _list = list ?? throw new ArgumentNullException(nameof(list));
            _musicPlayback = musicPlayback ?? throw new ArgumentNullException(nameof(musicPlayback));

            _isPlaying = _player.IsPlaying;
            _positionSeconds = _player.CurrentSeconds;
            _durationSeconds = _player.TotalSeconds;
            SyncTrack();
            _player.PropertyChanged += OnPlayerPropertyChanged;
            _list.PropertyChanged += OnListPropertyChanged;
            _musicPlayback.PropertyChanged += OnMusicPlaybackPropertyChanged;
        }

        private void OnPlayerPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(PlayerController.IsPlaying):
                    IsPlaying = _player.IsPlaying;
                    break;
                case nameof(PlayerController.CurrentSeconds):
                    PositionSeconds = _player.CurrentSeconds;
                    break;
                case nameof(PlayerController.TotalSeconds):
                    DurationSeconds = _player.TotalSeconds;
                    break;
            }
        }

        private void OnListPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(ListController.CurrentPlaylist))
                PlaylistRevision++;
        }

        private void OnMusicPlaybackPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(MusicPlaybackController.CurrentMusic))
                return;

            TrackRevision++;
            SyncTrack();
            PositionSeconds = _player.CurrentSeconds;
            DurationSeconds = _player.TotalSeconds;
        }

        private void SyncTrack()
        {
            var music = _musicPlayback.CurrentMusic;
            if (music == null || music.isEmpty)
            {
                MusicPath = string.Empty;
                TrackTitle = string.Empty;
                TrackArtist = string.Empty;
                TrackFileName = string.Empty;
                return;
            }

            MusicPath = music.MusicPath ?? string.Empty;
            TrackTitle = music.Metadata?.Title ?? string.Empty;
            TrackArtist = music.Metadata?.Artist ?? string.Empty;
            TrackFileName = string.IsNullOrWhiteSpace(MusicPath)
                ? string.Empty
                : System.IO.Path.GetFileName(MusicPath);
        }

        public void Dispose()
        {
            _player.PropertyChanged -= OnPlayerPropertyChanged;
            _list.PropertyChanged -= OnListPropertyChanged;
            _musicPlayback.PropertyChanged -= OnMusicPlaybackPropertyChanged;
        }
    }
}
