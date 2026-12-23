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
/// chart's own order, the stretch of the x axis it is drawn over, and — Phase 3129
/// (D94) — the values its handles hold, by their place in `ChartSpec.Handles` and in
/// their axis's own units.
type ChartView =
    { Muted: int list
      Window: ChartWindow option
      Held: (int * float) list }

    /// The chart as its author stated it.
    static member whole: ChartView = { Muted = []; Window = None; Held = [] }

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

/// Where a flow's ribbon runs within its box: its upper edge's height at either side, and
/// how thick it is throughout.
type ChartReadoutRibbon =
    { FromY: float
      IntoY: float
      Thickness: float }

/// A mark that is read alone, in a chart whose marks stand on no axis a reader steps along
/// (Phase 3130, D95): a box, a span, a tile, a node, a ribbon or a region of a map.
type ChartReadoutMark =
    {
        /// Its identity (`data-fuaran-mark`).
        MarkId: string
        Title: string
        /// Its values, each under its column's name, or under none.
        Lines: (string * string) array
        State: ChartReadoutState
        /// Its box, in the drawing's units.
        X0: float
        Y0: float
        X1: float
        Y1: float
        /// The part of the box it fills, where that is a ribbon.
        Ribbon: ChartReadoutRibbon option
        /// The part of the box it fills, where that is a region of a map (Phase 3131, D96):
        /// its rings, each a run of `x, y` pairs. Empty for every other mark.
        Rings: float array array
    }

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
        /// The marks a reader steps through where there is no stop to: in reading order.
        Marks: ChartReadoutMark array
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
        /// A value of the left axis as every readout writes it.
        ValueWords: float -> string
        /// Phase 3129 (D94) — a value of the axis the chart's nth handle moves along, as that
        /// axis writes one.
        HandleWords: int -> float -> string
    }

/// The readout of a chart that is read mark by mark.
let internal markReadout (marks: ChartReadoutMark array) : ChartReadout =
    { X0 = 0.0
      Y0 = 0.0
      X1 = 0.0
      Y1 = 0.0
      Axis = ChartReadoutAxis.Category
      Band = 0.0
      Stops = [||]
      Marks = marks
      Series = [||]
      Legend = [||]
      Shares = false
      Planar = false
      Window = None
      Entries = fun _ -> [||]
      PlaceOf = fun _ -> None
      XAt = id
      YAt = id
      ValueWords = string
      HandleWords = fun _ -> string }

// ── Marks ───────────────────────────────────────────────────────────────────

/// How far from a mark a pointer still finds it, in the drawing's units.
[<Literal>]
let MarkReach = 8.0

/// How far a point is from a mark: 0 inside it.
let private distanceTo (x: float) (y: float) (mark: ChartReadoutMark) : float =
    let away (at: float) (lo: float) (hi: float) = max 0.0 (max (lo - at) (at - hi))
    let across = away x mark.X0 mark.X1

    // A region is asked for its edge only where its box is in reach.
    if
        mark.Rings.Length > 0
        && across <= MarkReach
        && away y mark.Y0 mark.Y1 <= MarkReach
    then
        if ChartGeometry.insideRings mark.Rings x y then
            0.0
        else
            ChartGeometry.ringDistance mark.Rings x y
    else


        let top, bottom =
            match mark.Ribbon with
            | Some ribbon ->
                let y0 =
                    ChartGeometry.ribbonAt mark.X0 ribbon.FromY mark.X1 ribbon.IntoY (max mark.X0 (min mark.X1 x))

                y0, y0 + ribbon.Thickness
            | None -> mark.Y0, mark.Y1

        let down = away y top bottom
        sqrt (across * across + down * down)

/// The mark at a point: the smallest of those it is inside, for a small mark stands on a
/// larger one, else the nearest within `MarkReach`.
let markAt (marks: ChartReadoutMark array) (x: float) (y: float) : int option =
    let size (mark: ChartReadoutMark) =
        match mark.Ribbon with
        | Some ribbon -> (mark.X1 - mark.X0) * ribbon.Thickness
        | None -> (mark.X1 - mark.X0) * (mark.Y1 - mark.Y0)

    let mutable best = None

    marks
    |> Array.iteri (fun i mark ->
        let away = distanceTo x y mark

        if away <= MarkReach then
            let rank = struct (away, size mark)

            match best with
            | Some(held, _) when held <= rank -> ()
            | _ -> best <- Some(rank, i))

    Option.map snd best

/// What a key asks of a chart that is read mark by mark.
[<RequireQualifiedAccess>]
type ChartMarkStep =
    | Read of mark: int
    | Click
    | Dismiss

/// The step a key takes along `count` marks: they have one order, so either pair of
/// arrows walks it.
let markStep (count: int) (at: int option) (key: string) : ChartMarkStep option =
    let along by =
        match at with
        | None -> Some(ChartMarkStep.Read(if by > 0 then 0 else count - 1))
        | Some at -> Some(ChartMarkStep.Read(max 0 (min (count - 1) (at + by))))

    if count = 0 then
        None
    else
        match key with
        | "ArrowRight"
        | "ArrowDown" -> along 1
        | "ArrowLeft"
        | "ArrowUp" -> along -1
        | "Home" -> Some(ChartMarkStep.Read 0)
        | "End" -> Some(ChartMarkStep.Read(count - 1))
        | "Enter"
        | " " when at.IsSome -> Some ChartMarkStep.Click
        | "Escape" when at.IsSome -> Some ChartMarkStep.Dismiss
        | _ -> None

/// What is said when the reader steps to a mark.
let markWords (marks: ChartReadoutMark array) (at: int) : string =
    let lines =
        [ for name, words in marks.[at].Lines -> if name = "" then words else name + " " + words ]

    sprintf "%s: %s. %d of %d" marks.[at].Title (String.concat ", " lines) (at + 1) marks.Length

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

/// The two ends a held value states under `names`, or `None` where it is not an object,
/// or either end is absent or is not a value an axis is written in.
let private endsOf (first: string, last: string) (held: JVal option) : (ChartStop * ChartStop) option =
    match held with
    | Some(JObj members) ->
        let at name =
            members
            |> List.tryFind (fun (k, _) -> k = name)
            |> Option.bind (snd >> stopOfJson)

        Option.map2 (fun a b -> a, b) (at first) (at last)
    | _ -> None

/// The window state holds under `key` for `spec`, or `None` for the whole axis. The one
/// object there is a picker's own pair (D93), so a chart and a range control may share a
/// key; what else it holds is not read.
let readWindow (read: string -> JVal option) (spec: ChartSpec<'Msg>) (key: string) : ChartWindow option =
    read key
    |> endsOf (ChartColumns.WindowMember.ends (ChartColumns.hasNumberAxis spec))
    |> Option.map (fun (from, till) -> { From = from; To = till })

/// The value-axis half of a scatter's selection, on the same terms.
let readValueRange (read: string -> JVal option) (key: string) : (float * float) option =
    match
        read key
        |> endsOf (ChartColumns.WindowMember.YMin, ChartColumns.WindowMember.YMax)
    with
    | Some(ChartStop.Number lo, ChartStop.Number hi) when lo <= hi -> Some(lo, hi)
    | _ -> None

/// What an axis a handle moves along is written in (Phase 3129, D94).
let handleKind (spec: ChartSpec<'Msg>) (handle: ChartHandle) : DrawingScaleKind =
    let onValues (scale: ChartYScale option) =
        match scale with
        | Some ChartYScale.Log10 -> DrawingScaleKind.Log10
        | Some(ChartYScale.SymLog threshold) -> DrawingScaleKind.SymLog threshold
        // Dates are a `RangeBar`'s, which has no handle (Phase 3130, D95).
        | Some(ChartYScale.IncludeZero | ChartYScale.FitData | ChartYScale.Temporal | ChartYScale.Instant)
        | None -> DrawingScaleKind.Linear

    match handle.Moves with
    | ChartHandleMove.ReferenceLine _ -> onValues spec.YScale
    | ChartHandleMove.ReferenceLineX _ -> DrawingScaleKind.Linear
    | ChartHandleMove.EventMarker(at, _, _) ->
        if spec.XScale = Some ChartXScale.Instant then
            DrawingScaleKind.Instant(DrawingScales.isZoned at)
        else
            DrawingScaleKind.Day
    | ChartHandleMove.Point(_, _, field, _) ->
        spec.Series
        |> Option.defaultValue []
        |> List.tryFind (fun s -> s.Field = field)
        |> Option.exists ChartColumns.isSecondary
        |> fun secondary -> onValues (if secondary then spec.Y2Scale else spec.YScale)

/// The values state holds under a chart's handles (Phase 3129, D94): each at the nearer
/// end where it lies beyond one, and none where state holds nothing the axis can place,
/// which rests the handle.
let readHandles (read: string -> JVal option) (spec: ChartSpec<'Msg>) : (int * float) list =
    spec.Handles
    |> List.indexed
    |> List.choose (fun (i, handle) ->
        let least, most = ChartColumns.handleEnds spec handle

        read handle.StateKey
        |> Option.bind (DrawingScales.ofHeld (handleKind spec handle))
        |> Option.map (fun v -> i, v |> max least |> min most))

/// The window from one stop to another.
let windowOf (readout: ChartReadout) (first: int, last: int) : ChartWindow =
    { From = readout.Stops.[first].From
      To = readout.Stops.[last].To }

/// The one value a span of stops is held as, and `None`, which removes the key, for no
/// span (D93). On a category axis the cells inside it are stated too: they are what an
/// `in` filter reads, since the order of an axis is not the order of its names.
let windowHeld (readout: ChartReadout) (span: (int * int) option) (values: (float * float) option) : JVal option =
    span
    |> Option.map (fun (first, last) ->
        let window = windowOf readout (first, last)

        let from, till =
            ChartColumns.WindowMember.ends (readout.Axis = ChartReadoutAxis.Number)

        JObj
            [ from, jsonOfStop window.From
              till, jsonOfStop window.To
              if readout.Axis = ChartReadoutAxis.Category then
                  ChartColumns.WindowMember.Values, JArr [ for k in first..last -> jsonOfStop readout.Stops.[k].From ]
              match values with
              | Some(lo, hi) when readout.Planar ->
                  ChartColumns.WindowMember.YMin, JFloat lo
                  ChartColumns.WindowMember.YMax, JFloat hi
              | _ -> () ])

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

/// A span of at least two stops: one alone is no stretch to draw an axis over.
let widened (total: int) (first: int, last: int) : int * int =
    if first < last then first, last
    elif last < total - 1 then first, last + 1
    else max 0 (first - 1), last

/// Wheel movement as whole steps, and what is left of it for the next event: a
/// trackpad sends many small ones where a wheel sends one. `mode` is the event's
/// `deltaMode`. Away from the reader (a negative delta) zooms in.
let wheelSteps (held: float) (delta: float) (mode: int) : int * float =
    let pixels =
        match mode with
        | 1 -> delta * 16.0
        | 2 -> delta * 400.0
        | _ -> delta

    let total = held + pixels
    let steps = int (total / 40.0)
    // One notch is one step, however far the browser says it went.
    max -1 (min 1 steps), (if steps = 0 then total else 0.0)

/// What a key asks of a chart.
[<RequireQualifiedAccess>]
type ChartKeyStep =
    /// Show the values of an entry at a stop, both among those drawn.
    | Read of stop: int * entry: int
    /// Move the window by a stop, past which the reader stepped.
    | Pan of by: int
    | Click
    | Dismiss
    | Zoom of factor: float
    | WholeAxis
    /// Move the selection's far end, by stops and by values.
    | Grow of stops: int * values: int
    /// Move the whole selection.
    | Shift of stops: int * values: int
    | ClearSelection

type ChartKeyModifiers =
    { Shift: bool
      Control: bool
      Alt: bool }

/// The step a key takes. `at` is the stop and entry being read, if any.
let keyStep
    (readout: ChartReadout)
    (zooms: bool)
    (selects: bool)
    (at: (int * int) option)
    (key: string)
    (held: ChartKeyModifiers)
    : ChartKeyStep option =
    let last = readout.Stops.Length - 1

    let read stop entry =
        let entries = readout.Entries stop
        Some(ChartKeyStep.Read(stop, max 0 (min (entries.Length - 1) entry)))

    let across by =
        match at with
        | None -> read (if by > 0 then 0 else last) 0
        | Some(stop, entry) when stop + by < 0 || stop + by > last ->
            if readout.Window.IsSome then
                Some(ChartKeyStep.Pan by)
            else
                read stop entry
        | Some(stop, entry) -> read (stop + by) entry

    let entry = at |> Option.map snd |> Option.defaultValue 0

    if last < 0 || held.Alt then
        None
    elif held.Shift || held.Control then
        let extend stops values =
            if not selects || (values <> 0 && not readout.Planar) then
                None
            elif held.Control then
                Some(ChartKeyStep.Shift(stops, values))
            else
                Some(ChartKeyStep.Grow(stops, values))

        match key with
        | "ArrowLeft" -> extend -1 0
        | "ArrowRight" -> extend 1 0
        | "ArrowUp" -> extend 0 1
        | "ArrowDown" -> extend 0 -1
        // `+` is typed with Shift on many keyboards.
        | "+" when zooms && not held.Control -> Some(ChartKeyStep.Zoom ZoomStep)
        | _ -> None
    else
        match key with
        | "ArrowLeft" -> across -1
        | "ArrowRight" -> across 1
        | "ArrowUp" ->
            (match at with
             | None -> read 0 0
             | Some(stop, entry) -> read stop (entry - 1))
        | "ArrowDown" ->
            (match at with
             | None -> read 0 0
             | Some(stop, entry) -> read stop (entry + 1))
        | "Home" -> read 0 entry
        | "End" -> read last entry
        | "Enter"
        | " " when at.IsSome -> Some ChartKeyStep.Click
        | "Escape" -> Some ChartKeyStep.Dismiss
        | "+"
        | "=" when zooms -> Some(ChartKeyStep.Zoom ZoomStep)
        | "-" when zooms -> Some(ChartKeyStep.Zoom(1.0 / ZoomStep))
        | "0" when zooms -> Some ChartKeyStep.WholeAxis
        | "Delete"
        | "Backspace" when selects -> Some ChartKeyStep.ClearSelection
        | _ -> None

/// A selection's far end moved: the end that is not `anchor`. It may cross it.
let growSpan (total: int) (anchor: int) (first: int, last: int) (by: int) : int * int =
    let far = if anchor = last && first <> last then first else last
    let far = max 0 (min (total - 1) (far + by))
    min anchor far, max anchor far

/// The distinct values a planar chart draws, in order: what a selection's upper and
/// lower ends step through.
let valueLadder (readout: ChartReadout) : float array =
    [| for k in 0 .. readout.Stops.Length - 1 do
           for entry in readout.Entries k do
               match entry.Value with
               | Some value -> yield value
               | None -> () |]
    |> Array.distinct
    |> Array.sort

/// What a slider of the navigator moves.
[<RequireQualifiedAccess>]
type ChartNavigatorPart =
    | Start
    | End
    | Window

/// The window once a part of the navigator is moved by whole stops: each end keeps
/// two stops between them, and the whole keeps its length.
let navigated (total: int) (first: int, last: int) (part: ChartNavigatorPart) (by: int) : int * int =
    match part with
    | ChartNavigatorPart.Start -> max 0 (min (last - 1) (first + by)), last
    | ChartNavigatorPart.End -> first, min (total - 1) (max (first + 1) (last + by))
    | ChartNavigatorPart.Window -> shiftSpan total (first, last) by

/// How far a key moves a slider of the navigator over `total` stops.
let navigatorKey (total: int) (key: string) : int option =
    match key with
    | "ArrowLeft"
    | "ArrowDown" -> Some -1
    | "ArrowRight"
    | "ArrowUp" -> Some 1
    | "PageDown" -> Some(-(max 1 (total / 10)))
    | "PageUp" -> Some(max 1 (total / 10))
    | "Home" -> Some -total
    | "End" -> Some total
    | _ -> None

/// How many entries a card lists.
[<Literal>]
let CardEntries = 12

/// The entries a card lists, by place: the first dozen, or the dozen around the one
/// being read.
let cardEntries (count: int) (active: int) : int * int =
    if count <= CardEntries then
        0, count - 1
    else
        let first = max 0 (min (count - CardEntries) (active - CardEntries / 2))
        first, first + CardEntries - 1

/// Where a card goes, in the viewport: beside the rule, on the side with room for it,
/// or above or below the plot where neither side has. It never covers the rule and,
/// while it fits at all, never leaves the viewport.
let placeCard
    (viewport: float * float)
    (card: float * float)
    (rule: float)
    (near: float)
    (plot: float * float)
    : float * float =
    let gap, margin = 12.0, 4.0
    let width, height = viewport
    let w, h = card
    let within low high v = max low (min high v)
    let beside = within margin (max margin (height - h - margin)) (near - h / 2.0)

    if rule + gap + w <= width - margin then
        rule + gap, beside
    elif rule - gap - w >= margin then
        rule - gap - w, beside
    else
        let top, bottom = plot
        let across = within margin (max margin (width - w - margin)) (rule - w / 2.0)

        across,
        (if top - gap - h >= margin then
             top - gap - h
         else
             within margin (max margin (height - h - margin)) (bottom + gap))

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

/// What a selection says of itself: its span, and on a planar chart the values too.
let selectionWords (readout: ChartReadout) (span: int * int) (values: (float * float) option) : string =
    spanWords readout span
    + (match values with
       | Some(lo, hi) when readout.Planar -> ", " + readout.ValueWords lo + " to " + readout.ValueWords hi
       | _ -> "")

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
