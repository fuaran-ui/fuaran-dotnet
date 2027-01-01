namespace Fuaran.UI.Renderer

open Fuaran.Core
open Fuaran.Compute
open Fuaran.UI.Types
open Fuaran.UI.HostPrelude

// ============================================================================
//  GridEdit — one grid edit as the columnar op it is (Phase 1891), and the
//  edit RECORD a declared grid writes (Phase 2750).
//
//  The payload and its codec moved here from the server-driven tier, because
//  the two writers of a record are the renderers and the reader is that tier's
//  edit log: one codec every one of them reaches, never a copy per tier.
//
//  ── THE RECORD (Phase 2750, `DataGrid.editOpKey`) ─────────────────────────
//  A grid that declares `editOpKey` writes, for each committed cell edit, the
//  `GridEdit` payload to that key, beside the whole-rows write to its edit
//  destination, which does not change. Three rules, each from the charter
//  walk (docs/VOCABULARY.md, Grid-behaviour cluster):
//
//    * the op addresses the table the destination HOLDS, so the record is
//      written only where the destination is the grid's own `State` source
//      (`recordKey` below says where), and the row is the edited row's index
//      in that value — never its sorted, paged or windowed display index;
//    * one gesture gets one verdict: the op is applied to that table with the
//      substrate's own `ColumnOps.apply` FIRST, and a refusal — a non-finite
//      entry, a cell the column's type does not admit — makes neither write;
//    * the cell is typed by the column it lands in, so a renderer's entry and
//      a host's closure that names the same cell produce the same op.
// ============================================================================

/// The wire payload of one grid edit (Phase 1891): the State key it commits to
/// (the grid's edit destination), the grid's `rowKeyField` when it declares one,
/// and the edit as a columnar op. An undo is not a separate payload: it is the
/// edit whose op is the inverse.
type GridEdit =
    { Key: string
      RowKeyField: string option
      Op: ColumnOp }

/// The canonical codec for [[GridEdit]] (WIRE_FORMAT, "Edits as column ops").
[<RequireQualifiedAccess>]
module GridEdit =

    /// The payload as a `JVal`: `{"$type":"GridEdit","key","op","rowKeyField"?}`,
    /// the op in the columnar op codec's own form.
    let encodeJson (edit: GridEdit) : JVal =
        Canonical.typed
            "GridEdit"
            [ yield "key", JStr edit.Key
              yield "op", ColumnOps.encodeJson edit.Op
              match edit.RowKeyField with
              | Some field -> yield "rowKeyField", JStr field
              | None -> () ]

    /// The canonical wire string — sorted keys and the cross-host number layout,
    /// so two hosts encode one edit to the same bytes.
    let encode (edit: GridEdit) : string =
        Canonical.write Rendering.CrossHost (encodeJson edit)

    let private members = set [ "$type"; "key"; "op"; "rowKeyField" ]

    /// Decode a payload. Strict: a member outside the four is refused rather than
    /// ignored, because an edit that carried something this host would drop is an
    /// edit this host would apply differently from the one that was sent. An empty
    /// `key` or `rowKeyField` is refused — the empty string names no State key and
    /// no column; absence is how "no identity declared" is spelled.
    let decodeJson (el: JVal) : Result<GridEdit, string> =
        match el with
        | JObj fields ->
            let find name =
                fields |> List.tryFind (fun (k, _) -> k = name) |> Option.map snd

            match fields |> List.tryFind (fun (k, _) -> not (members.Contains k)) with
            | Some(k, _) -> Error("GridEdit: unknown member '" + k + "'")
            | None ->
                match find "$type", find "key", find "op", find "rowKeyField" with
                | Some(JStr "GridEdit"), Some(JStr key), Some op, field when key <> "" ->
                    let field =
                        match field with
                        | None -> Ok None
                        | Some(JStr f) when f <> "" -> Ok(Some f)
                        | Some _ -> Error "GridEdit: rowKeyField must be a non-empty string"

                    field
                    |> Result.bind (fun field ->
                        ColumnOps.decodeJson op
                        |> Result.mapError (fun m -> "GridEdit: op: " + m)
                        |> Result.map (fun op ->
                            { Key = key
                              RowKeyField = field
                              Op = op }))
                | Some(JStr "GridEdit"), Some(JStr _), Some _, _ -> Error "GridEdit: key must be a non-empty string"
                | Some(JStr "GridEdit"), _, None, _ -> Error "GridEdit: missing op"
                | Some(JStr "GridEdit"), _, _, _ -> Error "GridEdit: key must be a non-empty string"
                | _ -> Error "GridEdit: $type must be \"GridEdit\""
        | _ -> Error "GridEdit: expected an object"

    /// What an edit's text is read under (Phase 3298): the nesting limit of
    /// WIRE_FORMAT §21.1, and in all else the strict read of `Json.parse`, whose
    /// own cap of 512 levels is past what the op's recursive decode has stack for.
    let private readOptions: ReadOptions =
        { ReadOptions.strict with
            Limits = JsonLimits.depthOnly Fuaran.UI.WireLimits.MaxJsonDepth }

    /// Decode a payload from its wire string. Text nested past
    /// `WireLimits.MaxJsonDepth` is refused as `LIMIT_EXCEEDED` before any of it is
    /// decoded: past that depth the decode could overflow the stack, which nothing
    /// can catch.
    let decode (text: string) : Result<GridEdit, string> =
        match Json.read readOptions text with
        | Ok el -> decodeJson el
        | Error(JsonRefusal.LimitExceeded breach) ->
            Error(
                "GridEdit: LIMIT_EXCEEDED: JSON nesting deeper than the wire limit MaxJsonDepth = "
                + string breach.Declared
            )
        | Error malformed -> Error("GridEdit: not json: " + (DecodeError.ofJsonRefusal malformed).Message)

    /// Why a declared cell edit was refused before either write (Phase 2750).
    type Refusal =
        /// A numeric entry that is NaN or infinite. The wire has no non-finite
        /// float (`ColumnType.FloatType`), so no op could carry it.
        | NonFinite of column: string
        /// The substrate's own verdict on the op over the table the
        /// destination holds: `cellTypeMismatch`, `rowOutOfRange`, ….
        | Rejected of ColumnRejection

    /// The refusal as a stable human string, in the substrate's terms.
    let refusalString (r: Refusal) : string =
        match r with
        | NonFinite column -> "column '" + column + "': a non-finite number cannot be committed"
        | Rejected rejection -> ColumnOps.rejectionString rejection

    /// Where a grid's edit record is written: its `editOpKey`, when it declares
    /// one AND its edit destination is its own direct `State` source (no
    /// `editStateKey`, or one naming that same key). Anywhere else the op would
    /// address a table the grid does not read, so no record is truthful and none
    /// is written (pre-emit validation warns).
    let recordKey (editOpKey: string option) (editStateKey: string option) (source: Binding<'T>) : string option =
        match editOpKey, source with
        | Some opKey, Binding.State(sourceKey, _) when editStateKey.IsNone || editStateKey = Some sourceKey ->
            if opKey = sourceKey then None else Some opKey
        | _ -> None

    /// Phase 2901 — whether a numeric entry may be committed at all: a NaN or an
    /// infinite number never is. The ONE rule, whatever the grid declares: the
    /// wire has no non-finite float, and a NaN cell would silently flatten every
    /// chart reading the key, so the cell commit, the structured paste and the
    /// AG Grid cell edit all ask this before any write, and `cellOfEntry` asks
    /// it before any op exists. Every other entry is committable.
    let isCommittable (entry: CellValue) : bool =
        match entry with
        | CellValue.Numeric f -> not (System.Double.IsNaN f || System.Double.IsInfinity f)
        | _ -> true

    /// The cell an entry commits, typed by the column it lands in: an integral
    /// number in an `int` column is an `Int`, any other number a `Float`, text a
    /// `Str`. A non-finite number is refused here, before any op exists.
    ///
    /// An `int64` column takes an integral number only while a double holds it
    /// exactly (|f| <= 2^53), and otherwise takes its exact digits: text or a
    /// decimal that is a canonical 64-bit integer. Anything else keeps the cell it
    /// had, which the substrate refuses as a type mismatch rather than rounding.
    let cellOfEntry (column: string) (columnType: ColumnType option) (entry: CellValue) : Result<Cell, Refusal> =
        match entry with
        | CellValue.Numeric _ when not (isCommittable entry) -> Error(NonFinite column)
        | CellValue.Numeric f ->
            match columnType with
            | Some IntType when f = System.Math.Floor f && abs f <= 2147483647.0 -> Ok(Cell.Int(int f))
            | Some Int64Type when f = System.Math.Floor f && abs f <= 9007199254740992.0 -> Ok(Cell.Int64(int64 f))
            | Some Int64Type -> Ok(Cell.Float f)
            | _ -> Ok(Cell.Float f)
        | CellValue.Text s
        | CellValue.Decimal s when columnType = Some Int64Type ->
            match Int64Text.tryParse s with
            | Some v -> Ok(Cell.Int64 v)
            | None -> Ok(Cell.Str s)
        | CellValue.Text s -> Ok(Cell.Str s)
        | other -> Ok(Cell.Str(Formatting.formatCellValue CellFormat.None other))

    let private validateSetCell
        (column: string)
        (row: int)
        (cell: Cell)
        (table: Table)
        : Result<unit, ColumnRejection> =
        match table.Columns |> List.tryFind (fun c -> c.Name = column) with
        | None -> Error(NoSuchColumn(column, Table.columnNames table))
        | Some col ->
            let rc = Table.rowCount table

            if row < 0 || row >= rc then
                Error(RowOutOfRange(row, rc))
            else
                match cell with
                | Cell.Null -> Ok()
                | _ ->
                    match Cell.typeOf cell with
                    | Some ty when ColumnType.widens ty col.Type -> Ok()
                    | got ->
                        let gotTag =
                            match got with
                            | Some ty -> ColumnType.tag ty
                            | None -> "null"

                        Error(CellTypeMismatch(column, ColumnType.tag col.Type, gotTag))

    /// The record for one committed cell edit: `SetCell(column, row, cell)` over
    /// `table` (the value the destination holds), validated by the same columnar
    /// `SetCell` rules `ColumnOps.apply` enforces so a refusal writes nothing
    /// (without pulling `ColumnOps.apply`'s `ApplyTransform` / `DataFrame.evalPipeline`
    /// branch into Fable client entry chunks, Phase 3359). `row` is the index in `table`.
    let ofCellEdit
        (key: string)
        (rowKeyField: string option)
        (table: Table)
        (row: int)
        (column: string)
        (entry: CellValue)
        : Result<GridEdit, Refusal> =
        let columnType =
            table.Columns
            |> List.tryFind (fun c -> c.Name = column)
            |> Option.map (fun c -> c.Type)

        cellOfEntry column columnType entry
        |> Result.bind (fun cell ->
            let op = SetCell(column, row, cell)

            validateSetCell column row cell table
            |> Result.mapError Rejected
            |> Result.map (fun () ->
                { Key = key
                  RowKeyField = rowKeyField
                  Op = op }))
