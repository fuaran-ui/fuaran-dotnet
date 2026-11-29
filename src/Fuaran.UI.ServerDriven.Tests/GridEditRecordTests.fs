module Fuaran.UI.ServerDriven.Tests.GridEditRecordTests

// Phase 2750 — the server-driven tier's edit log takes a declared grid's edit
// RECORD without diffing. The record a renderer writes to `editOpKey` is the
// `GridEdit` payload (`GridEdit.ofCellEdit` + `encodeJson`, the one construction
// both renderers share); `LiveTransform.applyRecord` decodes it and applies the
// op through `applyEdit`, which records the step with the session's store, so
// the refresh reads the op's own delta.

open Expecto
open Fuaran.Core
open Fuaran.Compute
open Fuaran.UI.HostPrelude
open Fuaran.UI.Renderer
open Fuaran.UI.ServerDriven

let private actor = Actor.Human "grid-edit-record-tests"

let private column (name: string) (ty: ColumnType) (cells: Cell list) : Column =
    match Column.ofCells name ty cells with
    | Ok c -> c
    | Error e -> failwithf "fixture column %s: %A" name e

let private table: Table =
    { Schema = [ Field.create "id" StringType; Field.create "qty" IntType ]
      Columns =
        [ column "id" StringType [ Str "a"; Str "b"; Str "c" ]
          column "qty" IntType [ Int 5; Int 3; Int 9 ] ] }

[<Tests>]
let tests =
    testList
        "the server-driven edit log takes a declared grid's edit record (Phase 2750)"
        [ test "a record applies as its op, is recorded with the store, and equals the closure path's edit" {
              let record =
                  GridEdit.ofCellEdit "orders" (Some "id") table 1 "qty" (CellValue.Numeric 21.0)
                  |> Result.defaultWith (fun r -> failwith (GridEdit.refusalString r))

              let store = LiveTransformStore(8, "id")
              let log0 = GridEditLog.create actor 10 table

              match LiveTransform.applyRecord store (GridEdit.encodeJson record) log0 with
              | Error m -> failtestf "the record was refused: %s" m
              | Ok(log1, step) ->
                  Expect.equal step.Op (SetCell("qty", 1, Int 21)) "the op the closure path builds"
                  Expect.equal store.RecordedEdits 1 "the step is recorded with the store, so nothing is diffed"

                  let byOp =
                      LiveTransform.applyEdit (LiveTransformStore(8, "id")) record (GridEditLog.create actor 10 table)
                      |> Result.map (fun (log, _) -> GridEditLog.table log)

                  Expect.equal (Ok(GridEditLog.table log1)) byOp "the same table as applying the decoded edit"
          }

          test "a record that does not decode, or whose op the log refuses, leaves the log untouched" {
              let store = LiveTransformStore(8, "id")
              let log0 = GridEditLog.create actor 10 table

              let notAnEdit = JObj [ "$type", JStr "GridEdit"; "key", JStr "orders" ]
              Expect.isError (LiveTransform.applyRecord store notAnEdit log0) "a payload with no op"

              let outOfRange =
                  GridEdit.encodeJson
                      { Key = "orders"
                        RowKeyField = Some "id"
                        Op = SetCell("qty", 7, Int 1) }

              Expect.isError (LiveTransform.applyRecord store outOfRange log0) "rowOutOfRange"
              Expect.equal store.RecordedEdits 0 "nothing recorded"
          } ]
