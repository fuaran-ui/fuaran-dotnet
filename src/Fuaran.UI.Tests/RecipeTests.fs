module Fuaran.UI.Tests.RecipeTests

// ============================================================================
//  Phase 2778 (D103) — the recipe export: a published figure can be recomputed
//  by its reader.
//
//  Covers:
//   1. Pinned canonical `FuaranRecipeV1` goldens (`fixtures/recipe-goldens/`,
//      with no `manifest.json` per Task 5) for Phase 2806 (`fuaran-ts`) to
//      match byte for byte.
//   2. Re-evaluation over every `evalPipeline` vector in the transform law
//      corpus (`laws/transform-laws.json` and `laws/dataframe-parity.json`).
//   3. Typed failure attribution: altering `source`, `pipeline`, `result`, or
//      `stamp` fails by name (`RecipeFailure.kind`), alongside `invalid-format`
//      and `undisclosed-source`.
//   4. Host-resolved source disclosure rule (`SourceDisclosure.ResultOnly` vs
//      `AllowSources` / `AllowAll`) and D99 `withheldField` redaction.
//   5. Server SSR no-script links beside CSV export, `RenderPolicy.ReaderExport`
//      suppression, and `GridExport.inlineByteLimit` omission.
// ============================================================================

open System
open System.IO
open System.Text.Json
open Expecto
open Fuaran.Core
open Fuaran.Compute
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Ops
open Fuaran.UI.Renderer

let private bx (v: 'a) : obj = box v |> Unchecked.nonNull

let private decodeEmbeddedTable (wire: string) : Table =
    match ColumnCodec.decode wire with
    | Ok(DataSource.Embedded t) -> t
    | other -> failwithf "fixture table did not decode: %A" other

/// Five-row embedded sales table: region (string), units (int), revenue (float).
let private embeddedSales: Table =
    decodeEmbeddedTable
        """{"columns":{"region":{"validity":[true,true,true,true,true],"values":["North","South","West","North","South"]},"revenue":{"validity":[true,true,true,true,true],"values":[120.5,85,64.25,179.5,115]},"units":{"validity":[true,true,true,true,true],"values":[10,7,5,14,9]}},"schema":[{"name":"region","type":"string"},{"name":"units","type":"int"},{"name":"revenue","type":"float"}]}"""

/// Three-row embedded ledger table with exact decimal column `gross` and `taxRate`.
let private embeddedLedger: Table =
    decodeEmbeddedTable
        """{"columns":{"account":{"validity":[true,true,true],"values":["Hardware","Transit","Cloud"]},"gross":{"validity":[true,true,true],"values":["100.00","42.50","210.75"]},"tax":{"validity":[true,true,true],"values":["20.00","8.50","42.15"]}},"schema":[{"name":"account","type":"string"},{"name":"gross","type":"decimal"},{"name":"tax","type":"decimal"}]}"""

/// Host-supplied query rows for `"regional-sales"` (contains an unplotted sensitive column `accountCode`).
let private regionalSalesQueryRows: Map<string, obj> list =
    [ Map.ofList [ "region", bx "North"; "amount", bx 40.0; "accountCode", bx "ACC-9001" ]
      Map.ofList [ "region", bx "South"; "amount", bx 55.0; "accountCode", bx "ACC-9002" ]
      Map.ofList [ "region", bx "North"; "amount", bx 60.0; "accountCode", bx "ACC-9003" ] ]

type GoldenCase =
    { Name: string
      Figure: Node<obj>
      Sources: BindingSources
      Policy: RenderPolicy
      ExpectSourceDisclosed: bool }

let goldenCases: GoldenCase list =
    let barGroupBy: Node<obj> =
        Fuaran.chart
            "sales-by-region"
            { Defaults.chart<obj> with
                Kind = ChartKind.Bar
                XField = "region"
                YFields = [ "totalRevenue" ]
                Exportable = true
                Source =
                    Binding.Transform(
                        TransformSource.Data(DataSource.Embedded embeddedSales),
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

    let paramLine: Node<obj> =
        Fuaran.chart
            "filtered-units"
            { Defaults.chart<obj> with
                Kind = ChartKind.Line
                XField = "region"
                YFields = [ "totalUnits" ]
                Exportable = true
                Source =
                    Binding.Transform(
                        TransformSource.Data(DataSource.Embedded embeddedSales),
                        [ Filter(Binary(Ge, Col "units", Param "minUnits"))
                          Filter(InParam(Col "region", "allowedRegions"))
                          Filter(Binary(Gt, Col "revenue", Param "unsetFloor"))
                          GroupBy(
                              [ "region" ],
                              [ { Name = "totalUnits"
                                  Fn = Sum
                                  Of = "units"
                                  Weight = None } ]
                          )
                          Sort [ Slot.Lit "region", Asc ] ],
                        Some
                            [ { Name = "minUnits"
                                From = Binding.State("minUnits", None)
                                Field = None }
                              { Name = "allowedRegions"
                                From = Binding.State("allowedRegions", None)
                                Field = None }
                              { Name = "unsetFloor"
                                From = Binding.State("unsetFloor", None)
                                Field = None } ]
                    ) }

    let paramSources: BindingSources =
        { BindingSources.empty with
            State = Map.ofList [ "minUnits", bx 7; "allowedRegions", bx [ bx "North"; bx "South" ] ] }

    let boundGrid: Node<obj> =
        { Fuaran.chart "ledger-net" Defaults.chart<obj> with
            Kind =
                NodeKind.DataGrid
                    { Defaults.dataGrid<obj> with
                        Exportable = true
                        Columns =
                            [ { Defaults.columnErased<obj> with
                                  Label = "Account"
                                  Field = Some "account" }
                              { Defaults.columnErased<obj> with
                                  Label = "Net"
                                  Field = Some "net" } ]
                        Source =
                            Binding.Transform(
                                TransformSource.Data(DataSource.Embedded embeddedLedger),
                                [ Derive("net", Binary(Sub, Col "gross", Col "tax"))
                                  Project [ "account", "account"; "net", "net" ]
                                  Sort [ Slot.Lit "account", Asc ] ],
                                None
                            ) } }

    let hostQueryChart: Node<obj> =
        Fuaran.chart
            "regional-totals"
            { Defaults.chart<obj> with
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
                          )
                          Sort [ Slot.Lit "region", Asc ] ],
                        None
                    ) }

    let hostQuerySources: BindingSources =
        { BindingSources.empty with
            QueryResults = Map.ofList [ "regional-sales", bx (RowCodec.encodeRows regionalSalesQueryRows) ] }

    [ { Name = "01-embedded-bar-groupby"
        Figure = barGroupBy
        Sources = BindingSources.empty
        Policy = RenderPolicy.defaults
        ExpectSourceDisclosed = true }
      { Name = "02-parameterised-line-filter"
        Figure = paramLine
        Sources = paramSources
        Policy = RenderPolicy.defaults
        ExpectSourceDisclosed = true }
      { Name = "03-bound-grid-derive"
        Figure = boundGrid
        Sources = BindingSources.empty
        Policy = RenderPolicy.defaults
        ExpectSourceDisclosed = true }
      { Name = "04-host-query-result-only"
        Figure = hostQueryChart
        Sources = hostQuerySources
        Policy = RenderPolicy.defaults
        ExpectSourceDisclosed = false }
      { Name = "05-host-query-disclosed"
        Figure = hostQueryChart
        Sources = hostQuerySources
        Policy =
          { RenderPolicy.defaults with
              RecipeSources = Recipe.SourceDisclosure.AllowSources(Set.ofList [ "regional-sales" ]) }
        ExpectSourceDisclosed = true } ]

let private recipeJsonForNode (policy: RenderPolicy) (sources: BindingSources) (node: Node<obj>) : string =
    match node.Kind with
    | NodeKind.Chart spec ->
        match GridExport.chartRecipeJson policy sources spec with
        | Some json -> json
        | None -> failtestf "expected a chart recipe for node '%s'" node.Id
    | NodeKind.DataGrid spec ->
        match GridExport.gridRecipeJson policy sources spec with
        | Some json -> json
        | None -> failtestf "expected a grid recipe for node '%s'" node.Id
    | other -> failtestf "unexpected golden node kind: %A" other

let private goldensDir () : string =
    let outputCopy =
        Path.Combine(AppContext.BaseDirectory, "fixtures", "recipe-goldens")

    if Directory.Exists outputCopy then
        outputCopy
    else
        Path.Combine(__SOURCE_DIRECTORY__, "fixtures", "recipe-goldens")

let private sourceGoldensDir () : string =
    Path.Combine(__SOURCE_DIRECTORY__, "fixtures", "recipe-goldens")

// ─── 1. Pinned canonical recipe goldens (Task 5) ─────────────────────────────

[<Tests>]
let goldenTests =
    testList
        "Phase 2778 — canonical recipe goldens"
        [ test "recipe-goldens directory carries no manifest.json of its own" {
              let dir = sourceGoldensDir ()
              Expect.isTrue (Directory.Exists dir) $"missing golden directory: {dir}"
              Expect.isFalse (File.Exists(Path.Combine(dir, "manifest.json"))) "must hold no manifest.json"
          }

          for c in goldenCases do
              test $"golden {c.Name}: canonical figure wire and recipe bytes match byte-for-byte" {
                  let dir = goldensDir ()
                  let figurePath = Path.Combine(dir, c.Name + ".figure.json")
                  let recipePath = Path.Combine(dir, c.Name + ".recipe.json")

                  Expect.isTrue (File.Exists figurePath) $"missing {figurePath}"
                  Expect.isTrue (File.Exists recipePath) $"missing {recipePath}"

                  let expectedFigure = (File.ReadAllText figurePath).TrimEnd('\r', '\n')
                  let expectedRecipe = (File.ReadAllText recipePath).TrimEnd('\r', '\n')

                  Expect.equal (Generated.encodeNode c.Figure) expectedFigure $"{c.Name}: canonical figure JSON"

                  let decodedFigure =
                      match JsonDecode.decodeNodeObj expectedFigure with
                      | Ok n -> n
                      | Error e -> failtestf "%s: figure did not decode: %A" c.Name e

                  let actualRecipe = recipeJsonForNode c.Policy c.Sources decodedFigure
                  Expect.equal actualRecipe expectedRecipe $"{c.Name}: canonical recipe JSON bytes"
                  Expect.isFalse (actualRecipe.Contains ":null") $"{c.Name}: zero JSON null values"

                  let expectedSpecHash = Recipe.nodeKindSpecHash decodedFigure.Kind

                  match Recipe.decode actualRecipe with
                  | Error e -> failtestf "%s: recipe did not decode: %s" c.Name (Recipe.RecipeFailure.describe e)
                  | Ok parsed ->
                      Expect.equal (Recipe.encode parsed) expectedRecipe $"{c.Name}: decode -> encode round-trip"
                      Expect.equal parsed.Stamp.SpecHash expectedSpecHash $"{c.Name}: specHash matches figure"

                      if c.ExpectSourceDisclosed then
                          Expect.isSome parsed.Source $"{c.Name}: source table disclosed"
                          Expect.isSome parsed.Stamp.SourceFingerprint $"{c.Name}: sourceFingerprint present"

                          Expect.equal
                              (RecipeEval.verifyTextAgainst (Some expectedSpecHash) actualRecipe
                               |> Result.map ignore)
                              (Ok())
                              $"{c.Name}: verifies cleanly"
                      else
                          Expect.isNone parsed.Source $"{c.Name}: host source omitted under ResultOnly"
                          Expect.isNone parsed.Stamp.SourceFingerprint $"{c.Name}: sourceFingerprint omitted"
                          Expect.isFalse (actualRecipe.Contains "ACC-900") $"{c.Name}: sensitive host column absent"

                          match RecipeEval.verifyText actualRecipe with
                          | Error(Recipe.RecipeFailure.UndisclosedSource _) -> ()
                          | other -> failtestf "%s: expected UndisclosedSource, got %A" c.Name other
              } ]

// ─── 2. Transform law corpus re-evaluation (Task 6) ──────────────────────────

type private CorpusVector =
    { Id: string
      Source: Table
      Pipeline: Transform list }

let private jsonText (e: JsonElement) (name: string) : string =
    match e.GetProperty(name).GetString() with
    | null -> failwithf "corpus member '%s' is null" name
    | s -> s

let private corpusVectorsOf (root: string) (file: string) : CorpusVector list =
    use doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "laws", file)))

    [ for v in doc.RootElement.GetProperty("vectors").EnumerateArray() do
          if jsonText v "case" = "evalPipeline" then
              let id = jsonText v "id"
              let input = v.GetProperty "input"

              let source =
                  match ColumnCodec.decode (jsonText input "source") with
                  | Ok(DataSource.Embedded t) -> t
                  | other -> failwithf "%s: source is not an embedded table: %A" id other

              let pipeline =
                  match DataFrameCodec.decodePipeline (jsonText input "pipeline") with
                  | Ok p -> p
                  | Error e -> failwithf "%s: pipeline did not decode: %A" id e

              { Id = file + ":" + id
                Source = source
                Pipeline = pipeline } ]

[<Tests>]
let corpusTests =
    testList
        "Phase 2778 — recipe re-evaluation over the transform law corpus"
        [ testCase
              "every transform-laws and dataframe-parity evalPipeline vector builds, encodes, and re-verifies"
              (fun () ->
                  match Fuaran.Tests.CorpusRoot.tryFind () with
                  | None -> skiptest Fuaran.Tests.CorpusRoot.AbsentSkipReason
                  | Some root ->
                      let vectors =
                          corpusVectorsOf root "transform-laws.json"
                          @ corpusVectorsOf root "dataframe-parity.json"

                      Expect.isNonEmpty vectors "law corpus must contain evalPipeline vectors"

                      for v in vectors do
                          let binding: Binding<Row seq> =
                              Binding.Transform(TransformSource.Data(DataSource.Embedded v.Source), v.Pipeline, None)

                          let reference = DataFrame.evalPipelineInEnv Map.empty v.Pipeline v.Source

                          let built =
                              RecipeEval.build
                                  Recipe.SourceDisclosure.ResultOnly
                                  (Recipe.RecipeSources.ofTable v.Source)
                                  binding

                          match reference, built with
                          | Ok expectedTable, Ok recipe ->
                              Expect.equal
                                  (ColumnCodec.encode (DataSource.Embedded recipe.Result))
                                  (ColumnCodec.encode (DataSource.Embedded expectedTable))
                                  $"{v.Id}: recipe result equals reference evaluation"

                              let json = Recipe.encode recipe

                              match RecipeEval.verifyText json with
                              | Ok verified ->
                                  Expect.equal
                                      (ColumnCodec.encode (DataSource.Embedded verified.Result))
                                      (ColumnCodec.encode (DataSource.Embedded expectedTable))
                                      $"{v.Id}: verified recipe reproduces published table"
                              | Error err ->
                                  failtestf "%s: verifyText failed with %s" v.Id (Recipe.RecipeFailure.describe err)
                          | Error _, Error(Recipe.RecipeBuildRefusal.EvaluationFailed _) -> ()
                          | refOut, builtOut ->
                              failtestf "%s: reference %A and RecipeEval.build %A disagreed" v.Id refOut builtOut) ]

// ─── 3. Typed failure attribution on altered recipes (Task 6) ────────────────

[<Tests>]
let alterationTests =
    let sampleChart =
        { Defaults.chart<obj> with
            Kind = ChartKind.Bar
            XField = "region"
            YFields = [ "totalRevenue" ]
            Exportable = true
            Source =
                Binding.Transform(
                    TransformSource.Data(DataSource.Embedded embeddedSales),
                    [ Filter(Binary(Ge, Col "units", Param "minUnits"))
                      GroupBy(
                          [ "region" ],
                          [ { Name = "totalRevenue"
                              Fn = Sum
                              Of = "revenue"
                              Weight = None } ]
                      )
                      Sort [ Slot.Lit "region", Asc ] ],
                    Some
                        [ { Name = "minUnits"
                            From = Binding.State("minUnits", None)
                            Field = None } ]
                ) }

    let sampleSources: Recipe.RecipeSources =
        { Recipe.RecipeSources.ofTable embeddedSales with
            Env = Map.ofList [ "minUnits", Cell.Int 7 ] }

    let baseRecipe () : Recipe.Recipe =
        match RecipeEval.forChart Recipe.SourceDisclosure.ResultOnly sampleSources sampleChart with
        | Ok r -> r
        | Error e -> failtestf "baseRecipe failed: %s" (Recipe.RecipeBuildRefusal.describe e)

    testList
        "Phase 2778 — altered recipes fail by name"
        [ test "unaltered recipe verifies Ok" {
              let r = baseRecipe ()
              Expect.equal (RecipeEval.verify r) (Ok()) "base recipe verifies"
              Expect.isOk (RecipeEval.verifyText (Recipe.encode r)) "encoded text verifies"
          }

          test "altering source rows fails naming 'source'" {
              let r = baseRecipe ()

              let tamperedSource =
                  decodeEmbeddedTable
                      """{"columns":{"region":{"validity":[true,true],"values":["North","South"]},"revenue":{"validity":[true,true],"values":[999.0,85]},"units":{"validity":[true,true],"values":[10,7]}},"schema":[{"name":"region","type":"string"},{"name":"units","type":"int"},{"name":"revenue","type":"float"}]}"""

              let altered = { r with Source = Some tamperedSource }

              match RecipeEval.verifyText (Recipe.encode altered) with
              | Error(Recipe.RecipeFailure.Source _ as f) ->
                  Expect.equal (Recipe.RecipeFailure.kind f) "source" "names source"
                  Expect.stringContains (Recipe.RecipeFailure.describe f) "source mismatch" "describes source mismatch"
              | other -> failtestf "expected Source failure, got %A" other
          }

          test "altering pipeline steps or active parameters fails naming 'pipeline'" {
              let r = baseRecipe ()

              let alteredPipeline =
                  { r with
                      Pipeline = [ Sort [ Slot.Lit "region", Desc ] ] }

              match RecipeEval.verifyText (Recipe.encode alteredPipeline) with
              | Error(Recipe.RecipeFailure.Pipeline _ as f) ->
                  Expect.equal (Recipe.RecipeFailure.kind f) "pipeline" "names pipeline"

                  Expect.stringContains
                      (Recipe.RecipeFailure.describe f)
                      "pipeline mismatch"
                      "describes pipeline mismatch"
              | other -> failtestf "expected Pipeline failure on step edit, got %A" other

              let alteredParams =
                  { r with
                      Parameters =
                          { r.Parameters with
                              Env = Map.ofList [ "minUnits", Cell.Int 99 ] } }

              match RecipeEval.verifyText (Recipe.encode alteredParams) with
              | Error(Recipe.RecipeFailure.Pipeline _) -> ()
              | other -> failtestf "expected Pipeline failure on parameter edit, got %A" other

              // Also test an evaluation-time pipeline error with a matching pipelineHash:
              let badStep = [ Filter(Binary(Gt, Col "nonexistent_col", Lit(Cell.Int 0))) ]

              let restampedBadPipeline =
                  { r with
                      Pipeline = badStep
                      Stamp =
                          { r.Stamp with
                              PipelineHash = Recipe.pipelineHashOf badStep r.Parameters } }

              match RecipeEval.verify restampedBadPipeline with
              | Error(Recipe.RecipeFailure.Pipeline _ as f) ->
                  Expect.stringContains (Recipe.RecipeFailure.describe f) "reference evaluation refused" "eval refusal"
              | other -> failtestf "expected Pipeline failure on eval refusal, got %A" other
          }

          test "altering result rows fails naming 'result'" {
              let r = baseRecipe ()

              let tamperedResult =
                  decodeEmbeddedTable
                      """{"columns":{"region":{"validity":[true,true],"values":["North","South"]},"totalRevenue":{"validity":[true,true],"values":[999999.0,200.0]}},"schema":[{"name":"region","type":"string"},{"name":"totalRevenue","type":"float"}]}"""

              let altered = { r with Result = tamperedResult }

              match RecipeEval.verifyText (Recipe.encode altered) with
              | Error(Recipe.RecipeFailure.Result _ as f) ->
                  Expect.equal (Recipe.RecipeFailure.kind f) "result" "names result"
                  Expect.stringContains (Recipe.RecipeFailure.describe f) "result mismatch" "describes result mismatch"
              | other -> failtestf "expected Result failure, got %A" other
          }

          test "altering stamp versions, digests, or expected specHash fails naming 'stamp'" {
              let r = baseRecipe ()

              let badEvalVer =
                  { r with
                      Stamp =
                          { r.Stamp with
                              EvaluatorVersion = "pipeline-eval@99" } }

              let badLowVer =
                  { r with
                      Stamp =
                          { r.Stamp with
                              LoweringVersion = "chart-lowering@99" } }

              let badSpecDigest =
                  { r with
                      Stamp =
                          { r.Stamp with
                              SpecHash = "sha256:not-hex" } }

              let missingSourceFp =
                  { r with
                      Stamp =
                          { r.Stamp with
                              SourceFingerprint = None } }

              for candidate in [ badEvalVer; badLowVer; badSpecDigest; missingSourceFp ] do
                  match RecipeEval.verify candidate with
                  | Error(Recipe.RecipeFailure.Stamp _ as f) ->
                      Expect.equal (Recipe.RecipeFailure.kind f) "stamp" "names stamp"
                  | other -> failtestf "expected Stamp failure, got %A" other

              let otherHash = "sha256:" + String.replicate 64 "0"

              match RecipeEval.verifyTextAgainst (Some otherHash) (Recipe.encode r) with
              | Error(Recipe.RecipeFailure.Stamp _ as f) ->
                  Expect.stringContains
                      (Recipe.RecipeFailure.describe f)
                      "expected figure specHash"
                      "names specHash mismatch"
              | other -> failtestf "expected Stamp failure on specHash mismatch, got %A" other
          }

          test "malformed JSON, wrong $type, extra fields, and JSON nulls fail as 'invalid-format'" {
              for bad in
                  [ "{not json"
                    """{"$type":"WrongType","parameters":{},"pipeline":[],"result":{"columns":{},"schema":[]},"stamp":{"evaluatorVersion":"pipeline-eval@1","loweringVersion":"chart-lowering@1","pipelineHash":"sha256:0000000000000000000000000000000000000000000000000000000000000000","specHash":"sha256:0000000000000000000000000000000000000000000000000000000000000000"}}"""
                    """{"$type":"FuaranRecipeV1","extra":1}"""
                    """{"$type":"FuaranRecipeV1","source":null}""" ] do
                  match RecipeEval.verifyText bad with
                  | Error(Recipe.RecipeFailure.InvalidFormat _ as f) ->
                      Expect.equal (Recipe.RecipeFailure.kind f) "invalid-format" "names invalid-format"
                  | other -> failtestf "expected InvalidFormat for '%s', got %A" bad other
          } ]

// ─── 4. Disclosure rules, secondary Ref joins, Expr, and D99 (Tasks 1, 2, 6) ─

[<Tests>]
let disclosureAndWithheldTests =
    let targetsTable =
        decodeEmbeddedTable
            """{"columns":{"region":{"validity":[true,true],"values":["North","South"]},"target":{"validity":[true,true],"values":[250.0,150.0]}},"schema":[{"name":"region","type":"string"},{"name":"target","type":"float"}]}"""

    testList
        "Phase 2778 — host-resolved source disclosure and D99 redaction"
        [ test "Binding.Expr builds an inline recipe over Derivation.exprFrame and verifies" {
              let binding: Binding<float> =
                  Binding.Expr(
                      Binary(Mul, Param "rate", Lit(Cell.Float 4.0)),
                      Some
                          [ { Name = "rate"
                              From = Binding.State("rate", None)
                              Field = None } ]
                  )

              let sources =
                  { Recipe.RecipeSources.ofTable Table.empty with
                      Env = Map.ofList [ "rate", Cell.Float 2.5 ] }

              match RecipeEval.build Recipe.SourceDisclosure.ResultOnly sources binding with
              | Error e -> failtestf "Expr recipe failed: %s" (Recipe.RecipeBuildRefusal.describe e)
              | Ok r ->
                  Expect.isSome r.Source "Expr unit frame is inline and disclosed"
                  Expect.equal r.Stamp.LoweringVersion Recipe.bindingLoweringVersion "standalone lowering version"
                  Expect.isOk (RecipeEval.verifyText (Recipe.encode r)) "Expr recipe verifies"
          }

          test "a non-pipeline binding is refused with NoPipeline" {
              let staticBinding: Binding<Row seq> = Binding.Static(Some Seq.empty)
              Expect.isFalse (Recipe.hasPipeline staticBinding) "Static has no pipeline"

              match
                  RecipeEval.build
                      Recipe.SourceDisclosure.AllowAll
                      (Recipe.RecipeSources.ofTable Table.empty)
                      staticBinding
              with
              | Error(Recipe.RecipeBuildRefusal.NoPipeline _) -> ()
              | other -> failtestf "expected NoPipeline, got %A" other
          }

          test "TransformSource.Data(Ref) and secondary Join(Ref) obey per-source disclosure" {
              let joinBinding: Binding<Row seq> =
                  Binding.Transform(
                      TransformSource.Data(DataSource.Ref "sales"),
                      [ GroupBy(
                            [ "region" ],
                            [ { Name = "actual"
                                Fn = Sum
                                Of = "revenue"
                                Weight = None } ]
                        )
                        Join(DataSource.Ref "targets", [ "region", "region" ], Inner)
                        Sort [ Slot.Lit "region", Asc ] ],
                      None
                  )

              let sources: Recipe.RecipeSources =
                  { Recipe.RecipeSources.ofHostTable "sales" embeddedSales with
                      Resolve =
                          fun name ->
                              if name = "sales" then Ok embeddedSales
                              elif name = "targets" then Ok targetsTable
                              else DataFrame.noResolve name }

              // 1. Default ResultOnly -> neither 'sales' nor 'targets' disclosed
              let rDefault =
                  match RecipeEval.build Recipe.SourceDisclosure.ResultOnly sources joinBinding with
                  | Ok r -> r
                  | Error e -> failtestf "%s" (Recipe.RecipeBuildRefusal.describe e)

              Expect.isNone rDefault.Source "ResultOnly omits primary source"
              Expect.isTrue (Map.isEmpty rDefault.Sources) "ResultOnly omits secondary Ref sources"

              // 2. Only 'sales' allowed, 'targets' still restricted -> still result-only!
              let rPartial =
                  match
                      RecipeEval.build
                          (Recipe.SourceDisclosure.AllowSources(Set.ofList [ "sales" ]))
                          sources
                          joinBinding
                  with
                  | Ok r -> r
                  | Error e -> failtestf "%s" (Recipe.RecipeBuildRefusal.describe e)

              Expect.isNone rPartial.Source "partial grant never leaks partial join inputs"
              Expect.isTrue (Map.isEmpty rPartial.Sources) "secondary Ref still withheld"

              // 3. Both 'sales' and 'targets' allowed -> full recipe with 'source' and 'sources.targets', verifies offline!
              let rBoth =
                  match
                      RecipeEval.build
                          (Recipe.SourceDisclosure.AllowSources(Set.ofList [ "sales"; "targets" ]))
                          sources
                          joinBinding
                  with
                  | Ok r -> r
                  | Error e -> failtestf "%s" (Recipe.RecipeBuildRefusal.describe e)

              Expect.isSome rBoth.Source "primary source disclosed when both permitted"
              Expect.isTrue (Map.containsKey "targets" rBoth.Sources) "secondary Ref disclosed in sources"
              let encoded = Recipe.encode rBoth
              Expect.isOk (RecipeEval.verifyText encoded) "join recipe with disclosed sources verifies offline"
          }

          test
              "D99: chart with withheldField over embedded table offers no recipe; over host source redacts withheld values and withholds raw inputs" {
              let withheldInput =
                  decodeEmbeddedTable
                      """{"columns":{"region":{"validity":[true,true],"values":["North","SmallIsland"]},"secret":{"validity":[true,true],"values":[500.0,7777.0]},"suppressed":{"validity":[true,true],"values":[false,true]}},"schema":[{"name":"region","type":"string"},{"name":"secret","type":"float"},{"name":"suppressed","type":"bool"}]}"""

              let inlineWithheldChart =
                  { Defaults.chart<obj> with
                      Kind = ChartKind.Bar
                      XField = "region"
                      YFields = [ "secret" ]
                      WithheldField = Some "suppressed"
                      Exportable = true
                      Source =
                          Binding.Transform(
                              TransformSource.Data(DataSource.Embedded withheldInput),
                              [ Sort [ Slot.Lit "region", Asc ] ],
                              None
                          ) }

              Expect.isFalse (Recipe.canOfferForChart inlineWithheldChart) "D99 clause 4 forbids inline withheld recipe"

              match
                  RecipeEval.forChart
                      Recipe.SourceDisclosure.AllowAll
                      (Recipe.RecipeSources.ofTable withheldInput)
                      inlineWithheldChart
              with
              | Error Recipe.RecipeBuildRefusal.WithheldSourceInSpec -> ()
              | other -> failtestf "expected WithheldSourceInSpec, got %A" other

              let hostWithheldChart =
                  { inlineWithheldChart with
                      Source =
                          Binding.Transform(
                              TransformSource.Data(DataSource.Ref "governed"),
                              [ Sort [ Slot.Lit "region", Asc ] ],
                              None
                          ) }

              match
                  RecipeEval.forChart
                      Recipe.SourceDisclosure.AllowAll
                      (Recipe.RecipeSources.ofHostTable "governed" withheldInput)
                      hostWithheldChart
              with
              | Error e ->
                  failtestf "expected redacted result-only recipe, got %s" (Recipe.RecipeBuildRefusal.describe e)
              | Ok r ->
                  Expect.isNone r.Source "raw inputs withheld when output holds a suppressed row, even under AllowAll"
                  let json = Recipe.encode r
                  Expect.isFalse (json.Contains "7777") "suppressed number 7777 never reaches the recipe JSON"
                  Expect.isTrue (json.Contains "500") "released number 500 stays in result"
          } ]

// ─── 5. Server SSR renderer links, policy switch, and size limit (Task 3) ───

let private serverRenderWith (policy: RenderPolicy) (sources: BindingSources) (node: Node<obj>) : string =
    Fuaran.UI.Renderer.Server.Render.renderWithPolicy policy Fuaran.UI.Renderer.Server.Registry.empty sources node

let private extractDataHref (prefix: string) (html: string) : string option =
    let marker = "href=\"" + prefix
    let at = html.IndexOf(marker, StringComparison.Ordinal)

    if at < 0 then
        None
    else
        let start = at + marker.Length
        let stop = html.IndexOf('"', start)
        Some(Uri.UnescapeDataString(html.Substring(start, stop - start)))

[<Tests>]
let serverRendererTests =
    testList
        "Phase 2778 — server renderer recipe link, policy switch, and 256 KiB inline limit"
        [ test "an exportable computed chart and bound grid emit both CSV and verifiable recipe links" {
              for c in goldenCases |> List.take 3 do
                  let html = serverRenderWith c.Policy c.Sources c.Figure
                  Expect.stringContains html $"download=\"{c.Figure.Id}.csv\"" $"{c.Name}: CSV download attribute"

                  Expect.stringContains
                      html
                      $"download=\"{c.Figure.Id}.recipe.json\""
                      $"{c.Name}: recipe download attribute"

                  match extractDataHref "data:application/json;charset=utf-8," html with
                  | None -> failtestf "%s: missing data:application/json recipe link in %s" c.Name html
                  | Some recipeText ->
                      let specHash = Recipe.nodeKindSpecHash c.Figure.Kind

                      Expect.isOk
                          (RecipeEval.verifyTextAgainst (Some specHash) recipeText)
                          $"{c.Name}: inline SSR recipe verifies against figure specHash"
          }

          test "a host-resolved chart's SSR link obeys RenderPolicy.RecipeSources" {
              let resultOnlyCase = goldenCases[3]
              let disclosedCase = goldenCases[4]

              let htmlDefault =
                  serverRenderWith resultOnlyCase.Policy resultOnlyCase.Sources resultOnlyCase.Figure

              match extractDataHref "data:application/json;charset=utf-8," htmlDefault with
              | None -> failtest "expected result-only recipe link"
              | Some json ->
                  Expect.isFalse (json.Contains "ACC-900") "raw host rows never leaked under default policy"

                  match RecipeEval.verifyText json with
                  | Error(Recipe.RecipeFailure.UndisclosedSource _) -> ()
                  | other -> failtestf "expected UndisclosedSource, got %A" other

              let htmlDisclosed =
                  serverRenderWith disclosedCase.Policy disclosedCase.Sources disclosedCase.Figure

              match extractDataHref "data:application/json;charset=utf-8," htmlDisclosed with
              | None -> failtest "expected disclosed recipe link"
              | Some json ->
                  Expect.isTrue (json.Contains "ACC-9001") "disclosed source carries input columns when allowed"
                  Expect.isOk (RecipeEval.verifyText json) "disclosed SSR recipe verifies"
          }

          test "RenderPolicy.ReaderExport = Refuse and Exportable = false emit zero recipe controls or bytes" {
              let c = goldenCases[0]

              let refusedPolicy =
                  { RenderPolicy.defaults with
                      ReaderExport = ReaderExportPolicy.Refuse }

              let htmlRefused = serverRenderWith refusedPolicy c.Sources c.Figure
              Expect.isFalse (htmlRefused.Contains "fuaran-grid-export") "no export control under Refuse"
              Expect.isFalse (htmlRefused.Contains "data:text/csv") "no inline CSV under Refuse"
              Expect.isFalse (htmlRefused.Contains "data:application/json") "no inline recipe under Refuse"

              let undeclared =
                  match c.Figure.Kind with
                  | NodeKind.Chart s ->
                      { c.Figure with
                          Kind = NodeKind.Chart { s with Exportable = false } }
                  | _ -> c.Figure

              Expect.equal
                  (serverRenderWith RenderPolicy.defaults c.Sources undeclared)
                  htmlRefused
                  "Exportable = false renders byte-identically to Refuse"
          }

          test
              "above GridExport.inlineByteLimit (256 KiB) the SSR recipe link is omitted while a small CSV link still renders" {
              // Build an embedded table with a large padded note column (> 262,144 UTF-8 bytes)
              // that aggregates down to a 1-row, 20-byte CSV summary!
              let pad = String('x', 70000)

              let bigSource: Table =
                  { Schema =
                      [ Field.create "k" StringType
                        Field.create "v" FloatType
                        Field.create "blob" StringType ]
                    Columns =
                      [ Column.ofStrs "k" (Vector.ofList [ "A"; "A"; "A"; "A" ]) AllValid
                        Column.ofFloats "v" (Vector.ofList [ 1.0; 2.0; 3.0; 4.0 ]) AllValid
                        Column.ofStrs "blob" (Vector.ofList [ pad; pad; pad; pad ]) AllValid ] }

              let bigChart =
                  Fuaran.chart
                      "big-source-small-csv"
                      { Defaults.chart<obj> with
                          Kind = ChartKind.Bar
                          XField = "k"
                          YFields = [ "total" ]
                          Exportable = true
                          Source =
                              Binding.Transform(
                                  TransformSource.Data(DataSource.Embedded bigSource),
                                  [ GroupBy(
                                        [ "k" ],
                                        [ { Name = "total"
                                            Fn = Sum
                                            Of = "v"
                                            Weight = None } ]
                                    ) ],
                                  None
                              ) }

              let html = serverRenderWith RenderPolicy.defaults BindingSources.empty bigChart

              Expect.stringContains
                  html
                  "download=\"big-source-small-csv.csv\""
                  "tiny aggregated CSV stays within limit"

              Expect.isFalse
                  (html.Contains "big-source-small-csv.recipe.json")
                  "oversized >256 KiB recipe link is omitted on SSR"

              Expect.isFalse (html.Contains "data:application/json") "no oversized inline JSON bytes"
          } ]
