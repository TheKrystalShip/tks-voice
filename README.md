# tks-voice

A voice for a host: recognition and synthesis behind one unix socket, the client that speaks to it,
and the daemon that serves it.

| Piece | What it is |
|---|---|
| `TheKrystalShip.Voice` | NuGet. The wire contract and the client. What a surface consumes to listen or speak. No models, no natives. |
| `TheKrystalShip.Voice.Engine` | NuGet. The daemon's working half: the socket server and the lanes in front of a recogniser and a synthesiser. What a host embeds. |
| `TheKrystalShip.Voice.Engine.Sherpa` | NuGet. Peel Listen 1 recognition through sherpa-onnx, on the processor. |
| `TheKrystalShip.Voice.Engine.Whisper` | NuGet. Whisper recognition through whisper.cpp, on the card or the processor. The other choice. |
| `TheKrystalShip.Voice.Engine.Mesm` | NuGet. mesm-tts synthesis: one voice, on the processor. Registered by a host that answers out loud. |
| `TheKrystalShip.Voice.Engine.Kokoro` | NuGet. Kokoro synthesis: every voice it ships, on the card. The other choice. |
| `tks-voice` | The daemon: the engine, both recognisers, both synthesisers and the natives, published as one framework-dependent single-file binary and run by systemd on a socket. |
| `tks-voice-models` | The model files the daemon loads, packaged on their own clock. |

The libraries are released on the `v` tag line and published as NuGet packages. The daemon is
released on `daemon-v`, the models on `models-v`; each is a pacman package.

## Commands

```bash
dotnet build tks-voice.slnx -c Release
dotnet test  tks-voice.slnx -c Release         # hermetic; no models, no card, no socket
tks-voice --voices                              # what this host can say (activates the daemon; loads no model)
```

`tools/recognition-trial/` measures a candidate recogniser against whisper on the owner's takes; its `RESULTS.md`
holds every run.

## The daemon on a host

The daemon is socket-activated. systemd binds `/run/tks-voice/voice.sock` and starts the service
on the first connection; the service exits after `Speech:IdleMinutes` without a request and the
socket stays bound. The socket's filesystem permissions (`0660`, the deploying user's group) are the
whole access boundary.

```bash
./deploy/setup.sh     # once per host: asks for sudo, provisions the prefix, units and polkit grant, fetches the models
./deploy/deploy.sh    # every deploy: no sudo, no prompts
```

| Path | Holds |
|---|---|
| `/opt/tks-voice` | The published daemon. Replaced wholesale by every deploy. |
| `/var/lib/tks-voice/models` | The model files. Survive every deploy. |
| `/etc/tks-voice/tks-voice.env` | Operator overrides in `Speech__Key` form. Seeded once, never overwritten. |

`deploy/fetch-models.sh` is the single declaration of the model files: names, URLs and digests. It
is also the packaged `tks-voice-fetch-models` repair tool.

## Why the daemon is a separate process

The models on the card cost over a gigabyte of host memory and hundreds of megabytes of video memory, and neither
comes back by unloading
a model inside a running process: whisper's `Dispose` returned 9MB of 383MB and kokoro's 331MB of 1319MB,
after an aggressive compacting GC and `malloc_trim`. The VRAM does return; the host memory does not, since
the CUDA runtime behind the models stays resident for the life of whatever loaded it, and 919MB of kokoro's
cost appears on the first sentence synthesised, when cuDNN pages in its kernel libraries. Ending a process
releases everything, so the models live where a process can end without taking a bot or a web API with it,
and `Speech:IdleMinutes` is the only lever.

## What hears

`Speech:Recogniser` chooses, and each recogniser reads its own section, `Speech:Peel` or `Speech:Whisper`.

- **`peel`, the default.** Peel Listen 1 (BananaPeelLabs, Apache-2.0), a 65M-parameter Zipformer transducer in int8 files,
  through sherpa-onnx on the processor. It takes the names a surface sends as hotwords, writes casing, punctuation and
  digits as whisper does, and holds nothing on the card. `Speech:Peel:Threads` sizes a pass.
- **`whisper`.** Whisper `small.en` through whisper.cpp, on the card and falling back to the processor, primed with the
  names as a prompt. `Speech:Whisper:ModelPath`, `UseGpu`, `FlashAttention`, `KeepMemory` and the window sizes are its
  own.

Both answer reads and scans and take the same vocabulary string: whisper as its prompt, Peel as terms read back out of it
by `SpokenVocabulary.Terms`. A daemon that finds one of whisper's keys where they were before they had a section, or a
recogniser it does not know, stops and says which key to set. `tools/recognition-trial/RESULTS.md` holds the
measurements; `docs/recognition-models.md` the recognisers weighed against them.

sherpa-onnx's C library asks for the symbols of the ONNX Runtime it was built against by version, so it cannot share the
daemon's. It ships with its own, in `sherpa/` beside the binary, where its `$ORIGIN` search finds it; the daemon's own ONNX
Runtime, beside the binary, serves Kokoro, mesm-tts and Smart Turn. The two have different sonames and live side by side.

## What speaks

`Speech:Synthesiser` chooses, and `Speech:SpeechModelPath` is the chosen one's model.

- **`mesm`, the default.** mesm-tts Heart v2g, Apache-2.0: Kokoro's `af_heart` voice distilled into 2.3 MB. It
  makes a sentence in tens of milliseconds on one processor thread, so it uses no video memory, waits for no place
  on the card and loads on its own. It has the one voice.
- **`kokoro`.** Kokoro on the card, with every voice it ships. `TKS_SPEECH_KOKORO=1 deploy/fetch-models.sh` fetches
  its model, and it needs `Speech:GpuBudgetMiB` at 1,648 here and in tks-gpu's settings. It is not for the
  processor, where it is slower than speech.

Both read the same tokens through KokoroSharp's text normalisation, and `PieceAudio` trims what either makes and adds
the pause its punctuation calls for, so the two are spoken alike. `docs/synthesis-models.md` holds the measurements.

## Video memory

The daemon stays inside the lease it holds from `tks-gpu` (`Speech:GpuBudgetMiB`, which matches the `voice`
tenant's budget in tks-gpu's settings). With Peel and mesm-tts nothing is on the card and the daemon holds no lease.
Three things bound it where something is, the second only where Kokoro speaks:

- **One pass on the card at a time.** Where both work on the card, a recognition pass and a piece of synthesis each
  build working memory and free it when they end, and the lease is sized for the larger of the two beside the loaded
  models. Where the voice speaks on the processor, whisper keeps its working memory from its first pass on, unless
  `Speech:Whisper:KeepMemory` is off.
  Where both are on the card, `ICardTurn` (the `RecognitionGate`) is shared by the recogniser and the synthesiser, so the
  two interleave at the grain of a pass and a piece and never hold their working memory together: a read or a scan waits
  at most one piece, and a piece at most one pass. A recogniser on the processor has a gate of its own, so a read never
  waits behind speech.
- **Synthesis returns what a sentence took.** ONNX Runtime's CUDA allocator otherwise grows to the longest
  piece it was ever given and keeps it, which a long sentence takes past 500MB. Chunks are exactly the size
  asked for (`kSameAsRequested`), every run gives back the chunks nothing holds, cuDNN chooses convolution
  algorithms by heuristic with the small workspace, and `Speech:SpeakGpuMemoryMiB` caps what the allocator
  can hold so a piece that needs more fails its request. `Speech:SpeakSegmentTokens` cuts a sentence into
  pieces of at most that many tokens (at a sentence end, then a comma, then a word), because the working
  memory grows with the piece. The model is driven on the request's own thread: KokoroSharp's engine runs
  it on a thread of its own, where a failed inference is an unhandled exception that ends the process.
- **Whisper is not started on a card that cannot hold it.** Its working state takes about a quarter of a
  gigabyte with `Speech:Whisper:FlashAttention` on (a third more without). It is made only when the driver reports the
  memory free (`CardRoom`), and the pass otherwise answers `Failed`.

## The libraries

- **`SpokenSentences`** cuts a reply into sentences for every surface. It takes a reply arriving token by
  token and hands back what is worth speaking, so the first sentence plays while the model writes the
  third; `Whole` applies the same rules to a finished reply. A sentence ends at terminal punctuation
  followed by whitespace (`kgsm.sh`, `1.2.3` and `ggml-small.en.bin` are full of dots). A fenced block is
  dropped, an unclosed one swallows the rest of the answer, and a fence marker counts only at the true start
  of a line. Every character is consumed exactly once: fence state carries across deltas, and a caller that
  never enumerates a lazy sequence would consume nothing.
- **`SpokenVocabulary`** is the prior context the recogniser is primed with. `Compose` builds the text
  within a character budget, `Terms` reads the names back out of any vocabulary string for a recogniser that takes a
  list, and `IsEchoOf` catches whisper handing the context back as though somebody had said it. A surface owns where the names come from and how often it re-reads them, not how they are
  written down.
- **`SpeechStatus`** is everything the daemon can say about itself, measured: the kind of model each lane runs
  (`hear.engine`) and the runtime it loaded on, the voice being spoken beside the configured one, when the models unload, the attached processes and
  per-lane tallies of what has been heard and said. It never carries a transcript or the spoken text.
- **`LaneTally`** (in `Speech.Engine`) holds each half's counters for the life of the process, durations as
  a fixed ring of the most recent passes, because a mean over an hour describes a machine nobody is waiting
  on.
- **The host owns the default voice.** `Speech:Voice` is what a sentence with an empty voice name is spoken
  in; a client that names a voice gets it for that sentence. `SpeakAs` changes it for everyone until the
  daemon restarts, and nothing writes it back to configuration.

## Deploy specifics

- **The `.socket` is what is enabled,** not the `.service`; an inactive service is the resting state.
- **`deploy.sh` never starts the service.** It stops it (releasing the binary and the models), syncs,
  re-activates the socket and then connects: the health probe is `tks-voice --voices`, which proves the
  socket is bound, that connecting activates the daemon, and that the daemon reads its configuration and
  answers.
- **The models live in `/var/lib/tks-voice/models`** (the unit's `StateDirectory`), outside the install
  prefix because `deploy.sh` syncs that prefix with `rsync --delete`. `deploy/fetch-models.sh` verifies each
  file against its digest and downloads what is missing or wrong; a node gets the same bytes from the
  `tks-voice-models` package and keeps the script as `/usr/bin/tks-voice-fetch-models`.
- **A publish carries only the natives this RID can load.** `Whisper.net.Runtime` emits every architecture
  regardless of `-r`; the `DropForeignWhisperNatives` target keeps `runtimes/<rid>` and
  `runtimes/cuda/<rid>`. The csproj also carries KokoroSharp's `voices/` into the publish tree and drops the
  Windows ONNX natives, which the Linux resolver would otherwise find first and fail on.
- **The libraries for a card may stand apart from the program.** `Speech:RuntimesFolder` names a folder with
  `runtimes/cuda/<rid>` in it, which is searched first; what is not there is taken from beside the program.
- **The packaged binary is not stripped** (`options=('!strip')`): a single-file publish appends its managed
  assemblies to the apphost ELF, and `strip` drops them.
- **Two packages, two PKGBUILD directories.** `packaging/daemon/` is `tks-voice`; `packaging/models/` is
  `tks-voice-models`, which the daemon hard-depends on; a split package would share one `pkgver` and the
  weights move on their own clock. `.github/workflows/release.yml` builds each on its tag prefix
  (`daemon-v*`, `models-v*`); the `v*` line is the NuGet libraries and builds no package.
  `../kgsm-meta/ci/aggregate.sh` folds both packages into the fleet's pacman repository.

## It belongs to no product

A game-server manager wants a voice for the same reasons a film room does, and the socket in
between knows about neither. So anything that names a domain stays in the host that registers it:

- **Configuration vocabulary.** A host that describes its settings to a control panel does that on
  its own settings class and maps it onto `SpeechEngineOptions`, which carries no attributes.
- **Health.** The engine reports degradation through `ISpeechHealth`. Where that goes — a journal,
  a log line, nowhere — is the host's. The daemon here writes log lines.
- **The socket path.** The client is told where to connect. Where a daemon puts its socket is a
  fact about the host that installs it, not about the protocol.
- **Lifetime.** `IdleMinutes` of zero holds the models for as long as the process lives; anything
  higher unloads them after that long without a request. Both are right, for different machines —
  see below.

## Two hosts, opposite settings

A daemon sharing a machine with other work is worth unloading when nobody is speaking: the models
cost well over a gigabyte, and inactive is a reasonable resting state. A daemon that is the only
thing its machine does has nothing better to spend that memory on, and unloading only means paying
the load again in front of whoever speaks next — so it stays resident and loads at startup.

The engine has no opinion about which is correct. It reads one number.

## Scanning for words while people keep talking

A surface in a voice channel cannot wait for somebody to stop talking before it looks for its name,
because in a channel of open microphones nobody does. So it scans: every few hundred milliseconds it
sends the last three seconds of each speaker as a `Scan`, and the daemon answers with the text and
the time of every token (`SpeechScan`), which says where to start listening from.

- **Scans run on a second processor over the same loaded model**, sized by
  `ScanAudioContextFrames` (four seconds by default, zero for a daemon that answers none), unprimed,
  and kept from the temperature-fallback retries that turn a quarter-second read into fifteen.
- **A scan never waits and never stands in front of a read.** It is answered `Busy` while the card
  is running anything or a `Transcribe` is waiting for it, so the most a command ever waits behind
  scanning is the one scan already running.
- **The status report carries it as its own lane**, `scan.*`, where turned-away scans are counted
  as rejected: that is the lane giving way, not failing.

## The end-of-turn verdict

A recognition request sent as `Judge` (the bytes of `Transcribe`) is answered as `Judged`: the text, and the
probability that the speaker has finished, from Smart Turn v3.2.

- **The fp32 model on the processor, beside the recogniser.** `Speech:TurnModelPath` names it and `Speech:TurnThreads`
  (default 2) sizes it. The int8 build gives different verdicts on different runtimes and is not used. The
  model is BSD-2-Clause, stated on its model card.
- **The features are the official extractor's**, ported to C# (`TurnFeatures`): the last 8 s, zero-padded in
  front, normalised over the whole window, as Whisper's 80-band log-mel. The tests hold them to reference
  values made by the official extractor from public-domain audio.
- **One session, loaded with the recogniser and shared.** The verdict is worked out while the recogniser reads the
  same audio, so a judged read takes the longer of the two: Smart Turn's, about 65 ms on two threads. Model and natives load only on the first request.
- **An absence is never a guess.** No model, or a failed pass, answers the text with no probability; the
  status lane `turn` says whether the daemon gives a verdict at all.
- **`TURN_MEASURE=1`** runs `TurnMeasurement`, which writes the features and probability for a directory of
  WAV files so they can be held against the official ones.

## Sharing the card

A card shared with other services (`../kgsm-docs/systems/assistant/gpu.md`) is divided by the GPU lease
broker, and this daemon is its `voice` tenant.

- **A place before the models.** Each recognition, synthesis and wake that uses the card waits for a ticket before it
  loads or uses its model, sized by `Speech:GpuBudgetMiB`, the measured peak of what runs there. Hearing takes one only
  with whisper on the card, speaking only where Kokoro speaks, and each loads only its own model. Two pieces of work at
  once are two tickets and one hold.
- **A scan never waits.** On a shared card, with whisper not on it, a scan is answered busy and whisper is asked for in
  the background, so the scans that follow find it. A recogniser on the processor loads for the scan at once.
- **Giving the card back is exiting.** When another service needs the memory the daemon finishes what is
  running, answers what had not started as busy, frees the models and ends the process; systemd keeps the
  socket, and the next request starts it again behind its ticket. A surface that was answered busy treats
  it as an absence, as it does for a scan.
- **A request whose surface has gone is withdrawn,** so it never runs later for nobody.
- **The broker is optional.** `Speech:GpuSocketPath` empty, or no broker answering there, behaves as before.

## A host that cannot speak

Synthesis is registered, not assumed. With no synthesiser registered nothing is loaded, nothing is
reported about speaking, and a surface that asks to synthesise is answered `Unavailable` — which the
protocol has always defined as "there is no model loaded to ask", an absence rather than a failure,
and which every client already reads that way. So recognition-only is an ordinary host rather than
a broken one, and it carries no model to speak with.
