using System.Diagnostics;
using System.Runtime.InteropServices;

using Microsoft.Extensions.Logging;

using Whisper.net.Logger;

using Whisper.net.LibraryLoader;

namespace TheKrystalShip.Voice.Engine;

/// <summary>
/// Whisper, loaded. Audio in, words out.
/// </summary>
/// <remarks>
/// <para>
/// <b>Loading this costs about 380MB that never comes back.</b> The weights go to the card, but the
/// CUDA runtime behind them is resident for the life of the process whatever is disposed — which is
/// the whole reason this lives in a daemon rather than in the surfaces that use it. A process can
/// give the memory back by ending, and nothing else can.
/// </para>
/// <para>
/// <b>It knows nothing about Discord, this host's servers, or what a trigger phrase is.</b> The names
/// to expect arrive with each utterance and the surface decides what the words mean. A recogniser
/// holding opinions about either would be a second place to fix them.
/// </para>
/// <para>
/// <b>One pass at a time, of two kinds.</b> The model is not safe to use from two threads, and the card
/// runs one pass at a time whatever is asked of it. Reads — somebody's command — are primed with this
/// host's names and sized to the longest command. Scans — short windows of everyone talking, looked
/// through for words addressed to the host — are unprimed and sized to the window, and always give way
/// to reads (<see cref="RecognitionGate"/>). Both use one working state, which is kept between passes
/// where nothing else of this daemon needs the card's memory.
/// </para>
/// </remarks>
internal sealed class SpeechRecogniser : IDisposable
{
    private readonly ILogger _logger;
    private readonly RecognitionGate _gate;
    private readonly bool _ownsGate;
    private readonly WhisperModel? _whisper;
    private readonly bool _keepState;
    private readonly ReadBefore _before;
    private readonly LaneTally _tally = new();
    private readonly LaneTally _scanTally = new();
    private readonly string _modelPath;
    private readonly int _audioContextFrames;
    private readonly int _scanAudioContextFrames;
    private readonly CardRoom _room;

    private bool _disposed;

    public SpeechRecogniser(
        string modelPath,
        bool useGpu,
        ILogger logger,
        string nativeLibraryPath = "",
        IReadOnlyList<string>? accelerators = null,
        int audioContextFrames = 0,
        int scanAudioContextFrames = 0,
        bool flashAttention = true,
        CardRoom? room = null,
        RecognitionGate? gate = null,
        bool keepState = false,
        TimeProvider? clock = null,
        string runtimesFolder = "")
    {
        _gate = gate ?? new RecognitionGate();
        _ownsGate = gate is null;
        _keepState = keepState;
        _before = new ReadBefore(clock ?? TimeProvider.System);
        _room = room ?? CardRoom.OfTheDriver;
        _logger = logger;
        _modelPath = modelPath ?? string.Empty;
        _audioContextFrames = audioContextFrames;
        _scanAudioContextFrames = scanAudioContextFrames;

        if (string.IsNullOrWhiteSpace(modelPath) || !File.Exists(modelPath))
        {
            Detail = $"no model at '{modelPath}'";
            _logger.LogError(
                "Speech: no recognition model at '{Model}' — nothing said in a voice channel will be "
                + "understood. Download one (ggml-small.en.bin) and set Speech:ModelPath.",
                modelPath);
            return;
        }

        // Ask for the GPU and accept the processor. Whisper.net picks the first runtime that
        // initialises, so a host whose driver is mid-upgrade, or which has no NVIDIA card at all, gets
        // a slower recogniser rather than no voice surface. Which one it settled on is logged, because
        // the difference is a factor of forty and is otherwise invisible.
        // A host that built its own library names it, and the loader takes it as given rather than
        // probing: the probe exists to choose between prebuilt runtimes, and a host supplying its own
        // has already made that choice for reasons the probe cannot see.
        // Whisper.net's loader knows exactly which directories it looked in and why each one was
        // rejected, and by default it says none of it — the exception it throws when everything
        // failed names no path at all. On a host whose natives are its own build, that is the
        // difference between a one-line fix and an afternoon, so its diagnostics are forwarded here
        // whether or not anything is listening at debug level.
        LogProvider.AddLogger((level, message) =>
        {
            if (message is null) return;
            _logger.Log(
                level switch
                {
                    WhisperLogLevel.Error => LogLevel.Warning,
                    WhisperLogLevel.Warning => LogLevel.Warning,
                    _ => LogLevel.Debug,
                },
                "Speech: whisper loader — {Message}", message);
        });

        if (!string.IsNullOrWhiteSpace(nativeLibraryPath))
        {
            RuntimeOptions.LibraryPath = nativeLibraryPath;
        }
        else if (!string.IsNullOrWhiteSpace(runtimesFolder))
        {
            // The loader looks for `runtimes` beside the library it is told of, whether or not that one is there.
            RuntimeOptions.LibraryPath = Path.Combine(runtimesFolder, "whisper");
        }

        // A host that named its runtimes gets exactly those, in its order. One that named none keeps
        // the common case: the card through CUDA, then the processor.
        List<RuntimeLibrary> order = accelerators is { Count: > 0 }
            ? [.. accelerators.Select(Named).Where(r => r is not null).Select(r => r!.Value)]
            : useGpu ? [RuntimeLibrary.Cuda, RuntimeLibrary.Cpu] : [RuntimeLibrary.Cpu];

        if (order.Count == 0)
        {
            _logger.LogWarning(
                "Speech: none of the runtimes asked for ({Asked}) is one this build knows, so the "
                + "loader has nothing to try", string.Join(", ", accelerators ?? []));
        }

        RuntimeOptions.RuntimeLibraryOrder = order;

        static RuntimeLibrary? Named(string name) => name.Trim().ToLowerInvariant() switch
        {
            "vulkan" => RuntimeLibrary.Vulkan,
            "cuda" => RuntimeLibrary.Cuda,
            "cpu" => RuntimeLibrary.Cpu,
            "coreml" => RuntimeLibrary.CoreML,
            "openvino" => RuntimeLibrary.OpenVino,
            _ => null,
        };

        try
        {
            var timer = Stopwatch.StartNew();
            _whisper = new WhisperModel(modelPath, useGpu: true, flashAttention, nativeLibraryPath);
            timer.Stop();

            // What whisper SETTLED on, which is not what was asked for on a host whose driver is
            // mid-upgrade or which has no card. Read after the model is loaded, because by then the
            // loader has tried the order above and committed to one. Null is it having recorded
            // nothing, and stays `unknown` — a guess here is exactly the invisible forty-fold
            // difference this exists to catch.
            Runtime = RuntimeOptions.LoadedLibrary switch
            {
                RuntimeLibrary.Cpu => "cpu",
                null => "unknown",
                _ => "gpu",
            };

            // A host that supplied its own library gets told which one, because the loader reports
            // nothing about a library it was handed rather than chose, and "unknown" on its own
            // leaves an operator with no way to tell a correct build from a stale one. What it does
            // NOT do is claim a card: whether the model reached the GPU is whisper's decision and
            // nothing here has been told the answer.
            Detail = (Runtime, string.IsNullOrWhiteSpace(nativeLibraryPath)) switch
            {
                ("unknown", false) => $"{Path.GetFileName(modelPath)} on {nativeLibraryPath}",
                ("unknown", true) => Path.GetFileName(modelPath),
                _ => $"{Path.GetFileName(modelPath)} on the {Runtime.ToUpperInvariant()}",
            };

            _logger.LogInformation(
                "Speech: recognition ready — {Model}, on the {Runtime}, loaded in {Elapsed}ms",
                Path.GetFileName(modelPath), Runtime.ToUpperInvariant(), timer.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            Detail = ex.Message;
            _logger.LogError(ex, "Speech: could not load the recognition model at '{Model}'", modelPath);
        }
    }

    public bool IsAvailable => _whisper is not null;

    /// <summary>Whether scans can be answered: a model loaded and a scan window configured.</summary>
    public bool CanScan => _whisper is not null && _scanAudioContextFrames > 0;

    /// <summary>
    /// Which runtime whisper actually loaded on — <c>gpu</c> or <c>cpu</c>.
    /// </summary>
    /// <remarks>
    /// <b>Not the setting that asked for one.</b> The loader takes the first runtime that
    /// initialises, so a host that asked for the card and did not get it recognises forty times
    /// slower, and the only place that shows is here.
    /// </remarks>
    public string Runtime { get; private set; } = "unknown";

    /// <summary>What this lane is doing, or the reason it can do nothing.</summary>
    public string Detail { get; private set; } = string.Empty;

    /// <summary>How recognition has been getting on since this process started.</summary>
    public SpeechLane Reported() => _tally.Reported(
        IsAvailable, Detail, Path.GetFileName(_modelPath), Bytes(_modelPath), Runtime);

    /// <summary>How scanning has been getting on since this process started.</summary>
    public SpeechLane ReportedScanning() => _scanTally.Reported(
        CanScan,
        (IsAvailable, CanScan) switch
        {
            (false, _) => Detail,
            (true, false) => "no scan window configured",
            _ => $"{Detail}, {_scanAudioContextFrames} frame window",
        },
        Path.GetFileName(_modelPath), Bytes(_modelPath), Runtime);

    /// <summary>The model file's size, or zero when there is nothing there to measure.</summary>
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

    /// <summary>
    /// Reads one utterance — 16 kHz mono signed 16-bit PCM — conditioned on <paramref name="vocabulary"/>.
    /// </summary>
    /// <param name="pcm">The utterance, 16kHz mono signed 16-bit.</param>
    /// <param name="vocabulary">Names this host uses that a general recogniser would not know.</param>
    /// <param name="ifIdle">
    /// Give up rather than queue when a pass is already running. For work that is worth doing and never
    /// worth waiting for: anything speculative that queued would sit in front of somebody's finished
    /// sentence, spending the wait it was added to shorten. An unclear one is not tried again either, since
    /// the next look follows at once, and those tries are what takes seconds.
    /// </param>
    /// <param name="ct">Abandons the pass.</param>
    public async Task<(SpeechProtocol.Outcome Outcome, string Text)> ReadAsync(
        byte[] pcm, string vocabulary, bool ifIdle, CancellationToken ct = default)
    {
        if (_whisper is null) return (SpeechProtocol.Outcome.Unavailable, string.Empty);

        double seconds = pcm.Length / (16000.0 * 2);

        _tally.Queued();
        try
        {
            if (ifIdle)
            {
                if (!_gate.TryEnter(yieldToReads: false))
                {
                    _tally.Finished(SpeechProtocol.Outcome.Busy, 0);
                    return (SpeechProtocol.Outcome.Busy, string.Empty);
                }
            }
            else
            {
                await _gate.EnterReadAsync(ct);
            }
        }
        finally
        {
            _tally.Dequeued();
        }

        var timer = Stopwatch.StartNew();
        _tally.Started();
        try
        {
            // The sentence was read at its first quiet, and only more quiet has come since.
            string? known = _before.Of(pcm, vocabulary);
            if (known is null && !HasRoom())
            {
                _tally.Finished(SpeechProtocol.Outcome.Failed, (int)timer.ElapsedMilliseconds);
                return (SpeechProtocol.Outcome.Failed, string.Empty);
            }

            string text = known ?? (await PassAsync(pcm, new WhisperPass(vocabulary, _audioContextFrames, Retries: !ifIdle), ct)).Text;
            if (known is null && !ifIdle) _before.Keep(pcm, vocabulary, text);

            timer.Stop();
            _tally.Finished(SpeechProtocol.Outcome.Done, (int)timer.ElapsedMilliseconds, seconds);
            _logger.LogDebug(
                "Speech: read {Seconds:F1}s of audio in {Elapsed}ms", seconds, timer.ElapsedMilliseconds);

            return (SpeechProtocol.Outcome.Done, text);
        }
        catch (OperationCanceledException)
        {
            _tally.Finished(SpeechProtocol.Outcome.Failed, (int)timer.ElapsedMilliseconds);
            return (SpeechProtocol.Outcome.Failed, string.Empty);
        }
        catch (Exception ex)
        {
            // One utterance failing to recognise is not the daemon failing. The person is still
            // talking and the next thing they say may well come through.
            _tally.Finished(SpeechProtocol.Outcome.Failed, (int)timer.ElapsedMilliseconds);
            _logger.LogWarning(ex, "Speech: could not recognise an utterance");
            return (SpeechProtocol.Outcome.Failed, string.Empty);
        }
        finally
        {
            _gate.Leave();
        }
    }

    /// <summary>
    /// Looks through a short window of somebody talking — 16 kHz mono signed 16-bit PCM — without
    /// waiting for the card.
    /// </summary>
    /// <remarks>
    /// <see cref="SpeechProtocol.Outcome.Busy"/> whenever a pass is running or a read is waiting for
    /// one. The text is rebuilt from the tokens rather than taken from the segment, so a position in it
    /// is a position in the tokens (<see cref="SpeechScan.StartOf"/>).
    /// </remarks>
    public async Task<(SpeechProtocol.Outcome Outcome, SpeechScan Scan)> ScanAsync(
        byte[] pcm, CancellationToken ct = default)
    {
        if (!CanScan) return (SpeechProtocol.Outcome.Unavailable, SpeechScan.Empty);

        _scanTally.Queued();
        bool entered;
        try
        {
            entered = _gate.TryEnter(yieldToReads: true);
        }
        finally
        {
            _scanTally.Dequeued();
        }

        if (!entered)
        {
            _scanTally.Finished(SpeechProtocol.Outcome.Busy, 0);
            return (SpeechProtocol.Outcome.Busy, SpeechScan.Empty);
        }

        double seconds = pcm.Length / (16000.0 * 2);
        var timer = Stopwatch.StartNew();
        _scanTally.Started();
        try
        {
            if (!HasRoom())
            {
                _scanTally.Finished(SpeechProtocol.Outcome.Failed, (int)timer.ElapsedMilliseconds);
                return (SpeechProtocol.Outcome.Failed, SpeechScan.Empty);
            }

            // Whisper's own markers — the start of the text, timestamps, the end — are tokens too and are
            // not part of what was said.
            List<SpokenToken> tokens = [.. (await PassAsync(pcm, ScanPass, ct)).Tokens.Where(t =>
                t.Text.Length > 0 && !t.Text.StartsWith("[_", StringComparison.Ordinal) && !t.Text.StartsWith("<|", StringComparison.Ordinal))];

            timer.Stop();
            _scanTally.Finished(SpeechProtocol.Outcome.Done, (int)timer.ElapsedMilliseconds, seconds);

            return (SpeechProtocol.Outcome.Done,
                new SpeechScan(string.Concat(tokens.Select(t => t.Text)), tokens));
        }
        catch (OperationCanceledException)
        {
            _scanTally.Finished(SpeechProtocol.Outcome.Failed, (int)timer.ElapsedMilliseconds);
            return (SpeechProtocol.Outcome.Failed, SpeechScan.Empty);
        }
        catch (Exception ex)
        {
            _scanTally.Finished(SpeechProtocol.Outcome.Failed, (int)timer.ElapsedMilliseconds);
            _logger.LogWarning(ex, "Speech: could not scan a window");
            return (SpeechProtocol.Outcome.Failed, SpeechScan.Empty);
        }
        finally
        {
            _gate.Leave();
        }
    }

    /// <summary>
    /// Whether the card can give a pass its working memory, when it has none yet. Without room the pass is not
    /// started: the request fails and the daemon keeps serving.
    /// </summary>
    private bool HasRoom()
    {
        if (Runtime != "gpu" || _whisper!.Ready || _room.Enough(out int? free)) return true;

        _logger.LogWarning(
            "Speech: not reading — the card has {Free} MiB free and a pass takes {Needed} MiB. "
            + "Something outside this daemon's share is holding the card.", free, _room.NeededMiB);
        return false;
    }

    // A pass keeps its thread for as long as it takes, so it is not run on the caller's.
    private async Task<(string Text, List<SpokenToken> Tokens)> PassAsync(byte[] pcm, WhisperPass pass, CancellationToken ct)
    {
        try
        {
            return await Task.Run(() => _whisper!.Run(Samples(pcm), pass, ct), ct);
        }
        finally
        {
            if (!_keepState) _whisper!.Rest();
        }
    }

    /// <summary>
    /// What a scan is run with: sized to a short window and kept from running away.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The window must be longer than the audio.</b> A clip that fills the encoded window leaves
    /// whisper no end to see, and decoding repeats itself: measured on a Quadro P2000, three-second
    /// clips in a three-second window took up to 15 s and came back as the same phrase over and over,
    /// against a steady quarter of a second in a four-second window.
    /// </para>
    /// <para>
    /// <b>No temperature fallback.</b> When a decode looks poor whisper retries it at a higher
    /// temperature, and those retries are the multi-second passes; a scan that reads poorly is simply
    /// read again half a second later with more audio. The single segment, the token cap and no carried
    /// context bound the rest. Together they cost nothing measurable in a four-second window.
    /// </para>
    /// <para>
    /// <b>Unprimed.</b> A prompt naming the phrase a surface is looking for is how whisper comes to hear
    /// that phrase in noise, which is the one mistake a scan cannot afford.
    /// </para>
    /// </remarks>
    private WhisperPass ScanPass => new(
        AudioContextFrames: _scanAudioContextFrames, Retries: false, MaxTokens: 48, SingleSegment: true, TokenTimes: true);

    // 16-bit samples as the fractions whisper takes.
    private static float[] Samples(byte[] pcm)
    {
        ReadOnlySpan<short> from = MemoryMarshal.Cast<byte, short>(pcm);
        var to = new float[from.Length];
        for (int i = 0; i < to.Length; i++) to[i] = from[i] / 32768f;
        return to;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _whisper?.Dispose();
        if (_ownsGate) _gate.Dispose();
    }
}
