namespace Fuaran.UI

open Fuaran.UI.Types

/// What the rows of a `BoxPlot`, a `RangeBar`, a `Treemap`, a `Sankey` (Phase 3130, D95)
/// and a `Choropleth` (Phase 3131, D96) hold, read once and in one place. The validator reads the rows it can see and
/// the lowering every row it is given, so a chart is refused in the same words before
/// emission and at the drawing. A refusal's words follow "the chart".
///
/// A withheld row's values are read by nothing here: it says that it is there.
[<RequireQualifiedAccess>]
module ChartMarks =

    // ── What a row holds ────────────────────────────────────────────────────

    /// One of a box plot's groups: its five numbers, from the one row that holds them,
    /// and its outliers, each with the row it stands in.
    type Group =
        {
            Name: string
            /// Lowest, first quartile, median, third quartile, highest.
            Box: (float array * int) option
            Outliers: (float * int) list
            /// A row of the group is withheld, so nothing of the group is drawn: what is
            /// left of it would say something of what is not.
            Withheld: bool
        }

    type Span = { From: float; To: float; Row: int }

    /// One name's spans, in the order the rows give them.
    type Lane =
        {
            Name: string
            Spans: Span list
            /// The rows withheld in it.
            Withheld: int list
        }

    type Lanes<'T> =
        {
            Lanes: 'T list
            /// Rows that hold too little to draw: a box missing one of its numbers, a
            /// span missing an end.
            Incomplete: int
        }

    type Tile =
        { Group: string
          Label: string
          Value: float
          Row: int }

    type Tiles =
        {
            Tiles: Tile list
            Withheld: int
            /// Rows of zero, or of no value: a tile of no size.
            Empty: int
        }

    /// Every row from one node to another, as the one ribbon they are.
    type Flow =
        { Source: string
          Target: string
          Value: float
          Rows: int list }

    type Flows =
        {
            Flows: Flow list
            /// The flows a withheld row belongs to, which are not drawn.
            Withheld: (string * string) list
            Empty: int
        }

    /// One region of a map, and what its row says of it.
    type Place =
        {
            Region: ChartRegion
            /// The region in words: its label where that is literal text, else its key.
            Name: string
            /// The row about it, where there is one.
            Row: int option
            /// The row's value; `None` where it holds none or is withheld.
            Value: float option
            Withheld: bool
        }

    type Places =
        {
            /// Every region, in the document's order.
            Places: Place list
            /// Rows whose key is no region's.
            Unmatched: int
        }

    /// The most regions a map holds.
    [<Literal>]
    let MaxRegions = 2000

    /// The most points its outlines hold between them: one coastline is one region. With
    /// `MaxRegions` it keeps a map inside what a drawing may be as text, so that a reader
    /// without a script has it too.
    [<Literal>]
    let MaxRegionPoints = 30000

    /// The most rings one region holds, each of which is looked for inside the others.
    [<Literal>]
    let MaxRegionRings = 500

    // ── What a chart names ──────────────────────────────────────────────────

    /// Whether a kind is one of the five read here.
    let isOne (kind: ChartKind) : bool =
        match kind with
        | ChartKind.BoxPlot
        | ChartKind.RangeBar
        | ChartKind.Treemap
        | ChartKind.Sankey
        | ChartKind.Choropleth -> true
        | _ -> false

    /// The columns that say which mark a row is, in the order a table reads them: a
    /// withheld row still says these.
    let namesOf (spec: ChartSpec<'Msg>) : string list =
        match spec.Kind, spec.YFields with
        | ChartKind.Treemap, _ -> Option.toList spec.GroupField @ [ spec.XField ]
        | ChartKind.Sankey, target :: _ -> [ spec.XField; target ]
        | _ -> [ spec.XField ]

    /// The columns that say WHERE a row was drawn, which a withheld row still is: the names
    /// its mark goes by, and the bin's end, the panel and the path order where the kind
    /// reads them. Every other column is a value, and a withheld row's reach no file.
    let positionsOf (spec: ChartSpec<'Msg>) : string list =
        let channel =
            match spec.Kind with
            | ChartKind.Heatmap -> List.truncate 1 spec.YFields
            | ChartKind.Histogram -> Option.toList spec.BinEndField
            | ChartKind.Scatter -> List.choose id [ spec.FacetField; spec.PathField ]
            | ChartKind.Bar
            | ChartKind.Line
            | ChartKind.Area -> Option.toList spec.FacetField
            | _ -> []

        namesOf spec @ channel

    /// The columns that hold what a mark is worth, in the same order.
    let valuesOf (spec: ChartSpec<'Msg>) : string list =
        match spec.Kind, spec.YFields with
        | ChartKind.Sankey, _ :: values -> values
        | ChartKind.BoxPlot, five -> five @ Option.toList spec.OutlierField
        | _, values -> values

    /// Whether a range bar's two ends are dates or instants: its value axis is declared
    /// so, as an x axis is by `xScale`.
    let onTime (spec: ChartSpec<'Msg>) : bool =
        spec.Kind = ChartKind.RangeBar
        && (match spec.YScale with
            | Some ChartYScale.Temporal
            | Some ChartYScale.Instant -> true
            | _ -> false)

    /// Where a range bar's end stands on its axis: a number, a day, or a millisecond.
    let endOf (spec: ChartSpec<'Msg>) (cell: HostPrelude.CellValue) (text: string) : float option =
        match spec.YScale with
        | Some ChartYScale.Instant -> HostPrelude.IsoDate.tryInstant text
        | Some ChartYScale.Temporal ->
            HostPrelude.IsoDate.tryParts text
            |> Option.map (fun (y, m, d) -> float (HostPrelude.IsoDate.daysFromCivil y m d))
        | _ -> HostPrelude.RowProjection.number cell

    /// What is wrong with the columns a chart names, or `None`: each of the five kinds
    /// reads `yFields` by position, so it needs as many as it reads.
    let fieldProblem (spec: ChartSpec<'Msg>) : string option =
        let named = List.length spec.YFields

        let needs (count: int) (what: string) =
            if named = count then
                None
            else
                Some(sprintf "names %d value %s; %s" named (if named = 1 then "column" else "columns") what)

        match spec.Kind with
        | ChartKind.BoxPlot ->
            needs
                5
                "a box is five numbers, so name the columns of its lowest value, first quartile, median, third quartile and highest, in that order"
        | ChartKind.RangeBar ->
            needs 2 "a span has two ends, so name the columns of its start and its end, in that order"
        | ChartKind.Treemap -> needs 1 "a tile has one size, so name the one column that holds its value"
        | ChartKind.Sankey ->
            needs 2 "a flow has an end and a size, so name the columns of its target and its value, in that order"
        | ChartKind.Choropleth -> needs 1 "a region has one fill, so name the one column that holds its value"
        | _ -> None

    /// A name as a refusal quotes it.
    let private quoted (name: string) : string =
        let cut =
            if name.Length <= 32 then
                name
            else
                let at = if System.Char.IsHighSurrogate name.[30] then 30 else 31
                name.Substring(0, at) + "…"

        "'" + cut + "'"

    /// Whether a number is one a map can place: finite, and far enough from the largest a
    /// float holds that two of them can be subtracted.
    let private placed (v: float) : bool = abs v < 1e100

    /// What is wrong with one region's outline.
    let private outlineProblem (region: ChartRegion) : string option =
        let named words =
            Some(sprintf "has a region %s %s" (quoted region.Key) words)

        let numbers = List.concat region.Outline

        let extent (xs: float list) = List.max xs - List.min xs

        let every (rest: int) =
            numbers
            |> List.indexed
            |> List.filter (fun (i, _) -> i % 2 = rest)
            |> List.map snd

        if region.Key = "" then
            Some "has a region with no key, which no row can name"
        elif region.Outline.IsEmpty then
            named "with no outline; give it at least one ring"
        elif region.Outline.Length > MaxRegionRings then
            named (
                sprintf
                    "with an outline of %d rings, and a region holds at most %d"
                    region.Outline.Length
                    MaxRegionRings
            )
        else
            match
                region.Outline
                |> List.tryFind (fun ring -> ring.Length % 2 <> 0 || ring.Length < 6)
            with
            | Some ring when ring.Length % 2 <> 0 ->
                named (sprintf "with a ring of %d numbers; a ring is points, so each needs an x and a y" ring.Length)
            | Some ring -> named (sprintf "with a ring of %d points; a ring needs at least 3" (ring.Length / 2))
            | None ->
                if not (List.forall placed numbers) then
                    named "with a coordinate that is no finite number"
                elif region.LabelAt |> Option.exists (fun at -> not (placed at.X && placed at.Y)) then
                    named "with a place for its label that is no finite number"
                elif not (extent (every 0) > 1e-100 && extent (every 1) > 1e-100) then
                    named "whose outline has no area"
                else
                    None

    /// What is wrong with the regions a `Choropleth` states, whatever its rows hold, or
    /// `None` (Phase 3131, D96).
    let regionProblem (spec: ChartSpec<'Msg>) : string option =
        if spec.Kind <> ChartKind.Choropleth then
            None
        else
            let points =
                spec.Regions
                |> List.sumBy (fun region -> region.Outline |> List.sumBy (fun ring -> ring.Length / 2))

            if spec.Regions.IsEmpty then
                Some "has no regions; a map colours the outlines it is given, so state them in regions"
            elif spec.Regions.Length > MaxRegions then
                Some(sprintf "has %d regions, and a map holds at most %d" spec.Regions.Length MaxRegions)
            elif points > MaxRegionPoints then
                Some(
                    sprintf
                        "has outlines of %d points between them, and a map holds at most %d; simplify them"
                        points
                        MaxRegionPoints
                )
            else
                let twice () =
                    spec.Regions
                    |> List.countBy _.Key
                    |> List.tryFind (fun (_, count) -> count > 1)
                    |> Option.map (fun (key, count) ->
                        sprintf "has %d regions with the key %s; each needs its own" count (quoted key))

                spec.Regions |> List.tryPick outlineProblem |> Option.orElseWith twice

    // ── Reading the rows ────────────────────────────────────────────────────

    let private text (row: Row) (field: string) : string =
        HostPrelude.RowProjection.string_ row field

    let private number (row: Row) (field: string) : float option =
        HostPrelude.RowProjection.number (HostPrelude.RowProjection.value row field)

    let private isWithheld (spec: ChartSpec<'Msg>) (row: Row) : bool =
        match spec.WithheldField with
        | Some field -> HostPrelude.RowProjection.value row field = HostPrelude.CellValue.Bool true
        | None -> false

    /// Values under their keys, the keys in the order they first appear.
    let private grouped (keyed: ('K * 'V) list) : ('K * 'V list) list =
        keyed
        |> List.groupBy fst
        |> List.map (fun (key, held) -> key, List.map snd held)

    /// The first refusal, else every answer.
    let private allOf (answers: Result<'T, string> list) : Result<'T list, string> =
        match
            answers
            |> List.tryPick (fun answer ->
                match answer with
                | Error words -> Some words
                | Ok _ -> None)
        with
        | Some words -> Error words
        | None ->
            answers
            |> List.choose (fun answer ->
                match answer with
                | Ok value -> Some value
                | Error _ -> None)
            |> Ok

    /// A `BoxPlot`'s groups, in the order their names first appear.
    let groups (spec: ChartSpec<'Msg>) (rows: Row list) : Result<Lanes<Group>, string> =
        let fields = spec.YFields

        let read =
            rows
            |> List.mapi (fun i row ->
                let withheld = isWithheld spec row
                let cells = if withheld then [] else fields |> List.map (number row)

                let box =
                    if not cells.IsEmpty && cells |> List.forall Option.isSome then
                        Some(cells |> List.map Option.get |> List.toArray, i)
                    else
                        None

                let outlier =
                    if withheld then
                        None
                    else
                        spec.OutlierField |> Option.bind (number row) |> Option.map (fun v -> v, i)

                text row spec.XField, (withheld, box, outlier))

        let incomplete =
            read
            |> List.filter (fun (_, (withheld, box, outlier)) -> not withheld && box.IsNone && outlier.IsNone)
            |> List.length

        read
        |> grouped
        |> List.map (fun (name, held) ->
            let boxes = held |> List.choose (fun (_, box, _) -> box)

            match boxes with
            | _ :: _ :: _ ->
                Error(
                    sprintf
                        "has %d boxes for %s; a group has one, so give each its own name"
                        boxes.Length
                        (quoted name)
                )
            | [ five, _ ] when five |> Array.pairwise |> Array.exists (fun (a, b) -> a > b) ->
                Error(
                    sprintf
                        "has a box for %s whose five numbers are not in order; they run from lowest to highest"
                        (quoted name)
                )
            | _ ->
                let withheld = held |> List.exists (fun (withheld, _, _) -> withheld)

                Ok
                    { Name = name
                      Box = if withheld then None else List.tryHead boxes
                      Outliers =
                        if withheld then
                            []
                        else
                            held |> List.choose (fun (_, _, outlier) -> outlier)
                      Withheld = withheld })
        |> allOf
        |> Result.map (fun groups ->
            { Lanes = groups
              Incomplete = incomplete })

    /// A `RangeBar`'s lanes, in the order their names first appear.
    let lanes (spec: ChartSpec<'Msg>) (rows: Row list) : Result<Lanes<Lane>, string> =
        match spec.YFields with
        | [ startField; endField ] ->
            let place (row: Row) (field: string) : Result<float option, string> =
                let cell = text row field

                match endOf spec (HostPrelude.RowProjection.value row field) cell with
                | Some at -> Ok(Some at)
                | None when cell = "" || not (onTime spec) -> Ok None
                | None ->
                    Error(
                        sprintf
                            "has a span for %s with an end at %s, which is not %s"
                            (quoted (text row spec.XField))
                            (quoted cell)
                            (if spec.YScale = Some ChartYScale.Instant then
                                 "a timestamp such as 2026-03-01T09:30Z"
                             else
                                 "a date such as 2026-03-01")
                    )

            rows
            |> List.mapi (fun i row ->
                let name = text row spec.XField

                if isWithheld spec row then
                    Ok(name, (Some i, None))
                else
                    match place row startField, place row endField with
                    | Error words, _
                    | _, Error words -> Error words
                    | Ok(Some a), Ok(Some b) when a > b ->
                        Error(
                            sprintf
                                "has a span for %s that ends at %s, before it starts at %s"
                                (quoted name)
                                (text row endField)
                                (text row startField)
                        )
                    | Ok(Some a), Ok(Some b) -> Ok(name, (None, Some { From = a; To = b; Row = i }))
                    | _ -> Ok(name, (None, None)))
            |> allOf
            |> Result.map (fun read ->
                { Lanes =
                    grouped read
                    |> List.map (fun (name, held) ->
                        { Name = name
                          Spans = held |> List.choose snd
                          Withheld = held |> List.choose fst })
                  Incomplete =
                    read
                    |> List.filter (fun (_, (withheld, span)) -> withheld.IsNone && span.IsNone)
                    |> List.length })
        | _ -> Ok { Lanes = []; Incomplete = 0 }

    /// A `Treemap`'s tiles, in the rows' order.
    let tiles (spec: ChartSpec<'Msg>) (rows: Row list) : Result<Tiles, string> =
        match spec.YFields with
        | [ valueField ] ->
            let read =
                rows |> List.map (fun row -> row, isWithheld spec row, number row valueField)

            match
                read
                |> List.tryFind (fun (_, withheld, v) -> not withheld && v |> Option.exists (fun v -> v < 0.0))
            with
            | Some(row, _, _) ->
                Error(
                    sprintf
                        "holds the negative value %s for %s; a tile's area has no meaning below zero"
                        (text row valueField)
                        (quoted (text row spec.XField))
                )
            | None ->
                let drawn =
                    read
                    |> List.mapi (fun i (row, withheld, v) ->
                        match v with
                        | Some v when not withheld && v > 0.0 ->
                            Some
                                { Group =
                                    (match spec.GroupField with
                                     | Some field -> text row field
                                     | None -> "")
                                  Label = text row spec.XField
                                  Value = v
                                  Row = i }
                        | _ -> None)
                    |> List.choose id

                let withheld = read |> List.filter (fun (_, withheld, _) -> withheld) |> List.length

                Ok
                    { Tiles = drawn
                      Withheld = withheld
                      Empty = read.Length - withheld - drawn.Length }
        | _ -> Ok { Tiles = []; Withheld = 0; Empty = 0 }

    /// The most nodes of a circle a refusal names.
    [<Literal>]
    let private CircleNames = 8

    /// The nodes of one circle of flows, in the order they are gone round, or `[]` where
    /// there is none. It is the same circle whatever order the flows come in: of the nodes
    /// that lie on one or between two, the walk starts at the first by name and takes the
    /// first by name at every step. In time linear in the flows but for their sort.
    let circle (flows: (string * string) list) : string list =
        let onward =
            flows
            |> List.groupBy fst
            |> List.map (fun (a, held) -> a, List.map snd held)
            |> Map.ofList

        let back =
            flows
            |> List.groupBy snd
            |> List.map (fun (b, held) -> b, List.map fst held)
            |> Map.ofList

        /// Everything left once the nodes no flow of what is left enters are taken away.
        let peeled (nodes: Set<string>) (onward: Map<string, string list>) (back: Map<string, string list>) =
            let enters = System.Collections.Generic.Dictionary<string, int>()

            let from node links =
                Map.tryFind node links |> Option.defaultValue [] |> List.filter nodes.Contains

            for node in nodes do
                enters.[node] <- List.length (from node back)

            let waiting = System.Collections.Generic.Queue<string>()

            for node in nodes do
                if enters.[node] = 0 then
                    waiting.Enqueue node

            let mutable gone = Set.empty

            while waiting.Count > 0 do
                let node = waiting.Dequeue()
                gone <- Set.add node gone

                for next in from node onward do
                    enters.[next] <- enters.[next] - 1

                    if enters.[next] = 0 then
                        waiting.Enqueue next

            Set.difference nodes gone

        let every = flows |> List.collect (fun (a, b) -> [ a; b ]) |> Set.ofList
        let left = peeled (peeled every onward back) back onward

        if left.IsEmpty then
            []
        else
            let first (names: string list) =
                names
                |> List.filter left.Contains
                |> List.reduce (fun a b -> if System.String.CompareOrdinal(a, b) <= 0 then a else b)

            let rec walk (node: string) (gone: string list) (seen: Map<string, int>) =
                match Map.tryFind node seen with
                | Some at -> gone |> List.rev |> List.skip at
                | None -> walk (first onward.[node]) (node :: gone) (Map.add node gone.Length seen)

            let round = walk (first (Set.toList left)) [] Map.empty
            let at = round |> List.findIndex (fun name -> name = first round)
            List.skip at round @ List.take at round

    /// The nodes flows run between, in the order the flows first name them.
    let nodesOf (flows: Flow list) : string array =
        flows
        |> List.collect (fun flow -> [ flow.Source; flow.Target ])
        |> List.distinct
        |> List.toArray

    /// A `Sankey`'s flows, in the order their pairs first appear.
    let flows (spec: ChartSpec<'Msg>) (rows: Row list) : Result<Flows, string> =
        match spec.YFields with
        | [ targetField; valueField ] ->
            let read =
                rows
                |> List.mapi (fun i row ->
                    let value = if isWithheld spec row then None else number row valueField
                    (text row spec.XField, text row targetField), (i, isWithheld spec row, value, row))

            match
                read
                |> List.tryFind (fun (_, (_, _, value, _)) -> value |> Option.exists (fun v -> v < 0.0))
            with
            | Some((source, target), (_, _, _, row)) ->
                Error(
                    sprintf
                        "holds the negative value %s from %s to %s; a flow's thickness has no meaning below zero"
                        (text row valueField)
                        (quoted source)
                        (quoted target)
                )
            | None ->
                let pairs = grouped read

                let withheldIn held =
                    held |> List.exists (fun (_, withheld, _, _) -> withheld)

                let drawn =
                    pairs
                    |> List.choose (fun ((source, target), held) ->
                        let values =
                            held
                            |> List.choose (fun (i, _, value, _) ->
                                match value with
                                | Some v when v > 0.0 -> Some(i, v)
                                | _ -> None)

                        if source = "" || target = "" || withheldIn held || values.IsEmpty then
                            None
                        else
                            Some
                                { Source = source
                                  Target = target
                                  Value = values |> List.fold (fun total (_, v) -> total + v) 0.0
                                  Rows = List.map fst values })

                match circle (drawn |> List.map (fun flow -> flow.Source, flow.Target)) with
                | [] ->
                    Ok
                        { Flows = drawn
                          Withheld = pairs |> List.filter (snd >> withheldIn) |> List.map fst
                          Empty =
                            pairs
                            |> List.sumBy (fun ((source, target), held) ->
                                if withheldIn held then
                                    0
                                elif source = "" || target = "" then
                                    held.Length
                                else
                                    held
                                    |> List.filter (fun (_, _, value, _) ->
                                        not (value |> Option.exists (fun v -> v > 0.0)))
                                    |> List.length) }
                | round ->
                    let named = round |> List.truncate CircleNames |> List.map quoted

                    Error(
                        sprintf
                            "flows in a circle, %s%s to %s; a flow diagram runs one way, so take one of them out"
                            (String.concat " to " named)
                            (if round.Length > CircleNames then
                                 sprintf " and %d more" (round.Length - CircleNames)
                             else
                                 "")
                            (quoted round.Head)
                    )
        | _ -> Ok { Flows = []; Withheld = []; Empty = 0 }

    /// A `Choropleth`'s regions, each with its row. A region has one fill, so two rows about
    /// one region are refused, as two boxes for one group are.
    let places (spec: ChartSpec<'Msg>) (rows: Row list) : Result<Places, string> =
        match spec.YFields with
        | [ valueField ] ->
            let keyed = rows |> List.mapi (fun i row -> text row spec.XField, (i, row))
            let known = spec.Regions |> List.map _.Key |> Set.ofList

            let about, unmatched =
                keyed |> List.partition (fun (key, _) -> Set.contains key known)

            match about |> List.countBy fst |> List.tryFind (fun (_, count) -> count > 1) with
            | Some(key, count) ->
                Error(
                    sprintf
                        "has %d rows for the region %s; a region has one fill, so give it one row"
                        count
                        (quoted key)
                )
            | None ->
                let held = Map.ofList about

                Ok
                    { Places =
                        spec.Regions
                        |> List.map (fun region ->
                            let row = Map.tryFind region.Key held
                            let withheld = row |> Option.exists (snd >> isWithheld spec)

                            { Region = region
                              Name =
                                (match region.Label with
                                 | Some(TextSource.Literal label) when label <> "" -> label
                                 | _ -> region.Key)
                              Row = Option.map fst row
                              Value =
                                (if withheld then
                                     None
                                 else
                                     row |> Option.bind (fun (_, row) -> number row valueField))
                              Withheld = withheld })
                      Unmatched = unmatched.Length }
        | _ -> Ok { Places = []; Unmatched = 0 }

    /// Every number a chart draws on its value axis from the rows, with its column and the
    /// row it stands in: what a logarithmic axis must be able to place.
    let axisNumbers (spec: ChartSpec<'Msg>) (rows: Row list) : (string * Row * float) list =
        [ for field in spec.YFields @ Option.toList spec.OutlierField do
              for row in rows do
                  if not (isWithheld spec row) then
                      match number row field with
                      | Some v -> yield field, row, v
                      | None -> () ]

    /// What is wrong with a chart of one of the five kinds over `rows`, or `None`.
    let problem (spec: ChartSpec<'Msg>) (rows: Row list) : string option =
        let refused (answer: Result<'T, string>) =
            match answer with
            | Error words -> Some words
            | Ok _ -> None

        fieldProblem spec
        |> Option.orElseWith (fun () -> regionProblem spec)
        |> Option.orElseWith (fun () ->
            match spec.Kind with
            | ChartKind.BoxPlot -> groups spec rows |> refused
            | ChartKind.RangeBar -> lanes spec rows |> refused
            | ChartKind.Treemap -> tiles spec rows |> refused
            | ChartKind.Sankey -> flows spec rows |> refused
            | ChartKind.Choropleth -> places spec rows |> refused
            | _ -> None)
