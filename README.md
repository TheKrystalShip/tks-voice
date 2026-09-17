# tks-speech

A voice for a host: recognition and synthesis behind one unix socket, and the client that speaks
to it.

Two packages, and the split between them is the point.

| Package | What it is |
|---|---|
| `TheKrystalShip.Speech` | The wire contract and the client. What a surface consumes to listen or speak. No models, no natives. |
| `TheKrystalShip.Speech.Engine` | The daemon's working half: the socket server, the whisper recogniser, the Kokoro synthesiser. What a host embeds. |

## It belongs to neither product

A game-server manager wants a voice for the same reasons a film room does, and the socket in
between knows about neither. So anything that names a domain stays in the host that registers it:

- **Configuration vocabulary.** A host that describes its settings to a control panel does that on
  its own settings class and maps it onto `SpeechEngineOptions`, which carries no attributes.
- **Health.** The engine reports degradation through `ISpeechHealth`. Where that goes — a journal,
  a leaf lifecycle, a log line, nowhere — is the host's.
- **The socket path.** The client is told where to connect. Where a daemon puts its socket is a
  fact about the product that installs it, not about the protocol.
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

Synthesis is registered, not assumed. With `Synthesis` off nothing is loaded, nothing is reported
about speaking, and a surface that asks to synthesise is answered `Unavailable` — which the
protocol has always defined as "there is no model loaded to ask", an absence rather than a failure,
and which every client already reads that way. So recognition-only is an ordinary host rather than
a broken one, and it costs about a gigabyte less.
