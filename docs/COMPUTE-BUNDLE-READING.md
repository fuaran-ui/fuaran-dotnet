# Compute bundle cost reading (Phase 2539)

Where a Fable client bundle spends its `Fuaran.Compute.*` and `Fuaran.Core.Column` bytes — split into
types-and-codec versus pipeline evaluation — measured before and after moving the reference evaluator
callers out of `Fuaran.UI` core into the opt-in `Fuaran.UI.Query` package.

This page sits beside [`CLIENT-RENDER-COST.md`](CLIENT-RENDER-COST.md) (which measures client render time)
and provides the bundle-byte attribution for Phase 2539, Phase 3359, and the downstream `fuaran-core-compute`
package-split follow-up.

## Decisions

1. **Package split (`Fuaran.UI` -> `Fuaran.UI.Query`): GO.** Across all measured surfaces on
   `Fuaran.Compute.DataFrame` 0.58.0 + `Fuaran.Core.Column` 0.49.2, the evaluator closure
   (`DataFrame.evalPipeline*` + `Frame` + `EvalSupport` + `Column.fs` + `Regression` + `Elementary` +
   `LinearAlgebra` + `Solvers` + `Distributions`) accounts for **308,505 bytes minified (93,943 bytes gzipped)**
   above types-and-codec alone (**76% of the Compute + Column weight**), and **267,529 bytes minified
   (82,363 bytes gzipped)** above types-and-codec plus `SchemaWalk`.
   - Every direct `DataFrame.evalPipeline*` / `DataFrame.evalPrepared` / `DataFrame.noResolve` /
     `DataFrame.errorString` call has been removed from `src/Fuaran.UI/*.fs`:
     - `QueryRefine.fs` (`Fuaran.UI.QueryRefine`) moved into the opt-in `Fuaran.UI.Query` package with its
       module name preserved.
     - `Derivation.fs` now separates static schema tracing (`Derivation.traceSchema`) from evaluator-backed
       table tracing (`Derivation.traceWith : PipelineEvaluator -> ...`), with `Fuaran.UI.DerivationEval.trace`
       in `Fuaran.UI.Query` supplying `QueryEvaluator.reference`.
     - `Recipe.fs` now takes an injected `Derivation.PipelineEvaluator` (`buildForWith`, `buildWith`,
       `forChartWith`, `forGridWith`, `verifyAgainstWith`, `verifyWith`, `verifyTextAgainstWith`,
       `verifyTextWith`), with `Fuaran.UI.RecipeEval.*` in `Fuaran.UI.Query` supplying `QueryEvaluator.reference`.
     - `QuerySource.fs` and `BindingSources.fs` carry zero evaluator calls (types and interfaces only).
2. **Renderer-layer static evaluator leak: addressed next by Phase 3359.** Even with zero `DataFrame.fs`
   imports in `Fuaran.UI` core, a plain renderer shell (`renderer-plain`, `samples/mvu-children`, and
   `fuaran-live`) still pulls the full **431,000 bytes minified / 130,810 bytes gzipped** Compute + Column
   closure because `Fuaran.UI.Renderer.Core` (`BindingResolver.fs` and `GridExport.fs`) statically calls
   `DataFrame.evalPrepared`, `DataFrame.toTable`, `DerivationEval.trace`, and `RecipeEval.forChart`/`forGrid`.
   Phase 3359 replaces those static renderer calls with an injectable evaluator seam and a browser dynamic
   `import()` loader targeting `Fuaran.UI.Query`, unlocking the full **~290–333 KiB minified (~89–100 KiB
   gzipped)** entry-chunk reduction on plain renderer bundles.
3. **Upstream `fuaran-core` / `fuaran-core-compute` package split: NAMED FOLLOW-UP.** Under Vite/Rollup
   tree-shaking on `Fuaran.Compute.DataFrame` 0.58.0 (where `Algebra.fs`, `EvalSupport.fs`, `DataFrame.fs`,
   `SchemaWalk.fs`, and `DataFrameCodec.fs` are already distinct source files inside one package), removing
   all `evalPipeline*` calls lets Rollup eliminate **~88% of `DataFrame.fs.js`** and **~95% of the five
   math/statistics packages**. However, `DataFrameCodec.fs` and `SchemaWalk.fs` still import tag and typing
   helpers (`DataFrame.aggFnTag`, `DataFrame.fitFamilyTag`, `DataFrame.derivedColumnType`, `DataFrame.unitOf`,
   `DataFrame.Planner`, etc.) from `DataFrame.fs`, which top-level-imports `CaseTable.fs`, `Kernels.fs`,
   `EvalSupport.fs`, and the math packages:
   - `Fuaran.UI` core therefore still keeps `<PackageReference Include="Fuaran.Compute.DataFrame" />` (and its
     transitive restore graph including `Regression`, `LinearAlgebra`, `Distributions`, `Elementary`, and
     `Solvers`).
   - Rollup retains **~14.2 KiB minified (~5.7 KiB gzip)** of residual side-effectful module init in
     `core-codec-only` (`DataFrame.fs.js` 2,306 B, `CaseTable.fs.js` 6,825 B, `Kernels.fs.js` 1,554 B,
     `EvalSupport.fs.js` 914 B, math packages 2,580 B) and **~40.3 KiB minified (~13.2 KiB gzip)** in
     `core-full` / `core-all-modules` (`DataFrame.fs.js` 20,875 B, `EvalSupport.fs.js` 8,423 B, `CaseTable`
     + `Kernels` + math init).
   - **Follow-up to file on `fuaran-core` (owner repo `fuaran-core-compute`):** split `Algebra.fs`,
     `DataFrameCodec.fs`, `SchemaWalk.fs`, and the pure tag/typing helpers they read into a lightweight
     types-and-codec package (e.g. `Fuaran.Compute.Algebra` / `Fuaran.Compute.Codec`) with zero dependency on
     `DataFrame.evalPipeline*`, `Kernels`, `Regression`, `LinearAlgebra`, `Distributions`, `Elementary`, or
     `Solvers`. Once published, `Fuaran.UI` can drop `Fuaran.Compute.DataFrame` completely and reclaim the
     remaining ~14–40 KiB residual and NuGet restore closure.

## Method

Every measurement below comes from a real **Fable 5.0.0 + Vite 6.4.3 (`esbuild` production minification, full
identifier mangling, `--sourcemap`)** production build, with exact VLQ source-map byte attribution per source
file and per package, plus `gzip -9` over each package's attributed bytes and over the full bundle.

- **Minimal shell levers (this checkout, `Fuaran.Compute.DataFrame` 0.58.0, `Fuaran.Core.Column` 0.49.2):**
  React and optional AG Grid / AG Charts peer dependencies are externalised so the figures measure the pure
  Fuaran closure:
  - `core-codec-only`: constructs a `dashboard` + `metric` and calls `Generated.encodeNode` / `Generated.decodeNode`
    (types + `DataFrameCodec` only; no `SchemaWalk`, no evaluator).
  - `core-full`: adds `PreEmitValidate.validate`, `BindingReadSet.ofTree`, and `QuerySource.checkDashboard`
    (types + `DataFrameCodec` + `SchemaWalk`; no evaluator).
  - `core-all-modules` (after split): exercises every non-evaluator core module including `Derivation.traceSchema`
    and `Recipe.decode` / `Recipe.encode`.
  - `core-with-refine`: calls `QueryRefine.refineLocally` (which invokes `DataFrame.evalPipeline`).
  - `renderer-plain`: minimal client renderer shell (`Render.renderWithSources` over a plain dashboard with zero
    `Binding.Transform` or `Binding.Expr` slots — the minimal shell control from the shell bundle load-speed study).
- **`samples/mvu-children` (this checkout, `Fuaran.UI.MVU` + `Fuaran.UI.Renderer`):** production `Main.js` entry
  chunk (React and AG peer packages externalised).
- **`fuaran-live` (sibling checkout at pinned `Fuaran.UI` 0.109.1, built to an external scratch output dir with
  `VITE_DUAL_HOST=1 --sourcemap`):** both the full playground entry (`main`) and the dual-host Fable iframe
  (`fableHost`).

## Stage 1 — Before reading (2026-12-31)

Minified bytes / gzip-9 bytes per package.

| Package / file | `core-codec-only` | `core-full` | `core-with-refine` | `renderer-plain` | `samples/mvu-children` | `fuaran-live` `fableHost` (0.109.1) | `fuaran-live` `main` (0.109.1) |
|---|---:|---:|---:|---:|---:|---:|---:|
| **`Fuaran.Compute.DataFrame`** | **49,864 / 15,306** | **90,157 / 26,701** | **288,614 / 84,525** | **312,256 / 90,738** | **312,279 / 90,808** | **272,608 / 78,526** | **273,287 / 78,689** |
| ↳ `DataFrame.fs.js` | 2,306 / 888 | 20,875 / 5,698 | 200,609 / 58,467 | 204,615 / 59,380 | 204,643 / 59,433 | 248,595 / 72,061 | 249,212 / 72,216 |
| ↳ `DataFrameCodec.fs.js` | 32,899 / 9,387 | 32,861 / 9,372 | 33,013 / 9,377 | 33,155 / 9,431 | 33,149 / 9,423 | _(in `DataFrame.fs.js`)_ | _(in `DataFrame.fs.js`)_ |
| ↳ `Frame.fs.js` | 290 / 224 | 290 / 223 | 22,010 / 6,206 | 25,483 / 7,068 | 25,489 / 7,073 | 21,855 / 6,150 | 21,894 / 6,174 |
| ↳ `EvalSupport.fs.js` | 914 / 574 | 8,423 / 3,071 | 15,336 / 5,464 | 15,383 / 5,496 | 15,378 / 5,473 | — | — |
| ↳ `Algebra.fs.js` | 5,076 / 1,455 | 8,251 / 2,490 | 8,712 / 2,562 | 15,539 / 4,072 | 15,539 / 4,082 | — | — |
| ↳ `SchemaWalk.fs.js` | 0 / 0 | 11,078 / 3,668 | 0 / 0 | 9,071 / 3,130 | 9,071 / 3,140 | — | — |
| ↳ `CaseTable.fs.js` + `Kernels.fs.js` + `Delta.fs.js` | 8,379 / 3,150 | 8,379 / 3,154 | 8,934 / 3,370 | 9,010 / 3,427 | 9,010 / 3,427 | 2,158 / 956 | 2,181 / 959 |
| **`Fuaran.Core.Column`** | **45,237 / 13,812** | **45,917 / 13,992** | **68,363 / 20,009** | **69,098 / 20,146** | **69,203 / 20,149** | **45,968 / 14,259** | **46,092 / 14,279** |
| ↳ `ColumnCodec.fs.js` | 20,162 / 6,535 | 20,160 / 6,539 | 20,148 / 6,535 | 20,181 / 6,561 | 20,199 / 6,558 | 8,139 / 2,896 | 8,161 / 2,901 |
| ↳ `Column.fs.js` | 508 / 292 | 686 / 360 | 18,858 / 5,638 | 18,988 / 5,653 | 19,016 / 5,665 | 22,896 / 6,924 | 22,954 / 6,937 |
| **`Fuaran.Compute.Regression`** | 1,058 / 363 | 1,060 / 362 | 21,304 / 7,525 | 21,389 / 7,538 | 21,389 / 7,540 | 20,027 / 7,078 | 20,089 / 7,084 |
| **`Fuaran.Compute.Elementary`** | 517 / 345 | 517 / 348 | 18,434 / 8,392 | 18,730 / 8,412 | 18,730 / 8,414 | 18,685 / 8,432 | 18,984 / 8,484 |
| **`Fuaran.Compute.LinearAlgebra`** | 679 / 371 | 679 / 373 | 4,994 / 2,062 | 5,019 / 2,062 | 5,018 / 2,066 | 4,278 / 1,809 | 4,278 / 1,809 |
| **`Fuaran.Compute.Solvers`** | 250 / 192 | 251 / 193 | 3,738 / 1,486 | 3,754 / 1,486 | 3,754 / 1,485 | 3,704 / 1,463 | 3,704 / 1,463 |
| **`Fuaran.Compute.Distributions`** | 76 / 93 | 76 / 93 | 739 / 426 | 754 / 428 | 754 / 427 | 739 / 426 | 739 / 426 |
| **Compute + Column subtotal** | **97,681 / 30,482** | **138,657 / 42,062** | **406,186 / 124,425** | **431,000 / 130,810** | **431,127 / 130,889** | **366,009 / 111,993** | **367,173 / 112,234** |
| **Total bundle** | 493,963 / 114,267 | 787,678 / 203,657 | 853,750 / 228,935 | 1,674,086 / 482,429 | 1,751,212 / 505,290 | 1,320,375 / 363,495 | 2,407,712 / 675,743 |

_Comparison with the 2026-10-31 shell bundle load-speed study:_ that earlier reading recorded 176,417 B minified
(45,929 B gzip) for `Fuaran.Compute.DataFrame` and 39,844 B minified for `Fuaran.Core.Column` (216 KiB total).
Since then, statistical fitting (`Fit`/GLM, `KMeans`, `Bootstrap`, downsampling) expanded the evaluator closure
to **367 KiB minified (112 KiB gzip)** on `fuaran-live` (0.109.1) and **431 KiB minified (131 KiB gzip)** on
this checkout's `Fuaran.Compute.DataFrame` 0.58.0 + `Fuaran.Core.Column` 0.49.2 (plus 8,253 B minified /
2,679 B gzip for `Fuaran.Compute.ColumnOps` in the renderer).

## Stage 2 — After reading (with `Fuaran.UI.Query` split)

After moving `QueryRefine` into `Fuaran.UI.Query` and replacing the direct `DataFrame.evalPipeline*` calls in
`Derivation.fs` and `Recipe.fs` with injected `PipelineEvaluator` parameters:

1. **Zero `DataFrame.fs.js` imports in `Fuaran.UI` core:** verified across all emitted `.js` files of
   `src/Fuaran.UI` under Fable 5 and locked by a .NET source-scan regression test in `QueryRefineTests.fs`.
2. **Core-only consumers drop the entire evaluator even when calling `Derivation` and `Recipe`:**

| Surface | Before (Compute + Column min / gzip) | After (Compute + Column min / gzip) | Delta |
|---|---:|---:|---:|
| `core-codec-only` (`Fuaran.UI` types + `Generated` codec) | 97,681 / 30,482 | 97,681 / 30,482 | 0 B (already zero evaluator) |
| `core-full` (`Fuaran.UI` + `PreEmitValidate` + `BindingReadSet` + `QuerySource`) | 138,657 / 42,062 | 138,657 / 42,062 | 0 B (already zero evaluator) |
| `core-all-modules` (`core-full` + `Derivation.traceSchema` + `Recipe.decode`/`encode`) | _(calling `Derivation.trace None` previously pulled full evaluator: ~406,186 / ~124,425)_ | **140,605 / 42,458** | **-265,581 B min / -81,967 B gz** |
| `core-with-refine` (opts into `Fuaran.UI.Query` for `QueryRefine.refineLocally`) | 406,186 / 124,425 | 406,186 / 124,425 (+616 B `Fuaran.UI.Query/QueryRefine.js`) | Opt-in unchanged (byte-identical evaluation) |
| `renderer-plain` (minimal shell control — still has static `BindingResolver` calls) | 431,000 / 130,810 (total 1,674,086 / 482,429) | 431,004 / 130,803 (total 1,675,561 / 482,901) | Neutral until Phase 3359 decouples `BindingResolver.fs` |

### Restated renderer-closure ceiling figure

- **Today (after Phase 2539 alone):** `Fuaran.UI` core carries zero direct evaluator calls and is cleanly
  separated from `Fuaran.UI.Query`. The plain renderer closure (`renderer-plain`) remains at **1,675,561 B
  minified (482,901 B gzip)** — of which **431,004 B minified (130,803 B gzip)** is Compute + Column — because
  `Fuaran.UI.Renderer.Core` (`BindingResolver.fs` and `GridExport.fs`) still links the evaluator statically.
- **Projected after Phase 3359 (renderer evaluator seam + browser dynamic `import()` of `Fuaran.UI.Query`):**
  moving `BindingResolver.fs` and `GridExport.fs` behind the injectable seam drops the evaluator closure from
  non-compute renderer entry chunks from **431,004 B minified / 130,803 B gzip** down to the `core-all-modules`
  floor (**~140,605 B minified / ~42,458 B gzip**), removing **~290,399 B minified (~284 KiB) / ~88,345 B
  gzipped (~86 KiB)** from the initial entry chunk of a renderer shell (`renderer-plain` -> ~1,385 KiB min /
  ~395 KiB gzip; `samples/mvu-children` -> ~1,461 KiB min / ~417 KiB gzip).
- **Projected after the `fuaran-core-compute` package split follow-up:** separating `Algebra.fs`,
  `DataFrameCodec.fs`, and `SchemaWalk.fs` from `DataFrame.fs` removes the remaining **~40 KiB minified
  (~13 KiB gzip)** of residual `DataFrame.fs.js` / `EvalSupport.fs.js` / `CaseTable.fs.js` / `Kernels.fs.js` /
  math-package module init, bringing the Compute + Column footprint of a non-compute shell down to ~100 KiB
  minified (~29 KiB gzip, pure `Algebra` + `DataFrameCodec` + `SchemaWalk` + `ColumnCodec`).

## Stage 3 — After Phase 3359 (renderer evaluator seam + `ComputeHost` dynamic `import()`)

Measured 2026-12-31 (Fable 5.0.0 + Vite 6.4.3, `esbuild` minification, `--sourcemap`, `gzip -9`) after removing all
five static evaluator leaks in `Fuaran.UI.Renderer.Core` (`BindingResolver.fs`, `PreparedSources.fs`, `GridModel.fs`,
`GridExport.fs`, and `GridEdit.fs`) and adding `Fuaran.UI.Renderer/ComputeHost.fs` (`importValueDynamic QueryEvaluator.bundle`):

1. **Zero static evaluator imports in `Fuaran.UI.Renderer.Core` and `ComputeHost`:** verified across all emitted Fable
   JS files (`BindingResolver.js`, `PreparedSources.js`, `GridModel.js`, `GridExport.js`, `GridEdit.js`, `ComputeHost.js`)
   and locked by `tests/fable-render/ComputeDynamicImportTests.fs`. `ComputeHost.js` emits only a dynamic
   `import("../Fuaran.UI.Query/QueryEvaluator.js")`, producing a separate Vite async chunk (`QueryEvaluator-*.js`,
   2,383 B min / 833 B gzip-9).
2. **Sharpener on Stage 2's projection — two upstream `Fuaran.Compute.*` 0.58.0 Rollup blockers proven by controlled
   probes on `samples/mvu-children`:**

| `samples/mvu-children` build | `Main.js` (min / gzip-9) | Compute + Column in `Main.js` (min / gz) | `DataFrame.fs.js` (min / gz) | `QueryEvaluator` async chunk |
|---|---:|---:|---:|---:|
| Before Phase 3359 | 1,758,809 B / 507,946 B | 431,127 B / 130,889 B | 204,643 B / 59,432 B | _(none)_ |
| After Phase 3359 (as-is on `Fuaran.Compute.*` 0.58.0) | 1,784,164 B / 515,718 B | 439,405 B / 133,380 B | 204,654 B / 59,416 B | 2,383 B / 833 B |
| Controlled Probe A (`ColumnOps_streamWitness` marked `/*#__PURE__*/`, dynamic `QueryEvaluator` kept) | 1,774,841 B / 513,212 B | 427,857 B / 129,839 B | 204,653 B / 59,427 B | 2,383 B / 833 B |
| Controlled Probe B (`ColumnOps_streamWitness` pure + `DataFrame.fs` evaluator split from static codec/schema helpers) | **1,472,777 B / 421,340 B** (**-286,032 B / -86,606 B**) | **143,952 B / 43,907 B** (**-287,175 B / -86,982 B**) | **19,744 B / 5,462 B** (-90.4%) | _(lazy evaluator chunk)_ |

   - **Upstream Blocker 1 (`Fuaran.Compute.ColumnOps` 0.58.0):** `ColumnOps.fs` declares top-level
     `let streamWitness = StreamWitness(apply, encode, decode)`, emitted by Fable as an unannotated
     `export const ColumnOps_streamWitness = new StreamWitness$3(ColumnOps_apply, ...)`. Rollup treats that top-level
     constructor call as side-effectful, retaining `ColumnOps_apply -> DataFrame.evalPipeline` whenever any file imports
     `ColumnOp` / `ColumnOps.encodeJson` / `ColumnOps.decodeJson` (`GridEdit.fs`). Making `streamWitness` a function or
     splitting `ColumnOp` types/codec from `apply` eliminates this leak.
   - **Upstream Blocker 2 (`Fuaran.Compute.DataFrame` 0.58.0):** `DataFrame.fs.js` is one ES module exporting both static
     codec/schema helpers (`aggFnTag`, `fitFamilyTag`, `derivedColumnType`, `unitOf`, `rowTokenString`, statically imported
     by `DataFrameCodec.fs.js`, `SchemaWalk.fs.js`, and `Delta.fs.js` in `Main.js`) and the evaluator entry points
     (`evalPipeline*`, `evalPrepared`, `prepare`, `toTable`, dynamically imported by `QueryEvaluator.js`). Because Rollup
     places each ES module into at most one chunk, making `evalPrepared` live via dynamic `import()` forces Rollup to hoist
     all of `DataFrame.fs.js` and its exclusive `Frame` / `Regression` / `Elementary` / `LinearAlgebra` / `Solvers` /
     `Distributions` dependencies into `Main.js` (Probe A). Separating `DataFrame.fs`'s static tag/typing helpers from the
     evaluator module (Probe B — already named in Decision 3 above) immediately unlocks the full **-286,032 B minified
     (-86,606 B gzip-9)** entry-chunk reduction with zero further renderer edits.
