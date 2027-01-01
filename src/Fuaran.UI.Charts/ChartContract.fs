module Fuaran.UI.ChartContract

// ============================================================================
//  Phase 3357 (D114) — pure chart configuration, provenance, limits, and
//  pending theme style-token holder compiled before `Charts.fs` so client
//  renderers (`RenderContext`, `ChartLoweringMemo`, `installThemeCharts`) can
//  reference these types and install theme tokens without statically importing
//  `Charts.js` under Fable.
//
//  `Fuaran.UI.Charts` re-exports every type, companion module, and function
//  here so existing `.NET` and Fable callers retain source and binary
//  compatibility.
// ============================================================================

open Fuaran.UI
open Fuaran.UI.Types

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

/// How much provenance a lowered chart's `<metadata>` carries. `SpecAndData` is
/// the isolation case (a saved file with nowhere to re-run the query); `SpecOnly` is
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

// ─── Pending theme chart-tokens slot (Phase 3357, D114) ──────────────────────
//
// `Render.renderWithTheme` validates and installs a host theme's chart palette
// at boot time — before a chart-free page or a lazy-loaded chart has imported
// `Charts.js`. Validated `ChartTokens` are stored here and forwarded into
// `Charts.fs` both immediately (when `Charts.fs` has already registered its
// listener) and upon `Charts.fs` module initialisation (when loaded dynamically
// after theme installation).

let mutable private pendingThemeTokens: ChartTokens option = None
let mutable private themeStyleListener: (ChartTokens option -> unit) option = None

/// Read the currently pending validated theme chart tokens (if installed via
/// `installChartStyleFromTheme` and not superseded by a direct `Charts` style
/// install or clear).
let currentPendingThemeTokens () : ChartTokens option = pendingThemeTokens

/// Clear the pending theme chart-tokens slot without invoking the listener
/// (called by `Charts.installChartStyle`, `tryInstallChartStyle`, and
/// `clearChartStyle` so an explicit `Charts` style supersedes any prior theme).
let clearPendingThemeTokens () : unit = pendingThemeTokens <- None

/// Register `Charts.fs`'s synchronisation callback so `installChartStyleFromTheme`
/// forwards validated theme tokens (or `None` on refusal) into `Charts`'s active
/// `ChartStyle` immediately once `Charts.fs` is loaded.
let registerThemeStyleListener (listener: ChartTokens option -> unit) : unit = themeStyleListener <- Some listener

/// Validate and install the chart style a host's theme asks for — the boot-time
/// step. A palette that clears every `Fuaran.UI.ChartPalette.validate` gate is
/// recorded in the pending theme slot, forwarded to `Charts` if loaded, and `[]`
/// returned; one that fails is REFUSED, the slot is cleared (restoring
/// `ChartStyle.defaults` in `Charts` if loaded), and the findings are returned.
let installChartStyleFromTheme (theme: Theme) : ChartPalette.PaletteFinding list =
    match ChartPalette.validate theme.Charts with
    | [] ->
        pendingThemeTokens <- Some theme.Charts

        match themeStyleListener with
        | Some apply -> apply (Some theme.Charts)
        | None -> ()

        []
    | findings ->
        pendingThemeTokens <- None

        match themeStyleListener with
        | Some apply -> apply None
        | None -> ()

        findings
