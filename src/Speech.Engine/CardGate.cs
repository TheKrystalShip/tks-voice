namespace TheKrystalShip.Speech.Engine;

/// <summary>
/// Puts each piece of work that needs the models behind the card, and lets the card be given back
/// without cutting any of it off.
/// </summary>
/// <remarks>
/// <para>
/// <b>Work either runs whole or is turned away.</b> A request waiting for the card when it is asked back
/// is withdrawn and reported as not run; a request that has the card finishes before the models are
/// freed. Nothing is stopped halfway.
/// </para>
/// <para>
/// <b>Unqueued work counts as running.</b> A scan never waits, so it holds no place in the queue, but the
/// models are not freed under it.
/// </para>
/// </remarks>
internal sealed class CardGate(ISpeechCard card)
{
    private readonly object _gate = new();
    private readonly CancellationTokenSource _waiting = new();
    private TaskCompletionSource? _idle;
    private int _running;
    private long _next;
    private bool _draining;

    /// <summary>Whether the card has been asked back, so no new work is taken.</summary>
    public bool Draining
    {
        get { lock (_gate) return _draining; }
    }

    /// <summary>Whether something other than this host decides when the models may be on the card.</summary>
    public bool Arbitrated => card.Arbitrated;

    /// <summary>
    /// Runs <paramref name="work"/> once the card is granted. Returns false, having run nothing, when the
    /// card has been asked back or is asked back while the work waits.
    /// </summary>
    public async Task<bool> RunAsync(string kind, Func<CancellationToken, Task> work, CancellationToken cancellationToken)
    {
        if (Draining) return false;

        IAsyncDisposable lease;
        using (var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _waiting.Token))
        {
            try
            {
                lease = await card.BeginAsync($"{kind}-{Interlocked.Increment(ref _next)}", waiting.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return false;
            }
        }

        await using (lease.ConfigureAwait(false))
        {
            if (!Enter()) return false;

            try
            {
                await work(cancellationToken).ConfigureAwait(false);
                return true;
            }
            finally
            {
                Exit();
            }
        }
    }

    /// <summary>Takes a place for work that never waits; false when the card has been asked back.</summary>
    public bool TryEnter() => Enter();

    /// <summary>Gives the place back.</summary>
    public void Exit()
    {
        lock (_gate)
        {
            if (--_running == 0) _idle?.TrySetResult();
        }
    }

    /// <summary>
    /// The card has been asked back. Turns away what waits, lets what runs finish, then runs
    /// <paramref name="free"/>. Work arriving after this is turned away.
    /// </summary>
    public async Task DrainAsync(Func<Task> free)
    {
        Task running;
        lock (_gate)
        {
            _draining = true;
            _idle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            if (_running == 0) _idle.TrySetResult();
            running = _idle.Task;
        }

        await _waiting.CancelAsync().ConfigureAwait(false);
        await running.ConfigureAwait(false);
        await free().ConfigureAwait(false);
    }

    private bool Enter()
    {
        lock (_gate)
        {
            if (_draining) return false;
            _running++;
            return true;
        }
    }
}
