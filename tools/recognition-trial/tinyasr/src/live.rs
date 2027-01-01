// usage: live <models dir> <threads> <phrases or -> <wav>...
// Feeds the clip in 20 ms chunks at full speed, then times finish(): what remains after the last sample.
use std::time::Instant;
fn read_wav(p: &str) -> Vec<f32> {
    let b = std::fs::read(p).unwrap();
    let mut i = 12;
    while i + 8 <= b.len() {
        let n = u32::from_le_bytes(b[i + 4..i + 8].try_into().unwrap()) as usize;
        if &b[i..i + 4] == b"data" {
            return b[i + 8..(i + 8 + n).min(b.len())].chunks_exact(2).map(|c| i16::from_le_bytes([c[0], c[1]]) as f32 / 32768.0).collect();
        }
        i += 8 + n + (n & 1);
    }
    panic!()
}
fn words(w: &[tinyasr::Word]) -> String { w.iter().map(|w| w.text.as_str()).collect::<Vec<_>>().join(" ") }
fn main() {
    let a: Vec<String> = std::env::args().collect();
    let mut m = tinyasr::Models::load_file(format!("{}/en-ru-uk.tzf", a[1]), format!("{}/silero_vad.onnx", a[1])).unwrap();
    m.set_threads(a[2].parse().unwrap());
    let phrases: Vec<&str> = if a[3] == "-" { vec![] } else { a[3].split(',').collect() };
    for p in &a[4..] {
        let pcm = read_wav(p);
        let mut s = tinyasr::Session::new(&m, "en", tinyasr::Options::default()).unwrap();
        if !phrases.is_empty() { s.set_context_phrases(&phrases, 0.0); }
        let mut commit = String::new();
        let mut eous = Vec::new();
        let mut push_max = 0f64;
        for c in pcm.chunks(320) {
            let t = Instant::now();
            for e in s.push(c) {
                match e { tinyasr::Event::Commit(w) => { commit.push_str(&words(&w)); commit.push(' '); }
                          tinyasr::Event::Eou { at, p } => eous.push(format!("{at:.2}:{p:.2}")), _ => {} }
            }
            push_max = push_max.max(t.elapsed().as_secs_f64() * 1e3);
        }
        let t = Instant::now();
        for e in s.finish() {
            match e { tinyasr::Event::Commit(w) | tinyasr::Event::Replace(w) => { commit.push_str(&words(&w)); commit.push(' '); }
                      tinyasr::Event::Eou { at, p } => eous.push(format!("{at:.2}:{p:.2}")), _ => {} }
        }
        let fin = t.elapsed().as_secs_f64() * 1e3;
        let name = std::path::Path::new(p).file_stem().unwrap().to_string_lossy();
        println!("{name}\t{:.2}\tfinish {fin:.1} ms\tmax push {push_max:.1} ms\t{}\teou {}", pcm.len() as f64 / 16000.0, commit.trim(), eous.join(" "));
    }
}
