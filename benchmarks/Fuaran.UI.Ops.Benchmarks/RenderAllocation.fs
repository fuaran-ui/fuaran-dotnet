module Fuaran.UI.Ops.Benchmarks.RenderAllocation

open System
open System.Diagnostics
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer

// ============================================================================
//  RenderAllocation (Phase 207) — the RENDER-SPINE micro-case family, off the
//  BenchmarkDotNet hot path.
//
//  Phase 207 removed three per-node / per-frame allocators from the renderers:
//  the `sprintf` class + ARIA-id construction (now the `Css` / `Ids` inline
//  vocabulary), the bottom-up `Set.union` reactive key walk (now one `HashSet`
//  DFS), and the four throwaway snapshot `Map`s the reactive path built per
//  render to merge the live stores (now each store's `overlayOnto` read view).
//
//  All three edits are OUTPUT-IDENTICAL, so nothing in the test suite can see a
//  regression in them. The `HotPathVocabularyTests` guard catches a revert of
//  the SHAPE; this family gives the Phase 201 perf gate a NUMBER for the cost,
//  so a change that keeps the named primitives but makes them expensive is
//  visible too.
//
//  Measured HERE rather than in a BenchmarkDotNet class, for the `AppendRate`
//  reason: what matters is allocated bytes per operation over a realistic tree,
//  which `GC.GetAllocatedBytesForCurrentThread` reports directly and a
//  repeat-the-same-call hot loop reports awkwardly.
//
//  THE FULL RENDER is deliberately NOT measured here. `Render.render` returns a
//  Feliz `ReactElement`, and on .NET that is a description rather than a
//  rendered surface — its allocation profile is Feliz's, not the render spine's,
//  and it would swamp exactly the costs this phase moved. What is measured is
//  the spine: the vocabulary a node's chrome is built from, the reactive walk a
//  frame pays before it renders anything, and the store merge that precedes it.
//
//  The SERVER renderer is a different function, and it IS measured here, in the
//  SSR family at the end of this file (Phase 3058): `Renderer.Server.Render.render`
//  emits the HTML string itself through its own string emitter, with no Feliz in
//  the path, so its time and allocation are the render's own and nothing else's.
// ============================================================================

/// Boxed-value helper — the `Corpus` / `FragmentMemoTests` `Unchecked.nonNull`
/// discipline, so the `obj`-typed store values type-check under nullable
/// reference types.
let private v (x: obj | null) : obj = Unchecked.nonNull x

/// One render-spine scenario: a tree at a representative size, with a live
/// store populated to match. Sizes mirror `Corpus`'s (a card / a metric panel /
/// a dense dashboard region) so the two families' curves are readable together.
type Scenario =
    {
        Name: string
        /// Nodes in `Tree`, including the root.
        NodeCount: int
        /// Distinct `Binding.State` keys the tree reads.
        KeyCount: int
        Tree: Node<unit>
    }

/// A dashboard of `leafCount` state-bound metrics — the shape the reactive
/// re-render path walks on every frame. Every metric reads a DISTINCT key, so
/// the key walk does real collection work rather than deduplicating one key
/// `leafCount` times.
let private mkTree (leafCount: int) : Node<unit> =
    let children =
        [ for i in 0 .. leafCount - 1 ->
              Fuaran.metric
                  $"metric-{i}"
                  { Defaults.metric with
                      Label = TextSource.Literal $"Metric {i}"
                      Value = Binding.State($"metric.{i}", Option.None) }
              |> Node.withTone (if i % 2 = 0 then ToneVariant.Brand else ToneVariant.Subdued) ]

    Fuaran.dashboard
        "render-root"
        { Defaults.dashboard<unit> with
            Children = children }

let private scenario (name: string) (leafCount: int) : Scenario =
    { Name = name
      NodeCount = leafCount + 1
      KeyCount = leafCount
      Tree = mkTree leafCount }

/// ≈ a single card.
let small = scenario "Small" 4

/// ≈ a metric panel.
let medium = scenario "Medium" 16

/// ≈ a dense dashboard region.
let large = scenario "Large" 64

/// All three sizes, smallest-first.
let all = [ small; medium; large ]

// ─── Measurement ───────────────────────────────────────────────────────────

/// Mean wall-time (ns) and allocation (bytes) per invocation of `work`, over
/// `count` iterations, after a warm-up pass that takes the JIT out of the
/// measurement. `work` returns an `int` derived from its result, accumulated
/// into a sink so the call cannot be optimised away — an `int` rather than the
/// result itself so the harness's own boxing never enters the allocation count
/// it is reporting.
let private measureOp (count: int) (work: unit -> int) : float * float =
    let mutable sink = 0

    for _ in 1 .. min count 256 do
        sink <- sink + work ()

    let allocBefore = GC.GetAllocatedBytesForCurrentThread()
    let sw = Stopwatch.StartNew()

    for _ in 1..count do
        sink <- sink + work ()

    sw.Stop()
    let allocAfter = GC.GetAllocatedBytesForCurrentThread()

    if sink = Int32.MinValue then
        // Unreachable in practice; keeps `sink` live so the loop is not elided.
        printfn "sink=%d" sink

    let meanNs = sw.Elapsed.TotalMilliseconds * 1_000_000.0 / float count
    let allocB = float (allocAfter - allocBefore) / float count
    meanNs, allocB

/// The reactive subscription walk one frame pays before it renders anything:
/// `collectStateKeys` over the whole tree. Per TREE, not per node.
let measureStateKeys (s: Scenario) (count: int) : float * float =
    measureOp count (fun () -> (Render.collectStateKeys s.Tree).Count)

/// The live-store merge the reactive render path performs per frame, once per
/// channel. Measured on a PRIVATE store instance holding one value per key the
/// tree reads, so the number is a function of the scenario and not of whatever
/// else a process-global store happens to hold.
let measureLiveStateMerge (s: Scenario) (count: int) : float * float =
    let store = StateStore.StateStoreInstance $"fuaran.bench.{s.Name}."

    for i in 0 .. s.KeyCount - 1 do
        store.Set($"metric.{i}", v (box (float i)))

    let hostSources: Map<string, obj> = Map.ofList [ "host.locale", v (box "en-GB") ]

    measureOp count (fun () -> (store.OverlayOnto(hostSources, id)).Count)

/// The per-node class + ARIA-id vocabulary, once per node of the tree: the
/// `Theme.nodeClassName` composition plus the `Css` / `Ids` builders a node's
/// chrome reaches for. Reported per TREE so it scales with `NodeCount` like the
/// other two, keeping the three metrics comparable at a glance.
let measureClassVocabulary (s: Scenario) (count: int) : float * float =
    let kind = NodeKind.Metric Defaults.metric

    let style =
        { Defaults.style with
            Tone = ToneVariant.Brand }

    measureOp count (fun () ->
        let mutable acc = 0

        for i in 0 .. s.NodeCount - 1 do
            acc <-
                acc
                + (Theme.nodeClassName kind style).Length
                + (Css.metric (Theme.toneVar ToneVariant.Brand)).Length
                + (Css.fact (Theme.toneVar ToneVariant.Subdued) "").Length
                + (Ids.tab "render-root" i).Length

        acc)

// ─── Fragment expansion (Phase 1151) ───────────────────────────────────────
//
//  The fourth render-spine family, and the one this harness exists to make
//  visible: a `FragmentRef` expands by deep-copying the whole fragment body with
//  every interior id rewritten, and before Phase 1151 that copy was paid again
//  on every render of every ref. The memo is OUTPUT-IDENTICAL, so nothing in the
//  test suite can see it removed and nothing but a number can see it made
//  expensive — which is exactly the gap the Phase 201 gate is for.
//
//  Both sides are measured against the SAME tree and the SAME prefix, so the
//  pair reads as a before/after on one line: `uncached` is the walk as it stood
//  after Phase 207, `memo` is the same walk through the cache. Per the estate's
//  pre-publication framing these are absolute numbers for a gate to hold, not a
//  regression assertion this phase makes.

/// A fragment body at the scenario's size — the subtree an expansion copies.
let private fragmentBody (s: Scenario) : Node<unit> = mkTree (s.NodeCount - 1)

/// The uncached expansion: the id-rewriting walk itself, once per call. This is
/// what a re-render paid per ref before the memo.
let measureFragmentExpansionUncached (s: Scenario) (count: int) : float * float =
    let b = fragmentBody s
    measureOp count (fun () -> (Render.expandFragmentUncached "ref1." b).Id.Length)

/// The memoised expansion: the same call through the process-global cache, with
/// the body instance and prefix stable across calls — the reactive-re-render
/// case, where a tree held in state is re-rendered against the same body. The
/// cache is cleared first so the first call is an honest miss.
let measureFragmentExpansionMemo (s: Scenario) (count: int) : float * float =
    let b = fragmentBody s
    FragmentExpansion.clear ()
    measureOp count (fun () -> (Render.expandFragment "ref1." b).Id.Length)

// ─── SSR HTML generation (Phase 3058) ──────────────────────────────────────
//
//  The full server render, surface by surface: `Renderer.Server.Render.render`
//  from a `Node` to the HTML string a page ships, and `Hydration.renderHydratable`,
//  the same string plus the embedded wire tree a client hydrates from. The
//  surfaces are the renderer benchmark's own (`Surfaces.fs`, linked rather than
//  copied), so the client and server readings name the same trees.
//
//  Each render is timed on its own and the MEDIAN reported, so one collection
//  pause moves one sample rather than the figure. Allocation is the whole run's
//  `GC.GetAllocatedBytesForCurrentThread` delta over the render count, and the
//  output size is the UTF-8 byte count of the HTML, which is also the leg's
//  checksum: every render of a surface must produce the same byte count, or the
//  leg fails rather than reporting a figure over two different outputs.

/// One SSR leg: a named surface, the sources it renders against, and the render.
type SsrLeg =
    { Name: string; Render: unit -> string }

/// The filter values `sites-24`'s charts read, one per declared chip, so every
/// Transform runs its filter and its tail rather than stopping at an unbound
/// parameter.
let private siteFilters: Map<string, obj> =
    Map.ofList
        [ "region", v (box "north")
          "genre", v (box "drama")
          "month", v (box "jan")
          "floor", v (box 10.0) ]

let private surface (name: string) : Fuaran.UI.Renderer.Benchmarks.Surfaces.Surface =
    Fuaran.UI.Renderer.Benchmarks.Surfaces.all |> List.find (fun s -> s.Name = name)

/// The surface's tree as the server renderer takes it, and sources holding one
/// value for the key its write channel names.
let private ssrInput (name: string) : Node<obj> * BindingSources =
    let s = surface name
    // The surfaces dispatch no message on the server; `box ()` is null, so a plain object stands in.
    let tree = Node.mapMsg (fun () -> obj ()) s.Tree
    let first = fst s.Values

    let sources =
        match s.Channel with
        | Fuaran.UI.Renderer.Benchmarks.Surfaces.StateWrite ->
            { Fuaran.UI.BindingSources.empty with
                State = Map.ofList [ s.Key, first ] }
        | Fuaran.UI.Renderer.Benchmarks.Surfaces.FilterWrite ->
            { Fuaran.UI.BindingSources.empty with
                Filters = siteFilters }

    tree, sources

let private renderLeg (name: string) : SsrLeg =
    let tree, sources = ssrInput name

    { Name = name
      Render = fun () -> Fuaran.UI.Renderer.Server.Render.render sources tree }

let private hydratableLeg (name: string) : SsrLeg =
    let tree, sources = ssrInput name

    { Name = $"hydratable.{name}"
      Render = fun () -> Fuaran.UI.Renderer.Server.Hydration.renderHydratable sources tree }

/// The four SSR legs: three surfaces through `render`, and `catalog` (every kind
/// the catalog declares) through `renderHydratable`.
let ssrLegs: SsrLeg list =
    [ renderLeg "sites-24"
      renderLeg "catalog"
      renderLeg "table-200"
      renderLeg "table-200-text"
      renderLeg "table-200-static"
      hydratableLeg "catalog" ]

/// One leg's reading.
type SsrReading =
    { MedianNs: float
      AllocB: float
      OutputBytes: int }

/// Median time, mean allocation and output bytes per render, over `count`
/// renders after `warmup` untimed ones. Fails when two renders of the leg differ
/// in output size: a non-deterministic surface has no single figure.
let measureSsr (leg: SsrLeg) (warmup: int) (count: int) : SsrReading =
    let bytesOf (html: string) = Text.Encoding.UTF8.GetByteCount html
    let expected = bytesOf (leg.Render())

    for _ in 1..warmup do
        leg.Render() |> ignore

    let samples = Array.zeroCreate<int64> count
    let mutable mismatch = 0
    let allocBefore = GC.GetAllocatedBytesForCurrentThread()

    for i in 0 .. count - 1 do
        let t0 = Stopwatch.GetTimestamp()
        let html = leg.Render()
        samples[i] <- Stopwatch.GetTimestamp() - t0

        // Outside the timed window; `GetByteCount` allocates nothing.
        if bytesOf html <> expected then
            mismatch <- mismatch + 1

    let allocAfter = GC.GetAllocatedBytesForCurrentThread()

    if mismatch > 0 then
        failwithf "ssr leg %s: %d render(s) differed from the first's %d bytes" leg.Name mismatch expected

    Array.sortInPlace samples

    let median =
        if count % 2 = 1 then
            float samples[count / 2]
        else
            (float samples[count / 2 - 1] + float samples[count / 2]) / 2.0

    { MedianNs = median * 1e9 / float Stopwatch.Frequency
      AllocB = float (allocAfter - allocBefore) / float count
      OutputBytes = expected }
