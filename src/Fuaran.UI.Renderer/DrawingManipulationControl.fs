module Fuaran.UI.Renderer.DrawingManipulationControl

// ============================================================================
//  Fuaran — interactive 2D surface manipulation React component for
//  `DrawingSpec.Manipulation` (Phase 3076, charter §4.2–§4.7, §5.2)
//
//  Every geometric calculation, drag/pan delta from gesture-start snapshot,
//  two-finger pinch/pan step, scroll-safe wheel gate, reset calculation,
//  keyboard intent resolution, and `aria-keyshortcuts` derivation lives in
//  `DrawingManipulationModel` (`Fuaran.UI.Renderer.Core`).
//
//  This component owns DOM lifecycle only: pointer capture, touch pointer map
//  with jump-free 1↔2 finger re-anchoring, non-passive focus-or-modifier-gated
//  wheel listener (attached strictly when `zoom` is declared), dblclick reset,
//  keyboard handling, and `Escape` drag cancellation — dispatching strictly
//  through `Action.SetState` / `Action.Chain` via `props.dispatchUpdates`.
// ============================================================================

#nowarn "3261"

open System
open Fable.Core
open Fuaran.UI.Types
open Fuaran.UI.Renderer.ReactBinding

type DrawingManipulationProps =
    {| spec: DrawingSpec
       manipulation: DrawingManipulation
       ariaLabel: string
       svgElement: RenderedElement
       readCurrent: unit -> Map<string, float>
       dispatchUpdates: (string * float) list -> unit |}

type private GestureState =
    | Idle
    | SinglePointer of
        pointerId: int *
        mode: DrawingManipulationModel.DragMode *
        startX: float *
        startY: float *
        startValues: Map<string, float> *
        suppressContextMenu: bool
    | TwoFinger of
        p1: int *
        p2: int *
        startMidX: float *
        startMidY: float *
        startDist: float *
        startValues: Map<string, float>

[<Emit("(function(el){if(!el)return null;var s=(el.querySelector&&el.querySelector('svg'))||el;var r=s.getBoundingClientRect();return [r.left,r.top,r.width,r.height];})($0)")>]
let private readSvgRectRaw (containerEl: obj) : float[] = jsNative

let private readSvgRect (containerEl: obj) : DrawingManipulationModel.Rect option =
    let arr = readSvgRectRaw containerEl

    if isNull arr || arr.Length < 4 then
        None
    else
        Some
            { Left = arr[0]
              Top = arr[1]
              Width = arr[2]
              Height = arr[3] }

[<Emit("(function(el){try{if(el&&el.focus)el.focus({preventScroll:true});}catch(_){}})($0)")>]
let private focusNoScroll (containerEl: obj) : unit = jsNative

[<Emit("(function(el,pid){try{if(el&&el.setPointerCapture)el.setPointerCapture(pid);}catch(_){}})($0,$1)")>]
let private setCapture (containerEl: obj) (pointerId: int) : unit = jsNative

[<Emit("(function(el,pid){try{if(el&&el.hasPointerCapture&&el.hasPointerCapture(pid)&&el.releasePointerCapture)el.releasePointerCapture(pid);}catch(_){}})($0,$1)")>]
let private releaseCapture (containerEl: obj) (pointerId: int) : unit = jsNative

[<Emit("(function(ev){try{var t=ev&&ev.target;return !!(t&&t.closest&&t.closest('.fuaran-drawing-handle'));}catch(_){return false;}})($0)")>]
let private isInsideHandle (ev: obj) : bool = jsNative

[<Emit("(function(el){try{return !!(el&&typeof document!=='undefined'&&document.activeElement&&el.contains(document.activeElement));}catch(_){return false;}})($0)")>]
let private containsActiveElement (containerEl: obj) : bool = jsNative

[<Emit("$0.preventDefault()")>]
let private preventDefault (ev: obj) : unit = jsNative

[<Emit("($0.pointerId|0)")>]
let private evPointerId (ev: obj) : int = jsNative

[<Emit("($0.pointerType||'')")>]
let private evPointerType (ev: obj) : string = jsNative

[<Emit("($0.button|0)")>]
let private evButton (ev: obj) : int = jsNative

[<Emit("(+$0.clientX)")>]
let private evClientX (ev: obj) : float = jsNative

[<Emit("(+$0.clientY)")>]
let private evClientY (ev: obj) : float = jsNative

[<Emit("(!!$0.shiftKey)")>]
let private evShiftKey (ev: obj) : bool = jsNative

[<Emit("(!!$0.ctrlKey)")>]
let private evCtrlKey (ev: obj) : bool = jsNative

[<Emit("(!!$0.metaKey)")>]
let private evMetaKey (ev: obj) : bool = jsNative

[<Emit("(!!$0.altKey)")>]
let private evAltKey (ev: obj) : bool = jsNative

[<Emit("(+$0.deltaY)")>]
let private evDeltaY (ev: obj) : float = jsNative

[<Emit("($0.deltaMode|0)")>]
let private evDeltaMode (ev: obj) : int = jsNative

[<Emit("""(function(el, handler){
  if (!el || !el.addEventListener) return function(){};
  el.addEventListener('wheel', handler, { passive: false });
  return function(){ el.removeEventListener('wheel', handler); };
})($0, $1)""")>]
let private attachWheel (containerEl: obj) (handler: obj -> unit) : unit -> unit = jsNative

let private twoPointMetrics (x1: float, y1: float) (x2: float, y2: float) : float * float * float =
    let mx = (x1 + x2) / 2.0
    let my = (y1 + y2) / 2.0
    let dx = x2 - x1
    let dy = y2 - y1
    mx, my, sqrt (dx * dx + dy * dy)

let private renderDrawingManipulation (props: DrawingManipulationProps) : RenderedElement =
    let containerRef = React.useElementRef ()
    let dragging, setDragging = React.useState false
    let gestureRef = React.useRef<GestureState> GestureState.Idle
    let touchPointsRef = React.useRef<Map<int, float * float>> Map.empty
    let suppressNextContextRef = React.useRef<bool> false
    let latestPropsRef = React.useRef<DrawingManipulationProps> props
    latestPropsRef.current <- props

    let hasZoom = props.manipulation.Zoom.IsSome
    let noTeardown: unit -> unit = id

    // Scroll-safe wheel listener: attached strictly when `manipulation.zoom` is
    // declared (`passive: false` so armed zoom can call `preventDefault()` while
    // unfocused wheel events flow straight through to page scroll; §4.5).
    React.useEffect (
        (fun () ->
            if not hasZoom then
                noTeardown
            else
                match containerRef.current with
                | None -> noTeardown
                | Some el ->
                    let elObj = box el

                    attachWheel elObj (fun (ev: obj) ->
                        let p = latestPropsRef.current

                        match p.manipulation.Zoom with
                        | None -> ()
                        | Some z ->
                            let armed =
                                DrawingManipulationModel.isWheelArmed
                                    (containsActiveElement elObj)
                                    (evCtrlKey ev)
                                    (evMetaKey ev)
                                    (evAltKey ev)

                            if armed then
                                preventDefault ev
                                let cur = p.readCurrent ()

                                let curZoom =
                                    Map.tryFind z.StateKey cur
                                    |> Option.defaultWith (fun () -> DrawingManipulationModel.resolveInitial true z)

                                match
                                    DrawingManipulationModel.wheelZoomNext z curZoom (evDeltaY ev) (evDeltaMode ev)
                                with
                                | Some nextZoom -> p.dispatchUpdates [ z.StateKey, nextZoom ]
                                | None -> ())),
        [| box hasZoom |]
    )

    let className =
        if dragging then
            "fuaran-drawing-interactive fuaran-drawing-surface fuaran-drawing-surface--dragging"
        else
            "fuaran-drawing-interactive fuaran-drawing-surface"

    let shortcuts = DrawingManipulationModel.ariaKeyShortcuts props.manipulation

    let onPointerDown (ev: obj) =
        if not (isInsideHandle ev) then
            match containerRef.current with
            | None -> ()
            | Some el ->
                let elObj = box el
                let p = latestPropsRef.current
                let m = p.manipulation
                focusNoScroll elObj
                let pid = evPointerId ev
                let cx = evClientX ev
                let cy = evClientY ev
                let ptype = evPointerType ev

                if ptype = "touch" then
                    let active = touchPointsRef.current

                    if Map.containsKey pid active || active.Count < 2 then
                        let nextActive = Map.add pid (cx, cy) active
                        touchPointsRef.current <- nextActive
                        setCapture elObj pid

                        let entries = Map.toList nextActive

                        match entries with
                        | [ (p1, (x1, y1)) ] ->
                            match DrawingManipulationModel.pointerDragMode m 0 false with
                            | Some mode ->
                                gestureRef.current <-
                                    GestureState.SinglePointer(p1, mode, x1, y1, p.readCurrent (), false)

                                setDragging true
                            | None -> gestureRef.current <- GestureState.Idle
                        | [ (p1, pt1); (p2, pt2) ] ->
                            let mx, my, dist = twoPointMetrics pt1 pt2

                            gestureRef.current <- GestureState.TwoFinger(p1, p2, mx, my, dist, p.readCurrent ())

                            setDragging true
                        | _ -> ()
                else
                    let btn = evButton ev
                    let shift = evShiftKey ev

                    match DrawingManipulationModel.pointerDragMode m btn shift with
                    | Some mode ->
                        preventDefault ev
                        setCapture elObj pid
                        let suppressCtx = (btn = 2 && DrawingManipulationModel.hasSecondaryPan m)
                        suppressNextContextRef.current <- suppressCtx

                        gestureRef.current <-
                            GestureState.SinglePointer(pid, mode, cx, cy, p.readCurrent (), suppressCtx)

                        setDragging true
                    | None -> ()

    let onPointerMove (ev: obj) =
        match containerRef.current with
        | None -> ()
        | Some el ->
            let elObj = box el
            let p = latestPropsRef.current
            let pid = evPointerId ev
            let cx = evClientX ev
            let cy = evClientY ev

            if evPointerType ev = "touch" && Map.containsKey pid touchPointsRef.current then
                touchPointsRef.current <- Map.add pid (cx, cy) touchPointsRef.current

            match gestureRef.current, readSvgRect elObj with
            | GestureState.SinglePointer(activeId, mode, sx, sy, startVals, _), Some rect when activeId = pid ->
                let updates =
                    DrawingManipulationModel.dragUpdates
                        p.manipulation
                        mode
                        p.spec.ViewBox
                        rect
                        (sx, sy)
                        (cx, cy)
                        startVals
                        (p.readCurrent ())

                if not (List.isEmpty updates) then
                    p.dispatchUpdates updates
            | GestureState.TwoFinger(p1, p2, smx, smy, sdist, startVals), Some rect when pid = p1 || pid = p2 ->
                match Map.tryFind p1 touchPointsRef.current, Map.tryFind p2 touchPointsRef.current with
                | Some pt1, Some pt2 ->
                    let cmx, cmy, cdist = twoPointMetrics pt1 pt2

                    let updates =
                        DrawingManipulationModel.twoFingerUpdates
                            p.manipulation
                            p.spec.ViewBox
                            rect
                            (smx, smy, sdist)
                            (cmx, cmy, cdist)
                            startVals
                            (p.readCurrent ())

                    if not (List.isEmpty updates) then
                        p.dispatchUpdates updates
                | _ -> ()
            | _ -> ()

    let finishPointer (ev: obj) =
        let pid = evPointerId ev

        match containerRef.current with
        | Some el -> releaseCapture (box el) pid
        | None -> ()

        let p = latestPropsRef.current

        if evPointerType ev = "touch" && Map.containsKey pid touchPointsRef.current then
            let remaining = Map.remove pid touchPointsRef.current
            touchPointsRef.current <- remaining

            match Map.toList remaining with
            | [ (survId, (sx, sy)) ] ->
                // Re-anchor surviving finger cleanly at its current position and
                // current channel values — zero jump on finger-up (§4.4).
                match DrawingManipulationModel.pointerDragMode p.manipulation 0 false with
                | Some mode ->
                    gestureRef.current <- GestureState.SinglePointer(survId, mode, sx, sy, p.readCurrent (), false)
                    setDragging true
                | None ->
                    gestureRef.current <- GestureState.Idle
                    setDragging false
            | [] ->
                gestureRef.current <- GestureState.Idle
                setDragging false
            | _ -> ()
        else
            match gestureRef.current with
            | GestureState.SinglePointer(activeId, _, _, _, _, _) when activeId = pid ->
                gestureRef.current <- GestureState.Idle
                setDragging false
            | _ -> ()

    let onContextMenu (ev: obj) =
        let p = latestPropsRef.current

        if DrawingManipulationModel.hasSecondaryPan p.manipulation then
            let activeRight =
                match gestureRef.current with
                | GestureState.SinglePointer(_, _, _, _, _, true) -> true
                | _ -> false

            if activeRight || suppressNextContextRef.current then
                preventDefault ev
                suppressNextContextRef.current <- false

    let onDoubleClick (ev: obj) =
        if not (isInsideHandle ev) then
            let p = latestPropsRef.current

            if p.manipulation.Reset then
                let updates =
                    DrawingManipulationModel.resetUpdates p.manipulation (p.readCurrent ())

                if not (List.isEmpty updates) then
                    p.dispatchUpdates updates

    let onKeyDown (ev: Browser.Types.KeyboardEvent) =
        let p = latestPropsRef.current

        let mods: DrawingManipulationModel.KeyModifiers =
            { Shift = ev.shiftKey
              Ctrl = ev.ctrlKey
              Meta = ev.metaKey
              Alt = ev.altKey }

        match DrawingManipulationModel.keyIntent p.manipulation p.spec.ViewBox ev.key mods (p.readCurrent ()) with
        | DrawingManipulationModel.KeyOutcome.Unhandled -> ()
        | DrawingManipulationModel.KeyOutcome.CancelDrag ->
            match gestureRef.current with
            | GestureState.Idle -> ()
            | GestureState.SinglePointer(pid, _, _, _, startVals, _) ->
                ev.preventDefault ()

                match containerRef.current with
                | Some el -> releaseCapture (box el) pid
                | None -> ()

                touchPointsRef.current <- Map.empty
                gestureRef.current <- GestureState.Idle
                setDragging false

                let restore =
                    DrawingManipulationModel.cancelRestoreUpdates p.manipulation startVals (p.readCurrent ())

                if not (List.isEmpty restore) then
                    p.dispatchUpdates restore
            | GestureState.TwoFinger(p1, p2, _, _, _, startVals) ->
                ev.preventDefault ()

                match containerRef.current with
                | Some el ->
                    releaseCapture (box el) p1
                    releaseCapture (box el) p2
                | None -> ()

                touchPointsRef.current <- Map.empty
                gestureRef.current <- GestureState.Idle
                setDragging false

                let restore =
                    DrawingManipulationModel.cancelRestoreUpdates p.manipulation startVals (p.readCurrent ())

                if not (List.isEmpty restore) then
                    p.dispatchUpdates restore
        | DrawingManipulationModel.KeyOutcome.Updates updates ->
            ev.preventDefault ()

            if not (List.isEmpty updates) then
                p.dispatchUpdates updates

    Html.div
        [ prop.ref containerRef
          prop.className className
          prop.custom ("role", "group")
          prop.custom ("aria-roledescription", "interactive drawing")
          prop.tabIndex 0
          prop.custom ("aria-label", props.ariaLabel)
          if shortcuts <> "" then
              prop.custom ("aria-keyshortcuts", shortcuts)
          prop.onKeyDown onKeyDown
          prop.custom ("onPointerDown", onPointerDown)
          prop.custom ("onPointerMove", onPointerMove)
          prop.custom ("onPointerUp", finishPointer)
          prop.custom ("onPointerCancel", finishPointer)
          prop.custom ("onContextMenu", onContextMenu)
          prop.custom ("onDoubleClick", onDoubleClick)
          prop.children [ props.svgElement ] ]

/// Mount the interactive drawing surface component.
let surface (props: DrawingManipulationProps) : RenderedElement =
    ReactInterop.createComponent (box renderDrawingManipulation) (box props)
