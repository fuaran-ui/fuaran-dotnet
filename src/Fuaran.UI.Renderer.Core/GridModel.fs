module Fuaran.UI.Renderer.GridModel

// ============================================================================
//  Fuaran — the data-bound grid's MODEL (Phase 2070): sort order, pages, the
//  row window and the viewport that writes it, the toned-pill lowering, the
//  whole-rows write destinations, and the row move.
//
//  None of this is binding resolution, which is why it no longer lives in
//  `BindingResolver`: every function here is a total function of values a
//  caller already holds — a descriptor `JVal`, a row list, a spec — and reads
//  no store. The store READS (`readSortDescriptor`, `readPageDescriptor`,
//  `readWindowDescriptor`, `resolveRowTotal`, `gridPage`, `gridWindow`) stay in
//  `BindingResolver`, where reading a `State` key is the job, and validate what
//  they read through the decoders here.
//
//  One implementation serves the client renderer, the SSR renderer and the
//  grid adapter, so two surfaces cannot disagree about which rows are on page 3
//  or where a moved row lands. Compiled ahead of `BindingResolver`, which reads
//  the State keys that feed it.
// ============================================================================

open Fuaran.UI.Types
open Fuaran.Core

// ─── Data-bound grid sort (Phase 818 — `sortStateKey`) ───────────────────────
//
// A data-bound grid whose spec names a `sortStateKey` sorts its RESOLVED rows
// by the state-carried descriptor `{"column": <header index>, "direction":
// "asc" | "desc"}` before rendering — runtime-side sort, the author wires no
// Transform. One implementation serves the client renderer and any SSR host
// that seeds the key, so two surfaces cannot disagree about ordering rules
// (the `tonedPillOf` single-definition rationale). The rules mirror the
// Phase-801 reference table enhancement where they overlap: empty cells sort
// LAST in both directions (unmeasured is not zero), ties keep their authored
// relative order (`List.sortWith` is stable).

// `SortDirection` is spelled `Fuaran.UI.Types.SortDirection` throughout this section: this file opens
// `Fuaran.Core` AFTER `Fuaran.UI.Types`, and from Core 0.36.0 `Fuaran.Core.Query` declares a
// `SortDirection` of its own (Phase 398), which a Fable program compiling this source beside that
// package would otherwise resolve here.

/// Validate a sort descriptor value: `{"column": <header index>, "direction":
/// "asc" | "desc"}`. Every part is validated rather than trusted — a malformed
/// descriptor reads as "no sort" so the authored order stands (never an
/// arbitrary one).
let sortDescriptorOfJVal (jv: JVal) : (int * Fuaran.UI.Types.SortDirection) option =
    match jv with
    | JObj fields ->
        let col =
            fields
            |> List.tryPick (function
                | ("column", JInt i) -> Some i
                | ("column", JFloat f) when floor f = f -> Some(int f)
                | _ -> None)

        let dir =
            fields
            |> List.tryPick (function
                | ("direction", JStr "asc") -> Some Fuaran.UI.Types.SortDirection.Asc
                | ("direction", JStr "desc") -> Some Fuaran.UI.Types.SortDirection.Desc
                | _ -> None)

        (match col, dir with
         | Some c, Some d when c >= 0 -> Some(c, d)
         | _ -> None)
    | _ -> None

// A decimal ranks beside the floats, after them: a column is one type in practice, and
// ordering the two populations against each other would need a float, which is the one
// thing a decimal's order must never go through.
let private cellSortRank (v: CellValue) : int =
    match v with
    | CellValue.Numeric _ -> 0
    | CellValue.Decimal _ -> 1
    | CellValue.Bool _ -> 2
    | CellValue.Date _ -> 3
    | CellValue.Text _ -> 4
    | CellValue.Empty -> 5

let private compareCells (a: CellValue) (b: CellValue) : int =
    match a, b with
    | CellValue.Numeric x, CellValue.Numeric y -> compare x y
    // Phase 2006: exact numeric order over the canonical text — never lexical ("10" after
    // "9"), never via a float. A text outside the decimal grammar cannot reach here from the
    // typed path; should a host build one by hand, it orders ordinally rather than throwing.
    | CellValue.Decimal x, CellValue.Decimal y ->
        Fuaran.Core.DecimalText.compare x y
        |> Option.defaultWith (fun () -> System.String.CompareOrdinal(x, y))
    | CellValue.Bool x, CellValue.Bool y -> compare x y
    | CellValue.Date x, CellValue.Date y -> compare x y
    // Two texts never reach here: `sortByDescriptorOn` ranks a column's texts together.
    | _ -> compare (cellSortRank a) (cellSortRank b)

// D32.1 Unicode 16.0.0 simple lowercase mapping runs (Phase 3359 — keeps GridModel free
// of static `Fuaran.Compute.DataFrame.evalPipeline` calls so Fable client entry chunks
// carry zero evaluator bytes while preserving Law 26 cross-host text ordering parity).
// Each tuple is `(first, last, step, delta)`: every code point in `first..step..last`
// maps to `cp + delta`; code points outside every run map to themselves.
let private lowerRuns: (int * int * int * int)[] =
    [| 0x41, 0x5A, 1, 32
       0xC0, 0xD6, 1, 32
       0xD8, 0xDE, 1, 32
       0x100, 0x12E, 2, 1
       0x130, 0x130, 1, -199
       0x132, 0x136, 2, 1
       0x139, 0x147, 2, 1
       0x14A, 0x176, 2, 1
       0x178, 0x178, 1, -121
       0x179, 0x17D, 2, 1
       0x181, 0x181, 1, 210
       0x182, 0x184, 2, 1
       0x186, 0x186, 1, 206
       0x187, 0x187, 1, 1
       0x189, 0x18A, 1, 205
       0x18B, 0x18B, 1, 1
       0x18E, 0x18E, 1, 79
       0x18F, 0x18F, 1, 202
       0x190, 0x190, 1, 203
       0x191, 0x191, 1, 1
       0x193, 0x193, 1, 205
       0x194, 0x194, 1, 207
       0x196, 0x196, 1, 211
       0x197, 0x197, 1, 209
       0x198, 0x198, 1, 1
       0x19C, 0x19C, 1, 211
       0x19D, 0x19D, 1, 213
       0x19F, 0x19F, 1, 214
       0x1A0, 0x1A4, 2, 1
       0x1A6, 0x1A6, 1, 218
       0x1A7, 0x1A7, 1, 1
       0x1A9, 0x1A9, 1, 218
       0x1AC, 0x1AC, 1, 1
       0x1AE, 0x1AE, 1, 218
       0x1AF, 0x1AF, 1, 1
       0x1B1, 0x1B2, 1, 217
       0x1B3, 0x1B5, 2, 1
       0x1B7, 0x1B7, 1, 219
       0x1B8, 0x1B8, 1, 1
       0x1BC, 0x1BC, 1, 1
       0x1C4, 0x1C4, 1, 2
       0x1C5, 0x1C5, 1, 1
       0x1C7, 0x1C7, 1, 2
       0x1C8, 0x1C8, 1, 1
       0x1CA, 0x1CA, 1, 2
       0x1CB, 0x1DB, 2, 1
       0x1DE, 0x1EE, 2, 1
       0x1F1, 0x1F1, 1, 2
       0x1F2, 0x1F4, 2, 1
       0x1F6, 0x1F6, 1, -97
       0x1F7, 0x1F7, 1, -56
       0x1F8, 0x21E, 2, 1
       0x220, 0x220, 1, -130
       0x222, 0x232, 2, 1
       0x23A, 0x23A, 1, 10795
       0x23B, 0x23B, 1, 1
       0x23D, 0x23D, 1, -163
       0x23E, 0x23E, 1, 10792
       0x241, 0x241, 1, 1
       0x243, 0x243, 1, -195
       0x244, 0x244, 1, 69
       0x245, 0x245, 1, 71
       0x246, 0x24E, 2, 1
       0x370, 0x372, 2, 1
       0x376, 0x376, 1, 1
       0x37F, 0x37F, 1, 116
       0x386, 0x386, 1, 38
       0x388, 0x38A, 1, 37
       0x38C, 0x38C, 1, 64
       0x38E, 0x38F, 1, 63
       0x391, 0x3A1, 1, 32
       0x3A3, 0x3AB, 1, 32
       0x3CF, 0x3CF, 1, 8
       0x3D8, 0x3EE, 2, 1
       0x3F4, 0x3F4, 1, -60
       0x3F7, 0x3F7, 1, 1
       0x3F9, 0x3F9, 1, -7
       0x3FA, 0x3FA, 1, 1
       0x3FD, 0x3FF, 1, -130
       0x400, 0x40F, 1, 80
       0x410, 0x42F, 1, 32
       0x460, 0x480, 2, 1
       0x48A, 0x4BE, 2, 1
       0x4C0, 0x4C0, 1, 15
       0x4C1, 0x4CD, 2, 1
       0x4D0, 0x52E, 2, 1
       0x531, 0x556, 1, 48
       0x10A0, 0x10C5, 1, 7264
       0x10C7, 0x10C7, 1, 7264
       0x10CD, 0x10CD, 1, 7264
       0x13A0, 0x13EF, 1, 38864
       0x13F0, 0x13F5, 1, 8
       0x1C89, 0x1C89, 1, 1
       0x1C90, 0x1CBA, 1, -3008
       0x1CBD, 0x1CBF, 1, -3008
       0x1E00, 0x1E94, 2, 1
       0x1E9E, 0x1E9E, 1, -7615
       0x1EA0, 0x1EFE, 2, 1
       0x1F08, 0x1F0F, 1, -8
       0x1F18, 0x1F1D, 1, -8
       0x1F28, 0x1F2F, 1, -8
       0x1F38, 0x1F3F, 1, -8
       0x1F48, 0x1F4D, 1, -8
       0x1F59, 0x1F5F, 2, -8
       0x1F68, 0x1F6F, 1, -8
       0x1F88, 0x1F8F, 1, -8
       0x1F98, 0x1F9F, 1, -8
       0x1FA8, 0x1FAF, 1, -8
       0x1FB8, 0x1FB9, 1, -8
       0x1FBA, 0x1FBB, 1, -74
       0x1FBC, 0x1FBC, 1, -9
       0x1FC8, 0x1FCB, 1, -86
       0x1FCC, 0x1FCC, 1, -9
       0x1FD8, 0x1FD9, 1, -8
       0x1FDA, 0x1FDB, 1, -100
       0x1FE8, 0x1FE9, 1, -8
       0x1FEA, 0x1FEB, 1, -112
       0x1FEC, 0x1FEC, 1, -7
       0x1FF8, 0x1FF9, 1, -128
       0x1FFA, 0x1FFB, 1, -126
       0x1FFC, 0x1FFC, 1, -9
       0x2126, 0x2126, 1, -7517
       0x212A, 0x212A, 1, -8383
       0x212B, 0x212B, 1, -8262
       0x2132, 0x2132, 1, 28
       0x2160, 0x216F, 1, 16
       0x2183, 0x2183, 1, 1
       0x24B6, 0x24CF, 1, 26
       0x2C00, 0x2C2F, 1, 48
       0x2C60, 0x2C60, 1, 1
       0x2C62, 0x2C62, 1, -10743
       0x2C63, 0x2C63, 1, -3814
       0x2C64, 0x2C64, 1, -10727
       0x2C67, 0x2C6B, 2, 1
       0x2C6D, 0x2C6D, 1, -10780
       0x2C6E, 0x2C6E, 1, -10749
       0x2C6F, 0x2C6F, 1, -10783
       0x2C70, 0x2C70, 1, -10782
       0x2C72, 0x2C72, 1, 1
       0x2C75, 0x2C75, 1, 1
       0x2C7E, 0x2C7F, 1, -10815
       0x2C80, 0x2CE2, 2, 1
       0x2CEB, 0x2CED, 2, 1
       0x2CF2, 0x2CF2, 1, 1
       0xA640, 0xA66C, 2, 1
       0xA680, 0xA69A, 2, 1
       0xA722, 0xA72E, 2, 1
       0xA732, 0xA76E, 2, 1
       0xA779, 0xA77B, 2, 1
       0xA77D, 0xA77D, 1, -35332
       0xA77E, 0xA786, 2, 1
       0xA78B, 0xA78B, 1, 1
       0xA78D, 0xA78D, 1, -42280
       0xA790, 0xA792, 2, 1
       0xA796, 0xA7A8, 2, 1
       0xA7AA, 0xA7AA, 1, -42308
       0xA7AB, 0xA7AB, 1, -42319
       0xA7AC, 0xA7AC, 1, -42315
       0xA7AD, 0xA7AD, 1, -42305
       0xA7AE, 0xA7AE, 1, -42308
       0xA7B0, 0xA7B0, 1, -42258
       0xA7B1, 0xA7B1, 1, -42282
       0xA7B2, 0xA7B2, 1, -42261
       0xA7B3, 0xA7B3, 1, 928
       0xA7B4, 0xA7C2, 2, 1
       0xA7C4, 0xA7C4, 1, -48
       0xA7C5, 0xA7C5, 1, -42307
       0xA7C6, 0xA7C6, 1, -35384
       0xA7C7, 0xA7C9, 2, 1
       0xA7CB, 0xA7CB, 1, -42343
       0xA7CC, 0xA7CC, 1, 1
       0xA7D0, 0xA7D0, 1, 1
       0xA7D6, 0xA7DA, 2, 1
       0xA7DC, 0xA7DC, 1, -42561
       0xA7F5, 0xA7F5, 1, 1
       0xFF21, 0xFF3A, 1, 32
       0x10400, 0x10427, 1, 40
       0x104B0, 0x104D3, 1, 40
       0x10570, 0x1057A, 1, 39
       0x1057C, 0x1058A, 1, 39
       0x1058C, 0x10592, 1, 39
       0x10594, 0x10595, 1, 39
       0x10C80, 0x10CB2, 1, 64
       0x10D50, 0x10D65, 1, 32
       0x118A0, 0x118BF, 1, 32
       0x16E40, 0x16E5F, 1, 32
       0x1E900, 0x1E921, 1, 34 |]

let private lowerPages =
    lazy
        (let unmoved: int[] = Array.zeroCreate 0x100
         let pages: int[][] = Array.create 0x1100 unmoved

         for first, last, step, delta in lowerRuns do
             for cp in first..step..last do
                 let page = cp >>> 8

                 if System.Object.ReferenceEquals(pages[page], unmoved) then
                     pages[page] <- Array.zeroCreate 0x100

                 pages[page][cp &&& 0xFF] <- delta

         pages)

/// Lower-case `s` with the pinned D32.1 Unicode 16.0.0 table (one code point to one
/// code point, surrogate pairs decoded together, UTF-16 length preserved), matching
/// `Fuaran.Compute.DataFrame`'s `Lower` verb without importing the evaluator closure.
let private lowerUnicode16 (s: string) : string =
    let pages = lowerPages.Value
    let basic = pages[0]
    let units: char[] = Array.zeroCreate s.Length
    let mutable moved = false
    let mutable at = 0

    while at < s.Length do
        let code = int s[at]

        if code < 0x100 then
            let delta = basic[code]

            if delta <> 0 then
                moved <- true

            units[at] <- char (code + delta)
            at <- at + 1
        else
            let low =
                if code >= 0xD800 && code <= 0xDBFF && at + 1 < s.Length then
                    int s[at + 1]
                else
                    0

            if low >= 0xDC00 && low <= 0xDFFF then
                let cp = 0x10000 + ((code - 0xD800) <<< 10) + (low - 0xDC00)
                let delta = pages[cp >>> 8][cp &&& 0xFF]

                if delta <> 0 then
                    moved <- true

                let answer = cp + delta - 0x10000
                units[at] <- char (0xD800 + (answer >>> 10))
                units[at + 1] <- char (0xDC00 + (answer &&& 0x3FF))
                at <- at + 2
            else
                let delta = pages[code >>> 8][code &&& 0xFF]

                if delta <> 0 then
                    moved <- true

                units[at] <- char (code + delta)
                at <- at + 1

    if moved then System.String units else s

// The one sort, generic over what carries the row, so the plain view and the
// indexed view (Phase 2900) are the same ordering rather than two that agree.
let private sortByDescriptorOn
    (rowOf: 'a -> Row)
    (columns: ColumnErased<'Msg> list)
    (descriptor: (int * Fuaran.UI.Types.SortDirection) option)
    (items: 'a list)
    : 'a list =
    match descriptor with
    | None -> items
    | Some(colIndex, direction) ->
        // Phase 1909 — `GridColumn.dataField`: an action column (Button /
        // ButtonGroup) sorts nothing even where a pre-existing tree still
        // declares a field on it, so a descriptor naming one is ignored.
        match List.tryItem colIndex columns |> Option.bind Fuaran.UI.GridColumn.dataField with
        | None -> items
        | Some field ->
            let keys =
                items
                |> List.map (fun x ->
                    let cell = Fuaran.UI.HostPrelude.RowProjection.value (rowOf x) field

                    match cell with
                    | CellValue.Text t -> cell, lowerUnicode16 t
                    | _ -> cell, "")

            List.zip keys items
            |> List.sortWith (fun ((ka, la), _) ((kb, lb), _) ->
                match ka, kb with
                | CellValue.Empty, CellValue.Empty -> 0
                | CellValue.Empty, _ -> 1
                | _, CellValue.Empty -> -1
                | _ ->
                    let c =
                        match ka, kb with
                        | CellValue.Text _, CellValue.Text _ -> System.String.CompareOrdinal(la, lb)
                        | _ -> compareCells ka kb

                    (match direction with
                     | Fuaran.UI.Types.SortDirection.Asc -> c
                     | Fuaran.UI.Types.SortDirection.Desc -> -c))
            |> List.map snd

/// Sort resolved grid rows by a sort descriptor over the column set. Sorting
/// keys off the addressed column's declared `field` (the row property it
/// displays); a column index outside the set or a field-less closure column
/// leaves the authored order standing — a declaration that cannot be honoured
/// is ignored, not guessed at. Empty cells sort last in BOTH directions; the
/// sort is stable.
let sortRowsByDescriptor
    (columns: ColumnErased<'Msg> list)
    (descriptor: (int * Fuaran.UI.Types.SortDirection) option)
    (rows: Row list)
    : Row list =
    sortByDescriptorOn id columns descriptor rows

/// Phase 2900 — the sort as a VIEW: the rows in the order the descriptor
/// displays them, each beside its index in `rows`, the order the source holds
/// them in. It is the same sort `sortRowsByDescriptor` performs, so the display
/// order and the index that addresses a displayed row in the source cannot
/// disagree.
let sortIndexedByDescriptor
    (columns: ColumnErased<'Msg> list)
    (descriptor: (int * Fuaran.UI.Types.SortDirection) option)
    (rows: Row list)
    : (int * Row) list =
    rows |> List.mapi (fun i r -> i, r) |> sortByDescriptorOn snd columns descriptor

/// Phase 2900 — a cell edit's whole-rows write, in SOURCE order. `edits` maps a
/// source index to the update of that row; every other row, and the order the
/// source holds them in, is written back as it was. A sort is a view: an edit
/// made under one changes the cells it names and nothing else, so the rows
/// written and a `GridEdit` record addressing the same source index describe
/// the same row. With no sort the source order IS the display order, so a grid
/// without one writes exactly what it wrote before.
let editRowsInSourceOrder (edits: Map<int, Row -> Row>) (sourceRows: Row list) : Row list =
    sourceRows
    |> List.mapi (fun i row ->
        match Map.tryFind i edits with
        | Some update -> update row
        | None -> row)

// ─── Data-bound grid pagination (Phase 862 — `pageStateKey` / `pageSize`) ────
//
// The second instance of the Phase-860 grid-behaviour rule, and it mirrors the
// sort machinery above deliberately: the grid names a State key, the runtime
// reads a validated descriptor from it, and the affordance that writes the key
// is renderer-owned. One implementation serves the client renderer and any SSR
// host, so two surfaces cannot disagree about which rows are on page 3.
//
// Who slices is decided by the SOURCE shape, never by a second declaration. A
// `Binding.Query` whose `dependsOn` names the page key re-runs host-side on a
// page change and already returns the page, so the grid must NOT slice again;
// any other source resolves to the whole set and the grid slices it.

/// Validate a page descriptor value: `{"page": N}`, 1-based. `None` for a
/// malformed value, which the store read turns into page 1 — the honest default
/// (never an arbitrary offset).
let pageOfJVal (jv: JVal) : int option =
    match jv with
    | JObj fields ->
        fields
        |> List.tryPick (function
            | ("page", JInt i) when i >= 1 -> Some i
            | ("page", JFloat f) when floor f = f && f >= 1.0 -> Some(int f)
            | _ -> None)
    | _ -> None

/// Does this source page HOST-side for the given page key? True when the source
/// is a `Query` declaring a `dependsOn` on that key — the query re-runs on a
/// page change and hands back the page itself, so a client-side slice on top
/// would page the page (FUARAN096 warns pre-emit).
let sourceHostPagesOn (source: Binding<'T>) (pageKey: string) : bool =
    match source with
    | Binding.Query(_, _, Some deps) -> deps |> List.contains pageKey
    | _ -> false

/// How many pages a row count divides into at this page size. Always at least
/// one, so an empty grid still reads as "page 1 of 1" rather than "of 0".
let pageCountOf (pageSize: int) (rowCount: int) : int =
    if pageSize <= 0 then
        1
    else
        max 1 ((rowCount + pageSize - 1) / pageSize)

/// The page actually shown, given where the user left the position and how many
/// rows there now are. A page past the end clamps to the LAST page rather than
/// rendering empty: the row count can shrink under a filter while the position
/// stays put, and showing nothing there reads as data loss rather than as the
/// end of the list. Single-sourced because the slice and the row-index offset
/// the write-back path uses must agree — an off-by-one page between them would
/// commit an edit to the wrong row.
let clampPage (pageSize: int) (page: int) (rowCount: int) : int =
    min (max 1 page) (pageCountOf pageSize rowCount)

/// The rows on `page` (1-based) at `pageSize`, after clamping.
let sliceRowsToPage (pageSize: int) (page: int) (rows: Row list) : Row list =
    if pageSize <= 0 then
        rows
    else
        let count = List.length rows
        let clamped = clampPage pageSize page count

        rows
        |> List.skip (min count ((clamped - 1) * pageSize))
        |> List.truncate pageSize

// ─── The row window (Phase 1892 — `windowStateKey` / `rowTotal`) ─────────────
//
// The fourth instance of the Phase-860 grid-behaviour rule, built on the page
// machinery above and deliberately shaped like it: the grid names a State key,
// the runtime reads a VALIDATED descriptor from it, the renderer writes it as
// the viewport moves, and one implementation serves every render leg so a
// server rendering and a client rendering cannot disagree about which rows are
// in the window.
//
// Who slices extends the page rule by one key. A `Query` whose `dependsOn`
// names the window key returns the window itself — the grid slices nothing, and
// the total is the one the document DECLARES through `rowTotal`, since the host
// alone knows how many rows its query matched. Otherwise the grid holds the rows
// it presents (the whole set, or the page a host-paged query returned) and
// windows them, and its total is their count.

/// A usable window descriptor: the 0-based offset of the first row and how many
/// rows the window holds.
type RowWindow = { Offset: int; Count: int }

/// What a grid presents once the window is applied: the rows, the index of the
/// first of them in the range the window moves over, that range's size where it
/// is known, and whether a window is in effect at all (which is what decides
/// whether the grid annotates its rows as a slice).
type PresentedWindow<'row> =
    { Rows: 'row list
      Offset: int
      Total: int option
      Windowed: bool }

/// A JSON integer, from either spelling a store can hold: an int, or a float
/// with no fractional part (`2.0` is `2`). Anything else is not an integer.
let jvalInt (jv: JVal) : int option =
    match jv with
    | JInt i -> Some i
    | JFloat f when
        floor f = f
        && f >= float System.Int32.MinValue
        && f <= float System.Int32.MaxValue
        ->
        Some(int f)
    | _ -> None

/// Validate a window descriptor value: usable only as an object whose `offset`
/// is an integer >= 0 and whose `count` is an integer >= 1. Every other shape is
/// `None` — NO window — which is the honest default: the grid presents every row
/// it would have presented without the field, so no malformed value can hide a
/// row. Split from the store read so the corpus's behaviour vectors, which carry
/// the raw descriptor, run through the same validation the renderer does.
let windowOfJVal (jv: JVal) : RowWindow option =
    match jv with
    | JObj fields ->
        let memberInt name =
            fields |> List.tryPick (fun (k, v) -> if k = name then jvalInt v else None)

        match memberInt "offset", memberInt "count" with
        | Some offset, Some count when offset >= 0 && count >= 1 -> Some { Offset = offset; Count = count }
        | _ -> None
    | _ -> None


/// Does this source window HOST-side for the given window key? The page rule's
/// test, on the other key: a `Query` whose `dependsOn` names it re-runs on a
/// window change and returns the window itself.
let sourceHostWindowsOn (source: Binding<'T>) (windowKey: string) : bool = sourceHostPagesOn source windowKey

/// The window a grid presents over `range` — the rows it holds after sort and
/// page. Pure, and the one function every render leg and the corpus's
/// `grid-window/` vectors run through.
///
/// A host-windowed grid slices nothing: `range` IS the window the host returned,
/// its position is the descriptor's offset (0 where there is none yet), and its
/// total is the declared one. Otherwise the offset CLAMPS to
/// `min(offset, max(0, n - count))`, so a window past the end — a filter that
/// shrank the set under a scrolled viewport — presents the last full window
/// rather than an empty grid, exactly as a page past the end clamps to the last
/// page; and the total is the range's own row count, which is exact.
let presentWindow
    (hostWindows: bool)
    (declaredTotal: int option)
    (window: RowWindow option)
    (range: 'row list)
    : PresentedWindow<'row> =
    if hostWindows then
        { Rows = range
          Offset = window |> Option.map _.Offset |> Option.defaultValue 0
          Total = declaredTotal
          Windowed = true }
    else
        let n = List.length range

        match window with
        | None ->
            { Rows = range
              Offset = 0
              Total = Some n
              Windowed = false }
        | Some w ->
            let offset = min w.Offset (max 0 (n - w.Count))

            { Rows = range |> List.skip offset |> List.truncate w.Count
              Offset = offset
              Total = Some n
              Windowed = true }

/// Phase 1892 — the page count a HOST-paged grid can state once its total is
/// declared: `None` where it is not, so the pager keeps to previous/next.
let declaredPageCount (pageSize: int) (declaredTotal: int option) : int option =
    declaredTotal |> Option.map (pageCountOf pageSize)

/// Phase 1892 — does this grid's HOST return the window? Then the grid slices
/// nothing, neither a page nor a window.
let gridHostWindows (spec: DataGridSpec<'Msg>) : bool =
    spec.WindowStateKey |> Option.exists (sourceHostWindowsOn spec.Source)

/// Phase 1892 — the ARIA row annotations a windowed grid carries: the table's
/// `aria-rowcount` (the total plus the header row, `-1` where the total is
/// unknown) and each presented row's `aria-rowindex` (its 0-based index in the
/// range plus 2, the header being row 1). `None` where no window is in effect,
/// so an unwindowed grid's markup is unchanged.
let windowRowCount (window: PresentedWindow<'row> option) : int option =
    window
    |> Option.filter _.Windowed
    |> Option.map (fun w ->
        match w.Total with
        | Some t -> t + 1
        | None -> -1)

/// The `aria-rowindex` of the presented row at `rowIndex` (0-based within the
/// presented rows), or `None` where no window is in effect.
let windowRowIndex (window: PresentedWindow<'row> option) (rowIndex: int) : int option =
    window
    |> Option.filter _.Windowed
    |> Option.map (fun w -> w.Offset + rowIndex + 2)

// ─── Phase 1911 — the window a scrolling viewport writes ─────────────────────
//
// The WRITE half of `windowStateKey`, which Phase 1892 left to the interactive
// hosts: as the grid's scroll viewport moves, the renderer measures which rows
// are visible and writes `{"offset", "count"}` to the key through the same
// `SetState` route the pager's `{"page": N}` takes. The measurement and the
// write decision live HERE, pure, so the Fable viewport in `Render.fs` and the
// .NET tests run one function rather than a copy each.
//
// Parity-locked with the TS renderer's `GridWindowViewport`
// (`packages/renderer/src/render/Visualisation.tsx`): the same two constants,
// the same arithmetic, and the same dedupe — a window equal to the one last
// written, or to the one State already holds, is never written, so a write that
// re-renders the grid cannot loop.
//
// Phase 1922 — the parity is CERTIFIED, not just asserted: the corpus's
// `grid-window-writer/` vectors (scripted measurements, the expected write at
// every step) run through `stepWindowWriter` here and through the TS
// renderer's own `stepWindowWriter`, which `GridWindowViewport` now calls.

/// The row height assumed until a rendered row can be measured (the TS
/// renderer's `DEFAULT_WINDOW_ROW_HEIGHT_PX`).
let defaultWindowRowHeightPx: float = 32.0

/// The viewport's height bound, and the height assumed where none is measurable
/// (the TS renderer's `WINDOW_VIEWPORT_MAX_HEIGHT_PX`).
let windowViewportMaxHeightPx: float = 480.0

/// What a grid's scroll viewport measured on one scroll, resize or render, in
/// CSS pixels. A figure `<= 0` is "not measurable" — no row rendered yet, a
/// container with no layout (a test DOM) — and falls back as the TS viewport's
/// does: the row height to [[defaultWindowRowHeightPx]], the viewport height to
/// [[windowViewportMaxHeightPx]]. `HeaderHeight` is the table head's height,
/// `0` where there is none; `ScrollTop` is the container's scroll offset.
type ViewportMeasure =
    { ScrollTop: float
      HeaderHeight: float
      RowHeight: float
      ViewportHeight: float }

/// The window a viewport shows: the first row whose top edge is at or above the
/// scroll offset (below the header), and how many rows the viewport's height
/// holds, rounded up so a partly visible last row is in the window. The offset
/// is never negative and the count never below 1, so the result is always a
/// USABLE descriptor ([[windowOfJVal]] reads it back unchanged).
let measureWindow (m: ViewportMeasure) : RowWindow =
    let rowHeight =
        if m.RowHeight > 0.0 then
            m.RowHeight
        else
            defaultWindowRowHeightPx

    let viewport =
        if m.ViewportHeight > 0.0 then
            m.ViewportHeight
        else
            windowViewportMaxHeightPx

    { Offset = max 0 (int (floor ((m.ScrollTop - m.HeaderHeight) / rowHeight)))
      Count = max 1 (int (ceil (viewport / rowHeight))) }

/// The descriptor a window is written as: `{"offset": n, "count": n}`, the
/// shape [[windowOfJVal]] validates.
let windowDescriptorJVal (w: RowWindow) : JVal =
    JObj [ "offset", JInt w.Offset; "count", JInt w.Count ]

/// One step of a grid's window writer. Given the grid's window key (`None` for a
/// grid declaring no `windowStateKey`), the window State currently holds at it,
/// the window this viewport last wrote, and a fresh measurement, returns the
/// window the viewport has now written and the write it owes — `None` where the
/// grid names no key (a grid without `windowStateKey` NEVER writes), and `None`
/// where the measured window equals the one last written or the one State
/// already holds (an unchanged window is never written).
let stepWindowWriter
    (windowKey: string option)
    (current: RowWindow option)
    (lastWritten: RowWindow option)
    (measure: ViewportMeasure)
    : RowWindow option * (string * JVal) option =
    match windowKey with
    | None -> lastWritten, None
    | Some key ->
        let next = measureWindow measure

        if lastWritten = Some next || current = Some next then
            lastWritten, None
        else
            Some next, Some(key, windowDescriptorJVal next)

/// Phase 750 — lower a `CellKindErased.TonedPill` for one row: the named field's
/// text IS the pill's label, and its tone is the map's entry for that text, or
/// `defaultTone` for a value the map does not mention.
///
/// This is the whole of the declarative pill's semantics, in ONE place, because
/// three surfaces render it (the simple-table cell, the AG Grid cell renderer, and
/// the TS tier's two renderers) and a per-surface copy of a lookup-with-fallback is
/// exactly how two hosts come to disagree about an unmapped value. Keyed on the
/// same row projection the row-key floor uses (`BindingResolver.projectRowFieldString`), so a numeric or boolean
/// field maps by its canonical text rather than by a second coercion rule.
/// Parity-locked with the TS renderers' `tonedPillOf`.
let tonedPillOf
    (row: Row)
    (field: string)
    (toneMap: Map<string, ToneVariant>)
    (defaultTone: ToneVariant)
    : string * ToneVariant =
    let label = Fuaran.UI.HostPrelude.RowProjection.string_ row field
    let tone = toneMap |> Map.tryFind label |> Option.defaultValue defaultTone
    label, tone

/// Phase 3363 (D107) — evaluated state of one row-varying action button
/// (`CellKindErased.Button` or `ButtonGroupItem`) for a single resolved row.
type RowButtonState =
    { Visible: bool
      Disabled: bool
      Label: string }

/// Phase 3363 (D107) — single shared evaluation for row-varying `DataGrid` action
/// cells (`whenField`, `whenEquals`, `disabledField`, `labelField`) using
/// `RowProjection.value` and `RowProjection.string_` (parity-locked with TS
/// `evalRowButton`, Python, Go, and Rust):
///
/// - Visibility: `whenField = None` -> visible;
///   `whenField = Some f, whenEquals = None` -> visible iff `RowProjection.value row f = CellValue.Bool true` (strict bool);
///   `whenField = Some f, whenEquals = Some expected` -> visible iff `RowProjection.value row f <> CellValue.Empty && RowProjection.string_ row f = expected` (ordinal).
/// - Disabled: `disabledField = Some f && RowProjection.value row f = CellValue.Bool true`.
/// - Label: if `labelField = Some f` and `RowProjection.value row f = CellValue.Text s` with `s <> ""`, emit `s`;
///   otherwise resolve `fallbackLabel`.
let evalRowButton
    (row: Row)
    (resolveLabel: TextSource -> string)
    (fallbackLabel: TextSource)
    (whenField: string option)
    (whenEquals: string option)
    (disabledField: string option)
    (labelField: string option)
    : RowButtonState =
    let visible =
        match whenField, whenEquals with
        | None, _ -> true
        | Some f, None -> Fuaran.UI.HostPrelude.RowProjection.value row f = CellValue.Bool true
        | Some f, Some expected ->
            Fuaran.UI.HostPrelude.RowProjection.value row f <> CellValue.Empty
            && Fuaran.UI.HostPrelude.RowProjection.string_ row f = expected

    let disabled =
        match disabledField with
        | Some f -> Fuaran.UI.HostPrelude.RowProjection.value row f = CellValue.Bool true
        | None -> false

    let label =
        match labelField with
        | Some f ->
            match Fuaran.UI.HostPrelude.RowProjection.value row f with
            | CellValue.Text s when s <> "" -> s
            | _ -> resolveLabel fallbackLabel
        | None -> resolveLabel fallbackLabel

    { Visible = visible
      Disabled = disabled
      Label = label }

/// Phase 2473 — a STATIC row as a record: each declared column's `field` to the
/// text of the row's cell at the column's POSITION (`columns[j]` describes every
/// row's cell `j`). A cell no field-bearing column describes is not in the record.
///
/// Phase 2474 — the ONE definition of what a static row is as data: the toned
/// pill reads its tone off it, a selectable static table publishes it on a row
/// click, and the designed-selection seed lays it under `Selections`, so the row a
/// reader sees after a click and the row the server rendered as selected cannot
/// differ. Parity-locked with the TS tier's `staticRowRecord`.
let staticRow (columns: ColumnErased<'Msg> list) (cellTexts: string list) : Row =
    let columns = Array.ofList columns

    cellTexts
    |> List.indexed
    |> List.choose (fun (k, t) ->
        Array.tryItem k columns
        |> Option.bind _.Field
        // Upcast, not `box`: under nullness-ON `box` yields a nullable obj.
        |> Option.map (fun f -> f, (t :> obj)))
    |> Map.ofList

/// Phase 2474 — the POSITION of a static table's row-key cell: the declared
/// column whose `field` is the grid's `rowKeyField`. `Some` is what makes a
/// static table SELECTABLE — a row has an identity only when its key is a cell
/// the table actually carries; a `rowKeyField` naming no declared column names
/// nothing, and such a table stays as inert as it always was.
let staticKeyColumn (columns: ColumnErased<'Msg> list) (rowKeyField: string option) : int option =
    match rowKeyField with
    | Some field -> columns |> List.tryFindIndex (fun c -> c.Field = Some field)
    | None -> None

/// Phase 934 / Phase 863 — where a WHOLE-ROWS write commits. Stated ONCE
/// because a grid's two whole-rows writers — an edited cell and a reordered
/// row — are writes of the same collection, and two copies of this rule is
/// exactly how one grid comes to have two destinations:
///
///   1. a declared `editStateKey` wins. Phase 863 added it so a *decoded*
///      grid could say where its writes land at all (the only previous
///      spelling was a host closure, which crosses the wire as `"<closure>"`);
///   2. else the Phase-663 floor: the grid's own `source` when that source is
///      a DIRECT `Binding.State` (the only source shape with a writable slot);
///   3. else NONE — and the caller must not draw the affordance at all. A
///      Transform pipeline is not invertible and Static/Query rows are host
///      data, so an input or a drag handle over them would be a gesture with
///      no destination: exactly the fake-affordance class Phase 866 charters
///      against, and the reason this returns an option rather than a no-op
///      writer.
let gridWriteDestination (editStateKey: string option) (source: Binding<Row seq>) : Binding<Row seq> option =
    match editStateKey with
    | Some key -> Some(Binding.State(key, None))
    | None ->
        match source with
        | Binding.State _ -> Some source
        | _ -> None

/// Phase 934 — where a REORDER commits: the shared grid destination above,
/// drawn only where the grid declares itself reorderable.
let reorderDestination
    (reorderable: bool)
    (editStateKey: string option)
    (source: Binding<Row seq>)
    : Binding<Row seq> option =
    if reorderable then
        gridWriteDestination editStateKey source
    else
        None

/// Phase 1123 — where a CROSS-CONTAINER TRANSFER commits at one end: the same
/// shared grid destination, drawn only where that end declares its side of the
/// pair (`transferOutKey` on the releasing grid, `transferInKey` on the
/// receiving one). A third caller of one rule rather than a third rule: a
/// transfer IS a write of each end's whole rows value, so it mints no
/// destination of its own — the `reorderable` ruling one field over, extended
/// across two nodes.
///
/// `None` does NOT mean the declaration is inert. The record is still written
/// to the shared key, because a column that is a filtered view over one
/// collection has no writable slot and is exactly the case the transfer
/// vocabulary exists for; what `None` means is that THIS host cannot apply that
/// half, and the application reading the key does.
let transferDestination
    (declared: string option)
    (editStateKey: string option)
    (source: Binding<Row seq>)
    : Binding<Row seq> option =
    match declared with
    | Some _ -> gridWriteDestination editStateKey source
    | None -> None

/// Phase 863 — where an EDITED CELL commits: the shared grid destination
/// above, drawn only where the grid declares itself editable.
///
/// Before this, the renderer resolved the edit destination inline as "the
/// grid's own source, when that source is `State`" — the Phase-663 floor and
/// nothing else. So a grid that *declared* `editStateKey` over a `Query`
/// source decoded, passed pre-emit validation (FUARAN090 was widened by 863
/// precisely because a declared destination is a real one) and then rendered
/// with no inputs at all: a declaration that reads as live everywhere except
/// where it is supposed to act. Routing both writers through one function is
/// what keeps that from recurring per-affordance.
let editDestination
    (editable: bool)
    (editStateKey: string option)
    (source: Binding<Row seq>)
    : Binding<Row seq> option =
    if editable then
        gridWriteDestination editStateKey source
    else
        None

// ─── The row edits: remove, insert, move (Phase 2070) ────────────────────────
//
// THE OUT-OF-RANGE RULE, stated once for all three: **an index outside the
// range the operation addresses is REFUSED, and the list comes back as the SAME
// instance.** The callers write the result back wholesale and compare by
// reference, so "an invalid edit writes nothing new" and "an invalid edit is
// refused" are one behaviour, with no partial state between them.
//
//   • a REMOVAL addresses an item: `0 .. length - 1`;
//   • an INSERTION addresses a gap: `0 .. length` (the length is the append);
//   • a MOVE is a removal followed by an insertion into what remains, so its
//     destination addresses `0 .. length - 1` of the full set — the gaps of the
//     shortened list — and either half refusing refuses the whole move.
//
// Clamping is NOT part of the rule. A drop below the last row of a transfer
// target is an append, and that is a POLICY the drop site applies by name
// (`GridTransfer.clampInsert`) before it inserts — one decision visible where it
// is made, rather than a second rule hidden inside a primitive. `moveRow` used
// to re-implement both halves inline while the transfer path's insert clamped,
// so the two disagreed about the same out-of-range index.

/// Remove the item at `index`, returning it and the list without it, or `None`
/// when `index` is not an item (`0 .. length - 1`).
let tryRemoveAt (index: int) (xs: 'a list) : ('a * 'a list) option =
    if index < 0 || index >= List.length xs then
        None
    else
        Some(List.item index xs, List.truncate index xs @ List.skip (index + 1) xs)

/// Insert `item` BEFORE the item at `index`, or `None` when `index` is not a gap
/// (`0 .. length`; the length appends).
let tryInsertAt (index: int) (item: 'a) (xs: 'a list) : 'a list option =
    if index < 0 || index > List.length xs then
        None
    else
        Some(List.truncate index xs @ (item :: List.skip index xs))

/// Remove the item at `index`; out of range returns the SAME list instance.
let removeAt (index: int) (xs: 'a list) : 'a list =
    tryRemoveAt index xs |> Option.map snd |> Option.defaultValue xs

/// Insert `item` at the gap `index`; out of range returns the SAME list
/// instance (the item is not inserted). A caller that means "clamp" clamps
/// first, by name.
let insertAt (index: int) (item: 'a) (xs: 'a list) : 'a list =
    tryInsertAt index item xs |> Option.defaultValue xs

/// Phase 934 — move the row at `fromIndex` to `toIndex` (both absolute in the
/// full set): the removal of `fromIndex`, then the insertion of that row at
/// `toIndex` into what remains. A no-move, or either index out of range, returns
/// the SAME list instance — the rule above, with no third copy of it here.
let moveRow (fromIndex: int) (toIndex: int) (rows: 'a list) : 'a list =
    if fromIndex = toIndex then
        rows
    else
        tryRemoveAt fromIndex rows
        |> Option.bind (fun (item, without) -> tryInsertAt toIndex item without)
        |> Option.defaultValue rows

// ─── Hierarchical expandable DataGrid treegrid (Phase 3340, D117) ────────────

/// One visible flattened row in a hierarchical `DataGrid` (`parentKeyField` present),
/// carrying its 1-based WAI-ARIA `aria-level`, whether it owns any child rows in the
/// full sorted row set (`HasChildren` — controls `aria-expanded` emission), and whether
/// its children are currently expanded (`IsExpanded`).
type TreeGridRow<'a> =
    { Item: 'a
      RowKey: string
      Level: int
      HasChildren: bool
      IsExpanded: bool }

/// Flatten `items` into visible pre-order `TreeGridRow<'a>` records alongside the full
/// ordered list of distinct non-empty parent row keys (`allParentKeys`).
///
/// Cycle safety & orphan resilience (WIRE_FORMAT §3.6, D117):
///   1. Map each usable (`<> ""` and `<> "<closure>"`) row key `k_i` to its FIRST index
///      in `0 .. N - 1` (`keyToFirstIndex`).
///   2. `rawParent[i] = keyToFirstIndex.TryFind p_i` when `p_i` is usable (so orphan
///      parent keys not matching any row's key resolve to `None` and promote to level-1 roots).
///   3. Walk `rawParent` from `i` for at most `N` steps; if the walk reaches `i`, `i`
///      lies on a cycle (`self-parent` or multi-node cycle) and `effectiveParent[i]` is
///      severed to `None` (promoting every cycle member to a level-1 root while keeping
///      any non-cycle descendants attached beneath it).
///   4. When `expandedOverride` is `Some openSet` (`expandedStateKey` declared AND
///      present in `State`), `isExpanded[i] = hasChildren[i] && Set.contains k_i openSet`;
///      when `expandedOverride` is `None` (`expandedStateKey` absent OR unset in `State`),
///      `isExpanded[i] = hasChildren[i]` (deterministic static-expanded SSR floor).
let flattenTreeRowsOn
    (rowOf: 'a -> Row)
    (keyOf: Row -> string)
    (parentKeyField: string)
    (expandedOverride: Set<string> option)
    (items: 'a list)
    : TreeGridRow<'a> list * string list =
    let arr = List.toArray items
    let n = arr.Length

    if n = 0 then
        [], []
    else
        let usableKey (k: string) = k <> "" && k <> "<closure>"

        let keys: string[] = Array.zeroCreate n
        let parentKeys: string[] = Array.zeroCreate n
        let mutable keyToFirstIndex: Map<string, int> = Map.empty

        for i = 0 to n - 1 do
            let r = rowOf arr[i]
            let k = keyOf r
            let pk = Fuaran.UI.HostPrelude.RowProjection.string_ r parentKeyField

            keys[i] <- k
            parentKeys[i] <- pk

            if usableKey k && not (Map.containsKey k keyToFirstIndex) then
                keyToFirstIndex <- Map.add k i keyToFirstIndex

        let rawParent: int option[] = Array.zeroCreate n

        for i = 0 to n - 1 do
            let pk = parentKeys[i]

            rawParent[i] <-
                if usableKey pk then
                    Map.tryFind pk keyToFirstIndex
                else
                    None

        let effectiveParent: int option[] = Array.zeroCreate n

        for i = 0 to n - 1 do
            let mutable curr = rawParent[i]
            let mutable steps = 0
            let mutable onCycle = false

            while curr.IsSome && not onCycle && steps <= n do
                let idx = curr.Value

                if idx = i then
                    onCycle <- true
                else
                    curr <- rawParent[idx]
                    steps <- steps + 1

            effectiveParent[i] <- if onCycle then None else rawParent[i]

        let childrenBuckets: ResizeArray<int>[] = Array.init n (fun _ -> ResizeArray<int>())
        let roots = ResizeArray<int>()

        for i = 0 to n - 1 do
            match effectiveParent[i] with
            | Some pIdx -> childrenBuckets[pIdx].Add i
            | None -> roots.Add i

        let hasChildren: bool[] = Array.init n (fun i -> childrenBuckets[i].Count > 0)

        let isExpanded: bool[] =
            Array.init n (fun i ->
                if not hasChildren[i] then
                    false
                else
                    match expandedOverride with
                    | Some openSet -> usableKey keys[i] && Set.contains keys[i] openSet
                    | None -> true)

        let allParentsAcc = ResizeArray<string>()
        let mutable seenParents: Set<string> = Set.empty

        let rec collectParents (idx: int) =
            if hasChildren[idx] then
                let k = keys[idx]

                if usableKey k && not (Set.contains k seenParents) then
                    seenParents <- Set.add k seenParents
                    allParentsAcc.Add k

                let kids = childrenBuckets[idx]
                let m = kids.Count

                for c = 0 to m - 1 do
                    collectParents kids[c]

        let rootCount = roots.Count

        for r = 0 to rootCount - 1 do
            collectParents roots[r]

        let visibleAcc = ResizeArray<TreeGridRow<'a>>()

        let rec emitVisible (idx: int) (level: int) =
            visibleAcc.Add
                { Item = arr[idx]
                  RowKey = keys[idx]
                  Level = level
                  HasChildren = hasChildren[idx]
                  IsExpanded = isExpanded[idx] }

            if isExpanded[idx] then
                let kids = childrenBuckets[idx]
                let m = kids.Count

                for c = 0 to m - 1 do
                    emitVisible kids[c] (level + 1)

        for r = 0 to rootCount - 1 do
            emitVisible roots[r] 1

        List.ofSeq visibleAcc, List.ofSeq allParentsAcc

/// Flatten `rows` into visible pre-order `TreeGridRow<Row>` records alongside `allParentKeys`.
let flattenTreeRows
    (keyOf: Row -> string)
    (parentKeyField: string)
    (expandedOverride: Set<string> option)
    (rows: Row list)
    : TreeGridRow<Row> list * string list =
    flattenTreeRowsOn id keyOf parentKeyField expandedOverride rows

/// Compute the next `JVal` string-array payload for `expandedStateKey` when setting
/// `rowKey` to `nextOpen` (`true` = expand, `false` = collapse), preserving canonical
/// pre-order over `allParentKeys`.
let nextTreeGridExpandedJVal
    (currentOverride: Set<string> option)
    (allParentKeys: string list)
    (rowKey: string)
    (nextOpen: bool)
    : JVal =
    let currentSet =
        match currentOverride with
        | Some s -> s
        | None -> Set.ofList allParentKeys

    let updatedSet =
        if nextOpen then
            Set.add rowKey currentSet
        else
            Set.remove rowKey currentSet

    let inTreeOrder = allParentKeys |> List.filter (fun k -> Set.contains k updatedSet)
    let inTreeSet = Set.ofList inTreeOrder

    let extras =
        updatedSet
        |> Set.toList
        |> List.filter (fun k -> not (Set.contains k inTreeSet))
        |> List.sortWith (fun a b -> System.String.CompareOrdinal(a, b))

    JArr((inTreeOrder @ extras) |> List.map JStr)
