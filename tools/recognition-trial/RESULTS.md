# Results

Every recogniser run through this trial, newest first. "Wrong words" and "exact" come from `score.py` over the 54
takes meant for the assistant; times are the median and the slowest of those takes, best of three passes each.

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
