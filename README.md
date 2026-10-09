# tks-speech

A voice for a host: recognition and synthesis behind one unix socket, the client that speaks to it,
and the daemon that serves it.

| Piece | What it is |
|---|---|
| `TheKrystalShip.Speech` | NuGet. The wire contract and the client. What a surface consumes to listen or speak. No models, no natives. |
| `TheKrystalShip.Speech.Engine` | NuGet. The daemon's working half: the socket server and the whisper recogniser. What a host embeds. |
| `TheKrystalShip.Speech.Engine.Kokoro` | NuGet. Kokoro synthesis, registered by a host that answers out loud. |
| `tks-speech` | The daemon: the engine, Kokoro and the natives, published as one framework-dependent single-file binary and run by systemd on a socket. |
| `tks-speech-models` | The two model files the daemon loads, packaged on their own clock. |

The libraries are released on the `v` tag line and published as NuGet packages. The daemon is
released on `daemon-v`, the models on `models-v`; each is a pacman package.

## Commands

```bash
dotnet build tks-speech.slnx -c Release
dotnet test  tks-speech.slnx -c Release         # hermetic; no models, no card, no socket
tks-speech --voices                              # what this host can say (activates the daemon; loads no model)
```

## The daemon on a host

The daemon is socket-activated. systemd binds `/run/tks-speech/speech.sock` and starts the service
on the first connection; the service exits after `Speech:IdleMinutes` without a request and the
socket stays bound. The socket's filesystem permissions (`0660`, the deploying user's group) are the
whole access boundary.

```bash
./deploy/setup.sh     # once per host: asks for sudo, provisions the prefix, units and polkit grant, fetches the models
./deploy/deploy.sh    # every deploy: no sudo, no prompts
```

| Path | Holds |
|---|---|
| `/opt/tks-speech` | The published daemon. Replaced wholesale by every deploy. |
| `/var/lib/tks-speech/models` | The whisper and kokoro model files. Survive every deploy. |
| `/etc/tks-speech/tks-speech.env` | Operator overrides in `Speech__Key` form. Seeded once, never overwritten. |

`deploy/fetch-models.sh` is the single declaration of the model files: names, URLs and digests. It
adopts copies another speech daemon on the host already holds before it downloads anything, and it
is also the packaged `tks-speech-fetch-models` repair tool.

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

## A host that cannot speak

Synthesis is registered, not assumed. With no synthesiser registered nothing is loaded, nothing is
reported about speaking, and a surface that asks to synthesise is answered `Unavailable` — which the
protocol has always defined as "there is no model loaded to ask", an absence rather than a failure,
and which every client already reads that way. So recognition-only is an ordinary host rather than
a broken one, and it costs about a gigabyte less.
