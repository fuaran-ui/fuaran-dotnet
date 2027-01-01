module FableRender.AgDynamicImportTests

// ============================================================================
//  Phase 3358 (D109) — independent dynamic import of `ag-grid-*` and
//  `ag-charts-*` in `AgGridAdapter` and `AgChartAdapter`.
//
//  Proves on the Fable JS pipeline:
//   1. Compiled `AgGridAdapter.js` and `AgChartAdapter.js` emit zero top-level
//      static `import` statements for `ag-grid-*` or `ag-charts-*`, and carry
//      the literal dynamic `import(...)` specifiers for their own pair only.
//   2. Wiring `AgAdapter.adapter` on a non-visualisation tree triggers neither
//      loader.
//   3. Mounting an accepted `DataGrid` triggers ONLY the grid loader (never
//      the chart loader), renders a deterministic `.fuaran-grid-loading` shell
//      while pending, registers `AllCommunityModule` once on resolution,
//      mounts `AgGridReact`, delivers `OnGridReady` then `OnVisReady`, and
//      reuses the cached module on subsequent mounts without flashing loading.
//   4. Mounting an accepted `Chart` triggers ONLY the chart loader (never the
//      grid loader), renders a deterministic `.fuaran-chart-loading` shell
//      while pending, calls `AgChartsCommunityModule.setup()` once on
//      resolution (for `Community`, and not for `Enterprise`), mounts
//      `AgCharts`, delivers `OnChartReady` then `OnVisReady`, and reuses the
//      cached module on subsequent mounts.
//   5. Declined `AgChartPlan` specs fall back synchronously to the first-party
//      chart lowering without invoking either loader; `StaticRows` tables and
//      `DataGrid` `OnLoading` state slots likewise trigger zero AG imports,
//      while `AgGridPlan` refusals evaluate synchronously before import.
//   6. `AgAdapter.preloadGrid` and `AgAdapter.preloadChart` independently warm
//      up and deduplicate concurrent calls, and a transient import failure
//      clears the pending promise so a later retry succeeds.
// ============================================================================

#if FABLE_COMPILER
open Fable.Core
open Fable.Core.JsInterop
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer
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

[<Emit("$0.querySelector($1)")>]
let private queryOne (el: obj) (selector: string) : obj = jsNative

[<Emit("$0 === null || $0 === undefined")>]
let private isNullish (x: obj) : bool = jsNative

[<Emit("$0.getAttribute($1)")>]
let private getAttr (el: obj) (name: string) : string = jsNative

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

[<Import("Component", "react")>]
let private reactComponentBase: obj = jsNative

[<Import("createElement", "react")>]
let private reactCreateElement: obj = jsNative

/// A mock `AgGridReact` component that renders `.mock-ag-grid` and fires
/// `props.onGridReady({ api })` once on mount during commit (`componentDidMount`).
[<Emit("""(class MockAgGridReact extends $0 {
  componentDidMount() {
    if (typeof this.props.onGridReady === 'function') {
      this.props.onGridReady({ api: $2 });
    }
  }
  render() {
    const rowCount = Array.isArray(this.props.rowData) ? this.props.rowData.length : 0;
    return $1('div', { className: 'mock-ag-grid', 'data-rows': String(rowCount) });
  }
})""")>]
let private makeMockAgGridComponent (componentBase: obj) (createElement: obj) (fakeApi: obj) : obj = jsNative

/// A mock `AgCharts` class component whose instance exposes `.chart` so React's
/// callback `ref` receives the component handle (matching `ag-charts-react`).
[<Emit("""(class MockAgCharts extends $0 {
  constructor(props) {
    super(props);
    this.chart = $2;
  }
  render() {
    return $1('div', { className: 'mock-ag-chart' });
  }
})""")>]
let private makeMockAgChartsComponent (componentBase: obj) (createElement: obj) (fakeChart: obj) : obj = jsNative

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

let private makeNode (id: string) (state: StateBehaviour<Msg> option) (kind: NodeKind<Msg>) : Node<Msg> =
    { Id = id
      Kind = kind
      State = state
      Style = None
      Accessibility = None
      Motion = Defaults.Motion.none
      Fallback = None
      ExtraAttributes = None
      KeptMembers = Fuaran.UI.HostPrelude.KeptMembers.empty
      Tooltip = None
      Visible = None }

let private sampleRows: Row list =
    [ Map.ofList [ "region", box "North"; "revenue", box 120.0 ]
      Map.ofList [ "region", box "South"; "revenue", box 85.0 ] ]

let private sampleRowsBinding: Binding<Row seq> =
    Binding.Static(Some(Seq.ofList sampleRows))

let private sampleGridTree (id: string) : Node<Msg> =
    makeNode
        id
        None
        (NodeKind.DataGrid
            { Defaults.dataGrid<Msg> with
                Source = sampleRowsBinding
                Columns =
                    [ { Defaults.columnErased<Msg> with
                          Label = "Region"
                          Field = Some "region" }
                      { Defaults.columnErased<Msg> with
                          Label = "Revenue"
                          Field = Some "revenue"
                          Kind = CellKindErased.Numeric } ] })

let private sampleBarChartTree (id: string) : Node<Msg> =
    Fuaran.chart
        id
        { Defaults.chart<Msg> with
            Kind = ChartKind.Bar
            Source = sampleRowsBinding
            XField = "region"
            YFields = [ "revenue" ] }

let private sampleHeatmapChartTree (id: string) : Node<Msg> =
    Fuaran.chart
        id
        { Defaults.chart<Msg> with
            Kind = ChartKind.Heatmap
            Source = sampleRowsBinding
            XField = "region"
            YFields = [ "revenue" ] }

let private sampleFanChartTree (id: string) : Node<Msg> =
    Fuaran.chart
        id
        { Defaults.chart<Msg> with
            Kind = ChartKind.Fan
            Source = sampleRowsBinding
            XField = "region"
            YFields = [ "revenue" ]
            Series2 = Some "revenue" }

let private mountWithAdapter
    (adapter: VisAdapter.IVisualisationAdapter<Msg>)
    (sources: BindingResolver.BindingSources)
    (tree: Node<Msg>)
    : obj * obj =
    let container = newContainer ()
    let root = createRoot container

    let ctx =
        { Render.RenderContext.create sources ignore tree with
            VisAdapter = adapter }

    flushSync (fun () -> rootRender root (Render.render ctx tree))
    container, root

let private unmountAndClean (container: obj, root: obj) : unit =
    flushSync (fun () -> rootUnmount root)
    removeContainer container

let private makeMockGridModule (fakeApi: obj) (registerCount: int ref) : AgGridAdapter.LoadedAgGrid =
    let allCommunity = createObj [ "moduleName" ==> "AllCommunityModule" ]

    let registry =
        createObj
            [ "registerModules"
              ==> (fun (mods: obj array) ->
                  Expect.equal mods.Length 1 "registerModules should receive one module array entry"
                  Expect.same mods[0] allCommunity "registerModules should register AllCommunityModule"
                  registerCount.Value <- registerCount.Value + 1) ]

    let comp = makeMockAgGridComponent reactComponentBase reactCreateElement fakeApi

    { AllCommunityModule = allCommunity
      ModuleRegistry = registry
      AgGridReact = comp }

let private makeMockChartModule (fakeChart: obj) (setupCount: int ref) : AgChartAdapter.LoadedAgChart =
    let communityMod =
        createObj [ "setup" ==> (fun () -> setupCount.Value <- setupCount.Value + 1) ]

    let comp = makeMockAgChartsComponent reactComponentBase reactCreateElement fakeChart

    { AgChartsCommunityModule = communityMod
      AgCharts = comp }

let staticTests =
    testList
        "Phase 3358 — compiled JS has zero static AG imports"
        [ testCase "AgGridAdapter.js and AgChartAdapter.js use dynamic import() only" (fun () ->
              let outputRoot = pathDirname (fileURLToPath (currentModuleUrl ()))
              let gridFiles = findCompiledFiles outputRoot "AgGridAdapter.js"
              let chartFiles = findCompiledFiles outputRoot "AgChartAdapter.js"

              Expect.equal gridFiles.Length 1 "expected one compiled AgGridAdapter.js in fable-render output"
              Expect.equal chartFiles.Length 1 "expected one compiled AgChartAdapter.js in fable-render output"

              let gridJs = readFileSync (gridFiles.Head, "utf8")
              let chartJs = readFileSync (chartFiles.Head, "utf8")

              let staticAgImport = """^\s*import\b[^;\n]*['"]ag-(?:grid|charts)-"""

              Expect.isFalse
                  (regexTest staticAgImport gridJs)
                  "AgGridAdapter.js must not emit a top-level static import of ag-grid-* or ag-charts-*"

              Expect.isFalse
                  (regexTest staticAgImport chartJs)
                  "AgChartAdapter.js must not emit a top-level static import of ag-grid-* or ag-charts-*"

              Expect.isTrue
                  (gridJs.Contains "import('ag-grid-community')"
                   || gridJs.Contains "import(\"ag-grid-community\")")
                  "AgGridAdapter.js should dynamically import ag-grid-community"

              Expect.isTrue
                  (gridJs.Contains "import('ag-grid-react')"
                   || gridJs.Contains "import(\"ag-grid-react\")")
                  "AgGridAdapter.js should dynamically import ag-grid-react"

              Expect.isFalse (gridJs.Contains "ag-charts-") "AgGridAdapter.js must not reference ag-charts-*"

              Expect.isTrue
                  (chartJs.Contains "import('ag-charts-community')"
                   || chartJs.Contains "import(\"ag-charts-community\")")
                  "AgChartAdapter.js should dynamically import ag-charts-community"

              Expect.isTrue
                  (chartJs.Contains "import('ag-charts-react')"
                   || chartJs.Contains "import(\"ag-charts-react\")")
                  "AgChartAdapter.js should dynamically import ag-charts-react"

              Expect.isFalse (chartJs.Contains "ag-grid-") "AgChartAdapter.js must not reference ag-grid-*") ]

let private testNonVisTreeLoadsNothing () : JS.Promise<unit> =
    tryFinallyAsync
        (fun () ->
            let mutable gridCalls = 0
            let mutable chartCalls = 0

            AgGridAdapter.setModuleLoaderForTest (fun () ->
                gridCalls <- gridCalls + 1
                (createDeferred<AgGridAdapter.LoadedAgGrid> ()).promise)

            AgChartAdapter.setModuleLoaderForTest (fun () ->
                chartCalls <- chartCalls + 1
                (createDeferred<AgChartAdapter.LoadedAgChart> ()).promise)

            let mounted =
                mountWithAdapter AgAdapter.adapter BindingResolver.empty (Fuaran.text "plain" "hello")

            try
                Expect.equal gridCalls 0 "wiring AgAdapter on a text node must not load ag-grid"
                Expect.equal chartCalls 0 "wiring AgAdapter on a text node must not load ag-charts"
            finally
                unmountAndClean mounted

            pUnit ())
        (fun () ->
            AgGridAdapter.resetModuleLoaderForTest ()
            AgChartAdapter.resetModuleLoaderForTest ())

let private testGridOnlyLazyLoadAndReady () : JS.Promise<unit> =
    tryFinallyAsync
        (fun () ->
            let mutable gridCalls = 0
            let mutable chartCalls = 0
            let registerCount = ref 0
            let deferred = createDeferred<AgGridAdapter.LoadedAgGrid> ()
            let fakeApi = createObj [ "kind" ==> "fake-grid-api" ]

            AgGridAdapter.setModuleLoaderForTest (fun () ->
                gridCalls <- gridCalls + 1
                deferred.promise)

            AgChartAdapter.setModuleLoaderForTest (fun () ->
                chartCalls <- chartCalls + 1
                (createDeferred<AgChartAdapter.LoadedAgChart> ()).promise)

            let readyOrder = ResizeArray<string * obj>()

            let adapter =
                AgAdapter.adapterWith<Msg>
                    { AgAdapter.defaultOptions with
                        OnGridReady = Some(fun api -> readyOrder.Add("grid", api))
                        OnVisReady = Some(fun api -> readyOrder.Add("vis", api)) }

            let mounted1 =
                mountWithAdapter adapter BindingResolver.empty (sampleGridTree "grid-1")

            let container1, _ = mounted1

            tryFinallyAsync
                (fun () ->
                    Expect.equal gridCalls 1 "first DataGrid mount should trigger ag-grid dynamic import once"
                    Expect.equal chartCalls 0 "DataGrid mount must never trigger ag-charts import"
                    Expect.equal registerCount.Value 0 "AllCommunityModule must not register before resolution"

                    let loadingEl = queryOne container1 ".fuaran-grid-loading"
                    Expect.isFalse (isNullish loadingEl) "pending DataGrid must render .fuaran-grid-loading shell"
                    Expect.equal (getAttr loadingEl "aria-busy") "true" "loading shell should carry aria-busy=true"

                    Expect.isTrue
                        (isNullish (queryOne container1 ".mock-ag-grid"))
                        "AgGridReact must not mount before load"

                    Expect.equal readyOrder.Count 0 "ready hooks must not fire before grid mounts"

                    deferred.resolve (makeMockGridModule fakeApi registerCount)

                    pThen (tick ()) (fun () ->
                        Expect.equal registerCount.Value 1 "AllCommunityModule must register exactly once"

                        Expect.isTrue
                            (isNullish (queryOne container1 ".fuaran-grid-loading"))
                            "loading shell should clear after load"

                        let gridEl = queryOne container1 ".mock-ag-grid"
                        Expect.isFalse (isNullish gridEl) "AgGridReact must mount once dynamic import resolves"
                        Expect.equal (getAttr gridEl "data-rows") "2" "AgGridReact should receive the resolved rows"

                        Expect.equal readyOrder.Count 2 "both OnGridReady and OnVisReady should fire once"
                        Expect.equal (fst readyOrder[0]) "grid" "OnGridReady fires first"
                        Expect.same (snd readyOrder[0]) fakeApi "OnGridReady receives the grid API"
                        Expect.equal (fst readyOrder[1]) "vis" "OnVisReady fires second"
                        Expect.same (snd readyOrder[1]) fakeApi "OnVisReady receives the grid API"
                        Expect.equal chartCalls 0 "chart loader must still have zero calls"

                        let mounted2 =
                            mountWithAdapter adapter BindingResolver.empty (sampleGridTree "grid-2")

                        let container2, _ = mounted2

                        try
                            Expect.equal gridCalls 1 "second DataGrid mount must reuse memoised grid import"

                            Expect.equal
                                registerCount.Value
                                1
                                "AllCommunityModule must still be registered only once"

                            Expect.isTrue
                                (isNullish (queryOne container2 ".fuaran-grid-loading"))
                                "cached grid should mount without loading shell"

                            Expect.isFalse
                                (isNullish (queryOne container2 ".mock-ag-grid"))
                                "cached grid should mount immediately"
                        finally
                            unmountAndClean mounted2

                        pUnit ()))
                (fun () -> unmountAndClean mounted1))
        (fun () ->
            AgGridAdapter.resetModuleLoaderForTest ()
            AgChartAdapter.resetModuleLoaderForTest ())

let private testChartOnlyLazyLoadAndReady () : JS.Promise<unit> =
    tryFinallyAsync
        (fun () ->
            let mutable gridCalls = 0
            let mutable chartCalls = 0
            let setupCount = ref 0
            let deferred = createDeferred<AgChartAdapter.LoadedAgChart> ()
            let fakeChart = createObj [ "kind" ==> "fake-chart-instance" ]

            AgGridAdapter.setModuleLoaderForTest (fun () ->
                gridCalls <- gridCalls + 1
                (createDeferred<AgGridAdapter.LoadedAgGrid> ()).promise)

            AgChartAdapter.setModuleLoaderForTest (fun () ->
                chartCalls <- chartCalls + 1
                deferred.promise)

            let readyOrder = ResizeArray<string * obj>()

            let adapter =
                AgAdapter.adapterWith<Msg>
                    { AgAdapter.defaultOptions with
                        OnChartReady = Some(fun handle -> readyOrder.Add("chart", handle))
                        OnVisReady = Some(fun handle -> readyOrder.Add("vis", handle)) }

            let mounted1 =
                mountWithAdapter adapter BindingResolver.empty (sampleBarChartTree "chart-1")

            let container1, _ = mounted1

            tryFinallyAsync
                (fun () ->
                    Expect.equal
                        chartCalls
                        1
                        "first accepted Chart mount should trigger ag-charts dynamic import once"

                    Expect.equal gridCalls 0 "Chart mount must never trigger ag-grid import"
                    Expect.equal setupCount.Value 0 "AgChartsCommunityModule.setup() must not run before resolution"

                    let loadingEl = queryOne container1 ".fuaran-chart-loading"
                    Expect.isFalse (isNullish loadingEl) "pending Chart must render .fuaran-chart-loading shell"

                    Expect.equal
                        (getAttr loadingEl "aria-busy")
                        "true"
                        "chart loading shell should carry aria-busy=true"

                    Expect.isTrue
                        (isNullish (queryOne container1 ".mock-ag-chart"))
                        "AgCharts must not mount before load"

                    Expect.equal readyOrder.Count 0 "chart ready hooks must not fire before mount"

                    deferred.resolve (makeMockChartModule fakeChart setupCount)

                    pThen (tick ()) (fun () ->
                        Expect.equal setupCount.Value 1 "AgChartsCommunityModule.setup() must run exactly once"

                        Expect.isTrue
                            (isNullish (queryOne container1 ".fuaran-chart-loading"))
                            "chart loading shell should clear after load"

                        Expect.isFalse
                            (isNullish (queryOne container1 ".mock-ag-chart"))
                            "AgCharts must mount once resolved"

                        Expect.equal readyOrder.Count 2 "both OnChartReady and OnVisReady should fire once"
                        Expect.equal (fst readyOrder[0]) "chart" "OnChartReady fires first"
                        Expect.same (snd readyOrder[0])?chart fakeChart "OnChartReady handle exposes chart instance"
                        Expect.equal (fst readyOrder[1]) "vis" "OnVisReady fires second"
                        Expect.same (snd readyOrder[1]) (snd readyOrder[0]) "OnVisReady receives the same handle"
                        Expect.equal gridCalls 0 "grid loader must still have zero calls"

                        let mounted2 =
                            mountWithAdapter adapter BindingResolver.empty (sampleBarChartTree "chart-2")

                        let container2, _ = mounted2

                        try
                            Expect.equal chartCalls 1 "second Chart mount must reuse memoised chart import"

                            Expect.equal
                                setupCount.Value
                                1
                                "AgChartsCommunityModule.setup() must still run only once"

                            Expect.isTrue
                                (isNullish (queryOne container2 ".fuaran-chart-loading"))
                                "cached chart should mount without loading shell"

                            Expect.isFalse
                                (isNullish (queryOne container2 ".mock-ag-chart"))
                                "cached chart should mount immediately"
                        finally
                            unmountAndClean mounted2

                        pUnit ()))
                (fun () -> unmountAndClean mounted1))
        (fun () ->
            AgGridAdapter.resetModuleLoaderForTest ()
            AgChartAdapter.resetModuleLoaderForTest ())

let private testEnterpriseCapabilitySkipsCommunitySetup () : JS.Promise<unit> =
    tryFinallyAsync
        (fun () ->
            let mutable chartCalls = 0
            let setupCount = ref 0
            let deferred = createDeferred<AgChartAdapter.LoadedAgChart> ()
            let fakeChart = createObj [ "kind" ==> "enterprise-heatmap" ]

            AgChartAdapter.setModuleLoaderForTest (fun () ->
                chartCalls <- chartCalls + 1
                deferred.promise)

            let enterpriseRows: Row list =
                [ Map.ofList [ "x", box "A"; "y", box "R1"; "v", box 10.0 ] ]

            let tree =
                Fuaran.chart
                    "heat-1"
                    { Defaults.chart<Msg> with
                        Kind = ChartKind.Heatmap
                        Source = Binding.Static(Some(Seq.ofList enterpriseRows))
                        XField = "x"
                        YFields = [ "y"; "v" ] }

            let adapter =
                AgAdapter.adapterWith<Msg>
                    { AgAdapter.defaultOptions with
                        ChartCapability = AgChartPlan.ChartBackendCapability.Enterprise }

            let mounted = mountWithAdapter adapter BindingResolver.empty tree
            let container, _ = mounted

            tryFinallyAsync
                (fun () ->
                    Expect.equal chartCalls 1 "Enterprise heatmap should load ag-charts"
                    deferred.resolve (makeMockChartModule fakeChart setupCount)

                    pThen (tick ()) (fun () ->
                        Expect.equal
                            setupCount.Value
                            0
                            "Enterprise capability must not call AgChartsCommunityModule.setup()"

                        Expect.isFalse
                            (isNullish (queryOne container ".mock-ag-chart"))
                            "Enterprise chart should mount"

                        pUnit ()))
                (fun () -> unmountAndClean mounted))
        (fun () ->
            AgGridAdapter.resetModuleLoaderForTest ()
            AgChartAdapter.resetModuleLoaderForTest ())

let private testDeclinedChartsAndGridShortCircuitsSkipImport () : JS.Promise<unit> =
    let wasChartReady = ChartHost.isReady ()
    ChartHost.register (ChartHost.ofBundle ChartBundle.bundle)

    tryFinallyAsync
        (fun () ->
            let mutable gridCalls = 0
            let mutable chartCalls = 0

            AgGridAdapter.setModuleLoaderForTest (fun () ->
                gridCalls <- gridCalls + 1
                (createDeferred<AgGridAdapter.LoadedAgGrid> ()).promise)

            AgChartAdapter.setModuleLoaderForTest (fun () ->
                chartCalls <- chartCalls + 1
                (createDeferred<AgChartAdapter.LoadedAgChart> ()).promise)

            // 1. Declined Chart (Heatmap under Community capability): falls back synchronously.
            let mountedHeat =
                mountWithAdapter AgAdapter.adapter BindingResolver.empty (sampleHeatmapChartTree "declined-heat")

            try
                Expect.equal chartCalls 0 "declined Heatmap under Community must not trigger ag-charts import"
                Expect.equal gridCalls 0 "declined Heatmap must not trigger ag-grid import"

                Expect.isTrue
                    (isNullish (queryOne (fst mountedHeat) ".fuaran-chart-loading"))
                    "declined chart must not render loading shell"
            finally
                unmountAndClean mountedHeat

            // 2. Declined Chart (Fan): falls back synchronously to first-party SVG lowering.
            let mountedFan =
                mountWithAdapter AgAdapter.adapter BindingResolver.empty (sampleFanChartTree "declined-fan")

            try
                Expect.equal chartCalls 0 "declined Fan chart must not trigger ag-charts import"

                Expect.isFalse
                    (isNullish (queryOne (fst mountedFan) "svg"))
                    "declined Fan chart should render first-party SVG synchronously"
            finally
                unmountAndClean mountedFan

            // 3. StaticRows DataGrid bypasses VisAdapter completely and renders a first-party table.
            let staticGrid =
                Fuaran.table
                    "static-tbl"
                    { Defaults.table<Msg> with
                        Headers = [ TextSource.Literal "Region" ]
                        Rows = [ [ TextSource.Literal "North" ] ] }

            let mountedStatic =
                mountWithAdapter AgAdapter.adapter BindingResolver.empty staticGrid

            try
                Expect.equal gridCalls 0 "StaticRows table must not trigger ag-grid import"
                Expect.equal chartCalls 0 "StaticRows table must not trigger ag-charts import"

                Expect.isFalse
                    (isNullish (queryOne (fst mountedStatic) "table"))
                    "StaticRows table should render first-party <table>"
            finally
                unmountAndClean mountedStatic

            // 4. DataGrid in OnLoading state slot short-circuits synchronously without triggering ag-grid import.
            let loadingGrid =
                makeNode
                    "loading-grid"
                    (Some
                        { Defaults.stateBehaviour<Msg> with
                            OnLoading = Some(Fuaran.text "slot-loading" "Waiting for rows") })
                    (NodeKind.DataGrid
                        { Defaults.dataGrid<Msg> with
                            Source = Binding.Query("unresolved", (fun _ -> Seq.empty), None)
                            Columns =
                                [ { Defaults.columnErased<Msg> with
                                      Label = "Region"
                                      Field = Some "region" } ] })

            let mountedLoading =
                mountWithAdapter AgAdapter.adapter BindingResolver.empty loadingGrid

            try
                Expect.equal gridCalls 0 "DataGrid OnLoading state slot must not trigger ag-grid import"

                Expect.isTrue
                    (isNullish (queryOne (fst mountedLoading) ".fuaran-grid-loading"))
                    "state slot should render its own node, not AG loading shell"
            finally
                unmountAndClean mountedLoading

            // 5. AgGridPlan refusal check runs synchronously before the lazy grid chunk resolves.
            let refusedSpec: GridSpec<Msg> =
                { Defaults.dataGrid<Msg> with
                    Source = sampleRowsBinding
                    TransferInKey = Some "board"
                    Columns =
                        [ { Defaults.columnErased<Msg> with
                              Label = "Region"
                              Field = Some "region" } ] }

            let plan =
                AgGridPlan.plan BindingResolver.empty (List.length sampleRows) refusedSpec

            Expect.isFalse plan.Refusals.IsEmpty "AgGridPlan should synchronously report transferInKey refusal"

            let mountedRefused =
                mountWithAdapter
                    AgAdapter.adapter
                    BindingResolver.empty
                    (makeNode "refused-grid" None (NodeKind.DataGrid refusedSpec))

            try
                Expect.equal gridCalls 1 "accepted DataGrid with AgGridPlan warning defers to lazy ag-grid mount"
                Expect.equal chartCalls 0 "DataGrid with AgGridPlan warning never triggers ag-charts import"

                Expect.isFalse
                    (isNullish (queryOne (fst mountedRefused) ".fuaran-grid-loading"))
                    "pending DataGrid renders deterministic .fuaran-grid-loading shell"
            finally
                unmountAndClean mountedRefused

            pUnit ())
        (fun () ->
            AgGridAdapter.resetModuleLoaderForTest ()
            AgChartAdapter.resetModuleLoaderForTest ()

            if not wasChartReady then
                ChartHost.clear ())

let private testPreloadDeduplicationAndFailureRecovery () : JS.Promise<unit> =
    tryFinallyAsync
        (fun () ->
            let mutable gridCalls = 0
            let mutable chartCalls = 0
            let registerCount = ref 0
            let setupCount = ref 0
            let fakeApi = createObj [ "kind" ==> "preloaded-grid" ]
            let fakeChart = createObj [ "kind" ==> "preloaded-chart" ]

            let gridDeferred = createDeferred<AgGridAdapter.LoadedAgGrid> ()
            let chartDeferred = createDeferred<AgChartAdapter.LoadedAgChart> ()

            AgGridAdapter.setModuleLoaderForTest (fun () ->
                gridCalls <- gridCalls + 1
                gridDeferred.promise)

            AgChartAdapter.setModuleLoaderForTest (fun () ->
                chartCalls <- chartCalls + 1
                chartDeferred.promise)

            let g1 = AgAdapter.preloadGrid ()
            let g2 = AgAdapter.preloadGrid ()
            Expect.equal gridCalls 1 "concurrent preloadGrid calls must deduplicate to one dynamic import"
            Expect.equal chartCalls 0 "preloadGrid must not trigger ag-charts import"

            gridDeferred.resolve (makeMockGridModule fakeApi registerCount)

            pThen g1 (fun () ->
                pThen g2 (fun () ->
                    Expect.equal registerCount.Value 1 "preloadGrid registers AllCommunityModule once"

                    let c1 = AgAdapter.preloadChart ()
                    let c2 = AgAdapter.preloadChart ()
                    Expect.equal chartCalls 1 "concurrent preloadChart calls must deduplicate to one dynamic import"
                    Expect.equal gridCalls 1 "preloadChart must not re-trigger ag-grid import"

                    chartDeferred.resolve (makeMockChartModule fakeChart setupCount)

                    pThen c1 (fun () ->
                        pThen c2 (fun () ->
                            Expect.equal
                                setupCount.Value
                                1
                                "preloadChart calls AgChartsCommunityModule.setup() once"

                            // Verify transient failure clears pendingLoad so a subsequent retry succeeds.
                            let mutable retryCalls = 0
                            let retryReg = ref 0

                            AgGridAdapter.setModuleLoaderForTest (fun () ->
                                retryCalls <- retryCalls + 1

                                if retryCalls = 1 then
                                    rejectedError "simulated network drop"
                                else
                                    let d = createDeferred<AgGridAdapter.LoadedAgGrid> ()
                                    d.resolve (makeMockGridModule fakeApi retryReg)
                                    d.promise)

                            pThen (pRejected (AgGridAdapter.preload ())) (fun rejected ->
                                Expect.isTrue rejected "first failing preload should reject"
                                Expect.equal retryCalls 1 "first attempt ran once"

                                pThen (AgGridAdapter.preload ()) (fun () ->
                                    Expect.equal retryCalls 2 "second attempt after rejection should retry"
                                    Expect.equal retryReg.Value 1 "retry should register AllCommunityModule once"
                                    pUnit ())))))))
        (fun () ->
            AgGridAdapter.resetModuleLoaderForTest ()
            AgChartAdapter.resetModuleLoaderForTest ())

let runAsyncTests () : JS.Promise<Verdict> =
    runAsyncCasesJs
        [| "fable-render / Phase 3358 — AG dynamic imports / non-vis tree with AgAdapter loads neither AG chunk",
           testNonVisTreeLoadsNothing
           "fable-render / Phase 3358 — AG dynamic imports / DataGrid loads only ag-grid, shows loading shell, registers once, fires OnGridReady + OnVisReady",
           testGridOnlyLazyLoadAndReady
           "fable-render / Phase 3358 — AG dynamic imports / Chart loads only ag-charts, shows loading shell, sets up once, fires OnChartReady + OnVisReady",
           testChartOnlyLazyLoadAndReady
           "fable-render / Phase 3358 — AG dynamic imports / Enterprise ChartCapability skips AgChartsCommunityModule.setup()",
           testEnterpriseCapabilitySkipsCommunitySetup
           "fable-render / Phase 3358 — AG dynamic imports / declined Chart and DataGrid short-circuits stay synchronous without loading AG",
           testDeclinedChartsAndGridShortCircuitsSkipImport
           "fable-render / Phase 3358 — AG dynamic imports / preloadGrid and preloadChart deduplicate independently and recover after rejection",
           testPreloadDeduplicationAndFailureRecovery |]
#endif
