module Fuaran.UI.Tests.ChartMarksTests

#nowarn "3261" // `box` is legitimately nullable here.

// ============================================================================
//  Phase 3130 (D95) — box plots, range bars, treemaps and flow diagrams
// ============================================================================
//
//  `wire-format-fixtures/chart-lowering/marks/` pins them for every host: beside what
//  `forms/` holds of a case, the marks a client steps through (`marks`). These tests
//  hold the goldens to what the decision says of them, and the shared geometry to what
//  it promises of any rows.

open System
open System.IO
open Expecto
open Fuaran.Core
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open Fuaran.UI.ChartExploration
open Fuaran.UI.OpStream.Abstractions
open Fuaran.UI.Tests.ChartGoldens

let private chart (kind: ChartKind) (x: string) (ys: string list) : ChartSpec<obj> =
    { Defaults.chart with
        Kind = kind
        XField = x
        YFields = ys }

let private case (name: string) (spec: ChartSpec<obj>) (columns: string list) (rows: JVal option list list) : Case =
    { Name = name
      Spec = spec
      Columns = columns
      Rows = rows }

let private across (spec: ChartSpec<obj>) =
    { spec with
        Orientation = Orientation.Horizontal }

let private scaled (scale: ChartYScale) (spec: ChartSpec<obj>) = { spec with YScale = Some scale }

// ── Box plots ────────────────────────────────────────────────────────────────

let private boxes =
    { chart ChartKind.BoxPlot "team" [ "low"; "q1"; "mid"; "q3"; "high" ] with
        OutlierField = Some "beyond" }

let private boxColumns = [ "team"; "low"; "q1"; "mid"; "q3"; "high"; "beyond" ]

/// One group: its box, and then a row an outlier.
let private group (name: string) (five: float list) (beyond: float list) : JVal option list list =
    (t name :: (five |> List.map n) @ [ none ])
    :: [ for v in beyond -> [ t name; none; none; none; none; none; n v ] ]

let private teams =
    group "North" [ 2.0; 4.0; 6.0; 9.0; 14.0 ] [ 21.0; 24.5 ]
    @ group "South" [ 1.0; 3.0; 4.5; 5.0; 8.0 ] []
    @ group "East" [ 5.0; 8.0; 11.0; 12.0; 17.0 ] [ 0.5 ]
    @ group "West" [ 3.0; 6.0; 7.0; 10.0; 13.0 ] []

let private boxOf (name: string) (change: ChartSpec<obj> -> ChartSpec<obj>) (rows: JVal option list list) =
    case name (change boxes) boxColumns rows

let private boxCases: Case list =
    [ boxOf "box" id teams
      boxOf
          "box-horizontal-titled"
          (fun c ->
              { across c with
                  Title = lit "Response time by team"
                  Subtitle = lit "Working days, last quarter"
                  XTitle = lit "Team"
                  YTitle = lit "Days" })
          teams
      boxOf "box-fit" (scaled ChartYScale.FitData) (group "a" [ 101.0; 102.0; 102.5; 103.0; 104.0 ] [ 99.0 ])
      boxOf
          "box-log"
          (fun c ->
              { scaled ChartYScale.Log10 c with
                  ValueFormat = Some(Format.Currency("GBP", None)) })
          (group "Micro" [ 200.0; 900.0; 2100.0; 6000.0; 24000.0 ] [ 180000.0 ]
           @ group "Large" [ 30000.0; 90000.0; 210000.0; 800000.0; 4000000.0 ] [])
      boxOf "box-log-zero-refused" (scaled ChartYScale.Log10) (group "a" [ 0.0; 1.0; 2.0; 3.0; 4.0 ] [])
      boxOf
          "box-below-zero"
          id
          (group "a" [ -9.0; -4.0; -1.0; 2.0; 5.0 ] [ 12.0 ]
           @ group "b" [ -3.0; -2.0; 0.0; 1.0; 2.0 ] [])
      // What the validator refuses and a chart it has not seen may still say: drawn
      // as if it were not there.
      boxOf
          "box-members-unread"
          (fun c ->
              { c with
                  XScale = Some ChartXScale.Temporal
                  Stacked = true
                  Normalized = true
                  Annotations = Some [ ChartAnnotation.ReferenceLine(100.0, None) ] })
          (group "a" [ -9.0; -4.0; -1.0; 2.0; 5.0 ] [ 12.0 ]
           @ group "b" [ -3.0; -2.0; 0.0; 1.0; 2.0 ] [])
      boxOf "box-one-value" id (group "a" [ 4.0; 4.0; 4.0; 4.0; 4.0 ] [ 4.0 ])
      boxOf
          "box-outliers-alone"
          id
          [ [ t "a"; none; none; none; none; none; n 3.0 ]
            [ t "a"; none; none; none; none; none; n 8.0 ] ]
      boxOf
          "box-incomplete"
          id
          (group "a" [ 1.0; 2.0; 3.0; 4.0; 5.0 ] []
           @ [ [ t "b"; n 1.0; none; n 3.0; n 4.0; n 5.0; none ] ])
      boxOf
          "box-sorted"
          (fun c ->
              { c with
                  SortBy =
                      Some
                          { Field = "mid"
                            Direction = SortDirection.Desc } })
          teams
      case
          "box-withheld"
          { boxes with
              WithheldField = Some "off"
              FactField = Some "fact" }
          (boxColumns @ [ "off"; "fact" ])
          [ [ t "North"; n 2.0; n 4.0; n 6.0; n 9.0; n 14.0; none; flag false; t "f-1" ]
            [ t "South"; n 90.0; n 91.0; n 92.0; n 93.0; n 94.0; none; flag true; t "f-2" ]
            // One outlier withheld withholds the group: the box would say where it is not.
            [ t "East"; n 5.0; n 8.0; n 11.0; n 12.0; n 17.0; none; flag false; t "f-3" ]
            [ t "East"; none; none; none; none; none; n 70.0; flag true; t "f-4" ]
            [ t "West"; n 3.0; n 6.0; n 7.0; n 10.0; n 13.0; none; flag false; t "f-5" ]
            [ t "West"; none; none; none; none; none; n 19.0; flag false; t "f-6" ] ]
      boxOf
          "box-many"
          id
          (List.collect
              (fun i ->
                  group
                      (sprintf "Department %d" i)
                      [ float i; float i + 2.0; float i + 3.0; float i + 5.0; float i + 9.0 ]
                      [])
              [ 1..40 ])
      boxOf "box-none" id []
      boxOf "box-out-of-order-refused" id (group "North" [ 2.0; 4.0; 3.0; 9.0; 14.0 ] [])
      boxOf
          "box-two-of-one-group-refused"
          id
          (group "North" [ 1.0; 2.0; 3.0; 4.0; 5.0 ] []
           @ group "North" [ 1.0; 2.0; 3.0; 4.0; 6.0 ] [])
      { boxOf "box-columns-refused" id [] with
          Spec = chart ChartKind.BoxPlot "team" [ "low"; "mid"; "high" ]
          Columns = [ "team"; "low"; "mid"; "high" ]
          Rows = [ [ t "a"; n 1.0; n 2.0; n 3.0 ] ] } ]

// ── Range bars ───────────────────────────────────────────────────────────────

let private spans = chart ChartKind.RangeBar "task" [ "from"; "to" ]
let private dated = scaled ChartYScale.Temporal spans |> across

let private spanOf (name: string) (spec: ChartSpec<obj>) (rows: JVal option list list) =
    case name spec [ "task"; "from"; "to" ] rows

let private plan =
    [ [ t "Design"; t "2026-03-02"; t "2026-03-13" ]
      [ t "Build"; t "2026-03-09"; t "2026-04-10" ]
      [ t "Design"; t "2026-03-23"; t "2026-03-27" ]
      [ t "Review"; t "2026-04-13"; t "2026-04-17" ]
      [ t "Release"; t "2026-04-20"; t "2026-04-20" ] ]

let private spanCases: Case list =
    [ spanOf "range-dates" { dated with Title = lit "Plan" } plan
      spanOf "range-dates-upright" (scaled ChartYScale.Temporal spans) plan
      spanOf
          "range-dates-years"
          dated
          [ [ t "First act"; t "1998-05-01"; t "2004-11-30" ]
            [ t "Second act"; t "2004-12-01"; t "2019-01-31" ]
            [ t "Third act"; t "2019-02-01"; t "2026-06-30" ] ]
      spanOf
          "range-instants"
          (scaled ChartYScale.Instant spans |> across)
          [ [ t "Backup"; t "2026-03-01T22:00Z"; t "2026-03-02T01:30Z" ]
            [ t "Index"; t "2026-03-02T01:30Z"; t "2026-03-02T02:10:30Z" ]
            [ t "Report"; t "2026-03-02T06:00Z"; t "2026-03-02T06:00Z" ] ]
      spanOf
          "range-instants-titled"
          { across (scaled ChartYScale.Instant spans) with
              YTitle = lit "Time" }
          [ [ t "Shift A"; t "2026-03-01T08:00Z"; t "2026-03-01T16:00Z" ]
            [ t "Shift B"; t "2026-03-01T16:00Z"; t "2026-03-01T23:59Z" ] ]
      spanOf
          "range-numbers"
          { across spans with
              ValueFormat = Some(Format.Percent None)
              YTitle = lit "Share of the budget" }
          [ [ t "Staff"; n 0.52; n 0.61 ]
            [ t "Travel"; n 0.05; n 0.09 ]
            [ t "Equipment"; n 0.12; n 0.12 ] ]
      spanOf
          "range-numbers-from-zero"
          (scaled ChartYScale.IncludeZero spans)
          [ [ t "a"; n 20.0; n 45.0 ]; [ t "b"; n 31.0; n 38.0 ] ]
      spanOf
          "range-numbers-log"
          (scaled ChartYScale.Log10 (across spans))
          [ [ t "Bat"; n 20.0; n 120000.0 ]
            [ t "Human"; n 20.0; n 20000.0 ]
            [ t "Whale"; n 7.0; n 35000.0 ] ]
      spanOf "range-log-zero-refused" (scaled ChartYScale.Log10 spans) [ [ t "a"; n 0.0; n 5.0 ] ]
      spanOf "range-one-milestone" dated [ [ t "Launch"; t "2026-05-05"; t "2026-05-05" ] ]
      spanOf
          "range-overlapping"
          dated
          [ [ t "Room 1"; t "2026-01-05"; t "2026-01-09" ]
            [ t "Room 1"; t "2026-01-08"; t "2026-01-15" ]
            [ t "Room 1"; t "2026-01-15"; t "2026-01-20" ]
            [ t "Room 1"; t "2026-01-18"; t "2026-01-18" ] ]
      // Lanes closer together than their names are tall.
      spanOf
          "range-many"
          dated
          [ for i in 1..30 ->
                let day (d: int) =
                    System.DateTime(2026, 1, 1).AddDays(float d).ToString "yyyy-MM-dd"

                [ t $"Task {i}"; t (day (i * 3)); t (day (i * 3 + 9)) ] ]
      spanOf
          "range-incomplete"
          dated
          [ [ t "Open"; t "2026-01-05"; none ]
            [ t "Closed"; t "2026-01-08"; t "2026-01-15" ] ]
      case
          "range-withheld"
          { dated with
              WithheldField = Some "off"
              FactField = Some "fact" }
          [ "task"; "from"; "to"; "off"; "fact" ]
          [ [ t "A"; t "2026-01-05"; t "2026-01-20"; flag false; t "f-1" ]
            [ t "B"; t "1901-01-01"; t "2099-01-01"; flag true; t "f-2" ]
            [ t "C"; t "2026-01-10"; t "2026-01-30"; flag false; t "f-3" ]
            [ t "C"; t "2025-01-10"; t "2025-01-30"; flag true; t "f-4" ] ]
      spanOf
          "range-sorted"
          { dated with
              SortBy =
                  Some
                      { Field = "from"
                        Direction = SortDirection.Desc } }
          plan
      spanOf
          "range-long-names"
          dated
          [ [ t "Consultation with every department on the revised policy"
              t "2026-01-05"
              t "2026-02-20" ]
            [ t "Publish"; t "2026-03-01"; t "2026-03-04" ] ]
      spanOf "range-none" dated []
      spanOf "range-inverted-refused" dated [ [ t "Build"; t "2026-04-10"; t "2026-03-09" ] ]
      spanOf "range-not-a-date-refused" { dated with Title = lit "Plan" } [ [ t "Build"; t "soon"; t "2026-03-09" ] ] ]

// ── Treemaps ─────────────────────────────────────────────────────────────────

let private map =
    { chart ChartKind.Treemap "product" [ "sales" ] with
        GroupField = Some "range" }

let private flat = chart ChartKind.Treemap "product" [ "sales" ]

let private products =
    [ [ t "Kitchen"; t "Kettle"; n 310.0 ]
      [ t "Kitchen"; t "Toaster"; n 120.0 ]
      [ t "Kitchen"; t "Blender"; n 85.0 ]
      [ t "Garden"; t "Mower"; n 420.0 ]
      [ t "Garden"; t "Hose"; n 40.0 ]
      [ t "Office"; t "Desk"; n 260.0 ]
      [ t "Office"; t "Lamp"; n 90.0 ]
      [ t "Office"; t "Chair"; n 180.0 ]
      [ t "Office"; t "Paper clips in assorted colours"; n 4.0 ] ]

let private treeColumns = [ "range"; "product"; "sales" ]

let private treeCases: Case list =
    [ case "tree" { map with Title = lit "Sales" } treeColumns products
      case
          "tree-values"
          { map with
              DataLabels = Some ChartDataLabels.Ends
              ValueFormat = Some(Format.Currency("GBP", None))
              Subtitle = lit "Thousands" }
          treeColumns
          products
      case "tree-flat" flat [ "product"; "sales" ] (products |> List.map List.tail)
      case "tree-one" flat [ "product"; "sales" ] [ [ t "Only"; n 5.0 ] ]
      case "tree-equal" flat [ "product"; "sales" ] [ for name in [ "a"; "b"; "c"; "d"; "e" ] -> [ t name; n 1.0 ] ]
      case
          "tree-zero"
          map
          treeColumns
          [ [ t "A"; t "one"; n 3.0 ]
            [ t "A"; t "two"; n 0.0 ]
            [ t "B"; t "three"; none ]
            [ t "B"; t "four"; n 2.0 ] ]
      case
          "tree-tiny"
          flat
          [ "product"; "sales" ]
          ([ t "Huge"; n 1000000.0 ]
           :: [ for i in 1..30 -> [ t (sprintf "tiny %d" i); n 0.5 ] ])
      case
          "tree-withheld"
          { map with
              WithheldField = Some "off"
              FactField = Some "fact" }
          (treeColumns @ [ "off"; "fact" ])
          [ [ t "A"; t "one"; n 3.0; flag false; t "f-1" ]
            [ t "A"; t "two"; n 500.0; flag true; t "f-2" ]
            [ t "B"; t "three"; n 2.0; flag false; t "f-3" ] ]
      case
          "tree-all-withheld"
          { flat with WithheldField = Some "off" }
          [ "product"; "sales"; "off" ]
          [ [ t "one"; n 3.0; flag true ] ]
      case "tree-every-colour" flat [ "product"; "sales" ] []
      |> fun c ->
          { c with
              Spec = map
              Columns = treeColumns
              Rows = [ for i in 1..12 -> [ t (sprintf "Group %d" i); t (sprintf "tile %d" i); n (float (13 - i)) ] ] }
      case "tree-none" map treeColumns []
      case "tree-negative-refused" map treeColumns [ [ t "A"; t "one"; n 3.0 ]; [ t "A"; t "two"; n -1.5 ] ] ]

// ── Flow diagrams ────────────────────────────────────────────────────────────

let private flow = chart ChartKind.Sankey "from" [ "to"; "amount" ]

let private flowColumns = [ "from"; "to"; "amount" ]

let private energy =
    [ [ t "Coal"; t "Power"; n 25.0 ]
      [ t "Gas"; t "Power"; n 40.0 ]
      [ t "Gas"; t "Heat"; n 60.0 ]
      [ t "Wind"; t "Power"; n 30.0 ]
      [ t "Power"; t "Homes"; n 45.0 ]
      [ t "Power"; t "Industry"; n 38.0 ]
      [ t "Power"; t "Losses"; n 12.0 ]
      [ t "Heat"; t "Homes"; n 42.0 ]
      [ t "Heat"; t "Industry"; n 18.0 ] ]

let private flowCases: Case list =
    [ case "flow" { flow with Title = lit "Energy" } flowColumns energy
      case
          "flow-values"
          { flow with
              DataLabels = Some ChartDataLabels.Ends
              ValueFormat = Some(Format.Number(Some 1)) }
          flowColumns
          energy
      case "flow-one" flow flowColumns [ [ t "A"; t "B"; n 5.0 ] ]
      case
          "flow-doubled"
          { flow with FactField = Some "fact" }
          (flowColumns @ [ "fact" ])
          [ [ t "A"; t "B"; n 5.0; t "f-1" ]
            [ t "A"; t "C"; n 2.0; t "f-2" ]
            [ t "A"; t "B"; n 1.0; t "f-3" ] ]
      case
          "flow-tiny"
          flow
          flowColumns
          [ [ t "A"; t "Z"; n 100000.0 ]
            [ t "B"; t "Z"; n 1.0 ]
            [ t "C"; t "Z"; n 0.001 ] ]
      case
          "flow-withheld"
          { flow with
              WithheldField = Some "off"
              FactField = Some "fact" }
          (flowColumns @ [ "off"; "fact" ])
          [ [ t "A"; t "M"; n 10.0; flag false; t "f-1" ]
            [ t "B"; t "M"; n 777.0; flag true; t "f-2" ]
            [ t "M"; t "X"; n 14.0; flag false; t "f-3" ]
            [ t "M"; t "Y"; n 6.0; flag false; t "f-4" ] ]
      case
          "flow-empty-rows"
          flow
          flowColumns
          [ [ t "A"; t "B"; n 4.0 ]
            [ t "A"; t "C"; n 0.0 ]
            [ t "A"; none; n 3.0 ]
            [ t "B"; t "D"; none ] ]
      case
          "flow-crowded"
          flow
          flowColumns
          [ for i in 1..30 do
                [ t (sprintf "source %d" i)
                  t (sprintf "sink %d" (1 + i * 7 % 12))
                  n (float (1 + i * 13 % 17)) ] ]
      case
          "flow-skipping"
          flow
          flowColumns
          [ [ t "A"; t "B"; n 3.0 ]
            [ t "B"; t "C"; n 3.0 ]
            [ t "A"; t "C"; n 4.0 ]
            [ t "C"; t "D"; n 7.0 ]
            [ t "E"; t "D"; n 2.0 ] ]
      case "flow-none" flow flowColumns []
      case
          "flow-circle-refused"
          flow
          flowColumns
          [ [ t "Start"; t "B"; n 1.0 ]
            [ t "C"; t "A"; n 1.0 ]
            [ t "B"; t "C"; n 1.0 ]
            [ t "A"; t "B"; n 1.0 ] ]
      case "flow-to-itself-refused" flow flowColumns [ [ t "A"; t "A"; n 1.0 ] ]
      case "flow-negative-refused" flow flowColumns [ [ t "A"; t "B"; n -1.0 ] ]
      case
          "flow-too-many-refused"
          flow
          flowColumns
          [ for i in 1..1001 -> [ t (sprintf "s%d" (i % 40)); t (sprintf "t%d" (i / 40)); n 1.0 ] ]
      case
          "flow-too-many-nodes-refused"
          flow
          flowColumns
          [ for i in 1..150 -> [ t (sprintf "s%d" i); t (sprintf "t%d" i); n 1.0 ] ] ]

let private cases = boxCases @ spanCases @ treeCases @ flowCases

let private find (name: string) : Case =
    cases |> List.find (fun c -> c.Name = name)

// ── What a client reads ──────────────────────────────────────────────────────

let private style = Charts.ChartStyle.defaults

let private marksOf (case: Case) : ChartReadoutMark array option =
    (Charts.stageWith limits case.Spec (rowsOf case)).Readout(ChartView.whole, style)
    |> Option.map _.Marks

let private markJson (mark: ChartReadoutMark) : JVal =
    JObj
        [ "mark", JStr mark.MarkId
          "title", JStr mark.Title
          "lines", JArr [ for name, words in mark.Lines -> JArr [ JStr name; JStr words ] ]
          "state", JStr((sprintf "%A" mark.State).ToLowerInvariant())
          "box", JArr [ JFloat mark.X0; JFloat mark.Y0; JFloat mark.X1; JFloat mark.Y1 ]
          match mark.Ribbon with
          | Some ribbon -> "ribbon", JArr [ JFloat ribbon.FromY; JFloat ribbon.IntoY; JFloat ribbon.Thickness ]
          | None -> () ]

let private compactly (case: Case) : DrawingSpec =
    Charts.lowerWithStyle limits (Charts.ChartStyle.compactOf style) case.Spec (rowsOf case)

let private markFilesOf (case: Case) : (string * string) list =
    filesOf case
    @ [ ".compact.json", drawingJson case.Name (compactly case)
        ".marks.json",
        (match marksOf case with
         | Some marks -> Canonical.write Rendering.CrossHost (JArr [ for mark in marks -> markJson mark ])
         | None -> "null") ]

[<Tests>]
let markFixtureTests =
    testList "Chart lowering — boxes, spans, tiles and flows (Phase 3130)" (fixtureTests "marks" markFilesOf cases)

// ── What the shared geometry promises ────────────────────────────────────────

/// A run of numbers that is the same on every run.
let private numbers (seed: int) : unit -> int =
    let mutable state = uint32 seed

    fun () ->
        state <- state * 1664525u + 1013904223u
        int (state >>> 8)

let private shuffled (next: unit -> int) (items: 'T list) : 'T list =
    items |> List.map (fun item -> next (), item) |> List.sortBy fst |> List.map snd

let private room: ChartGeometry.Box =
    { X0 = 28.0
      Y0 = 64.0
      X1 = 612.0
      Y1 = 372.0 }

let private near (a: float) (b: float) = abs (a - b) <= 1e-6 * max 1.0 (abs b)

/// Flows between a few nodes that never run in a circle: each goes to a later node.
let private someLinks (next: unit -> int) : int * ChartGeometry.Link array =
    let count = 2 + next () % 12

    let links =
        [ for from in 0 .. count - 2 do
              for into in from + 1 .. count - 1 do
                  if next () % 3 = 0 then
                      yield from, into, float (1 + next () % 1000) ]

    let kept = links |> List.collect (fun (a, b, _) -> [ a; b ]) |> List.distinct
    let place = kept |> List.mapi (fun i node -> node, i) |> Map.ofList

    kept.Length,
    [| for a, b, v in links ->
           { From = place.[a]
             Into = place.[b]
             Value = v } |]

[<Tests>]
let geometryTests =
    testList
        "Chart geometry — tiles and flows (Phase 3130)"
        [ test "tiles fill their box, each by its value, and none lies over another" {
              for seed in 1..200 do
                  let next = numbers seed
                  let values = [| for _ in 0 .. next () % 40 -> float (1 + next () % 5000) |]
                  let total = Array.sum values
                  let placed = ChartGeometry.tiles room values

                  for value, box in Array.zip values placed do
                      Expect.isTrue
                          (near (box.Width * box.Height) (value / total * room.Width * room.Height))
                          (sprintf "seed %d: %f of %f" seed value total)

                      Expect.isTrue
                          (box.X0 >= room.X0
                           && box.Y0 >= room.Y0
                           && box.X1 <= room.X1 + 1e-6
                           && box.Y1 <= room.Y1 + 1e-6)
                          "inside"

                  for i in 0 .. placed.Length - 1 do
                      for j in i + 1 .. placed.Length - 1 do
                          let a, b = placed.[i], placed.[j]

                          let over =
                              max 0.0 (min a.X1 b.X1 - max a.X0 b.X0)
                              * max 0.0 (min a.Y1 b.Y1 - max a.Y0 b.Y0)

                          Expect.isLessThan over 1e-3 (sprintf "seed %d: %d over %d" seed i j)
          }

          test "a value's tile is the same whatever order values that differ come in" {
              for seed in 1..50 do
                  let next = numbers seed
                  let values = [ for i in 1..20 -> float (i * 7 + next () % 7) ]

                  let boxesOf values =
                      Array.zip (List.toArray values) (ChartGeometry.tiles room (List.toArray values))
                      |> Map.ofArray

                  Expect.equal (boxesOf (shuffled next values)) (boxesOf values) (string seed)
          }

          test "values that are equal are laid in the order they came" {
              let placed = ChartGeometry.tiles room [| 1.0; 1.0; 1.0; 1.0 |]

              Expect.equal
                  (placed |> Array.map (fun box -> box.X0, box.Y0))
                  (placed |> Array.map (fun box -> box.X0, box.Y0) |> Array.sort)
                  "down, then across"
          }

          test "flows run rightward, at one scale, and no node leaves the plot or lies over another" {
              for seed in 1..300 do
                  let count, links = someLinks (numbers seed)
                  let laid = ChartGeometry.flow room.Y0 room.Y1 12.0 count links
                  let because what = sprintf "seed %d: %s" seed what

                  for node in laid.Nodes do
                      Expect.isTrue (node.Y0 >= room.Y0 - 1e-6 && node.Y1 <= room.Y1 + 1e-6) (because "inside")

                  for _, column in laid.Nodes |> Array.groupBy _.Column do
                      for a, b in column |> Array.sortBy _.Y0 |> Array.pairwise do
                          Expect.isTrue (a.Y1 <= b.Y0 + 1e-6) (because "apart")

                  let scales =
                      Array.zip links laid.Ribbons
                      |> Array.map (fun (link, ribbon) -> ribbon.Thickness / link.Value)

                  for scale in scales do
                      Expect.isTrue (near scale scales.[0]) (because "one scale")

                  for link, ribbon in Array.zip links laid.Ribbons do
                      let from, into = laid.Nodes.[link.From], laid.Nodes.[link.Into]
                      Expect.isLessThan from.Column into.Column (because "rightward")

                      Expect.isTrue
                          (ribbon.FromY >= from.Y0 - 1e-6
                           && ribbon.FromY + ribbon.Thickness <= from.Y1 + 1e-6
                           && ribbon.IntoY >= into.Y0 - 1e-6
                           && ribbon.IntoY + ribbon.Thickness <= into.Y1 + 1e-6)
                          (because "each end within its node")

                  // What leaves a node leaves it side by side.
                  for _, leaving in Array.zip links laid.Ribbons |> Array.groupBy (fun (link, _) -> link.From) do
                      for (_, a), (_, b) in leaving |> Array.sortBy (fun (_, r) -> r.FromY) |> Array.pairwise do
                          Expect.isTrue (near (a.FromY + a.Thickness) b.FromY) (because "side by side")
          }

          test "a ribbon is found where its curve is drawn" {
              for at in [ 0.0; 0.2; 0.5; 0.9; 1.0 ] do
                  let u = 1.0 - at
                  let x = 10.0 + 200.0 * (1.5 * at * u + at * at * at)
                  let y = 40.0 + 60.0 * (3.0 * u * at * at + at * at * at)
                  Expect.floatClose Accuracy.low (ChartGeometry.ribbonAt 10.0 40.0 210.0 100.0 x) y (string at)
          }

          test "a circle is named alike whatever order its flows come in" {
              for seed in 1..100 do
                  let next = numbers seed
                  let nodes = [ "ore"; "Iron"; "steel"; "scrap"; "Slag"; "coke" ]

                  let flows =
                      [ for _ in 1 .. 4 + next () % 8 -> nodes.[next () % 6], nodes.[next () % 6] ]
                      |> List.distinct

                  let circle = ChartMarks.circle flows
                  Expect.equal (ChartMarks.circle (shuffled next flows)) circle (string seed)

                  if not circle.IsEmpty then
                      Expect.allEqual
                          (List.pairwise (circle @ [ circle.Head ])
                           |> List.map (fun flow -> List.contains flow flows))
                          true
                          "and is one of the flows' own"

                      Expect.equal (List.distinct circle) circle "gone round once"
          }

          test "flows without a circle have none, however they come" {
              for seed in 1..100 do
                  let next = numbers seed
                  let _, links = someLinks next
                  let flows = [ for link in links -> string link.From, string link.Into ]
                  Expect.isEmpty (ChartMarks.circle (shuffled next flows)) (string seed)
          }

          test "black or white reads on every colour the palette holds, and on any other" {
              let readable (fill: string) =
                  match
                      ChartPalette.inkOn fill |> Option.bind ChartPalette.tryParseHex, ChartPalette.tryParseHex fill
                  with
                  | Some ink, Some fill -> ChartPalette.contrastRatio ink fill
                  | _ -> 0.0

              for fill in style.Palette do
                  Expect.isGreaterThanOrEqual (readable fill) 4.5 fill

              for seed in 1..2000 do
                  let next = numbers seed
                  let fill = sprintf "#%06x" (next () % 0x1000000)
                  Expect.isGreaterThanOrEqual (readable fill) 4.5 fill

              Expect.isNone (ChartPalette.inkOn "currentColor") "a colour the host resolves has no known ink"
          } ]

// ── What the four kinds promise ──────────────────────────────────────────────

let private isRefused (case: Case) : bool = case.Name.EndsWith "-refused"

/// Every shape of a drawing, a group's own children beside it.
let rec private everyShape (shapes: Shape list) : Shape list =
    shapes
    |> List.collect (fun shape ->
        match shape with
        | Shape.Group(children, _) -> shape :: everyShape children
        | _ -> [ shape ])

let private markIds (drawing: DrawingSpec) : string list =
    everyShape drawing.Shapes |> List.choose (fun shape -> (styleOf shape).MarkId)

/// The style of the shape a mark is.
let private styleOfMark (mark: string) (drawing: DrawingSpec) : DrawStyle =
    everyShape drawing.Shapes
    |> List.map styleOf
    |> List.find (fun style -> style.MarkId = Some mark)

/// Everything a reader is given of a chart, as text.
let private everything (case: Case) : string =
    markFilesOf case
    |> List.filter (fun (suffix, _) -> suffix <> ".input.json")
    |> List.map snd
    |> String.concat "\n"

[<Tests>]
let markTests =
    testList
        "Chart lowering — what boxes, spans, tiles and flows promise (Phase 3130)"
        [ test "every mark is drawn once, read once, and in the same words" {
              for case in cases do
                  let drawing = lowered case

                  match marksOf case with
                  | None -> Expect.isTrue (isRefused case) case.Name
                  | Some marks ->
                      let ids = marks |> Array.map _.MarkId |> Array.toList
                      Expect.equal (List.sort ids) (List.sort (markIds drawing)) case.Name
                      Expect.equal (List.distinct ids) ids (case.Name + ": one of each")

                      for mark in marks do
                          let tip = wordsOf (styleOfMark mark.MarkId drawing).Tip

                          for _, words in mark.Lines do
                              Expect.stringContains tip words (case.Name + ": " + mark.MarkId)

                          Expect.isTrue
                              (mark.X0 >= 0.0
                               && mark.Y0 >= 0.0
                               && mark.X1 <= 640.0
                               && mark.Y1 <= 400.0
                               && mark.X1 > mark.X0
                               && mark.Y1 > mark.Y0)
                              (case.Name + ": on the canvas, and with a size")
          }

          test "a mark leads back to a row it was drawn from" {
              for case in cases |> List.filter (isRefused >> not) do
                  let rows = rowsOf case

                  for mark in marksOf case |> Option.defaultValue [||] do
                      // A node is several rows' and leads to none of them.
                      if case.Spec.Kind <> ChartKind.Sankey || mark.Ribbon.IsSome then
                          match Charts.rowOfMarkId case.Spec rows mark.MarkId with
                          | None -> failtestf "%s: no row for %s" case.Name mark.MarkId
                          | Some row ->
                              if case.Spec.Kind <> ChartKind.Sankey then
                                  Expect.equal
                                      (BindingResolver.projectRowFieldString row case.Spec.XField)
                                      mark.Title
                                      case.Name
          }

          test "a point on a mark finds it, and one far from all of them finds none" {
              for case in cases |> List.filter (isRefused >> not) do
                  let marks = marksOf case |> Option.defaultValue [||]

                  marks
                  |> Array.iteri (fun i mark ->
                      let x, y =
                          (mark.X0 + mark.X1) / 2.0,
                          (match mark.Ribbon with
                           | Some ribbon -> (ribbon.FromY + ribbon.IntoY + ribbon.Thickness) / 2.0
                           | None -> (mark.Y0 + mark.Y1) / 2.0)

                      match markAt marks x y with
                      | None -> failtestf "%s: nothing at %s" case.Name mark.MarkId
                      | Some found ->
                          // One under another gives way to the smaller.
                          Expect.isTrue
                              (found = i
                               || marks.[found].X0 <= x + MarkReach && marks.[found].X1 >= x - MarkReach)
                              case.Name)

                  Expect.isNone (markAt marks -500.0 -500.0) case.Name
          }

          test "nothing a reader is given depends on a withheld value" {
              let guessed =
                  cases
                  |> List.filter (fun case -> case.Spec.WithheldField.IsSome && not (isRefused case))

              Expect.equal guessed.Length 5 "each kind has its case"

              for case in guessed do
                  let off = List.findIndex ((=) "off") case.Columns

                  let keys =
                      Set.ofList (
                          [ case.Spec.XField; "off"; "fact" ]
                          @ Option.toList case.Spec.GroupField
                          @ (if case.Spec.Kind = ChartKind.Sankey then [ "to" ] else [])
                      )

                  let other =
                      { case with
                          Rows =
                              case.Rows
                              |> List.map (fun cells ->
                                  if cells.[off] <> flag true then
                                      cells
                                  else
                                      List.zip case.Columns cells
                                      |> List.map (fun (column, cell) ->
                                          if keys.Contains column then
                                              cell
                                          else
                                              match cell with
                                              | Some(JFloat v) -> n (v * 3.0 + 1.0)
                                              | Some(JStr _) -> t "2031-07-04"
                                              | cell -> cell)) }

                  Expect.notEqual (inputJson other) (inputJson case) "the rows differ"
                  Expect.equal (everything other) (everything case) case.Name
          }

          test "what is withheld is said, and is part of no total" {
              let words name =
                  wordsOf (lowered (find name)).Description

              Expect.stringContains (words "tree-withheld") "Total shown 5" "a treemap"
              Expect.stringContains (words "tree-withheld") "1 value withheld" "a treemap"
              Expect.stringContains (words "flow-withheld") "Total shown 20" "a flow diagram"
              Expect.stringContains (words "flow-withheld") "1 flow withheld" "a flow diagram"
              // The node it meets does not balance for want of it, and is not said to.
              Expect.isFalse ((words "flow-withheld").Contains "takes in") "a flow diagram"
              Expect.stringContains (words "range-withheld") "2 values withheld" "a range bar"
              Expect.stringContains (words "box-withheld") "2 values withheld" "a box plot"
          }

          test "a mark names its fact, and a ribbon of two rows neither of theirs" {
              let factOf name mark =
                  (styleOfMark mark (lowered (find name))).FactId

              Expect.equal (factOf "box-withheld" "mid|North") (Some "f-1") "a box"
              Expect.equal (factOf "box-withheld" "beyond|West|19") (Some "f-6") "an outlier"
              Expect.equal (factOf "range-withheld" "from|A|2026-01-05|2026-01-20") (Some "f-1") "a span"
              Expect.equal (factOf "tree-withheld" "sales|B|three") (Some "f-3") "a tile"
              Expect.equal (factOf "flow-withheld" "amount|M|X") (Some "f-3") "a ribbon"
              Expect.equal (factOf "flow-doubled" "amount|A|B") None "a ribbon of two rows"
              Expect.equal (factOf "box-withheld" "mid|South") None "a withheld one"
          }

          test "a node that does not balance is drawn at the greater, and said" {
              let words = wordsOf (lowered (find "flow")).Description
              Expect.isFalse (words.Contains "takes in") "each of these balances"

              let rows: Row list =
                  [ for a, b, v in [ "A", "M", 10.0; "M", "X", 12.0; "M", "N", 1.0; "N", "Y", 3.0 ] ->
                        Map [ "from", box a; "to", box b; "amount", box v ] ]

              let drawing = Charts.lower flow rows
              Expect.stringContains (wordsOf drawing.Description) "M takes in 10 and gives out 13, and 1 more" "said"

              let tall =
                  everyShape drawing.Shapes
                  |> List.choose (fun shape ->
                      match shape with
                      | Shape.Rectangle(_, _, _, h, _, { MarkId = Some id }) -> Some(id, h)
                      | _ -> None)
                  |> Map.ofList

              Expect.floatClose Accuracy.low (tall.["from|M"] / tall.["from|A"]) 1.3 "at the greater"
          }

          test "a chart refused for its values still has its table, and one too large has none" {
              for case in cases |> List.filter isRefused do
                  Expect.isError (diagnosed case) case.Name
                  Expect.isSome (Charts.tableModel case.Spec (rowsOf case)) case.Name

              let limits = { limits with MaxPointsPerSeries = 3 }
              let case = find "flow"
              Expect.isNone ((Charts.stageWith limits case.Spec (rowsOf case)).Table) "rows past the cap"
          }

          test "a box needs all five numbers in order, and may stand on a logarithm" {
              Expect.isOk (diagnosed (find "box-log")) "admitted"
              Expect.isOk (diagnosed (find "box-one-value")) "five that are equal are in order"
          }

          test "a tile or a ribbon too small to see is still there" {
              for mark in marksOf (find "tree-tiny") |> Option.defaultValue [||] do
                  Expect.isTrue (mark.X1 - mark.X0 >= 0.999 && mark.Y1 - mark.Y0 >= 0.999) mark.MarkId

              for mark in marksOf (find "flow-tiny") |> Option.defaultValue [||] do
                  match mark.Ribbon with
                  | Some ribbon -> Expect.isGreaterThanOrEqual ribbon.Thickness 1.0 mark.MarkId
                  | None -> Expect.isTrue (mark.Y1 - mark.Y0 >= 0.999) mark.MarkId
          }

          test "a thousand flows and ten thousand spans are laid out while a reader waits" {
              let manyFlows: Row list =
                  [ for i in 0..499 do
                        yield sprintf "s%d" (i % 60), sprintf "m%d" (i % 41), i
                        yield sprintf "m%d" (i % 41), sprintf "t%d" (i % 60), i ]
                  |> List.map (fun (from, into, i) ->
                      Map [ "from", box from; "to", box into; "amount", box (float (1 + i * 31 % 97)) ])

              let manySpans: Row list =
                  [ for i in 0..9999 ->
                        Map
                            [ "task", box (sprintf "lane %d" (i % 200))
                              "from", box (float i)
                              "to", box (float (i + i % 60)) ] ]

              let timed (what: string) (spec: ChartSpec<obj>) (rows: Row list) =
                  Charts.lower spec rows |> ignore
                  let clock = Diagnostics.Stopwatch.StartNew()
                  let drawing = Charts.lower spec rows
                  let ms = clock.Elapsed.TotalMilliseconds
                  printfn "chart-marks benchmark: %s lowered in %.0f ms, %d shapes" what ms drawing.Shapes.Length
                  Expect.isGreaterThan drawing.Shapes.Length 500 "drawn, not refused"
                  Expect.isLessThan ms 5000.0 what

              timed "1,000 flows" flow manyFlows

              timed "10,000 spans" spans manySpans
          } ]

// ── What the validator says ──────────────────────────────────────────────────

/// What is refused of a chart, each by its code.
let private refusedOf (spec: ChartSpec<obj>) : (string * string) list =
    match PreEmitValidate.validate (Fuaran.chart "c" spec) with
    | Ok() -> []
    | Error defects ->
        [ for defect in defects do
              match PreEmitValidate.describe defect with
              | code, Severity.Error, message -> yield code, message
              | _ -> () ]

/// The same chart over rows the validator can read.
let private over (case: Case) : ChartSpec<obj> =
    { case.Spec with
        Source = Binding.Static(Some(Seq.ofList (rowsOf case))) }

let private line = Fuaran.movableLine "Target" "target" (0.0, 60.0) 25.0

/// Every member a chart may declare beside its columns, and the kinds of the four that
/// read it.
let private members: (string * (ChartSpec<obj> -> ChartSpec<obj>) * ChartKind list) list =
    let four =
        [ ChartKind.BoxPlot; ChartKind.RangeBar; ChartKind.Treemap; ChartKind.Sankey ]

    let axes = [ ChartKind.BoxPlot; ChartKind.RangeBar ]

    [ "title", (fun c -> { c with Title = lit "T" }), four
      "subtitle", (fun c -> { c with Subtitle = lit "T" }), four
      "withheldField", (fun c -> { c with WithheldField = Some "off" }), four
      "factField", (fun c -> { c with FactField = Some "fact" }), four
      "valueFormat",
      (fun c ->
          { c with
              ValueFormat = Some(Format.Percent None) }),
      four
      "exportable", (fun c -> { c with Exportable = true }), four
      "xTitle", (fun c -> { c with XTitle = lit "T" }), axes
      "yTitle", (fun c -> { c with YTitle = lit "T" }), axes
      "orientation", across, axes
      "yScale", scaled ChartYScale.FitData, axes
      "yScale log", scaled ChartYScale.Log10, axes
      "sortBy",
      (fun c ->
          { c with
              SortBy =
                  Some
                      { Field = "a"
                        Direction = SortDirection.Asc } }),
      axes
      "outlierField", (fun c -> { c with OutlierField = Some "o" }), [ ChartKind.BoxPlot ]
      "groupField", (fun c -> { c with GroupField = Some "g" }), [ ChartKind.Treemap ]
      "dataLabels",
      (fun c ->
          { c with
              DataLabels = Some ChartDataLabels.Ends }),
      [ ChartKind.Treemap; ChartKind.Sankey ]
      "yScale dates", scaled ChartYScale.Temporal, [ ChartKind.RangeBar ]
      "yScale instants", scaled ChartYScale.Instant, [ ChartKind.RangeBar ]
      "stacked", (fun c -> { c with Stacked = true }), []
      "normalized",
      (fun c ->
          { c with
              Stacked = true
              Normalized = true }),
      []
      "xScale",
      (fun c ->
          { c with
              XScale = Some ChartXScale.Temporal }),
      []
      "legendPosition",
      (fun c ->
          { c with
              LegendPosition = Some ChartLegendPosition.Right }),
      []
      "ends legend",
      (fun c ->
          { c with
              LegendPosition = Some ChartLegendPosition.EndsWithSeries }),
      []
      "annotations",
      (fun c ->
          { c with
              Annotations = Some [ ChartAnnotation.ReferenceLine(1.0, None) ] }),
      []
      "facetField", (fun c -> { c with FacetField = Some "f" }), []
      "sizeField", (fun c -> { c with SizeField = Some "s" }), []
      "pathField", (fun c -> { c with PathField = Some "p" }), []
      "binEndField", (fun c -> { c with BinEndField = Some "b" }), []
      "interval",
      (fun c ->
          { c with
              Interval = Some { Low = "l"; High = "h" } }),
      []
      "curve",
      (fun c ->
          { c with
              Curve = Some CurveMethod.MonotoneCubic }),
      []
      "markers", (fun c -> { c with Markers = true }), []
      "innerRadius", (fun c -> { c with InnerRadius = Some 0.5 }), []
      "centreLabel", (fun c -> { c with CentreLabel = lit "T" }), []
      "y2Format",
      (fun c ->
          { c with
              Y2Format = Some(Format.Percent None) }),
      []
      "viewportStateKey", (fun c -> { c with ViewportStateKey = Some "win" }), []
      "brushStateKey", (fun c -> { c with BrushStateKey = Some "sel" }), []
      "showNavigator",
      (fun c ->
          { c with
              ViewportStateKey = Some "win"
              ShowNavigator = true }),
      []
      "handles", (fun c -> { c with Handles = [ line ] }), []
      "y2Title", (fun c -> { c with Y2Title = lit "T" }), []
      "y2Scale",
      (fun c ->
          { c with
              Y2Scale = Some ChartYScale.FitData }),
      []
      "series",
      (fun c ->
          { c with
              YFields = []
              Series = Some [ Defaults.chartSeries "a" ] }),
      [] ]

[<Tests>]
let refusalTests =
    testList
        "Chart kinds — what boxes, spans, tiles and flows refuse (Phase 3130)"
        [ test "each kind reads the members it says it reads and refuses every other by name" {
              for spec in [ boxes; spans; flat; flow ] do
                  let plain = { spec with OutlierField = None }
                  Expect.isEmpty (refusedOf plain) (sprintf "%A alone" spec.Kind)

                  for name, change, readBy in members do
                      let found = refusedOf (change plain)

                      if List.contains spec.Kind readBy then
                          Expect.isEmpty found (sprintf "%A reads %s" spec.Kind name)
                      else
                          Expect.isNonEmpty found (sprintf "%A does not read %s" spec.Kind name)

                          let kind = sprintf "%A" spec.Kind

                          Expect.exists
                              found
                              (fun (_, message) ->
                                  message.Contains kind
                                  || message.ToLowerInvariant().Contains((name.Split ' ').[0].ToLowerInvariant()))
                              (sprintf "%s on %s: %A" name kind found)
          }

          test "a member only one of the four reads is refused on every older kind" {
              for kind in
                  [ ChartKind.Bar
                    ChartKind.Line
                    ChartKind.Pie
                    ChartKind.Heatmap
                    ChartKind.Histogram ] do
                  let spec =
                      chart kind "x" (if kind = ChartKind.Heatmap then [ "a"; "b" ] else [ "a" ])

                  let spec =
                      if kind = ChartKind.Histogram then
                          { spec with BinEndField = Some "to" }
                      else
                          spec

                  Expect.isEmpty (refusedOf spec) (sprintf "%A alone" kind)

                  for name in [ "outlierField"; "groupField"; "yScale dates"; "yScale instants" ] do
                      let _, change, _ = members |> List.find (fun (n, _, _) -> n = name)
                      Expect.isNonEmpty (refusedOf (change spec)) (sprintf "%s on %A" name kind)
          }

          test "FUARAN218: what a drawing would refuse of rows that can be read is refused before it, in the same words" {
              for case in cases do
                  let code = "FUARAN218"
                  let found = refusedOf (over case) |> List.filter (fun (c, _) -> c = code)

                  match diagnosed case with
                  | Error(Charts.ChartRefusal.MarkShape problem) ->
                      match found with
                      | [ _, message ] -> Expect.stringContains message problem case.Name
                      | found -> failtestf "%s: %A" case.Name found
                  | _ -> Expect.isEmpty found case.Name
          }

          test "a chart over a query is refused for the columns it names, and its rows at the drawing" {
              Expect.isNonEmpty (refusedOf (chart ChartKind.Sankey "from" [ "to" ])) "one column short"
              Expect.isNonEmpty (refusedOf (chart ChartKind.Treemap "a" [])) "and never read off the rows"
              Expect.isEmpty (refusedOf (find "flow-circle-refused").Spec) "a circle is in the rows"
          }

          test "a chart that states its series is refused for those, whatever columns it names, and never read by none" {
              for case in cases do
                  let spec =
                      { (over case) with
                          YFields = []
                          Series = Some [ Defaults.chartSeries "a" ] }

                  let found = refusedOf spec
                  Expect.isNonEmpty found case.Name
                  Expect.isFalse (found |> List.exists (fun (code, _) -> code = "FUARAN218")) case.Name

                  match diagnosed { case with Spec = spec } with
                  | Error(Charts.ChartRefusal.MarkShape problem) ->
                      Expect.stringContains problem "names 0 value columns" case.Name
                  | drawn -> failtestf "%s: %A" case.Name drawn
          }

          test "dates are written by their axis, so a value format is refused with them" {
              let found =
                  refusedOf
                      { dated with
                          ValueFormat = Some(Format.Percent None) }

              Expect.exists
                  found
                  (fun (code, message) -> code = "FUARAN218" && message.Contains "valueFormat")
                  "refused"
          } ]

[<Tests>]
let readerTests =
    testList
        "Chart kinds — reading boxes, spans, tiles and flows (Phase 3130)"
        [ test "either pair of arrows walks the marks, and stops at their ends" {
              let from at key = markStep 3 at key
              Expect.equal (from None "ArrowRight") (Some(ChartMarkStep.Read 0)) "in at the first"
              Expect.equal (from None "ArrowUp") (Some(ChartMarkStep.Read 2)) "or at the last"
              Expect.equal (from (Some 1) "ArrowDown") (Some(ChartMarkStep.Read 2)) "on"
              Expect.equal (from (Some 1) "ArrowLeft") (Some(ChartMarkStep.Read 0)) "back"
              Expect.equal (from (Some 2) "ArrowRight") (Some(ChartMarkStep.Read 2)) "no further"
              Expect.equal (from (Some 2) "Home") (Some(ChartMarkStep.Read 0)) "home"
              Expect.equal (from (Some 0) "End") (Some(ChartMarkStep.Read 2)) "end"
              Expect.equal (from (Some 0) "Enter") (Some ChartMarkStep.Click) "chosen"
              Expect.equal (from None "Enter") None "nothing to choose"
              Expect.equal (from None "Escape") None "an Escape with nothing open is the page's"
              Expect.equal (from (Some 0) "Tab") None "Tab leaves"
              Expect.equal (markStep 0 None "End") None "a chart of no marks has no steps"
          }

          test "a mark says its name, its lines and its place" {
              let marks = marksOf (find "flow") |> Option.get
              Expect.stringEnds (markWords marks 0) (sprintf ". 1 of %d" marks.Length) "its place"
              Expect.stringStarts (markWords marks 0) (marks.[0].Title + ": ") "its name"

              for _, words in marks.[0].Lines do
                  Expect.stringContains (markWords marks 0) words "and each line"
          }

          test "a file holds the columns the chart reads, and a withheld row's names without its values" {
              let recordsOf (case: Case) =
                  let rows = List.ofSeq (rowsOf case)

                  GridExport.chartRecords
                      case.Spec
                      (Charts.tableModel case.Spec rows)
                      (Charts.sortedRows case.Spec rows)

              for case in cases do
                  match recordsOf case with
                  | None -> Expect.isTrue (case.Rows |> Seq.isEmpty || isRefused case) case.Name
                  | Some(header, records) ->
                      Expect.equal header (ChartMarks.namesOf case.Spec @ ChartMarks.valuesOf case.Spec) case.Name
                      Expect.equal records.Length (Seq.length case.Rows) case.Name

                      match case.Spec.WithheldField with
                      | None -> ()
                      | Some field ->
                          let names = (ChartMarks.namesOf case.Spec).Length

                          let withheld =
                              records
                              |> List.filter (fun record -> List.contains GridExport.withheldValue record)

                          Expect.hasLength
                              withheld
                              (rowsOf case
                               |> Seq.filter (fun row -> HostPrelude.RowProjection.string_ row field = "true")
                               |> Seq.length)
                              case.Name

                          for record in withheld do
                              let named, values = List.splitAt names record
                              Expect.allEqual values GridExport.withheldValue case.Name
                              Expect.isFalse (List.contains GridExport.withheldValue named) case.Name
          } ]
