module Fuaran.UI.Renderer.Theme

// ============================================================================
//  Fuaran — semantic theme engine (§4b SemanticStyle, §4c lines 504–542)
//
//  The renderer never emits Tailwind classes or pixel-CSS strings. Authors
//  declare intent (`Tone.Brand` / `Weight.Compact` / `Emphasis.Loud`); the
//  theme function maps that to CSS-variable bindings on the rendered element.
//
//  Why CSS variables (not className tokens)?  AI-emit shape stability: a
//  variable name is a stable contract regardless of which palette / dark-mode
//  / vertical-pack theme is active in the consuming app.  Consumer apps
//  override the variables at the app shell layer; Fuaran emits the same shape
//  every time.  Same goal as a typical app's `--color-sidebar` / `--color-brand`
//  approach — semantic tokens beat hard-coded colour values.
//
//  Session 3a ships the mapping table.  Wiring the CSS variables into an
//  actual stylesheet is consumer-side work (consumer app shells provide
//  the palette); session 3b ships a reference theme stylesheet alongside
//  the demo project.
// ============================================================================

open Fuaran.UI.Types

// ─── Class-vocabulary fingerprint (Phase 433) ──────────────────────────────
//
//  A host serves its stylesheet from `Fuaran.UI.Renderer` and emits its classes
//  from `Fuaran.UI.Renderer.Server`. Nothing coupled those two package versions,
//  so a host pinning one and serving the other's sheet got silent visual
//  breakage — a node rendering unstyled looks like a design choice, not a
//  version skew. The fingerprint below is stamped into the reference stylesheet
//  header and exposed here, so the host can assert the two agree at startup.
//
//  WHAT IT COVERS — the CLASS VOCABULARY, and nothing else. It is the digest of
//  the same enumeration the coverage suite builds (`CssCoverageTests.fs`): the
//  Theme projections run over every DU case, UNION the structural per-spec class
//  literals scanned out of the renderer sources. So it moves when a class enters
//  or leaves the vocabulary, and it is exactly as wide as the coverage proof.
//
//  WHAT IT DOES NOT COVER — the RULES. Re-colouring `.fuaran-callout` or
//  rewriting the token defaults leaves the fingerprint unchanged, deliberately:
//  it answers "does this sheet know the classes this renderer emits", which is
//  the skew that renders a control as a bare browser input. Whole-sheet identity
//  is a different question and already has an answer — the sha256 the tier-copy
//  gate prints (`Build.fsproj -- CssCheck`).
//
//  WHERE THE VALUE COMES FROM — this constant is PINNED, and the coverage suite
//  computes the truth and fails naming the correct value when the vocabulary
//  moves. It cannot be computed here: half the enumeration is read out of the
//  renderer SOURCES, which a shipping library has no access to at runtime (and
//  which Fable could not do at all). So the chain is three links, each machine-
//  checked: the suite pins this constant, `-- CssCheck` pins the stylesheet
//  stamp to this constant, and the byte-copy check carries both to every tier.

/// The marker the reference stylesheet stamps its fingerprint under. Carries the
/// trailing colon so the literal is not itself a class-shaped token — the
/// coverage scan reads this file, and a bare `fuaran-…` literal here would enter
/// the very enumeration this fingerprint digests.
let vocabularyFingerprintMarker = "fuaran-vocabulary-fingerprint:"

/// The class-vocabulary fingerprint this renderer emits against — see the
/// section comment above for what it covers and what it deliberately does not.
///
/// `fv1:` names the digest scheme: SHA-256 over the emitted class names sorted
/// ordinally and joined with `\n`, UTF-8, truncated to the first 16 hex digits.
/// The scheme tag is part of the value so a future widening is a visible
/// mismatch rather than a silent re-interpretation of the same-shaped string.
///
/// PINNED. `Fuaran.UI.Tests` recomputes it from the live vocabulary and fails
/// with the correct value when this is stale; `Build.fsproj -- Css` restamps the
/// stylesheet from it, and `-- CssCheck` fails when the two disagree.
// Phase 207 moved this. The renderer's emission did not change: routing the
// `Heading` and `LabelValueRow` class strings through `Css` replaced a
// `sprintf "fuaran-heading%s"` format string — which the coverage scan cannot
// read a class out of — with a plain `"fuaran-heading" + suffix`, so the scan
// now sees two classes the renderer has always emitted and the reference sheet
// has always styled. The enumeration got MORE accurate; the digest over it
// therefore moved.
// Phase 1098 moved this. `Sparkline` now lowers to a `Drawing` and draws through
// the shared builder, so the renderer no longer emits `fuaran-sparkline-line` —
// one class LEFT the vocabulary. The reference sheet never carried a rule for it
// (it was a declared bare hook: an SVG geometry element whose stroke and fill
// ride presentation attributes), so nothing about the sheet's rules moved; the
// digest is over the class NAMES, and the set is one smaller.
// Phase 1473 moved this. Four classes ENTERED the vocabulary — the container
// pair `fuaran-break-inside-avoid` / `fuaran-break-before-page` and the grid
// pair `fuaran-grid-rows-together` / `fuaran-grid-repeat-header` — and the
// reference sheet gained the `@media print` block that styles them. A host
// pinning the old value would accept a sheet that knows none of the four, and
// its printed output would silently split the blocks the document declared
// whole, which is precisely the unstyled-control skew this fingerprint exists
// to catch.
// Phase 1123 moved this. Four classes ENTERED the vocabulary — the container
// `fuaran-grid-transfer`, the drop state `fuaran-drag-over`, the keyboard
// landing point `fuaran-drag-place` and the live region `fuaran-drag-status` —
// and the reference sheet gained the rules that style them. A host pinning the
// old value would accept a sheet that knows none of the four, and would then
// render an unstyled place control and NO VISIBLE DROP STATE at all: a drag
// whose target the reader cannot see is a guess, which is exactly the
// unstyled-control skew this fingerprint exists to catch.
// Phase 1125 moved this. Two classes ENTERED the vocabulary — the wrapper
// `fuaran-grid-exportable` and the control `fuaran-grid-export` — and the
// reference sheet gained the rules that style them. A host pinning the old
// value would accept a sheet that knows neither, and would then render an
// unstyled, unplaced control with no focus ring: the export affordance is a
// real <button> that must be visibly focusable, so an unstyled one is not
// merely plain but keyboard-invisible, which is exactly the unstyled-control
// skew this fingerprint exists to catch.
// Phase 1121 moved this. Nine classes ENTERED the vocabulary — the token
// control's wrapper `fuaran-tokens`, its chip row `fuaran-tokens-list`, the chip
// itself and its two parts (`fuaran-tokens-chip`, `-chip-label`,
// `-chip-remove`), the entry `fuaran-tokens-input`, the suggestion popup
// `fuaran-tokens-suggestions` with its `-option` / `-option-active` pair, and
// the refusal live region `fuaran-tokens-status` — and the reference sheet
// gained the rules that style them. A host pinning the old value would accept a
// sheet that knows none of them, and would then render the chips as unstyled
// list items with an invisible focus ring on their remove buttons: the remove
// control is the ONLY way a keyboard reader takes a token back, so an unstyled
// one is not merely plain but keyboard-invisible, which is exactly the
// unstyled-control skew this fingerprint exists to catch.
// Phase 1546 moved this, and it is the first move that adds NO class. The
// enumeration this digest runs over is every `fuaran-`-shaped token in a
// renderer string literal, not only the tokens that are class names, and the
// Trusted Types policy name `fuaran-renderer` is one of the former and none of
// the latter. That breadth is deliberate (`CssCoverageTests`'s
// `declaredNonClassTokens` note says why: narrowing it would detect strictly
// less renderer change), so the price of the breadth is a stamp move for a
// token the sheet will never style. Stated plainly so a host reading this line
// is not misled: nothing about the CLASS vocabulary changed between
// fv1:31d200d72663a91a and this value, and a sheet stamped with either styles
// exactly the same set. The token is declared a non-class in that suite, which
// is what keeps the coverage assertion honest about it.
// Phase 1674 moved this, and it is the first move that REMOVES a class without
// removing an element. `Fuaran.UI.Renderer.Server` emitted
// `fuaran-file-upload-control` on a FileUpload's `<input type="file">` where
// `Fuaran.UI.Renderer` emitted `fuaran-file-upload-input` on the same element;
// the server now emits the client's name and the other LEFT the vocabulary. Both
// were declared bare hooks -- the reference sheet holds no opinion on native
// file-input chrome -- so no RULE moved and the sheet renders identically either
// way. That is also why it survived: `CssCheck` compares stylesheet BYTES while
// the coverage scan sees NAMES, so a name that is in the vocabulary and unstyled
// is invisible from either instrument. What a host pinning the old value would
// get is not an unstyled control but a DOM-query trap: a selector or a
// static-vs-client DOM comparison keyed on `-control` matches one host's output
// and not the other's, and the two renders are supposed to be the same page.
// Phase 1701 moved this. ONE class ENTERED the vocabulary --
// `fuaran-grid-row-interactive`, emitted on a data-bound grid row exactly where
// the grid declares a row action -- and the reference sheet's pointer
// declaration MOVED onto it, out of the `.fuaran-grid-row:hover,
// .fuaran-table-row:hover` rule that had claimed it for every row. So unlike
// most moves here this one changes what a styled host renders: a row with no
// declared action loses a pointer cursor it should never have had, and a row
// with one keeps it. A host pinning the old value would accept a sheet that
// knows nothing of the class, and would then give every row the pointer again
// or none of them the pointer at all, depending on which side of the change its
// sheet came from -- which is exactly the unstyled-control skew this fingerprint
// exists to catch, in its sharpest form yet, because both outcomes look like a
// working page.
// Phase 1812 — `fuaran-unknown-placeholder` joins the vocabulary: the §15.3
// labelled degrade a behind reader renders when no `fallback` was authored.
// A sheet pinned to the old value would render that placeholder as a bare text
// run, which is exactly the unstyled-diagnostic class the placeholder rule
// exists to prevent.
// Phase 2290 (the visualisation family) moved this, and only by REMOVING:
// `fuaran-map-placeholder` (the client's map text div) left the vocabulary when
// the Map became one plan whose placeholder is the map's own element on both
// tiers. No class entered and no rule moved: the reference sheet still styles
// the old name, so a sheet stamped with either value renders the same page.
// Phase 2290 (the input family) moved it again, again only by removing:
// `fuaran-form-field-label` (the server's field-label span) left with the
// served field wrapper the driver ruled away; a field's label is
// `fuaran-form-label` on both tiers. The sheet still styles the old name.
// Phase 2749 moved it: the `fuaran-derivation-*` affordance entered.
// Phase 2751 moved it: the refresh marks entered — the host `fuaran-refresh-host`,
// its live region `fuaran-refresh-status`, the moved value `fuaran-refresh-moved`
// and the marked cell `fuaran-refresh-changed` — with the reference rules that
// outline them, fade them once and stop the fade under reduced motion.
// Phase 2776 moved it: a chart's data table entered, ON by default — the host
// `fuaran-chart-table-host`, the disclosure `fuaran-chart-table`, its toggle
// `fuaran-chart-table-toggle`, the table `fuaran-chart-table-grid` and the
// row-limit line `fuaran-chart-table-limit` — with the reference rules that lay
// them out and ring the toggle's focus.
// Phase 3076 — interactive drawing surface hooks (`fuaran-drawing-interactive`,
// `fuaran-drawing-surface`, `fuaran-drawing-surface--dragging`).
// Phase 3077 — interactive drawing handle overlay hooks (`fuaran-drawing-handles-overlay`,
// `fuaran-drawing-handles`, `fuaran-drawing-handle`, `fuaran-drawing-handle--dragging`,
// `fuaran-drawing-handle-hit`, `fuaran-drawing-handle-dot`). Phase 3129 adds the target
// and the grip of a handle on a scale (`fuaran-drawing-handle-touch`,
// `fuaran-drawing-handle-grip`, `fuaran-drawing-handle-ridge`).
// Phase 3158 — Appearance (`fuaran-appearance-{plain|subtle|outline|solid}`)
// and SurfaceRole (`fuaran-surface-{canvas|region|sunken|chrome|overlay}`).
// Phase 3206 — the narrow-screen facts (`fuaran-layout-grid-declared`,
// `fuaran-layout-grid-single`, `fuaran-layout-masonry-single`).
// Phase 2777 moved it: a chart drawn in both layouts entered — the container
// `fuaran-chart-layouts` and the two drawings `fuaran-chart-layout-wide` and
// `fuaran-chart-layout-compact` — with the container query that shows one.
// Phase 3128 moved it: the layer a drawn chart is explored by entered, once the page is
// live (`fuaran-chart-explore`, `-explore-layer`, `-plot`, `-rule`, `-dots`, `-dot`,
// `-selection`, `-card…`, `-live`, `-legend-button`, `-bar`, `-status`, `-tool` and
// `-navigator…`).
//
// Moved at Phase 3130 for the edge of the mark being read (`fuaran-chart-mark`).
// Moved at Phase 3364 (D108) for `.fuaran-filter-disabled` and `.fuaran-field-disabled`.
// Moved at Phase 3358 (D109) for `.fuaran-grid-loading` and `.fuaran-chart-loading`.
// Moved at Phase 3340 (D117) for `.fuaran-grid-cell-tree-lead`, `.fuaran-grid-tree-toggle`, and `.fuaran-grid-tree-spacer`.
// Moved at Phase 3341 (D118) for `.fuaran-button-split*` and `.fuaran-button-menu*`.
// Moved at Phase 3342 (D119) for `.fuaran-split-interactive`, `.fuaran-split-collapsed`, `.fuaran-split-pane-collapsed`, `.fuaran-split-divider`, and `.fuaran-split-collapse-toggle`.
let vocabularyFingerprint = "fv1:027823b46e89aa44"

/// A float as JavaScript's `String(x)` spells it (ECMA-262 Number::toString), on both pipelines:
/// the shortest round-trip digits, positional from 1e-6 up to (not including) 1e21 and exponential
/// outside that (`1e-7`, `1.5e+300`), `-0` as `0`, and `NaN` / `Infinity` / `-Infinity`. The theme's
/// CSS and JSON numbers are written with it, and so is `Formatting`'s `CellFormat` text (Phase 1941).
/// Under Fable it is the JavaScript itself; on .NET it is read off the invariant `"R"` digits,
/// since every BCL spelling switches to exponent form far below 1e21 (`1E-05`, `1E+15`) and keeps
/// the sign of a negative zero (Phase 2683).
#if FABLE_COMPILER
[<Fable.Core.Emit("String($0)")>]
let internal jsNumberText (value: float) : string = Fable.Core.Util.jsNative
#else
let internal jsNumberText (value: float) : string =
    if System.Double.IsNaN value then
        "NaN"
    elif System.Double.IsPositiveInfinity value then
        "Infinity"
    elif System.Double.IsNegativeInfinity value then
        "-Infinity"
    elif value = 0.0 then
        "0"
    else
        // The shortest round-trip digits and their decimal exponent, read off
        // the invariant `"R"` spelling (`1234567.5`, `1E+21`, `1.234E-06`).
        let r = value.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
        let negative = r.StartsWith "-"
        let body = if negative then r.Substring 1 else r

        let mantissa, exponent =
            match body.IndexOf 'E' with
            | -1 -> body, 0
            | i ->
                body.Substring(0, i),
                System.Int32.Parse(body.Substring(i + 1), System.Globalization.CultureInfo.InvariantCulture)

        let intPart, fracPart =
            match mantissa.IndexOf '.' with
            | -1 -> mantissa, ""
            | i -> mantissa.Substring(0, i), mantissa.Substring(i + 1)

        let all = intPart + fracPart
        let leadingZeros = all.Length - all.TrimStart('0').Length
        let digits = all.TrimStart('0').TrimEnd('0')
        // ECMA-262 Number::toString: the value is 0.<digits> × 10^n.
        let k = digits.Length
        let n = intPart.Length + exponent - leadingZeros

        let text =
            if k <= n && n <= 21 then
                digits + System.String('0', n - k)
            elif 0 < n && n <= 21 then
                digits.Substring(0, n) + "." + digits.Substring n
            elif -6 < n && n <= 0 then
                "0." + System.String('0', -n) + digits
            else
                let e = n - 1

                let lead =
                    if k = 1 then
                        digits
                    else
                        digits.Substring(0, 1) + "." + digits.Substring 1

                lead + "e" + (if e < 0 then "-" else "+") + string (abs e)

        if negative then "-" + text else text
#endif

/// Sanitise an author-supplied (or AI-emitted) string for safe use as a
/// CSS class-name fragment.  `NodeKind.Custom` carries `moduleId` and
/// `componentId` as unconstrained strings; spaces, quotes, or other
/// non-identifier characters would split a single fragment into multiple
/// classes when interpolated into `className`.  Replace anything outside
/// `[a-zA-Z0-9_-]` with `-`.  Fable-compatible — `System.Text.RegularExpressions`
/// is supported on both pipelines.
///
/// Internal, and the one copy: `RenderParity`'s `Custom` plans build their
/// per-component class with it too (Phase 2916).
let internal sanitiseClassFragment (raw: string) : string =
    System.Text.RegularExpressions.Regex.Replace(raw, "[^a-zA-Z0-9_-]", "-")

/// Map a `ToneVariant` to its CSS-variable name root.  Consumers wire
/// `--fuaran-tone-brand-bg` / `--fuaran-tone-brand-fg` / etc. in their stylesheet.
let toneVar (tone: ToneVariant) : string =
    match tone with
    | ToneVariant.Default -> "default"
    | ToneVariant.Subdued -> "subdued"
    | ToneVariant.Brand -> "brand"
    | ToneVariant.Success -> "success"
    | ToneVariant.Warning -> "warning"
    | ToneVariant.Critical -> "critical"
    | ToneVariant.Info -> "info"

/// Phase 821 — map an `IconSize` to the `fuaran-icon--<size>` modifier-class
/// fragment for the standalone `Icon` display kind. Shared by both renderers
/// so the emitted class strings cannot drift.
let iconSizeClass (size: IconSize) : string =
    match size with
    | IconSize.Small -> "small"
    | IconSize.Medium -> "medium"
    | IconSize.Large -> "large"

/// Phase 867 — the `Metric` trend element's SENTIMENT, as the class-modifier
/// fragment (which is also the accessible label) paired with its visible glyph.
///
/// Until this shipped, `.fuaran-metric-trend` carried exactly one class and the
/// reference stylesheet painted it `--fuaran-tone-success-fg` unconditionally,
/// so EVERY trend rendered as an improvement — in both directions, on every
/// host. A stylesheet that asserts success about a number it has not looked at
/// is a defect, not a design.
///
/// Sentiment is `sign(trend) × polarity`, where `HigherIsBetter` is `+1` and
/// `LowerIsBetter` is `−1`: a positive product is an improvement, a negative
/// product a regression, a zero trend neither. So a falling wait time reads as
/// an improvement under `LowerIsBetter` and as a regression without it, and the
/// numeric text — its sign included — is identical in both. Polarity changes how
/// the number READS, never what it SAYS.
///
/// `tone` is untouched — it colours the TILE and says how the reading STANDS;
/// this says which way the quantity MOVED. A host derives neither from the
/// other, and in particular NOTHING here writes back to `tone`: a renderer that
/// inferred "improving ⇒ tile is Success" would re-create in the render the
/// exact conflation the wire slot exists to remove, and would override an
/// emitter's deliberate `Critical` on a metric improving from a bad place.
///
/// The glyphs are U+25B2 BLACK UP-POINTING TRIANGLE, U+25BC BLACK DOWN-POINTING
/// TRIANGLE and U+2192 RIGHTWARDS ARROW — named here so a mojibake in this file
/// is a diff a reviewer can catch rather than a rendered byte nobody pinned.
/// They carry the sentiment on a NON-COLOUR channel (WCAG 1.4.1 — colour alone
/// fails), and the renderers hang the fragment on the glyph as an `aria-label`
/// so assistive technology hears the sentiment without the numeric text being
/// replaced by it. The glyph tracks SENTIMENT, not the number's direction: under
/// an inverted polarity the triangle deliberately disagrees with the sign, and
/// that disagreement is the visible evidence the declaration was honoured.
///
/// Shared by both renderers so the emitted class strings cannot drift.
let trendSentiment (polarity: TrendPolarity) (trend: float) : string * string =
    let direction =
        match polarity with
        | TrendPolarity.HigherIsBetter -> 1.0
        | TrendPolarity.LowerIsBetter -> -1.0

    let sentiment = trend * direction

    if sentiment > 0.0 then "improving", "▲"
    elif sentiment < 0.0 then "regressing", "▼"
    else "unchanged", "→"

/// Map a `StyleWeight` to its CSS-variable name root.  Affects padding,
/// font scale, density — not colour.
let weightVar (weight: StyleWeight) : string =
    match weight with
    | StyleWeight.Compact -> "compact"
    | StyleWeight.Standard -> "standard"
    | StyleWeight.Spacious -> "spacious"

/// Map an `Emphasis` to its CSS-variable name root.  Affects visual
/// prominence — borders, shadows, font weight — not colour or scale.
let emphasisVar (emphasis: Emphasis) : string =
    match emphasis with
    | Emphasis.Quiet -> "quiet"
    | Emphasis.Normal -> "normal"
    | Emphasis.Loud -> "loud"

/// Map a `Motion` token to its `fuaran-motion-{suffix}` class
/// suffix. Parallel to `toneVar`; the renderer composes
/// `fuaran-motion-{suffix}` and emits it on the outer wrapper when
/// `Node.Motion` is `Some token`. The reference CSS ships keyframes for
/// `pulse-during-load` / `fade-in-on-mount` / `shake-on-error` /
/// `slide-in-from-right`; the remaining four (`slide-in-from-below` /
/// `rotate-on-refresh` / `expand-collapse` / `none`) are no-op class
/// hooks the consumer can override.
///
/// Phase 1122 — `cross-fade` / `slide-between` are the TRANSITION pair, and
/// they behave differently from the eight above in one way worth knowing here:
/// the other tokens style the node they sit on, where these two style what
/// happens when a `Switch` REPLACES the child standing in its stage. The
/// reference sheet therefore keys them on the stage wrapper's child, not on the
/// wrapper itself.
let motionVar (motion: Motion) : string =
    match motion with
    | Motion.None -> "none"
    | Motion.PulseDuringLoad -> "pulse-during-load"
    | Motion.FadeInOnMount -> "fade-in-on-mount"
    | Motion.SlideInFromBelow -> "slide-in-from-below"
    | Motion.ShakeOnError -> "shake-on-error"
    | Motion.RotateOnRefresh -> "rotate-on-refresh"
    | Motion.SlideInFromRight -> "slide-in-from-right"
    | Motion.ExpandCollapse -> "expand-collapse"
    | Motion.CrossFade -> "cross-fade"
    | Motion.SlideBetween -> "slide-between"

/// Map a `StyleRole` to its `fuaran-role-{suffix}` class suffix (Phase 147).
/// `StyleRole.None` returns `None` — the default emits no fragment, so an
/// existing tree renders byte-identically.  The host CSS owns the pixels
/// (class-name-only, no inline style).
let styleRoleVar (role: StyleRole) : string option =
    match role with
    | StyleRole.None -> None
    | StyleRole.Eyebrow -> Some "eyebrow"
    | StyleRole.Data -> Some "data"
    | StyleRole.Lede -> Some "lede"
    | StyleRole.Caption -> Some "caption"

/// Map a `FontVoice` to its `fuaran-voice-{suffix}` class suffix (Phase 147).
/// `FontVoice.Default` returns `None` (no fragment, byte-identical default).
let fontVoiceVar (voice: FontVoice) : string option =
    match voice with
    | FontVoice.Default -> None
    | FontVoice.Display -> Some "display"
    | FontVoice.Structural -> Some "structural"

/// Map an `Appearance` to its `fuaran-appearance-{suffix}` class suffix (Phase
/// 3158). `Appearance.Auto` returns `None` (no fragment, byte-identical
/// default).
let appearanceVar (appearance: Appearance) : string option =
    match appearance with
    | Appearance.Auto -> None
    | Appearance.Plain -> Some "plain"
    | Appearance.Subtle -> Some "subtle"
    | Appearance.Outline -> Some "outline"
    | Appearance.Solid -> Some "solid"

/// Map a `SurfaceRole` to its `fuaran-surface-{suffix}` class suffix (Phase
/// 3158). `SurfaceRole.Auto` returns `None` (no fragment, byte-identical
/// default).
let surfaceRoleVar (surface: SurfaceRole) : string option =
    match surface with
    | SurfaceRole.Auto -> None
    | SurfaceRole.Canvas -> Some "canvas"
    | SurfaceRole.Region -> Some "region"
    | SurfaceRole.Sunken -> Some "sunken"
    | SurfaceRole.Chrome -> Some "chrome"
    | SurfaceRole.Overlay -> Some "overlay"

/// Map a `TextDirection` to its `fuaran-dir-{suffix}` class suffix (Phase
/// 1472). `TextDirection.Auto` returns `None` (no fragment, byte-identical
/// default).
///
/// The class is what carries the ISOLATION. `dir` alone states a direction;
/// the reference stylesheet's `.fuaran-dir-ltr, .fuaran-dir-rtl {
/// unicode-bidi: isolate }` is what stops the surrounding bidirectional
/// context reordering the run. Stating it in the stylesheet rather than
/// leaning on the user agent's own `[dir]` rule is deliberate: the isolation
/// is the whole point of the slot, and it must not depend on which UA
/// stylesheet a host happens to ship.
let textDirectionVar (direction: TextDirection) : string option =
    match direction with
    | TextDirection.Auto -> None
    | TextDirection.Ltr -> Some "ltr"
    | TextDirection.Rtl -> Some "rtl"

/// The print-break class SUFFIX for a container's two Phase 1473 declarations
/// — `""` when neither is declared, so every element a pre-1473 document
/// produced carries a byte-identical class string.
///
/// One helper, called from BOTH renderers and from every container arm, rather
/// than a class fragment assembled per arm: the six `Box` arms and the grid
/// arms would otherwise be six independent chances to spell it differently, and
/// the classes are what the reference stylesheet's `@media print` block hooks
/// against. The names say what they DO in CSS terms rather than what the field
/// is called, because the stylesheet is the contract a non-reference host
/// reimplements.
///
/// Nothing here names the medium. The classes are inert outside a paged
/// context — the whole `@media print` block is — so a screen rendering is
/// unchanged by construction and not merely by intention.
let printBreakClasses (keepTogether: bool) (breakBefore: bool) : string =
    match keepTogether, breakBefore with
    | false, false -> ""
    | true, false -> " fuaran-break-inside-avoid"
    | false, true -> " fuaran-break-before-page"
    | true, true -> " fuaran-break-inside-avoid fuaran-break-before-page"

/// The grid's own two Phase 1473 declarations, on the same rule as
/// `printBreakClasses` above and separate from it because they name DIFFERENT
/// boundaries: these hook rules at the row and the header row group, which live
/// INSIDE the element the class sits on, where the container pair applies to
/// the element itself. Collapsing the two into one helper would put four
/// mutually-unrelated flags behind one name.
let gridPrintBreakClasses (keepRowsTogether: bool) (repeatHeader: bool) : string =
    (if keepRowsTogether then
         " fuaran-grid-rows-together"
     else
         "")
    + (if repeatHeader then " fuaran-grid-repeat-header" else "")

/// Phase 1701 — the row-action affordance marker on a data-bound grid row.
///
/// The reference stylesheet's pointer rule keys on THIS class rather than on
/// `.fuaran-grid-row:hover` / `.fuaran-table-row:hover`, so a pointer promises
/// interactivity exactly where the document declared a row action and nowhere
/// else. A grid that declares none keeps the hover background and the ordinary
/// arrow, which is what its rows are: content.
///
/// Emitted on the BOUND leg only, and that is a property of the format rather
/// than of this renderer. A `staticRows` grid honours no row action in any tier
/// — a static row is a `TextSource` list, not a `Row` the declared closure could
/// be applied to — so its rows carry no marker whatever the grid declares; and a
/// host that renders the bound leg as a hydration placeholder emits no row, and
/// so no marker.
///
/// The leading space matches `gridPrintBreakClasses` above: the caller appends
/// the fragment to a base class string.
let gridRowInteractiveClass (hasRowAction: bool) : string =
    if hasRowAction then " fuaran-grid-row-interactive" else ""

/// Compose a `SemanticStyle` into the BEM-style className the renderer
/// attaches to every Fuaran-rendered element.  Stable shape regardless of
/// component kind; downstream CSS hooks against `.fuaran-tone-brand` etc.
/// The Phase 147 `role`/`voice` and Phase 1472 `direction` fragments are
/// appended only when non-default, so a tree authored before those fields
/// existed yields the identical class string.
let className (style: SemanticStyle) : string =
    // Per-node hot path: string concat, not `sprintf` (which re-parses the format
    // string at runtime on every node every render under Fable). The default-style
    // case — no Role, no Voice, no Direction, the overwhelming majority — returns the base class
    // directly, skipping the option-list / `List.choose` / `String.concat`. This is
    // a perf primitive: do NOT "simplify" it back to `sprintf` or a fragment list.
    let baseClass =
        "fuaran-node fuaran-tone-"
        + toneVar style.Tone
        + " fuaran-weight-"
        + weightVar style.Weight
        + " fuaran-emphasis-"
        + emphasisVar style.Emphasis

    match
        styleRoleVar style.Role,
        fontVoiceVar style.Voice,
        appearanceVar style.Appearance,
        surfaceRoleVar style.Surface,
        textDirectionVar style.Direction
    with
    | None, None, None, None, None -> baseClass
    | role, voice, appearance, surface, direction ->
        let sb = System.Text.StringBuilder(baseClass)

        match role with
        | Some r -> sb.Append(" fuaran-role-").Append(r) |> ignore
        | None -> ()

        match voice with
        | Some v -> sb.Append(" fuaran-voice-").Append(v) |> ignore
        | None -> ()

        match appearance with
        | Some a -> sb.Append(" fuaran-appearance-").Append(a) |> ignore
        | None -> ()

        match surface with
        | Some s -> sb.Append(" fuaran-surface-").Append(s) |> ignore
        | None -> ()

        // Phase 1472 — appended LAST, after the style fragments, so every class
        // string a pre-3158 document produced is byte-identical.
        match direction with
        | Some d -> sb.Append(" fuaran-dir-").Append(d) |> ignore
        | None -> ()

        sb.ToString()

/// Per-`NodeKind` class fragment so CSS can hook against the kind (e.g.
/// `.fuaran-kind-metric { display: grid; ... }`).  The kind tag matches the
/// §4d JSON wire format's `"kind"` string for end-to-end consistency.
let kindClass (kind: NodeKind<'Msg>) : string =
    match kind with
    // Phase 390 / Phase 3159 (D78) — Box's kind class derives strictly from `Layout`
    // (role is orthogonal via `.fuaran-box-*` and `SurfaceRole`/`Appearance`).
    | NodeKind.Box(spec) ->
        match spec.Layout with
        | BoxLayout.Grid _ -> "fuaran-kind-grid-layout"
        | BoxLayout.Masonry _ -> "fuaran-kind-masonry"
        | BoxLayout.Auto -> "fuaran-kind-dashboard"
        | BoxLayout.Flex _ -> "fuaran-kind-stack"
    | NodeKind.SplitPanel(_) -> "fuaran-kind-split-panel"
    | NodeKind.Tabs(_) -> "fuaran-kind-tabs"
    | NodeKind.Stepper(_) -> "fuaran-kind-stepper"
    | NodeKind.SummaryList(_) -> "fuaran-kind-summary-list"
    | NodeKind.Disclosure(_) -> "fuaran-kind-disclosure"
    | NodeKind.Modal(_) -> "fuaran-kind-modal"
    | NodeKind.ScrollArea(_) -> "fuaran-kind-scroll-area"
    | NodeKind.Heading(_) -> "fuaran-kind-heading"
    | NodeKind.LabelValueRow(_) -> "fuaran-kind-label-value-row"
    | NodeKind.Fact(_) -> "fuaran-kind-fact"
    | NodeKind.Link(_) -> "fuaran-kind-link"
    | NodeKind.Markdown(_) -> "fuaran-kind-markdown"
    | NodeKind.Text(_) -> "fuaran-kind-text"
    | NodeKind.Metric(_) -> "fuaran-kind-metric"
    | NodeKind.Badge(_) -> "fuaran-kind-badge"
    | NodeKind.Sparkline(_) -> "fuaran-kind-sparkline"
    | NodeKind.Callout(_) -> "fuaran-kind-callout"
    | NodeKind.Progress(_) -> "fuaran-kind-progress"
    | NodeKind.Skeleton(_) -> "fuaran-kind-skeleton"
    | NodeKind.Icon(_) -> "fuaran-kind-icon"
    | NodeKind.Image(_) -> "fuaran-kind-image"
    | NodeKind.Media(_) -> "fuaran-kind-media"
    | NodeKind.Embed(_) -> "fuaran-kind-embed"
    | NodeKind.Tree(_) -> "fuaran-kind-tree"
    | NodeKind.List(_) -> "fuaran-kind-list"
    | NodeKind.Toast(_) -> "fuaran-kind-toast"
    | NodeKind.CodeBlock(_) -> "fuaran-kind-code-block"
    | NodeKind.Math(_) -> "fuaran-kind-math"
    | NodeKind.Drawing(_) -> "fuaran-kind-drawing"
    | NodeKind.Divider(_) -> "fuaran-kind-divider"
    | NodeKind.ErrorBoundary _ ->
        // Bare class hook for the boundary's
        // outer wrapper. The catch-and-fallback decision happens at
        // render time, not in CSS; this hook is here so consumers who
        // want to visually mark "this section may degrade" sections in
        // dev have a target.
        "fuaran-kind-error-boundary"
    | NodeKind.Switch _ ->
        // State-bound conditional child (Phase 392). A control-flow primitive
        // that emits only the matched case's wrapper — the hook is a dev marker
        // (no reference-CSS rule of its own, same posture as error-boundary).
        "fuaran-kind-switch"
    | NodeKind.Form(_) -> "fuaran-kind-form"
    | NodeKind.Filters(_) -> "fuaran-kind-filters"
    | NodeKind.Button(_) -> "fuaran-kind-button"
    | NodeKind.Toggle(_) -> "fuaran-kind-toggle"
    | NodeKind.FileUpload(_) -> "fuaran-kind-file-upload"
    | NodeKind.Select(_) -> "fuaran-kind-select"
    | NodeKind.DataGrid(_) -> "fuaran-kind-grid"
    | NodeKind.Chart(_) -> "fuaran-kind-chart"
    | NodeKind.Map(_) -> "fuaran-kind-map"
    | NodeKind.Custom(spec) ->
        Css.kindCustom (sanitiseClassFragment spec.ModuleId) (sanitiseClassFragment spec.ComponentId)
    | NodeKind.FragmentDecl _ ->
        // The decl itself renders nothing visible
        // (the body is the *template*); the class hook lets consumers
        // mark "fragment template here" in dev tools without affecting
        // layout. Renderer treats this kind as zero-paint.
        "fuaran-kind-fragment-decl"
    | NodeKind.FragmentRef _ ->
        // The ref's outer wrapper carries a marker class so
        // consumer-side selectors / dev tooling can pick out "this is
        // an expanded fragment" sites without having to traverse the
        // expanded body's structural classes.
        "fuaran-kind-fragment-ref"
    | NodeKind.Mount _ ->
        // Isolation/embedding boundary (§4o). The mount's outer wrapper
        // carries a marker class so consumer-side selectors / dev tooling can
        // pick out guest-boundary sites; the guest's own rendered subtree
        // carries its own scoped classes inside the boundary.
        "fuaran-kind-mount"

/// The chip-kind suffix `Css.filter` takes, for one filter's control kind
/// (Phase 1648).
///
/// This table lived in the SERVER renderer only, and the client emitted a bare
/// `fuaran-filter` with no suffix at all — so a stylesheet or a host selector
/// written against `.fuaran-filter-range` styled the static render and not the
/// hydrated one, silently, and the whole family of them. It moves here for this
/// file's own stated reason: two renderers spelling one vocabulary inline is
/// how a vocabulary drifts, and one shared builder cannot.
///
/// The mapping is the server's, unchanged, comments and all — this is a move,
/// not a redesign, and the four legacy chip families it keeps
/// (`text` / `range` / `toggle` / `choice`) are what the 0.2.0
/// filters-unification preserved.
let filterKindClass (kind: FormFieldKind<'Msg>) : string =
    match kind with
    | FormFieldKind.Text _
    | FormFieldKind.TextArea _ -> "text"
    | FormFieldKind.Range _ -> "range"
    | FormFieldKind.Toggle _ -> "toggle"
    | FormFieldKind.Choice _ -> "choice"
    | FormFieldKind.SegmentedChoice _ -> "segmented"
    // Phase 1113 — a typeahead chip is a choice chip you can search; it takes
    // its own class so the stylesheet can size the popup.
    | FormFieldKind.Combobox _ -> "combobox"
    | FormFieldKind.Number _
    | FormFieldKind.RangedNumber _ -> "number"
    | FormFieldKind.Checkbox _ -> "checkbox"
    | FormFieldKind.DateTime _ -> "date"
    // Phase 725 — a date range is a range chip whose ends are dates; it reuses
    // the existing `range` chip class rather than minting one.
    | FormFieldKind.DateTimeRange _ -> "range"
    // Phase 1130 — each takes its own chip class: a star row and a colour
    // swatch size nothing like the text chip they would otherwise inherit.
    | FormFieldKind.Rating _ -> "rating"
    | FormFieldKind.Color _ -> "color"
    // Phase 1121 — a token chip is a row of chips beside an entry box; it sizes
    // like nothing else in this table and takes its own class.
    | FormFieldKind.Tokens _ -> "tokens"
    // Phase 2755 — a curve chip carries a drawing and a table; it takes its own
    // class.
    | FormFieldKind.Curve _ -> "curve"
    // Phase 3180 (D81) — slider takes its own class.
    | FormFieldKind.Slider _ -> "slider"

/// Compose the full className for a node: kind class + semantic style.
let nodeClassName (kind: NodeKind<'Msg>) (style: SemanticStyle) : string =
    // Per-node hot path — string concat, not `sprintf`. Do not "simplify".
    kindClass kind + " " + className style

// ─── Theme — typed CSS-variable bundle ─────────────────────────────────────
//
// `Theme.toCss` projects a `Theme` record to a `:root { --fuaran-...: ...; ... }`
// block. The renderer attaches the emitted block to a `<style>` element it
// maintains so apps can swap Themes by re-rendering with a different value.
//
// `Theme.toJson` / `Theme.fromJson` use a hand-rolled emitter + parser
// (Fable.SimpleJson's emitter is Fable-only — it imports JS' native
// `JSON.stringify` via JsInterop — and its parser fails on .NET via the
// same JsInterop path on its `$Parser` initialiser). The Theme JSON
// shape is small + well-known (strings, numbers, objects only — no
// arrays / bools / nulls), so a 60-line parser handles it on both
// pipelines without introducing a Fable-only dependency.
//
// `Defaults.theme` is the byte-for-byte mirror of the
// `fuaran-reference.css` `:root` block — the regression test in
// `ThemeTests.fs` reads the reference CSS at runtime and asserts every
// `--fuaran-X: value;` line emitted by `Theme.toCss Defaults.theme` appears
// in the reference's `:root` block, and vice versa.

/// Project a `ColorVar` to its CSS value string.
let colorVarToCss (color: ColorVar) : string =
    match color with
    // Phase 3029 — the typed colour case is held to the closed colour grammar
    // (`EmissionGrammar.isColourValue`: a hex, an ident, or a named colour
    // function), so a value that is not a colour emits empty exactly as a
    // refused `CssRaw` does. A theme that needs any other CSS value states it
    // through `CssRaw`, the declared hatch below.
    | ColorVar.Hex value ->
        if Fuaran.UI.EmissionGrammar.isColourValue value then
            value
        else
            Fuaran.UI.EmissionGrammar.cssRefusalValue
    | ColorVar.OKLCH(l, c, h, alpha) ->
        let lStr = jsNumberText l
        let cStr = jsNumberText c
        let hStr = jsNumberText h
        let aStr = jsNumberText alpha
        sprintf "oklch(%s %s %s / %s)" lStr cStr hStr aStr
    // Phase 1523 — `CssRaw` is the theme's declared escape hatch to an arbitrary
    // CSS value, and its output lands in a `:root { --fuaran-x: <value>; }`
    // block inside a `<style>` element. A `}` there CLOSES the rule and every
    // following declaration becomes a new one at document scope; a `;` ends the
    // declaration with the same effect one property earlier; and a `url(…)`
    // fetches on render. The hatch stays a hatch — `var(…)`, `clamp(…)`,
    // `color-mix(…)` and every future colour function pass, because the rule is
    // a character-and-two-functions denylist, not a colour grammar — but it can
    // no longer leave its own declaration. A refused value emits empty, and
    // `toCss` omits an empty declaration, so the variable falls back to the
    // reference stylesheet's own `:root` value.
    | ColorVar.CssRaw raw -> Sanitize.sanitizeCssValue raw

/// The 7 ToneVariant cases in stable order matching the
/// reference CSS layout (`HOST-STYLING-CHECKLIST.md` §1.1).
let private toneStopsInOrder (tones: Tones) : (string * ToneStops) list =
    [ "default", tones.Default
      "subdued", tones.Subdued
      "brand", tones.Brand
      "success", tones.Success
      "warning", tones.Warning
      "critical", tones.Critical
      "info", tones.Info ]

/// The 7 tones' interaction state stops in stable order (`7 × 10 = 70` vars).
let private toneStateStopsInOrder (states: ToneStates) : (string * ToneStateStops) list =
    [ "default", states.Default
      "subdued", states.Subdued
      "brand", states.Brand
      "success", states.Success
      "warning", states.Warning
      "critical", states.Critical
      "info", states.Info ]

/// Phase 2482 — the chart token group's CSS variables:
/// `--fuaran-chart-series-{1..N}` in assignment order, then
/// `--fuaran-chart-{positive,negative,neutral}`. Declared in `:root` as
/// a read-only projection so host pages can match chart colours in HTML chrome.
let chartCssVariables (charts: ChartTokens) : (string * string) list =
    [ for i, color in List.indexed charts.Series do
          sprintf "--fuaran-chart-series-%d" (i + 1), colorVarToCss color
      "--fuaran-chart-positive", colorVarToCss charts.Positive
      "--fuaran-chart-negative", colorVarToCss charts.Negative
      "--fuaran-chart-neutral", colorVarToCss charts.Neutral ]

/// Phase 3029 — the floor every theme token meets on its way into the
/// `<style>` element: `EmissionGrammar.isSafeStylesheetValue`, the
/// raw-`<style>`-content rule (no `;` `{` `}` `\`, no C0, no `url(` or
/// `expression(`, no `<` or `>`) plus a refused `/*`, which an unclosed comment
/// needs because it swallows every following declaration and the closing
/// brace. The theme-manifest bridge reads the same function (Phase 3091). A
/// refused token emits empty, which `toCss` omits.
let private themeToken (value: string) : string =
    if Fuaran.UI.EmissionGrammar.isSafeStylesheetValue value then
        value
    else
        Fuaran.UI.EmissionGrammar.cssRefusalValue

/// Emit the 191 `(name, value)` pairs for every CSS variable a `Theme` projects,
/// aligned 1-to-1 with `Fuaran.UI.ColourDesigner` and `fuaran-reference.css` `:root`.
/// Exposed as a separate helper so tests can diff against the reference CSS's
/// parsed pairs without re-parsing `Theme.toCss`'s output.
///
/// Every value has met `themeToken`'s floor, so each consumer of the pairs —
/// the stylesheet, and a design-system card that prints a token — reads the
/// same refused-as-empty value rather than the raw string.
let toCssVariables (theme: Theme) : (string * string) list =
    let s = theme.Surfaces

    [
      // Surface baselines (10)
      "--fuaran-surface-bg", colorVarToCss s.SurfaceBg
      "--fuaran-surface-ink", colorVarToCss s.SurfaceInk
      "--fuaran-surface-secondary-ink", colorVarToCss s.SurfaceSecondaryInk
      "--fuaran-surface-muted-ink", colorVarToCss s.SurfaceMutedInk
      "--fuaran-surface-rule", colorVarToCss s.SurfaceRule
      "--fuaran-surface-control-border", colorVarToCss s.SurfaceControlBorder
      "--fuaran-focus-ring-color", colorVarToCss s.FocusRingColor
      "--fuaran-selection-bg", colorVarToCss s.SelectionBg
      "--fuaran-selection-fg", colorVarToCss s.SelectionFg
      "--fuaran-selection-indicator", colorVarToCss s.SelectionIndicator

      // Idle tone palette (7 × 6 = 42 vars)
      for toneName, stops in toneStopsInOrder theme.Tones do
          sprintf "--fuaran-tone-%s-bg" toneName, colorVarToCss stops.Background
          sprintf "--fuaran-tone-%s-border" toneName, colorVarToCss stops.Border
          sprintf "--fuaran-tone-%s-fg" toneName, colorVarToCss stops.Foreground
          sprintf "--fuaran-tone-%s-outline-border" toneName, colorVarToCss stops.OutlineBorder
          sprintf "--fuaran-tone-%s-solid-bg" toneName, colorVarToCss stops.SolidBackground
          sprintf "--fuaran-tone-%s-on-solid" toneName, colorVarToCss stops.OnSolid

      // Tone interaction states (7 × 10 = 70 vars; total surface = 122)
      for toneName, st in toneStateStopsInOrder theme.ToneStates do
          sprintf "--fuaran-tone-%s-hover-bg" toneName, colorVarToCss st.HoverBg
          sprintf "--fuaran-tone-%s-active-bg" toneName, colorVarToCss st.ActiveBg
          sprintf "--fuaran-tone-%s-hover-fg" toneName, colorVarToCss st.HoverFg
          sprintf "--fuaran-tone-%s-active-fg" toneName, colorVarToCss st.ActiveFg
          sprintf "--fuaran-tone-%s-focus-border" toneName, colorVarToCss st.FocusBorder
          sprintf "--fuaran-tone-%s-hover-solid-bg" toneName, colorVarToCss st.HoverSolidBg
          sprintf "--fuaran-tone-%s-active-solid-bg" toneName, colorVarToCss st.ActiveSolidBg
          sprintf "--fuaran-tone-%s-disabled-bg" toneName, colorVarToCss st.DisabledBg
          sprintf "--fuaran-tone-%s-disabled-fg" toneName, colorVarToCss st.DisabledFg
          sprintf "--fuaran-tone-%s-disabled-border" toneName, colorVarToCss st.DisabledBorder

      // Font family voices (3)
      "--fuaran-font-display", theme.Fonts.Display
      "--fuaran-font-sans", theme.Fonts.Sans
      "--fuaran-font-mono", theme.Fonts.Mono

      // Typography sizes (7)
      "--fuaran-text-xs", theme.FontScale.Xs
      "--fuaran-text-sm", theme.FontScale.Sm
      "--fuaran-text-base", theme.FontScale.Base
      "--fuaran-text-lg", theme.FontScale.Lg
      "--fuaran-text-xl", theme.FontScale.Xl
      "--fuaran-text-2xl", theme.FontScale.XXl
      "--fuaran-text-3xl", theme.FontScale.XXXl

      // Font weights (4)
      "--fuaran-font-weight-regular", string theme.FontWeight.Regular
      "--fuaran-font-weight-medium", string theme.FontWeight.Medium
      "--fuaran-font-weight-semibold", string theme.FontWeight.Semibold
      "--fuaran-font-weight-bold", string theme.FontWeight.Bold

      // Line heights (3)
      "--fuaran-line-height-tight", jsNumberText theme.LineHeight.Tight
      "--fuaran-line-height-normal", jsNumberText theme.LineHeight.Normal
      "--fuaran-line-height-relaxed", jsNumberText theme.LineHeight.Relaxed

      // Spacing scale (5)
      "--fuaran-space-xs", theme.Spacing.Xs
      "--fuaran-space-sm", theme.Spacing.Sm
      "--fuaran-space-md", theme.Spacing.Md
      "--fuaran-space-lg", theme.Spacing.Lg
      "--fuaran-space-xl", theme.Spacing.Xl

      // Component dimensions + focus geometry (4 radius + 1 border + 2 button pad + 2 focus ring = 9)
      "--fuaran-radius-sm", theme.Radius.Sm
      "--fuaran-radius-md", theme.Radius.Md
      "--fuaran-radius-lg", theme.Radius.Lg
      "--fuaran-radius-full", theme.Radius.Full
      "--fuaran-border-width", theme.BorderWidth
      "--fuaran-button-pad-y", theme.ButtonSize.PadY
      "--fuaran-button-pad-x", theme.ButtonSize.PadX
      "--fuaran-focus-ring-width", theme.FocusRing.Width
      "--fuaran-focus-ring-offset", theme.FocusRing.Offset

      // Chart tokens (11; total scale + chart = 42)
      yield! chartCssVariables theme.Charts

      // Secondary Accent tokens (6)
      "--fuaran-accent-subtle-bg", colorVarToCss theme.Accent.SubtleBg
      "--fuaran-accent-fg", colorVarToCss theme.Accent.Fg
      "--fuaran-accent-graphical", colorVarToCss theme.Accent.Graphical
      "--fuaran-accent-outline-border", colorVarToCss theme.Accent.OutlineBorder
      "--fuaran-accent-solid-bg", colorVarToCss theme.Accent.SolidBg
      "--fuaran-accent-on-solid", colorVarToCss theme.Accent.OnSolid

      // Code syntax tokens (8)
      "--fuaran-code-bg", colorVarToCss theme.CodeSyntax.Bg
      "--fuaran-code-fg", colorVarToCss theme.CodeSyntax.Fg
      "--fuaran-code-keyword", colorVarToCss theme.CodeSyntax.Keyword
      "--fuaran-code-string", colorVarToCss theme.CodeSyntax.String
      "--fuaran-code-number", colorVarToCss theme.CodeSyntax.Number
      "--fuaran-code-comment", colorVarToCss theme.CodeSyntax.Comment
      "--fuaran-code-type", colorVarToCss theme.CodeSyntax.Type
      "--fuaran-code-punctuation", colorVarToCss theme.CodeSyntax.Punctuation

      // Control heights (3)
      "--fuaran-control-height-sm", theme.ControlHeight.Sm
      "--fuaran-control-height-md", theme.ControlHeight.Md
      "--fuaran-control-height-lg", theme.ControlHeight.Lg

      // Layout rhythm + auto-box separation tokens (2 + 8 = 10; total design-studio = 27; grand total = 191)
      "--fuaran-measure", theme.Measure
      "--fuaran-gutter", theme.Gutter
      "--fuaran-section-auto-bg", theme.SectionAuto.SectionAutoBg
      "--fuaran-section-auto-border-width", theme.SectionAuto.SectionAutoBorderWidth
      "--fuaran-section-auto-border-color", theme.SectionAuto.SectionAutoBorderColor
      "--fuaran-section-auto-rule-top", theme.SectionAuto.SectionAutoRuleTop
      "--fuaran-section-auto-shadow", theme.SectionAuto.SectionAutoShadow
      "--fuaran-section-auto-radius", theme.SectionAuto.SectionAutoRadius
      "--fuaran-section-auto-padding", theme.SectionAuto.SectionAutoPadding
      "--fuaran-aside-auto-rule-start", theme.SectionAuto.AsideAutoRuleStart ]
    |> List.map (fun (name, value) -> name, themeToken value)

/// Emit a `:root { --fuaran-...: value; ... }` block from a Theme. The
/// renderer mounts this into a `<style>` element it maintains. Apps that
/// don't supply a Theme see `Defaults.theme` (which mirrors the reference
/// CSS byte-for-byte, so no visual change).
///
/// The `ButtonSize.FontSize` axis is reserved for the typed surface — the
/// reference CSS doesn't expose it as its own variable yet (button font
/// size routes through `--fuaran-text-base` on `.fuaran-button`). Consumers
/// who want a per-component override can read it off the Theme directly.
///
/// Phase 2069 — the stylesheet rides a raw `<style>` sink and most of a theme's
/// values are host strings, so this producer applies the floor to its own output
/// and both renderers mount the same bytes.
///
/// Phase 3029 — the floor is per TOKEN (`toCssVariables`), because a sweep over
/// the finished sheet cannot tell a token's `;` or `}` from the sheet's own: the
/// markup sweep that stood here removed `<script>` blocks and left `</style>`,
/// `; } body { … }` and `/*` live. A refused token's declaration is OMITTED,
/// never emitted empty — `--x: ;` is a valid empty value under the current
/// custom-property grammar and would override the reference stylesheet's
/// `:root` value rather than fall back to it. Last, `<` and `>` are written as
/// CSS escapes, so the `<style>` element cannot be ended from inside it even by
/// a slot added later without the token floor.
/// Phase 3343 — derive the `--fuaran-root-*` anchor custom-property name for a
/// `--fuaran-*` theme token so mount boundaries re-anchoring via
/// `var(--fuaran-root-<suffix>, <default>)` follow custom host `:root` themes.
let rootAnchorVarName (name: string) : string =
    if
        not (System.String.IsNullOrEmpty name)
        && Fuaran.UI.EmissionGrammar.isFuaranCustomPropertyName name
    then
        System.String.Concat("--", "fuaran", "-root-", name.Substring 9)
    else
        name

let toCss (theme: Theme) : string =
    let validPairs =
        toCssVariables theme
        |> List.filter (fun (_, value) -> value <> Fuaran.UI.EmissionGrammar.cssRefusalValue)

    let lines =
        validPairs |> List.map (fun (name, value) -> sprintf "  %s: %s;" name value)

    let anchorLines =
        validPairs
        |> List.map (fun (name, value) -> sprintf "  %s: %s;" (rootAnchorVarName name) value)

    (String.concat "\n" ([ ":root {" ] @ lines @ [ "}"; ":root {" ] @ anchorLines @ [ "}" ]))
        .Replace("<", "\\3c ")
        .Replace(">", "\\3e ")

// ─── Theme JSON round-trip ─────────────────────────────────────────────────
//
// `Theme.toJson` hand-rolls the JSON emission. Fable.SimpleJson's
// `Json.stringify` is Fable-only — it imports JS' native JSON.stringify
// via JsInterop and throws on .NET-side execution (the .NET test runner
// hits it). `Theme.fromJson` uses `SimpleJson.parse` (which DOES work on
// .NET via the library's regex-based fallback parser) + a hand-rolled
// walker over the resulting typed `Json` value.
//
// Wire shape is a flat-record JSON object:
//   { "tones": { "default": { "background": {"kind":"hex","value":"#ffffff"}, ... }, ... },
//     "spacing": {...}, ... }
// `ColorVar` cases are tagged: `{"kind":"hex","value":"..."}`,
// `{"kind":"oklch","l":...,"c":...,"h":...,"alpha":...}`,
// `{"kind":"cssRaw","value":"..."}`.

let private escapeJsonString (s: string) : string =
    let sb = System.Text.StringBuilder(s.Length + 4)

    for ch in s do
        match ch with
        | '"' -> sb.Append "\\\"" |> ignore
        | '\\' -> sb.Append "\\\\" |> ignore
        | '\n' -> sb.Append "\\n" |> ignore
        | '\r' -> sb.Append "\\r" |> ignore
        | '\t' -> sb.Append "\\t" |> ignore
        | '\b' -> sb.Append "\\b" |> ignore
        | '\f' -> sb.Append "\\f" |> ignore
        | c when int c < 0x20 -> sb.AppendFormat("\\u{0:x4}", int c) |> ignore
        | c -> sb.Append c |> ignore

    sb.ToString()

let private jsonString (value: string) : string = "\"" + escapeJsonString value + "\""

let private jsonInt (value: int) : string =
    value.ToString(System.Globalization.CultureInfo.InvariantCulture)

let private jsonObject (fields: (string * string) list) : string =
    let body =
        fields |> List.map (fun (k, v) -> jsonString k + ":" + v) |> String.concat ","

    "{" + body + "}"

let private colorVarToJsonString (color: ColorVar) : string =
    match color with
    | ColorVar.Hex value -> jsonObject [ "kind", jsonString "hex"; "value", jsonString value ]
    | ColorVar.OKLCH(l, c, h, alpha) ->
        jsonObject
            [ "kind", jsonString "oklch"
              "l", jsNumberText l
              "c", jsNumberText c
              "h", jsNumberText h
              "alpha", jsNumberText alpha ]
    | ColorVar.CssRaw raw -> jsonObject [ "kind", jsonString "cssRaw"; "value", jsonString raw ]

let private surfacesToJsonString (s: SurfaceBaselines) : string =
    jsonObject
        [ "surfaceBg", colorVarToJsonString s.SurfaceBg
          "surfaceInk", colorVarToJsonString s.SurfaceInk
          "surfaceSecondaryInk", colorVarToJsonString s.SurfaceSecondaryInk
          "surfaceMutedInk", colorVarToJsonString s.SurfaceMutedInk
          "surfaceRule", colorVarToJsonString s.SurfaceRule
          "surfaceControlBorder", colorVarToJsonString s.SurfaceControlBorder
          "focusRingColor", colorVarToJsonString s.FocusRingColor
          "selectionBg", colorVarToJsonString s.SelectionBg
          "selectionFg", colorVarToJsonString s.SelectionFg
          "selectionIndicator", colorVarToJsonString s.SelectionIndicator ]

let private toneStopsToJsonString (stops: ToneStops) : string =
    jsonObject
        [ "background", colorVarToJsonString stops.Background
          "foreground", colorVarToJsonString stops.Foreground
          "border", colorVarToJsonString stops.Border
          "outlineBorder", colorVarToJsonString stops.OutlineBorder
          "solidBackground", colorVarToJsonString stops.SolidBackground
          "onSolid", colorVarToJsonString stops.OnSolid ]

let private tonesToJsonString (tones: Tones) : string =
    jsonObject
        [ "default", toneStopsToJsonString tones.Default
          "subdued", toneStopsToJsonString tones.Subdued
          "brand", toneStopsToJsonString tones.Brand
          "success", toneStopsToJsonString tones.Success
          "warning", toneStopsToJsonString tones.Warning
          "critical", toneStopsToJsonString tones.Critical
          "info", toneStopsToJsonString tones.Info ]

let private toneStateStopsToJsonString (st: ToneStateStops) : string =
    jsonObject
        [ "hoverBg", colorVarToJsonString st.HoverBg
          "activeBg", colorVarToJsonString st.ActiveBg
          "hoverFg", colorVarToJsonString st.HoverFg
          "activeFg", colorVarToJsonString st.ActiveFg
          "focusBorder", colorVarToJsonString st.FocusBorder
          "hoverSolidBg", colorVarToJsonString st.HoverSolidBg
          "activeSolidBg", colorVarToJsonString st.ActiveSolidBg
          "disabledBg", colorVarToJsonString st.DisabledBg
          "disabledFg", colorVarToJsonString st.DisabledFg
          "disabledBorder", colorVarToJsonString st.DisabledBorder ]

let private toneStatesToJsonString (states: ToneStates) : string =
    jsonObject
        [ "default", toneStateStopsToJsonString states.Default
          "subdued", toneStateStopsToJsonString states.Subdued
          "brand", toneStateStopsToJsonString states.Brand
          "success", toneStateStopsToJsonString states.Success
          "warning", toneStateStopsToJsonString states.Warning
          "critical", toneStateStopsToJsonString states.Critical
          "info", toneStateStopsToJsonString states.Info ]

let private focusRingToJsonString (ring: FocusRing) : string =
    jsonObject
        [ "width", jsonString ring.Width
          "offset", jsonString ring.Offset
          "style", jsonString ring.Style ]

let private accentToJsonString (a: AccentTokens) : string =
    jsonObject
        [ "subtleBg", colorVarToJsonString a.SubtleBg
          "fg", colorVarToJsonString a.Fg
          "graphical", colorVarToJsonString a.Graphical
          "outlineBorder", colorVarToJsonString a.OutlineBorder
          "solidBg", colorVarToJsonString a.SolidBg
          "onSolid", colorVarToJsonString a.OnSolid ]

let private codeSyntaxToJsonString (c: CodeSyntaxTokens) : string =
    jsonObject
        [ "bg", colorVarToJsonString c.Bg
          "fg", colorVarToJsonString c.Fg
          "keyword", colorVarToJsonString c.Keyword
          "string", colorVarToJsonString c.String
          "number", colorVarToJsonString c.Number
          "comment", colorVarToJsonString c.Comment
          "type", colorVarToJsonString c.Type
          "punctuation", colorVarToJsonString c.Punctuation ]

let private sectionAutoToJsonString (s: SectionAutoTokens) : string =
    jsonObject
        [ "sectionAutoBg", jsonString s.SectionAutoBg
          "sectionAutoBorderWidth", jsonString s.SectionAutoBorderWidth
          "sectionAutoBorderColor", jsonString s.SectionAutoBorderColor
          "sectionAutoRuleTop", jsonString s.SectionAutoRuleTop
          "sectionAutoShadow", jsonString s.SectionAutoShadow
          "sectionAutoRadius", jsonString s.SectionAutoRadius
          "sectionAutoPadding", jsonString s.SectionAutoPadding
          "asideAutoRuleStart", jsonString s.AsideAutoRuleStart ]

/// Serialise a Theme to its flat-JSON wire shape. Hand-rolled emitter —
/// see the comment block above for why Fable.SimpleJson's `Json.stringify`
/// isn't usable here.
let toJson (theme: Theme) : string =
    let charts = theme.Charts

    jsonObject
        [ "tones", tonesToJsonString theme.Tones
          "surfaces", surfacesToJsonString theme.Surfaces
          "toneStates", toneStatesToJsonString theme.ToneStates
          "fonts",
          jsonObject
              [ "display", jsonString theme.Fonts.Display
                "sans", jsonString theme.Fonts.Sans
                "mono", jsonString theme.Fonts.Mono ]
          "spacing",
          jsonObject
              [ "xs", jsonString theme.Spacing.Xs
                "sm", jsonString theme.Spacing.Sm
                "md", jsonString theme.Spacing.Md
                "lg", jsonString theme.Spacing.Lg
                "xl", jsonString theme.Spacing.Xl ]
          "fontScale",
          jsonObject
              [ "xs", jsonString theme.FontScale.Xs
                "sm", jsonString theme.FontScale.Sm
                "base", jsonString theme.FontScale.Base
                "lg", jsonString theme.FontScale.Lg
                "xl", jsonString theme.FontScale.Xl
                "xxl", jsonString theme.FontScale.XXl
                "xxxl", jsonString theme.FontScale.XXXl ]
          "fontWeight",
          jsonObject
              [ "regular", jsonInt theme.FontWeight.Regular
                "medium", jsonInt theme.FontWeight.Medium
                "semibold", jsonInt theme.FontWeight.Semibold
                "bold", jsonInt theme.FontWeight.Bold ]
          "lineHeight",
          jsonObject
              [ "tight", jsNumberText theme.LineHeight.Tight
                "normal", jsNumberText theme.LineHeight.Normal
                "relaxed", jsNumberText theme.LineHeight.Relaxed ]
          "radius",
          jsonObject
              [ "sm", jsonString theme.Radius.Sm
                "md", jsonString theme.Radius.Md
                "lg", jsonString theme.Radius.Lg
                "full", jsonString theme.Radius.Full ]
          "buttonSize",
          jsonObject
              [ "padY", jsonString theme.ButtonSize.PadY
                "padX", jsonString theme.ButtonSize.PadX
                "fontSize", jsonString theme.ButtonSize.FontSize ]
          "borderWidth", jsonString theme.BorderWidth
          "focusRing", focusRingToJsonString theme.FocusRing
          "accent", accentToJsonString theme.Accent
          "codeSyntax", codeSyntaxToJsonString theme.CodeSyntax
          "controlHeight",
          jsonObject
              [ "sm", jsonString theme.ControlHeight.Sm
                "md", jsonString theme.ControlHeight.Md
                "lg", jsonString theme.ControlHeight.Lg ]
          "measure", jsonString theme.Measure
          "gutter", jsonString theme.Gutter
          "sectionAuto", sectionAutoToJsonString theme.SectionAuto
          "tabBar",
          jsonObject
              [ "paddingY", jsonString theme.TabBar.PaddingY
                "paddingX", jsonString theme.TabBar.PaddingX
                "indicatorColor", colorVarToJsonString theme.TabBar.IndicatorColor
                "indicatorHeight", jsonString theme.TabBar.IndicatorHeight
                "textColor", colorVarToJsonString theme.TabBar.TextColor
                "textActiveColor", colorVarToJsonString theme.TabBar.TextActiveColor
                "textHoverColor", colorVarToJsonString theme.TabBar.TextHoverColor ]
          "segmented",
          jsonObject
              [ "background", colorVarToJsonString theme.Segmented.Background
                "activeBackground", colorVarToJsonString theme.Segmented.ActiveBackground
                "activeForeground", colorVarToJsonString theme.Segmented.ActiveForeground
                "dividerColor", colorVarToJsonString theme.Segmented.DividerColor ]
          "breakpoints",
          jsonObject
              [ "sm", jsonString theme.Breakpoints.Sm
                "md", jsonString theme.Breakpoints.Md
                "lg", jsonString theme.Breakpoints.Lg ]
          // Phase 2482. The series list rides an object keyed by its 1-based
          // slot, because this wire shape has no arrays; the decoder rebuilds
          // the order from the keys. Keep `charts` last so truncated pre-2482
          // fixture checks remain valid.
          "charts",
          jsonObject
              [ "series", jsonObject (charts.Series |> List.mapi (fun i c -> string (i + 1), colorVarToJsonString c))
                "positive", colorVarToJsonString charts.Positive
                "negative", colorVarToJsonString charts.Negative
                "neutral", colorVarToJsonString charts.Neutral ] ]

// ─── fromJson — minimal hand-rolled JSON parser for the Theme wire shape ──
//
// Grammar (Theme JSON only — no arrays, booleans, or nulls):
//   value  := object | string | number
//   object := '{' (string ':' value (',' string ':' value)*)? '}'
//   string := '"' (escape | non-quote-non-backslash)* '"'
//             escapes: \" \\ \/ \n \r \t \b \f \uHHHH
//   number := optional '-' INT ('.' DIGIT+)? ('e' / 'E' (+/-)? DIGIT+)?
//
// Errors return `Result<Theme, string>` rather than throwing — the
// consumer (Portal, AI pipeline) typically wraps `fromJson` in an
// error-surfacing step rather than letting a parse failure crash the
// renderer.

[<RequireQualifiedAccess>]
type private JsonValue =
    | JObj of Map<string, JsonValue>
    | JStr of string
    | JNum of float

type private ParseState = { Source: string; mutable Pos: int }

let private (>>=) (r: Result<'a, string>) (f: 'a -> Result<'b, string>) : Result<'b, string> = Result.bind f r

let private peek (s: ParseState) : char =
    if s.Pos < s.Source.Length then s.Source[s.Pos] else '\000'

let private advance (s: ParseState) : unit = s.Pos <- s.Pos + 1

let private skipWhitespace (s: ParseState) : unit =
    while s.Pos < s.Source.Length
          && (let c = s.Source[s.Pos] in c = ' ' || c = '\t' || c = '\n' || c = '\r') do
        advance s

let private parseString (s: ParseState) : Result<string, string> =
    if peek s <> '"' then
        Error(sprintf "expected '\"' at position %d, got '%c'" s.Pos (peek s))
    else
        advance s // consume opening quote
        let sb = System.Text.StringBuilder()
        let mutable finished = false
        let mutable err: string option = None

        while not finished && Option.isNone err do
            if s.Pos >= s.Source.Length then
                err <- Some "unexpected end of input in string literal"
            else
                let c = s.Source[s.Pos]

                if c = '"' then
                    advance s
                    finished <- true
                elif c = '\\' then
                    advance s

                    if s.Pos >= s.Source.Length then
                        err <- Some "unexpected end of input in string escape"
                    else
                        let esc = s.Source[s.Pos]
                        advance s

                        match esc with
                        | '"' -> sb.Append '"' |> ignore
                        | '\\' -> sb.Append '\\' |> ignore
                        | '/' -> sb.Append '/' |> ignore
                        | 'n' -> sb.Append '\n' |> ignore
                        | 'r' -> sb.Append '\r' |> ignore
                        | 't' -> sb.Append '\t' |> ignore
                        | 'b' -> sb.Append '\b' |> ignore
                        | 'f' -> sb.Append '\f' |> ignore
                        | 'u' ->
                            if s.Pos + 4 > s.Source.Length then
                                err <- Some "truncated \\uHHHH escape"
                            else
                                let hex = s.Source.Substring(s.Pos, 4)
                                // Fable rejects `Int32.TryParse(string, NumberStyles, IFormatProvider)`
                                // — decode the four-hex-digit BMP codepoint by hand. Mirrors the
                                // catalog sample's `JsonDecode.fs:121` loop.
                                let mutable code = 0
                                let mutable hexOk = true

                                for ch in hex do
                                    let digit =
                                        if ch >= '0' && ch <= '9' then
                                            int ch - int '0'
                                        elif ch >= 'a' && ch <= 'f' then
                                            int ch - int 'a' + 10
                                        elif ch >= 'A' && ch <= 'F' then
                                            int ch - int 'A' + 10
                                        else
                                            hexOk <- false
                                            0

                                    code <- code * 16 + digit

                                if hexOk then
                                    sb.Append(char code) |> ignore
                                    s.Pos <- s.Pos + 4
                                else
                                    err <- Some(sprintf "invalid \\u escape: \\u%s" hex)
                        | other -> err <- Some(sprintf "invalid escape: \\%c" other)
                else
                    sb.Append c |> ignore
                    advance s

        match err with
        | Some e -> Error e
        | None -> Ok(sb.ToString())

let private parseNumber (s: ParseState) : Result<float, string> =
    let start = s.Pos
    // Sign
    if peek s = '-' then
        advance s

    // Integer part
    while s.Pos < s.Source.Length && (let c = s.Source[s.Pos] in c >= '0' && c <= '9') do
        advance s

    // Fraction
    if peek s = '.' then
        advance s

        while s.Pos < s.Source.Length && (let c = s.Source[s.Pos] in c >= '0' && c <= '9') do
            advance s

    // Exponent
    if peek s = 'e' || peek s = 'E' then
        advance s

        if peek s = '+' || peek s = '-' then
            advance s

        while s.Pos < s.Source.Length && (let c = s.Source[s.Pos] in c >= '0' && c <= '9') do
            advance s

    let raw = s.Source.Substring(start, s.Pos - start)

    if raw.Length = 0 || raw = "-" then
        Error(sprintf "expected number at position %d" start)
    else
#if FABLE_COMPILER
        match System.Double.TryParse raw with
#else
        match
            System.Double.TryParse(
                raw,
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture
            )
        with
#endif
        | true, n -> Ok n
        | false, _ -> Error(sprintf "invalid number literal: %s" raw)

let rec private parseValue (depth: int) (s: ParseState) : Result<JsonValue, string> =
    skipWhitespace s

    match peek s with
    | '{' -> parseObject depth s
    | '"' -> parseString s |> Result.map JsonValue.JStr
    | c when c = '-' || (c >= '0' && c <= '9') -> parseNumber s |> Result.map JsonValue.JNum
    | other -> Error(sprintf "unexpected character '%c' at position %d" other s.Pos)

and private parseObject (depth: int) (s: ParseState) : Result<JsonValue, string> =
    if depth > Fuaran.UI.WireLimits.MaxJsonDepth then
        Error(
            sprintf
                "JSON nesting depth %d exceeds MaxJsonDepth (%d) at position %d"
                depth
                Fuaran.UI.WireLimits.MaxJsonDepth
                s.Pos
        )
    elif peek s <> '{' then
        Error(sprintf "expected '{' at position %d" s.Pos)
    else
        advance s
        skipWhitespace s
        let mutable pairs: (string * JsonValue) list = []
        let mutable finished = false
        let mutable err: string option = None

        if peek s = '}' then
            advance s
            finished <- true

        while not finished && Option.isNone err do
            skipWhitespace s

            match parseString s with
            | Error e -> err <- Some e
            | Ok key ->
                skipWhitespace s

                if peek s <> ':' then
                    err <- Some(sprintf "expected ':' after key '%s' at position %d" key s.Pos)
                else
                    advance s

                    match parseValue (depth + 1) s with
                    | Error e -> err <- Some e
                    | Ok value ->
                        pairs <- (key, value) :: pairs
                        skipWhitespace s

                        match peek s with
                        | ',' ->
                            advance s
                            skipWhitespace s
                        | '}' ->
                            advance s
                            finished <- true
                        | other ->
                            err <-
                                Some(
                                    sprintf
                                        "expected ',' or '}' after object value, got '%c' at position %d"
                                        other
                                        s.Pos
                                )

        match err with
        | Some e -> Error e
        | None -> Ok(JsonValue.JObj(Map.ofList (List.rev pairs)))

let private parseJson (json: string) : Result<JsonValue, string> =
    let state = { Source = json; Pos = 0 }
    let result = parseValue 1 state
    // Trailing whitespace is allowed; trailing non-whitespace is not.
    skipWhitespace state

    match result with
    | Error _ -> result
    | Ok _ when state.Pos < state.Source.Length ->
        Error(sprintf "trailing characters after root value at position %d" state.Pos)
    | Ok _ -> result

let private lookup (key: string) (m: Map<string, JsonValue>) : Result<JsonValue, string> =
    match Map.tryFind key m with
    | Some v -> Ok v
    | None -> Error(sprintf "missing field: %s" key)

let private expectObject (path: string) (j: JsonValue) : Result<Map<string, JsonValue>, string> =
    match j with
    | JsonValue.JObj m -> Ok m
    | _ -> Error(sprintf "%s: expected object" path)

let private expectString (path: string) (j: JsonValue) : Result<string, string> =
    match j with
    | JsonValue.JStr s -> Ok s
    | _ -> Error(sprintf "%s: expected string" path)

let private expectNumber (path: string) (j: JsonValue) : Result<float, string> =
    match j with
    | JsonValue.JNum n -> Ok n
    | _ -> Error(sprintf "%s: expected number" path)

let private colorVarFromJson (path: string) (j: JsonValue) : Result<ColorVar, string> =
    expectObject path j
    >>= fun m ->
        lookup "kind" m
        >>= expectString (path + ".kind")
        >>= fun kind ->
            match kind with
            | "hex" -> lookup "value" m >>= expectString (path + ".value") >>= (ColorVar.Hex >> Ok)
            | "cssRaw" -> lookup "value" m >>= expectString (path + ".value") >>= (ColorVar.CssRaw >> Ok)
            | "oklch" ->
                lookup "l" m
                >>= expectNumber (path + ".l")
                >>= fun l ->
                    lookup "c" m
                    >>= expectNumber (path + ".c")
                    >>= fun c ->
                        lookup "h" m
                        >>= expectNumber (path + ".h")
                        >>= fun h ->
                            lookup "alpha" m
                            >>= expectNumber (path + ".alpha")
                            >>= fun alpha -> Ok(ColorVar.OKLCH(l, c, h, alpha))
            | other -> Error(sprintf "%s.kind: unknown ColorVar kind %s" path other)

let private toneStopsFromJson (path: string) (j: JsonValue) : Result<ToneStops, string> =
    expectObject path j
    >>= fun m ->
        lookup "background" m
        >>= colorVarFromJson (path + ".background")
        >>= fun bg ->
            lookup "foreground" m
            >>= colorVarFromJson (path + ".foreground")
            >>= fun fg ->
                lookup "border" m
                >>= colorVarFromJson (path + ".border")
                >>= fun border ->
                    let optColor key dflt =
                        match Map.tryFind key m with
                        | Some v -> colorVarFromJson (path + "." + key) v
                        | None -> Ok dflt

                    optColor "outlineBorder" border
                    >>= fun outlineBorder ->
                        optColor "solidBackground" fg
                        >>= fun solidBg ->
                            optColor "onSolid" (ColorVar.Hex "#ffffff")
                            >>= fun onSolid ->
                                Ok
                                    { Background = bg
                                      Foreground = fg
                                      Border = border
                                      OutlineBorder = outlineBorder
                                      SolidBackground = solidBg
                                      OnSolid = onSolid }

let private surfacesFromJson (path: string) (j: JsonValue) : Result<SurfaceBaselines, string> =
    expectObject path j
    >>= fun m ->
        let c name =
            lookup name m >>= colorVarFromJson (path + "." + name)

        c "surfaceBg"
        >>= fun sb ->
            c "surfaceInk"
            >>= fun si ->
                c "surfaceSecondaryInk"
                >>= fun ssi ->
                    c "surfaceMutedInk"
                    >>= fun smi ->
                        c "surfaceRule"
                        >>= fun sr ->
                            c "surfaceControlBorder"
                            >>= fun scb ->
                                c "focusRingColor"
                                >>= fun frc ->
                                    c "selectionBg"
                                    >>= fun selBg ->
                                        c "selectionFg"
                                        >>= fun selFg ->
                                            c "selectionIndicator"
                                            >>= fun selInd ->
                                                Ok
                                                    { SurfaceBg = sb
                                                      SurfaceInk = si
                                                      SurfaceSecondaryInk = ssi
                                                      SurfaceMutedInk = smi
                                                      SurfaceRule = sr
                                                      SurfaceControlBorder = scb
                                                      FocusRingColor = frc
                                                      SelectionBg = selBg
                                                      SelectionFg = selFg
                                                      SelectionIndicator = selInd }

let private toneStateStopsFromJson (path: string) (j: JsonValue) : Result<ToneStateStops, string> =
    expectObject path j
    >>= fun m ->
        let c name =
            lookup name m >>= colorVarFromJson (path + "." + name)

        c "hoverBg"
        >>= fun hb ->
            c "activeBg"
            >>= fun ab ->
                c "hoverFg"
                >>= fun hf ->
                    c "activeFg"
                    >>= fun af ->
                        c "focusBorder"
                        >>= fun fb ->
                            c "hoverSolidBg"
                            >>= fun hsb ->
                                c "activeSolidBg"
                                >>= fun asb ->
                                    c "disabledBg"
                                    >>= fun db ->
                                        c "disabledFg"
                                        >>= fun df ->
                                            c "disabledBorder"
                                            >>= fun dbo ->
                                                Ok
                                                    { HoverBg = hb
                                                      ActiveBg = ab
                                                      HoverFg = hf
                                                      ActiveFg = af
                                                      FocusBorder = fb
                                                      HoverSolidBg = hsb
                                                      ActiveSolidBg = asb
                                                      DisabledBg = db
                                                      DisabledFg = df
                                                      DisabledBorder = dbo }

let private toneStatesFromJson (path: string) (j: JsonValue) : Result<ToneStates, string> =
    expectObject path j
    >>= fun m ->
        let stopAt name =
            lookup name m >>= toneStateStopsFromJson (path + "." + name)

        stopAt "default"
        >>= fun d ->
            stopAt "subdued"
            >>= fun s ->
                stopAt "brand"
                >>= fun b ->
                    stopAt "success"
                    >>= fun su ->
                        stopAt "warning"
                        >>= fun w ->
                            stopAt "critical"
                            >>= fun c ->
                                stopAt "info"
                                >>= fun i ->
                                    Ok
                                        { Default = d
                                          Subdued = s
                                          Brand = b
                                          Success = su
                                          Warning = w
                                          Critical = c
                                          Info = i }

let private fontsFromJson (path: string) (j: JsonValue) : Result<Fonts, string> =
    expectObject path j
    >>= fun m ->
        let s name =
            lookup name m >>= expectString (path + "." + name)

        s "display"
        >>= fun d ->
            s "sans"
            >>= fun sa -> s "mono" >>= fun mo -> Ok { Display = d; Sans = sa; Mono = mo }

let private accentFromJson (path: string) (j: JsonValue) : Result<AccentTokens, string> =
    expectObject path j
    >>= fun m ->
        let c name =
            lookup name m >>= colorVarFromJson (path + "." + name)

        c "subtleBg"
        >>= fun sb ->
            c "fg"
            >>= fun fg ->
                c "graphical"
                >>= fun gr ->
                    c "outlineBorder"
                    >>= fun ob ->
                        c "solidBg"
                        >>= fun sob ->
                            c "onSolid"
                            >>= fun os ->
                                Ok
                                    { SubtleBg = sb
                                      Fg = fg
                                      Graphical = gr
                                      OutlineBorder = ob
                                      SolidBg = sob
                                      OnSolid = os }

let private codeSyntaxFromJson (path: string) (j: JsonValue) : Result<CodeSyntaxTokens, string> =
    expectObject path j
    >>= fun m ->
        let c name =
            lookup name m >>= colorVarFromJson (path + "." + name)

        c "bg"
        >>= fun bg ->
            c "fg"
            >>= fun fg ->
                c "keyword"
                >>= fun kw ->
                    c "string"
                    >>= fun st ->
                        c "number"
                        >>= fun num ->
                            c "comment"
                            >>= fun cm ->
                                c "type"
                                >>= fun ty ->
                                    c "punctuation"
                                    >>= fun pu ->
                                        Ok
                                            { Bg = bg
                                              Fg = fg
                                              Keyword = kw
                                              String = st
                                              Number = num
                                              Comment = cm
                                              Type = ty
                                              Punctuation = pu }

let private controlHeightFromJson (path: string) (j: JsonValue) : Result<ControlHeights, string> =
    expectObject path j
    >>= fun m ->
        let s name =
            lookup name m >>= expectString (path + "." + name)

        s "sm"
        >>= fun sm -> s "md" >>= fun md -> s "lg" >>= fun lg -> Ok { Sm = sm; Md = md; Lg = lg }

let private sectionAutoFromJson (path: string) (j: JsonValue) : Result<SectionAutoTokens, string> =
    expectObject path j
    >>= fun m ->
        let s name =
            lookup name m >>= expectString (path + "." + name)

        s "sectionAutoBg"
        >>= fun bg ->
            s "sectionAutoBorderWidth"
            >>= fun bw ->
                s "sectionAutoBorderColor"
                >>= fun bc ->
                    s "sectionAutoRuleTop"
                    >>= fun rt ->
                        s "sectionAutoShadow"
                        >>= fun sh ->
                            s "sectionAutoRadius"
                            >>= fun ra ->
                                s "sectionAutoPadding"
                                >>= fun pa ->
                                    s "asideAutoRuleStart"
                                    >>= fun ar ->
                                        Ok
                                            { SectionAutoBg = bg
                                              SectionAutoBorderWidth = bw
                                              SectionAutoBorderColor = bc
                                              SectionAutoRuleTop = rt
                                              SectionAutoShadow = sh
                                              SectionAutoRadius = ra
                                              SectionAutoPadding = pa
                                              AsideAutoRuleStart = ar }

let private tonesFromJson (path: string) (j: JsonValue) : Result<Tones, string> =
    expectObject path j
    >>= fun m ->
        let stopAt name =
            lookup name m >>= toneStopsFromJson (path + "." + name)

        stopAt "default"
        >>= fun d ->
            stopAt "subdued"
            >>= fun s ->
                stopAt "brand"
                >>= fun b ->
                    stopAt "success"
                    >>= fun su ->
                        stopAt "warning"
                        >>= fun w ->
                            stopAt "critical"
                            >>= fun c ->
                                stopAt "info"
                                >>= fun i ->
                                    Ok
                                        { Default = d
                                          Subdued = s
                                          Brand = b
                                          Success = su
                                          Warning = w
                                          Critical = c
                                          Info = i }

let private spacingFromJson (path: string) (j: JsonValue) : Result<Spacing, string> =
    expectObject path j
    >>= fun m ->
        let s name =
            lookup name m >>= expectString (path + "." + name)

        s "xs"
        >>= fun xs ->
            s "sm"
            >>= fun sm ->
                s "md"
                >>= fun md ->
                    s "lg"
                    >>= fun lg ->
                        s "xl"
                        >>= fun xl ->
                            Ok
                                { Xs = xs
                                  Sm = sm
                                  Md = md
                                  Lg = lg
                                  Xl = xl }

let private fontScaleFromJson (path: string) (j: JsonValue) : Result<FontScale, string> =
    expectObject path j
    >>= fun m ->
        let s name =
            lookup name m >>= expectString (path + "." + name)

        s "xs"
        >>= fun xs ->
            s "sm"
            >>= fun sm ->
                s "base"
                >>= fun base' ->
                    s "lg"
                    >>= fun lg ->
                        s "xl"
                        >>= fun xl ->
                            s "xxl"
                            >>= fun xxl ->
                                s "xxxl"
                                >>= fun xxxl ->
                                    Ok
                                        { Xs = xs
                                          Sm = sm
                                          Base = base'
                                          Lg = lg
                                          Xl = xl
                                          XXl = xxl
                                          XXXl = xxxl }

let private fontWeightFromJson (path: string) (j: JsonValue) : Result<FontWeight, string> =
    expectObject path j
    >>= fun m ->
        let n name =
            lookup name m >>= expectNumber (path + "." + name) >>= (int >> Ok)

        n "regular"
        >>= fun r ->
            n "medium"
            >>= fun me ->
                n "semibold"
                >>= fun s ->
                    n "bold"
                    >>= fun b ->
                        Ok
                            { Regular = r
                              Medium = me
                              Semibold = s
                              Bold = b }

let private lineHeightFromJson (path: string) (j: JsonValue) : Result<LineHeight, string> =
    expectObject path j
    >>= fun m ->
        let f name =
            lookup name m >>= expectNumber (path + "." + name)

        f "tight"
        >>= fun t ->
            f "normal"
            >>= fun n -> f "relaxed" >>= fun r -> Ok { Tight = t; Normal = n; Relaxed = r }

let private radiusFromJson (path: string) (j: JsonValue) : Result<Radius, string> =
    expectObject path j
    >>= fun m ->
        let s name =
            lookup name m >>= expectString (path + "." + name)

        s "sm"
        >>= fun sm ->
            s "md"
            >>= fun md ->
                s "lg"
                >>= fun lg -> s "full" >>= fun f -> Ok { Sm = sm; Md = md; Lg = lg; Full = f }

let private buttonSizeFromJson (path: string) (j: JsonValue) : Result<ButtonSize, string> =
    expectObject path j
    >>= fun m ->
        let s name =
            lookup name m >>= expectString (path + "." + name)

        s "padY"
        >>= fun y ->
            s "padX"
            >>= fun x -> s "fontSize" >>= fun fs -> Ok { PadY = y; PadX = x; FontSize = fs }

let private focusRingFromJson (path: string) (j: JsonValue) : Result<FocusRing, string> =
    expectObject path j
    >>= fun m ->
        let s name =
            lookup name m >>= expectString (path + "." + name)

        s "width"
        >>= fun w ->
            s "offset"
            >>= fun o -> s "style" >>= fun st -> Ok { Width = w; Offset = o; Style = st }

/// Decode the segmented-control / radio-group shape
/// from the flat-JSON wire form. Four `ColorVar` cases.
let private segmentedFromJson (path: string) (j: JsonValue) : Result<Segmented, string> =
    expectObject path j
    >>= fun m ->
        let c name =
            lookup name m >>= colorVarFromJson (path + "." + name)

        c "background"
        >>= fun bg ->
            c "activeBackground"
            >>= fun ab ->
                c "activeForeground"
                >>= fun af ->
                    c "dividerColor"
                    >>= fun dc ->
                        Ok
                            { Background = bg
                              ActiveBackground = ab
                              ActiveForeground = af
                              DividerColor = dc }

/// Decode the tab-bar shape from the flat-JSON wire
/// form. Same structure as `focusRingFromJson` — three string scalars +
/// four `ColorVar` cases.
let private tabBarFromJson (path: string) (j: JsonValue) : Result<TabBar, string> =
    expectObject path j
    >>= fun m ->
        let s name =
            lookup name m >>= expectString (path + "." + name)

        let c name =
            lookup name m >>= colorVarFromJson (path + "." + name)

        s "paddingY"
        >>= fun py ->
            s "paddingX"
            >>= fun px ->
                c "indicatorColor"
                >>= fun ic ->
                    s "indicatorHeight"
                    >>= fun ih ->
                        c "textColor"
                        >>= fun tc ->
                            c "textActiveColor"
                            >>= fun tac ->
                                c "textHoverColor"
                                >>= fun thc ->
                                    Ok
                                        { PaddingY = py
                                          PaddingX = px
                                          IndicatorColor = ic
                                          IndicatorHeight = ih
                                          TextColor = tc
                                          TextActiveColor = tac
                                          TextHoverColor = thc }

/// Decode the responsive-breakpoint shape (Phase 58) from the flat-JSON
/// wire form. Three string scalars.
let private breakpointsFromJson (path: string) (j: JsonValue) : Result<Breakpoints, string> =
    expectObject path j
    >>= fun m ->
        let s name =
            lookup name m >>= expectString (path + "." + name)

        s "sm"
        >>= fun sm -> s "md" >>= fun md -> s "lg" >>= fun lg -> Ok { Sm = sm; Md = md; Lg = lg }

/// Decode the chart token group (Phase 2482). `series` is an object keyed by
/// 1-based slot (`"1"` … `"N"`, contiguous), which is how the order survives a
/// wire shape with no arrays.
let private chartsFromJson (path: string) (j: JsonValue) : Result<ChartTokens, string> =
    expectObject path j
    >>= fun m ->
        let c name =
            lookup name m >>= colorVarFromJson (path + "." + name)

        lookup "series" m
        >>= expectObject (path + ".series")
        >>= fun series ->
            let count = Map.count series
            let keys = [ for i in 1..count -> string i ]

            match keys |> List.tryFind (fun k -> not (Map.containsKey k series)) with
            | Some missing ->
                Error(
                    sprintf
                        "%s.series: expected contiguous 1-based slot keys \"1\"..\"%d\"; \"%s\" is missing"
                        path
                        count
                        missing
                )
            | None ->
                let decoded =
                    keys
                    |> List.map (fun k -> colorVarFromJson (sprintf "%s.series.%s" path k) series[k])

                match
                    decoded
                    |> List.tryPick (function
                        | Error e -> Some e
                        | Ok _ -> None)
                with
                | Some e -> Error e
                | None ->
                    let colours =
                        decoded
                        |> List.choose (function
                            | Ok v -> Some v
                            | Error _ -> None)

                    c "positive"
                    >>= fun positive ->
                        c "negative"
                        >>= fun negative ->
                            c "neutral"
                            >>= fun neutral ->
                                Ok
                                    { Series = colours
                                      Positive = positive
                                      Negative = negative
                                      Neutral = neutral }

/// Parse a Theme from its flat-JSON wire shape. Returns `Error <message>`
/// on malformed / missing field; the consumer (Portal / AI pipeline) wraps
/// this in an error-surfacing step rather than crashing the renderer.
let fromJson (json: string) : Result<Theme, string> =
    let optField
        (m: Map<string, JsonValue>)
        (key: string)
        (dflt: 'a)
        (decoder: string -> JsonValue -> Result<'a, string>)
        =
        match Map.tryFind key m with
        | Some j -> decoder key j
        | None -> Ok dflt

    try
        parseJson json
        >>= fun parsed ->
            match parsed with
            | JsonValue.JObj m ->
                lookup "tones" m
                >>= tonesFromJson "tones"
                >>= fun tones ->
                    optField m "surfaces" Fuaran.UI.Defaults.surfaces surfacesFromJson
                    >>= fun surfaces ->
                        optField m "toneStates" Fuaran.UI.Defaults.toneStates toneStatesFromJson
                        >>= fun toneStates ->
                            optField m "fonts" Fuaran.UI.Defaults.fonts fontsFromJson
                            >>= fun fonts ->
                                lookup "spacing" m
                                >>= spacingFromJson "spacing"
                                >>= fun spacing ->
                                    lookup "fontScale" m
                                    >>= fontScaleFromJson "fontScale"
                                    >>= fun fontScale ->
                                        lookup "fontWeight" m
                                        >>= fontWeightFromJson "fontWeight"
                                        >>= fun fontWeight ->
                                            lookup "lineHeight" m
                                            >>= lineHeightFromJson "lineHeight"
                                            >>= fun lineHeight ->
                                                lookup "radius" m
                                                >>= radiusFromJson "radius"
                                                >>= fun radius ->
                                                    lookup "buttonSize" m
                                                    >>= buttonSizeFromJson "buttonSize"
                                                    >>= fun buttonSize ->
                                                        lookup "borderWidth" m
                                                        >>= expectString "borderWidth"
                                                        >>= fun borderWidth ->
                                                            optField
                                                                m
                                                                "focusRing"
                                                                Fuaran.UI.Defaults.focusRing
                                                                focusRingFromJson
                                                            >>= fun focusRing ->
                                                                optField
                                                                    m
                                                                    "accent"
                                                                    Fuaran.UI.Defaults.accent
                                                                    accentFromJson
                                                                >>= fun accent ->
                                                                    optField
                                                                        m
                                                                        "codeSyntax"
                                                                        Fuaran.UI.Defaults.codeSyntax
                                                                        codeSyntaxFromJson
                                                                    >>= fun codeSyntax ->
                                                                        optField
                                                                            m
                                                                            "controlHeight"
                                                                            Fuaran.UI.Defaults.controlHeight
                                                                            controlHeightFromJson
                                                                        >>= fun controlHeight ->
                                                                            optField
                                                                                m
                                                                                "measure"
                                                                                Fuaran.UI.Defaults.measure
                                                                                expectString
                                                                            >>= fun measure ->
                                                                                optField
                                                                                    m
                                                                                    "gutter"
                                                                                    Fuaran.UI.Defaults.gutter
                                                                                    expectString
                                                                                >>= fun gutter ->
                                                                                    optField
                                                                                        m
                                                                                        "sectionAuto"
                                                                                        Fuaran.UI.Defaults.sectionAuto
                                                                                        sectionAutoFromJson
                                                                                    >>= fun sectionAuto ->
                                                                                        lookup "tabBar" m
                                                                                        >>= tabBarFromJson "tabBar"
                                                                                        >>= fun tabBar ->
                                                                                            lookup "segmented" m
                                                                                            >>= segmentedFromJson
                                                                                                    "segmented"
                                                                                            >>= fun segmented ->
                                                                                                lookup "breakpoints" m
                                                                                                >>= breakpointsFromJson
                                                                                                        "breakpoints"
                                                                                                >>= fun breakpoints ->
                                                                                                    optField
                                                                                                        m
                                                                                                        "charts"
                                                                                                        Fuaran.UI.Defaults.charts
                                                                                                        chartsFromJson
                                                                                                    >>= fun charts ->
                                                                                                        Ok
                                                                                                            { Surfaces =
                                                                                                                surfaces
                                                                                                              Tones =
                                                                                                                tones
                                                                                                              ToneStates =
                                                                                                                toneStates
                                                                                                              Fonts =
                                                                                                                fonts
                                                                                                              Spacing =
                                                                                                                spacing
                                                                                                              FontScale =
                                                                                                                fontScale
                                                                                                              FontWeight =
                                                                                                                fontWeight
                                                                                                              LineHeight =
                                                                                                                lineHeight
                                                                                                              Radius =
                                                                                                                radius
                                                                                                              ButtonSize =
                                                                                                                buttonSize
                                                                                                              BorderWidth =
                                                                                                                borderWidth
                                                                                                              FocusRing =
                                                                                                                focusRing
                                                                                                              Accent =
                                                                                                                accent
                                                                                                              CodeSyntax =
                                                                                                                codeSyntax
                                                                                                              ControlHeight =
                                                                                                                controlHeight
                                                                                                              Measure =
                                                                                                                measure
                                                                                                              Gutter =
                                                                                                                gutter
                                                                                                              SectionAuto =
                                                                                                                sectionAuto
                                                                                                              TabBar =
                                                                                                                tabBar
                                                                                                              Segmented =
                                                                                                                segmented
                                                                                                              Breakpoints =
                                                                                                                breakpoints
                                                                                                              Charts =
                                                                                                                charts }
            | _ -> Error "root: expected object"
    with ex ->
        Error(sprintf "JSON parse failed: %s" ex.Message)

/// Phase 3179 (D80) — derive the filtered `--fuaran-*` CSS custom-property
/// overrides for a full `Theme` record and attach them as `ThemeScope` onto a
/// `Box` container (or leave non-`Box` nodes unchanged).
let scopeBox (theme: Theme) (node: Fuaran.UI.Types.Node<'Msg>) : Fuaran.UI.Types.Node<'Msg> =
    let validPairs =
        toCssVariables theme
        |> List.filter (fun (k, v) ->
            Fuaran.UI.EmissionGrammar.isFuaranCustomPropertyName k
            && Fuaran.UI.EmissionGrammar.isSafeThemeScopeValue v)

    Fuaran.UI.Fuaran.withThemeScope validPairs node

let private validThemeMap (theme: Theme) : Map<string, string> =
    toCssVariables theme
    |> List.filter (fun (k, v) ->
        v <> Fuaran.UI.EmissionGrammar.cssRefusalValue
        && Fuaran.UI.EmissionGrammar.isFuaranCustomPropertyName k
        && Fuaran.UI.EmissionGrammar.isSafeThemeScopeValue v)
    |> Map.ofList

let private defaultCssVariableMap = lazy (validThemeMap Fuaran.UI.Defaults.theme)

/// Phase 3343 — merge validated inner `Box.ThemeScope` declarations over an
/// outer lexical theme scope (inner keys override outer keys).
let mergeThemeScope (outer: Map<string, string>) (innerDecls: (string * string) list) : Map<string, string> =
    innerDecls |> List.fold (fun acc (k, v) -> Map.add k v acc) outer

/// Phase 3343 — deterministic sorted `(property, value)` declarations for an
/// active lexical `Box.ThemeScope` map. Empty when no scope is active.
let themeScopeDeclarations (scope: Map<string, string>) : (string * string) list =
    if Map.isEmpty scope then [] else Map.toList scope

/// Phase 3343 — compute deterministic `--fuaran-*` re-anchor declarations for
/// an isolated `Mount` boundary.
///
/// - When `guestTheme = Some gt`, emits the guest's validated theme tokens plus
///   `initial` for any extra ancestor `activeThemeScope` custom property outside
///   the guest theme.
/// - When `guestTheme = None` and `activeThemeScope` is empty, returns `[]` so
///   standalone mounts emit unchanged markup.
/// - When `guestTheme = None` and `activeThemeScope` is non-empty, re-anchors
///   every active key to `rootTheme` (when supplied), else `var(--fuaran-root-*,
///   <default>)` for the 191 typed tokens, else `initial` for arbitrary
///   extension `--fuaran-*` tokens.
let mountBoundaryReanchorDeclarations
    (guestTheme: Theme option)
    (rootTheme: Theme option)
    (activeThemeScope: Map<string, string>)
    : (string * string) list =
    match guestTheme with
    | Some gt ->
        let guestMap = validThemeMap gt

        let clearedAncestors =
            activeThemeScope
            |> Map.fold
                (fun acc k _ ->
                    if Map.containsKey k acc then
                        acc
                    else
                        Map.add k "initial" acc)
                guestMap

        Map.toList clearedAncestors
    | None when Map.isEmpty activeThemeScope -> []
    | None ->
        let rootMap = rootTheme |> Option.map validThemeMap |> Option.defaultValue Map.empty
        let defaults = defaultCssVariableMap.Value

        activeThemeScope
        |> Map.toList
        |> List.map (fun (k, _) ->
            match Map.tryFind k rootMap with
            | Some rootVal -> k, rootVal
            | None ->
                match Map.tryFind k defaults with
                | Some defaultVal -> k, sprintf "var(%s, %s)" (rootAnchorVarName k) defaultVal
                | None -> k, "initial")

/// Per-mount CSS `--fuaran-*` theme-scope isolation policy (Phase 3343).
[<RequireQualifiedAccess>]
type GuestThemePolicy =
    /// Default: isolate the mounted guest from ancestor `Box.ThemeScope` overrides,
    /// re-anchoring `--fuaran-*` tokens to the host/root baseline.
    | Isolate
    /// Re-anchor the mounted guest to an explicit guest `Theme`.
    | UseTheme of Theme
    /// Opt-in: emit `data-fuaran-theme-inherit="true"` and allow ancestor
    /// `Box.ThemeScope` custom properties to cascade into the guest subtree.
    | Inherit

/// Resolved mount boundary theme-isolation state (Phase 3343).
type GuestThemeResolution =
    { InheritTheme: bool
      ReanchorDecls: (string * string) list
      GuestScope: Map<string, string> }

/// Resolve a `GuestThemePolicy` against the enclosing lexical `activeThemeScope`.
let resolveGuestThemePolicy
    (policy: GuestThemePolicy)
    (rootTheme: Theme option)
    (activeThemeScope: Map<string, string>)
    : GuestThemeResolution =
    match policy with
    | GuestThemePolicy.Inherit ->
        { InheritTheme = true
          ReanchorDecls = []
          GuestScope = activeThemeScope }
    | GuestThemePolicy.UseTheme gt ->
        { InheritTheme = false
          ReanchorDecls = mountBoundaryReanchorDeclarations (Some gt) rootTheme activeThemeScope
          GuestScope = Map.empty }
    | GuestThemePolicy.Isolate ->
        { InheritTheme = false
          ReanchorDecls = mountBoundaryReanchorDeclarations None rootTheme activeThemeScope
          GuestScope = Map.empty }
