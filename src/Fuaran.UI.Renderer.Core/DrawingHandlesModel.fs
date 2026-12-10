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
// ============================================================================

open System
open System.Globalization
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
    { RoleDescription: string
      ValueMin: float
      ValueMax: float
      ValueNow: float
      ValueText: string
      KeyShortcuts: string }

let inline private isFinite (v: float) : bool =
    not (Double.IsNaN v) && not (Double.IsInfinity v)

let private clamp (lo: float) (hi: float) (v: float) : float = max lo (min hi v)

let private fmt (v: float) : string =
    // Avoid "-0" in screen-reader announcements.
    let clean = if v = 0.0 then 0.0 else v
    clean.ToString("0.####", CultureInfo.InvariantCulture)

/// Effective inclusive `[min, max]` X bounds in `viewBox` units (charter §2.3):
/// `xBounds` when present and finite/ordered, else `[viewBox.MinX, viewBox.MinX + viewBox.Width]`.
let effectiveXBounds (viewBox: ViewBox) (h: DrawingHandle) : float * float =
    match h.XBounds with
    | Some b when isFinite b.Min && isFinite b.Max && b.Min <= b.Max -> b.Min, b.Max
    | _ ->
        let lo = if isFinite viewBox.MinX then viewBox.MinX else 0.0

        let w =
            if isFinite viewBox.Width && viewBox.Width > 0.0 then
                viewBox.Width
            else
                100.0

        lo, lo + w

/// Effective inclusive `[min, max]` Y bounds in `viewBox` units (charter §2.3):
/// `yBounds` when present and finite/ordered, else `[viewBox.MinY, viewBox.MinY + viewBox.Height]`.
let effectiveYBounds (viewBox: ViewBox) (h: DrawingHandle) : float * float =
    match h.YBounds with
    | Some b when isFinite b.Min && isFinite b.Max && b.Min <= b.Max -> b.Min, b.Max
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

/// Resolve the current `(x, y)` coordinates of a handle in `viewBox` space:
/// bound axes read from `readNum` (clamped to effective bounds, falling back to
/// baseline when absent/non-finite); unbound axes stay locked at baseline.
let resolveCoords (viewBox: ViewBox) (readNum: string -> float option) (h: DrawingHandle) : float * float =
    let xLo, xHi = effectiveXBounds viewBox h
    let yLo, yHi = effectiveYBounds viewBox h

    let curX =
        match h.XStateKey with
        | Some k ->
            match readNum k with
            | Some v when isFinite v -> clamp xLo xHi v
            | _ -> resolveBaselineX viewBox h
        | None -> resolveBaselineX viewBox h

    let curY =
        match h.YStateKey with
        | Some k ->
            match readNum k with
            | Some v when isFinite v -> clamp yLo yHi v
            | _ -> resolveBaselineY viewBox h
        | None -> resolveBaselineY viewBox h

    curX, curY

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
/// `viewBox` point `(vx, vy)`, clamped to effective bounds with no-op suppression.
let moveToViewBoxUpdates
    (viewBox: ViewBox)
    (h: DrawingHandle)
    (vx: float, vy: float)
    (readNum: string -> float option)
    : (string * float) list =
    if not (isFinite vx && isFinite vy) then
        []
    else
        let xLo, xHi = effectiveXBounds viewBox h
        let yLo, yHi = effectiveYBounds viewBox h
        let curX, curY = resolveCoords viewBox readNum h

        let xUpdate =
            match h.XStateKey with
            | Some xKey ->
                let nextX = clamp xLo xHi vx

                if isFinite nextX && nextX <> curX then
                    Some(xKey, nextX)
                else
                    None
            | None -> None

        let yUpdate =
            match h.YStateKey with
            | Some yKey ->
                let nextY = clamp yLo yHi vy

                if isFinite nextY && nextY <> curY then
                    Some(yKey, nextY)
                else
                    None
            | None -> None

        [ xUpdate; yUpdate ] |> List.choose id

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
    let curX, curY = resolveCoords viewBox readNum h
    let xLo, xHi = effectiveXBounds viewBox h
    let yLo, yHi = effectiveYBounds viewBox h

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

/// Resolve a `keydown` event on a focused handle (charter §4.6, §4.7):
/// - `ArrowLeft`/`ArrowRight` move `x` by ∓step when `xStateKey = Some _`
/// - `ArrowUp`/`ArrowDown` move `y` by ∓step when `yStateKey = Some _`
/// - `Shift` = 10× coarse nudge, `Ctrl` = 0.1× fine nudge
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

        match key with
        | "Home" when not mods.Shift && not mods.Ctrl ->
            if hasExplicitBaseline h then
                HandleKeyOutcome.Updates(homeResetUpdates viewBox h readNum)
            else
                HandleKeyOutcome.Unhandled
        | ("ArrowLeft" | "ArrowRight") ->
            match h.XStateKey with
            | None -> HandleKeyOutcome.Unhandled
            | Some xKey ->
                let curX, _ = resolveCoords viewBox readNum h
                let lo, hi = effectiveXBounds viewBox h
                let dir = if key = "ArrowLeft" then -1.0 else 1.0
                let rawNext = curX + dir * effectiveStep viewBox h * nudgeMult

                if isFinite rawNext then
                    let nextX = clamp lo hi rawNext
                    HandleKeyOutcome.Updates(if nextX <> curX then [ xKey, nextX ] else [])
                else
                    HandleKeyOutcome.Updates []
        | ("ArrowUp" | "ArrowDown") ->
            match h.YStateKey with
            | None -> HandleKeyOutcome.Unhandled
            | Some yKey ->
                let _, curY = resolveCoords viewBox readNum h
                let lo, hi = effectiveYBounds viewBox h
                let dir = if key = "ArrowUp" then -1.0 else 1.0
                let rawNext = curY + dir * effectiveStep viewBox h * nudgeMult

                if isFinite rawNext then
                    let nextY = clamp lo hi rawNext
                    HandleKeyOutcome.Updates(if nextY <> curY then [ yKey, nextY ] else [])
                else
                    HandleKeyOutcome.Updates []
        | _ -> HandleKeyOutcome.Unhandled

/// Derive `aria-keyshortcuts` listing ONLY the shortcuts active for the handle's
/// bound axes and explicit baseline (charter §4.7).
let ariaKeyShortcuts (h: DrawingHandle) : string =
    [ if h.XStateKey.IsSome then
          yield "ArrowLeft"
          yield "ArrowRight"
          yield "Shift+ArrowLeft"
          yield "Shift+ArrowRight"
          yield "Control+ArrowLeft"
          yield "Control+ArrowRight"
      if h.YStateKey.IsSome then
          yield "ArrowUp"
          yield "ArrowDown"
          yield "Shift+ArrowUp"
          yield "Shift+ArrowDown"
          yield "Control+ArrowUp"
          yield "Control+ArrowDown"
      if hasExplicitBaseline h then
          yield "Home" ]
    |> String.concat " "

/// Derive the full ARIA slider projection for a handle at coordinates `(curX, curY)`
/// (charter §4.7).
let ariaAttributes (viewBox: ViewBox) (h: DrawingHandle) (curX: float, curY: float) : HandleAria =
    let is2D = h.XStateKey.IsSome && h.YStateKey.IsSome
    let xLo, xHi = effectiveXBounds viewBox h
    let yLo, yHi = effectiveYBounds viewBox h

    let valueMin, valueMax, valueNow =
        if h.XStateKey.IsSome then
            xLo, xHi, curX
        else
            yLo, yHi, curY

    let valueText =
        if is2D then "x " + fmt curX + ", y " + fmt curY
        elif h.XStateKey.IsSome then "x " + fmt curX
        else "y " + fmt curY

    { RoleDescription = if is2D then "2D handle" else "handle"
      ValueMin = valueMin
      ValueMax = valueMax
      ValueNow = valueNow
      ValueText = valueText
      KeyShortcuts = ariaKeyShortcuts h }

/// Snapshot all state keys referenced by `handles` as a `Map<stateKey, float>`.
let snapshotHandles
    (viewBox: ViewBox)
    (handles: DrawingHandle list)
    (readNum: string -> float option)
    : Map<string, float> =
    handles
    |> List.collect (fun h ->
        let x, y = resolveCoords viewBox readNum h

        [ h.XStateKey |> Option.map (fun k -> k, x)
          h.YStateKey |> Option.map (fun k -> k, y) ]
        |> List.choose id)
    |> Map.ofList
