module Fuaran.UI.Tests.ChartExplorationTests

#nowarn "3261" // `box` is legitimately nullable here.

// ============================================================================
//  Phase 3128 (D92) — what a client reads a drawn chart by: its stops, their words,
//  the drawing with series muted and with its axis windowed, the state a window is
//  held as, and the steps a reader takes.
//
//  `wire-format-fixtures/chart-lowering/exploration/` pins it for every host that
//  draws a chart in a browser. A case's input holds the chart and its rows, as
//  `forms/` holds them, and the views it is seen in; what is expected is each view's
//  readout and, for every view but the whole chart, its drawing.
// ============================================================================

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

let private between (from: string) (till: string) : ChartWindow option =
    Some
        { From = ChartStop.Text from
          To = ChartStop.Text till }

let private betweenNumbers (from: float) (till: float) : ChartWindow option =
    Some
        { From = ChartStop.Number from
          To = ChartStop.Number till }

let private view (muted: int list) (window: ChartWindow option) : ChartView =
    { Muted = muted
      Window = window
      Held = [] }

type private Seen =
    { Case: Case
      Views: (string * ChartView) list }

let private seen name (spec: ChartSpec<obj>) columns rows (views: (string * ChartView) list) : Seen =
    { Case =
        { Name = name
          Spec = spec
          Columns = columns
          Rows = rows }
      Views = ("whole", ChartView.whole) :: views }

let private week = [ "Mon"; "Tue"; "Wed"; "Thu"; "Fri"; "Sat" ]

let private grouped =
    { chart ChartKind.Bar "day" [ "north"; "south"; "west" ] with
        WithheldField = Some "off" }

let private groupedColumns = [ "day"; "north"; "south"; "west"; "off" ]

/// Three regions over six days: one value missing, one day withheld.
let private groupedRows (low: float) (withheld: float list) : JVal option list list =
    [ [ t "Mon"; n 12.0; n 20.0; n 7.0; flag false ]
      [ t "Tue"; n 30.0; none; n 9.0; flag false ]
      t "Wed" :: List.map n withheld @ [ flag true ]
      [ t "Thu"; n 9.0; n 11.0; n low; flag false ]
      [ t "Fri"; n 14.0; n 26.0; n 3.0; flag false ]
      [ t "Sat"; n 8.0; n 5.0; n 31.0; flag false ] ]

let private uneven = [ "day"; "load"; "peak" ]

/// Days apart by one, by nine and by a month, out of order, with a gap in each series.
let private unevenRows: JVal option list list =
    [ [ t "2026-01-01"; n 10.0; n 14.0 ]
      [ t "2026-01-02"; n 40.0; n 44.0 ]
      [ t "2026-02-11"; n 22.0; none ]
      [ t "2026-01-11"; n 18.0; n 30.0 ]
      [ t "2026-02-12"; none; n 25.0 ]
      [ t "2026-02-20"; n 35.0; n 41.0 ] ]

let private temporal (spec: ChartSpec<obj>) =
    { spec with
        XScale = Some ChartXScale.Temporal }

let private series (field: string) : ChartSeriesSpec = Defaults.chartSeries field

let private cases: Seen list =
    [ seen
          "band-bars"
          grouped
          groupedColumns
          (groupedRows -4.0 [ 50.0; 60.0; 70.0 ])
          [ "muted", view [ 1 ] None
            "all-but-one", view [ 0; 2 ] None
            "window", view [] (between "Tue" "Thu")
            "one-category", view [] (between "Thu" "Thu")
            "muted-window", view [ 0 ] (between "Wed" "Fri")
            "reversed", view [] (between "Thu" "Tue")
            "unknown", view [] (between "Tue" "Someday") ]
      seen
          "band-shares"
          { chart ChartKind.Bar "day" [ "north"; "south"; "west" ] with
              Stacked = true
              Normalized = true
              LegendPosition = Some ChartLegendPosition.Top }
          [ "day"; "north"; "south"; "west" ]
          [ [ t "Mon"; n 12.0; n 20.0; n 8.0 ]
            [ t "Tue"; n 30.0; n 10.0; n 40.0 ]
            [ t "Wed"; n 0.0; n 5.0; n 0.0 ] ]
          [ "muted", view [ 1 ] None; "window", view [] (between "Mon" "Tue") ]
      seen
          "time-uneven"
          { temporal (chart ChartKind.Line "day" [ "load"; "peak" ]) with
              Curve = Some CurveMethod.MonotoneCubic
              ValueFormat = Some(Format.Number(Some 1))
              Annotations =
                  Some
                      [ ChartAnnotation.EventMarker(ChartAnnotationX.Date "2026-01-05", lit "Release")
                        ChartAnnotation.EventMarker(ChartAnnotationX.Date "2026-02-18", lit "Freeze")
                        ChartAnnotation.RangeBand(
                            ChartAnnotationRange.XRange(
                                ChartAnnotationX.Date "2026-01-08",
                                ChartAnnotationX.Date "2026-02-15"
                            ),
                            lit "Trial"
                        ) ] }
          uneven
          unevenRows
          [ "window", view [] (between "2026-01-02" "2026-02-12")
            "between-points", view [] (between "2026-01-06" "2026-02-16")
            "past-the-data", view [] (between "2026-02-11" "2026-06-30")
            "outside", view [] (between "2027-01-01" "2027-02-01")
            "a-point", view [] (between "2026-01-11" "2026-01-11") ]
      seen
          "time-instant"
          { chart ChartKind.Line "at" [ "load" ] with
              XScale = Some ChartXScale.Instant
              Markers = true }
          [ "at"; "load" ]
          [ [ t "2026-03-01T09:00Z"; n 3.0 ]
            [ t "2026-03-01T09:07Z"; n 9.0 ]
            [ t "2026-03-01T11:30Z"; n 4.0 ]
            [ t "2026-03-01T14:00Z"; n 6.0 ] ]
          [ "window", view [] (between "2026-03-01T09:05Z" "2026-03-01T12:00Z") ]
      seen
          "time-area-stacked"
          { temporal (chart ChartKind.Area "day" [ "load"; "peak" ]) with
              Stacked = true
              Curve = Some CurveMethod.Step }
          uneven
          (unevenRows |> List.filter (List.contains none >> not))
          [ "window", view [] (between "2026-01-05" "2026-02-01")
            "muted", view [ 0 ] None ]
      seen
          "time-interval-log"
          { temporal (chart ChartKind.Line "day" [ "load" ]) with
              Interval = Some { Low = "low"; High = "peak" }
              YScale = Some ChartYScale.Log10 }
          [ "day"; "load"; "low"; "peak" ]
          [ [ t "2026-01-01"; n 10.0; n 4.0; n 40.0 ]
            [ t "2026-01-04"; n 100.0; n 30.0; n 900.0 ]
            [ t "2026-01-20"; n 2000.0; n 700.0; n 5000.0 ] ]
          [ "window", view [] (between "2026-01-02" "2026-01-12") ]
      seen
          "number-scatter"
          { chart ChartKind.Scatter "age" [ "height"; "reach" ] with
              SizeField = Some "mass" }
          [ "age"; "height"; "reach"; "mass" ]
          [ [ n 14.0; n 163.0; n 160.0; n 52.0 ]
            [ n 10.0; n 138.0; n 135.0; n 33.0 ]
            [ n 14.0; n 158.0; none; n 47.0 ]
            [ none; n 149.0; n 150.0; n 40.0 ]
            [ n 16.5; n 171.0; n 175.0; none ] ]
          [ "window", view [] (betweenNumbers 12.0 15.0); "muted", view [ 0 ] None ]
      seen
          "bins"
          { chart ChartKind.Histogram "from" [ "people" ] with
              BinEndField = Some "to" }
          [ "from"; "to"; "people" ]
          [ [ n 0.0; n 10.0; n 4.0 ]
            [ n 10.0; n 20.0; n 9.0 ]
            [ n 20.0; n 30.0; n 6.0 ]
            [ n 40.0; n 50.0; n 2.0 ] ]
          [ "window", view [] (betweenNumbers 10.0 30.0)
            "inside-a-bin", view [] (betweenNumbers 12.0 18.0) ]
      seen
          "two-axes"
          { Defaults.chart with
              Kind = ChartKind.Bar
              XField = "day"
              Series =
                  Some
                      [ { series "sales" with
                            Label = lit "Sales" }
                        { series "rate" with
                            Kind = Some ChartSeriesKind.Line
                            Axis = Some ChartSeriesAxis.Secondary } ]
              Y2Format = Some(Format.Percent(Some 0)) }
          [ "day"; "sales"; "rate" ]
          [ [ t "Mon"; n 120.0; n 0.31 ]
            [ t "Tue"; n 80.0; n 0.42 ]
            [ t "Wed"; n 95.0; none ]
            [ t "Thu"; n 130.0; n 0.12 ] ]
          [ "right-muted", view [ 1 ] None
            "left-muted", view [ 0 ] None
            "window", view [] (between "Tue" "Wed") ]
      seen
          "names-at-the-ends"
          { chart ChartKind.Line "day" [ "north"; "south" ] with
              LegendPosition = Some ChartLegendPosition.EndsWithSeries }
          [ "day"; "north"; "south" ]
          [ for day, a, b in List.zip3 week [ 1.0; 4.0; 2.0; 6.0; 5.0; 7.0 ] [ 3.0; 2.0; 5.0; 3.0; 4.0; 1.0 ] ->
                [ t day; n a; n b ] ]
          [ "muted", view [ 1 ] None ]
      seen
          "horizontal"
          { chart ChartKind.Bar "day" [ "north"; "south" ] with
              Orientation = Orientation.Horizontal }
          [ "day"; "north"; "south" ]
          [ [ t "Mon"; n 12.0; n 20.0 ]; [ t "Tue"; n 30.0; n 4.0 ] ]
          [ "muted", view [ 0 ] None; "window", view [] (between "Mon" "Mon") ]
      seen
          "panels"
          { chart ChartKind.Bar "day" [ "north"; "south" ] with
              FacetField = Some "year" }
          [ "day"; "north"; "south"; "year" ]
          [ [ t "Mon"; n 12.0; n 20.0; t "2025" ]
            [ t "Tue"; n 30.0; n 4.0; t "2025" ]
            [ t "Mon"; n 9.0; n 11.0; t "2026" ] ]
          [ "muted", view [ 0 ] None; "window", view [] (between "Mon" "Mon") ]
      seen
          "slices"
          (chart ChartKind.Pie "day" [ "north" ])
          [ "day"; "north" ]
          [ [ t "Mon"; n 12.0 ]; [ t "Tue"; n 30.0 ] ]
          [ "muted", view [ 0 ] None ] ]

let private staged (case: Case) =
    Charts.stageWith limits case.Spec (rowsOf case)

let private style = Charts.ChartStyle.defaults

let private drawn (case: Case) (v: ChartView) : DrawingSpec =
    match (staged case).LowerView(v, style) with
    | Ok drawing -> drawing
    | Error refusal -> failtestf "%s: refused, %A" case.Name refusal

let private readoutIn (case: Case) (v: ChartView) : ChartReadout =
    match (staged case).Readout(v, style) with
    | Some readout -> readout
    | None -> failtestf "%s: no readout" case.Name

// ── The files ───────────────────────────────────────────────────────────────

let private stopJson (stop: ChartStop) : JVal =
    match stop with
    | ChartStop.Number v -> JFloat v
    | ChartStop.Text text -> JStr text

let private viewJson (name: string, v: ChartView) : JVal =
    JObj
        [ "name", JStr name
          "muted", JArr [ for j in v.Muted -> JFloat(float j) ]
          match v.Window with
          | Some w -> "window", JObj [ "from", stopJson w.From; "to", stopJson w.To ]
          | None -> () ]

let private num (v: int) = JFloat(float v)

let private readoutJson (readout: ChartReadout) : JVal =
    let held =
        if readout.Stops.Length = 0 then
            None
        else
            // The state the middle of the axis is written as.
            let last = readout.Stops.Length - 1
            let span = min 1 last, max (min 1 last) (last - 1)

            windowHeld readout (Some span) (valuesBetween readout span (readout.Y0, readout.Y1) |> Option.map snd)

    JObj
        [ "axis", JStr((sprintf "%A" readout.Axis).ToLowerInvariant())
          "box", JArr [ for v in [ readout.X0; readout.Y0; readout.X1; readout.Y1 ] -> JFloat v ]
          "band", JFloat readout.Band
          "shares", JBool readout.Shares
          "planar", JBool readout.Planar
          match readout.Window with
          | Some(lo, hi) -> "window", JArr [ JFloat lo; JFloat hi ]
          | None -> ()
          "series",
          JArr
              [ for s in readout.Series ->
                    JObj
                        [ "field", JStr s.Field
                          "name", JStr s.Name
                          "colour", JStr s.Colour
                          "shown", JBool s.Shown ] ]
          "legend",
          JArr
              [ for box in readout.Legend ->
                    JArr
                        [ num box.Series
                          JFloat box.X
                          JFloat box.Y
                          JFloat box.Width
                          JFloat box.Height ] ]
          "stops",
          JArr
              [ for k, stop in Array.indexed readout.Stops ->
                    JObj
                        [ "at", JFloat stop.At
                          "place", JArr [ JFloat stop.Place; JFloat stop.EndPlace ]
                          "words", JStr stop.Words
                          "ends", JArr [ stopJson stop.From; stopJson stop.To ]
                          "rows", JArr [ for i in stop.Rows -> num i ]
                          "entries",
                          JArr
                              [ for entry in readout.Entries k ->
                                    JObj
                                        [ "series", num entry.Series
                                          "row", num entry.Row
                                          "mark", JStr entry.MarkId
                                          "state", JStr((sprintf "%A" entry.State).ToLowerInvariant())
                                          match entry.Y with
                                          | Some y -> "y", JFloat y
                                          | None -> ()
                                          "words", JStr entry.Words ] ] ] ]
          "writes",
          JObj
              [ match held with
                | Some value -> "w", value
                | None -> () ] ]

let private write (value: JVal) =
    Canonical.write Rendering.CrossHost value

let private filesOf (viewsOf: Map<string, (string * ChartView) list>) (case: Case) : (string * string) list =
    let views = viewsOf.[case.Name]
    let input = inputJson case

    [ ".input.json",
      input.Substring(0, input.Length - 1)
      + ",\"views\":"
      + write (JArr(List.map viewJson views))
      + "}"
      ".expected.json",
      "{"
      + String.concat
          ","
          [ for name, v in views ->
                let readout =
                    match (staged case).Readout(v, style) with
                    | Some readout -> write (readoutJson readout)
                    | None -> "null"

                let drawing =
                    if name = "whole" then
                        ""
                    else
                        ",\"drawing\":" + drawingJson case.Name (drawn case v)

                sprintf "%s:{\"readout\":%s%s}" (write (JStr name)) readout drawing ]
      + "}" ]

[<Tests>]
let explorationFixtureTests =
    let viewsOf = cases |> List.map (fun s -> s.Case.Name, s.Views) |> Map.ofList

    testList
        "Chart exploration — the family (Phase 3128)"
        (fixtureTests "exploration" (filesOf viewsOf) (cases |> List.map _.Case))

// ── What the readout promises ───────────────────────────────────────────────

/// Each marked datum's tooltips: a scatter's points at one x share a mark.
let private tipsOf (drawing: DrawingSpec) : Map<string, string list> =
    drawing.Shapes
    |> List.choose (fun shape ->
        let s = styleOf shape

        match s.MarkId, s.Tip with
        | Some mark, Some tip -> Some(mark, wordsOf (Some tip))
        | _ -> None)
    |> List.groupBy fst
    |> List.map (fun (mark, tips) -> mark, List.map snd tips)
    |> Map.ofList

let private fillOf (s: DrawStyle) : string option =
    match s.Fill with
    | Some(Binding.Static fill) -> fill
    | _ -> None

let private caseOf (name: string) : Case =
    cases |> List.find (fun s -> s.Case.Name = name) |> _.Case

[<Tests>]
let readoutTests =
    testList
        "Chart exploration — the readout (Phase 3128)"
        [ test "a value is written as its mark's tooltip writes it, whatever the view" {
              let mutable compared = 0

              for s in cases do
                  if s.Case.Spec.Kind <> ChartKind.Pie then
                      for name, v in s.Views do
                          let tips = tipsOf (drawn s.Case v)
                          let readout = readoutIn s.Case v

                          for k in 0 .. readout.Stops.Length - 1 do
                              for entry in readout.Entries k do
                                  match Map.tryFind entry.MarkId tips with
                                  | Some tips when entry.State <> ChartReadoutState.Missing ->
                                      compared <- compared + 1

                                      Expect.exists
                                          tips
                                          (fun tip -> tip.Contains entry.Words)
                                          (sprintf "%s, %s, %s: %s" s.Case.Name name entry.MarkId entry.Words)
                                  | _ -> ()

              Expect.isGreaterThan compared 60 "the marks were compared"
          }

          test "a withheld value says so, a missing one says so, and neither has a place" {
              let readout = readoutIn (caseOf "band-bars") ChartView.whole
              let wednesday = readout.Entries 2
              let tuesday = readout.Entries 1

              for entry in wednesday do
                  Expect.equal
                      (entry.State, entry.Words, entry.Y, entry.Value)
                      (ChartReadoutState.Withheld, "withheld", None, None)
                      "withheld"

              Expect.equal (tuesday.[1].State, tuesday.[1].Y) (ChartReadoutState.Missing, None) "missing"
              Expect.equal tuesday.[1].Words "no value" "missing, in words"
          }

          test "no view of a chart depends on a withheld value" {
              // Every set of muted series against every window, over two charts that
              // differ in the withheld row alone: a stack, a share, a total or an axis
              // that moved with it would give it away.
              let subsets = [ []; [ 0 ]; [ 1 ]; [ 2 ]; [ 0; 1 ]; [ 0; 2 ]; [ 1; 2 ] ]

              let windows =
                  [ None; between "Tue" "Thu"; between "Wed" "Wed"; between "Wed" "Sat" ]

              for spec in
                  [ grouped
                    { grouped with Stacked = true }
                    { grouped with
                        Kind = ChartKind.Area
                        Stacked = true
                        Normalized = true }
                    { grouped with
                        Kind = ChartKind.Line
                        YScale = Some ChartYScale.FitData } ] do
                  let of' values =
                      { Name = "withheld"
                        Spec = spec
                        Columns = groupedColumns
                        // A share has no meaning below zero.
                        Rows = groupedRows (if spec.Normalized then 4.0 else -4.0) values }

                  let some, other = of' [ 1.0; 2.0; 3.0 ], of' [ 90000.0; -400.0; 0.5 ]

                  for muted in subsets do
                      for window in windows do
                          let v = view muted window
                          let label = sprintf "%A %A %A" spec.Kind muted window

                          Expect.equal (drawingJson "w" (drawn some v)) (drawingJson "w" (drawn other v)) label

                          Expect.equal
                              (write (readoutJson (readoutIn some v)))
                              (write (readoutJson (readoutIn other v)))
                              label
          }

          test "a window that names nothing on the axis draws the whole chart" {
              for name, windows in
                  [ "band-bars", [ between "Thu" "Tue"; between "Tue" "Someday"; betweenNumbers 1.0 2.0 ]
                    "time-uneven",
                    [ between "2026-02-12" "2026-01-02"
                      between "2026-01-11" "2026-01-11"
                      between "soon" "2026-02-12"
                      between "2027-01-01" "2027-02-01"
                      betweenNumbers 1.0 2.0 ]
                    "number-scatter", [ betweenNumbers 15.0 12.0; betweenNumbers 200.0 300.0; between "a" "b" ]
                    "bins", [ betweenNumbers 12.0 18.0 ]
                    // A chart with no axis along the page takes none (FUARAN172, FUARAN207).
                    "horizontal", [ between "Mon" "Mon" ]
                    "panels", [ between "Mon" "Mon" ] ] do
                  let case = caseOf name

                  for window in windows do
                      Expect.equal
                          (drawingJson "w" (drawn case (view [] window)))
                          (drawingJson "w" (lowered case))
                          (sprintf "%s: %A" name window)
          }

          test "a muted series keeps its slot, its colour and its name, and the others keep theirs" {
              let case = caseOf "band-bars"

              let whole, muted =
                  bars (drawn case ChartView.whole), bars (drawn case (view [ 1 ] None))

              let boxOf mark = List.find (fun (m, _, _) -> m = mark)

              for mark in [ "north|Mon"; "west|Thu" ] do
                  let _, (x, _, w, _), before = boxOf mark whole
                  let _, (x', _, w', _), after = boxOf mark muted
                  Expect.equal (x', w') (x, w) mark
                  Expect.equal (fillOf after) (fillOf before) mark

              Expect.isFalse
                  (muted |> List.exists (fun (mark, _, _) -> mark.StartsWith "south|"))
                  "nothing of it is drawn"

              Expect.contains (labelTexts (drawn case (view [ 1 ] None))) "south" "its name stays in the legend"

              let wordsOf (v: ChartView) = (drawn case v).Description |> wordsOf

              Expect.stringContains (wordsOf (view [ 1 ] None)) "2 of 3 series shown" "and the summary says so"
          }

          test "a windowed chart draws nothing past the plot's edges, and its bars keep their zero" {
              for name, window in
                  [ "band-bars", between "Tue" "Thu"
                    "time-uneven", between "2026-01-06" "2026-02-16"
                    "time-area-stacked", between "2026-01-05" "2026-02-01"
                    "time-interval-log", between "2026-01-02" "2026-01-12"
                    "number-scatter", betweenNumbers 12.0 15.0
                    "bins", betweenNumbers 10.0 30.0 ] do
                  let case = caseOf name
                  let v = view [] window
                  let readout = readoutIn case v

                  let within (x: float) =
                      x >= readout.X0 - 0.011 && x <= readout.X1 + 0.011

                  let rec xs shape =
                      match shape with
                      | Shape.Group(children, _) -> List.collect xs children
                      | Shape.Rectangle(x, _, w, _, _, _) -> [ x; x + w ]
                      | Shape.Line(x1, _, x2, _, _) -> [ x1; x2 ]
                      | Shape.Polyline(points, _)
                      | Shape.Polygon(points, _) -> points |> List.map _.X
                      | Shape.Curve(commands, _) ->
                          commands
                          |> List.collect (fun c ->
                              match c with
                              | CurveCommand.MoveTo p
                              | CurveCommand.LineTo p -> [ p.X ]
                              | CurveCommand.CubicTo(a, b, c) -> [ a.X; b.X; c.X ]
                              | CurveCommand.QuadraticTo(a, b) -> [ a.X; b.X ]
                              | CurveCommand.Close -> [])
                      | Shape.Circle(x, _, _, _)
                      | Shape.Ellipse(x, _, _, _, _)
                      | Shape.Label(x, _, _, _) -> [ x ]

                  let marks =
                      (drawn case v).Shapes
                      |> List.filter (fun shape -> (styleOf shape).MarkId.IsSome)

                  Expect.isNonEmpty marks name

                  for x in List.collect xs marks do
                      Expect.isTrue (within x) (sprintf "%s: %g" name x)

              let case = caseOf "band-bars"

              let foot v =
                  bars (drawn case v)
                  |> List.find (fun (m, _, _) -> m = "north|Tue")
                  |> fun (_, (_, y, _, h), _) -> y, h

              Expect.equal
                  (foot (view [] (between "Tue" "Thu")))
                  (foot ChartView.whole)
                  "the value axis stays, so a bar is as tall as it was"
          }

          test "a line runs on past the window to its next point" {
              let case = caseOf "time-uneven"
              let readout = readoutIn case (view [] (between "2026-01-06" "2026-02-16"))

              let starts =
                  (drawn case (view [] (between "2026-01-06" "2026-02-16"))).Shapes
                  |> List.choose (fun shape ->
                      match shape with
                      | Shape.Polyline(p :: _, s) when s.MarkId = Some "load" -> Some p.X
                      | _ -> None)

              Expect.contains starts readout.X0 "it enters at the plot's edge, not at the first point inside"
          }

          test "a view leaves the reading, the table and the whole drawing as they were" {
              let case = caseOf "band-bars"
              let reading = staged case

              let whole () =
                  match reading.Lower style with
                  | Ok drawing -> drawingJson "w" drawing
                  | Error refusal -> failtestf "%A" refusal

              let before = whole ()
              reading.LowerView(view [ 1 ] (between "Tue" "Thu"), style) |> ignore
              Expect.equal (whole ()) before "the drawing"

              Expect.equal
                  (ChartTableTests.tableJson reading.Table)
                  (ChartTableTests.tableJson (Charts.tableModel case.Spec (rowsOf case)))
                  "the table holds every row and series"
          } ]

// ── The steps ───────────────────────────────────────────────────────────────

[<Tests>]
let stepTests =
    testList
        "Chart exploration — the steps (Phase 3128)"
        [ test "the nearest stop is the nearest that holds a row, on uneven dates" {
              let readout = readoutIn (caseOf "time-uneven") ChartView.whole
              let at k = readout.Stops.[k].At

              Expect.equal
                  (readout.Stops |> Array.map _.Words)
                  [| "2026-01-01"
                     "2026-01-02"
                     "2026-01-11"
                     "2026-02-11"
                     "2026-02-12"
                     "2026-02-20" |]
                  "the stops stand in the axis' order, not the rows'"

              for k in 0 .. readout.Stops.Length - 1 do
                  Expect.equal (nearestStop readout (at k)) (Some k) "on it"

              Expect.equal (nearestStop readout -500.0) (Some 0) "left of everything"
              Expect.equal (nearestStop readout 5000.0) (Some 5) "right of everything"
              Expect.equal (nearestStop readout ((at 2 + at 3) / 2.0 - 1.0)) (Some 2) "short of half way"
              Expect.equal (nearestStop readout ((at 2 + at 3) / 2.0 + 1.0)) (Some 3) "past half way"
              Expect.equal (nearestStop { readout with Stops = [||] } 10.0) None "no rows"
          }

          test "a zoom moves by whole stops, about the one it is over, and never past two or the ends" {
              Expect.equal (zoomSpan 10 (0, 9) 9 ZoomStep) (2, 9) "about the right end"
              Expect.equal (zoomSpan 10 (0, 9) 0 ZoomStep) (0, 7) "about the left end"
              Expect.equal (zoomSpan 10 (4, 6) 5 ZoomStep) (5, 6) "always by a stop"
              Expect.equal (zoomSpan 10 (4, 5) 5 ZoomStep) (4, 5) "never to one"
              Expect.equal (zoomSpan 10 (4, 5) 5 (1.0 / ZoomStep)) (3, 5) "and out by a stop"
              Expect.equal (zoomSpan 10 (0, 9) 5 (1.0 / ZoomStep)) (0, 9) "to the whole and no further"
              Expect.equal (zoomSpan 1 (0, 0) 0 ZoomStep) (0, 0) "a single stop has nowhere to go"

              for total in 1..12 do
                  for first in 0 .. total - 1 do
                      for last in first .. total - 1 do
                          for about in 0 .. total - 1 do
                              for factor in [ ZoomStep; 1.0 / ZoomStep; 0.01; 50.0 ] do
                                  let a, b = zoomSpan total (first, last) about factor
                                  Expect.isTrue (a >= 0 && a <= b && b < total) "inside the axis"

              Expect.equal (shiftSpan 10 (2, 4) 3) (5, 7) "moved"
              Expect.equal (shiftSpan 10 (2, 4) 30) (7, 9) "as far as the end"
              Expect.equal (shiftSpan 10 (2, 4) -30) (0, 2) "and the start"
          }

          test "a stretch of the plot holds the bands it touches and the points inside it" {
              let band = readoutIn (caseOf "band-bars") ChartView.whole
              Expect.equal (stopsBetween band band.Stops.[2].At band.Stops.[1].At) (Some(1, 2)) "drawn right to left"
              Expect.equal (stopsBetween band (band.X0 + 1.0) (band.X0 + 2.0)) (Some(0, 0)) "inside one band"

              let time = readoutIn (caseOf "time-uneven") ChartView.whole
              let gap = time.Stops.[2].At + 5.0, time.Stops.[3].At - 5.0
              Expect.equal (stopsBetween time (fst gap) (snd gap)) None "a stretch with no point in it"
          }

          test "a span is held as one value that reads back as itself, on every kind of axis" {
              for name, members in
                  [ "band-bars", [ "from"; "to"; "values" ]
                    "time-uneven", [ "from"; "to" ]
                    "time-instant", [ "from"; "to" ]
                    "number-scatter", [ "max"; "min" ]
                    "bins", [ "max"; "min" ] ] do
                  let case = caseOf name
                  let readout = readoutIn case ChartView.whole
                  let last = readout.Stops.Length - 1

                  for a in 0..last do
                      for b in a..last do
                          let held = windowHeld readout (Some(a, b)) None

                          match held with
                          | Some(JObj fields) -> Expect.equal (fields |> List.map fst |> List.sort) members name
                          | other -> failtestf "%s: %A" name other

                          match readWindow (fun key -> if key = "key" then held else None) case.Spec "key" with
                          | Some window ->
                              Expect.equal (stopsOf readout window) (Some(a, b)) (sprintf "%s %d-%d" name a b)
                          | None -> failtestf "%s: nothing read back" name

                  Expect.isNone (windowHeld readout None (Some(0.0, 1.0))) "no span is no value, which removes the key"
          }

          test "a selection on a scatter bounds both axes in the one value" {
              let case = caseOf "number-scatter"
              let readout = readoutIn case ChartView.whole
              let held = windowHeld readout (Some(0, 1)) (Some(3.0, 8.0))
              let read = fun _ -> held
              Expect.equal (readValueRange read "key") (Some(3.0, 8.0)) "the values"

              Expect.equal
                  (readWindow read case.Spec "key" |> Option.bind (stopsOf readout))
                  (Some(0, 1))
                  "and the span"

              let band = readoutIn (caseOf "band-bars") ChartView.whole

              Expect.equal
                  (windowHeld band (Some(0, 1)) (Some(3.0, 8.0)))
                  (windowHeld band (Some(0, 1)) None)
                  "a chart of one axis states no values"
          }

          test "a window that is not the axis's own pair is none, whatever else the key holds" {
              let line = (caseOf "time-uneven").Spec
              let scatter = (caseOf "number-scatter").Spec
              let readOf spec held = readWindow (fun _ -> held) spec "k"
              let pair a b = Some(JObj [ "from", a; "to", b ])

              Expect.isNone (readOf line None) "absent"
              Expect.isNone (readOf line (Some(JStr "2026-01-01"))) "no pair"
              Expect.isNone (readOf line (Some(JArr [ JStr "a"; JStr "b" ]))) "a list"
              Expect.isNone (readOf line (Some(JObj []))) "a control nobody has used, or has emptied"
              Expect.isNone (readOf line (Some(JObj [ "from", JStr "2026-01-01" ]))) "half of it"
              Expect.isNone (readOf line (pair (JBool true) (JStr "x"))) "not an end"
              Expect.isNone (readOf line (pair (JFloat nan) (JFloat 1.0))) "not a number"
              Expect.isNone (readOf line (pair (JObj []) (JArr []))) "of another shape"
              Expect.isNone (readOf line (pair (JStr "") (JStr "x"))) "empty"
              Expect.isNone (readOf line (Some(JObj [ "min", JFloat 1.0; "max", JFloat 2.0 ]))) "a numeric axis's pair"
              Expect.isNone (readOf scatter (pair (JFloat 1.0) (JFloat 2.0))) "and the other way about"

              Expect.isSome
                  (readOf line (Some(JObj [ "from", JStr "a"; "note", JStr "x"; "to", JStr "b"; "yMin", JStr "" ])))
                  "members it does not use are not read"
          }

          test "a date control and a time axis agree on every day, the last one included" {
              // Both ways: what the control stores is a window over whole days, and what the
              // chart stores is a pair the control shows, the same rows inside each.
              let case = caseOf "time-uneven"
              let whole = readoutIn case ChartView.whole

              let text k =
                  match whole.Stops.[k].From with
                  | ChartStop.Text t -> t
                  | other -> failtestf "%A" other

              let sources (held: obj) =
                  { BindingResolver.empty with
                      State = Map.ofList [ "days", held ] }

              let picked: DateTimeRangePair = { From = text 1; To = text 2 }

              let spec =
                  { case.Spec with
                      ViewportStateKey = Some "days" }

              match Charts.viewInState (sources (box picked)) spec with
              | { Window = Some window } ->
                  Expect.equal (stopsOf whole window) (Some(1, 2)) "both days, the last included"
              | _ -> failtest "the control's own record is a window"

              let brushed = windowHeld whole (Some(1, 2)) None |> Option.get |> box

              Expect.equal
                  (BindingResolver.dateRangeHeld (sources brushed) (Binding.State("days", None)))
                  picked
                  "and the control shows the days the chart holds"

              let half: DateTimeRangePair = { From = text 1; To = "" }
              Expect.isNone (Charts.viewInState (sources (box half)) spec).Window "one end is the whole axis"
          }

          test "a navigator joins the rows in the chart's own order" {
              let case = caseOf "time-uneven"
              let whole = readoutIn case ChartView.whole
              let joined = Fuaran.UI.Renderer.ChartExplorationControl.Navigator.joined whole
              Expect.equal (joined |> Array.choose snd) [| 0 .. case.Rows.Length - 1 |] "row after row"

              Expect.isTrue
                  (joined |> Array.pairwise |> Array.exists (fun ((a, _), (b, _)) -> b < a))
                  "which doubles back along the axis, as the line drawn above it does"
          }

          test "a planar brush is written as values the points inside it hold" {
              let readout = readoutIn (caseOf "number-scatter") ChartView.whole
              let span = 0, readout.Stops.Length - 1

              Expect.equal
                  (valuesBetween readout span (readout.YAt 160.0, readout.YAt 136.0))
                  (Some((0, 1), (138.0, 160.0)))
                  "from the least to the greatest inside"

              Expect.isNone (valuesBetween readout span (readout.YAt 1.0, readout.YAt 2.0)) "none inside"
          }

          test "a mute is undone by the same gesture, never leaves nothing, and a solo is undone too" {
              Expect.equal (toggled 3 [] 1) [ 1 ] "muted"
              Expect.equal (toggled 3 [ 1 ] 1) [] "and back"
              Expect.equal (toggled 3 [ 0; 1 ] 2) [ 0; 1 ] "the last one shown stays"
              Expect.equal (toggled 1 [] 0) [] "a chart of one keeps it"
              Expect.equal (soloed 3 [] 1) [ 0; 2 ] "alone"
              Expect.equal (soloed 3 [ 0; 2 ] 1) [] "and all again"
          }

          test "a step is said in a sentence" {
              let readout = readoutIn (caseOf "band-shares") (view [ 1 ] None)

              Expect.equal
                  (entryWords readout 0 (readout.Entries 0).[0])
                  "Mon, north: 60.0%"
                  "the share of what is shown"

              Expect.equal (shownWords readout) "2 of 3 series shown; shares are of the series shown" "which it says"
              Expect.equal (spanWords readout (0, 1)) "Mon to Tue" "a span"
              Expect.equal (spanWords readout (1, 1)) "Tue" "of one"
          }

          test "a key says one step, and none where it would be the page's" {
              let bands = readoutIn (caseOf "band-bars") ChartView.whole
              let plane = readoutIn (caseOf "number-scatter") ChartView.whole
              let last = bands.Stops.Length - 1

              let none =
                  { Shift = false
                    Control = false
                    Alt = false }

              let step at key = keyStep bands true true at key none
              Expect.equal (step None "ArrowRight") (Some(ChartKeyStep.Read(0, 0))) "in at the start"
              Expect.equal (step None "ArrowLeft") (Some(ChartKeyStep.Read(last, 0))) "in at the end"
              Expect.equal (step (Some(1, 2)) "ArrowRight") (Some(ChartKeyStep.Read(2, 2))) "along, in one series"
              Expect.equal (step (Some(1, 2)) "ArrowUp") (Some(ChartKeyStep.Read(1, 1))) "up the card"
              Expect.equal (step (Some(1, 0)) "ArrowUp") (Some(ChartKeyStep.Read(1, 0))) "and not off it"
              Expect.equal (step (Some(0, 0)) "ArrowLeft") (Some(ChartKeyStep.Read(0, 0))) "the end is the end"

              let zoomed =
                  readoutIn (caseOf "band-bars") (view [] (windowOf bands (1, 2) |> Some))

              Expect.equal
                  (keyStep zoomed true true (Some(1, 0)) "ArrowRight" none)
                  (Some(ChartKeyStep.Pan 1))
                  "past a window's edge, the window moves"

              Expect.equal (step (Some(1, 0)) "Enter") (Some ChartKeyStep.Click) "a click"
              Expect.isNone (step None "Enter") "on nothing"
              Expect.isNone (keyStep bands false false None "+" none) "a chart that does not zoom leaves + alone"
              Expect.isNone (keyStep bands false false None "Delete" none) "nor Delete"
              Expect.isNone (step None "Tab") "nor Tab, ever"
              Expect.isNone (keyStep bands true true None "ArrowLeft" { none with Alt = true }) "Alt is the browser's"

              let shift = { none with Shift = true }

              Expect.equal
                  (keyStep bands true true None "ArrowRight" shift)
                  (Some(ChartKeyStep.Grow(1, 0)))
                  "Shift grows a selection"

              Expect.isNone (keyStep bands true true None "ArrowUp" shift) "which has no height on a band axis"

              Expect.equal
                  (keyStep plane true true None "ArrowUp" shift)
                  (Some(ChartKeyStep.Grow(0, 1)))
                  "and has on a plane"

              Expect.isNone (keyStep bands true false None "ArrowRight" shift) "nor where nothing selects"
          }

          test "a wheel's small movements add up, and one notch is one step" {
              Expect.equal (wheelSteps 0.0 120.0 0) (1, 0.0) "a notch, in pixels"
              Expect.equal (wheelSteps 0.0 -3.0 1) (-1, 0.0) "in lines"
              Expect.equal (wheelSteps 0.0 10.0 0) (0, 10.0) "a trackpad's first"
              Expect.equal (wheelSteps 30.0 10.0 0) (1, 0.0) "and the one that makes it up"
          }

          test "a selection's far end may cross the end it is measured from" {
              Expect.equal (growSpan 6 2 (2, 2) 1) (2, 3) "out"
              Expect.equal (growSpan 6 2 (2, 3) -1) (2, 2) "back"
              Expect.equal (growSpan 6 2 (2, 2) -1) (1, 2) "and past it"
              Expect.equal (growSpan 6 2 (1, 2) -5) (0, 2) "to the axis' end"
              Expect.equal (widened 6 (5, 5)) (4, 5) "a window is never one place"
              Expect.equal (widened 6 (0, 0)) (0, 1) "at either end"
          }

          test "a navigator's ends keep two places between them, and its window keeps its length" {
              Expect.equal (navigated 6 (1, 3) ChartNavigatorPart.Start 9) (2, 3) "the start stops short of the end"
              Expect.equal (navigated 6 (1, 3) ChartNavigatorPart.End -9) (1, 2) "and the end of the start"
              Expect.equal (navigated 6 (1, 3) ChartNavigatorPart.Window 9) (3, 5) "the whole stops at the axis' end"
              Expect.equal (navigatorKey 50 "PageUp") (Some 5) "a tenth"
              Expect.isNone (navigatorKey 50 "Enter") "no other key"
          }

          test "a card is beside the rule, else above or below the plot, and inside the page" {
              let at rule =
                  placeCard (800.0, 600.0) (200.0, 100.0) rule 300.0 (100.0, 500.0)

              Expect.equal (at 300.0) (312.0, 250.0) "after it"
              Expect.equal (at 700.0) (488.0, 250.0) "before it"

              Expect.equal
                  (placeCard (320.0, 600.0) (200.0, 80.0) 150.0 300.0 (100.0, 500.0))
                  (50.0, 8.0)
                  "above, where neither side has room"

              Expect.equal
                  (placeCard (320.0, 600.0) (200.0, 80.0) 150.0 300.0 (40.0, 300.0))
                  (50.0, 312.0)
                  "below, where there is no room above"

              Expect.equal (cardEntries 5 0) (0, 4) "a short card lists all"
              Expect.equal (cardEntries 40 20) (14, 25) "a long one the dozen about the one read"
              Expect.equal (cardEntries 40 39) (28, 39) "to the last"
          } ]

let private overNoRows (spec: ChartSpec<obj>) =
    { spec with
        Source = Binding.Static(Some Seq.empty) }

[<Tests>]
let keyTests =
    let line = chart ChartKind.Line "x" [ "y" ]

    let refused code words spec =
        ChartFormsTests.refused code words (overNoRows spec)

    let admitted what spec =
        ChartFormsTests.admitted what (overNoRows spec)

    testList
        "Chart exploration - the keys a view is held under (Phase 3128)"
        [ test "a chart with no x axis across it holds no window (FUARAN172, FUARAN207)" {
              for kind in [ ChartKind.Pie; ChartKind.Donut; ChartKind.Heatmap ] do
                  for spec in
                      [ { chart kind "x" [ "y" ] with
                            ViewportStateKey = Some "win" }
                        { chart kind "x" [ "y" ] with
                            BrushStateKey = Some "sel" } ] do
                      refused
                          "FUARAN172"
                          (if spec.ViewportStateKey.IsSome then
                               "viewportStateKey"
                           else
                               "brushStateKey")
                          spec

              refused
                  "FUARAN172"
                  "viewportStateKey"
                  { line with
                      FacetField = Some "f"
                      ViewportStateKey = Some "win" }

              refused
                  "FUARAN207"
                  "brushStateKey"
                  { chart ChartKind.Bar "x" [ "y" ] with
                      Orientation = Orientation.Horizontal
                      BrushStateKey = Some "sel" }

              for kind in [ ChartKind.Bar; ChartKind.Line; ChartKind.Area; ChartKind.Scatter ] do
                  admitted
                      (string kind)
                      { chart kind "x" [ "y" ] with
                          ViewportStateKey = Some "win"
                          BrushStateKey = Some "sel"
                          ShowNavigator = true }
          }

          test "FUARAN215: a key is named, the tree's own, and does one job" {
              refused
                  "FUARAN215"
                  "empty viewportStateKey"
                  { line with
                      ViewportStateKey = Some " " }

              refused
                  "FUARAN215"
                  "host.win"
                  { line with
                      ViewportStateKey = Some "host.win" }

              refused "FUARAN215" "empty brushStateKey" { line with BrushStateKey = Some "" }

              refused
                  "FUARAN215"
                  "both under 'win'"
                  { line with
                      ViewportStateKey = Some "win"
                      BrushStateKey = Some "win" }

              refused "FUARAN215" "showNavigator without viewportStateKey" { line with ShowNavigator = true }
          }

          test "a sibling reads a selection by filtering, and all of it once the selection is cleared" {
              let filtered (selection: JVal option) (pred: string) (param: string list) =
                  let from =
                      param
                      |> List.map (fun name ->
                          sprintf """{"field":"%s","from":{"$type":"State","key":"sel"},"name":"%s"}""" name name)
                      |> String.concat ","

                  let binding =
                      sprintf
                          """{"id":"g","kind":{"$type":"Chart","kind":"Line","xField":"day","yFields":["load"],"source":{"$type":"Transform","params":[%s],"pipeline":[%s],"source":{"columns":{"day":{"validity":[true,true,true],"values":["2026-01-01","2026-01-03","2026-01-09"]},"load":{"validity":[true,true,true],"values":[1,2,3]}},"schema":[{"name":"day","type":"string"},{"name":"load","type":"float"}]}}}}"""
                          from
                          pred

                  match Fuaran.UI.Ops.JsonDecode.decodeNodeObj binding with
                  | Error e -> failtestf "%A" e
                  | Ok node ->
                      match node.Kind with
                      | NodeKind.Chart spec ->
                          let sources =
                              { BindingResolver.empty with
                                  State = selection |> Option.map (fun v -> "sel", box v) |> Option.toList |> Map.ofList }

                          match BindingResolver.resolve sources spec.Source with
                          | BindingResolver.Resolution.Resolved rows -> Seq.length rows
                          | other -> failtestf "%A" other
                      | _ -> failtest "a chart"

              let within =
                  """{"$type":"filter","pred":{"$type":"binary","left":{"$type":"col","name":"day"},"op":"ge","right":{"$type":"param","name":"from"}}},{"$type":"filter","pred":{"$type":"binary","left":{"$type":"col","name":"day"},"op":"le","right":{"$type":"param","name":"to"}}}"""

              let selected = Some(JObj [ "from", JStr "2026-01-01"; "to", JStr "2026-01-03" ])

              Expect.equal (filtered selected within [ "from"; "to" ]) 2 "the days inside"
              Expect.equal (filtered None within [ "from"; "to" ]) 3 "every day, once the key is gone"

              let named =
                  """{"$type":"filter","pred":{"$type":"in","expr":{"$type":"col","name":"day"},"param":"values"}}"""

              Expect.equal
                  (filtered (Some(JObj [ "values", JArr [ JStr "2026-01-09" ] ])) named [ "values" ])
                  1
                  "or by the names inside"
          }

          test "a page is drawn over the window in state, and holds no control and no key" {
              let case = caseOf "band-bars"

              let rows: Row seq =
                  [ for row in case.Rows ->
                        Seq.zip case.Columns row
                        |> Seq.choose (fun (name, cell) ->
                            cell
                            |> Option.map (fun v ->
                                name,
                                (match v with
                                 | JFloat f -> box f
                                 | JStr s -> box s
                                 | other -> box other)))
                        |> Map.ofSeq ]

              let html (spec: ChartSpec<obj>) (state: (string * JVal) list) =
                  Fuaran.UI.Renderer.Server.Render.renderWithPolicy
                      RenderPolicy.defaults
                      Fuaran.UI.Renderer.Server.Registry.empty
                      { BindingResolver.empty with
                          State = state |> List.map (fun (k, v) -> k, box v) |> Map.ofList }
                      (Fuaran.chart
                          "c"
                          { spec with
                              Source = Binding.Static(Some rows) })

              let keyed =
                  { case.Spec with
                      ViewportStateKey = Some "win"
                      BrushStateKey = Some "sel"
                      ShowNavigator = true }

              let plain = html case.Spec []
              Expect.equal (html keyed []) plain "byte for byte the chart without them"

              let zoomed = html keyed [ "win", JObj [ "from", JStr "Tue"; "to", JStr "Wed" ] ]

              Expect.notEqual zoomed plain "a window in state is drawn"
              Expect.stringContains zoomed "Zoomed to part of the axis" "and said"

              for word in [ "fuaran-chart-explore"; "<button"; "\"win\"" ] do
                  Expect.isFalse (zoomed.Contains word) (word + " is not on the page")

              Expect.equal
                  (html keyed [ "win", JObj [ "from", JStr "Wed"; "to", JStr "Tue" ] ])
                  plain
                  "a reversed window is none"
          } ]
