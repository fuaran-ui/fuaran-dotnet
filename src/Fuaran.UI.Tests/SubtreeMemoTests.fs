module Fuaran.UI.Tests.SubtreeMemo

// ============================================================================
//  Phase 2547 — the subtree memo. `render` returns the element it built last
//  time for a node it has already rendered under the same context and store
//  write generation, when the context opts in. The client renderer's elements
//  are React elements and do not build on .NET, so this suite pins the three keys on
//  the memo's own value-level pieces — the decision (`SubtreeMemo.hit`), the
//  table (`tryGet` / `set`, keyed by node identity), the generation every
//  store write advances — and the default (`create` leaves it off). The
//  element half — a kept node returning the identical element, and a store
//  write, a new context, a new node and an action sink each defeating it — is
//  asserted on real elements by the Fable-run client render suite,
//  `tests/fable-render/SubtreeMemoTests.fs` (Phase 2550), in the gate's Fable
//  stage.
// ============================================================================

open Expecto
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer

let private nn (value: 'T) : obj = box value |> Unchecked.nonNull

let private tree () : Node<obj> =
    Fuaran.stack
        "root"
        { Defaults.stack with
            Children =
                [ Fuaran.heading
                      "h"
                      { Defaults.heading with
                          Text = TextSource.Literal "memoised text" } ] }

/// An element stand-in: the memo never inspects it, so its identity is all a
/// test needs. `Unchecked.defaultof` keeps the renderer's .NET element shim out of the way.
let private element () : RenderedElement = Unchecked.defaultof<RenderedElement>

let private entry (context: obj) (generation: int) : Render.SubtreeMemo.Entry =
    { Context = context
      Generation = generation
      Element = element () }

[<Tests>]
let subtreeMemo =
    testList
        "Phase 2547 — the subtree memo"
        [ test "off by default: `create` leaves the memo off" {
              let node = tree ()
              let ctx = Render.RenderContext.create BindingResolver.empty ignore node
              Expect.isFalse ctx.SubtreeMemo "a host opts in with `with SubtreeMemo = true`"
          }

          test "the decision: the same context at the same generation hits" {
              let ctx = nn (tree ())

              Expect.isTrue
                  (Option.isSome (Render.SubtreeMemo.hit (Some(entry ctx 7)) ctx 7))
                  "a hit serves the entry's element"
          }

          test "the decision: no entry misses" {
              Expect.isTrue
                  (Option.isNone (Render.SubtreeMemo.hit None (nn (tree ())) 7))
                  "nothing built, nothing served"
          }

          test "the decision: a later generation misses" {
              let ctx = nn (tree ())

              Expect.isTrue
                  (Option.isNone (Render.SubtreeMemo.hit (Some(entry ctx 7)) ctx 8))
                  "an element built before a write is never served after one"
          }

          test "the decision: a structurally equal context that is a different value misses" {
              let a = nn (tree ())
              let b = nn (tree ())

              Expect.isTrue
                  (Option.isNone (Render.SubtreeMemo.hit (Some(entry a 7)) b 7))
                  "the context key is identity, not structure"
          }

          test "the table is keyed by node identity" {
              let node = tree ()
              let other = tree ()
              let ctx = nn (tree ())
              Render.SubtreeMemo.set (nn node) (entry ctx 1)
              Expect.isTrue (Option.isSome (Render.SubtreeMemo.tryGet (nn node))) "the node that was set is found"

              Expect.isTrue
                  (Option.isNone (Render.SubtreeMemo.tryGet (nn other)))
                  "a structurally equal node that is a different value is not"
          }

          test "the table serves the latest entry for a node" {
              let node = tree ()
              let first = nn (tree ())
              let second = nn (tree ())
              Render.SubtreeMemo.set (nn node) (entry first 1)
              Render.SubtreeMemo.set (nn node) (entry second 2)

              match Render.SubtreeMemo.tryGet (nn node) with
              | Some e ->
                  Expect.isTrue
                      (obj.ReferenceEquals(e.Context, second) && e.Generation = 2)
                      "a rebuild replaces the entry"
              | None -> failtest "the node was set"
          }

          test "a state write, removal and reset each advance the generation" {
              StateStore.reset ()
              let before = StateStore.generation ()
              StateStore.set "memo.probe" (nn 1.0)
              Expect.isGreaterThan (StateStore.generation ()) before "a write advances the generation"
              let afterSet = StateStore.generation ()
              StateStore.remove "memo.probe"
              Expect.isGreaterThan (StateStore.generation ()) afterSet "a removal advances it too"
              let afterRemove = StateStore.generation ()
              StateStore.reset ()
              Expect.isGreaterThan (StateStore.generation ()) afterRemove "a reset advances it too"
          }

          test "a filter, selection or query write advances the generation too" {
              let g0 = StateStore.generation ()
              FilterStore.set "memo.filter" (nn "x")
              let g1 = StateStore.generation ()
              SelectionStore.set "memo.node" (nn "row")
              let g2 = StateStore.generation ()
              QueryStore.set "memo.query" (nn "rows")
              let g3 = StateStore.generation ()
              Expect.isTrue (g0 < g1 && g1 < g2 && g2 < g3) "every wrapped store writes through the one generation"
              FilterStore.reset ()
              SelectionStore.reset ()
              QueryStore.reset ()
          }

          test "a scoped store's write advances the generation" {
              StateStore.resetAllScopes ()
              let before = StateStore.generation ()
              (StateStore.forScope "memo-scope").Set("k", nn 1.0)
              Expect.isGreaterThan (StateStore.generation ()) before "a scope is an instance of the same store"
              StateStore.resetAllScopes ()
          }

          test "Phase 3041: fresh RenderContext wrapper with identical stable environment hits SubtreeMemo" {
              let node = tree ()
              let prepared = Render.RenderContext.prepare node
              let sources = BindingResolver.empty
              let dispatch: obj -> unit = ignore

              let ctx1 =
                  { Render.RenderContext.ofPrepared prepared sources dispatch with
                      SubtreeMemo = true }

              let ctx2 =
                  { Render.RenderContext.ofPrepared prepared sources dispatch with
                      SubtreeMemo = true
                      CurrentNodeId = Some "other-node" }

              let env1 = nn (Render.SubtreeMemo.envOf ctx1)
              let env2 = nn (Render.SubtreeMemo.envOf ctx2)

              Expect.isTrue
                  (Option.isSome (Render.SubtreeMemo.hit (Some(entry env1 10)) env2 10))
                  "new RenderContext wrapper and per-traversal CurrentNodeId change still hit when stable env is unchanged"
          }

          test "Phase 3041: changing any stable environment input misses SubtreeMemo" {
              let node = tree ()
              let prepared = Render.RenderContext.prepare node
              let sources = BindingResolver.empty
              let dispatch: obj -> unit = ignore

              let baseCtx =
                  { Render.RenderContext.ofPrepared prepared sources dispatch with
                      SubtreeMemo = true }

              let baseEnv = nn (Render.SubtreeMemo.envOf baseCtx)

              let diffSources =
                  { baseCtx with
                      Sources =
                          { sources with
                              Now = "2026-12-30T00:00:00Z" } }

              let diffDispatch =
                  { baseCtx with
                      Dispatch = (fun _ -> ()) }

              let diffPolicy =
                  { baseCtx with
                      Policy =
                          { baseCtx.Policy with
                              Scope = Some "tenant-a" } }

              let diffBoundary = { baseCtx with InErrorBoundary = true }

              Expect.isNone
                  (Render.SubtreeMemo.hit (Some(entry baseEnv 10)) (nn (Render.SubtreeMemo.envOf diffSources)) 10)
                  "changed Sources misses"

              Expect.isNone
                  (Render.SubtreeMemo.hit (Some(entry baseEnv 10)) (nn (Render.SubtreeMemo.envOf diffDispatch)) 10)
                  "changed Dispatch misses"

              Expect.isNone
                  (Render.SubtreeMemo.hit (Some(entry baseEnv 10)) (nn (Render.SubtreeMemo.envOf diffPolicy)) 10)
                  "changed Policy misses"

              Expect.isNone
                  (Render.SubtreeMemo.hit (Some(entry baseEnv 10)) (nn (Render.SubtreeMemo.envOf diffBoundary)) 10)
                  "changed InErrorBoundary misses"
          }

          test "Phase 3041 (clause F9): InnerHtmlPropCache evicts LRU entry instead of clearing whole cache" {
              let cache = Render.InnerHtmlPropCache<string>(3)
              let mutable created = 0

              let mk (k: string) =
                  created <- created + 1
                  sprintf "%s#%d" k created

              let a = cache.GetOrAdd("<a>", mk)
              let _ = cache.GetOrAdd("<b>", mk)
              let c = cache.GetOrAdd("<c>", mk)
              Expect.equal cache.Count 3 "cache at capacity"

              // Touch <a> so <b> becomes the least-recently-used entry.
              let aHit = cache.GetOrAdd("<a>", mk)
              Expect.equal aHit a "hit returns cached value without recreating"
              Expect.equal created 3 "no new creation on hit"

              // Inserting <d> must evict ONLY <b>, preserving MRU entries <a> and <c>.
              let _ = cache.GetOrAdd("<d>", mk)
              Expect.equal cache.Count 3 "count stays bounded at capacity"
              Expect.equal (cache.TryGet "<a>") (Some a) "MRU <a> survives eviction"
              Expect.equal (cache.TryGet "<c>") (Some c) "MRU <c> survives eviction"
              Expect.isNone (cache.TryGet "<b>") "LRU <b> was evicted"
          } ]
