using Microsoft.Extensions.Logging;

using TheKrystalShip.Speech.Engine;

namespace TheKrystalShip.Speech.Engine.Kokoro;

/// <summary>
/// Registers Kokoro as the voice a host answers in.
/// </summary>
/// <remarks>
/// A host that speaks passes one of these to the engine. A host that does not passes nothing, and
/// then never compiles against any of this — which is the point of it being a separate package
/// rather than a setting.
/// </remarks>
public sealed class KokoroSynthesis : ISynthesiserFactory
{
    /// <inheritdoc />
    public ISynthesiser Create(SpeechEngineOptions options, string voice, ILogger logger) =>
        new SpeechSynthesiser(
            options.SpeechModelPath, options.SpeakUseGpu, voice, options.SpeechRate, logger);
}
