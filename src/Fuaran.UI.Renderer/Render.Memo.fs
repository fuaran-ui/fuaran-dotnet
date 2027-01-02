module internal Fuaran.UI.Renderer.RenderMemo

#nowarn "67"

open System.Collections.Generic
open Fuaran.UI.Renderer.ReactBinding
open Fuaran.Core
open Fuaran.UI.Types
open Fuaran.UI.Telemetry.Abstractions
open Fuaran.UI.Renderer.RenderPrimitives

//
// `Render.fs` emits `ErrorPayload` records when a binding resolution fails
// inside a data-bound component (Metric / Progress / LabelValueRow / Grid /
// Chart / Map). Each emission gets a short correlation id so devtools / log
// filters can disambiguate failures, and the per-node render guard threads the
// same id into the DOM (`data-fuaran-render-correlation`) so a DOM-side failure
// marker correlates with its telemetry record.
//
// The id is **deterministic** (Phase 138): derived from the failing node's id
// via `Ids.deterministicCorrelationId` so the same tree renders byte-identical
// output — cache-stable + SSR/hydration-parity-safe. The seed is the node id
// (plus a slot discriminator where one node hosts more than one failure
// surface), so different nodes still get distinct ids while re-renders of the
// same tree stay stable. Hosts that genuinely need per-instance randomness use
// `Ids.randomCorrelationId`.

let correlationId (seed: string) : string = Ids.deterministicCorrelationId seed

// ─── Render-failure helpers ────────────────────────────────────────────────
//
// `nodeKindName` projects a `NodeKind<'Msg>` to its discriminator name +
// inner-kind detail so the render-failure telemetry record carries
// "Display.Metric" / "Visualisation.Grid" rather than the bare top-level
// case. The orchestrator's drift detector aggregates on this string; a
// repeated "Display.Metric failure" pattern is far more actionable than a
// repeated "Display" pattern. ErrorBoundary doesn't fail itself (the
// boundary IS the catch); kept here for completeness.

// Public surface so the .NET-side test runner can pin the discriminator
// projection without driving the React substrate. The renderer's
// internal call sites still consume it through the module namespace.
let nodeKindName<'Msg> (kind: NodeKind<'Msg>) : string =
    // Phase 2041 — the projection moved to `RenderParity` so the server
    // renderer names a failing node exactly as this one does.
    RenderParity.nodeKindName kind

// ─── The opaque session-context keys (Phase 330) ───────────────────────────
//
// The renderer reads exactly two well-known keys out of
// `RenderContext.SessionContext` and stamps their values onto render-failure
// telemetry. Both are GENERIC names for generic notions: an id that ties this
// render to the interaction that caused it, and an id for whoever the host
// attributes it to. The renderer never interprets either value — it copies
// them — so a host is free to put whatever correlates its own system in them.
//
// They are literals rather than magic strings at the call site so a host and
// the renderer cannot disagree about spelling.

/// `SessionContext` key whose value is stamped onto
/// `RenderFailureTelemetry.PromptId` — the correlation token for the
/// interaction that produced this render.
/// Emit one render-failure telemetry event through the optional sink, stamped
/// with the host's opaque correlation context.
///
/// Sink failures are swallowed (telemetry is best-effort by the
/// `IFuaranTelemetrySink` contract); a throwing sink does not poison
/// the render path. Pure helper so the call-sites stay readable.
/// Public so the .NET-side test runner can assert against the sink
/// without driving the React substrate.
///
/// `sessionContext` is read for `promptIdKey` / `userIdKey` only; an empty map
/// reproduces the pre-330 behaviour exactly (both fields `None`). The returned
/// `CorrelationId` is unchanged — a content hash of node id + kind, which
/// disambiguates concurrent failures WITHIN one frame and is a different job
/// from the interaction id.
let emitRenderFailureWithContext
    (sink: IFuaranTelemetrySink option)
    (sessionContext: Map<string, string>)
    (nodeId: string)
    (kindName: string)
    (errorMessage: string)
    (source: RenderFailureSource)
    : string =
    let corrId = RenderParity.renderFailureCorrelationId nodeId kindName

    match sink with
    | Some s ->
        try
            s.RecordRenderFailure
                { NodeId = nodeId
                  NodeKindName = kindName
                  ErrorMessage = errorMessage
                  CaughtBy = source
                  CorrelationId = corrId
                  PromptId = Map.tryFind promptIdKey sessionContext
                  UserId = Map.tryFind userIdKey sessionContext
                  Timestamp = System.DateTimeOffset.UtcNow }
        with ex ->
            // The isolation is right: a telemetry sink must not be able to turn
            // a render failure into a render CRASH. But this is the emission of
            // a failure report, so swallowing it loses the one record anybody
            // was going to read — a sink that throws here produces a render that
            // failed and a telemetry stream that says it did not.
            Diagnostics.warn ("the telemetry sink threw while recording a render failure for '" + nodeId + "'") (box ex)
    | None -> ()

    corrId

/// A table keyed on a value's IDENTITY that holds its keys weakly, so an entry
/// goes when its key is collected: a `WeakMap` under Fable, a
/// `ConditionalWeakTable` on .NET. The two memos below each keep one.
[<RequireQualifiedAccess>]
module WeakTable =
#if FABLE_COMPILER
    [<Fable.Core.Emit("new WeakMap()")>]
    let create () : obj = Fable.Core.Util.jsNative

    [<Fable.Core.Emit("($0.get($1) ?? null)")>]
    let private get (table: obj) (key: obj) : obj = Fable.Core.Util.jsNative

    [<Fable.Core.Emit("$0.set($1, $2)")>]
    let set (table: obj) (key: obj) (value: obj) : unit = Fable.Core.Util.jsNative

    let tryGet (table: obj) (key: obj) : obj option =
        match get table key with
        | null -> None
        | value -> Some value
#else
    type private Table = System.Runtime.CompilerServices.ConditionalWeakTable<obj, obj>

    let create () : obj = box (Table())

    let set (table: obj) (key: obj) (value: obj) : unit =
        (unbox<Table> table).AddOrUpdate(key, value)

    let tryGet (table: obj) (key: obj) : obj option =
        match (unbox<Table> table).TryGetValue key with
        | true, value -> Some value
        | _ -> None
#endif

[<RequireQualifiedAccess>]
module SubtreeMemoCore =
    let private sameOptRef (a: 'T option) (b: 'T option) : bool =
        match a, b with
        | None, None -> true
        | Some x, Some y -> obj.ReferenceEquals(box x, box y)
        | _ -> false

    let private sameBindingSources (a: BindingResolver.BindingSources) (b: BindingResolver.BindingSources) : bool =
        obj.ReferenceEquals(a, b)
        || (obj.ReferenceEquals(a.QueryResults, b.QueryResults)
            && obj.ReferenceEquals(a.State, b.State)
            && obj.ReferenceEquals(a.Filters, b.Filters)
            && obj.ReferenceEquals(a.Selections, b.Selections)
            && obj.ReferenceEquals(a.ComputedContext, b.ComputedContext)
            && obj.ReferenceEquals(a.I18n, b.I18n)
            && obj.ReferenceEquals(a.I18nResolver, b.I18nResolver)
            && a.Locale = b.Locale
            && obj.ReferenceEquals(a.CapabilityInvoker, b.CapabilityInvoker)
            && a.Now = b.Now
            && sameOptRef a.LiveTransforms b.LiveTransforms
            && obj.ReferenceEquals(a.ParameterDependents, b.ParameterDependents)
            && obj.ReferenceEquals(a.SourceAccounts, b.SourceAccounts))

    let private samePolicy (a: RenderPolicy) (b: RenderPolicy) : bool =
        obj.ReferenceEquals(a, b)
        || (a.Egress = b.Egress
            && a.CustomHashFloor = b.CustomHashFloor
            && a.Csp = b.Csp
            && a.Scope = b.Scope
            && a.DerivationTrace = b.DerivationTrace
            && a.RefreshMarking = b.RefreshMarking
            && a.ChartTable = b.ChartTable
            && a.ReaderExport = b.ReaderExport
            && a.RecipeSources = b.RecipeSources
            && a.MarkSurface = b.MarkSurface
            && a.MarkdownStreaming = b.MarkdownStreaming)

    /// Extract the stable render environment from `ctx`, independent of the

    let sameOptRefVal (a: 'T option) (b: 'T option) : bool = sameOptRef a b

    let sameSources (a: BindingResolver.BindingSources) (b: BindingResolver.BindingSources) : bool =
        sameBindingSources a b

    let sameRenderPolicy (a: RenderPolicy) (b: RenderPolicy) : bool = samePolicy a b
    let table = WeakTable.create ()

[<RequireQualifiedAccess>]
module ChartLoweringMemoCore =
    /// Two axis titles that lower alike: the same value, or two literals with
    /// the same text. A `TextSource` has no structural equality, and a filled
    /// title is a fresh literal on every render.
    let private sameTitle (held: TextSource option) (now: TextSource option) : bool =
        match held, now with
        | None, None -> true
        | Some a, Some b ->
            obj.ReferenceEquals(a, b)
            || (match a, b with
                | TextSource.Literal x, TextSource.Literal y -> x = y
                | _ -> false)
        | _ -> false


    let sameAxisTitle (held: TextSource option) (now: TextSource option) : bool = sameTitle held now
    let table = WeakTable.create ()

// ─── Accessibility-attribute emission ──────────────────────────────────────

// Installed lazily on the first hint rendered, and idempotent — the module-level
// flag means the cost is one `addEventListener` pair per document, whatever the
// tree contains. It writes and clears one attribute and touches nothing React
// owns, so a re-render never fights it.
#if FABLE_COMPILER
let mutable private tooltipDismissalInstalled = false

/// Clear the dismissal marker from every wrapper the pointer has left and the
/// focus has moved out of, so a dismissed hint can be summoned again. Run on
/// `pointerout` / `focusout`, both of which bubble to the document.
let private clearDismissedTooltips () =
    let dismissed =
        Browser.Dom.document.querySelectorAll "[data-fuaran-tooltip-dismissed]"

    for i in 0 .. dismissed.length - 1 do
        let el = dismissed[i] :?> Browser.Types.Element

        if not (el.matches ":hover") && not (el.matches ":focus-within") then
            el.removeAttribute "data-fuaran-tooltip-dismissed"

let ensureTooltipDismissal () : unit =
    if not tooltipDismissalInstalled then
        tooltipDismissalInstalled <- true

        Browser.Dom.document.addEventListener (
            "keydown",
            fun ev ->
                let ke = ev :?> Browser.Types.KeyboardEvent

                if ke.key = "Escape" then
                    // The hints currently showing are exactly the wrappers under
                    // the pointer or holding focus — the same selector the
                    // stylesheet reveals on, so the two can never disagree about
                    // which hint Escape is aimed at.
                    let showing =
                        Browser.Dom.document.querySelectorAll
                            ".fuaran-has-tooltip:hover, .fuaran-has-tooltip:focus-within"

                    for i in 0 .. showing.length - 1 do
                        let el = showing[i] :?> Browser.Types.Element
                        el.setAttribute ("data-fuaran-tooltip-dismissed", "")
        )

        Browser.Dom.document.addEventListener ("pointerout", fun _ -> clearDismissedTooltips ())
        Browser.Dom.document.addEventListener ("focusout", fun _ -> clearDismissedTooltips ())
#else
/// .NET / SSR — there is no document to listen on, and no script tier at all.
/// The served markup carries the hint and its `aria-describedby` either way; the
/// CSS reveal still works, and Escape does not. `WIRE_FORMAT.md` §3.1 states that
/// degradation normatively rather than leaving hosts to discover it.
let ensureTooltipDismissal () : unit = ()
#endif

// ─── Fragment resolver + expansion ─────────────────────────────────────────
//
// `RenderContext.Fragments` is built before the first render from the
// declarations the render pass found (`FragmentExpansion.registryOf`, Phase 2069).
// `FragmentExpansion.collectFragments` is that registry's definition (Phase 2244:
// shared with the server renderer, so the two tiers register the same fragments;
// its doc comment is where the enumeration is decided). Refs don't carry bodies,
// so they're not visited by collection.
//
// `FragmentExpansion.namespaceIds` (Phase 2041: shared with the server
// renderer, so the two tiers emit the same ids) rewrites every interior
// `NodeId` of a fragment body by prepending the ref's `NodeId` (plus ".") to it — that's how multiple
// refs to the same fragment produce DOM-unique addressable ids:
// `ref1.btn` / `ref2.btn` rather than the bare `btn`. The rewrite is
// structural — every position `NodeChildren.Reach.kindHeld` names is
// recursed into; `NodeKind.Custom` props / accessibility / styles /
// bindings are NOT id-bearing and stay untouched. Nested FragmentRef
// expansions get the prefix concatenated by the recursive render call,
// so `outerRef.innerRef.btn` is what reaches the DOM.

/// Every reachable `NodeKind.FragmentDecl` body as a `Map<FragmentId, _>`:
/// `FragmentExpansion.collectFragments`, keyed here by `FragmentId`.
let collectFragments<'Msg> (acc: Map<FragmentId, Node<'Msg>>) (node: Node<'Msg>) : Map<FragmentId, Node<'Msg>> =
    FragmentExpansion.collectFragments FragmentId acc node

/// with its interior ids namespaced under `prefix`, served from the
/// process-global `FragmentExpansion` cache when that pair has been expanded
/// before.
///
/// The cache is BORROWED, not threaded — nothing is added to `RenderContext`,
/// which is built fresh at every entry point and could therefore never own a
/// memo that hits. It is keyed on the BODY INSTANCE rather than the fragment
/// name, so a differently-declared tree reusing a name can never be served
/// another tree's expansion; `FragmentExpansion`'s header carries the full
/// lifetime, bound and concurrency posture.
///
/// Named, and public, for the Phase 207 reason: the memo is output-identical, so
/// no behavioural test can see it removed. A named call site is what a cleanup
/// pass reads as intent rather than as noise to tidy away, and it is what the
/// soundness suite and the render-allocation micro-case measure.
let expandFragment (prefix: string) (body: Node<'Msg>) : Node<'Msg> =
    FragmentExpansion.expandNamespaced prefix body

/// The same expansion with NO memo — the id-rewriting walk itself.
///
/// Public for two consumers that need the uncached form to say anything true
/// about the cached one: the soundness suite, which proves the cached and
/// recomputed trees are byte-identical (a claim it cannot make with only the
/// cached path in reach), and the render-allocation micro-case, which measures
/// the cost the memo removes. The renderer itself always goes through
/// `expandFragment`, and the source-shape guard in the soundness suite pins that.
let expandFragmentUncached (prefix: string) (body: Node<'Msg>) : Node<'Msg> =
    FragmentExpansion.namespaceIds prefix body

// ─── The render walk's depth bound (Phase 2041) ────────────────────────────
//
// The server renderer has bounded its walk at `WireLimits.MaxDepth` since
// Phase 781; this renderer had no bound, so a tree the server truncated was
// rendered in full here, and a hydrating client disagreed with the markup it
// was handed. The bound lives on `render` (the one function every nested node
// passes through) as a per-walk counter rather than a `RenderContext` field:
// widening that public record is a breaking change for every host that
// constructs one, and the depth is a property of the walk, not of the host's
// configuration. A walk is synchronous and runs on one thread, so the counter
// is thread-local on .NET (two hosts rendering on two threads never see each
// other's depth) and a plain cell under Fable (one event loop). `render`
// restores it in a `finally`, so a throw caught by a guard or a boundary
// leaves it exactly where the catching frame expects.

[<RequireQualifiedAccess>]
module RenderDepth =
#if FABLE_COMPILER
    let mutable private cell = 0
    let current () : int = cell
    let set (depth: int) : unit = cell <- depth
#else
    let private cell = new System.Threading.ThreadLocal<int>(fun () -> 0)
    let current () : int = cell.Value
    let set (depth: int) : unit = cell.Value <- depth
#endif

[<RequireQualifiedAccess>]
module RenderBudgetScope =
#if FABLE_COMPILER
    let mutable private cell: FragmentExpansion.RenderBudget option = None
    let current () : FragmentExpansion.RenderBudget option = cell
    let set (budget: FragmentExpansion.RenderBudget option) : unit = cell <- budget
#else
    let private cell =
        new System.Threading.ThreadLocal<FragmentExpansion.RenderBudget option>(fun () -> None)

    let current () : FragmentExpansion.RenderBudget option = cell.Value
    let set (budget: FragmentExpansion.RenderBudget option) : unit = cell.Value <- budget
#endif



/// The SELECTION DECISION for one already-identified chart datum: dispatch the
/// author's closure, or publish under the node's own id.
///
/// Held apart from `chartPointClick` because there are TWO ways a click arrives
/// at this decision and only one of them has a mark id. The first-party lowered
/// path emits raw SVG and recovers the row from `data-fuaran-mark`; an
/// `IVisualisationAdapter` (AG Charts' `listeners.seriesNodeClick`) is handed the row
/// directly. Both must decide the same thing — the adapter path spent 933
/// deciding nothing at all — so the decision lives in one place and the
/// row-identification stays with whoever has to do it.
let chartPointSelected<'Msg>
    (dispatch: Action<'Msg> -> unit)
    (nodeId: string)
    (spec: ChartSpec<'Msg>)
    (row: Row)
    : unit =
    match spec.OnPointClick with
    // CLOSURE WINS — Phase 427's rule, unchanged. A host that supplied
    // `OnPointClick` in-process dispatches exactly as before and never touches
    // the store. The default below is for the DECODED case, where the slot
    // arrives `None` because a callback cannot cross the wire
    // (`WireSurvivability`: `NodeKind.Chart -> None // OnPointClick selection
    // host-only`) — which is why every decoded chart's point click was inert
    // before Phase 933, and why it stayed inert on the adapter path after it.
    | Some f -> dispatch (f row)
    // THE UNGATED WRITE, and why it is acceptable — recorded at the decision
    // rather than at either call site, because a later reader will otherwise
    // read the asymmetry as a defect (866).
    //
    // This calls `SelectionStore.set` DIRECTLY rather than going through
    // `runAction`, so it is not subject to the gate every dispatched `Action`
    // passes. The charter judged that acceptable on ONE property: a node may
    // publish only under its OWN `NodeId`. Unlike `SetState`, whose key space is
    // SHARED — an ungated write there could clobber a key belonging to any other
    // node — the blast radius here is the chart itself, and the worst a
    // malformed chart can do is misreport its own selection. The identical
    // property is what makes 427's grid write safe; it is a property of the
    // DESTINATION, not of who is writing.
    | None -> SelectionStore.set nodeId (box row)

/// Phase 427's grid twin of the decision above, factored for the same reason:
/// the first-party table wires it on each `<tr>`, an `IVisualisationAdapter`
/// wires it on AG Grid's `onRowClicked`, and the two had drifted — the adapter
/// dispatched the closure and dropped the default on the floor.
let gridRowSelected<'Msg> (dispatch: Action<'Msg> -> unit) (nodeId: string) (spec: GridSpec<'Msg>) (row: Row) : unit =
    match spec.OnRowClick with
    | Some f -> dispatch (f row)
    | None -> SelectionStore.set nodeId (box row)

// Phase 3357 (D114) — mark-id-to-row resolution routed through a mutable hook
// wired by `ChartHost` (synchronously at `.NET` module init, and on bundle load
// or `ChartHost.register` under Fable) so `Render.Memo.js` carries zero static
// import of `Charts.js`.
let mutable private markRowResolver: IChartImpl option = None

let setMarkRowResolver (impl: IChartImpl) : unit = markRowResolver <- Some impl

let clearMarkRowResolver () : unit = markRowResolver <- None

/// Phase 933 — the chart point-click DECISION, lifted out of the DOM handler in
/// `renderChart` so the behaviour is reachable without a browser.
///
/// The handler around it is irreducibly Fable-side (it reads `event.target` and
/// walks to the nearest `data-fuaran-mark`); everything that decides what a
/// point click MEANS is here, and is what the Phase 933 tests exercise.
///
/// `dispatch` is the caller's `runAction ctx` — passed as a function rather than
/// taking the `RenderContext` so this stays independent of the render loop.
let chartPointClick<'Msg>
    (dispatch: Action<'Msg> -> unit)
    (nodeId: string)
    (spec: ChartSpec<'Msg>)
    (rows: Row list)
    (markId: string)
    : unit =
    let resolved =
        match markRowResolver with
        | Some impl -> impl.RowOfMarkId spec rows markId
        | None -> None

    match resolved with
    // A mark that resolves to no row: a SERIES-level mark (Line / Area draw one
    // polyline per series, so there is no datum under the pointer), or data that
    // has moved on since the SVG was painted. Both are no-ops, never a guess.
    | None -> ()
    | Some row -> chartPointSelected dispatch nodeId spec row

let mutable private renderGuestHook: System.Func<IRenderCtx<obj>, Node<obj>, RenderedElement> option =
    None

let installRenderGuestHook (fn: System.Func<IRenderCtx<obj>, Node<obj>, RenderedElement>) : unit =
    renderGuestHook <- Some fn

let tryGetRenderGuestHook () : System.Func<IRenderCtx<obj>, Node<obj>, RenderedElement> option = renderGuestHook

let mutable private boundaryRenders = 0

let currentBoundaryRenders () : int = boundaryRenders

let planReaderBoundaries
    (surfaceKeys: Fuaran.UI.BindingWalk.ReactiveKeys)
    (entries: Fuaran.UI.BindingWalk.ReaderEntry<'Msg> list)
    : (Node<'Msg> * Fuaran.UI.BindingWalk.ReactiveKeys) list =
    let index = Dictionary<obj, int>(HashIdentity.Reference)
    let placed = ResizeArray<Node<'Msg> * Fuaran.UI.BindingWalk.ReactiveKeys>()

    for entry in entries do
        let keys =
            if entry.Opaque then
                Fuaran.UI.BindingWalk.unionKeys entry.Keys surfaceKeys
            else
                entry.Keys

        match index.TryGetValue(box entry.Node) with
        | true, i ->
            let n, prev = placed[i]
            placed[i] <- (n, Fuaran.UI.BindingWalk.unionKeys prev keys)
        | _ ->
            index[box entry.Node] <- placed.Count
            placed.Add(entry.Node, keys)

    List.ofSeq placed

#if FABLE_COMPILER
[<Fable.Core.Import("memo", "react")>]
let private reactMemo (componentFn: obj) (areEqual: obj) : obj = Fable.Core.Util.jsNative

[<Fable.Core.Emit("new Map()")>]
let newIdentityTable () : obj = Fable.Core.Util.jsNative

[<Fable.Core.Emit("$0.set($1, $2)")>]
let identitySet (table: obj) (key: obj) (value: obj) : unit = Fable.Core.Util.jsNative

[<Fable.Core.Emit("($0.get($1) ?? null)")>]
let private identityGet (table: obj) (key: obj) : obj = Fable.Core.Util.jsNative

[<Fable.Core.Emit("Object.assign({ key: $0 }, $1)")>]
let private withReactKey (key: string) (props: obj) : obj = Fable.Core.Util.jsNative

type ReactiveFrame =
    { Boundaries: obj
      Sources: unit -> BindingResolver.BindingSources }

let mutable private activeFrame: ReactiveFrame option = None
let mutable private enteringNode: obj option = None

type private BoundaryProps =
    {| ctx: IRenderCtx<obj>
       node: Node<obj>
       keys: Fuaran.UI.BindingWalk.ReactiveKeys
       frame: ReactiveFrame
       depth: int
       scope: string option |}

let private sameContextButSources (a: IRenderCtx<obj>) (b: IRenderCtx<obj>) : bool =
    let same (x: obj) (y: obj) = obj.ReferenceEquals(x, y)

    same (box a) (box b)
    || (same (box a.Runtime) (box b.Runtime)
        && same (box a.VisAdapter) (box b.VisAdapter)
        && same (box a.Dispatch) (box b.Dispatch)
        && same (box a.TelemetrySink) (box b.TelemetrySink)
        && a.InErrorBoundary = b.InErrorBoundary
        && same (box a.Fragments) (box b.Fragments)
        && a.ExpandingFragments = b.ExpandingFragments
        && same (box a.SessionContext) (box b.SessionContext)
        && same (box a.ActionSink) (box b.ActionSink)
        && a.CurrentNodeId = b.CurrentNodeId
        && same (box a.UploadSink) (box b.UploadSink)
        && same (box a.Policy) (box b.Policy)
        && a.SubtreeMemo = b.SubtreeMemo
        && a.ChartProvenance = b.ChartProvenance
        && a.ChartLayout = b.ChartLayout)

let private boundaryUnchanged (previous: BoundaryProps) (next: BoundaryProps) : bool =
    obj.ReferenceEquals(previous.node, next.node)
    && obj.ReferenceEquals(previous.frame, next.frame)
    && previous.depth = next.depth
    && sameContextButSources previous.ctx next.ctx

let private readerBoundary (props: BoundaryProps) : RenderedElement =
    let keys = props.keys

    let subscribeState =
        match props.scope with
        | None -> StateStore.subscribeKeys
        | Some scopeId -> fun keys callback -> (StateStore.forScope scopeId).SubscribeKeys(keys, callback)

    StateStore.useKeys subscribeState keys.State |> ignore
    FilterStore.useFilterKeys keys.Filter |> ignore
    SelectionStore.useSelectionKeys keys.Selection |> ignore
    QueryStore.useQueryKeys keys.Query |> ignore
    boundaryRenders <- boundaryRenders + 1

    let ctx = props.ctx.WithSources(props.frame.Sources())

    let savedFrame = activeFrame
    let savedEntering = enteringNode
    let savedDepth = RenderDepth.current ()
    let savedBudget = RenderBudgetScope.current ()
    let ownsBudget = savedBudget.IsNone
    activeFrame <- Some props.frame
    enteringNode <- Some(box props.node)
    RenderDepth.set props.depth

    if ownsBudget then
        RenderBudgetScope.set (Some(FragmentExpansion.createBudget ()))

    try
        try
            match renderGuestHook with
            | Some renderInPlace -> renderInPlace.Invoke(ctx, props.node)
            | None -> Html.none
        with ex ->
            let node = props.node

            let corrId =
                emitRenderFailureWithContext
                    ctx.TelemetrySink
                    ctx.SessionContext
                    node.Id
                    (nodeKindName node.Kind)
                    ex.Message
                    RenderFailureSource.PerNodeGuard

            Emit.plan (ElementPlan.NodePlan.renderFailure node.Id (nodeKindName node.Kind) ex.Message corrId)
    finally
        activeFrame <- savedFrame
        enteringNode <- savedEntering
        RenderDepth.set savedDepth

        if ownsBudget then
            RenderBudgetScope.set savedBudget

let private memoReaderBoundary: obj =
    reactMemo
        (box readerBoundary)
        (box (System.Func<BoundaryProps, BoundaryProps, bool>(fun a b -> boundaryUnchanged a b)))
#endif

let placeBoundary (ctx: IRenderCtx<'Msg>) (node: Node<'Msg>) : RenderedElement option =
#if FABLE_COMPILER
    match activeFrame with
    | None -> None
    | Some frame ->
        match enteringNode with
        | Some entering when obj.ReferenceEquals(entering, box node) ->
            enteringNode <- None
            None
        | _ when ctx.InErrorBoundary -> None
        | _ ->
            match identityGet frame.Boundaries (box node) with
            | null -> None
            | keys ->
                let props: BoundaryProps =
                    {| ctx = unbox<IRenderCtx<obj>> (box ctx)
                       node = unbox<Node<obj>> (box node)
                       keys = unbox<Fuaran.UI.BindingWalk.ReactiveKeys> keys
                       frame = frame
                       depth = RenderDepth.current ()
                       scope = None |}

                Some(ReactInterop.createComponent memoReaderBoundary (box props))
#else
    ignore ctx
    ignore node
    None
#endif

let renderMountedGuest
    (renderGuest: System.Func<IRenderCtx<obj>, Node<obj>, RenderedElement>)
    (scopeId: string)
    (guestNode: Node<obj>)
    (guestKeys: Fuaran.UI.BindingWalk.ReactiveKeys)
    (rebuildScopedSources: unit -> BindingResolver.BindingSources)
    (guestCtx: IRenderCtx<obj>)
    : RenderedElement =
#if FABLE_COMPILER
    match activeFrame with
    | Some _ ->
        let frame: ReactiveFrame =
            { Boundaries = newIdentityTable ()
              Sources = rebuildScopedSources }

        let props: BoundaryProps =
            {| ctx = guestCtx
               node = guestNode
               keys =
                { guestKeys with
                    Filter = Set.empty
                    Selection = Set.empty
                    Query = Set.empty }
               frame = frame
               depth = RenderDepth.current ()
               scope = Some scopeId |}

        ReactInterop.createComponent memoReaderBoundary (withReactKey scopeId (box props))
    | None -> renderGuest.Invoke(guestCtx, guestNode)
#else
    ignore scopeId
    ignore guestKeys
    ignore rebuildScopedSources
    renderGuest.Invoke(guestCtx, guestNode)
#endif

let renderFragmentDecl () : RenderedElement =
    // The declaration site renders nothing
    // visible. The Body is the *template* that FragmentRef sites
    // expand — emitting the body here would defeat the entire
    // emission-economy win (a referenced body would render twice:
    // once at the decl, once at the ref). The outer wrapper still
    // emits with `data-fuaran-node-id` so layout-observer +
    // op-stream-replay machinery keep addressing the decl node.
    Html.none

let renderFragmentRef
    (renderChild: ChildRenderer<'Msg>)
    (ctx: IRenderCtx<'Msg>)
    (parentNodeId: string)
    (spec: FragmentRefSpec<'Msg>)
    : RenderedElement =
    // Expand the referenced fragment with
    // interior NodeIds namespaced under the ref's id so multiple
    // refs to the same fragment produce DOM-unique addressable
    // ids. Unresolved + cyclic references render a labelled
    // placeholder rather than throwing — the renderer guard would
    // catch a throw, but the labelled placeholder is friendlier in
    // dev tools and threads through `Warn` for observability.
    // `FragmentRefSpec.Name` erased to a bare string in the generated
    // record; the context registry / expansion set stay keyed by
    // `FragmentId`, so wrap at this boundary.
    let rawName = spec.Name
    let fragmentKey = FragmentId rawName

    if Set.contains fragmentKey ctx.ExpandingFragments then
        ctx.Runtime.Warn(
            sprintf
                "[fuaran:fragment] cycle detected expanding ref '%s' → fragment '%s'; rendering placeholder. Validator FUARAN058 catches this at build time."
                parentNodeId
                rawName
        )

        Emit.plan (ElementPlan.StructuralPlan.fragmentCycle rawName)
    elif
        RenderBudgetScope.current ()
        |> Option.exists (fun b -> not (FragmentExpansion.hasExpandedNodeBudget b))
    then
        ctx.Runtime.Warn(
            sprintf
                "[fuaran:fragment] expanded node budget exceeded at ref '%s' → fragment '%s'; rendering placeholder."
                parentNodeId
                rawName
        )

        Emit.plan (ElementPlan.StructuralPlan.fragmentBudgetExceeded rawName)
    else
        match Map.tryFind fragmentKey ctx.Fragments with
        | None ->
            ctx.Runtime.Warn(
                sprintf
                    "[fuaran:fragment] ref '%s' points to fragment '%s' which has no declaration in this tree; rendering placeholder. Validator FUARAN057 catches this at build time."
                    parentNodeId
                    rawName
            )

            Emit.plan (ElementPlan.StructuralPlan.fragmentUnresolved rawName)
        | Some body ->
            // Prefix interior ids with the ref's NodeId + "." so
            // sibling refs to the same fragment stay DOM-unique.
            // `parentNodeId` is already the ref's fully-prefixed id
            // (the outer expansion, if any, rewrote it before this
            // render call), so nested expansion naturally produces
            // `outerRef.innerRef.btn` without re-concatenating an
            // ambient prefix.
            let prefix = FragmentExpansion.refPrefix parentNodeId

            // Phase 207 examined memoising this expansion per
            // `(fragment, prefix)`, found the specified shape both unsound
            // and unable to hit, and installed no cache; Phase 1151 made the
            // design decision it deferred and built it. The finding that
            // still governs the SHAPE, recorded here so it is not
            // re-derived: `prefix` is the REF's own node id, so within a
            // single render pass every expansion has a distinct key and no
            // per-render cache could ever hit; and the fragment NAME is not
            // the input to the expansion, since a differently-declared tree
            // may bind the same name to another body. So the memo is keyed
            // on the BODY INSTANCE plus the prefix and lives in a bounded,
            // process-global cache that outlives the render — see
            // `FragmentExpansion` for the lifetime, bound and concurrency
            // posture. `RenderContext` is unchanged: the cache is borrowed.
            let namespaced = expandFragment prefix body
            let expandedCtx = ctx.WithExpandingFragment fragmentKey
            renderChild expandedCtx namespaced

let rec renderUnmemoisedWith
    (renderKindFn:
        IRenderCtx<'Msg>
            -> string
            -> StateBehaviour<'Msg>
            -> SemanticStyle
            -> NodeKind<'Msg>
            -> (string * string) list
            -> RenderedElement)
    (ctx: IRenderCtx<'Msg>)
    (node: Node<'Msg>)
    : RenderedElement =
    let depth = RenderDepth.current () + 1
    let prevBudget = RenderBudgetScope.current ()
    let ownsBudget = depth = 1 || prevBudget.IsNone

    let budget =
        match prevBudget with
        | Some b when depth > 1 -> b
        | _ -> FragmentExpansion.createBudget ()

    if depth > Fuaran.UI.WireLimits.MaxDepth then
        ctx.Runtime.Warn(sprintf "[Fuaran] node '%s' %s" node.Id RenderParity.depthExceededText)
        Emit.plan (ElementPlan.NodePlan.depthExceeded node.Id)
    elif
        not (Set.isEmpty ctx.ExpandingFragments)
        && not (FragmentExpansion.tryEnterExpandedNode budget)
    then
        let fragName =
            match Set.minElement ctx.ExpandingFragments with
            | FragmentId n -> n

        ctx.Runtime.Warn(
            sprintf
                "[Fuaran] expanded node budget (%d) exceeded inside fragment '%s'"
                Fuaran.UI.WireLimits.MaxNodes
                fragName
        )

        Emit.plan (ElementPlan.StructuralPlan.fragmentBudgetExceeded fragName)
    else
        RenderDepth.set depth

        if ownsBudget then
            RenderBudgetScope.set (Some budget)

        try
            match BindingResolver.nodeVisibility ctx.Sources node with
            | Some(BindingResolver.Resolved false) -> Html.none
            | Some(BindingResolver.Errored m) ->
                ctx.Runtime.Warn(
                    sprintf "[Fuaran] node '%s' visible predicate errored (%s) — rendering the node" node.Id m
                )

                renderPresentWith renderKindFn ctx node
            | _ -> renderPresentWith renderKindFn ctx node
        finally
            RenderDepth.set (depth - 1)

            if ownsBudget then
                RenderBudgetScope.set prevBudget

and private renderPresentWith
    (renderKindFn:
        IRenderCtx<'Msg>
            -> string
            -> StateBehaviour<'Msg>
            -> SemanticStyle
            -> NodeKind<'Msg>
            -> (string * string) list
            -> RenderedElement)
    (ctx: IRenderCtx<'Msg>)
    (node: Node<'Msg>)
    : RenderedElement =
    // `Node.Id` is a bare string in the generated envelope (the `NodeId`
    // wrapper erased at the tree level).
    let id = node.Id

    // Phase 889 — stamp the node onto the context the handler closures below
    // capture, so a user-action record can name the node the gesture was
    // attached to. `runAction` receives the resolved `Action` and nothing else,
    // so there is no other route to it.
    //
    // Guarded on the sink being wired: this is the per-node hot path and an
    // unrecorded render must not pay a record copy per node per frame (GP 13).
    let ctx =
        match ctx.ActionSink with
        | Some _ -> ctx.WithCurrentNodeId(Some id)
        | None -> ctx

    // Phase 2108 — the wrapper is the shared `NodePlan`: tooltip, motion class,
    // bidi, accessibility / extra-attribute routing and the wrapper props are
    // decided once for both renderers, and this tier only emits them.
    let routing = ElementPlan.NodePlan.route ctx.Sources node

    // The dismissal listener (WCAG 1.4.13) is document-level and installed once,
    // lazily, the first time any node renders a hint. See
    // `ensureTooltipDismissal` for why it is not a per-node handler.
    if routing.TooltipText.IsSome then
        ensureTooltipDismissal ()

    // Per-node render guard. A throwing leaf-body renderer
    // (binding accessor crash, malformed spec, etc.) is caught here so
    // sibling nodes stay live — the outer wrapper still emits with its
    // `data-fuaran-node-id` so layout observers / op-stream replay / the
    // AiTools introspection surface keep addressing the node. The
    // fallback child carries `data-fuaran-render-failed` so consumer-side
    // CSS / dev tooling can pick it out.
    //
    // The guard suspends itself when `ctx.InErrorBoundary = true`: a
    // surrounding `NodeKind.ErrorBoundary` opted into "I want the
    // FALLBACK subtree, not a placeholder where the bad leaf was", so
    // throws must propagate up to its catch. The when-clause filter is
    // load-bearing here — without it the per-node guard would absorb
    // throws before the boundary saw them.
    let kindBody: RenderedElement =
        try
            // `Node.State` is optional in the generated envelope — `None` is
            // the old all-`None` slots record, so materialise
            // `Defaults.stateBehaviour` for the per-Kind dispatch (identical
            // slot behaviour for decoded trees).
            renderKindFn
                ctx
                id
                (node.State |> Option.defaultValue Fuaran.UI.Defaults.stateBehaviour)
                (node.Style |> Option.defaultValue Fuaran.UI.Defaults.style)
                node.Kind
                routing.SemanticAttrs
        with ex when not ctx.InErrorBoundary ->
            let corrId =
                emitRenderFailureWithContext
                    ctx.TelemetrySink
                    ctx.SessionContext
                    id
                    (nodeKindName node.Kind)
                    ex.Message
                    RenderFailureSource.PerNodeGuard

            Emit.plan (ElementPlan.NodePlan.renderFailure id (nodeKindName node.Kind) ex.Message corrId)

    Emit.plan (ElementPlan.NodePlan.wrapper id routing (ElementPlan.Plan.Host kindBody))


#if FABLE_COMPILER
let captureReplayCtx (ctx: IRenderCtx<'Msg>) (work: IRenderCtx<'Msg> -> RenderedElement) : unit -> RenderedElement =
    let capturedFrame = activeFrame
    let capturedDepth = RenderDepth.current ()

    fun () ->
        let savedFrame = activeFrame
        let savedEntering = enteringNode
        let savedDepth = RenderDepth.current ()
        activeFrame <- capturedFrame
        enteringNode <- None
        RenderDepth.set capturedDepth

        let replayCtx =
            match capturedFrame with
            | Some frame -> ctx.WithSources(frame.Sources())
            | None -> ctx

        try
            work replayCtx
        finally
            activeFrame <- savedFrame
            enteringNode <- savedEntering
            RenderDepth.set savedDepth
#endif

let renderUnmemoisedTrackedWith
    (renderKindFn:
        IRenderCtx<'Msg>
            -> string
            -> StateBehaviour<'Msg>
            -> SemanticStyle
            -> NodeKind<'Msg>
            -> (string * string) list
            -> RenderedElement)
    (ctx: IRenderCtx<'Msg>)
    (node: Node<'Msg>)
    : RenderedElement * bool =
#if FABLE_COMPILER
    let savedChartDemand = beginChartDemandScope ()

    let computeReady =
        BindingResolver.tryComputeEvaluatorOf ctx.Sources |> Option.isSome

    let element, computePending =
        if computeReady then
            renderUnmemoisedWith renderKindFn ctx node, false
        else
            let savedDemand = BindingResolver.beginComputeDemandScope ()
            let el = renderUnmemoisedWith renderKindFn ctx node
            let hitDemand = BindingResolver.endComputeDemandScope savedDemand

            if hitDemand then
                let replay =
                    captureReplayCtx ctx (fun replayCtx -> renderUnmemoisedWith renderKindFn replayCtx node)

                ComputeHost.renderPending replay el, true
            else
                el, false

    let chartPending = endChartDemandScope savedChartDemand
    element, (computePending || chartPending)
#else
    renderUnmemoisedWith renderKindFn ctx node, false
#endif

// ─── State-reactive render (Phase 106) ─────────────────────────────────────
//
// `renderStateReactive` is the GP-13 opt-in companion to `renderWithSources`.
// A write to a key the tree reads — a global `Action.SetState`, a filter chip, a
// row selection, a declarative `Call … into Query` — re-renders EVERY visible
// reader of that key, not just the control that owns the value, and since Phase
// 2530 it re-renders those readers ONLY: each reading node renders behind its
// own boundary subscribed to its own keys (see "Reader boundaries"), and the
// rest of the surface renders once per host render. Callers that don't opt in
// keep calling `renderWithSources`, which subscribes nothing: a write there
// updates nothing until the host re-renders.
//
// Consumer-adoption note: a data-heavy app with a global toggle
// (Cash/Real terms, theme, locale) lifted into chrome gets instant refresh of
// everything that reads it by swapping `renderWithSources` →
// `renderStateReactive` at the surface root. No per-component subscription
// glue — the reactivity is derived from the tree's own reads.
//
// Cross-pipeline (FGP 4): the React subscription path is browser-only and
// guarded by `#if FABLE_COMPILER`. On .NET (Expecto / SSR) the entry point
// renders once against the live snapshot — reactivity is a browser concern,
// and the .NET test runner pins the pure pieces (`BindingWalk.reactiveRenderFacts`,
// `ReaderBoundaries.plan` / `rerenderedBy` and `StateStore.subscribeKeys`)
// directly.

/// Merge the live `StateStore` snapshot over `sources.State` (store wins) so a
/// re-render reads the current value for every `Binding.State`. Idempotent if
/// the host already merged the snapshot.
let withLiveState (sources: BindingResolver.BindingSources) : BindingResolver.BindingSources =
    // Per-render hot path (Phase 207): each store overlays its live values onto
    // the caller's map through its own NAMED READ VIEW (`overlayOnto`). The
    // pre-207 route called `snapshot ()` first, which materialised a whole
    // intermediate `Map` per store per render for the sole purpose of folding it
    // away again — four throwaway maps on every reactive re-render. The
    // `isEmpty ()` guards are unchanged in meaning (an untouched store leaves
    // `sources` byte-identical, record copy included) and now answer without
    // building anything. Result-identical; do NOT "simplify" back to
    // `snapshot () |> Map.fold`.
    let withState =
        if StateStore.isEmpty () then
            sources
        else
            { sources with
                State = StateStore.overlayOnto sources.State }

    // Filter twin (Phase 423): merge the live `FilterStore` values over `sources.Filters` (store
    // wins) so a decoded chip's `$filters.<name>` write flows to every `Binding.Filter` reader.
    let withFilters =
        if FilterStore.isEmpty () then
            withState
        else
            { withState with
                Filters = FilterStore.overlayOnto withState.Filters }

    // Selection twin (Phase 427): merge the live `SelectionStore` values over
    // `sources.Selections` (store wins; raw node-id strings re-wrap as `NodeId`) so a default
    // row-click write flows to every `Binding.Selection` reader.
    let withSelections =
        if SelectionStore.isEmpty () then
            withFilters
        else
            { withFilters with
                Selections = SelectionStore.overlayOntoBy NodeId withFilters.Selections }

    // Query twin (Phase 428): merge the live `QueryStore` values (declarative `Call … into
    // Query` results) over `sources.QueryResults` (store wins) so a written slot flows to every
    // `Binding.Query` reader.
    let merged =
        if QueryStore.isEmpty () then
            withSelections
        else
            { withSelections with
                QueryResults = QueryStore.overlayOnto withSelections.QueryResults
                SourceAccounts = QueryStore.overlayAccountsOnto withSelections.SourceAccounts }

    BindingResolver.propagateComputeEvaluator sources merged

#if FABLE_COMPILER
/// The live, seeded sources of one surface, rebuilt only when a store has been
/// written since they were last built (`StateStore.generation` advances on a
/// write to any store). The ORIGINAL sources are kept and the live stores merged
/// over them on each rebuild — merging once before would freeze a stale
/// snapshot into every re-render.
let liveSourcesOfFacts
    (facts: Fuaran.UI.BindingWalk.RenderFacts<'Msg>)
    (node: Node<'Msg>)
    (sources: BindingResolver.BindingSources)
    : unit -> BindingResolver.BindingSources =
    let built = ref None

    fun () ->
        let generation = StateStore.generation ()

        match built.Value with
        | Some(at, live) when at = generation -> live
        | _ ->
            let live = StateSeeds.applyFacts facts node (withLiveState sources)
            built.Value <- Some(generation, live)
            live

type StateReactiveProps<'Msg> =
    {| liveSources: unit -> BindingResolver.BindingSources
       buildCtx: BindingResolver.BindingSources -> IRenderCtx<'Msg>
       renderNode: IRenderCtx<'Msg> -> Node<'Msg> -> RenderedElement
       node: Node<'Msg>
       boundaries: obj |}

let private stateReactiveComponent (props: StateReactiveProps<'Msg>) : RenderedElement =
    let frame =
        { Boundaries = props.boundaries
          Sources = props.liveSources }

    let ctx = props.buildCtx (frame.Sources())

    let savedFrame = activeFrame
    let savedEntering = enteringNode
    activeFrame <- Some frame
    enteringNode <- None

    try
        props.renderNode ctx props.node
    finally
        activeFrame <- savedFrame
        enteringNode <- savedEntering

let mountStateReactive (props: StateReactiveProps<'Msg>) : RenderedElement =
    ReactInterop.createComponent (box stateReactiveComponent) (box props)
#endif

// ─── Streaming Markdown tracking (WIRE_FORMAT §14.2, Phase 3349) ───────────

/// Activate streaming-tail stabilisation for every node targeted by an
/// in-flight `TreeOp.AppendText` (including inside a `TreeOp.Batch`). Other ops
/// leave the policy untouched. Call `MarkdownStreamingPolicy.closeStream` when
/// a node's stream finishes so the final render settles byte-identically to
/// `Markdown.toHtmlCited`.
let rec trackStreamingOp
    (op: Fuaran.UI.Ops.Types.TreeOp<'Msg>)
    (policy: MarkdownStreamingPolicy)
    : MarkdownStreamingPolicy =
    match op with
    | Fuaran.UI.Ops.Types.TreeOp.AppendText(NodeId target, _) -> MarkdownStreamingPolicy.markStreaming target policy
    | Fuaran.UI.Ops.Types.TreeOp.Batch ops -> ops |> List.fold (fun p child -> trackStreamingOp child p) policy
    | _ -> policy

/// Fold a sequence of in-flight ops into `policy`, marking every `AppendText`
/// target as streaming-open.
let trackStreamingOps
    (ops: seq<Fuaran.UI.Ops.Types.TreeOp<'Msg>>)
    (policy: MarkdownStreamingPolicy)
    : MarkdownStreamingPolicy =
    ops |> Seq.fold (fun p op -> trackStreamingOp op p) policy

type internal ScopedRenderCtx<'Msg>(inner: IRenderCtx<'Msg>, themeScope: Map<string, string>) =
    let rewrap (next: IRenderCtx<'Msg>) : IRenderCtx<'Msg> =
        if Map.isEmpty themeScope then
            next
        else
            ScopedRenderCtx(next, themeScope) :> IRenderCtx<'Msg>

    interface IRenderCtx<'Msg> with
        member _.Sources = inner.Sources
        member _.Runtime = inner.Runtime
        member _.VisAdapter = inner.VisAdapter
        member _.Dispatch = inner.Dispatch
        member _.TelemetrySink = inner.TelemetrySink
        member _.InErrorBoundary = inner.InErrorBoundary
        member _.Fragments = inner.Fragments
        member _.ExpandingFragments = inner.ExpandingFragments
        member _.SessionContext = inner.SessionContext
        member _.ActionSink = inner.ActionSink
        member _.CurrentNodeId = inner.CurrentNodeId
        member _.UploadSink = inner.UploadSink
        member _.Policy = inner.Policy
        member _.SubtreeMemo = inner.SubtreeMemo
        member _.ChartProvenance = inner.ChartProvenance
        member _.ChartLayout = inner.ChartLayout
        member _.WithInErrorBoundary(flag) = rewrap (inner.WithInErrorBoundary flag)

        member _.WithExpandingFragment(fid) =
            rewrap (inner.WithExpandingFragment fid)

        member _.WithSources(s) = rewrap (inner.WithSources s)
        member _.WithCurrentNodeId(nid) = rewrap (inner.WithCurrentNodeId nid)
        member _.ActiveThemeScope = themeScope

        member _.WithThemeScope(s) =
            if Map.isEmpty s then
                inner
            else
                ScopedRenderCtx(inner, s) :> IRenderCtx<'Msg>

        member _.UnwrapBase() = inner.UnwrapBase()

type GuestPolicyResolution =
    { Granted: bool
      GuestRuntime: Runtime.IFuaranRuntime
      GuestDispatch: obj -> unit }

type PreparedGuestMount =
    { GuestNode: Node<obj>
      GuestKeys: Fuaran.UI.BindingWalk.ReactiveKeys
      RebuildScopedSources: unit -> BindingResolver.BindingSources
      GuestCtx: IRenderCtx<obj> }

type GuestMountHooks<'Msg> =
    { ResolvePolicy:
        string
            -> string list
            -> GuestChannel
            -> ChannelDirection
            -> Runtime.IFuaranRuntime
            -> (obj -> unit)
            -> GuestPolicyResolution
      ResolveTheme: string -> Node<obj> option -> Map<string, string> -> Theme.GuestThemeResolution
      PrepareGuest:
          IRenderCtx<'Msg> -> string -> Node<obj> -> Runtime.IFuaranRuntime -> (obj -> unit) -> PreparedGuestMount }
