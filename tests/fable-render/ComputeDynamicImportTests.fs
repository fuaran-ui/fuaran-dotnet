module FableRender.ComputeDynamicImportTests

// ============================================================================
//  Phase 3359 (D110) — renderer compute-evaluator seam and browser dynamic
//  `import()` loader in `Fuaran.UI.Renderer.ComputeHost`.
//
//  Proves on the Fable JS pipeline:
//   1. Compiled `BindingResolver.js`, `PreparedSources.js`, `GridModel.js`,
//      `GridExport.js`, and `ComputeHost.js` emit zero top-level static
//      `import` statements referencing `DataFrame.fs.js`, `Incremental*`,
//      `Regression`, `LinearAlgebra`, `QueryEvaluator.js`, or `QueryRefine.js`,
//      while `ComputeHost.js` carries a dynamic `import(...)` targeting
//      `QueryEvaluator.js`.
//   2. Mounting a non-compute tree (including a sorted DataGrid over static
//      rows) never triggers the compute evaluator loader and emits zero
//      `RenderFailureTelemetry`.
//   3. Pre-registering a synchronous evaluator (`ComputeHost.register`) or
//      binding a per-`BindingSources` override (`BindingResolver.withComputeEvaluator`)
//      resolves `Binding.Transform` and `Binding.Expr` synchronously on frame 1
//      without triggering the dynamic loader (including under
//      `Render.renderStateReactive`).
//   4. Mounting a tree containing `Binding.Transform` (rows + scalar) and
//      `Binding.Expr` with no pre-registered evaluator triggers the memoised
//      dynamic loader once, renders a clean pending state with zero
//      `RenderFailureTelemetry`, installs the resolved evaluator, and
//      re-renders all waiting nodes to the exact synchronous reference DOM.
//   5. Real un-mocked dynamic `import()` (`importValueDynamic QueryEvaluator.bundle`)
//      resolves both `Binding.Transform` and `Binding.Expr` end to end under
//      Node ESM with zero telemetry failures.
//   6. `ComputeHost.preload ()` deduplicates concurrent warmup calls, and a
//      transient import rejection clears the memoised pending slot so a later
//      retry succeeds.
// ============================================================================

#if FABLE_COMPILER
open Fable.Core
open Fable.Core.JsInterop
open Fuaran.Core
open Fuaran.Compute
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open Fuaran.UI.Telemetry.Abstractions
open FableRender.Dom
open FableRender.Expecto

type private Msg = NoOp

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

[<Emit("$0.textContent || ''")>]
let private textContentOf (el: obj) : string = jsNative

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

let private decodeEmbedded (wire: string) : Table =
    match ColumnCodec.decode wire with
    | Ok(DataSource.Embedded t) -> t
    | other -> failwithf "fixture decode failed: %A" other

let private salesTable: Table =
    decodeEmbedded
        """{"columns":{"region":{"validity":[true,true,true],"values":["North","South","North"]},"revenue":{"validity":[true,true,true],"values":[120,85,180]}},"schema":[{"name":"region","type":"string"},{"name":"revenue","type":"float"}]}"""

let private computeTree () : Node<Msg> =
    let grid: Node<Msg> =
        { Fuaran.text "grid-rows" "" with
            Kind =
                NodeKind.DataGrid
                    { Defaults.dataGrid<Msg> with
                        Columns =
                            [ { Defaults.columnErased<Msg> with
                                  Label = "Region"
                                  Field = Some "region" }
                              { Defaults.columnErased<Msg> with
                                  Label = "Total"
                                  Field = Some "totalRevenue"
                                  Kind = CellKindErased.Numeric } ]
                        Source =
                            Binding.Transform(
                                TransformSource.Data(DataSource.Embedded salesTable),
                                [ GroupBy(
                                      [ "region" ],
                                      [ { Name = "totalRevenue"
                                          Fn = Sum
                                          Of = "revenue"
                                          Weight = None } ]
                                  )
                                  Sort [ Slot.Lit "region", Asc ] ],
                                None
                            ) }
            State =
                Some
                    { Defaults.stateBehaviour<Msg> with
                        OnLoading = Some(Fuaran.text "grid-pending" "Loading table...") } }

    let exprMetric: Node<Msg> =
        Fuaran.metric
            "expr-kpi"
            { Defaults.metric with
                Label = TextSource.Literal "Computed KPI"
                Value = Binding.Expr(Binary(Mul, ColExpr.Lit(Cell.Float 12.5), ColExpr.Lit(Cell.Float 4.0)), None) }

    let scalarBadge: Node<Msg> =
        Fuaran.badge
            "transform-badge"
            { Defaults.badge with
                Label =
                    TextSource.Bound(
                        Binding.Transform(
                            TransformSource.Data(DataSource.Embedded salesTable),
                            [ GroupBy(
                                  [],
                                  [ { Name = "grandTotal"
                                      Fn = Sum
                                      Of = "revenue"
                                      Weight = None } ]
                              ) ],
                            None
                        )
                    ) }

    Fuaran.box
        "compute-root"
        { Defaults.box<Msg> with
            Children = [ grid; exprMetric; scalarBadge ] }

let private nonComputeTree () : Node<Msg> =
    let rows: Row list =
        [ Map.ofList [ "name", box "Beta"; "value", box 2.0 ]
          Map.ofList [ "name", box "alpha"; "value", box 1.0 ] ]

    let sortedGrid: Node<Msg> =
        { Fuaran.text "plain-grid" "" with
            Kind =
                NodeKind.DataGrid
                    { Defaults.dataGrid<Msg> with
                        SortStateKey = Some "plainSort"
                        Columns =
                            [ { Defaults.columnErased<Msg> with
                                  Label = "Name"
                                  Field = Some "name" } ]
                        Source = Binding.Static(Some(Seq.ofList rows)) } }

    Fuaran.box
        "plain-root"
        { Defaults.box<Msg> with
            Children =
                [ Fuaran.heading
                      "plain-heading"
                      { Defaults.heading with
                          Text = TextSource.Literal "Static Dashboard" }
                  Fuaran.metric
                      "plain-metric"
                      { Defaults.metric with
                          Label = TextSource.Literal "Count"
                          Value = Binding.Static(Some 42.0) }
                  sortedGrid ] }

let staticTests =
    testList
        "Phase 3359 — compute-evaluator static JS boundary and synchronous overrides"
        [ testCase "compiled Renderer.Core and ComputeHost JS carry zero static evaluator imports" (fun () ->
              let testDir = pathDirname (fileURLToPath (currentModuleUrl ()))

              let forbiddenStaticPattern =
                  """^\s*import\s+[^\n]*?(?:DataFrame\.fs\.js|Incremental|Regression|LinearAlgebra|QueryEvaluator\.js|QueryRefine\.js)"""

              for target in
                  [ "BindingResolver.js"
                    "PreparedSources.js"
                    "GridModel.js"
                    "GridExport.js"
                    "GridEdit.js"
                    "ComputeHost.js" ] do
                  let found = findCompiledFiles testDir target
                  Expect.isTrue (found.Length >= 1) (sprintf "located compiled %s" target)

                  for jsPath in found do
                      let src = readFileSync (jsPath, "utf8")

                      Expect.isFalse
                          (regexTest forbiddenStaticPattern src)
                          (sprintf
                              "%s must emit zero static imports of DataFrame/QueryEvaluator/Regression/LinearAlgebra"
                              jsPath)

                      if target = "GridEdit.js" then
                          Expect.isFalse
                              (regexTest """^\s*import\s+[^\n]*?\bColumnOps_apply\b""" src)
                              (sprintf "%s must not import ColumnOps_apply (pulls DataFrame.evalPipeline)" jsPath)

              let computeHostFiles = findCompiledFiles testDir "ComputeHost.js"
              Expect.isTrue (computeHostFiles.Length >= 1) "located ComputeHost.js"

              for jsPath in computeHostFiles do
                  let src = readFileSync (jsPath, "utf8")

                  Expect.isTrue
                      (regexTest """import\([^)]*QueryEvaluator\.js['"]\)""" src)
                      (sprintf "%s must dynamically import QueryEvaluator.js" jsPath))

          testCase
              "non-compute tree renders synchronously without invoking compute loader or emitting telemetry"
              (fun () ->
                  let mutable loads = 0

                  ComputeHost.setLoaderForTest (fun () ->
                      loads <- loads + 1
                      rejectedError "non-compute tree must never load compute evaluator")

                  let container = newContainer ()
                  let root = createRoot container
                  let sink, events = makeTelemetryRecorder ()

                  try
                      let sources =
                          { BindingSources.empty with
                              State =
                                  Map.ofList [ "plainSort", box (JObj [ "column", JInt 0; "direction", JStr "asc" ]) ] }

                      let tree = nonComputeTree ()

                      let ctx =
                          { Render.RenderContext.create sources ignore tree with
                              TelemetrySink = Some sink }

                      flushSync (fun () -> rootRender root (Render.render ctx tree))

                      Expect.equal loads 0 "non-compute tree never triggered compute loader"
                      Expect.equal events.Count 0 "zero RenderFailureTelemetry on non-compute render"
                      let text = textContentOf container
                      Expect.isTrue (text.Contains "Static Dashboard") "heading rendered"
                      Expect.isTrue (text.Contains "alpha") "sorted static grid rendered"
                  finally
                      flushSync (fun () -> rootUnmount root)
                      removeContainer container
                      ComputeHost.resetForTest ())

          testCase
              "ComputeHost.register and BindingResolver.withComputeEvaluator resolve Transform and Expr on frame 1"
              (fun () ->
                  let mutable loads = 0

                  ComputeHost.setLoaderForTest (fun () ->
                      loads <- loads + 1
                      rejectedError "pre-registered evaluator must not invoke dynamic loader")

                  let refEval = ComputeHost.ofBundle QueryEvaluator.bundle
                  let container = newContainer ()
                  let root = createRoot container
                  let sink, events = makeTelemetryRecorder ()

                  try
                      // 1. Per-BindingSources override (process default still None):
                      let overriddenSources =
                          BindingSources.empty |> BindingResolver.withComputeEvaluator refEval

                      let tree = computeTree ()

                      flushSync (fun () ->
                          rootRender
                              root
                              (Render.renderStateReactiveWith
                                  (fun ctx -> { ctx with TelemetrySink = Some sink })
                                  overriddenSources
                                  ignore
                                  tree))

                      Expect.equal loads 0 "per-sources evaluator never invoked dynamic loader"
                      Expect.equal events.Count 0 "zero telemetry failures with per-sources evaluator"
                      let html = textContentOf container
                      Expect.isTrue (html.Contains "300") "Transform rows aggregated North=300 on frame 1"
                      Expect.isTrue (html.Contains "50") "Expr 12.5 * 4 = 50 on frame 1"
                      Expect.isTrue (html.Contains "385") "Transform scalar grandTotal = 385 on frame 1"

                      // 2. Process-default synchronous registration:
                      ComputeHost.register refEval

                      let ctx =
                          { Render.RenderContext.create BindingSources.empty ignore tree with
                              TelemetrySink = Some sink }

                      flushSync (fun () -> rootRender root (Render.render ctx tree))
                      Expect.equal loads 0 "registered evaluator never invoked dynamic loader"
                      Expect.equal events.Count 0 "zero telemetry failures with registered evaluator"
                  finally
                      flushSync (fun () -> rootUnmount root)
                      removeContainer container
                      ComputeHost.resetForTest ()) ]

let runAsyncTests () : JS.Promise<Verdict> =
    let cases: (string * (unit -> JS.Promise<unit>)) array =
        [| "deferred dynamic import resolves Transform and Expr with zero telemetry failures and matches reference DOM",
           (fun () ->
               let deferred = createDeferred<BindingResolver.IComputeEvaluator> ()
               let mutable loads = 0
               let sink, events = makeTelemetryRecorder ()
               let tree = computeTree ()

               // Capture reference synchronous DOM first for exact parity comparison:
               let refContainer = newContainer ()
               let refRoot = createRoot refContainer
               let refEval = ComputeHost.ofBundle QueryEvaluator.bundle
               ComputeHost.register refEval
               let refCtx = Render.RenderContext.create BindingSources.empty ignore tree
               flushSync (fun () -> rootRender refRoot (Render.render refCtx tree))
               let expectedHtml = innerHtmlOf refContainer
               flushSync (fun () -> rootUnmount refRoot)
               removeContainer refContainer

               // Now reset to cold state with a deferred spy loader:
               ComputeHost.setLoaderForTest (fun () ->
                   loads <- loads + 1
                   deferred.promise)

               let container = newContainer ()
               let root = createRoot container

               tryFinallyAsync
                   (fun () ->
                       let ctx =
                           { Render.RenderContext.create BindingSources.empty ignore tree with
                               TelemetrySink = Some sink }

                       flushSync (fun () -> rootRender root (Render.render ctx tree))

                       pThen (tick ()) (fun () ->
                           // While pending: loaded once across all 3 compute nodes, clean pending state, ZERO telemetry!
                           Expect.equal loads 1 "dynamic import triggered exactly once across multiple compute nodes"
                           Expect.equal events.Count 0 "zero RenderFailureTelemetry while dynamic import is pending"

                           Expect.equal
                               (countSelector container "[data-fuaran-render-failed]")
                               0
                               "no render-failed fallback while pending"

                           let pendingText = textContentOf container

                           Expect.isTrue
                               (pendingText.Contains "Loading table...")
                               "DataGrid OnLoading slot rendered while pending"

                           // Resolve the dynamic import with the real reference evaluator:
                           deferred.resolve refEval

                           pThen (tick ()) (fun () ->
                               Expect.equal loads 1 "no duplicate dynamic import after resolution"
                               Expect.equal events.Count 0 "zero RenderFailureTelemetry after resolution"

                               Expect.equal
                                   (innerHtmlOf container)
                                   expectedHtml
                                   "re-rendered DOM matches synchronous reference HTML byte-for-byte"

                               pUnit ())))
                   (fun () ->
                       flushSync (fun () -> rootUnmount root)
                       removeContainer container
                       ComputeHost.resetForTest ()))

           "real un-mocked dynamic importValueDynamic QueryEvaluator.bundle resolves Transform and Expr end to end",
           (fun () ->
               ComputeHost.resetForTest ()
               let container = newContainer ()
               let root = createRoot container
               let sink, events = makeTelemetryRecorder ()
               let tree = computeTree ()

               tryFinallyAsync
                   (fun () ->
                       let ctx =
                           { Render.RenderContext.create BindingSources.empty ignore tree with
                               TelemetrySink = Some sink }

                       flushSync (fun () -> rootRender root (Render.render ctx tree))

                       pThen (tick ()) (fun () ->
                           pThen (tick ()) (fun () ->
                               Expect.isTrue (ComputeHost.isReady ()) "real dynamic import installed the evaluator"
                               Expect.equal events.Count 0 "zero RenderFailureTelemetry across real dynamic import"
                               let text = textContentOf container
                               Expect.isTrue (text.Contains "North") "real dynamic import evaluated Transform rows"
                               Expect.isTrue (text.Contains "300") "real dynamic import evaluated grouped Sum=300"
                               Expect.isTrue (text.Contains "50") "real dynamic import evaluated Expr 12.5*4=50"

                               Expect.isTrue
                                   (text.Contains "385")
                                   "real dynamic import evaluated scalar Transform=385"

                               pUnit ())))
                   (fun () ->
                       flushSync (fun () -> rootUnmount root)
                       removeContainer container
                       ComputeHost.resetForTest ()))

           "ComputeHost.preload deduplicates concurrent calls and retries cleanly after transient rejection",
           (fun () ->
               let mutable attempt = 0
               let deferred2 = createDeferred<BindingResolver.IComputeEvaluator> ()
               let refEval = ComputeHost.ofBundle QueryEvaluator.bundle

               ComputeHost.setLoaderForTest (fun () ->
                   attempt <- attempt + 1

                   if attempt = 1 then
                       rejectedError "transient network hiccup"
                   else
                       deferred2.promise)

               tryFinallyAsync
                   (fun () ->
                       let p1 = ComputeHost.preload ()

                       pThen (pRejected p1) (fun wasRejected ->
                           Expect.isTrue wasRejected "first preload surfaced rejection"
                           Expect.equal attempt 1 "first attempt ran once"
                           Expect.isFalse (ComputeHost.isReady ()) "evaluator not marked ready after rejection"

                           // Concurrent retries share one in-flight promise:
                           let p2 = ComputeHost.preload ()
                           let p3 = ComputeHost.preload ()
                           Expect.equal attempt 2 "concurrent preload calls deduplicated to one loader call"
                           deferred2.resolve refEval

                           pThen p2 (fun () ->
                               pThen p3 (fun () ->
                                   Expect.isTrue (ComputeHost.isReady ()) "evaluator installed after retry"
                                   // Subsequent preload resolves immediately with no extra loader call:
                                   pThen (ComputeHost.preload ()) (fun () ->
                                       Expect.equal attempt 2 "preload after ready performs no extra import"
                                       pUnit ())))))
                   (fun () -> ComputeHost.resetForTest ())) |]

    runAsyncCasesJs cases
#endif
