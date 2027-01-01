// ============================================================================
//  The shipped-browser-script harness (Phase 1648).
//
//  Runs the three JavaScript files this repo ships to a reader's browser
//  against the DOM stub beside this file, and asserts what they DO. Before this
//  harness they had no behavioural coverage at all: Phase 1532 could add only a
//  source-shape guard, and the defect that motivated the harness — a
//  server-driven `ReadFileBody` that resolved to a `<label>`, found no `files`
//  and broke out in silence — has a perfectly ordinary shape.
//
//  Node stdlib only (`vm`, `fs`, `assert`). No npm install exists on this side
//  of the repo and this must not create one.
//
//  Run:  node tests/content-js/run.mjs
//  Exit: 0 all green · 1 a failure, named
//
//  ── The go-red half ────────────────────────────────────────────────────────
//  `--self-test` perturbs each subject in memory and asserts the harness turns
//  RED. A harness whose falsifier is unnamed is not a check, and a DOM stub is
//  exactly the kind of test double that can pass by understanding nothing. The
//  gate runs both halves.
// ============================================================================

import { readFileSync } from "node:fs";
import { fileURLToPath } from "node:url";
import { dirname, join } from "node:path";
import vm from "node:vm";
import assert from "node:assert/strict";

import { StubElement, StubDocument, StubFileReader, stubFile } from "./dom-stub.mjs";

const here = dirname(fileURLToPath(import.meta.url));
const repoRoot = join(here, "..", "..");

const SUBJECTS = {
    liveShim: join(repoRoot, "src", "Fuaran.UI.ServerDriven", "content", "fuaran-live-patch.js"),
    imageExpand: join(repoRoot, "src", "Fuaran.UI.Renderer", "content", "fuaran-image-expand.js"),
    referenceTables: join(repoRoot, "src", "Fuaran.UI.Renderer", "content", "fuaran-reference-tables.js")
};

/** Build a browser-ish context and evaluate `source` in it. Returns the context. */
function loadInto(source, { document = new StubDocument(), extras = {} } = {}) {
    const consoleErrors = [];
    const sandbox = {
        document,
        FileReader: StubFileReader,
        setTimeout,
        clearTimeout,
        console: {
            log: () => {},
            warn: () => {},
            error: (...args) => consoleErrors.push(args.join(" "))
        },
        MutationObserver: class {
            constructor(cb) {
                this.cb = cb;
            }
            observe() {}
            disconnect() {}
        },
        ...extras
    };
    sandbox.window = sandbox;
    sandbox.globalThis = sandbox;
    sandbox.self = sandbox;
    const context = vm.createContext(sandbox);
    vm.runInContext(source, context, { filename: "subject.js" });
    context.__consoleErrors = consoleErrors;
    return context;
}

const read = (key) => readFileSync(SUBJECTS[key], "utf8");

/** A rendered node with a tooltip: `<div marker><h2>before</h2><span>a hint</span></div>`. */
function nodeWithHint() {
    const document = new StubDocument();
    const wrapper = new StubElement("div", { "data-fuaran-node-id": "n1", class: "fuaran-node" });
    const body = new StubElement("h2", { class: "fuaran-heading" });
    const hint = new StubElement("span", { role: "tooltip" });
    body.textContent = "before";
    hint.textContent = "a hint";
    wrapper.appendChild(body);
    wrapper.appendChild(hint);
    document.body.appendChild(wrapper);
    return { document, body, hint };
}

// ─── The cases ──────────────────────────────────────────────────────────────
//
// Each case is `{ name, run }`. `run` throws to fail. `mutate` (optional) is
// the perturbation `--self-test` applies to the subject source: the case MUST
// go red under it, or the case is not testing what it claims.

const cases = [
    {
        name: "ReadFileBody reads the body from the upload's own <input type=file>",
        subject: "liveShim",
        // The old resolution: take whatever `byId` answered with. Under this the
        // wrapper <label> has no `files`, so nothing is sent.
        mutate: (src) =>
            src.replace(
                /var host = byId\(fx\.nodeId\);[\s\S]*?var file = input\.files && input\.files\[0\];/,
                "var input = byId(fx.nodeId);\n        var file = input && input.files && input.files[0];"
            ),
        run: (source) => {
            const document = new StubDocument();

            // The markup BOTH SSR hosts emit: the node marker on the wrapper
            // <label>, the file control inside it. This shape is the whole
            // point of the case — it is why the old `byId` resolution failed.
            const wrapper = new StubElement("label", {
                "data-fuaran-node-id": "upload-1",
                class: "fuaran-file-upload"
            });
            const input = new StubElement("input", { type: "file", class: "fuaran-file-upload-input" });
            input.files = [stubFile("notes.txt", "hello from the reader")];
            input.files.length = 1;
            wrapper.appendChild(input);
            document.body.appendChild(wrapper);

            const context = loadInto(source, { document });
            const sent = [];
            context.window.FuaranLive.performEffects(
                [{ kind: "ReadFileBody", nodeId: "upload-1", encoding: "Text" }],
                (event) => sent.push(event)
            );

            assert.equal(sent.length, 1, "exactly one LiveEvent is sent back for one ReadFileBody effect");
            assert.equal(sent[0].nodeId, "upload-1");
            assert.equal(sent[0].event, "file-read");
            assert.equal(sent[0].payload.body, "hello from the reader", "the BODY is what the continuation consumes");
            assert.equal(sent[0].payload.encoding, "Text");
            assert.equal(sent[0].payload.count, 1, "the selection's shape rides with the body (Phase 1548)");
            assert.equal(sent[0].payload.size, 21);
        }
    },
    {
        name: "ReadFileBody on a node with no file control REFUSES LOUDLY",
        subject: "liveShim",
        // Removing the console.error is exactly the silence this case exists to
        // forbid — and it must be visible as a failure, not as a quieter pass.
        mutate: (src) => src.replace(/global\.console && global\.console\.error/, "false"),
        run: (source) => {
            const document = new StubDocument();
            const wrapper = new StubElement("div", { "data-fuaran-node-id": "not-an-upload" });
            document.body.appendChild(wrapper);

            const context = loadInto(source, { document });
            const sent = [];
            context.window.FuaranLive.performEffects(
                [{ kind: "ReadFileBody", nodeId: "not-an-upload", encoding: "Text" }],
                (event) => sent.push(event)
            );

            assert.equal(sent.length, 0, "nothing is sent — there is no body to send");
            assert.equal(
                context.__consoleErrors.length,
                1,
                "and the shim SAYS SO. Breaking out silently is the defect Phase 1648 fixed: a continuation that never fires, with no observable anywhere"
            );
            assert.match(context.__consoleErrors[0], /ReadFileBody/);
            assert.match(context.__consoleErrors[0], /not-an-upload/, "the message names the node, which is the diagnosis");
        }
    },
    {
        name: "ReadFileBody on a resolved input with NO selection stays quiet",
        subject: "liveShim",
        run: (source) => {
            const document = new StubDocument();
            const wrapper = new StubElement("label", { "data-fuaran-node-id": "upload-2" });
            const input = new StubElement("input", { type: "file" });
            input.files = [];
            wrapper.appendChild(input);
            document.body.appendChild(wrapper);

            const context = loadInto(source, { document });
            const sent = [];
            context.window.FuaranLive.performEffects(
                [{ kind: "ReadFileBody", nodeId: "upload-2", encoding: "Text" }],
                (event) => sent.push(event)
            );

            assert.equal(sent.length, 0, "nothing selected, nothing sent");
            assert.equal(
                context.__consoleErrors.length,
                0,
                "and NO error — the reader simply has not picked a file yet, which is the one outcome the old silence was right about"
            );
        }
    },
    {
        name: "the image-expand enhancement binds one click listener, and only one across two loads",
        subject: "imageExpand",
        mutate: (src) => src.replace(/if \(document\.documentElement\.getAttribute\(BOUND\) === 'true'\) \{\s*return;\s*\}/, ""),
        run: (source) => {
            const document = new StubDocument();
            loadInto(source, { document });
            assert.equal(document.listenerCount("click"), 1, "one delegated listener after the first load");

            // A page that both bundles the file and follows the README's
            // <script src> line loads it twice. That is ordinary, and it used to
            // bind twice — after which one click ran the expansion twice.
            loadInto(source, { document });
            assert.equal(
                document.listenerCount("click"),
                1,
                "still ONE after a second load — the double-load guard leaves the first load's listener in charge"
            );
            assert.equal(document.documentElement.getAttribute("data-fuaran-image-expand-bound"), "true");
        }
    },
    {
        name: "the table-sort enhancement observes once across two loads",
        subject: "referenceTables",
        mutate: (src) => src.replace(/document\.documentElement\.setAttribute\(OBSERVED, 'true'\);/, ""),
        run: (source) => {
            const document = new StubDocument();
            loadInto(source, { document });
            assert.equal(
                document.documentElement.getAttribute("data-fuaran-tables-observed"),
                "true",
                "the document-level marker is set on the first load"
            );

            // The per-table marker already made a second observer harmless; the
            // document marker makes it absent. Loading twice must not change
            // the marker or throw.
            loadInto(source, { document });
            assert.equal(document.documentElement.getAttribute("data-fuaran-tables-observed"), "true");
        }
    },

    {
        // Phase 2592 — a cited cell's label is the cell's first child. It is hidden, but
        // textContent reads it, so a sort keyed on textContent would order by the label.
        name: "the table sort keys on a cited cell's value, not its hidden label",
        subject: "referenceTables",
        mutate: (src) => src.replace("keyOf(cellText(c))", "keyOf(c.textContent)"),
        run: (source) => {
            const document = new StubDocument();
            const cell = (text, label) => {
                const td = new StubElement("td");
                if (label) {
                    const span = new StubElement("span", { class: "fuaran-cited-label" });
                    span.textContent = label + " ";
                    td.appendChild(span);
                }
                td.appendChild(Object.assign(new StubElement("span"), { _text: text }));
                return td;
            };
            const row = (td) => {
                const tr = new StubElement("tr");
                tr.cells = [td];
                return tr;
            };
            // The labels order the rows one way and the values the other.
            const first = row(cell("20", "A figure"));
            const second = row(cell("3", "Z figure"));
            const th = new StubElement("th");
            const tbody = new StubElement("tbody");
            tbody.rows = [first, second];
            const appended = [];
            tbody.appendChild = (r) => appended.push(r);
            const table = new StubElement("table", {
                class: "fuaran-table",
                "data-fuaran-sort-column": "0",
                "data-fuaran-sort-direction": "asc"
            });
            table.tHead = { rows: [{ cells: [th] }] };
            table.tBodies = [tbody];
            document.documentElement.appendChild(table);
            loadInto(source, { document });
            assert.deepEqual(
                appended.slice(-2),
                [second, first],
                "ascending by value puts 3 before 20, where the labels would put 20 first"
            );
        }
    },

    // ─── Phase 2526: the granular patches ───────────────────────────────────
    //
    // The markup both SSR hosts emit for a node: the marker on a wrapper, the
    // body element first, the tooltip hint after it.
    {
        name: "SetText writes a node's body element and leaves its tooltip hint",
        subject: "liveShim",
        mutate: (src) => src.replace("bodyOf(e).textContent = p.text", "e.textContent = p.text"),
        run: (source) => {
            const { document, body, hint } = nodeWithHint();
            loadInto(source, { document }).window.FuaranLive.applyPatches([
                { kind: "SetText", nodeId: "n1", text: "after" }
            ]);

            assert.equal(body.textContent, "after");
            assert.deepEqual(body.parentNode.children, [body, hint], "the wrapper keeps both children");
            assert.equal(hint.textContent, "a hint", "the hint is untouched");
        }
    },
    {
        name: "SetAttr writes a node's body element, not its wrapper",
        subject: "liveShim",
        mutate: (src) => src.replace("bodyOf(e).setAttribute(p.name, p.value)", "e.setAttribute(p.name, p.value)"),
        run: (source) => {
            const { document, body } = nodeWithHint();
            loadInto(source, { document }).window.FuaranLive.applyPatches([
                { kind: "SetAttr", nodeId: "n1", name: "class", value: "fuaran-heading-lead" }
            ]);

            assert.equal(body.getAttribute("class"), "fuaran-heading-lead");
            assert.equal(body.parentNode.getAttribute("class"), "fuaran-node", "the wrapper's class is its own");
        }
    },
    {
        name: "RemoveAttr clears a node's body element, not its wrapper",
        subject: "liveShim",
        mutate: (src) => src.replace("bodyOf(e).removeAttribute(p.name)", "e.removeAttribute(p.name)"),
        run: (source) => {
            const { document, body } = nodeWithHint();
            body.setAttribute("rel", "noopener");
            body.parentNode.setAttribute("rel", "the wrapper's");
            loadInto(source, { document }).window.FuaranLive.applyPatches([
                { kind: "RemoveAttr", nodeId: "n1", name: "rel" }
            ]);

            assert.equal(body.hasAttribute("rel"), false);
            assert.equal(body.parentNode.getAttribute("rel"), "the wrapper's");
        }
    },
    {
        // Form validation addresses the field marker, and the field error is a
        // property of that element whatever it holds (Phase 156).
        name: "a form field's SetAttr stays on the field itself",
        subject: "liveShim",
        mutate: (src) => src.replace("(el.hasAttribute(ATTR) && el.firstElementChild) || el", "el.firstElementChild || el"),
        run: (source) => {
            const document = new StubDocument();
            const field = new StubElement("div", { "data-fuaran-field": "name" });
            const input = new StubElement("input", { type: "text" });
            field.appendChild(input);
            document.body.appendChild(field);

            loadInto(source, { document }).window.FuaranLive.applyPatches([
                { kind: "SetAttr", nodeId: "name", name: "data-fuaran-field-error", value: "Required." }
            ]);

            assert.equal(field.getAttribute("data-fuaran-field-error"), "Required.");
            assert.equal(input.hasAttribute("data-fuaran-field-error"), false);
        }
    },
    {
        // Phase 2537: AppendText appends delta to the body element without replacing
        // the wrapper or its tooltip sibling.
        name: "a node's AppendText appends to its body, leaving the wrapper and hint intact",
        subject: "liveShim",
        mutate: (src) => src.replace('case "AppendText": {', 'case "AppendText": { break;'),
        run: (source) => {
            const document = new StubDocument();
            const wrapper = new StubElement("div", { "data-fuaran-node-id": "reply-1" });
            const body = new StubElement("span");
            body.textContent = "Hello";
            const hint = new StubElement("span", { class: "fuaran-tooltip" });
            hint.textContent = "a hint";
            wrapper.appendChild(body);
            wrapper.appendChild(hint);
            document.body.appendChild(wrapper);

            loadInto(source, { document }).window.FuaranLive.applyPatches([
                { kind: "AppendText", nodeId: "reply-1", delta: " world" },
                { kind: "AppendText", nodeId: "reply-1", delta: "" },
                { kind: "AppendText", nodeId: "reply-1", delta: "!" }
            ]);

            assert.equal(body.textContent, "Hello world!");
            assert.equal(hint.textContent, "a hint");
            assert.equal(wrapper.children.length, 2);
        }
    },

    // ─── Phase 3063: Map node index, FIFO re-entrancy queue, wrapper/slot/range patches ──
    {
        name: "the per-root Map node index resolves indexed nodes with zero querySelector scans and beats same-id fields",
        subject: "liveShim",
        mutate: (src) => src.replace("var cached = nodeIndex.get(nodeId);", "var cached = null;"),
        run: (source) => {
            const document = new StubDocument();
            // A field and a node sharing id "n1": data-fuaran-node-id must win via the index.
            const field = new StubElement("div", { "data-fuaran-field": "n1" });
            field.textContent = "field";
            document.body.appendChild(field);

            const box = new StubElement("div", { "data-fuaran-node-id": "box-1", class: "fuaran-node" });
            const boxBody = new StubElement("section", { class: "fuaran-box" });
            const boxHeader = new StubElement("header", { class: "fuaran-card-heading" });
            boxHeader.textContent = "Sites";
            const boxContent = new StubElement("div", { class: "fuaran-card-body" });
            const n1 = new StubElement("div", { "data-fuaran-node-id": "n1" });
            const n1Body = new StubElement("span");
            n1Body.textContent = "before";
            n1.appendChild(n1Body);
            const c2 = new StubElement("div", { "data-fuaran-node-id": "c2" });
            c2.appendChild(new StubElement("span"));
            const c3 = new StubElement("div", { "data-fuaran-node-id": "c3" });
            c3.appendChild(new StubElement("span"));
            boxContent.appendChild(n1);
            boxContent.appendChild(c2);
            boxContent.appendChild(c3);
            boxBody.appendChild(boxHeader);
            boxBody.appendChild(boxContent);
            box.appendChild(boxBody);
            document.body.appendChild(box);

            const context = loadInto(source, { document });
            let scans = 0;
            const origQuerySelector = document.querySelector.bind(document);
            document.querySelector = (sel) => {
                scans += 1;
                return origQuerySelector(sel);
            };

            context.window.FuaranLive.applyPatches([
                { kind: "SetText", nodeId: "n1", text: "indexed" },
                { kind: "SetWrapperAttr", nodeId: "box-1", name: "dir", value: "rtl" },
                { kind: "SetSlotText", nodeId: "box-1", slot: "heading", text: "Renamed" },
                { kind: "RemoveNode", nodeId: "c3" },
                { kind: "RemoveRange", parentId: "box-1", start: 0, count: 2 }
            ]);

            assert.equal(scans, 0, "every indexed node lookup resolved in O(1) without document.querySelector");
            assert.equal(n1Body.textContent, "indexed", "the node beat the same-id form field");
            assert.equal(field.textContent, "field", "the same-id form field was untouched");
            assert.equal(box.getAttribute("dir"), "rtl");
            assert.equal(boxHeader.textContent, "Renamed");
            assert.equal(boxContent.children.length, 0);

            // Removed nodes were evicted from the Map: patching detached c2 does not mutate it.
            context.window.FuaranLive.applyPatches([{ kind: "SetText", nodeId: "c2", text: "ghost" }]);
            assert.equal(c2.firstElementChild.textContent, "", "evicted detached node is not written");
        }
    },
    {
        name: "byId evicts a stale Map entry when its element was detached outside the shim",
        subject: "liveShim",
        mutate: (src) =>
            src.replace(
                "if (inDoc(cached) && cached.getAttribute(ATTR) === nodeId) return cached;",
                "return cached;"
            ),
        run: (source) => {
            const document = new StubDocument();
            const oldNode = new StubElement("div", { "data-fuaran-node-id": "swap-1" });
            const oldBody = new StubElement("span");
            oldBody.textContent = "stale";
            oldNode.appendChild(oldBody);
            document.body.appendChild(oldNode);

            const context = loadInto(source, { document });
            // External DOM swap (as when a host or test harness replaces innerHTML without start()).
            oldNode.remove();
            const freshNode = new StubElement("div", { "data-fuaran-node-id": "swap-1" });
            const freshBody = new StubElement("span");
            freshBody.textContent = "before";
            freshNode.appendChild(freshBody);
            document.body.appendChild(freshNode);

            context.window.FuaranLive.applyPatches([{ kind: "SetText", nodeId: "swap-1", text: "after" }]);
            assert.equal(freshBody.textContent, "after", "the live replacement receives the patch");
            assert.equal(oldBody.textContent, "stale", "the detached element was evicted, not written");
        }
    },
    {
        name: "applyPatches queues re-entrant calls fired by synchronous focus events in FIFO order",
        subject: "liveShim",
        mutate: (src) =>
            src.replace(
                "if (applying) {\n      pendingPatches.push(patches);\n      return;\n    }",
                ""
            ),
        run: (source) => {
            const document = new StubDocument();
            const log = new StubElement("div", { "data-fuaran-node-id": "log" });
            const logBody = new StubElement("span");
            log.appendChild(logBody);
            const srcBox = new StubElement("div", { "data-fuaran-node-id": "src-box" });
            const destBox = new StubElement("div", { "data-fuaran-node-id": "dest-box" });
            const item = new StubElement("div", { "data-fuaran-node-id": "item-1" });
            const btn = new StubElement("button");
            item.appendChild(btn);
            srcBox.appendChild(item);
            document.body.appendChild(log);
            document.body.appendChild(srcBox);
            document.body.appendChild(destBox);

            const context = loadInto(source, { document });
            document.activeElement = btn;
            let firedDuringMove = false;
            btn.addEventListener("focus", () => {
                firedDuringMove = true;
                context.window.FuaranLive.applyPatches([
                    { kind: "SetText", nodeId: "log", text: "second-frame-from-focus" }
                ]);
            });

            context.window.FuaranLive.applyPatches([
                { kind: "SetText", nodeId: "log", text: "first-frame-start" },
                { kind: "MoveNode", nodeId: "item-1", newParentId: "dest-box", position: 0 },
                { kind: "SetText", nodeId: "log", text: "first-frame-end" }
            ]);

            assert.equal(firedDuringMove, true, "moveInto fallback synchronously re-focused btn mid-frame");
            assert.equal(
                logBody.textContent,
                "second-frame-from-focus",
                "the outer frame finished first-frame-end before draining the queued focus frame"
            );
        }
    },
    {
        name: "SetWrapperAttr and RemoveWrapperAttr write the wrapper element, leaving the body untouched",
        subject: "liveShim",
        mutate: (src) =>
            src.replace(
                'case "SetWrapperAttr": { var e = byId(p.nodeId); if (e) e.setAttribute(p.name, p.value); break; }',
                'case "SetWrapperAttr": { var e = byId(p.nodeId); if (e) bodyOf(e).setAttribute(p.name, p.value); break; }'
            ),
        run: (source) => {
            const { document, body, hint } = nodeWithHint();
            const wrapper = body.parentNode;
            const context = loadInto(source, { document });

            context.window.FuaranLive.applyPatches([
                { kind: "SetWrapperAttr", nodeId: "n1", name: "class", value: "fuaran-node fuaran-tone-brand" },
                { kind: "SetWrapperAttr", nodeId: "n1", name: "dir", value: "rtl" }
            ]);
            assert.equal(wrapper.getAttribute("class"), "fuaran-node fuaran-tone-brand");
            assert.equal(wrapper.getAttribute("dir"), "rtl");
            assert.equal(body.getAttribute("class"), "fuaran-heading", "body class is untouched");
            assert.equal(body.hasAttribute("dir"), false);
            assert.equal(hint.textContent, "a hint");

            context.window.FuaranLive.applyPatches([
                { kind: "RemoveWrapperAttr", nodeId: "n1", name: "dir" }
            ]);
            assert.equal(wrapper.hasAttribute("dir"), false);
        }
    },
    {
        name: "SetSlotText writes a container's leading <header> or <summary> and never touches a child node",
        subject: "liveShim",
        mutate: (src) => src.replace("h.textContent = p.text;", ""),
        run: (source) => {
            const document = new StubDocument();

            // 1. Headed Box (<header>) + tooltip sibling on wrapper.
            const card = new StubElement("div", { "data-fuaran-node-id": "card-1" });
            const cardBody = new StubElement("section", { class: "fuaran-box" });
            const header = new StubElement("header", { class: "fuaran-card-heading" });
            header.textContent = "Old card";
            const inner = new StubElement("div", { class: "fuaran-card-body" });
            const child = new StubElement("div", { "data-fuaran-node-id": "child-1" });
            const childSpan = new StubElement("span");
            childSpan.textContent = "child text";
            child.appendChild(childSpan);
            inner.appendChild(child);
            cardBody.appendChild(header);
            cardBody.appendChild(inner);
            const hint = new StubElement("span", { role: "tooltip" });
            hint.textContent = "card hint";
            card.appendChild(cardBody);
            card.appendChild(hint);
            document.body.appendChild(card);

            // 2. Disclosure (<summary>).
            const disc = new StubElement("div", { "data-fuaran-node-id": "disc-1" });
            const details = new StubElement("details", { class: "fuaran-disclosure" });
            const summary = new StubElement("summary", { class: "fuaran-disclosure-summary" });
            summary.textContent = "Old summary";
            details.appendChild(summary);
            disc.appendChild(details);
            document.body.appendChild(disc);

            // 3. Unheaded Box whose first child inside bodyOf is a marked child node.
            const unheaded = new StubElement("div", { "data-fuaran-node-id": "box-plain" });
            const plainBody = new StubElement("div", { class: "fuaran-box" });
            const firstKid = new StubElement("header", { "data-fuaran-node-id": "kid-h" });
            firstKid.textContent = "keep me";
            plainBody.appendChild(firstKid);
            unheaded.appendChild(plainBody);
            document.body.appendChild(unheaded);

            loadInto(source, { document }).window.FuaranLive.applyPatches([
                { kind: "SetSlotText", nodeId: "card-1", slot: "heading", text: "New card" },
                { kind: "SetSlotText", nodeId: "disc-1", slot: "heading", text: "New summary" },
                { kind: "SetSlotText", nodeId: "box-plain", slot: "heading", text: "Must not overwrite child" }
            ]);

            assert.equal(header.textContent, "New card");
            assert.equal(childSpan.textContent, "child text", "card body children untouched");
            assert.equal(hint.textContent, "card hint", "wrapper tooltip untouched");
            assert.equal(summary.textContent, "New summary");
            assert.equal(firstKid.textContent, "keep me", "marked child node is never treated as a heading slot");
        }
    },
    {
        name: "RemoveRange deletes a contiguous child slice and fast-clears without losing container heading or tooltip",
        subject: "liveShim",
        mutate: (src) => src.replace('case "RemoveRange": {', 'case "RemoveRange": { break;'),
        run: (source) => {
            const document = new StubDocument();
            const card = new StubElement("div", { "data-fuaran-node-id": "card-r" });
            const section = new StubElement("section", { class: "fuaran-box" });
            const header = new StubElement("header", { class: "fuaran-card-heading" });
            header.textContent = "Sites";
            const holder = new StubElement("div", { class: "fuaran-card-body" });
            for (const id of ["s0", "s1", "s2", "s3"]) {
                const k = new StubElement("div", { "data-fuaran-node-id": id });
                k.appendChild(new StubElement("span"));
                holder.appendChild(k);
            }
            section.appendChild(header);
            section.appendChild(holder);
            const hint = new StubElement("span", { role: "tooltip" });
            hint.textContent = "hint";
            card.appendChild(section);
            card.appendChild(hint);
            document.body.appendChild(card);

            const context = loadInto(source, { document });
            // Slice removal (middle 2 children: s1, s2).
            context.window.FuaranLive.applyPatches([
                { kind: "RemoveRange", parentId: "card-r", start: 1, count: 2 }
            ]);
            assert.deepEqual(
                holder.children.map((c) => c.getAttribute("data-fuaran-node-id")),
                ["s0", "s3"]
            );

            // Full clear (remaining 2 children: s0, s3) via holder.textContent = "".
            context.window.FuaranLive.applyPatches([
                { kind: "RemoveRange", parentId: "card-r", start: 0, count: 2 }
            ]);
            assert.equal(holder.children.length, 0);
            assert.equal(header.textContent, "Sites", "container heading preserved across fast clear");
            assert.equal(hint.textContent, "hint", "wrapper tooltip preserved across fast clear");
        }
    },

    // ─── Phase 3361: heartbeat ignore + missed-heartbeat lost-connection ────
    {
        name: "live shim ignores heartbeat and ping frames with zero patch, effect, pending, or seq side-effects",
        subject: "liveShim",
        mutate: (src) =>
            src.replace(
                "if (isHeartbeatFrame(frame)) {\n        handleHeartbeat();\n        return;\n      }",
                "if (false) {\n        handleHeartbeat();\n        return;\n      }"
            ),
        run: (source) => {
            const document = new StubDocument();
            const wrapper = new StubElement("div", { "data-fuaran-node-id": "n1", "data-fuaran-pending": "" });
            const body = new StubElement("span");
            body.textContent = "steady";
            wrapper.appendChild(body);
            document.body.appendChild(wrapper);

            // Deterministic fake timer clock so the test runs in <1ms with zero sleeps.
            let now = 0;
            let nextId = 1;
            const timers = new Map();
            const fakeSetTimeout = (fn, ms) => {
                const id = nextId++;
                timers.set(id, { at: now + ms, fn });
                return id;
            };
            const fakeClearTimeout = (id) => timers.delete(id);
            const advance = (ms) => {
                const target = now + ms;
                while (true) {
                    let earliestId = null;
                    let earliest = null;
                    for (const [id, t] of timers.entries()) {
                        if (t.at <= target && (!earliest || t.at < earliest.at)) {
                            earliest = t;
                            earliestId = id;
                        }
                    }
                    if (!earliest) break;
                    timers.delete(earliestId);
                    now = earliest.at;
                    earliest.fn();
                }
                now = target;
            };

            const streams = [];
            class StubEventSource {
                constructor(url) {
                    this.url = url;
                    this.closed = false;
                    this.listeners = new Map();
                    streams.push(this);
                }
                addEventListener(type, fn) {
                    const list = this.listeners.get(type) || [];
                    list.push(fn);
                    this.listeners.set(type, list);
                }
                fire(type, ev) {
                    for (const fn of this.listeners.get(type) || []) fn(ev);
                }
                close() {
                    this.closed = true;
                }
            }

            const context = loadInto(source, {
                document,
                extras: {
                    EventSource: StubEventSource,
                    setTimeout: fakeSetTimeout,
                    clearTimeout: fakeClearTimeout,
                    addEventListener: () => {}
                }
            });

            // 1. SSE adapter with heartbeatIntervalMs: regular heartbeat events keep stream connected past 3x interval.
            const adapter = context.window.FuaranLive.start({
                streamUrl: "/live/stream",
                sendUrl: "/live/event",
                heartbeatIntervalMs: 50
            });
            const es = streams[0];
            es.onopen();
            assert.equal(context.window.FuaranLive.isConnected(), true);
            assert.equal(document.documentElement.hasAttribute("data-fuaran-disconnected"), false);

            // Seed seq=7 via a patch frame, then re-arm pending to prove heartbeats do not clear it.
            es.fire("patch", { data: JSON.stringify({ seq: 7, patches: [], effects: [] }) });
            assert.equal(adapter.getSeq(), 7);
            wrapper.setAttribute("data-fuaran-pending", "");

            // Five heartbeat intervals (250ms > 3 * 50ms = 150ms): stream stays connected, state untouched.
            for (let i = 0; i < 5; i++) {
                advance(40);
                es.fire("heartbeat", {});
            }
            assert.equal(context.window.FuaranLive.isConnected(), true, "heartbeats keep the stream connected past 3x interval");
            assert.equal(es.closed, false, "healthy stream receiving heartbeats is not closed");
            assert.equal(body.textContent, "steady", "heartbeat mutates no DOM");
            assert.equal(wrapper.hasAttribute("data-fuaran-pending"), true, "heartbeat does not clear in-flight pending marker");
            assert.equal(adapter.getSeq(), 7, "heartbeat leaves lastSeq untouched");

            // 2. Frame-level heartbeat / ping frames passed through a custom adapter are ignored without side-effects.
            let customOnFrame = null;
            let customOnState = null;
            context.window.FuaranLive.start({ streamUrl: "/ws", sendUrl: "/ws", heartbeatIntervalMs: 50 }, () => ({
                connect: (onFrame, onState) => {
                    customOnFrame = onFrame;
                    customOnState = onState;
                    return { close: () => {} };
                },
                send: () => {},
                getSeq: () => 7
            }));
            customOnState(true);
            wrapper.setAttribute("data-fuaran-pending", "");
            for (const hb of [
                { kind: "heartbeat" },
                { kind: "ping" },
                { type: "heartbeat" },
                { type: "ping" },
                ": heartbeat\n\n",
                null
            ]) {
                advance(40);
                customOnFrame(hb);
            }
            assert.equal(context.window.FuaranLive.isConnected(), true, "heartbeat/ping frames refresh liveness");
            assert.equal(wrapper.hasAttribute("data-fuaran-pending"), true, "heartbeat/ping frames do not clear pending");
            assert.equal(body.textContent, "steady", "heartbeat/ping frames apply no patches");
        }
    },
    {
        name: "live shim treats missed heartbeats over 3x interval as a lost connection and never false-positives on default EventSource",
        subject: "liveShim",
        mutate: (src) =>
            src.replace(
                "function onMissedHeartbeat() {\n      watchdog = null;\n      if (stopped) return;\n      setConnectionState(false);",
                "function onMissedHeartbeat() {\n      watchdog = null;\n      return;"
            ),
        run: (source) => {
            const document = new StubDocument();

            let now = 0;
            let nextId = 1;
            const timers = new Map();
            const fakeSetTimeout = (fn, ms) => {
                const id = nextId++;
                timers.set(id, { at: now + ms, fn });
                return id;
            };
            const fakeClearTimeout = (id) => timers.delete(id);
            const advance = (ms) => {
                const target = now + ms;
                while (true) {
                    let earliestId = null;
                    let earliest = null;
                    for (const [id, t] of timers.entries()) {
                        if (t.at <= target && (!earliest || t.at < earliest.at)) {
                            earliest = t;
                            earliestId = id;
                        }
                    }
                    if (!earliest) break;
                    timers.delete(earliestId);
                    now = earliest.at;
                    earliest.fn();
                }
                now = target;
            };

            const streams = [];
            class StubEventSource {
                constructor(url) {
                    this.url = url;
                    this.closed = false;
                    this.listeners = new Map();
                    streams.push(this);
                }
                addEventListener(type, fn) {
                    const list = this.listeners.get(type) || [];
                    list.push(fn);
                    this.listeners.set(type, list);
                }
                fire(type, ev) {
                    for (const fn of this.listeners.get(type) || []) fn(ev);
                }
                close() {
                    this.closed = true;
                }
            }

            const context = loadInto(source, {
                document,
                extras: {
                    EventSource: StubEventSource,
                    setTimeout: fakeSetTimeout,
                    clearTimeout: fakeClearTimeout,
                    addEventListener: () => {}
                }
            });

            assert.equal(context.window.FuaranLive.HEARTBEAT_MISS_MULTIPLIER, 3, "documented 3x miss multiplier");

            // 1. Default EventSource without heartbeatIntervalMs: browser swallows SSE comments,
            // so a quiet stream must NEVER false-positive disconnect.
            context.window.FuaranLive.start({ streamUrl: "/live/stream", sendUrl: "/live/event" });
            const quietEs = streams[0];
            quietEs.onopen();
            assert.equal(context.window.FuaranLive.isConnected(), true);
            advance(600000); // 10 quiet minutes
            assert.equal(context.window.FuaranLive.isConnected(), true, "default EventSource does not false-positive on quiet comment stream");
            assert.equal(quietEs.closed, false, "default EventSource stays open");

            // 2. Heartbeat-monitored SSE stream: 3x interval (150ms) of silence marks lost, closes old, reconnects.
            context.window.FuaranLive.start({
                streamUrl: "/live/stream",
                sendUrl: "/live/event",
                heartbeatIntervalMs: 50
            });
            const es1 = streams[1];
            es1.onopen();
            assert.equal(context.window.FuaranLive.isConnected(), true);
            advance(149);
            assert.equal(context.window.FuaranLive.isConnected(), true, "still connected just before 3x interval");
            assert.equal(es1.closed, false);

            advance(1); // crosses 150ms = 3 * 50ms
            assert.equal(context.window.FuaranLive.isConnected(), false, "missed heartbeat past 3x interval marks connection lost");
            assert.equal(
                document.documentElement.hasAttribute("data-fuaran-disconnected"),
                true,
                "disconnected banner attribute is set"
            );
            assert.equal(es1.closed, true, "stale EventSource is closed");
            assert.equal(streams.length, 3, "sseAdapter opens a fresh EventSource to reconnect");
            streams[2].onopen();
            assert.equal(context.window.FuaranLive.isConnected(), true, "reconnected stream restores connected state");
            assert.equal(document.documentElement.hasAttribute("data-fuaran-disconnected"), false);

            // 3. Custom adapter (WS-shaped, close only): missed heartbeat marks lost and closes socket.
            let wsClosed = 0;
            let wsOnState = null;
            context.window.FuaranLive.start({ streamUrl: "/live/ws", sendUrl: "/live/ws", heartbeatIntervalMs: 50 }, () => ({
                connect: (_onFrame, onState) => {
                    wsOnState = onState;
                    return { close: () => { wsClosed += 1; } };
                },
                send: () => {},
                getSeq: () => 0
            }));
            wsOnState(true);
            advance(150);
            assert.equal(context.window.FuaranLive.isConnected(), false, "WS adapter marked disconnected after 3x silence");
            assert.equal(wsClosed, 1, "WS adapter socket closed on missed heartbeat");
        }
    }
];

// ─── The runner ─────────────────────────────────────────────────────────────

const selfTest = process.argv.includes("--self-test");
let failures = 0;

for (const c of cases) {
    const source = read(c.subject);

    if (selfTest) {
        if (!c.mutate) {
            console.log(`  ~  ${c.name} — no perturbation declared (skipped in --self-test)`);
            continue;
        }
        const perturbed = c.mutate(source);
        if (perturbed === source) {
            console.log(`  ✗  ${c.name} — the perturbation matched NOTHING, so it proves nothing`);
            failures += 1;
            continue;
        }
        let wentRed = false;
        try {
            c.run(perturbed);
        } catch {
            wentRed = true;
        }
        if (wentRed) {
            console.log(`  ✓  ${c.name} — goes red when the behaviour is removed`);
        } else {
            console.log(`  ✗  ${c.name} — STAYED GREEN against a subject with the behaviour removed`);
            failures += 1;
        }
        continue;
    }

    try {
        c.run(source);
        console.log(`  ✓  ${c.name}`);
    } catch (err) {
        console.log(`  ✗  ${c.name}`);
        console.log(`     ${err && err.message ? err.message : err}`);
        failures += 1;
    }
}

// The legs a stub cannot stand in for run a real headless Chromium, so each is its own
// process; they ride this entry point so every gate that runs the harness runs them, in
// the same mode.
{
    const { spawnSync } = await import("node:child_process");
    const legs = [
        // Phase 2528: the shim over the `server-driven/` corpus family.
        ["browser-leg.mjs", "the browser leg over the server-driven family"],
        // The rating control's click layer, which only layout can place.
        ["rating-geometry.mjs", "the rating control's click geometry"],
        // Phase 3205: which box paints a declared appearance, which only layout shows.
        ["appearance-painter.mjs", "one painter per kind, in light and dark"],
        // Phase 3206: what a row, a grid and a masonry draw at 1280, 700 and 390px.
        ["narrow-layout.mjs", "a narrow screen keeps the layout the author declared"]
    ];
    for (const [file, what] of legs) {
        const leg = spawnSync(process.execPath, [join(here, file), ...(selfTest ? ["--self-test"] : [])], {
            stdio: "inherit"
        });
        if (leg.status !== 0) {
            console.log(`  ✗  ${what} (exit ${leg.status})`);
            failures += 1;
        }
    }
}

const label = selfTest ? "content-js harness (go-red self-test)" : "content-js harness";
if (failures === 0) {
    console.log(`${label}: ${cases.length} case(s), all green.`);
    process.exit(0);
}
console.log(`${label}: ${failures} of ${cases.length} case(s) FAILED.`);
process.exit(1);
