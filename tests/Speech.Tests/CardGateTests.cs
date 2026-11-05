using FluentAssertions;

using TheKrystalShip.Speech.Engine;

using Xunit;

namespace Speech.Tests;

public sealed class CardGateTests
{
    [Fact]
    public async Task WorkRunsAtOnceOnAHostThatHasTheCardToItself()
    {
        var gate = new CardGate(SoleOccupant.Instance);
        bool ran = false;

        bool taken = await gate.RunAsync("read", _ => { ran = true; return Task.CompletedTask; }, CancellationToken.None);

        taken.Should().BeTrue();
        ran.Should().BeTrue();
        gate.Arbitrated.Should().BeFalse();
    }

    [Fact]
    public async Task WorkWaitsForItsPlaceAndEndsItsLeaseWhenDone()
    {
        var card = new ScriptedCard { HoldGrants = true };
        var gate = new CardGate(card);
        var started = new TaskCompletionSource();

        Task<bool> work = gate.RunAsync("read", _ => { started.SetResult(); return Task.CompletedTask; }, CancellationToken.None);
        await card.WaitingAsync(1);
        started.Task.IsCompleted.Should().BeFalse("the card has not been granted");

        card.GrantNext();

        (await work).Should().BeTrue();
        started.Task.IsCompleted.Should().BeTrue();
        card.Ended.Should().Be(1);
    }

    [Fact]
    public async Task ADrainFinishesWhatRunsBeforeItFreesTheModels()
    {
        var card = new ScriptedCard();
        var gate = new CardGate(card);
        var release = new TaskCompletionSource();
        var running = new TaskCompletionSource();
        bool freed = false;

        Task<bool> work = gate.RunAsync("read", async _ => { running.SetResult(); await release.Task; }, CancellationToken.None);
        await running.Task;

        Task draining = gate.DrainAsync(() => { freed = true; return Task.CompletedTask; });
        await Eventually(() => gate.Draining);
        freed.Should().BeFalse("a read is still running");

        release.SetResult();
        await draining;

        (await work).Should().BeTrue("what had the card finishes");
        freed.Should().BeTrue();
    }

    [Fact]
    public async Task ADrainTurnsAwayWhatWaitsForItsPlace()
    {
        var card = new ScriptedCard { HoldGrants = true };
        var gate = new CardGate(card);
        bool ran = false;

        Task<bool> work = gate.RunAsync("read", _ => { ran = true; return Task.CompletedTask; }, CancellationToken.None);
        await card.WaitingAsync(1);

        await gate.DrainAsync(() => Task.CompletedTask);

        (await work).Should().BeFalse();
        ran.Should().BeFalse();
    }

    [Fact]
    public async Task WorkArrivingAfterADrainIsTurnedAway()
    {
        var gate = new CardGate(new ScriptedCard());
        await gate.DrainAsync(() => Task.CompletedTask);

        bool taken = await gate.RunAsync("read", _ => Task.CompletedTask, CancellationToken.None);

        taken.Should().BeFalse();
        gate.TryEnter().Should().BeFalse();
    }

    [Fact]
    public async Task ADrainWaitsForUnqueuedWorkToo()
    {
        var gate = new CardGate(new ScriptedCard());
        gate.TryEnter().Should().BeTrue();
        bool freed = false;

        Task draining = gate.DrainAsync(() => { freed = true; return Task.CompletedTask; });
        await Eventually(() => gate.Draining);
        freed.Should().BeFalse("a scan is still running");

        gate.Exit();
        await draining;

        freed.Should().BeTrue();
    }

    [Fact]
    public async Task ACallersOwnCancellationIsTheirsNotATurningAway()
    {
        var card = new ScriptedCard { HoldGrants = true };
        var gate = new CardGate(card);
        using var gone = new CancellationTokenSource();

        Task<bool> work = gate.RunAsync("read", _ => Task.CompletedTask, gone.Token);
        await card.WaitingAsync(1);
        await gone.CancelAsync();

        Func<Task> wait = async () => await work;
        await wait.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task EveryPieceOfWorkIsNamedUniquely()
    {
        var card = new ScriptedCard();
        var gate = new CardGate(card);

        await gate.RunAsync("read", _ => Task.CompletedTask, CancellationToken.None);
        await gate.RunAsync("read", _ => Task.CompletedTask, CancellationToken.None);

        card.Jobs.Should().OnlyHaveUniqueItems().And.HaveCount(2);
    }

    private static async Task Eventually(Func<bool> condition)
    {
        DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("A condition never held.");
            await Task.Delay(10);
        }
    }

    // A card the test drives: grants at once, or when told.
    private sealed class ScriptedCard : ISpeechCard
    {
        private readonly object _gate = new();
        private readonly Queue<TaskCompletionSource<IAsyncDisposable>> _waiting = new();
        private readonly List<string> _jobs = [];

        public bool HoldGrants { get; init; }

        public bool Arbitrated => true;

        public int Ended { get; private set; }

        public IReadOnlyList<string> Jobs
        {
            get { lock (_gate) return [.. _jobs]; }
        }

        public async ValueTask<IAsyncDisposable> BeginAsync(string job, CancellationToken cancellationToken)
        {
            TaskCompletionSource<IAsyncDisposable> grant = new(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_gate)
            {
                _jobs.Add(job);
                if (HoldGrants) _waiting.Enqueue(grant);
                else grant.SetResult(new Lease(this));
            }

            return await grant.Task.WaitAsync(cancellationToken);
        }

        public void OnReleasing(Func<CancellationToken, Task> release)
        {
        }

        public async Task WaitingAsync(int count)
        {
            DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
            while (true)
            {
                lock (_gate)
                {
                    if (_jobs.Count >= count) return;
                }

                if (DateTime.UtcNow > deadline) throw new TimeoutException("The card was never asked.");
                await Task.Delay(10);
            }
        }

        public void GrantNext()
        {
            lock (_gate) _waiting.Dequeue().SetResult(new Lease(this));
        }

        private sealed class Lease(ScriptedCard card) : IAsyncDisposable
        {
            public ValueTask DisposeAsync()
            {
                lock (card._gate) card.Ended++;
                return ValueTask.CompletedTask;
            }
        }
    }
}
