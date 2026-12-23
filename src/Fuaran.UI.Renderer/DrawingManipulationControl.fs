module Fuaran.UI.Renderer.DrawingManipulationControl

// ============================================================================
//  Fuaran — interactive 2D surface manipulation & draggable handles React
//  component for `DrawingSpec.Manipulation` and `DrawingSpec.Handles`
//  (Phases 3076–3077, charter §4.2–§4.7, §5.2)
//
//  Every geometric calculation, drag/pan delta from gesture-start snapshot,
//  two-finger pinch/pan step, scroll-safe wheel gate, reset calculation,
//  handle coordinate resolution/clamping, keyboard intent resolution, and
//  ARIA derivation lives in `DrawingManipulationModel` and
//  `DrawingHandlesModel` (`Fuaran.UI.Renderer.Core`).
//
//  This component owns DOM lifecycle only: pointer capture, handle-over-surface
//  hit precedence (`stopPropagation()` + handle capture above shapes), touch
//  pointer map with jump-free 1↔2 finger re-anchoring, non-passive
//  focus-or-modifier-gated wheel listener (attached strictly when `zoom` is
//  declared), dblclick reset, keyboard handling, and `Escape` drag
//  cancellation — dispatching strictly through `Action.SetState` /
//  `Action.Chain` via `props.dispatchUpdates`.
// ============================================================================

#nowarn "3261"

open System
open System.Globalization
open Fable.Core
open Fuaran.Core
open Fuaran.UI.Types
open Fuaran.UI.Renderer.ReactBinding

type ResolvedHandle =
    {
        Handle: DrawingHandle
        Label: string
        /// Its value in words, where what it lies on has its own way of writing one.
        Words: (float -> string) option
    }

/// What a drawing's handles are dragged by, on a drawing and on a chart alike.
type HandlesProps =
    {| viewBox: ViewBox
       handles: ResolvedHandle list
       readNum: string -> float option
       held: string -> JVal option
       write: (string * JVal option) list -> unit |}

type DrawingManipulationProps =
    {| spec: DrawingSpec
       manipulation: DrawingManipulation option
       handles: ResolvedHandle list
       ariaLabel: string
       svgElement: RenderedElement
       readNum: string -> float option
       held: string -> JVal option
       dispatchUpdates: (string * float) list -> unit
       writeHeld: (string * JVal option) list -> unit |}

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

[<Emit("(function(ev){if(!ev)return null;var t=ev.currentTarget;var s=(t&&t.ownerSVGElement)||t;if(!s||!s.getBoundingClientRect)return null;var r=s.getBoundingClientRect();return [r.left,r.top,r.width,r.height];})($0)")>]
let private readOwnerSvgRectRaw (ev: obj) : float[] = jsNative

let private toRect (arr: float[]) : DrawingManipulationModel.Rect option =
    if isNull arr || arr.Length < 4 then
        None
    else
        Some
            { Left = arr[0]
              Top = arr[1]
              Width = arr[2]
              Height = arr[3] }

let private readSvgRect (containerEl: obj) : DrawingManipulationModel.Rect option = toRect (readSvgRectRaw containerEl)

let private readOwnerSvgRect (ev: obj) : DrawingManipulationModel.Rect option = toRect (readOwnerSvgRectRaw ev)

[<Emit("(function(el){try{if(el&&el.focus)el.focus({preventScroll:true});}catch(_){}})($0)")>]
let internal focusNoScroll (el: obj) : unit = jsNative

[<Emit("(function(el,pid){try{if(el&&el.setPointerCapture)el.setPointerCapture(pid);}catch(_){}})($0,$1)")>]
let internal setCapture (el: obj) (pointerId: int) : unit = jsNative

[<Emit("(function(el,pid){try{if(el&&el.hasPointerCapture&&el.hasPointerCapture(pid)&&el.releasePointerCapture)el.releasePointerCapture(pid);}catch(_){}})($0,$1)")>]
let internal releaseCapture (el: obj) (pointerId: int) : unit = jsNative

[<Emit("(function(ev){try{var t=ev&&ev.target;return !!(t&&t.closest&&t.closest('.fuaran-drawing-handle'));}catch(_){return false;}})($0)")>]
let private isInsideHandle (ev: obj) : bool = jsNative

[<Emit("(function(el){try{return !!(el&&typeof document!=='undefined'&&document.activeElement&&el.contains(document.activeElement));}catch(_){return false;}})($0)")>]
let internal containsActiveElement (containerEl: obj) : bool = jsNative

[<Emit("$0.preventDefault()")>]
let internal preventDefault (ev: obj) : unit = jsNative

[<Emit("$0.stopPropagation()")>]
let internal stopPropagation (ev: obj) : unit = jsNative

[<Emit("$0.currentTarget")>]
let private evCurrentTarget (ev: obj) : obj = jsNative

[<Emit("($0.pointerId|0)")>]
let internal evPointerId (ev: obj) : int = jsNative

[<Emit("($0.pointerType||'')")>]
let internal evPointerType (ev: obj) : string = jsNative

[<Emit("($0.button|0)")>]
let internal evButton (ev: obj) : int = jsNative

[<Emit("(+$0.clientX)")>]
let internal evClientX (ev: obj) : float = jsNative

[<Emit("(+$0.clientY)")>]
let internal evClientY (ev: obj) : float = jsNative

[<Emit("(!!$0.shiftKey)")>]
let internal evShiftKey (ev: obj) : bool = jsNative

[<Emit("(!!$0.ctrlKey)")>]
let internal evCtrlKey (ev: obj) : bool = jsNative

[<Emit("(!!$0.metaKey)")>]
let internal evMetaKey (ev: obj) : bool = jsNative

[<Emit("(!!$0.altKey)")>]
let internal evAltKey (ev: obj) : bool = jsNative

[<Emit("(+$0.deltaY)")>]
let internal evDeltaY (ev: obj) : float = jsNative

[<Emit("($0.deltaMode|0)")>]
let internal evDeltaMode (ev: obj) : int = jsNative

[<Emit("""(function(el, handler){
  if (!el || !el.addEventListener) return function(){};
  el.addEventListener('wheel', handler, { passive: false });
  return function(){ el.removeEventListener('wheel', handler); };
})($0, $1)""")>]
let internal attachWheel (containerEl: obj) (handler: obj -> unit) : unit -> unit = jsNative

let internal svgNode (tag: string) (props: IReactProperty list) : RenderedElement = ReactInterop.createElement tag props

let private fmtAttr (v: float) : string =
    v.ToString("G17", CultureInfo.InvariantCulture)

let private twoPointMetrics (x1: float, y1: float) (x2: float, y2: float) : float * float * float =
    let mx = (x1 + x2) / 2.0
    let my = (y1 + y2) / 2.0
    let dx = x2 - x1
    let dy = y2 - y1
    mx, my, sqrt (dx * dx + dy * dy)

let private readSurfaceSnapshot (p: DrawingManipulationProps) : Map<string, float> =
    match p.manipulation with
    | Some m -> DrawingManipulationModel.snapshotChannels m p.readNum
    | None -> Map.empty

/// One handle's grip: across the way it moves where it moves one way, and a dot where it
/// moves both.
let private grip (sole: bool option) (cx: float) (cy: float) (dotR: float) : RenderedElement list =
    match sole with
    | None ->
        [ svgNode
              "circle"
              [ prop.key "dot"
                prop.className "fuaran-drawing-handle-dot"
                prop.custom ("cx", cx)
                prop.custom ("cy", cy)
                prop.custom ("r", dotR) ] ]
    | Some onX ->
        let long, short = 20.0, 8.0
        let w, h = if onX then short, long else long, short

        let bar (at: float) =
            let x1, y1, x2, y2 =
                if onX then
                    cx + at, cy - long * 0.2, cx + at, cy + long * 0.2
                else
                    cx - long * 0.2, cy + at, cx + long * 0.2, cy + at

            svgNode
                "line"
                [ prop.key (string at)
                  prop.className "fuaran-drawing-handle-ridge"
                  prop.custom ("x1", x1)
                  prop.custom ("y1", y1)
                  prop.custom ("x2", x2)
                  prop.custom ("y2", y2) ]

        [ svgNode
              "rect"
              [ prop.key "grip"
                prop.className "fuaran-drawing-handle-grip"
                prop.custom ("x", cx - w / 2.0)
                prop.custom ("y", cy - h / 2.0)
                prop.custom ("width", w)
                prop.custom ("height", h)
                prop.custom ("rx", short / 2.0) ]
          bar -1.25
          bar 1.25 ]

/// The handles over a drawing (Phase 3077) or a chart (Phase 3129), each its own slider: a
/// tab stop with a value, dragged by its grip and moved by the keyboard. State is written at
/// every move, and Escape during a drag puts back what was there before it.
let private handlesOverlay (props: HandlesProps) : RenderedElement =
    let latest = React.useRef props
    latest.current <- props

    // The handle a pointer holds, how far from its centre it was taken, and what its keys held.
    let drag =
        React.useRef<
            {| Id: string
               Pointer: int
               Off: float * float
               Before: (string * JVal option) list |} option
         >
            None

    let draggingId, setDraggingId = React.useState<string option> None

    let vb = props.viewBox

    let viewBoxAttr =
        sprintf "%s %s %s %s" (fmtAttr vb.MinX) (fmtAttr vb.MinY) (fmtAttr vb.Width) (fmtAttr vb.Height)

    let span = max vb.Width vb.Height

    let drawingPoint (ev: obj) : (float * float) option =
        readOwnerSvgRect ev
        |> Option.bind (fun rect ->
            DrawingManipulationModel.clientToViewBox latest.current.viewBox rect (evClientX ev) (evClientY ev))

    let handleOf (id: string) : DrawingHandle option =
        latest.current.handles
        |> List.tryPick (fun rh -> if rh.Handle.Id = id then Some rh.Handle else None)

    let apply (updates: (string * float) list) =
        if not (List.isEmpty updates) then
            let p = latest.current

            DrawingHandlesModel.toHeld (p.handles |> List.map _.Handle) updates
            |> List.map (fun (key, v) -> key, Some v)
            |> p.write

    let handleNodes =
        props.handles
        |> List.map (fun rh ->
            let h = rh.Handle
            let now = DrawingHandlesModel.resolveValues vb props.readNum h
            let cx, cy = DrawingHandlesModel.resolveCoords vb props.readNum h
            let aria = DrawingHandlesModel.ariaAttributes vb h now
            let sole = aria.Orientation |> Option.map (fun way -> way = "horizontal")
            let hitR = DrawingHandlesModel.effectiveHitRadius vb h
            let dotR = max (hitR * 0.35) (min hitR (span * 0.014))

            let onPointerDown (ev: obj) =
                // Strict handle-over-surface hit precedence (§4.3): stop
                // propagation and capture the pointer on this handle so
                // surface drag/pan/dblclick never activate.
                stopPropagation ev
                preventDefault ev
                let target = evCurrentTarget ev
                let pid = evPointerId ev

                // A second finger does not take over from the first.
                if drag.current.IsNone && evButton ev = 0 then
                    focusNoScroll target
                    setCapture target pid

                    drag.current <-
                        Some
                            {| Id = h.Id
                               Pointer = pid
                               Off =
                                (match sole, drawingPoint ev with
                                 // A grip keeps its distance from the pointer that took it, so
                                 // that taking it moves nothing.
                                 | Some _, Some(x, y) -> cx - x, cy - y
                                 | _ -> 0.0, 0.0)
                               Before =
                                [ for key in List.choose id [ h.XStateKey; h.YStateKey ] ->
                                      key, latest.current.held key ] |}

                    setDraggingId (Some h.Id)

            let holds (ev: obj) =
                match drag.current with
                | Some d when d.Id = h.Id && d.Pointer = evPointerId ev -> Some d
                | _ -> None

            let onPointerMove (ev: obj) =
                match holds ev with
                | None -> ()
                | Some d ->
                    stopPropagation ev
                    let p = latest.current

                    match drawingPoint ev, handleOf d.Id with
                    | Some(x, y), Some h ->
                        DrawingHandlesModel.moveToViewBoxUpdates p.viewBox h (x + fst d.Off, y + snd d.Off) p.readNum
                        |> apply
                    | _ -> ()

            let finish (ev: obj) =
                if (holds ev).IsSome then
                    stopPropagation ev
                    releaseCapture (evCurrentTarget ev) (evPointerId ev)
                    drag.current <- None
                    setDraggingId None

            let onKeyDown (ev: Browser.Types.KeyboardEvent) =
                match drag.current with
                | Some d when ev.key = "Escape" ->
                    ev.preventDefault ()
                    ev.stopPropagation ()
                    drag.current <- None
                    setDraggingId None
                    latest.current.write d.Before
                | _ ->
                    let mods: DrawingManipulationModel.KeyModifiers =
                        { Shift = ev.shiftKey
                          Ctrl = ev.ctrlKey
                          Meta = ev.metaKey
                          Alt = ev.altKey }

                    let p = latest.current

                    match DrawingHandlesModel.keyIntent p.viewBox h ev.key mods p.readNum with
                    | DrawingHandlesModel.HandleKeyOutcome.Unhandled -> ()
                    | DrawingHandlesModel.HandleKeyOutcome.Updates updates ->
                        ev.preventDefault ()
                        ev.stopPropagation ()
                        apply updates

            svgNode
                "g"
                [ prop.key h.Id
                  prop.className (
                      if draggingId = Some h.Id then
                          "fuaran-drawing-handle fuaran-drawing-handle--dragging"
                      else
                          "fuaran-drawing-handle"
                  )
                  prop.custom ("data-fuaran-handle-id", h.Id)
                  prop.custom ("role", "slider")
                  prop.custom ("aria-roledescription", aria.RoleDescription)
                  prop.tabIndex 0
                  prop.custom ("aria-label", rh.Label)
                  prop.custom ("aria-valuemin", aria.ValueMin)
                  prop.custom ("aria-valuemax", aria.ValueMax)
                  prop.custom ("aria-valuenow", aria.ValueNow)
                  prop.custom (
                      "aria-valuetext",
                      match rh.Words with
                      | Some words -> words aria.ValueNow
                      | None -> aria.ValueText
                  )
                  match aria.Orientation with
                  | Some way -> prop.custom ("aria-orientation", way)
                  | None -> ()
                  if aria.KeyShortcuts <> "" then
                      prop.custom ("aria-keyshortcuts", aria.KeyShortcuts)
                  prop.onKeyDown onKeyDown
                  prop.custom ("onPointerDown", onPointerDown)
                  prop.custom ("onPointerMove", onPointerMove)
                  prop.custom ("onPointerUp", finish)
                  prop.custom ("onPointerCancel", finish)
                  prop.custom ("onClick", fun (ev: obj) -> stopPropagation ev)
                  prop.custom ("onDoubleClick", fun (ev: obj) -> stopPropagation ev)
                  prop.children
                      [ svgNode "title" [ prop.key "title"; prop.text rh.Label ]
                        svgNode
                            "circle"
                            [ prop.key "hit"
                              prop.className "fuaran-drawing-handle-hit"
                              prop.custom ("cx", cx)
                              prop.custom ("cy", cy)
                              prop.custom ("r", hitR) ]
                        // Never less than 24 CSS pixels to touch, however small the drawing is
                        // shown: a stroke that does not scale with it.
                        svgNode
                            "path"
                            [ prop.key "touch"
                              prop.className "fuaran-drawing-handle-touch"
                              prop.custom ("d", sprintf "M%s %sh0" (fmtAttr cx) (fmtAttr cy)) ]
                        yield! grip sole cx cy dotR ] ])

    svgNode
        "svg"
        [ prop.key "handles"
          prop.className "fuaran-drawing-handles-overlay"
          prop.custom ("viewBox", viewBoxAttr)
          prop.custom ("preserveAspectRatio", "xMidYMid meet")
          prop.children [ svgNode "g" [ prop.className "fuaran-drawing-handles"; prop.children handleNodes ] ] ]

/// The one control every drawing's and every chart's handles are dragged by.
let handles (props: HandlesProps) : RenderedElement =
    ReactInterop.createComponent (box handlesOverlay) (box props)

let private renderDrawingInteractive (props: DrawingManipulationProps) : RenderedElement =
    let containerRef = React.useElementRef ()
    let dragging, setDragging = React.useState false
    let gestureRef = React.useRef<GestureState> GestureState.Idle
    let touchPointsRef = React.useRef<Map<int, float * float>> Map.empty
    let suppressNextContextRef = React.useRef<bool> false
    let latestPropsRef = React.useRef<DrawingManipulationProps> props
    latestPropsRef.current <- props

    let hasZoom =
        match props.manipulation with
        | Some m -> m.Zoom.IsSome
        | None -> false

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

                        match p.manipulation |> Option.bind (fun m -> m.Zoom) with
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
                                let cur = readSurfaceSnapshot p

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

    let children =
        [ props.svgElement
          if not (List.isEmpty props.handles) then
              handles
                  {| viewBox = props.spec.ViewBox
                     handles = props.handles
                     readNum = props.readNum
                     held = props.held
                     write = props.writeHeld |} ]

    match props.manipulation with
    | None ->
        // Handles-only interactive drawing: NO surface tabIndex or surface role/listeners (§4.7).
        Html.div
            [ prop.ref containerRef
              prop.className "fuaran-drawing-interactive"
              prop.children children ]
    | Some manip ->
        let className =
            if dragging then
                "fuaran-drawing-interactive fuaran-drawing-surface fuaran-drawing-surface--dragging"
            else
                "fuaran-drawing-interactive fuaran-drawing-surface"

        let shortcuts = DrawingManipulationModel.ariaKeyShortcuts manip

        let onPointerDown (ev: obj) =
            if not (isInsideHandle ev) then
                match containerRef.current with
                | None -> ()
                | Some el ->
                    let elObj = box el
                    let p = latestPropsRef.current

                    match p.manipulation with
                    | None -> ()
                    | Some m ->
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
                                            GestureState.SinglePointer(p1, mode, x1, y1, readSurfaceSnapshot p, false)

                                        setDragging true
                                    | None -> gestureRef.current <- GestureState.Idle
                                | [ (p1, pt1); (p2, pt2) ] ->
                                    let mx, my, dist = twoPointMetrics pt1 pt2

                                    gestureRef.current <-
                                        GestureState.TwoFinger(p1, p2, mx, my, dist, readSurfaceSnapshot p)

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
                                    GestureState.SinglePointer(pid, mode, cx, cy, readSurfaceSnapshot p, suppressCtx)

                                setDragging true
                            | None -> ()

        let onPointerMove (ev: obj) =
            match containerRef.current with
            | None -> ()
            | Some el ->
                let elObj = box el
                let p = latestPropsRef.current

                match p.manipulation with
                | None -> ()
                | Some m ->
                    let pid = evPointerId ev
                    let cx = evClientX ev
                    let cy = evClientY ev

                    if evPointerType ev = "touch" && Map.containsKey pid touchPointsRef.current then
                        touchPointsRef.current <- Map.add pid (cx, cy) touchPointsRef.current

                    match gestureRef.current, readSvgRect elObj with
                    | GestureState.SinglePointer(activeId, mode, sx, sy, startVals, _), Some rect when activeId = pid ->
                        let updates =
                            DrawingManipulationModel.dragUpdates
                                m
                                mode
                                p.spec.ViewBox
                                rect
                                (sx, sy)
                                (cx, cy)
                                startVals
                                (readSurfaceSnapshot p)

                        if not (List.isEmpty updates) then
                            p.dispatchUpdates updates
                    | GestureState.TwoFinger(p1, p2, smx, smy, sdist, startVals), Some rect when pid = p1 || pid = p2 ->
                        match Map.tryFind p1 touchPointsRef.current, Map.tryFind p2 touchPointsRef.current with
                        | Some pt1, Some pt2 ->
                            let cmx, cmy, cdist = twoPointMetrics pt1 pt2

                            let updates =
                                DrawingManipulationModel.twoFingerUpdates
                                    m
                                    p.spec.ViewBox
                                    rect
                                    (smx, smy, sdist)
                                    (cmx, cmy, cdist)
                                    startVals
                                    (readSurfaceSnapshot p)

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

                match Map.toList remaining, p.manipulation with
                | [ (survId, (sx, sy)) ], Some m ->
                    // Re-anchor surviving finger cleanly at its current position and
                    // current channel values — zero jump on finger-up (§4.4).
                    match DrawingManipulationModel.pointerDragMode m 0 false with
                    | Some mode ->
                        gestureRef.current <-
                            GestureState.SinglePointer(survId, mode, sx, sy, readSurfaceSnapshot p, false)

                        setDragging true
                    | None ->
                        gestureRef.current <- GestureState.Idle
                        setDragging false
                | [], _ ->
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

            match p.manipulation with
            | Some m when DrawingManipulationModel.hasSecondaryPan m ->
                let activeRight =
                    match gestureRef.current with
                    | GestureState.SinglePointer(_, _, _, _, _, true) -> true
                    | _ -> false

                if activeRight || suppressNextContextRef.current then
                    preventDefault ev
                    suppressNextContextRef.current <- false
            | _ -> ()

        let onDoubleClick (ev: obj) =
            if not (isInsideHandle ev) then
                let p = latestPropsRef.current

                match p.manipulation with
                | Some m when m.Reset ->
                    let updates = DrawingManipulationModel.resetUpdates m (readSurfaceSnapshot p)

                    if not (List.isEmpty updates) then
                        p.dispatchUpdates updates
                | _ -> ()

        let onKeyDown (ev: Browser.Types.KeyboardEvent) =
            if not (isInsideHandle (box ev)) then
                let p = latestPropsRef.current

                match p.manipulation with
                | None -> ()
                | Some m ->
                    let mods: DrawingManipulationModel.KeyModifiers =
                        { Shift = ev.shiftKey
                          Ctrl = ev.ctrlKey
                          Meta = ev.metaKey
                          Alt = ev.altKey }

                    match DrawingManipulationModel.keyIntent m p.spec.ViewBox ev.key mods (readSurfaceSnapshot p) with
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
                                DrawingManipulationModel.cancelRestoreUpdates m startVals (readSurfaceSnapshot p)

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
                                DrawingManipulationModel.cancelRestoreUpdates m startVals (readSurfaceSnapshot p)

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
              prop.children children ]

/// Mount the interactive drawing surface and/or draggable handles overlay component.
let surface (props: DrawingManipulationProps) : RenderedElement =
    ReactInterop.createComponent (box renderDrawingInteractive) (box props)
