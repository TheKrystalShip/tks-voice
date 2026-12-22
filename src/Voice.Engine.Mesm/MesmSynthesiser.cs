using System.Diagnostics;

using KokoroSharp.Processing;

using Microsoft.Extensions.Logging;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

using TheKrystalShip.Voice.Engine.Kokoro;

namespace TheKrystalShip.Voice.Engine.Mesm;

/// <summary>
/// mesm-tts Heart, loaded. Words in, audio out.
/// </summary>
/// <remarks>
/// <para>
/// <b>A student of Kokoro that speaks one of its voices.</b> It reads Kokoro's tokens, so the words go
/// through the same normalisation and phonemes, and it is a fortieth of the weights.
/// </para>
/// <para>
/// <b>One processor thread is what it is given.</b> It makes a sentence in tens of milliseconds there, and
/// more threads take several times the processor for very little of that back.
/// </para>
/// <para>
/// A sentence is one slice: it is made whole sooner than a listener could tell.
/// </para>
/// </remarks>
public sealed class MesmSynthesiser : ISynthesiser
{
    /// <summary>The most tokens the model reads at once: 512, less the pad at each end.</summary>
    private const int MostTokens = 510;

    static MesmSynthesiser() => OnnxNatives.Resolve();

    private readonly ILogger _logger;
    private readonly SpeakingLane _lane;
    private readonly Func<string?, string?> _voiceNamed;
    private readonly string _modelPath;
    private readonly float _speed;
    private readonly InferenceSession? _session;

    private bool _disposed;

    /// <summary>Loads the model. One that cannot be loaded leaves a synthesiser that says so and answers in text.</summary>
    /// <param name="modelPath">The ONNX file.</param>
    /// <param name="rate">The speaking rate, as a percentage of the voice's natural pace.</param>
    /// <param name="voiceNamed">The voice a name means, or null for one the model does not have.</param>
    /// <param name="logger">Where it reports.</param>
    public MesmSynthesiser(string modelPath, int rate, Func<string?, string?> voiceNamed, ILogger logger)
    {
        _logger = logger;
        _lane = new SpeakingLane(logger);
        _voiceNamed = voiceNamed;
        _modelPath = modelPath ?? string.Empty;
        _speed = Math.Clamp(rate, SpeechEngineOptions.SlowestRate, SpeechEngineOptions.FastestRate) / 100f;

        if (!File.Exists(_modelPath))
        {
            Detail = $"no model at '{_modelPath}'";
            _logger.LogError(
                "Speech: no synthesis model at '{Model}' — surfaces will answer in text and not out "
                + "loud. Run deploy/setup.sh to fetch it, or set Speech:SpeechModelPath.", _modelPath);
            return;
        }

        try
        {
            var timer = Stopwatch.StartNew();
            using var settings = new SessionOptions { IntraOpNumThreads = 1, InterOpNumThreads = 1 };
            _session = new InferenceSession(_modelPath, settings);
            timer.Stop();

            Runtime = "cpu";
            Detail = $"{Path.GetFileName(_modelPath)} on the CPU";
            _logger.LogInformation(
                "Speech: synthesis ready — on the CPU, loaded in {Elapsed}ms", timer.ElapsedMilliseconds);

            Warm();
        }
        catch (Exception ex)
        {
            Detail = ex.Message;
            _logger.LogError(ex, "Speech: could not load synthesis ({Model}) — answers stay in text", _modelPath);
        }
    }

    /// <inheritdoc />
    public bool IsAvailable => _session is not null;

    /// <inheritdoc />
    public string Runtime { get; } = "unknown";

    /// <inheritdoc />
    public string Detail { get; } = string.Empty;

    /// <inheritdoc />
    public SpeechLane Reported() => _lane.Tally.Reported(
        IsAvailable, Detail, Path.GetFileName(_modelPath),
        File.Exists(_modelPath) ? new FileInfo(_modelPath).Length : 0, Runtime);

    /// <inheritdoc />
    public async Task<SpeechProtocol.Outcome> SayAsync(
        string text, string? voice, Action<byte[]> made, CancellationToken ct)
    {
        if (_session is not { } session || string.IsNullOrWhiteSpace(text)) return SpeechProtocol.Outcome.Unavailable;

        if (_voiceNamed(voice) is null)
        {
            _logger.LogError(
                "Speech: this synthesiser has no voice called '{Voice}'. It speaks as {Installed}; Kokoro has the "
                + "others (Speech:Synthesiser)", voice, MesmSynthesis.Voice);
            return SpeechProtocol.Outcome.Unavailable;
        }

        return await _lane.SayAsync(text, made, slice => Task.Run(() => Speak(session, text, slice, ct), ct), ct);
    }

    private void Speak(InferenceSession session, string text, Action<byte[]> made, CancellationToken ct)
    {
        foreach (int[] piece in SegmentLimit.Split(Tokenizer.Tokenize(text.Trim(), "en-us", true), MostTokens))
        {
            ct.ThrowIfCancellationRequested();
            if (PieceAudio.From(Infer(session, piece), piece) is { Length: > 0 } slice) made(slice);
        }
    }

    private float[] Infer(InferenceSession session, int[] tokens)
    {
        var ids = new DenseTensor<long>([1, tokens.Length + 2]);
        for (int i = 0; i < tokens.Length; i++) ids[0, i + 1] = tokens[i];

        // Held against Dispose: a session freed under a pass takes the process with it.
        lock (session)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            using IDisposableReadOnlyCollection<DisposableNamedOnnxValue> outputs = session.Run(
            [
                NamedOnnxValue.CreateFromTensor("input_ids", ids),
                NamedOnnxValue.CreateFromTensor("speed", new DenseTensor<float>(new[] { _speed }, [1])),
            ]);
            return outputs[0].AsTensor<float>().ToArray();
        }
    }

    /// <summary>
    /// Says one throwaway word, so the first real sentence does not pay for the first use of the phonemes.
    /// </summary>
    private void Warm() => _ = SayAsync("Ready.", MesmSynthesis.Voice, _ => { }, CancellationToken.None);

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_session is { } session)
            lock (session) session.Dispose();
    }
}
