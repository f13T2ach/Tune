using System.IO;
using System.Text;
using Tune.Analysis;
using Tune.ExtendView.Contracts;
using Tune.ExtendView.Hosting;
using Tune.Tests.ExtendView;
using Tune.Tests.ExtendView.Hosting;
using Xunit;

#pragma warning disable xUnit1051 // This test awaits each scoped analysis call directly.

namespace Tune.Tests.Analysis
{
    /// <summary>Verifies the plugin context exposes a scoped host boundary without leaking host objects.</summary>
    public class AudioAnalysisContextTests
    {
        /// <summary>Root contexts fall closed; plugin contexts get package-scoped analysis and clean up on scope dispose.</summary>
        [Fact]
        public async Task ForPlugin_CreatesScopedAnalysisThatIsReleasedWithThePluginContext()
        {
            using var service = new AudioAnalysisService();
            var root = new ExtendViewContext(
                new FakeLevels(),
                new FakeLimiter(),
                new FakePlayback(),
                navigationFactory: null,
                analysisFactory: service);
            Assert.Same(NullAudioAnalysisHost.Instance, root.Analysis);
            Assert.Null(root.PluginDirectory);
            Assert.False(root.IsPluginScoped);

            string rootDirectory = Path.Combine(AppContext.BaseDirectory, "test-temp", "Tune.Context." + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(rootDirectory);
            try
            {
                ExtendViewContext scoped = root.ForPlugin("tune.tests.context", rootDirectory);
                Assert.True(scoped.IsPluginScoped);
                Assert.Equal(Path.GetFullPath(rootDirectory), scoped.PluginDirectory);
                Assert.Same(scoped, scoped.ForPlugin("tune.tests.context"));
                Assert.NotSame(NullAudioAnalysisHost.Instance, scoped.Analysis);

                string wav = Path.Combine(rootDirectory, "tone.wav");
                WriteShortWav(wav);
                await using IAttachedMusic music = await scoped.Analysis.AttachMusicAsync("tone.wav");
                Assert.True(music.SampleCount > 0);

                scoped.Dispose();

                Assert.Throws<ObjectDisposedException>(() => music.SampleRate);
                root.Dispose();
            }
            finally
            {
                try
                {
                    Directory.Delete(rootDirectory, recursive: true);
                }
                catch
                {
                }
            }
        }

        /// <summary>The plugin manager creates one analysis scope per activation and disposes it on disable, reload, uninstall, and shutdown.</summary>
        [Fact]
        public void PluginManager_Lifecycle_DisposesScopedAnalysisWithThePlugin()
        {
            StaRunner.Run(() =>
            {
                using var temp = new TemporaryPluginStore();
                var factory = new RecordingAnalysisFactory();
                using var root = new ExtendViewContext(
                    new FakeLevels(),
                    new FakeLimiter(),
                    new FakePlayback(),
                    navigationFactory: null,
                    analysisFactory: factory);
                using var manager = new ExtendViewPluginManager(temp.Store, Path.Combine(AppContext.BaseDirectory, "BundledPlugins"), root);

                Assert.Equal(3, factory.Created);
                Assert.Equal(0, factory.Disposed);
                Assert.All(factory.Directories, directory => Assert.True(Directory.Exists(directory)));

                Assert.True(manager.DisablePackage("tune.extendview.loudness").Succeeded);
                Assert.Equal(1, factory.Disposed);
                Assert.Equal(2, manager.ActivePages.Count);

                Assert.True(manager.ReloadPackage("tune.extendview.spectrum").Succeeded);
                Assert.Equal(4, factory.Created);
                Assert.Equal(2, factory.Disposed);
                Assert.True(manager.EnablePackage("tune.extendview.loudness").Succeeded);
                Assert.Equal(5, factory.Created);

                Assert.True(manager.UninstallPackage("tune.extendview.spectrum").Succeeded);
                Assert.Equal(3, factory.Disposed);
                Assert.Equal(2, manager.ActivePages.Count);

                manager.Dispose();
                Assert.Equal(5, factory.Disposed);
            });
        }

        private static void WriteShortWav(string path)
        {
            const int sampleRate = 8000;
            const int frames = 800;
            const int dataBytes = frames * 2;
            using var stream = File.Create(path);
            using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: false);
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(36 + dataBytes);
            writer.Write(Encoding.ASCII.GetBytes("WAVE"));
            writer.Write(Encoding.ASCII.GetBytes("fmt "));
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(sampleRate);
            writer.Write(sampleRate * 2);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write(dataBytes);
            for (int frame = 0; frame < frames; frame++)
                writer.Write((short)(short.MaxValue * 0.25 * Math.Sin(2 * Math.PI * 440 * frame / sampleRate)));
        }

        private sealed class RecordingAnalysisFactory : IAudioAnalysisSessionFactory
        {
            public int Created { get; private set; }
            public int Disposed { get; private set; }
            public List<string?> Directories { get; } = new();

            public IAudioAnalysisHost CreateSession(string pluginId, string? pluginDirectory)
            {
                Created++;
                Directories.Add(pluginDirectory);
                return new RecordingAnalysisHost(this);
            }

            private sealed class RecordingAnalysisHost : IAudioAnalysisHost, IDisposable
            {
                private readonly RecordingAnalysisFactory _owner;
                private bool _disposed;

                public RecordingAnalysisHost(RecordingAnalysisFactory owner) => _owner = owner;

                public void Dispose()
                {
                    if (_disposed)
                        return;
                    _disposed = true;
                    _owner.Disposed++;
                }

                private static Task<T> Unsupported<T>() =>
                    Task.FromException<T>(new NotSupportedException());

                public Task<IAttachedMusic> AttachMusicAsync(string musicFilePath, CancellationToken cancellationToken = default) =>
                    Unsupported<IAttachedMusic>();

                public Task<IOnnxModel> OpenOnnxModelAsync(string modelPath, CancellationToken cancellationToken = default) =>
                    Unsupported<IOnnxModel>();

                public Task<IOnnxModel> OpenOnnxModelAsync(ReadOnlyMemory<byte> modelBytes, CancellationToken cancellationToken = default) =>
                    Unsupported<IOnnxModel>();

                public Task<StftResult> StftAsync(ReadOnlyMemory<float> monoSamples, StftOptions? options = null, CancellationToken cancellationToken = default) =>
                    Unsupported<StftResult>();

                public Task<float[]> IstftAsync(StftResult spectrogram, CancellationToken cancellationToken = default) =>
                    Unsupported<float[]>();

                public Task<OnnxInferenceResult> RunOnnxAsync(
                    IOnnxModel model,
                    IReadOnlyDictionary<string, OnnxTensor> inputs,
                    CancellationToken cancellationToken = default) =>
                    Unsupported<OnnxInferenceResult>();
            }
        }
    }
}
