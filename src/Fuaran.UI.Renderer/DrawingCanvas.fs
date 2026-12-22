namespace Fuaran.UI.Renderer

// ============================================================================
//  A lowered chart's drawing on a `<canvas>` (Phase 3125, D89).
//
//  The client renderer draws a chart as one SVG element per mark. Above
//  `RenderPolicy.MarkSurface`'s threshold it paints the same drawing here
//  instead, and answers clicks and hovers from an index of the marks, so a
//  reader can do with ten thousand marks what they can do with ten.
//
//  TWO MODULES, and the split is the testability:
//
//   * `DrawingScene` is pure. It flattens a `DrawingSpec` to the leaf elements
//     its `<svg>` would hold, in paint order, with the attributes each would
//     carry, and it finds the element under a point. No DOM, so the .NET suite
//     runs it.
//   * `DrawingCanvas` is the browser half: it resolves the paint through
//     computed style, paints, and holds the component that swaps between the
//     two surfaces.
//
//  WHAT A CANVAS CANNOT DRAW FAITHFULLY IS NOT DRAWN ON ONE. `Scene.ofDrawing`
//  answers `None`, or the painter reports a style it cannot reproduce, and the
//  whole chart is the `<svg>` it has always been. Nothing is dropped.
// ============================================================================

open Fuaran.UI.Types

/// The drawing as the leaf elements its `<svg>` would hold, and the element
/// under a point. Pure.
[<RequireQualifiedAccess>]
module internal DrawingScene =

    /// One run of a path: its points in order, and whether it closes.
    type SubPath =
        { Xs: float[]
          Ys: float[]
          Closed: bool }

    /// What an element covers, in the drawing's user space.
    [<RequireQualifiedAccess>]
    type Geometry =
        /// `rx`/`ry` are the corner radii as SVG uses them: already clamped.
        | Rect of x: float * y: float * w: float * h: float * rx: float * ry: float
        | Line of x1: float * y1: float * x2: float * y2: float
        | Ellipse of cx: float * cy: float * rx: float * ry: float
        /// `commands` is what a painter draws; `runs` is the same outline
        /// flattened, which is what a point is tested against.
        | Path of commands: CurveCommand list * runs: SubPath[]
        /// The text as a browser lays it out (runs of white space collapsed),
        /// turned by `degrees` about its own anchor point.
        | Text of x: float * y: float * text: string * degrees: float

    /// The attributes an element draws with, its ancestors' where it has none of
    /// its own. Elements that draw alike share one.
    type Look =
        {
            Element: string
            Fill: string option
            Stroke: string option
            StrokeWidth: float option
            StrokeDash: float list option
            Opacity: float option
            TextAnchor: string option
            FontFamily: string option
            FontSize: float option
            FontWeight: string option
            /// The round joins and caps a stroked path carries.
            Round: bool
        }

    /// One leaf element.
    type Item =
        {
            Geometry: Geometry
            /// Its index in `Scene.Looks`.
            Look: int
            /// The nearest `data-fuaran-mark`, its own or a group's; `""` for
            /// chrome (an axis, a gridline, a label).
            MarkId: string
            /// The nearest `<title>`: its own, a group's, or the drawing's.
            Tip: string
        }

    type Scene =
        {
            ViewBox: ViewBox
            /// In paint order: the last covers the others.
            Items: Item[]
            Looks: Look[]
            /// The drawing's own attributes, which a style resolved against the
            /// drawing starts from.
            Root: DrawingSvg.PaintAttributes
            /// The root `<title>`: the tooltip where no element is hit.
            Title: string
            /// The root's accessible name.
            Name: string option
        }

    // ── Reading a drawing ───────────────────────────────────────────────────

    /// How many straight segments a curve segment is flattened to for the point
    /// test. The painter draws the curve itself.
    [<Literal>]
    let private CurveSteps = 24

    /// A coordinate as the SVG emitter writes it: a non-finite one is `0`.
    let private finite (v: float) : float =
        if System.Double.IsNaN v || System.Double.IsInfinity v then
            0.0
        else
            v

    /// Text as SVG lays it out: white space collapsed to single spaces and
    /// trimmed.
    let private collapse (text: string) : string =
        text.Split([| ' '; '\n'; '\r'; '\t' |])
        |> Array.filter (fun part -> part <> "")
        |> String.concat " "

    let private runOfPoints (points: DrawPoint list) (closed: bool) : SubPath =
        let points = Array.ofList points

        { Xs = points |> Array.map (fun p -> finite p.X)
          Ys = points |> Array.map (fun p -> finite p.Y)
          Closed = closed }

    /// The outline's runs, each curve segment flattened.
    let private flatten (commands: CurveCommand list) : SubPath[] =
        let runs = ResizeArray<SubPath>()
        let xs = ResizeArray<float>()
        let ys = ResizeArray<float>()

        let finish closed =
            if xs.Count > 0 then
                runs.Add
                    { Xs = xs.ToArray()
                      Ys = ys.ToArray()
                      Closed = closed }

            xs.Clear()
            ys.Clear()

        let add x y =
            xs.Add(finite x)
            ys.Add(finite y)

        for command in commands do
            match command with
            | CurveCommand.MoveTo p ->
                finish false
                add p.X p.Y
            | CurveCommand.LineTo p -> add p.X p.Y
            | CurveCommand.CubicTo(c1, c2, e) when xs.Count > 0 ->
                let x0 = xs.[xs.Count - 1]
                let y0 = ys.[ys.Count - 1]

                for i in 1..CurveSteps do
                    let t = float i / float CurveSteps
                    let u = 1.0 - t

                    let at a b c d =
                        u * u * u * a + 3.0 * u * u * t * b + 3.0 * u * t * t * c + t * t * t * d

                    add (at x0 c1.X c2.X e.X) (at y0 c1.Y c2.Y e.Y)
            | CurveCommand.QuadraticTo(c, e) when xs.Count > 0 ->
                let x0 = xs.[xs.Count - 1]
                let y0 = ys.[ys.Count - 1]

                for i in 1..CurveSteps do
                    let t = float i / float CurveSteps
                    let u = 1.0 - t
                    let at a b c = u * u * a + 2.0 * u * t * b + t * t * c
                    add (at x0 c.X e.X) (at y0 c.Y e.Y)
            // A segment with no point to start from: SVG draws nothing of it.
            | CurveCommand.CubicTo _
            | CurveCommand.QuadraticTo _ -> ()
            | CurveCommand.Close ->
                if xs.Count > 0 then
                    let x0 = xs.[0]
                    let y0 = ys.[0]
                    finish true
                    // What follows a close starts where the run began.
                    add x0 y0

        // The point a close leaves behind is a run only if something follows it.
        if xs.Count > 1 || runs.Count = 0 then
            finish false

        runs.ToArray()

    /// What a group hands down to the elements inside it.
    type private Inherited =
        { Paint: DrawingSvg.PaintAttributes
          Mark: string
          Label: string }

    let private inheritPaint
        (outer: DrawingSvg.PaintAttributes)
        (own: DrawingSvg.PaintAttributes)
        : DrawingSvg.PaintAttributes =
        { Fill = Option.orElse outer.Fill own.Fill
          Stroke = Option.orElse outer.Stroke own.Stroke
          StrokeWidth = Option.orElse outer.StrokeWidth own.StrokeWidth
          StrokeDash = Option.orElse outer.StrokeDash own.StrokeDash
          // Not inherited: an ancestor's opacity is composited over the group.
          Opacity = own.Opacity
          TextAnchor = Option.orElse outer.TextAnchor own.TextAnchor
          FontFamily = Option.orElse outer.FontFamily own.FontFamily
          FontSize = Option.orElse outer.FontSize own.FontSize
          FontWeight = Option.orElse outer.FontWeight own.FontWeight }

    let private paints (paint: string option) (whenAbsent: bool) : bool =
        match paint with
        | Some "none" -> false
        | Some _ -> true
        | None -> whenAbsent

    let private translucent (opacity: float option) =
        match opacity with
        | Some o -> o < 1.0
        | None -> false

    /// Whether every value the scene reads is written in the drawing itself, so
    /// two readings of one drawing are the same scene.
    let isStatic (spec: DrawingSpec) : bool =
        let text (t: TextSource) =
            match t with
            | TextSource.Literal _ -> true
            | _ -> false

        let bound (b: Binding<'T> option) =
            match b with
            | None
            | Some(Binding.Static _) -> true
            | _ -> false

        let style (s: DrawStyle) =
            bound s.Fill
            && bound s.Stroke
            && bound s.StrokeWidth
            && bound s.Opacity
            && Option.forall text s.Tip

        let rec shape (s: Shape) =
            match s with
            | Shape.Group(children, st) -> style st && List.forall shape children
            | Shape.Rectangle(_, _, _, _, _, st)
            | Shape.Line(_, _, _, _, st)
            | Shape.Polyline(_, st)
            | Shape.Polygon(_, st)
            | Shape.Curve(_, st)
            | Shape.Circle(_, _, _, st)
            | Shape.Ellipse(_, _, _, _, st) -> style st
            | Shape.Label(_, _, t, st) -> text t && style st

        style spec.Style
        && Option.forall text spec.Title
        && Option.forall text spec.Description
        && List.forall shape spec.Shapes

    /// The class the SVG emitter gives the drawing (`""`) or one of its elements,
    /// by the element's name. Composed, because the pinned class vocabulary is
    /// read off whole literals: these are the emitter's classes, not new ones.
    let classOf (element: string) : string =
        let part =
            match element with
            | "" -> []
            | "path" -> [ "curve" ]
            | "text" -> [ "label" ]
            | name -> [ name ]

        String.concat "-" ("fuaran" :: "drawing" :: part)

    /// The drawing's leaf elements, or `None` for one a canvas would not paint
    /// as its `<svg>` does:
    ///
    ///  * a group, or the drawing itself, with an opacity below 1, which is
    ///    composited as one layer over everything inside it;
    ///  * an element with an opacity below 1 that both fills and strokes, for the
    ///    same reason: the two overlap;
    ///  * a path stroked only by an ancestor's stroke, which carries no round
    ///    joins of its own; and
    ///  * shapes nested past the wire's depth limit, which the emitter marks.
    let ofDrawing
        (sources: BindingResolver.BindingSources)
        (textOf: TextSource -> string)
        (spec: DrawingSpec)
        : Scene option =
        let items = ResizeArray<Item>()
        let looks = ResizeArray<Look>()
        let lookIndex = System.Collections.Generic.Dictionary<string, int>()
        let mutable faithful = true

        // Every look in one drawing is one of a handful of styles, except a
        // heatmap's, which has one per colour.
        let lookOf (look: Look) : int =
            let part (v: string option) = Option.defaultValue "\u0001" v

            let number (v: float option) =
                v |> Option.map DrawingSvg.formatNum |> part

            let key =
                String.concat
                    "\u0000"
                    [ look.Element
                      part look.Fill
                      part look.Stroke
                      number look.StrokeWidth
                      part (Option.map DrawingSvg.dashText look.StrokeDash)
                      number look.Opacity
                      part look.TextAnchor
                      part look.FontFamily
                      number look.FontSize
                      part look.FontWeight
                      (if look.Round then "r" else "") ]

            match lookIndex.TryGetValue key with
            | true, i -> i
            | _ ->
                looks.Add look
                lookIndex.[key] <- looks.Count - 1
                looks.Count - 1

        let add
            (outer: Inherited)
            (element: string)
            (openShape: bool)
            (path: bool)
            (style: DrawStyle)
            (geometry: Geometry)
            =
            let own = DrawingSvg.paintAttributes sources openShape style
            let paint = inheritPaint outer.Paint own

            // A line has no inside to fill.
            let fills = element <> "line" && paints paint.Fill true

            if translucent paint.Opacity && fills && paints paint.Stroke false then
                faithful <- false

            if path && own.Stroke.IsNone && paints paint.Stroke false then
                faithful <- false

            items.Add
                { Geometry = geometry
                  Look =
                    lookOf
                        { Element = element
                          Fill = paint.Fill
                          Stroke = paint.Stroke
                          StrokeWidth = paint.StrokeWidth
                          StrokeDash = paint.StrokeDash
                          Opacity = paint.Opacity
                          TextAnchor = paint.TextAnchor
                          FontFamily = paint.FontFamily
                          FontSize = paint.FontSize
                          FontWeight = paint.FontWeight
                          Round = path && own.Stroke.IsSome }
                  MarkId = Option.defaultValue outer.Mark style.MarkId
                  Tip = style.Tip |> Option.map textOf |> Option.defaultValue outer.Label }

        let rec walk (depth: int) (outer: Inherited) (shape: Shape) : unit =
            if depth > Fuaran.UI.WireLimits.MaxDepth then
                faithful <- false
            elif faithful then
                match shape with
                | Shape.Group(children, style) ->
                    let own = DrawingSvg.paintAttributes sources false style

                    if translucent own.Opacity then
                        faithful <- false

                    let inner =
                        { Paint = inheritPaint outer.Paint own
                          Mark = Option.defaultValue outer.Mark style.MarkId
                          Label = style.Tip |> Option.map textOf |> Option.defaultValue outer.Label }

                    for child in children do
                        walk (depth + 1) inner child
                | Shape.Rectangle(x, y, w, h, cornerRadius, style) ->
                    let w, h = finite w, finite h
                    // SVG clamps each radius to half its own side.
                    let r = cornerRadius |> Option.map finite |> Option.defaultValue 0.0 |> max 0.0

                    add
                        outer
                        "rect"
                        false
                        false
                        style
                        (Geometry.Rect(finite x, finite y, w, h, min r (w / 2.0), min r (h / 2.0)))
                | Shape.Line(x1, y1, x2, y2, style) ->
                    add outer "line" false false style (Geometry.Line(finite x1, finite y1, finite x2, finite y2))
                | Shape.Polyline(points, style) ->
                    add outer "polyline" true true style (Geometry.Path([], [| runOfPoints points false |]))
                | Shape.Polygon(points, style) ->
                    add outer "polygon" false true style (Geometry.Path([], [| runOfPoints points true |]))
                | Shape.Curve(commands, style) ->
                    add outer "path" true true style (Geometry.Path(commands, flatten commands))
                | Shape.Circle(cx, cy, r, style) ->
                    add outer "circle" false false style (Geometry.Ellipse(finite cx, finite cy, finite r, finite r))
                | Shape.Ellipse(cx, cy, rx, ry, style) ->
                    add outer "ellipse" false false style (Geometry.Ellipse(finite cx, finite cy, finite rx, finite ry))
                | Shape.Label(x, y, text, style) ->
                    add
                        outer
                        "text"
                        false
                        false
                        style
                        (Geometry.Text(
                            finite x,
                            finite y,
                            collapse (textOf text),
                            style.Rotation |> Option.map finite |> Option.defaultValue 0.0
                        ))

        let root = DrawingSvg.paintAttributes sources false spec.Style
        let title = spec.Title |> Option.map textOf |> Option.defaultValue ""

        if translucent root.Opacity then
            None
        else
            let outer =
                { Paint = root
                  Mark = Option.defaultValue "" spec.Style.MarkId
                  Label = title }

            for shape in spec.Shapes do
                walk 1 outer shape

            if faithful then
                Some
                    { ViewBox = spec.ViewBox
                      Items = items.ToArray()
                      Looks = looks.ToArray()
                      Root = root
                      Title = title
                      Name = DrawingSvg.accessibleName textOf spec }
            else
                None

    // ── The exact test ──────────────────────────────────────────────────────
    //
    // A browser hits an SVG element where it is painted: inside the outline
    // when it fills, within half the stroke width of it when it strokes, and
    // whatever the paint's transparency. The tests below say the same.

    /// A line of text's extent about its anchor: how far it runs along the
    /// line, and above and below the baseline.
    type TextExtent =
        { Width: float
          Ascent: float
          Descent: float }

    /// Whether `(px, py)` is inside a rectangle with elliptical corners.
    let private insideRounded x y w h rx ry px py : bool =
        if w <= 0.0 || h <= 0.0 || px < x || px > x + w || py < y || py > y + h then
            false
        elif rx <= 0.0 || ry <= 0.0 then
            true
        else
            let dx = max (max (x + rx - px) (px - (x + w - rx))) 0.0
            let dy = max (max (y + ry - py) (py - (y + h - ry))) 0.0
            let nx, ny = dx / rx, dy / ry
            nx * nx + ny * ny <= 1.0

    let private insideEllipse cx cy rx ry px py : bool =
        if rx <= 0.0 || ry <= 0.0 then
            false
        else
            let nx, ny = (px - cx) / rx, (py - cy) / ry
            nx * nx + ny * ny <= 1.0

    /// The squared distance from a point to a segment, its ends rounded.
    let private distanceSquared x1 y1 x2 y2 px py : float =
        let dx, dy = x2 - x1, y2 - y1
        let length = dx * dx + dy * dy

        let t =
            if length = 0.0 then
                0.0
            else
                min 1.0 (max 0.0 (((px - x1) * dx + (py - y1) * dy) / length))

        let ex, ey = x1 + t * dx - px, y1 + t * dy - py
        ex * ex + ey * ey

    /// A path's fill covers a point its outline winds round (SVG's `nonzero`),
    /// every run closed for the purpose whether or not it closes.
    let private windsRound (runs: SubPath[]) px py : bool =
        let mutable winding = 0

        for run in runs do
            let n = run.Xs.Length

            for i in 0 .. n - 1 do
                let j = if i = n - 1 then 0 else i + 1
                let x1, y1, x2, y2 = run.Xs.[i], run.Ys.[i], run.Xs.[j], run.Ys.[j]

                if (y1 <= py) <> (y2 <= py) then
                    let x = x1 + (py - y1) / (y2 - y1) * (x2 - x1)

                    if x > px then
                        winding <- winding + (if y2 > y1 then 1 else -1)

        winding <> 0

    let private nearRuns (runs: SubPath[]) (reach: float) px py : bool =
        runs
        |> Array.exists (fun run ->
            let n = run.Xs.Length
            let last = if run.Closed then n - 1 else n - 2

            if n = 1 then
                // A lone point is a dot only when the run closes on it.
                run.Closed
                && distanceSquared run.Xs.[0] run.Ys.[0] run.Xs.[0] run.Ys.[0] px py
                   <= reach * reach
            else
                let mutable hit = false
                let mutable i = 0

                while not hit && i <= last do
                    let j = if i = n - 1 then 0 else i + 1

                    hit <-
                        distanceSquared run.Xs.[i] run.Ys.[i] run.Xs.[j] run.Ys.[j] px py
                        <= reach * reach

                    i <- i + 1

                hit)

    /// Half the stroke an element is outlined with; 0 when it has none.
    let private reachOf (look: Look) : float =
        if paints look.Stroke false then
            max 0.0 (Option.defaultValue 1.0 look.StrokeWidth) / 2.0
        else
            0.0

    /// Where a line of text starts, along the line from its anchor.
    let private textStart (look: Look) (width: float) : float =
        match look.TextAnchor with
        | Some "middle" -> -width / 2.0
        | Some "end" -> -width
        | _ -> 0.0

    /// Whether the element is painted at `(px, py)`.
    let covers (extentOf: int -> string -> TextExtent) (scene: Scene) (item: Item) (px: float) (py: float) : bool =
        let look = scene.Looks.[item.Look]
        let fills = paints look.Fill true
        let reach = reachOf look

        match item.Geometry with
        | Geometry.Rect(x, y, w, h, rx, ry) ->
            w > 0.0
            && h > 0.0
            && ((fills && insideRounded x y w h rx ry px py)
                || (reach > 0.0
                    && (let grown r = if r > 0.0 then r + reach else 0.0

                        insideRounded
                            (x - reach)
                            (y - reach)
                            (w + 2.0 * reach)
                            (h + 2.0 * reach)
                            (grown rx)
                            (grown ry)
                            px
                            py)
                    && not (
                        insideRounded
                            (x + reach)
                            (y + reach)
                            (w - 2.0 * reach)
                            (h - 2.0 * reach)
                            (rx - reach)
                            (ry - reach)
                            px
                            py
                    )))
        | Geometry.Line(x1, y1, x2, y2) ->
            // A `<line>` is stroked with butt ends, and has no inside to fill.
            let dx, dy = x2 - x1, y2 - y1
            let length = sqrt (dx * dx + dy * dy)

            reach > 0.0
            && length > 0.0
            && (let along = ((px - x1) * dx + (py - y1) * dy) / length
                let across = abs ((px - x1) * dy - (py - y1) * dx) / length
                along >= 0.0 && along <= length && across <= reach)
        | Geometry.Ellipse(cx, cy, rx, ry) ->
            rx > 0.0
            && ry > 0.0
            && ((fills && insideEllipse cx cy rx ry px py)
                || (reach > 0.0
                    && insideEllipse cx cy (rx + reach) (ry + reach) px py
                    && not (insideEllipse cx cy (rx - reach) (ry - reach) px py)))
        | Geometry.Path(_, runs) -> (fills && windsRound runs px py) || (reach > 0.0 && nearRuns runs reach px py)
        | Geometry.Text(x, y, text, degrees) ->
            text <> ""
            && (let extent = extentOf item.Look text
                let start = textStart look extent.Width
                // The point, turned back into the text's own frame.
                let a = degrees * System.Math.PI / 180.0
                let dx, dy = px - x, py - y
                let along = dx * cos a + dy * sin a
                let across = dy * cos a - dx * sin a

                along >= start
                && along <= start + extent.Width
                && across >= -extent.Ascent
                && across <= extent.Descent)

    /// The element's bounding box, stroke included: `x0, y0, x1, y1`.
    let private boundsOf (extentOf: int -> string -> TextExtent) (scene: Scene) (item: Item) =
        let look = scene.Looks.[item.Look]
        let reach = reachOf look

        match item.Geometry with
        | Geometry.Rect(x, y, w, h, _, _) -> struct (x - reach, y - reach, x + max 0.0 w + reach, y + max 0.0 h + reach)
        | Geometry.Line(x1, y1, x2, y2) ->
            struct (min x1 x2 - reach, min y1 y2 - reach, max x1 x2 + reach, max y1 y2 + reach)
        | Geometry.Ellipse(cx, cy, rx, ry) ->
            struct (cx - rx - reach, cy - ry - reach, cx + max 0.0 rx + reach, cy + max 0.0 ry + reach)
        | Geometry.Path(_, runs) ->
            let mutable x0, y0 = infinity, infinity
            let mutable x1, y1 = -infinity, -infinity

            for run in runs do
                for i in 0 .. run.Xs.Length - 1 do
                    x0 <- min x0 run.Xs.[i]
                    x1 <- max x1 run.Xs.[i]
                    y0 <- min y0 run.Ys.[i]
                    y1 <- max y1 run.Ys.[i]

            struct (x0 - reach, y0 - reach, x1 + reach, y1 + reach)
        | Geometry.Text(x, y, text, degrees) ->
            let extent = extentOf item.Look text
            let start = textStart look extent.Width
            let a = degrees * System.Math.PI / 180.0
            let mutable x0, y0 = infinity, infinity
            let mutable x1, y1 = -infinity, -infinity

            for along in [| start; start + extent.Width |] do
                for across in [| -extent.Ascent; extent.Descent |] do
                    let cx = x + along * cos a - across * sin a
                    let cy = y + along * sin a + across * cos a
                    x0 <- min x0 cx
                    x1 <- max x1 cx
                    y0 <- min y0 cy
                    y1 <- max y1 cy

            struct (x0, y0, x1, y1)

    // ── The index ───────────────────────────────────────────────────────────

    /// The most cells one element is listed in. One that spans more (a gridline,
    /// an axis, a band) is kept in a list every query reads instead, so the index
    /// is never larger than this many entries an element.
    [<Literal>]
    let MaxCellsPerItem = 64

    /// The most cells the grid has for each element it indexes.
    [<Literal>]
    let MaxGridCellsPerItem = 4

    /// A uniform grid over the elements' bounding boxes. A cell is as wide and as
    /// tall as the MEAN box, so an ordinary mark falls in a few cells and an
    /// ordinary cell holds a few marks; both are then grown alike until the grid
    /// has no more than `MaxGridCellsPerItem` cells an element, which is what a
    /// drawing of tiny marks on a large canvas would otherwise pay for.
    type Index =
        private
            {
                Scene: Scene
                ExtentOf: int -> string -> TextExtent
                X0: float
                Y0: float
                CellWidth: float
                CellHeight: float
                Columns: int
                Rows: int
                /// Cell `c` lists `Entries.[Starts.[c] .. Starts.[c + 1] - 1]`,
                /// element indices in paint order.
                Starts: int[]
                Entries: int[]
                Wide: int[]
            }

    /// Index a scene. `extentOf` measures a text under a look, which is the one
    /// thing a drawing does not say about itself.
    let index (extentOf: int -> string -> TextExtent) (scene: Scene) : Index =
        let n = scene.Items.Length
        let bounds = scene.Items |> Array.map (boundsOf extentOf scene)

        // An empty path covers nothing and has no box.
        let boxed =
            bounds
            |> Array.map (fun (struct (x0, y0, x1, y1)) -> x1 >= x0 && y1 >= y0 && not (System.Double.IsInfinity x0))

        let mutable x0, y0 = infinity, infinity
        let mutable x1, y1 = -infinity, -infinity
        let mutable widths, heights = 0.0, 0.0
        let mutable count = 0

        for i in 0 .. n - 1 do
            if boxed.[i] then
                let struct (ax, ay, bx, by) = bounds.[i]
                x0 <- min x0 ax
                y0 <- min y0 ay
                x1 <- max x1 bx
                y1 <- max y1 by
                widths <- widths + (bx - ax)
                heights <- heights + (by - ay)
                count <- count + 1

        if count = 0 then
            { Scene = scene
              ExtentOf = extentOf
              X0 = 0.0
              Y0 = 0.0
              CellWidth = 1.0
              CellHeight = 1.0
              Columns = 0
              Rows = 0
              Starts = [| 0 |]
              Entries = [||]
              Wide = [||] }
        else
            let cells (extent: float) (cell: float) =
                if extent <= 0.0 || cell <= 0.0 then
                    1.0
                else
                    max 1.0 (ceil (extent / cell))

            let across = cells (x1 - x0) (widths / float count)
            let down = cells (y1 - y0) (heights / float count)
            let most = float (MaxGridCellsPerItem * count)

            let shrink =
                if across * down > most then
                    sqrt (most / (across * down))
                else
                    1.0

            let columns = max 1 (int (min most (across * shrink)))
            let rows = max 1 (int (min (most / float columns |> max 1.0) (down * shrink)))
            let cellWidth = if x1 > x0 then (x1 - x0) / float columns else 1.0
            let cellHeight = if y1 > y0 then (y1 - y0) / float rows else 1.0

            let clamp most v = max 0 (min most v)

            let columnOf x =
                clamp (columns - 1) (int (floor ((x - x0) / cellWidth)))

            let rowOf y =
                clamp (rows - 1) (int (floor ((y - y0) / cellHeight)))

            // Every element's cells, or none when it is on the wide list.
            let span i =
                let struct (ax, ay, bx, by) = bounds.[i]
                struct (columnOf ax, rowOf ay, columnOf bx, rowOf by)

            let isWide i =
                let struct (c0, r0, c1, r1) = span i
                (c1 - c0 + 1) * (r1 - r0 + 1) > MaxCellsPerItem

            let starts: int[] = Array.zeroCreate (columns * rows + 1)
            let wide = ResizeArray<int>()

            let visit (f: int -> int -> unit) =
                for i in 0 .. n - 1 do
                    if boxed.[i] && not (isWide i) then
                        let struct (c0, r0, c1, r1) = span i

                        for r in r0..r1 do
                            for c in c0..c1 do
                                f (r * columns + c) i

            for i in 0 .. n - 1 do
                if boxed.[i] && isWide i then
                    wide.Add i

            visit (fun cell _ -> starts.[cell + 1] <- starts.[cell + 1] + 1)

            for c in 1 .. columns * rows do
                starts.[c] <- starts.[c] + starts.[c - 1]

            let entries: int[] = Array.zeroCreate starts.[columns * rows]
            let next = Array.copy starts

            visit (fun cell i ->
                entries.[next.[cell]] <- i
                next.[cell] <- next.[cell] + 1)

            { Scene = scene
              ExtentOf = extentOf
              X0 = x0
              Y0 = y0
              CellWidth = cellWidth
              CellHeight = cellHeight
              Columns = columns
              Rows = rows
              Starts = starts
              Entries = entries
              Wide = wide.ToArray() }

    /// What the index holds: its cells, the entries in them, and the elements kept
    /// apart. A test bounds each.
    let cells (index: Index) : int = index.Columns * index.Rows

    let entries (index: Index) : int = index.Entries.Length
    let wide (index: Index) : int = index.Wide.Length

    /// The top-most element painted at a point, by its index in `Scene.Items`,
    /// and how many elements were tested to find it. The point's cell and the
    /// wide list are read together from the top of the paint order down, so the
    /// first that covers the point is the one a reader sees.
    let hitCounting (index: Index) (px: float) (py: float) : struct (int option * int) =
        let mutable tested = 0
        let mutable found = -1

        let column = int (floor ((px - index.X0) / index.CellWidth))
        let row = int (floor ((py - index.Y0) / index.CellHeight))

        // The far edge belongs to the last cell.
        let column =
            if
                column = index.Columns
                && px <= index.X0 + index.CellWidth * float index.Columns + 1e-9
            then
                column - 1
            else
                column

        let row =
            if row = index.Rows && py <= index.Y0 + index.CellHeight * float index.Rows + 1e-9 then
                row - 1
            else
                row

        let inside = column >= 0 && row >= 0 && column < index.Columns && row < index.Rows

        let first =
            if inside then
                index.Starts.[row * index.Columns + column]
            else
                0

        let mutable a =
            if inside then
                index.Starts.[row * index.Columns + column + 1] - 1
            else
                -1

        let mutable b = index.Wide.Length - 1

        while found < 0 && (a >= first || b >= 0) do
            let fromCell = if a >= first then index.Entries.[a] else -1
            let fromWide = if b >= 0 then index.Wide.[b] else -1

            let candidate =
                if fromCell > fromWide then
                    a <- a - 1
                    fromCell
                else
                    b <- b - 1
                    fromWide

            tested <- tested + 1

            if covers index.ExtentOf index.Scene index.Scene.Items.[candidate] px py then
                found <- candidate

        struct ((if found < 0 then None else Some found), tested)

    /// The top-most element painted at a point.
    let hit (index: Index) (px: float) (py: float) : Item option =
        match hitCounting index px py with
        | struct (Some i, _) -> Some index.Scene.Items.[i]
        | _ -> None

    // ── The viewport ────────────────────────────────────────────────────────

    /// How user space maps to a surface: uniform, centred, the whole view box
    /// inside it, as an `<svg>` with no `preserveAspectRatio` maps.
    type Fit =
        { Scale: float
          OffsetX: float
          OffsetY: float }

    let fit (viewBox: ViewBox) (width: float) (height: float) : Fit option =
        if viewBox.Width > 0.0 && viewBox.Height > 0.0 && width > 0.0 && height > 0.0 then
            let scale = min (width / viewBox.Width) (height / viewBox.Height)

            Some
                { Scale = scale
                  OffsetX = (width - viewBox.Width * scale) / 2.0 - viewBox.MinX * scale
                  OffsetY = (height - viewBox.Height * scale) / 2.0 - viewBox.MinY * scale }
        else
            None

    /// The longest side, and the most pixels, a painted surface is given: past
    /// either, browsers hand back a canvas that draws nothing.
    [<Literal>]
    let MaxSide = 16384.0

    [<Literal>]
    let MaxPixels = 16777216.0

    /// The backing size for a box of CSS pixels at a pixel density, within the
    /// two limits above.
    let backing (width: float) (height: float) (density: float) : struct (int * int) =
        let w, h = width * density, height * density

        let shrink = min 1.0 (min (MaxSide / max w h) (sqrt (MaxPixels / max 1.0 (w * h))))

        struct (max 1 (int (round (w * shrink))), max 1 (int (round (h * shrink))))

/// A drawing painted on a `<canvas>`, and the component that holds it.
[<RequireQualifiedAccess>]
module internal DrawingCanvas =

    open Fable.Core
    open Fable.Core.JsInterop
    open Browser.Types
    open Fuaran.UI.Renderer.ReactBinding

    // ── The paint, as the browser resolves it ───────────────────────────────

    /// One look as computed style answers it. A paint of `""` is not drawn.
    type private Resolved =
        { Hidden: bool
          Fill: string
          Stroke: string
          FillAlpha: float
          StrokeAlpha: float
          StrokeWidth: float
          Dash: float[]
          DashOffset: float
          Cap: string
          Join: string
          MiterLimit: float
          Font: string
          FontSize: float
          LetterSpacing: string
          Direction: string
          Align: string }

    [<Emit("window.getComputedStyle($0)")>]
    let private computedStyle (element: Element) : obj = jsNative

    [<Emit("($0.getPropertyValue($1) || '')")>]
    let private property (style: obj) (name: string) : string = jsNative

    /// A CSS number, or a length in pixels; `whenAbsent` for anything else.
    [<Emit("(Number.isFinite(parseFloat($0)) ? parseFloat($0) : $1)")>]
    let private number (value: string) (whenAbsent: float) : float = jsNative

    /// The attributes the element of a look carries.
    let private attributesOf
        (fill: string option)
        (stroke: string option)
        (strokeWidth: float option)
        (strokeDash: float list option)
        (opacity: float option)
        (anchor: string option)
        (family: string option)
        (size: float option)
        (weight: string option)
        : (string * string) list =
        let some name value =
            value |> Option.map (fun v -> name, v) |> Option.toList

        some "fill" fill
        @ some "stroke" stroke
        @ some "stroke-width" (Option.map DrawingSvg.formatNum strokeWidth)
        @ some "stroke-dasharray" (Option.map DrawingSvg.dashText strokeDash)
        @ some "opacity" (Option.map DrawingSvg.formatNum opacity)
        @ some "text-anchor" anchor
        @ some "font-family" family
        @ some "font-size" (size |> Option.map (fun n -> DrawingSvg.formatNum n + "px"))
        @ some "font-weight" weight

    /// Properties a host's stylesheet may set on a drawing's elements that change
    /// how one is composited, with the value that changes nothing.
    let private untouched =
        [ "filter", "none"
          "mix-blend-mode", "normal"
          "clip-path", "none"
          "mask-image", "none"
          "transform", "none" ]

    let private resolveLook (look: DrawingScene.Look) (element: Element) : Resolved option =
        let style = computedStyle element

        let or' (whenAbsent: string) (value: string) =
            if value = "" then whenAbsent else value

        // `currentColor` is resolved by most browsers and left as written by the rest.
        let paint (name: string) (written: string option) (initial: string) : string =
            let value = property style name |> or' (Option.defaultValue initial written)

            if value.ToLowerInvariant() = "currentcolor" then
                property style "color" |> or' "#000"
            elif value = "none" then
                ""
            else
                value

        // A line has no inside: the fill it inherits paints nothing.
        let fill =
            if look.Element = "line" then
                ""
            else
                paint "fill" look.Fill "#000"

        let stroke = paint "stroke" look.Stroke "none"

        let opacity =
            number (property style "opacity") (Option.defaultValue 1.0 look.Opacity)

        let foreign =
            untouched
            |> List.exists (fun (name, neutral) -> property style name |> or' neutral <> neutral)

        if
            foreign
            || fill.Contains "url("
            || stroke.Contains "url("
            || (opacity < 1.0 && fill <> "" && stroke <> "")
        then
            None
        else
            let size =
                number (property style "font-size") (Option.defaultValue 16.0 look.FontSize)

            let dash =
                (property style "stroke-dasharray").Split([| ','; ' ' |])
                |> Array.map (fun part -> number part -1.0)
                |> Array.filter (fun length -> length >= 0.0)

            Some
                { Hidden =
                    property style "display" = "none"
                    || property style "visibility" |> or' "visible" <> "visible"
                  Fill = fill
                  Stroke = stroke
                  FillAlpha = opacity * number (property style "fill-opacity") 1.0
                  StrokeAlpha = opacity * number (property style "stroke-opacity") 1.0
                  StrokeWidth = number (property style "stroke-width") (Option.defaultValue 1.0 look.StrokeWidth)
                  Dash = (if Array.sum dash > 0.0 then dash else [||])
                  DashOffset = number (property style "stroke-dashoffset") 0.0
                  Cap = property style "stroke-linecap" |> or' (if look.Round then "round" else "butt")
                  Join =
                    property style "stroke-linejoin"
                    |> or' (if look.Round then "round" else "miter")
                  MiterLimit = number (property style "stroke-miterlimit") 4.0
                  Font =
                    String.concat
                        " "
                        [ property style "font-style" |> or' "normal"
                          property style "font-weight" |> or' (Option.defaultValue "400" look.FontWeight)
                          DrawingSvg.formatNum size + "px"
                          property style "font-family"
                          |> or' (Option.defaultValue "sans-serif" look.FontFamily) ]
                  FontSize = size
                  LetterSpacing = property style "letter-spacing" |> or' "normal"
                  Direction = property style "direction" |> or' "ltr"
                  Align =
                    (match
                        property style "text-anchor"
                        |> or' (Option.defaultValue "start" look.TextAnchor)
                     with
                     | "middle" -> "center"
                     | "end" -> "end"
                     | _ -> "start") }

    [<Emit("$0.style.setProperty($1, $2)")>]
    let private setStyle (element: Element) (name: string) (value: string) : unit = jsNative

    /// Every look as it would be painted here, read off a hidden `<svg>` holding
    /// one element of each. The elements carry the same classes and attributes a
    /// drawn chart's do, in the same place in the page, so a token, a
    /// `currentColor`, a font and a host's own rule resolve as they would there.
    /// `None` when one is styled in a way a canvas does not reproduce.
    let private resolve (canvas: HTMLElement) (scene: DrawingScene.Scene) : Resolved[] option =
        let document = Browser.Dom.document
        let ns = "http://www.w3.org/2000/svg"
        let probe = document.createElementNS (ns, "svg")

        let write (element: Element) attributes =
            for name, value in attributes do
                element.setAttribute (name, value)

        write
            probe
            ([ "class", DrawingScene.classOf ""
               "aria-hidden", "true"
               "width", "0"
               "height", "0" ]
             @ attributesOf
                 scene.Root.Fill
                 scene.Root.Stroke
                 scene.Root.StrokeWidth
                 scene.Root.StrokeDash
                 None
                 scene.Root.TextAnchor
                 scene.Root.FontFamily
                 scene.Root.FontSize
                 scene.Root.FontWeight)

        // Through the style object, which a strict style policy permits.
        setStyle probe "position" "absolute"
        setStyle probe "width" "0"
        setStyle probe "height" "0"

        let elements =
            scene.Looks
            |> Array.map (fun look ->
                let element = document.createElementNS (ns, look.Element)

                write
                    element
                    ([ "class", DrawingScene.classOf look.Element ]
                     @ (if look.Round then
                            [ "stroke-linejoin", "round"; "stroke-linecap", "round" ]
                        else
                            [])
                     @ attributesOf
                         look.Fill
                         look.Stroke
                         look.StrokeWidth
                         look.StrokeDash
                         look.Opacity
                         look.TextAnchor
                         look.FontFamily
                         look.FontSize
                         look.FontWeight)

                probe.appendChild element |> ignore
                element)

        canvas.parentElement.appendChild probe |> ignore

        try
            let resolved = Array.map2 resolveLook scene.Looks elements

            if Array.forall Option.isSome resolved then
                Some(Array.choose id resolved)
            else
                None
        finally
            probe.remove ()

    // ── Painting ────────────────────────────────────────────────────────────

    /// Whether a context takes a colour. A value it does not know leaves the
    /// property as it was, so it is set over two different ones.
    [<Emit("""(function(ctx, colour){
  ctx.fillStyle = '#010203'; ctx.fillStyle = colour; var first = ctx.fillStyle;
  ctx.fillStyle = '#030201'; ctx.fillStyle = colour;
  return first === ctx.fillStyle;
})($0, $1)""")>]
    let private takesColour (ctx: obj) (colour: string) : bool = jsNative

    /// Set a text property only where the browser has it.
    [<Emit("if ($1 in $0) { $0[$1] = $2; }")>]
    let private setWhereKnown (ctx: obj) (name: string) (value: string) : unit = jsNative

    let private setFont (ctx: obj) (look: Resolved) : unit =
        ctx?font <- look.Font

        setWhereKnown
            ctx
            "letterSpacing"
            (if look.LetterSpacing = "normal" then
                 "0px"
             else
                 look.LetterSpacing)

        setWhereKnown ctx "direction" look.Direction

    let private twoPi = 2.0 * System.Math.PI

    /// Trace a path's outline. A run whose points all coincide has no direction,
    /// and a canvas draws nothing of it; SVG caps it round, so it is traced as a
    /// line too short to see and capped by the stroke.
    let private tracePath (ctx: obj) (commands: CurveCommand list) (runs: DrawingScene.SubPath[]) : unit =
        match commands with
        | [] ->
            for run in runs do
                for i in 0 .. run.Xs.Length - 1 do
                    if i = 0 then
                        ctx?moveTo (run.Xs.[0], run.Ys.[0])
                    else
                        ctx?lineTo (run.Xs.[i], run.Ys.[i])

                if run.Closed && run.Xs.Length > 0 then
                    ctx?closePath ()
        | _ ->
            for command in commands do
                match command with
                | CurveCommand.MoveTo p -> ctx?moveTo (p.X, p.Y)
                | CurveCommand.LineTo p -> ctx?lineTo (p.X, p.Y)
                | CurveCommand.CubicTo(a, b, e) -> ctx?bezierCurveTo (a.X, a.Y, b.X, b.Y, e.X, e.Y)
                | CurveCommand.QuadraticTo(c, e) -> ctx?quadraticCurveTo (c.X, c.Y, e.X, e.Y)
                | CurveCommand.Close -> ctx?closePath ()

        for run in runs do
            let n = run.Xs.Length

            if
                (n > 1 || (n = 1 && run.Closed))
                && Array.forall (fun x -> x = run.Xs.[0]) run.Xs
                && Array.forall (fun y -> y = run.Ys.[0]) run.Ys
            then
                ctx?moveTo (run.Xs.[0], run.Ys.[0])
                ctx?lineTo (run.Xs.[0] + 1e-4, run.Ys.[0])

    let private traceRect (ctx: obj) x y w h rx ry : unit =
        if rx <= 0.0 || ry <= 0.0 then
            ctx?rect (x, y, w, h)
        else
            let quarter = System.Math.PI / 2.0
            ctx?moveTo (x + rx, y)
            ctx?lineTo (x + w - rx, y)
            ctx?ellipse (x + w - rx, y + ry, rx, ry, 0.0, -quarter, 0.0)
            ctx?lineTo (x + w, y + h - ry)
            ctx?ellipse (x + w - rx, y + h - ry, rx, ry, 0.0, 0.0, quarter)
            ctx?lineTo (x + rx, y + h)
            ctx?ellipse (x + rx, y + h - ry, rx, ry, 0.0, quarter, 2.0 * quarter)
            ctx?lineTo (x, y + ry)
            ctx?ellipse (x + rx, y + ry, rx, ry, 0.0, 2.0 * quarter, 3.0 * quarter)
            ctx?closePath ()

    /// Paint the scene over a cleared surface of `width` by `height` pixels.
    let private paint (ctx: obj) (scene: DrawingScene.Scene) (looks: Resolved[]) (width: int) (height: int) : unit =
        ctx?setTransform (1.0, 0.0, 0.0, 1.0, 0.0, 0.0)
        ctx?clearRect (0, 0, width, height)

        match DrawingScene.fit scene.ViewBox (float width) (float height) with
        | None -> ()
        | Some fit ->
            ctx?setTransform (fit.Scale, 0.0, 0.0, fit.Scale, fit.OffsetX, fit.OffsetY)
            ctx?textBaseline <- "alphabetic"
            let mutable current = -1

            for item in scene.Items do
                let look = looks.[item.Look]

                if not look.Hidden then
                    if item.Look <> current then
                        current <- item.Look
                        ctx?fillStyle <- (if look.Fill = "" then "#000" else look.Fill)
                        ctx?strokeStyle <- (if look.Stroke = "" then "#000" else look.Stroke)
                        ctx?lineWidth <- (if look.StrokeWidth > 0.0 then look.StrokeWidth else 1.0)
                        ctx?lineCap <- look.Cap
                        ctx?lineJoin <- look.Join
                        ctx?miterLimit <- look.MiterLimit
                        ctx?setLineDash look.Dash
                        ctx?lineDashOffset <- look.DashOffset

                    let fills = look.Fill <> ""
                    let strokes = look.Stroke <> "" && look.StrokeWidth > 0.0

                    let shape () =
                        if fills then
                            ctx?globalAlpha <- look.FillAlpha
                            ctx?fill ()

                        if strokes then
                            ctx?globalAlpha <- look.StrokeAlpha
                            ctx?stroke ()

                    match item.Geometry with
                    | DrawingScene.Geometry.Rect(x, y, w, h, rx, ry) ->
                        // SVG renders no rectangle with a side of zero or less.
                        if w > 0.0 && h > 0.0 then
                            ctx?beginPath ()
                            traceRect ctx x y w h rx ry
                            shape ()
                    | DrawingScene.Geometry.Line(x1, y1, x2, y2) ->
                        ctx?beginPath ()
                        ctx?moveTo (x1, y1)
                        ctx?lineTo (x2, y2)
                        shape ()
                    | DrawingScene.Geometry.Ellipse(cx, cy, rx, ry) ->
                        if rx > 0.0 && ry > 0.0 then
                            ctx?beginPath ()
                            ctx?ellipse (cx, cy, rx, ry, 0.0, 0.0, twoPi)
                            shape ()
                    | DrawingScene.Geometry.Path(commands, runs) ->
                        ctx?beginPath ()
                        tracePath ctx commands runs
                        shape ()
                    | DrawingScene.Geometry.Text(x, y, text, degrees) ->
                        if text <> "" then
                            ctx?save ()
                            setFont ctx look
                            ctx?textAlign <- look.Align
                            ctx?translate (x, y)

                            if degrees <> 0.0 then
                                ctx?rotate (degrees * System.Math.PI / 180.0)

                            if fills then
                                ctx?globalAlpha <- look.FillAlpha
                                ctx?fillText (text, 0.0, 0.0)

                            if strokes then
                                ctx?globalAlpha <- look.StrokeAlpha
                                ctx?strokeText (text, 0.0, 0.0)

                            ctx?restore ()

    // ── The surface ─────────────────────────────────────────────────────────

    /// How many times the screen's density a chart is painted at while the page
    /// is printed: a printer has more to show than the screen has.
    [<Literal>]
    let private PrintDensity = 4.0

    [<Emit("(typeof $0.getContext === 'function' ? $0.getContext('2d') : null)")>]
    let private context2d (canvas: HTMLElement) : obj = jsNative

    [<Emit("(typeof ResizeObserver !== 'undefined')")>]
    let private canObserveSize () : bool = jsNative

    [<Emit("new ResizeObserver((entries) => { const box = entries[entries.length - 1].contentRect; $0([box.width, box.height]); })")>]
    let private resizeObserver (onSize: float[] -> unit) : obj = jsNative

    [<Emit("(typeof MutationObserver === 'undefined' ? null : new MutationObserver(() => $0()))")>]
    let private mutationObserver (onChange: unit -> unit) : obj = jsNative

    [<Emit("(window.devicePixelRatio || 1)")>]
    let private pixelRatio () : float = jsNative

    [<Emit("(typeof window.matchMedia === 'function' ? window.matchMedia($0) : null)")>]
    let private mediaQuery (query: string) : obj = jsNative

    [<Emit("(document.fonts || null)")>]
    let private fontSet () : obj = jsNative

    [<Emit("$0.contains($1)")>]
    let private contains (outer: obj) (inner: obj) : bool = jsNative

    [<Emit("({ attributes: true })")>]
    let private attributesOnly () : obj = jsNative

    [<Emit("({ attributes: true, childList: true, characterData: true, subtree: true })")>]
    let private everything () : obj = jsNative

    /// A canvas with a drawing on it: what is under a point on the screen, and
    /// how to let go of everything it holds.
    type private Surface =
        { ItemAt: float -> float -> DrawingScene.Item option
          Dispose: unit -> unit }

    /// Paint `scene` on `canvas` and keep it painted: on a new size, a new pixel
    /// density, a theme change, a font arriving, and at a printer's density for a
    /// print. `refuse` is called when the drawing cannot be painted here.
    let private attach (canvas: HTMLElement) (scene: DrawingScene.Scene) (refuse: unit -> unit) : Surface option =
        let ctx = context2d canvas
        let cleanups = ResizeArray<unit -> unit>()

        let listen (target: obj) (event: string) (handler: obj -> unit) (capture: bool) : unit =
            if not (isNull target) then
                // One function value for both calls: a listener is removed by identity.
                let handler: obj = emitJsExpr handler "((ev) => $0(ev))"
                target?addEventListener (event, handler, capture)
                cleanups.Add(fun () -> target?removeEventListener (event, handler, capture))

        let mutable looks: Resolved[] = [||]
        let mutable index: DrawingScene.Index option = None
        let mutable width = 0.0
        let mutable height = 0.0
        let mutable density = 1.0
        let mutable frame = 0
        let mutable live = true

        if isNull ctx || not (canObserveSize ()) then
            refuse ()
            None
        else
            let paintNow () =
                if live && width > 0.0 && height > 0.0 then
                    let struct (w, h) = DrawingScene.backing width height (pixelRatio () * density)

                    // Assigning a size clears the surface even when it is the same.
                    if canvas?width <> w then
                        canvas?width <- w

                    if canvas?height <> h then
                        canvas?height <- h

                    paint ctx scene looks w h

            /// Read the looks again; whether they changed, or `None` when one
            /// cannot be painted.
            let read () : bool option =
                match resolve canvas scene with
                | Some now when
                    now
                    |> Array.forall (fun look ->
                        (look.Fill = "" || takesColour ctx look.Fill)
                        && (look.Stroke = "" || takesColour ctx look.Stroke))
                    ->
                    let changed = now <> looks
                    looks <- now

                    if changed then
                        // Text is measured in the font it is drawn in.
                        index <- None

                    Some changed
                | _ -> None

            let refresh () =
                if live then
                    match read () with
                    | None -> refuse ()
                    | Some true -> paintNow ()
                    | Some false -> ()

            let schedule (_: obj) =
                if live && frame = 0 then
                    frame <-
                        int (
                            Browser.Dom.window.requestAnimationFrame (fun _ ->
                                frame <- 0
                                refresh ())
                        )

            let dispose () =
                live <- false

                if frame <> 0 then
                    Browser.Dom.window.cancelAnimationFrame (float frame)
                    frame <- 0

                for cleanup in cleanups do
                    cleanup ()

                cleanups.Clear()

            match read () with
            | None ->
                refuse ()
                None
            | Some _ ->
                let box = canvas.getBoundingClientRect ()
                width <- box.width
                height <- box.height
                paintNow ()

                let sizes =
                    resizeObserver (fun size ->
                        if size.[0] <> width || size.[1] <> height then
                            width <- size.[0]
                            height <- size.[1]
                            paintNow ())

                sizes?observe canvas
                cleanups.Add(fun () -> sizes?disconnect ())

                // A theme is a class, an attribute or a style on something above
                // the chart, or a stylesheet arriving. None of them says so.
                let theme = mutationObserver (fun () -> schedule null)

                if not (isNull theme) then
                    let mutable above = canvas.parentElement

                    while not (isNull above) do
                        theme?observe (above, attributesOnly ())
                        above <- above.parentElement

                    theme?observe (Browser.Dom.document?head, everything ())
                    cleanups.Add(fun () -> theme?disconnect ())

                listen Browser.Dom.document?head "load" schedule true

                // A theme that fades in ends on a colour no attribute names.
                listen
                    Browser.Dom.document
                    "transitionend"
                    (fun ev ->
                        if contains ev?target canvas then
                            schedule ev)
                    true

                for query in
                    [ "(prefers-color-scheme: dark)"
                      "(prefers-contrast: more)"
                      "(forced-colors: active)" ] do
                    listen (mediaQuery query) "change" schedule false

                // A font arriving changes no computed style, so it repaints outright.
                listen
                    (fontSet ())
                    "loadingdone"
                    (fun _ ->
                        index <- None
                        paintNow ())
                    false

                // A query for the density there is fires once it is not that, so
                // each change asks again. The last query's listener is the one held.
                let mutable stopWatching = ignore

                let rec watchDensity () =
                    let query =
                        mediaQuery ("(resolution: " + DrawingSvg.formatNum (pixelRatio ()) + "dppx)")

                    if not (isNull query) then
                        let handler: obj =
                            emitJsExpr
                                (fun () ->
                                    stopWatching ()
                                    paintNow ()
                                    watchDensity ())
                                "(() => $0())"

                        query?addEventListener ("change", handler)
                        stopWatching <- fun () -> query?removeEventListener ("change", handler)

                watchDensity ()
                cleanups.Add(fun () -> stopWatching ())

                let printing (at: float) (_: obj) =
                    density <- at
                    paintNow ()

                listen Browser.Dom.window "beforeprint" (printing PrintDensity) false
                listen Browser.Dom.window "afterprint" (printing 1.0) false

                let extentOf (look: int) (text: string) : DrawingScene.TextExtent =
                    let look = looks.[look]
                    setFont ctx look
                    let measured = ctx?measureText text

                    let known (value: obj) (whenAbsent: float) : float =
                        if isNull value then whenAbsent else unbox<float> value

                    { Width = known measured?width 0.0
                      Ascent = known measured?fontBoundingBoxAscent (0.8 * look.FontSize)
                      Descent = known measured?fontBoundingBoxDescent (0.2 * look.FontSize) }

                Some
                    { ItemAt =
                        fun clientX clientY ->
                            let box = canvas.getBoundingClientRect ()

                            match DrawingScene.fit scene.ViewBox box.width box.height with
                            | None -> None
                            | Some fit ->
                                // Built on the first question, so a chart nobody
                                // points at never pays for it.
                                let built =
                                    match index with
                                    | Some built -> built
                                    | None ->
                                        let built = DrawingScene.index extentOf scene
                                        index <- Some built
                                        built

                                DrawingScene.hit
                                    built
                                    ((clientX - box.left - fit.OffsetX) / fit.Scale)
                                    ((clientY - box.top - fit.OffsetY) / fit.Scale)
                      Dispose = dispose }

    // ── The component ───────────────────────────────────────────────────────

    [<Import("useSyncExternalStore", "react")>]
    let private useSyncExternalStore (subscribe: obj, client: obj, server: obj) : bool = jsNative

    [<Emit("(() => () => {})")>]
    let private neverChanges () : obj = jsNative

    [<Emit("(() => $0)")>]
    let private always (value: bool) : obj = jsNative

    /// Whether a chart may be on a canvas. It may not in a server or string
    /// render, nor in the first render over a server's markup, which is the
    /// `<svg>`; nor is a drawing this page has once failed to paint. The refusal
    /// is of the DRAWING, not its scene: one with a bound text is read to a new
    /// scene on every render, and would be tried and refused without end.
    type Availability =
        { Mounted: bool
          Refused: DrawingSpec option
          Refuse: DrawingSpec -> unit }

        member this.CanPaint(drawing: DrawingSpec) : bool =
            this.Mounted
            && (match this.Refused with
                | Some refused -> not (obj.ReferenceEquals(refused, drawing))
                | None -> true)

        /// No page to paint on.
        static member none: Availability =
            { Mounted = false
              Refused = None
              Refuse = ignore }

    /// The hook a chart's component calls; a refusal redraws it.
    let useAvailability () : Availability =
        let refused, setRefused = React.useStateWithUpdater (None: DrawingSpec option)

        { Mounted = useSyncExternalStore (neverChanges (), always true, always false)
          Refused = refused
          Refuse = fun drawing -> setRefused (fun _ -> Some drawing) }

    type Props =
        {| scene: DrawingScene.Scene
           refuse: unit -> unit
           hostRef: IRefValue<HTMLElement option> option
           detailsId: string option
           pick: string -> unit |}

    /// The chart on its canvas.
    let private view (props: Props) : RenderedElement =
        let canvasRef = React.useElementRef ()
        let surface = React.useRef (None: Surface option)

        React.useLayoutEffect (
            (fun () ->
                match canvasRef.current with
                | Some canvas ->
                    let attached = attach canvas props.scene props.refuse
                    surface.current <- attached

                    fun () ->
                        surface.current <- None
                        attached |> Option.iter (fun s -> s.Dispose())
                | None -> (fun () -> ())),
            [| box props.scene |]
        )

        let itemAt (ev: MouseEvent) =
            surface.current |> Option.bind (fun s -> s.ItemAt ev.clientX ev.clientY)

        // The native tooltip the `<svg>`'s `<title>` elements give, moved
        // with the pointer: the element's text, else the drawing's title.
        let showTip (ev: MouseEvent) =
            match canvasRef.current with
            | None -> ()
            | Some canvas ->
                let tip =
                    itemAt ev
                    |> Option.map (fun item -> item.Tip)
                    |> Option.defaultValue props.scene.Title

                if canvas.title <> tip then
                    canvas.title <- tip

        Html.div
            [ match props.hostRef with
              | Some r -> prop.ref r
              | None -> ()
              prop.children
                  [ ReactInterop.createElement
                        "canvas"
                        [ prop.ref canvasRef
                          prop.className (DrawingScene.classOf "")
                          prop.role "img"
                          match props.detailsId with
                          | Some id -> prop.custom ("aria-details", id)
                          | None -> ()
                          match props.scene.Name with
                          | Some name -> prop.custom ("aria-label", name)
                          | None -> ()
                          prop.custom ("data-fuaran-surface", "canvas")
                          prop.style
                              [ style.width (length.percent 100)
                                // The `<svg>`'s size: its container's width,
                                // at the view box's proportion.
                                style.custom (
                                    "aspectRatio",
                                    DrawingSvg.formatNum props.scene.ViewBox.Width
                                    + " / "
                                    + DrawingSvg.formatNum props.scene.ViewBox.Height
                                ) ]
                          prop.onClick (fun ev ->
                              match itemAt ev with
                              | Some item when item.MarkId <> "" -> props.pick item.MarkId
                              | _ -> ())
                          prop.custom ("onMouseMove", showTip)
                          prop.onMouseLeave (fun _ ->
                              canvasRef.current |> Option.iter (fun canvas -> canvas.removeAttribute "title")) ] ] ]

    /// A chart's drawing on a canvas, by `Props`.
    let render (props: Props) : RenderedElement =
        ReactInterop.createComponent (box view) (box props)
