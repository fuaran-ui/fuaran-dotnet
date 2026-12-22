module Fuaran.UI.Renderer.Benchmarks.Bench

// ============================================================================
//  The measurement (Phase 2529). Runs in a real browser against React's
//  production profiling build; `drive.mjs` loads the bundle and calls
//  `window.__runBench`. README.md states the method and what each stage means.
//
//  It touches no renderer source. What the renderer does not expose in place is
//  measured over the surface's own inputs, off the render path, and reported
//  beside the in-place figures rather than added to them.
// ============================================================================

#if FABLE_COMPILER
open Fable.Core
open Fable.Core.JsInterop
open Feliz
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open Fuaran.UI.Renderer.Benchmarks.Surfaces

[<Import("createRoot", "react-dom/client")>]
let private createRoot (container: Browser.Types.Element) : obj = jsNative

[<Import("flushSync", "react-dom")>]
let private flushSync (work: unit -> unit) : unit = jsNative

[<Import("createElement", "react")>]
let private createElement (kind: obj) (props: obj) (child: obj) : obj = jsNative

[<Import("Profiler", "react")>]
let private profilerKind: obj = jsNative

[<Emit("performance.now()")>]
let private now () : float = jsNative

[<Emit("(globalThis.gc ? globalThis.gc() : undefined)")>]
let private collectGarbage () : unit = jsNative

[<Emit("(_id, _phase, actual) => $0(actual)")>]
let private onRenderOf (record: float -> unit) : obj = jsNative

let mutable private renderPhaseMs = 0.0
let mutable private commitCount = 0

/// Any React element: the renderer's opaque `RenderedElement` (Phase 2514) or the
/// control's Feliz `ReactElement`.
let private profiled (element: 'E) : obj =
    let onRender =
        onRenderOf (fun actual ->
            renderPhaseMs <- renderPhaseMs + actual
            commitCount <- commitCount + 1)

    createElement profilerKind (createObj [ "id" ==> "bench"; "onRender" ==> onRender ]) (box element)

let private resetProfile () =
    renderPhaseMs <- 0.0
    commitCount <- 0

let private dispatch: unit -> unit = ignore

let private write (surface: Surface) (value: obj) : unit =
    match surface.Channel with
    | StateWrite -> StateStore.set surface.Key value
    | FilterWrite -> FilterStore.set surface.Key value

let private liveSources () : BindingResolver.BindingSources =
    { BindingSources.empty with
        State = StateStore.overlayOnto Map.empty
        Filters = FilterStore.overlayOnto Map.empty }

let private newContainer () : Browser.Types.HTMLElement =
    let el = Browser.Dom.document.createElement "div"
    Browser.Dom.document.body.appendChild el |> ignore
    el

let private mount (element: 'E) : obj * Browser.Types.HTMLElement =
    let container = newContainer ()
    let root = createRoot container
    flushSync (fun () -> root?render (profiled element))
    // Mount effects, the store subscriptions among them, are settled before a sample.
    flushSync ignore
    root, container

let private unmount (root: obj, container: Browser.Types.HTMLElement) : unit =
    flushSync (fun () -> root?unmount ())
    container.remove ()

let private elementCount (container: Browser.Types.HTMLElement) : int = (container.querySelectorAll "*").length

/// Raw samples per column; `drive.mjs` summarises them.
let private sampled (samples: int) (body: unit -> (string * float) list) : obj =
    let columns = System.Collections.Generic.Dictionary<string, ResizeArray<float>>()

    // Warm-up: the JIT is a one-off cost no update pays.
    for _ in 1 .. max 10 (samples / 2) do
        body () |> ignore

    for _ in 1..samples do
        collectGarbage ()

        for (name, value) in body () do
            if not (columns.ContainsKey name) then
                columns[name] <- ResizeArray()

            columns[name].Add value

    createObj [ for kv in columns -> kv.Key, box (kv.Value.ToArray()) ]

/// One render off the page: what constructing `tree` costs by itself.
let private construct (sources: BindingResolver.BindingSources) (tree: Node<unit>) : float =
    let t0 = now ()
    Render.renderWithSources sources dispatch tree |> ignore
    now () - t0

// ─── The four operations ───────────────────────────────────────────────────

/// How much DOM one update touches: a separate unsampled pass, because a
/// MutationObserver is itself a cost on the path it watches.
[<Emit("new MutationObserver(() => {})")>]
let private newObserver () : obj = jsNative

let private observeOptions =
    createObj
        [ "subtree" ==> true
          "childList" ==> true
          "attributes" ==> true
          "characterData" ==> true ]

/// The records tallied by kind: "childList:DIV", "attributes:style", ...
[<Emit("$0.reduce((tally, r) => { const k = r.type + ':' + (r.attributeName ?? r.target.nodeName); tally[k] = (tally[k] ?? 0) + 1; return tally; }, { total: $0.length })")>]
let private tallied (records: obj array) : obj = jsNative

let private mutationsOf (container: Browser.Types.HTMLElement) (update: unit -> unit) : obj =
    let observer = newObserver ()
    observer?observe (container, observeOptions)
    update ()
    let records: obj array = observer?takeRecords ()
    observer?disconnect ()
    tallied records

let private fullRender (surface: Surface) (samples: int) : obj =
    let sources = liveSources ()

    sampled samples (fun () ->
        FragmentExpansion.clear ()
        let container = newContainer ()
        let root = createRoot container
        resetProfile ()
        let t0 = now ()
        let element = Render.renderWithSources sources dispatch surface.Tree
        let t1 = now ()
        flushSync (fun () -> root?render (profiled element))
        let t2 = now ()
        container.offsetHeight |> ignore
        let t3 = now ()
        let phase = renderPhaseMs
        let commits = commitCount
        let elements = elementCount container
        unmount (root, container)

        [ "total", t3 - t0
          "construct", t1 - t0
          "reactRender", phase
          "commit", t2 - t1 - phase
          "layout", t3 - t2
          "commits", float commits
          "elements", float elements ])

/// Phase 2530 — the boundaries one write of the surface's key re-renders, by the
/// plan the reactive entry places: what `ReaderBoundaries.renderCount` must move by.
let private plannedBoundaries (surface: Surface) : int =
    let channel =
        match surface.Channel with
        | StateWrite -> Render.StateChannel
        | FilterWrite -> Render.FilterChannel

    Render.prepareReactive surface.Tree
    |> snd
    |> Render.ReaderBoundaries.rerenderedBy channel surface.Key
    |> List.length

/// Phase 2530 — the markup a FRESH plain render of the tree draws against the
/// live stores, which a surface that kept up with its writes must equal.
let private freshMarkup (surface: Surface) : string =
    let container = newContainer ()
    let root = createRoot container
    flushSync (fun () -> root?render (Render.renderWithSources (liveSources ()) dispatch surface.Tree))
    let markup = container.innerHTML
    unmount (root, container)
    markup

let private writeOperation (surface: Surface) (samples: int) (element: RenderedElement) : obj =
    let first, second = surface.Values
    let mounted = mount element
    let container = snd mounted
    let planned = plannedBoundaries surface
    let mutable fewestBoundaries = System.Int32.MaxValue
    let mutable mostBoundaries = 0

    // Phase 2530 — focus held in the surface's first input across every write.
    let focused: Browser.Types.HTMLElement option =
        match container.querySelector "input" with
        | null -> None
        | input ->
            let el = input :?> Browser.Types.HTMLElement
            el.focus ()
            Some el

    let mutable useSecond = true

    let pick () =
        let value = if useSecond then second else first
        useSecond <- not useSecond
        value

    let result =
        sampled samples (fun () ->
            let value = pick ()
            let before = container.textContent
            resetProfile ()
            let mutable fannedOut = 0.0
            let boundariesBefore = Render.ReaderBoundaries.renderCount ()
            let t0 = now ()

            flushSync (fun () ->
                write surface value
                fannedOut <- now ())

            let t1 = now ()
            container.offsetHeight |> ignore
            let t2 = now ()
            let phase = renderPhaseMs
            let commits = commitCount
            let moved = container.textContent <> before
            let boundaries = Render.ReaderBoundaries.renderCount () - boundariesBefore
            fewestBoundaries <- min fewestBoundaries boundaries
            mostBoundaries <- max mostBoundaries boundaries
            // Off the render path, after the commit: this write's construction, by itself.
            let constructed = construct (liveSources ()) surface.Tree

            [ "total", t2 - t0
              "fanOut", fannedOut - t0
              "reactRender", phase
              "commit", t1 - fannedOut - phase
              "layout", t2 - t1
              "constructOffPath", constructed
              "commits", float commits
              "boundaryRenders", float boundaries
              "domChanged", (if moved then 1.0 else 0.0) ])

    // Phase 2530 — the surface after its last write against a fresh render of it.
    let focusKept: obj =
        match focused with
        | None -> null
        | Some el -> box (obj.ReferenceEquals(Browser.Dom.document.activeElement, el))

    let matchesFresh = container.innerHTML = freshMarkup surface

    let mutations =
        mutationsOf container (fun () ->
            let value = pick ()
            flushSync (fun () -> write surface value))

    unmount mounted

    createObj
        [ "samples" ==> result
          "mutations" ==> mutations
          "checks"
          ==> createObj
                  [ "plannedBoundaries" ==> planned
                    "fewestBoundaries" ==> fewestBoundaries
                    "mostBoundaries" ==> mostBoundaries
                    "matchesFresh" ==> matchesFresh
                    "focusKept" ==> focusKept ] ]

let private structural (surface: Surface) (samples: int) : obj =
    let sources = liveSources ()
    let mounted = mount (Render.renderWithSources sources dispatch surface.Tree)
    let root, container = mounted
    let mutable grow = true

    let next () =
        let tree = if grow then surface.Grown else surface.Tree
        grow <- not grow
        tree

    let result =
        sampled samples (fun () ->
            let tree = next ()
            let before = elementCount container
            resetProfile ()
            let t0 = now ()
            let element = Render.renderWithSources sources dispatch tree
            let t1 = now ()
            flushSync (fun () -> root?render (profiled element))
            let t2 = now ()
            container.offsetHeight |> ignore
            let t3 = now ()
            let phase = renderPhaseMs
            let commits = commitCount

            [ "total", t3 - t0
              "construct", t1 - t0
              "reactRender", phase
              "commit", t2 - t1 - phase
              "layout", t3 - t2
              "commits", float commits
              "elementsMoved", float (abs (elementCount container - before)) ])

    let mutations =
        mutationsOf container (fun () ->
            let element = Render.renderWithSources sources dispatch (next ())
            flushSync (fun () -> root?render (profiled element)))

    unmount mounted
    createObj [ "samples" ==> result; "mutations" ==> mutations ]

// ─── The stages the renderer does not expose in place ──────────────────────

let rec private nodesOf (node: Node<unit>) : Node<unit> list =
    node :: (StructuralQuery.children node |> List.collect nodesOf)

let private isolatedStages (surface: Surface) (samples: int) : obj =
    let nodes = nodesOf surface.Tree
    let sources = liveSources ()

    let fragments =
        nodes
        |> List.choose (fun n ->
            match n.Kind with
            | NodeKind.FragmentDecl spec -> Some(spec.Name, spec.Body)
            | _ -> None)
        |> Map.ofList

    let refs =
        nodes
        |> List.choose (fun n ->
            match n.Kind with
            | NodeKind.FragmentRef spec ->
                Map.tryFind spec.Name fragments
                |> Option.map (fun body -> FragmentExpansion.refPrefix n.Id, body)
            | _ -> None)

    let charts =
        nodes
        |> List.choose (fun n ->
            match n.Kind with
            | NodeKind.Chart spec -> Some spec
            | _ -> None)

    let rowsOf (spec: ChartSpec<unit>) : Row list =
        match BindingResolver.resolve<Row seq> sources spec.Source with
        | BindingResolver.Resolved rows -> List.ofSeq rows
        | other -> failwithf "chart %A did not resolve: %A" spec.Kind other

    // A reader subtree rendered alone still resolves its fragments against the whole tree.
    let wholeTreeContext = Render.RenderContext.create sources dispatch surface.Tree

    let resolved = charts |> List.map (fun spec -> spec, rowsOf spec)
    let textOf = BindingResolver.resolveTextSource sources

    let readsLayouts =
        [ Fuaran.UI.Charts.ChartLayout.Wide; Fuaran.UI.Charts.ChartLayout.Compact ]

    let readsProvenance = Fuaran.UI.Charts.provenanceInForce None

    let drawn =
        resolved
        |> List.map (fun (spec, rows) -> Fuaran.UI.Charts.renderSvg sources textOf spec rows)

    let timed (work: unit -> unit) : float =
        let t0 = now ()
        work ()
        now () - t0

    // Phase 2818 — one RE-render of the whole surface through the client renderer with the
    // inputs unchanged: what a host re-render pays once the lowering memo is warm.
    //
    // The lowerings it ran are read off the memo, not off the clock. A lowering stores a new
    // entry under the tree's spec (`ChartLoweringMemo.set`); a hit leaves the stored entry as
    // it was. A chart whose row source the memo cannot key (`RowKey.Unkeyed`: a lazy sequence)
    // is never stored, and `stageVia` reads it on every render. Such a chart leaves nothing to
    // read, so `chartRerenderUnkeyed` counts them apart: those are lowerings by the memo's own
    // rule, not by a measurement. The lowerings that are measured are the control's, below.
    // (Phase 3059 — a `Transform` source resolves to a table's rows, which the memo keys by
    // identity; each render evaluates a new table, so such a chart is stored and missed.)
    //
    // Phase 3059 — since Phase 2777 a chart whose context names no layout is a measuring component
    // (`renderMeasuredChart`): it lowers when React renders it, not when `renderWithSources` builds
    // the element tree. So each render below is a synchronous render of a mounted root, which runs
    // the chart's own render. The root's container is not displayed, so no width is ever observed
    // and every render draws what an unmeasured first render draws: both layouts and the table.
    let hiddenRoot (element: 'E) : obj * Browser.Types.HTMLElement =
        let mounted = mount element
        (snd mounted).setAttribute ("style", "display:none")
        mounted

    let renderInto (root: obj) (tree: Node<unit>) =
        flushSync (fun () -> root?render (profiled (Render.renderWithSources sources dispatch tree)))

    let surfaceRoot =
        if charts.IsEmpty then
            None
        else
            Some(hiddenRoot (Render.renderWithSources sources dispatch surface.Tree))

    let rerender () : float =
        match surfaceRoot with
        | Some(root, _) ->
            let t0 = now ()
            renderInto root surface.Tree
            now () - t0
        | None -> nan

    do
        // Warm, then require every chart without an entry to be one the memo declines to key;
        // any other absence is a state this count does not understand, and it stops.
        if not charts.IsEmpty then
            rerender () |> ignore

            for spec in charts do
                if (Render.ChartLoweringMemo.tryGet (box spec)).IsNone then
                    // The rows as the renderer is handed them: unlisted, unlike `resolved`.
                    match BindingResolver.resolve<Row seq> sources spec.Source with
                    | BindingResolver.Resolved rows ->
                        match Render.ChartLoweringMemo.rowKeyOf rows with
                        | Render.ChartLoweringMemo.RowKey.Unkeyed -> ()
                        | _ -> failwithf "chart %A holds no memo entry although its rows can be keyed" spec.Kind
                    | other -> failwithf "chart %A did not resolve: %A" spec.Kind other

    let unkeyedCount =
        charts
        |> List.filter (fun spec -> (Render.ChartLoweringMemo.tryGet (box spec)).IsNone)
        |> List.length

    // The surfaces' own charts all resolve their rows unkeyed, so the count above has nothing
    // to count on them. The CONTROL is the surface's first chart over the same rows held as a
    // list, which the memo does key: one chart, rendered alone, with unchanged inputs. Its
    // lowerings are counted the same way. The counter must be able to fail, so the control is
    // first made to miss: its entry's row key is broken, and the next render must lower it
    // once. A counter that read zero there would read zero everywhere.
    let control =
        match resolved with
        | (spec, rows) :: _ ->
            let keyed: ChartSpec<unit> =
                { spec with
                    Source = Binding.Static(Some(rows :> Row seq)) }

            Some(keyed, Fuaran.chart "control-chart" keyed)
        | [] -> None

    let controlRoot =
        control
        |> Option.map (fun (_, tree) -> hiddenRoot (Render.renderWithSources sources dispatch tree))

    let controlRender (tree: Node<unit>) =
        match controlRoot with
        | Some(root, _) -> renderInto root tree
        | None -> ()

    let controlLowerings (keyed: ChartSpec<unit>) (tree: Node<unit>) : int =
        let held () =
            match Render.ChartLoweringMemo.tryGet (box keyed) with
            | Some entry -> entry
            | None -> failwith "the keyed control holds no memo entry after a render"

        controlRender tree
        let before = held ()
        controlRender tree
        if obj.ReferenceEquals(before, held ()) then 0 else 1

    let controlCount: float =
        match control with
        | None -> nan
        | Some(keyed, tree) ->
            controlRender tree

            match Render.ChartLoweringMemo.tryGet (box keyed) with
            | Some entry -> Render.ChartLoweringMemo.set (box keyed) { entry with Rows = box (obj ()) }
            | None -> failwith "the keyed control holds no memo entry after a render"

            let before = Render.ChartLoweringMemo.tryGet (box keyed)
            controlRender tree

            if obj.ReferenceEquals(before.Value, (Render.ChartLoweringMemo.tryGet (box keyed)).Value) then
                failwith "the lowering counter read zero after the control's entry was invalidated"

            float (controlLowerings keyed tree)

    let baseline =
        sampled samples (fun () ->
            let rerenderMs = if charts.IsEmpty then nan else rerender ()

            [ "keyWalks", timed (fun () -> Render.collectReactiveKeys surface.Tree |> ignore)
              "contextCreate", timed (fun () -> Render.RenderContext.create sources dispatch surface.Tree |> ignore)
              "fragmentExpansionCold",
              timed (fun () ->
                  for prefix, body in refs do
                      Render.expandFragmentUncached prefix body |> ignore)
              "fragmentExpansionMemo",
              timed (fun () ->
                  for prefix, body in refs do
                      Render.expandFragment prefix body |> ignore)
              "transformEvaluation",
              timed (fun () ->
                  for spec in charts do
                      rowsOf spec |> ignore)
              // Phase 2818 — the COST OF ONE LOWERING, drawn and sanitised, called directly
              // and never through the renderer or its memo. Not what a re-render pays: that
              // is `chartRerender`, below.
              "chartLowering",
              timed (fun () ->
                  for spec, rows in resolved do
                      Fuaran.UI.Charts.renderSvg sources textOf spec rows |> ignore)
              // Phase 2818 — what a RE-render of the whole surface pays through the client
              // renderer with unchanged inputs; the charts that lower on every render because
              // their rows cannot be keyed; and the lowerings a keyed chart paid, counted.
              // Phase 3059 — what one render pays per chart under `ChartTablePolicy.Offer`,
              // from its binding: the rows resolved, both layouts drawn while the width is
              // unknown, the data table and, for an exportable chart, the export's rows. The
              // two arms run in the same sample over the same charts, so they are compared
              // within one reading. `chartReadsSeparate` is the passes the renderers made
              // before the phase, each reading the rows itself (an exportable chart resolved
              // them again); `chartReadsStaged` is the one reading they share now.
              "chartReadsSeparate",
              timed (fun () ->
                  for spec in charts do
                      match BindingResolver.resolveRowsWithFields sources spec.Source with
                      | BindingResolver.Resolved rows, fields ->
                          let titled = BindingResolver.FieldDisplay.withAxisTitles fields spec

                          for layout in readsLayouts do
                              Fuaran.UI.Charts.renderSvgWithAt layout readsProvenance sources textOf titled rows
                              |> ignore

                          Fuaran.UI.Charts.tableModel titled rows |> ignore

                          if spec.Exportable then
                              match fst (BindingResolver.resolveRowsWithFields sources spec.Source) with
                              | BindingResolver.Resolved again ->
                                  Fuaran.UI.Charts.tableModel spec again |> ignore
                                  Fuaran.UI.Charts.sortedRows spec (List.ofSeq again) |> ignore
                              | _ -> ()
                      | _ -> ())
              "chartReadsStaged",
              timed (fun () ->
                  for spec in charts do
                      match BindingResolver.resolveRowsWithFields sources spec.Source with
                      | BindingResolver.Resolved rows, fields ->
                          let staged =
                              Fuaran.UI.Charts.stage (BindingResolver.FieldDisplay.withAxisTitles fields spec) rows

                          for layout in readsLayouts do
                              Fuaran.UI.Charts.renderStagedSvgAt layout readsProvenance sources textOf staged
                              |> ignore

                          staged.Table |> ignore

                          if spec.Exportable then
                              staged.DrawnRows |> ignore
                      | _ -> ())
              "chartRerender", rerenderMs
              "chartRerenderUnkeyed", (if charts.IsEmpty then nan else float unkeyedCount)
              "chartRerenderControlLowerings", controlCount
              "chartSinkSanitise",
              timed (fun () ->
                  for svg in drawn do
                      Sanitize.sanitizeMarkdownHtml svg |> ignore)
              "constructWhole", construct sources surface.Tree
              "constructReaders",
              timed (fun () ->
                  for reader in surface.Readers do
                      Render.render wholeTreeContext reader |> ignore)
              "constructWithoutCharts",
              (match surface.WithoutCharts with
               | Some tree -> construct sources tree
               | None -> nan) ])

    surfaceRoot |> Option.iter unmount
    controlRoot |> Option.iter unmount

    let keysRead (node: Node<unit>) : Set<string> =
        match surface.Channel with
        | StateWrite -> Render.collectStateKeys node
        | FilterWrite -> Render.collectFilterKeys node

    let topLevel = StructuralQuery.children surface.Tree

    createObj
        [ "samples" ==> baseline
          "nodes" ==> nodes.Length
          "fragmentRefs" ==> refs.Length
          "charts" ==> charts.Length
          "topLevelSubtrees" ==> topLevel.Length
          "subscribedSubtrees"
          ==> (topLevel
               |> List.filter (fun n -> keysRead n |> Set.contains surface.Key)
               |> List.length)
          "dependentSubtrees" ==> surface.Readers.Length
          "stateKeys" ==> (Render.collectStateKeys surface.Tree).Count
          "filterKeys" ==> (Render.collectFilterKeys surface.Tree).Count ]

// ─── The per-node floor (Phase 2548) ───────────────────────────────────────

/// What a node costs, stage by stage, off the render path over the surface's own
/// nodes: the wrapper routing, the kind's plan (children planned as nothing, so a
/// box prices itself and not its subtree), the literal text sources through the
/// resolver, and the emission of every plan the path emits (the kind body's and the
/// wrapper's). `planned` counts the nodes whose kind this covers; a node of
/// another kind is routed and wrapped but not planned. The floor is `constructWhole`.
let private nodeStages (surface: Surface) (samples: int) : obj =
    let nodes = nodesOf surface.Tree
    let sources = liveSources ()
    let policy = (Render.RenderContext.create sources dispatch surface.Tree).Policy

    let planContext (id: string) : ElementPlan.PlanContext<unit, RenderedElement> =
        { Sources = sources
          Csp = policy.Csp
          Collector = None
          Egress = policy.Egress
          NodeId = id
          Child = fun _ -> ElementPlan.Plan.Nothing }

    let kindPlan (node: Node<unit>) : ElementPlan.Plan<RenderedElement> option =
        match node.Kind with
        | NodeKind.Box spec -> Some(ElementPlan.LayoutPlan.box (planContext node.Id) spec)
        | NodeKind.Text spec -> Some(ElementPlan.DisplayPlan.text sources spec)
        | NodeKind.Button spec -> Some(ElementPlan.InputPlan.button sources Defaults.style spec [])
        | _ -> None

    let literals =
        nodes
        |> List.collect (fun n ->
            match n.Kind with
            | NodeKind.Text spec -> [ spec.Text ]
            | NodeKind.Button spec -> [ spec.Label ]
            | NodeKind.Box spec -> Option.toList spec.Heading
            | _ -> [])
        |> List.filter (function
            | TextSource.Literal _ -> true
            | _ -> false)

    let routings = nodes |> List.map (fun n -> n, ElementPlan.NodePlan.route sources n)
    let plans = nodes |> List.choose kindPlan

    let wrappers =
        routings
        |> List.map (fun (n, routing) ->
            ElementPlan.NodePlan.wrapper n.Id routing (ElementPlan.Plan.Host(Render.emitPlan ElementPlan.Plan.Nothing)))

    let timed (work: unit -> unit) : float =
        let t0 = now ()
        work ()
        now () - t0

    let stages =
        sampled samples (fun () ->
            [ "route",
              timed (fun () ->
                  for n in nodes do
                      ElementPlan.NodePlan.route sources n |> ignore)
              "kindPlan",
              timed (fun () ->
                  for n in nodes do
                      kindPlan n |> ignore)
              "literalText",
              timed (fun () ->
                  for t in literals do
                      BindingResolver.resolveTextSource sources t |> ignore)
              "emitKind",
              timed (fun () ->
                  for p in plans do
                      Render.emitPlan p |> ignore)
              "emitWrapper",
              timed (fun () ->
                  for p in wrappers do
                      Render.emitPlan p |> ignore)
              "constructWhole", construct sources surface.Tree ])

    createObj
        [ "samples" ==> stages
          "nodes" ==> nodes.Length
          "planned" ==> plans.Length
          "literals" ==> literals.Length ]

// ─── The control: the same table written in Feliz (Phase 2548) ─────────────

/// The `table-200-text` surface's markup, byte for byte, written directly in Feliz:
/// what React itself costs for the same DOM, with no routing, planning, resolving or
/// plan emission. `felizMatches` in the reading is the check that it IS the same DOM.
let private felizTable (rows: int) (tick: string) : ReactElement =
    let nodeClass (kind: string) =
        "fuaran-kind-"
        + kind
        + " fuaran-node fuaran-tone-default fuaran-weight-standard fuaran-emphasis-normal"

    let wrapper (id: string) (classes: string) (attrs: IReactProperty list) (body: ReactElement) =
        Html.div
            [ prop.id id
              prop.custom ("data-fuaran-node-id", id)
              prop.className classes
              yield! attrs
              prop.children [ body ] ]

    let words (id: string) (text: string) =
        wrapper id (nodeClass "text") [] (Html.span [ prop.text text ])

    // A card lowers to an outlined region stack (Phase 3159).
    let row (i: int) =
        let id = "r" + string i

        wrapper
            id
            (nodeClass "stack" + " fuaran-appearance-outline fuaran-surface-region")
            [ prop.role "region" ]
            (Html.section
                [ prop.className "fuaran-box-section fuaran-layout-stack fuaran-stack-vertical"
                  prop.children
                      [ words (id + "-label") ("Row " + string i)
                        words (id + "-value") (string (i * 7))
                        wrapper
                            (id + "-bump")
                            (nodeClass "button")
                            []
                            (Html.button
                                [ prop.className "fuaran-button fuaran-button-secondary"
                                  prop.role "button"
                                  prop.onClick ignore
                                  prop.text "+" ]) ] ])

    let metric =
        wrapper
            "tick"
            (nodeClass "metric")
            [ prop.custom ("aria-live", "polite") ]
            (Html.div
                [ prop.className "fuaran-metric fuaran-metric-default"
                  prop.children
                      [ Html.div [ prop.className "fuaran-metric-label"; prop.text "Tick" ]
                        Html.div [ prop.className "fuaran-metric-value"; prop.text tick ] ] ])

    wrapper
        "table"
        (nodeClass "dashboard")
        [ prop.role "region" ]
        (Html.section
            [ prop.className "fuaran-box-section fuaran-layout-dashboard"
              prop.children (metric :: [ for i in 0 .. rows - 1 -> row i ]) ])

let private felizControl (samples: int) (markup: string) : obj =
    let container = newContainer ()
    let root = createRoot container
    flushSync (fun () -> root?render (felizTable 200 "1"))
    let matches = container.innerHTML = markup
    unmount (root, container)

    let timings =
        sampled samples (fun () ->
            let container = newContainer ()
            let root = createRoot container
            resetProfile ()
            let t0 = now ()
            let element = felizTable 200 "1"
            let t1 = now ()
            flushSync (fun () -> root?render (profiled element))
            let t2 = now ()
            container.offsetHeight |> ignore
            let t3 = now ()
            let phase = renderPhaseMs
            let elements = elementCount container
            unmount (root, container)

            [ "total", t3 - t0
              "construct", t1 - t0
              "reactRender", phase
              "commit", t2 - t1 - phase
              "layout", t3 - t2
              "elements", float elements ])

    createObj [ "samples" ==> timings; "felizMatches" ==> matches ]

let private seed (surface: Surface) : unit =
    StateStore.reset ()
    FilterStore.reset ()
    write surface (fst surface.Values)

let private runSurface (samples: int) (surface: Surface) : obj =
    seed surface
    // Phase 2548 — the markup a first render draws, before any write: `drive.mjs` digests it,
    // so two readings say whether a renderer change moved a byte of any surface.
    let markup = freshMarkup surface
    let isolated = isolatedStages surface samples
    let perNode = nodeStages surface samples
    let full = fullRender surface samples

    let writeReactive =
        writeOperation surface samples (Render.renderStateReactive (liveSources ()) dispatch surface.Tree)

    let writePlain =
        writeOperation surface samples (Render.renderWithSources (liveSources ()) dispatch surface.Tree)

    let change = structural surface samples

    createObj
        [ "surface" ==> surface.Name
          "markup" ==> markup
          "isolated" ==> isolated
          "perNode" ==> perNode
          "feliz"
          ==> (if surface.Name = "table-200-text" then
                   felizControl samples markup
               else
                   null)
          "fullRender" ==> full
          "writeReactive" ==> writeReactive
          "writePlain" ==> writePlain
          "structural" ==> change ]

/// `only` names the surfaces to run, comma-separated; empty runs all of them.
let private runBench (samples: int) (only: string) : obj =
    let wanted = only.Split ',' |> Array.filter (fun s -> s <> "") |> Set.ofArray

    let surfaces =
        all |> List.filter (fun s -> wanted.IsEmpty || wanted.Contains s.Name)

    box (surfaces |> List.map (runSurface samples) |> Array.ofList)

Browser.Dom.window?__runBench <- System.Func<int, string, obj>(runBench)
#endif
