# usage: sherpa_bench.py <model dir> <bpe.vocab> <threads> <greedy|beam> <hotwords file or -> <provider> <wav>...
import sys, time, soundfile as sf, sherpa_onnx as so
d, vocab, th, method, hw, prov, wavs = sys.argv[1], sys.argv[2], int(sys.argv[3]), sys.argv[4], sys.argv[5], sys.argv[6], sys.argv[7:]
kw = dict(encoder=f'{d}/encoder.int8.onnx', decoder=f'{d}/decoder.int8.onnx', joiner=f'{d}/joiner.int8.onnx',
          tokens=f'{d}/tokens.txt', num_threads=th, feature_dim=128, model_type='nemo_transducer', provider=prov,
          decoding_method='modified_beam_search' if method == 'beam' else 'greedy_search')
if hw != '-':
    kw.update(hotwords_file=hw, hotwords_score=1.5, modeling_unit='bpe', bpe_vocab=vocab)
t0 = time.time(); r = so.OfflineRecognizer.from_transducer(**kw); print(f'load {1e3*(time.time()-t0):.0f} ms', file=sys.stderr)
def run(a, sr):
    s = r.create_stream(); s.accept_waveform(sr, a); r.decode_stream(s); return s.result.text
a, sr = sf.read(wavs[0], dtype='float32'); run(a, sr)
for w in wavs:
    a, sr = sf.read(w, dtype='float32')
    best = 1e9
    for _ in range(3):
        t = time.perf_counter(); text = run(a, sr); best = min(best, 1e3 * (time.perf_counter() - t))
    name = w.rsplit('/', 1)[1][:-4]
    print(f'{name}\t{len(a)/sr:.2f}\t{best:.1f}\t{text.strip()}', flush=True)
