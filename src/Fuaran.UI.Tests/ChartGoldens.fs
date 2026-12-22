module Fuaran.UI.Tests.ChartGoldens

#nowarn "3261" // `box` is legitimately nullable here.

// ============================================================================
//  The chart-lowering families whose cases another host certifies through its own
//  decoder: `series/` (Phase 3126) and `forms/` (Phase 3127).
//
//  A case's input holds the CHART AS IT IS ON THE WIRE (`node`, its rows a query
//  named `rows`) and the rows (`data`). Beside it stand what the chart lowers to
//  (`expected`), what that lowering measured of itself (`diagnostics`, §3.6.46) and
//  its data table (`table`).
//
//  Regenerate with `FUARAN_EMIT_CHART_LOWERING=1`, then commit.
// ============================================================================

open System
open System.IO
open Expecto
open Fuaran.Core
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Ops
open Fuaran.UI.OpStream.Abstractions
open Fuaran.UI.Renderer

type Case =
    {
        Name: string
        Spec: ChartSpec<obj>
        Columns: string list
        /// The cells of each row, in column order. A missing one is left out.
        Rows: JVal option list list
    }

let n (v: float) = Some(JFloat v)
let t (s: string) = Some(JStr s)
let flag (b: bool) = Some(JBool b)
let none: JVal option = None

let lit (s: string) = Some(TextSource.Literal s)

let cellOf (cell: JVal) : obj =
    match cell with
    | JStr text -> box text
    | JFloat v -> box v
    | JBool b -> box b
    | other -> failwithf "not a cell: %A" other

let cellsOf (case: Case) (cells: JVal option list) : (string * JVal) list =
    List.zip case.Columns cells
    |> List.choose (fun (column, cell) -> cell |> Option.map (fun v -> column, v))

let rowsOf (case: Case) : Row list =
    case.Rows
    |> List.map (
        cellsOf case
        >> List.map (fun (column, cell) -> column, cellOf cell)
        >> Map.ofList
    )

let inputJson (case: Case) : string =
    let onTheWire =
        { case.Spec with
            Source = Binding.Query("rows", (fun raw -> unbox raw), None) }

    let data = JArr [ for cells in case.Rows -> JObj(cellsOf case cells) ]

    "{\"data\":"
    + Canonical.write Rendering.CrossHost data
    + ",\"node\":"
    + CanonicalJson.encodeNode (Fuaran.chart ("chart-" + case.Name) onTheWire)
    + "}"

let limits = Charts.ChartLimits.defaults

let diagnosed (case: Case) =
    Charts.tryLowerWithDiagnostics limits Charts.ChartStyle.defaults case.Spec (rowsOf case)

let lowered (case: Case) : DrawingSpec = Charts.lower case.Spec (rowsOf case)

let drawingJson (name: string) (drawing: DrawingSpec) : string =
    let node: Node<obj> = Fuaran.drawingSpec ("chart-" + name) drawing
    CanonicalJson.encodeNode node

/// The four files of a case, by the suffix each takes.
let filesOf (case: Case) : (string * string) list =
    [ ".input.json", inputJson case
      ".expected.json", drawingJson case.Name (lowered case)
      ".diagnostics.json", (diagnosed case |> Result.map snd |> Charts.ChartLayoutDiagnostics.encode)
      ".table.json", ChartTableTests.tableJson (Charts.tableModel case.Spec (rowsOf case)) ]

// ── Readers of a drawing ─────────────────────────────────────────────────────

let styleOf (shape: Shape) : DrawStyle =
    match shape with
    | Shape.Group(_, s)
    | Shape.Rectangle(_, _, _, _, _, s)
    | Shape.Line(_, _, _, _, s)
    | Shape.Polyline(_, s)
    | Shape.Polygon(_, s)
    | Shape.Curve(_, s)
    | Shape.Circle(_, _, _, s)
    | Shape.Ellipse(_, _, _, _, s)
    | Shape.Label(_, _, _, s) -> s

let wordsOf (text: TextSource option) : string =
    match text with
    | Some(TextSource.Literal words) -> words
    | _ -> ""

let labels (drawing: DrawingSpec) : (float * float * string * DrawStyle) list =
    drawing.Shapes
    |> List.choose (fun shape ->
        match shape with
        | Shape.Label(x, y, text, style) -> Some(x, y, wordsOf (Some text), style)
        | _ -> None)

let labelTexts (drawing: DrawingSpec) : string list =
    labels drawing |> List.map (fun (_, _, text, _) -> text)

/// Each datum's bar: its mark, its box and its style.
let bars (drawing: DrawingSpec) : (string * (float * float * float * float) * DrawStyle) list =
    drawing.Shapes
    |> List.choose (fun shape ->
        match shape with
        | Shape.Rectangle(x, y, w, h, _, style) -> style.MarkId |> Option.map (fun mark -> mark, (x, y, w, h), style)
        | _ -> None)

let lineOf (field: string) (drawing: DrawingSpec) : (DrawPoint list * DrawStyle) list =
    drawing.Shapes
    |> List.choose (fun shape ->
        match shape with
        | Shape.Polyline(points, style) when style.MarkId = Some field -> Some(points, style)
        | _ -> None)

let opacityOf (style: DrawStyle) : float option =
    match style.Opacity with
    | Some(Binding.Static opacity) -> opacity
    | _ -> None

let lower (spec: ChartSpec<obj>) (rows: Row list) = Charts.lower spec rows

let json (spec: ChartSpec<obj>) (rows: Row list) = drawingJson "same" (lower spec rows)

/// A family's own directory of the corpus: every case reads byte-identically to its
/// files there, nothing else is there, and a case's input is all another host needs.
let fixtureTests (family: string) (filesOf: Case -> (string * string) list) (cases: Case list) : Test list =
    match Fuaran.Tests.CorpusRoot.tryFind () with
    | None ->
        [ test (family + " fixtures absent — skipped (standalone checkout)") {
              Expect.isTrue true "wire-format-fixtures/ not found"
          } ]
    | Some root ->
        let dir = Path.Combine(root, "chart-lowering", family)

        if Environment.GetEnvironmentVariable "FUARAN_EMIT_CHART_LOWERING" = "1" then
            Directory.CreateDirectory dir |> ignore

            for case in cases do
                for suffix, text in filesOf case do
                    File.WriteAllText(Path.Combine(dir, case.Name + suffix), text)

        [ test "every case reads byte-identically to its committed files, and there are no others" {
              for case in cases do
                  for suffix, text in filesOf case do
                      let path = Path.Combine(dir, case.Name + suffix)

                      Expect.isTrue
                          (File.Exists path)
                          (sprintf "%s%s: missing (FUARAN_EMIT_CHART_LOWERING=1 writes it)" case.Name suffix)

                      Expect.equal text (File.ReadAllText path) (sprintf "%s%s drifted" case.Name suffix)

              Expect.equal
                  (Directory.GetFiles dir |> Array.map Path.GetFileName |> set)
                  (set
                      [ for case in cases do
                            for suffix, _ in filesOf case -> case.Name + suffix ])
                  "no stray file"
          }

          test "a case's chart comes back off the wire as the chart that was lowered" {
              // The family's promise to another host: the input is all it needs.
              for case in cases do
                  let wire = CanonicalJson.encodeNode (Fuaran.chart "c" case.Spec)

                  match JsonDecode.decodeNodeObj wire with
                  | Error e -> failtestf "%s: %A" case.Name e
                  | Ok node ->
                      match node.Kind with
                      | NodeKind.Chart decoded ->
                          Expect.equal
                              (json decoded (rowsOf case))
                              (json case.Spec (rowsOf case))
                              (sprintf "%s: decoded, it draws the same" case.Name)
                      | _ -> failtestf "%s: not a chart" case.Name
          } ]
