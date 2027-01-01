module FableRender.DrawingCanvasTests

// ============================================================================
//  Phase 3125 (D89) — a chart over the policy's threshold, on a canvas.
//
//  jsdom has no 2D context, no layout and no ResizeObserver, so a page is
//  stood up over it: a context that counts what is painted on it, a box for
//  every canvas, and observers, listeners and frames that are COUNTED, so a
//  chart that leaves one behind is seen to. What the painted chart LOOKS like
//  is not claimed here.
//
//  The claims: the surface follows the policy strictly, and an `<svg>` below
//  it is byte for byte what it was; a page that cannot paint, and a drawing a
//  host's stylesheet has made unpaintable, show the `<svg>`; a string render
//  and the first render over it are the `<svg>`; a canvas says to a reader and
//  answers to a click and a pointer what the `<svg>` does; and nothing is held
//  past the chart that took it.
// ============================================================================

#nowarn "44" // `Action.Dispatch` is in-process only, which is where a point click is.

#if FABLE_COMPILER
open Fable.Core
open Fable.Core.JsInterop
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open FableRender.Dom
open FableRender.Expecto

[<Import("renderToString", "react-dom/server")>]
let private renderToString (element: RenderedElement) : string = jsNative

[<Import("hydrateRoot", "react-dom/client")>]
let private hydrateRoot (container: obj, element: RenderedElement, options: obj) : obj = jsNative

/// The page: everything the canvas asks a browser for, counted.
[<Emit("""((paints) => {
  const w = window, saved = [];
  const swap = (owner, name, value) => {
    const had = Object.getOwnPropertyDescriptor(owner, name);
    saved.push(() => had ? Object.defineProperty(owner, name, had) : delete owner[name]);
    Object.defineProperty(owner, name, { value, configurable: true, writable: true });
  };
  const page = { listeners: 0, observers: new Set(), frames: new Map(), painted: 0, cleared: 0, texts: 0,
                 box: { left: 10, top: 20, width: 1280, height: 800 }, media: [], fonts: null };
  const counted = (target) => {
    const add = target.addEventListener, remove = target.removeEventListener, held = [];
    const same = (a, b) => a[0] === b[0] && a[1] === b[1] && !!a[2] === !!b[2];
    swap(target, 'addEventListener', function (...a) { held.push(a); page.listeners++; return add.apply(target, a); });
    swap(target, 'removeEventListener', function (...a) {
      const i = held.findIndex((h) => same(h, a));
      if (i >= 0) { held.splice(i, 1); page.listeners--; }
      return remove.apply(target, a);
    });
    return target;
  };
  const ctx = {
    beginPath() {}, moveTo() {}, lineTo() {}, bezierCurveTo() {}, quadraticCurveTo() {}, closePath() {}, rect() {},
    ellipse() {}, setTransform() {}, setLineDash() {}, save() {}, restore() {}, translate() {}, rotate() {},
    clearRect() { page.cleared++; }, fill() { page.painted++; }, stroke() { page.painted++; },
    fillText() { page.texts++; }, strokeText() {}, measureText: (t) => ({ width: 7 * t.length }),
  };
  swap(w.HTMLCanvasElement.prototype, 'getContext', () => paints ? ctx : null);
  swap(w.HTMLCanvasElement.prototype, 'getBoundingClientRect', () => page.box);
  const observer = (kind) => class {
    constructor(cb) { this.cb = cb; this.kind = kind; }
    observe(target) { this.target = target; page.observers.add(this); }
    unobserve() { page.observers.delete(this); }
    disconnect() { page.observers.delete(this); }
    takeRecords() { return []; }
  };
  for (const name of ['ResizeObserver', 'MutationObserver']) {
    const stub = observer(name);
    swap(w, name, stub);
    swap(globalThis, name, stub);
  }
  let next = 1;
  const raf = (cb) => { page.frames.set(next, cb); return next++; };
  const caf = (id) => { page.frames.delete(id); };
  swap(w, 'requestAnimationFrame', raf); swap(w, 'cancelAnimationFrame', caf);
  swap(w, 'matchMedia', (query) => {
    const list = new w.EventTarget();
    list.media = query; list.matches = false;
    page.media.push(list);
    return counted(list);
  });
  swap(w, 'devicePixelRatio', 1);
  page.fonts = new w.EventTarget();
  swap(w.document, 'fonts', page.fonts);
  counted(page.fonts); counted(w.document.head); counted(w);
  page.runFrames = () => { const due = [...page.frames.values()]; page.frames.clear(); due.forEach((f) => f(0)); };
  page.theme = () => [...page.observers].filter((o) => o.kind === 'MutationObserver').forEach((o) => o.cb([], o));
  page.resize = (width, height) => {
    page.box = { left: 10, top: 20, width, height };
    [...page.observers].filter((o) => o.kind === 'ResizeObserver' && o.target.tagName === 'CANVAS')
      .forEach((o) => o.cb([{ contentRect: { width, height } }], o));
  };
  page.density = (ratio) => {
    w.devicePixelRatio = ratio;
    page.media.filter((m) => m.media.includes('dppx')).forEach((m) => m.dispatchEvent(new w.Event('change')));
  };
  page.held = () => page.listeners + page.observers.size + page.frames.size;
  page.restore = () => saved.reverse().forEach((undo) => undo());
  return page;
})($0)""")>]
let private standUp (paints: bool) : obj = jsNative

[<Emit("$0.querySelector($1)")>]
let private one (root: obj) (selector: string) : obj = jsNative

[<Emit("Array.from($0.querySelectorAll($1))")>]
let private all (root: obj) (selector: string) : obj array = jsNative

[<Emit("($0 != null ? $0.getAttribute($1) : null)")>]
let private attribute (el: obj) (name: string) : string = jsNative

[<Emit("$0.innerHTML")>]
let private html (root: obj) : string = jsNative

[<Emit("$0.dispatchEvent(new window.MouseEvent($1, { bubbles: true, clientX: $2, clientY: $3 }))")>]
let private pointer (target: obj) (event: string) (x: float) (y: float) : unit = jsNative

let private drawing = "[data-fuaran-surface=canvas]"

let private rows (seed: int) (n: int) : Row list =
    [ for i in 0 .. n - 1 ->
          Map.ofList
              [ "x", box (float ((i * 37 + seed) % n))
                "a", box (float ((i * 53 + seed) % 97))
                "k", box (sprintf "row %d" i) ] ]

let private scatter (seed: int) (n: int) (change: ChartSpec<string> -> ChartSpec<string>) : Node<string> =
    Fuaran.chart
        "dense"
        (change
            { Defaults.chart with
                Kind = ChartKind.Scatter
                Title = Some(TextSource.Literal "Many & more")
                XField = "x"
                YFields = [ "a" ]
                Source = Binding.Static(Some(Seq.ofList (rows seed n))) })

let private elementUnder (surface: MarkSurfacePolicy) (dispatch: string -> unit) (node: Node<string>) =
    let ctx = Render.RenderContext.create BindingResolver.empty dispatch node

    Render.render
        { ctx with
            Policy =
                { ctx.Policy with
                    MarkSurface = surface } }
        node

let private onPage (paints: bool) (body: obj -> obj -> obj -> unit) : unit =
    let wasChartReady = ChartHost.isReady ()
    ChartHost.register (ChartHost.ofBundle ChartBundle.bundle)
    let page = standUp paints
    let container = newContainer ()
    let root = createRoot container

    try
        body page container root
    finally
        flushSync (fun () -> rootUnmount root)
        removeContainer container
        page?restore ()

        if not wasChartReady then
            ChartHost.clear ()

let private draw (root: obj) (element: RenderedElement) : unit =
    flushSync (fun () -> rootRender root element)

let private svgOnly = MarkSurfacePolicy.SvgOnly

/// The first of a chart's drawings: this page measures no width, so an `<svg>`
/// chart is drawn in both layouts.
let private wide (container: obj) : obj = one container "svg.fuaran-drawing"

/// The marks of the chart as the `<svg>` draws it: every leaf element.
let private marksOf (container: obj) : int =
    all (wide container) "*"
    |> Array.filter (fun el -> not (List.contains (string el?tagName) [ "g"; "title"; "desc"; "metadata" ]))
    |> Array.length

/// Where the canvas shows a point of the drawing.
let private onScreen (page: obj) (x: float) (y: float) : float * float =
    page?box?left + 2.0 * x, page?box?top + 2.0 * y

let tests: Test =
    testList
        "a chart over the threshold, on a canvas (Phase 3125)"
        [ testCase "the surface follows the policy strictly, and the `<svg>` at the threshold is unchanged"
          <| fun () ->
              onPage true (fun page container root ->
                  let node = scatter 1 60 id
                  draw root (elementUnder svgOnly ignore node)
                  let svg = html container
                  let marks = marksOf container
                  Expect.isGreaterThan marks 60 "the points and the chrome"

                  draw root (elementUnder (MarkSurfacePolicy.CanvasAbove marks) ignore node)
                  Expect.equal (html container) svg "at the threshold: the same bytes"

                  draw root (elementUnder (MarkSurfacePolicy.CanvasAbove(marks - 1)) ignore node)
                  Expect.isFalse (isNull (one container drawing)) "one past it: a canvas"
                  Expect.isTrue (isNull (one container "svg.fuaran-drawing")) "and no `<svg>` beside it"
                  Expect.isGreaterThan (page?painted) 60 "with every point painted")

          testCase "the shipped policy draws 5,200 points on a canvas"
          <| fun () ->
              onPage true (fun _ container root ->
                  let node = scatter 1 5200 id
                  draw root (Render.renderWithSources BindingResolver.empty ignore node)
                  Expect.isFalse (isNull (one container drawing)) "a canvas"
                  Expect.equal (all container "circle").Length 0 "no element a point")

          testCase "a page that cannot paint shows the `<svg>`, never an empty box"
          <| fun () ->
              onPage false (fun page container root ->
                  let node = scatter 1 60 id
                  draw root (elementUnder (MarkSurfacePolicy.CanvasAbove 10) ignore node)
                  Expect.isTrue (isNull (one container "canvas")) "no canvas"
                  Expect.isGreaterThan (all container "circle").Length 59 "every point"
                  let markup = html container
                  draw root (elementUnder svgOnly ignore node)
                  Expect.equal (html container) markup "the same markup the policy's `<svg>` is")

          testCase "a drawing that is read again on every render is refused once"
          <| fun () ->
              // A bound title is not held, so each render reads a new scene.
              onPage false (fun _ container root ->
                  let node =
                      scatter 1 60 (fun spec ->
                          { spec with
                              Title = Some(TextSource.Bound(Binding.Static(Some "Bound"))) })

                  draw root (elementUnder (MarkSurfacePolicy.CanvasAbove 10) ignore node)
                  Expect.isTrue (isNull (one container "canvas")) "no canvas"
                  Expect.isGreaterThan (all container "circle").Length 59 "every point")

          testCase "a drawing a stylesheet has made unpaintable shows the `<svg>`"
          <| fun () ->
              onPage true (fun _ container root ->
                  let sheet =
                      emitJsExpr
                          ()
                          "(() => { const s = document.createElement('style'); s.textContent = '.fuaran-drawing-circle { filter: blur(2px); }'; document.head.appendChild(s); return s; })()"

                  try
                      draw root (elementUnder (MarkSurfacePolicy.CanvasAbove 10) ignore (scatter 1 60 id))
                      Expect.isTrue (isNull (one container "canvas")) "no canvas"
                      Expect.isGreaterThan (all container "circle").Length 59 "every point"
                  finally
                      sheet?remove ())

          testCase "a string render and the first render over it are the `<svg>`; the canvas follows"
          <| fun () ->
              onPage true (fun page container _ ->
                  let element =
                      elementUnder (MarkSurfacePolicy.CanvasAbove 10) ignore (scatter 1 60 id)

                  let served = renderToString element
                  Expect.isTrue (served.Contains "<svg class=\"fuaran-drawing\"") "the `<svg>` is served"
                  Expect.isFalse (served.Contains "<canvas") "and no canvas"

                  let host = newContainer ()
                  host?innerHTML <- served
                  let mutable complaints = 0

                  let options =
                      createObj [ "onRecoverableError" ==> fun (_: obj) -> complaints <- complaints + 1 ]

                  let mutable hydrated = null
                  flushSync (fun () -> hydrated <- hydrateRoot (host, element, options))

                  try
                      Expect.equal complaints 0 "the first render agrees with the server's markup"
                      Expect.isFalse (isNull (one host drawing)) "and the canvas has taken over"
                      Expect.isGreaterThan (page?painted) 60 "painted"
                  finally
                      flushSync (fun () -> rootUnmount hydrated)
                      removeContainer host)

          testCase "a canvas is the image the `<svg>` is to a reader, its table beside it"
          <| fun () ->
              onPage true (fun _ container root ->
                  let node = scatter 1 60 id
                  draw root (elementUnder svgOnly ignore node)
                  let svg = one container "svg.fuaran-drawing"
                  let named = [ "role"; "aria-label"; "aria-details" ] |> List.map (attribute svg)
                  let table = (all container "table").Length

                  draw root (elementUnder (MarkSurfacePolicy.CanvasAbove 10) ignore node)
                  let canvas = one container drawing

                  Expect.equal
                      ([ "role"; "aria-label"; "aria-details" ] |> List.map (attribute canvas))
                      named
                      "role, name and details"

                  Expect.isFalse (isNull named.[2]) "a chart this size offers its table"
                  Expect.isFalse (isNull (one container ("[id='" + named.[2] + "']"))) "which is on the page"
                  Expect.equal (all container "table").Length table "once, as before")

          testCase "a click and a pointer over every mark answer as the `<svg>` does"
          <| fun () ->
              onPage true (fun page container root ->
                  let clicked = ResizeArray<string>()

                  let node =
                      scatter 1 60 (fun spec ->
                          { spec with
                              OnPointClick = Some(fun row -> Action.Dispatch(string row.["k"])) })

                  draw root (elementUnder svgOnly clicked.Add node)

                  let points =
                      all (wide container) "circle"
                      |> Array.map (fun circle ->
                          clicked.Clear()
                          pointer circle "click" 0.0 0.0

                          float (attribute circle "cx"),
                          float (attribute circle "cy"),
                          Seq.toList clicked,
                          string (one circle "title")?textContent)

                  Expect.isGreaterThan
                      (points |> Array.filter (fun (_, _, c, _) -> not c.IsEmpty) |> Array.length)
                      59
                      "the `<svg>` answers its points"

                  draw root (elementUnder (MarkSurfacePolicy.CanvasAbove 10) clicked.Add node)
                  let canvas = one container drawing

                  for x, y, expected, tip in points do
                      clicked.Clear()
                      let sx, sy = onScreen page x y
                      pointer canvas "click" sx sy
                      Expect.equal (Seq.toList clicked) expected "the same row"
                      pointer canvas "mousemove" sx sy
                      Expect.equal (string canvas?title) tip "the same text"

                  clicked.Clear()
                  let sx, sy = onScreen page 1.0 1.0
                  pointer canvas "click" sx sy
                  Expect.equal clicked.Count 0 "no mark, no answer"
                  pointer canvas "mousemove" sx sy
                  Expect.equal (string canvas?title) "Many & more" "the chart's own title, as text")

          testCase "a chart with no handler publishes the row a click is on as its selection"
          <| fun () ->
              onPage true (fun page container root ->
                  let node = scatter 1 60 id
                  draw root (elementUnder svgOnly ignore node)
                  let circle = (all (wide container) "circle").[7]
                  let x, y = float (attribute circle "cx"), float (attribute circle "cy")
                  pointer circle "click" 0.0 0.0
                  let selected = SelectionStore.get "dense"
                  Expect.isTrue selected.IsSome "the `<svg>` selects"
                  SelectionStore.clear "dense"

                  draw root (elementUnder (MarkSurfacePolicy.CanvasAbove 10) ignore node)
                  let sx, sy = onScreen page x y
                  pointer (one container drawing) "click" sx sy
                  Expect.equal (SelectionStore.get "dense") selected "and so does the canvas"
                  SelectionStore.clear "dense")

          testCase "the surface is painted again for a size, a density, a font and a theme, and for nothing else"
          <| fun () ->
              onPage true (fun page container root ->
                  draw root (elementUnder (MarkSurfacePolicy.CanvasAbove 10) ignore (scatter 1 60 id))
                  let canvas = one container drawing
                  let count () : int = page?cleared
                  Expect.equal (count ()) 1 "painted once"
                  Expect.equal (int canvas?width, int canvas?height) (1280, 800) "at the box's size"

                  page?resize (640, 400)
                  Expect.equal (count ()) 2 "a new size"
                  page?density 2
                  Expect.equal (count ()) 3 "a new density"
                  Expect.equal (int canvas?width, int canvas?height) (1280, 800) "two pixels to each"
                  page?density 3
                  Expect.equal (count ()) 4 "and the next, from a query asked again"
                  page?fonts?dispatchEvent (emitJsExpr () "new window.Event('loadingdone')")
                  Expect.equal (count ()) 5 "a font"

                  page?theme ()
                  page?theme ()
                  Expect.equal (int page?frames?size) 1 "many changes, one frame"
                  page?runFrames ()
                  Expect.equal (count ()) 5 "a change that moved no colour paints nothing"

                  let sheet =
                      emitJsExpr
                          ()
                          "(() => { const s = document.createElement('style'); s.textContent = '.fuaran-drawing-circle { fill: rgb(1, 2, 3); }'; document.head.appendChild(s); return s; })()"

                  page?theme ()
                  page?runFrames ()
                  sheet?remove ()
                  Expect.equal (count ()) 6 "one that did paints once"

                  draw root (elementUnder (MarkSurfacePolicy.CanvasAbove 10) ignore (scatter 1 60 id))
                  Expect.isTrue (obj.ReferenceEquals(one container drawing, canvas)) "a redraw keeps the canvas")

          testCase "a redraw, new data and an unmount leave nothing held"
          <| fun () ->
              onPage true (fun page container root ->
                  let held () : int = page?held ()
                  let before = held ()
                  let over = MarkSurfacePolicy.CanvasAbove 10
                  let node = scatter 1 60 id
                  draw root (elementUnder over ignore node)
                  let one' = held ()
                  Expect.isGreaterThan one' (before + 5) "a mounted chart listens"

                  draw root (elementUnder over ignore node)
                  Expect.equal (held ()) one' "the same chart again"

                  for seed in 2..5 do
                      draw root (elementUnder over ignore (scatter seed 60 id))

                  Expect.equal (held ()) one' "new data, four times"

                  page?theme ()
                  Expect.equal (int page?frames?size) 1 "a frame is waiting"
                  draw root (elementUnder svgOnly ignore node)
                  Expect.isTrue (isNull (one container "canvas")) "the policy turned it off"
                  Expect.equal (int page?frames?size) 0 "the frame went with it"

                  draw root (elementUnder over ignore node)
                  page?theme ()

                  draw root (Render.renderWithSources BindingResolver.empty ignore (Fuaran.divider "gone"))

                  Expect.equal (held ()) before "nothing outlives the chart") ]
#endif
