# usage: photon_bench.py <device> <wav>...
import sys, time, moondream as md
dev, wavs = sys.argv[1], sys.argv[2:]
t0 = time.time()
with md.photon("moondream/parakeet-ultra", device=dev) as speech:
    print(f'load {time.time()-t0:.1f} s', file=sys.stderr)
    speech.transcribe(audio=wavs[0])
    for w in wavs:
        best = 1e9
        for _ in range(3):
            t = time.perf_counter(); text = speech.transcribe(audio=w)["text"]; best = min(best, 1e3 * (time.perf_counter() - t))
        import soundfile as sf
        print(f'{w.rsplit("/",1)[1][:-4]}\t{sf.info(w).duration:.2f}\t{best:.1f}\t{text.strip()}', flush=True)
