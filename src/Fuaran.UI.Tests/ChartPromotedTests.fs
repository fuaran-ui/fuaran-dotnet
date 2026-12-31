module Fuaran.UI.Tests.ChartPromotedTests

#nowarn "3261" // `box` is legitimately nullable here.

// ============================================================================
//  Phase 2656 (D106) — six statistical and comparison chart kinds:
//  `Fan`, `NestedFunnel`, `Dumbbell`, `Waterfall`, `Slope`, `CorrespondenceMap`.
//
//  `wire-format-fixtures/chart-lowering/promoted/` pins their drawings, layout
//  diagnostics and data-table models across hosts.
// ============================================================================

open System
open Expecto
open Fuaran.Core
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open Fuaran.UI.ChartExploration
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

// ── 1. Fan ──────────────────────────────────────────────────────────────────

let private fanBase =
    { chart ChartKind.Fan "segment" [ "cohortA" ] with
        Series2 = Some "cohortB"
        Title = lit "Share comparison by segment"
        CentreLabel = lit "Share" }

let private fanRows =
    [ [ t "Core"; n 0.34; n 0.28 ]
      [ t "Occasional"; n 0.26; n 0.31 ]
      [ t "Seasonal"; n 0.22; n 0.19 ]
      [ t "New"; n 0.18; n 0.22 ] ]

let private fanCases: Case list =
    [ case "fan" fanBase [ "segment"; "cohortA"; "cohortB" ] fanRows
      case
          "fan-sorted-labels"
          { fanBase with
              SortBy =
                  Some
                      { Field = "cohortA"
                        Direction = SortDirection.Desc }
              DataLabels = Some ChartDataLabels.Ends
              ValueFormat = Some(Format.Percent(Some 0)) }
          [ "segment"; "cohortA"; "cohortB" ]
          fanRows
      case
          "fan-withheld"
          { fanBase with
              WithheldField = Some "withheld"
              FactField = Some "fact" }
          [ "segment"; "cohortA"; "cohortB"; "withheld"; "fact" ]
          [ [ t "Core"; n 0.34; n 0.28; flag false; t "f-1" ]
            [ t "Suppressed"; n 0.91873; n 0.87123; flag true; t "f-2" ]
            [ t "Seasonal"; n 0.22; n 0.19; flag false; t "f-3" ] ]
      case
          "fan-negative-refused"
          fanBase
          [ "segment"; "cohortA"; "cohortB" ]
          [ [ t "Core"; n 0.34; n -0.05 ]; [ t "Seasonal"; n 0.22; n 0.19 ] ] ]

// ── 2. NestedFunnel ─────────────────────────────────────────────────────────

let private funnelBase =
    { chart ChartKind.NestedFunnel "stage" [ "primary" ] with
        Stages = Some [ "Aware"; "Consider"; "Trial"; "Repeat" ]
        Title = lit "Adoption funnel" }

let private funnelRows =
    [ [ t "Aware"; n 1000.0; n 1000.0 ]
      [ t "Consider"; n 640.0; n 580.0 ]
      [ t "Trial"; n 320.0; n 260.0 ]
      [ t "Repeat"; n 160.0; n 110.0 ] ]

let private funnelCases: Case list =
    [ case "funnel-reach" funnelBase [ "stage"; "primary"; "benchmark" ] funnelRows
      case
          "funnel-conversion-reference"
          { funnelBase with
              FunnelBase = Some FunnelBase.Conversion
              Series2 = Some "benchmark"
              DataLabels = Some ChartDataLabels.Ends }
          [ "stage"; "primary"; "benchmark" ]
          funnelRows
      case
          "funnel-withheld"
          { funnelBase with
              WithheldField = Some "withheld" }
          [ "stage"; "primary"; "withheld" ]
          [ [ t "Aware"; n 1000.0; flag false ]
            [ t "Consider"; n 640.0; flag false ]
            [ t "Trial"; n 99987.0; flag true ]
            [ t "Repeat"; n 160.0; flag false ] ]
      case
          "funnel-not-nested-refused"
          funnelBase
          [ "stage"; "primary"; "benchmark" ]
          [ [ t "Aware"; n 500.0; n 500.0 ]
            [ t "Consider"; n 640.0; n 400.0 ]
            [ t "Trial"; n 320.0; n 200.0 ]
            [ t "Repeat"; n 160.0; n 100.0 ] ] ]

// ── 3. Dumbbell ─────────────────────────────────────────────────────────────

let private dumbbellBase =
    { chart ChartKind.Dumbbell "attribute" [ "baseline" ] with
        Series2 = Some "followup"
        Title = lit "Paired score comparison"
        XTitle = lit "Attribute"
        YTitle = lit "Score" }

let private dumbbellRows =
    [ [ t "Reliability"; n 62.0; n 78.0; n 74.0; n 82.0 ]
      [ t "Clarity"; n 71.0; n 68.0; n 64.0; n 72.0 ]
      [ t "Speed"; n 54.0; n 74.0; n 70.0; n 78.0 ]
      [ t "Support"; n 66.0; n 73.0; n 69.0; n 77.0 ] ]

let private dumbbellCases: Case list =
    [ case "dumbbell" dumbbellBase [ "attribute"; "baseline"; "followup"; "lo"; "hi" ] dumbbellRows
      case
          "dumbbell-horizontal-interval"
          { dumbbellBase with
              Orientation = Orientation.Horizontal
              Interval = Some { Low = "lo"; High = "hi" }
              SortBy =
                  Some
                      { Field = "followup"
                        Direction = SortDirection.Desc }
              DataLabels = Some ChartDataLabels.Ends }
          [ "attribute"; "baseline"; "followup"; "lo"; "hi" ]
          dumbbellRows
      case
          "dumbbell-withheld"
          { dumbbellBase with
              WithheldField = Some "withheld" }
          [ "attribute"; "baseline"; "followup"; "withheld" ]
          [ [ t "Reliability"; n 62.0; n 78.0; flag false ]
            [ t "Restricted"; n 12345.0; n 95432.0; flag true ]
            [ t "Speed"; n 54.0; n 74.0; flag false ] ]
      case
          "dumbbell-log-refused"
          { dumbbellBase with
              YScale = Some ChartYScale.Log10 }
          [ "attribute"; "baseline"; "followup" ]
          [ [ t "Reliability"; n 0.0; n 78.0 ]; [ t "Speed"; n 54.0; n 74.0 ] ] ]

// ── 4. Waterfall ────────────────────────────────────────────────────────────

let private waterfallBase =
    { chart ChartKind.Waterfall "step" [ "amount" ] with
        Title = lit "Operating bridge"
        YTitle = lit "Amount"
        Steps =
            Some
                [ { Key = "Opening"
                    Kind = WaterfallStepKind.Start }
                  { Key = "Operating"
                    Kind = WaterfallStepKind.Subtotal }
                  { Key = "Closing"
                    Kind = WaterfallStepKind.Total } ] }

let private waterfallRows =
    [ [ t "Opening"; n 120.0 ]
      [ t "Volume"; n 35.0 ]
      [ t "Mix"; n -15.0 ]
      [ t "Operating"; n 140.0 ]
      [ t "Cost"; n -22.0 ]
      [ t "Closing"; n 118.0 ] ]

let private waterfallCases: Case list =
    [ case "waterfall" waterfallBase [ "step"; "amount" ] waterfallRows
      case
          "waterfall-labelled"
          { waterfallBase with
              DataLabels = Some ChartDataLabels.Ends
              LegendPosition = Some ChartLegendPosition.Bottom }
          [ "step"; "amount" ]
          waterfallRows
      case
          "waterfall-withheld"
          { waterfallBase with
              WithheldField = Some "withheld" }
          [ "step"; "amount"; "withheld" ]
          [ [ t "Opening"; n 120.0; flag false ]
            [ t "Volume"; n 99987.0; flag true ]
            [ t "Mix"; n -15.0; flag false ]
            [ t "Operating"; n 140.0; flag false ]
            [ t "Cost"; n -22.0; flag false ]
            [ t "Closing"; n 118.0; flag false ] ]
      case
          "waterfall-unreconciled-refused"
          waterfallBase
          [ "step"; "amount" ]
          [ [ t "Opening"; n 120.0 ]
            [ t "Volume"; n 35.0 ]
            [ t "Mix"; n -15.0 ]
            [ t "Operating"; n 145.0 ]
            [ t "Cost"; n -22.0 ]
            [ t "Closing"; n 123.0 ] ] ]

// ── 5. Slope ────────────────────────────────────────────────────────────────

let private slopeBase =
    { chart ChartKind.Slope "entity" [ "period1" ] with
        Series2 = Some "period2"
        Title = lit "Two-period movement"
        YTitle = lit "Index" }

let private slopeRows =
    [ [ t "Alpha"; n 42.0; n 58.0; n 55.0; n 61.0 ]
      [ t "Beta"; n 64.0; n 65.0; n 63.0; n 67.0 ]
      [ t "Gamma"; n 71.0; n 53.0; n 50.0; n 56.0 ]
      [ t "Delta"; n 49.0; n 51.0; n 49.0; n 53.0 ] ]

let private slopeCases: Case list =
    [ case "slope" slopeBase [ "entity"; "period1"; "period2"; "lo"; "hi" ] slopeRows
      case
          "slope-threshold-interval"
          { slopeBase with
              MoverThreshold = Some 10.0
              Interval = Some { Low = "lo"; High = "hi" }
              SortBy =
                  Some
                      { Field = "period2"
                        Direction = SortDirection.Desc } }
          [ "entity"; "period1"; "period2"; "lo"; "hi" ]
          slopeRows
      case
          "slope-withheld"
          { slopeBase with
              WithheldField = Some "withheld" }
          [ "entity"; "period1"; "period2"; "withheld" ]
          [ [ t "Alpha"; n 42.0; n 58.0; flag false ]
            [ t "Confidential"; n 88321.0; n 11987.0; flag true ]
            [ t "Gamma"; n 71.0; n 53.0; flag false ] ]
      case
          "slope-too-many-refused"
          slopeBase
          [ "entity"; "period1"; "period2" ]
          [ for i in 1..205 -> [ t (sprintf "E%03d" i); n (float i); n (float i + 3.0) ] ] ]

// ── 6. CorrespondenceMap ────────────────────────────────────────────────────

let private biplotBase =
    { chart ChartKind.CorrespondenceMap "dim1" [ "dim2" ] with
        RowField = Some "item"
        ColumnField = Some "trait"
        Inertia = Some [ 0.62; 0.24 ]
        Title = lit "Entity and attribute correspondence"
        XTitle = lit "Dimension 1"
        YTitle = lit "Dimension 2" }

let private biplotRows =
    [ [ t "North"; none; n 0.48; n 0.32; none ]
      [ t "South"; none; n -0.52; n 0.24; none ]
      [ t "West"; none; n 0.14; n -0.46; none ]
      [ none; t "Durable"; n 0.44; n 0.28; none ]
      [ none; t "Affordable"; n -0.48; n 0.20; none ]
      [ none; t "Compact"; n 0.18; n -0.41; none ] ]

let private biplotRingRows =
    biplotRows
    @ [ [ none; none; n 0.60; n 0.0; n 0.0 ]
        [ none; none; n 0.0; n 0.60; n 1.0 ]
        [ none; none; n -0.60; n 0.0; n 2.0 ]
        [ none; none; n 0.0; n -0.60; n 3.0 ] ]

let private biplotCases: Case list =
    [ case "correspondence" biplotBase [ "item"; "trait"; "dim1"; "dim2"; "ring" ] biplotRows
      case
          "correspondence-fidelity-ring"
          { biplotBase with
              PathField = Some "ring"
              LegendPosition = Some ChartLegendPosition.Right }
          [ "item"; "trait"; "dim1"; "dim2"; "ring" ]
          biplotRingRows
      case
          "correspondence-withheld"
          { biplotBase with
              WithheldField = Some "withheld" }
          [ "item"; "trait"; "dim1"; "dim2"; "withheld" ]
          [ [ t "North"; none; n 0.48; n 0.32; flag false ]
            [ t "HiddenRow"; none; n 99876.0; n -88765.0; flag true ]
            [ none; t "Durable"; n 0.44; n 0.28; flag false ] ]
      case
          "correspondence-both-labels-refused"
          biplotBase
          [ "item"; "trait"; "dim1"; "dim2" ]
          [ [ t "North"; t "Durable"; n 0.48; n 0.32 ] ] ]

let promotedCases: Case list =
    fanCases
    @ funnelCases
    @ dumbbellCases
    @ waterfallCases
    @ slopeCases
    @ biplotCases

let private findCase (name: string) : Case =
    promotedCases |> List.find (fun c -> c.Name = name)

[<Tests>]
let chartPromotedTests =
    testList
        "Phase 2656 (D106) — six statistical and comparison chart kinds"
        ([ yield! fixtureTests "promoted" filesOf promotedCases

           yield
               test "CorrespondenceMap preserves equal screen units per data unit across both dimensions" {
                   let c = findCase "correspondence"
                   let drawing = lowered c

                   let circleOf (markId: string) =
                       drawing.Shapes
                       |> List.tryPick (fun s ->
                           match s with
                           | Shape.Circle(cx, cy, _, st) when st.MarkId = Some markId -> Some(cx, cy)
                           | _ -> None)
                       |> Option.get

                   let sxN, syN = circleOf "item|North"
                   let sxS, syS = circleOf "item|South"
                   let sxW, syW = circleOf "item|West"
                   // North (0.48, 0.32) vs South (-0.52, 0.24): dx = 1.00
                   // North (0.48, 0.32) vs West (0.14, -0.46): dy = 0.78
                   let unitX = abs (sxN - sxS) / 1.00
                   let unitY = abs (syW - syN) / 0.78
                   Expect.floatClose Accuracy.low unitX unitY "equal unit scale across Dimension 1 and Dimension 2"
               }

           yield
               test "withheld rows never leak numeric magnitudes into drawings, summaries or tables" {
                   for name, secret in
                       [ "fan-withheld", "0.91873"
                         "funnel-withheld", "99987"
                         "dumbbell-withheld", "95432"
                         "waterfall-withheld", "99987"
                         "slope-withheld", "88321"
                         "correspondence-withheld", "99876" ] do
                       let c = findCase name
                       let wireDrawing = drawingJson c.Name (lowered c)
                       Expect.isFalse (wireDrawing.Contains secret) (sprintf "%s drawing hides %s" name secret)
                       let table = Charts.tableModel c.Spec (rowsOf c) |> Option.get
                       let tableStr = ChartTableTests.tableJson (Some table)
                       Expect.isFalse (tableStr.Contains secret) (sprintf "%s table hides %s" name secret)
               }

           yield
               test "every released mark id resolves back to its source row via rowOfMarkId" {
                   for name in [ "fan"; "funnel-reach"; "dumbbell"; "waterfall"; "slope"; "correspondence" ] do
                       let c = findCase name
                       let rows = rowsOf c
                       let staged = Charts.stage c.Spec rows

                       let readout =
                           staged.Readout(ChartView.whole, Charts.ChartStyle.defaults) |> Option.get

                       Expect.isNonEmpty readout.Marks (sprintf "%s emits readout marks" name)

                       for mark in readout.Marks do
                           Expect.isSome
                               (Charts.rowOfMarkId c.Spec rows mark.MarkId)
                               (sprintf "%s resolves %s" name mark.MarkId)
               }

           yield
               test "PreEmitValidate FUARAN218 agrees with lowering MarkShape refusals" {
                   for name in
                       [ "fan-negative-refused"
                         "funnel-not-nested-refused"
                         "waterfall-unreconciled-refused"
                         "correspondence-both-labels-refused" ] do
                       let c = findCase name
                       let rows = rowsOf c

                       let staticNode =
                           Fuaran.chart
                               "c"
                               { c.Spec with
                                   Source = Binding.Static(Some(Seq.ofList rows)) }

                       let findings =
                           match PreEmitValidate.validate staticNode with
                           | Ok() -> []
                           | Error defects ->
                               defects
                               |> List.choose (fun d ->
                                   match d with
                                   | PreEmitValidate.PreEmitDefect.ChartMarkShape(_, problem) -> Some problem
                                   | _ -> None)

                       Expect.isNonEmpty findings (sprintf "%s raises FUARAN218 pre-emit" name)

                       match Charts.tryLower c.Spec rows with
                       | Error(Charts.ChartRefusal.MarkShape _) -> ()
                       | other -> failtestf "%s expected MarkShape refusal, got %A" name other
               } ])
