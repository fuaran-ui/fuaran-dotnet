namespace Fuaran.UI

open Fuaran.UI.Types

/// Which columns a chart names, and for what (Phase 3126). A chart states its
/// series in `yFields` or in `series`, and several members name a column of their
/// own; the validator, the read-set, the page projections, the download and the
/// lowering all ask the same two questions here, so none of them can read a column
/// another has forgotten.
[<RequireQualifiedAccess>]
module ChartColumns =

    /// A column a chart names beside its x field and its series.
    type Channel =
        {
            Column: string
            /// The member that names it, as a path inside the chart.
            At: string
            /// Whether the lowering reads its cells as numbers.
            Numeric: bool
        }

    /// The chart's series columns in the order it states them: `series` when it is
    /// there, else `yFields`.
    let series (spec: ChartSpec<'Msg>) : string list =
        match spec.Series with
        | Some stated -> stated |> List.map _.Field
        | None -> spec.YFields

    /// Whether the chart reads its series off the rows (WIRE_FORMAT §3.6.29): it
    /// states them nowhere.
    let isDerived (spec: ChartSpec<'Msg>) : bool =
        spec.Series.IsNone && List.isEmpty spec.YFields

    /// The mark a stated series is drawn with: its own, else the chart's.
    let seriesKind (chart: ChartKind) (series: ChartSeriesSpec) : ChartSeriesKind =
        match series.Kind, chart with
        | Some kind, _ -> kind
        | None, ChartKind.Bar -> ChartSeriesKind.Bar
        | None, ChartKind.Area -> ChartSeriesKind.Area
        | None, _ -> ChartSeriesKind.Line

    /// Whether a stated series is read against the right axis.
    let isSecondary (series: ChartSeriesSpec) : bool =
        series.Axis = Some ChartSeriesAxis.Secondary

    /// Whether a stated series is stacked: a bar or an area that names a group, or
    /// that belongs to a chart whose series share one stack.
    let isStacked (spec: ChartSpec<'Msg>) (series: ChartSeriesSpec) : bool =
        seriesKind spec.Kind series <> ChartSeriesKind.Line
        && (spec.Stacked || series.StackGroup.IsSome)

    /// Every column named by a member other than `xField`, `yFields` and
    /// `withheldField`.
    let channels (spec: ChartSpec<'Msg>) : Channel list =
        let column numeric at name =
            { Column = name
              At = at
              Numeric = numeric }

        let optional numeric at name =
            name |> Option.map (column numeric at) |> Option.toList

        let interval at (iv: ChartInterval option) =
            match iv with
            | Some iv ->
                [ column true (at + "interval.low") iv.Low
                  column true (at + "interval.high") iv.High ]
            | None -> []

        interval "" spec.Interval
        @ optional true "sizeField" spec.SizeField
        @ optional true "sortBy.field" (spec.SortBy |> Option.map _.Field)
        @ optional true "pathField" spec.PathField
        @ optional false "facetField" spec.FacetField
        @ optional false "factField" spec.FactField
        @ (spec.Series
           |> Option.defaultValue []
           |> List.mapi (fun i s ->
               let at = sprintf "series[%d]." i
               interval at s.Interval @ optional false (at + "factField") s.FactField)
           |> List.concat)
