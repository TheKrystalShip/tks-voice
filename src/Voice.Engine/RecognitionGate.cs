namespace TheKrystalShip.Voice.Engine;

/// <summary>
/// The one pass the card runs at a time, and who gets it next.
/// </summary>
/// <remarks>
/// <para>
/// <b>A read waits; a scan never does.</b> Somebody who said a command is waiting for the answer, so a
/// read queues for the card. A scan is one of many — every person in a channel, every half second —
/// and a scan that queued would sit in front of that command. So a scan takes the card only when
/// nothing holds it <em>and nobody is waiting for it</em>, and is otherwise turned away. The most a
/// read waits behind scanning is the one scan already running.
/// </para>
/// <para>
/// <b>Not two queues on the card.</b> Measured on a Quadro P2000, a second whisper instance reading
/// at the same time adds no throughput: both slow down by the other's share. Serial is what the card
/// is, so serial is what this is.
/// </para>
/// </remarks>
internal sealed class RecognitionGate : ICardTurn, IDisposable
{
    private readonly SemaphoreSlim _card = new(1, 1);
    private int _readsWaiting;

    /// <summary>Waits for the card, ahead of any scan. Pair with <see cref="Leave"/>.</summary>
    public async Task EnterReadAsync(CancellationToken ct)
    {
        Interlocked.Increment(ref _readsWaiting);
        try
        {
            await _card.WaitAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Decrement(ref _readsWaiting);
        }
    }

    /// <summary>
    /// Waits for the card on behalf of work that is neither a read nor a scan, which is neither ahead of a
    /// scan nor behind one.
    /// </summary>
    public async Task<IDisposable> EnterAsync(CancellationToken cancellationToken)
    {
        await _card.WaitAsync(cancellationToken).ConfigureAwait(false);
        return new Turn(this);
    }

    private sealed class Turn(RecognitionGate gate) : IDisposable
    {
        private int _over;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _over, 1) == 0) gate.Leave();
        }
    }

    /// <summary>Takes the card when it is free, without waiting. Pair a true with <see cref="Leave"/>.</summary>
    /// <remarks>
    /// Used by a read that is speculative too, and by every scan. Scans additionally give way to a read
    /// that is waiting, which a speculative read does not: a speculative read is still somebody's
    /// sentence, only unfinished.
    /// </remarks>
    public bool TryEnter(bool yieldToReads)
    {
        if (yieldToReads && Volatile.Read(ref _readsWaiting) > 0) return false;
        if (!_card.Wait(0)) return false;

        // A read may have started waiting between the check and taking the card. It gets the card.
        if (yieldToReads && Volatile.Read(ref _readsWaiting) > 0)
        {
            _card.Release();
            return false;
        }

        return true;
    }

    public void Leave() => _card.Release();

    public void Dispose() => _card.Dispose();
}
