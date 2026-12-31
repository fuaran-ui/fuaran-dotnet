module Fuaran.UI.Renderer.AgChartPlan

// ============================================================================
//  What the AG Charts adapter draws, and what it declines to (Phase 3125, D89).
//
//  AgChartAdapter.fs imports npm packages and answers with a React element, so
//  the .NET suite can only read its text. Every DECISION it makes is here
//  instead, as data: a `ChartSpec` over its rows projects to an
//  `AgChartOptionsModel`, or to the reasons AG Charts cannot draw it. The
//  adapter turns a model into a JavaScript object and mounts it; it decides
//  nothing.
//
//  THE RULE. A chart is drawn by AG only when the model says everything the
//  spec does. A channel AG has no counterpart for, or one whose counterpart
//  means something else, is a `FallbackReason`, and the adapter answers `None`,
//  so the first-party lowering draws the chart in full. Nothing is dropped
//  quietly. Each `ChartSpec` field is accounted for:
//
//    kind          the series type; Heatmap needs Enterprise
//    source        the rows, in `data`, each cell as the lowering reads it
//    stacked       `stacked`, on the kinds that stack (Bar, Area)
//    xField        xKey, or a Pie's legendItemKey
//    yFields       one series each; none declared reads them off the rows
//    title         `title`, resolved
//    subtitle      `subtitle`, resolved
//    xTitle/yTitle `axes.<x|y>.title`
//    legendPosition`legend`; bottom when absent, as this adapter always drew it
//    orientation   `direction`, on the lowering's own predicate
//    sortBy        the rows in the declared order
//    exportable    not the adapter's: the control sits around the drawing
//    onPointClick  not the model's: the adapter's one listener
//    y2Title/y2Format/y2Scale  read with `series` alone, which AG is not asked for
//    innerRadius/centreLabel/binEndField  a Donut's or a Histogram's, which AG is
//                  not asked for
//    the rest      a `FallbackReason`
// ============================================================================

open Fuaran.UI
open Fuaran.UI.Types

/// Which AG Charts package the host has loaded and registered. The host says so
/// (`AgAdapterOptions.ChartCapability`); it is never inferred from what is on
/// the page, because an unlicensed or half-registered Enterprise build draws an
/// empty chart where the first-party lowering would have drawn a full one.
[<RequireQualifiedAccess>]
type ChartBackendCapability =
    /// `ag-charts-community`: line, bar, area, pie and scatter.
    | Community
    /// `ag-charts-enterprise`, which adds the heatmap and error bars.
    | Enterprise

/// Why a chart is not AG Charts' to draw. The first-party lowering draws it.
[<RequireQualifiedAccess>]
type FallbackReason =
    /// The kind is an Enterprise series and the host has Community.
    | EnterpriseSeries of kind: ChartKind
    /// An interval is an error bar, which is Enterprise's.
    | EnterpriseErrorBars
    /// An interval on a Line or an Area is a shaded band; AG has error bars only.
    | IntervalBand
    /// A withheld row draws a placeholder that says so; AG would leave a gap.
    | WithheldField
    /// Points joined in the order of a third column.
    | PathField
    /// One panel for each value of a column.
    | FacetField
    /// Points sized by AREA from zero; AG's bubble size is a diameter between two
    /// bounds.
    | SizeField
    /// A calendar axis over the row's own date or timestamp cells, which AG reads only as
    /// `Date` values the row does not hold.
    | TemporalAxis
    /// A reference line, range or event: AG's cross-lines do not widen the value
    /// axis to reach one, so one past the data would not be seen.
    | Annotations
    /// A declared number format, applied to the axis, the labels and the tooltip.
    | ValueFormat
    /// Labels on the ends only, each drawn where it fits; AG labels every point.
    | DataLabels
    /// A heatmap's declared bounds or midpoint; AG spreads its colours over the
    /// data's own extent.
    | DeclaredColourScale
    /// Two rows with one category: the lowering gives each its own place on the
    /// axis, and AG draws them at the same one.
    | RepeatedCategory
    /// A heatmap without a row field and a value field.
    | IncompleteHeatmap
    /// Series stated one by one (Phase 3126): a mark, an axis, a stack and a role
    /// each, the axis and the role told in words AG has no place for.
    | StatedSeries
    /// Shares of a total (Phase 3126): AG measures them too, but draws an axis
    /// that states its own numbers and shares a category whose total is unknown.
    | NormalizedStack
    /// A fact id on each mark (Phase 3126): AG paints a canvas, which holds none.
    | FactField
    /// An axis that does not run from zero by equal steps (Phase 3127): AG has the
    /// scales, but not the refusal of a value one cannot place.
    | ValueScale
    /// A curve through the points (Phase 3127), which every host lays the same way.
    | CurveMethod
    /// A marker on every point (Phase 3127), each its own value's mark.
    | Markers
    /// Each series named at the end of its line (Phase 3127), clear of the others.
    | EndsWithSeries
    /// A ring of slices (Phase 3127), its total withheld where a slice is.
    | Donut
    /// Rows that are already bins (Phase 3127); AG's histogram bins raw rows itself.
    | Histogram
    /// A box of quartiles, a span, a tile or a flow (Phase 3130, D95): AG's own are its
    /// enterprise edition's and lay themselves out in their own way, where these are laid
    /// out alike on every host and refuse what they cannot draw truly.
    | BoxPlot
    | RangeBar
    | Treemap
    | Sankey
    /// Regions of a map (Phase 3131, D96), which AG draws by its enterprise edition's own
    /// projection and topology.
    | Choropleth
    /// Statistical and comparison kinds (Phase 2656, D106): laid out byte-identically by the
    /// first-party lowering across hosts with exact domain invariants AG Charts does not carry.
    | Fan
    | NestedFunnel
    | Dumbbell
    | Waterfall
    | Slope
    | CorrespondenceMap
    /// A window over the x axis held in State and shared (Phase 3128): AG zooms its own
    /// chart alone, in its own terms.
    | ViewportState
    /// A selection along the x axis written to State (Phase 3128).
    | BrushState
    /// A navigator over that window (Phase 3128), read out in words.
    | Navigator
    /// The chart has values a reader drags (Phase 3129, D94). AG draws none.
    | Handles
    /// More numeric columns than a chart draws series, where none was declared:
    /// the lowering says so in the chart's place.
    | TooManySeries of found: int

/// A stable code for each reason, for a log or a host's own message.
[<RequireQualifiedAccess>]
module FallbackReason =
    let code (reason: FallbackReason) : string =
        match reason with
        | FallbackReason.EnterpriseSeries _ -> "enterprise-series"
        | FallbackReason.EnterpriseErrorBars -> "enterprise-error-bars"
        | FallbackReason.IntervalBand -> "interval-band"
        | FallbackReason.WithheldField -> "withheld-field"
        | FallbackReason.PathField -> "path-field"
        | FallbackReason.FacetField -> "facet-field"
        | FallbackReason.SizeField -> "size-field"
        | FallbackReason.TemporalAxis -> "temporal-axis"
        | FallbackReason.Annotations -> "annotations"
        | FallbackReason.ValueFormat -> "value-format"
        | FallbackReason.DataLabels -> "data-labels"
        | FallbackReason.DeclaredColourScale -> "declared-colour-scale"
        | FallbackReason.RepeatedCategory -> "repeated-category"
        | FallbackReason.IncompleteHeatmap -> "incomplete-heatmap"
        | FallbackReason.StatedSeries -> "stated-series"
        | FallbackReason.NormalizedStack -> "normalized-stack"
        | FallbackReason.FactField -> "fact-field"
        | FallbackReason.ValueScale -> "value-scale"
        | FallbackReason.CurveMethod -> "curve-method"
        | FallbackReason.Markers -> "markers"
        | FallbackReason.EndsWithSeries -> "ends-with-series"
        | FallbackReason.Donut -> "donut"
        | FallbackReason.Histogram -> "histogram"
        | FallbackReason.BoxPlot -> "box-plot"
        | FallbackReason.RangeBar -> "range-bar"
        | FallbackReason.Treemap -> "treemap"
        | FallbackReason.Sankey -> "sankey"
        | FallbackReason.Choropleth -> "choropleth"
        | FallbackReason.Fan -> "fan"
        | FallbackReason.NestedFunnel -> "nested-funnel"
        | FallbackReason.Dumbbell -> "dumbbell"
        | FallbackReason.Waterfall -> "waterfall"
        | FallbackReason.Slope -> "slope"
        | FallbackReason.CorrespondenceMap -> "correspondence-map"
        | FallbackReason.ViewportState -> "viewport-state"
        | FallbackReason.BrushState -> "brush-state"
        | FallbackReason.Navigator -> "navigator"
        | FallbackReason.Handles -> "handles"
        | FallbackReason.TooManySeries _ -> "too-many-series"

/// The columns an error bar's two ends are read from.
type AgErrorBar =
    { YLowerKey: string; YUpperKey: string }

/// One AG Charts series.
[<RequireQualifiedAccess>]
type AgSeries =
    /// `line`, `bar`, `area` or `scatter`.
    | Cartesian of
        seriesType: string *
        xKey: string *
        yKey: string *
        stacked: bool *
        horizontal: bool *
        errorBar: AgErrorBar option
    | Pie of angleKey: string * legendItemKey: string
    | Heatmap of xKey: string * yKey: string * colorKey: string * colorRange: string list

/// An axis that is given a name. One that is not is AG's own choice.
type AgAxis =
    {
        /// AG's axis key: `x` along the bottom, `y` up the side.
        Key: string
        /// `category` or `number`.
        AxisType: string
        Title: string
    }

/// One cell of a datum. A missing value is not a cell at all, which AG draws as
/// a gap.
[<RequireQualifiedAccess>]
type AgCell =
    | Number of float
    | Text of string

/// One datum: the row it stands for, which a click hands back, and the cells AG
/// reads, by the names its series ask for.
type AgDatum =
    { Row: Row
      Cells: (string * AgCell) list }

/// Everything AG Charts is told about a chart but its listeners.
type AgChartOptionsModel =
    {
        Title: string option
        Subtitle: string option
        /// Where the legend sits, or `None` for no legend.
        Legend: string option
        Axes: AgAxis list
        Series: AgSeries list
        /// One datum a row, in drawing order.
        Data: AgDatum list
    }

/// The chart as AG Charts would be asked for it, or every reason it would not
/// be. `stated` is the column order the rows' source states, `textOf` resolves a
/// text as the rest of the tree does.
let project<'Msg>
    (capability: ChartBackendCapability)
    (textOf: TextSource -> string)
    (stated: string list)
    (spec: ChartSpec<'Msg>)
    (rows: Row list)
    : Result<AgChartOptionsModel, FallbackReason list> =
    let enterprise = capability = ChartBackendCapability.Enterprise

    // Phase 2568 — an empty `YFields` reads its series off the rows: the set and
    // the order the first-party lowering derives (Phase 2976).
    let derived = ChartColumns.isDerived spec

    let yFields =
        if derived then
            Charts.derivedSeriesFieldsIn stated spec.XField rows
        else
            ChartColumns.series spec

    let reasons =
        [ match spec.Kind with
          | ChartKind.Heatmap when not enterprise -> FallbackReason.EnterpriseSeries spec.Kind
          | ChartKind.Heatmap when List.length yFields < 2 -> FallbackReason.IncompleteHeatmap
          | ChartKind.Donut -> FallbackReason.Donut
          | ChartKind.Histogram -> FallbackReason.Histogram
          | ChartKind.BoxPlot -> FallbackReason.BoxPlot
          | ChartKind.RangeBar -> FallbackReason.RangeBar
          | ChartKind.Treemap -> FallbackReason.Treemap
          | ChartKind.Sankey -> FallbackReason.Sankey
          | ChartKind.Choropleth -> FallbackReason.Choropleth
          | ChartKind.Fan -> FallbackReason.Fan
          | ChartKind.NestedFunnel -> FallbackReason.NestedFunnel
          | ChartKind.Dumbbell -> FallbackReason.Dumbbell
          | ChartKind.Waterfall -> FallbackReason.Waterfall
          | ChartKind.Slope -> FallbackReason.Slope
          | ChartKind.CorrespondenceMap -> FallbackReason.CorrespondenceMap
          | _ -> ()
          if spec.WithheldField.IsSome then
              FallbackReason.WithheldField
          if spec.PathField.IsSome then
              FallbackReason.PathField
          if spec.FacetField.IsSome then
              FallbackReason.FacetField
          match spec.Interval, spec.Kind with
          | None, _ -> ()
          | Some _, (ChartKind.Bar | ChartKind.Scatter) ->
              if not enterprise then
                  FallbackReason.EnterpriseErrorBars
          | Some _, _ -> FallbackReason.IntervalBand
          if spec.SizeField.IsSome then
              FallbackReason.SizeField
          match spec.XScale with
          | Some ChartXScale.Temporal
          | Some ChartXScale.Instant -> FallbackReason.TemporalAxis
          | Some ChartXScale.Category
          | None -> ()
          match spec.YScale with
          | Some ChartYScale.FitData
          | Some ChartYScale.Log10
          | Some ChartYScale.Temporal
          | Some ChartYScale.Instant
          | Some(ChartYScale.SymLog _) -> FallbackReason.ValueScale
          | Some ChartYScale.IncludeZero
          | None -> ()
          if spec.Curve.IsSome then
              FallbackReason.CurveMethod
          if spec.Markers then
              FallbackReason.Markers
          if spec.LegendPosition = Some ChartLegendPosition.EndsWithSeries then
              FallbackReason.EndsWithSeries
          if spec.ViewportStateKey.IsSome then
              FallbackReason.ViewportState
          if spec.BrushStateKey.IsSome then
              FallbackReason.BrushState
          if spec.ShowNavigator then
              FallbackReason.Navigator
          if not (List.isEmpty spec.Handles) then
              FallbackReason.Handles
          match spec.Annotations with
          | None
          | Some [] -> ()
          | Some _ -> FallbackReason.Annotations
          if spec.ValueFormat.IsSome then
              FallbackReason.ValueFormat
          if spec.DataLabels = Some ChartDataLabels.Ends then
              FallbackReason.DataLabels
          if spec.Scale.IsSome then
              FallbackReason.DeclaredColourScale
          if spec.Series.IsSome then
              FallbackReason.StatedSeries
          if spec.Normalized then
              FallbackReason.NormalizedStack
          if spec.FactField.IsSome then
              FallbackReason.FactField
          match spec.Kind with
          | ChartKind.Bar
          | ChartKind.Line
          | ChartKind.Area ->
              let categories =
                  rows
                  |> List.map (fun row -> BindingResolver.projectRowFieldString row spec.XField)

              if (Set.ofList categories).Count < List.length categories then
                  FallbackReason.RepeatedCategory
          | _ -> ()
          if derived && List.length yFields > Charts.ChartLimits.defaults.MaxSeries then
              FallbackReason.TooManySeries(List.length yFields) ]

    match reasons with
    | _ :: _ -> Error reasons
    | [] ->
        let horizontal = Charts.horizontalApplies spec

        // The lowering draws an interval over a single series only (D39).
        let errorBar =
            match spec.Interval, yFields with
            | Some interval, [ _ ] ->
                Some
                    { YLowerKey = interval.Low
                      YUpperKey = interval.High }
            | _ -> None

        let cartesian seriesType stacks =
            [ for y in yFields ->
                  AgSeries.Cartesian(seriesType, spec.XField, y, spec.Stacked && stacks, horizontal, errorBar) ]

        let series =
            match spec.Kind, yFields with
            | ChartKind.Line, _ -> cartesian "line" false
            | ChartKind.Bar, _ -> cartesian "bar" true
            | ChartKind.Area, _ -> cartesian "area" true
            | ChartKind.Scatter, _ -> cartesian "scatter" false
            | ChartKind.Pie, angle :: _ -> [ AgSeries.Pie(angle, spec.XField) ]
            | ChartKind.Pie, [] -> []
            | ChartKind.Heatmap, row :: value :: _ ->
                [ AgSeries.Heatmap(spec.XField, row, value, List.ofSeq (Charts.currentChartStyle ()).SequentialRamp) ]
            // Each of these is one of the reasons above.
            | (ChartKind.Heatmap | ChartKind.Donut | ChartKind.Histogram | ChartKind.BoxPlot | ChartKind.RangeBar | ChartKind.Treemap | ChartKind.Sankey | ChartKind.Choropleth | ChartKind.Fan | ChartKind.NestedFunnel | ChartKind.Dumbbell | ChartKind.Waterfall | ChartKind.Slope | ChartKind.CorrespondenceMap),
              _ -> []

        // A horizontal bar's categories run up the side, so its x axis is AG's `y`.
        let axis key axisType (title: TextSource option) =
            title
            |> Option.map (fun t ->
                { Key = key
                  AxisType = axisType
                  Title = textOf t })
            |> Option.toList

        let axes =
            match spec.Kind with
            // A pie has no axes, and the lowering reads neither name on one.
            | ChartKind.Pie -> []
            | ChartKind.Scatter -> axis "x" "number" spec.XTitle @ axis "y" "number" spec.YTitle
            | ChartKind.Heatmap -> axis "x" "category" spec.XTitle @ axis "y" "category" spec.YTitle
            | _ when horizontal -> axis "y" "category" spec.XTitle @ axis "x" "number" spec.YTitle
            | _ -> axis "x" "category" spec.XTitle @ axis "y" "number" spec.YTitle

        let number (row: Row) (field: string) =
            Charts.presentValueOf row field
            |> Option.map (fun value -> field, AgCell.Number value)
            |> Option.toList

        let text (row: Row) (field: string) =
            field, AgCell.Text(BindingResolver.projectRowFieldString row field)

        let ends =
            match errorBar with
            | Some bar -> [ bar.YLowerKey; bar.YUpperKey ]
            | None -> []

        let cells (row: Row) : (string * AgCell) list =
            match spec.Kind, yFields with
            | ChartKind.Scatter, _ -> List.collect (number row) (spec.XField :: yFields @ ends)
            | ChartKind.Heatmap, rowField :: value :: _ -> text row spec.XField :: text row rowField :: number row value
            | ChartKind.Pie, angle :: _ -> text row spec.XField :: number row angle
            | _ -> text row spec.XField :: List.collect (number row) (yFields @ ends)

        Ok
            { Title = Option.map textOf spec.Title
              Subtitle = Option.map textOf spec.Subtitle
              Legend =
                (match spec.LegendPosition with
                 | None
                 | Some ChartLegendPosition.Bottom -> Some "bottom"
                 | Some ChartLegendPosition.Top -> Some "top"
                 | Some ChartLegendPosition.Right -> Some "right"
                 | Some ChartLegendPosition.EndsWithSeries
                 | Some ChartLegendPosition.None -> None)
              Axes = axes
              Series = series
              Data =
                Charts.sortedRows spec rows
                |> List.map (fun row -> { Row = row; Cells = cells row }) }
