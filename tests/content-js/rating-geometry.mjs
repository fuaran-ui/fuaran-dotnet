// ============================================================================
//  The rating control's click layer, laid out and clicked in a real browser.
//
//  A writable rating is a row of stars with a transparent layer of hit cells on
//  top, one cell per score a pointer can enter. Which cell a click reaches is
//  decided by the stylesheet alone, so no DOM stub can see it: this leg lays the
//  control out in a headless Chromium under this checkout's own sheets, clicks
//  the centre of each half star (each star, for a rating without halves), and
//  requires exactly that score. It also clicks the field beside the rating, which
//  a layer contained by nothing would cover.
//
//  Two markups reach the sheet, and both run:
//    * the TypeScript client's, REAL: the embedded bundle mounts a form and its
//      own handler commits, so the score is the state write the host receives;
//    * the F# client's, as a TEMPLATE: that renderer runs only under Fable, where
//      nothing lays out, so its shape is written here and held to the renderer by
//      tests/fable-render/RatingHitLayerTests.fs. Change both together.
//  Each is laid out left to right and right to left; the F# one also bare (no
//  form, as in a filter bar), over ten stars, without halves, and under the
//  mechanics sheet alone, which a host may ship without the skin.
//
//  Run:  node tests/content-js/rating-geometry.mjs [--self-test]
//  Exit: 0 green - 1 a failure, named
//
//  `--self-test` is the go-red half: each perturbation removes one rule from the
//  sheets in memory, and the leg must go RED on it.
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

// What the F# client emits: the control's own class in a form and in a filter bar.
const FORM = "fuaran-form-field-control";
const FILTER = "fuaran-filter-control";

const CASES = [];
for (const dir of ["ltr", "rtl"]) {
    CASES.push({ name: `TypeScript client, form, ${dir}`, mount: true, dir, max: 5, half: true });
    CASES.push({ name: `F# client, form, ${dir}`, className: FORM, dir, max: 5, half: true });
    CASES.push({ name: `F# client, form, ten stars, ${dir}`, className: FORM, dir, max: 10, half: true });
    CASES.push({ name: `F# client, form, whole stars, ${dir}`, className: FORM, dir, max: 5, half: false });
    CASES.push({ name: `F# client, bare, ${dir}`, className: FILTER, dir, max: 5, half: true });
    CASES.push({ name: `F# client, form, mechanics sheet alone, ${dir}`, className: FORM, dir, max: 5, half: true, bareSheet: true });
}

// Runs inside the page, after the bundle.
function harness() {
    var cases = JSON.parse(document.getElementById("fuaran-data").textContent);
    var out = [];
    var done = function () {
        document.body.setAttribute("data-fuaran-results", btoa(unescape(encodeURIComponent(JSON.stringify(out)))));
    };
    var waitFor = function (pred, fn, n) {
        n = n || 0;
        if (pred() || n > 100) fn(); else setTimeout(function () { waitFor(pred, fn, n + 1); }, 20);
    };
    var click = function (x, y) {
        var el = document.elementFromPoint(x, y);
        if (!el) return null;
        ["pointerdown", "mousedown", "pointerup", "mouseup", "click"].forEach(function (t) {
            el.dispatchEvent(new MouseEvent(t, { bubbles: true, cancelable: true, view: window, clientX: x, clientY: y }));
        });
        return el;
    };
    var tree = function (c) {
        return {
            id: "geometry", kind: {
                $type: "Form", onSubmit: { $type: "Chain", ops: [] }, submitLabel: "Save",
                fields: [
                    { id: "beside", label: "Beside", kind: { $type: "Text", value: { $type: "State", key: "beside", defaultValue: "" } } },
                    { id: "stars", label: "Stars", kind: { $type: "Rating", allowHalf: c.half, max: c.max, value: { $type: "State", key: "stars", defaultValue: 0 } } }
                ]
            }
        };
    };
    var template = function (c, host) {
        var step = c.half ? 0.5 : 1, stars = "", hits = "";
        for (var s = 0; s < c.max; s++) stars += '<span class="fuaran-rating-star fuaran-rating-star-empty" aria-hidden="true"></span>';
        for (var h = 1; h <= c.max / step; h++) hits += '<span class="fuaran-rating-hit" data-score="' + h * step + '"></span>';
        host.innerHTML = '<form class="fuaran-form"><fieldset class="fuaran-form-fieldset">' +
            '<div class="fuaran-form-field"><label>Beside</label><input class="fuaran-form-input" type="text"></div>' +
            '<div class="' + (c.className === "fuaran-form-field-control" ? "fuaran-form-field" : "fuaran-filter") + '"><label>Stars</label>' +
            '<span class="' + c.className + ' fuaran-rating" role="slider" tabindex="0" aria-valuenow="0">' + stars +
            '<span class="fuaran-rating-hits" aria-hidden="true">' + hits + "</span></span></div></fieldset></form>";
        host.querySelectorAll(".fuaran-rating-hit").forEach(function (cell) {
            cell.addEventListener("click", function () {
                host.querySelector(".fuaran-rating").setAttribute("aria-valuenow", cell.getAttribute("data-score"));
            });
        });
    };

    var run = function (i) {
        if (i === cases.length) return done();
        var c = cases[i], host = document.createElement("div"), handle = null, wrong = [];
        document.getElementById("skin").disabled = !!c.bareSheet;
        host.dir = c.dir;
        host.style.width = "600px";
        document.body.appendChild(host);
        var finish = function (why) {
            out.push({ name: c.name, ok: !why, why: why || null });
            if (handle) handle.unmount();
            host.remove();
            run(i + 1);
        };
        // The bundle keeps no store: a write goes to the host's runtime, which is where the score is read.
        var written = 0;
        if (c.mount) handle = FuaranRenderer.mount(host, JSON.stringify(tree(c)), {
            onError: function (m) { wrong.push("mount: " + m); },
            runtime: { canDispatch: function () { return true; }, setState: function (key, value) { if (key === "stars") written = value; } }
        });
        else template(c, host);

        waitFor(function () { return !!host.querySelector(".fuaran-rating-hit"); }, function () {
            var rating = host.querySelector(".fuaran-rating"), beside = host.querySelector("input");
            if (!rating || !beside || !host.querySelector(".fuaran-rating-hit"))
                return finish("the rating did not render: " + wrong.join("; ") + host.innerHTML.slice(0, 300));
            var b = beside.getBoundingClientRect();
            if (click(b.left + b.width / 2, b.top + b.height / 2) !== beside) wrong.push("a click on the field beside the rating did not reach it");

            var parts = c.half ? 2 : 1, total = c.max * parts;
            var next = function (n) {
                if (n === total) return finish(wrong.length ? wrong.join("\n      ") : null);
                var star = host.querySelectorAll(".fuaran-rating-star")[Math.floor(n / parts)].getBoundingClientRect();
                // The inline offset of this part's centre, counted from the side reading starts.
                var along = star.width * ((n % parts) + 0.5) / parts;
                click(c.dir === "rtl" ? star.right - along : star.left + along, star.top + star.height / 2);
                var want = (n + 1) / parts;
                var got = c.mount ? written : Number(rating.getAttribute("aria-valuenow"));
                if (got !== want) wrong.push("a click on the centre of score " + want + " left the rating at " + got);
                next(n + 1);
            };
            next(0);
        });
    };
    try { run(0); } catch (e) { out.push({ name: "the harness ran", ok: false, why: String(e && e.stack || e) }); done(); }
}

function page() {
    return `<!doctype html><html><head><meta charset="utf-8">
<link rel="stylesheet" href="mechanics.css"><link rel="stylesheet" href="skin.css" id="skin">
<script src="renderer.js"></script></head><body>
<script type="application/json" id="fuaran-data">${JSON.stringify(CASES).replace(/</g, "\\u003c")}</script>
<script>(${harness.toString()})();</script>
</body></html>`;
}

const measure = (browser, { mechanics, skin }) =>
    runPage(browser, page(), {
        files: { "mechanics.css": mechanics, "skin.css": skin, "renderer.js": bundle },
        flags: ["--virtual-time-budget=60000", "--window-size=1000,900"]
    });

/** Each perturbation removes one rule the click layer rests on; the leg must go red on it. */
const PERTURBATIONS = [
    ["the rating does not contain its click layer", "mechanics",
        /(\.fuaran-rating \{[^}]*?)\n  position: relative;/, "$1"],
    ["the rating is stretched to its field", "mechanics",
        /(\.fuaran-rating \{[^}]*?)\n  width: fit-content;/, "$1"],
    ["the click layer covers the control's padding", "skin",
        /\.fuaran-form-field-control\.fuaran-rating > \.fuaran-rating-hits \{[^}]*\}/, ""]
];

function main() {
    const browser = browserPath();

    if (!process.argv.includes("--self-test")) {
        const results = measure(browser, sheets);
        const failed = results.filter((r) => !r.ok);
        for (const f of failed) console.log(`  FAIL ${f.name}\n      ${f.why}`);
        console.log(`rating geometry: ${results.length - failed.length}/${results.length} layouts green`);
        return results.length === CASES.length && failed.length === 0 ? 0 : 1;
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
        } else console.log(`  red as required: ${name} (${red.length} layout(s), e.g. ${red[0].name})`);
    }
    console.log(bad === 0 ? "rating geometry self-test: every perturbation went red" : `rating geometry self-test: ${bad} perturbation(s) proved nothing`);
    return bad === 0 ? 0 : 1;
}

try {
    process.exitCode = main();
} catch (e) {
    console.log(`rating geometry FAILED: ${e.message}`);
    process.exitCode = 1;
}
