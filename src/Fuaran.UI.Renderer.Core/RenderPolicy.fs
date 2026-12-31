namespace Fuaran.UI.Renderer

open Fuaran.UI.Types

// ============================================================================
//  Fuaran — the render POLICY both renderers carry (Phase 2067).
//
//  Four of a render's settings decide what the emitted document may do rather
//  than what it shows: where its destinations may point, how strictly a
//  `Custom` node's content hash is verified, which Content-Security-Policy
//  posture its styles are emitted under, and which runtime scope it renders in.
//  The client `RenderContext` and the server `ServerRenderContext` both carry
//  them, with the same defaults and the same reached-by-name opt-outs, so they
//  are ONE record that both contexts hold as `Policy`. A setting added here
//  reaches both tiers at once, which is what keeps the two tiers' emission
//  parity-locked (`docs/SSR.md`) when a posture moves.
//
//  The field history (which phase introduced each setting, and why its default
//  is what it is) is recorded in `STABILITY.md` under 0.94.0, Phase 2067.
// ============================================================================

/// Whether a pipeline-bound value offers its derivation trace (Phase 2749).
/// The affordance is host chrome, never wire: a document says nothing about it,
/// and with it `Off` every render is byte-identical to one without the setting.
[<RequireQualifiedAccess>]
type DerivationTracePolicy =
    /// No affordance. The default.
    | Off
    /// A `Metric` and a data-bound `DataGrid` whose binding carries a pipeline
    /// offer a disclosure that lists each step, its schema, and the table after
    /// it, at most `rowLimit` rows of each.
    | Show of rowLimit: int

/// Whether a live refresh's row delta marks what it changed (Phase 2751). Host
/// chrome, never wire, like the derivation affordance: with it `Off` every render
/// is byte-identical to one without the setting.
[<RequireQualifiedAccess>]
type RefreshMarkingPolicy =
    /// No marking. The default.
    | Off
    /// A data-bound `DataGrid` marks the cells its refresh's delta names and a
    /// `Metric` marks a value its refresh recomputed from named rows, for that
    /// one refresh, each beside a polite live region that says what changed.
    /// Only a refresh the incremental seam RESTRICTED carries a delta; a
    /// declined or full one marks nothing.
    | Mark

/// Whether a lowered chart offers its data-table alternative (Phase 2776). Host
/// chrome, never wire. Unlike the two settings above it is ON by default: the
/// table is the route to a chart's values for a reader who cannot see the
/// marks, and a host that supplies its own alternative turns it `Off`, which
/// renders byte-identically to a render without the setting.
[<RequireQualifiedAccess>]
type ChartTablePolicy =
    /// Every lowered chart whose rows resolved offers a "View as table"
    /// disclosure holding the values its marks were drawn from. The default.
    | Offer
    /// No table.
    | Off

/// Whether a grid or chart that declares `exportable` gives the reader its data
/// and, when computed by a pipeline, its recipe (Phases 2768, 2778). The
/// declaration is the author's statement that the rows are the reader's to take;
/// this is the HOST's say over it, for a page whose reader may see data and not
/// take it. ON by default: a host that refuses reaches `Refuse` by name, and a
/// document that declares nothing renders the same either way.
[<RequireQualifiedAccess>]
type ReaderExportPolicy =
    /// A declared `exportable` is honoured: the client renderers draw the export
    /// controls (CSV, plus the recipe when computed) and the server renderer
    /// writes their no-script download links within the inline byte limit. The
    /// default.
    | Allow
    /// No renderer draws the export controls and the server renderer writes no
    /// inline data or recipe, whatever the document declares.
    | Refuse

/// What a lowered chart with many marks is drawn on by the CLIENT renderer
/// (Phase 3125). A chart's drawing is one SVG element per mark, and a page pays
/// for each: past a few thousand, layout and hover cost more than the picture is
/// worth. Above the threshold the client paints the same drawing on a `<canvas>`
/// and answers clicks and hovers from a spatial index, so what the reader can do
/// does not depend on how many marks there are. Every server and string render is
/// an `<svg>` whatever this says, and so is an authored `Drawing`.
[<RequireQualifiedAccess>]
type MarkSurfacePolicy =
    /// Always an `<svg>`, whatever the chart holds: a host that styles or
    /// inspects the mark elements themselves.
    | SvgOnly
    /// A `<canvas>` when the drawing would create strictly MORE than this many
    /// elements, a path of many points counting as several (`DrawingSvg.marksExceed`); at or below it, the `<svg>` the renderer has always emitted.
    | CanvasAbove of marks: int

/// The shipped threshold of `MarkSurfacePolicy.CanvasAbove`.
[<RequireQualifiedAccess>]
module MarkSurfacePolicy =

    /// 5,000 mark elements (`DrawingSvg.marksExceed`).
    [<Literal>]
    let CanvasMarkThreshold = 5000

/// Whether a `NodeKind.Markdown` node stabilises an incomplete trailing block
/// while its text is still streaming (WIRE_FORMAT §14.2, Phase 3349). Render-
/// time only, never carried on the wire: with `Off` (the default) every render
/// is byte-identical to `Markdown.toHtmlCited`.
[<RequireQualifiedAccess>]
type MarkdownStreamingPolicy =
    /// No streaming-tail stabilisation. The default.
    | Off
    /// Stabilise the active trailing block of the named in-flight `Markdown`
    /// node ids (typically activated as `TreeOp.AppendText` deltas arrive) until
    /// the host closes each stream.
    | ActiveNodes of nodeIds: Set<string>
    /// Stabilise the active trailing block of every `Markdown` node in this
    /// render pass.
    | Always

/// Pure transitions over `MarkdownStreamingPolicy`.
[<RequireQualifiedAccess>]
module MarkdownStreamingPolicy =

    /// Whether `nodeId` is currently open for streaming-tail stabilisation.
    let isStreaming (nodeId: string) (policy: MarkdownStreamingPolicy) : bool =
        match policy with
        | MarkdownStreamingPolicy.Off -> false
        | MarkdownStreamingPolicy.Always -> true
        | MarkdownStreamingPolicy.ActiveNodes ids -> Set.contains nodeId ids

    /// Mark `nodeId` as having an open text stream (for example upon receiving
    /// an in-flight `TreeOp.AppendText` delta targeting `nodeId`).
    let markStreaming (nodeId: string) (policy: MarkdownStreamingPolicy) : MarkdownStreamingPolicy =
        match policy with
        | MarkdownStreamingPolicy.Off -> MarkdownStreamingPolicy.ActiveNodes(Set.singleton nodeId)
        | MarkdownStreamingPolicy.ActiveNodes ids -> MarkdownStreamingPolicy.ActiveNodes(Set.add nodeId ids)
        | MarkdownStreamingPolicy.Always -> MarkdownStreamingPolicy.Always

    /// Close the text stream for `nodeId` so subsequent renders settle to exact
    /// `Markdown.toHtmlCited` output.
    let closeStream (nodeId: string) (policy: MarkdownStreamingPolicy) : MarkdownStreamingPolicy =
        match policy with
        | MarkdownStreamingPolicy.Off -> MarkdownStreamingPolicy.Off
        | MarkdownStreamingPolicy.ActiveNodes ids ->
            let remaining = Set.remove nodeId ids

            if Set.isEmpty remaining then
                MarkdownStreamingPolicy.Off
            else
                MarkdownStreamingPolicy.ActiveNodes remaining
        | MarkdownStreamingPolicy.Always -> MarkdownStreamingPolicy.Always

/// What a render may do, as opposed to what it shows. Held by both renderers'
/// contexts as `Policy`; `RenderPolicy.defaults` is the posture every builder
/// starts from.
type RenderPolicy =
    {
        /// The destination policy every emitted `href`, `src` and route is
        /// checked against; a refused destination renders as a refusal.
        Egress: Sanitize.EgressPolicy
        /// This render's own `Custom` content-hash floor, or `None` for the
        /// process floor; raise-only (`CustomHash.effectiveFloor` takes the
        /// stricter of the two).
        CustomHashFloor: HashStrictness option
        /// The Content-Security-Policy posture: `Permissive` emits inline
        /// styles as always, `Strict nonce` emits generated classes instead.
        Csp: Csp.CspMode
        /// The runtime scope this subtree renders under, or `None` for the root
        /// scope: on the client it isolates `Binding.State` and
        /// `Action.SetState`, on the server it constrains `Custom` lookup.
        Scope: string option
        /// Whether a pipeline-bound `Metric` or grid offers its derivation
        /// trace (Phase 2749); `Off` emits nothing.
        DerivationTrace: DerivationTracePolicy
        /// Whether a live refresh marks the cells and values it changed
        /// (Phase 2751); `Off` emits nothing.
        RefreshMarking: RefreshMarkingPolicy
        /// Whether a lowered chart offers its data-table alternative
        /// (Phase 2776); `Off` emits nothing.
        ChartTable: ChartTablePolicy
        /// Whether a declared `exportable` grid or chart gives the reader its
        /// data and recipe (Phases 2768, 2778); `Refuse` draws no control and
        /// writes no inline data.
        ReaderExport: ReaderExportPolicy
        /// Which host-resolved sources may disclose their raw input rows in an
        /// exported recipe (Phase 2778, D103); `ResultOnly` (the default) emits
        /// result rows, pipeline, parameters and stamp only for host-resolved
        /// sources while inline and embedded sources disclose their input rows.
        RecipeSources: Fuaran.UI.Recipe.SourceDisclosure
        /// What the client renderer draws a many-marked chart on (Phase 3125);
        /// `SvgOnly` never uses a canvas. No server render reads it.
        MarkSurface: MarkSurfacePolicy
        /// Whether in-flight `Markdown` nodes stabilise incomplete trailing
        /// blocks before HTML emission (WIRE_FORMAT §14.2, Phase 3349); `Off`
        /// (the default) renders byte-identically to `Markdown.toHtmlCited`.
        MarkdownStreaming: MarkdownStreamingPolicy
    }

/// Builders over `RenderPolicy`.
[<RequireQualifiedAccess>]
module RenderPolicy =

    /// The posture every builder starts from: default-deny egress
    /// (`Sanitize.denyNonLocalEgress`), the process hash floor, `Permissive`
    /// CSP, the root scope, no derivation affordance, no refresh marking, a
    /// chart's data table offered, a declared export honoured (with host-resolved
    /// recipe sources defaulting to result rows only), a chart of more than
    /// `CanvasMarkThreshold` marks painted on a canvas in the browser, and
    /// streaming Markdown tail stabilisation off. Every wider or stricter posture
    /// is reached by name with `with`, so a grep finds each host that chose one.
    let defaults: RenderPolicy =
        { Egress = Sanitize.denyNonLocalEgress
          CustomHashFloor = None
          Csp = Csp.Permissive
          Scope = None
          DerivationTrace = DerivationTracePolicy.Off
          RefreshMarking = RefreshMarkingPolicy.Off
          ChartTable = ChartTablePolicy.Offer
          ReaderExport = ReaderExportPolicy.Allow
          RecipeSources = Fuaran.UI.Recipe.SourceDisclosure.ResultOnly
          MarkSurface = MarkSurfacePolicy.CanvasAbove MarkSurfacePolicy.CanvasMarkThreshold
          MarkdownStreaming = MarkdownStreamingPolicy.Off }
