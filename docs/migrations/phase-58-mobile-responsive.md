# Phase 58 migration – mobile / responsive renderer

**Shipped:** 2026-07-11
**Scope:** `Fuaran.UI/Types.fs` (typed `Theme`) + `Fuaran.UI/Defaults.fs` + `Fuaran.UI.Renderer.Core/Theme.fs` (`toCssVariables` / `toJson` / `fromJson`) + `Fuaran.UI.Renderer/content/fuaran-reference.css` + the TypeScript byte-copy (`fuaran-ts/packages/renderer/css/fuaran.css`) + `Fuaran.UI.Tests/ThemeTests.fs`.
**Stability impact:** **Additive `Theme` field (minor bump).** `Theme` gains a required `Breakpoints` record. The only full `Theme` record literals in the tree are `Defaults.theme` and the test's `exoticTheme` (the three sample themes use `{ Defaults.theme with … }` and inherit the field for free) – so no consumer literal breaks in practice, but a consumer that hand-builds a complete `Theme` from scratch must add the `Breakpoints` field. **Responsive CSS defaults change rendered output at narrow widths** (see §4).

## What changes

### 1. `Theme.Breakpoints` (additive record field)

`Fuaran.UI/Types.fs`:

```fsharp
and Breakpoints =
    { Sm: string   // "640px"
      Md: string   // "768px"
      Lg: string } // "1024px"

and Theme =
    { …
      Segmented: Segmented
      Breakpoints: Breakpoints } // NEW
```

Values are CSS dimension strings (same convention as `Spacing` / `Radius`). `Defaults.theme.Breakpoints` is `{ Sm = "640px"; Md = "768px"; Lg = "1024px" }`.

### 2. CSS-variable emission (`Theme.toCssVariables`)

Three new tokens, emitted into the `:root` block the renderer maintains:

```
--fuaran-breakpoint-sm: 640px;
--fuaran-breakpoint-md: 768px;
--fuaran-breakpoint-lg: 1024px;
```

The static-surface variable count therefore moves **146 → 149**. These tokens exist so consumer JS and CSS container queries can read the same thresholds the renderer collapses at.

### 3. JSON round-trip (`Theme.toJson` / `fromJson`)

The flat-JSON wire shape gains a `"breakpoints": { "sm": …, "md": …, "lg": … }` object. Round-trips through `toJson |> fromJson` with structural equality (covered by the exotic-theme test).

### 4. Responsive layout collapse (reference CSS)

New `@media` rules at the **foot** of `fuaran-reference.css` (appended so they win by source order at equal specificity):

- **`≤ 768px` (md):** `.fuaran-layout-grid` → `repeat(2, 1fr)`. *(Narrowed by Phase 3206 — see §5.)*
- **`≤ 640px` (sm):**
  - `.fuaran-stack-horizontal` + `.fuaran-layout-split-panel` → single vertical column. *(Phase 3206: a wrapping row stays a row.)*
  - `.fuaran-layout-grid` → `1fr` (single column). *(Phase 3206: a declared template is left as written.)*
  - `.fuaran-tabs-bar` → horizontal scroller (`overflow-x: auto`, `flex-wrap: nowrap`); tabs no longer clip off-screen.
  - `.fuaran-kind-grid` / `.fuaran-kind-table` (the outer node wrapper) → `overflow-x: auto`; wide tabular data scrolls within its box instead of forcing page scroll.
  - Touch-target floor (WCAG 2.5.5): `.fuaran-button`, `.fuaran-form-input`, `.fuaran-select-control`, `.fuaran-file-upload`, `.fuaran-tab` → `min-height: 44px`.

**Behavioural change to flag:** a tree rendered below 768/640px now collapses its grids/stacks and scrolls its tables where it previously overflowed. Desktop output (> 768px) is byte-identical to pre-58.

### Two caveats worth knowing

1. **`@media` conditions cannot reference a custom property** – `@media (max-width: var(--fuaran-breakpoint-sm))` is invalid CSS. The media-query thresholds therefore repeat the px values *literally*. The typed `Theme.Breakpoints` record (mirrored into the `:root` tokens) is the source of truth those literals are kept in sync with, exactly like the existing `Defaults.theme` ↔ reference-CSS byte-mirror discipline. **Change both together.** A consumer who overrides `Theme.Breakpoints` to non-default values also gets new `--fuaran-breakpoint-*` tokens, but the packaged reference CSS's media queries stay at 640/768 – a consumer wanting different *collapse* points must ship their own media rules (the tokens make that a one-liner).
2. **The grid collapse uses `!important`.** `grid-template-columns` is emitted as an inline style by `Render.fs` (column count rides inline so hosts needn't safelist every N – see [Phase 67](67-grid-template-columns.md)). A media-query rule cannot override an inline style without `!important`, so the two grid-collapse rules carry it. This is the one sanctioned `!important` in the reference stylesheet, scoped to the narrow-viewport media queries.

### 5. Phase 3206 — a narrow screen keeps the layout the author declared

The §4 rules treated every row and every grid alike. Since Phase 3206 a narrow screen only ever REDUCES
columns, and only where the author gave no answer of their own:

| Tree | ≤ 768px | ≤ 640px |
|---|---|---|
| Row, `wrap: true` (`.fuaran-stack-wrap`) | row | **row**, taking the lines it needs (was a column) |
| Row, no wrap | row | column |
| Grid / masonry from a count of 1 | **1** (was 2) | 1 |
| Grid / masonry from a count of 2 | 2 | 1 |
| Grid / masonry from a count above 2 | 2 | 1 |
| Grid with a declared `templateColumns` | **as declared** (was 2) | **as declared** (was 1) |
| Declared template wider than the screen | **scrolls inside itself** (`overflow-x: auto`) | scrolls inside itself |

**The marker.** The rules cannot read a grid's template — it is an inline style, or under a strict content
policy a generated class — so every host states the fact beside the layout class, identically in both emission
modes and on a headed box's body as on an unheaded box: `fuaran-layout-grid-declared` (a `templateColumns` was
declared, even one the emission grammar refused), `fuaran-layout-grid-single` (a count of one) and
`fuaran-layout-masonry-single` (a masonry of one). A count above one adds nothing. The rules are

```css
@media (max-width: 768px) {
  .fuaran-layout-grid:where(:not(.fuaran-layout-grid-declared):not(.fuaran-layout-grid-single)) { grid-template-columns: repeat(2, 1fr) !important; }
  .fuaran-layout-masonry:where(:not(.fuaran-layout-masonry-single)) { column-count: 2 !important; }
  .fuaran-layout-grid.fuaran-layout-grid-declared { overflow-x: auto; }
}
@media (max-width: 640px) {
  .fuaran-stack-horizontal:where(:not(.fuaran-stack-wrap)) { flex-direction: column; }
  .fuaran-layout-grid:where(:not(.fuaran-layout-grid-declared)) { grid-template-columns: 1fr !important; }
  .fuaran-layout-masonry { column-count: 1 !important; }
}
```

Each exclusion sits in `:where()`, so each rule has the specificity of its bare layout class — as in §4 — and the
640px rules win over the 768px ones by source order. (An exclusion written with `:not()` raises the 768px rule's
specificity above the 640px rule's, and a phone keeps two columns; the browser leg
`tests/content-js/narrow-layout.mjs` goes red on exactly that.)

**The fixed-track decision.** A declared `200px 1fr 200px` cannot fit a 390px screen. Keeping the author's tracks
and letting that one grid scroll sideways inside itself keeps every track at its declared width and the page at the
screen's width; collapsing it would discard the declaration, and shrinking fixed tracks is impossible without
reading the value. The cost: a scrolling grid clips what its children draw outside it (a tooltip at its edge) below
768px.

**A host that emits its own markup** adds the three classes; without them the new stylesheet gives that host the
§4 behaviour unchanged. Above 768px nothing changes.

## Feliz-parity expectation (§4l down-shift)

The responsive behaviour is **pure reference-CSS** – no renderer-emission change, no new class hooks on the emitted tree. A consumer who has down-shifted off `Fuaran.UI.Renderer` and re-implemented against the class vocabulary keeps the same class names; they inherit the responsive rules by re-copying `fuaran-reference.css` (or re-implement the six media-query rules above against the identical hooks). The typed-tree wire format is unchanged, so `fuaran-ts` / `fuaran-py` / `fuaran-go` hosts need no codec update – only the shared reference CSS gains the rules (the TS tier's byte-copy is updated in this same change).

## Verification

- `dotnet run --project src/Fuaran.UI.Tests/Fuaran.UI.Tests.fsproj` – the `Theme as API` list (byte-mirror + round-trip + count = 149) is green.
- Catalog `?viewport=mobile` boot mode + the `snapshot/viewport-mobile.spec.mts` Playwright spec assert no horizontal overflow and no clipped touch targets at the `sm` breakpoint across the NodeKind matrix.
