# A transducer through sherpa-onnx, int8 files named encoder/decoder/joiner.int8.onnx and tokens.txt.
# usage: sherpa_bench.py --model <dir> [--type nemo_transducer|transducer] [--feature-dim 128|80] [--threads N]
#                        [--beam] [--hotwords <file> --bpe-vocab <file> [--hotwords-score S]] [--provider cpu]
#                        [--marks] <wav>...
# --marks turns a model's written marks into casing and punctuation, as Peel Listen's own wrapper does.
import argparse, re, sys, time
import sherpa_onnx as so
import soundfile as sf

p = argparse.ArgumentParser()
p.add_argument('--model', required=True)
p.add_argument('--type', default='nemo_transducer')
p.add_argument('--feature-dim', type=int, default=128)
p.add_argument('--threads', type=int, default=2)
p.add_argument('--beam', action='store_true', help='modified beam search; hotwords turn it on')
p.add_argument('--hotwords')
p.add_argument('--bpe-vocab')
p.add_argument('--hotwords-score', type=float, default=1.5)
p.add_argument('--provider', default='cpu')
p.add_argument('--marks', action='store_true')
p.add_argument('wavs', nargs='+')
a = p.parse_args()

d = a.model
kw = dict(encoder=f'{d}/encoder.int8.onnx', decoder=f'{d}/decoder.int8.onnx', joiner=f'{d}/joiner.int8.onnx',
          tokens=f'{d}/tokens.txt', num_threads=a.threads, feature_dim=a.feature_dim, model_type=a.type,
          provider=a.provider,
          decoding_method='modified_beam_search' if a.beam or a.hotwords else 'greedy_search')
if a.hotwords:
    kw.update(hotwords_file=a.hotwords, hotwords_score=a.hotwords_score, modeling_unit='bpe', bpe_vocab=a.bpe_vocab)
t0 = time.time()
r = so.OfflineRecognizer.from_transducer(**kw)
print(f'load {1e3 * (time.time() - t0):.0f} ms', file=sys.stderr)


def marks(text):
    out = []
    for w in re.sub(r"(<[^<> ]+>)", r" \1 ", text).split():
        if w == "<cap>" and out:
            out[-1] = re.sub(r"[a-z]", lambda m: m[0].upper(), out[-1], count=1)
        elif w == "<upp>" and out:
            out[-1] = out[-1].upper()
        elif w in ("<.>", "<,>", "<?>"):
            if out:
                out[-1] += w[1]
        elif w not in ("<unk>", "<cap>", "<upp>"):
            out.append(w)
    return " ".join(out)


def run(samples, rate):
    s = r.create_stream()
    s.accept_waveform(rate, samples)
    r.decode_stream(s)
    return marks(s.result.text) if a.marks else s.result.text


samples, rate = sf.read(a.wavs[0], dtype='float32')
run(samples, rate)
for w in a.wavs:
    samples, rate = sf.read(w, dtype='float32')
    best = 1e9
    for _ in range(3):
        t = time.perf_counter()
        text = run(samples, rate)
        best = min(best, 1e3 * (time.perf_counter() - t))
    print(f'{w.rsplit("/", 1)[1][:-4]}\t{len(samples) / rate:.2f}\t{best:.1f}\t{text.strip()}', flush=True)
