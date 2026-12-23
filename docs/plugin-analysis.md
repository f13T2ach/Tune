# Plugin audio analysis and ONNX host

Both native and WebView2 ExtendView plugins can decode a music file, compute STFT / inverse STFT and
chroma, and run ONNX models without referencing Tune's music model, NAudio, NWaves, or ONNX Runtime.
The host owns those implementations and runs every operation on Tune's bounded background analysis stack.
WebView2 packages receive a scoped analysis host; `DEADFRONT 1.1` uses it through the host-analysis
message bridge described below.

## WebView2 host-analysis bridge

`WebView2PluginHost` owns a `WebView2AnalysisBridge` for its scoped `IExtendViewContext.Analysis`.
A web page sends a request through `window.chrome.webview.postMessage`:

```javascript
window.chrome.webview.postMessage({
  source: "tune-plugin", type: "analysis", requestId: "job-1", method: "begin", args: {}
});
```

Host replies use `source:"tune-host", type:"analysis", requestId, ok, result|error`.
The bridge keeps attachments, models, PCM and tensors on the host as opaque handles; only metadata,
small float outputs and 12-bin chroma cross into JavaScript. Methods in the current host build:

| Method | Purpose |
| --- | --- |
| `begin` / `cancel` / `release` | Create a cancellable job, cancel its native work, dispose its handles. `release` is sent after in-flight work settles. |
| `attachCurrent` | Decode the current Tune track (`IPlaybackStatus.MusicPath`) via `AttachMusicAsync`; no path is exposed to JavaScript. |
| `resample` | Band-limited WDL resample of the attached mono buffer to a requested rate, usually 22050 Hz. |
| `openModel` | Open a package-relative `.onnx` file with `OpenOnnxModelAsync`; absolute/out-of-package paths are rejected. |
| `infer` | Run `IAudioAnalysisHost.RunOnnxAsync` on a stored model with stored tensor/PCM handles. |
| `sliceChunk` / `getFloatValues` | Build a padded chunk tensor from a host tensor and return small float outputs for JS post-processing. |
| `chroma` | Host FFT/chroma summary of a prepared PCM handle. |
| `disposeHandle` | Release a model or attachment early while keeping the job active. |

`WebView2AnalysisBridge.cs`, `HostMonoResampler.cs` and `ChromaExtractor.cs` are the implementation
files. `DEADFRONT`'s `web/js/host-analysis.js` is a Promise client and `web/js/app.js` is a working
reference for job lifetime, model loading, chunked Beat This! inference and cancellation.

Native plugins can continue to use `IAudioAnalysisHost` directly with the C# API below.

## Plugin-facing API

The analysis boundary is `IExtendViewContext.Analysis` (`IAudioAnalysisHost`) in
`Tune.ExtendView.Contracts`. Existing plugins already reference that shared contract assembly; no
extra package reference is needed. The context also exposes `PluginDirectory` for the currently
installed package, so model files placed next to `plugin.json` can be opened by relative path.

```csharp
using System.IO;
using Tune.ExtendView.Contracts;

private async Task AnalyzeTrackAsync(IExtendViewContext context, string musicPath)
{
    await using IAttachedMusic music = await context.Analysis.AttachMusicAsync(musicPath);

    StftResult stft = await music.StftAsync(new StftOptions
    {
        WindowSize = 2048,
        HopLength = 512,
        FftLength = 2048,
        Window = StftWindow.Hann
    });

    // STFT rows are frames, columns are FFT bins. NWaves returns full complex bins.
    float[][] magnitude = stft.GetMagnitude();
    int bins = stft.BinCount;
    int frames = stft.FrameCount;
    float[] input = new float[bins * frames];
    for (int frame = 0; frame < frames; frame++)
        for (int bin = 0; bin < bins; bin++)
            input[bin * frames + frame] = magnitude[frame][bin];

    await using IOnnxModel model = await context.Analysis.OpenOnnxModelAsync(
        Path.Combine("models", "audio-tagger.onnx"));
    OnnxInferenceResult result = await music.InferAsync(model,
        new Dictionary<string, OnnxTensor>
        {
            ["mel"] = OnnxTensor.Float(input, 1, 1, bins, frames)
        });

    ReadOnlyMemory<float> scores = result.GetOutput("scores").FloatValues;
    // Update plugin-owned view state with scores.
}
```

The paths are explicit and data-oriented:

- `AttachMusicAsync(string path, CancellationToken)` decodes a file with the same NAudio reader
  Tune uses for playback. The result is `IAttachedMusic`, containing `FilePath`, `SampleRate`,
  `Channels`, `Duration`, `SampleCount`, and mono `ReadOnlyMemory<float> MonoSamples`. Stereo files
  are averaged to mono. No `Tune.Models.Music.Music`, tag metadata model, or open audio stream is
  exposed. Relative music paths resolve against the plugin package directory.
- `OpenOnnxModelAsync(string path, ...)` accepts an absolute path or a path relative to the plugin
  package. `OpenOnnxModelAsync(ReadOnlyMemory<byte> modelBytes, ...)` supports models embedded in a
  plugin assembly or supplied by another resource. A missing/invalid model fails before any
  session is returned.
- `StftAsync(ReadOnlyMemory<float>, StftOptions?, CancellationToken)` and `IstftAsync(StftResult,
  CancellationToken)` are available on the host and on an attachment. STFT copies the caller's
  samples before scheduling so mutating an input array after the call cannot race the transform.
- `IOnnxModel.Inputs` / `Outputs` describe names, element types, dense dimensions (`-1` means a
  dynamic dimension), and symbolic dimension names. `RunAsync` takes named `OnnxTensor` values and
  returns an immutable `OnnxInferenceResult` with detached output tensors and elapsed time.
- `IAttachedMusic.InferAsync(model, inputs, ...)` is the fluent convenience that runs the model on
  the same host stack after attaching a file. `context.Analysis.RunOnnxAsync(model, inputs, ...)`
  is equivalent when no attachment is involved.

## STFT details

The wrapper is implemented in `Tune/Analysis/NwavesStft.cs` over `NWaves.Transforms.Stft`:

- Input is mono float PCM. Output frames are time ordered and each `StftFrame` exposes `Real`,
  `Imaginary`, `BinCount`, `GetMagnitude()`, and `GetPower()`. `StftResult.GetMagnitude()` returns
  a `[frame][bin]` jagged table. The bin count is the full FFT length returned by NWaves, not a
  one-sided slice; a model needing the first `N/2 + 1` bins should slice explicitly.
- `FftLength == 0` resolves to `WindowSize`. `FftLength` must be a power of two and at least
  `WindowSize`; `HopLength` must be between 1 and `WindowSize`. Windows are `Hann` (default),
  `Hamming`, `Blackman`, and `Rectangular`.
- Inverse STFT uses NWaves `Stft.Inverse(..., perfectReconstruction: true)` with the parameters
  recorded in the same `StftResult`, then trims or zero-pads to `SourceSampleCount`. Frame edges
  follow NWaves' zero-padded framing behavior, so keep the standard overlap when evaluating a
  round trip. `SampleRate` travels with an attachment's result; raw host STFT uses `0` when the
  source rate is unknown.

## ONNX details

- The host uses `Microsoft.ML.OnnxRuntime` on CPU with sequential execution and bounded
  intra-op/inter-op threads. No GPU/CUDA provider is required. The plugin never receives an
  `InferenceSession`, `RunOptions`, `OrtValue`, or `Microsoft.ML.OnnxRuntime.Tensors.Tensor<T>`.
- `OnnxTensor` supports dense `Float`, `Double`, `Int32`, `Int64`, `Boolean`, and `String` data.
  Shapes are positive row-major dimensions; factories copy values and reject shape/value count
  mismatches. Inputs/outputs of other ONNX element types are rejected with a clear error.
- `RunAsync` converts inputs to dense host tensors, runs on the host queue, and copies outputs back
  to detached contract tensors. Cancellation cancels queued work and requests termination of an
  active run; the model can then be disposed cleanly.
- The host does not reshape, normalize, resample, or pad model inputs for a particular model.
  Plugins should use `stft.BinCount` / `stft.FrameCount` and the model's `Inputs` metadata to build
  the exact shape their model expects.

## Task stack and lifetime

`AudioAnalysisService` is a Tune singleton exposed through `IAudioAnalysisSessionFactory`.
`ExtendViewContext.ForPlugin(pluginId, packageDirectory)` creates one `PluginAudioAnalysisHost`
per activation. Every decode, transform, and inference is scheduled through
`AnalysisTaskQueue`, a bounded background stack (default concurrency
`clamp(ProcessorCount / 2, 1, 4)`), so plugins never perform this work inline on the WPF UI thread
and cannot start unbounded native ORT workers.

`AttachMusicAsync` and `OpenOnnxModelAsync` register the returned handles with that activation
scope. Plugins should still release deterministic resources with `await using` / `using`. If a
plugin is disabled, reloaded, or unloaded without doing so, the shell disposes the scoped context:
the scope cancels pending work and disposes all attachments and ONNX sessions before the
collectible plugin load context is released. Calls after scope disposal fail closed with
`ObjectDisposedException`.

## Packaging models with a native plugin

Place model files in the plugin project and mark them as content copied to the build output, for
example:

```xml
<ItemGroup>
  <Content Include="models\audio-tagger.onnx">
    <CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory>
  </Content>
</ItemGroup>
```

`tools/pack-extendview-plugins.ps1` recursively includes copied content from the plugin build output
and preserves its relative path (`models/audio-tagger.onnx`) in the `.tuneplugin` archive. It still
excludes host-supplied contract/widget assemblies, symbol files, and dependency manifests. The
installed handler opens the file through `OpenOnnxModelAsync("models/audio-tagger.onnx")` or
`Path.Combine(context.PluginDirectory!, "models", "audio-tagger.onnx")`. Models embedded as
assembly resources use the `ReadOnlyMemory<byte>` overload instead.

## Host implementation map

| File | Responsibility |
| --- | --- |
| `Tune.ExtendView.Contracts/IAudioAnalysis.cs` | Plugin-visible interfaces, STFT/tensor result types, and validation |
| `Tune/Analysis/AudioAnalysisService.cs` | Scoped host facade, NAudio decode, metadata mapping, ORT session loading |
| `Tune/Analysis/AnalysisTaskQueue.cs` | Bounded host background task stack and cancellation |
| `Tune/Analysis/NwavesStft.cs` | Forward/inverse STFT adapter over NWaves |
| `Tune/Analysis/AttachedMusic.cs` | Decoded attachment facade |
| `Tune/Analysis/OnnxModel.cs` | Tensor conversion, native inference, cancellation, and safe session disposal |
| `Tune/ExtendView/Hosting/ExtendViewContext.cs` | Context-scoped analysis and plugin-directory wiring |
| `Tune/ExtendView/Hosting/LoadedExtendViewPlugin.cs` | Disposes the scoped context with native and WebView2 plugin lifetimes |

Tests in `Tune.Tests/Analysis` use a generated tiny ONNX Add model (`tiny_adder.onnx`) and real
NAudio/NWaves/ONNX Runtime calls to verify stereo-to-mono attachment, STFT/iSTFT round trips,
relative-path model loading, byte loading, tensor conversion, fluent inference, and scope cleanup.
