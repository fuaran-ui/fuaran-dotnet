module FableRender.Charts3DTurnTests

// ============================================================================
//  Phase 3131 (D97) — a chart with three real axes, turned by a reader.
//
//  The view is what a host writes: it watches the chart's two state keys and
//  asks the chart for its node again. The claims: a key and a drag each write
//  the keys and the picture drawn is the one for what they hold; the data
//  follows the pointer; and a chart that was not given a key is still, with no
//  tab stop and nothing written.
// ============================================================================

#if FABLE_COMPILER
open Fable.Core
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open Fuaran.UI.Charts3D
open FableRender.Dom
open FableRender.Expecto

[<Import("createElement", "react")>]
let private element (view: obj, props: obj) : RenderedElement = jsNative

[<Emit("$0.querySelector($1)")>]
let private one (root: obj) (selector: string) : obj = jsNative

[<Emit("Array.from($0.querySelectorAll('polygon')).map((p) => p.getAttribute('points')).join('|')")>]
let private picture (root: obj) : string = jsNative

[<Emit("$0.dispatchEvent(new window.KeyboardEvent('keydown', { key: $1, bubbles: true, cancelable: true }))")>]
let private press (target: obj) (key: string) : unit = jsNative

/// A pointer event as the surface reads one, over a drawing that is as large as its canvas.
[<Emit("""((el, type, x, y) => {
  const svg = el.querySelector('svg');
  svg.getBoundingClientRect = () => ({ left: 0, top: 0, width: 640, height: 400, right: 640, bottom: 400 });
  el.setPointerCapture = () => {}; el.releasePointerCapture = () => {}; el.hasPointerCapture = () => true;
  const ev = new window.MouseEvent(type, { bubbles: true, cancelable: true, clientX: x, clientY: y, button: 0 });
  Object.defineProperty(ev, 'pointerId', { value: 1 }); Object.defineProperty(ev, 'pointerType', { value: 'mouse' });
  el.dispatchEvent(ev);
})($0, $1, $2, $3)""")>]
let private pointer (surface: obj) (event: string) (x: float) (y: float) : unit = jsNative

let private sources () =
    { BindingResolver.empty with
        State = StateStore.snapshot () }

let private read (key: string) : float option =
    match BindingResolver.resolveScalarFloat (sources ()) (Binding.State(key, None)) with
    | BindingResolver.Resolved v -> Some v
    | _ -> None

let private configure (ctx: Render.RenderContext<obj>) =
    { ctx with
        Runtime = BrowserRuntime.createPermissive () }

/// The whole of what a host writes for a chart that turns.
let private view (props: {| chart: Chart3D |}) : RenderedElement =
    StateStore.useStateKeys (Set.ofList props.chart.StateKeys) |> ignore
    Render.renderStateReactiveWith configure (sources ()) ignore (props.chart.NodeFrom("chart", read))

let private chart (key: string option) : Chart3D =
    let spec = Chart3DSpec.Titled("Hill", "East", "North", "Height")
    let side = [| 0.0; 1.0; 2.0; 3.0 |]

    let values =
        side
        |> Array.map (fun y -> side |> Array.map (fun x -> x * 2.0 - (y - 1.0) * (y - 1.0)))

    Chart3D.Create({ spec with StateKey = key }, Data3D.SurfaceOf(side, side, values))

let private mounted (chart: Chart3D) (check: obj -> (unit -> unit) -> unit) : unit =
    let container = newContainer ()
    let root = createRoot container

    try
        // React puts off what a pointer's MOVE asks for, past `flushSync`, so a drag's cases draw it now.
        let draw () =
            flushSync (fun () -> rootRender root (element (box view, box {| chart = chart |})))

        draw ()
        check container draw
    finally
        flushSync (fun () -> rootUnmount root)
        removeContainer container

/// The cells as the lowering has them at a view, spelled as the page has them.
let private cellsAt (chart: Chart3D) (yaw: float) (pitch: float) : string =
    chart.DrawingAt(yaw, pitch).Shapes
    |> List.choose (function
        | Shape.Polygon(points, _) ->
            points
            |> List.map (fun p -> DrawingSvg.formatNum p.X + "," + DrawingSvg.formatNum p.Y)
            |> String.concat " "
            |> Some
        | _ -> None)
    |> String.concat "|"

let tests =
    testList
        "Charts3D turning"
        [ testCase "a key turns it by a step, and the page shows the picture for where it stands"
          <| fun _ ->
              let chart = chart (Some "t1")

              mounted chart (fun page _ ->
                  let surface = one page ".fuaran-drawing-surface"
                  Expect.isTrue (not (isNull surface)) "it can be turned"
                  Expect.equal (picture page) (cellsAt chart -0.6 0.5) "from where the author stands"

                  flushSync (fun () -> press surface "ArrowRight")
                  let yaw = (read "t1.yaw").Value
                  Expect.isTrue (yaw < -0.6) "right turns it as a drag to the right does"
                  Expect.equal (picture page) (cellsAt chart yaw 0.5) "and the picture followed"

                  flushSync (fun () -> press surface "ArrowDown")
                  let pitch = (read "t1.pitch").Value
                  Expect.isTrue (pitch > 0.5) "down turns it as a drag down does"
                  Expect.equal (picture page) (cellsAt chart yaw pitch) "both together"

                  flushSync (fun () -> press surface "Home")
                  Expect.equal (picture page) (cellsAt chart -0.6 0.5) "and home again")

          testCase "a drag turns it, and the data follows the pointer"
          <| fun _ ->
              let chart = chart (Some "t2")

              mounted chart (fun page draw ->
                  let surface = one page ".fuaran-drawing-surface"
                  flushSync (fun () -> pointer surface "pointerdown" 200.0 200.0)
                  flushSync (fun () -> pointer surface "pointermove" 280.0 230.0)
                  draw ()
                  let yaw, pitch = (read "t2.yaw").Value, (read "t2.pitch").Value
                  Expect.isTrue (yaw < -0.6 && yaw > -1.2) "right brings its front to the right"
                  Expect.isTrue (pitch > 0.5 && pitch < 0.8) "down tips its top toward the reader"
                  Expect.equal (picture page) (cellsAt chart yaw pitch) "and the picture followed"
                  flushSync (fun () -> pointer surface "pointermove" 280.0 9000.0)
                  Expect.equal (read "t2.pitch") (Some Chart3DLimits.MaxPitch) "short of straight above"
                  flushSync (fun () -> pointer surface "pointerup" 280.0 9000.0))

          testCase "without a key it is one still picture"
          <| fun _ ->
              let chart = chart None

              mounted chart (fun page _ ->
                  Expect.equal (picture page) (cellsAt chart -0.6 0.5) "it is drawn"
                  Expect.isTrue (isNull (one page ".fuaran-drawing-surface")) "nothing turns it"
                  Expect.isTrue (isNull (one page "[tabindex]")) "and nothing is stopped at") ]
#endif
