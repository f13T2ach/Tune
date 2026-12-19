using CommunityToolkit.Mvvm.ComponentModel;
using Tune.Engine.Effects;
using Tune.ExtendView.Contracts;

namespace Tune.Client.ExtendView
{
    /// <summary>
    /// Adapts the engine's output limiter into the small settings contract used by the loudness
    /// plugin. Persistence belongs here, not in the plugin or in the main view model.
    /// </summary>
    public partial class AudioOutputLimiterService : ObservableObject, IAudioOutputLimiter, IDisposable
    {
        private const double MinimumLimitDecibels = -60;
        private const double MaximumLimitDecibels = 0;

        private readonly IAudioEffectChain _chain;
        private bool _isSynchronizing;

        [ObservableProperty]
        private double _outputLimitDecibels;

        [ObservableProperty]
        private bool _isOutputLimited;

        public AudioOutputLimiterService(IAudioEffectChain chain)
        {
            _chain = chain ?? throw new ArgumentNullException(nameof(chain));

            _outputLimitDecibels = Math.Clamp(
                Tune.Local.TuneSettings.Default.OutputLimitDb,
                MinimumLimitDecibels,
                MaximumLimitDecibels);
            _isOutputLimited = Tune.Local.TuneSettings.Default.OutputLimitEnabled;

            _chain.OutputLimitDecibels = _outputLimitDecibels;
            _chain.IsOutputLimited = _isOutputLimited;
            _chain.PropertyChanged += OnChainPropertyChanged;
        }

        partial void OnOutputLimitDecibelsChanged(double value)
        {
            if (_isSynchronizing)
                return;

            double clamped = Math.Clamp(value, MinimumLimitDecibels, MaximumLimitDecibels);
            if (Math.Abs(clamped - value) > double.Epsilon)
            {
                OutputLimitDecibels = clamped;
                return;
            }

            if (Math.Abs(_chain.OutputLimitDecibels - clamped) > double.Epsilon)
                _chain.OutputLimitDecibels = clamped;

            Tune.Local.TuneSettings.Default.OutputLimitDb = clamped;
            Tune.Local.TuneSettings.Default.Save();
        }

        partial void OnIsOutputLimitedChanged(bool value)
        {
            if (_isSynchronizing)
                return;

            if (_chain.IsOutputLimited != value)
                _chain.IsOutputLimited = value;

            Tune.Local.TuneSettings.Default.OutputLimitEnabled = value;
            Tune.Local.TuneSettings.Default.Save();
        }

        private void OnChainPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            _isSynchronizing = true;

            try
            {
                if (e.PropertyName == nameof(IAudioEffectChain.OutputLimitDecibels))
                    OutputLimitDecibels = _chain.OutputLimitDecibels;
                else if (e.PropertyName == nameof(IAudioEffectChain.IsOutputLimited))
                    IsOutputLimited = _chain.IsOutputLimited;
            }
            finally
            {
                _isSynchronizing = false;
            }
        }

        public void Dispose()
        {
            _chain.PropertyChanged -= OnChainPropertyChanged;
        }
    }
}
