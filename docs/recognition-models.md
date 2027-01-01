# Recognition models

A host hears with one of two recognisers, chosen by `Speech:Recogniser`: Peel Listen 1 (`peel`, the default), a 65M-parameter
Zipformer transducer run through sherpa-onnx on the processor, or Whisper `small.en` (`whisper`, `ggml-small.en.bin`, about
244M parameters), run through Whisper.net on the card. This page records the recognisers weighed and why each fits or does
not, so the same question is not reopened from scratch.

## What a recogniser has to do here

- **Take a vocabulary.** Every read carries the host's names (servers, games, instances): whisper takes them as its prompt,
  Peel as hotwords read back by `SpokenVocabulary.Terms`. Names like `Ketchup` are recognised only because of it.
- **Answer short utterances quickly.** A turn is one utterance closed by a silence gap, usually under 3 s.
  Whisper answers in about 70 ms on the card, nearly flat with utterance length.
- **Share the card, or stay off it.** The model server is the card's resident reservation; whisper is a queued tenant of
  `tks-gpu` and fits in what is left (its file is 0.47 GB). Peel holds nothing on the card.
- **Load in-process from .NET.** The daemon is a single binary with no network access; whisper.cpp comes in through
  Whisper.net, sherpa-onnx through its C library, called by the places of its structures.

Whisper's known weakness is inventing words on noise, and a prompt makes it echo the prompt. The tuning that contains it
(no trigger phrase in a priming, `SpokenVocabulary.IsEchoOf`) holds well enough that recognition quality is not the
bottleneck of a spoken turn.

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
invented words, spoken commands carrying host names, and latency per utterance against whisper's 70 ms.

## Measured against whisper

`../tools/recognition-trial/` runs a candidate and whisper over the owner's own takes: short replies, commands with
game names, and sentences with pauses. Its `RESULTS.md` holds every run, its numbers and what each system got
wrong. The sections below draw on it.

## Parakeet Ultra (and v3, and Redux)

Sources: the model cards at `https://huggingface.co/moondream/parakeet-ultra` and
`https://huggingface.co/moondream/parakeet-redux`, and sherpa-onnx's source.

**What they are.** NVIDIA's Parakeet TDT 0.6B v3 trained further (Ultra) and cut to 1.58-bit weights (Redux), CC-BY-4.0,
25 languages including English and Spanish but not Catalan. sherpa-onnx, which has a C# API, decodes this model type
with hotwords; Ultra reaches it through a community int8 export.

**What was measured.** Ultra is as accurate as primed whisper on the owner's takes, with other mistakes ("Do it." as
"They were", "Make a backup." as "Like a backup?"). v3 is not: it drops short replies. On the card, through
Moondream's own runtime, Ultra answers in a 24 ms median against whisper's 69.

**Why it is neither recogniser.**

- **On the processor it is slow.** Through sherpa-onnx on hotrod's Ryzen 7 3800X, Ultra takes a 167 ms median on
  four threads and 297 ms on two. A long sentence takes up to 1.9 s on two threads, and so do 12 s of silence, since
  nothing in front of it drops what holds no speech.
- **On the card it is large.** It took some 2.1 GiB beside the resident model server, where whisper's file is
  0.47 GB, and Moondream's runtime is Python and torch, not a library the daemon loads.
- **Hotwords changed nothing.** Ultra's transcripts with the game names as hotwords were word for word the ones
  without; "Factorio" stayed "factorial" in one take of five, where primed whisper wrote every one right.

Redux's published speed needs Moondream's own runtime and AVX-512, which hotrod's processor lacks, and it does worse
than v3 in noise (9.04% against 6.72%, the vendor's figures).

Ultra is the candidate if whisper's accuracy becomes the problem and the card has room for it. Qwen3-ASR takes
hotwords in sherpa-onnx but needs a second model for timestamps.

## TinyASR

Sources: the model card at `https://huggingface.co/TelegramMessenger/TinyASR` and the library at
`https://github.com/dkaraush/tinyasr`.

**What it is.** A Zipformer-family transducer of about 60M parameters, in int4 packs of 30 to 38 MiB that each cover a
few languages (English ships with Russian and Ukrainian). It is Apache 2.0 and runs on the processor only, through a
Rust library with a C interface and Silero VAD built in. It offers a file mode and a live mode, and the live mode
reports an end-of-turn probability at each pause. It gives punctuation and word times. Biasing takes raw text or a
phrase list, fused into its beam search.

**What was measured.** It is fast on the processor: a 57 ms median on two threads, 49 ms on four. It makes more wrong
words than primed whisper (5.6% against 2.2%, 3.7% with the game names as phrases).

**Why it does not fit.**

- **"Stop." is lost.** Two of three takes of a lone "Stop." come back empty, in both modes and with the names given.
  Adding a second of silence after the word brings back one of the two. A recogniser that drops the word that
  interrupts a reply cannot carry a spoken turn.
- **Names need the phrases.** Without them, "Factorio" is written "factorial" in four of five takes. With them the
  names are right, but biasing works only through the beam, and the library drops a phrase that encodes to a single
  token.
- **Long utterances with pauses cost more.** A 5 s sentence with hesitations takes 190 to 260 ms on two threads,
  against whisper's near-flat time.
- **Integration.** Nothing for .NET exists. The crate builds a static library, so the daemon would need a shared
  build and bindings of its own.

What it would bring is recognition off the card (about 120 MiB of memory) and an end-of-turn head beside the words.
If whisper's place on the card becomes the problem, TinyASR is worth measuring again once short words survive its
VAD.

## Peel Listen 1, the default

Moving recognition off the card gives its memory back to the model server. Four small models were measured for it
(`../tools/recognition-trial/RESULTS.md`), and Peel Listen 1 came nearest to whisper: a Zipformer transducer from
BananaPeelLabs, Apache-2.0, in int8 files of 71 MB, with the names as hotwords.

In the daemon, on the owner's takes, it makes 3.3% wrong words against primed whisper's 2.2% and gets 47 of 54 exactly
right against 50, reads in a 43 ms median at the socket against whisper's 60, and holds nothing on the card. It writes
every lone "Stop.", every "Cancel." and every short reply; what it gets wrong is a word in a long sentence, "Who was
online?" once, and "factorial" in one take of five with the names given. Its scans of three-second windows are clean
where whisper's ran away into repeats, and it places a word before its sound, never after. A judged read waits for Smart
Turn either way.

How it is run:

- **sherpa-onnx with its own ONNX Runtime.** Its library asks for the symbols of the runtime it was built against by
  version, so it keeps that runtime beside it in `sherpa/`, apart from the daemon's.
- **Names for each read,** through `SherpaOnnxCreateOfflineStreamWithHotwords`, lower-cased and with digits spelled as
  words, as Peel's wrapper takes them.
- **Its text made as Peel's wrapper makes it:** the model writes lower case with marks for capitals and punctuation, and
  spoken numbers become digits (`to_digits`, ported with its tests).

**The other three measured for the processor fall short.**

- **Parakeet TDT 110M** (NVIDIA, CC-BY-4.0, sherpa-onnx's own int8 export) is as fast, with a 48 ms median, but makes
  6.3 to 7.8% wrong words. It writes "factorial" in four takes of five even with hotwords.
- **Kirinki-110M** (Feanor Labs), a fine-tune of that model, runs through its own runtime at 0.6 to 1.1 s a sentence
  on this processor, with 8.5% wrong words.
- **Moonshine v2 Small and Tiny** (MIT, their own runtime, with keyterms) write words that were not said, such as
  "Yeah", "Okay" or "you", in about a third of the short replies, and once turn "Stop." into "Yeah. Okay.".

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
