# Results

Every recogniser run through this trial, newest first. "Wrong words" and "exact" come from `score.py` over the 54
takes meant for the assistant; times are the median and the slowest of those takes, best of three passes each.

## 2027-01-01: Peel Listen 1 in the daemon (daemon 4.0.0)

The daemon built from this repository, on hotrod, over its socket with `daemon_bench.mjs`: Peel in a daemon started by hand
on a socket of its own, whisper in the live one. The vocabulary was the game names composed as the harness composes live
terms (`Factorio. Valheim. …`). Times are at the socket, the fastest of three rounds.

| | Wrong words | Exact | Read, median | p90 | Judged read, median | Scan of 3 s |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Peel Listen 1 (71 MB, 2 threads) | 3.3% | 47/54 | 43 ms | 118 ms | 70 ms | 68-77 ms |
| whisper `small.en`, the same vocabulary | 7.0% | 43/54 | 60 ms | 95 ms | 68 ms | 60-149 ms |
| whisper `small.en` through the front (the entry below) | 2.2% | 50/54 | | | | |

- **Peel's transcripts are the reference's**, word for word, on all 55 takes: the daemon reads as Peel's wrapper does.
- **Whisper moves with its prompt; Peel does not.** With the game names as whisper's prompt it wrote "Nevermind" three
  times, "Makeup backup." and "Who's on the line?"; through the front, primed as the harness primes it, 2.2%.
- **A judged read waits for Smart Turn** (about 65 ms on two threads) whichever recogniser runs, so the two are even there.
  Smart Turn's verdicts were identical on every take.
- **Loading** is 500 ms for Peel and 160 ms for Smart Turn. The first read after a load takes about 100 ms of its own and
  the ones after it 40-64 ms, so there is no warm-up.
- **Scans.** On the lab's two three-second trigger windows whisper ran away into the phrase repeated to its token cap,
  ("Hey Gemma is there any updates for factorial? Hey Gemma…"), as its window remarks describe; Peel wrote each once.
  Peel places a word's start before its sound, never after: "Hey" at 400 ms against a voice onset at 940 ms, "Gemma" at
  800 against 1080, and in another take "Hey" at 1440 against 1860. `SpeechScan.StartOf` therefore cuts before a phrase,
  never into it, and no lead is applied.
- **The processor.** Judged reads took a 65 ms median with the daemon quiet and 66 ms while mesm-tts spoke without a
  pause; pinned to four cores, 80 and 74 ms. The two-thread default stays.
- **The card.** With Peel and mesm-tts the daemon held no ticket and no process on the card: the voice tenant's count of
  finished tickets stayed at 2058 across reads, judged reads and scans. On the live daemon the card went from 10395 MiB in
  use to 9554, and the broker's reservations from 11064 MiB to 10136, the model server's alone. With Kokoro on the card
  beside Peel the daemon's own peak was 866 MiB while it spoke for 20 s, which is that combination's `GpuBudgetMiB`.

Versions: daemon 4.0.0 with Voice 2.4.0, Engine 5.0.0, Engine.Sherpa 1.0.0 (sherpa-onnx 2.0.4 on its own ONNX Runtime
1.28.2), Engine.Whisper 1.0.0 (Whisper.net 1.9.6); Peel Listen 1 at `e0b0d515b74b`.

## 2027-01-01: processor-only candidates (Peel Listen 1, Parakeet 110M, Kirinki-110M, Moonshine v2)

The same host, recordings and whisper transcripts as the entry below. Every row runs on the processor alone. The
names are the game names in `hotwords.txt`: as hotwords through sherpa-onnx (lower-cased for Peel, as its wrapper does),
as keyterms for Moonshine.

| System | Names | Wrong words | Exact | Median | Slowest |
| --- | --- | ---: | ---: | ---: | ---: |
| whisper `small.en`, primed, on the card | primed | 2.2% | 50/54 | 69 ms | |
| Peel Listen 1, 71 MB, beam 4, 2 threads | hotwords | 3.3% | 47/54 | 40 ms | 259 ms |
| the same, 4 threads | hotwords | | | 35 ms | 198 ms |
| the same, 2 threads | none | 3.7% | 46/54 | 46 ms | 262 ms |
| Peel Listen 1, 46 MB, beam 4, 2 threads | hotwords | 4.1% | 46/54 | 43 ms | 295 ms |
| Parakeet TDT 0.6B 110M transducer, int8, greedy, 2 threads | none | 7.8% | 41/54 | 48 ms | 294 ms |
| the same, 4 threads | none | | | 42 ms | 217 ms |
| the same, beam 4, 2 threads | hotwords | 6.3% | 42/54 | 63 ms | 360 ms |
| Kirinki-110M v2, verbatim, 2 threads | none | 8.5% | 38/54 | 1,080 ms | 7,110 ms |
| the same, 4 threads | none | | | 559 ms | 3,653 ms |
| the same, clean (its editor and number formatting) | none | 9.3% | 38/54 | 1,079 ms | 7,122 ms |
| Moonshine v2 Small streaming, 2 cores | none | 11.9% | 29/54 | 121 ms | 498 ms |
| the same, 4 cores | none | | | 118 ms | 547 ms |
| the same, 2 cores | keyterms | 10.4% | 33/54 | 114 ms | 469 ms |
| Moonshine v2 Tiny streaming, 2 cores | none | 14.4% | 28/54 | 54 ms | 254 ms |
| the same, 2 cores | keyterms | 13.7% | 29/54 | 57 ms | 255 ms |

Moonshine's runtime takes no thread count for recognition, so its rows were pinned to cores with `taskset`. Kirinki
reports its kernels as `x86_64-avx2`, built here with `-march=native`; its published speeds are for ARM.

**What each got wrong:**

- Peel Listen 1, 71 MB with hotwords: "Do it." as "Do what the" once; "Factorio" as "factorial" in one of five takes
  (in both without hotwords); "Who's online?" as "Who was online?" once; a word dropped in two long sentences
  ("early", "drifting"). It wrote all three lone "Stop." takes, all three "Cancel." takes and every short reply. The
  46 MB build adds "Who was online?" twice and "then" for "and".
- Parakeet 110M: "factorial" in four of five takes, with hotwords too; "Cancel." as "Council.", "Make a backup." as
  "Like a backup?", "Restart it." as "We're started." and "Restarted.", "Valheim" as "Valhim" and "Velhim" without
  hotwords; "Terraria" as "Neteraria" or "Iteraria".
- Kirinki-110M: "factorial" in five of five; "Is anyone" as "Is any one" twice; "Project Zomboid" as "projects
  Omboy"; "Council.", "Like a backup?", "Restarted." twice.
- Moonshine v2, both sizes: words that were not said, before the speech or in place of it ("Yeah", "Okay", "you",
  "Mm") in about a third of the short replies; "Stop." once as "Yeah. Okay." (Small) and once as "So" (Tiny); "Stop
  the Terraria server." as "Stopped the Terraria server." in both takes; "factorial" too.

**The quiet room:** every system wrote nothing. Peel spent 259 ms on the 12 s of silence, Parakeet 110M 360 ms,
Moonshine 75 ms, Kirinki 7,110 ms. The other two takes not meant for the assistant were not run for these.

**Memory:** the whole process at its peak, Python included, one long sentence: Peel Listen 1 (71 MB) 249 MiB,
Parakeet 110M 326 MiB. Moonshine's models are 136 MB (Small) and 44 MB (Tiny) on disk.

Versions: sherpa-onnx 2.0.4; Peel Listen 1 `BananaPeelLabs/peel-listen-1` at `e0b0d515b74b`, with its own `bpe.vocab`;
Parakeet 110M from sherpa-onnx's `asr-models` release, `sherpa-onnx-nemo-parakeet_tdt_transducer_110m-en-36000-int8`,
with a `bpe.vocab` written from `lolrazh/parakeet-tdt_ctc-110m-ONNX`'s `spiece.model` at `0c22a0839f2c` (its 1,024
pieces match the export's tokens in order); Kirinki `FeanorLabs/Kirinki-110M` at `8ac5740cafdc`, `kirinki-110m-v2.kbin`,
runtime `Feanor-Labs/kirinki` at `cafd4191917b`; moonshine-voice 0.1.6 with its `quantized_26_11_02` models.

## 2027-01-01: TinyASR and Parakeet (Ultra and v3) against whisper

hotrod: Ryzen 7 3800X (AVX2, no AVX-512), RTX 3060 with the model server resident (9,554 MiB of 12,288 in use). No
service was stopped.

| System | Where | Wrong words | Exact | Median | Slowest |
| --- | --- | ---: | ---: | ---: | ---: |
| whisper `small.en`, primed, live route | card | 2.2% | 50/54 | 69 ms¹ | |
| Parakeet Ultra, Moondream's runtime | card | 3.0% | 49/54 | 24 ms | 39 ms |
| Parakeet Ultra, sherpa-onnx int8², greedy, 2 threads | processor | 2.2% | 50/54 | 297 ms | 1,870 ms |
| the same, 4 threads | processor | | | 167 ms | 1,008 ms |
| the same, 2 threads, hotwords | processor | 2.2%³ | 50/54 | 484 ms | 6,264 ms |
| Parakeet TDT 0.6B v3, sherpa-onnx int8⁴, greedy, 2 threads | processor | 4.4% | 46/54 | 157 ms | 925 ms |
| the same, hotwords | processor | 4.8% | 46/54 | 233 ms | 1,205 ms |
| TinyASR, beam 4, 2 threads | processor | 5.6% | 43/54 | 57 ms | 263 ms |
| the same, 1 thread | processor | | | 89 ms | 448 ms |
| the same, 4 threads | processor | | | 49 ms | 204 ms |
| the same, 2 threads, the game names as phrases | processor | 3.7% | 46/54 | 58 ms | 266 ms |
| TinyASR, greedy, 2 threads | processor | 6.3% | 42/54 | 49 ms | 254 ms |

1. Not timed in this run (the route crosses the network); the figure is whisper's finished sentence on hotrod from
   `../../docs/recognition-models.md`.
2. `erponce/sherpa-onnx-parakeet-ultra-tdt-0.6b-v3-int8`, a community export of `moondream/parakeet-ultra` at
   `73175eb`, weight-only `MatMulNBits`. It shares v3's `tokens.txt`, so hotwords used v3's `bpe.vocab`.
3. Word for word the same transcripts as without hotwords.
4. `csukuangfj/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8`.

**What each got wrong:**

- whisper: "Cancel." as "Council.", "Install a new" as "Install our new", "Valheim" as "Zalheim" once, "Restart it."
  as "Restarted." once.
- Parakeet Ultra (both runtimes): "Do it." as "They were", "Make a backup." as "Like a backup?", "Factorio" as
  "factorial" in one of five takes (with hotwords too), "Restart it." as "Restarted." once. On the card it also wrote
  "Who's online?" as "Who was online?".
- Parakeet v3: three short replies ("Do it.", "The first one.", "Go ahead.") come back empty, and with hotwords as
  "Yeah."; "factorial" in two of five takes, one with hotwords.
- TinyASR: two of three takes of a lone "Stop." come back empty, in file and live mode alike; "factorial" in four of
  five takes without the names, none with them; "Restarted." twice.

**The takes not meant for the assistant:** in the quiet room every system wrote nothing. Ultra spent 1,872 ms on the
12 s of silence through sherpa-onnx, which has no VAD, and 27 ms on the card. The other two takes hold real speech, so
they test no invented words: whisper repeats "I know, I know!" five times over the video, while Ultra and TinyASR
write shorter text.

**Ultra on the card** raised the card's use from 9,554 to 11,699 MiB while it ran (the process, the runtime's torch
included); whisper's file is 0.47 GB.

Versions: TinyASR `caecfc07cc1e` with `en-ru-uk.tzf` (library version 10), Rust 1.100.1; sherpa-onnx 2.0.4;
moondream 2.6.1 with kestrel 0.9.1, torch 2.16.0 and tokenizers 0.23.3 (kestrel 0.9.1 fails on tokenizers 1.x).
