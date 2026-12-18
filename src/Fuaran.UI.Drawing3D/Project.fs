namespace Fuaran.UI.Drawing3D

open System
open Fuaran.UI
open Fuaran.UI.Types

/// Projected 2D coordinates and camera-space depth/scale of a single 3D point.
type ProjectedPoint =
    {
        /// Projected 2D point in the target `ViewBox` user space.
        Screen: DrawPoint
        /// Camera-space forward depth (`> 0` in front of the viewer eye).
        Depth: float
        /// Local world-to-viewBox uniform scale factor at `Depth`.
        Scale: float
    }

/// Pure, deterministic 3D-to-`DrawingSpec` lowering engine.
[<RequireQualifiedAccess>]
module Project =
    type private CamPoint = { Cx: float; Cy: float; Depth: float }

    let inline private staticVal (v: 'T) : Binding<'T> = Binding.Static(Some v)

    type private RenderItem =
        { Depth: float
          Order: int
          Shape: Shape }

    let private sanitizeViewBox (vb: ViewBox) : ViewBox =
        if
            Limits.isFinite vb.MinX
            && Limits.isFinite vb.MinY
            && Limits.isFinite vb.Width
            && Limits.isFinite vb.Height
            && vb.Width > 0.0
            && vb.Height > 0.0
        then
            vb
        else
            Limits.defaultViewBox

    /// Deterministic 3-dp round-half-up eliminating `-0.0` and float representation jitter
    /// across .NET and Fable runtimes.
    let private roundCoord (v: float) : float =
        if not (Limits.isFinite v) then
            0.0
        else
            let r = floor (v * 1000.0 + 0.5) / 1000.0
            if r = 0.0 then 0.0 else r

    let private roundPoint (p: DrawPoint) : DrawPoint =
        { X = roundCoord p.X
          Y = roundCoord p.Y }

    let private toCamPoint (cam: Camera3D) (distance: float) (target: Vec3) (p: Vec3) : CamPoint option =
        if not (Vec3.isFinite p) then
            None
        else
            let rel = Vec3.sub p target
            let r = cam.Orient rel

            if Vec3.isFinite r then
                let depth = distance - r.Z

                if Limits.isFinite depth then
                    Some { Cx = r.X; Cy = r.Y; Depth = depth }
                else
                    None
            else
                None

    let private toCamVector (cam: Camera3D) (v: Vec3) : Vec3 =
        if not (Vec3.isFinite v) then
            Vec3.unitZ
        else
            let o0 =
                let probed = cam.Orient Vec3.zero
                if Vec3.isFinite probed then probed else Vec3.zero

            let r = cam.Orient v

            if Vec3.isFinite r then Vec3.sub r o0 else Vec3.unitZ

    let private scaleAtDepth (mode: ProjectionMode) (viewBox: ViewBox) (zoom: float) (depth: float) : float option =
        match mode with
        | ProjectionMode.Perspective fovYDeg ->
            if not (Limits.isFinite depth) || depth <= 0.0 then
                None
            else
                let clampedFov = Limits.clampFinite Limits.minFovYDeg Limits.maxFovYDeg 45.0 fovYDeg

                let halfTan = tan (clampedFov * Math.PI / 360.0)
                let denom = halfTan * depth

                if Limits.isFinite denom && denom > 1e-12 then
                    let s = (viewBox.Height * 0.5 * zoom) / denom
                    if Limits.isFinite s && s > 0.0 then Some s else None
                else
                    None
        | ProjectionMode.Orthographic halfHeight ->
            let hh =
                if Limits.isFinite halfHeight && halfHeight > 1e-6 then
                    halfHeight
                else
                    4.0

            let s = (viewBox.Height * 0.5 * zoom) / hh
            if Limits.isFinite s && s > 0.0 then Some s else None

    let private projectCamPoint
        (mode: ProjectionMode)
        (viewBox: ViewBox)
        (zoom: float)
        (nearPlane: float)
        (cp: CamPoint)
        : ProjectedPoint option =
        if cp.Depth < nearPlane then
            None
        else
            scaleAtDepth mode viewBox zoom cp.Depth
            |> Option.bind (fun scale ->
                let cx = viewBox.MinX + viewBox.Width * 0.5
                let cy = viewBox.MinY + viewBox.Height * 0.5
                let sx = cx + cp.Cx * scale
                let sy = cy - cp.Cy * scale

                if Limits.isFinite sx && Limits.isFinite sy then
                    Some
                        { Screen = { X = sx; Y = sy }
                          Depth = cp.Depth
                          Scale = scale }
                else
                    None)

    /// Project a single world-space 3D point into `viewBox` user space without
    /// coordinate rounding. Returns `None` when non-finite or behind `NearPlane`.
    let projectPointRaw (cam: Camera3D) (viewBox: ViewBox) (point: Vec3) : ProjectedPoint option =
        let vb = sanitizeViewBox viewBox
        let dist = Camera3D.effectiveDistance cam
        let zoom = Camera3D.effectiveZoom cam
        let nearPlane = Camera3D.effectiveNearPlane cam
        let target = if Vec3.isFinite cam.Target then cam.Target else Vec3.zero

        toCamPoint cam dist target point
        |> Option.bind (projectCamPoint cam.Projection vb zoom nearPlane)

    /// Project a single world-space 3D point into `viewBox` user space with
    /// deterministic 3-dp coordinate rounding.
    let projectPoint (cam: Camera3D) (viewBox: ViewBox) (point: Vec3) : ProjectedPoint option =
        projectPointRaw cam viewBox point
        |> Option.map (fun p -> { p with Screen = roundPoint p.Screen })

    /// Clip a camera-space segment against `Depth >= nearPlane`.
    /// Returns `(clippedA, clippedB, finishClipped)`.
    let private clipSegmentNear (nearPlane: float) (a: CamPoint) (b: CamPoint) : (CamPoint * CamPoint * bool) option =
        let aIn = a.Depth >= nearPlane
        let bIn = b.Depth >= nearPlane

        match aIn, bIn with
        | false, false -> None
        | true, true -> Some(a, b, false)
        | true, false ->
            let denom = b.Depth - a.Depth

            if abs denom < 1e-12 then
                None
            else
                let t = Limits.clampFinite 0.0 1.0 0.0 ((nearPlane - a.Depth) / denom)

                let clippedB =
                    { Cx = a.Cx + (b.Cx - a.Cx) * t
                      Cy = a.Cy + (b.Cy - a.Cy) * t
                      Depth = nearPlane }

                Some(a, clippedB, true)
        | false, true ->
            let denom = b.Depth - a.Depth

            if abs denom < 1e-12 then
                None
            else
                let t = Limits.clampFinite 0.0 1.0 0.0 ((nearPlane - a.Depth) / denom)

                let clippedA =
                    { Cx = a.Cx + (b.Cx - a.Cx) * t
                      Cy = a.Cy + (b.Cy - a.Cy) * t
                      Depth = nearPlane }

                Some(clippedA, b, false)

    /// Sutherland-Hodgman single-plane polygon clip against `Depth >= nearPlane`.
    let private clipPolygonNear (nearPlane: float) (pts: CamPoint list) : CamPoint list =
        match pts with
        | []
        | [ _ ]
        | [ _; _ ] -> []
        | _ :: _ ->
            let intersect (a: CamPoint) (b: CamPoint) : CamPoint =
                let denom = b.Depth - a.Depth

                let t =
                    if abs denom < 1e-12 then
                        0.0
                    else
                        Limits.clampFinite 0.0 1.0 0.0 ((nearPlane - a.Depth) / denom)

                { Cx = a.Cx + (b.Cx - a.Cx) * t
                  Cy = a.Cy + (b.Cy - a.Cy) * t
                  Depth = nearPlane }

            let rec loop (prev: CamPoint) (remaining: CamPoint list) (acc: CamPoint list) =
                match remaining with
                | [] -> List.rev acc
                | curr :: rest ->
                    let prevIn = prev.Depth >= nearPlane
                    let currIn = curr.Depth >= nearPlane

                    let nextAcc =
                        match prevIn, currIn with
                        | true, true -> curr :: acc
                        | true, false -> intersect prev curr :: acc
                        | false, true -> curr :: intersect prev curr :: acc
                        | false, false -> acc

                    loop curr rest nextAcc

            let last = List.last pts
            loop last pts []

    /// Compute a camera-space Lambertian directional shading factor in `[0.2, 1.0]`.
    let directionalIntensity (lightDir: Vec3) (cameraNormal: Vec3) (doubleSided: bool) : float =
        let l = Vec3.normalize Scene3D.defaultLightDirection lightDir
        let n = Vec3.normalize Vec3.unitZ cameraNormal
        let ndl = Vec3.dot n l
        let diffuse = if doubleSided then abs ndl else max 0.0 ndl
        Limits.clampFinite 0.2 1.0 0.7 (0.35 + 0.65 * diffuse)

    let private tryParseHexDigit (c: char) : int option =
        if c >= '0' && c <= '9' then Some(int c - int '0')
        elif c >= 'a' && c <= 'f' then Some(10 + int c - int 'a')
        elif c >= 'A' && c <= 'F' then Some(10 + int c - int 'A')
        else None

    let private tryParseHexByte (hi: char) (lo: char) : int option =
        match tryParseHexDigit hi, tryParseHexDigit lo with
        | Some a, Some b -> Some(a * 16 + b)
        | _ -> None

    let private toHexByte (v: int) : string =
        let clamped = Limits.clampInt 0 255 v
        let digits = "0123456789abcdef"
        string digits[clamped / 16] + string digits[clamped % 16]

    let private tryParseRgbChannel (s: string) : int option =
        let trimmed = s.Trim()

        if String.IsNullOrEmpty trimmed then
            None
        else
            let mutable acc = 0
            let mutable ok = true

            for ch in trimmed do
                if ch >= '0' && ch <= '9' then
                    acc <- acc * 10 + (int ch - int '0')

                    if acc > 999 then
                        ok <- false
                else
                    ok <- false

            if ok then Some(Limits.clampInt 0 255 acc) else None

    /// Modulate a `#rrggbb`, `#rgb`, or `rgb(r, g, b)` paint string by a shading
    /// `intensity` factor (clamped to `[0.0, 2.0]`). Non-literal paint strings
    /// such as `var(--token)` or named colours pass through unchanged.
    let shadeColor (intensity: float) (color: string) : string =
        if String.IsNullOrWhiteSpace color || not (Limits.isFinite intensity) then
            color
        else
            let factor = Limits.clampFinite 0.0 2.0 1.0 intensity
            let trimmed = color.Trim()

            let scaleChannel (c: int) =
                if factor <= 1.0 then
                    int (floor (float c * factor + 0.5)) |> Limits.clampInt 0 255
                else
                    let boost = factor - 1.0
                    let lifted = float c + (255.0 - float c) * boost
                    int (floor (lifted + 0.5)) |> Limits.clampInt 0 255

            if trimmed.StartsWith("#", StringComparison.Ordinal) && trimmed.Length = 7 then
                match
                    tryParseHexByte trimmed[1] trimmed[2],
                    tryParseHexByte trimmed[3] trimmed[4],
                    tryParseHexByte trimmed[5] trimmed[6]
                with
                | Some r, Some g, Some b ->
                    "#"
                    + toHexByte (scaleChannel r)
                    + toHexByte (scaleChannel g)
                    + toHexByte (scaleChannel b)
                | _ -> color
            elif trimmed.StartsWith("#", StringComparison.Ordinal) && trimmed.Length = 4 then
                match tryParseHexDigit trimmed[1], tryParseHexDigit trimmed[2], tryParseHexDigit trimmed[3] with
                | Some r, Some g, Some b ->
                    "#"
                    + toHexByte (scaleChannel (r * 17))
                    + toHexByte (scaleChannel (g * 17))
                    + toHexByte (scaleChannel (b * 17))
                | _ -> color
            elif
                trimmed.StartsWith("rgb(", StringComparison.OrdinalIgnoreCase)
                && trimmed.EndsWith(")", StringComparison.Ordinal)
            then
                let inner = trimmed.Substring(4, trimmed.Length - 5)
                let parts = inner.Split ','

                if parts.Length = 3 then
                    match tryParseRgbChannel parts[0], tryParseRgbChannel parts[1], tryParseRgbChannel parts[2] with
                    | Some r, Some g, Some b -> $"rgb({scaleChannel r}, {scaleChannel g}, {scaleChannel b})"
                    | _ -> color
                else
                    color
            else
                color

    let private depthFadeFactor (distance: float) (depth: float) : float =
        if
            not (Limits.isFinite distance)
            || distance <= 1e-6
            || not (Limits.isFinite depth)
        then
            1.0
        else
            let ratio = depth / distance
            Limits.clampFinite 0.25 1.0 1.0 (1.35 - 0.35 * ratio)

    let private toDrawStyle
        (fillOverride: string option)
        (strokeOverride: string option)
        (opacityScale: float)
        (style: Style3D)
        : DrawStyle =
        let fill =
            match fillOverride with
            | Some _ as f -> f
            | None -> style.Fill

        let stroke =
            match strokeOverride with
            | Some _ as s -> s
            | None -> style.Stroke

        let combinedOpacity =
            let baseAlpha = style.Opacity |> Option.defaultValue 1.0
            let alpha = Limits.clampFinite 0.0 1.0 1.0 (baseAlpha * opacityScale)

            if style.Opacity.IsSome || opacityScale < 0.999 then
                Some(roundCoord alpha)
            else
                None

        { Defaults.drawStyle with
            Fill = fill |> Option.map staticVal
            Stroke = stroke |> Option.map staticVal
            StrokeWidth =
                style.StrokeWidth
                |> Option.filter (fun w -> Limits.isFinite w && w >= 0.0)
                |> Option.map (roundCoord >> staticVal)
            Opacity = combinedOpacity |> Option.map staticVal
            FontSize =
                style.FontSize
                |> Option.filter (fun s -> Limits.isFinite s && s > 0.0)
                |> Option.map roundCoord
            FontFamily = style.FontFamily
            TextAnchor = style.TextAnchor
            Emphasis = style.Emphasis
            Tip = style.Tip
            MarkId = style.MarkId }

    /// Convert a 2D polyline into a bounded list of `CurveCommand` dashes.
    let private buildDashedCommands (dashLen: float) (gapLen: float) (points: DrawPoint list) : CurveCommand list =
        if
            not (
                Limits.isFinite dashLen
                && Limits.isFinite gapLen
                && dashLen > 0.0
                && gapLen > 0.0
            )
        then
            []
        else
            let mutable cmds: CurveCommand list = []
            let mutable emittedDashes = 0
            let mutable totalSteps = 0
            let maxSteps = Limits.maxDashSegments * 4
            let mutable drawing = true
            let mutable remainingPhase = dashLen

            let pairs =
                match points with
                | []
                | [ _ ] -> []
                | _ -> List.pairwise points

            for p0, p1 in pairs do
                if emittedDashes < Limits.maxDashSegments && totalSteps < maxSteps then
                    let dx = p1.X - p0.X
                    let dy = p1.Y - p0.Y
                    let segLen = sqrt (dx * dx + dy * dy)

                    if Limits.isFinite segLen && segLen > 1e-6 then
                        let ux = dx / segLen
                        let uy = dy / segLen
                        let mutable walked = 0.0

                        while walked < segLen - 1e-6
                              && emittedDashes < Limits.maxDashSegments
                              && totalSteps < maxSteps do
                            totalSteps <- totalSteps + 1
                            let step = min (segLen - walked) remainingPhase

                            let startPt =
                                roundPoint
                                    { X = p0.X + ux * walked
                                      Y = p0.Y + uy * walked }

                            let endPt =
                                roundPoint
                                    { X = p0.X + ux * (walked + step)
                                      Y = p0.Y + uy * (walked + step) }

                            if drawing then
                                cmds <- CurveCommand.LineTo endPt :: CurveCommand.MoveTo startPt :: cmds
                                emittedDashes <- emittedDashes + 1

                            walked <- walked + step
                            remainingPhase <- remainingPhase - step

                            if remainingPhase <= 1e-6 then
                                drawing <- not drawing
                                remainingPhase <- if drawing then dashLen else gapLen

            List.rev cmds

    let private emitStrokeRun (points: DrawPoint list) (style: Style3D) (drawStyle: DrawStyle) : Shape option =
        match points with
        | []
        | [ _ ] -> None
        | [ a; b ] ->
            match style.DashPattern with
            | Some(dashLen, gapLen) ->
                match buildDashedCommands dashLen gapLen [ a; b ] with
                | [] -> None
                | cmds ->
                    Some(
                        Shape.Curve(
                            cmds,
                            { drawStyle with
                                Fill = Some(staticVal "none") }
                        )
                    )
            | None ->
                let ra = roundPoint a
                let rb = roundPoint b
                Some(Shape.Line(ra.X, ra.Y, rb.X, rb.Y, drawStyle))
        | _ ->
            match style.DashPattern with
            | Some(dashLen, gapLen) ->
                match buildDashedCommands dashLen gapLen points with
                | [] -> None
                | cmds ->
                    Some(
                        Shape.Curve(
                            cmds,
                            { drawStyle with
                                Fill = Some(staticVal "none") }
                        )
                    )
            | None ->
                let rounded = points |> List.map roundPoint

                Some(
                    Shape.Polyline(
                        rounded,
                        { drawStyle with
                            Fill = Some(staticVal "none") }
                    )
                )

    /// Project a bounded list of 3D polyline points with near-plane clipping into
    /// contiguous visible 2D runs with their mean depth.
    let private projectClippedRuns
        (cam: Camera3D)
        (dist: float)
        (target: Vec3)
        (vb: ViewBox)
        (zoom: float)
        (nearPlane: float)
        (points: Vec3 list)
        : (DrawPoint list * float) list =
        let camPts =
            points
            |> List.truncate Limits.maxPolylinePoints
            |> List.map (toCamPoint cam dist target)

        let mutable runs: (DrawPoint list * float) list = []
        let mutable currentPts: DrawPoint list = []
        let mutable depthSum = 0.0
        let mutable depthCount = 0

        let flushRun () =
            if depthCount >= 2 then
                runs <- (List.rev currentPts, depthSum / float depthCount) :: runs

            currentPts <- []
            depthSum <- 0.0
            depthCount <- 0

        for aOpt, bOpt in List.pairwise camPts do
            match aOpt, bOpt with
            | Some a, Some b ->
                match clipSegmentNear nearPlane a b with
                | None -> flushRun ()
                | Some(ca, cb, finishClipped) ->
                    match
                        projectCamPoint cam.Projection vb zoom nearPlane ca,
                        projectCamPoint cam.Projection vb zoom nearPlane cb
                    with
                    | Some pa, Some pb ->
                        if List.isEmpty currentPts then
                            currentPts <- [ pb.Screen; pa.Screen ]
                            depthSum <- pa.Depth + pb.Depth
                            depthCount <- 2
                        else
                            currentPts <- pb.Screen :: currentPts
                            depthSum <- depthSum + pb.Depth
                            depthCount <- depthCount + 1

                        if finishClipped then
                            flushRun ()
                    | _ -> flushRun ()
            | _ -> flushRun ()

        flushRun ()
        List.rev runs

    let private arrowShape
        (pStart: DrawPoint)
        (pEnd: DrawPoint)
        (headLength: float)
        (showHead: bool)
        (style: Style3D)
        (drawStyle: DrawStyle)
        : Shape option =
        match emitStrokeRun [ pStart; pEnd ] style drawStyle with
        | None -> None
        | Some shaft ->
            let dx = pEnd.X - pStart.X
            let dy = pEnd.Y - pStart.Y
            let len = sqrt (dx * dx + dy * dy)
            let clampedHead = Limits.clampFinite 0.0 30.0 3.2 headLength

            if not showHead || not (Limits.isFinite len) || len <= 1e-4 || clampedHead <= 1e-4 then
                Some shaft
            else
                let effHead = min clampedHead (len * 0.45)
                let ux = dx / len
                let uy = dy / len
                let px = -uy
                let py = ux
                let halfW = effHead * 0.38

                let basePt: DrawPoint =
                    { X = pEnd.X - ux * effHead
                      Y = pEnd.Y - uy * effHead }

                let leftWing =
                    roundPoint
                        { X = basePt.X + px * halfW
                          Y = basePt.Y + py * halfW }

                let rightWing =
                    roundPoint
                        { X = basePt.X - px * halfW
                          Y = basePt.Y - py * halfW }

                let tip = roundPoint pEnd

                let headFill =
                    match style.Fill with
                    | Some f -> Some f
                    | None -> style.Stroke

                let headStyle =
                    { drawStyle with
                        Fill = headFill |> Option.map staticVal
                        Stroke = None }

                let head = Shape.Polygon([ tip; leftWing; rightWing ], headStyle)
                Some(Shape.Group([ shaft; head ], Defaults.drawStyle))

    /// The default label font size in drawing units, as `Label3D` and `Axes3D` lower it.
    [<Literal>]
    let private defaultLabelFontSize = 4.0

    /// One text line's height as a multiple of the font size: the chart lowering's
    /// default `TextLineHeightFactor`, the line a label's box is measured by (D83).
    [<Literal>]
    let private labelLineHeightFactor = 1.2

    /// The edge rule (D83), one function for `Label3D` and the `Axes3D` captions.
    /// `labelled` is the projected point the label names (a `Label3D`'s position, an
    /// axis's tip) and `at` the authored position of its text (that point plus the
    /// author's offset, or the caption point past the tip). A `TextSource.Literal`
    /// whose labelled point lies inside `vb` is measured with `TextMetrics` (its box:
    /// the width placed by the anchor, one line above the baseline). A box crossing the
    /// left or right edge flips its anchor to the other side of the labelled point,
    /// mirroring its horizontal offset; one that still crosses, or a middle-anchored
    /// one, is pulled inside by the least distance (a box wider than the drawing aligns
    /// to the edge nearer the labelled point). A box crossing the top or bottom is
    /// pulled inside that edge. Returns the unrounded `(x, y)` and the anchor; a label
    /// clear of every edge, a labelled point outside `vb` or a non-literal text returns
    /// `at` and `anchor` unchanged, so it lowers to the bytes it lowered to before.
    let private placeLabel
        (vb: ViewBox)
        (labelled: DrawPoint)
        (at: DrawPoint)
        (anchor: TextAnchor option)
        (fontSize: float)
        (text: TextSource)
        : float * float * TextAnchor option =
        let minX, maxX = vb.MinX, vb.MinX + vb.Width
        let minY, maxY = vb.MinY, vb.MinY + vb.Height

        let labelledInside =
            labelled.X >= minX
            && labelled.X <= maxX
            && labelled.Y >= minY
            && labelled.Y <= maxY

        match text with
        | TextSource.Literal s when labelledInside && not (String.IsNullOrEmpty s) ->
            let w = TextMetrics.width fontSize s
            let lh = TextMetrics.lineHeight fontSize labelLineHeightFactor

            let leftOf (a: TextAnchor option) (x: float) =
                match a with
                | Some TextAnchor.Middle -> x - w * 0.5
                | Some TextAnchor.End -> x - w
                | _ -> x

            let fitsX (a: TextAnchor option) (x: float) =
                let l = leftOf a x
                l >= minX && l + w <= maxX

            let x, a =
                if fitsX anchor at.X then
                    at.X, anchor
                else
                    let mirrored = 2.0 * labelled.X - at.X

                    let flipped =
                        match anchor with
                        | Some TextAnchor.Middle -> None
                        | Some TextAnchor.End -> Some(Some TextAnchor.Start)
                        | _ -> Some(Some TextAnchor.End)

                    match flipped with
                    | Some fa when fitsX fa mirrored -> mirrored, fa
                    | _ ->
                        let l = leftOf anchor at.X

                        let shift =
                            if w > vb.Width then
                                if labelled.X - minX <= maxX - labelled.X then
                                    minX - l
                                else
                                    maxX - (l + w)
                            elif l < minX then
                                minX - l
                            else
                                maxX - (l + w)

                        at.X + shift, anchor

            let y =
                if at.Y - lh < minY then minY + lh
                elif at.Y > maxY then maxY
                else at.Y

            x, y, a
        | _ -> at.X, at.Y, anchor

    /// A label's font size as the lowering measures it: the style's when it is a
    /// usable size, else the default.
    let private labelFontSize (style: Style3D) : float =
        style.FontSize
        |> Option.filter (fun s -> Limits.isFinite s && s > 0.0)
        |> Option.defaultValue defaultLabelFontSize

    /// The box a lowered literal label occupies: left, top, right, bottom, measured as
    /// `placeLabel` measures it. `None` for a non-literal text.
    let private labelBox (x: float) (y: float) (text: TextSource) (ds: DrawStyle) =
        match text with
        | TextSource.Literal s when not (String.IsNullOrEmpty s) ->
            let fs =
                ds.FontSize
                |> Option.filter (fun f -> Limits.isFinite f && f > 0.0)
                |> Option.defaultValue defaultLabelFontSize

            let w = TextMetrics.width fs s

            let left =
                match ds.TextAnchor with
                | Some TextAnchor.Middle -> x - w * 0.5
                | Some TextAnchor.End -> x - w
                | _ -> x

            Some(left, y - TextMetrics.lineHeight fs labelLineHeightFactor, left + w, y)
        | _ -> None

    /// The most line steps a label is moved from its anchor to clear its neighbours.
    [<Literal>]
    let private maxLabelNudge = 8

    /// Keep lowered labels from drawing on top of one another. Labels are taken in
    /// authored order; one whose box crosses a label already placed is moved down, then
    /// up, by whole line heights (one, then two, ...) to the first slot that is inside
    /// the view box and clear of every placed box. Nothing is dropped: a label no slot
    /// frees stays where it was. A label that overlaps nothing is returned unchanged,
    /// so a scene without crowding lowers to the bytes it lowered to before.
    let private separateLabels (vb: ViewBox) (items: RenderItem list) : RenderItem list =
        let minY, maxY = vb.MinY, vb.MinY + vb.Height

        // Boxes that touch are clear; the tolerance is the lowering's 3-dp rounding.
        let eps = 1e-3

        let crosses (l1: float, t1: float, r1: float, b1: float) (l2: float, t2: float, r2: float, b2: float) =
            l1 < r2 - eps && l2 < r1 - eps && t1 < b2 - eps && t2 < b1 - eps

        let placed: (float * float * float * float) list ref = ref []

        let free (box: float * float * float * float) =
            placed.Value |> List.forall (fun other -> not (crosses box other))

        items
        |> List.sortBy _.Order
        |> List.map (fun item ->
            match item.Shape with
            | Shape.Label(x, y, text, ds) ->
                match labelBox x y text ds with
                | None -> item
                | Some(l, t, r, b) ->
                    if free (l, t, r, b) then
                        placed.Value <- (l, t, r, b) :: placed.Value
                        item
                    else
                        let lh = b - t

                        let candidates =
                            [ for k in 1..maxLabelNudge do
                                  yield float k * lh
                                  yield -(float k) * lh ]
                            |> List.filter (fun dy -> t + dy >= minY && b + dy <= maxY)
                            |> List.tryFind (fun dy -> free (l, t + dy, r, b + dy))

                        match candidates with
                        | Some dy ->
                            placed.Value <- (l, t + dy, r, b + dy) :: placed.Value

                            { item with
                                Shape = Shape.Label(x, roundCoord (y + dy), text, ds) }
                        | None ->
                            placed.Value <- (l, t, r, b) :: placed.Value
                            item
            | _ -> item)

    /// Lower a `Scene3D` through `cam` into a canonical, finite-coordinate
    /// `Fuaran.UI.Types.DrawingSpec` sorted deterministically by painter's algorithm.
    let project (cam: Camera3D) (scene: Scene3D) : DrawingSpec =
        let vb = sanitizeViewBox scene.ViewBox
        let dist = Camera3D.effectiveDistance cam
        let zoom = Camera3D.effectiveZoom cam
        let nearPlane = Camera3D.effectiveNearPlane cam
        let target = if Vec3.isFinite cam.Target then cam.Target else Vec3.zero

        let lightDir =
            scene.LightDirection
            |> Option.defaultValue Scene3D.defaultLightDirection
            |> Vec3.normalize Scene3D.defaultLightDirection

        let mutable items: RenderItem list = []
        let mutable nextOrder = 0

        let push (depth: float) (shape: Shape) =
            if Limits.isFinite depth then
                items <-
                    { Depth = depth
                      Order = nextOrder
                      Shape = shape }
                    :: items

                nextOrder <- nextOrder + 1

        let opacityScaleFor (style: Style3D) (depth: float) =
            if style.DepthFade then depthFadeFactor dist depth else 1.0

        let projectPolygon (vertices: Vec3 list) (normalOverride: Vec3 option) (style: Style3D) =
            let finiteVerts =
                vertices |> List.truncate Limits.maxPolygonVertices |> List.filter Vec3.isFinite

            if finiteVerts.Length >= 3 then
                let camVerts = finiteVerts |> List.choose (toCamPoint cam dist target)

                if camVerts.Length >= 3 then
                    let camNormal =
                        match normalOverride with
                        | Some worldN -> Vec3.normalize Vec3.unitZ (toCamVector cam worldN)
                        | None ->
                            let v0 = finiteVerts[0]
                            let v1 = finiteVerts[1]
                            let v2 = finiteVerts[2]
                            let worldN = Vec3.cross (Vec3.sub v1 v0) (Vec3.sub v2 v0)
                            Vec3.normalize Vec3.unitZ (toCamVector cam worldN)

                    if not (style.BackFaceCull && camNormal.Z <= 0.0) then
                        let clipped = clipPolygonNear nearPlane camVerts

                        if clipped.Length >= 3 then
                            let projected =
                                clipped |> List.choose (projectCamPoint cam.Projection vb zoom nearPlane)

                            if projected.Length >= 3 then
                                let meanDepth = (projected |> List.sumBy _.Depth) / float projected.Length
                                let pts = projected |> List.map (_.Screen >> roundPoint)

                                let shadedFill =
                                    if style.Shaded then
                                        let intensity = directionalIntensity lightDir camNormal (not style.BackFaceCull)

                                        style.Fill |> Option.map (shadeColor intensity)
                                    else
                                        style.Fill

                                let ds = toDrawStyle shadedFill None (opacityScaleFor style meanDepth) style
                                push meanDepth (Shape.Polygon(pts, ds))

        let lowerPrimitive (prim: Primitive3D) =
            match prim with
            | Primitive3D.Point3D(pos, radius, style) ->
                match
                    toCamPoint cam dist target pos
                    |> Option.bind (projectCamPoint cam.Projection vb zoom nearPlane)
                with
                | Some p ->
                    let r = Limits.clampFinite 0.0 (max vb.Width vb.Height) 1.5 radius
                    let pt = roundPoint p.Screen
                    let fill = style.Fill |> Option.orElse style.Stroke
                    let ds = toDrawStyle fill None (opacityScaleFor style p.Depth) style
                    push p.Depth (Shape.Circle(pt.X, pt.Y, roundCoord r, ds))
                | None -> ()

            | Primitive3D.Segment3D(a, b, style) ->
                match toCamPoint cam dist target a, toCamPoint cam dist target b with
                | Some ca, Some cb ->
                    match clipSegmentNear nearPlane ca cb with
                    | Some(c0, c1, _) ->
                        match
                            projectCamPoint cam.Projection vb zoom nearPlane c0,
                            projectCamPoint cam.Projection vb zoom nearPlane c1
                        with
                        | Some p0, Some p1 ->
                            let depth = (p0.Depth + p1.Depth) * 0.5
                            let ds = toDrawStyle None None (opacityScaleFor style depth) style

                            emitStrokeRun [ p0.Screen; p1.Screen ] style ds |> Option.iter (push depth)
                        | _ -> ()
                    | None -> ()
                | _ -> ()

            | Primitive3D.Arrow3D(start, finish, headLength, style) ->
                match toCamPoint cam dist target start, toCamPoint cam dist target finish with
                | Some ca, Some cb ->
                    match clipSegmentNear nearPlane ca cb with
                    | Some(c0, c1, finishClipped) ->
                        match
                            projectCamPoint cam.Projection vb zoom nearPlane c0,
                            projectCamPoint cam.Projection vb zoom nearPlane c1
                        with
                        | Some p0, Some p1 ->
                            let depth = (p0.Depth + p1.Depth) * 0.5
                            let ds = toDrawStyle None None (opacityScaleFor style depth) style

                            arrowShape p0.Screen p1.Screen headLength (not finishClipped) style ds
                            |> Option.iter (push depth)
                        | _ -> ()
                    | None -> ()
                | _ -> ()

            | Primitive3D.Polyline3D(points, style) ->
                for runPts, meanDepth in projectClippedRuns cam dist target vb zoom nearPlane points do
                    let ds = toDrawStyle None None (opacityScaleFor style meanDepth) style

                    emitStrokeRun runPts style ds |> Option.iter (push meanDepth)

            | Primitive3D.Polygon3D(vertices, style) -> projectPolygon vertices None style

            | Primitive3D.Circle3D(center, normal, radius, segments, style) ->
                if Vec3.isFinite center && Limits.isFinite radius && radius > 0.0 then
                    let n = Limits.clampInt Limits.minSegments Limits.maxCircleSegments segments
                    let u, v, _ = Vec3.orthonormalBasis normal

                    let ringPoints =
                        [ for i in 0 .. n - 1 do
                              let theta = 2.0 * Math.PI * float i / float n

                              let offset =
                                  Vec3.add (Vec3.scale (cos theta * radius) u) (Vec3.scale (sin theta * radius) v)

                              yield Vec3.add center offset ]

                    if style.Fill.IsSome then
                        projectPolygon ringPoints (Some normal) style
                    else
                        let closed =
                            match ringPoints with
                            | first :: _ -> ringPoints @ [ first ]
                            | [] -> []

                        for runPts, meanDepth in projectClippedRuns cam dist target vb zoom nearPlane closed do
                            let ds = toDrawStyle None None (opacityScaleFor style meanDepth) style
                            emitStrokeRun runPts style ds |> Option.iter (push meanDepth)

            | Primitive3D.Sphere3D(center, radius, wireframeRings, style) ->
                if Vec3.isFinite center && Limits.isFinite radius && radius > 0.0 then
                    match
                        toCamPoint cam dist target center
                        |> Option.bind (projectCamPoint cam.Projection vb zoom nearPlane)
                    with
                    | Some p ->
                        let projRadius =
                            match cam.Projection with
                            | ProjectionMode.Perspective _ ->
                                if p.Depth > radius * 1.05 then
                                    let sinFactor = p.Depth / sqrt (p.Depth * p.Depth - radius * radius)
                                    radius * p.Scale * sinFactor
                                else
                                    radius * p.Scale * 2.0
                            | ProjectionMode.Orthographic _ -> radius * p.Scale

                        let maxR = max vb.Width vb.Height * 4.0
                        let clampedR = Limits.clampFinite 0.0 maxR 0.0 projRadius

                        if clampedR > 0.0 then
                            let pt = roundPoint p.Screen

                            let shadedFill =
                                if style.Shaded then
                                    let intensity = directionalIntensity lightDir Vec3.unitZ false
                                    style.Fill |> Option.map (shadeColor intensity)
                                else
                                    style.Fill

                            let ds = toDrawStyle shadedFill None (opacityScaleFor style p.Depth) style
                            let silhouette = Shape.Circle(pt.X, pt.Y, roundCoord clampedR, ds)

                            let bodyShape =
                                if style.Shaded && style.Fill.IsSome then
                                    let hiX = roundCoord (pt.X + lightDir.X * clampedR * 0.3)
                                    let hiY = roundCoord (pt.Y - lightDir.Y * clampedR * 0.3)
                                    let hiR = roundCoord (clampedR * 0.32)

                                    let hiStyle =
                                        { Defaults.drawStyle with
                                            Fill = Some(staticVal "#ffffff")
                                            Opacity =
                                                Some(staticVal (roundCoord (0.28 * opacityScaleFor style p.Depth))) }

                                    Shape.Group(
                                        [ silhouette; Shape.Circle(hiX, hiY, hiR, hiStyle) ],
                                        Defaults.drawStyle
                                    )
                                else
                                    silhouette

                            push p.Depth bodyShape

                            let rings = Limits.clampInt 0 Limits.maxSphereRings wireframeRings

                            if rings > 0 then
                                let wireStyle =
                                    { style with
                                        Fill = None
                                        Shaded = false }

                                let segs = 36

                                // Equator and latitude parallels.
                                for rIdx in 1..rings do
                                    let phi = Math.PI * (float rIdx / float (rings + 1) - 0.5)
                                    let ringY = sin phi * radius
                                    let ringR = cos phi * radius

                                    if ringR > 1e-4 then
                                        let pts =
                                            [ for i in 0..segs do
                                                  let th = 2.0 * Math.PI * float i / float segs

                                                  yield
                                                      Vec3.create
                                                          (center.X + cos th * ringR)
                                                          (center.Y + ringY)
                                                          (center.Z + sin th * ringR) ]

                                        for runPts, meanDepth in
                                            projectClippedRuns cam dist target vb zoom nearPlane pts do
                                            let wds =
                                                toDrawStyle None None (opacityScaleFor wireStyle meanDepth) wireStyle

                                            emitStrokeRun runPts wireStyle wds |> Option.iter (push meanDepth)

                                // Longitude meridians.
                                for mIdx in 0 .. rings - 1 do
                                    let az = Math.PI * float mIdx / float rings
                                    let ca = cos az
                                    let sa = sin az

                                    let pts =
                                        [ for i in 0..segs do
                                              let th = 2.0 * Math.PI * float i / float segs
                                              let c = cos th * radius
                                              let s = sin th * radius
                                              yield Vec3.create (center.X + ca * c) (center.Y + s) (center.Z + sa * c) ]

                                    for runPts, meanDepth in projectClippedRuns cam dist target vb zoom nearPlane pts do
                                        let wds = toDrawStyle None None (opacityScaleFor wireStyle meanDepth) wireStyle
                                        emitStrokeRun runPts wireStyle wds |> Option.iter (push meanDepth)
                    | None -> ()

            | Primitive3D.PlanePatch3D(center, normal, halfWidth, halfHeight, subdivisions, style) ->
                if
                    Vec3.isFinite center
                    && Limits.isFinite halfWidth
                    && Limits.isFinite halfHeight
                    && halfWidth > 0.0
                    && halfHeight > 0.0
                then
                    let u, v, n = Vec3.orthonormalBasis normal
                    let du = Vec3.scale halfWidth u
                    let dv = Vec3.scale halfHeight v

                    let c0 = Vec3.sub (Vec3.sub center du) dv
                    let c1 = Vec3.sub (Vec3.add center du) dv
                    let c2 = Vec3.add (Vec3.add center du) dv
                    let c3 = Vec3.add (Vec3.sub center du) dv

                    projectPolygon [ c0; c1; c2; c3 ] (Some n) style

                    let divs = Limits.clampInt 0 Limits.maxGridDivisions subdivisions

                    if divs > 1 then
                        let camNormal = Vec3.normalize Vec3.unitZ (toCamVector cam n)

                        if not (style.BackFaceCull && camNormal.Z <= 0.0) then
                            let gridStyle = { style with Fill = None }

                            for i in 1 .. divs - 1 do
                                let t = -1.0 + 2.0 * float i / float divs

                                let pA =
                                    Vec3.add center (Vec3.add (Vec3.scale (t * halfWidth) u) (Vec3.scale -halfHeight v))

                                let pB =
                                    Vec3.add center (Vec3.add (Vec3.scale (t * halfWidth) u) (Vec3.scale halfHeight v))

                                for runPts, meanDepth in projectClippedRuns cam dist target vb zoom nearPlane [ pA; pB ] do
                                    let gds = toDrawStyle None None (opacityScaleFor gridStyle meanDepth) gridStyle
                                    emitStrokeRun runPts gridStyle gds |> Option.iter (push (meanDepth - 1e-4))

                                let qA =
                                    Vec3.add center (Vec3.add (Vec3.scale -halfWidth u) (Vec3.scale (t * halfHeight) v))

                                let qB =
                                    Vec3.add center (Vec3.add (Vec3.scale halfWidth u) (Vec3.scale (t * halfHeight) v))

                                for runPts, meanDepth in projectClippedRuns cam dist target vb zoom nearPlane [ qA; qB ] do
                                    let gds = toDrawStyle None None (opacityScaleFor gridStyle meanDepth) gridStyle
                                    emitStrokeRun runPts gridStyle gds |> Option.iter (push (meanDepth - 1e-4))

            | Primitive3D.OrientedDisk3D(center, normal, radius, segments, showNormal, style) ->
                if Vec3.isFinite center && Limits.isFinite radius && radius > 0.0 then
                    let nSeg = Limits.clampInt Limits.minSegments Limits.maxCircleSegments segments
                    let u, v, n = Vec3.orthonormalBasis normal

                    let ringPoints =
                        [ for i in 0 .. nSeg - 1 do
                              let theta = 2.0 * Math.PI * float i / float nSeg

                              let offset =
                                  Vec3.add (Vec3.scale (cos theta * radius) u) (Vec3.scale (sin theta * radius) v)

                              yield Vec3.add center offset ]

                    projectPolygon ringPoints (Some n) style

                    if showNormal then
                        let tip = Vec3.add center (Vec3.scale (radius * 0.75) n)

                        match toCamPoint cam dist target center, toCamPoint cam dist target tip with
                        | Some ca, Some cb ->
                            match clipSegmentNear nearPlane ca cb with
                            | Some(c0, c1, finishClipped) ->
                                match
                                    projectCamPoint cam.Projection vb zoom nearPlane c0,
                                    projectCamPoint cam.Projection vb zoom nearPlane c1
                                with
                                | Some p0, Some p1 ->
                                    let depth = (p0.Depth + p1.Depth) * 0.5

                                    let arrowStyle =
                                        { style with
                                            Fill = style.Stroke |> Option.orElse style.Fill
                                            DashPattern = None }

                                    let ds = toDrawStyle None None (opacityScaleFor arrowStyle depth) arrowStyle

                                    arrowShape p0.Screen p1.Screen 2.6 (not finishClipped) arrowStyle ds
                                    |> Option.iter (push (depth - 1e-4))
                                | _ -> ()
                            | None -> ()
                        | _ -> ()

            | Primitive3D.Axes3D(origin, length, labels, style) ->
                if Vec3.isFinite origin && Limits.isFinite length && length > 0.0 then
                    let axesList =
                        [ Vec3.unitX, "#dc2626", labels |> Option.map (fun (lx, _, _) -> lx)
                          Vec3.unitY, "#16a34a", labels |> Option.map (fun (_, ly, _) -> ly)
                          Vec3.unitZ, "#2563eb", labels |> Option.map (fun (_, _, lz) -> lz) ]

                    for dir, defaultColor, labelOpt in axesList do
                        let color = style.Stroke |> Option.defaultValue defaultColor
                        let tip = Vec3.add origin (Vec3.scale length dir)

                        let axisStyle =
                            { style with
                                Stroke = Some color
                                Fill = Some color
                                StrokeWidth = style.StrokeWidth |> Option.orElse (Some 0.75) }

                        match toCamPoint cam dist target origin, toCamPoint cam dist target tip with
                        | Some ca, Some cb ->
                            match clipSegmentNear nearPlane ca cb with
                            | Some(c0, c1, finishClipped) ->
                                match
                                    projectCamPoint cam.Projection vb zoom nearPlane c0,
                                    projectCamPoint cam.Projection vb zoom nearPlane c1
                                with
                                | Some p0, Some p1 ->
                                    let depth = (p0.Depth + p1.Depth) * 0.5
                                    let ds = toDrawStyle None None (opacityScaleFor axisStyle depth) axisStyle

                                    arrowShape p0.Screen p1.Screen 2.6 (not finishClipped) axisStyle ds
                                    |> Option.iter (push depth)
                                | _ -> ()
                            | None -> ()
                        | _ -> ()

                        match labelOpt with
                        | Some caption when not (String.IsNullOrWhiteSpace caption) ->
                            let labelPos = Vec3.add origin (Vec3.scale (length * 1.12) dir)

                            match
                                toCamPoint cam dist target labelPos
                                |> Option.bind (projectCamPoint cam.Projection vb zoom nearPlane)
                            with
                            | Some lp ->
                                let text = TextSource.Literal caption

                                // The caption names its axis: the point it labels is the tip.
                                let labelled =
                                    toCamPoint cam dist target tip
                                    |> Option.bind (projectCamPoint cam.Projection vb zoom nearPlane)
                                    |> Option.map _.Screen
                                    |> Option.defaultValue lp.Screen

                                let x, y, anchor =
                                    placeLabel
                                        vb
                                        labelled
                                        lp.Screen
                                        (style.TextAnchor |> Option.orElse (Some TextAnchor.Middle))
                                        (labelFontSize style)
                                        text

                                let lStyle =
                                    { style with
                                        Fill = Some color
                                        Stroke = None
                                        FontSize = style.FontSize |> Option.orElse (Some defaultLabelFontSize)
                                        TextAnchor = anchor }

                                let ds = toDrawStyle None None (opacityScaleFor lStyle lp.Depth) lStyle
                                push lp.Depth (Shape.Label(roundCoord x, roundCoord y, text, ds))
                            | None -> ()
                        | _ -> ()

            | Primitive3D.Label3D(position, text, (dx, dy), style) ->
                match
                    toCamPoint cam dist target position
                    |> Option.bind (projectCamPoint cam.Projection vb zoom nearPlane)
                with
                | Some p ->
                    let sdx = if Limits.isFinite dx then dx else 0.0
                    let sdy = if Limits.isFinite dy then dy else 0.0

                    let x, y, anchor =
                        placeLabel
                            vb
                            p.Screen
                            { X = p.Screen.X + sdx
                              Y = p.Screen.Y + sdy }
                            style.TextAnchor
                            (labelFontSize style)
                            text

                    let fill =
                        style.Fill |> Option.orElse style.Stroke |> Option.orElse (Some "#0f172a")

                    let lStyle =
                        { style with
                            Fill = fill
                            Stroke = None
                            FontSize = style.FontSize |> Option.orElse (Some defaultLabelFontSize)
                            TextAnchor = anchor }

                    let ds = toDrawStyle None None (opacityScaleFor lStyle p.Depth) lStyle
                    push p.Depth (Shape.Label(roundCoord x, roundCoord y, text, ds))
                | None -> ()

        scene.Primitives
        |> List.truncate Limits.maxPrimitives
        |> List.iter lowerPrimitive

        // Deterministic painter's algorithm: farthest first (descending quantised Depth
        // to suppress 1e-15 orientation arithmetic jitter across Euler/matrix/quaternion
        // transforms), preserving authored emission order (ascending Order) on ties.
        let quantizeDepth (d: float) : float = floor (d * 100000.0 + 0.5)

        let sortedShapes =
            (separateLabels vb items)
            |> List.sortWith (fun a b ->
                let cmp = compare (quantizeDepth b.Depth) (quantizeDepth a.Depth)
                if cmp <> 0 then cmp else compare a.Order b.Order)
            |> List.map _.Shape

        let allShapes =
            match scene.Background with
            | Some bg when not (String.IsNullOrWhiteSpace bg) ->
                let bgStyle =
                    { Defaults.drawStyle with
                        Fill = Some(staticVal bg) }

                Shape.Rectangle(
                    roundCoord vb.MinX,
                    roundCoord vb.MinY,
                    roundCoord vb.Width,
                    roundCoord vb.Height,
                    None,
                    bgStyle
                )
                :: sortedShapes
            | _ -> sortedShapes

        let boundedHandles = scene.Handles |> List.truncate Defaults.maxDrawingHandles

        { Defaults.drawing with
            ViewBox = vb
            Shapes = allShapes
            Style = scene.RootStyle
            Title = scene.Title
            Description = scene.Description
            Manipulation = scene.Manipulation
            Handles = boundedHandles }

    /// Alias for `project`.
    let toDrawingSpec (cam: Camera3D) (scene: Scene3D) : DrawingSpec = project cam scene

    /// Lower a `Scene3D` directly into a `Fuaran.UI.Types.Node<'Msg>` (`NodeKind.Drawing`).
    let toDrawing (id: string) (cam: Camera3D) (scene: Scene3D) : Node<'Msg> =
        Fuaran.drawingSpec id (project cam scene)

    /// Lower a `Scene3D` into a `Node<'Msg>` with an explicit `DrawingManipulation`
    /// slot attached.
    let toInteractiveDrawing
        (id: string)
        (cam: Camera3D)
        (manipulation: DrawingManipulation)
        (scene: Scene3D)
        : Node<'Msg> =
        scene |> Scene3D.withManipulation manipulation |> toDrawing id cam
