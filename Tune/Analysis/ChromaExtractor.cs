namespace Tune.Analysis
{
    internal sealed record ChromaFeatures(double[] Chroma, int Frames);

    /// <summary>
    /// Host-side semitone power chroma used by analysis bridges that need a compact tonal summary
    /// without copying the full PCM buffer to a plugin process.
    /// </summary>
    internal static class ChromaExtractor
    {
        private const int FftSize = 8192;
        private const int HopSize = 2048;
        private const double MinFrequency = 55.0;
        private const double MaxFrequency = 2093.01;
        private static readonly Lazy<FftPlan> Plan = new(() => new FftPlan(FftSize));

        public static ChromaFeatures Extract(ReadOnlySpan<float> samples, int sampleRate)
        {
            if (samples.IsEmpty) throw new ArgumentException("Samples are required.", nameof(samples));
            if (sampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(sampleRate));
            FftPlan plan = Plan.Value;
            var real = new double[FftSize];
            var imaginary = new double[FftSize];
            var window = new double[FftSize];
            for (int i = 0; i < FftSize; i++)
                window[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (FftSize - 1));

            int minBin = Math.Max(1, (int)Math.Floor(MinFrequency * FftSize / sampleRate));
            int maxBin = Math.Min((FftSize >> 1) - 1, (int)Math.Ceiling(MaxFrequency * FftSize / sampleRate));
            var binPitch = new sbyte[maxBin + 1];
            Array.Fill(binPitch, (sbyte)-1);
            for (int k = minBin; k <= maxBin; k++)
            {
                double frequency = k * (double)sampleRate / FftSize;
                double midi = 69 + 12 * Math.Log2(frequency / 440.0);
                int nearest = (int)Math.Round(midi);
                if (Math.Abs(midi - nearest) <= 0.41) binPitch[k] = (sbyte)((nearest % 12 + 12) % 12);
            }

            var chroma = new double[12];
            var frameChroma = new double[12];
            int frameCount = Math.Max(1, (int)Math.Ceiling((double)samples.Length / HopSize));
            int usedFrames = 0;
            for (int frame = 0; frame < frameCount; frame++)
            {
                int offset = frame * HopSize;
                for (int i = 0; i < FftSize; i++)
                {
                    int at = offset + i;
                    real[i] = (at < samples.Length ? samples[at] : 0f) * window[i];
                    imaginary[i] = 0;
                }
                FftInPlace(real, imaginary, plan);
                Array.Clear(frameChroma);
                double frameEnergy = 0;
                for (int k = minBin; k <= maxBin; k++)
                {
                    sbyte pitch = binPitch[k];
                    if (pitch < 0) continue;
                    double power = real[k] * real[k] + imaginary[k] * imaginary[k];
                    frameChroma[pitch] += power;
                    frameEnergy += power;
                }
                if (!(frameEnergy > 1e-10) || !double.IsFinite(frameEnergy)) continue;
                for (int pc = 0; pc < 12; pc++) chroma[pc] += frameChroma[pc] / frameEnergy;
                usedFrames++;
            }
            double total = 0;
            for (int pc = 0; pc < 12; pc++) total += chroma[pc];
            if (total > 0)
            {
                for (int pc = 0; pc < 12; pc++) chroma[pc] /= total;
            }
            return new ChromaFeatures(chroma, usedFrames);
        }

        private static void FftInPlace(double[] real, double[] imaginary, FftPlan plan)
        {
            int n = plan.Size;
            for (int i = 0; i < n; i++)
            {
                int j = plan.Reverse[i];
                if (j <= i) continue;
                (real[i], real[j]) = (real[j], real[i]);
                (imaginary[i], imaginary[j]) = (imaginary[j], imaginary[i]);
            }
            for (int size = 2; size <= n; size <<= 1)
            {
                int half = size >> 1;
                int twiddleStep = n / size;
                for (int offset = 0; offset < n; offset += size)
                {
                    for (int j = 0, k = 0; j < half; j++, k += twiddleStep)
                    {
                        int even = offset + j;
                        int odd = even + half;
                        double wr = plan.Cos[k];
                        double wi = plan.Sin[k];
                        double xr = real[odd];
                        double xi = imaginary[odd];
                        double tr = xr * wr - xi * wi;
                        double ti = xr * wi + xi * wr;
                        real[odd] = real[even] - tr;
                        imaginary[odd] = imaginary[even] - ti;
                        real[even] += tr;
                        imaginary[even] += ti;
                    }
                }
            }
        }

        private sealed class FftPlan
        {
            public FftPlan(int n)
            {
                Size = n;
                int stages = (int)Math.Log2(n);
                Reverse = new int[n];
                for (int i = 0; i < n; i++)
                {
                    int x = i;
                    int r = 0;
                    for (int bit = 0; bit < stages; bit++)
                    {
                        r = (r << 1) | (x & 1);
                        x >>= 1;
                    }
                    Reverse[i] = r;
                }
                int half = n >> 1;
                Cos = new double[half];
                Sin = new double[half];
                for (int i = 0; i < half; i++)
                {
                    double angle = 2 * Math.PI * i / n;
                    Cos[i] = Math.Cos(angle);
                    Sin[i] = -Math.Sin(angle);
                }
            }

            public int Size { get; }
            public int[] Reverse { get; }
            public double[] Cos { get; }
            public double[] Sin { get; }
        }
    }
}
