using System.IO;
using System.Text.Json;
using Tune.Analysis;
using Tune.ExtendView.Contracts;

namespace Tune.ExtendView.WebHosting
{
    /// <summary>
    /// Request/response bridge that lets a packaged WebView2 plugin use its scoped native analysis
    /// host. Large samples and tensors stay in the host; only handles, compact metadata, logits and
    /// the final 12-bin chroma cross the WebView message boundary.
    /// </summary>
    internal sealed class WebView2AnalysisBridge : IDisposable
    {
        private readonly IAudioAnalysisHost _analysis;
        private readonly IPlaybackStatus _playback;
        private readonly string _packageDirectory;
        private readonly object _gate = new();
        private readonly Dictionary<string, AnalysisJob> _jobs = new(StringComparer.Ordinal);
        private long _nextHandle;
        private int _disposed;

        public WebView2AnalysisBridge(
            IAudioAnalysisHost analysis,
            IPlaybackStatus playback,
            string packageDirectory)
        {
            _analysis = analysis ?? throw new ArgumentNullException(nameof(analysis));
            _playback = playback ?? throw new ArgumentNullException(nameof(playback));
            _packageDirectory = Path.GetFullPath(packageDirectory ?? throw new ArgumentNullException(nameof(packageDirectory)));
        }

        public async Task<string> HandleAsync(JsonElement message)
        {
            string requestId = GetOptionalString(message, "requestId") ?? string.Empty;
            try
            {
                ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
                string method = GetOptionalString(message, "method")
                    ?? throw new InvalidOperationException("An analysis method is required.");
                JsonElement args = message.TryGetProperty("args", out JsonElement value) && value.ValueKind == JsonValueKind.Object
                    ? value
                    : default;
                object? result = await DispatchAsync(method, args).ConfigureAwait(false);
                return JsonSerializer.Serialize(new
                {
                    source = "tune-host",
                    type = "analysis",
                    requestId,
                    ok = true,
                    result
                });
            }
            catch (Exception ex)
            {
                bool cancelled = ex is OperationCanceledException || ex is ObjectDisposedException;
                return JsonSerializer.Serialize(new
                {
                    source = "tune-host",
                    type = "analysis",
                    requestId,
                    ok = false,
                    cancelled,
                    error = ex.GetBaseException().Message
                });
            }
        }

        private async Task<object?> DispatchAsync(string method, JsonElement args)
        {
            switch (method)
            {
                case "begin":
                {
                    var job = new AnalysisJob(Guid.NewGuid().ToString("N"));
                    lock (_gate)
                        _jobs.Add(job.Id, job);
                    return new { jobId = job.Id };
                }
                case "cancel":
                {
                    GetJob(args).Cancel();
                    return new { cancelled = true };
                }
                case "release":
                {
                    AnalysisJob job = RemoveJob(args);
                    job.Dispose();
                    return new { released = true };
                }
                case "attachCurrent":
                {
                    AnalysisJob job = GetJob(args);
                    string path = _playback.MusicPath;
                    if (string.IsNullOrWhiteSpace(path))
                        throw new InvalidOperationException("No track is loaded in Tune.");
                    if (!File.Exists(path))
                        throw new FileNotFoundException("The current Tune track file is unavailable.", Path.GetFileName(path));

                    IAttachedMusic attached = await _analysis.AttachMusicAsync(path, job.Token).ConfigureAwait(false);
                    string handle = AddHandle(job, attached);
                    return new
                    {
                        handle,
                        fileName = Path.GetFileName(path),
                        title = _playback.TrackTitle,
                        artist = _playback.TrackArtist,
                        sampleRate = attached.SampleRate,
                        channels = attached.Channels,
                        sampleCount = attached.SampleCount,
                        durationSeconds = attached.Duration.TotalSeconds,
                        trackRevision = _playback.TrackRevision
                    };
                }
                case "resample":
                {
                    AnalysisJob job = GetJob(args);
                    IAttachedMusic attached = GetResource<IAttachedMusic>(job, RequiredString(args, "handle"));
                    int targetRate = GetOptionalInt(args, "targetSampleRate", 22050);
                    float[] pcm = HostMonoResampler.Resample(attached.MonoSamples.Span, attached.SampleRate, targetRate);
                    string handle = AddHandle(job, new PreparedPcm(pcm));
                    return new
                    {
                        handle,
                        sampleRate = targetRate,
                        sampleCount = pcm.Length,
                        durationSeconds = (double)pcm.Length / targetRate
                    };
                }
                case "openModel":
                {
                    AnalysisJob job = GetJob(args);
                    string fullPath = ResolvePackageFile(RequiredString(args, "modelPath"));
                    IOnnxModel model = await _analysis.OpenOnnxModelAsync(fullPath, job.Token).ConfigureAwait(false);
                    string handle = AddHandle(job, model);
                    return new
                    {
                        handle,
                        name = model.ModelName,
                        inputs = model.Inputs.Select(Describe).ToArray(),
                        outputs = model.Outputs.Select(Describe).ToArray()
                    };
                }
                case "infer":
                {
                    AnalysisJob job = GetJob(args);
                    IOnnxModel model = GetResource<IOnnxModel>(job, RequiredString(args, "modelHandle"));
                    if (!args.TryGetProperty("inputs", out JsonElement inputsElement) || inputsElement.ValueKind != JsonValueKind.Object)
                        throw new InvalidOperationException("infer requires an inputs object.");
                    var inputs = new Dictionary<string, OnnxTensor>(StringComparer.Ordinal);
                    foreach (JsonProperty property in inputsElement.EnumerateObject())
                    {
                        object resource = GetResource<object>(job, property.Value.GetString() ?? string.Empty);
                        inputs[property.Name] = resource switch
                        {
                            OnnxTensor tensor => tensor,
                            PreparedPcm pcm => OnnxTensor.Float(pcm.Samples, 1, pcm.Samples.Length),
                            _ => throw new InvalidOperationException($"Analysis handle for '{property.Name}' is not a tensor or PCM buffer.")
                        };
                    }

                    OnnxInferenceResult inference = await _analysis.RunOnnxAsync(model, inputs, job.Token).ConfigureAwait(false);
                    var outputs = new List<object>();
                    foreach (KeyValuePair<string, OnnxTensor> output in inference.Outputs)
                    {
                        outputs.Add(new
                        {
                            name = output.Key,
                            handle = AddHandle(job, output.Value),
                            elementType = output.Value.ElementType.ToString(),
                            dimensions = output.Value.Shape.ToArray()
                        });
                    }
                    return new { outputs, elapsedMs = inference.Elapsed.TotalMilliseconds };
                }
                case "sliceChunk":
                {
                    AnalysisJob job = GetJob(args);
                    OnnxTensor source = GetResource<OnnxTensor>(job, RequiredString(args, "sourceHandle"));
                    if (source.ElementType != OnnxTensorElementType.Float || source.Shape.Count != 3)
                        throw new InvalidOperationException("sliceChunk expects a rank-3 float tensor.");

                    int fullTime = source.Shape[1];
                    int bins = source.Shape[2];
                    int start = RequiredInt(args, "start");
                    int chunkFrames = RequiredInt(args, "chunkFrames");
                    int border = RequiredInt(args, "border");
                    int actualStart = Math.Max(0, start);
                    int actualEnd = Math.Min(fullTime, start + chunkFrames);
                    int padLeft = Math.Max(0, -start);
                    int padRight = Math.Max(0, Math.Min(border, start + chunkFrames - fullTime));
                    int frames = actualEnd - actualStart;
                    int chunkTime = padLeft + frames + padRight;
                    var data = new float[chunkTime * bins];
                    if (frames > 0)
                        source.FloatValues.Span.Slice(actualStart * bins, frames * bins).CopyTo(data.AsSpan(padLeft * bins));
                    string handle = AddHandle(job, OnnxTensor.Float(data, 1, chunkTime, bins));
                    return new { handle, dimensions = new[] { 1, chunkTime, bins } };
                }
                case "getFloatValues":
                {
                    AnalysisJob job = GetJob(args);
                    OnnxTensor tensor = GetResource<OnnxTensor>(job, RequiredString(args, "handle"));
                    if (tensor.ElementType != OnnxTensorElementType.Float)
                        throw new InvalidOperationException("Only float tensors can be read through getFloatValues.");
                    return new { values = tensor.FloatValues.ToArray(), dimensions = tensor.Shape.ToArray() };
                }
                case "chroma":
                {
                    AnalysisJob job = GetJob(args);
                    object resource = GetResource<object>(job, RequiredString(args, "pcmHandle"));
                    if (resource is not PreparedPcm prepared)
                        throw new InvalidOperationException("The chroma input is not a prepared PCM buffer.");
                    float[] pcm = prepared.Samples;
                    ChromaFeatures chroma = ChromaExtractor.Extract(pcm, 22050);
                    return new { chroma = chroma.Chroma, frames = chroma.Frames };
                }
                case "disposeHandle":
                {
                    AnalysisJob job = GetJob(args);
                    object? resource = RemoveHandle(job, RequiredString(args, "handle"));
                    DisposeResource(resource);
                    return new { disposed = true };
                }
                default:
                    throw new InvalidOperationException($"Unknown analysis method '{method}'.");
            }
        }

        private static object Describe(OnnxTensorInfo info) => new
        {
            name = info.Name,
            elementType = info.ElementType.ToString(),
            dimensions = info.Dimensions.ToArray(),
            symbolicDimensions = info.SymbolicDimensions.ToArray()
        };

        private string ResolvePackageFile(string relativePath)
        {
            if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
                throw new InvalidOperationException("Web plugins must reference models by a package-relative path.");
            string root = _packageDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string fullPath = Path.GetFullPath(Path.Combine(root, relativePath));
            if (!fullPath.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The model path leaves the installed plugin package.");
            if (!File.Exists(fullPath))
                throw new FileNotFoundException("The packaged ONNX model does not exist.", relativePath);
            return fullPath;
        }

        private string AddHandle(AnalysisJob job, object resource)
        {
            string handle = "h" + Interlocked.Increment(ref _nextHandle);
            lock (_gate)
                job.Handles.Add(handle, resource);
            return handle;
        }

        private T GetResource<T>(AnalysisJob job, string handle) where T : class
        {
            lock (_gate)
            {
                if (!job.Handles.TryGetValue(handle, out object? resource))
                    throw new InvalidOperationException($"Analysis handle '{handle}' is not valid for this job.");
                return resource as T
                    ?? throw new InvalidOperationException($"Analysis handle '{handle}' has an unexpected resource type.");
            }
        }

        private object? RemoveHandle(AnalysisJob job, string handle)
        {
            lock (_gate)
            {
                if (!job.Handles.Remove(handle, out object? resource)) return null;
                return resource;
            }
        }

        private AnalysisJob GetJob(JsonElement args)
        {
            string id = RequiredString(args, "jobId");
            lock (_gate)
            {
                if (!_jobs.TryGetValue(id, out AnalysisJob? job))
                    throw new InvalidOperationException("The analysis job is no longer active.");
                return job;
            }
        }

        private AnalysisJob RemoveJob(JsonElement args)
        {
            string id = RequiredString(args, "jobId");
            lock (_gate)
            {
                if (!_jobs.Remove(id, out AnalysisJob? job)) return new AnalysisJob(id);
                return job;
            }
        }

        private static string RequiredString(JsonElement args, string name) =>
            GetOptionalString(args, name) is { Length: > 0 } value
                ? value
                : throw new InvalidOperationException($"Missing analysis argument '{name}'.");

        private static string? GetOptionalString(JsonElement args, string name)
        {
            if (args.ValueKind == JsonValueKind.Object &&
                args.TryGetProperty(name, out JsonElement value) &&
                value.ValueKind == JsonValueKind.String)
                return value.GetString();
            return null;
        }

        private static int RequiredInt(JsonElement args, string name)
        {
            int value = GetOptionalInt(args, name, int.MinValue);
            if (value == int.MinValue)
                throw new InvalidOperationException($"Missing analysis argument '{name}'.");
            return value;
        }

        private static int GetOptionalInt(JsonElement args, string name, int fallback)
        {
            if (args.ValueKind == JsonValueKind.Object &&
                args.TryGetProperty(name, out JsonElement value) &&
                value.ValueKind == JsonValueKind.Number &&
                value.TryGetInt32(out int result))
                return result;
            return fallback;
        }

        private static void DisposeResource(object? resource)
        {
            try
            {
                if (resource is IDisposable disposable) disposable.Dispose();
                else if (resource is IAsyncDisposable asyncDisposable) asyncDisposable.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
            catch
            {
                // Resource cleanup is best effort during job teardown.
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            AnalysisJob[] jobs;
            lock (_gate)
            {
                jobs = _jobs.Values.ToArray();
                _jobs.Clear();
            }
            foreach (AnalysisJob job in jobs)
                job.Dispose();
        }

        private sealed class AnalysisJob : IDisposable
        {
            private int _disposed;

            public AnalysisJob(string id) => Id = id;
            public string Id { get; }
            public Dictionary<string, object> Handles { get; } = new(StringComparer.Ordinal);
            public CancellationTokenSource Cancellation { get; } = new();
            public CancellationToken Token => Cancellation.Token;
            public void Cancel()
            {
                try { Cancellation.Cancel(); }
                catch (ObjectDisposedException) { }
            }

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
                Cancel();
                foreach (object resource in Handles.Values.Reverse().ToArray())
                    DisposeResource(resource);
                Handles.Clear();
                Cancellation.Dispose();
            }
        }

        private sealed record PreparedPcm(float[] Samples);
    }
}
