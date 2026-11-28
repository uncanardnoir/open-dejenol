// The page full screen, as the browser's own F11 has it, and the browser's own keys left to the
// browser. The game's page takes every key it is given and tells the browser to do nothing with it,
// so the keys a player expects of the browser - F11 for full screen, F12 and Ctrl+Shift+I, J or C
// for its developer tools - are kept from the game here, before it sees them. In a page, F11 is the
// browser's, not the dungeon's toolbar key.
const browserKeys = (e) =>
    e.key === 'F11' || e.key === 'F12' ||
    (e.ctrlKey && e.shiftKey && ['I', 'J', 'C'].includes(e.key.toUpperCase()));

for (const type of ['keydown', 'keyup', 'keypress'])
    window.addEventListener(type, (e) => { if (browserKeys(e)) e.stopImmediatePropagation(); }, true);

// A held key's repeats while the page is behind: Windows folds the repeats a busy program has not
// yet taken into one message (its repeat count), so a slow step never leaves a queue of steps to
// walk after the key is let go. A page gets every repeat, and they queued up - the party went on
// walking. A repeat that comes while no frame has been drawn for 50 ms is dropped here; a key
// pressed (not repeated) is never dropped.
let lastFrame = performance.now();
// how the page keeps up, every ten seconds in the console: frames drawn, the average gap between
// them and the longest, with the canvas's size in device pixels - what drawing the page costs
let frames = 0, gaps = 0, worst = 0, since = performance.now();
const frame = () => {
    const now = performance.now(), gap = now - lastFrame;
    lastFrame = now; frames++; gaps += gap; if (gap > worst) worst = gap;
    if (now - since > 10000) {
        const c = document.querySelector('canvas');
        console.log(`spike: frames ${frames} in ${((now - since) / 1000).toFixed(0)} s, average ${(gaps / frames).toFixed(1)} ms, worst ${worst.toFixed(0)} ms, canvas ${c ? c.width + 'x' + c.height : '?'}, devicePixelRatio ${window.devicePixelRatio}`);
        frames = 0; gaps = 0; worst = 0; since = now;
    }
    requestAnimationFrame(frame);
};
requestAnimationFrame(frame);
window.addEventListener('keydown', (e) => {
    if (e.repeat && performance.now() - lastFrame > 50) { e.stopImmediatePropagation(); e.preventDefault(); }
}, true);

// Full screen chosen stays chosen: a phone drops it when its screen goes off (and the address bar
// comes back), so the next touch puts it back - a browser lets a page go full screen only on a
// touch or a click - and holds the phone sideways (the screen's orientation can be locked only in
// full screen). "Leave full screen" is the way to have it off.
let wanted = false;
try { wanted = localStorage.getItem('od-fullscreen') === '1'; } catch { }
const enter = () => {
    document.documentElement.requestFullscreen({ navigationUI: "hide" })
        .then(() => screen.orientation?.lock?.('landscape').catch(() => {}))
        .catch(() => {});
};
window.addEventListener('pointerdown', (e) => {
    if (wanted && !document.fullscreenElement && e.isTrusted && e.pointerType === 'touch') enter();
}, true);

export function toggle() {
    if (document.fullscreenElement) {
        wanted = false;
        try { localStorage.setItem('od-fullscreen', '0'); } catch { }
        document.exitFullscreen().catch(() => {});
        return false;
    }
    wanted = true;
    try { localStorage.setItem('od-fullscreen', '1'); } catch { }
    enter();
    return true;
}

export function isOn() { return !!document.fullscreenElement; }
