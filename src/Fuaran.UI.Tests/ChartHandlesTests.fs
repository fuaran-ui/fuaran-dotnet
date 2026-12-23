module Fuaran.UI.Tests.ChartHandlesTests

#nowarn "3261" // `box` is legitimately nullable here.

// ============================================================================
//  Phase 3129 (D94) — the values a reader drags on a chart: what a handle draws and
//  where it stands, what state holds under its key, and the two directions of the scale
//  between a value and a place.
//
//  `wire-format-fixtures/chart-lowering/handles/` pins it for every host that lowers a
//  chart. A case's input holds the chart and its rows, as `forms/` holds them, and what
//  state holds each time it is drawn (`holds`); what is expected of each is the drawing,
//  the data table and each handle's value, in state's own spelling and in words. A host
//  that draws no state certifies the first, `rest`, alone.
//  `chart-lowering/handle-scales/` pins the arithmetic under a drag.
// ============================================================================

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

let private stepping (step: float) (handle: ChartHandle) = { handle with Step = Some step }

type private Held =
    { Case: Case
      Holds: (string * (string * JVal) list) list }

let private held name spec columns rows holds =
    { Case =
        { Name = name
          Spec = spec
          Columns = columns
          Rows = rows }
      Holds = ("rest", []) :: holds }

let private words (s: string) : JVal = JStr s
let private number (v: float) : JVal = JFloat v

let private weekRows =
    [ [ t "Mon"; n 12.0; n 20.0 ]
      [ t "Tue"; n 30.0; n 24.0 ]
      [ t "Wed"; n 18.0; n 9.0 ]
      [ t "Thu"; n 41.0; n 33.0 ] ]

let private latencyRows =
    [ [ t "p50"; n 12.0 ]
      [ t "p90"; n 85.0 ]
      [ t "p99"; n 640.0 ]
      [ t "max"; n 4200.0 ] ]

let private dayRows =
    [ [ t "2026-01-05"; n 40.0 ]
      [ t "2026-01-19"; n 52.0 ]
      [ t "2026-02-02"; n 47.0 ]
      [ t "2026-02-23"; n 66.0 ]
      [ t "2026-03-16"; n 71.0 ] ]

let private hourRows =
    [ [ t "2026-04-01T08:00Z"; n 0.2 ]
      [ t "2026-04-01T09:30Z"; n 0.55 ]
      [ t "2026-04-01T11:00Z"; n 0.8 ]
      [ t "2026-04-01T14:15Z"; n 0.35 ] ]

let private regionRows =
    [ [ t "North"; n 42.0; n 38.0; n 47.0; t "f-1" ]
      [ t "South"; n 31.0; n 25.0; n 36.0; t "f-2" ]
      [ t "West"; n 58.0; n 52.0; n 61.0; t "f-3" ] ]

let private byValue: ChartSort =
    { Field = "actual"
      Direction = Fuaran.UI.Generated.SortDirection.Desc }

let private seriesOf field : ChartSeriesSpec =
    { Field = field
      Label = None
      Kind = None
      Axis = None
      StackGroup = None
      Interval = None
      Role = None
      FactField = None }

let private cases: Held list =
    [ held
          "threshold"
          { chart ChartKind.Bar "day" [ "north"; "south" ] with
              Handles = [ Fuaran.movableLine "Target" "target" (0.0, 60.0) 25.0 |> stepping 5.0 ] }
          [ "day"; "north"; "south" ]
          weekRows
          [ "moved", [ "target", number 45.0 ]
            "end", [ "target", number 60.0 ]
            "beyond", [ "target", number 900.0 ] ]
      // At the top of its axis from the first drawing on, where nothing fits above the line.
      held
          "end-at-rest"
          { chart ChartKind.Line "day" [ "north" ] with
              Handles = [ Fuaran.movableLine "Ceiling" "ceiling" (0.0, 50.0) 50.0 ] }
          [ "day"; "north"; "south" ]
          weekRows
          [ "moved", [ "ceiling", number 20.0 ] ]
      held
          "log"
          { chart ChartKind.Line "quantile" [ "ms" ] with
              YScale = Some ChartYScale.Log10
              Handles =
                  [ Fuaran.movableLine "Budget" "budget" (1.0, 10000.0) 200.0
                    Fuaran.movablePoint "p99" "p99" (100.0, 5000.0) "ms" "p99" ] }
          [ "quantile"; "ms" ]
          latencyRows
          [ "moved", [ "budget", number 1000.0; "p99", number 320.0 ]
            // A slider that starts at zero holds a value the axis has no place for.
            "zero", [ "budget", JInt 0; "p99", JInt 0 ] ]
      held
          "symlog"
          { chart ChartKind.Bar "book" [ "pnl" ] with
              YScale = Some(ChartYScale.SymLog 100.0)
              Handles = [ Fuaran.movableLine "Stop" "stop" (-10000.0, 0.0) -500.0 ] }
          [ "book"; "pnl" ]
          [ [ t "Rates"; n 4200.0 ]; [ t "Credit"; n -730.0 ]; [ t "FX"; n 60.0 ] ]
          [ "moved", [ "stop", number -2000.0 ]; "inside", [ "stop", number -40.0 ] ]
      held
          "day-marker"
          { chart ChartKind.Line "on" [ "orders" ] with
              XScale = Some ChartXScale.Temporal
              ViewportStateKey = Some "days"
              Handles = [ Fuaran.movableMarker "Launch" "launch" ("2026-01-01", "2026-04-15") "2026-02-10" ] }
          [ "on"; "orders" ]
          dayRows
          [ "moved", [ "launch", words "2026-03-01" ]
            "zoomed",
            [ "days", JObj [ "from", JStr "2026-01-19"; "to", JStr "2026-02-23" ]
              "launch", words "2026-02-16" ]
            "outside",
            [ "days", JObj [ "from", JStr "2026-01-19"; "to", JStr "2026-02-23" ]
              "launch", words "2026-03-20" ] ]
      held
          "instant-marker"
          { chart ChartKind.Area "at" [ "load" ] with
              XScale = Some ChartXScale.Instant
              ValueFormat = Some(Format.Percent None)
              Handles =
                  [ Fuaran.movableMarker
                        "Cut-over"
                        "cutover"
                        ("2026-04-01T08:00Z", "2026-04-01T16:00Z")
                        "2026-04-01T12:00Z"
                    |> stepping 900.0 ] }
          [ "at"; "load" ]
          hourRows
          [ "moved", [ "cutover", words "2026-04-01T09:45Z" ] ]
      held
          "bar-cap"
          { chart ChartKind.Bar "region" [ "actual" ] with
              Interval = Some { Low = "low"; High = "high" }
              FactField = Some "fact"
              SortBy = Some byValue
              DataLabels = Some ChartDataLabels.Ends
              Handles =
                  [ Fuaran.movablePoint "South, this quarter" "south" (0.0, 80.0) "actual" "South"
                    |> stepping 1.0 ] }
          [ "region"; "actual"; "low"; "high"; "fact" ]
          regionRows
          // Above every other bar, which would sort it first.
          [ "moved", [ "south", number 70.0 ] ]
      // Two rows of one x, drawn in the other order. The handle is the first row's. The
      // stated line is at the top of the axis, and keeps its own rule: no label there.
      held
          "repeated"
          { chart ChartKind.Bar "region" [ "actual" ] with
              SortBy = Some byValue
              Annotations = Some [ ChartAnnotation.ReferenceLine(80.0, Some(TextSource.Literal "Record")) ]
              Handles = [ Fuaran.movablePoint "South, first count" "south" (0.0, 80.0) "actual" "South" ] }
          [ "region"; "actual"; "count" ]
          [ [ t "South"; n 31.0; n 1.0 ]
            [ t "North"; n 42.0; n 1.0 ]
            [ t "South"; n 58.0; n 2.0 ] ]
          [ "moved", [ "south", number 70.0 ] ]
      held
          "horizontal"
          { chart ChartKind.Bar "region" [ "actual" ] with
              Orientation = Orientation.Horizontal
              Handles =
                  [ Fuaran.movableLine "Floor" "floor" (0.0, 75.0) 30.0
                    Fuaran.movablePoint "West" "west" (0.0, 75.0) "actual" "West" ] }
          [ "region"; "actual"; "low"; "high"; "fact" ]
          regionRows
          [ "moved", [ "floor", number 45.5; "west", number 20.0 ] ]
      held
          "forecast"
          { chart ChartKind.Bar "day" [] with
              Series =
                  Some
                      [ seriesOf "orders"
                        { seriesOf "rate" with
                            Kind = Some ChartSeriesKind.Line
                            Axis = Some ChartSeriesAxis.Secondary
                            Role = Some ChartSeriesRole.Forecast
                            Interval = Some { Low = "worst"; High = "best" }
                            FactField = Some "source" } ]
              Handles =
                  [ Fuaran.movablePoint "Thursday's rate" "thu" (0.0, 1.0) "rate" "Thu"
                    |> stepping 0.05 ] }
          [ "day"; "orders"; "rate"; "worst"; "best"; "source" ]
          [ [ t "Mon"; n 120.0; n 0.31; n 0.3; n 0.33; t "s-33" ]
            [ t "Tue"; n 180.0; n 0.35; n 0.31; n 0.4; t "s-4" ]
            [ t "Wed"; n 160.0; n 0.42; n 0.36; n 0.5; t "s-5" ]
            [ t "Thu"; n 210.0; n 0.5; n 0.4; n 0.62; t "s-62" ] ]
          [ "moved", [ "thu", number 0.85 ] ]
      held
          "scatter"
          { chart ChartKind.Scatter "price" [ "volume" ] with
              Handles =
                  [ Fuaran.movableLineX "Ceiling price" "ceiling" (0.0, 60.0) 35.0 |> stepping 2.5
                    Fuaran.movablePoint "The outlier" "outlier" (0.0, 400.0) "volume" "40" ] }
          [ "price"; "volume" ]
          [ [ n 10.0; n 300.0 ]
            [ n 22.5; n 240.0 ]
            [ n 40.0; n 90.0 ]
            [ n 55.0; n 110.0 ] ]
          [ "moved", [ "ceiling", number 47.5; "outlier", number 200.0 ] ]
      held
          "bins"
          { chart ChartKind.Histogram "from" [ "people" ] with
              BinEndField = Some "to"
              Handles = [ Fuaran.movableLineX "Cut" "cut" (0.0, 50.0) 25.0 |> stepping 1.0 ] }
          [ "from"; "to"; "people" ]
          [ [ n 0.0; n 10.0; n 4.0 ]
            [ n 10.0; n 20.0; n 9.0 ]
            [ n 20.0; n 30.0; n 6.0 ]
            [ n 40.0; n 50.0; n 2.0 ] ]
          [ "moved", [ "cut", number 12.0 ] ]
      held
          "not-drawn"
          // A withheld row, a row with no value, and a series the chart does not have.
          { chart ChartKind.Bar "day" [ "north"; "south" ] with
              WithheldField = Some "off"
              Handles =
                  [ Fuaran.movablePoint "Tuesday" "tue" (0.0, 60.0) "north" "Tue"
                    Fuaran.movablePoint "Wednesday" "wed" (0.0, 60.0) "south" "Wed"
                    Fuaran.movablePoint "Nowhere" "nowhere" (0.0, 60.0) "east" "Mon" ] }
          [ "day"; "north"; "south"; "off" ]
          [ [ t "Mon"; n 12.0; n 20.0; flag false ]
            [ t "Tue"; n 30.0; n 24.0; flag true ]
            [ t "Wed"; n 18.0; none; flag false ] ]
          [ "moved", [ "tue", number 5.0; "wed", number 15.0; "nowhere", number 1.0 ] ] ]

let private sourcesOf (state: (string * JVal) list) : BindingResolver.BindingSources =
    { BindingResolver.empty with
        State = state |> List.map (fun (key, value) -> key, box value) |> Map.ofList }

let private style = Charts.ChartStyle.defaults

let private staged (case: Case) = Charts.stage case.Spec (rowsOf case)

let private viewOf (case: Case) state =
    Charts.viewInState (sourcesOf state) case.Spec

let private drawnIn (case: Case) (view: ChartView) : DrawingSpec =
    match (staged case).LowerView(view, style) with
    | Ok drawing -> drawing
    | Error e -> failtestf "%s: %A" case.Name e

let private drawn (case: Case) state = drawnIn case (viewOf case state)

let private write (value: JVal) =
    Canonical.write Rendering.CrossHost value

let private indexOf (h: DrawingHandle) =
    int (h.Id.Substring(h.Id.LastIndexOf '-' + 1))

/// Each handle drawn, as a client offers it: where it stands, its value in state's own
/// spelling, and its value in the axis's words.
let private handlesJson (case: Case) state : JVal =
    let view = viewOf case state
    let drawing = drawnIn case view
    let readout = (staged case).Readout(view, style) |> Option.get

    let read =
        DrawingHandlesModel.readHeld drawing.Handles (fun key ->
            state |> List.tryFind (fst >> (=) key) |> Option.map snd)

    JArr
        [ for h in drawing.Handles ->
              let x, y = DrawingHandlesModel.resolveCoords drawing.ViewBox read h
              let nowX, nowY = DrawingHandlesModel.resolveValues drawing.ViewBox read h

              let key, now =
                  if h.XStateKey.IsSome then
                      h.XStateKey.Value, nowX
                  else
                      h.YStateKey.Value, nowY

              JObj
                  [ "at", JArr [ JFloat(Math.Round(x, 3)); JFloat(Math.Round(y, 3)) ]
                    "holds", DrawingHandlesModel.toHeld drawing.Handles [ key, now ] |> List.head |> snd
                    "id", JStr h.Id
                    "words", JStr(readout.HandleWords (indexOf h) now) ] ]

let private filesOf (holdsOf: Map<string, (string * (string * JVal) list) list>) (case: Case) =
    let holds = holdsOf.[case.Name]
    let input = inputJson case

    [ ".input.json",
      "{\"data\":"
      + input.Substring(8, input.IndexOf(",\"node\":") - 8)
      + ",\"holds\":"
      + write (JArr [ for name, state in holds -> JObj [ "name", JStr name; "state", JObj state ] ])
      + input.Substring(input.IndexOf ",\"node\":")
      ".expected.json",
      "{"
      + String.concat
          ","
          [ for name, state in holds ->
                sprintf
                    "%s:{\"drawing\":%s,\"handles\":%s,\"table\":%s}"
                    (write (JStr name))
                    (drawingJson case.Name (drawn case state))
                    (write (handlesJson case state))
                    (ChartTableTests.tableJson ((staged case).TableOf(viewOf case state))) ]
      + "}" ]

[<Tests>]
let handleFixtureTests =
    let holdsOf = cases |> List.map (fun s -> s.Case.Name, s.Holds) |> Map.ofList

    testList
        "Chart handles — the family (Phase 3129)"
        (fixtureTests "handles" (filesOf holdsOf) (cases |> List.map _.Case))

let private caseOf (name: string) : Case =
    cases |> List.find (fun s -> s.Case.Name = name) |> _.Case

let private holdsOf (name: string) (hold: string) =
    cases
    |> List.find (fun s -> s.Case.Name = name)
    |> _.Holds
    |> List.find (fst >> (=) hold)
    |> snd

let private bare (case: Case) =
    { case with
        Spec = { case.Spec with Handles = [] } }

[<Tests>]
let loweringTests =
    testList
        "Chart handles — what a chart draws (Phase 3129)"
        [ test "a chart without handles says nothing of them" {
              for s in cases do
                  let drawing = lowered (bare s.Case)
                  Expect.isEmpty drawing.Handles s.Case.Name
                  Expect.isFalse ((drawingJson "c" drawing).Contains "handles") s.Case.Name
          }

          test "each handle stands on the mark it moves" {
              let threshold = drawn (caseOf "threshold") (holdsOf "threshold" "moved")

              let lineAt =
                  threshold.Shapes
                  |> List.pick (fun shape ->
                      match shape with
                      | Shape.Line(_, y1, _, y2, s) when s.MarkId = Some "annotation|reference|0" -> Some(y1, y2)
                      | _ -> None)

              let read = Map.ofList [ "target", 45.0 ]

              let _, y =
                  DrawingHandlesModel.resolveCoords
                      threshold.ViewBox
                      (fun key -> Map.tryFind key read)
                      threshold.Handles.Head

              Expect.floatClose Accuracy.high y (fst lineAt) "on its line"

              let bar = caseOf "bar-cap"
              let moved = drawn bar (holdsOf "bar-cap" "moved")

              let top =
                  bars moved
                  |> List.pick (fun (mark, (_, y, _, _), _) -> if mark = "actual|South" then Some y else None)

              let x, y =
                  DrawingHandlesModel.resolveCoords moved.ViewBox (fun _ -> Some 70.0) moved.Handles.Head

              Expect.floatClose Accuracy.high y top "on its bar's cap"
              Expect.isTrue (x > 0.0) "over the bar"
          }

          test "the axis and the order of the rows stay where they are, wherever a handle is" {
              for s in cases do
                  // What does not depend on the held value: every label but the moved mark's own.
                  let scales state =
                      (drawn s.Case state).Handles
                      |> List.map (fun h -> h.XScale, h.YScale, h.XBounds, h.YBounds)

                  let rest = scales []

                  for name, state in s.Holds do
                      if not (List.exists (fst >> (=) "days") state) then
                          Expect.equal (scales state) rest (sprintf "%s, %s" s.Case.Name name)

              let order state =
                  bars (drawn (caseOf "bar-cap") state) |> List.map (fun (mark, _, _) -> mark)

              Expect.equal (order (holdsOf "bar-cap" "moved")) (order []) "sorted by what the rows hold"
          }

          test "the mark, its tooltip, its label, the readout and the table say one value" {
              let case = caseOf "bar-cap"
              let state = holdsOf "bar-cap" "moved"
              let view = viewOf case state
              let drawing = drawnIn case view

              let tip =
                  drawing.Shapes
                  |> List.pick (fun shape ->
                      let s = styleOf shape
                      if s.MarkId = Some "actual|South" then s.Tip else None)

              Expect.stringContains (wordsOf (Some tip)) "70" "tooltip"
              Expect.isFalse ((wordsOf (Some tip)).Contains "36") "no interval of the old value"
              Expect.contains (labelTexts drawing) "70" "data label"
              let readout = (staged case).Readout(view, style) |> Option.get

              Expect.contains
                  [ for k in 0 .. readout.Stops.Length - 1 do
                        for e in readout.Entries k -> e.Words ]
                  "70"
                  "readout"

              let table = (staged case).TableOf view |> Option.get
              Expect.exists table.Rows (List.contains "70") "table"

              let south =
                  (staged case).DrawnRowsOf view
                  |> List.find (fun r -> r.["region"] = box "South")

              Expect.equal south.["actual"] (box 70.0) "exported row"

              let clicked =
                  Charts.heldInRows view case.Spec (rowsOf case)
                  |> List.find (fun r -> r.["region"] = box "South")

              Expect.equal clicked.["actual"] (box 70.0) "the row a click publishes"

              Expect.isFalse (drawingJson "c" drawing |> fun json -> json.Contains "f-2") "no claim to a fact it is not"
          }

          test "of two rows with one x, one is moved: drawn, exported and clicked" {
              let case = caseOf "repeated"
              let view = viewOf case (holdsOf "repeated" "moved")
              let seen (row: Map<string, obj>) = row.["count"], row.["actual"]
              let moved = box 1.0, box 70.0

              let bars =
                  (drawnIn case view).Shapes
                  |> List.choose (function
                      | Shape.Rectangle(x, _, _, height, _, { MarkId = Some "actual|South" }) -> Some(x, height)
                      | _ -> None)

              Expect.equal (List.length bars) 2 "two bars"
              Expect.isGreaterThan (snd bars.[1]) (snd bars.[0]) "the second in drawing order is the first in the data"

              Expect.equal
                  ((staged case).DrawnRowsOf view
                   |> List.map seen
                   |> List.filter (fst >> (=) (box 1.0))
                   |> List.last)
                  moved
                  "exported"

              Expect.equal
                  (((staged case).TableOf view |> Option.get).Rows |> List.map (List.item 1))
                  [ "58"; "42"; "70" ]
                  "table"

              Expect.equal
                  (Charts.rowOfMarkId case.Spec (Charts.heldInRows view case.Spec (rowsOf case)) "actual|South"
                   |> Option.map seen)
                  (Some moved)
                  "clicked"
          }

          test "a handle's line keeps its name at the top of the axis, and a stated line does not" {
              let labels (spec: ChartSpec<obj>) =
                  (lowered
                      { caseOf "end-at-rest" with
                          Spec = spec })
                      .Shapes
                  |> List.choose (function
                      | Shape.Label(_, y, TextSource.Literal said, _) when said = "Ceiling" -> Some y
                      | _ -> None)

              let case = caseOf "end-at-rest"
              let line = (lowered case).Handles.Head

              let _, y =
                  DrawingHandlesModel.resolveCoords (lowered case).ViewBox (fun _ -> None) line

              Expect.isGreaterThan (labels case.Spec |> List.exactlyOne) y "below the line"

              let stated =
                  { case.Spec with
                      Handles = []
                      Annotations = Some [ ChartAnnotation.ReferenceLine(50.0, Some(TextSource.Literal "Ceiling")) ] }

              Expect.isEmpty (labels stated) "Phase 1490's rule"
          }

          test "nothing held, a null, and a value of another kind all rest the handle" {
              for name, key, junk in
                  [ "threshold", "target", [ JStr "abc"; JStr "45"; JBool true; JArr []; JObj [ "value", JFloat 4.0 ] ]
                    "log", "budget", [ JFloat 0.0; JFloat -3.0; JInt 0; JInt -3; JStr "" ]
                    "day-marker", "launch", [ JStr ""; JStr "soon"; JStr "2026-02-31"; JFloat 45.0 ]
                    "instant-marker", "cutover", [ JStr "later"; JFloat 1e12 ] ] do
                  let case = caseOf name
                  let rest = drawingJson "c" (drawn case [])

                  for held in junk do
                      Expect.equal (drawingJson "c" (drawn case [ key, held ])) rest (sprintf "%s: %A" name held)

                  let nothing =
                      { BindingResolver.empty with
                          State = Map.ofList [ key, null ] }

                  Expect.isEmpty (Charts.viewInState nothing case.Spec).Held (name + ": a null")
          }

          test "a value past an end is drawn at that end, and state is left alone" {
              let case = caseOf "threshold"
              let past = [ "target", JFloat 900.0 ]
              Expect.equal (viewOf case past).Held [ 0, 60.0 ] "drawn at the end"

              Expect.equal
                  (drawingJson "c" (drawn case past))
                  (drawingJson "c" (drawn case [ "target", JFloat 60.0 ]))
                  "the same picture"
          }

          test "no handle for what is not drawn, and nothing said of a withheld row" {
              let case = caseOf "not-drawn"
              let holds = holdsOf "not-drawn" "moved"
              let drawing = drawn case holds

              Expect.isEmpty drawing.Handles "a withheld row, a missing value, and a series there is not"

              let json = drawingJson "c" (drawn case []) + drawingJson "c" drawing

              for said in [ "Tuesday"; "Wednesday"; "tue\""; "wed\"" ] do
                  Expect.isFalse (json.Contains said) said

              Expect.equal
                  (Charts.heldInRows (viewOf case holds) case.Spec (rowsOf case)
                   |> List.map (Map.containsKey "south"))
                  [ true; true; false ]
                  "nor is a value made up for a row that has none"

              // Muted, and outside the window.
              let bar = caseOf "forecast"

              let muted =
                  drawnIn
                      bar
                      { ChartView.whole with
                          Muted = [ 1 ]
                          Held = [ 0, 0.85 ] }

              Expect.isEmpty muted.Handles "muted"
              Expect.isEmpty (drawn (caseOf "day-marker") (holdsOf "day-marker" "outside")).Handles "outside the window"
              Expect.isNonEmpty (drawn (caseOf "day-marker") (holdsOf "day-marker" "zoomed")).Handles "inside it"
          }

          test "no view gives a withheld value away" {
              let case = caseOf "not-drawn"

              let withTuesday north south =
                  { case with
                      Rows =
                          case.Rows
                          |> List.map (fun row ->
                              if row.Head = t "Tue" then
                                  [ t "Tue"; n north; n south; flag true ]
                              else
                                  row) }

              for state in [ []; holdsOf "not-drawn" "moved" ] do
                  Expect.equal
                      (drawingJson "c" (drawn (withTuesday 9000.0 -50.0) state))
                      (drawingJson "c" (drawn (withTuesday 1.0 2.0) state))
                      "one picture"
          }

          test "a handle of the compact layout is as wide to the touch" {
              for layout in [ Charts.ChartLayout.Wide; Charts.ChartLayout.Compact ] do
                  let style = Charts.ChartStyle.forLayout layout style
                  let case = caseOf "threshold"

                  match (staged case).LowerView(ChartView.whole, style) with
                  | Ok drawing ->
                      for h in drawing.Handles do
                          Expect.isGreaterThanOrEqual
                              (DrawingHandlesModel.effectiveHitRadius drawing.ViewBox h)
                              12.0
                              "a 24 unit target"
                  | Error e -> failtestf "%A" e
          } ]

// ── One key, several controls ───────────────────────────────────────────────

[<Tests>]
let sharedKeyTests =
    testList
        "Chart handles — one value, several controls (Phase 3129)"
        [ test "what a handle writes is what a slider and a filter read, and the other way about" {
              let case = caseOf "threshold"
              let handles = (drawn case []).Handles

              for value in [ 10.0; 45.0 ] do
                  // The handle's own write, exactly as it goes to state.
                  let written = DrawingHandlesModel.toHeld handles [ "target", value ]
                  let sources = sourcesOf written

                  match BindingResolver.resolveScalarFloat sources (Binding.State("target", None)) with
                  | BindingResolver.Resolved v -> Expect.equal v value "a slider's reading"
                  | other -> failtestf "%A" other

                  // And a plain float, as a host's own control may leave it.
                  let plain =
                      { BindingResolver.empty with
                          State = Map.ofList [ "target", box value ] }

                  Expect.equal (Charts.viewInState plain case.Spec).Held [ 0, value ] "a slider's write"
          }

          test "a day a handle writes is the day a date control holds" {
              let case = caseOf "day-marker"
              let handles = (drawn case []).Handles

              let day =
                  DrawingScales.ofHeld DrawingScaleKind.Day (JStr "2026-03-01") |> Option.get

              Expect.equal
                  (DrawingHandlesModel.toHeld handles [ "launch", day ])
                  [ "launch", JStr "2026-03-01" ]
                  "in the control's own spelling"

              let instants = caseOf "instant-marker"

              let unzoned =
                  { instants with
                      Spec =
                          { instants.Spec with
                              Handles =
                                  [ Fuaran.movableMarker
                                        "Cut-over"
                                        "cutover"
                                        ("2026-04-01T08:00", "2026-04-01T16:00")
                                        "2026-04-01T12:00" ] } }

              let at =
                  DrawingScales.ofHeld (DrawingScaleKind.Instant false) (JStr "2026-04-01T09:45")
                  |> Option.get

              Expect.equal
                  (DrawingHandlesModel.toHeld (drawn unzoned []).Handles [ "cutover", at ])
                  [ "cutover", JStr "2026-04-01T09:45" ]
                  "as a date-and-time control writes it"
          } ]

// ── The scales ──────────────────────────────────────────────────────────────

let private scale kind (placeFrom, placeTo) (valueFrom, valueTo) : DrawingScale =
    { Kind = kind
      PlaceFrom = placeFrom
      PlaceTo = placeTo
      ValueFrom = valueFrom
      ValueTo = valueTo }

let private ms iso =
    DrawingScales.ofHeld (DrawingScaleKind.Instant true) (JStr iso) |> Option.get

let private dayOf iso =
    DrawingScales.ofHeld DrawingScaleKind.Day (JStr iso) |> Option.get

/// Each kind of scale, up the page and along it, with the ends and the step a handle has.
let private scales: (string * DrawingScale * (float * float) * float option) list =
    [ "linear", scale DrawingScaleKind.Linear (408.0, 64.0) (0.0, 50.0), (0.0, 50.0), None
      "linear-tenths", scale DrawingScaleKind.Linear (64.0, 676.0) (0.0, 1.0), (0.0, 1.0), Some 0.1
      "linear-offset", scale DrawingScaleKind.Linear (408.0, 64.0) (-20.0, 80.0), (-7.5, 42.0), Some 2.5
      "linear-inner", scale DrawingScaleKind.Linear (64.0, 676.0) (10.0, 30.0), (0.0, 100.0), Some 4.0
      "log10", scale DrawingScaleKind.Log10 (408.0, 64.0) (1.0, 10000.0), (1.0, 10000.0), None
      "log10-stepped", scale DrawingScaleKind.Log10 (408.0, 64.0) (0.1, 1000.0), (1.0, 900.0), Some 25.0
      "symlog", scale (DrawingScaleKind.SymLog 100.0) (408.0, 64.0) (-10000.0, 10000.0), (-10000.0, 5000.0), None
      "day",
      scale DrawingScaleKind.Day (64.0, 676.0) (dayOf "2026-01-01", dayOf "2026-04-15"),
      (dayOf "2026-01-01", dayOf "2026-04-15"),
      None
      "day-weeks",
      scale DrawingScaleKind.Day (64.0, 676.0) (dayOf "2026-01-01", dayOf "2026-04-15"),
      (dayOf "2026-01-05", dayOf "2026-04-15"),
      Some 7.0
      "instant",
      scale (DrawingScaleKind.Instant false) (64.0, 676.0) (ms "2026-04-01T08:00Z", ms "2026-04-01T16:00Z"),
      (ms "2026-04-01T08:00Z", ms "2026-04-01T16:00Z"),
      None
      "instant-quarters",
      scale (DrawingScaleKind.Instant true) (64.0, 676.0) (ms "2026-04-01T08:00Z", ms "2026-04-01T16:00Z"),
      (ms "2026-04-01T08:00Z", ms "2026-04-01T16:00Z"),
      Some 900000.0 ]

let private scaleJson (s: DrawingScale) : JVal =
    JObj
        [ "kind",
          (match s.Kind with
           | DrawingScaleKind.Linear -> JObj [ "$type", JStr "Linear" ]
           | DrawingScaleKind.Log10 -> JObj [ "$type", JStr "Log10" ]
           | DrawingScaleKind.SymLog v -> JObj [ "$type", JStr "SymLog"; "linearThreshold", JFloat v ]
           | DrawingScaleKind.Day -> JObj [ "$type", JStr "Day" ]
           | DrawingScaleKind.Instant zoned ->
               JObj
                   [ "$type", JStr "Instant"
                     if zoned then
                         "zoned", JBool true ])
          "placeFrom", JFloat s.PlaceFrom
          "placeTo", JFloat s.PlaceTo
          "valueFrom", JFloat s.ValueFrom
          "valueTo", JFloat s.ValueTo ]

/// `chart-lowering/handle-scales/scales.json`: for each scale, places and the values a
/// handle takes there, and values and what a press of each arrow moves them to.
let private vectors () : string =
    let line (name, s: DrawingScale, bounds, step: float option) =
        let held v = DrawingScales.toHeld s.Kind v
        let across = s.PlaceTo - s.PlaceFrom

        let places =
            [ for k in -1 .. 11 -> s.PlaceFrom + across * float k / 10.0 ]
            @ [ s.PlaceFrom + across * 0.333; s.PlaceFrom + across * 0.6180339 ]

        let least, most = DrawingScales.limits s bounds step

        let starts =
            [ least
              DrawingScales.valueAt s bounds step (s.PlaceFrom + across * 0.45)
              most ]

        write (
            JObj
                [ "bounds", JArr [ JFloat(fst bounds); JFloat(snd bounds) ]
                  "limits", JArr [ JFloat least; JFloat most ]
                  "name", JStr name
                  "nudges",
                  JArr
                      [ for v in starts do
                            for up in [ true; false ] do
                                for size in [ 1.0; 10.0; 0.1 ] ->
                                    JArr
                                        [ held v
                                          JBool up
                                          JFloat size
                                          held (DrawingScales.nudge s bounds step v up size) ] ]
                  "places", JArr [ for p in places -> JArr [ JFloat p; held (DrawingScales.valueAt s bounds step p) ] ]
                  "scale", scaleJson s
                  match step with
                  | Some step -> "step", JFloat step
                  | None -> () ]
        )

    "[\n" + String.concat ",\n" (List.map line scales) + "\n]\n"

[<Tests>]
let scaleTests =
    testList
        "Drawing scales (Phase 3129)"
        [ test "a value goes to a place and back, to the whole of its span" {
              for name, s, _, _ in scales do
                  let lo, hi = min s.ValueFrom s.ValueTo, max s.ValueFrom s.ValueTo
                  let reach = hi - lo

                  for k in 0..200 do
                      let v = lo + reach * float k / 200.0
                      let place = DrawingScales.forward s v

                      Expect.isLessThanOrEqual
                          (abs (DrawingScales.inverse s place - v))
                          (1e-9 * max reach (abs v))
                          (sprintf "%s: %g" name v)

                      Expect.isTrue
                          (place >= min s.PlaceFrom s.PlaceTo - 1e-9
                           && place <= max s.PlaceFrom s.PlaceTo + 1e-9)
                          (sprintf "%s: %g is on the axis" name v)
          }

          test "every place gives a value in reach, on its grid, that settles where it is" {
              for name, s, bounds, step in scales do
                  let least, most = DrawingScales.limits s bounds step
                  Expect.isTrue (least >= fst bounds && most <= snd bounds) (name + ": inside its bounds")
                  let mutable last = None

                  for p in -20 .. 740 do
                      let v = DrawingScales.valueAt s bounds step (float p)
                      let label = sprintf "%s at %d: %g" name p v
                      Expect.isTrue (v >= least && v <= most) label
                      Expect.equal (DrawingScales.settle s bounds step v) v (label + ", settled")

                      Expect.equal
                          (DrawingScales.ofHeld s.Kind (DrawingScales.toHeld s.Kind v))
                          (Some v)
                          (label + ", held and read")

                      match step with
                      | Some step when v <> least && v <> most ->
                          let steps = (v - fst bounds) / step
                          Expect.isLessThan (abs (steps - Math.Round steps)) 1e-6 (label + ", a whole number of steps")
                      | _ -> ()

                      // It never turns back as the pointer goes on.
                      match last with
                      | Some previous ->
                          let rising = (s.ValueTo > s.ValueFrom) = (s.PlaceTo > s.PlaceFrom)
                          Expect.isTrue (if rising then v >= previous else v <= previous) (label + ", in order")
                      | None -> ()

                      last <- Some v
          }

          test "a value is written as short as it is meant" {
              for name, s, bounds, step in scales do
                  match s.Kind with
                  | DrawingScaleKind.Linear
                  | DrawingScaleKind.Log10
                  | DrawingScaleKind.SymLog _ ->
                      for p in 64..676 do
                          let text = DrawingSvg.formatNum (DrawingScales.valueAt s bounds step (float p))
                          Expect.isLessThanOrEqual text.Length 7 (sprintf "%s at %d: %s" name p text)
                  | _ -> ()

              let s = scale DrawingScaleKind.Linear (0.0, 100.0) (0.0, 1.0)

              Expect.equal
                  [ for k in 0..10 -> DrawingScales.valueAt s (0.0, 1.0) (Some 0.1) (float k * 10.0) ]
                  [ 0.0; 0.1; 0.2; 0.3; 0.4; 0.5; 0.6; 0.7; 0.8; 0.9; 1.0 ]
                  "no 0.30000000000000004"
          }

          test "the last step is the last not above the end" {
              let s = scale DrawingScaleKind.Linear (0.0, 100.0) (0.0, 10.0)
              Expect.equal (DrawingScales.limits s (0.0, 10.0) (Some 4.0)) (0.0, 8.0) "as a slider's"
              Expect.equal (DrawingScales.limits s (1.0, 9.0) (Some 0.1)) (1.0, 9.0) "and none lost to rounding"
              Expect.equal (DrawingScales.limits s (0.0, 0.3) (Some 0.1)) (0.0, 0.3) "nor here"
          }

          test "an arrow always moves, and on a logarithm by the same distance each time" {
              for name, s, bounds, step in scales do
                  let least, most = DrawingScales.limits s bounds step

                  for k in 0..20 do
                      let from =
                          DrawingScales.valueAt s bounds step (s.PlaceFrom + (s.PlaceTo - s.PlaceFrom) * float k / 20.0)

                      for size in [ 1.0; 10.0; 0.1 ] do
                          let up = DrawingScales.nudge s bounds step from true size
                          let down = DrawingScales.nudge s bounds step from false size
                          let label = sprintf "%s from %g by %g" name from size
                          Expect.isTrue (up > from || from = most) (label + ": up")
                          Expect.isTrue (down < from || from = least) (label + ": down")

              let _, log, bounds, _ = scales |> List.find (fun (n, _, _, _) -> n = "log10")

              for from in [ 3.0; 40.0; 900.0 ] do
                  let next = DrawingScales.nudge log bounds None from true 1.0

                  Expect.isLessThan
                      (abs (abs (DrawingScales.forward log next - DrawingScales.forward log from) - 3.44))
                      1.0
                      "a hundredth of the axis, wherever it starts"
          }

          test "a scale no value can be read back from is not one" {
              for s in
                  [ scale DrawingScaleKind.Linear (10.0, 10.0) (0.0, 1.0)
                    scale DrawingScaleKind.Linear (0.0, 10.0) (1.0, 1.0)
                    scale DrawingScaleKind.Log10 (0.0, 10.0) (0.0, 100.0)
                    scale DrawingScaleKind.Log10 (0.0, 10.0) (-1.0, 100.0)
                    scale (DrawingScaleKind.SymLog 0.0) (0.0, 10.0) (0.0, 100.0)
                    scale DrawingScaleKind.Linear (nan, 10.0) (0.0, 100.0) ] do
                  Expect.isFalse (DrawingScales.isInvertible s) (sprintf "%A" s)

              for _, s, _, _ in scales do
                  Expect.isTrue (DrawingScales.isInvertible s) (sprintf "%A" s)
          }

          match Fuaran.Tests.CorpusRoot.tryFind () with
          | None -> ()
          | Some root ->
              test "the vectors every client's arithmetic is held to" {
                  let path = Path.Combine(root, "chart-lowering", "handle-scales", "scales.json")

                  if Environment.GetEnvironmentVariable "FUARAN_EMIT_CHART_LOWERING" = "1" then
                      Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
                      File.WriteAllText(path, vectors ())

                  Expect.equal (vectors ()) (File.ReadAllText path) "scales.json drifted"
              } ]

// ── A handle on a scale ─────────────────────────────────────────────────────

[<Tests>]
let scaledHandleTests =
    let threshold = lowered (caseOf "threshold")
    let marker = lowered (caseOf "day-marker")
    let vb = threshold.ViewBox
    let line, launch = threshold.Handles.Head, marker.Handles.Head
    let none (_: string) : float option = None

    let mods shift ctrl : DrawingManipulationModel.KeyModifiers =
        { Shift = shift
          Ctrl = ctrl
          Meta = false
          Alt = false }

    testList
        "Drawing handles on a scale (Phase 3129)"
        [ test "a drag writes the value under the pointer, on its grid, and nothing where it has not moved" {
              let scale = line.YScale.Value

              for value, expected in [ 40.0, [ "target", 40.0 ]; 41.9, [ "target", 40.0 ]; 25.0, []; 26.0, [] ] do
                  Expect.equal
                      (DrawingHandlesModel.moveToViewBoxUpdates vb line (0.0, DrawingScales.forward scale value) none)
                      expected
                      (sprintf "%g" value)

              Expect.equal
                  (DrawingHandlesModel.moveToViewBoxUpdates vb line (0.0, -4000.0) none)
                  [ "target", 60.0 ]
                  "no further than its end"
          }

          test "each arrow moves it, right and up to more, and Home puts it back" {
              let press handle key mods read =
                  match DrawingHandlesModel.keyIntent vb handle key mods read with
                  | DrawingHandlesModel.HandleKeyOutcome.Updates u -> Some u
                  | DrawingHandlesModel.HandleKeyOutcome.Unhandled -> None

              for key, value in [ "ArrowUp", 30.0; "ArrowRight", 30.0; "ArrowDown", 20.0; "ArrowLeft", 20.0 ] do
                  Expect.equal (press line key (mods false false) none) (Some [ "target", value ]) key

              Expect.equal (press line "ArrowUp" (mods true false) none) (Some [ "target", 60.0 ]) "ten, to the end"
              Expect.equal (press line "ArrowUp" (mods false true) none) (Some [ "target", 30.0 ]) "never under a step"
              Expect.equal (press line "Home" (mods false false) (fun _ -> Some 45.0)) (Some [ "target", 25.0 ]) "Home"
              Expect.equal (press line "End" (mods false false) none) None "the plot's own"
              Expect.equal (press line "Tab" (mods false false) none) None "goes on"

              let feb = dayOf "2026-02-10"
              Expect.equal (press launch "ArrowRight" (mods false false) none) (Some [ "launch", feb + 1.0 ]) "a day"
              Expect.equal (press launch "ArrowUp" (mods false false) none) (Some [ "launch", feb + 1.0 ]) "or up"
          }

          test "it is a slider in the data's terms" {
              let aria =
                  DrawingHandlesModel.ariaAttributes vb line (DrawingHandlesModel.resolveValues vb none line)

              Expect.equal (aria.ValueMin, aria.ValueMax, aria.ValueNow) (0.0, 60.0, 25.0) "its ends and value"
              Expect.equal aria.Orientation (Some "vertical") "which way it goes"

              let aria =
                  DrawingHandlesModel.ariaAttributes vb launch (DrawingHandlesModel.resolveValues vb none launch)

              Expect.equal aria.ValueText "2026-02-10" "a day in words"
              Expect.equal aria.Orientation (Some "horizontal") "along the axis"

              let words =
                  (staged (caseOf "day-marker")).Readout(ChartView.whole, style) |> Option.get

              Expect.equal (words.HandleWords 0 aria.ValueNow) "10 Feb 26" "in the axis's words"
          } ]

// ── What is refused ─────────────────────────────────────────────────────────

[<Tests>]
let refusalTests =
    let line =
        { chart ChartKind.Line "day" [ "orders" ] with
            ViewportStateKey = Some "win" }

    let timed =
        { line with
            XScale = Some ChartXScale.Temporal }

    let target = Fuaran.movableLine "Target" "target" (0.0, 60.0) 25.0
    let monday = Fuaran.movablePoint "Monday" "monday" (0.0, 60.0) "orders" "Mon"

    let said (code: string) (node: Node<obj>) =
        match PreEmitValidate.validate node with
        | Ok() -> []
        | Error defects ->
            [ for d in defects do
                  let c, _, message = PreEmitValidate.describe d

                  if c = code then
                      yield message ]

    let refused (needle: string) (spec: ChartSpec<obj>) =
        let found = said "FUARAN217" (Fuaran.chart "c" spec)
        Expect.isNonEmpty found needle
        Expect.exists found (fun m -> m.Contains needle) (sprintf "%s in %A" needle found)

        // And the chart is drawn without the handle, never with a broken one.
        let drawing = Charts.lower spec []

        Expect.isLessThan drawing.Handles.Length (max 1 spec.Handles.Length) needle

    let having handles (spec: ChartSpec<obj>) = { spec with Handles = handles }

    testList
        "Chart handles — what is refused (Phase 3129)"
        [ test "FUARAN217: a handle has something to move" {
              for kind in [ ChartKind.Pie; ChartKind.Donut; ChartKind.Heatmap ] do
                  refused "nothing to move" (chart kind "day" [ "orders" ] |> having [ target ])

              refused "faceted" ({ line with FacetField = Some "region" } |> having [ target ])
              refused "no series" (line |> having [ Fuaran.movablePoint "P" "p" (0.0, 1.0) "away" "Mon" ])

              refused
                  "histogram"
                  ({ chart ChartKind.Histogram "from" [ "people" ] with
                      BinEndField = Some "to" }
                   |> having [ Fuaran.movablePoint "P" "p" (0.0, 1.0) "people" "0" ])

              refused "numeric x axis" (line |> having [ Fuaran.movableLineX "X" "x" (0.0, 1.0) 0.5 ])

              refused
                  "dates or instants"
                  (line
                   |> having [ Fuaran.movableMarker "M" "m" ("2026-01-01", "2026-02-01") "2026-01-15" ])

              for stacked in
                  [ { line with
                        Kind = ChartKind.Bar
                        Stacked = true }
                    { line with
                        Kind = ChartKind.Area
                        Stacked = true
                        Normalized = true }
                    { line with
                        YFields = []
                        Kind = ChartKind.Bar
                        Series =
                            Some
                                [ { seriesOf "orders" with
                                      StackGroup = Some "a" } ] } ] do
                  refused "part of a stack" (stacked |> having [ monday ])
          }

          test "FUARAN217: its ends, its key and its step are ones it can use" {
              refused "in order" (line |> having [ Fuaran.movableLine "T" "t" (60.0, 0.0) 25.0 ])
              refused "in order" (line |> having [ Fuaran.movableLine "T" "t" (5.0, 5.0) 5.0 ])
              refused "rests outside" (line |> having [ Fuaran.movableLine "T" "t" (0.0, 60.0) 90.0 ])

              refused
                  "rests outside"
                  (timed
                   |> having [ Fuaran.movableMarker "M" "m" ("2026-01-01", "2026-02-01") "2026-03-15" ])

              refused
                  "logarithmic"
                  ({ line with
                      YScale = Some ChartYScale.Log10 }
                   |> having [ target ])

              refused "above zero" (line |> having [ stepping 0.0 target ])
              refused "above zero" (line |> having [ stepping -1.0 target ])

              refused
                  "whole number of days"
                  (timed
                   |> having
                       [ Fuaran.movableMarker "M" "m" ("2026-01-01", "2026-02-01") "2026-01-15"
                         |> stepping 0.5 ])

              refused "empty stateKey" (line |> having [ { target with StateKey = " " } ])
              refused "'host.t'" (line |> having [ { target with StateKey = "host.t" } ])
              refused "stretch of its x axis" (line |> having [ { target with StateKey = "win" } ])
              refused "handles[0] does" (line |> having [ target; { monday with StateKey = "target" } ])
              refused "handles[0] moves" (line |> having [ monday; { monday with StateKey = "again" } ])

              refused
                  "empty label"
                  (line
                   |> having
                       [ { target with
                             Label = TextSource.Literal " " } ])
          }

          test "every chart drawn here is one a page may hold" {
              for s in cases do
                  if s.Case.Name <> "not-drawn" then
                      Expect.isEmpty (said "FUARAN217" (Fuaran.chart "c" s.Case.Spec)) s.Case.Name
          }

          test "FUARAN216: a drawing's handle has a scale a value can be read back from" {
              let drawing (handle: DrawingHandle) =
                  Fuaran.drawingSpec
                      "d"
                      { Defaults.drawing with
                          ViewBox =
                              { MinX = 0.0
                                MinY = 0.0
                                Width = 100.0
                                Height = 100.0 }
                          Handles = [ handle ] }

              let on kind places values =
                  { Defaults.drawingHandle "h" (TextSource.Literal "H") with
                      YStateKey = Some "h"
                      YScale = Some(scale kind places values) }

              Expect.isEmpty
                  (said "FUARAN216" (drawing (on DrawingScaleKind.Linear (90.0, 10.0) (0.0, 5.0))))
                  "a sound one"

              for handle in
                  [ on DrawingScaleKind.Linear (10.0, 10.0) (0.0, 5.0)
                    on DrawingScaleKind.Linear (90.0, 10.0) (5.0, 5.0)
                    on DrawingScaleKind.Log10 (90.0, 10.0) (0.0, 5.0)
                    on (DrawingScaleKind.SymLog 0.0) (90.0, 10.0) (0.0, 5.0) ] do
                  Expect.isNonEmpty (said "FUARAN216" (drawing handle)) (sprintf "%A" handle.YScale)
          } ]
