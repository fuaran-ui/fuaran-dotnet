module Fuaran.UI.Renderer.ChartBundle

// ============================================================================
//  Phase 3357 (D114) — dynamically imported first-party chart lowering,
//  canvas painter, and exploration overlay bundle.
//
//  Compiled as `Render.ChartBundle.fs` (matching the `Render*.fs` convention
//  scanned by renderer provenance and parity tests) and reached under Fable
//  ONLY through `importValueDynamic ChartBundle.bundle` inside `ChartHost.fs`
//  (or an explicit host call to `ChartHost.register (ChartHost.ofBundle
//  ChartBundle.bundle)`), so chart-free Fable entry chunks import zero bytes
//  of `Charts.js`, `ChartExploration.js`, `DrawingCanvas.js`, or
//  `ChartExplorationControl.js`.
// ============================================================================

#nowarn "67"
#nowarn "1182"

open Fuaran.UI.Renderer.ReactBinding
open Fuaran.Core
open Fuaran.UI.Types
open Fuaran.UI.Renderer.RenderPrimitives
open Fuaran.UI.Renderer.RenderMemo
open Fuaran.UI.Renderer.RenderControls
open Fuaran.UI.Renderer.RenderLayout
open Fuaran.UI.Renderer.RenderDocument

/// Phase 3125 (D89) — the drawing as the scene a canvas paints, or `None` for one
/// it would not paint faithfully. Reading ten thousand marks is most of what a
/// re-render of an unchanged chart would cost, so a drawing whose every value is
/// written in it is read once, for as long as the lowering memo holds it.
[<RequireQualifiedAccess>]
module private ChartScene =
    let private table = WeakTable.create ()

    let ofDrawing (sources: BindingResolver.BindingSources) (drawing: DrawingSpec) : DrawingScene.Scene option =
        let read () =
            DrawingScene.ofDrawing sources (BindingResolver.resolveTextSource sources) drawing

        match WeakTable.tryGet table (box drawing) with
        | Some held -> unbox<DrawingScene.Scene option ref> held |> _.Value
        | None when DrawingScene.isStatic drawing ->
            let scene = read ()
            WeakTable.set table (box drawing) (box (ref scene))
            scene
        | None -> read ()

/// Phase 2777 (D87) — report the observed element's content width whenever it
/// changes (and once on observing). A host without `ResizeObserver` reports
/// nothing, and the chart keeps the markup of its first render: both layouts,
/// switched by the reference stylesheet's container query.
[<Fable.Core.Emit("""(function(el, onWidth){
  if (el == null || typeof ResizeObserver === 'undefined') return function(){};
  var observer = new ResizeObserver(function(entries){
    if (entries.length > 0) { onWidth(entries[entries.length - 1].contentRect.width); }
  });
  observer.observe(el);
  return function(){ observer.disconnect(); };
})($0, $1)""")>]
let private observeChartWidth (el: obj) (onWidth: float -> unit) : unit -> unit = Fable.Core.Util.jsNative

type private MeasuredChartProps =
    {| layout: Fuaran.UI.Charts.ChartLayout option
       render:
           Fuaran.UI.Charts.ChartLayout option
               -> DrawingCanvas.Availability
               -> IRefValue<Browser.Types.HTMLElement option>
               -> RenderedElement |}

/// Phase 2777 (D87) — a chart that measures its container. The first render
/// draws with no layout chosen (both drawings, the server's markup, so a
/// hydrated page matches); once the container's width is known the chart is
/// drawn in the layout that width chooses, and drawn again when a resize
/// crosses `Charts.ChartLayout.compactBreakpoint`. A resize that stays on one
/// side changes nothing. A context that names a `layout` is drawn in it and
/// measures nothing.
///
/// Phase 3125 — it also holds whether a canvas may be used (`DrawingCanvas`), so
/// the element it measures is found again when the drawing changes from one kind
/// of surface to the other. Mounted through `createComponent` for the reason the
/// grid viewport is: its hooks need a stable function component.
let private renderMeasuredChart (props: MeasuredChartProps) : RenderedElement =
    let hostRef = React.useElementRef ()

    let measured, setMeasured =
        React.useState (None: Fuaran.UI.Charts.ChartLayout option)

    let canvas = DrawingCanvas.useAvailability ()
    let current = React.useRef measured
    current.current <- measured

    React.useEffect (
        (fun () ->
            match hostRef.current with
            | Some el when props.layout.IsNone ->
                observeChartWidth (box el) (fun width ->
                    let layout = Some(Fuaran.UI.Charts.ChartLayout.ofWidth width)

                    if width > 0.0 && layout <> current.current then
                        current.current <- layout
                        setMeasured layout)
            | _ -> (fun () -> ())),
        [| box (Option.map Fuaran.UI.Charts.ChartLayout.name measured)
           box canvas.Mounted
           box canvas.Refused |]
    )

    props.render (Option.orElse measured props.layout) canvas hostRef

let private renderSparkline (ctx: IRenderCtx<'Msg>) (spec: SparklineSpec) : RenderedElement =
    BindingResolver.tryResolve ctx.Sources spec.Source
    |> Option.bind (Fuaran.UI.Charts.tryLowerSparkline spec)
    |> ElementPlan.DisplayPlan.sparkline ctx.Sources
    |> Emit.plan

let rec private renderChart
    (renderChild: ChildRenderer<'Msg>)
    (stager: IChartStager)
    (ctx: IRenderCtx<'Msg>)
    (parentNodeId: string)
    (state: StateBehaviour<'Msg>)
    (spec: ChartSpec<'Msg>)
    (visRendered: RenderedElement option)
    : RenderedElement =
    // Resolved on first use: a chart an adapter draws reads nothing here unless
    // export controls are offered.
    let resolved = lazy (BindingResolver.resolveRowsWithFields ctx.Sources spec.Source)

    // Phase 2068 — the row source arrives as it resolved, unlisted, and is read
    // through `ChartLoweringMemo`, keyed on the tree's own `spec` and that
    // source: a re-render that changed neither reads nothing again.
    let staged =
        lazy
            (match resolved.Force() with
             | BindingResolver.Resolved rows, fields ->
                 Some(
                     stager.StageVia
                         Fuaran.UI.Charts.stageWith
                         spec
                         rows
                         Fuaran.UI.Charts.ChartLimits.defaults
                         (BindingResolver.FieldDisplay.withAxisTitles fields spec)
                         rows
                 )
             | _ -> None)

    let drawing =
        match visRendered with
        | Some rendered -> rendered
        | None -> renderChartDrawing renderChild ctx parentNodeId state spec resolved staged

    if not (GridExport.offered ctx.Policy spec.Exportable) then
        drawing
    else
        match staged.Force() with
        | Some reading ->
            // The reading reads an unbounded source only as deep as the caps
            // do, so the rows are listed only once it admitted them.
            let view = Fuaran.UI.Charts.viewInState ctx.Sources spec

            match reading.TableOf view with
            | Some table ->
                let project () =
                    GridExport.chartRecords spec (Some table) (reading.DrawnRowsOf view)
                    |> Option.defaultValue (table.Columns, [])

                let recipe =
                    if GridExport.chartOffersRecipe spec then
                        Some(fun () -> GridExport.chartRecipeJson ctx.Policy ctx.Sources spec)
                    else
                        None

                withExportControls ctx parentNodeId (GridExport.Scope.WholeGrid table.RowCount) project recipe drawing
            | None -> drawing
        | None -> drawing

and private renderChartDrawing
    (renderChild: ChildRenderer<'Msg>)
    (ctx: IRenderCtx<'Msg>)
    (parentNodeId: string)
    (state: StateBehaviour<'Msg>)
    (spec: ChartSpec<'Msg>)
    (resolved: Lazy<BindingResolver.Resolution<Row seq> * Fuaran.Core.Field list>)
    (staged: Lazy<Fuaran.UI.Charts.StagedChart<'Msg> option>)
    : RenderedElement =
    // Phase 2290 — the state slots, the lowered Drawing SVG and the
    // placeholder (ruling R11) are `ElementPlan.VisPlan.chart`, shared with
    // the server. Phase 933 — the POINT-SELECTION DEFAULT: one handler on
    // the container maps `event.target` back to a datum through Phase 642's
    // `data-fuaran-mark` (the SVG is a raw string, so there is no per-mark
    // element to attach to); an `OnPointClick` of `None` publishes the
    // clicked datum under the chart's own node id. Selecting a stretch of the
    // axis is `ChartExplorationControl`'s (Phase 3128).
    let drawn: Row seq ref = ref Seq.empty

    // Phase 2209 — the reading is of the spec with its absent axis titles
    // filled from the bound fields (WIRE_FORMAT §3.6.27); the point-click
    // map below reads only the fields' names, which the fill leaves alone.
    //
    // Phase 3059 — `chart` is handed `renderChart`'s one reading of the
    // rows (`staged`), and each layout is drawn from it. The provenance
    // scope is this context's.
    //
    // Phase 2777 (D87) — `svgOf` draws one layout. A context that names a
    // layout draws that one; otherwise the chart measures its container
    // (`renderMeasuredChart`), drawing both layouts until it knows the
    // width, exactly as the server draws them.
    let stageOf (_: ChartSpec<'Msg>) (rows: Row seq) : Fuaran.UI.Charts.StagedChart<'Msg> =
        drawn.Value <- rows
        staged.Force().Value

    // Phase 3128 (D92) — a chart is drawn in the view state holds: over the window
    // under its `viewportStateKey`, on the server and at hydration alike.
    let inState = Fuaran.UI.Charts.viewInState ctx.Sources spec

    let svgOf
        (view: Fuaran.UI.ChartExploration.ChartView)
        (layout: Fuaran.UI.Charts.ChartLayout)
        (reading: Fuaran.UI.Charts.StagedChart<'Msg>)
        : string =
        Fuaran.UI.Charts.renderStagedViewAt
            view
            layout
            (Fuaran.UI.Charts.provenanceInForce ctx.ChartProvenance)
            ctx.Sources
            (BindingResolver.resolveTextSource ctx.Sources)
            reading

    let styleOf (layout: Fuaran.UI.Charts.ChartLayout) =
        Fuaran.UI.Charts.ChartStyle.forLayout layout (Fuaran.UI.Charts.currentChartStyle ())

    let bothLayouts =
        [ Fuaran.UI.Charts.ChartLayout.Wide; Fuaran.UI.Charts.ChartLayout.Compact ]

    let emitChart
        (measured: Fuaran.UI.Charts.ChartLayout option)
        (canvas: DrawingCanvas.Availability)
        (hostRef: IRefValue<Browser.Types.HTMLElement option> option)
        =
        let layouts =
            measured |> Option.map List.singleton |> Option.defaultValue bothLayouts

        // A drawing with a mark on it was lowered within the point cap, so the
        // source is finite here.
        let pick (markId: string) =
            let rows = Fuaran.UI.Charts.heldInRows inState spec (List.ofSeq drawn.Value)
            chartPointClick (runAction ctx) parentNodeId spec rows markId

        let attachTo (hostRef: IRefValue<Browser.Types.HTMLElement option> option) : Emit.Attach =
            fun point _ ->
                match point with
                | ElementPlan.Attach.ChartPointClick ->
                    [ match hostRef with
                      | Some r -> prop.ref r
                      | None -> ()
                      prop.onClick (fun (ev: Browser.Types.MouseEvent) ->
                          let clicked = ev.target :?> Browser.Types.Element
                          // Chrome (axes, gridlines, labels, the legend) carries
                          // no mark, so a click on it is a no-op.
                          match clicked.closest "[data-fuaran-mark]" with
                          | None -> ()
                          | Some marked ->
                              let markId = marked.getAttribute "data-fuaran-mark"

                              if not (isNull markId) then
                                  pick markId) ]
                | _ -> []

        // Phase 3125 (D89) — a drawing past the policy's threshold is painted
        // on a canvas, decided before any markup is built. The markup stays
        // the answer wherever the canvas is not: a server or string render,
        // the first render over a served page, and a drawing or a page the
        // canvas cannot paint.
        let canvasOf
            (hostRef: IRefValue<Browser.Types.HTMLElement option> option)
            (view: Fuaran.UI.ChartExploration.ChartView)
            (reading: Fuaran.UI.Charts.StagedChart<'Msg>)
            : (string option -> RenderedElement) option =
#if FABLE_COMPILER
            match ctx.Policy.MarkSurface with
            | MarkSurfacePolicy.CanvasAbove threshold when canvas.Mounted ->
                match reading.LowerView(view, styleOf (List.head layouts)) with
                | Ok drawing when canvas.CanPaint drawing && DrawingSvg.marksExceed threshold drawing ->
                    ChartScene.ofDrawing ctx.Sources drawing
                    |> Option.map (fun scene detailsId ->
                        DrawingCanvas.render
                            {| scene = scene
                               refuse = fun () -> canvas.Refuse drawing
                               hostRef = hostRef
                               detailsId = detailsId
                               pick = pick |})
                | _ -> None
            | _ -> None
#else
            None
#endif

        // Phase 3128 (D92) — once the page is live and the chart knows its layout, a
        // chart with an x axis to read along, or series to mute, is drawn inside the
        // layer a reader explores it by. The first render is the server's markup.
        let exploredIn
            (hostRef: IRefValue<Browser.Types.HTMLElement option>)
            (reading: Fuaran.UI.Charts.StagedChart<'Msg>)
            : (string option -> RenderedElement) option =
            match layouts with
            | [ layout ] when canvas.Mounted ->
                let style = styleOf layout

                // Phase 3129 (D94) — the handles of a view, each named and in the axis's words.
                let handlesOf (view: Fuaran.UI.ChartExploration.ChartView) =
                    match reading.LowerView(view, style), reading.Readout(view, style) with
                    | Ok drawing, Some readout ->
                        drawing.Handles
                        |> List.map (fun h ->
                            let index = int (h.Id.Substring(h.Id.LastIndexOf '-' + 1))

                            ({ Handle = h
                               Label = BindingResolver.resolveTextSource ctx.Sources h.Label
                               Words = Some(readout.HandleWords index) }
                            : DrawingManipulationControl.ResolvedHandle))
                    | _ -> []

                let picture view detailsId =
                    match canvasOf None view reading with
                    | Some draw -> draw detailsId
                    | None ->
                        let svg = svgOf view layout reading

                        Emit.planWith
                            (attachTo None)
                            (ElementPlan.VisPlan.loweredChart (
                                match detailsId with
                                | Some id -> DrawingSvg.withDetails id svg
                                | None -> svg
                            ))

                let named (otherwise: string) =
                    match spec.Title with
                    | Some title -> BindingResolver.resolveTextSource ctx.Sources title
                    | None -> otherwise

                match reading.Readout(Fuaran.UI.ChartExploration.ChartView.whole, style) with
                // Phase 3130 (D95) — a chart whose marks stand on no axis.
                | Some whole when whole.Marks.Length > 0 ->
                    Some(fun detailsId ->
                        ChartExplorationControl.marked
                            {| name = named (Fuaran.UI.Charts.kindWords spec)
                               size = (style.Width, style.Height)
                               marks = whole.Marks
                               picture = picture Fuaran.UI.ChartExploration.ChartView.whole detailsId
                               hostRef = hostRef
                               pick = pick |})
                | Some whole when
                    whole.Stops.Length > 0
                    || (whole.Series.Length > 1 && whole.Legend.Length > 0)
                    || not (List.isEmpty (handlesOf Fuaran.UI.ChartExploration.ChartView.whole))
                    ->
                    Some(fun detailsId ->
                        let windowed = (Fuaran.UI.ChartColumns.noWindow spec).IsNone
                        let declared key = if windowed then key else None
                        let state = BindingResolver.stateJVal ctx.Sources

                        ChartExplorationControl.surface
                            {| name = named ("Chart of " + String.concat ", " (whole.Series |> Array.map _.Name))
                               size = (style.Width, style.Height)
                               readout = fun view -> reading.Readout(view, style)
                               picture = fun view -> picture view detailsId
                               hostRef = hostRef
                               window = inState.Window
                               held = inState.Held
                               handles = handlesOf
                               state = state
                               selection =
                                declared spec.BrushStateKey
                                |> Option.bind (Fuaran.UI.ChartExploration.readWindow state spec)
                               selectedValues =
                                declared spec.BrushStateKey
                                |> Option.bind (Fuaran.UI.ChartExploration.readValueRange state)
                               viewportKey = declared spec.ViewportStateKey
                               brushKey = declared spec.BrushStateKey
                               navigator = spec.ShowNavigator
                               scope = Option.defaultValue "" ctx.Policy.Scope
                               write =
                                fun key value ->
                                    writeBackTo ctx (Binding.State(key, None): Binding<obj>) (Option.map box value)
                               pick = pick |})
                | _ -> None
            | _ -> None

        let surfaceOf (reading: Fuaran.UI.Charts.StagedChart<'Msg>) : (string option -> RenderedElement) option =
            hostRef
            |> Option.bind (fun host -> exploredIn host reading)
            |> Option.orElseWith (fun () -> canvasOf hostRef inState reading)

        Emit.planWith
            (attachTo hostRef)
            (ElementPlan.VisPlan.chartOn
                (planContext renderChild ctx parentNodeId)
                ctx.Policy
                (Some state)
                spec
                (Fuaran.UI.Charts.isLowered spec.Kind)
                (resolved.Force())
                stageOf
                surfaceOf
                [ for layout in layouts -> Fuaran.UI.Charts.ChartLayout.name layout, svgOf inState layout ]
                // Phase 2776 — the data table, under the context's policy.
                (Fuaran.UI.Charts.tableOfStagedView inState))

#if FABLE_COMPILER
    ReactInterop.createComponent
        (box renderMeasuredChart)
        (box
            {| layout = ctx.ChartLayout
               render = fun measured canvas hostRef -> emitChart measured canvas (Some hostRef) |})
#else
    emitChart ctx.ChartLayout DrawingCanvas.Availability.none None
#endif

/// Opaque bundle payload loaded dynamically via `importValueDynamic ChartBundle.bundle`
/// in `ChartHost.fs`. Carries the `IChartImpl` behind a plain record field so
/// `ChartHost.ofBundle` performs only a property read and never forces a static
/// JS import of `Render.ChartBundle.js`.
type ChartBundle = { Impl: obj }

let private impl: IChartImpl =
    { new IChartImpl with
        member _.RenderSparkline ctx spec = renderSparkline ctx spec

        member _.RenderChart renderChild stager ctx parentNodeId state spec visRendered =
            renderChart renderChild stager ctx parentNodeId state spec visRendered

        member _.RowOfMarkId spec rows markId =
            Fuaran.UI.Charts.rowOfMarkId spec rows markId }

/// The first-party chart implementation bundle. Under Fable, `ChartHost`
/// imports this value lazily via `importValueDynamic`; browser hosts opting
/// into zero-latency first-frame charts may pass `ChartHost.ofBundle
/// ChartBundle.bundle` to `ChartHost.register`.
let bundle: ChartBundle = { Impl = box impl }
