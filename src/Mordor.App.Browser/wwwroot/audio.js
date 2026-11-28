// OpenDejenol's sound in a page: what SDL3 does for the PC build (AudioOut.cs), done with Web Audio.
// Each stream the game opens (the effects' WaveMix, the music's synthesizer) hands over its PCM in
// chunks (AudioOut.Browser.cs); each chunk becomes an AudioBufferSourceNode started exactly where
// the last one ends, so the chunks join without a gap. The context runs at 44.1 kHz where the
// browser allows it - the synthesizer's own rate - and a stream at another rate (the effects'
// 22050 Hz) is resampled here, linearly and across chunk edges, as SDL converts it on the PC.
//
// A browser starts sound only after the player has touched the page: the context is made (or
// resumed) on the first pointer or key press, and until then the streams queue a little and wait.

let ctx = null;
const streams = new Map();
const log = (m) => console.log('spike: audio: ' + m);

function context() {
    if (ctx) return ctx;
    try { ctx = new AudioContext({ sampleRate: 44100, latencyHint: 'interactive' }); }
    catch { ctx = new AudioContext({ latencyHint: 'interactive' }); }
    log(`context made, ${ctx.sampleRate} Hz, ${ctx.state}`);
    ctx.onstatechange = () => log('context ' + ctx.state);
    return ctx;
}

const gestures = ['pointerdown', 'pointerup', 'mousedown', 'keydown', 'touchend'];
function unlock() {
    const c = context();
    if (c.state === 'running') { release(); return; }
    c.resume().then(() => { if (c.state === 'running') release(); }, () => { });
}
function release() {
    for (const g of gestures) window.removeEventListener(g, unlock, true);
}
for (const g of gestures) window.addEventListener(g, unlock, true);

// A hidden page's timers run once a second at most, too seldom to keep the streams fed: the sound
// is held while the page is hidden (the streams wait, as they do before the first touch) and goes
// on where it was when the page is shown again.
let heldHidden = false;
document.addEventListener('visibilitychange', () => {
    if (!ctx) return;
    if (document.hidden && ctx.state === 'running') { heldHidden = true; ctx.suspend(); }
    else if (!document.hidden && heldHidden) { heldHidden = false; ctx.resume().catch(() => { }); }
});

/** The context's state, for the game's log: "none" until something made it. */
export function state() { return ctx ? ctx.state : 'none'; }

/** A stream of interleaved PCM: 32-bit float when isFloat, else 16-bit signed. */
export function open(id, channels, rate, isFloat) {
    streams.set(id, {
        channels, rate, isFloat,
        nextFrame: -1, pos: 0, last: new Float32Array(channels),
        sources: new Set(), pushed: 0, frames: 0, underruns: 0, nextReport: 0, peak: 0, heard: false,
    });
}

/** The stream stopped at once: what was queued is cut, as SDL_DestroyAudioStream drops its data. */
export function close(id) {
    const s = streams.get(id);
    if (!s) return;
    streams.delete(id);
    for (const node of s.sources) { try { node.stop(); } catch { } }
    s.sources.clear();
}

/** Seconds of the stream queued ahead of what is playing now. */
export function ahead(id) {
    const s = streams.get(id);
    if (!s || !ctx || s.nextFrame < 0) return 0;
    return s.nextFrame / ctx.sampleRate - ctx.currentTime;
}

/** The next chunk (a MemoryView over the game's bytes, copied here), queued; returns ahead(id). */
export function push(id, view) {
    const bytes = view.slice();
    const s = streams.get(id);
    if (!s) return 0;
    const c = context();
    const ch = s.channels;
    const samples = s.isFloat
        ? new Float32Array(bytes.buffer, bytes.byteOffset, bytes.byteLength >> 2)
        : new Int16Array(bytes.buffer, bytes.byteOffset, bytes.byteLength >> 1);
    const scale = s.isFloat ? 1 : 1 / 32768;
    const frames = Math.floor(samples.length / ch);
    if (frames === 0) return ahead(id);
    const planes = [];
    let peak = 0;
    for (let k = 0; k < ch; k++) {
        const p = new Float32Array(frames);
        for (let i = 0, j = k; i < frames; i++, j += ch) {
            const v = samples[j] * scale;
            p[i] = v;
            if (v > peak) peak = v; else if (-v > peak) peak = -v;
        }
        planes.push(p);
    }
    const out = resample(s, planes, frames, c.sampleRate);
    const outFrames = out[0].length;
    if (outFrames === 0) return ahead(id);
    const buffer = c.createBuffer(ch, outFrames, c.sampleRate);
    for (let k = 0; k < ch; k++) buffer.copyToChannel(out[k], k);

    // where it starts: right after the last chunk, or - the first time, or after the page fell
    // behind - a little after now
    const now = c.currentTime;
    if (s.nextFrame < 0 || s.nextFrame / c.sampleRate < now + 0.005) {
        if (s.nextFrame >= 0 && c.state === 'running') s.underruns++;
        s.nextFrame = Math.ceil((now + 0.03) * c.sampleRate);
    }
    const node = c.createBufferSource();
    node.buffer = buffer;
    node.connect(c.destination);
    node.start(s.nextFrame / c.sampleRate);
    s.sources.add(node);
    node.onended = () => { s.sources.delete(node); node.disconnect(); };
    s.nextFrame += outFrames;

    s.pushed++;
    if (peak > s.peak) s.peak = peak;
    if (!s.heard && peak > 0) { s.heard = true; log(`stream ${id}: first sound in buffer ${s.pushed}, peak ${peak.toFixed(3)}`); }
    s.frames += frames;
    if (s.pushed === 1)
        log(`stream ${id}: first buffer scheduled (${ch} ch, ${s.isFloat ? 'f32' : 's16'}, ${s.rate} Hz into ${c.sampleRate} Hz), context ${c.state}`);
    if (s.frames >= s.nextReport) {
        s.nextReport += s.rate * 10;
        if (s.pushed > 1)
            log(`stream ${id}: ${s.pushed} buffers scheduled, ${(s.frames / s.rate).toFixed(1)} s, ${(s.nextFrame / c.sampleRate - now).toFixed(3)} s ahead, peak ${s.peak.toFixed(3)}, ${s.underruns} underruns, context ${c.state}`);
        s.peak = 0;
    }
    return s.nextFrame / c.sampleRate - now;
}

/**
 * The planes at the context's rate: linear interpolation, carried across chunks (the last frame of
 * one chunk and the fractional position are kept), so a chunk edge is no different from any other
 * point in the stream.
 */
function resample(s, planes, frames, outRate) {
    if (s.rate === outRate) return planes;
    const step = s.rate / outRate;
    // positions run over [last, in[0], ..., in[frames-1]]: index 0 is the previous chunk's last frame
    const p0 = s.pos;
    const n = frames > p0 ? Math.ceil((frames - p0) / step) : 0;
    const out = [];
    for (let k = 0; k < planes.length; k++) {
        const src = planes[k], last = s.last[k], dst = new Float32Array(n);
        for (let m = 0; m < n; m++) {
            const p = p0 + m * step;
            let i = Math.floor(p);
            if (i > frames - 1) i = frames - 1;
            const f = p - i;
            const a = i === 0 ? last : src[i - 1];
            dst[m] = a + (src[i] - a) * f;
        }
        out.push(dst);
        s.last[k] = src[frames - 1];
    }
    s.pos = p0 + n * step - frames;
    return out;
}
