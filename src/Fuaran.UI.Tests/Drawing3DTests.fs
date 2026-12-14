module Fuaran.UI.Tests.Drawing3DTests

open System
open System.IO
open System.Text.RegularExpressions
open System.Xml.Linq
open Expecto
open Fuaran.Core
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Drawing3D
open Fuaran.UI.Ops
open Fuaran.UI.OpStream.Abstractions
open Fuaran.UI.Renderer

let private isFinite (v: float) : bool =
    not (Double.IsNaN v) && not (Double.IsInfinity v)

let private assertDrawStyleFinite (context: string) (ds: DrawStyle) =
    match ds.StrokeWidth with
    | Some(Binding.Static(Some w)) -> Expect.isTrue (isFinite w && w >= 0.0) $"{context}: StrokeWidth finite and >= 0"
    | _ -> ()

    match ds.Opacity with
    | Some(Binding.Static(Some a)) -> Expect.isTrue (isFinite a && a >= 0.0 && a <= 1.0) $"{context}: Opacity in [0, 1]"
    | _ -> ()

    match ds.FontSize with
    | Some fs -> Expect.isTrue (isFinite fs && fs > 0.0) $"{context}: FontSize finite and > 0"
    | None -> ()

    match ds.Rotation with
    | Some rot -> Expect.isTrue (isFinite rot) $"{context}: Rotation finite"
    | None -> ()

let rec private assertShapeFinite (context: string) (shape: Shape) =
    match shape with
    | Shape.Group(children, ds) ->
        assertDrawStyleFinite context ds
        children |> List.iter (assertShapeFinite context)
    | Shape.Rectangle(x, y, w, h, rOpt, ds) ->
        Expect.isTrue (isFinite x && isFinite y && isFinite w && isFinite h) $"{context}: Rect coords finite"

        rOpt
        |> Option.iter (fun r -> Expect.isTrue (isFinite r) $"{context}: Rect cornerRadius finite")

        assertDrawStyleFinite context ds
    | Shape.Line(x1, y1, x2, y2, ds) ->
        Expect.isTrue (isFinite x1 && isFinite y1 && isFinite x2 && isFinite y2) $"{context}: Line coords finite"
        assertDrawStyleFinite context ds
    | Shape.Polyline(pts, ds) ->
        for p in pts do
            Expect.isTrue (isFinite p.X && isFinite p.Y) $"{context}: Polyline point finite"

        assertDrawStyleFinite context ds
    | Shape.Polygon(pts, ds) ->
        for p in pts do
            Expect.isTrue (isFinite p.X && isFinite p.Y) $"{context}: Polygon point finite"

        assertDrawStyleFinite context ds
    | Shape.Curve(cmds, ds) ->
        for cmd in cmds do
            match cmd with
            | CurveCommand.MoveTo p
            | CurveCommand.LineTo p -> Expect.isTrue (isFinite p.X && isFinite p.Y) $"{context}: Curve point finite"
            | CurveCommand.CubicTo(c1, c2, e) ->
                Expect.isTrue
                    (isFinite c1.X
                     && isFinite c1.Y
                     && isFinite c2.X
                     && isFinite c2.Y
                     && isFinite e.X
                     && isFinite e.Y)
                    $"{context}: CubicTo finite"
            | CurveCommand.QuadraticTo(c, e) ->
                Expect.isTrue
                    (isFinite c.X && isFinite c.Y && isFinite e.X && isFinite e.Y)
                    $"{context}: QuadraticTo finite"
            | CurveCommand.Close -> ()

        assertDrawStyleFinite context ds
    | Shape.Circle(cx, cy, r, ds) ->
        Expect.isTrue (isFinite cx && isFinite cy && isFinite r && r >= 0.0) $"{context}: Circle finite"
        assertDrawStyleFinite context ds
    | Shape.Ellipse(cx, cy, rx, ry, ds) ->
        Expect.isTrue
            (isFinite cx
             && isFinite cy
             && isFinite rx
             && isFinite ry
             && rx >= 0.0
             && ry >= 0.0)
            $"{context}: Ellipse finite"

        assertDrawStyleFinite context ds
    | Shape.Label(x, y, _, ds) ->
        Expect.isTrue (isFinite x && isFinite y) $"{context}: Label coords finite"
        assertDrawStyleFinite context ds

let private assertSpecFinite (context: string) (spec: DrawingSpec) =
    Expect.isTrue
        (isFinite spec.ViewBox.MinX
         && isFinite spec.ViewBox.MinY
         && isFinite spec.ViewBox.Width
         && isFinite spec.ViewBox.Height
         && spec.ViewBox.Width > 0.0
         && spec.ViewBox.Height > 0.0)
        $"{context}: ViewBox finite and positive"

    spec.Shapes |> List.iter (assertShapeFinite context)

let private findRepoRoot () : string =
    let rec ascend (dir: DirectoryInfo option) =
        match dir with
        | None -> failwith "Could not locate fuaran-dotnet repository root (Fuaran.sln)"
        | Some d ->
            if File.Exists(Path.Combine(d.FullName, "Fuaran.sln")) then
                d.FullName
            else
                ascend (Option.ofObj d.Parent)

    ascend (Some(DirectoryInfo(AppContext.BaseDirectory)))

/// Reference 3x3 rotation matrix corresponding to Camera3D.orientYawPitchRoll(yaw, pitch, roll)
/// used to prove pluggable orientation parity independently of Camera3D's built-in helper.
let private matrixOrient (yaw: float) (pitch: float) (roll: float) : Vec3 -> Vec3 =
    let cy, sy = cos yaw, sin yaw
    let cp, sp = cos pitch, sin pitch
    let cr, sr = cos roll, sin roll

    // R = Rz(roll) * Rx(pitch) * Ry(yaw) matching Camera3D.orientYawPitchRoll
    let ry = [| [| cy; 0.0; -sy |]; [| 0.0; 1.0; 0.0 |]; [| sy; 0.0; cy |] |]

    let rx = [| [| 1.0; 0.0; 0.0 |]; [| 0.0; cp; -sp |]; [| 0.0; sp; cp |] |]

    let rz = [| [| cr; sr; 0.0 |]; [| -sr; cr; 0.0 |]; [| 0.0; 0.0; 1.0 |] |]

    let mul (a: float[][]) (b: float[][]) =
        Array.init 3 (fun i -> Array.init 3 (fun j -> a[i][0] * b[0][j] + a[i][1] * b[1][j] + a[i][2] * b[2][j]))

    let m = mul rz (mul rx ry)

    fun (v: Vec3) ->
        { X = m[0][0] * v.X + m[0][1] * v.Y + m[0][2] * v.Z
          Y = m[1][0] * v.X + m[1][1] * v.Y + m[1][2] * v.Z
          Z = m[2][0] * v.X + m[2][1] * v.Y + m[2][2] * v.Z }

/// Reference unit-quaternion world-to-camera rotation matching orientYawPitchRoll
/// to prove pluggable quaternion consumers get identical projections.
let private quatOrient (yaw: float) (pitch: float) (roll: float) : Vec3 -> Vec3 =
    // Compose q = qz * qx * qy where qy rotates by -yaw around Y, qx by +pitch around X, qz by -roll around Z
    // (matching the sign convention of Camera3D.orientYawPitchRoll).
    let qMul (w1, x1, y1, z1) (w2, x2, y2, z2) =
        (w1 * w2 - x1 * x2 - y1 * y2 - z1 * z2,
         w1 * x2 + x1 * w2 + y1 * z2 - z1 * y2,
         w1 * y2 - x1 * z2 + y1 * w2 + z1 * x2,
         w1 * z2 + x1 * y2 - y1 * x2 + z1 * w2)

    let qy = (cos (-yaw * 0.5), 0.0, sin (-yaw * 0.5), 0.0)
    let qx = (cos (pitch * 0.5), sin (pitch * 0.5), 0.0, 0.0)
    let qz = (cos (-roll * 0.5), 0.0, 0.0, sin (-roll * 0.5))
    let w, qx', qy', qz' = qMul qz (qMul qx qy)

    fun (v: Vec3) ->
        let qv = (0.0, v.X, v.Y, v.Z)
        let qConj = (w, -qx', -qy', -qz')
        let _, rx, ry, rz = qMul (qMul (w, qx', qy', qz') qv) qConj
        { X = rx; Y = ry; Z = rz }

let private richScene (manip: DrawingManipulation option) : Scene3D =
    let vb: ViewBox =
        { MinX = 0.0
          MinY = 0.0
          Width = 120.0
          Height = 90.0 }

    let shadedBlue =
        Style3D.defaults
        |> Style3D.withFill "#3b82f6"
        |> Style3D.withStroke "#1e3a8a"
        |> Style3D.withStrokeWidth 0.5
        |> Style3D.withShaded true

    let dashedAmber =
        Style3D.defaults
        |> Style3D.withStroke "#d97706"
        |> Style3D.withStrokeWidth 0.7
        |> Style3D.withDashPattern 2.0 1.2

    let handle =
        { Fuaran.drawingHandle "probe" "Probe Point" (Some "probe.x") (Some "probe.y") with
            X = Some 60.0
            Y = Some 45.0 }

    let scene =
        Scene3D.create
            vb
            [ Primitive3D.axes Vec3.zero 2.0
              Primitive3D.planePatch
                  (Vec3.create 0.0 -1.0 0.0)
                  Vec3.unitY
                  2.5
                  2.5
                  4
                  (Style3D.defaults
                   |> Style3D.withFill "#e2e8f0"
                   |> Style3D.withStroke "#94a3b8"
                   |> Style3D.withOpacity 0.65
                   |> Style3D.withShaded true)
              Primitive3D.point
                  (Vec3.create 1.0 1.2 0.5)
                  2.2
                  (Style3D.defaults
                   |> Style3D.withFill "#ef4444"
                   |> Style3D.withTip "Origin marker")
              Primitive3D.segment (Vec3.create -1.5 0.0 0.0) (Vec3.create 1.5 0.0 0.0) dashedAmber
              Primitive3D.arrow
                  (Vec3.create 0.0 0.0 0.0)
                  (Vec3.create 0.8 1.4 0.6)
                  (Style3D.defaults |> Style3D.withStroke "#0f766e")
              Primitive3D.polyline
                  [ Vec3.create -1.0 0.2 -1.0; Vec3.create 0.0 0.8 0.0; Vec3.create 1.0 0.4 1.0 ]
                  (Style3D.defaults |> Style3D.withStroke "#7c3aed" |> Style3D.withStrokeWidth 0.8)
              Primitive3D.polygon
                  [ Vec3.create -0.8 -0.2 0.8; Vec3.create 0.8 -0.2 0.8; Vec3.create 0.0 1.1 0.8 ]
                  shadedBlue
              Primitive3D.circle
                  (Vec3.create 0.0 0.5 0.0)
                  Vec3.unitY
                  1.2
                  (Style3D.defaults |> Style3D.withStroke "#0284c7")
              Primitive3D.Sphere3D(Vec3.create -1.2 0.6 -0.4, 0.55, 3, shadedBlue)
              Primitive3D.orientedDisk (Vec3.create 1.1 0.4 -0.6) (Vec3.create 0.3 0.9 0.2) 0.55 true shadedBlue
              Primitive3D.labelText
                  (Vec3.create 1.0 1.35 0.5)
                  "P1"
                  (Style3D.defaults |> Style3D.withFill "#0f172a" |> Style3D.withFontSize 4.5) ]
        |> Scene3D.withBackground "#f8fafc"
        |> Scene3D.withTitleText "3D Scene"
        |> Scene3D.withDescriptionText "Projected domain-neutral 3D primitives"
        |> Scene3D.addHandle handle

    match manip with
    | Some m -> scene |> Scene3D.withManipulation m
    | None -> scene

// ─── Phase 3195 (D83): the label edge rule ───────────────────────────────────

/// The view box every exhibit in this section is drawn in (the gallery's `0 0 100 68`).
let private labelViewBox: ViewBox =
    { MinX = 0.0
      MinY = 0.0
      Width = 100.0
      Height = 68.0 }

/// A flat camera: world `(x, y)` lands at screen `(50 + x, 34 - y)`, so a test places a
/// label's point on the screen directly.
let private flatCamera: Camera3D =
    Camera3D.defaults
    |> Camera3D.withOrient id
    |> Camera3D.withProjection (ProjectionMode.Orthographic 34.0)

let private atScreen (sx: float) (sy: float) : Vec3 = Vec3.create (sx - 50.0) (34.0 - sy) 0.0

let private labelsOf (spec: DrawingSpec) : (float * float * TextSource * DrawStyle) list =
    spec.Shapes
    |> List.choose (function
        | Shape.Label(x, y, t, ds) -> Some(x, y, t, ds)
        | _ -> None)

/// A lowered literal label's box as D83 measures it: the `TextMetrics` width placed by
/// the anchor, one 1.2-line above the baseline.
let private labelBox (x: float, y: float, t: TextSource, ds: DrawStyle) : float * float * float * float =
    let text =
        match t with
        | TextSource.Literal s -> s
        | _ -> failwith "labelBox measures a literal label only"

    let fs = ds.FontSize |> Option.defaultValue 4.0
    let w = TextMetrics.width fs text

    let left =
        match ds.TextAnchor with
        | Some TextAnchor.Middle -> x - w * 0.5
        | Some TextAnchor.End -> x - w
        | _ -> x

    left, y - TextMetrics.lineHeight fs 1.2, left + w, y

/// The box lies inside the view box. The tolerance is the lowering's 3-dp rounding.
let private assertInside (context: string) (label: float * float * TextSource * DrawStyle) =
    let l, t, r, b = labelBox label
    let eps = 1e-3
    Expect.isGreaterThanOrEqual (l + eps) labelViewBox.MinX $"{context}: left edge {l} inside"
    Expect.isLessThanOrEqual (r - eps) (labelViewBox.MinX + labelViewBox.Width) $"{context}: right edge {r} inside"
    Expect.isGreaterThanOrEqual (t + eps) labelViewBox.MinY $"{context}: top edge {t} inside"
    Expect.isLessThanOrEqual (b - eps) (labelViewBox.MinY + labelViewBox.Height) $"{context}: bottom edge {b} inside"

let private lowerOneLabel (cam: Camera3D) (prim: Primitive3D) =
    Scene3D.create labelViewBox [ prim ] |> Project.project cam |> labelsOf

let private round3 (v: float) =
    let r = floor (v * 1000.0 + 0.5) / 1000.0
    if r = 0.0 then 0.0 else r

/// `viewport-3d` at its opening view: `Camera3D.orientYawPitch`, the portal frame's
/// `Ridge 4.10 m` dimension label, start-anchored 6.4 right of its point at font 2.65.
let private viewportCamera (yaw: float) : Camera3D =
    Camera3D.defaults
    |> Camera3D.withTarget (Vec3.create 0.0 1.8 0.0)
    |> Camera3D.withDistance 15.0
    |> Camera3D.withProjection (ProjectionMode.Perspective 36.0)
    |> Camera3D.withOrient (Camera3D.orientYawPitch yaw 0.42)
    |> Camera3D.applyPanZoom 0.0 0.0 1.0

let private ridgePoint = Vec3.create 4.32 (4.1 * 0.55) 2.8

let private ridgeLabel =
    Primitive3D.label
        ridgePoint
        (TextSource.Literal "Ridge 4.10 m")
        (6.4, 0.0)
        (Style3D.defaults
         |> Style3D.withFill "#0f172a"
         |> Style3D.withoutStroke
         |> Style3D.withFontSize 2.65
         |> Style3D.withTextAnchor TextAnchor.Start)

/// The two conformal exhibits' camera: yaw about world z, then pitch about the camera's
/// horizontal axis by `pitch - pi/2` (the composed rotor of their shared figure frame),
/// written here as the two plain rotations it composes.
let private conformalCamera: Camera3D =
    let yaw, pitch = -0.58, 0.42
    let a = pitch - Math.PI / 2.0

    let orient (v: Vec3) =
        let x1 = v.X * cos yaw - v.Y * sin yaw
        let y1 = v.X * sin yaw + v.Y * cos yaw
        Vec3.create x1 (y1 * cos a - v.Z * sin a) (y1 * sin a + v.Z * cos a)

    Camera3D.defaults
    |> Camera3D.withOrient orient
    |> Camera3D.withDistance 12.0
    |> Camera3D.withProjection (ProjectionMode.Perspective 32.0)
    |> Camera3D.applyPanZoom 0.0 0.0 1.0

let private conformalAxes (extent: float) =
    Primitive3D.Axes3D(
        Vec3.zero,
        extent,
        Some("e₁", "e₂", "e₃"),
        Style3D.defaults
        |> Style3D.withoutStroke
        |> Style3D.withStrokeWidth 0.32
        |> Style3D.withOpacity 0.55
        |> Style3D.withFontSize 2.8
    )

[<Tests>]
let drawing3DTests =
    testList
        "Fuaran.UI.Drawing3D"
        [ test "Vec3 algebraic laws and orthonormalBasis invariants" {
              let vectors =
                  [ Vec3.unitX
                    Vec3.unitY
                    Vec3.unitZ
                    Vec3.negate Vec3.unitY
                    Vec3.create 1.0 2.0 3.0
                    Vec3.create -3.5 0.25 4.0
                    Vec3.create 0.0 100.0 0.0 ]

              for a in vectors do
                  for b in vectors do
                      Expect.floatClose Accuracy.high (Vec3.dot a b) (Vec3.dot b a) "dot is symmetric"
                      let ab = Vec3.cross a b
                      let ba = Vec3.cross b a
                      Expect.floatClose Accuracy.high ab.X -ba.X "cross anti-symmetric X"
                      Expect.floatClose Accuracy.high ab.Y -ba.Y "cross anti-symmetric Y"
                      Expect.floatClose Accuracy.high ab.Z -ba.Z "cross anti-symmetric Z"
                      Expect.floatClose Accuracy.high (Vec3.dot ab a) 0.0 "cross orthogonal to a"
                      Expect.floatClose Accuracy.high (Vec3.dot ab b) 0.0 "cross orthogonal to b"

                  let u, v, n = Vec3.orthonormalBasis a
                  Expect.floatClose Accuracy.high (Vec3.length u) 1.0 "|u| = 1"
                  Expect.floatClose Accuracy.high (Vec3.length v) 1.0 "|v| = 1"
                  Expect.floatClose Accuracy.high (Vec3.length n) 1.0 "|n| = 1"
                  Expect.floatClose Accuracy.high (Vec3.dot u v) 0.0 "u . v = 0"
                  Expect.floatClose Accuracy.high (Vec3.dot u n) 0.0 "u . n = 0"
                  Expect.floatClose Accuracy.high (Vec3.dot v n) 0.0 "v . n = 0"
                  let uxv = Vec3.cross u v
                  Expect.floatClose Accuracy.high uxv.X n.X "u x v = n (X)"
                  Expect.floatClose Accuracy.high uxv.Y n.Y "u x v = n (Y)"
                  Expect.floatClose Accuracy.high uxv.Z n.Z "u x v = n (Z)"

              Expect.isNone (Vec3.tryNormalize Vec3.zero) "zero cannot normalize"
              Expect.isNone (Vec3.tryNormalize (Vec3.create Double.NaN 1.0 0.0)) "NaN cannot normalize"
              Expect.isNone (Vec3.tryNormalize (Vec3.create Double.PositiveInfinity 0.0 0.0)) "Inf cannot normalize"
          }

          test "perspective and orthographic projection math match closed-form equations" {
              let vb: ViewBox =
                  { MinX = 10.0
                    MinY = 20.0
                    Width = 200.0
                    Height = 100.0 }

              // Perspective: fovY = 90 deg -> tan(45 deg) = 1.0; distance = 10; zoom = 1.0
              // Point at (2, 1, 0) has depth = 10 -> scale = (100 * 0.5 * 1) / (1 * 10) = 5.0
              // Screen center = (110, 70) -> (110 + 10, 70 - 5) = (120, 65)
              let perspCam =
                  { Camera3D.defaults with
                      Orient = Camera3D.orientIdentity
                      Distance = 10.0
                      Zoom = 1.0
                      Projection = ProjectionMode.Perspective 90.0 }

              match Project.projectPointRaw perspCam vb (Vec3.create 2.0 1.0 0.0) with
              | None -> failtest "expected projected point"
              | Some p ->
                  Expect.floatClose Accuracy.high p.Depth 10.0 "perspective depth"
                  Expect.floatClose Accuracy.high p.Scale 5.0 "perspective scale"
                  Expect.floatClose Accuracy.high p.Screen.X 120.0 "perspective screen X"
                  Expect.floatClose Accuracy.high p.Screen.Y 65.0 "perspective screen Y (Y-down)"

              // Foreshortening: closer point (z = +5 -> depth = 5) projects twice as far from center.
              match Project.projectPointRaw perspCam vb (Vec3.create 2.0 0.0 5.0) with
              | None -> failtest "expected closer point"
              | Some closer ->
                  Expect.floatClose Accuracy.high closer.Depth 5.0 "closer depth"
                  Expect.floatClose Accuracy.high closer.Screen.X 130.0 "closer point doubles offset"

              // Orthographic: halfHeight = 5 -> scale = (100 * 0.5 * 1) / 5 = 10.0 regardless of Z.
              let orthoCam =
                  { perspCam with
                      Projection = ProjectionMode.Orthographic 5.0 }

              match
                  Project.projectPointRaw orthoCam vb (Vec3.create 2.0 1.0 -3.0),
                  Project.projectPointRaw orthoCam vb (Vec3.create 2.0 1.0 4.0)
              with
              | Some farP, Some nearP ->
                  Expect.floatClose Accuracy.high farP.Screen.X 130.0 "ortho far X"
                  Expect.floatClose Accuracy.high farP.Screen.Y 60.0 "ortho far Y"
                  Expect.floatClose Accuracy.high nearP.Screen.X farP.Screen.X "ortho X depth-invariant"
                  Expect.floatClose Accuracy.high nearP.Screen.Y farP.Screen.Y "ortho Y depth-invariant"
                  Expect.isGreaterThan farP.Depth nearP.Depth "ortho preserves depth ordering"
              | _ -> failtest "expected orthographic points"

              // Zoom proportionality across both projection modes.
              for cam in [ perspCam; orthoCam ] do
                  let zoomed = cam |> Camera3D.withZoom 2.0
                  let cx = vb.MinX + vb.Width * 0.5
                  let cy = vb.MinY + vb.Height * 0.5

                  match
                      Project.projectPointRaw cam vb (Vec3.create 1.5 -0.7 0.5),
                      Project.projectPointRaw zoomed vb (Vec3.create 1.5 -0.7 0.5)
                  with
                  | Some p1, Some p2 ->
                      Expect.floatClose
                          Accuracy.high
                          (p2.Screen.X - cx)
                          (2.0 * (p1.Screen.X - cx))
                          "zoom scales X offset"

                      Expect.floatClose
                          Accuracy.high
                          (p2.Screen.Y - cy)
                          (2.0 * (p1.Screen.Y - cy))
                          "zoom scales Y offset"
                  | _ -> failtest "expected zoomed point"
          }

          test "Camera3D orthonormal basis law holds across yaw, pitch, and roll grid" {
              let angles = [ -2.5; -1.2; -0.5; 0.0; 0.4; 1.1; 2.2 ]

              for yaw in angles do
                  for pitch in [ -1.4; -0.6; 0.0; 0.5; 1.4 ] do
                      for roll in [ -0.9; 0.0; 0.7 ] do
                          let cam = Camera3D.defaults |> Camera3D.withYawPitchRoll yaw pitch roll
                          let b = Camera3D.basis cam

                          Expect.floatClose Accuracy.high (Vec3.length b.Right) 1.0 "Right unit length"
                          Expect.floatClose Accuracy.high (Vec3.length b.Up) 1.0 "Up unit length"
                          Expect.floatClose Accuracy.high (Vec3.length b.Forward) 1.0 "Forward unit length"
                          Expect.floatClose Accuracy.high (Vec3.dot b.Right b.Up) 0.0 "Right . Up = 0"
                          Expect.floatClose Accuracy.high (Vec3.dot b.Right b.Forward) 0.0 "Right . Forward = 0"
                          Expect.floatClose Accuracy.high (Vec3.dot b.Up b.Forward) 0.0 "Up . Forward = 0"

                          // Forward x Up = Right (right-handed camera frame).
                          let fxu = Vec3.cross b.Forward b.Up
                          Expect.floatClose Accuracy.high fxu.X b.Right.X "Forward x Up = Right (X)"
                          Expect.floatClose Accuracy.high fxu.Y b.Right.Y "Forward x Up = Right (Y)"
                          Expect.floatClose Accuracy.high fxu.Z b.Right.Z "Forward x Up = Right (Z)"

                          // Orient maps world basis vectors back to canonical camera axes.
                          let cr = cam.Orient b.Right
                          let cu = cam.Orient b.Up
                          let cf = cam.Orient b.Forward
                          Expect.floatClose Accuracy.high cr.X 1.0 "Orient(Right).X = 1"
                          Expect.floatClose Accuracy.high cr.Y 0.0 "Orient(Right).Y = 0"
                          Expect.floatClose Accuracy.high cr.Z 0.0 "Orient(Right).Z = 0"
                          Expect.floatClose Accuracy.high cu.X 0.0 "Orient(Up).X = 0"
                          Expect.floatClose Accuracy.high cu.Y 1.0 "Orient(Up).Y = 1"
                          Expect.floatClose Accuracy.high cu.Z 0.0 "Orient(Up).Z = 0"
                          Expect.floatClose Accuracy.high cf.X 0.0 "Orient(Forward).X = 0"
                          Expect.floatClose Accuracy.high cf.Y 0.0 "Orient(Forward).Y = 0"
                          Expect.floatClose Accuracy.high cf.Z -1.0 "Orient(Forward).Z = -1"
          }

          test "Camera3D target pan orthogonality, linearity, screen direction, and lookAt recovery" {
              let cam =
                  Camera3D.defaults
                  |> Camera3D.withYawPitch 0.85 0.42
                  |> Camera3D.withTarget (Vec3.create 1.0 -0.5 2.0)

              let b = Camera3D.basis cam

              // Horizontal pan moves Target strictly along Right.
              let pannedX = cam |> Camera3D.pan 2.5 0.0
              let deltaX = Vec3.sub pannedX.Target cam.Target
              Expect.floatClose Accuracy.high (Vec3.dot deltaX b.Right) 2.5 "panX projection on Right"
              Expect.floatClose Accuracy.high (Vec3.dot deltaX b.Up) 0.0 "panX orthogonal to Up"
              Expect.floatClose Accuracy.high (Vec3.dot deltaX b.Forward) 0.0 "panX orthogonal to Forward"

              // Vertical pan moves Target strictly along Up.
              let pannedY = cam |> Camera3D.pan 0.0 -1.75
              let deltaY = Vec3.sub pannedY.Target cam.Target
              Expect.floatClose Accuracy.high (Vec3.dot deltaY b.Up) -1.75 "panY projection on Up"
              Expect.floatClose Accuracy.high (Vec3.dot deltaY b.Right) 0.0 "panY orthogonal to Right"
              Expect.floatClose Accuracy.high (Vec3.dot deltaY b.Forward) 0.0 "panY orthogonal to Forward"

              // Linearity: sequential pans equal summed pan.
              let seqPan = cam |> Camera3D.pan 1.2 -0.4 |> Camera3D.pan -0.7 2.1
              let sumPan = cam |> Camera3D.pan 0.5 1.7
              Expect.floatClose Accuracy.high seqPan.Target.X sumPan.Target.X "pan additivity X"
              Expect.floatClose Accuracy.high seqPan.Target.Y sumPan.Target.Y "pan additivity Y"
              Expect.floatClose Accuracy.high seqPan.Target.Z sumPan.Target.Z "pan additivity Z"

              // Shifting Target along +Right shifts a fixed world point to the LEFT on screen.
              let worldPt = cam.Target

              match
                  Project.projectPointRaw cam Limits.defaultViewBox worldPt,
                  Project.projectPointRaw pannedX Limits.defaultViewBox worldPt
              with
              | Some before, Some after ->
                  Expect.isLessThan after.Screen.X before.Screen.X "panning target right shifts fixed point left"
              | _ -> failtest "expected projected points"

              // lookAt recovers eyePosition and centres target.
              let eye = Vec3.create 4.0 3.0 6.0
              let tgt = Vec3.create -1.0 0.5 1.0
              let looked = Camera3D.lookAt eye tgt Vec3.unitY
              let recoveredEye = Camera3D.eyePosition looked
              Expect.floatClose Accuracy.high recoveredEye.X eye.X "lookAt eye X"
              Expect.floatClose Accuracy.high recoveredEye.Y eye.Y "lookAt eye Y"
              Expect.floatClose Accuracy.high recoveredEye.Z eye.Z "lookAt eye Z"

              match Project.projectPointRaw looked Limits.defaultViewBox tgt with
              | Some p ->
                  Expect.floatClose Accuracy.high p.Screen.X 50.0 "lookAt target centered X"
                  Expect.floatClose Accuracy.high p.Screen.Y 50.0 "lookAt target centered Y"
                  Expect.floatClose Accuracy.high p.Depth (Vec3.distance eye tgt) "lookAt depth = |eye - target|"
              | None -> failtest "expected lookAt target projection"
          }

          test "Camera3D zoom and dolly bounds are strictly clamped and total" {
              let cam = Camera3D.defaults
              Expect.equal (cam |> Camera3D.withZoom -5.0).Zoom Limits.minZoom "negative zoom clamps to minZoom"
              Expect.equal (cam |> Camera3D.withZoom 0.0).Zoom Limits.minZoom "zero zoom clamps to minZoom"
              Expect.equal (cam |> Camera3D.withZoom 5000.0).Zoom Limits.maxZoom "huge zoom clamps to maxZoom"
              Expect.equal (cam |> Camera3D.withZoom Double.NaN).Zoom cam.Zoom "NaN zoom preserves current zoom"

              Expect.equal
                  (cam |> Camera3D.withZoom Double.PositiveInfinity).Zoom
                  cam.Zoom
                  "Inf zoom preserves current zoom"

              Expect.equal (cam |> Camera3D.dolly 2.0).Zoom 2.0 "dolly multiplies zoom"
              Expect.equal (cam |> Camera3D.dolly -3.0).Zoom cam.Zoom "negative dolly ignored"
              Expect.equal (cam |> Camera3D.dolly Double.NaN).Zoom cam.Zoom "NaN dolly ignored"
              Expect.equal (cam |> Camera3D.dolly 1e9).Zoom Limits.maxZoom "extreme dolly clamps to maxZoom"
              Expect.equal (cam |> Camera3D.withDistance -10.0).Distance Limits.minDistance "negative distance clamps"
              Expect.equal (cam |> Camera3D.withNearPlane 0.0).NearPlane Limits.minNearPlane "zero nearPlane clamps"
          }

          test "pluggable Orient parity: 3x3 matrix and unit quaternion match built-in yaw/pitch/roll byte-for-byte" {
              let yaw, pitch, roll = 0.73, 0.41, -0.28
              let scene = richScene None

              let camBuiltin = Camera3D.defaults |> Camera3D.withYawPitchRoll yaw pitch roll

              let camMatrix =
                  Camera3D.defaults |> Camera3D.withOrient (matrixOrient yaw pitch roll)

              let camQuat = Camera3D.defaults |> Camera3D.withOrient (quatOrient yaw pitch roll)

              let jsonBuiltin =
                  CanonicalJson.encodeNode (Project.toDrawing "scene" camBuiltin scene)

              let jsonMatrix =
                  CanonicalJson.encodeNode (Project.toDrawing "scene" camMatrix scene)

              let jsonQuat = CanonicalJson.encodeNode (Project.toDrawing "scene" camQuat scene)

              Expect.equal jsonMatrix jsonBuiltin "3x3 rotation matrix produces byte-identical Drawing JSON"
              Expect.equal jsonQuat jsonBuiltin "unit quaternion produces byte-identical Drawing JSON"
          }

          test "DrawingManipulation builders wire cleanly into Camera3D and pass PreEmitValidate" {
              let manip = Camera3D.orbitManipulation "viz"
              Expect.equal (manip.X |> Option.map _.StateKey) (Some "viz.yaw") "X key"
              Expect.equal (manip.Y |> Option.map _.StateKey) (Some "viz.pitch") "Y key"
              Expect.equal (manip.PanX |> Option.map _.StateKey) (Some "viz.panX") "PanX key"
              Expect.equal (manip.PanY |> Option.map _.StateKey) (Some "viz.panY") "PanY key"
              Expect.equal (manip.Zoom |> Option.map _.StateKey) (Some "viz.zoom") "Zoom key"
              Expect.isTrue manip.Reset "Reset enabled"

              // Host-reserved and blank keys are dropped defensively.
              let badKeys: CameraManipulationKeys =
                  { YawKey = Some "host.yaw"
                    PitchKey = Some "   "
                    PanXKey = Some "ok.panX"
                    PanYKey = None
                    ZoomKey = Some "host.zoom" }

              let filtered = Camera3D.manipulation badKeys CameraManipulationConfig.defaults
              Expect.isNone filtered.X "host.yaw filtered"
              Expect.isNone filtered.Y "blank pitch filtered"
              Expect.equal (filtered.PanX |> Option.map _.StateKey) (Some "ok.panX") "valid panX kept"
              Expect.isNone filtered.Zoom "host.zoom filtered"

              // Reading state values back into Camera3D via fromReader + applyManipulationState.
              let store =
                  Map.ofList
                      [ "viz.yaw", 0.6
                        "viz.pitch", 0.25
                        "viz.panX", 1.5
                        "viz.panY", -0.5
                        "viz.zoom", 1.8 ]

              let keys = CameraManipulationKeys.withPrefix "viz"
              let state = CameraState.fromReader keys CameraState.defaults store.TryFind
              let cam1 = Camera3D.applyManipulationState state Camera3D.defaults
              let cam2 = Camera3D.fromManipulation 0.6 0.25 1.5 -0.5 1.8 Camera3D.defaults

              Expect.floatClose
                  Accuracy.high
                  cam1.Target.X
                  cam2.Target.X
                  "fromManipulation matches applyManipulationState X"

              Expect.floatClose
                  Accuracy.high
                  cam1.Target.Y
                  cam2.Target.Y
                  "fromManipulation matches applyManipulationState Y"

              Expect.floatClose
                  Accuracy.high
                  cam1.Target.Z
                  cam2.Target.Z
                  "fromManipulation matches applyManipulationState Z"

              Expect.floatClose Accuracy.high cam1.Zoom 1.8 "zoom transferred"

              // applyPanZoom preserves a custom pluggable Orient.
              let customCam =
                  Camera3D.defaults
                  |> Camera3D.withOrient (quatOrient 0.4 0.2 0.1)
                  |> Camera3D.applyPanZoom 1.0 -0.5 1.5

              Expect.floatClose Accuracy.high customCam.Zoom 1.5 "applyPanZoom scales zoom"
              Expect.isGreaterThan (Vec3.length customCam.Target) 0.5 "applyPanZoom shifts target"
          }

          test "near-plane culling, segment clipping, polygon clipping, and back-face culling" {
              let cam =
                  { Camera3D.defaults with
                      Orient = Camera3D.orientIdentity
                      Distance = 5.0
                      NearPlane = 1.0
                      Projection = ProjectionMode.Perspective 60.0 }

              // Camera eye is at z = +5, nearPlane at z = +4 (depth = 1.0).
              Expect.isNone
                  (Project.projectPointRaw cam Limits.defaultViewBox (Vec3.create 0.0 0.0 4.5))
                  "behind nearPlane culled"

              Expect.isSome
                  (Project.projectPointRaw cam Limits.defaultViewBox (Vec3.create 0.0 0.0 3.5))
                  "in front of nearPlane kept"

              // Segment crossing nearPlane: (0,0,0) [depth 5] -> (0,0,8) [depth -3] is clipped rather than dropped.
              let segScene =
                  Scene3D.empty
                  |> Scene3D.addPrimitive (
                      Primitive3D.segment (Vec3.create -1.0 0.0 0.0) (Vec3.create 1.0 0.0 8.0) Style3D.defaults
                  )

              let segSpec = Project.project cam segScene
              Expect.equal segSpec.Shapes.Length 1 "near-plane crossing segment clipped to 1 visible line"
              assertSpecFinite "near-plane segment" segSpec

              // Polygon partially crossing nearPlane is clipped into a valid finite polygon.
              let polyScene =
                  Scene3D.empty
                  |> Scene3D.addPrimitive (
                      Primitive3D.polygon
                          [ Vec3.create -1.0 -1.0 0.0
                            Vec3.create 1.0 -1.0 0.0
                            Vec3.create 1.0 1.0 6.0
                            Vec3.create -1.0 1.0 6.0 ]
                          (Style3D.defaults |> Style3D.withFill "#3b82f6")
                  )

              let polySpec = Project.project cam polyScene
              Expect.equal polySpec.Shapes.Length 1 "near-plane crossing polygon clipped cleanly"
              assertSpecFinite "near-plane polygon" polySpec

              // Back-face culling: CCW in XY plane has normal +Z (toward camera), CW has normal -Z (away).
              let frontStyle =
                  Style3D.defaults |> Style3D.withFill "#22c55e" |> Style3D.withBackFaceCull true

              let ccwFace =
                  Primitive3D.polygon
                      [ Vec3.create -1.0 -1.0 0.0; Vec3.create 1.0 -1.0 0.0; Vec3.create 0.0 1.0 0.0 ]
                      frontStyle

              let cwFace =
                  Primitive3D.polygon
                      [ Vec3.create -1.0 -1.0 0.0; Vec3.create 0.0 1.0 0.0; Vec3.create 1.0 -1.0 0.0 ]
                      frontStyle

              Expect.equal
                  (Project.project cam (Scene3D.empty |> Scene3D.addPrimitive ccwFace)).Shapes.Length
                  1
                  "front face emitted"

              Expect.equal
                  (Project.project cam (Scene3D.empty |> Scene3D.addPrimitive cwFace)).Shapes.Length
                  0
                  "back face culled"
          }

          test
              "deterministic painter's algorithm sorts farthest-first with stable tie-breaking and background at index 0" {
              let cam =
                  { Camera3D.defaults with
                      Orient = Camera3D.orientIdentity
                      Distance = 10.0 }

              let farMark =
                  Primitive3D.point (Vec3.create 0.0 0.0 -3.0) 2.0 (Style3D.defaults |> Style3D.withMarkId "far")

              let midA =
                  Primitive3D.point (Vec3.create -0.5 0.0 0.0) 2.0 (Style3D.defaults |> Style3D.withMarkId "mid-a")

              let midB =
                  Primitive3D.point (Vec3.create 0.5 0.0 0.0) 2.0 (Style3D.defaults |> Style3D.withMarkId "mid-b")

              let nearMark =
                  Primitive3D.point (Vec3.create 0.0 0.0 3.0) 2.0 (Style3D.defaults |> Style3D.withMarkId "near")

              let scene =
                  Scene3D.empty
                  |> Scene3D.withBackground "#ffffff"
                  |> Scene3D.addPrimitives [ nearMark; midA; farMark; midB ]

              let spec = Project.project cam scene

              match spec.Shapes with
              | Shape.Rectangle _ :: rest ->
                  let markIds =
                      rest
                      |> List.choose (function
                          | Shape.Circle(_, _, _, ds) -> ds.MarkId
                          | _ -> None)

                  Expect.equal
                      markIds
                      [ "far"; "mid-a"; "mid-b"; "near" ]
                      "painter's order: farthest first, authored order on equal-depth tie"
              | other -> failtest $"expected background Rectangle at index 0, got {other}"
          }

          test "directional shading and shadeColor preserve closed CSS paint grammar" {
              let intensityFront = Project.directionalIntensity Vec3.unitZ Vec3.unitZ false

              let intensityBack =
                  Project.directionalIntensity Vec3.unitZ (Vec3.negate Vec3.unitZ) false

              let intensityDouble =
                  Project.directionalIntensity Vec3.unitZ (Vec3.negate Vec3.unitZ) true

              Expect.isGreaterThan intensityFront intensityBack "front-lit brighter than back-lit"
              Expect.floatClose Accuracy.high intensityDouble intensityFront "double-sided shading symmetric"
              Expect.isTrue (intensityBack >= 0.2 && intensityFront <= 1.0) "intensity bounded in [0.2, 1.0]"

              Expect.equal (Project.shadeColor 0.5 "#804020") "#402010" "6-digit hex shading"
              Expect.equal (Project.shadeColor 0.5 "#842") "#442211" "3-digit hex shading"
              Expect.equal (Project.shadeColor 0.5 "rgb(100, 200, 50)") "rgb(50, 100, 25)" "rgb() shading"

              Expect.equal
                  (Project.shadeColor 0.5 "var(--fuaran-accent)")
                  "var(--fuaran-accent)"
                  "CSS custom property passes through unchanged"
          }

          test
              "totality law: degenerate, non-finite, and extreme inputs never throw and emit only finite bounded shapes" {
              let degenerateCam: Camera3D =
                  { Target = Vec3.create Double.NaN 0.0 Double.PositiveInfinity
                    Orient = fun v -> Vec3.create (v.X * 1.0) v.Y v.Z
                    Distance = Double.NaN
                    Zoom = Double.NegativeInfinity
                    Projection = ProjectionMode.Perspective Double.NaN
                    NearPlane = -10.0 }

              let nanOrientCam =
                  { Camera3D.defaults with
                      Orient = fun _ -> Vec3.create Double.NaN Double.PositiveInfinity Double.NegativeInfinity }

              let extremeScene: Scene3D =
                  { Scene3D.empty with
                      ViewBox =
                          { MinX = Double.NaN
                            MinY = Double.PositiveInfinity
                            Width = -10.0
                            Height = 0.0 }
                      LightDirection = Some(Vec3.create Double.NaN 0.0 0.0)
                      Primitives =
                          [ Primitive3D.Point3D(
                                Vec3.create Double.NaN 1.0 0.0,
                                Double.PositiveInfinity,
                                Style3D.defaults
                            )
                            Primitive3D.Point3D(Vec3.zero, -5.0, Style3D.defaults)
                            Primitive3D.Segment3D(
                                Vec3.create -1.0 0.0 0.0,
                                Vec3.create 1.0 0.0 0.0,
                                Style3D.defaults |> Style3D.withDashPattern 1e-9 1e-9
                            )
                            Primitive3D.Circle3D(Vec3.zero, Vec3.zero, 1.5, 1_000_000, Style3D.defaults)
                            Primitive3D.Circle3D(Vec3.zero, Vec3.unitY, -2.0, -50, Style3D.defaults)
                            Primitive3D.Sphere3D(
                                Vec3.zero,
                                1.0,
                                5000,
                                Style3D.defaults |> Style3D.withFill "#3b82f6" |> Style3D.withShaded true
                            )
                            Primitive3D.PlanePatch3D(
                                Vec3.zero,
                                Vec3.unitY,
                                2.0,
                                2.0,
                                1000,
                                Style3D.defaults |> Style3D.withFill "#cbd5e1"
                            )
                            Primitive3D.OrientedDisk3D(
                                Vec3.zero,
                                Vec3.unitZ,
                                1.0,
                                99999,
                                true,
                                Style3D.defaults |> Style3D.withFill "#64748b"
                            )
                            Primitive3D.Axes3D(
                                Vec3.zero,
                                Double.PositiveInfinity,
                                Some("X", "Y", "Z"),
                                Style3D.defaults
                            )
                            Primitive3D.Label3D(
                                Vec3.zero,
                                TextSource.Literal "hi",
                                (Double.NaN, Double.PositiveInfinity),
                                Style3D.defaults
                            ) ] }

              for label, cam in
                  [ "default cam", Camera3D.defaults
                    "degenerate cam", degenerateCam
                    "NaN orient cam", nanOrientCam ] do
                  let spec = Project.project cam extremeScene
                  assertSpecFinite label spec
                  Expect.isLessThanOrEqual spec.Shapes.Length 500 $"{label}: bounded shape emission"
          }

          test
              "full 11-primitive interactive scene passes PreEmitValidate, round-trips through Ops CanonicalJson, and renders clean SVG" {
              let manip = Camera3D.orbitManipulation "scene3d"
              let cam = Camera3D.fromManipulation 0.55 0.38 0.1 -0.05 1.15 Camera3D.defaults
              let scene = richScene (Some manip)
              let node: Node<obj> = Project.toDrawing "scene-3d" cam scene

              match node.Kind with
              | NodeKind.Drawing spec ->
                  assertSpecFinite "rich scene" spec
                  Expect.isTrue (spec.Shapes.Length >= 10) "all primitive categories emitted shapes"
                  Expect.equal spec.Manipulation (Some manip) "manipulation slot attached"
                  Expect.equal spec.Handles.Length 1 "handle slot attached"

                  // Render inline SVG and verify zero NaN/Infinity tokens.
                  match
                      DrawingSvg.tryRender
                          BindingResolver.empty
                          (BindingResolver.resolveTextSource BindingResolver.empty)
                          spec
                  with
                  | Error err -> failtest $"DrawingSvg.tryRender failed: {err}"
                  | Ok svg ->
                      Expect.stringContains svg "<svg class=\"fuaran-drawing\"" "canonical drawing svg emitted"
                      Expect.isFalse (svg.Contains("NaN")) "no NaN in emitted SVG"
                      Expect.isFalse (svg.Contains("Infinity")) "no Infinity in emitted SVG"
              | other -> failtest $"expected NodeKind.Drawing, got {other}"

              // PreEmitValidate: zero errors!
              match PreEmitValidate.validate node with
              | Ok() -> ()
              | Error defects ->
                  let errors =
                      defects
                      |> List.filter (fun d ->
                          let _, sev, _ = PreEmitValidate.describe d
                          sev = Severity.Error)

                  Expect.isEmpty errors $"PreEmitValidate reported errors: {errors}"

              // Canonical JSON encode -> decode -> re-encode byte-for-byte identity.
              let json1 = CanonicalJson.encodeNode node
              let json2 = CanonicalJson.encodeNode (Project.toDrawing "scene-3d" cam scene)
              Expect.equal json1 json2 "projection is strictly deterministic"

              match JsonDecode.decodeNodeObj json1 with
              | Error err -> failtest $"Ops JsonDecode failed: {err}"
              | Ok decoded ->
                  let reencoded = CanonicalJson.encodeNode decoded
                  Expect.equal reencoded json1 "Ops canonical JSON round-trip is byte-for-byte identical"
          }

          test
              "lexical and dependency guard: zero CGA vocabulary, zero Fuaran.Compute deps, Fable source-packing verified" {
              let root = findRepoRoot ()
              let pkgDir = Path.Combine(root, "src", "Fuaran.UI.Drawing3D")
              Expect.isTrue (Directory.Exists pkgDir) "src/Fuaran.UI.Drawing3D exists"

              let forbiddenTerms =
                  [ "cga"
                    "conformal"
                    "rotor"
                    "bivector"
                    "multivector"
                    "versor"
                    "blade"
                    "motor"
                    "dilator"
                    "pseudoscalar" ]

              let files =
                  Directory.GetFiles(pkgDir, "*.*", SearchOption.AllDirectories)
                  |> Array.filter (fun p ->
                      let rel = Path.GetRelativePath(pkgDir, p)
                      let parts = rel.Split([| '\\'; '/' |])
                      not (parts |> Array.exists (fun s -> s = "bin" || s = "obj")))
                  |> Array.filter (fun p ->
                      p.EndsWith(".fs", StringComparison.OrdinalIgnoreCase)
                      || p.EndsWith(".fsi", StringComparison.OrdinalIgnoreCase)
                      || p.EndsWith(".fsproj", StringComparison.OrdinalIgnoreCase))

              Expect.isGreaterThanOrEqual files.Length 4 "fsproj + Types.fs + Camera.fs + Project.fs scanned"

              for file in files do
                  let text = File.ReadAllText file
                  let name = Path.GetFileName file

                  for term in forbiddenTerms do
                      let escaped = Regex.Escape term
                      let rx = Regex("\\b" + escaped + "\\b|" + escaped, RegexOptions.IgnoreCase)

                      Expect.isFalse
                          (rx.IsMatch text)
                          $"{name} must contain zero occurrences of forbidden term '{term}'"

                  Expect.isFalse
                      (text.Contains("Fuaran.Compute", StringComparison.OrdinalIgnoreCase))
                      $"{name} must not reference Fuaran.Compute.*"

                  Expect.isFalse
                      (text.Contains("Fuaran.UI.Renderer", StringComparison.OrdinalIgnoreCase))
                      $"{name} must not reference Fuaran.UI.Renderer.*"

                  if file.EndsWith(".fs", StringComparison.OrdinalIgnoreCase) then
                      let phaseRx = Regex(@"\bPhase\s+\d+\b", RegexOptions.IgnoreCase)
                      Expect.isFalse (phaseRx.IsMatch text) $"{name} must not cite phase numbers in source comments"

              // Parse Fuaran.UI.Drawing3D.fsproj directly to verify dependency & Fable packing contract.
              let fsprojPath = Path.Combine(pkgDir, "Fuaran.UI.Drawing3D.fsproj")
              let doc = XDocument.Load fsprojPath
              let elements = doc.Descendants() |> Seq.toList

              let localVal name =
                  elements
                  |> List.tryFind (fun e -> e.Name.LocalName = name)
                  |> Option.map (fun e -> e.Value.Trim())

              Expect.equal (localVal "TargetFramework") (Some "net10.0") "TargetFramework is net10.0"
              Expect.equal (localVal "IsPackable") (Some "true") "IsPackable is true"
              Expect.equal (localVal "PackageId") (Some "Fuaran.UI.Drawing3D") "PackageId is Fuaran.UI.Drawing3D"

              let projRefs =
                  elements
                  |> List.filter (fun e -> e.Name.LocalName = "ProjectReference")
                  |> List.choose (fun e -> e.Attribute(XName.Get "Include") |> Option.ofObj |> Option.map _.Value)

              Expect.equal projRefs [ @"..\Fuaran.UI\Fuaran.UI.fsproj" ] "references ONLY Fuaran.UI.fsproj"

              let pkgRefs =
                  elements
                  |> List.filter (fun e -> e.Name.LocalName = "PackageReference")
                  |> List.choose (fun e -> e.Attribute(XName.Get "Include") |> Option.ofObj |> Option.map _.Value)

              let allowedPkgs = set [ "FSharp.Core"; "Fable.Core" ]

              for pkg in pkgRefs do
                  Expect.isTrue
                      (allowedPkgs.Contains pkg)
                      $"unexpected PackageReference '{pkg}' in Fuaran.UI.Drawing3D.fsproj"

              let shipsFable =
                  elements
                  |> List.exists (fun e ->
                      let pkgPath =
                          e.Attribute(XName.Get "PackagePath")
                          |> Option.ofObj
                          |> Option.map (fun a -> a.Value.Trim().TrimEnd('\\', '/'))

                      let incAttr =
                          e.Attribute(XName.Get "Include")
                          |> Option.ofObj
                          |> Option.map (fun a -> a.Value.Contains("*.fs"))

                      e.Name.LocalName = "Content" && pkgPath = Some "fable" && incAttr = Some true)

              Expect.isTrue shipsFable "Fuaran.UI.Drawing3D.fsproj packs *.fs sources under PackagePath=\"fable\\\""
          }

          // ─── Phase 3195 (D83): a label that would cross the drawing's edge stays readable ───

          test "a label within its own width of each edge, and in a corner, lowers inside the drawing" {
              let text = "Edge label"
              let w = TextMetrics.width 4.0 text
              let lh = TextMetrics.lineHeight 4.0 1.2
              let style = Style3D.defaults |> Style3D.withFontSize 4.0

              let cases =
                  [ "right edge, start anchor", atScreen (100.0 - w * 0.5) 30.0, style, Some(Some TextAnchor.End)
                    "left edge, end anchor",
                    atScreen (w * 0.5) 30.0,
                    style |> Style3D.withTextAnchor TextAnchor.End,
                    Some(Some TextAnchor.Start)
                    "left edge, middle anchor",
                    atScreen (w * 0.25) 30.0,
                    style |> Style3D.withTextAnchor TextAnchor.Middle,
                    Some(Some TextAnchor.Middle)
                    "top edge", atScreen 40.0 (lh * 0.5), style, Some None
                    "bottom edge", atScreen 40.0 67.0, style, Some None
                    "top-right corner", atScreen (100.0 - w * 0.25) 1.0, style, Some(Some TextAnchor.End) ]

              for name, point, st, expectedAnchor in cases do
                  let labels =
                      lowerOneLabel flatCamera (Primitive3D.label point (TextSource.Literal text) (0.0, 2.0) st)

                  Expect.hasLength labels 1 $"{name}: one label"
                  let _, _, _, ds as label = labels.Head
                  assertInside name label

                  match expectedAnchor with
                  | Some a -> Expect.equal ds.TextAnchor a $"{name}: anchor"
                  | None -> ()
          }

          test "a flipped label mirrors its horizontal offset about its point" {
              let text = "Flip me"
              let w = TextMetrics.width 4.0 text
              let point = atScreen (100.0 - w * 0.5) 30.0

              let labels =
                  lowerOneLabel
                      flatCamera
                      (Primitive3D.label point (TextSource.Literal text) (3.0, 0.0) Style3D.defaults)

              let x, y, _, ds = labels.Head
              Expect.equal ds.TextAnchor (Some TextAnchor.End) "the start anchor flips to end"
              Expect.equal x (round3 (100.0 - w * 0.5 - 3.0)) "the offset is mirrored: 3 left of the point"
              Expect.equal y 30.0 "the baseline does not move"
          }

          test "a label wider than the drawing is aligned to the edge nearer its point" {
              let text = String.replicate 40 "W"

              let labels =
                  lowerOneLabel flatCamera (Primitive3D.labelText (atScreen 90.0 30.0) text Style3D.defaults)

              let x, _, _, ds = labels.Head
              let w = TextMetrics.width 4.0 text
              Expect.equal ds.TextAnchor None "no flip can make it fit, so the anchor is kept"
              Expect.equal x (round3 (100.0 - w)) "its right edge is the right edge, the edge nearer x 90"
          }

          test "a label whose anchor point is outside the drawing is placed as authored" {
              for sx, sy in [ 104.0, 30.0; -2.0, 30.0; 50.0, -1.5; 50.0, 70.0 ] do
                  let point = atScreen sx sy

                  let labels =
                      lowerOneLabel flatCamera (Primitive3D.labelText point "Outside" Style3D.defaults)

                  let x, y, _, ds = labels.Head
                  Expect.equal (x, y) (round3 sx, round3 sy) $"({sx}, {sy}): point plus offset, unmoved"
                  Expect.equal ds.TextAnchor None $"({sx}, {sy}): anchor unchanged"
          }

          test "a non-literal label is placed as authored" {
              let bound = TextSource.Bound(Binding.Static(Some "Bound text near the edge"))

              let labels =
                  lowerOneLabel flatCamera (Primitive3D.label (atScreen 99.0 0.5) bound (0.0, 0.0) Style3D.defaults)

              let x, y, t, ds = labels.Head
              Expect.equal (x, y) (99.0, 0.5) "a text the projection cannot know is not measured"

              Expect.isTrue
                  (match t with
                   | TextSource.Bound _ -> true
                   | _ -> false)
                  "the bound text is carried through"

              Expect.equal ds.TextAnchor None "anchor unchanged"
          }

          test "a scene whose labels are clear of every edge lowers as it did before the rule" {
              // Every label of the rich scene (three axis captions and P1) is clear of the edges.
              // The placements are the ones the lowering produced on the tree before the rule
              // (captured at 90060c15): a clear label still lowers to exactly them.
              let cam = Camera3D.defaults
              let scene = richScene None
              let spec = Project.project cam scene
              let lowered = labelsOf spec |> List.map (fun (x, y, _, ds) -> (x, y), ds.TextAnchor)

              Expect.equal
                  lowered
                  [ (90.419, 45.0), Some TextAnchor.Middle
                    (60.0, 13.39), Some TextAnchor.Middle
                    (75.372, 28.142), None
                    (60.0, 59.153), Some TextAnchor.Middle ]
                  "the rich scene's labels are unmoved"

              let p1 = (Project.projectPoint cam scene.ViewBox (Vec3.create 1.0 1.35 0.5)).Value

              Expect.equal
                  (round3 p1.Screen.X, round3 p1.Screen.Y)
                  (75.372, 28.142)
                  "P1 is its projected point, rounded"

              let axes =
                  Scene3D.create
                      labelViewBox
                      [ Primitive3D.Axes3D(Vec3.zero, 1.0, Some("x", "y", "z"), Style3D.defaults) ]
                  |> Project.project flatCamera
                  |> labelsOf
                  |> List.map (fun (x, y, _, ds) -> x, y, ds.TextAnchor)

              Expect.equal
                  axes
                  [ 51.12, 34.0, Some TextAnchor.Middle
                    50.0, 32.88, Some TextAnchor.Middle
                    50.0, 34.0, Some TextAnchor.Middle ]
                  "axis captions clear of the edges sit at 1.12 x length, middle-anchored"
          }

          test "exhibit viewport-3d: the ridge dimension label stays inside at the opening view" {
              let cam = viewportCamera -0.62

              // The fault, reproduced through the projection: start-anchored at x 92.216, it ran
              // past the right edge.
              let p = (Project.projectPoint cam labelViewBox ridgePoint).Value
              Expect.floatClose Accuracy.medium (round3 (p.Screen.X + 6.4)) 92.216 "reproduces the exhibit's x"
              Expect.floatClose Accuracy.medium (round3 p.Screen.Y) 30.45 "reproduces the exhibit's baseline"

              Expect.isGreaterThan
                  (p.Screen.X + 6.4 + TextMetrics.width 2.65 "Ridge 4.10 m")
                  100.0
                  "it crossed the edge"

              let labels = lowerOneLabel cam ridgeLabel
              let _, _, _, ds as label = labels.Head
              assertInside "Ridge 4.10 m" label
              Expect.equal ds.TextAnchor (Some TextAnchor.End) "flipped to the left of its point"
          }

          test "exhibits method-of-images and wavefront-trilateration: the e3 caption stays inside at the opening view" {
              for name, extent, faultY in [ "method-of-images", 3.0, -0.222; "wavefront-trilateration", 2.8, 2.332 ] do
                  // The fault, reproduced: the caption's baseline above the top edge, or its line
                  // box cut by it.
                  let tip = Vec3.scale (extent * 1.12) Vec3.unitZ
                  let p = (Project.projectPoint conformalCamera labelViewBox tip).Value
                  Expect.floatClose Accuracy.medium (round3 p.Screen.X) 50.0 $"{name}: reproduces the caption's x"

                  Expect.floatClose
                      Accuracy.medium
                      (round3 p.Screen.Y)
                      faultY
                      $"{name}: reproduces the caption's baseline"

                  Expect.isLessThan (p.Screen.Y - TextMetrics.lineHeight 2.8 1.2) 0.0 $"{name}: it crossed the top edge"

                  let labels = lowerOneLabel conformalCamera (conformalAxes extent)
                  Expect.hasLength labels 3 $"{name}: three captions"

                  for label in labels do
                      let _, _, t, _ = label
                      assertInside $"{name} {t}" label
          }

          test "the edge rule is stable: a fixed camera places a label one way, and a small orbit does not flicker it" {
              let once = lowerOneLabel (viewportCamera -0.62) ridgeLabel
              let again = lowerOneLabel (viewportCamera -0.62) ridgeLabel

              let placement (labels: (float * float * TextSource * DrawStyle) list) =
                  labels |> List.map (fun (x, y, _, ds) -> x, y, ds.TextAnchor)

              Expect.equal (placement once) (placement again) "the same camera lowers the same label"

              let anchors =
                  [ for i in -5 .. 5 -> -0.62 + float i * 0.004 ]
                  |> List.map (fun yaw ->
                      let label = (lowerOneLabel (viewportCamera yaw) ridgeLabel).Head
                      assertInside $"yaw {yaw}" label
                      let _, _, _, ds = label
                      ds.TextAnchor)
                  |> List.distinct

              Expect.equal anchors [ Some TextAnchor.End ] "one side across a small orbit about the opening view"
          } ]
