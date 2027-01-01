namespace TheKrystalShip.Voice.Engine.Whisper;

/// <summary>
/// What a host tells whisper: the model, the card, and how much of the window to encode.
/// </summary>
/// <remarks>
/// <b>Plain settings, deliberately undecorated.</b> A host that describes its configuration to something describes it on its
/// own settings class and maps it onto this one.
/// </remarks>
public sealed class WhisperOptions
{
    /// <summary>The whisper model used to recognise speech.</summary>
    public string ModelPath { get; set; } = string.Empty;

    /// <summary>Whether to recognise on the graphics card, falling back to the processor.</summary>
    public bool UseGpu { get; set; } = true;

    /// <summary>
    /// Which whisper runtimes to try, in order — <c>vulkan</c>, <c>cuda</c>, <c>cpu</c>, <c>coreml</c>, <c>openvino</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A host knows what card it has; whisper does not.</b> The loader takes the first runtime that initialises, so the
    /// order is a preference and the last entry is the fallback. Naming a runtime whose files were never shipped is not an
    /// error, it is simply skipped — which is why a list that matches nothing ends as a host that cannot hear, and says so.
    /// </para>
    /// <para>
    /// Empty keeps the common case: the card through CUDA, then the processor, or the processor alone when
    /// <see cref="UseGpu"/> is off.
    /// </para>
    /// </remarks>
    public IReadOnlyList<string> Accelerators { get; set; } = [];

    /// <summary>
    /// How much of whisper's thirty-second window to actually encode, in encoder frames, or zero to encode all of it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>whisper pads every clip to thirty seconds</b>, so by default a one-second utterance costs the same encode as a
    /// thirty-second one — and on a modest card that is most of the time a spoken command takes. Measured on a Quadro P2000:
    /// a three-second clip takes 870 ms with the full window and 183 ms with the window set to four seconds.
    /// </para>
    /// <para>
    /// Roughly fifty frames to the second, so 200 is four seconds and 300 is six. Anything longer than the window is
    /// <b>truncated, not rejected</b>, so it is sized to the longest thing a host expects to hear rather than to the
    /// shortest. A smaller window also makes the occasional repeated phrase more likely, which is the trade being made.
    /// </para>
    /// </remarks>
    public int AudioContextFrames { get; set; }

    /// <summary>
    /// The encoded window scans are read in, in encoder frames, or zero for a recogniser that answers no scans.
    /// </summary>
    /// <remarks>
    /// <b>Sized to be longer than the windows surfaces send, not equal to them.</b> Surfaces scan three seconds at a time; 200
    /// frames is four seconds. Measured on a Quadro P2000, three-second windows read in a quarter of a second at 200 and ran
    /// away into repeated phrases taking up to 15 s at 150, where the audio fills the window.
    /// </remarks>
    public int ScanAudioContextFrames { get; set; } = 200;

    /// <summary>
    /// The whisper library to load, when this host supplies its own instead of using a prebuilt one.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Which native a machine can run is a fact about that machine.</b> The prebuilt runtimes cover the common cases and
    /// this is empty for a host that fits one of them. A host that does not names its own build here, and the two reasons it
    /// might both fail quietly rather than loudly: a CUDA native compiled for newer cards carries no PTX, so an older card
    /// silently falls back to the processor at a fortieth of the speed; and a CPU backend compiled for AVX2 does not refuse
    /// to load on a processor without it, it dies on the first request that reaches one of those instructions.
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
    /// It holds a <c>runtimes</c> folder as the packages lay it out, <c>runtimes/cuda/win-x64</c> for one. A host that gets
    /// the large library for its card apart from the program keeps it there. What is missing in it is taken from beside the
    /// program. <see cref="NativeLibraryPath"/> wins over it.
    /// </remarks>
    public string RuntimesFolder { get; set; } = string.Empty;

    /// <summary>
    /// Whether whisper computes attention in one fused pass. It leaves out the attention scores' intermediate buffers, which
    /// are about a third of the video memory a recognition pass takes, and transcribes the same words.
    /// </summary>
    public bool FlashAttention { get; set; } = true;

    /// <summary>
    /// Whether whisper keeps its working memory on the card between passes. It never does where the voice speaks on the card
    /// too.
    /// </summary>
    public bool KeepMemory { get; set; } = true;
}
