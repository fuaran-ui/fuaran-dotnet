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

let renderSparkline (ctx: IRenderCtx<'Msg>) (spec: SparklineSpec) : RenderedElement = ChartHost.renderSparkline ctx spec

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

            let rowKeyOf: (Row -> string) option =
                match spec.RowKey, spec.RowKeyField with
                | Some key, _ -> Some key
                | None, Some field -> Some(fun row -> BindingResolver.projectRowFieldString row field)
                | None, None -> None

            let treeExpandedOverride =
                BindingResolver.readTreeGridExpandedOverride ctx.Sources spec.ExpandedStateKey

            let treeRowsOpt, allTreeParentKeys =
                match spec.ParentKeyField with
                | Some pk ->
                    let keyFn = rowKeyOf |> Option.defaultValue (fun _ -> "")

                    let visible, parents =
                        GridModel.flattenTreeRowsOn snd keyFn pk treeExpandedOverride displayed

                    Some visible, parents
                | None -> None, []

            let displayed =
                match treeRowsOpt with
                | Some trs -> trs |> List.map _.Item
                | None -> displayed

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

                let pageTreeRows: GridModel.TreeGridRow<int * Row>[] option =
                    treeRowsOpt
                    |> Option.map (fun trs ->
                        let count = List.length trs

                        trs
                        |> List.skip (min count rowOffset)
                        |> List.truncate (List.length pageRows)
                        |> List.toArray)

                let dispatchTreeToggle (targetRowKey: string) (nextOpen: bool) =
                    match spec.ExpandedStateKey with
                    | Some expKey when targetRowKey <> "" && targetRowKey <> "<closure>" ->
                        let nextPayload =
                            GridModel.nextTreeGridExpandedJVal
                                treeExpandedOverride
                                allTreeParentKeys
                                targetRowKey
                                nextOpen

                        runSynthesisedAction ctx (Action.SetState(expKey, Some nextPayload, None))
                    | _ -> ()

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
                          if spec.ParentKeyField.IsSome then
                              prop.custom ("role", "treegrid")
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

                                                let treeRow =
                                                    match pageTreeRows with
                                                    | Some arr when rowIndex < arr.Length -> Some arr[rowIndex]
                                                    | _ -> None

                                                let rowLabel =
                                                    match rowLabels with
                                                    | Some labels when rowIndex < labels.Length -> labels[rowIndex]
                                                    | _ -> sprintf "Row %d" (rowOffset + rowIndex + 1)

                                                // Phase 934 — the cell list is hoisted so the row can
                                                // prepend the reorder handle without re-shaping the
                                                // (unchanged) per-cell body below.
                                                let bodyCells: RenderedElement list =
                                                    [ for (columnIndex, col) in List.indexed spec.Columns ->
                                                          let isTreeLead = treeRow.IsSome && columnIndex = 0

                                                          let leadPrefix: RenderedElement list =
                                                              match treeRow, spec.ExpandedStateKey with
                                                              | Some tr, Some _ when columnIndex = 0 ->
                                                                  if tr.HasChildren then
                                                                      [ Html.button
                                                                            [ prop.className Css.Class.GridTreeToggle
                                                                              prop.type' "button"
                                                                              prop.custom (
                                                                                  "aria-label",
                                                                                  if tr.IsExpanded then
                                                                                      "Collapse row"
                                                                                  else
                                                                                      "Expand row"
                                                                              )
                                                                              prop.onClick (fun e ->
                                                                                  e.stopPropagation ()

                                                                                  dispatchTreeToggle
                                                                                      tr.RowKey
                                                                                      (not tr.IsExpanded))
                                                                              prop.text (
                                                                                  if tr.IsExpanded then
                                                                                      "\u25BE"
                                                                                  else
                                                                                      "\u25B8"
                                                                              ) ] ]
                                                                  else
                                                                      [ Html.span
                                                                            [ prop.className Css.Class.GridTreeSpacer
                                                                              prop.custom ("aria-hidden", "true") ] ]
                                                              | _ -> []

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
                                                                if isTreeLead && refreshMarked row col.Field then
                                                                    prop.className (
                                                                        "fuaran-grid-cell "
                                                                        + Css.Class.GridCellTreeLead
                                                                        + " "
                                                                        + ElementPlan.RefreshPlan.ChangedCellClass
                                                                    )
                                                                elif isTreeLead then
                                                                    prop.className (
                                                                        "fuaran-grid-cell " + Css.Class.GridCellTreeLead
                                                                    )
                                                                elif refreshMarked row col.Field then
                                                                    prop.className (
                                                                        "fuaran-grid-cell "
                                                                        + ElementPlan.RefreshPlan.ChangedCellClass
                                                                    )
                                                                prop.children (
                                                                    leadPrefix
                                                                    @ [ renderGridCell
                                                                            renderChild
                                                                            ctx
                                                                            commit
                                                                            paste
                                                                            col
                                                                            columnIndex
                                                                            rowLabel
                                                                            row ]
                                                                ) ] ]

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
                                                      | None -> ()
                                                      match treeRow with
                                                      | Some tr ->
                                                          prop.custom ("role", "row")
                                                          prop.custom ("aria-level", string tr.Level)

                                                          if tr.HasChildren then
                                                              prop.custom (
                                                                  "aria-expanded",
                                                                  if tr.IsExpanded then "true" else "false"
                                                              )

                                                          if spec.ExpandedStateKey.IsSome && tr.HasChildren then
                                                              prop.tabIndex 0

                                                              prop.onKeyDown (fun e ->
                                                                  if e.key = "ArrowRight" && not tr.IsExpanded then
                                                                      e.preventDefault ()
                                                                      dispatchTreeToggle tr.RowKey true
                                                                  elif e.key = "ArrowLeft" && tr.IsExpanded then
                                                                      e.preventDefault ()
                                                                      dispatchTreeToggle tr.RowKey false)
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
/// Phase 3357 (D114) — adapter first; when `VisAdapter.RenderChart` declines
/// (or chart export controls are offered), delegate to `ChartHost`, which runs
/// `Render.ChartBundle` synchronously on `.NET` and dynamically imports it on
/// first demand under Fable.
let renderChart
    (renderChild: ChildRenderer<'Msg>)
    (stager: IChartStager)
    (ctx: IRenderCtx<'Msg>)
    (parentNodeId: string)
    (state: StateBehaviour<'Msg>)
    (spec: ChartSpec<'Msg>)
    : RenderedElement =
    let spec = BindingResolver.withSourceMarks ctx.Sources spec

    // Adapter first — when wired (e.g. AG Charts via Fuaran's in-tree
    // adapter or a platform adapter), defer to it without loading the
    // first-party chart bundle unless export controls are also offered.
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
    | Some rendered when not (GridExport.offered ctx.Policy spec.Exportable) -> rendered
    | visRendered -> ChartHost.renderChart renderChild stager ctx parentNodeId state spec visRendered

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
