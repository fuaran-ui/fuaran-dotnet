# Fuaran.UI.Renderer.Benchmarks (Phase 2529)

The Fable client render path, timed in a real browser. Five surfaces, four operations, a breakdown per stage.
The reading it produced, with the method and the decisions taken on it, is
[`docs/CLIENT-RENDER-COST.md`](../../docs/CLIENT-RENDER-COST.md).

Not packed, and not part of the gate. The solution build compiles `Surfaces.fs` on .NET; the measurement in
`Bench.fs` exists only under Fable. It touches no renderer source.

```powershell
pwsh ./run.ps1 -Out ./reading.json -Samples 30
pwsh ./run.ps1 -SkipBuild -Out ./second.json -Samples 30 -Compare ./reading.json
```

The second form compares two readings against the stated tolerance and fails if they disagree. Take a reading on
a quiet machine: load moves these figures by more than the tolerance.

The browser is launched by Playwright channel, `FUARAN_BENCH_BROWSER` (default `msedge`). Where the installed
browser build is not the one `playwright-core` expects, set `FUARAN_BROWSER` to a browser executable's path: it is
launched by that path and no channel is passed. `drive.mjs` exits non-zero, naming the variable, if the path names no
file.

`FUARAN_BENCH_SURFACES=catalog,table-200-text` runs only the named surfaces. `FUARAN_BENCH_MARKUP_DIR=<dir>` writes
each surface's first-render markup there as `<surface>.html`; the reading always carries its SHA-256 and length under
`markup`, so two readings say whether a renderer change moved a byte of any surface.

## The operations

| Key | What one sample is |
|---|---|
| `fullRender` | A first mount through `renderWithSources`, with the fragment memo cleared |
| `writeReactive` | One store write on a surface mounted through `renderStateReactive` |
| `writePlain` | The same write on a surface mounted through `renderWithSources` |
| `structural` | One host re-render that appends a child, or removes it again |

## The stages

| Key | Meaning |
|---|---|
| `construct` | `renderWithSources` returning its element tree, timed in place |
| `reactRender` | The Profiler's `actualDuration`. On a host render this is nested components and reconciliation. On a reactive write the surface is itself a component, so construction is INSIDE it |
| `constructOffPath` | The same tree constructed once more after the commit, which splits a reactive write's render phase |
| `commit` | The `flushSync` time left after `fanOut` and `reactRender` |
| `layout` | Forcing layout after the commit. Paint is not measured |
| `fanOut` | The store's `Set`, up to the point React starts |
| `commits` | Profiler commits in the sample |
| `domChanged` | Whether the container's text moved |
| `boundaryRenders` | Phase 2530: reader-boundary component renders one write cost, from `Render.ReaderBoundaries.renderCount` |

`isolated` holds what the renderer does not expose in place, measured over the surface's own inputs: `keyWalks`,
`contextCreate`, `fragmentExpansionCold`, `fragmentExpansionMemo`, `transformEvaluation`, `chartLowering`,
`chartReadsSeparate`, `chartReadsStaged`, `chartRerender`, `chartRerenderUnkeyed`, `chartRerenderControlLowerings`, `chartSinkSanitise`, `constructWhole`, `constructReaders` (the subtrees that depend on the write, under the
whole tree's context) and `constructWithoutCharts`, which calibrates the chart figures on `sites-24`.

`checks` (Phase 2530) holds, per write operation, `plannedBoundaries` (what
`Render.ReaderBoundaries.rerenderedBy` says one write of the surface's key re-renders), the fewest and most
`boundaryRenders` any sample measured, `matchesFresh` (the surface after its last write against a fresh render of the
same stores) and `focusKept` (focus held in the surface's first input across every write; `null` with no input).
`drive.mjs` refuses a run whose `writeReactive` measured a count other than the planned one on any sample, differs from
the fresh render, or lost focus. `writePlain` records the same checks and is expected to fail `matchesFresh` and to count no boundary: the plain
entry subscribes nothing, which is what makes the probe able to fail.

`mutationsPerUpdate` counts DOM mutation records for one update, tallied by kind, in a separate unsampled pass,
because an observer is a cost on the path it watches. `FUARAN_BENCH_TRUSTED_TYPES=off` runs with the Trusted
Types API absent.

## The per-node floor (Phase 2548)

`perNode` prices what the renderer does for each node, off the render path over the surface's own nodes, beside
`constructWhole` (the floor) taken in the same sample:

| Key | Meaning |
|---|---|
| `route` | `ElementPlan.NodePlan.route` over every node: the wrapper's class, tooltip, accessibility and extras |
| `kindPlan` | The kind's plan for every `Box`, `Text` and `Button` node, children planned as nothing (`planned` counts them) |
| `literalText` | `BindingResolver.resolveTextSource` over every literal text source the nodes carry (`literals` counts them) |
| `emitKind` | `Render.emitPlan` over the kind plans |
| `emitWrapper` | `Render.emitPlan` over every node's wrapper plan |

`feliz`, on `table-200-text` only, is the control: the same surface written directly in Feliz, mounted the way
`fullRender` mounts. `felizMatches` says its markup is byte-identical to the surface's first render, and `drive.mjs`
refuses a run in which it is not.

## Chart lowering per re-render (Phase 2818)

The rows that measure charts answer different questions. Do not read one for another.

| Key | What it is |
|---|---|
| `chartLowering` | The cost of lowering and drawing every chart on the surface ONCE, called directly (`Charts.renderSvg`), never through the renderer or its memo. It is the price of a lowering, not of a re-render |
| `chartRerender` | One re-render of the whole surface through `Render.renderWithSources` with the inputs unchanged, after a first render has warmed the lowering memo (Phase 2068). It is what a host re-render pays; `null` on a surface with no chart |
| `chartReadsSeparate` | Phase 3059 — what one render paid per chart before the phase, from its binding, under `ChartTablePolicy.Offer`: the rows resolved, both layouts drawn (the unmeasured render draws both), the data table and, for an exportable chart, the rows resolved again for the export's table and drawing order. Each pass reads the rows itself |
| `chartReadsStaged` | The same work as one render does it now: the rows resolved once and read once (`Charts.stage`), both layouts, the table and the export's rows drawn from that reading. Measured in the same sample as `chartReadsSeparate`, over the same charts, so the two are compared within one reading |
| `chartRerenderUnkeyed` | How many of the surface's charts the memo cannot key, so `ChartLoweringMemo.stageVia` reads them on every render. A chart that holds no memo entry after a render is counted here only if its row source, as the renderer is handed it, is `RowKey.Unkeyed`; any other absence stops the run |
| `chartRerenderControlLowerings` | Lowerings counted on a keyed control, the surface's first chart over its rows held as a list, rendered alone with unchanged inputs. A lowering stores a new memo entry and a hit leaves the stored one, so the count is the number of renders after which the entry is not the one held before. Before it is read the control's entry is invalidated and the next render must register a lowering, so the counter is shown able to fail |

`chartRerenderUnkeyed` is the memo's own rule applied to the surface (an unkeyed chart is never stored), not a
count of lowerings that ran: nothing the benchmark can observe without touching renderer source counts those. The
control is what is measured.

Reading, taken on this machine with Playwright's `chromium_headless_shell` (Chromium 131.0.6778.33), 30 samples,
medians in milliseconds; `chartRerenderControlLowerings` is a count:

| Surface | Charts | `chartLowering` | `chartRerender` | `constructWhole` | `chartRerenderUnkeyed` | `chartRerenderControlLowerings` |
|---|---|---|---|---|---|---|
| `sites-24` | 24 | 12.4 | 30.2 | 22.3 | 24 | 0 |
| `catalog` | 7 | 3.2 | 11.6 | 9.6 | 7 | 0 |
| `shell-40` | 40 | 26.4 | 42.5 | 35.7 | 40 | 0 |

Phase 3059's reading (`reading-3059-before.json` on the base, `reading-3059-after.json` after): the control's count is
1 before on every surface, because the two layouts an unmeasured chart draws replaced each other's memo entry, and 0
after, the memo holding the chart's one reading; `sites-24`'s unkeyed count is 0 after, a `Transform` result being a
table's rows, which the memo keys by identity and each render evaluates anew. `docs/CLIENT-RENDER-COST.md` reads the
paired `chartReadsSeparate` / `chartReadsStaged` rows. The paragraph below is the Phase 2818 reading.

Every chart on every surface resolves its rows through a `Transform` source, which is a lazy sequence, so the
memo does not key any of them and a re-render lowers all of them again; the re-render figure is therefore no
cheaper than a first construct on these surfaces. The control shows the memo does what Phase 2068 says for a
keyed source: a re-render with unchanged inputs lowers nothing. The .NET figure it sits beside is the
`ChartLoweringTests` benchmark (`Chart lowering memo (Phase 2068)`), which prints its own counts and times when run
and records no figure in this repository.

The reading launched the headless shell by `executablePath`, which `FUARAN_BROWSER` now does.
