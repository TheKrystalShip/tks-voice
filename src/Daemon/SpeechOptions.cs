using Microsoft.Extensions.Configuration;

using TheKrystalShip.Voice.Engine;
using TheKrystalShip.Voice.Engine.Sherpa;
using TheKrystalShip.Voice.Engine.Whisper;
using TheKrystalShip.Voice.Engine.Kokoro;
using TheKrystalShip.Voice.Engine.Mesm;

namespace TheKrystalShip.Voice.Daemon;

/// <summary>
/// This host's speech configuration — the models, the card, and the voice it answers in.
/// </summary>
/// <remarks>
/// <b>The voice belongs here, not to a surface.</b> Every surface that speaks asks this daemon, and
/// none of them names a voice unless it deliberately wants a different one — so a person hears the
/// same assistant in Discord as in a browser, and changing that is one setting in one place.
/// </remarks>
internal sealed class SpeechOptions
{
    public const string Section = "Speech";

    /// <summary>
    /// What hears: <c>peel</c> (<see cref="TransducerRecogniserFactory.Name"/>), Peel Listen 1 on the processor, which holds
    /// nothing on the card, or <c>whisper</c> (<see cref="WhisperRecogniserFactory.Name"/>), on the card or the processor.
    /// Each has its own section, <see cref="Peel"/> and <see cref="Whisper"/>, and only the chosen one's is read.
    /// </summary>
    public string Recogniser { get; set; } = TransducerRecogniserFactory.Name;

    /// <summary>Whisper's settings, read when <see cref="Recogniser"/> is <c>whisper</c>.</summary>
    public WhisperSettings Whisper { get; set; } = new();

    /// <summary>Peel Listen 1's settings, read when <see cref="Recogniser"/> is <c>peel</c>.</summary>
    public PeelSettings Peel { get; set; } = new();

    /// <summary>
    /// The keys whisper's settings had before they had a section of their own. A host that sets one has an override that
    /// would be dropped in silence, so the daemon refuses to start and names the key it moved to.
    /// </summary>
    internal static readonly string[] Moved = ["ModelPath", "UseGpu", "RuntimesFolder", "FlashAttention", "KeepMemory"];

    /// <summary>Each of <see cref="Moved"/> that <paramref name="speech"/> still sets.</summary>
    internal static IEnumerable<string> MovedKeys(IConfiguration speech) => Moved.Where(key => speech[key] is not null);

    /// <summary>
    /// Smart Turn's fp32 model, which answers a recognition request that asks whether the turn is
    /// finished. Empty, or a missing file, is a daemon that gives no verdict.
    /// </summary>
    public string TurnModelPath { get; set; } = "/var/lib/tks-voice/models/smart-turn-v3.2-gpu.onnx";

    /// <summary>
    /// How many threads the verdict runs on, on the processor beside the recogniser.
    /// </summary>
    public int TurnThreads { get; set; } = 2;

    /// <summary>The value of <see cref="Synthesiser"/> for mesm-tts Heart: one voice, on the processor.</summary>
    public const string Mesm = "mesm";

    /// <summary>The value of <see cref="Synthesiser"/> for Kokoro: every voice it ships, on the card.</summary>
    public const string Kokoro = "kokoro";

    /// <summary>
    /// What speaks: <see cref="Mesm"/> or <see cref="Kokoro"/>.
    /// </summary>
    /// <remarks>
    /// <see cref="SpeechModelPath"/> is the chosen one's model, so the two are set together. Kokoro needs its
    /// share of the card in <see cref="GpuBudgetMiB"/> and in the broker's settings as well.
    /// </remarks>
    public string Synthesiser { get; set; } = Mesm;

    /// <summary>The model of the <see cref="Synthesiser"/> chosen.</summary>
    public string SpeechModelPath { get; set; } = "/var/lib/tks-voice/models/mesm-heart-v2g.onnx";

    /// <summary>
    /// Kokoro only. Whether to synthesise speech on the graphics card. Around eight times faster than the
    /// processor and worth roughly 700MB of video memory; a host without a usable card falls back on
    /// its own.
    /// </summary>
    public bool SpeakUseGpu { get; set; } = true;

    /// <summary>
    /// Kokoro only. The most video memory in MiB the synthesis model's allocator holds: its weights and the working
    /// space of the longest piece it is given. A piece that needs more fails that one request. 0 is the
    /// provider's own default, which grows without a cap.
    /// </summary>
    public int SpeakGpuMemoryMiB { get; set; } = 704;

    /// <summary>
    /// Kokoro only. The most tokens in one piece of a sentence the synthesis model is given. The working space grows
    /// with the piece, so this and <see cref="SpeakGpuMemoryMiB"/> are set together.
    /// </summary>
    public int SpeakSegmentTokens { get; set; } = 96;

    /// <summary>
    /// Which voice this host speaks in. mesm-tts has <c>af_heart</c> and no other. Kokoro has many: the
    /// first two letters are the accent and the speaker, <c>a</c> American or <c>b</c> British, then
    /// <c>f</c> or <c>m</c>; anything it can load works, and <see cref="SpeechVoices.Preferred"/> is the set worth choosing from, best-first
    /// within each accent, ordered by how much speech each voice was trained on.
    /// </summary>
    public string Voice { get; set; } = "af_heart";

    /// <summary>
    /// How fast this host speaks, as a percentage of the voice's natural pace.
    /// </summary>
    /// <remarks>
    /// A percentage rather than Kokoro's own multiplier: 100 is the pace the voice was trained at,
    /// and the engine clamps it to <see cref="SpeechEngineOptions.SlowestRate"/> through
    /// <see cref="SpeechEngineOptions.FastestRate"/>. It belongs to the host for the same reason the
    /// voice does — one setting changes how every surface sounds. Rate does not change what synthesis
    /// costs: the work is per character, and a faster reading is the same characters in less audio.
    /// </remarks>
    public int SpeechRate { get; set; } = 100;

    /// <summary>
    /// How long to stay loaded with nothing to say. Zero stays.
    /// </summary>
    /// <remarks>
    /// Ending is the only way to give the memory back: the models cost about 1.6GB and a gigabyte of
    /// video memory, and neither is released by unloading a model inside a running process. Nothing
    /// is lost by exiting — systemd holds the socket, so the next request starts the daemon again and
    /// a surface reconnects without noticing. What it costs is the few seconds of loading, paid by
    /// whoever speaks next, and the assistant harness wakes the daemon ahead of need to hide it.
    /// </remarks>
    public int IdleMinutes { get; set; } = 5;

    /// <summary>
    /// The socket surfaces reach this daemon on.
    /// </summary>
    /// <remarks>
    /// Must match the <c>ListenStream=</c> in <c>tks-voice.socket</c>: systemd binds that path and
    /// hands the listening socket over, so this value is only consulted when the daemon is started by
    /// hand.
    /// </remarks>
    public string SocketPath { get; set; } = "/run/tks-voice/voice.sock";

    /// <summary>
    /// The GPU lease broker's socket, or empty for a host whose card this daemon has to itself.
    /// </summary>
    /// <remarks>
    /// A host with no broker answering here behaves as one with this empty: every piece of work is
    /// granted at once. With one, the daemon waits for its place before it puts the models on the card
    /// and frees them, by exiting, when another service needs the memory.
    /// </remarks>
    public string GpuSocketPath { get; set; } = "/run/tks-gpu/gpu.sock";

    /// <summary>
    /// The video memory in MiB the models on the card need at their peak, measured on the card this daemon runs on. It is what the broker is asked to set aside.
    /// </summary>
    public int GpuBudgetMiB { get; set; } = 928;

    /// <summary>Whether anything this host runs is on the card.</summary>
    internal bool UsesCard =>
        (Recogniser == WhisperRecogniserFactory.Name && Whisper.UseGpu) || (Synthesiser == Kokoro && SpeakUseGpu);

    /// <summary>What hears for this host. Null for a name that is neither.</summary>
    internal IRecogniserFactory? ForHearing() => Recogniser switch
    {
        WhisperRecogniserFactory.Name => new WhisperRecogniserFactory(Whisper.ForRecogniser()),
        TransducerRecogniserFactory.Name => new TransducerRecogniserFactory(Peel.ForRecogniser()),
        _ => null,
    };

    /// <summary>What speaks for this host. Null for a name that is neither.</summary>
    internal ISynthesiserFactory? ForSpeaking() => Synthesiser switch
    {
        Mesm => new MesmSynthesis(),
        Kokoro => new KokoroSynthesis(),
        _ => null,
    };

    /// <summary>This host's settings as the engine reads them.</summary>
    public SpeechEngineOptions ForEngine() => new()
    {
        TurnModelPath = TurnModelPath,
        TurnThreads = TurnThreads,
        SpeechModelPath = SpeechModelPath,
        SpeakUseGpu = SpeakUseGpu,
        SpeakGpuMemoryMiB = SpeakGpuMemoryMiB,
        SpeakSegmentTokens = SpeakSegmentTokens,

        Voice = Voice,
        SpeechRate = SpeechRate,
        IdleMinutes = IdleMinutes,
        SocketPath = SocketPath,
    };
}
