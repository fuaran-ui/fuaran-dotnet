# Fuaran host-styling checklist

This file enumerates the CSS variables and class hooks the Fuaran renderer emits, plus the contract a host stylesheet must honour to render Fuaran UI correctly. Companion of [`HOST-INTEGRATION-CHECKLIST.md`](HOST-INTEGRATION-CHECKLIST.md) (which covers host-integration-tier wiring). Forge consumers can drop the packaged `content/fuaran-reference.css` straight in; non-forge hosts and consumers with their own design tokens read this file end-to-end and bridge per [`docs/THEME-BRIDGE-GUIDE.md`](docs/THEME-BRIDGE-GUIDE.md).

Phase 12 session 3b shipped the reference stylesheet at `samples/demo/index.css`. Phase 12.H (this checklist's authoring) packs it as `content/fuaran-reference.css` in the `Fuaran.UI.Renderer` NuGet under Apache 2.0, completes the 7×N tone matrix for callout / progress / pill / metric, and turns the previously-implicit class contract into the document below. Phase 12.K (next) will migrate the variable surface into a typed `Theme` record – this checklist remains the canonical source for "what classes does the renderer emit".

The renderer NEVER emits Tailwind utility classes or inline hex colours. Every visual decision is reachable from a CSS variable (Section 1) and styled against a class hook (Sections 2–4). Two override paths are supported: re-binding variables at the `:root` layer (preferred) or replacing the reference stylesheet wholesale (kept open for §4l down-shift portability).

## 1. CSS variables

The renderer's reference stylesheet ([`src/Fuaran.UI.Renderer/content/fuaran-reference.css`](src/Fuaran.UI.Renderer/content/fuaran-reference.css)) binds these variables at the `:root` layer. Consumers override by re-binding at their app shell. Every variable reference in the reference CSS uses the `var(--X, fallback)` form so an unstyled-mode renderer (no consumer stylesheet, no reference stylesheet) still shows recognisable defaults.

### 1.1 Tone palette (7 × 3 = 21 variables)

| Tone | Background | Foreground | Border |
|---|---|---|---|
| `default` | `--fuaran-tone-default-bg` | `--fuaran-tone-default-fg` | `--fuaran-tone-default-border` |
| `subdued` | `--fuaran-tone-subdued-bg` | `--fuaran-tone-subdued-fg` | `--fuaran-tone-subdued-border` |
| `brand` | `--fuaran-tone-brand-bg` | `--fuaran-tone-brand-fg` | `--fuaran-tone-brand-border` |
| `success` | `--fuaran-tone-success-bg` | `--fuaran-tone-success-fg` | `--fuaran-tone-success-border` |
| `warning` | `--fuaran-tone-warning-bg` | `--fuaran-tone-warning-fg` | `--fuaran-tone-warning-border` |
| `critical` | `--fuaran-tone-critical-bg` | `--fuaran-tone-critical-fg` | `--fuaran-tone-critical-border` |
| `info` | `--fuaran-tone-info-bg` | `--fuaran-tone-info-fg` | `--fuaran-tone-info-border` |

`ToneVariant` cases at [`Fuaran.UI/Types.fs:607`](src/Fuaran.UI/Types.fs). The naming root is `--fuaran-tone-{toneVar}-{bg|fg|border}` where `toneVar` matches the lower-cased DU case ([`Theme.toneVar`](src/Fuaran.UI.Renderer/Theme.fs)).

### 1.2 Spacing scale (5 variables)

Lifted out of hardcoded pixels in Phase 12.H so consumers can override compact / spacious densities without forking the reference CSS.

| Variable | Reference value | Used by |
|---|---|---|
| `--fuaran-space-xs` | `4px` | spacer-small, fine gaps inside cells |
| `--fuaran-space-sm` | `8px` | row spacing, button vertical padding, default node margin (plain flow only — §6) |
| `--fuaran-space-md` | `12px` | stack and grid default gap (the whole spacing between their children — §6), card body padding, button horizontal padding |
| `--fuaran-space-lg` | `16px` | card padding, dashboard gap (the whole spacing between its children — §6), panel padding |
| `--fuaran-space-xl` | `24px` | spacer-large, top-level container padding |

### 1.3 Typography scale (7 size + 4 weight + 3 line-height = 14 variables)

| Variable | Reference value | Used by |
|---|---|---|
| `--fuaran-text-xs` | `12px` | help text, table headers, grid pill, caveat, badge |
| `--fuaran-text-sm` | `13px` | Metric label, form label, tab body, callout, progress label |
| `--fuaran-text-base` | `14px` | body default, buttons |
| `--fuaran-text-lg` | `16px` | card heading |
| `--fuaran-text-xl` | `20px` | mid-sized headings |
| `--fuaran-text-2xl` | `24px` | large headings |
| `--fuaran-text-3xl` | `28px` | Metric value |
| `--fuaran-font-weight-regular` | `400` | body |
| `--fuaran-font-weight-medium` | `500` | buttons, table headers, Metric label |
| `--fuaran-font-weight-semibold` | `600` | headings, card heading |
| `--fuaran-font-weight-bold` | `700` | Metric value |
| `--fuaran-line-height-tight` | `1.25` | dense headings |
| `--fuaran-line-height-normal` | `1.5` | body default |
| `--fuaran-line-height-relaxed` | `1.75` | spacious mode (Phase 12.K) |

### 1.4 Component dimensions (7 variables)

| Variable | Reference value | Used by |
|---|---|---|
| `--fuaran-button-pad-y` | `var(--fuaran-space-sm, 8px)` | button vertical padding |
| `--fuaran-button-pad-x` | `var(--fuaran-space-md, 12px)` | button horizontal padding |
| `--fuaran-radius-sm` | `4px` | inputs, callouts, small surfaces |
| `--fuaran-radius-md` | `6px` | buttons, table |
| `--fuaran-radius-lg` | `8px` | cards, panels, Metric |
| `--fuaran-radius-full` | `9999px` | pills, badges |
| `--fuaran-border-width` | `1px` | every bordered surface |

### 1.4b Component extension points (fallback-only by design)

These are per-component and legacy knobs a host may re-bind, and they are the one group the reference stylesheet does **not** declare at `:root`: each exists as the fallback in its own `var(--X, fallback)` site. Promoting tokens into `:root` is a typed-surface contract change (the 191-variable bijection spans `Theme`, `Theme.toCssVariables`, `Fuaran.UI.ColourDesigner.Compiler`, `fuaran-reference.css`, all four sibling CSS copies, `ThemeTests`, and `CompilerAndGrammarTests` — `--fuaran-surface-*`, `--fuaran-selection-*`, `--fuaran-tone-*-{outline-border,solid-bg,on-solid,hover-solid-bg,active-solid-bg}`, `--fuaran-font-{display,sans,mono}`, `--fuaran-accent-*`, `--fuaran-code-*`, `--fuaran-control-height-*`, `--fuaran-measure`, `--fuaran-gutter`, `--fuaran-section-auto-*`, `--fuaran-aside-auto-rule-start`, and `--fuaran-chart-*` already live inside that 191-variable `:root` bijection).

Re-binding any §1.4b extension point works the same as `:root` tokens — set it on an app shell or scoped box and every matching `var()` site reads it:

| Variable | Fallback / default | Used by |
|---|---|---|
| `--fuaran-tab-padding-{y,x}`, `--fuaran-tab-indicator-{color,height}`, `--fuaran-tab-text-{color,active-color,hover-color}` | `8px` / `24px` / `#1d4ed8` / `2px` / `#636b79` / `#1e40af` | tab strips (defaulting indicator & active text through `--fuaran-selection-{indicator,fg}`) |
| `--fuaran-segmented-{bg,active-bg,active-fg,divider-color}` | `var(--fuaran-tone-subdued-bg)` / `#ffffff` / `#1d4ed8` / `var(--fuaran-surface-rule)` (the track and dividers follow the theme, so they read in dark; the active option is painted from `--fuaran-selection-*`) | segmented controls / horizontal trays |
| `--fuaran-breakpoint-{sm,md,lg}` | `640px` / `768px` / `1024px` | mirrored JS/CSS media thresholds (`@media` queries repeat px literally) |
| `--fuaran-focus-ring-style` | `solid` | `:focus-visible` `outline-style` |
| `--fuaran-tone-{tone}-{hover-border,active-border,focus-bg,focus-fg}` | per-tone fallbacks | secondary button / form hover border and consumer state bridges |
| `--fuaran-code-copy-bg` | `#313244` | code-pane copy button |
| `--fuaran-code-copy-border` | `#45475a` | code-pane copy button border |
| `--fuaran-avatar-size` | `40px` | avatar width + height |
| `--fuaran-disclosure-summary-padding` | `var(--fuaran-space-md, 12px) var(--fuaran-space-lg, 16px)` | disclosure `<summary>` padding |
| `--fuaran-modal-backdrop` | `rgba(0, 0, 0, 0.5)` | modal scrim |
| `--fuaran-modal-max-width` | `560px` | modal dialog width cap |
| `--fuaran-toast-max-width` | `360px` | toast width cap |
| `--fuaran-shadow-lg` | `0 10px 15px -3px rgba(0, 0, 0, 0.1)` | raised surfaces (popover, toast) |
| `--fuaran-shadow-xl` | `0 20px 25px -5px rgba(0, 0, 0, 0.1)` | modal dialog |
| `--fuaran-z-modal` | `1000` | modal stacking order |
| `--fuaran-z-toast` | `1100` | toast stacking order |

### 1.5 Weight, emphasis, appearance, and surface rules

`fuaran-reference.css` styles all four orthogonal semantic style axes:

- **`StyleWeight`** (`fuaran-weight-{compact|standard|spacious}`): `compact` tightens button padding and wrapper font size (`13px`) and compacts card/callout/metric padding; `standard` inherits ambient density without defeating consumer `:root` overrides; `spacious` opens button and container padding.
- **`Emphasis`** (`fuaran-emphasis-{quiet|normal|loud}`): `quiet` softens card/callout/metric borders to transparent and subdues direct `.fuaran-text` ink; `normal` inherits; `loud` weights labels `600` (`--fuaran-font-weight-semibold`) and binds container borders to `--fuaran-accent-outline-border`.
- **`Appearance × ToneVariant`** (`.fuaran-appearance-{plain|subtle|outline|solid}` paired with `.fuaran-tone-{7 tones}` and `.fuaran-kind-button.fuaran-appearance-*`): covers all 7 tones across all 4 explicit appearances using the 42-token tone palette.
- **`SurfaceRole`** (`.fuaran-surface-{canvas|region|sunken|chrome|overlay}`): scopes local `--fuaran-surface-*` custom properties.

All class hooks remain documented in Section 2.0 below so Tailwind-JIT-shaped consumers can pre-safelist them.

### 1.5b Coverage is enforced, not documented (Phase 431)

The class contract in Sections 2–4 is executable. `src/Fuaran.UI.Tests/CssCoverageTests.fs` enumerates every class the renderer can emit — the Theme projections by *running* them over every DU case, the structural per-spec vocabulary by *scanning* the renderer sources — and fails the build when one has no rule in `content/fuaran-reference.css` and no declared absence. A declared absence names the class that carries the chrome instead, and the suite checks *that* class really is styled, so an exemption cannot be a mute-list entry. The same suite asserts the TypeScript tier's byte-copy of the stylesheet is identical, which is what carries that coverage proof across to the copy.

**So a new class hook is not shipped until it has a rule or an entry.** Adding one to a renderer without either turns the build red here, rather than surfacing as an unstyled node in a downstream host's page.

### 1.5c The tier copies are generated (Phase 432)

`content/fuaran-reference.css` is the **canonical** concatenated stylesheet (`content/fuaran-mechanics.css` + `content/fuaran-reference-skin.css`); every other host tier ships a byte-copy of it, and `@fuaran-ui/renderer` also ships standalone `fuaran-mechanics.css` (mirrored from `Fuaran.UI.Renderer/content/fuaran-mechanics.css`). Those outputs are **generated, not hand-copied**:

```powershell
dotnet run --project Build.fsproj -- Css          # concatenate mechanics + skin and rewrite every tier copy present in this checkout
dotnet run --project Build.fsproj -- CssCheck     # verify mechanics invariants, concatenation, and every tier byte-copy
```

`CssCheck` is wired into the `Check` gate, so an edit to `fuaran-mechanics.css` or `fuaran-reference-skin.css` that has not been concatenated and propagated fails for the author who made it. That is the point of running it from this side: each consuming tier already locks its own copy, but only that tier's suite sees the drift, in a repo the author was not in — which is how a preceding change left two copies serving a stylesheet two rule families behind. A tier whose repo is not in the checkout is reported as *not checked* rather than passing quietly.

### 1.5c2 Two-layer stylesheet split: standalone `fuaran-mechanics.css` + skin (Phase 3162)

`fuaran-reference.css` is built deterministically by concatenating two source layers declaring `@layer fuaran.mechanics, fuaran.surfaces, fuaran.components, fuaran.utilities;`:

1. **`content/fuaran-mechanics.css` (`@layer fuaran.mechanics` plus unlayered `@media` rules):** design-language-invariant renderer layout and accessibility mechanics — logical-property RTL rules, `flex` / `grid` / `column-count` masonry (`break-inside: avoid`), the direct-child zero-margin contract (`DECISIONS.md` D35), `[hidden]` enforcement, visually-hidden `<legend>` and live-region helpers, overlay / combobox / tooltip / popover / modal positioning and z-index stacking, rating SVG mask geometry, `@media (prefers-reduced-motion: reduce)`, responsive collapse breakpoints, and `@media print` defaults + break-control rules. It contains **zero** `#rrggbb` / `oklch(...)` / `rgb(...)` aesthetic colour literals and **zero** `:root` theme variable declarations, and is packaged standalone in `Fuaran.UI.Renderer` (`content/fuaran-mechanics.css`) and `@fuaran-ui/renderer` (`@fuaran-ui/renderer/css/mechanics` / `./css/fuaran-mechanics.css`) so external design-language authors can layer their own skin over it without forking renderer mechanics.
2. **`content/fuaran-reference-skin.css` (`@layer fuaran.surfaces, fuaran.components, fuaran.utilities`):** the Fuaran Reference aesthetic — `:root` (exact 191-variable bijection), `.fuaran-surface-{canvas|region|sunken|chrome|overlay}` token re-bindings, heading variants, content roles, font voices, density weights, emphasis, `Appearance × Tone × State`, the 5-layer orthogonal runtime state cascade, and the container auto-separation rules consuming the 8 `--fuaran-section-auto-*` and `--fuaran-aside-auto-rule-start` custom properties. Those rules read the node's WRAPPER, where every style class sits, and style the landmark inside it: `.fuaran-node:not([class*="fuaran-appearance-"]):not(.fuaran-surface-region):not(.fuaran-surface-sunken):not(.fuaran-surface-chrome):not(.fuaran-surface-overlay) > .fuaran-box-section` (and its `::before` top-rule hook), and the same guard `> .fuaran-box-aside`. A declared appearance, or a Region / Sunken / Chrome / Overlay surface, suppresses the automatic treatment. The shipped default separation is `Rules` (Phase 3205): a hairline above an undeclared section and beside an undeclared aside, and no frame.

**External design-language authoring contract:** load `fuaran-mechanics.css` first, then declare your skin rules inside `@layer fuaran.surfaces`, `@layer fuaran.components`, and `@layer fuaran.utilities` (declaring `@layer fuaran.mechanics, fuaran.surfaces, fuaran.components, fuaran.utilities;` at the top of your stylesheet). Because unlayered `@media` rules in `fuaran-mechanics.css` (reduced motion, mobile collapse, print) sit above `@layer` in CSS cascade precedence, your skin gains print, RTL, overlay stacking, and D35 spacing behaviour automatically while overriding base mechanics without `!important`. If your skin supports live separation-policy switching, bind the two wrapper-guarded selectors above (and the section's `::before` for `--fuaran-section-auto-rule-top`) to the 8 `--fuaran-section-auto-*` / `--fuaran-aside-auto-rule-start` tokens. A selector that reads a style class on the landmark element itself (`.fuaran-box-section.fuaran-surface-region`, `.fuaran-box-section:not([class*="fuaran-appearance-"])`) cannot do what it says: the landmark never carries one.

**One painter per kind (Phase 3205).** A node's `fuaran-appearance-*`, `fuaran-tone-*` and `fuaran-surface-*` classes sit on its wrapper, and the generic `.fuaran-appearance-*` rules paint the wrapper. Buttons, badges and callouts paint their own element instead (`.fuaran-kind-button.fuaran-appearance-* > .fuaran-button`, `.fuaran-kind-badge.fuaran-appearance-* > .fuaran-badge`, and since Phase 3220 `.fuaran-kind-callout.fuaran-appearance-* > .fuaran-callout`), and one rule, `.fuaran-node:is(.fuaran-kind-button, .fuaran-kind-badge, .fuaran-kind-callout)[class*="fuaran-appearance-"]`, leaves their wrapper unpainted. A skin that gives another kind element painters adds it to that list; `CssCoverageTests` fails when the two disagree. A skin that paints a wrapper for one of those kinds draws a second, full-width frame around the control.

**A Solid Section or Aside is a surface of its own (Phase 3220).** A Section or Aside box whose node declares Solid is filled with its tone's solid colour and inked with its on-solid colour on the wrapper. Inside the landmark the skin re-binds `--fuaran-tone-default-fg`, `--fuaran-tone-subdued-fg` and the three `--fuaran-surface-*-ink` tokens to `currentColor` (the wrapper's ink), and `--fuaran-tone-default-bg`, `--fuaran-tone-subdued-bg` and `--fuaran-surface-bg` to `transparent`, so text reads on the fill and a nested neutral box sits on it rather than cutting a light hole in it. A skin that paints Solid sections must re-ink their content the same way, or its text inherits the page's ink on the fill.

### 1.5e Writing direction: the sheet is LOGICAL; the shell is not (Phase 1114)

Every inline-axis rule in the canonical sheet is expressed in CSS **logical** properties —
`margin-inline-start` / `padding-inline-end` / `border-inline-start` / `inset-inline-start` /
`inset-inline-end` / `inset-inline` / `text-align: start|end` / `float: inline-end`. The consequence
for a host is short: **set `dir` and the whole component vocabulary mirrors.** There is no RTL
stylesheet, no override block to import, and no per-component opt-in. A nested subtree that sets its
own `dir` mirrors only itself, which is what a mixed-direction page is made of — an Arabic page with
a left-to-right table of identifiers in it, say. The sheet's own header enumerates the three physical
usages that survive deliberately and why, and the only two `[dir="rtl"]` rules in it flip the
disclosure chevron's GLYPH, never any geometry.

Two things this does **not** do for you, and they are the whole of the host-side work:

1. **The `dir` attribute itself.** Nothing in the stylesheet emits it. A host derives it from the
   document's locale — in this repo `Formatting.textDirection : string -> string` is that
   derivation, and the Giraffe `DocumentShell` is its first consumer. A tier that ships the
   byte-copy inherits the mirroring and inherits **none** of this.
2. **A host that re-implemented the class hooks** rather than serving the sheet (the §1 option (b)
   path) must make the same physical→logical substitution in its own rules. Serving a mirrored
   vocabulary from a sheet whose own rules are physical produces a page that is half-mirrored, which
   is worse than one that is not mirrored at all.

**Per-tier handoff — enumerated here for [Phase 1128](../../roadmap/phases/1128-platform-baseline-host-adoption.md).**
The CSS moves by byte-copy; the shells do not, and each tier's shell is a different seam:

| Tier | Inherits the mirrored sheet | Still owes a `lang` / `dir` declaration |
|---|---|---|
| `fuaran-ts` | yes — `packages/renderer/css/fuaran.css` | its standalone-bundle mount and any host page template it ships |
| `fuaran-go` | yes — `renderer/content/fuaran-reference.css` | the static-HTML + islands document emitter (the `<html>` open tag it writes) |
| `fuaran-rs` | yes — `css/fuaran.css` | the server-side emitter and the `wasm32` client's mount root |
| `fuaran-py` | yes — `src/fuaran_ui/renderer/content/fuaran-reference.css` | the server-HTML renderer's document wrapper |
| `fuaran-swift` / `fuaran-kt` | n/a — native surfaces, no stylesheet | the platform's own layout-direction setting, from the same locale |

Each of those shells needs the same two facts the F# shell now derives: the BCP-47 tag, and the
direction that follows from it. The derivation is small and deterministic (an RTL script set, an RTL
language-default set, script-subtag-wins) — port it, do not re-derive it, and do not reach for a
runtime locale database, because the answer must be the same string on the server that emits the
markup and the client that hydrates it.

### 1.5f The sheet has a PRINT medium, and a host re-implementing it owes one too (Phase 1124)

`content/fuaran-reference.css` carries two `@media print` blocks. A host that replaces the sheet
wholesale (route (b) in this document's header) inherits neither, and the failure is silent in the way
this document exists to make loud: nothing renders wrong, nothing logs, and the defect appears on paper
in somebody else's office.

**The two blocks are different kinds of obligation and only one of them is optional.**

- **The AUTHORED block is a wire contract.** `.fuaran-break-inside-avoid`, `.fuaran-break-before-page`,
  `.fuaran-grid-rows-together` and `.fuaran-grid-repeat-header` are the projections of four declared
  wire members (`BoxSpec.keepTogether` / `.breakBefore`, `DataGridSpec.keepRowsTogether` /
  `.repeatHeader`). A document that declares one has STATED a fact about itself, and a sheet with no
  rule for it silently drops that statement. This block is not a default and not a preference — a host
  reproducing the class vocabulary owes these four rules, and the vocabulary fingerprint (§1.5d) is
  what makes their absence detectable.
- **The DEFAULTS block is an opinion, and a good one.** What a page does on paper when the author
  declared nothing: transient and pointer-only chrome hidden, collapsed detail expanded, atomic tiles
  kept whole, headings not stranded, tone legible without a background fill, absolute link
  destinations printed. A host is free to disagree with any of it. What a host should not do is have
  no answer, which is what "no `@media print` at all" is.

**The rule the defaults follow, restated here so a re-implementation can apply it rather than copy the
selector list.** Hide what is transient or pointer-only; hide a control whose whole content is an
affordance glyph, and KEEP one carrying authored text; keep anything that records WHICH DATA this is
(a filter bar, a pager status) — a table printed without its filters makes a claim it cannot support;
expand collapsed DETAIL of what is on the page (disclosures, transcripts, scroll areas) but leave
ALTERNATIVES alone (tab panels, switch stages — the reader chose between them, and printing the
unchosen ones is a different document); and give `break-inside: avoid` only to shapes that are always
atomic, never to anything a wire member already governs.

**ORDER THE DEFAULTS FIRST.** Both blocks reach the same fragmentation properties at the same
specificity, so at equal specificity the later rule wins — and it must be the author's. The reference
repo pins this with a test (`PrintCascadeTests`) rather than a comment, because the failure has no
symptom until someone prints.

**Three things the reference sheet deliberately does NOT do**, each of which a re-implementation should
decline for the same reasons rather than rediscover: no `@page` rule (page size, margins and running
furniture are the reader's, chosen in their own print dialogue — the wire format's charter puts the
paged medium outside the language, and that applies to the reference host's stylesheet too); no
`print-color-adjust: exact` (forcing fills to print spends the reader's ink to rescue a tone channel
that should not have depended on colour, and it would conceal the fact that it had); and no blanket
row cohesion (`keepRowsTogether` is the wire member that says exactly that, and a default would make
every declaration of it change nothing).

**Two audited limits, recorded because CSS cannot close them and a host should not spend time trying.**

1. **A closed `<details>` prints closed** on any engine implementing neither `::details-content` nor
   the legacy display leg. The content is in the markup either way, so a host with a stricter
   requirement opens the elements before printing — from script, not from the sheet.
2. **A `Media` transport with no `poster` prints as an empty rectangle**, and its mandatory `label`
   reaches the DOM only as `aria-label`, which is not rendered text. The sheet gives the transport a
   border so the rectangle reads as a deliberate frame rather than a smudge, and that is the whole of
   what a stylesheet can do: `<video>` and `<audio>` are replaced elements, so `::after` on them
   generates nothing and the label cannot be surfaced from CSS. Making it visible would be a renderer
   EMISSION change — a decision about what the reference host puts on the page — and is deliberately
   not taken here.

**What audits clean today, for the avoidance of a second audit.** Charts, sparklines and drawings print
losslessly: they are real SVG geometry from the shared builder, so they are vector on paper at any
resolution, and they are kept whole by the defaults. Grids print their resolved rows with header
repetition available on declaration. Forms print their controls with resolved values and inert-looking
chrome, so a filled form reads as a record rather than as an empty one.

### 1.5d The stylesheet carries a class-vocabulary fingerprint (Phase 433)

A host serves its stylesheet from `Fuaran.UI.Renderer` and — if it server-renders — emits its classes from `Fuaran.UI.Renderer.Server`. Nothing couples those two package versions. A host that pins one and serves the other's sheet gets no error at all: nodes render unstyled or mis-styled, and a shipped control appearing as a bare browser input reads as a design choice rather than as version skew. That is the same failure the Range control had before §1.5b, arriving across a package boundary instead of an authoring one.

`content/fuaran-reference.css` therefore carries a stamp in its header naming the class vocabulary it was written against:

```css
/* fuaran-vocabulary-fingerprint: fv1:db6e4135e0aa5b83 */
```

and the renderer exposes the matching value, so the host can assert the two agree.

**What the fingerprint covers.** The **class vocabulary** — exactly the enumeration §1.5b's coverage suite builds, which is the Theme projections run over every DU case unioned with the structural class literals scanned out of the renderer sources. It moves when a class enters or leaves the vocabulary.

**What it deliberately does not cover.** The **rules**. Re-colouring `.fuaran-callout`, retuning the token defaults, or adding a media query leaves it unchanged. It answers *does this sheet know the classes this renderer emits* — the skew that silently breaks a control — and nothing else. Whole-sheet identity is a different question with a different answer already: the sha256 printed by `Build.fsproj -- CssCheck`, and the byte-copy assertion in §1.5c. A host that needs byte identity should hash against the packaged copy rather than read the fingerprint as if it meant that.

**The recommended host assertion.** Do it once at startup, and fail hard — the whole value is that a mismatch stops a deploy instead of producing a bug report about a page looking wrong:

```fsharp
open Fuaran.UI.Renderer.Server

match Render.checkStylesheet (File.ReadAllText servedStylesheetPath) with
| Ok () -> ()
| Error message -> failwith message   // do not degrade to a warning
```

`Render.vocabularyFingerprint` is the constant if you would rather compare it yourself, and `Render.stylesheetFingerprint` reads the stamp out of a stylesheet's text. All three take or return plain values and read no files: where a host's stylesheet comes from — a static file, an embedded resource, something fetched at boot — is the host's business, and a check that guessed would be checking the wrong bytes.

Two boundaries worth stating, because both are decisions rather than omissions. An **unstamped** sheet is an `Error`, not a pass: a host that calls this has asserted the served sheet is the packaged one, and staying silent about a sheet that cannot be identified is precisely the outcome the check removes. And a host serving **its own replacement sheet** (the §4l down-shift path) should not call this at all — it implements the class hooks in Sections 2–4 directly, and the fingerprint of the reference sheet says nothing about whether it did.

**The value is machine-maintained, in three links.** `Theme.vocabularyFingerprint` is pinned rather than computed, because half the vocabulary is read out of the renderer *sources*, which a shipping package cannot see at runtime. So: the coverage suite recomputes the truth and fails naming the value to pin when the vocabulary moves; `-- CssCheck` (wired into `Check`) fails when the stylesheet's stamp and the constant disagree; and the byte-copy check carries the stamp to every tier. Changing the vocabulary is therefore: run the suite, paste the value it names into `Theme.fs`, run `-- Css`, commit the sheet and its three tier copies in the same change-set. No step of that is remembered rather than enforced.

### 1.5g The cross-repo stylesheet defects, and where each stands (Phases 1648, 1674, 1701, 1702)

Every item below is REAL and MEASURED against the current sheet and renderers. None is repairable in
this repo alone, for one shared reason: each changes the canonical stylesheet, and the canonical
stylesheet is byte-copied into four sibling reference implementations (§1.5c). A change here with
the copies unlanded turns `CssCheck` — and the byte-copy assertion §1.5b relies on — red for
everyone until all five land, which is a repo-wide stop for work that has nothing to do with the
change. So each is recorded with the exact bytes, so the change-set that does land it is an edit
rather than a re-derivation. The landing order is fixed and is not a preference: **this repo first**
(its gate is what pins the copies), then `fuaran-ts`, `fuaran-go`, `fuaran-rs`, `fuaran-py`.

**Phase 1674 landed (a) and (c) TOGETHER, and the reason is worth keeping.** (a) moves the sheet's
bytes and (c) moves the vocabulary fingerprint, which restamps the sheet — so each on its own costs
the same five-repo sync, and doing them separately would have cost it twice for no separable review.
(b) was the one of the three that also needed a renderer EMISSION change, in five renderers, which
is a different size of act; Phase 1701 landed it. (d) arrived later and from a different direction —
it was filed by a session that could SEE it and fixed by the first session that could MEASURE it.
All four are closed, and each is kept below with what it cost, because the class recurs.

**(a) — LANDED, Phase 1674. Three fallback/declaration mismatches the 2026-07-30 design-system
audit missed.** A
`var(--X, fallback)` whose fallback disagrees with `:root`'s declaration means unstyled mode and
styled mode disagree about a metric or a colour — a host that drops the sheet gets a subtly
different rendering rather than a plainly unstyled one, which is harder to notice and harder to
attribute. Phase 914dcf7 reconciled six of these; three were missed, and are:

| Token | `:root` declares | Disagreeing fallbacks |
|---|---|---|
| `--fuaran-text-sm` | `13px` | `14px`, at four sites |
| `--fuaran-tone-default-disabled-fg` | `#6b7280` | `#9ca3af`, at two sites |
| `--fuaran-tone-success-border` | `#6ee7b7` | `#86efac`, at one site |

The fix was the declaration's value at every site — the same direction 914dcf7 took, for its
reason: the `:root` value is the one a host overriding the token sees, so the fallback is what
should move. Applied at all seven sites and synced to the four copies. **Nothing a styled host
renders moved**, which is the whole character of this class of defect: a `var()` fallback applies
only where the token is undeclared, so the change is invisible in styled mode by construction and
visible only in the unstyled mode it was wrong in.

**(b) — LANDED, Phase 1701. `.fuaran-table-row:hover` claimed `cursor: pointer` unconditionally.**
The rule (shared with `.fuaran-grid-row:hover`) told every reader that every row was clickable, when
only a row whose grid declares `onRowClick` is. A pointer cursor over inert content is a promise the
markup does not keep, and it is the kind of thing a reader learns to distrust rather than reports; at
least one host was scoping its own neutralisation to undo it.

**The fix is a renderer-EMITTED class the hover rule consumes.** `fuaran-grid-row-interactive` is
emitted beside `fuaran-grid-row` on exactly the rows of a grid declaring `onRowClick`, and
`cursor: pointer` moved onto `.fuaran-grid-row-interactive:hover`. The hover BACKGROUND stayed where
it was, on every row: it says "this is the row under your pointer", which is true of a row you
cannot click. Only the promise of a click moved. Being a new class it moved the fingerprint
(`fv1:e56df5af70231f8e` → `fv1:253483dae447ee83`) and therefore the stamp and all four copies, per
§1.5d — the cost 1674 predicted, paid once.

**The decision the item left open — is a row interactive because the GRID declares a row action, or
because the row itself carries one?** The wire answers it: there is no per-row action to carry.
`onRowClick` is a grid-level closure-bearing slot, so the grid's declaration is the only fact any
host can read, and every host now reads the same one. Two consequences are worth stating because
they are the parts a reader is most likely to think are bugs:

- **A `staticRows` grid is marked on no row, whatever it declares.** That mode honours no row action
  in any tier — its rows are `TextSource` cells, not the row values a declared action is applied to —
  so `Fuaran.table` pins `OnRowClick` to `None` and the client leg drops a declared one. A marked row
  there would promise a click nothing can deliver. `fuaran-table-row` therefore carries no pointer at
  all now, which is exactly what the item was about.
- **The client tier's SELECTION fallback is deliberately not marked.** A bound row with no declared
  action still writes the clicked row to the selection store, and where a row key is declared that is
  visible. But selection is the HOST's fallback rather than the document's declaration: a host with
  no selection at all (every SSR tier here) would emit a different class set for the same document,
  and the class has to survive hydration byte-identically. So the marker states what was DECLARED,
  and a selection-only row renders with the ordinary arrow.

**What the reference SERVER host can and cannot answer for.** It draws a bound grid as a hydration
placeholder, so it emits no bound row and the positive half of the claim is answered by the hosts
that render bound rows (`fuaran-ts`'s server tier, `fuaran-go`, `fuaran-py`, `fuaran-rs`). What it
does answer, and not vacuously, is every negative half — including the static leg, where the
declaration is in scope at exactly the point the rows are built and must still reach no row. That
asymmetry is stated in the obligation itself (`WIRE_FORMAT.md` §3.6.24 rule 3) rather than left as a
gap in one suite.

**Pinned, not merely fixed.** The corpus roster declares
`DataGrid/interactive-row-only-with-action`, so all five hosts enumerate the claim from the artefact
and report it unchecked until each asserts it — the §1.5g(c) lesson applied in advance: `CssCheck`
compares stylesheet BYTES and the coverage scan sees NAMES, so an emission condition is invisible
from either instrument and needed a third.

**(c) — LANDED, Phase 1674. The two SSR hosts disagreed on the file-input class.** `Fuaran.UI.Renderer` emits
`fuaran-file-upload-input` on a `FileUpload`'s `<input type="file">`; `Fuaran.UI.Renderer.Server`
emits `fuaran-file-upload-control` for the same element. Both are declared bare hooks — the
reference sheet holds no opinion on native file-input chrome — so nothing about the SHEET is wrong,
and that is exactly why it survived: `CssCheck` compares stylesheet BYTES while the coverage scan
sees NAMES, so a name that is in the vocabulary and unstyled is invisible from either side. A host
selecting on the class the client gave it gets neither styling nor a DOM match against the static
render.

**The decided direction is that the SERVER adopts `fuaran-file-upload-input`**, and the reasoning is
worth keeping because it is not symmetric. The client's name is the older one; it is the one the
reference sheet's declared-absence note was written about first; and `-control` reads as the wrapper
in a vocabulary where `fuaran-file-upload` already *is* the wrapper, so it is the more confusing of
the two names for the element it names. What made it a cross-repo change rather than a two-line
edit is §1.5d: retiring `fuaran-file-upload-control` REMOVED a class from the vocabulary, which moved
`Theme.vocabularyFingerprint` (`fv1:533d4239b16f57b7` → `fv1:e56df5af70231f8e`), which restamped the
sheet, which moved all four byte copies. **And it is pinned now rather than merely fixed**, which is
what closes the pair of blind spots: `CssCoverageTests` asserts that both F# renderers name the file
input the same way, and can go red (proved by reverting the server to `-control`). That assertion is
deliberately NOT in the declared-tier-divergence list beside it — that list is for substitutions the
spec SANCTIONS, and this was never sanctioned.

**The divergence was FIVE-way, not two.** The shard recorded two hosts because two were looked at.
`fuaran-go`'s and `fuaran-py`'s renderers had both copied the F# SERVER's spelling, so three of the
five emitted `-control` and two (`fuaran-ts`'s pair, `fuaran-rs`'s server) emitted `-input`. All three
moved in this change-set — one line each, and no golden anywhere in the estate carried the class, which
is exactly why nothing was red while three hosts disagreed with two.

**What is NOT done, and is the durable form of this pin**: a `render-fidelity.json` obligation naming
the class, which would make every host's obligation suite assert it rather than leaving four hosts
pinned by nothing. It was drafted and withdrawn deliberately: a newly declared obligation turns every
host's obligation suite RED until that host writes a checker (their suites say so in their headers —
"a newly declared obligation on a kind this host renders arrives here as a claim with no checker"), so
it is a five-host change-set of its own and arming it mid-campaign would have stopped four repos for a
divergence that is now closed.

**What is already safe.** The server-driven `ReadFileBody` shim does not depend on either name — it
resolves the control by `input[type="file"]`, deliberately, because a shim that keyed off a class
would work against one host and fail silently against the other (Phase 1648). So the divergence is a
styling and DOM-query trap, and no longer a functional one.

**(d) — LANDED, Phase 1702. A HIDDEN `.fuaran-tooltip` widened the document at 375px.** Filed by
Phase 1129 as "7px of scroll width", diagnosed by Phase 1674 to the arithmetic, and fixed here — the
first of these four that needed a LAYOUT ENGINE rather than a reading, which is why it outlived three
phases on a machine with no browser binaries. Two independent defects, both measured in Edge 152 at a
375px viewport, and it is worth separating them because only one is the phantom:

| | Before | After |
|---|---|---|
| `documentElement.scrollWidth`, nothing hovered | **482** | **375** |
| `clientWidth` | 375 | 375 |
| hidden hint's border box | 346px wide | 0 (collapsed) |
| revealed hint's border box | 346px | 320px |

1. **`box-sizing` was never declared**, and this sheet imposes no global reset — so
   `max-inline-size: min(20rem, calc(100vw - 2rem))` was a CONTENT-box cap and the hint's real box
   was 26px wider than the comment beside it claimed. One declaration; visible in the revealed row
   above.
2. **`visibility: hidden` does not take a box out of the scrollable overflow region.** The hint is
   absolutely positioned, so its bounds still widened the viewport's scroll area while nobody was
   hovering anything. That is the phantom: a horizontal scrollbar with nothing to scroll to, on a
   page whose only wide thing is invisible — the worst class of defect to report, because there is
   nothing to point at. `transform: scale(0)` while hidden collapses it (scrollable overflow is
   computed from TRANSFORMED boxes), riding the same 120ms delay `visibility` already uses so the
   fade-OUT still plays.

**Three other candidates were measured and rejected, and the measurements are the reason.**
`display: none` collapses it and discards the reason the rule says `visibility` in the first place
(the element stays in the a11y tree's reach for an eagerly-resolved `aria-describedby`). Clipping the
WRAPPER while it rests collapses it and clips every descendant's focus ring and shadow in the state a
page spends all its time in. **Clamping the hint to its wrapper (`max-inline-size: 100%`) — the
candidate that reads best on paper — collapses it and ruins it: measured at 78px wide by 303px tall,
a column of single words.** A hint on a two-word node is not allowed to be two words wide.

**What is deliberately NOT fixed.** A hint that is actually ON SCREEN near the right edge still
overflows, by 81px in the same probe. That is not a regression and not an oversight: collision-aware
flipping needs measurement and is the client-tier enhancement `WIRE_FORMAT.md` §3.1 declines to claim
for the reference renderer. This phase closed the phantom — overflow caused by something no reader
can see — and left the visible case exactly where the spec puts it.

**The change is declarations only, so the vocabulary fingerprint did not move** (`fv1:253483dae447ee83`
before and after) and the sheet was not restamped. It still cost the four-copy sync of §1.5c, because
the BYTES moved: `CssCheck` compares bytes, and §1.5d's restamp is a second, independent trigger
rather than the only one.

### 1.5h Mount theme-scope boundary isolation and portalled-overlay inheritance (Phase 3343)

Container-scoped `Box.themeScope` declarations (Phase 3179) emit validated `--fuaran-*` CSS custom properties onto a `Box` container. Because CSS custom properties inherit down the DOM tree and detach when an overlay is portalled out of its lexical container, two coupled rules govern isolation boundaries and overlays across all five hosts:

1. **Mount boundary reset and re-anchor (`.fuaran-mount-boundary`, `.fuaran-mount-placeholder`):**
   - `fuaran-mechanics.css` establishes `isolation: isolate;` on `.fuaran-mount-boundary` so host and guest stacking contexts do not interleave.
   - `fuaran-reference-skin.css` re-anchors all 191 typed `--fuaran-*` theme tokens on `.fuaran-mount-boundary:not([data-fuaran-theme-inherit="true"]), .fuaran-mount-placeholder:not([data-fuaran-theme-inherit="true"])` to `var(--fuaran-root-<suffix>, <reference-default>)`, while `Theme.toCss` emits matching `--fuaran-root-<suffix>` anchor declarations on `:root`. A host using either the packaged stylesheet or a custom root `Theme` therefore re-anchors unconsenting guests to the host root baseline rather than leaking an ancestor `Box.themeScope`.
   - When an ancestor `Box.themeScope` is active during rendering (or a guest declares its own `Theme`), client and server renderers emit deterministic re-anchor declarations onto the mount boundary (routing through CSP slot `"theme"` under `CspMode.Strict`): guest theme values when a guest `Theme` is declared, host root baseline (`var(--fuaran-root-*, default)` or the active root `Theme` value) for typed tokens, and `initial` for arbitrary non-`:root` `--fuaran-*` extension tokens so custom properties never silently cascade into the guest subtree.
   - Standalone `Mount` nodes with no enclosing `Box.themeScope` and no explicit guest `Theme` emit no extra inline style or CSP class; existing markup stays unchanged.
   - Opt-in inheritance is explicit per host seam (`Render.installGuestThemePolicy` returning `GuestThemePolicy.Inherit` in .NET, or `GuestSeam.inheritTheme` in TypeScript), which emits `data-fuaran-theme-inherit="true"` on `.fuaran-mount-boundary`, suppresses the re-anchor reset, and lets the enclosing lexical `themeScope` flow into the guest subtree.

2. **Lexical `Box.themeScope` propagation onto `Modal` and `Popover` overlays:**
   - Every host renderer tracks the merged lexical `Box.themeScope` map down the render walk (inner `Box.themeScope` overrides outer keys; an isolating `Mount` boundary clears the host scope for the guest subtree).
   - When a `Modal` (`Modality = Modal`) or `Popover` (`Modality = Popover`) renders inside a non-empty lexical `Box.themeScope`, the renderer forwards the merged sorted `--fuaran-*` declarations onto the overlay root (`.fuaran-modal-overlay` or `.fuaran-popover`), routed through CSP slot `"theme"` under `CspMode.Strict`.
   - When an overlay is portalled out of its lexical DOM ancestor (for example via `overlayPortalContainer={document.body}` on `<FuaranRenderer>`), carrying the forwarded `--fuaran-*` declarations directly on the overlay root preserves its enclosing `Box.themeScope` tokens even when mounted under `document.body`.
   - Overlays rendered outside any `Box.themeScope` emit no extra style attribute or CSP class.

### 1.6 Interaction state matrix & 5-layer runtime state cascade

The static tone palette (`7 × 6 = 42` vars) is paired with **70 tone-state variables** (`7 tones × 10 slots`: `hover-bg`, `active-bg`, `hover-fg`, `active-fg`, `focus-border`, `hover-solid-bg`, `active-solid-bg`, `disabled-bg`, `disabled-fg`, `disabled-border`), **3 `:root` focus-ring globals** (`color`, `width`, `offset`; `--fuaran-focus-ring-style` stays in §1.4b), and **3 selection tokens** (`--fuaran-selection-{bg,fg,indicator}`), giving consumers static hex overrides across idle, hover, focus, active, selected, invalid, and disabled states without `color-mix()` browser drift.

Plus the **3 focus-ring globals** in `:root` controlling `:focus-visible` outline shape (`--fuaran-focus-ring-style` sits in §1.4b):

| Variable | Reference value | Notes |
|---|---|---|
| `--fuaran-focus-ring-color` | `#93c5fd` | drives `outline-color` on `:focus-visible` |
| `--fuaran-focus-ring-width` | `2px` | drives `outline-width` |
| `--fuaran-focus-ring-offset` | `2px` | drives `outline-offset` |
| `--fuaran-selection-bg` | `#eff6ff` | selected fill (`grid-row-selected`, tree items, segmented options, pressed toggle buttons) |
| `--fuaran-selection-fg` | `#1d4ed8` | selected foreground ink |
| `--fuaran-selection-indicator` | `#1d4ed8` | selected active indicator (`tab-active::after`, borders, row start indicator) |

#### 1.6.1 5-layer orthogonal runtime state precedence

`fuaran-reference.css` evaluates runtime states in strict precedence order:

1. **Selection** (`[aria-selected="true"]`, `[aria-checked="true"]`, `[aria-pressed="true"]`, `.fuaran-grid-row-selected`, `.fuaran-tab-active`)
2. **Validation** (`[aria-invalid="true"]`)
3. **Pointer** (`:hover`, `:active`, explicitly guarded by `:not(:disabled):not([aria-disabled="true"]):not(.fuaran-tab-disabled)`)
4. **Focus** (`:focus-visible` outline — orthogonal to fill/border so focus never erases selection or validation)
5. **Availability** (`:disabled`, `[aria-disabled="true"]`, `.fuaran-tab-disabled`)

Explicit **selected + hovered** and **selected + disabled** rules preserve `--fuaran-selection-bg` and `--fuaran-selection-indicator` on selected rows, trees, tabs, segmented options, and pressed buttons so simultaneous hover or disabled states never wash out active selection.

#### 1.6.2 Static fallback rules

- **Hover** – each slot shifts one stop darker on the palette ladder.
- **Focus** – outline ring composes via `:focus-visible`; `focus-border` tints focusable controls.
- **Active** – darker-than-hover slot shift.
- **Disabled** – drains non-selected controls to subdued disabled slots (`bg: #f3f4f6`, `fg: #6b7280`, `border: #d1d5db`) while keeping `cursor: not-allowed` and preserving selected indicators.

The `:root` block declares all 191 ColourDesigner-aligned variables, including passive tone-state, chart (`--fuaran-chart-*`), accent (`--fuaran-accent-*`), code syntax (`--fuaran-code-*`), control-height (`--fuaran-control-height-*`), measure/gutter, and section-auto tokens.

#### 1.6.3 Anti-patterns (extending §6)

- **Don't drop the `:focus-visible` distinction in favour of bare `:focus`.** The reference CSS deliberately uses `:focus-visible` so keyboard navigation gets the outline ring but mouse clicks don't. Consumers who want both can layer their own `:focus { ... }` rule on top; consumers who want only-keyboard behaviour get it by default.
- **Don't `outline: none` interactive elements at the base layer.** The reference declares the outline ring through `:focus-visible` so removing it at the base layer would create an unstyled-focus moment. If a host design demands no outlines, override `--fuaran-focus-ring-width: 0;` instead – the outline declaration still emits, but its width collapses to zero.
- **Don't bind the per-state tokens as `color-mix()` of the base tones.** The reference uses static hex values for cross-browser consistency (the phase body flagged sRGB-vs-OKLCH drift). If a consumer wants `color-mix()`-derived state colours, they can re-bind individual variables; the contract is that the variable holds a CSS colour expression, not that it's a static hex.
- **Don't apply per-state tokens to non-interactive surfaces** (`.fuaran-metric`, `.fuaran-callout`, `.fuaran-badge`). The variable surface includes the passive tones for completeness (a consumer might author hover-able variants), but the reference CSS does not apply them – pre-12.N convention preserved.

## 2. Class hooks the renderer emits

Every Fuaran node renders inside a wrapper element whose `className` is computed by [`Theme.nodeClassName`](src/Fuaran.UI.Renderer/Theme.fs:110). That string is the concatenation of:

1. `fuaran-kind-{...}` – per-`NodeKind` tag (Section 2.1).
2. `fuaran-node fuaran-tone-{...} fuaran-weight-{...} fuaran-emphasis-{...}` – semantic-style tokens (Section 2.0).

Inner kind-specific class hooks are emitted by the per-kind renderers (Section 3+).

### 2.0 SemanticStyle hooks (always present on outer wrapper)

| Class | Source | Notes |
|---|---|---|
| `fuaran-node` | every node | base hook; consumers MUST NOT override (see anti-patterns) |
| `fuaran-tone-{default,subdued,brand,success,warning,critical,info}` | `style.Tone` | 7 variants |
| `fuaran-weight-{compact,standard,spacious}` | `style.Weight` | 3 variants – styled in reference CSS (§1.5) |
| `fuaran-emphasis-{quiet,normal,loud}` | `style.Emphasis` | 3 variants – styled in reference CSS (§1.5) |
| `fuaran-appearance-{plain,subtle,outline,solid}` | `style.Appearance` | 4 explicit variants (omitted on `Auto`) paired with `.fuaran-tone-*` |
| `fuaran-surface-{canvas,region,sunken,chrome,overlay}` | `style.Surface` | 5 explicit surface scopes (omitted on `Auto`) binding `--fuaran-surface-*` |

### 2.1 Per-`NodeKind` base hooks (25 variants)

One class per `NodeKind<'Msg>` case ([`Theme.kindClass`](src/Fuaran.UI.Renderer/Theme.fs:76)):

| `NodeKind` case | Emitted class | Notes |
|---|---|---|
| `Layout.Dashboard` | `fuaran-kind-dashboard` | |
| `Layout.Stack` | `fuaran-kind-stack` | |
| `Layout.GridLayout` | `fuaran-kind-grid-layout` | distinct from `fuaran-kind-grid` (Visualisation) |
| `Layout.SplitPanel` | `fuaran-kind-split-panel` | |
| `Layout.Tabs` | `fuaran-kind-tabs` | |
| `Layout.Card` | `fuaran-kind-card` | |
| `Layout.Stepper` | `fuaran-kind-stepper` | |
| `Layout.SummaryList` | `fuaran-kind-summary-list` | Phase 12.P – single-card-of-rows shape |
| `Display.Heading` | `fuaran-kind-heading` | |
| `Display.LabelValueRow` | `fuaran-kind-label-value-row` | Phase 12.P – single label-left / value-right row |
| `Display.Markdown` | `fuaran-kind-markdown` | |
| `Display.Metric` | `fuaran-kind-metric` | |
| `Display.Badge` | `fuaran-kind-badge` | |
| `Display.Sparkline` | `fuaran-kind-sparkline` | |
| `Display.Spacer` | `fuaran-kind-spacer` | |
| `Display.Callout` | `fuaran-kind-callout` | |
| `Display.Progress` | `fuaran-kind-progress` | |
| `Display.Skeleton` | `fuaran-kind-skeleton` | |
| `Input.Form` | `fuaran-kind-form` | |
| `Input.Filters` | `fuaran-kind-filters` | |
| `Input.Button` | `fuaran-kind-button` | |
| `Input.FileUpload` | `fuaran-kind-file-upload` | |
| `Input.Select` | `fuaran-kind-select` | |
| `Visualisation.DataGrid` | `fuaran-kind-grid` | distinct from `fuaran-kind-grid-layout` (Layout) |
| `Visualisation.Chart` | `fuaran-kind-chart` | |
| `Visualisation.Table` | `fuaran-kind-table` | |
| `Visualisation.Map` | `fuaran-kind-map` | |
| `Custom(moduleId, componentId, _)` | `fuaran-kind-custom fuaran-custom-{moduleId}-{componentId}` | both segments sanitised – see Section 5 |

## 3. Dynamic class suffixes (the Tailwind-safelist list)

Classes whose suffix is computed at render-time from spec / state. Tailwind JIT can't see these without explicit safelisting; the list below is the canonical safelist source.

### 3.1 Layout-side dynamic suffixes

| Class | Source |
|---|---|
| `fuaran-stack-vertical` / `fuaran-stack-horizontal` | `StackSpec.Orientation` |
| `fuaran-stack-wrap` | added when `StackSpec.Wrap = true` (Phase 12.P); below 640px a wrapping row stays a row (Phase 3206) |
| `fuaran-layout-grid-declared` | added beside `fuaran-layout-grid` when a `Grid` layout's `templateColumns` was declared (Phase 3206) |
| `fuaran-layout-grid-single` | added beside `fuaran-layout-grid` for a `Grid` layout from `cols = 1` (Phase 3206) |
| `fuaran-layout-masonry-single` | added beside `fuaran-layout-masonry` for a `Masonry` layout of `cols = 1` (Phase 3206) |
| `fuaran-tabs-horizontal` / `fuaran-tabs-vertical` | `TabsSpec.Orientation` |
| `fuaran-tab-active` | added to selected tab in `Tabs` |
| `fuaran-stepper-step-active` | added to current step in `Stepper` |
| `fuaran-split-pane-left` / `fuaran-split-pane-right` | first / second child in `SplitPanel` |

### 3.2 Display-side dynamic suffixes

| Class | Source |
|---|---|
| `fuaran-spacer-small` / `fuaran-spacer-medium` / `fuaran-spacer-large` | `SpacerSpec.Size` |
| `fuaran-progress-indeterminate` | added when `ProgressSpec.Indeterminate = true` |
| `fuaran-sparkline-empty` | added to sparkline when source resolves to empty |
| `fuaran-heading-eyebrow` / `fuaran-heading-caption` / `fuaran-heading-lead` | `Node.Style.Role` on `Heading` (`Eyebrow` / `Caption` / `Lede` — `None` emits no suffix, D79) |
| `fuaran-label-value-row-emphasis` | added when `Node.Style.Emphasis = Loud` on `LabelValueRow` (D79) |

### 3.2a Motion suffixes (Phase 12.F – outer-wrapper)

The renderer emits one `fuaran-motion-{token}` class on the outer wrapper when `Node.Motion = Some token`. Eight tokens; four ship with `@keyframes` in the reference CSS, four are no-op class hooks for consumer extension.

| Class | Source | Reference CSS rule |
|---|---|---|
| `fuaran-motion-none` | `Motion.None` | no-op |
| `fuaran-motion-pulse-during-load` | `Motion.PulseDuringLoad` | `@keyframes fuaran-motion-pulse` – opacity 1 → 0.5 → 1 |
| `fuaran-motion-fade-in-on-mount` | `Motion.FadeInOnMount` | `@keyframes fuaran-motion-fade-in` – opacity 0 → 1 |
| `fuaran-motion-slide-in-from-below` | `Motion.SlideInFromBelow` | no-op |
| `fuaran-motion-shake-on-error` | `Motion.ShakeOnError` | `@keyframes fuaran-motion-shake` – ±4px translateX |
| `fuaran-motion-rotate-on-refresh` | `Motion.RotateOnRefresh` | no-op |
| `fuaran-motion-slide-in-from-right` | `Motion.SlideInFromRight` | `@keyframes fuaran-motion-slide-in-right` – translateX(16px) + fade |
| `fuaran-motion-expand-collapse` | `Motion.ExpandCollapse` | no-op |

`@media (prefers-reduced-motion: reduce)` disables every shipped keyframe rule. Consumers authoring overrides for the no-op hooks should respect the same media query.

### 3.3 Input-side dynamic suffixes

| Class | Source |
|---|---|
| `fuaran-button-unwired` | added to buttons whose `OnClick` action transitively contains a non-Dispatch / non-Chain branch (Call / Notify / Navigate / SetState / AiTool) – Phase 12 session 3b convention to mark substrate-routed actions visually |

### 3.5 The uniform icon hook

Every icon-bearing spec (tab header / Fact / Metric / Callout / Button) renders its `IconSource` as one EMPTY placement element – `<span class="fuaran-icon fuaran-{kind}-icon" data-icon="{name}" aria-hidden="true"></span>`. The icon name rides `data-icon`, never the text content; the reference CSS ships no glyphs, so with no host icon system the hook renders as nothing. Map `data-icon` to glyphs with your own mechanism, e.g. `.fuaran-icon[data-icon="user"]::before { content: ...; }`, an icon-font class added by hydration, or SVG injection.

| Class | Emitted on |
|---|---|
| `fuaran-icon` | every icon hook (shared base) |
| `fuaran-tab-icon` | a tab header with `Icon` set |
| `fuaran-fact-icon` | a Fact with `Icon` set (inside `.fuaran-fact-value`) |
| `fuaran-metric-icon` | a Metric with `Icon` set (leads the tile) |
| `fuaran-callout-icon` | a Callout with `Icon` set (leads the column) |
| `fuaran-button-icon` | a Button with `Icon` set (leads the label) |

### 3.4 Visualisation-side dynamic suffixes

| Class | Source |
|---|---|
| `fuaran-skeleton-row` | one per row in `SkeletonSpec.Rows` |
| `fuaran-grid-row` / `fuaran-table-row` | every data row (clickable when `OnRowClick` is wired) |

## 4. Per-spec tone / variant suffixes

The `Node.Style` (`SemanticStyle`) axes project to per-component class suffixes via `ElementPlan` and `Theme`. Since D79 (`fuaran#3160`), `Node.Style` (`ToneVariant`, `Appearance`, `StyleRole`, `Emphasis`, `StyleWeight`, `SurfaceRole`, `FontVoice`, `TextDirection`) is the single wire source of visual truth across all components: `Callout`, `Progress`, `Metric`, `Toast`, `Badge`, `Button`, `Heading`, `Fact`, `Icon`, and `LabelValueRow` all read their styling directly from `Node.Style` rather than duplicate spec fields.

### 4.1 Tone-bearing components (5 × 7 = 35 classes)

The full 7×N matrix landed in Phase 12.H (with `Toast` completed in Phase 3152). Pre-12.H several tones rendered the default styling because their CSS rules were missing – Phase 12.H closed this gap by completing the matrix in `fuaran-reference.css` AND propagating tone through `renderMetric`, and Phase 3152 added `.fuaran-toast-{default|subdued|brand}` alongside the four status toast rules. Under D79 (`fuaran#3160`), all tone-bearing components read `node.Style.Tone` directly.

| Component | Default | Subdued | Brand | Success | Warning | Critical | Info |
|---|---|---|---|---|---|---|---|
| Callout | `fuaran-callout-default` | `fuaran-callout-subdued` | `fuaran-callout-brand` | `fuaran-callout-success` | `fuaran-callout-warning` | `fuaran-callout-critical` | `fuaran-callout-info` |
| Progress | `fuaran-progress-default` | `fuaran-progress-subdued` | `fuaran-progress-brand` | `fuaran-progress-success` | `fuaran-progress-warning` | `fuaran-progress-critical` | `fuaran-progress-info` |
| Pill (grid cell) | `fuaran-pill-default` | `fuaran-pill-subdued` | `fuaran-pill-brand` | `fuaran-pill-success` | `fuaran-pill-warning` | `fuaran-pill-critical` | `fuaran-pill-info` |
| Metric | `fuaran-metric-default` | `fuaran-metric-subdued` | `fuaran-metric-brand` | `fuaran-metric-success` | `fuaran-metric-warning` | `fuaran-metric-critical` | `fuaran-metric-info` |
| Toast | `fuaran-toast-default` | `fuaran-toast-subdued` | `fuaran-toast-brand` | `fuaran-toast-success` | `fuaran-toast-warning` | `fuaran-toast-critical` | `fuaran-toast-info` |

The tone suffix uses `Theme.toneVar` – the same function the outer wrapper uses for `fuaran-tone-*` – so the two classes always match for the same `ToneVariant` value.

### 4.2 Badge styling (`fuaran-badge-*` from `Node.Style.Tone`, 6 classes)

`BadgeVariant` was retired onto `Node.Style.Tone` in D79 (`fuaran#3160`). Renderers project `Node.Style.Tone` to the six existing `.fuaran-badge-*` hooks:

| `Node.Style.Tone` | Class |
|---|---|
| `Default` \| `Subdued` | `fuaran-badge-neutral` |
| `Brand` | `fuaran-badge-brand` |
| `Success` | `fuaran-badge-success` |
| `Warning` | `fuaran-badge-warning` |
| `Critical` | `fuaran-badge-critical` |
| `Info` | `fuaran-badge-info` |

### 4.3 Button styling (`fuaran-button-*` from `Node.Style.Appearance × Tone`, 4 classes + 1 modifier)

`ButtonVariant` was retired in D79 (`fuaran#3160`). Ergonomic builders (`Fuaran.primaryButton`, `secondaryButton`, `tertiaryButton`, `destructiveButton`) populate `Node.Style` directly, and renderers project `(Appearance, Tone)` to the button hooks:

| `Node.Style` `(Appearance, Tone)` | Class |
|---|---|
| `(Solid, Critical)` | `fuaran-button-destructive` |
| `(Solid, _)` | `fuaran-button-primary` |
| `(Plain, _)` | `fuaran-button-tertiary` |
| `(Auto \| Subtle \| Outline, _)` | `fuaran-button-secondary` |
| (modifier) | `fuaran-button-unwired` (see Section 3.3) |

### 4.4 Heading & row emphasis hooks (`Node.Style.Role` & `Node.Style.Emphasis`)

- **Heading (`StyleRole` → `fuaran-heading-*`):** `HeadingVariant` was retired onto `Node.Style.Role` in D79 (`fuaran#3160`). `Eyebrow` emits `fuaran-heading-eyebrow`, `Caption` emits `fuaran-heading-caption`, `Lede` emits `fuaran-heading-lead`, and `None` / `Data` emit no suffix.
- **Fact & LabelValueRow (`Emphasis` → `*-emphasis`):** `FactSpec.Emphasis` and `LabelValueRowSpec.Emphasis` were retired onto `Node.Style.Emphasis` in D79 (`fuaran#3160`); `Emphasis.Loud` emits `fuaran-fact-emphasis` / `fuaran-label-value-row-emphasis`.
- **Legacy neutral mapping (`Badge`):** because fuaran defines `--fuaran-tone-subdued-*` (and no `--fuaran-tone-neutral-*`), consumers wanting the neutral badge to share subdued styling should keep `.fuaran-badge-neutral` reading `var(--fuaran-tone-subdued-*)` — both `ToneVariant.Default` and `ToneVariant.Subdued` map to `fuaran-badge-neutral`.

## 5. Reserved class fragments (Custom nodes)

`NodeKind.Custom(moduleId, componentId, props)` carries unconstrained-string `moduleId` and `componentId`. The renderer projects each through `Theme.sanitiseClassFragment` ([`Theme.fs:32`](src/Fuaran.UI.Renderer/Theme.fs)) which replaces every character outside `[a-zA-Z0-9_-]` with `-` before interpolation into the emitted `fuaran-custom-{moduleId}-{componentId}` class.

**Implications for hosts:**

- A `Custom("My Module", "Pill Chart", _)` node emits `fuaran-custom-My-Module-Pill-Chart` – DO NOT assume the raw IDs survive verbatim.
- Two distinct Custom nodes that differ only in characters the sanitiser collapses (e.g. `"my.module"` and `"my-module"`) collide on the same class. Pick module/component IDs that are already CSS-identifier-safe to avoid surprise.
- The `fuaran-kind-custom` base class is always present on the outer wrapper, so styling-by-class against `fuaran-kind-custom { ... }` catches every Custom node regardless of sanitisation.

### 5.1 The `IFuaranRuntime.TryRenderCustom` runtime hook (Phase 12.F)

Pre-12.F, the renderer always emitted the labelled-placeholder fallback for every Custom node. Phase 12.F gives `IFuaranRuntime` a new abstract member so hosts can register real renderers per `(moduleId, componentId)`:

```fsharp
abstract TryRenderCustom :
    moduleId : string * componentId : string * props : Map<string, JVal> -> ReactElement option
```

Renderer dispatch order (both renderers, since Phase 2897; the element plans are `Fuaran.UI.Renderer.RenderParity`'s):

1. A renderer registered in the render's scope (`ctx.Runtime.TryGetCustomRendererInScope`) wins, once its content hash is classified. Its body is emitted bare, or inside `<div class="fuaran-custom-wrapper fuaran-custom-{moduleId}-{componentId}">` when the node declares exposed ids (`data-fuaran-exposed-node-ids`) or renders past an advisory hash mismatch (`data-fuaran-custom-hash-mismatch="advisory"`) – `customWrapperAttributes`.
2. No registered renderer: `<div class="fuaran-kind-custom-placeholder fuaran-custom-{moduleId}-{componentId}" data-fuaran-custom-module="{moduleId}" data-fuaran-custom-component="{componentId}">[fuaran:custom {moduleId}.{componentId}]</div>` – `customPlaceholderAttributes` / `customPlaceholderText`. This holds whatever the node declares: with no body there is nothing to refuse. The server alone can describe the component from a contract card (Phase 1108); it keeps these attributes, adds `data-fuaran-custom-card` and holds the card's label, summary, props and defects as children in place of the text.
3. A registered renderer whose content hash is refused (a strict mismatch, or a hash an enforcing floor cannot verify): `<div class="fuaran-custom-hash-mismatch fuaran-custom-{moduleId}-{componentId}" data-fuaran-custom-hash-mismatch="strict">[fuaran:custom {moduleId}.{componentId} — content-hash mismatch]</div>`, or `— content hash unverifiable under the enforcing floor]` for a hash the floor cannot verify – `customStrictRefusalAttributes` / `customStrictRefusalText`, which names the verdict's reason (Phase 2916). The renderer is not invoked. On the client a node that declares an `OnError` slot renders that slot instead, handed the refusal; the server has no slot to call and always emits this element.

The `{moduleId}-{componentId}` fragment on these inner elements is built through the sanitiser above, as the node's kind class is (Phase 2916), so the inner element and the node wrapper name the component alike; the `data-fuaran-custom-*` attributes and the texts carry the raw ids.

The runtime ships two registration surfaces:

- `Fuaran.UI.Renderer.Runtime.MutableRuntime` – .NET-side (tests, Fable-compiler-not-required hosts). Diagnostic shape for the other substrate members.
- `Fuaran.UI.Renderer.BrowserRuntime` – browser-side (the default for Fable apps). Browser-shaped Call / Notify / Navigate / SetState / InvokeAiTool, plus the Custom registry.

Both expose:

```fsharp
member _.RegisterCustomRenderer
    (moduleId : string, componentId : string, renderFn : Map<string, JVal> -> ReactElement)
    : unit
```

Registration is consumer-side. AI emitting `kind: "custom"` MUST NOT assume any specific renderer is registered – that's a host concern, kept opaque from the typed-tree contract.

### 5.2 Placeholder classes

The pre-12.F inner `<div class="fuaran-custom">` placeholder is gone; it conflicted with the per-instance `fuaran-custom-{moduleId}-{componentId}` class. Phase 12.F replaced it with `<div class="fuaran-custom-placeholder">` holding `fuaran-custom-label` and `fuaran-custom-props` children, and Phase 2897 replaced that on the client with the server's identity-only placeholder in 5.1, so the unregistered placeholder is now `.fuaran-kind-custom-placeholder` on both tiers. The decode-error placeholder a registered contract renders for props it cannot decode carries the same class plus `fuaran-custom-decode-error` and `data-fuaran-custom-decode-error="{key}"`.

- Hosts that register a renderer get their element rendered verbatim and do not inherit the dashed-border placeholder styling, which is scoped to the placeholder classes. The reference stylesheet keeps the rule for both `.fuaran-kind-custom-placeholder` and the older `.fuaran-custom-placeholder`.
- The outer wrapper carries `data-fuaran-node-id` for every Kind including Custom, so `LayoutObserver` / `SnapshotRegistry` (Phase 12.G) cover Custom nodes uniformly.

Select every Custom node by `.fuaran-kind-custom` (registered or not) on the outer wrapper; the unregistered placeholder by `.fuaran-kind-custom-placeholder` and its `data-fuaran-custom-module` / `data-fuaran-custom-component` attributes; a refused hash by `.fuaran-custom-hash-mismatch`. Consumers who styled against `.fuaran-custom`, `.fuaran-custom-placeholder`, `.fuaran-custom-label` or `.fuaran-custom-props`, or matched the `Custom m.c` / `props:` text, should switch to those.

## 6. Anti-patterns

- **Don't override `.fuaran-node` base styling.** It's the universal-marker class; touching it propagates to every Fuaran node and is almost never what you want. Override at the variable layer (`--fuaran-tone-*`) or at the per-kind / per-spec hook instead.
- **Don't re-add node margins inside a layout container; a container owns its children's spacing (Phase 2794, `DECISIONS.md` D35).** The reference sheet zeroes the node margin on the direct child nodes of `.fuaran-layout-stack`, `.fuaran-layout-grid` and `.fuaran-layout-dashboard`, so the container's gap (its token, or the gap a `Flex` / `Grid` layout declares) is the only space between them. A host rule that gives those children a margin back spaces them twice: a declared gap stops being the spacing a reader sees, a grid's rows drift apart from its columns, and a nested box in a bottom-aligned row lifts above the lone controls beside it. Change the spacing through the gap tokens (`--fuaran-space-md` for stacks and grids, `--fuaran-space-lg` for dashboards) or the layout's declared gap instead. The node margin (`--fuaran-space-sm`) is plain-flow spacing only: a node in a card body, a pane, a tab panel or a disclosure keeps it. A host that re-implements the sheet owes the same rule. A host stylesheet that zeroed node margins inside its own containers to work around the pre-2794 double spacing can drop that rule; it is now redundant.
- **Don't redefine the tone variables only at the per-component layer.** `--fuaran-tone-brand-bg` is the single source of truth; binding `--fuaran-callout-brand-bg` separately defeats the contract and means new tone-bearing components (Phase 12.K's `--fuaran-emphasis-loud-border`-style additions) won't pick up your colour.
- **Don't collapse what the author already answered on a narrow screen (Phase 3206).** The reference sheet's `@media (max-width: 768px | 640px)` rules turn a row that does not wrap into a column and reduce a grid or masonry from a count to two, then one column; they leave a wrapping row (`.fuaran-stack-wrap`) a row, never widen a grid or masonry of one (`.fuaran-layout-grid-single`, `.fuaran-layout-masonry-single`), and leave a declared template (`.fuaran-layout-grid-declared`) as written, scrolling inside itself (`overflow-x: auto`) where its tracks are wider than the screen. A host that re-implements the sheet owes the same three exclusions, each inside `:where()` so the rule keeps the specificity of its bare layout class and the 640px rules still win by source order; a host that renders its own markup emits the three classes beside the layout class, in both emission modes, or its grids keep the old collapse. Never key a narrow rule on the inline `grid-template-columns` value: under a strict content policy it is not inline. The table is in `docs/migrations/phase-58-mobile-responsive.md` §5.

- **Don't forget to safelist the dynamic suffixes** (Section 3) in Tailwind JIT configs. The class strings are computed at render-time; the JIT scanner won't see them. Safelist with `safelist: ['fuaran-tab-active', 'fuaran-stepper-step-active', 'fuaran-stack-vertical', 'fuaran-stack-horizontal', 'fuaran-stack-wrap', 'fuaran-layout-grid-declared', 'fuaran-layout-grid-single', 'fuaran-layout-masonry-single', 'fuaran-tabs-horizontal', 'fuaran-tabs-vertical', 'fuaran-split-pane-left', 'fuaran-split-pane-right', { pattern: /^fuaran-spacer-(small|medium|large)$/ }, 'fuaran-skeleton-row', 'fuaran-progress-indeterminate', 'fuaran-sparkline-empty', 'fuaran-button-unwired', 'fuaran-label-value-row-emphasis', { pattern: /^fuaran-heading-(eyebrow|caption|lead)$/ }, { pattern: /^fuaran-(callout|progress|pill|metric|toast)-(default|subdued|brand|success|warning|critical|info)$/ }, { pattern: /^fuaran-badge-(neutral|brand|success|warning|critical|info)$/ }, { pattern: /^fuaran-button-(primary|secondary|tertiary|destructive)$/ }, { pattern: /^fuaran-motion-(none|pulse-during-load|fade-in-on-mount|slide-in-from-below|shake-on-error|rotate-on-refresh|slide-in-from-right|expand-collapse)$/ }]`.
- **Don't add per-component variables like `--fuaran-button-brand-fill`.** The renderer composes tone × component via class names, not per-component variables. A `--fuaran-button-brand-fill` would double the contract surface and break the §4l down-shift portability promise (the Apache 2.0 reference CSS is the canonical class vocabulary; per-component variables would have to be re-invented for every consumer-side fork).
- **Don't ship `fuaran-reference.css` as the sole styling surface and call it done.** Reference CSS is a working default; consumers who already own design tokens (`--color-brand`, shadcn `--primary`, MUI `--mui-palette-primary-main`) bridge per [`docs/THEME-BRIDGE-GUIDE.md`](docs/THEME-BRIDGE-GUIDE.md) and let their existing design system flow through to the `--fuaran-tone-*` surface.
- **Don't drop the `var(--X, fallback)` form** when amending the reference CSS or authoring a host stylesheet that re-implements pieces of it. A consumer that forgets to wire one variable should still see something recognisable for that one node – not a silently-broken empty rule. Phase 12.H rewrote the reference CSS to use fallbacks everywhere precisely because a real consumer's pre-bridge state rendered Fuaran with ~100% styling loss when the variables were unset; fallbacks turn that into "looks like the reference theme" rather than "looks like raw markup".

## See also

- [`HOST-INTEGRATION-CHECKLIST.md`](HOST-INTEGRATION-CHECKLIST.md) – the six host-interface wires (host-integration tier).
- [`docs/THEME-BRIDGE-GUIDE.md`](docs/THEME-BRIDGE-GUIDE.md) – bridging consumer design tokens to Fuaran's variable surface (four worked examples).
- [`src/Fuaran.UI.Renderer/content/fuaran-reference.css`](src/Fuaran.UI.Renderer/content/fuaran-reference.css) – the packaged reference stylesheet (Apache 2.0).
- [`src/Fuaran.UI.Renderer/content/fuaran-bridge.css.template`](src/Fuaran.UI.Renderer/content/fuaran-bridge.css.template) – copy-and-customise alias template.
- [`docs/migrations/12-H-host-styling-contract.md`](docs/migrations/12-H-host-styling-contract.md) – Phase 12.H migration notes (before/after diff + §4l down-shift portability clarification).
- [`CLAUDE.md`](CLAUDE.md) – repo layout + conventions.
- [`docs/DECISIONS.md`](DECISIONS.md) D79 – retiring per-spec visual fields and duplicate variant enums onto `Node.Style`.
