using System.Diagnostics;
using System.Runtime.InteropServices;

using Microsoft.Extensions.Logging;

using TheKrystalShip.Voice;

namespace TheKrystalShip.Voice.Engine.Sherpa;

/// <summary>
/// What a host tells the recogniser: where Peel Listen 1 is, which of its sizes, and how much of the processor it may take.
/// </summary>
/// <remarks><b>Plain settings, deliberately undecorated</b>, as the engine's are.</remarks>
public sealed class TransducerOptions
{
    /// <summary>The model's folder: <c>bpe.vocab</c> and <c>low-memory.cfg</c> at its top, a folder for each size.</summary>
    public string ModelFolder { get; set; } = string.Empty;

    /// <summary>The size's folder: <c>71mb</c>, 8-bit, or <c>46mb</c>, 4-bit.</summary>
    public string Size { get; set; } = "71mb";

    /// <summary>How many processor threads a pass runs on.</summary>
    public int Threads { get; set; } = 2;

    /// <summary>How strongly the names to expect are preferred.</summary>
    public float HotwordsScore { get; set; } = 1.0f;

    /// <summary>Whether spoken numbers are written as digits.</summary>
    public bool Digits { get; set; } = true;

    /// <summary>
    /// The folder sherpa-onnx's library and its ONNX Runtime are in; empty for <c>sherpa</c> beside the program.
    /// </summary>
    public string LibraryFolder { get; set; } = string.Empty;
}

/// <summary>
/// Builds Peel Listen 1 through sherpa-onnx, on the processor.
/// </summary>
public sealed class TransducerRecogniserFactory(TransducerOptions options) : IRecogniserFactory
{
    /// <summary>What the status calls this recogniser.</summary>
    public const string Name = "peel";

    /// <summary>The files of the model, under its folder, as the model's size names them.</summary>
    internal static string[] Files(string size) =>
        [$"{size}/encoder.int8.onnx", $"{size}/decoder.int8.onnx", $"{size}/joiner.int8.onnx", $"{size}/tokens.txt",
         "bpe.vocab", "low-memory.cfg"];

    /// <inheritdoc/>
    public bool UsesCard => false;

    /// <inheritdoc/>
    public string Engine => Name;

    /// <inheritdoc/>
    public (SpeechLane Hearing, SpeechLane Scanning) Waiting()
    {
        (long bytes, string? missing) = TransducerRecogniser.Measure(options);
        var lane = new SpeechLane
        {
            Available = false,
            Detail = missing is null ? "not loaded yet" : $"no model at '{missing}'",
            Engine = Name,
            Model = TransducerRecogniser.NameOf(options),
            ModelBytes = bytes,
            Runtime = "unknown",
        };
        return (lane, lane);
    }

    /// <inheritdoc/>
    public IRecogniser Create(ILogger logger, bool voiceOnCard) => new TransducerRecogniser(options, logger);
}

/// <summary>
/// Peel Listen 1, loaded: a Zipformer transducer on the processor, with the names to expect as hotwords.
/// </summary>
/// <remarks>
/// <para>
/// <b>Read as Peel's own wrapper reads.</b> Modified beam search over four paths, the hotwords cleaned as Peel cleans them,
/// a recording longer than it reads whole cut at its quietest points, each piece at least a second long, and the text
/// written with its casing, punctuation and digits. It runs on ONNX Runtime with its memory arena off
/// (<c>low-memory.cfg</c>), so what a pass takes is given back when it ends.
/// </para>
/// <para>
/// <b>Scans are unprimed and stay in words</b>: no hotwords, which would make it hear the phrase a surface looks for, and no
/// digits, which would break the places of the words in the text.
/// </para>
/// </remarks>
internal sealed unsafe class TransducerRecogniser : IRecogniser
{
    private readonly TransducerOptions _options;
    private readonly SherpaNatives? _natives;
    private readonly nint _recognizer;

    public TransducerRecogniser(TransducerOptions options, ILogger logger)
    {
        _options = options;
        ModelName = NameOf(options);
        (long bytes, string? missing) = Measure(options);
        ModelBytes = bytes;

        if (missing is not null)
        {
            Detail = $"no model at '{missing}'";
            logger.LogError(
                "Speech: no recognition model at '{Model}' — nothing said to this host will be understood. "
                + "Fetch Peel Listen 1 (deploy/fetch-models.sh) and set Speech:Peel:ModelFolder.", missing);
            return;
        }

        try
        {
            var timer = Stopwatch.StartNew();
            string libraries = options.LibraryFolder.Length > 0
                ? options.LibraryFolder
                : Path.Combine(AppContext.BaseDirectory, "sherpa");
            _natives = SherpaNatives.Load(libraries);
            _recognizer = Create(_natives, options);
            timer.Stop();

            Detail = $"{ModelName} on the CPU, {options.Threads} threads";
            logger.LogInformation(
                "Speech: recognition ready — {Model}, on the CPU with {Threads} threads, sherpa-onnx {Sherpa} on ONNX Runtime {Onnx}, loaded in {Elapsed}ms",
                ModelName, options.Threads, _natives.LoadedVersion, _natives.OnnxRuntimeVersion, timer.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            _natives = null;
            Detail = ex.Message;
            logger.LogError(ex, "Speech: could not load the recognition model at '{Model}'", options.ModelFolder);
        }
    }

    public bool IsAvailable => _natives is not null;

    public string Runtime => IsAvailable ? "cpu" : "unknown";

    public string Detail { get; } = string.Empty;

    public string Engine => TransducerRecogniserFactory.Name;

    public string ModelName { get; }

    public long ModelBytes { get; }

    public bool CanScan => true;

    public string ScanDetail => $"{Detail}, unprimed";

    // What a pass works in comes from the host's memory, which this daemon does not share out.
    public bool HasRoom(out string why)
    {
        why = string.Empty;
        return true;
    }

    public string Read(float[] samples, string vocabulary, bool speculative, CancellationToken ct)
    {
        IReadOnlyList<string> names = PeelWords.From(SpokenVocabulary.Terms(vocabulary));
        string hotwords = string.Join('/', names);

        var said = new List<string>();
        foreach (ArraySegment<float> piece in QuietCuts.Of(samples))
        {
            ct.ThrowIfCancellationRequested();
            string raw = _natives!.Decode(_recognizer, QuietCuts.Padded(piece), hotwords, SherpaNatives.Text);
            string text = PeelMarks.Apply(raw);
            if (text.Length > 0) said.Add(text);
        }

        string joined = string.Join(' ', said);
        return _options.Digits ? SpokenNumbers.ToDigits(joined, names) : joined;
    }

    public SpeechScan Scan(float[] samples, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        List<(string Token, float Start)> tokens =
            _natives!.Decode(_recognizer, samples.Length >= 16000 ? samples : QuietCuts.Padded(samples), "", SherpaNatives.Tokens);
        return ScanWords.From(tokens, samples.Length / 16);
    }

    public void Dispose()
    {
        if (_recognizer != 0) _natives?.DestroyRecognizer(_recognizer);
    }

    /// <summary>The model's folder and size, as the status names it.</summary>
    internal static string NameOf(TransducerOptions options) =>
        $"{Path.GetFileName(options.ModelFolder.TrimEnd('/', '\\'))}/{options.Size}";

    /// <summary>The bytes of the model's files, and the first of them that is missing.</summary>
    internal static (long Bytes, string? Missing) Measure(TransducerOptions options)
    {
        long bytes = 0;
        string? missing = null;
        foreach (string file in TransducerRecogniserFactory.Files(options.Size))
        {
            string path = Path.Combine(options.ModelFolder, file);
            try
            {
                var info = new FileInfo(path);
                if (info.Exists) bytes += info.Length;
                else missing ??= path;
            }
            catch (Exception)
            {
                missing ??= path;
            }
        }

        return (bytes, missing);
    }

    private static nint Create(SherpaNatives natives, TransducerOptions options)
    {
        string folder = options.ModelFolder;
        string size = Path.Combine(folder, options.Size);
        var strings = new List<nint>();
        byte* S(string value)
        {
            nint p = Marshal.StringToCoTaskMemUTF8(value);
            strings.Add(p);
            return (byte*)p;
        }

        try
        {
            var config = new SherpaNatives.RecognizerConfig
            {
                SampleRate = 16000,
                FeatureDim = 80,
                Encoder = S(Path.Combine(size, "encoder.int8.onnx")),
                Decoder = S(Path.Combine(size, "decoder.int8.onnx")),
                Joiner = S(Path.Combine(size, "joiner.int8.onnx")),
                Tokens = S(Path.Combine(size, "tokens.txt")),
                Threads = System.Math.Max(1, options.Threads),
                Provider = S("cpu:" + Path.Combine(folder, "low-memory.cfg")),
                ModelType = S("transducer"),
                ModelingUnit = S("bpe"),
                BpeVocab = S(Path.Combine(folder, "bpe.vocab")),
                DecodingMethod = S("modified_beam_search"),
                MaxActivePaths = 4,
                HotwordsScore = options.HotwordsScore,
            };
            nint recognizer = natives.CreateRecognizer(&config);
            if (recognizer == 0) throw new InvalidOperationException($"sherpa-onnx could not make a recogniser of '{size}'");
            return recognizer;
        }
        finally
        {
            foreach (nint p in strings) Marshal.FreeCoTaskMem(p);
        }
    }
}
