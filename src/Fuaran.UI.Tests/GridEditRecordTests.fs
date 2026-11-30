module Fuaran.UI.Tests.GridEditRecord

// ============================================================================
//  Phase 2750 — a declared grid edit is written as its `GridEdit` record.
//
//  A grid declaring `editOpKey` writes each committed cell edit as the certified
//  `GridEdit` payload to that key, beside the whole-rows write to its edit
//  destination, which does not change. These cases drive the closure an editable
//  cell carries (`Render.gridCellCommit`, the Phase 1141 harness rule) and pin
//  the walk's four rules:
//
//    (a) the record's op is the op a host closure that names the same cell
//        builds: `SetCell(column, <the row's index in the table the key holds>,
//        <the cell typed by its column>)` — under a sort, the display index is
//        NOT that index;
//    (b) one gesture, one verdict: a non-finite entry or a cell the column's type
//        does not admit writes NEITHER the record nor the rows;
//    (c) a grid without the member writes the rows exactly as before, and no
//        record;
//    (d) a grid whose destination is not its own `State` source writes no record.
// ============================================================================

open Expecto
open Fuaran.Core
open Fuaran.Compute
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open Fuaran.UI.Renderer.Runtime

/// A runtime that permits every dispatch and records each `SetState` it is
/// handed (the record's route), delegating the rest to the diagnostic runtime.
type private RecordingRuntime() =
    let writes = ResizeArray<string * JVal>()
    member _.Writes = List.ofSeq writes

    interface IFuaranRuntime with
        member _.Call(endpoint, onResult) =
            Runtime.diagnostic.Call(endpoint, onResult)

        member _.Notify(channel, payload) =
            Runtime.diagnostic.Notify(channel, payload)

        member _.Navigate(route) = Runtime.diagnostic.Navigate(route)
        member _.SetState(key, value) = writes.Add(key, value)

        member _.InvokeAiTool(toolName, args) =
            Runtime.diagnostic.InvokeAiTool(toolName, args)

        member _.WriteToClipboard(text) =
            Runtime.diagnostic.WriteToClipboard(text)

        member _.ReadFileBody(file, encoding, onRead) =
            Runtime.diagnostic.ReadFileBody(file, encoding, onRead)

        member _.Warn(_) = ()
        member _.LayoutObserver = None
        member _.TryRenderCustom(_, _, _) = None
        member _.TryGetCustomRenderer(_, _) = None
        member _.TryRenderCustomInScope(_, _, _, _) = None
        member _.TryGetCustomRendererInScope(_, _, _) = None
        member _.CanDispatch(_) = true
        member _.TryLoadGuest(_) = None

let private row (id: string) (qty: int) : Row =
    Map.ofList [ "id", box id |> Unchecked.nonNull; "qty", box qty |> Unchecked.nonNull ]

/// Three rows in SOURCE order. Sorted by `qty` descending they read c, a, b — so
/// row "b" is display index 2 and source index 1, which is the case that tells a
/// display-index op from a source-index one.
let private source = [ row "a" 5; row "b" 3; row "c" 9 ]

/// The grid's displayed set under that sort: each row beside its SOURCE index,
/// the shape `GridModel.sortIndexedByDescriptor` hands the commit (Phase 2900).
let private sortedDescending =
    source
    |> List.mapi (fun i r -> i, r)
    |> List.sortByDescending (fun (_, r) -> unbox<int> (Map.find "qty" r))

let private gridSpec (editStateKey: string option) (editOpKey: string option) (sourceKey: string) =
    match (Fuaran.UI.Generated.mkDataGrid "g" [] (Binding.State(sourceKey, None))).Kind with
    | NodeKind.DataGrid spec ->
        { spec with
            Editable = true
            RowKeyField = Some "id"
            EditStateKey = editStateKey
            EditOpKey = editOpKey }
    | _ -> failwith "mkDataGrid built something other than a DataGrid"

let private keyPrefix = "gerec-"

/// Run one commit through the closure a rendered editable cell carries, over a
/// fresh store slot holding `source`, and report what it wrote.
let private commitOnce
    (suffix: string)
    (editStateKey: string option)
    (editOpKey: string option)
    (displayIndex: int)
    (entry: CellValue)
    =
    let sourceKey = keyPrefix + suffix
    let runtime = RecordingRuntime()
    StateStore.set sourceKey (box (Seq.ofList source) |> Unchecked.nonNull)

    try
        let ctx =
            { Render.RenderContext.create BindingResolver.empty ignore (Fuaran.UI.Fuaran.divider "gerec-host") with
                Runtime = runtime }

        let spec = gridSpec editStateKey editOpKey sourceKey

        match GridModel.editDestination spec.Editable spec.EditStateKey spec.Source with
        | None -> failwith "the grid under test has no edit destination"
        | Some dest ->
            let before = StateStore.snapshot ()
            Render.gridCellCommit ctx spec source sortedDescending 0 dest displayIndex "qty" entry
            let after = StateStore.snapshot ()
            let destKey = defaultArg editStateKey sourceKey
            let rowsChanged = Map.tryFind destKey before <> Map.tryFind destKey after
            sourceKey, runtime.Writes, rowsChanged, Map.tryFind destKey after
    finally
        StateStore.remove sourceKey
        editStateKey |> Option.iter StateStore.remove

/// What a host closure naming the same cell builds: the row found by its key in
/// the table the destination holds, and the cell typed by its column — the
/// showcase's undo-grid `opOf` (Phase 2395), restated.
let private closureOp (table: Table) (key: string) (column: string) (value: Cell) : ColumnOp =
    let ids = Table.tryColumn "id" table |> Option.get

    let index =
        List.init (Table.rowCount table) (fun i -> i)
        |> List.find (fun i -> Fuaran.Core.Column.cell i ids = Cell.Str key)

    SetCell(column, index, value)

let private recordOf (writes: (string * JVal) list) (opKey: string) : GridEdit =
    match writes with
    | [ key, value ] when key = opKey ->
        match GridEdit.decodeJson value with
        | Ok edit -> edit
        | Error m -> failwithf "the record did not decode: %s" m
    | other -> failwithf "expected exactly one record write to %s, got %A" opKey other

/// Phase 2900 — the canonical bytes of a written rows value, the form the
/// TypeScript twin compares.
let private rowsBytes (written: obj option) : string option =
    written
    |> Option.bind BindingResolver.jvalOfResolved
    |> Option.map (Canonical.write Rendering.CrossHost)

/// Phase 2900 — the rows bytes of one sorted edit (display index 2, row "b", qty
/// 21), the literal both renderers' tests pin: source order, one cell changed.
[<Literal>]
let private ROWS_AFTER_SORTED_EDIT =
    """[{"id":"a","qty":5},{"id":"b","qty":21},{"id":"c","qty":9}]"""

[<Tests>]
let tests =
    testSequenced
    <| testList
        "a declared grid edit is written as its GridEdit record (Phase 2750)"
        [ test "the record's op is the op the closure path builds, addressed in source order under a sort" {
              let sourceKey, writes, rowsChanged, _ =
                  commitOnce "declared" None (Some "orders.edits") 2 (CellValue.Numeric 21.0)

              let edit = recordOf writes "orders.edits"

              let table =
                  BindingResolver.tableOfGridSource BindingResolver.empty sourceKey source
                  |> Result.defaultWith failwith

              Expect.equal edit.Op (closureOp table "b" "qty" (Cell.Int 21)) "the same SetCell the closure path builds"
              Expect.equal edit.Key sourceKey "the record names the destination"
              Expect.equal edit.RowKeyField (Some "id") "the record carries the grid's rowKeyField"
              Expect.isTrue rowsChanged "the whole-rows write still happens"

              // The canonical bytes, pinned as a literal the TypeScript renderer's
              // twin test pins too (packages/renderer/test/gridEditRecord.test.ts),
              // so the two renderers write one record for one gesture.
              Expect.equal
                  (GridEdit.encode { edit with Key = "orders" })
                  """{"$type":"GridEdit","key":"orders","op":{"$type":"setCell","col":"qty","row":1,"value":{"$type":"Int","v":21}},"rowKeyField":"id"}"""
                  "the record's canonical bytes"
          }

          test "a non-finite entry writes neither the record nor the rows" {
              for entry in
                  [ CellValue.Numeric nan
                    CellValue.Numeric infinity
                    CellValue.Numeric -infinity ] do
                  let _, writes, rowsChanged, _ =
                      commitOnce "nonfinite" None (Some "orders.edits") 0 entry

                  Expect.isEmpty writes "no record"
                  Expect.isFalse rowsChanged "no rows"
          }

          test "a non-finite entry is refused on every path, declared record or not (Phase 2901)" {
              for opKey in [ None; Some "orders.edits" ] do
                  for entry in
                      [ CellValue.Numeric nan
                        CellValue.Numeric infinity
                        CellValue.Numeric -infinity
                        // what the text entry parses `1e400` to
                        CellValue.Numeric(
                            System.Double.Parse("1e400", System.Globalization.CultureInfo.InvariantCulture)
                        ) ] do
                      let _, writes, rowsChanged, _ = commitOnce "nonfinite-any" None opKey 0 entry

                      Expect.isEmpty writes $"no record (editOpKey {opKey}, {entry})"
                      Expect.isFalse rowsChanged $"no rows (editOpKey {opKey}, {entry})"
          }

          test "a pasted non-finite cell is dropped and the cell keeps its value (Phase 2901)" {
              let sourceKey = keyPrefix + "paste-nonfinite"
              StateStore.set sourceKey (box (Seq.ofList source) |> Unchecked.nonNull)

              try
                  let ctx =
                      { Render.RenderContext.create BindingResolver.empty ignore (Fuaran.UI.Fuaran.divider "gerec-host") with
                          Runtime = RecordingRuntime() }

                  let spec =
                      { gridSpec None None sourceKey with
                          Columns =
                              [ { Fuaran.UI.Defaults.columnErased with
                                    Label = "Id"
                                    Field = Some "id" }
                                { Fuaran.UI.Defaults.columnErased with
                                    Label = "Qty"
                                    Field = Some "qty"
                                    Kind = CellKindErased.Numeric } ] }

                  let dest =
                      GridModel.editDestination spec.Editable spec.EditStateKey spec.Source
                      |> Option.defaultWith (fun () -> failwith "no edit destination")

                  // Displayed c, a, b. NaN / Infinity / -Infinity / 1e400 are the
                  // entries a text cell parses to a non-finite double.
                  let taken =
                      Render.gridPasteCommit
                          ctx
                          spec
                          source
                          sortedDescending
                          0
                          dest
                          0
                          1
                          "NaN
Infinity
-Infinity"

                  Expect.isTrue taken "the block is taken"

                  let taken2 =
                      Render.gridPasteCommit
                          ctx
                          spec
                          source
                          sortedDescending
                          0
                          dest
                          1
                          1
                          "1e400
7"

                  Expect.isTrue taken2 "the second block is taken"

                  // 1e400 is dropped, the finite 7 lands (b, display row 2).
                  Expect.equal
                      (rowsBytes (Map.tryFind sourceKey (StateStore.snapshot ())))
                      (Some """[{"id":"a","qty":5},{"id":"b","qty":7},{"id":"c","qty":9}]""")
                      "the non-finite cells are dropped, the finite one lands, the source order stands"
              finally
                  StateStore.remove sourceKey
          }

          test "a mistyped entry is refused in the substrate's terms and writes neither" {
              let _, writes, rowsChanged, _ =
                  commitOnce "mistyped" None (Some "orders.edits") 0 (CellValue.Numeric 2.5)

              Expect.isEmpty writes "no record"
              Expect.isFalse rowsChanged "no rows"

              let table =
                  BindingResolver.tableOfGridSource BindingResolver.empty "unused" source
                  |> Result.defaultWith failwith

              match GridEdit.ofCellEdit "k" None table 0 "qty" (CellValue.Numeric 2.5) with
              | Error(GridEdit.Rejected(CellTypeMismatch("qty", _, _))) -> ()
              | other -> failtestf "expected the substrate's cellTypeMismatch, got %A" other
          }

          test "a grid without the member writes the rows exactly as before, and no record" {
              let _, writesWithout, changedWithout, rowsWithout =
                  commitOnce "plain" None None 2 (CellValue.Numeric 21.0)

              let _, _, _, rowsWith =
                  commitOnce "plain-declared" None (Some "orders.edits") 2 (CellValue.Numeric 21.0)

              Expect.isEmpty writesWithout "no record is written"
              Expect.isTrue changedWithout "the rows are written"

              let asList (v: obj option) =
                  v |> Option.map (fun o -> unbox<Row seq> o |> List.ofSeq)

              Expect.equal
                  (asList rowsWithout)
                  (asList rowsWith)
                  "the whole-rows value is the same with and without the record"
          }

          test "an edit under a sort changes that cell and leaves the stored row order unchanged (Phase 2900)" {
              for opKey in [ None; Some "orders.edits" ] do
                  let _, writes, _, after = commitOnce "order" None opKey 2 (CellValue.Numeric 21.0)

                  // The rows bytes, pinned as the literal the TypeScript renderer's
                  // twin test pins (packages/renderer/test/gridEditRecord.test.tsx):
                  // one sorted edit, one rows write, on both renderers.
                  Expect.equal
                      (rowsBytes after)
                      (Some ROWS_AFTER_SORTED_EDIT)
                      $"the stored rows keep their source order, with only b's qty changed (editOpKey {opKey})"

                  // And the record, where declared, addresses the same row (source
                  // index 1, "b") the rows write changed.
                  match opKey with
                  | Some key ->
                      match (recordOf writes key).Op with
                      | SetCell("qty", 1, _) -> ()
                      | other -> failtestf "the record addresses another row: %A" other
                  | None -> ()
          }

          test "a paste under a sort writes its cells and leaves the stored row order unchanged (Phase 2900)" {
              let sourceKey = keyPrefix + "paste"
              StateStore.set sourceKey (box (Seq.ofList source) |> Unchecked.nonNull)

              try
                  let ctx =
                      { Render.RenderContext.create BindingResolver.empty ignore (Fuaran.UI.Fuaran.divider "gerec-host") with
                          Runtime = RecordingRuntime() }

                  let spec =
                      { gridSpec None None sourceKey with
                          Columns =
                              [ { Fuaran.UI.Defaults.columnErased with
                                    Label = "Id"
                                    Field = Some "id" }
                                { Fuaran.UI.Defaults.columnErased with
                                    Label = "Qty"
                                    Field = Some "qty"
                                    Kind = CellKindErased.Numeric } ] }

                  let dest =
                      GridModel.editDestination spec.Editable spec.EditStateKey spec.Source
                      |> Option.defaultWith (fun () -> failwith "no edit destination")

                  // Displayed c, a, b: a two-row block at display row 1, column
                  // qty, writes a (source 0) and b (source 1).
                  let taken =
                      Render.gridPasteCommit ctx spec source sortedDescending 0 dest 1 1 "30\n40"

                  Expect.isTrue taken "the block is taken"

                  Expect.equal
                      (rowsBytes (Map.tryFind sourceKey (StateStore.snapshot ())))
                      (Some """[{"id":"a","qty":30},{"id":"b","qty":40},{"id":"c","qty":9}]""")
                      "the pasted cells change and the source order stands"
              finally
                  StateStore.remove sourceKey
          }

          test "the indexed sort is the sort, and with no sort the write is the source as before (Phase 2900)" {
              let columns: ColumnErased<obj> list =
                  [ { Fuaran.UI.Defaults.columnErased with
                        Label = "Qty"
                        Field = Some "qty" } ]

              for descriptor in
                  [ None
                    Some(0, SortDirection.Asc)
                    Some(0, SortDirection.Desc)
                    Some(5, SortDirection.Asc) ] do
                  let indexed = GridModel.sortIndexedByDescriptor columns descriptor source

                  Expect.equal
                      (indexed |> List.map snd)
                      (GridModel.sortRowsByDescriptor columns descriptor source)
                      $"one ordering ({descriptor})"

                  Expect.equal
                      (indexed |> List.map (fun (i, r) -> List.item i source = r))
                      (List.replicate source.Length true)
                      $"each index addresses its row in the source ({descriptor})"

              let unchanged = GridModel.editRowsInSourceOrder Map.empty source
              Expect.equal unchanged source "no edit writes the source as it is"

              let edited =
                  GridModel.editRowsInSourceOrder (Map.ofList [ 1, Map.add "qty" (box 21 |> Unchecked.nonNull) ]) source

              Expect.equal (edited |> List.map (fun r -> string (Map.find "id" r))) [ "a"; "b"; "c" ] "the source order"

              Expect.equal (string (Map.find "qty" edited[1])) "21" "only the addressed row changes"
          }

          test "a grid whose destination is not its own State source writes the rows and no record" {
              let _, writes, rowsChanged, _ =
                  commitOnce
                      "elsewhere"
                      (Some(keyPrefix + "elsewhere-dest"))
                      (Some "orders.edits")
                      0
                      (CellValue.Numeric 4.0)

              Expect.isEmpty writes "no record"
              Expect.isTrue rowsChanged "the rows go to the declared destination as before"
          }

          test "recordKey: only an own-State-source destination, and never the destination itself" {
              let src: Binding<Row seq> = Binding.State("orders", None)
              Expect.equal (GridEdit.recordKey (Some "e") None src) (Some "e") "floor destination"

              Expect.equal
                  (GridEdit.recordKey (Some "e") (Some "orders") src)
                  (Some "e")
                  "editStateKey naming the source"

              Expect.equal (GridEdit.recordKey (Some "e") (Some "other") src) None "another key"
              Expect.equal (GridEdit.recordKey (Some "orders") None src) None "the destination itself"
              Expect.equal (GridEdit.recordKey None None src) None "not declared"

              Expect.equal
                  (GridEdit.recordKey (Some "e") (Some "orders") (Binding.Filter("f", None): Binding<Row seq>))
                  None
                  "a non-State source"
          } ]
