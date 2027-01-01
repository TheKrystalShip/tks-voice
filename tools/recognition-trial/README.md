# Recognition trial

The side-by-side a new recogniser gets before it is weighed against whisper in `../../docs/recognition-models.md`.
Every run and its numbers go into `RESULTS.md`, so a side already measured is not run again.

## The recordings

The owner's takes from the hands-free lab, `~/build/hands-free-lab/recordings/heisen/*.wav` on hotrod, with their text
in `~/build/hands-free-lab/recorder/script.json`. They are the owner's voice: they stay on hotrod and out of every
repository, and so do the transcripts made from them. `talk-to-someone`, `video-nearby` and `quiet-room` are the takes
not meant for the assistant; the scorer leaves them out, and they are read by eye.

## The scripts

Each one prints `name<TAB>seconds<TAB>best of three, ms<TAB>text` for every WAV, after one warm-up pass.

- `whisper_route.sh <wav>...`: the live `/speech/transcribe` route, primed as it is in use (prints `name<TAB>text`).
- `daemon_bench.mjs read|judge <socket> <terms> <wav>...`, `scan <socket> <wav>...`, `status <socket>`: the daemon's
  own recogniser over its socket, timed there, the terms composed as the harness composes live terms. Each clip is read
  in three rounds and the fastest kept. A candidate in the daemon is measured on a daemon started by hand on a socket of
  its own (`Speech__Recogniser=…`, `Speech__SocketPath=…`, `Speech__IdleMinutes=0`), so the live one is not touched.
- `tinyasr/`: TinyASR's file mode (`bench <models> <threads> <beam> <phrases|-> <wav>...`) and its live mode
  (`live <models> <threads> <phrases|-> <wav>...`, which times `finish` and prints the end-of-turn probabilities). It
  builds against a checkout of `https://github.com/dkaraush/tinyasr` in `tinyasr/vendor/tinyasr`, with
  `en-ru-uk.tzf` and `silero_vad.onnx` unpacked from its `models/` into the models directory.
- `sherpa_bench.py --model <dir> [--type nemo_transducer|transducer] [--feature-dim 128|80] [--threads N] [--beam]
  [--hotwords <file> --bpe-vocab <file> [--hotwords-score S]] [--marks] <wav>...`: a transducer through sherpa-onnx,
  int8. NeMo's Parakeets are `nemo_transducer` (0.6B models take 128 features, the 110M takes 80), Zipformers such as
  Peel Listen 1 are `transducer` with 80. Hotwords need the model's `bpe.vocab` and turn on modified beam search.
  `--marks` turns written marks (`<cap>`, `<.>`) into casing and punctuation, as Peel Listen's wrapper does.
  `hotwords.txt` holds the game names, `hotwords-lower.txt` the same in lower case for a model that writes lower case.
- `kirinki_bench.py <libkirinki.so> <kirinki-110m-v2.kbin> <threads> <verbatim|clean> <wav>...`: Kirinki-110M through
  its C++ runtime, built from `https://github.com/Feanor-Labs/kirinki` (`cpp/`, the library target; its CLI does not
  build with `-march=native`).
- `moonshine_bench.py <tiny-streaming|small-streaming|...> [--keyterms <file>] <wav>...`: Moonshine through its own
  runtime, which downloads the model into `~/.cache/moonshine_voice`. It takes no thread count, so run it under
  `taskset -c`.
- `photon_bench.py <cuda|cpu> <wav>...`: Parakeet Ultra through Moondream's own runtime.
- `score.py <script.json> <name>=<file.tsv>:<text column>...`: wrong words and exact transcripts per system, then each
  take one of them got wrong. Case, punctuation and the fillers "um", "uh" and "hmm" are not counted.

The Python scripts run in a venv of their own (`python3 -m venv venv && venv/bin/pip install sherpa-onnx soundfile
huggingface_hub moondream 'tokenizers<1' moonshine-voice`), with `python -I`.
