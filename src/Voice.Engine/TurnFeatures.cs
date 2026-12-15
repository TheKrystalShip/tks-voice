namespace TheKrystalShip.Voice.Engine;

/// <summary>
/// The input Smart Turn reads: Whisper-style log-mel features of the last eight seconds of speech.
/// </summary>
/// <remarks>
/// <para>
/// <b>It reproduces the model's own extractor, not an approximation of it.</b> The last 8 s of 16 kHz
/// mono audio (zeros in front when it is shorter) is normalised to zero mean and unit variance over the
/// whole window, padding included, then taken through Whisper's features: a 400-point transform every
/// 160 samples under a periodic Hann window, reflect padding of 200, 80 Slaney mel bands over 0 to
/// 8000 Hz, log10 with a floor, the last frame dropped, a clamp 8 below the maximum, and
/// <c>(x + 4) / 4</c>. The result is the model's <c>input_features</c>, 80 bands by 800 frames.
/// </para>
/// <para>
/// Arithmetic is in double, as the reference's is. The transform is a mixed-radix one for
/// 400 = 2^4 * 5^2, which no power-of-two algorithm covers, and takes two real frames per complex
/// transform.
/// </para>
/// </remarks>
internal static class TurnFeatures
{
    public const int SampleRate = 16000;
    public const int WindowSamples = 8 * SampleRate;
    public const int Bands = 80;
    public const int Frames = 800;

    private const int Fft = 400;
    private const int Hop = 160;
    private const int Bins = Fft / 2 + 1;

    private static readonly int[] Factors = [2, 2, 2, 2, 5, 5];
    private static readonly double[] TwiddleRe = new double[Fft];
    private static readonly double[] TwiddleIm = new double[Fft];
    private static readonly double[] Hann = new double[Fft];
    private static readonly double[] Mel = MelFilters();

    static TurnFeatures()
    {
        for (int k = 0; k < Fft; k++)
        {
            TwiddleRe[k] = Math.Cos(2 * Math.PI * k / Fft);
            TwiddleIm[k] = -Math.Sin(2 * Math.PI * k / Fft);
            Hann[k] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * k / Fft);
        }
    }

    /// <summary>16-bit little-endian PCM as floats in -1 to 1.</summary>
    public static float[] FromPcm16(ReadOnlySpan<byte> pcm)
    {
        float[] samples = new float[pcm.Length / 2];
        for (int i = 0; i < samples.Length; i++)
            samples[i] = (short)(pcm[2 * i] | (pcm[2 * i + 1] << 8)) / 32768f;
        return samples;
    }

    /// <summary>The model's <c>input_features</c> for <paramref name="audio"/>, band-major, batch of one.</summary>
    public static float[] Compute(ReadOnlySpan<float> audio)
    {
        float[] x = new float[WindowSamples];
        if (audio.Length >= WindowSamples) audio[^WindowSamples..].CopyTo(x);
        else audio.CopyTo(x.AsSpan(WindowSamples - audio.Length));

        double mean = 0;
        for (int i = 0; i < WindowSamples; i++) mean += x[i];
        mean /= WindowSamples;

        double variance = 0;
        for (int i = 0; i < WindowSamples; i++)
        {
            double d = x[i] - mean;
            variance += d * d;
        }

        double scale = 1 / Math.Sqrt(variance / WindowSamples + 1e-7);

        // Normalised and reflect-padded by half a window on each side.
        const int pad = Fft / 2;
        double[] padded = new double[WindowSamples + 2 * pad];
        for (int i = 0; i < WindowSamples; i++) padded[pad + i] = (x[i] - mean) * scale;
        for (int i = 0; i < pad; i++)
        {
            padded[i] = padded[2 * pad - i];
            padded[pad + WindowSamples + i] = padded[pad + WindowSamples - 2 - i];
        }

        double[] logMel = new double[Bands * Frames];
        double[] inRe = new double[Fft], inIm = new double[Fft];
        double[] outRe = new double[Fft], outIm = new double[Fft];
        double[] scratchRe = new double[5], scratchIm = new double[5];
        double[][] power = [new double[Bins], new double[Bins]];
        double max = double.NegativeInfinity;

        for (int t = 0; t < Frames; t += 2)
        {
            for (int n = 0; n < Fft; n++)
            {
                inRe[n] = padded[t * Hop + n] * Hann[n];
                inIm[n] = padded[(t + 1) * Hop + n] * Hann[n];
            }

            Transform(inRe, inIm, 0, 1, Fft, outRe, outIm, 0, 0, scratchRe, scratchIm);

            // Two real signals went in as one complex one; their spectra come apart by symmetry.
            for (int k = 0; k < Bins; k++)
            {
                int k2 = (Fft - k) % Fft;
                double ar = 0.5 * (outRe[k] + outRe[k2]), ai = 0.5 * (outIm[k] - outIm[k2]);
                power[0][k] = ar * ar + ai * ai;
                double br = 0.5 * (outIm[k] + outIm[k2]), bi = -0.5 * (outRe[k] - outRe[k2]);
                power[1][k] = br * br + bi * bi;
            }

            for (int j = 0; j < 2; j++)
            {
                for (int m = 0; m < Bands; m++)
                {
                    double sum = 0;
                    int row = m * Bins;
                    double[] p = power[j];
                    for (int k = 0; k < Bins; k++) sum += Mel[row + k] * p[k];

                    double l = Math.Log10(Math.Max(1e-10, sum));
                    logMel[m * Frames + t + j] = l;
                    if (l > max) max = l;
                }
            }
        }

        float[] features = new float[Bands * Frames];
        double floor = max - 8;
        for (int i = 0; i < features.Length; i++)
            features[i] = (float)((Math.Max(logMel[i], floor) + 4) / 4);
        return features;
    }

    // Slaney mel scale with area normalisation: linear below 1 kHz, logarithmic above.
    private static double HzToMel(double f) =>
        f >= 1000 ? 15 + Math.Log(f / 1000) * (27 / Math.Log(6.4)) : 3 * f / 200;

    private static double MelToHz(double m) =>
        m >= 15 ? 1000 * Math.Exp(Math.Log(6.4) / 27 * (m - 15)) : 200 * m / 3;

    private static double[] MelFilters()
    {
        double lo = HzToMel(0), hi = HzToMel(SampleRate / 2.0);
        double[] points = new double[Bands + 2];
        for (int i = 0; i < points.Length; i++) points[i] = MelToHz(lo + (hi - lo) * i / (Bands + 1));

        double[] filters = new double[Bands * Bins];
        for (int m = 0; m < Bands; m++)
        {
            double norm = 2 / (points[m + 2] - points[m]);
            for (int k = 0; k < Bins; k++)
            {
                double hz = SampleRate / 2.0 * k / (Bins - 1);
                double down = -(points[m] - hz) / (points[m + 1] - points[m]);
                double up = (points[m + 2] - hz) / (points[m + 2] - points[m + 1]);
                filters[m * Bins + k] = Math.Max(0, Math.Min(down, up)) * norm;
            }
        }

        return filters;
    }

    // out[o..o+n) = the transform of in[i], in[i+s], ... (n points); level indexes Factors.
    private static void Transform(
        double[] inRe, double[] inIm, int i, int s, int n,
        double[] outRe, double[] outIm, int o, int level, double[] scratchRe, double[] scratchIm)
    {
        if (n == 1)
        {
            outRe[o] = inRe[i];
            outIm[o] = inIm[i];
            return;
        }

        int p = Factors[level], m = n / p;
        for (int r = 0; r < p; r++)
            Transform(inRe, inIm, i + r * s, s * p, m, outRe, outIm, o + r * m, level + 1, scratchRe, scratchIm);

        int stride = Fft / n;
        for (int k = 0; k < m; k++)
        {
            for (int r = 0; r < p; r++)
            {
                int w = r * k * stride % Fft;
                double a = outRe[o + r * m + k], b = outIm[o + r * m + k];
                scratchRe[r] = a * TwiddleRe[w] - b * TwiddleIm[w];
                scratchIm[r] = a * TwiddleIm[w] + b * TwiddleRe[w];
            }

            for (int q = 0; q < p; q++)
            {
                double re = 0, im = 0;
                for (int r = 0; r < p; r++)
                {
                    int w = r * q * m * stride % Fft;
                    re += scratchRe[r] * TwiddleRe[w] - scratchIm[r] * TwiddleIm[w];
                    im += scratchRe[r] * TwiddleIm[w] + scratchIm[r] * TwiddleRe[w];
                }

                outRe[o + k + q * m] = re;
                outIm[o + k + q * m] = im;
            }
        }
    }
}
