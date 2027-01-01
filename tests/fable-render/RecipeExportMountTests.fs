module FableRender.RecipeExportMountTests

// ============================================================================
//  Phase 2778 (D103) — the recipe export on a mounted client tree under Fable.
//
//  Proves on the Fable JS pipeline:
//   1. An exportable pipeline-bound `Chart` and an exportable pipeline-bound
//      `DataGrid` render both `"Export CSV"` and `"Export recipe"` controls
//      inside `.fuaran-grid-exportable`, while a static non-pipeline figure
//      renders only `"Export CSV"` and `RenderPolicy.ReaderExport = Refuse`
//      renders neither.
//   2. Activating `"Export recipe"` (under a runtime permitting `Export`, and
//      refused under default-deny) delivers a `data:application/json;charset=utf-8,`
//      anchor (`download="<id>.recipe.json"`) whose payload passes
//      `Fuaran.UI.RecipeEval.verifyTextAgainst` in JavaScript and matches `.NET`
//      canonical recipe bytes.
//   3. A host-resolved `Query` source defaults to a result-only recipe on the
//      client and includes raw source rows only when `Policy.RecipeSources`
//      explicitly permits that source.
// ============================================================================

#if FABLE_COMPILER
open Fable.Core
open Fable.Core.JsInterop
open Fuaran.Core
open Fuaran.Compute
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open FableRender.Dom
open FableRender.Expecto

type private Msg = NoOp

[<Emit("$0.querySelectorAll($1)")>]
let private queryAll (el: obj) (selector: string) : obj array = jsNative

[<Emit("Array.from($0.querySelectorAll($1)).map(e => e.textContent)")>]
let private textsOf (el: obj) (selector: string) : string array = jsNative

[<Emit("""(() => {
  let captured = null;
  const onClick = (ev) => {
    const t = ev.target;
    if (t && t.tagName === 'A' && t.hasAttribute('download')) {
      captured = { href: t.getAttribute('href') || '', download: t.getAttribute('download') || '' };
      ev.preventDefault();
    }
  };
  document.body.addEventListener('click', onClick, true);
  try {
    $0();
  } finally {
    document.body.removeEventListener('click', onClick, true);
  }
  return captured;
})()""")>]
let private captureAnchorDownload (work: unit -> unit) : obj = jsNative

[<Emit("$0 === null")>]
let private isJsNull (x: obj) : bool = jsNative

[<Emit("$0.href")>]
let private hrefOf (x: obj) : string = jsNative

[<Emit("$0.download")>]
let private downloadOf (x: obj) : string = jsNative

[<Emit("decodeURIComponent($0)")>]
let private decodeUriComponent (s: string) : string = jsNative

[<Emit("Array.from($0.querySelectorAll('button.fuaran-grid-export')).find(b => b.textContent === $1)")>]
let private findExportButton (container: obj) (label: string) : obj = jsNative

[<Emit("$0.click()")>]
let private clickEl (el: obj) : unit = jsNative

let private decodeEmbedded (wire: string) : Table =
    match ColumnCodec.decode wire with
    | Ok(DataSource.Embedded t) -> t
    | other -> failwithf "fixture decode failed: %A" other

let private salesTable: Table =
    decodeEmbedded
        """{"columns":{"region":{"validity":[true,true,true,true,true],"values":["North","South","West","North","South"]},"revenue":{"validity":[true,true,true,true,true],"values":[120.5,85,64.25,179.5,115]},"units":{"validity":[true,true,true,true,true],"values":[10,7,5,14,9]}},"schema":[{"name":"region","type":"string"},{"name":"units","type":"int"},{"name":"revenue","type":"float"}]}"""

let private mountedWith
    (runtime: Runtime.IFuaranRuntime)
    (policy: RenderPolicy)
    (sources: BindingSources)
    (tree: Node<Msg>)
    (check: obj -> unit)
    : unit =
    let priorEvaluator = BindingResolver.currentComputeEvaluator ()
    let wasChartReady = ChartHost.isReady ()
    ComputeHost.register (ComputeHost.ofBundle QueryEvaluator.bundle)
    ChartHost.register (ChartHost.ofBundle ChartBundle.bundle)
    let container = newContainer ()
    let root = createRoot container

    try
        let ctx =
            { Render.RenderContext.create sources ignore tree with
                Runtime = runtime
                Policy = policy }

        flushSync (fun () -> rootRender root (Render.render ctx tree))
        check container
    finally
        flushSync (fun () -> rootUnmount root)
        removeContainer container

        match priorEvaluator with
        | Some ev -> ComputeHost.register ev
        | None -> ComputeHost.clear ()

        if not wasChartReady then
            ChartHost.clear ()

let tests =
    testList
        "Phase 2778 — mounted client recipe export"
        [ testCase
              "computed chart and bound grid render Export recipe beside Export CSV and deliver verifiable canonical JSON"
              (fun () ->
                  let chart: Node<Msg> =
                      Fuaran.chart
                          "sales-by-region"
                          { Defaults.chart<Msg> with
                              Kind = ChartKind.Bar
                              XField = "region"
                              YFields = [ "totalRevenue" ]
                              Exportable = true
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

                  // 1. Default diagnostic runtime refuses dispatch on click (zero downloads):
                  mountedWith Runtime.diagnostic RenderPolicy.defaults BindingSources.empty chart (fun container ->
                      let labels = textsOf container "button.fuaran-grid-export" |> List.ofArray

                      Expect.equal labels [ "Export CSV"; "Export recipe" ] "both export buttons rendered in order"

                      let recipeBtn = findExportButton container "Export recipe"

                      let captured =
                          captureAnchorDownload (fun () -> flushSync (fun () -> clickEl recipeBtn))

                      Expect.isTrue (isJsNull captured) "default-deny runtime blocks ungranted export download")

                  // 2. Permissive runtime delivers <id>.recipe.json whose bytes verify in Fable JS:
                  mountedWith Runtime.permissive RenderPolicy.defaults BindingSources.empty chart (fun container ->
                      let recipeBtn = findExportButton container "Export recipe"

                      let captured =
                          captureAnchorDownload (fun () -> flushSync (fun () -> clickEl recipeBtn))

                      Expect.isFalse (isJsNull captured) "permissive runtime delivers recipe anchor"
                      Expect.equal (downloadOf captured) "sales-by-region.recipe.json" "suggested recipe filename"

                      let prefix = "data:application/json;charset=utf-8,"
                      let href = hrefOf captured
                      Expect.isTrue (href.StartsWith prefix) "JSON data URL prefix"

                      let json = decodeUriComponent (href.Substring prefix.Length)
                      let expectedSpecHash = Recipe.nodeKindSpecHash chart.Kind

                      let expectedGolden01 =
                          """{"$type":"FuaranRecipeV1","parameters":{},"pipeline":[{"$type":"groupBy","aggs":[{"fn":"sum","name":"totalRevenue","of":"revenue"}],"keys":["region"]},{"$type":"sort","by":[{"column":"region","dir":"asc"}]}],"result":{"columns":{"region":{"validity":[true,true,true],"values":["North","South","West"]},"totalRevenue":{"validity":[true,true,true],"values":[300,200,64.25]}},"schema":[{"name":"region","type":"string"},{"name":"totalRevenue","type":"float"}]},"source":{"columns":{"region":{"validity":[true,true,true,true,true],"values":["North","South","West","North","South"]},"revenue":{"validity":[true,true,true,true,true],"values":[120.5,85,64.25,179.5,115]},"units":{"validity":[true,true,true,true,true],"values":[10,7,5,14,9]}},"schema":[{"name":"region","type":"string"},{"name":"units","type":"int"},{"name":"revenue","type":"float"}]},"stamp":{"evaluatorVersion":"pipeline-eval@1","loweringVersion":"chart-lowering@1","pipelineHash":"sha256:9caa6f4b89ab56cc419be6801ebf0da0df51612fdaa27ec3e8bcec5c8acd7b4b","sourceFingerprint":"sha256:384d2c84fdefcf27692f2ddc15f7ac13926180e4f42f3154f0f8ce9f72ac3fed","specHash":"sha256:c8312a5402546c5fa01bc2bdeef30e0e1d7b9912dbc5a3c0a9a1442d4ecfc6f5"}}"""

                      Expect.equal json expectedGolden01 "Fable client download is byte-identical to .NET Golden 01"

                      match RecipeEval.verifyTextAgainst (Some expectedSpecHash) json with
                      | Ok verified ->
                          Expect.equal
                              (Table.rowCount verified.Result)
                              3
                              "three grouped regions in verified Fable recipe"

                          Expect.equal (Recipe.encode verified) json "canonical Fable round-trip is byte-identical"
                      | Error err -> failtest (Recipe.RecipeFailure.describe err))

                  // 3. Bound DataGrid over a pipeline also offers and delivers its recipe:
                  let grid: Node<Msg> =
                      { Fuaran.chart "sales-grid" Defaults.chart<Msg> with
                          Kind =
                              NodeKind.DataGrid
                                  { Defaults.dataGrid<Msg> with
                                      Exportable = true
                                      Columns =
                                          [ { Defaults.columnErased<Msg> with
                                                Label = "Region"
                                                Field = Some "region" }
                                            { Defaults.columnErased<Msg> with
                                                Label = "Revenue"
                                                Field = Some "revenue" } ]
                                      Source =
                                          Binding.Transform(
                                              TransformSource.Data(DataSource.Embedded salesTable),
                                              [ Filter(Binary(Gt, Col "units", Lit(Cell.Int 8)))
                                                Sort [ Slot.Lit "region", Asc ] ],
                                              None
                                          ) } }

                  mountedWith Runtime.permissive RenderPolicy.defaults BindingSources.empty grid (fun container ->
                      let labels = textsOf container "button.fuaran-grid-export" |> List.ofArray
                      Expect.equal labels [ "Export CSV"; "Export recipe" ] "bound grid renders both export buttons"

                      let recipeBtn = findExportButton container "Export recipe"

                      let captured =
                          captureAnchorDownload (fun () -> flushSync (fun () -> clickEl recipeBtn))

                      Expect.equal (downloadOf captured) "sales-grid.recipe.json" "grid recipe filename"

                      let json =
                          decodeUriComponent (
                              (hrefOf captured).Substring("data:application/json;charset=utf-8,".Length)
                          )

                      Expect.isTrue
                          (match RecipeEval.verifyTextAgainst (Some(Recipe.nodeKindSpecHash grid.Kind)) json with
                           | Ok _ -> true
                           | Error _ -> false)
                          "grid recipe verifies under Fable"))

          testCase
              "host-resolved Query source obeys Policy.RecipeSources, ReaderExport = Refuse suppresses all controls, and static figures render CSV only"
              (fun () ->
                  let rows =
                      [ Map.ofList [ "region", box "North"; "amount", box 40.0; "secretCode", box "SEC-1" ]
                        Map.ofList [ "region", box "South"; "amount", box 55.0; "secretCode", box "SEC-2" ] ]

                  let sources =
                      { BindingSources.empty with
                          QueryResults = Map.ofList [ "regional-sales", box (RowCodec.encodeRows rows) ] }

                  let queryChart: Node<Msg> =
                      Fuaran.chart
                          "regional-totals"
                          { Defaults.chart<Msg> with
                              Kind = ChartKind.Bar
                              XField = "region"
                              YFields = [ "total" ]
                              Exportable = true
                              Source =
                                  Binding.Transform(
                                      TransformSource.Live(
                                          Binding.Query("regional-sales", unbox<JVal>, None),
                                          HostPrelude.TransformLive.emptySource
                                      ),
                                      [ GroupBy(
                                            [ "region" ],
                                            [ { Name = "total"
                                                Fn = Sum
                                                Of = "amount"
                                                Weight = None } ]
                                        ) ],
                                      None
                                  ) }

                  // Default ResultOnly -> result-only recipe (zero raw secretCode cells)
                  mountedWith Runtime.permissive RenderPolicy.defaults sources queryChart (fun container ->
                      let recipeBtn = findExportButton container "Export recipe"

                      let captured =
                          captureAnchorDownload (fun () -> flushSync (fun () -> clickEl recipeBtn))

                      let json =
                          decodeUriComponent (
                              (hrefOf captured).Substring("data:application/json;charset=utf-8,".Length)
                          )

                      Expect.isFalse (json.Contains "SEC-") "default ResultOnly leaks no raw host cells"

                      match RecipeEval.verifyText json with
                      | Error(Recipe.RecipeFailure.UndisclosedSource _) -> ()
                      | other -> failtest (sprintf "expected UndisclosedSource, got %A" other))

                  // Explicit AllowSources -> full verifiable recipe
                  let allowedPolicy =
                      { RenderPolicy.defaults with
                          RecipeSources = Recipe.SourceDisclosure.AllowSources(Set.ofList [ "regional-sales" ]) }

                  mountedWith Runtime.permissive allowedPolicy sources queryChart (fun container ->
                      let recipeBtn = findExportButton container "Export recipe"

                      let captured =
                          captureAnchorDownload (fun () -> flushSync (fun () -> clickEl recipeBtn))

                      let json =
                          decodeUriComponent (
                              (hrefOf captured).Substring("data:application/json;charset=utf-8,".Length)
                          )

                      Expect.isTrue (json.Contains "SEC-1") "permitted source includes input table"

                      Expect.isTrue
                          (match RecipeEval.verifyText json with
                           | Ok _ -> true
                           | Error _ -> false)
                          "permitted host recipe verifies")

                  // ReaderExport = Refuse -> zero export buttons
                  let refusedPolicy =
                      { RenderPolicy.defaults with
                          ReaderExport = ReaderExportPolicy.Refuse }

                  mountedWith Runtime.permissive refusedPolicy sources queryChart (fun container ->
                      Expect.equal
                          (queryAll container ".fuaran-grid-export").Length
                          0
                          "no export controls under Refuse")

                  // Static non-pipeline chart -> CSV button only, no recipe button
                  let staticChart: Node<Msg> =
                      Fuaran.chart
                          "static-bars"
                          { Defaults.chart<Msg> with
                              Kind = ChartKind.Bar
                              XField = "region"
                              YFields = [ "amount" ]
                              Exportable = true
                              Source = Binding.Static(Some(Seq.ofList rows)) }

                  mountedWith
                      Runtime.permissive
                      RenderPolicy.defaults
                      BindingSources.empty
                      staticChart
                      (fun container ->
                          let labels = textsOf container "button.fuaran-grid-export" |> List.ofArray
                          Expect.equal labels [ "Export CSV" ] "non-pipeline chart renders CSV export only")) ]
#endif
