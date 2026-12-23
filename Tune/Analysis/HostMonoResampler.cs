using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Tune.Analysis
{
    /// <summary>Band-limited host resampling for mono analysis buffers.</summary>
    internal static class HostMonoResampler
    {
        public static float[] Resample(ReadOnlySpan<float> input, int sourceSampleRate, int targetSampleRate)
        {
            if (sourceSampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(sourceSampleRate));
            if (targetSampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(targetSampleRate));
            if (input.IsEmpty) return Array.Empty<float>();
            if (sourceSampleRate == targetSampleRate) return input.ToArray();

            var source = new MonoSampleProvider(input.ToArray(), sourceSampleRate);
            var resampler = new WdlResamplingSampleProvider(source, targetSampleRate);
            var result = new List<float>((int)Math.Ceiling(input.Length * (double)targetSampleRate / sourceSampleRate) + 128);
            var block = new float[8192];
            int read;
            while ((read = resampler.Read(block.AsSpan())) > 0)
            {
                for (int i = 0; i < read; i++)
                    result.Add(block[i]);
            }
            return result.ToArray();
        }

        private sealed class MonoSampleProvider : ISampleProvider
        {
            private readonly float[] _samples;
            private int _position;

            public MonoSampleProvider(float[] samples, int sampleRate)
            {
                _samples = samples;
                WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 1);
            }

            public WaveFormat WaveFormat { get; }

            public int Read(Span<float> buffer)
            {
                int available = Math.Min(buffer.Length, _samples.Length - _position);
                if (available <= 0) return 0;
                _samples.AsSpan(_position, available).CopyTo(buffer);
                _position += available;
                return available;
            }
        }
    }
}
