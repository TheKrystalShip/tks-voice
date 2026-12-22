using Microsoft.Extensions.Logging;

namespace TheKrystalShip.Voice.Engine.Mesm;

/// <summary>
/// Registers mesm-tts Heart as the voice a host answers in: <c>af_heart</c>, on the processor.
/// </summary>
public sealed class MesmSynthesis : ISynthesiserFactory
{
    /// <summary>The one voice the model has.</summary>
    public const string Voice = "af_heart";

    /// <inheritdoc />
    public bool UsesCard(SpeechEngineOptions options) => false;

    /// <inheritdoc />
    public IReadOnlyList<string> Voices { get; } = [Voice];

    /// <inheritdoc />
    public string? VoiceNamed(string? name) =>
        Voice.Equals(name?.Trim(), StringComparison.OrdinalIgnoreCase) ? Voice : null;

    /// <inheritdoc />
    public ISynthesiser Create(SpeechEngineOptions options, string voice, ILogger logger) =>
        new MesmSynthesiser(options.SpeechModelPath, options.SpeechRate, VoiceNamed, logger);
}
