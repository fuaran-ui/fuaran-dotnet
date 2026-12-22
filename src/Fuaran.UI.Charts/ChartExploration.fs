module Fuaran.UI.ChartExploration

// ============================================================================
//  Reading and exploring a lowered chart (Phase 3128, D92).
//
//  A drawn chart is flat shapes. What a reader steps through — the places along
//  the x axis that hold data, each series' value there in words, the legend's
//  entries, the window the axis is drawn over — is published beside the drawing
//  by the lowering that drew it (`Charts.StagedChart.Readout`), so a client never
//  recovers a scale from a shape and never writes a second one.
//
//  This file holds that model, the steps a client takes over it (nearest stop,
//  spans, zoom, the state a window is written as), and the cut the lowering makes
//  at the plot's edges. All of it is pure and transpiles.
// ============================================================================

open Fuaran.Core
open Fuaran.UI.Types

/// Round-half-up to 2 dp — a single deterministic rule every host reproduces
/// (avoids banker's-rounding / platform float-print divergence).
let internal r2 (x: float) : float = floor (x * 100.0 + 0.5) / 100.0

/// One end of a window, as the data holds it: a number, or a category's or an
/// instant's own text.
[<RequireQualifiedAccess>]
type ChartStop =
    | Number of float
    | Text of string

/// A stretch of a chart's x axis, both ends inside it.
type ChartWindow = { From: ChartStop; To: ChartStop }

/// What a reader has done to a chart: the series muted, by their place in the
/// chart's own order, and the stretch of the x axis it is drawn over.
type ChartView =
    { Muted: int list
      Window: ChartWindow option }

    /// The chart as its author stated it.
    static member whole: ChartView = { Muted = []; Window = None }

/// How a chart's x axis places a row.
[<RequireQualifiedAccess>]
type ChartReadoutAxis =
    | Category
    | Number
    | Time

/// Whether a series has a value at a stop, and why not where it has none.
[<RequireQualifiedAccess>]
type ChartReadoutState =
    | Released
    | Missing
    | Withheld

/// One series' value at one stop.
type ChartReadoutEntry =
    {
        /// The series' place in the chart's own order.
        Series: int
        /// The row's place in drawing order.
        Row: int
        /// The identity of the datum's mark (`data-fuaran-mark`).
        MarkId: string
        State: ChartReadoutState
        /// Where the value is drawn, and the value; `None` unless it is released.
        Y: float option
        Value: float option
        /// The value as the tooltip writes it, or why there is none.
        Words: string
    }

/// One place along the x axis that holds a row.
type ChartReadoutStop =
    {
        /// Its place in the drawing.
        At: float
        /// Where it begins and ends along the axis, in the axis's own units: equal,
        /// except for a histogram's bin.
        Place: float
        EndPlace: float
        Words: string
        From: ChartStop
        To: ChartStop
        /// The rows here: more than one where a scatter's points share an x.
        Rows: int array
    }

type ChartReadoutSeries =
    { Field: string
      Name: string
      Colour: string
      Shown: bool }

/// Where a series is named, in the drawing's units.
type ChartLegendBox =
    { Series: int
      X: float
      Y: float
      Width: float
      Height: float }

/// What a client reads a lowered chart by.
[<NoComparison; NoEquality>]
type ChartReadout =
    {
        /// The plot's box, in the drawing's units.
        X0: float
        Y0: float
        X1: float
        Y1: float
        Axis: ChartReadoutAxis
        /// How wide a stop is: a category's band or a bin's; 0 for a point.
        Band: float
        /// The stops inside the window, left to right. Empty on a chart that has no
        /// x axis to step along.
        Stops: ChartReadoutStop array
        Series: ChartReadoutSeries array
        Legend: ChartLegendBox array
        /// The values are shares of what is shown.
        Shares: bool
        /// The chart is points in a plane, so a span may bound both axes.
        Planar: bool
        /// The window the axis was drawn over, in its own units; `None` is the whole.
        Window: (float * float) option
        /// The values at a stop: the shown series, in the legend's order.
        Entries: int -> ChartReadoutEntry array
        /// Where an end of a window falls along the axis; `None` where it does not.
        PlaceOf: ChartStop -> float option
        /// A place along the axis, and a value of the left axis, in the drawing.
        XAt: float -> float
        YAt: float -> float
    }

// ── Windows ─────────────────────────────────────────────────────────────────

/// The stretch of an axis a window names, or `None` for the whole of it: an end
/// that names no place, ends the wrong way round, a stretch of no length on a
/// continuous axis, and one that holds no stop.
let resolveWindow
    (continuous: bool)
    (placeOf: ChartStop -> float option)
    (stops: (float * float) seq)
    (window: ChartWindow)
    : (float * float) option =
    match placeOf window.From, placeOf window.To with
    | Some lo, Some hi when
        (lo < hi || lo = hi && not continuous)
        && stops |> Seq.exists (fun (from, till) -> from >= lo && till <= hi)
        ->
        Some(lo, hi)
    | _ -> None

let private stopOfJson (value: JVal) : ChartStop option =
    match value with
    | JStr text when text <> "" -> Some(ChartStop.Text text)
    | JInt i -> Some(ChartStop.Number(float i))
    | JFloat f when not (System.Double.IsNaN f || System.Double.IsInfinity f) -> Some(ChartStop.Number f)
    | _ -> None

let private jsonOfStop (stop: ChartStop) : JVal =
    match stop with
    | ChartStop.Text text -> JStr text
    | ChartStop.Number v -> JFloat v

/// The window held in state under `key`, or `None` where either end is absent or
/// is not a value an axis is written in.
let readWindow (read: string -> JVal option) (key: string) : ChartWindow option =
    let at name = read name |> Option.bind stopOfJson

    match at (ChartColumns.WindowKey.from key), at (ChartColumns.WindowKey.``to`` key) with
    | Some from, Some till -> Some { From = from; To = till }
    | _ -> None

/// The value-axis half of a planar brush, on the same terms.
let readValueRange (read: string -> JVal option) (key: string) : (float * float) option =
    let at name = read name |> Option.bind stopOfJson

    match at (ChartColumns.WindowKey.yFrom key), at (ChartColumns.WindowKey.yTo key) with
    | Some(ChartStop.Number lo), Some(ChartStop.Number hi) when lo <= hi -> Some(lo, hi)
    | _ -> None

/// The window from one stop to another.
let windowOf (readout: ChartReadout) (first: int, last: int) : ChartWindow =
    { From = readout.Stops.[first].From
      To = readout.Stops.[last].To }

/// The writes that put a span of stops in state under `key`, each `None` a clear.
/// On a category axis the names inside it are written too: they are what an `in`
/// filter reads, since the order of an axis is not the order of its names.
let windowWrites
    (readout: ChartReadout)
    (key: string)
    (span: (int * int) option)
    (values: (float * float) option)
    : (string * JVal option) list =
    let window = span |> Option.map (windowOf readout)

    let ends =
        [ ChartColumns.WindowKey.from key, window |> Option.map (fun w -> jsonOfStop w.From)
          ChartColumns.WindowKey.``to`` key, window |> Option.map (fun w -> jsonOfStop w.To) ]

    let names =
        if readout.Axis = ChartReadoutAxis.Category then
            [ ChartColumns.WindowKey.values key,
              span
              |> Option.map (fun (first, last) -> JArr [ for k in first..last -> jsonOfStop readout.Stops.[k].From ]) ]
        else
            []

    let range =
        if readout.Planar then
            [ ChartColumns.WindowKey.yFrom key, values |> Option.map (fst >> JFloat)
              ChartColumns.WindowKey.yTo key, values |> Option.map (snd >> JFloat) ]
        else
            []

    ends @ names @ range

// ── Steps over the stops ────────────────────────────────────────────────────

/// The stop nearest an x; the earlier of two as near.
let nearestStop (readout: ChartReadout) (x: float) : int option =
    let stops = readout.Stops

    if stops.Length = 0 then
        None
    else
        // The first stop at or beyond `x`, by halving: a chart may hold thousands.
        let mutable lo = 0
        let mutable hi = stops.Length

        while lo < hi do
            let middle = (lo + hi) / 2

            if stops.[middle].At < x then
                lo <- middle + 1
            else
                hi <- middle

        if lo = 0 then
            Some 0
        elif lo = stops.Length then
            Some(lo - 1)
        elif x - stops.[lo - 1].At <= stops.[lo].At - x then
            Some(lo - 1)
        else
            Some lo

/// The entry drawn nearest a y, or the first where none is drawn.
let nearestEntry (entries: ChartReadoutEntry array) (y: float) : int =
    let mutable best = 0
    let mutable distance = infinity

    entries
    |> Array.iteri (fun k entry ->
        match entry.Y with
        | Some at when abs (at - y) < distance ->
            best <- k
            distance <- abs (at - y)
        | _ -> ())

    best

/// The stops a stretch of the plot holds: a band it touches, or a point inside it.
let stopsBetween (readout: ChartReadout) (a: float) (b: float) : (int * int) option =
    let lo, hi = min a b, max a b
    let half = readout.Band / 2.0

    let inside (stop: ChartReadoutStop) =
        stop.At + half >= lo && stop.At - half <= hi

    match Array.tryFindIndex inside readout.Stops, Array.tryFindIndexBack inside readout.Stops with
    | Some first, Some last -> Some(first, last)
    | _ -> None

/// The stops a window holds, among those drawn.
let stopsOf (readout: ChartReadout) (window: ChartWindow) : (int * int) option =
    match readout.PlaceOf window.From, readout.PlaceOf window.To with
    | Some lo, Some hi when lo <= hi ->
        let inside (stop: ChartReadoutStop) = stop.Place >= lo && stop.EndPlace <= hi

        match Array.tryFindIndex inside readout.Stops, Array.tryFindIndexBack inside readout.Stops with
        | Some first, Some last -> Some(first, last)
        | _ -> None
    | _ -> None

/// The least and greatest value drawn inside a box: what a planar brush is written
/// as, so its ends are values the data holds.
let valuesBetween
    (readout: ChartReadout)
    (first: int, last: int)
    (y0: float, y1: float)
    : ((int * int) * (float * float)) option =
    let lo, hi = min y0 y1, max y0 y1

    let held =
        [| for k in first..last do
               for entry in readout.Entries k do
                   match entry.Y, entry.Value with
                   | Some y, Some value when y >= lo && y <= hi -> yield k, value
                   | _ -> () |]

    if held.Length = 0 then
        None
    else
        Some(
            (fst held.[0], fst held.[held.Length - 1]),
            (held |> Array.map snd |> Array.min, held |> Array.map snd |> Array.max)
        )

/// How far one step of the wheel or of a key zooms: a window's stops times this.
[<Literal>]
let ZoomStep = 0.8

let private roundHalfUp (v: float) : int = int (floor (v + 0.5))

/// A span of stops zoomed about one of them, by `factor` of its length: always by
/// at least one stop, never to fewer than two, never past the ends.
let zoomSpan (total: int) (first: int, last: int) (about: int) (factor: float) : int * int =
    let length = last - first + 1

    let next =
        if factor < 1.0 then
            max (min 2 total) (min (length - 1) (roundHalfUp (float length * factor)))
        else
            min total (max (length + 1) (roundHalfUp (float length * factor)))

    let share =
        if length > 1 then
            float (max first (min last about) - first) / float (length - 1)
        else
            0.5

    let start =
        roundHalfUp (float (max first (min last about)) - share * float (next - 1))

    let start = max 0 (min (total - next) start)
    start, start + next - 1

/// A span moved by a number of stops, as far as the ends let it go.
let shiftSpan (total: int) (first: int, last: int) (by: int) : int * int =
    let by = max -first (min (total - 1 - last) by)
    first + by, last + by

// ── Words ───────────────────────────────────────────────────────────────────

/// A span in words: its first stop to its last.
let spanWords (readout: ChartReadout) (first: int, last: int) : string =
    if first = last then
        readout.Stops.[first].Words
    else
        readout.Stops.[first].Words + " to " + readout.Stops.[last].Words

/// What is said when the reader steps to an entry.
let entryWords (readout: ChartReadout) (stop: int) (entry: ChartReadoutEntry) : string =
    readout.Stops.[stop].Words
    + ", "
    + readout.Series.[entry.Series].Name
    + ": "
    + entry.Words

/// What a chart with muted series says of itself; `""` with none muted.
let shownWords (readout: ChartReadout) : string =
    let shown = readout.Series |> Array.filter _.Shown |> Array.length

    if shown = readout.Series.Length then
        ""
    else
        sprintf "%d of %d series shown" shown readout.Series.Length
        + (if readout.Shares then
               "; shares are of the series shown"
           else
               "")

/// The series muted once one is toggled: the last one shown stays.
let toggled (total: int) (muted: int list) (series: int) : int list =
    if List.contains series muted then
        List.filter (fun j -> j <> series) muted
    elif List.length muted + 1 >= total then
        muted
    else
        List.sort (series :: muted)

/// The series muted once one is shown alone; asked again, all are shown.
let soloed (total: int) (muted: int list) (series: int) : int list =
    let others =
        [ for j in 0 .. total - 1 do
              if j <> series then
                  yield j ]

    if muted = others then [] else others

// ── The cut at the plot's edges ─────────────────────────────────────────────

/// Shapes cut to a stretch of x. A window's lowering places every row, so a line
/// runs on to its next point outside the window and is cut where it crosses.
module internal PlotCut =

    [<RequireQualifiedAccess>]
    type private Segment =
        | Line of DrawPoint
        | Cubic of DrawPoint * DrawPoint * DrawPoint

    let private between (a: DrawPoint) (b: DrawPoint) (t: float) : DrawPoint =
        { X = a.X + (b.X - a.X) * t
          Y = a.Y + (b.Y - a.Y) * t }

    let private rounded (p: DrawPoint) : DrawPoint = { X = r2 p.X; Y = r2 p.Y }

    let private endOf (segment: Segment) : DrawPoint =
        match segment with
        | Segment.Line p
        | Segment.Cubic(_, _, p) -> p

    /// A cubic's point at `t`, and its two halves there.
    let private split (a: DrawPoint) (b: DrawPoint) (c: DrawPoint) (d: DrawPoint) (t: float) =
        let ab, bc, cd = between a b t, between b c t, between c d t
        let abc, bcd = between ab bc t, between bc cd t
        ab, abc, between abc bcd t, bcd, cd

    /// Where a segment crosses `x`. Every segment here runs one way along x.
    let private crossing (from: DrawPoint) (segment: Segment) (x: float) : float =
        match segment with
        | Segment.Line p -> (x - from.X) / (p.X - from.X)
        | Segment.Cubic(b, c, d) ->
            let rising = d.X > from.X
            let mutable lo = 0.0
            let mutable hi = 1.0

            for _ in 1..40 do
                let middle = (lo + hi) / 2.0
                let _, _, at, _, _ = split from b c d middle

                if (at.X < x) = rising then lo <- middle else hi <- middle

            (lo + hi) / 2.0

    /// The part of a segment from `t0` to `t1`: where it starts, and it.
    let private part (from: DrawPoint) (segment: Segment) (t0: float) (t1: float) : DrawPoint * Segment =
        match segment with
        | Segment.Line p ->
            (if t0 = 0.0 then from else rounded (between from p t0)),
            Segment.Line(if t1 = 1.0 then p else rounded (between from p t1))
        | Segment.Cubic(b, c, d) when t0 = 0.0 && t1 = 1.0 -> from, Segment.Cubic(b, c, d)
        | Segment.Cubic(b, c, d) ->
            let ab, abc, at, _, _ = split from b c d t1
            let u = t0 / t1
            let _, _, start, bcd, cd = split from ab abc at u
            rounded start, Segment.Cubic(rounded bcd, rounded cd, rounded at)

    /// The runs of a path inside `[lo, hi]`.
    let private runs (lo: float) (hi: float) (start: DrawPoint) (segments: Segment list) =
        let mutable from = start
        let mutable current: (DrawPoint * Segment list) option = None
        let finished = ResizeArray<DrawPoint * Segment list>()

        let finish () =
            match current with
            | Some(at, held) -> finished.Add(at, List.rev held)
            | None -> ()

            current <- None

        for segment in segments do
            let till = endOf segment
            let left, right = min from.X till.X, max from.X till.X

            if right < lo || left > hi then
                finish ()
            else
                let enter x =
                    if from.X = till.X then 0.0 else crossing from segment x

                let entry, exit = if till.X >= from.X then lo, hi else hi, lo

                let starts = if from.X >= lo && from.X <= hi then 0.0 else enter entry
                let ends = if till.X >= lo && till.X <= hi then 1.0 else enter exit
                let at, kept = part from segment starts ends

                current <-
                    match current with
                    | Some(first, held) when starts = 0.0 -> Some(first, kept :: held)
                    | _ -> Some(at, [ kept ])

                if ends < 1.0 then
                    finish ()

            from <- till

        finish ()
        List.ofSeq finished

    let private pointsOf (start: DrawPoint, segments: Segment list) : DrawPoint list = start :: List.map endOf segments

    let private commandsOf (segments: Segment list) : CurveCommand list =
        segments
        |> List.map (fun segment ->
            match segment with
            | Segment.Line p -> CurveCommand.LineTo p
            | Segment.Cubic(b, c, d) -> CurveCommand.CubicTo(b, c, d))

    /// A curve as its subpaths: where each starts, its segments, and whether it closes.
    let private subpaths (commands: CurveCommand list) : (DrawPoint * Segment list * bool) list =
        let folder (paths: (DrawPoint * Segment list * bool) list) (command: CurveCommand) =
            match command, paths with
            | CurveCommand.MoveTo p, _ -> (p, [], false) :: paths
            | CurveCommand.LineTo p, (at, held, closed) :: rest -> (at, Segment.Line p :: held, closed) :: rest
            | CurveCommand.CubicTo(b, c, d), (at, held, closed) :: rest ->
                (at, Segment.Cubic(b, c, d) :: held, closed) :: rest
            | CurveCommand.QuadraticTo(b, d), (at, held, closed) :: rest ->
                (at, Segment.Cubic(b, b, d) :: held, closed) :: rest
            | CurveCommand.Close, (at, held, _) :: rest -> (at, Segment.Line at :: held, true) :: rest
            | _, [] -> paths

        commands
        |> List.fold folder []
        |> List.rev
        |> List.map (fun (at, held, closed) -> at, List.rev held, closed)

    /// A shape's part between `lo` and `hi`: none, one, or a line's several.
    let rec toX (lo: float) (hi: float) (shape: Shape) : Shape list =
        let inside (x: float) = x >= lo && x <= hi

        match shape with
        | Shape.Group(children, style) ->
            match List.collect (toX lo hi) children with
            | [] -> []
            | kept -> [ Shape.Group(kept, style) ]
        | Shape.Rectangle(x, y, w, h, corner, style) ->
            let left, right = max lo x, min hi (x + w)

            if left = x && right = x + w then
                [ shape ]
            elif right <= left then
                []
            else
                [ Shape.Rectangle(r2 left, y, r2 (right - left), h, corner, style) ]
        | Shape.Line(x1, y1, x2, y2, style) ->
            runs lo hi { X = x1; Y = y1 } [ Segment.Line { X = x2; Y = y2 } ]
            |> List.map (fun run ->
                let points = pointsOf run
                let a, b = List.head points, List.last points
                Shape.Line(a.X, a.Y, b.X, b.Y, style))
        | Shape.Polyline(points, style) ->
            match points with
            | [] -> []
            | start :: rest ->
                runs lo hi start (List.map Segment.Line rest)
                |> List.map (fun run -> Shape.Polyline(pointsOf run, style))
        | Shape.Polygon(points, style) ->
            match points with
            | [] -> []
            | start :: rest ->
                match
                    runs lo hi start (List.map Segment.Line (rest @ [ start ]))
                    |> List.collect pointsOf
                with
                | [] -> []
                | kept -> [ Shape.Polygon(kept, style) ]
        | Shape.Curve(commands, style) ->
            // A closed outline leaves and comes back over one edge, so its pieces join
            // along that edge; an open one stays in pieces.
            let kept =
                subpaths commands
                |> List.collect (fun (at, segments, closed) ->
                    match runs lo hi at segments with
                    | [] -> []
                    | (start, first) :: rest when closed ->
                        CurveCommand.MoveTo start :: commandsOf first
                        @ (rest |> List.collect (fun (p, held) -> CurveCommand.LineTo p :: commandsOf held))
                        @ [ CurveCommand.Close ]
                    | pieces ->
                        pieces
                        |> List.collect (fun (p, held) -> CurveCommand.MoveTo p :: commandsOf held))

            if List.isEmpty kept then
                []
            else
                [ Shape.Curve(kept, style) ]
        | Shape.Circle(x, _, _, _)
        | Shape.Ellipse(x, _, _, _, _)
        | Shape.Label(x, _, _, _) -> if inside x then [ shape ] else []
