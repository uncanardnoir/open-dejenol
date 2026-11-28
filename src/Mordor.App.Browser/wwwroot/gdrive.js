// The browser build's sign-in to Google Drive (DriveSync.cs, GoogleDriveStore.cs): Google's own sign-in
// script (Google Identity Services, accounts.google.com/gsi/client), loaded only when the player uses
// Drive, gives an access token for the hidden app folder of the player's own Drive (drive.appdata), and
// nothing else. The token stays in the page; the .NET side calls Drive's API with it. The .NET side
// imports this module with JSHost.ImportAsync.

let loading = null;

// Google's sign-in script, loaded once. Called ahead of a sign-in: a sign-in opens a pop-up, which the
// browser allows only straight after a click, so the script must already be here when the click comes.
export function prepare() {
    if (globalThis.google?.accounts?.oauth2) return Promise.resolve();
    if (!loading) loading = new Promise((ok, no) => {
        const s = document.createElement("script");
        s.src = "https://accounts.google.com/gsi/client";
        s.async = true;
        s.onload = () => ok();
        s.onerror = () => { loading = null; s.remove(); no(new Error("Google's sign-in could not be loaded (offline, or blocked)")); };
        document.head.appendChild(s);
    });
    return loading;
}

export function ready() { return !!globalThis.google?.accounts?.oauth2; }

// Asks Google for a token (a pop-up: the player's account, and the first time their permission).
// Must be called straight from a click. Answers "token|seconds it lasts"; fails with Google's reason.
export function signIn(clientId, scope) {
    return new Promise((ok, no) => {
        if (!ready()) { no(new Error("Google's sign-in is not loaded yet; try again in a moment")); return; }
        const client = google.accounts.oauth2.initTokenClient({
            client_id: clientId,
            scope,
            callback: (r) => {
                if (r.error) { no(new Error(r.error_description || r.error)); return; }
                if (!google.accounts.oauth2.hasGrantedAllScopes(r, scope)) {
                    no(new Error("the permission to keep the game's saves in your Drive was not given"));
                    return;
                }
                ok(r.access_token + "|" + (r.expires_in || 3600));
            },
            error_callback: (e) => no(new Error(e?.type === "popup_closed" ? "the sign-in window was closed"
                                              : e?.type === "popup_failed_to_open" ? "the browser blocked the sign-in window"
                                              : (e?.message || e?.type || "the sign-in failed"))),
        });
        client.requestAccessToken();
    });
}

// The token given back to Google, so this page holds no permission.
export function signOut(token) {
    try { if (ready() && token) google.accounts.oauth2.revoke(token, () => {}); } catch { }
}

// A name for this device, as the other devices show it: the browser and the system.
export function deviceName() {
    const ua = navigator.userAgent;
    const browser = /Edg\//.test(ua) ? "Edge" : /OPR\//.test(ua) ? "Opera" : /Firefox\//.test(ua) ? "Firefox"
                  : /Chrome\//.test(ua) ? "Chrome" : /Safari\//.test(ua) ? "Safari" : "a browser";
    const system = /iPhone/.test(ua) ? "iPhone" : /iPad/.test(ua) ? "iPad" : /Android/.test(ua) ? "Android"
                 : /Windows/.test(ua) ? "Windows" : /Mac OS X/.test(ua) ? "Mac" : /CrOS/.test(ua) ? "Chromebook"
                 : /Linux/.test(ua) ? "Linux" : "";
    return system ? `${browser} on ${system}` : browser;
}
