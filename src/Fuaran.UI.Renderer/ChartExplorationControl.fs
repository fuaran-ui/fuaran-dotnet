module internal Fuaran.UI.Renderer.ChartExplorationControl

// ============================================================================
//  Reading and exploring a drawn chart in the browser (Phase 3128, D92): the rule
//  and its card, the legend's buttons, zooming and selecting along the x axis, and
//  the navigator.
//
//  What a gesture MEANS is `ChartExploration`'s, over the readout the lowering
//  publishes; this file holds the DOM's half: pointers, keys, focus, and where
//  things stand on the page. It lies over the picture, so an `<svg>` and a canvas
//  are explored alike, and the picture's own tooltips do not open under it.
//
//  Moving the rule re-renders nothing: the rule, its dots and its card are written
//  straight to elements React created and leaves empty.
// ============================================================================

#nowarn "3261"

open Fable.Core
open Browser.Types
open Fuaran.Core
open Fuaran.UI.ChartExploration
open Fuaran.UI.Renderer.ReactBinding
open Fuaran.UI.Renderer.DrawingManipulationControl

type Props =
    {| name: string
       size: float * float
       readout: ChartView -> ChartReadout option
       picture: ChartView -> RenderedElement
       hostRef: IRefValue<HTMLElement option>
       window: ChartWindow option
       held: (int * float) list
       handles: ChartView -> ResolvedHandle list
       state: string -> JVal option
       selection: ChartWindow option
       selectedValues: (float * float) option
       viewportKey: string option
       brushKey: string option
       navigator: bool
       scope: string
       write: string -> JVal option -> unit
       pick: string -> unit |}

// ── DOM seams ───────────────────────────────────────────────────────────────

[<Emit("(function(el){var r=el.getBoundingClientRect();return [r.left,r.top,r.width,r.height];})($0)")>]
let private rectOf (el: obj) : float[] = jsNative

[<Emit("$0.style[$1]=$2")>]
let private setStyle (el: obj) (name: string) (value: string) : unit = jsNative

[<Emit("[window.innerWidth,window.innerHeight]")>]
let private viewportSize () : float[] = jsNative

/// The card is a popover where the browser has them: it then stands above every other
/// layer and inside no scroller, so `position: fixed` means the viewport.
[<Emit("(function(el,open){try{if(el.showPopover){if(open!==el.matches(':popover-open')){open?el.showPopover():el.hidePopover();}}}catch(_){}el.style.display=open?'':'none';})($0,$1)")>]
let private showCard (el: obj) (opened: bool) : unit = jsNative

/// Click what the picture has under a point, as if this layer were not over it.
[<Emit("""(function(host,x,y){
  var over=document.elementsFromPoint?document.elementsFromPoint(x,y):[];
  for(var i=0;i<over.length;i++){
    if(host.contains(over[i])&&!over[i].closest('.fuaran-chart-explore-layer')){
      over[i].dispatchEvent(new MouseEvent('click',{bubbles:true,cancelable:true,clientX:x,clientY:y,view:window}));
      return;
    }
  }
})($0,$1,$2)""")>]
let private clickThrough (host: obj) (x: float) (y: float) : unit = jsNative

[<Emit("$0.currentTarget")>]
let private evTarget (ev: obj) : obj = jsNative

[<Emit("setTimeout($0,$1)")>]
let private later (run: unit -> unit) (ms: int) : int = jsNative

[<Emit("clearTimeout($0)")>]
let private forget (timer: int) : unit = jsNative

[<Emit("""(function(el, onResize){
  if (el == null || typeof ResizeObserver === 'undefined') return function(){};
  var observer = new ResizeObserver(function(){ onResize(); });
  observer.observe(el);
  return function(){ observer.disconnect(); };
})($0, $1)""")>]
let private observeResize (el: obj) (onResize: unit -> unit) : unit -> unit = jsNative

// ── Charts that share a crosshair ───────────────────────────────────────────

/// The charts on the page that name one viewport key, and what each is told when
/// another is read. It is the page's own: a crosshair is never state.
module private Linked =
    type Listener =
        { Id: obj
          Show: ChartStop option -> unit }

    let mutable private groups: Map<string, Listener list> = Map.empty

    let private of' (key: string) =
        Map.tryFind key groups |> Option.defaultValue []

    let join (key: string) (listener: Listener) : unit -> unit =
        groups <- Map.add key (listener :: of' key) groups

        fun () ->
            match of' key |> List.filter (fun l -> not (obj.ReferenceEquals(l.Id, listener.Id))) with
            | [] -> groups <- Map.remove key groups
            | left -> groups <- Map.add key left groups

    let tell (key: string) (from: obj) (stop: ChartStop option) : unit =
        for listener in of' key do
            if not (obj.ReferenceEquals(listener.Id, from)) then
                listener.Show stop

// ── What the component keeps ────────────────────────────────────────────────

/// What a reader has done that state has not caught up with. It holds only while
/// state is what it was when it was done, so another writer always wins.
type private Draft<'Base, 'T> = { Over: 'Base; Is: 'T }

/// A span of the chart's stops, and the values it holds on a planar chart.
type private Selected =
    { Span: int * int
      Values: (float * float) option }

/// What is being read: a stop of the WHOLE chart, so it stays put when the window
/// moves; an entry there; and where the pointer is, when one is reading.
type private Reading =
    {
        Stop: int
        Entry: int
        Near: float option
        /// Another chart is being read: the rule shows, the card does not.
        Linked: bool
    }

[<RequireQualifiedAccess>]
type private Drag =
    | Select
    | Zoom
    | Pan

type private Press =
    {
        Pointer: int
        X: float
        Y: float
        Drag: Drag option
        Moved: bool
        /// What was drawn when it began: a drag is measured against that.
        Began: ChartReadout
        Span: int * int
    }

[<RequireQualifiedAccess>]
type private Gesture =
    | None
    | Pressed of Press
    /// A finger down, which may yet scroll the page, tap or be held.
    | Touching of press: Press * timer: int
    | Pinching of span: (int * int) * about: int * distance: float

let private pointerProps (down: obj -> unit) (move: obj -> unit) (up: obj -> unit) (cancel: obj -> unit) =
    [ prop.custom ("onPointerDown", down)
      prop.custom ("onPointerMove", move)
      prop.custom ("onPointerUp", up)
      prop.custom ("onPointerCancel", cancel) ]

/// A drag shorter than this, in CSS pixels, is a click.
[<Literal>]
let private DragThreshold = 4.0

[<Literal>]
let private HoldMs = 400

/// How long after the last wheel step or key the window is written.
[<Literal>]
let private SettleMs = 200

[<Literal>]
let private NavigatorHeight = 40.0

/// The most points a navigator's line is drawn through.
[<Literal>]
let private NavigatorPoints = 400

let private percent (v: float) : string =
    DrawingSvg.formatNum (floor (v * 1000.0 + 0.5) / 1000.0) + "%"

let private withText (tag: string) (className: string) (text: string) : HTMLElement =
    let el = Browser.Dom.document.createElement tag
    el.className <- className
    el.textContent <- text
    el

// ── What every explored chart has ───────────────────────────────────────────

/// Where the picture stands in the component, in CSS pixels: measured after every render,
/// and whenever the component's own size changes.
let private useFrame (hostRef: IRefValue<HTMLElement option>) : (float * float * float * float) option =
    let frame, setFrame = React.useState (None: (float * float * float * float) option)

    let measure () =
        match hostRef.current with
        | None -> ()
        | Some host ->
            let picture = host.querySelector ".fuaran-drawing"

            if not (isNull (box picture)) then
                let outer, inner = rectOf host, rectOf picture
                let next = Some(inner.[0] - outer.[0], inner.[1] - outer.[1], inner.[2], inner.[3])

                if inner.[2] > 0.0 && next <> frame then
                    setFrame next

    // The observer is attached once; what it does is this render's.
    let latest = React.useRef measure
    latest.current <- measure
    React.useLayoutEffect measure

    React.useEffect (
        (fun () ->
            match hostRef.current with
            | Some host -> observeResize host (fun () -> latest.current ())
            | None -> id),
        [||]
    )

    frame

/// The style of a layer that stands exactly on the picture.
let private overPicture (frame: (float * float * float * float) option) : IReactProperty =
    prop.style
        [ match frame with
          | Some(left, top, w, h) ->
              style.custom ("left", left)
              style.custom ("top", top)
              style.custom ("width", w)
              style.custom ("height", h)
          | None -> style.custom ("display", "none") ]

/// A box of the drawing's, as shares of its size.
let private boxWithin (width: float, height: float) (x0: float) (y0: float) (x1: float) (y1: float) : IReactProperty =
    prop.style
        [ style.custom ("left", percent (100.0 * x0 / width))
          style.custom ("top", percent (100.0 * y0 / height))
          style.custom ("width", percent (100.0 * (x1 - x0) / width))
          style.custom ("height", percent (100.0 * (y1 - y0) / height)) ]

/// A point of the page in the drawing's units.
let private pointWithin (layer: HTMLElement option) (width: float, height: float) (x: float) (y: float) =
    match layer with
    | Some layer ->
        let r = rectOf layer
        (x - r.[0]) / max 1.0 r.[2] * width, (y - r.[1]) / max 1.0 r.[3] * height
    | None -> 0.0, 0.0

/// A row of the card: a name, its value, and the colour that stands for it where one does.
let private cardRow (name: string) (value: string) (colour: string option) (released: bool) : HTMLElement =
    let row = withText "div" "fuaran-chart-card-row" ""

    if not released then
        row.setAttribute ("data-fuaran-empty", "")

    colour
    |> Option.iter (fun colour ->
        let swatch = withText "span" "fuaran-chart-card-swatch" ""
        setStyle swatch "background" colour
        row.appendChild swatch |> ignore)

    row.appendChild (withText "span" "fuaran-chart-card-name" name) |> ignore
    row.appendChild (withText "span" "fuaran-chart-card-value" value) |> ignore
    row

/// Open the card beside a place on the page, clear of a stretch of it from top to bottom.
let private openCard (card: HTMLElement) (x: float) (y: float) (clearOf: float * float) : unit =
    showCard card true
    let box = rectOf card
    let screen = viewportSize ()
    let left, top = placeCard (screen.[0], screen.[1]) (box.[2], box.[3]) x y clearOf
    setStyle card "left" (DrawingSvg.formatNum left + "px")
    setStyle card "top" (DrawingSvg.formatNum top + "px")

/// The card and what is said aloud, which React creates and leaves empty.
let private cardAndLive (cardRef: IRefValue<HTMLElement option>) (liveRef: IRefValue<HTMLElement option>) =
    [ Html.div
          [ prop.key "card"
            prop.ref cardRef
            prop.className "fuaran-chart-card"
            prop.custom ("popover", "manual")
            prop.custom ("aria-hidden", "true") ]
      Html.div
          [ prop.key "live"
            prop.ref liveRef
            prop.className "fuaran-chart-live"
            prop.custom ("aria-live", "polite") ] ]

/// What the plot says it is and how it is read.
let private plotNamed (name: string) (shortcuts: string) : IReactProperty list =
    [ prop.role "application"
      prop.custom ("aria-roledescription", "chart")
      prop.custom ("aria-label", name + ". Use the arrow keys to read its values.")
      prop.custom ("aria-keyshortcuts", shortcuts)
      prop.tabIndex 0 ]

/// The whole axis, small, with the window on it.
module internal Navigator =
    type Props =
        {| whole: ChartReadout
           muted: int list
           span: int * int
           width: float
           moveTo: int * int -> bool -> unit |}

    let private tenths (v: float) : float = floor (v * 10.0 + 0.5) / 10.0

    /// The places the strip joins, in the order it joins them, each a stop and the row
    /// that stands for it: the chart's own order, its rows', so a line that doubles back
    /// does so here too. A scatter joins nothing, so its points are taken along the axis.
    let internal joined (whole: ChartReadout) : (int * int option) array =
        let places =
            if whole.Planar then
                whole.Stops |> Array.mapi (fun k _ -> k, None)
            else
                whole.Stops
                |> Array.mapi (fun k stop -> stop.Rows |> Array.map (fun row -> k, Some row))
                |> Array.concat
                |> Array.sortBy (fun (_, row) -> Option.defaultValue 0 row)

        let every = max 1 (places.Length / NavigatorPoints)
        [| for n in 0..every .. places.Length - 1 -> places.[n] |]

    /// Each shown series as one path over the whole axis, broken where it has no value.
    let internal paths (whole: ChartReadout) (muted: int list) : (int * string) list =
        let written = Array.create whole.Series.Length ""
        let broken = Array.create whole.Series.Length true
        let tall = max 1.0 (whole.Y1 - whole.Y0)

        for k, row in joined whole do
            let entries =
                match row with
                | Some row -> whole.Entries k |> Array.filter (fun entry -> entry.Row = row)
                // A stop of a scatter may hold several rows; the first stands for them.
                | None -> Array.truncate whole.Series.Length (whole.Entries k)

            for entry in entries do
                match entry.Y with
                | Some y ->
                    written.[entry.Series] <-
                        written.[entry.Series]
                        + (if broken.[entry.Series] then "M" else "L")
                        + DrawingSvg.formatNum whole.Stops.[k].At
                        + " "
                        + DrawingSvg.formatNum (tenths ((y - whole.Y0) / tall * NavigatorHeight))

                    broken.[entry.Series] <- false
                | None -> broken.[entry.Series] <- true

        [ for j in 0 .. whole.Series.Length - 1 do
              if not (List.contains j muted) && written.[j] <> "" then
                  yield j, written.[j] ]

    let view (props: Props) : RenderedElement =
        let trackRef = React.useElementRef ()
        let drag = React.useRef (None: (int * int * (int * int)) option)
        let lines = React.useRef (None: (ChartReadout * int list * RenderedElement) option)
        let whole = props.whole
        let total = whole.Stops.Length

        let picture =
            match lines.current with
            | Some(held, muted, drawn) when obj.ReferenceEquals(held, whole) && muted = props.muted -> drawn
            | _ ->
                let drawn =
                    svgNode
                        "svg"
                        [ prop.className "fuaran-chart-navigator-lines"
                          prop.custom (
                              "viewBox",
                              sprintf
                                  "%s 0 %s %s"
                                  (DrawingSvg.formatNum whole.X0)
                                  (DrawingSvg.formatNum (whole.X1 - whole.X0))
                                  (DrawingSvg.formatNum NavigatorHeight)
                          )
                          prop.custom ("preserveAspectRatio", "none")
                          prop.custom ("aria-hidden", "true")
                          prop.children
                              [ for j, path in paths whole props.muted ->
                                    svgNode
                                        "path"
                                        [ prop.key (string j)
                                          prop.custom ("d", path)
                                          prop.custom ("fill", "none")
                                          prop.custom ("stroke", whole.Series.[j].Colour)
                                          prop.custom ("vectorEffect", "non-scaling-stroke") ] ] ]

                lines.current <- Some(whole, props.muted, drawn)
                drawn

        let stopAt (ev: obj) : int option =
            trackRef.current
            |> Option.bind (fun el ->
                let r = rectOf el
                nearestStop whole (whole.X0 + (evClientX ev - r.[0]) / max 1.0 r.[2] * (whole.X1 - whole.X0)))

        let along (x: float) =
            100.0 * (x - whole.X0) / max 1.0 (whole.X1 - whole.X0)

        let half = whole.Band / 2.0
        let first, last = props.span
        let left = along (whole.Stops.[first].At - half)
        let right = along (whole.Stops.[last].At + half)

        let slider (part: ChartNavigatorPart) (label: string) (className: string) (now: int) (words: string) place =
            let down (ev: obj) =
                stopPropagation ev
                preventDefault ev
                focusNoScroll (evTarget ev)
                setCapture (evTarget ev) (evPointerId ev)
                drag.current <- stopAt ev |> Option.map (fun at -> evPointerId ev, at, props.span)

            let move (ev: obj) =
                match drag.current, stopAt ev with
                | Some(pointer, from, span), Some at when pointer = evPointerId ev ->
                    let next = navigated total span part (at - from)

                    if next <> props.span then
                        props.moveTo next false
                | _ -> ()

            let up (ev: obj) =
                releaseCapture (evTarget ev) (evPointerId ev)
                drag.current <- None

            Html.div
                [ prop.key label
                  prop.className className
                  prop.role "slider"
                  prop.tabIndex 0
                  prop.custom ("aria-label", label)
                  prop.custom ("aria-valuemin", 0)
                  prop.custom ("aria-valuemax", total - 1)
                  prop.custom ("aria-valuenow", now)
                  prop.custom ("aria-valuetext", words)
                  prop.style place
                  prop.onKeyDown (fun ev ->
                      match navigatorKey total ev.key with
                      | Some by when not (ev.altKey || ev.ctrlKey || ev.metaKey) ->
                          ev.preventDefault ()
                          let next = navigated total props.span part by

                          if next <> props.span then
                              props.moveTo next false
                      | _ -> ())
                  yield! pointerProps down move up up ]

        Html.div
            [ prop.className "fuaran-chart-navigator"
              prop.role "group"
              prop.custom ("aria-label", "Zoomed range")
              prop.children
                  [ Html.div
                        [ prop.key "track"
                          prop.ref trackRef
                          prop.className "fuaran-chart-navigator-track"
                          prop.style
                              [ style.custom ("marginLeft", percent (100.0 * whole.X0 / props.width))
                                style.custom ("marginRight", percent (100.0 * (props.width - whole.X1) / props.width)) ]
                          prop.children
                              [ React.KeyedFragment("lines", [ picture ])
                                slider
                                    ChartNavigatorPart.Window
                                    "Zoomed range"
                                    "fuaran-chart-navigator-window"
                                    first
                                    (spanWords whole props.span)
                                    [ style.custom ("left", percent left)
                                      style.custom ("width", percent (right - left)) ]
                                slider
                                    ChartNavigatorPart.Start
                                    "Start of the zoomed range"
                                    "fuaran-chart-navigator-end"
                                    first
                                    whole.Stops.[first].Words
                                    [ style.custom ("left", percent left) ]
                                slider
                                    ChartNavigatorPart.End
                                    "End of the zoomed range"
                                    "fuaran-chart-navigator-end"
                                    last
                                    whole.Stops.[last].Words
                                    [ style.custom ("left", percent right) ] ] ] ] ]

let private explore (props: Props) : RenderedElement =
    let whole = (props.readout ChartView.whole).Value
    let total = whole.Stops.Length
    let zooms = props.viewportKey.IsSome && total > 1
    let selects = props.brushKey.IsSome && total > 0

    let mutedFields, setMuted = React.useState ([]: string list)

    let windowDraft, setWindowDraft =
        React.useState (None: Draft<ChartWindow option, ChartWindow option> option)

    let selectionDraft, setSelectionDraft =
        React.useState (None: Draft<ChartWindow option * (float * float) option, Selected option> option)

    let frame = useFrame props.hostRef
    let layerRef = React.useElementRef ()
    let plotRef = React.useElementRef ()
    let ruleRef = React.useElementRef ()
    let dotsRef = React.useElementRef ()
    let spanRef = React.useElementRef ()
    let cardRef = React.useElementRef ()
    let liveRef = React.useElementRef ()

    let muted =
        let held =
            [ for j in 0 .. whole.Series.Length - 1 do
                  if List.contains whole.Series.[j].Field mutedFields then
                      yield j ]

        // The rows may have changed under a mute: a chart always shows something.
        if held.Length >= whole.Series.Length then [] else held

    let window =
        match windowDraft with
        | Some draft when draft.Over = props.window -> draft.Is
        | _ -> props.window

    let view: ChartView =
        { Muted = muted
          Window = if zooms then window else None
          Held = props.held }

    let readout = props.readout view |> Option.defaultValue whole
    let zoomed = readout.Window.IsSome

    /// The stops drawn, among the whole chart's.
    let first =
        if zoomed && readout.Stops.Length > 0 then
            let place = readout.Stops.[0].Place

            whole.Stops
            |> Array.tryFindIndex (fun stop -> stop.Place = place)
            |> Option.defaultValue 0
        else
            0

    let span = first, first + max 0 (readout.Stops.Length - 1)

    let stateSelection =
        props.selection
        |> Option.bind (stopsOf whole)
        |> Option.map (fun span ->
            { Span = span
              Values = if whole.Planar then props.selectedValues else None })

    let selection =
        match selectionDraft with
        | Some draft when draft.Over = (props.selection, props.selectedValues) -> draft.Is
        | _ -> stateSelection

    // Once state moves, whatever was drafted over the old one is spent.
    React.useEffect ((fun () -> setWindowDraft None), [| box (string (box props.window)) |])

    React.useEffect (
        (fun () -> setSelectionDraft None),
        [| box (string (box props.selection))
           box (string (box props.selectedValues)) |]
    )

    let identity = React.useRef (obj ())
    let reading = React.useRef (None: Reading option)
    let gesture = React.useRef Gesture.None
    let fingers = React.useRef (Map.empty: Map<int, float * float>)
    let anchor = React.useRef 0
    let wheeled = React.useRef 0.0
    let settling = React.useRef (None: (int * (unit -> unit)) option)
    let width, height = props.size

    let linkKey =
        props.viewportKey |> Option.map (fun key -> props.scope + "\u0000" + key)

    // ── Writing the rule, its dots and its card ─────────────────────────────

    let say (words: string) =
        liveRef.current |> Option.iter (fun el -> el.textContent <- words)

    let paintCard (el: HTMLElement) (stop: int) (at: Reading) (entries: ChartReadoutEntry array) =
        el.textContent <- ""

        el.appendChild (withText "div" "fuaran-chart-card-title" readout.Stops.[stop].Words)
        |> ignore

        let from, till = cardEntries entries.Length at.Entry

        for k in from..till do
            let entry = entries.[k]
            let series = readout.Series.[entry.Series]

            let row =
                cardRow series.Name entry.Words (Some series.Colour) (entry.State = ChartReadoutState.Released)

            if k = at.Entry then
                row.setAttribute ("data-fuaran-active", "")

            el.appendChild row |> ignore

        let left = entries.Length - (till - from + 1)

        if left > 0 then
            el.appendChild (withText "div" "fuaran-chart-card-more" (sprintf "and %d more" left))
            |> ignore

    /// Draw what is being read, or put it away.
    let paint () =
        match ruleRef.current, dotsRef.current, cardRef.current, layerRef.current with
        | Some rule, Some dots, Some card, Some layer ->
            let shown =
                reading.current
                |> Option.filter (fun at -> at.Stop >= fst span && at.Stop <= snd span && readout.Stops.Length > 0)

            setStyle rule "display" (if shown.IsSome then "" else "none")
            dots.textContent <- ""

            match shown with
            | None -> showCard card false
            | Some at ->
                let stop = at.Stop - first
                let entries = readout.Entries stop
                let x = readout.Stops.[stop].At
                setStyle rule "left" (percent (100.0 * x / width))

                entries
                |> Array.iteri (fun k entry ->
                    match entry.Y with
                    | Some y when k = at.Entry || entries.Length <= 64 ->
                        let dot = withText "span" "fuaran-chart-dot" ""

                        if k = at.Entry && not at.Linked then
                            dot.setAttribute ("data-fuaran-active", "")

                        setStyle dot "left" (percent (100.0 * x / width))
                        setStyle dot "top" (percent (100.0 * y / height))
                        setStyle dot "background" readout.Series.[entry.Series].Colour
                        dots.appendChild dot |> ignore
                    | _ -> ())

                if at.Linked || entries.Length = 0 then
                    showCard card false
                else
                    paintCard card stop at entries
                    let page = rectOf layer
                    let down y = page.[1] + page.[3] * y / height

                    let near =
                        match at.Near, entries.[at.Entry].Y with
                        | Some y, _ -> y
                        | None, Some y -> down y
                        | None, None -> down ((readout.Y0 + readout.Y1) / 2.0)

                    openCard card (page.[0] + page.[2] * x / width) near (down readout.Y0, down readout.Y1)
        | _ -> ()

    /// Read an entry, or nothing, and tell the charts that share the window.
    let read (next: Reading option) =
        let moved =
            (next |> Option.map (fun at -> at.Stop))
            <> (reading.current |> Option.map (fun at -> at.Stop))

        reading.current <- next
        paint ()

        if moved then
            linkKey
            |> Option.iter (fun key ->
                Linked.tell key identity.current (next |> Option.map (fun at -> whole.Stops.[at.Stop].From)))

    // ── Windows and selections ──────────────────────────────────────────────

    let settle (write: unit -> unit) =
        settling.current |> Option.iter (fst >> forget)

        settling.current <-
            Some(
                later
                    (fun () ->
                        settling.current <- None
                        write ())
                    SettleMs,
                write
            )

    /// Draw the axis over a span of the whole chart's stops, the whole of it being no
    /// window; write it now, or once the reader pauses.
    let zoomTo (next: int * int) (now: bool) =
        let next = widened total next
        let named = if next = (0, total - 1) then None else Some next

        setWindowDraft (
            Some
                { Over = props.window
                  Is = named |> Option.map (windowOf whole) }
        )

        let write () =
            props.viewportKey
            |> Option.iter (fun key -> props.write key (windowHeld whole named None))

            say (
                match named with
                | Some span -> "Showing " + spanWords whole span
                | None -> "Showing the whole axis"
            )

        if now then write () else settle write

    let select (next: Selected option) (now: bool) =
        setSelectionDraft (
            Some
                { Over = (props.selection, props.selectedValues)
                  Is = next }
        )

        let write () =
            props.brushKey
            |> Option.iter (fun key ->
                props.write key (windowHeld whole (next |> Option.map _.Span) (next |> Option.bind _.Values)))

            say (
                match next with
                | Some at -> "Selected " + selectionWords whole at.Span at.Values
                | None -> "Selection cleared"
            )

        if now then write () else settle write

    let mute (next: int list) =
        setMuted [ for j in next -> whole.Series.[j].Field ]

        say (
            match props.readout { view with Muted = next } |> Option.map shownWords with
            | Some words when words <> "" -> words
            | _ -> "All series shown"
        )

    // ── Pointers ────────────────────────────────────────────────────────────

    let drawingPoint = pointWithin layerRef.current props.size

    let readAt (x: float) (y: float) =
        let dx, dy = drawingPoint x y

        match nearestStop readout dx with
        | Some stop ->
            let entry = nearestEntry (readout.Entries stop) dy

            read (
                Some
                    { Stop = first + stop
                      Entry = entry
                      Near = Some y
                      Linked = false }
            )
        | None -> ()

    let hideSpan () =
        spanRef.current |> Option.iter (fun el -> setStyle el "display" "none")

    /// The stretch being drawn, before it is anything.
    let showSpan (press: Press) (x: float) (y: float) =
        match spanRef.current with
        | None -> ()
        | Some el ->
            let clampX v = max readout.X0 (min readout.X1 v)
            let clampY v = max readout.Y0 (min readout.Y1 v)
            let ax, ay = drawingPoint press.X press.Y
            let bx, by = drawingPoint x y
            let left, right = clampX (min ax bx), clampX (max ax bx)

            let top, bottom =
                if press.Drag = Some Drag.Select && readout.Planar then
                    clampY (min ay by), clampY (max ay by)
                else
                    readout.Y0, readout.Y1

            setStyle el "display" ""
            setStyle el "left" (percent (100.0 * left / width))
            setStyle el "width" (percent (100.0 * (right - left) / width))
            setStyle el "top" (percent (100.0 * top / height))
            setStyle el "height" (percent (100.0 * (bottom - top) / height))

    let release (pointer: int) =
        plotRef.current |> Option.iter (fun el -> releaseCapture el pointer)

    let endGesture () =
        (match gesture.current with
         | Gesture.Touching(_, timer) -> forget timer
         | _ -> ())

        gesture.current <- Gesture.None
        hideSpan ()

    /// A drag's stretch, in the whole chart's stops.
    let spanOf (press: Press) (x: float) =
        let ax, _ = drawingPoint press.X press.Y
        let bx, _ = drawingPoint x press.Y
        stopsBetween readout ax bx |> Option.map (fun (a, b) -> first + a, first + b)

    let finish (press: Press) (x: float) (y: float) =
        match press.Drag with
        | Some Drag.Zoom -> spanOf press x |> Option.iter (fun span -> zoomTo span true)
        | Some Drag.Select ->
            let _, ay = drawingPoint press.X press.Y
            let _, by = drawingPoint x y

            let next =
                spanOf press x
                |> Option.bind (fun (a, b) ->
                    if readout.Planar then
                        valuesBetween readout (a - first, b - first) (ay, by)
                        |> Option.map (fun ((a, b), values) ->
                            { Span = first + a, first + b
                              Values = Some values })
                    else
                        Some { Span = a, b; Values = None })

            next |> Option.iter (fun at -> anchor.current <- fst at.Span)
            select next true
        | Some Drag.Pan ->
            settling.current
            |> Option.iter (fun (timer, write) ->
                forget timer
                settling.current <- None
                write ())
        | None -> ()

    let dragOf (shift: bool) (alt: bool) : Drag option =
        if shift && zooms then Some Drag.Pan
        elif alt && zooms then Some Drag.Zoom
        elif selects then Some Drag.Select
        elif zooms then Some Drag.Zoom
        else None

    let pressAt (ev: obj) (drag: Drag option) : Press =
        { Pointer = evPointerId ev
          X = evClientX ev
          Y = evClientY ev
          Drag = drag
          Moved = false
          Began = readout
          Span = span }

    /// The two fingers' distance apart along the axis, and the point between them.
    let pinch () : (float * float) option =
        match Map.toList fingers.current with
        | [ _, (ax, _); _, (bx, _) ] -> Some(max 1.0 (abs (ax - bx)), (ax + bx) / 2.0)
        | _ -> None

    let onDown (ev: obj) =
        let x, y = evClientX ev, evClientY ev

        if evPointerType ev = "touch" then
            endGesture ()
            fingers.current <- Map.add (evPointerId ev) (x, y) fingers.current

            match pinch () with
            | Some(distance, middle) when zooms ->
                let about =
                    drawingPoint middle y |> fst |> nearestStop readout |> Option.defaultValue 0

                gesture.current <- Gesture.Pinching(span, first + about, distance)
            | _ ->
                let press = pressAt ev (dragOf false false)

                let held () =
                    if press.Drag.IsSome then
                        gesture.current <- Gesture.Pressed press
                        showSpan press x y

                gesture.current <- Gesture.Touching(press, later held HoldMs)
        elif evButton ev = 0 then
            plotRef.current
            |> Option.iter (fun el ->
                focusNoScroll el
                setCapture el (evPointerId ev))

            // Otherwise the drag selects the page's text.
            preventDefault ev
            gesture.current <- Gesture.Pressed(pressAt ev (dragOf (evShiftKey ev) (evAltKey ev)))

    let onMove (ev: obj) =
        let x, y = evClientX ev, evClientY ev

        let far (press: Press) =
            abs (x - press.X) + abs (y - press.Y) > DragThreshold

        if Map.containsKey (evPointerId ev) fingers.current then
            fingers.current <- Map.add (evPointerId ev) (x, y) fingers.current

        match gesture.current with
        | Gesture.Pinching(began, about, distance) ->
            pinch ()
            |> Option.iter (fun (now, _) ->
                let factor = distance / now

                if abs (factor - 1.0) > 0.05 then
                    zoomTo (zoomSpan total began about factor) false)
        | Gesture.Touching(press, timer) when far press ->
            // It moved before it was held, and the page did not take it: the rule follows.
            forget timer
            gesture.current <- Gesture.Pressed { press with Drag = None; Moved = true }
            readAt x y
        | Gesture.Touching _ -> ()
        | Gesture.Pressed press when press.Pointer = evPointerId ev && (press.Moved || far press) ->
            gesture.current <- Gesture.Pressed { press with Moved = true }

            match press.Drag with
            | Some Drag.Pan ->
                read None
                let from = drawingPoint press.X y |> fst |> nearestStop press.Began
                let till = drawingPoint x y |> fst |> nearestStop press.Began

                (match from, till with
                 | Some a, Some b ->
                     let next = shiftSpan total press.Span (a - b)

                     if next <> span then
                         zoomTo next false
                 | _ -> ())
            | drag ->
                readAt x y

                if drag.IsSome then
                    showSpan press x y
        | Gesture.Pressed _ -> ()
        | Gesture.None -> readAt x y

    let onUp (ev: obj) =
        let x, y = evClientX ev, evClientY ev
        let now = gesture.current
        fingers.current <- Map.remove (evPointerId ev) fingers.current
        endGesture ()
        release (evPointerId ev)

        let click () =
            readAt x y

            match props.hostRef.current with
            | Some host -> clickThrough host x y
            | None -> ()

        match now with
        | Gesture.Pressed press when press.Moved -> finish press x y
        | Gesture.Pressed press when evPointerType ev = "touch" -> ignore press
        | Gesture.Pressed _
        | Gesture.Touching _ -> click ()
        | _ -> ()

    let onCancel (ev: obj) =
        fingers.current <- Map.remove (evPointerId ev) fingers.current
        endGesture ()
        read None

    let onLeave (ev: obj) =
        match gesture.current with
        | Gesture.None when evPointerType ev <> "touch" -> read None
        | _ -> ()

    // ── Keys ────────────────────────────────────────────────────────────────

    let grow (stops: int) (values: int) (whole': bool) =
        let start =
            match selection with
            | Some at -> at
            | None ->
                let from = reading.current |> Option.map _.Stop |> Option.defaultValue (fst span)
                anchor.current <- from
                { Span = from, from; Values = None }

        let nextSpan =
            if whole' then
                shiftSpan total start.Span stops
            else
                growSpan total anchor.current start.Span stops

        if whole' then
            anchor.current <- fst nextSpan

        let nextValues =
            if not whole.Planar then
                None
            else
                let ladder = valueLadder whole
                let top = ladder.Length - 1

                let place v =
                    ladder |> Array.tryFindIndex (fun held -> held >= v) |> Option.defaultValue top

                let lo, hi =
                    match start.Values with
                    | Some(lo, hi) -> place lo, place hi
                    | None -> 0, top

                let lo, hi =
                    if whole' then
                        shiftSpan (top + 1) (lo, hi) values
                    else
                        lo, max lo (min top (hi + values))

                if top < 0 then None else Some(ladder.[lo], ladder.[hi])

        select (Some { Span = nextSpan; Values = nextValues }) false

        if stops <> 0 then
            let far =
                if anchor.current = snd nextSpan && not whole' then
                    fst nextSpan
                else
                    snd nextSpan

            read (
                Some
                    { Stop = far
                      Entry = 0
                      Near = None
                      Linked = false }
            )

    let onKey (ev: KeyboardEvent) =
        let at =
            reading.current
            |> Option.filter (fun at -> not at.Linked && at.Stop >= fst span && at.Stop <= snd span)

        let step =
            keyStep
                readout
                zooms
                selects
                (at |> Option.map (fun at -> at.Stop - first, at.Entry))
                ev.key
                { Shift = ev.shiftKey
                  Control = ev.ctrlKey || ev.metaKey
                  Alt = ev.altKey }

        let about =
            at |> Option.map _.Stop |> Option.defaultValue ((fst span + snd span) / 2)

        let readStop stop entry =
            read (
                Some
                    { Stop = stop
                      Entry = entry
                      Near = None
                      Linked = false }
            )

        match step with
        | None -> ()
        | Some step ->
            // Escape with nothing to put away is the page's.
            let mutable taken = true

            match step with
            | ChartKeyStep.Read(stop, entry) ->
                readStop (first + stop) entry
                say (entryWords readout stop (readout.Entries stop).[entry])
            | ChartKeyStep.Pan by ->
                let next = shiftSpan total span by

                if next <> span then
                    let stop = if by > 0 then snd next else fst next
                    zoomTo next false
                    let entry = at |> Option.map _.Entry |> Option.defaultValue 0
                    readStop stop entry
                    let entries = whole.Entries stop

                    if entry < entries.Length then
                        say (entryWords whole stop entries.[entry])
            | ChartKeyStep.Click ->
                at
                |> Option.iter (fun at ->
                    let entry = (readout.Entries(at.Stop - first)).[at.Entry]

                    if entry.State = ChartReadoutState.Released then
                        props.pick entry.MarkId)
            | ChartKeyStep.Dismiss ->
                (match gesture.current, at, selection with
                 | (Gesture.Pressed _ | Gesture.Pinching _), _, _ ->
                     endGesture ()
                     read None
                 | _, Some _, _ -> read None
                 | _, None, Some _ when selects -> select None true
                 | _ -> taken <- false)
            | ChartKeyStep.Zoom factor -> zoomTo (zoomSpan total span about factor) false
            | ChartKeyStep.WholeAxis -> zoomTo (0, total - 1) true
            | ChartKeyStep.Grow(stops, values) -> grow stops values false
            | ChartKeyStep.Shift(stops, values) -> grow stops values true
            | ChartKeyStep.ClearSelection -> select None true

            if taken then
                ev.preventDefault ()
                ev.stopPropagation ()

    // ── Effects ─────────────────────────────────────────────────────────────

    let onWheel (ev: obj) =
        let armed =
            DrawingManipulationModel.isWheelArmed
                (props.hostRef.current |> Option.exists (box >> containsActiveElement))
                (evCtrlKey ev)
                (evMetaKey ev)
                (evAltKey ev)

        // Anything else is the page's to scroll, and is left uncancelled (D69).
        if armed then
            preventDefault ev
            let steps, left = wheelSteps wheeled.current (evDeltaY ev) (evDeltaMode ev)
            wheeled.current <- left

            if steps <> 0 then
                let x, _ = drawingPoint (evClientX ev) (evClientY ev)
                let about = first + (nearestStop readout x |> Option.defaultValue 0)

                let next =
                    zoomSpan total span about (if steps < 0 then ZoomStep else 1.0 / ZoomStep)

                if next <> span then
                    zoomTo next false

    // The listeners below are attached once; what they do is this render's.
    let latest =
        React.useRef
            {| Wheel = onWheel
               Paint = paint
               Show = fun (_: ChartStop option) -> () |}

    latest.current <-
        {| Wheel = onWheel
           Paint = paint
           Show =
            fun stop ->
                let place =
                    stop
                    |> Option.bind whole.PlaceOf
                    |> Option.bind (fun place ->
                        // On a continuous axis the nearest place; on categories the same one.
                        match readout.Axis with
                        | ChartReadoutAxis.Category -> Some(int place - first)
                        | _ -> nearestStop readout (readout.XAt place))
                    |> Option.filter (fun stop -> stop >= 0 && stop < readout.Stops.Length)

                reading.current <-
                    place
                    |> Option.map (fun stop ->
                        { Stop = first + stop
                          Entry = 0
                          Near = None
                          Linked = true })

                paint () |}

    React.useLayoutEffect (fun () -> latest.current.Paint())

    React.useEffect (
        (fun () ->
            match props.hostRef.current with
            | Some host when zooms -> attachWheel host (fun ev -> latest.current.Wheel ev)
            | _ -> id),
        [| box zooms |]
    )

    React.useEffect (
        (fun () ->
            match linkKey with
            | Some key ->
                Linked.join
                    key
                    { Id = identity.current
                      Show = fun stop -> latest.current.Show stop }
            | None -> id),
        [| box (Option.defaultValue "" linkKey) |]
    )

    // What a reader did last is written even if the chart leaves the page first.
    React.useEffect (
        (fun () ->
            fun () ->
                settling.current
                |> Option.iter (fun (timer, write) ->
                    forget timer
                    write ())),
        [||]
    )

    // ── Markup ──────────────────────────────────────────────────────────────

    let boxStyle = boxWithin props.size

    let selectionBox =
        selection
        |> Option.bind (fun at ->
            let a, b = max (fst span) (fst at.Span), min (snd span) (snd at.Span)

            if not selects || a > b then
                None
            else
                let pad = if readout.Band > 0.0 then readout.Band / 2.0 else 5.0
                let x0 = max readout.X0 (readout.Stops.[a - first].At - pad)
                let x1 = min readout.X1 (readout.Stops.[b - first].At + pad)

                let y0, y1 =
                    match at.Values with
                    | Some(lo, hi) -> max readout.Y0 (readout.YAt hi - pad), min readout.Y1 (readout.YAt lo + pad)
                    | None -> readout.Y0, readout.Y1

                Some(Html.div [ prop.className "fuaran-chart-selection"; boxStyle x0 y0 x1 y1 ]))

    let shortcuts =
        String.concat
            " "
            [ "ArrowLeft ArrowRight ArrowUp ArrowDown Home End Escape"
              if selects then
                  "Shift+ArrowLeft Shift+ArrowRight Control+ArrowLeft Control+ArrowRight Delete"
              if zooms then
                  "+ - 0" ]

    let plot =
        if readout.Stops.Length = 0 then
            Html.none
        else
            Html.div
                [ prop.ref plotRef
                  prop.className "fuaran-chart-plot"
                  prop.custom ("data-fuaran-drags", (if selects || zooms then "true" else "false"))
                  boxStyle readout.X0 readout.Y0 readout.X1 readout.Y1
                  yield! plotNamed props.name shortcuts
                  prop.onKeyDown onKey
                  prop.onBlur (fun _ -> read None)
                  yield! pointerProps onDown onMove onUp onCancel
                  prop.custom ("onPointerLeave", onLeave)
                  // A long press on glass is a gesture here, not a menu.
                  prop.custom (
                      "onContextMenu",
                      fun (ev: obj) ->
                          match gesture.current with
                          | Gesture.None -> ()
                          | _ -> preventDefault ev
                  ) ]

    let legend =
        if whole.Series.Length < 2 then
            []
        else
            [ for box in readout.Legend ->
                  let series = readout.Series.[box.Series]
                  let last = series.Shown && muted.Length + 1 >= whole.Series.Length

                  Html.button
                      [ prop.key ("legend-" + string box.Series)
                        prop.type' "button"
                        prop.className "fuaran-chart-legend-button"
                        boxStyle box.X box.Y (box.X + box.Width) (box.Y + box.Height)
                        prop.custom ("aria-pressed", (if series.Shown then "true" else "false"))
                        prop.custom ("aria-label", series.Name)
                        prop.custom (
                            "title",
                            if last then
                                series.Name + ": the last series shown"
                            else
                                (if series.Shown then "Hide " else "Show ")
                                + series.Name
                                + ". With Shift, show it alone."
                        )
                        if last then
                            prop.custom ("aria-disabled", "true")
                        prop.onClick (fun ev ->
                            mute (
                                if ev.shiftKey then
                                    soloed whole.Series.Length muted box.Series
                                else
                                    toggled whole.Series.Length muted box.Series
                            )) ] ]

    let status =
        [ shownWords readout
          if zoomed then
              "Showing " + spanWords whole span
          match selection with
          | Some at when selects -> "Selected " + selectionWords whole at.Span at.Values
          | _ -> () ]
        |> List.filter (fun words -> words <> "")

    let toolButton (words: string) (run: unit -> unit) =
        Html.button
            [ prop.key words
              prop.type' "button"
              prop.className "fuaran-chart-tool"
              prop.text words
              prop.onClick (fun _ ->
                  run ()
                  // The button goes with what it undid; the plot takes its focus.
                  plotRef.current |> Option.iter focusNoScroll) ]

    let bar =
        if not (zooms || selects || not (List.isEmpty status)) then
            Html.none
        else
            Html.div
                [ prop.key "bar"
                  prop.className "fuaran-chart-bar"
                  prop.children
                      [ Html.span
                            [ prop.key "status"
                              prop.className "fuaran-chart-status"
                              prop.text (String.concat ". " status) ]
                        if zoomed then
                            toolButton "Reset zoom" (fun () -> zoomTo (0, total - 1) true)
                        if selects && selection.IsSome then
                            toolButton "Clear selection" (fun () -> select None true) ] ]

    let navigator =
        if not (props.navigator && zooms) then
            Html.none
        else
            ReactInterop.createComponent
                (box Navigator.view)
                (box
                    {| whole = whole
                       muted = muted
                       span = span
                       width = width
                       moveTo = zoomTo |})

    Html.div
        [ prop.ref props.hostRef
          prop.className "fuaran-chart-explore"
          prop.children
              [ React.KeyedFragment("picture", [ props.picture view ])
                Html.div
                    [ prop.key "layer"
                      prop.ref layerRef
                      prop.className "fuaran-chart-explore-layer"
                      overPicture frame
                      prop.children
                          [ Option.defaultValue Html.none selectionBox
                            Html.div
                                [ prop.key "span"
                                  prop.ref spanRef
                                  prop.className "fuaran-chart-selection"
                                  prop.custom ("data-fuaran-drawing", "true")
                                  prop.style [ style.custom ("display", "none") ] ]
                            Html.div
                                [ prop.key "rule"
                                  prop.ref ruleRef
                                  prop.className "fuaran-chart-rule"
                                  prop.style
                                      [ style.custom ("top", percent (100.0 * readout.Y0 / height))
                                        style.custom ("height", percent (100.0 * (readout.Y1 - readout.Y0) / height)) ] ]
                            Html.div [ prop.key "dots"; prop.ref dotsRef; prop.className "fuaran-chart-dots" ]
                            plot
                            React.KeyedFragment("legend", legend)
                            // Over the plot, so that a handle takes the pointer before the zoom
                            // and the crosshair under it do.
                            match props.handles view with
                            | [] -> ()
                            | grips ->
                                handles
                                    {| viewBox =
                                        { MinX = 0.0
                                          MinY = 0.0
                                          Width = width
                                          Height = height }
                                       handles = grips
                                       readNum = DrawingHandlesModel.readHeld (grips |> List.map _.Handle) props.state
                                       held = props.state
                                       write = List.iter (fun (key, value) -> props.write key value) |} ] ]
                yield! cardAndLive cardRef liveRef
                bar
                navigator ] ]

// ── A chart read mark by mark ───────────────────────────────────────────────

/// The edge of a mark, as an SVG path in the drawing's units.
let internal markOutline (mark: ChartReadoutMark) : string =
    let place (values: float list) =
        values |> List.map DrawingSvg.formatNum |> String.concat " "

    match mark.Ribbon with
    | None when mark.Rings.Length > 0 ->
        mark.Rings
        |> Array.map (fun ring -> "M" + place (List.ofArray ring) + "Z")
        |> String.concat ""
    | None ->
        sprintf "M%sH%sV%sH%sZ" (place [ mark.X0; mark.Y0 ]) (place [ mark.X1 ]) (place [ mark.Y1 ]) (place [ mark.X0 ])
    | Some ribbon ->
        let middle = (mark.X0 + mark.X1) / 2.0
        let under (y: float) = y + ribbon.Thickness

        sprintf
            "M%sC%sL%sC%sZ"
            (place [ mark.X0; ribbon.FromY ])
            (place [ middle; ribbon.FromY; middle; ribbon.IntoY; mark.X1; ribbon.IntoY ])
            (place [ mark.X1; under ribbon.IntoY ])
            (place
                [ middle
                  under ribbon.IntoY
                  middle
                  under ribbon.FromY
                  mark.X0
                  under ribbon.FromY ])

type MarkProps =
    {| name: string
       size: float * float
       marks: ChartReadoutMark array
       picture: RenderedElement
       hostRef: IRefValue<HTMLElement option>
       pick: string -> unit |}

/// Boxes, spans, tiles and flows (Phase 3130, D95) have no axis a reader steps along, so
/// the picture is one tab stop and its marks are walked in the order they are read.
let private walk (props: MarkProps) : RenderedElement =
    let marks = props.marks
    let width, height = props.size
    let frame = useFrame props.hostRef
    let layerRef = React.useElementRef ()
    let edgeRef = React.useElementRef ()
    let cardRef = React.useElementRef ()
    let liveRef = React.useElementRef ()

    /// The mark being read, by its identity, for the rows may change under it; and where
    /// on the page the pointer is, when one is reading.
    let reading = React.useRef (None: (string * (float * float) option) option)
    let pressed = React.useRef (None: (float * float) option)

    let at () : int option =
        reading.current
        |> Option.bind (fun (id, _) -> marks |> Array.tryFindIndex (fun mark -> mark.MarkId = id))

    let paint () =
        match edgeRef.current, cardRef.current, layerRef.current with
        | Some edge, Some card, Some layer ->
            match at () with
            | None ->
                edge.setAttribute ("d", "")
                showCard card false
            | Some at ->
                let mark = marks.[at]
                edge.setAttribute ("d", markOutline mark)
                card.textContent <- ""
                card.appendChild (withText "div" "fuaran-chart-card-title" mark.Title) |> ignore

                for name, words in mark.Lines do
                    card.appendChild (cardRow name words None (mark.State = ChartReadoutState.Released))
                    |> ignore

                let page = rectOf layer
                let across x = page.[0] + page.[2] * x / width
                let down y = page.[1] + page.[3] * y / height

                let x, y =
                    match reading.current with
                    | Some(_, Some near) -> near
                    | _ -> across ((mark.X0 + mark.X1) / 2.0), down ((mark.Y0 + mark.Y1) / 2.0)

                openCard card x y (down mark.Y0, down mark.Y1)
        | _ -> ()

    let read (next: int option) (near: (float * float) option) =
        reading.current <- next |> Option.map (fun at -> marks.[at].MarkId, near)
        paint ()

    let readAt (ev: obj) =
        let x, y = evClientX ev, evClientY ev
        read (pointWithin layerRef.current props.size x y ||> markAt marks) (Some(x, y))

    let pick () =
        at ()
        |> Option.filter (fun at -> marks.[at].State = ChartReadoutState.Released)
        |> Option.iter (fun at -> props.pick marks.[at].MarkId)

    React.useLayoutEffect paint

    let onKey (ev: KeyboardEvent) =
        if not (ev.altKey || ev.ctrlKey || ev.metaKey || ev.shiftKey) then
            match markStep marks.Length (at ()) ev.key with
            | None -> ()
            | Some step ->
                ev.preventDefault ()
                ev.stopPropagation ()

                match step with
                | ChartMarkStep.Read next ->
                    read (Some next) None

                    liveRef.current
                    |> Option.iter (fun el -> el.textContent <- markWords marks next)
                | ChartMarkStep.Click -> pick ()
                | ChartMarkStep.Dismiss -> read None None

    let onDown (ev: obj) =
        pressed.current <- Some(evClientX ev, evClientY ev)

    let onUp (ev: obj) =
        match pressed.current with
        | Some(x, y) when abs (evClientX ev - x) + abs (evClientY ev - y) <= DragThreshold ->
            readAt ev
            pick ()
        | _ -> ()

        pressed.current <- None

    let onCancel (_: obj) =
        pressed.current <- None
        read None None

    Html.div
        [ prop.ref props.hostRef
          prop.className "fuaran-chart-explore"
          prop.children
              [ React.KeyedFragment("picture", [ props.picture ])
                Html.div
                    [ prop.key "layer"
                      prop.ref layerRef
                      prop.className "fuaran-chart-explore-layer"
                      overPicture frame
                      prop.children
                          [ svgNode
                                "svg"
                                [ prop.key "mark"
                                  prop.className "fuaran-chart-mark"
                                  prop.custom (
                                      "viewBox",
                                      sprintf "0 0 %s %s" (DrawingSvg.formatNum width) (DrawingSvg.formatNum height)
                                  )
                                  prop.custom ("preserveAspectRatio", "none")
                                  prop.custom ("aria-hidden", "true")
                                  prop.children
                                      [ svgNode
                                            "path"
                                            [ prop.key "under"
                                              prop.ref edgeRef
                                              prop.custom ("fill", "none")
                                              prop.custom ("vectorEffect", "non-scaling-stroke") ] ] ]
                            Html.div
                                [ prop.key "plot"
                                  prop.className "fuaran-chart-plot"
                                  boxWithin props.size 0.0 0.0 width height
                                  yield!
                                      plotNamed
                                          props.name
                                          "ArrowLeft ArrowRight ArrowUp ArrowDown Home End Enter Escape"
                                  prop.onKeyDown onKey
                                  prop.onBlur (fun _ -> read None None)
                                  yield! pointerProps onDown readAt onUp onCancel
                                  prop.custom (
                                      "onPointerLeave",
                                      fun (ev: obj) ->
                                          if evPointerType ev <> "touch" then
                                              read None None
                                  ) ] ] ]
                yield! cardAndLive cardRef liveRef ] ]

let marked (props: MarkProps) : RenderedElement =
    ReactInterop.createComponent (box walk) (box props)

/// The chart's picture with everything a reader explores it by over it.
let surface (props: Props) : RenderedElement =
    ReactInterop.createComponent (box explore) (box props)
