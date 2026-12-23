using System.Collections.ObjectModel;

namespace Tune.ExtendView.Contracts
{
    /// <summary>
    /// Host-owned audio analysis boundary for plugins. Plugins pass file paths or raw samples and
    /// receive plain data contracts; they never receive Tune music models, NAudio streams, ONNX
    /// Runtime sessions, or DSP implementation types.
    /// </summary>
    public interface IAudioAnalysisHost
    {
        /// <summary>Decodes a music file into a host-owned mono analysis buffer.</summary>
        /// <param name="musicFilePath">Path to a music file supported by Tune's audio reader.</param>
        /// <param name="cancellationToken">Cancels the pending decode.</param>
        Task<IAttachedMusic> AttachMusicAsync(string musicFilePath, CancellationToken cancellationToken = default);

        /// <summary>Opens an ONNX model from a path, resolved relative to the plugin package when needed.</summary>
        Task<IOnnxModel> OpenOnnxModelAsync(string modelPath, CancellationToken cancellationToken = default);

        /// <summary>Opens an ONNX model from an in-memory model payload, such as an embedded resource.</summary>
        Task<IOnnxModel> OpenOnnxModelAsync(ReadOnlyMemory<byte> modelBytes, CancellationToken cancellationToken = default);

        /// <summary>Computes a short-time Fourier transform with the host's NWaves wrapper.</summary>
        Task<StftResult> StftAsync(ReadOnlyMemory<float> monoSamples, StftOptions? options = null, CancellationToken cancellationToken = default);

        /// <summary>Reconstructs mono samples from a host-produced STFT result with NWaves inverse STFT.</summary>
        Task<float[]> IstftAsync(StftResult spectrogram, CancellationToken cancellationToken = default);

        /// <summary>Runs one model on the host task stack with the supplied named inputs.</summary>
        Task<OnnxInferenceResult> RunOnnxAsync(
            IOnnxModel model,
            IReadOnlyDictionary<string, OnnxTensor> inputs,
            CancellationToken cancellationToken = default);
    }

    /// <summary>A decoded music file owned by one plugin activation scope.</summary>
    public interface IAttachedMusic : IDisposable, IAsyncDisposable
    {
        /// <summary>Gets the file path passed to <see cref="IAudioAnalysisHost.AttachMusicAsync"/>.</summary>
        string FilePath { get; }

        /// <summary>Gets the source sample rate in hertz.</summary>
        int SampleRate { get; }

        /// <summary>Gets the number of interleaved channels in the source file.</summary>
        int Channels { get; }

        /// <summary>Gets the duration computed from the decoded mono frames.</summary>
        TimeSpan Duration { get; }

        /// <summary>Gets the number of mono sample frames available for analysis.</summary>
        int SampleCount { get; }

        /// <summary>Gets the decoded mono float samples, normalized to the source float range.</summary>
        ReadOnlyMemory<float> MonoSamples { get; }

        /// <summary>Computes STFT for this attachment using the host wrapper.</summary>
        Task<StftResult> StftAsync(StftOptions? options = null, CancellationToken cancellationToken = default);

        /// <summary>Reconstructs mono samples from an STFT result using the host wrapper.</summary>
        Task<float[]> IstftAsync(StftResult spectrogram, CancellationToken cancellationToken = default);

        /// <summary>Runs an ONNX model on this plugin's host analysis stack.</summary>
        Task<OnnxInferenceResult> InferAsync(
            IOnnxModel model,
            IReadOnlyDictionary<string, OnnxTensor> inputs,
            CancellationToken cancellationToken = default);
    }

    /// <summary>A fail-closed analysis host used when a context does not provide analysis capabilities.</summary>
    public sealed class NullAudioAnalysisHost : IAudioAnalysisHost
    {
        /// <summary>The shared unavailable instance.</summary>
        public static NullAudioAnalysisHost Instance { get; } = new();

        private NullAudioAnalysisHost()
        {
        }

        private static NotSupportedException Unavailable() =>
            new("This host does not provide audio analysis capabilities.");

        public Task<IAttachedMusic> AttachMusicAsync(string musicFilePath, CancellationToken cancellationToken = default) =>
            Task.FromException<IAttachedMusic>(Unavailable());

        public Task<IOnnxModel> OpenOnnxModelAsync(string modelPath, CancellationToken cancellationToken = default) =>
            Task.FromException<IOnnxModel>(Unavailable());

        public Task<IOnnxModel> OpenOnnxModelAsync(ReadOnlyMemory<byte> modelBytes, CancellationToken cancellationToken = default) =>
            Task.FromException<IOnnxModel>(Unavailable());

        public Task<StftResult> StftAsync(ReadOnlyMemory<float> monoSamples, StftOptions? options = null, CancellationToken cancellationToken = default) =>
            Task.FromException<StftResult>(Unavailable());

        public Task<float[]> IstftAsync(StftResult spectrogram, CancellationToken cancellationToken = default) =>
            Task.FromException<float[]>(Unavailable());

        public Task<OnnxInferenceResult> RunOnnxAsync(
            IOnnxModel model,
            IReadOnlyDictionary<string, OnnxTensor> inputs,
            CancellationToken cancellationToken = default) =>
            Task.FromException<OnnxInferenceResult>(Unavailable());
    }

    /// <summary>Windowing functions supported by the host's STFT wrapper.</summary>
    public enum StftWindow
    {
        Hann,
        Hamming,
        Blackman,
        Rectangular
    }

    /// <summary>Parameters for a host-backed STFT / inverse STFT pair.</summary>
    public sealed record StftOptions
    {
        /// <summary>Gets the analysis window size in samples. Defaults to 2048.</summary>
        public int WindowSize { get; init; } = 2048;

        /// <summary>Gets the hop between adjacent frames in samples. Defaults to 512.</summary>
        public int HopLength { get; init; } = 512;

        /// <summary>Gets the FFT size. Zero selects <see cref="WindowSize"/>.</summary>
        public int FftLength { get; init; }

        /// <summary>Gets the window function applied to each frame.</summary>
        public StftWindow Window { get; init; } = StftWindow.Hann;

        /// <summary>Gets the resolved FFT length, replacing zero with the analysis window size.</summary>
        public int ResolvedFftLength => FftLength == 0 ? WindowSize : FftLength;
    }

    /// <summary>One complex STFT frame. Bin count equals the full FFT length produced by NWaves.</summary>
    public sealed class StftFrame
    {
        public StftFrame(float[] real, float[] imaginary)
        {
            Real = (real ?? throw new ArgumentNullException(nameof(real))).AsMemory();
            Imaginary = (imaginary ?? throw new ArgumentNullException(nameof(imaginary))).AsMemory();
            if (Real.Length != Imaginary.Length)
                throw new ArgumentException("Real and imaginary frame lengths must be equal.", nameof(imaginary));
        }

        /// <summary>Gets the real component of every FFT bin.</summary>
        public ReadOnlyMemory<float> Real { get; }

        /// <summary>Gets the imaginary component of every FFT bin.</summary>
        public ReadOnlyMemory<float> Imaginary { get; }

        /// <summary>Gets the number of complex bins in this frame.</summary>
        public int BinCount => Real.Length;

        /// <summary>Computes magnitude values for every FFT bin without altering the frame.</summary>
        public float[] GetMagnitude()
        {
            ReadOnlySpan<float> real = Real.Span;
            ReadOnlySpan<float> imaginary = Imaginary.Span;
            var magnitude = new float[real.Length];
            for (int index = 0; index < magnitude.Length; index++)
                magnitude[index] = MathF.Sqrt(real[index] * real[index] + imaginary[index] * imaginary[index]);
            return magnitude;
        }

        /// <summary>Computes squared magnitude values for every FFT bin without altering the frame.</summary>
        public float[] GetPower()
        {
            ReadOnlySpan<float> real = Real.Span;
            ReadOnlySpan<float> imaginary = Imaginary.Span;
            var power = new float[real.Length];
            for (int index = 0; index < power.Length; index++)
                power[index] = real[index] * real[index] + imaginary[index] * imaginary[index];
            return power;
        }
    }

    /// <summary>Complex STFT output together with the parameters needed for exact inverse-stft options.</summary>
    public sealed class StftResult
    {
        public StftResult(StftOptions options, int sampleRate, int sourceSampleCount, IReadOnlyList<StftFrame> frames)
        {
            Options = options ?? throw new ArgumentNullException(nameof(options));
            if (sampleRate < 0)
                throw new ArgumentOutOfRangeException(nameof(sampleRate));
            if (sourceSampleCount < 0)
                throw new ArgumentOutOfRangeException(nameof(sourceSampleCount));

            SampleRate = sampleRate;
            SourceSampleCount = sourceSampleCount;
            Frames = (frames ?? throw new ArgumentNullException(nameof(frames))).ToArray();
            if (Frames.Any(frame => frame == null))
                throw new ArgumentException("STFT frames may not contain null entries.", nameof(frames));
            if (Frames.Count > 0 && Frames.Any(frame => frame.BinCount != Frames[0].BinCount))
                throw new ArgumentException("Every STFT frame must contain the same number of bins.", nameof(frames));
        }

        /// <summary>Gets the parameters used to compute the transform.</summary>
        public StftOptions Options { get; }

        /// <summary>Gets the source sample rate in hertz.</summary>
        public int SampleRate { get; }

        /// <summary>Gets the source frame count, used to trim inverse reconstruction.</summary>
        public int SourceSampleCount { get; }

        /// <summary>Gets the complex frames in time order.</summary>
        public IReadOnlyList<StftFrame> Frames { get; }

        /// <summary>Gets the number of frames in time.</summary>
        public int FrameCount => Frames.Count;

        /// <summary>Gets the resolved FFT size used for the complex frames.</summary>
        public int FftLength => Options.ResolvedFftLength;

        /// <summary>Gets the number of FFT bins in each frame.</summary>
        public int BinCount => Frames.Count > 0 ? Frames[0].BinCount : FftLength;

        /// <summary>Gets magnitude rows in time-major order: [frame][bin].</summary>
        public float[][] GetMagnitude() => Frames.Select(frame => frame.GetMagnitude()).ToArray();

        /// <summary>Gets power rows in time-major order: [frame][bin].</summary>
        public float[][] GetPower() => Frames.Select(frame => frame.GetPower()).ToArray();
    }

    /// <summary>Tensor element types supported by the host ONNX boundary.</summary>
    public enum OnnxTensorElementType
    {
        Float,
        Double,
        Int32,
        Int64,
        Boolean,
        String
    }

    /// <summary>A host-neutral dense ONNX tensor made only of BCL data types and value contracts.</summary>
    public sealed class OnnxTensor
    {
        private readonly Array _values;

        private OnnxTensor(OnnxTensorElementType elementType, Array values, int[] shape)
        {
            ElementType = elementType;
            _values = values;
            Shape = Array.AsReadOnly(shape);
        }

        /// <summary>Gets the tensor element type.</summary>
        public OnnxTensorElementType ElementType { get; }

        /// <summary>Gets the dense row-major dimensions in ONNX order.</summary>
        public IReadOnlyList<int> Shape { get; }

        /// <summary>Gets the total number of scalar elements.</summary>
        public int ElementCount => _values.Length;

        /// <summary>Creates a float tensor from row-major values.</summary>
        public static OnnxTensor Float(float[] values, params int[] shape) => Create(OnnxTensorElementType.Float, values, shape);

        /// <summary>Creates a double tensor from row-major values.</summary>
        public static OnnxTensor Double(double[] values, params int[] shape) => Create(OnnxTensorElementType.Double, values, shape);

        /// <summary>Creates a 32-bit integer tensor from row-major values.</summary>
        public static OnnxTensor Int32(int[] values, params int[] shape) => Create(OnnxTensorElementType.Int32, values, shape);

        /// <summary>Creates a 64-bit integer tensor from row-major values.</summary>
        public static OnnxTensor Int64(long[] values, params int[] shape) => Create(OnnxTensorElementType.Int64, values, shape);

        /// <summary>Creates a boolean tensor from row-major values.</summary>
        public static OnnxTensor Boolean(bool[] values, params int[] shape) => Create(OnnxTensorElementType.Boolean, values, shape);

        /// <summary>Creates a string tensor from row-major values.</summary>
        public static OnnxTensor String(string[] values, params int[] shape) => Create(OnnxTensorElementType.String, values, shape);

        private static OnnxTensor Create(OnnxTensorElementType type, Array values, int[]? shape)
        {
            if (values == null)
                throw new ArgumentNullException(nameof(values));
            if (shape == null)
                throw new ArgumentNullException(nameof(shape));

            long product = 1;
            foreach (int dimension in shape)
            {
                if (dimension <= 0)
                    throw new ArgumentOutOfRangeException(nameof(shape), "Tensor dimensions must be positive.");
                product = checked(product * dimension);
            }

            if (product != values.Length)
                throw new ArgumentException("The tensor shape does not match its value count.", nameof(shape));

            return new OnnxTensor(type, (Array)values.Clone(), shape.ToArray());
        }

        private ReadOnlyMemory<T> GetMemory<T>()
        {
            if (_values is T[] array)
                return array.AsMemory();
            throw new InvalidOperationException($"Tensor element type is {ElementType}, not {typeof(T).Name}.");
        }

        public ReadOnlyMemory<float> FloatValues => GetMemory<float>();
        public ReadOnlyMemory<double> DoubleValues => GetMemory<double>();
        public ReadOnlyMemory<int> Int32Values => GetMemory<int>();
        public ReadOnlyMemory<long> Int64Values => GetMemory<long>();
        public ReadOnlyMemory<bool> BooleanValues => GetMemory<bool>();
        public IReadOnlyList<string> StringValues => _values is string[] values ? Array.AsReadOnly(values) : throw new InvalidOperationException("Tensor is not a string tensor.");
    }

    /// <summary>Describes one input or output of an opened ONNX model.</summary>
    public sealed record OnnxTensorInfo(
        string Name,
        OnnxTensorElementType ElementType,
        IReadOnlyList<int> Dimensions,
        IReadOnlyList<string> SymbolicDimensions);

    /// <summary>An opened ONNX model owned by one plugin activation scope.</summary>
    public interface IOnnxModel : IDisposable, IAsyncDisposable
    {
        /// <summary>Gets a display name for the loaded model.</summary>
        string ModelName { get; }

        /// <summary>Gets the model input descriptions.</summary>
        IReadOnlyList<OnnxTensorInfo> Inputs { get; }

        /// <summary>Gets the model output descriptions.</summary>
        IReadOnlyList<OnnxTensorInfo> Outputs { get; }

        /// <summary>Runs inference on the host's analysis task stack.</summary>
        Task<OnnxInferenceResult> RunAsync(
            IReadOnlyDictionary<string, OnnxTensor> inputs,
            CancellationToken cancellationToken = default);
    }

    /// <summary>Immutable result of one ONNX inference call.</summary>
    public sealed class OnnxInferenceResult
    {
        public OnnxInferenceResult(
            string modelName,
            IReadOnlyDictionary<string, OnnxTensor> outputs,
            TimeSpan elapsed)
        {
            if (string.IsNullOrWhiteSpace(modelName))
                throw new ArgumentException("A model name is required.", nameof(modelName));
            ModelName = modelName;
            Outputs = new ReadOnlyDictionary<string, OnnxTensor>(
                new Dictionary<string, OnnxTensor>(
                    outputs ?? throw new ArgumentNullException(nameof(outputs)),
                    StringComparer.Ordinal));
            Elapsed = elapsed;
        }

        /// <summary>Gets the name of the model that produced this result.</summary>
        public string ModelName { get; }

        /// <summary>Gets named output tensors in the model's declared output order.</summary>
        public IReadOnlyDictionary<string, OnnxTensor> Outputs { get; }

        /// <summary>Gets the time spent inside the host inference call.</summary>
        public TimeSpan Elapsed { get; }

        /// <summary>Returns one named output or throws with the available names.</summary>
        public OnnxTensor GetOutput(string name) =>
            Outputs.TryGetValue(name ?? throw new ArgumentNullException(nameof(name)), out OnnxTensor? tensor)
                ? tensor
                : throw new KeyNotFoundException($"Model '{ModelName}' has no output named '{name}'. Available outputs: {string.Join(", ", Outputs.Keys)}.");
    }
}
