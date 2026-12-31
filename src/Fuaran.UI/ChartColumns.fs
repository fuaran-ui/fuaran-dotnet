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

    /// Whether a kind draws series of bars, lines or areas over one x axis: what `series`,
    /// a right axis and shares belong to.
    let seriesOverCategories (kind: ChartKind) : bool =
        match kind with
        | ChartKind.Bar
        | ChartKind.Line
        | ChartKind.Area -> true
        | _ -> false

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
        | ChartKind.Histogram
        | ChartKind.CorrespondenceMap -> true
        | _ -> false

    /// Why a chart has no x axis for a window or a brush to lie along (Phase 3128,
    /// D92), or `None` where it has one.
    let noWindow (spec: ChartSpec<'Msg>) : string option =
        match spec.Kind with
        | ChartKind.Pie -> Some "a pie has no x axis"
        | ChartKind.Donut -> Some "a donut has no x axis"
        | ChartKind.Heatmap -> Some "a heatmap is a grid of cells"
        | ChartKind.BoxPlot -> Some "a box plot's groups are no stretch of an axis"
        | ChartKind.RangeBar -> Some "a range bar's rows are no stretch of an axis"
        | ChartKind.Treemap -> Some "a treemap has no x axis"
        | ChartKind.Sankey -> Some "a flow diagram has no x axis"
        | ChartKind.Choropleth -> Some "a map has no x axis"
        | ChartKind.Fan -> Some "a fan has no x axis"
        | ChartKind.NestedFunnel -> Some "a funnel has no x axis"
        | ChartKind.Dumbbell -> Some "a dumbbell's categories are no stretch of an axis"
        | ChartKind.Waterfall -> Some "a waterfall's steps are no stretch of an axis"
        | ChartKind.Slope -> Some "a slope chart's entities are no stretch of an axis"
        | ChartKind.CorrespondenceMap -> Some "a correspondence map is a shared two-dimensional plane"
        | _ when spec.FacetField.IsSome -> Some "a faceted chart has an x axis in every panel"
        | ChartKind.Bar when spec.Orientation = Orientation.Horizontal ->
            Some "a horizontal chart's categories run down it"
        | _ -> None

    /// Whether the chart's x axis is a continuous run of dates or of instants. A slice has
    /// no axis, a bin has its own, and a horizontal chart's categories are never one.
    let hasTimeAxis (spec: ChartSpec<'Msg>) : bool =
        match spec.Kind, spec.XScale with
        | (ChartKind.Pie | ChartKind.Donut | ChartKind.Histogram | ChartKind.Heatmap), _
        | (ChartKind.BoxPlot | ChartKind.RangeBar | ChartKind.Treemap | ChartKind.Sankey | ChartKind.Choropleth), _
        | (ChartKind.Fan | ChartKind.NestedFunnel | ChartKind.Dumbbell | ChartKind.Waterfall | ChartKind.Slope | ChartKind.CorrespondenceMap),
          _ -> false
        | ChartKind.Bar, _ when spec.Orientation = Orientation.Horizontal -> false
        | _, (Some ChartXScale.Temporal | Some ChartXScale.Instant) -> true
        | _ -> false

    /// Where a time axis puts a date, in its own units: a day on a `Temporal` axis, which
    /// discards the time of day, and a millisecond on an `Instant` one, which keeps it.
    let timePlace (spec: ChartSpec<'Msg>) (iso: string) : float option =
        if spec.XScale = Some ChartXScale.Instant then
            HostPrelude.IsoDate.tryInstant iso
        else
            HostPrelude.IsoDate.tryParts iso
            |> Option.map (fun (y, m, d) -> float (HostPrelude.IsoDate.daysFromCivil y m d))

    /// The two ends a chart's handle moves between, in its axis's own units (Phase 3129,
    /// D94); `nan` for a date the axis cannot place.
    let handleEnds (spec: ChartSpec<'Msg>) (handle: ChartHandle) : float * float =
        let at iso =
            timePlace spec iso |> Option.defaultValue nan

        match handle.Moves with
        | ChartHandleMove.ReferenceLine(max, min, _)
        | ChartHandleMove.ReferenceLineX(max, min, _)
        | ChartHandleMove.Point(max, min, _, _) -> min, max
        | ChartHandleMove.EventMarker(_, max, min) -> at min, at max

    /// Why the chart's `index`th handle cannot be dragged, in words that follow
    /// "handles[n]" (Phase 3129, D94), or `None` where it can. The validator refuses what
    /// this names (FUARAN217) and the lowering draws no handle for it, so the two agree.
    let handleProblem (spec: ChartSpec<'Msg>) (index: int) : string option =
        let handle = spec.Handles.[index]
        let key = handle.StateKey
        let least, most = handleEnds spec handle

        let isLog (secondary: bool) =
            (if secondary then spec.Y2Scale else spec.YScale) = Some ChartYScale.Log10

        let earlier (same: ChartHandle -> bool) : int option =
            spec.Handles |> List.truncate index |> List.tryFindIndex same

        let place =
            match spec.Kind with
            | ChartKind.Pie -> Some "has nothing to move on a pie"
            | ChartKind.Donut -> Some "has nothing to move on a donut"
            | ChartKind.Heatmap -> Some "has nothing to move on a heatmap"
            | ChartKind.BoxPlot -> Some "has nothing to move on a box plot"
            | ChartKind.RangeBar -> Some "has nothing to move on a range bar"
            | ChartKind.Treemap -> Some "has nothing to move on a treemap"
            | ChartKind.Sankey -> Some "has nothing to move on a flow diagram"
            | ChartKind.Choropleth -> Some "has nothing to move on a map"
            | ChartKind.Fan -> Some "has nothing to move on a fan"
            | ChartKind.NestedFunnel -> Some "has nothing to move on a funnel"
            | ChartKind.Dumbbell -> Some "has nothing to move on a dumbbell"
            | ChartKind.Waterfall -> Some "has nothing to move on a waterfall"
            | ChartKind.Slope -> Some "has nothing to move on a slope chart"
            | ChartKind.CorrespondenceMap -> Some "has nothing to move on a correspondence map"
            | _ when spec.FacetField.IsSome -> Some "cannot move on a faceted chart, which has an axis in every panel"
            | _ -> None

        let ends () =
            match handle.Moves with
            | _ when not (least < most) -> Some "moves between two ends that are not in order; min must be below max"
            | ChartHandleMove.ReferenceLine(_, _, rest)
            | ChartHandleMove.ReferenceLineX(_, _, rest) when not (rest >= least && rest <= most) ->
                Some "rests outside the two ends it moves between"
            | ChartHandleMove.EventMarker(at, _, _) when
                timePlace spec at |> Option.forall (fun at -> not (at >= least && at <= most))
                ->
                Some "rests outside the two ends it moves between"
            | _ -> None

        let stated (field: string) : ChartSeriesSpec option =
            spec.Series |> Option.defaultValue [] |> List.tryFind (fun s -> s.Field = field)

        let moves () =
            match handle.Moves with
            | ChartHandleMove.ReferenceLine _ when isLog false && least <= 0.0 ->
                Some "moves down to zero or below, which a logarithmic axis has no place for"
            | ChartHandleMove.ReferenceLineX _ when not (hasNumberAxis spec) || hasTimeAxis spec ->
                Some "moves a line along a numeric x axis, which this chart has not"
            | ChartHandleMove.EventMarker _ when not (hasTimeAxis spec) ->
                Some "moves a marker along an x axis of dates or instants, which this chart has not"
            | ChartHandleMove.Point _ when spec.Kind = ChartKind.Histogram ->
                Some "moves a histogram's bar, whose value belongs to its bin"
            | ChartHandleMove.Point(_, _, field, x) ->
                let one = stated field

                if not (isDerived spec) && not (List.contains field (series spec)) then
                    Some(sprintf "moves a point of '%s', which is no series of the chart" field)
                elif
                    match one with
                    | Some s -> isStacked spec s || (spec.Normalized && not (isSecondary s))
                    | None -> spec.Stacked && (spec.Kind = ChartKind.Bar || spec.Kind = ChartKind.Area)
                then
                    Some(sprintf "moves a point of '%s', which is drawn as a part of a stack" field)
                elif isLog (one |> Option.exists isSecondary) && least <= 0.0 then
                    Some "moves down to zero or below, which a logarithmic axis has no place for"
                else
                    earlier (fun other ->
                        match other.Moves with
                        | ChartHandleMove.Point(_, _, s, at) -> s = field && at = x
                        | _ -> false)
                    |> Option.map (sprintf "moves the point handles[%d] moves")
            | _ -> None

        let held () =
            match handle.Label, handle.Step with
            | TextSource.Literal label, _ when System.String.IsNullOrWhiteSpace label ->
                Some "has an empty label, which is the name a reader is told"
            | _ when System.String.IsNullOrWhiteSpace key ->
                Some "declares an empty stateKey; name the State key its value is held under"
            | _ when StateKeyPolicy.isHostReserved key ->
                Some(
                    sprintf
                        "declares stateKey '%s'; a key under 'host.' is the host's own, so a reader's gesture would be refused"
                        key
                )
            | _ when spec.ViewportStateKey = Some key || spec.BrushStateKey = Some key ->
                Some(sprintf "holds its value under '%s', where the chart holds a stretch of its x axis" key)
            | _, Some step when not (step > 0.0) || step = infinity -> Some "declares a step that is not above zero"
            | _, Some step when
                (match handle.Moves with
                 | ChartHandleMove.EventMarker _ -> spec.XScale = Some ChartXScale.Temporal && floor step <> step
                 | _ -> false)
                ->
                Some "declares a step that is not a whole number of days"
            | _ ->
                earlier (fun other -> other.StateKey = key)
                |> Option.map (fun other ->
                    sprintf "holds its value under '%s', as handles[%d] does; give each its own key" key other)

        place
        |> Option.orElseWith moves
        |> Option.orElseWith ends
        |> Option.orElseWith held

    /// What a value axis must start at zero for (Phase 3127, D91): the first series
    /// read against it that is a bar or an area, whose length or height IS its value,
    /// or the shares of a normalized chart. `None` where every mark on the axis is a
    /// line or a scatter point, so the axis may take any scale. The pair is the
    /// series' column, empty for one the chart does not name, and what it is.
    let zeroBased (spec: ChartSpec<'Msg>) (secondary: bool) : (string * string) option =
        match spec.Kind with
        | ChartKind.Scatter
        // A box, a span, a dumbbell, a slope line and a correspondence biplot stand where
        // their values are and measure nothing from zero (Phases 3130/2656, D95/D106).
        | ChartKind.BoxPlot
        | ChartKind.RangeBar
        | ChartKind.Dumbbell
        | ChartKind.Slope
        | ChartKind.CorrespondenceMap -> None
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
        | ChartKind.Treemap -> Some("", "a tile")
        | ChartKind.Sankey -> Some("", "a flow")
        | ChartKind.Choropleth -> Some("", "a region")
        | ChartKind.Histogram -> Some("", "a bar")
        | ChartKind.Fan -> Some("", "a wedge")
        | ChartKind.NestedFunnel -> Some("", "a stage")
        | ChartKind.Waterfall -> Some("", "a step")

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
        @ optional true "outlierField" spec.OutlierField
        @ optional false "groupField" spec.GroupField
        @ optional true "series2" spec.Series2
        @ optional false "rowField" spec.RowField
        @ optional false "columnField" spec.ColumnField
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
