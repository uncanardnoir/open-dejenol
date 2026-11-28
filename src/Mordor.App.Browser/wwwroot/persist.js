// The browser build's storage (BrowserPersist.cs): the player's installer and the game's saved files,
// kept in this browser's IndexedDB so that the next visit starts where this one stopped. The .NET side
// imports this module with JSHost.ImportAsync; nothing here is sent anywhere.
//
// Database "OpenDejenol", two object stores:
//   files     - key: the file's path in the page's in-memory file system; value: its bytes (Uint8Array)
//   installer - key "current": { name, data } - the installer the game was last started from

const DbName = "OpenDejenol", DbVersion = 1;
let db = null;
let taken = null;   // bytes waiting for takeInto

const request = (r) => new Promise((ok, no) => { r.onsuccess = () => ok(r.result); r.onerror = () => no(r.error); });
const finished = (tx) => new Promise((ok, no) => {
    tx.oncomplete = () => ok();
    tx.onerror = () => no(tx.error);
    tx.onabort = () => no(tx.error || new Error("transaction aborted"));
});
const bytes = (a) => a instanceof Uint8Array ? a : Uint8Array.from(a);

export async function open() {
    const r = indexedDB.open(DbName, DbVersion);
    r.onupgradeneeded = () => {
        const d = r.result;
        if (!d.objectStoreNames.contains("files")) d.createObjectStore("files");
        if (!d.objectStoreNames.contains("installer")) d.createObjectStore("installer");
    };
    db = await request(r);
    // another tab upgrading the database: let it, this one carries on in memory
    db.onversionchange = () => { db.close(); db = null; };
}

// Asks the browser not to evict this site's storage; says what it answered.
export async function persist() {
    if (!navigator.storage || !navigator.storage.persist) return "not offered by this browser";
    if (await navigator.storage.persisted()) return "granted (already)";
    return (await navigator.storage.persist()) ? "granted" : "not granted";
}

// Every kept file, packed for takeInto as: [u32 path length][path, UTF-8][u32 data length][data] ...
// Answers the packed length (0 when there is nothing).
export async function loadFiles() {
    const tx = db.transaction("files", "readonly");
    const store = tx.objectStore("files");
    const [keys, values] = await Promise.all([request(store.getAllKeys()), request(store.getAll())]);
    const enc = new TextEncoder();
    const names = keys.map(k => enc.encode(String(k)));
    let length = 0;
    for (let i = 0; i < keys.length; i++) length += 8 + names[i].length + values[i].byteLength;
    const out = new Uint8Array(length);
    const view = new DataView(out.buffer);
    let at = 0;
    for (let i = 0; i < keys.length; i++) {
        view.setUint32(at, names[i].length, true); at += 4;
        out.set(names[i], at); at += names[i].length;
        const v = values[i] instanceof Uint8Array ? values[i] : new Uint8Array(values[i]);
        view.setUint32(at, v.length, true); at += 4;
        out.set(v, at); at += v.length;
    }
    taken = out;
    return length;
}

// Writes the files changed (packed as loadFiles packs them) and deletes the ones gone, in one
// transaction. The transaction is begun before this returns, so a call from a pagehide handler
// is under way before the page goes.
export function putFiles(packed, deleted) {
    const data = bytes(packed);
    const view = new DataView(data.buffer, data.byteOffset, data.byteLength);
    const dec = new TextDecoder();
    const tx = db.transaction("files", "readwrite");
    const store = tx.objectStore("files");
    let at = 0;
    while (at < data.length) {
        const n = view.getUint32(at, true); at += 4;
        const path = dec.decode(data.subarray(at, at + n)); at += n;
        const m = view.getUint32(at, true); at += 4;
        store.put(data.slice(at, at + m), path); at += m;
    }
    for (const path of deleted) store.delete(path);
    return finished(tx);
}

// The kept installer's name, its bytes waiting for takeInto; null when none is kept.
export async function loadInstaller() {
    const tx = db.transaction("installer", "readonly");
    const v = await request(tx.objectStore("installer").get("current"));
    if (!v || !v.data) return null;
    taken = bytes(v.data);
    return String(v.name);
}

export function takenLength() { return taken ? taken.length : 0; }

// Copies the bytes waiting into the .NET array behind the view, and lets them go.
export function takeInto(view) {
    if (taken) view.set(taken);
    taken = null;
}

export function keepInstaller(name, data) {
    const tx = db.transaction("installer", "readwrite");
    tx.objectStore("installer").put({ name, data: bytes(data) }, "current");
    return finished(tx);
}

export function forgetInstaller() {
    const tx = db.transaction("installer", "readwrite");
    tx.objectStore("installer").delete("current");
    return finished(tx);
}

// Calls back when the page is hidden (a tab switched away from, the browser minimised) or going away.
export function onHide(callback) {
    document.addEventListener("visibilitychange", () => { if (document.visibilityState === "hidden") callback(); });
    window.addEventListener("pagehide", () => callback());
}

// The page again, without the query (a ?installer= would fetch that installer again).
export function restart() {
    location.replace(location.pathname);
}
