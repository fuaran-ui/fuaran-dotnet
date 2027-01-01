module internal Fuaran.UI.Renderer.RenderDataViz

#nowarn "67"

open Fuaran.UI.Renderer.ReactBinding
open Fuaran.Core
open Fuaran.UI.Types
open Fuaran.UI.Renderer.RenderPrimitives
open Fuaran.UI.Renderer.RenderMemo
open Fuaran.UI.Renderer.RenderControls
open Fuaran.UI.Renderer.RenderLayout
open Fuaran.UI.Renderer.RenderDocument

let renderSparkline (ctx: IRenderCtx<'Msg>) (spec: SparklineSpec) : RenderedElement =
    BindingResolver.tryResolve ctx.Sources spec.Source
    |> Option.bind (Fuaran.UI.Charts.tryLowerSparkline spec)
    |> ElementPlan.DisplayPlan.sparkline ctx.Sources
    |> Emit.plan

let renderDrawing (ctx: IRenderCtx<'Msg>) (spec: DrawingSpec) : RenderedElement =
    let svgEl = Emit.plan (ElementPlan.DisplayPlan.drawing ctx.Sources spec)

    if spec.Manipulation.IsNone && List.isEmpty spec.Handles then
        svgEl
    else
        let ariaLabel =
            spec.Title
            |> Option.map (BindingResolver.resolveTextSource ctx.Sources)
            |> Option.filter (fun s -> not (System.String.IsNullOrWhiteSpace s))
            |> Option.defaultValue "Interactive drawing"

        // Phase 3129 (D94) — an axis with a scale holds a value of its own kind, which a
        // day or an instant writes as text.
        let held = BindingResolver.stateJVal ctx.Sources

        let scaled =
            [ for h in spec.Handles do
                  yield! List.choose id [ h.XScale |> Option.bind (fun _ -> h.XStateKey) ]
                  yield! List.choose id [ h.YScale |> Option.bind (fun _ -> h.YStateKey) ] ]

        let readNum (key: string) : float option =
            if List.contains key scaled then
                DrawingHandlesModel.readHeld spec.Handles held key
            else

                match BindingResolver.resolveScalarFloat ctx.Sources (Binding.State(key, None)) with
                | BindingResolver.Resolved v when not (System.Double.IsNaN v) && not (System.Double.IsInfinity v) ->
                    Some v
                | _ -> None

        let resolvedHandles: DrawingManipulationControl.ResolvedHandle list =
            spec.Handles
            |> List.map (fun h ->
                let label =
                    let raw = BindingResolver.resolveTextSource ctx.Sources h.Label
                    if System.String.IsNullOrWhiteSpace raw then h.Id else raw

                { Handle = h
                  Label = label
                  Words = None })

        DrawingManipulationControl.surface
            {| spec = spec
               manipulation = spec.Manipulation
               handles = resolvedHandles
               ariaLabel = ariaLabel
               svgElement = svgEl
               readNum = readNum
               held = held
               writeHeld = writeHeld ctx
               dispatchUpdates =
                fun updates ->
                    match DrawingManipulationModel.updatesToAction updates with
                    | Some action -> runAction ctx action
                    | None -> () |}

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
/// grid viewport below is: its hooks need a stable function component.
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

let renderGrid
    (renderChild: ChildRenderer<'Msg>)
    (ctx: IRenderCtx<'Msg>)
    (parentNodeId: string)
    (state: StateBehaviour<'Msg>)
    (spec: GridSpec<'Msg>)
    : RenderedElement =
    let authoredSpec = spec

    // Adapter first — when the consumer wires an AG-Grid-shaped
    // IVisualisationAdapter, defer to it and let it handle row-data
    // resolution / state-slot dispatch / event mapping. Falling through
    // to the simple-table fallback covers the standalone-posture path
    // (no third-party grid dep required).
    let visCtx: VisAdapter.VisualisationContext<'Msg> =
        { Sources = ctx.Sources
          State = state
          RecurseRender = renderChild ctx
          RunAction = runAction ctx
          NodeId = parentNodeId
          EgressPolicy = ctx.Policy.Egress
          // Phase 1611 — the whole-rows write, supplied rather than reachable.
          // `writeBackTo` is where Phase 266's scope routing and Phase 782's
          // host-reserved-key refusal live, and an adapter holds neither the
          // runtime nor the scope; handing it the WRITE rather than the store
          // is what keeps an adapter-backed edit crossing the same guards a
          // first-party one does.
          WriteRows = fun destination rows -> writeBackTo ctx destination (Some(box rows)) }

    match ctx.VisAdapter.RenderGrid(spec, visCtx) with
    | Some rendered ->
        // Phase 1611 — `exportable` is honoured on BOTH backends by ONE
        // implementation, and it is this one. The export control is chrome
        // AROUND whatever drew the grid — exactly where it sits on the
        // first-party leg, outside the `<table>` — so the adapter needs no copy
        // of the serialiser, the scope rule, the filename rule or the dispatch
        // gate, and the two backends cannot come to disagree about any of them.
        // A grid that declares nothing emits byte-identical output to before.
        if not (GridExport.offered ctx.Policy spec.Exportable) then
            rendered
        else
            // Phase 2209 — the file's header row is the grid's: an empty header
            // takes its bound field's column title (WIRE_FORMAT §3.6.27), read
            // from the same evaluation as the rows.
            let resolution, fields =
                BindingResolver.resolveRowsWithFields ctx.Sources spec.Source

            let spec = BindingResolver.FieldDisplay.withColumnHeaders fields spec

            let rows =
                match resolution with
                | BindingResolver.Resolved seq -> Seq.toList seq
                | _ -> []

            // The rows in the order the DECLARATION puts them in — the same
            // descriptor the adapter hands its own backend, through the same
            // Phase-861 sorter the first-party leg uses. What differs between
            // the backends is only the tie order within equal keys, which each
            // library settles for itself; the declared order is the same file.
            let sorted =
                rows
                |> GridModel.sortRowsByDescriptor
                    spec.Columns
                    (BindingResolver.effectiveSortDescriptor spec.SortStateKey spec.DefaultSort ctx.Sources)

            // Phase 1909 — an action column carries no data, so the file
            // carries no column for it (`GridExport.gridRecords`).
            let project () =
                GridExport.gridRecords ctx.Sources.Locale spec.Columns sorted

            let recipe =
                if GridExport.gridOffersRecipe authoredSpec then
                    Some(fun () -> GridExport.gridRecipeJson ctx.Policy ctx.Sources authoredSpec)
                else
                    None

            withExportControls
                ctx
                parentNodeId
                (GridExport.scope (AgGridPlan.hostPages spec) (List.length sorted))
                project
                recipe
                rendered
    | None ->

        // Phase 2209 — the rows and the schema they were read from come from ONE
        // evaluation; a data column whose header the tree left empty takes its
        // bound field's column title (WIRE_FORMAT §3.6.27). Every later read of
        // `spec` — the header cells, the export's header row — sees the filled one.
        let resolution, fields =
            BindingResolver.resolveRowsWithFields ctx.Sources spec.Source

        let spec = BindingResolver.FieldDisplay.withColumnHeaders fields spec

        match resolution, state.OnLoading, state.OnError with
        | BindingResolver.NotResolved, Some loadingNode, _ -> renderChild ctx loadingNode
        | BindingResolver.Errored msg, _, Some errorFn ->
            renderChild
                ctx
                (errorFn
                    { Kind = ErrorKind.BindingResolution
                      Message = msg
                      CorrelationId = correlationId parentNodeId })
        | _ ->

            // Phase 818 — `sortStateKey`: the grid sorts its RESOLVED rows by
            // the state-carried descriptor before rendering (runtime-side sort
            // — the author wires no Transform). No descriptor written yet ⇒
            // natural source order.
            // Phase 861 — the effective order: the state slot decides, and a
            // declared `defaultSort` fills only the not-yet-sorted case. A grid
            // with no sort state key still honours a declared order.
            let sortDescriptor =
                BindingResolver.effectiveSortDescriptor spec.SortStateKey spec.DefaultSort ctx.Sources

            let resolvedRows =
                match resolution with
                | BindingResolver.Resolved seq -> Seq.toList seq
                | _ -> []

            // Phase 2900 — the sort is a VIEW: each displayed row carries its
            // index in `resolvedRows`, so a writer that changes rows addresses
            // the source and writes them back in the order the source holds.
            let displayed =
                resolvedRows |> GridModel.sortIndexedByDescriptor spec.Columns sortDescriptor

            let rows = displayed |> List.map snd

            // Phase 2751 — the cells this refresh's delta names, matched against
            // the rows in the order the refresh produced them (before the sort
            // and the page). `Off`, or no marks: no cell is marked.
            let refreshMarked =
                ElementPlan.RefreshPlan.cellMarker
                    (ElementPlan.RefreshPlan.forBinding ctx.Policy ctx.Sources spec.Source
                     |> Option.flatten)
                    resolvedRows

            // Phase 862 — `pageStateKey` + `pageSize`: the grid shows one page
            // at a time and owns the pager that moves between them. `hostPages`
            // is the source-shape rule (a `Query` depending on the page key
            // returns the page itself), in which case the pager still renders
            // and drives the query but the grid does NOT slice again.
            // Phase 1892 — `gridPage` is the one page rule both render legs
            // read; a HOST-paged grid with a declared `rowTotal` now clamps and
            // names its last page, and one without keeps to previous/next.
            let pageInfo = BindingResolver.gridPage ctx.Sources spec (List.length rows)

            let pagination =
                pageInfo
                |> Option.map (fun (key, size, page, hostPages, _) -> key, size, page, hostPages)

            // Phase 1892 — a grid whose HOST returns the window slices nothing:
            // the rows it resolved ARE the window, page and all.
            let hostWindows = GridModel.gridHostWindows spec

            // The rows this render actually paints. `rowOffset` is what makes
            // the page-relative index the cell loop hands back addressable in
            // the FULL set — without it a page-2 edit would commit to the
            // matching row of page 1 (Phase 663's write-back indexes `rows`).
            let pageRows, pageOffset =
                match pagination with
                | Some(_, size, page, false) when not hostWindows ->
                    GridModel.sliceRowsToPage size page rows, (page - 1) * size
                | _ -> rows, 0

            // Phase 1892 — the row window, over the page. A client-sliced
            // window's offset joins the page offset, so an edit in a scrolled
            // window commits to the row the reader saw; a host-windowed grid's
            // rows are all `rows` holds, so it adds nothing.
            let window = BindingResolver.gridWindow ctx.Sources spec pageRows

            let pageRows, rowOffset =
                match window with
                | Some w when not hostWindows -> w.Rows, pageOffset + w.Offset
                | Some w -> w.Rows, pageOffset
                | None -> pageRows, pageOffset

            match pageRows, state.OnEmpty with
            | [], Some emptyNode -> renderChild ctx emptyNode
            | _ ->

                // Phase 427 — the default row-click write (the 423/426 archetype for the
                // Selection channel): a data-bearing grid whose `OnRowClick` is `None` writes the
                // clicked row to the reactive `SelectionStore` under its own `NodeId`, so every
                // `Binding.Selection` reader of this grid re-renders with the row — decoded
                // master-detail with zero host code. A `Some` closure dispatches exactly as
                // before and never touches the store (closure wins).
                let rowKeyOf: (Row -> string) option =
                    match spec.RowKey, spec.RowKeyField with
                    | Some key, _ -> Some key
                    | None, Some field -> Some(fun row -> BindingResolver.projectRowFieldString row field)
                    | None, None -> None

                // Selected-row visual state: compare the current selection (already merged from
                // the live store by the reactive host) against each row by stable row key. With
                // no key contract there is no reliable identity — no visual state (the Phase 425
                // unstable-key validator advice applies). An empty key, or the decoded `RowKey`
                // placeholder (a `"<closure>"`-constant closure — every row would "match"), is
                // no identity either.
                let usableKey (k: string) = k <> "" && k <> "<closure>"

                let selectedKey: string option =
                    match rowKeyOf with
                    | Some keyOf ->
                        // The selection store is obj-typed across node kinds; this grid's
                        // own entry is always the boxed `Row` its click handler stored.
                        Map.tryFind (NodeId parentNodeId) ctx.Sources.Selections
                        |> Option.map (fun sel -> keyOf (unbox<Row> sel))
                        |> Option.filter usableKey
                    | None -> None

                // Phase 663 — the grid write-back floor (the Phase 426 control default replayed
                // for the grid): an editable grid commits an edited cell as the WHOLE updated
                // rows value, so every other reader of that key (a Chart sourced on the same
                // `$state` entry) re-renders with the edit.
                // Phase 863 — WHERE it commits is `GridModel.editDestination`, the same
                // precedence the reorder path resolves through: a declared `editStateKey` wins,
                // else the 663 floor (the grid's own `State` source), else no destination and
                // no input. That is what makes a declared destination act — a `Query`-sourced
                // grid naming `editStateKey` has a writable slot, which is exactly the corner
                // `nodes/grid-declared-edit.json` pins and which 863's widening of FUARAN090
                // already tells authors is live.
                // Phase 862 — `rowIndex` arrives page-relative; `rowOffset`
                // lifts it into the full sorted set so the whole rows value
                // written back carries every row, not just this page's.
                //
                // Phase 1157 — and this host mints NO per-control slot attribute
                // for the commit, deliberately. The charter walk refused a
                // `data-*` write-back slot hint naming the state key (see
                // `docs/VOCABULARY.md`, Appendix A, Interaction / affordance
                // cluster): the destination is already on the wire, the closure
                // below reaches it in-process, and an attribute publishing a
                // store ADDRESS would let a generic DOM wirer write the store
                // past the scope routing and the host-reserved-key guard that
                // `writeBackTo` crosses. Every `data-*` token this renderer does
                // emit carries identity WITHIN THE TREE, never a store address,
                // and that line is the ruling. A host whose renderer emits inert
                // HTML obtains this destination out of band from its own core,
                // not by reading it back out of its own markup.
                //
                let editCommit: (int -> string -> CellValue -> unit) option =
                    GridModel.editDestination spec.Editable spec.EditStateKey spec.Source
                    |> Option.map (gridCellCommit ctx spec resolvedRows displayed rowOffset)

                // Phase 1126 — STRUCTURED PASTE: `gridPasteCommit`, the same
                // destination, gate and whole-rows write as a single-cell edit.
                let pasteBlock: (int -> int -> string -> bool) option =
                    GridModel.editDestination spec.Editable spec.EditStateKey spec.Source
                    |> Option.map (gridPasteCommit ctx spec resolvedRows displayed rowOffset)

                // Phase 934 — declarative row reorder. The DESTINATION resolves by
                // the same precedence the edit path uses (a declared
                // `editStateKey` wins; else the Phase-663 State-source floor;
                // else NO affordance — a handle over host data would be a
                // gesture with no destination, the fake-affordance class Phase
                // 866 charters against). The write is the WHOLE moved rows
                // value through `writeBackTo`, i.e. the same `treeStateWrite`
                // gate + host-reserved-key guard + Phase-889 invocation record
                // every tree-originated state write crosses — a reorder IS an
                // edit of the row order, so it mints no second destination and
                let transferChrome =
                    buildRowTransferChrome ctx parentNodeId spec rows rowOffset sortDescriptor rowKeyOf usableKey

                let reorderHeaderCells = transferChrome.ReorderHeaderCells
                let reorderCellFor = transferChrome.ReorderCellFor
                let reorderRowProps = transferChrome.ReorderRowProps
                let placeControl = transferChrome.PlaceControl
                let transferStatus = transferChrome.TransferStatus
                // A column's identity is the row property it projects, and its
                // label where it projects none (a button or a checkbox column
                // names no field). Columns are re-orderable, so this is the
                // same argument the row key makes one axis over.
                let columnKey (colIndex: int) (col: ColumnErased<'Msg>) : string =
                    reconciliationKey (Some(defaultArg col.Field col.Label)) colIndex

                let sortableHeader (colIndex: int) (col: ColumnErased<'Msg>) : RenderedElement =
                    // Phase 861 — the column flag NARROWS, never widens: absent
                    // inherits (sortable iff the column has a `field`), `false`
                    // opts out. `true` cannot turn the affordance on where the
                    // grid names no sort state key — FUARAN094 refuses that
                    // pre-emit, and the renderer simply does not draw it.
                    // Phase 1909 — the field is read through `GridColumn.dataField`,
                    // which is `None` on an action column whatever it declares,
                    // so a Button / ButtonGroup column never offers a sort.
                    match spec.SortStateKey, Fuaran.UI.GridColumn.dataField col, col.Sortable with
                    | Some sortKey, Some _, (None | Some true) ->
                        let active =
                            match sortDescriptor with
                            | Some(c, d) when c = colIndex -> Some d
                            | _ -> None

                        // Phase 801's three-state cycle, adopted for the bound
                        // path: ascending → descending → AUTHORED. The third
                        // state writes an empty descriptor rather than clearing
                        // the key, because a cleared key means "not yet sorted"
                        // and would re-apply `defaultSort` — the user would ask
                        // for the emitter's order and be given the declared one.
                        let dispatchToggle () =
                            let next =
                                match active with
                                | Some SortDirection.Asc -> JObj [ "column", JInt colIndex; "direction", JStr "desc" ]
                                | Some SortDirection.Desc -> JObj []
                                | None -> JObj [ "column", JInt colIndex; "direction", JStr "asc" ]

                            runSynthesisedAction ctx (Action.SetState(sortKey, Some next, None))

                        Html.th
                            [ prop.key (columnKey colIndex col)
                              prop.className "fuaran-grid-header"
                              prop.custom ("data-sortable", "")
                              prop.tabIndex 0
                              match active with
                              | Some SortDirection.Asc -> prop.custom ("aria-sort", "ascending")
                              | Some SortDirection.Desc -> prop.custom ("aria-sort", "descending")
                              | None -> ()
                              prop.onClick (fun _ -> dispatchToggle ())
                              prop.onKeyDown (fun e ->
                                  if e.key = "Enter" || e.key = " " then
                                      e.preventDefault ()
                                      dispatchToggle ())
                              prop.text col.Label ]
                    | _ ->
                        Html.th
                            [ prop.key (columnKey colIndex col)
                              prop.className "fuaran-grid-header"
                              prop.text col.Label ]

                // Phase 862 — the pager. RENDERER-OWNED, which is the whole
                // point of the Phase-860 rule: because the grid draws it, the
                // control that writes the page state and the grid that reads it
                // cannot come apart, so the decorative-pager shape (a button
                // writing state nothing reads) is not authorable here.
                // Host-paged grids cannot know the row total, so the pager
                // degrades to previous/next with no page count — a stated limit
                // of this cut, not an oversight.
                let pager () : RenderedElement =
                    match pagination with
                    | None -> Html.none
                    | Some(pageKey, size, page, hostPages) ->
                        let lastPage = pageInfo |> Option.bind (fun (_, _, _, _, last) -> last)

                        let goTo (target: int) =
                            runSynthesisedAction
                                ctx
                                (Action.SetState(pageKey, Some(JObj [ "page", JInt target ]), None))

                        let atStart = page <= 1

                        let atEnd =
                            match lastPage with
                            | Some last -> page >= last
                            | None -> false

                        let step (label: string) (target: int) (disabled: bool) =
                            Html.button
                                [ prop.className "fuaran-grid-pager-step"
                                  prop.type' "button"
                                  prop.disabled disabled
                                  if not disabled then
                                      prop.onClick (fun _ -> goTo target)
                                  prop.text label ]

                        Html.nav
                            [ prop.className "fuaran-grid-pager"
                              prop.custom ("aria-label", "Pagination")
                              prop.children
                                  [ step "Previous" (page - 1) atStart
                                    Html.span
                                        [ prop.className "fuaran-grid-pager-status"
                                          // The page position changes without the
                                          // surrounding layout moving, so a screen
                                          // reader is told politely rather than
                                          // left to discover it.
                                          prop.custom ("aria-live", "polite")
                                          prop.text (
                                              match lastPage with
                                              | Some last -> sprintf "Page %d of %d" page last
                                              | None -> sprintf "Page %d" page
                                          ) ]
                                    step "Next" (page + 1) atEnd ] ]

                // Phase 2860 — per-row identifying labels for `Checkbox` cell accessible names.
                let hasCheckboxCol =
                    spec.Columns
                    |> List.exists (fun c ->
                        match c.Kind with
                        | CellKindErased.Checkbox _ -> true
                        | _ -> false)

                let rowLabels =
                    if hasCheckboxCol then
                        Some(ElementPlan.VisPlan.gridRowLabels ctx.Sources spec.Columns rowKeyOf rowOffset pageRows)
                    else
                        None

                let gridTableWith (before: RenderedElement list) (after: RenderedElement list) =
                    Html.table
                        [ prop.className (
                              "fuaran-grid"
                              + Theme.gridPrintBreakClasses spec.KeepRowsTogether spec.RepeatHeader
                          )
                          // Phase 1892 — a windowed grid tells assistive
                          // technology its rows are a slice; an unwindowed one
                          // carries no attribute, so its markup is unchanged.
                          match GridModel.windowRowCount window with
                          | Some count -> prop.custom ("aria-rowcount", count)
                          | None -> ()
                          prop.children
                              [ Html.thead
                                    [ Html.tr
                                          [ prop.children (
                                                reorderHeaderCells
                                                @ [ for (colIndex, col) in List.indexed spec.Columns ->
                                                        sortableHeader colIndex col ]
                                            ) ] ]
                                Html.tbody
                                    [ prop.children
                                          [ yield! before
                                            for (rowIndex, row) in List.indexed pageRows ->
                                                let isSelected =
                                                    match selectedKey, rowKeyOf with
                                                    | Some sel, Some keyOf -> keyOf row = sel
                                                    | _ -> false

                                                let rowLabel =
                                                    match rowLabels with
                                                    | Some labels when rowIndex < labels.Length -> labels[rowIndex]
                                                    | _ -> sprintf "Row %d" (rowOffset + rowIndex + 1)

                                                // Phase 934 — the cell list is hoisted so the row can
                                                // prepend the reorder handle without re-shaping the
                                                // (unchanged) per-cell body below.
                                                let bodyCells: RenderedElement list =
                                                    [ for (columnIndex, col) in List.indexed spec.Columns ->
                                                          // Editable write-back applies only on the declarative
                                                          // path — a Field-projected Text/Numeric cell with no
                                                          // Value closure (a closure's projection need not
                                                          // correspond to any row field, so there is nothing
                                                          // sound to write). Date and the interactive cell
                                                          // kinds keep their existing behaviour.
                                                          // Phase 863 — the column flag
                                                          // NARROWS the grid-level
                                                          // capability: an explicit `false`
                                                          // is read-only, the declaration
                                                          // "implied by omission" could not
                                                          // make.
                                                          let commit: (CellValue -> unit) option =
                                                              match
                                                                  editCommit,
                                                                  col.Value,
                                                                  col.Field,
                                                                  col.Kind,
                                                                  col.Editable
                                                              with
                                                              | _, _, _, _, Some false -> None
                                                              | Some ec,
                                                                None,
                                                                Some field,
                                                                (CellKindErased.Text | CellKindErased.Numeric),
                                                                _ ->
                                                                  Some(fun cv ->
                                                                      match cv with
                                                                      | CellValue.Numeric _
                                                                      | CellValue.Text _ -> ec rowIndex field cv
                                                                      | _ -> ())
                                                              | _ -> None

                                                          // Phase 1126 — the block-paste handler for THIS
                                                          // cell: the anchor is where the reader's caret is,
                                                          // so the block spreads down and right from here.
                                                          // Only offered where the cell itself is editable —
                                                          // a paste has to land somewhere, and a read-only
                                                          // cell is not an anchor.
                                                          let paste: (string -> bool) option =
                                                              match commit, pasteBlock with
                                                              | Some _, Some pb ->
                                                                  Some(fun text -> pb rowIndex columnIndex text)
                                                              | _ -> None

                                                          Html.td
                                                              [ prop.key (columnKey columnIndex col)
                                                                prop.className "fuaran-grid-cell"
                                                                // Phase 2751 — a cell the refresh delta names. The later
                                                                // `className` replaces the one above, whose literal stays
                                                                // where the reconciliation-key scan anchors on it.
                                                                if refreshMarked row col.Field then
                                                                    prop.className (
                                                                        "fuaran-grid-cell "
                                                                        + ElementPlan.RefreshPlan.ChangedCellClass
                                                                    )
                                                                prop.children
                                                                    [ renderGridCell
                                                                          renderChild
                                                                          ctx
                                                                          commit
                                                                          paste
                                                                          col
                                                                          columnIndex
                                                                          rowLabel
                                                                          row ] ] ]

                                                Html.tr (
                                                    [ // The row's own identity, not its position. This
                                                      // is the arm the key rule exists for: a sort or a
                                                      // filter re-orders these siblings under the
                                                      // reader, and every per-row instance the renderer
                                                      // holds — an uncommitted cell edit, a `Local`
                                                      // input buffer — must move with its row rather
                                                      // than stay at its index.
                                                      prop.key (
                                                          reconciliationKey
                                                              (rowKeyOf |> Option.map (fun keyOf -> keyOf row))
                                                              rowIndex
                                                      )
                                                      // Phase 1701 — the interactive marker is appended
                                                      // AFTER the selection one, so a row's first paint
                                                      // (nothing selected yet) is byte-identical to the
                                                      // static emission every other host produces for
                                                      // the same grid. Selection is a gesture's
                                                      // consequence and arrives later, by which point
                                                      // there is no static render to agree with.
                                                      prop.className (
                                                          (if isSelected then
                                                               "fuaran-grid-row fuaran-grid-row-selected"
                                                           else
                                                               "fuaran-grid-row")
                                                          + Theme.gridRowInteractiveClass spec.OnRowClick.IsSome
                                                      )
                                                      prop.onClick (fun _ ->
                                                          gridRowSelected (runAction ctx) parentNodeId spec row)
                                                      match GridModel.windowRowIndex window rowIndex with
                                                      | Some index -> prop.custom ("aria-rowindex", index)
                                                      | None -> () ]
                                                    @ reorderRowProps rowIndex
                                                    @ [ prop.children (reorderCellFor rowIndex @ bodyCells) ]
                                                )
                                            yield! after ] ] ] ]

                // Phase 1911 — a grid declaring `windowStateKey` renders inside
                // the scroll viewport that WRITES the window as it moves (see
                // `renderGridWindowViewport`); a grid declaring none renders the
                // table exactly as before, with no spacer and no container.
                let gridTable =
                    match spec.WindowStateKey, window with
                    | Some windowKey, Some presented ->
#if FABLE_COMPILER
                        ReactInterop.createComponent
                            (box renderGridWindowViewport)
                            (box
                                {| offset = presented.Offset
                                   presentedCount = List.length presented.Rows
                                   total = presented.Total
                                   colSpan = List.length spec.Columns + List.length reorderHeaderCells
                                   windowKey = windowKey
                                   current = BindingResolver.readWindowDescriptor ctx.Sources windowKey
                                   write =
                                    fun (key: string) (descriptor: JVal) ->
                                        runSynthesisedAction ctx (Action.SetState(key, Some descriptor, None))
                                   renderTable = gridTableWith |})
#else
                        // .NET has no React to mount the viewport: the table
                        // renders the window the seeded State determines and
                        // writes nothing — the static-host rule.
                        ignore windowKey
                        ignore presented
                        gridTableWith [] []
#endif
                    | _ -> gridTableWith [] []

                let paged =
                    match pagination with
                    | None -> gridTable
                    | Some _ ->
                        // The paged grid gains ONE wrapper element; an unpaged grid
                        // emits byte-identical DOM to before this phase.
                        Html.div [ prop.className "fuaran-grid-paged"; prop.children [ gridTable; pager () ] ]

                // Phase 1125 — the export affordance. What it takes is `rows`:
                // the fully RESOLVED, SORTED set the client holds, never
                // `pageRows`. A reader who sorted a column and then exported
                // expects the file in the order they are looking at, and a reader
                // on page three expects the grid rather than page three.
                //
                // Where the HOST pages (`hostPages` — a `Query` whose `dependsOn`
                // names the page key) that resolved set IS one page, and there is
                // no honest way for the client to export more. The control's
                // accessible name says which of the two it is, on the
                // declared-total ruling's reasoning: the tree cannot substantiate
                // data it does not hold, so a control that promised a whole
                // dataset and delivered a page would be a fake affordance by
                // understatement. A full-dataset export over a paged query is host
                // chrome and stays out of the language.
                let exported =
                    if not (GridExport.offered ctx.Policy spec.Exportable) then
                        paged
                    else
                        let hostPaged =
                            match pagination with
                            | Some(_, _, _, hostPages) -> hostPages
                            | None -> false

                        // The column's own value projection, rendered through the
                        // column's own declared format — the same two steps the
                        // cell takes, so the file carries what the reader sees.
                        // The formatted-versus-raw decision and its cost are
                        // recorded in `GridExport`'s header and in the charter row.
                        // Phase 1909 — an action column carries no data, so
                        // the file carries no column for it (the AG-Grid leg's
                        // export makes the same cut, through the same function).
                        let project () =
                            GridExport.gridRecords ctx.Sources.Locale spec.Columns rows

                        let recipe =
                            if GridExport.gridOffersRecipe authoredSpec then
                                Some(fun () -> GridExport.gridRecipeJson ctx.Policy ctx.Sources authoredSpec)
                            else
                                None

                        withExportControls
                            ctx
                            parentNodeId
                            (GridExport.scope hostPaged (List.length rows))
                            project
                            recipe
                            paged

                // Phase 1123 — a grid that declares NEITHER end of the transfer
                // pair emits byte-identical DOM to before this phase, which is
                // why the chrome is conditional rather than always present and
                // empty.
                if spec.TransferInKey.IsNone && spec.TransferOutKey.IsNone then
                    exported
                else
                    Html.div
                        [ prop.className "fuaran-grid-transfer"
                          prop.children [ exported; placeControl (); transferStatus () ] ]


let renderDataGrid
    (renderChild: ChildRenderer<'Msg>)
    (ctx: IRenderCtx<'Msg>)
    (parentNodeId: string)
    (state: StateBehaviour<'Msg>)
    (spec: GridSpec<'Msg>)
    : RenderedElement =
    match spec.StaticRows with
    | Some sr -> renderStaticGrid ctx parentNodeId spec sr
    | None ->
        let grid =
            let rendered = renderGrid renderChild ctx parentNodeId state spec

            match ElementPlan.RefreshPlan.forBinding ctx.Policy ctx.Sources spec.Source with
            | None -> rendered
            | site -> Emit.plan (ElementPlan.RefreshPlan.aroundGrid site (ElementPlan.Plan.Host rendered))

        match ElementPlan.DerivationPlan.forBinding ctx.Policy ctx.Sources spec.Source with
        | None -> grid
        | affordance -> Emit.plan (ElementPlan.DerivationPlan.around affordance (ElementPlan.Plan.Host grid))

/// Phase 2768 — a chart that declares `exportable`, under a policy that honours
/// it, sits beside the grid's export control whichever backend drew it: the
/// control is chrome AROUND the drawing, as the grid's is around an adapter's
/// grid (Phase 1611). The file is `GridExport.chartRecords` over the rows the
/// chart resolved, built inside the gesture; a chart with no data table (the
/// caps refuse it, or it has no rows) offers no control. A chart that declares
/// nothing renders byte-identically to before.
///
/// Phase 3059 — the rows resolve ONCE and the chart is READ once
/// (`Charts.StagedChart`, through the lowering memo): every layout's drawing,
/// the data table and the export file are built from that one reading.
let rec renderChart
    (renderChild: ChildRenderer<'Msg>)
    (stageChart:
        (Fuaran.UI.Charts.ChartLimits -> ChartSpec<'Msg> -> Row seq -> Fuaran.UI.Charts.StagedChart<'Msg>)
            -> ChartSpec<'Msg>
            -> Row seq
            -> Fuaran.UI.Charts.ChartLimits
            -> ChartSpec<'Msg>
            -> Row seq
            -> Fuaran.UI.Charts.StagedChart<'Msg>)
    (ctx: IRenderCtx<'Msg>)
    (parentNodeId: string)
    (state: StateBehaviour<'Msg>)
    (spec: ChartSpec<'Msg>)
    : RenderedElement =
    let spec = BindingResolver.withSourceMarks ctx.Sources spec
    // Resolved on first use: a chart an adapter draws reads nothing here.
    let resolved = lazy (BindingResolver.resolveRowsWithFields ctx.Sources spec.Source)

    // Phase 2068 — the row source arrives as it resolved, unlisted, and is read
    // through `ChartLoweringMemo`, keyed on the tree's own `spec` and that
    // source: a re-render that changed neither reads nothing again.
    let staged =
        lazy
            (match resolved.Force() with
             | BindingResolver.Resolved rows, fields ->
                 Some(
                     stageChart
                         Fuaran.UI.Charts.stageWith
                         spec
                         rows
                         Fuaran.UI.Charts.ChartLimits.defaults
                         (BindingResolver.FieldDisplay.withAxisTitles fields spec)
                         rows
                 )
             | _ -> None)

    let drawing =
        renderChartDrawing renderChild ctx parentNodeId state spec resolved staged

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
    // Adapter first — when wired (e.g. AG Charts via Fuaran's in-tree
    // adapter or a platform adapter), defer to it. Falling through gives
    // a labelled placeholder + row count so the demo at least shows
    // the chart slot is reaching live data.
    let visCtx: VisAdapter.VisualisationContext<'Msg> =
        { Sources = ctx.Sources
          State = state
          RecurseRender = renderChild ctx
          RunAction = runAction ctx
          NodeId = parentNodeId
          EgressPolicy = ctx.Policy.Egress
          // Phase 1611 — the same write path the grid leg supplies. A chart has
          // no whole-rows destination of its own, so this is the identity of
          // `writeBackTo` and nothing on the chart path calls it; supplying it
          // here rather than making the field optional keeps ONE context shape
          // across the seam, which is what lets a single adapter serve both.
          WriteRows = fun destination rows -> writeBackTo ctx destination (Some(box rows)) }

    match ctx.VisAdapter.RenderChart(spec, visCtx) with
    | Some rendered -> rendered
    | None ->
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

        //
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

let renderMap
    (renderChild: ChildRenderer<'Msg>)
    (ctx: IRenderCtx<'Msg>)
    (parentNodeId: string)
    (state: StateBehaviour<'Msg>)
    (spec: MapSpec<'Msg>)
    : RenderedElement =
    // Phase 2290 — the state slots, the placeholder and the marker list are
    // `ElementPlan.VisPlan.map` (ruling R12), shared with the server; a
    // marker's click is bound here when `OnMarkerClick` is wired. Real map
    // rendering needs a host-provided library — adapter-shaped, like charts.
    Emit.planWith
        (fun point key ->
            match point, spec.OnMarkerClick with
            | ElementPlan.Attach.MarkerClick, Some onMarkerClick ->
                [ prop.onClick (fun _ ->
                      BindingResolver.tryResolve ctx.Sources spec.Source
                      |> Option.bind (List.tryItem (int key))
                      |> Option.iter (fun marker -> runAction ctx (onMarkerClick marker))) ]
            | _ -> [])
        (ElementPlan.VisPlan.map (planContext renderChild ctx parentNodeId) (Some state) spec)
