using System.IO;
using Microsoft.ML.OnnxRuntime;
using NAudio.Wave;
using Tune.ExtendView.Contracts;

namespace Tune.Analysis
{
    /// <summary>Creates one analysis boundary scoped to a plugin activation.</summary>
    public interface IAudioAnalysisSessionFactory
    {
        /// <summary>Creates the analysis facade owned by one loaded plugin.</summary>
        IAudioAnalysisHost CreateSession(string pluginId, string? pluginDirectory);
    }

    /// <summary>
    /// Tune's host service for music decoding, NWaves transforms, and ONNX Runtime inference.
    /// Plugin packages only see <see cref="IAudioAnalysisHost"/> and its plain data contracts.
    /// </summary>
    public sealed class AudioAnalysisService : IAudioAnalysisSessionFactory, IDisposable
    {
        private readonly AnalysisTaskQueue _queue;
        private int _disposed;

        public AudioAnalysisService()
            : this(new AnalysisTaskQueue())
        {
        }

        internal AudioAnalysisService(AnalysisTaskQueue queue)
        {
            _queue = queue ?? throw new ArgumentNullException(nameof(queue));
        }

        public IAudioAnalysisHost CreateSession(string pluginId, string? pluginDirectory)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            return new PluginAudioAnalysisHost(this, pluginId, pluginDirectory);
        }

        internal Task<T> ScheduleAsync<T>(Func<CancellationToken, T> work, CancellationToken cancellationToken) =>
            _queue.RunAsync(work, cancellationToken);

        internal DecodedMusic DecodeMusic(string musicFilePath, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!File.Exists(musicFilePath))
                throw new FileNotFoundException("The music file does not exist.", musicFilePath);

            using var reader = new AudioFileReader(musicFilePath);
            int sampleRate = reader.WaveFormat.SampleRate;
            int channels = reader.WaveFormat.Channels;
            if (sampleRate <= 0 || channels <= 0)
                throw new InvalidDataException("The music file has an unsupported audio format.");

            var mono = new List<float>(4096);
            var buffer = new float[Math.Max(channels * 4096, 4096)];
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int read = reader.Read(buffer.AsSpan());
                if (read <= 0)
                    break;

                int frames = read / channels;
                for (int frame = 0; frame < frames; frame++)
                {
                    float sum = 0f;
                    int start = frame * channels;
                    for (int channel = 0; channel < channels; channel++)
                        sum += buffer[start + channel];
                    mono.Add(sum / channels);
                }
            }

            if (mono.Count == 0)
                throw new InvalidDataException("The music file contains no decodable samples.");

            cancellationToken.ThrowIfCancellationRequested();
            return new DecodedMusic(musicFilePath, sampleRate, channels, mono.ToArray());
        }

        internal OnnxModelData LoadOnnxModel(
            string modelPath,
            byte[]? modelBytes,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string displayName = modelBytes == null ? Path.GetFileName(modelPath) : "onnx-memory-model";
            if (modelBytes == null && !File.Exists(modelPath))
                throw new FileNotFoundException("The ONNX model file does not exist.", modelPath);
            if (modelBytes is { Length: 0 })
                throw new ArgumentException("The ONNX model payload may not be empty.", nameof(modelBytes));
            InferenceSession? session = null;

            try
            {
                using var options = new Microsoft.ML.OnnxRuntime.SessionOptions
                {
                    GraphOptimizationLevel = Microsoft.ML.OnnxRuntime.GraphOptimizationLevel.ORT_ENABLE_ALL,
                    ExecutionMode = Microsoft.ML.OnnxRuntime.ExecutionMode.ORT_SEQUENTIAL,
                    IntraOpNumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4),
                    InterOpNumThreads = 1,
                    EnableMemoryPattern = true,
                    EnableCpuMemArena = true
                };

                session = modelBytes == null
                    ? new Microsoft.ML.OnnxRuntime.InferenceSession(modelPath, options)
                    : new Microsoft.ML.OnnxRuntime.InferenceSession(modelBytes, options);
                cancellationToken.ThrowIfCancellationRequested();

                OnnxTensorInfo[] inputs = Describe(session.InputMetadata, session.InputNames);
                OnnxTensorInfo[] outputs = Describe(session.OutputMetadata, session.OutputNames);
                var data = new OnnxModelData(session, displayName, inputs, outputs);
                session = null;
                return data;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                throw new InvalidDataException(
                    $"ONNX model '{displayName}' could not be loaded: {ex.Message}",
                    ex);
            }
            finally
            {
                session?.Dispose();
            }
        }

        private static OnnxTensorInfo[] Describe(
            IReadOnlyDictionary<string, Microsoft.ML.OnnxRuntime.NodeMetadata> metadata,
            IReadOnlyList<string> order)
        {
            var result = new List<OnnxTensorInfo>(order.Count);
            foreach (string name in order)
            {
                if (!metadata.TryGetValue(name, out Microsoft.ML.OnnxRuntime.NodeMetadata? node))
                    continue;
                if (!node.IsTensor)
                    throw new NotSupportedException(
                        $"ONNX value '{name}' is not a dense tensor. Only tensor inputs and outputs are supported.");

                int[] dimensions = node.Dimensions?.ToArray() ?? Array.Empty<int>();
                string[] symbolic = node.SymbolicDimensions?
                    .Select(symbol => symbol ?? string.Empty)
                    .ToArray() ?? Array.Empty<string>();
                result.Add(new OnnxTensorInfo(
                    name,
                    MapElementType(node.ElementDataType, name),
                    Array.AsReadOnly(dimensions),
                    Array.AsReadOnly(symbolic)));
            }

            return result.ToArray();
        }

        private static OnnxTensorElementType MapElementType(
            Microsoft.ML.OnnxRuntime.Tensors.TensorElementType type,
            string name) => type switch
        {
            Microsoft.ML.OnnxRuntime.Tensors.TensorElementType.Float => OnnxTensorElementType.Float,
            Microsoft.ML.OnnxRuntime.Tensors.TensorElementType.Double => OnnxTensorElementType.Double,
            Microsoft.ML.OnnxRuntime.Tensors.TensorElementType.Int32 => OnnxTensorElementType.Int32,
            Microsoft.ML.OnnxRuntime.Tensors.TensorElementType.Int64 => OnnxTensorElementType.Int64,
            Microsoft.ML.OnnxRuntime.Tensors.TensorElementType.Bool => OnnxTensorElementType.Boolean,
            Microsoft.ML.OnnxRuntime.Tensors.TensorElementType.String => OnnxTensorElementType.String,
            _ => throw new NotSupportedException(
                $"ONNX tensor '{name}' uses unsupported element type {type}.")
        };

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                _queue.Dispose();
        }
    }

    internal sealed record DecodedMusic(string FilePath, int SampleRate, int Channels, float[] MonoSamples)
    {
        public int SampleCount => MonoSamples.Length;
        public TimeSpan Duration => TimeSpan.FromSeconds((double)SampleCount / SampleRate);
    }

    /// <summary>Plugin-visible facade that keeps all resources owned by one activation scope.</summary>
    internal sealed class PluginAudioAnalysisHost : IAudioAnalysisHost, IDisposable
    {
        private readonly AudioAnalysisService _service;
        private readonly string _pluginId;
        private readonly string? _pluginDirectory;
        private readonly List<IDisposable> _resources = new();
        private readonly CancellationTokenSource _cancellation = new();
        private int _disposed;

        public PluginAudioAnalysisHost(AudioAnalysisService service, string pluginId, string? pluginDirectory)
        {
            _service = service ?? throw new ArgumentNullException(nameof(service));
            _pluginId = pluginId ?? throw new ArgumentNullException(nameof(pluginId));
            _pluginDirectory = string.IsNullOrWhiteSpace(pluginDirectory)
                ? null
                : Path.GetFullPath(pluginDirectory);
        }

        public async Task<IAttachedMusic> AttachMusicAsync(
            string musicFilePath,
            CancellationToken cancellationToken = default)
        {
            string resolvedPath = ResolveMusicPath(musicFilePath);
            DecodedMusic decoded = await ScheduleAsync(
                token => _service.DecodeMusic(resolvedPath, token),
                cancellationToken).ConfigureAwait(false);

            var attachment = new AttachedMusic(this, decoded);
            try
            {
                return Track(attachment);
            }
            catch
            {
                attachment.Dispose();
                throw;
            }
        }

        public async Task<IOnnxModel> OpenOnnxModelAsync(
            string modelPath,
            CancellationToken cancellationToken = default)
        {
            string resolvedPath = ResolveModelPath(modelPath);
            OnnxModelData data = await ScheduleAsync(
                token => _service.LoadOnnxModel(resolvedPath, modelBytes: null, token),
                cancellationToken).ConfigureAwait(false);

            return TrackModel(data);
        }

        public async Task<IOnnxModel> OpenOnnxModelAsync(
            ReadOnlyMemory<byte> modelBytes,
            CancellationToken cancellationToken = default)
        {
            if (modelBytes.IsEmpty)
                throw new ArgumentException("The ONNX model payload may not be empty.", nameof(modelBytes));
            byte[] copy = modelBytes.ToArray();
            OnnxModelData data = await ScheduleAsync(
                token => _service.LoadOnnxModel("memory.onnx", copy, token),
                cancellationToken).ConfigureAwait(false);

            return TrackModel(data);
        }

        public Task<StftResult> StftAsync(
            ReadOnlyMemory<float> monoSamples,
            StftOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            float[] copy = monoSamples.ToArray();
            return ScheduleAsync(token => NwavesStft.Forward(copy, 0, options, token), cancellationToken);
        }

        internal Task<StftResult> StftAsync(
            float[] monoSamples,
            int sampleRate,
            StftOptions? options,
            CancellationToken cancellationToken) =>
            ScheduleAsync(token => NwavesStft.Forward(monoSamples, sampleRate, options, token), cancellationToken);

        public Task<float[]> IstftAsync(StftResult spectrogram, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(spectrogram);
            return ScheduleAsync(token => NwavesStft.Inverse(spectrogram, token), cancellationToken);
        }

        public Task<OnnxInferenceResult> RunOnnxAsync(
            IOnnxModel model,
            IReadOnlyDictionary<string, OnnxTensor> inputs,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(model);
            ArgumentNullException.ThrowIfNull(inputs);
            ThrowIfDisposed();
            return model.RunAsync(inputs, cancellationToken);
        }

        internal async Task<T> ScheduleAsync<T>(Func<CancellationToken, T> work, CancellationToken cancellationToken)
        {
            ThrowIfDisposed();
            using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                _cancellation.Token);
            return await _service.ScheduleAsync(work, linked.Token).ConfigureAwait(false);
        }

        internal void Forget(IDisposable resource)
        {
            lock (_resources)
                _resources.Remove(resource);
        }

        internal void ThrowIfDisposed()
        {
            if (Volatile.Read(ref _disposed) != 0)
                throw new ObjectDisposedException(nameof(PluginAudioAnalysisHost));
        }

        private IOnnxModel TrackModel(OnnxModelData data)
        {
            var model = new OnnxModel(this, data);
            try
            {
                return Track(model);
            }
            catch
            {
                model.Dispose();
                throw;
            }
        }

        private T Track<T>(T resource) where T : IDisposable
        {
            lock (_resources)
            {
                if (Volatile.Read(ref _disposed) != 0)
                    throw new ObjectDisposedException(nameof(PluginAudioAnalysisHost));
                _resources.Add(resource);
                return resource;
            }
        }

        private string ResolveMusicPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("A music file path is required.", nameof(path));
            string candidate = Path.IsPathRooted(path) || _pluginDirectory == null
                ? path
                : Path.Combine(_pluginDirectory, path);
            return Path.GetFullPath(candidate);
        }

        private string ResolveModelPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("An ONNX model path is required.", nameof(path));
            string candidate = Path.IsPathRooted(path) || _pluginDirectory == null
                ? path
                : Path.Combine(_pluginDirectory, path);
            return Path.GetFullPath(candidate);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            try
            {
                _cancellation.Cancel();
            }
            catch
            {
                // Cancellation is best effort during plugin unload.
            }

            IDisposable[] owned;
            lock (_resources)
            {
                owned = _resources.ToArray();
                _resources.Clear();
            }

            foreach (IDisposable resource in owned)
            {
                try
                {
                    resource.Dispose();
                }
                catch
                {
                    // One leaking plugin resource must not block disposal of the other resources.
                }
            }
        }
    }
}
