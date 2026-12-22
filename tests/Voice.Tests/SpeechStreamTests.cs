using System.Net.Sockets;

using FluentAssertions;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using TheKrystalShip.Voice;
using TheKrystalShip.Voice.Engine;

using Xunit;

namespace Voice.Tests;

/// <summary>
/// A sentence sent as it is made, through the real server and the real client over a socket of the test's
/// own. The synthesiser is scripted: each slice is made when the test says so.
/// </summary>
public sealed class SpeechStreamTests : IAsyncDisposable
{
    /// <summary>What a test that has gone wrong is ended by. No passing test waits for it.</summary>
    private static readonly TimeSpan Hung = TimeSpan.FromSeconds(30);

    private readonly string _directory = Directory.CreateTempSubdirectory("tks-voice-").FullName;
    private readonly CancellationTokenSource _stopping = new();
    private readonly Script _script = new();
    private readonly SpeechClient _client;
    private readonly Socket _listener;
    private readonly Task _serving;
    private readonly string _path;

    public SpeechStreamTests()
    {
        _path = Path.Combine(_directory, "voice.sock");
        _listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        _listener.Bind(new UnixDomainSocketEndPoint(_path));
        _listener.Listen(4);

        var options = new SpeechEngineOptions { SocketPath = _path, IdleMinutes = 0 };
        _serving = new SpeechServer(
            _listener, options, NullSpeechHealth.Instance, NullLogger.Instance, _script).RunAsync(_stopping.Token);
        _client = new SpeechClient(_path);
    }

    public async ValueTask DisposeAsync()
    {
        await _client.DisposeAsync();
        await _stopping.CancelAsync();
        await _serving.WaitAsync(Hung);
        _listener.Dispose();
        _stopping.Dispose();
        Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public async Task ASliceIsHeardBeforeTheNextIsMade()
    {
        var heard = new List<byte[]>();
        var first = new TaskCompletionSource();

        Task<SpeechProtocol.Outcome> saying = _client.SynthesizeStreamAsync("Two slices.", slice =>
        {
            heard.Add(slice);
            first.TrySetResult();
            return ValueTask.CompletedTask;
        });

        Sentence sentence = await _script.NextAsync();
        sentence.Make([1, 2]);
        await first.Task.WaitAsync(Hung);
        heard.Should().ContainSingle().Which.Should().Equal(1, 2);

        sentence.Make([3, 4]);
        sentence.End(SpeechProtocol.Outcome.Done);

        (await saying.WaitAsync(Hung)).Should().Be(SpeechProtocol.Outcome.Done);
        heard.SelectMany(slice => slice).Should().Equal(1, 2, 3, 4);
    }

    [Fact]
    public async Task TheWholeSentenceIsTheSlicesJoined()
    {
        Task<byte[]?> saying = _client.SynthesizeAsync("Two slices.");

        Sentence sentence = await _script.NextAsync();
        sentence.Make([1, 2]);
        sentence.Make([3, 4]);
        sentence.End(SpeechProtocol.Outcome.Done);

        (await saying.WaitAsync(Hung)).Should().Equal(1, 2, 3, 4);
    }

    [Fact]
    public async Task ASentenceThatFailsPartWayKeepsWhatWasHeardAndSaysSo()
    {
        var heard = new List<byte[]>();
        Task<SpeechProtocol.Outcome> saying = _client.SynthesizeStreamAsync("Cut short.", slice =>
        {
            heard.Add(slice);
            return ValueTask.CompletedTask;
        });

        Sentence sentence = await _script.NextAsync();
        sentence.Make([1, 2]);
        sentence.End(SpeechProtocol.Outcome.Failed);

        (await saying.WaitAsync(Hung)).Should().Be(SpeechProtocol.Outcome.Failed);
        heard.Should().ContainSingle();
    }

    [Fact]
    public async Task GivingUpStopsTheWorkAndLeavesTheConnectionUsable()
    {
        using var giveUp = new CancellationTokenSource();
        Task<SpeechProtocol.Outcome> saying = _client.SynthesizeStreamAsync("Talked over.", async _ =>
        {
            await giveUp.CancelAsync();
        }, ct: giveUp.Token);

        Sentence abandoned = await _script.NextAsync();
        abandoned.Make([1, 2]);

        (await saying.WaitAsync(Hung)).Should().Be(SpeechProtocol.Outcome.Failed);
        await abandoned.Stopped.WaitAsync(Hung);

        await SaysAsync("The next one.", [5, 6]);
    }

    [Fact]
    public async Task AListenerThatThrowsStopsTheWork()
    {
        Task<SpeechProtocol.Outcome> saying = _client.SynthesizeStreamAsync(
            "No speaker.", _ => throw new InvalidOperationException("no speaker"));

        Sentence sentence = await _script.NextAsync();
        sentence.Make([1, 2]);

        await saying.Invoking(s => s.WaitAsync(Hung)).Should().ThrowAsync<InvalidOperationException>();
        await sentence.Stopped.WaitAsync(Hung);
    }

    [Fact]
    public async Task ASlowListenerHoldsUpNobodyElse()
    {
        var release = new TaskCompletionSource();
        Task<SpeechProtocol.Outcome> slow = _client.SynthesizeStreamAsync(
            "Slowly.", _ => new ValueTask(release.Task));

        Sentence sentence = await _script.NextAsync();
        sentence.Make([1, 2]);
        sentence.Make([3, 4]);
        sentence.End(SpeechProtocol.Outcome.Done);

        await SaysAsync("Meanwhile.", [5, 6]);
        slow.IsCompleted.Should().BeFalse();

        release.SetResult();
        (await slow.WaitAsync(Hung)).Should().Be(SpeechProtocol.Outcome.Done);
    }

    [Fact]
    public async Task ASurfaceThatNeverReadsHoldsUpNobodyElse()
    {
        // A connection whose owner asks and then reads nothing, given more than a socket buffers.
        using var stuck = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        await stuck.ConnectAsync(new UnixDomainSocketEndPoint(_path));
        await using var stream = new NetworkStream(stuck);
        await SpeechProtocol.WriteAsync(stream, SpeechProtocol.Kind.SynthesizeStream,
            SpeechProtocol.SynthesizeStream(1, "", "Never read."));

        Sentence sentence = await _script.NextAsync();
        for (int i = 0; i < 8; i++) sentence.Make(new byte[1024 * 1024]);
        sentence.End(SpeechProtocol.Outcome.Done);
        await sentence.Left.WaitAsync(Hung);

        await SaysAsync("Meanwhile.", [5, 6]);
    }

    [Fact]
    public async Task TheStatusSaysTheVoiceStreams() =>
        (await _client.StatusAsync())!.Speaking.Streams.Should().BeTrue();

    [Fact]
    public void AStatusThatDoesNotMentionStreamingDoesNotStream() =>
        SpeechStatus.Parse("speaking.available=true").Speaking.Streams.Should().BeFalse();

    [Fact]
    public void ASliceSurvivesTheRoundTrip()
    {
        SpeechProtocol.ReadSynthesizedChunk(SpeechProtocol.SynthesizedChunk(7, 3, [1, 2, 3]))
            .Should().BeEquivalentTo((7u, 3, false, SpeechProtocol.Outcome.Done, new byte[] { 1, 2, 3 }));
        SpeechProtocol.ReadSynthesizedChunk(SpeechProtocol.SynthesizedEnd(7, 4, SpeechProtocol.Outcome.Failed))
            .Should().BeEquivalentTo((7u, 4, true, SpeechProtocol.Outcome.Failed, Array.Empty<byte>()));
    }

    [Fact]
    public void AnAbandonedPassIsNeitherAFailureNorTimed()
    {
        var tally = new LaneTally();
        tally.Started();
        tally.Abandoned();
        tally.Started();
        tally.Finished(SpeechProtocol.Outcome.Done, 500, 2, 40, firstAudioMilliseconds: 60);

        SpeechLane lane = tally.Reported(true, "", "", 0, "cpu");

        lane.Busy.Should().BeFalse();
        (lane.Done, lane.Failed, lane.Abandoned).Should().Be((1, 0, 1));
        (lane.MeanMilliseconds, lane.MeanFirstAudioMilliseconds).Should().Be((500, 60));
    }

    private async Task SaysAsync(string text, byte[] audio)
    {
        var heard = new List<byte>();
        Task<SpeechProtocol.Outcome> saying = _client.SynthesizeStreamAsync(text, slice =>
        {
            heard.AddRange(slice);
            return ValueTask.CompletedTask;
        });

        Sentence sentence = await _script.NextAsync();
        sentence.Make(audio);
        sentence.End(SpeechProtocol.Outcome.Done);

        (await saying.WaitAsync(Hung)).Should().Be(SpeechProtocol.Outcome.Done);
        heard.Should().Equal(audio);
    }

    /// <summary>One sentence the server asked for, made at the test's word.</summary>
    private sealed class Sentence(Action<byte[]> made, CancellationToken ct)
    {
        private readonly TaskCompletionSource<SpeechProtocol.Outcome> _end =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _left = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Stopped => _stopped.Task;

        public Task Left => _left.Task;

        public void Make(byte[] slice) => made(slice);

        public void End(SpeechProtocol.Outcome outcome) => _end.SetResult(outcome);

        public async Task<SpeechProtocol.Outcome> RunAsync()
        {
            try
            {
                return await _end.Task.WaitAsync(ct);
            }
            catch (OperationCanceledException)
            {
                _stopped.SetResult();
                return SpeechProtocol.Outcome.Failed;
            }
            finally
            {
                _left.SetResult();
            }
        }
    }

    /// <summary>A synthesiser that says one sentence at a time, as the real one does.</summary>
    private sealed class Script : ISynthesiserFactory, ISynthesiser
    {
        private readonly System.Threading.Channels.Channel<Sentence> _asked =
            System.Threading.Channels.Channel.CreateUnbounded<Sentence>();
        private readonly SemaphoreSlim _one = new(1, 1);

        public bool IsAvailable => true;

        public string Runtime => "cpu";

        public string Detail => "scripted";

        public async Task<Sentence> NextAsync() => await _asked.Reader.ReadAsync().AsTask().WaitAsync(Hung);

        public ISynthesiser Create(SpeechEngineOptions options, string voice, ILogger logger) => this;

        public SpeechLane Reported() => new() { Available = true };

        public async Task<SpeechProtocol.Outcome> SayAsync(
            string text, string? voice, Action<byte[]> made, CancellationToken ct)
        {
            await _one.WaitAsync(ct);
            try
            {
                var sentence = new Sentence(made, ct);
                _asked.Writer.TryWrite(sentence);
                return await sentence.RunAsync();
            }
            finally
            {
                _one.Release();
            }
        }

        public void Dispose() => _one.Dispose();
    }
}
