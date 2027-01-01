# usage: score.py <script.json> <name>=<file.tsv>:<text column>...
# Wrong words and exact transcripts against the script's text, then every take some system got wrong.
import json, re, sys
ref = {}
for g in json.load(open(sys.argv[1])):
    for i in g['items']:
        ref[i['id']] = i.get('say', '')
NUM = {'twenty': '20'}
def norm(s):
    s = re.sub(r'\[[^\]]*\]', ' ', s.lower())
    s = s.replace("'", "").replace('-', ' ')
    s = re.sub(r'[^a-z0-9 ]', ' ', s)
    w = [NUM.get(x, x) for x in s.split()]
    return [x for x in w if x not in ('um', 'uh', 'hmm', 'mm', 'ah', 'er')]
def ed(a, b):
    d = list(range(len(b) + 1))
    for i in range(1, len(a) + 1):
        p, d[0] = d[0], i
        for j in range(1, len(b) + 1):
            p, d[j] = d[j], min(d[j] + 1, d[j - 1] + 1, p + (a[i - 1] != b[j - 1]))
    return d[len(b)]
def load(path, col):
    out = {}
    for line in open(path):
        f = line.rstrip('\n').split('\t')
        out[f[0]] = f[col] if len(f) > col else ''
    return out
skip = ('talk-to-someone', 'video-nearby', 'quiet-room')
systems = [(a.split('=')[0], a.split('=')[1]) for a in sys.argv[2:]]
tables = {}
for name, spec in systems:
    path, col = spec.split(':')
    tables[name] = load(path, int(col))
keys = sorted(k for k in tables[systems[0][0]] if not k.startswith(skip))
for name, _ in systems:
    e = n = exact = 0
    for k in keys:
        r = norm(ref[k.rsplit('-', 1)[0]]); h = norm(tables[name].get(k, ''))
        e += ed(r, h); n += len(r); exact += (r == h)
    print(f'{name:10} WER {100*e/n:5.1f}%  exact {exact}/{len(keys)}')
print()
for k in keys:
    hs = [norm(tables[nm].get(k, '')) for nm, _ in systems]
    r = norm(ref[k.rsplit('-', 1)[0]])
    if any(h != r for h in hs):
        print(k, '| ref:', ' '.join(r))
        for (nm, _), h in zip(systems, hs):
            if h != r: print('   ', nm, ':', tables[nm].get(k, ''))
