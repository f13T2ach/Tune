using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Tune.Client.Controllers;
using Tune.ExtendView.Contracts;

namespace Tune.Client.ExtendView
{
    /// <summary>
    /// Publishes the two playback facts animated plugins need without exposing the player, playlist
    /// objects, or list controller across the plugin boundary.
    /// </summary>
    public partial class PlaybackStatusService : ObservableObject, IPlaybackStatus, IDisposable
    {
        private readonly PlayerController _player;
        private readonly ListController _list;

        [ObservableProperty]
        private bool _isPlaying;

        [ObservableProperty]
        private long _playlistRevision;

        public PlaybackStatusService(PlayerController player, ListController list)
        {
            _player = player ?? throw new ArgumentNullException(nameof(player));
            _list = list ?? throw new ArgumentNullException(nameof(list));

            _isPlaying = _player.IsPlaying;
            _player.PropertyChanged += OnPlayerPropertyChanged;
            _list.PropertyChanged += OnListPropertyChanged;
        }

        private void OnPlayerPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(PlayerController.IsPlaying))
                IsPlaying = _player.IsPlaying;
        }

        private void OnListPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(ListController.CurrentPlaylist))
                PlaylistRevision++;
        }

        public void Dispose()
        {
            _player.PropertyChanged -= OnPlayerPropertyChanged;
            _list.PropertyChanged -= OnListPropertyChanged;
        }
    }
}
