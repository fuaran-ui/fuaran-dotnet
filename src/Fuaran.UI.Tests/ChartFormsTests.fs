module Fuaran.UI.Tests.ChartFormsTests

#nowarn "3261" // `box` is legitimately nullable here.

// ============================================================================
//  Phase 3127 (D91) — the scales, the time axis, the curves and the two kinds
//  that joined the chart language together: `yScale` and `y2Scale`, `Instant`,
//  `curve` and `markers`, names at the ends of their lines, `Donut` and
//  `Histogram`.
//
//  `wire-format-fixtures/chart-lowering/forms/` pins them for every host, a case
//  for each form, each refusal and each boundary the decision names. A case is
//  read as `series/` reads one (`ChartGoldens`), with one file more: the same
//  chart in the compact layout (`compact`).
// ============================================================================

open Expecto
open Fuaran.Core
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open Fuaran.UI.Tests.ChartGoldens

let private chart (kind: ChartKind) (x: string) (ys: string list) : ChartSpec<obj> =
    { Defaults.chart with
        Kind = kind
        XField = x
        YFields = ys }

/// A case over one x column and value columns.
let private case (name: string) (spec: ChartSpec<obj>) (columns: string list) (rows: JVal option list list) : Case =
    { Name = name
      Spec = spec
      Columns = columns
      Rows = rows }

let private days = [ "Mon"; "Tue"; "Wed"; "Thu"; "Fri"; "Sat" ]

/// One value column over the days of a week.
let private daily (values: JVal option list) : JVal option list list =
    List.zip (List.truncate (List.length values) days) values
    |> List.map (fun (day, value) -> [ t day; value ])

let private scaled (scale: ChartYScale) (spec: ChartSpec<obj>) = { spec with YScale = Some scale }

let private line = chart ChartKind.Line "day" [ "load" ]

let private loadOf (name: string) (change: ChartSpec<obj> -> ChartSpec<obj>) (values: JVal option list) : Case =
    case name (change line) [ "day"; "load" ] (daily values)

let private numbers (values: float list) = values |> List.map n

let private scaleCases: Case list =
    [ loadOf "scale-fit" (scaled ChartYScale.FitData) (numbers [ 101.2; 101.9; 100.8; 102.4; 101.1; 101.7 ])
      loadOf "scale-fit-one-value" (scaled ChartYScale.FitData) (numbers [ 40.0; 40.0; 40.0 ])
      loadOf "scale-fit-zero" (scaled ChartYScale.FitData) (numbers [ 0.0; 0.0 ])
      loadOf
          "scale-fit-narrow-millions"
          (fun c ->
              { scaled ChartYScale.FitData c with
                  ValueFormat = Some(Format.Currency("GBP", None)) })
          (numbers [ 5000100.0; 5000350.0; 5000220.0 ])
      case
          "scale-fit-withheld"
          { scaled ChartYScale.FitData line with
              WithheldField = Some "off" }
          [ "day"; "load"; "off" ]
          [ [ t "Mon"; n 50.0; flag false ]
            [ t "Tue"; n 9000.0; flag true ]
            [ t "Wed"; n 53.0; flag false ]
            [ t "Thu"; n 51.0; flag false ] ]
      case
          "scale-fit-scatter"
          (chart ChartKind.Scatter "age" [ "height" ] |> scaled ChartYScale.FitData)
          [ "age"; "height" ]
          [ [ n 10.0; n 138.0 ]
            [ n 12.0; n 149.0 ]
            [ n 14.0; n 163.0 ]
            [ n 16.0; n 171.0 ] ]
      case
          "scale-fit-annotated"
          { scaled ChartYScale.FitData line with
              Annotations =
                  Some
                      [ ChartAnnotation.ReferenceLine(110.0, lit "Limit")
                        ChartAnnotation.RangeBand(ChartAnnotationRange.ValueRange(96.0, 98.0), lit "Low") ] }
          [ "day"; "load" ]
          (daily (numbers [ 101.0; 103.0; 102.0 ]))
      // The step is under a hundredth: each tick is where its number says (P9).
      loadOf "scale-from-zero-small-step" id (numbers [ 0.001; 0.0042; 0.0031 ])
      loadOf "scale-log-decades" (scaled ChartYScale.Log10) (numbers [ 1.0; 12.0; 150.0; 2400.0; 9000.0; 31000.0 ])
      loadOf "scale-log-on-decades" (scaled ChartYScale.Log10) (numbers [ 1.0; 10.0; 100.0; 1000.0 ])
      loadOf "scale-log-under-two-decades" (scaled ChartYScale.Log10) (numbers [ 3.0; 8.0; 45.0; 70.0 ])
      loadOf "scale-log-one-value" (scaled ChartYScale.Log10) (numbers [ 50.0; 50.0 ])
      loadOf "scale-log-one-value-between" (scaled ChartYScale.Log10) (numbers [ 3.0 ])
      loadOf "scale-log-many-decades" (scaled ChartYScale.Log10) (numbers [ 2e-9; 1e-3; 40.0; 7e11 ])
      loadOf
          "scale-log-currency"
          (fun c ->
              { scaled ChartYScale.Log10 c with
                  Title = lit "Contract size"
                  YTitle = lit "Value"
                  ValueFormat = Some(Format.Currency("GBP", None)) })
          (numbers [ 900.0; 45000.0; 2100000.0; 34000000.0 ])
      loadOf
          "scale-log-long-title"
          (fun c ->
              { scaled ChartYScale.Log10 c with
                  YTitle = lit "Concentration of the active ingredient in the sample as measured by the laboratory" })
          (numbers [ 2.0; 300.0 ])
      loadOf
          "scale-log-annotated"
          (fun c ->
              { scaled ChartYScale.Log10 c with
                  Annotations =
                      Some
                          [ ChartAnnotation.ReferenceLine(50000.0, lit "Ceiling")
                            ChartAnnotation.RangeBand(ChartAnnotationRange.ValueRange(20.0, 60.0), lit "Usual") ] })
          (numbers [ 14.0; 300.0; 1200.0 ])
      loadOf "scale-log-no-values" (scaled ChartYScale.Log10) [ none; none ]
      loadOf "scale-log-zero-refused" (scaled ChartYScale.Log10) (numbers [ 14.0; 0.0; 1200.0; -3.0 ])
      case
          "scale-log-zero-withheld"
          { scaled ChartYScale.Log10 line with
              WithheldField = Some "off" }
          [ "day"; "load"; "off" ]
          [ [ t "Mon"; n 50.0; flag false ]
            [ t "Tue"; n 0.0; flag true ]
            [ t "Wed"; n 5300.0; flag false ]
            [ t "Thu"; n 510.0; flag false ] ]
      case
          "scale-log-interval"
          { scaled ChartYScale.Log10 line with
              Interval = Some { Low = "lo"; High = "hi" } }
          [ "day"; "load"; "lo"; "hi" ]
          [ [ t "Mon"; n 50.0; n 30.0; n 90.0 ]
            [ t "Tue"; n 400.0; n 200.0; n 1500.0 ]
            [ t "Wed"; n 5300.0; n 2500.0; n 9000.0 ] ]
      case
          "scale-log-interval-refused"
          { scaled ChartYScale.Log10 line with
              Interval = Some { Low = "lo"; High = "hi" } }
          [ "day"; "load"; "lo"; "hi" ]
          [ [ t "Mon"; n 50.0; n 30.0; n 90.0 ]; [ t "Tue"; n 40.0; n 0.0; n 150.0 ] ]
      loadOf
          "scale-symlog-both-sides"
          (scaled (ChartYScale.SymLog 1.0))
          (numbers [ -1200.0; -3.0; -0.4; 0.0; 0.7; 45.0 ])
      loadOf "scale-symlog-at-the-threshold" (scaled (ChartYScale.SymLog 10.0)) (numbers [ 9.99; 10.0; 10.01; 100.0 ])
      loadOf "scale-symlog-inside" (scaled (ChartYScale.SymLog 100.0)) (numbers [ -20.0; 35.0; 60.0 ])
      loadOf "scale-symlog-zeros" (scaled (ChartYScale.SymLog 5.0)) (numbers [ 0.0; 0.0 ])
      case
          "scale-two-axes"
          { Defaults.chart with
              Kind = ChartKind.Line
              XField = "day"
              Series =
                  Some
                      [ Defaults.chartSeries "delta"
                        { Defaults.chartSeries "users" with
                            Axis = Some ChartSeriesAxis.Secondary } ]
              Y2Scale = Some ChartYScale.Log10 }
          [ "day"; "delta"; "users" ]
          [ [ t "Mon"; n -4.0; n 20.0 ]
            [ t "Tue"; n 3.0; n 900.0 ]
            [ t "Wed"; n 8.0; n 45000.0 ] ]
      case
          "scale-two-axes-bars-and-fitted"
          { Defaults.chart with
              Kind = ChartKind.Bar
              XField = "day"
              Series =
                  Some
                      [ Defaults.chartSeries "orders"
                        { Defaults.chartSeries "rate" with
                            Kind = Some ChartSeriesKind.Line
                            Axis = Some ChartSeriesAxis.Secondary } ]
              Y2Title = lit "Conversion"
              Y2Scale = Some ChartYScale.FitData }
          [ "day"; "orders"; "rate" ]
          [ [ t "Mon"; n 40.0; n 2.1 ]
            [ t "Tue"; n 30.0; n 2.4 ]
            [ t "Wed"; n 80.0; n 2.2 ] ]
      // FUARAN212 refuses each of these; drawn, the member is as if it were not there.
      case
          "scale-on-bars-neutralised"
          { line with
              Kind = ChartKind.Bar
              YScale = Some ChartYScale.Log10 }
          [ "day"; "load" ]
          (daily (numbers [ 14.0; 0.0; 12.0 ]))
      loadOf "scale-symlog-no-threshold-neutralised" (scaled (ChartYScale.SymLog 0.0)) (numbers [ 14.0; 3.0 ]) ]

let private timed (kind: ChartKind) (name: string) (rows: (string * float) list) : Case =
    case
        name
        { chart kind "at" [ "load" ] with
            XScale = Some ChartXScale.Instant }
        [ "at"; "load" ]
        [ for at, v in rows -> [ t at; n v ] ]

let private overTime = timed ChartKind.Line

let private timeCases: Case list =
    [ overTime
          "time-across-midnight"
          [ "2026-03-01T18:00Z", 12.0
            "2026-03-01T22:30Z", 31.0
            "2026-03-02T00:00Z", 24.0
            "2026-03-02T05:15Z", 8.0
            "2026-03-02T09:00Z", 17.0 ]
      overTime
          "time-three-midnights"
          [ "2026-03-01T06:00Z", 12.0
            "2026-03-02T06:00Z", 31.0
            "2026-03-04T06:00Z", 24.0 ]
      overTime
          "time-leap-day"
          [ "2028-02-28T21:00Z", 4.0
            "2028-02-29T09:00Z", 7.0
            "2028-02-29T23:59:59Z", 5.0
            "2028-03-01T03:00Z", 6.0 ]
      overTime
          "time-year-end"
          [ "2026-12-31T23:00Z", 4.0
            "2026-12-31T23:30Z", 9.0
            "2027-01-01T00:30Z", 5.0
            "2027-01-01T01:00Z", 6.0 ]
      overTime
          "time-before-1970"
          [ "1969-12-31T23:59:58Z", 4.0
            "1969-12-31T23:59:59.500Z", 9.0
            "1970-01-01T00:00:01Z", 5.0 ]
      overTime
          "time-milliseconds"
          [ "2026-03-01T09:30:00.120Z", 4.0
            "2026-03-01T09:30:00.180Z", 9.0
            "2026-03-01T09:30:00.260Z", 5.0 ]
      overTime
          "time-offsets"
          [ "2026-03-01T09:00+01:00", 4.0
            "2026-03-01T08:30", 9.0
            "2026-03-01T04:30:00-05:00", 5.0 ]
      overTime "time-over-weeks" [ "2026-03-01T12:00Z", 4.0; "2026-03-19T06:00Z", 9.0; "2026-04-20T18:00Z", 5.0 ]
      overTime "time-one-instant" [ "2026-03-01T09:30Z", 4.0 ]
      overTime "time-no-rows" []
      { timed
            ChartKind.Area
            "time-annotated"
            [ "2026-03-01T09:00Z", 4.0; "2026-03-01T10:00Z", 9.0; "2026-03-01T11:00Z", 5.0 ] with
          Spec =
              { chart ChartKind.Area "at" [ "load" ] with
                  XScale = Some ChartXScale.Instant
                  XTitle = lit "Checked at"
                  Annotations =
                      Some
                          [ ChartAnnotation.EventMarker(ChartAnnotationX.Date "2026-03-01T09:45Z", lit "Deploy")
                            ChartAnnotation.RangeBand(
                                ChartAnnotationRange.XRange(
                                    ChartAnnotationX.Date "2026-03-01T10:30Z",
                                    ChartAnnotationX.Date "2026-03-01T11:20Z"
                                ),
                                lit "Outage"
                            ) ] } }
      timed
          ChartKind.Scatter
          "time-scatter"
          [ "2026-03-01T09:00Z", 4.0; "2026-03-01T09:20Z", 9.0; "2026-03-01T09:50Z", 5.0 ]
      timed ChartKind.Bar "time-bars" [ "2026-03-01T09:00Z", 4.0; "2026-03-01T10:00Z", 9.0; "2026-03-01T12:00Z", 5.0 ]
      { overTime "time-faceted" [] with
          Spec =
              { chart ChartKind.Line "at" [ "load" ] with
                  XScale = Some ChartXScale.Instant
                  FacetField = Some "site" }
          Columns = [ "at"; "load"; "site" ]
          Rows =
              [ [ t "2026-03-01T09:00Z"; n 4.0; t "Leeds" ]
                [ t "2026-03-01T15:00Z"; n 6.0; t "Leeds" ]
                [ t "2026-03-01T12:00Z"; n 3.0; t "York" ]
                [ t "2026-03-01T21:00Z"; n 5.0; t "York" ] ] }
      overTime "time-refused" [ "2026-03-01T09:00Z", 4.0; "09:30 on Sunday", 9.0; "2026-02-30T10:00Z", 5.0 ] ]

let private curved (method: CurveMethod) (spec: ChartSpec<obj>) = { spec with Curve = Some method }

let private twoColumns = [ "day"; "north"; "south" ]

let private twoSeries (kind: ChartKind) = chart kind "day" [ "north"; "south" ]

let private northAndSouth =
    [ [ t "Mon"; n 12.0; n 20.0 ]
      [ t "Tue"; n 30.0; n 18.0 ]
      [ t "Wed"; n 30.0; n 4.0 ]
      [ t "Thu"; n 9.0; n 11.0 ]
      [ t "Fri"; n 14.0; n 26.0 ] ]

let private curveCases: Case list =
    [ loadOf "curve-smooth" (curved CurveMethod.MonotoneCubic) (numbers [ 3.0; 9.0; 9.0; 2.0; 4.0; 30.0 ])
      loadOf "curve-step" (curved CurveMethod.Step) (numbers [ 3.0; 9.0; 9.0; 2.0; 4.0 ])
      loadOf "curve-linear" (curved CurveMethod.Linear) (numbers [ 3.0; 9.0; 2.0 ])
      loadOf "curve-smooth-over-a-gap" (curved CurveMethod.MonotoneCubic) [ n 3.0; n 9.0; n 5.0; none; n 4.0; n 30.0 ]
      case
          "curve-smooth-past-a-withheld-value"
          { curved CurveMethod.MonotoneCubic line with
              WithheldField = Some "off" }
          [ "day"; "load"; "off" ]
          [ [ t "Mon"; n 5.0; flag false ]
            [ t "Tue"; n 8.0; flag false ]
            [ t "Wed"; n 6.0; flag false ]
            [ t "Thu"; n 900.0; flag true ]
            [ t "Fri"; n 4.0; flag false ]
            [ t "Sat"; n 7.0; flag false ] ]
      case "curve-smooth-area" (twoSeries ChartKind.Area |> curved CurveMethod.MonotoneCubic) twoColumns northAndSouth
      case
          "curve-smooth-stack"
          { curved CurveMethod.MonotoneCubic (twoSeries ChartKind.Area) with
              Stacked = true
              DataLabels = Some ChartDataLabels.Ends }
          twoColumns
          northAndSouth
      case
          "curve-step-stack"
          { curved CurveMethod.Step (twoSeries ChartKind.Area) with
              Stacked = true }
          twoColumns
          northAndSouth
      case
          "curve-smooth-interval"
          { curved CurveMethod.MonotoneCubic line with
              Interval = Some { Low = "lo"; High = "hi" } }
          [ "day"; "load"; "lo"; "hi" ]
          [ [ t "Mon"; n 5.0; n 3.0; n 8.0 ]
            [ t "Tue"; n 8.0; n 5.0; n 12.0 ]
            [ t "Wed"; n 6.0; n 5.0; n 7.0 ]
            [ t "Thu"; n 9.0; n 4.0; n 15.0 ] ]
      case
          "curve-beside-bars"
          { Defaults.chart with
              Kind = ChartKind.Bar
              XField = "day"
              Curve = Some CurveMethod.MonotoneCubic
              DataLabels = Some ChartDataLabels.Ends
              Series =
                  Some
                      [ Defaults.chartSeries "north"
                        { Defaults.chartSeries "south" with
                            Kind = Some ChartSeriesKind.Line } ] }
          twoColumns
          northAndSouth
      loadOf "markers" (fun c -> { c with Markers = true }) [ n 3.0; n 9.0; none; n 4.0; n 6.0 ]
      case
          "markers-stack"
          { twoSeries ChartKind.Area with
              Stacked = true
              Markers = true
              Curve = Some CurveMethod.MonotoneCubic }
          twoColumns
          northAndSouth
      loadOf "lone-points" id [ n 3.0; none; n 9.0; none; n 4.0; n 6.0 ]
      case
          "lone-points-area"
          (twoSeries ChartKind.Area)
          twoColumns
          [ [ t "Mon"; n 12.0; n 20.0 ]
            [ t "Tue"; none; n 18.0 ]
            [ t "Wed"; n 30.0; none ]
            [ t "Thu"; none; n 11.0 ] ]
      loadOf "lone-row" id [ n 3.0 ]
      case
          "curve-on-bars-neutralised"
          { line with
              Kind = ChartKind.Bar
              Curve = Some CurveMethod.Step
              Markers = true
              LegendPosition = Some ChartLegendPosition.EndsWithSeries }
          [ "day"; "load" ]
          (daily (numbers [ 3.0; 9.0 ])) ]

let private named (names: string list) (rows: (string * float option list) list) (name: string) change : Case =
    case
        name
        (change
            { chart ChartKind.Line "day" names with
                LegendPosition = Some ChartLegendPosition.EndsWithSeries })
        ("day" :: names)
        [ for day, values in rows -> t day :: (values |> List.map (Option.bind n)) ]

let private endsCases: Case list =
    let three = [ "Leeds"; "York"; "Hull" ]
    let whole = List.map Some

    [ named three [ "Mon", whole [ 3.0; 40.0; 22.0 ]; "Tue", whole [ 8.0; 45.0; 25.0 ] ] "ends" id
      // Three last points within a line's height: the names part and are joined to them.
      named three [ "Mon", whole [ 30.0; 40.0; 22.0 ]; "Tue", whole [ 41.0; 40.0; 39.0 ] ] "ends-close-together" id
      named three [ "Mon", whole [ 30.0; 20.0; 22.0 ]; "Tue", whole [ 0.0; 0.0; 50.0 ] ] "ends-at-the-foot" id
      named
          three
          [ "Mon", whole [ 30.0; 40.0; 22.0 ]
            "Tue", [ Some 35.0; Some 28.0; None ]
            "Wed", [ Some 12.0; None; None ] ]
          "ends-finish-early"
          id
      named three [ "Mon", whole [ 30.0; 40.0; 22.0 ]; "Tue", whole [ 35.0; 28.0; 5.0 ] ] "ends-with-values" (fun c ->
          { c with
              DataLabels = Some ChartDataLabels.Ends })
      named
          [ "Greater Manchester and the surrounding boroughs of the north west"; "York" ]
          [ "Mon", whole [ 30.0; 40.0 ]; "Tue", whole [ 35.0; 28.0 ] ]
          "ends-long-name"
          id
      named three [ "Mon", whole [ 30.0; 40.0; 22.0 ]; "Tue", whole [ 35.0; 28.0; 5.0 ] ] "ends-smooth-stack" (fun c ->
          { c with
              Kind = ChartKind.Area
              Stacked = true
              Curve = Some CurveMethod.MonotoneCubic })
      case
          "ends-two-axes"
          { Defaults.chart with
              Kind = ChartKind.Line
              XField = "day"
              LegendPosition = Some ChartLegendPosition.EndsWithSeries
              Y2Title = lit "Rate"
              Series =
                  Some
                      [ Defaults.chartSeries "orders"
                        { Defaults.chartSeries "rate" with
                            Axis = Some ChartSeriesAxis.Secondary } ] }
          [ "day"; "orders"; "rate" ]
          [ [ t "Mon"; n 40.0; n 2.1 ]
            [ t "Tue"; n 30.0; n 2.4 ]
            [ t "Wed"; n 80.0; n 2.2 ] ]
      // More names than lines of text in the plot: the legend column has them all.
      (let many = [ for i in 1..22 -> sprintf "Site %d" i ]

       named
           many
           [ "Mon", [ for i in 1..22 -> Some(float i) ]
             "Tue", [ for i in 1..22 -> Some(float (30 - i)) ] ]
           "ends-too-many"
           id)
      named
          three
          [ "Mon", [ Some 30.0; Some 40.0; None ]; "Tue", [ Some 35.0; Some 28.0; None ] ]
          "ends-nothing-drawn"
          id
      named [ "Leeds" ] [ "Mon", whole [ 30.0 ]; "Tue", whole [ 35.0 ] ] "ends-one-series" id ]

let private channels = [ "Search", 45.0; "Social", 30.0; "Direct", 25.0 ]

let private shares (kind: ChartKind) (name: string) change (rows: (string * float) list) : Case =
    case
        name
        (change (chart kind "channel" [ "spend" ]))
        [ "channel"; "spend" ]
        [ for channel, v in rows -> [ t channel; n v ] ]

let private donut = shares ChartKind.Donut

let private donutCases: Case list =
    let centred (label: string) (c: ChartSpec<obj>) = { c with CentreLabel = lit label }

    let withheld (change: ChartSpec<obj> -> ChartSpec<obj>) name rows =
        case
            name
            (change
                { chart ChartKind.Donut "channel" [ "spend" ] with
                    WithheldField = Some "off"
                    CentreLabel = lit "Total" })
            [ "channel"; "spend"; "off" ]
            rows

    [ donut "donut" id channels
      donut "donut-centre" (centred "Spend") channels
      donut
          "donut-thin"
          (fun c ->
              { centred "Spend" c with
                  InnerRadius = Some 0.85 })
          channels
      donut
          "donut-small-hole"
          (fun c ->
              { centred "Spend this quarter" c with
                  InnerRadius = Some 0.3
                  ValueFormat = Some(Format.Currency("GBP", Some 2)) })
          [ "Search", 1234567.5; "Social", 2345678.25 ]
      donut "donut-long-label" (centred "Marketing spend across every channel") channels
      donut
          "donut-sorted"
          (fun c ->
              { c with
                  SortBy =
                      Some
                          { Field = "spend"
                            Direction = SortDirection.Asc } })
          channels
      donut "donut-one-slice" (centred "Spend") [ "Search", 45.0; "Social", 0.0 ]
      { donut "donut-facts" id channels with
          Spec =
              { chart ChartKind.Donut "channel" [ "spend" ] with
                  FactField = Some "id" }
          Columns = [ "channel"; "spend"; "id" ]
          Rows = [ [ t "Search"; n 45.0; t "c1" ]; [ t "Social"; n 30.0; t "c2" ] ] }
      withheld
          id
          "donut-withheld"
          [ [ t "Search"; n 45.0; flag false ]
            [ t "Social"; n 30.0; flag true ]
            [ t "Direct"; n 25.0; flag false ] ]
      donut "donut-negative-refused" id [ "Search", 45.0; "Social", -3.0 ]
      withheld id "donut-nothing-shown-refused" [ [ t "Search"; n 45.0; flag true ]; [ t "Social"; n 0.0; flag false ] ]
      donut "donut-no-hole-neutralised" (fun c -> { c with InnerRadius = Some 1.0 }) channels
      { shares ChartKind.Pie "pie-two-columns-refused" id [] with
          Spec =
              { chart ChartKind.Pie "channel" [ "spend"; "clicks" ] with
                  Title = lit "Spend by channel" }
          Columns = [ "channel"; "spend"; "clicks" ]
          Rows = [ [ t "Search"; n 45.0; n 3.0 ] ] }
      shares ChartKind.Pie "pie-no-rows-refused" id [] ]

let private binned (name: string) change (rows: (JVal option * JVal option * float) list) : Case =
    case
        name
        (change
            { chart ChartKind.Histogram "from" [ "people" ] with
                BinEndField = Some "to" })
        [ "from"; "to"; "people" ]
        [ for lo, hi, v in rows -> [ lo; hi; n v ] ]

let private ages =
    [ n 0.0, n 10.0, 4.0
      n 10.0, n 20.0, 9.0
      n 20.0, n 30.0, 6.0
      n 30.0, n 40.0, 1.0 ]

let private histogramCases: Case list =
    [ binned "histogram" id ages
      binned "histogram-gap" id [ n 0.0, n 10.0, 4.0; n 10.0, n 20.0, 9.0; n 40.0, n 50.0, 6.0 ]
      binned "histogram-one-bin" id [ n 5.0, n 6.0, 4.0 ]
      binned
          "histogram-tenths"
          (fun c -> { c with XTitle = lit "Error" })
          [ n -0.2, n -0.1, 4.0
            n -0.1, n 0.0, 9.0
            n 0.0, n 0.1, 12.0
            n 0.1, n 0.2, 5.0
            n 0.2, n 0.3, 2.0 ]
      binned
          "histogram-annotated"
          (fun c ->
              { c with
                  Annotations =
                      Some
                          [ ChartAnnotation.ReferenceLineX(18.0, lit "Median")
                            ChartAnnotation.ReferenceLine(8.0, lit "Target") ] })
          ages
      { binned "histogram-withheld" id ages with
          Spec =
              { chart ChartKind.Histogram "from" [] with
                  BinEndField = Some "to"
                  WithheldField = Some "off"
                  FactField = Some "id" }
          Columns = [ "from"; "to"; "people"; "off"; "id" ]
          Rows =
              [ [ n 0.0; n 10.0; n 4.0; flag false; t "b1" ]
                [ n 10.0; n 20.0; n 900.0; flag true; t "b2" ]
                [ n 20.0; n 30.0; none; flag false; t "b3" ]
                [ n 30.0; n 40.0; n 6.0; flag false; t "b4" ] ] }
      binned "histogram-no-rows" id []
      binned "histogram-unbounded-refused" id [ n 0.0, n 10.0, 4.0; n 10.0, none, 9.0 ]
      binned "histogram-empty-bin-refused" id [ n 0.0, n 0.0, 4.0 ]
      binned "histogram-out-of-order-refused" id [ n 10.0, n 20.0, 4.0; n 0.0, n 10.0, 9.0 ]
      binned "histogram-overlapping-refused" id [ n 0.0, n 10.0, 4.0; n 5.0, n 15.0, 9.0 ]
      binned
          "histogram-unequal-refused"
          (fun c -> { c with Title = lit "Ages" })
          [ n 0.0, n 10.0, 4.0; n 10.0, n 65.0, 9.0 ]
      { binned "histogram-two-columns-refused" id [] with
          Spec =
              { chart ChartKind.Histogram "from" [ "people"; "dogs" ] with
                  BinEndField = Some "to" }
          Columns = [ "from"; "to"; "people"; "dogs" ]
          Rows = [ [ n 0.0; n 10.0; n 4.0; n 1.0 ] ] } ]

let private cases =
    scaleCases @ timeCases @ curveCases @ endsCases @ donutCases @ histogramCases

let private find (name: string) : Case =
    cases |> List.find (fun c -> c.Name = name)

/// The same chart in the compact layout, which every host lowers from one style.
let private compactly (case: Case) : DrawingSpec =
    Charts.lowerWithStyle limits (Charts.ChartStyle.compactOf Charts.ChartStyle.defaults) case.Spec (rowsOf case)

let private formFilesOf (case: Case) : (string * string) list =
    filesOf case @ [ ".compact.json", drawingJson case.Name (compactly case) ]

let private bothLayouts (case: Case) : (string * float * float * DrawingSpec) list =
    [ "wide", 640.0, 400.0, lowered case; "compact", 320.0, 320.0, compactly case ]

let private isRefused (case: Case) : bool = case.Name.EndsWith "-refused"

/// Every word a drawing shows, says or holds in a tip.
let private everyWord (drawing: DrawingSpec) : string =
    String.concat
        "\n"
        [ wordsOf drawing.Description
          yield! labelTexts drawing
          yield! drawing.Shapes |> List.map (fun shape -> wordsOf (styleOf shape).Tip) ]

let private curvesOf (drawing: DrawingSpec) : (CurveCommand list * DrawStyle) list =
    drawing.Shapes
    |> List.choose (fun shape ->
        match shape with
        | Shape.Curve(commands, style) -> Some(commands, style)
        | _ -> None)

let private ticksOf (name: string) : string list =
    labels (lowered (find name))
    |> List.filter (fun (_, _, _, style) -> style.TextAnchor = Some TextAnchor.End)
    |> List.map (fun (_, _, text, _) -> text)

let private lineOfPoints (field: string) (drawing: DrawingSpec) : DrawPoint list list =
    lineOf field drawing |> List.map fst

[<Tests>]
let tests =
    testList
        "Chart lowering — scales, time, curves and new kinds (Phase 3127)"
        [ yield! fixtureTests "forms" formFilesOf cases

          test "a chart that states the scale every chart has is the chart that states none" {
              for kind in [ ChartKind.Bar; ChartKind.Line; ChartKind.Area; ChartKind.Scatter ] do
                  let spec = chart kind "x" [ "y" ]

                  let rows: Row list =
                      [ for x, y in [ 1.0, 4.0; 2.0, 9.0 ] -> Map [ "x", box x; "y", box y ] ]

                  Expect.equal (json (scaled ChartYScale.IncludeZero spec) rows) (json spec rows) (sprintf "%A" kind)
          }

          test "a logarithmic axis is ticked at decades, or at 1, 2 and 5 where they are few" {
              Expect.equal (ticksOf "scale-log-on-decades") [ "1"; "10"; "100"; "1,000" ] "ends on its own decades"
              Expect.equal (ticksOf "scale-log-under-two-decades") [ "2"; "5"; "10"; "20"; "50"; "100" ] "1, 2 and 5"
              Expect.equal (ticksOf "scale-log-one-value") [ "20"; "50"; "100" ] "one value has a place between two"

              Expect.equal
                  (ticksOf "scale-log-currency")
                  [ "£100"; "£1K"; "£10K"; "£100K"; "£1M"; "£10M"; "£100M" ]
                  "lettered"
          }

          test "a symmetric logarithmic axis always ticks zero, and has no jump at its threshold" {
              for name in
                  [ "scale-symlog-both-sides"
                    "scale-symlog-at-the-threshold"
                    "scale-symlog-inside"
                    "scale-symlog-zeros" ] do
                  Expect.contains (ticksOf name) "0" name

              match lineOfPoints "load" (lowered (find "scale-symlog-at-the-threshold")) with
              | [ [ below; at; above; _ ] ] ->
                  Expect.isTrue (below.Y >= at.Y && at.Y >= above.Y) "in order"
                  Expect.isLessThan (below.Y - above.Y) 0.5 "and next to each other"
              | other -> failtestf "one line, got %A" other
          }

          test "a small step's ticks stand on their own numbers" {
              // P9: rounded to a hundredth, every tick of this axis stood at zero.
              let heights =
                  (lowered (find "scale-from-zero-small-step")).Shapes
                  |> List.choose (fun shape ->
                      match shape with
                      | Shape.Line(x1, y1, x2, y2, _) when y1 = y2 && x2 - x1 > 100.0 -> Some y1
                      | _ -> None)
                  |> List.distinct

              Expect.isGreaterThan heights.Length 3 "a gridline a tick"

              Expect.equal
                  (List.pairwise heights
                   |> List.map (fun (a, b) -> System.Math.Round(a - b))
                   |> List.distinct
                   |> List.length)
                  1
                  "evenly spaced"
          }

          test "values further apart than a number can say still end in a drawing" {
              // The span is infinite, and no power of ten passes it: the search for its
              // decade must stop by itself.
              let far =
                  { find "scale-fit" with
                      Rows = List.map (fun v -> [ Some(JStr "Mon"); Some(JFloat v) ]) [ -1.7e308; 1.7e308 ] }

              Expect.equal (lowered far).ViewBox (lowered (find "scale-fit")).ViewBox "the canvas"
          }

          test "a value its axis cannot place refuses the chart, and a withheld one says nothing" {
              match (let case = find "scale-log-zero-refused" in Charts.tryLower case.Spec (rowsOf case)) with
              | Error(Charts.NonPositiveOnLog("load", "Tue", "0", 2)) -> ()
              | other -> failtestf "expected the first and the count, got %A" other

              let withheld = find "scale-log-zero-withheld"
              Expect.isOk (Charts.tryLower withheld.Spec (rowsOf withheld)) "a withheld zero is not read"
          }

          test "a refusal shows its words, inside the canvas, in both layouts" {
              let refused = cases |> List.filter isRefused
              Expect.isGreaterThan refused.Length 12 "a case each"

              for case in refused do
                  for layout, width, height, drawing in bothLayouts case do
                      let words = labels drawing
                      let where = case.Name + ", " + layout
                      Expect.equal words.Length drawing.Shapes.Length (where + ": words and nothing else")

                      Expect.stringContains
                          (String.concat " " (labelTexts drawing))
                          "Chart not rendered: "
                          (where + ": says so")

                      match drawing.Description with
                      | Some _ ->
                          Expect.stringEnds
                              (String.concat " " (labelTexts drawing))
                              (wordsOf drawing.Description)
                              (where + ": the same words as its description")
                      | None -> ()

                      for x, y, text, style in words do
                          let size = style.FontSize |> Option.defaultValue 0.0

                          Expect.isTrue
                              (x >= 0.0
                               && x + TextMetrics.width size text <= width
                               && y - size >= -1.0
                               && y <= height)
                              (sprintf "%s: '%s' is inside" where text)
          }

          test "no form shows a withheld value" {
              for case in cases do
                  if case.Name.Contains "withheld" then
                      for layout, _, _, drawing in bothLayouts case do
                          for secret in [ "900"; "9000"; "9,000" ] do
                              Expect.isFalse
                                  ((everyWord drawing).Contains secret)
                                  (sprintf "%s, %s: '%s'" case.Name layout secret)

              Expect.contains (labelTexts (lowered (find "donut-withheld"))) "withheld" "the total would give it away"
              Expect.isFalse ((everyWord (lowered (find "donut-withheld"))).Contains "100") "and is not written"
          }

          test "a smooth line never passes the points it joins, nor crosses a gap" {
              for name in
                  [ "curve-smooth"
                    "curve-smooth-over-a-gap"
                    "curve-smooth-area"
                    "curve-smooth-stack" ] do
                  for commands, _ in curvesOf (lowered (find name)) do
                      let mutable from: DrawPoint = { X = 0.0; Y = 0.0 }

                      for command in commands do
                          match command with
                          | CurveCommand.CubicTo(c1, c2, last) ->
                              for c in [ c1; c2 ] do
                                  Expect.isTrue
                                      (c.Y >= min from.Y last.Y - 0.01 && c.Y <= max from.Y last.Y + 0.01)
                                      (sprintf "%s: %A between %A and %A" name c from last)

                              from <- last
                          | CurveCommand.MoveTo p
                          | CurveCommand.LineTo p -> from <- p
                          | _ -> ()

              Expect.equal (curvesOf (lowered (find "curve-smooth-over-a-gap"))).Length 1 "three points curve"
              Expect.equal (lineOfPoints "load" (lowered (find "curve-smooth-over-a-gap"))).Length 1 "two do not"
          }

          test "a stack's areas meet along the curve they share" {
              // The upper area's lower edge is the lower area's upper edge, run back.
              let washes =
                  curvesOf (lowered (find "curve-smooth-stack"))
                  |> List.map fst
                  |> List.filter (List.contains CurveCommand.Close)

              let forwards (commands: CurveCommand list) =
                  match commands with
                  | CurveCommand.MoveTo start :: rest ->
                      start
                      :: (rest
                          |> List.takeWhile (fun c -> c.IsCubicTo)
                          |> List.collect (fun c ->
                              match c with
                              | CurveCommand.CubicTo(a, b, p) -> [ a; b; p ]
                              | _ -> []))
                  | _ -> []

              let backwards (commands: CurveCommand list) =
                  let below = commands |> List.skipWhile (fun c -> not c.IsLineTo)

                  below
                  |> List.collect (fun c ->
                      match c with
                      | CurveCommand.LineTo p -> [ p ]
                      | CurveCommand.CubicTo(a, b, p) -> [ a; b; p ]
                      | _ -> [])
                  |> List.rev

              match washes with
              | [ lower; upper ] -> Expect.equal (backwards upper) (forwards lower) "one curve"
              | other -> failtestf "two areas, got %d" other.Length
          }

          test "a point with no neighbour is marked, and says its value" {
              let circles (name: string) =
                  (lowered (find name)).Shapes
                  |> List.choose (fun shape ->
                      match shape with
                      | Shape.Circle(_, _, _, style) -> Some(style.MarkId, wordsOf style.Tip)
                      | _ -> None)

              Expect.equal
                  (circles "lone-points")
                  [ Some "load|Mon", "load · Mon · 3"; Some "load|Wed", "load · Wed · 9" ]
                  "each lone point, and no other"

              Expect.equal (circles "lone-row").Length 1 "a chart of one row is not empty"
              Expect.equal (circles "markers").Length 4 "every point where they are asked for"
          }

          test "names at the lines' ends are all there, apart, and inside the canvas" {
              for case in endsCases do
                  let placed =
                      match diagnosed case with
                      | Ok(_, d) -> d.LegendPlacement = ChartLegendPosition.EndsWithSeries
                      | Error _ -> false

                  if placed then
                      for layout, width, _, drawing in bothLayouts case do
                          let coloured =
                              labels drawing
                              |> List.filter (fun (_, _, _, style) ->
                                  match style.Fill with
                                  | Some(Binding.Static(Some "currentColor")) -> false
                                  | _ -> true)

                          let where = case.Name + ", " + layout

                          // The compact canvas may have to give the names to its legend.
                          if layout = "wide" || not coloured.IsEmpty then
                              Expect.equal
                                  coloured.Length
                                  (ChartColumns.series case.Spec).Length
                                  (where + ": each name")

                          for (_, a, _, _), (_, b, _, _) in
                              coloured |> List.sortBy (fun (_, y, _, _) -> y) |> List.pairwise do
                              Expect.isGreaterThan (b - a) 14.0 (where + ": a line apart")

                          for x, _, text, style in coloured do
                              Expect.isLessThanOrEqual
                                  (x + TextMetrics.width (defaultArg style.FontSize 0.0) text)
                                  width
                                  (where + ": inside")
          }

          test "names that cannot all be placed go to the legend column, and the chart says so" {
              for name in [ "ends-too-many"; "ends-nothing-drawn"; "ends-long-name" ] do
                  let case = find name

                  match diagnosed case with
                  | Ok(_, diagnostics) ->
                      Expect.equal diagnostics.LegendPlacement ChartLegendPosition.Right name

                      Expect.contains
                          (diagnostics.Findings |> List.map _.Code)
                          "series-labels-unplaced"
                          (name + ": reported")
                  | Error refusal -> failtestf "%s: %A" name refusal

                  for column in List.tail case.Columns |> List.filter (fun name -> name.Length < 30) do
                      Expect.contains (labelTexts (lowered case)) column (name + ": no name is dropped")
          }

          test "no two times on the axis read alike" {
              for case in timeCases do
                  if not (isRefused case) then
                      for layout, width, height, drawing in bothLayouts case do
                          // Under the plot: the times, then the days they fall on.
                          let below =
                              labels drawing
                              |> List.filter (fun (_, y, text, _) ->
                                  y > height * 0.6 && text.Length > 0 && System.Char.IsDigit text.[0])

                          // A faceted chart's two panels stand side by side.
                          let panel (x: float) : int =
                              if case.Spec.FacetField.IsSome && x > width / 2.0 then
                                  1
                              else
                                  0

                          for (_, y), row in below |> List.groupBy (fun (x, y, _, _) -> panel x, y) do
                              let texts = row |> List.map (fun (_, _, text, _) -> text)

                              Expect.isFalse
                                  (texts |> List.exists (fun text -> text.Contains "…"))
                                  (case.Name + ": whole")

                              if List.distinct texts <> texts then
                                  let daysBelow =
                                      below |> List.filter (fun (_, at, text, _) -> at > y && text.Contains " ")

                                  Expect.isGreaterThan
                                      daysBelow.Length
                                      1
                                      (sprintf "%s, %s: %A name their days" case.Name layout texts)
          }

          test "a histogram's bar covers its bin, and a gap between bins stays one" {
              match bars (lowered (find "histogram-gap")) with
              | [ (_, (x1, _, w1, _), _); (_, (x2, _, w2, _), _); (_, (x3, _, w3, _), _) ] ->
                  Expect.floatClose Accuracy.low (x2 - x1) (w1 + 1.0) "a hairline between neighbours"
                  Expect.equal (w1, w2) (w2, w3) "one width"
                  Expect.isGreaterThan (x3 - x2) (2.5 * w2) "twenty years are missing and look it"
              | other -> failtestf "three bars, got %d" other.Length
          } ]

let private defectsOf (spec: ChartSpec<obj>) : (string * string) list =
    match PreEmitValidate.validate (Fuaran.chart "c" spec) with
    | Ok() -> []
    | Error defects ->
        defects
        |> List.map PreEmitValidate.describe
        |> List.map (fun (code, _, message) -> code, message)
        // A static source of no rows has no column to ground, and says so of none.
        |> List.filter (fun (code, _) -> code <> "FUARAN086")

let internal refused (code: string) (words: string) (spec: ChartSpec<obj>) : unit =
    let found = defectsOf spec

    Expect.isTrue
        (found |> List.exists (fun (c, message) -> c = code && message.Contains words))
        (sprintf "%s naming '%s': found %A" code words found)

let internal admitted (what: string) (spec: ChartSpec<obj>) : unit = Expect.isEmpty (defectsOf spec) what

let private overRows (rows: Row list) (spec: ChartSpec<obj>) : ChartSpec<obj> =
    { spec with
        Source = Binding.Static(Some(Seq.ofList rows)) }

[<Tests>]
let validatorTests =
    let plain (kind: ChartKind) = chart kind "x" [ "y" ]
    let nonlinear = [ ChartYScale.FitData; ChartYScale.Log10; ChartYScale.SymLog 1.0 ]

    let right (field: string) =
        { Defaults.chartSeries field with
            Axis = Some ChartSeriesAxis.Secondary }

    let asBar (series: ChartSeriesSpec) =
        { series with
            Kind = Some ChartSeriesKind.Bar }

    testList
        "Chart validation — scales, time, curves and new kinds (Phase 3127)"
        [ test "FUARAN212: a scale is refused wherever a mark is measured from zero" {
              for scale in nonlinear do
                  admitted "a line" (plain ChartKind.Line |> scaled scale)
                  admitted "scatter points" (plain ChartKind.Scatter |> scaled scale)
                  refused "FUARAN212" "'y'" (plain ChartKind.Bar |> scaled scale)
                  refused "FUARAN212" "'y'" (plain ChartKind.Area |> scaled scale)

                  refused
                      "FUARAN212"
                      "yScale"
                      { scaled scale (plain ChartKind.Area) with
                          Stacked = true
                          Normalized = true }

                  // One bar among an axis's lines is enough, and it is the one named.
                  let mixed: ChartSpec<obj> =
                      { Defaults.chart with
                          Kind = ChartKind.Line
                          XField = "x"
                          Series = Some [ Defaults.chartSeries "a"; asBar (Defaults.chartSeries "b") ] }

                  refused "FUARAN212" "'b'" (scaled scale mixed)

                  // The other axis is its own.
                  admitted
                      "bars on the left, a line on a scaled right axis"
                      { mixed with
                          Series = Some [ asBar (Defaults.chartSeries "b"); right "a" ]
                          Y2Scale = Some scale }

                  refused
                      "FUARAN212"
                      "y2Scale"
                      { mixed with
                          Series = Some [ Defaults.chartSeries "a"; asBar (right "b") ]
                          Y2Scale = Some scale }

              for kind in [ ChartKind.Bar; ChartKind.Line; ChartKind.Area; ChartKind.Scatter ] do
                  admitted "the scale every chart has" (plain kind |> scaled ChartYScale.IncludeZero)

              for kind in [ ChartKind.Pie; ChartKind.Donut; ChartKind.Heatmap; ChartKind.Histogram ] do
                  refused "FUARAN172" "yScale" (plain kind |> scaled ChartYScale.FitData)
          }

          test "FUARAN212: a threshold is a finite distance above zero" {
              for threshold in [ 0.0; -1.0; nan; infinity ] do
                  refused "FUARAN212" "linearThreshold" (plain ChartKind.Line |> scaled (ChartYScale.SymLog threshold))
          }

          test "FUARAN212: a logarithm has no place for zero, in a row or an annotation" {
              let logarithmic = plain ChartKind.Line |> scaled ChartYScale.Log10

              let row (y: float) =
                  Map [ "x", box "a"; "y", box y; "off", box true ]

              refused "FUARAN212" "0 in 'y'" (overRows [ row 3.0; row 0.0 ] logarithmic)
              refused "FUARAN212" "-2 in 'y'" (overRows [ row -2.0 ] logarithmic)
              admitted "above zero" (overRows [ row 3.0 ] logarithmic)

              admitted
                  "a withheld row's value is neither judged nor named"
                  { overRows [ row -2.0 ] logarithmic with
                      WithheldField = Some "off" }

              refused
                  "FUARAN212"
                  "at 0"
                  { logarithmic with
                      Annotations = Some [ ChartAnnotation.ReferenceLine(0.0, None) ] }

              refused
                  "FUARAN212"
                  "at -1"
                  { logarithmic with
                      Annotations = Some [ ChartAnnotation.RangeBand(ChartAnnotationRange.ValueRange(-1.0, 5.0), None) ] }
          }

          test "FUARAN172: a curve, markers and names at the ends are a line's" {
              let withAll (spec: ChartSpec<obj>) =
                  { spec with
                      Curve = Some CurveMethod.Step
                      Markers = true
                      LegendPosition = Some ChartLegendPosition.EndsWithSeries }

              for kind in [ ChartKind.Line; ChartKind.Area ] do
                  admitted "a line and an area" (withAll (plain kind))

              for kind in
                  [ ChartKind.Bar
                    ChartKind.Scatter
                    ChartKind.Pie
                    ChartKind.Donut
                    ChartKind.Heatmap
                    ChartKind.Histogram ] do
                  for words in [ "curve"; "markers"; "EndsWithSeries" ] do
                      refused "FUARAN172" words (withAll (plain kind))

              let mixed: ChartSpec<obj> =
                  { Defaults.chart with
                      Kind = ChartKind.Line
                      XField = "x"
                      Series = Some [ Defaults.chartSeries "a"; asBar (Defaults.chartSeries "b") ] }

              admitted
                  "a curve beside bars"
                  { mixed with
                      Curve = Some CurveMethod.Step }

              refused
                  "FUARAN172"
                  "EndsWithSeries"
                  { mixed with
                      LegendPosition = Some ChartLegendPosition.EndsWithSeries }
          }

          test "FUARAN213: a histogram is given its bins" {
              let histogram =
                  { plain ChartKind.Histogram with
                      BinEndField = Some "to" }

              let bins (bounds: (obj * obj) list) =
                  overRows [ for lo, hi in bounds -> Map [ "x", lo; "to", hi; "y", box 1.0 ] ] histogram

              admitted "side by side and apart" (bins [ box 0.0, box 10.0; box 10.0, box 20.0; box 40.0, box 50.0 ])
              refused "FUARAN213" "binEndField" { histogram with BinEndField = None }

              refused
                  "FUARAN213"
                  "2 value columns"
                  { histogram with
                      YFields = [ "y"; "z" ] }

              refused
                  "FUARAN213"
                  "xScale"
                  { histogram with
                      XScale = Some ChartXScale.Temporal }

              refused "FUARAN213" "bin 2" (bins [ box 0.0, box 10.0; box 10.0, box "?" ])
              refused "FUARAN213" "bin 1" (bins [ box 5.0, box 5.0 ])
              refused "FUARAN213" "starts before" (bins [ box 10.0, box 20.0; box 0.0, box 10.0 ])
              refused "FUARAN213" "overlaps" (bins [ box 0.0, box 10.0; box 5.0, box 15.0 ])
              refused "FUARAN213" "not as wide" (bins [ box 0.0, box 10.0; box 10.0, box 65.0 ])

              refused
                  "FUARAN172"
                  "binEndField"
                  { plain ChartKind.Bar with
                      BinEndField = Some "to" }
          }

          test "FUARAN214: a donut has a hole, and its total gives no withheld slice away" {
              let donut = plain ChartKind.Donut
              admitted "a hole of half" { donut with InnerRadius = Some 0.5 }

              for r in [ 0.0; 1.0; -0.2; nan ] do
                  refused "FUARAN214" "innerRadius" { donut with InnerRadius = Some r }

              let slices (off: bool) =
                  { donut with
                      WithheldField = Some "off"
                      CentreLabel = lit "Total" }
                  |> overRows
                      [ Map [ "x", box "a"; "y", box 3.0; "off", box off ]
                        Map [ "x", box "b"; "y", box 4.0; "off", box false ] ]

              admitted "nothing withheld" (slices false)
              refused "FUARAN214" "centreLabel" (slices true)

              refused
                  "FUARAN172"
                  "innerRadius"
                  { plain ChartKind.Pie with
                      InnerRadius = Some 0.5 }

              refused
                  "FUARAN172"
                  "centreLabel"
                  { plain ChartKind.Pie with
                      CentreLabel = lit "Total" }
          }

          test "an instant is a date a time axis takes, with its time of day and its offset" {
              let marked (scale: ChartXScale) (at: string) =
                  { plain ChartKind.Line with
                      XScale = Some scale
                      Annotations = Some [ ChartAnnotation.EventMarker(ChartAnnotationX.Date at, None) ] }

              for at in
                  [ "2026-03-01"
                    "2026-03-01T09:30"
                    "2026-03-01T09:30:15.250Z"
                    "2026-03-01T09:30+05:30"
                    "1969-07-20T20:17:40Z" ] do
                  admitted at (marked ChartXScale.Instant at)

              for at in
                  [ "2026-02-29T09:30Z"
                    "2026-03-01T24:00Z"
                    "2026-03-01T09:60Z"
                    "2026-03-01 09:30"
                    "2026-03-01T9:30Z"
                    "tomorrow" ] do
                  Expect.isNonEmpty (defectsOf (marked ChartXScale.Instant at)) at
          }
          test "what a column must be follows from the axis it is placed on" {
              let classOf (spec: ChartSpec<obj>) = QueryBinding.chartXClass spec

              for scale in [ ChartXScale.Temporal; ChartXScale.Instant ] do
                  Expect.equal
                      (classOf
                          { plain ChartKind.Line with
                              XScale = Some scale })
                      QueryBinding.BindingSinkClass.Temporal
                      (sprintf "%A" scale)

              Expect.equal (classOf (plain ChartKind.Histogram)) QueryBinding.BindingSinkClass.Numeric "a bin's start"
              Expect.equal (classOf (plain ChartKind.Donut)) QueryBinding.BindingSinkClass.Categorical "a slice's name"
          } ]
