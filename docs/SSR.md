# Server-side rendering (`Fuaran.UI.Renderer.Server`)

`Fuaran.UI.Renderer.Server` (Phase 140) turns a `Node<'Msg>` tree into an HTML
**string** on plain .NET – no React, no Fable, no client DSL – through its own
string emitter, `Markup`, over the shared `ElementPlan` (Phase 2515). A
Giraffe / ASP.NET host server-renders Fuaran chrome for SEO surfaces with no
client-runtime requirement and no visual degradation; the same tree later
hydrates client-side (Phase 143).

The renderer reuses the [`Fuaran.UI.Renderer.Core`](../src/Fuaran.UI.Renderer.Core/)
spine (class-name vocabulary, accessibility projection, sanitize, binding
resolution, locale formatting), so the **class names + ARIA attributes** it
emits match the Feliz client renderer for the same tree – the load-bearing
parity property, locked by the Phase 142
conformance corpus.

## Entry points

```fsharp
open Fuaran.UI.Renderer            // BindingResolver, Theme, Defaults
open Fuaran.UI.Renderer.Server

// Body-fragment HTML string (the host owns <html>/<head>/meta/CSS):
let html : string = Render.render BindingResolver.empty tree

// The common no-dynamic-bindings static page — one call, no BindingSources:
let staticHtml : string = Render.renderStatic tree   // = render BindingResolver.empty tree

// With the Theme :root variable block prepended:
let withTheme : string = Render.renderWithTheme Defaults.theme BindingResolver.empty tree

// As server Markup, to compose into a host's own document layout:
let element : Markup = Render.renderToElement BindingResolver.empty tree
let elementHtml : string = Markup.toHtml element
```

`Render.render` returns **body-fragment HTML only**. The document shell
(`<html>` / `<head>` / `<meta>` / JSON-LD structured data) and serving the
reference CSS (`Fuaran.UI.Renderer/content/fuaran-reference.css`) stay
host-owned.

## The document-shell boundary

| Concern | Owner |
|---|---|
| `<html>` / `<head>` / `<meta>` / `<title>` / canonical / Open Graph / JSON-LD | **Host** |
| Serving / linking the reference CSS | **Host** |
| The `:root { --fuaran-* }` theme variable block | Fuaran (`renderWithTheme` / `themeStyleElement`) – host mounts it, typically in `<head>` |
| The body-fragment HTML (the Fuaran tree) | Fuaran (`render`) |
| Domain SVG / widgets behind `NodeKind.Custom` | **Host** (Phase 141 server Custom registry) |

### Serving the CSS is host-owned, so the version skew is too (Phase 433)

Row 2 above is the one that can break silently. The stylesheet comes from `Fuaran.UI.Renderer` and the classes come from this package, and nothing couples their versions — so a host pinning one and serving the other's sheet renders unstyled or mis-styled with no error anywhere. `Render.checkStylesheet` turns that into a startup assertion:

```fsharp
match Render.checkStylesheet (File.ReadAllText servedStylesheetPath) with
| Ok () -> ()
| Error message -> failwith message
```

It compares the class-vocabulary fingerprint stamped in the served sheet's header against `Render.vocabularyFingerprint`. The renderer reads no files and fails no render: the host knows where its stylesheet comes from and the renderer does not. Full contract — what the fingerprint covers, what it deliberately does not, and how the value stays current — is [`HOST-STYLING-CHECKLIST.md`](HOST-STYLING-CHECKLIST.md) §1.5d.

## Server binding-resolution table

The server has read-only `BindingSources` and no runtime. Binding resolution
follows the shared `Fuaran.UI.Renderer.BindingResolver`:

| Binding | Server behaviour |
|---|---|
| `Static v` | resolves to `v` |
| `Query name` | resolves against the server-supplied `BindingSources.QueryResults` (the host pre-populates query data before rendering); unresolved ⇒ `NotResolved` |
| `State(key, default)` | resolves to the supplied state or the binding's declared default |
| `Local` | resolves to its `InitialFrom` source (the per-field buffer is a client concern) |
| `Selection` / `Filter` | resolves against the supplied sources, else `NotResolved` |
| `Computed f` | best-effort: runs the closure against `ComputedContext` |
| `Format` / `I18n` | resolves via the shared `Formatting` / i18n resolver (locale formatting is identical to the client) |

### StateBehaviour slots, server-side

The **resolved / loaded branch renders by default**. The server only falls back
to `OnLoading` when a primary binding genuinely does not resolve server-side
(e.g. a `Query` with no server data). `OnEmpty` is not synthesised server-side (except by a bound
**DataGrid**, which renders it for a source that resolved to no rows, as the client does — Phase 2775),
and `OnError` is not synthesised for an async that has not failed; a data-bound
component whose binding resolves renders its body, and one that does not renders
`OnLoading` when present. A **Chart** whose source resolves to an error renders
its `OnError` node when one is wired, built from the same `BindingResolution`
payload (and the same correlation id) the client passes (Phase 2041). So do a
**Metric**, **Progress** and **LabelValueRow** whose value errors: both tiers
ask the one shared state-slot rule (`ElementPlan.DisplayPlan.stateSlot`,
Phase 2108).

## Per-kind server behaviour

| Kind | Server output |
|---|---|
| **Layout** – Dashboard / Stack / Card / GridLayout / SplitPanel / SummaryList / Stepper | Full structural HTML, identical classes to the client. |
| **Layout.Tabs** | Static `role="tablist"` + the active panel, ARIA-complete. Keyboard nav + tab-switch are client-only (inert server-side). |
| **Layout.Disclosure** | Native `<details>`/`<summary>`; the `open` attribute reflects the resolved `Open` binding (falling back to `DefaultOpen`). |
| **Display** – Heading / Markdown / Metric / Badge / Callout / Progress / Spacer / Skeleton / LabelValueRow | Full structural HTML. `Metric` / `Progress` / `LabelValueRow` render their resolved + formatted value. |
| **Display.Image** (Phases 287 / 1077–1080) | Real `<img>`; `src` sanitised (`javascript:`/`vbscript:`/`file:`/unknown → `about:blank`); `alt` always emitted; `fuaran-image-avatar`/`-rounded` per variant; the `fit`/`aspectRatio` presentation classes and `loading="lazy"`; `srcset` + `sizes` from a non-empty candidate list. Under `expandable`, the `<img>` is wrapped in a **real `<a href>`** to the full-size asset marked `data-fuaran-expandable` – the in-page overlay is a **client-only** post-hydration enhancement over that link, outside the parity output (see "Expandable images" below). A `caption` wraps the whole emission in `<figure>`/`<figcaption>`. |
| **Display.Media** (Phase 1076) | Real `<video class="fuaran-media fuaran-media-video">` or `<audio class="fuaran-media fuaran-media-audio">`; `src` sanitised through the same `Media` egress class `Image` uses; `aria-label` ALWAYS emitted from the mandatory `label` (a transport has no decorative case, so unlike `alt` there is no empty branch); `controls` unless the document switches it off; `loop` only when declared. A `poster` passes the same URL floor and a refused one is **dropped** rather than emitted. `autoplay` renders **only together with `muted`** — the pairing is what the declaration means, which is why there is no separate muted slot to fall out of step with it — and the Audio variant has no autoplay pathway at all, in the type, the wire or the emission. Phase 1110 - `tracks` emit as `<track kind srclang label>` children in AUTHORED order (never re-sorted, unlike `srcSet`), at most one `default` per kind with the first election winning, and a track whose source the egress floor refuses is dropped exactly as a poster is; a declared `transcript` renders as a `<details class="fuaran-media-transcript">` disclosure BESIDE the transport inside a `fuaran-media-group` wrapper, carrying the media label as its accessible name - a media element admits only source-ish children, so a transcript inside one would be fallback content a browser never shows. No client-only tier: a `<video controls>` is already a complete interactive control, so nothing is attached at hydration. |
| **Display.Embed** (Phase 1111) | A real `<iframe class="fuaran-embed">` a browser loads with no script. `sandbox` is emitted **always** and **empty** when the document grants nothing — the maximally-restrictive value — because omitting it on a permissionless embed would be the same markup as an unsandboxed frame. `allow-scripts` / `allow-same-origin` / `allow-forms` appear only where declared, **de-duplicated and in the vocabulary’s declaration order**, so two documents naming the same set produce byte-identical markup whatever order they authored. `AllowFullscreen` is **not** a sandbox token — it is a permissions-policy directive riding `allow="fullscreen"`, emitted only when declared, because an empty `allow` is not the same statement as an absent one. `title` carrying the resolved title is ALWAYS emitted: it is mandatory on the wire and a browsing context has no decorative case. `loading="lazy"` and `referrerpolicy="strict-origin-when-cross-origin"` are unconditional — the referrer policy is conservative but deliberately not `no-referrer`, because several ubiquitous providers restrict playback by referring domain and stripping the header outright breaks a legitimate embed, while sending the origin alone leaks no path and no query. `src` passes the **`embed` egress class** (https only — no other scheme and no schemeless reference) and a refused one **omits the attribute entirely** rather than pointing the frame at the refusal URL, the refusal recorded as `data-fuaran-egress-refused`. A declared `aspectRatio` is a CLASS; no value from the tree reaches a style attribute. No client-only tier: a sandboxed `<iframe>` is already a complete browsing context, and an enhancement reaching into it would be doing what the sandbox exists to prevent. |
| **Display.List** (Phase 287) | `<ol>`/`<ul>` (`fuaran-list-ordered`/`-unordered`) of `<li class="fuaran-list-item">`. |
| **Display.Tree** (Phase 1120) | Nested lists carrying the full ARIA tree vocabulary — the normative floor below. |
| **Meta.Switch — `autoAdvanceMs`** (Phase 1122) | **The floor is the bound case's child, rendered once, with NO TIMER — and that is the conforming answer rather than a gap.** A no-script host resolves the switch's selector from the state the host seeded, renders the matching case (else the `Default`), and stops. Nothing advances, because advancing means writing a state key on an interval and a static document has neither an interval nor a writer; emitting a stage that looked as though it would move would be an invitation the document cannot honour. The declaration is **not dropped silently**: nothing about the emitted markup differs from a switch with no interval, which is the honest rendering, and the interval reaches the client tier on the wire where it is acted on. **The stage wrapper is client-only.** The pause, stop, swipe and arrow-key affordances all need listeners and state, so there is no inert markup that could carry them, and the server emits the selected child exactly as it did before this phase — which is also what makes hydration mismatch-free: the client's first render, before its own reduced-motion read, produces the same tree. **The two transition tokens are unaffected** — `motion` is host-only (`WIRE_FORMAT.md` §9) and never reaches a server-rendered tree at all. |
| **Visualisation.DataGrid — `transferOutKey` / `transferInKey`** (Phase 1123) | **The floor is the grid rendered exactly as it is rendered without the pair, and that is the conforming answer rather than a gap.** A no-script host emits the rows it resolved and nothing else: no drag handle it could not begin a drag from, no place control it could not activate, and no live region it could never write into. A transfer is a gesture plus two state writes, and a static document has neither a gesture nor a writer — emitting the chrome inert would advertise a move the page cannot perform, which is the fake-affordance failure the admitting charter row exists to foreclose. **The declaration is not dropped silently:** both keys ride the wire to the client tier, where they are acted on, and the SSR markup of a transfer-declaring grid is byte-identical to the same grid without the pair. **Consequently there is no hydration question here at all** — the client's first render adds the chrome, and it is adding markup the server never claimed rather than reconciling markup the two pipelines describe differently. |
| **Input.Button — `Action.Print`** (Phase 1124) | **The floor is the control rendered exactly as any other inert button, and that is the conforming answer rather than a gap.** A no-script host emits the button with its label, its classes and its `disabled` state and attaches nothing — the general Input rule three rows up, reached for one more action case. It is worth stating separately only because the obvious alternative is wrong: **a server-rendered page has no printer, so `Action.Print` is not an action a server can perform on the reader's behalf, and it is not one it may refuse either.** Printing is an act of the machine the page is being READ on. A server that treated the declaration as unserviceable would be answering a question about its own process when the question is about the reader's. **On the server-DRIVEN path the effect is therefore LOWERED, not executed and not refused** — `Driver.interpret` maps it to `ClientEffect.Print` and the shim calls `window.print()`, exactly as it does for `Action.WriteToClipboard`, which is the same shape of fact (a browser capability the server names and the client performs). **On the RESUMABILITY path it is an `interpret` disposition** (`Resume.disposition`): it carries no closure, needs no module chunk and consults no host, so a resumed page performs it directly with no framework JavaScript executed. **Nothing round-trips back.** `window.print()` reports neither whether the reader printed nor what they chose, so unlike `ClientEffect.ReadFileBody` there is no result `LiveEvent`, and a server never learns that a page was printed. **The PAGED RENDERING itself is not on this path at all** — it is the reference stylesheet's `@media print` block, which a static no-script page carries and honours in full, so the server-rendered document prints correctly whether or not any action ever fires. |
| **Input.Button — `Action.Confirm` / `Action.Focus`** (Phase 1537) | **The floor is the control rendered exactly as any other inert button, and for both cases that is the conforming answer rather than a gap** — the general Input rule, reached for two more action cases, and the print row above is the shape. It is worth stating separately for the same reason that row is: the obvious alternatives are both wrong. **A static host must not render the question**, as a paragraph, a `<details>` or anything else. A confirmation is a QUESTION WHOSE ANSWER IS DISPATCHED, and a document that cannot dispatch has nowhere to put the answer; showing the prompt would advertise a decision the page cannot act on, which is the fake-affordance failure the admitting charter row exists to foreclose. **And it must not perform the continuation either** — a static host that "assumed yes" would run the destructive act the question exists to guard, which is worse than doing nothing by exactly the margin the case was admitted for. **`Focus` is silently absent for a simpler reason:** there is no gesture to move the caret in response to, and moving it at load time would be a focus steal the reader never asked for. Nothing about the initial focus of a static document is on this path at all. **On the server-DRIVEN path both are LOWERED, not executed and not refused**, exactly as `Print` and `Action.WriteToClipboard` are: `Driver.interpret` maps `Focus` to the `ClientEffect.Focus` this channel has carried since Phase 152, and `Confirm` to `ClientEffect.Confirm(prompt, token)` — the resolved question and an opaque token, and **not** the continuations, which stay on the server so the shim is never told what a yes will do. The answer round-trips as the originating event re-delivered with two extra payload members, is re-validated in full, and the continuation then meets its own dispatch gate. **On the RESUMABILITY path `Focus` is an `interpret` disposition** — no closure, no module chunk, no host — while a `Confirm` interprets only when its prompt is LITERAL and its continuations do; a bound prompt is `fallback`, because the zero-JS interpreter holds no resolver and would put the declaration on screen as the question. **Nothing round-trips back on the static path**, and a server never learns that a reader was asked anything. |
| **Display.Divider** (Phase 287) | `<hr class="fuaran-divider-horizontal">`, a labelled `role="separator"` rule, or a vertical `role="separator" aria-orientation="vertical"` rule. |
| **Display.Toast** (Phase 289) | Overlay contract (below): always emitted, `role="status"` + `aria-live="polite"`, `[hidden]` when `open` is false. |
| **Visualisation.DataGrid — `exportable`** (Phase 1125) | **The floor is the grid rendered exactly as it is rendered without the declaration, and that is the conforming answer rather than a gap.** A no-script host emits the rows it resolved and no export control: no button it could not serialise from, and no link whose target it could not construct. **An export is a gesture plus a file made on the reader's machine, and a static document has neither a gesture nor a way to make a file** — the CSV is built from the rows the CLIENT holds, in the order the READER has sorted them into, and the server holds neither of those facts at the moment they matter. Emitting the control inert would advertise a download the page cannot perform, which is the fake-affordance failure the admitting charter row exists to foreclose, and it is worse here than elsewhere because a button labelled *Export* that does nothing reads as a broken page rather than as a degraded one. **The declaration is not dropped silently:** the flag rides the wire to the client tier, where it is acted on, and the SSR markup of an exporting grid is byte-identical to the same grid without the flag — so there is no hydration question at all, the client's first render ADDING markup the server never claimed rather than reconciling markup the two pipelines describe differently. **The no-script reader is not left without a route**, and this is why the floor is honest rather than merely defensible: what the export hands over is the grid's own rendered rows, and a static host has already emitted every one of them as a real `<table>` — a reader can select and copy it, and a host that wants a file offers one in its own chrome from the data it served. **On the server-DRIVEN path the control is likewise the client's**, for the reason the print row above records at a neighbouring slot: the rows being serialised are the ones the reader's own browser resolved and re-ordered, so a server answering for its own copy would be answering a question about a different grid. |
| **Layout.Modal** (Phase 289) | Overlay contract (below): `fuaran-modal-overlay` → `role="dialog"` + `aria-modal="true"` dialog, `[hidden]` when closed, dismiss/heading inert server-side. |
| **Layout.Modal — `modality: Popover`** (Phase 1119) | The NON-BLOCKING modality. `fuaran-popover` → `fuaran-popover-surface` carrying `role="dialog"` and **no `aria-modal`**, `[hidden]` when closed, dismiss/heading inert server-side — and **no scrim element and no positioning at all**. The static floor is the surface **in flow at the node's own document position**: a no-script host cannot measure an anchor, so it cannot place a surface against one, and emitting something that merely looked placed would be worse than the honest fallback. A declared `anchor` rides as `data-fuaran-popover-anchor`, recording that the id was read — explicitly NOT coverage; nothing in this tier acts on it. An emitter that wants the static render to read correctly puts the popover node immediately after its anchor (`WIRE_FORMAT.md` §3.6.11). |
| **Layout.ScrollArea** (Phase 289) | `fuaran-scrollarea-{axis}` overflow container + `tabindex="0"`; pixel bounds as an inline `max-height`/`max-width` style. |
| **Display.CodeBlock** (Phase 290) | A **deterministic `<pre><code>`** (HTML-escaped, no markdown library) – byte-identical to the client; `data-language` + `language-{x}` class + optional `data-highlight-lines` + an inert copy button. For an F* / F# `language`, the **deterministic highlighting tier** (Phase 1854 — class-only `tok-*` spans, `data-highlighted="deterministic"`, byte-identical to the client via the shared `CodeHighlight`; see [`CODE-HIGHLIGHT.md`](CODE-HIGHLIGHT.md)). Richer highlighting is a **client-only** post-hydration enhancement (targets `language-{x}`), outside the parity output. |
| **Display.Math** (Phase 293 / 658) | **Deterministic native MathML** for the closed LaTeX subset (real superscripts/subscripts/fractions with **no JavaScript**), or the **escaped-source fallback** (`fuaran-math-source`) for out-of-subset input – both in a `fuaran-math-block`/`-inline` container carrying `data-math-display` + `data-fuaran-math-src`. Byte-identical across the four renderers, locked by the fixture table in [`MATH-DEGRADATION.md`](MATH-DEGRADATION.md). **KaTeX** upgrades either shape **client-only** post-hydration (targets the `.fuaran-math` container), outside the parity output. |
| **Input.Select (multi)** (Phase 291) | `<select multiple>` (the `multiple` attribute; no scalar `value`), inert server-side; single-select renders unchanged. |
| **Display.Markdown** | **Real HTML via the deterministic GFM renderer** (`.Core` `Markdown.toHtml`, Phase 292) — the *same* module the client renderer runs, so SSR↔CSR parity here is by construction rather than by two engines agreeing. Phase 292 retired the old split (npm `marked` client-side, Markdig server-side); raw HTML is escaped by the renderer and the output still routes through the `.Core` `Sanitize.sanitizeMarkdownHtml` seam as defence-in-depth. See [`MARKDOWN.md`](MARKDOWN.md) for the in/out/deferred buckets. |
| **Display.Sparkline** (Phase 1098) | The `fuaran-sparkline` hook wrapping the **real lowered geometry** — a `Sparkline → Drawing` lowering (`Charts.tryLowerSparkline`) emitted through the shared `DrawingSvg` builder, so the server and client bytes are identical by construction. An **unresolved or empty series** keeps the em-dash placeholder. No client-only tier: `render-fidelity.json` records this kind as `"class": "none"`, as it does `Drawing`. |
| **Display.Drawing — `manipulation`** (Phase 3076) | **The floor is the canonical inline SVG rendered by `DrawingSvg.render`, byte-identical to the same `Drawing` without `manipulation`, and that is the conforming answer rather than a gap.** A static/SSR host emits `<svg class="fuaran-drawing" role="img" viewBox="...">` over `DrawingSpec.Shapes` resolved at current/seeded state with zero fake `tabindex="0"`, zero `role="group"` / `aria-keyshortcuts` wrapper, zero dead event listeners, and zero `data-*` state-key disclosure attributes (Phase 1157). Optional `Title` and `Description` emit verbatim as `<title>` and `<desc>` without synthesising gesture instructions where script is absent. Interactive pointer capture, secondary pan, two-finger touch pan/pinch, normatively focus- or modifier-gated wheel zoom, reset, and keyboard controls mount client-only via `DrawingManipulationControl` / `DrawingManipulationModel` dispatching strictly through `Action.SetState` / `Action.Chain`. |
| **Display.Drawing — `handles`** (Phase 3077) | **The floor is the canonical inline SVG rendered by `DrawingSvg.render`, byte-identical to the same `Drawing` without `handles` (and when combined with `manipulation`), and that is the conforming answer rather than a gap.** A static/SSR host emits `<svg class="fuaran-drawing" role="img" viewBox="...">` over `DrawingSpec.Shapes` resolved at current/seeded state with zero fake `tabindex="0"`, zero inert `role="slider"` handle elements, zero `data-fuaran-handle-id` chrome, and zero `data-*` state-key disclosure attributes (Phase 1157). Interactive handle hit targets (`<g class="fuaran-drawing-handles">`), pointer capture with strict handle-over-surface precedence, last-in-list overlap tie-breaking, and `Tab`/arrow/`Shift`/`Ctrl`/`Home` keyboard nudging mount client-only via `DrawingManipulationControl` / `DrawingHandlesModel` dispatching strictly through `Action.SetState` / `Action.Chain`. |
| **Display.Link** | A **real crawlable `<a href>`** – the no-JS navigation path. `href` is sanitised (`javascript:` / `vbscript:` / raw `data:` collapse to `about:blank`); `rel` / `target` / `download` emit when set. |
| **Input.Combobox** (Phase 1113) | The one form control whose SSR floor is **not** inert-and-waiting: a native `<input type="text" list="{fieldId}-options" autocomplete="off">` beside a `<datalist id="{fieldId}-options">` of the resolved options, both inside a `<span class="fuaran-combobox">`. That pair **is** a combobox to the user agent, which supplies the popup, the filtering, the keyboard interaction and the accessibility semantics itself, **with no script** — so a combobox field works before hydration and keeps working if hydration never happens. **No hand-written ARIA is emitted here, deliberately**: adding `role="combobox"` + `aria-expanded` to an `<input list>` would REPLACE the user agent's own correct semantics with a static claim inert markup can never keep true, and an `aria-expanded="false"` that never becomes `true` is worse than the native role it overwrote. The client tier owns the full WAI-ARIA pattern precisely because it owns the state that makes those attributes honest. `autocomplete="off"` because the browser's own history dropdown would otherwise compete with the datalist popup for the same gesture. **RECORDED KNOWN LIMIT — `allowFreeText = false` is NOT enforced here and cannot be**: a `<datalist>` is a suggestion list, not a constraint, and HTML offers no native membership check for one. The declaration is emitted as `data-fuaran-combobox-constrained` so a reader can see it was not silently dropped, and it is **not claimed as coverage** — nothing in the platform reads that attribute. Enforcement is the server-side re-check in `Fuaran.UI.ServerDriven.FormValidation`, which is where a constraint a client can type past belongs. A filter chip renders the same pair, `data-filter-name`-addressed. |
| **Input.Rating** (Phase 1130) | **Two markups, chosen by what the document can honour, and the difference is the statement rather than an inconsistency.** A rating that CANNOT be written — no handler, and a value binding the write-back default cannot reach, which is the bound-average display case — has no interaction to floor, so the SSR tier emits the **identical** `<span role="img">` star row the client renders, from the same `RatingModel.fills`, with the whole reading (`"4.3 out of 5"`) as its `aria-label`. The two tiers agree byte-for-byte because there is nothing for hydration to add. A **writable** rating floors on **native radios** — one `<input type="radio" name="{fieldId}">` per enterable position, inside `<span class="fuaran-rating fuaran-rating-choices">`, beside the same star row. Zero-JS, a `<span role="slider">` can be neither adjusted nor submitted; radios are keyboard-adjustable and submit with the form, and the user agent supplies the group semantics itself. **No hand-written ARIA is emitted here**, on the Combobox row's rule and for its reason: a static `aria-valuenow` that can never change replaces the user agent's correct semantics with a claim inert markup cannot keep. The radios and their captions are visually clipped rather than `display: none` — a hidden radio leaves the accessibility tree and the tab order, which would take away the very adjustability the floor exists to supply. **RECORDED KNOWN LIMIT — a writable rating whose current value is a FRACTION that lands on no enterable position (a bound 4.3 the reader may then overwrite) checks no radio here.** The floor shows the positions a reader can choose, not the average; the exact figure rides as `data-fuaran-rating-value` so it is visibly not dropped, and it is **not claimed as coverage** — nothing in the platform reads that attribute. Hydration restores the fraction. A filter chip renders the writable pair, `data-filter-name`-addressed. |
| **Input.Color** (Phase 1130) | A native `<input type="color">` carrying the resolved `#rrggbb` value — the whole control, on every tier, with no script and no ARIA of ours: the element carries its own role, its own keyboard model and the platform picker. **A value that resolves to something the element cannot hold falls back to the unset `#000000` rather than being passed through**, because a native colour input substitutes its own default silently, so handing it a bad literal would show a colour the document did not choose while the tree still said otherwise. This is the render path's share of a rule the decoder and the server-side submission floor also hold; none of the three coerces. A filter chip renders the same input, `data-filter-name`-addressed. |
| **Input.Tokens** (Phase 1121) | **One `<input type="text">` carrying the tokens comma-and-space separated**, inside the same `<span class="fuaran-tokens">` wrapper the client renders, optionally beside a `<datalist>` of the resolved suggestions. **There is no chip row here, and that is the conforming answer rather than a gap**: a chip row is BUILT by a keystroke handler — zero-JS there is no gesture that adds a chip and none that removes one — so a row of static chips with dead remove buttons would be an affordance inert markup cannot honour, which is the failure this whole family exists to avoid. What the floor renders is therefore a control a reader can actually EDIT and that submits with the form. The separator lives in `Fuaran.UI.Renderer.TokensModel` (`toCommaSeparated` / `fromCommaSeparated`), so the projection and its inverse cannot drift apart. **No hand-written ARIA is emitted here**, on the Combobox row's rule: the client tier's `role="combobox"` entry box is honest only because it owns the popup state, and a static claim of it would replace the user agent's own correct semantics with one inert markup can never keep. **TWO RECORDED KNOWN LIMITS, neither claimed as coverage.** (1) A token CONTAINING A COMMA does not survive the projection — it re-parses as two; escaping it would put a quoting grammar into a degraded medium no reader can see, trading a visible limit for an invisible one. (2) `allowFreeText = false` is NOT enforced here and cannot be — a text input has no native membership constraint — so the declaration rides as `data-fuaran-tokens-constrained` and nothing in the platform reads it; enforcement is the server-side re-check in `Fuaran.UI.ServerDriven.FormValidation`, which also re-checks uniqueness. A filter chip renders the same input, `data-filter-name`-addressed. |
| **Input.Curve** (Phase 2755) | **The drawing and a table of figures**, inside the same `<span class="fuaran-curve">` wrapper the client renders: an inline `<svg class="fuaran-curve-plot">` (decoration, `aria-hidden`) drawing the frame, the declared `method`'s curve through the knots (`CurveModel.path` — a monotone cubic is drawn as its exact Bézier segments) and each knot as a plain dot, above a `<table class="fuaran-curve-table">` with one row per knot and an `<input type="number">` for each coordinate, bounded by its declared scale and named `<id>[k][x]` / `<id>[k][y]`. **There are no draggable handles here, and that is the conforming answer**: zero-JS there is no gesture that moves a knot, and a `role="slider"` a reader can focus and never move would be a fake affordance. The table is the control a reader can actually edit and submit, and it is also what the client keeps beside its interactive handles — the assistive-technology reading of the value on both tiers. A value that breaks the knot rule is drawn as the seeded straight line across the scales (`CurveModel.shown`), never as given. **RECORDED KNOWN LIMIT:** the table posts `2N` named numbers, which no tier reassembles into the knot list on a plain form post; the server-driven floor reads the knot list as its wire text (`FormValidation`), the shape a client or a card submits. A filter chip renders the same markup, `data-filter-name`-addressed. |
| **Input** – Button / Form / Select / FileUpload / Filters | Rendered **inert**: the controls render with their classes + resolved values + `disabled` state, but carry no event handlers. They are dead until client hydration (143). `Button` + `Action.Navigate` renders the button; reach for `Display.Link` for a crawlable destination instead. |
| **Input.FileUpload** – `dropTarget` / `acceptPaste` (Phase 1115) | **The declared ingress gestures degrade to the PLAIN PICKER, and that is the conforming answer rather than a gap.** Both routes require an event listener — a drop needs `drop`, a paste needs `paste` — and no CSS observes a drag, so there is no inert markup that could honour either; emitting a drop zone a no-script host cannot wire would be an invitation the document cannot honour, which is the one failure this whole family exists to avoid. What the floor renders is therefore what it always rendered: the `<input type="file">` and its label, a **fully working upload** rather than a degraded one, which is why the `picker-always-present` render obligation is stated as an obligation and not left to habit. Each declared route is recorded as `data-fuaran-upload-drop` / `data-fuaran-upload-paste` on the label so a reader can see the declaration was read rather than silently dropped — **not claimed as coverage**, on the `data-fuaran-combobox-constrained` precedent above: nothing in this tier acts on it. The client tier owns both routes, and writes an ingested file into this same input so that `Accept` filtering, the visible filename list, and any server-driven read of `input.files` all behave exactly as they do for a pick. |
| **Input.FileUpload** – `capture` (Phase 1116) | **The one declaration on this control whose floor FULLY holds — it is emitted, not degraded.** Unlike the two ingress routes on the row above, `capture` needs no listener and no script at all: it is an attribute the USER AGENT reads off the static markup, so a zero-JS document opens the platform camera or recorder exactly as a hydrated one does. This tier therefore emits the real HTML pair rather than a read-marker — `capture="environment"` for `Camera`, `capture="user"` for `Microphone` (both are conforming enumerated-attribute keywords; the device name itself is not one), beside `accept` from the declared filter. **`accept` rides with it because the keyword alone does not choose a device** — the capture request asks the platform for a recording device and `accept` decides which, so emitting one without the other would leave this floor holding only by accident. (`accept` was absent from this tier before Phase 1116, which nothing caught because nothing paired the two; the client tier has emitted it since Phase 130.) Neither attribute is synthesised from the other: an incoherent pair is REPORTED — FUARAN134, a Warning — and never repaired, because a renderer-invented filter is one the document did not write. A platform with no such device ignores `capture` and shows the file browser, so the degradation is the user agent's and the control stays a fully working upload. |
| **Input.FileUpload** – `destination` (Phase 1117) | **The declared streaming destination degrades to the PLAIN PICKER, and unlike `capture` one row up this floor genuinely does degrade.** A transfer needs a change listener and a host upload sink; there is no attribute a user agent reads off static markup that streams a file to a named destination, so there is nothing inert for this tier to emit and no honest way to pretend otherwise. What the floor renders is the fully working `<input type="file">` and its label — the control every pre-1117 document already had — and the declaration is recorded as `data-fuaran-upload-destination="declared"` on the label, on the `data-fuaran-upload-drop` precedent above: **not claimed as coverage**, since nothing in this tier acts on it. The marker deliberately records only THAT a destination was declared and never WHICH: the id is the host's registry key and a static document is readable by anyone, so publishing it would disclose the registry to every reader for a benefit nothing on this path could collect. A host that hydrates has the decoded tree and reads the destination from there. The client tier owns the whole transfer — the two refusals in front of it, the announced status line, and the host write-back of the reference — and none of it is reachable without script. |
| **Visualisation.Table** | Full HTML `<table>`. |
| **Visualisation.Chart** (Phases 526 / 643) | For a **lowered** kind (`Charts.isLowered`) over a source that resolves, the **real chart**: the `Chart → Drawing` lowering emitted as inline SVG through the shared `DrawingSvg` builder, the same call the client's arm makes, so the bytes agree by construction. The lowering's cost caps (`Charts.ChartLimits.defaults`: 32 series, 10 000 points per series) refuse rather than truncate, and a refused chart draws its refusal. **A chart with `handles` (Phase 3129)** is drawn, tabled and exported with the values its sources' state holds under their keys, and with nothing else said of them: no slider, no tab stop and no key. An unresolved source renders the `OnLoading` / `OnError` slot when wired (Phase 2041), and otherwise — or for a kind whose lowering has not shipped — the deterministic `fuaran-chart-ssr-placeholder` carrying `data-fuaran-row-count` and the title; the client library renders into it on hydration. |
| **Visualisation.DataGrid** — bound (Phase 2775) | A grid whose rows come from a binding that **resolves where the page is rendered** — a pipeline over an embedded table, a `State` source with a default, a `Query` whose rows the host supplied — is the **real table**: the first-party client grid's own `<table class="fuaran-grid">` as it is drawn before any interaction (`ElementPlan.VisPlan.boundGrid`). The declared columns in order (an empty header filled from its bound field), each cell through its declared format, the effective sort (`sortStateKey` over `defaultSort`, with the active header's `aria-sort`), the requested page inside `fuaran-grid-paged` with the renderer-owned pager, the window a `windowStateKey` presents, the selected row, the row-action marker, and — under `RenderPolicy` — the refresh and derivation hosts the client draws around it. The client **hydrates this markup in place**, so it is the client's first render element for element (`BoundGridSsrTests` pins the transcription); the pager's steps and the sortable headers are inert until then. **What needs script switches on at hydration and is not drawn here**: an editable cell is its display text (the input arrives with the client), and the reorder handles, transfer chrome and export control are the client's to add (the transfer and export rows above). **The row limit**: past `ElementPlan.VisPlan.BoundGridRowLimit` (**1000**) presented rows — beside the chart caps above — the first 1000 are drawn, the table carries `aria-rowcount` and each row its `aria-rowindex`, and the pager's status states the total (`Rows 1–1000 of N`): never the whole table. A source that **does not resolve** here renders the `OnLoading` / `OnError` slot when wired, else the deterministic `fuaran-grid-ssr-placeholder` carrying `data-fuaran-row-count="0"` and **naming why** (`[Grid: the host supplied no rows for query "orders" — hydrates client-side]`, `state "…" has no value`); a source that resolves to no rows renders `OnEmpty` when wired, as the client does. |
| **Visualisation.Map** | A deterministic `fuaran-map-ssr-placeholder` carrying `data-fuaran-marker-count` (never a blank); the client library renders into it on hydration. |
| **ErrorBoundary** | Renders the protected child subtree. A host-supplied closure that throws inside it (a `ServerCustomRenderer`, a `CellFormat.Custom`) reaches the boundary and its `Fallback` renders instead, as on the client. Outside any boundary the per-node guard degrades the one failing node to the client's `fuaran-node-fallback` element and the rest of the request renders (Phase 2041). |
| **FragmentDecl** | Zero-paint (the decl is a template). |
| **FragmentRef** | Expanded against the one-shot fragment registry collected from the tree, with interior ids namespaced under the ref's id exactly as the client does (`ref1.btn` / `ref2.btn`, one shared walk), so two refs to one fragment emit unique ids. An unresolved ref renders a labelled placeholder; a reference cycle renders the client's cycle placeholder (Phase 2041). |
| **Custom** | Consults the host-supplied server Custom-renderer registry (Phase 141); an unregistered node renders the same labelled placeholder as the client. |

### The node-level tooltip trait, server-side (Phase 1112)

Not a kind, so not a row above: `Node.Tooltip` is a trait every kind carries, and the server renders
it the same way whatever it is attached to.

A node whose hint resolves to non-empty text emits the hint as the LAST CHILD of that node's wrapper
— `<span class="fuaran-tooltip" role="tooltip" id="{nodeId}-tooltip">` — with the wrapper gaining
`fuaran-has-tooltip`, and `aria-describedby` pointing at it. **The element that carries
`aria-describedby` is the element that takes focus**: where the a11y projection forwards to a
natively-focusable semantic element (`Button`, `Link`, `Media`, `Embed`) the description rides that
element and the wrapper is untouched; everywhere else it rides the wrapper, which takes
`tabindex="0"` in the same act. `Image` forwards its projection and `<img>` takes no focus, so it
takes the wrapper pair — the case that shows the rule is not simply `forwardsToSemanticElement`. An
`accessibility.describedBy` already present is MERGED into the id list rather than replaced;
`aria-describedby` is an id list, and a node that declares a description node AND a hint has said two
things. An EMPTY resolved hint emits nothing at all — no element, no class, no attribute.

**What SSR delivers, stated as a guarantee and as a limit** — the markup is identical between the
two tiers, and the difference is entirely in what script adds:

| WCAG 1.4.13 | Pure SSR (no script) | Client tier |
|---|---|---|
| **Hoverable** | Yes, structurally. The hint is a CHILD of the hover target, so a pointer travelling onto it never leaves the `:hover` that revealed it. | Same. |
| **Persistent** | Yes, for the same reason — nothing dismisses it on a timer. | Same. |
| **Dismissible** | **No.** Escape needs a listener, and SSR has none. | Yes — a single document-level `keydown` listener writes `data-fuaran-tooltip-dismissed` on the wrapper, which the stylesheet's last rule reads. |

The reveal itself is pure CSS in both tiers (`:hover` / `:focus-within` on `.fuaran-has-tooltip`), so
a server-rendered page shows hints with no script at all, and the hint text is in the accessibility
tree through `aria-describedby` whether or not anything is hovered. **The dismissal listener is one
per document, not one per node**, deliberately: a per-node handler only fires when focus is already
inside that node, so a pointer user hovering a hint — the commonest case there is — could never
dismiss it, because the key event goes to the document.

Positioning is renderer-owned and bounded: the hint is start-aligned under its node with
`max-inline-size: min(20rem, calc(100vw - 2rem))` and `overflow-wrap: anywhere`, so its own text is
never clipped by its own box and it never exceeds the viewport's usable width. **Collision-aware
flipping at a viewport edge needs measurement and is NOT claimed** — a host may add it as a
client-tier enhancement; nothing in the corpus compares it.

### The `Tree` server floor (Phase 1120) — NORMATIVE

A server rendering of a `Tree` is a complete, navigable, correctly-announced hierarchy that simply
does not toggle. Precisely:

1. A `<ul class="fuaran-tree" role="tree">` whose rows are `<li class="fuaran-tree-item"
   role="treeitem">`, each holding a `<span class="fuaran-tree-label">` and — when the row is open
   — a nested `<ul class="fuaran-tree-group" role="group">` of the same shape.
2. Every row carries `aria-label` (its resolved label), `aria-level`, `aria-setsize` and
   `aria-posinset`. The name is STATED rather than left to be computed from contents, because a
   `treeitem` OWNS its child group and a computed name would read the whole branch out as the row's
   own name.
3. `aria-expanded` appears on rows that HAVE children and on no others, reflecting the
   **statically-resolvable** expanded state — the `expandedStateKey` slot as the host seeded it. On
   a leaf the attribute would assert a collapsed subtree that does not exist, and a reader would be
   told there is more when there is not.
4. `aria-selected` appears only where `selectionStateKey` is named. A tree that never selects emits
   none, rather than declaring a selectable widget with nothing selected.
5. **Exactly one row carries `tabindex="0"` and every other carries `tabindex="-1"`.** The widget is
   ONE tab stop. The chosen row is the selected row when it is visible, else the first visible row,
   and it is computed from state alone — in `Fuaran.UI.Renderer.Core`, shared with the client leg —
   so the server's rendering and the client's first frame agree by construction.
6. **No script, at any point.** A reader with JavaScript off, or a client that has not hydrated yet,
   gets the whole hierarchy as the state describes it. What the floor does not provide is movement:
   the arrow keys, `Home`/`End` and the expand/collapse writes are the client leg's, and they are
   additive over this identical DOM.

A tree naming NO `expandedStateKey` renders FULLY EXPANDED here, exactly as it does on the client —
the same reading that lets a grid honour a declared initial order while offering no interactive
sorting.

The EMAIL projection is deliberately NOT this floor, and not a degraded version of it: a tree is
Behavioural in the fidelity manifest, so it takes the open-live link every interactive kind takes.
The alternative was considered and declined — nested lists render perfectly well in a mail client,
but only by showing every row including the branches the document says are CLOSED, because an email
can toggle nothing. That is the `Tabs` argument at a different slot: a digest that silently ignores
what the document said to hide is a lie about what it contains.

## Custom-renderer registry (Phase 141)

`NodeKind.Custom` is the language's bounded escape hatch. The server renderer
gives it the HTML-string twin of the client's `CustomRendererRegistry`: a
registry mapping `(moduleId, componentId)` to a `Map<string, JVal> -> Markup`
(a `Feliz.ViewEngine` element before Phase 2515; such a renderer registers through
`Markup.raw`). **Fuaran ships the seam; the domain renderers live in
the consumer app, never in the language tier.**

```fsharp
open Fuaran.UI.Renderer.Server

// Host registers a server SVG renderer for its own domain component:
let registry =
    Registry.empty
    |> Registry.register "music" "score" (fun props ->
        // The host owns + escapes its own output (trust boundary).
        Html.svg [ prop.className "host-score"; (* … *) ])

let html = Render.renderWith registry BindingResolver.empty tree
```

- **Unregistered** `(moduleId, componentId)` → a labelled
  `fuaran-kind-custom-placeholder fuaran-custom-<module>-<component>` `div`
  carrying `data-fuaran-custom-module` and `data-fuaran-custom-component`, with
  the text `[fuaran:custom <module>.<component>]`. The client emits the same
  element, planned once by `RenderParity.customPlaceholderAttributes` and
  `customPlaceholderText` for both (Phase 2897), so a hydrating client keeps
  it. An unregistered renderer is this placeholder whatever the node declares:
  a declared hash or an `OnError` slot is not consulted, since there is no
  body to refuse. A host holding a contract card for the component renders the
  card-derived degradation instead, a server-only form that adds
  `data-fuaran-custom-card`.
- **Content hash (Phase 70):** register the renderer's hash with
  `Registry.registerWithHash`. When a `Custom` node declares a `ContentHash`,
  the verdict is `CustomHash.classifyForRender`'s, the client's own, under the
  strictest of the host's floor and the node's declared `HashStrictness`. The
  registry stores the digest alone, so it is compared as a `SHA256` digest, the
  algorithm a contract derives: a node naming another algorithm does not verify.
  A strict mismatch, or a hash an enforcing floor cannot verify, renders the
  refusal element `RenderParity.customStrictRefusalAttributes` plans, a
  `fuaran-custom-hash-mismatch` `div` with
  `data-fuaran-custom-hash-mismatch="strict"` (the drifted renderer is **not**
  invoked). The client emits the same element, except that a node declaring an
  `OnError` slot renders the slot there instead, a seam the server does not
  have. An advisory mismatch renders the body with a
  `data-fuaran-custom-hash-mismatch="advisory"` marker.
- **Exposed node ids:** a Custom node's declared `exposedNodeIds` are emitted as
  a `data-fuaran-exposed-node-ids` attribute on a `fuaran-custom-wrapper` `div`
  around the registered renderer's body (the advisory marker rides the same
  wrapper). The client renderer emits the same wrapper, decided by
  `RenderParity.customWrapperAttributes` for both (Phase 2885), so hydration meets
  the structure the client builds; a node with neither declaration is unwrapped.
- **Trust boundary:** the registered closure is a **host trust boundary** – it
  escapes its own output; the server does **not** sanitize it (identical posture
  to the client `RegisterCustomRenderer`). See
  [`SANITIZATION.md`](../SANITIZATION.md) "Custom-renderer trust boundary".

### Typed contracts (Phase 164)

`Registry.registerContract` is the typed twin of `register` – it takes a
`CustomContract<'Props>` (defined once in `Fuaran.UI`) plus a render fn over the
decoded `'Props`, and wires the decode, the render, and the contract's
**derived** content hash in one call. The same contract value drives the client
`CustomRendererRegistry.RegisterContract`, so the four things that must agree
(the tree's prop bag, the client decode, the server decode, the Phase-70 hash)
all flow from a single definition instead of being hand-maintained at four
sites:

```fsharp
open Fuaran.UI
open Fuaran.UI.Renderer.Server

let registry =
    Registry.empty
    |> Registry.registerContract sparklineContract (fun (p: Sparkline) ->
        // The render fn receives typed, decoded props; it still owns + escapes
        // its own output (trust boundary unchanged).
        Html.div [ prop.className "host-spark"; prop.dangerouslySetInnerHTML (svgOf p) ])

let html = Render.renderWith registry BindingResolver.empty tree
```

- The contract's **derived** hash is recorded automatically (no
  `registerWithHash` hand-set string), so the bounded-escape verification above
  is satisfied by construction for nodes built with `Custom.node`.
- A **decode failure** renders a labelled `fuaran-custom-decode-error`
  placeholder naming the failing key (`data-fuaran-custom-decode-error="<key>"`)
  + emits a diagnostic – a malformed payload is debuggable, not a blank box.
- Worked end-to-end in [`samples/giraffe-ssr/App.fs`](../samples/giraffe-ssr/App.fs)
  (the sparkline Custom renderer, registered as a contract on the SSR path).

## SSR parity contract (Phase 142)

The class-name + ARIA parity between the Feliz client renderer and the
Feliz.ViewEngine server renderer is **executable** – the same discipline
`wire-format-fixtures/` applies to the codec. The corpus lives in
[`Fuaran.UI.Renderer.Server.Tests/SsrParityTests.fs`](../src/Fuaran.UI.Renderer.Server.Tests/SsrParityTests.fs)
and runs as the `Build.fs` **`SsrParity`** target (CI runs it alongside `Test`).

How parity is locked on .NET:

1. **The shared spine (provably identical).** Both renderers wrap every node in
   `class="<Theme.nodeClassName node.Kind node.Style>"` and project
   `Accessibility` via the same `Fuaran.UI.Renderer.Accessibility` `.Core`
   function. The corpus asserts the server output's outer wrapper equals
   `Theme.nodeClassName` for the node – so any change to the shared class
   vocabulary (consumed by **both** renderers) is caught, and the ARIA
   projection is the same function on both sides by construction.
2. **The per-kind body (golden corpus).** Body class names are literals
   re-emitted in each renderer's per-kind arm – the genuine drift surface. The
   corpus pins the canonical `fuaran-*` body classes + `role` / `aria-*`
   attributes the server MUST emit per kind. A deliberate class-name change in
   the server renderer fails the matching assertion; the client tier is held
   against the same golden by the catalog's Feliz-parity tests + code review.

> The F# Feliz client renderer cannot render to an HTML string on .NET (its
> `ReactElement` is opaque – which is exactly why `Feliz.ViewEngine` exists as a
> separate backend), so a byte-level client-vs-server diff isn't expressible in
> the corpus; it is the executable contract both tiers conform to.

**Forward-coupling (server-renderer extension of WIRE_FORMAT.md §11):** adding a
`NodeKind` or changing a `fuaran-*` class name extends the parity corpus in the
same change-set – add a fixture with the node's canonical class+ARIA tokens.

**Where the ARIA lands (Phase 951 / `docs/DECISIONS.md` D4).** The projection is
one function on both tiers, but its TARGET is per-kind: a kind whose body is the
node's semantic element – `Link` (`<a>`), `Button` (`<button>`), `Image`
(`<img>`) and `Media` (`<video>` / `<audio>`) – carries `role` / `aria-*` on that element, and the `aria-*` half of
`ExtraAttributes` follows it there; the `data-*` half stays on the wrapper with
`data-fuaran-node-id`. Every other kind keeps the whole projection on the
wrapper. `Accessibility.forwardsToSemanticElement` is the predicate, shared by
both tiers, so the placement cannot fork between them – and a fixture that pins
an `aria-*` token for one of those three kinds is pinning it on the body element,
not on the wrapper.

### The uniform icon hook (icon-contract)

Every icon-bearing spec (tab header / Fact / Metric / Callout / Button) renders
its `IconSource` as ONE empty placement element, identically in the client and
server renderers (and the TS tier):

```html
<span class="fuaran-icon fuaran-{kind}-icon" data-icon="{name}" aria-hidden="true"></span>
```

The icon NAME rides the `data-icon` attribute, never the text content – the
reference CSS ships no glyphs, so a host with no icon system sees nothing (not
the raw name), and a host maps `data-icon` to glyphs via its own mechanism
(CSS `::before` content, an icon-font class, or hydration-time SVG injection).
`aria-hidden` because every icon-bearing spec pairs the icon with a visible
text label. The corpus pins the hook's classes + `data-icon` per kind, and a
dedicated lock asserts the name never leaks as text content. _(Supersedes the
pre-0.3.0 behaviour, where Tabs/Fact emitted the raw name as text and
Metric/Callout/Button dropped the icon.)_

## Overlay + overflow render-fidelity contract (Phase 289)

Overlays are the #1 render-fidelity hazard class: a server that renders inline
while the client renders into a React **portal** moves the node in the DOM, and
hydration mismatches. `Modal` / `Toast` / `ScrollArea` therefore ship with an
explicit, executable SSR↔CSR contract – pinned in the parity corpus
([`SsrParityTests.fs`](../src/Fuaran.UI.Renderer.Server.Tests/SsrParityTests.fs))
across all three hosts:

1. **No portal – render inline.** Both renderers emit the overlay **in document
   flow at its tree position**. Position, centring, stacking, and backdrop are
   owned entirely by CSS (`position: fixed`, `z-index: var(--fuaran-z-modal/…)`),
   not by relocating the node. The SSR HTML and the CSR DOM are the **same tree
   shape** → `hydrateRoot` finds the DOM it expects.
2. **Closed = `[hidden]`, never absent.** A closed `Modal`/`Toast` stays in the
   DOM behind the native `[hidden]` attribute (`display:none` via the reference
   CSS). Conditionally *omitting* the node would make the server tree differ from
   the client's first render – the classic hydration mismatch. The `open`
   `Binding<bool>` toggles the attribute, not the node's presence.
3. **ARIA is structural and identical.** `Modal` → `role="dialog"` +
   `aria-modal="true"`; `Toast` → `role="status"` + `aria-live="polite"`;
   `ScrollArea` → the Node-level `role="region"` + a `tabindex="0"` scroll
   target. These are literals re-emitted by both renderers and asserted by the
   corpus. `ScrollArea`'s `tabindex` is emitted **lowercase** server-side
   (`prop.custom ("tabindex", …)`) to match what React normalises the client's
   `prop.tabIndex` to – otherwise Feliz.ViewEngine's camelCase `tabIndex` would
   diverge.
4. **Focus management is additive + client-only.** Focus-trap, restore-focus,
   and Esc-to-dismiss are attached on hydration and **do not alter the hydrated
   DOM** – they are behaviour, not structure, so they cannot cause a mismatch.
5. **Overflow is CSS-owned.** `ScrollArea`'s `overflow` clip + scrollbar come
   from the `fuaran-scrollarea-{vertical,horizontal,both}` classes; the optional
   pixel bounds render as an identical inline `max-height`/`max-width` style on
   both sides.

`Toast` is the **declarative, hydration-stable** notification surface; the
imperative `Action.Notify` (no rendered node) is the host-chrome path – see
WIRE_FORMAT.md §3.2 "Toast vs Action.Notify".

### Protected email links (Phase 812)

A `Link` with `protection = email` over a `mailto:` href renders as the same
tree shape on both sides – a `fuaran-link-protected-wrap` span wrapping a
`fuaran-link fuaran-link-protected` anchor – but the **SSR side emits every
character of the sanitised href AND the label as a decimal HTML entity**
(no plaintext address anywhere in the document source, a working `mailto:`
anchor with no JavaScript), while the **CSR side sets the decoded href
directly** (a hydrated DOM reveals nothing the document didn't). The parity
contract is therefore *post-entity-decode*: the two DOMs are identical after
the browser decodes the SSR entities, which is exactly the comparison the
`Display/LinkProtectedEmail` fixture in the SSR-parity corpus locks (plus a
plaintext-absence assertion on the raw SSR output). Cross-host, the wire field
is certified by `nodes/link-protected-1.json` in the conformance corpus –
see WIRE_FORMAT.md §3.2 "Link protection".

## Deterministic-render + client-only-enhancement contract (Phases 290, 293)

`CodeBlock` (syntax highlighting) and `Math` (KaTeX) carry rich rendering that is
**non-deterministic and library-driven** – exactly the kind of thing that breaks
cross-host + SSR↔CSR parity. The contract splits the render in two:

1. **The deterministic floor (parity-checked).** Both renderers emit the same
   bare, escaped structure: `CodeBlock` → `<pre><code class="language-{x}">`
   (HTML-escaped, **no markdown library**) — for an F* / F# `language`, with
   the deterministic highlighting tier's class-only `tok-*` spans inside it
   (Phase 1854 – see [`CODE-HIGHLIGHT.md`](CODE-HIGHLIGHT.md), the normative
   grammars + byte-exact fixture table); `Math` → **native MathML** for the
   closed LaTeX subset, or the raw escaped `source` span for out-of-subset input,
   in a `fuaran-math-{block,inline}` container (Phase 658 – see
   [`MATH-DEGRADATION.md`](MATH-DEGRADATION.md), the normative subset + byte-exact
   fixture table). This is the only output the SSR-parity corpus + the cross-host
   byte-diff compare. The no-JS / SSR / crawler reader gets a correct, readable
   result – now with real superscripts on the MathML tier.
2. **The rich enhancement (client-only, OUTSIDE every parity comparison).** A
   post-hydration pass upgrades the floor in place: a highlighter targets
   `.language-{x}`; KaTeX targets the `.fuaran-math` container (reading the LaTeX
   from `data-fuaran-math-src`) and replaces it wholesale (a separate pass
   KaTeX-renders inline `$…$` / `$$…$$` spans in rendered markdown). Because it
   runs *after* hydration and is never emitted server-side, it can never cause a
   hydration mismatch or a cross-host divergence – highlighting/KaTeX are
   client dependencies, not parity-path ones.

**The KaTeX pass ships (Phase 293).** `@fuaran-ui/renderer` exports
`enhanceMath(root)` (also at the React-free subpath `@fuaran-ui/renderer/enhance-math`)
 – the canonical, host-agnostic, idempotent client pass that KaTeX-renders the
`Math` nodes + inline `$…$`/`$$…$$` markdown in `root`. A host calls it once after
each render/hydration and loads `katex/dist/katex.min.css`. The **F# (Fable)
client reuses the same enhancer via interop** (`[<Import("enhanceMath",
"@fuaran-ui/renderer/enhance-math")>]`) rather than re-implementing it – one
implementation, zero divergence, since both renderers emit identical
`.fuaran-math` container / `.fuaran-markdown` markup. A native pure-F#
`Fuaran.UI.Renderer.MathEnhance` (`enhance` / `enhanceDocument`) also ships, for
Fable apps that don't carry the `@fuaran-ui/*` npm packages – it mirrors the TS
logic (its pure `parseSegments` is .NET-unit-tested against the same cases; the
DOM/KaTeX half is `#if FABLE_COMPILER`-only, verified by transpilation). The
syntax-highlighting pass remains a host integration seam (target `.language-{x}`
with any highlighter; skip or replace a `<code data-highlighted="deterministic">`,
which already carries the Phase 1854 deterministic tier).

This is the same shape as the overlay contract (deterministic structure pinned,
behaviour layered on after) – see `SsrParityTests.fs` (the `CodeBlock` / `Math`
fixtures assert only the bare floor).

### Expandable images (Phase 1079)

`Image.expandable` is the third kind on this page whose render splits into a deterministic floor and
a client-only enhancement — and unlike `CodeBlock`'s highlighting and `Math`'s KaTeX, the floor here
is not merely *readable* without the enhancement, it is **fully functional**:

1. **The floor (parity-checked, emitted by all four renderers).** The `<img>` is wrapped in

   ```html
   <a class="fuaran-image-expand" href="{the sanitised src}" data-fuaran-expandable>…</a>
   ```

   A reader with no JavaScript clicks the picture and the browser opens the full-size asset in its
   own viewer. Nothing about that path depends on hydration, on a script loading, or on the
   enhancement existing. This is the acceptance criterion of the phase and the reason the wire slot
   is a `bool` rather than an `Action`: the declaration says the asset is reachable, and the anchor
   is what makes it so.

2. **The enhancement (client-only, OUTSIDE every parity comparison).** A post-hydration pass over
   `[data-fuaran-expandable]` upgrades the link into an in-page overlay and suppresses the
   navigation. Two implementations ship, both reading the same attribute and emitting the same
   `.fuaran-image-lightbox` markup: the packaged, dependency-free
   [`content/fuaran-image-expand.js`](../src/Fuaran.UI.Renderer/content/fuaran-image-expand.js)
   (the `fuaran-reference-tables.js` shape — one `<script src>`, ES5, no build step) and the
   `@fuaran-ui/renderer/enhance-expandable` module (the `enhance-math` shape, for hosts already
   carrying the npm packages). Neither is emitted by any renderer, so neither can cause a hydration
   mismatch or a cross-host divergence.

**The overlay honours the Modal contract above, in full.** It is a dialog, so it owes what the
declarative `Modal` node owes and the enhancement is not a second, weaker dialog on the same page:
`role="dialog"` + `aria-modal="true"`; `aria-label` taken from the image's own `alt`, so it announces
the picture rather than announcing "dialog"; a **focus trap** across its two focusable elements;
`Escape` (and a backdrop click) to dismiss; **focus restored** to the anchor that opened it, so a
reader tabbing through a gallery keeps their place; and the rest of `document.body` marked
`aria-hidden` while it is open, restored to its prior value on close rather than blanket-removed.
Point 4 of the overlay contract — "focus management is additive + client-only" — is exactly what
licenses all of this: it is behaviour, not structure, so it cannot move the hydrated DOM.

**Two emission rules are the renderer's, not the enhancement's**, and both are pinned by
`SsrParityTests.fs`:

- A `src` the **egress floor refused** emits **no anchor at all** (and no marker attribute). The
  `<img>`'s `src` must exist, so it collapses to the refusal URL; an anchor has no such obligation,
  and `<a href="about:blank">` is precisely the dead control this design exists to avoid. The image
  still renders with its refusal marker.
- With a `caption`, the nesting is `<figure>` → `<a>` → `<img>`, with `<figcaption>` as the
  **anchor's sibling**. The caption is outside the link target: it is prose a reader selects and
  quotes, not a second click surface, and interactive content inside the element whose job is to
  *label* the image inverts the `<figure>`/`<figcaption>` relationship.

With `srcSet`, the candidates stay on the `<img>` (renditions of the thumbnail, sized for the layout
box) while the anchor targets the primary `src` (the full asset). A host that put a candidate behind
the link would pass every structural check and defeat the feature.

The reference stylesheet carries the `.fuaran-image-expand` and `.fuaran-image-lightbox*` rules, so
the overlay is themed by the same tokens as everything around it rather than by inline styles the
enhancement wrote.

## Sortable rendered tables

A `staticRows` `DataGrid` and a markdown-node table both server-render as the
same semantic markup – `<table class="fuaran-table">` with
`.fuaran-table-header` / `.fuaran-table-row` / `.fuaran-table-cell` – so both are
static HTML: complete, readable, and in their authored order, with no data
binding and no client grid library involved. Column sorting over that output is a
**host affordance**, the same posture as the icon hook and the highlight pass:
the language emits the semantics, the host owns the presentation-interaction.

The reference implementation of that affordance ships with the renderer package
as `content/fuaran-reference-tables.js`, beside `content/fuaran-reference.css`.
Serve it as a file – nothing to build, nothing to import, no dependencies:

```html
<link rel="stylesheet" href="/fuaran-reference.css" />
<script src="/fuaran-reference-tables.js" defer></script>
```

Every table on the page with a `thead` and at least two body rows then gains
sortable headers:

- **Cycling.** Click a header, or focus it and press Enter or Space, to cycle
  ascending → descending → **the authored order**. The third activation restores
  rather than adding a third sort: an emitted row order is a deliberate default –
  a grouping, a ranking, a chronology – so leaving a stuck sort would discard
  information the tree carried.
- **`aria-sort`** on the active header mirrors the live state (`ascending` /
  `descending`, removed on restore), so assistive technology reads what the arrow
  shows. The direction glyphs in the reference stylesheet key off that same
  attribute, which is what keeps the two from drifting apart.
- **Numeric parsing through display annotations.** Currency symbols, thousands
  separators, percent signs and `±` markers are stripped before parsing; an
  `a / b` fraction compares by ratio; unparseable text compares case-insensitively.
- **Unmeasured is not zero.** An en-dash placeholder (`–`, or `—` / `-` / empty)
  means *no measurement*, and sorts **last in both directions**. Sorting a column
  to find its worst value must never surface the rows that were never measured.
- **Ties keep their authored order** – the sort is stable, so a partial ordering
  never scrambles the rest of the table.

Two properties matter for the contracts above. The enhancement is **client-only**
and lives outside every parity comparison: it re-orders existing DOM rows and
sets attributes (`data-sortable`, `tabindex`, `aria-sort`), never touching cell
content, so the server-rendered bytes stay byte-identical for every visitor and
the deterministic-render gate is unaffected. And the **no-JS fallback is the
static table itself** – nothing degrades, because nothing was replaced. Since
every attribute the indicator CSS matches on is set by the script, a page that
serves the stylesheet without the script shows no sort affordance at all: a table
never advertises an interaction it cannot perform.

**Author cells as raw values, not pre-formatted strings.** The parser reaches
through the common display annotations, but it is reading rendered text – so a
`CellKind.Numeric` column sorts numerically and reliably, while the same figures
pre-baked into a `CellKind.Text` column as decorated strings sort only as well as
the annotation-stripping happens to manage. Let the cell kind carry the type and
the renderer carry the formatting; sorting then follows for free.

## Email-safe render projection — the Display subset (Phase 441)

`Fuaran.UI.Renderer.Server.Email` is a **second projection of the same tree**,
aimed at the most hostile render target in computing: HTML email. No
JavaScript, no external stylesheet, no flexbox or grid worth relying on, and a
rendering engine per client — Outlook on Windows still lays out through Word.
A scheduled digest is therefore not a fork of the application; it is another
emission of it.

```fsharp
open Fuaran.UI.Renderer.Server

// The content column, for a host's own <body> or a mock-inbox frame:
let fragment = Email.renderStatic tree

// A complete, sendable document (doctype, meta, <title>):
let opts = { Email.defaults with LiveUrl = Some "https://acme.example/report" }
let message = Email.renderDocument opts "Monday briefing" BindingResolver.empty tree

// The structural gate, over any emitted HTML:
let findings : Email.LintFinding list = Email.lint message
```

### The scope line

**This is the feature, not a limitation of it.** The projection is bounded hard
to the **Display subset** — the kinds that carry information rather than
interaction. Everything interactive projects to a **labelled "open live" link**.
A `<button>` in an inbox is a control that looks live and cannot be; a `<form>`
that posts nowhere is worse than an absent one. **The projection never emits a
half-working control.**

| Disposition | Kinds |
|---|---|
| **Rendered** (the Display subset) | Heading · Metric · Fact · LabelValueRow · Badge · Callout · List · Link · Image · Markdown · Progress · CodeBlock · Math · Toast (open) · DataGrid (`staticRows`) |
| **Structural** (children render; the node carries layout only) | Box (all roles) · SplitPanel · SummaryList · Disclosure · ScrollArea · ErrorBoundary · Switch · FragmentRef |
| **Open-live link** (never a control) | Button · Form · Select · FileUpload · Filters · Tabs · Tree · Stepper · Modal · Chart · Map · Media · Embed · Sparkline · Drawing · Custom · Mount · DataGrid (client-library form) |
| **Omitted** (nothing a static digest can convey) | Icon · Skeleton · FragmentDecl · Toast (closed) |

`Email.scope` is that table **in code**, one row per canonical wire kind with the
reason attached, and it is what the renderer and the tests agree on — this
rendering is for a reader. Six declarations in it are narrower than the SSR
answer, deliberately:

- **Math** renders its **escaped LaTeX source**, not the MathML floor. MathML is
  correct in a browser and blank in Outlook; readable source beats invisible
  mathematics.
- **Chart** and **Drawing** link out rather than emitting SVG, which Word's
  engine does not draw. A broken picture is worse than a link.
- **Disclosure** renders **expanded**. `<details>` is inert in Outlook, so a
  collapsed section is content the reader never learns exists.
- **ScrollArea** renders in full — an email has no clipping, and hidden content
  is lost content.
- **Toast**, when closed, is **omitted rather than `[hidden]`**. `[hidden]` is
  not honoured everywhere, and a notification leaking into a digest it was
  closed in is a disclosure bug, not a cosmetic one.
- **Tabs** links out rather than rendering the active panel. A digest that
  silently drops the other panels misrepresents how much it contains.

**The interactive set is derived, not restated.** `Email.interactiveWireKinds`
reads the Phase 442 render-fidelity manifest (`Fuaran.UI.RenderFidelity`) and
takes every kind whose `RichTier` is `Behavioural` — which means precisely
"renders inert server-side, gains its behaviour at hydration". The conformance
corpus asserts each of those has an open-live row in `Email.scope`, and that
`scope` covers every kind in the manifest. **A new interactive `NodeKind`
therefore fails the build rather than silently shipping a dead button to an
inbox.**

### What is guaranteed

- **Table-based layout, inline styles only.** No flex, no grid, no positioning,
  no classes keyed to a stylesheet that will not arrive. A `Box` with a
  `Grid(cols)` layout becomes an *N*-across table row — the KPI row a digest
  opens with, which is exactly the shape flex and grid cannot express here.
- **Determinism.** Same tree + same options ⇒ same bytes. No clock, no id
  minting, no iteration over an unordered collection. Text resolves through the
  SSR renderer's own `renderText` and figures through its own `formatNumber`, so
  a digest and the page it links to cannot disagree about what a number says.
- **Byte-pinned fixtures.** Goldens live in
  [`Fuaran.UI.Renderer.Server.Tests/email-corpus/`](../src/Fuaran.UI.Renderer.Server.Tests/email-corpus/)
  and are compared byte-for-byte, with determinism asserted separately (a golden
  that matches proves equality with the file, not with the next render).
  Regenerate deliberately with `FUARAN_APPROVE_EMAIL_CORPUS=1`, and read the
  diff — a changed golden is a changed email.

> **These fixtures are IN-REPO, and deliberately not in the shared wire-format
> corpus.** That corpus is the cross-host *wire* oracle; the email projection is
> a .NET-side render target no other host implements, so putting fixtures there
> would assert a conformance obligation on hosts that have no such projection.
> Same discipline (Phase 142), different scope.

### Client-matrix validation — findings recorded, not hidden

**Status: the structural half ships; real-client validation is outstanding.**

What **is** automated is the falsifiable half. `Email.lint` scans emitted HTML
for constructs the client matrix is already known to break on, and the corpus
runs it over every fixture:

| Code | Catches |
|---|---|
| `EMAIL-FLEX` / `EMAIL-GRID` | `display:flex`, `display:grid`, `flex-direction`, `grid-template`, `gap:` |
| `EMAIL-POSITION` | `position: fixed / absolute / sticky` |
| `EMAIL-EXTERNAL-CSS` | `<link>`, `<style>`, `@import`, `var(--…)` |
| `EMAIL-SCRIPT` | `<script>`, `javascript:`, inline `on*=` handlers |
| `EMAIL-CONTROL` | `<form>`, `<button>`, `<input>`, `<select>`, `<textarea>` |
| `EMAIL-EMBED` | `<iframe>`, `<svg>`, `<canvas>`, `<video>`, `<audio>`, `<object>`, `<embed>` |
| `EMAIL-DIV-LAYOUT` | any `<div>` — this projection lays out entirely in tables, so one is evidence of an unaudited emission path |
| `EMAIL-ENTITY-QUOTE` | `&apos;` / `&#39;` inside a style attribute, which HTML4-era mail parsers print literally instead of decoding |

**A clean lint is not a claim of email-safety; a dirty one is proof of the
opposite.** The asymmetry is the point, and it is why the corpus also plants a
hostile construct and asserts the lint goes red on it — a scanner that has never
failed is not evidence.

The intended matrix, and its honest status:

| Client | Layout engine | Status |
|---|---|---|
| Outlook 2016 / 2019 / 2021 / Microsoft 365, Windows | Word | **Pending** — the bar; tables + inline styles are chosen for it |
| Outlook (new) / Outlook.com | Chromium-derived web | **Pending** |
| Outlook for Mac | WebKit | **Pending** |
| Gmail web | Gmail sanitiser | **Pending** — strips `<style>`; the inline-only rule is aimed here |
| Gmail Android / iOS | Gmail sanitiser | **Pending** |
| Apple Mail, macOS / iOS | WebKit | **Pending** |
| Yahoo / AOL web | Yahoo sanitiser | **Pending** |
| Thunderbird | Gecko | **Pending** |

**Pending means pending.** Reaching a real-client test service (Litmus, Email on
Acid, or an equivalent) is a network-dependent, credentialed step that has not
been run, so no row above may be reported as passing. The rows are the declared
target list; the lint is what is currently enforced. When the matrix is run,
record the findings **in this table** — including the failures. A degradation
that is written down is a known limit; one that is quietly fixed in a fixture is
a surprise waiting for the next reader.

Until then, **the mock inbox is the guaranteed-good rendering**, which is what
the demo shows.

## Isomorphic hydration (Phase 143)

"Server render for first paint + SEO, hydrate for interactivity, one canonical
tree across both." The server emits the canonical wire-format tree embedded as a
`<script type="application/json">` payload alongside the HTML; a client mount
decodes it and attaches via React `hydrateRoot` (instead of `createRoot`
clobbering the server DOM). The Phase 142 parity contract is what makes this
mismatch-free – server and client emit the same class+ARIA markup, so React's
hydration reconciler finds the DOM it expects.

### Server side – hydration-ready emission

```fsharp
open Fuaran.UI.Renderer.Server

// Body HTML + an embedded <script type="application/json" id="fuaran-hydrate-<rootId>">
// carrying the canonical wire tree (script-injection-escaped):
let html : string = Hydration.renderHydratable BindingResolver.empty tree
```

The embedded JSON is `Fuaran.UI.OpStream.Abstractions.CanonicalJson.encodeNode`
output with `<` / `>` / `&` `\uXXXX`-escaped so a `</script>` substring in node
data can't break out of the element; a JSON parser reads the escapes back, so
the decoded tree is byte-identical to what the server encoded (round-trips
through `Fuaran.UI.Ops.JsonDecode.decodeNode`).

### Client side – the `hydrate` mount (browser, shipped)

The F# client mount is **`Fuaran.UI.Renderer.Hydration`** (Fable + `react-dom/client`
`hydrateRoot`). It uses **model-b**: the client reconstructs the *same* tree in
F# (the same authoring code the server used) and hydrates it – **no in-browser
wire-decode** (the client owns the tree). A minimal Elmish loop drives
interactivity via `Hydration.render` (React reuses the hydrated root):

```fsharp
open Fuaran.UI.Renderer

// view () : ReactElement — reconstruct the tree against the current model.
let rec dispatch msg = (* update model *); Option.iter (fun r -> Hydration.render r (view ())) root
and view () = Render.renderWithSources sources dispatch (Tree.build model)

// Initial hydrate — attach React to the server-rendered DOM in place
// (hydrateRoot, NOT createRoot):
root <- Hydration.hydrateById "hydration-root" (view ())
```

Interactive `Action`s / `Local` state become live **only after hydration**;
`Custom` nodes hydrate via the client registry over the server-rendered shell
("server-render-once, client-attach"). Because the server and client markup are
parity-locked (Phase 142), `hydrateRoot` attaches without a re-render or a React
hydration-mismatch warning. The runnable worked example is
[`samples/hydration/`](../samples/hydration/).

> **Status (shipped + browser-verified 2026-06-07).** Server embed + wire-tree
> round-trip (tested on .NET); the F# **model-b** client mount + the
> `samples/hydration/` worked example are browser-verified (Vite + Fable 5 +
> Claude Preview): the page is fully visible pre-JS, React hydrates with **zero
> hydration-mismatch warnings**, and the Details-tab click switches the panel via
> the hydrated root. (Getting here required trimming the renderer's Fable graph:
> it had transitively pulled the whole of `Fuaran.UI.Ops` via
> `Telemetry.Abstractions → Ops`; fixed by splitting the `TreeOp` type contract
> into `Fuaran.UI.Ops.Abstractions`, so the graph carries the contract rather
> than the apply engine.)
>
> **The in-browser-decode path is TS-tier – and shipped.** Decoding the
> *embedded JSON* in the browser (rather than reconstructing the tree in F#)
> needs a decoder in the browser. `Fuaran.UI.Ops` has been Fable-portable since
> Phase 191 (`docs/migrations/191-fable-portable-ops.md`), so this is a
> **layering** choice rather than a portability constraint — the path lives in
> the (browser-native) TS tier:
> **`@fuaran-ui/renderer`'s `hydrateEmbedded`** reads the server-emitted
> `<script type="application/json">` (id `fuaran-hydrate-<rootId>`, the shared
> contract with the F# `Renderer.Server` `scriptId`), **decodes it via
> `@fuaran-ui/ops`**, and attaches React with `hydrateRoot`. So the F#
> `Renderer.Server` emits the embed and a TS client decodes + hydrates it – the
> cross-tier isomorphic loop. Verified by `@fuaran-ui/renderer`'s
> `hydrate.test.tsx` (real `renderToStaticMarkup` → embed → `decodeNode` →
> `hydrateRoot`, asserting zero React hydration-mismatch – the same React 19
> reconciler a browser runs, under jsdom) – **and live-browser-verified** in the
> TS tier's own `samples/hydration` worked example (`ssr.mjs` server-renders +
> embeds the tree; `main.tsx` decodes via `hydrateEmbedded` + `hydrateRoot`s):
> served on Vite, the page is visible pre-JS and hydrates with zero mismatch
> warnings.

### Interactivity over a decoded tree – ship a verb, not a function

A decoded tree can be made **interactive client-side** without a server round-trip
and without a wire-format change: wire a `runtime` into `hydrateEmbedded` and a
button's action fires through it after hydration. The constraint is what survives
the wire. You cannot serialise a closure, so the `Action` cases split in two:

| Survives the wire (data – dispatchable after decode) | Dies to `<closure>` (callback – inert after decode) |
| --- | --- |
| `SetState`, `Notify`, `Navigate`, `AiTool`, `Chain`, `CommitLocal`, `WriteToClipboard` | `Dispatch` (app message), `Call` (`onResult`), `ReadFileBody` (`onRead`) |

**`Action.WriteToClipboard` since Phase 1126 — the payload is a `TextSource`, and this is the one
row above whose SSR posture depends on which path reaches it.** The table is still right: the action
survives the wire in every arm, because a `TextSource` is data in all three of its own arms. What
changes is who can say what it stands for.

- **On the hydrated client path** the payload is resolved at DISPATCH time, through the same binding
  resolution the renderer resolves a label with — so the reader copies the value they are looking
  at, not the value the document arrived with.
- **On the server-DRIVEN path** the effect is resolved BEFORE it is lowered, through
  `DriverServices.ResolveText`, and `ClientEffect.WriteToClipboard` still carries a plain string
  (see [`SERVER_DRIVEN.md`](SERVER_DRIVEN.md)). The shim performs a write; it does not evaluate a
  tree.
- **On the RESUMABILITY path the disposition now depends on the payload**, and it is the only
  `Action` case in the format for which that is true. A LITERAL payload keeps its `interpret`
  disposition — the resumed page hands the runtime a string it already holds, with no framework
  JavaScript executed. A BOUND or i18n payload is dispositioned **`fallback`**, on exactly the
  `Call` reasoning: the resume interpreter is the zero-JS path and holds no binding sources and no
  i18n catalogue, so it cannot say what the payload stands for. Interpreting it anyway would put the
  DECLARATION on the reader's clipboard instead of the value — a copy that silently succeeds with
  the wrong content, which is worse than one that hydrates the subtree first. Falling back costs
  that one subtree its zero-JS load and nothing else.
- **A no-script static page** attaches nothing, as it does for every other action: the button renders
  inert, the general Input rule.

So the rule is **"ship a verb, not a function":** a server-emitted tree expresses
intent as named, data-carrying actions; the client holds the behaviour (a `runtime`
+ an `update`). For closure-backed interactivity, reconstruct the tree in code (the
F# model-b path) or keep the model server-side (the server-driven tier).

**Default-deny dispatch gate.** Because a decoded action came from *outside*, the TS
`@fuaran-ui/renderer` consults an optional `runtime.canDispatch(descriptor)` gate
**before** the host-effecting cases (`Call` / `Navigate` / `AiTool` / `ReadFileBody`)
fire – the mirror of the F# `IFuaranRuntime.CanDispatch` seam. An absent gate allows
(existing hosts unchanged); a gate returning `false` denies, emitting a diagnostic
and skipping the effect. A standalone host hydrating a tree it does not fully trust
supplies a gate (typically an allowlist) so a decoded `Navigate` / `AiTool` cannot
fire unapproved. This is the client-side counterpart of the server-driven tier's
inbound trust boundary.

### The interactivity axes over one tree

| Axis | Where the model + closures live | Runs which actions | Trade-off |
| --- | --- | --- | --- |
| Fable / model-b hydration | client, in compiled F# | the full space (incl. `Dispatch` / `Call` / `Computed`) | needs a per-app compile/bundle |
| **TS client-decode (this)** | client; decoded structure + a wired `runtime` | the wire-survivable set, gated by `canDispatch` | no per-app bundle, offline-capable; no closure actions |
| Server-driven | the *server* (one channel, a generic shim) | the full space, server-side | needs a live connection per interaction |

## Islands – partial hydration (Phase 163)

Whole-tree hydration (143) pulls the React runtime + a full-tree reconstruction
onto the page – fine for an app surface, wasteful for an SEO page that wants
static HTML with one or two small interactive regions (an audio control, a unit
toggle). **Islands** are the middle tier: mark a subtree as an island and only
*that* subtree hydrates.

```fsharp
// Author: mark the interactive subtrees (render-time-only — rides on the
// wire-omitted ExtraAttributes, so no wire-format change).
let page =
    Fuaran.dashboard "page" { Defaults.dashboard with Children =
        [ staticArticle                                  // inert SSR HTML
          playbackControl |> Node.asIsland "playback"    // hydrates
          unitToggle      |> Node.asIsland "units" ] }    // hydrates

// Server: static page + per-island boundary + per-island hydrate <script>.
let html = Hydration.renderWithIslands sources page
//   (or, with a document shell: Fuaran.UI.Giraffe.fuaranIslandsPage)

// Client (Fable): mount each island independently.
Hydration.hydrateIslands (fun islandId ->
    match islandId with
    | "playback" -> Some (renderClient playbackControl)
    | "units"    -> Some (renderClient unitToggle)
    | _          -> None)
```

The server lifts each island marker onto a `<div data-fuaran-island="<id>">`
**boundary wrapper** (the hydration container) and emits a scoped
`<script type="application/json" id="fuaran-hydrate-island-<id>">` with that
subtree's wire tree. The client locates each boundary, reconstructs the subtree
(model-b, same authoring code), and `hydrateRoot`s it in place – **independent
React roots per island**; an island whose mount throws degrades to its static
HTML without breaking the others. A page with **zero islands emits zero hydrate
script** and is byte-identical to a plain `render`. Mismatch-freedom is
structural: the boundary wrapper's children are exactly the island node's plain
static render (marker stripped), which is what the client renders into it.

### The five-tier client spectrum – one canonical tree

Pick the lightest tier that delivers the interactivity the page actually needs:

| Tier | Ships to the browser | Interactivity | Pick when |
| --- | --- | --- | --- |
| **Static SSR** (`render`) | HTML only | none (real `<a href>` nav) | pure content / SEO; no client behaviour |
| **Islands** (163, this) | HTML + per-island roots | only the marked subtrees | mostly-static page with a few interactive regions; page-weight-sensitive |
| **Whole-tree hydration** (143) | HTML + one root over the whole tree | the full tree | an app surface that benefits from SSR first paint + SEO |
| **SPA** (Phase 12, Fable) | the app bundle | the full tree, no SSR | an app behind auth where first-paint SEO doesn't matter |
| **Server-driven** (152) | a generic ~few-KB shim | the full space, server-side | round-trip-tolerant interactivity with no per-app bundle; a live connection is acceptable |

All five render the **same** canonical `Node` tree; the tier is a deployment
choice, not a re-authoring.

## No dispatch server-side (FGP 3)

`Action`-bearing nodes render inert. There is simply **no host to dispatch to**
server-side – no `IFuaranRuntime`, no `dispatch` sink – so no dispatch path is
silently bypassed; the interactivity arrives with client hydration. The
crawlable, no-JS navigation path is `Display.Link` (a real `<a href>`), which is
exactly why Phase 139
shipped the typed link node ahead of this renderer.

## Giraffe host integration (`Fuaran.UI.Giraffe`, Phase 162)

`Renderer.Server` emits the *body fragment*; every Giraffe / ASP.NET consumer
then hand-rolled the same document shell, `HttpHandler` plumbing, and response
caching. `Fuaran.UI.Giraffe` is the last mile – the document shell becomes
library-*shaped* while the head content stays host-*authored*.

```fsharp
open Fuaran.UI.Giraffe

let opts =
    { FuaranGiraffeOptions.create with
        Theme = Some Fuaran.UI.Defaults.theme
        Customs = serverCustomRegistry          // Phase 141 domain renderers
        Cache = RenderCache.inMemory () }        // or any IFuaranRenderCache

// `withLocale` drives BOTH `lang` and `dir` on `<html>` — one declaration, so
// the two cannot disagree, and `withLocale "ar-EG"` gets `dir="rtl"` with no
// second statement. A shell that declares no locale emits neither attribute;
// `FuaranGiraffeOptions.Sources.Locale` supplies the ambient default.
let shell =
    { (DocumentShell.create "Pricing — Acme" |> DocumentShell.withLocale "en") with
        MetaDescription = Some "Simple, transparent pricing."
        Canonical = Some "https://acme.example/pricing"
        OpenGraph = [ "og:title", "Pricing — Acme"; "og:type", "website" ]
        JsonLd = [ productJsonLd ]
        Stylesheets = [ "/fuaran-reference.css" ] }

let webApp =
    choose
        [ route "/pricing" >=> fuaranPage opts shell pricingTree           // static SSR document
          route "/pricing/fragment" >=> fuaranFragment opts pricingTree    // body fragment (HTMX)
          route "/app" >=> fuaranHydratablePage opts shell appTree ]       // document + hydrate payload
```

| Handler | Emits |
|---|---|
| `fuaranPage` | A full `<!DOCTYPE html>` crawlable document, static SSR. |
| `fuaranHydratablePage` | The document + the Phase 143 hydrate `<script>` payload. |
| `fuaranFragment` | The body fragment only (no shell). |

**Deterministic ETag + 304 + render cache.** Every response whose inputs have an
identity carries a strong ETag = SHA-256 over the canonical tree wire-form + the
options identity (theme CSS, egress policy, `Custom` registry, ambient locale,
host-furnished instant, i18n catalog) + the shell signature;
`If-None-Match` serves `304 Not Modified` with no body and no re-render. A
host-supplied `IFuaranRenderCache` is consulted before render and populated
after – the default `RenderCache.none` is a zero-cost pass-through, and
`RenderCache.inMemory ()` is a **bounded** in-process store
(`RenderCache.defaultCapacity` documents, LRU eviction; `RenderCache.bounded n`
sizes it yourself). The bound is not incidental: the key is a content hash, so a
high-fan-out surface mints a fresh key per distinct tree and a never-evicting
store grows for the process lifetime. The render
mode (static vs hydratable vs fragment) folds into the ETag, so the three
emissions of one tree get distinct cache keys.

**Per-request sources need a `SourcesKey` (Phase 1532).** The options identity
cannot cover `Sources.QueryResults` / `State` / `Filters` / `Selections` /
`ComputedContext`, nor a replaced i18n resolver or capability invoker: those are
`obj` values and host closures, and no adapter can project them into bytes. So a
host that builds `FuaranGiraffeOptions` per request names the variant —
`SourcesKey = Some (sprintf "u:%s|rev:%d" user.Id user.DataRevision)` — and that
token folds into the ETag. It is a cache key, not a secret: it is hashed into a
public validator, so give it a discriminator rather than a tenant's data.

Say nothing and the adapter does not guess. A request with host data in its
sources and no declared key is served with **no `ETag` and `Cache-Control:
no-store`**; configuring a render `Cache` in that state is refused where the
handler is built. Until this phase such a request got a source-blind validator,
which meant a shared cache could serve one user's document to another and — with
the cache off — the second user's browser still won a `304` against the first
user's ETag.

**Injection safety** follows the document-shell boundary above: text fields
HTML-escape via the server renderer's `Markup`; URL fields (`Canonical`, stylesheet hrefs,
script srcs) route through `Renderer.Sanitize.sanitizeUrlOrBlank`; **JSON-LD is
the one sanctioned raw-JSON injection point** (host-trusted) and is script-escaped
exactly like the Phase 143 hydrate payload so it cannot break out of `<script>`.

**Giraffe isolation.** Giraffe is a dependency of `Fuaran.UI.Giraffe` only – the
language tier and `Renderer.Server` stay Giraffe-free. The adapter composes with
(does not depend on) `Fuaran.UI.ServerDriven.AspNetCore`'s live endpoints. Worked
example: [`samples/giraffe-ssr/`](../samples/giraffe-ssr/).
