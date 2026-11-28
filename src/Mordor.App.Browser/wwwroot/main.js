import { dotnet } from './_framework/dotnet.js'
import './touch.js'

const is_browser = typeof window != "undefined";
if (!is_browser) throw new Error(`Expected to be running in a browser`);

const started = performance.now();
const dotnetRuntime = await dotnet
    .withDiagnosticTracing(false)
    .withApplicationArgumentsFromQuery()
    .create();
globalThis.openDejenolBootMs = Math.round(performance.now() - started);
const config = dotnetRuntime.getConfig();
document.getElementById("loading")?.remove();
await dotnetRuntime.runMain(config.mainAssemblyName, [globalThis.location.href]);
