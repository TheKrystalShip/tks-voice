namespace TheKrystalShip.Speech.Engine;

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
    /// The Kokoro model used to synthesise speech. Ignored when <see cref="Synthesis"/> is off.
    /// </summary>
    public string SpeechModelPath { get; set; } = string.Empty;

    /// <summary>Whether to synthesise on the graphics card, falling back to the processor.</summary>
    public bool SpeakUseGpu { get; set; } = true;

    /// <summary>
    /// Whether this host answers out loud at all.
    /// </summary>
    /// <remarks>
    /// <b>A host that cannot speak is a normal host, not a broken one.</b> The protocol has said so
    /// since it was written: a request to synthesise on a host with no synthesiser is answered
    /// <c>Unavailable</c>, which every client already reads as an absence rather than a failure. Off,
    /// nothing is loaded and nothing is reported, and a surface that asks gets the same answer it
    /// would get from a host whose model file had gone missing.
    /// </remarks>
    public bool Synthesis { get; set; } = true;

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

    /// <summary>The unix socket the engine serves on.</summary>
    public string SocketPath { get; set; } = string.Empty;
}
