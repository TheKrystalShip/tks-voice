# Recognition models

The recogniser is Whisper `small.en` (`ggml-small.en.bin`, about 244M parameters), run through Whisper.net
on the card. This page records the other recognisers weighed against it and why each does not fit, so the
same question is not reopened from scratch.

## What the recogniser has to do here

- **Take a vocabulary.** `SpeechRecogniser.Prime` hands whisper the host's names (servers, games,
  instances) as its prompt. Names like `Ketchup` are recognised only because of it.
- **Answer short utterances quickly.** A turn is one utterance closed by a silence gap, usually under 3 s.
  Whisper answers in about 200 ms on the card, nearly flat with utterance length.
- **Share the card.** The model server is the card's resident reservation; speech is a queued tenant of
  `tks-gpu` and fits in what is left (whisper's file is 0.47 GB).
- **Load in-process from .NET.** The daemon is a single native binary with no network access; whisper.cpp
  comes in through Whisper.net.

Whisper's known weakness is inventing words on noise, and a prompt makes it echo the prompt. The tuning
that contains it (no trigger phrase in a priming, `SpokenVocabulary.IsEchoOf`) holds well enough that
recognition quality is not the bottleneck of a spoken turn.

## Cohere Transcribe 2.0 (and Nano)

Source: the model card at `https://huggingface.co/CohereLabs/cohere-transcribe-2.0` and the technical
report at `https://github.com/Cohere-Labs/cohere-transcribe-2.0-tech-report`. All figures below are
Cohere's own; none were measured here.

**What it is.** A FastConformer encoder with a light Transformer decoder, Apache 2.0, in two sizes: 2B
(4.3 GB in bf16) and Nano (0.5B, about 0.9 GB). 14 languages, word timestamps (10 ms with the boundary
head, 80 ms from the CTC head), language detection, verbatim or clean transcripts, forced alignment.
Runs through `transformers`, vLLM, or community GGUF builds through CrispASR.

**Where it is stronger.**

| | Open ASR Leaderboard, English avg WER (9 sets) | HushBench, clips with output on non-speech |
| --- | ---: | ---: |
| cohere-transcribe-2.0 | 4.97% | 0.00% |
| cohere-transcribe-2.0-nano | 5.77% | 0.61% |
| whisper-large-v3-turbo | 5.65% | 2.58% |
| whisper-large-v3 | 8.24% | 32.63% |

`small.en` is not in Cohere's tables; it is weaker than large-v3. The non-speech result is the one that
bears on this daemon, because inventing words on noise is whisper's failure mode here.

**Why it does not fit.**

- **No prompt and no custom vocabulary.** Conditioning is only the language and the transcript mode, so
  the host's names cannot be primed. That breaks the requirement this daemon depends on most.
- **Short clips.** Automatic language detection degrades under about 3 s, which is most utterances; the
  language would always be passed as `en`.
- **No Catalan.** English and Spanish are covered; Catalan is not.
- **Size.** The 2B model does not fit beside the resident model server on a 12 GB card. Nano roughly
  doubles whisper's footprint.
- **Integration.** Whisper.net does not run it. It needs either native bindings over CrispASR's GGUF
  runtime or a Python or vLLM sidecar, both outside the daemon's single-binary, no-network shape.
- **No streaming.** The model transcribes whole clips. This costs nothing here, since utterances are
  closed by a silence gap, but it removes nothing from the list above either.

If a later release adds vocabulary conditioning, Nano is the size worth measuring: noise clips for
invented words, spoken commands carrying host names, and latency per utterance against whisper's 200 ms.

## Parakeet Ultra (and Redux)

Sources: the model cards at `https://huggingface.co/moondream/parakeet-ultra` and
`https://huggingface.co/moondream/parakeet-redux`, and sherpa-onnx's source. All figures are the vendor's; none were
measured here, and neither card compares with `small.en`.

**What they are.** NVIDIA's Parakeet TDT 0.6B v3 trained further (Ultra) and cut to 1.58-bit weights (Redux), CC-BY-4.0,
25 languages including English and Spanish but not Catalan.

**Where Ultra is strong.** It meets this daemon's requirements on paper. sherpa-onnx has a C# API and an int8 export
(487 MB), decodes this model type with hotwords and returns token timestamps. Its card reports 9.77% WER on AMI against
10.86% for v3, and 5.82% against 6.72% in background noise. On the processor it would use no video memory.

**Why whisper stays.** Whisper hears the owner accurately and quickly, and nothing published shows Ultra doing better here:

- **Speed on this processor is unknown.** The vendor's sherpa-onnx figure is for v3 on a Zen 5 server with AVX-512.
- **Hotwords are not a prompt.** They boost words in a beam search, which costs time and can put a name where none was said.
- **Words invented on silence and noise** are not reported.
- **Hotwords for each utterance** are in sherpa-onnx's C API and not in its C# wrapper.

Redux's published speed needs Moondream's own runtime and AVX-512, and it does worse than v3 in noise (9.04%).

If whisper's accuracy or its video memory becomes a problem, Ultra on the processor is the one to measure first.
Qwen3-ASR takes hotwords in sherpa-onnx but needs a second model for timestamps.

## What makes whisper faster here, measured

Measured through whisper.cpp's C interface on an RTX 3080 Ti under Windows: 71 LibriSpeech recordings of 1.6 to 15 s (read aloud, clean), 16 spoken commands with
host names, and 16 clips of noise. Wrong words are counted against the transcripts as they are spelled, so "Mr." for "mister" counts, for every row alike.

**Where a pass spends its time** (`small.en`): 74% writing the words, about 3 ms for each token; 14% encoding the audio, 13 ms for the whole 30 s window; 8% choosing tokens and 4% the
spectrogram, both on the processor. On a phone or a processor the encoder dominates, which is what most advice is written for.

| Changed | Median | Wrong words | |
| --- | ---: | ---: | --- |
| Whisper.net 1.9.1 (whisper.cpp 1.8.5), flash attention | 103 ms | 5.5% | |
| the state kept between passes | 93 ms | 5.5% | Whisper.net makes and frees it for each pass; `WhisperModel` keeps it |
| and whisper.cpp 1.9.6 | 88-93 ms | 5.2% | flash attention no longer attends to padding (whisper.cpp #4127) |
| the window cut to the clip's length + 128 | 81 ms | 15.8% | 7.0% with 1.9.6; now and then a pass of 2 to 5 s |
| no flash attention | +45% | | |
| `small.en` in q8 | +21% | | |
| no timestamps, one segment, more threads | the same | | |
| `base.en` | 65 ms | 9.7% | |
| `distil-small.en` | 54 ms | 6.1% | takes no names from the prompt: 7 of 16 commands right, against 15 |
| `large-v3-turbo` q5 | 96 ms | 4.1% | |
| `large-v3-turbo` retrained for short windows (`acft`, q8), length + 128 | 61 ms | 4.3% | 14 of 16 commands; about 370 MiB more on the card |

**Why the retrained turbo is not the recogniser.** On noise it writes "Thank you." and "The", where `small.en` writes a note such as `[BLANK_AUDIO]`, which is taken out. Its no-speech
probability reads 0.00 for noise and speech alike, so it does not tell them apart. It also needs the temperature fallback off, or a lone "Stop." comes back many times over.

**Handing the decoder the words two looks agree on** takes a look at an unfinished sentence from 74 to 41 ms, and keeps early mistakes: 19% wrong words.

**A card that has idled for 1.5 s adds about 65 ms** to the next pass, whichever the model.
