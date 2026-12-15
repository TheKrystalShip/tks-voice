using System.Diagnostics;
using System.Globalization;

using Microsoft.Extensions.Logging.Abstractions;

using TheKrystalShip.Voice.Engine;

using Xunit;
using Xunit.Abstractions;

namespace Voice.Tests;

/// <summary>
/// Measures the end-of-turn verdict against the official implementation, on this host.
/// </summary>
/// <remarks>
/// <b>Not part of the suite.</b> It needs the model file and a directory of 16 kHz mono WAV files, so
/// it is skipped unless <c>TURN_MEASURE=1</c>. For each file it writes the features it computed
/// (<c>TURN_OUT/name.f32</c>, little-endian singles, band-major) and the probability
/// (<c>name.prob</c>), for a script to hold against the official extractor's, and reports how long the
/// features and the model take on <c>TURN_THREADS</c> (default 2) threads. <c>TURN_MODEL</c> names the
/// model; the default is the one the daemon loads.
/// </remarks>
public class TurnMeasurement(ITestOutputHelper output)
{
    [Fact]
    public void TheVerdictIsMeasuredAgainstTheOfficialOne()
    {
        if (Environment.GetEnvironmentVariable("TURN_MEASURE") != "1")
        {
            output.WriteLine("NOT RUN — set TURN_MEASURE=1, TURN_CASES=<wav directory>, TURN_OUT=<directory>.");
            return;
        }

        string model = Environment.GetEnvironmentVariable("TURN_MODEL")
            ?? "/var/lib/tks-voice/models/smart-turn-v3.2-gpu.onnx";
        string cases = Environment.GetEnvironmentVariable("TURN_CASES")!;
        string outDir = Environment.GetEnvironmentVariable("TURN_OUT")!;
        int threads = int.Parse(Environment.GetEnvironmentVariable("TURN_THREADS") ?? "2", CultureInfo.InvariantCulture);

        Directory.CreateDirectory(outDir);
        using var verdict = new TurnVerdict(model, threads, NullLogger.Instance);
        Assert.True(verdict.IsAvailable, verdict.Detail);

        foreach (string path in Directory.GetFiles(cases, "*.wav").Order())
        {
            string name = Path.GetFileNameWithoutExtension(path);
            byte[] pcm = File.ReadAllBytes(path)[44..];

            float[] features = TurnFeatures.Compute(TurnFeatures.FromPcm16(pcm));
            byte[] raw = new byte[features.Length * 4];
            Buffer.BlockCopy(features, 0, raw, 0, raw.Length);
            File.WriteAllBytes(Path.Combine(outDir, name + ".f32"), raw);

            double probability = verdict.Run(features);
            File.WriteAllText(Path.Combine(outDir, name + ".prob"),
                probability.ToString("R", CultureInfo.InvariantCulture));

            var featureTimes = new List<double>();
            var totalTimes = new List<double>();
            for (int i = 0; i < 25; i++)
            {
                var timer = Stopwatch.StartNew();
                float[] f = TurnFeatures.Compute(TurnFeatures.FromPcm16(pcm));
                double extracted = timer.Elapsed.TotalMilliseconds;
                verdict.Run(f);
                featureTimes.Add(extracted);
                totalTimes.Add(timer.Elapsed.TotalMilliseconds);
            }

            output.WriteLine(
                $"{name}: {pcm.Length / 32000.0:F2}s p={probability:F6} features={Median(featureTimes):F1}ms total={Median(totalTimes):F1}ms");
        }
    }

    private static double Median(List<double> values) => values.Order().ElementAt(values.Count / 2);
}
