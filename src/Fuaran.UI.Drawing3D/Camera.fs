namespace Fuaran.UI.Drawing3D

open System
open Fuaran.UI
open Fuaran.UI.Types

/// Orthonormal world-space basis vectors of a camera viewer frame.
type CameraBasis =
    {
        /// Unit vector pointing to the camera's right (screen `+X`).
        Right: Vec3
        /// Unit vector pointing to the camera's up (screen `-Y` in SVG coordinates).
        Up: Vec3
        /// Unit vector pointing along the camera's viewing direction (from eye toward `Target`).
        Forward: Vec3
    }

/// Movable 3D viewer frame supporting camera-space target pan, pluggable
/// orientation transforms, dolly/zoom scaling, and perspective or orthographic
/// projection.
type Camera3D =
    {
        /// Focus point in world space around which the camera orbits and pans.
        Target: Vec3
        /// Pluggable world-to-camera orientation transform mapping world offsets
        /// `(P - Target)` into right-handed camera space (`+X` right, `+Y` up,
        /// `+Z` toward viewer). Callers may supply yaw/pitch/roll helpers, rotation
        /// matrices, quaternions, or any external orientation transform.
        Orient: Vec3 -> Vec3
        /// Distance from the viewer eye to `Target` along `-Forward` (clamped to `>= Limits.minDistance`).
        Distance: float
        /// Multiplicative zoom factor (clamped to `[Limits.minZoom, Limits.maxZoom]`).
        Zoom: float
        /// Perspective or orthographic projection mode.
        Projection: ProjectionMode
        /// Near clipping plane distance in front of the viewer eye (clamped to `>= Limits.minNearPlane`).
        NearPlane: float
    }

/// State key bindings connecting a `Camera3D` to a `DrawingManipulation` slot.
type CameraManipulationKeys =
    {
        /// Optional primary horizontal drag (`x`) state key driving orbit yaw.
        YawKey: string option
        /// Optional primary vertical drag (`y`) state key driving orbit pitch.
        PitchKey: string option
        /// Optional secondary horizontal pan (`panX`) state key driving camera-right shift.
        PanXKey: string option
        /// Optional secondary vertical pan (`panY`) state key driving camera-up shift.
        PanYKey: string option
        /// Optional scalar zoom (`zoom`) state key driving dolly/zoom scale.
        ZoomKey: string option
    }

/// Helpers for constructing `CameraManipulationKeys`.
[<RequireQualifiedAccess>]
module CameraManipulationKeys =
    /// Create a full five-channel key bundle `<prefix>.{yaw,pitch,panX,panY,zoom}`.
    let withPrefix (prefix: string) : CameraManipulationKeys =
        let root =
            if String.IsNullOrWhiteSpace prefix then
                "cam"
            else
                prefix.Trim()

        { YawKey = Some $"{root}.yaw"
          PitchKey = Some $"{root}.pitch"
          PanXKey = Some $"{root}.panX"
          PanYKey = Some $"{root}.panY"
          ZoomKey = Some $"{root}.zoom" }

    /// Create an orbit-only two-channel key bundle (`x` = yaw, `y` = pitch).
    let orbitOnly (yawKey: string) (pitchKey: string) : CameraManipulationKeys =
        { YawKey = Some yawKey
          PitchKey = Some pitchKey
          PanXKey = None
          PanYKey = None
          ZoomKey = None }

/// Configuration for building a `DrawingManipulation` slot bound to a `Camera3D`.
type CameraManipulationConfig =
    {
        /// Initial yaw angle in radians.
        InitialYaw: float
        /// Initial pitch angle in radians (clamped to `[MinPitch, MaxPitch]`).
        InitialPitch: float
        /// Minimum pitch angle in radians (default `-1.48`, avoiding polar singularity).
        MinPitch: float
        /// Maximum pitch angle in radians (default `+1.48`, avoiding polar singularity).
        MaxPitch: float
        /// Radians of yaw/pitch rotation per `viewBox` unit dragged (default `0.0314`).
        OrbitSensitivity: float
        /// Keyboard yaw/pitch increment in radians per arrow press (default `0.08`).
        OrbitStep: float
        /// Initial camera-space horizontal pan offset.
        InitialPanX: float
        /// Initial camera-space vertical pan offset.
        InitialPanY: float
        /// Optional symmetric world-unit pan clamp `[-limit, +limit]`.
        PanLimit: float option
        /// World units shifted per `viewBox` unit dragged in pan mode (default `0.05`).
        PanSensitivity: float
        /// Keyboard pan step in world units per arrow press (default `0.2`).
        PanStep: float
        /// Initial zoom multiplier (clamped to `[MinZoom, MaxZoom]`).
        InitialZoom: float
        /// Strictly positive lower zoom bound (default `0.25`).
        MinZoom: float
        /// Upper zoom bound (default `4.0`).
        MaxZoom: float
        /// Zoom sensitivity multiplier (default `1.0`).
        ZoomSensitivity: float
        /// Whether double-click and `0`/`Home` reset is enabled (default `true`).
        Reset: bool
    }

/// Defaults and builders over `CameraManipulationConfig`.
[<RequireQualifiedAccess>]
module CameraManipulationConfig =
    /// Balanced orbit, pan, zoom, and reset defaults for interactive 3D drawings.
    let defaults: CameraManipulationConfig =
        { InitialYaw = 0.0
          InitialPitch = 0.35
          MinPitch = -1.48
          MaxPitch = 1.48
          OrbitSensitivity = 0.0314
          OrbitStep = 0.08
          InitialPanX = 0.0
          InitialPanY = 0.0
          PanLimit = Some 20.0
          PanSensitivity = 0.05
          PanStep = 0.2
          InitialZoom = 1.0
          MinZoom = 0.25
          MaxZoom = 4.0
          ZoomSensitivity = 1.0
          Reset = true }

/// Numeric camera channel values corresponding to a `DrawingManipulation` state snapshot.
type CameraState =
    {
        /// Orbit yaw angle in radians (from `x`).
        Yaw: float
        /// Orbit pitch angle in radians (from `y`).
        Pitch: float
        /// Camera-space horizontal target shift (from `panX`).
        PanX: float
        /// Camera-space vertical target shift (from `panY`).
        PanY: float
        /// Multiplicative zoom factor (from `zoom`).
        Zoom: float
    }

/// Constructors and state readers over `CameraState`.
[<RequireQualifiedAccess>]
module CameraState =
    /// Neutral initial camera state (`yaw = 0`, `pitch = 0.35`, zero pan, unit zoom).
    let defaults: CameraState =
        { Yaw = 0.0
          Pitch = 0.35
          PanX = 0.0
          PanY = 0.0
          Zoom = 1.0 }

    /// Construct a sanitized `CameraState` directly from the five manipulation channel values.
    let fromValues (x: float) (y: float) (panX: float) (panY: float) (zoom: float) : CameraState =
        { Yaw = if Limits.isFinite x then x else 0.0
          Pitch = if Limits.isFinite y then y else 0.0
          PanX = if Limits.isFinite panX then panX else 0.0
          PanY = if Limits.isFinite panY then panY else 0.0
          Zoom = Limits.clampFinite Limits.minZoom Limits.maxZoom 1.0 zoom }

    /// Read a `CameraState` from an arbitrary numeric state lookup using `keys`,
    /// falling back to `fallback` for any absent or non-finite channel.
    let fromReader
        (keys: CameraManipulationKeys)
        (fallback: CameraState)
        (tryRead: string -> float option)
        : CameraState =
        let readOr (keyOpt: string option) (def: float) =
            match keyOpt |> Option.bind tryRead with
            | Some v when Limits.isFinite v -> v
            | _ -> def

        let yaw = readOr keys.YawKey fallback.Yaw
        let pitch = readOr keys.PitchKey fallback.Pitch
        let panX = readOr keys.PanXKey fallback.PanX
        let panY = readOr keys.PanYKey fallback.PanY
        let zoom = readOr keys.ZoomKey fallback.Zoom
        fromValues yaw pitch panX panY zoom

/// Movable viewer-frame construction, orientation helpers, camera-space panning,
/// and `DrawingManipulation` wiring.
[<RequireQualifiedAccess>]
module Camera3D =
    /// World-to-camera orientation from yaw (around world `+Y`), pitch (elevation
    /// around camera `+X`), and roll (around camera `+Z`), all in radians.
    /// Non-finite angles default to `0.0`.
    let orientYawPitchRoll (yawRad: float) (pitchRad: float) (rollRad: float) : Vec3 -> Vec3 =
        let yaw = if Limits.isFinite yawRad then yawRad else 0.0
        let pitch = if Limits.isFinite pitchRad then pitchRad else 0.0
        let roll = if Limits.isFinite rollRad then rollRad else 0.0
        let cy = cos yaw
        let sy = sin yaw
        let cp = cos pitch
        let sp = sin pitch
        let cr = cos roll
        let sr = sin roll

        fun (v: Vec3) ->
            let x1 = cy * v.X - sy * v.Z
            let y1 = v.Y
            let z1 = sy * v.X + cy * v.Z

            let x2 = x1
            let y2 = cp * y1 - sp * z1
            let z2 = sp * y1 + cp * z1

            let x3 = cr * x2 + sr * y2
            let y3 = -sr * x2 + cr * y2
            let z3 = z2

            { X = x3; Y = y3; Z = z3 }

    /// World-to-camera orientation from yaw (azimuth around world `+Y`) and pitch
    /// (elevation around camera `+X`) in radians.
    let orientYawPitch (yawRad: float) (pitchRad: float) : Vec3 -> Vec3 = orientYawPitchRoll yawRad pitchRad 0.0

    /// Identity orientation (`+X` right, `+Y` up, `+Z` toward viewer).
    let orientIdentity: Vec3 -> Vec3 = id

    /// Construct a `Camera3D` facing `target` from `eye` with a world `upHint`.
    /// Produces a valid right-handed orthonormal frame even for degenerate inputs.
    let lookAt (eye: Vec3) (target: Vec3) (upHint: Vec3) : Camera3D =
        let safeTarget = if Vec3.isFinite target then target else Vec3.zero
        let safeEye = if Vec3.isFinite eye then eye else Vec3.create 0.0 0.0 8.0
        let toTarget = Vec3.sub safeTarget safeEye
        let dist = Vec3.length toTarget

        let forward, effectiveDist =
            if Limits.isFinite dist && dist >= Limits.minDistance then
                Vec3.scale (1.0 / dist) toTarget, dist
            else
                Vec3.create 0.0 0.0 -1.0, 8.0

        let hint =
            match Vec3.tryNormalize upHint with
            | Some u when abs (Vec3.dot u forward) < 0.999 -> u
            | _ -> if abs forward.Y < 0.9 then Vec3.unitY else Vec3.unitX

        let right = Vec3.normalize Vec3.unitX (Vec3.cross forward hint)
        let up = Vec3.normalize Vec3.unitY (Vec3.cross right forward)
        let back = Vec3.negate forward

        let orient (v: Vec3) : Vec3 =
            { X = Vec3.dot right v
              Y = Vec3.dot up v
              Z = Vec3.dot back v }

        { Target = safeTarget
          Orient = orient
          Distance = effectiveDist
          Zoom = 1.0
          Projection = ProjectionMode.defaultPerspective
          NearPlane = 0.1 }

    /// Default perspective camera looking at the origin from slightly above.
    let defaults: Camera3D =
        { Target = Vec3.zero
          Orient = orientYawPitch 0.0 0.35
          Distance = 8.0
          Zoom = 1.0
          Projection = ProjectionMode.defaultPerspective
          NearPlane = 0.1 }

    /// Default orthographic camera looking at the origin from slightly above.
    let orthographicDefaults: Camera3D =
        { defaults with
            Projection = ProjectionMode.defaultOrthographic }

    /// Derive the camera's right-handed orthonormal world-space basis
    /// `(Right, Up, Forward)` from `cam.Orient` by probing the three world axes
    /// and orthonormalising via Gram-Schmidt.
    let basis (cam: Camera3D) : CameraBasis =
        let o0 =
            let probed = cam.Orient Vec3.zero
            if Vec3.isFinite probed then probed else Vec3.zero

        let col axis =
            let p = cam.Orient axis
            if Vec3.isFinite p then Vec3.sub p o0 else axis

        let c0 = col Vec3.unitX
        let c1 = col Vec3.unitY
        let c2 = col Vec3.unitZ

        let rightRaw = Vec3.create c0.X c1.X c2.X
        let upRaw = Vec3.create c0.Y c1.Y c2.Y

        let right = Vec3.normalize Vec3.unitX rightRaw
        let upProj = Vec3.sub upRaw (Vec3.scale (Vec3.dot upRaw right) right)

        let up =
            match Vec3.tryNormalize upProj with
            | Some u -> u
            | None ->
                let fallback = if abs right.Y < 0.9 then Vec3.unitY else Vec3.unitX
                Vec3.normalize Vec3.unitY (Vec3.cross fallback right)

        // Right-handed camera space: Back = Right x Up, Forward = -Back = Up x Right.
        let forward = Vec3.normalize (Vec3.create 0.0 0.0 -1.0) (Vec3.cross up right)

        { Right = right
          Up = up
          Forward = forward }

    /// Sanitized effective camera distance (`>= Limits.minDistance`).
    let effectiveDistance (cam: Camera3D) : float =
        if Limits.isFinite cam.Distance && cam.Distance >= Limits.minDistance then
            cam.Distance
        else
            8.0

    /// Sanitized effective camera zoom (`[Limits.minZoom, Limits.maxZoom]`).
    let effectiveZoom (cam: Camera3D) : float =
        Limits.clampFinite Limits.minZoom Limits.maxZoom 1.0 cam.Zoom

    /// Sanitized effective near clipping plane distance (`>= Limits.minNearPlane`).
    let effectiveNearPlane (cam: Camera3D) : float =
        if Limits.isFinite cam.NearPlane && cam.NearPlane >= Limits.minNearPlane then
            cam.NearPlane
        else
            0.1

    /// World-space position of the camera eye (`Target - Forward * Distance`).
    let eyePosition (cam: Camera3D) : Vec3 =
        let b = basis cam
        let target = if Vec3.isFinite cam.Target then cam.Target else Vec3.zero
        Vec3.sub target (Vec3.scale (effectiveDistance cam) b.Forward)

    /// Set the focus `Target` in world space (ignores non-finite vectors).
    let withTarget (target: Vec3) (cam: Camera3D) : Camera3D =
        if Vec3.isFinite target then
            { cam with Target = target }
        else
            cam

    /// Set the pluggable world-to-camera orientation transform.
    let withOrient (orient: Vec3 -> Vec3) (cam: Camera3D) : Camera3D = { cam with Orient = orient }

    /// Set the orientation using yaw and pitch angles in radians.
    let withYawPitch (yawRad: float) (pitchRad: float) (cam: Camera3D) : Camera3D =
        { cam with
            Orient = orientYawPitch yawRad pitchRad }

    /// Set the orientation using yaw, pitch, and roll angles in radians.
    let withYawPitchRoll (yawRad: float) (pitchRad: float) (rollRad: float) (cam: Camera3D) : Camera3D =
        { cam with
            Orient = orientYawPitchRoll yawRad pitchRad rollRad }

    /// Set the camera distance from `Target`, clamped to `>= Limits.minDistance`.
    let withDistance (distance: float) (cam: Camera3D) : Camera3D =
        if Limits.isFinite distance then
            { cam with
                Distance = max Limits.minDistance distance }
        else
            cam

    /// Set the camera zoom multiplier, clamped to `[Limits.minZoom, Limits.maxZoom]`.
    let withZoom (zoom: float) (cam: Camera3D) : Camera3D =
        { cam with
            Zoom = Limits.clampFinite Limits.minZoom Limits.maxZoom (effectiveZoom cam) zoom }

    /// Set the projection mode (`Perspective` or `Orthographic`).
    let withProjection (projection: ProjectionMode) (cam: Camera3D) : Camera3D = { cam with Projection = projection }

    /// Set the near clipping plane distance, clamped to `>= Limits.minNearPlane`.
    let withNearPlane (nearPlane: float) (cam: Camera3D) : Camera3D =
        if Limits.isFinite nearPlane then
            { cam with
                NearPlane = max Limits.minNearPlane nearPlane }
        else
            cam

    /// Shift `Target` in camera space along `Right * dx + Up * dy`.
    /// Non-finite deltas are treated as `0.0`.
    let pan (dx: float) (dy: float) (cam: Camera3D) : Camera3D =
        let sdx = if Limits.isFinite dx then dx else 0.0
        let sdy = if Limits.isFinite dy then dy else 0.0
        let b = basis cam
        let target = if Vec3.isFinite cam.Target then cam.Target else Vec3.zero
        let shift = Vec3.add (Vec3.scale sdx b.Right) (Vec3.scale sdy b.Up)

        { cam with
            Target = Vec3.add target shift }

    /// Shift `Target` by a world-space vector `delta` (ignores non-finite deltas).
    let shiftTarget (delta: Vec3) (cam: Camera3D) : Camera3D =
        if Vec3.isFinite delta then
            let target = if Vec3.isFinite cam.Target then cam.Target else Vec3.zero

            { cam with
                Target = Vec3.add target delta }
        else
            cam

    /// Multiply the camera zoom by a positive finite `factor`, clamped to
    /// `[Limits.minZoom, Limits.maxZoom]`.
    let dolly (factor: float) (cam: Camera3D) : Camera3D =
        if Limits.isFinite factor && factor > 0.0 then
            withZoom (effectiveZoom cam * factor) cam
        else
            cam

    /// Apply camera-space pan `(panX, panY)` and `zoom` to an existing camera
    /// without replacing its pluggable `Orient` transform.
    let applyPanZoom (panX: float) (panY: float) (zoom: float) (cam: Camera3D) : Camera3D =
        let baseZoom = effectiveZoom cam
        let z = Limits.clampFinite Limits.minZoom Limits.maxZoom 1.0 zoom

        cam |> pan panX panY |> withZoom (baseZoom * z)

    /// Apply a `CameraState` snapshot (`Yaw`, `Pitch`, `PanX`, `PanY`, `Zoom`)
    /// onto `baseCamera`, orienting by yaw/pitch, shifting `Target` in the
    /// oriented camera frame, and scaling zoom.
    let applyManipulationState (state: CameraState) (baseCamera: Camera3D) : Camera3D =
        baseCamera
        |> withYawPitch state.Yaw state.Pitch
        |> applyPanZoom state.PanX state.PanY state.Zoom

    /// Construct a `Camera3D` directly from the five `DrawingManipulation`
    /// channel values (`x`, `y`, `panX`, `panY`, `zoom`) applied to `baseCamera`.
    let fromManipulation
        (x: float)
        (y: float)
        (panX: float)
        (panY: float)
        (zoom: float)
        (baseCamera: Camera3D)
        : Camera3D =
        applyManipulationState (CameraState.fromValues x y panX panY zoom) baseCamera

    let private nonEmptyValidKey (key: string) : string option =
        if String.IsNullOrWhiteSpace key then
            None
        else
            let trimmed = key.Trim()

            if trimmed.StartsWith(StateKeyPolicy.HostReservedPrefix, StringComparison.Ordinal) then
                None
            else
                Some trimmed

    /// Build a validated `DrawingManipulation` record wired to `keys` and `config`,
    /// ready to attach to `Scene3D.withManipulation` or `Fuaran.withManipulation`.
    let manipulation (keys: CameraManipulationKeys) (config: CameraManipulationConfig) : DrawingManipulation =
        let orbitSens =
            if Limits.isFinite config.OrbitSensitivity && config.OrbitSensitivity <> 0.0 then
                abs config.OrbitSensitivity
            else
                0.0314

        let orbitStep =
            if Limits.isFinite config.OrbitStep && config.OrbitStep > 0.0 then
                config.OrbitStep
            else
                0.08

        let minPitchRaw =
            if Limits.isFinite config.MinPitch then
                config.MinPitch
            else
                -1.48

        let maxPitchRaw =
            if Limits.isFinite config.MaxPitch then
                config.MaxPitch
            else
                1.48

        let minPitch = min minPitchRaw maxPitchRaw
        let maxPitch = max minPitchRaw maxPitchRaw

        let initYaw =
            if Limits.isFinite config.InitialYaw then
                config.InitialYaw
            else
                0.0

        let initPitch = Limits.clampFinite minPitch maxPitch 0.35 config.InitialPitch

        let panSens =
            if Limits.isFinite config.PanSensitivity && config.PanSensitivity <> 0.0 then
                abs config.PanSensitivity
            else
                0.05

        let panStep =
            if Limits.isFinite config.PanStep && config.PanStep > 0.0 then
                config.PanStep
            else
                0.2

        let panBounds =
            config.PanLimit
            |> Option.bind (fun lim ->
                if Limits.isFinite lim && lim > 0.0 then
                    Some(-lim, lim)
                else
                    None)

        let clampPan (v: float) =
            let finite = if Limits.isFinite v then v else 0.0

            match panBounds with
            | Some(lo, hi) -> max lo (min hi finite)
            | None -> finite

        let zoomMinRaw =
            if Limits.isFinite config.MinZoom && config.MinZoom > 0.0 then
                config.MinZoom
            else
                0.25

        let zoomMaxRaw =
            if Limits.isFinite config.MaxZoom && config.MaxZoom > 0.0 then
                config.MaxZoom
            else
                4.0

        let zoomMin = min zoomMinRaw zoomMaxRaw
        let zoomMax = max zoomMinRaw zoomMaxRaw
        let initZoom = Limits.clampFinite zoomMin zoomMax 1.0 config.InitialZoom

        let zoomSens =
            if Limits.isFinite config.ZoomSensitivity && config.ZoomSensitivity <> 0.0 then
                config.ZoomSensitivity
            else
                1.0

        let xAxis =
            keys.YawKey
            |> Option.bind nonEmptyValidKey
            |> Option.map (fun k ->
                { Defaults.drawingAxisBinding k with
                    Initial = Some initYaw
                    Sensitivity = Some orbitSens
                    Step = Some orbitStep })

        let yAxis =
            keys.PitchKey
            |> Option.bind nonEmptyValidKey
            |> Option.map (fun k ->
                { Defaults.drawingAxisBinding k with
                    Initial = Some initPitch
                    Min = Some minPitch
                    Max = Some maxPitch
                    Sensitivity = Some -orbitSens
                    Step = Some orbitStep })

        let panXAxis =
            keys.PanXKey
            |> Option.bind nonEmptyValidKey
            |> Option.map (fun k ->
                { Defaults.drawingAxisBinding k with
                    Initial = Some(clampPan config.InitialPanX)
                    Min = panBounds |> Option.map fst
                    Max = panBounds |> Option.map snd
                    Sensitivity = Some -panSens
                    Step = Some panStep })

        let panYAxis =
            keys.PanYKey
            |> Option.bind nonEmptyValidKey
            |> Option.map (fun k ->
                { Defaults.drawingAxisBinding k with
                    Initial = Some(clampPan config.InitialPanY)
                    Min = panBounds |> Option.map fst
                    Max = panBounds |> Option.map snd
                    Sensitivity = Some panSens
                    Step = Some panStep })

        let zoomAxis =
            keys.ZoomKey
            |> Option.bind nonEmptyValidKey
            |> Option.map (fun k ->
                { Defaults.drawingAxisBinding k with
                    Initial = Some initZoom
                    Min = Some zoomMin
                    Max = Some zoomMax
                    Sensitivity = Some zoomSens })

        { Defaults.drawingManipulation with
            X = xAxis
            Y = yAxis
            PanX = panXAxis
            PanY = panYAxis
            Zoom = zoomAxis
            Reset = config.Reset }

    /// Convenience builder creating a complete five-channel orbit/pan/zoom/reset
    /// `DrawingManipulation` slot keyed under `<prefix>.{yaw,pitch,panX,panY,zoom}`.
    let orbitManipulation (prefix: string) : DrawingManipulation =
        manipulation (CameraManipulationKeys.withPrefix prefix) CameraManipulationConfig.defaults
