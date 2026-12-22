# Synthesis models

Why mesm-tts speaks, and what it was weighed against. Measured on a Ryzen 7 3800X and an RTX 3060 in ordinary use,
over sentences of real assistant replies (median 83 characters), each a whole sentence unless it says otherwise.

| | Kokoro-82M | NeuTTS Mini 1 | Paradee-8M v1.3 int8 | mesm-tts Heart v2g |
|---|---|---|---|---|
| Runs on | the card | 4 threads | 1 thread | 1 thread |
| First audio, median | 226 ms streamed | 62 ms streamed | 202 ms | 39 ms |
| Whole sentence, median | 367 ms | about 530 ms | 202 ms | 40 ms |
| Processor time per second of audio | about 0.11 s | 0.42 s | 0.032 s | 0.006 s |
| Weights | 325 MB | 79 MB | 8.5 MB | 2.3 MB |
| Words whisper small.en misheard | 1.3% | 1.5% | 1.0% | 1.1% |
| Licence | Apache-2.0 | NeuTTS Open License 1.1 | Apache-2.0 | Apache-2.0 |

- **mesm-tts Heart v2g speaks.** It is trained to sound like Kokoro's `af_heart`, and the owner could not tell the two
  apart. It has no other voice.
- **Kokoro stays available** for its other voices. On a processor it takes several seconds for each second of audio.
- **NeuTTS Mini 1 is the one that clones a voice**, from a few seconds of a recording and its transcript. It speaks nine
  languages. Its weights are behind a licence each user accepts, and its runtime reports usage unless
  `NEUTTS_TELEMETRY=0`.
- **The phonemes do not depend on Python.** mesm-tts was trained on misaki's. KokoroSharp's agree with them to 90% or
  better on every sentence measured, and whisper mishears no more words with them.
