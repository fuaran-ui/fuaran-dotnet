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
        | None, (ChartKind.Bar | ChartKind.Histogram) -> ChartSeriesKind.Bar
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

    /// The members a chart's window and selection are held under, in the one object at
    /// the declared key (Phase 3255, D93): the pair a `Range` control keeps where the x
    /// axis holds numbers, and the one a `DateTimeRange` control keeps elsewhere.
    module WindowMember =
        let ends (onNumbers: bool) : string * string =
            if onNumbers then "min", "max" else "from", "to"

        /// The cells inside the window on a category axis, for an `in` filter.
        [<Literal>]
        let Values = "values"

        /// The value axis's half of a selection on a scatter.
        [<Literal>]
        let YMin = "yMin"

        [<Literal>]
        let YMax = "yMax"

    /// Whether a chart's x axis holds numbers, which its kind alone decides.
    let hasNumberAxis (spec: ChartSpec<'Msg>) : bool =
        match spec.Kind with
        | ChartKind.Scatter
        | ChartKind.Histogram -> true
        | _ -> false

    /// Why a chart has no x axis for a window or a brush to lie along (Phase 3128,
    /// D92), or `None` where it has one.
    let noWindow (spec: ChartSpec<'Msg>) : string option =
        match spec.Kind with
        | ChartKind.Pie -> Some "a pie has no x axis"
        | ChartKind.Donut -> Some "a donut has no x axis"
        | ChartKind.Heatmap -> Some "a heatmap is a grid of cells"
        | _ when spec.FacetField.IsSome -> Some "a faceted chart has an x axis in every panel"
        | ChartKind.Bar when spec.Orientation = Orientation.Horizontal ->
            Some "a horizontal chart's categories run down it"
        | _ -> None

    /// What a value axis must start at zero for (Phase 3127, D91): the first series
    /// read against it that is a bar or an area, whose length or height IS its value,
    /// or the shares of a normalized chart. `None` where every mark on the axis is a
    /// line or a scatter point, so the axis may take any scale. The pair is the
    /// series' column, empty for one the chart does not name, and what it is.
    let zeroBased (spec: ChartSpec<'Msg>) (secondary: bool) : (string * string) option =
        match spec.Kind with
        | ChartKind.Scatter -> None
        | ChartKind.Bar
        | ChartKind.Line
        | ChartKind.Area ->
            if spec.Normalized && not secondary then
                Some("", "a share of a total")
            else
                let marks =
                    match spec.Series with
                    | Some stated ->
                        stated
                        |> List.filter (fun s -> isSecondary s = secondary)
                        |> List.map (fun s -> s.Field, seriesKind spec.Kind s)
                    | None when secondary -> []
                    | None ->
                        let kind =
                            match spec.Kind with
                            | ChartKind.Bar -> ChartSeriesKind.Bar
                            | ChartKind.Area -> ChartSeriesKind.Area
                            | _ -> ChartSeriesKind.Line

                        (if List.isEmpty spec.YFields then [ "" ] else spec.YFields)
                        |> List.map (fun field -> field, kind)

                marks
                |> List.tryPick (fun (field, kind) ->
                    match kind with
                    | ChartSeriesKind.Bar -> Some(field, "a bar")
                    | ChartSeriesKind.Area -> Some(field, "an area")
                    | ChartSeriesKind.Line -> None)
        | ChartKind.Pie
        | ChartKind.Donut -> Some("", "a slice")
        | ChartKind.Heatmap -> Some("", "a cell")
        | ChartKind.Histogram -> Some("", "a bar")

    /// Whether a mark of the chart is a line or an area, which is what a curve, a
    /// marker and a name beside a line's end are drawn on.
    let drawsLines (spec: ChartSpec<'Msg>) : bool =
        match spec.Kind with
        | ChartKind.Bar
        | ChartKind.Line
        | ChartKind.Area ->
            match spec.Series with
            | Some stated -> stated |> List.exists (fun s -> seriesKind spec.Kind s <> ChartSeriesKind.Bar)
            | None -> spec.Kind <> ChartKind.Bar
        | _ -> false

    /// Whether EVERY mark of the chart is one, so that each series has a last point
    /// for its name to stand beside.
    let onlyLines (spec: ChartSpec<'Msg>) : bool =
        drawsLines spec
        && (match spec.Series with
            | Some stated -> stated |> List.forall (fun s -> seriesKind spec.Kind s <> ChartSeriesKind.Bar)
            | None -> true)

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
        @ optional true "binEndField" spec.BinEndField
        @ (spec.Series
           |> Option.defaultValue []
           |> List.mapi (fun i s ->
               let at = sprintf "series[%d]." i
               interval at s.Interval @ optional false (at + "factField") s.FactField)
           |> List.concat)

/// What a histogram's bins must be (Phase 3127, D91). A bin holds its start and not
/// its end; the bins come in ascending order, do not overlap, and are all one width,
/// so a bar's height alone says how many a bin holds. The validator asks this of rows
/// it can see and the lowering of the rows it is given, so a set of bins is refused
/// in the same words before emission and at the drawing.
[<RequireQualifiedAccess>]
module ChartBins =

    /// What is wrong with a bin.
    [<RequireQualifiedAccess>]
    type Problem =
        /// A bound is missing or is not a finite number.
        | Unbounded
        /// It ends at or before its start.
        | Empty
        /// It starts before the bin ahead of it starts.
        | OutOfOrder
        /// It starts before the bin ahead of it ends.
        | Overlapping
        /// Its width is not the first bin's.
        | Unequal

    /// What the bin does, to follow "bin 3".
    let words (problem: Problem) : string =
        match problem with
        | Problem.Unbounded -> "has a bound that is not a number"
        | Problem.Empty -> "ends at or before its start"
        | Problem.OutOfOrder -> "starts before the bin ahead of it"
        | Problem.Overlapping -> "overlaps the bin ahead of it"
        | Problem.Unequal -> "is not as wide as the first bin"

    let private finite (v: float option) : float option =
        v
        |> Option.filter (fun v -> not (System.Double.IsNaN v || System.Double.IsInfinity v))

    /// The first bin that is wrong, by its place in the rows, and what is wrong with
    /// it. Two bounds that differ by a millionth of a bin are the same bound: adding a
    /// width up leaves `0.30000000000000004` beside `0.3`.
    let firstProblem (bins: (float option * float option) list) : (int * Problem) option =
        let read = bins |> List.map (fun (a, b) -> finite a, finite b)

        let firstWidth =
            read
            |> List.tryPick (fun bin ->
                match bin with
                | Some a, Some b when b > a -> Some(b - a)
                | _ -> None)

        let slack = 0.000001 * Option.defaultValue 0.0 firstWidth

        read
        |> List.mapi (fun i bin ->
            let before = if i = 0 then None else Some read[i - 1]

            match bin with
            | Some a, Some b ->
                if b <= a then
                    Some(i, Problem.Empty)
                else
                    match before, firstWidth with
                    | Some(Some pa, _), _ when a < pa -> Some(i, Problem.OutOfOrder)
                    | Some(_, Some pb), _ when a < pb - slack -> Some(i, Problem.Overlapping)
                    | _, Some width when b - a > width + slack || b - a < width - slack -> Some(i, Problem.Unequal)
                    | _ -> None
            | _ -> Some(i, Problem.Unbounded))
        |> List.tryPick id
