using System.Diagnostics;
using System.Runtime.InteropServices;

using Microsoft.Extensions.Logging;

using TheKrystalShip.Voice;

namespace TheKrystalShip.Voice.Engine;

/// <summary>
/// The lane in front of a recogniser: which pass runs when, what is answered without one, and how the lane has been getting
/// on.
/// </summary>
/// <remarks>
/// <para>
/// <b>One pass at a time, of two kinds.</b> A recogniser is not safe to use from two threads. Reads (somebody's command) are
/// primed with this host's names; scans (short windows of everyone talking, looked through for words addressed to the host)
/// are unprimed and always give way to reads (<see cref="RecognitionGate"/>).
/// </para>
/// <para>
/// <b>The same recording with a little more quiet is answered from the last reading</b> (<see cref="ReadBefore"/>), whoever
/// asks.
/// </para>
/// </remarks>
internal sealed class RecognitionLane : IDisposable
{
    private readonly IRecogniser _recogniser;
    private readonly ILogger _logger;
    private readonly RecognitionGate _gate;
    private readonly ReadBefore _before;
    private readonly LaneTally _tally = new();
    private readonly LaneTally _scanTally = new();

    private bool _disposed;

    public RecognitionLane(IRecogniser recogniser, RecognitionGate gate, ILogger logger, TimeProvider? clock = null)
    {
        _recogniser = recogniser;
        _gate = gate;
        _logger = logger;
        _before = new ReadBefore(clock ?? TimeProvider.System);
    }

    public bool IsAvailable => _recogniser.IsAvailable;

    /// <summary>Whether scans can be answered.</summary>
    public bool CanScan => _recogniser.IsAvailable && _recogniser.CanScan;

    public string Runtime => _recogniser.Runtime;

    public string Detail => _recogniser.Detail;

    /// <summary>How recognition has been getting on since this process started.</summary>
    public SpeechLane Reported() =>
        _tally.Reported(IsAvailable, Detail, _recogniser.ModelName, _recogniser.ModelBytes, Runtime) with
        {
            Engine = _recogniser.Engine,
        };

    /// <summary>How scanning has been getting on since this process started.</summary>
    public SpeechLane ReportedScanning() =>
        _scanTally.Reported(CanScan, IsAvailable ? _recogniser.ScanDetail : Detail, _recogniser.ModelName,
            _recogniser.ModelBytes, Runtime) with
        {
            Engine = _recogniser.Engine,
        };

    /// <summary>
    /// Reads one utterance, 16 kHz mono signed 16-bit PCM, conditioned on <paramref name="vocabulary"/>.
    /// </summary>
    /// <param name="pcm">The utterance.</param>
    /// <param name="vocabulary">Names this host uses that a general recogniser would not know.</param>
    /// <param name="ifIdle">
    /// Give up rather than queue when a pass is already running. For work that is worth doing and never worth waiting for:
    /// anything speculative that queued would sit in front of somebody's finished sentence, spending the wait it was added to
    /// shorten.
    /// </param>
    /// <param name="ct">Abandons the pass.</param>
    public async Task<(SpeechProtocol.Outcome Outcome, string Text)> ReadAsync(
        byte[] pcm, string vocabulary, bool ifIdle, CancellationToken ct = default)
    {
        if (!_recogniser.IsAvailable) return (SpeechProtocol.Outcome.Unavailable, string.Empty);

        double seconds = pcm.Length / (16000.0 * 2);

        _tally.Queued();
        try
        {
            if (ifIdle)
            {
                if (!_gate.TryEnter(yieldToReads: false))
                {
                    _tally.Finished(SpeechProtocol.Outcome.Busy, 0);
                    return (SpeechProtocol.Outcome.Busy, string.Empty);
                }
            }
            else
            {
                await _gate.EnterReadAsync(ct);
            }
        }
        finally
        {
            _tally.Dequeued();
        }

        var timer = Stopwatch.StartNew();
        _tally.Started();
        try
        {
            // The sentence was read at its first quiet, and only more quiet has come since.
            string? known = _before.Of(pcm, vocabulary);
            if (known is null && !HasRoom())
            {
                _tally.Finished(SpeechProtocol.Outcome.Failed, (int)timer.ElapsedMilliseconds);
                return (SpeechProtocol.Outcome.Failed, string.Empty);
            }

            string text = known ?? await PassAsync(() => _recogniser.Read(Samples(pcm), vocabulary, ifIdle, ct), ct);
            if (known is null && !ifIdle) _before.Keep(pcm, vocabulary, text);

            timer.Stop();
            _tally.Finished(SpeechProtocol.Outcome.Done, (int)timer.ElapsedMilliseconds, seconds);
            _logger.LogDebug("Speech: read {Seconds:F1}s of audio in {Elapsed}ms", seconds, timer.ElapsedMilliseconds);

            return (SpeechProtocol.Outcome.Done, text);
        }
        catch (OperationCanceledException)
        {
            _tally.Finished(SpeechProtocol.Outcome.Failed, (int)timer.ElapsedMilliseconds);
            return (SpeechProtocol.Outcome.Failed, string.Empty);
        }
        catch (Exception ex)
        {
            // One utterance failing to recognise is not the daemon failing. The person is still talking and the next thing
            // they say may well come through.
            _tally.Finished(SpeechProtocol.Outcome.Failed, (int)timer.ElapsedMilliseconds);
            _logger.LogWarning(ex, "Speech: could not recognise an utterance");
            return (SpeechProtocol.Outcome.Failed, string.Empty);
        }
        finally
        {
            _gate.Leave();
        }
    }

    /// <summary>
    /// Looks through a short window of somebody talking, 16 kHz mono signed 16-bit PCM, without waiting for a pass.
    /// </summary>
    /// <remarks>
    /// <see cref="SpeechProtocol.Outcome.Busy"/> whenever a pass is running or a read is waiting for one.
    /// </remarks>
    public async Task<(SpeechProtocol.Outcome Outcome, SpeechScan Scan)> ScanAsync(byte[] pcm, CancellationToken ct = default)
    {
        if (!CanScan) return (SpeechProtocol.Outcome.Unavailable, SpeechScan.Empty);

        _scanTally.Queued();
        bool entered;
        try
        {
            entered = _gate.TryEnter(yieldToReads: true);
        }
        finally
        {
            _scanTally.Dequeued();
        }

        if (!entered)
        {
            _scanTally.Finished(SpeechProtocol.Outcome.Busy, 0);
            return (SpeechProtocol.Outcome.Busy, SpeechScan.Empty);
        }

        double seconds = pcm.Length / (16000.0 * 2);
        var timer = Stopwatch.StartNew();
        _scanTally.Started();
        try
        {
            if (!HasRoom())
            {
                _scanTally.Finished(SpeechProtocol.Outcome.Failed, (int)timer.ElapsedMilliseconds);
                return (SpeechProtocol.Outcome.Failed, SpeechScan.Empty);
            }

            SpeechScan scan = await PassAsync(() => _recogniser.Scan(Samples(pcm), ct), ct);

            timer.Stop();
            _scanTally.Finished(SpeechProtocol.Outcome.Done, (int)timer.ElapsedMilliseconds, seconds);
            return (SpeechProtocol.Outcome.Done, scan);
        }
        catch (OperationCanceledException)
        {
            _scanTally.Finished(SpeechProtocol.Outcome.Failed, (int)timer.ElapsedMilliseconds);
            return (SpeechProtocol.Outcome.Failed, SpeechScan.Empty);
        }
        catch (Exception ex)
        {
            _scanTally.Finished(SpeechProtocol.Outcome.Failed, (int)timer.ElapsedMilliseconds);
            _logger.LogWarning(ex, "Speech: could not scan a window");
            return (SpeechProtocol.Outcome.Failed, SpeechScan.Empty);
        }
        finally
        {
            _gate.Leave();
        }
    }

    /// <summary>Whether the recogniser can be given what a pass works in; a pass without it is not started.</summary>
    private bool HasRoom()
    {
        if (_recogniser.HasRoom(out string why)) return true;

        _logger.LogWarning("Speech: not reading — {Why}", why);
        return false;
    }

    // A pass keeps its thread for as long as it takes, so it is not run on the caller's.
    private static Task<T> PassAsync<T>(Func<T> pass, CancellationToken ct) => Task.Run(pass, ct);

    // 16-bit samples as the fractions a recogniser takes.
    private static float[] Samples(byte[] pcm)
    {
        ReadOnlySpan<short> from = MemoryMarshal.Cast<byte, short>(pcm);
        var to = new float[from.Length];
        for (int i = 0; i < to.Length; i++) to[i] = from[i] / 32768f;
        return to;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _recogniser.Dispose();
    }
}
