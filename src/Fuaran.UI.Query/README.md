# Fuaran.UI.Query

Opt-in local pipeline evaluator for Fuaran UI (Phase 2539).

`Fuaran.UI` core carries the Compute algebra types, wire codec (`DataFrameCodec`), and static schema walk (`SchemaWalk`) without calling `Fuaran.Compute.DataFrame.evalPipeline*` or `DataFrame.evalPrepared`. Hosts that only decode, validate, or inspect trees never pull the reference evaluator closure into their bundle.

Add `Fuaran.UI.Query` when a host evaluates `Fuaran.Compute.Transform` pipelines locally:

- **`Fuaran.UI.QueryRefine`** — `refineLocally`, `RefineError`: apply a local refinement pipeline over already-fetched rows and re-type the dashboard against the refined schema.
- **`Fuaran.UI.QueryEvaluator`** — `reference : Derivation.PipelineEvaluator`, `evalPipeline`, `evalPipelineWithInEnv`, `evalPrepared`, `toTable`, `errorString`, `noResolve`: the pinned reference evaluator facade over `Fuaran.Compute.DataFrame`.
- **`Fuaran.UI.DerivationEval`** — `trace`: evaluate step-by-step derivation tables using `QueryEvaluator.reference` (delegates to `Derivation.traceWith`).
- **`Fuaran.UI.RecipeEval`** — `buildFor`, `build`, `forChart`, `forGrid`, `verifyAgainst`, `verify`, `verifyTextAgainst`, `verifyText`: build and verify `FuaranRecipeV1` documents using `QueryEvaluator.reference` (delegates to `Recipe.*With`).

Fable-portable (`fable/` sources packed). Apache-2.0 licensed.
