using System.Collections.Concurrent;
using System.Net.Sockets;

using FluentAssertions;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using TheKrystalShip.Voice;
using TheKrystalShip.Voice.Engine;

using Xunit;

namespace Voice.Tests;

/// <summary>
/// Hearing through the real server and the real client, on a card something else arbitrates: a recogniser on the processor
/// takes no place on it and loads no voice, and one on the card takes its place as before.
/// </summary>
public sealed class HearingServerTests : IAsyncLifetime
{
    /// <summary>What a test that has gone wrong is ended by. No passing test waits for it.</summary>
    private static readonly TimeSpan Hung = TimeSpan.FromSeconds(30);

    private static readonly byte[] OneSecond = new byte[16000 * 2];

    private readonly string _directory = Directory.CreateTempSubdirectory("tks-voice-").FullName;
    private readonly Card _card = new();
    private readonly Voice _voice = new();
    private readonly List<IAsyncDisposable> _running = [];

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (IAsyncDisposable running in _running) await running.DisposeAsync();
        Directory.Delete(_directory, recursive: true);
    }

    private SpeechClient Start(ScriptedRecognition hearing)
    {
        string path = Path.Combine(_directory, "voice.sock");
        var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(path));
        listener.Listen(4);

        var stopping = new CancellationTokenSource();
        var options = new SpeechEngineOptions { SocketPath = path, IdleMinutes = 0 };
        Task serving = new SpeechServer(listener, options, NullSpeechHealth.Instance, NullLogger.Instance, hearing, _voice, _card)
            .RunAsync(stopping.Token);

        var client = new SpeechClient(path);
        _running.Add(new Stop(client, serving, stopping, listener));
        return client;
    }

    [Fact]
    public async Task ARecogniserOnTheProcessorTakesNoPlaceOnTheCard()
    {
        SpeechClient client = Start(new ScriptedRecognition(onCard: false));

        (await client.TranscribeAsync(OneSecond)).Outcome.Should().Be(SpeechProtocol.Outcome.Done);
        (await client.TranscribeJudgedAsync(OneSecond)).Outcome.Should().Be(SpeechProtocol.Outcome.Done);
        (await client.ScanAsync(OneSecond)).Outcome.Should().Be(SpeechProtocol.Outcome.Done);

        _card.Asked.Should().BeEmpty();
    }

    [Fact]
    public async Task HearingLoadsNoVoice()
    {
        SpeechClient client = Start(new ScriptedRecognition(onCard: false));

        await client.TranscribeAsync(OneSecond);
        await client.ScanAsync(OneSecond);

        _voice.Created.Should().Be(0);
    }

    [Fact]
    public async Task AScanWithNothingLoadedIsAnsweredWhenTheRecogniserIsOnTheProcessor()
    {
        var hearing = new ScriptedRecognition(onCard: false, says: "hey");
        SpeechClient client = Start(hearing);

        (SpeechProtocol.Outcome outcome, SpeechScan scan) = await client.ScanAsync(OneSecond);

        outcome.Should().Be(SpeechProtocol.Outcome.Done);
        scan.Text.Should().Be(" hey");
        hearing.Created.Should().Be(1);
    }

    [Fact]
    public async Task AReadIsNotHeldBehindSpeechWhenTheRecogniserIsOnTheProcessor()
    {
        SpeechClient client = Start(new ScriptedRecognition(onCard: false));

        // The voice is loaded and holds its turn, as Kokoro does while it makes a piece.
        (await client.SynthesizeAsync("Hello.")).Should().NotBeNull();
        using IDisposable speaking = await _voice.Turn!.EnterAsync(CancellationToken.None);

        (await client.TranscribeAsync(OneSecond).WaitAsync(Hung)).Outcome.Should().Be(SpeechProtocol.Outcome.Done);
    }

    [Fact]
    public async Task ARecogniserOnTheCardTakesItsPlace()
    {
        SpeechClient client = Start(new ScriptedRecognition(onCard: true));

        (await client.TranscribeAsync(OneSecond)).Outcome.Should().Be(SpeechProtocol.Outcome.Done);

        _card.Asked.Should().ContainSingle().Which.Should().StartWith("transcribe");
        _voice.Created.Should().Be(0);
    }

    [Fact]
    public async Task GivingTheCardBackWaitsForAReadOnTheProcessor()
    {
        var hearing = new ScriptedRecognition(onCard: false);
        SpeechClient client = Start(hearing);
        hearing.Hold();

        Task<(SpeechProtocol.Outcome Outcome, string Text)> reading = client.TranscribeAsync(OneSecond);
        await hearing.Reading.WaitAsync(Hung);
        Task released = _card.Release!(CancellationToken.None);

        hearing.Release();

        (await reading.WaitAsync(Hung)).Should().Be((SpeechProtocol.Outcome.Done, "heard"));
        await released.WaitAsync(Hung);
    }

    /// <summary>A shared card that grants everything and remembers what asked.</summary>
    private sealed class Card : ISpeechCard
    {
        private readonly ConcurrentQueue<string> _asked = new();

        public IReadOnlyCollection<string> Asked => _asked;

        public Func<CancellationToken, Task>? Release { get; private set; }

        public bool Arbitrated => true;

        public ValueTask<IAsyncDisposable> BeginAsync(string job, CancellationToken cancellationToken)
        {
            _asked.Enqueue(job);
            return SoleOccupant.Instance.BeginAsync(job, cancellationToken);
        }

        public void OnReleasing(Func<CancellationToken, Task> release) => Release = release;
    }

    /// <summary>A voice on the card that speaks at once and keeps the turn it was given, as Kokoro's does.</summary>
    private sealed class Voice : ISynthesiserFactory, ISynthesiser
    {
        private int _created;

        public int Created => Volatile.Read(ref _created);

        public ICardTurn? Turn { get; private set; }

        public bool UsesCard(SpeechEngineOptions options) => true;

        public IReadOnlyList<string> Voices => ["scripted"];

        public string? VoiceNamed(string? name) => "scripted";

        public ISynthesiser Create(SpeechEngineOptions options, string voice, ILogger logger) => this;

        public ISynthesiser Create(SpeechEngineOptions options, string voice, ILogger logger, ICardTurn turn)
        {
            Interlocked.Increment(ref _created);
            Turn = turn;
            return this;
        }

        public bool IsAvailable => true;

        public string Runtime => "gpu";

        public string Detail => "scripted";

        public SpeechLane Reported() => new() { Available = true };

        public Task<SpeechProtocol.Outcome> SayAsync(string text, string? voice, Action<byte[]> made, CancellationToken ct)
        {
            made([1, 2]);
            return Task.FromResult(SpeechProtocol.Outcome.Done);
        }

        public void Dispose()
        {
        }
    }

    private sealed class Stop(SpeechClient client, Task serving, CancellationTokenSource stopping, Socket listener) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await client.DisposeAsync();
            await stopping.CancelAsync();
            await serving.WaitAsync(Hung);
            listener.Dispose();
            stopping.Dispose();
        }
    }
}
