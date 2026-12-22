using System.Diagnostics;

using Microsoft.Extensions.Logging;

namespace TheKrystalShip.Voice.Engine;

/// <summary>
/// The queue a synthesiser says its sentences in: one at a time, each counted and timed.
/// </summary>
/// <remarks>
/// What every synthesiser does around its model, whatever the model is. A failure belongs to the request
/// that asked, and is an outcome rather than an exception: failing to say an answer out loud is not failing
/// to answer, because the words are already in front of the reader.
/// </remarks>
public sealed class SpeakingLane(ILogger logger) : IDisposable
{
    private readonly SemaphoreSlim _one = new(1, 1);

    /// <summary>What this lane has done.</summary>
    public LaneTally Tally { get; } = new();

    /// <summary>
    /// Says <paramref name="text"/> through <paramref name="speak"/>, once whoever is ahead has finished.
    /// </summary>
    /// <param name="text">What is being said.</param>
    /// <param name="made">Takes each slice of audio, 24kHz mono signed 16-bit PCM.</param>
    /// <param name="speak">Runs the model, handing each slice to the callback it is given.</param>
    /// <param name="ct">Stops the waiting, or the work at the next point it can stop.</param>
    public async Task<SpeechProtocol.Outcome> SayAsync(
        string text, Action<byte[]> made, Func<Action<byte[]>, Task> speak, CancellationToken ct)
    {
        Tally.Queued();
        try
        {
            await _one.WaitAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            Tally.Dequeued();
        }

        var timer = Stopwatch.StartNew();
        Tally.Started();
        try
        {
            long bytes = 0;
            int? first = null;
            await speak(slice =>
            {
                first ??= (int)timer.ElapsedMilliseconds;
                bytes += slice.Length;
                made(slice);
            }).ConfigureAwait(false);

            timer.Stop();
            double seconds = bytes / (24000.0 * 2);

            Tally.Finished(
                SpeechProtocol.Outcome.Done, (int)timer.ElapsedMilliseconds, seconds, text.Length, first);
            logger.LogDebug(
                "Speech: synthesised {Characters} characters into {Seconds:F1}s of audio in {Elapsed}ms",
                text.Length, seconds, timer.ElapsedMilliseconds);

            return SpeechProtocol.Outcome.Done;
        }
        catch (OperationCanceledException)
        {
            Tally.Abandoned();
            return SpeechProtocol.Outcome.Failed;
        }
        catch (Exception ex)
        {
            Tally.Finished(SpeechProtocol.Outcome.Failed, (int)timer.ElapsedMilliseconds);
            logger.LogWarning(ex, "Speech: could not synthesise a reply — it stands in text only");
            return SpeechProtocol.Outcome.Failed;
        }
        finally
        {
            _one.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose() => _one.Dispose();
}
