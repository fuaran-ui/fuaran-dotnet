module Fuaran.UI.Tests.ChartTimeBarsTests

// ============================================================================
//  Phase 3130 (D95) — bars on an axis of dates or instants stand inside the plot: the
//  axis's ends are half a slot in from the plot's, as a band axis's categories are.
// ============================================================================

open Expecto
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open Fuaran.UI.ChartExploration
open Fuaran.UI.Tests.ChartGoldens

let private monthly (count: int) : string list =
    [ for i in 0 .. count - 1 -> sprintf "%04d-%02d-01" (2026 + i / 12) (i % 12 + 1) ]

let private days (count: int) : string list =
    [ for i in 0 .. count - 1 -> sprintf "2026-03-%02d" (i + 1) ]

let private hours (count: int) : string list =
    [ for i in 0 .. count - 1 -> sprintf "2026-03-01T%02d:00Z" i ]

let private case (scale: ChartXScale) (edit: ChartSpec<obj> -> ChartSpec<obj>) (dates: string list) : Case =
    { Name = "bars"
      Spec =
        edit
            { Defaults.chart with
                Kind = ChartKind.Bar
                XField = "at"
                YFields = [ "a"; "b" ]
                XScale = Some scale }
      Columns = [ "at"; "a"; "b"; "site" ]
      Rows =
        dates
        |> List.mapi (fun i at ->
            [ t at
              n (3.0 + float (i % 5))
              n (9.0 - float (i % 4))
              t (if i % 3 = 0 then "Leeds" else "York") ]) }

let private readout (view: ChartView) (case: Case) : ChartReadout =
    (Charts.stage case.Spec (rowsOf case)).Readout(view, Charts.ChartStyle.defaults).Value

let private drawing (view: ChartView) (case: Case) : DrawingSpec =
    match (Charts.stage case.Spec (rowsOf case)).LowerView(view, Charts.ChartStyle.defaults) with
    | Ok drawing -> drawing
    | Error refusal -> failtestf "%A" refusal

let private one (spec: ChartSpec<obj>) = { spec with YFields = [ "a" ] }

let private shapesOfChart: (string * (ChartSpec<obj> -> ChartSpec<obj>)) list =
    [ "one series", one
      "grouped", id
      "stacked", (fun spec -> { spec with Stacked = true })
      "shares",
      (fun spec ->
          { spec with
              Stacked = true
              Normalized = true })
      "bars beside a line",
      (fun spec ->
          { spec with
              YFields = []
              Series =
                  Some
                      [ Defaults.chartSeries "a"
                        { Defaults.chartSeries "b" with
                            Kind = Some ChartSeriesKind.Line } ] }) ]

let private inside (what: string) (view: ChartView) (case: Case) =
    let axis = readout view case
    let drawn = bars (drawing view case)
    Expect.isNonEmpty drawn (what + ": it draws bars")

    for mark, (x, _, w, _), _ in drawn do
        Expect.isGreaterThanOrEqual x axis.X0 (sprintf "%s: %s starts inside the plot" what mark)
        Expect.isLessThanOrEqual (x + w) axis.X1 (sprintf "%s: %s ends inside the plot" what mark)

[<Tests>]
let tests =
    testList
        "Bars on a time axis (Phase 3130, D95)"
        [ test "the first and last bar stand inside the plot, over any span and beside a line" {
              for shape, edit in shapesOfChart do
                  for scale, dates, spans in
                      [ ChartXScale.Temporal, monthly, [ 1; 2; 3; 24; 120 ]
                        ChartXScale.Temporal, days, [ 1; 2; 7; 31 ]
                        ChartXScale.Instant, hours, [ 1; 2; 5; 24 ] ] do
                      for count in spans do
                          inside
                              (sprintf "%s, %A over %d" shape scale count)
                              ChartView.whole
                              (case scale edit (dates count))
          }

          test "evenly spaced dates stand where the same bars stand on a band axis" {
              let dates = days 12
              let timed = drawing ChartView.whole (case ChartXScale.Temporal id dates) |> bars
              let banded = drawing ChartView.whole (case ChartXScale.Category id dates) |> bars
              Expect.equal timed.Length banded.Length "as many bars"

              for (mark, (x, _, w, _), _), (other, (bx, _, bw, _), _) in List.zip timed banded do
                  Expect.equal mark other "the same bar"
                  Expect.floatClose Accuracy.low x bx (mark + ": where it starts")
                  Expect.floatClose Accuracy.low w bw (mark + ": how wide it is")
          }

          test "a window's first and last bar are whole" {
              let window =
                  { ChartView.whole with
                      Window =
                          Some
                              { From = ChartStop.Text "2026-03-05"
                                To = ChartStop.Text "2026-03-12" } }

              for shape, edit in shapesOfChart do
                  let case = case ChartXScale.Temporal edit (days 31)
                  inside (shape + ", zoomed") window case
                  let widths = drawing window case |> bars |> List.map (fun (_, (_, _, w, _), _) -> w)
                  Expect.floatClose Accuracy.low (List.min widths) (List.max widths) (shape + ": none is cut")
          }

          test "every panel of a grid keeps one scale, and each keeps its bars inside" {
              let faceted =
                  case
                      ChartXScale.Temporal
                      (fun spec ->
                          { one spec with
                              FacetField = Some "site" })
                      (days 12)

              let shapes = (drawing ChartView.whole faceted).Shapes

              let rec flat shape =
                  match shape with
                  | Shape.Group(children, _) -> List.collect flat children
                  | other -> [ other ]

              let boxes =
                  shapes
                  |> List.collect flat
                  |> List.choose (fun shape ->
                      match shape with
                      | Shape.Rectangle(x, _, w, _, _, style) when style.MarkId.IsSome -> Some(x, x + w)
                      | _ -> None)

              Expect.equal boxes.Length 12 "a bar a row"

              // Two panels side by side: no bar crosses from one into the other's half.
              let half = Charts.ChartStyle.defaults.Width / 2.0

              for x0, x1 in boxes do
                  Expect.isTrue (x1 <= half || x0 >= half) "a bar stays in its panel"
          }

          test "an axis that draws no bar keeps its ends at the plot's" {
              let line =
                  case ChartXScale.Temporal (fun spec -> { spec with Kind = ChartKind.Line }) (days 12)

              let axis = readout ChartView.whole line
              Expect.equal axis.Stops.[0].At axis.X0 "the first date"
              Expect.equal axis.Stops.[11].At axis.X1 "the last date"
          } ]
