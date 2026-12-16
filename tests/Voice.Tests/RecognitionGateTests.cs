using FluentAssertions;

using TheKrystalShip.Voice.Engine;

using Xunit;

namespace Voice.Tests;

public sealed class RecognitionGateTests
{
    [Fact]
    public async Task ATurnExcludesEveryOtherPassUntilItIsHandedOn()
    {
        using var gate = new RecognitionGate();
        ICardTurn turn = gate;

        IDisposable first = await turn.EnterAsync(CancellationToken.None);
        Task<IDisposable> second = turn.EnterAsync(CancellationToken.None);

        second.IsCompleted.Should().BeFalse();
        gate.TryEnter(yieldToReads: false).Should().BeFalse();

        first.Dispose();
        (await second).Dispose();

        gate.TryEnter(yieldToReads: false).Should().BeTrue();
        gate.Leave();
    }

    [Fact]
    public async Task HandingAturnOnTwiceHandsItOnOnce()
    {
        using var gate = new RecognitionGate();

        IDisposable turn = await ((ICardTurn)gate).EnterAsync(CancellationToken.None);
        turn.Dispose();
        turn.Dispose();

        gate.TryEnter(yieldToReads: false).Should().BeTrue();
        gate.TryEnter(yieldToReads: false).Should().BeFalse();
        gate.Leave();
    }

    [Fact]
    public async Task AWaitingTurnCanBeAbandoned()
    {
        using var gate = new RecognitionGate();
        using IDisposable held = await ((ICardTurn)gate).EnterAsync(CancellationToken.None);
        using var abandon = new CancellationTokenSource();

        Task<IDisposable> waiting = ((ICardTurn)gate).EnterAsync(abandon.Token);
        await abandon.CancelAsync();

        await waiting.Awaiting(t => t).Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task AScanGivesWayToAReadButNotToAPieceOfSynthesis()
    {
        using var gate = new RecognitionGate();

        using IDisposable held = await ((ICardTurn)gate).EnterAsync(CancellationToken.None);
        Task<IDisposable> piece = ((ICardTurn)gate).EnterAsync(CancellationToken.None);

        held.Dispose();
        (await piece).Dispose();

        gate.TryEnter(yieldToReads: true).Should().BeTrue();
        gate.Leave();
    }
}
