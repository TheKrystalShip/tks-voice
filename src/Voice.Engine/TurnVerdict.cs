using System.Diagnostics;

using Microsoft.Extensions.Logging;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace TheKrystalShip.Voice.Engine;

/// <summary>
/// Smart Turn, loaded: audio in, the probability that the speaker has finished their turn out.
/// </summary>
/// <remarks>
/// <para>
/// <b>It runs on the processor, beside whisper.</b> A verdict takes tens of milliseconds there and is
/// worked out while whisper transcribes the same audio, so it costs the person no waiting and the card
/// no memory. The session is created once and shared by every request.
/// </para>
/// <para>
/// <b>The fp32 build only.</b> The int8 build gives different verdicts on different runtimes, so a
/// threshold chosen against one would not hold on another.
/// </para>
/// <para>
/// <b>An absence is never a guess.</b> With no model, or a pass that threw, the verdict is null and the
/// caller is told there is none.
/// </para>
/// </remarks>
internal sealed class TurnVerdict : IDisposable
{
    static TurnVerdict() => OnnxNatives.Resolve();

    private const string Input = "input_features";

    private readonly ILogger _logger;
    private readonly LaneTally _tally = new();
    private readonly string _modelPath;
    private readonly InferenceSession? _session;
    private readonly string _output = string.Empty;

    public TurnVerdict(string modelPath, int threads, ILogger logger)
    {
        _logger = logger;
        _modelPath = modelPath ?? string.Empty;

        if (string.IsNullOrWhiteSpace(_modelPath))
        {
            Detail = "no end-of-turn model configured";
            return;
        }

        if (!File.Exists(_modelPath))
        {
            Detail = $"no model at '{_modelPath}'";
            _logger.LogWarning(
                "Speech: no end-of-turn model at '{Model}' — recognition carries no verdict", _modelPath);
            return;
        }

        try
        {
            var timer = Stopwatch.StartNew();
            using var settings = new SessionOptions
            {
                IntraOpNumThreads = Math.Max(1, threads),
                InterOpNumThreads = 1,
                ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
                GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            };

            _session = new InferenceSession(_modelPath, settings);
            _output = _session.OutputNames[0];

            // The first run builds the session's buffers; paying for it here keeps it off the first turn.
            Run(TurnFeatures.Compute([]));
            timer.Stop();

            Detail = $"{Path.GetFileName(_modelPath)} on the CPU, {Math.Max(1, threads)} threads";
            _logger.LogInformation(
                "Speech: end-of-turn model ready — {Model}, loaded in {Elapsed}ms",
                Path.GetFileName(_modelPath), timer.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            Detail = ex.Message;
            _session?.Dispose();
            _session = null;
            _logger.LogError(ex, "Speech: could not load the end-of-turn model at '{Model}'", _modelPath);
        }
    }

    public bool IsAvailable => _session is not null;

    /// <summary>What this lane is doing, or the reason it can do nothing.</summary>
    public string Detail { get; private set; } = string.Empty;

    /// <summary>How verdicts have been getting on since this process started.</summary>
    public SpeechLane Reported() => _tally.Reported(
        IsAvailable, Detail, Path.GetFileName(_modelPath), Bytes(_modelPath), IsAvailable ? "cpu" : "unknown");

    /// <summary>
    /// The probability, 0 to 1, that the speech in <paramref name="pcm"/> (16 kHz mono signed 16-bit) is
    /// a finished turn, or null when there is none to give.
    /// </summary>
    /// <remarks>Only the last eight seconds count; the rest is not read.</remarks>
    public double? Judge(byte[] pcm)
    {
        if (_session is null) return null;

        var timer = Stopwatch.StartNew();
        _tally.Started();
        try
        {
            double probability = Run(TurnFeatures.Compute(TurnFeatures.FromPcm16(pcm)));
            _tally.Finished(
                SpeechProtocol.Outcome.Done, (int)timer.ElapsedMilliseconds, pcm.Length / (16000.0 * 2));
            return probability;
        }
        catch (Exception ex)
        {
            _tally.Finished(SpeechProtocol.Outcome.Failed, (int)timer.ElapsedMilliseconds);
            _logger.LogWarning(ex, "Speech: could not judge an utterance's end");
            return null;
        }
    }

    /// <summary>The probability for already-extracted features, for tests and measurements.</summary>
    internal double Run(float[] features)
    {
        var tensor = new DenseTensor<float>(features, [1, TurnFeatures.Bands, TurnFeatures.Frames]);
        using var results = _session!.Run([NamedOnnxValue.CreateFromTensor(Input, tensor)], [_output]);
        return results[0].AsEnumerable<float>().First();
    }

    private static long Bytes(string path)
    {
        try
        {
            var file = new FileInfo(path);
            return file.Exists ? file.Length : 0;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    public void Dispose() => _session?.Dispose();
}
