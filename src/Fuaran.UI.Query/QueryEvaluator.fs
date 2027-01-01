namespace Fuaran.UI

// ============================================================================
//  Phase 2539 — opt-in local pipeline evaluator over `Fuaran.Compute.DataFrame`.
//
//  `Fuaran.UI` core carries the Compute algebra types, wire codec, and static
//  schema walk without calling `DataFrame.evalPipeline*` or `DataFrame.evalPrepared`.
//  This package owns the reference evaluator callers:
//
//    - `QueryEvaluator`: the pinned `DataFrame` reference evaluator facade
//      (`reference : Derivation.PipelineEvaluator`, `evalPipeline`,
//      `evalPipelineWithInEnv`, `evalPrepared`, `toTable`, `errorString`,
//      `noResolve`). Also serves as the dynamic-import target for browser hosts
//      loading evaluation on demand (Phase 3359).
//    - `DerivationEval`: step-by-step derivation table tracing bound to
//      `QueryEvaluator.reference`.
//    - `RecipeEval`: `FuaranRecipeV1` build and offline verification bound to
//      `QueryEvaluator.reference`.
//    - `QueryRefine` (sibling file): local refinement over fetched rows +
//      re-typing against the refined schema.
//
//  Fable-portable (ships `fable/` sources).
// ============================================================================

open Fuaran.Core
open Fuaran.Compute
open Fuaran.UI.Types

/// Opt-in reference evaluator facade over `Fuaran.Compute.DataFrame` (Phase 2539).
[<RequireQualifiedAccess>]
module QueryEvaluator =

    /// Function record carrying the reference evaluator operations for single-value
    /// dynamic `import()` in Fable browser hosts (`Fuaran.UI.Renderer.ComputeHost`,
    /// Phase 3359).
    type EvaluatorBundle =
        { Prepare: Table -> Prepared
          ToTable: Prepared -> Table
          EvalPrepared:
              (string -> Result<Table, EvalError>)
                  -> Map<string, Cell>
                  -> Transform list
                  -> Prepared
                  -> Result<Table, EvalError>
          EvalPipeline:
              (string -> Result<Table, EvalError>)
                  -> Map<string, Cell>
                  -> Transform list
                  -> Table
                  -> Result<Table, EvalError>
          FormatError: EvalError -> string }

    /// Default `Ref` resolver refusing every reference as `EvalError.UnresolvedSource`.
    let noResolve: string -> Result<Table, EvalError> = DataFrame.noResolve

    /// Format an `EvalError` using the pinned reference evaluator's formatter.
    let errorString (e: EvalError) : string = DataFrame.errorString e

    /// Prepare `input` once for repeated pipeline evaluations (`DataFrame.prepare`).
    let prepare (input: Table) : Prepared = DataFrame.prepare input

    /// Evaluate `pipeline` over `input` in the empty environment with no `Ref` sources.
    let evalPipeline (pipeline: Transform list) (input: Table) : Result<Table, EvalError> =
        DataFrame.evalPipeline pipeline input

    /// Evaluate `pipeline` over `input` with `resolve` for `Ref` sources and scalar `env`.
    let evalPipelineWithInEnv
        (resolve: string -> Result<Table, EvalError>)
        (env: Map<string, Cell>)
        (pipeline: Transform list)
        (input: Table)
        : Result<Table, EvalError> =
        DataFrame.evalPipelineWithInEnv resolve env pipeline input

    /// Evaluate `pipeline` over a `Prepared` source with `resolve` and scalar `env`.
    let evalPrepared
        (resolve: string -> Result<Table, EvalError>)
        (env: Map<string, Cell>)
        (pipeline: Transform list)
        (prepared: Prepared)
        : Result<Table, EvalError> =
        DataFrame.evalPrepared resolve env pipeline prepared

    /// Project a `Prepared` source back to a `Table`.
    let toTable (prepared: Prepared) : Table = DataFrame.toTable prepared

    /// Single-value bundle of the reference evaluator operations for browser
    /// dynamic `import()` (`importValueDynamic QueryEvaluator.bundle`, Phase 3359).
    let bundle: EvaluatorBundle =
        { Prepare = prepare
          ToTable = toTable
          EvalPrepared = evalPrepared
          EvalPipeline = evalPipelineWithInEnv
          FormatError = errorString }

    /// The pinned reference `Derivation.PipelineEvaluator`, returning formatted
    /// error strings on refusal.
    let reference: Derivation.PipelineEvaluator =
        fun resolve env pipeline input ->
            DataFrame.evalPipelineWithInEnv resolve env pipeline input
            |> Result.mapError DataFrame.errorString

/// Derivation tracing bound to `QueryEvaluator.reference` (Phase 2539).
/// For schema-only tracing with no evaluator dependency, call `Derivation.traceSchema`.
[<RequireQualifiedAccess>]
module DerivationEval =

    /// How `binding` was computed over `sources`, evaluating step tables with
    /// the pinned reference evaluator when `rows` is `Some`.
    let trace
        (rows: int option)
        (sources: Derivation.DerivationSources)
        (binding: Binding<'T>)
        : Result<Derivation.DerivationTrace, Derivation.DerivationRefusal> =
        Derivation.traceWith QueryEvaluator.reference rows sources binding

/// `FuaranRecipeV1` build and offline verification bound to
/// `QueryEvaluator.reference` (Phase 2539).
[<RequireQualifiedAccess>]
module RecipeEval =

    /// Build a recipe for `subject` and `binding` over `sources` under `disclosure` (D103).
    let buildFor<'T, 'Msg>
        (disclosure: Recipe.SourceDisclosure)
        (subject: Recipe.RecipeSubject<'Msg>)
        (sources: Recipe.RecipeSources)
        (binding: Binding<'T>)
        : Result<Recipe.Recipe, Recipe.RecipeBuildRefusal> =
        Recipe.buildForWith QueryEvaluator.reference disclosure subject sources binding

    /// Build a standalone recipe from `binding` and `sources` under `disclosure`.
    let build<'T>
        (disclosure: Recipe.SourceDisclosure)
        (sources: Recipe.RecipeSources)
        (binding: Binding<'T>)
        : Result<Recipe.Recipe, Recipe.RecipeBuildRefusal> =
        Recipe.buildWith QueryEvaluator.reference disclosure sources binding

    /// Build a recipe for a `Chart` figure over `sources` under `disclosure`.
    let forChart<'Msg>
        (disclosure: Recipe.SourceDisclosure)
        (sources: Recipe.RecipeSources)
        (spec: ChartSpec<'Msg>)
        : Result<Recipe.Recipe, Recipe.RecipeBuildRefusal> =
        Recipe.forChartWith QueryEvaluator.reference disclosure sources spec

    /// Build a recipe for a bound `DataGrid` figure over `sources` under `disclosure`.
    let forGrid<'Msg>
        (disclosure: Recipe.SourceDisclosure)
        (sources: Recipe.RecipeSources)
        (spec: DataGridSpec<'Msg>)
        : Result<Recipe.Recipe, Recipe.RecipeBuildRefusal> =
        Recipe.forGridWith QueryEvaluator.reference disclosure sources spec

    /// Verify a decoded `Recipe`, optionally holding `stamp.specHash` against
    /// `expectedSpecHash` from a figure node (D103).
    let verifyAgainst (expectedSpecHash: string option) (recipe: Recipe.Recipe) : Result<unit, Recipe.RecipeFailure> =
        Recipe.verifyAgainstWith QueryEvaluator.reference expectedSpecHash recipe

    /// Verify a decoded `Recipe` by re-evaluating its pipeline over its source rows (D103).
    let verify (recipe: Recipe.Recipe) : Result<unit, Recipe.RecipeFailure> =
        Recipe.verifyWith QueryEvaluator.reference recipe

    /// Decode and verify a JSON recipe document, optionally checking `expectedSpecHash`.
    let verifyTextAgainst
        (expectedSpecHash: string option)
        (text: string)
        : Result<Recipe.Recipe, Recipe.RecipeFailure> =
        Recipe.verifyTextAgainstWith QueryEvaluator.reference expectedSpecHash text

    /// Decode and verify a JSON recipe document.
    let verifyText (text: string) : Result<Recipe.Recipe, Recipe.RecipeFailure> =
        Recipe.verifyTextWith QueryEvaluator.reference text
