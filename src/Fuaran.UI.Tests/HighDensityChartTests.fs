module Fuaran.UI.Tests.HighDensityChartTests

#nowarn "3261" // `box` over a row's cells is legitimately nullable here.

// ============================================================================
//  Phase 3125 (D89) — a chart with many marks, and a chart AG Charts is asked
//  to draw.
//
//  1. THE POINT INDEX. `DrawingScene` answers which mark is under a point from
//     a uniform grid. Its answer is held to a brute-force one, every element
//     tested from the top of the paint order down, over ten thousand marks and
//     more; its cost is held by COUNTING the elements it tested, never by a
//     clock.
//  2. THE EXACT TEST. A handful of shapes whose painted points are known by
//     arithmetic, so the brute force is not the index's own mistake twice.
//  3. WHAT IS COUNTED, AND WHAT IS DECLINED. The threshold is strict, a group
//     is not an element's worth of cost, and a drawing a canvas would not paint
//     faithfully is no scene at all.
//  4. A SERVER RENDER IS AN `<svg>` whatever the mark count and the policy.
//  5. THE AG CHARTS PROJECTION, over every kind and every reason to decline,
//     against committed JSON (`fixtures/ag-chart-plan.json`).
//
//  Regenerate the fixture with `FUARAN_REGEN=1`, then commit it.
// ============================================================================

open System
open System.IO
open Expecto
open Fuaran.Core
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer

let private literal (t: TextSource) =
    match t with
    | TextSource.Literal s -> s
    | _ -> ""

let private sources = BindingResolver.empty

let private sceneOf (drawing: DrawingSpec) : DrawingScene.Scene option =
    DrawingScene.ofDrawing sources literal drawing

let private need (what: string) (value: 'T option) : 'T =
    match value with
    | Some v -> v
    | None -> failtestf "%s: nothing to test" what

/// Text as the shipped metrics measure it; the browser half measures its own.
let private extentOf (scene: DrawingScene.Scene) (look: int) (text: string) : DrawingScene.TextExtent =
    let size = scene.Looks.[look].FontSize |> Option.defaultValue 16.0

    { Width = Fuaran.UI.TextMetrics.width size text
      Ascent = 0.8 * size
      Descent = 0.2 * size }

/// A fixed sequence of numbers in [0, 1): the same probes on every run.
let private sequence (seed: int) : unit -> float =
    let mutable state = uint32 seed

    fun () ->
        state <- state * 1664525u + 1013904223u
        float state / 4294967296.0

/// The answer without an index: every element, from the last painted down.
let private bruteForce (scene: DrawingScene.Scene) (extent: int -> string -> DrawingScene.TextExtent) x y : int option =
    let mutable found = None
    let mutable i = scene.Items.Length - 1

    while found.IsNone && i >= 0 do
        if DrawingScene.covers extent scene scene.Items.[i] x y then
            found <- Some i

        i <- i - 1

    found

// ── The charts ───────────────────────────────────────────────────────────────

let private chart (kind: ChartKind) (yFields: string list) : ChartSpec<obj> =
    { Defaults.chart with
        Kind = kind
        XField = "x"
        YFields = yFields }

let private lowered (spec: ChartSpec<obj>) (rows: Row list) : DrawingSpec =
    match Charts.tryLower spec rows with
    | Ok drawing -> drawing
    | Error refusal -> failtestf "the chart was refused: %A" refusal

/// Two series over `n` rows, so a chart passes 10,000 marks inside the cap on
/// one series' points.
let private cloud (n: int) : Row list =
    let next = sequence 7

    [ for _ in 1..n ->
          Map.ofList
              [ "x", box (Math.Round(next () * 1000.0, 3))
                "a", box (Math.Round(next () * 500.0, 3))
                "b", box (Math.Round(300.0 + next () * next () * 200.0, 3))
                "s", box (1.0 + next () * 40.0) ] ]

let private categories (n: int) : Row list =
    let next = sequence 11

    [ for i in 1..n ->
          Map.ofList
              [ "x", box (sprintf "c%05d" i)
                "a", box (10.0 + next () * 90.0)
                "b", box (10.0 + next () * 90.0) ] ]

let private style = Defaults.drawStyle

let private filled (colour: string) =
    { style with
        Fill = Some(Binding.Static(Some colour)) }

let private stroked (colour: string) (width: float) =
    { style with
        Fill = Some(Binding.Static(Some "none"))
        Stroke = Some(Binding.Static(Some colour))
        StrokeWidth = Some(Binding.Static(Some width)) }

let private at (x: float) (y: float) : DrawPoint = { X = x; Y = y }

let private drawing (shapes: Shape list) : DrawingSpec =
    { Defaults.drawing with
        ViewBox =
            { MinX = 0.0
              MinY = 0.0
              Width = 1000.0
              Height = 600.0 }
        Shapes = shapes }

/// Every element kind the emitter draws, thousands of each, over and under one
/// another, some in groups.
let private everyShape (n: int) : DrawingSpec =
    let next = sequence 23
    let across () = next () * 1000.0
    let down () = next () * 600.0
    let point () : DrawPoint = at (across ()) (down ())

    let near (p: DrawPoint) =
        at (p.X + next () * 30.0 - 15.0) (p.Y + next () * 30.0 - 15.0)

    let shape (i: int) =
        let paint =
            if i % 3 = 0 then
                stroked "#111" (1.0 + next () * 4.0)
            else
                filled "#456"

        let paint = { paint with MarkId = Some(string i) }
        let p = point ()

        match i % 9 with
        | 0 -> Shape.Rectangle(p.X, p.Y, 4.0 + next () * 12.0, 4.0 + next () * 12.0, None, paint)
        | 1 -> Shape.Rectangle(p.X, p.Y, 14.0, 9.0, Some 3.0, paint)
        | 2 -> Shape.Circle(p.X, p.Y, 1.0 + next () * 6.0, paint)
        | 3 -> Shape.Ellipse(p.X, p.Y, 7.0, 3.0, paint)
        | 4 -> Shape.Line(p.X, p.Y, p.X + 20.0, p.Y - 8.0, stroked "#222" 3.0)
        | 5 -> Shape.Polyline([ p; near p; near p ], stroked "#333" 2.0)
        | 6 -> Shape.Polygon([ p; near p; near p; near p ], paint)
        | 7 ->
            Shape.Curve(
                [ CurveCommand.MoveTo p
                  CurveCommand.CubicTo(near p, near p, near p)
                  CurveCommand.QuadraticTo(near p, near p)
                  CurveCommand.Close ],
                paint
            )
        | _ ->
            Shape.Label(
                p.X,
                p.Y,
                TextSource.Literal "Label",
                { filled "#000" with
                    FontSize = Some 11.0
                    TextAnchor = Some(if i % 2 = 0 then TextAnchor.Middle else TextAnchor.End)
                    Rotation = Some(float (i % 90)) }
            )

    let shapes = [ for i in 1..n -> shape i ]

    drawing (
        // What spans the drawing: gridlines and a wash, listed apart.
        [ for i in 0..20 -> Shape.Line(0.0, float i * 30.0, 1000.0, float i * 30.0, stroked "#ddd" 1.0) ]
        @ [ Shape.Group(
                shapes |> List.take (n / 2),
                { filled "#789" with
                    MarkId = Some "group" }
            ) ]
        @ [ Shape.Rectangle(100.0, 100.0, 800.0, 40.0, None, filled "#eee") ]
        @ List.skip (n / 2) shapes
    )

/// Hold the index to the brute force at `probes` points in the drawing (and a
/// little outside it), and answer the most and the mean elements tested.
let private agrees (name: string) (probes: int) (spec: DrawingSpec) : int * float =
    let scene = sceneOf spec |> need name
    Expect.isGreaterThan scene.Items.Length 10000 (name + ": more than 10,000 marks")
    let extent = extentOf scene
    let index = DrawingScene.index extent scene
    let next = sequence 101
    let box = scene.ViewBox
    let mutable most = 0
    let mutable total = 0
    let mutable hits = 0

    for i in 1..probes do
        let x, y =
            if i % 2 = 0 then
                box.MinX + (next () * 1.1 - 0.05) * box.Width, box.MinY + (next () * 1.1 - 0.05) * box.Height
            else
                // Beside a mark, so a dense and a sparse chart are both hit.
                match scene.Items.[int (next () * float scene.Items.Length)].Geometry with
                | DrawingScene.Geometry.Ellipse(cx, cy, rx, ry) ->
                    cx + (next () * 3.0 - 1.5) * rx, cy + (next () * 3.0 - 1.5) * ry
                | DrawingScene.Geometry.Rect(rx, ry, w, h, _, _) ->
                    rx + (next () * 1.4 - 0.2) * w, ry + (next () * 1.4 - 0.2) * h
                | DrawingScene.Geometry.Text(tx, ty, _, _) -> tx + next () * 6.0 - 3.0, ty - next () * 6.0
                | DrawingScene.Geometry.Line(x1, y1, x2, y2) ->
                    let t = next ()
                    x1 + t * (x2 - x1), y1 + t * (y2 - y1) + next () * 4.0 - 2.0
                | DrawingScene.Geometry.Path(_, runs) ->
                    runs.[0].Xs.[0] + next () * 4.0, runs.[0].Ys.[0] + next () * 4.0

        let struct (found, tested) = DrawingScene.hitCounting index x y
        most <- max most tested
        total <- total + tested

        if found.IsSome then
            hits <- hits + 1

        Expect.equal found (bruteForce scene extent x y) (sprintf "%s: the mark at (%f, %f)" name x y)

    Expect.isGreaterThan hits (probes / 10) (name + ": the probes land on marks")
    most, float total / float probes

let private oneShape (shape: Shape) (x: float) (y: float) : bool =
    let scene = drawing [ shape ] |> sceneOf |> need "one shape"
    DrawingScene.covers (extentOf scene) scene scene.Items.[0] x y

[<Tests>]
let sceneTests =
    testList
        "Phase 3125 — a chart with many marks, on a canvas"
        [ test "the index and a brute force name the same mark: a scatter of 11,000 points" {
              let most, mean =
                  agrees "scatter" 2000 (lowered (chart ChartKind.Scatter [ "a"; "b" ]) (cloud 5500))

              // The cost, in elements tested. A brute force tests 5,500 on average.
              Expect.isLessThan mean 60.0 "a query tests a few dozen elements on average"
              Expect.isLessThan most 300 "and never a large part of the chart"
          }

          test "the index and a brute force name the same mark: sized points" {
              let spec =
                  { chart ChartKind.Scatter [ "a"; "b" ] with
                      SizeField = Some "s" }

              agrees "bubbles" 1000 (lowered spec (cloud 5500)) |> ignore
          }

          test "the index and a brute force name the same mark: 11,000 stacked bars" {
              let spec =
                  { chart ChartKind.Bar [ "a"; "b" ] with
                      Stacked = true }

              agrees "bars" 1000 (lowered spec (categories 5500)) |> ignore
          }

          test "the index and a brute force name the same mark: every element kind, grouped and turned" {
              let _, mean = agrees "every shape" 1500 (everyShape 10800)
              Expect.isLessThan mean 120.0 "with the wide elements read on every query"
          }

          test "an element spanning more cells than the bound is kept apart, not listed in each" {
              let scene = everyShape 10800 |> sceneOf |> need "every shape"
              let index = DrawingScene.index (extentOf scene) scene

              Expect.isLessThanOrEqual
                  (DrawingScene.entries index)
                  (scene.Items.Length * DrawingScene.MaxCellsPerItem)
                  "the bound on the index"

              Expect.isGreaterThanOrEqual (DrawingScene.wide index) 1 "the wash is one"

              Expect.isLessThanOrEqual
                  (DrawingScene.cells index)
                  (scene.Items.Length * DrawingScene.MaxGridCellsPerItem)
                  "the bound on the grid"
          }

          test "an element is hit where it is painted" {
              let hit shape x y = oneShape shape x y
              let square = Shape.Rectangle(10.0, 10.0, 20.0, 20.0, None, filled "#000")
              Expect.isTrue (hit square 10.0 10.0) "a corner"
              Expect.isFalse (hit square 30.5 20.0) "past the side"

              let outline = Shape.Rectangle(10.0, 10.0, 20.0, 20.0, None, stroked "#000" 4.0)
              Expect.isFalse (hit outline 20.0 20.0) "an unfilled middle is not painted"
              Expect.isTrue (hit outline 8.5 8.5) "a square corner's stroke reaches its mitre"
              Expect.isTrue (hit outline 11.5 20.0) "half the stroke is inside"

              let rounded = Shape.Rectangle(0.0, 0.0, 40.0, 40.0, Some 10.0, filled "#000")
              Expect.isFalse (hit rounded 1.0 1.0) "outside a rounded corner"
              Expect.isTrue (hit rounded 3.0 3.0) "inside it"

              let line = Shape.Line(0.0, 0.0, 10.0, 0.0, stroked "#000" 2.0)
              Expect.isTrue (hit line 5.0 0.9) "within half the width"
              Expect.isFalse (hit line 10.5 0.0) "a line's end is cut square"

              let path = Shape.Polyline([ (at 0.0 0.0); (at 10.0 0.0) ], stroked "#000" 2.0)

              Expect.isTrue (hit path 10.5 0.0) "a path's end is round"

              let turned =
                  Shape.Label(
                      100.0,
                      100.0,
                      TextSource.Literal "Rotated",
                      { filled "#000" with
                          FontSize = Some 10.0
                          Rotation = Some 90.0 }
                  )

              Expect.isTrue (hit turned 102.0 110.0) "text turned a quarter runs down from its anchor"
              Expect.isFalse (hit turned 110.0 98.0) "and not along"

              let ring =
                  Shape.Curve(
                      [ CurveCommand.MoveTo(at 0.0 0.0)
                        CurveCommand.LineTo(at 30.0 0.0)
                        CurveCommand.LineTo(at 30.0 30.0)
                        CurveCommand.LineTo(at 0.0 30.0)
                        CurveCommand.Close
                        CurveCommand.MoveTo(at 10.0 10.0)
                        CurveCommand.LineTo(at 10.0 20.0)
                        CurveCommand.LineTo(at 20.0 20.0)
                        CurveCommand.LineTo(at 20.0 10.0)
                        CurveCommand.Close ],
                      filled "#000"
                  )

              Expect.isTrue (hit ring 5.0 5.0) "in the ring"
              Expect.isFalse (hit ring 15.0 15.0) "in its hole, which winds the other way"

              Expect.isFalse
                  (hit (Shape.Rectangle(0.0, 0.0, 10.0, 0.0, None, stroked "#000" 4.0)) 5.0 0.0)
                  "a rectangle with no height is not rendered"
          }

          test "a hit names the mark and the tip the `<svg>`'s element carries, or its group's" {
              let shape =
                  { filled "#000" with
                      Tip = Some(TextSource.Literal "own") }

              let scene =
                  { drawing
                        [ Shape.Group(
                              [ Shape.Circle(10.0, 10.0, 5.0, filled "#000")
                                Shape.Circle(50.0, 10.0, 5.0, shape) ],
                              { style with
                                  MarkId = Some "a|b"
                                  Tip = Some(TextSource.Literal "group") }
                          )
                          Shape.Circle(90.0, 10.0, 5.0, filled "#000") ] with
                      Title = Some(TextSource.Literal "Chart") }
                  |> sceneOf
                  |> need "tips"

              let index = DrawingScene.index (extentOf scene) scene

              let at x =
                  DrawingScene.hit index x 10.0 |> Option.map (fun i -> i.MarkId, i.Tip)

              Expect.equal (at 10.0) (Some("a|b", "group")) "the group's"
              Expect.equal (at 50.0) (Some("a|b", "own")) "its own tip over the group's"
              Expect.equal (at 90.0) (Some("", "Chart")) "the drawing's title, and no mark"
              Expect.equal (at 70.0) None "nothing is painted there"
          }

          test "the threshold is strict, and a group costs nothing" {
              let circles n =
                  [ for i in 1..n -> Shape.Circle(float i, 0.0, 1.0, filled "#000") ]

              let spec = drawing [ Shape.Group(circles 3, style); Shape.Group(circles 2, style) ]
              Expect.isFalse (DrawingSvg.marksExceed 5 spec) "at the threshold"
              Expect.isTrue (DrawingSvg.marksExceed 4 spec) "one past it"
              Expect.isFalse (DrawingSvg.marksExceed 0 (drawing [])) "an empty drawing"

              Expect.equal
                  RenderPolicy.defaults.MarkSurface
                  (MarkSurfacePolicy.CanvasAbove 5000)
                  "the shipped threshold is 5,000"
          }

          test "a drawing a canvas would not paint faithfully is no scene" {
              let half (s: DrawStyle) =
                  { s with
                      Opacity = Some(Binding.Static(Some 0.5)) }

              let circle s = Shape.Circle(1.0, 1.0, 1.0, s)

              let none what shapes =
                  Expect.isNone (sceneOf (drawing shapes)) what

              none "a translucent group" [ Shape.Group([ circle (filled "#000") ], half style) ]

              none
                  "a translucent element that fills and strokes"
                  [ circle
                        { half (stroked "#000" 1.0) with
                            Fill = Some(Binding.Static(Some "#fff")) } ]

              none
                  "a path stroked by its group alone"
                  [ Shape.Group([ Shape.Polygon([ (at 0.0 0.0) ], filled "#000") ], stroked "#000" 1.0) ]

              let rec nest depth =
                  if depth = 0 then
                      circle (filled "#000")
                  else
                      Shape.Group([ nest (depth - 1) ], style)

              none "shapes nested past the limit" [ nest (WireLimits.MaxDepth + 1) ]

              Expect.isNone
                  (sceneOf
                      { drawing [ circle (filled "#000") ] with
                          Style = half style })
                  "a translucent drawing"

              Expect.isSome (sceneOf (drawing [ circle (half (filled "#000")) ])) "a translucent fill alone paints"
          }

          test "every chart kind lowers to a drawing a canvas paints" {
              let rows = categories 12

              for kind in
                  [ ChartKind.Bar
                    ChartKind.Line
                    ChartKind.Area
                    ChartKind.Pie
                    ChartKind.Scatter ] do
                  let rows = if kind = ChartKind.Scatter then cloud 12 else rows
                  Expect.isSome (sceneOf (lowered (chart kind [ "a"; "b" ]) rows)) (sprintf "%A" kind)

              let interval =
                  { chart ChartKind.Line [ "a" ] with
                      Interval = Some { Low = "x"; High = "a" }
                      WithheldField = Some "b" }

              Expect.isSome (sceneOf (lowered interval (cloud 12))) "an interval band"

              let cells: Row list =
                  [ for i in 1..4 do
                        for j in 1..4 do
                            Map.ofList [ "x", box (string i); "r", box (string j); "v", box (float (i * j)) ] ]

              Expect.isSome (sceneOf (lowered (chart ChartKind.Heatmap [ "r"; "v" ]) cells)) "a heatmap"
          }

          test "a server render is an `<svg>` whatever the mark count and the policy" {
              let node n =
                  Fuaran.chart
                      "dense"
                      { chart ChartKind.Scatter [ "a" ] with
                          Source = Binding.Static(Some(Seq.ofList (cloud n))) }

              let html = Fuaran.UI.Renderer.Server.Render.render sources (node 5200)
              Expect.stringContains html "<svg class=\"fuaran-drawing\"" "the drawing"
              Expect.isFalse (html.Contains "<canvas") "no canvas"
              Expect.isGreaterThan (html.Split("<circle ").Length - 1) 5000 "every point is an element"
          }

          test "a surface is no larger than a browser will paint" {
              let struct (w, h) = DrawingScene.backing 640.0 400.0 2.0
              Expect.equal (w, h) (1280, 800) "the box at its density"
              let struct (w, h) = DrawingScene.backing 5000.0 3000.0 4.0
              Expect.isLessThanOrEqual (float w * float h) (DrawingScene.MaxPixels * 1.001) "the pixel limit"
              Expect.floatClose Accuracy.low (float w / float h) (5.0 / 3.0) "at the box's proportion"
              let struct (w, _) = DrawingScene.backing 30000.0 10.0 1.0
              Expect.isLessThanOrEqual (float w) DrawingScene.MaxSide "the side limit"
          }

          test "a drawing is the same scene twice only when it says every value itself" {
              let bound: DrawStyle =
                  { style with
                      Fill = Some(Binding.State("colour", None)) }

              Expect.isTrue (DrawingScene.isStatic (everyShape 20)) "literal"

              Expect.isFalse
                  (DrawingScene.isStatic (drawing [ Shape.Group([ Shape.Circle(1.0, 1.0, 1.0, bound) ], style) ]))
                  "bound"
          } ]

// ── The AG Charts projection ─────────────────────────────────────────────────

let private kinds =
    [ ChartKind.Line
      ChartKind.Bar
      ChartKind.Area
      ChartKind.Pie
      ChartKind.Scatter
      ChartKind.Heatmap ]

let private agRows: Row list =
    [ Map.ofList
          [ "x", box "Mar"
            "a", box 3.0
            "b", box 30.5
            "lo", box 2.0
            "hi", box 4.0
            "n", box 3.0 ]
      Map.ofList
          [ "x", box "Jan"
            "a", box 1.0
            "b", box 10.5
            "lo", box 0.5
            "hi", box 1.5
            "n", box 1.0 ]
      // A missing value is a gap, not a zero.
      Map.ofList [ "x", box "Feb"; "b", box 20.5; "lo", box 1.0; "n", box 2.0 ] ]

let private heatRows: Row list =
    [ Map.ofList [ "x", box "Mon"; "a", box "am"; "b", box 4.0 ]
      Map.ofList [ "x", box "Mon"; "a", box "pm"; "b", box 7.0 ]
      Map.ofList [ "x", box "Tue"; "a", box "am"; "b", box 1.0 ] ]

let private agCase (name: string) (spec: ChartSpec<obj>) (rows: Row list) = name, spec, rows

let private base' (kind: ChartKind) =
    let spec = chart kind [ "a"; "b" ]

    if kind = ChartKind.Scatter then
        { spec with XField = "n" }
    else
        spec

/// One change to a chart for every field and channel `ChartSpec` has that a
/// drawing reads.
let private changes: (string * (ChartSpec<obj> -> ChartSpec<obj>)) list =
    [ "plain", id
      "withheld", (fun s -> { s with WithheldField = Some "w" })
      "path", (fun s -> { s with PathField = Some "n" })
      "facet", (fun s -> { s with FacetField = Some "x" })
      "interval",
      (fun s ->
          { s with
              YFields = List.truncate 1 s.YFields
              Interval = Some { Low = "lo"; High = "hi" } })
      "size", (fun s -> { s with SizeField = Some "n" })
      "temporal",
      (fun s ->
          { s with
              XScale = Some ChartXScale.Temporal })
      "annotated",
      (fun s ->
          { s with
              Annotations = Some [ ChartAnnotation.ReferenceLine(2.0, None) ] })
      "value format",
      (fun s ->
          { s with
              ValueFormat = Some(Format.Percent None) })
      "data labels",
      (fun s ->
          { s with
              DataLabels = Some ChartDataLabels.Ends })
      "titled",
      (fun s ->
          { s with
              Title = Some(TextSource.Literal "Sales")
              Subtitle = Some(TextSource.Literal "GBP")
              XTitle = Some(TextSource.Literal "Month")
              YTitle = Some(TextSource.Literal "Value") })
      "stacked", (fun s -> { s with Stacked = true })
      "sorted",
      (fun s ->
          { s with
              SortBy =
                  Some
                      { Field = "b"
                        Direction = SortDirection.Asc } })
      "horizontal",
      (fun s ->
          { s with
              Orientation = Orientation.Horizontal
              XTitle = Some(TextSource.Literal "Month")
              YTitle = Some(TextSource.Literal "Value") })
      "no legend",
      (fun s ->
          { s with
              LegendPosition = Some ChartLegendPosition.None })
      "series read off the rows", (fun s -> { s with YFields = [] })
      "series stated one by one",
      (fun s ->
          { s with
              YFields = []
              Series = Some(s.YFields |> List.map Defaults.chartSeries) })
      "shares",
      (fun s ->
          { s with
              Stacked = true
              Normalized = true })
      "fact ids", (fun s -> { s with FactField = Some "x" })
      "instants",
      (fun s ->
          { s with
              XScale = Some ChartXScale.Instant })
      "from zero, said",
      (fun s ->
          { s with
              YScale = Some ChartYScale.IncludeZero })
      "logarithmic",
      (fun s ->
          { s with
              YScale = Some ChartYScale.Log10 })
      "curved",
      (fun s ->
          { s with
              Curve = Some CurveMethod.MonotoneCubic })
      "marked", (fun s -> { s with Markers = true })
      "zoomable",
      (fun s ->
          { s with
              ViewportStateKey = Some "window" })
      "brushable",
      (fun s ->
          { s with
              BrushStateKey = Some "selection" })
      "navigated", (fun s -> { s with ShowNavigator = true })
      "draggable",
      (fun s ->
          { s with
              Handles = [ Fuaran.movableLine "Target" "target" (0.0, 60.0) 25.0 ] })
      "names at the ends",
      (fun s ->
          { s with
              LegendPosition = Some ChartLegendPosition.EndsWithSeries }) ]

let private agCases: (string * ChartSpec<obj> * Row list) list =
    [ for kind in kinds do
          let rows = if kind = ChartKind.Heatmap then heatRows else agRows

          for name, change in changes do
              agCase (sprintf "%A, %s" kind name) (change (base' kind)) rows

      agCase "Bar, a category twice" (base' ChartKind.Bar) (agRows @ [ agRows.[0] ])

      agCase
          "Heatmap, a declared scale"
          { base' ChartKind.Heatmap with
              Scale = Some(ChartScale.Sequential(None, None)) }
          heatRows

      agCase
          "Bar, more numeric columns than a chart draws"
          (chart ChartKind.Bar [])
          [ Map.ofList (("x", box "p") :: [ for i in 1..40 -> sprintf "c%02d" i, box (float i) ]) ]

      agCase "Donut" (base' ChartKind.Donut) agRows

      agCase
          "Histogram"
          { chart ChartKind.Histogram [ "n" ] with
              BinEndField = Some "hi" }
          agRows

      agCase "BoxPlot" (chart ChartKind.BoxPlot [ "lo"; "a"; "a"; "hi"; "hi" ]) agRows
      agCase "RangeBar" (chart ChartKind.RangeBar [ "lo"; "hi" ]) agRows
      agCase "Treemap" (chart ChartKind.Treemap [ "a" ]) agRows
      agCase "Sankey" (chart ChartKind.Sankey [ "x"; "a" ]) agRows
      agCase "Choropleth" (chart ChartKind.Choropleth [ "a" ]) agRows
      agCase "Fan" (chart ChartKind.Fan [ "a" ]) agRows
      agCase "NestedFunnel" (chart ChartKind.NestedFunnel [ "a" ]) agRows
      agCase "Dumbbell" (chart ChartKind.Dumbbell [ "a" ]) agRows
      agCase "Waterfall" (chart ChartKind.Waterfall [ "a" ]) agRows
      agCase "Slope" (chart ChartKind.Slope [ "a" ]) agRows
      agCase "CorrespondenceMap" (chart ChartKind.CorrespondenceMap [ "a" ]) agRows

      agCase
          "Bar, two channels AG has none of"
          { base' ChartKind.Bar with
              WithheldField = Some "w"
              FacetField = Some "x" }
          agRows ]

let private jsonOf (result: Result<AgChartPlan.AgChartOptionsModel, AgChartPlan.FallbackReason list>) : JVal =
    // An absent part is written as no member.
    let text (name: string) (t: string option) =
        t |> Option.map (fun t -> name, JStr t) |> Option.toList

    match result with
    | Error reasons -> JObj([ "fallback", JArr [ for r in reasons -> JStr(AgChartPlan.FallbackReason.code r) ] ])
    | Ok model ->
        let series (s: AgChartPlan.AgSeries) =
            match s with
            | AgChartPlan.AgSeries.Pie(angle, legend) ->
                JObj([ "type", JStr "pie"; "angleKey", JStr angle; "legendItemKey", JStr legend ])
            | AgChartPlan.AgSeries.Heatmap(x, y, colour, range) ->
                JObj(

                    [ "type", JStr "heatmap"
                      "xKey", JStr x
                      "yKey", JStr y
                      "colorKey", JStr colour
                      "colorRange", JArr(List.map JStr range) ]
                )
            | AgChartPlan.AgSeries.Cartesian(kind, x, y, stacked, horizontal, errorBar) ->
                JObj(

                    [ "type", JStr kind
                      "xKey", JStr x
                      "yKey", JStr y
                      "stacked", JBool stacked
                      "horizontal", JBool horizontal
                      match errorBar with
                      | Some bar -> "errorBar", JArr [ JStr bar.YLowerKey; JStr bar.YUpperKey ]
                      | None -> () ]
                )

        JObj(

            (text "title" model.Title
             @ text "subtitle" model.Subtitle
             @ text "legend" model.Legend
             @ [ "axes",
                 JArr
                     [ for a in model.Axes ->
                           JObj([ "key", JStr a.Key; "type", JStr a.AxisType; "title", JStr a.Title ]) ]
                 "series", JArr(List.map series model.Series)
                 "data",
                 JArr
                     [ for d in model.Data ->
                           JObj(

                               [ for name, cell in d.Cells ->
                                     name,
                                     (match cell with
                                      | AgChartPlan.AgCell.Number n -> JFloat n
                                      | AgChartPlan.AgCell.Text t -> JStr t) ]
                           ) ] ])
        )

let private capabilities =
    [ "community", AgChartPlan.ChartBackendCapability.Community
      "enterprise", AgChartPlan.ChartBackendCapability.Enterprise ]

let private projected capability (spec: ChartSpec<obj>) rows =
    AgChartPlan.project capability literal [] spec rows

let private fixture =
    lazy
        (let line (name, spec, rows) =
            Canonical.write
                Rendering.CrossHost
                (JObj(
                    (("case", JStr name)
                     :: [ for label, capability in capabilities -> label, jsonOf (projected capability spec rows) ])
                ))

         "[\n" + String.concat ",\n" (List.map line agCases) + "\n]\n")

[<Tests>]
let agChartTests =
    testList
        "Phase 3125 — what AG Charts is asked to draw"
        [ test "every kind and channel projects to the committed answer" {
              if Environment.GetEnvironmentVariable "FUARAN_REGEN" = "1" then
                  let target = Path.Combine(__SOURCE_DIRECTORY__, "fixtures", "ag-chart-plan.json")

                  File.WriteAllText(target, fixture.Value)
              else
                  let path = Path.Combine(AppContext.BaseDirectory, "fixtures", "ag-chart-plan.json")

                  let committed = (File.ReadAllText path).Replace("\r\n", "\n")

                  for expected, actual in
                      List.zip (List.ofArray (committed.Split '\n')) (List.ofArray (fixture.Value.Split '\n')) do
                      Expect.equal actual expected "the projection (FUARAN_REGEN=1 rewrites the fixture)"
          }

          test "every reason to decline is reached by a case" {
              let reached =
                  set
                      [ for _, spec, rows in agCases do
                            for _, capability in capabilities do
                                match projected capability spec rows with
                                | Error reasons -> yield! List.map AgChartPlan.FallbackReason.code reasons
                                | Ok _ -> () ]

              let incomplete =
                  projected AgChartPlan.ChartBackendCapability.Enterprise (chart ChartKind.Heatmap [ "a" ]) heatRows

              Expect.equal
                  incomplete
                  (Error [ AgChartPlan.FallbackReason.IncompleteHeatmap ])
                  "a heatmap with no value field"

              let all =
                  FSharp.Reflection.FSharpType.GetUnionCases typeof<AgChartPlan.FallbackReason>
                  |> Array.length

              Expect.equal reached.Count all "no reason is untested, and no two share a code"
          }

          test "a channel AG has nothing for declines on every kind, under either package" {
              for kind in kinds do
                  for channel in [ "withheld"; "path"; "facet" ] do
                      let change = changes |> List.find (fun (n, _) -> n = channel) |> snd

                      for label, capability in capabilities do
                          Expect.isError
                              (projected capability (change (base' kind)) agRows)
                              (sprintf "%A, %s, %s" kind channel label)
          }

          test "every member of a chart has been weighed against what AG draws" {
              // A member added to `ChartSpec` stops here until D89's table and
              // `AgChartPlan.project` say what an AG host does with it.
              Expect.equal
                  (FSharp.Reflection.FSharpType.GetRecordFields typeof<ChartSpec<obj>>
                   |> Array.map _.Name
                   |> set)
                  (set
                      [ "Kind"
                        "Source"
                        "XField"
                        "YFields"
                        "Stacked"
                        "Orientation"
                        "SortBy"
                        "Title"
                        "Subtitle"
                        "XTitle"
                        "YTitle"
                        "LegendPosition"
                        "OnPointClick"
                        // The table's export is the renderer's, beside any surface.
                        "Exportable"
                        // Read with `Series` alone, which is declined.
                        "Y2Title"
                        "Y2Format"
                        "Y2Scale"
                        // A donut's and a histogram's, which are declined as kinds.
                        "InnerRadius"
                        "CentreLabel"
                        "BinEndField"
                        // A box plot's, a treemap's, a map's and Phase 2656's statistical kinds,
                        // which are declined as kinds too.
                        "OutlierField"
                        "GroupField"
                        "Regions"
                        "Series2"
                        "Stages"
                        "FunnelBase"
                        "Steps"
                        "MoverThreshold"
                        "RowField"
                        "ColumnField"
                        "Inertia"
                        // Declined, on some kind or package.
                        "Series"
                        "Normalized"
                        "FactField"
                        "WithheldField"
                        "PathField"
                        "FacetField"
                        "Interval"
                        "SizeField"
                        "XScale"
                        "Annotations"
                        "ValueFormat"
                        "DataLabels"
                        "Scale"
                        "YScale"
                        "Curve"
                        "Markers"
                        "ViewportStateKey"
                        "BrushStateKey"
                        "ShowNavigator"
                        "Handles" ])
                  "the members `project` reads"
          }

          test "a community host's heatmap is the first-party lowering's to draw" {
              Expect.equal
                  (projected AgChartPlan.ChartBackendCapability.Community (base' ChartKind.Heatmap) heatRows)
                  (Error [ AgChartPlan.FallbackReason.EnterpriseSeries ChartKind.Heatmap ])
                  "it used to be handed to AG, which drew an empty box"

              Expect.equal
                  AgAdapter.defaultOptions.ChartCapability
                  AgChartPlan.ChartBackendCapability.Community
                  "and Community is what a host has until it says otherwise"
          }

          test "a datum stands for its row, in the drawing's order" {
              let spec =
                  { base' ChartKind.Bar with
                      SortBy =
                          Some
                              { Field = "b"
                                Direction = SortDirection.Asc } }

              match projected AgChartPlan.ChartBackendCapability.Community spec agRows with
              | Ok model ->
                  Expect.equal (model.Data |> List.map _.Row) (Charts.sortedRows spec agRows) "the rows themselves"
              | Error reasons -> failtestf "declined: %A" reasons
          } ]
