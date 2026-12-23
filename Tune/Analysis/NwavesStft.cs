using NWaves.Transforms;
using NWaves.Windows;
using Tune.ExtendView.Contracts;

namespace Tune.Analysis
{
    /// <summary>
    /// Thin host adapter over NWaves. Tune owns the transform implementation and validates all
    /// parameters; plugins only exchange plain <see cref="StftResult"/> data contracts.
    /// </summary>
    internal static class NwavesStft
    {
        public static StftResult Forward(
            float[] samples,
            int sampleRate,
            StftOptions? options,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(samples);
            if (samples.Length == 0)
                throw new ArgumentException("At least one mono sample is required for STFT.", nameof(samples));

            options ??= new StftOptions();
            Validate(options);

            cancellationToken.ThrowIfCancellationRequested();
            var transform = new Stft(
                options.WindowSize,
                options.HopLength,
                MapWindow(options.Window),
                options.ResolvedFftLength);
            List<(float[] Real, float[] Imaginary)> spectra = transform.Direct(samples);
            cancellationToken.ThrowIfCancellationRequested();
            StftFrame[] frames = spectra
                .Select(pair => new StftFrame(pair.Real, pair.Imaginary))
                .ToArray();
            return new StftResult(options, sampleRate, samples.Length, frames);
        }

        public static float[] Inverse(StftResult spectrogram, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(spectrogram);
            Validate(spectrogram.Options);
            if (spectrogram.FrameCount == 0)
                throw new ArgumentException("The STFT result contains no frames.", nameof(spectrogram));
            if (spectrogram.Frames.Any(frame => frame.BinCount != spectrogram.FftLength))
                throw new ArgumentException("STFT frame width does not match the configured FFT length.", nameof(spectrogram));

            cancellationToken.ThrowIfCancellationRequested();
            var transform = new Stft(
                spectrogram.Options.WindowSize,
                spectrogram.Options.HopLength,
                MapWindow(spectrogram.Options.Window),
                spectrogram.Options.ResolvedFftLength);
            var complexFrames = spectrogram.Frames
                .Select(frame => (frame.Real.ToArray(), frame.Imaginary.ToArray()))
                .ToList();
            float[] reconstructed = transform.Inverse(complexFrames, perfectReconstruction: true);
            cancellationToken.ThrowIfCancellationRequested();

            int sourceCount = spectrogram.SourceSampleCount;
            if (sourceCount <= 0)
                return reconstructed;

            if (reconstructed.Length == sourceCount)
                return reconstructed;

            Array.Resize(ref reconstructed, sourceCount);
            return reconstructed;
        }

        private static void Validate(StftOptions options)
        {
            if (options.WindowSize < 4)
                throw new ArgumentOutOfRangeException(nameof(options), "WindowSize must be at least 4.");
            if (options.HopLength <= 0 || options.HopLength > options.WindowSize)
                throw new ArgumentOutOfRangeException(nameof(options), "HopLength must be between 1 and WindowSize.");
            if (options.FftLength < 0 || (options.FftLength != 0 && options.FftLength < options.WindowSize))
                throw new ArgumentOutOfRangeException(nameof(options), "FftLength must be zero or at least WindowSize.");
            int fftLength = options.ResolvedFftLength;
            if ((fftLength & (fftLength - 1)) != 0)
                throw new ArgumentOutOfRangeException(nameof(options), "FftLength must be a power of two.");
        }

        private static WindowType MapWindow(StftWindow window) => window switch
        {
            StftWindow.Hann => WindowType.Hann,
            StftWindow.Hamming => WindowType.Hamming,
            StftWindow.Blackman => WindowType.Blackman,
            StftWindow.Rectangular => WindowType.Rectangular,
            _ => throw new ArgumentOutOfRangeException(nameof(window), window, "Unsupported STFT window.")
        };
    }
}
