// ============================================================================
//  A narrow screen keeps the layout the author declared, laid out in a real
//  browser (Phase 3206).
//
//  The narrow-screen rules are `@media (max-width: …)` blocks, so what a row,
//  a grid or a masonry draws depends on the viewport, which no DOM stub has:
//  this leg mounts a tree through the embedded browser renderer under this
//  checkout's own sheets, at 1280, 700 and 390px, and reads the computed
//  layout.
//
//  Required at every width unless stated:
//    * a wrapping row stays a row, and at 390px takes fewer lines than items;
//    * a row that does not wrap is a column at 390px and a row above 640px;
//    * a grid of one has one column; a grid or masonry of one is never widened;
//    * a grid from a count of two, three or five has its count at 1280px, at
//      most two at 700px and one at 390px; a masonry of three likewise;
//    * a declared template keeps its tracks: a self-fitting template draws the
//      tracks the same template draws on a plain grid of the same width, and a
//      fixed-track template draws its fixed tracks;
//    * the page never overflows sideways: a fixed-track template wider than
//      the screen scrolls inside itself;
//    * a headed box (the card-body emission) behaves as an unheaded one.
//
//  Run:  node tests/content-js/narrow-layout.mjs [--self-test]
//  Exit: 0 green - 1 a failure, named
//
//  `--self-test` is the go-red half: each perturbation reverts one rule in the
//  mechanics sheet in memory, and the leg must go RED on it.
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

const nav = { $type: "Navigate", route: "/x" };
const cells = (prefix, n) =>
    Array.from({ length: n }, (_, i) => ({ id: `${prefix}-${i + 1}`, kind: { $type: "Markdown", text: `Cell ${i + 1}` } }));
const box = (id, layout, children, heading) =>
    ({ id, kind: Object.assign({ $type: "Box", role: "Group", layout, children }, heading ? { heading } : {}) });
const grid = (cols, templateColumns) => Object.assign({ $type: "Grid", cols }, templateColumns ? { templateColumns } : {});

const FIT = "repeat(auto-fit, minmax(150px, 1fr))";
const FIXED = "200px 1fr 200px";

const TREE = {
    id: "root",
    kind: { $type: "Box", role: "Main", layout: { $type: "Flex", direction: "Vertical" }, children: [
        box("row-wrap", { $type: "Flex", direction: "Horizontal", wrap: true },
            ["One", "Two", "Three", "Four", "Five"].map((label, i) =>
                ({ id: `row-wrap-${i + 1}`, kind: { $type: "Button", label, onClick: nav }, style: { appearance: "Outline" } }))),
        box("row-nowrap", { $type: "Flex", direction: "Horizontal" }, cells("row-nowrap", 3)),
        box("grid-1", grid(1), cells("grid-1", 3)),
        box("grid-2", grid(2), cells("grid-2", 4)),
        box("grid-3", grid(3), cells("grid-3", 6)),
        box("grid-5", grid(5), cells("grid-5", 10)),
        box("grid-fit", grid(3, FIT), cells("grid-fit", 6)),
        box("grid-fixed", grid(3, FIXED), cells("grid-fixed", 3)),
        box("masonry-1", { $type: "Masonry", cols: 1 }, cells("masonry-1", 4)),
        box("masonry-3", { $type: "Masonry", cols: 3 }, cells("masonry-3", 6)),
        box("grid-1-headed", grid(1), cells("grid-1-headed", 3), "Headed grid of one"),
        box("grid-3-headed", grid(3), cells("grid-3-headed", 6), "Headed grid of three"),
        box("grid-fit-headed", grid(3, FIT), cells("grid-fit-headed", 6), "Headed self-fitting grid")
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
    var W = cfg.width;
    var host = document.getElementById("app");
    var errs = [];
    var check = function (name, ok, why) { out.push({ name: W + "px: " + name, ok: !!ok, why: ok ? null : why }); };
    try {
        FuaranRenderer.mount(host, JSON.stringify(cfg.tree), { onError: function (m) { errs.push(m); } });
    } catch (e) { check("the tree mounted", false, String(e)); return done(); }
    waitFor(function () { return !!host.querySelector('[data-fuaran-node-id="grid-fit-headed"]'); }, function () {
      try {
        check("the tree mounted", errs.length === 0 && host.querySelector('[data-fuaran-node-id="row-wrap"]'), "mount: " + errs.join("; "));
        check("the viewport is the width asked for", window.innerWidth === W, "innerWidth " + window.innerWidth);
        var layoutOf = function (id) {
            var w = host.querySelector('[data-fuaran-node-id="' + id + '"]');
            return w && (w.querySelector(".fuaran-card-body") || w.querySelector(".fuaran-layout-stack, .fuaran-layout-grid, .fuaran-layout-masonry"));
        };
        var cs = function (el) { return getComputedStyle(el); };
        var tracks = function (el) { var t = cs(el).gridTemplateColumns; return t === "none" ? 0 : t.split(" ").length; };
        var lines = function (el) {
            var tops = {};
            Array.prototype.forEach.call(el.children, function (c) { tops[Math.round(c.getBoundingClientRect().top)] = 1; });
            return Object.keys(tops).length;
        };
        var columnsUsed = function (el) {
            var lefts = {};
            Array.prototype.forEach.call(el.children, function (c) { lefts[Math.round(c.getBoundingClientRect().left)] = 1; });
            return Object.keys(lefts).length;
        };

        var wrap = layoutOf("row-wrap");
        check("a wrapping row stays a row", wrap && cs(wrap).flexDirection === "row", "row-wrap flex-direction " + (wrap && cs(wrap).flexDirection));
        if (W <= 640) check("a wrapping row of five takes the lines it needs, not five", wrap && lines(wrap) < 5, "row-wrap lines " + (wrap && lines(wrap)));
        var nowrap = layoutOf("row-nowrap");
        var expectDir = W <= 640 ? "column" : "row";
        check("a row that does not wrap is a " + expectDir, nowrap && cs(nowrap).flexDirection === expectDir, "row-nowrap flex-direction " + (nowrap && cs(nowrap).flexDirection));

        var counted = function (count) { return W <= 640 ? 1 : W <= 768 ? Math.min(count, 2) : count; };
        [["grid-1", 1], ["grid-2", 2], ["grid-3", 3], ["grid-5", 5], ["grid-1-headed", 1], ["grid-3-headed", 3]].forEach(function (p) {
            var el = layoutOf(p[0]), want = counted(p[1]);
            check(p[0] + " draws " + want + " column(s)", el && tracks(el) === want, p[0] + " tracks " + (el && cs(el).gridTemplateColumns));
        });
        [["masonry-1", 1], ["masonry-3", 3]].forEach(function (p) {
            var el = layoutOf(p[0]), want = counted(p[1]);
            check(p[0] + " draws " + want + " column(s)", el && cs(el).columnCount === String(want), p[0] + " column-count " + (el && cs(el).columnCount));
            check(p[0] + " lays its children in " + want + " column(s)", el && columnsUsed(el) === want, p[0] + " columns used " + (el && columnsUsed(el)));
        });

        ["grid-fit", "grid-fit-headed"].forEach(function (id) {
            var el = layoutOf(id);
            var probe = document.createElement("div");
            probe.style.cssText = "display:grid;grid-template-columns:" + cfg.fit + ";gap:" + cs(el).columnGap + ";width:" + el.clientWidth + "px";
            el.parentNode.appendChild(probe);
            var want = tracks(probe);
            probe.remove();
            check(id + " keeps the author's tracks (" + want + ")", tracks(el) === want, id + " tracks " + cs(el).gridTemplateColumns + " vs the template's own " + want);
        });
        var fixed = layoutOf("grid-fixed");
        var ft = fixed && cs(fixed).gridTemplateColumns.split(" ");
        check("a fixed-track template keeps its fixed tracks", ft && ft.length === 3 && ft[0] === "200px" && ft[2] === "200px",
            "grid-fixed tracks " + (fixed && cs(fixed).gridTemplateColumns));
        if (fixed && fixed.scrollWidth > fixed.clientWidth)
            check("a fixed-track template wider than the screen scrolls inside itself", cs(fixed).overflowX === "auto" || cs(fixed).overflowX === "scroll",
                "grid-fixed overflow-x " + cs(fixed).overflowX);
        check("the page does not overflow sideways", document.documentElement.scrollWidth <= window.innerWidth,
            "scrollWidth " + document.documentElement.scrollWidth + " > innerWidth " + window.innerWidth);
      } catch (e) {
        out.push({ name: W + "px: the checks ran", ok: false, why: String(e && e.stack || e) });
      }
        done();
    });
}

// A headless window has a floor on its width and draws a scrollbar, so the tree
// is laid out in an iframe exactly `width` px wide and tall enough never to
// scroll: the iframe's viewport is what the media queries read. `srcdoc` keeps
// the frame same-origin and resolves the sheets against this page's directory.
function page(width) {
    const inner = `<!doctype html><html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<link rel="stylesheet" href="mechanics.css"><link rel="stylesheet" href="skin.css">
<script src="renderer.js"></script></head><body><div id="app"></div>
<script type="application/json" id="fuaran-data">${JSON.stringify({ width, fit: FIT, tree: TREE }).replace(/</g, "\\u003c")}</script>
<script>(${harness.toString()})();</script>
</body></html>`;
    const escaped = inner.replace(/&/g, "&amp;").replace(/"/g, "&quot;");
    return `<!doctype html><html><head><meta charset="utf-8"></head><body style="margin:0">
<iframe id="frame" style="border:0;display:block;width:${width}px;height:8000px" srcdoc="${escaped}"></iframe>
<script>(function poll(n) {
  var d = document.getElementById("frame").contentDocument;
  var r = d && d.body && d.body.getAttribute("data-fuaran-results");
  if (r) document.body.setAttribute("data-fuaran-results", r);
  else if (n < 400) setTimeout(function () { poll(n + 1); }, 25);
})(0);</script>
</body></html>`;
}

const WIDTHS = [1280, 700, 390];

const measure = (browser, { mechanics, skin }) =>
    WIDTHS.flatMap((width) =>
        runPage(browser, page(width), {
            files: { "mechanics.css": mechanics, "skin.css": skin, "renderer.js": bundle },
            flags: ["--virtual-time-budget=60000", "--window-size=1400,1400"]
        }));

/** Each perturbation reverts one rule this phase rests on; the leg must go red on it. */
const PERTURBATIONS = [
    ["a wrapping row becomes a column on a phone",
        /\.fuaran-stack-horizontal:where\(:not\(\.fuaran-stack-wrap\)\) \{/, ".fuaran-stack-horizontal {"],
    ["a grid of one and a declared template are widened to two",
        /\.fuaran-layout-grid:where\(:not\(\.fuaran-layout-grid-declared\):not\(\.fuaran-layout-grid-single\)\) \{/, ".fuaran-layout-grid {"],
    ["a declared template is forced to one column on a phone",
        /(@media \(max-width: 640px\) \{[\s\S]*?)\.fuaran-layout-grid:where\(:not\(\.fuaran-layout-grid-declared\)\) \{/, "$1.fuaran-layout-grid {"],
    ["a masonry of one is widened to two",
        /\.fuaran-layout-masonry:where\(:not\(\.fuaran-layout-masonry-single\)\) \{/, ".fuaran-layout-masonry {"],
    ["a phone keeps two columns: the 768px rule outranks the 640px one",
        /\.fuaran-layout-grid:where\((:not\(\.fuaran-layout-grid-declared\):not\(\.fuaran-layout-grid-single\))\) \{/, ".fuaran-layout-grid$1 {"],
    ["a declared template overflows the page",
        /\.fuaran-layout-grid\.fuaran-layout-grid-declared \{\s*overflow-x: auto;\s*\}/, ""]
];

function main() {
    const browser = browserPath();

    if (!process.argv.includes("--self-test")) {
        const results = measure(browser, sheets);
        const failed = results.filter((r) => !r.ok);
        for (const f of failed) console.log(`  FAIL ${f.name}\n      ${f.why}`);
        console.log(`narrow layout: ${results.length - failed.length}/${results.length} checks green`);
        return results.length > 0 && failed.length === 0 ? 0 : 1;
    }

    let bad = 0;
    for (const [name, from, to] of PERTURBATIONS) {
        const changed = sheets.mechanics.replace(from, to);
        if (changed === sheets.mechanics) {
            console.log(`  SELF-TEST BROKEN: '${name}' no longer finds its rule in the mechanics sheet`);
            bad++;
            continue;
        }
        const red = measure(browser, { ...sheets, mechanics: changed }).filter((r) => !r.ok);
        if (red.length === 0) {
            console.log(`  STAYED GREEN: ${name}`);
            bad++;
        } else console.log(`  red as required: ${name} (${red.length} check(s), e.g. ${red[0].name})`);
    }
    console.log(bad === 0 ? "narrow layout self-test: every perturbation went red" : `narrow layout self-test: ${bad} perturbation(s) proved nothing`);
    return bad === 0 ? 0 : 1;
}

try {
    process.exitCode = main();
} catch (e) {
    console.log(`narrow layout FAILED: ${e.message}`);
    process.exitCode = 1;
}
