namespace TheKrystalShip.Voice.Engine;

/// <summary>
/// Who computes on the card at this moment: one recognition pass or one piece of synthesis at a time.
/// </summary>
/// <remarks>
/// Each pass builds working memory of its own and frees it when it ends, and the lease the daemon holds is
/// sized for one of them beside the models. A card runs one pass at a time whatever it is asked, so taking
/// turns costs a request the length of the pass in front of it and no throughput; two at once would add their
/// working memory together.
/// </remarks>
public interface ICardTurn
{
    /// <summary>Waits for the card. Dispose what it returns to hand the card on.</summary>
    Task<IDisposable> EnterAsync(CancellationToken cancellationToken);
}
