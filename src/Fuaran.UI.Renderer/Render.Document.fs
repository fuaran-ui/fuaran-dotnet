module internal Fuaran.UI.Renderer.RenderDocument

#nowarn "67"

open Fuaran.UI.Renderer.ReactBinding
open Fuaran.Core
open Fuaran.UI.Types
open Fuaran.UI.Renderer.RenderPrimitives
open Fuaran.UI.Renderer.RenderMemo
open Fuaran.UI.Renderer.RenderControls

/// What a drag on a drawing's handle writes (Phases 3077, 3129): each value as the `SetState` a
/// host may refuse, and nothing under a key that held nothing before the drag.
let writeHeld (ctx: IRenderCtx<'Msg>) (values: (string * JVal option) list) : unit =
    match
        [ for key, value in values do
              if value.IsSome then
                  Action.SetState(key, value, None) ]
    with
    | [] -> ()
    | [ one ] -> runAction ctx one
    | many -> runAction ctx (Action.Chain many)

    for key, value in values do
        if value.IsNone then
            writeBackTo ctx (Binding.State(key, None): Binding<obj>) None

/// Hand a CSV document to the reader (Phase 1125).
///
/// Deliberately NOT a new mechanism. This is the platform's existing download
/// instruction — a url and a suggested name — performed the way that
/// instruction is performed everywhere else: an anchor carrying a `download`
/// attribute, activated and discarded. Nothing about the export earns a second
/// delivery path, and minting one would leave two spellings of "give this to
/// the reader" for a future change to keep in step.
let deliverDownload (url: string) (suggestedName: string) : unit =
#if FABLE_COMPILER
    let anchor = Browser.Dom.document.createElement "a"
    anchor.setAttribute ("href", url)
    anchor.setAttribute ("download", suggestedName)
    // Detached anchors do not activate on every browser, so it is attached,
    // clicked and removed within one synchronous turn — the reader never sees
    // it, and no element outlives the gesture.
    Browser.Dom.document.body.appendChild anchor |> ignore
    anchor.click ()
    Browser.Dom.document.body.removeChild anchor |> ignore
#else
    // .NET-side no-op — `Browser.Dom` is meaningless under `dotnet build`, the
    // same posture the focus and tab helpers take. Every DECISION this
    // affordance makes lives in `GridExport`, which is pure and is tested; what
    // is unreachable here is only the handing over.
    ignore url
    ignore suggestedName
#endif

/// The grid's export control (Phase 1125).
///
/// RENDERER-OWNED, which is the whole of the grid-behaviour rule and the reason
/// a decorative export button is not authorable: the control that serialises the
/// rows and the grid that holds them cannot come apart, because they are the
/// same node.
///
/// `project` is a THUNK. Serialising a grid on every render to fill a button
/// nobody has pressed would be a per-render cost proportional to the row count,
/// and the rows are re-projected on the render that follows every sort, every
/// page and every edit. It runs once, inside the gesture.
///
/// The gate is consulted at ACTIVATION, not at render: refusing to draw the
/// control would tell the reader nothing, and drawing one that silently does
/// nothing is the fake-affordance shape. A denied export warns through the same
/// diagnostic channel every other refusal uses.
let gridExportAttach
    (ctx: IRenderCtx<'Msg>)
    (nodeId: string)
    (project: unit -> string list * string list list)
    : Emit.Attach =
    fun point key ->
        match point, key with
        | ElementPlan.Attach.GridExport, "" ->
            [ prop.onClick (fun _ ->
                  applyDispatchGateOutcome ctx.Runtime (Runtime.ActionDescriptor.Export nodeId) (fun () ->
                      let headers, rows = project ()
                      let csv = GridExport.document headers rows
                      deliverDownload (GridExport.dataUrl csv) (GridExport.filename nodeId))
                  |> ignore) ]
        | _ -> []

let recipeExportAttach (ctx: IRenderCtx<'Msg>) (nodeId: string) (projectRecipe: unit -> string option) : Emit.Attach =
    fun point key ->
        match point, key with
        | ElementPlan.Attach.GridExport, "recipe" ->
            [ prop.onClick (fun _ ->
                  applyDispatchGateOutcome ctx.Runtime (Runtime.ActionDescriptor.Export nodeId) (fun () ->
                      match projectRecipe () with
                      | Some json ->
                          deliverDownload (GridExport.recipeDataUrl json) (GridExport.recipeFilename nodeId)
                      | None -> ())
                  |> ignore) ]
        | _ -> []

/// Phase 2290 — the button is `ElementPlan.VisPlan.exportButton`, shared with the static grid plan.
/// diagnostic channel every other refusal uses. Phase 2290 — the button is
/// `ElementPlan.VisPlan.exportButton`, the one the static grid's plan carries.
let gridExportControl
    (ctx: IRenderCtx<'Msg>)
    (nodeId: string)
    (scope: GridExport.Scope)
    (project: unit -> string list * string list list)
    : RenderedElement =
    Emit.planWith (gridExportAttach ctx nodeId project) (ElementPlan.VisPlan.exportButton (GridExport.scopeLabel scope))

let recipeExportControl
    (ctx: IRenderCtx<'Msg>)
    (nodeId: string)
    (projectRecipe: unit -> string option)
    : RenderedElement =
    Emit.planWith (recipeExportAttach ctx nodeId projectRecipe) GridExport.recipeButtonPlan

let withExportControls
    (ctx: IRenderCtx<'Msg>)
    (nodeId: string)
    (scope: GridExport.Scope)
    (projectCsv: unit -> string list * string list list)
    (projectRecipe: (unit -> string option) option)
    (inner: RenderedElement)
    : RenderedElement =
    let controls =
        [ yield gridExportControl ctx nodeId scope projectCsv
          match projectRecipe with
          | Some recipeThunk -> yield recipeExportControl ctx nodeId recipeThunk
          | None -> () ]

    Html.div [ prop.className "fuaran-grid-exportable"; prop.children (inner :: controls) ]


/// Phase 663 — replace one field of a grid row for the editable-grid State
/// write-back. fuaran#665 typed the rows slot (`Row = Map<string, obj>`), so
/// the old Fable type-erasure caveat — and its `#if`-split unbox — is gone:
/// every row IS the map, statically.
let private updateRowField (row: Row) (field: string) (newValue: obj) : Row = Map.add field newValue row

/// Phase 863 / 2750 — the ONE construction of a data-bound grid's cell commit,
/// module-level so a suite can drive the closure an editable cell carries (the
/// Phase 1141 harness rule: a rendered element is opaque on .NET, the closure
/// it carries is not).
///
/// `displayed` is the grid's SORTED set, each row beside its index in
/// `resolvedRows` (`GridModel.sortIndexedByDescriptor`), and `rowOffset` lifts
/// the page- and window-relative index the cell loop hands back into it
/// (Phases 862, 1892).
///
/// THE ROWS WRITE (Phase 2900). The whole updated rows value goes to `dest` in
/// SOURCE order: the edited row is addressed by its index in `resolvedRows` and
/// every other row is written back where the source holds it. The sort is a
/// view, so an edit under one changes that cell and leaves the stored row order
/// unchanged; with no sort the two orders are one and the write is what it was.
///
/// THE EDIT RECORD (Phase 2750). A grid declaring `editOpKey` also writes each
/// committed cell edit as its `GridEdit` payload to that key, beside the
/// whole-rows write. Only where the destination is the grid's own `State` source
/// (`GridEdit.recordKey`): the op addresses the table that key holds, so its row
/// is the same source index the rows write uses, and the two describe one row.
/// The op is applied with the substrate first, and a refusal — a non-finite
/// entry, a cell the column's type does not admit — makes NEITHER write, so the
/// key and any history built from the records cannot disagree. The record goes
/// first, through the gate a tree-originated `Action.SetState` crosses: the
/// transfer record's route (Phase 1123), and how a state write reaches a
/// server-driven session. A grid without the member writes no record.
let gridCellCommit
    (ctx: IRenderCtx<'Msg>)
    (spec: DataGridSpec<'Msg>)
    (resolvedRows: Row list)
    (displayed: (int * Row) list)
    (rowOffset: int)
    (dest: Binding<Row seq>)
    : int -> string -> CellValue -> unit =
    let recordKey = GridEdit.recordKey spec.EditOpKey spec.EditStateKey spec.Source

    fun (rowIndex: int) (field: string) (entry: CellValue) ->
        // Phase 2901 — a non-finite entry commits nothing, declared record or not:
        // the cell keeps its value, which the controlled input shows again.
        if GridEdit.isCommittable entry then
            let sourceRow = List.tryItem (rowOffset + rowIndex) displayed |> Option.map fst

            let newValue: obj =
                match entry with
                | CellValue.Numeric f -> box f
                | CellValue.Text s -> box s
                | other -> box other

            let writeRows () =
                let edits =
                    match sourceRow with
                    | Some i -> Map.ofList [ i, (fun row -> updateRowField row field newValue) ]
                    | None -> Map.empty

                writeBackTo ctx dest (Some(box (Seq.ofList (GridModel.editRowsInSourceOrder edits resolvedRows))))

            match recordKey, dest with
            | Some opKey, Binding.State(key, _) ->
                let record =
                    sourceRow
                    |> Option.map (fun sourceRow ->
                        BindingResolver.tableOfGridSource ctx.Sources key resolvedRows
                        |> Result.bind (fun table ->
                            GridEdit.ofCellEdit key spec.RowKeyField table sourceRow field entry
                            |> Result.mapError GridEdit.refusalString))

                match record with
                | Some(Ok edit) ->
                    runSynthesisedAction ctx (Action.SetState(opKey, Some(GridEdit.encodeJson edit), None))
                    writeRows ()
                | _ -> ()
            | _ -> writeRows ()

/// Phase 1126 / 2900 — the ONE construction of a data-bound grid's structured
/// paste, module-level for the same reason as `gridCellCommit`. The same
/// destination, the same gate, the same whole-rows write-back as a single-cell
/// edit: pasting a block IS editing cells, so it mints no second destination and
/// crosses no softer path. Nothing about it reaches the wire (`GridPaste`'s
/// header records why a `pasteable` flag beside `exportable` would be a second
/// spelling of a permission `editable` already grants).
///
/// ONE write for the whole block, and that is a correctness requirement rather
/// than an optimisation: the cell commit computes its new rows from the rows as
/// captured by THIS render, so applying a block cell by cell would compute every
/// write from the pre-paste rows and keep only the last one.
///
/// Which columns can receive a value is decided by exactly the rule the
/// per-cell `commit` uses — read it off the same three facts (`col.Value`
/// absent, `col.Field` present, a Text or Numeric `Kind`, not `editable: false`)
/// so a column that cannot be typed into cannot be pasted into either.
///
/// Phase 2900 — a paste is a cell edit, so it writes the rows back in SOURCE
/// order: each planned (display) row is addressed by its index in
/// `resolvedRows`, and the sort stays a view.
let gridPasteCommit
    (ctx: IRenderCtx<'Msg>)
    (spec: DataGridSpec<'Msg>)
    (resolvedRows: Row list)
    (displayed: (int * Row) list)
    (rowOffset: int)
    (dest: Binding<Row seq>)
    : int -> int -> string -> bool =
    let pasteColumnTargets: GridPaste.ColumnTarget option list =
        [ for col in spec.Columns ->
              match col.Value, col.Field, col.Kind, col.Editable with
              | _, _, _, Some false -> None
              | None, Some field, CellKindErased.Numeric, _ -> Some { Field = field; Numeric = true }
              | None, Some field, CellKindErased.Text, _ -> Some { Field = field; Numeric = false }
              | _ -> None ]

    fun (rowIndex: int) (columnIndex: int) (clipboardText: string) ->
        let block = GridPaste.parse clipboardText

        if not (GridPaste.isBlock block) then
            // A single field is an ordinary paste into the focused input: hand
            // it back to the browser, which does it better (selection, partial
            // replacement, the reader's own undo stack).
            false
        else
            // `rowIndex` arrives page-relative; lift it into the full sorted
            // set, exactly as the edit path does, so a paste on page two writes
            // page two.
            let plan =
                GridPaste.plan (List.length displayed) pasteColumnTargets (rowOffset + rowIndex) columnIndex block

            match plan.Writes with
            | [] ->
                // Every cell was dropped or skipped. Take the gesture anyway —
                // writing nothing is the outcome, and letting the browser insert
                // the raw block into the focused input instead would be worse
                // than doing nothing.
                true
            | writes ->
                let sourceIndex = displayed |> List.map fst |> Array.ofList

                let edits =
                    writes
                    |> List.groupBy (fun w -> w.RowIndex)
                    |> List.map (fun (displayRow, cellWrites) ->
                        sourceIndex[displayRow],
                        fun (row: Row) ->
                            cellWrites
                            |> List.fold
                                (fun (acc: Row) (w: GridPaste.CellWrite) ->
                                    let boxed =
                                        match w.Value with
                                        | CellValue.Numeric f -> box f
                                        | CellValue.Text s -> box s
                                        | _ -> box ""

                                    updateRowField acc w.Field boxed)
                                row)
                    |> Map.ofList

                writeBackTo ctx dest (Some(box (Seq.ofList (GridModel.editRowsInSourceOrder edits resolvedRows))))
                true

// ─── Custom bounded-escape verification ────────────────────────────────────
//
// `NodeKind.Custom` is the language's principled escape hatch. It carries
// optional `contentHash` + `exposedNodeIds` so the renderer can verify
// the body's identity hasn't drifted from its registered renderer AND walk
// the rendered DOM for declared interior NodeIds.
//
//   1. Hash check (synchronous, pre-dispatch). Compare the tree's declared
//      `ContentHash` against the registered renderer's hash. `Match` →
//      render normally; `MismatchAdvisory` → warn + render; `MismatchStrict`
//      → warn + route through `OnError`, else the server's refusal element
//      (`RenderParity.customStrictRefusalAttributes`); `NoTreeHash` → silent (trees
//      that haven't opted into hashing); `RegistryNoHash` → warn + render
//      (tree declared a hash but the registry has none).
//
//   2. Exposed-NodeIds check (post-mount, asynchronous via setTimeout).
//      On Fable, scan the subtree of the node's own wrapper (the element
//      carrying the Custom node's `data-fuaran-node-id`, which holds the
//      Phase 2885 Custom wrapper when one is emitted) for
//      `[data-fuaran-node-id]` and verify each declared id appears.
//      Missing ids log through `IFuaranRuntime.Warn`. Non-blocking. On
//      .NET, no-op — FUARAN053 in the validator covers the build-time
//      AST-walk for the same invariant.

/// Phase 934 / Phase 1123 — the in-flight row move: which grid released it,
/// from which ABSOLUTE index, and (since 1123) everything a DIFFERENT grid
/// needs to complete the move without reaching into the source's bindings —
/// the row's identity, the row value to insert, the transfer key it travels on,
/// and the source's own removal commit.
///
/// Module-level because the state must survive between event handlers on two
/// independent elements, and — this is what 1123 added — between elements
/// belonging to two independent grids. It carries the KEYBOARD lift as well as
/// the pointer drag: the two routes reach the same drop logic, which is why
/// there is one holder and not two.
///
/// Keyed by the source grid's own id, so a within-grid drop is a REORDER (Phase
/// 934's path) and a cross-grid one is a TRANSFER, decided by comparing ids
/// rather than by two different drag channels.
///
/// Client-only by construction — SSR renders the handle, but no event ever
/// fires there.
let mutable private gridDragSource: GridTransfer.Lifted<Map<string, obj>> option =
    None

/// Phase 1123 — write a live-region line for one grid's transfer status.
/// Imperative because the renderer holds no hooks and nothing about a lift is
/// part of the document: the region is rendered EMPTY by both pipelines, so the
/// server and the client's first render agree, and only a reader's own gesture
/// ever puts text in it. A missing element (SSR, or a grid that declares no
/// transfer) is a silent no-op rather than a throw.
let private announceTransfer (nodeId: string) (message: string) : unit =
    let el = Browser.Dom.document.getElementById (nodeId + "-fuaran-drag-status")

    if not (isNull (box el)) then
        el.textContent <- message

/// Phase 2918 — every accepting grid's landing control, by the grid's node id:
/// what it accepts and how many rows it holds, the two facts
/// `GridTransfer.placeShown` needs besides the row in flight. Written by the
/// grid's own render, so it always describes the grid as last drawn; an entry
/// whose control is not in the document is skipped, never a throw.
let private placeTargets =
    System.Collections.Generic.Dictionary<string, string option * int>()

/// Phase 2918 — show each landing control that can act on the row now in
/// flight, and hide each one that cannot. Imperative for the same reason the
/// drag holder is: a lift or a drag is not part of the document and no render
/// happens when one starts, so the controls are shown and hidden in place. A
/// render computes the same answer from the same holder, so the two never
/// disagree; every write to `gridDragSource` is followed by a call here.
let private syncPlaceControls () : unit =
    for KeyValue(nodeId, (inKey, rowCount)) in List.ofSeq placeTargets do
        let el = Browser.Dom.document.getElementById (nodeId + "-fuaran-drag-place")

        if not (isNull (box el)) then
            el.hidden <- not (GridTransfer.placeShown gridDragSource nodeId inKey rowCount)

type RowTransferChrome =
    { ReorderHeaderCells: RenderedElement list
      ReorderCellFor: int -> RenderedElement list
      ReorderRowProps: int -> IReactProperty list
      PlaceControl: unit -> RenderedElement
      TransferStatus: unit -> RenderedElement }

let buildRowTransferChrome
    (ctx: IRenderCtx<'Msg>)
    (parentNodeId: string)
    (spec: GridSpec<'Msg>)
    (rows: Row list)
    (rowOffset: int)
    (sortDescriptor: (int * SortDirection) option)
    (rowKeyOf: (Row -> string) option)
    (usableKey: string -> bool)
    : RowTransferChrome =
    let reorderCommit: (int -> int -> unit) option =
        match sortDescriptor with
        | Some _ -> None
        | None ->
            GridModel.reorderDestination spec.Reorderable spec.EditStateKey spec.Source
            |> Option.map (fun dest ->
                fun (fromAbs: int) (toAbs: int) ->
                    let moved = GridModel.moveRow fromAbs toAbs rows

                    // `moveRow` returns the SAME list instance for an
                    // out-of-range or no-op move; writing it back
                    // would churn every reader for nothing.
                    if not (obj.ReferenceEquals(moved, rows)) then
                        writeBackTo ctx dest (Some(box (Seq.ofList moved))))

    // Phase 1123 — the RELEASING half. The source resolves its own
    // removal destination and hands the target a closure over it,
    // so neither grid ever reaches into the other's bindings; the
    // destination is the shared `gridWriteDestination` rule again,
    // never a second write path.
    //
    // `None` is not "inert": a column that is a filtered view over
    // one collection has no writable slot, and that is precisely the
    // case cross-container transfer exists for — the record is still
    // written to the shared key, and the application applies it.
    let releaseCommit: (int -> unit) option =
        GridModel.transferDestination spec.TransferOutKey spec.EditStateKey spec.Source
        |> Option.map (fun dest ->
            fun (absolute: int) ->
                let remaining = GridTransfer.removeAt absolute rows

                if not (obj.ReferenceEquals(remaining, rows)) then
                    writeBackTo ctx dest (Some(box (Seq.ofList remaining))))

    // Phase 1123 — everything a lift carries. Built here because
    // only this grid knows its own rows, its own identity slot and
    // its own removal destination; the consuming grid gets a value
    // and a closure and needs none of that.
    let liftedAt (absolute: int) : GridTransfer.Lifted<Row> option =
        if absolute < 0 || absolute >= List.length rows then
            None
        else
            let row = List.item absolute rows

            // A transfer must NAME what moved, and `rowKey` erases to
            // the `"<closure>"` placeholder on decode. Without a usable
            // identity the row can still be REORDERED inside its own
            // grid, so the drag is still begun — only its transfer half
            // is withheld. FUARAN130 reports the declaration that got
            // here.
            let itemId =
                match rowKeyOf with
                | Some keyOf ->
                    let k = keyOf row
                    if usableKey k then k else ""
                | None -> ""

            Some
                { SourceNodeId = parentNodeId
                  SourceIndex = absolute
                  ItemId = itemId
                  OutKey = (if itemId = "" then None else spec.TransferOutKey)
                  Row = row
                  Release = releaseCommit |> Option.map (fun r -> fun () -> r absolute) }

    // Advertised only where each key acts — the arrows where this
    // grid reorders, the chord where it releases (Phase 2918). An
    // undiscoverable shortcut and an advertised one that does
    // nothing are the same defect from opposite sides.
    let transferShortcuts =
        GridTransfer.handleShortcuts reorderCommit.IsSome spec.TransferOutKey.IsSome

    // Phase 1123 — the RECEIVING half: write the record the wire
    // specifies, then apply each end's own commit where that end has
    // a destination. The record is written FIRST and unconditionally,
    // because it is the only part of a transfer that is promised on
    // every source shape.
    let transferInDestination =
        GridModel.transferDestination spec.TransferInKey spec.EditStateKey spec.Source

    let receive (lifted: GridTransfer.Lifted<Row>) (index: int) : unit =
        match spec.TransferInKey with
        | None -> ()
        | Some inKey ->
            let at = GridTransfer.clampInsert index (List.length rows)

            // Routed through `runSynthesisedAction` so the write
            // crosses the same gate, scope routing and
            // host-reserved-key guard as any tree-originated
            // `Action.SetState` — the sort header's and the pager's
            // path exactly.
            runSynthesisedAction
                ctx
                (Action.SetState(
                    inKey,
                    Some(GridTransfer.record lifted.ItemId lifted.SourceNodeId parentNodeId at),
                    None
                ))

            transferInDestination
            |> Option.iter (fun dest ->
                writeBackTo ctx dest (Some(box (Seq.ofList (GridTransfer.insertAt at lifted.Row rows)))))

            lifted.Release |> Option.iter (fun release -> release ())
            gridDragSource <- None
            syncPlaceControls ()

            announceTransfer parentNodeId (GridTransfer.placeAnnouncement lifted.ItemId at (List.length rows + 1))

    // Phase 1123 — the visible drop state, toggled IMPERATIVELY on
    // the element whose own handler is running. The renderer holds no
    // hooks, and `:hover` is not updated during an HTML5 drag, so
    // there is no declarative route to "a compatible row is over me";
    // a class added and removed inside the drag handlers touches
    // nothing React re-renders, since no render happens between
    // `dragover` and `drop`. It is transient view state and never
    // part of the document.
    let dropStateOn (target: obj) (on: bool) : unit =
        if not (isNull target) then
            let el = target :?> Browser.Types.HTMLElement

            if on then
                el.classList.add "fuaran-drag-over"
            else
                el.classList.remove "fuaran-drag-over"

    // The handle is a real <button>: focusable, keyboard-activatable
    // and screen-reader announced with no ARIA re-plumbing. Keyboard
    // is arrow keys on the focused handle — the current pattern for
    // list reorder (`aria-grabbed` is deprecated and deliberately
    // absent); pointer is native HTML5 drag onto any row.
    //
    // Phase 1123 — drawn for a grid that declares `transferOutKey`
    // too, not only a reorderable one: the handle IS the drag source
    // and the keyboard lift point, so a releasing grid without one
    // would declare a capability with no way to invoke it. The arrow
    // keys still belong to `reorderCommit` alone.
    let handleShown = reorderCommit.IsSome || spec.TransferOutKey.IsSome

    // The name states the routes this handle ACTUALLY has, because a
    // handle on a transfer-only grid cannot be arrow-keyed and one on
    // a reorder-only grid cannot be lifted out — announcing either as
    // available would be the fake affordance in words rather than in
    // markup.
    let handleLabel (absolute: int) (total: int) : string =
        match reorderCommit.IsSome, spec.TransferOutKey.IsSome with
        | true, true ->
            sprintf
                "Move row %d of %d — drag, press an arrow key to reorder, or Control+X to lift it into another list"
                (absolute + 1)
                total
        | true, false -> sprintf "Reorder row %d of %d — drag, or press an arrow key to move it" (absolute + 1) total
        | false, _ ->
            sprintf "Move row %d of %d — drag, or press Control+X to lift it into another list" (absolute + 1) total

    let reorderCellFor (rowIndex: int) : RenderedElement list =
        if not handleShown then
            []
        else
            let absolute = rowOffset + rowIndex
            let total = List.length rows

            [ Html.td
                  [ prop.className "fuaran-grid-reorder-cell"
                    prop.children
                        [ Html.button
                              [ prop.className "fuaran-grid-reorder-handle"
                                prop.type' "button"
                                prop.custom ("data-reorder-handle", string absolute)
                                prop.draggable true
                                prop.custom ("aria-label", handleLabel absolute total)
                                yield!
                                    transferShortcuts
                                    |> Option.map (fun keys -> prop.custom ("aria-keyshortcuts", keys))
                                    |> Option.toList
                                prop.onDragStart (fun _ ->
                                    gridDragSource <- liftedAt absolute
                                    // Deferred past the event: showing an
                                    // element while the browser is still
                                    // starting a drag can cancel the drag.
                                    Browser.Dom.window.setTimeout (syncPlaceControls, 0) |> ignore)
                                prop.onDragEnd (fun _ ->
                                    gridDragSource <- None
                                    syncPlaceControls ())
                                prop.onKeyDown (fun (e: Browser.Types.KeyboardEvent) ->
                                    match e.key, reorderCommit with
                                    | "ArrowUp", Some commit ->
                                        e.preventDefault ()
                                        commit absolute (absolute - 1)
                                    | "ArrowDown", Some commit ->
                                        e.preventDefault ()
                                        commit absolute (absolute + 1)
                                    | key, _ ->
                                        // Phase 1123 — the keyboard route into a transfer,
                                        // beside the arrow keys rather than replacing them:
                                        // a lift moves a row BETWEEN lists, the arrows move
                                        // it WITHIN one, and between them they reach every
                                        // position the pointer reaches. Lift fires only where
                                        // this grid declares it may release — a chord that
                                        // silently did nothing on a reorder-only grid would
                                        // be exactly the fake affordance the announcements
                                        // exist to prevent.
                                        match
                                            GridTransfer.keyIntent key (e.ctrlKey || e.metaKey), spec.TransferOutKey
                                        with
                                        | GridTransfer.TransferIntent.Lift, Some _ ->
                                            e.preventDefault ()

                                            match liftedAt absolute with
                                            | Some lifted ->
                                                gridDragSource <- Some lifted
                                                syncPlaceControls ()

                                                announceTransfer
                                                    parentNodeId
                                                    (GridTransfer.liftAnnouncement lifted.ItemId)
                                            | None -> ()
                                        | GridTransfer.TransferIntent.Cancel, _ ->
                                            if gridDragSource.IsSome then
                                                e.preventDefault ()
                                                gridDragSource <- None
                                                syncPlaceControls ()

                                                announceTransfer parentNodeId GridTransfer.cancelAnnouncement
                                        | _ -> ())
                                prop.text "\u28ff" ] ] ] ]

    let reorderHeaderCells: RenderedElement list =
        if not handleShown then
            []
        else
            [ Html.th
                  [ prop.className "fuaran-grid-reorder-header"
                    prop.custom ("scope", "col")
                    prop.custom ("aria-label", (if spec.TransferOutKey.IsSome then "Move" else "Reorder")) ] ]

    // Phase 934 / Phase 1123 — the drop-target props a row gains.
    // `preventDefault` on dragover is what marks the row droppable to
    // the browser.
    //
    // ONE set of handlers for BOTH routes, deliberately: a row is a
    // drop target for its own grid's reorder and for a transfer
    // arriving from another grid, and two prop lists would hand React
    // two `onDrop`s of which only the last survives — a silent
    // shadowing rather than an error. Which route applies is decided
    // by comparing the lifted row's source id with this grid's,
    // exactly as the module-level holder's doc comment says.
    let reorderRowProps (rowIndex: int) : IReactProperty list =
        let absolute = rowOffset + rowIndex

        let reorderRoute (lifted: GridTransfer.Lifted<Row>) =
            match reorderCommit with
            | Some commit when lifted.SourceNodeId = parentNodeId -> Some commit
            | _ -> None

        let transferRoute (lifted: GridTransfer.Lifted<Row>) =
            GridTransfer.canReceive lifted parentNodeId spec.TransferInKey

        if reorderCommit.IsNone && spec.TransferInKey.IsNone then
            []
        else
            [ prop.onDragOver (fun (e: Browser.Types.DragEvent) ->
                  match gridDragSource with
                  | Some lifted when (reorderRoute lifted).IsSome || transferRoute lifted ->
                      e.preventDefault ()
                      dropStateOn e.currentTarget true
                  | _ -> ())
              prop.onDragLeave (fun (e: Browser.Types.DragEvent) -> dropStateOn e.currentTarget false)
              prop.onDrop (fun (e: Browser.Types.DragEvent) ->
                  dropStateOn e.currentTarget false

                  match gridDragSource with
                  | Some lifted ->
                      match reorderRoute lifted with
                      | Some commit ->
                          e.preventDefault ()
                          gridDragSource <- None
                          syncPlaceControls ()
                          commit lifted.SourceIndex absolute
                      | None ->
                          if transferRoute lifted then
                              e.preventDefault ()
                              receive lifted absolute
                  | None -> ()) ]

    // Phase 1123 — the KEYBOARD landing point, and the pointer's
    // append target. One focusable control per accepting grid rather
    // than a tab stop on every row: a reader lifts with Control+X,
    // tabs to the list they want, activates this, and then uses Phase
    // 934's arrow keys to position the row. Two shipped affordances
    // reach between them everywhere the pointer reaches, and the tab
    // order grows by one element per LIST instead of one per ROW.
    //
    // Phase 2918 — shown only when it can act (`placeShown`): while a
    // row this list can receive is dragged or lifted, and always on an
    // EMPTY list. Hidden with the native attribute, so a hidden control
    // is out of the tab order and the accessibility tree alike; the
    // lift announcement says where to go once it appears. Nothing is in
    // flight at a first render, so it draws the same thing every time.
    //
    // Activated with nothing lifted (an empty list, or a programmatic
    // click) it REFUSES OUT LOUD rather than doing nothing, and says
    // what to do in plain terms.
    let placeControl () : RenderedElement =
        match spec.TransferInKey with
        | None -> Html.none
        | Some _ ->
            placeTargets.[parentNodeId] <- (spec.TransferInKey, List.length rows)

            Html.button
                [ prop.id (parentNodeId + "-fuaran-drag-place")
                  prop.className "fuaran-drag-place"
                  prop.type' "button"
                  prop.hidden (
                      not (GridTransfer.placeShown gridDragSource parentNodeId spec.TransferInKey (List.length rows))
                  )
                  prop.custom ("aria-label", GridTransfer.placeAccessibleName)
                  prop.onDragOver (fun (e: Browser.Types.DragEvent) ->
                      match gridDragSource with
                      | Some lifted when GridTransfer.canReceive lifted parentNodeId spec.TransferInKey ->
                          e.preventDefault ()
                          dropStateOn e.currentTarget true
                      | _ -> ())
                  prop.onDragLeave (fun (e: Browser.Types.DragEvent) -> dropStateOn e.currentTarget false)
                  prop.onDrop (fun (e: Browser.Types.DragEvent) ->
                      dropStateOn e.currentTarget false

                      match gridDragSource with
                      | Some lifted when GridTransfer.canReceive lifted parentNodeId spec.TransferInKey ->
                          e.preventDefault ()
                          receive lifted (List.length rows)
                      | _ -> ())
                  prop.onClick (fun _ ->
                      match gridDragSource with
                      | Some lifted when GridTransfer.canReceive lifted parentNodeId spec.TransferInKey ->
                          receive lifted (List.length rows)
                      | _ -> announceTransfer parentNodeId GridTransfer.nothingLiftedAnnouncement)
                  prop.text GridTransfer.placeLabel ]

    // Rendered EMPTY by both pipelines, so the server's markup and
    // the client's first render agree and hydration finds what it
    // expects; only a reader's own gesture ever puts text in it.
    let transferStatus () : RenderedElement =
        Html.div
            [ prop.id (parentNodeId + "-fuaran-drag-status")
              prop.className "fuaran-drag-status"
              prop.custom ("role", "status")
              prop.custom ("aria-live", "polite") ]

    // Phase 818 — the sortable-header affordance for a
    // `sortStateKey` grid. A header whose column declares a
    // `field` renders as a sortable affordance (the Phase-801
    // static-table presentation vocabulary: `data-sortable` +
    // live `aria-sort`, keyboard-activatable); clicking header N
    // dispatches the equivalent of
    // `SetState(sortStateKey, {"column": N, "direction": …})` —
    // routed through `runAction` so the gate + host-reserved-key
    // guard + scope-aware store apply exactly as any tree write.
    // A field-less closure column is not sortable and renders
    // without the affordance.

    { ReorderHeaderCells = reorderHeaderCells
      ReorderCellFor = reorderCellFor
      ReorderRowProps = reorderRowProps
      PlaceControl = placeControl
      TransferStatus = transferStatus }

let renderHeading (ctx: IRenderCtx<'Msg>) (style: SemanticStyle) (spec: HeadingSpec) : RenderedElement =
    Emit.plan (ElementPlan.DisplayPlan.heading ctx.Sources style spec)

let renderMarkdown (ctx: IRenderCtx<'Msg>) (parentNodeId: string) (spec: MarkdownSpec) : RenderedElement =
    let streamOpen =
        MarkdownStreamingPolicy.isStreaming parentNodeId ctx.Policy.MarkdownStreaming

    Emit.plan (ElementPlan.DisplayPlan.markdownWithStreaming ctx.Policy.Egress streamOpen ctx.Sources spec)

let renderText (ctx: IRenderCtx<'Msg>) (spec: TextSpec) : RenderedElement =
    Emit.plan (ElementPlan.DisplayPlan.text ctx.Sources spec)

let renderMetric
    (renderChild: ChildRenderer<'Msg>)
    (ctx: IRenderCtx<'Msg>)
    (parentNodeId: string)
    (state: StateBehaviour<'Msg>)
    (style: SemanticStyle)
    (spec: MetricSpec)
    : RenderedElement =
    // Phase 632 — a scalar slot: a `Binding.Transform` resolves to its 1×1
    // result cell.
    // Phase 2209 — the bound field rides the same evaluation (§3.6.27).
    let resolution, field =
        BindingResolver.resolveScalarWithField BindingResolver.cellToFloat ctx.Sources spec.Value

    match ElementPlan.DisplayPlan.stateSlot parentNodeId state resolution with
    | Some slot -> renderChild ctx slot
    | None ->
        // Phase 2749 — the derivation affordance, under the policy alone
        // (`Off`: the plan is the metric's, untouched).
        Emit.plan (
            ElementPlan.DerivationPlan.around
                (ElementPlan.DerivationPlan.forBinding ctx.Policy ctx.Sources spec.Value)
                (ElementPlan.RefreshPlan.aroundMetric
                    // Phase 2751 — the refresh marks, inside the derivation
                    // host (`Off`: the metric's plan, untouched).
                    (ElementPlan.RefreshPlan.forBinding ctx.Policy ctx.Sources spec.Value)
                    (ElementPlan.DisplayPlan.metric ctx.Sources resolution field style spec))
        )

let renderBadge (ctx: IRenderCtx<'Msg>) (style: SemanticStyle) (spec: BadgeSpec) : RenderedElement =
    Emit.plan (ElementPlan.DisplayPlan.badge ctx.Sources style spec)

let renderSkeleton (spec: SkeletonSpec) : RenderedElement =
    match RenderBudgetScope.current () with
    | Some b ->
        let emitted, truncated = FragmentExpansion.consumeSkeletonRows b spec.Rows
        Emit.plan (ElementPlan.DisplayPlan.skeletonWith emitted truncated)
    | None -> Emit.plan (ElementPlan.DisplayPlan.skeleton spec)

let renderIcon (style: SemanticStyle) (spec: IconSpec) : RenderedElement =
    Emit.plan (ElementPlan.DisplayPlan.icon style spec)

let renderProgress
    (renderChild: ChildRenderer<'Msg>)
    (ctx: IRenderCtx<'Msg>)
    (parentNodeId: string)
    (state: StateBehaviour<'Msg>)
    (style: SemanticStyle)
    (spec: ProgressSpec)
    : RenderedElement =
    let resolution = BindingResolver.resolve ctx.Sources spec.Fraction

    match ElementPlan.DisplayPlan.stateSlot parentNodeId state resolution with
    | Some slot -> renderChild ctx slot
    | None ->
        Emit.plan (
            ElementPlan.DisplayPlan.progress
                ctx.Sources
                (ElementPlan.styleSite ctx.Policy.Csp None parentNodeId)
                resolution
                style
                spec
        )

let renderDivider (ctx: IRenderCtx<'Msg>) (spec: DividerSpec) : RenderedElement =
    Emit.plan (ElementPlan.DisplayPlan.divider ctx.Sources spec)

let renderLabelValueRow
    (renderChild: ChildRenderer<'Msg>)
    (ctx: IRenderCtx<'Msg>)
    (parentNodeId: string)
    (state: StateBehaviour<'Msg>)
    (style: SemanticStyle)
    (spec: LabelValueRowSpec)
    : RenderedElement =
    // Phase 632 — a scalar slot, as `Metric`'s.
    let resolution = BindingResolver.resolveScalarFloat ctx.Sources spec.Value

    match ElementPlan.DisplayPlan.stateSlot parentNodeId state resolution with
    | Some slot -> renderChild ctx slot
    | None -> Emit.plan (ElementPlan.DisplayPlan.labelValueRow ctx.Sources resolution style spec)

let renderFact (ctx: IRenderCtx<'Msg>) (style: SemanticStyle) (spec: FactSpec) : RenderedElement =
    Emit.plan (ElementPlan.DisplayPlan.fact ctx.Sources style spec)

let renderList (ctx: IRenderCtx<'Msg>) (spec: ListSpec) : RenderedElement =
    Emit.plan (ElementPlan.DisplayPlan.list ctx.Sources spec)

let renderCodeBlock (spec: CodeBlockSpec) : RenderedElement =
    Emit.plan (ElementPlan.DisplayPlan.codeBlock spec)

let renderMath (spec: MathSpec) : RenderedElement =
    Emit.plan (ElementPlan.DisplayPlan.math spec)

let renderStaticGrid
    (ctx: IRenderCtx<'Msg>)
    (parentNodeId: string)
    (spec: GridSpec<'Msg>)
    (sr: StaticRows<'Msg>)
    : RenderedElement =
    // Phase 2290 — the table (and, when `Exportable`, its export button —
    // ruling R10) is `ElementPlan.VisPlan.staticGrid`, shared with the
    // server. Phase 1125 — a static grid holds its rows IN THE TREE, so
    // the scope is never a page; what is exported is the resolved cell
    // TEXT, exactly what the table shows.
    let project () = GridExport.staticRecords ctx.Sources sr

    // Phase 2474 — a selectable static table's row click publishes the
    // row's record (`GridModel.staticRow`, what the designed-selection seed
    // lays down) under the table's own id: the Phase 427 default on the
    // static leg. Ungated for 427's reason — a node publishes only under
    // its own id. A static row honours no row-action closure.
    let attach: Emit.Attach =
        fun point key ->
            match point with
            | ElementPlan.Attach.GridRowSelect ->
                match System.Int32.TryParse key with
                | true, i when i >= 0 && i < List.length sr.Rows ->
                    [ prop.onClick (fun _ ->
                          let texts =
                              List.item i sr.Rows |> List.map (BindingResolver.resolveTextSource ctx.Sources)

                          SelectionStore.set parentNodeId (box (GridModel.staticRow spec.Columns texts))) ]
                | _ -> []
            | ElementPlan.Attach.StaticRowAction ->
                match sr.RowAction, System.Int32.TryParse key with
                | Some actions, (true, i) when i >= 0 && i < List.length actions ->
                    let ra = List.item i actions

                    [ prop.onClick (fun e ->
                          e.stopPropagation ()
                          runAction ctx ra.Action) ]
                | _ -> []
            | _ -> gridExportAttach ctx parentNodeId project point key

    // Phase 2768 — a host that refuses export gets the table alone.
    let spec =
        { spec with
            Exportable = GridExport.offered ctx.Policy spec.Exportable }

    Emit.planWith attach (ElementPlan.VisPlan.staticGrid ctx.Sources parentNodeId spec sr)

let renderGridCell
    (renderChild: ChildRenderer<'Msg>)
    (ctx: IRenderCtx<'Msg>)
    (commit: (CellValue -> unit) option)
    // Phase 1126 — a structured-paste handler for this cell, when the grid has
    // an edit destination and this column can receive one. Returns `true` when
    // it handled the block (the caller then suppresses the browser's own
    // paste), `false` when the payload was a single value and belongs to the
    // input's native handling.
    (paste: (string -> bool) option)
    (col: ColumnErased<'Msg>)
    (colIndex: int)
    (rowLabel: string)
    (row: Row)
    : RenderedElement =
    // Phase 425 — the closure wins when present; else the declarative `Field` projects the row
    // property; else the cell is empty. A decoded grid renders data from `Field` with zero host code.
    let value =
        match col.Value with
        | Some accessor -> accessor row
        | None ->
            match col.Field with
            | Some field -> BindingResolver.projectRowFieldValue row field
            | None -> CellValue.Empty

    // Phase 1126 — the paste props for an editable cell's input, or nothing.
    // A block is consumed and the default suppressed; a single value falls
    // through to the browser untouched, on exactly the `FileUploadDrop`
    // reasoning — swallowing every paste that reaches an input would be a route
    // to a bug nobody could see the cause of.
    let pasteProps: IReactProperty list =
        match paste with
        | None -> []
        | Some handle ->
            [ prop.onPaste (fun (e: Browser.Types.ClipboardEvent) ->
                  let text: string = e.clipboardData.getData "text/plain"

                  if not (System.String.IsNullOrEmpty text) && handle text then
                      e.preventDefault ()) ]

    // Cell rendering is largely text-based for the non-interactive Kinds
    // (Text / Numeric / Date) and delegates to a typed renderer for the
    // interactive ones. The simple-table fallback handles Text/Numeric/
    // Date plus Editable + Checkbox + Button + Link + Pill + Progress
    // here; AG Grid adapter handles the full set with native AG Grid
    // cell renderers.
    match col.Kind with
    | CellKindErased.Text
    | CellKindErased.Numeric
    | CellKindErased.Date ->
        // Phase 663 — a `commit` (the grid-level State write-back, threaded from `renderGrid`
        // only for Field-projected Text/Numeric cells on an editable State-sourced grid) turns
        // the display cell into the same input shapes as `CellKindErased.Editable`, committing
        // the RAW value (never the formatted rendering). Absent `commit`, the display cell is
        // byte-identical to the pre-663 span.
        match commit with
        | Some commitCell ->
            match col.Kind, value with
            | CellKindErased.Numeric, CellValue.Numeric n ->
                Html.input
                    [ prop.className "fuaran-grid-cell-editable"
                      prop.type' "number"
                      prop.value n
                      prop.onChange (fun (v: float) ->
                          // An empty / mid-edit number input parses NaN — never commit it
                          // (a NaN cell would silently flatten every chart on the key).
                          if not (System.Double.IsNaN v) then
                              commitCell (CellValue.Numeric v))
                      yield! pasteProps ]
            | CellKindErased.Numeric, _ ->
                // An Empty (or non-numeric) cell in a Numeric column: text input, committed
                // only when the entry parses numerically.
                Html.input
                    [ prop.className "fuaran-grid-cell-editable"
                      prop.type' "text"
                      prop.value (Formatting.formatCellValue CellFormat.None value)
                      prop.onChange (fun (v: string) ->
                          match System.Double.TryParse v with
                          | true, f -> commitCell (CellValue.Numeric f)
                          | false, _ -> ())
                      yield! pasteProps ]
            | _, _ ->
                let current =
                    match value with
                    | CellValue.Text s -> s
                    | other -> Formatting.formatCellValue CellFormat.None other

                Html.input
                    [ prop.className "fuaran-grid-cell-editable"
                      prop.type' "text"
                      prop.value current
                      prop.onChange (fun (v: string) -> commitCell (CellValue.Text v))
                      yield! pasteProps ]
        | None -> Html.span [ prop.text (Formatting.formatCellValueIn ctx.Sources.Locale col.Format value) ]
    // Phase 1126 — the `Editable` cell kind carries NO paste handler,
    // deliberately. Its commit is an author closure per cell, so a block would
    // have to be applied one `runAction` at a time and the author's own handler
    // would see N gestures where the reader made one. The block path belongs to
    // the DECLARATIVE cells above, whose destination the grid itself owns and
    // can write in a single pass.
    | CellKindErased.Editable onEdit ->
        // The generated `onEdit` handler is optional — a `None` handler keeps
        // the identical input DOM but commits nothing (inert, exactly like the
        // old decoded no-op action).
        let runEdit (edited: CellValue) =
            match onEdit with
            | Some f -> runAction ctx (f (row, edited))
            | None -> ()

        match value with
        | CellValue.Numeric n ->
            Html.input
                [ prop.className "fuaran-grid-cell-editable"
                  prop.type' "number"
                  prop.value n
                  prop.onChange (fun (v: float) ->
                      // As on the declarative path (Phase 663): an empty / mid-edit number
                      // input parses NaN, and a NaN is never committed.
                      if not (System.Double.IsNaN v) then
                          runEdit (CellValue.Numeric v)) ]
        | CellValue.Text s ->
            Html.input
                [ prop.className "fuaran-grid-cell-editable"
                  prop.type' "text"
                  prop.value s
                  prop.onChange (fun (v: string) -> runEdit (CellValue.Text v)) ]
        | _ -> Html.span [ prop.text (Formatting.formatCellValueIn ctx.Sources.Locale col.Format value) ]
    | CellKindErased.Checkbox(getValue, onToggle) ->
        let current = getValue row

        Html.input
            [ prop.type' "checkbox"
              prop.custom ("aria-label", ElementPlan.VisPlan.checkboxAccessibleName col colIndex rowLabel)
              prop.isChecked current
              prop.onChange (fun (b: bool) ->
                  match onToggle with
                  | Some f -> runAction ctx (f (row, b))
                  | None -> ()) ]
    | CellKindErased.Button(label, onClick, whenField, whenEquals, disabledField, labelField) ->
        let state =
            GridModel.evalRowButton
                row
                (BindingResolver.resolveTextSource ctx.Sources)
                label
                whenField
                whenEquals
                disabledField
                labelField

        if not state.Visible then
            Html.none
        else
            Html.button
                [ prop.className "fuaran-grid-cell-button"
                  if state.Disabled then
                      prop.disabled true
                  prop.text state.Label
                  prop.onClick (fun e ->
                      e.stopPropagation () // don't trigger row-click handler

                      if not state.Disabled then
                          match onClick with
                          | Some f -> runAction ctx (f row)
                          | None -> ()) ]
    | CellKindErased.ButtonGroup buttons ->
        Html.span
            [ prop.className "fuaran-grid-cell-button-group"
              prop.children
                  [ for (buttonIndex, item) in List.indexed buttons do
                        let state =
                            GridModel.evalRowButton
                                row
                                (BindingResolver.resolveTextSource ctx.Sources)
                                item.Label
                                item.WhenField
                                item.WhenEquals
                                item.DisabledField
                                item.LabelField

                        if state.Visible then
                            yield
                                Html.button
                                    [ prop.key (reconciliationKey None buttonIndex)
                                      prop.className "fuaran-grid-cell-button"
                                      if state.Disabled then
                                          prop.disabled true
                                      prop.text state.Label
                                      prop.onClick (fun e ->
                                          e.stopPropagation ()

                                          if not state.Disabled then
                                              match item.OnClick with
                                              | Some f -> runAction ctx (f row)
                                              | None -> ()) ] ] ]
    | CellKindErased.Link(href, label) ->
        // Phase 1026 — the ambient destination policy, same as the `Link` node.
        // Worth stating that this call site is not an afterthought: the href
        // here comes from a ROW ACCESSOR over bound data, so a single decoded
        // tree emits one per row, and a grid pointed at attacker-influenced
        // rows is the highest-volume egress surface the renderer has.
        let safeHref, egressAttrs =
            Sanitize.sanitizeUrlForEgress ctx.Policy.Egress Sanitize.EgressClass.Hyperlink (href row)

        Html.a (
            [ prop.className "fuaran-grid-cell-link"
              prop.href safeHref
              prop.text (BindingResolver.resolveTextSource ctx.Sources (label row)) ]
            @ Emit.attrs egressAttrs
        )
    | CellKindErased.Pill(label, tone) ->
        Html.span
            [ prop.className (Css.gridCellPill (Theme.toneVar (tone row)))
              prop.text (BindingResolver.resolveTextSource ctx.Sources (label row)) ]
    | CellKindErased.TonedPill(field, toneMap, defaultTone) ->
        // Phase 750 — the declarative twin. Deliberately the SAME element, class
        // vocabulary and text as the hosted `Pill` arm above: the wire variant exists
        // to make the tone rule *expressible*, not to render differently, and a
        // parity test pins the two against each other.
        let label, tone = GridModel.tonedPillOf row field toneMap defaultTone

        Html.span [ prop.className (Css.gridCellPill (Theme.toneVar tone)); prop.text label ]
    | CellKindErased.Progress(fraction, label) ->
        let f = fraction row

        Html.div
            [ prop.className "fuaran-grid-cell-progress"
              prop.children
                  [ Html.div
                        [ prop.className "fuaran-grid-cell-progress-fill"
                          prop.style [ style.width (length.percent (f * 100.0)) ] ]
                    match label with
                    | Some l -> Html.span [ prop.text (BindingResolver.resolveTextSource ctx.Sources (l row)) ]
                    | None -> Html.none ] ]
    | CellKindErased.Custom render' ->
        // Custom cell renderers nest a full Node<'Msg> inside the cell.
        let nestedNode = render' Runtime.JsonBridge.jsToJVal

        renderChild ctx nestedNode
