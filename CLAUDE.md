# CLAUDE.md

`tks-voice` is the organization's voice repository: the wire contract and client every surface consumes,
the engine behind the socket, and `tks-voice`, the daemon that holds a recogniser and a synthesiser and serves
recognition and synthesis over a unix socket. It belongs to no product. Canon:
`../kgsm-docs/components/tks-voice.md` and `../kgsm-docs/systems/assistant/speech.md`; this repo's
`README.md` holds the pieces, the daemon on a host, the library internals and the deploy specifics. The
workspace rules in `../CLAUDE.md` bind this repo, which is its own git repo.

## Commands

```bash
dotnet build tks-voice.slnx -c Release          # expect 0 warnings
dotnet test  tks-voice.slnx -c Release          # hermetic; no models, no card, no socket
dotnet publish src/Daemon/tks-voice.csproj -c Release -r linux-x64 -o artifacts/publish
/opt/tks-voice/tks-voice --voices              # what this host can say (activates the daemon; loads no model)

./deploy/setup.sh     # ONCE per host. Asks for sudo. Fetches the models.
./deploy/deploy.sh    # every deploy. NO sudo, NO prompts.
```

## Layout

- `src/Voice`: `TheKrystalShip.Voice`, the wire protocol, the client, `SpokenSentences`,
  `SpokenVocabulary` and `SpeechStatus`. AOT-safe: hand-rolled framing, no serializer, no reflection. The
  socket path is the caller's to supply.
- `src/Voice.Engine`: the socket server, `RecognitionLane` in front of an `IRecogniser`, `LaneTally`, and `OnnxNatives`, which
  everything that touches ONNX Runtime calls first. It carries no
  configuration vocabulary; a host maps its own settings onto `SpeechEngineOptions` and constructs the recogniser's
  factory with the recogniser's own options.
- `src/Voice.Engine.Sherpa`: Peel Listen 1, the recogniser a host hears with by default, through sherpa-onnx's C library on
  the processor. `SherpaNatives` binds the configuration struct by its places for one sherpa-onnx version and refuses any
  other: with a new sherpa-onnx, hold them against that version's `c-api.h` (`offsetof`). The text ports
  (`PeelMarks`, `PeelWords`, `QuietCuts`, `SpokenNumbers`) follow `peel_listen.py`, and their tests are its answers.
- `src/Voice.Engine.Whisper`: whisper, chosen with `Speech:Recogniser`. `WhisperModel` calls whisper.cpp by the places of its
  parameters: with a new Whisper.net, hold them against that version's `whisper.h`. Its check at the start knows only the
  defaults.
- `src/Voice.Engine.Mesm`: the synthesiser a host speaks with by default, mesm-tts Heart on the processor.
- `src/Voice.Engine.Kokoro`: Kokoro, on the card, chosen with `Speech:Synthesiser`; and the tokens, trimming and
  pauses both synthesisers share. Registering either's factory turns speaking on.
- `src/Daemon`: the `tks-voice` binary. `SpeechOptions` is the host's settings, and `GpuSpeechCard`
  shares the card through `TheKrystalShip.Gpu.Client`.

## Rules for editing this code

- **The daemon holds no per-client state.** Names to expect travel with each utterance and the voice with
  each sentence, so a reconnect after an idle-exit is invisible.
- **Asking for a status does not count as being asked.** Everything else pushes the idle deadline out; a
  panel watching must not hold the models resident.
- **A synthesiser hands audio over and never waits for a listener.** `made` returns at once; the server queues
  slices onto the connection. Blocking there holds the card and the voice for everyone behind.
- **A message on the wire is written whole.** Cancelling a request never cancels a write in progress: the
  connection is shared, and half a frame desynchronises it.
- **Report what loaded, not what was asked for,** and `unknown` stays `unknown`.
- **The models load on demand, never at startup:** on `Wake` or the first real request.
- **On a shared card every use of a model that is on it takes a place first.** A recogniser or a synthesiser whose
  factory says it does not use the card (`UsesCard`) goes through `HearingAsync` or `SpeakingAsync` without one. Hearing and
  the voice load apart, each only for the work that uses it. `CardGate` runs recognition,
  synthesis and wake behind `ISpeechCard` and turns work away, as busy, once the card is asked back; a
  scan never waits and holds no place. Freeing the card means the process exits, because unloading
  inside it returns almost nothing. The engine names no broker; the daemon's `GpuSpeechCard` is the one
  that does.
- **Never call `KokoroVoiceManager`.** Its accessors bulk-load the whole `voices/` tree (157 arrays,
  measured 61MB resident to speak in one voice). `KokoroVoice.FromPath` reads one; `InstalledVoices` lists
  the directory and loads nothing.
- **Audio is 16-bit signed little-endian PCM, mono:** 16kHz in, 24kHz out. Conversion to what a surface
  plays happens on that surface.
- **Speech is always an enhancement:** every client call answers with an absence, never an exception, when
  there is no daemon, no model or no card.
- **`SpokenSentences` consumes every character exactly once,** so `Take` returns a finished list rather
  than a lazy sequence, and fence state carries across deltas. It is the one place a reply is cut; no
  surface writes its own.
- **`SpeechStatus` is `key=value` lines,** so a reader that skips a key it does not know keeps working
  against a newer daemon. It never carries a transcript or the spoken text.
- **One declaration of the model digests:** `deploy/fetch-models.sh`. `packaging/models/PKGBUILD` reads
  its URLs and sums back out of it; never write a second copy.
- **The release workflow is generated:** edit `../scripts/ci-template/` and re-run `vendor-ci.sh`, never
  the copy here. The packaged binary is not stripped (`options=('!strip')`).

## Read before changing

- `README.md`: the library internals, the daemon on a host, the deploy specifics.
- `docs/recognition-models.md`: the recognisers weighed, and why Peel Listen 1 and whisper are the two.
- `tools/recognition-trial/`: the side-by-side a candidate recogniser gets, and `RESULTS.md`, every run.
- `../kgsm-docs/systems/assistant/speech.md`: why the daemon is its own process, the socket boundary, scanning.
- `../kgsm-docs/reference/assistant-harness-protocol.md` (Speech): the routes an agent's turn sees.
- `../scripts/deploy-template/README.md`: the deploy contract.

## Version tracking

- **Three version clocks.** Each NuGet library carries its own `<Version>`, and the repository's
  `v<version>` tag and `CHANGELOG.md` heading name the library release line. The daemon's `<Version>` is in
  `src/Daemon/tks-voice.csproj`, tagged `daemon-v<version>`, and `pkgver` in `packaging/daemon/PKGBUILD`
  is the same number written a second time; the release workflow checks they agree. The models package
  declares `pkgver` in `packaging/models/PKGBUILD`, tagged `models-v<version>`, and moves when a model URL,
  a digest or the package's name moves, and at no other time.
- Bump for any user-facing change; update `CHANGELOG.md` in the same commit, under a heading that names
  what was released.
