// The browser build's import of the PC's saves (BrowserImport.cs): the browser's own file chooser, for a
// folder (webkitdirectory, which every current browser has, Firefox included) or for files and a .zip,
// and the chosen files' bytes handed to .NET. Nothing is sent anywhere. The .NET side imports this
// module with JSHost.ImportAsync.
//
// A plain <input type="file"> rather than the File System Access pickers: Chromium's
// showDirectoryPicker blocks the folders under %APPDATA% as system folders, and that is where the PC
// keeps the saves; and Firefox has no showDirectoryPicker at all.

let taken = null;   // bytes waiting for takeInto

// Only files the saves folder can hold are read; a folder chosen by mistake is not read whole.
const MaxFile = 32 << 20, MaxTotal = 128 << 20, MaxFiles = 4000;
const wanted = (name) => /\.(json|ini|mdr|txt|zip)$/i.test(name);

// Opens the chooser, for a folder when asked. Answers the packed length of what was chosen, as
// [u32 path length][path, UTF-8][u32 data length][data] ...; -1 when nothing was chosen, and -2
// with a reason in taken's place when there was too much.
export function pick(folder) {
    return new Promise((ok) => {
        const input = document.createElement("input");
        input.type = "file";
        if (folder) input.webkitdirectory = true;
        else { input.multiple = true; input.accept = ".zip,.json,.ini,.mdr,.txt"; }
        input.style.display = "none";
        document.body.appendChild(input);
        let done = false;
        const finish = (n) => { if (done) return; done = true; input.remove(); ok(n); };
        input.addEventListener("cancel", () => finish(-1));
        input.addEventListener("change", async () => {
            try {
                const files = Array.from(input.files || []).filter(f => wanted(f.name) && f.size <= MaxFile);
                if (files.length === 0) { taken = null; finish(0); return; }
                if (files.length > MaxFiles) { taken = new TextEncoder().encode(`${files.length} files`); finish(-2); return; }
                let total = 0;
                for (const f of files) total += f.size;
                if (total > MaxTotal) { taken = new TextEncoder().encode(`${Math.round(total / 1048576)} MB`); finish(-2); return; }
                const enc = new TextEncoder();
                const parts = [];
                let length = 0;
                for (const f of files) {
                    const name = enc.encode(f.webkitRelativePath || f.name);
                    const data = new Uint8Array(await f.arrayBuffer());
                    parts.push([name, data]);
                    length += 8 + name.length + data.length;
                }
                const out = new Uint8Array(length);
                const view = new DataView(out.buffer);
                let at = 0;
                for (const [name, data] of parts) {
                    view.setUint32(at, name.length, true); at += 4;
                    out.set(name, at); at += name.length;
                    view.setUint32(at, data.length, true); at += 4;
                    out.set(data, at); at += data.length;
                }
                taken = out;
                finish(length);
            } catch (e) {
                console.log("page: the chosen files could not be read: " + e);
                taken = null;
                finish(-1);
            }
        });
        input.click();
    });
}

export function takenLength() { return taken ? taken.length : 0; }

// Copies the bytes waiting into the .NET array behind the view, and lets them go.
export function takeInto(view) {
    if (taken) view.set(taken);
    taken = null;
}

// The Saves window's "Download my saves": the bytes handed to the browser as a file to save, through
// its own download (the Downloads folder, or wherever the browser asks).
export function download(name, bytes) {
    const blob = new Blob([bytes.slice()], { type: "application/zip" });
    const url = URL.createObjectURL(blob);
    const a = document.createElement("a");
    a.href = url;
    a.download = name;
    a.style.display = "none";
    document.body.appendChild(a);
    a.click();
    a.remove();
    setTimeout(() => URL.revokeObjectURL(url), 60000);
}

// Whether the browser has promised to keep this site's storage (navigator.storage.persisted).
export async function kept() {
    try { return !!(navigator.storage && navigator.storage.persisted && await navigator.storage.persisted()); }
    catch { return false; }
}
