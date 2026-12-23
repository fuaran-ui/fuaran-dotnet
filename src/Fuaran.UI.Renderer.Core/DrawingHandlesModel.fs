module Fuaran.UI.Renderer.DrawingHandlesModel

// ============================================================================
//  Fuaran — pure 2D draggable handle math for `DrawingSpec.Handles`
//  (Phase 3077, charter §2.3, §4.1, §4.3, §4.6–§4.7, §5.2)
//
//  Every coordinate inversion, handle bounds resolution, clamping, hit-testing
//  with last-in-list tie-breaking, keyboard arrow/Shift/Ctrl/Home intent
//  mapping, and ARIA metadata derivation lives here as pure, deterministic,
//  Fable-portable functions. Interactive renderers invoke these and dispatch
//  every non-empty result strictly through `Action.SetState` (wrapped in
//  `Action.Chain` when a 2D handle move updates both axes).
//
//  Phase 3129 (D94) — an axis with an `xScale` or a `yScale` keeps its value in the
//  scale's own terms, not in `viewBox` units, and `DrawingScales` turns one into the
//  other. Everything below is stated in an axis's own values, which on an axis with
//  no scale ARE its `viewBox` units, so the two kinds share each function.
// ============================================================================

open System
open System.Globalization
open Fuaran.UI
open Fuaran.UI.Types

/// Pure result of resolving a handle `keydown` event.
[<RequireQualifiedAccess>]
type HandleKeyOutcome =
    /// Key does not match any active declared capability on this handle (do not preventDefault).
    | Unhandled
    /// Key matched an active declared capability; apply the returned (stateKey, value) writes.
    | Updates of (string * float) list

/// ARIA projection for one interactive drawing handle (`role="slider"`).
type HandleAria =
    {
        RoleDescription: string
        ValueMin: float
        ValueMax: float
        ValueNow: float
        ValueText: string
        /// Which way the value runs on the screen, where it has one axis and a scale.
        Orientation: string option
        KeyShortcuts: string
    }

let inline private isFinite (v: float) : bool =
    not (Double.IsNaN v) && not (Double.IsInfinity v)

let private clamp (lo: float) (hi: float) (v: float) : float = max lo (min hi v)

/// The scale an axis turns places into values by: `None` where it has none, and where it
/// has one no place can be read back from (FUARAN216).
let private usable (scale: DrawingScale option) : DrawingScale option =
    scale |> Option.filter DrawingScales.isInvertible

let private fmt (v: float) : string =
    // Avoid "-0" in screen-reader announcements.
    let clean = if v = 0.0 then 0.0 else v
    clean.ToString("0.####", CultureInfo.InvariantCulture)

/// Effective inclusive `[min, max]` X bounds (charter §2.3): `xBounds` when present and
/// finite/ordered, else what the axis's scale covers, else `[viewBox.MinX, viewBox.MinX + viewBox.Width]`.
let effectiveXBounds (viewBox: ViewBox) (h: DrawingHandle) : float * float =
    match h.XBounds, usable h.XScale with
    | Some b, _ when isFinite b.Min && isFinite b.Max && b.Min <= b.Max -> b.Min, b.Max
    | _, Some s -> min s.ValueFrom s.ValueTo, max s.ValueFrom s.ValueTo
    | _ ->
        let lo = if isFinite viewBox.MinX then viewBox.MinX else 0.0

        let w =
            if isFinite viewBox.Width && viewBox.Width > 0.0 then
                viewBox.Width
            else
                100.0

        lo, lo + w

/// Effective inclusive `[min, max]` Y bounds (charter §2.3): `yBounds` when present and
/// finite/ordered, else what the axis's scale covers, else `[viewBox.MinY, viewBox.MinY + viewBox.Height]`.
let effectiveYBounds (viewBox: ViewBox) (h: DrawingHandle) : float * float =
    match h.YBounds, usable h.YScale with
    | Some b, _ when isFinite b.Min && isFinite b.Max && b.Min <= b.Max -> b.Min, b.Max
    | _, Some s -> min s.ValueFrom s.ValueTo, max s.ValueFrom s.ValueTo
    | _ ->
        let lo = if isFinite viewBox.MinY then viewBox.MinY else 0.0

        let ht =
            if isFinite viewBox.Height && viewBox.Height > 0.0 then
                viewBox.Height
            else
                100.0

        lo, lo + ht

/// Resolved baseline X coordinate (default `viewBox.MinX + viewBox.Width / 2.0`,
/// clamped to effective `xBounds`; charter §2.3).
let resolveBaselineX (viewBox: ViewBox) (h: DrawingHandle) : float =
    let lo, hi = effectiveXBounds viewBox h

    let raw =
        match h.X with
        | Some x when isFinite x -> x
        | _ ->
            if isFinite viewBox.MinX && isFinite viewBox.Width then
                viewBox.MinX + viewBox.Width / 2.0
            else
                (lo + hi) / 2.0

    clamp lo hi raw

/// Resolved baseline Y coordinate (default `viewBox.MinY + viewBox.Height / 2.0`,
/// clamped to effective `yBounds`; charter §2.3).
let resolveBaselineY (viewBox: ViewBox) (h: DrawingHandle) : float =
    let lo, hi = effectiveYBounds viewBox h

    let raw =
        match h.Y with
        | Some y when isFinite y -> y
        | _ ->
            if isFinite viewBox.MinY && isFinite viewBox.Height then
                viewBox.MinY + viewBox.Height / 2.0
            else
                (lo + hi) / 2.0

    clamp lo hi raw

/// The ends an axis can reach: its bounds, cut on a scale to what the scale covers and to
/// the step's grid.
let private reach (scale: DrawingScale option) (step: float option) (bounds: float * float) : float * float =
    match usable scale with
    | Some s -> DrawingScales.limits s bounds step
    | None -> bounds

/// The current `(x, y)` VALUES of a handle, each in its axis's own terms: bound axes read
/// from `readNum` (clamped to what the axis can reach, falling back to baseline when
/// absent/non-finite); unbound axes stay locked at baseline.
let resolveValues (viewBox: ViewBox) (readNum: string -> float option) (h: DrawingHandle) : float * float =
    let current (key: string option) (scale: DrawingScale option) (bounds: float * float) (baseline: float) =
        let lo, hi =
            match usable scale with
            | Some s -> DrawingScales.limits s bounds None
            | None -> bounds

        match key |> Option.bind readNum with
        | Some v when isFinite v -> clamp lo hi v
        | _ when scale.IsSome -> clamp lo hi baseline
        | _ -> baseline

    current h.XStateKey h.XScale (effectiveXBounds viewBox h) (resolveBaselineX viewBox h),
    current h.YStateKey h.YScale (effectiveYBounds viewBox h) (resolveBaselineY viewBox h)

/// The current `(x, y)` coordinates of a handle in `viewBox` space: its values, each put
/// where its axis's scale stands it.
let resolveCoords (viewBox: ViewBox) (readNum: string -> float option) (h: DrawingHandle) : float * float =
    let place (scale: DrawingScale option) (v: float) =
        match usable scale with
        | Some s -> DrawingScales.forward s v
        | None -> v

    let x, y = resolveValues viewBox readNum h
    place h.XScale x, place h.YScale y

/// Effective keyboard arrow-nudge step in `viewBox` units (default
/// `max(viewBox.Width, viewBox.Height) / 100.0`; charter §2.3).
let effectiveStep (viewBox: ViewBox) (h: DrawingHandle) : float =
    match h.Step with
    | Some st when isFinite st && st > 0.0 -> st
    | _ ->
        let span =
            if isFinite viewBox.Width && isFinite viewBox.Height then
                max viewBox.Width viewBox.Height
            else
                100.0

        if isFinite span && span > 0.0 then span / 100.0 else 1.0

/// Effective pointer hit-target radius in `viewBox` units (default
/// `max(viewBox.Width, viewBox.Height) * 0.04`; charter §2.3).
let effectiveHitRadius (viewBox: ViewBox) (h: DrawingHandle) : float =
    match h.HitRadius with
    | Some r when isFinite r && r > 0.0 -> r
    | _ ->
        let span =
            if isFinite viewBox.Width && isFinite viewBox.Height then
                max viewBox.Width viewBox.Height
            else
                100.0

        if isFinite span && span > 0.0 then span * 0.04 else 4.0

/// Effective hit radius expanded when needed to guarantee at least a 24×24 CSS px
/// accessible target (WCAG 2.2 SC 2.5.8; charter §2.3).
let accessibleHitRadius (viewBox: ViewBox) (rectOpt: DrawingManipulationModel.Rect option) (h: DrawingHandle) : float =
    let baseR = effectiveHitRadius viewBox h

    match rectOpt |> Option.bind (DrawingManipulationModel.uniformScale viewBox) with
    | Some scale when isFinite scale && scale > 0.0 -> max baseR (12.0 / scale)
    | _ -> baseR

/// Pure hit-testing in `viewBox` space over `handles` with **last-in-list wins**
/// tie-breaking matching SVG painter's order (charter §4.3).
let hitTestViewBox
    (viewBox: ViewBox)
    (readNum: string -> float option)
    (handles: DrawingHandle list)
    (vx: float, vy: float)
    : DrawingHandle option =
    if not (isFinite vx && isFinite vy) then
        None
    else
        handles
        |> List.rev
        |> List.tryFind (fun h ->
            let hx, hy = resolveCoords viewBox readNum h
            let r = effectiveHitRadius viewBox h
            let dx = vx - hx
            let dy = vy - hy
            dx * dx + dy * dy <= r * r)

/// Pure hit-testing from client coordinates `(clientX, clientY)` using
/// `viewBox` absolute inversion (§4.1) and last-in-list tie-breaking (§4.3).
let hitTestClient
    (viewBox: ViewBox)
    (rect: DrawingManipulationModel.Rect)
    (readNum: string -> float option)
    (handles: DrawingHandle list)
    (clientX: float, clientY: float)
    : DrawingHandle option =
    DrawingManipulationModel.clientToViewBox viewBox rect clientX clientY
    |> Option.bind (hitTestViewBox viewBox readNum handles)

/// Compute `(stateKey, value)` writes for moving a single handle to an absolute
/// `viewBox` point `(vx, vy)`, clamped to effective bounds with no-op suppression, and
/// on a scaled axis put on the step's grid.
let moveToViewBoxUpdates
    (viewBox: ViewBox)
    (h: DrawingHandle)
    (vx: float, vy: float)
    (readNum: string -> float option)
    : (string * float) list =
    if not (isFinite vx && isFinite vy) then
        []
    else
        let curX, curY = resolveValues viewBox readNum h

        let moved (key: string option) scale (bounds: float * float) (cur: float) (place: float) =
            key
            |> Option.bind (fun key ->
                let next =
                    match usable scale with
                    | Some s -> DrawingScales.valueAt s bounds h.Step place
                    | None -> clamp (fst bounds) (snd bounds) place

                if isFinite next && next <> cur then
                    Some(key, next)
                else
                    None)

        [ moved h.XStateKey h.XScale (effectiveXBounds viewBox h) curX vx
          moved h.YStateKey h.YScale (effectiveYBounds viewBox h) curY vy ]
        |> List.choose id

/// Compute `(stateKey, value)` writes for dragging a handle to client position
/// `(clientX, clientY)` (charter §4.1, §4.3).
let dragUpdates
    (viewBox: ViewBox)
    (rect: DrawingManipulationModel.Rect)
    (h: DrawingHandle)
    (clientX: float, clientY: float)
    (readNum: string -> float option)
    : (string * float) list =
    match DrawingManipulationModel.clientToViewBox viewBox rect clientX clientY with
    | None -> []
    | Some pt -> moveToViewBoxUpdates viewBox h pt readNum

/// True when the handle declares an explicit baseline (`x` or `y`) on at least
/// one bound axis, making `Home` reset active (charter §4.6, §4.7).
let hasExplicitBaseline (h: DrawingHandle) : bool =
    (h.XStateKey.IsSome && h.X.IsSome) || (h.YStateKey.IsSome && h.Y.IsSome)

/// Compute `(stateKey, value)` writes for pressing `Home` on a focused handle:
/// resets each bound axis that carries an explicit `x`/`y` baseline (no-op on
/// axes with no declared baseline; charter §4.6).
let homeResetUpdates (viewBox: ViewBox) (h: DrawingHandle) (readNum: string -> float option) : (string * float) list =
    let curX, curY = resolveValues viewBox readNum h
    let xLo, xHi = reach h.XScale None (effectiveXBounds viewBox h)
    let yLo, yHi = reach h.YScale None (effectiveYBounds viewBox h)

    let xUpdate =
        match h.XStateKey, h.X with
        | Some xKey, Some bx when isFinite bx ->
            let target = clamp xLo xHi bx
            if target <> curX then Some(xKey, target) else None
        | _ -> None

    let yUpdate =
        match h.YStateKey, h.Y with
        | Some yKey, Some by when isFinite by ->
            let target = clamp yLo yHi by
            if target <> curY then Some(yKey, target) else None
        | _ -> None

    [ xUpdate; yUpdate ] |> List.choose id

/// The one axis a handle moves along where that axis has a scale, `true` for x: every
/// arrow then moves it, right and up to a greater value, so none is left to scroll the page
/// or to move whatever the handle lies on (Phase 3129, D94).
let private soleScaledAxis (h: DrawingHandle) : bool option =
    match h.XStateKey, h.YStateKey with
    | Some _, None when (usable h.XScale).IsSome -> Some true
    | None, Some _ when (usable h.YScale).IsSome -> Some false
    | _ -> None

/// Resolve a `keydown` event on a focused handle (charter §4.6, §4.7):
/// - `ArrowLeft`/`ArrowRight` move `x` by ∓step when `xStateKey = Some _`
/// - `ArrowUp`/`ArrowDown` move `y` by ∓step when `yStateKey = Some _`
/// - on an axis with a scale, `ArrowRight` and `ArrowUp` go to a greater value, and
///   a handle with one such axis takes all four
/// - `Shift` = 10× coarse nudge, `Ctrl` = 0.1× fine nudge (never less than one step of
///   a scale's grid)
/// - `Home` (no modifiers) resets bound axis(es) to explicit `x`/`y` baseline
/// - `Tab`, `Shift+Tab`, and any unbound key return `Unhandled` (never preventDefault).
let keyIntent
    (viewBox: ViewBox)
    (h: DrawingHandle)
    (key: string)
    (mods: DrawingManipulationModel.KeyModifiers)
    (readNum: string -> float option)
    : HandleKeyOutcome =
    if mods.Meta || mods.Alt then
        HandleKeyOutcome.Unhandled
    else
        let nudgeMult =
            if mods.Shift && not mods.Ctrl then 10.0
            elif mods.Ctrl && not mods.Shift then 0.1
            else 1.0

        let curX, curY = resolveValues viewBox readNum h

        // `ahead` is whether the arrow points the way `viewBox` units grow, and `up` whether
        // it points to a greater value of a scale.
        let nudge (stateKey: string option) scale (bounds: float * float) cur (ahead: bool) (up: bool) =
            match stateKey with
            | None -> HandleKeyOutcome.Unhandled
            | Some stateKey ->
                let next =
                    match usable scale with
                    | Some s -> DrawingScales.nudge s bounds h.Step cur up nudgeMult
                    | None ->
                        let dir = if ahead then 1.0 else -1.0
                        let raw = cur + dir * effectiveStep viewBox h * nudgeMult

                        if isFinite raw then
                            clamp (fst bounds) (snd bounds) raw
                        else
                            cur

                HandleKeyOutcome.Updates(if next <> cur then [ stateKey, next ] else [])

        let alongX = nudge h.XStateKey h.XScale (effectiveXBounds viewBox h) curX
        let alongY = nudge h.YStateKey h.YScale (effectiveYBounds viewBox h) curY

        match key, soleScaledAxis h with
        | "Home", _ when not mods.Shift && not mods.Ctrl ->
            if hasExplicitBaseline h then
                HandleKeyOutcome.Updates(homeResetUpdates viewBox h readNum)
            else
                HandleKeyOutcome.Unhandled
        | ("ArrowLeft" | "ArrowRight" | "ArrowUp" | "ArrowDown"), Some onX ->
            let up = key = "ArrowRight" || key = "ArrowUp"
            (if onX then alongX else alongY) up up
        | ("ArrowLeft" | "ArrowRight"), None -> alongX (key = "ArrowRight") (key = "ArrowRight")
        | ("ArrowUp" | "ArrowDown"), None -> alongY (key = "ArrowDown") (key = "ArrowUp")
        | _ -> HandleKeyOutcome.Unhandled

/// Derive `aria-keyshortcuts` listing ONLY the shortcuts active for the handle's
/// bound axes and explicit baseline (charter §4.7).
let ariaKeyShortcuts (h: DrawingHandle) : string =
    let sole = (soleScaledAxis h).IsSome

    [ if h.XStateKey.IsSome || sole then
          yield "ArrowLeft"
          yield "ArrowRight"
          yield "Shift+ArrowLeft"
          yield "Shift+ArrowRight"
          yield "Control+ArrowLeft"
          yield "Control+ArrowRight"
      if h.YStateKey.IsSome || sole then
          yield "ArrowUp"
          yield "ArrowDown"
          yield "Shift+ArrowUp"
          yield "Shift+ArrowDown"
          yield "Control+ArrowUp"
          yield "Control+ArrowDown"
      if hasExplicitBaseline h then
          yield "Home" ]
    |> String.concat " "

/// A value as a scale writes it, where nothing else says how: a day or an instant as state
/// holds it, a number shortly.
let private scaleWords (scale: DrawingScale) (v: float) : string =
    match DrawingScales.toHeld scale.Kind v with
    | Fuaran.Core.JStr text -> text
    | _ -> fmt v

/// Derive the full ARIA slider projection for a handle at the values `(curX, curY)`
/// (`resolveValues`; charter §4.7).
let ariaAttributes (viewBox: ViewBox) (h: DrawingHandle) (curX: float, curY: float) : HandleAria =
    let is2D = h.XStateKey.IsSome && h.YStateKey.IsSome

    let (valueMin, valueMax), valueNow =
        if h.XStateKey.IsSome then
            reach h.XScale h.Step (effectiveXBounds viewBox h), curX
        else
            reach h.YScale h.Step (effectiveYBounds viewBox h), curY

    let words (axis: string) (scale: DrawingScale option) (v: float) =
        match usable scale with
        | Some s -> (if is2D then axis + " " else "") + scaleWords s v
        | None -> axis + " " + fmt v

    let valueText =
        if is2D then
            words "x" h.XScale curX + ", " + words "y" h.YScale curY
        elif h.XStateKey.IsSome then
            words "x" h.XScale curX
        else
            words "y" h.YScale curY

    { RoleDescription = if is2D then "2D handle" else "handle"
      ValueMin = valueMin
      ValueMax = valueMax
      ValueNow = valueNow
      ValueText = valueText
      Orientation =
        soleScaledAxis h
        |> Option.map (fun onX -> if onX then "horizontal" else "vertical")
      KeyShortcuts = ariaKeyShortcuts h }

/// What each axis of a drawing's handles is written in, by its state key.
let private kindOfKey (handles: DrawingHandle list) (key: string) : DrawingScaleKind =
    handles
    |> List.tryPick (fun h ->
        if h.XStateKey = Some key then Some h.XScale
        elif h.YStateKey = Some key then Some h.YScale
        else None)
    |> Option.bind usable
    |> Option.map _.Kind
    |> Option.defaultValue DrawingScaleKind.Linear

/// `readNum` over what state holds: a number, or on a scale of days or instants the text of
/// one. Whatever is no value on its axis reads as nothing held.
let readHeld (handles: DrawingHandle list) (read: string -> Fuaran.Core.JVal option) (key: string) : float option =
    read key |> Option.bind (DrawingScales.ofHeld (kindOfKey handles key))

/// A move as state holds it.
let toHeld (handles: DrawingHandle list) (updates: (string * float) list) : (string * Fuaran.Core.JVal) list =
    updates
    |> List.map (fun (key, v) -> key, DrawingScales.toHeld (kindOfKey handles key) v)

/// Snapshot all state keys referenced by `handles` as a `Map<stateKey, float>`.
let snapshotHandles
    (viewBox: ViewBox)
    (handles: DrawingHandle list)
    (readNum: string -> float option)
    : Map<string, float> =
    handles
    |> List.collect (fun h ->
        let x, y = resolveValues viewBox readNum h

        [ h.XStateKey |> Option.map (fun k -> k, x)
          h.YStateKey |> Option.map (fun k -> k, y) ]
        |> List.choose id)
    |> Map.ofList
