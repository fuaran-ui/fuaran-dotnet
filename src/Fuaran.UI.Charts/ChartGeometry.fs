/// Where a treemap's tiles and a flow diagram's nodes and ribbons stand (Phase 3130, D95),
/// and what is inside a map's outlines (Phase 3131, D96).
///
/// Every host draws these to the byte, so nothing here but adds, subtracts, multiplies,
/// divides and takes a square root, in the order it is written, and every sort is stable: what is equal keeps the
/// order it came in. Nothing is rounded here; the lowering rounds once, as it draws.
module Fuaran.UI.ChartGeometry

// ── Tiles ───────────────────────────────────────────────────────────────────

/// A rectangle by its edges, so that two that touch share one number.
type Box =
    { X0: float
      Y0: float
      X1: float
      Y1: float }

    member this.Width = this.X1 - this.X0
    member this.Height = this.Y1 - this.Y0

/// The worst of a strip's shapes: the greater of the long side over the short, over its
/// tiles, given the strip's areas' sum, least and greatest, and its length.
let private worst (length: float) (sum: float) (least: float) (greatest: float) : float =
    let side = length * length
    max (side * greatest / (sum * sum)) (sum * sum / (side * least))

/// Tiles filling a box, each with its share of the area. `values` are above zero; the
/// answer is in their order. The largest is laid first, in strips along the box's shorter
/// side, and a strip takes the next tile while its worst shape is no worse for it. The
/// last strip takes what is left of the box and the last tile what is left of its strip,
/// so the tiles leave no gap and never overlap.
let tiles (box: Box) (values: float array) : Box array =
    let count = values.Length
    let placed = Array.create count box

    let order =
        [ 0 .. count - 1 ]
        |> List.sortWith (fun a b -> compare values.[b] values.[a])
        |> List.toArray

    let total = values |> Array.fold (+) 0.0
    let area = max 0.0 box.Width * max 0.0 box.Height
    let areas = order |> Array.map (fun i -> values.[i] / total * area)
    let mutable left = box
    let mutable first = 0

    while first < count do
        let across = left.Width >= left.Height
        let length = if across then left.Height else left.Width
        let mutable last = first
        let mutable sum = areas.[first]
        let mutable growing = length > 0.0

        while growing && last + 1 < count do
            let next = areas.[last + 1]
            let now = worst length sum areas.[last] areas.[first]
            let after = worst length (sum + next) next areas.[first]

            if next > 0.0 && after <= now then
                last <- last + 1
                sum <- sum + next
            else
                growing <- false

        let final = last = count - 1

        let thickness =
            if final then (if across then left.Width else left.Height)
            elif length > 0.0 then sum / length
            else 0.0

        let mutable at = if across then left.Y0 else left.X0
        let ends = if across then left.Y1 else left.X1

        for k in first..last do
            let till =
                if k = last then ends
                elif sum > 0.0 then min ends (at + areas.[k] / sum * length)
                else at

            placed.[order.[k]] <-
                if across then
                    { X0 = left.X0
                      X1 = left.X0 + thickness
                      Y0 = at
                      Y1 = till }
                else
                    { X0 = at
                      X1 = till
                      Y0 = left.Y0
                      Y1 = left.Y0 + thickness }

            at <- till

        left <-
            if across then
                { left with X0 = left.X0 + thickness }
            else
                { left with Y0 = left.Y0 + thickness }

        first <- last + 1

    placed

// ── Flows ───────────────────────────────────────────────────────────────────

/// A flow between two nodes, by their places in the list of nodes.
type Link = { From: int; Into: int; Value: float }

type FlowNode =
    {
        /// Its column, from 0 at the left.
        Column: int
        /// The greater of what enters and what leaves: what it is drawn at.
        Size: float
        In: float
        Out: float
        Y0: float
        Y1: float
    }

/// Where a ribbon's upper edge leaves one node and enters the other, and how thick it is.
type FlowRibbon =
    { FromY: float
      IntoY: float
      Thickness: float }

type FlowLayout =
    { Columns: int
      Nodes: FlowNode array
      Ribbons: FlowRibbon array }

/// How many times the columns are gone over, left to right and back, to bring what is
/// joined level.
[<Literal>]
let FlowPasses = 6

/// The most of a column's height its gaps may take.
[<Literal>]
let FlowGapShare = 0.4

/// Nodes in columns and ribbons between them, in a height from `top` to `bottom`. The
/// links hold no circle and no value at or below zero, and every node is an end of one.
///
/// A node stands one column after the furthest that flows into it, and one that nothing
/// leaves stands in the last. Thickness is one scale throughout: the largest at which
/// every column fits with its gaps. The columns start in the order the nodes came, and
/// each pass brings every node level with the middle of what it is joined to on one side,
/// the thicker counting for more, and then moves apart what overlaps.
let flow (top: float) (bottom: float) (gap: float) (nodeCount: int) (links: Link array) : FlowLayout =
    if nodeCount = 0 then
        { Columns = 0
          Nodes = [||]
          Ribbons = [||] }
    else
        let entering = Array.init nodeCount (fun _ -> ResizeArray<int>())
        let leaving = Array.init nodeCount (fun _ -> ResizeArray<int>())

        links
        |> Array.iteri (fun k link ->
            leaving.[link.From].Add k
            entering.[link.Into].Add k)

        let totalOf (held: ResizeArray<int>) =
            let mutable total = 0.0

            for k in held do
                total <- total + links.[k].Value

            total

        let ins = entering |> Array.map totalOf
        let outs = leaving |> Array.map totalOf
        let sizes = Array.map2 max ins outs

        // ── Columns ──
        let column = Array.create nodeCount 0
        let waits = entering |> Array.map (fun held -> held.Count)
        let ready = System.Collections.Generic.Queue<int>()

        for node in 0 .. nodeCount - 1 do
            if waits.[node] = 0 then
                ready.Enqueue node

        while ready.Count > 0 do
            let node = ready.Dequeue()

            for k in leaving.[node] do
                let next = links.[k].Into
                column.[next] <- max column.[next] (column.[node] + 1)
                waits.[next] <- waits.[next] - 1

                if waits.[next] = 0 then
                    ready.Enqueue next

        let columns = Array.max column + 1

        for node in 0 .. nodeCount - 1 do
            if leaving.[node].Count = 0 then
                column.[node] <- columns - 1

        let held =
            Array.init columns (fun c -> [| 0 .. nodeCount - 1 |] |> Array.filter (fun node -> column.[node] = c))

        // ── One scale ──
        let height = bottom - top

        let gapIn (count: int) =
            if count > 1 then
                min gap (height * FlowGapShare / float (count - 1))
            else
                0.0

        let scale =
            held
            |> Array.map (fun nodes ->
                let room = height - gapIn nodes.Length * float (nodes.Length - 1)
                let mutable total = 0.0

                for node in nodes do
                    total <- total + sizes.[node]

                room / total)
            |> Array.min

        let y0 = Array.create nodeCount top
        let tall = sizes |> Array.map (fun size -> size * scale)
        let middle (node: int) = y0.[node] + tall.[node] / 2.0

        /// Set a column's nodes in the order given, none over another and none outside: down
        /// from the top, then up from the bottom.
        let settle (nodes: int array) =
            let gap = gapIn nodes.Length
            let mutable least = top

            for node in nodes do
                y0.[node] <- max least y0.[node]
                least <- y0.[node] + tall.[node] + gap

            let mutable most = bottom

            for node in Array.rev nodes do
                y0.[node] <- min most (y0.[node] + tall.[node]) - tall.[node]
                most <- y0.[node] - gap

        for nodes in held do
            settle nodes

        /// Bring a column level with what it is joined to on one side.
        let level (c: int) (joined: ResizeArray<int> array) (other: Link -> int) =
            for node in held.[c] do
                if joined.[node].Count > 0 then
                    let mutable sum = 0.0
                    let mutable weight = 0.0

                    for k in joined.[node] do
                        sum <- sum + links.[k].Value * middle (other links.[k])
                        weight <- weight + links.[k].Value

                    y0.[node] <- sum / weight - tall.[node] / 2.0

            held.[c] <-
                held.[c]
                |> Array.toList
                |> List.sortWith (fun a b -> compare (middle a) (middle b))
                |> List.toArray

            settle held.[c]

        for _ in 1..FlowPasses do
            for c in 1 .. columns - 1 do
                level c entering (fun link -> link.From)

            for c in columns - 2 .. -1 .. 0 do
                level c leaving (fun link -> link.Into)

        // ── Ribbons: at each end in the order of what they lead to ──
        let fromY = Array.create links.Length 0.0
        let intoY = Array.create links.Length 0.0

        let stack (edge: ResizeArray<int> array) (other: Link -> int) (at: float array) =
            for node in 0 .. nodeCount - 1 do
                let mutable y = y0.[node]

                for k in
                    edge.[node]
                    |> List.ofSeq
                    |> List.sortWith (fun a b -> compare (middle (other links.[a])) (middle (other links.[b]))) do
                    at.[k] <- y
                    y <- y + links.[k].Value * scale

        stack leaving (fun link -> link.Into) fromY
        stack entering (fun link -> link.From) intoY

        { Columns = columns
          Nodes =
            Array.init nodeCount (fun node ->
                { Column = column.[node]
                  Size = sizes.[node]
                  In = ins.[node]
                  Out = outs.[node]
                  Y0 = y0.[node]
                  Y1 = y0.[node] + tall.[node] })
          Ribbons =
            links
            |> Array.mapi (fun k link ->
                { FromY = fromY.[k]
                  IntoY = intoY.[k]
                  Thickness = link.Value * scale }) }

// ── Ribbons under a pointer ─────────────────────────────────────────────────

/// The height of a ribbon's upper edge at `x`: the curve every ribbon is drawn along, from
/// one level to the other with its two control points half way between. `x` is met by
/// halving, which is as near as a pointer can tell.
let ribbonAt (x0: float) (y0: float) (x1: float) (y1: float) (x: float) : float =
    let mutable lo = 0.0
    let mutable hi = 1.0

    for _ in 1..20 do
        let t = (lo + hi) / 2.0
        let u = 1.0 - t
        // Both control points stand at the middle: x's own cubic in t.
        let at = 1.5 * t * u + t * t * t
        if x0 + (x1 - x0) * at < x then lo <- t else hi <- t

    let t = (lo + hi) / 2.0
    let u = 1.0 - t
    y0 + (y1 - y0) * (3.0 * u * t * t + t * t * t)

// ── Regions (Phase 3131, D96) ───────────────────────────────────────────────

/// The least box some rings lie in. A ring is a run of `x, y` pairs, joined back to its
/// first point.
let ringBox (rings: float array array) : Box =
    let mutable x0, y0 = infinity, infinity
    let mutable x1, y1 = -infinity, -infinity

    for ring in rings do
        for i in 0 .. ring.Length / 2 - 1 do
            x0 <- min x0 ring.[2 * i]
            x1 <- max x1 ring.[2 * i]
            y0 <- min y0 ring.[2 * i + 1]
            y1 <- max y1 ring.[2 * i + 1]

    { X0 = x0; Y0 = y0; X1 = x1; Y1 = y1 }

/// Whether a point is inside some rings: in an odd number of them, so that a ring within a
/// ring is a hole.
let insideRings (rings: float array array) (x: float) (y: float) : bool =
    let mutable inside = false

    for ring in rings do
        let count = ring.Length / 2

        for i in 0 .. count - 1 do
            let j = if i = 0 then count - 1 else i - 1
            let xi, yi, xj, yj = ring.[2 * i], ring.[2 * i + 1], ring.[2 * j], ring.[2 * j + 1]

            if (yi > y) <> (yj > y) && x < (xj - xi) * (y - yi) / (yj - yi) + xi then
                inside <- not inside

    inside

/// How far a point is from the nearest edge of some rings.
let ringDistance (rings: float array array) (x: float) (y: float) : float =
    let mutable nearest = infinity

    for ring in rings do
        let count = ring.Length / 2

        for i in 0 .. count - 1 do
            let j = if i = 0 then count - 1 else i - 1
            let xi, yi = ring.[2 * i], ring.[2 * i + 1]
            let dx, dy = ring.[2 * j] - xi, ring.[2 * j + 1] - yi
            let length = dx * dx + dy * dy

            let t =
                if length > 0.0 then
                    max 0.0 (min 1.0 (((x - xi) * dx + (y - yi) * dy) / length))
                else
                    0.0

            let ax, ay = xi + t * dx - x, yi + t * dy - y
            nearest <- min nearest (ax * ax + ay * ay)

    sqrt nearest

/// Rings turned so that a surface that fills by the way a path winds, as every one here
/// does, fills what `insideRings` calls inside: a ring within an odd number of the others
/// runs against those that are not. No two rings cross, so one point of a ring says which
/// of the others hold it; three are asked and two believed, for one may stand on an edge
/// that both share.
let wound (rings: float array array) : float array array =
    if rings.Length < 2 then
        rings
    else
        let boxes = rings |> Array.map (fun ring -> ringBox [| ring |])

        let holds (outer: int) (inner: int) =
            let a, b = boxes.[outer], boxes.[inner]

            if a.X0 > b.X0 || a.Y0 > b.Y0 || a.X1 < b.X1 || a.Y1 < b.Y1 then
                false
            else
                let ring = rings.[inner]
                let count = ring.Length / 2
                let one = [| rings.[outer] |]

                let votes =
                    [| 0; count / 3; 2 * count / 3 |]
                    |> Array.filter (fun i -> insideRings one ring.[2 * i] ring.[2 * i + 1])

                votes.Length >= 2

        rings
        |> Array.mapi (fun i ring ->
            let count = ring.Length / 2
            let mutable depth = 0

            for other in 0 .. rings.Length - 1 do
                if other <> i && holds other i then
                    depth <- depth + 1

            let mutable area = 0.0

            for k in 0 .. count - 1 do
                let j = if k = 0 then count - 1 else k - 1

                area <- area + (ring.[2 * j] * ring.[2 * k + 1] - ring.[2 * k] * ring.[2 * j + 1])

            if (area > 0.0) = (depth % 2 = 0) then
                ring
            else
                Array.init ring.Length (fun k ->
                    let at = count - 1 - k / 2
                    ring.[2 * at + k % 2]))

/// Lines at 45 degrees across what is inside some rings, as `x0, y0, x1, y1`, `step` apart
/// along either axis and in the same places whatever the rings, less what falls in `gap`.
/// A line shorter than `step / 6` is left out.
let hatch (step: float) (gap: Box option) (rings: float array array) : (float * float * float * float) array =
    let box = ringBox rings
    let first = int (floor ((box.X0 + box.Y0) / step))
    let last = int (ceil ((box.X1 + box.Y1) / step))

    // Where each line crosses an edge, as `x - y`: along the line itself `x + y` holds.
    let crossings =
        Array.init (max 0 (last - first + 1)) (fun _ -> ResizeArray<float>())

    for ring in rings do
        let count = ring.Length / 2

        for i in 0 .. count - 1 do
            let j = if i = 0 then count - 1 else i - 1
            let xi, yi, xj, yj = ring.[2 * i], ring.[2 * i + 1], ring.[2 * j], ring.[2 * j + 1]
            let a, b = xi + yi, xj + yj
            let low, high = min a b, max a b
            let mutable line = int (ceil (low / step))

            while float line * step < high do
                let t = (float line * step - a) / (b - a)
                crossings.[line - first].Add((xi - yi) + t * ((xj - yj) - (xi - yi)))
                line <- line + 1

    [| for k in 0 .. crossings.Length - 1 do
           let sum = float (first + k) * step
           let at = crossings.[k].ToArray() |> Array.sort

           let stretch (from: float) (till: float) =
               [| if till - from >= step / 3.0 then
                      yield (sum + from) / 2.0, (sum - from) / 2.0, (sum + till) / 2.0, (sum - till) / 2.0 |]

           for pair in 0 .. at.Length / 2 - 1 do
               let from, till = at.[2 * pair], at.[2 * pair + 1]

               match gap with
               | Some hole ->
                   let out = max (2.0 * hole.X0 - sum) (sum - 2.0 * hole.Y1)
                   let back = min (2.0 * hole.X1 - sum) (sum - 2.0 * hole.Y0)

                   if out < back then
                       yield! stretch from (min till out)
                       yield! stretch (max from back) till
                   else
                       yield! stretch from till
               | None -> yield! stretch from till |]
