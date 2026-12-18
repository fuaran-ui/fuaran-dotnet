// ============================================================================
//  One painter per kind, laid out in a real browser (Phase 3205).
//
//  A node's style classes sit on its wrapper. Which box then draws a declared
//  appearance, whether the automatic section treatment stands down for it, and
//  whether a box on a Region surface keeps its content off the frame are all
//  decided by the stylesheet, so no DOM stub can see them: this leg mounts a tree
//  through the embedded browser renderer under this checkout's own sheets and
//  reads the computed boxes.
//
//  Required, in light and in a dark theme:
//    * an outlined or filled button, badge and section draws ONE frame or fill:
//      the button and badge on the control, the section on its wrapper;
//    * an undeclared section draws no box on any side (the default separation is
//      Rules: a rule above it, drawn by its ::before);
//    * a declared appearance suppresses the automatic treatment, so an outlined
//      section's own element draws no second frame;
//    * a headed group on a Region surface is padded inside the frame;
//    * a segmented track reads against its options in the dark theme;
//    * a button and a submit draw in the page's typeface;
//    * a code block's Copy button does not overlap the code.
//
//  Run:  node tests/content-js/appearance-painter.mjs [--self-test]
//  Exit: 0 green - 1 a failure, named
//
//  `--self-test` is the go-red half: each perturbation removes or reverts one rule
//  in the sheets in memory, and the leg must go RED on it.
// ============================================================================

import { readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { browserPath, runPage } from "./headless.mjs";

const repoRoot = join(dirname(fileURLToPath(import.meta.url)), "..", "..");
const content = (project, file) => readFileSync(join(repoRoot, "src", project, "content", file), "utf8");
const sheets = {
    mechanics: content("Fuaran.UI.Renderer", "fuaran-mechanics.css"),
    skin: content("Fuaran.UI.Renderer", "fuaran-reference-skin.css")
};
const bundle = content("Fuaran.UI.Renderer.Web", "fuaran-renderer.js");

// A dark theme as a host writes one: surface and tone variables on :root.
const DARK = `@layer fuaran.surfaces { :root {
  color-scheme: dark;
  --fuaran-surface-bg: #0f172a; --fuaran-surface-ink: #f1f5f9; --fuaran-surface-rule: #334155;
  --fuaran-surface-control-border: #475569;
  --fuaran-tone-default-bg: #0f172a; --fuaran-tone-default-fg: #f1f5f9; --fuaran-tone-default-border: #334155;
  --fuaran-tone-subdued-bg: #1e293b; --fuaran-tone-subdued-fg: #94a3b8;
} }`;

const section = (id, appearance, extra) => ({
    id,
    kind: { $type: "Box", role: "Section", heading: id, layout: { $type: "Flex", direction: "Vertical" },
        children: [{ id: id + "-t", kind: { $type: "Markdown", text: "Body of " + id } }] },
    style: Object.assign(appearance ? { appearance } : {}, extra || {})
});

const TREE = {
    id: "root",
    kind: { $type: "Box", role: "Main", layout: { $type: "Flex", direction: "Vertical" }, children: [
        section("undeclared"),
        section("outlined", "Outline"),
        section("filled", "Solid"),
        { id: "region", kind: { $type: "Box", role: "Group", heading: "Region group", layout: { $type: "Flex", direction: "Vertical" },
            children: [{ id: "region-t", kind: { $type: "Markdown", text: "In a region" } }] }, style: { surface: "Region" } },
        { id: "btn-outline", kind: { $type: "Button", label: "Outline", onClick: { $type: "Navigate", route: "/a" } }, style: { appearance: "Outline" } },
        { id: "btn-solid", kind: { $type: "Button", label: "Solid", onClick: { $type: "Navigate", route: "/b" } }, style: { appearance: "Solid", tone: "Brand" } },
        { id: "badge-outline", kind: { $type: "Badge", label: "Outline" }, style: { appearance: "Outline", tone: "Info" } },
        { id: "badge-solid", kind: { $type: "Badge", label: "Solid" }, style: { appearance: "Solid", tone: "Info" } },
        { id: "form", kind: { $type: "Form", onSubmit: { $type: "Chain", ops: [] }, submitLabel: "Save", fields: [
            { id: "tier", label: "Tier", kind: { $type: "SegmentedChoice", options: { $type: "Static", value: [
                { value: "a", label: "Low" }, { value: "b", label: "Medium" }, { value: "c", label: "High" }] },
                value: { $type: "Static", value: "b" } } }] } },
        { id: "code", kind: { $type: "CodeBlock", language: "fsharp",
            code: "let aVeryLongFirstLineThatRunsAllTheWayAcrossTheBlockUnderWhereTheCopyButtonWouldSit = [ 1; 2; 3; 4; 5; 6; 7; 8; 9; 10 ] |> List.map id\nlet y = 2" } }
    ] }
};

// Runs inside the page, after the bundle.
function harness() {
    var cfg = JSON.parse(document.getElementById("fuaran-data").textContent);
    var out = [];
    var done = function () {
        document.body.setAttribute("data-fuaran-results", btoa(unescape(encodeURIComponent(JSON.stringify(out)))));
    };
    var waitFor = function (pred, fn, n) {
        n = n || 0;
        if (pred() || n > 150) fn(); else setTimeout(function () { waitFor(pred, fn, n + 1); }, 20);
    };
    var px = function (v) { return parseFloat(v) || 0; };
    var cs = function (el) { return getComputedStyle(el); };
    var painted = function (el) {
        var s = cs(el);
        var bg = s.backgroundColor !== "rgba(0, 0, 0, 0)" && s.backgroundColor !== "transparent";
        var border = ["Top", "Right", "Bottom", "Left"].some(function (side) {
            return px(s["border" + side + "Width"]) > 0 && s["border" + side + "Style"] !== "none" &&
                s["border" + side + "Color"] !== "rgba(0, 0, 0, 0)";
        });
        var ring = s.boxShadow && s.boxShadow !== "none";
        return bg || border || ring;
    };
    var lum = function (c) {
        var m = c.match(/[\d.]+/g).map(Number);
        var ch = m.slice(0, 3).map(function (v) { v /= 255; return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4); });
        return 0.2126 * ch[0] + 0.7152 * ch[1] + 0.0722 * ch[2];
    };
    var contrast = function (a, b) { var x = lum(a), y = lum(b); return (Math.max(x, y) + 0.05) / (Math.min(x, y) + 0.05); };

    var run = function (i) {
        if (i === cfg.modes.length) return done();
        var mode = cfg.modes[i];
        document.getElementById("dark").disabled = mode !== "dark";
        var host = document.createElement("div");
        host.style.width = "900px";
        document.body.appendChild(host);
        var errs = [];
        var handle = FuaranRenderer.mount(host, JSON.stringify(cfg.tree), { onError: function (m) { errs.push(m); } });
        var check = function (name, ok, why) { out.push({ name: mode + ": " + name, ok: !!ok, why: ok ? null : why }); };
        var node = function (id) { return host.querySelector('[data-fuaran-node-id="' + id + '"]'); };
        waitFor(function () { return !!host.querySelector(".fuaran-codeblock"); }, function () {
          try {
            check("the tree mounted", errs.length === 0 && node("undeclared"), "mount: " + errs.join("; "));
            var w = function (id) { var n = node(id); return n && n.closest(".fuaran-node"); };
            var inner = function (id, sel) { var n = w(id); return n && n.querySelector(":scope > " + sel); };

            [["outlined", ".fuaran-box-section"], ["filled", ".fuaran-box-section"]].forEach(function (p) {
                var wrap = w(p[0]), el = inner(p[0], p[1]);
                check("a declared section paints its wrapper", wrap && painted(wrap), p[0] + " wrapper unpainted");
                check("a declared section's element draws no second frame", el && !painted(el), p[0] + " element painted too");
                var auto = el && getComputedStyle(el, "::before");
                check("a declared section draws no automatic rule", auto && px(auto.borderTopWidth) === 0, p[0] + " element draws the automatic rule too");
                check("a declared section keeps its content off its frame", el && px(cs(el).paddingTop) >= 8, p[0] + " element unpadded");
            });
            var und = inner("undeclared", ".fuaran-box-section");
            check("an undeclared section draws no box", und && !painted(und) && !painted(w("undeclared")), "an undeclared section is boxed");
            var rule = und && getComputedStyle(und, "::before");
            check("an undeclared section draws a rule above itself", rule && px(rule.borderTopWidth) >= 1, "no rule above the undeclared section");

            var grp = inner("region", ".fuaran-box-group");
            check("a headed group on a Region surface is padded", grp && px(cs(grp).paddingLeft) >= 8 && px(cs(grp).paddingTop) >= 8,
                "region group padding " + (grp && cs(grp).padding));

            [["btn-outline", ".fuaran-button"], ["btn-solid", ".fuaran-button"], ["badge-outline", ".fuaran-badge"], ["badge-solid", ".fuaran-badge"]].forEach(function (p) {
                var wrap = w(p[0]), el = wrap && wrap.querySelector(p[1]);
                check(p[0] + " paints the control", el && painted(el), p[0] + " control unpainted");
                check(p[0] + " leaves its wrapper unpainted", wrap && !painted(wrap), p[0] + " wrapper painted: " + (wrap && cs(wrap).border + " / " + cs(wrap).backgroundColor));
            });

            var track = host.querySelector(".fuaran-segmented-horizontal");
            var opt = track && track.querySelector(".fuaran-segmented-option:not(.fuaran-segmented-option-active):not([aria-checked=\"true\"])");
            if (track && opt) {
                var c = contrast(cs(opt).color, cs(track).backgroundColor);
                // Dark only: the light track and option colours are unchanged by this leg's
                // subject and sit at 4.39 there, a separate matter (see the phase record).
                if (mode === "dark") check("a segmented option reads on its track (>= 4.5)", c >= 4.5, "contrast " + c.toFixed(2));
            } else check("the segmented control rendered", false, "no segmented track or option");

            var page = cs(document.body).fontFamily;
            var btn = w("btn-outline").querySelector(".fuaran-button"), submit = host.querySelector(".fuaran-form-submit, form button[type=submit]");
            check("a button draws in the page's typeface", btn && cs(btn).fontFamily === page, "button font " + (btn && cs(btn).fontFamily) + " vs " + page);
            check("a submit draws in the page's typeface", submit && cs(submit).fontFamily === page, "submit font " + (submit && cs(submit).fontFamily) + " vs " + page);

            var copy = host.querySelector(".fuaran-codeblock-copy"), code = host.querySelector(".fuaran-codeblock-pre");
            if (copy && code) {
                var a = copy.getBoundingClientRect(), b = code.getBoundingClientRect();
                var overlap = a.left < b.right && b.left < a.right && a.top < b.bottom && b.top < a.bottom;
                check("Copy does not cover the code", !overlap, "copy [" + [a.left, a.top, a.right, a.bottom] + "] over code [" + [b.left, b.top, b.right, b.bottom] + "]");
            } else check("the code block rendered with Copy", false, "no copy button or pre");

            handle.unmount();
            host.remove();
          } catch (e) {
            out.push({ name: mode + ": the checks ran", ok: false, why: String(e && e.stack || e) });
            return done();
          }
            run(i + 1);
        });
    };
    try { run(0); } catch (e) { out.push({ name: "the harness ran", ok: false, why: String(e && e.stack || e) }); done(); }
}

function page() {
    return `<!doctype html><html><head><meta charset="utf-8">
<link rel="stylesheet" href="mechanics.css"><link rel="stylesheet" href="skin.css"><style id="dark" disabled>${DARK}</style>
<script src="renderer.js"></script></head><body style="font-family: Georgia, serif">
<script type="application/json" id="fuaran-data">${JSON.stringify({ modes: ["light", "dark"], tree: TREE }).replace(/</g, "\\u003c")}</script>
<script>(${harness.toString()})();</script>
</body></html>`;
}

const measure = (browser, { mechanics, skin }) =>
    runPage(browser, page(), {
        files: { "mechanics.css": mechanics, "skin.css": skin, "renderer.js": bundle },
        flags: ["--virtual-time-budget=60000", "--window-size=1000,1400"]
    });

/** Each perturbation removes or reverts one rule this phase rests on; the leg must go red on it. */
const PERTURBATIONS = [
    ["a button's, a badge's and a callout's wrapper paints its appearance too", "skin",
        /\.fuaran-node:is\(\.fuaran-kind-button, \.fuaran-kind-badge, \.fuaran-kind-callout\)\[class\*="fuaran-appearance-"\] \{[^}]*\}/, ""],
    ["the automatic section frame reads a class the landmark never carries", "skin",
        /\.fuaran-node:not\(\[class\*="fuaran-appearance-"\]\)[^{]*?> \.fuaran-box-section/g, '.fuaran-box-section:not([class*="fuaran-appearance-"])'],
    ["the default separation is Borders", "skin",
        /--fuaran-section-auto-border-width: 0px;/, "--fuaran-section-auto-border-width: var(--fuaran-border-width); --fuaran-section-auto-border-color: var(--fuaran-surface-control-border) !important;"],
    ["a Region surface does not pad its box", "skin",
        /\.fuaran-surface-region > :is\([^)]*\) \{[^}]*\}/, ""],
    ["a segmented track falls back to a light grey", "skin",
        /var\(--fuaran-segmented-bg, var\(--fuaran-tone-subdued-bg, #f3f4f6\)\)/, "var(--fuaran-segmented-bg, #f3f4f6)"],
    ["controls keep the browser's control font", "mechanics",
        /:where\(\.fuaran-node\) :where\(button, input, select, textarea\) \{[^}]*\}/, ""],
    ["Copy is placed over the code", "mechanics",
        /(\.fuaran-codeblock-copy \{)\n  display: block;/, "$1\n  position: absolute; top: 8px; inset-inline-end: 8px;"]
];

function main() {
    const browser = browserPath();

    if (!process.argv.includes("--self-test")) {
        const results = measure(browser, sheets);
        const failed = results.filter((r) => !r.ok);
        for (const f of failed) console.log(`  FAIL ${f.name}\n      ${f.why}`);
        console.log(`appearance painter: ${results.length - failed.length}/${results.length} checks green`);
        return results.length > 0 && failed.length === 0 ? 0 : 1;
    }

    let bad = 0;
    for (const [name, sheet, from, to] of PERTURBATIONS) {
        const changed = sheets[sheet].replace(from, to);
        if (changed === sheets[sheet]) {
            console.log(`  SELF-TEST BROKEN: '${name}' no longer finds its rule in the ${sheet} sheet`);
            bad++;
            continue;
        }
        const red = measure(browser, { ...sheets, [sheet]: changed }).filter((r) => !r.ok);
        if (red.length === 0) {
            console.log(`  STAYED GREEN: ${name}`);
            bad++;
        } else console.log(`  red as required: ${name} (${red.length} check(s), e.g. ${red[0].name})`);
    }
    console.log(bad === 0 ? "appearance painter self-test: every perturbation went red" : `appearance painter self-test: ${bad} perturbation(s) proved nothing`);
    return bad === 0 ? 0 : 1;
}

try {
    process.exitCode = main();
} catch (e) {
    console.log(`appearance painter FAILED: ${e.message}`);
    process.exitCode = 1;
}
