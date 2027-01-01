# Changelog

All notable changes to this project are documented here.
The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and versions follow [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

A bracketed heading is the library release line, tagged `v<version>`. The daemon (`daemon-v`) and the
models package (`models-v`) are released on their own tags, and a heading prefixed with the package
name belongs to that clock.

## Daemon 4.0.0, Models 2.1.0, [5.0.0] - 2027-01-01

The recogniser is chosen by `Speech:Recogniser`, and the default is Peel Listen 1 on the processor, which holds nothing on
the card. Whisper is the other choice. Measured on hotrod against the owner's takes (`tools/recognition-trial/RESULTS.md`):
3.3% wrong words against primed whisper's 2.2%, a read in a 43 ms median at the socket against whisper's 60, and 841 MiB
of the card given back.

### Added

- `TheKrystalShip.Voice.Engine.Sherpa` 1.0.0: Peel Listen 1 through sherpa-onnx's C library, with the names a surface
  sends as hotwords, long recordings cut at their quietest points, and casing, punctuation and digits written as Peel's own
  wrapper writes them (thousands without a separator).
- `TheKrystalShip.Voice.Engine.Whisper` 1.0.0: whisper, out of the engine and into a package of its own.
- `IRecogniser` and `IRecogniserFactory` in the engine, beside the synthesiser's pair; a recogniser says whether it uses
  the card.
- `SpokenVocabulary.Terms` (`TheKrystalShip.Voice` 2.4.0): the names any vocabulary string holds, for a recogniser that
  takes a list.
- Each status lane's `engine` key: `hear.engine=peel`, `hear.engine=whisper`.
- `Speech:Recogniser`, `Speech:Peel` and `Speech:Whisper` in the daemon. A host that still sets one of whisper's keys where
  they were, or names a recogniser there is none of, is refused at startup with the key to set.
- Peel Listen 1's six files in `deploy/fetch-models.sh` and the `tks-voice-models` package, with its licence; sherpa-onnx's
  licence in the daemon's package, which depends on `tks-voice-models>=2.1.0`.
- `tools/recognition-trial/daemon_bench.mjs`: the trial over the daemon's own socket.

### Changed

- **Breaking, `TheKrystalShip.Voice.Engine` 5.0.0:** `SpeechServer` takes the host's `IRecogniserFactory`, and
  `SpeechEngineOptions` holds no recogniser's settings. Kokoro 3.2.0 and mesm-tts 1.1.0 are rebuilt against it.
- **Breaking, daemon 4.0.0:** whisper's settings are `Speech:Whisper:*` (`ModelPath`, `UseGpu`, `RuntimesFolder`,
  `FlashAttention`, `KeepMemory`, and the window sizes, accelerators and native library the engine had and no host could
  set).
- Hearing and the voice load apart: a request loads only what it uses. Work for a recogniser on the processor takes no
  place on the card and waits for no ticket, and it has a gate of its own, so a read never waits behind a piece of speech.
- `OnnxNatives` is the engine's, and the end-of-turn model and every synthesiser register it before touching ONNX Runtime,
  whichever loads first.

## Daemon 3.3.0, [4.4.0] - 2026-12-30

### Added

- `Speech:RuntimesFolder`: a folder searched for whisper's libraries before the program's own, so that the one for a card, 170 MB of it, can be kept apart from the program.

## Daemon 3.2.0, [4.3.0] - 2026-12-28

### Added

- `Speech:KeepMemory`: off, whisper gives its working memory back after each recording. Measured on an RTX 3060, the daemon holds 584 MiB between recordings in place of 838, and 838 while it reads either way.

## Daemon 3.1.0, [4.2.0] - 2026-12-28

`TheKrystalShip.Voice.Engine` 4.2.0. A finished sentence is answered in 69 ms where it took 94, which is what the end-of-turn verdict takes, and a look at an unfinished one in 69 where it took 112 (RTX 3060, median).

### Added

- **A recording that was read a moment ago, with nothing but a little quiet added since, is answered from that reading.** Whoever cuts sentences at a silence may have one read at its first quiet.

### Changed

- **Whisper's working state is kept between passes** where the voice speaks on the processor. It was made and freed for each. The engine calls whisper.cpp itself; Whisper.net finds and loads the library.
- A recording read only if the recogniser is idle is not tried again when it is unclear.
- whisper.cpp 1.9.6 (Whisper.net 1.9.6), whose flash attention does not attend to padding.

## Daemon 3.0.1 - 2026-12-27

### Changed
- On Windows the daemon is called "TKS Assistant – voice" in Task Manager.

## [4.1.0] - 2026-12-22

### Added

- `TheKrystalShip.Voice.Engine.Mesm` 1.0.0: mesm-tts Heart, Kokoro's `af_heart` voice distilled to 2.3 MB, on
  one processor thread. It reads Kokoro's tokens and is trimmed and paused as Kokoro is.
- `TheKrystalShip.Voice` 2.3.0: `SpeechProtocol.Kind.WakeToSpeak` (20) and `SpeechClient.WakeToSpeak`, which get
  the voice ready and leave the card and the recogniser alone where the voice runs on the processor.
- `TheKrystalShip.Voice.Engine` 4.1.0: `ISynthesiserFactory.UsesCard`, `Voices` and `VoiceNamed`, default members
  that describe Kokoro. A synthesiser that does not use the card loads on its own, takes no place on the card and
  does not load the recogniser. `SpeakingLane` is the queue and the tally every synthesiser says its sentences in.
- `TheKrystalShip.Voice.Engine.Kokoro` 3.1.0: says whether it uses the card, and shares its trimming and pauses.

### Fixed

- A daemon asked for the card back could exit between finishing an answer and sending it. It waits up to two
  seconds for finished answers to be read.

## Daemon 3.0.0 - 2026-12-22

### Changed

- **Breaking:** mesm-tts speaks by default (`Speech:Synthesiser`, `mesm` or `kokoro`), with `Speech:SpeechModelPath`
  naming its model. It has one voice, `af_heart`; a host that set `Speech:Voice` to another stays silent until it
  chooses `kokoro`. Over 158 sentences of real replies a sentence takes a median of 45 ms, against 550 ms for
  Kokoro on the same card and host.
- The voice lease is 928 MiB (`Speech:GpuBudgetMiB`, matching tks-gpu 1.0.6).

## Models 2.0.0 - 2026-12-22

### Changed

- mesm-tts Heart v2g takes Kokoro's place in the package. `TKS_SPEECH_KOKORO=1 fetch-models.sh` fetches Kokoro for a
  host that speaks with it.

## [4.0.0] - 2026-12-22

### Added

- `TheKrystalShip.Voice` 2.2.0: a sentence sent as it is made. `SpeechProtocol.Kind.SynthesizeStream` (17)
  carries `Synthesize`'s payload and is answered with any number of `Kind.SynthesizedChunk` (18): id, sequence,
  an end flag, the outcome, raw PCM. `Kind.Abandon` (19) stops one. `SpeechClient.SynthesizeStreamAsync` hands
  each slice to a callback and returns the outcome, and cancelling it stops the work in the daemon.
  `SpeechLane.Streams` says whether a daemon knows the message, `SpeechLane.Abandoned` counts passes stopped
  because nobody was listening, and `LastFirstAudioMilliseconds`, `MeanFirstAudioMilliseconds` and
  `P95FirstAudioMilliseconds` report the time to first audio. The existing messages are unchanged.
- `TheKrystalShip.Voice.Engine` 4.0.0: the server answers a stream. Making the audio never waits for a
  surface to read it, so a slow one holds neither the card nor the voice.

### Changed

- **Breaking:** `ISynthesiser` implements one method, `SayAsync(text, voice, made, ct)`, which hands over audio
  as it is made. The method that returns a whole sentence is a default member that joins the slices.
- `TheKrystalShip.Voice.Engine.Kokoro` 3.0.0: implements it, one slice per piece of a sentence. A pass
  stopped by its caller counts as abandoned and not as failed.

### Fixed

- A caller giving up while its request was being written could cut the message short and desynchronise the
  connection for every other request on it. A message begun is finished.

## Daemon 2.3.0 - 2026-12-22

### Added

- Streamed synthesis, through the engine above.

## [3.2.0] - 2026-12-16

### Added

- `TheKrystalShip.Voice.Engine` 3.2.0: `ICardTurn`, who computes on the card now. The server hands one to the
  recogniser and, through the new `ISynthesiserFactory.Create` overload (a default member, so existing
  factories compile unchanged), to the synthesiser, and a recognition pass and a piece of synthesis take
  turns instead of overlapping. `SpeechEngineOptions.FlashAttention` (default on) computes whisper's
  attention in one fused pass, about a third less video memory per recognition for the same words.
  `SpeakGpuMemoryMiB` and `SpeakSegmentTokens` are handed to the synthesiser.
- `TheKrystalShip.Voice.Engine.Kokoro` 2.1.0: the synthesiser's CUDA allocator returns what a sentence took
  when it ends, is capped at `SpeakGpuMemoryMiB` (default 704), and a sentence is cut into pieces of at most
  `SpeakSegmentTokens` tokens (default 96) at its strongest break. Each piece takes its turn on the card.

### Fixed

- A recognition pass the card cannot hold ended the process with a segmentation fault: whisper returns a null
  state when its buffers do not fit and Whisper.net hands it to the native pass. The pass is not started
  when the driver reports less free memory than it takes, and answers `Failed`.
- A failed synthesis ended the process: KokoroSharp ran the model on a worker thread of its own, where an
  exception from the allocator is unhandled. The model runs on the request's thread, so the failure is that
  request's and the daemon keeps serving.

## Daemon 2.2.0 - 2026-12-16

### Changed

- The voice lease is 1,648 MiB (`Speech:GpuBudgetMiB`, matching tks-gpu 1.0.5). Recognising and speaking at
  once peaked at 1,870 MiB before the bounds above and peaks at 1,556 MiB under a sustained mixed load with
  them, against a lease of 1,488 MiB.

### Added

- The settings `FlashAttention`, `SpeakGpuMemoryMiB` and `SpeakSegmentTokens`.

## [3.1.0] - 2026-12-15

### Added

- `TheKrystalShip.Voice` 2.1.0: a recognition request may ask whether the speech is a finished turn.
  `SpeechProtocol.Kind.Judge` (15) carries `Transcribe`'s payload and is answered with
  `Kind.Judged` (16): id, outcome, a flag byte, the probability as a little-endian single, the text.
  `SpeechClient.TranscribeJudgedAsync` returns the probability beside the text, null when the daemon gives
  none. `SpeechStatus.Turn` (`turn.*` keys) reports the verdict lane. `Transcribe` and its answer are
  unchanged.
- `TheKrystalShip.Voice.Engine` 3.1.0: the end-of-turn verdict. Smart Turn v3.2 (fp32) runs through ONNX
  Runtime on the processor, on `SpeechEngineOptions.TurnThreads` threads (default 2), while whisper
  transcribes the same audio. `TurnModelPath` names the model; empty, or a missing file, is a daemon that
  gives no verdict. The features are a port of the official extractor.

## Daemon 2.1.0 - 2026-12-15

### Added

- The verdict, through the `Speech:TurnModelPath` and `Speech:TurnThreads` settings, and the status lane
  `turn`.

## Models 1.2.0 - 2026-12-15

### Added

- Smart Turn v3.2, the fp32 build (`smart-turn-v3.2-gpu.onnx`), from `pipecat-ai/smart-turn-v3` at a fixed
  revision, BSD-2-Clause. Its licence text ships beside whisper.cpp's.

## [3.0.0] - 2026-11-07

### Changed

- The repository is `tks-voice`, and its libraries are new packages under new ids:
  `TheKrystalShip.Voice` 2.0.0, `TheKrystalShip.Voice.Engine` 3.0.0 and
  `TheKrystalShip.Voice.Engine.Kokoro` 2.0.0, in the `TheKrystalShip.Voice` namespaces. The types keep
  their names. The `TheKrystalShip.Speech` packages stay on the feed as they are and take no further
  versions.

## Daemon 2.0.0 - 2026-11-07

### Changed

- The daemon is `tks-voice`: the binary, the units `tks-voice.socket` and `tks-voice.service`, the
  install prefix `/opt/tks-voice`, the configuration `/etc/tks-voice/tks-voice.env`, the models under
  `/var/lib/tks-voice/models` and the socket `/run/tks-voice/voice.sock`. Its settings keep the
  `Speech` section.

## Models 1.1.0 - 2026-11-07

### Changed

- The package is `tks-voice-models` and places the models under `/var/lib/tks-voice/models`. The files
  and their digests are the same.

## [2.8.0] - 2026-11-06

### Added

- `ISpeechCard` (`TheKrystalShip.Speech.Engine` 2.7.0): how a host shares its card with other services.
  `SpeechServer` takes one, and each recognition, synthesis and wake waits for its place before it loads or
  uses the models. A scan, which never waits, is answered busy while the models are not on a shared card,
  and the models are asked for in the background. When the card is asked back the server finishes what is
  running, answers what had not started as busy, frees the models and stops serving, which ends the
  process and returns the memory. `SoleOccupant` is the host that has the card to itself.

### Changed

- A request waiting for its turn is withdrawn when its surface goes away, instead of running later for
  nobody.

## Daemon 1.1.0 - 2026-11-06

### Added

- The daemon shares the card through the GPU lease broker (`TheKrystalShip.Gpu.Client`, tenant `voice`):
  a ticket per recognition, synthesis and wake, sized by `Speech:GpuBudgetMiB`, on the socket named by
  `Speech:GpuSocketPath`. When another service needs the memory it finishes what is running, answers the
  rest busy, frees the models and exits; the next request starts it again. With no broker answering, or
  `Speech:GpuSocketPath` empty, it behaves as before.

### Changed

- `tks-speech.service` is ordered after `tks-gpu.socket` and wants it, when the host has one.

## Daemon 1.0.1 - 2026-10-09

### Changed

- `deploy/fetch-models.sh` verifies the model directory and downloads what is missing or wrong; it
  takes no copy from another directory, and `ADOPT_FROM_DIRS` is not a knob.

### Fixed

- `Speech:IdleMinutes` defaults to 5 in the bound settings type as well as in the settings file, so a
  daemon started without the file unloads when idle too.

## Daemon 1.0.0 and Models 1.0.0 - 2026-10-09

### Added

- `tks-speech`, the speech daemon, in `src/Daemon`: the engine and Kokoro behind a unix socket at
  `/run/tks-speech/speech.sock`, socket-activated by systemd, models loaded on demand and unloaded
  after `Speech:IdleMinutes` without a request. Settings are `tks-speech.settings.json` overridden by
  `Speech__Key` environment variables; the engine's health reports are written to the log through
  `AddSystemdConsole`. Published framework-dependent and single-file with only the whisper natives
  the target RID can load.
- `deploy/` on the deploy template: `setup.sh` once per host, `deploy.sh` with no sudo, the socket and
  service units, a scoped polkit grant and the env template. `deploy.sh` stops the service, syncs and
  re-activates the socket, then proves the daemon with `tks-speech --voices`; it never starts the
  service itself.
- `deploy/fetch-models.sh`, the single declaration of the whisper and kokoro files (names, URLs,
  digests). Before downloading it adopts existing copies from `/var/lib/kgsm-speech/models` and then
  `/var/lib/kgsm-bot/models`, hard-linked on one filesystem and copied across two, verified against
  the digest either way.
- `packaging/daemon` (`tks-speech`) and `packaging/models` (`tks-speech-models`, 1.0.0), signed and
  released by tags `daemon-v1.0.0` and `models-v1.0.0`.
- `Daemon.Tests`: the settings file, the bound settings type, the env template and the units agree
  with one another.

### Fixed

- `SpeechSynthesiser.SayAsync` takes `string? voiceName`, matching `ISynthesiser`, and the
  `SpeechEngineOptions.SpeechModelPath` summary no longer cites a setting that does not exist. The
  solution builds with no warnings.

## [2.7.0] - 2026-09-17

### Added

- A scan lane (`TheKrystalShip.Speech` 1.2.0, `TheKrystalShip.Speech.Engine` 2.6.0): a surface sends
  a few seconds of somebody talking as `Scan` and gets back the text with the time of every token
  (`SpeechScan`, `SpeechClient.ScanAsync`). It exists so a bot in a channel of open microphones can
  find its name mid-conversation instead of waiting for a pause that never comes, and
  `SpeechScan.StartOf` says where to start listening from. That is the end of the word before the
  name rather than the name's own token time. Measured on whisper-small against a known onset, the
  name's token landed exactly in two cases out of four, 800 ms early in one and 580 ms late in
  another; the late one would have cut "hey movie" off the command. The preceding word's end was
  right in all four.
- Scans run on a second processor over the same loaded model, sized by `ScanAudioContextFrames`
  (200 frames by default, zero for none). The settings are measured on a Quadro P2000:
  - A 200-frame window reads three-second clips in about 250 ms.
  - A 150-frame window, which the audio fills, looped and took up to 15 s.
  - No temperature fallback (those retries are the slow reads), a single segment, capped tokens and
    no carried context cost nothing measurable.
  - Token timestamps add about 10 ms.
  - The second processor adds no memory visible on the card.
- Commands come first on the card. A scan is answered `Busy` while a read runs or a `Transcribe` is
  waiting for one, so a command waits at most for the scan already running. On the P2000, with two
  scanners hammering the daemon, a read's median went from 364 to 478 ms. A second whisper daemon
  was not the answer: on one card both slow down by the other's share.
- The status report carries the lane as `scan.*`, and the startup warm-up runs the scan processor
  too, since its different window is a different graph with its own pipelines to compile.

## [2.6.0] - 2026-09-14

### Added

- `SpokenTranscript.Clean` (`TheKrystalShip.Speech` 1.1.0) takes whisper's notes about non-speech
  out of a transcript — `[BLANK_AUDIO]`, `[MUSIC]`, `(wind blowing)` — for every surface that
  listens, beside `SpokenSentences` and `SpokenVocabulary`. Which parts of a transcript are speech
  is a fact about the recogniser, and two surfaces answering it separately answer it differently.

### Fixed

- An opening bracket with nothing to close it no longer swallows the rest of the sentence. Read as
  the start of a note, "Hey assistant [restart factorio" came back as "Hey assistant": a bare
  trigger, which opens a follow-up window instead of doing anything and loses the request without a
  word. A span is removed only when its closing mark is found, and brackets left without a partner
  are dropped as characters. Square and round brackets never close each other.

## [2.5.1] - 2026-09-14

### Fixed

- The startup warm-up puts noise through the recogniser rather than silence. Digital silence
  compiles the encoder and then decodes nothing, so the decoder's pipelines stayed cold and the
  first real utterance still paid for them — 2,847 ms against 429 ms once something has actually
  been decoded. Noise makes whisper produce tokens, which is the half that was being missed.

## [2.5.0] - 2026-09-14

### Changed

- Loading at startup now also puts one request through the recogniser, because loading a model is
  not the same as being ready to use it: a GPU backend compiles its compute pipelines the first
  time a graph actually runs, not when the weights are read. Measured on a Quadro P2000, a first
  recognition takes about three seconds against a quarter of a second for every one after it, and
  without this that first one is whoever speaks first. Silence compiles them just as well. A
  warm-up that fails is logged and does not stop the host serving — what it avoids is latency,
  not correctness.

## [2.4.0] - 2026-09-14

### Added

- A host can say how much of whisper's thirty-second window to encode. Whisper pads every clip to
  thirty seconds, so a one-second command costs the same encode as a thirty-second one, and on a
  modest card that is most of what a spoken command takes: measured on a Quadro P2000, a
  three-second clip takes 870 ms with the full window and 183 ms with four seconds of it. Audio
  longer than the window is truncated rather than refused, so it is sized to the longest thing a
  host expects to hear.

## [2.3.0] - 2026-09-14

### Added

- The whisper loader's own diagnostics are forwarded to the host's log. It knows every directory
  it looked in and why each was rejected, and by default it reports none of that: the exception
  thrown when everything failed names no path at all. On a host running natives it built itself,
  that silence is the difference between a one-line fix and an afternoon.

## [2.2.0] - 2026-09-14

### Added

- A host says which whisper runtimes to try, and in what order. A host knows what card it has
  and the engine does not, and the previous behaviour — the card through CUDA, then the
  processor — silently skipped a host whose natives were built for anything else: the loader
  looks only in the directories named by the runtimes it was asked for, so a Vulkan build sat
  unfound beside a loader that never looked at it. Naming a runtime whose files were never
  shipped is skipped rather than an error, and a list matching nothing is logged rather than
  left to look like a missing model.

## [2.1.0] - 2026-09-14

### Added

- A host can have the models load when the engine starts rather than when something first asks.
  Holding the models and loading them early are two different halves of keeping a host warm:
  a zero idle window stops the second request paying for a load, and this stops the first one
  paying for it. On a card that also compiles its compute pipelines the first time it is asked,
  that first request is several seconds, and it is the one somebody is actually waiting on.

## [2.0.0] - 2026-09-14

### Changed

- Synthesis is a package a host references, not a flag it sets. A host that answers out loud
  registers `KokoroSynthesis` from `TheKrystalShip.Speech.Engine.Kokoro`; a host that only
  listens references nothing and compiles against none of it. The flag it replaces was honest
  about runtime behaviour and dishonest about cost: measured on a recognition-only host, Kokoro's
  text normalisation put **73 MB** of managed assemblies into the publish — 69 MB of it one
  assembly — for a process that would never call any of it. Registering the implementation is now
  the switch, and there is nothing to set.
- The engine takes an `ISynthesiserFactory` rather than constructing a synthesiser, so when the
  models load stays the engine's decision and what loads stays the host's.

## [1.1.0] - 2026-09-14

### Added

- A host can name the whisper library the engine loads, instead of taking one of the prebuilt
  runtimes. Which native a machine can actually run is a fact about that machine, and both ways
  of getting it wrong fail quietly rather than loudly: a CUDA build carrying no PTX for an older
  card falls back to the processor at a fortieth of the speed, and a CPU backend compiled for
  AVX2 loads fine on a processor without it and dies on the first request that reaches one of
  those instructions. Left empty, the loader probes what the application shipped with.
- What loaded is reported as what it is. A library the host handed to the loader is named in the
  status, because the loader reports nothing about a choice it did not make and "unknown" alone
  leaves no way to tell a correct build from a stale one. It still claims no accelerator: whether
  the model reached the card is whisper's decision, and nothing here has been told the answer.

## [1.0.0] - 2026-09-14

### Added

- A voice for a host, in two packages: `TheKrystalShip.Speech` carries the wire contract and the
  client, `TheKrystalShip.Speech.Engine` carries the socket server and the models behind it.
  Everything that names a product stays in the host that embeds them — configuration attributes,
  where degradation is reported, where the socket lives, and how long the models are held.
- Synthesis is registered rather than assumed. A host that answers only in text loads no
  synthesiser and reports nothing about speaking, and a surface that asks for one is answered
  `Unavailable`, which the protocol already defines as an absence rather than a failure.
- The speaking-rate bounds sit with the synthesiser that enforces them, so a host offering the
  setting takes its range from the same place and the two cannot disagree.
