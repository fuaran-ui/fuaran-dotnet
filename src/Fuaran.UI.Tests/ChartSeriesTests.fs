module Fuaran.UI.Tests.ChartSeriesTests

#nowarn "3261" // `box` is legitimately nullable here.

// ============================================================================
//  Phase 3126 (D90) — a chart that states its series one by one: the mark, the
//  axis, the stack, the interval and the role of each, shares of a total, and
//  the fact each mark was drawn from.
//
//  `wire-format-fixtures/chart-lowering/series/` pins it for every host. A
//  case's input holds the CHART AS IT IS ON THE WIRE (`node`, its rows a query
//  named `rows`) and the rows (`data`), so a host certifies through its own
//  decoder. Beside it stand what the chart lowers to (`expected`), what that
//  lowering measured of itself (`diagnostics`, §3.6.46) and its data table
//  (`table`). A subfamily, because a host lowers this family when it adopts it.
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

type private Case =
    {
        Name: string
        Spec: ChartSpec<obj>
        Columns: string list
        /// The cells of each row, in column order. A missing one is left out.
        Rows: JVal option list list
    }

let private n (v: float) = Some(JFloat v)
let private t (s: string) = Some(JStr s)
let private flag (b: bool) = Some(JBool b)
let private none: JVal option = None

let private lit (s: string) = Some(TextSource.Literal s)

let private bySeries (kind: ChartKind) (x: string) (series: ChartSeriesSpec list) : ChartSpec<obj> =
    { Defaults.chart with
        Kind = kind
        XField = x
        Series = Some series }

let private s (field: string) = Defaults.chartSeries field

let private labelled (label: string) (series: ChartSeriesSpec) = { series with Label = lit label }

let private drawnAs (kind: ChartSeriesKind) (series: ChartSeriesSpec) = { series with Kind = Some kind }

let private onRight (series: ChartSeriesSpec) =
    { series with
        Axis = Some ChartSeriesAxis.Secondary }

let private inStack (group: string) (series: ChartSeriesSpec) = { series with StackGroup = Some group }
let private playing (role: ChartSeriesRole) (series: ChartSeriesSpec) = { series with Role = Some role }

let private between (low: string) (high: string) (series: ChartSeriesSpec) =
    { series with
        Interval = Some { Low = low; High = high } }

let private months = [ "Jan"; "Feb"; "Mar"; "Apr"; "May"; "Jun" ]

let private quarterly = [ "quarter"; "north"; "south"; "west" ]

let private quarterlyRows =
    [ [ t "Q1"; n 30.0; n 20.0; n 10.0 ]
      [ t "Q2"; n 45.0; n 25.0; n 5.0 ]
      [ t "Q3"; n 40.0; none; n 40.0 ]
      [ t "Q4"; n 12.0; n 36.0; n 24.0 ] ]

let private tradingColumns = [ "month"; "revenue"; "margin" ]

let private tradingRows =
    [ for month, revenue, margin in
          List.zip3
              months
              [ 4200000.0; 4650000.0; 5100000.0; 4800000.0; 5600000.0; 6100000.0 ]
              [ 0.212; 0.224; 0.231; 0.219; 0.244; 0.252 ] -> [ t month; n revenue; n margin ] ]

let private trading =
    { bySeries
          ChartKind.Bar
          "month"
          [ s "revenue" |> labelled "Revenue"
            s "margin" |> labelled "Margin" |> drawnAs ChartSeriesKind.Line |> onRight ] with
        Title = lit "Revenue and margin"
        ValueFormat = Some(Format.Currency("GBP", None))
        Y2Format = Some(Format.Percent None) }

let private cases: Case list =
    [ // The chart this phase was asked for: a bar on the left in millions of a
      // currency, a rate on the right, and a label at every end.
      { Name = "bar-line-right-axis"
        Spec =
          { trading with
              DataLabels = Some ChartDataLabels.Ends }
        Columns = tradingColumns
        Rows = tradingRows }
      // A bar, a line and an area, each stated last to first against the order
      // they are painted in.
      { Name = "three-kinds"
        Spec =
          { bySeries
                ChartKind.Bar
                "month"
                [ s "target" |> drawnAs ChartSeriesKind.Line
                  s "orders"
                  s "capacity" |> drawnAs ChartSeriesKind.Area ] with
              Title = lit "Orders against capacity" }
        Columns = [ "month"; "orders"; "target"; "capacity" ]
        Rows =
          [ for month, orders, target, capacity in
                [ "Jan", 120.0, 130.0, 180.0
                  "Feb", 145.0, 140.0, 180.0
                  "Mar", 160.0, 150.0, 200.0
                  "Apr", 138.0, 160.0, 200.0
                  "May", 172.0, 170.0, 220.0 ] -> [ t month; n orders; n target; n capacity ] ] }
      // Two stacks to a category, each labelled with its own total.
      { Name = "two-stack-groups"
        Spec =
          { bySeries
                ChartKind.Bar
                "quarter"
                [ s "plan_home" |> inStack "plan" |> labelled "Plan, home"
                  s "plan_away" |> inStack "plan" |> labelled "Plan, away"
                  s "home" |> inStack "actual" |> labelled "Actual, home"
                  s "away" |> inStack "actual" |> labelled "Actual, away" ] with
              Title = lit "Plan and actual"
              DataLabels = Some ChartDataLabels.Ends }
        Columns = [ "quarter"; "plan_home"; "plan_away"; "home"; "away" ]
        Rows =
          [ [ t "Q1"; n 30.0; n 20.0; n 28.0; n 24.0 ]
            [ t "Q2"; n 35.0; n 22.0; n 41.0; n 19.0 ]
            [ t "Q3"; n 38.0; n 25.0; n 36.0; none ] ] }
      // A stack, a series in no group beside it, and a line over both.
      { Name = "stack-beside-bar"
        Spec =
          { bySeries
                ChartKind.Bar
                "quarter"
                [ s "north" |> inStack "regions"
                  s "south" |> inStack "regions"
                  s "west"
                  s "north_target" |> drawnAs ChartSeriesKind.Line ] with
              DataLabels = Some ChartDataLabels.Ends }
        Columns = quarterly @ [ "north_target" ]
        Rows =
          List.zip quarterlyRows [ 34.0; 40.0; 44.0; 20.0 ]
          |> List.map (fun (row, target) -> row @ [ n target ]) }
      // Shares: a missing value adds nothing to its total, and a category whose
      // total is zero draws nothing.
      { Name = "bar-normalized"
        Spec =
          { bySeries ChartKind.Bar "quarter" (quarterly.Tail |> List.map s) with
              Title = lit "Share of orders"
              Stacked = true
              Normalized = true
              DataLabels = Some ChartDataLabels.Ends
              Annotations =
                  Some
                      [ ChartAnnotation.ReferenceLine(0.5, lit "Half")
                        ChartAnnotation.ReferenceLine(50.0, lit "No such share") ] }
        Columns = quarterly
        Rows = quarterlyRows @ [ [ t "Q5"; n 0.0; n 0.0; none ] ] }
      // The shorthand reads the member too.
      { Name = "area-normalized"
        Spec =
          { Defaults.chart with
              Kind = ChartKind.Area
              XField = "quarter"
              YFields = quarterly.Tail
              Title = lit "Share of orders"
              Stacked = true
              Normalized = true
              DataLabels = Some ChartDataLabels.Ends }
        Columns = quarterly
        Rows = quarterlyRows }
      // A withheld slice makes its category's total unknown, so the category
      // draws its placeholders and no share.
      { Name = "bar-normalized-withheld"
        Spec =
          { bySeries ChartKind.Bar "quarter" (quarterly.Tail |> List.map s) with
              Stacked = true
              Normalized = true
              WithheldField = Some "suppressed" }
        Columns = quarterly @ [ "suppressed" ]
        Rows = quarterlyRows |> List.mapi (fun i row -> row @ [ flag (i = 1) ]) }
      // A negative value has no share: refused, never drawn.
      { Name = "bar-normalized-negative-refused"
        Spec =
          { bySeries ChartKind.Bar "quarter" (quarterly.Tail |> List.map s) with
              Stacked = true
              Normalized = true }
        Columns = quarterly
        Rows = [ [ t "Q1"; n 30.0; n -20.0; n 10.0 ]; [ t "Q2"; n 45.0; n 25.0; n -5.0 ] ] }
      // The forecast carries on from the last actual, dashed, in its own band.
      { Name = "line-forecast"
        Spec =
          { bySeries
                ChartKind.Line
                "month"
                [ s "actual" |> labelled "Users"
                  s "forecast"
                  |> labelled "Users"
                  |> playing ChartSeriesRole.Forecast
                  |> between "low" "high" ] with
              Title = lit "Active users"
              DataLabels = Some ChartDataLabels.Ends }
        Columns = [ "month"; "actual"; "forecast"; "low"; "high" ]
        Rows =
          [ [ t "Jan"; n 210.0; none; none; none ]
            [ t "Feb"; n 232.0; none; none; none ]
            [ t "Mar"; n 251.0; n 251.0; n 251.0; n 251.0 ]
            [ t "Apr"; none; n 268.0; n 259.0; n 277.0 ]
            [ t "May"; none; n 284.0; n 266.0; n 302.0 ]
            [ t "Jun"; none; n 299.0; n 271.0; n 327.0 ] ] }
      // A translucent forecast bar in the actual's own slot of the stack.
      { Name = "bar-forecast"
        Spec =
          { bySeries
                ChartKind.Bar
                "quarter"
                [ s "booked" |> inStack "year"
                  s "expected" |> inStack "year" |> playing ChartSeriesRole.Forecast ] with
              Title = lit "Bookings" }
        Columns = [ "quarter"; "booked"; "expected" ]
        Rows =
          [ [ t "Q1"; n 40.0; none ]
            [ t "Q2"; n 44.0; none ]
            [ t "Q3"; n 21.0; n 27.0 ]
            [ t "Q4"; none; n 52.0 ] ] }
      // Each role on each kind of mark, told apart by paint and by words.
      { Name = "roles-on-every-mark"
        Spec =
          { bySeries
                ChartKind.Line
                "month"
                [ s "this_year" |> labelled "This year"
                  s "last_year" |> labelled "Last year" |> playing ChartSeriesRole.Comparison
                  s "outlook" |> drawnAs ChartSeriesKind.Area |> playing ChartSeriesRole.Forecast
                  s "peer" |> drawnAs ChartSeriesKind.Bar |> playing ChartSeriesRole.Comparison ] with
              LegendPosition = Some ChartLegendPosition.Bottom }
        Columns = [ "month"; "this_year"; "last_year"; "outlook"; "peer" ]
        Rows =
          [ for month, a, b, c, d in
                [ "Jan", 21.0, 18.0, 30.0, 12.0
                  "Feb", 24.0, 20.0, 31.0, 14.0
                  "Mar", 28.0, 21.0, 33.0, 17.0
                  "Apr", 27.0, 25.0, 36.0, 15.0 ] -> [ t month; n a; n b; n c; n d ] ] }
      // An interval on each series that states one: bars on the bars, a band on
      // the line, against its own axis.
      { Name = "interval-by-series"
        Spec =
          bySeries
              ChartKind.Bar
              "arm"
              [ s "effect" |> between "effect_low" "effect_high"
                s "control"
                s "rate"
                |> drawnAs ChartSeriesKind.Line
                |> onRight
                |> between "rate_low" "rate_high" ]
        Columns =
          [ "arm"
            "effect"
            "effect_low"
            "effect_high"
            "control"
            "rate"
            "rate_low"
            "rate_high" ]
        Rows =
          [ [ t "A"; n 12.0; n 9.0; n 15.0; n 8.0; n 0.4; n 0.3; n 0.55 ]
            [ t "B"; n 18.0; n 14.0; n 22.0; n 9.0; n 0.5; n 0.42; n 0.6 ]
            [ t "C"; n 7.0; none; n 10.0; n 8.5; n 0.35; n 0.28; n 0.41 ] ] }
      // The right axis below zero: both zeros stand at one height, and the line's
      // end is clear of the bars and labelled.
      { Name = "right-axis-negative"
        Spec =
          { bySeries
                ChartKind.Bar
                "month"
                [ s "revenue"
                  s "growth" |> drawnAs ChartSeriesKind.Line |> onRight |> labelled "Growth" ] with
              Y2Title = lit "Growth on the month before"
              Y2Format = Some(Format.Percent(Some 1))
              DataLabels = Some ChartDataLabels.Ends
              Annotations = Some [ ChartAnnotation.ReferenceLine(90.0, lit "Target") ] }
        Columns = [ "month"; "revenue"; "growth" ]
        Rows =
          [ for month, revenue, growth in
                [ "Jan", 82.0, 0.021
                  "Feb", 79.0, -0.037
                  "Mar", 88.0, 0.114
                  "Apr", 84.0, -0.045 ] -> [ t month; n revenue; n growth ] ] }
      // Dates along x, two lines and the finer steps of a rate, under a subtitle.
      { Name = "temporal-two-lines"
        Spec =
          { bySeries ChartKind.Line "day" [ s "spend"; s "conversion" |> onRight |> labelled "Conversion" ] with
              XScale = Some ChartXScale.Temporal
              Title = lit "Spend and conversion"
              Subtitle = lit "Weekly, in pounds"
              ValueFormat = Some(Format.Currency("GBP", None))
              Y2Format = Some(Format.Percent None)
              DataLabels = Some ChartDataLabels.Ends }
        Columns = [ "day"; "spend"; "conversion" ]
        Rows =
          [ for day, spend, conversion in
                [ "2026-01-05", 1200000.0, 0.011
                  "2026-01-12", 1350000.0, 0.0125
                  "2026-01-19", 1500000.0, 0.012
                  "2026-01-26", 1420000.0, 0.0165
                  "2026-02-02", 1610000.0, 0.018 ] -> [ t day; n spend; n conversion ] ] }
      // Ranked by a column nothing plots, with a withheld row last: the bar's
      // placeholder on the zero line, the line's above it.
      { Name = "sorted-withheld"
        Spec =
          { bySeries ChartKind.Bar "team" [ s "score"; s "average" |> drawnAs ChartSeriesKind.Line ] with
              SortBy =
                  Some
                      { Field = "rank"
                        Direction = SortDirection.Asc }
              WithheldField = Some "suppressed"
              LegendPosition = Some ChartLegendPosition.Top }
        Columns = [ "team"; "score"; "average"; "rank"; "suppressed" ]
        Rows =
          [ [ t "Mill Lane"; n 58.0; n 55.0; n 2.0; flag false ]
            [ t "Old Town"; n 90.0; n 60.0; n 1.5; flag true ]
            [ t "Quay"; n 77.0; n 61.0; n 1.0; flag false ]
            [ t "Station"; n 42.0; n 50.0; n 3.0; flag false ] ] }
      // Bars on one axis are drawn across.
      { Name = "horizontal-stack"
        Spec =
          { bySeries
                ChartKind.Bar
                "team"
                [ s "won" |> inStack "all" |> labelled "Won"
                  s "open" |> inStack "all" |> labelled "Open" |> playing ChartSeriesRole.Forecast ] with
              Orientation = Orientation.Horizontal
              DataLabels = Some ChartDataLabels.Ends }
        Columns = [ "team"; "won"; "open" ]
        Rows =
          [ [ t "Harbour Road"; n 42.0; n 12.0 ]
            [ t "Mill Lane"; n 77.0; n 5.0 ]
            [ t "North Quay"; n 58.0; n 21.0 ] ] }
      // A mix cannot be drawn across: it is drawn upright, whole.
      { Name = "horizontal-mix-neutralised"
        Spec =
          { bySeries ChartKind.Bar "team" [ s "won"; s "open" |> drawnAs ChartSeriesKind.Line ] with
              Orientation = Orientation.Horizontal }
        Columns = [ "team"; "won"; "open" ]
        Rows = [ [ t "Mill Lane"; n 77.0; n 5.0 ]; [ t "North Quay"; n 58.0; n 21.0 ] ] }
      // Panels under one value scale, each with the bars and the line.
      { Name = "facets"
        Spec =
          { bySeries
                ChartKind.Bar
                "quarter"
                [ s "sales"; s "target" |> drawnAs ChartSeriesKind.Line |> labelled "Target" ] with
              FacetField = Some "region"
              FactField = Some "id" }
        Columns = [ "quarter"; "sales"; "target"; "region"; "id" ]
        Rows =
          [ [ t "Q1"; n 30.0; n 28.0; t "North"; t "f1" ]
            [ t "Q2"; n 45.0; n 40.0; t "North"; t "f2" ]
            [ t "Q1"; n 22.0; n 25.0; t "South"; t "f3" ]
            [ t "Q2"; n 31.0; n 27.0; t "South"; t "f4" ]
            [ t "Q3"; n 41.0; n 30.0; t "South"; t "f5" ] ] }
      // What the validator refuses is drawn as if it were absent: every series
      // on the right is every series on the left, a chart's own interval is no
      // series', a column is plotted once and shares need a stack.
      { Name = "members-neutralised"
        Spec =
          { bySeries
                ChartKind.Bar
                "quarter"
                [ s "north" |> onRight
                  s "south" |> onRight |> drawnAs ChartSeriesKind.Line
                  s "north" |> labelled "Again" ] with
              YFields = [ "west" ]
              Interval = Some { Low = "south"; High = "west" }
              Normalized = true
              Y2Title = lit "Nowhere" }
        Columns = quarterly
        Rows = quarterlyRows }
      // A label whose text is not known here is drawn as authored where nothing
      // need be said beside it, and the column names the series elsewhere.
      { Name = "labels-translated"
        Spec =
          bySeries
              ChartKind.Bar
              "quarter"
              [ { s "north" with
                    Label = Some(TextSource.I18n("chart.north", Map.empty)) }
                { s "south" with
                    Label = Some(TextSource.I18n("chart.south", Map.empty))
                    Role = Some ChartSeriesRole.Forecast }
                s "west" |> onRight |> labelled "West & \"beyond\" <all>" ]
        Columns = quarterly
        Rows = quarterlyRows }
      // Long names at the top: each takes a row, and the plot starts below both.
      { Name = "right-axis-crowded"
        Spec =
          { bySeries
                ChartKind.Bar
                "region"
                [ s "notional" |> labelled "Notional outstanding at the end of the period"
                  s "exposure"
                  |> drawnAs ChartSeriesKind.Line
                  |> onRight
                  |> labelled "Exposure after netting and collateral" ] with
              Title = lit "Crowded"
              LegendPosition = Some ChartLegendPosition.Top }
        Columns = [ "region"; "notional"; "exposure" ]
        Rows = [ [ t "North"; n 1.0e18; n 2.0e18 ]; [ t "South"; n 3.0e18; n 4.5e18 ] ] }
      // The fact each mark was drawn from: a bar's by the chart's column, by its
      // own where it names one, and none on a line or an empty cell.
      { Name = "fact-bar"
        Spec =
          { bySeries
                ChartKind.Bar
                "quarter"
                [ s "north"
                  { s "south" with
                      FactField = Some "south_id" }
                  s "west" |> drawnAs ChartSeriesKind.Line ] with
              FactField = Some "id" }
        Columns = quarterly @ [ "id"; "south_id" ]
        Rows =
          [ for row, id, own in
                List.zip3 quarterlyRows [ t "a1"; n 7.0; none; t "a4" ] [ t "s1"; t "s2"; t "s3"; t "s4" ] ->
                row @ [ id; own ] ] }
      { Name = "fact-scatter"
        Spec =
          { Defaults.chart with
              Kind = ChartKind.Scatter
              XField = "spend"
              YFields = [ "return" ]
              FactField = Some "id"
              WithheldField = Some "suppressed" }
        Columns = [ "spend"; "return"; "id"; "suppressed" ]
        Rows =
          [ [ n 10.0; n 12.0; t "p1"; flag false ]
            [ n 20.0; n 30.0; t "p2"; flag true ]
            [ n 35.0; n 41.0; t "p3"; flag false ] ] }
      { Name = "fact-pie"
        Spec =
          { Defaults.chart with
              Kind = ChartKind.Pie
              XField = "channel"
              YFields = [ "share" ]
              FactField = Some "id" }
        Columns = [ "channel"; "share"; "id" ]
        Rows =
          [ [ t "Search"; n 45.0; t "c1" ]
            [ t "Social"; n 30.0; t "c2" ]
            [ t "Direct"; n 25.0; t "c3" ] ] }
      { Name = "fact-heatmap"
        Spec =
          { Defaults.chart with
              Kind = ChartKind.Heatmap
              XField = "week"
              YFields = [ "site"; "visits" ]
              FactField = Some "id" }
        Columns = [ "week"; "site"; "visits"; "id" ]
        Rows =
          [ [ t "W1"; t "Leeds"; n 4.0; t "h1" ]
            [ t "W2"; t "Leeds"; n 9.0; t "h2" ]
            [ t "W1"; t "York"; none; t "h3" ]
            [ t "W2"; t "York"; n 6.0; t "h4" ]
            [ t "W2"; t "York"; n 7.0; t "never read" ] ] }
      // A fact id is the data's own text, whatever is in it.
      { Name = "fact-hostile-text"
        Spec =
          { Defaults.chart with
              Kind = ChartKind.Bar
              XField = "quarter"
              YFields = [ "north" ]
              FactField = Some "id" }
        Columns = [ "quarter"; "north"; "id" ]
        Rows =
          [ [ t "Q1"; n 3.0; t "\"><script>alert(1)</script>" ]
            [ t "Q2"; n 5.0; t "a&b 'c' <d> é" ] ] } ]

let private cellOf (cell: JVal) : obj =
    match cell with
    | JStr text -> box text
    | JFloat v -> box v
    | JBool b -> box b
    | other -> failwithf "not a cell: %A" other

let private cellsOf (case: Case) (cells: JVal option list) : (string * JVal) list =
    List.zip case.Columns cells
    |> List.choose (fun (column, cell) -> cell |> Option.map (fun v -> column, v))

let private rowsOf (case: Case) : Row list =
    case.Rows
    |> List.map (
        cellsOf case
        >> List.map (fun (column, cell) -> column, cellOf cell)
        >> Map.ofList
    )

let private inputJson (case: Case) : string =
    let onTheWire =
        { case.Spec with
            Source = Binding.Query("rows", (fun raw -> unbox raw), None) }

    let data = JArr [ for cells in case.Rows -> JObj(cellsOf case cells) ]

    "{\"data\":"
    + Canonical.write Rendering.CrossHost data
    + ",\"node\":"
    + CanonicalJson.encodeNode (Fuaran.chart ("chart-" + case.Name) onTheWire)
    + "}"

let private limits = Charts.ChartLimits.defaults

let private diagnosed (case: Case) =
    Charts.tryLowerWithDiagnostics limits Charts.ChartStyle.defaults case.Spec (rowsOf case)

let private lowered (case: Case) : DrawingSpec = Charts.lower case.Spec (rowsOf case)

let private drawingJson (name: string) (drawing: DrawingSpec) : string =
    let node: Node<obj> = Fuaran.drawingSpec ("chart-" + name) drawing
    CanonicalJson.encodeNode node

/// The four files of a case, by the suffix each takes.
let private filesOf (case: Case) : (string * string) list =
    [ ".input.json", inputJson case
      ".expected.json", drawingJson case.Name (lowered case)
      ".diagnostics.json", (diagnosed case |> Result.map snd |> Charts.ChartLayoutDiagnostics.encode)
      ".table.json", ChartTableTests.tableJson (Charts.tableModel case.Spec (rowsOf case)) ]

let private find (name: string) : Case =
    cases |> List.find (fun c -> c.Name = name)

// ── Readers of a drawing ─────────────────────────────────────────────────────

let private styleOf (shape: Shape) : DrawStyle =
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

let private wordsOf (text: TextSource option) : string =
    match text with
    | Some(TextSource.Literal words) -> words
    | _ -> ""

let private labels (drawing: DrawingSpec) : (float * float * string * DrawStyle) list =
    drawing.Shapes
    |> List.choose (fun shape ->
        match shape with
        | Shape.Label(x, y, text, style) -> Some(x, y, wordsOf (Some text), style)
        | _ -> None)

let private labelTexts (drawing: DrawingSpec) : string list =
    labels drawing |> List.map (fun (_, _, text, _) -> text)

/// Each datum's bar: its mark, its box and its style.
let private bars (drawing: DrawingSpec) : (string * (float * float * float * float) * DrawStyle) list =
    drawing.Shapes
    |> List.choose (fun shape ->
        match shape with
        | Shape.Rectangle(x, y, w, h, _, style) -> style.MarkId |> Option.map (fun mark -> mark, (x, y, w, h), style)
        | _ -> None)

let private lineOf (field: string) (drawing: DrawingSpec) : (DrawPoint list * DrawStyle) list =
    drawing.Shapes
    |> List.choose (fun shape ->
        match shape with
        | Shape.Polyline(points, style) when style.MarkId = Some field -> Some(points, style)
        | _ -> None)

let private opacityOf (style: DrawStyle) : float option =
    match style.Opacity with
    | Some(Binding.Static opacity) -> opacity
    | _ -> None

let private lower (spec: ChartSpec<obj>) (rows: Row list) = Charts.lower spec rows

let private json (spec: ChartSpec<obj>) (rows: Row list) = drawingJson "same" (lower spec rows)

[<Tests>]
let tests =
    let fixtureTests =
        match Fuaran.Tests.CorpusRoot.tryFind () with
        | None ->
            [ test "series fixtures absent — skipped (standalone checkout)" {
                  Expect.isTrue true "wire-format-fixtures/ not found"
              } ]
        | Some root ->
            let dir = Path.Combine(root, "chart-lowering", "series")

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

    testList
        "Chart lowering — series stated one by one (Phase 3126)"
        [ yield! fixtureTests

          test "a list of plain columns is the chart `yFields` draws, on every kind and channel" {
              let rows = rowsOf { find "facets" with Name = "same" }

              let changes: (string * (ChartSpec<obj> -> ChartSpec<obj>)) list =
                  [ "plain", id
                    "stacked", (fun c -> { c with Stacked = true })
                    "shares",
                    (fun c ->
                        { c with
                            Stacked = true
                            Normalized = c.Kind <> ChartKind.Line })
                    "labelled",
                    (fun c ->
                        { c with
                            DataLabels = Some ChartDataLabels.Ends
                            ValueFormat = Some(Format.Currency("GBP", None)) })
                    "titled",
                    (fun c ->
                        { c with
                            Title = lit "Sales"
                            Subtitle = lit "by quarter"
                            YTitle = lit "Units"
                            LegendPosition = Some ChartLegendPosition.Top })
                    "across",
                    (fun c ->
                        { c with
                            Orientation = Orientation.Horizontal })
                    "sorted",
                    (fun c ->
                        { c with
                            SortBy =
                                Some
                                    { Field = "target"
                                      Direction = SortDirection.Desc } })
                    "faceted", (fun c -> { c with FacetField = Some "region" })
                    "annotated",
                    (fun c ->
                        { c with
                            Annotations = Some [ ChartAnnotation.ReferenceLine(60.0, lit "Goal") ] })
                    "facts", (fun c -> { c with FactField = Some "id" }) ]

              for kind in [ ChartKind.Bar; ChartKind.Line; ChartKind.Area ] do
                  for fields in [ [ "sales" ]; [ "sales"; "target" ]; [] ] do
                      for name, change in changes do
                          let shorthand: ChartSpec<obj> =
                              { Defaults.chart with
                                  Kind = kind
                                  XField = "quarter"
                                  YFields = (if List.isEmpty fields then [ "absent" ] else fields) }

                          let stated =
                              { shorthand with
                                  YFields = []
                                  Series = Some(shorthand.YFields |> List.map s) }

                          Expect.equal
                              (json (change stated) rows)
                              (json (change shorthand) rows)
                              (sprintf "%A of %A, %s" kind shorthand.YFields name)
          }

          test "areas are painted first, then bars, then lines, whatever order they are stated in" {
              let drawing = lowered (find "three-kinds")

              let marks =
                  drawing.Shapes
                  |> List.choose (fun shape -> (styleOf shape).MarkId)
                  |> List.map (fun mark -> mark.Split('|').[0])
                  |> List.distinct

              Expect.equal marks [ "capacity"; "orders"; "target" ] "the area, the bars, the line"
              Expect.stringStarts (wordsOf drawing.Description) "Combined area, bar and line chart." "the summary"
          }

          test "zero is at one height on both axes, and every right tick is level with a left one" {
              for name in
                  [ "bar-line-right-axis"
                    "right-axis-negative"
                    "interval-by-series"
                    "temporal-two-lines" ] do
                  let drawing = lowered (find name)

                  let ticksAt (anchor: TextAnchor) =
                      labels drawing
                      |> List.filter (fun (_, _, _, style) ->
                          style.TextAnchor = Some anchor && Option.isNone style.Rotation)

                  let left = ticksAt TextAnchor.End
                  let right = ticksAt TextAnchor.Start

                  let zero (text: string) =
                      text
                      |> Seq.filter Char.IsDigit
                      |> fun digits -> not (Seq.isEmpty digits) && digits |> Seq.forall ((=) '0')

                  let zeros side =
                      side |> List.filter (fun (_, _, text, _) -> zero text)

                  let heights side =
                      side |> List.map (fun (_, y, _, _) -> y)

                  Expect.isNonEmpty (zeros right) (sprintf "%s: the right axis states its zero" name)

                  Expect.equal
                      (heights (zeros right))
                      (heights (zeros left))
                      (sprintf "%s: at the left axis' height" name)

                  let column, _, _, _ = List.head (zeros right)
                  let ticks = right |> List.filter (fun (x, _, _, _) -> x = column)
                  Expect.isGreaterThan ticks.Length 2 (sprintf "%s: the right ticks" name)

                  Expect.isEmpty
                      (set (heights ticks) - set (heights left))
                      (sprintf "%s: each is level with a left one" name)
          }

          test "the right axis has no gridline of its own" {
              let drawing = lowered (find "right-axis-negative")

              let across =
                  drawing.Shapes
                  |> List.filter (fun shape ->
                      match shape with
                      | Shape.Line(x1, y1, x2, y2, style) -> y1 = y2 && x2 - x1 > 100.0 && style.MarkId.IsNone
                      | _ -> false)
                  |> List.length

              let leftTicks =
                  labels drawing
                  |> List.filter (fun (_, _, _, style) ->
                      style.TextAnchor = Some TextAnchor.End && Option.isNone style.Rotation)
                  |> List.length

              Expect.equal across (leftTicks + 2) "one line a left tick, the zero line and the axis"
          }

          test "a series on the right is read against its own axis" {
              // The margin's points are placed by the right axis alone: ten times
              // the revenue moves the bars and leaves the line where it was.
              let case = find "bar-line-right-axis"

              let more =
                  rowsOf case
                  |> List.map (fun row -> row |> Map.add "revenue" (box ((row.["revenue"] :?> float) * 10.0)))

              let points rows =
                  lineOf "margin" (lower case.Spec rows)
                  |> List.collect (fst >> List.map (fun p -> p.Y))

              Expect.equal (points more) (points (rowsOf case)) "the line's heights"
          }

          test "a right-axis series is told in words: the legend, the tip, the table and the summary" {
              let case = find "bar-line-right-axis"
              let drawing = lowered case
              Expect.contains (labelTexts drawing) "Margin (right axis)" "the legend"

              Expect.equal
                  (lineOf "margin" drawing |> List.map (fun (_, style) -> wordsOf style.Tip))
                  [ "Margin (right axis)" ]
                  "the tip"

              Expect.stringContains (wordsOf drawing.Description) "Margin (right axis)" "the summary"

              Expect.stringContains
                  (wordsOf drawing.Description)
                  "Peak Revenue at Jun, £6 Millions. Peak Margin (right axis) at Jun, 25%."
                  "a peak an axis, each in its own words"

              let table = Charts.tableModel case.Spec (rowsOf case) |> Option.get
              Expect.equal table.Columns [ "month"; "Revenue"; "Margin (right axis)" ] "the table"
              Expect.equal table.Fields [ "month"; "revenue"; "margin" ] "and the columns it read"
              Expect.equal table.Rows.Head [ "Jan"; "£4,200,000"; "21.2%" ] "each in its own format"
          }

          test "a role is told in words and in paint, with no stroke on a translucent bar" {
              let drawing = lowered (find "roles-on-every-mark")

              Expect.containsAll
                  (labelTexts drawing)
                  [ "This year"
                    "Last year (comparison)"
                    "outlook (forecast)"
                    "peer (comparison)" ]
                  "the legend"

              for _, _, style in bars drawing do
                  Expect.equal (opacityOf style) (Some Charts.ChartStyle.defaults.ComparisonOpacity) "a faint bar"
                  Expect.isNone style.Stroke "a canvas cannot paint a fill and a stroke under one opacity"

              let dashOf field =
                  lineOf field drawing |> List.map (fun (_, style) -> style.StrokeDash)

              Expect.equal (dashOf "outlook") [ Some Charts.ChartStyle.defaults.ForecastDash ] "a forecast's edge"
              Expect.equal (dashOf "last_year") [ None ] "a comparison is whole"
              Expect.equal (dashOf "this_year") [ None ] "and so is an actual"
          }

          test "each stack group is a slot, and each labels its own total" {
              let drawing = lowered (find "two-stack-groups")

              let q1 =
                  bars drawing
                  |> List.filter (fun (mark, _, _) -> mark.EndsWith "|Q1")
                  |> List.map (fun (mark, (x, _, _, _), _) -> mark, x)

              Expect.equal (q1 |> List.map snd |> List.distinct |> List.length) 2 "two bars stand side by side"

              Expect.containsAll (labelTexts drawing) [ "50"; "52"; "57"; "60"; "63"; "36" ] "a total each"
          }

          test "a label gives way to a line" {
              // Q3's bars are both 40 and the target runs through what is written
              // over them; Q4's end label stands on a bar.
              let texts = labelTexts (lowered (find "stack-beside-bar"))

              let written =
                  texts
                  |> List.filter (fun text -> List.contains text [ "50"; "10"; "70"; "5"; "48"; "24" ])

              Expect.equal written [ "50"; "70"; "48"; "10"; "5"; "24" ] "the caps clear of the line"

              // Two lines on two axes end a label's height apart: the one the other
              // runs through is left out.
              let ends = labelTexts (lowered (find "temporal-two-lines"))
              Expect.contains ends "1.8%" "the upper line's end"
              Expect.isFalse (List.contains "£1.6" ends) "the lower one's would be struck through"
          }

          test "a long name is cut before its axis is" {
              Expect.contains
                  (labelTexts (lowered (find "labels-translated")))
                  "West & \"beyon… (right axis)"
                  "the legend"
          }

          test "a narrow chart with two axes keeps its plot and its words" {
              for name, words in
                  [ "bar-line-right-axis", [ "Revenue"; "Margin (right axis)" ]
                    "interval-by-series", [ "effect"; "control"; "rate (right axis)" ]
                    "roles-on-every-mark",
                    [ "This year"
                      "Last year (comparison)"
                      "outlook (forecast)"
                      "peer (comparison)" ] ] do
                  let case = find name

                  match
                      Charts.tryLowerWithDiagnostics
                          limits
                          Charts.ChartStyle.compact
                          { case.Spec with LegendPosition = None }
                          (rowsOf case)
                  with
                  | Error refusal -> failtestf "%s: %A" name refusal
                  | Ok(drawing, diagnostics) ->
                      Expect.containsAll (labelTexts drawing) words (sprintf "%s: the legend, whole" name)
                      Expect.equal diagnostics.LegendPlacement ChartLegendPosition.Top (sprintf "%s: at the top" name)
                      Expect.isGreaterThan diagnostics.PlotAreaFraction 0.3 (sprintf "%s: the plot's share" name)
          }

          test "shares of a total: the last is the whole, the tip says the share, the table keeps the value" {
              let case = find "bar-normalized"
              let drawing = lowered case

              let tips =
                  drawing.Shapes
                  |> List.choose (fun shape -> (styleOf shape).Tip)
                  |> List.map (Some >> wordsOf)

              Expect.containsAll tips [ "north · Q1 · 50.0%"; "south · Q1 · 33.3%"; "west · Q1 · 16.7%" ] "the shares"

              Expect.isFalse (tips |> List.exists (fun tip -> tip.Contains "Q5")) "a total of zero draws nothing"

              let tops =
                  bars drawing
                  |> List.groupBy (fun (mark, _, _) -> mark.Split('|').[1])
                  |> List.map (fun (_, segments) -> segments |> List.map (fun (_, (_, y, _, _), _) -> y) |> List.min)
                  |> List.distinct

              Expect.equal tops.Length 1 "every bar reaches the same height"
              Expect.containsAll (labelTexts drawing) [ "0%"; "100%"; "Share of total"; "Half" ] "the axis"
              Expect.isFalse (List.contains "No such share" (labelTexts drawing)) "50 is no share"

              let table = Charts.tableModel case.Spec (rowsOf case) |> Option.get
              Expect.equal table.Rows.Head [ "Q1"; "30"; "20"; "10" ] "the values themselves"
          }

          test "a share's end label is the share, in the middle of its band" {
              let drawing = lowered (find "area-normalized")

              let last =
                  labels drawing
                  |> List.filter (fun (_, _, _, style) -> style.FontSize = Some 12.0)

              Expect.equal
                  (last |> List.map (fun (_, _, text, _) -> text))
                  [ "17%"; "50%"; "33%" ]
                  "Q4: 12, 36 and 24 of 72"
          }

          test "a category with a withheld slice draws placeholders and no share" {
              let drawing = lowered (find "bar-normalized-withheld")

              let q2 = bars drawing |> List.filter (fun (mark, _, _) -> mark.EndsWith "|Q2")
              Expect.equal q2.Length 3 "one placeholder a series"

              for _, _, style in q2 do
                  Expect.stringEnds (wordsOf style.Tip) "· withheld" "and no number"
          }

          test "a chart of shares holding a negative value is refused, in the drawing and by the caps" {
              let case = find "bar-normalized-negative-refused"

              match Charts.tryLower case.Spec (rowsOf case) with
              | Error(Charts.NegativeShares 2) -> ()
              | other -> failtestf "expected NegativeShares 2, got %A" other

              let drawing = lowered case
              Expect.isEmpty drawing.Shapes "no picture"
              Expect.stringContains (wordsOf drawing.Description) "2 negative values" "and why"
              Expect.isNone (Charts.tableModel case.Spec (rowsOf case)) "nor a table"

              let rows = rowsOf case |> List.map (Map.add "off" (box true))

              Expect.isOk
                  (Charts.tryLower
                      { case.Spec with
                          WithheldField = Some "off" }
                      rows)
                  "a withheld value is not read"
          }

          test "an interval is drawn where its series states it, against that series' axis" {
              let drawing = lowered (find "interval-by-series")

              let tips =
                  drawing.Shapes
                  |> List.choose (fun shape -> (styleOf shape).Tip)
                  |> List.map (Some >> wordsOf)

              Expect.contains tips "effect · A · 9 – 15" "an error bar on the bar"
              Expect.contains tips "rate (right axis) · interval" "a band on the line"
              Expect.isFalse (tips |> List.exists (fun tip -> tip.StartsWith "control · A · 8 –")) "none stated"

              Expect.stringContains
                  (wordsOf drawing.Description)
                  "Interval effect_low to effect_high on effect"
                  "the summary names whose it is"
          }

          test "a fact id is on every mark that is one datum, and on no other" {
              let facts name =
                  (lowered (find name)).Shapes
                  |> List.choose (fun shape ->
                      let style = styleOf shape
                      style.FactId |> Option.map (fun fact -> Option.get style.MarkId, fact))

              Expect.equal
                  (facts "fact-bar")
                  [ "north|Q1", "a1"
                    "north|Q2", "7"
                    "north|Q4", "a4"
                    "south|Q1", "s1"
                    "south|Q2", "s2"
                    "south|Q4", "s4" ]
                  "each series' own column first; an empty cell and a missing value name none"

              Expect.equal (facts "fact-scatter") [ "return|10", "p1"; "return|35", "p3" ] "no withheld point's"
              Expect.equal (facts "fact-pie" |> List.map snd) [ "c1"; "c2"; "c3" ] "a slice each"

              Expect.equal
                  (facts "fact-heatmap" |> List.map snd |> List.sort)
                  [ "h1"; "h2"; "h4" ]
                  "a present cell each"

              Expect.equal
                  (facts "facets" |> List.map snd)
                  [ "f1"; "f2"; "f3"; "f4"; "f5" ]
                  "a panel's bars, and no line's"
          }

          test "a hostile fact id is an attribute's text and nothing else" {
              let svg =
                  DrawingSvg.render BindingResolver.empty (Some >> wordsOf) (lowered (find "fact-hostile-text"))

              Expect.stringContains
                  svg
                  "data-fuaran-fact=\"&quot;&gt;&lt;script&gt;alert(1)&lt;/script&gt;\""
                  "every character that could end the attribute is escaped"

              Expect.isFalse (svg.Contains "<script") "no element is opened"
          }

          test "the placeholders of a bar and of a line on one category stand apart" {
              let withheld =
                  bars (lowered (find "sorted-withheld"))
                  |> List.filter (fun (mark, _, _) -> mark.EndsWith "|Old Town")
                  |> List.map (fun (mark, (_, y, _, h), _) -> mark, y, y + h)

              match withheld with
              | [ "score|Old Town", barTop, _; "average|Old Town", _, lineBottom ] ->
                  Expect.isLessThan lineBottom barTop "the line's is above the bar's"
              | other -> failtestf "expected two placeholders, got %A" other
          }

          test "a mark's click finds its row, however the series was stated" {
              for name in [ "bar-line-right-axis"; "sorted-withheld"; "facets"; "horizontal-stack" ] do
                  let case = find name
                  let rows = rowsOf case

                  for mark, _, _ in bars (lowered case) do
                      Expect.isSome (Charts.rowOfMarkId case.Spec rows mark) (sprintf "%s: %s" name mark)
          }

          test "the reader's file holds the columns under their own names and the values as they are" {
              let case = find "bar-line-right-axis"
              let rows = rowsOf case

              Expect.equal
                  (GridExport.chartRecords
                      case.Spec
                      (Charts.tableModel case.Spec rows)
                      (Charts.sortedRows case.Spec rows)
                   |> Option.map (fun (header, records) -> header, records.Head))
                  (Some([ "month"; "revenue"; "margin" ], [ "Jan"; "4200000"; "0.212" ]))
                  "a label heads a table and a column heads a file"
          } ]
