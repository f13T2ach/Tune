using System.Diagnostics;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Tune.ExtendView.Contracts;

namespace Tune.Analysis
{
    /// <summary>Owned native session plus immutable model metadata.</summary>
    internal sealed record OnnxModelData(
        InferenceSession Session,
        string ModelName,
        IReadOnlyList<OnnxTensorInfo> Inputs,
        IReadOnlyList<OnnxTensorInfo> Outputs);

    /// <summary>
    /// Plugin-facing ONNX Runtime wrapper. It converts plain contract tensors in both directions
    /// and runs all native execution on the host analysis queue, never on the caller's UI thread.
    /// </summary>
    internal sealed class OnnxModel : IOnnxModel
    {
        private readonly PluginAudioAnalysisHost _host;
        private readonly InferenceSession _session;
        private readonly object _stateGate = new();
        private readonly CancellationTokenSource _lifetime = new();
        private int _running;
        private bool _disposed;
        private bool _sessionDisposed;

        public OnnxModel(PluginAudioAnalysisHost host, OnnxModelData data)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            ArgumentNullException.ThrowIfNull(data);
            _session = data.Session;
            ModelName = data.ModelName;
            Inputs = data.Inputs;
            Outputs = data.Outputs;
        }

        public string ModelName { get; }

        public IReadOnlyList<OnnxTensorInfo> Inputs { get; }

        public IReadOnlyList<OnnxTensorInfo> Outputs { get; }

        public async Task<OnnxInferenceResult> RunAsync(
            IReadOnlyDictionary<string, OnnxTensor> inputs,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(inputs);
            ThrowIfDisposed();

            using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                _lifetime.Token);
            return await _host.ScheduleAsync(
                token => RunCore(inputs, token),
                linked.Token).ConfigureAwait(false);
        }

        private OnnxInferenceResult RunCore(IReadOnlyDictionary<string, OnnxTensor> inputs, CancellationToken cancellationToken)
        {
            lock (_stateGate)
            {
                if (_disposed)
                    throw new ObjectDisposedException(nameof(OnnxModel));
                _running++;
            }

            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                List<NamedOnnxValue> namedInputs = ConvertInputs(inputs);
                using var runOptions = new RunOptions();
                using CancellationTokenRegistration registration = cancellationToken.Register(
                    static state =>
                    {
                        try
                        {
                            ((RunOptions)state!).Terminate = true;
                        }
                        catch
                        {
                            // Cancellation racing with a completed run is harmless.
                        }
                    },
                    runOptions);

                var stopwatch = Stopwatch.StartNew();
                using IDisposableReadOnlyCollection<DisposableNamedOnnxValue> results =
                    _session.Run(namedInputs, _session.OutputNames, runOptions);
                stopwatch.Stop();
                cancellationToken.ThrowIfCancellationRequested();

                var outputs = new Dictionary<string, OnnxTensor>(StringComparer.Ordinal);
                foreach (DisposableNamedOnnxValue result in results)
                    outputs[result.Name] = ConvertOutput(result);
                return new OnnxInferenceResult(ModelName, outputs, stopwatch.Elapsed);
            }
            finally
            {
                lock (_stateGate)
                {
                    _running--;
                    if (_disposed && _running == 0)
                        DisposeSessionCore();
                }
            }
        }

        private static List<NamedOnnxValue> ConvertInputs(IReadOnlyDictionary<string, OnnxTensor> inputs)
        {
            var converted = new List<NamedOnnxValue>(inputs.Count);
            foreach ((string name, OnnxTensor? tensor) in inputs)
            {
                if (string.IsNullOrWhiteSpace(name))
                    throw new ArgumentException("ONNX input names may not be empty.", nameof(inputs));
                if (tensor == null)
                    throw new ArgumentException($"ONNX input '{name}' has no tensor value.", nameof(inputs));

                int[] shape = tensor.Shape.ToArray();
                NamedOnnxValue value = tensor.ElementType switch
                {
                    OnnxTensorElementType.Float => NamedOnnxValue.CreateFromTensor(
                        name, Dense(tensor.FloatValues.ToArray(), shape)),
                    OnnxTensorElementType.Double => NamedOnnxValue.CreateFromTensor(
                        name, Dense(tensor.DoubleValues.ToArray(), shape)),
                    OnnxTensorElementType.Int32 => NamedOnnxValue.CreateFromTensor(
                        name, Dense(tensor.Int32Values.ToArray(), shape)),
                    OnnxTensorElementType.Int64 => NamedOnnxValue.CreateFromTensor(
                        name, Dense(tensor.Int64Values.ToArray(), shape)),
                    OnnxTensorElementType.Boolean => NamedOnnxValue.CreateFromTensor(
                        name, Dense(tensor.BooleanValues.ToArray(), shape)),
                    OnnxTensorElementType.String => NamedOnnxValue.CreateFromTensor(
                        name, Dense(tensor.StringValues.ToArray(), shape)),
                    _ => throw new NotSupportedException($"Unsupported ONNX input element type {tensor.ElementType}.")
                };
                converted.Add(value);
            }

            if (converted.Count == 0)
                throw new ArgumentException("At least one ONNX input tensor is required.", nameof(inputs));
            return converted;
        }

        private static DenseTensor<T> Dense<T>(T[] values, int[] shape)
        {
            var tensor = new DenseTensor<T>(shape.AsSpan(), false);
            values.AsSpan().CopyTo(tensor.Buffer.Span);
            return tensor;
        }

        private static OnnxTensor ConvertOutput(DisposableNamedOnnxValue output)
        {
            object value = output.Value;
            return value switch
            {
                Tensor<float> tensor => FromTensor(tensor, OnnxTensor.Float),
                Tensor<double> tensor => FromTensor(tensor, OnnxTensor.Double),
                Tensor<int> tensor => FromTensor(tensor, OnnxTensor.Int32),
                Tensor<long> tensor => FromTensor(tensor, OnnxTensor.Int64),
                Tensor<bool> tensor => FromTensor(tensor, OnnxTensor.Boolean),
                Tensor<string> tensor => FromTensor(tensor, OnnxTensor.String),
                _ => throw new NotSupportedException(
                    $"ONNX output '{output.Name}' has unsupported runtime value type {value?.GetType().Name ?? "null"}.")
            };
        }

        private static OnnxTensor FromTensor<T>(Tensor<T> tensor, Func<T[], int[], OnnxTensor> factory) =>
            factory(tensor.ToDenseTensor().Buffer.ToArray(), tensor.Dimensions.ToArray());

        private void ThrowIfDisposed()
        {
            lock (_stateGate)
            {
                if (_disposed)
                    throw new ObjectDisposedException(nameof(OnnxModel));
            }
        }

        private void DisposeSessionCore()
        {
            if (_sessionDisposed)
                return;
            _sessionDisposed = true;
            _session.Dispose();
        }

        public void Dispose()
        {
            lock (_stateGate)
            {
                if (_disposed)
                    return;
                _disposed = true;
                if (_running == 0)
                    DisposeSessionCore();
            }

            try
            {
                _lifetime.Cancel();
            }
            catch
            {
                // Cancellation is best effort while a plugin is unloading.
            }

            _host.Forget(this);
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
