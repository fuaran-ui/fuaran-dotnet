module Fuaran.UI.Renderer.AgChartAdapter

// ============================================================================
//  Fuaran — AG Charts adapter
//
//  Implements the `Chart` half of `IVisualisationAdapter<'Msg>` against the
//  `ag-charts-react` + `ag-charts-community` npm packages. AG Charts
//  `listeners.seriesNodeClick` event datum flows into `Render.chartPointSelected` —
//  the shared decision the first-party lowered-SVG path also makes — so an
//  authored `ChartSpec.OnPointClick` dispatches through the context's
//  `RunAction` callback and a DECODED chart (whose slot is always `None`,
//  because a callback cannot cross the wire) falls to the Phase 933 default and
//  publishes the datum under its own node id. No `obj` leakage at the author
//  surface either way.
//
//  Standalone posture (Fuaran CLAUDE.md FGP 2): reaches ag-charts-react via
//  `Fable.Core.JsInterop`, no external platform project reference.
//
//  WHAT is drawn is [AgChartPlan.fs](AgChartPlan.fs)'s to decide (Phase 3125,
//  D89): it projects a chart to an options model, or to the reasons AG Charts
//  cannot draw it, as pure data. This file writes a model out as a JavaScript
//  object, attaches the one listener, and mounts it. A chart the projection
//  declines answers `None`, and the first-party lowering draws it.
// ============================================================================

#nowarn "1182"

open Fable.Core
open Fable.Core.JsInterop
open Fuaran.UI.Renderer.ReactBinding
open Fuaran.UI.Types

// ─── Lazy dynamic npm imports (Phase 3358) ───────────────────────────
//
// `ag-charts-community` and `ag-charts-react` are loaded on demand via dynamic
// `import()` rather than top-level static imports so wiring `AgAdapter` does
// not pull AG Charts into a host's initial boot chunk, and grid-only views
// never fetch `ag-charts-*`.

type internal LoadedAgChart =
    { AgChartsCommunityModule: obj
      AgCharts: obj }

#if FABLE_COMPILER
[<Emit("Promise.all([import('ag-charts-community'), import('ag-charts-react')])")>]
let private importAgChartPackages () : JS.Promise<obj[]> = jsNative

[<Emit("Promise.resolve($0)")>]
let private resolvedPromise (value: 'T) : JS.Promise<'T> = jsNative

[<Emit("$0.then($1)")>]
let private promiseThen (p: JS.Promise<'a>) (onFulfilled: 'a -> 'b) : JS.Promise<'b> = jsNative

[<Emit("$0.then($1, function (e) { $2(e); throw e; })")>]
let private promiseMapOrRecover (p: JS.Promise<'a>) (onFulfilled: 'a -> 'b) (onRejected: obj -> unit) : JS.Promise<'b> =
    jsNative

[<Emit("$0.then($1, $2)")>]
let private promiseObserve (p: JS.Promise<'a>) (onFulfilled: 'a -> unit) (onRejected: obj -> unit) : unit = jsNative

let private defaultModuleLoader () : JS.Promise<LoadedAgChart> =
    promiseThen (importAgChartPackages ()) (fun mods ->
        let community = mods[0]
        let react = mods[1]

        { AgChartsCommunityModule = community?AgChartsCommunityModule
          AgCharts = react?AgCharts })

let mutable private moduleLoader: unit -> JS.Promise<LoadedAgChart> =
    defaultModuleLoader

let mutable private loadedChart: LoadedAgChart option = None
let mutable private pendingLoad: JS.Promise<LoadedAgChart> option = None
let mutable private chartsModulesRegistered = false

let private ensureChartsModulesRegistered (loaded: LoadedAgChart) =
    if not chartsModulesRegistered then
        // AG Charts v13+ module registration — `setup()` registers all
        // Community modules in Integrated mode (chart + axes + series).
        // Mirrors the platform adapter's chart path.
        loaded.AgChartsCommunityModule?setup()
        chartsModulesRegistered <- true

let private loadChartModules (registerCommunity: bool) : JS.Promise<LoadedAgChart> =
    match loadedChart with
    | Some loaded ->
        if registerCommunity then
            ensureChartsModulesRegistered loaded

        resolvedPromise loaded
    | None ->
        match pendingLoad with
        | Some p ->
            if registerCommunity then
                promiseThen p (fun loaded ->
                    ensureChartsModulesRegistered loaded
                    loaded)
            else
                p
        | None ->
            let p =
                promiseMapOrRecover
                    (moduleLoader ())
                    (fun loaded ->
                        if registerCommunity then
                            ensureChartsModulesRegistered loaded

                        loadedChart <- Some loaded
                        loaded)
                    (fun err ->
                        pendingLoad <- None
                        Diagnostics.warn (sprintf "AG Charts adapter: failed to load ag-charts modules: %O" err) err)

            pendingLoad <- Some p
            p

let internal setModuleLoaderForTest (loader: unit -> JS.Promise<LoadedAgChart>) : unit =
    moduleLoader <- loader
    loadedChart <- None
    pendingLoad <- None
    chartsModulesRegistered <- false

let internal resetModuleLoaderForTest () : unit =
    moduleLoader <- defaultModuleLoader
    loadedChart <- None
    pendingLoad <- None
    chartsModulesRegistered <- false
#endif

/// Warm up the `ag-charts-community` and `ag-charts-react` chunks before the
/// first `Chart` mounts (Phase 3358). Safe to call multiple times: the dynamic
/// import is memoised and `AgChartsCommunityModule.setup()` is invoked once on
/// resolution.
let preload () : JS.Promise<unit> =
#if FABLE_COMPILER
    promiseThen (loadChartModules true) ignore
#else
    jsNative
#endif

type private LazyAgChartProps =
    { ChartProps: obj
      RegisterCommunity: bool }

let private renderLazyAgChart (props: LazyAgChartProps) : RenderedElement =
#if FABLE_COMPILER
    let loaded, setLoaded = React.useState<LoadedAgChart option> (fun () -> loadedChart)

    React.useEffect (
        (fun () ->
            match loaded with
            | Some resolved ->
                if props.RegisterCommunity then
                    ensureChartsModulesRegistered resolved

                fun () -> ()
            | None ->
                let mutable disposed = false

                promiseObserve
                    (loadChartModules props.RegisterCommunity)
                    (fun resolved ->
                        if not disposed then
                            setLoaded (Some resolved))
                    (fun _ -> ())

                fun () -> disposed <- true),
        [| box loaded.IsSome; box props.RegisterCommunity |]
    )

    match loaded with
    | Some resolved ->
        if props.RegisterCommunity then
            ensureChartsModulesRegistered resolved

        let chartElement =
            ReactInterop.createElementWithProps (resolved.AgCharts, props.ChartProps)

        // Wrap to give AG Charts a sized container — the chart auto-sizes
        // to its parent, so the wrapper has to declare a usable size.
        Html.div
            [ prop.className "fuaran-chart"
              prop.style [ style.width (length.percent 100); style.height 320 ]
              prop.children [ chartElement ] ]
    | None ->
        Html.div
            [ prop.className "fuaran-chart fuaran-chart-loading"
              prop.role "status"
              prop.custom ("aria-busy", "true")
              prop.style [ style.width (length.percent 100); style.height 320 ] ]
#else
    ignore props
    jsNative
#endif

// Deterministic correlation id (Phase 138) — seeded from the binding error
// message so the same failing chart renders byte-identical output (cache-
// stable + SSR/hydration-parity-safe), matching the core renderer's posture.
let private correlationId (seed: string) : string = Ids.deterministicCorrelationId seed

// ─── The model as AG's options object ───────────────────────────────

let private seriesObject (listeners: obj) (series: AgChartPlan.AgSeries) : obj =
    match series with
    | AgChartPlan.AgSeries.Pie(angleKey, legendItemKey) ->
        createObj
            [ "type" ==> "pie"
              "angleKey" ==> angleKey
              "legendItemKey" ==> legendItemKey
              "listeners" ==> listeners ]
    | AgChartPlan.AgSeries.Heatmap(xKey, yKey, colorKey, colorRange) ->
        createObj
            [ "type" ==> "heatmap"
              "xKey" ==> xKey
              "yKey" ==> yKey
              "colorKey" ==> colorKey
              "colorRange" ==> List.toArray colorRange
              "listeners" ==> listeners ]
    | AgChartPlan.AgSeries.Cartesian(seriesType, xKey, yKey, stacked, horizontal, errorBar) ->
        createObj
            [ "type" ==> seriesType
              "xKey" ==> xKey
              "yKey" ==> yKey
              "yName" ==> yKey
              "listeners" ==> listeners
              if stacked then
                  "stacked" ==> true
              if horizontal then
                  "direction" ==> "horizontal"
              match errorBar with
              | Some bar ->
                  "errorBar"
                  ==> createObj [ "yLowerKey" ==> bar.YLowerKey; "yUpperKey" ==> bar.YUpperKey ]
              | None -> () ]

/// The row a datum stands for, under a name no column has: AG hands a listener
/// the datum it was given, and a click is about the row.
[<Literal>]
let private RowKey = "$fuaranRow"

let private datumObject (datum: AgChartPlan.AgDatum) : obj =
    createObj
        [ for name, cell in datum.Cells do
              match cell with
              | AgChartPlan.AgCell.Number value -> name ==> value
              | AgChartPlan.AgCell.Text value -> name ==> value
          RowKey ==> datum.Row ]

let private optionsObject (listeners: obj) (model: AgChartPlan.AgChartOptionsModel) : obj =
    let caption (text: string option) =
        match text with
        | Some t -> createObj [ "text" ==> t; "enabled" ==> true ]
        | None -> createObj [ "enabled" ==> false ]

    createObj
        [ "data" ==> (model.Data |> List.map datumObject |> List.toArray)
          "series" ==> (model.Series |> List.map (seriesObject listeners) |> List.toArray)
          "title" ==> caption model.Title
          if model.Subtitle.IsSome then
              "subtitle" ==> caption model.Subtitle
          if not model.Axes.IsEmpty then
              "axes"
              ==> createObj
                      [ for axis in model.Axes ->
                            axis.Key
                            ==> createObj [ "type" ==> axis.AxisType; "title" ==> caption (Some axis.Title) ] ]
          // A column is named, never a path: AG reads `a.b` as `b` of `a` otherwise.
          "suppressFieldDotNotation" ==> true
          "legend"
          ==> (match model.Legend with
               | Some position -> createObj [ "enabled" ==> true; "position" ==> position ]
               | None -> createObj [ "enabled" ==> false ]) ]

// ─── Ready-handle ref (Phase 1594) ──────────────────────────────────
//
// AG Charts has no options-level ready event — the raw component handle is
// reached through React's callback ref — and React re-invokes a callback ref
// whenever its IDENTITY changes. The adapter builds fresh props on every
// render, so a closure written inline would be detached and re-attached each
// time, re-entering the host's hook on every re-render: exactly what the
// contract forbids. The callback is therefore cached per node id, which gives
// it a stable identity across renders; the cached cell carries the CURRENT
// hook, so a host that swaps its options is never served a stale closure.
// React hands the callback `null` on unmount, which drops the entry and
// re-arms — a remount is a new chart instance and must fire again.

type private ReadyRef =
    { mutable Hook: (obj -> unit) option
      mutable Fired: bool
      mutable Callback: obj -> unit }

let private readyRefs = System.Collections.Generic.Dictionary<string, ReadyRef>()

let private readyRef (nodeId: string) (hook: obj -> unit) : obj -> unit =
    match readyRefs.TryGetValue nodeId with
    | true, existing ->
        existing.Hook <- Some hook
        existing.Callback
    | _ ->
        let cell =
            { Hook = Some hook
              Fired = false
              Callback = ignore }

        cell.Callback <-
            fun handle ->
                if isNull handle then
                    cell.Fired <- false
                    readyRefs.Remove nodeId |> ignore
                elif not cell.Fired then
                    cell.Fired <- true
                    cell.Hook |> Option.iter (fun h -> h handle)

        readyRefs[nodeId] <- cell
        cell.Callback

// ─── Top-level Chart render ─────────────────────────────────────────

/// `renderChart` under the host's `capability` (Phase 3125), plus the Phase 1594
/// raw-handle escape valve: `onReady`, when the host supplied one, is invoked
/// once with the mounted `ag-charts-react` component handle (whose `chart`
/// member is the library's own chart instance). `None` is a chart AG Charts does
/// not draw in full, which the first-party lowering then draws.
///
/// The hook is a PARAMETER and never a member of `ChartSpec` — it is supplied
/// by the host when it constructs the adapter ([AgAdapter.fs](AgAdapter.fs)),
/// so no decoded tree can carry it, reach it or trigger it. That is a
/// structural guarantee rather than the weaker "a callback cannot cross the
/// wire" argument `ChartSpec.OnPointClick` rests on: it is not a member of any
/// wire type, so there is nothing for a decoder to fill.
///
/// The handle is passed on exactly as React yields it, unwrapped and
/// unvalidated; if the component does not accept a ref the hook simply never
/// fires, which fails closed. See the escape-hatch inventory's Hatch 14.
let renderChartWithReady<'Msg>
    (capability: AgChartPlan.ChartBackendCapability)
    (onReady: (obj -> unit) option)
    (spec: ChartSpec<'Msg>)
    (context: VisAdapter.VisualisationContext<'Msg>)
    : RenderedElement option =
    // State-slot dispatch mirrors AgGridAdapter — short-circuit to
    // OnLoading / OnError when the binding hasn't resolved. OnEmpty fires
    // once the row sequence resolves to an empty seq.
    let resolution = BindingResolver.resolve<Row seq> context.Sources spec.Source

    let stateNode =
        match resolution, context.State.OnLoading, context.State.OnError with
        | BindingResolver.NotResolved, Some loadingNode, _ -> Some loadingNode
        | BindingResolver.Errored msg, _, Some errorFn ->
            Some(
                errorFn
                    { Kind = ErrorKind.BindingResolution
                      Message = msg
                      CorrelationId = correlationId msg }
            )
        | _ -> None

    match stateNode with
    | Some node -> Some(context.RecurseRender node)
    | None ->
        let stated, rows =
            match resolution with
            | BindingResolver.Resolved seq -> BindingResolver.statedColumns seq, Seq.toList seq
            | _ -> [], []

        match rows, context.State.OnEmpty with
        | [], Some emptyNode -> Some(context.RecurseRender emptyNode)
        | _ ->

            match
                AgChartPlan.project capability (BindingResolver.resolveTextSource context.Sources) stated spec rows
            with
            | Error _ -> None
            | Ok model ->
                // listeners.seriesNodeClick: AG Charts passes `{ datum: obj; series: ...; ... }`.
                // (AG Charts 13's name; it ignores the `nodeClick` this used to pass.)
                // The datum carries its row (`RowKey`), which goes to the SAME decision
                // the first-party path makes — dispatch the author's `OnPointClick`, or
                // publish the datum under this node's own id.
                //
                // ATTACHED UNCONDITIONALLY. A DECODED chart's slot is always `None`,
                // because a callback cannot cross the wire, and an adapter is a
                // rendering choice; it is not supposed to be a behaviour choice.
                //
                // No mark-id round-trip here: AG Charts hands the listener the datum
                // itself, where the first-party path has to recover it from a mark.
                // That difference is exactly why the decision is
                // `Render.chartPointSelected` (takes a row) rather than
                // `Render.chartPointClick` (takes a mark id).
                let nodeClick (ev: obj) =
                    let row: Row = ev?datum?(RowKey)
                    Render.chartPointSelected context.RunAction context.NodeId spec row

                let options = optionsObject (createObj [ "seriesNodeClick" ==> nodeClick ]) model

                // Phase 1594 — the escape valve. Attached only when the host asked
                // for it, so a composition that supplied no hook emits exactly the
                // props it emitted before.
                let readyProps =
                    match onReady with
                    | Some hook -> [ "ref" ==> readyRef context.NodeId hook ]
                    | None -> []

                let chartProps = createObj ([ "options" ==> options ] @ readyProps)

                // A host that declares Enterprise registers Enterprise's modules, which
                // hold Community's too.
                let registerCommunity = capability = AgChartPlan.ChartBackendCapability.Community

                Some(
                    ReactInterop.createComponent
                        (box renderLazyAgChart)
                        (box
                            { ChartProps = chartProps
                              RegisterCommunity = registerCommunity })
                )

/// `renderChartWithReady` for a host on AG Charts Community with no ready hook.
let renderChart<'Msg>
    (spec: ChartSpec<'Msg>)
    (context: VisAdapter.VisualisationContext<'Msg>)
    : RenderedElement option =
    renderChartWithReady AgChartPlan.ChartBackendCapability.Community None spec context
