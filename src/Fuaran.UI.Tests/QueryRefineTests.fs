module Fuaran.UI.Tests.QueryRefineTests

// Phase 324 task 4 — client-side refinement = local data, not round-trips.
// Proves a follow-on tweak (sort / filter / regroup) applies through the
// Fuaran.Compute.DataFrame evaluator over the already-fetched rows with ZERO
// re-query and ZERO LLM call, and that a refinement which changes the schema is
// re-typed against the dashboard (the 323 thread) before re-render.
//
// .NET pipeline (Expecto). DataFrame.evalPipeline is the pinned cross-host
// evaluator, so the refinement resolves identically in the fuaran-live fable-host.

open Expecto
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.QuerySource
open Fuaran.UI.QueryRefine
open Fuaran.UI.QueryBinding
open Fuaran.Core
open Fuaran.Compute

// ─── fixtures ────────────────────────────────────────────────────────────────

let private metricBoundTo (id: string) (col: string) : Node<obj> =
    Fuaran.metric
        id
        { Defaults.metric with
            Value = binding.query col (fun (x: float) -> x) }

/// revenue (Float) + category (String), three rows.
let private salesTable: Table =
    { Schema = [ Field.create "revenue" FloatType; Field.create "category" StringType ]
      Columns =
        [ Column.ofFloats "revenue" (Vector.ofList [ 30.0; 10.0; 50.0 ]) AllValid
          Column.ofStrs "category" (Vector.ofList [ "books"; "toys"; "games" ]) AllValid ] }

let private run (a: Async<'T>) : 'T = Async.RunSynchronously a

// ─── the fast-path ───────────────────────────────────────────────────────────

let private fastPathTests =
    testList
        "local refinement (fast-path)"
        [ testCase "sort descending refines locally, schema unchanged, dashboard still types"
          <| fun _ ->
              let dashboard = metricBoundTo "m1" "revenue"

              match refineLocally salesTable [ Sort [ Fuaran.Compute.Slot.Lit "revenue", Desc ] ] dashboard with
              | Ok(refined, tree) ->
                  Expect.equal refined.Schema salesTable.Schema "schema unchanged by a sort"
                  Expect.equal (Table.rowCount refined) 3 "all rows retained"
                  Expect.equal tree.Id "m1" "dashboard still valid → render it"
              | Error e -> failtestf "expected Ok, got %s" (RefineError.message e)

          testCase "filter refines locally to fewer rows, dashboard still types"
          <| fun _ ->
              let dashboard = metricBoundTo "m1" "revenue"
              let keepBig = [ Filter(Binary(Gt, Col "revenue", Lit(Float 20.0))) ]

              match refineLocally salesTable keepBig dashboard with
              | Ok(refined, _) -> Expect.equal (Table.rowCount refined) 2 "two rows above 20"
              | Error e -> failtestf "expected Ok, got %s" (RefineError.message e)

          testCase "a schema-changing refinement that drops a bound column is a typed defect (not a wrong render)"
          <| fun _ ->
              // Project to category only — revenue is dropped; the Metric binds revenue.
              let dashboard = metricBoundTo "m1" "revenue"
              let dropRevenue = [ Project [ "category", "category" ] ]

              match refineLocally salesTable dropRevenue dashboard with
              | Error(RefineError.TypeMismatch [ d ]) ->
                  Expect.equal d.Code ColumnAbsentCode "FUARAN067 — revenue gone after the refinement"
                  Expect.equal d.Location.Column "revenue" "names the now-absent column"
              | other -> failtestf "expected a TypeMismatch RefineError, got %A" other

          testCase "a refinement over an unknown column is a typed Eval error"
          <| fun _ ->
              let dashboard = metricBoundTo "m1" "revenue"
              let bad = [ Filter(Binary(Gt, Col "nonexistent", Lit(Float 1.0))) ]

              match refineLocally salesTable bad dashboard with
              | Error(RefineError.Eval(UnknownColumn(name, _))) ->
                  Expect.equal name "nonexistent" "names the unknown column"
              | other -> failtestf "expected an Eval RefineError, got %A" other ]

// ─── the zero-re-query property ──────────────────────────────────────────────

let private zeroRequeryTests =
    testList
        "zero re-query / zero LLM"
        [ testCase "after one resolve, N local refinements cost zero additional source calls"
          <| fun _ ->
              let calls = ref 0

              let src =
                  { new IClientQuerySource with
                      member _.Resolve(_request, schemaOnly) =
                          async {
                              calls.Value <- calls.Value + 1

                              return
                                  Ok(
                                      if schemaOnly then
                                          QueryResolution.SchemaOnly salesTable.Schema
                                      else
                                          QueryResolution.WithRows salesTable
                                  )
                          } }

              let dashboard = metricBoundTo "m1" "revenue"
              let request = QueryRequest.Dialect "select revenue, category from sales"

              match run (resolveAndCheck src request false dashboard) with
              | Ok(_, QueryResolution.WithRows rows) ->
                  // Two follow-on refinements — both local, neither touches the source.
                  Expect.isOk
                      (refineLocally rows [ Sort [ Fuaran.Compute.Slot.Lit "revenue", Desc ] ] dashboard)
                      "sort is local"

                  Expect.isOk
                      (refineLocally rows [ Filter(Binary(Gt, Col "revenue", Lit(Float 20.0))) ] dashboard)
                      "filter is local"

                  Expect.equal calls.Value 1 "exactly one source call — refinements never re-query"
              | other -> failtestf "expected Ok WithRows, got %A" other ]

// ─── Phase 2539: Fuaran.UI core carries zero DataFrame.evalPipeline* calls ───

let private coreBoundaryTests =
    testList
        "Phase 2539 — Fuaran.UI core evaluator boundary"
        [ testCase "no .fs file in src/Fuaran.UI calls DataFrame.evalPipeline* or DataFrame.evalPrepared"
          <| fun _ ->
              let uiDir =
                  System.IO.Path.GetFullPath(System.IO.Path.Combine(__SOURCE_DIRECTORY__, "..", "Fuaran.UI"))

              Expect.isTrue (System.IO.Directory.Exists uiDir) $"expected src/Fuaran.UI at {uiDir}"

              let forbidden =
                  [ "DataFrame.evalPipeline"
                    "DataFrame.evalPipelineWithInEnv"
                    "DataFrame.evalPrepared"
                    "DataFrame.noResolve"
                    "DataFrame.errorString" ]

              let offenders =
                  System.IO.Directory.GetFiles(uiDir, "*.fs", System.IO.SearchOption.TopDirectoryOnly)
                  |> Array.collect (fun path ->
                      let fileName = System.IO.Path.GetFileName path

                      System.IO.File.ReadAllLines path
                      |> Array.mapi (fun idx line -> idx + 1, line)
                      |> Array.choose (fun (lineNo, line) ->
                          let trimmed = line.TrimStart()

                          if trimmed.StartsWith("//") then
                              None
                          else
                              forbidden
                              |> List.tryFind (fun tok -> line.Contains(tok, System.StringComparison.Ordinal))
                              |> Option.map (fun tok -> sprintf "%s:%d references %s" fileName lineNo tok)))

              Expect.isEmpty
                  offenders
                  ("Fuaran.UI core must not call DataFrame evaluator entry points (Phase 2539); found: "
                   + String.concat "; " offenders)

          testCase "Derivation.traceSchema traces static schema without calling any pipeline evaluator"
          <| fun _ ->
              let binding: Binding<obj seq> =
                  Binding.Transform(
                      TransformSource.Data(Embedded salesTable),
                      [ Filter(Binary(Gt, Col "revenue", Lit(Float 20.0))) ],
                      None
                  )

              match Derivation.traceSchema (Derivation.DerivationSources.ofTable salesTable) binding with
              | Ok trace ->
                  Expect.equal trace.Steps.Length 1 "one step traced"
                  Expect.isNone trace.Input.Table "input table omitted in schema-only trace"
                  Expect.isNone trace.Steps[0].Output.Table "step table omitted in schema-only trace"
              | Error refusal -> failtestf "expected schema trace, got %A" refusal ]

[<Tests>]
let tests =
    testList "Phase 324 — client-side refinement" [ fastPathTests; zeroRequeryTests; coreBoundaryTests ]
