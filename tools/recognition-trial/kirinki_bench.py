# Kirinki-110M through its own C++ runtime (libkirinki.so from github.com/Feanor-Labs/kirinki, cpp/), one handle.
# usage: kirinki_bench.py <libkirinki.so> <kirinki-110m-v2.kbin> <threads> <verbatim|clean> <wav>...
import ctypes as C, sys, time
import soundfile as sf

lib_path, kbin, threads, mode, wavs = sys.argv[1], sys.argv[2], int(sys.argv[3]), sys.argv[4], sys.argv[5:]


class Config(C.Structure):
    _fields_ = [('struct_size', C.c_uint32), ('profile', C.c_int), ('num_threads', C.c_int32),
                ('use_mmap', C.c_uint32), ('big_core_affinity', C.c_uint32), ('verify_checksum', C.c_uint32),
                ('load_edit_model', C.c_uint32), ('delete_threshold', C.c_float), ('apply_itn', C.c_uint32),
                ('isa_override_mask', C.c_uint32)]


class Options(C.Structure):
    _fields_ = [('struct_size', C.c_uint32), ('mode', C.c_int), ('delete_threshold', C.c_float),
                ('apply_itn', C.c_int32), ('return_token_ids', C.c_uint32)]


class Timings(C.Structure):
    _fields_ = [(n, C.c_double) for n in ('mel_ms', 'encoder_ms', 'decoder_ms', 'edit_ms', 'itn_ms', 'total_ms')]


class Result(C.Structure):
    _fields_ = [('text', C.c_void_p), ('raw_text', C.c_void_p), ('language', C.c_int), ('mode', C.c_int),
                ('audio_duration_sec', C.c_double), ('timings', Timings), ('num_chunks', C.c_int32),
                ('token_ids', C.c_void_p), ('num_token_ids', C.c_size_t)]


class Isa(C.Structure):
    _fields_ = [('struct_size', C.c_uint32), ('compiled', C.c_uint32), ('detected', C.c_uint32),
                ('active', C.c_uint32), ('cores_total', C.c_uint32), ('cores_perf', C.c_uint32),
                ('isa_name', C.c_char_p)]


lib = C.CDLL(lib_path)
lib.kirinki_last_error.restype = C.c_char_p
isa = Isa(struct_size=C.sizeof(Isa))
lib.kirinki_isa_info(C.byref(isa))
clean = mode == 'clean'
cfg = Config(C.sizeof(Config), 0, threads, 1, 0, 0, 1 if clean else 0, 0.0, 1 if clean else 0, 0)
handle = C.c_void_p()
t0 = time.time()
if lib.kirinki_110m_open(kbin.encode(), C.byref(cfg), C.byref(handle)) != 0:
    sys.exit(f'open: {lib.kirinki_last_error().decode()}')
print(f'load {1e3 * (time.time() - t0):.0f} ms, isa {isa.isa_name.decode()}', file=sys.stderr)
opts = Options(C.sizeof(Options), 0 if clean else 1, 0.0, 1 if clean else 0, 0)


def run(pcm):
    res = Result()
    if lib.kirinki_110m_transcribe_f32(handle, pcm, len(pcm), C.byref(opts), C.byref(res)) != 0:
        sys.exit(f'transcribe: {lib.kirinki_last_error().decode()}')
    text = C.string_at(res.text).decode() if res.text else ''
    lib.kirinki_result_free(C.byref(res))
    return text


samples, _ = sf.read(wavs[0], dtype='float32')
run((C.c_float * len(samples))(*samples))
for w in wavs:
    samples, rate = sf.read(w, dtype='float32')
    pcm = (C.c_float * len(samples))(*samples)
    best = 1e9
    for _ in range(3):
        t = time.perf_counter()
        text = run(pcm)
        best = min(best, 1e3 * (time.perf_counter() - t))
    print(f'{w.rsplit("/", 1)[1][:-4]}\t{len(samples) / rate:.2f}\t{best:.1f}\t{text.strip()}', flush=True)
