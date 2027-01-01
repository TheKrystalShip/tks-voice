using TheKrystalShip.Voice.Engine.Sherpa;
using TheKrystalShip.Voice.Engine.Whisper;

namespace TheKrystalShip.Voice.Daemon;

/// <summary>Whisper's settings on this host: <c>Speech:Whisper</c>.</summary>
internal sealed class WhisperSettings
{
    /// <summary>
    /// The whisper model used to recognise speech.
    /// </summary>
    /// <remarks>
    /// Outside the install prefix, because the deploy syncs that prefix with <c>rsync --delete</c> and
    /// a 488MB download is not something to re-fetch on every deploy.
    /// </remarks>
    public string ModelPath { get; set; } = "/var/lib/tks-voice/models/ggml-small.en.bin";

    /// <summary>
    /// Whether to recognise speech on the graphics card. Around forty times faster than the
    /// processor; a host without a usable card falls back on its own.
    /// </summary>
    public bool UseGpu { get; set; } = true;

    /// <summary>
    /// A folder with a <c>runtimes</c> folder in it, as Whisper.net's packages have one, that is searched for whisper's libraries before
    /// this program's own. For a host that has the library for its card apart from the program. Empty for none.
    /// </summary>
    public string RuntimesFolder { get; set; } = "";

    /// <summary>Whether whisper computes attention in one fused pass, which takes a third less video memory.</summary>
    public bool FlashAttention { get; set; } = true;

    /// <summary>
    /// Whether whisper keeps its working memory between recordings, about 250 MiB of the card. Without it each recording makes the
    /// memory and gives it back, which takes about 10 ms. A voice that speaks on the card needs the memory itself, so there it is always given back.
    /// </summary>
    public bool KeepMemory { get; set; } = true;

    /// <summary>How much of whisper's window a read encodes, in encoder frames; zero for all of it.</summary>
    public int AudioContextFrames { get; set; }

    /// <summary>The window scans are read in, in encoder frames; zero answers no scans.</summary>
    public int ScanAudioContextFrames { get; set; } = 200;

    /// <summary>Whisper's runtimes to try, in order; empty for the card through CUDA, then the processor.</summary>
    public string[] Accelerators { get; set; } = [];

    /// <summary>A whisper library this host built itself; empty for the prebuilt ones.</summary>
    public string NativeLibraryPath { get; set; } = "";

    /// <summary>These settings as whisper reads them.</summary>
    public WhisperOptions ForRecogniser() => new()
    {
        ModelPath = ModelPath,
        UseGpu = UseGpu,
        RuntimesFolder = RuntimesFolder,
        FlashAttention = FlashAttention,
        KeepMemory = KeepMemory,
        AudioContextFrames = AudioContextFrames,
        ScanAudioContextFrames = ScanAudioContextFrames,
        Accelerators = Accelerators,
        NativeLibraryPath = NativeLibraryPath,
    };
}

/// <summary>Peel Listen 1's settings on this host: <c>Speech:Peel</c>.</summary>
internal sealed class PeelSettings
{
    /// <summary>
    /// The folder Peel Listen 1 is in: <c>bpe.vocab</c> and <c>low-memory.cfg</c> at its top, and a folder for each size.
    /// </summary>
    /// <remarks>Outside the install prefix, with the other models, so a deploy leaves it in place.</remarks>
    public string ModelFolder { get; set; } = "/var/lib/tks-voice/models/peel-listen-1";

    /// <summary>Which of its sizes: <c>71mb</c>, 8-bit, or <c>46mb</c>, 4-bit and a little less accurate.</summary>
    public string Size { get; set; } = "71mb";

    /// <summary>How many processor threads a pass runs on.</summary>
    public int Threads { get; set; } = 2;

    /// <summary>How strongly the names to expect are preferred, as Peel's own wrapper sets it.</summary>
    public float HotwordsScore { get; set; } = 1.0f;

    /// <summary>Whether spoken numbers are written as digits, as whisper writes them.</summary>
    public bool Digits { get; set; } = true;

    /// <summary>These settings as the recogniser reads them.</summary>
    public TransducerOptions ForRecogniser() => new()
    {
        ModelFolder = ModelFolder,
        Size = Size,
        Threads = Threads,
        HotwordsScore = HotwordsScore,
        Digits = Digits,
    };
}
