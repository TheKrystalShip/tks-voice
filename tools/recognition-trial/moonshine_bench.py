# Moonshine through its own runtime (moonshine-voice), whole clips.
# usage: moonshine_bench.py <tiny-streaming|small-streaming|...> [--keyterms <file>] [--option name=value]... <wav>...
import argparse, sys, time
import soundfile as sf
from moonshine_voice.download import get_model_for_language
from moonshine_voice.moonshine_api import string_to_model_arch
from moonshine_voice.transcriber import Transcriber

p = argparse.ArgumentParser()
p.add_argument('arch')
p.add_argument('--keyterms', help='one term per line; only the streaming models take them')
p.add_argument('--option', action='append', default=[], help='a C API option, name=value')
p.add_argument('wavs', nargs='+')
a = p.parse_args()

t0 = time.time()
path, arch = get_model_for_language('en', string_to_model_arch(a.arch))
options = dict(o.split('=', 1) for o in a.option)
tr = Transcriber(path, arch, options=options or None)
if a.keyterms:
    tr.set_keyterms([line.strip() for line in open(a.keyterms) if line.strip()])
print(f'load {time.time() - t0:.1f} s, {path}', file=sys.stderr)


def run(samples):
    return ' '.join(line.text.strip() for line in tr.transcribe_without_streaming(samples, 16000).lines).strip()


samples, _ = sf.read(a.wavs[0], dtype='float32')
run(samples.tolist())
for w in a.wavs:
    samples, rate = sf.read(w, dtype='float32')
    pcm = samples.tolist()
    best = 1e9
    for _ in range(3):
        t = time.perf_counter()
        text = run(pcm)
        best = min(best, 1e3 * (time.perf_counter() - t))
    print(f'{w.rsplit("/", 1)[1][:-4]}\t{len(samples) / rate:.2f}\t{best:.1f}\t{text}', flush=True)
