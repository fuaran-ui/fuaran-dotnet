module Fuaran.UI.Renderer.CurveModel

// ============================================================================
//  Fuaran — the curve control's judgements, as pure functions (Phase 2755)
//
//  `FormFieldKind.Curve` puts four things on the wire: the knots (`value`), the
//  declared domain and range (`x`, `y`) and the interpolation the control draws
//  with (`method`). Every gesture, the drawing and the announcement are the
//  renderers', under the affordance→op charter — and every DECISION they make is
//  here, in one place both renderers read (`RatingModel`'s reasons: the .NET test
//  runner mounts no DOM, so a model inside the React component is unreachable by
//  any test; and the hydrated control and the SSR floor must draw and announce
//  the same knots the same way).
//
//  ── The knot rule is the compute layer's, held at every write ─────────────
//  A curve value is the knot list an `Interpolate` expression reads, so every
//  value the control writes keeps `x` strictly increasing and every coordinate
//  finite and inside the declared scales. A move is CLAMPED, never refused: a
//  knot dragged past its neighbour stops a hair short of it (`gap`), and one
//  dragged off the plot stops at the edge. So the control cannot produce a value
//  `Interpolate` refuses, which is the phase's acceptance line.
//
//  ── THE ARIA DECISION, recorded (the phase's a11y audit) ──────────────────
//  Each knot is a `role="slider"` with its own tab stop, its `y` as
//  `aria-valuenow` within the declared range, and BOTH coordinates in
//  `aria-valuetext` ("x 2, y 0.5"). The APG has no two-dimensional slider; a
//  slider per point is the pattern the charter walk names, with the arrow keys
//  split across the two axes (Up / Down move `y`, Left / Right move `x` between
//  the neighbours). Page Up / Page Down take ten steps of `y`, Home / End move
//  `y` to the range's ends. The table of number inputs beside the plot is the
//  other reading of the same value and the server-rendered floor: a reader who
//  cannot drag, or does not want to, edits the figures directly.
// ============================================================================

open System
open System.Globalization
open Fuaran.UI.Types

/// The plot's drawing box, in SVG user units. The knots are placed inside the
/// padding so a knot at a scale's end is drawn whole.
let width: float = 320.0

let height: float = 200.0

let pad: float = 10.0

let private fmt (v: float) : string =
    v.ToString("0.####", CultureInfo.InvariantCulture)

/// A coordinate as the announcement and the table read it: invariant, at most
/// four places, no trailing zeros.
let figure (v: float) : string = fmt v

/// The smallest gap `x` keeps from a neighbour, as a thousandth of the domain:
/// `x` must strictly increase, so a drag that would land on a neighbour stops
/// this short of it.
let gap (xs: RangePair) : float = (xs.Max - xs.Min) / 1000.0

/// One keyboard step on a scale: a hundredth of its extent.
let step (s: RangePair) : float = (s.Max - s.Min) / 100.0

let private clampTo (lo: float) (hi: float) (v: float) = max lo (min hi v)

/// The knots the control shows: the value when it is a knot list `Interpolate`
/// accepts, otherwise the straight line across the scales (the auto-bind
/// placeholder). A value that breaks the rule cannot be drawn honestly, and the
/// decoder, the validator and the submission floor each report it.
let shown (xs: RangePair) (ys: RangePair) (value: (float * float) list) : (float * float) list =
    match Fuaran.UI.HostPrelude.Knots.check value with
    | None -> value
    | Some _ -> Fuaran.UI.Defaults.ControlValueDefaults.curve xs ys

/// Move knot `k` to `(x, y)`, clamped: `y` into the range, `x` into the domain
/// and strictly between its neighbours. Every result is a knot list the knot
/// rule accepts whenever the input was one. An index outside the list moves
/// nothing.
let moveTo
    (xs: RangePair)
    (ys: RangePair)
    (knots: (float * float) list)
    (k: int)
    (x: float, y: float)
    : (float * float) list =
    let arr = Array.ofList knots
    let n = arr.Length

    if k < 0 || k >= n then
        knots
    else
        let g = gap xs
        let lo = if k = 0 then xs.Min else fst arr[k - 1] + g
        let hi = if k = n - 1 then xs.Max else fst arr[k + 1] - g
        // Neighbours closer than two gaps leave no room: `x` stays put.
        let x' = if lo > hi then fst arr[k] else clampTo lo hi x
        let y' = clampTo ys.Min ys.Max y
        arr[k] <- (x', y')
        List.ofArray arr

/// The knot list a key press on knot `k` produces, or `None` for a key that is
/// not the control's (Tab and the host's chords pass through).
let keyIntent
    (xs: RangePair)
    (ys: RangePair)
    (knots: (float * float) list)
    (k: int)
    (key: string)
    : (float * float) list option =
    match List.tryItem k knots with
    | None -> None
    | Some(x, y) ->
        let sx = step xs
        let sy = step ys

        let target =
            match key with
            | "ArrowUp" -> Some(x, y + sy)
            | "ArrowDown" -> Some(x, y - sy)
            | "ArrowRight" -> Some(x + sx, y)
            | "ArrowLeft" -> Some(x - sx, y)
            | "PageUp" -> Some(x, y + 10.0 * sy)
            | "PageDown" -> Some(x, y - 10.0 * sy)
            | "Home" -> Some(x, ys.Min)
            | "End" -> Some(x, ys.Max)
            | _ -> None

        target |> Option.map (moveTo xs ys knots k)

/// The announcement of one knot: both coordinates.
let valueText (x: float, y: float) : string = "x " + fmt x + ", y " + fmt y

/// The accessible name of knot `k` of `n`, under the field's label.
let knotLabel (label: string) (k: int) (n: int) : string =
    let own = "knot " + string (k + 1) + " of " + string n
    if label = "" then own else label + ", " + own

/// A coordinate pair placed in the drawing box: `x` left to right, `y` bottom to
/// top.
let toView (xs: RangePair) (ys: RangePair) (x: float, y: float) : float * float =
    let px = pad + (x - xs.Min) / (xs.Max - xs.Min) * (width - 2.0 * pad)
    let py = pad + (ys.Max - y) / (ys.Max - ys.Min) * (height - 2.0 * pad)
    px, py

/// The inverse of `toView`: a point in the drawing box read back as a
/// coordinate pair, for a pointer.
let fromView (xs: RangePair) (ys: RangePair) (px: float, py: float) : float * float =
    let x = xs.Min + (px - pad) / (width - 2.0 * pad) * (xs.Max - xs.Min)
    let y = ys.Max - (py - pad) / (height - 2.0 * pad) * (ys.Max - ys.Min)
    x, y

/// The monotone cubic's tangent at every knot — the compute layer's pinned
/// slope rule (Fritsch–Carlson, `Interpolate`'s D48): the end segments' secants
/// at the ends, the mean of two secants of one strict sign inside and zero
/// otherwise; then a flat segment zeroes both its tangents and a tangent over
/// three times its segment's secant is brought down to three times it.
let slopes (knots: (float * float) list) : float[] =
    let xs = knots |> List.map fst |> Array.ofList
    let ys = knots |> List.map snd |> Array.ofList
    let n = xs.Length

    if n < 2 then
        Array.zeroCreate n
    else
        let d = Array.init (n - 1) (fun k -> (ys[k + 1] - ys[k]) / (xs[k + 1] - xs[k]))
        let m: float[] = Array.zeroCreate n
        m[0] <- d[0]
        m[n - 1] <- d[n - 2]

        for k in 1 .. n - 2 do
            m[k] <-
                if (d[k - 1] > 0.0 && d[k] > 0.0) || (d[k - 1] < 0.0 && d[k] < 0.0) then
                    (d[k - 1] + d[k]) / 2.0
                else
                    0.0

        for k in 0 .. n - 2 do
            if d[k] = 0.0 then
                m[k] <- 0.0
                m[k + 1] <- 0.0
            else
                if m[k] / d[k] > 3.0 then
                    m[k] <- 3.0 * d[k]

                if m[k + 1] / d[k] > 3.0 then
                    m[k + 1] <- 3.0 * d[k]

        m

/// The SVG path the control draws through the knots with `method`: straight
/// segments, a flat step from each knot to the next, or the monotone cubic as
/// one Bézier segment per span (a cubic Hermite segment IS a cubic Bézier, so
/// the drawing is the curve, not an approximation of it).
let path (method: CurveMethod) (xs: RangePair) (ys: RangePair) (knots: (float * float) list) : string =
    match knots with
    | [] -> ""
    | first :: _ ->
        let pt (x, y) =
            let px, py = toView xs ys (x, y)
            fmt px + " " + fmt py

        let start = "M " + pt first
        let pairs = knots |> List.pairwise

        let segments =
            match method with
            | CurveMethod.Linear -> pairs |> List.map (fun (_, b) -> "L " + pt b)
            | CurveMethod.Step ->
                pairs
                |> List.map (fun ((_, ya), (xb, yb)) -> "L " + pt (xb, ya) + " L " + pt (xb, yb))
            | CurveMethod.MonotoneCubic ->
                let m = slopes knots

                pairs
                |> List.mapi (fun k ((xa, ya), (xb, yb)) ->
                    let h = xb - xa
                    let c1 = (xa + h / 3.0, ya + m[k] * h / 3.0)
                    let c2 = (xb - h / 3.0, yb - m[k + 1] * h / 3.0)
                    "C " + pt c1 + ", " + pt c2 + ", " + pt (xb, yb))

        String.Join(" ", start :: segments)

/// The static drawing both renderers start from: the frame and the curve, as
/// SVG markup with no knot handles (the SSR floor draws the knots as plain dots;
/// the client mounts interactive handles over the same geometry). Numbers and
/// fixed class names only, so the string carries nothing to escape.
let staticSvg (method: CurveMethod) (xs: RangePair) (ys: RangePair) (knots: (float * float) list) : string =
    let dots =
        knots
        |> List.map (fun k ->
            let px, py = toView xs ys k

            "<circle class=\"fuaran-curve-knot\" cx=\""
            + fmt px
            + "\" cy=\""
            + fmt py
            + "\" r=\"5\"></circle>")
        |> String.concat ""

    "<svg class=\"fuaran-curve-plot\" viewBox=\"0 0 "
    + fmt width
    + " "
    + fmt height
    + "\" aria-hidden=\"true\" focusable=\"false\"><rect class=\"fuaran-curve-frame\" x=\""
    + fmt pad
    + "\" y=\""
    + fmt pad
    + "\" width=\""
    + fmt (width - 2.0 * pad)
    + "\" height=\""
    + fmt (height - 2.0 * pad)
    + "\"></rect><path class=\"fuaran-curve-line\" d=\""
    + path method xs ys knots
    + "\"></path>"
    + dots
    + "</svg>"
