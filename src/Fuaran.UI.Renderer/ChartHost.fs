module Fuaran.UI.Renderer.ChartHost

// ============================================================================
//  Fuaran — browser dynamic-import first-party chart host (Phase 3357, D114).
//
//  Decouples `Fuaran.UI.Renderer` from `Charts.fs`, `ChartExploration.fs`,
//  `DrawingCanvas.fs`, and `ChartExplorationControl.fs` under Fable so pages
//  that render no `Chart` or `Sparkline` nodes carry zero chart/canvas bytes
//  in their initial entry chunk:
//
//    - Non-chart trees never invoke the loader and emit zero static imports of
//      `Charts.js`, `ChartExploration.js`, `DrawingCanvas.js`,
//      `ChartExplorationControl.js`, or `Render.ChartBundle.js`.
//    - When a tree encounters a first-party `Chart` (after `VisAdapter.RenderChart`
//      returns `None`, or when chart export controls are offered) or a `Sparkline`
//      before the bundle is installed, this module emits a deterministic loading
//      shell (`.fuaran-chart.fuaran-chart-loading` with `role="status"` and
//      `aria-busy="true"`, or `.fuaran-sparkline` with `aria-busy="true"`) with
//      zero `RenderFailureTelemetry`, triggers a memoised dynamic `import()` of
//      `Render.ChartBundle.js` once, installs the bundle + `markRowResolver`,
//      and re-renders all waiting mounted containers to the full lowered SVG,
//      canvas, and exploration overlay.
//    - Pending renders signal `RenderPrimitives.noteChartPendingDemand ()` so
//      `SubtreeMemo` never caches a pending shell.
//    - Transient import rejections clear the memoised pending slot and emit
//      `Diagnostics.warn` so a subsequent mount or `preload ()` can retry.
//    - Hosts wanting zero-latency first-frame chart rendering call
//      `ChartHost.preload ()` ahead of mount or `ChartHost.register
//      (ChartHost.ofBundle ChartBundle.bundle)`.
//
//  On `.NET` (`#if !FABLE_COMPILER`), the reference `ChartBundle.bundle` is
//  registered synchronously at module initialisation so `.NET` tests,
//  `Render.chartPointClick`, and SSR parity remain 100% synchronous.
// ============================================================================

#nowarn "1182" // unused values in cross-pipeline arms

open Fable.Core
open Fable.Core.JsInterop
open Fuaran.UI.Types
open Fuaran.UI.Renderer.ReactBinding
open Fuaran.UI.Renderer.RenderPrimitives

/// Opaque handle to a loaded first-party chart implementation, obtained from
/// `ChartHost.ofBundle ChartBundle.bundle` or loaded dynamically under Fable.
type ChartRenderer = internal ChartRenderer of IChartImpl

/// Adapt a `ChartBundle.ChartBundle` to a `ChartRenderer`. Uses only a plain
/// record-field read so referencing `ofBundle` in a Fable module never
/// introduces a static runtime import of `Render.ChartBundle.js`.
let ofBundle (bundle: ChartBundle.ChartBundle) : ChartRenderer =
    ChartRenderer(unbox<IChartImpl> bundle.Impl)

let private pendingChartShell () : RenderedElement =
    Html.div
        [ prop.className "fuaran-chart fuaran-chart-loading"
          prop.role "status"
          prop.custom ("aria-busy", "true") ]

let private pendingSparklineShell () : RenderedElement =
    Html.div
        [ prop.className "fuaran-sparkline"
          prop.role "status"
          prop.custom ("aria-busy", "true") ]

let mutable private installed: IChartImpl option = None

#if FABLE_COMPILER
[<Emit("Promise.resolve($0)")>]
let private resolvedPromise (value: 'T) : JS.Promise<'T> = jsNative

[<Emit("$0.then($1)")>]
let private promiseThen (p: JS.Promise<'a>) (onFulfilled: 'a -> 'b) : JS.Promise<'b> = jsNative

[<Emit("$0.then($1, function (e) { $2(e); throw e; })")>]
let private promiseMapOrRecover (p: JS.Promise<'a>) (onFulfilled: 'a -> 'b) (onRejected: obj -> unit) : JS.Promise<'b> =
    jsNative

[<Emit("$0.then($1, $2)")>]
let private promiseObserve (p: JS.Promise<'a>) (onFulfilled: 'a -> unit) (onRejected: obj -> unit) : unit = jsNative

let private defaultChartLoader () : JS.Promise<ChartRenderer> =
    promiseThen (importValueDynamic ChartBundle.bundle) ofBundle

let mutable private chartLoader: unit -> JS.Promise<ChartRenderer> =
    defaultChartLoader

let mutable private pendingLoad: JS.Promise<IChartImpl> option = None
let mutable private loadedRevision = 0
let mutable private nextListenerId = 0
let private listeners = System.Collections.Generic.Dictionary<int, unit -> unit>()

let private notifyListeners () : unit =
    let snapshot = ResizeArray<unit -> unit>(listeners.Count)

    for kv in listeners do
        snapshot.Add kv.Value

    for callback in snapshot do
        callback ()

let private subscribe (listener: unit -> unit) : unit -> unit =
    let id = nextListenerId
    nextListenerId <- id + 1
    listeners[id] <- listener

    fun () -> listeners.Remove id |> ignore

/// Register a synchronous `ChartRenderer` for zero-latency first-frame chart
/// and sparkline rendering and wake any mounted containers waiting on lazy load.
let register (ChartRenderer impl) : unit =
    installed <- Some impl
    RenderMemo.setMarkRowResolver impl
    pendingLoad <- None
    loadedRevision <- loadedRevision + 1
    notifyListeners ()

/// Clear the installed chart implementation and any in-flight dynamic-import
/// promise (primarily for tests verifying lazy loading from a cold state).
let clear () : unit =
    installed <- None
    RenderMemo.clearMarkRowResolver ()
    pendingLoad <- None
    loadedRevision <- loadedRevision + 1

/// True when the first-party chart implementation is installed and ready for
/// synchronous rendering.
let isReady () : bool = installed.IsSome

let private ensureLoaded () : JS.Promise<IChartImpl> =
    match installed with
    | Some impl -> resolvedPromise impl
    | None ->
        match pendingLoad with
        | Some p -> p
        | None ->
            let p =
                promiseMapOrRecover
                    (chartLoader ())
                    (fun (ChartRenderer impl) ->
                        // Preserve any implementation registered synchronously
                        // while the dynamic import was in flight.
                        let active =
                            match installed with
                            | Some existing -> existing
                            | None ->
                                installed <- Some impl
                                RenderMemo.setMarkRowResolver impl
                                impl

                        pendingLoad <- None
                        loadedRevision <- loadedRevision + 1
                        notifyListeners ()
                        active)
                    (fun err ->
                        pendingLoad <- None
                        Diagnostics.warn (sprintf "ChartHost: failed to load chart chunk: %O" err) err)

            pendingLoad <- Some p
            p

/// Preload the browser chart-lowering, canvas-painter, and exploration chunk
/// ahead of first render (Phase 3357, D114). Memoised: concurrent or repeated
/// calls share a single dynamic `import()` and resolve immediately once loaded.
let preload () : JS.Promise<unit> = promiseThen (ensureLoaded ()) ignore

let internal setLoaderForTest (loader: unit -> JS.Promise<ChartRenderer>) : unit =
    chartLoader <- loader
    installed <- None
    RenderMemo.clearMarkRowResolver ()
    pendingLoad <- None
    loadedRevision <- loadedRevision + 1

let internal resetForTest () : unit =
    chartLoader <- defaultChartLoader
    installed <- None
    RenderMemo.clearMarkRowResolver ()
    pendingLoad <- None
    loadedRevision <- loadedRevision + 1

type private PendingChartProps =
    {| renderResolved: IChartImpl -> RenderedElement
       pendingElement: RenderedElement |}

let private pendingChartComponent (props: PendingChartProps) : RenderedElement =
    let rev, setRev = React.useState (fun () -> loadedRevision)

    React.useEffect (
        (fun () ->
            let mutable disposed = false

            let notify () =
                if not disposed then
                    setRev loadedRevision

            let unsubscribe = subscribe notify

            if installed.IsSome then
                if rev <> loadedRevision then
                    notify ()
            else
                promiseObserve (ensureLoaded ()) (fun _ -> notify ()) (fun _ -> ())

            fun () ->
                disposed <- true
                unsubscribe ()),
        [||]
    )

    match installed with
    | Some impl ->
        // If the chart chunk resolves while the compute evaluator is still
        // cold and the chart's Source is a Binding.Transform, bridge into
        // ComputeHost so the chart re-renders once compute resolves too.
        let savedCompute = BindingResolver.beginComputeDemandScope ()
        let el = props.renderResolved impl
        let hitCompute = BindingResolver.endComputeDemandScope savedCompute

        if hitCompute then
            ComputeHost.renderPending (fun () -> props.renderResolved impl) el
        else
            el
    | None -> props.pendingElement

let private mountPending
    (renderResolved: IChartImpl -> RenderedElement)
    (pendingElement: RenderedElement)
    : RenderedElement =
    noteChartPendingDemand ()

    ReactInterop.createComponent
        (box pendingChartComponent)
        (box
            {| renderResolved = renderResolved
               pendingElement = pendingElement |})

let internal renderSparkline (ctx: IRenderCtx<'Msg>) (spec: SparklineSpec) : RenderedElement =
    match installed with
    | Some impl -> impl.RenderSparkline ctx spec
    | None ->
        let mutable activeImpl: IChartImpl option = None

        let replay =
            RenderMemo.captureReplayCtx ctx (fun replayCtx ->
                match activeImpl with
                | Some impl -> impl.RenderSparkline replayCtx spec
                | None -> pendingSparklineShell ())

        mountPending
            (fun impl ->
                activeImpl <- Some impl
                replay ())
            (pendingSparklineShell ())

let internal renderChart
    (renderChild: ChildRenderer<'Msg>)
    (stager: IChartStager)
    (ctx: IRenderCtx<'Msg>)
    (parentNodeId: string)
    (state: StateBehaviour<'Msg>)
    (spec: ChartSpec<'Msg>)
    (visRendered: RenderedElement option)
    : RenderedElement =
    match installed with
    | Some impl -> impl.RenderChart renderChild stager ctx parentNodeId state spec visRendered
    | None ->
        let mutable activeImpl: IChartImpl option = None

        let replay =
            RenderMemo.captureReplayCtx ctx (fun replayCtx ->
                match activeImpl with
                | Some impl -> impl.RenderChart renderChild stager replayCtx parentNodeId state spec visRendered
                | None -> pendingChartShell ())

        mountPending
            (fun impl ->
                activeImpl <- Some impl
                replay ())
            (pendingChartShell ())
#else
/// The synchronous reference `ChartRenderer` backed by `ChartBundle.bundle` on `.NET`.
let referenceRenderer: ChartRenderer = ofBundle ChartBundle.bundle

/// Register a synchronous `ChartRenderer` as the process default.
let register (ChartRenderer impl) : unit =
    installed <- Some impl
    RenderMemo.setMarkRowResolver impl

/// Clear the process-default chart implementation (primarily for tests).
let clear () : unit =
    installed <- None
    RenderMemo.clearMarkRowResolver ()

/// True when a chart implementation is installed.
let isReady () : bool = installed.IsSome

/// Browser-only dynamic-import preload helper; on `.NET` the synchronous
/// chart implementation is already wired out of the box.
let preload () : JS.Promise<unit> = jsNative

/// Ensures this module's static initializer has executed so `.NET` callers of
/// `Render.chartPointClick` always see `referenceRenderer` wired on cold start.
let internal ensureDefaultRegistered () : unit = ()

let internal renderSparkline (ctx: IRenderCtx<'Msg>) (spec: SparklineSpec) : RenderedElement =
    match installed with
    | Some impl -> impl.RenderSparkline ctx spec
    | None -> pendingSparklineShell ()

let internal renderChart
    (renderChild: ChildRenderer<'Msg>)
    (stager: IChartStager)
    (ctx: IRenderCtx<'Msg>)
    (parentNodeId: string)
    (state: StateBehaviour<'Msg>)
    (spec: ChartSpec<'Msg>)
    (visRendered: RenderedElement option)
    : RenderedElement =
    match installed with
    | Some impl -> impl.RenderChart renderChild stager ctx parentNodeId state spec visRendered
    | None -> pendingChartShell ()

do
    if installed.IsNone then
        register referenceRenderer
#endif
