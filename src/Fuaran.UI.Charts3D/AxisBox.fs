namespace Fuaran.UI.Charts3D

open System
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Drawing3D

/// One axis of the box: what it is of, the range it covers, and its ticks with their words.
type internal Axis =
    { Title: string
      Low: float
      High: float
      Ticks: (float * string) list }

/// The box the data stands in, and how it is seen.
///
/// THE AXES. `Fuaran.UI.Drawing3D` has `+X` to the right, `+Y` up and `+Z` toward the viewer.
/// Data's first axis runs to the right, its second away from the viewer and its third up, so
/// data `(x, y, z)` stands at world `(x, z, -y)`: a right-handed frame stays right-handed.
/// `AxisBox.place` is the one place that says so.
type internal AxisBox =
    {
        X: Axis
        Y: Axis
        Up: Axis
        /// Half the box's length along each of the world's axes.
        Half: Vec3
    }

/// A box as one camera sees it.
type internal View =
    {
        Camera: Camera3D
        /// The part of the canvas the box is drawn in.
        Plot: ChartGeometry.Box
        Eye: Vec3
    }

[<RequireQualifiedAccess>]
module internal AxisBox =
    /// How far the box's corners are from its middle, whatever its shape: a box turns inside one
    /// sphere, so it is one size on the canvas however it is seen.
    [<Literal>]
    let private Reach = 1.58

    /// How far off the eye is: always outside the box, so that a wall it sees from behind is
    /// behind everything in the box.
    [<Literal>]
    let private EyeDistance = 7.0

    /// The canvas's height, in degrees seen from the eye: the sphere, and room for words.
    [<Literal>]
    let private Field = 34.0

    /// How much larger than that a box is drawn where it is seen low enough to leave the room.
    [<Literal>]
    let private Closer = 1.25

    /// How far above or below the floor a view may go. Short of a pole, where a turn round the
    /// upright axis would no longer turn anything.
    [<Literal>]
    let MaxPitch = 1.3

    /// A box whose sides are `x`, `y` and `up` by `up`, in any unit.
    let sides (x: float) (y: float) (up: float) : Vec3 =
        let long = sqrt (x * x + y * y + up * up)
        Vec3.create (x / long * Reach) (up / long * Reach) (y / long * Reach)

    /// Where a number stands along an axis, from -1 to 1.
    let private along (axis: Axis) (v: float) : float =
        (v - axis.Low) / (axis.High - axis.Low) * 2.0 - 1.0

    /// Where data stands in the world.
    let place (box: AxisBox) (x: float) (y: float) (z: float) : Vec3 =
        Vec3.create (box.Half.X * along box.X x) (box.Half.Y * along box.Up z) (-box.Half.Z * along box.Y y)

    let view (box: AxisBox) (plot: ChartGeometry.Box) (yaw: float) (pitch: float) : View =
        let pitch =
            if Limits.isFinite pitch then
                max -MaxPitch (min MaxPitch pitch)
            else
                0.5

        // How far the box reaches up and down the canvas is a matter of the pitch alone, so a
        // turn round the upright axis never changes its size.
        // Its nearest corner is what reaches furthest.
        let reach =
            let floor = sqrt (box.Half.X * box.Half.X + box.Half.Z * box.Half.Z)
            let up, along = cos pitch, sin (abs pitch)

            (box.Half.Y * up + floor * along)
            / (1.0 - (floor * up - box.Half.Y * along) / EyeDistance)

        let camera =
            Camera3D.defaults
            |> Camera3D.withDistance EyeDistance
            |> Camera3D.withProjection (ProjectionMode.Perspective Field)
            |> Camera3D.applyManipulationState (CameraState.fromValues yaw pitch 0.0 0.0 (min Closer (Reach / reach)))

        let eye = Camera3D.eyePosition camera
        // Every choice below asks which side of something the eye is, and must be answered the
        // same way by two hosts whose sines differ in their last bit.
        let steady (v: float) = floor (v * 1e6 + 0.5) / 1e6

        { Camera = camera
          Plot = plot
          Eye = Vec3.create (steady eye.X) (steady eye.Y) (steady eye.Z) }

    /// Where a place in the world is on the canvas, and how far off it is.
    let onCanvas (view: View) (at: Vec3) : DrawPoint * float =
        let canvas: ViewBox =
            { MinX = view.Plot.X0
              MinY = view.Plot.Y0
              Width = view.Plot.Width
              Height = view.Plot.Height }

        match Project.projectPointRaw view.Camera canvas at with
        | Some seen ->
            { X = Charts.Parts.round2 seen.Screen.X
              Y = Charts.Parts.round2 seen.Screen.Y },
            seen.Depth
        // Nothing in the box is behind the eye, which stands outside it.
        | None -> { X = 0.0; Y = 0.0 }, 0.0

    // The world's three axes by number, so that the walls and the edges are the same rule
    // three times over: 0 is X, 1 is Y (up) and 2 is Z.
    let private part (axis: int) (v: Vec3) : float =
        match axis with
        | 0 -> v.X
        | 1 -> v.Y
        | _ -> v.Z

    let private corner (box: AxisBox) (s0: float) (s1: float) (s2: float) : Vec3 =
        Vec3.create (s0 * box.Half.X) (s1 * box.Half.Y) (s2 * box.Half.Z)

    /// Whether the wall at the `side` end of an axis is seen from inside the box.
    let private isBack (box: AxisBox) (view: View) (axis: int) (side: float) : bool =
        side * part axis view.Eye < part axis box.Half

    /// The end of an axis whose wall is drawn: the one the eye is further from, which is always
    /// seen from inside the box and so is behind everything in it.
    let private wall (view: View) (axis: int) : float =
        if part axis view.Eye >= 0.0 then -1.0 else 1.0

    /// The two axes that are not `axis`.
    let private others (axis: int) : int * int =
        match axis with
        | 0 -> 1, 2
        | 1 -> 0, 2
        | _ -> 0, 1

    /// The place at `t` (-1 to 1) of `axis`, `sb` and `sc` of the way along the other two.
    let private at (box: AxisBox) (axis: int) (t: float) (sb: float) (sc: float) : Vec3 =
        match axis with
        | 0 -> corner box t sb sc
        | 1 -> corner box sb t sc
        | _ -> corner box sb sc t

    let private axisOf (box: AxisBox) (axis: int) : Axis =
        match axis with
        | 0 -> box.X
        | 1 -> box.Up
        | _ -> box.Y

    /// An axis's ticks, each by how far along the world's axis it is.
    let private ticksOf (box: AxisBox) (axis: int) : (float * string) list =
        let own = axisOf box axis
        let sign = if axis = 2 then -1.0 else 1.0
        own.Ticks |> List.map (fun (v, words) -> sign * along own v, words)

    let lines (view: View) (ends: (Vec3 * Vec3) list) (style: DrawStyle) : Shape list =
        if ends.IsEmpty then
            []
        else
            [ Shape.Curve(
                  ends
                  |> List.collect (fun (a, b) ->
                      [ CurveCommand.MoveTo(fst (onCanvas view a))
                        CurveCommand.LineTo(fst (onCanvas view b)) ]),
                  style
              ) ]

    /// The three walls behind the data, each ruled at the ticks of its two axes. They are drawn
    /// before the data, and are behind it from every side.
    let walls (style: Charts.ChartStyle) (box: AxisBox) (view: View) : Shape list =
        let ruled =
            [ for axis in 0..2 do
                  let b, c = others axis
                  // The lines across one axis's ticks lie on the walls of the other two.
                  for t, _ in ticksOf box axis do
                      if abs t < 0.999 then
                          yield at box axis t (wall view b) -1.0, at box axis t (wall view b) 1.0
                          yield at box axis t -1.0 (wall view c), at box axis t 1.0 (wall view c) ]

        let framed =
            [ for axis in 0..2 do
                  let b, c = others axis

                  for sb in [ -1.0; 1.0 ] do
                      for sc in [ -1.0; 1.0 ] do
                          if sb = wall view b || sc = wall view c then
                              yield at box axis -1.0 sb sc, at box axis 1.0 sb sc ]

        lines view ruled (Charts.Parts.line style style.GridOpacity style.GridStrokeWidth)
        @ lines view framed (Charts.Parts.line style (style.AxisOpacity * 0.5) style.AxisStrokeWidth)

    /// The gap between an edge of the box and the words beside it.
    [<Literal>]
    let private Gap = 7.0

    /// An edge of the box as it is seen, and which way is out of the box from it.
    [<NoComparison>]
    type private Edge =
        { Axis: int
          Sides: float * float
          From: DrawPoint
          Till: DrawPoint
          OutX: float
          OutY: float }

    /// The edge an axis is written along: one with a wall seen from inside on one side of it and
    /// a wall seen from outside on the other, which is an edge of the box's own outline, so that
    /// words outside it are over nothing. Of those, the lowest on the canvas, and for the upright
    /// axis the leftmost. None where the axis is seen end on.
    let private edgeOf (box: AxisBox) (view: View) (axis: int) : Edge option =
        let b, c = others axis
        let middle, _ = onCanvas view Vec3.zero

        [ for sb in [ -1.0; 1.0 ] do
              for sc in [ 1.0; -1.0 ] do
                  if isBack box view b sb <> isBack box view c sc then
                      let from, _ = onCanvas view (at box axis -1.0 sb sc)
                      let till, _ = onCanvas view (at box axis 1.0 sb sc)
                      let dx, dy = till.X - from.X, till.Y - from.Y
                      let long = sqrt (dx * dx + dy * dy)

                      if long > 12.0 then
                          let ox, oy = dy / long, -dx / long
                          let inward = (middle.X - from.X) * ox + (middle.Y - from.Y) * oy
                          let way = if inward > 0.0 then -1.0 else 1.0

                          { Axis = axis
                            Sides = sb, sc
                            From = from
                            Till = till
                            OutX = ox * way
                            OutY = oy * way } ]
        |> List.sortBy (fun edge ->
            if axis = 1 then
                Charts.Parts.round2 (edge.From.X + edge.Till.X)
            else
                -(Charts.Parts.round2 (edge.From.Y + edge.Till.Y)))
        |> List.tryHead

    let private meets (a: ChartGeometry.Box) (b: ChartGeometry.Box) =
        a.X0 < b.X1 && b.X0 < a.X1 && a.Y0 < b.Y1 && b.Y0 < a.Y1

    /// Every axis's title and the words of its ticks, upright and outside the box's outline. A
    /// tick's words that would meet other words are left out; its line is on the wall still.
    let words (style: Charts.ChartStyle) (box: AxisBox) (view: View) : Shape list =
        let size = style.TickFontSize
        let tall = size * 1.1
        let edges = [ 1; 0; 2 ] |> List.choose (edgeOf box view)
        let taken = ResizeArray<ChartGeometry.Box>()

        // How far a word's middle stands from the edge so that all of it is outside.
        let support (edge: Edge) (wide: float) =
            abs edge.OutX * wide / 2.0 + abs edge.OutY * tall / 2.0

        let write (style: DrawStyle) (edge: Edge) (from: DrawPoint) (out: float) (text: string) : Shape option =
            let wide = TextMetrics.width size text
            let reach = out + support edge wide
            let x, y = from.X + edge.OutX * reach, from.Y + edge.OutY * reach

            let own: ChartGeometry.Box =
                { X0 = x - wide / 2.0
                  Y0 = y - tall / 2.0
                  X1 = x + wide / 2.0
                  Y1 = y + tall / 2.0 }

            let inside =
                own.X0 >= view.Plot.X0
                && own.X1 <= view.Plot.X1
                && own.Y0 >= view.Plot.Y0
                && own.Y1 <= view.Plot.Y1

            if text = "" || not inside || taken |> Seq.exists (meets own) then
                None
            else
                taken.Add own

                Some(
                    Shape.Label(
                        Charts.Parts.round2 x,
                        Charts.Parts.round2 (y + style.FontSize.Value * 0.35),
                        TextSource.Literal text,
                        style
                    )
                )

        let titleStyle = Charts.Parts.text style None TextAnchor.Middle size

        let tickStyle =
            Charts.Parts.text style (Some style.LabelOpacity) TextAnchor.Middle size

        let titles =
            edges
            |> List.choose (fun edge ->
                let past =
                    ticksOf box edge.Axis
                    |> List.fold (fun far (_, words) -> max far (support edge (TextMetrics.width size words))) 0.0

                let from: DrawPoint =
                    { X = (edge.From.X + edge.Till.X) / 2.0
                      Y = (edge.From.Y + edge.Till.Y) / 2.0 }

                let out = Gap + 2.0 * past + 4.0

                // The widest that stays on the canvas: `x` is the middle of words `wide` across.
                let x = from.X + edge.OutX * (out + abs edge.OutY * tall / 2.0)
                let lean = edge.OutX * abs edge.OutX

                let widest =
                    [ if lean < 0.999 then
                          2.0 * (x - view.Plot.X0) / (1.0 - lean)
                      if lean > -0.999 then
                          2.0 * (view.Plot.X1 - x) / (1.0 + lean) ]
                    |> List.min

                (axisOf box edge.Axis).Title
                |> TextMetrics.truncateToWidth size (max 0.0 (widest - 0.01))
                |> write titleStyle edge from out)

        let ticks =
            edges
            |> List.collect (fun edge ->
                let sb, sc = edge.Sides

                ticksOf box edge.Axis
                |> List.choose (fun (t, text) ->
                    let from, _ = onCanvas view (at box edge.Axis t sb sc)
                    write tickStyle edge from Gap text))

        ticks @ titles

    /// The most points that each get a line to the floor.
    [<Literal>]
    let private MostStems = 100

    /// A line from each point to the floor, or to the ceiling where that is the wall behind the
    /// data. In one still picture it is what says how near a point is. A crowd has none: its
    /// lines would hide it.
    let stems (style: Charts.ChartStyle) (box: AxisBox) (view: View) (points: Vec3 array) : Shape list =
        if points.Length > MostStems then
            []
        else
            let foot = wall view 1 * box.Half.Y

            lines
                view
                [ for p in points -> p, Vec3.create p.X foot p.Z ]
                (Charts.Parts.line style (style.AxisOpacity * 0.5) style.GridStrokeWidth)
