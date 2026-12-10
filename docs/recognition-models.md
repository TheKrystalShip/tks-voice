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
