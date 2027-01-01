namespace TheKrystalShip.Voice.Engine;

/// <summary>
/// What a host tells the engine about its voice, the end-of-turn model, the socket, and how long it
/// should keep the models.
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
    /// <summary>
    /// Smart Turn's model, the fp32 build, or empty for a daemon that gives no end-of-turn verdict.
    /// </summary>
    /// <remarks>
    /// The int8 build is not an alternative: it gives different verdicts on different runtimes, so a
    /// threshold chosen against it does not carry from one host to another.
    /// </remarks>
    public string TurnModelPath { get; set; } = string.Empty;

    /// <summary>
    /// The intra-op threads the end-of-turn model runs on. It runs on the processor beside the recogniser,
    /// so this is how much of the processor a verdict may take.
    /// </summary>
    public int TurnThreads { get; set; } = 2;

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
