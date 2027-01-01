using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Sockets;
using System.Threading.Channels;

using Microsoft.Extensions.Logging;

namespace TheKrystalShip.Voice.Engine;

/// <summary>
/// Serves speech to every surface on this host.
/// </summary>
/// <remarks>
/// <para>
/// <b>The models load on demand, not at startup.</b> Starting costs nothing, so systemd can activate
/// this daemon for a question as small as "which voices are there" without a gigabyte being read off
/// the disk. What loads them is a surface saying it is about to need them — <see
/// cref="SpeechProtocol.Kind.Wake"/>, sent when a bot joins a voice channel — or the first thing
/// actually asked.
/// </para>
/// <para>
/// <b>Many surfaces, one set of models.</b> Recognition and synthesis each run one at a time and each
/// has its own lock, so a long answer being spoken never delays a sentence being read. What it does
/// delay is the <em>next</em> answer, and that is the queue this daemon deliberately is: one card,
/// one voice, everyone in line.
/// </para>
/// <para>
/// <b>Idling out is not a failure.</b> A daemon that exits has given the host back 1.6GB and a
/// gigabyte of video memory, and systemd still holds the socket — the next request brings it back.
/// </para>
/// <para>
/// <b>The card may be shared.</b> When an <see cref="ISpeechCard"/> arbitrates it, each recognition,
/// synthesis and wake that uses the card waits for its place before it loads or uses its model, and a scan,
/// which never waits, is turned away while a recogniser on the card is not loaded. When the card is asked
/// back the daemon finishes what is running, answers what had not started as busy, frees the models and
/// exits. A recogniser or a synthesiser that runs on the processor (<see cref="IRecogniserFactory.UsesCard"/>,
/// <see cref="ISynthesiserFactory.UsesCard"/>) is outside all of it but the last: it loads on its own, waits
/// for no place, and what it is doing is finished before the daemon exits.
/// </para>
/// <para>
/// <b>Hearing and the voice load apart.</b> A request loads what it uses and nothing else, so a recogniser on
/// the processor never brings a synthesiser onto the card without a place.
/// </para>
/// </remarks>
public sealed class SpeechServer(
    Socket listener,
    SpeechEngineOptions options,
    ISpeechHealth lifecycle,
    ILogger logger,
    IRecogniserFactory hearing,
    ISynthesiserFactory? synthesis = null,
    ISpeechCard? card = null)
{
    private readonly SemaphoreSlim _loading = new(1, 1);
    private readonly SemaphoreSlim _loadingVoice = new(1, 1);

    /// <summary>Whether speaking takes the card. A voice on the processor is loaded and used without it.</summary>
    private readonly bool _speaksOnCard = synthesis?.UsesCard(options) == true;

    /// <summary>Whether hearing takes the card. A recogniser on the processor is loaded and used without it.</summary>
    private readonly bool _hearsOnCard = hearing.UsesCard;

    /// <summary>The one pass at a time of the recogniser, reads before scans.</summary>
    private readonly RecognitionGate _hearingGate = new();

    /// <summary>The synthesiser's turns when it does not share the card with the recogniser.</summary>
    private readonly RecognitionGate _ownVoiceGate = new();
    private readonly CardGate _card = new(card ?? SoleOccupant.Instance);
    private CancellationTokenSource? _exit;
    private int _loadRequested;

    /// <summary>
    /// Says what this host can and cannot do, once the models have had their chance to load.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Degradation only — no start and no stop.</b> This daemon is socket activated and gives its
    /// memory back by exiting, so being inactive is its resting state rather than a transition. It is
    /// also why nothing can health-poll it: connecting to the socket is what starts it, and a probe
    /// would load 1.6GB of models to ask whether it is well.
    /// </para>
    /// <para>
    /// Reported after loading rather than at startup, because until then there is nothing to report:
    /// the models are loaded on the first request, which is the whole point of a leaf that exits when
    /// nobody is speaking.
    /// </para>
    /// <para>
    /// The processor fallback is a real degradation and not an implementation detail. These models are
    /// the reason this leaf exists on a machine with a GPU, and a host quietly recognising speech on
    /// the CPU is slower in a way that every surface waiting on it feels. A model made for the processor has
    /// no accelerator to have missed, and names none.
    /// </para>
    /// </remarks>
    private void Report(
        string component, string? accelerator, bool available, string runtime, string detail, string cost)
    {
        if (!available)
        {
            lifecycle.MarkDegraded(component, $"{detail} — {cost}");
            return;
        }

        lifecycle.MarkRecovered(component);
        if (accelerator is null) return;

        // A model that loaded on the processor is working and slow, which is a different fact from one that
        // did not load — so it is a finding on its own component rather than on this one.
        if (runtime.Equals("cpu", StringComparison.OrdinalIgnoreCase))
            lifecycle.MarkDegraded(accelerator, $"running on the processor: {detail}");
        else
            lifecycle.MarkRecovered(accelerator);
    }

    /// <summary>
    /// The surfaces connected right now, by the name of the process on the other end.
    /// </summary>
    /// <remarks>
    /// Not per-client state in the sense this daemon refuses to hold: nothing here is consulted to
    /// answer a request, and a surface that reconnects is answered exactly as one that never left.
    /// It is the connection list the kernel already has, kept in a form that can be reported.
    /// </remarks>
    private readonly ConcurrentDictionary<long, string> _surfaces = new();

    /// <summary>The requests of every surface that have not been answered yet.</summary>
    private readonly ConcurrentDictionary<Task, bool> _unanswered = new();

    /// <summary>How long a daemon giving the card back waits for finished answers to be read.</summary>
    private static readonly TimeSpan LastWords = TimeSpan.FromSeconds(2);

    private readonly DateTimeOffset _startedAt = DateTimeOffset.UtcNow;

    private long _nextSurface;
    private RecognitionLane? _ears;
    private TurnVerdict? _turn;
    private ISynthesiser? _mouth;
    private string _voice = options.Voice;
    private DateTimeOffset _lastAsked = DateTimeOffset.UtcNow;
    private DateTimeOffset? _loadedAt;
    private int _loadMilliseconds;

    /// <summary>
    /// The turns the synthesiser takes for each pass. Two users of the card share one, because the card runs one pass at a
    /// time; a synthesiser beside a recogniser on the processor has its own, so a read never waits behind a piece of speech.
    /// </summary>
    private RecognitionGate VoiceGate => _hearsOnCard && _speaksOnCard ? _hearingGate : _ownVoiceGate;

    /// <summary>Accepts surfaces until the host stops this, or until nobody has asked for long enough.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        using var idle = new CancellationTokenSource();
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(ct, idle.Token);
        _exit = idle;
        card?.OnReleasing(_ => ReleaseCardAsync());

        Task watching = IdleAsync(idle, stopping.Token);

        // Ahead of anyone asking, when the host wants it. A load and the card's one-off pipeline
        // compile are several seconds, and paying them here costs a slower startup rather than a
        // room waiting on the first thing somebody says.
        if (options.LoadAtStartup)
        {
            await LoadedAsync(stopping.Token);
            await WarmAsync(stopping.Token);
        }

        logger.LogInformation(
            "Speech: serving on {Socket} — models load on demand, {Idle}",
            options.SocketPath,
            options.IdleMinutes > 0
                ? $"unloading after {options.IdleMinutes} idle minutes"
                : "staying loaded once they are");

        try
        {
            while (!stopping.IsCancellationRequested)
            {
                Socket surface = await listener.AcceptAsync(stopping.Token);
                _ = ServeAsync(surface, stopping.Token);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Speech: stopped accepting connections");
        }

        await watching;

        _ears?.Dispose();
        _turn?.Dispose();
        _mouth?.Dispose();
        _hearingGate.Dispose();
        _ownVoiceGate.Dispose();
    }

    /// <summary>Reads one surface's requests until it goes away.</summary>
    /// <remarks>
    /// A connection ending is the ordinary case — a bot restarting, a deploy, this daemon idling out
    /// from under it — and costs nothing here: everything a surface needs travels with each request,
    /// so there is no session to lose.
    /// </remarks>
    private async Task ServeAsync(Socket surface, CancellationToken ct)
    {
        await using var stream = new NetworkStream(surface, ownsSocket: true);
        var writing = new SemaphoreSlim(1, 1);

        // A request waiting for the card is withdrawn when its surface goes away, so a surface that gave
        // up never has its request run later for nobody.
        using var connection = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var answering = new List<Task>();
        var streams = new ConcurrentDictionary<uint, CancellationTokenSource>();

        long attached = Interlocked.Increment(ref _nextSurface);
        _surfaces[attached] = Attached(surface);

        try
        {
            while (true)
            {
                (SpeechProtocol.Kind Kind, byte[] Payload)? frame =
                    await SpeechProtocol.ReadAsync(stream, ct);

                if (frame is null) break;

                (SpeechProtocol.Kind kind, byte[] payload) = frame.Value;
                CancellationToken wanted = connection.Token;

                // Both handled on the read loop, in the order they arrived: a stream is stoppable from the
                // moment it is asked for, so a stop on its heels finds it whether or not it has started.
                if (kind == SpeechProtocol.Kind.Abandon)
                {
                    // Whoever takes it out of the table is the one to dispose of it.
                    if (streams.TryRemove(SpeechProtocol.IdOf(payload), out CancellationTokenSource? abandoned))
                    {
                        await abandoned.CancelAsync();
                        abandoned.Dispose();
                    }

                    continue;
                }

                if (kind == SpeechProtocol.Kind.SynthesizeStream)
                {
                    var stoppable = CancellationTokenSource.CreateLinkedTokenSource(connection.Token);
                    streams[SpeechProtocol.IdOf(payload)] = stoppable;
                    wanted = stoppable.Token;
                }

                // Off the read loop: recognition and synthesis are both blocking work of hundreds of
                // milliseconds, and answering here would stop this surface being heard until it
                // finished. Two surfaces asking at once are two of these.
                Task answer = Task.Run(async () =>
                {
                    await AnswerAsync(stream, writing, kind, payload, wanted, connection.Token);

                    if (kind == SpeechProtocol.Kind.SynthesizeStream
                        && streams.TryRemove(SpeechProtocol.IdOf(payload), out CancellationTokenSource? finished))
                        finished.Dispose();
                }, ct);

                _unanswered[answer] = true;
                _ = answer.ContinueWith(done => _unanswered.TryRemove(done, out _), TaskScheduler.Default);

                lock (answering)
                {
                    answering.RemoveAll(t => t.IsCompleted);
                    answering.Add(answer);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Speech: a surface's connection failed");
        }
        finally
        {
            _surfaces.TryRemove(attached, out _);

            await connection.CancelAsync();
            Task[] outstanding;
            lock (answering) outstanding = [.. answering];
            await Task.WhenAll(outstanding.Select(t => t.ContinueWith(_ => { }, TaskScheduler.Default)));

            writing.Dispose();
        }
    }

    /// <summary>
    /// The name of the process on the other end of a connection.
    /// </summary>
    /// <remarks>
    /// From the credentials the kernel attaches to the socket, so it is what is really there rather
    /// than what said it was — nothing on this wire identifies itself and nothing should have to.
    /// A process that has already gone, or a kernel that will not say, both come back as
    /// <c>a surface</c>: naming it something more specific would be inventing the answer.
    /// </remarks>
    private static string Attached(Socket surface)
    {
        // SOL_SOCKET and SO_PEERCRED as the kernel numbers them. Read raw rather than through a named
        // socket option: the framework's table has no name for this one, and asking by name comes back
        // as a zeroed buffer that reads like a process with no pid.
        const int SolSocket = 1;
        const int SoPeerCred = 17;
        const string Unknown = "a surface";

        try
        {
            // struct ucred — pid, uid, gid, four bytes each.
            Span<byte> credentials = stackalloc byte[12];
            if (surface.GetRawSocketOption(SolSocket, SoPeerCred, credentials) < 4) return Unknown;

            int pid = BitConverter.ToInt32(credentials[..4]);
            if (pid <= 0) return Unknown;

            string comm = File.ReadAllText($"/proc/{pid}/comm").Trim();
            return comm.Length == 0 ? Unknown : comm;
        }
        catch (Exception)
        {
            return Unknown;
        }
    }

    /// <summary>Answers one request.</summary>
    /// <param name="stream">The connection it came in on.</param>
    /// <param name="writing">Held while a message is written to it.</param>
    /// <param name="kind">What was asked.</param>
    /// <param name="payload">The request.</param>
    /// <param name="ct">Whether the answer is still wanted.</param>
    /// <param name="connected">Whether the connection is still there, which outlives any one stream on it.</param>
    private async Task AnswerAsync(
        Stream stream, SemaphoreSlim writing, SpeechProtocol.Kind kind, byte[] payload, CancellationToken ct,
        CancellationToken connected)
    {
        try
        {
            // Everything except a status report counts as somebody using this daemon and pushes the
            // idle deadline out. A status report deliberately does not: a panel watching this would
            // otherwise hold the models resident for as long as anybody had the page open, which is
            // precisely the 1.6GB the idle-exit exists to give back.
            if (kind != SpeechProtocol.Kind.Status) _lastAsked = DateTimeOffset.UtcNow;

            switch (kind)
            {
                case SpeechProtocol.Kind.Wake:
                {
                    uint id = SpeechProtocol.IdOf(payload);
                    bool heard = await HearingAsync("wake", _ => Task.CompletedTask, ct);
                    bool woke = await SpeakingAsync("wake", _ => Task.CompletedTask, ct) && heard;

                    await SendAsync(stream, writing, SpeechProtocol.Kind.Ready,
                        woke
                            ? SpeechProtocol.Ready(id, _ears?.IsAvailable == true, _mouth?.IsAvailable == true, Describe())
                            : SpeechProtocol.Ready(id, false, false, "the card is not available to speech right now"),
                        ct);
                    break;
                }

                case SpeechProtocol.Kind.WakeToSpeak:
                {
                    uint id = SpeechProtocol.IdOf(payload);
                    bool woke = await SpeakingAsync("wake", _ => Task.CompletedTask, ct);

                    await SendAsync(stream, writing, SpeechProtocol.Kind.Ready,
                        SpeechProtocol.Ready(id, _ears?.IsAvailable == true, woke && _mouth?.IsAvailable == true,
                            woke ? Describe() : "the card is not available to speech right now"), ct);
                    break;
                }

                case SpeechProtocol.Kind.Transcribe:
                {
                    (uint id, bool ifIdle, string vocabulary, byte[] audio) =
                        SpeechProtocol.ReadTranscribe(payload);

                    (SpeechProtocol.Outcome outcome, string text) = (SpeechProtocol.Outcome.Busy, string.Empty);

                    await HearingAsync("transcribe", async token =>
                    {
                        (outcome, text) = _ears is null
                            ? (SpeechProtocol.Outcome.Unavailable, string.Empty)
                            : await _ears.ReadAsync(audio, vocabulary, ifIdle, token);
                    }, ct);

                    await SendAsync(stream, writing, SpeechProtocol.Kind.Transcribed,
                        SpeechProtocol.Transcribed(id, outcome, text), ct);
                    break;
                }

                case SpeechProtocol.Kind.Judge:
                {
                    (uint id, bool ifIdle, string vocabulary, byte[] audio) =
                        SpeechProtocol.ReadTranscribe(payload);

                    (SpeechProtocol.Outcome outcome, string text) = (SpeechProtocol.Outcome.Busy, string.Empty);
                    double? endOfTurn = null;

                    await HearingAsync("transcribe", async token =>
                    {
                        if (_ears is null)
                        {
                            outcome = SpeechProtocol.Outcome.Unavailable;
                            return;
                        }

                        // The verdict is worked out on the processor while the recogniser reads the same
                        // audio, so asking for it adds little or none of its own time to the answer.
                        TurnVerdict? turn = _turn;
                        Task<double?> verdict = turn is { IsAvailable: true }
                            ? Task.Run(() => turn.Judge(audio), token)
                            : Task.FromResult<double?>(null);

                        (outcome, text) = await _ears.ReadAsync(audio, vocabulary, ifIdle, token);

                        double? probability = await verdict;
                        if (outcome == SpeechProtocol.Outcome.Done) endOfTurn = probability;
                    }, ct);

                    await SendAsync(stream, writing, SpeechProtocol.Kind.Judged,
                        SpeechProtocol.Judged(id, outcome, endOfTurn, text), ct);
                    break;
                }

                case SpeechProtocol.Kind.Scan:
                {
                    (uint id, byte[] audio) = SpeechProtocol.ReadScan(payload);

                    (SpeechProtocol.Outcome outcome, SpeechScan scan) = (SpeechProtocol.Outcome.Busy, SpeechScan.Empty);

                    // A scan never waits. On a shared card, with the recogniser on it and not loaded, it is
                    // turned away and the recogniser is asked for in the background, so the scans that follow
                    // find it. A recogniser on the processor is loaded for it at once.
                    if (_hearsOnCard && _ears is null && _card.Arbitrated)
                    {
                        RequestLoad();
                    }
                    else if (_card.TryEnter())
                    {
                        try
                        {
                            await HearingLoadedAsync(ct);

                            (outcome, scan) = _ears is null
                                ? (SpeechProtocol.Outcome.Unavailable, SpeechScan.Empty)
                                : await _ears.ScanAsync(audio, ct);
                        }
                        finally
                        {
                            _card.Exit();
                        }
                    }

                    await SendAsync(stream, writing, SpeechProtocol.Kind.Scanned,
                        SpeechProtocol.Scanned(id, outcome, scan), ct);
                    break;
                }

                case SpeechProtocol.Kind.Synthesize:
                {
                    (uint id, string named, string text) = SpeechProtocol.ReadSynthesize(payload);
                    await SaidAsync(stream, writing, id, SpeechProtocol.Format.Pcm, named, text, ct);
                    break;
                }

                case SpeechProtocol.Kind.SynthesizeAs:
                {
                    (uint id, SpeechProtocol.Format format, string named, string text) =
                        SpeechProtocol.ReadSynthesizeAs(payload);

                    await SaidAsync(stream, writing, id, format, named, text, ct);
                    break;
                }

                case SpeechProtocol.Kind.SynthesizeStream:
                {
                    (uint id, string named, string text) = SpeechProtocol.ReadSynthesize(payload);
                    await StreamedAsync(stream, writing, id, named, text, ct, connected);
                    break;
                }

                case SpeechProtocol.Kind.Voices:
                {
                    // Answered from the directory, so a surface drawing a voice picker never loads a
                    // model to fill it in.
                    uint id = SpeechProtocol.IdOf(payload);

                    await SendAsync(stream, writing, SpeechProtocol.Kind.VoiceList,
                        SpeechProtocol.VoiceList(
                            id, SpeechProtocol.Outcome.Done, _voice, Voices), ct);
                    break;
                }

                case SpeechProtocol.Kind.Status:
                {
                    // Answered from what is already in hand — no model is loaded to report on one, so
                    // asking a resting daemon how it is leaves it resting.
                    uint id = SpeechProtocol.IdOf(payload);

                    await SendAsync(stream, writing, SpeechProtocol.Kind.Reported,
                        SpeechProtocol.Reported(id, Reported().ToText()), ct);
                    break;
                }

                case SpeechProtocol.Kind.SpeakAs:
                {
                    (uint id, string wanted) = SpeechProtocol.ReadSpeakAs(payload);
                    SpeechProtocol.Outcome outcome = SpeakAs(wanted);

                    await SendAsync(stream, writing, SpeechProtocol.Kind.VoiceList,
                        SpeechProtocol.VoiceList(id, outcome, _voice, Voices), ct);
                    break;
                }

                default:
                    // A message this daemon does not know is a surface built against a newer contract.
                    // Dropping the request beats ending the connection it arrived on.
                    logger.LogWarning("Speech: ignored a {Kind} message", kind);
                    break;
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            // The request is lost and the caller's own timeout reports it. Ending a connection over one
            // bad frame would take a whole voice session with it.
            logger.LogWarning(ex, "Speech: could not answer a {Kind} request", kind);
        }
    }

    /// <summary>
    /// Synthesises one request and answers it, whichever message asked.
    /// </summary>
    /// <remarks>
    /// The format is applied on the way out, so the two messages differ in their wrapper and in
    /// nothing else — one synthesis, one queue, one answer shape.
    /// </remarks>
    private async Task SaidAsync(
        Stream stream, SemaphoreSlim writing, uint id, SpeechProtocol.Format format,
        string named, string text, CancellationToken ct)
    {
        (SpeechProtocol.Outcome outcome, byte[] audio) = (SpeechProtocol.Outcome.Busy, []);

        await SpeakingAsync("synthesize", async token =>
        {
            (outcome, audio) = _mouth is null
                ? (SpeechProtocol.Outcome.Unavailable, [])
                : await _mouth.SayAsync(text, VoiceFor(named), token);
        }, ct);

        if (outcome == SpeechProtocol.Outcome.Done && format == SpeechProtocol.Format.Wav)
            audio = Wave.Mono16(audio);

        await SendAsync(stream, writing, SpeechProtocol.Kind.Synthesized,
            SpeechProtocol.Synthesized(id, outcome, audio), ct);
    }

    /// <summary>
    /// Synthesises one request and sends the audio as it is made.
    /// </summary>
    /// <remarks>
    /// <b>Making the audio never waits for it to be read.</b> The slices are handed to a queue this drains
    /// onto the connection, so a surface slow to read keeps its own sentence waiting and holds neither the
    /// card nor the voice while it does. The place on the card is given up when the last slice is made, not
    /// when it is sent. A request that was abandoned is not answered.
    /// <para>
    /// Messages are written under <paramref name="connected"/>: one stopped part-way through by an abandoned
    /// sentence would desynchronise a connection that has everything else to carry.
    /// </para>
    /// </remarks>
    private async Task StreamedAsync(
        Stream stream, SemaphoreSlim writing, uint id, string named, string text, CancellationToken ct,
        CancellationToken connected)
    {
        Channel<byte[]> made = Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions { SingleReader = true });

        Task<SpeechProtocol.Outcome> speaking = SpeakAsync();

        try
        {
            int sequence = 0;
            await foreach (byte[] slice in made.Reader.ReadAllAsync(ct))
            {
                ct.ThrowIfCancellationRequested();
                await SendAsync(stream, writing, SpeechProtocol.Kind.SynthesizedChunk,
                    SpeechProtocol.SynthesizedChunk(id, sequence++, slice), connected);
            }

            SpeechProtocol.Outcome outcome = await speaking;
            ct.ThrowIfCancellationRequested();

            await SendAsync(stream, writing, SpeechProtocol.Kind.SynthesizedChunk,
                SpeechProtocol.SynthesizedEnd(id, sequence, outcome), connected);
        }
        finally
        {
            // The answer is not over while the model is still working on it, whatever happened out here.
            await ((Task)speaking).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        async Task<SpeechProtocol.Outcome> SpeakAsync()
        {
            SpeechProtocol.Outcome said = SpeechProtocol.Outcome.Busy;
            try
            {
                await SpeakingAsync("synthesize", async token =>
                {
                    said = _mouth is null
                        ? SpeechProtocol.Outcome.Unavailable
                        : await _mouth.SayAsync(
                            text, VoiceFor(named), slice => made.Writer.TryWrite(slice), token);
                }, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Speech: could not say a sentence");
                said = SpeechProtocol.Outcome.Failed;
            }
            finally
            {
                made.Writer.TryComplete();
            }

            return said;
        }
    }

    /// <summary>
    /// Runs <paramref name="work"/> with the voice loaded, in its place on the card when the voice runs there.
    /// False when it was turned away because the card was asked back.
    /// </summary>
    private async Task<bool> SpeakingAsync(string kind, Func<CancellationToken, Task> work, CancellationToken ct)
    {
        if (_speaksOnCard)
        {
            return await _card.RunAsync(kind, async token =>
            {
                await VoiceLoadedAsync(token);
                await work(token);
            }, ct);
        }

        // Counted as running, so a daemon giving the card back finishes this sentence first, and without a
        // ticket, because it needs nothing the broker hands out.
        if (!_card.TryEnter()) return false;
        try
        {
            await VoiceLoadedAsync(ct);
            await work(ct);
            return true;
        }
        finally
        {
            _card.Exit();
        }
    }

    /// <summary>
    /// Runs <paramref name="work"/> with hearing loaded, in its place on the card when the recogniser runs there.
    /// False when it was turned away because the card was asked back.
    /// </summary>
    private async Task<bool> HearingAsync(string kind, Func<CancellationToken, Task> work, CancellationToken ct)
    {
        if (_hearsOnCard)
        {
            return await _card.RunAsync(kind, async token =>
            {
                await HearingLoadedAsync(token);
                await work(token);
            }, ct);
        }

        // Counted as running, so a daemon giving the card back finishes this read first, and without a ticket, because it
        // needs nothing the broker hands out.
        if (!_card.TryEnter()) return false;
        try
        {
            await HearingLoadedAsync(ct);
            await work(ct);
            return true;
        }
        finally
        {
            _card.Exit();
        }
    }

    /// <summary>Loads the voice, once. A host that registered no synthesiser has none to load.</summary>
    private async Task VoiceLoadedAsync(CancellationToken ct)
    {
        if (synthesis is null || _mouth is not null) return;

        await _loadingVoice.WaitAsync(ct);
        try
        {
            if (_mouth is not null) return;

            ISynthesiser mouth = synthesis.Create(options, _voice, logger, VoiceGate);
            _mouth = mouth;

            // A host configured never to speak reports nothing about speaking: reporting it impaired would be
            // reporting a fault against a host that is doing exactly what it was asked to do.
            Report(SpeechComponents.Speaking, _speaksOnCard ? SpeechComponents.SpeakingAccelerator : null,
                mouth.IsAvailable, mouth.Runtime, mouth.Detail, "every answer stays in text");
        }
        finally
        {
            _loadingVoice.Release();
        }
    }

    /// <summary>The voices this host can speak in, best first.</summary>
    private IReadOnlyList<string> Voices => synthesis?.Voices ?? [];

    /// <summary>
    /// The voice a request is said in. An empty name is a surface asking for this host's voice, which is what
    /// they all should do: the point of the setting is that they agree without coordinating.
    /// </summary>
    private string VoiceFor(string named) => string.IsNullOrWhiteSpace(named) ? _voice : named;

    /// <summary>
    /// Changes the voice this host speaks in, for every surface, until this daemon restarts.
    /// </summary>
    /// <remarks>
    /// Deliberately not written back to the settings file: the durable value is the leaf's own
    /// configuration, and a daemon writing its own config is a second source of truth that wins
    /// silently. This is for hearing a voice before choosing it.
    /// </remarks>
    private SpeechProtocol.Outcome SpeakAs(string wanted)
    {
        if (synthesis?.VoiceNamed(wanted) is not { } named)
        {
            logger.LogWarning(
                "Speech: asked to speak as '{Voice}', which this host does not have. Installed: {Installed}",
                wanted, string.Join(", ", Voices));

            return SpeechProtocol.Outcome.Unavailable;
        }

        if (!named.Equals(_voice, StringComparison.OrdinalIgnoreCase))
        {
            _voice = named;
            logger.LogInformation("Speech: now speaking as {Voice}", named);
        }

        return SpeechProtocol.Outcome.Done;
    }

    /// <summary>
    /// Puts one request through the recogniser so the first real one does not have to be the first.
    /// </summary>
    /// <remarks>
    /// <b>Loading a model is not the same as being ready to use it.</b> A GPU backend compiles its
    /// compute pipelines the first time a graph actually runs, not when the weights are read, and on
    /// a modest card that is several seconds — measured on a Quadro P2000, a first recognition takes
    /// about three seconds against a quarter of a second for every one after it. Silence is enough to
    /// compile them, and costs nothing to make up.
    /// </remarks>
    private async Task WarmAsync(CancellationToken ct)
    {
        if (_ears is not { IsAvailable: true }) return;

        try
        {
            // Noise rather than silence, because the two warm different halves. Digital silence
            // compiles the encoder and then decodes nothing, so the decoder's pipelines are still
            // cold and the first real utterance pays for them — measured at 2.8 s against a quarter
            // of a second once something has actually been decoded. Noise makes whisper produce
            // tokens, which is the part that was missing.
            var timer = Stopwatch.StartNew();
            byte[] noise = new byte[16000 * 2 * 2];
            var random = new Random(0);
            for (int i = 0; i + 1 < noise.Length; i += 2)
            {
                short sample = (short)random.Next(-1200, 1200);
                noise[i] = (byte)(sample & 0xFF);
                noise[i + 1] = (byte)((sample >> 8) & 0xFF);
            }

            await _ears.ReadAsync(noise, string.Empty, false, ct);

            // The scan processor encodes a different window, which is a different graph with pipelines
            // of its own; warming the reader leaves it cold. Nothing else is using the card yet, so a
            // scan, which never waits, gets it.
            if (_ears.CanScan) await _ears.ScanAsync(noise, ct);
            timer.Stop();

            logger.LogInformation(
                "Speech: warm — first recognition through in {Elapsed}ms", timer.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            // A warm-up that fails is not a reason to refuse to serve: the models loaded, and the
            // cost this avoids is latency rather than correctness.
            logger.LogWarning(ex, "Speech: could not warm the recogniser");
        }
    }

    /// <summary>
    /// Asks, once at a time, for the recogniser to be put on the card, for a scan that cannot wait for it.
    /// </summary>
    private void RequestLoad()
    {
        if (Interlocked.CompareExchange(ref _loadRequested, 1, 0) != 0) return;

        _ = Task.Run(async () =>
        {
            try
            {
                await _card.RunAsync("load", HearingLoadedAsync, _exit?.Token ?? CancellationToken.None);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Speech: could not put the models on the card");
            }
            finally
            {
                Volatile.Write(ref _loadRequested, 0);
            }
        });
    }

    /// <summary>
    /// The card has been asked back: finish what is running, turn away what has not started, free the
    /// models and stop serving, which ends the process and returns the memory.
    /// </summary>
    private async Task ReleaseCardAsync()
    {
        logger.LogInformation("Speech: the card is wanted elsewhere — finishing what is running, then exiting");

        await _card.DrainAsync(() =>
        {
            _ears?.Dispose();
            _turn?.Dispose();
            _mouth?.Dispose();
            _ears = null;
            _turn = null;
            _mouth = null;
            _loadedAt = null;
            return Task.CompletedTask;
        });

        // The work is done and its answers may still be on their way out, and exiting closes the connections
        // under them. Bounded, because a surface that has stopped reading must not keep the card from whoever
        // asked for it.
        await Task.WhenAny(Task.WhenAll(_unanswered.Keys), Task.Delay(LastWords));

        if (_exit is { } exit) await exit.CancelAsync();
    }

    /// <summary>Loads hearing and the voice, for a host that keeps them warm from the start.</summary>
    private async Task LoadedAsync(CancellationToken ct)
    {
        await HearingLoadedAsync(ct);
        await VoiceLoadedAsync(ct);
    }

    /// <summary>Loads hearing, once, however many surfaces arrive at the same moment: the recogniser and the end-of-turn model.</summary>
    private async Task HearingLoadedAsync(CancellationToken ct)
    {
        if (_ears is not null) return;

        await _loading.WaitAsync(ct);
        try
        {
            if (_ears is not null) return;

            var timer = Stopwatch.StartNew();
            var ears = new RecognitionLane(hearing.Create(logger, voiceOnCard: _speaksOnCard), _hearingGate, logger);

            // The end-of-turn model is optional and rides on the processor: a host without it recognises
            // as it always has and gives no verdict.
            var turn = new TurnVerdict(options.TurnModelPath, options.TurnThreads, logger);
            timer.Stop();

            _turn = turn;
            _ears = ears;
            _loadMilliseconds = (int)timer.ElapsedMilliseconds;
            _loadedAt = DateTimeOffset.UtcNow;

            logger.LogInformation(
                "Speech: hearing loaded in {Elapsed}ms — {Hearing}", timer.ElapsedMilliseconds,
                ears.IsAvailable ? ears.Detail : "deaf");

            Report(SpeechComponents.Hearing, _hearsOnCard ? SpeechComponents.HearingAccelerator : null,
                ears.IsAvailable, ears.Runtime, ears.Detail, "nothing said to this host will be understood");
        }
        finally
        {
            _loading.Release();
        }
    }

    /// <summary>Ends the daemon once nothing has been asked of it for long enough.</summary>
    /// <remarks>
    /// Open connections are deliberately not consulted. A surface holds one for as long as it is
    /// running, so waiting for them all to go would mean never exiting on a host whose bot is always
    /// up — and the memory would never come back. What matters is whether anybody is <em>using</em>
    /// this, which is what the last request says.
    /// </remarks>
    private async Task IdleAsync(CancellationTokenSource idle, CancellationToken ct)
    {
        if (options.IdleMinutes <= 0) return;

        var window = TimeSpan.FromMinutes(options.IdleMinutes);

        try
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(30), ct);

                if (DateTimeOffset.UtcNow - _lastAsked < window) continue;

                logger.LogInformation(
                    "Speech: nothing asked for {Minutes} minutes — unloading and exiting. "
                    + "The next request starts this again.", options.IdleMinutes);

                await idle.CancelAsync();
                return;
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>
    /// What this daemon turned out to be, in one line.
    /// </summary>
    /// <remarks>
    /// Composed from what the two halves actually loaded rather than from the settings that asked
    /// them to. Both fall back to the processor when the card cannot be had, and a line assembled
    /// from the configuration would report a GPU that was never used.
    /// </remarks>
    private string Describe()
    {
        string hearing = _ears?.Detail is { Length: > 0 } ears ? ears : "not loaded";
        string speaking = _mouth?.Detail is { Length: > 0 } mouth ? mouth : "not loaded";

        return $"hearing {hearing}, speaking as {_voice} with {speaking}";
    }

    /// <summary>
    /// Everything this daemon can say about itself, measured.
    /// </summary>
    /// <remarks>
    /// The unload time is arithmetic over the last real request, so it moves as this is used and is
    /// absent altogether on a host configured to stay loaded. Nothing here is derived from what the
    /// configuration asks for: a model that fell back to the processor says so, and the voice being
    /// spoken in is the one in use rather than the one on file.
    /// </remarks>
    private SpeechStatus Reported() => new()
    {
        StartedAt = _startedAt,
        Loaded = _ears is not null,
        LoadedAt = _loadedAt,
        LoadMilliseconds = _loadedAt is null ? null : _loadMilliseconds,
        IdleMinutes = options.IdleMinutes,
        LastAskedAt = _lastAsked,
        UnloadsAt = options.IdleMinutes > 0
            ? _lastAsked.AddMinutes(options.IdleMinutes)
            : null,
        Surfaces = [.. _surfaces.Values.Order(StringComparer.Ordinal)],
        SpeakingVoice = _voice,
        ConfiguredVoice = options.Voice,
        InstalledVoices = Voices.Count,
        // A lane that has not been loaded still knows its model path, so the file it is waiting on can
        // be reported as present or missing before anything has needed it.
        Hearing = _ears?.Reported() ?? hearing.Waiting().Hearing,
        Scanning = _ears?.ReportedScanning() ?? hearing.Waiting().Scanning,
        Turn = _turn?.Reported() ?? Waiting(options.TurnModelPath),
        Speaking = (_mouth?.Reported() ?? Waiting(options.SpeechModelPath)) with { Streams = synthesis is not null },
    };

    /// <summary>A lane that has not been loaded: the model file it will use, and nothing invented.</summary>
    private static SpeechLane Waiting(string modelPath)
    {
        long bytes = 0;
        try
        {
            var file = new FileInfo(modelPath);
            bytes = file.Exists ? file.Length : 0;
        }
        catch (Exception)
        {
            // An unreadable path is reported as a model of unknown size rather than as one absent:
            // this daemon has not tried to load it yet and does not know which it is.
        }

        return new SpeechLane
        {
            Available = false,
            Detail = bytes > 0 ? "not loaded yet" : $"no model at '{modelPath}'",
            Model = Path.GetFileName(modelPath),
            ModelBytes = bytes,
            Runtime = "unknown",
        };
    }

    /// <summary>
    /// Writes one message, one at a time.
    /// </summary>
    /// <remarks>
    /// Answers are written from whichever thread finished the work, so without this a recognition
    /// finishing mid-write of a synthesised answer would interleave its bytes into it and desynchronise
    /// that surface's stream for good.
    /// </remarks>
    private static async Task SendAsync(
        Stream stream, SemaphoreSlim writing, SpeechProtocol.Kind kind, byte[] payload, CancellationToken ct)
    {
        await writing.WaitAsync(ct);
        try
        {
            await SpeechProtocol.WriteAsync(stream, kind, payload, ct);
        }
        finally
        {
            writing.Release();
        }
    }
}
