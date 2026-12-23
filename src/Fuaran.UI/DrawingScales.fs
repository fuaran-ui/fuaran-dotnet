/// Where a value stands along a line and which value stands at a place on it (Phase 3129,
/// D94). A drawing's handle is dragged in the drawing's own units and holds a value, so the
/// two directions are written once, side by side, over the arithmetic a chart's axis is
/// drawn with.
module Fuaran.UI.DrawingScales

open Fuaran.Core
open Fuaran.UI.HostPrelude
open Fuaran.UI.Generated

let private isFinite (v: float) : bool =
    not (System.Double.IsNaN v || System.Double.IsInfinity v)

/// Powers of ten and logarithms by `+ - * /` alone (Phase 3127, D91). A host's own
/// `log10` and `pow` are not required to agree with another's in the last bit, and a
/// tick that lands on a decade in one host and just short of it in the next is a
/// different picture. These agree because IEEE arithmetic does.
module Decades =

    /// `10^k`, exact for `|k| <= 22` going up and correctly rounded going down.
    let pow10 (k: int) : float =
        let mutable p = 1.0

        for _ in 1 .. abs k do
            p <- p * 10.0

        if k < 0 then 1.0 / p else p

    /// The greatest whole `k` with `10^k <= x`, for a finite `x` above zero.
    let decadeOf (x: float) : int =
        let mutable k = 0
        let mutable p = 1.0

        if x >= 1.0 then
            while p * 10.0 <= x && k < 400 do
                p <- p * 10.0
                k <- k + 1
        else
            while 1.0 / p > x && k > -400 do
                p <- p * 10.0
                k <- k - 1

        k

    [<Literal>]
    let private Ln2 = 0.6931471805599453

    [<Literal>]
    let private Ln10 = 2.302585092994046

    /// `log10 x` for a finite `x` above zero: the decade, and the logarithm of what is
    /// left of it by the area-tangent series, whose eighteenth term is below a `float`'s
    /// last bit once the mantissa is under two.
    let log10 (x: float) : float =
        if not (x > 0.0) then
            -400.0
        else
            let decade = decadeOf x
            let mutable m = x / pow10 decade
            let mutable halvings = 0

            while m >= 2.0 do
                m <- m / 2.0
                halvings <- halvings + 1

            let t = (m - 1.0) / (m + 1.0)
            let t2 = t * t
            let mutable sum = 0.0

            for n in 18..-1..0 do
                sum <- sum * t2 + 1.0 / float (2 * n + 1)

            float decade + (float halvings * Ln2 + 2.0 * t * sum) / Ln10

/// The logarithm-like coordinate of a symmetric-log axis: linear inside the threshold,
/// where one unit is the threshold, and one unit a decade beyond it. The two meet at the
/// threshold, so the scale has no jump there.
let symLog (threshold: float) (v: float) : float =
    let size = abs v / threshold

    if size <= 1.0 then v / threshold
    elif v < 0.0 then -1.0 - Decades.log10 size
    else 1.0 + Decades.log10 size

/// The clock steps under a day, in milliseconds.
let clockSteps: float list =
    [ 1.0; 2.0; 5.0; 10.0; 20.0; 50.0; 100.0; 200.0; 500.0 ]
    @ [ for seconds in [ 1.0; 2.0; 5.0; 10.0; 15.0; 30.0 ] -> seconds * 1000.0 ]
    @ [ for minutes in [ 1.0; 2.0; 5.0; 10.0; 15.0; 30.0 ] -> minutes * 60000.0 ]
    @ [ for hours in [ 1.0; 2.0; 3.0; 6.0; 12.0 ] -> hours * 3600000.0 ]

// ── The two directions ──────────────────────────────────────────────────────

/// Where a value stands in units a linear rule can place.
let private along (kind: DrawingScaleKind) : float -> float =
    match kind with
    | DrawingScaleKind.Log10 -> Decades.log10
    | DrawingScaleKind.SymLog threshold -> symLog threshold
    | DrawingScaleKind.Linear
    | DrawingScaleKind.Day
    | DrawingScaleKind.Instant _ -> id

let private back (kind: DrawingScaleKind) (u: float) : float =
    match kind with
    | DrawingScaleKind.Log10 -> 10.0 ** u
    | DrawingScaleKind.SymLog threshold ->
        if abs u <= 1.0 then u * threshold
        elif u < 0.0 then -threshold * 10.0 ** (-u - 1.0)
        else threshold * 10.0 ** (u - 1.0)
    | DrawingScaleKind.Linear
    | DrawingScaleKind.Day
    | DrawingScaleKind.Instant _ -> u

/// Whether the scale has a place for a value: a logarithm has none at or below zero.
let hasPlaceFor (kind: DrawingScaleKind) (v: float) : bool =
    isFinite v && (kind <> DrawingScaleKind.Log10 || v > 0.0)

/// Whether a place can be turned back into a value: two different values at two different
/// places, each of which the scale can hold.
let isInvertible (s: DrawingScale) : bool =
    (match s.Kind with
     | DrawingScaleKind.SymLog threshold -> isFinite threshold && threshold > 0.0
     | _ -> true)
    && hasPlaceFor s.Kind s.ValueFrom
    && hasPlaceFor s.Kind s.ValueTo
    && isFinite s.PlaceFrom
    && isFinite s.PlaceTo
    && s.PlaceFrom <> s.PlaceTo
    && along s.Kind s.ValueFrom <> along s.Kind s.ValueTo

/// Where a value stands.
let forward (s: DrawingScale) (v: float) : float =
    let from = along s.Kind s.ValueFrom
    let till = along s.Kind s.ValueTo

    s.PlaceFrom
    + (along s.Kind v - from) / (till - from) * (s.PlaceTo - s.PlaceFrom)

/// Which value stands at a place, to the last bit and so not yet one to write down.
let inverse (s: DrawingScale) (place: float) : float =
    let from = along s.Kind s.ValueFrom
    let till = along s.Kind s.ValueTo

    back s.Kind (from + (place - s.PlaceFrom) / (s.PlaceTo - s.PlaceFrom) * (till - from))

// ── The values a handle takes ───────────────────────────────────────────────
//
//  With a step they are `min`, `min + step`, `min + 2 step` and so on up to the last not
//  above `max`, as an HTML slider's are. Without one a value is rounded to what one unit of
//  the drawing shows where it stands, and never further. Either way it is written as short
//  as it is meant: 0.3, not 0.30000000000000004.

let private roundHalfUp (v: float) : float = floor (v + 0.5)

/// `v` to `decimals` places; itself where a `float` has no such places left to lose.
let private toDecimals (decimals: int) (v: float) : float =
    let scale = Decades.pow10 decimals

    if abs v * scale >= 9e15 then
        v
    else
        roundHalfUp (v * scale) / scale

/// How many decimals a number is written with, or `None` for one no short decimal is.
let private decimalsOf (v: float) : int option =
    seq { 0..12 } |> Seq.tryFind (fun d -> toDecimals d v = v)

/// The place on the step's grid nearest to `k` steps above `min`.
let private onGrid (min: float) (step: float) (k: float) : float =
    let v = min + k * step

    match decimalsOf min, decimalsOf step with
    | Some a, Some b -> toDecimals (max a b) v
    | _ -> v

/// What one unit of the drawing covers where `v` stands, cut down to a round number: a
/// power of ten, a whole day, or a step of the clock.
let private quantum (s: DrawingScale) (v: float) : float =
    let place = forward s v

    let covered =
        max (abs (inverse s (place + 1.0) - v)) (abs (v - inverse s (place - 1.0)))

    match s.Kind with
    | DrawingScaleKind.Day -> 1.0
    | DrawingScaleKind.Instant _ ->
        if covered >= IsoDate.dayMs then
            IsoDate.dayMs
        else
            clockSteps
            |> List.tryFindBack (fun step -> step <= covered)
            |> Option.defaultValue 1.0
    | _ when not (isFinite covered) || covered <= 0.0 -> 0.0
    | _ -> Decades.pow10 (Decades.decadeOf covered)

let private toQuantum (q: float) (v: float) : float =
    if q <= 0.0 then v
    elif q < 1.0 then toDecimals -(Decades.decadeOf q) v
    else roundHalfUp (v / q) * q

/// The two ends a handle can reach: its bounds, cut to what the scale covers and, with a
/// step, to the grid.
let limits (s: DrawingScale) (lo: float, hi: float) (step: float option) : float * float =
    let least = max lo (min s.ValueFrom s.ValueTo)
    let most = min hi (max s.ValueFrom s.ValueTo)

    match step with
    | Some step when isFinite step && step > 0.0 ->
        // A whole number of steps computed a hair short of one is still that number.
        let first = ceil ((least - lo) / step - 1e-9)
        let last = floor ((most - lo) / step + 1e-9)
        onGrid lo step (min first last), onGrid lo step last
    | _ -> min least most, most

/// The value nearest to `v` that a handle may hold.
let settle (s: DrawingScale) (lo: float, hi: float) (step: float option) (v: float) : float =
    let least, most = limits s (lo, hi) step

    if v <= least then
        least
    elif v >= most then
        most
    else
        match step with
        | Some step when isFinite step && step > 0.0 -> onGrid lo step (roundHalfUp ((v - lo) / step))
        | _ -> toQuantum (quantum s v) v
        |> max least
        |> min most

/// The value a handle takes when it is moved to a place.
let valueAt (s: DrawingScale) (bounds: float * float) (step: float option) (place: float) : float =
    let nearest =
        place |> max (min s.PlaceFrom s.PlaceTo) |> min (max s.PlaceFrom s.PlaceTo)

    settle s bounds step (inverse s nearest)

/// The value one press of a key moves to, `size` times the plain press: that many steps, or
/// without a step an even move along the drawing, a hundredth of the scale, which on a
/// logarithm is a ratio and not a difference. Always at least one value away.
let nudge (s: DrawingScale) (bounds: float * float) (step: float option) (v: float) (up: bool) (size: float) : float =
    let dir = if up then 1.0 else -1.0

    match step with
    | Some st when isFinite st && st > 0.0 -> settle s bounds step (v + dir * st * max 1.0 size)
    | _ ->
        let rising = if s.ValueTo > s.ValueFrom then 1.0 else -1.0
        let place = forward s v + dir * rising * (s.PlaceTo - s.PlaceFrom) / 100.0 * size
        let next = valueAt s bounds step place

        if (next - v) * dir > 0.0 then
            next
        else
            settle s bounds step (v + dir * max (quantum s v) 0.0)

// ── What state holds ────────────────────────────────────────────────────────

let private digits (width: int) (v: int) : string = (string v).PadLeft(width, '0')

/// A day as state holds it: `YYYY-MM-DD`.
let dayText (day: float) : string =
    let y, m, d = IsoDate.civilFromDays (int day)
    digits 4 y + "-" + digits 2 m + "-" + digits 2 d

/// An instant as state holds it: `YYYY-MM-DDTHH:MM` in UTC, with seconds and milliseconds
/// only where they are not zero, which is how a date-and-time picker writes one.
let instantText (zoned: bool) (ms: float) : string =
    let day = floor (ms / IsoDate.dayMs)
    let inDay = int (ms - day * IsoDate.dayMs)
    let seconds, millis = inDay / 1000 % 60, inDay % 1000

    dayText day
    + "T"
    + digits 2 (inDay / 3600000)
    + ":"
    + digits 2 (inDay / 60000 % 60)
    + (if seconds = 0 && millis = 0 then
           ""
       else
           ":" + digits 2 seconds)
    + (if millis = 0 then "" else "." + digits 3 millis)
    + (if zoned then "Z" else "")

/// Whether an instant's text says which offset it is in.
let isZoned (iso: string) : bool =
    iso.Length > 16
    && (iso.EndsWith "Z"
        || iso.Substring(16).Contains "+"
        || iso.Substring(16).Contains "-")

/// The value state holds, or `None` for nothing and for what is no value on this scale.
let ofHeld (kind: DrawingScaleKind) (held: JVal) : float option =
    match kind, held with
    | DrawingScaleKind.Day, JStr text ->
        IsoDate.tryParts text
        |> Option.map (fun (y, m, d) -> float (IsoDate.daysFromCivil y m d))
    | DrawingScaleKind.Instant _, JStr text -> IsoDate.tryInstant text
    | DrawingScaleKind.Day, _
    | DrawingScaleKind.Instant _, _ -> None
    | _, JInt i when hasPlaceFor kind (float i) -> Some(float i)
    | _, JFloat f when hasPlaceFor kind f -> Some f
    | _ -> None

/// A value as state holds it.
let toHeld (kind: DrawingScaleKind) (v: float) : JVal =
    match kind with
    | DrawingScaleKind.Day -> JStr(dayText v)
    | DrawingScaleKind.Instant zoned -> JStr(instantText zoned v)
    | _ -> JFloat v
