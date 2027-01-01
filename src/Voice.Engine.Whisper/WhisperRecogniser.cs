using System.Diagnostics;

using Microsoft.Extensions.Logging;

using TheKrystalShip.Voice;

using Whisper.net.LibraryLoader;
using Whisper.net.Logger;

namespace TheKrystalShip.Voice.Engine.Whisper;

/// <summary>
/// Builds whisper, on the card when it can have one.
/// </summary>
public sealed class WhisperRecogniserFactory(WhisperOptions options) : IRecogniserFactory
{
    /// <summary>What the status calls this recogniser.</summary>
    public const string Name = "whisper";

    /// <inheritdoc/>
    public bool UsesCard => options.UseGpu;

    /// <inheritdoc/>
    public string Engine => Name;

    /// <inheritdoc/>
    public (SpeechLane Hearing, SpeechLane Scanning) Waiting()
    {
        long bytes = WhisperRecogniser.Bytes(options.ModelPath);
        var lane = new SpeechLane
        {
            Available = false,
            Detail = bytes > 0 ? "not loaded yet" : $"no model at '{options.ModelPath}'",
            Engine = Name,
            Model = Path.GetFileName(options.ModelPath),
            ModelBytes = bytes,
            Runtime = "unknown",
        };
        return (lane, lane);
    }

    /// <inheritdoc/>
    public IRecogniser Create(ILogger logger, bool voiceOnCard) =>
        // A voice on the card needs the memory a pass works in, so there each pass gives it back.
        new WhisperRecogniser(options, logger, keepState: options.KeepMemory && !voiceOnCard);
}

/// <summary>
/// Whisper, loaded. Audio in, words out.
/// </summary>
/// <remarks>
/// <para>
/// <b>Loading this costs about 380MB that never comes back.</b> The weights go to the card, but the CUDA runtime behind them
/// is resident for the life of the process whatever is disposed — which is the whole reason this lives in a daemon rather
/// than in the surfaces that use it. A process can give the memory back by ending, and nothing else can.
/// </para>
/// <para>
/// <b>Reads and scans are passes of two kinds.</b> Reads are primed with this host's names and sized to the longest command.
/// Scans are unprimed and sized to the window. Both use one working state, which is kept between passes where nothing else
/// of this daemon needs the card's memory.
/// </para>
/// </remarks>
internal sealed class WhisperRecogniser : IRecogniser
{
    private readonly ILogger _logger;
    private readonly WhisperModel? _whisper;
    private readonly bool _keepState;
    private readonly string _modelPath;
    private readonly int _audioContextFrames;
    private readonly int _scanAudioContextFrames;
    private readonly CardRoom _room;

    public WhisperRecogniser(WhisperOptions options, ILogger logger, bool keepState, CardRoom? room = null)
    {
        _logger = logger;
        _keepState = keepState;
        _room = room ?? CardRoom.OfTheDriver;
        _modelPath = options.ModelPath ?? string.Empty;
        _audioContextFrames = options.AudioContextFrames;
        _scanAudioContextFrames = options.ScanAudioContextFrames;
        string modelPath = _modelPath;
        string nativeLibraryPath = options.NativeLibraryPath;

        if (string.IsNullOrWhiteSpace(modelPath) || !File.Exists(modelPath))
        {
            Detail = $"no model at '{modelPath}'";
            _logger.LogError(
                "Speech: no recognition model at '{Model}' — nothing said in a voice channel will be "
                + "understood. Download one (ggml-small.en.bin) and set Speech:Whisper:ModelPath.",
                modelPath);
            return;
        }

        // Ask for the GPU and accept the processor. Whisper.net picks the first runtime that initialises, so a host whose
        // driver is mid-upgrade, or which has no NVIDIA card at all, gets a slower recogniser rather than no voice surface.
        // Which one it settled on is logged, because the difference is a factor of forty and is otherwise invisible.
        // A host that built its own library names it, and the loader takes it as given rather than probing: the probe
        // exists to choose between prebuilt runtimes, and a host supplying its own has already made that choice for reasons
        // the probe cannot see.
        // Whisper.net's loader knows exactly which directories it looked in and why each one was rejected, and by default it
        // says none of it — the exception it throws when everything failed names no path at all. On a host whose natives are
        // its own build, that is the difference between a one-line fix and an afternoon, so its diagnostics are forwarded
        // here whether or not anything is listening at debug level.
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
        else if (!string.IsNullOrWhiteSpace(options.RuntimesFolder))
        {
            // The loader looks for `runtimes` beside the library it is told of, whether or not that one is there.
            RuntimeOptions.LibraryPath = Path.Combine(options.RuntimesFolder, "whisper");
        }

        // A host that named its runtimes gets exactly those, in its order. One that named none keeps the common case: the
        // card through CUDA, then the processor.
        IReadOnlyList<string> accelerators = options.Accelerators;
        List<RuntimeLibrary> order = accelerators is { Count: > 0 }
            ? [.. accelerators.Select(Named).Where(r => r is not null).Select(r => r!.Value)]
            : options.UseGpu ? [RuntimeLibrary.Cuda, RuntimeLibrary.Cpu] : [RuntimeLibrary.Cpu];

        if (order.Count == 0)
        {
            _logger.LogWarning(
                "Speech: none of the runtimes asked for ({Asked}) is one this build knows, so the "
                + "loader has nothing to try", string.Join(", ", accelerators));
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
            _whisper = new WhisperModel(modelPath, useGpu: true, options.FlashAttention, nativeLibraryPath);
            timer.Stop();

            // What whisper SETTLED on, which is not what was asked for on a host whose driver is mid-upgrade or which has no
            // card. Read after the model is loaded, because by then the loader has tried the order above and committed to
            // one. Null is it having recorded nothing, and stays `unknown` — a guess here is exactly the invisible forty-fold
            // difference this exists to catch.
            Runtime = RuntimeOptions.LoadedLibrary switch
            {
                RuntimeLibrary.Cpu => "cpu",
                null => "unknown",
                _ => "gpu",
            };

            // A host that supplied its own library gets told which one, because the loader reports nothing about a library
            // it was handed rather than chose, and "unknown" on its own leaves an operator with no way to tell a correct
            // build from a stale one. What it does NOT do is claim a card: whether the model reached the GPU is whisper's
            // decision and nothing here has been told the answer.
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

    public bool CanScan => _scanAudioContextFrames > 0;

    /// <summary>
    /// Which runtime whisper actually loaded on — <c>gpu</c> or <c>cpu</c>.
    /// </summary>
    /// <remarks>
    /// <b>Not the setting that asked for one.</b> The loader takes the first runtime that initialises, so a host that asked
    /// for the card and did not get it recognises forty times slower, and the only place that shows is here.
    /// </remarks>
    public string Runtime { get; } = "unknown";

    public string Detail { get; } = string.Empty;

    public string Engine => WhisperRecogniserFactory.Name;

    public string ModelName => Path.GetFileName(_modelPath);

    public long ModelBytes => Bytes(_modelPath);

    public string ScanDetail =>
        CanScan ? $"{Detail}, {_scanAudioContextFrames} frame window" : "no scan window configured";

    /// <summary>
    /// Whether the card can give a pass its working memory, when it has none yet. Without room the pass is not started: the
    /// request fails and the daemon keeps serving.
    /// </summary>
    public bool HasRoom(out string why)
    {
        why = string.Empty;
        if (Runtime != "gpu" || _whisper!.Ready || _room.Enough(out int? free)) return true;

        why = $"the card has {free} MiB free and a pass takes {_room.NeededMiB} MiB. "
            + "Something outside this daemon's share is holding the card.";
        return false;
    }

    public string Read(float[] samples, string vocabulary, bool speculative, CancellationToken ct) =>
        Pass(samples, new WhisperPass(vocabulary, _audioContextFrames, Retries: !speculative), ct).Text;

    /// <remarks>
    /// The text is rebuilt from the tokens rather than taken from the segment, so a position in it is a position in the
    /// tokens (<see cref="SpeechScan.StartOf"/>).
    /// </remarks>
    public SpeechScan Scan(float[] samples, CancellationToken ct)
    {
        // Whisper's own markers — the start of the text, timestamps, the end — are tokens too and are not part of what was
        // said.
        List<SpokenToken> tokens = [.. Pass(samples, ScanPass, ct).Tokens.Where(t =>
            t.Text.Length > 0 && !t.Text.StartsWith("[_", StringComparison.Ordinal) && !t.Text.StartsWith("<|", StringComparison.Ordinal))];

        return new SpeechScan(string.Concat(tokens.Select(t => t.Text)), tokens);
    }

    private (string Text, List<SpokenToken> Tokens) Pass(float[] samples, WhisperPass pass, CancellationToken ct)
    {
        try
        {
            return _whisper!.Run(samples, pass, ct);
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
    /// <b>The window must be longer than the audio.</b> A clip that fills the encoded window leaves whisper no end to see, and
    /// decoding repeats itself: measured on a Quadro P2000, three-second clips in a three-second window took up to 15 s and
    /// came back as the same phrase over and over, against a steady quarter of a second in a four-second window.
    /// </para>
    /// <para>
    /// <b>No temperature fallback.</b> When a decode looks poor whisper retries it at a higher temperature, and those retries
    /// are the multi-second passes; a scan that reads poorly is simply read again half a second later with more audio. The
    /// single segment, the token cap and no carried context bound the rest. Together they cost nothing measurable in a
    /// four-second window.
    /// </para>
    /// <para>
    /// <b>Unprimed.</b> A prompt naming the phrase a surface is looking for is how whisper comes to hear that phrase in noise,
    /// which is the one mistake a scan cannot afford.
    /// </para>
    /// </remarks>
    private WhisperPass ScanPass => new(
        AudioContextFrames: _scanAudioContextFrames, Retries: false, MaxTokens: 48, SingleSegment: true, TokenTimes: true);

    /// <summary>The model file's size, or zero when there is nothing there to measure.</summary>
    internal static long Bytes(string path)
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

    public void Dispose() => _whisper?.Dispose();
}
