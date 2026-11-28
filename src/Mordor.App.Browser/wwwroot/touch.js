// Phones and tablets (docs/MOBILE_AND_CLOUD.md, mobile mode). Loaded before the game starts.

// 1. The canvas's size. Avalonia takes the page's size in device pixels from ResizeObserver's
// devicePixelContentBoxSize. Chrome's device emulation (DevTools' phone view, and its automation)
// reports that box in CSS pixels instead, so the game laid itself out at a half or a third of the
// screen and every touch landed in the wrong place. A size that does not match the CSS size times the
// device pixel ratio is put right here, before the game sees it; a real phone's already matches.
{
    const Native = window.ResizeObserver;
    if (Native) {
        const fix = (entry) => {
            const dpr = window.devicePixelRatio || 1;
            const dev = entry.devicePixelContentBoxSize?.[0];
            const css = entry.contentBoxSize?.[0];
            if (!dev || !css || dpr === 1) return entry;
            const w = Math.round(css.inlineSize * dpr), h = Math.round(css.blockSize * dpr);
            if (Math.abs(dev.inlineSize - w) <= dpr + 1 && Math.abs(dev.blockSize - h) <= dpr + 1) return entry;
            return {
                target: entry.target, contentRect: entry.contentRect, contentBoxSize: entry.contentBoxSize,
                borderBoxSize: entry.borderBoxSize, devicePixelContentBoxSize: [{ inlineSize: w, blockSize: h }],
            };
        };
        window.ResizeObserver = class extends Native {
            constructor(callback) { super((entries, observer) => callback(entries.map(fix), observer)); }
        };
    }
}

// 2. Press and hold for a right click. A finger is the game's own touch input (a tap clicks, a drag
// drags); a finger held still for half a second is a right click there instead - the automap's
// re-plot, an item's information - as a long press is on a phone. The touch so far is called off for
// the game first, so nothing is clicked or dragged by it, and the rest of it is not passed on.
{
    const HoldMs = 500, Slop = 10;
    let held = null;      // { id, target, x, y, timer, fired }
    const swallowed = new Set();

    const mouse = (target, type, x, y, button, buttons) => target.dispatchEvent(new PointerEvent(type, {
        bubbles: true, cancelable: true, composed: true, pointerId: 1, pointerType: 'mouse', isPrimary: true,
        clientX: x, clientY: y, button, buttons,
    }));

    window.addEventListener('pointerdown', (e) => {
        if (e.pointerType !== 'touch' || !e.isTrusted) return;
        if (held) { clearTimeout(held.timer); held = null; return; }   // a second finger: no hold
        const h = held = { id: e.pointerId, target: e.target, x: e.clientX, y: e.clientY };
        h.timer = setTimeout(() => {
            if (held !== h) return;
            held = null;
            swallowed.add(h.id);
            h.target.dispatchEvent(new PointerEvent('pointercancel', {
                bubbles: true, cancelable: true, composed: true, pointerId: h.id, pointerType: 'touch', isPrimary: true,
                clientX: h.x, clientY: h.y,
            }));
            mouse(h.target, 'pointermove', h.x, h.y, -1, 0);
            mouse(h.target, 'pointerdown', h.x, h.y, 2, 2);
            mouse(h.target, 'pointerup', h.x, h.y, 2, 0);
            mouse(h.target, 'pointercancel', h.x, h.y, -1, 0);   // the mouse leaves: nothing stays lit
            navigator.vibrate?.(15);
        }, HoldMs);
    }, true);

    window.addEventListener('pointermove', (e) => {
        if (e.pointerType !== 'touch' || !e.isTrusted) return;
        if (swallowed.has(e.pointerId)) { e.stopImmediatePropagation(); e.preventDefault(); return; }
        if (held && e.pointerId === held.id && Math.hypot(e.clientX - held.x, e.clientY - held.y) > Slop) {
            clearTimeout(held.timer);
            held = null;
        }
    }, true);

    const end = (e) => {
        if (e.pointerType !== 'touch' || !e.isTrusted) return;
        if (held && e.pointerId === held.id) { clearTimeout(held.timer); held = null; }
        if (swallowed.delete(e.pointerId)) { e.stopImmediatePropagation(); e.preventDefault(); }
    };
    window.addEventListener('pointerup', end, true);
    window.addEventListener('pointercancel', end, true);

    // the browser's own menu for a long press (Copy, Save image) is not the game's
    window.addEventListener('contextmenu', (e) => { if (e.pointerType === 'touch' || held || swallowed.size) e.preventDefault(); }, true);
}

// 3. Text from a phone's keyboard. Avalonia takes typed text from key presses and from the
// keyboard's word composition, but text a keyboard inserts whole (a suggestion picked, a symbol, a
// pasted word: the input event "insertText", with no key of its own) never reached the game. It is
// handed to the game here as the key presses of its characters, as a PC keyboard would type it.
document.addEventListener('input', (e) => {
    const t = e.target;
    if (!t?.classList?.contains('avalonia-input-element') || e.inputType !== 'insertText' || !e.data || e.isComposing) return;
    for (const ch of e.data) {
        t.dispatchEvent(new KeyboardEvent('keydown', { key: ch, bubbles: true, cancelable: true }));
        t.dispatchEvent(new KeyboardEvent('keyup', { key: ch, bubbles: true, cancelable: true }));
    }
}, true);
