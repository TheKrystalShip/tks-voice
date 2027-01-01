using Microsoft.Extensions.Logging;

using TheKrystalShip.Voice;

namespace TheKrystalShip.Voice.Engine;

/// <summary>
/// Something that turns speech into text: one pass at a time, over 16 kHz mono samples.
/// </summary>
/// <remarks>
/// <para>
/// <b>It knows nothing about who is asking.</b> The names to expect arrive with each read, and what the words mean is the
/// surface's business. The lane in front of it (<see cref="RecognitionLane"/>) decides when a pass runs, which reads wait
/// and which are turned away, and what is answered from the last reading; a recogniser only runs the pass it is given.
/// </para>
/// <para>
/// <b>Not safe to use from two threads.</b> The lane never asks for two passes at once.
/// </para>
/// </remarks>
public interface IRecogniser : IDisposable
{
    /// <summary>Whether a model actually loaded.</summary>
    bool IsAvailable { get; }

    /// <summary>Which runtime it loaded on: <c>gpu</c>, <c>cpu</c>, or <c>unknown</c>. What loaded, not what was asked for.</summary>
    string Runtime { get; }

    /// <summary>What loaded, or why nothing did, in a form worth putting in a status line.</summary>
    string Detail { get; }

    /// <summary>What kind of model it is, as the status names it: <c>whisper</c> or <c>peel</c>.</summary>
    string Engine { get; }

    /// <summary>The model's name: its file, or its folder and size for a model made of several files.</summary>
    string ModelName { get; }

    /// <summary>The model's size on disk, every file of it; zero when it is not there to measure.</summary>
    long ModelBytes { get; }

    /// <summary>Whether it answers scans.</summary>
    bool CanScan { get; }

    /// <summary>What the scanning lane reports: how scans are read, or why there are none.</summary>
    string ScanDetail { get; }

    /// <summary>
    /// Whether a pass can be given what it works in right now. False with <paramref name="why"/> when it cannot, and the
    /// request then fails without a pass; a recogniser with nothing to run out of always answers true.
    /// </summary>
    bool HasRoom(out string why);

    /// <summary>Reads one utterance, conditioned on the names in <paramref name="vocabulary"/>.</summary>
    /// <param name="samples">16 kHz mono, in [-1, 1].</param>
    /// <param name="vocabulary">The names to expect, as <see cref="SpokenVocabulary"/> composes them; empty for none.</param>
    /// <param name="speculative">A look at a sentence that may not be finished: worth an answer now, never worth a retry.</param>
    /// <param name="ct">Stops the pass at the next point it can stop.</param>
    /// <exception cref="OperationCanceledException">It was cut short.</exception>
    string Read(float[] samples, string vocabulary, bool speculative, CancellationToken ct);

    /// <summary>
    /// Looks through a short window for what is said in it, unprimed, with each word placed in time, so that
    /// <see cref="SpeechScan.StartOf"/> can turn a position in its text into a time.
    /// </summary>
    /// <exception cref="OperationCanceledException">It was cut short.</exception>
    SpeechScan Scan(float[] samples, CancellationToken ct);
}

/// <summary>
/// Builds the recogniser a host has chosen. The host constructs it with the recogniser's own settings, so the engine carries
/// none of them.
/// </summary>
/// <remarks>
/// A factory rather than an instance, because the engine decides when the model loads, and loads it again after giving the
/// card back.
/// </remarks>
public interface IRecogniserFactory
{
    /// <summary>
    /// Whether what this makes runs on the card. Work for one that does not takes no place on the card and never waits for
    /// whatever arbitrates it.
    /// </summary>
    bool UsesCard { get; }

    /// <summary>What kind of model it makes, as the status names it.</summary>
    string Engine { get; }

    /// <summary>
    /// The hearing and scanning lanes before anything has loaded: the model's name and its size on disk, and nothing
    /// invented.
    /// </summary>
    (SpeechLane Hearing, SpeechLane Scanning) Waiting();

    /// <summary>Loads a recogniser. Its load lines, failure included, are written here.</summary>
    /// <param name="logger">Where it writes.</param>
    /// <param name="voiceOnCard">Whether the voice runs on the card too, and needs the memory a pass works in.</param>
    IRecogniser Create(ILogger logger, bool voiceOnCard);
}
