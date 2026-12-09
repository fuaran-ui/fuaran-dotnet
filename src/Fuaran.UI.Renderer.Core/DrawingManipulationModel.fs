module Fuaran.UI.Renderer.DrawingManipulationModel

// ============================================================================
//  Fuaran — pure 2D surface manipulation math for `DrawingSpec.Manipulation`
//  (Phase 3076, charter §4.1–§4.7)
//
//  Every coordinate inversion, drag/pan delta computation, zoom clamping,
//  two-finger pinch/pan step, scroll-safe wheel gate, reset target resolution,
//  keyboard intent mapping, and `aria-keyshortcuts` derivation lives here as
//  pure, deterministic, Fable-portable functions. Client renderers invoke these
//  and dispatch every non-empty result strictly through `Action.SetState`
//  (wrapped in `Action.Chain` when one gesture frame updates multiple keys).
// ============================================================================

open System
open Fuaran.Core
open Fuaran.UI.Types

/// Default inclusive lower clamp bound for the `zoom` channel when omitted.
let defaultZoomMin: float = 0.25

/// Default inclusive upper clamp bound for the `zoom` channel when omitted.
let defaultZoomMax: float = 4.0

/// Default multiplicative zoom step factor per keyboard press or wheel step.
let defaultZoomStepFactor: float = 1.15

/// Bounding client rectangle of the rendered `<svg>` element in CSS pixels.
type Rect =
    { Left: float
      Top: float
      Width: float
      Height: float }

/// Pointer drag routing mode on the drawing surface.
[<RequireQualifiedAccess>]
type DragMode =
    | PrimaryDrag
    | SecondaryPan

/// Modifier key state for surface keyboard handling.
type KeyModifiers =
    { Shift: bool
      Ctrl: bool
      Meta: bool
      Alt: bool }

/// Pure result of resolving a surface `keydown` event.
[<RequireQualifiedAccess>]
type KeyOutcome =
    /// Key does not match any active declared capability (do not preventDefault).
    | Unhandled
    /// `Escape` pressed; cancel any in-flight pointer drag and restore snapshot.
    | CancelDrag
    /// Key matched an active declared capability; apply the returned (stateKey, value) writes.
    | Updates of (string * float) list

let inline private isFinite (v: float) : bool =
    not (Double.IsNaN v) && not (Double.IsInfinity v)

/// Effective lower and upper bounds for a manipulation channel.
let effectiveBounds (isZoom: bool) (axis: DrawingAxisBinding) : float option * float option =
    if isZoom then
        let lo = axis.Min |> Option.defaultValue defaultZoomMin
        let hi = axis.Max |> Option.defaultValue defaultZoomMax
        Some lo, Some hi
    else
        axis.Min, axis.Max

/// Clamp a finite value into the channel's effective `[min, max]` bounds.
let clampChannel (isZoom: bool) (axis: DrawingAxisBinding) (v: float) : float =
    let loOpt, hiOpt = effectiveBounds isZoom axis

    let v1 =
        match loOpt with
        | Some lo when isFinite lo -> max lo v
        | _ -> v

    match hiOpt with
    | Some hi when isFinite hi -> min hi v1
    | _ -> v1

/// Effective conversion sensitivity (default `1.0`; negative inverts polarity).
let effectiveSensitivity (axis: DrawingAxisBinding) : float =
    match axis.Sensitivity with
    | Some s when isFinite s && s <> 0.0 -> s
    | _ -> 1.0

/// Axis polarity sign (`-1.0` when sensitivity is negative, else `+1.0`).
let effectiveSign (axis: DrawingAxisBinding) : float =
    if effectiveSensitivity axis < 0.0 then -1.0 else 1.0

/// Resolved baseline initial value (default `0.0` for drag/pan, `1.0` for zoom,
/// clamped to effective `[min, max]`).
let resolveInitial (isZoom: bool) (axis: DrawingAxisBinding) : float =
    let raw =
        match axis.Initial with
        | Some init when isFinite init -> init
        | _ -> if isZoom then 1.0 else 0.0

    clampChannel isZoom axis raw

/// Read the current finite numeric value of a channel from state, falling back
/// to `resolveInitial` when absent or non-finite.
let currentChannelValue (isZoom: bool) (readNum: string -> float option) (axis: DrawingAxisBinding) : float =
    match readNum axis.StateKey with
    | Some v when isFinite v -> clampChannel isZoom axis v
    | _ -> resolveInitial isZoom axis

/// Snapshot all declared channels as a `Map<stateKey, float>` using `readNum`.
let snapshotChannels (m: DrawingManipulation) (readNum: string -> float option) : Map<string, float> =
    [ false, m.X; false, m.Y; false, m.PanX; false, m.PanY; true, m.Zoom ]
    |> List.choose (fun (isZoom, opt) ->
        opt
        |> Option.map (fun axis -> axis.StateKey, currentChannelValue isZoom readNum axis))
    |> Map.ofList

/// Effective linear keyboard step for `x`, `y`, `panX`, or `panY` (charter §2.2).
let effectiveLinearStep (viewBoxSpan: float) (axis: DrawingAxisBinding) : float =
    match axis.Step with
    | Some st when isFinite st && st > 0.0 -> st
    | _ ->
        match axis.Min, axis.Max with
        | Some lo, Some hi when isFinite lo && isFinite hi && hi > lo -> (hi - lo) / 50.0
        | _ ->
            let span =
                if isFinite viewBoxSpan && viewBoxSpan > 0.0 then
                    viewBoxSpan
                else
                    100.0

            (span / 50.0) * abs (effectiveSensitivity axis)

/// Uniform `preserveAspectRatio="xMidYMid meet"` scale factor (CSS px per viewBox unit).
let uniformScale (viewBox: ViewBox) (rect: Rect) : float option =
    if
        not (
            isFinite viewBox.Width
            && isFinite viewBox.Height
            && viewBox.Width > 0.0
            && viewBox.Height > 0.0
            && isFinite rect.Width
            && isFinite rect.Height
            && rect.Width > 0.0
            && rect.Height > 0.0
        )
    then
        None
    else
        let scale = min (rect.Width / viewBox.Width) (rect.Height / viewBox.Height)
        if isFinite scale && scale > 0.0 then Some scale else None

/// Invert absolute client coordinates `(clientX, clientY)` to `viewBox` user space
/// under uniform `xMidYMid meet` letterboxing (charter §4.1).
let clientToViewBox (viewBox: ViewBox) (rect: Rect) (clientX: float) (clientY: float) : (float * float) option =
    if
        not (
            isFinite clientX
            && isFinite clientY
            && isFinite rect.Left
            && isFinite rect.Top
            && isFinite viewBox.MinX
            && isFinite viewBox.MinY
        )
    then
        None
    else
        uniformScale viewBox rect
        |> Option.bind (fun scale ->
            let renderedW = viewBox.Width * scale
            let renderedH = viewBox.Height * scale
            let offsetX = rect.Left + (rect.Width - renderedW) / 2.0
            let offsetY = rect.Top + (rect.Height - renderedH) / 2.0
            let vx = viewBox.MinX + (clientX - offsetX) / scale
            let vy = viewBox.MinY + (clientY - offsetY) / scale
            if isFinite vx && isFinite vy then Some(vx, vy) else None)

/// Invert relative client movement `(deltaClientX, deltaClientY)` to `viewBox`
/// delta under uniform `xMidYMid meet` scaling (charter §4.1).
let clientDeltaToViewBox
    (viewBox: ViewBox)
    (rect: Rect)
    (deltaClientX: float)
    (deltaClientY: float)
    : (float * float) option =
    if not (isFinite deltaClientX && isFinite deltaClientY) then
        None
    else
        uniformScale viewBox rect
        |> Option.bind (fun scale ->
            let dvx = deltaClientX / scale
            let dvy = deltaClientY / scale

            if isFinite dvx && isFinite dvy then
                Some(dvx, dvy)
            else
                None)

/// True when secondary pan (`panX` or `panY`) is declared.
let hasSecondaryPan (m: DrawingManipulation) : bool = m.PanX.IsSome || m.PanY.IsSome

/// True when any surface drag or pan channel is declared.
let hasPointerDrag (m: DrawingManipulation) : bool =
    m.X.IsSome || m.Y.IsSome || m.PanX.IsSome || m.PanY.IsSome

/// Resolve pointer drag mode for mouse/pen `pointerdown` (charter §4.2):
/// primary button (0, no Shift) -> `PrimaryDrag` (falling back to `SecondaryPan`);
/// `Shift` + primary, middle (1), or right (2) -> `SecondaryPan` when declared.
let pointerDragMode (m: DrawingManipulation) (button: int) (shiftKey: bool) : DragMode option =
    if button = 0 && not shiftKey then
        if m.X.IsSome || m.Y.IsSome then Some DragMode.PrimaryDrag
        elif hasSecondaryPan m then Some DragMode.SecondaryPan
        else None
    elif (button = 0 && shiftKey) || button = 1 || button = 2 then
        if hasSecondaryPan m then
            Some DragMode.SecondaryPan
        else
            None
    else
        None

/// Apply a viewBox delta to a linear axis from its gesture-start baseline snapshot.
let applyLinearDelta (axis: DrawingAxisBinding) (startValue: float) (deltaV: float) : float option =
    let next = startValue + deltaV * effectiveSensitivity axis

    if isFinite next then
        Some(clampChannel false axis next)
    else
        None

let private diffUpdate (currentValues: Map<string, float>) (key: string) (nextVal: float) : (string * float) option =
    if not (isFinite nextVal) then
        None
    else
        match Map.tryFind key currentValues with
        | Some cur when cur = nextVal -> None
        | _ -> Some(key, nextVal)

/// Compute channel updates for a single-pointer surface drag/pan frame from the
/// gesture-start snapshot (eliminating incremental floating-point drift; §4.2).
let dragUpdates
    (m: DrawingManipulation)
    (mode: DragMode)
    (viewBox: ViewBox)
    (rect: Rect)
    (startClientX: float, startClientY: float)
    (clientX: float, clientY: float)
    (startValues: Map<string, float>)
    (currentValues: Map<string, float>)
    : (string * float) list =
    match clientDeltaToViewBox viewBox rect (clientX - startClientX) (clientY - startClientY) with
    | None -> []
    | Some(dvx, dvy) ->
        let hAxis, vAxis =
            match mode with
            | DragMode.PrimaryDrag -> m.X, m.Y
            | DragMode.SecondaryPan -> m.PanX, m.PanY

        let stepAxis (axisOpt: DrawingAxisBinding option) (deltaV: float) =
            axisOpt
            |> Option.bind (fun axis ->
                let startVal =
                    Map.tryFind axis.StateKey startValues
                    |> Option.defaultWith (fun () -> resolveInitial false axis)

                applyLinearDelta axis startVal deltaV
                |> Option.bind (diffUpdate currentValues axis.StateKey))

        [ stepAxis hAxis dvx; stepAxis vAxis dvy ] |> List.choose id

/// Compute channel updates for a two-finger touch pan + pinch gesture from the
/// two-finger anchor snapshot (zero jump on finger-down / finger-up; §4.4).
let twoFingerUpdates
    (m: DrawingManipulation)
    (viewBox: ViewBox)
    (rect: Rect)
    (startMidX: float, startMidY: float, startDist: float)
    (curMidX: float, curMidY: float, curDist: float)
    (startValues: Map<string, float>)
    (currentValues: Map<string, float>)
    : (string * float) list =
    let panUpdates =
        match clientDeltaToViewBox viewBox rect (curMidX - startMidX) (curMidY - startMidY) with
        | None -> []
        | Some(dvx, dvy) ->
            let stepPan (axisOpt: DrawingAxisBinding option) (deltaV: float) =
                axisOpt
                |> Option.bind (fun axis ->
                    let startVal =
                        Map.tryFind axis.StateKey startValues
                        |> Option.defaultWith (fun () -> resolveInitial false axis)

                    applyLinearDelta axis startVal deltaV
                    |> Option.bind (diffUpdate currentValues axis.StateKey))

            [ stepPan m.PanX dvx; stepPan m.PanY dvy ] |> List.choose id

    let zoomUpdate =
        match m.Zoom with
        | Some z when isFinite startDist && isFinite curDist && startDist >= 1e-6 && curDist >= 1e-6 ->
            let ratio = curDist / startDist

            if isFinite ratio && ratio > 0.0 then
                let startZoom =
                    Map.tryFind z.StateKey startValues
                    |> Option.defaultWith (fun () -> resolveInitial true z)

                let rawNext = startZoom * Math.Pow(ratio, effectiveSensitivity z)

                if isFinite rawNext then
                    diffUpdate currentValues z.StateKey (clampChannel true z rawNext)
                else
                    None
            else
                None
        | _ -> None

    match zoomUpdate with
    | Some zu -> panUpdates @ [ zu ]
    | None -> panUpdates

/// Compute restore writes for cancelling an in-flight drag via `Escape` (§4.2).
let cancelRestoreUpdates
    (m: DrawingManipulation)
    (startValues: Map<string, float>)
    (currentValues: Map<string, float>)
    : (string * float) list =
    [ m.X; m.Y; m.PanX; m.PanY; m.Zoom ]
    |> List.choose (fun opt ->
        opt
        |> Option.bind (fun axis ->
            Map.tryFind axis.StateKey startValues
            |> Option.bind (diffUpdate currentValues axis.StateKey)))

/// Normative scroll-safety gate for wheel zoom (§4.5): armed only when the
/// drawing container holds focus OR a modifier (`Ctrl`/`Meta`/`Alt`) is held
/// (trackpad pinch synthesizes `ctrlKey = true`).
let isWheelArmed (containerContainsActiveElement: bool) (ctrlKey: bool) (metaKey: bool) (altKey: bool) : bool =
    containerContainsActiveElement || ctrlKey || metaKey || altKey

/// Compute next clamped zoom value for a wheel event (`deltaMode`: 0=pixel,
/// 1=line ×16, 2=page ×100; clamped to `[-3, 3]` steps; §4.5).
let wheelZoomNext (z: DrawingAxisBinding) (currentZoom: float) (deltaY: float) (deltaMode: int) : float option =
    if not (isFinite deltaY && isFinite currentZoom && currentZoom > 0.0) then
        None
    else
        let pxDelta =
            match deltaMode with
            | 1 -> deltaY * 16.0
            | 2 -> deltaY * 100.0
            | _ -> deltaY

        let deltaSteps = max -3.0 (min 3.0 (pxDelta / 100.0))

        let rawNext =
            currentZoom
            * Math.Pow(defaultZoomStepFactor, -deltaSteps * effectiveSensitivity z)

        if isFinite rawNext then
            let clamped = clampChannel true z rawNext
            if clamped <> currentZoom then Some clamped else None
        else
            None

/// Compute atomic reset writes for all declared channels when `m.Reset = true`
/// (omitting channels already equal to their resolved initial value; §4.6).
let resetUpdates (m: DrawingManipulation) (currentValues: Map<string, float>) : (string * float) list =
    if not m.Reset then
        []
    else
        [ false, m.X; false, m.Y; false, m.PanX; false, m.PanY; true, m.Zoom ]
        |> List.choose (fun (isZoom, opt) ->
            opt
            |> Option.bind (fun axis ->
                let init = resolveInitial isZoom axis
                diffUpdate currentValues axis.StateKey init))

/// Resolve a keyboard event on the focused drawing surface (charter §4.7).
/// Never intercepts `Tab`, `Ctrl+0`, `Ctrl+Plus`/`Ctrl+Minus`, or keys for
/// undeclared capabilities.
let keyIntent
    (m: DrawingManipulation)
    (viewBox: ViewBox)
    (key: string)
    (mods: KeyModifiers)
    (currentValues: Map<string, float>)
    : KeyOutcome =
    let noSysMod = not mods.Ctrl && not mods.Meta && not mods.Alt

    match key with
    | "Tab" -> KeyOutcome.Unhandled
    | "Escape" when noSysMod -> KeyOutcome.CancelDrag
    | ("0" | "Home") when noSysMod && m.Reset -> KeyOutcome.Updates(resetUpdates m currentValues)
    | ("+" | "=" | "-" | "_") when noSysMod ->
        match m.Zoom with
        | None -> KeyOutcome.Unhandled
        | Some z ->
            let zoomIn = (key = "+" || key = "=")

            let cur =
                Map.tryFind z.StateKey currentValues
                |> Option.defaultWith (fun () -> resolveInitial true z)

            let rawNext =
                match z.Step with
                | Some st when isFinite st && st > 0.0 ->
                    let delta = if mods.Shift then 2.0 * st else st
                    if zoomIn then cur + delta else cur - delta
                | _ ->
                    let factor =
                        if mods.Shift then
                            defaultZoomStepFactor * defaultZoomStepFactor
                        else
                            defaultZoomStepFactor

                    if zoomIn then cur * factor else cur / factor

            if isFinite rawNext then
                let clamped = clampChannel true z rawNext

                KeyOutcome.Updates(if clamped <> cur then [ z.StateKey, clamped ] else [])
            else
                KeyOutcome.Updates []
    | ("ArrowLeft" | "ArrowRight" | "ArrowUp" | "ArrowDown") when not mods.Meta && not mods.Alt ->
        let isHorizontal = (key = "ArrowLeft" || key = "ArrowRight")
        let dir = if key = "ArrowLeft" || key = "ArrowUp" then -1.0 else 1.0

        let primaryOpt, panOpt, span =
            if isHorizontal then
                m.X, m.PanX, viewBox.Width
            else
                m.Y, m.PanY, viewBox.Height

        let targetAndMult =
            match mods.Shift, mods.Ctrl with
            | false, false ->
                match primaryOpt with
                | Some a -> Some(a, 1.0)
                | None -> panOpt |> Option.map (fun p -> p, 1.0)
            | true, false ->
                match panOpt with
                | Some p -> Some(p, 1.0)
                | None -> primaryOpt |> Option.map (fun a -> a, 10.0)
            | false, true ->
                match primaryOpt with
                | Some a -> Some(a, 0.1)
                | None -> panOpt |> Option.map (fun p -> p, 0.1)
            | true, true ->
                match panOpt with
                | Some p -> Some(p, 0.1)
                | None -> primaryOpt |> Option.map (fun a -> a, 0.1)

        match targetAndMult with
        | None -> KeyOutcome.Unhandled
        | Some(axis, mult) ->
            let cur =
                Map.tryFind axis.StateKey currentValues
                |> Option.defaultWith (fun () -> resolveInitial false axis)

            let stepSize = effectiveLinearStep span axis
            let rawNext = cur + dir * effectiveSign axis * stepSize * mult

            if isFinite rawNext then
                let clamped = clampChannel false axis rawNext

                KeyOutcome.Updates(if clamped <> cur then [ axis.StateKey, clamped ] else [])
            else
                KeyOutcome.Updates []
    | _ -> KeyOutcome.Unhandled

/// Derive `aria-keyshortcuts` listing ONLY the shortcuts active for declared
/// channels (never advertising keys for undeclared capabilities; §4.7).
let ariaKeyShortcuts (m: DrawingManipulation) : string =
    [ if m.X.IsSome || m.PanX.IsSome then
          yield "ArrowLeft"
          yield "ArrowRight"
      if m.Y.IsSome || m.PanY.IsSome then
          yield "ArrowUp"
          yield "ArrowDown"
      if m.PanX.IsSome then
          yield "Shift+ArrowLeft"
          yield "Shift+ArrowRight"
      if m.PanY.IsSome then
          yield "Shift+ArrowUp"
          yield "Shift+ArrowDown"
      if m.Zoom.IsSome then
          yield "+"
          yield "-"
      if m.Reset then
          yield "0"
          yield "Home" ]
    |> String.concat " "

/// Construct the canonical `Action<'Msg>` (`Action.SetState` for 1 write,
/// `Action.Chain` for 2+ writes) for a list of `(stateKey, value)` updates (§5.2).
let updatesToAction<'Msg> (updates: (string * float) list) : Action<'Msg> option =
    match updates with
    | [] -> None
    | [ (key, value) ] -> Some(Action.SetState(key, Some(JVal.JFloat value), None))
    | many ->
        many
        |> List.map (fun (key, value) -> Action.SetState(key, Some(JVal.JFloat value), None))
        |> Action.Chain
        |> Some
