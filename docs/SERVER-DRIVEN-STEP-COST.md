# Where a server-driven state write spends its time

Phase 1762. A measurement taken before building anything, and the decision it supports.

**Decision: no-go.** The `Driver` step is not restricted to the binding graph's dirty set. Resolution is
not the stage where the time goes. The restriction has no sound footing in the hand-authored step. On the
write a live board takes most, the restriction would also skip nothing. The reasons are below, with the
evidence that would have to change before the question is worth reopening.

## What was measured

A generated live operations board: **24 sites over one shared orders table** of 1,000 or 10,000 rows
(`id`, `site`, `value`). Each site shows two things:

- its **target**, a one-key read of `target-<site>`;
- its **league table**, the top ten of its own orders by value, which is a live `Transform`
  (`Filter site = i`, `Sort value desc`, `Limit 10`) over `$state.orders`.

Two writes are measured:

| write | what it is | binding cone on the board |
|---|---|---|
| one key (`target-03`) | one site's target changes | site 3's metric alone: 0 of 24 league tables, 1 card |
| one order (site 05) | site 5's best order is raised | **every** league table: 24 of 24, 24 cards |

The step is `Driver.applyResolvedActions`, the hand-authored loop. Its view is the shape that loop needs
to show a change: the view **bakes** the values it resolved into the tree, because the step's diff is
binding-blind (`SERVER_DRIVEN.md`, "Why re-resolve into the tree"). The stages are timed separately:

| stage | what is timed |
|---|---|
| resolve (full) | the 24 league tables through the renderer's own resolver (`BindingResolver.resolve`), no store |
| resolve (session store) | the same through a session's `LiveTransformStore` (identity `id`), primed over the board before the write |
| view | the board's structure around values already resolved |
| diff | `TreeOpDiff.diff` over the old and new trees |
| lower | `Lowering.lowerScript` over the diff's ops, rendering fragments with the server renderer |
| step | the whole `Driver` step, in which the view resolves without a store |

The remaining columns are the **counterfactual restricted step**. They are measured, not built. The step
resolves only the league tables in the write's cone (`BindingGraph.dirty` over the board with its
bindings left in the tree) and diffs only the site cards holding a cone reader. It is checked against the
full path: "identical" means that lowering the restricted ops gives the same patches as lowering the full
diff.

To reproduce:

```powershell
$env:FUARAN_STEP_COST = "1"
dotnet run --project src/Fuaran.UI.ServerDriven.Tests -c Release -- --filter "Phase 1762" --sequenced
```

The harness is `src/Fuaran.UI.ServerDriven.Tests/RestrictedStepTests.fs`. Each figure is the median of 51
runs after 25 warm-up runs, in milliseconds. The data is deterministic.

## The breakdown

Two runs on one 8-core development machine, 2026-11-19, Release build. Other builds were running on the
machine during both runs, so read the **ratios**, not the absolute figures. The second run is about 1.5×
the first throughout, and the order of the stages is the same in both.

Run 1:

| rows | write | resolve (full) | resolve (session store) | view | diff | lower | step | ops / patches | tables consulted / skipped | cards diffed | resolve (cone) | diff (cone) | graph + cone | cone patches identical |
|---:|---|---:|---:|---:|---:|---:|---:|---|---|---:|---:|---:|---:|---|
| 1000 | one key (target-03) | 1.540 | 0.409 | 0.250 | 5.509 | 0.073 | 7.561 | 1 / 1 | 0 / 24 | 1 | 0.015 | 0.197 | 1.289 | true |
| 1000 | one order (site 05) | 0.726 | 10.140 | 0.143 | 2.130 | 0.144 | 4.269 | 2 / 1 | 24 / 0 | 24 | 0.655 | 1.692 | 0.677 | true |
| 10000 | one key (target-03) | 2.042 | 0.382 | 0.096 | 2.610 | 0.048 | 4.083 | 1 / 1 | 0 / 24 | 1 | 0.008 | 0.139 | 0.412 | true |
| 10000 | one order (site 05) | 2.386 | 65.321 | 0.137 | 2.881 | 0.172 | 5.819 | 2 / 1 | 24 / 0 | 24 | 2.731 | 2.121 | 0.511 | true |

Run 2:

| rows | write | resolve (full) | resolve (session store) | view | diff | lower | step | ops / patches | tables consulted / skipped | cards diffed | resolve (cone) | diff (cone) | graph + cone | cone patches identical |
|---:|---|---:|---:|---:|---:|---:|---:|---|---|---:|---:|---:|---:|---|
| 1000 | one key (target-03) | 2.063 | 0.444 | 0.381 | 9.187 | 0.096 | 10.648 | 1 / 1 | 0 / 24 | 1 | 0.014 | 0.169 | 1.611 | true |
| 1000 | one order (site 05) | 1.146 | 16.198 | 0.158 | 4.053 | 0.229 | 5.414 | 2 / 1 | 24 / 0 | 24 | 0.898 | 2.494 | 0.957 | true |
| 10000 | one key (target-03) | 3.220 | 0.415 | 0.099 | 3.287 | 0.092 | 9.933 | 1 / 1 | 0 / 24 | 1 | 0.028 | 0.262 | 0.967 | true |
| 10000 | one order (site 05) | 2.976 | 82.025 | 0.137 | 3.582 | 0.254 | 10.793 | 2 / 1 | 24 / 0 | 24 | 3.681 | 3.620 | 1.133 | true |

The first row of each run includes some first-measurement noise. Its diff is the same tree as the third
row's, and it reads higher in both runs.

## What the breakdown says

1. **The diff is the largest stage, and resolution comes second.** A step costs about 4 to 11 ms. The diff
   takes about half of that, resolving the 24 league tables takes about a third, and view and lowering
   each take under 0.4 ms. The diff costs the same whether one node changed or several. It encodes every
   node's canonical shell on every step, so its cost follows the size of the tree, not the size of the
   change. The row count barely moves it, because the baked tree holds ten rows per site whatever the
   table holds.
2. **Resolution grows with the table, but slowly.** Evaluating 24 pipelines over 10,000 rows costs
   2 to 3 ms, against 0.7 to 2 ms at 1,000 rows.
3. **The session store makes the board's main write 15 to 27 times more expensive.** A write that hands the
   store a new table, which is how this host writes, makes **every site diff the whole table** against the
   one it holds (`Delta.diff`, once per site). On 24 sites over 10,000 rows that costs 65 to 82 ms, against
   2.4 to 3 ms for full evaluation. On the one-key write, where the table object is unchanged, the store is
   the cheap path (0.4 ms, every site reused). An edit recorded with the store
   (`LiveTransform.applyEdit`, Phase 1891) derives its delta from the op and does not diff. That path was
   not measured here.
4. **The cone helps only the one-key write.** For `target-03` the restricted step resolves no league table
   and diffs one card: about 0.2 ms of work against 4 to 11 ms. For a write to the shared table, the cone
   is the whole board, so the restricted step does all of the work. The graph is keyed by channel, not by
   row. A write to `$state.orders` is a write to everything that reads the table, even when only site 5's
   top ten moves. Building the graph and taking the cone costs 0.4 to 1.6 ms per write in addition, unless
   the graph is cached across steps whose structure did not move.
5. **Where the restriction applies, it was identical.** On both writes, at both scales, the restricted ops
   lowered to the same patches as the full diff.

## Why no-go

- **Resolution is not where the time goes.** It is about a third of the step. The phase set its own test:
  if resolution is not where the time goes, the restriction is the wrong work.
- **The cone has no sound footing in the hand-authored step.** The `Driver` resolves nothing on its own. A
  binding is resolved only when the lowering renders a node the diff changed. So "clean sites skip their
  store consult" is already true of this step: a league table whose node did not change is never
  rendered. The test *a Driver step renders, and consults the store for, only the nodes its diff changed*
  pins this. Restricting the diff would need the cone to describe what the view changed, and it cannot do
  so for either shape the view can take:
  - a view that bakes its values (the shape the step needs in order to patch anything) leaves no state
    binding in the tree, so **the cone of every write over it is empty**, and a step restricted by it
    would skip the very site that changed (*a baked board carries no binding the cone can name*);
  - a view that leaves its bindings in the tree emits **no op at all** for a write that lands only in the
    host's sources, because the diff is binding-blind, so there is nothing to restrict (*a bound write the
    view does not reflect produces no op*).

  The view is an arbitrary function of the model, and the step cannot tell, short of running the view and
  diffing, whether the view branched on a write. A restriction that decides this from the bindings would
  be unsound. The phase allowed no unsound restriction ("shipped only if identical").
- **The saving is on the wrong write.** A live board takes mostly data writes, and on this board a data
  write's cone is every site. The one write the cone shortens, a single key read by one site, is the
  write that was already cheap to patch.

## What would change the answer

The restriction becomes the right work where all three of the following hold. None of them holds for the
`Driver` step.

- **The driver owns resolution**, as the bounded driver does. There the tree is fixed and bound, every
  step re-resolves it against the state store, and the update *is* the state write. In that shape
  "resolve" is the whole board on every step, and the cone of a written key is exact. That is where a
  cone-restricted re-resolve and diff can be sound. Its cost should be measured on that driver before
  anything is built. Phase 2822 measured it: see [The bounded driver](#the-bounded-driver-phase-2822) below.
- **The cone is finer than a channel.** A write to a shared table dirties every reader of it. Only a
  row-aware cone could restrict the main write. The columnar substrate's incremental seam already knows
  which rows a delta touches. The binding graph does not.
- **The diff stops paying for unchanged subtrees.** The diff is the largest stage and is proportional to
  the tree. A short-circuit for subtrees that are the same object on both sides is sound for any view,
  baked or bound, with no cone. It needs no assumption about what the view read, and a host that reuses
  unchanged site subtrees would gain the restricted diff for free.

Separately, the store's per-site re-diff of a shared source (finding 3) is a cost the store imposes on any
board whose sites share a table.

## The facts the decision stands on

`RestrictedStepTests.fs` pins them on every run, so the decision goes red if the step changes under it:

| test | what it pins |
|---|---|
| a one-key write's cone is the one reader of that key, and nothing else | `target-03` dirties `site-03-target` alone, with an exact verdict |
| a write to the shared table puts every league table in the cone | `$state.orders` dirties all 24 league tables |
| a baked board carries no binding the cone can name | the cone over the tree the `Driver` holds is empty for both writes |
| a Driver step renders, and consults the store for, only the nodes its diff changed | one rendered node, one patch, zero store consults on the one-key write |
| a bound write the view does not reflect produces no op | no patch, no render, no store consult when the write reaches only the host's sources |

## The bounded driver (Phase 2822)

Phase 2822 measured the bounded driver's step on the same board before building anything.

**Decision: no-go for each variant, for now.** Neither cone restriction is built. The channel cone would pay for
itself on a one-key write, and it was identical on both writes measured. It is not identical in general, though:
one kind of binding changes with no write, and the binding graph cannot see it. Making the cone sound, and caching its
graph, both change a public type, and that is a decision for the maintainers, not for this phase. The row-aware cone
has nothing to restrict, because the bounded step does not re-resolve a league table at all.

### What was measured

The board above, held the way the bounded driver holds a decoded tree. Its bindings stay in the tree: each target is
a metric bound to `$state.target-<site>`, and each league table is a `DataGrid` whose source is the live `Transform`
over `$state.orders`. A button whose `SetState` writes `target-03` makes the one-key write. The tree has 98 nodes. The
shared-table write gives the store a new prepared orders table, whole, as a host writes a table. Site 5's best order
is raised, as above.

| stage | what is timed |
|---|---|
| resolve | `Resolve.resolveTree` over the base tree against the new store |
| diff | `TreeOpDiff.diff` from the previous resolved tree to the new one |
| lower | `Lowering.lowerScript` over the diff's ops; each fragment is the node's canonical encoding |
| whole | the three together: the step after the interpreter has run |
| full step | `BoundedDriver.step` from the click (the one-key write only) |

The **channel cone** is a counterfactual restricted step, measured but not built. The binding graph is built over the
base tree. The cone is `BindingGraph.dirty` over the state keys the write changed. Only the cone's readers are
re-resolved, and every other node is kept from the previous resolved tree, as the same object. Only the outermost
readers' subtrees are diffed. It is timed with the graph cached across steps and with the graph rebuilt on every
step. "Identical" means that the resolved trees encode the same and that the patches are equal.

The **row-aware cone** is a counterfactual for the league tables, for the case where the bounded step resolves them,
which it does not do today (see below). The harness times what resolving all 24 tables would cost. It then times the
row-aware restriction: deriving the delta (`Delta.diffByOrdinal`, because the host gave a whole table), finding the
sites the delta touched from each touched row's `site` cell before and after the write, and resolving only those
sites' tables.

To reproduce:

```powershell
$env:FUARAN_STEP_COST = "1"
dotnet run --project src/Fuaran.UI.Program.Bounded.Tests -c Release -- --filter "Phase 2822" --sequenced
```

The harness is the Phase 2822 section of `src/Fuaran.UI.Program.Bounded.Tests/BoundedDriverTests.fs`. Each figure is
the median of 51 runs after 25 warm-up runs, in milliseconds.

### The reading

Two runs on one 12-thread development machine, 2026-12-08, Release build. Other builds were running on the machine
during both runs, so read the **ratios**, not the absolute figures.

The whole step and the channel cone:

| run | rows | write | resolve | diff | lower | whole | ops / patches | readers in cone | graph build | step (cone, graph cached) | step (cone, graph rebuilt) | identical |
|---|---:|---|---:|---:|---:|---:|---|---:|---:|---:|---:|---|
| 1 | 1000 | one key (target-03) | 0.044 | 2.479 | 0.012 | 2.509 | 1 / 1 | 1 | 0.423 | 0.178 | 0.699 | true |
| 1 | 1000 | one order (site 05) | 0.022 | 2.179 | 0.000 | 2.075 | 0 / 0 | 24 | 0.423 | 0.800 | 1.452 | true |
| 1 | 10000 | one key (target-03) | 0.012 | 1.496 | 0.008 | 1.656 | 1 / 1 | 1 | 0.149 | 0.090 | 0.352 | true |
| 1 | 10000 | one order (site 05) | 0.012 | 1.224 | 0.000 | 1.528 | 0 / 0 | 24 | 0.158 | 0.602 | 0.655 | true |
| 2 | 1000 | one key (target-03) | 0.037 | 2.480 | 0.009 | 1.362 | 1 / 1 | 1 | 0.366 | 0.198 | 0.547 | true |
| 2 | 1000 | one order (site 05) | 0.016 | 1.116 | 0.000 | 1.181 | 0 / 0 | 24 | 0.282 | 0.534 | 0.978 | true |
| 2 | 10000 | one key (target-03) | 0.009 | 1.006 | 0.008 | 1.075 | 1 / 1 | 1 | 0.126 | 0.082 | 0.211 | true |
| 2 | 10000 | one order (site 05) | 0.009 | 0.893 | 0.000 | 0.968 | 0 / 0 | 24 | 0.118 | 0.368 | 0.538 | true |

The full `BoundedDriver.step` for the one-key write took 1.609 and 1.359 ms in run 1 and 1.202 and 1.114 ms in run 2.
That matches the whole step above, so the interpreter's share is negligible.

The league tables, if the bounded step resolved them:

| run | rows | write | all 24 tables | delta | delta and sites touched | tables in the row-aware cone | sites touched | sound |
|---|---:|---|---:|---:|---:|---:|---:|---|
| 1 | 1000 | one order (site 05) | 1.030 | 0.153 | 0.165 | 0.030 | 1 | true |
| 1 | 10000 | one order (site 05) | 0.536 | 0.503 | 0.637 | 0.025 | 1 | true |
| 2 | 1000 | one order (site 05) | 0.701 | 0.122 | 0.128 | 0.026 | 1 | true |
| 2 | 10000 | one order (site 05) | 0.460 | 0.417 | 0.419 | 0.021 | 1 | true |

"Sound" means that every site outside the row-aware cone resolved to the same top ten before and after the write.

### What the reading says

1. **On the bounded driver the diff is the step.** Resolution takes 0.01 to 0.04 ms, and lowering 0.01 ms or less.
   The diff takes 0.9 to 2.5 ms, which is nearly all of the step. The row count does not move it, because nothing
   that the bounded step resolves on this board reads the table.
2. **The bounded step does not re-resolve a league table.** Its re-resolution (`UiWitness.resolveOwnFields`, the
   coverage floor) passes a `DataGrid` through. The shared-table write moves site 5's top ten, yet it produces no op
   and no patch. So on the bounded driver the board's main write never reaches the screen. The phase's premise was
   that this write puts 24 tables of resolution into the step. That premise does not hold here: the step does none of
   that work.
3. **The channel cone was identical on both writes, and cheaper.** On the one-key write it costs 0.08 to 0.20 ms with
   the graph cached, so the whole step costs 7 to 18 times as much. With the graph rebuilt on every step the cone
   costs 0.21 to 0.70 ms, and the whole step 2.5 to 5 times as much. On the shared-table write the cone is all 24
   grids, and the whole step costs 2.2 to 2.6 times as much as the cone with the graph cached, and 1.2 to 2.3 times
   as much with it rebuilt. Building the graph costs 0.12 to 0.42 ms per tree.
4. **The row-aware cone pays only when the write carries its delta.** If the bounded step resolved the grids, all 24
   tables would cost 0.46 to 1.03 ms. The row-aware cone resolves one table in about 0.03 ms. Deriving the delta from
   a whole new table, though, costs 0.12 to 0.62 ms. At 10,000 rows that is about as much as resolving every table.
   The restriction saves time only when the write states its delta, as an edit recorded as an op does, and not when a
   host gives a new table.

### Why no-go

- **The channel cone is not sound in general.** A `Binding.Invoke` asks a host capability for its value. Its answer
  can change with no write at all: a `Deferred` answer becomes `Ready`. The binding walk records no read for it, so it
  is in no write's cone, and the graph still calls that cone `Exact`. The whole re-resolve asks the host again on every
  step. A cone-restricted step would keep showing the answer it last showed. The decoder admits the binding, so a
  decoded tree, which is what the bounded driver runs, can carry one. The board carries none, so its two identical
  writes say nothing about this case. Two changes would make the cone sound and cheap, and both change a public type:
  - The walk has to name the read as an **opaque read**, so that an `Invoke` reader falls back to the whole
    re-resolve as a `Computed` reader does. That means a new case in `BindingGraph.OpaqueRead` and a new use in
    `BindingWalk`. A closed union that gains a case is a breaking change.
  - The graph needs **somewhere to be cached** between steps. The only place a step keeps state is the session
    record (`BoundedSession`, and `Program` for the client placement). A record that gains a field is a breaking
    change.

  Without the cache, the whole step costs 2.5 to 5 times as much as the cone on a one-key write, and less than that
  on a shared write. Neither change was made here. Each one would make the version being drafted a breaking release,
  and that is a call for the maintainers, not for a performance phase.
- **The row-aware cone has nothing to restrict.** The bounded step does not resolve the league tables, so restricting
  which tables it resolves saves nothing. Once it does resolve them, the cone pays only for a write that carries its
  delta.

### What would change the answer

- **The channel cone can be built** once `Invoke` is an opaque read in the graph and the graph has a home in the
  session. The restricted step should then fall back to the whole re-resolve, and say why, in each of these cases:
  a store member other than `State` moved (the graph names only state channels); the verdict is not `Exact` (a
  `Computed`, a `Custom` node, an unnamed live source, an unlocated opaque read, or an `Invoke`); two nodes share an id
  (the cone is keyed by id); or a reader's subtree diff would replace its root (only the whole diff can place it). The
  harness's `ConeStep` is that restricted step, without those fallbacks.
- **The row-aware cone is worth measuring again** once the bounded re-resolution covers a `DataGrid`, and then for a
  write that carries its delta.

### The facts the decision stands on

The Phase 2822 section of `BoundedDriverTests.fs` pins them on every run:

| test | what it pins |
|---|---|
| a one-key write's cone is site 3's target alone, and the verdict is exact | `target-03` dirties `site-03-target` alone |
| a shared-table write's cone is every league table, and its rows touch site 5 alone | the channel cone is 24 grids; the row-aware cone is one |
| the bounded driver re-resolves no league table, so a shared-table write patches nothing | no op on the board, while site 5's top ten did move |
| the counterfactual cone step is identical to the whole step on both board writes | the restriction gives the same tree and patches as the whole step on the board |
| an Invoke reader is in no write's cone, yet the whole re-resolve asks its invoker every step | the gap that makes the cone unsound in general |

## Phase 2820 — Shared-source diffing in LiveTransformStore

Phase 2820 measured the four store strategies on 1762's 24-site board before choosing a remedy, on `Fuaran.Compute`
0.58.0, and implemented shared-source diffing plus the additive `PreparedLiveTransformStore` seam.

**Decision: ship shared-source diffing + `PreparedLiveTransformStore` (and record why neither shared diff nor zero-diff
`applyEdit` beats `resolve (full)` on this board's `[Filter; Sort; Limit 10]` shape).**

### What was measured

The same 24-site orders board at 1,000 and 10,000 rows, the same two writes (`one key (target-03)` and
`one order (site 05)`), median of 51 runs after 25 warm-up runs in Release build (`FUARAN_STEP_COST=1` on
`RestrictedStepTests.fs`), comparing five paths against `resolve (full)` (all verified identical to `resolve (full)`
with site 5's top ten verified moved on `one order`):

| strategy | what is timed |
|---|---|
| `resolve (full)` | all 24 league tables through `BindingResolver.resolve`, no store (`PreparedSources` + `DataFrame.evalPrepared`) |
| `per-site diff (pre-2820)` | pre-2820 store behaviour: `prior.Source = source` structural scan + per-site `Delta.diff` over `Table` (24 diffs per write) |
| `1x Delta.diff` | a single `Delta.diff idw before after` call on its own |
| `shipped store (shared diff)` | shipped `LiveTransformStore`: one `Delta.diff` per `(identityColumn, before, after)` reference pair shared across all 24 sites, no structural `=` scan ahead of `Delta.diff`, `PreparedLiveTransformStore` seam |
| `ref (evalPrepared, no prime)` | counterfactual store that drops primed state and runs `DataFrame.evalPrepared` directly when no recorded edit exists |
| `ref (FullRefresh re-prime)` | counterfactual store that hands `FullRefresh` to `Incremental.refreshOnPrepared` (re-priming all 24 sites) when no recorded edit exists |
| `shipped store (applyEdit)` | shipped `LiveTransformStore` with `LiveTransform.applyEdit` (`GridEditLog`, op-derived delta, 0 diffs) through `PreparedLiveTransformStore` |

To reproduce:

```powershell
$env:FUARAN_STEP_COST = "1"
dotnet run --project src/Fuaran.UI.ServerDriven.Tests -c Release -- --filter "Phase 1762" --sequenced
```

### The reading

Two runs on one development machine, 2026-12-30, Release build (`Fuaran.Compute` 0.58.0; concurrent builds running on
the machine, so read the **ratios** alongside the absolute figures):

Run 1:

| rows | write | resolve (full) | per-site diff (pre-2820) | 1x Delta.diff | shipped store (shared diff) | ref (evalPrepared, no prime) | ref (FullRefresh re-prime) | shipped store (applyEdit) | diff calls (shipped) | cached after wave | all identical |
|---:|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---|
| 1000 | one key (target-03) | 0.156 | 0.058 | 0.000 | 0.068 | 0.051 | 0.064 | 0.074 | 0 | 0 | true |
| 1000 | one order (site 05) | 0.164 | 1.116 | 0.031 | 0.359 | 0.159 | 7.271 | 0.356 | 1 | 0 | true |
| 10000 | one key (target-03) | 0.414 | 0.098 | 0.000 | 0.102 | 0.048 | 0.086 | 0.095 | 0 | 0 | true |
| 10000 | one order (site 05) | 0.409 | 12.822 | 0.290 | 2.538 | 0.480 | 95.292 | 1.330 | 1 | 0 | true |

Run 2:

| rows | write | resolve (full) | per-site diff (pre-2820) | 1x Delta.diff | shipped store (shared diff) | ref (evalPrepared, no prime) | ref (FullRefresh re-prime) | shipped store (applyEdit) | diff calls (shipped) | cached after wave | all identical |
|---:|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---|
| 1000 | one key (target-03) | 0.158 | 0.060 | 0.000 | 0.066 | 0.048 | 0.060 | 0.063 | 0 | 0 | true |
| 1000 | one order (site 05) | 0.157 | 1.044 | 0.031 | 0.285 | 0.157 | 6.045 | 0.312 | 1 | 0 | true |
| 10000 | one key (target-03) | 0.409 | 0.084 | 0.000 | 0.090 | 0.046 | 0.077 | 0.094 | 0 | 0 | true |
| 10000 | one order (site 05) | 0.428 | 9.490 | 0.311 | 1.515 | 0.407 | 75.533 | 1.149 | 1 | 0 | true |

In 1762's main table on the same two runs, `resolve (session store)` on `10000 / one order (site 05)` dropped from
`8.481–13.569 ms` (pre-2820 baseline on this machine) to **`1.492 ms`** (Run 1) and **`1.542 ms`** (Run 2).

An additional pre-fix measurement of `applyEdit` through the old `Table`-only `ILiveTransformStore` seam (before
`PreparedLiveTransformStore` preserved `Prepared` across prime) read `4.528 ms` at 1,000 rows and **`38.310 ms`** at
10,000 rows — because dropping `Prepared` on prime left `state.Prepared = None`, silently disabling
`Incremental`'s in-place `PreparedEdit` fast path and falling back to a full key-index walk on all 24 sites.
Preserving `Prepared` via `PreparedLiveTransformStore` dropped `applyEdit` to **`0.312–0.356 ms`** (1,000 rows) and
**`1.149–1.330 ms`** (10,000 rows) — a **29–33× speedup** on the op-derived path.

### What the reading says, and why no contract-preserving remedy reaches 0.41 ms on this board

1. **Shared-source diffing removes the `N × Delta.diff` multiplier.** Diffing once per `(identityColumn, before, after)`
   reference pair cuts the 10,000-row whole-table write from `9.49–12.82 ms` (`22–31×` reference) to `1.49–2.54 ms`
   (`3.6–6.2×` reference) — a **5–8× speedup** — while executing `Delta.diff` **1 time** instead of 24 and retaining
   **0 cached diffs** once all 24 sites advance off the prior table.
2. **A single `Delta.diff` is no longer the dominant cost.** On `Fuaran.Compute` 0.58.0, `1x Delta.diff` at 10,000 rows
   takes `0.29–0.31 ms` (down from 1762's ~2.7 ms estimate on an earlier Compute version).
3. **Why neither shared diff (`1.52 ms`) nor zero-diff `applyEdit` (`1.15 ms`) reaches `resolve (full)` (`0.41 ms`) on
   this board:** subtracting `1x Delta.diff` (`0.31 ms`) from `shipped store (shared diff)` (`1.52 ms`) leaves
   `~1.21 ms`, matching `shipped store (applyEdit)` (`1.15 ms`, zero diffs). That `~1.15 ms` (`~0.048 ms` per site ×
   24 sites) is the per-site `Incremental.refreshOnPrepared` floor on `[Filter; Sort; Limit 10]`, whereas
   `resolve (full)` (`DataFrame.evalPrepared`) runs Compute's fused `Sort+Limit(10)` top-K kernel in `~0.017 ms` per
   site (`0.41 ms` total). Even a zero-diff write cannot undercut `resolve (full)` on this specific pipeline shape
   without upstream changes to per-site refresh dispatch or a row-aware site cone.
4. **Why the two reference-when-undiffed alternatives were rejected:**
   - **Re-priming (`FullRefresh`):** `75.5–95.3 ms` at 10,000 rows (`176–233×` slower than `resolve (full)` — 7–8× worse
     than pre-2820!).
   - **Direct `evalPrepared` (dropping primed state):** `0.41–0.48 ms`, matching `resolve (full)`, **but** discarding
     primed state breaks the store's contract for every consumer of whole-table updates: `LiveTransformCorpusTests`
     (restricted refresh evaluates strictly fewer rows), `GridEditTests` (`Diffed` delta on unrecorded writes), and
     `RefreshMarksTests` (Phase 2751 cell refresh marks).
5. **On unchanged-table writes (`one key (target-03)`), the store remains 4–4.6× faster than `resolve (full)`**
   (`0.087–0.102 ms` vs `0.404–0.414 ms` at 10,000 rows).

### The facts the decision stands on

`LiveTransformCorpusTests.fs` (`Phase 2820 — shared-source diffing in LiveTransformStore`) pins them on every run:

| test | what it pins |
|---|---|
| `N sites sharing one source compute Delta.diff once per source version, not N times` | 24 sites advancing `t0 -> t1` compute `Delta.diff` once (`DiffComputations = 1`), match reference, move site 5, and evict `CachedDiffs` to `0` once all 24 leave `t0`; a second version `t2` increments `DiffComputations` to `2` |
| `a single-site store caches no diff, and LRU eviction releases any table no site holds` | a solo site leaves `CachedDiffs = 0`; LRU eviction of the last site holding `t0` prunes `(t0 -> t1)` immediately; `Clear()` resets both counters |
| `PreparedLiveTransformStore preserves PreparedSources and PreparedEdit through BindingResolver` | `BindingResolver.resolve` dispatches `Prepared` directly to `TryEvaluatePrepared`, falls back cleanly for plain `ILiveTransformStore`, and keeps chunk sharing (`<= 1024` rows on a 4,096-row `Derive` table) |
| `distinct Table instances with equal cells reuse prior on both keyed and unkeyed stores` | removing `prior.Source = source` structural scan keeps `ReusedPrior` via unboxed `Delta.diff` (keyed) and `Delta.diffByOrdinal` (unkeyed) |
| `GridEditLog.chain folds oldest versions in exact FIFO order across capacities` | O(1)-amortized two-list version queue + tracked `RecordCount` preserves chain verification, anchor sequence, and byte-exact replay |

## Phase 2821 — Reference-equal subtree short-circuit in TreeOpDiff

Phase 2821 measured where `TreeOpDiff.diff` spends its time on Phase 1762's 24-site board (97 nodes: 1 dashboard,
24 site cards, 24 markdown titles, 24 target metrics, and 24 ten-row tables) across two views:

- **rebuilding view (`rebuild`)**: allocates fresh `Node<obj>` objects for all 24 sites on every step (matching 1762's
  `bakedView`);
- **reusing view (`reuse`)**: keeps the exact same `Node<obj>` references (`obj.ReferenceEquals`) for unchanged site
  cards, rebuilding only the changed site card(s) and the root container.

To reproduce:

```powershell
$env:FUARAN_STEP_COST = "1"
dotnet run --project src/Fuaran.UI.OpStream.Tests -c Release -- --filter "Phase 2821" --sequenced
```

The harness is the Phase 2821 section of `src/Fuaran.UI.OpStream.Tests/TreeOpDiffTests.fs`. Each figure is the median
of 51 runs after 25 warm-up runs, in milliseconds, Release build, 2026-12-30.

### Before (unmodified `TreeOpDiff.fs`)

Two runs in Release mode, splitting total `TreeOpDiff.diff` time into Core's full `Diff.toOpsWith` call (`core full`),
Core's structural walk with a constant encoder (`core walk`, isolating `Tree.Index.build`, `Tree.preorder` and passes
1–4), Core's shell encoding (`core enc = core full − core walk`, with `enc#` canonical shell encodes), and the UI tail
(`ui tail = diff − core full`, covering `lowerScript`, `extractFieldUpdates`, and `envelopeFloor`):

Run 1 (before):

| scenario | diff ms | core full | core walk | core enc | ui tail | enc# | ops |
|---|---:|---:|---:|---:|---:|---:|---:|
| same-root (`a == a`) | 1.361 | 1.265 | 0.489 | 0.776 | 0.096 | 194 | 0 |
| no-change / rebuild | 1.758 | 1.954 | 0.350 | 1.603 | 0.000 | 194 | 0 |
| no-change / reuse | 0.665 | 0.574 | 0.226 | 0.347 | 0.092 | 194 | 0 |
| target-03 / rebuild | 0.766 | 0.862 | 0.277 | 0.585 | 0.000 | 194 | 1 |
| target-03 / reuse (1/24) | 0.694 | 0.814 | 0.181 | 0.632 | 0.000 | 194 | 1 |
| order-05 / rebuild | 0.757 | 0.812 | 0.186 | 0.626 | 0.000 | 194 | 2 |
| order-05 / reuse (1/24) | 0.949 | 0.599 | 0.167 | 0.433 | 0.350 | 194 | 2 |
| 6 sites / reuse (6/24) | 0.838 | 0.558 | 0.165 | 0.394 | 0.280 | 194 | 6 |
| 12 sites / reuse (12/24) | 1.147 | 0.580 | 0.170 | 0.411 | 0.567 | 194 | 12 |
| 24 sites / reuse (24/24) | 1.384 | 0.649 | 0.233 | 0.416 | 0.735 | 194 | 24 |

Run 2 (before):

| scenario | diff ms | core full | core walk | core enc | ui tail | enc# | ops |
|---|---:|---:|---:|---:|---:|---:|---:|
| same-root (`a == a`) | 1.249 | 1.227 | 0.478 | 0.749 | 0.022 | 194 | 0 |
| no-change / rebuild | 1.210 | 1.492 | 0.485 | 1.006 | 0.000 | 194 | 0 |
| no-change / reuse | 0.581 | 0.584 | 0.218 | 0.366 | 0.000 | 194 | 0 |
| target-03 / rebuild | 0.669 | 0.576 | 0.210 | 0.365 | 0.093 | 194 | 1 |
| target-03 / reuse (1/24) | 0.674 | 0.575 | 0.228 | 0.347 | 0.099 | 194 | 1 |
| order-05 / rebuild | 0.676 | 0.592 | 0.309 | 0.283 | 0.085 | 194 | 2 |
| order-05 / reuse (1/24) | 0.700 | 0.581 | 0.187 | 0.393 | 0.119 | 194 | 2 |
| 6 sites / reuse (6/24) | 0.709 | 0.545 | 0.158 | 0.387 | 0.164 | 194 | 6 |
| 12 sites / reuse (12/24) | 0.770 | 0.565 | 0.159 | 0.405 | 0.205 | 194 | 12 |
| 24 sites / reuse (24/24) | 1.020 | 0.550 | 0.157 | 0.393 | 0.470 | 194 | 24 |

The before reading confirmed that ~85% of a single-site diff (~0.58 ms of ~0.67 ms) went into Core's `Diff.toOpsWith`:
~55–60% in canonical shell encoding (`CanonicalJson.encodeNode` called 194 times — twice per node, including all 24
ten-row tables) and ~25–30% in Core's structural walk (`Tree.Index.build`, `Tree.preorder`, maps and sets). Reusing 23
of 24 site subtrees saved nothing before the change (`0.674 ms` vs `0.669 ms`). On multi-site updates, the UI tail also
grew to `0.470 ms` at 24 sites because `extractFieldUpdates`, `stateChanged`, and `traitEdits` re-encoded childless
shells for unchanged scalar/record fields and `envelopeFloor` ran two full-tree traversals even when neither tree
carried any `KeptMembers`.

### What changed in `TreeOpDiff.fs`

1. **Reference-equal subtree short-circuit (`pruneReferenceEqual`)**: `tryDiffKept` returns `Ok []` in O(1) when
   `obj.ReferenceEquals(a, b)`. Otherwise a single top-down tandem walk over free-list containers drops reference-equal
   child subtrees when a container's child-id list is unchanged in order, and replaces reference-equal children with a
   minimal childless leaf stub (skipping shell encoding via `ReferenceEquals`) when the parent's child-id list moved
   (preserving exact `ReorderChildren` order). `lowerScript` indexes original nodes directly from the un-pruned frontier.
2. **Direct scalar/record field comparisons**: `extractFieldUpdates` checks strings (`sameStr`), `TextSource`
   (`sameTextSource`), `CellFormat` (`sameCellFormat`), `float` (`=`), `TrendPolarity` (`scalar`), `Progress.Indeterminate`
   (`scalar`), and reference-equal bindings before falling back to `NodeIndex.encodeShell` swaps; `declaredKindChanged`,
   `stateChanged`, and `traitEdits` similarly skip shell encodes when unchanged.
3. **Early `KeptMembers` guard for `envelopeFloor`**: the single tandem walk checks whether any un-pruned node (or
   non-structural descendant) carries non-empty `KeptMembers`, bypassing `envelopeFloor`'s full-tree `byId`/`seats`/
   `descendantNodes` traversals when neither tree carries any kept members.

For cross-parent moves of a reference-equal subtree (where the child does not sit under the same parent in both trees),
Core's own `Diff.passes` still encodes both sides until `fuaran-core#835` lands its `ReferenceEquals` skip in Pass 0.

### After (`TreeOpDiff.fs` with short-circuit, F7 field guards and `envelopeFloor` guard)

Two runs in Release mode, comparing `TreeOpDiff.diff` (`diff ms`, with actual shell-encode count `enc#`) against the
in-process unpruned baseline (`unpruned ms`) and raw Core (`core full` / `core walk` / `core enc`):

Run 1 (after):

| scenario | diff ms | unpruned ms | core full | core walk | core enc | enc# | ops |
|---|---:|---:|---:|---:|---:|---:|---:|
| same-root (`a == a`) | 0.000 | 1.179 | 1.173 | 0.463 | 0.710 | 0 | 0 |
| no-change / rebuild | 1.228 | 1.159 | 0.812 | 0.212 | 0.600 | 194 | 0 |
| no-change / reuse | 0.008 | 0.553 | 0.565 | 0.286 | 0.278 | 2 | 0 |
| target-03 / rebuild | 0.604 | 0.597 | 0.546 | 0.148 | 0.398 | 194 | 1 |
| target-03 / reuse (1/24) | 0.032 | 0.555 | 0.512 | 0.154 | 0.358 | 10 | 1 |
| order-05 / rebuild | 0.552 | 0.602 | 0.514 | 0.150 | 0.364 | 194 | 2 |
| order-05 / reuse (1/24) | 0.035 | 0.570 | 0.485 | 0.147 | 0.339 | 10 | 2 |
| 6 sites / reuse (6/24) | 0.172 | 0.627 | 0.498 | 0.165 | 0.334 | 50 | 6 |
| 12 sites / reuse (12/24) | 0.376 | 0.620 | 0.494 | 0.147 | 0.347 | 98 | 12 |
| 24 sites / reuse (24/24) | 0.987 | 0.710 | 0.579 | 0.148 | 0.431 | 194 | 24 |

Run 2 (after):

| scenario | diff ms | unpruned ms | core full | core walk | core enc | enc# | ops |
|---|---:|---:|---:|---:|---:|---:|---:|
| same-root (`a == a`) | 0.000 | 1.153 | 1.150 | 0.463 | 0.687 | 0 | 0 |
| no-change / rebuild | 1.208 | 1.152 | 0.896 | 0.209 | 0.687 | 194 | 0 |
| no-change / reuse | 0.008 | 0.539 | 0.539 | 0.206 | 0.333 | 2 | 0 |
| target-03 / rebuild | 0.597 | 0.589 | 0.519 | 0.156 | 0.363 | 194 | 1 |
| target-03 / reuse (1/24) | 0.031 | 0.534 | 0.512 | 0.148 | 0.363 | 10 | 1 |
| order-05 / rebuild | 0.513 | 0.566 | 0.488 | 0.153 | 0.335 | 194 | 2 |
| order-05 / reuse (1/24) | 0.047 | 0.572 | 0.495 | 0.149 | 0.346 | 10 | 2 |
| 6 sites / reuse (6/24) | 0.169 | 0.632 | 0.498 | 0.152 | 0.346 | 50 | 6 |
| 12 sites / reuse (12/24) | 0.330 | 0.616 | 0.479 | 0.152 | 0.327 | 98 | 12 |
| 24 sites / reuse (24/24) | 0.699 | 0.708 | 0.524 | 0.172 | 0.352 | 194 | 24 |

### What the after reading shows

1. **On the reusing view, diff cost now scales linearly with the changed subtrees.** Shell encodes drop from 194 to 0
   (`same-root`), 2 (`no-change / reuse`), 10 (`1/24` changed — `target-03` or `order-05`), 50 (`6/24`), 98 (`12/24`),
   and 194 (`24/24`). Wall time follows the same ratio: `0.000 ms` -> `0.008 ms` -> `0.031–0.047 ms` -> `0.169 ms` ->
   `0.330 ms` -> `0.699 ms`, a **15× to 22× speedup** on single-site writes (`target-03` and `order-05`) and **~70×**
   on a rebuilt root over unchanged site cards.
2. **On the rebuilding view, no regression — and modest net improvement on edits.** Both `target-03 / rebuild`
   (`0.669 -> 0.597 ms`) and `order-05 / rebuild` (`0.676 -> 0.513–0.552 ms`), plus the 24-site update
   (`1.020 -> 0.699 ms`), benefit from the direct scalar/record field checks and the early `envelopeFloor` guard.
3. **Soundness is pinned on every gate.** `TreeOpDiffTests` pins the encode-count bound (`0` for `same-root`, `<= 10`
   for `1/24` reuse), reorder/insert/remove/move/kind-swap/kept-member/duplicate-id edge cases, and F7 scalar/float/
   surrogate/closure/trait edge cases. `TreeOpDiffEquivalenceTests` pins a 300-pair shared-subtree property test
   verifying byte-identical ops against both the unpruned diff and deep-cloned trees alongside `fold apply a (diff a b) = b`.
