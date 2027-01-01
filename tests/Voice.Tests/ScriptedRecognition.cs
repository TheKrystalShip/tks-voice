using Microsoft.Extensions.Logging;

using TheKrystalShip.Voice;
using TheKrystalShip.Voice.Engine;

namespace Voice.Tests;

/// <summary>
/// A recogniser for the server's tests: it answers what it was told to, on the card or off it, and a read waits for the test
/// when the test holds it.
/// </summary>
internal sealed class ScriptedRecognition(bool onCard = false, string says = "heard") : IRecogniserFactory, IRecogniser
{
    private readonly ManualResetEventSlim _open = new(initialState: true);
    private readonly TaskCompletionSource _reading = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _created;

    /// <summary>How many times the server loaded it.</summary>
    public int Created => Volatile.Read(ref _created);

    /// <summary>Makes every read wait until <see cref="Release"/>.</summary>
    public void Hold() => _open.Reset();

    /// <summary>Lets the reads that wait go on.</summary>
    public void Release() => _open.Set();

    /// <summary>Completes once a read has started.</summary>
    public Task Reading => _reading.Task;

    public bool UsesCard => onCard;

    public string Engine => "scripted";

    public (SpeechLane Hearing, SpeechLane Scanning) Waiting() =>
        (new SpeechLane { Engine = Engine, Detail = "not loaded yet" }, new SpeechLane { Engine = Engine, Detail = "not loaded yet" });

    public IRecogniser Create(ILogger logger, bool voiceOnCard)
    {
        Interlocked.Increment(ref _created);
        return this;
    }

    public bool IsAvailable => true;

    public string Runtime => onCard ? "gpu" : "cpu";

    public string Detail => "scripted";

    public string ModelName => "scripted";

    public long ModelBytes => 1;

    public bool CanScan => true;

    public string ScanDetail => "scripted";

    public bool HasRoom(out string why)
    {
        why = string.Empty;
        return true;
    }

    public string Read(float[] samples, string vocabulary, bool speculative, CancellationToken ct)
    {
        _reading.TrySetResult();
        _open.Wait(ct);
        return says;
    }

    public SpeechScan Scan(float[] samples, CancellationToken ct) =>
        new($" {says}", [new SpokenToken($" {says}", 0, samples.Length / 16)]);

    public void Dispose()
    {
    }
}
