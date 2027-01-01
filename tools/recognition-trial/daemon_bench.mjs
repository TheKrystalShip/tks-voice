// The daemon's own recogniser, over its socket, timed at the socket.
//
//   node daemon_bench.mjs read   <socket> <terms, comma-separated> <wav>...   # name, seconds, best ms, text
//   node daemon_bench.mjs judge  <socket> <terms, comma-separated> <wav>...   # the same with Smart Turn's verdict
//   node daemon_bench.mjs scan   <socket> <wav>...                            # name, seconds, best ms, words with times
//   node daemon_bench.mjs status <socket>                                     # the daemon's status lines
//
// The terms are composed as the harness composes a conversation's live terms: each one a sentence of its own. Each clip
// is read in three rounds and the fastest kept. Rounds, not three in a row, because the daemon answers the same recording
// a second time from its last reading.
//
// The wire is TheKrystalShip.Voice's: a frame is a little-endian int32 payload length, one kind byte, then the payload,
// which opens with the request's uint32 id. Recognition takes 16 kHz mono 16-bit PCM.

import fs from "node:fs";
import net from "node:net";
import path from "node:path";

const KIND = { Transcribe: 3, Transcribed: 4, Status: 11, Reported: 12, Scan: 13, Scanned: 14, Judge: 15, Judged: 16 };
const ROUNDS = 3;

function ask(socket, kind, answer, body) {
  return new Promise((resolve, reject) => {
    const sock = net.connect(socket);
    const id = 1 + Math.floor(Math.random() * 0xfffffff);
    let held = Buffer.alloc(0);
    sock.on("error", reject);
    sock.on("close", () => reject(new Error("the daemon closed the connection without answering")));
    sock.on("data", (chunk) => {
      held = Buffer.concat([held, chunk]);
      if (held.length < 5) return;
      const length = held.readInt32LE(0);
      if (held.length < 5 + length) return;
      const payload = held.subarray(5, 5 + length);
      if (held[4] !== answer) return reject(new Error("the daemon answered kind " + held[4]));
      sock.removeAllListeners("close");
      sock.end();
      resolve(payload);
    });
    const payload = Buffer.concat([Buffer.alloc(4), body]);
    payload.writeUInt32LE(id, 0);
    const frame = Buffer.alloc(5 + payload.length);
    frame.writeInt32LE(payload.length, 0);
    frame[4] = kind;
    payload.copy(frame, 5);
    sock.write(frame);
  });
}

function pcmOf(file) {
  const b = fs.readFileSync(file);
  for (let i = 12; i + 8 <= b.length; ) {
    const n = b.readInt32LE(i + 4);
    if (b.toString("ascii", i, i + 4) === "data") return b.subarray(i + 8, i + 8 + n);
    i += 8 + n + (n & 1);
  }
  throw new Error(`no data chunk in ${file}`);
}

const composed = (terms) => terms.split(",").map((t) => t.trim()).filter(Boolean).map((t) => `${t}.`).join(" ");

function transcribeBody(vocabulary, pcm) {
  const words = Buffer.from(vocabulary, "utf8");
  const head = Buffer.alloc(5);
  head[0] = 0;                                   // waits for the recogniser
  head.writeInt32LE(words.length, 1);
  return Buffer.concat([head, words, pcm]);
}

function scanned(payload) {
  if (payload[4] !== 0) return { outcome: payload[4], text: "", tokens: [] };
  let at = 5;
  const text = () => { const n = payload.readInt32LE(at); at += 4; const s = payload.toString("utf8", at, at + n); at += n; return s; };
  const whole = text();
  const count = payload.readInt32LE(at); at += 4;
  const tokens = [];
  for (let i = 0; i < count; i++) {
    const start = payload.readInt32LE(at); const end = payload.readInt32LE(at + 4); at += 8;
    tokens.push({ text: text(), start, end });
  }
  return { outcome: 0, text: whole, tokens };
}

async function timed(fn) {
  const t = process.hrtime.bigint();
  const answer = await fn();
  return { answer, ms: Number(process.hrtime.bigint() - t) / 1e6 };
}

async function rounds(files, one) {
  const best = new Map();
  // The first pass after a load is not the ones after it. The last clip warms, so the first round does not begin with the
  // recording the daemon has just read.
  await one(files[files.length - 1]);
  for (let r = 0; r < ROUNDS; r++) {
    for (const file of files) {
      const { answer, ms } = await timed(() => one(file));
      const was = best.get(file);
      if (!was || ms < was.ms) best.set(file, { ms, answer });
    }
  }
  return best;
}

const [mode, socket, ...rest] = process.argv.slice(2);
const name = (file) => path.basename(file, ".wav");
const seconds = (file) => (pcmOf(file).length / 32000).toFixed(2);

if (mode === "status") {
  const payload = await ask(socket, KIND.Status, KIND.Reported, Buffer.alloc(0));
  process.stdout.write(payload.subarray(4).toString("utf8"));
} else if (mode === "read" || mode === "judge") {
  const [terms, ...files] = rest;
  const vocabulary = composed(terms);
  const kind = mode === "read" ? [KIND.Transcribe, KIND.Transcribed] : [KIND.Judge, KIND.Judged];
  const best = await rounds(files, (file) => ask(socket, kind[0], kind[1], transcribeBody(vocabulary, pcmOf(file))));
  for (const file of files) {
    const { ms, answer } = best.get(file);
    if (answer[4] !== 0) { console.log(`${name(file)}\t${seconds(file)}\t${ms.toFixed(1)}\t[outcome ${answer[4]}]`); continue; }
    if (mode === "read") {
      console.log(`${name(file)}\t${seconds(file)}\t${ms.toFixed(1)}\t${answer.subarray(5).toString("utf8").trim()}`);
    } else {
      const verdict = answer[5] === 1 ? answer.readFloatLE(6).toFixed(2) : "none";
      console.log(`${name(file)}\t${seconds(file)}\t${ms.toFixed(1)}\t${answer.subarray(10).toString("utf8").trim()}\t${verdict}`);
    }
  }
} else if (mode === "scan") {
  const best = await rounds(rest, (file) => ask(socket, KIND.Scan, KIND.Scanned, pcmOf(file)));
  for (const file of rest) {
    const { ms, answer } = best.get(file);
    const scan = scanned(answer);
    const words = scan.tokens.map((t) => `${t.text.trim()}@${t.start}-${t.end}`).join(" ");
    console.log(`${name(file)}\t${seconds(file)}\t${ms.toFixed(1)}\t${scan.text.trim()}\t${words}`);
  }
} else {
  console.error("usage: daemon_bench.mjs read|judge <socket> <terms> <wav>... | scan <socket> <wav>... | status <socket>");
  process.exit(2);
}
