using System.IO;
using System.Text;
using Tune.Analysis;
using Tune.ExtendView.Contracts;
using Xunit;

#pragma warning disable xUnit1051 // These tests await every analysis task directly.

namespace Tune.Tests.Analysis
{
    /// <summary>Exercises the real host wrappers: NAudio decoding, NWaves transforms, and ONNX Runtime.</summary>
    public class AudioAnalysisHostTests
    {
        #region ==== Attachment ====

        /// <summary>Attaching a music path returns host-decoded mono PCM without exposing any Tune Music model.</summary>
        [Fact]
        public async Task AttachMusicAsync_WithStereoWav_ReturnsMonoAttachmentAndMetadata()
        {
            using var temp = new TemporaryAnalysisDirectory();
            string wav = WriteSineWave(temp.File("tone.wav"), sampleRate: 44100, channels: 2, frames: 11025, hertz: 440, amplitude: 0.5);
            using var service = new AudioAnalysisService();
            IAudioAnalysisHost host = service.CreateSession("tune.tests.analysis", temp.Root);

            await using IAttachedMusic music = await host.AttachMusicAsync(wav);

            Assert.Equal(Path.GetFullPath(wav), music.FilePath);
            Assert.Equal(44100, music.SampleRate);
            Assert.Equal(2, music.Channels);
            Assert.Equal(11025, music.SampleCount);
            Assert.Equal(0.25, music.Duration.TotalSeconds, precision: 3);
            Assert.Equal(11025, music.MonoSamples.Length);
            float peak = music.MonoSamples.Span.ToArray().Max(Math.Abs);
            Assert.InRange(peak, 0.45f, 0.52f);
        }

        /// <summary>Relative music paths resolve against the installed plugin package directory.</summary>
        [Fact]
        public async Task AttachMusicAsync_WithRelativePath_ResolvesInsidePluginDirectory()
        {
            using var temp = new TemporaryAnalysisDirectory();
            string relative = Path.Combine("assets", "tone.wav");
            WriteSineWave(temp.File(relative), 22050, 1, 2205, 330, 0.25);
            using var service = new AudioAnalysisService();
            IAudioAnalysisHost host = service.CreateSession("tune.tests.analysis", temp.Root);

            await using IAttachedMusic music = await host.AttachMusicAsync(relative);

            Assert.Equal(Path.GetFullPath(temp.File(relative)), music.FilePath);
            Assert.Equal(22050, music.SampleRate);
            Assert.Equal(1, music.Channels);
            Assert.Equal(2205, music.SampleCount);
        }

        /// <summary>A missing music path fails cleanly instead of producing an empty attachment.</summary>
        [Fact]
        public async Task AttachMusicAsync_WhenFileIsMissing_ThrowsFileNotFound()
        {
            using var temp = new TemporaryAnalysisDirectory();
            using var service = new AudioAnalysisService();
            IAudioAnalysisHost host = service.CreateSession("tune.tests.analysis", temp.Root);

            await Assert.ThrowsAsync<FileNotFoundException>(() => host.AttachMusicAsync(temp.File("missing.wav")));
        }

        #endregion

        #region ==== STFT ====

        /// <summary>Host STFT produces complex STFT data and inverse STFT reconstructs a sine wave via NWaves.</summary>
        [Fact]
        public async Task StftAndIstft_WithHannWindow_RoundTripsMonoSamples()
        {
            const int sampleRate = 44100;
            const int windowSize = 1024;
            const int hop = 256;
            float[] samples = Sine(sampleRate, frames: 20000, hertz: 440, amplitude: 0.4);
            var options = new StftOptions
            {
                WindowSize = windowSize,
                HopLength = hop,
                Window = StftWindow.Hann
            };
            using var service = new AudioAnalysisService();
            IAudioAnalysisHost host = service.CreateSession("tune.tests.analysis", pluginDirectory: null);

            StftResult spectrogram = await host.StftAsync(samples, options);
            float[] reconstructed = await host.IstftAsync(spectrogram);

            Assert.Equal(windowSize, spectrogram.FftLength);
            Assert.Equal(windowSize, spectrogram.BinCount);
            Assert.True(spectrogram.FrameCount > 10);
            Assert.Equal(samples.Length, spectrogram.SourceSampleCount);
            Assert.Equal(samples.Length, reconstructed.Length);
            Assert.Equal(0, spectrogram.SampleRate);
            float[][] magnitude = spectrogram.GetMagnitude();
            Assert.Equal(spectrogram.FrameCount, magnitude.Length);
            Assert.Equal(spectrogram.BinCount, magnitude[0].Length);
            Assert.All(magnitude.SelectMany(row => row), value => Assert.True(float.IsFinite(value) && value >= 0f));

            float maxInteriorError = MaxInteriorError(samples, reconstructed, windowSize);
            Assert.True(maxInteriorError < 0.01f, $"Interior reconstruction error was {maxInteriorError}.");
            float peak = reconstructed.Max(Math.Abs);
            Assert.InRange(peak, 0.38f, 0.42f);
        }

        /// <summary>An attachment carries its source sample rate into STFT metadata and uses the same host wrapper.</summary>
        [Fact]
        public async Task AttachedMusic_Stft_CarriesSourceSampleRateAndReconstructs()
        {
            using var temp = new TemporaryAnalysisDirectory();
            string wav = WriteSineWave(temp.File("tone.wav"), sampleRate: 16000, channels: 1, frames: 8000, hertz: 500, amplitude: 0.5);
            using var service = new AudioAnalysisService();
            IAudioAnalysisHost host = service.CreateSession("tune.tests.analysis", temp.Root);
            await using IAttachedMusic music = await host.AttachMusicAsync(wav);

            StftResult spectrogram = await music.StftAsync(new StftOptions
            {
                WindowSize = 512,
                HopLength = 128,
                Window = StftWindow.Hamming
            });
            float[] reconstructed = await music.IstftAsync(spectrogram);

            Assert.Equal(16000, spectrogram.SampleRate);
            Assert.Equal(512, spectrogram.BinCount);
            Assert.True(spectrogram.FrameCount > 10);
            Assert.Equal(music.SampleCount, reconstructed.Length);
            Assert.True(MaxInteriorError(music.MonoSamples.ToArray(), reconstructed, 512) < 0.02f);
        }

        /// <summary>The host copies caller samples before scheduling, so later mutation cannot race the transform.</summary>
        [Fact]
        public async Task StftAsync_WithCallerBufferMutatedAfterCall_UsesCapturedSamples()
        {
            float[] samples = Sine(8000, 4000, 440, 0.5);
            using var service = new AudioAnalysisService();
            IAudioAnalysisHost host = service.CreateSession("tune.tests.analysis", pluginDirectory: null);

            Task<StftResult> pending = host.StftAsync(samples, new StftOptions { WindowSize = 256, HopLength = 64 });
            Array.Clear(samples);
            StftResult result = await pending;

            Assert.True(result.GetMagnitude().SelectMany(row => row).Max() > 1f);
        }

        /// <summary>Invalid DSP parameters are rejected by the host boundary.</summary>
        [Theory]
        [InlineData(0, 128, 0)]
        [InlineData(1024, 0, 0)]
        [InlineData(1024, 2000, 0)]
        [InlineData(1024, 256, 1000)]
        public async Task StftAsync_WithInvalidOptions_Throws(int windowSize, int hop, int fftLength)
        {
            using var service = new AudioAnalysisService();
            IAudioAnalysisHost host = service.CreateSession("tune.tests.analysis", pluginDirectory: null);

            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => host.StftAsync(
                new float[2048],
                new StftOptions { WindowSize = windowSize, HopLength = hop, FftLength = fftLength }));
        }

        #endregion

        #region ==== ONNX ====

        /// <summary>Opens the real tiny Add model and returns named typed tensors converted by the host.</summary>
        [Fact]
        public async Task OpenOnnxModelAsync_RunAsync_ReturnsExpectedNamedOutput()
        {
            string modelPath = Path.Combine(AppContext.BaseDirectory, "Analysis", "tiny_adder.onnx");
            using var service = new AudioAnalysisService();
            IAudioAnalysisHost host = service.CreateSession("tune.tests.analysis", Path.GetDirectoryName(modelPath));
            await using IOnnxModel model = await host.OpenOnnxModelAsync("tiny_adder.onnx");

            Assert.Equal("tiny_adder.onnx", model.ModelName);
            Assert.Equal(new[] { "x", "y" }, model.Inputs.Select(input => input.Name).ToArray());
            Assert.Equal(new[] { "z" }, model.Outputs.Select(output => output.Name).ToArray());
            OnnxTensorInfo inputInfo = model.Inputs[0];
            Assert.Equal(OnnxTensorElementType.Float, inputInfo.ElementType);
            Assert.Equal(new[] { 1, 4 }, inputInfo.Dimensions.ToArray());

            OnnxInferenceResult result = await model.RunAsync(new Dictionary<string, OnnxTensor>
            {
                ["x"] = OnnxTensor.Float(new[] { 1f, 2f, 3f, 4f }, 1, 4),
                ["y"] = OnnxTensor.Float(new[] { 10f, 20f, 30f, 40f }, 1, 4)
            });

            OnnxTensor output = result.GetOutput("z");
            Assert.Equal(OnnxTensorElementType.Float, output.ElementType);
            Assert.Equal(new[] { 1, 4 }, output.Shape.ToArray());
            Assert.Equal(new[] { 11f, 22f, 33f, 44f }, output.FloatValues.ToArray());
            Assert.True(result.Elapsed >= TimeSpan.Zero);
        }

        /// <summary>Models can be loaded from embedded-resource-style bytes without a filesystem path.</summary>
        [Fact]
        public async Task OpenOnnxModelAsync_FromBytes_RunsTheSameModel()
        {
            byte[] payload = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Analysis", "tiny_adder.onnx"));
            using var service = new AudioAnalysisService();
            IAudioAnalysisHost host = service.CreateSession("tune.tests.analysis", pluginDirectory: null);
            await using IOnnxModel model = await host.OpenOnnxModelAsync(payload);

            OnnxInferenceResult result = await model.RunAsync(new Dictionary<string, OnnxTensor>
            {
                ["x"] = OnnxTensor.Float(new[] { 1f, 1f, 1f, 1f }, 1, 4),
                ["y"] = OnnxTensor.Float(new[] { 2f, 3f, 4f, 5f }, 1, 4)
            });

            Assert.Equal("onnx-memory-model", model.ModelName);
            Assert.Equal(new[] { 3f, 4f, 5f, 6f }, result.GetOutput("z").FloatValues.ToArray());
        }

        /// <summary>An attached music file can be sent directly through a host-opened model via the fluent API.</summary>
        [Fact]
        public async Task AttachedMusic_InferAsync_RunsThroughHostTaskStack()
        {
            using var temp = new TemporaryAnalysisDirectory();
            string wav = WriteSineWave(temp.File("tone.wav"), 16000, 1, 1600, 440, 0.5);
            string modelPath = Path.Combine(AppContext.BaseDirectory, "Analysis", "tiny_adder.onnx");
            using var service = new AudioAnalysisService();
            IAudioAnalysisHost host = service.CreateSession("tune.tests.analysis", temp.Root);
            await using IAttachedMusic music = await host.AttachMusicAsync(wav);
            await using IOnnxModel model = await host.OpenOnnxModelAsync(modelPath);
            float[] firstFrames = music.MonoSamples.Slice(0, 4).ToArray();

            OnnxInferenceResult result = await music.InferAsync(model, new Dictionary<string, OnnxTensor>
            {
                ["x"] = OnnxTensor.Float(firstFrames, 1, 4),
                ["y"] = OnnxTensor.Float(new[] { 1f, 1f, 1f, 1f }, 1, 4)
            });

            OnnxTensor output = result.GetOutput("z");
            Assert.Equal(4, output.ElementCount);
            for (int index = 0; index < 4; index++)
                Assert.Equal(firstFrames[index] + 1f, output.FloatValues.Span[index], precision: 5);
        }

        /// <summary>Tensor factories validate shape/data agreement and unsupported element access.</summary>
        [Fact]
        public void OnnxTensor_WithMismatchedShapeOrWrongAccessor_Throws()
        {
            Assert.Throws<ArgumentException>(() => OnnxTensor.Float(new[] { 1f, 2f, 3f }, 2, 2));
            Assert.Throws<ArgumentOutOfRangeException>(() => OnnxTensor.Float(new[] { 1f }, 0));
            OnnxTensor tensor = OnnxTensor.Int64(new long[] { 1, 2 }, 2);
            Assert.Throws<InvalidOperationException>(() => tensor.FloatValues);
            Assert.Equal(new long[] { 1, 2 }, tensor.Int64Values.ToArray());
        }

        /// <summary>Disposing a plugin session cancels/disposes every attachment and model it owns and closes its facade.</summary>
        [Fact]
        public async Task SessionDispose_ReleasesOwnedResourcesAndRejectsFurtherWork()
        {
            using var temp = new TemporaryAnalysisDirectory();
            string wav = WriteSineWave(temp.File("tone.wav"), 8000, 1, 1600, 300, 0.5);
            string modelPath = Path.Combine(AppContext.BaseDirectory, "Analysis", "tiny_adder.onnx");
            using var service = new AudioAnalysisService();
            IAudioAnalysisHost host = service.CreateSession("tune.tests.analysis", temp.Root);
            await using IAttachedMusic music = await host.AttachMusicAsync(wav);
            await using IOnnxModel model = await host.OpenOnnxModelAsync(modelPath);
            ((IDisposable)host).Dispose();

            Assert.Throws<ObjectDisposedException>(() => music.SampleRate);
            await Assert.ThrowsAsync<ObjectDisposedException>(() => host.AttachMusicAsync(wav));
            await Assert.ThrowsAsync<ObjectDisposedException>(() => model.RunAsync(new Dictionary<string, OnnxTensor>
            {
                ["x"] = OnnxTensor.Float(new[] { 1f, 2f, 3f, 4f }, 1, 4),
                ["y"] = OnnxTensor.Float(new[] { 1f, 2f, 3f, 4f }, 1, 4)
            }));
        }

        /// <summary>Bad models and missing files fail with host-level diagnostics.</summary>
        [Fact]
        public async Task OpenOnnxModelAsync_WithMissingPathOrBadBytes_ReportsFailure()
        {
            using var temp = new TemporaryAnalysisDirectory();
            using var service = new AudioAnalysisService();
            IAudioAnalysisHost host = service.CreateSession("tune.tests.analysis", temp.Root);

            await Assert.ThrowsAsync<FileNotFoundException>(() => host.OpenOnnxModelAsync("missing.onnx"));
            await Assert.ThrowsAsync<ArgumentException>(() => host.OpenOnnxModelAsync(ReadOnlyMemory<byte>.Empty));
            await Assert.ThrowsAsync<InvalidDataException>(() => host.OpenOnnxModelAsync(new byte[] { 1, 2, 3, 4 }));
        }

        #endregion

        #region ==== Helpers ====

        private static float[] Sine(int sampleRate, int frames, double hertz, double amplitude)
        {
            var samples = new float[frames];
            for (int index = 0; index < frames; index++)
                samples[index] = (float)(amplitude * Math.Sin(2 * Math.PI * hertz * index / sampleRate));
            return samples;
        }

        private static float MaxInteriorError(float[] original, float[] reconstructed, int margin)
        {
            float maximum = 0f;
            int start = Math.Min(margin, Math.Max(0, original.Length - 1));
            int end = Math.Max(start, original.Length - margin);
            for (int index = start; index < end; index++)
                maximum = Math.Max(maximum, Math.Abs(original[index] - reconstructed[index]));
            return maximum;
        }

        private static string WriteSineWave(string path, int sampleRate, int channels, int frames, double hertz, double amplitude)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            const short pcm = 1;
            const short bits = 16;
            int dataBytes = frames * channels * bits / 8;
            using var stream = File.Create(path);
            using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: false);
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(36 + dataBytes);
            writer.Write(Encoding.ASCII.GetBytes("WAVE"));
            writer.Write(Encoding.ASCII.GetBytes("fmt "));
            writer.Write(16);
            writer.Write(pcm);
            writer.Write((short)channels);
            writer.Write(sampleRate);
            writer.Write(sampleRate * channels * bits / 8);
            writer.Write((short)(channels * bits / 8));
            writer.Write(bits);
            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write(dataBytes);
            for (int frame = 0; frame < frames; frame++)
            {
                short value = (short)Math.Round(amplitude * short.MaxValue * Math.Sin(2 * Math.PI * hertz * frame / sampleRate));
                for (int channel = 0; channel < channels; channel++)
                    writer.Write(value);
            }

            return path;
        }

        private sealed class TemporaryAnalysisDirectory : IDisposable
        {
            public TemporaryAnalysisDirectory()
            {
                string name = "Tune.Analysis.Tests." + Guid.NewGuid().ToString("N");
                string[] parents =
                {
                    Path.GetTempPath(),
                    Path.Combine(AppContext.BaseDirectory, "test-temp"),
                    Path.Combine(Directory.GetCurrentDirectory(), "test-temp")
                };
                foreach (string parent in parents.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    try
                    {
                        string candidate = Path.Combine(parent, name);
                        Directory.CreateDirectory(candidate);
                        Root = candidate;
                        return;
                    }
                    catch (UnauthorizedAccessException)
                    {
                    }
                    catch (DirectoryNotFoundException)
                    {
                    }
                }

                throw new IOException("No writable directory is available for analysis test fixtures.");
            }

            public string Root { get; } = string.Empty;

            public string File(string relativePath) => Path.Combine(Root, relativePath);

            public void Dispose()
            {
                try
                {
                    if (Directory.Exists(Root))
                        Directory.Delete(Root, recursive: true);
                }
                catch
                {
                }
            }
        }

        #endregion
    }
}
