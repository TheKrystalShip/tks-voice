// usage: bench <models dir> <threads> <beam> <phrases comma-sep or -> <wav>...
use std::time::Instant;
fn read_wav(p: &str) -> Vec<f32> {
    let b = std::fs::read(p).unwrap();
    // find "data" chunk
    let mut i = 12;
    while i + 8 <= b.len() {
        let id = &b[i..i + 4];
        let n = u32::from_le_bytes(b[i + 4..i + 8].try_into().unwrap()) as usize;
        if id == b"data" {
            return b[i + 8..(i + 8 + n).min(b.len())].chunks_exact(2).map(|c| i16::from_le_bytes([c[0], c[1]]) as f32 / 32768.0).collect();
        }
        i += 8 + n + (n & 1);
    }
    panic!("no data chunk in {p}");
}
fn main() {
    let a: Vec<String> = std::env::args().collect();
    let dir = &a[1];
    let threads: usize = a[2].parse().unwrap();
    let beam: usize = a[3].parse().unwrap();
    let phrases: Vec<&str> = if a[4] == "-" { vec![] } else { a[4].split(',').collect() };
    let t0 = Instant::now();
    let mut m = tinyasr::Models::load_file(format!("{dir}/en-ru-uk.tzf"), format!("{dir}/silero_vad.onnx")).unwrap();
    m.set_threads(threads);
    eprintln!("load {:.0} ms", t0.elapsed().as_secs_f64() * 1e3);
    // warm-up
    { let pcm = read_wav(&a[5]); let mut t = tinyasr::Transcription::new(&m, "en", beam).unwrap(); t.push(&pcm); t.finish(); for _ in t.by_ref() {} }
    for p in &a[5..] {
        let pcm = read_wav(p);
        let dur = pcm.len() as f64 / 16000.0;
        let mut best = f64::MAX;
        let mut text = String::new();
        for _ in 0..3 {
            let s = Instant::now();
            let mut t = tinyasr::Transcription::new(&m, "en", beam).unwrap();
            if !phrases.is_empty() { t.set_context_phrases(&phrases, 0.0); }
            t.push(&pcm);
            t.finish();
            let mut words = Vec::new();
            for piece in t.by_ref() { words.extend(piece); }
            let ms = s.elapsed().as_secs_f64() * 1e3;
            if ms < best { best = ms; }
            text = words.iter().map(|w| if w.join { w.text.clone() } else { format!(" {}", w.text) }).collect::<String>().trim().to_string();
        }
        let name = std::path::Path::new(p).file_stem().unwrap().to_string_lossy();
        println!("{name}\t{dur:.2}\t{best:.1}\t{text}");
    }
}
