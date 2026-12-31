module Fuaran.UI.Charts

// ============================================================================
//  Phase 526 — render-time Chart → Drawing lowering (bar / line, S3).
//  Phase 637 — stacked series (bar / area) + the Area arm.
//  Phase 636 — the Scatter arm (linear numeric x-scale, point marks).
//  Phase 638 — the Pie arm (polar, cubic-approximated wedges; donut variant
//              deferred to the next wire event — see the phase file).
//  Phase 885 — `ChartStyle`: the styling surface as a LOWERING PARAMETER.
//              Every styling constant this module used to bake inline now reads
//              from a `ChartStyle` record threaded through the lowering.
//              Style is NEVER a `ChartSpec` wire field (D8).
//  Phase 875 — default chart style v2: the visible restyle. `ChartStyle.defaults`
//              MOVED (palette, axis chrome, mark geometry, title size) and the
//              `chart-lowering/*` goldens were regenerated once for the whole
//              change-set. `defaults` remains the corpus-pinned form — it is no
//              longer the pre-885 form.
//  Phase 876 — AXIS NUMBER FORMATTING: the canonical invariant formatter +
//              display-unit scaling. Ticks no longer print raw floats; see
//              "The canonical invariant number formatter" below, which is the
//              normative cross-host spec every conformant host reproduces.
//  Phase 879 — DETERMINISTIC TEXT METRICS: a pinned per-character advance-width
//              table (`TextMetrics`) that no host queries a font for. It drives
//              the four layout decisions that were previously blind — legend
//              pitch, left-margin autosize, the 30°-tilt→90°-vertical
//              escalation for category labels, and the bottom margin the tilt
//              needs — and exposes the fit predicate Phase 881's data labels
//              will gate on. See "Deterministic text metrics" below, the
//              normative cross-host spec.
//  Phase 878 — AXIS TITLES + SUBTITLE. `ChartSpec` gained `XTitle` / `YTitle` /
//              `Subtitle`, all optional and all default-ON in the sense that
//              matters: an absent axis title falls back to the capitalised
//              field name, so an axis is never nameless — which is what finally
//              retired the hardcoded `"Value"` y-hint. The y title renders
//              ROTATED in the left margin (whose autosize now reserves its
//              line); the subtitle renders muted under the title (whose line
//              the top margin reserves only when one is present). See "Axis
//              titles + the display-unit slot" at the emission site for the
//              three composition rules and the date-axis note.
//  Phase 880 — LEGEND PLACEMENT, and the default moved to the RIGHT. `ChartSpec`
//              gained an optional `LegendPosition` (`Top | Right | Bottom |
//              None`); `ChartStyle.LegendPosition` carries the default, and an
//              explicit spec value beats it. The default `Right` arm is a
//              VERTICAL COLUMN — one row per entry, width from Phase 879's
//              metrics, the plot shrinking by it — which is what structurally
//              retires the top band's overflow past ~6 entries rather than
//              patching it. The pie arm's own right-hand legend WAS this shape
//              already, so the two converged: one `legendEntries` list, one
//              emitter, one set of constants, and the pie honours the position
//              like every other arm. A single-SERIES cartesian chart still
//              draws no legend (the title names the series); a single-series
//              PIE still does, because its legend is over categories.
//  Phase 881 — SELECTIVE DATA LABELS. `ChartSpec` gained an optional
//              `DataLabels` (`Off | Ends`), absent = `Off` = the default, so
//              every pre-881 golden is byte-unchanged. `Ends` writes the value
//              at bar CAPS (a stacked bar's TOTAL only) and at LINE/AREA
//              ENDPOINTS — and nowhere else: there is deliberately no
//              all-points case, so the API cannot express a number on every
//              interior point. Values run through Phase 876's formatter, so a
//              label and a tick always agree; placement is gated by Phase
//              879's `TextMetrics.fitsBox` and SUPPRESSED on no-fit, never
//              clipped, overlapped, or moved inside a bar. No label reserves
//              space, so nothing about the layout moved.
//  Phase 903 — TWO CORRECTIONS to shipped band-axis behaviour (operator,
//              2026-08-17). (1) The category-label tilt becomes the MIDDLE RUNG
//              of a fit-driven ladder rather than the resting state: labels are
//              HORIZONTAL while every one fits its band, all rotate to
//              `LabelTiltDegrees` when any does not, and all escalate to
//              `VerticalTiltDegrees` when that no longer packs — uniform per
//              axis, never mixed. (2) A BAND axis's outside tick marks move to
//              the `n+1` band BOUNDARIES (the category-axis convention),
//              delimiting the groups; labels stay centred in their bands. Ticks
//              stay AT the value only where the axis is continuous — the y axis
//              and Scatter's numeric x. No wire change; band-arm goldens moved
//              once, across every conformant host, in one change-set.
//  Phase 882 — THE TEMPORAL X-AXIS, the second non-band x-scale after the
//              Phase-636 Scatter arm. `ChartSpec` gained an optional `XScale`
//              (`Category | Temporal`); absent is `Category`, so every pre-882
//              chart is byte-unchanged. `Temporal` is DECLARED, never inferred
//              — the language grounds the declaration against the column type
//              (FUARAN097) instead of sniffing the cell strings, because an
//              inferred axis would make the same wire tree draw differently
//              depending on where its rows came from. Dates map LINEARLY over
//              days since 1970-01-01 (proleptic Gregorian, UTC, integer
//              arithmetic this module owns — no host date type anywhere in the
//              layout path); ticks land on calendar-nice boundaries drawn from
//              a fixed ladder; the tick FORMAT follows the chosen rung's
//              nominal length at the operator's thresholds (`> 365` days ⇒
//              `yyyy`, `> 27` ⇒ `mmm yy`, else `dd mmm yy`). It takes the
//              CONTINUOUS side of Phase 903's tick split — marks at the value,
//              labels centred on them, vertical gridlines — and wires Phase
//              878's date-axis rule: a temporal axis suppresses its DEFAULT
//              x-title, never an explicit one. See "The temporal x-axis" below,
//              the normative cross-host spec.
//  2026-08-18 — THE BAND OVERFLOW RULE (operator decision). An explicit `Top` or
//              `Bottom` legend whose entries do not pack into one band row FALLS
//              BACK TO THE RIGHT-HAND COLUMN. `LegendPosition.Top`/`Bottom` now
//              read "band if it fits, column if it cannot" — the author's intent
//              (a VISIBLE legend) is honoured either way, and the wire is
//              unchanged. The column never loses information, never grows the
//              band unboundedly, and reuses shipped layout; a second row and a
//              refusal were both considered and declined. See "Legend placement"
//              at the emission site for the predicate and the alternatives.
//
//  `Chart` stays a SEMANTIC wire kind (D2). This module is the bounded layout
//  engine that turns a resolved `ChartSpec` + data rows into a canonical
//  `DrawingSpec` subtree (scales, ticks, axes, gridlines, legend, series
//  geometry) — so a chart renders as first-party inline SVG (Phase 525) on
//  every host, headless included, and a new chart type is a lowering rule +
//  fixtures rather than bespoke per-host drawing (D3).
//
//  Deterministic (R2): a fixed pixel viewBox, a `{1,2,5}·10ⁿ` nice-tick rule,
//  and round-half-up coordinate rounding to 2 dp, so the output depends only on
//  the ChartSpec + data (never on enumeration order or platform float print).
//  The F# output IS the golden the other hosts conform to (Phase 527); the
//  `chart-lowering/*` corpus fixtures pin it.
//
//  The four `TextSource`-typed spec fields — `Title`, `Subtitle`, `XTitle`,
//  `YTitle` — CARRY into the drawing and resolve at render time; they are never
//  resolved here and never dropped. The full cross-host statement, including
//  why the layout reserves space by PRESENCE and why only a `Literal` arm is
//  truncated, is `docs/CHART-LOWERING-TEXT-CONTRACT.md` (Phase 1143).
//
//  Fable-portable (FSharp.Core + Renderer.Core only; no reflection).
// ============================================================================

open Fuaran.UI.Types
open Fuaran.UI.Renderer
open Fuaran.UI.ChartExploration

// Record labels do not flow through the Types.fs abbreviations (stage 3 of the
// 692-694 swap), so DrawPoint literals build through this annotated helper.
let inline private dp (x: float) (y: float) : DrawPoint = { X = x; Y = y }

// ─── The styling surface (Phase 885) ─────────────────────────────────────────
//
// Every styling constant the lowering used to bake inline lives here, in ONE
// typed record threaded through the lowering — the `ChartLimits` precedent
// (Phase 790) applied to appearance rather than cost. Two postures follow from
// D8 and are load-bearing:
//
//   * Style is a LOWERING PARAMETER, never a `ChartSpec` wire field. A theme
//     flip, a brand palette, or a house typography choice is the host's, made
//     at render time; it must not rewrite a semantic node (D2/D6).
//   * `ChartStyle.defaults` is CORPUS-PINNED — the `chart-lowering/*` goldens,
//     and the cross-host parity they certify (R2), are its projection. Changing
//     a default value is therefore a corpus event: regenerate the goldens and
//     move every conformant host in the same change-set (Phase 875 did exactly
//     that). A host passing its own style is a deliberate act off the
//     conformance path, and its output is its own.

/// Where the chart title sits along the plot's top edge.
[<RequireQualifiedAccess>]
type ChartTitleAlignment =
    /// Flush with the plot's left edge (the shipped default).
    | Left
    /// Centred over the plot area.
    | Centre
    /// Flush with the plot's right edge.
    | Right

/// Which edge the series legend occupies — or `None`, which suppresses it.
///
/// **Consumed since Phase 880**, and now a WIRE vocabulary: the DU lives in the
/// wire layer (`Fuaran.UI.Generated`) and is re-exported here so a style can
/// name a default without the styling module owning the vocabulary. This
/// abbreviation is the same type, so `ChartLegendPosition.Right` reads the same
/// as it did when Phase 885 declared the field reserved.
///
/// Phase 885's `Left` case is retired: the left edge is the y axis's — the tick
/// column and the rotated axis title are already there — and no lowering path
/// ever consumed it, so nothing rendered changes.
type ChartLegendPosition = Fuaran.UI.Types.ChartLegendPosition

/// Whether the chart writes its values onto the picture, and where (Phase 881).
///
/// A WIRE vocabulary (`ChartSpec.DataLabels`), re-exported here so this module
/// can name it without owning it — the same shape `ChartLegendPosition` takes.
/// `Off` is the default AND what an absent field means, so a pre-881 spec draws
/// a pre-881 picture byte-for-byte.
type ChartDataLabels = Fuaran.UI.Types.ChartDataLabels

/// A chart's data-addressed annotations (Phase 1490 — §4l).
///
/// A WIRE vocabulary (`ChartSpec.Annotations`), re-exported here on the same
/// terms as the two above: this module draws them and owns neither. Absent
/// emits nothing, so a pre-1490 spec draws a pre-1490 picture byte-for-byte.
type ChartAnnotation = Fuaran.UI.Types.ChartAnnotation

/// An annotation's x address (Phase 1491 — §4l). A WIRE vocabulary
/// (`ChartAnnotation.EventMarker`'s `at`), re-exported here on the same terms as
/// the four above.
type ChartAnnotationX = Fuaran.UI.Types.ChartAnnotationX

/// A range band's address PAIR (Phase 1492 — §4l). A WIRE vocabulary
/// (`ChartAnnotation.RangeBand`'s `range`), re-exported here on the same terms
/// as the five above; the case carries the axis, so the pair and the axis it is
/// on cannot disagree.
type ChartAnnotationRange = Fuaran.UI.Types.ChartAnnotationRange

/// A heatmap's declared colour scale (Phase 2655). A WIRE vocabulary
/// (`ChartSpec.Scale`), re-exported here on the same terms as the annotations:
/// this module draws it and owns neither the type nor the ramp it is drawn in.
type ChartScale = Fuaran.UI.Types.ChartScale

/// How a value axis states its DISPLAY UNIT once a large magnitude has been
/// scaled by a power of ten (Phase 876).
///
/// The operator's doctrine: ticks stay short and comparable, and the unit is
/// stated ONCE — so the axis reads `5` `10` `15` under a single "Millions"
/// label rather than `5,000,000` on every gridline. Compact-per-tick (`12K` on
/// each tick) is the deliberate opt-out from that doctrine, never the default.
[<RequireQualifiedAccess>]
type ChartAxisUnitMode =
    /// One word in the axis-unit slot — "Thousands" / "Millions" / … (the
    /// shipped default).
    | Words
    /// The word plus the value format's unit symbol — "Millions of £". Falls
    /// back to `Words` when the spec declares no `Format.Currency`. The ticks
    /// then DROP the currency symbol: the unit is stated once, in the label.
    | WordsWithSymbol
    /// The SI prefix plus the unit symbol — "M£" (or bare "M"). Same
    /// symbol-drops-from-the-ticks rule as `WordsWithSymbol`.
    | SIAbbreviation
    /// No axis-unit label at all: every tick carries its own compact suffix
    /// (`12K`, `4M`). The opt-in mode — short ticks at the cost of repeating
    /// the unit `TargetTickCount` times.
    | CompactPerTick
    /// Never scale; every tick prints its full magnitude.
    | Off

/// The complete styling surface of a lowering: canvas, palette, ink, typography,
/// tick + axis-label geometry, series geometry, legend geometry, and the pie
/// arm's polar geometry — plus the reserved slots named in their doc comments.
type ChartStyle =
    {
        // ── Canvas (the fixed canonical drawing space) ──
        /// Drawing-space width (the viewBox width).
        Width: float
        /// Drawing-space height (the viewBox height).
        Height: float
        /// Top margin — the title + legend band.
        MarginTop: float
        /// Right margin.
        MarginRight: float
        /// Bottom margin — x-axis category labels + the x-axis title. Since
        /// Phase 879 this is the **floor**, not the value: a tilted or vertical
        /// category label needs room to fall into, so the lowering autosizes
        /// between this floor and `MarginBottomMaxShare · Height`.
        MarginBottom: float
        /// Left margin — right-aligned y-axis tick labels. Since Phase 879 this
        /// is the **floor**, not the value: the lowering autosizes between it
        /// and `MarginLeftMaxShare · Width` from the widest FORMATTED tick
        /// label, so a seven-digit tick is no longer clipped by a fixed 64 px.
        MarginLeft: float
        /// Ceiling on the autosized left margin, as a share of `Width`. A
        /// pathological tick column is truncated with a deterministic ellipsis
        /// rather than eating the plot.
        MarginLeftMaxShare: float
        /// Ceiling on the autosized bottom margin, as a share of `Height`.
        /// Same posture: category labels truncate rather than eat the plot.
        MarginBottomMaxShare: float
        /// Breathing room between an autosized margin's content and the canvas
        /// edge (or the axis title beyond it). Also absorbs the few percent by
        /// which a real font differs from the `TextMetrics` table.
        AxisLabelPadding: float

        // ── Series palette ──
        /// The categorical palette, indexed by series (or, on the Pie arm, by
        /// category) modulo its length. Series colours stay literal hex: they
        /// must stay distinct AND read on a light or a dark surface, so they
        /// cannot ink from `currentColor` the way the chrome does (D8).
        ///
        /// The shipped default is the Phase 875 validated 8-slot set — ONE hex
        /// set that clears every hard gate on BOTH surfaces, which is what D8's
        /// theme-invariance demands (a per-theme palette would make a series
        /// colour a host-theme function, and the goldens carry one hex). The
        /// ASSIGNMENT ORDER is load-bearing: the CVD and normal-vision gates are
        /// measured over ADJACENT pairs, so re-ordering the array can drop a
        /// passing set below the floor. Do not cycle or sort it.
        Palette: string[]

        // ── Surface-relative ink (Phase 536 — theme-aware chart lowering, S4) ──
        //
        // Structural + text ink is `currentColor` at a per-role opacity, so a
        // lowered chart inks from the surface's own text colour and is legible
        // on a light OR a dark surface without a CSS override (the rest of the
        // renderer already themes colour via inherited CSS — this lowering was
        // the lone place that baked literal hex). On a white surface with
        // near-black text the default opacities reproduce the pre-536 palette
        // within rounding: 0.12 ≈ `#e0e0e0` (grid), 0.66 ≈ `#555` (labels),
        // 0.8 ≈ `#333` (axis); titles ink full-strength (no opacity).
        /// The chrome's ink source — `currentColor` by default, so axes,
        /// gridlines and labels inherit the surface's own text colour.
        Ink: string
        /// Per-role opacity for the axis spines.
        AxisOpacity: float
        /// Per-role opacity for the gridlines.
        GridOpacity: float
        /// Per-role opacity for tick / category / legend text.
        LabelOpacity: float
        /// Stroke width of the axis spines.
        AxisStrokeWidth: float
        /// Stroke width of the gridlines.
        GridStrokeWidth: float
        /// Stroke width of a series line (Line, and an Area band's edge).
        SeriesStrokeWidth: float

        // ── Typography ──
        /// The chart's own font stack — carried in the wire (Phase 528.1), so a
        /// lowered chart is self-contained + legible on every host without
        /// host CSS.
        FontFamily: string
        /// Font size of tick labels, category labels, axis titles and legend text.
        TickFontSize: float
        /// Font size of the visible chart title.
        TitleFontSize: float
        /// A line's height as a multiple of its font size (Phase 879) — the
        /// vertical half of the `TextMetrics` estimate, used for the tilt
        /// escalation's along-axis footprint and for `TextMetrics.fitsBox`.
        TextLineHeightFactor: float
        /// Where the chart title sits along the plot's top edge.
        TitleAlignment: ChartTitleAlignment
        /// Baseline y of the visible chart title.
        TitleBaselineY: float
        /// Phase 2777 (D87) — the most lines a `Literal` title is WRAPPED to,
        /// at word boundaries, within the plot's width; the last line is
        /// truncated when the words run past it. `1` (the shipped default) is
        /// the pre-2777 title: one line, never wrapped and never bounded. The
        /// lines past the first sit `TitleFontSize` line heights below
        /// `TitleBaselineY`, inside the space a style with more than one line
        /// reserves above the subtitle and the legend: the reservation is the
        /// style's, never the text's (the text contract's clause 3).
        TitleMaxLines: int
        /// Font size of the subtitle (Phase 878). Deliberately BELOW
        /// `TitleFontSize` — the subtitle is a qualifier on the title, and a
        /// qualifier set at the same size competes with what it qualifies.
        SubtitleFontSize: float
        /// Baseline y of the subtitle — directly under the title, and sharing
        /// its `TitleAlignment`, so the two read as one block.
        SubtitleBaselineY: float

        // ── Ticks + axis labels ──
        /// Target number of y-axis ticks the `{1,2,5}·10ⁿ` nice-tick rule aims
        /// for (the gridline count follows).
        TargetTickCount: float
        /// Gap between the y-axis spine and the right edge of a tick label.
        /// Clears `TickMarkLength` — the tick mark occupies the first stretch of
        /// that gap — so widening the mark without widening this crowds the
        /// number column into it.
        TickLabelGap: float
        /// Length of the small OUTSIDE tick marks on both axes (Phase 875):
        /// y-axis marks run left from the spine, x-axis marks run down from it,
        /// so neither eats plot area. Inked at axis strength, one per y tick and
        /// — since Phase 903 — one per BAND BOUNDARY on a category axis (`n+1`
        /// for `n` bands, delimiting the groups rather than pointing at their
        /// centres), or one per x tick on the Scatter arm, whose x is a
        /// continuous value axis. `0.0` suppresses them.
        TickMarkLength: float
        /// Baseline nudge that optically centres a tick label on its gridline.
        TickLabelBaselineDy: float
        /// Drop from the x-axis spine to the category / x-tick label baseline.
        CategoryLabelOffsetY: float
        /// The MAGNITUDE of the MIDDLE RUNG of the band-arm category-label
        /// angle ladder (Phase 879; the ladder itself Phase 903), in degrees.
        /// The ladder is fit-driven and UNIFORM per axis: labels are horizontal
        /// while every one of them fits its band, all rotate to this angle when
        /// any does not, and all escalate to `VerticalTiltDegrees` when this
        /// angle no longer packs into the band pitch either. (Phase 879 read the
        /// tilt as the resting state; the operator's 2026-08-17 correction makes
        /// it the middle rung.) The lowering emits `DrawStyle.Rotation = -tilt`:
        /// `Rotation` is clockwise (SVG's convention), and the tilt has to be
        /// COUNTER-clockwise so the text falls AWAY from the axis rather than
        /// climbing into the plot. `0.0` opts out of rotation entirely — labels
        /// stay horizontal and `Middle`-anchored at every label length, and no
        /// escalation is considered.
        LabelTiltDegrees: float
        /// The terminal rung of the ladder (Phase 879). At 90° a label
        /// occupies one line-height along the axis whatever its length, so a
        /// vertical axis packs at any category count. Emitted with the same
        /// negative sign as the tilt, so the text reads bottom-up — the
        /// convention the y-axis title already uses.
        VerticalTiltDegrees: float
        // ── Display units (Phase 876) ──
        /// How the value axis states its display unit once scaling applies.
        AxisUnitMode: ChartAxisUnitMode
        /// The smallest unit exponent that TRIGGERS display-unit scaling — the
        /// operator's `unit > 3` gate, expressed as the first admissible unit.
        /// At the shipped default (`6`) scaling begins at MILLIONS, so a
        /// thousands-range axis still reads `12,500` in full; a host that wants
        /// thousands scaling sets `3` and gets `12.5` under a "Thousands"
        /// label. `CompactPerTick` is exempt — repeating a suffix per tick is
        /// only worth doing from thousands up, so it gates at `3` regardless.
        /// The admissible exponents are the prefix table's own: 3, 6, 9, 12, 15.
        DisplayUnitMinExponent: int

        /// Distance from the canvas bottom to the x-axis title's baseline.
        AxisTitleBottomOffset: float
        /// x of the DISPLAY-UNIT slot (left-anchored, above the plot). Since
        /// Phase 878 this slot carries the Phase-876 unit label and nothing
        /// else — the y axis's NAME moved to the rotated left-margin title.
        AxisTitleLeftX: float
        /// Rise from the plot's top edge to the display-unit slot's baseline.
        AxisTitleTopOffset: float
        /// x of the ROTATED y-axis title's baseline, measured from the canvas
        /// LEFT EDGE (Phase 878) — not from the autosized margin, so the title
        /// does not slide about as tick widths change. A rotated-by
        /// `-YAxisTitleDegrees` label's ascenders extend LEFT of its baseline,
        /// which is why this sits near the outer edge of the reserved band
        /// rather than at it.
        YAxisTitleOffsetX: float
        /// The MAGNITUDE of the y-axis title's rotation, in degrees
        /// (Phase 878). Emitted as `DrawStyle.Rotation = -YAxisTitleDegrees`:
        /// `Rotation` is clockwise (SVG's convention), so the negative angle
        /// reads BOTTOM-UP — the conventional treatment, and the same sign
        /// convention `VerticalTiltDegrees` already uses. `0.0` leaves the
        /// title horizontal.
        YAxisTitleDegrees: float

        // ── Series geometry ──
        /// Share of a category band the bar group occupies (the rest is air).
        BarGroupWidthFraction: float
        /// Share of its own slot a single bar occupies (the rest separates
        /// neighbouring bars).
        BarWidthFraction: float
        /// Hard pixel ceiling on a single bar's thickness (Phase 875). The bar
        /// takes the MIN of its band share and this cap, and is then centred in
        /// its slot — so a chart with three categories gets three bars with air
        /// around them rather than three slabs. Uncapped band-share alone made
        /// bar thickness a function of category COUNT, which carries no meaning.
        /// `infinity` restores the pre-875 uncapped behaviour.
        BarMaxThickness: float
        /// GEOMETRIC gap between consecutive segments of a stacked bar
        /// (Phase 875) — the segment is shortened on the side facing the next
        /// segment, so the separation is absence of ink, not a surface-coloured
        /// stroke. A stroke would need to know the surface colour and would
        /// therefore stop being theme-invariant; a gap never does. The topmost
        /// segment keeps its full height, so the stack total stays honest.
        StackSegmentGap: float
        /// GEOMETRIC angular padding between pie wedges, in DEGREES
        /// (Phase 875) — half is taken from each end of every wedge's sweep, for
        /// the same reason `StackSegmentGap` is a gap rather than a stroke. A
        /// wedge whose sweep is narrower than the padding is dropped rather than
        /// inverted. A lone full-circle category is unaffected.
        WedgeGapDegrees: float
        /// Opacity of an area band's translucent fill. The gridlines stay
        /// legible through the band; the full-strength Polyline edge on top
        /// carries the categorical colour at full contrast. Phase 875 dropped
        /// this to a wash: at 0.35 two overlaid bands read as a third colour and
        /// the chrome beneath them disappears.
        AreaFillOpacity: float
        /// Radius of a Scatter point mark.
        ScatterPointRadius: float

        // ── Legend geometry (Phase 880 — ONE legend, four placements) ──
        //
        // Both shapes are here because both are reachable from any arm: a
        // horizontal BAND (the `Top` / `Bottom` arms — Phase 879's per-entry
        // pitch) and a vertical COLUMN (`Right`, the default — one row per
        // entry, the plot shrinking by the column's width). The pie arm draws
        // through exactly these fields too since Phase 880; its own
        // `PieLegend*` constants are retired.
        /// Which edge the legend occupies when the `ChartSpec` does not say —
        /// the DEFAULT, not the answer. An explicit `ChartSpec.LegendPosition`
        /// beats it (Phase 880), because WHERE the legend goes is the author's
        /// meaning where the geometry below is the host's.
        LegendPosition: ChartLegendPosition
        /// BAND arms only. Horizontal padding after a legend entry's label,
        /// before the next entry's swatch (Phase 879). The pitch itself is no
        /// constant: an entry occupies `LegendLabelOffsetX + the estimated
        /// width of its own name + LegendEntryGap`, so a 30-character name
        /// pushes its neighbour along instead of being written over by it.
        /// (The retired `LegendPitchX` was a flat 100 px, which collided on any
        /// name past ~12 characters.)
        LegendEntryGap: float
        /// BAND arms only. Top y of a legend swatch in the TOP band, measured
        /// from the canvas top. The `Bottom` band mirrors it from the canvas
        /// bottom via `LegendLabelBaselineDy`, so it needs no second constant.
        LegendSwatchY: float
        /// Side length of a (square) legend swatch.
        LegendSwatchSize: float
        /// Corner radius of a legend swatch.
        LegendSwatchCornerRadius: float
        /// Gap from a swatch's left edge to its label's left edge.
        LegendLabelOffsetX: float
        /// BAND arms only. Baseline y of a legend label in the TOP band.
        LegendLabelBaselineY: float
        /// COLUMN arms only. Vertical pitch between legend rows.
        LegendRowPitchY: float
        /// COLUMN arms only (and the `Bottom` band). Baseline nudge from a
        /// legend row's TOP to its label's baseline — the relation that lets a
        /// row be placed by its top edge and still read as one line.
        LegendLabelBaselineDy: float
        /// COLUMN arms only. Gap between the plot's edge and the legend
        /// column's swatches. The column's own trailing clearance to the canvas
        /// edge is `MarginRight`, which is what it always was.
        LegendColumnGap: float
        /// Ceiling on the legend column's width, as a share of `Width`. Same
        /// posture as the margin autosizes: a pathological series name is
        /// truncated with the deterministic ellipsis rather than allowed to eat
        /// the plot. The column is otherwise sized from the widest name.
        LegendColumnMaxShare: float

        // ── Data-label geometry (Phase 881 — the `Ends` placements) ──
        //
        // The wire says WHETHER values are written onto the picture; these four
        // say what that looks like and, through the fit gate, whether a given
        // label survives. NONE of them feed a margin: a data label never makes
        // the plot smaller, it either fits the room the picture already has or
        // it is suppressed. That is what keeps `Off` byte-identical to the
        // pre-881 layout rather than merely visually similar.
        /// Font size of a data label. Deliberately a field of its own rather
        /// than `TickFontSize`: a tick sits OUTSIDE the plot in a column of its
        /// own, where a data label sits INSIDE it competing with the mark it
        /// describes, so it is set one step smaller — subordinate to the shape,
        /// which is what the reader is looking at first.
        DataLabelFontSize: float
        /// Clearance between a bar's cap and the nearest ink of its label, in
        /// BOTH directions — above a positive cap, below a negative one. One
        /// constant, so the two placements are exact mirrors.
        DataLabelOffsetY: float
        /// Clearance a label must keep from the plot edge, and half the
        /// clearance it keeps from its neighbour's label. Feeds the fit gate
        /// only; a label that cannot hold it is suppressed rather than moved.
        DataLabelPadding: float
        /// Gap from a line/area endpoint to the left edge of its label.
        DataLabelEndOffsetX: float
        /// Rise from a line/area endpoint to its label's baseline — the nudge
        /// that takes the text off the line it belongs to.
        DataLabelEndNudgeY: float

        // ── Annotation ink + geometry (Phase 1490 — §4l) ──
        //
        // §4l's "never geometry, never style" prohibition has two halves with
        // two owners, and this is the second: an annotation carries an ADDRESS
        // and a LABEL, and every pixel and every drop of ink it draws with comes
        // from here. That is what makes a data-addressed annotation survive a
        // theme flip and a restyle where a placed overlay does not — and it is
        // why these constants are corpus-pinned like every other default.
        //
        // The LABEL constants are named for the FAMILY, not for the reference
        // line, deliberately: the event marker and the range band label under
        // exactly the same rule (carried `TextSource`, fit-gated, suppressed on
        // no-fit), so one set of constants serves all three and a later member
        // adds only its own INK.
        /// Stroke width of a reference line. Between `GridStrokeWidth` and
        /// `SeriesStrokeWidth`: an annotation is more than chrome and less than
        /// data, and its weight says so.
        ReferenceStrokeWidth: float
        /// Per-role opacity for a reference line's ink (`ChartStyle.Ink`, D8).
        /// Well above `GridOpacity` — a threshold a reader is meant to see —
        /// and below `AxisOpacity`, because it is not a boundary of the space.
        ReferenceOpacity: float
        /// Stroke width of an event marker's vertical line (Phase 1491). Only
        /// the INK is new: the marker's LABEL takes the family constants below,
        /// which is what Phase 1490 named them for the family to buy.
        EventStrokeWidth: float
        /// Per-role opacity for an event marker's ink (`ChartStyle.Ink`, D8).
        EventOpacity: float
        /// Per-role opacity for a range band's FILL (Phase 1492). A fill and not
        /// a stroke: the band has no edge of its own, because an edge would read
        /// as two reference lines and the family already has one spelling for
        /// that.
        ///
        /// It is the LOWEST opacity in the record — below `GridOpacity` — and
        /// that is the point rather than timidity. Every other role inks a
        /// HAIRLINE or a glyph; this one inks an AREA, often most of the plot,
        /// and area at a line's opacity competes with the marks drawn over it.
        /// A band is a tint of the surface saying "this region", not a fill
        /// saying "this value".
        BandOpacity: float
        /// Font size of an annotation's label. One step below `TickFontSize`,
        /// on `DataLabelFontSize`'s reasoning: a tick sits outside the plot in
        /// a column of its own, an annotation label sits INSIDE it beside the
        /// mark it names.
        AnnotationLabelFontSize: float
        /// Inset from the plot's LEFT edge to an annotation label's left edge.
        /// Left, not right: the right edge is where Phase 881's series-endpoint
        /// labels live, and two label families sharing one corner would collide
        /// on exactly the charts that carry both.
        AnnotationLabelOffsetX: float
        /// Rise from an annotation's line to its label's baseline — the nudge
        /// that takes the text off the line it belongs to.
        AnnotationLabelNudgeY: float
        /// Clearance an annotation label must keep from the plot edge. Feeds
        /// the fit gate only; a label that cannot hold it is SUPPRESSED, never
        /// moved and never clipped (Phase 881's rule).
        AnnotationLabelPadding: float

        // ── Pie geometry (the polar arm) ──
        /// Wedge radius.
        PieRadius: float

        // ── Status triple (reserved) ──
        //
        // A semantic triple DISTINCT from the categorical series palette: it
        // encodes meaning (good / bad / neutral), not identity, so it must not
        // be drawn from the palette's rotation. Reserved here for the variance
        // and waterfall arms; **no shipped lowering path reads these three
        // fields**, and a host setting them changes nothing today.
        /// Reserved — favourable variance / gain.
        PositiveColour: string
        /// Reserved — adverse variance / loss.
        NegativeColour: string
        /// Reserved — no-change / baseline.
        NeutralColour: string

        // ── Heatmap ramps (Phase 2655) ──
        //
        // A `Heatmap` cell's colour is its value BINNED onto a ramp: one bin per
        // stop, so the stop count IS the declared bin count and the bytes are
        // stable across hosts (no interpolated colour, no float-to-hex rounding
        // a second host could do differently). The author declares the SCALE
        // (`ChartSpec.Scale`: sequential or diverging) and never a colour — the
        // "Gap 6" ruling. Both ramps are literal hex for D8's reason (one hex set
        // serves both surfaces) and both are GATED at install
        // (`ChartPalette.validateRamp`): adjacent stops clear the step floors
        // under full and simulated colour vision, and every stop clears the
        // small-text contrast floor against `RampLabelInk`.
        /// The sequential ramp, light to dark, from a near-surface tint toward
        /// the categorical primary. Index 0 is the lowest bin.
        SequentialRamp: string[]
        /// The diverging ramp, low hue through a light neutral centre to the
        /// high hue. An ODD count: the centre stop is the midpoint's bin.
        DivergingRamp: string[]
        /// The literal ink a cell's value label is drawn in. Literal rather than
        /// `currentColor` because the label sits on the CELL's fill, not on the
        /// surface — the gate proves every stop carries it.
        RampLabelInk: string
        /// GEOMETRIC gap between neighbouring heatmap cells — absence of ink,
        /// for `StackSegmentGap`'s reason (a separating stroke would have to know
        /// the surface colour).
        HeatmapCellGap: float
        /// Phase 2809 (D38) — the side of a WITHHELD value's placeholder: an
        /// outlined, unfilled square centred on the value axis's zero line. A
        /// fixed size on purpose: a height that followed anything would read as
        /// a value the data did not state.
        WithheldMarkSize: float
        /// Phase 2654 (D39) — the smallest radius a SIZED Scatter point takes
        /// (`ChartSpec.SizeField`): a floor, so a small value still draws a
        /// visible point.
        ScatterMinRadius: float
        /// Phase 2654 (D39) — the radius of the largest size drawn. Above the
        /// floor a point's AREA is proportional to its size value, which is
        /// what a reader compares when they compare bubbles.
        ScatterMaxRadius: float
        /// Phase 2654 (D39) — the width of an interval's end caps, on the error
        /// bar a `Bar` or a `Scatter` point carries.
        IntervalCapWidth: float
        /// Phase 2654 (D39) — the fill opacity of an interval BAND on a `Line`
        /// or an `Area`: a wash under the series, below `AreaFillOpacity`'s
        /// own role as the series fill.
        IntervalBandOpacity: float

        // ── Series roles (Phase 3126) ──
        //
        // A role is said in words wherever the series is named; these are how it
        // also looks. The chart's wire carries the role alone.
        /// The dash of a `Forecast` line: lengths of ink and of gap, in turn. A
        /// line's ends are round, so each dash is longer than its length by the
        /// stroke's width and each gap shorter by as much.
        ForecastDash: float list
        /// The opacity of a `Forecast` bar, and the share of an area's own fill
        /// opacity a `Forecast` area takes. No stroke is added.
        ForecastOpacity: float
        /// The opacity of a `Comparison` mark, on the same terms, its line included.
        ComparisonOpacity: float
        /// Phase 3126 — the rows a `Top` or `Bottom` legend may take when its names
        /// say a role or an axis, before it falls back to the column.
        LegendBandMaxRows: int
        /// A `Donut`'s hole as a share of `PieRadius`, where the chart states none
        /// (Phase 3127, D91).
        DonutInnerRatio: float
        /// The type size of the total written in a `Donut`'s hole (Phase 3127); its
        /// label is written at `TickFontSize`.
        CentreValueFontSize: float
        /// The space between two bars of a `Histogram` (Phase 3127): enough to part
        /// them, too little to read as a gap in the scale.
        HistogramBarGap: float
        /// The opacity of the line that joins a name to its series' last point where
        /// the name was moved away from it (Phase 3127).
        SeriesEndLeaderOpacity: float
    }

/// Phase 2777 (D87) — the layout a chart is lowered for: the canvas and type
/// sizes it is drawn at, chosen for the width of the column it is read in.
/// Like `ChartStyle` it is a LOWERING PARAMETER and never a wire field: a
/// document says what the chart shows, and the host says how wide it is.
[<RequireQualifiedAccess>]
type ChartLayout =
    /// The shipped canvas, `ChartStyle.defaults`: 640 by 400.
    | Wide
    /// The narrow-column canvas, `ChartStyle.compact`: 320 by 320, the legend
    /// above the plot, fewer ticks with per-tick unit suffixes, and a title
    /// wrapped to two lines.
    | Compact

/// Phase 2777 (D87) — choosing a layout for a column.
[<RequireQualifiedAccess>]
module ChartLayout =
    /// The ONE threshold, in CSS pixels: a chart whose container is narrower
    /// than this is drawn `Compact`, and one at least this wide `Wide`. The
    /// client renderer measures against it, and the reference stylesheet's
    /// container query (`@container fuaran-chart (width < 480px)` in
    /// `fuaran-mechanics.css`) states the same number, which a test pins.
    let compactBreakpoint: float = 480.0

    /// The layout for a container `width` CSS pixels wide.
    let ofWidth (width: float) : ChartLayout =
        if width < compactBreakpoint then
            ChartLayout.Compact
        else
            ChartLayout.Wide

    /// The layout's name in markup (`fuaran-chart-layout-<name>`) and in the
    /// `compact` corpus family's input (`"layout"`).
    let name (layout: ChartLayout) : string =
        match layout with
        | ChartLayout.Wide -> "wide"
        | ChartLayout.Compact -> "compact"

module ChartStyle =
    /// A theme colour as the literal the lowering draws: a `#rrggbb` hex is
    /// itself, any other form its CSS projection (the defaults are all hex).
    let private colourOf (color: ColorVar) : string =
        match color with
        | ColorVar.Hex h -> h
        | other -> Theme.colorVarToCss other

    /// The shipped default style — **corpus-pinned**. The `chart-lowering/*`
    /// goldens are this record's projection, and every conformant host
    /// reproduces it, so changing a value here is a corpus event: regenerate the
    /// fixtures and move the other hosts in the same change-set. Phase 875 is
    /// the restyle that did so; Phase 885 is where the fields came from.
    let defaults: ChartStyle =
        { Width = 640.0
          Height = 400.0
          MarginTop = 64.0
          MarginRight = 28.0
          MarginBottom = 56.0
          MarginLeft = 64.0
          // The autosize ceilings (Phase 879). 30 % / 35 % leave the plot the
          // clear majority of the canvas in the worst case, and a chart whose
          // labels want more than that has a data problem the layout should
          // report by truncating, not absorb by shrinking the picture.
          MarginLeftMaxShare = 0.3
          MarginBottomMaxShare = 0.35
          AxisLabelPadding = 6.0
          // Phase 875 palette v2 — 8 slots, fixed assignment order, validated on
          // both surfaces. Since Phase 2482 its one definition is
          // `Defaults.chartSeriesHex` (where the validation record now sits), so
          // the theme's default chart tokens and this corpus-pinned lowering
          // default are one list rather than two kept in step. A host-installed
          // theme palette replaces it through `installChartStyleFromTheme`,
          // never by editing this value.
          Palette = Array.ofList Defaults.chartSeriesHex
          Ink = "currentColor"
          AxisOpacity = 0.8
          GridOpacity = 0.12
          LabelOpacity = 0.66
          AxisStrokeWidth = 1.0
          GridStrokeWidth = 1.0
          SeriesStrokeWidth = 2.0
          FontFamily = "system-ui, -apple-system, 'Segoe UI', Roboto, sans-serif"
          TickFontSize = 13.0
          TitleFontSize = 18.0
          TextLineHeightFactor = 1.2
          TitleAlignment = ChartTitleAlignment.Left
          TitleBaselineY = 22.0
          TitleMaxLines = 1
          SubtitleFontSize = 13.0
          SubtitleBaselineY = 38.0
          TargetTickCount = 5.0
          TickLabelGap = 12.0
          TickMarkLength = 5.0
          TickLabelBaselineDy = 4.0
          CategoryLabelOffsetY = 20.0
          LabelTiltDegrees = 30.0
          VerticalTiltDegrees = 90.0
          AxisUnitMode = ChartAxisUnitMode.Words
          DisplayUnitMinExponent = 6
          AxisTitleBottomOffset = 12.0
          AxisTitleLeftX = 8.0
          AxisTitleTopOffset = 12.0
          YAxisTitleOffsetX = 18.0
          YAxisTitleDegrees = 90.0
          BarGroupWidthFraction = 0.7
          BarWidthFraction = 0.9
          BarMaxThickness = 28.0
          StackSegmentGap = 2.0
          WedgeGapDegrees = 0.75
          AreaFillOpacity = 0.12
          ScatterPointRadius = 4.0
          LegendPosition = ChartLegendPosition.Right
          LegendEntryGap = 24.0
          LegendSwatchY = 34.0
          LegendSwatchSize = 10.0
          LegendSwatchCornerRadius = 2.0
          LegendLabelOffsetX = 15.0
          LegendLabelBaselineY = 43.0
          // The column arm's row geometry (Phase 880) — the retired
          // `PieLegendPitchY` / `PieLegendLabelBaselineDy` values, kept
          // unchanged and promoted to serve every arm: the pie legend was
          // already the vertical right-hand shape this phase generalises, so
          // adopting its numbers is what keeps the pie goldens honest rather
          // than restyled by a layout change.
          LegendRowPitchY = 20.0
          LegendLabelBaselineDy = 9.0
          LegendColumnGap = 16.0
          LegendColumnMaxShare = 0.3
          // Phase 881 — one point below `TickFontSize`, and four small
          // clearances. None of them is corpus-visible until a spec asks for
          // `Ends`, because `Off` emits no label at all.
          DataLabelFontSize = 12.0
          DataLabelOffsetY = 5.0
          DataLabelPadding = 2.0
          DataLabelEndOffsetX = 6.0
          DataLabelEndNudgeY = 5.0
          // Phase 1490 — the annotation family's ink and label geometry. None
          // of it is corpus-visible until a spec declares an annotation, because
          // an absent slot emits nothing at all; the six defaults nonetheless
          // move the shipped style record, which is a CORPUS EVENT for every
          // conformant host (each reproduces this record exactly) even though no
          // pre-1490 golden's bytes change. The four label constants match their
          // Phase-881 data-label counterparts by VALUE rather than by reference:
          // an annotation label and a data label are the same size of thing in
          // the same space, and a host that restyles one should not be forced to
          // restyle the other.
          ReferenceStrokeWidth = 1.5
          ReferenceOpacity = 0.55
          // Phase 1491 — the event marker's ink, matching the reference line's
          // by VALUE rather than by reference. The two are the same weight of
          // statement across the two axes, so they should read alike; separate
          // constants because a host that wanted to distinguish them (a dashed
          // event line, say, once a dash vocabulary exists) must be able to
          // without moving the horizontal one. Adding these two moves the
          // shipped style record, which is a CORPUS EVENT for every conformant
          // host even though no pre-1491 golden's bytes change.
          EventStrokeWidth = 1.5
          EventOpacity = 0.55
          // Phase 1492 — the range band's ink. `Ink` is `currentColor` (Phase
          // 536), so the tint is the SURFACE'S OWN text colour at this opacity
          // and is theme-aware by construction rather than by a second hex: on
          // the light surface (#fcfcfb, near-black text) 0.08 composites to
          // ≈ #eaeae9, and on the dark one (#1a1a19, near-white text) to
          // ≈ #2c2c2b. Both are a clear step from their ground and both are
          // LIGHTER than the 0.12 gridline over them, which is the ordering the
          // picture needs: chrome reads through the band, and the band never
          // reads as a mark.
          //
          // That symmetry is why Phase 875's lightness-band gate has nothing to
          // measure here. The gate ranges over the categorical palette, whose
          // eight hexes must sit in the INTERSECTION of two lightness bands
          // because one hex set serves both themes; a `currentColor` tint has no
          // hex to place in a band — it is a fixed contrast RATIO to whatever
          // ground it lands on, which is the property the gate exists to buy.
          // Both composites are recorded above so the claim is checkable rather
          // than asserted.
          BandOpacity = 0.08
          AnnotationLabelFontSize = 12.0
          AnnotationLabelOffsetX = 6.0
          AnnotationLabelNudgeY = 5.0
          AnnotationLabelPadding = 2.0
          PieRadius = 130.0
          // Refreshed by Phase 875 alongside the palette: these three were the
          // only survivors of the retired 2008 set, and leaving unvalidated
          // hexes here would hand the variance/waterfall arm a palette that
          // already failed its gates. They are drawn from the SAME validated
          // set the categorical slots come from, but they are not slots — the
          // rotation must never reach them (they encode meaning, not identity).
          // The reserved status triple's one definition is `Defaults.charts`
          // (Phase 2482), for the same reason as the palette.
          PositiveColour = colourOf Defaults.charts.Positive
          NegativeColour = colourOf Defaults.charts.Negative
          NeutralColour = colourOf Defaults.charts.Neutral
          // Phase 2655 — the heatmap ramps, generated in OKLab along the hue of
          // the categorical primary (`#1a86ac`) and, for the diverging high
          // side, its validated neighbour (`#bf831c`): lightness falls in equal
          // steps from a near-surface tint (L 0.955) to L 0.62 — the darkest a
          // stop may go and still carry the dark label tone at 4.5:1. Worst
          // adjacent step: sequential 8.3 normal / 7.7 simulated, diverging
          // 11.3 / 10.3; worst label contrast 4.67:1 (`ChartPalette.validateRamp`
          // floors 6 / 6 / 4.5). Five sequential bins, seven diverging.
          SequentialRamp = [| "#e8f2f7"; "#bcdae8"; "#8ec2da"; "#5caacb"; "#2c92b9" |]
          DivergingRamp =
            [| "#2c92b9"
               "#7ab2cc"
               "#b9d2df"
               "#f2f2f0"
               "#ddcbb2"
               "#c9a26c"
               "#b47803" |]
          RampLabelInk = "#1a1a19"
          HeatmapCellGap = 2.0
          WithheldMarkSize = 8.0
          ScatterMinRadius = 2.0
          ScatterMaxRadius = 16.0
          IntervalCapWidth = 8.0
          IntervalBandOpacity = 0.2
          ForecastDash = [ 6.0; 6.0 ]
          ForecastOpacity = 0.5
          ComparisonOpacity = 0.5
          LegendBandMaxRows = 3
          DonutInnerRatio = 0.6
          CentreValueFontSize = 24.0
          HistogramBarGap = 1.0
          SeriesEndLeaderOpacity = 0.6 }

    /// Phase 2777 (D87) — the compact layout over `style`: the canvas, margins,
    /// type sizes, title block, tick count, unit mode and legend placement of a
    /// chart read in a column narrower than `ChartLayout.compactBreakpoint`.
    /// Everything else — palette, ink, opacities, ramps, mark geometry — is
    /// `style`'s own, so a host's installed theme reaches both layouts alike.
    ///
    /// The canvas is 320 units wide so that at a 320-pixel column one unit is
    /// one pixel, and every type size is at least 12: no chart text renders
    /// below 12 px from a 320-pixel column up. The title block reserves two
    /// title lines (`TitleMaxLines`), and the subtitle, the top legend row and
    /// the top margin sit below the second the way the default places them
    /// below the first. The right margin keeps the default's 28: a label
    /// centred on the last x tick needs half its width beyond the plot, and
    /// 12 left "04 Jan 26" running off the canvas.
    let compactOf (style: ChartStyle) : ChartStyle =
        { style with
            Width = 320.0
            Height = 320.0
            MarginTop = 79.0
            MarginRight = 28.0
            MarginBottom = 48.0
            MarginLeft = 48.0
            TickFontSize = 12.0
            TitleFontSize = 16.0
            TitleBaselineY = 18.0
            TitleMaxLines = 2
            SubtitleFontSize = 12.0
            SubtitleBaselineY = 53.0
            TargetTickCount = 3.0
            TickLabelGap = 8.0
            AxisUnitMode = ChartAxisUnitMode.CompactPerTick
            LegendPosition = ChartLegendPosition.Top
            LegendEntryGap = 16.0
            LegendSwatchY = 49.0
            LegendLabelBaselineY = 58.0
            LegendColumnGap = 12.0
            DataLabelFontSize = 12.0
            AnnotationLabelFontSize = 12.0
            CentreValueFontSize = 18.0
            PieRadius = 88.0 }

    /// `compactOf ChartStyle.defaults` — the corpus-pinned compact layout the
    /// `chart-lowering/compact/` goldens are the projection of.
    let compact: ChartStyle = compactOf defaults

    // The last style `forLayout` derived a compact style from, and the result:
    // the client's lowering memo holds a style by identity, so the same base
    // must give the same compact record, not an equal copy, or every render
    // would miss. One slot, since a page has one installed style.
    let mutable private lastCompact: (ChartStyle * ChartStyle) option = None

    /// The style `layout` lowers under, over the host's `style`: `style` itself
    /// for `Wide`, `compactOf style` for `Compact`.
    let forLayout (layout: ChartLayout) (style: ChartStyle) : ChartStyle =
        match layout with
        | ChartLayout.Wide -> style
        | ChartLayout.Compact ->
            match lastCompact with
            | Some(source, derived) when obj.ReferenceEquals(source, style) -> derived
            | _ when obj.ReferenceEquals(style, defaults) -> compact
            | _ ->
                let derived = compactOf style
                lastCompact <- Some(style, derived)
                derived

    /// Phase 2655 — measure a style's heatmap ramps against the ramp gate
    /// (`ChartPalette.validateRamp`). `[]` is a pass; each finding names the
    /// ramp and the stop or stop pair.
    let rampFindings (style: ChartStyle) : ChartPalette.PaletteFinding list =
        ChartPalette.validateRamp "sequential" false (List.ofArray style.SequentialRamp) style.RampLabelInk
        @ ChartPalette.validateRamp "diverging" true (List.ofArray style.DivergingRamp) style.RampLabelInk

/// Series index (or, on the Pie arm, category index) → colour. An empty palette
/// inks series from the surface colour rather than failing — a style is host
/// input, and a degenerate one must still lower.
let private colourFor (style: ChartStyle) (i: int) : string =
    if style.Palette.Length = 0 then
        style.Ink
    else
        style.Palette.[i % style.Palette.Length]

// ─── Deterministic numeric helpers ───────────────────────────────────────────

module Decades = Fuaran.UI.DrawingScales.Decades

/// A "nice" number ≥ (or ≤, when not rounding) the magnitude of `x` — the
/// classic {1,2,5}·10ⁿ selection used for axis ticks.
let private niceNum (x: float) (roundIt: bool) : float =
    if x <= 0.0 then
        0.0
    else
        let magnitude = Decades.pow10 (Decades.decadeOf x)
        let f = x / magnitude

        let nf =
            if roundIt then
                if f < 1.5 then 1.0
                elif f < 3.0 then 2.0
                elif f < 7.0 then 5.0
                else 10.0
            else if f <= 1.0 then
                1.0
            elif f <= 2.0 then
                2.0
            elif f <= 5.0 then
                5.0
            else
                10.0

        nf * magnitude

/// A nice value domain + its TICK STEP + its tick values for `[lo, hi]`,
/// targeting `targetTicks` ticks (`ChartStyle.TargetTickCount`). The step is
/// returned because the axis's decimal precision is derived from it
/// (Phase 876) — precision follows the axis, not the data.
let private niceDomain (targetTicks: float) (lo: float) (hi: float) : float * float * float * float list =
    let hi = if hi = lo then lo + 1.0 else hi
    let range = niceNum (hi - lo) false
    let step = niceNum (range / (targetTicks - 1.0)) true
    let niceLo = floor (lo / step) * step
    let niceHi = ceil (hi / step) * step
    // Enumerate ticks by integer count (float accumulation would drift).
    let first = System.Math.Round(niceLo / step)
    let count = int (System.Math.Round((niceHi - niceLo) / step))

    let ticks = [ for i in 0..count -> (first + float i) * step ]

    niceLo, niceHi, step, ticks

// ─── Deterministic text metrics (Phase 879) ──────────────────────────────────
//
// The normative table and its functions live in `Fuaran.UI.TextMetrics`, moved
// there by Phase 3195 (D83) so the 3D projection measures a label with the same
// table. Every `TextMetrics.*` below resolves to that module.

// ─── The canonical invariant number formatter (Phase 876) ────────────────────
//
// NORMATIVE CROSS-HOST SPEC (R2). Every conformant host reproduces these rules
// exactly; the `chart-lowering/*` goldens pin them. The chart lowering does NOT
// inherit the locale-aware rendering other surfaces give `Format` (that is
// `Binding.Format`'s job, via `Intl` / `CultureInfo`): a chart's ticks are part
// of a drawing whose bytes must be identical on every host, so the rendering
// here is locale-INVARIANT by definition — period decimal separator, comma
// thousands separator, no CLDR anywhere.
//
//   1. DECIMALS COME FROM THE TICK STEP, never from the data. `dpsOfStep`
//      returns the smallest d ≤ 6 for which `step · 10^d` is an integer, so a
//      step of 500 gives 0 dp (`12,500`) and a step of 0.25 gives 2 dp
//      (`0.25`). Every tick on one axis therefore carries the same precision,
//      which is what makes a column of numbers comparable.
//   2. The BASE RENDER is round-half-up on the magnitude at that precision,
//      the integer part grouped in threes with `,`, the fraction zero-padded
//      to exactly d places, a leading `-` only when the rounded magnitude is
//      non-zero (so a tick that rounds to zero never reads `-0`).
//   3. The `Format` ARMS layer meaning over that base: `Percent` renders the
//      ratio ×100 with a `%` suffix (the same ratio reading `Binding.Format`
//      gives it) and derives its precision from the ×100 step; `Currency`
//      prefixes the ISO code's symbol INSIDE the sign (`-£1,200`); `Number`
//      may pin the precision explicitly. `Date` / `RelativeTime` / `Duration`
//      are not value-axis formats — they fall through to the base render
//      rather than inventing an axis semantics for them.
//   4. DISPLAY-UNIT SCALING divides both the tick value and the step by 10ⁿ,
//      so rule 1 keeps holding on the scaled numbers.
//   5. THE INTEGER PART IS RENDERED IN POSITIONAL NOTATION AT EVERY MAGNITUDE,
//      by an expansion this module owns — never by inheriting a host's default
//      double→string switch. Grouping walks decimal digits, so handing it an
//      exponent form corrupts it silently: `groupThousands "1E+17"` is
//      `"1E,+17"`. And the hosts do not agree on WHEN that form appears — the
//      .NET `"R"` layout (which the Fable, Python and Rust hosts mirror, and
//      which `WIRE_FORMAT.md` §5 pins) goes scientific once the leading-digit
//      exponent passes 16, i.e. at 1e17, while JavaScript's
//      `Number.prototype.toString` stays positional until 1e21. So above 1e17
//      four hosts drew a grouped exponent and one drew correctly-grouped
//      digits: the same chart, different bytes. `expandToFixed` therefore
//      re-lays any `d[.ddd]E±NN` mantissa/exponent pair (JavaScript's
//      lower-case `e+NN` included) as its digits zero-padded to `exp + 1`
//      places, and leaves an already-positional form untouched — so every host
//      groups the same digit string and no output below 1e17 moves.
//
//      NOTE the threshold: it is 1e17, not the 1e15 that appears in
//      `DrawingSvg.formatNum`. That constant bounds the exact `int64`
//      fast path, not the notation switch, and the window between them —
//      1e15 ≤ |v| < 1e17 — was always rendered positionally and correctly by
//      all four hosts.
//
//      The expansion is over the SHORTEST-ROUND-TRIP digits, which is the
//      canonical decimal identity of the double (the same one rule 5 of the
//      wire format pins), NOT the double's exact binary value. So 1e21 reads
//      `1,000,000,000,000,000,000,000` rather than its exact expansion
//      `999,999,999,999,999,916,000`. That is deliberate on both counts: the
//      shortest round-trip is the number the wire already says this value is,
//      and it is computable on every host without arbitrary-precision
//      arithmetic, which an exact expansion is not.
//
//      Only the INTEGER part needs this. The fraction part is bounded by
//      `10^d ≤ 10^6` by rule 1's cap, so it can never reach an exponent form.

/// Decimal places implied by a tick step: the smallest `d ≤ 6` for which
/// `step · 10^d` is (within float tolerance) an integer. `0` for a degenerate
/// step. The tolerance is relative, so it holds at any magnitude.
let private dpsOfStep (step: float) : int =
    let s = abs step

    if s <= 0.0 || System.Double.IsNaN s || System.Double.IsInfinity s then
        0
    else
        let rec probe (d: int) (scaled: float) =
            if d >= 6 then
                6
            elif abs (scaled - floor (scaled + 0.5)) <= 1e-9 * (max 1.0 scaled) then
                d
            else
                probe (d + 1) (scaled * 10.0)

        probe 0 s

/// Group an integral digit string in threes from the right with `,`.
let private groupThousands (digits: string) : string =
    let n = digits.Length

    if n <= 3 then
        digits
    else
        let head = n % 3
        let groups = [ for i in head..3 .. n - 3 -> digits.Substring(i, 3) ]
        let leading = if head > 0 then [ digits.Substring(0, head) ] else []
        String.concat "," (leading @ groups)

/// Expand a canonical round-trip number form into POSITIONAL notation (rule 5).
/// `s` is whatever the host's shortest-round-trip formatter produced for a
/// non-negative INTEGER-valued double: positional at small magnitudes, and
/// `d[.ddd]E±NN` — or JavaScript's lower-case `e+NN` — above whichever
/// magnitude that host switches at. Total by construction: a form carrying no
/// exponent is returned unchanged, as is the negative-exponent form an integer
/// part cannot produce.
let private expandToFixed (s: string) : string =
    let eIdx =
        let upper = s.IndexOf 'E'
        if upper >= 0 then upper else s.IndexOf 'e'

    if eIdx < 0 then
        s
    else
        let mant = s.Substring(0, eIdx)
        let exp = int (s.Substring(eIdx + 1))

        if exp < 0 then
            s
        else
            let dot = mant.IndexOf '.'

            let digits =
                if dot < 0 then
                    mant
                else
                    mant.Substring(0, dot) + mant.Substring(dot + 1)

            // An integer-valued double's shortest round-trip always has at
            // least as many places as digits; the guard keeps the function
            // total rather than describing a reachable case.
            if digits.Length >= exp + 1 then
                digits
            else
                digits + String.replicate (exp + 1 - digits.Length) "0"

/// Render `v` with EXACTLY `dps` decimals — round-half-up on the magnitude,
/// comma thousands separators, period decimal point, locale-invariant.
let private renderFixed (dps: int) (v: float) : string =
    if System.Double.IsNaN v || System.Double.IsInfinity v then
        "0"
    else
        let d =
            if dps < 0 then 0
            elif dps > 6 then 6
            else dps

        let scale = 10.0 ** float d
        // Round-half-up on the MAGNITUDE (not banker's rounding, and not
        // half-away-from-zero on the signed value) — one rule, reproducible on
        // every host's IEEE doubles.
        let units = floor (abs v * scale + 0.5)
        let intPart = floor (units / scale)
        let fracPart = units - intPart * scale
        // Rule 5 — expand before grouping. `formatNum` alone would hand the
        // grouper an exponent form above the host's own switch magnitude.
        let intStr = groupThousands (expandToFixed (DrawingSvg.formatNum intPart))

        let body =
            if d = 0 then
                intStr
            else
                let raw = DrawingSvg.formatNum fracPart
                let pad = String.replicate (max 0 (d - raw.Length)) "0"
                intStr + "." + pad + raw

        if v < 0.0 && units > 0.0 then "-" + body else body

/// The unit symbol a `Format` contributes to an axis-unit label — the currency
/// symbol, or `""` for every other arm (a percentage's unit is already the `%`
/// on each tick).
let private formatUnitSymbol (fmt: Format option) : string =
    match fmt with
    | Some(Format.Currency(iso, _)) -> Formatting.currencySymbol iso
    | _ -> ""

/// The ×100 a `Format.Percent` applies to BOTH the value and the step (so the
/// step-derived precision is computed on what is actually printed).
let private formatValueScale (fmt: Format option) : float =
    match fmt with
    | Some(Format.Percent _) -> 100.0
    | _ -> 1.0

/// Render one value-axis number. `divisor` is the display unit (`1.0` when no
/// scaling applies); `dropSymbol` suppresses a currency symbol on the ticks
/// because the axis-unit label already states it once; `step` is the axis's
/// tick step, from which the precision derives.
let private formatValue (fmt: Format option) (divisor: float) (dropSymbol: bool) (step: float) (v: float) : string =
    let pct = formatValueScale fmt
    let dv = v * pct / divisor
    let ds = step * pct / divisor

    let dps =
        match fmt with
        | Some(Format.Number(Some d))
        | Some(Format.Percent(Some d)) -> d
        | _ -> dpsOfStep ds

    let body = renderFixed dps dv

    match fmt with
    | Some(Format.Percent _) -> body + "%"
    | Some(Format.Currency(iso, _)) when not dropSymbol ->
        let sym = Formatting.currencySymbol iso

        if body.StartsWith "-" then
            "-" + sym + body.Substring 1
        else
            sym + body
    | _ -> body

/// A value at its own precision through the declared format: unscaled by any
/// display unit, the currency symbol kept, and the fewest decimals that read the
/// value exactly unless the format declares them. The readout of a hover tip
/// (Phase 883) and of a data-table cell (Phase 2776): both answer "what exactly
/// is this", where a tick answers "roughly where".
let private exactValueText (fmt: Format option) (v: float) : string = formatValue fmt 1.0 false v v

// ─── Display units (Phase 876) ───────────────────────────────────────────────
//
// The operator's prefix table, transcribed: thresholds sit at 1 + 3k and the
// selected threshold `t` for a magnitude of exponent `e` satisfies
// `e - 1 ≤ t < e + 2`, giving the unit exponent `n = t - 1`. Each unit
// therefore covers three exponents — Thousands for e ∈ {3,4,5}, Millions for
// {6,7,8}, Billions for {9,10,11} — which is why a 12-million axis and a
// 900-million axis both read in millions rather than flipping mid-range.

/// The display-unit exponent for a magnitude: `n = 3·⌈(e-2)/3⌉` where
/// `e = ⌊log₁₀|max| + ½⌋`. Clamped to the table's span.
let private unitExponentOf (maxAbs: float) : int =
    if maxAbs <= 0.0 || System.Double.IsNaN maxAbs || System.Double.IsInfinity maxAbs then
        0
    else
        let e = int (floor (log10 maxAbs + 0.5))
        let n = 3 * int (ceil (float (e - 2) / 3.0))

        if n < -15 then -15
        elif n > 15 then 15
        else n

/// The words form of a unit exponent (`""` outside the table's positive span).
let private unitWords (n: int) : string =
    match n with
    | 3 -> "Thousands"
    | 6 -> "Millions"
    | 9 -> "Billions"
    | 12 -> "Trillions"
    | 15 -> "Quadrillions"
    | _ -> ""

/// The SI-prefix form of a unit exponent.
let private unitSi (n: int) : string =
    match n with
    | 3 -> "k"
    | 6 -> "M"
    | 9 -> "G"
    | 12 -> "T"
    | 15 -> "P"
    | _ -> ""

/// The compact per-tick suffix of a unit exponent (the finance convention —
/// `B` for billions, not SI's `G`).
let private unitCompact (n: int) : string =
    match n with
    | 3 -> "K"
    | 6 -> "M"
    | 9 -> "B"
    | 12 -> "T"
    | 15 -> "Q"
    | _ -> ""

/// A resolved display unit for one value axis: the exponent, the divisor, the
/// per-tick suffix, whether the ticks drop the currency symbol, and the axis
/// unit label (`""` when the axis states no unit).
type private DisplayUnit =
    { Exponent: int
      Divisor: float
      TickSuffix: string
      DropSymbol: bool
      Label: string }

let private noDisplayUnit: DisplayUnit =
    { Exponent = 0
      Divisor = 1.0
      TickSuffix = ""
      DropSymbol = false
      Label = "" }

/// Resolve the display unit for a value axis whose printed magnitudes peak at
/// `maxAbs` (already through any `Format.Percent` ×100 — the unit follows what
/// is PRINTED, not the raw datum).
let private resolveDisplayUnit (style: ChartStyle) (fmt: Format option) (maxAbs: float) : DisplayUnit =
    let n = unitExponentOf maxAbs

    let threshold =
        match style.AxisUnitMode with
        | ChartAxisUnitMode.CompactPerTick -> 3
        | _ -> style.DisplayUnitMinExponent

    let admissible = n >= 3 && n >= threshold && unitWords n <> ""

    if not admissible || style.AxisUnitMode = ChartAxisUnitMode.Off then
        noDisplayUnit
    else
        let symbol = formatUnitSymbol fmt
        let divisor = 10.0 ** float n

        match style.AxisUnitMode with
        | ChartAxisUnitMode.Words ->
            { Exponent = n
              Divisor = divisor
              TickSuffix = ""
              DropSymbol = false
              Label = unitWords n }
        | ChartAxisUnitMode.WordsWithSymbol ->
            { Exponent = n
              Divisor = divisor
              TickSuffix = ""
              DropSymbol = symbol <> ""
              Label =
                (if symbol = "" then
                     unitWords n
                 else
                     unitWords n + " of " + symbol) }
        | ChartAxisUnitMode.SIAbbreviation ->
            { Exponent = n
              Divisor = divisor
              TickSuffix = ""
              DropSymbol = symbol <> ""
              Label = unitSi n + symbol }
        | ChartAxisUnitMode.CompactPerTick ->
            { Exponent = n
              Divisor = divisor
              TickSuffix = unitCompact n
              DropSymbol = false
              Label = "" }
        | ChartAxisUnitMode.Off -> noDisplayUnit

// ─── The temporal x-axis (Phase 882) ─────────────────────────────────────────
//
// NORMATIVE CROSS-HOST SPEC (R2), the same standing as the text metrics and the
// number formatter above: every conformant host reproduces this module exactly,
// and `docs/CHARTS-DRAWING-PRIMITIVE-DESIGN.md` §4h carries it as the
// language-neutral statement. The `chart-lowering/*` goldens pin it.
//
// FIVE RULES, and each one exists to remove a way two hosts could disagree.
//
//   1. THE UNIT IS THE DAY, and a date is an INTEGER: days since 1970-01-01 in
//      the PROLEPTIC GREGORIAN calendar. Nothing here reads a host date type, a
//      locale, a time zone, or a clock — the conversions are the fixed integer
//      algorithms below (Howard Hinnant's `days_from_civil` /
//      `civil_from_days`, public domain), which are exact for every date they
//      admit and need no leap-year table. A `Timestamp` cell's TIME-OF-DAY IS
//      DISCARDED: the value is its UTC date. That is the whole of the axis's
//      time-zone policy, and it is stated rather than inherited, because
//      inheriting it from a host would make the picture depend on where it was
//      drawn.
//
//      Integer division must TRUNCATE TOWARD ZERO (F#, Rust, Go and C all do;
//      JavaScript needs `Math.trunc(a / b)`, Python needs a truncating helper
//      rather than `//`, which floors). The two algorithms bias their operands
//      into the non-negative range precisely so that truncation is the only
//      convention they need.
//
//   2. THE DOMAIN IS THE DATA'S OWN EXTENT, UNEXPANDED — `[min, max]`, so the
//      first and last points sit on the plot's edges. It is NOT snapped outward
//      to a tick boundary (the value axis's `niceDomain` posture), because a
//      calendar boundary is a coarse thing to round to: nicing a 30-day domain
//      to whole months would add a month of empty plot at each end to make room
//      for ticks nobody asked for. The ticks come to the domain instead. A
//      degenerate domain (every row the same date, or no rows) becomes
//      `[lo, lo+1]`, the same guard `niceDomain` applies for the same reason.
//
//   3. THE TICKS ARE CALENDAR-ALIGNED INSTANTS INSIDE THE DOMAIN, at a step
//      drawn from a FIXED LADDER — the `{1,2,5}·10ⁿ` rule's analogue for units
//      that are not decimal:
//
//        1, 2, 5, 10 DAYS · 1, 2, 3, 6 MONTHS · {1,2,5}·10ⁿ YEARS (n ≤ 6)
//
//      The chosen rung is the FIRST whose in-domain tick count fits the
//      ceiling; the coarsest rung is the fallback nothing else fits. Day rungs
//      step from the DOMAIN'S OWN START (a "nice" 2-day or 5-day boundary does
//      not exist — days are uniform, so the honest anchor is the first datum);
//      month rungs land on month starts where `(month-1) mod k = 0`, which
//      makes `k = 3` the calendar quarters and `k = 6` January and July; year
//      rungs land on the January 1 of years where `year mod k = 0`.
//
//      The ceiling is `TargetTickCount + 1` (6 at the shipped default) rather
//      than `TargetTickCount` itself. The value axis's step is CONTINUOUS and
//      can be tuned to hit a target; a calendar rung jumps by 2–3× and cannot,
//      so rounding down a rung loses roughly half the ticks. Admitting the
//      densest rung that still reads keeps the actual count in the 3–6 band.
//      Counts are computed WITHOUT generating the ticks, so the ladder can be
//      walked from its densest rung on a millennium-wide domain without
//      unbounded work.
//
//   4. THE FORMAT FOLLOWS THE STEP'S NOMINAL LENGTH, at the operator's
//      thresholds: `> 365` days ⇒ `yyyy`, `> 27` ⇒ `mmm yy`, else `dd mmm yy`.
//      Nominal, not measured: a month is `365.2425 / 12 = 30.436875` days and a
//      year `365.2425`, so the rung decides the format and the DATA cannot.
//      Measuring the actual tick gaps instead would put the year rung's average
//      at exactly 365.0 across a run of non-leap years (1900–1903, say) and
//      flip a decade chart from `yyyy` to `mmm yy` on a property of the
//      calendar nobody was asking about. The thresholds are calibrated for
//      this: the 1-month rung clears 27 and the 6-month rung does not clear
//      365, so each threshold separates two ADJACENT rungs.
//
//   5. THE MONTH NAMES ARE PART OF THE SPEC. English three-letter
//      abbreviations, invariant, never a locale lookup — an i18n date axis is a
//      different feature with its own vocabulary, and a chart whose golden bytes
//      changed with the host's culture would not be certifiable at all.

/// The calendar the temporal x-axis runs on, and the tick rule over it. Pure
/// integer arithmetic over days since 1970-01-01 (proleptic Gregorian): no host
/// date type, no locale, no time zone, no time-of-day.
[<RequireQualifiedAccess>]
module Temporal =

    /// The English three-letter month abbreviations, in calendar order.
    /// INVARIANT — part of the wire-visible spec (rule 5), never a locale lookup.
    let monthNames =
        [| "Jan"
           "Feb"
           "Mar"
           "Apr"
           "May"
           "Jun"
           "Jul"
           "Aug"
           "Sep"
           "Oct"
           "Nov"
           "Dec" |]

    /// The calendar unit a tick step counts in.
    [<RequireQualifiedAccess>]
    type Unit =
        | Days
        | Months
        | Years

    /// One rung of the ladder: `Count` of `Unit`.
    type Step = { Unit: Unit; Count: int }

    /// Gregorian leap year (proleptic — the rule applies to every year the
    /// parser admits, with no historical exception).
    ///
    /// Phase 1491 — the body moved to `HostPrelude.IsoDate`, which compiles
    /// ahead of the decoder and the pre-emit validator. Both of those now REFUSE
    /// an unparseable annotation date, and this lowering reads one as the epoch
    /// (below); those are two answers to one question, so they must be asked of
    /// one calendar. The rule stated in §4h is unchanged, and the values are
    /// identical — only the home moved.
    let isLeapYear (y: int) : bool = HostPrelude.IsoDate.isLeapYear y

    /// Days in a month — the one place the calendar's irregularity is written
    /// down, used by the PARSER only (the conversions below need no table).
    let daysInMonth (y: int) (m: int) : int = HostPrelude.IsoDate.daysInMonth y m

    /// `(y, m, d)` → days since 1970-01-01. Hinnant's `days_from_civil`: exact
    /// for every proleptic-Gregorian date, no leap table, integer-only.
    /// Division truncates toward zero — the operands are biased so that is the
    /// only convention needed (rule 1).
    let daysFromCivil (year: int) (month: int) (day: int) : int =
        HostPrelude.IsoDate.daysFromCivil year month day

    /// Days since 1970-01-01 → `(y, m, d)`. Hinnant's `civil_from_days`, the
    /// exact inverse of `daysFromCivil`.
    let civilFromDays (days: int) : int * int * int = HostPrelude.IsoDate.civilFromDays days

    /// Parse a canonical ISO-8601 date to days since epoch — `YYYY-MM-DD`,
    /// optionally followed by `T…`, whose time-of-day is DISCARDED (rule 1).
    /// STRICT by shape and by calendar: four digits, two, two, both hyphens, a
    /// month in 1–12 and a day the month actually has. `None` for everything
    /// else, including a locale spelling ("15/01/2026") and a bare year —
    /// admitting either would be the string-sniffing this axis exists to avoid.
    let tryParseDay (text: string) : int option =
        HostPrelude.IsoDate.tryParts text
        |> Option.map (fun (y, m, d) -> daysFromCivil y m d)

    /// The day number a row's x cell carries, with an UNPARSEABLE cell reading
    /// as the epoch. The lowering stays total here and the grounding rule (FUARAN097)
    /// is what makes a non-date column loud, upstream, before any picture is
    /// drawn. Silence here is not the design; refusing here would be.
    let dayOf (text: string) : int =
        match tryParseDay text with
        | Some d -> d
        | None -> 0

    /// The step's NOMINAL length in days (rule 4) — a mean Gregorian month and
    /// year, so the FORMAT is a property of the rung rather than of the data.
    let nominalDays (step: Step) : float =
        match step.Unit with
        | Unit.Days -> float step.Count
        | Unit.Months -> float step.Count * 30.436875 // 365.2425 / 12
        | Unit.Years -> float step.Count * 365.2425

    /// The ladder, ascending (rule 3). Written out rather than generated: it is
    /// a pinned vocabulary five hosts mirror, and an explicit list cannot drift
    /// on a difference of opinion about `pown`.
    let ladder: Step list =
        [ { Unit = Unit.Days; Count = 1 }
          { Unit = Unit.Days; Count = 2 }
          { Unit = Unit.Days; Count = 5 }
          { Unit = Unit.Days; Count = 10 }
          { Unit = Unit.Months; Count = 1 }
          { Unit = Unit.Months; Count = 2 }
          { Unit = Unit.Months; Count = 3 }
          { Unit = Unit.Months; Count = 6 }
          { Unit = Unit.Years; Count = 1 }
          { Unit = Unit.Years; Count = 2 }
          { Unit = Unit.Years; Count = 5 }
          { Unit = Unit.Years; Count = 10 }
          { Unit = Unit.Years; Count = 20 }
          { Unit = Unit.Years; Count = 50 }
          { Unit = Unit.Years; Count = 100 }
          { Unit = Unit.Years; Count = 200 }
          { Unit = Unit.Years; Count = 500 }
          { Unit = Unit.Years; Count = 1000 }
          { Unit = Unit.Years; Count = 2000 }
          { Unit = Unit.Years; Count = 5000 }
          { Unit = Unit.Years; Count = 10000 }
          { Unit = Unit.Years; Count = 20000 }
          { Unit = Unit.Years; Count = 50000 }
          { Unit = Unit.Years; Count = 100000 }
          { Unit = Unit.Years; Count = 200000 }
          { Unit = Unit.Years; Count = 500000 }
          { Unit = Unit.Years; Count = 1000000 }
          { Unit = Unit.Years; Count = 2000000 }
          { Unit = Unit.Years; Count = 5000000 } ]

    /// Round an index UP to the next multiple of `k` (both non-negative).
    let private ceilTo (k: int) (i: int) : int = (i + k - 1) / k * k

    /// The aligned window a month rung covers: `(first aligned month index,
    /// count)` over `[lo, hi]`, in month-index space (`year·12 + month - 1`).
    /// Closed-form, so a count never generates a tick.
    let private monthWindow (k: int) (lo: int) (hi: int) : int * int =
        let y0, m0, d0 = civilFromDays lo
        // A `lo` past the 1st means `lo`'s own month start is outside the domain.
        let firstIdx = (y0 * 12 + m0 - 1) + (if d0 > 1 then 1 else 0)
        let first = ceilTo k firstIdx
        let y1, m1, _ = civilFromDays hi
        // `hi`'s own month start is always inside the domain (its day ≥ 1).
        let last = (y1 * 12 + m1 - 1) / k * k

        if last < first then
            first, 0
        else
            first, (last - first) / k + 1

    /// The year rung's twin of `monthWindow`, in year space.
    let private yearWindow (k: int) (lo: int) (hi: int) : int * int =
        let y0, m0, d0 = civilFromDays lo
        let firstYear = y0 + (if m0 = 1 && d0 = 1 then 0 else 1)
        let first = ceilTo k firstYear
        let y1, _, _ = civilFromDays hi
        let last = y1 / k * k

        if last < first then
            first, 0
        else
            first, (last - first) / k + 1

    /// How many `step`-aligned ticks fall in `[lo, hi]` — closed-form, never by
    /// generation (rule 3), so walking the ladder is O(rungs) whatever the span.
    let tickCount (step: Step) (lo: int) (hi: int) : int =
        if hi < lo then
            0
        else
            match step.Unit with
            | Unit.Days -> (hi - lo) / step.Count + 1
            | Unit.Months -> snd (monthWindow step.Count lo hi)
            | Unit.Years -> snd (yearWindow step.Count lo hi)

    /// The `step`-aligned ticks in `[lo, hi]`, ascending.
    let ticks (step: Step) (lo: int) (hi: int) : int list =
        if hi < lo then
            []
        else
            match step.Unit with
            | Unit.Days -> [ for i in 0 .. (hi - lo) / step.Count -> lo + i * step.Count ]
            | Unit.Months ->
                let first, count = monthWindow step.Count lo hi

                [ for i in 0 .. count - 1 do
                      let idx = first + i * step.Count
                      daysFromCivil (idx / 12) (idx % 12 + 1) 1 ]
            | Unit.Years ->
                let first, count = yearWindow step.Count lo hi

                [ for i in 0 .. count - 1 -> daysFromCivil (first + i * step.Count) 1 1 ]

    /// The chosen rung: the FIRST whose in-domain tick count fits `maxTicks`,
    /// else the coarsest (rule 3). Total — the ladder is never empty.
    let chooseStep (maxTicks: int) (lo: int) (hi: int) : Step =
        match ladder |> List.tryFind (fun s -> tickCount s lo hi <= maxTicks) with
        | Some s -> s
        | None -> List.last ladder

    /// The domain: the data's own extent, unexpanded, with the degenerate guard
    /// (rule 2). No rows ⇒ `[0, 1]` — the epoch day and the one after it, which
    /// draws an axis rather than dividing by zero.
    let domain (days: int[]) : int * int =
        if days.Length = 0 then
            0, 1
        else
            let lo = Array.min days
            let hi = Array.max days
            if hi = lo then lo, lo + 1 else lo, hi

    let private pad (width: int) (v: int) : string =
        let s = string v

        if s.Length >= width then
            s
        else
            String.replicate (width - s.Length) "0" + s

    /// The tick label for `day` under `step` — the granularity-adaptive format
    /// (rule 4). `yyyy` past a year, `mmm yy` past 27 days, else `dd mmm yy`.
    let label (step: Step) (day: int) : string =
        let y, m, d = civilFromDays day
        let nominal = nominalDays step
        let yy = pad 2 (y % 100)
        let mmm = monthNames.[m - 1]

        if nominal > 365.0 then pad 4 y
        elif nominal > 27.0 then mmm + " " + yy
        else pad 2 d + " " + mmm + " " + yy

    /// A day in words.
    let dayText (day: int) : string =
        label { Unit = Unit.Days; Count = 1 } day

/// The `Instant` x-axis (Phase 3127, D91): the same calendar as `Temporal`, to the
/// millisecond and in UTC. An instant is a whole number of milliseconds since
/// 1970-01-01 in a `float`, which holds every one of them exactly. Below a day the
/// ticks stand on whole multiples of a clock step; from a day up they are
/// `Temporal`'s own, over whole UTC days. No host date type, no locale, no reader's
/// time zone.
[<RequireQualifiedAccess>]
module Instants =

    let private dayMs = HostPrelude.IsoDate.dayMs

    [<Literal>]
    let HourMs = 3600000.0

    /// How far apart the ticks stand: a clock step in milliseconds, or one of the
    /// calendar's.
    [<RequireQualifiedAccess>]
    type Step =
        | Clock of ms: float
        | Calendar of Temporal.Step

    /// The UTC day an instant falls on, in days since 1970-01-01.
    let dayOf (ms: float) : int = int (floor (ms / dayMs))

    /// The whole UTC days whose midnights lie inside `[lo, hi]`.
    let private midnights (lo: float) (hi: float) : int * int =
        int (ceil (lo / dayMs)), int (floor (hi / dayMs))

    // A `float`, since a month of milliseconds is more than an `int` counts to.
    let private tickCount (lo: float) (hi: float) (step: Step) : float =
        match step with
        | Step.Clock ms -> floor (hi / ms) - ceil (lo / ms) + 1.0
        | Step.Calendar step ->
            let first, last = midnights lo hi
            float (Temporal.tickCount step first last)

    /// The instants the axis is ticked at under `step`, all inside `[lo, hi]`.
    let ticks (step: Step) (lo: float) (hi: float) : float list =
        match step with
        | Step.Clock ms ->
            let first = ceil (lo / ms)
            [ for i in 0 .. int (tickCount lo hi step) - 1 -> (first + float i) * ms ]
        | Step.Calendar step ->
            let first, last = midnights lo hi
            Temporal.ticks step first last |> List.map (fun day -> float day * dayMs)

    /// The finest step that ticks the domain at most `maxTicks` times.
    let chooseStep (maxTicks: int) (lo: float) (hi: float) : Step =
        List.map Step.Clock DrawingScales.clockSteps
        @ List.map Step.Calendar Temporal.ladder
        |> List.tryFind (fun step -> tickCount lo hi step <= float maxTicks)
        |> Option.defaultWith (fun () -> Step.Calendar(List.last Temporal.ladder))

    /// The axis's domain: exactly the instants it holds. One instant is given the hour
    /// after it, so that it has a scale to stand on.
    let domain (instants: float[]) : float * float =
        if instants.Length = 0 then
            0.0, HourMs
        else
            let lo = Array.min instants
            let hi = Array.max instants
            if hi = lo then lo, lo + HourMs else lo, hi

    let private two (v: int) : string = (if v < 10 then "0" else "") + string v

    /// The time of day under `step`: hours and minutes, and seconds and milliseconds
    /// only where the ticks stand that close.
    let timeText (stepMs: float) (ms: float) : string =
        let inDay = int (ms - float (dayOf ms) * dayMs)
        let hoursAndMinutes = two (inDay / 3600000) + ":" + two (inDay / 60000 % 60)

        if stepMs >= 60000.0 then
            hoursAndMinutes
        else
            let seconds = hoursAndMinutes + ":" + two (inDay / 1000 % 60)

            if stepMs >= 1000.0 then
                seconds
            else
                let millis = inDay % 1000
                seconds + "." + (if millis < 100 then "0" else "") + two millis

    /// The day an instant falls on, as a daily tick writes it.
    let dayText (ms: float) : string = Temporal.dayText (dayOf ms)

    /// An instant written alone, to the precision the axis is ticked at.
    let label (step: Step) (ms: float) : string =
        match step with
        | Step.Clock stepMs -> dayText ms + " " + timeText stepMs ms
        | Step.Calendar step -> Temporal.label step (dayOf ms)

    /// An instant to the minute, or finer where it is.
    let exactText (ms: float) : string =
        let step =
            [ 60000.0; 1000.0 ]
            |> List.tryFind (fun step -> ms % step = 0.0)
            |> Option.defaultValue 1.0

        label (Step.Clock step) ms

/// Whether a chart's x axis is a continuous run of dates or of instants.
let private isTimeScale (scale: ChartXScale option) : bool =
    match scale with
    | Some ChartXScale.Temporal
    | Some ChartXScale.Instant -> true
    | Some ChartXScale.Category
    | None -> false

/// Whether the chart draws its x column on such an axis: a slice has none, and a bin
/// has its own.
let private drawsTimeAxis<'Msg> (spec: ChartSpec<'Msg>) : bool =
    match spec.Kind with
    | ChartKind.Pie
    | ChartKind.Donut
    | ChartKind.Histogram -> false
    | kind when ChartMarks.isOne kind -> false
    | _ -> isTimeScale spec.XScale

// ─── DrawStyle builders ──────────────────────────────────────────────────────
//
// Every builder that emits a colour, an opacity, a width or a font takes the
// `ChartStyle` — there is no ambient styling constant left in this module.

let private baseStyle: DrawStyle = Defaults.drawStyle

/// Phase 883 — the separator between the three parts of a hover readout. A
/// middle dot with hair spaces of its own: it is not a character any series or
/// category name is likely to contain (a hyphen, a slash and a comma all are),
/// and it reads as a separator rather than as punctuation belonging to either
/// side. Screen readers announce it as a pause, not as a word.
[<Literal>]
let private tipSeparator = " · "

/// Phase 883 — stamp the hover readout onto a data-bearing shape's style. An
/// EMPTY readout is dropped rather than encoded: an empty SVG `<title>`
/// suppresses the native tooltip AND overrides the element's accessible name
/// with nothing, which is worse than no title at all.
let private withTip (text: string) (style: DrawStyle) : DrawStyle =
    if text = "" then
        style
    else
        { style with
            Tip = Some(TextSource.Literal text) }

/// Phase 642 — stamp a derivation-based mark identity onto a data-bearing
/// shape's style: `series-field|category-key`, stable under row reorder and
/// data refresh (object constancy). Chrome (axes, gridlines, labels, legend)
/// deliberately stays unstamped — its identity is structural, not data-borne.
let private withMark (seriesField: string) (categoryKey: string) (style: DrawStyle) : DrawStyle =
    { style with
        MarkId = Some(seriesField + "|" + categoryKey) }

/// A series-level mark (one shape carries the whole series — Line/Area): the
/// identity is the series field alone.
let private withSeriesMark (seriesField: string) (style: DrawStyle) : DrawStyle =
    { style with MarkId = Some seriesField }

/// Phase 2809 (D38) — the word a WITHHELD datum's readout ends in, where a
/// released datum's ends in its number.
[<Literal>]
let private withheldWord = "withheld"

/// Phase 2654 — the readout of an interval band (a series-level mark).
let private intervalWord = "interval"

/// Phase 3126 (D90) — the fact a mark was drawn from, on the marks that are one
/// datum each: a bar or a stack's segment, a scatter point, a pie slice, a
/// heatmap cell. A line or an area is one mark over many facts and carries none.
let private withFact (fact: string option) (style: DrawStyle) : DrawStyle = { style with FactId = fact }

/// Phase 3128 (D92) — what a readout writes for a value that is not there.
[<Literal>]
let private missingWords = "no value"

/// Phase 2654 — the dash between an interval's two ends in a readout.
let private intervalDash = " – "

/// Phase 2809 — the readout of a WITHHELD datum: "Series · Category · withheld",
/// with no number, because the number is exactly what the gate suppressed.
let private withheldTip (seriesField: string) (categoryKey: string) (style: DrawStyle) : DrawStyle =
    withTip (seriesField + tipSeparator + categoryKey + tipSeparator + withheldWord) style

/// Phase 2809 (D38) — the summary clause that counts `k` withheld values: none
/// when nothing is withheld, so a chart with no withheld value gains no clause.
/// Phase 2810 — shared by the series arms and the Heatmap arm (one value a cell).
let private withheldClause (k: int) : string list =
    if k = 0 then []
    elif k = 1 then [ "1 value " + withheldWord ]
    else [ string k + " values " + withheldWord ]

/// As `withheldClause`, for a chart that draws no withheld flow at all (Phase 3130, D95).
let private withheldFlowsClause (k: int) : string list =
    if k = 0 then
        []
    else
        [ string k + (if k = 1 then " flow " else " flows ") + withheldWord ]

let private styleFill (fill: string) : DrawStyle =
    { baseStyle with
        Fill = Some(Binding.Static(Some fill)) }

let private styleStroke (stroke: string) (width: float) : DrawStyle =
    { baseStyle with
        Stroke = Some(Binding.Static(Some stroke))
        StrokeWidth = Some(Binding.Static(Some width)) }

/// A translucent categorical fill (Phase 637 — area bands); the opacity comes
/// from `ChartStyle.AreaFillOpacity`.
let private styleFillOpacity (fill: string) (opacity: float) : DrawStyle =
    { baseStyle with
        Fill = Some(Binding.Static(Some fill))
        Opacity = Some(Binding.Static(Some opacity)) }

/// A surface-relative structural stroke (Phase 536): `ChartStyle.Ink` at a
/// per-role opacity, so axis + gridlines ink from the surface's own text colour.
/// Used for the chrome (axes, gridlines) — series lines keep their categorical hex.
let private styleStrokeInk (style: ChartStyle) (opacity: float) (width: float) : DrawStyle =
    { baseStyle with
        Stroke = Some(Binding.Static(Some style.Ink))
        StrokeWidth = Some(Binding.Static(Some width))
        Opacity = Some(Binding.Static(Some opacity)) }

let private emptyStyle: DrawStyle = baseStyle

/// Phase 2809 (D38) — the WITHHELD placeholder's paint: no fill, outlined in the
/// axis's own ink at the axis's opacity. Surface-relative (`currentColor`), so
/// it reads on every theme, and never a series colour, so it never reads as data.
let private withheldStyle (style: ChartStyle) : DrawStyle =
    { baseStyle with
        Fill = Some(Binding.Static(Some "none"))
        Stroke = Some(Binding.Static(Some style.Ink))
        StrokeWidth = Some(Binding.Static(Some style.AxisStrokeWidth))
        Opacity = Some(Binding.Static(Some style.AxisOpacity)) }

/// A text-label style (Phase 536): surface-relative ink (`ChartStyle.Ink`) + an
/// optional per-role opacity (`None` = full-strength, e.g. titles) + alignment +
/// size + weight + the style's font stack.
let private textStyle
    (style: ChartStyle)
    (opacity: float option)
    (anchor: TextAnchor)
    (size: float)
    (emphasis: Emphasis)
    : DrawStyle =
    { baseStyle with
        Fill = Some(Binding.Static(Some style.Ink))
        Opacity = opacity |> Option.map (Some >> Binding.Static)
        TextAnchor = Some anchor
        FontSize = Some size
        Emphasis = Some emphasis
        FontFamily = Some style.FontFamily }

// ─── Axis-title text (shared by the series arms and the Heatmap arm) ─────────

let private capitalise (s: string) =
    if s.Length = 0 then
        s
    else
        string (System.Char.ToUpper s.[0]) + s.Substring 1

/// An axis title: the author's own `TextSource` when declared, else the
/// capitalised field name — which is exactly what the x axis has always
/// drawn, now stated once and applied to both axes. `None` only where there
/// is no honest fallback: an empty field name, or a y axis carrying no
/// series at all.
let private axisTitleOf (declared: TextSource option) (fallbackField: string) : TextSource option =
    match declared with
    | Some t -> Some t
    | None when fallbackField = "" -> None
    | None -> Some(TextSource.Literal(capitalise fallbackField))

/// Bound a title to the extent it runs along. Only a `Literal` can be
/// truncated — the text behind a `Bound` or `I18n` arm is not known here —
/// and that is the honest boundary: those pass through and may overrun,
/// which is a visible fact rather than a silently wrong measurement.
/// Clause 4 of `docs/CHART-LOWERING-TEXT-CONTRACT.md`, which every host
/// implements identically.
let private boundText (fontSize: float) (extent: float) (t: TextSource) : TextSource =
    match t with
    | TextSource.Literal s -> TextSource.Literal(TextMetrics.truncateToWidth fontSize extent s)
    | other -> other

/// `boundText` for words with a suffix that is kept whole when they are cut.
let private boundTextWith (fontSize: float) (extent: float) (suffix: string) (t: TextSource) : TextSource =
    match boundText fontSize (max 0.0 (extent - TextMetrics.width fontSize suffix)) t with
    | TextSource.Literal s -> TextSource.Literal(s + suffix)
    | other -> other

/// Phase 2777 (D87) — a title's lines under the style's `TitleMaxLines`. With
/// one line (the shipped default) the title is the one `TextSource` it always
/// was: never wrapped and never bounded. With more, a `Literal` is packed
/// greedily at spaces into lines that fit `extent`, the words past the last
/// line join it, and every line is bounded by `truncateToWidth`, so a word
/// longer than the extent ends in the ellipsis rather than overrunning. The
/// other arms pass through on one line: their text is not known here (the text
/// contract's clause 4), and the space for the further lines is the style's
/// reservation either way, never a measurement of the text (clause 3).
let private titleLines (maxLines: int) (fontSize: float) (extent: float) (t: TextSource) : TextSource list =
    match t with
    | TextSource.Literal s when maxLines > 1 ->
        let words = s.Split ' ' |> Array.filter (fun w -> w <> "") |> List.ofArray

        let rec pack (lines: string list) (current: string) (rest: string list) : string list =
            match rest with
            | [] -> List.rev (if current = "" then lines else current :: lines)
            | w :: tail when current = "" -> pack lines w tail
            | w :: tail ->
                let candidate = current + " " + w

                if TextMetrics.width fontSize candidate <= extent then
                    pack lines candidate tail
                else
                    pack (current :: lines) w tail

        match pack [] "" words with
        | [] -> [ t ]
        | packed ->
            let kept =
                if packed.Length <= maxLines then
                    packed
                else
                    List.take (maxLines - 1) packed
                    @ [ String.concat " " (List.skip (maxLines - 1) packed) ]

            kept
            |> List.map (fun line -> TextSource.Literal(TextMetrics.truncateToWidth fontSize extent line))
    | other -> [ other ]

/// Phase 2777 (D87) — the title's `Label`s: line `i` of `titleLines` sits `i`
/// title line heights below `TitleBaselineY`.
let private titleLabels
    (style: ChartStyle)
    (x: float)
    (extent: float)
    (titleStyle: DrawStyle)
    (titleSize: float)
    (t: TextSource)
    : Shape list =
    let lineHeight = TextMetrics.lineHeight titleSize style.TextLineHeightFactor

    titleLines style.TitleMaxLines titleSize extent t
    |> List.mapi (fun i line -> Shape.Label(x, r2 (style.TitleBaselineY + float i * lineHeight), line, titleStyle))

/// The visible title and, under it, the subtitle (Phase 878), over a plot from `plotX0`
/// to `plotX1`.
///
/// The subtitle is MUTED (label-role opacity, not full-strength ink) and SMALLER than the
/// title, sharing its x and its anchor, so the pair reads as one block and the subtitle is
/// unmistakably subordinate. It draws independently of the title: an author who sets one
/// and not the other gets what they asked for, and the top margin has already reserved the
/// line either way.
let private titleBlock
    (style: ChartStyle)
    (title: TextSource option)
    (subtitle: TextSource option)
    (plotX0: float)
    (plotX1: float)
    : Shape list * Shape list =
    let plotW = plotX1 - plotX0

    let titleX, anchor =
        match style.TitleAlignment with
        | ChartTitleAlignment.Left -> r2 plotX0, TextAnchor.Start
        | ChartTitleAlignment.Centre -> r2 ((plotX0 + plotX1) / 2.0), TextAnchor.Middle
        | ChartTitleAlignment.Right -> r2 plotX1, TextAnchor.End

    let titleStyle = textStyle style None anchor style.TitleFontSize Emphasis.Loud

    (match title with
     | Some t -> titleLabels style titleX plotW titleStyle style.TitleFontSize t
     | None -> []),
    (match subtitle with
     | Some s ->
         [ Shape.Label(
               titleX,
               style.SubtitleBaselineY,
               boundText style.SubtitleFontSize plotW s,
               textStyle style (Some style.LabelOpacity) anchor style.SubtitleFontSize Emphasis.Normal
           ) ]
     | None -> [])

/// A chart's drawing: `shapes` on the style's canvas, in the order they are painted, under
/// the chart's title and with `summary` as its description.
let private onCanvas
    (style: ChartStyle)
    (title: TextSource option)
    (summary: string option)
    (shapes: Shape list)
    : DrawingSpec =
    { ViewBox =
        { MinX = 0.0
          MinY = 0.0
          Width = style.Width
          Height = style.Height }
      Shapes = shapes
      Style = emptyStyle
      Title = title
      Description = summary |> Option.map TextSource.Literal
      Handles = []
      Manipulation = None }

/// A refused chart's marks (Phase 3127, D91): its title, and under it the words of the
/// refusal in the text ink, wrapped to the canvas. A refusal drawn as an empty box says
/// nothing to a reader who can see it.
let private refusalShapes (style: ChartStyle) (title: TextSource option) (words: string) : Shape list =
    let inset = style.MarginRight
    let extent = style.Width - 2.0 * inset

    let lineHeight =
        TextMetrics.lineHeight style.TickFontSize style.TextLineHeightFactor

    let titled =
        match title with
        | Some t ->
            titleLabels
                style
                (r2 inset)
                extent
                (textStyle style None TextAnchor.Start style.TitleFontSize Emphasis.Loud)
                style.TitleFontSize
                t
        | None -> []

    let below =
        if List.isEmpty titled then
            0.0
        else
            style.TitleBaselineY
            + float (titled.Length - 1)
              * TextMetrics.lineHeight style.TitleFontSize style.TextLineHeightFactor

    titled
    @ (titleLines System.Int32.MaxValue style.TickFontSize extent (TextSource.Literal words)
       |> List.mapi (fun i line ->
           Shape.Label(
               r2 inset,
               r2 (below + lineHeight * float (i + 2)),
               line,
               textStyle style None TextAnchor.Start style.TickFontSize Emphasis.Normal
           )))

// ─── Data extraction (over the resolved rows) ────────────────────────────────

/// The `ChartKind`s this module lowers to a real `Drawing`. The render
/// dispatch (client + server) consults THIS — so the first-party render branch
/// and the lowering's arm set can never drift apart (the Phase 636/637 arms
/// would otherwise still hit the placeholder branch).
let isLowered (kind: ChartKind) : bool =
    match kind with
    | ChartKind.Bar
    | ChartKind.Line
    | ChartKind.Area
    | ChartKind.Scatter
    | ChartKind.Pie
    | ChartKind.Heatmap
    | ChartKind.Donut
    | ChartKind.Histogram
    | ChartKind.BoxPlot
    | ChartKind.RangeBar
    | ChartKind.Treemap
    | ChartKind.Sankey
    | ChartKind.Choropleth
    | ChartKind.Fan
    | ChartKind.NestedFunnel
    | ChartKind.Dumbbell
    | ChartKind.Waterfall
    | ChartKind.Slope
    | ChartKind.CorrespondenceMap -> true

// ─── Cost bounds (Phase 790) ─────────────────────────────────────────────────
//
// A `Chart` is ONE node, so the tree-size budget a host applies to an untrusted
// emission never sees the lowering's cost: a single node carrying a large enough
// series is unbounded work behind a bounded-looking tree. These caps close that
// — the lowering refuses rather than truncating, per the estate's default-deny
// posture (a silently truncated chart is a wrong chart that looks right).
//
// The point cap is enforced by TAKING `MaxPointsPerSeries + 1` from the row
// sequence, so an over-budget (or infinite) source is never materialised: the
// refusal costs one row more than the cap, not the whole feed.

/// Per-lowering cost caps.
type ChartLimits =
    {
        /// Maximum number of series (`YFields`) one chart may carry.
        MaxSeries: int
        /// Maximum number of data rows (points per series) one chart may carry.
        MaxPointsPerSeries: int
        /// Phase 2843 (D86) — maximum number of facet panels one chart may draw.
        /// Each panel replicates the whole frame, so the count is cost the row
        /// cap does not bound.
        MaxFacets: int
        /// Phase 3130 (D95) — maximum number of ribbons a `Sankey` may draw, each
        /// being every row from one node to another.
        MaxFlows: int
        /// Phase 3130 (D95) — maximum number of nodes a `Sankey` may draw.
        MaxFlowNodes: int
        /// Phase 2656 (D106) — maximum total wedges (2 * categories) a `Fan` may draw.
        MaxFanWedges: int
        /// Phase 2656 (D106) — maximum stages a `NestedFunnel` may draw.
        MaxFunnelStages: int
        /// Phase 2656 (D106) — maximum step bars a `Waterfall` may draw.
        MaxWaterfallSteps: int
        /// Phase 2656 (D106) — maximum paired rows a `Dumbbell` or `Slope` may draw.
        MaxPairedEntities: int
        /// Phase 2656 (D106) — maximum points (entities + ring vertices) a `CorrespondenceMap` may draw.
        MaxCorrespondencePoints: int
    }

/// Why a lowering refused. Carries the observed magnitude and the breached
/// limit, so a host can report the breach rather than an empty picture.
type ChartRefusal =
    /// More series than `MaxSeries`.
    | TooManySeries of series: int * limit: int
    /// At least `atLeast` rows against `MaxPointsPerSeries` (the count is a lower
    /// bound: the source is only read to the cap + 1).
    | TooManyPoints of atLeast: int * limit: int
    /// Phase 2843 (D86) — more distinct facet values than `MaxFacets`.
    | TooManyFacets of facets: int * limit: int
    /// Phase 3126 (D90) — a `normalized` chart stacks this many negative values,
    /// and a share of a total has no meaning below zero.
    | NegativeShares of count: int
    /// Phase 3127 (D91) — values at or below zero on a logarithmic axis, which has no
    /// place for them: how many, and the first of them with its series and its place.
    | NonPositiveOnLog of series: string * category: string * value: string * count: int
    /// Phase 3127 (D91) — the first of a histogram's bins that is no bin, by its place
    /// in the rows counted from one.
    | BadBin of bin: int * bins: int * problem: ChartBins.Problem
    /// Phase 3127 (D91) — x values an `Instant` axis cannot place: how many, and the
    /// first of them.
    | NotAnInstant of text: string * count: int
    /// Phase 3130 (D95) — the columns or the rows of a `BoxPlot`, a `RangeBar`, a
    /// `Treemap` or a `Sankey` are not what it draws, in the words of
    /// `ChartMarks.problem`, which the validator reports them in too.
    | MarkShape of problem: string
    /// Phase 3130 (D95) — more ribbons than `MaxFlows`.
    | TooManyFlows of flows: int * limit: int
    /// Phase 3130 (D95) — more nodes than `MaxFlowNodes`.
    | TooManyFlowNodes of nodes: int * limit: int
    /// Phase 2656 (D106) — more total wedges than `MaxFanWedges`.
    | TooManyFanWedges of wedges: int * limit: int
    /// Phase 2656 (D106) — more stages than `MaxFunnelStages`.
    | TooManyFunnelStages of stages: int * limit: int
    /// Phase 2656 (D106) — more step bars than `MaxWaterfallSteps`.
    | TooManyWaterfallSteps of steps: int * limit: int
    /// Phase 2656 (D106) — more paired rows than `MaxPairedEntities`.
    | TooManyPairedEntities of entities: int * limit: int
    /// Phase 2656 (D106) — more points than `MaxCorrespondencePoints`.
    | TooManyCorrespondencePoints of points: int * limit: int

module ChartLimits =
    /// The shipped defaults. 32 series exceeds any legible categorical palette
    /// (the default palette has 8 colours) and 10 000 points is well past the
    /// 640×400 canvas's ability to distinguish marks — so a chart at these caps
    /// is already unreadable, and anything beyond them is cost, not information.
    /// Twelve facet panels is a 4 × 3 grid, past which a panel on that canvas is
    /// too small to read. A thousand ribbons between two hundred nodes is past what
    /// a flow diagram's height can tell apart.
    let defaults: ChartLimits =
        { MaxSeries = 32
          MaxPointsPerSeries = 10_000
          MaxFacets = 12
          MaxFlows = 1_000
          MaxFlowNodes = 200
          MaxFanWedges = 64
          MaxFunnelStages = 16
          MaxWaterfallSteps = 64
          MaxPairedEntities = 200
          MaxCorrespondencePoints = 500 }

    /// No caps — the trusted-author case (the chart is your own data).
    let unlimited: ChartLimits =
        { MaxSeries = System.Int32.MaxValue
          MaxPointsPerSeries = System.Int32.MaxValue
          MaxFacets = System.Int32.MaxValue
          MaxFlows = System.Int32.MaxValue
          MaxFlowNodes = System.Int32.MaxValue
          MaxFanWedges = System.Int32.MaxValue
          MaxFunnelStages = System.Int32.MaxValue
          MaxWaterfallSteps = System.Int32.MaxValue
          MaxPairedEntities = System.Int32.MaxValue
          MaxCorrespondencePoints = System.Int32.MaxValue }

/// A human-readable one-line description of a refusal — the text a refusal
/// drawing carries as its `<desc>`.
let describeRefusal (r: ChartRefusal) : string =
    match r with
    | TooManySeries(series, limit) -> sprintf "Chart not rendered: %d series exceeds the limit of %d." series limit
    | TooManyPoints(atLeast, limit) ->
        sprintf "Chart not rendered: at least %d data points exceeds the limit of %d per series." atLeast limit
    | TooManyFacets(facets, limit) -> sprintf "Chart not rendered: %d facets exceeds the limit of %d." facets limit
    | NegativeShares count ->
        sprintf
            "Chart not rendered: %d negative %s; a share of a total has no meaning below zero."
            count
            (if count = 1 then "value" else "values")
    | NonPositiveOnLog(series, category, value, count) ->
        sprintf
            "Chart not rendered: '%s' holds %s at '%s', and a logarithmic axis has no place for a value at or below zero%s."
            series
            value
            category
            (if count = 1 then "" else sprintf " (%d such values)" count)
    | BadBin(bin, bins, problem) ->
        sprintf
            "Chart not rendered: bin %d of %d %s; a histogram's bins are in order, do not overlap and are all one width."
            bin
            bins
            (ChartBins.words problem)
    | NotAnInstant(text, count) ->
        sprintf
            "Chart not rendered: %s is not a timestamp the time axis can place%s; write one as 2026-03-01T09:30Z."
            (if text = "" then "an empty cell" else sprintf "'%s'" text)
            (if count = 1 then "" else sprintf " (%d such values)" count)
    | MarkShape problem -> sprintf "Chart not rendered: the chart %s." problem
    | TooManyFlows(flows, limit) -> sprintf "Chart not rendered: %d flows exceeds the limit of %d." flows limit
    | TooManyFlowNodes(nodes, limit) ->
        sprintf "Chart not rendered: flows between %d nodes exceeds the limit of %d." nodes limit
    | TooManyFanWedges(wedges, limit) ->
        sprintf "Chart not rendered: %d fan wedges exceeds the limit of %d." wedges limit
    | TooManyFunnelStages(stages, limit) ->
        sprintf "Chart not rendered: %d funnel stages exceeds the limit of %d." stages limit
    | TooManyWaterfallSteps(steps, limit) ->
        sprintf "Chart not rendered: %d waterfall steps exceeds the limit of %d." steps limit
    | TooManyPairedEntities(entities, limit) ->
        sprintf "Chart not rendered: %d paired entities exceeds the limit of %d." entities limit
    | TooManyCorrespondencePoints(points, limit) ->
        sprintf "Chart not rendered: %d correspondence points exceeds the limit of %d." points limit

// ─── The accessible summary (Phase 921) ──────────────────────────────────────
//
// NORMATIVE CROSS-HOST SPEC, the same standing as the text metrics, the number
// formatter and the temporal calendar above: every conformant host reproduces
// this grammar exactly, the `chart-lowering/*` goldens pin it, and
// `docs/CHARTS-DRAWING-PRIMITIVE-DESIGN.md` §4i carries the language-neutral
// statement.
//
// WHY IT EXISTS. Phase 532's R3 gave the drawing root `role="img"` — the right
// answer for a chart read as one graphic, because it stops a reader announcing
// several hundred meaningless `<rect>`s. Phase 883's per-mark `<title>` is that
// element's accessible name, but an assistive technology presents a `role="img"`
// element as a SINGLE graphic and does not traverse into its children, so those
// names are never announced. Operator decision 2026-08-18 (Option 2): the root
// keeps `role="img"`, and the lowering generates a deterministic SUMMARY as the
// drawing's `Description` — announced today, on every host, with no structural
// change. The per-mark `<title>`s remain what they actually are: the sighted
// pointer's affordance.
//
// IT IS A LOWERING RULE LIKE EVERY OTHER ONE HERE. Generated from the resolved
// `ChartSpec` + rows, canonical strings only, the pinned formatter, no host
// locale, no clock — so the same wire tree yields byte-identical summaries
// everywhere and the corpus can certify it. That is also why the TITLE is not
// part of it: `ChartSpec.Title` is a `TextSource`, which a bound or i18n arm
// resolves only at RENDER time, and a summary that carried the title only for
// the `Literal` arm would announce a different thing depending on how the title
// was authored. The title is composed in front of the summary by the renderer's
// root wiring instead (`DrawingSvg`, Phase 921), where every `TextSource` arm
// resolves — so the announced string is "<title>. <summary>" for every arm, and
// the two artefacts stay what SVG says they are: `<title>` names, `<desc>`
// describes.
//
// PHASE 1494 EXTENDS IT WITH ONE CLAUSE PER ANNOTATION MEMBER, appended after
// the four data clauses. An annotation is by definition the thing the author
// most wants noticed, so a sighted reader shown five labelled events and a zero
// line while a non-sighted reader is told none of it was an accessibility
// defect the language introduced by admitting the members. The clauses are
// generated from the RESOLVED annotations — what the lowering drew — so a
// marker whose label the fit gate suppressed is still announced: suppression is
// a decision about ink, not about meaning. Their grammar is at the clause site
// below and normatively in §4i.

/// The clause separator + terminator. Periods, not commas: a screen reader
/// pauses at a sentence boundary, and four comma-spliced clauses read as one
/// long run-on.
[<Literal>]
let private summaryClauseSeparator = ". "

/// At most this many series are NAMED before the summary folds the rest into a
/// count. Four is the legibility bound, not a technical one: a name list is
/// announced serially, and past four the reader has lost the first one before
/// the last arrives — the count is then the more useful statement.
[<Literal>]
let private summaryMaxSeriesNamed = 4

/// At most this many ANNOTATIONS are named in one annotation clause (Phase
/// 1494) before that clause folds the rest into a count — the same legibility
/// bound `summaryMaxSeriesNamed` states, for the same reason, over a different
/// list. It is a SEPARATE constant rather than a reuse of that one because the
/// two lists are different things: a chart carrying twenty markers and four
/// series is an ordinary chart, and a future decision to fold one list sooner
/// must not silently move the other.
[<Literal>]
let private summaryMaxAnnotationsNamed = 4

/// The per-NAME character cap (a series field, a category label). Untrusted
/// strings straight off the data feed; a single 4 000-character category would
/// otherwise be the whole summary.
[<Literal>]
let private summaryMaxNameChars = 32

/// The whole summary's character cap — the outer bound the per-name caps and
/// the series folding already keep it well inside. It exists so the bound is a
/// PROPERTY of the grammar rather than a consequence of its parts.
[<Literal>]
let private summaryMaxChars = 320

/// Truncate to at most `maxChars`, marking the cut with the ellipsis.
///
/// The cut NEVER splits a UTF-16 surrogate pair: a boundary landing between a
/// high and a low surrogate moves one unit earlier. Without that rule an
/// emoji-bearing category name would produce a lone surrogate — which is not a
/// valid string on any host, and which the three hosts counting differently
/// (UTF-16 units in F#/TS, scalar values in Python/Rust) would cut in three
/// different places.
let private clampText (maxChars: int) (s: string) : string =
    if s.Length <= maxChars then
        s
    else
        let cut = maxChars - 1

        let cut =
            if cut > 0 && System.Char.IsHighSurrogate s.[cut - 1] then
                cut - 1
            else
                cut

        s.Substring(0, cut) + TextMetrics.Ellipsis

/// Phase 2809 (D38) — a value cell, or `None` when it is MISSING. Present is a
/// finite number, an exact decimal the float range holds, or a boolean (1/0, as
/// FUARAN087 and the Heatmap arm read it); everything else — an empty cell, a
/// text, a date, a non-finite number — is missing, and a missing value is drawn
/// as a GAP on every arm, never as a zero. Until this phase the series arms read
/// it as `0.0`, so a bar whose value was missing was drawn at height zero.
///
/// Non-finite (Phase 640): NaN/Infinity would poison every domain computation.
/// Wire-carried data can never be non-finite (the canonical-float codec rejects
/// it), so that arm covers only host-side rows. Phase 2006 — THE one place an
/// exact decimal becomes a float: a chart maps a value to a screen coordinate,
/// which is a display projection of the number, not the number, and the row it
/// came from is untouched.
let presentValueOf (row: Row) (field: string) : float option =
    HostPrelude.RowProjection.number (BindingResolver.projectRowFieldValue row field)

/// Phase 2809 (D38) — whether a row is WITHHELD: its cell in the declared
/// `WithheldField` is the boolean `true`. Any other cell, or no declaration,
/// leaves the row to its values. A withheld row's values are never read.
let private isWithheldRow (withheldField: string option) (row: Row) : bool =
    match withheldField with
    | Some field ->
        match BindingResolver.projectRowFieldValue row field with
        | CellValue.Bool true -> true
        | _ -> false
    | None -> false

/// The fact a row's mark was drawn from: its cell in `FactField` as text, and none where
/// that is empty.
let private factOf (field: string option) (row: Row) : string option =
    field
    |> Option.map (BindingResolver.projectRowFieldString row)
    |> Option.filter (fun fact -> fact <> "")

/// Phase 2810 (D38) — the rows with every WITHHELD row cut to the cells that say
/// where it was drawn (`ChartMarks.positionsOf`) and its flag, so a withheld number
/// reaches neither a chart library handed the rows nor a file that carries them
/// (D99). What stays is named and everything else goes, a column the chart does not
/// plot included: such a column may state the value again. The drawing of the result
/// is the drawing of `rows`, which never reads what is removed.
/// A chart that declares no `WithheldField` gets its rows back unchanged.
let withheldValuesRemoved<'Msg> (spec: ChartSpec<'Msg>) (rows: Row list) : Row list =
    match spec.WithheldField with
    | None -> rows
    | Some flag ->
        let kept = set (flag :: ChartMarks.positionsOf spec)

        rows
        |> List.map (fun row ->
            if isWithheldRow spec.WithheldField row then
                row |> Map.filter (fun column _ -> kept.Contains column)
            else
                row)

/// Phase 2809 — the maximal runs of consecutive indices `0 .. n-1` for which
/// `present` holds, as `(first, last)` pairs in order. A Line or an Area draws
/// each run exactly as it drew a whole series before, so a series with no gap is
/// one run and lowers to the bytes it always did.
let private presentRuns (n: int) (present: int -> bool) : (int * int) list =
    let mutable runs = []
    let mutable start = -1

    for i in 0..n do
        if i < n && present i then
            (if start < 0 then
                 start <- i)
        elif start >= 0 then
            runs <- (start, i - 1) :: runs
            start <- -1

    List.rev runs

// ─── The mark channels (Phase 2654, D39, WIRE_FORMAT §3.6.37) ─────────────────
//
// Each channel names a column a mark reads besides its x and its value. Each is
// read only by the kinds the validator admits it on (FUARAN172-FUARAN174), and a
// lowering handed one elsewhere NEUTRALISES it — draws the chart as if it were
// absent — the Phase 882 treatment of `xScale` on a Pie. Every channel obeys the
// 2809 gap rule: a value that is not present draws nothing, never a zero.

/// Whether the chart's `Interval` is read: one series on a Bar, Line, Area or
/// Scatter.
let private intervalApplies<'Msg> (spec: ChartSpec<'Msg>) : bool =
    spec.Interval.IsSome
    && spec.Series.IsNone
    && List.length spec.YFields = 1
    && (match spec.Kind with
        | ChartKind.Bar
        | ChartKind.Line
        | ChartKind.Area
        | ChartKind.Scatter -> true
        | _ -> false)

// ─── The series, stated one by one (Phase 3126, D90, WIRE_FORMAT §3.6.47) ──────
//
// A chart names its series in `YFields` or states them in `Series`. The lowering
// reads one form: `statedSeries` settles a stated list once, at admission, and
// `plottedSeries` gives every chart's series as the same records, a `YFields`
// column being a series with nothing else said about it. No stage after them asks
// which of the two the author wrote.

/// The chart with its stated series settled, and `YFields` their columns: one
/// series a column, and what the validator refuses by name neutralised rather than
/// drawn in part. `Series` is read on a Bar, Line or Area alone (FUARAN172); an
/// `Interval` belongs to the series that states it (FUARAN208); the right axis is
/// drawn beside a left one and never in a facet grid (FUARAN209).
let private statedSeries<'Msg> (spec: ChartSpec<'Msg>) : ChartSpec<'Msg> =
    match spec.Series, spec.Kind with
    | None, _ -> spec
    | Some _, kind when not (ChartColumns.seriesOverCategories kind) -> { spec with Series = None }
    | Some stated, _ ->
        let stated = stated |> List.distinctBy _.Field

        let oneAxis =
            spec.FacetField.IsSome || stated |> List.forall ChartColumns.isSecondary

        { spec with
            YFields = stated |> List.map _.Field
            Interval = None
            Series =
                stated
                |> List.map (fun s -> if oneAxis then { s with Axis = None } else s)
                |> Some }

/// The chart with Phase 3127's members (D91) kept only where they are drawn, and
/// otherwise as if they had not been stated: a scale nothing on the axis can be read
/// on (FUARAN212), a curve, markers or names at the ends where no mark is a line
/// (FUARAN172), and a hole or a centre that is not one (FUARAN214). A `RangeBar`'s axis
/// fits its spans where it states no scale (Phase 3130, D95), and is the one axis of
/// values that may be of dates.
let private appliedMembers<'Msg> (spec: ChartSpec<'Msg>) : ChartSpec<'Msg> =
    let scale (declared: ChartYScale option) (secondary: bool) =
        match declared with
        | None when
            spec.Kind = ChartKind.RangeBar
            || spec.Kind = ChartKind.Dumbbell
            || spec.Kind = ChartKind.Slope
            ->
            Some ChartYScale.FitData
        | None
        | Some ChartYScale.IncludeZero -> None
        | Some(ChartYScale.Temporal | ChartYScale.Instant) when spec.Kind <> ChartKind.RangeBar || secondary -> None
        | Some(ChartYScale.SymLog threshold) when not (threshold > 0.0) || System.Double.IsInfinity threshold -> None
        | Some _ when (ChartColumns.zeroBased spec secondary).IsSome -> None
        | applied -> applied

    let lines = ChartColumns.drawsLines spec
    let donut = spec.Kind = ChartKind.Donut
    let fan = spec.Kind = ChartKind.Fan
    let histogram = spec.Kind = ChartKind.Histogram

    { spec with
        YScale = scale spec.YScale false
        Y2Scale = scale spec.Y2Scale true
        Curve = if lines then spec.Curve else None
        Markers = lines && spec.Markers
        LegendPosition =
            (match spec.LegendPosition with
             | Some ChartLegendPosition.EndsWithSeries when not (ChartColumns.onlyLines spec) || spec.FacetField.IsSome ->
                 None
             | position -> position)
        XScale = if histogram then None else spec.XScale
        InnerRadius = spec.InnerRadius |> Option.filter (fun r -> donut && r > 0.0 && r < 1.0)
        CentreLabel = if donut || fan then spec.CentreLabel else None
        BinEndField = if histogram then spec.BinEndField else None }

/// A `Histogram` row's two bounds (Phase 3127, D91): `xField`'s and `binEndField`'s.
let private binBounds<'Msg> (spec: ChartSpec<'Msg>) (row: Row) : float option * float option =
    presentValueOf row spec.XField, spec.BinEndField |> Option.bind (presentValueOf row)

/// One series as every stage reads it.
[<RequireQualifiedAccess>]
type private PlottedSeries =
    {
        Field: string
        /// The author's label, where there is one.
        Label: TextSource option
        /// The series in words: its label where that is literal text, else its
        /// column, then its role and its axis where either needs saying. What the
        /// tip, the summary, the data table and the legend call it.
        Words: string
        /// What `Words` says after the name: ` (forecast, right axis)`, or nothing.
        Qualifier: string
        Kind: ChartSeriesKind
        Secondary: bool
        Role: ChartSeriesRole
        Stacked: bool
        StackGroup: string option
        Interval: ChartInterval option
        FactField: string option
    }

/// The chart's series in the order it states them. On a Pie, a Scatter or a
/// Heatmap the `Kind` is not read.
let private plottedSeries<'Msg> (spec: ChartSpec<'Msg>) : PlottedSeries array =
    let stated =
        match spec.Series with
        | Some stated -> stated
        | None ->
            spec.YFields
            |> List.map (fun field ->
                { Fuaran.UI.Defaults.chartSeries field with
                    Interval = if intervalApplies spec then spec.Interval else None })

    stated
    |> List.map (fun s ->
        let secondary = ChartColumns.isSecondary s
        let role = s.Role |> Option.defaultValue ChartSeriesRole.Actual

        let said =
            [ match role with
              | ChartSeriesRole.Actual -> ()
              | ChartSeriesRole.Forecast -> yield "forecast"
              | ChartSeriesRole.Comparison -> yield "comparison"
              if secondary then
                  yield "right axis" ]

        let name =
            match s.Label with
            | Some(TextSource.Literal text) when text <> "" -> text
            | _ -> s.Field

        let qualifier =
            if List.isEmpty said then
                ""
            else
                " (" + String.concat ", " said + ")"

        ({ Field = s.Field
           Label = s.Label
           Words = name + qualifier
           Qualifier = qualifier
           Kind = ChartColumns.seriesKind spec.Kind s
           Secondary = secondary
           Role = role
           Stacked = ChartColumns.isStacked spec s
           StackGroup = s.StackGroup
           // A stacked mark ends at a running sum, so an interval of the series'
           // own value would be drawn away from it (FUARAN208).
           Interval =
             if spec.Series.IsSome && ChartColumns.isStacked spec s then
                 None
             else
                 s.Interval
           FactField = s.FactField |> Option.orElse spec.FactField }
        : PlottedSeries))
    |> List.toArray

/// The opacity a series' role gives its marks; an `Actual` series states none.
let private roleOpacity (style: ChartStyle) (s: PlottedSeries) : float option =
    match s.Role with
    | ChartSeriesRole.Actual -> None
    | ChartSeriesRole.Forecast -> Some style.ForecastOpacity
    | ChartSeriesRole.Comparison -> Some style.ComparisonOpacity

/// A bar's paint, and a legend square's.
let private fillStyle (style: ChartStyle) (s: PlottedSeries) (colour: string) : DrawStyle =
    match roleOpacity style s with
    | Some opacity -> styleFillOpacity colour opacity
    | None -> styleFill colour

/// An area's paint: its role takes its share of the opacity every area has.
let private washStyle (style: ChartStyle) (s: PlottedSeries) (colour: string) : DrawStyle =
    styleFillOpacity colour (style.AreaFillOpacity * (roleOpacity style s |> Option.defaultValue 1.0))

/// A line's stroke, and an area's edge: a forecast is dashed at full strength, a
/// comparison is faint and whole.
let private lineStyle (style: ChartStyle) (s: PlottedSeries) (colour: string) : DrawStyle =
    let stroke = styleStroke colour style.SeriesStrokeWidth

    match s.Role with
    | ChartSeriesRole.Actual -> stroke
    | ChartSeriesRole.Forecast ->
        { stroke with
            StrokeDash = Some style.ForecastDash }
    | ChartSeriesRole.Comparison ->
        { stroke with
            Opacity = Some(Binding.Static(Some style.ComparisonOpacity)) }

/// Whether the left axis measures SHARES: `Normalized` on a chart whose every
/// left-axis series is stacked, with nothing stacked on the right. Anywhere else
/// it is FUARAN210's refusal, and the chart is drawn as if it were absent.
let private normalizedApplies<'Msg> (spec: ChartSpec<'Msg>) (plotted: PlottedSeries array) : bool =
    spec.Normalized
    && (match spec.Kind with
        | ChartKind.Bar
        | ChartKind.Line
        | ChartKind.Area -> true
        | _ -> false)
    && not (Array.isEmpty plotted)
    && plotted |> Array.forall (fun s -> s.Stacked <> s.Secondary)

/// What a summary says of an axis scaled any other way than from zero (Phase 3127, D91).
let private scaleClauses (axis: string) (scale: ChartYScale option) : string list =
    match scale with
    | Some ChartYScale.FitData -> [ axis + " does not start at zero" ]
    | Some ChartYScale.Log10 -> [ axis + " is logarithmic" ]
    | Some(ChartYScale.SymLog threshold) ->
        [ axis
          + " is symmetric logarithmic, linear within "
          + DrawingSvg.formatNum threshold
          + " of zero" ]
    // An axis of dates says so in every value read off it.
    | Some(ChartYScale.IncludeZero | ChartYScale.Temporal | ChartYScale.Instant)
    | None -> []

/// The chart's kind in words — the summary's opening clause. `Stacked` earns a
/// word only on the two arms where it changes the geometry (the same rule the
/// lowering itself applies), so a `Stacked = true` Line does not announce a
/// stacking that was ignored.
///
/// Phase 3126 — a chart whose series are of more than one kind names each, in the
/// order they are painted, and a stack of shares says so.
let private summaryKindWords (kind: ChartKind) (normalized: bool) (plotted: PlottedSeries array) : string =
    let drawn (k: ChartSeriesKind) (word: string) : string list =
        match plotted |> Array.filter (fun s -> s.Kind = k) with
        | [||] -> []
        | ofKind when ofKind |> Array.exists _.Stacked ->
            [ (if normalized then "100% stacked " else "stacked ") + word ]
        | _ -> [ word ]

    match kind with
    | ChartKind.Scatter -> "Scatter chart"
    | ChartKind.Pie -> "Pie chart"
    | ChartKind.Donut -> "Donut chart"
    | ChartKind.Histogram -> "Histogram"
    | ChartKind.Heatmap -> "Heatmap chart"
    | ChartKind.BoxPlot -> "Box plot"
    | ChartKind.RangeBar -> "Range bar chart"
    | ChartKind.Treemap -> "Treemap"
    | ChartKind.Sankey -> "Flow diagram"
    | ChartKind.Choropleth -> "Region map"
    | ChartKind.Fan -> "Fan chart"
    | ChartKind.NestedFunnel -> "Nested funnel chart"
    | ChartKind.Dumbbell -> "Dumbbell chart"
    | ChartKind.Waterfall -> "Waterfall chart"
    | ChartKind.Slope -> "Slope chart"
    | ChartKind.CorrespondenceMap -> "Correspondence map"
    | ChartKind.Bar
    | ChartKind.Line
    | ChartKind.Area ->
        match
            drawn ChartSeriesKind.Area "area"
            @ drawn ChartSeriesKind.Bar "bar"
            @ drawn ChartSeriesKind.Line "line"
        with
        | [] ->
            (match kind with
             | ChartKind.Bar -> "Bar chart"
             | ChartKind.Area -> "Area chart"
             | _ -> "Line chart")
        | [ one ] -> string (System.Char.ToUpperInvariant one.[0]) + one.Substring 1 + " chart"
        | many ->
            "Combined "
            + String.concat ", " (List.truncate (many.Length - 1) many)
            + " and "
            + List.last many
            + " chart"

/// A chart's kind in words, for one that has no title.
let kindWords<'Msg> (spec: ChartSpec<'Msg>) : string = summaryKindWords spec.Kind false [||]

/// Whether a Scatter-only channel is read.
let private scatterChannel<'Msg> (spec: ChartSpec<'Msg>) (field: string option) : string option =
    match spec.Kind, field with
    | ChartKind.Scatter, Some f -> Some f
    | _ -> None

/// Whether the chart's `SortBy` is read: a Bar, Line, Area or Pie whose x is not
/// temporal (a temporal axis places each row at its date), and a box plot's groups or
/// a range bar's rows, which stand in the order their names first appear.
let private sortApplies<'Msg> (spec: ChartSpec<'Msg>) : ChartSort option =
    match spec.SortBy, spec.Kind with
    | _ when isTimeScale spec.XScale -> None
    | Some sort,
      (ChartKind.Bar | ChartKind.Line | ChartKind.Area | ChartKind.Pie | ChartKind.Donut | ChartKind.BoxPlot | ChartKind.RangeBar | ChartKind.Fan | ChartKind.Dumbbell | ChartKind.Slope) ->
        Some sort
    | _ -> None

/// Phase 2843 (D86) — whether a HORIZONTAL frame is drawn: a `Bar` that declares
/// `Horizontal` over a category axis. Anywhere else the member is FUARAN172's or
/// FUARAN207's refusal, and the lowering neutralises it (D39 ruling 3). Public
/// so a renderer that maps the chart to another library draws the same frame.
let horizontalApplies<'Msg> (spec: ChartSpec<'Msg>) : bool =
    spec.Kind = ChartKind.Bar
    && spec.Orientation = Orientation.Horizontal
    && not (isTimeScale spec.XScale)
    // Phase 3126 (D90) — a stated list is drawn across when it is bars on one axis.
    && spec.Series
       |> Option.forall (
           List.forall (fun s ->
               ChartColumns.seriesKind spec.Kind s = ChartSeriesKind.Bar
               && not (ChartColumns.isSecondary s))
       )

/// Phase 2843 (D86) — the facet column, where the kind draws a facet grid; a Pie
/// or a Heatmap is FUARAN172's refusal and draws one chart.
let private facetApplies<'Msg> (spec: ChartSpec<'Msg>) : string option =
    match spec.Kind, spec.FacetField with
    | (ChartKind.Bar | ChartKind.Line | ChartKind.Area | ChartKind.Scatter), Some f -> Some f
    | _ -> None

/// Phase 2843 (D86) — each row's facet key: its facet cell as the text a category
/// is read as.
let private facetKeyOf (field: string) (row: Row) : string =
    BindingResolver.projectRowFieldString row field

/// Phase 2843 (D86) — the facet keys, distinct, in first-appearance order.
let private facetKeysOf (field: string) (rows: Row list) : string list =
    rows |> List.map (facetKeyOf field) |> List.distinct

/// Phase 2654 (D39) — the rows in the declared `SortBy` order. The key is the
/// row's PRESENT numeric value in the sort column (the 2809 reader); rows whose
/// key is missing, and every WITHHELD row (whose position must not say what its
/// value is), follow the ordered rows in source order. The sort is STABLE, so
/// equal keys keep their source order and every host orders alike. A chart that
/// declares no order, or whose kind does not read one, keeps its source order.
let sortedRows<'Msg> (spec: ChartSpec<'Msg>) (rows: Row list) : Row list =
    match sortApplies spec with
    | None -> rows
    | Some sort ->
        let keyed =
            rows
            |> List.map (fun r ->
                (if isWithheldRow spec.WithheldField r then
                     None
                 else
                     presentValueOf r sort.Field),
                r)

        let present = keyed |> List.choose (fun (k, r) -> k |> Option.map (fun k -> k, r))
        let missing = keyed |> List.filter (fst >> Option.isNone) |> List.map snd

        let ordered =
            match sort.Direction with
            | SortDirection.Asc -> present |> List.sortWith (fun (a, _) (b, _) -> compare a b)
            | SortDirection.Desc -> present |> List.sortWith (fun (a, _) (b, _) -> compare b a)

        (ordered |> List.map snd) @ missing

// ─── Series read from the rows (Phase 2568, WIRE_FORMAT §3.6.29) ──────────────
//
// An EMPTY `YFields` means the chart's series are its rows' numeric columns: every
// column other than `XField` that at least one row carries as a number (a
// `Numeric` or a `Decimal` cell) and no row carries as anything else, one series
// per column, named by the column. An empty cell — a null, or a key the row does
// not hold — says nothing either way, so a ragged feed's sparse column still
// plots. A text, boolean or date cell disqualifies the column: a boolean is a flag
// and a date is an axis, and plotting either as a series would draw a number the
// table never stated.
//
// ORDER IS THE SOURCE'S, ELSE ORDINAL (Phase 2976). A row reaches the lowering as
// a `Map`, and the canonical wire writes an object's members Ordinal-sorted, so a
// row holds no column order of its own. A TABLE does, in its schema: rows read off
// one — a `Transform` result, including a host's resolved request drawn as a
// Transform over the table it returned — carry it (`BindingResolver.TableRows`),
// and the series follow it, a trend's subjects in the order its source wrote them.
// Where the rows state no order the series are Ordinal by column name, the one
// order every host derives alike, and the one a comparison's ISO-dated columns
// read in — chronologically.
//
// A non-empty `YFields` is returned as authored, so every authored chart lowers to
// the bytes it lowered to before.

/// The numeric columns of `rows` other than `xField`, in `columns`' order and then
/// Ordinal — the series an empty `YFields` derives (Phase 2568, Phase 2976). The rule
/// is `Fuaran.UI.ChartSeries.derivedIn`, which a page projection's series position
/// reads too (Phase 3014); this name keeps the lowering's callers where they were.
let derivedSeriesFieldsIn (columns: string list) (xField: string) (rows: Row seq) : string list =
    ChartSeries.derivedIn columns xField rows

/// The series an empty `YFields` derives from `rows`, in the column order the rows
/// state (`BindingResolver.statedColumns`: rows read off a table keep its schema's
/// order), else Ordinal — `derivedSeriesFieldsIn` over that order.
let derivedSeriesFields (xField: string) (rows: Row seq) : string list =
    derivedSeriesFieldsIn (BindingResolver.statedColumns rows) xField rows

/// Phase 3059 — `derivedSeriesFieldsIn` over the rows of `table`, read off its
/// column types in O(columns) (`BindingResolver.numericColumnsOf`) rather than
/// off every cell. A column's cells are of its type, so its numeric columns are
/// one row of numbers to the rule, which then orders them exactly as it orders the
/// table's rows' (`ChartSeries.derivedIn`, the one statement of that order).
let private derivedSeriesFieldsOfTable (columns: string list) (xField: string) (table: Fuaran.Core.Table) =
    let numeric =
        BindingResolver.numericColumnsOf xField table
        |> List.map (fun c -> c, (0.0 :> obj))
        |> Map.ofList

    derivedSeriesFieldsIn columns xField [ numeric ]

/// The series a chart plots over `rows`: its authored `YFields`, or — when the
/// list is empty — the columns `derivedSeriesFields` reads off the rows.
let seriesFieldsOf<'Msg> (spec: ChartSpec<'Msg>) (rows: Row seq) : string list =
    if ChartColumns.isDerived spec then
        derivedSeriesFields spec.XField rows
    else
        ChartColumns.series spec

/// Phase 2655 — a heatmap cell's category key: the x key and the row key, joined
/// by `|`. The mark id is `valueField|x|row`; `rowOfMarkId` splits at the FIRST
/// `|`, so the remainder compared is this whole string.
let private heatmapCellKey (xKey: string) (rowKey: string) : string = xKey + "|" + rowKey

// ─── Phase 933 — mark identity, read backwards ────────────────────────────────
//
// The renderer's first-party chart path emits the lowered `DrawingSpec` as a
// RAW SVG STRING (`dangerouslySetInnerHTML`), so there is no per-point React
// element to hang a click handler on. A point click is therefore a single
// DELEGATED handler on the container that maps the clicked element back to a
// datum — and the only per-datum identity in the emitted markup is Phase 642's
// `data-fuaran-mark`, which `withMark` writes and `DrawingSvg` renders.
//
// The inverse of that write lives HERE, beside the write, because the mark-id
// FORMAT is this module's own. A copy of the parse in the renderer would be a
// second definition of the format, free to drift from the one that produces it.
//
// NOTE: nothing about the emitted SVG changes. This reads an attribute that has
// shipped since Phase 642; no golden moves, and no wire field is involved.

/// The mark keys before a facet key is put in front of them (`markCategoryKeys`).
///
/// This MIRRORS four bindings of the lowering's first stages (`categories` in
/// `seriesData`; `isTemporal`, `dayValues` and `xValues` in `categoryAxis`),
/// which are local to those functions and cannot be called from outside them. The mirror is not held by this comment: the test
/// `every per-datum mark id the lowering emits is reproduced by markCategoryKeys`
/// lowers a real chart per arm and pins the two against each other, so a change
/// to either derivation goes red rather than silently un-selecting the chart.
let private unfacetedMarkKeys<'Msg> (spec: ChartSpec<'Msg>) (rows: Row seq) : string[] =
    let rowList = List.ofSeq rows

    // The band arms' key: the x cell AS PROJECTED, one per ROW and NOT deduped,
    // so equality against it recovers exactly one row (the first, where a
    // category repeats — a repeat is the author's ambiguity, not ours).
    let categories =
        rowList
        |> List.map (fun r -> BindingResolver.projectRowFieldString r spec.XField)
        |> List.toArray

    let isTemporal = drawsTimeAxis spec

    match spec.Kind with
    // Scatter alone keys its marks by the CANONICAL NUMERIC x rather than the
    // projection (`withMark yf (DrawingSvg.formatNum xValues.[i])`) — and under
    // a temporal x-scale that numeric is the DAY NUMBER, not the cell. Matching
    // a scatter mark as though it were a projection finds nothing at all, which
    // presents as "charts do not select" rather than as a defect, so the arm is
    // reproduced here in its own form.
    | ChartKind.Scatter ->
        let xValues =
            if isTemporal then
                categories |> Array.map (ChartColumns.timePlace spec >> Option.defaultValue 0.0)
            else
                rowList
                |> List.map (fun r -> presentValueOf r spec.XField |> Option.defaultValue nan)
                |> List.toArray

        // A missing x (Phase 2809) has no position and draws no mark, so it keys nothing.
        xValues
        |> Array.map (fun x -> if System.Double.IsNaN x then "" else DrawingSvg.formatNum x)
    // Phase 2655 — a heatmap cell is addressed by its PAIR: many rows share an x,
    // so the key is `x|row`, exactly as `lowerHeatmap` stamps it.
    | ChartKind.Heatmap ->
        let rowField =
            match spec.YFields with
            | f :: _ -> f
            | [] -> ""

        rowList
        |> List.map (fun r ->
            heatmapCellKey
                (BindingResolver.projectRowFieldString r spec.XField)
                (BindingResolver.projectRowFieldString r rowField))
        |> List.toArray
    | _ -> categories

/// The parts of a mark's identity (`data-fuaran-mark`), joined as every mark's are: the
/// column first, then what tells its marks apart.
let private markOf (parts: string list) : string = String.concat "|" parts

/// The identities a row's marks carry, in the kinds whose marks are not one a row: what
/// `rowOfMarkId` looks a clicked one up by.
let private marksOfRow<'Msg> (spec: ChartSpec<'Msg>) (row: Row) : string list =
    let text (field: string) =
        BindingResolver.projectRowFieldString row field

    let name = text spec.XField
    let withheld = isWithheldRow spec.WithheldField row

    match spec.Kind, spec.YFields with
    | ChartKind.BoxPlot, [ _; _; median; _; _ ] ->
        [ if withheld || spec.YFields |> List.forall (presentValueOf row >> Option.isSome) then
              yield markOf [ median; name ]
          match spec.OutlierField with
          | Some field when (presentValueOf row field).IsSome -> yield markOf [ field; name; text field ]
          | _ -> () ]
    | ChartKind.RangeBar, [ from; till ] ->
        [ if withheld then
              markOf [ from; name ]
          else
              markOf [ from; name; text from; text till ] ]
    | ChartKind.Choropleth, [ value ] -> [ markOf [ value; name ] ]
    | ChartKind.Treemap, [ value ] -> [ markOf (value :: Option.toList (Option.map text spec.GroupField) @ [ name ]) ]
    | ChartKind.Sankey, [ target; value ] -> [ markOf [ value; name; text target ] ]
    | ChartKind.Fan, [ primary ] ->
        [ yield markOf [ primary; name ]
          match spec.Series2 with
          | Some mirrored when mirrored <> "" -> yield markOf [ mirrored; name ]
          | _ -> () ]
    | ChartKind.NestedFunnel, [ primary ] ->
        [ yield markOf [ primary; name ]
          match spec.Series2 with
          | Some r when r <> "" -> yield markOf [ r; name ]
          | _ -> () ]
    | (ChartKind.Dumbbell | ChartKind.Slope), [ first ] ->
        [ yield markOf [ first; name ]
          match spec.Series2 with
          | Some s when s <> "" -> yield markOf [ s; name ]
          | _ -> () ]
    | ChartKind.Waterfall, [ value ] -> [ markOf [ value; name ] ]
    | ChartKind.CorrespondenceMap, [ _ ] ->
        [ match spec.RowField with
          | Some rf when rf <> "" && text rf <> "" -> yield markOf [ rf; text rf ]
          | _ -> ()
          match spec.ColumnField with
          | Some cf when cf <> "" && text cf <> "" -> yield markOf [ cf; text cf ]
          | _ -> () ]
    | _ -> []

/// Phase 933 — the INVERSE of `withMark`: given the `data-fuaran-mark` id read
/// off a clicked SVG element, recover the row the mark was derived from.
///
/// Three shapes reach here, matching the three the lowering emits:
///
///   * `"<seriesField>|<categoryKey>"` — a PER-DATUM mark (the Bar arms, Pie,
///     and Scatter). Resolvable, and the case this exists for.
///   * `"<seriesField>"` — a SERIES-level mark (`withSeriesMark`: Line and Area
///     draw one polyline that IS the whole series). It carries no per-datum
///     identity, so there is no datum to publish and this returns `None`. That
///     is a real limit of the shipped mark vocabulary rather than an omission
///     here — recovering a point from a polyline click needs geometric
///     hit-testing, which no attribute in the markup can supply.
///   * anything else (chrome: axes, gridlines, labels, legend) never carries a
///     mark at all, so it never reaches this function.
///
/// The split is at the FIRST `|`: the series part is a FIELD NAME, while the
/// category part is whatever the x cell projected to and may itself contain a
/// separator.
/// Phase 933 — the x-key each row contributes to a data-bearing mark id, in the
/// SAME form the lowering stamps, index-aligned with `rows`. Phase 2843 (D86): a
/// faceted chart's marks carry their facet key in front of the category key
/// (`series|facet|category`), so a click resolves the row of the panel it was
/// drawn in.
let markCategoryKeys<'Msg> (spec: ChartSpec<'Msg>) (rows: Row seq) : string[] =
    let rowList = List.ofSeq rows
    let keys = unfacetedMarkKeys spec rowList

    match facetApplies spec with
    | Some field -> Array.map2 (fun r k -> facetKeyOf field r + "|" + k) (List.toArray rowList) keys
    | None -> keys

let rowOfMarkId<'Msg> (spec: ChartSpec<'Msg>) (rows: Row seq) (markId: string) : Row option =
    let cut = markId.IndexOf "|"

    if cut < 0 then
        None
    elif ChartMarks.isOne spec.Kind then
        rows |> Seq.tryFind (marksOfRow spec >> List.contains markId)
    else
        let categoryKey = markId.Substring(cut + 1)
        let rowList = List.ofSeq rows

        markCategoryKeys spec rowList
        |> Array.tryFindIndex (fun k -> k = categoryKey)
        |> Option.bind (fun i -> List.tryItem i rowList)

// ─── The lowering ─────────────────────────────────────────────────────────────
//
// The lowering is a pipeline of STAGES (Phase 2068), each a pure function of the
// style, the spec, the rows and the records of the stages before it, and each
// returning one typed record (or, for a stage with one result, that result).
// `lowerRows`, at the end of this section, runs them in the order they are
// written here and assembles their shapes in painter's order:
//
//   seriesData -> valueAxis -> categoryAxis -> frame -> legendLayout -> plotArea
//     -> axisChrome -> seriesMarks -> dataLabels -> annotationMarks
//     -> legendAndTitles -> pieMarks, then accessibleSummaryOf for the `<desc>`.
//
// A stage opens with the fields it reads from earlier records, bound to the
// names its body uses. Every stage runs for every kind, as the single function
// they were cut from did; only `pieMarks` defers its work, to the `Pie` arm.


/// A chart's handle found on the data it moves (Phase 3129, D94).
type private DrawnHandle =
    {
        /// Its place in `ChartSpec.Handles`.
        Index: int
        Handle: ChartHandle
        /// The series and the row of the value it moves; `None` for a line of its own.
        Point: (int * int) option
        /// Its two ends, where it rests between them and where it is now, in its axis's
        /// own units.
        Ends: float * float
        Rest: float
        Now: float
    }

/// Whether a row's x cell is the one a handle names: the same text, or on a time axis the
/// same place on it.
let private isRowAt<'Msg> (spec: ChartSpec<'Msg>) (x: string) : string -> bool =
    match ChartColumns.hasTimeAxis spec, ChartColumns.timePlace spec x with
    | true, (Some _ as place) -> fun cell -> ChartColumns.timePlace spec cell = place
    | _ -> (=) x

/// Where a point's handle finds its value in the data: the FIRST row, in the order the data
/// gives them, whose x cell is the one it names. That is the row a click on the mark gives
/// (`rowOfMarkId`), so of two rows with one x the drawing, the table, the exported file and
/// a click all move the same one, whatever order the chart draws them in.
let private rowNamed<'Msg> (spec: ChartSpec<'Msg>) (rows: Row list) (x: string) : int option =
    let isNamed = isRowAt spec x

    rows
    |> List.tryFindIndex (fun row -> isNamed (BindingResolver.projectRowFieldString row spec.XField))

/// The place, among the `drawn` rows, of the one each of a chart's handles moves a value of:
/// one entry a handle, `None` for a line of its own and for an x no row has.
let private placesNamed<'Msg> (spec: ChartSpec<'Msg>) (rows: Row list) (drawn: Row list) : int option array =
    spec.Handles
    |> List.toArray
    |> Array.map (fun handle ->
        match handle.Moves with
        | ChartHandleMove.Point(_, _, _, x) ->
            rowNamed spec rows x
            |> Option.bind (fun at ->
                let row = List.item at rows
                drawn |> List.tryFindIndex (fun r -> obj.ReferenceEquals(r, row)))
        | _ -> None)

/// A chart's handles that move a line of their own, each with its place in the list.
let private lineHandles<'Msg> (spec: ChartSpec<'Msg>) : (int * ChartHandle) list =
    spec.Handles
    |> List.indexed
    |> List.filter (fun (i, handle) ->
        match handle.Moves with
        | ChartHandleMove.Point _ -> false
        | _ -> (ChartColumns.handleProblem spec i).IsNone)

/// A chart's handles that move a line of their own, as the annotations that draw it, each
/// at the value held or at rest (Phase 3129, D94). The line then has every rule an
/// annotation has: its place on the axis, its label and its words in the summary.
let private withHandleLines<'Msg> (held: (int * float) list) (spec: ChartSpec<'Msg>) : ChartSpec<'Msg> =
    let lines =
        lineHandles spec
        |> List.choose (fun (i, handle) ->
            let now = List.tryFind (fst >> (=) i) held |> Option.map snd
            let label = Some handle.Label

            match handle.Moves with
            | ChartHandleMove.ReferenceLine(_, _, rest) ->
                Some(ChartAnnotation.ReferenceLine(Option.defaultValue rest now, label))
            | ChartHandleMove.ReferenceLineX(_, _, rest) ->
                Some(ChartAnnotation.ReferenceLineX(Option.defaultValue rest now, label))
            | ChartHandleMove.EventMarker(at, _, _) ->
                let iso =
                    match now, handleKind spec handle with
                    | Some ms, DrawingScaleKind.Instant zoned -> DrawingScales.instantText zoned ms
                    | Some day, _ -> DrawingScales.dayText day
                    | None, _ -> at

                Some(ChartAnnotation.EventMarker(ChartAnnotationX.Date iso, label))
            | ChartHandleMove.Point _ -> None)

    if List.isEmpty lines then
        spec
    else
        { spec with
            Annotations = Some(Option.defaultValue [] spec.Annotations @ lines) }

/// The rows read once: the category keys, one value array per series, the stacking decision, the
/// declared annotations that widen the value domain, and the extent of everything the y axis must span.
[<RequireQualifiedAccess>]
type private SeriesData =
    {
        Categories: string array
        N: int
        /// The series in the order the chart states them (Phase 3126).
        Plotted: PlottedSeries array
        /// One value per series per row; `None` is a MISSING or a WITHHELD value
        /// (Phase 2809), which no domain, sum, share, peak or label reads.
        Series: float option array array
        /// Phase 2809 — whether each row is withheld (`isWithheldRow`).
        Withheld: bool array
        M: int
        /// Phase 3128 (D92) — whether a reader has muted each series. A muted one keeps
        /// its slot, its colour and its legend entry, and has no value anywhere.
        Muted: bool array
        /// Phase 3126 — whether the left axis measures shares (`normalizedApplies`).
        Normalized: bool
        /// Phase 3126 — the bar slots of a category, in first-appearance order: the
        /// series of one stack share one, and any other bar series has its own.
        Slots: int array array
        /// Phase 3126 — where each value is drawn from and to: `0` to the value, or
        /// its stack's running sums either side of it, a share of the stack's total
        /// under `Normalized`. `None` draws nothing: a value missing or withheld,
        /// and a share of a total of zero.
        Spans: (float * float) option array array
        /// Phase 3126 — the number each value is read out as: itself, or its share.
        Shown: float option array array
        /// Phase 3126 — each value's fact id (`FactField`), as text: `None` where
        /// the value is not drawn as a mark of its own, or its cell is empty.
        Facts: string option array array
        IsPie: bool
        /// What each category is called in words: its key, or a `Histogram` bin's two
        /// bounds.
        Names: string array
        /// Phase 3127 (D91) — each `Histogram` bin's start and end; empty for any other
        /// kind.
        Bins: (float * float) array
        ReferenceLines: (float * TextSource option) array
        /// Phase 3129 (D94) — how many of those the chart states itself. The rest are its
        /// handles' own, which a reader may move to the top of the axis, so their labels
        /// need somewhere to go there.
        StatedLines: int
        /// Phase 2654 — each series' interval on each row as `(low, high)`,
        /// normalised; `None` where either end is missing, the row is withheld, or
        /// the series reads no interval.
        Intervals: (float * float) option array array
        /// Phase 3129 (D94) — the row each handle names (`placesNamed`).
        Named: int option array
        /// What a reader may drag, each found on the data.
        Handles: DrawnHandle array
        /// The x places the axis reaches for a handle's two ends.
        HandleReach: float array
        /// Phase 2654 — each row's present, non-negative size (`SizeField`), or
        /// `[||]` when no size is read.
        Sizes: float option array
        /// Phase 2654 — each row's present path order (`PathField`), or `[||]`
        /// when no path is read.
        PathKeys: float option array
        /// Phase 2654 — the x reference lines, in document order (Scatter only).
        ReferenceLinesX: (float * TextSource option) array
        RangeBandsDeclared: (int * ChartAnnotationRange * TextSource option) array
        ValueBands: (int * float * float * TextSource option) array
        DataMin: float
        DataMax: float
        /// Phase 3126 — the extent the right axis must span, where a series is read
        /// against one.
        RightExtent: (float * float) option
    }

/// Computes `SeriesData`.
let private seriesData<'Msg>
    (muted: int list)
    (named: int option array)
    (spec: ChartSpec<'Msg>)
    (rows: Row list)
    : SeriesData =
    // ORDER IS LOAD-BEARING SINCE PHASE 879. The plot rectangle used to be the
    // first thing computed, from four constant margins. It is now DERIVED from
    // the text the chart is going to print — the widest formatted y tick decides
    // the left margin, and the category labels' tilt decides the bottom one — so
    // everything text-metric-shaped is computed first, the margins next, and the
    // plot rectangle (and every scale over it) only then.

    // ARRAYS, not lists, for everything the nested series-by-point loops index
    // (Phase 790). F# list indexing is O(index), so `series.[j].[i]` inside a
    // per-category × per-series loop made Pie roughly O(n²) and stacked bar
    // roughly O(n²m + nm²). Array access is O(1), so the lowering is linear in
    // points. The emitted geometry is byte-identical — this is an access-cost
    // fix, not a layout change.
    let categories =
        rows
        |> List.map (fun r -> BindingResolver.projectRowFieldString r spec.XField)
        |> List.toArray

    let n = List.length rows

    let plotted = plottedSeries spec
    let normalized = normalizedApplies spec plotted
    let mutes = plotted |> Array.mapi (fun j _ -> List.contains j muted)

    // Phase 2809 (D38) — a withheld row's values are never read, so they join
    // the missing ones as `None` here and every reader below treats them alike;
    // only the placeholder marks and the summary ask which of the two it was.
    let withheld = rows |> List.map (isWithheldRow spec.WithheldField) |> List.toArray

    let readSeries (s: PlottedSeries) : float option array =
        rows
        |> List.mapi (fun i r -> if withheld.[i] then None else presentValueOf r s.Field)
        |> List.toArray

    let series =
        plotted
        |> Array.mapi (fun j s -> if mutes.[j] then Array.create n None else readSeries s)

    let m = Array.length series

    // Stacking applies to bars and areas only (Phase 637), and a stack is one
    // mark's, on one axis, in one group (Phase 3126): series that name no group
    // share the unnamed one. Values stack as-is by plain cumulative sum per
    // category — deterministic and total; a negative value simply lowers the
    // running sum (mixed-sign stacks are a validation concern, not a lowering one).
    let stacks: int array array =
        [| 0 .. m - 1 |]
        |> Array.filter (fun j -> plotted.[j].Stacked)
        |> Array.groupBy (fun j -> plotted.[j].Kind, plotted.[j].Secondary, plotted.[j].StackGroup)
        |> Array.map snd

    let slots: int array array =
        [| 0 .. m - 1 |]
        |> Array.filter (fun j -> plotted.[j].Kind = ChartSeriesKind.Bar)
        |> Array.groupBy (fun j ->
            stacks
            |> Array.tryFindIndex (Array.contains j)
            |> Option.defaultValue (stacks.Length + j))
        |> Array.map snd

    let spans: (float * float) option array array =
        series |> Array.map (Array.map (Option.map (fun v -> 0.0, v)))

    let shown: float option array array = series |> Array.map Array.copy

    // Per stack and category, the running sums across its series, from 0. A
    // missing or withheld value adds nothing (Phase 2809): the stack is a sum of
    // what is drawn. Under `Normalized` every sum is taken over the stack's total,
    // so the last is 1 exactly, and a total of zero has no shares to draw.
    for stack in stacks do
        for i in 0 .. n - 1 do
            let value (j: int) =
                series.[j].[i] |> Option.defaultValue 0.0

            let sums = stack |> Array.map value |> Array.scan (+) 0.0
            let total = sums.[stack.Length]

            stack
            |> Array.iteri (fun k j ->
                if Option.isSome series.[j].[i] then
                    if not normalized then
                        spans.[j].[i] <- Some(sums.[k], sums.[k + 1])
                    elif total > 0.0 then
                        spans.[j].[i] <- Some(sums.[k] / total, sums.[k + 1] / total)
                        shown.[j].[i] <- Some(value j / total)
                    else
                        spans.[j].[i] <- None
                        shown.[j].[i] <- None)

    // Hoisted here from the legend section (Phase 1490): the annotation slot
    // below is neutralised on the polar arm, so the answer is needed before the
    // value domain rather than after it.
    let isPie =
        match spec.Kind with
        | ChartKind.Pie
        | ChartKind.Donut -> true
        | _ -> false

    let isHistogram = spec.Kind = ChartKind.Histogram

    let bins =
        if isHistogram then
            rows
            |> List.map (fun r ->
                let lo, hi = binBounds spec r
                Option.defaultValue nan lo, Option.defaultValue nan hi)
            |> List.toArray
        else
            [||]

    let names =
        match spec.BinEndField with
        | Some endField ->
            rows
            |> List.mapi (fun i r -> categories.[i] + intervalDash + BindingResolver.projectRowFieldString r endField)
            |> List.toArray
        | None -> categories

    // ── Data-addressed annotations (Phase 1490 — §4l) ────────────────────────
    //
    // The reference lines, in DOCUMENT ORDER, which is what `<n>` in the mark id
    // `annotation|reference|<n>` indexes. The index is per CASE, so a later
    // member of a different case never renumbers one of these.
    //
    // PIE IS EXCLUDED, and neutralised rather than half-applied — the Phase 882
    // treatment of `xScale`. The polar arm has no value axis, so a value-axis
    // address names nothing there; drawing a horizontal line across a pie would
    // be an assertion about a space the picture does not have.
    //
    // A NON-FINITE VALUE IS DROPPED HERE, and the lowering stays TOTAL. It
    // cannot arrive from the wire (the decoder refuses it) and it is refused
    // pre-emit on the authoring path (FUARAN137), so this filter is the third
    // gate and not the first: what it buys is that a lowering handed one anyway
    // — through a construction site neither gate sits on — draws the chart it
    // can rather than taking `niceDomain`, every gridline and every mark to NaN.
    // Phase 3126 — an axis of shares runs from 0 to 1, so an address outside it
    // names no place on the chart and is dropped with the non-finite ones.
    let addressable (v: float) =
        not (System.Double.IsNaN v || System.Double.IsInfinity v)
        && (not normalized || (v >= 0.0 && v <= 1.0))
        && (spec.YScale <> Some ChartYScale.Log10 || v > 0.0)

    let linesOf (annotations: ChartAnnotation list) : (float * TextSource option)[] =
        if isPie then
            [||]
        else
            annotations
            |> List.choose (fun a ->
                match a with
                | ChartAnnotation.ReferenceLine(v, label) when addressable v -> Some(v, label)
                | _ -> None)
            |> List.toArray

    let annotations = Option.defaultValue [] spec.Annotations
    let referenceLines = linesOf annotations

    // `withHandleLines` put the handles' own after the chart's.
    let statedLines =
        annotations
        |> List.truncate (annotations.Length - (lineHandles spec).Length)
        |> linesOf
        |> Array.length

    // ── Range bands (Phase 1492 — §4l) ───────────────────────────────────────
    //
    // The band subsequence in DOCUMENT ORDER, carrying its per-case index —
    // `<n>` in `annotation|band|<n>` — because the two arms are resolved in two
    // different places and a band's identity must not depend on which. A value
    // band's ends must join the value domain HERE, before `niceDomain`; an x
    // band's addresses cannot be resolved until the axis form is known, several
    // hundred lines below. Numbering once, over the whole case, is what keeps
    // the two halves from inventing two orderings of one list.
    //
    // PIE IS NEUTRALISED, as it is for both other members: a polar arm has
    // neither axis for a band to span.
    let rangeBandsDeclared: (int * ChartAnnotationRange * TextSource option)[] =
        if isPie then
            [||]
        else
            spec.Annotations
            |> Option.defaultValue []
            |> List.choose (fun a ->
                match a with
                | ChartAnnotation.RangeBand(range, label) -> Some(range, label)
                | _ -> None)
            |> List.mapi (fun i (range, label) -> i, range, label)
            |> List.toArray

    /// The VALUE-axis bands, as `(index, lo, hi, label)` in the axis's own
    /// units. `lo`/`hi` are the pair NORMALISED, not the pair as authored: an
    /// unordered pair is refused pre-emit (FUARAN141) and at the wire boundary,
    /// so what reaches here backwards came through a construction site neither
    /// gate sits on — and the lowering's job at that point is to stay TOTAL and
    /// draw the region the author named, which is the same division of labour
    /// the non-finite filter and the duplicated-key resolution already draw.
    ///
    /// A non-finite end drops the whole band rather than half of it: half a
    /// band is not a smaller claim, it is a different one.
    let valueBands: (int * float * float * TextSource option)[] =
        rangeBandsDeclared
        |> Array.choose (fun (i, range, label) ->
            match range with
            | ChartAnnotationRange.ValueRange(a, b) when addressable a && addressable b ->
                Some(i, min a b, max a b, label)
            | _ -> None)

    // ── The mark channels (Phase 2654, D39) ──────────────────────────────────
    //
    // A withheld row reads NO channel value: its interval and its size are
    // values of the datum, so they are withheld with it (the path order is a
    // position, read below on its own terms).
    let readChannel (field: string) : float option array =
        rows
        |> List.mapi (fun i r -> if withheld.[i] then None else presentValueOf r field)
        |> List.toArray

    let intervals: (float * float) option array array =
        plotted
        |> Array.mapi (fun j s ->
            match s.Interval with
            | Some iv when not mutes.[j] ->
                Array.map2
                    (fun lo hi ->
                        match lo, hi with
                        | Some a, Some b -> Some(min a b, max a b)
                        | _ -> None)
                    (readChannel iv.Low)
                    (readChannel iv.High)
            | _ -> Array.create n None)

    // Phase 3126 — a drawn value's fact id: its fact cell as the text a category is
    // read as. An empty cell names no fact, and a value with no mark of its own
    // (missing, withheld, a share of nothing) carries none.
    let facts: string option array array =
        plotted
        |> Array.mapi (fun j s ->
            rows
            |> List.mapi (fun i r -> spans.[j].[i] |> Option.bind (fun _ -> factOf s.FactField r))
            |> List.toArray)

    let sizes: float option array =
        match scatterChannel spec spec.SizeField with
        | Some f -> readChannel f |> Array.map (Option.filter (fun v -> v >= 0.0))
        | None -> [||]

    // The path order is read off every row, withheld or not: it is WHERE the row
    // sits on the path, and a withheld row's missing point then BREAKS the path
    // there rather than letting it join across the row as if it were absent.
    let pathKeys: float option array =
        match scatterChannel spec spec.PathField with
        | Some f -> rows |> List.map (fun r -> presentValueOf r f) |> List.toArray
        | None -> [||]

    // A vertical line at a NUMERIC x: read on a Scatter whose x is numeric. A
    // temporal Scatter's x is a date, which `EventMarker` addresses.
    let referenceLinesX: (float * TextSource option)[] =
        match spec.Kind with
        | ChartKind.Scatter when isTimeScale spec.XScale -> [||]
        | ChartKind.Scatter
        | ChartKind.Histogram ->
            spec.Annotations
            |> Option.defaultValue []
            |> List.choose (fun a ->
                match a with
                | ChartAnnotation.ReferenceLineX(v, label) when
                    not (System.Double.IsNaN v || System.Double.IsInfinity v)
                    ->
                    Some(v, label)
                | _ -> None)
            |> List.toArray
        | _ -> [||]

    /// What the series of one axis are drawn across: both ends of every value,
    /// and — Phase 2654 — of every interval, on the rule the annotations below
    /// state: an error bar that ran off the axis would end where the data did not.
    // An axis that starts at zero spans where each mark starts as well as where it
    // ends. One scaled any other way (Phase 3127, D91) carries lines and points alone,
    // whose value is their one end.
    let drawnOn (secondary: bool) : float list =
        let fromZero = (if secondary then spec.Y2Scale else spec.YScale).IsNone

        [ for j in 0 .. m - 1 do
              if plotted.[j].Secondary = secondary then
                  if fromZero then
                      for ends in Array.append (Array.choose id spans.[j]) (Array.choose id intervals.[j]) do
                          yield! [ fst ends; snd ends ]
                  else
                      yield! Array.choose id series.[j]

                      for ends in Array.choose id intervals.[j] do
                          yield! [ fst ends; snd ends ] ]

    // An axis whose every series is muted keeps the numbers it had, rather than
    // taking ticks nothing is read against (Phase 3128, D92).
    let drawnOn (secondary: bool) : float list =
        match drawnOn secondary with
        | [] when Array.contains true mutes ->
            [ for j in 0 .. m - 1 do
                  if mutes.[j] && plotted.[j].Secondary = secondary then
                      yield! readSeries plotted.[j] |> Array.choose id ]
        | values -> values

    // What an axis with nothing on it spans: a decade where it is logarithmic.
    let extentOr (scale: ChartYScale option) (values: float list) : float * float =
        match values, scale with
        | [], Some ChartYScale.Log10 -> 1.0, 10.0
        | [], Some ChartYScale.FitData -> 0.0, 1.0
        | [], _ -> 0.0, 0.0
        | values, _ -> List.min values, List.max values

    // Phase 3129 (D94) — a handle on a value the chart draws. A row the data has not got,
    // and one that is missing, withheld or muted, has none, and widens nothing.
    let handles: DrawnHandle array =
        spec.Handles
        |> List.toArray
        |> Array.mapi (fun i handle ->
            let least, most = ChartColumns.handleEnds spec handle

            let at (point: (int * int) option) (rest: float) =
                let rest = rest |> max least |> min most

                Some
                    { Index = i
                      Handle = handle
                      Point = point
                      Ends = (least, most)
                      Rest = rest
                      Now = rest }

            match handle.Moves with
            | _ when (ChartColumns.handleProblem spec i).IsSome -> None
            | ChartHandleMove.ReferenceLine(_, _, rest)
            | ChartHandleMove.ReferenceLineX(_, _, rest) -> at None rest
            | ChartHandleMove.EventMarker(iso, _, _) -> ChartColumns.timePlace spec iso |> Option.bind (at None)
            | ChartHandleMove.Point(_, _, field, _) ->
                match plotted |> Array.tryFindIndex (fun s -> s.Field = field), named.[i] with
                | Some j, Some row -> series.[j].[row] |> Option.bind (at (Some(j, row)))
                | _ -> None)
        |> Array.choose id

    /// The values an axis reaches for its handles: both ends of each, so that no drag
    /// between them moves it.
    let reachedOn (secondary: bool) : float list =
        [ for h in handles do
              match h.Handle.Moves, h.Point with
              | ChartHandleMove.ReferenceLine _, _ when not secondary -> yield! [ fst h.Ends; snd h.Ends ]
              | _, Some(j, _) when plotted.[j].Secondary = secondary -> yield! [ fst h.Ends; snd h.Ends ]
              | _ -> () ]

    let allValues =
        let vs = drawnOn false @ reachedOn false

        // §4l rule 3 — AN ADDRESS PARTICIPATES IN THE DOMAIN IT ADDRESSES, on
        // the same terms the series data does, and BEFORE `niceDomain` runs. A
        // threshold above every bar is still drawn, and the axis says so; the
        // alternative (clamping the line to the data's own domain) would draw a
        // line at a value that is not the value declared, which is worse than
        // not drawing it at all.
        let vs = vs @ [ for v, _ in referenceLines -> v ]

        // Phase 1492 — a value band's BOTH ends join the domain, on exactly the
        // same rule. A tolerance band whose upper edge sits above every datum is
        // still drawn whole, and the axis says so; clipping it at the data's own
        // maximum would draw a band that ends where the author did not end it,
        // which is the misreading the reference line's own widening exists to
        // prevent.
        let vs =
            vs
            @ [ for _, lo, hi, _ in valueBands do
                    yield! [ lo; hi ] ]

        vs

    let dataMin, dataMax = extentOr spec.YScale allValues

    // The right axis spans its own series alone: an annotation addresses the left.
    let rightExtent =
        if plotted |> Array.exists _.Secondary then
            Some(extentOr spec.Y2Scale (drawnOn true @ reachedOn true))
        else
            None

    { Categories = categories
      N = n
      Plotted = plotted
      Series = series
      Withheld = withheld
      M = m
      Muted = mutes
      Normalized = normalized
      Slots = slots
      Spans = spans
      Shown = shown
      Facts = facts
      IsPie = isPie
      Names = names
      Bins = bins
      ReferenceLines = referenceLines
      StatedLines = statedLines
      Intervals = intervals
      Named = named
      Handles = handles
      HandleReach =
        [| for h in handles do
               match h.Handle.Moves with
               | ChartHandleMove.ReferenceLineX _
               | ChartHandleMove.EventMarker _ -> yield! [| fst h.Ends; snd h.Ends |]
               | _ -> () |]
      Sizes = sizes
      PathKeys = pathKeys
      ReferenceLinesX = referenceLinesX
      RangeBandsDeclared = rangeBandsDeclared
      ValueBands = valueBands
      DataMin = dataMin
      DataMax = dataMax
      RightExtent = rightExtent }

/// Phase 3127 (D91) — how a value axis is scaled: its domain, its ticks and where a
/// value stands on it. A scale here is one `appliedMembers` has let through, and
/// `None` is the linear axis from zero.
module private ValueScale =

    /// Where a value stands along the axis, in units a linear rule can place.
    let place (scale: ChartYScale option) : float -> float =
        match scale with
        | Some ChartYScale.Log10 -> Decades.log10
        | Some(ChartYScale.SymLog threshold) -> DrawingScales.symLog threshold
        | Some ChartYScale.IncludeZero
        | Some ChartYScale.FitData
        | Some ChartYScale.Temporal
        | Some ChartYScale.Instant
        | None -> id

    /// How many decades one tick may stand from the next, so that `decades` of them
    /// carry at most twice the ticks a linear axis aims at.
    let private stride (targetTicks: float) (decades: int) : int =
        max 1 (int (ceil (float decades / (2.0 * targetTicks))))

    /// `[lo, hi]` padded where it is one value, which has no extent of its own.
    let private padded (lo: float) (hi: float) : float * float =
        if hi > lo then
            lo, hi
        else
            let room = if lo = 0.0 then 0.5 else abs lo * 0.1
            lo - room, hi + room

    /// The ticks of a logarithmic axis over `[lo, hi]`, both above zero. Data within a
    /// hundredfold is ticked at 1, 2 and 5 of each decade and the axis ends on such a
    /// tick; wider data is ticked at whole decades and ends on one. Each tick is a digit
    /// times a power of ten, never a sum, so none of them drifts.
    let private decadeTicks (targetTicks: float) (lo: float) (hi: float) : float list =
        let first = Decades.decadeOf lo
        let last = Decades.decadeOf hi

        if hi < 100.0 * lo then
            let steps =
                [ for k in first - 1 .. last + 1 do
                      for digit in [ 1.0; 2.0; 5.0 ] -> digit * Decades.pow10 k ]

            let below = steps |> List.filter (fun t -> t <= lo) |> List.last
            let above = steps |> List.find (fun t -> t >= hi)
            let inside = steps |> List.filter (fun t -> t >= below && t <= above)

            match inside with
            | [ only ] ->
                // One value, standing on a tick: the axis runs to the next one each way.
                let at = List.findIndex (fun t -> t = only) steps
                [ steps.[at - 1]; only; steps.[at + 1] ]
            | _ -> inside
        else
            let top = if Decades.pow10 last >= hi then last else last + 1
            let step = stride targetTicks (top - first)
            let count = (top - first + step - 1) / step
            [ for i in 0..count -> Decades.pow10 (first + i * step) ]

    /// The ticks of a `SymLog` axis: zero always, and on each side that holds data the
    /// threshold and its decades out to one that covers it.
    let private symLogTicks (targetTicks: float) (threshold: float) (lo: float) (hi: float) : float list =
        // How many decades beyond the threshold a side runs; none where it holds nothing.
        let reach (size: float) : int option =
            if size <= 0.0 then
                None
            else
                Seq.initInfinite id
                |> Seq.find (fun k -> threshold * Decades.pow10 k >= size * (1.0 - 1e-12) || k = 400)
                |> Some

        let up, down =
            match reach hi, reach -lo with
            | None, None -> Some 0, None
            | sides -> sides

        let step =
            stride targetTicks (Option.defaultValue 0 up + Option.defaultValue 0 down)

        let side (reach: int option) : float list =
            match reach with
            | None -> []
            | Some decades -> [ for i in 0 .. (decades + step - 1) / step -> threshold * Decades.pow10 (i * step) ]

        (side down |> List.map (~-) |> List.rev) @ [ 0.0 ] @ side up

    /// The axis's two ends, the step its numbers are written to and its ticks.
    let domain
        (targetTicks: float)
        (scale: ChartYScale option)
        (lo: float)
        (hi: float)
        : float * float * float * float list =
        let ended (ticks: float list) =
            List.head ticks, List.last ticks, 1.0, ticks

        match scale with
        | Some ChartYScale.FitData
        // An axis of dates has a calendar's domain and ticks (`datedAxis`).
        | Some ChartYScale.Temporal
        | Some ChartYScale.Instant ->
            let lo, hi = padded lo hi
            niceDomain targetTicks lo hi
        | Some ChartYScale.Log10 -> ended (decadeTicks targetTicks lo hi)
        | Some(ChartYScale.SymLog threshold) -> ended (symLogTicks targetTicks threshold lo hi)
        | Some ChartYScale.IncludeZero
        | None -> niceDomain targetTicks (min 0.0 lo) (max 0.0 hi)

/// A number on a logarithmic axis (Phase 3127, D91), where one step's precision fits
/// no two ticks: three significant figures and no trailing zeros, with the decimals
/// the chart's format declares as the fewest. `lettered` gives each value of a
/// thousand or more its own letter, for an axis tall enough to need them. A value
/// under a millionth is written with its exponent.
let private decadeTickText (fmt: Format option) (lettered: bool) (v: float) : string =
    let scaled = abs (v * formatValueScale fmt)

    if scaled = 0.0 then
        formatValue fmt 1.0 false 1.0 v
    else
        let decade = Decades.decadeOf scaled

        if decade < -6 then
            let mantissa = r2 (scaled / Decades.pow10 decade)
            let body = DrawingSvg.formatNum mantissa + "e" + string decade

            let signed = (if v < 0.0 then "-" else "") + formatUnitSymbol fmt + body

            match fmt with
            | Some(Format.Percent _) -> signed + "%"
            | _ -> signed
        else
            let exponent =
                match fmt with
                | Some(Format.Percent _) -> 0
                | _ when lettered && decade >= 3 -> min 15 (decade / 3 * 3)
                | _ -> 0

            let divisor = Decades.pow10 exponent
            let places = max 0 (2 - (decade - exponent))
            let unit = Decades.pow10 places
            let rounded = floor (scaled / divisor * unit + 0.5) / unit
            let needed = min places (dpsOfStep rounded)

            let widened =
                match fmt with
                | Some(Format.Number(Some d)) -> Some(Format.Number(Some(max d needed)))
                | Some(Format.Percent(Some d)) -> Some(Format.Percent(Some(max d needed)))
                | other -> other

            formatValue widened divisor false (rounded * divisor / formatValueScale fmt) v
            + unitCompact exponent

/// The value (y) axis in data space: the nice domain and its ticks, the display unit, and the one
/// formatter every tick, data label and tooltip writes a value through.
[<RequireQualifiedAccess>]
type private ValueAxis =
    {
        NiceLo: float
        NiceHi: float
        Ticks: float list
        YDisplayUnit: DisplayUnit
        YTickText: float -> string
        /// A value as every readout writes it.
        TipValueText: float -> string
        DatumTip: string -> string -> float -> DrawStyle -> DrawStyle
        /// Phase 2654 — a datum's readout with a trailing part (a sized point's
        /// size), in the same separator.
        DatumTipWith: string -> string -> float -> string -> DrawStyle -> DrawStyle
        /// Phase 2654 — an interval's readout: "Series · Category · low – high".
        IntervalTip: string -> string -> float -> float -> DrawStyle -> DrawStyle
        SeriesTip: string -> DrawStyle -> DrawStyle
        /// Phase 3126 — the right axis, where a series is read against one: the
        /// same record in its own format, its zero at the height of this one's.
        Right: ValueAxis option
        /// Phase 3127 (D91) — the scale it is drawn on; `None` is the linear axis from
        /// zero.
        Scale: ChartYScale option
        /// Where a value stands along the axis, in units a linear rule can place: the
        /// value itself, or its logarithm.
        Place: float -> float
        /// Whether zero stands at one height on this axis and the right one (D90), so
        /// that one line may mark it. False where either is scaled any other way than
        /// from zero (D91).
        SharedZero: bool
        /// Phase 3130 (D95) — how an axis of dates that runs ACROSS writes its ticks: each
        /// one's own words, and those of the day it is in where they go in a row beneath.
        Dated: ((float -> string) * (float -> string) option) option
    }

/// Phase 3126 (D90) — two axes on one set of gridlines. Each keeps its own nice
/// step, and both take the larger count of steps above zero and the larger count
/// below it, so zero is at one height and every tick of either is level with a
/// tick of the other. The ticks are whole steps, unrounded: a rate's step is
/// often finer than the two decimals `niceDomain` rounds its own to.
let private levelledDomains
    (left: float * float * float * float list)
    (right: float * float * float * float list)
    : (float * float * float * float list) * (float * float * float * float list) =
    let steps (niceLo: float, niceHi: float, step: float, _: float list) =
        int (System.Math.Round(-niceLo / step)), int (System.Math.Round(niceHi / step))

    let belowLeft, aboveLeft = steps left
    let belowRight, aboveRight = steps right
    let below = max belowLeft belowRight
    let above = max aboveLeft aboveRight

    let levelled (_: float, _: float, step: float, _: float list) =
        -(float below) * step, float above * step, step, [ for i in -below .. above -> float i * step ]

    levelled left, levelled right

/// One value axis over a settled domain, writing through `valueFormat`. With
/// `shares` it measures them, and a readout gives one to a tenth of a percent.
let private axisOver
    (style: ChartStyle)
    (valueFormat: Format option)
    (shares: bool)
    (scale: ChartYScale option)
    (niceLo: float, niceHi: float, yStep: float, ticks: float list)
    : ValueAxis =
    let logarithmic =
        match scale with
        | Some ChartYScale.Log10
        | Some(ChartYScale.SymLog _) -> true
        | _ -> false

    // ── Value-axis number formatting (Phase 876) ──
    // The declared meaning (`ChartSpec.ValueFormat`) chooses the arms; the
    // style chooses whether a large magnitude is stated once as a display unit;
    // the tick STEP chooses the precision. The unit is resolved from the
    // PRINTED magnitude, so a `Percent` axis is measured after its ×100.
    let yDisplayUnit =
        let unit =
            resolveDisplayUnit style valueFormat (max (abs niceLo) (abs niceHi) * formatValueScale valueFormat)

        // A logarithmic axis has no one unit its ticks share. A fitted one may span so
        // little of its values' size that the unit would take three decimals to tell two
        // ticks apart, and then the plain numbers are shorter (Phase 3127, D91).
        if
            logarithmic
            || scale = Some ChartYScale.FitData
               && dpsOfStep (yStep * formatValueScale valueFormat / unit.Divisor) > 2
        then
            noDisplayUnit
        else
            unit

    let sharedUnits =
        logarithmic
        && style.AxisUnitMode <> ChartAxisUnitMode.Off
        && resolveDisplayUnit style valueFormat (max (abs niceLo) (abs niceHi) * formatValueScale valueFormat)
           <> noDisplayUnit

    let yTickText (v: float) : string =
        if logarithmic then
            decadeTickText valueFormat sharedUnits v
        else
            formatValue valueFormat yDisplayUnit.Divisor yDisplayUnit.DropSymbol yStep v
            + yDisplayUnit.TickSuffix

    // ── Hover readout (Phase 883) ────────────────────────────────────────────
    //
    // THE TIP IS WHERE FULL PRECISION LIVES. Phase 881 deferred label precision
    // to here for a reason it wrote down: "a label more precise than its own
    // axis is a chart disagreeing with itself". A printed data label therefore
    // goes through `yTickText` — the axis's own formatter, the axis's step
    // precision, the axis's display unit — and reads *roughly where*. The tip
    // answers the different question, *what exactly is this*, so it takes the
    // opposite three decisions, deliberately:
    //
    //   * UNSCALED by the display unit. An axis in millions scales once and
    //     says so in its unit slot; a tooltip has no unit slot beside it, and
    //     "1.2" with the "millions" three inches away is a number a reader can
    //     misread. The tip prints the raw magnitude.
    //   * THE DATUM'S OWN PRECISION, not the tick step's — the smallest number
    //     of decimals that reproduces the value exactly (capped at 6, and
    //     tolerant of float noise, so 0.1 + 0.2 reads "0.3" and not
    //     "0.30000000000000004"). An author's EXPLICIT `Format.Number d` /
    //     `Format.Percent d` still wins: a declared precision is a statement
    //     about the data, not about the axis, so it holds in both places.
    //   * THE CURRENCY SYMBOL IS KEPT. The ticks drop it because the axis-unit
    //     label states it once; a tip stands alone and must say what it is.
    //
    // Everything else is the shared formatter (`formatValue`), so thousands
    // grouping, the round-half-up rule, the `%` suffix and the sign placement
    // are one implementation across ticks, labels and tips.
    //
    // Phase 3126 — a SHARE is a quotient, with no precision of its own to give,
    // so its readout states one: a tenth of a percent.
    let tipValueText (v: float) : string =
        if shares then
            exactValueText (Some(Format.Percent(Some 1))) v
        else
            exactValueText valueFormat v

    /// The readout for a PER-DATUM mark (a bar, a stack segment, a wedge, a
    /// scatter point): "Series · Category · value". Both leading parts are
    /// untrusted strings straight off the data feed — the renderer's XML escape
    /// is what makes that safe, and it is audited (SANITIZATION.md).
    ///
    /// The series name is the one the LEGEND gives it (`PlottedSeries.Words`),
    /// not the capitalised axis title: the legend is what a reader
    /// cross-references a colour against, so the tip agrees with the legend.
    let datumTip (seriesField: string) (categoryKey: string) (v: float) (style: DrawStyle) : DrawStyle =
        withTip (seriesField + tipSeparator + categoryKey + tipSeparator + tipValueText v) style

    /// The readout for a SERIES-LEVEL mark (a line, an area band or its edge).
    /// THE TIP'S GRANULARITY FOLLOWS THE MARK'S IDENTITY GRANULARITY — Phase
    /// 642 gives one `MarkId` to the whole polyline because one element IS the
    /// whole series, and a single `<title>` on it cannot honestly name one
    /// point's value: SVG resolves the tooltip per ELEMENT, so whichever value
    /// was chosen would be reported for a hover anywhere along the line. The
    /// series name is what that element actually is, so that is what it says.
    /// Per-point readouts on a line need per-point elements, which is geometry
    /// this phase does not add.
    let seriesTip (seriesField: string) (style: DrawStyle) : DrawStyle = withTip seriesField style

    let datumTipWith (seriesField: string) (categoryKey: string) (v: float) (suffix: string) (style: DrawStyle) =
        withTip
            (seriesField
             + tipSeparator
             + categoryKey
             + tipSeparator
             + tipValueText v
             + tipSeparator
             + suffix)
            style

    let intervalTip (seriesField: string) (categoryKey: string) (lo: float) (hi: float) (style: DrawStyle) =
        withTip
            (seriesField
             + tipSeparator
             + categoryKey
             + tipSeparator
             + tipValueText lo
             + intervalDash
             + tipValueText hi)
            style

    { NiceLo = niceLo
      NiceHi = niceHi
      Ticks = ticks
      YDisplayUnit = yDisplayUnit
      YTickText = yTickText
      TipValueText = tipValueText
      DatumTip = datumTip
      DatumTipWith = datumTipWith
      IntervalTip = intervalTip
      SeriesTip = seriesTip
      Right = None
      Scale = scale
      Place = ValueScale.place scale
      SharedZero = true
      Dated = None }

/// Computes `ValueAxis`.
let private valueAxis<'Msg> (style: ChartStyle) (spec: ChartSpec<'Msg>) (data: SeriesData) : ValueAxis =
    // Bars + lines share a zero-anchored domain — deterministic + honest for
    // bars. Stacked domains come from the cumulative partial sums, so the axis
    // covers the stack totals, never a single series' range. An axis of shares is
    // 0 to 1 whatever was drawn on it.
    let nice (scale: ChartYScale option) (lo: float) (hi: float) =
        ValueScale.domain style.TargetTickCount scale lo hi

    let left =
        if data.Normalized then
            nice None 0.0 1.0
        else
            nice spec.YScale data.DataMin data.DataMax

    let leftFormat =
        if data.Normalized then
            Some(Format.Percent None)
        else
            spec.ValueFormat

    match data.RightExtent with
    | None -> axisOver style leftFormat data.Normalized spec.YScale left
    | Some(lo, hi) ->
        let right = nice spec.Y2Scale lo hi
        let sharedZero = spec.YScale.IsNone && spec.Y2Scale.IsNone

        // Two axes that both run from zero meet at it. Where either is scaled another
        // way there is no zero for them to share, so each keeps its own ticks.
        let left, right =
            if sharedZero then
                levelledDomains left right
            else
                left, right

        let axis = axisOver style leftFormat data.Normalized spec.YScale left

        { axis with
            // No tick, and so no gridline, stands for a share that cannot be.
            Ticks =
                if data.Normalized then
                    axis.Ticks |> List.filter (fun t -> t >= 0.0 && t <= 1.0)
                else
                    axis.Ticks
            SharedZero = sharedZero
            Right = Some(axisOver style spec.Y2Format false spec.Y2Scale right) }

/// The x axis in data space: which of the three x readings applies (band, linear numeric, temporal),
/// the day values and x-anchored annotations of a temporal axis, and the x domain, ticks and tick text.
[<RequireQualifiedAccess>]
type private CategoryAxis =
    {
        /// A `Scatter`'s or a `Histogram`'s axis: continuous, over numbers.
        IsNumericX: bool
        /// A continuous axis over dates, or over instants (Phase 3127, D91).
        IsTemporal: bool
        /// Each marker's place: a category's index, or a day or an instant in the axis's
        /// own units. `XBands` is addressed the same way.
        EventMarkers: (float * TextSource option) array
        XBands: (int * float * float * TextSource option) array
        IsContinuousX: bool
        XValues: float array
        XNiceLo: float
        XNiceHi: float
        XTicks: float list
        XTickText: float -> string
        /// Phase 3127 (D91) — for an `Instant` axis ticked within the day, a tick's time
        /// and its day apart, so the day can be written once under the ticks it covers.
        XClock: ((float -> string) * (float -> string)) option
        /// Phase 3128 (D92) — the window the axis is drawn over, as places on it (two
        /// categories' indices, or two values): `None` is the whole axis.
        Window: (float * float) option
        /// Where an end of a window falls on the axis.
        PlaceOf: ChartStop -> float option
        /// Each row's own stretch of the axis: a point, except for a bin.
        Places: (float * float) array
        /// Phase 3130 (D95) — the rows whose bars stand on a time axis, whose slots the
        /// axis is inset for; 0 where it draws no bar. A facet grid's panels share one.
        BarRows: int
    }

    /// Whether the window holds a row.
    member this.Holds(i: int) : bool =
        match this.Window with
        | None -> true
        | Some(lo, hi) -> fst this.Places.[i] >= lo && snd this.Places.[i] <= hi

/// A number as a category is written (`HostPrelude.RowProjection.string_`).
let private numberKey (v: float) : string = string v

/// Computes `CategoryAxis`.
let private categoryAxis<'Msg>
    (window: ChartWindow option)
    (style: ChartStyle)
    (spec: ChartSpec<'Msg>)
    (rows: Row list)
    (data: SeriesData)
    : CategoryAxis =
    let categories = data.Categories
    let rangeBandsDeclared = data.RangeBandsDeclared

    // ── Linear x-scale (Phase 636 — the Scatter arm's numeric x axis) ──
    // Scatter reads the x-field NUMERICALLY and plots on a linear x-domain (the
    // first non-band x-scale arm). The domain is NOT zero-anchored — a scatter's
    // x range carries no baseline semantics (the y domain stays zero-anchored
    // with the other arms, deliberately: one shared y-domain rule).
    let isNumericX = ChartColumns.hasNumberAxis spec

    // ── Temporal x-scale (Phase 882 — the SECOND non-band x-scale) ──
    //
    // DECLARED, never inferred. `ChartSpec.XScale = Temporal` is the author
    // saying "this column is dates"; the language then GROUNDS that claim
    // against the statically-known column type (FUARAN097) wherever it can.
    // Inference was the alternative and is wrong twice over: the schema is
    // statically known only for an embedded table with an EMPTY pipeline
    // (FUARAN086's window), so an inferred axis would make the same tree draw a
    // band axis or a temporal one depending on where its rows came from — a
    // picture that depends on data PROVENANCE — and sniffing the cell strings
    // for an ISO-8601 shape is the guess-dressed-as-a-rule §4e refused. Absent
    // is `Category`, which is every pre-882 chart, byte-for-byte.
    //
    // Pie is excluded because it HAS no x axis: a temporal declaration there is
    // dead intent the polar arm cannot honour, and neutralising it here keeps
    // the pie geometry free of a scale it never reads.
    let isTemporal = drawsTimeAxis spec

    /// Each row's x as a DAY NUMBER, read off the same string projection the
    /// band arms label with — which is exactly the canonical ISO-8601 form a
    /// `Cell.Date` / `Cell.Timestamp` carries through the row bridge. So the
    /// mark identity below keeps the ISO string while the geometry uses the
    /// integer, and neither has to be derived from the other.
    let isInstant = spec.XScale = Some ChartXScale.Instant

    let timeValues: float[] =
        if isTemporal then
            categories |> Array.map (ChartColumns.timePlace spec >> Option.defaultValue 0.0)
        else
            [||]

    // ── Event markers (Phase 1491 — §4l) ─────────────────────────────────────
    //
    // The vertical half of the annotation family, in DOCUMENT ORDER within its
    // own case — which is what `<n>` in the mark id `annotation|event|<n>`
    // indexes, and why a reference line landing between two of these never
    // renumbers them.
    //
    // ONE FORM PER CHART, which is what lets the resolved address be a single
    // `int`. §4l rule 1 admits a `Category` key on a BAND axis and a `Date`
    // under a TEMPORAL one, and those two axes are mutually exclusive — so every
    // marker this lowering admits carries the chart's one form, and the int is a
    // BAND INDEX under `bandX` and a DAY NUMBER under `isTemporal`.
    //
    // PIE IS NEUTRALISED and Scatter's numeric x admits neither form, on Phase
    // 1490's treatment of the value-axis address and Phase 882's of `xScale`
    // before it: a polar arm has no x axis at all, and a continuous NUMERIC x
    // has neither bands to name nor a calendar to name a day in. Drawing at a
    // position the axis does not have would be an assertion about a space the
    // picture lacks.
    //
    // THE DROPS HERE ARE THE THIRD GATE, not the first. A mismatched form is
    // refused pre-emit (FUARAN139) and an unparseable date at the wire boundary
    // and pre-emit both (FUARAN140); an ungrounded or duplicated key is
    // FUARAN138. What the filtering buys is that a lowering handed one anyway —
    // through a construction site none of those sits on — stays TOTAL and draws
    // the chart it can. A DUPLICATED key resolves to the FIRST matching band,
    // deterministically: the picture is then well-defined even though the
    // validator is right to refuse it, which is exactly the division of labour
    // the non-finite filter above already draws.
    let bandX =
        not isTemporal
        && not isNumericX
        && (match spec.Kind with
            | ChartKind.Pie
            | ChartKind.Donut -> false
            | _ -> true)

    let eventMarkers: (float * TextSource option)[] =
        spec.Annotations
        |> Option.defaultValue []
        |> List.choose (fun a ->
            match a with
            | ChartAnnotation.EventMarker(ChartAnnotationX.Category key, label) when bandX ->
                categories
                |> Array.tryFindIndex (fun c -> c = key)
                |> Option.map (fun i -> float i, label)
            | ChartAnnotation.EventMarker(ChartAnnotationX.Date iso, label) when isTemporal ->
                ChartColumns.timePlace spec iso |> Option.map (fun at -> at, label)
            | _ -> Option.None)
        |> List.toArray

    /// The X-AXIS bands (Phase 1492), as `(index, from, to, label)` with the two
    /// addresses RESOLVED to the chart's one form — a band index under `bandX`,
    /// a day number under `isTemporal` — exactly as `eventMarkers` resolves its
    /// single address, and for the same reason: §4l rule 1 makes the two axis
    /// forms mutually exclusive, so one `int` per end is the whole vocabulary.
    ///
    /// BOTH ENDS MUST BE THE SAME FORM. A `Category` paired with a `Date` is a
    /// mismatch FUARAN139 refuses; here it simply yields no band, because half a
    /// pair addresses no interval.
    ///
    /// The pair is NORMALISED (`min`/`max`) on `valueBands`' argument: an
    /// unordered pair is refused by two gates upstream, and a lowering handed
    /// one anyway draws the region named rather than an inverted rectangle.
    let xBands: (int * float * float * TextSource option)[] =
        let resolve (at: ChartAnnotationX) : float option =
            match at with
            | ChartAnnotationX.Category key when bandX ->
                categories |> Array.tryFindIndex (fun c -> c = key) |> Option.map float
            | ChartAnnotationX.Date iso when isTemporal -> ChartColumns.timePlace spec iso
            | _ -> Option.None

        rangeBandsDeclared
        |> Array.choose (fun (i, range, label) ->
            match range with
            | ChartAnnotationRange.XRange(a, b) ->
                match resolve a, resolve b with
                | Some x, Some y -> Some(i, min x y, max x y, label)
                | _ -> Option.None
            | _ -> Option.None)

    /// The x axis is CONTINUOUS (Phase 903's split) on exactly two arms: the
    /// Scatter arm's numeric x and a temporal x. Everything keyed off this —
    /// tick marks AT the value, vertical gridlines, marks placed by value rather
    /// than by band index — follows from that one property rather than from a
    /// list of kinds.
    let isContinuousX = isNumericX || isTemporal

    let xValues =
        if isTemporal then
            timeValues
        elif spec.Kind = ChartKind.Histogram then
            data.Bins |> Array.map (fun (lo, hi) -> (lo + hi) / 2.0)
        elif isNumericX then
            // A MISSING x (Phase 2809) has no position: it is NaN here, read by
            // nothing but the domain's filter below and the marks' skip.
            rows
            |> List.map (fun r -> presentValueOf r spec.XField |> Option.defaultValue nan)
            |> List.toArray
        else
            [||]

    // ── The window (Phase 3128, D92) ─────────────────────────────────────────
    //
    // A zoomed chart is every row placed over a shorter axis and then cut at the
    // plot's edges (`PlotCut`), so what is drawn inside the window is what the whole
    // chart draws there, and a line runs on towards its next point outside. The
    // window's ends are the axis's ends: nothing widens them.
    let placeOf (stop: ChartStop) : float option =
        match stop with
        | ChartStop.Text text when isTemporal -> ChartColumns.timePlace spec text
        | ChartStop.Number v when isNumericX && not (System.Double.IsNaN v || System.Double.IsInfinity v) -> Some v
        | _ when isContinuousX -> None
        | ChartStop.Text text -> categories |> Array.tryFindIndex (fun c -> c = text) |> Option.map float
        | ChartStop.Number v ->
            let text = numberKey v
            categories |> Array.tryFindIndex (fun c -> c = text) |> Option.map float

    let places: (float * float)[] =
        if data.Bins.Length > 0 then data.Bins
        elif isContinuousX then xValues |> Array.map (fun x -> x, x)
        else categories |> Array.mapi (fun i _ -> float i, float i)

    let window =
        window
        |> Option.filter (fun _ -> bandX || isContinuousX)
        |> Option.bind (resolveWindow isContinuousX placeOf places)

    /// §4l rule 3 on the X axis — A TEMPORAL ADDRESS ENTERS THE EXTENT, before
    /// the ticks are chosen, on the same terms the row dates do. A launch marked
    /// a month after the last datum is still drawn, and the axis says so; the
    /// alternative would clamp it to the data's own last day, drawing the event
    /// at a date that is not the date declared.
    ///
    /// A CATEGORY ADDRESS WIDENS NOTHING, and the asymmetry is §4l's rather than
    /// an inconsistency: a band axis's domain IS the set of keys in the rows, so
    /// a key outside it is not a wider axis but an ungrounded reference — which
    /// is why that form is grounded (FUARAN138) and this one is not.
    ///
    /// This does NOT reopen §4h's no-nicing rule: the marker's day joins the
    /// data whose extent the domain is, and the domain is still not snapped
    /// outward to a calendar boundary.
    let domainTimes: float[] =
        match window with
        | Some(lo, hi) when isTemporal -> [| lo; hi |]
        | _ when isTemporal ->
            // Phase 1492 — a temporal BAND's two days join the extent on the
            // same rule, and it is the sharper case: a recession band whose end
            // lies past the last datum would otherwise be silently truncated at
            // the plot's right edge, which reads as the recession ENDING there.
            Array.concat
                [ timeValues
                  eventMarkers |> Array.map fst
                  data.HandleReach
                  xBands |> Array.collect (fun (_, a, b, _) -> [| a; b |]) ]
        | _ -> [||]

    /// The chosen calendar rung, on a temporal axis only. ONE value decides both
    /// the tick positions and the label format, so the two cannot disagree about
    /// the axis's granularity.
    let temporalStep: Instants.Step option =
        if isTemporal then
            // `domainDays`, not `dayValues` — the extent the ticks are chosen
            // for includes any event marker's own date (§4l rule 3), so a rung
            // is picked for the axis the reader will actually see.
            let maxTicks = int style.TargetTickCount + 1

            if isInstant then
                let lo, hi = Instants.domain domainTimes
                Some(Instants.chooseStep maxTicks lo hi)
            else
                let lo, hi = Temporal.domain (Array.map int domainTimes)
                Some(Instants.Step.Calendar(Temporal.chooseStep maxTicks lo hi))
        else
            None

    let xNiceLo, xNiceHi, xStep, xTicks =
        match temporalStep with
        | Some step when isInstant ->
            let lo, hi = Instants.domain domainTimes
            lo, hi, 1.0, Instants.ticks step lo hi
        | Some(Instants.Step.Calendar step) ->
            // The domain is the data's own extent (rule 2) — deliberately NOT
            // nice-d outward — and the ticks are the calendar-aligned instants
            // inside it. `xStep` carries the rung's NOMINAL length, which is
            // what the label format reads.
            let lo, hi = Temporal.domain (Array.map int domainTimes)

            float lo, float hi, Temporal.nominalDays step, (Temporal.ticks step lo hi |> List.map float)
        | _ ->
            if isNumericX then
                // Phase 2654 — an x reference line's value joins the x domain,
                // §4l rule 3 on the x axis: a quadrant line beyond every point is
                // still drawn, and the axis says so.
                let presentXs =
                    Array.append
                        ((if spec.Kind = ChartKind.Histogram then
                              data.Bins |> Array.collect (fun (lo, hi) -> [| lo; hi |])
                          else
                              xValues)
                         |> Array.filter (fun x -> not (System.Double.IsNaN x)))
                        (Array.append (data.ReferenceLinesX |> Array.map fst) data.HandleReach)

                if Option.isSome window then
                    let lo, hi = window.Value
                    let _, _, step, ticks = niceDomain style.TargetTickCount lo hi
                    lo, hi, step, ticks |> List.filter (fun t -> t >= lo && t <= hi)
                elif Array.isEmpty presentXs then
                    niceDomain style.TargetTickCount 0.0 1.0
                else
                    niceDomain style.TargetTickCount (Array.min presentXs) (Array.max presentXs)
            else
                0.0, 1.0, 1.0, []

    // The Scatter arm's x IS a value axis, so its ticks take the same canonical
    // formatter (Phase 876) — thousands separators + step-derived decimals.
    // `ValueFormat` is deliberately NOT applied to it: one declared meaning
    // cannot be true of two different measures (a "height vs weight" scatter
    // does not have pounds on both axes), and there is no second axis-unit slot
    // to state an x display unit in until the axis-title phase lands.
    //
    // A TEMPORAL tick takes the calendar label instead (Phase 882) — the same
    // one-formatter-per-axis discipline over a different vocabulary: the number
    // formatter has nothing true to say about a date.
    let xTickText (v: float) : string =
        match temporalStep with
        | Some step when isInstant -> Instants.label step v
        | Some(Instants.Step.Calendar step) -> Temporal.label step (int v)
        | _ -> formatValue None 1.0 false xStep v

    let xClock =
        match temporalStep with
        | Some(Instants.Step.Clock stepMs) -> Some(Instants.timeText stepMs, Instants.dayText)
        | _ -> None

    { IsNumericX = isNumericX
      IsTemporal = isTemporal
      EventMarkers = eventMarkers
      XBands = xBands
      IsContinuousX = isContinuousX
      XValues = xValues
      XNiceLo = xNiceLo
      XNiceHi = xNiceHi
      XTicks = xTicks
      XTickText = xTickText
      XClock = xClock
      Window = window
      PlaceOf = placeOf
      Places = places
      BarRows =
        if
            isTemporal
            && data.Plotted |> Array.exists (fun s -> s.Kind = ChartSeriesKind.Bar)
        then
            match window with
            | Some(lo, hi) ->
                places
                |> Array.filter (fun (from, till) -> from >= lo && till <= hi)
                |> Array.length
            | None -> places.Length
        else
            0 }

/// The frame the plot sits in, as far as it can be decided before the legend: the text sizes, the axis
/// titles and subtitle band, the top and left margins, and the pie arm's values and refusal.
[<RequireQualifiedAccess>]
type private Frame =
    {
        TickSize: float
        TitleSize: float
        SubtitleSize: float
        LineHeight: float
        WidestOf: string seq -> float
        XTitle: TextSource option
        YTitle: TextSource option
        /// Phase 3127 (D91) — what each title says of its axis, after its own words and
        /// kept when they are cut: the scale, or that the times are UTC.
        XTitleSuffix: string
        YTitleSuffix: string
        Y2TitleSuffix: string
        SubtitleBand: float
        MarginTop: float
        YTickLabelText: float -> string
        PlotX0: float
        /// Phase 3126 — the right axis's title, its tick text as drawn, and the
        /// width its ticks and title take beside the plot: 0 with no right axis.
        Y2Title: TextSource option
        Y2TickLabelText: float -> string
        Y2Band: float
        /// The pie's values, one per category; `None` is missing or withheld
        /// (Phase 2809) and takes no share of the total.
        PieValues: float option array
        PieRefused: bool
        PieFractions: float array
    }

/// What an axis's title says of its scale (Phase 3127, D91): a logarithmic axis read as
/// a linear one is misread, and its ticks alone are easily missed.
let private scaleWords (axis: ValueAxis) : string =
    match axis.Scale with
    | Some ChartYScale.Log10 -> " (log scale)"
    | Some(ChartYScale.SymLog _) -> " (symmetric log scale)"
    | Some ChartYScale.IncludeZero
    | Some ChartYScale.FitData
    | Some ChartYScale.Temporal
    | Some ChartYScale.Instant
    | None -> ""

/// Computes `Frame`.
let private frame<'Msg>
    (style: ChartStyle)
    (spec: ChartSpec<'Msg>)
    (data: SeriesData)
    (valueAxis: ValueAxis)
    (categoryAxis: CategoryAxis)
    : Frame =
    let series = data.Series
    let m = data.M
    let isPie = data.IsPie
    let ticks = valueAxis.Ticks
    let yTickText = valueAxis.YTickText
    let isTemporal = categoryAxis.IsTemporal
    let isInstant = isTemporal && spec.XScale = Some ChartXScale.Instant

    // ── Text-metric layout (Phase 879) ───────────────────────────────────────
    //
    // Everything below reads `TextMetrics` and nothing reads a font. The four
    // decisions, in dependency order: the LEFT margin (from the widest formatted
    // y tick), the band pitch that follows from it, the category-label TILT
    // (from the widest category name against that pitch), and the BOTTOM margin
    // the chosen tilt needs to fall into.

    let tickSize = style.TickFontSize
    let titleSize = style.TitleFontSize
    let subtitleSize = style.SubtitleFontSize
    let lineHeight = TextMetrics.lineHeight tickSize style.TextLineHeightFactor

    let widestOf (texts: string seq) : float =
        texts |> Seq.fold (fun acc t -> max acc (TextMetrics.width tickSize t)) 0.0

    // ── Axis names + subtitle (Phase 878) ────────────────────────────────────
    //
    // Resolved HERE, before any margin, because both margins have to reserve a
    // line for text whose presence is decided by these three fields — the left
    // margin for the rotated y-axis title, the top margin for the subtitle. The
    // same dependency Phase 879 established when the bottom margin started
    // reserving the x-axis title's line.
    /// Phase 882 wires §4e's date-axis rule: a SELF-EVIDENT DATE AXIS SUPPRESSES
    /// ITS DEFAULT TITLE — an axis reading "Jan Feb Mar" does not need the word
    /// "Date" beneath it. Two boundaries, both stated when the rule was written
    /// down and both kept: it applies to the FALLBACK only (an explicit `XTitle`
    /// is the author overriding the default and always draws), and it suppresses
    /// the TITLE, never the axis. The declaration is what made it wirable —
    /// nothing before 882 could tell a date column from a string one, which is
    /// why 878 recorded the rule instead of shipping it.
    let xTitle =
        if isInstant && Option.isNone spec.XTitle then
            Some(TextSource.Literal "UTC")
        elif isTemporal && Option.isNone spec.XTitle then
            None
        else
            axisTitleOf spec.XTitle spec.XField

    // The y fallback is the capitalised FIRST y-field (Phase 3126: the first
    // series read against that axis, by its label where it has one; and on an
    // axis of shares, which measures no series, what it does measure). It is the honest answer
    // to "what is on this axis", where the retired `"Value"` literal named
    // neither the measure nor its unit — and it makes ONE rule cover both axes
    // rather than a rule for x and a constant for y. The multi-series chart is
    // the case it serves least well; there the legend already names every
    // series, and an author plotting genuinely different measures should
    // declare `YTitle`, which is precisely why the field exists.
    let titleOn (secondary: bool) (declared: TextSource option) : TextSource option =
        match data.Plotted |> Array.tryFind (fun s -> s.Secondary = secondary) with
        | Some first -> axisTitleOf (declared |> Option.orElse first.Label) first.Field
        | None -> declared

    let yTitle =
        if data.Normalized then
            axisTitleOf spec.YTitle "Share of total"
        else
            titleOn false spec.YTitle

    let y2Title =
        match valueAxis.Right with
        | Some _ -> titleOn true spec.Y2Title
        | None -> None

    // ── Top margin ──
    // A subtitle takes one line under the visible title, and EVERYTHING below
    // it in the top band moves down by exactly that line: the legend row, the
    // display-unit slot, and the plot itself (so on the Pie arm the wedge
    // centre moves too). Reserved only when a subtitle is present, so a chart
    // without one keeps the pre-878 layout byte-for-byte.
    let subtitleBand =
        match spec.Subtitle with
        | Some _ -> TextMetrics.lineHeight subtitleSize style.TextLineHeightFactor
        | None -> 0.0

    let marginTop = r2 (style.MarginTop + subtitleBand)

    // ── Left margin ──
    // The tick column must clear `TickLabelGap` from the spine and
    // `AxisLabelPadding` from the canvas edge. The ceiling is a share of the
    // canvas; a tick column that would breach it is TRUNCATED (never allowed to
    // eat the plot), which is why the truncation budget is derived from the
    // ceiling — a constant — and not from the margin it is about to decide.
    let leftCeiling = style.MarginLeftMaxShare * style.Width

    // Phase 878 — the rotated y-axis title occupies one LINE of the left
    // margin, outboard of the tick column. Only its line height (plus the
    // padding beside it) is reserved here: the title is rotated, so its LENGTH
    // runs vertically and is bounded against the plot height further down. That
    // is what keeps this acyclic — exactly the shape Phase 879 gave the x-axis
    // title's line in the bottom margin.
    let titleBandOf (title: TextSource option) : float =
        match title with
        | Some _ -> lineHeight + style.AxisLabelPadding
        | None -> 0.0

    let yTitleBand = titleBandOf yTitle

    let boundedTickText (titleBand: float) (tickText: float -> string) (v: float) : string =
        let budget =
            max 0.0 (leftCeiling - style.TickLabelGap - style.AxisLabelPadding - titleBand)

        TextMetrics.truncateToWidth tickSize budget (tickText v)

    let yTickLabelText = boundedTickText yTitleBand yTickText

    let requiredLeft =
        style.TickLabelGap
        + widestOf (ticks |> List.map yTickLabelText)
        + style.AxisLabelPadding
        + yTitleBand

    let marginLeft = r2 (max style.MarginLeft (min leftCeiling requiredLeft))

    let plotX0 = marginLeft

    // ── The right axis's band (Phase 3126, D90) ──
    // The left margin's own rule turned: the ticks clear the spine and the outer
    // edge by the same constants, the title takes one line outboard of them, and
    // the same ceiling truncates a column that would eat the plot.
    let y2TickLabelText, y2Band =
        match valueAxis.Right with
        | None -> (fun _ -> ""), 0.0
        | Some right ->
            let titleBand = titleBandOf y2Title
            let text = boundedTickText titleBand right.YTickText

            let required =
                style.TickLabelGap
                + widestOf (right.Ticks |> List.map text)
                + style.AxisLabelPadding
                + titleBand

            text, r2 (min leftCeiling required)

    // ── Legend placement (Phase 880; BAND overflow fallback 2026-08-18) ──────
    //
    // ONE legend with four placements, resolved HERE — AFTER the left margin,
    // whose `plotX0` is where a band packs FROM, and before the plot's right
    // edge, because a `Right` legend's column width is an INPUT to the plot
    // rectangle and a `Bottom` legend's band is an input to the bottom margin.
    // Same acyclicity discipline the text metrics established: everything the
    // layout reads is computed before the layout that reads it. Phase 880
    // resolved this block above ALL the margins; the overflow rule moved it
    // below the LEFT one, because that is where the band's available width
    // comes from. Nothing between the two reads the legend, so the block moved
    // whole and not one term of it changed.
    //
    // The pie arm's shares are resolved here for the same reason: its legend
    // labels carry them ("name (NN%)"), so they are layout input, not output.
    // (`isPie` itself moved UP to the value-domain block in Phase 1490, which
    // needs the same answer earlier; nothing else about this block changed.)
    let pieValues = if isPie && m = 1 then series.[0] else [||]

    let pieTotal = pieValues |> Array.choose id |> Array.sum

    // The Phase-638 bounded-v1 guard, unchanged and merely lifted: exactly one
    // series, no negative value, a positive total. A refused pie draws no
    // geometry AND no legend — a legend for a picture that was refused would be
    // a claim about data the drawing declined to show.
    let pieRefused =
        isPie
        && (m <> 1
            || pieValues |> Array.exists (fun v -> v |> Option.exists (fun v -> v < 0.0))
            || pieTotal <= 0.0)

    let pieFractions =
        if isPie && not pieRefused then
            // A missing or withheld category's share is NOTHING, so its wedge
            // is not drawn and the released shares are of the released total.
            pieValues |> Array.map (fun v -> (v |> Option.defaultValue 0.0) / pieTotal)
        else
            [||]

    { TickSize = tickSize
      TitleSize = titleSize
      SubtitleSize = subtitleSize
      LineHeight = lineHeight
      WidestOf = widestOf
      XTitle = xTitle
      YTitle = yTitle
      XTitleSuffix = (if isInstant && spec.XTitle.IsSome then " (UTC)" else "")
      YTitleSuffix = scaleWords valueAxis
      Y2TitleSuffix = valueAxis.Right |> Option.map scaleWords |> Option.defaultValue ""
      SubtitleBand = subtitleBand
      MarginTop = marginTop
      YTickLabelText = yTickLabelText
      PlotX0 = plotX0
      Y2Title = y2Title
      Y2TickLabelText = y2TickLabelText
      Y2Band = y2Band
      PieValues = pieValues
      PieRefused = pieRefused
      PieFractions = pieFractions }

/// The legend, measured: its entries, the position it takes once the band is known to fit, and the
/// column width or band height the plot gives up to it.
[<RequireQualifiedAccess>]
type private LegendLayout =
    {
        LegendEntries: (string * string) array
        /// Phase 3126 — the entries drawn as a label whose text is not known here
        /// (a bound or a translated one), index-aligned: it is drawn as authored,
        /// and measured by the column's name.
        LegendLabels: TextSource option array
        /// Phase 3126 — whether each entry's swatch is a short line in the series'
        /// own stroke rather than a square.
        LineSwatches: bool array
        /// Phase 2809 — each entry's swatch paint, index-aligned with
        /// `LegendEntries`: the entry's colour, or, for a WITHHELD pie category,
        /// the outlined placeholder carrying that datum's mark and readout.
        SwatchStyles: DrawStyle array
        /// Phase 3128 — the entries of muted series, drawn hollow and faint.
        Muted: bool array
        /// Each entry's row and x in a band.
        BandPlaces: (int * float) array
        /// What a `Top` band's rows past the first add to the top margin.
        LegendTopRowsH: float
        /// The width a declared band's entries pack to and the width it had,
        /// when they did not fit and the legend fell back to the column.
        BandOverflow: (float * float) option
        LegendPos: ChartLegendPosition
        LegendTexts: string array
        LegendColumnW: float
        LegendBandH: float
    }

/// Computes `LegendLayout`.
let private legendLayout<'Msg>
    (style: ChartStyle)
    (spec: ChartSpec<'Msg>)
    (data: SeriesData)
    (frame: Frame)
    (endsAdmitted: bool)
    : LegendLayout =
    let categories = data.Categories
    let plotted = data.Plotted
    let isPie = data.IsPie
    let tickSize = frame.TickSize
    let lineHeight = frame.LineHeight
    let widestOf = frame.WidestOf
    let plotX0 = frame.PlotX0
    let pieRefused = frame.PieRefused
    let pieFractions = frame.PieFractions

    /// The legend's rows in draw order — `(colour, label)`. TWO sources, ONE
    /// shape, which is what Phase 880 unified: the cartesian arms legend their
    /// SERIES and only when there is more than one (with a single series the
    /// title already names it — the pre-880 rule, preserved exactly), while the
    /// pie arm legends its CATEGORIES, which is why a single-series pie legends
    /// and a single-series bar does not. Before this phase these were two
    /// separate emitters with two separate constant sets, and only one of them
    /// could honour a position.
    // Phase 3126 — a series is legended when there is another beside it, or when
    // its name must say a role or an axis. Where the chart draws more than one kind
    // of mark, or a role a line shows by its stroke, a line's swatch is a line.
    // Phase 2809 (D38) — on the pie a MISSING category has no entry at all (a
    // `0%` entry would be the zero the gap rule removes), and a WITHHELD one has
    // the entry `name (withheld)`, whose outlined swatch IS the datum's
    // placeholder: the polar arm has no zero line to centre one on.
    let lineSwatches =
        not isPie
        && (plotted |> Array.distinctBy _.Kind |> Array.length > 1
            || plotted |> Array.exists (fun s -> s.Role <> ChartSeriesRole.Actual))

    let entriesWithSwatches: ((string * string) * DrawStyle)[] =
        if isPie then
            if pieRefused then
                [||]
            else
                pieFractions
                |> Array.mapi (fun i f ->
                    if data.Withheld.[i] then
                        Some(
                            (colourFor style i, sprintf "%s (%s)" categories.[i] withheldWord),
                            withheldStyle style
                            |> withMark plotted.[0].Field categories.[i]
                            |> withheldTip plotted.[0].Words categories.[i]
                        )
                    elif Option.isNone frame.PieValues.[i] then
                        None
                    else
                        // Routed through the canonical formatter (Phase 876) — one
                        // rounding + rendering rule for every number this module
                        // prints. A share is a whole percent, so the shipped `NN%`
                        // shape is unchanged.
                        let pct = formatValue None 1.0 false 1.0 (f * 100.0)

                        Some(
                            (colourFor style i, sprintf "%s (%s%%)" categories.[i] pct),
                            styleFill (colourFor style i)
                        ))
                |> Array.choose id
        elif plotted.Length > 1 || plotted |> Array.exists (fun s -> s.Qualifier <> "") then
            plotted
            |> Array.mapi (fun j s ->
                (colourFor style j, s.Words),
                if data.Muted.[j] then
                    { styleStroke (colourFor style j) style.AxisStrokeWidth with
                        Fill = Some(Binding.Static(Some "none")) }
                elif lineSwatches && s.Kind = ChartSeriesKind.Line then
                    lineStyle style s (colourFor style j)
                else
                    fillStyle style s (colourFor style j))
        else
            [||]

    let legendEntries: (string * string)[] = entriesWithSwatches |> Array.map fst

    /// The placement the author ASKED FOR: their explicit `ChartSpec` value
    /// where there is one, else the host style's default. With no entries at
    /// all the answer is `None` whatever either of them said — so an explicit
    /// position on a single-series chart still draws nothing, and, more to the
    /// point, reserves no space.
    let requestedPos =
        if Array.isEmpty legendEntries then
            ChartLegendPosition.None
        else
            let ends = ChartLegendPosition.EndsWithSeries

            // Where names cannot stand at the ends of lines, the style's own legend has
            // them, or the column where the style too says the ends.
            match spec.LegendPosition |> Option.defaultValue style.LegendPosition with
            | position when position <> ends || endsAdmitted && ChartColumns.onlyLines spec -> position
            | _ when style.LegendPosition <> ends -> style.LegendPosition
            | _ -> ChartLegendPosition.Right

    /// A BAND entry's PITCH: the swatch's label offset, the label's own natural
    /// width, and the gap before the next entry. Read by the overflow predicate
    /// AND by the band emitter far below — one expression, deliberately, so the
    /// rule can never decide against geometry the drawing does not use. The name
    /// is the untruncated one, because a band never truncates.
    let bandEntryWidth (t: string) : float =
        style.LegendLabelOffsetX + TextMetrics.width tickSize t + style.LegendEntryGap

    /// The width a BAND has to pack into: from the plot's left edge, where the
    /// band starts, to the plot's right edge — which on a band arm is the canvas
    /// less the right margin, since a band reserves no column and
    /// `legendColumnW` is 0 there by construction. So the term is not circular,
    /// and it is the PLOT's width rather than the canvas-minus-declared-margins
    /// width: the band packs from `plotX0`, the autosized left margin, not from
    /// `style.MarginLeft`.
    let bandAvailableW = style.Width - max style.MarginRight frame.Y2Band - plotX0

    /// A name cut to `budget`. Phase 3126 — it is the NAME that is cut: what
    /// follows it says which axis or role the colour stands for, and nothing else
    /// in the legend does.
    let boundedName (budget: float) (j: int) (t: string) : string =
        let qualifier = if isPie then "" else plotted.[j].Qualifier

        if qualifier = "" || TextMetrics.width tickSize t <= budget then
            TextMetrics.truncateToWidth tickSize budget t
        else
            TextMetrics.truncateToWidth
                tickSize
                (max 0.0 (budget - TextMetrics.width tickSize qualifier))
                (t.Substring(0, t.Length - qualifier.Length))
            + qualifier

    /// **The BAND overflow rule (operator decision, 2026-08-18).** An explicit
    /// `Top` or `Bottom` legend whose entries do not pack into one band row
    /// FALLS BACK TO THE RIGHT-HAND COLUMN. A band's width is the SUM of its
    /// entries, so it runs off the canvas once the names are long enough or
    /// numerous enough — and truncating any one name cannot fix a sum, which is
    /// why Phase 879's per-entry natural pitch and Phase 880's repositioning
    /// both left it standing.
    ///
    /// The column never loses information, never grows the band unboundedly, and
    /// reuses layout that already shipped. The two alternatives were considered
    /// and DECLINED: a second row grows the reserved band and moves the plot
    /// rectangle with the entry COUNT (chrome sliding under a data refresh, the
    /// thing this module's mark-identity rule exists to avoid); a refusal past a
    /// computed entry count loses the legend entirely, when the author's intent —
    /// a visible legend — is honourable at a different edge. So `Top`/`Bottom`
    /// mean "band if it fits, column if it cannot"; the wire is unchanged.
    ///
    /// The comparison is against the packed sum INCLUDING the last entry's
    /// trailing `LegendEntryGap`, exactly as the emitter computes it — that gap
    /// is the clearance to the right margin, so a legend whose ink would fit but
    /// whose clearance would not is treated as overflowing. Strict `>`, so an
    /// exact fit stays a band. And the fallback is UNIFORM: the whole legend
    /// moves, never a split across two edges.
    ///
    /// Phase 3126 — a legend whose names say a role or an axis wraps before it
    /// falls back: such names are long, and the column they would need takes the
    /// room a right axis has already taken from the plot. The entries fill each row
    /// in turn, up to `LegendBandMaxRows`; a name longer than a row is cut to it.
    let bandNames, bandPlaces, bandWraps =
        let wraps = not isPie && plotted |> Array.exists (fun s -> s.Qualifier <> "")

        let names =
            legendEntries
            |> Array.mapi (fun j (_, t) ->
                if wraps then
                    boundedName (bandAvailableW - style.LegendLabelOffsetX) j t
                else
                    t)

        let places, _ =
            names
            |> Array.mapFold
                (fun (row, x) t ->
                    let w = bandEntryWidth t

                    let row, x =
                        if wraps && x > 0.0 && x + w > bandAvailableW then
                            row + 1, 0.0
                        else
                            row, x

                    (row, plotX0 + x), (row, x + w))
                (0, 0.0)

        names, places, wraps && Array.forall (fun (row, _) -> row < style.LegendBandMaxRows) places

    let bandOverflow =
        match requestedPos with
        | ChartLegendPosition.Top
        | ChartLegendPosition.Bottom when not bandWraps ->
            let packed = legendEntries |> Array.sumBy (fun (_, t) -> bandEntryWidth t)

            if packed > bandAvailableW then
                Some(packed, bandAvailableW)
            else
                None
        | _ -> None

    /// The placement actually used.
    let legendPos =
        if Option.isSome bandOverflow then
            ChartLegendPosition.Right
        else
            requestedPos

    /// COLUMN arms: the widest label decides the column, bounded by
    /// `LegendColumnMaxShare` of the canvas and truncated beyond it — the
    /// margin autosizes' posture, adopted for the same reason. A name with no
    /// bound is a data problem the layout should report by truncating, not
    /// absorb by shrinking the picture.
    let legendNameBudget =
        max
            0.0
            (style.LegendColumnMaxShare * style.Width
             - style.LegendLabelOffsetX
             - style.LegendColumnGap)

    let legendTexts =
        match legendPos with
        | ChartLegendPosition.Right
        | ChartLegendPosition.EndsWithSeries ->
            legendEntries |> Array.mapi (fun j (_, t) -> boundedName legendNameBudget j t)
        // A BAND arm packs at each entry's NATURAL width and never
        // truncates: the overflow it can suffer is in the SUM, not in one
        // name, so truncating would cost information without fixing
        // anything. A band that cannot pack falls back to the column above
        // — and then this arm is `Right`, so the budget applies after all.
        | _ -> bandNames

    /// The height of a band's rows past the first.
    let bandRowsH =
        style.LegendRowPitchY
        * float (bandPlaces |> Array.fold (fun last (row, _) -> max last row) 0)

    let legendColumnW =
        match legendPos with
        | ChartLegendPosition.Right -> r2 (style.LegendColumnGap + style.LegendLabelOffsetX + widestOf legendTexts)
        | ChartLegendPosition.EndsWithSeries -> r2 (style.LegendColumnGap + widestOf legendTexts)
        | _ -> 0.0

    /// The `Bottom` band's height — one line plus its padding, reserved BELOW
    /// everything the bottom margin's autosize already accounts for (the x-axis
    /// title's line included), so the two computations never contend for the
    /// same pixels. The exact mirror of `subtitleBand` at the top: one term
    /// that shifts the whole band, present only when the arm is.
    let legendBandH =
        match legendPos with
        | ChartLegendPosition.Bottom -> r2 (lineHeight + style.AxisLabelPadding + bandRowsH)
        | _ -> 0.0

    let ofSeries (absent: 'T) (read: PlottedSeries -> 'T) : 'T array =
        legendEntries
        |> Array.mapi (fun j _ -> if isPie then absent else read plotted.[j])

    { LegendEntries = legendEntries
      LegendLabels =
        ofSeries None (fun s ->
            match s.Label with
            | Some(TextSource.Literal _)
            | None -> None
            | Some _ when s.Qualifier <> "" -> None
            | Some label -> Some label)
      LineSwatches =
        ofSeries false (fun s -> lineSwatches && s.Kind = ChartSeriesKind.Line)
        |> Array.mapi (fun j line -> line && not data.Muted.[j])
      Muted = legendEntries |> Array.mapi (fun j _ -> not isPie && data.Muted.[j])
      SwatchStyles = entriesWithSwatches |> Array.map snd
      BandPlaces = bandPlaces
      LegendTopRowsH =
        if legendPos = ChartLegendPosition.Top then
            bandRowsH
        else
            0.0
      BandOverflow = bandOverflow
      LegendPos = legendPos
      LegendTexts = legendTexts
      LegendColumnW = legendColumnW
      LegendBandH = legendBandH }

/// The plot rectangle and the two pixel scales: the band geometry, the x-label tilt and the bottom
/// margin it needs, and `yScale` / `xScale` from data space to canvas coordinates.
[<RequireQualifiedAccess>]
type private PlotArea =
    {
        PlotX1: float
        PlotW: float
        BandW: float
        /// The category at the plot's left edge: 0 unless the axis is windowed.
        FirstBand: int
        CentreX: int -> float
        BoundaryX: int -> float
        TiltDegrees: float
        XLabelTexts: string array
        PlotY0: float
        PlotY1: float
        PlotH: float
        YScale: float -> float
        /// Phase 3126 — the right axis's scale; the left's own with no right axis.
        Y2Scale: float -> float
        /// Phase 3127 (D91) — the labels the x axis was to write before any was cut, and
        /// the days written in a second row under the times, each with its place.
        XLabelsAuthored: string array
        XDays: (float * string) list
        XScaleRaw: float -> float
        XScale: float -> float
    }

/// Ticks' words along an axis that runs across: every tick that can carry its own and
/// stand clear of the next, by the smallest stride that lets them, the rest `""`. With
/// `dayText` a second row under them names the day where it changes, kept inside the
/// canvas and clear of the next name too.
let private spacedTicks
    (style: ChartStyle)
    (tickSize: float)
    (placeAt: float -> float)
    (ticks: float list)
    (text: float -> string)
    (dayText: (float -> string) option)
    : string array * (float * string) list =
    let place (text: string) (at: float) : float =
        let half = TextMetrics.width tickSize text / 2.0
        r2 (min (style.Width - half) (max half (placeAt at)))

    let apart (row: (float * string) list) : bool =
        List.pairwise row
        |> List.forall (fun ((a, textA), (b, textB)) ->
            (TextMetrics.width tickSize textA + TextMetrics.width tickSize textB) / 2.0
            + style.AxisLabelPadding
            <= b - a)

    let rowsAt (stride: int) =
        let labelled =
            ticks
            |> List.mapi (fun k at -> k, at)
            |> List.filter (fun (k, _) -> k % stride = 0)

        let named =
            match dayText with
            | None -> []
            | Some dayText ->
                ("", 0.0) :: (labelled |> List.map (fun (_, at) -> dayText at, at))
                |> List.pairwise
                |> List.choose (fun ((before, _), (day, at)) -> if day = before then None else Some(place day at, day))

        labelled |> List.map (fun (_, at) -> placeAt at, text at), named

    let stride =
        Seq.initInfinite (fun k -> k + 1)
        |> Seq.find (fun stride ->
            let own, named = rowsAt stride
            stride >= ticks.Length || apart own && apart named)

    ticks
    |> List.mapi (fun k at -> if k % stride = 0 then text at else "")
    |> List.toArray,
    snd (rowsAt stride)

/// Computes `PlotArea`.
let private plotArea<'Msg>
    (style: ChartStyle)
    (spec: ChartSpec<'Msg>)
    (data: SeriesData)
    (valueAxis: ValueAxis)
    (categoryAxis: CategoryAxis)
    (frame: Frame)
    (legendLayout: LegendLayout)
    : PlotArea =
    let categories = data.Categories
    let n = data.N
    let niceLo = valueAxis.NiceLo
    let niceHi = valueAxis.NiceHi
    let isNumericX = categoryAxis.IsNumericX
    let isTemporal = categoryAxis.IsTemporal
    let xNiceLo = categoryAxis.XNiceLo
    let xNiceHi = categoryAxis.XNiceHi
    let xTicks = categoryAxis.XTicks
    let xTickText = categoryAxis.XTickText
    let tickSize = frame.TickSize
    let lineHeight = frame.LineHeight
    let widestOf = frame.WidestOf
    let marginTop = frame.MarginTop
    let plotX0 = frame.PlotX0
    let legendColumnW = legendLayout.LegendColumnW
    let legendBandH = legendLayout.LegendBandH

    // Phase 880 — a `Right` legend takes its column off the plot, not off the
    // right margin: the margin stays the clearance between the legend's widest
    // label and the canvas edge, exactly as it was the clearance to the plot
    // before. Every other placement leaves `legendColumnW = 0`, so the pre-880
    // rectangle is recovered term-for-term.
    // Phase 3126 — a right axis's band sits between the plot and that column, or,
    // with no column, takes the place of the margin it is wider than.
    let plotX1 =
        match legendLayout.LegendPos with
        | ChartLegendPosition.Right -> style.Width - style.MarginRight - frame.Y2Band - legendColumnW
        | ChartLegendPosition.EndsWithSeries when valueAxis.Right.IsNone ->
            style.Width - style.MarginRight - legendColumnW
        | _ -> style.Width - max style.MarginRight frame.Y2Band

    let plotW = plotX1 - plotX0

    // Phase 3127 (D91) — how far across the plot the marks run. Names at the lines'
    // ends stand outside the plot, unless a right axis is there: then they stand inside
    // it, between the last marks and the axis, whose numbers they would cover.
    let marksW =
        if
            legendLayout.LegendPos = ChartLegendPosition.EndsWithSeries
            && valueAxis.Right.IsSome
        then
            plotW - legendColumnW - style.AxisLabelPadding
        else
            plotW

    // Phase 3128 (D92) — a windowed axis divides the plot among the rows it holds.
    let firstBand, held =
        match categoryAxis.Window with
        | Some(lo, hi) when not categoryAxis.IsContinuousX -> int lo, int hi - int lo + 1
        | Some _ -> 0, [| 0 .. n - 1 |] |> Array.filter categoryAxis.Holds |> Array.length
        | None -> 0, n

    let bandW = if held > 0 then marksW / float held else marksW

    // Phase 3130 (D95) — a bar on a time axis stands over its date, so the axis's first
    // and last dates stand half a slot in from the plot's ends, as the first and last
    // categories of a band axis do, and never more than a quarter of the way.
    let inset =
        if categoryAxis.BarRows > 0 then
            marksW * min 0.25 (0.5 / float categoryAxis.BarRows)
        else
            0.0

    let scaleW = marksW - 2.0 * inset

    let centreX (i: int) : float =
        r2 (plotX0 + bandW * (float (i - firstBand) + 0.5))

    /// The `i`th BAND BOUNDARY — `n` bands have `n+1` of them, boundary `0` at
    /// the y-axis spine and boundary `n` at the plot's right edge. Phase 903's
    /// category tick marks land here, where a label lands at `centreX`.
    let boundaryX (i: int) : float =
        r2 (plotX0 + bandW * float (i - firstBand))

    // ── The x-axis-label ANGLE LADDER (Phase 903, correcting Phase 879) ──
    // The BAND arms label categories; Pie has no x axis at all and Scatter
    // labels numeric x ticks (short by construction, left horizontal). Both of
    // those must contribute NO drop, or their bottom margin — and with it the
    // pie's centre — would move for a decision they never take.
    let drawsCategoryLabels =
        not isNumericX
        && not isTemporal
        && (match spec.Kind with
            | ChartKind.Pie
            | ChartKind.Donut -> false
            | _ -> true)

    // Phase 882 — a TEMPORAL axis labels its TICKS, and the ladder applies to
    // them: same three rungs, same footprint formula, measured against the TICK
    // PITCH instead of the band pitch. A date label is not short by
    // construction the way a numeric tick is (`15 Jan 26` against `150`), so
    // leaving it always-flat would recreate exactly the overlap the ladder
    // exists to resolve — and reusing the ladder rather than adding a second
    // rule is what keeps one angle policy for the whole x axis.
    let temporalTickTexts =
        if isTemporal then
            xTicks |> List.map xTickText |> List.toArray
        else
            [||]

    /// Whether the x axis draws labels the ladder governs at all — the band
    /// arms' categories or a temporal axis's ticks. Scatter and Pie: no.
    let drawsXAxisLabels = drawsCategoryLabels || isTemporal

    /// The pitch the ladder measures a label against: a band's width, or — on a
    /// temporal axis — the SMALLEST pixel gap between consecutive ticks, since
    /// calendar gaps are not uniform (28 to 31 days a month) and the tightest
    /// pair is the one that has to fit. Computable here because it needs `plotW`
    /// only, which the left margin has already fixed: the acyclicity Phase 879
    /// established survives intact, with nothing reading the bottom margin the
    /// ladder is about to decide.
    let xLabelPitch =
        if not isTemporal then
            bandW
        else
            let span = xNiceHi - xNiceLo

            match xTicks with
            | []
            | [ _ ] -> plotW
            | ts ->
                let minGap =
                    List.zip (List.truncate (ts.Length - 1) ts) (List.tail ts)
                    |> List.fold (fun acc (a, b) -> min acc (b - a)) span

                scaleW * minGap / span

    /// The x-scale before rounding. Split out by Phase 882 so the bar arms can
    /// derive an UNROUNDED slot origin from it: rounding a centre and then
    /// subtracting half a width would round twice, and the band arms' goldens
    /// pin the single-rounding form.
    let xScaleRaw (v: float) : float =
        plotX0 + inset + (v - xNiceLo) / (xNiceHi - xNiceLo) * scaleW

    // Phase 3127 (D91) — times within a day take two rows: the times, and under the
    // first of each day the day's name, so no two midnights look alike. A time is never
    // cut or turned: where they would run together, every second tick is labelled, or
    // every third, and so on. An unlabelled tick keeps its place, with no words.
    let xClockRows: (string array * (float * string) list) option =
        categoryAxis.XClock
        |> Option.map (fun (timeText, dayText) -> spacedTicks style tickSize xScaleRaw xTicks timeText (Some dayText))

    /// The labels the ladder decides on, AS AUTHORED (see below).
    let xLabelsAsAuthored =
        match xClockRows with
        | Some(times, _) -> times
        | None when isTemporal -> temporalTickTexts
        | None -> categories

    // A rotated label's footprint ALONG the axis is its width's horizontal
    // projection plus the line height's: `w·cos θ + h·sin θ`. At 0° that is the
    // bare width (`cos 0 = 1`, `sin 0 = 0`, both exact on every IEEE-754 host,
    // so the flat rung needs no special case); at 90° the width term vanishes,
    // so the vertical arm packs one label per line height at any category count
    // — which is why it is the terminal rung and there is nothing beyond it.
    let radians (deg: float) : float = deg * System.Math.PI / 180.0

    let alongAxisFootprint (deg: float) (w: float) : float =
        w * cos (radians deg) + lineHeight * sin (radians deg)

    // THREE RUNGS, ONE PREDICATE, applied to the WIDEST label and therefore
    // UNIFORMLY to the axis: flat while every label fits its band, 30° when it
    // does not, vertical when 30° no longer packs either. Phase 879 read the
    // tilt as the resting state and started at rung two; the operator's
    // correction (2026-08-17) is that the tilt is the MIDDLE rung of a
    // fit-driven ladder — "North South East West" is legible flat and should
    // read flat. Deciding on the widest label rather than per-label is what
    // keeps an axis from mixing angles, which reads as a defect however
    // individually-correct each label's own angle would be.
    //
    // The decision is taken on the labels AS AUTHORED (Phase 879's rule, kept):
    // `widestOf xLabelsAsAuthored`, not the truncated `xLabelTexts` — the
    // truncation budget below is a function of the angle, so reading the
    // truncated text here would be circular as well as wrong.
    let widestXLabel = widestOf xLabelsAsAuthored

    let packsAt (deg: float) : bool =
        alongAxisFootprint deg widestXLabel <= xLabelPitch

    let tiltDegrees =
        if
            not drawsXAxisLabels
            || n = 0
            || style.LabelTiltDegrees <= 0.0
            || xClockRows.IsSome
        then
            // `LabelTiltDegrees = 0` is FLAT-ALWAYS, not "the ladder with a
            // flat rung": a host that zeroed the tilt angle named the one
            // rotation the ladder is allowed to use, and escalating past that
            // to vertical would override an explicit choice with a computed
            // one. An author who wants the ladder leaves the default in place —
            // which since Phase 903 already starts flat, so the opt-out costs
            // nothing but the escalation it deliberately declines.
            0.0
        elif packsAt 0.0 then
            0.0
        elif packsAt style.LabelTiltDegrees then
            style.LabelTiltDegrees
        else
            style.VerticalTiltDegrees

    // ── Bottom margin ──
    // A tilted label falls `w·sin θ` below its anchor. Below the plot, top to
    // bottom: the label offset, that drop, the padding, the x-axis title's own
    // LINE (`AxisTitleBottomOffset` measures to its BASELINE, so the glyphs
    // above that baseline need reserving separately — omitting this term let a
    // long tilted label run into the title), and the title's inset from the
    // canvas bottom. Same ceiling-then-truncate posture as the left margin —
    // the budget comes from the ceiling, so the truncation that feeds the
    // margin does not depend on the margin.
    let sinTilt = sin (radians tiltDegrees)
    let bottomCeiling = style.MarginBottomMaxShare * style.Height

    let dropCeiling =
        max
            0.0
            (bottomCeiling
             - style.CategoryLabelOffsetY
             - style.AxisLabelPadding
             - lineHeight
             - style.AxisTitleBottomOffset)

    let categoryTextBudget = if sinTilt > 0.0 then dropCeiling / sinTilt else infinity

    let categoryLabelText (c: string) : string =
        TextMetrics.truncateToWidth tickSize categoryTextBudget c

    /// The x labels as DRAWN — the ladder's own labels, bounded by the drop
    /// ceiling. Empty on the arms that draw none, so their bottom margin is
    /// unmoved (Scatter's short numeric ticks are emitted separately, flat).
    let xLabelTexts =
        if drawsXAxisLabels then
            xLabelsAsAuthored |> Array.map categoryLabelText
        else
            [||]

    let requiredBottom =
        style.CategoryLabelOffsetY
        + sinTilt * widestOf xLabelTexts
        + (if xClockRows.IsSome then lineHeight else 0.0)
        + style.AxisLabelPadding
        + lineHeight
        + style.AxisTitleBottomOffset

    // The `Bottom` legend's band is ADDED to the autosized margin rather than
    // competing inside its ceiling: the ceiling exists to stop LABELS eating
    // the plot, and the legend is not a label. So the picture shrinks by the
    // band, and the tilt escalation still sees the budget it had.
    let marginBottom =
        r2 (legendBandH + max style.MarginBottom (min bottomCeiling requiredBottom))

    let plotY0 = r2 (marginTop + legendLayout.LegendTopRowsH)
    let plotY1 = style.Height - marginBottom
    let plotH = plotY1 - plotY0

    let scaleOver (lo: float) (hi: float) (v: float) : float =
        r2 (plotY1 - (v - lo) / (hi - lo) * plotH)

    let scaleOf (axis: ValueAxis) : float -> float =
        axis.Place >> scaleOver (axis.Place axis.NiceLo) (axis.Place axis.NiceHi)

    let yScale = scaleOf valueAxis

    let y2Scale =
        match valueAxis.Right with
        | Some right -> scaleOf right
        | None -> yScale

    let xScale (v: float) : float = r2 (xScaleRaw v)

    { PlotX1 = plotX1
      PlotW = plotW
      BandW = bandW
      FirstBand = firstBand
      CentreX = centreX
      BoundaryX = boundaryX
      TiltDegrees = tiltDegrees
      XLabelTexts = xLabelTexts
      PlotY0 = plotY0
      PlotY1 = plotY1
      PlotH = plotH
      YScale = yScale
      Y2Scale = y2Scale
      XLabelsAuthored = xLabelsAsAuthored
      XDays = xClockRows |> Option.map snd |> Option.defaultValue []
      XScaleRaw = xScaleRaw
      XScale = xScale }

/// The axis chrome: axis lines, gridlines, the zero line, tick marks, tick labels on both axes, and
/// the axis titles with the display-unit slot.
[<RequireQualifiedAccess>]
type private AxisChrome =
    { Axes: Shape list
      Gridlines: Shape list
      XGridlines: Shape list
      ZeroLine: Shape list
      TickMarks: Shape list
      YTickLabels: Shape list
      XLabels: Shape list
      AxisTitles: Shape list }

/// Computes `AxisChrome`.
let private axisChrome<'Msg>
    (style: ChartStyle)
    (spec: ChartSpec<'Msg>)
    (data: SeriesData)
    (valueAxis: ValueAxis)
    (categoryAxis: CategoryAxis)
    (frame: Frame)
    (legendLayout: LegendLayout)
    (plot: PlotArea)
    : AxisChrome =
    let n = data.N
    let niceLo = valueAxis.NiceLo
    let niceHi = valueAxis.NiceHi
    let ticks = valueAxis.Ticks
    let yDisplayUnit = valueAxis.YDisplayUnit
    let isNumericX = categoryAxis.IsNumericX
    let isTemporal = categoryAxis.IsTemporal
    let isContinuousX = categoryAxis.IsContinuousX
    let xTicks = categoryAxis.XTicks
    let xTickText = categoryAxis.XTickText
    let tickSize = frame.TickSize
    let xTitle = frame.XTitle
    let yTitle = frame.YTitle
    let yTickLabelText = frame.YTickLabelText
    let plotX0 = frame.PlotX0
    let legendBandH = legendLayout.LegendBandH
    let plotX1 = plot.PlotX1
    let plotW = plot.PlotW
    let centreX = plot.CentreX
    let boundaryX = plot.BoundaryX
    let tiltDegrees = plot.TiltDegrees
    let xLabelTexts = plot.XLabelTexts
    let plotY0 = plot.PlotY0
    let plotY1 = plot.PlotY1
    let plotH = plot.PlotH
    let yScale = plot.YScale
    let xScale = plot.XScale

    // ── Axes + gridlines ──
    let axisStyle = styleStrokeInk style style.AxisOpacity style.AxisStrokeWidth

    // Phase 3126 (D90) — the right axis has a spine, ticks, labels and a title of
    // its own, and no gridline: a reader traces every mark on the left axis's, and
    // the two sets of ticks are level (`levelledDomains`).
    let axes =
        [ yield Shape.Line(r2 plotX0, r2 plotY0, r2 plotX0, r2 plotY1, axisStyle)
          yield Shape.Line(r2 plotX0, r2 plotY1, r2 plotX1, r2 plotY1, axisStyle)
          if valueAxis.Right.IsSome then
              yield Shape.Line(r2 plotX1, r2 plotY0, r2 plotX1, r2 plotY1, axisStyle) ]

    let rightTicks =
        match valueAxis.Right with
        | Some right -> right.Ticks |> List.map (fun t -> plot.Y2Scale t, frame.Y2TickLabelText t)
        | None -> []

    let gridStyle = styleStrokeInk style style.GridOpacity style.GridStrokeWidth

    let gridlines =
        ticks
        |> List.map (fun t ->
            let y = yScale t
            Shape.Line(r2 plotX0, y, r2 plotX1, y, gridStyle))

    // Vertical gridlines — wherever the x axis is CONTINUOUS (Phase 875 for
    // Scatter, extended to the temporal axis by Phase 882). A continuous scale
    // has readable x positions, so a reader traces a point back to an x value
    // the same way the horizontal grid lets them trace a y value. A BAND x-axis
    // has no such positions to trace (a category is a label, not a magnitude),
    // so a vertical rule there would be decoration. Stating it as "continuous"
    // rather than "Scatter" is what let the temporal axis inherit the behaviour
    // instead of re-deciding it — including on a temporal BAR chart, where the
    // rules read as date guides through the bars rather than as chrome.
    let xGridlines =
        if isContinuousX then
            xTicks
            |> List.map (fun t -> Shape.Line(xScale t, r2 plotY0, xScale t, r2 plotY1, gridStyle))
        else
            []

    // Zero baseline (Phase 875) — only when the domain CROSSES zero, where the
    // sign of a value is a reading of the chart and the zero line is what the
    // reader measures against. Drawn at axis strength, over the ordinary
    // gridline it shares a y with, so it separates from the grid; when the
    // domain does not cross zero the axis spine already IS the baseline and a
    // second rule at the same strength would be noise.
    let zeroLine =
        if niceLo < 0.0 && niceHi > 0.0 && valueAxis.SharedZero then
            let y = yScale 0.0
            [ Shape.Line(r2 plotX0, y, r2 plotX1, y, axisStyle) ]
        else
            []

    // Outside tick marks (Phase 875) — outside the plot on both axes, so the
    // plot area stays ink-free and the marks tie each label to its position.
    //
    // BAND vs CONTINUOUS (Phase 903). Where the axis is CONTINUOUS a tick marks
    // a VALUE and sits at it: the y axis, and Scatter's numeric x. Where it is a
    // BAND axis a tick DELIMITS a group, so the `n+1` marks land on the band
    // BOUNDARIES and the label stays centred in the band between two of them —
    // the category-axis convention every spreadsheet draws, and the honest one:
    // a category has an extent, not a position, and a mark under its centre
    // claims a coordinate the axis does not have. Phase 882's temporal axis
    // TAKES the continuous side of this split: a date IS a position, so its
    // marks sit at their dates and its labels are centred ON them — there are no
    // boundaries to delimit, because there are no bands.
    let tickMarks =
        if style.TickMarkLength <= 0.0 then
            []
        else
            let yMarks =
                ticks
                |> List.map (fun t ->
                    let y = yScale t
                    Shape.Line(r2 (plotX0 - style.TickMarkLength), y, r2 plotX0, y, axisStyle))

            let xAt (x: float) =
                Shape.Line(x, r2 plotY1, x, r2 (plotY1 + style.TickMarkLength), axisStyle)

            let xMarks =
                if isContinuousX then xTicks |> List.map (xScale >> xAt)
                elif n = 0 then []
                else [ for i in 0..n -> xAt (boundaryX i) ]

            let y2Marks =
                rightTicks
                |> List.map (fun (y, _) -> Shape.Line(r2 plotX1, y, r2 (plotX1 + style.TickMarkLength), y, axisStyle))

            yMarks @ xMarks @ y2Marks

    // y-axis tick labels — right-anchored (End) so the number column sits cleanly
    // in the left margin, ending just before the axis. The text is the
    // margin-bounded one (Phase 879): whatever the margin was sized for is
    // exactly what gets drawn, so a truncation can never disagree with the room
    // made for it.
    let yTickLabels =
        ticks
        |> List.map (fun t ->
            Shape.Label(
                r2 (plotX0 - style.TickLabelGap),
                r2 (yScale t + style.TickLabelBaselineDy),
                TextSource.Literal(yTickLabelText t),
                textStyle style (Some style.LabelOpacity) TextAnchor.End tickSize Emphasis.Normal
            ))

    let y2TickLabels =
        rightTicks
        |> List.map (fun (y, text) ->
            Shape.Label(
                r2 (plotX1 + style.TickLabelGap),
                r2 (y + style.TickLabelBaselineDy),
                TextSource.Literal text,
                textStyle style (Some style.LabelOpacity) TextAnchor.Start tickSize Emphasis.Normal
            ))

    // x-axis labels — band arms label each category under its band centre;
    // Scatter labels its numeric x-ticks along the linear axis (Phase 636).
    //
    // Every category label sits at its band CENTRE — including since Phase 903,
    // when the tick marks moved to the boundaries: the label names the band, the
    // marks delimit it, and that is the whole point of the split.
    //
    // The ANCHOR follows the ladder's rung. At the FLAT rung a label is
    // `Middle`-anchored on the band centre — the ordinary reading of a centred
    // caption, and the pre-879 convention this restores. At either ROTATED rung
    // it is `End`-anchored at the same point and rotated NEGATIVELY
    // (counter-clockwise, against `DrawStyle.Rotation`'s clockwise convention):
    // the anchor is the pivot, so the text ENDS under the band centre and runs
    // back down-and-left, reading up-to-the-right into it. The opposite sign
    // would swing the same text up into the plot area. At the vertical rung this
    // degenerates to reading bottom-up — the y-axis title's convention. Scatter's numeric ticks stay horizontal + `Middle`: they are
    // short by construction, and centring them on their tick is the correct
    // reading of a value axis.
    //
    // Phase 882 — a TEMPORAL axis's labels sit at their TICKS (not at a band
    // centre, because there are no bands) and take the ladder's rung and anchor
    // exactly as the band arms do. So one expression covers "centred at the
    // position the label names" on both, and the only thing that differs is
    // which positions those are.
    let tiltedLabelStyle =
        let s =
            textStyle style (Some style.LabelOpacity) TextAnchor.End tickSize Emphasis.Normal

        { s with
            Rotation = Some(r2 -tiltDegrees) }

    let xLabelStyle =
        if tiltDegrees > 0.0 then
            tiltedLabelStyle
        else
            textStyle style (Some style.LabelOpacity) TextAnchor.Middle tickSize Emphasis.Normal

    let xLabels =
        if isNumericX && categoryAxis.XClock.IsNone then
            xTicks
            |> List.map (fun t ->
                Shape.Label(
                    xScale t,
                    r2 (plotY1 + style.CategoryLabelOffsetY),
                    TextSource.Literal(xTickText t),
                    textStyle style (Some style.LabelOpacity) TextAnchor.Middle tickSize Emphasis.Normal
                ))
        elif isTemporal then
            List.zip xTicks (List.ofArray xLabelTexts)
            |> List.filter (fun (_, text) -> text <> "")
            |> List.map (fun (t, text) ->
                Shape.Label(xScale t, r2 (plotY1 + style.CategoryLabelOffsetY), TextSource.Literal text, xLabelStyle))
            |> fun times ->
                times
                @ (plot.XDays
                   |> List.map (fun (x, day) ->
                       Shape.Label(
                           x,
                           r2 (plotY1 + style.CategoryLabelOffsetY + frame.LineHeight),
                           TextSource.Literal day,
                           xLabelStyle
                       )))
        else
            xLabelTexts
            |> Array.mapi (fun i c ->
                Shape.Label(centreX i, r2 (plotY1 + style.CategoryLabelOffsetY), TextSource.Literal c, xLabelStyle))
            |> Array.toList

    // ── Axis titles + the display-unit slot (Phase 878) ──
    //
    // Three rules, and together they retire the hardcoded `"Value"`:
    //
    //   1. NAMES. The x title stays centred under the tick band (where it has
    //      always been); the y title is ROTATED by `-YAxisTitleDegrees` in the
    //      left margin, centred on the plot, reading BOTTOM-UP — the
    //      conventional treatment, and the same sign convention Phase 879's
    //      vertical category labels already use. Each falls back to its
    //      capitalised field name, so an axis is never nameless.
    //
    //   2. UNITS KEEP THEIR OWN SLOT. The top-left label states the Phase-876
    //      display unit and NOTHING else: with no scaling in play it is not
    //      drawn at all, where it previously fell back to the literal `"Value"`
    //      — a word naming neither the measure nor its unit, printed on every
    //      chart in the corpus. Composing the unit INTO the rotated title
    //      ("Revenue (Millions of £)") was the alternative and was rejected:
    //      that concatenation is only expressible when the title is a
    //      `Literal`, so a bound or i18n title would silently fall back to a
    //      different layout — and a layout rule with a shape that depends on
    //      which `TextSource` arm an author reached for is not a rule. Two
    //      slots, always the same two, is what stays total.
    //
    //   3. DEDUPE. An explicit `Subtitle` SUPPRESSES the unit slot. The
    //      subtitle is the author's own place to say "£m", and the machine
    //      restating it two lines away is exactly the clutter this rule exists
    //      to prevent — so the author's sentence wins. PRESENCE is the whole
    //      test: no string comparison, which is what keeps the rule total over
    //      every `TextSource` arm and identical on every host.
    //
    // A SELF-EVIDENT DATE AXIS SUPPRESSES ITS DEFAULT TITLE — an axis reading
    // "Jan Feb Mar" does not need the word "Month" beneath it. The rule is
    // recorded here and in `docs/CHARTS-DRAWING-PRIMITIVE-DESIGN.md` §4e, and
    // is WIRED when Phase 882's temporal axis lands: nothing in the lowering
    // can currently tell a date column from a string one, and inferring it from
    // the label text would be a guess dressed as a rule. It will apply to the
    // FALLBACK only — an explicit `XTitle` is the author overriding the
    // default, and always draws.

    let axisTitleStyle (anchor: TextAnchor) : DrawStyle =
        textStyle style None anchor tickSize Emphasis.Normal

    let xTitleShapes =
        match xTitle with
        | Some t ->
            [ Shape.Label(
                  r2 ((plotX0 + plotX1) / 2.0),
                  // Phase 880 — the x title rides ABOVE a `Bottom` legend band,
                  // keeping its own inset from whatever is beneath it.
                  // `legendBandH` is 0 on every other arm, so the pre-880
                  // baseline is unchanged.
                  r2 (style.Height - legendBandH - style.AxisTitleBottomOffset),
                  boundTextWith tickSize plotW frame.XTitleSuffix t,
                  axisTitleStyle TextAnchor.Middle
              ) ]
        | None -> []

    let yTitleShapes =
        match yTitle with
        | Some t ->
            let rotated =
                { axisTitleStyle TextAnchor.Middle with
                    Rotation = Some(r2 -style.YAxisTitleDegrees) }

            // `Middle`-anchored at the plot's vertical centre: the anchor is
            // the pivot, so the rotated text stays centred on the axis it
            // names, whatever its length. The x is measured from the CANVAS
            // edge, not the autosized margin, so the title does not slide as
            // tick widths change.
            [ Shape.Label(
                  r2 style.YAxisTitleOffsetX,
                  r2 ((plotY0 + plotY1) / 2.0),
                  boundTextWith tickSize plotH frame.YTitleSuffix t,
                  rotated
              ) ]
        | None -> []

    let unitSlotShapes =
        if yDisplayUnit.Label = "" || Option.isSome spec.Subtitle then
            []
        else
            [ Shape.Label(
                  r2 style.AxisTitleLeftX,
                  r2 (plotY0 - style.AxisTitleTopOffset),
                  TextSource.Literal yDisplayUnit.Label,
                  axisTitleStyle TextAnchor.Start
              ) ]

    // Phase 3126 — the right axis's title and unit mirror the left's about the
    // plot: the title turned the other way, so its glyphs stand towards the canvas
    // edge as the left's do, and the unit ending where the left's begins. A
    // subtitle does not suppress THIS unit: it states the chart's one unit, and a
    // chart with a right axis has two.
    let y2TitleShapes =
        match valueAxis.Right with
        | None -> []
        | Some right ->
            let outerX =
                match legendLayout.LegendPos with
                | ChartLegendPosition.Right -> plotX1 + frame.Y2Band
                | _ -> style.Width

            [ match frame.Y2Title with
              | Some t ->
                  yield
                      Shape.Label(
                          r2 (outerX - style.YAxisTitleOffsetX),
                          r2 ((plotY0 + plotY1) / 2.0),
                          boundTextWith tickSize plotH frame.Y2TitleSuffix t,
                          { axisTitleStyle TextAnchor.Middle with
                              Rotation = Some(r2 style.YAxisTitleDegrees) }
                      )
              | None -> ()
              if right.YDisplayUnit.Label <> "" then
                  yield
                      Shape.Label(
                          r2 (outerX - style.AxisTitleLeftX),
                          r2 (plotY0 - style.AxisTitleTopOffset),
                          TextSource.Literal right.YDisplayUnit.Label,
                          axisTitleStyle TextAnchor.End
                      ) ]

    let axisTitles = xTitleShapes @ yTitleShapes @ unitSlotShapes @ y2TitleShapes

    { Axes = axes
      Gridlines = gridlines
      XGridlines = xGridlines
      ZeroLine = zeroLine
      TickMarks = tickMarks
      YTickLabels = yTickLabels @ y2TickLabels
      XLabels = xLabels
      AxisTitles = axisTitles }

/// How a line runs through its points (Phase 3127, D91): through straight segments, or
/// through cubics. A step IS straight segments, with a corner more to each point.
[<RequireQualifiedAccess>]
type private Trace =
    | Straight of DrawPoint list
    | Smooth of start: DrawPoint * (DrawPoint * DrawPoint * DrawPoint) list

/// A line or an area's edge through one run of points, and the shapes made of it. The
/// curve is laid over the points as they are DRAWN, so it passes through the very marks
/// a reader sees, and two areas that share an edge share its curve.
module private Trace =

    /// The trace of one run. A smooth one takes the slopes of the language's own
    /// monotone cubic (`CurveModel.slopes`), which holds each segment between the two
    /// points it joins. Under three points, or where the points do not run left to
    /// right, there is nothing to smooth.
    let through (method: CurveMethod option) (points: DrawPoint list) : Trace =
        match method with
        | Some CurveMethod.Step ->
            Trace.Straight(
                List.truncate 1 points
                @ (List.pairwise points |> List.collect (fun (a, b) -> [ dp b.X a.Y; b ]))
            )
        | Some CurveMethod.MonotoneCubic when
            List.length points > 2
            && List.pairwise points |> List.forall (fun (a, b) -> b.X > a.X)
            ->
            let slopes = CurveModel.slopes (points |> List.map (fun p -> p.X, p.Y))

            Trace.Smooth(
                List.head points,
                List.pairwise points
                |> List.mapi (fun k (a, b) ->
                    let third = (b.X - a.X) / 3.0

                    dp (r2 (a.X + third)) (r2 (a.Y + slopes.[k] * third)),
                    dp (r2 (b.X - third)) (r2 (b.Y - slopes.[k + 1] * third)),
                    b)
            )
        | _ -> Trace.Straight points

    let private cubics (segments: (DrawPoint * DrawPoint * DrawPoint) list) : CurveCommand list =
        segments |> List.map CurveCommand.CubicTo

    let private backwards (start: DrawPoint) (segments: (DrawPoint * DrawPoint * DrawPoint) list) =
        let starts = start :: List.map (fun (_, _, p) -> p) segments

        List.zip (List.truncate segments.Length starts) segments
        |> List.rev
        |> List.map (fun (from, (c1, c2, _)) -> c2, c1, from)

    let line (trace: Trace) (style: DrawStyle) : Shape =
        match trace with
        | Trace.Straight points -> Shape.Polyline(points, style)
        | Trace.Smooth(start, segments) -> Shape.Curve(CurveCommand.MoveTo start :: cubics segments, style)

    /// The band between an edge and the edge under it, which was traced the same way.
    let band (upper: Trace) (lower: Trace) (style: DrawStyle) : Shape =
        match upper, lower with
        | Trace.Smooth(start, above), Trace.Smooth(under, below) ->
            let _, _, corner = List.last below

            Shape.Curve(
                CurveCommand.MoveTo start :: cubics above
                @ CurveCommand.LineTo corner :: cubics (backwards under below)
                @ [ CurveCommand.Close ],
                style
            )
        | Trace.Straight above, Trace.Straight below -> Shape.Polygon(above @ List.rev below, style)
        // Two edges over the same places are traced alike, so neither of these is met.
        | Trace.Smooth(start, _), Trace.Straight _
        | Trace.Straight(start :: _), Trace.Smooth _ -> Shape.Polygon([ start ], style)
        | Trace.Straight [], Trace.Smooth _ -> Shape.Polygon([], style)

    /// The band between an edge and a level line, drawn from the level line up.
    let bandOn (baseline: float) (upper: Trace) (style: DrawStyle) : Shape =
        match upper with
        | Trace.Straight [] -> Shape.Polygon([], style)
        | Trace.Straight above ->
            Shape.Polygon((dp above.Head.X baseline :: above) @ [ dp (List.last above).X baseline ], style)
        | Trace.Smooth(start, above) ->
            let _, _, last = List.last above

            Shape.Curve(
                [ CurveCommand.MoveTo(dp start.X baseline); CurveCommand.LineTo start ]
                @ cubics above
                @ [ CurveCommand.LineTo(dp last.X baseline); CurveCommand.Close ],
                style
            )

    /// The straight pieces a drawn line is near enough to, for asking whether a label
    /// stands on it.
    let pieces (shape: Shape) : (DrawPoint * DrawPoint) list =
        match shape with
        | Shape.Polyline(points, _) -> List.pairwise points
        | Shape.Curve(CurveCommand.MoveTo start :: commands, _) when
            commands
            |> List.forall (function
                | CurveCommand.CubicTo _ -> true
                | _ -> false)
            ->
            commands
            |> List.scan
                (fun (_, from: DrawPoint) command ->
                    match command with
                    | CurveCommand.CubicTo(c1, c2, last) ->
                        let at (t: float) =
                            let u = 1.0 - t

                            let mix a b c d =
                                u * u * u * a + 3.0 * u * u * t * b + 3.0 * u * t * t * c + t * t * t * d

                            dp (mix from.X c1.X c2.X last.X) (mix from.Y c1.Y c2.Y last.Y)

                        [ from; at 0.25; at 0.5; at 0.75; last ], last
                    | _ -> [], from)
                ([], start)
            |> List.collect (fst >> List.pairwise)
        | _ -> []

/// The data marks of the cartesian kinds (`Bar`, `Line`, `Area`, `Scatter`), with the slot geometry
/// the data labels and annotations place against.
[<RequireQualifiedAccess>]
type private SeriesMarks =
    {
        XCentre: int -> float
        /// Phase 3126 — whether the chart's bars are one stack to a category, which
        /// takes the band's middle rather than a slot of a group.
        OneStack: bool
        /// The distance between two slots' centres: the band's own for `OneStack`.
        SlotPitch: float
        SlotW: float
        /// The left edge of a category's bar in a slot (`SeriesData.Slots`).
        SlotX: int -> int -> float
        SeriesShapes: Shape list
    }

/// Computes `SeriesMarks`.
let private seriesMarks<'Msg>
    (style: ChartStyle)
    (spec: ChartSpec<'Msg>)
    (data: SeriesData)
    (valueAxis: ValueAxis)
    (categoryAxis: CategoryAxis)
    (frame: Frame)
    (plot: PlotArea)
    : SeriesMarks =
    let categories = data.Categories
    let n = data.N
    let plotted = data.Plotted
    let series = data.Series
    let m = data.M
    let slots = data.Slots
    let spans = data.Spans
    let seriesTip = valueAxis.SeriesTip
    let isTemporal = categoryAxis.IsTemporal
    let xValues = categoryAxis.XValues
    let plotX0 = frame.PlotX0
    let bandW = plot.BandW
    let centreX = plot.CentreX
    let yScale = plot.YScale
    let xScaleRaw = plot.XScaleRaw
    let xScale = plot.XScale
    let withheld = data.Withheld

    // ── Where a datum sits along x (Phase 882) ───────────────────────────────
    //
    // ONE pair of expressions the series geometry reads, and the band-vs-value
    // difference lives here and nowhere else. On a band axis a datum sits at its
    // band's INDEX; on a temporal axis it sits at its DATE — the same datum, a
    // different question asked of the axis.
    //
    // The temporal slot keeps `bandW` as its PITCH — `plotW / n`, the average
    // spacing — so a bar's thickness is decided by the same expression on both
    // axes and a monthly bar chart looks like a bar chart rather than like a
    // sequence of hairlines. With irregular dates two slots can overlap; that is
    // honest, because the bars are at their true positions and the overlap is
    // the data's, not the layout's. `BarMaxThickness` already bounds the other
    // direction.
    //
    // The axis is inset by half such a slot at each end (Phase 3130, D95), so the first
    // and last bars stand inside the plot; a line on the same chart is drawn over the
    // same scale.

    /// The x a datum's mark centres on.
    let xCentre (i: int) : float =
        if isTemporal then xScale xValues.[i] else centreX i

    /// The UNROUNDED left edge of the slot a datum's bar geometry lays out in.
    /// Unrounded because the bar arms round once, at the end — the band form is
    /// `plotX0 + bandW·i` character-for-character, so every band golden is
    /// unmoved.
    let slotOriginX (i: int) : float =
        if isTemporal then
            xScaleRaw xValues.[i] - bandW / 2.0
        else
            plotX0 + bandW * float (i - plot.FirstBand)

    // ── Bar geometry ──
    //
    // Stated once (Phase 881) because the cap labels have to land on the SAME
    // caps the rectangles draw: one expression per quantity, so a label and its
    // bar cannot disagree about where the bar is. A category's bars stand in
    // SLOTS (Phase 3126, `SeriesData.Slots`), the group's width split between
    // them; a chart whose only slot is a stack has no group to split.
    let barGroupW = bandW * style.BarGroupWidthFraction

    let oneStack = slots.Length = 1 && plotted.[slots.[0].[0]].Stacked

    /// A slot's share of the group, and its bar's capped thickness.
    let slotSubW =
        if slots.Length > 0 then
            barGroupW / float slots.Length
        else
            barGroupW

    // A `Histogram`'s bar is as wide as its bin, less a hairline (Phase 3127, D91).
    let slotW =
        match Array.tryHead data.Bins with
        | Some(lo, hi) -> r2 (max 1.0 (xScaleRaw hi - xScaleRaw lo - style.HistogramBarGap))
        | None -> r2 (min (slotSubW * style.BarWidthFraction) style.BarMaxThickness)

    let slotX (i: int) (slot: int) : float =
        if data.Bins.Length > 0 then
            r2 (xScaleRaw (fst data.Bins.[i]) + style.HistogramBarGap / 2.0)
        elif oneStack then
            r2 (slotOriginX i + (bandW - slotW) / 2.0)
        else
            // Centre the (possibly capped) bar in its own sub-slot, so a cap takes
            // air off BOTH sides and the group stays symmetric about the band centre.
            let origin = slotOriginX i + (bandW - barGroupW) / 2.0 + float slot * slotSubW

            r2 (origin + (slotSubW - slotW) / 2.0)

    // ── The WITHHELD placeholder (Phase 2809, D38) ──
    //
    // An outlined square of `WithheldMarkSize`, centred on the zero line: a fixed
    // size, so no height implies a value. `x` and `w` are the slot it spans — a
    // grouped bar's own slot, a stacked bar's slot split between its series, or
    // one square per series side by side on the point arms. It carries the
    // datum's OWN mark identity, so a click on it resolves the withheld row.
    let withheldSide = style.WithheldMarkSize

    /// Where a mark with no value of its own stands on an axis: at zero, or at the foot
    /// of the plot where the axis does not hold zero (Phase 3127, D91).
    let baselineOn (axis: ValueAxis) (scale: float -> float) : float =
        if axis.NiceLo <= 0.0 && axis.NiceHi >= 0.0 && axis.Scale <> Some ChartYScale.Log10 then
            scale 0.0
        else
            r2 plot.PlotY1

    let zeroY = baselineOn valueAxis yScale

    let withheldAt (x: float) (y: float) (w: float) (s: PlottedSeries) (key: string) (name: string) : Shape =
        Shape.Rectangle(
            r2 x,
            r2 (y - withheldSide / 2.0),
            r2 w,
            withheldSide,
            None,
            withheldStyle style |> withMark s.Field key |> withheldTip s.Words name
        )

    let withheldMark (x: float) (y: float) (w: float) (s: PlottedSeries) (i: int) : Shape =
        withheldAt x y w s categories.[i] data.Names.[i]

    /// The series with no bar slot, whose placeholders stand at the point.
    let pointSeries = plotted |> Array.filter (fun s -> s.Kind <> ChartSeriesKind.Bar)

    // Phase 3126 — beside bars, whose own placeholders are on the zero line, the
    // point placeholders stand one square above it, so neither hides the other.
    let stripY =
        if Array.isEmpty slots then
            zeroY
        else
            zeroY - withheldSide - style.StackSegmentGap

    /// One square per such series, side by side and centred on `cx`.
    let withheldStrip (cx: float) (categoryKey: string) : Shape list =
        let k = float pointSeries.Length

        [ for j in 0 .. pointSeries.Length - 1 ->
              withheldAt
                  (cx - k * withheldSide / 2.0 + float j * withheldSide)
                  stripY
                  withheldSide
                  pointSeries.[j]
                  categoryKey
                  categoryKey ]

    /// The point arms' placeholders, after their series (painter's order).
    let withheldStrips (centreOf: int -> float option) (keyOf: int -> string) : Shape list =
        [ for i in 0 .. n - 1 do
              if withheld.[i] then
                  match centreOf i with
                  | Some cx -> yield! withheldStrip cx (keyOf i)
                  | None -> () ]

    let present (values: 'V option array) (i: int) = Option.isSome values.[i]
    let valueAt (values: float option array) (i: int) = values.[i] |> Option.defaultValue 0.0

    /// Phase 3126 — the scale and the readouts of the axis a series is read against.
    let scaleOf (j: int) : float -> float =
        if plotted.[j].Secondary then plot.Y2Scale else yScale

    let axisOf (j: int) : ValueAxis =
        match valueAxis.Right with
        | Some right when plotted.[j].Secondary -> right
        | _ -> valueAxis

    let spanAt (j: int) (i: int) : float * float =
        spans.[j].[i] |> Option.defaultValue (0.0, 0.0)

    // ── The interval (Phase 2654, D39) ──
    //
    // An ERROR BAR on the per-datum marks (Bar, Scatter): a stem from the low end
    // to the high end and a cap of `IntervalCapWidth` at each, in the axis ink,
    // after the mark it qualifies. A BAND on the series marks (Line, Area): one
    // translucent polygon per run of present intervals, in the series colour,
    // behind the one series of a chart that declares it, and over the lines where a
    // series states its own (Phase 3126). A row with no interval draws neither.
    let intervals = data.Intervals

    let intervalInk = styleStrokeInk style style.AxisOpacity style.ReferenceStrokeWidth

    let errorBar (j: int) (cx: float) (i: int) : Shape list =
        match intervals.[j].[i] with
        | None -> []
        | Some(lo, hi) ->
            let x = r2 cx
            let yLo = scaleOf j lo
            let yHi = scaleOf j hi
            let half = style.IntervalCapWidth / 2.0

            let ink =
                intervalInk |> (axisOf j).IntervalTip plotted.[j].Words categories.[i] lo hi

            [ Shape.Line(x, yHi, x, yLo, ink)
              Shape.Line(r2 (cx - half), yLo, r2 (cx + half), yLo, ink)
              Shape.Line(r2 (cx - half), yHi, r2 (cx + half), yHi, ink) ]

    let intervalBands: Shape list =
        [ for j in 0 .. m - 1 do
              if plotted.[j].Kind <> ChartSeriesKind.Bar then
                  let ends (i: int) =
                      intervals.[j].[i] |> Option.defaultValue (0.0, 0.0)

                  for first, last in presentRuns n (present intervals.[j]) do
                      let edge (pick: float * float -> float) =
                          Trace.through
                              spec.Curve
                              [ for i in first..last -> dp (xCentre i) (scaleOf j (pick (ends i))) ]

                      yield
                          Trace.band
                              (edge snd)
                              (edge fst)
                              (styleFillOpacity (colourFor style j) style.IntervalBandOpacity
                               |> withTip (plotted.[j].Words + tipSeparator + intervalWord)) ]

    // ── Bars (Phase 637, 875; by slot since Phase 3126) ──
    //
    // A bar runs from its span's start to its end: zero to the value, or a stack's
    // running sums either side of it. In a stack each segment is shortened by
    // `StackSegmentGap` on the side facing the next one, so the boundaries read as
    // gaps rather than colour changes (Phase 875) — and only where another DRAWN
    // segment follows (Phase 2809: a missing one draws nothing), so the stack's
    // outer tip keeps its full height and the total stays honest. `max 0.0` covers
    // a segment thinner than the gap. A withheld category's slot is split evenly
    // between its series (Phase 2809).
    let barShapes: Shape list =
        [ for slot in 0 .. slots.Length - 1 do
              let members = slots.[slot]

              for i in 0 .. n - 1 do
                  let bx = slotX i slot

                  for k in 0 .. members.Length - 1 do
                      let j = members.[k]
                      let s = plotted.[j]

                      if withheld.[i] then
                          let w = slotW / float members.Length

                          yield
                              withheldMark
                                  (bx + float k * slotW / float members.Length)
                                  (baselineOn (axisOf j) (scaleOf j))
                                  w
                                  s
                                  i
                      else
                          match spans.[j].[i] with
                          | None -> ()
                          | Some(lower, upper) ->
                              let y0 = scaleOf j lower
                              let y1 = scaleOf j upper

                              let followed =
                                  seq { k + 1 .. members.Length - 1 }
                                  |> Seq.exists (fun next -> present spans.[members.[next]] i)

                              let gap = if followed then style.StackSegmentGap else 0.0
                              let top = r2 (min y0 y1 + (if y1 < y0 then gap else 0.0))
                              let hgt = r2 (max 0.0 (abs (y1 - y0) - gap))

                              yield
                                  Shape.Rectangle(
                                      bx,
                                      top,
                                      slotW,
                                      hgt,
                                      None,
                                      // Phase 883 — a stack SEGMENT's tip carries its OWN
                                      // series value, never the running total. This is
                                      // where an interior segment finally gets a readout:
                                      // Phase 881 prints the stack TOTAL at the cap and
                                      // nothing else (an interior number is unreadable
                                      // against the segment above it) and pointed here for
                                      // the rest.
                                      fillStyle style s (colourFor style j)
                                      |> withMark s.Field categories.[i]
                                      |> withFact data.Facts.[j].[i]
                                      |> (axisOf j).DatumTip s.Words data.Names.[i] (valueAt data.Shown.[j] i)
                                  ) ]

    // ── Areas (Phase 637) ──
    //
    // One band per run of present values (Phase 2809), under a full-strength edge:
    // closed on the baseline, or in a stack on the boundary below it. Painted in
    // series order, later over earlier; the translucent fill keeps an overlap
    // legible, and the edge keeps each series distinct.
    /// A run's points as drawn, along one end of each point's span.
    let edgeOf (j: int) (pick: float * float -> float) (first: int, last: int) : Trace =
        Trace.through spec.Curve [ for i in first..last -> dp (xCentre i) (scaleOf j (pick (spanAt j i))) ]

    /// The runs a series' line or edge is drawn over. One point is no line: it is
    /// `pointMarkers`' alone (Phase 3127, D91).
    let drawnRuns (j: int) : (int * int) list =
        presentRuns n (present spans.[j])
        |> List.filter (fun (first, last) -> last > first)

    let areaShapes: Shape list =
        [ for j in 0 .. m - 1 do
              let s = plotted.[j]

              if s.Kind = ChartSeriesKind.Area then
                  for run in drawnRuns j do
                      let edge = edgeOf j snd run

                      let wash =
                          washStyle style s (colourFor style j)
                          |> withSeriesMark s.Field
                          |> seriesTip s.Words

                      yield
                          (if s.Stacked then
                               Trace.band edge (edgeOf j fst run) wash
                           else
                               Trace.bandOn (baselineOn (axisOf j) (scaleOf j)) edge wash)

                      yield
                          Trace.line
                              edge
                              (lineStyle style s (colourFor style j)
                               |> withSeriesMark s.Field
                               |> seriesTip s.Words) ]

    // ── Lines ──
    //
    // One polyline per run of present values (Phase 2809): a gap BREAKS the line
    // rather than dropping it to zero.
    let lineShapes: Shape list =
        [ for j in 0 .. m - 1 do
              let s = plotted.[j]

              if s.Kind = ChartSeriesKind.Line then
                  for run in drawnRuns j do
                      yield
                          Trace.line
                              (edgeOf j snd run)
                              (lineStyle style s (colourFor style j)
                               |> withSeriesMark s.Field
                               |> seriesTip s.Words) ]

    // ── Markers (Phase 3127, D91) ──
    //
    // A point with no neighbour is ALWAYS marked: a line through it has no length and
    // an area under it no width, so it was a value the chart held and did not show.
    // `markers` asks for the rest. Each is one datum's mark, so it says its own value
    // and a click on it finds its row, as a scatter point's does.
    let pointMarkers: Shape list =
        [ for j in 0 .. m - 1 do
              let s = plotted.[j]

              if s.Kind <> ChartSeriesKind.Bar then
                  for first, last in presentRuns n (present spans.[j]) do
                      if first = last || spec.Markers then
                          for i in first..last do
                              yield
                                  Shape.Circle(
                                      xCentre i,
                                      scaleOf j (snd (spanAt j i)),
                                      style.ScatterPointRadius,
                                      fillStyle style s (colourFor style j)
                                      |> withMark s.Field categories.[i]
                                      |> (axisOf j).DatumTip s.Words categories.[i] (valueAt data.Shown.[j] i)
                                  ) ]

    let pointPlaceholders = withheldStrips (xCentre >> Some) (fun i -> categories.[i])

    let errorBars: Shape list =
        [ for slot in 0 .. slots.Length - 1 do
              for j in slots.[slot] do
                  for i in 0 .. n - 1 do
                      yield! errorBar j (slotX i slot + slotW / 2.0) i ]

    // ── Series geometry ──
    let seriesShapes =
        match spec.Kind with
        | ChartKind.Bar
        | ChartKind.Line
        | ChartKind.Area ->
            // Phase 3126 (D90) — ONE painter's order whatever the chart draws:
            // areas, then bars, then lines, then the placeholders of the series that
            // have no bar slot. A bar never hides a line and an area never washes
            // over a bar, however the list was written; within a kind the list's own
            // order holds. The intervals follow, except that a band the CHART
            // declares (`Interval` over `YFields`) stays behind its one series.
            let statedOneByOne = spec.Series.IsSome

            [ if not statedOneByOne then
                  yield! intervalBands
              yield! areaShapes
              yield! barShapes
              yield! lineShapes
              yield! pointMarkers
              yield! pointPlaceholders
              if statedOneByOne then
                  yield! intervalBands
              // Phase 2654 — the error bars, after every bar.
              yield! errorBars ]
        | ChartKind.Scatter ->
            // Fixed-radius point marks per datum (Phase 636). A missing x or
            // y cell draws NO point (Phase 2809, D38) — a point at 0.0 would be
            // a datum the table never stated; grounded validation makes a
            // non-numeric column loud upstream.
            let xPresent (i: int) = not (System.Double.IsNaN xValues.[i])

            // Phase 2654 (D39) — the SIZE channel. Above `ScatterMinRadius` a
            // point's area is proportional to its size, the largest size drawn
            // taking `ScatterMaxRadius`; a row whose size is missing or negative
            // draws no point (the gap rule). No size channel: one fixed radius.
            let sizes = data.Sizes
            let sizeField = scatterChannel spec spec.SizeField |> Option.defaultValue ""

            let maxSize = sizes |> Array.choose id |> Array.fold max 0.0

            let radiusOf (i: int) : float option =
                if Array.isEmpty sizes then
                    Some style.ScatterPointRadius
                else
                    sizes.[i]
                    |> Option.map (fun v ->
                        if maxSize > 0.0 then
                            r2 (max style.ScatterMinRadius (style.ScatterMaxRadius * sqrt (v / maxSize)))
                        else
                            style.ScatterMinRadius)

            // Phase 2654 (D39) — the PATH channel: each series' points joined in
            // ascending `PathField` order (stable, so equal orders keep source
            // order). Rows with no path order are not on the path; a row on it
            // whose point is missing or withheld BREAKS it. A run of one point
            // has no segment and draws nothing. Painted under the points.
            let pathKeys = data.PathKeys

            let pathOrder: int array =
                if Array.isEmpty pathKeys then
                    [||]
                else
                    [| 0 .. n - 1 |]
                    |> Array.filter (fun i -> Option.isSome pathKeys.[i])
                    |> Array.toList
                    |> List.sortWith (fun a b -> compare pathKeys.[a].Value pathKeys.[b].Value)
                    |> List.toArray

            [ for j in 0 .. m - 1 do
                  let colour = colourFor style j
                  let values = series.[j]
                  let yf = plotted.[j].Field

                  let vertex (k: int) =
                      xPresent pathOrder.[k] && present values pathOrder.[k]

                  for first, last in presentRuns pathOrder.Length vertex do
                      if last > first then
                          yield
                              Shape.Polyline(
                                  [ for k in first..last ->
                                        let i = pathOrder.[k]
                                        dp (xScale xValues.[i]) (yScale (valueAt values i)) ],
                                  styleStroke colour style.SeriesStrokeWidth |> withSeriesMark yf |> seriesTip yf
                              )

              for j in 0 .. m - 1 do
                  let colour = colourFor style j
                  let values = series.[j]
                  let yf = plotted.[j].Field
                  let datumTip = valueAxis.DatumTip

                  for i in 0 .. n - 1 do
                      match radiusOf i with
                      | Some radius when xPresent i && present values i ->
                          let markStyle =
                              styleFill colour
                              |> withMark yf (DrawingSvg.formatNum xValues.[i])
                              |> withFact data.Facts.[j].[i]

                          yield
                              Shape.Circle(
                                  xScale xValues.[i],
                                  yScale (valueAt values i),
                                  radius,
                                  // The tip's middle part is the x cell as PROJECTED
                                  // (`categories.[i]`), not the mark id's canonical
                                  // numeric form: the id is for object constancy, the
                                  // tip is for a human, and on a temporal axis the
                                  // projection is the ISO date rather than a day count.
                                  if Array.isEmpty sizes then
                                      markStyle |> datumTip yf categories.[i] (valueAt values i)
                                  else
                                      markStyle
                                      |> valueAxis.DatumTipWith
                                          yf
                                          categories.[i]
                                          (valueAt values i)
                                          (sizeField + " " + formatValue None 1.0 false sizes.[i].Value sizes.[i].Value)
                              )
                      | _ -> ()

              // Phase 2654 — the error bars, after the points.
              for j in 0 .. m - 1 do
                  for i in 0 .. n - 1 do
                      if xPresent i then
                          yield! errorBar j (xScale xValues.[i]) i

              // A withheld row keys its placeholder as its point would have been
              // keyed, and a row with no x has no position to draw one at.
              yield!
                  withheldStrips (fun i -> if xPresent i then Some(xScale xValues.[i]) else None) (fun i ->
                      DrawingSvg.formatNum xValues.[i]) ]
        | ChartKind.Histogram -> barShapes
        | _ -> []

    { XCentre = xCentre
      OneStack = oneStack
      SlotPitch =
        (if data.Bins.Length > 0 then slotW
         elif oneStack then bandW
         else slotSubW)
      SlotW = slotW
      SlotX = slotX
      SeriesShapes = seriesShapes }

/// The box a drawn label occupies (Phase 3194): `X0..X1` along x, and from one
/// line above its baseline (`Y0`) down to the baseline (`Y1`) — the extent every
/// fit in this lowering already measures a label by.
[<RequireQualifiedAccess>]
type private LabelBox =
    { X0: float
      Y0: float
      X1: float
      Y1: float }

/// Every bar's cap: its series, its slot's middle and the value it ends at. A
/// stack has one, its TOTAL — the value the whole bar's height means — and a
/// category with no drawn segment (Phase 2809) has none. A stack of shares always
/// ends at 100%, so it has no cap to write (Phase 3126).
let private barCaps (data: SeriesData) (marks: SeriesMarks) : (int * float * float) list =
    [ for slot in 0 .. data.Slots.Length - 1 do
          let members = data.Slots.[slot]

          if not (data.Normalized && data.Plotted.[members.[0]].Stacked) then
              for i in 0 .. data.N - 1 do
                  match members |> Array.choose (fun j -> data.Spans.[j].[i]) |> Array.tryLast with
                  | Some(_, cap) -> yield members.[0], marks.SlotX i slot + marks.SlotW / 2.0, cap
                  | None -> () ]

/// The selective data labels: bar caps and line or area endpoints, each gated on the text fitting.
let private dataLabels<'Msg>
    (style: ChartStyle)
    (spec: ChartSpec<'Msg>)
    (data: SeriesData)
    (valueAxis: ValueAxis)
    (frame: Frame)
    (legendLayout: LegendLayout)
    (plot: PlotArea)
    (marks: SeriesMarks)
    (annotationLabelBoxes: LabelBox list)
    : Shape list =
    let n = data.N
    let m = data.M
    let plotted = data.Plotted
    let spans = data.Spans
    let plotX1 = plot.PlotX1
    let bandW = plot.BandW
    let plotY0 = plot.PlotY0
    let plotY1 = plot.PlotY1
    let xCentre = marks.XCentre

    /// Phase 3126 — the scale and the tick text of the axis a series is read
    /// against: a label is written as its own axis writes a value.
    let axisOf (j: int) : (float -> float) * (float -> string) =
        match valueAxis.Right with
        | Some right when plotted.[j].Secondary -> plot.Y2Scale, right.YTickText
        | _ -> plot.YScale, valueAxis.YTickText

    // ── Data labels (Phase 881) — the values, written selectively ────────────
    //
    // `ChartSpec.DataLabels` has two states and no third: `Off` (the default,
    // and what an absent field means) and `Ends`. There is deliberately NO
    // all-points mode — a number on every interior point is the clutter this
    // vocabulary exists to prevent, so the API cannot express it. `Ends` names
    // the placements that read on their own:
    //
    //   * BARS label the CAP — above a positive cap, below a negative one, the
    //     two placements exact mirrors of each other about the cap.
    //   * A GROUPED bar labels every bar. A STACKED bar labels the TOTAL at the
    //     stack cap and nothing else: an interior segment's own value is
    //     unreadable against the segment above it, and the legend plus the
    //     Phase-883 hover readout already serve it.
    //   * LINES and AREA EDGES label the LAST point of each series, right of
    //     the endpoint and nudged up off the line — the end of a series is the
    //     value a reader is looking for, and it is the one point with clear air
    //     beside it.
    //   * SCATTER gets nothing in v1 (RECORDED DECISION, not an omission): a
    //     scatter's "ends" are not privileged points. Its x axis is a value
    //     axis, so the last row carries no meaning the first does not, and
    //     labelling by row order would present an accident of the feed as a
    //     reading of the chart. Whatever a scatter's labels turn out to be —
    //     extremes, outliers, a named subset — it is a different rule, and one
    //     that needs its own evidence.
    //   * PIE is unchanged: its legend already carries `name (NN%)`.
    //
    // EVERY value goes through the axis's own formatter (`yTickText`), so a
    // label and a tick agree by construction — same precision from the same
    // tick step, and the same display-unit scaling, so a chart in millions
    // labels in millions rather than restating the magnitude the axis just
    // scaled away.
    //
    // NO LABEL EVER MOVES A MARGIN. The plot rectangle is decided long before
    // this point and is not revisited: a label either fits the room the picture
    // already has, or it is SUPPRESSED. That is what keeps `Off` byte-identical
    // to the pre-881 layout, and it is also the honest posture — a value that
    // cannot be written legibly is still on the axis and still under the
    // pointer, where a clipped or overlapping one is a wrong picture.
    let dataLabelSize = style.DataLabelFontSize

    let dataLabelLine = TextMetrics.lineHeight dataLabelSize style.TextLineHeightFactor

    let dataLabelStyle (anchor: TextAnchor) : DrawStyle =
        // Label-role ink at the chrome opacity — NEVER the series colour. A
        // value is a reading of the mark, not a second copy of its identity,
        // and a coloured number would compete with the mark it describes (and
        // would have to clear the surface contrast gate on its own, which the
        // palette is not chosen for).
        textStyle style (Some style.LabelOpacity) anchor dataLabelSize Emphasis.Normal

    // ── The rooms a label is measured against (Phase 3194, D82) ──────────────
    //
    // Phase 881's posture stands — fit the room the picture already has, or be
    // suppressed — and three of the rooms it measured were wrong, each dropping
    // exactly the label a reader looks for.
    //
    //   1. THE TOP BAND. Above a positive cap, and above an end label, the room
    //      runs to the bottom of whatever the frame draws above the plot — the
    //      title, the subtitle, a top legend row, the display-unit slot — and
    //      not to the plot's top edge. The value axis rounds up to a neat
    //      maximum, so the tallest mark always sits just under that edge, and
    //      measuring to it dropped the peak's label on every chart whose peak
    //      came near the maximum. A text's bottom edge is its baseline, the
    //      convention every fit here measures a label by. Where the band is full
    //      the ceiling is the plot's top edge, as before. The room BELOW a
    //      negative cap is unchanged.
    //   2. THE END LABEL'S SIDE. One decision per chart, below.
    //   3. ONE WIDTH DECISION FOR GROUPED CAPS. Below.
    //
    // And a data label never overlaps an annotation label: the annotation
    // labels are drawn last and are the authored words, so a data label whose
    // box (grown by the padding) meets one is suppressed. Phase 3126 — on a chart
    // that draws more than one kind of mark, or measures against two axes, a label
    // yields in the same way to every line, and an END label to every bar and
    // every cap label too.
    let topBandBottom =
        [ if Option.isSome spec.Title then
              style.TitleBaselineY
              + float (max 0 (style.TitleMaxLines - 1))
                * TextMetrics.lineHeight frame.TitleSize style.TextLineHeightFactor
          if Option.isSome spec.Subtitle then
              style.SubtitleBaselineY
          if legendLayout.LegendPos = ChartLegendPosition.Top then
              legendLayout.LegendTopRowsH
              + frame.SubtitleBand
              + max (style.LegendSwatchY + style.LegendSwatchSize) style.LegendLabelBaselineY
          if
              valueAxis.YDisplayUnit.Label <> "" && Option.isNone spec.Subtitle
              || valueAxis.Right |> Option.exists (fun right -> right.YDisplayUnit.Label <> "")
          then
              plotY0 - style.AxisTitleTopOffset ]
        |> List.fold max 0.0

    let ceiling = r2 (min topBandBottom plotY0 + style.DataLabelPadding)

    /// The box a label occupies, grown by the padding.
    let paddedBox (anchor: TextAnchor) (x: float) (baseline: float) (text: string) : LabelBox =
        let w = TextMetrics.width dataLabelSize text

        let x0 =
            match anchor with
            | TextAnchor.Middle -> x - w / 2.0
            | TextAnchor.End -> x - w
            | _ -> x

        let pad = style.DataLabelPadding

        { X0 = x0 - pad
          Y0 = baseline - dataLabelLine - pad
          X1 = x0 + w + pad
          Y1 = baseline + pad }

    let meetsAny (obstacles: LabelBox list) (box: LabelBox) : bool =
        obstacles
        |> List.exists (fun b -> box.X0 < b.X1 && b.X0 < box.X1 && box.Y0 < b.Y1 && b.Y0 < box.Y1)

    /// The drawn lines and area edges, where a label must keep clear of them.
    let edges: (DrawPoint * DrawPoint) list =
        let kinds = plotted |> Array.distinctBy _.Kind |> Array.length

        if
            kinds > 1
            || plotted |> Array.exists _.Secondary
            || legendLayout.LegendPos = ChartLegendPosition.EndsWithSeries
        then
            marks.SeriesShapes |> List.collect Trace.pieces
        else
            []

    /// Whether a line runs through the box: its height at the two ends of the
    /// box's width, or of its own where it is the shorter, spans the box's.
    let crossed (box: LabelBox) : bool =
        edges
        |> List.exists (fun (a, b) ->
            let a, b = if a.X <= b.X then a, b else b, a
            let x0 = max a.X box.X0
            let x1 = min b.X box.X1

            x0 < x1
            && (let height x =
                    a.Y + (b.Y - a.Y) * (x - a.X) / (b.X - a.X)

                min (height x0) (height x1) < box.Y1 && max (height x0) (height x1) > box.Y0))

    /// The single fit gate: `TextMetrics.fitsBox` (Phase 879) against the room
    /// the placement actually has. No fit, no label — never a clip, never an
    /// overlap, and never a fallback placement inside the bar (a label inside a
    /// bar reads as part of the bar's colour, and the whole point of the cap
    /// placement is that the number sits on the surface, not on the ink).
    let dataLabel
        (obstacles: LabelBox list)
        (anchor: TextAnchor)
        (x: float)
        (baseline: float)
        (maxWidth: float)
        (maxHeight: float)
        (text: string)
        : (Shape * LabelBox) option =
        let lx = r2 x
        let lb = r2 baseline
        let box = paddedBox anchor lx lb text

        if
            TextMetrics.fitsBox dataLabelSize style.TextLineHeightFactor maxWidth maxHeight text
            && not (meetsAny obstacles box)
            && not (crossed box)
        then
            Some(Shape.Label(lx, lb, TextSource.Literal text, dataLabelStyle anchor), box)
        else
            None

    /// A value at a bar's cap, centred on `cx`. `pitch` is the distance to the
    /// NEXT label's centre — the neighbouring bar's slot — so the width budget
    /// is what separates two labels rather than what fits one bar: a label may
    /// legitimately be wider than the bar it caps, and may not be wider than
    /// the room between it and its neighbour.
    let capLabel (j: int) (cx: float) (pitch: float) (v: float) : (Shape * LabelBox) option =
        let scale, text = axisOf j
        let capY = scale v
        let maxWidth = max 0.0 (pitch - 2.0 * style.DataLabelPadding)

        // The room in the direction the label goes, less the cap clearance:
        // below a negative cap, to the plot's bottom edge less the padding; above
        // a positive one, to the ceiling (rule 1). `DataLabelOffsetY` is one
        // constant used twice, so the two placements are mirrors and neither can
        // drift from the other.
        if v < 0.0 then
            dataLabel
                annotationLabelBoxes
                TextAnchor.Middle
                cx
                (capY + style.DataLabelOffsetY + dataLabelSize)
                maxWidth
                (plotY1 - capY - style.DataLabelOffsetY - style.DataLabelPadding)
                (text v)
        else
            dataLabel
                annotationLabelBoxes
                TextAnchor.Middle
                cx
                (capY - style.DataLabelOffsetY)
                maxWidth
                (capY - style.DataLabelOffsetY - ceiling)
                (text v)

    /// The series-endpoint labels, in series order, each a baseline and its text. Two gates, and the second
    /// is the vertical analogue of the cap labels' pitch: every endpoint label
    /// shares one x, so the thing they can collide with is each other. A label
    /// is admitted only when its line clears every ALREADY-ADMITTED label's by
    /// the padding — series order decides who yields, which makes the outcome
    /// deterministic and the earlier series the one that keeps its number.
    let endpointLabels (obstacles: LabelBox list) (labels: (float * string) list) : Shape list =
        if n = 0 then
            []
        else
            let px = xCentre (n - 1)

            /// The separation gate over the labels in series order: a label is
            /// offered to `admit` (its baseline, its text) only when its line
            /// clears every label already admitted, and `admit` says whether it
            /// is drawn.
            let admitInOrder (admit: float -> string -> 'T option) : 'T list =
                let mutable admitted: float list = []
                let mutable drawn: 'T list = []

                for baseline, text in labels do
                    let separated =
                        admitted
                        |> List.forall (fun b -> abs (b - baseline) >= dataLabelLine + style.DataLabelPadding)

                    if separated then
                        match admit baseline text with
                        | Some d ->
                            admitted <- baseline :: admitted
                            drawn <- drawn @ [ d ]
                        | None -> ()

                drawn

            let heightRoom (baseline: float) = baseline - ceiling

            // Rule 2 — THE SIDE, one decision per chart. The labels the
            // vertical gates admit (separation and the height to the ceiling)
            // are measured, and the widest decides: where it fits to the right
            // of the last point, every label goes right, as before; where it
            // does not — on a date axis the last point IS the plot's right edge,
            // so nothing fits there — every label goes LEFT, end-anchored
            // `DataLabelEndOffsetX` before the point on the same baseline, the
            // exact mirror of the right-hand placement. One side per chart keeps
            // the labels in one column, so the separation rule above applies
            // unchanged.
            let widest =
                admitInOrder (fun baseline text ->
                    if dataLabelLine <= heightRoom baseline then
                        Some(TextMetrics.width dataLabelSize text)
                    else
                        None)
                |> List.fold max 0.0

            // The width budget on the right runs to the PLOT's right edge, not
            // the canvas's: beyond it lies the legend column (or the right
            // margin), and a label that ran into the legend would be exactly the
            // collision the gate exists to refuse. On the left it runs to the
            // plot's left edge.
            let rightX = px + style.DataLabelEndOffsetX
            // A name at the line's end has that side (Phase 3127, D91).
            let rightRoom =
                if legendLayout.LegendPos = ChartLegendPosition.EndsWithSeries then
                    0.0
                else
                    max 0.0 (plotX1 - rightX - style.DataLabelPadding)

            let anchor, labelX, maxWidth =
                if widest <= rightRoom then
                    TextAnchor.Start, rightX, rightRoom
                else
                    let leftX = px - style.DataLabelEndOffsetX
                    TextAnchor.End, leftX, max 0.0 (leftX - frame.PlotX0 - style.DataLabelPadding)

            admitInOrder (fun baseline text ->
                dataLabel obstacles anchor labelX baseline maxWidth (heightRoom baseline) text
                |> Option.map fst)

    let caps = barCaps data marks

    // Rule 3 — ONE WIDTH DECISION for the grouped caps, made on the widest label
    // of the chart against the slot pitch. Tested one label at a time, the narrow
    // numbers fitted and the wide ones did not, so the picture labelled the small
    // values and hid the large ones. Now either every cap label passes the width
    // test or none is drawn; the height test stays per label. One stack to a
    // category is not a group: its labels are a band apart, and each is tested.
    let capsFit =
        marks.OneStack
        || (let widest =
                caps
                |> List.map (fun (j, _, v) -> TextMetrics.width dataLabelSize (snd (axisOf j) v))
                |> List.fold max 0.0

            widest <= max 0.0 (marks.SlotPitch - 2.0 * style.DataLabelPadding))

    /// Each line's and each area's label at the last row, on its own drawn edge. A
    /// stacked area's is the cumulative value there — the edge that was drawn, not
    /// the series' own datum, which is nowhere on the picture — and a share's is
    /// the share itself, at the middle of its band (Phase 3126). A series whose
    /// LAST value is missing or withheld has no endpoint to label (Phase 2809): a
    /// number at the last row's x would belong to no mark.
    let ends: (float * string) list =
        [ if n > 0 then
              for j in 0 .. m - 1 do
                  let scale, text = axisOf j

                  match spans.[j].[n - 1], data.Shown.[j].[n - 1] with
                  | Some(lower, upper), Some share when
                      plotted.[j].Kind <> ChartSeriesKind.Bar
                      && data.Normalized
                      && plotted.[j].Stacked
                      ->
                      yield scale ((lower + upper) / 2.0) + style.TickLabelBaselineDy, text share
                  | Some(_, upper), _ when plotted.[j].Kind <> ChartSeriesKind.Bar ->
                      yield scale upper - style.DataLabelEndNudgeY, text upper
                  | _ -> () ]

    let dataLabelShapes =
        match spec.DataLabels, spec.Kind with
        | Some ChartDataLabels.Ends, (ChartKind.Bar | ChartKind.Line | ChartKind.Area) ->
            let capLabels =
                if capsFit then
                    caps |> List.choose (fun (j, cx, v) -> capLabel j cx marks.SlotPitch v)
                else
                    []

            // The placeholders stand with the bars here; with no bar drawn an end
            // label reads against the annotation labels alone, as it always has.
            let bars =
                if Array.isEmpty data.Slots then
                    []
                else
                    marks.SeriesShapes
                    |> List.choose (fun shape ->
                        match shape with
                        | Shape.Rectangle(x, y, w, h, _, _) ->
                            Some(
                                { X0 = x
                                  Y0 = y
                                  X1 = x + w
                                  Y1 = y + h }
                                : LabelBox
                            )
                        | _ -> None)

            List.map fst capLabels
            @ endpointLabels (annotationLabelBoxes @ bars @ List.map snd capLabels) ends
        | _ -> []

    dataLabelShapes

/// The annotations: reference lines, range bands and event markers, and their collision-resolved labels.
[<RequireQualifiedAccess>]
type private AnnotationMarks =
    {
        ReferenceLineShapes: Shape list
        RangeBandShapes: Shape list
        EventMarkerShapes: Shape list
        AnnotationLabelShapes: Shape list
        /// Phase 3194 — the box each drawn annotation label occupies, in the
        /// order of `AnnotationLabelShapes`; the data labels yield to these.
        AnnotationLabelBoxes: LabelBox list
    }

/// Computes `AnnotationMarks`.
let private annotationMarks
    (style: ChartStyle)
    (data: SeriesData)
    (categoryAxis: CategoryAxis)
    (frame: Frame)
    (plot: PlotArea)
    : AnnotationMarks =
    let referenceLines = data.ReferenceLines
    let referenceLinesX = data.ReferenceLinesX
    let valueBands = data.ValueBands
    let isTemporal = categoryAxis.IsTemporal
    let eventMarkers = categoryAxis.EventMarkers
    let xBands = categoryAxis.XBands
    let plotX0 = frame.PlotX0
    let plotX1 = plot.PlotX1
    let centreX = plot.CentreX
    let boundaryX = plot.BoundaryX
    let plotY0 = plot.PlotY0
    let plotY1 = plot.PlotY1
    let yScale = plot.YScale
    let xScale = plot.XScale

    // ── Annotations (Phase 1490 — §4l) — the marks, then the labels ──────────
    //
    // TWO lists, not one, because §4l's draw order separates them: the lines
    // sit in front of the series (rung 3) and EVERY annotation label is last,
    // above all marks (rung 4). Within each rung the tie is document order
    // inside the case, which is the same order `<n>` counts in — so the mark id
    // and the paint order are read off one list and cannot disagree.
    //
    // The order is stated in the design doc, pinned by these goldens, and left
    // to no stylesheet on purpose: in inline SVG z-order IS emission order, so a
    // host that painted these in a different sequence would still produce a
    // valid document showing a different picture, and no schema or validator
    // could see it. [Phase 1492](the range band) is where the other half of the
    // rule — behind the series — is first exercised.
    let referenceStyle =
        styleStrokeInk style style.ReferenceOpacity style.ReferenceStrokeWidth

    // `Quiet` — the vocabulary's own word for subordinate text, and the only
    // label in this lowering that takes it (the visible title is `Loud`, every
    // other label `Normal`). It is a design statement first: an annotation label
    // is the most subordinate text on the chart, because it NAMES a line the
    // picture has already drawn, so it should not compete with the values and
    // the axis names that carry the data. It is also what makes an annotation
    // label identifiable in a lowered drawing at all — without it, a
    // `Start`-anchored muted 12px label is exactly what a Phase-881 endpoint
    // data label is, and no reader of the emitted tree could tell the families
    // apart.
    let annotationLabelStyle =
        textStyle style (Some style.LabelOpacity) TextAnchor.Start style.AnnotationLabelFontSize Emphasis.Quiet

    /// An annotation label, under Phase 881's rule and the Phase 1143 text
    /// contract at once. `fitsBox` is the single predicate and a no-fit is a
    /// SUPPRESSION — never a clip, never an overlap, never a nudge onto a mark
    /// — but it can only be asked of a `Literal`: the text behind a `Bound` or
    /// an `I18n` arm is not known here, and measuring text that is not the text
    /// drawn is silently wrong. So a non-`Literal` label is admitted on
    /// PRESENCE and may overrun, which is the same honest boundary `boundText`
    /// draws for truncation (text-contract clauses 3 and 4). A suppressed label
    /// never suppresses its annotation: the line still draws.
    ///
    /// Each admitted label comes with the BOX it occupies (Phase 3194), so the
    /// data labels can yield to it: the drawn `x` and baseline, the text's
    /// measured width (a non-`Literal` arm, whose text is not known here, is
    /// given the whole width budget it was admitted against), and one line
    /// above the baseline.
    let annotationLabel
        (x: float)
        (baseline: float)
        (maxWidth: float)
        (maxHeight: float)
        (t: TextSource)
        : (Shape * LabelBox) list =
        let fits, w =
            match t with
            | TextSource.Literal s ->
                TextMetrics.fitsBox style.AnnotationLabelFontSize style.TextLineHeightFactor maxWidth maxHeight s,
                TextMetrics.width style.AnnotationLabelFontSize s
            | _ -> true, maxWidth

        if fits then
            let lx = r2 x
            let lb = r2 baseline

            [ Shape.Label(lx, lb, t, annotationLabelStyle),
              { LabelBox.X0 = lx
                Y0 =
                  lb
                  - TextMetrics.lineHeight style.AnnotationLabelFontSize style.TextLineHeightFactor
                X1 = lx + w
                Y1 = lb } ]
        else
            []

    /// For vertical lines at `xs`, the x each one's label must not reach: its
    /// successor in `(x, index)` order, or the plot's right edge for the last.
    /// One rule for the event markers and the x reference lines (Phase 2654).
    let labelRightOf (xs: float[]) : float[] =
        let order = Array.init xs.Length id |> Array.sortBy (fun i -> xs[i], i)
        let right = Array.create xs.Length plotX1

        for r in 0 .. order.Length - 2 do
            right[order[r]] <- xs[order[r + 1]]

        right

    let referenceLineShapes: Shape list =
        [ for i in 0 .. referenceLines.Length - 1 do
              let v, _ = referenceLines.[i]
              let y = yScale v

              // Phase 642 identity: `annotation|<case>|<n>`, with `<n>` the
              // document-order index within this case. NOT the value itself — a
              // float has no canonical string form the wire defines, and an
              // ordinal is unique by construction and moved by no data change.
              yield
                  Shape.Line(
                      r2 plotX0,
                      y,
                      r2 plotX1,
                      y,
                      { referenceStyle with
                          MarkId = Some("annotation|reference|" + string i) }
                  )

          // Phase 2654 — the x reference lines: the same line, standing across
          // the plot's height at a numeric x, numbered in their own case.
          for i in 0 .. referenceLinesX.Length - 1 do
              let x = xScale (fst referenceLinesX.[i])

              yield
                  Shape.Line(
                      x,
                      r2 plotY0,
                      x,
                      r2 plotY1,
                      { referenceStyle with
                          MarkId = Some("annotation|referencex|" + string i) }
                  ) ]

    /// Phase 2654 — the x each x reference line's label must not reach: the
    /// next line to its right, the event markers' rule exactly (`labelRightOf`).
    let referenceXLabelRight: float[] =
        labelRightOf (referenceLinesX |> Array.map (fst >> xScale))

    /// The range bands as PLOT RECTANGLES — `(index, x0, y0, x1, y1, label)`,
    /// ordered by the per-case index that both arms were numbered with, so the
    /// paint order and the `annotation|band|<n>` ids agree by construction
    /// rather than by the arms happening to be appended the right way round.
    ///
    /// EACH BAND SPANS THE OTHER AXIS IN FULL. A value band runs the plot's
    /// whole width and an x band its whole height, because the band's claim is
    /// about ONE axis: a tolerance band that stopped short of the plot's edge
    /// would be asserting something about x it was never given.
    ///
    /// THE X ARM TAKES PHASE 903'S BOUNDARIES, not its centres — which is where
    /// the band differs from the event marker drawn from the same address. A
    /// marker is a POSITION and a band is an EXTENT, so "Q2 to Q3" runs from
    /// Q2's band START to Q3's band END: shading centre-to-centre would leave
    /// half of each named quarter outside the region that names it. On a
    /// continuous temporal axis a date IS a position, so the band runs between
    /// the two mapped days and there are no boundaries to take.
    let rangeBands: (int * float * float * float * float * TextSource option)[] =
        Array.append
            (valueBands
             |> Array.map (fun (i, lo, hi, label) -> i, r2 plotX0, yScale hi, r2 plotX1, yScale lo, label))
            (xBands
             |> Array.map (fun (i, a, b, label) ->
                 let x0, x1 =
                     if isTemporal then
                         xScale a, xScale b
                     else
                         boundaryX (int a), boundaryX (int b + 1)

                 i, x0, r2 plotY0, x1, r2 plotY1, label))
        |> Array.sortBy (fun (i, _, _, _, _, _) -> i)

    /// The band's ink: `ChartStyle.Ink` — `currentColor` (Phase 536) — as a
    /// FILL at `BandOpacity`, with no stroke. §4l's prohibition is what makes
    /// this one line: the wire carries no colour, no opacity and no edge, so
    /// there is nothing here to read off the annotation.
    let bandStyle = styleFillOpacity style.Ink style.BandOpacity

    let rangeBandShapes: Shape list =
        [ for i, x0, y0, x1, y1, _ in rangeBands do
              yield
                  Shape.Rectangle(
                      x0,
                      y0,
                      r2 (x1 - x0),
                      r2 (y1 - y0),
                      // No corner radius. A band is a region of the SPACE, and
                      // a rounded region would read as an object drawn on the
                      // chart rather than as part of its ground.
                      None,
                      { bandStyle with
                          MarkId = Some("annotation|band|" + string i) }
                  ) ]

    let eventStyle = styleStrokeInk style style.EventOpacity style.EventStrokeWidth

    /// The x an event marker's line stands at (Phase 1491). PHASE 903'S SPLIT,
    /// applied to an address rather than to a datum: a BAND axis has no
    /// positions, only extents, so the marker sits at the band's CENTRE — the
    /// same place the band's own label sits, which is what makes "the event
    /// happened in Q3" read as being about Q3 rather than about its edge. A
    /// CONTINUOUS axis has positions, so the marker sits at the mapped value.
    let eventMarkerX (i: int) : float =
        let at, _ = eventMarkers[i]
        if isTemporal then xScale at else centreX (int at)

    let eventMarkerShapes: Shape list =
        [ for i in 0 .. eventMarkers.Length - 1 do
              let x = eventMarkerX i

              yield
                  Shape.Line(
                      x,
                      r2 plotY0,
                      x,
                      r2 plotY1,
                      { eventStyle with
                          MarkId = Some("annotation|event|" + string i) }
                  ) ]

    /// The x each event marker's label must not reach — Phase 881's rule applied
    /// ALONG X, which is where this member earns its own phase.
    ///
    /// Markers close together are the normal case (five shocks in a decade land
    /// within a few pixels of each other), and the rule is: never overlapped,
    /// never nudged across another marker, SUPPRESSED on no fit. So a label's
    /// width budget runs to its NEIGHBOUR's line rather than to the plot edge,
    /// and the neighbour is the successor in `(x, document index)` order — total
    /// and stable, so the goldens pin one answer.
    ///
    /// Two markers on ONE position are legitimate (§4l says so explicitly, which
    /// is why identity is an ordinal rather than the address). They fall out of
    /// the same rule rather than needing one of their own: the earlier gets a
    /// budget of zero and is suppressed, the later runs to the next distinct
    /// position — one label at that x, never two overlaid, and the picture still
    /// shows both lines.
    let eventLabelRight: float[] =
        labelRightOf (Array.init eventMarkers.Length eventMarkerX)

    let annotationLabels: (Shape * LabelBox) list =
        [ for i in 0 .. referenceLines.Length - 1 do
              match snd referenceLines.[i] with
              | None -> ()
              | Some t ->
                  let y = yScale (fst referenceLines.[i])
                  let above = y - style.AnnotationLabelNudgeY
                  let roomAbove = max 0.0 (above - plotY0 - style.AnnotationLabelPadding)

                  // Phase 3129 (D94) — a reader may leave a handle's line at the top of the
                  // axis, and its name goes with it: below the line where no line of text
                  // fits above. A line the chart states keeps Phase 1490's rule.
                  let fitsAbove =
                      i < data.StatedLines
                      || TextMetrics.lineHeight style.AnnotationLabelFontSize style.TextLineHeightFactor
                         <= roomAbove

                  let baseline, room =
                      if fitsAbove then
                          above, roomAbove
                      else
                          y + style.AnnotationLabelFontSize + style.AnnotationLabelNudgeY,
                          max 0.0 (plotY1 - y - style.AnnotationLabelPadding)

                  let x = plotX0 + style.AnnotationLabelOffsetX

                  yield!
                      annotationLabel
                          x
                          baseline
                          // The width budget runs to the PLOT's right edge, for
                          // Phase 881's reason: beyond it lies the legend column
                          // or the right margin, and a label that ran into
                          // either is the collision the gate exists to refuse.
                          (max 0.0 (plotX1 - x - style.AnnotationLabelPadding))
                          room
                          t

          // Phase 1491 — the event markers' labels, after the reference lines'
          // and in document order within their own case. Both families are rung
          // 4, so this is a tie inside a rung; ordering by case keeps every
          // pre-1491 golden byte-identical, and §4l's tiebreak (document order
          // within the case) is honoured inside each run.
          for i in 0 .. eventMarkers.Length - 1 do
              match snd eventMarkers[i] with
              | None -> ()
              | Some t ->
                  // AT THE TOP OF THE PLOT, beside the line. Top rather than
                  // beside the mark it names, because a vertical marker names no
                  // single datum — it names the whole column of the picture — and
                  // the top is the one place on that column no series occupies by
                  // construction.
                  let x = eventMarkerX i + style.AnnotationLabelOffsetX
                  let baseline = plotY0 + style.AnnotationLabelFontSize + style.AnnotationLabelNudgeY

                  yield!
                      annotationLabel
                          x
                          baseline
                          (max 0.0 (eventLabelRight[i] - x - style.AnnotationLabelPadding))
                          // The vertical budget is the plot's own height: one
                          // line always fits it, which is the honest statement —
                          // markers collide along X, and that is the axis the
                          // gate is really measuring.
                          (max 0.0 (plotY1 - plotY0 - style.AnnotationLabelPadding))
                          t

          // Phase 1492 — the range bands' labels, after the other two cases'.
          // All three are rung 4, so the case order here is a tie inside a rung
          // and is chosen to keep every pre-1492 golden byte-identical; §4l's
          // tiebreak (document order within the case) is honoured inside the run.
          for _, x0, y0, x1, y1, label in rangeBands do
              match label with
              | None -> ()
              | Some t ->
                  // INSIDE THE BAND'S TOP EDGE, which is one rule serving both
                  // arms rather than two placements: the top-left corner of the
                  // band's own rectangle is the one point every band has,
                  // whichever axis it spans, and it is where a reader looks for
                  // the name of a region. Inside and not above, deliberately —
                  // a label ABOVE a value band would sit over the series, and a
                  // label above an x band would leave the plot entirely.
                  let x = x0 + style.AnnotationLabelOffsetX
                  let baseline = y0 + style.AnnotationLabelFontSize + style.AnnotationLabelNudgeY

                  yield!
                      annotationLabel
                          x
                          baseline
                          // BOTH BUDGETS ARE THE BAND'S OWN, not the plot's, and
                          // that is what makes this member's gate bite where the
                          // other two's do not. A narrow x band is the ordinary
                          // case — a fortnight on a decade axis — and its name
                          // will not fit inside it; a thin value band is the same
                          // fact on the other axis. Suppressed, per Phase 881:
                          // never clipped, never spilled across the boundary of
                          // the region it names, and the band still draws.
                          (max 0.0 (x1 - x - style.AnnotationLabelPadding))
                          (max 0.0 (y1 - y0 - style.AnnotationLabelPadding))
                          t

          // Phase 2654 — the x reference lines' labels, last of the rung and in
          // document order: at the top of the plot beside the line, as an event
          // marker's, with the width budget running to the next line.
          for i in 0 .. referenceLinesX.Length - 1 do
              match snd referenceLinesX.[i] with
              | None -> ()
              | Some t ->
                  let x = xScale (fst referenceLinesX.[i]) + style.AnnotationLabelOffsetX
                  let baseline = plotY0 + style.AnnotationLabelFontSize + style.AnnotationLabelNudgeY

                  yield!
                      annotationLabel
                          x
                          baseline
                          (max 0.0 (referenceXLabelRight[i] - x - style.AnnotationLabelPadding))
                          (max 0.0 (plotY1 - plotY0 - style.AnnotationLabelPadding))
                          t ]

    { ReferenceLineShapes = referenceLineShapes
      RangeBandShapes = rangeBandShapes
      EventMarkerShapes = eventMarkerShapes
      AnnotationLabelShapes = annotationLabels |> List.map fst
      AnnotationLabelBoxes = annotationLabels |> List.map snd }

/// How much of a legend label's strength a muted series keeps (Phase 3128, D92). Its
/// swatch is hollow as well, so the two are told apart without it.
[<Literal>]
let private MutedLabelShare = 0.6

/// The legend's shapes at the position `legendLayout` chose, and the title and subtitle.
[<RequireQualifiedAccess>]
type private LegendAndTitles =
    { Legend: Shape list
      LegendBoxes: ChartLegendBox array
      TitleShapes: Shape list
      SubtitleShapes: Shape list }

/// Computes `LegendAndTitles`.
let private legendAndTitles<'Msg>
    (style: ChartStyle)
    (spec: ChartSpec<'Msg>)
    (frame: Frame)
    (legendLayout: LegendLayout)
    (plot: PlotArea)
    (axisChrome: AxisChrome)
    : LegendAndTitles =
    let tickSize = frame.TickSize
    let subtitleBand = frame.SubtitleBand
    let plotX0 = frame.PlotX0
    let legendEntries = legendLayout.LegendEntries
    let legendPos = legendLayout.LegendPos
    let legendTexts = legendLayout.LegendTexts
    let legendBandH = legendLayout.LegendBandH
    let plotX1 = plot.PlotX1
    let plotW = plot.PlotW
    let plotY0 = plot.PlotY0

    let legendLabel (j: int) : TextSource =
        legendLayout.LegendLabels.[j]
        |> Option.defaultValue (TextSource.Literal legendTexts.[j])

    let legendSwatch (x: float) (y: float) (j: int) : Shape =
        let size = style.LegendSwatchSize

        if legendLayout.LineSwatches.[j] then
            let middle = r2 (y + size / 2.0)
            Shape.Line(x, middle, r2 (x + size), middle, legendLayout.SwatchStyles.[j])
        else
            Shape.Rectangle(x, y, size, size, Some style.LegendSwatchCornerRadius, legendLayout.SwatchStyles.[j])

    // ── Legend (Phase 880) — one entry list, four placements ──
    //
    // COLUMN (`Right`, the shipped default): one row per entry, each a swatch
    // and its label, the plot already shrunk by the column above. Rows are
    // TOP-ALIGNED with the plot rather than vertically centred, deliberately:
    // centring makes row j's y a function of the entry COUNT, so adding a
    // series moves every row that was already there — chrome sliding under a
    // data refresh is precisely what this module's mark-identity rule exists to
    // avoid, and there is no reason to reintroduce it for the legend. Reading
    // order is also series order, which is the order the rows are in.
    //
    // This is what structurally retires the overflow. A BAND's width is the SUM
    // of its entries, so it runs off the canvas once the names are long enough
    // or numerous enough, silently and with no ellipsis. A COLUMN's width is
    // the MAX of its entries — bounded by `LegendColumnMaxShare` and truncated
    // at it — and its height is one pitch per entry into 400 px of canvas.
    // Neither term grows without limit, so the eight-slot palette's eight-series
    // chart legends itself by construction rather than by luck of naming.
    //
    // BAND (`Top` / `Bottom`): Phase 879's horizontal row, entries laid out
    // cumulatively from the plot's left edge at each entry's own natural width
    // — unchanged for `Top`, which is the pre-880 shape every pre-880 golden
    // pins. A band that cannot PACK into the plot's width no longer runs off the
    // edge: `BandOverflow` above sends the whole legend to the column instead
    // (operator decision, 2026-08-18), so by the time this arm is reached the
    // entries are known to fit.
    //
    // The label styling is one expression for all four: chrome ink at
    // `LabelOpacity`, `Start`-anchored, tick-sized.
    let legendLabelStyle (j: int) =
        let opacity =
            if legendLayout.Muted.[j] then
                style.LabelOpacity * MutedLabelShare
            else
                style.LabelOpacity

        textStyle style (Some opacity) TextAnchor.Start tickSize Emphasis.Normal

    let legendRow (swatchX: float) (rowTop: float) (j: int) : Shape list =
        [ legendSwatch (r2 swatchX) (r2 rowTop) j
          Shape.Label(
              r2 (swatchX + style.LegendLabelOffsetX),
              r2 (rowTop + style.LegendLabelBaselineDy),
              legendLabel j,
              legendLabelStyle j
          ) ]

    let legend =
        match legendPos with
        | ChartLegendPosition.None
        | ChartLegendPosition.EndsWithSeries -> []
        | ChartLegendPosition.Right ->
            let swatchX = plotX1 + frame.Y2Band + style.LegendColumnGap

            [ for j in 0 .. legendEntries.Length - 1 do
                  yield! legendRow swatchX (plotY0 + style.LegendRowPitchY * float j) j ]
        | ChartLegendPosition.Top
        | ChartLegendPosition.Bottom ->
            // Phase 878 — the TOP band sits BELOW the subtitle, so it moves
            // down by the line the subtitle took; `subtitleBand` is 0 without
            // one, leaving the pre-878 constants exactly where they were. The
            // BOTTOM band mirrors from the canvas bottom off the band the
            // margin already reserved, so it needs no constants of its own.
            let swatchY, baselineY =
                match legendPos with
                | ChartLegendPosition.Bottom ->
                    let rowTop = style.Height - legendBandH
                    rowTop, rowTop + style.LegendLabelBaselineDy
                | _ -> style.LegendSwatchY + subtitleBand, style.LegendLabelBaselineY + subtitleBand

            // Entry j starts where every earlier entry of its row ended, at the
            // same `bandEntryWidth` the overflow rule measured against.
            [ for j in 0 .. legendEntries.Length - 1 do
                  let row, x = legendLayout.BandPlaces.[j]
                  let lx = r2 x
                  let down = style.LegendRowPitchY * float row

                  yield legendSwatch lx (r2 (swatchY + down)) j

                  yield
                      Shape.Label(
                          r2 (lx + style.LegendLabelOffsetX),
                          r2 (baselineY + down),
                          legendLabel j,
                          legendLabelStyle j
                      ) ]

    /// Where each series' entry stands: the row or the run of the band it was drawn in.
    let legendBoxes: ChartLegendBox array =
        let pitch = style.LegendRowPitchY
        let above = (pitch - style.LegendSwatchSize) / 2.0

        let boxAt (j: int) (x: float) (rowTop: float) : ChartLegendBox =
            { Series = j
              X = r2 x
              Y = r2 (rowTop - above)
              Width = r2 (style.LegendLabelOffsetX + TextMetrics.width tickSize legendTexts.[j])
              Height = pitch }

        let boxes at = Array.init legendEntries.Length at

        match legendPos with
        | ChartLegendPosition.None
        | ChartLegendPosition.EndsWithSeries -> [||]
        | ChartLegendPosition.Right ->
            boxes (fun j -> boxAt j (plotX1 + frame.Y2Band + style.LegendColumnGap) (plotY0 + pitch * float j))
        | ChartLegendPosition.Top
        | ChartLegendPosition.Bottom ->
            let top =
                if legendPos = ChartLegendPosition.Bottom then
                    style.Height - legendBandH
                else
                    style.LegendSwatchY + subtitleBand

            boxes (fun j ->
                let row, x = legendLayout.BandPlaces.[j]
                boxAt j x (top + pitch * float row))

    let titleShapes, subtitleShapes =
        titleBlock style spec.Title spec.Subtitle plotX0 plotX1

    { Legend = legend
      LegendBoxes = legendBoxes
      TitleShapes = titleShapes
      SubtitleShapes = subtitleShapes }

/// The names a chart of lines asked for at its lines' ends (Phase 3127, D91), each in its
/// series' colour beside the last point the series draws; `None` where they do not all
/// fit whole, and then the legend has them.
///
/// The names stand in one column, a line apart, as near the points they name as that
/// allows: names that would overlap share out the space they need about the middle of
/// where they were. One that ends up away from its point is joined to it by a thin line.
let private seriesEnds
    (style: ChartStyle)
    (data: SeriesData)
    (valueAxis: ValueAxis)
    (frame: Frame)
    (legendLayout: LegendLayout)
    (plot: PlotArea)
    (marks: SeriesMarks)
    : (Shape list * ChartLegendBox array) option =
    let pitch = frame.LineHeight

    let lastPoint (j: int) : DrawPoint option =
        let scale =
            if valueAxis.Right.IsSome && data.Plotted.[j].Secondary then
                plot.Y2Scale
            else
                plot.YScale

        Seq.init data.N (fun back -> data.N - 1 - back)
        |> Seq.tryPick (fun i -> data.Spans.[j].[i] |> Option.map (fun (_, v) -> dp (marks.XCentre i) (scale v)))

    let ends =
        [ for j in 0 .. data.M - 1 do
              match lastPoint j with
              | Some at -> yield j, at
              | None -> () ]
        |> List.sortBy (fun (j, at) -> at.Y, j)

    let count = List.length ends

    let cut =
        Array.exists2 (fun (_, name) drawn -> name <> drawn) legendLayout.LegendEntries legendLayout.LegendTexts

    if cut || count < data.M || float count * pitch > plot.PlotH then
        None
    else
        let labelX =
            r2 ((ends |> List.map (fun (_, at) -> at.X) |> List.max) + style.LegendColumnGap)

        // Each name's place less the places above it is the one number that must not
        // fall from a name to the next. Neighbours that fall are pooled at their mean.
        let pooled =
            ends
            |> List.mapi (fun k (_, at) -> at.Y - float k * pitch)
            |> List.fold
                (fun (pools: (float * int) list) place ->
                    let rec settle (total: float, size: int) (above: (float * int) list) =
                        match above with
                        | (aboveTotal, aboveSize) :: rest when aboveTotal / float aboveSize > total / float size ->
                            settle (aboveTotal + total, aboveSize + size) rest
                        | _ -> (total, size) :: above

                    settle (place, 1) pools)
                []
            |> List.rev
            |> List.collect (fun (total, size) -> List.replicate size (total / float size))

        let top = plot.PlotY0 + pitch / 2.0
        let lowest = plot.PlotY1 - pitch / 2.0 - float (count - 1) * pitch

        let placed =
            List.zip ends pooled
            |> List.mapi (fun k ((j, at), place) -> j, at, r2 (max top (min lowest place) + float k * pitch))

        let boxes: ChartLegendBox list =
            placed
            |> List.map (fun (j, _, y) ->
                { Series = j
                  X = labelX
                  Y = r2 (y - pitch / 2.0)
                  Width = r2 (TextMetrics.width style.TickFontSize legendLayout.LegendTexts.[j])
                  Height = pitch })

        placed
        |> List.map (fun (j, at, y) ->
            let colour = colourFor style j

            [ if abs (y - at.Y) > pitch / 2.0 || at.X + style.LegendColumnGap < labelX then
                  yield
                      Shape.Line(
                          r2 (at.X + style.DataLabelPadding + style.ScatterPointRadius),
                          at.Y,
                          r2 (labelX - style.ScatterPointRadius),
                          y,
                          { styleStroke colour style.AxisStrokeWidth with
                              Opacity = Some(Binding.Static(Some style.SeriesEndLeaderOpacity)) }
                      )

              yield
                  Shape.Label(
                      labelX,
                      r2 (y + style.TickLabelBaselineDy),
                      legendLayout.LegendLabels.[j]
                      |> Option.defaultValue (TextSource.Literal legendLayout.LegendTexts.[j]),
                      { textStyle style None TextAnchor.Start style.TickFontSize Emphasis.Normal with
                          Fill = Some(Binding.Static(Some colour)) }
                  ) ])
        |> fun shapes -> Some(List.concat shapes, Array.ofList boxes)

/// Why a `Pie` or a `Donut` draws no slices, in words (Phase 3127, D91). Read off the
/// released values alone: a withheld one is neither counted nor hinted at.
let private pieRefusalWords<'Msg> (spec: ChartSpec<'Msg>) (data: SeriesData) (pieValues: float option array) : string =
    let negatives =
        pieValues |> Array.filter (Option.exists (fun v -> v < 0.0)) |> Array.length

    let kind = if spec.Kind = ChartKind.Donut then "donut" else "pie"

    if data.M <> 1 then
        sprintf "Chart not rendered: a %s draws one value column and this one has %d." kind data.M
    elif negatives > 0 then
        sprintf
            "Chart not rendered: %d negative %s; a slice is a share of a total, which has no meaning below zero."
            negatives
            (if negatives = 1 then "value" else "values")
    elif data.N = 0 then
        "Chart not rendered: there are no rows to draw."
    else
        "Chart not rendered: no value that can be shown is above zero, so there are no slices to draw."

/// The `Pie` and `Donut` arm's wedges, deferred: the emitter runs only for those kinds.
let private pieMarks<'Msg>
    (style: ChartStyle)
    (spec: ChartSpec<'Msg>)
    (data: SeriesData)
    (valueAxis: ValueAxis)
    (frame: Frame)
    (plot: PlotArea)
    : unit -> Shape list =
    let categories = data.Categories
    let n = data.N
    let datumTip = valueAxis.DatumTip
    let plotX0 = frame.PlotX0
    let pieValues = frame.PieValues
    let pieRefused = frame.PieRefused
    let pieFractions = frame.PieFractions
    let plotX1 = plot.PlotX1
    let plotY0 = plot.PlotY0
    let plotY1 = plot.PlotY1

    // ── Pie (Phase 638) — the polar arm: no cartesian chrome ──
    //
    // Bounded v1: exactly ONE series (multi-series pie is a grounded-validation
    // refusal upstream, never a silent first-series truncation) and non-negative
    // values (any negative refuses the geometry — a mixed-sign pie has no
    // honest reading). Zero-value categories draw no wedge but keep their
    // legend row. Wedges start at 12 o'clock and sweep clockwise; arcs are the
    // standard <=90-degree-segment cubic-Bezier approximation (the closed
    // `CurveCommand` vocabulary has no arc case, deliberately). A lone 100%
    // category degenerates to a `Circle`. Category share reads in the legend
    // ("name (NN%)") — outside labels with leader lines are a later variant.
    // Trig note: cos/sin are IEEE-double library calls on every host; a
    // last-ulp divergence cannot flip the 2 dp `r2` rounding except at exact
    // .005 boundaries, the same exposure `niceNum`'s `10.0 ** exp` already
    // carries.
    //
    // Phase 880 — this emits WEDGES ONLY. The pie's legend was the vertical
    // right-hand column the cartesian arms have now converged on, so it is
    // emitted by the shared `legend` above (from the shared `legendEntries`,
    // which carry the shares) and honours `LegendPosition` like any other. The
    // guard + the shares themselves were lifted above the margins, because the
    // legend's width is layout input.
    let pieShapes () : Shape list =
        if pieRefused then
            refusalShapes style spec.Title (pieRefusalWords spec data pieValues)
        else
            let cx = r2 ((plotX0 + plotX1) / 2.0)
            let cy = r2 ((plotY0 + plotY1) / 2.0)
            let radius = style.PieRadius

            let pt (radius: float) (a: float) : DrawPoint =
                dp (r2 (cx + radius * cos a)) (r2 (cy + radius * sin a))

            // Backwards where `a1` is before `a0`, which is how a ring's inner edge runs.
            let arcCubics (radius: float) (a0: float) (a1: float) : CurveCommand list =
                let segments = max 1 (int (ceil (abs (a1 - a0) / (System.Math.PI / 2.0) - 1e-9)))

                [ for s in 0 .. segments - 1 do
                      let t0 = a0 + (a1 - a0) * float s / float segments
                      let t1 = a0 + (a1 - a0) * float (s + 1) / float segments
                      let k = 4.0 / 3.0 * tan ((t1 - t0) / 4.0)

                      let c1 =
                          dp (r2 (cx + radius * (cos t0 - k * sin t0))) (r2 (cy + radius * (sin t0 + k * cos t0)))

                      let c2 =
                          dp (r2 (cx + radius * (cos t1 + k * sin t1))) (r2 (cy + radius * (sin t1 - k * cos t1)))

                      CurveCommand.CubicTo(c1, c2, pt radius t1) ]

            // Phase 3127 (D91) — a `Donut` is a pie with a hole: the same wedges, each
            // closed along the hole's edge instead of through the centre.
            let hole =
                if spec.Kind = ChartKind.Donut then
                    Some(radius * (spec.InnerRadius |> Option.defaultValue style.DonutInnerRatio))
                else
                    None

            let wedge (a0: float) (a1: float) : CurveCommand list =
                match hole with
                | None ->
                    [ CurveCommand.MoveTo(dp cx cy); CurveCommand.LineTo(pt radius a0) ]
                    @ arcCubics radius a0 a1
                    @ [ CurveCommand.Close ]
                | Some inner ->
                    CurveCommand.MoveTo(pt radius a0) :: arcCubics radius a0 a1
                    @ CurveCommand.LineTo(pt inner a1) :: arcCubics inner a1 a0
                    @ [ CurveCommand.Close ]

            // A whole ring has no ends to close it: its hole is a second outline, run
            // the other way so that no painter fills it.
            let ring (inner: float) (a0: float) : CurveCommand list =
                let a1 = a0 + 2.0 * System.Math.PI

                CurveCommand.MoveTo(pt radius a0) :: arcCubics radius a0 a1
                @ [ CurveCommand.Close; CurveCommand.MoveTo(pt inner a1) ]
                @ arcCubics inner a1 a0
                @ [ CurveCommand.Close ]

            let starts = pieFractions |> Array.scan (+) 0.0
            let top = -System.Math.PI / 2.0

            // Half the angular padding comes off each end of every wedge
            // (Phase 875), so the separation is a sliver of absent ink — no
            // surface colour is needed and the result is theme-invariant, which
            // a stroked wedge border could not be.
            let halfGap = style.WedgeGapDegrees * System.Math.PI / 360.0

            let segs =
                let yf = data.Plotted.[0].Field

                [ for i in 0 .. n - 1 do
                      let f = pieFractions.[i]

                      if f > 0.0 then
                          let colour = colourFor style i

                          let markStyle =
                              styleFill colour
                              |> withMark yf categories.[i]
                              |> withFact data.Facts.[0].[i]
                              // The wedge's own VALUE, not its share. The share
                              // is already stated, once, in the legend entry
                              // (`name (NN%)`); restating it here would make the
                              // one number the pie does not otherwise print —
                              // the magnitude behind the slice — the one number
                              // still unreachable.
                              |> datumTip yf categories.[i] (pieValues.[i] |> Option.defaultValue 0.0)

                          if f >= 1.0 - 1e-9 then
                              // A lone 100% category is a circle — there is no
                              // neighbour to separate from, so no padding.
                              yield
                                  (match hole with
                                   | None -> Shape.Circle(cx, cy, radius, markStyle)
                                   | Some inner -> Shape.Curve(ring inner top, markStyle))
                          else
                              let a0 = top + 2.0 * System.Math.PI * starts.[i] + halfGap
                              let a1 = top + 2.0 * System.Math.PI * starts.[i + 1] - halfGap

                              // A wedge narrower than the padding is DROPPED
                              // rather than drawn inverted — the alternative is
                              // a sliver sweeping the wrong way round the
                              // circle, which is a wrong picture, not a small one.
                              if a1 > a0 then
                                  yield Shape.Curve(wedge a0 a1, markStyle) ]

            // The total, and what it measures, in the hole (Phase 3127, D91). Each line
            // is as wide as the hole is at that height, less a margin. A cut label keeps
            // its words in its tip, and a total too long for the hole is written to three
            // figures, then set smaller. Where a slice is withheld the total would give it away, so the
            // hole says that instead.
            let centre =
                match hole, spec.CentreLabel with
                | Some inner, Some label ->
                    let valueSize = style.CentreValueFontSize
                    let labelSize = style.TickFontSize
                    let labelY = cy - labelSize * 0.6
                    let valueY = cy + valueSize * 0.8

                    let room (height: float) : float =
                        max
                            0.0
                            (2.0
                             * (sqrt (max 0.0 (inner * inner - height * height)) - style.AxisLabelPadding))

                    let valueRoom = room (valueY - cy)

                    let exact, short =
                        if data.Withheld |> Array.exists id then
                            withheldWord, withheldWord
                        else
                            let total = pieValues |> Array.sumBy (Option.defaultValue 0.0)

                            exactValueText spec.ValueFormat (floor (total * 1e6 + 0.5) / 1e6),
                            decadeTickText spec.ValueFormat true total

                    let text =
                        if TextMetrics.width valueSize exact <= valueRoom then
                            exact
                        else
                            short

                    // Set smaller before anything is lost, and never as part of a number.
                    let size =
                        r2 (
                            max
                                labelSize
                                (min valueSize (floor (valueSize * valueRoom / TextMetrics.width valueSize text)))
                        )

                    let text =
                        if TextMetrics.width size text <= valueRoom then
                            text
                        else
                            "…"

                    let valueStyle = textStyle style None TextAnchor.Middle size Emphasis.Loud

                    let labelRoom = room (cy - labelY + labelSize * 0.8)

                    let labelStyle =
                        textStyle style (Some style.LabelOpacity) TextAnchor.Middle labelSize Emphasis.Normal

                    [ Shape.Label(
                          cx,
                          r2 labelY,
                          boundText labelSize labelRoom label,
                          (match label with
                           | TextSource.Literal words when TextMetrics.width labelSize words > labelRoom ->
                               withTip words labelStyle
                           | _ -> labelStyle)
                      )
                      Shape.Label(
                          cx,
                          r2 valueY,
                          TextSource.Literal text,
                          (if text = exact then
                               valueStyle
                           else
                               withTip exact valueStyle)
                      ) ]
                | _ -> []

            segs @ centre

    pieShapes

/// The accessible summary (`<desc>`): the kind, the series, the extent, the peak and the annotations,
/// in the clause order every host reproduces.
let private accessibleSummaryOf<'Msg>
    (spec: ChartSpec<'Msg>)
    (data: SeriesData)
    (valueAxis: ValueAxis)
    (categoryAxis: CategoryAxis)
    (frame: Frame)
    (layoutClauses: string list)
    : string option =
    let categories = data.Categories
    let n = data.N
    let plotted = data.Plotted
    let m = data.M
    let referenceLines = data.ReferenceLines
    let valueBands = data.ValueBands
    let yDisplayUnit = valueAxis.YDisplayUnit
    let yTickText = valueAxis.YTickText
    let isTemporal = categoryAxis.IsTemporal

    /// Whether any of a stretch of the axis is drawn.
    let drawn (from: float) (till: float) =
        match categoryAxis.Window with
        | None -> true
        | Some(lo, hi) -> till >= lo && from <= hi

    let eventMarkers =
        categoryAxis.EventMarkers |> Array.filter (fun (at, _) -> drawn at at)

    let xBands = categoryAxis.XBands |> Array.filter (fun (_, a, b, _) -> drawn a b)
    let isContinuousX = categoryAxis.IsContinuousX
    let xNiceLo = categoryAxis.XNiceLo
    let xNiceHi = categoryAxis.XNiceHi
    let xTickText = categoryAxis.XTickText
    let pieRefused = frame.PieRefused

    // ── The accessible summary (Phase 921) ───────────────────────────────────
    //
    // The grammar is stated once, at the section head above and normatively in
    // §4i; what follows is its four clauses in order. Every string it reads is
    // either a canonical constant, a field/category name off the data feed (each
    // clamped), or a number through the axis's own Phase-876 formatter — so it
    // is deterministic, host-invariant, and bounded.
    let accessibleSummary: string option =
        // A REFUSED PIE announces nothing, for exactly the reason Phase 880 gave
        // when it stopped emitting the refused pie's legend: "a legend for a
        // picture that was refused would be a claim about data the drawing
        // declined to show". A summary is the same claim, in words.
        if pieRefused then
            None
        else
            // Phase 3128 (D92) — a view says what it shows: the series that are not muted,
            // and the stretch of the axis it is drawn over.
            let all = m

            let shownSeries =
                [| 0 .. m - 1 |]
                |> Array.filter (fun j -> not data.Muted.[j])
                |> Array.map (fun j -> plotted.[j])

            let m = shownSeries.Length

            let counted (k: int) : string =
                if k = all then
                    string k + " series"
                else
                    sprintf "%d of %d series shown" k all

            let held = [| 0 .. n - 1 |] |> Array.filter categoryAxis.Holds
            let n = held.Length

            let namedSeries =
                shownSeries
                |> Array.truncate summaryMaxSeriesNamed
                |> Array.map (fun s -> clampText summaryMaxNameChars s.Words)
                |> String.concat ", "

            let seriesClause =
                if m = 0 then
                    "no series"
                elif m > summaryMaxSeriesNamed then
                    counted m
                    + ": "
                    + namedSeries
                    + ", and "
                    + string (m - summaryMaxSeriesNamed)
                    + " more"
                else
                    counted m + ": " + namedSeries

            // The extent clause follows the X AXIS's own kind, not the chart's:
            // a band axis has categories and states its first and last, while a
            // continuous axis (Phase 903's split — the Scatter arm's numeric x
            // and Phase 882's temporal x) has a DOMAIN and states its endpoints
            // through that axis's own tick formatter. So a temporal chart reads
            // "Jan 26 to Dec 26" in the format its ticks are already drawn in,
            // and the summary can never disagree with the picture about how a
            // date is written.
            let extentClause =
                if spec.Kind = ChartKind.Histogram then
                    if n = 0 then
                        "no bins"
                    else
                        (if n = 1 then "1 bin: " else string n + " bins: ")
                        + DrawingSvg.formatNum (fst data.Bins.[held.[0]])
                        + " to "
                        + DrawingSvg.formatNum (snd data.Bins.[held.[n - 1]])
                elif isContinuousX then
                    if n = 0 then
                        "no points"
                    else
                        (if n = 1 then "1 point: " else string n + " points: ")
                        + xTickText xNiceLo
                        + " to "
                        + xTickText xNiceHi
                elif n = 0 then
                    "no categories"
                elif n = 1 then
                    "1 category: " + clampText summaryMaxNameChars categories.[held.[0]]
                else
                    string n
                    + " categories: "
                    + clampText summaryMaxNameChars categories.[held.[0]]
                    + " to "
                    + clampText summaryMaxNameChars categories.[held.[n - 1]]

            // The peak is the largest SINGLE DATUM — never a stacked total,
            // because the clause names one series at one category and a total
            // belongs to neither. Ties resolve to the earliest category, then
            // the earliest series (a strict `>` scanned category-major), which
            // is the axis's own reading order.
            //
            // Its NUMBER takes the value axis's rendering: the Phase-876
            // formatter at the axis's step precision, plus the axis's display
            // unit stated in the axis's own words. The chart says one thing in
            // one vocabulary. (Phase 883's tip takes the opposite three
            // decisions — unscaled, the datum's own precision, currency symbol
            // kept — because a tooltip stands alone with no unit slot beside it.
            // A summary is not alone: it names the unit itself.)
            //
            // Its CATEGORY is the datum's own label, verbatim — not the axis
            // format, even on a temporal axis. The extent clause has already
            // stated how the axis writes a date; this clause has to identify one
            // point, and "Mar 26" identifies a month where "2026-03-15"
            // identifies the datum.
            //
            // The unit suffix is hoisted out of this clause (Phase 1494)
            // because the annotation clauses below print numbers on the same
            // axis and must say the same thing about their magnitude.
            let unitSuffixOf (unit: DisplayUnit) =
                if unit.Label = "" then "" else " " + unit.Label

            let unitSuffix = unitSuffixOf yDisplayUnit

            // Phase 2809 — over PRESENT values only: a missing or withheld
            // value is no datum, and a chart with none has no peak clause.
            //
            // Phase 3126 — one peak an AXIS: two axes measure two things, and the
            // larger of a revenue and a rate says nothing. The right axis's peak is
            // written as that axis writes a value, and a share is a share.
            let peakOn (secondary: bool) (tickText: float -> string) (suffix: string) : string list =
                let mutable best: (int * int * float) option = None

                for i in held do
                    for j in 0 .. all - 1 do
                        if plotted.[j].Secondary = secondary then
                            match data.Shown.[j].[i], best with
                            | Some v, None -> best <- Some(i, j, v)
                            | Some v, Some(_, _, bv) when v > bv -> best <- Some(i, j, v)
                            | _ -> ()

                match best with
                | None -> []
                | Some(bi, bj, bv) ->
                    [ "Peak "
                      + clampText summaryMaxNameChars plotted.[bj].Words
                      + " at "
                      + clampText summaryMaxNameChars data.Names.[bi]
                      + ", "
                      + tickText bv
                      + suffix ]

            let peakClause =
                peakOn false yTickText unitSuffix
                @ (match valueAxis.Right with
                   | Some right -> peakOn true right.YTickText (unitSuffixOf right.YDisplayUnit)
                   | None -> [])

            // Phase 2809 (D38) — the withheld clause: every series value of a
            // withheld row, counted. A chart with nothing withheld gains no
            // clause, so every pre-2809 summary is byte-unchanged.
            let withheldClause =
                withheldClause ((held |> Array.filter (fun i -> data.Withheld.[i]) |> Array.length) * m)

            // ── The annotation clauses (Phase 1494 — §4i, extended) ───────
            //
            // One clause per MEMBER of the annotation family, appended after
            // the four data clauses, in the `ChartAnnotation` declaration
            // order: reference lines, event markers, range bands. After,
            // because clauses 1–4 describe the DATA and an annotation is the
            // author's mark ON that data — a reader needs the frame before the
            // marks on it — and because appending is what keeps every chart
            // WITHOUT annotations byte-identical to its pre-1494 golden.
            //
            // WHAT IS ANNOUNCED IS WHAT WAS DRAWN. These read the RESOLVED
            // lists, so a member the lowering dropped (non-finite, ungrounded
            // key, mismatched axis form, or any member at all on the polar
            // arm) is announced by nobody. That is §4i's refused-pie rule at
            // the level of one annotation: naming a line the picture declined
            // to draw would be a claim about ink that is not there.
            //
            // AND A SUPPRESSED LABEL IS STILL ANNOUNCED — which is the whole
            // point of the phase. The fit gate above is a decision about INK:
            // it refuses to draw glyphs that would overlap a mark or another
            // annotation. It is not a decision about MEANING, and the summary
            // is where suppressed meaning goes, so these clauses read the
            // resolved lists and never the shapes that survived the gate.

            /// An annotation's label as summary words: ` (<label>)`, or nothing.
            ///
            /// ONLY THE `Literal` ARM CONTRIBUTES, and it is the same honest
            /// boundary `annotationLabel`'s fit gate draws one screen up: the
            /// text behind a `Bound` or an `I18n` arm is not known here, and
            /// announcing something that is not the text drawn is silently
            /// wrong in exactly the way measuring it would be. The ADDRESS is
            /// always stated, so the annotation is never unannounced — which is
            /// what makes this weaker than §4i's reason for keeping the TITLE
            /// out altogether: there, dropping the arm left nothing at all.
            ///
            /// An EMPTY literal contributes nothing rather than an empty pair
            /// of brackets — the rule §4i already gives the empty title at the
            /// root wiring.
            ///
            /// The brackets are the delimiter, not decoration: a label is
            /// untrusted feed text and may itself contain the `", "` the item
            /// list is joined with.
            let annotationLabelWords (label: TextSource option) : string =
                match label with
                | Some(TextSource.Literal s) when s <> "" -> " (" + clampText summaryMaxNameChars s + ")"
                | _ -> ""

            /// One annotation clause: `1 <noun>: <item>` or
            /// `<k> <plural>: <item>, …[, and <k−4> more]`. The fold is Phase
            /// 921's exactly — four named, then a count, the singular falling
            /// out of the arithmetic rather than being a case.
            let annotationClause (noun: string) (plural: string) (items: string list) : string list =
                match items with
                | [] -> []
                | _ ->
                    let k = List.length items

                    let head =
                        if k = 1 then
                            "1 " + noun + ": "
                        else
                            string k + " " + plural + ": "

                    let named = items |> List.truncate summaryMaxAnnotationsNamed |> String.concat ", "

                    if k > summaryMaxAnnotationsNamed then
                        [ head + named + ", and " + string (k - summaryMaxAnnotationsNamed) + " more" ]
                    else
                        [ head + named ]

            /// A resolved x address in the ADDRESS'S OWN VOCABULARY — a
            /// category key on a band axis, the axis's own Phase-882 tick label
            /// on a temporal one. Never the authored ISO string: clause 3 has
            /// already stated how this axis writes a date, and a summary that
            /// wrote it two ways would disagree with the picture about one of
            /// them.
            let xAddressWords (at: float) : string =
                if isTemporal then
                    xTickText at
                elif at >= 0.0 && int at < categories.Length then
                    clampText summaryMaxNameChars categories.[int at]
                else
                    ""

            let referenceClause =
                referenceLines
                |> Array.map (fun (v, label) -> yTickText v + unitSuffix + annotationLabelWords label)
                |> List.ofArray
                |> annotationClause "reference line" "reference lines"

            let eventClause =
                eventMarkers
                |> Array.map (fun (i, label) -> xAddressWords i + annotationLabelWords label)
                |> List.ofArray
                |> annotationClause "event" "events"

            // The two band arms rejoined on the per-case ordinal they were
            // numbered with, which is the order `<n>` counts in and the order
            // they are painted in — so the clause cannot disagree with the mark
            // ids about which band is which.
            //
            // A VALUE PAIR STATES ITS UNIT ONCE, after the second number: the
            // pair is one measurement in one unit, and saying it twice says
            // nothing more.
            let bandClause =
                Array.append
                    (valueBands
                     |> Array.map (fun (i, lo, hi, label) ->
                         i, yTickText lo + " to " + yTickText hi + unitSuffix, label))
                    (xBands
                     |> Array.map (fun (i, a, b, label) -> i, xAddressWords a + " to " + xAddressWords b, label))
                |> Array.sortBy (fun (i, _, _) -> i)
                |> Array.map (fun (_, address, label) -> address + annotationLabelWords label)
                |> List.ofArray
                |> annotationClause "band" "bands"

            // Phase 2654 — the x reference lines, in the x axis's own words.
            let referenceXClause =
                data.ReferenceLinesX
                |> Array.filter (fun (v, _) -> drawn v v)
                |> Array.map (fun (v, label) -> xTickText v + annotationLabelWords label)
                |> List.ofArray
                |> annotationClause "x reference line" "x reference lines"

            // Phase 2654 (D39) — each channel read names its column, so a reader
            // of the summary knows what the marks' extra dimension says.
            let named (f: string) = clampText summaryMaxNameChars f

            let channelClauses =
                [ for s in plotted do
                      match s.Interval with
                      | Some iv ->
                          yield
                              "Interval "
                              + named iv.Low
                              + " to "
                              + named iv.High
                              + (if spec.Series.IsSome then " on " + named s.Words else "")
                      | None -> ()
                  match scatterChannel spec spec.SizeField with
                  | Some f -> yield "Sized by " + named f
                  | None -> ()
                  match scatterChannel spec spec.PathField with
                  | Some f -> yield "Path in " + named f + " order"
                  | None -> ()
                  match sortApplies spec with
                  | Some sort ->
                      yield
                          "Sorted by "
                          + named sort.Field
                          + (match sort.Direction with
                             | SortDirection.Asc -> ", ascending"
                             | SortDirection.Desc -> ", descending")
                  | None -> () ]

            // Phase 3127 (D91) — a scale other than the linear one from zero is said
            // before any value read on it.
            let scaleClause =
                scaleClauses "Value axis" valueAxis.Scale
                @ (match valueAxis.Right with
                   | Some right -> scaleClauses "Right axis" right.Scale
                   | None -> [])

            let clauses =
                [ summaryKindWords spec.Kind data.Normalized plotted
                  seriesClause
                  extentClause ]
                @ scaleClause
                @ peakClause
                @ withheldClause
                @ referenceClause
                @ eventClause
                @ bandClause
                @ referenceXClause
                @ channelClauses
                @ layoutClauses
                @ (if categoryAxis.Window.IsSome then
                       [ "Zoomed to part of the axis" ]
                   else
                       [])

            Some(clampText summaryMaxChars (String.concat summaryClauseSeparator clauses + "."))

    accessibleSummary

// ─── The Heatmap arm (Phase 2655) ────────────────────────────────────────────
//
// NORMATIVE CROSS-HOST SPEC (WIRE_FORMAT §3.6.35): every host that lowers the
// `chart-lowering/heatmap/` subfamily reproduces this arm byte-for-byte.
//
// A heatmap is not a series chart. It is a CELL GRID: the columns are the
// distinct `XField` keys and the rows the distinct keys of the ROW FIELD
// (`YFields[0]`), both in first-appearance order; a cell's value is the VALUE
// FIELD (`YFields[1]`) of the first row carrying that pair. The validator fixes
// which entry is which (FUARAN170: exactly two). A pair no row carries — or a
// row whose value cell is empty, text or non-finite — is an ABSENT cell: it
// draws the SURFACE (`fill="none"` under a gridline-weight outline), never a
// zero, because a zero is a value and an absence is not.
//
// A WITHHELD cell (Phase 2810, WIRE_FORMAT §3.6.36 rule 8) is a pair whose first
// row is withheld (`isWithheldRow`): some records exist and a gate suppressed the
// value. It is drawn apart from an absent one: the withheld placeholder's paint
// (`withheldStyle`) over the whole cell, carrying the cell's mark and the readout
// `row · x · withheld`; its value is never read (no scale extent, no label). Any
// withheld cell adds the KEY under the ramp and the summary's withheld clause; a
// chart with none draws exactly 2655's picture.
//
// THE COLOUR IS A BIN, NOT AN INTERPOLATION. The declared scale
// (`ChartSpec.Scale`, default `Sequential` over the data's extent) maps a value
// to a fraction, and the fraction to one stop of the installed ramp by
// `floor(t · n)`, clamped to the last stop: plain IEEE arithmetic in a fixed
// order, so every host picks the same stop and the same literal hex. The ramp's
// stop count IS the declared bin count. A non-finite declared bound is read as
// absent.
//
//   Sequential  lo = min ?? data min, hi = max ?? data max;
//               t = (v − lo) / (hi − lo) clamped to [0, 1] (0 when hi <= lo).
//   Diverging   m = midpoint ?? 0; lo, hi as above;
//               e = max(m − lo, hi − m); t = (v − m) / e clamped to [−1, 1]
//               (0 when e <= 0); bin = floor((t + 1) / 2 · n).
//
// The chrome: row labels right-aligned in a Phase-879 autosized left margin;
// column labels centred under each column, truncated to the column; the axis
// titles with the shared fallbacks (x the capitalised x field, y the capitalised
// row field); a legend RAMP in a right-hand column (one swatch per stop, the
// highest bin on top) labelled with the scale's ends and, when diverging, its
// midpoint; the title and subtitle as every arm draws them. `LegendPosition =
// None` drops the ramp; any other position is the column (a ramp is a column).
// `DataLabels = Ends` writes each present cell's value at its centre in
// `RampLabelInk` where it fits, and nothing where it does not.

/// The heatmap's grid, read once from the capped rows.
type private HeatmapGrid =
    {
        RowField: string
        ValueField: string
        XKeys: string array
        RowKeys: string array
        /// (column, row) → the first row's value, for the PRESENT cells only.
        Cells: Map<int * int, float>
        /// Phase 2810 — the (column, row) pairs whose first row is WITHHELD
        /// (`isWithheldRow`); their values are never read.
        Withheld: Set<int * int>
        /// Phase 3126 — (column, row) → the fact id of the row a PRESENT cell was
        /// read from, where that row has one.
        Facts: Map<int * int, string>
    }

/// Read the grid: keys in first-appearance order, the first row of a pair wins.
let private heatmapGrid<'Msg> (spec: ChartSpec<'Msg>) (rows: Row list) : HeatmapGrid =
    let rowField =
        match spec.YFields with
        | f :: _ -> f
        | [] -> ""

    let valueField =
        match spec.YFields with
        | _ :: v :: _ -> v
        | _ -> ""

    let keyed =
        rows
        |> List.map (fun r ->
            BindingResolver.projectRowFieldString r spec.XField, BindingResolver.projectRowFieldString r rowField, r)

    let xKeys = keyed |> List.map (fun (x, _, _) -> x) |> List.distinct |> List.toArray

    let rowKeys =
        keyed |> List.map (fun (_, y, _) -> y) |> List.distinct |> List.toArray

    let xIndex = xKeys |> Array.mapi (fun i k -> k, i) |> Map.ofArray
    let rowIndex = rowKeys |> Array.mapi (fun j k -> k, j) |> Map.ofArray

    let cells, withheld, _ =
        keyed
        |> List.fold
            (fun (acc: Map<int * int, float>, withheld: Set<int * int>, seen: Set<int * int>) (x, y, r) ->
                let at = xIndex.[x], rowIndex.[y]

                if seen.Contains at then
                    acc, withheld, seen
                elif isWithheldRow spec.WithheldField r then
                    acc, Set.add at withheld, Set.add at seen
                else
                    match presentValueOf r valueField with
                    | Some v -> Map.add at v acc, withheld, Set.add at seen
                    | None -> acc, withheld, Set.add at seen)
            (Map.empty, Set.empty, Set.empty)

    { RowField = rowField
      ValueField = valueField
      XKeys = xKeys
      RowKeys = rowKeys
      Cells = cells
      Withheld = withheld
      Facts =
        keyed
        |> List.distinctBy (fun (x, y, _) -> x, y)
        |> List.choose (fun (x, y, r) ->
            let at = xIndex.[x], rowIndex.[y]

            if cells.ContainsKey at then
                factOf spec.FactField r |> Option.map (fun fact -> at, fact)
            else
                None)
        |> Map.ofList }

/// A declared bound, or the data's own when it is absent or non-finite.
let private boundOr (declared: float option) (fallback: float) : float =
    match declared with
    | Some v when not (System.Double.IsNaN v || System.Double.IsInfinity v) -> v
    | _ -> fallback

/// A declared colour scale over the values it colours (Phase 2655; shared by a heatmap and
/// a map since Phase 3131, D96): the ramp, the bin of a value, and the ends + midpoint the
/// legend states. `Parts` offers it outside this module (Phase 3131, D97).
type ColourScale =
    { Ramp: string array
      BinOf: float -> int
      Low: float
      High: float
      Midpoint: float option }

let private colourScale (style: ChartStyle) (scale: ChartScale option) (values: float list) : ColourScale =
    let dataMin = if values.IsEmpty then 0.0 else List.min values
    let dataMax = if values.IsEmpty then 0.0 else List.max values

    let clampBin (n: int) (x: float) : int =
        if n = 0 then 0 else max 0 (min (n - 1) (int (floor x)))

    match scale with
    | Some(ChartScale.Diverging(midpoint, min, max)) ->
        let ramp = style.DivergingRamp
        let n = ramp.Length
        let m = boundOr midpoint 0.0
        let lo = boundOr min dataMin
        let hi = boundOr max dataMax
        let e = System.Math.Max(m - lo, hi - m)

        let binOf (v: float) =
            let t =
                if e > 0.0 then
                    System.Math.Max(-1.0, System.Math.Min(1.0, (v - m) / e))
                else
                    0.0

            clampBin n ((t + 1.0) / 2.0 * float n)

        { Ramp = ramp
          BinOf = binOf
          Low = (if e > 0.0 then m - e else m)
          High = (if e > 0.0 then m + e else m)
          Midpoint = Some m }
    | Some(ChartScale.Sequential(min, max)) ->
        let ramp = style.SequentialRamp
        let n = ramp.Length
        let lo = boundOr min dataMin
        let hi = boundOr max dataMax

        let binOf (v: float) =
            let t =
                if hi > lo then
                    System.Math.Max(0.0, System.Math.Min(1.0, (v - lo) / (hi - lo)))
                else
                    0.0

            clampBin n (t * float n)

        { Ramp = ramp
          BinOf = binOf
          Low = lo
          High = hi
          Midpoint = None }
    | None ->
        let ramp = style.SequentialRamp
        let n = ramp.Length

        let binOf (v: float) =
            let t =
                if dataMax > dataMin then
                    System.Math.Max(0.0, System.Math.Min(1.0, (v - dataMin) / (dataMax - dataMin)))
                else
                    0.0

            clampBin n (t * float n)

        { Ramp = ramp
          BinOf = binOf
          Low = dataMin
          High = dataMax
          Midpoint = None }

// ═══ Layout diagnostics (Phase 3124, D88) ════════════════════════════════════
//
//  What a lowering had to give up to fit its canvas, measured from the stages
//  that decided it: labels turned, cut or left out, a legend moved or cut off, a
//  plot squeezed, scatter marks drawn on each other. NORMATIVE CROSS-HOST SPEC:
//  each metric's formula, unit and rounding, and each threshold, are D88's, and
//  `chart-lowering/diagnostics/` pins them on every host.
//
//  The diagnostics OBSERVE. No mark moves for them, and none is computed unless
//  `tryLowerWithDiagnostics` asks: a lowering hands back its drawing and a
//  closure over the stage records it already holds, so the drawing and its
//  diagnostics are one pass, and `tryLower` / `stage` run no part of this.

/// The degree of overplotting above which a scatter's marks are reported (D88).
[<Literal>]
let private maximumOverplotRatio = 0.25

/// The share of the canvas below which a plot is reported as starved (D88).
[<Literal>]
let private minimumPlotAreaFraction = 0.2

/// Round to four decimals, half up: the rounding of the two ratios.
let private r4 (x: float) : float = floor (x * 10000.0 + 0.5) / 10000.0

/// What one lowering measured of its own picture, before any threshold.
type internal LayoutMeasures =
    {
        /// The turn of the x labels, or `None` when none is drawn.
        XLabelDegrees: float option
        XLabelStride: int
        TruncatedCategoryLabels: int
        TruncatedTickLabels: int
        TruncatedLegendLabels: int
        SuppressedDataLabels: int
        SuppressedAnnotationLabels: int
        LegendPlacement: ChartLegendPosition
        LegendBandOverflow: (float * float) option
        HiddenLegendEntries: int
        /// Phase 3127 — the names a chart asked for at its lines' ends and has in the
        /// legend instead, because they did not all fit there.
        UnplacedSeriesLabels: int
        /// Phase 3131 — a map's rows that name none of its regions.
        UnmatchedRows: int
        /// The plot rectangle's area, in square canvas units.
        PlotUnits: float
        ScatterMarks: int
        ScatterCells: int
    }

/// A picture with no label, no legend and no plot: what an arm that measures its own adds
/// to.
let private unmeasured: LayoutMeasures =
    { XLabelDegrees = None
      XLabelStride = 0
      TruncatedCategoryLabels = 0
      TruncatedTickLabels = 0
      TruncatedLegendLabels = 0
      SuppressedDataLabels = 0
      SuppressedAnnotationLabels = 0
      LegendPlacement = ChartLegendPosition.None
      LegendBandOverflow = None
      HiddenLegendEntries = 0
      UnplacedSeriesLabels = 0
      UnmatchedRows = 0
      PlotUnits = 0.0
      ScatterMarks = 0
      ScatterCells = 0 }

/// A drawing, and what its lowering measured — read only when asked.
type private Lowered =
    {
        Drawing: DrawingSpec
        Measure: unit -> LayoutMeasures
        /// Phase 3128 (D92) — what a client steps through; `None` where the chart has
        /// neither stops nor series to mute.
        Readout: unit -> ChartReadout option
    }

/// How many labels are drawn as something other than their text.
let private truncatedCount (authored: string seq) (drawn: string seq) : int =
    Seq.zip authored drawn |> Seq.filter (fun (a, d) -> a <> d) |> Seq.length

/// The data labels `DataLabels = Ends` declares for a series chart: a value per
/// bar, a total per stack (none for a stack of shares, which ends at 100%), the
/// last value of each line or area.
let private declaredDataLabels<'Msg> (spec: ChartSpec<'Msg>) (data: SeriesData) : int =
    let drawn (j: int) (i: int) = Option.isSome data.Spans.[j].[i]

    match spec.DataLabels, spec.Kind with
    | Some ChartDataLabels.Ends, (ChartKind.Bar | ChartKind.Line | ChartKind.Area) ->
        let caps =
            data.Slots
            |> Array.filter (fun members -> not (data.Normalized && data.Plotted.[members.[0]].Stacked))
            |> Array.sumBy (fun members ->
                Seq.init data.N id
                |> Seq.filter (fun i -> members |> Array.exists (fun j -> drawn j i))
                |> Seq.length)

        let ends =
            if data.N = 0 then
                0
            else
                Seq.init data.M id
                |> Seq.filter (fun j -> data.Plotted.[j].Kind <> ChartSeriesKind.Bar && drawn j (data.N - 1))
                |> Seq.length

        caps + ends
    | _ -> 0

/// The annotation labels a chart declares: one per labelled annotation that
/// resolves to a place on it.
let private declaredAnnotationLabels (data: SeriesData) (categoryAxis: CategoryAxis) : int =
    [ yield! data.ReferenceLines |> Array.map snd
      yield! data.ReferenceLinesX |> Array.map snd
      yield! data.ValueBands |> Array.map (fun (_, _, _, label) -> label)
      yield! categoryAxis.EventMarkers |> Array.map snd
      yield! categoryAxis.XBands |> Array.map (fun (_, _, _, label) -> label) ]
    |> List.filter Option.isSome
    |> List.length

/// The scatter marks and the cells they occupy: the canvas is divided into
/// squares one point across, and each mark is counted in the square its centre
/// is in, so the cost is one step a mark.
let private scatterOccupancy (style: ChartStyle) (shapes: Shape list) : int * int =
    let side = 2.0 * style.ScatterPointRadius

    let cells =
        shapes
        |> List.choose (fun shape ->
            match shape with
            | Shape.Circle(cx, cy, _, _) -> Some(floor (cx / side), floor (cy / side))
            | _ -> None)

    List.length cells, cells |> List.distinct |> List.length

/// The measures a vertical chart and a horizontal Bar share; each adds its axes.
let private sharedMeasures<'Msg>
    (style: ChartStyle)
    (spec: ChartSpec<'Msg>)
    (data: SeriesData)
    (categoryAxis: CategoryAxis)
    (legendLayout: LegendLayout)
    (plot: PlotArea)
    (dataLabelShapes: Shape list)
    (annotationLabelShapes: Shape list)
    : LayoutMeasures =
    let hidden =
        match legendLayout.LegendPos with
        | ChartLegendPosition.Right ->
            Seq.init legendLayout.LegendTexts.Length float
            |> Seq.filter (fun j -> plot.PlotY0 + style.LegendRowPitchY * j + style.LegendSwatchSize > style.Height)
            |> Seq.length
        | _ -> 0

    { unmeasured with
        TruncatedLegendLabels = truncatedCount (legendLayout.LegendEntries |> Array.map snd) legendLayout.LegendTexts
        SuppressedDataLabels = declaredDataLabels spec data - List.length dataLabelShapes
        SuppressedAnnotationLabels = declaredAnnotationLabels data categoryAxis - List.length annotationLabelShapes
        LegendPlacement = legendLayout.LegendPos
        LegendBandOverflow = legendLayout.BandOverflow
        HiddenLegendEntries = hidden
        PlotUnits = max 0.0 plot.PlotW * max 0.0 plot.PlotH }

/// What a chart in the vertical frame measured.
let private verticalMeasures<'Msg>
    (style: ChartStyle)
    (spec: ChartSpec<'Msg>)
    (data: SeriesData)
    (valueAxis: ValueAxis)
    (categoryAxis: CategoryAxis)
    (frame: Frame)
    (legendLayout: LegendLayout)
    (plot: PlotArea)
    (seriesShapes: Shape list)
    (dataLabelShapes: Shape list)
    (annotationLabelShapes: Shape list)
    (unplacedSeriesLabels: int)
    : LayoutMeasures =
    let shared =
        { sharedMeasures style spec data categoryAxis legendLayout plot dataLabelShapes annotationLabelShapes with
            UnplacedSeriesLabels = unplacedSeriesLabels
            UnmatchedRows = 0 }

    match spec.Kind with
    // Polar: no axis is drawn, and its categories are its legend's entries.
    | ChartKind.Pie
    | ChartKind.Donut -> shared
    | _ ->
        let truncatedValueTicks =
            truncatedCount
                (valueAxis.Ticks |> List.map valueAxis.YTickText)
                (valueAxis.Ticks |> List.map frame.YTickLabelText)
            + (match valueAxis.Right with
               | Some right ->
                   truncatedCount
                       (right.Ticks |> List.map right.YTickText)
                       (right.Ticks |> List.map frame.Y2TickLabelText)
               | None -> 0)

        if categoryAxis.IsContinuousX then
            // The ticks that carry a label: all of them, but where times are thinned.
            let ticks =
                match categoryAxis.XClock with
                | Some _ -> plot.XLabelTexts |> Array.filter (fun text -> text <> "") |> Array.length
                | None -> List.length categoryAxis.XTicks

            let positions =
                categoryAxis.XValues
                |> Array.filter (System.Double.IsNaN >> not)
                |> Array.distinct
                |> Array.length

            let marks, cells =
                match spec.Kind with
                | ChartKind.Scatter -> scatterOccupancy style seriesShapes
                | _ -> 0, 0

            { shared with
                XLabelDegrees = if ticks = 0 then None else Some plot.TiltDegrees
                XLabelStride =
                    if ticks = 0 then
                        0
                    elif categoryAxis.IsTemporal then
                        max 1 ((positions + ticks - 1) / ticks)
                    else
                        1
                TruncatedTickLabels = truncatedValueTicks + truncatedCount plot.XLabelsAuthored plot.XLabelTexts
                ScatterMarks = marks
                ScatterCells = cells }
        else
            { shared with
                XLabelDegrees = if data.N = 0 then None else Some plot.TiltDegrees
                XLabelStride = min 1 data.N
                TruncatedCategoryLabels = truncatedCount data.Categories plot.XLabelTexts
                TruncatedTickLabels = truncatedValueTicks }

/// A facet grid's measures: the whole chart's legend, and its panels' worst
/// label turn and stride with everything else added up.
let private facetedMeasures (legend: LayoutMeasures) (panels: LayoutMeasures list) : LayoutMeasures =
    let total (f: LayoutMeasures -> int) = panels |> List.sumBy f

    { legend with
        XLabelDegrees = panels |> List.map _.XLabelDegrees |> List.max
        XLabelStride = panels |> List.map _.XLabelStride |> List.max
        TruncatedCategoryLabels = total _.TruncatedCategoryLabels
        TruncatedTickLabels = total _.TruncatedTickLabels
        SuppressedDataLabels = total _.SuppressedDataLabels
        SuppressedAnnotationLabels = total _.SuppressedAnnotationLabels
        PlotUnits = panels |> List.sumBy _.PlotUnits
        ScatterMarks = total _.ScatterMarks
        ScatterCells = total _.ScatterCells }

/// One breached threshold of a chart's layout (D88): what a caller repairs from.
[<Sealed>]
type ChartLayoutFinding internal (code: string, value: float, threshold: float) =
    /// The stable code naming what was breached, e.g. `x-labels-vertical`.
    member _.Code = code
    /// The value measured.
    member _.Value = value
    /// The threshold it breached.
    member _.Threshold = threshold

/// What a chart's lowering measured of its own legibility (Phase 3124, D88),
/// beside the drawing `tryLowerWithDiagnostics` gives with it.
[<Sealed>]
type ChartLayoutDiagnostics internal (style: ChartStyle, measures: LayoutMeasures) =
    let degrees = defaultArg measures.XLabelDegrees 0.0
    let plotAreaFraction = r4 (measures.PlotUnits / (style.Width * style.Height))

    let overplotRatio =
        if measures.ScatterMarks = 0 then
            0.0
        else
            r4 (
                float (measures.ScatterMarks - measures.ScatterCells)
                / float measures.ScatterMarks
            )

    let findings =
        let above (code: string) (threshold: float) (value: float) =
            if value > threshold then
                [ ChartLayoutFinding(code, value, threshold) ]
            else
                []

        let any (code: string) (count: int) = above code 0.0 (float count)

        [ yield! above "x-labels-vertical" style.LabelTiltDegrees degrees
          yield! any "category-labels-truncated" measures.TruncatedCategoryLabels
          yield! any "tick-labels-truncated" measures.TruncatedTickLabels
          yield! any "legend-labels-truncated" measures.TruncatedLegendLabels
          yield! any "data-labels-suppressed" measures.SuppressedDataLabels
          yield! any "annotation-labels-suppressed" measures.SuppressedAnnotationLabels
          match measures.LegendBandOverflow with
          | Some(packed, available) -> yield ChartLayoutFinding("legend-band-overflowed", r2 packed, r2 available)
          | None -> ()
          yield! any "legend-entries-hidden" measures.HiddenLegendEntries
          yield! any "series-labels-unplaced" measures.UnplacedSeriesLabels
          if plotAreaFraction < minimumPlotAreaFraction then
              yield ChartLayoutFinding("plot-area-starved", plotAreaFraction, minimumPlotAreaFraction)
          yield! above "scatter-overplotted" maximumOverplotRatio overplotRatio
          yield! any "rows-unmatched" measures.UnmatchedRows ]

    /// How the x labels are set: `horizontal`, `tilted`, `vertical`, or `none`
    /// when none is drawn. A facet grid answers for its worst panel.
    member _.XLabelRung: string =
        match measures.XLabelDegrees with
        | None -> "none"
        | Some d when d <= 0.0 -> "horizontal"
        | Some d when d < style.VerticalTiltDegrees -> "tilted"
        | Some _ -> "vertical"

    /// The x labels' turn from horizontal, in degrees.
    member _.XLabelDegrees = degrees
    /// The data's x positions to one drawn label, rounded up: 1 on a category
    /// axis, more on a temporal axis whose calendar step spans several, 0 when
    /// no x label is drawn.
    member _.XLabelStride = measures.XLabelStride
    /// Category labels drawn cut short.
    member _.TruncatedCategoryLabels = measures.TruncatedCategoryLabels
    /// Value and date tick labels drawn cut short.
    member _.TruncatedTickLabels = measures.TruncatedTickLabels
    /// Legend labels drawn cut short.
    member _.TruncatedLegendLabels = measures.TruncatedLegendLabels
    /// Declared data labels that did not fit and are not drawn.
    member _.SuppressedDataLabels = measures.SuppressedDataLabels
    /// Declared annotation labels that did not fit and are not drawn.
    member _.SuppressedAnnotationLabels = measures.SuppressedAnnotationLabels
    /// Where the legend is drawn; `None` when there is none.
    member _.LegendPlacement: ChartLegendPosition = measures.LegendPlacement
    /// Whether a declared top or bottom legend did not fit its band and is drawn
    /// as the right-hand column instead.
    member _.LegendBandOverflowed = Option.isSome measures.LegendBandOverflow
    /// Legend entries below the canvas's bottom edge, where they are clipped.
    member _.HiddenLegendEntries = measures.HiddenLegendEntries
    /// The plot rectangle's share of the canvas, from 0 to 1.
    member _.PlotAreaFraction = plotAreaFraction
    /// The share of a scatter's marks drawn in a square another mark already
    /// holds, from 0 to 1; 0 on every other kind.
    member _.OverplotRatio = overplotRatio
    /// Every breached threshold, in D88's order. A clean chart has none.
    member _.Findings: ChartLayoutFinding list = findings

/// The one spelling of a chart's diagnostics as data: what the corpus pins and
/// what a tool answers with. A lowering result, not a wire document.
module ChartLayoutDiagnostics =
    open Fuaran.Core

    let private legendPlacementName (position: ChartLegendPosition) : string =
        match position with
        | ChartLegendPosition.None -> "None"
        | ChartLegendPosition.Top -> "Top"
        | ChartLegendPosition.Right -> "Right"
        | ChartLegendPosition.Bottom -> "Bottom"
        | ChartLegendPosition.EndsWithSeries -> "EndsWithSeries"

    /// The diagnostics as a JSON value.
    let toJson (diagnostics: ChartLayoutDiagnostics) : JVal =
        JObj
            [ "findings",
              JArr
                  [ for f in diagnostics.Findings ->
                        JObj
                            [ "code", JStr f.Code
                              "threshold", JFloat f.Threshold
                              "value", JFloat f.Value ] ]
              "hiddenLegendEntries", JInt diagnostics.HiddenLegendEntries
              "legendBandOverflowed", JBool diagnostics.LegendBandOverflowed
              "legendPlacement", JStr(legendPlacementName diagnostics.LegendPlacement)
              "overplotRatio", JFloat diagnostics.OverplotRatio
              "plotAreaFraction", JFloat diagnostics.PlotAreaFraction
              "suppressedAnnotationLabels", JInt diagnostics.SuppressedAnnotationLabels
              "suppressedDataLabels", JInt diagnostics.SuppressedDataLabels
              "truncatedCategoryLabels", JInt diagnostics.TruncatedCategoryLabels
              "truncatedLegendLabels", JInt diagnostics.TruncatedLegendLabels
              "truncatedTickLabels", JInt diagnostics.TruncatedTickLabels
              "xLabelDegrees", JFloat diagnostics.XLabelDegrees
              "xLabelRung", JStr diagnostics.XLabelRung
              "xLabelStride", JInt diagnostics.XLabelStride ]

    /// A refused chart as a JSON value: it has no layout, so it answers with the
    /// refusal's code, the magnitude observed and the limit it breached.
    let refusalToJson (refusal: ChartRefusal) : JVal =
        let code, observed, limit =
            match refusal with
            | TooManySeries(series, limit) -> "too-many-series", series, limit
            | TooManyPoints(atLeast, limit) -> "too-many-points", atLeast, limit
            | TooManyFacets(facets, limit) -> "too-many-facets", facets, limit
            | NegativeShares count -> "negative-shares", count, 0
            | NonPositiveOnLog(_, _, _, count) -> "non-positive-on-log", count, 0
            | NotAnInstant(_, count) -> "not-an-instant", count, 0
            | MarkShape _ -> "mark-shape", 1, 0
            | TooManyFlows(flows, limit) -> "too-many-flows", flows, limit
            | TooManyFlowNodes(nodes, limit) -> "too-many-flow-nodes", nodes, limit
            | TooManyFanWedges(wedges, limit) -> "too-many-fan-wedges", wedges, limit
            | TooManyFunnelStages(stages, limit) -> "too-many-funnel-stages", stages, limit
            | TooManyWaterfallSteps(steps, limit) -> "too-many-waterfall-steps", steps, limit
            | TooManyPairedEntities(entities, limit) -> "too-many-paired-entities", entities, limit
            | TooManyCorrespondencePoints(points, limit) -> "too-many-correspondence-points", points, limit
            | BadBin(bin, bins, problem) ->
                (match problem with
                 | ChartBins.Problem.Unbounded -> "bin-unbounded"
                 | ChartBins.Problem.Empty -> "bin-empty"
                 | ChartBins.Problem.OutOfOrder -> "bin-out-of-order"
                 | ChartBins.Problem.Overlapping -> "bin-overlapping"
                 | ChartBins.Problem.Unequal -> "bin-unequal"),
                bin,
                bins

        JObj [ "refusal", JObj [ "code", JStr code; "limit", JInt limit; "observed", JInt observed ] ]

    /// The canonical text of either answer.
    let encode (result: Result<ChartLayoutDiagnostics, ChartRefusal>) : string =
        match result with
        | Ok diagnostics -> toJson diagnostics
        | Error refusal -> refusalToJson refusal
        |> Canonical.write Rendering.CrossHost

// ── The column a colour scale is keyed in ───────────────────────────────────

/// What a scale's column says beside its ramp's ends (Phase 2810; a list since Phase 3131,
/// D96): the word for a look that is no bin, and its swatch, by its left edge and middle.
type private RampKey =
    { Word: string
      Swatch: float -> float -> Shape list }

let private rampWords (scale: ColourScale) (valueText: float -> string) : string list =
    if scale.Ramp.Length = 0 then
        []
    else
        [ yield valueText scale.High
          yield! scale.Midpoint |> Option.map valueText |> Option.toList
          yield valueText scale.Low ]

/// How far to the right of the plot's edge the column reaches.
let private rampReserve (style: ChartStyle) (words: string list) : float =
    style.LegendColumnGap
    + style.LegendLabelOffsetX
    + (words
       |> List.fold (fun widest word -> max widest (TextMetrics.width style.TickFontSize word)) 0.0)

/// How far below its top a key's line stands from the next one's.
let private rampKeyLine (style: ChartStyle) : float =
    TextMetrics.lineHeight style.TickFontSize style.TextLineHeightFactor

/// Where the first key stands below the ramp's foot.
let private rampKeyDrop (style: ChartStyle) : float =
    style.CategoryLabelOffsetY - style.TickLabelBaselineDy

/// The column beside a plot whose right edge is `plotX1`: one swatch a stop with the
/// highest bin on top, the scale's ends and midpoint beside it, and the keys below.
let private rampColumn
    (style: ChartStyle)
    (scale: ColourScale)
    (valueText: float -> string)
    (keys: RampKey list)
    (plotX1: float)
    (y0: float)
    (y1: float)
    : Shape list =
    let stops = scale.Ramp.Length
    let stopH = (y1 - y0) / float stops
    let swatchX = r2 (plotX1 + style.LegendColumnGap)
    let labelX = r2 (plotX1 + style.LegendColumnGap + style.LegendLabelOffsetX)

    let labelAt (y: float) (text: string) =
        Shape.Label(
            labelX,
            r2 (y + style.TickLabelBaselineDy),
            TextSource.Literal text,
            textStyle style (Some style.LabelOpacity) TextAnchor.Start style.TickFontSize Emphasis.Normal
        )

    [ for k in 0 .. stops - 1 do
          yield
              Shape.Rectangle(
                  swatchX,
                  r2 (y0 + stopH * float (stops - 1 - k)),
                  style.LegendSwatchSize,
                  r2 stopH,
                  None,
                  styleFill scale.Ramp.[k]
              )

      if stops > 0 then
          yield labelAt y0 (valueText scale.High)

          match scale.Midpoint with
          | Some mid -> yield labelAt ((y0 + y1) / 2.0) (valueText mid)
          | None -> ()

          yield labelAt y1 (valueText scale.Low)

      for k, key in List.indexed keys do
          let y = y1 + rampKeyDrop style + rampKeyLine style * float k
          yield! key.Swatch swatchX y
          yield labelAt y key.Word ]

/// A key's swatch as a square in a look of its own.
let private squareSwatch (style: ChartStyle) (look: DrawStyle) (x: float) (y: float) : Shape =
    Shape.Rectangle(
        x,
        r2 (y - style.LegendSwatchSize / 2.0),
        style.LegendSwatchSize,
        style.LegendSwatchSize,
        None,
        look
    )

/// The heatmap arm: a validated, capped grid to a canonical `DrawingSpec`.
let private lowerHeatmap<'Msg> (style: ChartStyle) (spec: ChartSpec<'Msg>) (grid: HeatmapGrid) : Lowered =
    let tickSize = style.TickFontSize
    let lineHeight = TextMetrics.lineHeight tickSize style.TextLineHeightFactor

    let widestOf (fontSize: float) (texts: string seq) : float =
        texts |> Seq.fold (fun acc t -> max acc (TextMetrics.width fontSize t)) 0.0

    let xTitle = axisTitleOf spec.XTitle spec.XField
    let yTitle = axisTitleOf spec.YTitle grid.RowField
    let n = grid.XKeys.Length
    let m = grid.RowKeys.Length

    // Present values in grid order (column-major), for the scale's data extent.
    let values =
        [ for i in 0 .. n - 1 do
              for j in 0 .. m - 1 do
                  match Map.tryFind (i, j) grid.Cells with
                  | Some v -> v
                  | None -> () ]

    let scale = colourScale style spec.Scale values
    let _, _, step, _ = niceDomain style.TargetTickCount scale.Low scale.High

    let valueText (v: float) =
        formatValue spec.ValueFormat 1.0 false step v

    // ── Top margin (the subtitle's line, as every arm reserves it) ──
    let subtitleBand =
        match spec.Subtitle with
        | Some _ -> TextMetrics.lineHeight style.SubtitleFontSize style.TextLineHeightFactor
        | None -> 0.0

    let plotY0 = r2 (style.MarginTop + subtitleBand)
    let plotY1 = r2 (style.Height - style.MarginBottom)

    // ── Left margin: the row labels (Phase 879's derivation) ──
    let leftCeiling = style.MarginLeftMaxShare * style.Width

    let yTitleBand =
        match yTitle with
        | Some _ -> lineHeight + style.AxisLabelPadding
        | None -> 0.0

    let rowTextBudget =
        max 0.0 (leftCeiling - style.TickLabelGap - style.AxisLabelPadding - yTitleBand)

    let rowLabels =
        grid.RowKeys |> Array.map (TextMetrics.truncateToWidth tickSize rowTextBudget)

    let requiredLeft =
        style.TickLabelGap
        + widestOf tickSize rowLabels
        + style.AxisLabelPadding
        + yTitleBand

    let plotX0 = r2 (max style.MarginLeft (min leftCeiling requiredLeft))

    // ── Right: the legend ramp's column ──
    let showLegend =
        match spec.LegendPosition with
        | Some ChartLegendPosition.None -> false
        | _ -> true

    // Phase 2810 — a chart with any withheld cell keys it under the ramp, so the
    // column is wide enough for that entry's word too. None withheld: no key, and
    // the column is exactly 2655's.
    let keys =
        [ if not grid.Withheld.IsEmpty then
              { Word = withheldWord
                Swatch = fun x y -> [ squareSwatch style (withheldStyle style) x y ] } ]

    let legendReserve =
        if showLegend then
            rampReserve style (rampWords scale valueText @ (keys |> List.map _.Word))
        else
            0.0

    let plotX1 = r2 (style.Width - style.MarginRight - legendReserve)
    let plotW = plotX1 - plotX0
    let plotH = plotY1 - plotY0
    let cellW = if n > 0 then plotW / float n else 0.0
    let cellH = if m > 0 then plotH / float m else 0.0
    let gap = style.HeatmapCellGap
    let half = gap / 2.0
    let centreX (i: int) = plotX0 + cellW * float i + cellW / 2.0
    let centreY (j: int) = plotY0 + cellH * float j + cellH / 2.0

    let fillOf (v: float) : string =
        if scale.Ramp.Length = 0 then
            style.Ink
        else
            scale.Ramp.[scale.BinOf v]

    // ── Cells, in column-major order ──
    let absentStyle =
        { styleStrokeInk style style.GridOpacity style.GridStrokeWidth with
            Fill = Some(Binding.Static(Some "none")) }

    let cells =
        [ for i in 0 .. n - 1 do
              for j in 0 .. m - 1 do
                  let x = r2 (plotX0 + cellW * float i + half)
                  let y = r2 (plotY0 + cellH * float j + half)
                  let w = r2 (max 0.0 (cellW - gap))
                  let h = r2 (max 0.0 (cellH - gap))

                  let xKey = grid.XKeys.[i]
                  let rowKey = grid.RowKeys.[j]

                  match Map.tryFind (i, j) grid.Cells with
                  | _ when grid.Withheld.Contains(i, j) ->
                      // Phase 2810 (D38) — a WITHHELD cell: the withheld
                      // placeholder fitted to the cell, with the cell's own mark
                      // and a readout that carries no number.
                      Shape.Rectangle(
                          x,
                          y,
                          w,
                          h,
                          None,
                          withheldStyle style
                          |> withMark grid.ValueField (heatmapCellKey xKey rowKey)
                          |> withheldTip rowKey xKey
                      )
                  | Some v ->
                      Shape.Rectangle(
                          x,
                          y,
                          w,
                          h,
                          None,
                          styleFill (fillOf v)
                          |> withMark grid.ValueField (heatmapCellKey xKey rowKey)
                          |> withFact (Map.tryFind (i, j) grid.Facts)
                          |> withTip (
                              rowKey
                              + tipSeparator
                              + xKey
                              + tipSeparator
                              + formatValue spec.ValueFormat 1.0 false v v
                          )
                      )
                  | None -> Shape.Rectangle(x, y, w, h, None, absentStyle) ]

    // ── The value written on each present cell (`DataLabels = Ends`) ──
    let cellLabels =
        match spec.DataLabels with
        | Some ChartDataLabels.Ends ->
            let labelStyle =
                { baseStyle with
                    Fill = Some(Binding.Static(Some style.RampLabelInk))
                    TextAnchor = Some TextAnchor.Middle
                    FontSize = Some style.DataLabelFontSize
                    Emphasis = Some Emphasis.Normal
                    FontFamily = Some style.FontFamily }

            let room = 2.0 * style.DataLabelPadding

            [ for i in 0 .. n - 1 do
                  for j in 0 .. m - 1 do
                      match Map.tryFind (i, j) grid.Cells with
                      | Some v ->
                          let text = valueText v

                          if
                              TextMetrics.fitsBox
                                  style.DataLabelFontSize
                                  style.TextLineHeightFactor
                                  (cellW - gap - room)
                                  (cellH - gap - room)
                                  text
                          then
                              Shape.Label(
                                  r2 (centreX i),
                                  r2 (centreY j + style.TickLabelBaselineDy),
                                  TextSource.Literal text,
                                  labelStyle
                              )
                      | None -> () ]
        | _ -> []

    // ── Row + column labels ──
    let chromeLabel (anchor: TextAnchor) =
        textStyle style (Some style.LabelOpacity) anchor tickSize Emphasis.Normal

    let rowLabelShapes =
        rowLabels
        |> Array.mapi (fun j text ->
            Shape.Label(
                r2 (plotX0 - style.TickLabelGap),
                r2 (centreY j + style.TickLabelBaselineDy),
                TextSource.Literal text,
                chromeLabel TextAnchor.End
            ))
        |> Array.toList

    let columnLabels =
        grid.XKeys |> Array.map (TextMetrics.truncateToWidth tickSize cellW)

    let columnLabelShapes =
        columnLabels
        |> Array.mapi (fun i text ->
            Shape.Label(
                r2 (centreX i),
                r2 (plotY1 + style.CategoryLabelOffsetY),
                TextSource.Literal text,
                chromeLabel TextAnchor.Middle
            ))
        |> Array.toList

    // ── Axis titles (the shared rules: x centred below, y rotated left) ──
    let axisTitleStyle (anchor: TextAnchor) =
        textStyle style None anchor tickSize Emphasis.Normal

    let axisTitles =
        (match xTitle with
         | Some t ->
             [ Shape.Label(
                   r2 ((plotX0 + plotX1) / 2.0),
                   r2 (style.Height - style.AxisTitleBottomOffset),
                   boundText tickSize plotW t,
                   axisTitleStyle TextAnchor.Middle
               ) ]
         | None -> [])
        @ (match yTitle with
           | Some t ->
               [ Shape.Label(
                     r2 style.YAxisTitleOffsetX,
                     r2 ((plotY0 + plotY1) / 2.0),
                     boundText tickSize plotH t,
                     { axisTitleStyle TextAnchor.Middle with
                         Rotation = Some(r2 -style.YAxisTitleDegrees) }
                 ) ]
           | None -> [])

    let legend =
        if showLegend && scale.Ramp.Length > 0 then
            rampColumn style scale valueText keys plotX1 plotY0 plotY1
        else
            []

    let titleShapes, subtitleShapes =
        titleBlock style spec.Title spec.Subtitle plotX0 plotX1

    // ── The accessible summary (Phase 921's posture, the heatmap's clauses) ──
    let name (s: string) = clampText summaryMaxNameChars s
    let absent = n * m - grid.Cells.Count - grid.Withheld.Count

    let clauses =
        [ yield
              sprintf
                  "%s of %s by %s and %s"
                  (summaryKindWords ChartKind.Heatmap false [||])
                  (name grid.ValueField)
                  (name spec.XField)
                  (name grid.RowField)
          yield sprintf "%d columns by %d rows" n m
          if values.IsEmpty then
              yield "no values"
          else
              yield sprintf "values from %s to %s" (valueText (List.min values)) (valueText (List.max values))
          if absent > 0 then
              yield sprintf "%d cells empty" absent
          yield! withheldClause grid.Withheld.Count ]

    { Drawing =
        cells
        @ cellLabels
        @ rowLabelShapes
        @ columnLabelShapes
        @ axisTitles
        @ legend
        @ titleShapes
        @ subtitleShapes
        |> onCanvas
            style
            spec.Title
            (Some(clampText summaryMaxChars (String.concat summaryClauseSeparator clauses + ".")))
      Measure =
        fun () ->
            { unmeasured with
                XLabelDegrees = if n = 0 then None else Some 0.0
                XLabelStride = min 1 n
                TruncatedCategoryLabels = truncatedCount grid.XKeys columnLabels + truncatedCount grid.RowKeys rowLabels
                SuppressedDataLabels =
                    (match spec.DataLabels with
                     | Some ChartDataLabels.Ends -> List.length values - List.length cellLabels
                     | _ -> 0)
                LegendPlacement =
                    (if List.isEmpty legend then
                         ChartLegendPosition.None
                     else
                         ChartLegendPosition.Right)
                PlotUnits = max 0.0 plotW * max 0.0 plotH }
      Readout = fun () -> None }

/// Phase 3129 (D94) — how near a pointer must be to a chart's handle: a target of 24 units
/// across, which the client never lets fall below 24 CSS pixels.
[<Literal>]
let private handleHitRadius = 12.0

let private readoutSeries (style: ChartStyle) (data: SeriesData) : ChartReadoutSeries array =
    data.Plotted
    |> Array.mapi (fun j s ->
        { Field = s.Field
          Name = s.Words
          Colour = colourFor style j
          Shown = not data.Muted.[j] })

/// A chart's handles as a drawing's own (Phase 3129, D94): each stands where the value it
/// moves is drawn, and carries the scale of the axis it moves along, so a client turns a
/// place into a value by the arithmetic that placed the marks. `along` is the scale of the
/// value axis, left or right, and `x` that of a continuous x axis; `across` is where a
/// line, a marker or a point stands on the axis it does not move along.
let private drawingHandles
    (held: SeriesData)
    (horizontal: bool)
    (along: bool -> DrawingScaleKind -> DrawingScale)
    (x: DrawingScaleKind -> DrawingScale)
    (across: DrawnHandle -> float)
    (spec: ChartSpec<'Msg>)
    : DrawingHandle list =
    [ for h in held.Handles do
          let kind = handleKind spec h.Handle
          let least, most = h.Ends

          let onX, scale =
              match h.Handle.Moves, h.Point with
              | (ChartHandleMove.ReferenceLineX _ | ChartHandleMove.EventMarker _), _ -> true, x kind
              | _, Some(j, _) -> horizontal, along held.Plotted.[j].Secondary kind
              | _ -> horizontal, along false kind

          let moved =
              { Defaults.drawingHandle ("handle-" + string h.Index) h.Handle.Label with
                  HitRadius = Some handleHitRadius
                  Step =
                      match kind with
                      | DrawingScaleKind.Instant _ -> h.Handle.Step |> Option.map (fun seconds -> seconds * 1000.0)
                      | _ -> h.Handle.Step }

          let bounds: RangePair = { Min = least; Max = most }

          yield
              if onX then
                  { moved with
                      X = Some h.Rest
                      XBounds = Some bounds
                      XScale = Some scale
                      XStateKey = Some h.Handle.StateKey
                      Y = Some(r2 (across h)) }
              else
                  { moved with
                      X = Some(r2 (across h))
                      Y = Some h.Rest
                      YBounds = Some bounds
                      YScale = Some scale
                      YStateKey = Some h.Handle.StateKey } ]

/// The scale of a value axis between two places, for `drawingHandles`.
let private valueScaleAt
    (valueAxis: ValueAxis)
    (placeFrom: float, placeTo: float)
    (secondary: bool)
    kind
    : DrawingScale =
    let axis =
        match valueAxis.Right with
        | Some right when secondary -> right
        | _ -> valueAxis

    { Kind = kind
      PlaceFrom = r2 placeFrom
      PlaceTo = r2 placeTo
      ValueFrom = axis.NiceLo
      ValueTo = axis.NiceHi }

/// `ChartReadout.HandleWords`: a value as its axis writes one alone, a date to the day and an
/// instant to the minute or finer.
let private handleWords<'Msg> (spec: ChartSpec<'Msg>) (valueAxis: ValueAxis) (index: int) (v: float) : string =
    let handle = spec.Handles.[index]

    match handleKind spec handle, handle.Moves with
    | DrawingScaleKind.Day, _ -> Temporal.dayText (int v)
    | DrawingScaleKind.Instant _, _ -> Instants.exactText v
    | _, ChartHandleMove.ReferenceLineX _ -> numberKey v
    | _, ChartHandleMove.Point(_, _, field, _) when
        spec.Series
        |> Option.defaultValue []
        |> List.tryFind (fun s -> s.Field = field)
        |> Option.exists ChartColumns.isSecondary
        ->
        (Option.defaultValue valueAxis valueAxis.Right).TipValueText v
    | _ -> valueAxis.TipValueText v

/// Where a moved point stands on the category axis: the middle of its own bar, or its place
/// on the line.
let private pointAcross (data: SeriesData) (marks: SeriesMarks) (otherwise: float) (h: DrawnHandle) : float =
    match h.Point with
    | None -> otherwise
    | Some(j, row) ->
        match data.Slots |> Array.tryFindIndex (Array.contains j) with
        | Some slot -> marks.SlotX row slot + marks.SlotW / 2.0
        | None -> marks.XCentre row

/// What a client reads the vertical frame by (Phase 3128, D92), from the very values
/// its marks were placed and its tips were written with.
let private readoutOf<'Msg>
    (style: ChartStyle)
    (spec: ChartSpec<'Msg>)
    (rows: Row list)
    (data: SeriesData)
    (valueAxis: ValueAxis)
    (categoryAxis: CategoryAxis)
    (frame: Frame)
    (plot: PlotArea)
    (marks: SeriesMarks)
    (legend: ChartLegendBox array)
    : ChartReadout =
    let rowArray = List.toArray rows
    let markKeys = unfacetedMarkKeys spec rows
    let scatter = spec.Kind = ChartKind.Scatter

    let xOf (i: int) : float =
        if data.Bins.Length > 0 || (scatter && not categoryAxis.IsTemporal) then
            plot.XScale categoryAxis.XValues.[i]
        else
            marks.XCentre i

    /// The end of a window a row would be named by: its cell as the data holds it, so
    /// what is written to state compares with the column it came from.
    let stopOf (i: int) : ChartStop =
        if categoryAxis.IsNumericX && not categoryAxis.IsTemporal then
            ChartStop.Number categoryAxis.XValues.[i]
        else
            match Map.tryFind spec.XField rowArray.[i] with
            | Some(:? string) -> ChartStop.Text data.Categories.[i]
            | Some(:? float as v) when not categoryAxis.IsTemporal -> ChartStop.Number v
            | Some(:? int as v) when not categoryAxis.IsTemporal -> ChartStop.Number(float v)
            | _ -> ChartStop.Text data.Categories.[i]

    let stops: ChartReadoutStop array =
        [| 0 .. data.N - 1 |]
        |> Array.filter (fun i ->
            categoryAxis.Holds i
            && not (categoryAxis.IsContinuousX && System.Double.IsNaN categoryAxis.XValues.[i]))
        // One stop a place on the axis, whatever pixel it rounds to: a dense chart draws
        // several places at one.
        |> Array.sortBy (fun i -> fst categoryAxis.Places.[i], i)
        |> Array.fold
            (fun (groups: (float * int list) list) i ->
                let place = fst categoryAxis.Places.[i]

                match groups with
                | (at, held) :: rest when at = place -> (at, i :: held) :: rest
                | _ -> (place, [ i ]) :: groups)
            []
        |> List.rev
        |> List.map (fun (_, held) ->
            let held = List.rev held
            let i = List.head held
            let from, till = categoryAxis.Places.[i]

            { At = xOf i
              Place = from
              EndPlace = till
              Words = data.Names.[i]
              From =
                (if data.Bins.Length > 0 then
                     ChartStop.Number from
                 else
                     stopOf i)
              To =
                (if data.Bins.Length > 0 then
                     ChartStop.Number till
                 else
                     stopOf i)
              Rows = List.toArray held }
            : ChartReadoutStop)
        |> List.toArray

    let axisOf (j: int) : ValueAxis * (float -> float) =
        match valueAxis.Right with
        | Some right when data.Plotted.[j].Secondary -> right, plot.Y2Scale
        | _ -> valueAxis, plot.YScale

    let sizeWords (i: int) : string =
        match scatterChannel spec spec.SizeField with
        | Some field when data.Sizes.[i].IsSome ->
            tipSeparator
            + field
            + " "
            + formatValue None 1.0 false data.Sizes.[i].Value data.Sizes.[i].Value
        | _ -> ""

    let entry (i: int) (j: int) : ChartReadoutEntry =
        let axis, scale = axisOf j

        let state, y, value, words =
            if data.Withheld.[i] then
                ChartReadoutState.Withheld, None, None, withheldWord
            else
                match data.Spans.[j].[i], data.Shown.[j].[i] with
                | Some(_, till), Some shown ->
                    let interval =
                        match data.Intervals.[j].[i] with
                        | Some(lo, hi) -> " (" + axis.TipValueText lo + intervalDash + axis.TipValueText hi + ")"
                        | None -> ""

                    ChartReadoutState.Released,
                    Some(scale till),
                    data.Series.[j].[i],
                    axis.TipValueText shown + interval + sizeWords i
                | _ -> ChartReadoutState.Missing, None, None, missingWords

        { Series = j
          Row = i
          MarkId = data.Plotted.[j].Field + "|" + markKeys.[i]
          State = state
          Y = y
          Value = value
          Words = words }

    let shown = [| 0 .. data.M - 1 |] |> Array.filter (fun j -> not data.Muted.[j])

    { X0 = r2 frame.PlotX0
      Y0 = r2 plot.PlotY0
      X1 = r2 plot.PlotX1
      Y1 = r2 plot.PlotY1
      Axis =
        (if categoryAxis.IsTemporal then ChartReadoutAxis.Time
         elif categoryAxis.IsNumericX then ChartReadoutAxis.Number
         else ChartReadoutAxis.Category)
      Band =
        (if data.Bins.Length > 0 then marks.SlotW
         elif categoryAxis.IsContinuousX then 0.0
         else plot.BandW)
      Stops = stops
      Marks = [||]
      Series = readoutSeries style data
      Legend = legend
      Shares = data.Normalized
      Planar = scatter
      Window = categoryAxis.Window
      Entries =
        fun k ->
            [| for i in stops.[k].Rows do
                   for j in shown -> entry i j |]
      PlaceOf = categoryAxis.PlaceOf
      XAt =
        (if categoryAxis.IsContinuousX then
             plot.XScale
         else
             int >> plot.CentreX)
      YAt = plot.YScale
      ValueWords = valueAxis.TipValueText
      HandleWords = handleWords spec valueAxis }

/// A chart whose series may be muted and which has no x axis to step along: a
/// horizontal bar or a grid of panels.
let private legendReadout
    (spec: ChartSpec<'Msg>)
    (style: ChartStyle)
    (data: SeriesData)
    (valueAxis: ValueAxis)
    (legend: ChartLegendBox array)
    : ChartReadout =
    { X0 = 0.0
      Y0 = 0.0
      X1 = 0.0
      Y1 = 0.0
      Axis = ChartReadoutAxis.Category
      Band = 0.0
      Stops = [||]
      Marks = [||]
      Series = readoutSeries style data
      Legend = legend
      Shares = data.Normalized
      Planar = false
      Window = None
      Entries = fun _ -> [||]
      PlaceOf = fun _ -> None
      XAt = id
      YAt = id
      ValueWords = valueAxis.TipValueText
      HandleWords = handleWords spec valueAxis }

/// A series mark's own identity, or the series part of a datum's (`withMark`).
let private seriesOfMark (shape: Shape) : string =
    match shape with
    | Shape.Group(_, s)
    | Shape.Rectangle(_, _, _, _, _, s)
    | Shape.Line(_, _, _, _, s)
    | Shape.Polyline(_, s)
    | Shape.Polygon(_, s)
    | Shape.Curve(_, s)
    | Shape.Circle(_, _, _, s)
    | Shape.Ellipse(_, _, _, _, s)
    | Shape.Label(_, _, _, s) ->
        match s.MarkId with
        | Some id when id.Contains "|" -> id.Substring(0, id.IndexOf "|")
        | Some id -> id
        | None -> ""

/// `seriesMarks` without the placeholders of muted series: a withheld row draws one
/// for each series, and a muted series draws nothing (Phase 3128, D92).
let private shownMarks (data: SeriesData) (marks: SeriesMarks) : SeriesMarks =
    if Array.contains true data.Muted then
        let muted =
            data.Plotted
            |> Array.mapi (fun j s -> if data.Muted.[j] then Some s.Field else None)
            |> Array.choose id

        { marks with
            SeriesShapes =
                marks.SeriesShapes
                |> List.filter (fun shape -> not (Array.contains (seriesOfMark shape) muted)) }
    else
        marks

/// The core lowering: an ALREADY-CAPPED row list to a canonical `DrawingSpec`,
/// under an explicit `ChartStyle` (Phase 885 — every colour, size, weight and
/// offset below reads from it). The public entry points (`lower` / `lowerWith` /
/// `lowerWithStyle` / `tryLower*`) apply the Phase-790 cost caps before this
/// runs, so it never sees an over-budget input.
/// Lowered arms: `Bar` (grouped + stacked), `Line`, `Area` (overlaid +
/// stacked), `Scatter` (linear numeric x), `Pie` (polar, single-series) —
/// Phases 533 + 637 + 636 + 638, and `Heatmap` (Phase 2655, `lowerHeatmap`
/// above — a cell grid, not a series). `Stacked = true` on a kind where
/// stacking is meaningless (`Line`, `Scatter`, `Pie`) is ignored — the flag
/// only changes `Bar` / `Area` geometry.
/// The vertical frame every kind but a horizontal Bar is drawn in.
let private lowerVertical<'Msg>
    (style: ChartStyle)
    (spec: ChartSpec<'Msg>)
    (rows: Row list)
    (data: SeriesData)
    (valueAxis: ValueAxis)
    (categoryAxis: CategoryAxis)
    (frame: Frame)
    (layoutClauses: string list)
    : Lowered =
    // Names at the lines' ends are tried first where they are asked for. Where they do
    // not all fit, the legend takes them: a name is never dropped (Phase 3127).
    let laidOut (endsAdmitted: bool) =
        let legendLayout = legendLayout style spec data frame endsAdmitted
        let plot = plotArea style spec data valueAxis categoryAxis frame legendLayout
        legendLayout, plot, seriesMarks style spec data valueAxis categoryAxis frame plot |> shownMarks data

    let atEnds, endsPlot, endsMarks = laidOut true

    let seriesEnds =
        if atEnds.LegendPos = ChartLegendPosition.EndsWithSeries then
            seriesEnds style data valueAxis frame atEnds endsPlot endsMarks
        else
            Some([], [||])

    let legendLayout, plot, marks =
        if seriesEnds.IsSome then
            atEnds, endsPlot, endsMarks
        else
            laidOut false

    let axisChrome =
        axisChrome style spec data valueAxis categoryAxis frame legendLayout plot

    let annotations = annotationMarks style data categoryAxis frame plot

    let dataLabelShapes =
        dataLabels style spec data valueAxis frame legendLayout plot marks annotations.AnnotationLabelBoxes

    let titles = legendAndTitles style spec frame legendLayout plot axisChrome
    let pieShapes = pieMarks style spec data valueAxis frame plot

    // Phase 3129 (D94) — a value outside the window has nothing here to drag.
    let handles =
        let numericPoints = spec.Kind = ChartKind.Scatter && not categoryAxis.IsTemporal

        let across (h: DrawnHandle) : float =
            match h.Handle.Moves, h.Point with
            | ChartHandleMove.ReferenceLine _, _ -> plot.PlotX1
            | _, Some(_, row) when numericPoints -> plot.XScaleRaw categoryAxis.XValues.[row]
            | _ -> pointAcross data marks plot.PlotY1 h

        let x (kind: DrawingScaleKind) : DrawingScale =
            { Kind = kind
              PlaceFrom = plot.XScale categoryAxis.XNiceLo
              PlaceTo = plot.XScale categoryAxis.XNiceHi
              ValueFrom = categoryAxis.XNiceLo
              ValueTo = categoryAxis.XNiceHi }

        let shown =
            match categoryAxis.Window with
            | None -> data
            | Some(lo, hi) ->
                let inside (h: DrawnHandle) =
                    match h.Handle.Moves, h.Point with
                    | _, Some(_, row) -> categoryAxis.Holds row
                    | ChartHandleMove.ReferenceLine _, _ -> true
                    | _ -> h.Now >= lo && h.Now <= hi

                { data with
                    Handles = Array.filter inside data.Handles }

        drawingHandles shown false (valueScaleAt valueAxis (plot.PlotY1, plot.PlotY0)) x across spec

    // Phase 3128 (D92) — what lies along a windowed axis is cut at the plot's edges.
    // The chrome beside the plot does not lie along it, and is left alone.
    let cut: Shape list -> Shape list =
        match categoryAxis.Window with
        | None -> id
        | Some _ -> List.collect (PlotCut.toX (r2 frame.PlotX0) (r2 plot.PlotX1))

    let cutTicks (shapes: Shape list) : Shape list =
        shapes
        |> List.collect (fun shape ->
            match shape with
            | Shape.Line(x1, _, x2, _, _) when x1 = x2 -> cut [ shape ]
            | _ -> [ shape ])

    // Pie is polar — no axes/gridlines/tick chrome; every other arm assembles
    // the shared cartesian chrome in painter's order: gridlines (h then v), the
    // zero baseline, axes, tick marks, y-tick + x labels, axis titles, series,
    // legend, chart title. Since Phase 880 BOTH arms take the same `legend` in
    // the same slot — geometry, then legend, then titles.
    let shapes =
        match spec.Kind with
        | ChartKind.Pie
        | ChartKind.Donut when frame.PieRefused -> pieShapes ()
        | ChartKind.Pie
        | ChartKind.Donut -> pieShapes () @ titles.Legend @ titles.TitleShapes @ titles.SubtitleShapes
        | _ ->
            // Phase 1492 (§4l rung 1) — the RANGE BANDS, first of everything:
            // behind the series, and behind the grid and axes with it. This is
            // the half of the draw order the first two members could not
            // exercise, and it is why §4l states the order as data rather than
            // leaving it to a stylesheet. In inline SVG z-order IS emission
            // order, so a host that emitted a band after its series would draw
            // a tinted rectangle OVER the data: a valid document, a different
            // picture, and nothing in a schema or a validator could see it.
            //
            // Before the GRID too, not merely before the series. A gridline is
            // chrome for reading positions off the plot, and chrome a band
            // covered would go missing exactly where the band drew attention.
            cut annotations.RangeBandShapes
            @ axisChrome.Gridlines
            @ axisChrome.XGridlines
            @ axisChrome.ZeroLine
            @ axisChrome.Axes
            @ cutTicks axisChrome.TickMarks
            @ axisChrome.YTickLabels
            @ cut axisChrome.XLabels
            @ axisChrome.AxisTitles
            @ cut marks.SeriesShapes
            @ (seriesEnds |> Option.map fst |> Option.defaultValue [])
            // Phase 881 — the values sit ON the series, so they are painted
            // straight after it and before the legend: over their own marks,
            // under nothing that would obscure them.
            @ cut dataLabelShapes
            // Phase 1490 (§4l rung 3) — reference lines in FRONT of the series.
            // A threshold drawn under the bars it measures is a threshold the
            // reader cannot check the bars against.
            @ cut annotations.ReferenceLineShapes
            // Phase 1491 (§4l rung 3, beside the reference lines) — the event
            // markers, also in FRONT of the series. A shock drawn under the line
            // it explains is a shock the reader cannot line the data up against.
            @ cut annotations.EventMarkerShapes
            @ titles.Legend
            @ titles.TitleShapes
            @ titles.SubtitleShapes
            // Phase 1490 (§4l rung 4) — every annotation label LAST, above all
            // marks. Last literally, and not merely after the series: the label
            // is the only part of an annotation that carries authored words, and
            // a rung that put it under the legend column would suppress it on
            // exactly the charts that are busiest.
            @ cut annotations.AnnotationLabelShapes

    { Drawing =
        { onCanvas style spec.Title (accessibleSummaryOf spec data valueAxis categoryAxis frame layoutClauses) shapes with
            Handles = handles }
      Measure =
        fun () ->
            verticalMeasures
                style
                spec
                data
                valueAxis
                categoryAxis
                frame
                legendLayout
                plot
                marks.SeriesShapes
                dataLabelShapes
                annotations.AnnotationLabelShapes
                (if seriesEnds.IsNone then
                     legendLayout.LegendEntries.Length
                 else
                     0)
      Readout =
        fun () ->
            if data.IsPie then
                None
            else
                let legend =
                    match seriesEnds with
                    | Some(_, boxes) when boxes.Length > 0 -> boxes
                    | _ -> titles.LegendBoxes

                Some(readoutOf style spec rows data valueAxis categoryAxis frame plot marks legend) }

// ═══ The layout members (Phase 2843, D86) ═══════════════════════════════════
//
//  D39 ruling 2 set orientation and facets apart from the mark channels: each
//  owns the whole FRAME rather than a mark. Both are built here from the stages
//  above, never beside them.
//
//   * A HORIZONTAL Bar is the vertical Bar's marks drawn in a transposed plot.
//     The marks stage runs unchanged over a plot whose category axis runs DOWN
//     the canvas and whose value scale runs ACROSS it, and every mark is then
//     mirrored across the diagonal (`transpose`), which swaps coordinates and
//     never computes one, so the bars, the stack gaps, the interval caps and the
//     withheld placeholders are the vertical rules exactly. The text is laid out
//     afresh: the category labels down the left, sized by the rule the vertical
//     frame applies to its value tick labels, and the value tick labels along
//     the bottom. A reference line is a vertical line, drawn and labelled by the
//     x reference line's own rule. An event marker, a range band and a temporal
//     axis have no place on a ranked category axis (FUARAN207) and are not drawn.
//   * A FACETED chart is one panel per distinct facet value, in first-appearance
//     order, in a grid of the smallest square number of columns that holds
//     them. Every panel is this lowering, under SHARED scales: the value domain
//     of all the rows, the continuous x domain of all the rows, and on a
//     category axis every category of all the rows, a panel missing one drawing
//     the gap D38 draws for a missing value. One legend and one title serve the
//     grid; each panel is titled with its facet value. A panel whose rows are
//     all withheld still draws its placeholders.

/// The facet grid's shared scales: the whole chart's value domain and its x axis.
type private SharedScales =
    { DataMin: float
      DataMax: float
      Axis: CategoryAxis }

/// Phase 2843 (D86) — the summary clauses the layout members add.
let private layoutClausesOf<'Msg> (spec: ChartSpec<'Msg>) (facets: int option) : string list =
    [ if horizontalApplies spec then
          yield "Bars drawn horizontally"
      match facetApplies spec, facets with
      | Some field, Some count -> yield sprintf "In %d panels by %s" count (clampText summaryMaxNameChars field)
      | _ -> () ]

/// Phase 2843 (D86) — what a horizontal Bar does not draw (FUARAN207) is
/// neutralised before any stage reads it.
let private layoutSpec<'Msg> (spec: ChartSpec<'Msg>) : ChartSpec<'Msg> =
    if horizontalApplies spec then
        { spec with
            Annotations =
                spec.Annotations
                |> Option.map (
                    List.filter (fun a ->
                        match a with
                        | ChartAnnotation.EventMarker _
                        | ChartAnnotation.RangeBand _ -> false
                        | _ -> true)
                ) }
    else
        spec

/// Phase 2843 (D86) — a shape mirrored across the diagonal: x and y swap, and a
/// rectangle's width and height, an ellipse's radii, with them.
let rec private transpose (shape: Shape) : Shape =
    let swap (p: DrawPoint) : DrawPoint = { X = p.Y; Y = p.X }

    match shape with
    | Shape.Group(children, s) -> Shape.Group(List.map transpose children, s)
    | Shape.Rectangle(x, y, w, h, c, s) -> Shape.Rectangle(y, x, h, w, c, s)
    | Shape.Line(x1, y1, x2, y2, s) -> Shape.Line(y1, x1, y2, x2, s)
    | Shape.Polyline(ps, s) -> Shape.Polyline(List.map swap ps, s)
    | Shape.Polygon(ps, s) -> Shape.Polygon(List.map swap ps, s)
    | Shape.Curve(cs, s) ->
        Shape.Curve(
            cs
            |> List.map (fun c ->
                match c with
                | CurveCommand.MoveTo p -> CurveCommand.MoveTo(swap p)
                | CurveCommand.LineTo p -> CurveCommand.LineTo(swap p)
                | CurveCommand.CubicTo(a, b, p) -> CurveCommand.CubicTo(swap a, swap b, swap p)
                | CurveCommand.QuadraticTo(a, p) -> CurveCommand.QuadraticTo(swap a, swap p)
                | CurveCommand.Close -> CurveCommand.Close),
            s
        )
    | Shape.Circle(cx, cy, r, s) -> Shape.Circle(cy, cx, r, s)
    | Shape.Ellipse(cx, cy, rx, ry, s) -> Shape.Ellipse(cy, cx, ry, rx, s)
    | Shape.Label(x, y, t, s) -> Shape.Label(y, x, t, s)

/// Phase 2843 (D86) — a panel's shape moved to its cell, and its mark identity
/// given the panel's facet key after the first part (`series|facet|category`).
let rec private placeInPanel (facet: string) (dx: float) (dy: float) (shape: Shape) : Shape =
    let pt (p: DrawPoint) : DrawPoint =
        { X = r2 (p.X + dx); Y = r2 (p.Y + dy) }

    let st (s: DrawStyle) : DrawStyle =
        match s.MarkId with
        | Some id when id.Contains "|" ->
            let cut = id.IndexOf "|"

            { s with
                MarkId = Some(id.Substring(0, cut) + "|" + facet + id.Substring cut) }
        | _ -> s

    match shape with
    | Shape.Group(children, s) -> Shape.Group(List.map (placeInPanel facet dx dy) children, st s)
    | Shape.Rectangle(x, y, w, h, c, s) -> Shape.Rectangle(r2 (x + dx), r2 (y + dy), w, h, c, st s)
    | Shape.Line(x1, y1, x2, y2, s) -> Shape.Line(r2 (x1 + dx), r2 (y1 + dy), r2 (x2 + dx), r2 (y2 + dy), st s)
    | Shape.Polyline(ps, s) -> Shape.Polyline(List.map pt ps, st s)
    | Shape.Polygon(ps, s) -> Shape.Polygon(List.map pt ps, st s)
    | Shape.Curve(cs, s) ->
        Shape.Curve(
            cs
            |> List.map (fun c ->
                match c with
                | CurveCommand.MoveTo p -> CurveCommand.MoveTo(pt p)
                | CurveCommand.LineTo p -> CurveCommand.LineTo(pt p)
                | CurveCommand.CubicTo(a, b, p) -> CurveCommand.CubicTo(pt a, pt b, pt p)
                | CurveCommand.QuadraticTo(a, p) -> CurveCommand.QuadraticTo(pt a, pt p)
                | CurveCommand.Close -> CurveCommand.Close),
            st s
        )
    | Shape.Circle(cx, cy, r, s) -> Shape.Circle(r2 (cx + dx), r2 (cy + dy), r, st s)
    | Shape.Ellipse(cx, cy, rx, ry, s) -> Shape.Ellipse(r2 (cx + dx), r2 (cy + dy), rx, ry, st s)
    | Shape.Label(x, y, t, s) -> Shape.Label(r2 (x + dx), r2 (y + dy), t, st s)

/// The horizontal frame as laid out: its text sizes and titles, its legend, where values
/// and categories stand, and its chrome.
[<RequireQualifiedAccess>]
type private HorizontalFrame =
    { Frame: Frame
      Legend: LegendLayout
      Plot: PlotArea
      Chrome: AxisChrome }

/// Phase 2843 (D86) — the frame of a horizontal chart, from the stages it shares with the
/// vertical one: the categories down the left and the value axis along the bottom.
let private horizontalFrame<'Msg>
    (style: ChartStyle)
    (spec: ChartSpec<'Msg>)
    (data: SeriesData)
    (valueAxis: ValueAxis)
    (frame: Frame)
    : HorizontalFrame =
    let n = data.N
    let tickSize = frame.TickSize
    let lineHeight = frame.LineHeight
    let niceLo = valueAxis.NiceLo
    let niceHi = valueAxis.NiceHi

    // The LEFT margin holds the category labels and the category axis's title,
    // on the rule the vertical frame applies to its value tick labels.
    let leftCeiling = style.MarginLeftMaxShare * style.Width

    let categoryTitleBand =
        match frame.XTitle with
        | Some _ -> lineHeight + style.AxisLabelPadding
        | None -> 0.0

    let labelBudget =
        max 0.0 (leftCeiling - style.TickLabelGap - style.AxisLabelPadding - categoryTitleBand)

    let categoryTexts =
        data.Categories |> Array.map (TextMetrics.truncateToWidth tickSize labelBudget)

    let requiredLeft =
        style.TickLabelGap
        + frame.WidestOf categoryTexts
        + style.AxisLabelPadding
        + categoryTitleBand

    let plotX0 = r2 (max style.MarginLeft (min leftCeiling requiredLeft))
    let frame = { frame with PlotX0 = plotX0 }
    let legendLayout = legendLayout style spec data frame false
    let plotX1 = style.Width - style.MarginRight - legendLayout.LegendColumnW
    let plotW = plotX1 - plotX0

    // The BOTTOM margin holds the value tick labels and the value axis's title,
    // which never tilt.
    let requiredBottom =
        style.CategoryLabelOffsetY
        + (match valueAxis.Dated with
           | Some(_, Some _) -> lineHeight
           | _ -> 0.0)
        + style.AxisLabelPadding
        + lineHeight
        + style.AxisTitleBottomOffset

    let marginBottom =
        r2 (
            legendLayout.LegendBandH
            + max style.MarginBottom (min (style.MarginBottomMaxShare * style.Height) requiredBottom)
        )

    let plotY0 = r2 (frame.MarginTop + legendLayout.LegendTopRowsH)
    let plotY1 = style.Height - marginBottom
    let plotH = plotY1 - plotY0
    let bandH = if n > 0 then plotH / float n else plotH
    let centreY (i: int) : float = r2 (plotY0 + bandH * (float i + 0.5))
    let boundaryY (i: int) : float = r2 (plotY0 + bandH * float i)

    let valueXRaw (v: float) : float =
        let from = valueAxis.Place niceLo
        plotX0 + (valueAxis.Place v - from) / (valueAxis.Place niceHi - from) * plotW

    let valueX (v: float) : float = r2 (valueXRaw v)

    // The real plot: the category axis down the left (`CentreX`, `BandW` and
    // `BoundaryX` run along y) and the value scale across (`YScale`, and
    // `XScale` for the reference lines, which are drawn as x lines).
    let plot: PlotArea =
        { PlotX1 = plotX1
          PlotW = plotW
          BandW = bandH
          FirstBand = 0
          CentreX = centreY
          BoundaryX = boundaryY
          TiltDegrees = 0.0
          XLabelTexts = categoryTexts
          XLabelsAuthored = data.Categories
          XDays = []
          PlotY0 = plotY0
          PlotY1 = plotY1
          PlotH = plotH
          YScale = valueX
          Y2Scale = valueX
          XScaleRaw = valueXRaw
          XScale = valueX }

    let axisStyle = styleStrokeInk style style.AxisOpacity style.AxisStrokeWidth
    let gridStyle = styleStrokeInk style style.GridOpacity style.GridStrokeWidth

    let labelStyle (anchor: TextAnchor) : DrawStyle =
        textStyle style (Some style.LabelOpacity) anchor tickSize Emphasis.Normal

    let ticks = valueAxis.Ticks

    let tickMarks =
        if style.TickMarkLength <= 0.0 then
            []
        else
            (ticks
             |> List.map (fun t ->
                 let x = valueX t
                 Shape.Line(x, r2 plotY1, x, r2 (plotY1 + style.TickMarkLength), axisStyle)))
            @ (if n = 0 then
                   []
               else
                   [ for i in 0..n ->
                         let y = boundaryY i
                         Shape.Line(r2 (plotX0 - style.TickMarkLength), y, r2 plotX0, y, axisStyle) ])

    let axisTitleStyle (anchor: TextAnchor) : DrawStyle =
        textStyle style None anchor tickSize Emphasis.Normal

    let chrome: AxisChrome =
        { Axes =
            [ Shape.Line(r2 plotX0, r2 plotY0, r2 plotX0, r2 plotY1, axisStyle)
              Shape.Line(r2 plotX0, r2 plotY1, r2 plotX1, r2 plotY1, axisStyle) ]
          Gridlines =
            ticks
            |> List.map (fun t ->
                let x = valueX t
                Shape.Line(x, r2 plotY0, x, r2 plotY1, gridStyle))
          XGridlines = []
          ZeroLine =
            if niceLo < 0.0 && niceHi > 0.0 && valueAxis.SharedZero then
                let x = valueX 0.0
                [ Shape.Line(x, r2 plotY0, x, r2 plotY1, axisStyle) ]
            else
                []
          TickMarks = tickMarks
          YTickLabels =
            let label (dy: float) (x: float, text: string) =
                Shape.Label(
                    x,
                    r2 (plotY1 + style.CategoryLabelOffsetY + dy),
                    TextSource.Literal text,
                    labelStyle TextAnchor.Middle
                )

            match valueAxis.Dated with
            | None -> ticks |> List.map (fun t -> label 0.0 (valueX t, valueAxis.YTickText t))
            | Some(text, dayText) ->
                let texts, days = spacedTicks style tickSize valueXRaw ticks text dayText

                (List.zip (List.map valueX ticks) (List.ofArray texts)
                 |> List.filter (fun (_, text) -> text <> "")
                 |> List.map (label 0.0))
                @ List.map (label lineHeight) days
          XLabels =
            categoryTexts
            |> Array.mapi (fun i c ->
                Shape.Label(
                    r2 (plotX0 - style.TickLabelGap),
                    r2 (centreY i + style.TickLabelBaselineDy),
                    TextSource.Literal c,
                    labelStyle TextAnchor.End
                ))
            |> Array.toList
          AxisTitles =
            [ match frame.YTitle with
              | Some t ->
                  yield
                      Shape.Label(
                          r2 ((plotX0 + plotX1) / 2.0),
                          r2 (style.Height - legendLayout.LegendBandH - style.AxisTitleBottomOffset),
                          boundTextWith tickSize plotW frame.YTitleSuffix t,
                          axisTitleStyle TextAnchor.Middle
                      )
              | None -> ()
              match frame.XTitle with
              | Some t ->
                  yield
                      Shape.Label(
                          r2 style.YAxisTitleOffsetX,
                          r2 ((plotY0 + plotY1) / 2.0),
                          boundText tickSize plotH t,
                          { axisTitleStyle TextAnchor.Middle with
                              Rotation = Some(r2 -style.YAxisTitleDegrees) }
                      )
              | None -> ()
              if valueAxis.YDisplayUnit.Label <> "" && Option.isNone spec.Subtitle then
                  yield
                      Shape.Label(
                          r2 style.AxisTitleLeftX,
                          r2 (plotY0 - style.AxisTitleTopOffset),
                          TextSource.Literal valueAxis.YDisplayUnit.Label,
                          axisTitleStyle TextAnchor.Start
                      ) ] }

    { Frame = frame
      Legend = legendLayout
      Plot = plot
      Chrome = chrome }

/// Phase 2843 (D86) — a horizontal Bar from the stages it shares with the
/// vertical one (the data, the value axis, the frame's text sizes and titles).
let private lowerHorizontalBar<'Msg>
    (style: ChartStyle)
    (spec: ChartSpec<'Msg>)
    (data: SeriesData)
    (valueAxis: ValueAxis)
    (categoryAxis: CategoryAxis)
    (frame: Frame)
    (layoutClauses: string list)
    : Lowered =
    let n = data.N
    let laid = horizontalFrame style spec data valueAxis frame
    let frame = laid.Frame
    let legendLayout = laid.Legend
    let plot = laid.Plot
    let axisChrome = laid.Chrome
    let plotX0 = frame.PlotX0
    let plotX1 = plot.PlotX1
    let plotY1 = plot.PlotY1
    let valueX = plot.XScale

    // The marks, in the transposed plot: the stage lays its slots out from
    // `PlotX0`, which here is the plot's top edge.
    let marks =
        seriesMarks style spec data valueAxis categoryAxis { frame with PlotX0 = plot.PlotY0 } plot
        |> shownMarks data

    // A reference line addresses the value axis, which runs across: it is drawn
    // and labelled as an x reference line is, keeping its own mark identity.
    let annotatedData =
        { data with
            ReferenceLines = [||]
            ReferenceLinesX = data.ReferenceLines
            ValueBands = [||] }

    let annotatedAxis =
        { categoryAxis with
            EventMarkers = [||]
            XBands = [||] }

    let annotations = annotationMarks style annotatedData annotatedAxis frame plot

    let referenceLineShapes =
        annotations.ReferenceLineShapes
        |> List.map (fun shape ->
            match shape with
            | Shape.Line(x1, y1, x2, y2, s) ->
                Shape.Line(
                    x1,
                    y1,
                    x2,
                    y2,
                    { s with
                        MarkId =
                            s.MarkId
                            |> Option.map (fun id -> id.Replace("annotation|referencex|", "annotation|reference|")) }
                )
            | other -> other)

    // The values sit beyond each bar's end, inside the bar's own thickness, on
    // the vertical arm's rules turned: a grouped bar is labelled with its value,
    // a stack with its total. Beyond a positive end the room runs to whatever
    // the frame draws right of the plot — the legend column, else the canvas
    // edge — as the room above a vertical cap runs to the top band (D82 rule 1);
    // beyond a negative end it runs to the plot's left edge.
    let dataLabelShapes: Shape list =
        match spec.DataLabels with
        | Some ChartDataLabels.Ends ->
            let size = style.DataLabelFontSize
            let line = TextMetrics.lineHeight size style.TextLineHeightFactor
            let pad = style.DataLabelPadding

            let label (v: float) (cy: float) (thickness: float) : Shape list =
                let text = valueAxis.YTickText v
                let w = TextMetrics.width size text
                let ex = valueX v

                let anchor, x, room =
                    if v < 0.0 then
                        TextAnchor.End, r2 (ex - style.DataLabelOffsetY), ex - style.DataLabelOffsetY - plotX0 - pad
                    else
                        TextAnchor.Start,
                        r2 (ex + style.DataLabelOffsetY),
                        style.Width - legendLayout.LegendColumnW - ex - style.DataLabelOffsetY - pad

                let baseline = r2 (cy + style.TickLabelBaselineDy)
                let x0 = if v < 0.0 then x - w else x

                let meets =
                    annotations.AnnotationLabelBoxes
                    |> List.exists (fun b ->
                        x0 - pad < b.X1
                        && b.X0 < x0 + w + pad
                        && baseline - line - pad < b.Y1
                        && b.Y0 < baseline + pad)

                if
                    TextMetrics.fitsBox size style.TextLineHeightFactor (max 0.0 room) (thickness - 2.0 * pad) text
                    && not meets
                then
                    [ Shape.Label(
                          x,
                          baseline,
                          TextSource.Literal text,
                          textStyle style (Some style.LabelOpacity) anchor size Emphasis.Normal
                      ) ]
                else
                    []

            barCaps data marks
            |> List.collect (fun (_, cy, cap) -> label cap cy marks.SlotPitch)
        | _ -> []

    let titles = legendAndTitles style spec frame legendLayout plot axisChrome

    let handles =
        // A horizontal bar's x axis is its categories, which no handle moves along.
        let along = valueScaleAt valueAxis (plotX0, plotX1)
        drawingHandles data true along (along false) (pointAcross data marks plotY1) spec

    let shapes =
        axisChrome.Gridlines
        @ axisChrome.ZeroLine
        @ axisChrome.Axes
        @ axisChrome.TickMarks
        @ axisChrome.YTickLabels
        @ axisChrome.XLabels
        @ axisChrome.AxisTitles
        @ (marks.SeriesShapes |> List.map transpose)
        @ dataLabelShapes
        @ referenceLineShapes
        @ titles.Legend
        @ titles.TitleShapes
        @ titles.SubtitleShapes
        @ annotations.AnnotationLabelShapes

    { Drawing =
        { onCanvas style spec.Title (accessibleSummaryOf spec data valueAxis categoryAxis frame layoutClauses) shapes with
            Handles = handles }
      Measure =
        fun () ->
            { sharedMeasures
                  style
                  spec
                  annotatedData
                  annotatedAxis
                  legendLayout
                  plot
                  dataLabelShapes
                  annotations.AnnotationLabelShapes with
                XLabelDegrees = if n = 0 then None else Some 0.0
                XLabelStride = min 1 n
                TruncatedCategoryLabels = truncatedCount data.Categories plot.XLabelTexts }
      Readout = fun () -> Some(legendReadout spec style data valueAxis titles.LegendBoxes) }

/// One chart's lowering from its rows read once (Phase 3059): `spec` with its
/// layout neutralised (`layoutSpec`), the rows in drawing order and the series
/// read off them. Under the facet grid's shared scales when it is a panel.
let private lowerSortedWith<'Msg>
    (window: ChartWindow option)
    (shared: SharedScales option)
    (layoutClauses: string list)
    (style: ChartStyle)
    (spec: ChartSpec<'Msg>)
    (rows: Row list)
    (data: SeriesData)
    : Lowered =
    let data =
        match shared with
        | Some s ->
            { data with
                DataMin = s.DataMin
                DataMax = s.DataMax }
        | None -> data

    let valueAxis = valueAxis style spec data
    let categoryAxis = categoryAxis window style spec rows data

    let categoryAxis =
        match shared with
        | Some s when categoryAxis.IsContinuousX ->
            { categoryAxis with
                XNiceLo = s.Axis.XNiceLo
                XNiceHi = s.Axis.XNiceHi
                XTicks = s.Axis.XTicks
                XTickText = s.Axis.XTickText
                XClock = s.Axis.XClock
                BarRows = s.Axis.BarRows }
        | _ -> categoryAxis

    let frame = frame style spec data valueAxis categoryAxis

    if horizontalApplies spec then
        lowerHorizontalBar style spec data valueAxis categoryAxis frame layoutClauses
    else
        lowerVertical style spec rows data valueAxis categoryAxis frame layoutClauses

/// The rows a chart lowers from, read once (Phase 3059): its layout neutralised
/// (`layoutSpec`), then — Phase 2654 (D39) — a declared order applied BEFORE
/// layout, so every stage reads the rows in it and nothing else needs to know,
/// then the series read off them.
///
/// Phase 3129 (D94) — a handle's own line is an annotation from here on, at the value `held`.
let private readRows<'Msg>
    (held: (int * float) list)
    (muted: int list)
    (spec: ChartSpec<'Msg>)
    (rows: Row list)
    : ChartSpec<'Msg> * Row list * SeriesData =
    let spec = layoutSpec spec |> withHandleLines held
    let drawn = sortedRows spec rows
    let named = placesNamed spec rows drawn
    spec, drawn, seriesData muted named spec drawn

/// One chart's lowering from its rows, under the facet grid's shared scales when
/// it is a panel.
let private lowerRowsWith<'Msg>
    (muted: int list)
    (shared: SharedScales option)
    (layoutClauses: string list)
    (style: ChartStyle)
    (spec: ChartSpec<'Msg>)
    (rows: Row list)
    : Lowered =
    let spec, rows, data = readRows [] muted spec rows
    lowerSortedWith None shared layoutClauses style spec rows data

/// Phase 2843 (D86) — the facet grid, over the rows read once (`readRows`).
let private lowerFaceted<'Msg>
    (style: ChartStyle)
    (spec: ChartSpec<'Msg>)
    (field: string)
    (rows: Row list)
    (data: SeriesData)
    : Lowered =
    let keys = facetKeysOf field rows
    let count = List.length keys
    let layoutClauses = layoutClausesOf spec (Some count)

    let muted =
        [ for j in 0 .. data.M - 1 do
              if data.Muted.[j] then
                  yield j ]

    if count = 0 then
        lowerSortedWith None None layoutClauses style spec rows data
    else
        // The whole chart's stages: the shared scales, the legend and the titles.
        let valueAxis = valueAxis style spec data
        let categoryAxis = categoryAxis None style spec rows data
        let frame = frame style spec data valueAxis categoryAxis
        let legendLayout = legendLayout style spec data frame false
        let plot = plotArea style spec data valueAxis categoryAxis frame legendLayout

        let titles =
            legendAndTitles
                style
                spec
                frame
                legendLayout
                plot
                (axisChrome style spec data valueAxis categoryAxis frame legendLayout plot)

        let panelCount (key: string) : int =
            rows |> List.filter (fun r -> facetKeyOf field r = key) |> List.length

        let shared =
            { DataMin = data.DataMin
              DataMax = data.DataMax
              Axis =
                // One scale for every panel, so its ends leave room for the widest slot.
                if categoryAxis.BarRows > 0 then
                    { categoryAxis with
                        BarRows = keys |> List.map panelCount |> List.min }
                else
                    categoryAxis }

        // The grid: the smallest square number of columns that holds the panels,
        // under the title band (when a title, a subtitle or a top legend is
        // drawn) and beside the legend.
        let columns = Seq.initInfinite id |> Seq.find (fun c -> c * c >= count)
        let gridRows = (count + columns - 1) / columns

        let headed =
            Option.isSome spec.Title
            || Option.isSome spec.Subtitle
            || legendLayout.LegendPos = ChartLegendPosition.Top

        let gridY0 =
            if headed then
                r2 (
                    frame.SubtitleBand
                    + legendLayout.LegendTopRowsH
                    + style.LegendLabelBaselineY
                    + style.AxisLabelPadding
                )
            else
                0.0

        let cellW = r2 ((style.Width - legendLayout.LegendColumnW) / float columns)

        let cellH = r2 ((style.Height - legendLayout.LegendBandH - gridY0) / float gridRows)

        // A panel is a chart on its cell's canvas, titled with its facet value in
        // the tick size above its plot, with no legend and no subtitle of its own.
        let panelTitleBaseline = r2 (style.TickFontSize + style.AxisLabelPadding)

        let panelStyle =
            { style with
                Width = cellW
                Height = cellH
                MarginTop = r2 (panelTitleBaseline + style.TickLabelGap)
                TitleBaselineY = panelTitleBaseline
                TitleMaxLines = 1
                TitleFontSize = style.TickFontSize
                TitleAlignment = ChartTitleAlignment.Centre }

        // On a category axis each panel holds every category of the chart in its
        // order: its own first row for the category, or a row holding the
        // category alone, which draws the gap a missing value draws.
        let categoryRows =
            if categoryAxis.IsContinuousX then
                None
            else
                rows
                |> List.map (fun r -> BindingResolver.projectRowFieldString r spec.XField, r)
                |> List.distinctBy fst
                |> Some

        let panelRows (key: string) : Row list =
            let own = rows |> List.filter (fun r -> facetKeyOf field r = key)

            match categoryRows with
            | None -> own
            | Some order ->
                order
                |> List.map (fun (x, first) ->
                    own
                    |> List.tryFind (fun r -> BindingResolver.projectRowFieldString r spec.XField = x)
                    |> Option.defaultWith (fun () ->
                        match Map.tryFind spec.XField first with
                        | Some cell -> Map.ofList [ spec.XField, cell ]
                        | None -> Map.empty))

        let panels =
            keys
            |> List.mapi (fun i key ->
                let panel =
                    lowerRowsWith
                        muted
                        (Some shared)
                        []
                        panelStyle
                        { spec with
                            Title = Some(TextSource.Literal key)
                            Subtitle = None
                            LegendPosition = Some ChartLegendPosition.None
                            SortBy = None
                            FacetField = None
                            Handles = [] }
                        (panelRows key)

                let dx = r2 (float (i % columns) * cellW)
                let dy = r2 (gridY0 + float (i / columns) * cellH)
                panel.Drawing.Shapes |> List.map (placeInPanel key dx dy), panel.Measure)

        { Drawing =
            List.collect fst panels
            @ titles.Legend
            @ titles.TitleShapes
            @ titles.SubtitleShapes
            |> onCanvas style spec.Title (accessibleSummaryOf spec data valueAxis categoryAxis frame layoutClauses)
          Measure =
            fun () ->
                facetedMeasures
                    (sharedMeasures style spec data categoryAxis legendLayout plot [] [])
                    (panels |> List.map (fun (_, measure) -> measure ()))
          Readout = fun () -> Some(legendReadout spec style data valueAxis titles.LegendBoxes) }

// ═══ Boxes, spans, tiles and flows (Phase 3130, D95) ════════════════════════
//
//  Four kinds whose marks are not a value a category: `BoxPlot`, `RangeBar`, `Treemap`
//  and `Sankey`. `ChartMarks` reads the rows and says what is wrong with them,
//  `ChartGeometry` places tiles, nodes and ribbons, and this section draws them.
//
//  A box plot and a range bar are drawn in the frame a `Bar` has, either way up, over one
//  band a group (`laneFrame`), so their margins, labels, ticks and titles are its own. A
//  treemap and a flow diagram have no axis and take the whole width (`plainFrame`).
//
//  Each arm answers with the marks a client steps through (`ChartReadout.Marks`) in the
//  order they are read, from the very numbers and words they were drawn with.
//
//  D95 states every constant below, and `chart-lowering/marks/` pins them for every host.

/// What each arm hands its caller.
let private laid
    (style: ChartStyle)
    (spec: ChartSpec<'Msg>)
    (clauses: string list)
    (shapes: Shape list)
    (measure: unit -> LayoutMeasures)
    (marks: unit -> ChartReadoutMark array)
    : Lowered =
    { Drawing =
        shapes
        |> onCanvas
            style
            spec.Title
            (Some(clampText summaryMaxChars (String.concat summaryClauseSeparator clauses + ".")))
      Measure = measure
      Readout = fun () -> Some(markReadout (marks ())) }

/// A name as a summary says it.
let private said (name: string) : string = clampText summaryMaxNameChars name

/// "1 box", "2 boxes".
let private counted (count: int) (one: string) (many: string) : string =
    sprintf "%d %s" count (if count = 1 then one else many)

// ── The frame a box plot and a range bar are drawn in ───────────────────────

/// How far the ends of an axis of dates stand beyond its first and last date, as a share
/// of the time between them: room for a milestone's mark at either.
[<Literal>]
let private DatedAxisRoom = 0.025

/// The least length of a span along its axis, in drawing units.
[<Literal>]
let private SpanLeast = 2.0

/// How strongly a span is filled, so that two that overlap show that they do.
[<Literal>]
let private SpanOpacity = 0.8

/// A milestone's mark: a square on its corner, this far across.
[<Literal>]
let private MilestoneSize = 12.0

/// How strongly a box is filled: its outline, its median and its whiskers are the ink's.
[<Literal>]
let private BoxOpacity = 0.35

/// An outlier's radius.
[<Literal>]
let private OutlierRadius = 3.0

/// The most groups whose medians a summary names one by one.
[<Literal>]
let private MediansNamed = 4

/// A value axis of dates or instants (D95): the calendar's ticks over the time the rows
/// hold, and a little room beyond each end that no tick stands in.
let private datedAxis (style: ChartStyle) (instants: bool) (places: float list) : ValueAxis =
    let places = List.toArray places

    let lo, hi =
        if instants then
            Instants.domain places
        else
            let lo, hi = Temporal.domain (Array.map int places)
            float lo, float hi

    /// The step an x axis of time would take, or the next finer that ticks twice: one date
    /// alone tells nobody how long anything is.
    let rec stepped (maxTicks: int) =
        let step =
            if instants then
                Instants.chooseStep maxTicks lo hi
            else
                Instants.Step.Calendar(Temporal.chooseStep maxTicks (int lo) (int hi))

        let ticks, text =
            match step with
            | Instants.Step.Calendar days when not instants ->
                Temporal.ticks days (int lo) (int hi) |> List.map float, (fun v -> Temporal.label days (int v))
            | step -> Instants.ticks step lo hi, Instants.label step

        if ticks.Length < 2 then
            stepped (maxTicks + 1)
        else
            step, ticks, text

    let step, ticks, text = stepped (int style.TargetTickCount + 1)

    let room = (hi - lo) * DatedAxisRoom

    { axisOver style None false None (lo - room, hi + room, 1.0, ticks) with
        YDisplayUnit = noDisplayUnit
        YTickText = text
        TipValueText =
            (if instants then
                 Instants.exactText
             else
                 int >> Temporal.dayText)
        SharedZero = false
        Dated =
            match step with
            | Instants.Step.Clock stepMs -> Some(Instants.timeText stepMs, Some Instants.dayText)
            | _ -> Some(text, None) }

/// One band a name in the frame of a `Bar`, upright or across.
type private LaneFrame =
    {
        ValueAxis: ValueAxis
        Plot: PlotArea
        /// How thick a mark is across its band.
        Thickness: float
        Horizontal: bool
        /// Everything but the marks, on either side of them.
        Beneath: Shape list
        Above: Shape list
        Measure: unit -> LayoutMeasures
    }

let private laneFrame<'Msg>
    (style: ChartStyle)
    (spec: ChartSpec<'Msg>)
    (names: string array)
    (values: float list)
    : LaneFrame =
    let dated = ChartMarks.onTime spec
    let instants = spec.YScale = Some ChartYScale.Instant
    let horizontal = spec.Orientation = Orientation.Horizontal

    // A `Bar` over the names with one series that has no column, and so no title of its
    // own and nothing to draw: the stages lay its axes out and draw no mark. What a `Bar`
    // reads and these kinds do not is taken away, for the validator may not have seen it.
    let bar =
        { spec with
            Kind = ChartKind.Bar
            YFields = [ "" ]
            XScale = None
            Stacked = false
            Annotations = None
            YTitle =
                (if instants && spec.YTitle.IsNone then
                     Some(TextSource.Literal "UTC")
                 else
                     spec.YTitle)
            SortBy = None
            WithheldField = None
            FactField = None
            DataLabels = None }

    let rows =
        names
        |> Array.toList
        |> List.map (fun name -> Map [ spec.XField, (name :> obj) ])

    let data =
        let read = seriesData [] [||] bar rows

        if values.IsEmpty then
            read
        else
            { read with
                DataMin = List.min values
                DataMax = List.max values }

    let valueAxis =
        if dated then
            datedAxis style instants values
        else
            valueAxis style bar data

    let categoryAxis = categoryAxis None style bar rows data

    let frame =
        let frame = frame style bar data valueAxis categoryAxis

        if instants && spec.YTitle.IsSome then
            { frame with YTitleSuffix = " (UTC)" }
        else
            frame

    let frame, legendLayout, plot, chrome =
        if horizontal then
            let laid = horizontalFrame style bar data valueAxis frame
            laid.Frame, laid.Legend, laid.Plot, laid.Chrome
        else
            let legendLayout = legendLayout style bar data frame false
            let plot = plotArea style bar data valueAxis categoryAxis frame legendLayout
            frame, legendLayout, plot, axisChrome style bar data valueAxis categoryAxis frame legendLayout plot

    // Names down the side stand clear of one another: every one, or every second, third...
    let stride =
        if horizontal then
            max 1 (int (ceil (frame.LineHeight / plot.BandW)))
        else
            1

    let named =
        chrome.XLabels
        |> List.indexed
        |> List.filter (fun (i, _) -> i % stride = 0)
        |> List.map snd

    let titles = legendAndTitles style bar frame legendLayout plot chrome

    { ValueAxis = valueAxis
      Plot = plot
      Thickness = r2 (min style.BarMaxThickness (plot.BandW * style.BarGroupWidthFraction * style.BarWidthFraction))
      Horizontal = horizontal
      Beneath =
        chrome.Gridlines
        @ chrome.XGridlines
        @ chrome.ZeroLine
        @ chrome.Axes
        @ chrome.TickMarks
        @ chrome.YTickLabels
        @ named
        @ chrome.AxisTitles
      Above = titles.TitleShapes @ titles.SubtitleShapes
      Measure =
        fun () ->
            if horizontal then
                { sharedMeasures style bar data categoryAxis legendLayout plot [] [] with
                    XLabelDegrees = if names.Length = 0 then None else Some 0.0
                    XLabelStride = min stride names.Length
                    TruncatedCategoryLabels = truncatedCount names plot.XLabelTexts }
            else
                verticalMeasures style bar data valueAxis categoryAxis frame legendLayout plot [] [] [] 0 }

/// A lane chart's marks as a client reads them, and as they are painted: laid out upright,
/// and turned for a horizontal chart.
let private laneMark
    (frame: LaneFrame)
    (id: string)
    (title: string)
    (lines: (string * string) list)
    (state: ChartReadoutState)
    (centre: float)
    (thickness: float)
    (a: float)
    (b: float)
    : ChartReadoutMark =
    let x0, x1 = r2 (centre - thickness / 2.0), r2 (centre + thickness / 2.0)
    // One of no length is still somewhere a reader can stand.
    let middle, reach = (a + b) / 2.0, max (SpanLeast / 2.0) (abs (a - b) / 2.0)
    let y0, y1 = r2 (middle - reach), r2 (middle + reach)

    { MarkId = id
      Title = title
      Lines = List.toArray lines
      State = state
      X0 = if frame.Horizontal then y0 else x0
      Y0 = if frame.Horizontal then x0 else y0
      X1 = if frame.Horizontal then y1 else x1
      Y1 = if frame.Horizontal then x1 else y1
      Ribbon = None
      Rings = [||] }

let private paintedOver (frame: LaneFrame) (marks: Shape list) : Shape list =
    frame.Beneath
    @ (if frame.Horizontal then List.map transpose marks else marks)
    @ frame.Above

/// A lane something is withheld in (D38): the placeholder's outline over the whole axis,
/// which is the same whatever is behind it.
let private withheldLane (style: ChartStyle) (frame: LaneFrame) (id: string) (name: string) (centre: float) =
    let from, till = frame.ValueAxis.NiceLo, frame.ValueAxis.NiceHi
    let a, b = frame.Plot.YScale from, frame.Plot.YScale till
    let half = frame.Thickness / 2.0

    Shape.Rectangle(
        r2 (centre - half),
        min a b,
        frame.Thickness,
        r2 (abs (a - b)),
        None,
        { (withheldStyle style |> withTip (name + tipSeparator + withheldWord)) with
            MarkId = Some id }
    ),
    laneMark frame id name [ "", withheldWord ] ChartReadoutState.Withheld centre frame.Thickness a b

let private lowerBoxes<'Msg>
    (style: ChartStyle)
    (spec: ChartSpec<'Msg>)
    (rows: Row list)
    (read: ChartMarks.Lanes<ChartMarks.Group>)
    : Lowered =
    let groups = List.toArray read.Lanes
    let rowArray = List.toArray rows
    let fields = List.toArray spec.YFields
    let median = fields.[2]
    let outlierField = Option.defaultValue "" spec.OutlierField

    let frame =
        laneFrame
            style
            spec
            (groups |> Array.map _.Name)
            [ for g in groups do
                  match g.Box with
                  | Some(five, _) ->
                      yield five.[0]
                      yield five.[4]
                  | None -> ()

                  yield! List.map fst g.Outliers ]

    let words = frame.ValueAxis.TipValueText
    let along = frame.Plot.YScale
    let half = frame.Thickness / 2.0
    let colour = colourFor style 0
    let ink = styleStrokeInk style style.AxisOpacity style.AxisStrokeWidth

    let boxOf (g: ChartMarks.Group) (centre: float) (five: float array) (row: int) =
        let id = markOf [ median; g.Name ]

        let level (v: float) (reach: float) paint =
            Shape.Line(r2 (centre - reach), along v, r2 (centre + reach), along v, paint)

        let upper, lower =
            min (along five.[1]) (along five.[3]), max (along five.[1]) (along five.[3])

        let tall = max 1.0 (r2 (lower - upper))

        let outline paint =
            Shape.Rectangle(r2 (centre - half), upper, frame.Thickness, tall, None, paint)

        let tip =
            [ g.Name
              "median " + words five.[2]
              "quartiles " + words five.[1] + intervalDash + words five.[3]
              "range " + words five.[0] + intervalDash + words five.[4] ]
            |> String.concat tipSeparator

        Shape.Group(
            [ Shape.Line(centre, along five.[0], centre, along five.[1], ink)
              Shape.Line(centre, along five.[3], centre, along five.[4], ink)
              level five.[0] (half / 2.0) ink
              level five.[4] (half / 2.0) ink
              outline (styleFillOpacity colour BoxOpacity)
              outline
                  { ink with
                      Fill = Some(Binding.Static(Some "none")) }
              level five.[2] half (styleStroke style.Ink style.SeriesStrokeWidth) ],
            { (emptyStyle |> withTip tip |> withFact (factOf spec.FactField rowArray.[row])) with
                MarkId = Some id }
        ),
        laneMark
            frame
            id
            g.Name
            [ for k in 0..4 -> fields.[k], words five.[k] ]
            ChartReadoutState.Released
            centre
            frame.Thickness
            (along five.[0])
            (along five.[4])

    let outlierOf (g: ChartMarks.Group) (centre: float) (v: float, row: int) =
        let id =
            markOf
                [ outlierField
                  g.Name
                  BindingResolver.projectRowFieldString rowArray.[row] outlierField ]

        let at = along v

        Shape.Circle(
            centre,
            at,
            OutlierRadius,
            { (styleFill colour
               |> withTip (g.Name + tipSeparator + "outlier " + words v)
               |> withFact (
                   if g.Box |> Option.exists (fun (_, boxed) -> boxed = row) then
                       None
                   else
                       factOf spec.FactField rowArray.[row]
               )) with
                MarkId = Some id }
        ),
        laneMark
            frame
            id
            g.Name
            [ outlierField, words v ]
            ChartReadoutState.Released
            centre
            (2.0 * OutlierRadius)
            (at - OutlierRadius)
            (at + OutlierRadius)

    let marks =
        [ for i in 0 .. groups.Length - 1 do
              let g = groups.[i]
              let centre = frame.Plot.CentreX i

              if g.Withheld then
                  yield withheldLane style frame (markOf [ median; g.Name ]) g.Name centre

              match g.Box with
              | Some(five, row) -> yield boxOf g centre five row
              | None -> ()

              yield! g.Outliers |> List.sortBy fst |> List.map (outlierOf g centre) ]

    let medians =
        [ for g in groups do
              match g.Box with
              | Some(five, _) -> yield g.Name, five.[2]
              | None -> () ]

    let outliers = groups |> Array.sumBy (fun g -> g.Outliers.Length)

    let clauses =
        [ yield sprintf "%s by %s" (summaryKindWords spec.Kind false [||]) (said spec.XField)
          yield counted groups.Length "group" "groups"
          yield! scaleClauses "Value axis" spec.YScale
          match medians with
          | [] -> yield (if outliers = 0 then "No values" else "No boxes")
          | _ when medians.Length <= MediansNamed ->
              yield
                  "Medians "
                  + String.concat ", " (medians |> List.map (fun (name, v) -> said name + " " + words v))
          | _ ->
              let low, high = List.minBy snd medians, List.maxBy snd medians

              yield
                  sprintf
                      "Medians from %s (%s) to %s (%s)"
                      (words (snd low))
                      (said (fst low))
                      (words (snd high))
                      (said (fst high))
          if outliers > 0 then
              yield counted outliers "outlier" "outliers"
          if read.Incomplete > 0 then
              yield counted read.Incomplete "row without a box" "rows without a box"
          yield! withheldClause (groups |> Array.filter _.Withheld |> Array.length) ]

    laid style spec clauses (paintedOver frame (List.map fst marks)) frame.Measure (fun () ->
        marks |> List.map snd |> List.toArray)

let private lowerSpans<'Msg>
    (style: ChartStyle)
    (spec: ChartSpec<'Msg>)
    (rows: Row list)
    (read: ChartMarks.Lanes<ChartMarks.Lane>)
    : Lowered =
    let lanes = List.toArray read.Lanes
    let rowArray = List.toArray rows
    let fromField, tillField = spec.YFields.[0], spec.YFields.[1]

    let spans =
        [ for lane in lanes do
              yield! lane.Spans |> List.map (fun span -> lane.Name, span) ]

    let frame =
        laneFrame style spec (lanes |> Array.map _.Name) (spans |> List.collect (fun (_, s) -> [ s.From; s.To ]))

    let words = frame.ValueAxis.TipValueText
    let along = frame.Plot.YScale
    let colour = colourFor style 0

    let spanOf (name: string) (centre: float) (span: ChartMarks.Span) =
        let row = rowArray.[span.Row]
        let text = BindingResolver.projectRowFieldString row
        let id = markOf [ fromField; name; text fromField; text tillField ]
        let moment = span.From = span.To
        let a, b = along span.From, along span.To

        let paint (style: DrawStyle) =
            let tip =
                name
                + tipSeparator
                + (if moment then
                       words span.From
                   else
                       words span.From + intervalDash + words span.To)

            { (style |> withTip tip |> withFact (factOf spec.FactField row)) with
                MarkId = Some id }

        if moment then
            let half = min (MilestoneSize / 2.0) (max (SpanLeast / 2.0) (frame.Thickness / 2.0))

            Shape.Polygon(
                [ dp centre (r2 (a - half))
                  dp (r2 (centre + half)) a
                  dp centre (r2 (a + half))
                  dp (r2 (centre - half)) a ],
                paint
                    { styleStrokeInk style 1.0 style.AxisStrokeWidth with
                        Fill = Some(Binding.Static(Some colour)) }
            ),
            laneMark
                frame
                id
                name
                [ fromField, words span.From; tillField, words span.To ]
                ChartReadoutState.Released
                centre
                (2.0 * half)
                (a - half)
                (a + half)
        else
            // Two that meet are a gap apart, which each gives half of.
            let length = max SpanLeast (abs (a - b) - style.StackSegmentGap)
            let start = (a + b) / 2.0 - length / 2.0

            Shape.Rectangle(
                r2 (centre - frame.Thickness / 2.0),
                r2 start,
                frame.Thickness,
                r2 length,
                None,
                paint (styleFillOpacity colour SpanOpacity)
            ),
            laneMark
                frame
                id
                name
                [ fromField, words span.From; tillField, words span.To ]
                ChartReadoutState.Released
                centre
                frame.Thickness
                start
                (start + length)

    let marks =
        [ for i in 0 .. lanes.Length - 1 do
              let lane = lanes.[i]
              let centre = frame.Plot.CentreX i

              if not lane.Withheld.IsEmpty then
                  yield withheldLane style frame (markOf [ fromField; lane.Name ]) lane.Name centre

              yield!
                  lane.Spans
                  |> List.sortWith (fun a b -> compare a.From b.From)
                  |> List.map (spanOf lane.Name centre) ]

    let moments = spans |> List.filter (fun (_, s) -> s.From = s.To) |> List.length

    let clauses =
        [ yield sprintf "%s by %s" (summaryKindWords spec.Kind false [||]) (said spec.XField)
          yield
              counted lanes.Length "group" "groups"
              + (if spans.Length > moments then
                     ", " + counted (spans.Length - moments) "span" "spans"
                 else
                     "")
              + (if moments > 0 then
                     ", " + counted moments "milestone" "milestones"
                 else
                     "")
          if spec.YScale <> Some ChartYScale.FitData then
              yield! scaleClauses "Value axis" spec.YScale
          match spans with
          | [] -> yield "No values"
          | _ ->
              let first, last =
                  List.minBy (fun (_, s: ChartMarks.Span) -> s.From) spans,
                  List.maxBy (fun (_, s: ChartMarks.Span) -> s.To) spans

              yield
                  sprintf
                      "From %s (%s) to %s (%s)"
                      (words (snd first).From)
                      (said (fst first))
                      (words (snd last).To)
                      (said (fst last))
          if read.Incomplete > 0 then
              yield counted read.Incomplete "row without a span" "rows without a span"
          yield! withheldClause (lanes |> Array.sumBy (fun lane -> lane.Withheld.Length)) ]

    laid style spec clauses (paintedOver frame (List.map fst marks)) frame.Measure (fun () ->
        marks |> List.map snd |> List.toArray)

// ── The frame a treemap and a flow diagram are drawn in ─────────────────────

/// The canvas under the title, and a line at its foot for what the picture leaves out.
type private PlainFrame =
    { Box: ChartGeometry.Box
      Titles: Shape list
      Note: Shape list }

let private plainFrame
    (style: ChartStyle)
    (title: TextSource option)
    (subtitle: TextSource option)
    (note: string list)
    : PlainFrame =
    let lineHeight =
        TextMetrics.lineHeight style.TickFontSize style.TextLineHeightFactor

    let x0, x1 = style.MarginRight, style.Width - style.MarginRight
    let foot = style.Height - style.MarginRight

    let top =
        style.MarginTop
        + (match subtitle with
           | Some _ -> TextMetrics.lineHeight style.SubtitleFontSize style.TextLineHeightFactor
           | None -> 0.0)

    let titleShapes, subtitleShapes = titleBlock style title subtitle x0 x1

    { Box =
        { X0 = x0
          Y0 = r2 top
          X1 = x1
          Y1 = r2 (if note.IsEmpty then foot else foot - lineHeight) }
      Titles = titleShapes @ subtitleShapes
      Note =
        if note.IsEmpty then
            []
        else
            [ Shape.Label(
                  r2 x0,
                  r2 (foot + style.TickLabelBaselineDy),
                  boundText style.TickFontSize (x1 - x0) (TextSource.Literal(String.concat ", " note)),
                  textStyle style (Some style.LabelOpacity) TextAnchor.Start style.TickFontSize Emphasis.Normal
              ) ] }

/// The space between a tile's edge and its words.
[<Literal>]
let private TilePadding = 5.0

/// The least of a tile, a node or a ribbon that is drawn, in drawing units: a value too
/// small to see is still there.
[<Literal>]
let private LeastDrawn = 1.0

let private shareWords (share: float) : string =
    exactValueText (Some(Format.Percent(Some 1))) share

/// What a mark's words call a share of, where something is withheld from the total.
let private totalWords (withheld: int) : string =
    if withheld > 0 then "of total shown" else "of total"

/// A treemap's group, or all of it where it has none.
type private TileGroup =
    { Name: string
      Colour: string
      Tiles: ChartMarks.Tile array
      Total: float }

let private lowerTiles<'Msg>
    (style: ChartStyle)
    (spec: ChartSpec<'Msg>)
    (rows: Row list)
    (read: ChartMarks.Tiles)
    : Lowered =
    let valueField = List.head spec.YFields
    let rowArray = List.toArray rows
    let words = exactValueText spec.ValueFormat
    let total = read.Tiles |> List.fold (fun sum tile -> sum + tile.Value) 0.0
    let ofTotal = totalWords read.Withheld
    let grouped = spec.GroupField.IsSome

    let frame =
        plainFrame
            style
            spec.Title
            spec.Subtitle
            [ if read.Tiles.IsEmpty then
                  yield "no values"
              yield! withheldClause read.Withheld ]

    // One tile a group, and in it one a member; a treemap without groups is one group
    // that says nothing of itself.
    let groups =
        read.Tiles
        |> List.groupBy _.Group
        |> List.mapi (fun g (name, tiles) ->
            { TileGroup.Name = name
              Colour = colourFor style g
              Tiles = List.toArray tiles
              Total = tiles |> List.fold (fun sum tile -> sum + tile.Value) 0.0 })
        |> List.toArray

    let size = style.DataLabelFontSize
    let line = TextMetrics.lineHeight size style.TextLineHeightFactor
    let strip = line + 2.0 * style.DataLabelPadding
    let gap = style.HeatmapCellGap

    /// A box drawn in from its neighbours by half the gap, and never away to nothing nor
    /// out of the plot.
    let drawnBox (box: ChartGeometry.Box) : ChartGeometry.Box =
        let inset (edge: float) (a: float) (b: float) =
            let half = min (gap / 2.0) (max 0.0 ((b - a - LeastDrawn) / 2.0))
            let a = min (a + half) (edge - LeastDrawn)
            r2 a, r2 (max (a + LeastDrawn) (b - half))

        let x0, x1 = inset frame.Box.X1 box.X0 box.X1
        let y0, y1 = inset frame.Box.Y1 box.Y0 box.Y1
        { X0 = x0; Y0 = y0; X1 = x1; Y1 = y1 }

    let laidGroups =
        ChartGeometry.tiles frame.Box (groups |> Array.map _.Total)
        |> Array.map2
            (fun (group: TileGroup) box ->
                if not grouped then
                    group, box, None
                else
                    let inner = drawnBox box
                    let room = inner.Width - 2.0 * TilePadding
                    let name = TextMetrics.truncateToWidth size room group.Name

                    // The name takes a strip of the group's own, where that leaves its tiles
                    // the greater part, and is cut to it; else the group goes unnamed.
                    if inner.Height >= 3.0 * strip && (name = group.Name || name.Length > 3) then
                        group,
                        { inner with
                            Y0 = r2 (inner.Y0 + strip) },
                        Some(name, inner)
                    else
                        group, inner, None)
            groups
        |> Array.sortWith (fun (a: TileGroup, _, _) (b: TileGroup, _, _) -> compare b.Total a.Total)

    let headers =
        [ for group, _, header in laidGroups do
              match header with
              | Some(name, inner) ->
                  Shape.Label(
                      r2 (inner.X0 + TilePadding),
                      r2 (inner.Y0 + style.DataLabelPadding + line - TextMetrics.lineHeight size 0.25),
                      TextSource.Literal name,
                      textStyle style None TextAnchor.Start size Emphasis.Loud
                  )
              | None -> () ]

    let wantsValue = spec.DataLabels = Some ChartDataLabels.Ends

    let tiles =
        [ for group, box, _ in laidGroups do
              let placed = ChartGeometry.tiles box (group.Tiles |> Array.map _.Value)

              yield!
                  Array.zip group.Tiles placed
                  |> Array.toList
                  |> List.sortWith (fun (a: ChartMarks.Tile, _) (b: ChartMarks.Tile, _) -> compare b.Value a.Value)
                  |> List.map (fun (tile, box) ->
                      let box = drawnBox box
                      let row = rowArray.[tile.Row]
                      let share = shareWords (tile.Value / total)

                      let id =
                          markOf (valueField :: (if grouped then [ group.Name ] else []) @ [ tile.Label ])

                      let ink = ChartPalette.inkOn group.Colour |> Option.defaultValue style.Ink

                      let label (k: int) (text: string) =
                          Shape.Label(
                              r2 (box.X0 + TilePadding),
                              r2 (box.Y0 + TilePadding + line * float (k + 1) - TextMetrics.lineHeight size 0.25),
                              TextSource.Literal text,
                              { textStyle style None TextAnchor.Start size Emphasis.Normal with
                                  Fill = Some(Binding.Static(Some ink)) }
                          )

                      let fits (lines: int) (text: string) =
                          TextMetrics.width size text <= box.Width - 2.0 * TilePadding
                          && line * float lines <= box.Height - 2.0 * TilePadding

                      let named = fits 1 tile.Label

                      let labels =
                          [ if named then
                                yield label 0 tile.Label

                                if wantsValue && fits 2 (words tile.Value) then
                                    yield label 1 (words tile.Value) ]

                      let tip =
                          [ if grouped then
                                yield group.Name
                            yield tile.Label
                            yield words tile.Value
                            yield share + " " + ofTotal ]
                          |> String.concat tipSeparator

                      {| Shape =
                          Shape.Group(
                              Shape.Rectangle(
                                  box.X0,
                                  box.Y0,
                                  r2 box.Width,
                                  r2 box.Height,
                                  None,
                                  styleFill group.Colour
                              )
                              :: labels,
                              { (emptyStyle |> withTip tip |> withFact (factOf spec.FactField row)) with
                                  MarkId = Some id }
                          )
                         Labels = labels.Length
                         Mark =
                          { MarkId = id
                            Title = tile.Label
                            Lines =
                              [| match spec.GroupField with
                                 | Some field -> yield field, group.Name
                                 | None -> ()

                                 yield valueField, words tile.Value
                                 yield ofTotal, share |]
                            State = ChartReadoutState.Released
                            X0 = box.X0
                            Y0 = box.Y0
                            X1 = box.X1
                            Y1 = box.Y1
                            Ribbon = None
                            Rings = [||] } |}) ]

    let clauses =
        [ yield sprintf "%s of %s by %s" (summaryKindWords spec.Kind false [||]) (said valueField) (said spec.XField)
          yield
              counted read.Tiles.Length "tile" "tiles"
              + (if grouped then
                     " in " + counted groups.Length "group" "groups"
                 else
                     "")
          match tiles with
          | [] -> yield "No values"
          | _ ->
              let largest = read.Tiles |> List.maxBy _.Value
              yield sprintf "%s %s" (if read.Withheld > 0 then "Total shown" else "Total") (words total)

              yield sprintf "Largest %s, %s %s" (said largest.Label) (shareWords (largest.Value / total)) ofTotal
          if read.Empty > 0 then
              yield counted read.Empty "row of no size" "rows of no size"
          yield! withheldClause read.Withheld ]

    let placedHeaders = headers.Length

    laid
        style
        spec
        clauses
        ((tiles |> List.map _.Shape) @ headers @ frame.Note @ frame.Titles)
        (fun () ->
            { unmeasured with
                TruncatedCategoryLabels =
                    laidGroups
                    |> Array.filter (fun (group, _, header) ->
                        header |> Option.exists (fun (name, _) -> name <> group.Name))
                    |> Array.length
                SuppressedDataLabels =
                    tiles.Length * (if wantsValue then 2 else 1) - (tiles |> List.sumBy _.Labels)
                    + (if grouped then groups.Length - placedHeaders else 0)
                PlotUnits = max 0.0 frame.Box.Width * max 0.0 frame.Box.Height })
        (fun () -> tiles |> List.map _.Mark |> List.toArray)

/// How wide a node is.
[<Literal>]
let private FlowNodeWidth = 14.0

/// The gap between two nodes of a column, where there is room for it.
[<Literal>]
let private FlowNodeGap = 12.0

/// How strongly a ribbon is filled, so that one shows through another.
[<Literal>]
let private RibbonOpacity = 0.35

let private lowerFlows<'Msg>
    (style: ChartStyle)
    (spec: ChartSpec<'Msg>)
    (rows: Row list)
    (read: ChartMarks.Flows)
    : Lowered =
    let targetField, valueField = spec.YFields.[0], spec.YFields.[1]
    let rowArray = List.toArray rows
    let words (v: float) = exactValueText spec.ValueFormat v
    let flows = List.toArray read.Flows
    let names = ChartMarks.nodesOf read.Flows
    let placeOf = names |> Array.mapi (fun i name -> name, i) |> Map.ofArray

    let frame =
        plainFrame
            style
            spec.Title
            spec.Subtitle
            [ if flows.Length = 0 then
                  yield "no values"
              yield! withheldFlowsClause read.Withheld.Length ]

    let box = frame.Box

    let links: ChartGeometry.Link array =
        flows
        |> Array.map (fun flow ->
            { From = placeOf.[flow.Source]
              Into = placeOf.[flow.Target]
              Value = flow.Value })

    let layout = ChartGeometry.flow box.Y0 box.Y1 FlowNodeGap names.Length links

    let pitch =
        if layout.Columns > 1 then
            (box.Width - FlowNodeWidth) / float (layout.Columns - 1)
        else
            0.0

    let left (node: int) =
        r2 (box.X0 + pitch * float layout.Nodes.[node].Column)

    let right (node: int) = r2 (left node + FlowNodeWidth)

    let ribbons =
        [ for k in 0 .. flows.Length - 1 do
              let flow = flows.[k]
              let ribbon = layout.Ribbons.[k]
              let x0, x1 = right links.[k].From, left links.[k].Into
              let middle = r2 ((x0 + x1) / 2.0)
              let thick = max LeastDrawn ribbon.Thickness
              let y0, y1 = r2 ribbon.FromY, r2 ribbon.IntoY
              let y2, y3 = r2 (ribbon.FromY + thick), r2 (ribbon.IntoY + thick)
              let id = markOf [ valueField; flow.Source; flow.Target ]
              let title = flow.Source + " to " + flow.Target

              let fact =
                  match flow.Rows with
                  | [ row ] -> factOf spec.FactField rowArray.[row]
                  | _ -> None

              {| Shape =
                  Shape.Curve(
                      [ CurveCommand.MoveTo(dp x0 y0)
                        CurveCommand.CubicTo(dp middle y0, dp middle y1, dp x1 y1)
                        CurveCommand.LineTo(dp x1 y3)
                        CurveCommand.CubicTo(dp middle y3, dp middle y2, dp x0 y2)
                        CurveCommand.Close ],
                      { (styleFillOpacity (colourFor style links.[k].From) RibbonOpacity
                         |> withTip (title + tipSeparator + words flow.Value)
                         |> withFact fact) with
                          MarkId = Some id }
                  )
                 Value = flow.Value
                 Mark =
                  { MarkId = id
                    Title = title
                    Lines = [| valueField, words flow.Value |]
                    State = ChartReadoutState.Released
                    X0 = x0
                    Y0 = min y0 y1
                    X1 = x1
                    Y1 = max y2 y3
                    Ribbon =
                      Some
                          { FromY = y0
                            IntoY = y1
                            Thickness = r2 thick }
                    Rings = [||] } |} ]
        |> List.toArray

    /// A node's two totals in words: one where nothing enters or nothing leaves, or where
    /// they are the same.
    let through (node: ChartGeometry.FlowNode) : (string * string) list =
        let into, out = words node.In, words node.Out

        if node.In <= 0.0 then [ "out", out ]
        elif node.Out <= 0.0 then [ "in", into ]
        elif into = out then [ "through", into ]
        else [ "in", into; "out", out ]

    let nodes =
        [ for i in 0 .. names.Length - 1 do
              let node = layout.Nodes.[i]
              let id = markOf [ spec.XField; names.[i] ]
              let y = r2 node.Y0
              let tall = r2 (max LeastDrawn (node.Y1 - node.Y0))

              let tip =
                  names.[i] :: (through node |> List.map (fun (word, v) -> word + " " + v))
                  |> String.concat tipSeparator

              Shape.Rectangle(
                  left i,
                  y,
                  FlowNodeWidth,
                  tall,
                  None,
                  { (styleFill (colourFor style i) |> withTip tip) with
                      MarkId = Some id }
              ),
              { MarkId = id
                Title = names.[i]
                Lines = List.toArray (through node)
                State = ChartReadoutState.Released
                X0 = left i
                Y0 = y
                X1 = right i
                Y1 = r2 (y + tall)
                Ribbon = None
                Rings = [||] } ]
        |> List.toArray

    // ── The names, each beside its node, on the side the picture has more of: the thicker
    //    first, and one that would meet a node or a name already there is left out ──
    let size = style.DataLabelFontSize
    let line = TextMetrics.lineHeight size style.TextLineHeightFactor
    let wantsValue = spec.DataLabels = Some ChartDataLabels.Ends

    let labels =
        let mutable taken: (float * float * float * float) list = []

        [ for i in
              [ 0 .. names.Length - 1 ]
              |> List.sortWith (fun a b -> compare layout.Nodes.[b].Size layout.Nodes.[a].Size) do
              let node = layout.Nodes.[i]
              let onRight = 2 * node.Column < layout.Columns - 1
              let middle = (node.Y0 + node.Y1) / 2.0

              let attempt (text: string) =
                  let wide = TextMetrics.width size text

                  let x0 =
                      if onRight then
                          right i + TilePadding
                      else
                          left i - TilePadding - wide

                  let y0 = middle - line / 2.0
                  let x1, y1 = x0 + wide, y0 + line

                  let meets (a0: float, b0: float, a1: float, b1: float) =
                      x0 < a1 && a0 < x1 && y0 < b1 && b0 < y1

                  if
                      x0 >= box.X0
                      && x1 <= box.X1
                      && not (List.exists meets taken)
                      && not (
                          nodes
                          |> Array.exists (fun (_, mark) -> meets (mark.X0, mark.Y0, mark.X1, mark.Y1))
                      )
                  then
                      taken <- (x0, y0, x1, y1) :: taken

                      Some(
                          Shape.Label(
                              r2 (if onRight then x0 else x1),
                              r2 (middle + style.TickLabelBaselineDy),
                              TextSource.Literal text,
                              textStyle
                                  style
                                  None
                                  (if onRight then TextAnchor.Start else TextAnchor.End)
                                  size
                                  Emphasis.Normal
                          )
                      )
                  else
                      None

              let whole =
                  if wantsValue then
                      attempt (names.[i] + tipSeparator + words node.Size)
                  else
                      None

              match whole with
              | Some label -> yield label, 2
              | None ->
                  match attempt names.[i] with
                  | Some label -> yield label, 1
                  | None -> () ]

    let touched = read.Withheld |> List.collect (fun (a, b) -> [ a; b ]) |> Set.ofList

    let uneven =
        [ for i in 0 .. names.Length - 1 do
              let node = layout.Nodes.[i]

              if
                  node.In > 0.0
                  && node.Out > 0.0
                  && words node.In <> words node.Out
                  && not (touched.Contains names.[i])
              then
                  yield names.[i], node ]

    let clauses =
        [ yield
              sprintf
                  "%s of %s from %s to %s"
                  (summaryKindWords spec.Kind false [||])
                  (said valueField)
                  (said spec.XField)
                  (said targetField)
          yield counted names.Length "node" "nodes" + ", " + counted flows.Length "flow" "flows"
          if flows.Length = 0 then
              yield "No values"
          else
              let largest = read.Flows |> List.maxBy _.Value

              let total =
                  layout.Nodes
                  |> Array.fold (fun sum node -> sum + max 0.0 (node.Out - node.In)) 0.0

              yield sprintf "Largest %s to %s, %s" (said largest.Source) (said largest.Target) (words largest.Value)
              yield sprintf "%s %s" (if read.Withheld.IsEmpty then "Total" else "Total shown") (words total)
          match uneven with
          | [] -> ()
          | (name, node) :: more ->
              yield
                  sprintf "%s takes in %s and gives out %s" (said name) (words node.In) (words node.Out)
                  + (if more.IsEmpty then
                         ""
                     else
                         sprintf ", and %d more do not balance" more.Length)
          if read.Empty > 0 then
              yield counted read.Empty "row of no size" "rows of no size"
          yield! withheldFlowsClause read.Withheld.Length ]

    laid
        style
        spec
        clauses
        ((ribbons
          |> Array.toList
          |> List.sortWith (fun a b -> compare b.Value a.Value)
          |> List.map _.Shape)
         @ (nodes |> Array.toList |> List.map fst)
         @ List.map fst labels
         @ frame.Note
         @ frame.Titles)
        (fun () ->
            { unmeasured with
                SuppressedDataLabels = names.Length * (if wantsValue then 2 else 1) - List.sumBy snd labels
                PlotUnits = max 0.0 box.Width * max 0.0 box.Height })
        (fun () ->
            // Column by column from the top, each node and then what leaves it, from the top.
            let leaving =
                [| 0 .. flows.Length - 1 |]
                |> Array.groupBy (fun k -> links.[k].From)
                |> Map.ofArray

            [| for i in
                   [ 0 .. names.Length - 1 ]
                   |> List.sortWith (fun a b ->
                       compare
                           (layout.Nodes.[a].Column, layout.Nodes.[a].Y0)
                           (layout.Nodes.[b].Column, layout.Nodes.[b].Y0)) do
                   yield snd nodes.[i]

                   for k in
                       Map.tryFind i leaving
                       |> Option.defaultValue [||]
                       |> List.ofArray
                       |> List.sortWith (fun a b -> compare layout.Ribbons.[a].FromY layout.Ribbons.[b].FromY) do
                       yield ribbons.[k].Mark |])

// ── Regions (Phase 3131, D96) ───────────────────────────────────────────────

/// How thick a region's border is, by the shorter side of its box: a hair where it is
/// small, so that a border never fills the region it is around.
[<Literal>]
let private BorderLeast = 0.25

[<Literal>]
let private BorderMost = 0.75

/// How many borders a region's shorter side holds before its border thins.
[<Literal>]
let private BorderShare = 30.0

/// How far apart a withheld region's lines stand, along either axis.
[<Literal>]
let private HatchStep = 6.0

/// The dashes a region without a value is outlined in.
let private bareDash = [ 3.0; 2.0 ]

/// A path round some rings, each joined back to its start.
let private ringPath (rings: float array array) : CurveCommand list =
    [ for ring in rings do
          let at (i: int) : DrawPoint =
              { X = ring.[2 * i]
                Y = ring.[2 * i + 1] }

          yield CurveCommand.MoveTo(at 0)

          for i in 1 .. ring.Length / 2 - 1 do
              yield CurveCommand.LineTo(at i)

          yield CurveCommand.LineTo(at 0) ]

/// The withheld look: an outline, and lines across it but for a gap where words stand.
let private hatched
    (style: ChartStyle)
    (width: float)
    (step: float)
    (gap: ChartGeometry.Box option)
    (rings: float array array)
    : Shape list =
    let look =
        { withheldStyle style with
            StrokeWidth = Some(Binding.Static(Some width)) }

    let lines =
        [ for x0, y0, x1, y1 in ChartGeometry.hatch step gap rings do
              yield CurveCommand.MoveTo { X = r2 x0; Y = r2 y0 }
              yield CurveCommand.LineTo { X = r2 x1; Y = r2 y1 } ]

    Shape.Curve(ringPath rings, look)
    :: (if lines.IsEmpty then [] else [ Shape.Curve(lines, look) ])

/// A region as it is drawn: in the canvas's units, rounded as every host rounds.
type private DrawnRegion =
    { Place: ChartMarks.Place
      Rings: float array array
      Box: ChartGeometry.Box
      Border: float }

let private lowerRegions<'Msg>
    (style: ChartStyle)
    (spec: ChartSpec<'Msg>)
    (rows: Row list)
    (read: ChartMarks.Places)
    : Lowered =
    let valueField = List.head spec.YFields
    let rowArray = List.toArray rows
    let words = exactValueText spec.ValueFormat
    let values = read.Places |> List.choose _.Value
    let scale = colourScale style spec.Scale values
    let _, _, step, _ = niceDomain style.TargetTickCount scale.Low scale.High

    let valueText (v: float) =
        formatValue spec.ValueFormat 1.0 false step v

    let withheld = read.Places |> List.filter _.Withheld |> List.length
    let bare = read.Places.Length - withheld - values.Length

    let unmatched =
        if read.Unmatched = 0 then
            []
        else
            [ counted read.Unmatched "row matches no region" "rows match no region" ]

    let frame =
        plainFrame
            style
            spec.Title
            spec.Subtitle
            [ if values.IsEmpty then
                  yield "no values"
              yield! unmatched ]

    // ── The key: the ramp where a region is coloured, and the looks that are no bin ──
    let bareStyle (width: float) : DrawStyle =
        { withheldStyle style with
            StrokeWidth = Some(Binding.Static(Some width))
            StrokeDash = Some bareDash }

    let keys =
        [ if bare > 0 then
              { Word = missingWords
                Swatch = fun x y -> [ squareSwatch style (bareStyle BorderMost) x y ] }
          if withheld > 0 then
              { Word = withheldWord
                Swatch =
                  fun x y ->
                      let half = style.LegendSwatchSize / 2.0
                      let x1, y0, y1 = r2 (x + style.LegendSwatchSize), r2 (y - half), r2 (y + half)
                      hatched style BorderMost (HatchStep / 2.0) None [| [| x; y0; x1; y0; x1; y1; x; y1 |] |] } ]

    let shown = if values.IsEmpty then { scale with Ramp = [||] } else scale

    let plot =
        { frame.Box with
            X1 =
                r2 (
                    frame.Box.X1
                    - rampReserve style (rampWords shown valueText @ (keys |> List.map _.Word))
                ) }

    let rampFoot =
        if keys.IsEmpty then
            plot.Y1
        else
            plot.Y1
            - rampKeyDrop style
            - rampKeyLine style * float (keys.Length - 1)
            - style.LegendSwatchSize / 2.0

    // ── The regions, fitted by one factor and centred ──
    let outlines =
        read.Places
        |> List.map (fun place -> place.Region.Outline |> List.map List.toArray |> List.toArray)
        |> List.toArray

    let extent = ChartGeometry.ringBox (Array.concat outlines)
    let factor = min (plot.Width / extent.Width) (plot.Height / extent.Height)
    let left = plot.X0 + (plot.Width - extent.Width * factor) / 2.0
    let top = plot.Y0 + (plot.Height - extent.Height * factor) / 2.0
    let acrossTo (x: float) = r2 (left + (x - extent.X0) * factor)
    let downTo (y: float) = r2 (top + (y - extent.Y0) * factor)

    /// A ring in the canvas's units, without the points that fall on the one before, nor a
    /// last that is the first again.
    let drawnRing (ring: float array) : float array =
        let kept = ResizeArray<float>()

        for i in 0 .. ring.Length / 2 - 1 do
            let x, y = acrossTo ring.[2 * i], downTo ring.[2 * i + 1]

            if kept.Count = 0 || x <> kept.[kept.Count - 2] || y <> kept.[kept.Count - 1] then
                kept.Add x
                kept.Add y

        let last = kept.Count - 2

        if last > 0 && kept.[last] = kept.[0] && kept.[last + 1] = kept.[1] then
            kept.RemoveRange(last, 2)

        kept.ToArray()

    let regions =
        read.Places
        |> List.mapi (fun i place ->
            let rings = outlines.[i] |> Array.map drawnRing |> ChartGeometry.wound
            let box = ChartGeometry.ringBox rings

            { Place = place
              Rings = rings
              Box = box
              Border = r2 (max BorderLeast (min BorderMost (min box.Width box.Height / BorderShare))) })

    // ── The names, each where its author put it, if it fits its region there ──
    let size = style.DataLabelFontSize
    let line = TextMetrics.lineHeight size style.TextLineHeightFactor
    let wantsValue = spec.DataLabels = Some ChartDataLabels.Ends
    let taken = ResizeArray<ChartGeometry.Box>()

    /// The words a region is written with, in lines, and the box they fill.
    let labelled =
        regions
        |> List.map (fun region ->
            match region.Place.Region.LabelAt with
            | None -> None
            | Some at ->
                let x, y = acrossTo at.X, downTo at.Y

                let name =
                    region.Place.Region.Label
                    |> Option.defaultValue (TextSource.Literal region.Place.Name)

                let boxOf (lines: string list) : ChartGeometry.Box =
                    let half =
                        (lines
                         |> List.fold (fun widest text -> max widest (TextMetrics.width size text)) 0.0)
                        / 2.0

                    let tall = line * float lines.Length / 2.0

                    { X0 = x - half
                      Y0 = y - tall
                      X1 = x + half
                      Y1 = y + tall }

                let fits (box: ChartGeometry.Box) =
                    box.X0 >= region.Box.X0
                    && box.X1 <= region.Box.X1
                    && box.Y0 >= region.Box.Y0
                    && box.Y1 <= region.Box.Y1
                    && not (
                        taken.Exists(fun other ->
                            box.X0 < other.X1 && other.X0 < box.X1 && box.Y0 < other.Y1 && other.Y0 < box.Y1)
                    )

                let value =
                    if wantsValue then
                        region.Place.Value |> Option.map words |> Option.toList
                    else
                        []

                [ value; [] ]
                |> List.distinct
                |> List.tryPick (fun rest ->
                    let box = boxOf (region.Place.Name :: rest)

                    if fits box then
                        Some(x, box, name :: List.map TextSource.Literal rest)
                    else
                        None)
                |> Option.map (fun (x, box, lines) ->
                    taken.Add box
                    x, box, lines))

    let labels =
        List.zip regions labelled
        |> List.collect (fun (region, label) ->
            match label with
            | None -> []
            | Some(x, box, lines) ->
                let ink =
                    if region.Place.Value.IsSome then
                        style.RampLabelInk
                    else
                        style.Ink

                let look =
                    { textStyle style None TextAnchor.Middle size Emphasis.Normal with
                        Fill = Some(Binding.Static(Some ink)) }

                lines
                |> List.mapi (fun k text ->
                    Shape.Label(x, r2 (box.Y0 + line * float (k + 1) - TextMetrics.lineHeight size 0.25), text, look)))

    let idOf (place: ChartMarks.Place) = markOf [ valueField; place.Region.Key ]

    /// The key, where a region is named by something else.
    let keyOf (place: ChartMarks.Place) =
        if place.Name = place.Region.Key then
            []
        else
            [ place.Region.Key ]

    let wordsOf (place: ChartMarks.Place) =
        if place.Withheld then
            withheldWord
        else
            place.Value |> Option.map words |> Option.defaultValue missingWords

    // A coloured region first and one without a colour after, so that no neighbour's border
    // hides the look that says why it has none.
    let painted =
        List.zip regions labelled
        |> List.map (fun (region, label) ->
            let place = region.Place

            let identity (look: DrawStyle) =
                { (look
                   |> withTip (String.concat tipSeparator (place.Name :: keyOf place @ [ wordsOf place ]))) with
                    MarkId = Some(idOf place) }

            match place.Value with
            | Some v ->
                true,
                Shape.Curve(
                    ringPath region.Rings,
                    { styleFill (
                          if scale.Ramp.Length = 0 then
                              style.Ink
                          else
                              scale.Ramp.[scale.BinOf v]
                      ) with
                        Stroke = Some(Binding.Static(Some style.RampLabelInk))
                        StrokeWidth = Some(Binding.Static(Some region.Border)) }
                    |> identity
                    |> withFact (place.Row |> Option.bind (fun row -> factOf spec.FactField rowArray.[row]))
                )
            | None when place.Withheld ->
                false,
                Shape.Group(
                    hatched style region.Border HatchStep (label |> Option.map (fun (_, box, _) -> box)) region.Rings,
                    identity emptyStyle
                )
            | None -> false, Shape.Curve(ringPath region.Rings, bareStyle region.Border |> identity))

    let coloured, bared = painted |> List.partition fst

    let clauses =
        let least, most =
            match read.Places |> List.filter _.Value.IsSome with
            | [] -> None, None
            | held -> Some(held |> List.minBy _.Value), Some(held |> List.maxBy _.Value)

        let named (what: string) (place: ChartMarks.Place) =
            sprintf "%s %s, %s" what (said place.Name) (wordsOf place)

        [ yield sprintf "%s of %s by %s" (summaryKindWords spec.Kind false [||]) (said valueField) (said spec.XField)
          yield counted regions.Length "region" "regions"
          match least, most with
          | Some least, Some most when least.Value = most.Value && values.Length > 1 ->
              yield "Every value " + wordsOf least
          | Some least, Some most ->
              if values.Length > 1 then
                  yield named "Lowest" least

              yield named "Highest" most
          | _ -> yield "No values"
          if bare > 0 then
              yield counted bare "region without a value" "regions without a value"
          yield! withheldClause withheld
          yield! unmatched ]

    laid
        style
        spec
        clauses
        (List.map snd coloured
         @ List.map snd bared
         @ labels
         @ rampColumn style shown valueText keys plot.X1 plot.Y0 rampFoot
         @ frame.Note
         @ frame.Titles)
        (fun () ->
            { unmeasured with
                SuppressedDataLabels =
                    (regions
                     |> List.sumBy (fun region ->
                         (if region.Place.Region.LabelAt.IsSome then 1 else 0)
                         + (if wantsValue && region.Place.Value.IsSome then 1 else 0)))
                    - labels.Length
                UnmatchedRows = read.Unmatched
                LegendPlacement = ChartLegendPosition.Right
                PlotUnits = max 0.0 plot.Width * max 0.0 plot.Height })
        (fun () ->
            regions
            |> List.map (fun region ->
                let place = region.Place

                { MarkId = idOf place
                  Title = place.Name
                  Lines =
                    [| for key in keyOf place do
                           yield spec.XField, key
                       yield valueField, wordsOf place |]
                  State =
                    (if place.Withheld then ChartReadoutState.Withheld
                     elif place.Value.IsSome then ChartReadoutState.Released
                     else ChartReadoutState.Missing)
                  X0 = region.Box.X0
                  Y0 = region.Box.Y0
                  X1 = region.Box.X1
                  Y1 = region.Box.Y1
                  Ribbon = None
                  Rings = region.Rings })
            |> List.toArray)

// ── Phase 2656 (D106) — Six statistical and comparison chart kinds ───────────

[<RequireQualifiedAccess>]
type private PromotedSwatch =
    | Fill of string
    | Dot of string
    | HollowSquare of string
    | Dashed of string

let private polarPt (cx: float) (cy: float) (radius: float) (a: float) : DrawPoint =
    dp (r2 (cx + radius * cos a)) (r2 (cy + radius * sin a))

let private polarArcCubics (cx: float) (cy: float) (radius: float) (a0: float) (a1: float) : CurveCommand list =
    let segments = max 1 (int (ceil (abs (a1 - a0) / (System.Math.PI / 2.0) - 1e-9)))

    [ for s in 0 .. segments - 1 do
          let t0 = a0 + (a1 - a0) * float s / float segments
          let t1 = a0 + (a1 - a0) * float (s + 1) / float segments
          let k = 4.0 / 3.0 * tan ((t1 - t0) / 4.0)

          let c1 =
              dp (r2 (cx + radius * (cos t0 - k * sin t0))) (r2 (cy + radius * (sin t0 + k * cos t0)))

          let c2 =
              dp (r2 (cx + radius * (cos t1 + k * sin t1))) (r2 (cy + radius * (sin t1 - k * cos t1)))

          CurveCommand.CubicTo(c1, c2, polarPt cx cy radius t1) ]

let private polarWedge
    (cx: float)
    (cy: float)
    (inner: float)
    (outer: float)
    (a0: float)
    (a1: float)
    : CurveCommand list =
    CurveCommand.MoveTo(polarPt cx cy outer a0) :: polarArcCubics cx cy outer a0 a1
    @ CurveCommand.LineTo(polarPt cx cy inner a1) :: polarArcCubics cx cy inner a1 a0
    @ [ CurveCommand.Close ]

let private polarRing (cx: float) (cy: float) (inner: float) (outer: float) (a0: float) : CurveCommand list =
    let a1 = a0 + 2.0 * System.Math.PI

    CurveCommand.MoveTo(polarPt cx cy outer a0) :: polarArcCubics cx cy outer a0 a1
    @ [ CurveCommand.Close; CurveCommand.MoveTo(polarPt cx cy inner a1) ]
    @ polarArcCubics cx cy inner a1 a0
    @ [ CurveCommand.Close ]

let private promotedLegendPos (declared: ChartLegendPosition option) : ChartLegendPosition =
    match declared with
    | Some ChartLegendPosition.None -> ChartLegendPosition.None
    | Some ChartLegendPosition.Bottom -> ChartLegendPosition.Bottom
    | Some ChartLegendPosition.Right -> ChartLegendPosition.Right
    | _ -> ChartLegendPosition.Top

let private drawSwatch (x: float) (midY: float) (swatch: PromotedSwatch) : Shape =
    match swatch with
    | PromotedSwatch.Fill colour -> Shape.Rectangle(r2 x, r2 (midY - 4.5), 9.0, 9.0, None, styleFill colour)
    | PromotedSwatch.Dot colour -> Shape.Circle(r2 (x + 4.5), r2 midY, 4.0, styleFill colour)
    | PromotedSwatch.HollowSquare colour ->
        Shape.Rectangle(
            r2 (x + 1.0),
            r2 (midY - 3.5),
            7.0,
            7.0,
            None,
            { styleStroke colour 1.75 with
                Fill = Some(Binding.Static(Some "none")) }
        )
    | PromotedSwatch.Dashed colour ->
        Shape.Line(
            r2 x,
            r2 midY,
            r2 (x + 12.0),
            r2 midY,
            { styleStroke colour 1.75 with
                StrokeDash = Some [ 4.0; 3.0 ] }
        )

let private promotedLegend
    (style: ChartStyle)
    (declared: ChartLegendPosition option)
    (box: ChartGeometry.Box)
    (items: (PromotedSwatch * string) list)
    : ChartGeometry.Box * Shape list * int * ChartLegendPosition =
    let pos = promotedLegendPos declared

    if pos = ChartLegendPosition.None || items.IsEmpty then
        box, [], 0, ChartLegendPosition.None
    else
        let fs = style.TickFontSize
        let lh = TextMetrics.lineHeight fs style.TextLineHeightFactor
        let swatchW = 13.0
        let labelPad = 5.0
        let itemGap = 14.0

        match pos with
        | ChartLegendPosition.Right ->
            let maxColW = min 148.0 (max 56.0 (box.Width * 0.30))
            let labelBudget = max 20.0 (maxColW - swatchW - labelPad - 10.0)

            let rendered =
                items
                |> List.map (fun (sw, name) ->
                    let shown = TextMetrics.truncateToWidth fs labelBudget name
                    sw, name, shown, TextMetrics.width fs shown)

            let truncated =
                rendered
                |> List.filter (fun (_, name, shown, _) -> shown <> name)
                |> List.length

            let widest = rendered |> List.map (fun (_, _, _, w) -> w) |> List.max
            let colW = r2 (swatchW + labelPad + widest + 10.0)
            let colX = r2 (box.X1 - colW + 8.0)
            let nextBox = { box with X1 = r2 (box.X1 - colW) }

            let shapes =
                rendered
                |> List.mapi (fun i (sw, _, shown, _) ->
                    let midY = box.Y0 + lh * 0.5 + float i * (lh + 4.0)

                    [ drawSwatch colX midY sw
                      Shape.Label(
                          r2 (colX + swatchW + labelPad),
                          r2 (midY + style.TickLabelBaselineDy),
                          TextSource.Literal shown,
                          textStyle style None TextAnchor.Start fs Emphasis.Normal
                      ) ])
                |> List.concat

            nextBox, shapes, truncated, ChartLegendPosition.Right
        | _ ->
            let stripH = r2 (lh + 6.0)

            let midY, nextBox =
                if pos = ChartLegendPosition.Bottom then
                    box.Y1 - lh * 0.5, { box with Y1 = r2 (box.Y1 - stripH) }
                else
                    box.Y0 + lh * 0.5, { box with Y0 = r2 (box.Y0 + stripH) }

            let labelBudget =
                max
                    20.0
                    ((box.Width - float (items.Length - 1) * itemGap) / float items.Length
                     - swatchW
                     - labelPad)

            let rendered =
                items
                |> List.map (fun (sw, name) ->
                    let shown = TextMetrics.truncateToWidth fs labelBudget name
                    sw, name, shown, swatchW + labelPad + TextMetrics.width fs shown)

            let truncated =
                rendered
                |> List.filter (fun (_, name, shown, _) -> shown <> name)
                |> List.length

            let mutable curX = box.X0

            let shapes =
                [ for (sw, _, shown, itemW) in rendered do
                      yield drawSwatch curX midY sw

                      yield
                          Shape.Label(
                              r2 (curX + swatchW + labelPad),
                              r2 (midY + style.TickLabelBaselineDy),
                              TextSource.Literal shown,
                              textStyle style None TextAnchor.Start fs Emphasis.Normal
                          )

                      curX <- curX + itemW + itemGap ]

            nextBox, shapes, truncated, pos

let private signedWords (words: float -> string) (v: float) : string =
    if v > 0.0 then "+" + words v else words v

let private lowerFan<'Msg>
    (style: ChartStyle)
    (spec: ChartSpec<'Msg>)
    (rows: Row list)
    (read: ChartMarks.FanSlices)
    : Lowered =
    let primaryField = List.head spec.YFields
    let mirroredField = Option.defaultValue "" spec.Series2
    let slices = List.toArray read.Slices
    let rowArray = List.toArray rows
    let words = exactValueText spec.ValueFormat
    let wantsValue = spec.DataLabels = Some ChartDataLabels.Ends
    let withheldRows = slices |> Array.filter _.Withheld |> Array.length

    let releasedValues =
        [ for s in slices do
              if not s.Withheld then
                  match s.Primary with
                  | Some v -> yield v
                  | None -> ()

                  match s.Mirrored with
                  | Some v -> yield v
                  | None -> () ]

    let vMax =
        match releasedValues |> List.filter (fun v -> v > 0.0) with
        | [] -> 0.0
        | pos -> List.max pos

    let frame =
        plainFrame
            style
            spec.Title
            spec.Subtitle
            [ if releasedValues.IsEmpty then
                  yield "no values"
              yield! withheldClause (withheldRows * 2) ]

    let box, legendShapes, truncLegend, legendPos =
        promotedLegend
            style
            spec.LegendPosition
            frame.Box
            [ PromotedSwatch.Fill(colourFor style 0), primaryField
              PromotedSwatch.Fill(colourFor style 1), mirroredField ]

    let cx = r2 ((box.X0 + box.X1) / 2.0)
    let cy = r2 ((box.Y0 + box.Y1) / 2.0)

    let outerR =
        r2 (max 20.0 (min style.PieRadius (min (box.Width * 0.32) (box.Height * 0.44))))

    let innerR = r2 (0.36 * outerR)
    let n = slices.Length
    let cPrimary = colourFor style 0
    let cMirrored = colourFor style 1

    let guides =
        [ Shape.Circle(
              cx,
              cy,
              outerR,
              { withheldStyle style with
                  StrokeDash = Some [ 2.0; 3.0 ] }
          )
          Shape.Circle(cx, cy, innerR, withheldStyle style)
          Shape.Line(
              cx,
              r2 (cy - outerR - 6.0),
              cx,
              r2 (cy + outerR + 6.0),
              styleStrokeInk style style.AxisOpacity style.AxisStrokeWidth
          ) ]

    let radiusOf (v: float) : float =
        if vMax <= 0.0 || v <= 0.0 then
            innerR
        else
            r2 (max (innerR + 1.0) (sqrt (innerR * innerR + (v / vMax) * (outerR * outerR - innerR * innerR))))

    let wedgeBox (r: float) (a0: float) (a1: float) : float * float * float * float =
        let angles =
            [ yield a0
              yield a1
              for k in -4 .. 4 do
                  let cardinal = float k * (System.Math.PI / 2.0)

                  if cardinal > min a0 a1 && cardinal < max a0 a1 then
                      yield cardinal ]

        let xs = angles |> List.collect (fun a -> [ cx + innerR * cos a; cx + r * cos a ])

        let ys = angles |> List.collect (fun a -> [ cy + innerR * sin a; cy + r * sin a ])

        r2 (List.min xs), r2 (List.min ys), r2 (List.max xs), r2 (List.max ys)

    let wedgeShapes = ResizeArray<Shape>()
    let labelShapes = ResizeArray<Shape>()
    let readoutMarks = ResizeArray<ChartReadoutMark>()
    let mutable suppressedLabels = 0
    let mutable truncCatLabels = 0
    let fs = style.DataLabelFontSize
    let lh = TextMetrics.lineHeight fs style.TextLineHeightFactor
    let mutable lastRightY = -1e9

    if n > 0 then
        let bandAngle = System.Math.PI / float n
        let halfGap = min (bandAngle * 0.2) (style.WedgeGapDegrees * System.Math.PI / 360.0)

        for i in 0 .. n - 1 do
            let s = slices.[i]
            let fact = factOf spec.FactField rowArray.[s.Row]
            let a0 = -System.Math.PI / 2.0 + float i * bandAngle + halfGap
            let a1 = -System.Math.PI / 2.0 + float (i + 1) * bandAngle - halfGap
            let b0 = -System.Math.PI / 2.0 - float (i + 1) * bandAngle + halfGap
            let b1 = -System.Math.PI / 2.0 - float i * bandAngle - halfGap
            let pId = markOf [ primaryField; s.Name ]
            let mId = markOf [ mirroredField; s.Name ]

            if s.Withheld then
                if a1 > a0 then
                    wedgeShapes.Add(
                        Shape.Curve(
                            polarWedge cx cy innerR outerR a0 a1,
                            { (withheldStyle style
                               |> withTip (primaryField + tipSeparator + s.Name + tipSeparator + withheldWord)) with
                                MarkId = Some pId }
                        )
                    )

                if b1 > b0 then
                    wedgeShapes.Add(
                        Shape.Curve(
                            polarWedge cx cy innerR outerR b0 b1,
                            { (withheldStyle style
                               |> withTip (mirroredField + tipSeparator + s.Name + tipSeparator + withheldWord)) with
                                MarkId = Some mId }
                        )
                    )

                let x0, y0, x1, y1 = wedgeBox outerR a0 a1

                readoutMarks.Add
                    { MarkId = pId
                      Title = s.Name
                      Lines = [| primaryField, withheldWord; mirroredField, withheldWord |]
                      State = ChartReadoutState.Withheld
                      X0 = x0
                      Y0 = y0
                      X1 = x1
                      Y1 = y1
                      Ribbon = None
                      Rings = [||] }
            else
                let emitSide
                    (field: string)
                    (id: string)
                    (colour: string)
                    (optV: float option)
                    (u0: float)
                    (u1: float)
                    =
                    match optV with
                    | Some v ->
                        let r = radiusOf v
                        let x0, y0, x1, y1 = wedgeBox (max (innerR + 1.0) r) u0 u1

                        if v > 0.0 && r > innerR && u1 > u0 then
                            wedgeShapes.Add(
                                Shape.Curve(
                                    polarWedge cx cy innerR r u0 u1,
                                    { (styleFill colour
                                       |> withTip (field + tipSeparator + s.Name + tipSeparator + words v)
                                       |> withFact fact) with
                                        MarkId = Some id }
                                )
                            )

                        readoutMarks.Add
                            { MarkId = id
                              Title = s.Name
                              Lines = [| field, words v |]
                              State = ChartReadoutState.Released
                              X0 = x0
                              Y0 = y0
                              X1 = x1
                              Y1 = y1
                              Ribbon = None
                              Rings = [||] }
                    | None ->
                        let x0, y0, x1, y1 = wedgeBox (innerR + 1.0) u0 u1

                        readoutMarks.Add
                            { MarkId = id
                              Title = s.Name
                              Lines = [| field, missingWords |]
                              State = ChartReadoutState.Missing
                              X0 = x0
                              Y0 = y0
                              X1 = x1
                              Y1 = y1
                              Ribbon = None
                              Rings = [||] }

                emitSide primaryField pId cPrimary s.Primary a0 a1
                emitSide mirroredField mId cMirrored s.Mirrored b0 b1

            let midA = (a0 + a1) / 2.0
            let lx = r2 (cx + (outerR + 8.0) * cos midA)
            let ly = r2 (cy + (outerR + 8.0) * sin midA)

            if ly - lastRightY >= lh then
                let rawText =
                    if wantsValue && not s.Withheld then
                        let pTxt = s.Primary |> Option.map words |> Option.defaultValue missingWords
                        let mTxt = s.Mirrored |> Option.map words |> Option.defaultValue missingWords
                        s.Name + " (" + pTxt + " / " + mTxt + ")"
                    else
                        s.Name

                let avail = max 16.0 (box.X1 - lx)
                let shown = TextMetrics.truncateToWidth fs avail rawText

                if shown <> rawText then
                    truncCatLabels <- truncCatLabels + 1

                labelShapes.Add(
                    Shape.Label(
                        lx,
                        r2 (ly + style.TickLabelBaselineDy),
                        TextSource.Literal shown,
                        textStyle style None TextAnchor.Start fs Emphasis.Normal
                    )
                )

                lastRightY <- ly
            else
                suppressedLabels <- suppressedLabels + 1

    let hubShapes =
        match spec.CentreLabel with
        | Some label ->
            let room = max 12.0 (2.0 * innerR - 8.0)

            [ Shape.Label(
                  cx,
                  r2 (cy + style.TickLabelBaselineDy),
                  boundText style.TickFontSize room label,
                  textStyle style None TextAnchor.Middle style.TickFontSize Emphasis.Loud
              ) ]
        | None -> []

    let clauses =
        [ yield
              sprintf
                  "%s comparing %s and %s by %s"
                  (summaryKindWords spec.Kind false [||])
                  (said primaryField)
                  (said mirroredField)
                  (said spec.XField)
          yield counted n "category" "categories"
          if releasedValues.IsEmpty then
              yield "No values"
          else
              let bestP =
                  slices
                  |> Array.choose (fun s ->
                      if s.Withheld then
                          None
                      else
                          s.Primary |> Option.map (fun v -> s.Name, v))
                  |> (fun xs -> if xs.Length = 0 then None else Some(Array.maxBy snd xs))

              let bestM =
                  slices
                  |> Array.choose (fun s ->
                      if s.Withheld then
                          None
                      else
                          s.Mirrored |> Option.map (fun v -> s.Name, v))
                  |> (fun xs -> if xs.Length = 0 then None else Some(Array.maxBy snd xs))

              match bestP with
              | Some(name, v) -> yield sprintf "Highest %s %s, %s" (said primaryField) (said name) (words v)
              | None -> ()

              match bestM with
              | Some(name, v) -> yield sprintf "Highest %s %s, %s" (said mirroredField) (said name) (words v)
              | None -> ()
          if read.Incomplete > 0 then
              yield counted read.Incomplete "incomplete row" "incomplete rows"
          yield! withheldClause (withheldRows * 2) ]

    laid
        style
        spec
        clauses
        (guides
         @ List.ofSeq wedgeShapes
         @ hubShapes
         @ List.ofSeq labelShapes
         @ legendShapes
         @ frame.Note
         @ frame.Titles)
        (fun () ->
            { unmeasured with
                TruncatedCategoryLabels = truncCatLabels
                TruncatedLegendLabels = truncLegend
                SuppressedDataLabels = suppressedLabels
                LegendPlacement = legendPos
                PlotUnits = max 0.0 box.Width * max 0.0 box.Height })
        (fun () -> readoutMarks.ToArray())

let private lowerNestedFunnel<'Msg>
    (style: ChartStyle)
    (spec: ChartSpec<'Msg>)
    (rows: Row list)
    (read: ChartMarks.FunnelStages)
    : Lowered =
    let primaryField = List.head spec.YFields

    let refField =
        match spec.Series2 with
        | Some f when f <> "" -> Some f
        | _ -> None

    let mode = Option.defaultValue FunnelBase.Reach spec.FunnelBase
    let stages = List.toArray read.Stages
    let rowArray = List.toArray rows
    let words = exactValueText spec.ValueFormat
    let wantsValue = spec.DataLabels = Some ChartDataLabels.Ends
    let withheldCount = stages |> Array.filter _.Withheld |> Array.length

    let hasValues = stages |> Array.exists (fun s -> not s.Withheld && s.Primary.IsSome)

    let frame =
        plainFrame
            style
            spec.Title
            spec.Subtitle
            [ if not hasValues then
                  yield "no values"
              if read.Unmatched > 0 then
                  yield counted read.Unmatched "row outside stages" "rows outside stages"
              yield! withheldClause withheldCount ]

    let legendItems =
        [ for i in 0 .. stages.Length - 1 -> PromotedSwatch.Fill(colourFor style i), stages.[i].Name ]
        @ (match refField with
           | Some rf -> [ PromotedSwatch.Dashed style.Ink, rf ]
           | None -> [])

    let box, legendShapes, truncLegend, legendPos =
        promotedLegend style spec.LegendPosition frame.Box legendItems

    let cx = r2 (box.X0 + min (box.Width * 0.36) (style.PieRadius + 24.0))
    let cy = r2 ((box.Y0 + box.Y1) / 2.0)

    let outerR =
        r2 (max 20.0 (min style.PieRadius (min (cx - box.X0 - 8.0) (box.Height * 0.44))))

    let m = stages.Length

    let topPrimary =
        stages
        |> Array.tryPick (fun s ->
            if s.Withheld then
                None
            else
                s.Primary |> Option.filter (fun v -> v > 0.0))
        |> Option.defaultValue 0.0

    let topRef =
        stages
        |> Array.tryPick (fun s ->
            if s.Withheld then
                None
            else
                s.Reference |> Option.filter (fun v -> v > 0.0))
        |> Option.defaultValue 0.0

    let stageShapes = ResizeArray<Shape>()
    let refShapes = ResizeArray<Shape>()
    let calloutShapes = ResizeArray<Shape>()
    let readoutMarks = ResizeArray<ChartReadoutMark>()
    let mutable suppressedLabels = 0
    let fs = style.DataLabelFontSize
    let lh = TextMetrics.lineHeight fs style.TextLineHeightFactor
    let labelX = r2 (cx + outerR + 16.0)
    let labelAvail = max 20.0 (box.X1 - labelX)
    let mutable lastLabelY = -1e9

    match mode with
    | FunnelBase.Reach ->
        for i in 0 .. m - 1 do
            let st = stages.[i]
            let id = markOf [ primaryField; st.Name ]
            let fact = factOf spec.FactField rowArray.[st.Row]

            if st.Withheld then
                let fallbackR = r2 (max 6.0 (outerR * float (m - i) / float (max 1 m)))
                let cyStage = r2 (cy + outerR - fallbackR)

                stageShapes.Add(
                    Shape.Circle(
                        cx,
                        cyStage,
                        fallbackR,
                        { (withheldStyle style |> withTip (st.Name + tipSeparator + withheldWord)) with
                            MarkId = Some id }
                    )
                )

                readoutMarks.Add
                    { MarkId = id
                      Title = st.Name
                      Lines = [| primaryField, withheldWord |]
                      State = ChartReadoutState.Withheld
                      X0 = r2 (cx - fallbackR)
                      Y0 = r2 (cyStage - fallbackR)
                      X1 = r2 (cx + fallbackR)
                      Y1 = r2 (cyStage + fallbackR)
                      Ribbon = None
                      Rings = [||] }
            else
                match st.Primary with
                | Some v when v > 0.0 && topPrimary > 0.0 ->
                    let share = min 1.0 (v / topPrimary)
                    let ri = r2 (max 3.0 (outerR * sqrt share))
                    let cyStage = r2 (cy + outerR - ri)
                    let pct = shareWords share
                    let tip = st.Name + tipSeparator + words v + " (" + pct + " reach)"

                    stageShapes.Add(
                        Shape.Circle(
                            cx,
                            cyStage,
                            ri,
                            { (styleFill (colourFor style i) |> withTip tip |> withFact fact) with
                                Stroke = Some(Binding.Static(Some style.RampLabelInk))
                                StrokeWidth = Some(Binding.Static(Some 1.0))
                                MarkId = Some id }
                        )
                    )

                    readoutMarks.Add
                        { MarkId = id
                          Title = st.Name
                          Lines = [| primaryField, words v; "reach", pct |]
                          State = ChartReadoutState.Released
                          X0 = r2 (cx - ri)
                          Y0 = r2 (cyStage - ri)
                          X1 = r2 (cx + ri)
                          Y1 = r2 (cyStage + ri)
                          Ribbon = None
                          Rings = [||] }
                | Some v ->
                    readoutMarks.Add
                        { MarkId = id
                          Title = st.Name
                          Lines = [| primaryField, words v; "reach", shareWords 0.0 |]
                          State = ChartReadoutState.Released
                          X0 = r2 (cx - 2.0)
                          Y0 = r2 (cy + outerR - 4.0)
                          X1 = r2 (cx + 2.0)
                          Y1 = r2 (cy + outerR)
                          Ribbon = None
                          Rings = [||] }
                | None ->
                    readoutMarks.Add
                        { MarkId = id
                          Title = st.Name
                          Lines = [| primaryField, missingWords |]
                          State = ChartReadoutState.Missing
                          X0 = r2 (cx - 2.0)
                          Y0 = r2 (cy + outerR - 4.0)
                          X1 = r2 (cx + 2.0)
                          Y1 = r2 (cy + outerR)
                          Ribbon = None
                          Rings = [||] }

                match refField, st.Reference with
                | Some rf, Some rv when rv > 0.0 && topRef > 0.0 ->
                    let rShare = min 1.0 (rv / topRef)
                    let rRef = r2 (max 3.0 (outerR * sqrt rShare))
                    let cyRef = r2 (cy + outerR - rRef)
                    let refId = markOf [ rf; st.Name ]

                    refShapes.Add(
                        Shape.Circle(
                            cx,
                            cyRef,
                            rRef,
                            { (styleStroke style.Ink 1.5
                               |> withTip (
                                   rf
                                   + tipSeparator
                                   + st.Name
                                   + tipSeparator
                                   + words rv
                                   + " ("
                                   + shareWords rShare
                                   + " reach)"
                               )
                               |> withFact fact) with
                                Fill = Some(Binding.Static(Some "none"))
                                StrokeDash = Some [ 4.0; 3.0 ]
                                MarkId = Some refId }
                        )
                    )
                | _ -> ()
    | FunnelBase.Conversion ->
        let band = max 4.0 ((outerR - 12.0) / float (max 1 m))
        let ringGap = min 2.0 (band * 0.18)
        let topAngle = -System.Math.PI / 2.0
        let mutable prevPrimary: float option = None
        let mutable prevRef: float option = None

        for i in 0 .. m - 1 do
            let st = stages.[i]
            let id = markOf [ primaryField; st.Name ]
            let fact = factOf spec.FactField rowArray.[st.Row]
            let rOut = r2 (max 8.0 (outerR - float i * band))
            let rIn = r2 (max 4.0 (rOut - band + ringGap))

            stageShapes.Add(
                Shape.Curve(
                    polarRing cx cy rIn rOut topAngle,
                    { withheldStyle style with
                        Opacity = Some(Binding.Static(Some 0.16)) }
                )
            )

            if st.Withheld then
                prevPrimary <- None
                prevRef <- None

                stageShapes.Add(
                    Shape.Curve(
                        polarRing cx cy rIn rOut topAngle,
                        { (withheldStyle style |> withTip (st.Name + tipSeparator + withheldWord)) with
                            MarkId = Some id }
                    )
                )

                readoutMarks.Add
                    { MarkId = id
                      Title = st.Name
                      Lines = [| primaryField, withheldWord |]
                      State = ChartReadoutState.Withheld
                      X0 = r2 (cx - rOut)
                      Y0 = r2 (cy - rOut)
                      X1 = r2 (cx + rOut)
                      Y1 = r2 (cy + rOut)
                      Ribbon = None
                      Rings = [||] }
            else
                match st.Primary with
                | Some v ->
                    let conv =
                        if i = 0 then
                            if v > 0.0 then 1.0 else 0.0
                        else
                            match prevPrimary with
                            | Some pv when pv > 0.0 -> min 1.0 (max 0.0 (v / pv))
                            | _ -> 0.0

                    prevPrimary <- Some v
                    let pct = shareWords conv
                    let tip = st.Name + tipSeparator + words v + " (" + pct + " conversion)"

                    if conv >= 1.0 - 1e-9 then
                        stageShapes.Add(
                            Shape.Curve(
                                polarRing cx cy rIn rOut topAngle,
                                { (styleFill (colourFor style i) |> withTip tip |> withFact fact) with
                                    MarkId = Some id }
                            )
                        )
                    elif conv > 0.0 then
                        stageShapes.Add(
                            Shape.Curve(
                                polarWedge cx cy rIn rOut topAngle (topAngle + 2.0 * System.Math.PI * conv),
                                { (styleFill (colourFor style i) |> withTip tip |> withFact fact) with
                                    MarkId = Some id }
                            )
                        )

                    readoutMarks.Add
                        { MarkId = id
                          Title = st.Name
                          Lines = [| primaryField, words v; "conversion", pct |]
                          State = ChartReadoutState.Released
                          X0 = r2 (cx - rOut)
                          Y0 = r2 (cy - rOut)
                          X1 = r2 (cx + rOut)
                          Y1 = r2 (cy + rOut)
                          Ribbon = None
                          Rings = [||] }
                | None ->
                    prevPrimary <- None

                    readoutMarks.Add
                        { MarkId = id
                          Title = st.Name
                          Lines = [| primaryField, missingWords |]
                          State = ChartReadoutState.Missing
                          X0 = r2 (cx - rOut)
                          Y0 = r2 (cy - rOut)
                          X1 = r2 (cx + rOut)
                          Y1 = r2 (cy + rOut)
                          Ribbon = None
                          Rings = [||] }

                match refField, st.Reference with
                | Some rf, Some rv ->
                    let rConv =
                        if i = 0 then
                            if rv > 0.0 then 1.0 else 0.0
                        else
                            match prevRef with
                            | Some prv when prv > 0.0 -> min 1.0 (max 0.0 (rv / prv))
                            | _ -> 0.0

                    prevRef <- Some rv
                    let refId = markOf [ rf; st.Name ]

                    let outline =
                        if rConv >= 1.0 - 1e-9 then
                            Some(polarRing cx cy rIn rOut topAngle)
                        elif rConv > 0.0 then
                            Some(polarWedge cx cy rIn rOut topAngle (topAngle + 2.0 * System.Math.PI * rConv))
                        else
                            None

                    outline
                    |> Option.iter (fun cmds ->
                        refShapes.Add(
                            Shape.Curve(
                                cmds,
                                { (styleStroke style.Ink 1.5
                                   |> withTip (
                                       rf
                                       + tipSeparator
                                       + st.Name
                                       + tipSeparator
                                       + words rv
                                       + " ("
                                       + shareWords rConv
                                       + " conversion)"
                                   )
                                   |> withFact fact) with
                                    Fill = Some(Binding.Static(Some "none"))
                                    StrokeDash = Some [ 4.0; 3.0 ]
                                    MarkId = Some refId }
                            )
                        ))
                | _ -> prevRef <- None

    // Right-hand stage readout ladder
    if labelAvail >= 32.0 && m > 0 then
        let startY = cy - min outerR (float (m - 1) * (lh + 4.0) * 0.5)
        let mutable prevVal: float option = None

        for i in 0 .. m - 1 do
            let st = stages.[i]
            let ly = r2 (startY + float i * (lh + 4.0))

            let lineText =
                if st.Withheld then
                    prevVal <- None
                    st.Name + ": " + withheldWord
                else
                    match st.Primary with
                    | Some v ->
                        let ratioText =
                            match mode with
                            | FunnelBase.Reach ->
                                if topPrimary > 0.0 then
                                    shareWords (min 1.0 (v / topPrimary))
                                else
                                    shareWords 0.0
                            | FunnelBase.Conversion ->
                                if i = 0 then
                                    shareWords (if v > 0.0 then 1.0 else 0.0)
                                else
                                    match prevVal with
                                    | Some pv when pv > 0.0 -> shareWords (min 1.0 (v / pv))
                                    | _ -> shareWords 0.0

                        prevVal <- Some v

                        if wantsValue then
                            st.Name + ": " + words v + " (" + ratioText + ")"
                        else
                            st.Name + " (" + ratioText + ")"
                    | None ->
                        prevVal <- None
                        st.Name + ": " + missingWords

            if ly - lastLabelY >= lh && ly <= box.Y1 then
                calloutShapes.Add(
                    Shape.Label(
                        labelX,
                        r2 (ly + style.TickLabelBaselineDy),
                        TextSource.Literal(TextMetrics.truncateToWidth fs labelAvail lineText),
                        textStyle style None TextAnchor.Start fs Emphasis.Normal
                    )
                )

                lastLabelY <- ly
            else
                suppressedLabels <- suppressedLabels + 1

    let modeWord =
        match mode with
        | FunnelBase.Reach -> "cumulative reach"
        | FunnelBase.Conversion -> "step conversion"

    let clauses =
        [ yield
              sprintf
                  "%s of %s (%s) by %s"
                  (summaryKindWords spec.Kind false [||])
                  (said primaryField)
                  modeWord
                  (said spec.XField)
          yield counted m "stage" "stages"
          if not hasValues then
              yield "No values"
          else
              let released =
                  stages
                  |> Array.choose (fun s ->
                      if s.Withheld then
                          None
                      else
                          s.Primary |> Option.map (fun v -> s.Name, v))

              if released.Length >= 2 then
                  let firstName, firstV = released.[0]
                  let lastName, lastV = released.[released.Length - 1]

                  let overall =
                      if firstV > 0.0 then
                          shareWords (lastV / firstV)
                      else
                          shareWords 0.0

                  yield
                      sprintf
                          "From %s (%s) to %s (%s, %s overall)"
                          (said firstName)
                          (words firstV)
                          (said lastName)
                          (words lastV)
                          overall
          if read.Unmatched > 0 then
              yield counted read.Unmatched "row outside stages" "rows outside stages"
          yield! withheldClause withheldCount ]

    laid
        style
        spec
        clauses
        (List.ofSeq stageShapes
         @ List.ofSeq refShapes
         @ List.ofSeq calloutShapes
         @ legendShapes
         @ frame.Note
         @ frame.Titles)
        (fun () ->
            { unmeasured with
                TruncatedLegendLabels = truncLegend
                SuppressedDataLabels = suppressedLabels
                UnmatchedRows = read.Unmatched
                LegendPlacement = legendPos
                PlotUnits = max 0.0 box.Width * max 0.0 box.Height })
        (fun () -> readoutMarks.ToArray())

let private laneFrameWithPromotedLegend<'Msg>
    (style: ChartStyle)
    (spec: ChartSpec<'Msg>)
    (names: string array)
    (values: float list)
    (items: (PromotedSwatch * string) list)
    : LaneFrame * Shape list * int * ChartLegendPosition =
    let pos = promotedLegendPos spec.LegendPosition
    let fs = style.TickFontSize
    let lh = TextMetrics.lineHeight fs style.TextLineHeightFactor
    let stripH = r2 (lh + 6.0)

    if pos = ChartLegendPosition.None || items.IsEmpty then
        let lf = laneFrame style spec names values
        lf, [], 0, ChartLegendPosition.None
    elif pos = ChartLegendPosition.Right then
        let fullBox: ChartGeometry.Box =
            { X0 = style.MarginRight
              Y0 = style.MarginTop
              X1 = style.Width - style.MarginRight
              Y1 = style.Height - style.MarginBottom }

        let shrunk, legendShapes, trunc, _ =
            promotedLegend style (Some ChartLegendPosition.Right) fullBox items

        let extraRight = (style.Width - style.MarginRight) - shrunk.X1

        let lf =
            laneFrame
                { style with
                    MarginRight = style.MarginRight + extraRight }
                spec
                names
                values

        lf, legendShapes, trunc, ChartLegendPosition.Right
    elif pos = ChartLegendPosition.Bottom then
        let lf =
            laneFrame
                { style with
                    MarginBottom = style.MarginBottom + stripH }
                spec
                names
                values

        let stripBox: ChartGeometry.Box =
            { X0 = style.MarginRight
              Y0 = style.Height - stripH - 2.0
              X1 = style.Width - style.MarginRight
              Y1 = style.Height - 2.0 }

        let _, legendShapes, trunc, _ =
            promotedLegend style (Some ChartLegendPosition.Top) stripBox items

        lf, legendShapes, trunc, ChartLegendPosition.Bottom
    else
        let baseTop =
            style.MarginTop
            + (match spec.Subtitle with
               | Some _ -> TextMetrics.lineHeight style.SubtitleFontSize style.TextLineHeightFactor
               | None -> 0.0)

        let lf =
            laneFrame
                { style with
                    MarginTop = style.MarginTop + stripH }
                spec
                names
                values

        let stripBox: ChartGeometry.Box =
            { X0 = style.MarginRight
              Y0 = r2 baseTop
              X1 = style.Width - style.MarginRight
              Y1 = r2 (baseTop + stripH) }

        let _, legendShapes, trunc, _ =
            promotedLegend style (Some ChartLegendPosition.Top) stripBox items

        lf, legendShapes, trunc, ChartLegendPosition.Top

let private lowerDumbbell<'Msg>
    (style: ChartStyle)
    (spec: ChartSpec<'Msg>)
    (rows: Row list)
    (read: ChartMarks.PairedRows)
    : Lowered =
    let firstField = List.head spec.YFields
    let secondField = Option.defaultValue "" spec.Series2
    let pairs = List.toArray read.Rows
    let rowArray = List.toArray rows
    let wantsValue = spec.DataLabels = Some ChartDataLabels.Ends
    let withheldRows = pairs |> Array.filter _.Withheld |> Array.length

    let values =
        [ for p in pairs do
              if not p.Withheld then
                  match p.First with
                  | Some v -> yield v
                  | None -> ()

                  match p.Second with
                  | Some v -> yield v
                  | None -> ()

                  match p.Interval with
                  | Some(lo, hi) ->
                      yield lo
                      yield hi
                  | None -> () ]

    let frame, legendShapes, truncLegend, legendPos =
        laneFrameWithPromotedLegend
            style
            spec
            (pairs |> Array.map _.Name)
            values
            [ PromotedSwatch.Dot(colourFor style 0), firstField
              PromotedSwatch.Dot(colourFor style 1), secondField ]

    let words = frame.ValueAxis.TipValueText
    let along = frame.Plot.YScale
    let cFirst = colourFor style 0
    let cSecond = colourFor style 1
    let dotR = 4.5
    let marks = ResizeArray<Shape>()
    let directLabels = ResizeArray<Shape>()
    let readoutMarks = ResizeArray<ChartReadoutMark>()
    let mutable suppressedLabels = 0
    let fs = style.DataLabelFontSize

    for i in 0 .. pairs.Length - 1 do
        let p = pairs.[i]
        let centre = frame.Plot.CentreX i
        let fact = factOf spec.FactField rowArray.[p.Row]
        let id1 = markOf [ firstField; p.Name ]
        let id2 = markOf [ secondField; p.Name ]

        if p.Withheld then
            let shape, rMark = withheldLane style frame id1 p.Name centre
            marks.Add shape
            readoutMarks.Add rMark
        else
            match p.Interval with
            | Some(lo, hi) ->
                let yLo, yHi = along lo, along hi
                let cap = 3.5
                let whiskerPaint = styleStrokeInk style 0.45 1.25
                marks.Add(Shape.Line(r2 centre, yLo, r2 centre, yHi, whiskerPaint))
                marks.Add(Shape.Line(r2 (centre - cap), yLo, r2 (centre + cap), yLo, whiskerPaint))
                marks.Add(Shape.Line(r2 (centre - cap), yHi, r2 (centre + cap), yHi, whiskerPaint))
            | None -> ()

            match p.First, p.Second with
            | Some v1, Some v2 ->
                let y1, y2 = along v1, along v2
                let delta = signedWords words (v2 - v1)
                marks.Add(Shape.Line(r2 centre, y1, r2 centre, y2, styleStrokeInk style 0.55 2.5))

                marks.Add(
                    Shape.Circle(
                        r2 centre,
                        y1,
                        dotR,
                        { (styleFill cFirst
                           |> withTip (
                               firstField
                               + tipSeparator
                               + p.Name
                               + tipSeparator
                               + words v1
                               + " (gap "
                               + delta
                               + ")"
                           )
                           |> withFact fact) with
                            MarkId = Some id1 }
                    )
                )

                marks.Add(
                    Shape.Circle(
                        r2 centre,
                        y2,
                        dotR,
                        { (styleFill cSecond
                           |> withTip (
                               secondField
                               + tipSeparator
                               + p.Name
                               + tipSeparator
                               + words v2
                               + " (gap "
                               + delta
                               + ")"
                           )
                           |> withFact fact) with
                            MarkId = Some id2 }
                    )
                )

                readoutMarks.Add(
                    laneMark
                        frame
                        id1
                        p.Name
                        [ firstField, words v1; secondField, words v2; "gap", delta ]
                        ChartReadoutState.Released
                        centre
                        (2.0 * dotR)
                        (y1 - dotR)
                        (y1 + dotR)
                )

                readoutMarks.Add(
                    laneMark
                        frame
                        id2
                        p.Name
                        [ secondField, words v2; firstField, words v1; "gap", delta ]
                        ChartReadoutState.Released
                        centre
                        (2.0 * dotR)
                        (y2 - dotR)
                        (y2 + dotR)
                )

                if wantsValue then
                    if abs (y2 - y1) >= 18.0 && frame.Plot.BandW >= 18.0 then
                        if frame.Horizontal then
                            let leftX, rightX = min y1 y2, max y1 y2
                            let leftV, rightV = (if y1 <= y2 then v1, v2 else v2, v1)

                            directLabels.Add(
                                Shape.Label(
                                    r2 (leftX - dotR - 4.0),
                                    r2 (centre + style.TickLabelBaselineDy),
                                    TextSource.Literal(words leftV),
                                    textStyle style None TextAnchor.End fs Emphasis.Normal
                                )
                            )

                            directLabels.Add(
                                Shape.Label(
                                    r2 (rightX + dotR + 4.0),
                                    r2 (centre + style.TickLabelBaselineDy),
                                    TextSource.Literal(words rightV),
                                    textStyle style None TextAnchor.Start fs Emphasis.Normal
                                )
                            )
                        else
                            let topY, botY = min y1 y2, max y1 y2
                            let topV, botV = (if y1 <= y2 then v1, v2 else v2, v1)

                            directLabels.Add(
                                Shape.Label(
                                    r2 centre,
                                    r2 (topY - dotR - 4.0),
                                    TextSource.Literal(words topV),
                                    textStyle style None TextAnchor.Middle fs Emphasis.Normal
                                )
                            )

                            directLabels.Add(
                                Shape.Label(
                                    r2 centre,
                                    r2 (botY + dotR + fs),
                                    TextSource.Literal(words botV),
                                    textStyle style None TextAnchor.Middle fs Emphasis.Normal
                                )
                            )
                    else
                        suppressedLabels <- suppressedLabels + 2
            | _ -> ()

    let completePairs =
        [ for p in pairs do
              if not p.Withheld then
                  match p.First, p.Second with
                  | Some v1, Some v2 -> yield p.Name, v1, v2
                  | _ -> () ]

    let clauses =
        [ yield
              sprintf
                  "%s comparing %s and %s by %s"
                  (summaryKindWords spec.Kind false [||])
                  (said firstField)
                  (said secondField)
                  (said spec.XField)
          yield counted pairs.Length "category" "categories"
          yield! scaleClauses "Value axis" spec.YScale
          match completePairs with
          | [] -> yield "No paired values"
          | _ ->
              let widestName, w1, w2 =
                  completePairs |> List.maxBy (fun (_, v1, v2) -> abs (v2 - v1))

              yield
                  sprintf
                      "Widest gap %s, %s (%s to %s)"
                      (said widestName)
                      (signedWords words (w2 - w1))
                      (words w1)
                      (words w2)
          if read.Incomplete > 0 then
              yield counted read.Incomplete "incomplete row" "incomplete rows"
          yield! withheldClause (withheldRows * 2) ]

    laid
        style
        spec
        clauses
        (paintedOver frame (List.ofSeq marks) @ List.ofSeq directLabels @ legendShapes)
        (fun () ->
            let baseM = frame.Measure()

            { baseM with
                TruncatedLegendLabels = truncLegend
                SuppressedDataLabels = suppressedLabels
                LegendPlacement = legendPos })
        (fun () -> readoutMarks.ToArray())

let private lowerWaterfall<'Msg>
    (style: ChartStyle)
    (spec: ChartSpec<'Msg>)
    (rows: Row list)
    (read: ChartMarks.WaterfallBars)
    : Lowered =
    let valueField = List.head spec.YFields
    let bars = List.toArray read.Bars
    let rowArray = List.toArray rows
    let wantsValue = spec.DataLabels = Some ChartDataLabels.Ends
    let withheldCount = bars |> Array.filter _.Withheld |> Array.length

    let values =
        0.0
        :: [ for b in bars do
                 if not b.Withheld && b.Value.IsSome then
                     yield b.From
                     yield b.To ]

    let frame, legendShapes, truncLegend, legendPos =
        laneFrameWithPromotedLegend
            style
            spec
            (bars |> Array.map _.Name)
            values
            [ PromotedSwatch.Fill(colourFor style 0), "Total"
              PromotedSwatch.Fill(colourFor style 3), "Increase"
              PromotedSwatch.Fill(colourFor style 5), "Decrease" ]

    let words = frame.ValueAxis.TipValueText
    let along = frame.Plot.YScale
    let half = frame.Thickness / 2.0
    let cTotal = colourFor style 0
    let cPos = colourFor style 3
    let cNeg = colourFor style 5
    let connectors = ResizeArray<Shape>()
    let barShapes = ResizeArray<Shape>()
    let labelShapes = ResizeArray<Shape>()
    let readoutMarks = ResizeArray<ChartReadoutMark>()
    let mutable suppressedLabels = 0
    let fs = style.DataLabelFontSize

    let roleWord (k: WaterfallStepKind) =
        match k with
        | WaterfallStepKind.Start -> "Start"
        | WaterfallStepKind.Delta -> "Delta"
        | WaterfallStepKind.Subtotal -> "Subtotal"
        | WaterfallStepKind.Total -> "Total"

    for i in 0 .. bars.Length - 1 do
        let b = bars.[i]
        let centre = frame.Plot.CentreX i
        let id = markOf [ valueField; b.Name ]
        let fact = factOf spec.FactField rowArray.[b.Row]

        if i + 1 < bars.Length then
            let next = bars.[i + 1]

            if not b.Withheld && b.Value.IsSome && not next.Withheld && next.Value.IsSome then
                let yBridge = along b.To
                let nextCentre = frame.Plot.CentreX(i + 1)

                connectors.Add(
                    Shape.Line(
                        r2 (centre + half),
                        yBridge,
                        r2 (nextCentre - half),
                        yBridge,
                        { styleStrokeInk style style.AxisOpacity 1.0 with
                            StrokeDash = Some [ 3.0; 2.0 ] }
                    )
                )

        if b.Withheld then
            let shape, rMark = withheldLane style frame id b.Name centre
            barShapes.Add shape
            readoutMarks.Add rMark
        else
            match b.Value with
            | Some v ->
                let yA, yB = along b.From, along b.To
                let top = min yA yB
                let tall = max LeastDrawn (r2 (abs (yB - yA)))

                let colour, valWords =
                    match b.Kind with
                    | WaterfallStepKind.Start
                    | WaterfallStepKind.Subtotal
                    | WaterfallStepKind.Total -> cTotal, words v
                    | WaterfallStepKind.Delta -> (if v >= 0.0 then cPos else cNeg), signedWords words v

                let tip = roleWord b.Kind + tipSeparator + b.Name + tipSeparator + valWords

                barShapes.Add(
                    Shape.Rectangle(
                        r2 (centre - half),
                        top,
                        frame.Thickness,
                        tall,
                        None,
                        { (styleFill colour |> withTip tip |> withFact fact) with
                            MarkId = Some id }
                    )
                )

                readoutMarks.Add(
                    laneMark
                        frame
                        id
                        b.Name
                        [ valueField, valWords; "role", roleWord b.Kind ]
                        ChartReadoutState.Released
                        centre
                        frame.Thickness
                        yA
                        yB
                )

                if wantsValue then
                    if TextMetrics.width fs valWords <= frame.Plot.BandW - 2.0 then
                        let ly =
                            if b.Kind = WaterfallStepKind.Delta && v < 0.0 then
                                r2 (top + tall + fs)
                            else
                                r2 (top - 4.0)

                        labelShapes.Add(
                            Shape.Label(
                                r2 centre,
                                ly,
                                TextSource.Literal valWords,
                                textStyle style None TextAnchor.Middle fs Emphasis.Normal
                            )
                        )
                    else
                        suppressedLabels <- suppressedLabels + 1
            | None -> ()

    let releasedBars = bars |> Array.filter (fun b -> not b.Withheld && b.Value.IsSome)

    let clauses =
        [ yield sprintf "%s of %s by %s" (summaryKindWords spec.Kind false [||]) (said valueField) (said spec.XField)
          yield counted bars.Length "step" "steps"
          if releasedBars.Length = 0 then
              yield "No values"
          else
              let firstB = releasedBars.[0]
              let lastB = releasedBars.[releasedBars.Length - 1]

              yield
                  sprintf
                      "From %s (%s) to %s (%s)"
                      (said firstB.Name)
                      (words firstB.To)
                      (said lastB.Name)
                      (words lastB.To)
          if read.Incomplete > 0 then
              yield counted read.Incomplete "incomplete step" "incomplete steps"
          yield! withheldClause withheldCount ]

    laid
        style
        spec
        clauses
        (paintedOver frame (List.ofSeq connectors @ List.ofSeq barShapes)
         @ List.ofSeq labelShapes
         @ legendShapes)
        (fun () ->
            let baseM = frame.Measure()

            { baseM with
                TruncatedLegendLabels = truncLegend
                SuppressedDataLabels = suppressedLabels
                LegendPlacement = legendPos })
        (fun () -> readoutMarks.ToArray())

let private lowerSlope<'Msg>
    (style: ChartStyle)
    (spec: ChartSpec<'Msg>)
    (rows: Row list)
    (read: ChartMarks.PairedRows)
    : Lowered =
    let p1Field = List.head spec.YFields
    let p2Field = Option.defaultValue "" spec.Series2
    let pairs = List.toArray read.Rows
    let rowArray = List.toArray rows
    let withheldRows = pairs |> Array.filter _.Withheld |> Array.length

    let values =
        [ for p in pairs do
              if not p.Withheld then
                  match p.First with
                  | Some v -> yield v
                  | None -> ()

                  match p.Second with
                  | Some v -> yield v
                  | None -> ()

                  match p.Interval with
                  | Some(lo, hi) ->
                      yield lo
                      yield hi
                  | None -> () ]

    let frame =
        plainFrame
            style
            spec.Title
            spec.Subtitle
            [ if values.IsEmpty then
                  yield "no values"
              yield! withheldClause (withheldRows * 2) ]

    let box, legendShapes, truncLegend, legendPos =
        promotedLegend
            style
            spec.LegendPosition
            frame.Box
            [ PromotedSwatch.Fill(colourFor style 0), "Increase (mover)"
              PromotedSwatch.Fill(colourFor style 1), "Decrease (mover)"
              PromotedSwatch.Fill style.Ink, "Within threshold" ]

    let dLo, dHi =
        if values.IsEmpty then
            0.0, 1.0
        else
            List.min values, List.max values

    let vAxis =
        axisOver style spec.ValueFormat false spec.YScale (ValueScale.domain style.TargetTickCount spec.YScale dLo dHi)

    let words = vAxis.TipValueText
    let tickFs = style.TickFontSize
    let tickLh = TextMetrics.lineHeight tickFs style.TextLineHeightFactor
    let headerH = r2 (tickLh + 6.0)
    let footH = if spec.XTitle.IsSome then r2 (tickLh + 6.0) else 4.0

    let tickLabels = vAxis.Ticks |> List.map (fun t -> t, vAxis.YTickText t)

    let tickW =
        match tickLabels with
        | [] -> 24.0
        | _ -> tickLabels |> List.map (snd >> TextMetrics.width tickFs) |> List.max

    let yTitleW = if spec.YTitle.IsSome then r2 (tickLh + 6.0) else 0.0
    let axisLeft = r2 (box.X0 + yTitleW + tickW + 8.0)
    let wingW = r2 (min 124.0 (max 44.0 ((box.X1 - axisLeft) * 0.24)))
    let spineX1 = r2 (axisLeft + wingW)
    let spineX2 = r2 (max (spineX1 + 40.0) (box.X1 - wingW))
    let plotY0 = r2 (box.Y0 + headerH)
    let plotY1 = r2 (max (plotY0 + 24.0) (box.Y1 - footH))
    let plotH = plotY1 - plotY0

    let pLo = vAxis.Place vAxis.NiceLo
    let pHi = vAxis.Place vAxis.NiceHi
    let pSpan = if abs (pHi - pLo) < 1e-12 then 1.0 else pHi - pLo

    let yAt (v: float) : float =
        r2 (plotY1 - (vAxis.Place v - pLo) / pSpan * plotH)

    let chromeShapes =
        [ for (t, lbl) in tickLabels do
              let y = yAt t

              yield Shape.Line(spineX1, y, spineX2, y, styleStrokeInk style style.GridOpacity style.GridStrokeWidth)

              yield
                  Shape.Label(
                      r2 (axisLeft - 4.0),
                      r2 (y + style.TickLabelBaselineDy),
                      TextSource.Literal lbl,
                      textStyle style (Some style.LabelOpacity) TextAnchor.End tickFs Emphasis.Normal
                  )
          yield
              Shape.Line(spineX1, plotY0, spineX1, plotY1, styleStrokeInk style style.AxisOpacity style.AxisStrokeWidth)
          yield
              Shape.Line(spineX2, plotY0, spineX2, plotY1, styleStrokeInk style style.AxisOpacity style.AxisStrokeWidth)
          yield
              Shape.Label(
                  spineX1,
                  r2 (plotY0 - 6.0),
                  TextSource.Literal(TextMetrics.truncateToWidth tickFs (wingW * 1.4) p1Field),
                  textStyle style None TextAnchor.Middle tickFs Emphasis.Loud
              )
          yield
              Shape.Label(
                  spineX2,
                  r2 (plotY0 - 6.0),
                  TextSource.Literal(TextMetrics.truncateToWidth tickFs (wingW * 1.4) p2Field),
                  textStyle style None TextAnchor.Middle tickFs Emphasis.Loud
              )
          match spec.YTitle with
          | Some yt ->
              yield
                  Shape.Label(
                      r2 box.X0,
                      r2 (plotY0 - 6.0),
                      boundText tickFs (spineX1 - box.X0 - 12.0) yt,
                      textStyle style (Some style.LabelOpacity) TextAnchor.Start tickFs Emphasis.Normal
                  )
          | None -> ()
          match spec.XTitle with
          | Some xt ->
              yield
                  Shape.Label(
                      r2 ((spineX1 + spineX2) / 2.0),
                      r2 (box.Y1 - 2.0),
                      boundText tickFs (spineX2 - spineX1 + 2.0 * wingW) xt,
                      textStyle style (Some style.LabelOpacity) TextAnchor.Middle tickFs Emphasis.Normal
                  )
          | None -> () ]

    let complete =
        [ for p in pairs do
              if not p.Withheld then
                  match p.First, p.Second with
                  | Some v1, Some v2 -> yield p, v1, v2, abs (v2 - v1)
                  | _ -> () ]

    let maxAbs =
        match complete with
        | [] -> 0.0
        | xs -> xs |> List.map (fun (_, _, _, d) -> d) |> List.max

    let isMover (d: float) : bool =
        match spec.MoverThreshold with
        | Some t -> d >= t && (t > 0.0 || d > 0.0)
        | None -> maxAbs > 0.0 && 2.0 * d >= maxAbs

    let nonMoverShapes = ResizeArray<Shape>()
    let moverShapes = ResizeArray<Shape>()
    let labelShapes = ResizeArray<Shape>()
    let readoutMarks = ResizeArray<ChartReadoutMark>()
    let mutable suppressedLabels = 0
    let mutable moverCount = 0
    let cUp = colourFor style 0
    let cDown = colourFor style 1
    let fs = style.DataLabelFontSize
    let lh = TextMetrics.lineHeight fs style.TextLineHeightFactor
    let placedLeft = ResizeArray<float>()
    let placedRight = ResizeArray<float>()

    for p in pairs do
        if p.Withheld then
            readoutMarks.Add
                { MarkId = markOf [ p1Field; p.Name ]
                  Title = p.Name
                  Lines = [| p1Field, withheldWord; p2Field, withheldWord |]
                  State = ChartReadoutState.Withheld
                  X0 = spineX1
                  Y0 = plotY0
                  X1 = spineX2
                  Y1 = plotY1
                  Ribbon = None
                  Rings = [||] }
        else
            match p.First, p.Second with
            | Some v1, Some v2 ->
                let d = abs (v2 - v1)
                let mover = isMover d
                let y1, y2 = yAt v1, yAt v2
                let delta = signedWords words (v2 - v1)
                let id1 = markOf [ p1Field; p.Name ]
                let id2 = markOf [ p2Field; p.Name ]
                let fact = factOf spec.FactField rowArray.[p.Row]

                let tip1 =
                    p1Field + tipSeparator + p.Name + tipSeparator + words v1 + " (" + delta + ")"

                let tip2 =
                    p2Field + tipSeparator + p.Name + tipSeparator + words v2 + " (" + delta + ")"

                if mover then
                    moverCount <- moverCount + 1
                    let col = if v2 >= v1 then cUp else cDown
                    let r = 3.5

                    match p.Interval with
                    | Some(lo, hi) ->
                        let yLo, yHi = yAt lo, yAt hi
                        let wPaint = styleStrokeInk style 0.45 1.25
                        moverShapes.Add(Shape.Line(spineX2, yLo, spineX2, yHi, wPaint))
                        moverShapes.Add(Shape.Line(r2 (spineX2 - 3.0), yLo, r2 (spineX2 + 3.0), yLo, wPaint))
                        moverShapes.Add(Shape.Line(r2 (spineX2 - 3.0), yHi, r2 (spineX2 + 3.0), yHi, wPaint))
                    | None -> ()

                    moverShapes.Add(Shape.Line(spineX1, y1, spineX2, y2, styleStroke col 2.25))

                    moverShapes.Add(
                        Shape.Circle(
                            spineX1,
                            y1,
                            r,
                            { (styleFill col |> withTip tip1 |> withFact fact) with
                                MarkId = Some id1 }
                        )
                    )

                    moverShapes.Add(
                        Shape.Circle(
                            spineX2,
                            y2,
                            r,
                            { (styleFill col |> withTip tip2 |> withFact fact) with
                                MarkId = Some id2 }
                        )
                    )

                    readoutMarks.Add
                        { MarkId = id1
                          Title = p.Name
                          Lines = [| p1Field, words v1; p2Field, words v2; "change", delta |]
                          State = ChartReadoutState.Released
                          X0 = r2 (spineX1 - r)
                          Y0 = r2 (y1 - r)
                          X1 = r2 (spineX1 + r)
                          Y1 = r2 (y1 + r)
                          Ribbon = None
                          Rings = [||] }

                    readoutMarks.Add
                        { MarkId = id2
                          Title = p.Name
                          Lines = [| p2Field, words v2; p1Field, words v1; "change", delta |]
                          State = ChartReadoutState.Released
                          X0 = r2 (spineX2 - r)
                          Y0 = r2 (y2 - r)
                          X1 = r2 (spineX2 + r)
                          Y1 = r2 (y2 + r)
                          Ribbon = None
                          Rings = [||] }
                else
                    let r = 2.5
                    let mutedDot = styleFillOpacity style.Ink 0.45
                    nonMoverShapes.Add(Shape.Line(spineX1, y1, spineX2, y2, styleStrokeInk style 0.32 1.25))

                    nonMoverShapes.Add(
                        Shape.Circle(
                            spineX1,
                            y1,
                            r,
                            { (mutedDot |> withTip tip1 |> withFact fact) with
                                MarkId = Some id1 }
                        )
                    )

                    nonMoverShapes.Add(
                        Shape.Circle(
                            spineX2,
                            y2,
                            r,
                            { (mutedDot |> withTip tip2 |> withFact fact) with
                                MarkId = Some id2 }
                        )
                    )

                    readoutMarks.Add
                        { MarkId = id1
                          Title = p.Name
                          Lines = [| p1Field, words v1; p2Field, words v2; "change", delta |]
                          State = ChartReadoutState.Released
                          X0 = r2 (spineX1 - r)
                          Y0 = r2 (y1 - r)
                          X1 = r2 (spineX1 + r)
                          Y1 = r2 (y1 + r)
                          Ribbon = None
                          Rings = [||] }

                    readoutMarks.Add
                        { MarkId = id2
                          Title = p.Name
                          Lines = [| p2Field, words v2; p1Field, words v1; "change", delta |]
                          State = ChartReadoutState.Released
                          X0 = r2 (spineX2 - r)
                          Y0 = r2 (y2 - r)
                          X1 = r2 (spineX2 + r)
                          Y1 = r2 (y2 + r)
                          Ribbon = None
                          Rings = [||] }
            | _ -> ()

    // Collision-gated endpoint labels for movers (and all entities when DataLabels = Ends),
    // ordered by largest absolute movement first so top movers always claim their labels.
    let wantsAllLabels = spec.DataLabels = Some ChartDataLabels.Ends

    let labelCandidates =
        complete
        |> List.filter (fun (_, _, _, d) -> wantsAllLabels || isMover d)
        |> List.sortWith (fun (_, _, _, dA) (_, _, _, dB) -> compare dB dA)

    let leftBudget = max 20.0 (wingW - 10.0)
    let rightBudget = max 20.0 (wingW - 10.0)

    for (p, v1, v2, _) in labelCandidates do
        let y1, y2 = yAt v1, yAt v2

        if placedLeft |> Seq.forall (fun py -> abs (py - y1) >= lh) then
            placedLeft.Add y1
            let txt1 = TextMetrics.truncateToWidth fs leftBudget (p.Name + " " + words v1)

            labelShapes.Add(
                Shape.Label(
                    r2 (spineX1 - 8.0),
                    r2 (y1 + style.TickLabelBaselineDy),
                    TextSource.Literal txt1,
                    textStyle style None TextAnchor.End fs Emphasis.Normal
                )
            )
        else
            suppressedLabels <- suppressedLabels + 1

        if placedRight |> Seq.forall (fun py -> abs (py - y2) >= lh) then
            placedRight.Add y2
            let txt2 = TextMetrics.truncateToWidth fs rightBudget (words v2 + " " + p.Name)

            labelShapes.Add(
                Shape.Label(
                    r2 (spineX2 + 8.0),
                    r2 (y2 + style.TickLabelBaselineDy),
                    TextSource.Literal txt2,
                    textStyle style None TextAnchor.Start fs Emphasis.Normal
                )
            )
        else
            suppressedLabels <- suppressedLabels + 1

    let clauses =
        [ yield
              sprintf
                  "%s from %s to %s by %s"
                  (summaryKindWords spec.Kind false [||])
                  (said p1Field)
                  (said p2Field)
                  (said spec.XField)
          yield sprintf "%s, %s" (counted pairs.Length "entity" "entities") (counted moverCount "mover" "movers")
          yield! scaleClauses "Value axis" spec.YScale
          match complete with
          | [] -> yield "No paired values"
          | _ ->
              let topP, t1, t2, _ = complete |> List.maxBy (fun (_, _, _, d) -> d)

              yield
                  sprintf
                      "Largest move %s, %s (%s to %s)"
                      (said topP.Name)
                      (signedWords words (t2 - t1))
                      (words t1)
                      (words t2)
          if read.Incomplete > 0 then
              yield counted read.Incomplete "incomplete row" "incomplete rows"
          yield! withheldClause (withheldRows * 2) ]

    laid
        style
        spec
        clauses
        (chromeShapes
         @ List.ofSeq nonMoverShapes
         @ List.ofSeq moverShapes
         @ List.ofSeq labelShapes
         @ legendShapes
         @ frame.Note
         @ frame.Titles)
        (fun () ->
            { unmeasured with
                TruncatedLegendLabels = truncLegend
                SuppressedDataLabels = suppressedLabels
                LegendPlacement = legendPos
                PlotUnits = max 0.0 (spineX2 - spineX1) * max 0.0 plotH })
        (fun () -> readoutMarks.ToArray())

let private lowerCorrespondenceMap<'Msg>
    (style: ChartStyle)
    (spec: ChartSpec<'Msg>)
    (rows: Row list)
    (read: ChartMarks.BiplotPoints)
    : Lowered =
    let dim1Field = spec.XField
    let dim2Field = List.head spec.YFields
    let rowField = Option.defaultValue "" spec.RowField
    let colField = Option.defaultValue "" spec.ColumnField
    let points = List.toArray read.Points
    let rowArray = List.toArray rows
    let words = exactValueText spec.ValueFormat
    let withheldCount = points |> Array.filter _.Withheld |> Array.length

    let placedPoints =
        [ for p in points do
              if not p.Withheld then
                  match p.X, p.Y with
                  | Some x, Some y -> yield p, x, y
                  | _ -> () ]

    let frame =
        plainFrame
            style
            spec.Title
            spec.Subtitle
            [ if placedPoints.IsEmpty then
                  yield "no coordinates"
              yield! withheldClause withheldCount ]

    let box, legendShapes, truncLegend, legendPos =
        promotedLegend
            style
            spec.LegendPosition
            frame.Box
            [ PromotedSwatch.Dot(colourFor style 0), rowField
              PromotedSwatch.HollowSquare(colourFor style 1), colField ]

    let xs = 0.0 :: (placedPoints |> List.map (fun (_, x, _) -> x))
    let ys = 0.0 :: (placedPoints |> List.map (fun (_, _, y) -> y))

    let xLo, xHi, _, xTicks =
        niceDomain style.TargetTickCount (List.min xs) (List.max xs)

    let yLo, yHi, _, yTicks =
        niceDomain style.TargetTickCount (List.min ys) (List.max ys)

    let tickFs = style.TickFontSize
    let tickLh = TextMetrics.lineHeight tickFs style.TextLineHeightFactor
    let yTickTexts = yTicks |> List.map (fun t -> t, exactValueText None t)
    let xTickTexts = xTicks |> List.map (fun t -> t, exactValueText None t)

    let yTickW =
        match yTickTexts with
        | [] -> 24.0
        | _ -> yTickTexts |> List.map (snd >> TextMetrics.width tickFs) |> List.max

    let availX0 = r2 (box.X0 + yTickW + 10.0)
    let availX1 = r2 (box.X1 - 6.0)
    let availY0 = r2 (box.Y0 + tickLh + 4.0)
    let availY1 = r2 (box.Y1 - 2.0 * tickLh - 8.0)
    let availW = max 24.0 (availX1 - availX0)
    let availH = max 24.0 (availY1 - availY0)

    // Symmetric equal-unit scaling: 1 unit on Dimension 1 == 1 unit on Dimension 2 in screen space.
    let spanX = max 1e-9 (xHi - xLo)
    let spanY = max 1e-9 (yHi - yLo)
    let unitScale = min (availW / spanX) (availH / spanY)
    let plotW = r2 (spanX * unitScale)
    let plotH = r2 (spanY * unitScale)
    let px0 = r2 (availX0 + (availW - plotW) / 2.0)
    let px1 = r2 (px0 + plotW)
    let py0 = r2 (availY0 + (availH - plotH) / 2.0)
    let py1 = r2 (py0 + plotH)

    let mapX (x: float) : float = r2 (px0 + (x - xLo) * unitScale)
    let mapY (y: float) : float = r2 (py1 - (y - yLo) * unitScale)

    let xSuffix, ySuffix =
        match spec.Inertia with
        | Some [ s1; s2 ] -> sprintf " (%s)" (shareWords s1), sprintf " (%s)" (shareWords s2)
        | _ -> "", ""

    let xTitleSource = axisTitleOf spec.XTitle dim1Field
    let yTitleSource = axisTitleOf spec.YTitle dim2Field

    let chromeShapes =
        [ for (t, lbl) in xTickTexts do
              let sx = mapX t

              yield Shape.Line(sx, py0, sx, py1, styleStrokeInk style style.GridOpacity style.GridStrokeWidth)

              yield
                  Shape.Label(
                      sx,
                      r2 (py1 + tickLh),
                      TextSource.Literal lbl,
                      textStyle style (Some style.LabelOpacity) TextAnchor.Middle tickFs Emphasis.Normal
                  )
          for (t, lbl) in yTickTexts do
              let sy = mapY t

              yield Shape.Line(px0, sy, px1, sy, styleStrokeInk style style.GridOpacity style.GridStrokeWidth)

              yield
                  Shape.Label(
                      r2 (px0 - 6.0),
                      r2 (sy + style.TickLabelBaselineDy),
                      TextSource.Literal lbl,
                      textStyle style (Some style.LabelOpacity) TextAnchor.End tickFs Emphasis.Normal
                  )
          yield
              Shape.Rectangle(
                  px0,
                  py0,
                  plotW,
                  plotH,
                  None,
                  { styleStrokeInk style style.AxisOpacity style.AxisStrokeWidth with
                      Fill = Some(Binding.Static(Some "none")) }
              )
          if xLo <= 0.0 && 0.0 <= xHi then
              let ox = mapX 0.0

              yield
                  Shape.Line(
                      ox,
                      py0,
                      ox,
                      py1,
                      { styleStrokeInk style style.AxisOpacity 1.0 with
                          StrokeDash = Some [ 4.0; 3.0 ] }
                  )
          if yLo <= 0.0 && 0.0 <= yHi then
              let oy = mapY 0.0

              yield
                  Shape.Line(
                      px0,
                      oy,
                      px1,
                      oy,
                      { styleStrokeInk style style.AxisOpacity 1.0 with
                          StrokeDash = Some [ 4.0; 3.0 ] }
                  )
          match xTitleSource with
          | Some xt ->
              yield
                  Shape.Label(
                      r2 ((px0 + px1) / 2.0),
                      r2 (py1 + 2.0 * tickLh + 2.0),
                      boundTextWith tickFs plotW xSuffix xt,
                      textStyle style (Some style.LabelOpacity) TextAnchor.Middle tickFs Emphasis.Normal
                  )
          | None -> ()
          match yTitleSource with
          | Some yt ->
              yield
                  Shape.Label(
                      px0,
                      r2 (py0 - 6.0),
                      boundTextWith tickFs plotW ySuffix yt,
                      textStyle style (Some style.LabelOpacity) TextAnchor.Start tickFs Emphasis.Normal
                  )
          | None -> () ]

    let ringShapes =
        if spec.PathField.IsNone then
            []
        else
            let ringVertices =
                placedPoints
                |> List.choose (fun (p, x, y) -> p.PathOrder |> Option.map (fun ord -> ord, x, y))
                |> List.sortWith (fun (a, _, _) (b, _, _) -> compare a b)

            if ringVertices.Length >= 3 then
                let poly =
                    (ringVertices @ [ List.head ringVertices ])
                    |> List.map (fun (_, x, y) -> dp (mapX x) (mapY y))

                [ Shape.Polyline(
                      poly,
                      { styleStrokeInk style 0.45 1.25 with
                          Fill = Some(Binding.Static(Some "none"))
                          StrokeDash = Some [ 4.0; 3.0 ] }
                  ) ]
            else
                []

    let entities = placedPoints |> List.filter (fun (p, _, _) -> p.Label <> "")

    let cRow = colourFor style 0
    let cCol = colourFor style 1
    let markerShapes = ResizeArray<Shape>()
    let labelShapes = ResizeArray<Shape>()
    let readoutMarks = ResizeArray<ChartReadoutMark>()
    let occupied = ResizeArray<ChartGeometry.Box>()
    let mutable suppressedLabels = 0
    let fs = style.DataLabelFontSize
    let lh = TextMetrics.lineHeight fs style.TextLineHeightFactor

    let overlaps (a: ChartGeometry.Box) (b: ChartGeometry.Box) : bool =
        a.X0 < b.X1 && a.X1 > b.X0 && a.Y0 < b.Y1 && a.Y1 > b.Y0

    // Reserve marker boxes first so labels never sit on top of neighbouring points.
    for (p, x, y) in entities do
        let sx, sy = mapX x, mapY y

        occupied.Add(
            { X0 = sx - 5.0
              Y0 = sy - 5.0
              X1 = sx + 5.0
              Y1 = sy + 5.0 }
            : ChartGeometry.Box
        )

        let roleField = if p.IsColumn then colField else rowField
        let id = markOf [ roleField; p.Label ]
        let fact = factOf spec.FactField rowArray.[p.Row]
        let coordsText = "(" + words x + ", " + words y + ")"
        let tip = roleField + tipSeparator + p.Label + tipSeparator + coordsText

        if p.IsColumn then
            markerShapes.Add(
                Shape.Rectangle(
                    r2 (sx - 3.5),
                    r2 (sy - 3.5),
                    7.0,
                    7.0,
                    None,
                    { (styleStroke cCol 1.75 |> withTip tip |> withFact fact) with
                        Fill = Some(Binding.Static(Some "none"))
                        MarkId = Some id }
                )
            )
        else
            markerShapes.Add(
                Shape.Circle(
                    sx,
                    sy,
                    4.0,
                    { (styleFill cRow |> withTip tip |> withFact fact) with
                        MarkId = Some id }
                )
            )

        readoutMarks.Add
            { MarkId = id
              Title = p.Label
              Lines = [| "role", roleField; dim1Field, words x; dim2Field, words y |]
              State = ChartReadoutState.Released
              X0 = r2 (sx - 4.0)
              Y0 = r2 (sy - 4.0)
              X1 = r2 (sx + 4.0)
              Y1 = r2 (sy + 4.0)
              Ribbon = None
              Rings = [||] }

    for p in points do
        if p.Withheld && p.Label <> "" then
            let roleField = if p.IsColumn then colField else rowField

            readoutMarks.Add
                { MarkId = markOf [ roleField; p.Label ]
                  Title = p.Label
                  Lines = [| "role", roleField; "", withheldWord |]
                  State = ChartReadoutState.Withheld
                  X0 = px0
                  Y0 = py0
                  X1 = px1
                  Y1 = py1
                  Ribbon = None
                  Rings = [||] }

    for (p, x, y) in entities do
        let sx, sy = mapX x, mapY y
        let shown = TextMetrics.truncateToWidth fs (max 24.0 (plotW * 0.42)) p.Label
        let tw = TextMetrics.width fs shown

        let candidates =
            [ r2 (sx + 6.5),
              r2 (sy + style.TickLabelBaselineDy),
              TextAnchor.Start,
              ({ X0 = sx + 6.5
                 Y0 = sy - lh * 0.5
                 X1 = sx + 6.5 + tw
                 Y1 = sy + lh * 0.5 }
              : ChartGeometry.Box)
              r2 (sx - 6.5),
              r2 (sy + style.TickLabelBaselineDy),
              TextAnchor.End,
              ({ X0 = sx - 6.5 - tw
                 Y0 = sy - lh * 0.5
                 X1 = sx - 6.5
                 Y1 = sy + lh * 0.5 }
              : ChartGeometry.Box)
              sx,
              r2 (sy - 6.5),
              TextAnchor.Middle,
              ({ X0 = sx - tw * 0.5
                 Y0 = sy - 6.5 - lh * 0.8
                 X1 = sx + tw * 0.5
                 Y1 = sy - 6.5 + lh * 0.2 }
              : ChartGeometry.Box)
              sx,
              r2 (sy + lh + 2.0),
              TextAnchor.Middle,
              ({ X0 = sx - tw * 0.5
                 Y0 = sy + 4.0
                 X1 = sx + tw * 0.5
                 Y1 = sy + 4.0 + lh }
              : ChartGeometry.Box) ]

        let chosen =
            candidates
            |> List.tryFind (fun (_, _, _, b) ->
                b.X0 >= px0 - 2.0
                && b.X1 <= px1 + 2.0
                && b.Y0 >= py0 - 2.0
                && b.Y1 <= py1 + 2.0
                && occupied |> Seq.forall (fun o -> not (overlaps b o)))

        match chosen with
        | Some(lx, ly, anchor, b) ->
            occupied.Add b

            labelShapes.Add(
                Shape.Label(lx, ly, TextSource.Literal shown, textStyle style None anchor fs Emphasis.Normal)
            )
        | None -> suppressedLabels <- suppressedLabels + 1

    let rowCount =
        entities |> List.filter (fun (p, _, _) -> not p.IsColumn) |> List.length

    let colCount = entities |> List.filter (fun (p, _, _) -> p.IsColumn) |> List.length

    let clauses =
        [ yield sprintf "%s of %s and %s" (summaryKindWords spec.Kind false [||]) (said rowField) (said colField)
          yield
              sprintf
                  "%s and %s"
                  (counted rowCount "row entity" "row entities")
                  (counted colCount "column entity" "column entities")
          match spec.Inertia with
          | Some [ s1; s2 ] ->
              yield sprintf "Inertia %s and %s (%s total)" (shareWords s1) (shareWords s2) (shareWords (s1 + s2))
          | _ -> ()
          if entities.IsEmpty then
              yield "No placed entities"
          yield! withheldClause withheldCount ]

    laid
        style
        spec
        clauses
        (chromeShapes
         @ ringShapes
         @ List.ofSeq markerShapes
         @ List.ofSeq labelShapes
         @ legendShapes
         @ frame.Note
         @ frame.Titles)
        (fun () ->
            { unmeasured with
                TruncatedLegendLabels = truncLegend
                SuppressedDataLabels = suppressedLabels
                LegendPlacement = legendPos
                PlotUnits = max 0.0 plotW * max 0.0 plotH })
        (fun () -> readoutMarks.ToArray())

/// What the rows of one of the kinds `ChartMarks` reads hold, read once.
[<RequireQualifiedAccess>]
type private MarkRows =
    | Boxes of ChartMarks.Lanes<ChartMarks.Group>
    | Spans of ChartMarks.Lanes<ChartMarks.Lane>
    | Tiles of ChartMarks.Tiles
    | Flows of ChartMarks.Flows
    | Regions of ChartMarks.Places
    | Fan of ChartMarks.FanSlices
    | Funnel of ChartMarks.FunnelStages
    | Dumbbells of ChartMarks.PairedRows
    | Waterfall of ChartMarks.WaterfallBars
    | Slopes of ChartMarks.PairedRows
    | Biplot of ChartMarks.BiplotPoints

/// The rows of one of those kinds, in drawing order, as what the kind draws, or what is
/// wrong with them.
let private markRows<'Msg> (spec: ChartSpec<'Msg>) (rows: Row list) : Result<MarkRows, string> =
    let problem =
        ChartMarks.fieldProblem spec
        |> Option.orElseWith (fun () -> ChartMarks.regionProblem spec)
        |> Option.orElseWith (fun () -> ChartMarks.promotedSpecProblem spec |> Option.map snd)

    match problem, spec.Kind with
    | Some problem, _ -> Error problem
    | None, ChartKind.Choropleth -> ChartMarks.places spec rows |> Result.map MarkRows.Regions
    | None, ChartKind.BoxPlot -> ChartMarks.groups spec rows |> Result.map MarkRows.Boxes
    | None, ChartKind.RangeBar -> ChartMarks.lanes spec rows |> Result.map MarkRows.Spans
    | None, ChartKind.Treemap -> ChartMarks.tiles spec rows |> Result.map MarkRows.Tiles
    | None, ChartKind.Fan -> ChartMarks.fanSlices spec rows |> Result.map MarkRows.Fan
    | None, ChartKind.NestedFunnel -> ChartMarks.funnelStages spec rows |> Result.map MarkRows.Funnel
    | None, ChartKind.Dumbbell -> ChartMarks.dumbbells spec rows |> Result.map MarkRows.Dumbbells
    | None, ChartKind.Waterfall -> ChartMarks.waterfallSteps spec rows |> Result.map MarkRows.Waterfall
    | None, ChartKind.Slope -> ChartMarks.slopes spec rows |> Result.map MarkRows.Slopes
    | None, ChartKind.CorrespondenceMap -> ChartMarks.correspondencePoints spec rows |> Result.map MarkRows.Biplot
    | None, _ -> ChartMarks.flows spec rows |> Result.map MarkRows.Flows

let private lowerMarks<'Msg> (style: ChartStyle) (spec: ChartSpec<'Msg>) (rows: Row list) (read: MarkRows) : Lowered =
    match read with
    | MarkRows.Boxes groups -> lowerBoxes style spec rows groups
    | MarkRows.Spans lanes -> lowerSpans style spec rows lanes
    | MarkRows.Tiles tiles -> lowerTiles style spec rows tiles
    | MarkRows.Flows flows -> lowerFlows style spec rows flows
    | MarkRows.Regions places -> lowerRegions style spec rows places
    | MarkRows.Fan slices -> lowerFan style spec rows slices
    | MarkRows.Funnel stages -> lowerNestedFunnel style spec rows stages
    | MarkRows.Dumbbells pairs -> lowerDumbbell style spec rows pairs
    | MarkRows.Waterfall bars -> lowerWaterfall style spec rows bars
    | MarkRows.Slopes pairs -> lowerSlope style spec rows pairs
    | MarkRows.Biplot points -> lowerCorrespondenceMap style spec rows points

/// The drawing a refused lowering produces (Phase 790) under an explicit style:
/// the style's canvas, no shapes, and the refusal as the a11y `<desc>` — bounded
/// output that says why it is empty rather than a blank picture that does not.
let refusalDrawingWithStyle<'Msg> (style: ChartStyle) (spec: ChartSpec<'Msg>) (refusal: ChartRefusal) : DrawingSpec =
    let words = describeRefusal refusal
    onCanvas style spec.Title (Some words) (refusalShapes style spec.Title words)

/// The refusal drawing under the shipped default style.
let refusalDrawing<'Msg> (spec: ChartSpec<'Msg>) (refusal: ChartRefusal) : DrawingSpec =
    refusalDrawingWithStyle ChartStyle.defaults spec refusal

/// What the cost caps admitted (Phase 790): the spec with its series resolved
/// and the rows read, or a heatmap's rows with the cell grid its cap was
/// measured on. The drawing and the data table (Phase 2776) are both built from
/// it, so a chart whose rows or series the caps refuse offers neither. Phase 3130 (D95):
/// what is wrong with rows that were read is `refusalOf`'s, and refuses the drawing alone,
/// for the values are as good to read as they ever were.
[<RequireQualifiedAccess>]
type private Admitted<'Msg> =
    | Series of ChartSpec<'Msg> * Row list
    | Heatmap of ChartSpec<'Msg> * Row list * HeatmapGrid
    /// Phase 3130 (D95) — a kind read by `ChartMarks`: its rows in drawing order, and what
    /// they hold or what is wrong with them, read when first asked for.
    | Marks of ChartSpec<'Msg> * Row list * Lazy<Result<MarkRows, string>>

/// Phase 3059 — every field a chart's lowering, data table and export read off a
/// row: the x field, the series, the withheld flag and every column a channel names
/// (`ChartColumns.channels`). A heatmap's row and value fields are its series.
let private plottedFields<'Msg> (spec: ChartSpec<'Msg>) : string list =
    [ yield spec.XField
      yield! spec.YFields
      yield! Option.toList spec.WithheldField
      yield! ChartColumns.channels spec |> List.map _.Column ]

/// Apply the cost caps. The row source is read at most
/// `MaxPointsPerSeries + 1` deep, so an over-budget — or unbounded — sequence is
/// never materialised.
///
/// Phase 3059 — rows read off a table (`BindingResolver.tableOfRows`) are read off
/// its COLUMNS: the count is the table's, a derived chart's series are read off
/// the column types (`BindingResolver.numericColumnsOf`, in O(columns)), and the
/// rows the chart keeps hold its plotted fields alone (`plottedFields`), each cell
/// read as the full row reads it. Nothing the lowering reads differs, so the
/// drawing, the table and the export are the bytes the full rows give.
let private admit<'Msg>
    (limits: ChartLimits)
    (spec: ChartSpec<'Msg>)
    (rows: Row seq)
    : Result<Admitted<'Msg>, ChartRefusal> =
    let table = BindingResolver.tableOfRows rows
    let spec = statedSeries spec |> appliedMembers

    // The source read no deeper than the cap reads it, on first use: a table's
    // count, or the listed rows and their count.
    let observed =
        lazy
            (match table with
             | Some t ->
                 let count = Fuaran.Core.Table.rowCount t

                 (if limits.MaxPointsPerSeries = System.Int32.MaxValue then
                      count
                  else
                      min count (limits.MaxPointsPerSeries + 1)),
                 None
             | None ->
                 let capped =
                     if limits.MaxPointsPerSeries = System.Int32.MaxValue then
                         rows |> Seq.toList
                     else
                         rows |> Seq.truncate (limits.MaxPointsPerSeries + 1) |> Seq.toList

                 List.length capped, Some capped)

    let underCap () =
        let count = fst (observed.Force())

        if count > limits.MaxPointsPerSeries then
            Error(TooManyPoints(count, limits.MaxPointsPerSeries))
        else
            Ok()

    // The rows `spec` reads, under the point cap: a table's are read for its
    // plotted fields, so a derived chart's are read once its series are known.
    let rowsFor (spec: ChartSpec<'Msg>) : Row list =
        match snd (observed.Force()), table with
        | Some capped, _ -> capped
        | None, Some t -> BindingResolver.rowsOfTableFor (plottedFields spec) t
        | None, None -> []

    let capRows () =
        underCap () |> Result.map (fun () -> rowsFor spec)

    // A bin's end says where a value stands, as `xField` does; it is not a series.
    let derived (fields: string list) : string list =
        fields |> List.filter (fun field -> Some field <> spec.BinEndField)

    let capSeries (fields: string list) =
        let seriesCount = List.length fields

        if seriesCount > limits.MaxSeries then
            Error(TooManySeries(seriesCount, limits.MaxSeries))
        else
            Ok fields

    match spec.Kind, spec.YFields with
    | ChartKind.Heatmap, _ ->
        capRows ()
        |> Result.map (fun capped -> Admitted.Heatmap(spec, capped, heatmapGrid spec capped))
    | kind, _ when ChartMarks.isOne kind ->
        capRows ()
        |> Result.map (fun capped ->
            let drawn = sortedRows spec capped

            Admitted.Marks(
                spec,
                drawn,
                // What is wrong is said of the rows as they came, as the validator
                // reads them.
                lazy
                    (match ChartMarks.problem spec capped with
                     | Some problem -> Error problem
                     | None -> markRows spec drawn)
            ))
    // Phase 2568 — derived series are counted only once the rows are read, so the
    // point cap is applied first; a table with more numeric columns than
    // `MaxSeries` is the same typed refusal an authored list that long is, never a
    // truncation to the first `MaxSeries` columns.
    // Phase 2976 — the order is read off the source before it is capped: the
    // capped copy is a plain list.
    | _, [] when spec.Series.IsNone ->
        match table with
        | Some t ->
            // The point cap first, as below; the rows are read once the series are.
            underCap ()
            |> Result.bind (fun () ->
                capSeries (derived (derivedSeriesFieldsOfTable (BindingResolver.statedColumns rows) spec.XField t)))
            |> Result.map (fun fields ->
                let spec = { spec with YFields = fields }
                Admitted.Series(spec, rowsFor spec))
        | None ->
            capRows ()
            |> Result.bind (fun capped ->
                capSeries (derived (derivedSeriesFieldsIn (BindingResolver.statedColumns rows) spec.XField capped))
                |> Result.map (fun fields -> Admitted.Series({ spec with YFields = fields }, capped)))
    | _, authored ->
        capSeries authored
        |> Result.bind (fun _ -> capRows ())
        |> Result.map (fun capped -> Admitted.Series(spec, capped))

/// Why a chart whose rows were read is not drawn, or `None` where it is: the first of the
/// rules its picture depends on that its rows break. A withheld value is neither read nor
/// counted.
let private refusalOf<'Msg> (limits: ChartLimits) (admitted: Admitted<'Msg>) : ChartRefusal option =
    let released (spec: ChartSpec<'Msg>) (rows: Row list) : Row list =
        rows |> List.filter (isWithheldRow spec.WithheldField >> not)

    // Phase 2843 (D86) — each facet panel replicates the whole frame, so the panel count is
    // held to its own cap, refused and never truncated.
    let facets (spec: ChartSpec<'Msg>) (rows: Row list) =
        facetApplies spec
        |> Option.map (fun field -> facetKeysOf field rows |> List.length)
        |> Option.filter (fun count -> count > limits.MaxFacets)
        |> Option.map (fun count -> TooManyFacets(count, limits.MaxFacets))

    let bins (spec: ChartSpec<'Msg>) (rows: Row list) =
        if spec.Kind <> ChartKind.Histogram then
            None
        else
            match spec.YFields with
            | [ _ ] ->
                rows
                |> List.map (binBounds spec)
                |> ChartBins.firstProblem
                |> Option.map (fun (at, problem) -> BadBin(at + 1, List.length rows, problem))
            | fields -> Some(TooManySeries(List.length fields, 1))

    let instants (spec: ChartSpec<'Msg>) (rows: Row list) =
        if drawsTimeAxis spec && spec.XScale = Some ChartXScale.Instant then
            match
                rows
                |> List.map (fun r -> BindingResolver.projectRowFieldString r spec.XField)
                |> List.filter (ChartColumns.timePlace spec >> Option.isNone)
            with
            | [] -> None
            | first :: _ as unplaced -> Some(NotAnInstant(clampText summaryMaxNameChars first, List.length unplaced))
        else
            None

    // Phase 3126 (D90) — a share of a total is read off values that add up to it, so a
    // chart of shares holding a negative value is refused, never drawn.
    let shares (spec: ChartSpec<'Msg>) (rows: Row list) =
        let plotted = plottedSeries spec

        if normalizedApplies spec plotted then
            let negatives =
                plotted
                |> Array.filter _.Stacked
                |> Array.sumBy (fun s ->
                    released spec rows
                    |> List.filter (fun r -> presentValueOf r s.Field |> Option.exists (fun v -> v < 0.0))
                    |> List.length)

            if negatives > 0 then
                Some(NegativeShares negatives)
            else
                None
        else
            None

    // Phase 3127 (D91) — a value its axis has no place for refuses the chart by name: a
    // point left out would be a gap that says nothing, and one drawn at the foot of the
    // plot would be a lie.
    let onLogarithm (spec: ChartSpec<'Msg>) (held: (string * Row * Format option * float) list) =
        match held |> List.filter (fun (_, _, _, v) -> v <= 0.0) with
        | [] -> None
        | (series, row, format, v) :: _ as unplaced ->
            Some(
                NonPositiveOnLog(
                    clampText summaryMaxNameChars series,
                    clampText summaryMaxNameChars (BindingResolver.projectRowFieldString row spec.XField),
                    exactValueText format v,
                    List.length unplaced
                )
            )

    let logarithms (spec: ChartSpec<'Msg>) (rows: Row list) =
        onLogarithm
            spec
            [ for s in plottedSeries spec do
                  let scale, format =
                      if s.Secondary then
                          spec.Y2Scale, spec.Y2Format
                      else
                          spec.YScale, spec.ValueFormat

                  if scale = Some ChartYScale.Log10 then
                      let fields =
                          s.Field
                          :: (match s.Interval with
                              | Some iv -> [ iv.Low; iv.High ]
                              | None -> [])

                      for r in released spec rows do
                          for field in fields do
                              match presentValueOf r field with
                              | Some v -> yield s.Words, r, format, v
                              | None -> () ]

    match admitted with
    | Admitted.Series(spec, rows) ->
        [ facets; bins; instants; shares; logarithms ]
        |> List.tryPick (fun rule -> rule spec rows)
    // Phase 2655 — a heatmap's work is its CELL GRID (every column × every row, present or
    // not), which the row cap alone does not bound: n distinct x keys and n distinct row
    // keys from n rows draw n² cells. The grid is held to the same Phase-790
    // `MaxPointsPerSeries` budget — a heatmap is one value series whose points are its
    // cells — and refused with the same typed case.
    | Admitted.Heatmap(_, _, grid) ->
        let cells = grid.XKeys.Length * grid.RowKeys.Length

        if cells > limits.MaxPointsPerSeries then
            Some(TooManyPoints(cells, limits.MaxPointsPerSeries))
        else
            None
    | Admitted.Marks(spec, rows, read) ->
        let logCheck () =
            if spec.YScale = Some ChartYScale.Log10 then
                ChartMarks.axisNumbers spec rows
                |> List.map (fun (field, row, v) -> field, row, spec.ValueFormat, v)
                |> onLogarithm spec
            else
                None

        match read.Force() with
        | Error problem -> Some(MarkShape problem)
        | Ok(MarkRows.Flows flows) ->
            let count = List.length flows.Flows
            let nodes = ChartMarks.nodesOf flows.Flows |> Array.length

            if count > limits.MaxFlows then
                Some(TooManyFlows(count, limits.MaxFlows))
            elif nodes > limits.MaxFlowNodes then
                Some(TooManyFlowNodes(nodes, limits.MaxFlowNodes))
            else
                None
        | Ok(MarkRows.Fan fan) when fan.Slices.Length * 2 > limits.MaxFanWedges ->
            Some(TooManyFanWedges(fan.Slices.Length * 2, limits.MaxFanWedges))
        | Ok(MarkRows.Funnel funnel) when funnel.Stages.Length > limits.MaxFunnelStages ->
            Some(TooManyFunnelStages(funnel.Stages.Length, limits.MaxFunnelStages))
        | Ok(MarkRows.Waterfall wf) when wf.Bars.Length > limits.MaxWaterfallSteps ->
            Some(TooManyWaterfallSteps(wf.Bars.Length, limits.MaxWaterfallSteps))
        | Ok(MarkRows.Dumbbells pairs | MarkRows.Slopes pairs) when pairs.Rows.Length > limits.MaxPairedEntities ->
            Some(TooManyPairedEntities(pairs.Rows.Length, limits.MaxPairedEntities))
        | Ok(MarkRows.Biplot bp) when bp.Points.Length > limits.MaxCorrespondencePoints ->
            Some(TooManyCorrespondencePoints(bp.Points.Length, limits.MaxCorrespondencePoints))
        | Ok _ -> logCheck ()

/// Phase 3059 — an admitted chart READ ONCE: a series chart's spec as admitted and
/// with its layout neutralised, its rows in drawing order and the series read off
/// them (`readRows`); a heatmap's rows and cell grid. No style enters it, so every
/// layout's drawing, the data table and the export are built from one reading.
/// The table reads the series fields the layout leaves alone (it neutralises
/// annotations only), so the series read under the layout serve it too.
[<RequireQualifiedAccess>]
type private Read<'Msg> =
    | Series of admitted: ChartSpec<'Msg> * layout: ChartSpec<'Msg> * sorted: Row list * data: SeriesData
    | Heatmap of ChartSpec<'Msg> * Row list * HeatmapGrid
    | Marks of ChartSpec<'Msg> * Row list * Lazy<Result<MarkRows, string>>

let private readAdmitted<'Msg> (admitted: Admitted<'Msg>) : Read<'Msg> =
    match admitted with
    | Admitted.Heatmap(spec, rows, grid) -> Read.Heatmap(spec, rows, grid)
    | Admitted.Marks(spec, rows, read) -> Read.Marks(spec, rows, read)
    | Admitted.Series(spec, rows) ->
        let layout, sorted, data = readRows [] [] spec rows
        Read.Series(spec, layout, sorted, data)

/// A reading as a reader has it: the same rows, read without the muted series, and — Phase
/// 3129 (D94) — with each value a handle holds in place of the cell or the line it moves,
/// so the marks, their words, the readout and the table all say it.
///
/// The rows keep the order their own values gave them, and the axes keep the extent of the
/// chart at rest, which reaches both ends of every handle: nothing but the moved value moves
/// under a drag.
let private viewedRead<'Msg> (view: ChartView) (read: Read<'Msg>) : Read<'Msg> =
    match read with
    | Read.Marks _
    | Read.Heatmap _ -> read
    | Read.Series(spec, layout, sorted, data) ->
        let rest =
            if List.isEmpty view.Muted then
                data
            else
                seriesData view.Muted data.Named layout sorted

        let held =
            view.Held
            |> List.filter (fun (i, _) -> data.Handles |> Array.exists (fun h -> h.Index = i))

        if List.isEmpty held then
            Read.Series(spec, layout, sorted, rest)
        else
            let points =
                [ for h in data.Handles do
                      match h.Point, List.tryFind (fst >> (=) h.Index) held with
                      | Some at, Some(_, v) -> yield at, v
                      | _ -> () ]

            /// The columns of an interval about a moved value, where no series draws them.
            let about (j: int) : string list =
                data.Plotted.[j].Interval
                |> Option.map (fun ends -> [ ends.Low; ends.High ])
                |> Option.defaultValue []
                |> List.filter (fun column -> data.Plotted |> Array.forall (fun s -> s.Field <> column))

            let rows =
                if List.isEmpty points then
                    sorted
                else
                    sorted
                    |> List.mapi (fun i row ->
                        points
                        |> List.fold
                            (fun row ((j, at), v) ->
                                if at = i then
                                    about j
                                    |> List.fold (fun row column -> Map.remove column row) row
                                    |> Map.add data.Plotted.[j].Field (v :> obj)
                                else
                                    row)
                            row)

            let layout = layoutSpec spec |> withHandleLines held
            let moved = seriesData view.Muted data.Named layout rows

            // A low and a high measured about the value that was there say nothing of the
            // one that is, and neither does the fact it was drawn from.
            let without (cells: 'a option array array) : 'a option array array =
                cells
                |> Array.mapi (fun j column ->
                    if points |> List.exists (fun ((series, _), _) -> series = j) then
                        column
                        |> Array.mapi (fun i cell ->
                            if points |> List.exists (fun (at, _) -> at = (j, i)) then
                                None
                            else
                                cell)
                    else
                        column)

            Read.Series(
                spec,
                layout,
                rows,
                { moved with
                    DataMin = rest.DataMin
                    DataMax = rest.DataMax
                    RightExtent = rest.RightExtent
                    Intervals = without moved.Intervals
                    Facts = without moved.Facts
                    Handles =
                        rest.Handles
                        |> Array.map (fun h ->
                            match List.tryFind (fst >> (=) h.Index) held with
                            | Some(_, v) -> { h with Now = v }
                            | None -> h) }
            )

/// The lowering of a chart read once, under `style`, over a window of its x axis.
let private lowerRead<'Msg> (window: ChartWindow option) (style: ChartStyle) (read: Read<'Msg>) : Lowered =
    match read with
    | Read.Heatmap(spec, _, grid) -> lowerHeatmap style spec grid
    | Read.Marks(spec, rows, read) ->
        match read.Force() with
        | Ok held -> lowerMarks style spec rows held
        | Error problem -> invalidOp ("a refused chart is not lowered: it " + problem)
    | Read.Series(spec, layout, sorted, data) ->
        match facetApplies layout with
        | Some field -> lowerFaceted style layout field sorted data
        | None ->
            let window = window |> Option.filter (fun _ -> (ChartColumns.noWindow spec).IsNone)

            lowerSortedWith window None (layoutClausesOf spec None) style layout sorted data

/// The reading of a chart that is drawn, or why it is not.
let private admitDrawn<'Msg>
    (limits: ChartLimits)
    (spec: ChartSpec<'Msg>)
    (rows: Row seq)
    : Result<Read<'Msg>, ChartRefusal> =
    admit limits spec rows
    |> Result.bind (fun admitted ->
        match refusalOf limits admitted with
        | Some refusal -> Error refusal
        | None -> Ok(readAdmitted admitted))

/// Lower under explicit cost caps AND an explicit style (Phase 885), refusing
/// rather than doing unbounded work (Phase 790). The two parameters compose:
/// `ChartLimits` bounds the WORK, `ChartStyle` chooses the APPEARANCE, and
/// neither is a `ChartSpec` wire field. The row source is read at most
/// `MaxPointsPerSeries + 1` deep, so an over-budget — or unbounded — sequence is
/// never materialised.
let tryLowerWithStyle<'Msg>
    (limits: ChartLimits)
    (style: ChartStyle)
    (spec: ChartSpec<'Msg>)
    (rows: Row seq)
    : Result<DrawingSpec, ChartRefusal> =
    admitDrawn limits spec rows
    |> Result.map (fun read -> (lowerRead None style read).Drawing)

/// `tryLowerWithStyle`, and what that lowering measured of its own legibility
/// (Phase 3124, D88): the same drawing, byte for byte, from the same one pass.
/// A chart the caps refuse has no layout, so it answers with the refusal.
let tryLowerWithDiagnostics<'Msg>
    (limits: ChartLimits)
    (style: ChartStyle)
    (spec: ChartSpec<'Msg>)
    (rows: Row seq)
    : Result<DrawingSpec * ChartLayoutDiagnostics, ChartRefusal> =
    admitDrawn limits spec rows
    |> Result.map (fun read ->
        let lowered = lowerRead None style read
        lowered.Drawing, ChartLayoutDiagnostics(style, lowered.Measure()))

/// Lower under explicit cost caps and the shipped default style, refusing rather
/// than doing unbounded work (Phase 790).
let tryLowerWith<'Msg>
    (limits: ChartLimits)
    (spec: ChartSpec<'Msg>)
    (rows: Row seq)
    : Result<DrawingSpec, ChartRefusal> =
    tryLowerWithStyle limits ChartStyle.defaults spec rows

/// Lower under the shipped default caps, surfacing a refusal typed.
let tryLower<'Msg> (spec: ChartSpec<'Msg>) (rows: Row seq) : Result<DrawingSpec, ChartRefusal> =
    tryLowerWith ChartLimits.defaults spec rows

/// Lower under explicit caps AND an explicit style (Phase 885); a refusal renders
/// as the bounded refusal drawing, on the style's own canvas.
let lowerWithStyle<'Msg>
    (limits: ChartLimits)
    (style: ChartStyle)
    (spec: ChartSpec<'Msg>)
    (rows: Row seq)
    : DrawingSpec =
    match tryLowerWithStyle limits style spec rows with
    | Ok drawing -> drawing
    | Error refusal -> refusalDrawingWithStyle style spec refusal

/// Lower under explicit caps and the shipped default style; a refusal renders as
/// the bounded refusal drawing.
let lowerWith<'Msg> (limits: ChartLimits) (spec: ChartSpec<'Msg>) (rows: Row seq) : DrawingSpec =
    lowerWithStyle limits ChartStyle.defaults spec rows

/// Lower a resolved `ChartSpec` + data rows to a canonical `DrawingSpec` under
/// the shipped default cost caps (`ChartLimits.defaults`) and the shipped default
/// style (`ChartStyle.defaults`) — the corpus-pinned form every conformant host
/// reproduces. An over-budget chart yields the refusal drawing; `tryLower` is the
/// typed form for a caller that wants to handle the refusal itself.
let lower<'Msg> (spec: ChartSpec<'Msg>) (rows: Row seq) : DrawingSpec =
    lowerWith ChartLimits.defaults spec rows

// ═══ The data-table alternative (Phase 2776) ════════════════════════════════
//
//  A lowered chart is an image to assistive technology: `role="img"` with a
//  title and a summary of at most 320 characters (Phases 921, 1494). The
//  summary is not the data. This is the data: beside the drawing, the lowering
//  yields the values its marks were drawn from as a table, and the renderers
//  offer it behind a "View as table" disclosure the drawing names in
//  `aria-details` (`ElementPlan.ChartTablePlan`).
//
//  WHAT A TABLE HOLDS, and it is a lowering rule like every other here, so
//  `chart-lowering/table-model/` pins it for every host:
//
//   * THE CAPTION is the chart's `Title`, carried unresolved (the text
//     contract's clause 1); a chart with no title gets a `Literal` minted from
//     its kind, "Bar chart data".
//   * THE COLUMNS are the fields the marks read, under their declared names:
//     the x field, then the facet field (Phase 2843), then each series in
//     order, then the interval's low and high
//     ends, the size and the path order when the kind reads them (the channels
//     of Phase 2654). A heatmap's are its x field, its row field and its value
//     field. A field that orders rows (`SortBy`) or withholds them is not
//     plotted, so it is not a column: its effect is the row order and the
//     "withheld" cells.
//   * THE ROWS are the rows the chart plotted, in the order the marks were
//     drawn (after `SortBy`), one per row; a heatmap's are one per cell, the
//     first row of an (x, row) pair, in data order, which is the pair the cell
//     draws.
//   * A CELL is the value's exact readout through the chart's declared
//     `ValueFormat` (`exactValueText`, the hover tip's text), the x cell as the
//     category axis projected it, a size or a path order as a plain number, a
//     withheld value as "withheld" and a missing one as an empty cell. Never a
//     zero for a value that is not there.
//   * THE COST CAPS APPLY, through the same admission the drawing passes: a
//     chart the caps refuse offers no table, nor does a chart with no rows,
//     which has no values to read; and a table longer than
//     `tableRowLimit` holds its first `tableRowLimit` rows and says how many
//     there were (`RowCount`).

/// The most rows a chart's data table holds: the bound grid's limit
/// (`ElementPlan.VisPlan.BoundGridRowLimit`), so the two tables a reader meets
/// are cut at the same place.
let tableRowLimit = ElementPlan.VisPlan.BoundGridRowLimit

/// The caption a table carries: the chart's title, or one minted from its kind.
let private tableCaption<'Msg> (spec: ChartSpec<'Msg>) (normalized: bool) (plotted: PlottedSeries array) : TextSource =
    spec.Title
    |> Option.defaultWith (fun () -> TextSource.Literal(summaryKindWords spec.Kind normalized plotted + " data"))

/// A value cell: "withheld", the exact readout, or empty when missing.
let private tableCell (fmt: Format option) (withheld: bool) (value: float option) : string =
    if withheld then
        withheldWord
    else
        match value with
        | Some v -> exactValueText fmt v
        | None -> ""

/// The table of a series chart (every kind but `Heatmap`), over the rows the
/// caps admitted, in drawing order, and the series read off them (`read`).
let private seriesTable<'Msg> (spec: ChartSpec<'Msg>) (rows: Row list) (data: SeriesData) : Accessibility.ChartTable =
    let withheld (i: int) = data.Withheld.[i]

    // Phase 3126 — each series in the words the chart calls it, its values as the
    // rows hold them (never a share of a total) in its own axis's format.
    let formatOf (j: int) =
        if data.Plotted.[j].Secondary then
            spec.Y2Format
        else
            spec.ValueFormat

    let series =
        [ for j in 0 .. data.M - 1 ->
              data.Plotted.[j].Words,
              data.Plotted.[j].Field,
              (fun i -> tableCell (formatOf j) (withheld i) data.Series.[j].[i]) ]

    let interval =
        [ for j in 0 .. data.M - 1 do
              match data.Plotted.[j].Interval with
              | Some iv ->
                  let ends = data.Intervals.[j]
                  yield iv.Low, (fun i -> tableCell (formatOf j) (withheld i) (ends.[i] |> Option.map fst))
                  yield iv.High, (fun i -> tableCell (formatOf j) (withheld i) (ends.[i] |> Option.map snd))
              | None -> () ]

    let size =
        match scatterChannel spec spec.SizeField with
        | Some f -> [ f, (fun i -> tableCell None (withheld i) data.Sizes.[i]) ]
        | None -> []

    // The path order is a position, read off a withheld row too (`seriesData`).
    let path =
        match scatterChannel spec spec.PathField with
        | Some f -> [ f, (fun i -> tableCell None false data.PathKeys.[i]) ]
        | None -> []

    // Phase 2843 (D86) — a faceted chart's facet column follows the x column:
    // it says which panel each row was drawn in.
    let facet =
        match facetApplies spec with
        | Some f ->
            let keys = rows |> List.map (facetKeyOf f) |> List.toArray
            [ f, (fun i -> keys.[i]) ]
        | None -> []

    // A histogram's row is a bin, so both its bounds lead (Phase 3127).
    let binEnd =
        match spec.BinEndField with
        | Some f ->
            let ends =
                rows
                |> List.map (fun r -> BindingResolver.projectRowFieldString r f)
                |> List.toArray

            [ f, (fun i -> ends.[i]) ]
        | None -> []

    let named = List.map (fun (field, cell) -> field, field, cell)

    let columns =
        named ((spec.XField, (fun i -> data.Categories.[i])) :: binEnd @ facet)
        @ series
        @ named (interval @ size @ path)

    let shown = min data.N tableRowLimit

    { Caption = tableCaption spec data.Normalized data.Plotted
      Columns = columns |> List.map (fun (header, _, _) -> header)
      Fields = columns |> List.map (fun (_, field, _) -> field)
      Rows = [ for i in 0 .. shown - 1 -> columns |> List.map (fun (_, _, cell) -> cell i) ]
      RowCount = data.N }

/// The table of a heatmap: one row per drawn cell, in data order.
let private heatmapTable<'Msg> (spec: ChartSpec<'Msg>) (rows: Row list) (grid: HeatmapGrid) : Accessibility.ChartTable =
    let xIndex = grid.XKeys |> Array.mapi (fun i k -> k, i) |> Map.ofArray
    let rowIndex = grid.RowKeys |> Array.mapi (fun j k -> k, j) |> Map.ofArray

    let cells =
        rows
        |> List.map (fun r ->
            BindingResolver.projectRowFieldString r spec.XField, BindingResolver.projectRowFieldString r grid.RowField)
        |> List.distinct
        |> List.map (fun (x, y) ->
            let at = xIndex.[x], rowIndex.[y]

            [ x
              y
              tableCell spec.ValueFormat (grid.Withheld.Contains at) (grid.Cells.TryFind at) ])

    { Caption = tableCaption spec false [||]
      Columns = [ spec.XField; grid.RowField; grid.ValueField ]
      Fields = [ spec.XField; grid.RowField; grid.ValueField ]
      Rows = List.truncate tableRowLimit cells
      RowCount = List.length cells }

/// The table of a kind read by `ChartMarks` (Phase 3130, D95): the document's own columns
/// in the order it names them, one row a row, in the order they are drawn.
let private marksTable<'Msg> (spec: ChartSpec<'Msg>) (rows: Row list) : Accessibility.ChartTable =
    let text (field: string) =
        field, (fun row -> BindingResolver.projectRowFieldString row field)

    /// A value: withheld with its row, and otherwise as the chart writes it.
    let value (field: string) =
        field,
        (fun row ->
            if ChartMarks.onTime spec && not (isWithheldRow spec.WithheldField row) then
                BindingResolver.projectRowFieldString row field
            else
                tableCell spec.ValueFormat (isWithheldRow spec.WithheldField row) (presentValueOf row field))

    let columns =
        List.map text (ChartMarks.namesOf spec)
        @ List.map value (ChartMarks.valuesOf spec)

    let headers = List.map fst columns

    { Caption = tableCaption spec false [||]
      Columns = headers
      Fields = headers
      Rows =
        rows
        |> List.truncate tableRowLimit
        |> List.map (fun row -> columns |> List.map (fun (_, cell) -> cell row))
      RowCount = List.length rows }

/// The table of a chart read once, or `None` when it has no rows.
let private tableOfRead<'Msg> (read: Read<'Msg>) : Accessibility.ChartTable option =
    match read with
    | Read.Series(_, _, [], _)
    | Read.Marks(_, [], _)
    | Read.Heatmap(_, [], _) -> None
    | Read.Marks(spec, rows, _) -> Some(marksTable spec rows)
    | Read.Series(spec, _, sorted, data) -> Some(seriesTable spec sorted data)
    | Read.Heatmap(spec, rows, grid) -> Some(heatmapTable spec rows grid)

/// The data-table alternative of a chart under explicit cost caps: the values
/// its marks are drawn from, or `None` when there are none to read, because the
/// caps refuse to read its rows or its series, or it has no rows. A chart that is
/// refused for what its rows hold still has its table (Phase 3130, D95).
let tableModelWith<'Msg>
    (limits: ChartLimits)
    (spec: ChartSpec<'Msg>)
    (rows: Row seq)
    : Accessibility.ChartTable option =
    admit limits spec rows
    |> Result.toOption
    |> Option.bind (readAdmitted >> tableOfRead)

/// The data-table alternative under the shipped default caps, the ones `lower`
/// draws under.
let tableModel<'Msg> (spec: ChartSpec<'Msg>) (rows: Row seq) : Accessibility.ChartTable option =
    tableModelWith ChartLimits.defaults spec rows

// ═══ One reading per chart per render (Phase 3059) ═══════════════════════════
//
//  A renderer draws a chart in each layout it offers (Phase 2777: the wide and
//  the compact, side by side, until it knows the width), offers its data table
//  (Phase 2776) and, when it is exportable, its file (Phase 2768). Each of those
//  read the rows afresh: the caps, the drawing order and the series, three or
//  four times a chart a render. A `StagedChart` is the ONE reading they share:
//  the caps applied and the rows read once, on first use, and each style's
//  drawing lowered once. What it answers is what `tryLowerWithStyle`,
//  `tableModelWith` and `sortedRows` answer over the same arguments, byte for
//  byte; only the number of times the rows are read differs.

/// A chart read once (`stageWith`): its spec and row source, the caps it was read
/// under, and what each reader of it asks for. The reading is pure, so it may be
/// held across renders for a source that has not moved (the client renderer's
/// `ChartLoweringMemo` does).
[<Sealed>]
type StagedChart<'Msg>
    internal
    (
        spec: ChartSpec<'Msg>,
        rows: Row seq,
        limits: ChartLimits,
        lower: ChartView -> ChartStyle -> Result<DrawingSpec * (unit -> ChartReadout option), ChartRefusal>,
        table: ChartView -> Accessibility.ChartTable option,
        drawnRows: ChartView -> Row list
    ) =
    let wholeTable = lazy (table ChartView.whole)
    let wholeRows = lazy (drawnRows ChartView.whole)

    /// What the table and the export change with: the values held, and nothing a reader
    /// only looks through.
    let heldAlone (view: ChartView) : ChartView =
        { ChartView.whole with
            Held = view.Held }

    let mutable lowered: (ChartView * ChartStyle * Result<DrawingSpec * Lazy<ChartReadout option>, ChartRefusal>) list =
        []

    let loweredUnder (view: ChartView) (style: ChartStyle) =
        match
            lowered
            |> List.tryFind (fun (v, s, _) -> obj.ReferenceEquals(s, style) && v = view)
        with
        | Some(_, _, held) -> held
        | None ->
            let held =
                lower view style
                |> Result.map (fun (drawing, readout) -> drawing, lazy (readout ()))

            // The whole chart is kept for good, and of the views a reader moves
            // through only the last few (Phase 3128).
            let whole, views = lowered |> List.partition (fun (v, _, _) -> v = ChartView.whole)
            lowered <- (view, style, held) :: whole @ List.truncate 3 views
            held

    /// The spec the chart was read for.
    member _.Spec = spec
    /// The row source, as it was handed over.
    member _.Rows = rows
    /// The cost caps it was read under.
    member _.Limits = limits

    /// The drawing under `style`, lowered from the one reading once per style
    /// (styles compared by identity): `tryLowerWithStyle limits style spec rows`.
    member this.Lower(style: ChartStyle) : Result<DrawingSpec, ChartRefusal> = this.LowerView(ChartView.whole, style)

    /// The drawing of a reader's view of the chart (Phase 3128, D92): its muted series
    /// left out and its x axis drawn over the window, by the same lowering.
    member _.LowerView(view: ChartView, style: ChartStyle) : Result<DrawingSpec, ChartRefusal> =
        loweredUnder view style |> Result.map fst

    /// What a client steps through on that drawing: `None` for a chart the caps
    /// refuse, and for one with neither an x axis nor series to mute.
    member _.Readout(view: ChartView, style: ChartStyle) : ChartReadout option =
        loweredUnder view style
        |> Result.toOption
        |> Option.bind (fun (_, readout) -> readout.Force())

    /// How many drawings it has lowered: one per style asked for.
    member _.Lowerings = List.length lowered

    /// The data table: `tableModelWith limits spec rows`.
    member _.Table = wholeTable.Force()

    /// The data table with the values a reader holds in place of the cells they moved
    /// (Phase 3129, D94).
    member _.TableOf(view: ChartView) : Accessibility.ChartTable option =
        if List.isEmpty view.Held then
            wholeTable.Force()
        else
            table (heldAlone view)

    /// The rows in drawing order, an export's records (`sortedRows`): empty for a
    /// chart whose rows or series the caps refuse to read.
    member _.DrawnRows = wholeRows.Force()

    /// The rows in drawing order with the values a reader holds in them.
    member _.DrawnRowsOf(view: ChartView) : Row list =
        if List.isEmpty view.Held then
            wholeRows.Force()
        else
            drawnRows (heldAlone view)

/// Read a chart once under explicit cost caps (Phase 3059). Nothing is read until
/// a drawing, the table or the drawn rows are first asked for.
let stageWith<'Msg> (limits: ChartLimits) (spec: ChartSpec<'Msg>) (rows: Row seq) : StagedChart<'Msg> =
    let admitted = lazy (admit limits spec rows)
    let read = lazy (admitted.Force() |> Result.map readAdmitted)

    let drawn =
        lazy
            (match admitted.Force() |> Result.map (refusalOf limits) with
             | Ok(Some refusal) -> Error refusal
             | _ -> read.Force())

    StagedChart(
        spec,
        rows,
        limits,
        (fun view style ->
            drawn.Force()
            |> Result.map (fun read ->
                let lowered = lowerRead view.Window style (viewedRead view read)
                lowered.Drawing, lowered.Readout)),
        (fun view -> read.Force() |> Result.toOption |> Option.bind (viewedRead view >> tableOfRead)),
        (fun view ->
            match read.Force() |> Result.map (viewedRead view) with
            | Ok(Read.Series(_, _, sorted, _)) -> sorted
            | Ok(Read.Heatmap(spec, rows, _)) -> sortedRows spec rows
            | Ok(Read.Marks(_, rows, _)) -> rows
            | Error _ -> [])
    )

/// Read a chart once under the shipped default caps, the ones `lower` draws under.
let stage<'Msg> (spec: ChartSpec<'Msg>) (rows: Row seq) : StagedChart<'Msg> =
    stageWith ChartLimits.defaults spec rows

/// A chart's source rows with the values its handles hold in the cells they move (Phase
/// 3129, D94), so that the row a click publishes is the one that was drawn.
let heldInRows<'Msg> (view: ChartView) (spec: ChartSpec<'Msg>) (rows: Row list) : Row list =
    let moved =
        [ for i, v in view.Held do
              match spec.Handles.[i].Moves with
              | ChartHandleMove.Point(_, _, field, x) when (ChartColumns.handleProblem spec i).IsNone ->
                  yield field, x, v
              | _ -> () ]

    if List.isEmpty moved then
        rows
    else
        moved
        |> List.fold
            (fun rows (field, x, v) ->
                match rowNamed spec rows x with
                | Some at ->
                    rows
                    |> List.mapi (fun i row ->
                        if i = at && (presentValueOf row field).IsSome then
                            Map.add field (v :> obj) row
                        else
                            row)
                | None -> rows)
            rows

/// The data table of a chart read once (`StagedChart.Table`).
let tableOfStaged<'Msg> (staged: StagedChart<'Msg>) : Accessibility.ChartTable option = staged.Table

/// The data table of a chart read once, in a reader's view of it (`StagedChart.TableOf`).
let tableOfStagedView<'Msg> (view: ChartView) (staged: StagedChart<'Msg>) : Accessibility.ChartTable option =
    staged.TableOf view

// ═══ Sparkline → Drawing lowering (Phase 1098) ═══════════════════════════════
//
//  Phase 644's D7, resolved PARTIALLY UNIFY: `Sparkline` keeps its `NodeKind`
//  and its wire `$type`; what retires is the per-host hand-written polyline.
//  This is D2 + D3 applied to the one geometry-bearing kind that predates them
//  — the same journey each `ChartKind` arm took through 533 / 636 / 637 / 638.
//
//  WHAT THIS IS NOT. It is not a chart. There is no `ChartSpec`, so there are no
//  axes, ticks, gridlines, legend, scale negotiation, palette or display unit,
//  and — stated because it is the one genuine thing option B held — no §4j
//  PROVENANCE STAMP: the stamp is minted over the canonical wire encoding of a
//  `ChartSpec`, and a `Sparkline` has none to hash. It gains the shared GEOMETRY
//  builder, not the provenance record. An export-oriented consumer that needs a
//  stamped trend line should author a `Chart`.
//
//  THE GEOMETRY IS THE SHIPPED ONE, PRESERVED EXACTLY. Every constant below is
//  what the pre-1098 renderers emitted, kept rather than re-derived: the 100×30
//  viewBox, `x = i/(n-1)·100` (a lone point centred at 50), `y = 30 −
//  (v−min)/range·28 − 1`, the `max − min < 1e-9` flat guard that places a
//  constant series on its own mid-line instead of dividing by zero, `stroke-
//  width` 1.5, and `currentColor` chrome (D8, Phase 536 — the mark inks from the
//  surface's own colour, so the container's `color` still drives it). The
//  coordinates round through the SAME round-half-up-to-2dp rule the chart
//  lowering uses (`r2`), which is what the hand-written `%.2f` was doing.
//
//  WHAT MOVES, deliberately. The MARKUP is now the shared builder's — a
//  `fuaran-drawing` root carrying `role="img"`, and a `fuaran-drawing-polyline`
//  child — rather than a bespoke `fuaran-sparkline` SVG. The renderers keep the
//  `fuaran-sparkline` class on the CONTAINER, which is where the sizing and the
//  inherited `color` live, so the hook `render-fidelity.json` names survives and
//  the picture is unchanged. `preserveAspectRatio="none"` is not carried and is
//  not needed: the container is exactly 100×30 and so is the viewBox, so the
//  default `xMidYMid meet` scales identically.
//
//  NON-FINITE VALUES are NOT special-cased here. They propagate through the
//  arithmetic exactly as they did in the hand-written builder, reach the wire as
//  the canonical `"NaN"` / `"Infinity"` string sentinels, and render as `0`
//  through `DrawingSvg.formatNum` — which is what every other geometry-bearing
//  kind already does with them. The `sparkline-lowering/nonfinite-sentinel`
//  golden pins the result, which is the point: the two recorded cross-host
//  decode divergences live in this input class, and a pinned contract is what
//  lets them be closed rather than argued about.
//
//  The `try` / total pair mirrors `tryLower` / `lower` above, for the same
//  reason: an empty or unresolved series has no polyline to draw, and each
//  renderer's declared fallback (the `fuaran-sparkline-empty` em-dash element)
//  is a HOST element rather than a `Shape`, so the lowering cannot express it.
//  `tryLowerSparkline` says "there is nothing to draw" in the type; the total
//  `lowerSparkline` is the convenience form and yields the empty canvas.

/// The sparkline canvas — 100 × 30 user units, the viewBox every host has
/// emitted since the kind shipped.
let sparklineViewBox: ViewBox =
    { MinX = 0.0
      MinY = 0.0
      Width = 100.0
      Height = 30.0 }

/// The shipped sparkline stroke width. Corpus-pinned by `sparkline-lowering/*`.
[<Literal>]
let sparklineStrokeWidth = 1.5

/// The vertical inset the shipped geometry keeps at each edge, so a peak or a
/// trough is not clipped by the stroke's own width.
[<Literal>]
let private sparklineInset = 1.0

/// The plotted height — the canvas less one inset at each edge.
[<Literal>]
let private sparklinePlotHeight = 28.0

/// The shipped flat-series guard: a range below this is treated as 1.0, which
/// places a constant series on its own mid-line rather than dividing by zero.
[<Literal>]
let private sparklineFlatEpsilon = 1e-9

/// Lower a resolved `Sparkline` series to the canonical `DrawingSpec` every
/// conformant host reproduces byte-for-byte — or `None` when there is nothing to
/// draw, which is the caller's cue to render its declared fallback element.
let tryLowerSparkline (_spec: SparklineSpec) (series: float list) : DrawingSpec option =
    // The null guard is load-bearing and belongs HERE, at the shared seam, not
    // repeated in each renderer arm. `Binding.Static None` resolves to
    // `Unchecked.defaultof<_>` — the slot's default representation, which for a
    // list is NULL rather than empty — so a host that hands a resolved-but-absent
    // series straight on would fault on the first pattern match. (The retired
    // hand-written arm had the same latent fault, reached through
    // `Seq.isEmpty null`; it survived only because the authoring default is a
    // sentinel `Query` that never resolves at all.) An absent series and an empty
    // one mean the same thing to a reader, so they take the same branch.
    if isNull (box series) || List.isEmpty series then
        None
    else
        let values = List.toArray series
        let n = values.Length
        let minV = Array.min values
        let maxV = Array.max values

        let range =
            if maxV - minV < sparklineFlatEpsilon then
                1.0
            else
                maxV - minV

        let points =
            values
            |> Array.mapi (fun i v ->
                let x = if n <= 1 then 50.0 else float i / float (n - 1) * 100.0

                let y =
                    sparklineViewBox.Height
                    - (v - minV) / range * sparklinePlotHeight
                    - sparklineInset

                dp (r2 x) (r2 y))
            |> Array.toList

        Some
            { ViewBox = sparklineViewBox
              Title = None
              Description = None
              Handles = []
              Manipulation = None
              Style = emptyStyle
              Shapes = [ Shape.Polyline(points, styleStroke "currentColor" sparklineStrokeWidth) ] }

/// The total form of `tryLowerSparkline`: an empty series lowers to the empty
/// canvas. A renderer wants `tryLowerSparkline` — the empty case is its fallback
/// element, not an empty drawing — but the lowering stays total for every other
/// caller, exactly as `lower` does beside `tryLower`.
let lowerSparkline (spec: SparklineSpec) (series: float list) : DrawingSpec =
    match tryLowerSparkline spec series with
    | Some drawing -> drawing
    | None ->
        { ViewBox = sparklineViewBox
          Title = None
          Description = None
          Handles = []
          Manipulation = None
          Style = emptyStyle
          Shapes = [] }

// ═══ Provenance stamp + self-describing SVG (Phase 643) ══════════════════════
//
// The chart-projection plan's D13, and the resolution of that plan's open
// question 2: the stamp and the recoverable spec live in the EMITTED SVG, never
// as `DrawingSpec` wire fields. `DrawingSpec` stays purely presentational and
// `ChartSpec` is untouched — this phase adds no wire vocabulary at all, which is
// what lets it be additive across every conformant host.
//
// ─── What the stamp COVERS ───────────────────────────────────────────────────
//
//   `specHash`         SHA-256 of the CANONICAL WIRE ENCODING of the `ChartSpec`
//                      — literally `Canonical.write Rendering.CrossHost (encodeNodeKindJson (Chart s))`,
//                      the same bytes the wire carries. Not a hash of the F#
//                      record, not of the lowered drawing: the artefact's claim
//                      is "this picture came from THIS spec", and the spec's
//                      identity on the wire is the only identity every host
//                      agrees on. Canonical-float discipline and Ordinal key
//                      ordering are INHERITED from `Canonical.write Rendering.CrossHost` rather than
//                      re-implemented here, so a stamp minted on .NET and one
//                      minted under Fable are the same string by construction.
//
//   `dataFingerprint`  SHA-256 over a tagged canonical document carrying BOTH
//                      the schema (the Ordinal-sorted union of column names) and
//                      the content (`Fuaran.UI.RowCodec.encodeRows` under `Canonical.write Rendering.CrossHost`).
//                      Two legs rather than one because they fail differently: a
//                      renamed column with identical values, and identical
//                      columns with changed values, are both changes a reader
//                      cares about, and a content hash alone conflates the first
//                      with no change at all when the rename is in a column the
//                      chart does not plot.
//
//   `loweringVersion`  A compile-time constant identifying the lowering that
//                      drew the picture. **Bump it in the same change-set as any
//                      `chart-lowering/*` golden regeneration** — that is the
//                      whole discipline, and it is what makes the stamp mean
//                      "this spec + this data + this geometry" rather than only
//                      the first two. A stamp with a stale version claims a
//                      picture that is no longer the one this code draws.
//
// ─── What the stamp does NOT claim ───────────────────────────────────────────
//
//   * **It is not a signature.** The artefact carries its own stamp, so a
//     matching `specHash` proves only that whoever wrote the SVG could compute
//     it — exactly the `CustomHash` distinction (Phase 783), and for the same
//     reason. Attestation is a HOST concern: a host running notarised attests
//     the stamp through its existing op-stream attestation seam. This phase
//     defines the record, never a signing surface.
//
//   * **It certifies the option document and the SVG, and nothing downstream.**
//     The claim is bounded to the first-party lowering: this `ChartSpec` and
//     this data, through this lowering version, deterministically produce these
//     SVG bytes. A third-party charting backend rendering the same spec produces
//     pixels this stamp says nothing about — which is why the record carries no
//     `backendId` field yet. When a backend seam ships, a backend's output is a
//     DIFFERENT artefact needing a different claim, not this one with a label
//     added.
//
//   * **The data leg is over the ENCODED payload.** A cell the row codec cannot
//     express as a scalar encodes as its `"<opaque>"` sentinel (the Phase 665
//     residual boundary), so two distinct unrepresentable values fingerprint
//     alike. The fingerprint covers what is RECOVERABLE, which is the honest
//     scope: it is the fingerprint of the artefact's data, not of a runtime
//     object graph the artefact never carried.
//
//   * **`opaque` is a real answer, not a failure.** A spec whose row source
//     cannot be resolved to a typed feed stamps `dataFingerprint = "opaque"`
//     rather than omitting the field or inventing a hash of nothing. A reader
//     can then tell "the data was not fingerprinted" from "the data
//     fingerprinted to this" — a distinction an absent field destroys.

/// The lowering's version identity, carried in every stamp. **Bump this in the
/// same change-set as any `chart-lowering/*` golden regeneration** — see the
/// section note above.
[<Literal>]
let loweringVersion = Fuaran.UI.Recipe.chartLoweringVersion

/// The `dataFingerprint` of a stamp whose data leg is not available — an honest
/// answer, never an omitted field. See the section note above.
[<Literal>]
let opaqueDataFingerprint = "opaque"

/// The `$type` tag of the embedded provenance document. Versioned in the name so
/// a later document shape is a different tag rather than a silent reinterpretation
/// of this one.
[<Literal>]
let provenanceDocumentType = "FuaranChartProvenanceV1"

/// A lowered chart's provenance record (chart-projection D13). Derived purely —
/// same spec + same rows + same lowering version ⇒ same stamp, on every host.
type ChartStamp =
    {
        /// `sha256:<hex>` over the canonical wire encoding of the `ChartSpec`.
        SpecHash: string
        /// `sha256:<hex>` over the schema + content of the typed row feed, or
        /// `opaqueDataFingerprint` when no typed feed was available.
        DataFingerprint: string
        /// The `loweringVersion` constant at emission time.
        LoweringVersion: string
    }

/// How much of itself an emitted chart SVG describes.
///
/// The three cases are a SIZE decision as much as a disclosure one, which is why
/// this is not a bool: the spec of a query-sourced chart is a few hundred bytes,
/// while its resolved table can be megabytes, and an embedded table rides the
/// same emission budget as the markup. `SpecAndData` is the recoverable-in-
/// isolation case (a saved file with nowhere to re-run the query); `SpecOnly` is
/// the auditable-and-small case.
[<RequireQualifiedAccess>]
type ChartProvenance =
    /// No `<metadata>` element at all — output bytes identical to the pre-643
    /// emission. The default for inline page renders.
    | Off
    /// The stamp + the canonical `ChartSpec` wire JSON.
    | SpecOnly
    /// The stamp, the spec, AND the resolved row feed as canonical wire JSON: every
    /// column of every row, but for what a withheld row holds (D99).
    | SpecAndData

/// The canonical wire JSON of a `ChartSpec` — the exact bytes the wire carries
/// for this node's kind, and the input `specHash` is taken over.
let specWireJson<'Msg> (spec: ChartSpec<'Msg>) : string =
    Fuaran.UI.Recipe.nodeKindWireJson (NodeKind.Chart spec)

/// The canonical wire JSON of a typed row feed (`Fuaran.UI.RowCodec.encodeRows`, the same
/// bytes `Generated.fs` writes for `source`). Raises `Fuaran.UI.RowCodec.RowCellRefused` on a cell the
/// codec refuses: such a feed has no wire, so it has no stamp either.
let dataWireJson (rows: Row seq) : string =
    Fuaran.Core.Canonical.write Fuaran.Core.Rendering.CrossHost (Fuaran.UI.RowCodec.encodeRows rows)

/// The stamp's spec leg — `sha256:<hex>` over `specWireJson`.
let specHashOf<'Msg> (spec: ChartSpec<'Msg>) : string =
    Fuaran.UI.Recipe.nodeKindSpecHash (NodeKind.Chart spec)

/// The Ordinal-sorted union of column names across a row feed — the schema half
/// of the data fingerprint. A UNION rather than the first row's keys, because a
/// ragged feed's later columns are part of what the artefact carries.
let schemaColumns (rows: Row seq) : string list =
    rows
    |> Seq.collect (fun r -> r |> Map.toSeq |> Seq.map fst)
    |> Seq.distinct
    |> Seq.sortWith (fun a b -> System.String.CompareOrdinal(a, b))
    |> List.ofSeq

/// The stamp's data leg. `None` stamps `opaqueDataFingerprint` honestly.
///
/// The hashed document has the same shape as the Phase-134 body-shape hash: a
/// version-tagged, newline-joined canonical string, so the tag line makes the
/// digest unmistakable for a hash of anything else and a later revision changes
/// the tag rather than silently changing what the same-looking digest means.
let dataFingerprintOf (rows: Row seq option) : string =
    match rows with
    | Option.None -> opaqueDataFingerprint
    | Option.Some rs ->
        let materialised = List.ofSeq rs

        [ "fuaran-chart-data:v1"
          "schema=" + String.concat "," (schemaColumns materialised)
          "rows=" + dataWireJson materialised ]
        |> String.concat "\n"
        |> Fuaran.Core.Hash.sha256Hex
        |> fun h -> "sha256:" + h

/// Whether a binding of a table's wire form states the table itself, and does not
/// only name where it is.
let rec private statesTable (binding: Binding<Fuaran.Core.JVal>) : bool =
    match binding with
    | Binding.Static value
    | Binding.Filter(_, value)
    | Binding.State(_, value)
    | Binding.Selection(_, _, value, _) -> value.IsSome
    | Binding.Local(_, _, initialFrom, _, _, _, _) -> statesTable initialFrom
    | _ -> false

/// D99 — the chart with no withheld value in it, or `None` where it cannot be said
/// to have none. Rows a spec states are redacted as the feed is. A pipeline over a
/// table the document states is refused: the withheld column is the pipeline's
/// output, so nothing here says which of the table's own cells it covers.
let private withheldSpecRemoved<'Msg> (spec: ChartSpec<'Msg>) : ChartSpec<'Msg> option =
    let stated (rows: Row seq option) : Row seq option =
        rows
        |> Option.map (fun rows -> withheldValuesRemoved spec (List.ofSeq rows) :> Row seq)

    let isTable (source: Fuaran.Core.DataSource) =
        match source with
        | Fuaran.Core.DataSource.Embedded _ -> true
        | Fuaran.Core.DataSource.Ref _ -> false

    let rec released (source: Binding<Row seq>) : Binding<Row seq> option =
        match source with
        | Binding.Static rows -> Some(Binding.Static(stated rows))
        | Binding.Filter(name, rows) -> Some(Binding.Filter(name, stated rows))
        | Binding.State(key, rows) -> Some(Binding.State(key, stated rows))
        | Binding.Selection(node, accessor, rows, field) -> Some(Binding.Selection(node, accessor, stated rows, field))
        | Binding.Local(flushOn, format, initialFrom, onCommit, parse, codec, commitTo) ->
            released initialFrom
            |> Option.map (fun from -> Binding.Local(flushOn, format, from, onCommit, parse, codec, commitTo))
        | Binding.Transform(from, pipeline, _) ->
            let fromTable =
                match from with
                | TransformSource.Data table -> isTable table
                | TransformSource.Live(binding, _) -> statesTable binding

            if
                fromTable
                || pipeline
                   |> List.exists (Fuaran.Compute.Transform.sourcesOf >> List.exists isTable)
            then
                None
            else
                Some source
        | _ -> Some source

    match spec.WithheldField with
    | None -> Some spec
    | Some _ -> released spec.Source |> Option.map (fun source -> { spec with Source = source })

/// Derive the provenance stamp. Pure and total: no clock, no counter, no host
/// identity — same inputs, same stamp, on any machine and either runtime.
///
/// Both hashes are over what the document may carry (D99), so neither moves with a
/// withheld value and a guess at one cannot be tried against them. A spec whose
/// withheld rows cannot be told apart is hashed as it is given; it has no document.
let stampOf<'Msg> (spec: ChartSpec<'Msg>) (rows: Row seq option) : ChartStamp =
    { SpecHash = specHashOf (withheldSpecRemoved spec |> Option.defaultValue spec)
      DataFingerprint =
        rows
        |> Option.map (fun rows -> withheldValuesRemoved spec (List.ofSeq rows) :> Row seq)
        |> dataFingerprintOf
      LoweringVersion = loweringVersion }

/// The canonical-JSON provenance document embedded in a self-describing SVG, or
/// `None` under `ChartProvenance.Off`.
///
/// A withheld value is not in it (D99): a withheld row keeps only what says where it
/// was drawn, in the feed and in rows the spec states alike. Every other row is
/// carried whole, columns the chart does not plot included. A chart that declares a
/// `WithheldField` over a pipeline whose table the spec states has no document, since
/// that table is what the rows were made from and its withheld cells are not marked.
let provenanceDocument<'Msg> (provenance: ChartProvenance) (spec: ChartSpec<'Msg>) (rows: Row seq) : string option =
    let carried =
        match provenance with
        | ChartProvenance.Off -> Option.None
        | _ -> withheldSpecRemoved spec

    match carried with
    | Option.None -> Option.None
    | Option.Some spec ->
        let materialised = withheldValuesRemoved spec (List.ofSeq rows)
        let stamp = stampOf spec (Option.Some(materialised :> Row seq))

        let fields =
            [ Option.Some("spec", Fuaran.UI.Generated.encodeNodeKindJson (NodeKind.Chart spec))
              Option.Some("specHash", Fuaran.Core.JVal.JStr stamp.SpecHash)
              Option.Some("dataFingerprint", Fuaran.Core.JVal.JStr stamp.DataFingerprint)
              Option.Some("loweringVersion", Fuaran.Core.JVal.JStr stamp.LoweringVersion)
              (match provenance with
               | ChartProvenance.SpecAndData -> Option.Some("data", Fuaran.UI.RowCodec.encodeRows materialised)
               | _ -> Option.None) ]
            |> List.choose id

        Option.Some(
            Fuaran.Core.Canonical.write
                Fuaran.Core.Rendering.CrossHost
                (Fuaran.Core.Canonical.typed provenanceDocumentType fields)
        )

/// What a self-describing chart SVG recovers to.
type RecoveredChart =
    {
        /// The canonical `ChartSpec` wire JSON — byte-identical to
        /// `specWireJson` of the spec that produced the artefact, less the withheld
        /// values of any rows it states (D99).
        SpecJson: string
        /// The canonical row-feed wire JSON, present only when the artefact was
        /// emitted `SpecAndData`.
        DataJson: string option
        /// The stamp as recorded in the artefact. Verify it by re-deriving:
        /// `specHashOf` over a spec decoded from `SpecJson` must agree.
        Stamp: ChartStamp
    }

let private provField (name: string) (fields: (string * Fuaran.Core.JVal) list) : Fuaran.Core.JVal option =
    fields
    |> List.tryPick (fun (k, v) -> if k = name then Option.Some v else Option.None)

let private provString (name: string) (fields: (string * Fuaran.Core.JVal) list) : Result<string, string> =
    match provField name fields with
    | Option.Some(Fuaran.Core.JVal.JStr s) -> Ok s
    | Option.Some _ -> Error("chart provenance: \"" + name + "\" is not a string")
    | Option.None -> Error("chart provenance: missing \"" + name + "\"")

/// Recover a self-describing chart SVG back to its `ChartSpec` wire JSON + stamp
/// — "edit this chart" from the exported artefact alone.
///
/// The spec is returned as canonical JSON rather than a decoded `ChartSpec`
/// deliberately: decoding needs a `'Msg` decoder for the handler slots, which an
/// artefact by definition does not carry (closures never ride the wire), so the
/// wire JSON is the most a recovery from bytes can honestly hand back. A caller
/// that wants the typed record feeds this string to the ordinary node decoder
/// with its own message decoder — the same route any other wire document takes.
///
/// Every failure NAMES what was expected, and none of them throws.
let tryRecover (svg: string) : Result<RecoveredChart, string> =
    match DrawingSvg.tryRecoverMetadata svg with
    | Option.None -> Error "chart provenance: the SVG carries no provenance metadata"
    | Option.Some doc ->
        match Fuaran.Core.Json.parse doc with
        | Error e -> Error("chart provenance: the embedded document is not valid JSON — " + e)
        | Ok(Fuaran.Core.JVal.JObj fields) ->
            provString "$type" fields
            |> Result.bind (fun tag ->
                if tag <> provenanceDocumentType then
                    Error("chart provenance: unrecognised document type \"" + tag + "\"")
                else
                    match provField "spec" fields with
                    | Option.None -> Error "chart provenance: missing \"spec\""
                    | Option.Some specJson ->
                        provString "specHash" fields
                        |> Result.bind (fun specHash ->
                            provString "dataFingerprint" fields
                            |> Result.bind (fun dataFingerprint ->
                                provString "loweringVersion" fields
                                |> Result.map (fun loweringVer ->
                                    {
                                      // Re-rendered canonically rather than
                                      // sliced out of the source text: the
                                      // canonical form is a FUNCTION of the
                                      // value, so this reproduces the producer's
                                      // bytes exactly while a substring would
                                      // only reproduce whatever the transport
                                      // happened to leave behind.
                                      SpecJson =
                                        Fuaran.Core.Canonical.write Fuaran.Core.Rendering.CrossHost specJson
                                      DataJson =
                                        provField "data" fields
                                        |> Option.map (Fuaran.Core.Canonical.write Fuaran.Core.Rendering.CrossHost)
                                      Stamp =
                                        { SpecHash = specHash
                                          DataFingerprint = dataFingerprint
                                          LoweringVersion = loweringVer } }))))
        | Ok _ -> Error "chart provenance: the embedded document is not a JSON object"

// ─── The renderer seam ───────────────────────────────────────────────────────
//
// Both renderers reach a chart's SVG through `renderSvg` below, so the option
// threads through the client and the server tier IDENTICALLY by construction
// rather than by two call sites kept in step — the same argument the shared
// `DrawingSvg` emitter already makes for the drawing itself.
//
// The PROCESS default is installed by the host, exactly like
// `CustomHash.installCustomHashFloor` and the renderer's guest seam, and for the
// same reason: the installing host lives in another assembly and most processes
// have one policy.
//
// Since Phase 2068 a RENDER may declare its own scope on its context (the
// client's `RenderContext.ChartProvenance`, the server's
// `ServerRenderContext.ChartProvenance`), which is what a host serving more than
// one policy from one process uses: a per-request install would race on the
// global. `provenanceInForce` resolves the two, the declaration first.
//
// The default ships `Off`, so every existing inline page render is
// BYTE-IDENTICAL. An export-oriented path does not flip the global — it calls
// `renderSvgWith` directly with the scope it wants, which is both explicit and
// free of the race a flip-around-a-call would have.

let mutable private installedProvenance: ChartProvenance = ChartProvenance.Off

/// Install the host's default chart-provenance scope for renderer-driven
/// emission. Ships `ChartProvenance.Off` — inline page renders are byte-identical
/// to the pre-643 emission unless a host opts in.
let installChartProvenance (provenance: ChartProvenance) : unit = installedProvenance <- provenance

/// The installed default. Read-only introspection.
let currentChartProvenance () : ChartProvenance = installedProvenance

/// Restore the default (`Off`) scope — host teardown and test isolation,
/// mirroring `CustomHash.clearCustomHashFloor`.
let clearChartProvenance () : unit =
    installedProvenance <- ChartProvenance.Off

/// The provenance scope a render draws under (Phase 2068): the scope its context
/// declares, else the process default the host installed.
let provenanceInForce (declared: ChartProvenance option) : ChartProvenance =
    match declared with
    | Some provenance -> provenance
    | None -> installedProvenance

// ─── The host-installed chart style (Phase 2482) ─────────────────────────────
//
// The chart lowering bakes literal series colour into the drawing, so a site's
// theme cannot reach a chart's palette through inherited CSS the way it reaches
// the chrome (`currentColor`, Phase 536). It reaches it by INSTALLATION instead,
// through the same process-global seam as the provenance scope above and for the
// same reasons: the installing host lives in another assembly, there is one
// theme per page (one per process for a server host), and threading a style
// through the renderers' context would widen every emitter's public surface.
//
// The palette stays LITERAL in the lowering: `lowerWithStyle` is unchanged, the
// goldens carry hex, and a theme that sets nothing installs nothing — the shipped
// `ChartStyle.defaults` is what is read until a host installs, so every default
// render is byte-identical. A theme's palette is VALIDATED before it is drawn
// (`Fuaran.UI.ChartPalette`): a palette that fails a gate is refused with the
// failing slot or pair named, and the default is installed in its place. A
// failing colour is never drawn.
//
// A server host serving several themes from one process must not install per
// request (two concurrent renders would race on the global); it lowers with
// `lowerWithStyle` and the style `chartStyleOfTheme` derives, per call.

let mutable private installedStyle: ChartStyle = ChartStyle.defaults

/// The chart style a theme asks for: the shipped default with the theme's
/// series palette and status triple, once they clear every palette gate.
/// `Error` names each failing slot or pair; nothing else in the style is themed
/// (canvas, ink and geometry stay the corpus-pinned defaults, and the chrome
/// already inks from the surface).
let chartStyleOfTheme (theme: Theme) : Result<ChartStyle, ChartPalette.PaletteFinding list> =
    // Phase 2655 — the ramps are the shipped default's here (a theme carries no
    // ramp tokens), so they pass; they are measured anyway, so the derived style
    // is one that `tryInstallChartStyle` would admit.
    match ChartPalette.validate theme.Charts @ ChartStyle.rampFindings ChartStyle.defaults with
    | [] ->
        // `validate` passing means every slot below is a `#rrggbb` literal.
        let hex (c: ColorVar) = (ChartPalette.hexOf c).Value

        Ok
            { ChartStyle.defaults with
                Palette = theme.Charts.Series |> List.map hex |> Array.ofList
                PositiveColour = hex theme.Charts.Positive
                NegativeColour = hex theme.Charts.Negative
                NeutralColour = hex theme.Charts.Neutral }
    | findings -> Error findings

/// Install the style every renderer-driven chart lowers under. Prefer
/// `installChartStyleFromTheme` or `tryInstallChartStyle`, which validate; this
/// entry installs as given.
let installChartStyle (style: ChartStyle) : unit = installedStyle <- style

/// Phase 2655 — install a hand-built style through the gates: its palette
/// (`ChartPalette.validateSeries`) and its heatmap ramps
/// (`ChartStyle.rampFindings`). A style that clears every gate is installed and
/// `[]` returned; one that fails is REFUSED — the shipped default installed in
/// its place, never a degraded copy — and the findings returned, each naming the
/// slot, the ramp stop or the stop pair (`ChartPalette.describe`).
let tryInstallChartStyle (style: ChartStyle) : ChartPalette.PaletteFinding list =
    let palette =
        style.Palette
        |> Array.toList
        |> List.map ColorVar.Hex
        |> ChartPalette.validateSeries

    match palette @ ChartStyle.rampFindings style with
    | [] ->
        installedStyle <- style
        []
    | findings ->
        installedStyle <- ChartStyle.defaults
        findings

/// Install the chart style a host's theme asks for — the boot-time step. A
/// palette that clears every gate is installed and `[]` returned; one that
/// fails is REFUSED, the shipped default installed in its place, and the
/// findings returned so the host can report them (`ChartPalette.describe`
/// renders each as one sentence naming the slot or pair).
let installChartStyleFromTheme (theme: Theme) : ChartPalette.PaletteFinding list =
    match chartStyleOfTheme theme with
    | Ok style ->
        installedStyle <- style
        []
    | Error findings ->
        installedStyle <- ChartStyle.defaults
        findings

/// The installed style. Read-only introspection.
let currentChartStyle () : ChartStyle = installedStyle

/// Restore the shipped default style — host teardown and test isolation.
let clearChartStyle () : unit = installedStyle <- ChartStyle.defaults

/// Lower and emit a chart's SVG under an explicit provenance scope, with the
/// LOWERING supplied by the caller (Phase 2068). `lowerUnder` has
/// `tryLowerWithStyle`'s shape and must answer what it would answer; a caller
/// passes its own to memoise the lowering (the client renderer's
/// `ChartLoweringMemo`), which is sound because the lowering reads nothing but
/// its four arguments. Text resolution and the SVG emission are NOT part of what
/// is supplied: a title bound to a source that moved re-emits over the same
/// drawing.
///
/// The style is the host-installed one (`currentChartStyle`): provenance chooses
/// what is stamped, never what the chart looks like.
///
/// A REFUSED lowering (over the cost caps) emits no metadata: the refusal drawing
/// is not the picture the stamp would be describing, and stamping provenance onto
/// a chart that was not drawn would be a claim about an artefact that does not
/// exist.
///
/// Under `Off` the row source is handed to `lowerUnder` as given, so it is read
/// exactly as deep as the lowering reads it; under either stamping scope the rows
/// are needed twice (stamp and drawing) and are materialised, but only to the
/// SAME `MaxPointsPerSeries + 1` bound, so an unbounded source is still never
/// fully materialised (Phase 790).
///
/// Phase 2777 (D87) — `layout` chooses the canvas: the installed style itself
/// for `Wide`, its compact form (`ChartStyle.forLayout`) for `Compact`.
let renderSvgViaAt<'Msg>
    (layout: ChartLayout)
    (lowerUnder: ChartLimits -> ChartStyle -> ChartSpec<'Msg> -> Row seq -> Result<DrawingSpec, ChartRefusal>)
    (provenance: ChartProvenance)
    (sources: BindingResolver.BindingSources)
    (textOf: TextSource -> string)
    (spec: ChartSpec<'Msg>)
    (rows: Row seq)
    : string =
    let limits = ChartLimits.defaults
    let style = ChartStyle.forLayout layout (currentChartStyle ())

    match provenance with
    | ChartProvenance.Off ->
        match lowerUnder limits style spec rows with
        | Ok drawing -> DrawingSvg.render sources textOf drawing
        | Error refusal -> DrawingSvg.render sources textOf (refusalDrawingWithStyle style spec refusal)
    | _ ->

        // Phase 2976 — the capped copy keeps the column order the rows state, so a
        // derived chart draws the same series order with provenance on as off.
        let capped =
            if limits.MaxPointsPerSeries = System.Int32.MaxValue then
                BindingResolver.truncateRows System.Int32.MaxValue rows
            else
                BindingResolver.truncateRows (limits.MaxPointsPerSeries + 1) rows

        match lowerUnder limits style spec capped with
        | Error refusal -> DrawingSvg.render sources textOf (refusalDrawingWithStyle style spec refusal)
        | Ok drawing -> DrawingSvg.renderWithMetadata (provenanceDocument provenance spec capped) sources textOf drawing

/// Phase 3059 — `renderSvgViaAt` over a chart read once (`stageWith`): the
/// drawing of `layout` from the one reading, in `view` (Phase 3128: the whole chart,
/// or the window a state key holds), so a renderer that draws several
/// layouts and the data table reads the rows once. The bytes are
/// `renderSvgWithAt`'s for the reading's spec and rows.
let renderStagedViewAt<'Msg>
    (view: ChartView)
    (layout: ChartLayout)
    (provenance: ChartProvenance)
    (sources: BindingResolver.BindingSources)
    (textOf: TextSource -> string)
    (staged: StagedChart<'Msg>)
    : string =
    let style = ChartStyle.forLayout layout (currentChartStyle ())
    let spec = staged.Spec

    match staged.LowerView(view, style) with
    | Error refusal -> DrawingSvg.render sources textOf (refusalDrawingWithStyle style spec refusal)
    | Ok drawing ->
        match provenance with
        | ChartProvenance.Off -> DrawingSvg.render sources textOf drawing
        | _ ->
            // The stamp is over the rows the drawing was read from: the source to
            // the cap, keeping the column order it states, as `renderSvgViaAt` reads.
            let capped =
                if staged.Limits.MaxPointsPerSeries = System.Int32.MaxValue then
                    BindingResolver.truncateRows System.Int32.MaxValue staged.Rows
                else
                    BindingResolver.truncateRows (staged.Limits.MaxPointsPerSeries + 1) staged.Rows

            DrawingSvg.renderWithMetadata (provenanceDocument provenance spec capped) sources textOf drawing

/// `renderStagedViewAt` for the whole chart.
let renderStagedSvgAt<'Msg>
    (layout: ChartLayout)
    (provenance: ChartProvenance)
    (sources: BindingResolver.BindingSources)
    (textOf: TextSource -> string)
    (staged: StagedChart<'Msg>)
    : string =
    renderStagedViewAt ChartView.whole layout provenance sources textOf staged

/// The view every host draws first (Phase 3128, D92): the window state holds under the
/// chart's `viewportStateKey`, the values it holds under the handles' keys (Phase 3129,
/// D94), and nothing muted. The whole chart, at rest, where it declares none or state
/// holds none.
let viewInState<'Msg> (sources: BindingResolver.BindingSources) (spec: ChartSpec<'Msg>) : ChartView =
    { ChartView.whole with
        Window =
            spec.ViewportStateKey
            |> Option.bind (readWindow (BindingResolver.stateJVal sources) spec)
        Held = readHandles (BindingResolver.stateJVal sources) spec }

/// `renderSvgViaAt` for the `Wide` layout — the pre-2777 entry point.
let renderSvgVia<'Msg>
    (lowerUnder: ChartLimits -> ChartStyle -> ChartSpec<'Msg> -> Row seq -> Result<DrawingSpec, ChartRefusal>)
    (provenance: ChartProvenance)
    (sources: BindingResolver.BindingSources)
    (textOf: TextSource -> string)
    (spec: ChartSpec<'Msg>)
    (rows: Row seq)
    : string =
    renderSvgViaAt ChartLayout.Wide lowerUnder provenance sources textOf spec rows

/// Phase 2777 (D87) — `renderSvgWith` for an explicit `layout`.
let renderSvgWithAt<'Msg>
    (layout: ChartLayout)
    (provenance: ChartProvenance)
    (sources: BindingResolver.BindingSources)
    (textOf: TextSource -> string)
    (spec: ChartSpec<'Msg>)
    (rows: Row seq)
    : string =
    renderSvgViaAt layout tryLowerWithStyle provenance sources textOf spec rows

/// Lower and emit a chart's SVG under an EXPLICIT provenance scope — the entry
/// point an export-oriented path calls, and the one a renderer calls with the
/// scope its context declares (`provenanceInForce`). `renderSvgVia` over the
/// shipped lowering.
let renderSvgWith<'Msg>
    (provenance: ChartProvenance)
    (sources: BindingResolver.BindingSources)
    (textOf: TextSource -> string)
    (spec: ChartSpec<'Msg>)
    (rows: Row seq)
    : string =
    renderSvgVia tryLowerWithStyle provenance sources textOf spec rows

/// Lower and emit a chart's SVG under the host-installed provenance scope and the
/// host-installed chart style (Phase 2482). Both renderers' `Chart` arms called
/// this until Phase 2068; they now call `renderSvgWith` / `renderSvgVia` with the
/// scope their context declares, which is this when the context declares none.
let renderSvg<'Msg>
    (sources: BindingResolver.BindingSources)
    (textOf: TextSource -> string)
    (spec: ChartSpec<'Msg>)
    (rows: Row seq)
    : string =
    renderSvgWith (currentChartProvenance ()) sources textOf spec rows

// ── What a lowering outside this module draws with (Phase 3131, D97) ─────────

/// The parts of a chart that a lowering outside this module draws with, so that its axes, its
/// numbers and its colours are a chart's own: `Fuaran.UI.Charts3D` lowers with these. Each is
/// the function every chart here is lowered by.
[<RequireQualifiedAccess>]
module Parts =
    /// Round to two decimals, as every coordinate a chart draws is.
    let round2 (v: float) : float = r2 v

    /// The range an axis covers for values from `lo` to `hi`, the step between its ticks, and
    /// its ticks: about `target` of them, at round numbers.
    let axis (target: float) (lo: float) (hi: float) : float * float * float * float list = niceDomain target lo hi

    /// A value on an axis or a key whose ticks are `step` apart, to that step's precision.
    let tickText (format: Format option) (step: float) (v: float) : string = formatValue format 1.0 false step v

    /// A value on its own, to its own precision.
    let exactText (format: Format option) (v: float) : string = exactValueText format v

    /// A name as a summary says it: cut where it is long, and never through a character.
    let said (name: string) : string = clampText summaryMaxNameChars name

    /// The words of a readout or a table for a value that is withheld.
    let withheldText: string = withheldWord

    /// The canvas's text style: the style's ink and font, at `opacity` where one is given.
    let text (style: ChartStyle) (opacity: float option) (anchor: TextAnchor) (size: float) : DrawStyle =
        textStyle style opacity anchor size Emphasis.Normal

    /// A line of the style's ink.
    let line (style: ChartStyle) (opacity: float) (width: float) : DrawStyle = styleStrokeInk style opacity width

    /// Room for a drawing with no margin of its own: the box it may fill, and the shapes round
    /// it, which are its title and `note`, a line of words under it.
    let frame (style: ChartStyle) (title: TextSource option) (note: string list) : ChartGeometry.Box * Shape list =
        let plain = plainFrame style title None note
        plain.Box, plain.Titles @ plain.Note

    /// A drawing on the style's canvas under its title, with `summary` as its description.
    let drawing (style: ChartStyle) (title: TextSource option) (summary: string) (shapes: Shape list) : DrawingSpec =
        onCanvas style title (Some summary) shapes

    /// The drawing of a chart that is not drawn: its title, and why.
    let refusal (style: ChartStyle) (title: TextSource option) (words: string) : DrawingSpec =
        onCanvas style title (Some words) (refusalShapes style title words)

    /// A declared colour scale over the values it colours.
    let colourScale (style: ChartStyle) (scale: ChartScale option) (values: float list) : ColourScale =
        colourScale style scale values

    /// The column a colour scale is keyed in, right of a plot whose right edge is `x1` and from
    /// `y0` down to `y1`; and how far right of `x1` it reaches, whatever `x1` is.
    let rampColumn
        (style: ChartStyle)
        (scale: ColourScale)
        (text: float -> string)
        : float * (float -> float -> float -> Shape list) =
        rampReserve style (rampWords scale text), rampColumn style scale text []
