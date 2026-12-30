namespace TheKrystalShip.Voice.Engine;

/// <summary>
/// What a host tells the engine about the models it holds, the card it runs them on, and how long
/// it should keep them.
/// </summary>
/// <remarks>
/// <para>
/// <b>Plain settings, deliberately undecorated.</b> A host that describes its configuration to
/// something — a control panel, a descriptor generator — describes it on its own settings class and
/// maps it onto this one. Attributes here would put one product's configuration vocabulary into a
/// library the other product also builds against.
/// </para>
/// <para>
/// <b>The lifetime is the host's to choose, and the two hosts choose opposite things.</b> A daemon
/// sharing a machine with other work is worth unloading when nobody is speaking, because the models
/// cost well over a gigabyte and inactive is a reasonable resting state for it. A daemon that is the
/// only thing its machine does has nothing better to spend that memory on, and unloading only means
/// paying the load again in front of whoever speaks next. Neither is the engine's opinion:
/// <see cref="IdleMinutes"/> of zero keeps the models for as long as the process lives.
/// </para>
/// </remarks>
public sealed class SpeechEngineOptions
{
    /// <summary>The whisper model used to recognise speech.</summary>
    public string ModelPath { get; set; } = string.Empty;

    /// <summary>Whether to recognise on the graphics card, falling back to the processor.</summary>
    public bool UseGpu { get; set; } = true;

    /// <summary>
    /// Which whisper runtimes to try, in order — <c>vulkan</c>, <c>cuda</c>, <c>cpu</c>,
    /// <c>coreml</c>, <c>openvino</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A host knows what card it has; the engine does not.</b> The loader takes the first runtime
    /// that initialises, so the order is a preference and the last entry is the fallback. Naming a
    /// runtime whose files were never shipped is not an error, it is simply skipped — which is why a
    /// list that matches nothing ends as a host that cannot hear, and says so.
    /// </para>
    /// <para>
    /// Empty keeps the common case: the card through CUDA, then the processor, or the processor
    /// alone when <see cref="UseGpu"/> is off.
    /// </para>
    /// </remarks>
    public IReadOnlyList<string> Accelerators { get; set; } = [];

    /// <summary>
    /// How much of whisper's thirty-second window to actually encode, in encoder frames, or zero to
    /// encode all of it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>whisper pads every clip to thirty seconds</b>, so by default a one-second utterance costs
    /// the same encode as a thirty-second one — and on a modest card that is most of the time a
    /// spoken command takes. Measured on a Quadro P2000: a three-second clip takes 870 ms with the
    /// full window and 183 ms with the window set to four seconds.
    /// </para>
    /// <para>
    /// Roughly fifty frames to the second, so 200 is four seconds and 300 is six. Anything longer
    /// than the window is <b>truncated, not rejected</b>, so it is sized to the longest thing a host
    /// expects to hear rather than to the shortest. A smaller window also makes the occasional
    /// repeated phrase more likely, which is the trade being made.
    /// </para>
    /// </remarks>
    public int AudioContextFrames { get; set; }

    /// <summary>
    /// The encoded window scans are read in, in encoder frames, or zero for a daemon that answers no
    /// scans.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A scan is a surface looking through the last few seconds of somebody talking for words
    /// addressed to it, on a second processor sharing the loaded model. It costs nothing until a
    /// surface scans.
    /// </para>
    /// <para>
    /// <b>Sized to be longer than the windows surfaces send, not equal to them.</b> Surfaces scan three
    /// seconds at a time; 200 frames is four seconds. Measured on a Quadro P2000, three-second windows
    /// read in a quarter of a second at 200 and ran away into repeated phrases taking up to 15 s at 150,
    /// where the audio fills the window.
    /// </para>
    /// </remarks>
    public int ScanAudioContextFrames { get; set; } = 200;

    /// <summary>
    /// The whisper library to load, when this host supplies its own instead of using a prebuilt one.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Which native a machine can run is a fact about that machine.</b> The prebuilt runtimes
    /// cover the common cases and this is empty for a host that fits one of them. A host that does
    /// not names its own build here, and the two reasons it might are worth stating because both
    /// fail quietly rather than loudly: a CUDA native compiled for newer cards carries no PTX, so an
    /// older card silently falls back to the processor at a fortieth of the speed; and a CPU backend
    /// compiled for AVX2 does not refuse to load on a processor without it, it dies on the first
    /// request that reaches one of those instructions.
    /// </para>
    /// <para>
    /// Empty leaves the loader to probe the runtimes the application shipped with.
    /// </para>
    /// </remarks>
    public string NativeLibraryPath { get; set; } = string.Empty;

    /// <summary>
    /// A folder searched for whisper's prebuilt runtimes before the application's own, or empty for the application's alone.
    /// </summary>
    /// <remarks>
    /// It holds a <c>runtimes</c> folder as the packages lay it out, <c>runtimes/cuda/win-x64</c> for one. A host that gets the
    /// large library for its card apart from the program keeps it there. What is missing in it is taken from beside the program.
    /// <see cref="NativeLibraryPath"/> wins over it.
    /// </remarks>
    public string RuntimesFolder { get; set; } = string.Empty;

    /// <summary>
    /// Smart Turn's model, the fp32 build, or empty for a daemon that gives no end-of-turn verdict.
    /// </summary>
    /// <remarks>
    /// The int8 build is not an alternative: it gives different verdicts on different runtimes, so a
    /// threshold chosen against it does not carry from one host to another.
    /// </remarks>
    public string TurnModelPath { get; set; } = string.Empty;

    /// <summary>
    /// The intra-op threads the end-of-turn model runs on. It runs on the processor beside whisper, so
    /// this is how much of the processor a verdict may take.
    /// </summary>
    public int TurnThreads { get; set; } = 2;

    /// <summary>
    /// Whether whisper computes attention in one fused pass. It leaves out the attention scores' intermediate
    /// buffers, which are about a third of the video memory a recognition pass takes, and transcribes the
    /// same words.
    /// </summary>
    public bool FlashAttention { get; set; } = true;

    /// <summary>
    /// Whether the recogniser keeps its working memory on the card between passes. It never does where the voice speaks on the card too.
    /// </summary>
    public bool KeepMemory { get; set; } = true;

    /// <summary>
    /// The Kokoro model used to synthesise speech. Ignored when the host registers no synthesiser.
    /// </summary>
    public string SpeechModelPath { get; set; } = string.Empty;

    /// <summary>Whether to synthesise on the graphics card, falling back to the processor.</summary>
    public bool SpeakUseGpu { get; set; } = true;

    /// <summary>
    /// The most video memory, in MiB, the synthesis model's allocator may hold: the weights and the working
    /// space of the longest piece it is given. 0 leaves the provider's default, which grows without a cap. A piece that needs more fails its request.
    /// </summary>
    public int SpeakGpuMemoryMiB { get; set; } = 704;

    /// <summary>
    /// The most tokens in one piece of a sentence the synthesis model is given. A longer sentence is cut at
    /// its strongest break below the limit, and the working space the model needs grows with the piece.
    /// </summary>
    public int SpeakSegmentTokens { get; set; } = 96;

    /// <summary>Which of Kokoro's voices this host speaks in.</summary>
    public string Voice { get; set; } = "af_heart";

    /// <summary>
    /// The slowest speaking rate the synthesiser is asked for, as a percentage of natural pace.
    /// </summary>
    /// <remarks>
    /// The bound is the voice's, not a policy: below this the words stop being intelligible, and at
    /// zero nothing is produced at all. A host offering this as a setting takes its range from here,
    /// so the two cannot disagree.
    /// </remarks>
    public const int SlowestRate = 50;

    /// <summary>The fastest speaking rate the synthesiser is asked for.</summary>
    public const int FastestRate = 200;

    /// <summary>How fast it speaks, as a percentage of the voice's natural rate.</summary>
    public int SpeechRate { get; set; } = 100;

    /// <summary>
    /// How many idle minutes before the models are unloaded. Zero keeps them for the life of the
    /// process.
    /// </summary>
    public int IdleMinutes { get; set; }

    /// <summary>
    /// Whether the models load when the engine starts rather than when something first asks.
    /// </summary>
    /// <remarks>
    /// <b>The two halves of keeping a host warm, and both are needed.</b> Holding the models
    /// (<see cref="IdleMinutes"/> of zero) stops the second request paying for a load; loading at
    /// startup stops the <em>first</em> one paying for it. On a card that also compiles its compute
    /// pipelines the first time it is asked, that first request is several seconds, and it is the
    /// one somebody is waiting on.
    /// </remarks>
    public bool LoadAtStartup { get; set; }

    /// <summary>The unix socket the engine serves on.</summary>
    public string SocketPath { get; set; } = string.Empty;
}
