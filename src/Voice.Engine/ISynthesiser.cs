using Microsoft.Extensions.Logging;

using TheKrystalShip.Voice;

namespace TheKrystalShip.Voice.Engine;

/// <summary>
/// Something that turns text into audio, for a host that answers out loud.
/// </summary>
/// <remarks>
/// <b>A host registers one or it does not.</b> There is no setting that turns synthesis off, because
/// a host that never speaks should not be carrying a synthesiser's dependencies in the first place —
/// and for Kokoro that is tens of megabytes of text normalisation before a single model is loaded.
/// Registering the implementation is the switch, and a host that registers none answers
/// <c>Unavailable</c>, which the protocol has always defined as an absence rather than a failure.
/// </remarks>
public interface ISynthesiser : IDisposable
{
    /// <summary>Whether a model actually loaded.</summary>
    bool IsAvailable { get; }

    /// <summary>Which runtime it loaded on — <c>gpu</c>, <c>cpu</c>, or <c>unknown</c>.</summary>
    string Runtime { get; }

    /// <summary>What loaded, in a form worth putting in a status line.</summary>
    string Detail { get; }

    /// <summary>What this lane has done since it loaded.</summary>
    SpeechLane Reported();

    /// <summary>
    /// Speaks a sentence, handing over the audio as it is made: 24kHz mono signed 16-bit PCM, in order.
    /// </summary>
    /// <param name="text">What to say.</param>
    /// <param name="voice">The voice to say it in.</param>
    /// <param name="made">
    /// Takes each slice as soon as there is one. It returns at once and never waits for a listener, so a
    /// synthesiser calls it from wherever the audio is made, with the card or its own lock held. A
    /// synthesiser that makes a sentence in one piece calls it once.
    /// </param>
    /// <param name="ct">Stops the work at the next point it can stop.</param>
    /// <returns>How it went. Slices already handed over stand, whatever this says.</returns>
    Task<SpeechProtocol.Outcome> SayAsync(string text, string? voice, Action<byte[]> made, CancellationToken ct);

    /// <summary>
    /// Speaks a sentence and returns all of it. The slices of
    /// <see cref="SayAsync(string, string?, Action{byte[]}, CancellationToken)"/>, joined.
    /// </summary>
    async Task<(SpeechProtocol.Outcome Outcome, byte[] Audio)> SayAsync(
        string text, string? voice, CancellationToken ct)
    {
        using var whole = new MemoryStream();
        SpeechProtocol.Outcome outcome = await SayAsync(text, voice, slice => whole.Write(slice), ct);

        return (outcome, outcome == SpeechProtocol.Outcome.Done ? whole.ToArray() : []);
    }
}

/// <summary>
/// Builds the synthesiser a host has chosen to register.
/// </summary>
/// <remarks>
/// A factory rather than an instance, because the engine decides when the models load — which is a
/// lifetime question the host has already answered by configuration, not one the host should have to
/// re-implement.
/// </remarks>
public interface ISynthesiserFactory
{
    /// <summary>
    /// Whether what this makes runs on the card. One that does not is loaded and used without a place on
    /// it, and without loading the recogniser that does need one.
    /// </summary>
    bool UsesCard(SpeechEngineOptions options) => true;

    /// <summary>The voices it can speak in, best first.</summary>
    IReadOnlyList<string> Voices => InstalledVoices.Offered();

    /// <summary>The voice called <paramref name="name"/> as it is spelled here, or null when there is none.</summary>
    string? VoiceNamed(string? name) => Path.GetFileNameWithoutExtension(InstalledVoices.Find(name));

    /// <summary>Loads a synthesiser. Called once, when the engine loads its models.</summary>
    ISynthesiser Create(SpeechEngineOptions options, string voice, ILogger logger);

    /// <summary>
    /// Loads a synthesiser that takes <paramref name="turn"/> for each pass it makes on the card. A factory
    /// that does not use the card has nothing to take turns for, so the default ignores it.
    /// </summary>
    ISynthesiser Create(SpeechEngineOptions options, string voice, ILogger logger, ICardTurn turn) =>
        Create(options, voice, logger);
}
