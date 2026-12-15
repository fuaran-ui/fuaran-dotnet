// ============================================================================
//  The headless browser the content-js browser legs share: which Chromium-family
//  executable to run (FUARAN_BROWSER, else the usual Chrome / Edge / Chromium
//  locations; none found is a failure, never a skip), and one page loaded in it
//  with the verdicts its harness reported.
// ============================================================================

import { existsSync, mkdtempSync, rmSync, writeFileSync } from "node:fs";
import { spawnSync } from "node:child_process";
import { tmpdir } from "node:os";
import { delimiter, join } from "node:path";
import { pathToFileURL } from "node:url";

export function browserPath() {
    const env = (process.env.FUARAN_BROWSER || "").trim();
    if (env) {
        if (!existsSync(env)) throw new Error(`FUARAN_BROWSER is set to '${env}', which does not exist`);
        return env;
    }
    const fixed = [
        process.env.PROGRAMFILES && join(process.env.PROGRAMFILES, "Google", "Chrome", "Application", "chrome.exe"),
        process.env["PROGRAMFILES(X86)"] && join(process.env["PROGRAMFILES(X86)"], "Google", "Chrome", "Application", "chrome.exe"),
        process.env.LOCALAPPDATA && join(process.env.LOCALAPPDATA, "Google", "Chrome", "Application", "chrome.exe"),
        process.env["PROGRAMFILES(X86)"] && join(process.env["PROGRAMFILES(X86)"], "Microsoft", "Edge", "Application", "msedge.exe"),
        process.env.PROGRAMFILES && join(process.env.PROGRAMFILES, "Microsoft", "Edge", "Application", "msedge.exe"),
        "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
        "/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge"
    ].filter(Boolean);
    for (const p of fixed) if (existsSync(p)) return p;
    const names = ["google-chrome", "google-chrome-stable", "chromium", "chromium-browser", "microsoft-edge"];
    for (const dir of (process.env.PATH || "").split(delimiter))
        for (const name of names)
            if (dir && existsSync(join(dir, name))) return join(dir, name);
    throw new Error("no Chrome, Edge or Chromium found; set FUARAN_BROWSER to a Chromium-family browser executable");
}

/**
 * The browser's environment: ours without `__COMPAT_LAYER`. Under a Windows
 * compatibility layer (some parent processes set one) Edge relaunches itself
 * and the process we spawned exits 0 at once with an empty stdout.
 */
function browserEnv() {
    return Object.fromEntries(Object.entries(process.env).filter(([k]) => k.toUpperCase() !== "__COMPAT_LAYER"));
}

/**
 * Load one page and return what its harness wrote to <body data-fuaran-results>
 * (base64 UTF-8 JSON, the one thing --dump-dom returns). `files` are written
 * beside the page; `flags` are added to the browser's own.
 */
export function runPage(browser, html, { files = {}, flags = [] } = {}) {
    const dir = mkdtempSync(join(tmpdir(), "fuaran-browser-leg-"));
    try {
        const file = join(dir, "page.html");
        writeFileSync(file, html, "utf8");
        for (const [name, body] of Object.entries(files)) writeFileSync(join(dir, name), body);
        const r = spawnSync(
            browser,
            [
                "--headless=new",
                "--disable-gpu",
                "--no-sandbox",
                "--no-first-run",
                "--no-default-browser-check",
                "--disable-extensions",
                // Without these three, Edge's background services (sign-in, sync,
                // component update) start in the fresh profile and intermittently
                // keep the browser alive after the DOM is dumped, until the timeout.
                "--disable-background-networking",
                "--disable-sync",
                "--disable-component-update",
                ...flags,
                `--user-data-dir=${join(dir, "profile")}`,
                "--dump-dom",
                pathToFileURL(file).href
            ],
            { encoding: "utf8", timeout: 120000, maxBuffer: 256 * 1024 * 1024, windowsHide: true, env: browserEnv() }
        );
        if (r.error) throw new Error(`the browser did not run: ${r.error.message}`);
        const m = /data-fuaran-results="([A-Za-z0-9+/=]*)"/.exec(r.stdout || "");
        if (!m)
            throw new Error(`the page reported no verdicts (exit ${r.status}); the browser said:\n${(r.stderr || "").slice(-2000)}`);
        return JSON.parse(Buffer.from(m[1], "base64").toString("utf8"));
    } finally {
        try { rmSync(dir, { recursive: true, force: true, maxRetries: 5, retryDelay: 200 }); } catch { /* a locked profile file is left in tmp */ }
    }
}
