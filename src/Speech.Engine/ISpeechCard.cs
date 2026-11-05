namespace TheKrystalShip.Speech.Engine;

/// <summary>
/// How the engine shares the host's video memory with other services: a place in a queue before each
/// piece of work that needs the models, and a way to be told to give the memory back.
/// </summary>
/// <remarks>
/// <para>
/// <b>The engine knows no broker.</b> A host that shares its card with other services registers an
/// implementation over whatever arbitrates it; a host that does not registers none, and the engine
/// behaves as it would alone.
/// </para>
/// <para>
/// <b>Giving the memory back means ending the process.</b> Unloading a model inside a running process
/// returns almost none of the video memory, because the CUDA runtime behind it stays resident, so the
/// callback registered with <see cref="OnReleasing"/> frees the models and the engine then stops serving,
/// which ends the daemon. systemd keeps the socket, and the next request starts it again.
/// </para>
/// </remarks>
public interface ISpeechCard
{
    /// <summary>
    /// True when something else decides when the models may be on the card, so work can wait and the
    /// card can be asked back. False for a host that has the card to itself.
    /// </summary>
    bool Arbitrated { get; }

    /// <summary>
    /// Waits for the card for one piece of work, and returns what ends the work when it is disposed.
    /// Throws <see cref="OperationCanceledException"/> when <paramref name="cancellationToken"/> is
    /// cancelled before the card is granted.
    /// </summary>
    /// <param name="job">A name for the work, unique among the work in flight.</param>
    /// <param name="cancellationToken">Withdraws the work while it waits.</param>
    ValueTask<IAsyncDisposable> BeginAsync(string job, CancellationToken cancellationToken);

    /// <summary>
    /// Registers what to do when the card is asked back. It runs once no work is running, and the card
    /// is given back when it returns.
    /// </summary>
    void OnReleasing(Func<CancellationToken, Task> release);
}

/// <summary>A host with the card to itself: work never waits and the card is never asked back.</summary>
public sealed class SoleOccupant : ISpeechCard
{
    /// <summary>The one instance.</summary>
    public static SoleOccupant Instance { get; } = new();

    private SoleOccupant()
    {
    }

    /// <inheritdoc/>
    public bool Arbitrated => false;

    /// <inheritdoc/>
    public ValueTask<IAsyncDisposable> BeginAsync(string job, CancellationToken cancellationToken) =>
        ValueTask.FromResult<IAsyncDisposable>(NoWork.Instance);

    /// <inheritdoc/>
    public void OnReleasing(Func<CancellationToken, Task> release)
    {
    }

    private sealed class NoWork : IAsyncDisposable
    {
        public static NoWork Instance { get; } = new();

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
