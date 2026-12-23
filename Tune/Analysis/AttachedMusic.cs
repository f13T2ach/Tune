using Tune.ExtendView.Contracts;

namespace Tune.Analysis
{
    /// <summary>Decoded PCM and host-bound analysis methods for one attached music file.</summary>
    internal sealed class AttachedMusic : IAttachedMusic
    {
        private readonly PluginAudioAnalysisHost _host;
        private readonly DecodedMusic _decoded;
        private int _disposed;

        public AttachedMusic(PluginAudioAnalysisHost host, DecodedMusic decoded)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            _decoded = decoded ?? throw new ArgumentNullException(nameof(decoded));
        }

        public string FilePath
        {
            get
            {
                ThrowIfDisposed();
                return _decoded.FilePath;
            }
        }

        public int SampleRate
        {
            get
            {
                ThrowIfDisposed();
                return _decoded.SampleRate;
            }
        }

        public int Channels
        {
            get
            {
                ThrowIfDisposed();
                return _decoded.Channels;
            }
        }

        public TimeSpan Duration
        {
            get
            {
                ThrowIfDisposed();
                return _decoded.Duration;
            }
        }

        public int SampleCount
        {
            get
            {
                ThrowIfDisposed();
                return _decoded.SampleCount;
            }
        }

        public ReadOnlyMemory<float> MonoSamples
        {
            get
            {
                ThrowIfDisposed();
                return _decoded.MonoSamples.AsMemory();
            }
        }

        public Task<StftResult> StftAsync(StftOptions? options = null, CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();
            return _host.StftAsync(_decoded.MonoSamples, _decoded.SampleRate, options, cancellationToken);
        }

        public Task<float[]> IstftAsync(StftResult spectrogram, CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();
            return _host.IstftAsync(spectrogram, cancellationToken);
        }

        public Task<OnnxInferenceResult> InferAsync(
            IOnnxModel model,
            IReadOnlyDictionary<string, OnnxTensor> inputs,
            CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();
            ArgumentNullException.ThrowIfNull(model);
            ArgumentNullException.ThrowIfNull(inputs);
            return model.RunAsync(inputs, cancellationToken);
        }

        private void ThrowIfDisposed()
        {
            if (Volatile.Read(ref _disposed) != 0)
                throw new ObjectDisposedException(nameof(AttachedMusic));
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                _host.Forget(this);
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
