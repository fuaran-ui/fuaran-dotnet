module FableRender.ChartDynamicImportTests

// ============================================================================
//  Phase 3357 (D114) — browser dynamic `import()` of first-party chart
//  lowering, canvas painter, and exploration overlay in `Fuaran.UI.Renderer`.
//
//  Proves on the Fable JS pipeline:
//   1. Compiled `Render.Primitives.js`, `Render.Memo.js`, `Render.Controls.js`,
//      `Render.Layout.js`, `Render.Document.js`, `Render.DataViz.js`,
//      `Render.js`, and `ChartHost.js` emit zero top-level static `import`
//      statements referencing `Charts.js`, `ChartExploration.js`,
//      `ChartGeometry.js`, `DrawingCanvas.js`, `ChartExplorationControl.js`,
//      or `Render.ChartBundle.js`, while `ChartHost.js` carries a dynamic
//      `import(...)` targeting `Render.ChartBundle.js`.
//   2. Mounting a chart-free tree (including `Text`, `DataGrid`, `Drawing`,
//      and `Render.renderWithTheme`) never invokes the chart loader and emits
//      zero `RenderFailureTelemetry`.
//   3. Pre-registering `ChartHost.register (ChartHost.ofBundle ChartBundle.bundle)`
//      renders `Chart` and `Sparkline` synchronously on frame 1 with zero
//      loader calls and zero `.fuaran-chart-loading` shells, and wires
//      `Render.chartPointClick`.
//   4. Mounting a tree containing both a `Chart` and a `Sparkline` with a cold
//      `ChartHost` triggers the memoised dynamic loader ONCE, renders
//      deterministic pending shells (`.fuaran-chart.fuaran-chart-loading` with
//      `role="status"` and `aria-busy="true"`, and `.fuaran-sparkline` with
//      `aria-busy="true"`) with zero `RenderFailureTelemetry`, and re-renders
//      both containers on resolution to the exact synchronous reference SVG.
//   5. Real un-mocked dynamic `import()` (`importValueDynamic ChartBundle.bundle`)
//      resolves end to end under Node ESM and applies theme chart colours
//      installed via `Render.renderWithTheme` BEFORE the chart loaded.
//   6. `ChartHost.preload ()` deduplicates concurrent calls and retries
//      cleanly after a transient import rejection.
//   7. `SubtreeMemo = true` never caches a pending chart shell: after the
//      dynamic import resolves, a subsequent memoised render produces the full
//      lowered `<svg>` with zero loading shell.
// ============================================================================

#nowarn "44" // `Action.Dispatch` is in-process only, used for point-click test

#if FABLE_COMPILER
open Fable.Core
open Fable.Core.JsInterop
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open Fuaran.UI.Telemetry.Abstractions
open FableRender.Dom
open FableRender.Expecto

type private Msg =
    | NoOp
    | Picked of string

type private Deferred<'T> =
    { promise: JS.Promise<'T>
      resolve: 'T -> unit
      reject: obj -> unit }

[<Import("readFileSync", "node:fs")>]
let private readFileSync (path: string, encoding: string) : string = jsNative

[<Import("readdirSync", "node:fs")>]
let private readdirSync (path: string, options: obj) : obj array = jsNative

[<Import("dirname", "node:path")>]
let private pathDirname (p: string) : string = jsNative

[<Import("join", "node:path")>]
let private pathJoin (a: string, b: string) : string = jsNative

[<Import("fileURLToPath", "node:url")>]
let private fileURLToPath (u: string) : string = jsNative

[<Emit("import.meta.url")>]
let private currentModuleUrl () : string = jsNative

[<Emit("$0.innerHTML")>]
let private innerHtmlOf (el: obj) : string = jsNative

[<Emit("$0.querySelectorAll($1).length")>]
let private countSelector (el: obj) (selector: string) : int = jsNative

[<Emit("""(async () => {
  await Promise.resolve();
  await Promise.resolve();
  await new Promise(r => setTimeout(r, 0));
  await new Promise(r => setTimeout(r, 0));
})()""")>]
let private tickTimers () : JS.Promise<unit> = jsNative

[<Emit("""(() => {
  let resolveFn, rejectFn;
  const promise = new Promise((res, rej) => { resolveFn = res; rejectFn = rej; });
  return { promise, resolve: resolveFn, reject: rejectFn };
})()""")>]
let private createDeferred<'T> () : Deferred<'T> = jsNative

[<Emit("Promise.reject(new Error($0))")>]
let private rejectedError (msg: string) : JS.Promise<'T> = jsNative

[<Emit("""new RegExp($0, 'm').test($1)""")>]
let private regexTest (pattern: string) (text: string) : bool = jsNative

[<Emit("""(async () => {
  let tests = 0;
  let failed = 0;
  for (const item of $0) {
    const [name, fn] = item;
    tests++;
    try {
      await fn();
      console.log('PASS ' + name);
    } catch (e) {
      failed++;
      const msg = e && e.message ? e.message : String(e);
      console.log('FAIL ' + name + ' -- ' + msg);
    }
  }
  return { Tests: tests, Failed: failed };
})()""")>]
let private runAsyncCasesJs (cases: (string * (unit -> JS.Promise<unit>)) array) : JS.Promise<Verdict> = jsNative

[<Emit("$0.then($1)")>]
let private pThen (p: JS.Promise<'a>) (f: 'a -> JS.Promise<'b>) : JS.Promise<'b> = jsNative

[<Emit("$0.then(() => false, () => true)")>]
let private pRejected (p: JS.Promise<'a>) : JS.Promise<bool> = jsNative

[<Emit("Promise.resolve()")>]
let private pUnit () : JS.Promise<unit> = jsNative

let private tick () : JS.Promise<unit> =
    pThen (tickTimers ()) (fun () ->
        flushSync (fun () -> ())
        pUnit ())

[<Emit("""(async () => {
  try {
    return await $0();
  } finally {
    $1();
  }
})()""")>]
let private tryFinallyAsync (work: unit -> JS.Promise<'T>) (cleanup: unit -> unit) : JS.Promise<'T> = jsNative

let private findCompiledFiles (rootDir: string) (fileName: string) : string list =
    let rec walk (dir: string) =
        let entries = readdirSync (dir, createObj [ "withFileTypes" ==> true ])

        [ for entry in entries do
              let name: string = entry?name
              let full = pathJoin (dir, name)

              if entry?isDirectory () then
                  yield! walk full
              elif name = fileName then
                  yield full ]

    walk rootDir

let private makeTelemetryRecorder () =
    let events = ResizeArray<RenderFailureTelemetry>()

    let sink =
        { new IFuaranTelemetrySink with
            member _.RecordRenderFailure(ev) = events.Add ev
            member _.RecordCacheStat(_) = ()
            member _.RecordDeny(_) = ()
            member _.RecordOpApply(_) = ()
            member _.RecordProviderCall(_) = ()
            member _.RecordValidateOutcome(_) = () }

    sink, events

let private sampleRows: Row list =
    [ Map.ofList [ "region", box "North"; "sales", box 120.0 ]
      Map.ofList [ "region", box "South"; "sales", box 85.0 ]
      Map.ofList [ "region", box "West"; "sales", box 64.0 ] ]

let private sampleChartNode (id: string) : Node<Msg> =
    Fuaran.chart
        id
        { Defaults.chart<Msg> with
            Kind = ChartKind.Bar
            Title = Some(TextSource.Literal "Regional sales")
            XField = "region"
            YFields = [ "sales" ]
            Source = Binding.Static(Some(Seq.ofList sampleRows)) }

let private sampleSparklineNode (id: string) : Node<Msg> =
    Fuaran.sparkline
        id
        { Defaults.sparkline with
            Source = Binding.Static(Some [ 12.0; 18.0; 15.0; 24.0; 21.0 ]) }

let private chartAndSparklineTree () : Node<Msg> =
    Fuaran.box
        "viz-root"
        { Defaults.box<Msg> with
            Children = [ sampleChartNode "sales-bar"; sampleSparklineNode "sales-spark" ] }

let private chartFreeTree () : Node<Msg> =
    let drawing: Node<Msg> =
        Fuaran.drawing
            "plain-drawing"
            { MinX = 0.0
              MinY = 0.0
              Width = 100.0
              Height = 40.0 }
            [ Shape.Rectangle(0.0, 0.0, 100.0, 40.0, None, Defaults.drawStyle) ]

    let table: Node<Msg> =
        Fuaran.table
            "plain-table"
            { Defaults.table<Msg> with
                Headers = [ TextSource.Literal "Region" ]
                Rows = [ [ TextSource.Literal "North" ] ] }

    Fuaran.box
        "chart-free-root"
        { Defaults.box<Msg> with
            Children = [ Fuaran.text "hello" "No charts here"; table; drawing ] }

let private customPalette =
    [ "#d9480f"
      "#1971c2"
      "#2f9e44"
      "#ae3ec9"
      "#c27c0e"
      "#4263eb"
      "#c2255c"
      "#0b8ba3" ]

let private customTheme: Theme =
    { Defaults.theme with
        Charts =
            { Defaults.charts with
                Series = customPalette |> List.map ColorVar.Hex } }

let private mountWithContext (ctx: Render.RenderContext<Msg>) (tree: Node<Msg>) =
    let container = newContainer ()
    let root = createRoot container
    flushSync (fun () -> rootRender root (Render.render ctx tree))
    container, root

let private unmount (container: obj, root: obj) =
    flushSync (fun () -> rootUnmount root)
    removeContainer container

let staticTests: Test =
    testList
        "Phase 3357 — first-party chart dynamic-import static checks"
        [ testCase
              "compiled Render*.js (excluding Render.ChartBundle.js) and ChartHost.js carry zero static chart/canvas imports"
              (fun () ->
                  let testDir = pathDirname (fileURLToPath (currentModuleUrl ()))

                  let forbiddenStatic =
                      """^\s*import\b[^;\n]*(?:Charts\.js|ChartExploration\.js|ChartGeometry\.js|DrawingCanvas\.js|ChartExplorationControl\.js|Render\.ChartBundle\.js)"""

                  for fileName in
                      [ "Render.Primitives.js"
                        "Render.Memo.js"
                        "Render.Controls.js"
                        "Render.Layout.js"
                        "Render.Document.js"
                        "Render.DataViz.js"
                        "Render.js"
                        "ChartHost.js" ] do
                      let matches = findCompiledFiles testDir fileName
                      Expect.isTrue (matches.Length >= 1) (sprintf "located compiled %s" fileName)

                      for jsPath in matches do
                          let src = readFileSync (jsPath, "utf8")

                          Expect.isFalse
                              (regexTest forbiddenStatic src)
                              (sprintf
                                  "%s must not statically import Charts/DrawingCanvas/ChartExploration/Render.ChartBundle"
                                  fileName)

                  let chartHostFiles = findCompiledFiles testDir "ChartHost.js"
                  Expect.isTrue (chartHostFiles.Length >= 1) "located ChartHost.js"

                  for jsPath in chartHostFiles do
                      let src = readFileSync (jsPath, "utf8")

                      Expect.isTrue
                          (regexTest """import\s*\([^)]*Render\.ChartBundle\.js""" src)
                          "ChartHost.js must dynamically import Render.ChartBundle.js")

          testCase
              "chart-free render (including Drawing and renderWithTheme) triggers zero chart loads and zero telemetry"
              (fun () ->
                  let mutable loaderCalls = 0
                  let sink, events = makeTelemetryRecorder ()

                  ChartHost.setLoaderForTest (fun () ->
                      loaderCalls <- loaderCalls + 1
                      (createDeferred<ChartHost.ChartRenderer> ()).promise)

                  let tree = chartFreeTree ()

                  let ctx =
                      { Render.RenderContext.create BindingResolver.empty ignore tree with
                          TelemetrySink = Some sink }

                  let container = newContainer ()
                  let root = createRoot container

                  try
                      flushSync (fun () -> rootRender root (Render.render ctx tree))
                      Expect.equal loaderCalls 0 "chart-free tree must not invoke chart loader"
                      Expect.equal events.Count 0 "chart-free tree must emit zero telemetry"

                      Expect.isTrue
                          (countSelector container "svg.fuaran-drawing" >= 1)
                          "plain Drawing renders synchronously"

                      // Theme installation via renderWithTheme also never triggers chart bundle loading.
                      flushSync (fun () ->
                          rootRender root (Render.renderWithTheme customTheme BindingResolver.empty ignore tree))

                      Expect.equal loaderCalls 0 "renderWithTheme on chart-free tree must not invoke chart loader"
                  finally
                      flushSync (fun () -> rootUnmount root)
                      removeContainer container
                      ChartContract.installChartStyleFromTheme Defaults.theme |> ignore
                      ChartHost.resetForTest ())

          testCase
              "ChartHost.register renders Chart and Sparkline synchronously on frame 1 and wires chartPointClick"
              (fun () ->
                  let mutable loaderCalls = 0

                  ChartHost.setLoaderForTest (fun () ->
                      loaderCalls <- loaderCalls + 1
                      (createDeferred<ChartHost.ChartRenderer> ()).promise)

                  ChartHost.register (ChartHost.ofBundle ChartBundle.bundle)

                  let tree = chartAndSparklineTree ()
                  let ctx = Render.RenderContext.create BindingResolver.empty ignore tree
                  let mounted = mountWithContext ctx tree

                  try
                      let container, _ = mounted
                      Expect.equal loaderCalls 0 "pre-registered ChartHost never triggers dynamic loader"

                      Expect.equal
                          (countSelector container ".fuaran-chart-loading")
                          0
                          "no pending chart shell on frame 1"

                      Expect.equal (countSelector container "[aria-busy='true']") 0 "no aria-busy shell on frame 1"

                      Expect.isTrue
                          (countSelector container "svg.fuaran-drawing" >= 2)
                          "Chart and Sparkline both render SVG on frame 1"

                      let mutable picked: string option = None

                      let spec: ChartSpec<Msg> =
                          { Defaults.chart<Msg> with
                              Kind = ChartKind.Bar
                              XField = "region"
                              YFields = [ "sales" ]
                              OnPointClick = Some(fun row -> Action.Dispatch(Picked(string row["region"]))) }

                      Render.chartPointClick
                          (function
                          | Action.Dispatch(Picked r) -> picked <- Some r
                          | _ -> ())
                          "sales-bar"
                          spec
                          sampleRows
                          "sales|South"

                      Expect.equal
                          picked
                          (Some "South")
                          "Render.chartPointClick resolves mark id when ChartHost is registered"
                  finally
                      unmount mounted
                      ChartHost.resetForTest ()) ]

let runAsyncTests () : JS.Promise<Verdict> =
    runAsyncCasesJs
        [| "cold Chart and Sparkline share one dynamic import, show deterministic shells, and match sync SVG on resolve",
           (fun () ->
               // Capture synchronous reference HTML first.
               let tree = chartAndSparklineTree ()
               let refCtx = Render.RenderContext.create BindingResolver.empty ignore tree
               ChartHost.register (ChartHost.ofBundle ChartBundle.bundle)
               let refMounted = mountWithContext refCtx tree
               let expectedHtml = innerHtmlOf (fst refMounted)
               unmount refMounted

               let mutable loaderCalls = 0
               let deferred = createDeferred<ChartHost.ChartRenderer> ()
               let sink, events = makeTelemetryRecorder ()

               ChartHost.setLoaderForTest (fun () ->
                   loaderCalls <- loaderCalls + 1
                   deferred.promise)

               let ctx =
                   { Render.RenderContext.create BindingResolver.empty ignore tree with
                       TelemetrySink = Some sink }

               let mounted = mountWithContext ctx tree

               tryFinallyAsync
                   (fun () ->
                       let container, _ = mounted
                       Expect.equal loaderCalls 1 "Chart and Sparkline share a single memoised dynamic import"
                       Expect.equal events.Count 0 "pending chart/sparkline must emit zero RenderFailureTelemetry"

                       Expect.equal
                           (countSelector
                               container
                               ".fuaran-chart.fuaran-chart-loading[role='status'][aria-busy='true']")
                           1
                           "pending Chart renders deterministic .fuaran-chart-loading shell"

                       Expect.equal
                           (countSelector container ".fuaran-sparkline[role='status'][aria-busy='true']")
                           1
                           "pending Sparkline renders deterministic .fuaran-sparkline aria-busy shell"

                       deferred.resolve (ChartHost.ofBundle ChartBundle.bundle)

                       pThen (tick ()) (fun () ->
                           Expect.equal loaderCalls 1 "resolution does not re-trigger loader"
                           Expect.equal events.Count 0 "resolved render emits zero RenderFailureTelemetry"

                           Expect.equal
                               (countSelector container ".fuaran-chart-loading")
                               0
                               "chart loading shell cleared"

                           Expect.equal
                               (countSelector container "[aria-busy='true']")
                               0
                               "all aria-busy shells cleared"

                           Expect.equal
                               (innerHtmlOf container)
                               expectedHtml
                               "resolved DOM matches synchronous reference HTML"

                           pUnit ()))
                   (fun () ->
                       unmount mounted
                       ChartHost.resetForTest ()))

           "real un-mocked dynamic import resolves Chart + Sparkline and applies pre-installed theme colours",
           (fun () ->
               ChartHost.resetForTest ()
               ChartContract.installChartStyleFromTheme Defaults.theme |> ignore
               let sink, events = makeTelemetryRecorder ()
               let tree = chartAndSparklineTree ()
               let container = newContainer ()
               let root = createRoot container

               tryFinallyAsync
                   (fun () ->
                       // Install theme BEFORE the dynamic chart chunk resolves.
                       flushSync (fun () ->
                           rootRender root (Render.renderWithTheme customTheme BindingResolver.empty ignore tree))

                       Expect.isFalse
                           (ChartHost.isReady ())
                           "ChartHost starts cold before real dynamic import resolves"

                       Expect.equal
                           (countSelector container ".fuaran-chart-loading")
                           1
                           "pending chart shell shown while real dynamic import is in flight"

                       pThen (ChartHost.preload ()) (fun () ->
                           pThen (tick ()) (fun () ->
                               let html = innerHtmlOf container
                               Expect.isTrue (ChartHost.isReady ()) "real dynamic import installed ChartHost"
                               Expect.equal events.Count 0 "zero telemetry failures on real dynamic import"

                               Expect.equal
                                   (countSelector container ".fuaran-chart-loading")
                                   0
                                   "pending shell replaced"

                               Expect.isTrue
                                   (countSelector container "svg.fuaran-drawing" >= 2)
                                   "Chart + Sparkline SVG rendered"

                               Expect.isTrue
                                   (html.Contains "#d9480f")
                                   "pre-installed custom theme colour forwarded into lowered chart"

                               pUnit ())))
                   (fun () ->
                       flushSync (fun () -> rootUnmount root)
                       removeContainer container
                       ChartContract.installChartStyleFromTheme Defaults.theme |> ignore
                       ChartHost.resetForTest ()))

           "ChartHost.preload deduplicates concurrent calls and retries cleanly after transient rejection",
           (fun () ->
               let mutable calls = 0
               let deferred = createDeferred<ChartHost.ChartRenderer> ()

               ChartHost.setLoaderForTest (fun () ->
                   calls <- calls + 1

                   if calls = 1 then
                       rejectedError "simulated transient network failure"
                   else
                       deferred.promise)

               tryFinallyAsync
                   (fun () ->
                       let first = ChartHost.preload ()

                       pThen (pRejected first) (fun didReject ->
                           Expect.isTrue didReject "first preload rejects on transient failure"
                           Expect.isFalse (ChartHost.isReady ()) "ChartHost not marked ready after rejection"
                           Expect.equal calls 1 "first attempt called loader once"

                           let p2 = ChartHost.preload ()
                           let p3 = ChartHost.preload ()
                           Expect.equal calls 2 "concurrent retry preloads deduplicate into one loader call"
                           deferred.resolve (ChartHost.ofBundle ChartBundle.bundle)

                           pThen p2 (fun () ->
                               pThen p3 (fun () ->
                                   Expect.isTrue (ChartHost.isReady ()) "ChartHost ready after retry resolves"

                                   pThen (ChartHost.preload ()) (fun () ->
                                       Expect.equal calls 2 "subsequent preload after ready is a memoised no-op"
                                       pUnit ())))))
                   (fun () -> ChartHost.resetForTest ()))

           "SubtreeMemo = true never caches pending chart shell and renders full SVG on post-load re-render",
           (fun () ->
               let deferred = createDeferred<ChartHost.ChartRenderer> ()
               let mutable calls = 0

               ChartHost.setLoaderForTest (fun () ->
                   calls <- calls + 1
                   deferred.promise)

               let tree =
                   Fuaran.box
                       "memo-chart-root"
                       { Defaults.box<Msg> with
                           Children = [ Fuaran.text "hdr" "Quarterly overview"; sampleChartNode "memo-bar" ] }

               let ctx =
                   { Render.RenderContext.create BindingResolver.empty ignore tree with
                       SubtreeMemo = true }

               let mounted = mountWithContext ctx tree

               tryFinallyAsync
                   (fun () ->
                       let container, root = mounted
                       Expect.equal calls 1 "cold memoised chart triggers loader once"

                       Expect.equal
                           (countSelector container ".fuaran-chart-loading")
                           1
                           "frame 1 renders pending shell"

                       deferred.resolve (ChartHost.ofBundle ChartBundle.bundle)

                       pThen (tick ()) (fun () ->
                           Expect.equal
                               (countSelector container ".fuaran-chart-loading")
                               0
                               "in-place update replaces shell"

                           Expect.isTrue
                               (countSelector container "svg.fuaran-drawing" >= 1)
                               "in-place update renders SVG"

                           // Trigger a parent re-render with the exact same SubtreeMemo = true context and tree.
                           // If SubtreeMemo had cached the pending wrapper, re-rendering would still hold a stale entry.
                           flushSync (fun () -> rootRender root (Render.render ctx tree))

                           Expect.equal
                               (countSelector container ".fuaran-chart-loading")
                               0
                               "memoised re-render has zero loading shells"

                           Expect.isTrue
                               (countSelector container "svg.fuaran-drawing" >= 1)
                               "memoised re-render retains full lowered SVG"

                           pUnit ()))
                   (fun () ->
                       unmount mounted
                       ChartHost.resetForTest ())) |]
#endif
