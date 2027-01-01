# Client render cost

Where a Fable client update spends its time, measured in a real browser before any of it is changed.
Phase 2529. This is the **before-reading**: Phase 2069 and Phase 2068 are unshipped, so every figure is the
renderer as it stands at commit `eb61f81`. Their outcomes quote against this page, and the page is re-taken
after they land rather than edited.

## The decisions

- **Phase 2530: GO, with one amendment.** A write with one reader re-renders everything: 183 ms to 195 ms on
  the 40-module shell and 75 ms on the catalog, where the reader's own subtree constructs in 2.1 ms and 0.03 ms.
  No other open phase removes that. **The amendment:** the map must key on what a pipeline READS, not on what it
  DECLARES. The 24-site tree's sites read one chip each and declare all four, so a map projected from today's
  key walk subscribes 24 sites to a chip 6 of them read, and the phase's first acceptance line cannot be met.
- **F5 (subtree memoisation or keyed reuse): GO, sized after Phases 2068 and 2069.** A host-driven update
  rebuilds the whole tree, and Phase 2530 does nothing for that path. One added child on the shell costs 176 ms
  to 195 ms, 122 ms to 136 ms of it construction, against a 16.7 ms frame and a consumer's published
  per-dispatch construction ceiling of 4.4 ms. Chart lowering is 72 ms of that construction and Phase 2068 owns
  it. The residue, about 50 ms of construction plus about 40 ms of commit, is still several frames, which is the
  case for F5. Size the phase on the reading taken after 2068, not on this one.

## The method

Run from this repository, on any machine with Node 22, the .NET SDK and Edge:

```powershell
pwsh ./benchmarks/Fuaran.UI.Renderer.Benchmarks/run.ps1 -Out ./reading.json -Samples 30
pwsh ./benchmarks/Fuaran.UI.Renderer.Benchmarks/run.ps1 -SkipBuild -Out ./second.json -Samples 30 -Compare ./reading.json
```

`FUARAN_BENCH_BROWSER` names another Chromium channel. The project's
[README](../benchmarks/Fuaran.UI.Renderer.Benchmarks/README.md) defines every stage.

The bundle is the Fable output under Vite's production mode, with React 19.2.6's production profiling build and
the reference stylesheet, in headless Chromium at a 1440x900 viewport. The page is cross-origin isolated, so the
clock resolves 5 microseconds, and a collection runs before every sample. Each operation has 15 warm-up rounds
and 30 samples.

**Reference machine:** Intel Core i7-8650U at 1.90 GHz, 8 logical cores, 16 GiB, Windows 11 build 26300, Edge
156.0.4314.50, Node 22.20.0, on mains power. Take a reading only below 30 percent machine load: the first
attempt ran at 76 percent load and read 1.5 to 2 times these figures.

**Tolerance:** every median of every stage within 25 percent or 0.5 ms, whichever is larger. `compare.mjs` checks
all 118. Runs 1 and 2 below agree on all 118. An earlier run on the same commit disagreed with each of them on
one cell, the catalog's `keyWalks` (1.62 ms against 0.93 ms and 0.97 ms), a 0.7 ms stage just beyond the floor.
The readings are [run 1](../benchmarks/Fuaran.UI.Renderer.Benchmarks/reading-run1.json) and
[run 2](../benchmarks/Fuaran.UI.Renderer.Benchmarks/reading-run2.json).

**What a run refuses.** `drive.mjs` fails a run in which a full render built under 100 elements, a reactive write
committed nothing or left the DOM unchanged, a structural change moved no element, or the clock or collector
was not as stated.

**What the figures do not include.** Paint is not measured. Stages are medians, so they do not sum to a total.
Fragment expansion, Transform evaluation, chart lowering and sink sanitising are measured off the render path
over the surface's own inputs, because this phase changes no renderer source. They sit INSIDE construction and
are not added to it. Off-path figures run high: on the 24-site tree the three chart figures sum to 57.6 ms where
removing the charts takes 47 ms off construction. Read them as shares, not as a ledger.

## The surfaces

| Surface | Nodes | DOM elements | Charts | Fragment refs | Written key | Subtrees that depend on it |
|---|---|---|---|---|---|---|
| `sites-24`: Phase 1761's generated tree, one 2,000-row table feeding 24 Transform charts | 77 | 1,383 | 24 | 24 | a filter chip | 6 of 24 (24 subscribed) |
| `catalog`: every kind in `samples/catalog`, once per tone | 604 | 3,128 | 7 | 0 | a state key | 1 of 218 |
| `shell-40`: 40 modules, each six state metrics, a 20-row table, a form and a chart, all mounted | 447 | 6,683 | 40 | 40 | a state key | 1 of 41 |

`shell-40` is deliberately the worst case: a host that mounts one module at a time pays a fortieth of its
construction. A module's subtree constructs in 2.1 ms, against 2.4 ms for a fortieth of the whole.

## The reading

Medians in milliseconds, run 1 / run 2.

### One full render (plain entry, first mount, fragment memo cold)

| Surface | Total | Construction | React render | Commit | Layout |
|---|---|---|---|---|---|
| `sites-24` | 81.8 / 79.8 | 68.8 / 67.0 | 5.5 / 5.4 | 0.4 / 0.4 | 6.8 / 6.5 |
| `catalog` | 129.5 / 115.6 | 56.0 / 48.9 | 49.9 / 44.9 | 1.7 / 1.5 | 20.3 / 17.7 |
| `shell-40` | 276.6 / 268.3 | 123.6 / 118.4 | 115.3 / 113.5 | 2.2 / 2.3 | 34.1 / 32.4 |

### One write under `renderStateReactive`

| Surface | Total | Fan-out | Render phase (construction inside) | Commit | Layout | DOM records |
|---|---|---|---|---|---|---|
| `sites-24` | 76.1 / 75.0 | 0.05 / 0.04 | 65.2 / 64.6 | 5.0 / 4.2 | 5.5 / 5.2 | 24 |
| `catalog` | 76.8 / 74.5 | 0.05 / 0.05 | 56.0 / 55.2 | 15.1 / 15.8 | 4.0 / 3.8 | 449 |
| `shell-40` | 195.0 / 183.3 | 0.05 / 0.05 | 137.8 / 130.3 | 41.7 / 43.5 | 11.6 / 11.4 | 401 |

### One write under the plain entry

| Surface | Total | Fan-out | Commits | DOM changed |
|---|---|---|---|---|
| `sites-24` | 0.04 / 0.04 | 0.02 / 0.02 | 0 | no |
| `catalog` | 0.06 / 0.06 | 0.03 / 0.03 | 0 | no |
| `shell-40` | 0.07 / 0.07 | 0.03 / 0.03 | 0 | no |

### One structural change (one child appended, host re-render)

| Surface | Total | Construction | React render | Commit | Layout | DOM records |
|---|---|---|---|---|---|---|
| `sites-24` | 79.4 / 77.4 | 68.5 / 67.1 | 0.3 / 0.3 | 4.7 / 4.8 | 5.7 / 5.3 | 25 |
| `catalog` | 78.9 / 72.0 | 56.3 / 49.8 | 2.0 / 1.9 | 16.0 / 15.0 | 4.1 / 3.9 | 449 |
| `shell-40` | 194.7 / 176.0 | 136.2 / 122.3 | 2.5 / 2.4 | 41.9 / 40.3 | 11.7 / 10.8 | 401 |

### Inside construction, per tree, off the path

| Stage | `sites-24` | `catalog` | `shell-40` |
|---|---|---|---|
| Whole construction | 47.5 / 49.5 | 33.7 / 37.3 | 99.8 / 98.0 |
| Chart lowering | 36.0 / 36.3 | 9.8 / 11.6 | 73.2 / 71.8 |
| Transform evaluation | 19.4 / 19.5 | 0.03 / 0.03 | 0.4 / 0.4 |
| Sanitising chart SVG at the sink | 2.0 / 2.2 | 0.9 / 1.0 | 5.5 / 5.4 |
| Fragment expansion, uncached | 1.6 / 1.6 | none | 2.0 / 2.4 |
| Fragment expansion, memoised | 0.07 / 0.08 | none | 1.9 / 1.6 |
| `RenderContext.create` (fragment and seed walks) | 2.4 / 2.4 | 9.1 / 10.5 | 13.7 / 12.3 |
| The four key walks | 0.6 / 0.6 | 0.9 / 1.0 | 1.9 / 1.9 |
| The subtrees that depend on the write | 8.6 / 8.5 | 0.03 / 0.04 | 2.1 / 2.1 |

`sites-24` with its charts replaced by a placeholder constructs in 2.0 ms.

## What it says

- **A store write is cheap and what follows it is not.** Fan-out is 0.05 ms everywhere. Nothing is gained by
  optimising notification.
- **Under the reactive entry a write costs a full render.** The render phase of a one-reader write is within
  20 percent of constructing the page on all three surfaces.
- **Charts are the largest single stage.** About 3 ms a chart, unmemoised, on every render of every chart. On
  the shell that is 40 percent of a write. Phase 2068 owns it.
- **React does not keep the DOM work partial.** One changed value writes 401 DOM records on the shell. 360 are
  React re-assigning `name` and `type` on 120 inputs, which it does on any input update. The other 40 are every
  chart's SVG reparsed, and that one is ours: React 19's update path assigns `innerHTML` whenever the
  `dangerouslySetInnerHTML` prop object is new, without comparing `__html`, and the renderer builds a new object
  each time. The same run with `trustedTypes` removed gives the same count, so it is not the `TrustedHTML`
  wrapper.
- **The plain entry has no reader subscriptions.** A write there updates nothing until the host re-renders.
  That is a correction to the common description of this entry, not a defect: Phase 2530's goal text needs the
  same correction.

**For Phase 2069's acceptance.** Read from source, not from an instrumented count: one write under the reactive
entry runs no key walk, because `renderStateReactive` walks once per call, and runs two tree walks inside
`RenderContext.create` (2.4 ms, 10 ms and 13 ms). Each host render of the reactive entry adds the four key walks
(0.6 ms, 1 ms and 1.9 ms).

## Costs no open phase owns

Two candidates, neither fixed here:

1. **A raw sink whose markup did not change is reparsed on every re-render.** Commit is 41 ms on the shell and
   5 ms on `sites-24`, where reparsing is almost all of it. A stable prop object per markup string would stop
   it. Phase 2069 changes where sinks sanitise, not this.
2. **The fragment memo does nothing for more than 32 refs of one body.** Its per-body prefix bound is 32, so a
   sequential render of 40 refs evicts each entry before its next use: 1.6 ms to 1.9 ms memoised against
   2.0 ms to 2.4 ms uncached on the shell, and 0.07 ms against 1.6 ms on `sites-24`. Small today, and it grows
   with the ref count.

## Plain text against Markdown on the 200-row table (Phase 2536)

`table-200` is 200 rows, each a card holding two short running texts and a button, with the texts as `Markdown`;
`table-200-text` is the same surface with the texts as the `Text` node. Both ran in one session, on one machine
(Intel Core Ultra 9 386H, 16 logical cores, Edge 158, headless), 30 samples each; medians in milliseconds. The
reading is `benchmarks/Fuaran.UI.Renderer.Benchmarks/reading-2536.json`.

| Operation, stage | `table-200` (`Markdown`) | `table-200-text` (`Text`) |
|---|---|---|
| Full render, total | 28.6 | 23.3 |
| Full render, construction | 10.3 | 6.7 |
| Full render, React render | 14.0 | 13.4 |
| Full render, commit | 0.51 | 0.59 |
| Full render, layout | 3.10 | 2.63 |
| Full render, DOM elements | 2,206 | 1,806 |
| Structural change, total | 11.0 | 6.8 |
| One reactive write, total | 0.53 | 0.54 |
| `RenderContext.create` (isolated) | 0.255 | 0.245 |
| Whole-tree construction (isolated) | 8.5 | 5.0 |

The parse is the difference: construction falls by 3.6 ms on a full render and 3.6 ms on a structural change, and
400 fewer elements reach the DOM (a `Markdown` text is a `div` holding a parsed `p`; a `Text` is one `span`). A
reactive write that touches neither text costs the same on both. `RenderContext.create` is a quarter of a
millisecond on both surfaces, beside the 1,809 µs Phase 2069 recorded for the stage on a consumer's table surface;
on this surface the context is not the cost, and the Markdown parse was. A consumer's own surface is measured by that consumer.

## The per-node floor on the 200-row table (Phase 2548)

The study priced the plain table at about 9 µs a node and named what runs per node without pricing any of it. This
section prices it, decides the fast paths the shard offered against the price, and reads the table again after the
one change the price justified.

**The surface.** `table-200-text` (Phase 2536) is already the study's table: a dashboard of 200 card rows, each two
running `Text` nodes and a button, plus one metric, 802 nodes and 1,806 DOM elements. No fourth surface was added. The
control beside it is the same markup written directly in Feliz (`feliz` in the reading), and the run refuses itself
unless the control's markup is byte-identical to the surface's first render, so the two arms build the same DOM.

**The method.** Stage timers off the render path, over the surface's own nodes (`perNode`, defined in the
benchmark's README): `NodePlan.route` over every node, the kind's plan over every `Box`, `Text` and `Button` node with
children planned as nothing, `BindingResolver.resolveTextSource` over the 600 literal text sources, and the plan
emitter over the kind plans and over every wrapper plan, each beside the whole tree's construction (the floor) in the
same sample. Shares are of the floor. The stages are timed one at a time, so they read high against it and do not sum
to it: read them as shares, not as a ledger.

**The machine and its load.** Snapdragon X1E80100, 12 logical cores, 16 GiB, Windows 11 build 26300, Edge 158,
Node 24.16, headless, 30 samples. Every reading here was taken while other builds held the machine at 100 percent
load, which this page's method warns against. The before and after arms were therefore run interleaved, before, after,
before, after, from two saved bundles of one tree. Within-sample shares are robust to the load; absolute figures and
React's own render are not (the Feliz control's React render read 3 ms on an idle probe and 55 ms to 71 ms here).
The readings are `benchmarks/Fuaran.UI.Renderer.Benchmarks/reading-2548-before.json` and `reading-2548-after.json`
(the first interleaved pair); the figures below are run 1 / run 2.

### Before: where a node's time goes

Medians in milliseconds, `table-200-text`.

| Stage | Time | Share of the floor |
|---|---|---|
| The floor (whole construction, off the path) | 6.2 / 7.3 | |
| `NodePlan.route`, 802 nodes | 0.46 / 0.49 | 7 percent |
| The kind plans, 801 nodes | 1.94 / 1.91 | 31 / 26 percent |
| `resolveTextSource` over 600 literals | 0.06 / 0.06 | 1 percent |
| Emitting the kind plans | 2.69 / 2.76 | |
| Emitting the wrapper plans | 2.04 / 2.11 | |
| Emission, both | 4.73 / 4.87 | 76 / 67 percent |

### The decisions

- **The literal fast path: not taken.** The resolver over every literal on the surface is 1 percent of the floor,
  against the shard's threshold of a quarter. `resolveTextSource` already returns a `Literal` from its first match
  arm, so there was no resolver detour to remove.
- **The routing short-cut: not taken.** Routing is 7 percent of the floor before and 17 to 19 percent after the
  emission change shrank the floor under it: under a quarter in both readings.
- **Emission: taken, as the F9 clause names it.** Emission was two thirds to three quarters of the floor. The plan
  emitter built each element's props as an F# list through sequence expressions, searched it for `children`, filtered
  it and converted it to an object. It now writes the props object in one pass over the plan and hands the children
  straight to React's child arguments. `ElementPlan.camelCaseProperty` keeps its answers on the client, bounded.
- **Container delegation for repeated row handlers: not taken.** React 17 and later attach one native listener per
  event type at the root and dispatch from there, so a per-row `onClick` adds no DOM listener; what it costs is one
  closure per row per render, which is inside the emission figure above. Delegating would move row identity into a
  DOM read and change the stop-propagation contract the grid's cell buttons rely on, for a cost this reading does not
  show.

**The byte-identity check.** Every surface's first-render markup, all five, is byte-identical before and after
(SHA-256 per surface in both readings: `catalog` `52d617aa6bc0…`, `table-200-text` `dff62c8d4703…`), and the full
markup files were compared byte for byte on both interleaved pairs.

### After: the reading re-taken

Medians in milliseconds, before → after, run 1 / run 2.

| Surface, stage | Before | After |
|---|---|---|
| `table-200-text`, the floor (off the path) | 6.2 / 7.3 | 2.2 / 2.8 |
| `table-200-text`, emission (both) | 4.73 / 4.87 | 0.92 / 1.05 |
| `table-200-text`, full render construction | 9.8 / 9.6 | 4.8 / 6.1 |
| `table-200-text`, structural change construction | 8.9 / 10.5 | 4.4 / 5.7 |
| Feliz control, construction of the same DOM | 6.0 / 5.2 | 4.4 / 5.0 |
| `table-200`, full render construction | 17.1 / 16.2 | 12.0 / 13.9 |
| `catalog`, full render construction | 28.7 / 21.2 | 20.7 / 21.6 |
| `catalog`, the floor (off the path) | 21.8 / 15.1 | 12.8 / 14.2 |

Both instruments agree. The stage timers put emission at a fifth of its former cost on every surface, and the in-place
construction of the plain table halves. The table's construction is now level with the Feliz control's construction of
the same 1,806 elements: the control builds its element tree through the same list-then-object property pattern, so it
is not the 0.7 ms the study's hand-written figure suggested. On the chart-bound surfaces the change is inside the noise,
because chart lowering is their cost (above).

**What is now the largest stage.** After the change, the kind plans are half the plain table's floor (1.4 ms over
801 nodes). Neither of the shard's fast paths addresses it, and it is not priced further here.

## One reading per chart, and a table's rows read off its columns (Phase 3059)

Before the phase a renderer read a chart's rows once for each thing it drew from them: under the default
`ChartTablePolicy.Offer`, with the width not yet measured, the wide drawing, the compact drawing and the data table
each admitted, sorted and read the series again, and an exportable chart resolved its rows a second time for the
file. A chart is now read once (`Charts.stage`), and rows read off a table are admitted off its columns: the count is
the table's, derived series come off the column types, and the rows kept hold the plotted fields alone. Every chart
golden, table-model golden and parity vector is byte-unchanged, and so is every benchmark surface's markup hash.

**Where a chart's time goes.** The reading is not where a small chart spends its time. On a 12-row, one-series line
the reading alone is 0.006 ms of a 0.7 ms render; the rest is the two layouts' geometry, text measurement and
emission, which differ per layout and are not shared. The fusion is worth what the reading costs, so it pays where
reading the rows is the cost: a wide table read for a few fields.

`ChartTableTests` (`benchmark: one reading against the separate passes …`, Release, .NET 10, medians of 31; printed,
not asserted, beside the byte-for-byte assertions):

| Chart | Separate passes, listed rows | One reading, table rows | Ratio | The reading alone |
|---|---|---|---|---|
| 12 rows, one series | 0.706 ms | 0.684 ms | 1.03x | 0.006 ms |
| 2,000 × 24 table, two series | 36.4 ms | 16.0 ms | 2.27x | 0.33 ms |
| 2,000 × 24 table, derived series (12) | 60.9 ms | 55.4 ms | 1.10x | 5.1 ms |

The derived case draws twelve series of 2,000 points twice; that drawing is the cost, and the reading is a tenth of it.

**In the browser** (`benchmarks/Fuaran.UI.Renderer.Benchmarks`, Chromium 131 headless shell, 30 samples). The paired
rows `chartReadsSeparate` and `chartReadsStaged` run in one sample over the same charts: 27.7 against 27.4 ms on
`sites-24`, 3.1 against 2.8 on `catalog` and 49.6 against 48.3 on `shell-40`, whose charts hold 5 to 12 rows. Taken
across separate sessions the other stages moved by up to a quarter in both directions, including stages the phase does
not touch (`keyWalks`, `contextCreate`), so only the paired rows and the counts are read here.

**What the counts say.** `chartRerenderControlLowerings` was 1 on every surface before and is 0 after: since Phase 2777
an unmeasured chart draws both layouts, and the memo's one entry per spec, keyed on the style, was replaced by the
other layout's on every render, so a keyed chart lowered on every re-render. The memo now holds the reading, keyed
without the style. `chartRerenderUnkeyed` on `sites-24` is 0 (was 24): a `Transform` result is a table's rows, which
the memo keys by identity; each render evaluates a new table, so those charts are still read on every render, and
caching the evaluation is not this phase.

**Phase 3057's observations, read against this.** `sites-24` redraws all 24 charts on a filter write or a root append,
and still does: each render evaluates each chart's `Transform` afresh, so its rows are new and its reading is new.
The 400 DOM changes on `table-200` and the 360 attribute writes on `shell-40` are not chart reading; the phase leaves
them as they were.

## A chart with thousands of marks (Phase 3125)

Above `RenderPolicy.MarkSurface`'s threshold (5,000 marks by default) a lowered chart is painted on one `<canvas>`
instead of being one SVG element a mark (D89). The reader keeps the name, the data table, the clicks and the tooltips;
a host that needs the elements themselves sets `MarkSurfacePolicy.SvgOnly`.

The canvas makes such a chart cheap. It does not make it readable, and the lowering refuses a series past 10,000 points
on any surface. For a long ordered series, reduce the rows in the chart's own pipeline first:

| The question the chart answers | Reduce with | What it keeps |
|---|---|---|
| What shape does the line have? | `lttb` (`x`, `y`, `threshold`) | About `threshold` whole rows, those whose removal would change the line's shape most |
| How far did it swing, and when? | `envelopeBin` (`x`, `y`, `buckets`) | The first, least, greatest and last row of each of `buckets` equal spans, so no spike is lost |

Either keeps rows the data holds, never an average, so a click on a point still finds its row. A few hundred to a
thousand rows is enough for a chart 1,000 pixels wide. Both read an ordered column: a scatter is not one, and is
better filtered, grouped, or drawn as a heatmap of counts.

## Static table with per-row actions against Box rows on the 200-row table (Phase 2549)

`table-200-static` expresses the same 200-row surface as `table-200` (`Box` card rows with `Markdown` + `Button`) and
`table-200-text` (`Box` card rows with `Text` + `Button`), but as a single `Fuaran.table` (`DataGrid` in `staticRows`
mode) carrying `RowAction` (`label: "+"`, `action: Print`) per row, inside the identical `dashboard "table" [ tick; ... ]`
envelope. Both instruments ran sequentially on one quiet machine (AMD Ryzen 9 9950X, 32 logical cores, 62 GiB, Windows 11
build 26300): Instrument 1 is `.NET 10` SSR (`Fuaran.UI.Ops.Benchmarks ssr-render 200`, 200 samples), and Instrument 2 is
headless Edge 159.0.4402.78 (`benchmarks/Fuaran.UI.Renderer.Benchmarks/reading-2549.json`, 30 samples, 0 console errors).

| Instrument & metric | `table-200` (`Box` + `Markdown`) | `table-200-text` (`Box` + `Text`) | `table-200-static` (`staticRows` + `RowAction`) |
|---|---:|---:|---:|
| Tree nodes | 802 | 802 | 3 |
| Browser DOM elements | 2,006 | 1,606 | 1,014 |
| Browser full render, total (median, ms) | 11.23 | 9.01 | 7.15 |
| Browser full render, construction (ms) | 4.86 | 3.19 | 2.81 |
| Browser full render, React render (ms) | 2.30 | 2.05 | 1.08 |
| Browser full render, commit (ms) | 0.33 | 0.37 | 0.24 |
| Browser full render, layout (ms) | 3.74 | 3.25 | 2.97 |
| Browser structural change, total (ms) | 6.42 | 4.53 | 3.40 |
| Browser one reactive write, total (ms) | 0.36 | 0.52 | 0.35 |
| Browser `RenderContext.create` (isolated, ms) | 0.230 | 0.240 | 0.135 |
| Browser `keyWalks` (isolated, ms) | 0.430 | 0.375 | 0.215 |
| Browser whole-tree construction (isolated, ms) | 4.56 | 1.89 | 2.15 |
| .NET SSR render median (µs) | 1,542.0 | 757.1 | 134.1 |
| .NET SSR allocation / render (bytes) | 4,900,656 | 2,716,832 | 834,832 |
| HTML output size (bytes) | 194,202 | 180,602 | 43,429 |

Collapsing 200 `Box` card subtrees (802 tree nodes) into one `DataGrid` (`staticRows` + `rowAction`, 3 tree nodes total)
cuts DOM elements by 49% against `table-200` (37% against `table-200-text`), halves React render (2.30 / 2.05 ms -> 1.08 ms)
and `keyWalks` (0.430 / 0.375 ms -> 0.215 ms), lowers browser full render by 36% (11.23 -> 7.15 ms) and structural re-render
by 47% (6.42 -> 3.40 ms), and speeds up .NET SSR by **11.5x** against `table-200` (**5.6x** against `table-200-text`) while
shrinking the emitted HTML by 78% (194,202 -> 43,429 bytes) and per-render heap allocation by 83%. Note that off-path
`constructWhole` on `table-200-static` (2.15 ms) is slightly above `table-200-text` (1.89 ms) because `staticGrid` builds
1,004 table elements and 200 `StaticRowAction` click handlers inside one `ElementPlan` pass, whereas `fullRender.construct`
and `reactRender` both favour `table-200-static` cleanly once wrapper overhead and React reconciliation are included.

## Client entry-chunk compute-evaluator decoupling (Phase 3359, D110)

Measured 2026-12-31 with **Fable 5.0.0 + Vite 6.4.3 (`esbuild` production minification, `--sourcemap`, `gzip -9`)** on
`samples/mvu-children` (this checkout, `Fuaran.Compute.DataFrame` 0.58.0 + `Fuaran.Compute.ColumnOps` 0.58.0, React and
optional AG peer packages externalised) and `fuaran-live` (sibling checkout at pinned `Fuaran.UI` 0.125.0, built read-only
with `VITE_DUAL_HOST=1` into an external scratch directory).

| Surface / build | Entry chunk (min / gzip-9) | `DataFrame.fs.js` (min / gz) | `Frame` + `Regression` + math (min / gz) | Async `QueryEvaluator` chunk | Static evaluator imports in `Renderer.Core` + `ComputeHost` |
|---|---:|---:|---:|---:|---|
| `samples/mvu-children` — **Before** Phase 3359 | 1,758,809 B / 507,946 B | 204,643 B / 59,432 B | 75,134 B / 26,975 B | _(none)_ | 5 (`BindingResolver`, `PreparedSources`, `GridModel`, `GridExport`, `GridEdit` -> `ColumnOps.apply`) |
| `samples/mvu-children` — **After** Phase 3359 (on `Fuaran.Compute.*` 0.58.0) | 1,784,164 B / 515,718 B | 204,654 B / 59,416 B | 76,207 B / 27,360 B | 2,383 B / 833 B | **0** (all 6 files verified; `ComputeHost.js` emits dynamic `import("../Fuaran.UI.Query/QueryEvaluator.js")`) |
| `samples/mvu-children` — **Controlled Probe B** (after Phase 3359 + pure `ColumnOps_streamWitness` + split `DataFrame.fs` evaluator) | **1,472,777 B / 421,340 B** (**-286,032 B / -86,606 B**) | **19,744 B / 5,462 B** (-90.4%) | **3,019 B / 1,465 B** (-96.0%) | _(split to lazy chunk)_ | **0** |
| `fuaran-live` `fableHost` (pinned 0.125.0 baseline, read-only) | 1,320,375 B / 363,495 B | 248,595 B / 72,061 B | 69,288 B / 25,337 B | _(pre-2539/3359)_ | Static (0.125.0) |
| `fuaran-live` `main` (pinned 0.125.0 baseline, read-only) | 2,407,712 B / 675,743 B | 249,212 B / 72,216 B | 69,730 B / 25,416 B | _(pre-2539/3359)_ | Static (0.125.0) |

**What the controlled probes proved (see [`COMPUTE-BUNDLE-READING.md`](COMPUTE-BUNDLE-READING.md) Stage 3):**
All five renderer-layer static evaluator leaks (`BindingResolver.fs`, `PreparedSources.fs`, `GridModel.fs`, `GridExport.fs`,
and `GridEdit.fs`) are closed, `ComputeHost.fs` emits a clean dynamic `import()` chunk (`QueryEvaluator-*.js`), and Probe B
proves that `samples/mvu-children` `Main.js` drops by **286,032 B minified (-16.3%) / 86,606 B gzip-9 (-17.0%)** once two
upstream `Fuaran.Compute.*` 0.58.0 module-level Rollup blockers are resolved in `fuaran-core-compute`:
1. `Fuaran.Compute.ColumnOps`'s unannotated top-level `ColumnOps_streamWitness = new StreamWitness$3(ColumnOps_apply, ...)` value, which prevents Rollup from tree-shaking `ColumnOps_apply -> DataFrame.evalPipeline` whenever `ColumnOp` codec types are imported.
2. `Fuaran.Compute.DataFrame`'s single ES module `DataFrame.fs.js` exporting both static codec/schema helpers (`aggFnTag`, `derivedColumnType`, `rowTokenString`) and `evalPipeline*`/`evalPrepared`, which prevents Rollup from moving the dynamically imported evaluator exports out of `Main.js` into `QueryEvaluator-*.js`.

## Client entry-chunk first-party chart and canvas decoupling (Phase 3357, D114)

Measured 2027-01-01 with **Fable 5.0.0 + Vite 6.4.3 (`esbuild` production minification, `--sourcemap`, `gzip -9`)** on
`samples/mvu-children` (React and optional AG peer packages externalised), comparing the baseline tree before Phase 3357
against the post-Phase-3357 tree with `Fuaran.UI.ChartContract`, `Render.ChartBundle.fs`, and `ChartHost.fs`.

| Build (`samples/mvu-children`) | Entry `Main.js` (min / gzip-9) | Chart + canvas + exploration in `Main.js` (min / gz) | Entry overhead (`ChartHost.js` + `ChartContract.js`) | Async `Render.ChartBundle` chunk (min / gzip-9) | Static chart/canvas imports in `Main.js` + entry `Render*.js` + `ChartHost.js` |
|---|---:|---:|---:|---:|---|
| **Before** Phase 3357 | 1,812,540 B / 519,763 B | 269,468 B / 92,213 B (`Charts.js` 197,259 B, `ChartExplorationControl.js` 26,931 B, `DrawingCanvas.js` 23,550 B, `ChartExploration.js` 15,199 B, `ChartGeometry.js` 6,529 B) | _(none)_ | _(none)_ | 7 (`Render.DataViz.js` 4, `Render.Memo.js` 2, `Render.js` 1) |
| **After** Phase 3357 | **1,466,913 B / 408,549 B** (**-345,627 B / -19.1% min**, **-111,214 B / -21.4% gzip-9**) | **0 B / 0 B** | 3,125 B / 1,411 B (`ChartHost.js` 2,259 B / 1,002 B + `ChartContract.js` 866 B / 409 B) | 352,944 B / 116,702 B (includes 76,458 B min / 23,104 B gz of chart-only `Fuaran.UI` helpers also evicted from `Main.js`) | **0** (`ChartHost.js` emits dynamic `import("./Render.ChartBundle.js")`) |

Splitting `ChartContract.fs` before `Charts.fs`, routing `ChartScene` and `chartPointClick` out of `Render.Memo.fs`,
making `ChartLoweringMemo.stageVia` generic in `'Staged`, and moving `Chart`/`Sparkline` lowering, `DrawingCanvas`, and
`ChartExplorationControl` behind `ChartHost`'s memoised `importValueDynamic ChartBundle.bundle` evicts both the entire
`269,468 B` chart/canvas/exploration closure and `76,458 B` of chart-only `Fuaran.UI` modules from `Main.js` — cutting
the chart-free entry chunk by **345,627 B minified (-19.1%) / 111,214 B gzip-9 (-21.4%)** while keeping `.NET`
rendering, `Render.chartPointClick`, and SSR parity 100% synchronous.
