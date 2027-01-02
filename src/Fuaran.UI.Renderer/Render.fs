module Fuaran.UI.Renderer.Render

#nowarn "67"

// ============================================================================
//  Fuaran — client renderer entry module (decomposed in Phase 3043 into
//  Render.Primitives, Render.Memo, Render.Controls, Render.Layout,
//  Render.Document, and Render.DataViz, preserving 100% of the public and
//  internal Fuaran.UI.Renderer.Render surface).
// ============================================================================

open System.Collections.Generic
open Fuaran.UI.Renderer.ReactBinding
open Fuaran.Core
open Fuaran.UI.Types
open Fuaran.UI.Telemetry.Abstractions
open Fuaran.UI.Ops.ActionInvocation

let nodeKindName<'Msg> (kind: NodeKind<'Msg>) : string = RenderMemo.nodeKindName kind

[<Literal>]
let promptIdKey = "promptId"

[<Literal>]
let userIdKey = "userId"

let emitRenderFailureWithContext
    (sink: IFuaranTelemetrySink option)
    (sessionContext: Map<string, string>)
    (nodeId: string)
    (kindName: string)
    (errorMessage: string)
    (source: RenderFailureSource)
    : string =
    RenderMemo.emitRenderFailureWithContext sink sessionContext nodeId kindName errorMessage source

/// Renderer-wide context record. Build with `RenderContext.create` and adjust
/// with `with`; see `STABILITY.md` (Phase 2067).
type RenderContext<'Msg> =
    {
        /// The read-only data every `Binding` resolves against.
        Sources: BindingResolver.BindingSources
        /// The host substrate every effecting `Action` runs through, including
        /// the `CanDispatch` gate, the custom-renderer registry and the
        /// `TryLoadGuest` mount seam.
        Runtime: Runtime.IFuaranRuntime
        /// The adapter that renders client-library visualisations.
        VisAdapter: VisAdapter.IVisualisationAdapter<'Msg>
        /// Where a dispatched `'Msg` goes.
        Dispatch: 'Msg -> unit
        /// Where render failures are reported (every per-node-guard catch and
        /// every `ErrorBoundary` catch), or `None` to swallow them into the
        /// fallback placeholder.
        TelemetrySink: IFuaranTelemetrySink option
        /// True under an active `ErrorBoundary`'s child subtree, where the
        /// per-node guard is suspended so a throw reaches the boundary.
        InErrorBoundary: bool
        /// The fragment registry `collectFragments` gathered from the tree in
        /// one pre-render walk; the last declaration wins on a name collision.
        Fragments: Map<FragmentId, Node<'Msg>>
        /// The fragment ids being expanded on this path, so a cycle renders a
        /// labelled placeholder instead of recursing.
        ExpandingFragments: Set<FragmentId>
        /// The host's opaque correlation map, read only for `promptIdKey` and
        /// `userIdKey`; never hashed and never on the wire.
        SessionContext: Map<string, string>
        /// The user-action record sink, or `None` to record nothing; the sink
        /// declares its own `CaptureMode`.
        ActionSink: IActionInvocationSink option
        /// The id of the node being rendered, set only when `ActionSink` is
        /// wired, so a recorded gesture names the node it came from.
        CurrentNodeId: string option
        /// The host's large-binary upload sink and destination registry, or
        /// `None` to perform no upload at all.
        UploadSink: Fuaran.UI.Ops.UploadSink.IFuaranUploadSink option
        /// What this render may do: its egress, `Custom` hash floor, CSP
        /// posture and scope, shared in shape with the server context.
        Policy: RenderPolicy
        /// Phase 2547 — when true, `render` returns the element it built last
        /// time for a node it has already rendered under THIS context (by
        /// identity) and the current store write generation, so a host that
        /// keeps unchanged `Node` values across dispatches pays only for what
        /// changed. Off by default; a node rendered under an action sink is
        /// never memoised, because its context is re-stamped per node.
        SubtreeMemo: bool
        /// Phase 2068 — the chart-provenance scope THIS render stamps its lowered
        /// charts under, or `None` for the process default the host installed
        /// (`Charts.installChartProvenance`, which ships `Off`). Declared here so
        /// two renders in one process can stamp under different scopes.
        ChartProvenance: Fuaran.UI.Charts.ChartProvenance option
        /// Phase 2777 (D87) — the layout THIS render draws its lowered charts
        /// in, or `None` (the default) to measure: each chart then draws both
        /// layouts on its first render, as the server does, and the one its
        /// container's width chooses (`Charts.ChartLayout.ofWidth`) from then
        /// on, re-lowering when the container crosses the threshold.
        ChartLayout: Fuaran.UI.Charts.ChartLayout option
    }

    interface RenderPrimitives.IRenderCtx<'Msg> with
        member this.Sources = this.Sources
        member this.Runtime = this.Runtime
        member this.VisAdapter = this.VisAdapter
        member this.Dispatch = this.Dispatch
        member this.TelemetrySink = this.TelemetrySink
        member this.InErrorBoundary = this.InErrorBoundary
        member this.Fragments = this.Fragments
        member this.ExpandingFragments = this.ExpandingFragments
        member this.SessionContext = this.SessionContext
        member this.ActionSink = this.ActionSink
        member this.CurrentNodeId = this.CurrentNodeId
        member this.UploadSink = this.UploadSink
        member this.Policy = this.Policy
        member this.SubtreeMemo = this.SubtreeMemo
        member this.ChartProvenance = this.ChartProvenance
        member this.ChartLayout = this.ChartLayout

        member this.WithInErrorBoundary(flag) =
            { this with InErrorBoundary = flag } :> RenderPrimitives.IRenderCtx<'Msg>

        member this.WithExpandingFragment(fid) =
            { this with
                ExpandingFragments = Set.add fid this.ExpandingFragments }
            :> RenderPrimitives.IRenderCtx<'Msg>

        member this.WithSources(s) =
            { this with Sources = s } :> RenderPrimitives.IRenderCtx<'Msg>

        member this.WithCurrentNodeId(nid) =
            { this with CurrentNodeId = nid } :> RenderPrimitives.IRenderCtx<'Msg>

        member _.ActiveThemeScope = Map.empty

        member this.WithThemeScope(s) =
            if Map.isEmpty s then
                this :> RenderPrimitives.IRenderCtx<'Msg>
            else
                RenderMemo.ScopedRenderCtx(this :> RenderPrimitives.IRenderCtx<'Msg>, s)
                :> RenderPrimitives.IRenderCtx<'Msg>

        member this.UnwrapBase() = box this

[<RequireQualifiedAccess>]
module SubtreeMemo =
    type RenderEnv =
        { Sources: BindingResolver.BindingSources
          Runtime: Runtime.IFuaranRuntime
          VisAdapter: obj
          Dispatch: obj
          TelemetrySink: IFuaranTelemetrySink option
          Fragments: obj
          SessionContext: Map<string, string>
          UploadSink: Fuaran.UI.Ops.UploadSink.IFuaranUploadSink option
          Policy: RenderPolicy
          InErrorBoundary: bool
          ChartProvenance: Fuaran.UI.Charts.ChartProvenance option
          ChartLayout: Fuaran.UI.Charts.ChartLayout option }

    let envOf (ctx: RenderContext<'Msg>) : RenderEnv =
        { Sources = ctx.Sources
          Runtime = ctx.Runtime
          VisAdapter = box ctx.VisAdapter |> Unchecked.nonNull
          Dispatch = box ctx.Dispatch |> Unchecked.nonNull
          TelemetrySink = ctx.TelemetrySink
          Fragments = box ctx.Fragments |> Unchecked.nonNull
          SessionContext = ctx.SessionContext
          UploadSink = ctx.UploadSink
          Policy = ctx.Policy
          InErrorBoundary = ctx.InErrorBoundary
          ChartProvenance = ctx.ChartProvenance
          ChartLayout = ctx.ChartLayout }

    let sameEnv (a: RenderEnv) (b: RenderEnv) : bool =
        obj.ReferenceEquals(a, b)
        || (RenderMemo.SubtreeMemoCore.sameSources a.Sources b.Sources
            && obj.ReferenceEquals(a.Runtime, b.Runtime)
            && obj.ReferenceEquals(a.VisAdapter, b.VisAdapter)
            && obj.ReferenceEquals(a.Dispatch, b.Dispatch)
            && RenderMemo.SubtreeMemoCore.sameOptRefVal a.TelemetrySink b.TelemetrySink
            && obj.ReferenceEquals(a.Fragments, b.Fragments)
            && obj.ReferenceEquals(a.SessionContext, b.SessionContext)
            && RenderMemo.SubtreeMemoCore.sameOptRefVal a.UploadSink b.UploadSink
            && RenderMemo.SubtreeMemoCore.sameRenderPolicy a.Policy b.Policy
            && a.InErrorBoundary = b.InErrorBoundary
            && a.ChartProvenance = b.ChartProvenance
            && a.ChartLayout = b.ChartLayout)

    type Entry =
        { Context: obj
          Generation: int
          Element: RenderedElement }

    let private sameContextOrEnv (held: obj) (current: obj) : bool =
        if obj.ReferenceEquals(held, current) then
            true
        else
            match held, current with
            | (:? RenderEnv as a), (:? RenderEnv as b) -> sameEnv a b
            | _ -> false

    let hit (entry: Entry option) (context: obj) (generation: int) : RenderedElement option =
        match entry with
        | Some e when sameContextOrEnv e.Context context && e.Generation = generation -> Some e.Element
        | _ -> None

    let tryGet (node: obj) : Entry option =
        RenderMemo.WeakTable.tryGet RenderMemo.SubtreeMemoCore.table node
        |> Option.map unbox<Entry>

    let set (node: obj) (entry: Entry) : unit =
        RenderMemo.WeakTable.set RenderMemo.SubtreeMemoCore.table node (box entry)

[<RequireQualifiedAccess>]
module ChartLoweringMemo =
    [<RequireQualifiedAccess>]
    type RowKey =
        | Identity
        | Rows of obj[]
        | Unkeyed

    let rowKeyOf (rows: Row seq) : RowKey =
        match box rows with
        | :? (Row list) -> RowKey.Identity
        | :? BindingResolver.TableRows -> RowKey.Identity
        | :? (Row[]) as indexed -> RowKey.Rows(Array.map box indexed)
        | :? ResizeArray<Row> as indexed -> RowKey.Rows(indexed |> Seq.map box |> Array.ofSeq)
        | _ -> RowKey.Unkeyed

    type Entry =
        { Rows: obj
          RowKey: RowKey
          Limits: Fuaran.UI.ChartContract.ChartLimits
          XTitle: TextSource option
          YTitle: TextSource option
          Staged: obj }

    let private sameRows (held: RowKey) (now: RowKey) : bool =
        match held, now with
        | RowKey.Identity, RowKey.Identity -> true
        | RowKey.Rows a, RowKey.Rows b ->
            a.Length = b.Length
            && Array.forall2 (fun (x: obj) (y: obj) -> obj.ReferenceEquals(x, y)) a b
        | _ -> false

    let hit
        (entry: Entry option)
        (rows: obj)
        (rowKey: RowKey)
        (limits: Fuaran.UI.ChartContract.ChartLimits)
        (xTitle: TextSource option)
        (yTitle: TextSource option)
        : obj option =
        match entry with
        | Some e when
            obj.ReferenceEquals(e.Rows, rows)
            && sameRows e.RowKey rowKey
            && e.Limits = limits
            && RenderMemo.ChartLoweringMemoCore.sameAxisTitle e.XTitle xTitle
            && RenderMemo.ChartLoweringMemoCore.sameAxisTitle e.YTitle yTitle
            ->
            Some e.Staged
        | _ -> None

    let tryGet (spec: obj) : Entry option =
        RenderMemo.WeakTable.tryGet RenderMemo.ChartLoweringMemoCore.table spec
        |> Option.map unbox<Entry>

    let set (spec: obj) (entry: Entry) : unit =
        RenderMemo.WeakTable.set RenderMemo.ChartLoweringMemoCore.table spec (box entry)

    let stageVia<'Msg, 'Staged>
        (stageUnder: Fuaran.UI.ChartContract.ChartLimits -> ChartSpec<'Msg> -> Row seq -> 'Staged)
        (keySpec: ChartSpec<'Msg>)
        (keyRows: Row seq)
        (limits: Fuaran.UI.ChartContract.ChartLimits)
        (spec: ChartSpec<'Msg>)
        (rows: Row seq)
        : 'Staged =
        match rowKeyOf keyRows with
        | RowKey.Unkeyed -> stageUnder limits spec rows
        | rowKey ->
            match hit (tryGet (box keySpec)) (box keyRows) rowKey limits spec.XTitle spec.YTitle with
            | Some staged -> unbox<'Staged> staged
            | None ->
                let staged = stageUnder limits spec rows

                set
                    (box keySpec)
                    { Rows = box keyRows
                      RowKey = rowKey
                      Limits = limits
                      XTitle = spec.XTitle
                      YTitle = spec.YTitle
                      Staged = box staged }

                staged

let private chartStager: RenderPrimitives.IChartStager =
    { new RenderPrimitives.IChartStager with
        member _.StageVia stageUnder keySpec keyRows limits spec rows =
            ChartLoweringMemo.stageVia stageUnder keySpec keyRows limits spec rows }

#if FABLE_COMPILER
[<Fable.Core.AttachMembers>]
#endif
type InnerHtmlPropCache<'V>(capacity: int) =
    let lru = Fuaran.UI.FragmentMemo.BoundedLru<'V>(capacity)

    member _.Capacity = lru.Capacity
    member _.Count = lru.Count

    member _.GetOrAdd(key: string, create: string -> 'V) : 'V =
        match lru.TryGet key with
        | Some existing -> existing
        | None ->
            let created = create key
            lru.Set(key, created)
            created

    member _.TryGet(key: string) : 'V option = lru.TryGet key
    member _.Clear() : unit = lru.Clear()
#if FABLE_COMPILER
    member _.clear() : unit = lru.Clear()
#endif

let emitPlan (p: ElementPlan.Plan<RenderedElement>) : RenderedElement = RenderPrimitives.emitPlan p

let reconciliationKey (declared: string option) (index: int) : string =
    RenderPrimitives.reconciliationKey declared index

let applyDispatchGateOutcome
    (runtime: Runtime.IFuaranRuntime)
    (descriptor: Runtime.ActionDescriptor)
    (effect: unit -> unit)
    : Result<unit, string> =
    RenderPrimitives.applyDispatchGateOutcome runtime descriptor effect

let applyDispatchGate
    (runtime: Runtime.IFuaranRuntime)
    (descriptor: Runtime.ActionDescriptor)
    (effect: unit -> unit)
    : unit =
    RenderPrimitives.applyDispatchGate runtime descriptor effect

let treeStateWriteOutcome (runtime: Runtime.IFuaranRuntime) (key: string) (write: unit -> unit) : Result<unit, string> =
    RenderPrimitives.treeStateWriteOutcome runtime key write

let treeStateWrite (runtime: Runtime.IFuaranRuntime) (key: string) (write: unit -> unit) : unit =
    RenderPrimitives.treeStateWrite runtime key write

let switchAdvanceWriter
    (runtime: Runtime.IFuaranRuntime)
    (scope: string option)
    (binding: Binding<'T>)
    : (string -> Result<unit, string>) option =
    RenderPrimitives.switchAdvanceWriter runtime scope binding

let treeNavigateOutcome
    (runtime: Runtime.IFuaranRuntime)
    (policy: Sanitize.EgressPolicy)
    (route: string)
    (navigate: string -> unit)
    : Result<unit, string> =
    RenderPrimitives.treeNavigateOutcome runtime policy route navigate

let performNavigation (runtime: Runtime.IFuaranRuntime) (target: NavigateTarget) (safeRoute: string) : unit =
    RenderPrimitives.performNavigation runtime target safeRoute

let treeNavigate
    (runtime: Runtime.IFuaranRuntime)
    (policy: Sanitize.EgressPolicy)
    (route: string)
    (navigate: string -> unit)
    : unit =
    RenderPrimitives.treeNavigate runtime policy route navigate

let treeCallOutcome
    (runtime: Runtime.IFuaranRuntime)
    (policy: Sanitize.EgressPolicy)
    (endpoint: string)
    (call: string -> unit)
    : Result<unit, string> =
    RenderPrimitives.treeCallOutcome runtime policy endpoint call

let treeInvokeOutcome
    (runtime: Runtime.IFuaranRuntime)
    (invoker: string -> (string * string) list -> Fuaran.UI.Types.Deferred<obj>)
    (capabilityId: string)
    (args: (string * string) list)
    : Result<unit, string> =
    RenderPrimitives.treeInvokeOutcome runtime invoker capabilityId args

let interpretOperation
    (ctx: RenderContext<'Msg>)
    (affordanceId: string)
    (nodePath: string)
    (action: Action<'Msg>)
    : ActionOutcome =
    RenderPrimitives.interpretOperation ctx affordanceId nodePath action

let fieldChange
    (ctx: RenderContext<'Msg>)
    (onChange: ('v -> Action<'Msg>) option)
    (binding: Binding<'T>)
    (write: obj option)
    (v: 'v)
    : unit =
    RenderControls.fieldChange ctx onChange binding write v

let pairFieldChange
    (ctx: RenderContext<'Msg>)
    (onChange: ('v -> Action<'Msg>) option)
    (binding: Binding<'T>)
    (pair: obj)
    (v: 'v)
    : unit =
    RenderControls.pairFieldChange ctx onChange binding pair v

let rangeInputHandlers
    (ctx: RenderContext<'Msg>)
    (onChange: (float * float -> Action<'Msg>) option)
    (binding: Binding<'T>)
    (current: RangePair)
    : (float -> unit) * (float -> unit) =
    RenderControls.rangeInputHandlers ctx onChange binding current

let dateRangeInputHandlers
    (ctx: RenderContext<'Msg>)
    (onChange: (string * string -> Action<'Msg>) option)
    (binding: Binding<'T>)
    (current: DateTimeRangePair)
    : (string -> unit) * (string -> unit) =
    RenderControls.dateRangeInputHandlers ctx onChange binding current

let gridCellCommit
    (ctx: RenderContext<'Msg>)
    (spec: DataGridSpec<'Msg>)
    (resolvedRows: Row list)
    (displayed: (int * Row) list)
    (rowOffset: int)
    (dest: Binding<Row seq>)
    : int -> string -> CellValue -> unit =
    RenderDocument.gridCellCommit ctx spec resolvedRows displayed rowOffset dest

let gridPasteCommit
    (ctx: RenderContext<'Msg>)
    (spec: DataGridSpec<'Msg>)
    (resolvedRows: Row list)
    (displayed: (int * Row) list)
    (rowOffset: int)
    (dest: Binding<Row seq>)
    : int -> int -> string -> bool =
    RenderDocument.gridPasteCommit ctx spec resolvedRows displayed rowOffset dest

let collectFragments<'Msg> (acc: Map<FragmentId, Node<'Msg>>) (node: Node<'Msg>) : Map<FragmentId, Node<'Msg>> =
    RenderMemo.collectFragments acc node

type PreparedTree<'Msg> =
    { Node: Node<'Msg>
      Facts: Fuaran.UI.BindingWalk.RenderFacts<'Msg>
      Fragments: Map<FragmentId, Node<'Msg>> }

/// Builders over `RenderContext`. Every entry point below, the `Mount` guest
/// context and the catalog build their context here; a host adjusts the
/// result with `with` rather than spelling out the record.
[<RequireQualifiedAccess>]
module RenderContext =

    /// The pre-render pass over `node`, for `ofPrepared`. A host that renders
    /// one tree repeatedly holds this; a tree built fresh pays it once per
    /// render, in one walk (`BindingWalk.renderFacts`).
    let prepare (node: Node<'Msg>) : PreparedTree<'Msg> =
        let facts = Fuaran.UI.BindingWalk.renderFacts node

        { Node = node
          Facts = facts
          Fragments = FragmentExpansion.registryOf FragmentId node facts.Fragments }

    /// The context for rendering a prepared tree against `sources`, dispatching
    /// to `dispatch`. The state seeds are laid under `sources.State` and the
    /// fragment registry taken from `prepared`, so nothing here walks the tree,
    /// and every other field is pinned to its convenience default: the
    /// diagnostic runtime, the no-op visualisation adapter, no telemetry, action
    /// or upload sink, an empty session context, and `RenderPolicy.defaults`
    /// (default-deny egress, the process hash floor, `Permissive` CSP, the root
    /// scope).
    /// Cached per-`'Msg` singleton for `VisAdapter.noOp<'Msg>` (Phase 3041),
    /// so repeated `RenderContext.ofPrepared` / `create` calls share the same
    /// default adapter identity instead of allocating a fresh one per render
    /// (which previously defeated `SubtreeMemo` and `sameContextButSources`).
    type private NoOpVisCache<'Msg>() =
        static member val Instance: VisAdapter.IVisualisationAdapter<'Msg> = VisAdapter.noOp<'Msg>

    let ofPrepared
        (prepared: PreparedTree<'Msg>)
        (sources: BindingResolver.BindingSources)
        (dispatch: 'Msg -> unit)
        : RenderContext<'Msg> =
        { Sources = StateSeeds.applyFacts prepared.Facts prepared.Node sources
          Runtime = Runtime.diagnostic
          VisAdapter = NoOpVisCache<'Msg>.Instance
          Dispatch = dispatch
          TelemetrySink = None
          InErrorBoundary = false
          Fragments = prepared.Fragments
          ExpandingFragments = Set.empty
          SessionContext = Map.empty
          ActionSink = None
          CurrentNodeId = None
          UploadSink = None
          Policy = RenderPolicy.defaults
          SubtreeMemo = false
          ChartProvenance = None
          ChartLayout = None }

    /// `ofPrepared` over a pass made for this call.
    let create
        (sources: BindingResolver.BindingSources)
        (dispatch: 'Msg -> unit)
        (node: Node<'Msg>)
        : RenderContext<'Msg> =
        ofPrepared (prepare node) sources dispatch

    /// `ctx` rendered under the runtime scope `scopeId` (Phase 266, §4o): the
    /// scope's `StateStore.forScope` snapshot is merged over `Sources.State`
    /// (scoped values winning over furnished ones, which win over seeds) and
    /// `Policy.Scope` routes `Action.SetState` writes to that isolated store.
    /// Setting `Policy.Scope` alone skips the snapshot merge, so a scoped
    /// render goes through here.
    let inScope (scopeId: string) (ctx: RenderContext<'Msg>) : RenderContext<'Msg> =
        let scopedState =
            (StateStore.forScope scopeId).Snapshot()
            |> Map.fold (fun acc k v -> Map.add k v acc) ctx.Sources.State

        { ctx with
            Sources =
                { ctx.Sources with State = scopedState }
                |> BindingResolver.propagateComputeEvaluator ctx.Sources
            Policy = { ctx.Policy with Scope = Some scopeId } }


type KeyChannel =
    | StateChannel
    | FilterChannel
    | SelectionChannel
    | QueryChannel

let private keysOn (channel: KeyChannel) (keys: Fuaran.UI.BindingWalk.ReactiveKeys) : Set<string> =
    match channel with
    | StateChannel -> keys.State
    | FilterChannel -> keys.Filter
    | SelectionChannel -> keys.Selection
    | QueryChannel -> keys.Query

/// Reactive keys a single binding reads on `channel`.
let keysOfBinding<'T> (channel: KeyChannel) (binding: Binding<'T>) : string list =
    Fuaran.UI.BindingWalk.usesOfBinding binding
    |> Fuaran.UI.BindingWalk.reactiveKeysOf
    |> keysOn channel
    |> Set.toList

/// Reactive keys a `TextSource` reads on `channel`.
let keysOfText (channel: KeyChannel) (text: TextSource) : string list =
    Fuaran.UI.BindingWalk.usesOfText text
    |> Fuaran.UI.BindingWalk.reactiveKeysOf
    |> keysOn channel
    |> Set.toList

/// Every reactive key in the tree rooted at `node`, on all four channels, from
/// one walk.
let collectReactiveKeys<'Msg> (node: Node<'Msg>) : Fuaran.UI.BindingWalk.ReactiveKeys =
    (Fuaran.UI.BindingWalk.renderFacts node).Keys

/// Every reactive key on `channel` in the tree rooted at `node`.
let collectKeys<'Msg> (channel: KeyChannel) (node: Node<'Msg>) : Set<string> =
    collectReactiveKeys node |> keysOn channel

/// State keys referenced by a single binding.
let stateKeysOfBinding<'T> (binding: Binding<'T>) : string list = keysOfBinding StateChannel binding

/// State keys referenced by a `TextSource`.
let stateKeysOfText (text: TextSource) : string list = keysOfText StateChannel text

/// Every `Binding.State` key the tree rooted at `node` reads.
let collectStateKeys<'Msg> (node: Node<'Msg>) : Set<string> = collectKeys StateChannel node

/// Filter names referenced by a single binding (Phase 423).
let filterKeysOfBinding<'T> (binding: Binding<'T>) : string list = keysOfBinding FilterChannel binding

/// Filter names referenced by a `TextSource`.
let filterKeysOfText (text: TextSource) : string list = keysOfText FilterChannel text

/// Every `Binding.Filter` name the tree rooted at `node` reads (Phase 423).
let collectFilterKeys<'Msg> (node: Node<'Msg>) : Set<string> = collectKeys FilterChannel node

/// Selection node-ids referenced by a single binding (Phase 427).
let selectionKeysOfBinding<'T> (binding: Binding<'T>) : string list = keysOfBinding SelectionChannel binding

/// Selection node-ids referenced by a `TextSource`.
let selectionKeysOfText (text: TextSource) : string list = keysOfText SelectionChannel text

/// Every `Binding.Selection` producer node-id the tree rooted at `node` reads (Phase 427).
let collectSelectionKeys<'Msg> (node: Node<'Msg>) : Set<string> = collectKeys SelectionChannel node

/// Query names referenced by a single binding (Phase 428).
let queryKeysOfBinding<'T> (binding: Binding<'T>) : string list = keysOfBinding QueryChannel binding

/// Every `Binding.Query` name the tree rooted at `node` reads (Phase 428).
let collectQueryKeys<'Msg> (node: Node<'Msg>) : Set<string> = collectKeys QueryChannel node


let expandFragment (prefix: string) (body: Node<'Msg>) : Node<'Msg> = RenderMemo.expandFragment prefix body

let expandFragmentUncached (prefix: string) (body: Node<'Msg>) : Node<'Msg> =
    RenderMemo.expandFragmentUncached prefix body

type ReaderBoundary<'Msg> =
    { Node: Node<'Msg>
      Keys: Fuaran.UI.BindingWalk.ReactiveKeys }

[<RequireQualifiedAccess>]
module ReaderBoundaries =
    let plan
        (surfaceKeys: Fuaran.UI.BindingWalk.ReactiveKeys)
        (entries: Fuaran.UI.BindingWalk.ReaderEntry<'Msg> list)
        : ReaderBoundary<'Msg> list =
        RenderMemo.planReaderBoundaries surfaceKeys entries
        |> List.map (fun (n, k) -> { Node = n; Keys = k })

    let rerenderedBy
        (channel: KeyChannel)
        (key: string)
        (boundaries: ReaderBoundary<'Msg> list)
        : ReaderBoundary<'Msg> list =
        boundaries |> List.filter (fun b -> Set.contains key (keysOn channel b.Keys))

    let renderCount () : int = RenderMemo.currentBoundaryRenders ()

type GuestSeamContext =
    {
        /// The guest's runtime scope id (`MountSpec.ScopeId`).
        ScopeId: string
        /// The capabilities the mount DECLARES for the guest
        /// (`MountSpec.Capabilities`). A gate reads these as a *request*, not a
        /// grant — deciding what to allow is the host policy's job.
        Capabilities: string list
        /// The guest channel as the renderer will ACTUALLY honour it (Phase
        /// 783). Its `Direction` is `OutOnly` unless the tree declared `TwoWay`
        /// AND the seam granted it via `GrantTwoWay` (Phase 2135) — never simply
        /// what the tree declared, and never more than it declared.
        Channel: GuestChannel
        /// What the TREE asked for (Phase 783). `ChannelDirection` is a required
        /// wire field, so a hostile tree simply writes `TwoWay`; `OutOnly` was
        /// only ever the default of the *authoring* smart constructor, and no
        /// host-side clamp existed. The renderer now clamps, and hands the
        /// policy both values: `Channel` is what will happen, this is what was
        /// requested. A gate deciding `GrantTwoWay` reads this one; it is only
        /// ever consulted when this is `TwoWay` (Phase 2135).
        DeclaredDirection: ChannelDirection
    }

/// Host-pluggable capability seam for rendered `Mount` guests (§4o).
///
/// Installed once by the host via `installGuestSeam`; the `Mount` arm consults
/// it for **every** guest it renders, so a guest reached through the plain
/// render path is gated by the same policy as one an orchestration tier mounts
/// and drives itself.
///
/// - `WrapRuntime ctx hostRuntime` returns the `IFuaranRuntime` the guest gets.
///   A capability-scoping host returns a restricted runtime (deny the effects
///   the mount did not declare); returning `hostRuntime` unchanged is the
///   identity policy.
/// - `GateBubble ctx rawBubble` returns the function the guest's dispatches run
///   through. `rawBubble` is the renderer's own bridge — it runs the mount's
///   `OnBubble` in the HOST context (or does nothing when no bubble channel is
///   wired). A gate may drop, transform, or pass through; returning `rawBubble`
///   unchanged is the identity policy.
///
/// Both members are consulted per rendered mount, not per host, so a policy may
/// vary by scope id / capability set without reinstalling.
/// - `GrantTwoWay ctx` decides whether a mount that DECLARED `TwoWay` gets it
///   (Phase 783). It is consulted only for such a mount (Phase 2135): an
///   `OutOnly` declaration is never upgraded, whatever the seam would answer —
///   two-way needs BOTH the declaration and the grant. `ctx.DeclaredDirection`
///   is what the tree asked for and `ctx.Channel` is the clamped `OutOnly` the
///   renderer will otherwise use.
///   `TwoWay` is a HOST GRANT: the wire cannot confer it, because
///   `ChannelDirection` is a required wire field a decoded tree fills in itself.
///   `fun _ -> false` is the safe policy and the one to write unless a specific
///   mount genuinely needs host→guest push.
type GuestSeam =
    { WrapRuntime: GuestSeamContext -> Runtime.IFuaranRuntime -> Runtime.IFuaranRuntime
      GateBubble: GuestSeamContext -> (obj -> unit) -> (obj -> unit)
      GrantTwoWay: GuestSeamContext -> bool }

/// The installed guest seam. `None` is the default, and since Phase 783 it means
/// the guest is UNPRIVILEGED: it receives a `Runtime.UnprivilegedGuestRuntime`
/// (every capability refused, refusals recorded) and an `OutOnly` channel. It
/// previously meant the guest received the HOST's runtime unwrapped, which is
/// the opposite of what "no policy installed" should mean.
/// Private + set through `installGuestSeam` / `clearGuestSeam` because the
/// installing host lives in another assembly, which is the one way this differs
/// from `renderGuestHook` (set once, in-module, at init).
let mutable private guestSeam: GuestSeam option = None

/// Install the host's guest capability policy. Idempotent-by-replacement: a
/// second call replaces the first (there is one policy per process, as there is
/// one `StateStore`). Call before the first render that may reach a `Mount`.
let installGuestSeam (seam: GuestSeam) : unit = guestSeam <- Some seam

/// Remove any installed guest seam, restoring the ungated default. Exists for
/// host teardown and for test isolation — a test that installs a seam must clear
/// it, or the policy bleeds into every later case in the process.
let clearGuestSeam () : unit = guestSeam <- None

/// The currently-installed guest seam, if any. Read-only introspection for a
/// host that needs to know whether it (or another component) already installed
/// one before replacing it.
let currentGuestSeam () : GuestSeam option = guestSeam

// ─── The guest's own binding sources (Phase 3176) ───────────────────────────
//
// The loader seam (`IFuaranRuntime.TryLoadGuest`) answers a scope with a tree
// and nothing else, so a guest was drawn with the HOST's binding sources: its
// own query tables, state seeds and locale had no way in, and the host's state
// sat over the guest's seeds. Widening `TryLoadGuest` would break every runtime,
// so the sources arrive through a hook installed beside it, in the shape of the
// guest seam above: a module-level `mutable` holding an `option`, consulted by
// the `Mount` arm, and `None` by default, so a host that installs nothing draws
// every mount exactly as before.

/// The installed guest-sources hook: given a mount's scope id and the tree the
/// `Mount` arm is about to draw for it (the one `TryLoadGuest` answered), the
/// binding sources that tree's bindings read, or `None` for the host's own.
/// The tree is handed over so a hook can answer for the tree it knows by
/// reference rather than for whatever is drawn under a scope id, which is a name
/// any mount may write. `None` (the default) leaves every guest on the host's
/// sources.
let mutable private guestSources: (string -> Node<obj> -> BindingResolver.BindingSources option) option =
    None

/// Install the guest-sources hook: the `Mount` arm asks it for each guest it
/// draws, before it falls back to the host's sources. Replaces any hook already
/// installed (one per process, as the guest seam is); a hook that composes with
/// one installed before it reads `currentGuestSources` first.
let installGuestSources (sourcesOf: string -> Node<obj> -> BindingResolver.BindingSources option) : unit =
    guestSources <- Some sourcesOf

/// Remove any installed guest-sources hook, so every guest reads its host's
/// sources again. For host teardown and test isolation.
let clearGuestSources () : unit = guestSources <- None

/// The currently-installed guest-sources hook, if any.
let currentGuestSources () : (string -> Node<obj> -> BindingResolver.BindingSources option) option = guestSources

/// The sources `guestTree`, drawn under `scopeId`, reads: the hook's answer,
/// else `hostSources`.
let private sourcesForGuest
    (scopeId: string)
    (guestTree: Node<obj>)
    (hostSources: BindingResolver.BindingSources)
    : BindingResolver.BindingSources =
    match guestSources with
    | Some sourcesOf ->
        match sourcesOf scopeId guestTree with
        | Some own -> own
        | None -> hostSources
    | None -> hostSources


type GuestThemePolicy = Theme.GuestThemePolicy

let mutable private guestThemePolicy: (string -> Node<obj> option -> GuestThemePolicy) option =
    None

let installGuestThemePolicy (policyOf: string -> Node<obj> option -> GuestThemePolicy) : unit =
    guestThemePolicy <- Some policyOf

let clearGuestThemePolicy () : unit = guestThemePolicy <- None

let currentGuestThemePolicy () : (string -> Node<obj> option -> GuestThemePolicy) option = guestThemePolicy

let private resolveGuestTheme
    (scopeId: string)
    (guestTree: Node<obj> option)
    (activeThemeScope: Map<string, string>)
    : Theme.GuestThemeResolution =
    let policy =
        match guestThemePolicy with
        | Some f -> f scopeId guestTree
        | None -> Theme.GuestThemePolicy.Isolate

    Theme.resolveGuestThemePolicy policy None activeThemeScope

let private resolveGuestMountPolicy
    (scopeId: string)
    (capabilities: string list)
    (clampedChannel: GuestChannel)
    (declaredDirection: ChannelDirection)
    (hostRuntime: Runtime.IFuaranRuntime)
    (rawBubble: obj -> unit)
    : RenderMemo.GuestPolicyResolution =
    let clampedCtx: GuestSeamContext =
        { ScopeId = scopeId
          Capabilities = capabilities
          Channel = clampedChannel
          DeclaredDirection = declaredDirection }

    let seamOpt = currentGuestSeam ()

    let granted =
        match seamOpt with
        | Some seam when declaredDirection = ChannelDirection.TwoWay -> seam.GrantTwoWay clampedCtx
        | _ -> false

    let effectiveChannel =
        if granted then
            { clampedChannel with
                Direction = ChannelDirection.TwoWay }
        else
            clampedChannel

    let seamCtx =
        { clampedCtx with
            Channel = effectiveChannel }

    let guestRuntime, guestDispatch =
        match seamOpt with
        | Some seam -> seam.WrapRuntime seamCtx hostRuntime, seam.GateBubble seamCtx rawBubble
        | None -> Runtime.UnprivilegedGuestRuntime(hostRuntime, scopeId) :> Runtime.IFuaranRuntime, rawBubble

    { Granted = granted
      GuestRuntime = guestRuntime
      GuestDispatch = guestDispatch }

let private prepareGuestMount
    (hostCtx: RenderPrimitives.IRenderCtx<'Msg>)
    (scopeId: string)
    (guestTree: Node<obj>)
    (guestRuntime: Runtime.IFuaranRuntime)
    (guestDispatch: obj -> unit)
    : RenderMemo.PreparedGuestMount =
    let guestSources = sourcesForGuest scopeId guestTree hostCtx.Sources
    let guestPrepared = RenderContext.prepare guestTree

    let guestCtx: RenderContext<obj> =
        { (RenderContext.ofPrepared guestPrepared guestSources guestDispatch
           |> RenderContext.inScope scopeId) with
            Runtime = guestRuntime
            TelemetrySink = hostCtx.TelemetrySink
            SessionContext = hostCtx.SessionContext
            ActionSink = hostCtx.ActionSink
            CurrentNodeId = hostCtx.CurrentNodeId
            UploadSink = hostCtx.UploadSink
            Policy =
                { hostCtx.Policy with
                    Scope = Some scopeId } }

    { GuestNode = guestPrepared.Node
      GuestKeys = guestPrepared.Facts.Keys
      RebuildScopedSources =
        fun () ->
            (RenderContext.ofPrepared guestPrepared guestSources guestCtx.Dispatch
             |> RenderContext.inScope scopeId)
                .Sources
      GuestCtx = guestCtx :> RenderPrimitives.IRenderCtx<obj> }

let chartPointSelected<'Msg>
    (dispatch: Action<'Msg> -> unit)
    (nodeId: string)
    (spec: ChartSpec<'Msg>)
    (row: Row)
    : unit =
    RenderMemo.chartPointSelected dispatch nodeId spec row

let gridRowSelected<'Msg> (dispatch: Action<'Msg> -> unit) (nodeId: string) (spec: GridSpec<'Msg>) (row: Row) : unit =
    RenderMemo.gridRowSelected dispatch nodeId spec row

let chartPointClick<'Msg>
    (dispatch: Action<'Msg> -> unit)
    (nodeId: string)
    (spec: ChartSpec<'Msg>)
    (rows: Row list)
    (markId: string)
    : unit =
    RenderMemo.chartPointClick dispatch nodeId spec rows markId

let rec private renderKind
    (ctx: RenderPrimitives.IRenderCtx<'Msg>)
    (parentNodeId: string)
    (state: StateBehaviour<'Msg>)
    (style: SemanticStyle)
    (kind: NodeKind<'Msg>)
    (semanticAttrs: (string * string) list)
    : RenderedElement =
    let renderChild: RenderPrimitives.ChildRenderer<'Msg> =
        fun iCtx child -> renderCtx iCtx child

    match kind with
    | NodeKind.Box spec -> RenderLayout.renderBox renderChild ctx parentNodeId spec
    | NodeKind.SplitPanel spec -> RenderLayout.renderSplitPanel renderChild ctx parentNodeId spec
    | NodeKind.Tabs spec -> RenderLayout.renderTabs renderChild ctx parentNodeId spec
    | NodeKind.SummaryList spec -> RenderLayout.renderSummaryList renderChild ctx parentNodeId spec
    | NodeKind.Disclosure spec -> RenderLayout.renderDisclosure renderChild ctx parentNodeId spec
    | NodeKind.Stepper spec -> RenderLayout.renderStepper renderChild ctx parentNodeId spec
    | NodeKind.Modal spec -> RenderLayout.renderModal renderChild ctx parentNodeId spec semanticAttrs
    | NodeKind.ScrollArea spec -> RenderLayout.renderScrollArea renderChild ctx parentNodeId spec
    | NodeKind.Heading spec -> RenderDocument.renderHeading ctx style spec
    | NodeKind.Markdown spec -> RenderDocument.renderMarkdown ctx parentNodeId spec
    | NodeKind.Text spec -> RenderDocument.renderText ctx spec
    | NodeKind.Metric spec -> RenderDocument.renderMetric renderChild ctx parentNodeId state style spec
    | NodeKind.Badge spec -> RenderDocument.renderBadge ctx style spec
    | NodeKind.Skeleton spec -> RenderDocument.renderSkeleton spec
    | NodeKind.Icon spec -> RenderDocument.renderIcon style spec
    | NodeKind.Callout spec -> RenderLayout.renderCallout ctx style spec
    | NodeKind.Progress spec -> RenderDocument.renderProgress renderChild ctx parentNodeId state style spec
    | NodeKind.Sparkline spec -> RenderDataViz.renderSparkline ctx spec
    | NodeKind.Divider spec -> RenderDocument.renderDivider ctx spec
    | NodeKind.Drawing spec -> RenderDataViz.renderDrawing ctx spec
    | NodeKind.LabelValueRow spec -> RenderDocument.renderLabelValueRow renderChild ctx parentNodeId state style spec
    | NodeKind.Fact spec -> RenderDocument.renderFact ctx style spec
    | NodeKind.Link spec -> RenderLayout.renderLink renderChild ctx parentNodeId spec semanticAttrs
    | NodeKind.Image spec -> RenderLayout.renderImage renderChild ctx parentNodeId spec semanticAttrs
    | NodeKind.Media spec -> RenderLayout.renderMedia renderChild ctx parentNodeId spec semanticAttrs
    | NodeKind.Embed spec -> RenderLayout.renderEmbed renderChild ctx parentNodeId spec semanticAttrs
    | NodeKind.Tree spec -> RenderLayout.renderTree ctx spec
    | NodeKind.List spec -> RenderDocument.renderList ctx spec
    | NodeKind.Toast spec -> RenderLayout.renderToast ctx style spec
    | NodeKind.CodeBlock spec -> RenderDocument.renderCodeBlock spec
    | NodeKind.Math spec -> RenderDocument.renderMath spec
    | NodeKind.Button spec -> RenderControls.renderButton ctx parentNodeId style spec semanticAttrs
    | NodeKind.Toggle spec -> RenderControls.renderToggle ctx spec
    | NodeKind.Select spec -> RenderControls.renderSelect ctx spec
    | NodeKind.Form spec -> RenderControls.renderForm renderChild ctx parentNodeId spec
    | NodeKind.Filters spec -> RenderControls.renderFilters ctx spec.Items
    | NodeKind.FileUpload spec -> RenderControls.renderFileUpload ctx parentNodeId spec
    | NodeKind.DataGrid spec -> RenderDataViz.renderDataGrid renderChild ctx parentNodeId state spec
    | NodeKind.Chart spec -> RenderDataViz.renderChart renderChild chartStager ctx parentNodeId state spec
    | NodeKind.Map spec -> RenderDataViz.renderMap renderChild ctx parentNodeId state spec
    | NodeKind.ErrorBoundary spec -> RenderLayout.renderErrorBoundary renderChild ctx parentNodeId kind spec
    | NodeKind.Switch spec -> RenderLayout.renderSwitch renderChild ctx parentNodeId spec
    | NodeKind.Custom customSpec -> RenderLayout.renderCustom renderChild ctx parentNodeId state kind customSpec
    | NodeKind.FragmentDecl _ -> RenderMemo.renderFragmentDecl ()
    | NodeKind.FragmentRef spec -> RenderMemo.renderFragmentRef renderChild ctx parentNodeId spec
    | NodeKind.Mount spec ->
        let hooks: RenderMemo.GuestMountHooks<'Msg> =
            { ResolvePolicy = resolveGuestMountPolicy
              ResolveTheme = resolveGuestTheme
              PrepareGuest = prepareGuestMount }

        RenderLayout.renderMount hooks ctx parentNodeId spec

and private renderCtx (iCtx: RenderPrimitives.IRenderCtx<'Msg>) (node: Node<'Msg>) : RenderedElement =
    match RenderMemo.placeBoundary iCtx node with
    | Some boundary -> boundary
    | None ->
        if Map.isEmpty iCtx.ActiveThemeScope then
            renderMemoised (unbox<RenderContext<'Msg>> (iCtx.UnwrapBase())) node
        else
            fst (RenderMemo.renderUnmemoisedTrackedWith renderKind iCtx node)

and render (ctx: RenderContext<'Msg>) (node: Node<'Msg>) : RenderedElement =
    match RenderMemo.placeBoundary ctx node with
    | Some boundary -> boundary
    | None -> renderMemoised ctx node

and private renderMemoised (ctx: RenderContext<'Msg>) (node: Node<'Msg>) : RenderedElement =
    if ctx.SubtreeMemo && ctx.ActionSink.IsNone && Set.isEmpty ctx.ExpandingFragments then
        let generation = StateStore.generation ()
        let env = box (SubtreeMemo.envOf ctx) |> Unchecked.nonNull

        match SubtreeMemo.hit (SubtreeMemo.tryGet (box node)) env generation with
        | Some element -> element
        | None ->
            let element, pending = RenderMemo.renderUnmemoisedTrackedWith renderKind ctx node

            if not pending then
                SubtreeMemo.set
                    (box node)
                    { Context = env
                      Generation = generation
                      Element = element }

            element
    else
        fst (RenderMemo.renderUnmemoisedTrackedWith renderKind ctx node)

do
    RenderMemo.installRenderGuestHook (
        System.Func<RenderPrimitives.IRenderCtx<obj>, Node<obj>, RenderedElement>(fun iCtx n -> renderCtx iCtx n)
    )
#if !FABLE_COMPILER
    ChartHost.ensureDefaultRegistered ()
#endif

let renderBehind (ctx: RenderContext<'Msg>) (view: BehindView<'Msg>) : RenderedElement =
    match view with
    | BehindView.Rendered node -> render ctx node
    | BehindView.Placeholder(kind, required) -> RenderLayout.renderUnknownPlaceholder kind required

let renderWithSources
    (sources: BindingResolver.BindingSources)
    (dispatch: 'Msg -> unit)
    (node: Node<'Msg>)
    : RenderedElement =
    render (RenderContext.create sources dispatch node) node

let renderWithSourcesAndEgress
    (sources: BindingResolver.BindingSources)
    (egressPolicy: Sanitize.EgressPolicy)
    (dispatch: 'Msg -> unit)
    (node: Node<'Msg>)
    : RenderedElement =
    let ctx = RenderContext.create sources dispatch node

    render
        { ctx with
            Policy =
                { ctx.Policy with
                    Egress = egressPolicy } }
        node

let renderWithSourcesAndSink
    (sources: BindingResolver.BindingSources)
    (runtime: Runtime.IFuaranRuntime)
    (telemetrySink: IFuaranTelemetrySink)
    (dispatch: 'Msg -> unit)
    (node: Node<'Msg>)
    : RenderedElement =
    render
        { RenderContext.create sources dispatch node with
            Runtime = runtime
            TelemetrySink = Some telemetrySink }
        node

[<System.Obsolete("Use render { RenderContext.create sources dispatch node with Runtime = runtime; TelemetrySink = Some sink; SessionContext = context } node (Phase 2067).")>]
let renderWithSourcesSinkAndContext
    (sources: BindingResolver.BindingSources)
    (runtime: Runtime.IFuaranRuntime)
    (telemetrySink: IFuaranTelemetrySink)
    (sessionContext: Map<string, string>)
    (dispatch: 'Msg -> unit)
    (node: Node<'Msg>)
    : RenderedElement =
    render
        { RenderContext.create sources dispatch node with
            Runtime = runtime
            TelemetrySink = Some telemetrySink
            SessionContext = sessionContext }
        node

[<System.Obsolete("Use render { RenderContext.create sources dispatch node with Runtime = runtime; TelemetrySink = Some sink; SessionContext = context; ActionSink = actionSink } node (Phase 2067).")>]
let renderWithSourcesSinkContextAndActionSink
    (sources: BindingResolver.BindingSources)
    (runtime: Runtime.IFuaranRuntime)
    (telemetrySink: IFuaranTelemetrySink)
    (sessionContext: Map<string, string>)
    (actionSink: IActionInvocationSink option)
    (dispatch: 'Msg -> unit)
    (node: Node<'Msg>)
    : RenderedElement =
    render
        { RenderContext.create sources dispatch node with
            Runtime = runtime
            TelemetrySink = Some telemetrySink
            SessionContext = sessionContext
            ActionSink = actionSink }
        node

let renderWithSourcesInScope
    (scopeId: string)
    (sources: BindingResolver.BindingSources)
    (runtime: Runtime.IFuaranRuntime)
    (dispatch: 'Msg -> unit)
    (node: Node<'Msg>)
    : RenderedElement =
    render
        { (RenderContext.create sources dispatch node |> RenderContext.inScope scopeId) with
            Runtime = runtime }
        node

let renderWithSourcesInScopeAndSink
    (scopeId: string)
    (sources: BindingResolver.BindingSources)
    (runtime: Runtime.IFuaranRuntime)
    (telemetrySink: IFuaranTelemetrySink)
    (dispatch: 'Msg -> unit)
    (node: Node<'Msg>)
    : RenderedElement =
    render
        { (RenderContext.create sources dispatch node |> RenderContext.inScope scopeId) with
            Runtime = runtime
            TelemetrySink = Some telemetrySink }
        node

let prepareReactive (node: Node<'Msg>) : PreparedTree<'Msg> * ReaderBoundary<'Msg> list =
    let facts, readers = Fuaran.UI.BindingWalk.reactiveRenderFacts node

    { Node = node
      Facts = facts
      Fragments = FragmentExpansion.registryOf FragmentId node facts.Fragments },
    ReaderBoundaries.plan facts.Keys readers

let renderStateReactiveWith
    (configure: RenderContext<'Msg> -> RenderContext<'Msg>)
    (sources: BindingResolver.BindingSources)
    (dispatch: 'Msg -> unit)
    (node: Node<'Msg>)
    : RenderedElement =
#if FABLE_COMPILER
    let prepared, boundaries = prepareReactive node
    let table = RenderMemo.newIdentityTable ()

    for b in boundaries do
        RenderMemo.identitySet table (box b.Node) (box b.Keys)

    RenderMemo.mountStateReactive
        {| liveSources = RenderMemo.liveSourcesOfFacts prepared.Facts prepared.Node sources
           buildCtx =
            fun liveSources ->
                ({ configure (RenderContext.ofPrepared prepared sources dispatch) with
                    Sources = liveSources }
                :> RenderPrimitives.IRenderCtx<'Msg>)
           renderNode = fun iCtx n -> render (unbox<RenderContext<'Msg>> (box iCtx)) n
           node = prepared.Node
           boundaries = table |}
#else
    let ctx = RenderContext.create (RenderMemo.withLiveState sources) dispatch node

    render
        { configure ctx with
            Sources = ctx.Sources }
        node
#endif

let renderStateReactive
    (sources: BindingResolver.BindingSources)
    (dispatch: 'Msg -> unit)
    (node: Node<'Msg>)
    : RenderedElement =
    renderStateReactiveWith id sources dispatch node

let themeStyleElement (theme: Theme) : RenderedElement =
    Html.style [ prop.dangerouslySetInnerHTML (TrustedTypes.html (Theme.toCss theme)) ]

let mutable private installedThemeCharts: ChartTokens option = None

let private installThemeCharts (theme: Theme) : unit =
    if installedThemeCharts <> Some theme.Charts then
        installedThemeCharts <- Some theme.Charts

        for finding in Fuaran.UI.ChartContract.installChartStyleFromTheme theme do
            Diagnostics.warn
                "the theme's chart palette was refused and the default palette is drawn"
                (box (Fuaran.UI.ChartPalette.describe finding))

let renderWithTheme
    (theme: Theme)
    (sources: BindingResolver.BindingSources)
    (dispatch: 'Msg -> unit)
    (node: Node<'Msg>)
    : RenderedElement =
    installThemeCharts theme
    React.Fragment [ themeStyleElement theme; renderWithSources sources dispatch node ]

let themeStyleElementWithCsp (csp: Csp.CspMode) (theme: Theme) : RenderedElement =
    match Csp.nonce csp with
    | Some n ->
        Html.style
            [ prop.custom ("nonce", n)
              prop.dangerouslySetInnerHTML (TrustedTypes.html (Theme.toCss theme)) ]
    | None -> themeStyleElement theme

let renderWithSourcesAndCsp
    (csp: Csp.CspMode)
    (sources: BindingResolver.BindingSources)
    (dispatch: 'Msg -> unit)
    (node: Node<'Msg>)
    : RenderedElement =
    let ctx = RenderContext.create sources dispatch node

    render
        { ctx with
            Policy = { ctx.Policy with Csp = csp } }
        node

let trackStreamingOp
    (op: Fuaran.UI.Ops.Types.TreeOp<'Msg>)
    (policy: MarkdownStreamingPolicy)
    : MarkdownStreamingPolicy =
    RenderMemo.trackStreamingOp op policy

let trackStreamingOps
    (ops: seq<Fuaran.UI.Ops.Types.TreeOp<'Msg>>)
    (policy: MarkdownStreamingPolicy)
    : MarkdownStreamingPolicy =
    RenderMemo.trackStreamingOps ops policy
