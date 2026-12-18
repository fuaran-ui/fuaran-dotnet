module Fuaran.UI.Tests.Drawing3DLabelCases

// ============================================================================
//  Phase 3195 (D83) — a 3D label that would cross the drawing's edge stays
//  readable, on both pipelines.
//
//  The scenes the .NET suite (`Drawing3DTests.fs`) lowers to check the edge
//  rule, and the placements they lower to. The Fable law harness
//  (`tests/fable-laws/Drawing3DLabelLaw.fs`) links this file and lowers the
//  same scenes under Fable, so the two pipelines are held to the same bytes.
//  No Expecto and no `System.IO` here: it must compile under Fable.
// ============================================================================

open System
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Drawing3D

/// The view box every case here is drawn in (the gallery's `0 0 100 68`).
let labelViewBox: ViewBox =
    { MinX = 0.0
      MinY = 0.0
      Width = 100.0
      Height = 68.0 }

/// A flat camera: world `(x, y)` lands at screen `(50 + x, 34 - y)`, so a test places a
/// label's point on the screen directly.
let flatCamera: Camera3D =
    Camera3D.defaults
    |> Camera3D.withOrient id
    |> Camera3D.withProjection (ProjectionMode.Orthographic 34.0)

let atScreen (sx: float) (sy: float) : Vec3 = Vec3.create (sx - 50.0) (34.0 - sy) 0.0

let labelsOf (spec: DrawingSpec) : (float * float * TextSource * DrawStyle) list =
    spec.Shapes
    |> List.choose (function
        | Shape.Label(x, y, t, ds) -> Some(x, y, t, ds)
        | _ -> None)

/// The labels a one-primitive scene lowers to, through `cam`.
let lowerOneLabel (cam: Camera3D) (prim: Primitive3D) =
    Scene3D.create labelViewBox [ prim ] |> Project.project cam |> labelsOf

/// The lowering's own 3-dp rounding.
let round3 (v: float) =
    let r = floor (v * 1000.0 + 0.5) / 1000.0
    if r = 0.0 then 0.0 else r

/// `viewport-3d` at its opening view: `Camera3D.orientYawPitch`, the portal frame's
/// `Ridge 4.10 m` dimension label, start-anchored 6.4 right of its point at font 2.65.
let viewportCamera (yaw: float) : Camera3D =
    Camera3D.defaults
    |> Camera3D.withTarget (Vec3.create 0.0 1.8 0.0)
    |> Camera3D.withDistance 15.0
    |> Camera3D.withProjection (ProjectionMode.Perspective 36.0)
    |> Camera3D.withOrient (Camera3D.orientYawPitch yaw 0.42)
    |> Camera3D.applyPanZoom 0.0 0.0 1.0

let ridgePoint = Vec3.create 4.32 (4.1 * 0.55) 2.8

let ridgeLabel =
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
let conformalCamera: Camera3D =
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

let conformalAxes (extent: float) =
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


/// One lowered label's placement, as both pipelines print it.
let placementLine (name: string) (x: float, y: float, _: TextSource, ds: DrawStyle) : string =
    let anchor =
        match ds.TextAnchor with
        | Some TextAnchor.Start -> "start"
        | Some TextAnchor.Middle -> "middle"
        | Some TextAnchor.End -> "end"
        | None -> "none"

    sprintf "LABEL3D %s x=%.3f y=%.3f anchor=%s" name x y anchor

/// The scenes the law lowers: a label at each edge and in a corner of a flat view,
/// one whose point is outside, and the three exhibits' opening views.
let cases: (string * Camera3D * Primitive3D) list =
    let style = Style3D.defaults |> Style3D.withFontSize 4.0
    let text = TextSource.Literal "Edge label"
    let w = TextMetrics.width 4.0 "Edge label"
    let lh = TextMetrics.lineHeight 4.0 1.2

    [ "right", flatCamera, Primitive3D.label (atScreen (100.0 - w * 0.5) 30.0) text (0.0, 2.0) style
      "left",
      flatCamera,
      Primitive3D.label (atScreen (w * 0.5) 30.0) text (0.0, 2.0) (style |> Style3D.withTextAnchor TextAnchor.End)
      "left-middle",
      flatCamera,
      Primitive3D.label (atScreen (w * 0.25) 30.0) text (0.0, 2.0) (style |> Style3D.withTextAnchor TextAnchor.Middle)
      "top", flatCamera, Primitive3D.label (atScreen 40.0 (lh * 0.5)) text (0.0, 2.0) style
      "bottom", flatCamera, Primitive3D.label (atScreen 40.0 67.0) text (0.0, 2.0) style
      "corner", flatCamera, Primitive3D.label (atScreen (100.0 - w * 0.25) 1.0) text (0.0, 2.0) style
      "outside", flatCamera, Primitive3D.labelText (atScreen 104.0 30.0) "Outside" style
      "viewport-3d", viewportCamera -0.62, ridgeLabel
      "method-of-images", conformalCamera, conformalAxes 3.0
      "wavefront-trilateration", conformalCamera, conformalAxes 2.8 ]

/// Three labels whose points project to the same screen position and one nearby: with no
/// placement step every box lies on its neighbour's.
let crowdedScene: Scene3D =
    let style = Style3D.defaults |> Style3D.withFontSize 4.0

    let label (sx: float) (sy: float) (t: string) =
        Primitive3D.labelText (atScreen sx sy) t style

    Scene3D.create
        labelViewBox
        [ label 40.0 30.0 "Alpha"
          label 40.0 30.0 "Beta"
          label 42.0 31.0 "Gamma"
          label 70.0 30.0 "Far" ]

/// Every case's placement lines, in order.
let placementLines () : string list =
    let crowded =
        crowdedScene
        |> Project.project flatCamera
        |> labelsOf
        |> List.map (placementLine "crowded")

    let single =
        cases
        |> List.collect (fun (name, cam, prim) ->
            Scene3D.create labelViewBox [ prim ]
            |> Project.project cam
            |> labelsOf
            |> List.map (placementLine name))

    single @ crowded

/// What both pipelines must print, captured from the .NET lowering.
let expected: string list =
    [ "LABEL3D right x=90.320 y=32.000 anchor=end"
      "LABEL3D left x=9.680 y=32.000 anchor=start"
      "LABEL3D left-middle x=9.680 y=32.000 anchor=middle"
      "LABEL3D top x=40.000 y=4.800 anchor=none"
      "LABEL3D bottom x=40.000 y=68.000 anchor=none"
      "LABEL3D corner x=95.160 y=4.800 anchor=end"
      "LABEL3D outside x=104.000 y=30.000 anchor=none"
      "LABEL3D viewport-3d x=79.416 y=30.450 anchor=end"
      "LABEL3D method-of-images x=64.989 y=24.671 anchor=middle"
      "LABEL3D method-of-images x=50.000 y=3.360 anchor=middle"
      "LABEL3D method-of-images x=82.296 y=42.628 anchor=middle"
      "LABEL3D wavefront-trilateration x=64.156 y=25.190 anchor=middle"
      "LABEL3D wavefront-trilateration x=50.000 y=3.360 anchor=middle"
      "LABEL3D wavefront-trilateration x=79.819 y=41.966 anchor=middle"
      "LABEL3D crowded x=40.000 y=30.000 anchor=none"
      "LABEL3D crowded x=40.000 y=34.800 anchor=none"
      "LABEL3D crowded x=42.000 y=40.600 anchor=none"
      "LABEL3D crowded x=70.000 y=30.000 anchor=none" ]
