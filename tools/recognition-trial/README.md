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
- `tinyasr/`: TinyASR's file mode (`bench <models> <threads> <beam> <phrases|-> <wav>...`) and its live mode
  (`live <models> <threads> <phrases|-> <wav>...`, which times `finish` and prints the end-of-turn probabilities). It
  builds against a checkout of `https://github.com/dkaraush/tinyasr` in `tinyasr/vendor/tinyasr`, with
  `en-ru-uk.tzf` and `silero_vad.onnx` unpacked from its `models/` into the models directory.
- `sherpa_bench.py <model dir> <bpe.vocab> <threads> <greedy|beam> <hotwords file|-> <cpu|cuda> <wav>...`: a NeMo
  transducer through sherpa-onnx, int8. `beam` is modified beam search; `hotwords.txt` holds the game names.
- `photon_bench.py <cuda|cpu> <wav>...`: Parakeet Ultra through Moondream's own runtime.
- `score.py <script.json> <name>=<file.tsv>:<text column>...`: wrong words and exact transcripts per system, then each
  take one of them got wrong. Case, punctuation and the fillers "um", "uh" and "hmm" are not counted.

The Python scripts run in a venv of their own (`python3 -m venv venv && venv/bin/pip install sherpa-onnx soundfile
huggingface_hub moondream 'tokenizers<1'`), with `python -I`.
