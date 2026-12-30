module Fuaran.UI.Renderer.FragmentExpansion

open Fuaran.UI.Types
open Fuaran.UI.FragmentMemo

// ============================================================================
//  FragmentExpansion — the fragment-expansion memo and its lifetime owner.
//
//  A `FragmentRef` expands by deep-copying the referenced fragment body with
//  every interior `NodeId` rewritten under the ref's own id. That copy is a
//  whole-subtree walk, and it is paid again on every render of every ref — the
//  render-side twin of the memoisation the apply engine already has.
//
//  WHAT THIS CACHES, AND WHERE THE PREVIOUS ATTEMPT WENT WRONG. Caching the
//  expansion per `(fragment NAME, prefix)` on the per-render context is unsound
//  AND ineffective, and both halves matter:
//
//    * INEFFECTIVE — `prefix` is the REF's own node id, so within one render
//      pass every key is already distinct and a per-render cache can never hit.
//    * UNSOUND — the fragment NAME is not the input to the expansion. A
//      different tree may declare a different body under the same name (the
//      registry holds one body per name PER TREE), so a name-keyed cache serves one
//      tree's body to another tree's ref.
//
//  So the key here is the BODY INSTANCE plus the prefix. The body is immutable
//  and, with the prefix, is the whole input to the expansion — a different body
//  is a different key BY CONSTRUCTION rather than by a check anyone has to
//  remember. Identity rather than a content digest, because digesting the body
//  costs exactly the subtree walk the memo exists to avoid (the argument
//  `BoundedRefMemo`'s own header makes).
//
//  And because the key is an instance rather than a name, the cache is free to
//  outlive any one render — which is what makes it hit at all. It hits ACROSS
//  renders: a tree decoded from the wire and held in state is re-rendered on
//  every state change against the SAME body instance. Where a host instead
//  rebuilds its tree from a view function each render, the instance changes and
//  the memo misses at the cost of a bounded pointer scan.
//
//  LIFETIME. One process-global cache, owned here — the ownership class the
//  renderer's `StateStore` default store, `ChangeHub` and `Affordances` already
//  occupy. Not `RenderContext` (built fresh at every entry point, so it could
//  never hit, and widening a public record is a breaking change), and not
//  `IFuaranRuntime` (a published host interface; adding a member breaks every
//  implementation, and each host would then own a policy the renderer is better
//  placed to decide once). Deliberately NOT scope-keyed the way `StateStore` is:
//  that store needs `forScope` because its keys are STRINGS a guest and a host
//  can both spell, whereas reference identity cannot collide across scopes at
//  all.
//
//  BOUND. Two levels, each an LRU: 64 distinct bodies, 128 prefixes per body, so
//  at most 8192 namespaced bodies are retained and the strong references the
//  memo holds to bodies are bounded too. Entries rather than bytes — a portable
//  byte estimate of an `'Msg`-carrying tree does not exist under Fable, and a
//  wrong one is worse than a coarse count.
//
//  CONCURRENCY. On .NET every probe and every store runs under a private
//  monitor; the COMPUTE runs outside it, so the critical section is a pointer
//  scan and a dictionary probe rather than a subtree walk. Two threads racing
//  one key both compute and the later store wins — the results are structurally
//  identical because the expansion is a pure function of `(prefix, body)`, so a
//  race costs one recomputation and can neither corrupt the store nor serve a
//  wrong answer. Under Fable the guard compiles out: `lock` is not portable
//  there and the browser is one event loop. That single `#if` is the ENTIRE
//  divergence between the two pipelines, and it is not on the result path —
//  which is what makes "identical output with and without the cache" true on
//  both by construction. Deliberately not `ConcurrentDictionary` (.NET-only,
//  would fork the implementation) and not `[<ThreadStatic>]` (would silently
//  disable the memo on a host that renders on a thread-pool thread per request
//  — precisely the host that benefits most).
// ============================================================================

/// Run `f` under the cache's mutual exclusion. On .NET that is a monitor on the
/// owning cache's private sync root; under Fable there is one event loop and
/// `lock` is not portable, so the guard is the identity.
#if FABLE_COMPILER
let inline private guarded (_syncRoot: obj) (f: unit -> 'T) : 'T = f ()
#else
let inline private guarded (syncRoot: obj) (f: unit -> 'T) : 'T = lock syncRoot f
#endif

/// Default bound: distinct fragment BODY INSTANCES retained.
let defaultBodyCapacity = 64

/// Default bound: distinct prefixes retained per body (Phase 3041 — raised from
/// 32 to 128 to avoid thrashing on 40+ ref shells).
let defaultPrefixCapacity = 128

/// A bounded, lifetime-owning memo of namespaced fragment bodies, keyed by
/// `(body instance, prefix)`.
///
/// Values are held erased because the cache is process-global and the tree it
/// caches is generic in `'Msg`. The unbox on the hit path is safe by
/// construction, not by convention: the value under a key was produced by
/// applying the caller's own `compute` to THAT key, so it has the key's type.
/// The same object cannot be a `Node<int>` and a `Node<string>`, and on the
/// Fable pipeline generics are erased so the cast is not emitted at all.
/// Boxing a `Node<'Msg>` allocates nothing — it is a record, so `box` is a cast.
///
/// The erased type is `objnull` (`obj | null`), not `obj`, and the distinction is
/// load-bearing rather than cosmetic. `box` is typed `'T -> objnull` under F# 10's
/// nullness checker, because the operand's own type is free to admit null; a slot
/// declared `obj` therefore cannot hold what `box` produces without an implicit
/// widening the checker refuses (FS3261, and the repo builds warnings as errors —
/// the Fable leg, which compiles this source under the entry project's
/// nullness-enabled settings, is where that refusal surfaces). Declaring the slot
/// `objnull` states the type the values actually have instead of asserting them
/// non-null at the boundary. Nothing about the memo's behaviour changes: no store
/// writes null, so no probe ever reads one, and a miss stays the `None` of
/// `TryGet` rather than a null value — absence and emptiness remain different
/// things, which is what keeps the hit/miss accounting meaningful.
type FragmentExpansionCache(bodyCapacity: int, prefixCapacity: int) =
    let prefixCapacity = max 1 prefixCapacity
    let bodies = BoundedRefMemo<objnull, BoundedLru<objnull>>(bodyCapacity)
    let syncRoot = obj ()
    let mutable hits = 0
    let mutable misses = 0

    /// The prefix slot for a body, minted on first sight. Callers hold the lock.
    let slotFor (body: objnull) : BoundedLru<objnull> =
        bodies.GetOrAdd(body, (fun _ -> BoundedLru<objnull>(prefixCapacity)))

    /// The configured bound on distinct body instances.
    member _.BodyCapacity = bodies.Capacity

    /// The configured bound on distinct prefixes per body.
    member _.PrefixCapacity = prefixCapacity

    /// Distinct body instances currently retained.
    member _.Count = bodies.Count

    /// Cumulative expansion hits since construction (or the last `Clear`).
    member _.Hits = hits

    /// Cumulative expansion misses since construction (or the last `Clear`).
    member _.Misses = misses

    /// The namespaced body for `(body, prefix)`, computing it with `compute` on
    /// a miss and storing the result.
    ///
    /// `compute` MUST be a pure function of the body it is handed (the renderer
    /// passes the id-rewriting walk, which is), because a hit skips it entirely
    /// and a concurrent miss may run it twice.
    member _.Expand(body: Node<'Msg>, prefix: string, compute: Node<'Msg> -> Node<'Msg>) : Node<'Msg> =
        let key = box body

        let cached =
            guarded syncRoot (fun () ->
                let slot = slotFor key

                match slot.TryGet prefix with
                | Some v ->
                    hits <- hits + 1
                    Some v
                | None ->
                    misses <- misses + 1
                    None)

        match cached with
        | Some v -> unbox<Node<'Msg>> v
        | None ->
            // Outside the lock, deliberately — see the CONCURRENCY note above.
            let expanded = compute body
            guarded syncRoot (fun () -> (slotFor key).Set(prefix, box expanded))
            expanded

    /// Drop every entry and reset the hit/miss counters.
    member _.Clear() : unit =
        guarded syncRoot (fun () ->
            bodies.Clear()
            hits <- 0
            misses <- 0)

/// The process-global expansion cache — the seam that outlives renders. A host
/// borrows it ambiently through `expand`; nothing is threaded through
/// `RenderContext`.
let private defaultCache =
    FragmentExpansionCache(defaultBodyCapacity, defaultPrefixCapacity)

/// The named expansion primitive: the namespaced form of `body` under `prefix`,
/// computed by `compute` on a miss and served from the process-global cache on a
/// hit.
let expand (body: Node<'Msg>) (prefix: string) (compute: Node<'Msg> -> Node<'Msg>) : Node<'Msg> =
    defaultCache.Expand(body, prefix, compute)

/// Drop every cached expansion. A host that wants the memory back calls this;
/// the bound means it never has to.
let clear () : unit = defaultCache.Clear()

/// `(hits, misses)` on the process-global cache since construction or the last
/// `clear`.
let stats () : int * int = defaultCache.Hits, defaultCache.Misses

/// Distinct fragment body instances the process-global cache currently retains.
let count () : int = defaultCache.Count

// ─── The id-namespacing walk (Phase 2041) ──────────────────────────────────

/// The prefix a `FragmentRef` namespaces its expansion under: the ref's own
/// (already fully-prefixed) node id plus `"."`, so two refs to one fragment
/// produce `ref1.btn` / `ref2.btn` and a nested expansion produces
/// `outerRef.innerRef.btn` without re-concatenating an ambient prefix.
let refPrefix (refNodeId: string) : string = refNodeId + "."

/// Rewrite every interior `NodeId` of a fragment body by prepending `prefix`.
///
/// THE walk, shared by the client and the server renderer (Phase 2041): before
/// it moved here the client namespaced and the server did not, so a doubly
/// referenced fragment emitted duplicate DOM ids under SSR and different ids
/// from the client, which a hydrating client then disagreed with.
///
/// It descends `NodeChildren.Reach.fragmentScope` — the ordered child lists, a
/// `FragmentDecl` body, the `ErrorBoundary` arms, every `Switch` case and
/// default, and the two `state` alternatives (`state.onLoading`,
/// `state.onEmpty`), which render in place of their node and so must be
/// DOM-unique across two references to one body (Phase 2285, §8.1). Nothing
/// else: the envelope `fallback` and a slot argument keep their ids, a `Mount`
/// guest is its own scope, and nothing under a `Tree` is a `Node`. Bindings,
/// `Custom` props and accessibility references are not id-bearing here and are
/// left alone.
///
/// Uncached; the renderers reach it through `expandNamespaced`.
let rec namespaceIds<'Msg> (prefix: string) (node: Node<'Msg>) : Node<'Msg> =
    let held, put =
        Fuaran.UI.NodeChildren.lens Fuaran.UI.NodeChildren.Reach.fragmentScope node

    let rebuilt =
        match held with
        | [] -> node
        | children -> put (List.map (namespaceIds prefix) children)

    { rebuilt with Id = prefix + node.Id }

/// The fragment `body` namespaced under `prefix` by `namespaceIds`, served from
/// the process-global cache. The one expansion both renderers call, so the
/// cache — keyed on `(body instance, prefix)` and not on the walk — can never
/// hold one renderer's expansion under a key the other reads.
let expandNamespaced<'Msg> (prefix: string) (body: Node<'Msg>) : Node<'Msg> =
    expand body prefix (namespaceIds prefix)

// ─── The fragment registry walk (Phase 2244) ───────────────────────────────

/// Collect every `FragmentDecl` body the tree declares, by name, folding into
/// `acc` under `key name` — THE registry walk both renderers build their
/// context's fragment table with (the client keys by `FragmentId`, the server
/// by the bare name). Until Phase 2244 each renderer carried its own copy; the
/// copies happened to agree, and nothing but a test said they had to.
///
/// The enumeration, decided once here:
///
/// - WHICH children: `NodeChildren.Reach.fragmentScope` — every container's
///   ordered child list, a `FragmentDecl`'s body, both `ErrorBoundary` arms,
///   every `Switch` case child and its default, and `state.onLoading` /
///   `state.onEmpty`, which render in place of their node and so can declare
///   fragments too (Phase 2285: the same answer as every other host). The same
///   reach `namespaceIds` above rewrites through, so a decl is registered
///   exactly where an expansion would namespace it.
/// - WHICH are not entered: the envelope `fallback`; a `FragmentRef`'s slot
///   arguments and a `Mount`'s inputs, which belong to the scope they are
///   passed into; and a `Mount` guest, which is a separate scope with its own
///   fragment table resolved by its own loader. A decl in any of those places
///   is not in the registry.
/// - IN WHICH ORDER: pre-order, children left to right in `NodeChildren`'s
///   canonical order (a container's list, then `state.onLoading` and
///   `state.onEmpty`, then the kind's arms: an `ErrorBoundary`'s child before
///   its fallback, `Switch` cases in declaration order, then the default). A
///   decl is registered before anything inside its body.
/// - ON A REPEATED NAME: the LAST decl in that order wins. Validator FUARAN056
///   refuses duplicate names, so this only decides already-invalid trees; it is
///   stated so both renderers decide them the same way.
///
/// The renderers normally take the registry from the render pass
/// (`registryOf`); this walk is the canonical definition of it.
///
/// ITERATIVE, with an explicit stack (Phase 781): a recursive
/// walk would overflow on a tree deep enough to make the renderers' depth guard
/// unreachable. The stack is an F# list so the walk lowers unchanged under Fable.
let collectFragments<'Key, 'Msg when 'Key: comparison>
    (key: string -> 'Key)
    (acc: Map<'Key, Node<'Msg>>)
    (node: Node<'Msg>)
    : Map<'Key, Node<'Msg>> =
    let mutable pending = [ node ]
    let mutable result = acc

    while not (List.isEmpty pending) do
        let current = List.head pending

        match current.Kind with
        | NodeKind.FragmentDecl spec -> result <- Map.add (key spec.Name) spec.Body result
        | _ -> ()

        pending <-
            Fuaran.UI.NodeChildren.children Fuaran.UI.NodeChildren.Reach.fragmentScope current
            @ List.tail pending

    result

/// Phase 2069 — the registry from the declarations the render pass found
/// (`BindingWalk.RenderFacts.Fragments`), with no walk of its own. That pass
/// visits in its own order, which matters only to a repeated name, so such a tree
/// (already invalid, FUARAN056) takes `collectFragments` for the canonical
/// last-decl-wins answer.
let registryOf<'Key, 'Msg when 'Key: comparison>
    (key: string -> 'Key)
    (node: Node<'Msg>)
    (decls: (string * Node<'Msg>) list)
    : Map<'Key, Node<'Msg>> =
    let registry =
        decls
        |> List.fold (fun acc (name, body) -> Map.add (key name) body acc) Map.empty

    if Map.count registry = List.length decls then
        registry
    else
        collectFragments key Map.empty node

/// Mutable per-render resource budget shared across an entire tree render pass
/// (WIRE_FORMAT.md §21.11): caps global `FragmentRef` expanded nodes at `MaxNodes`
/// and cumulative rendered `Skeleton` rows at `MaxSkeletonRows`.
type RenderBudget =
    { mutable ExpandedNodes: int
      mutable SkeletonRows: int }

let createBudget () : RenderBudget = { ExpandedNodes = 0; SkeletonRows = 0 }

let hasExpandedNodeBudget (budget: RenderBudget) : bool =
    budget.ExpandedNodes < Fuaran.UI.WireLimits.MaxNodes

let tryEnterExpandedNode (budget: RenderBudget) : bool =
    if budget.ExpandedNodes >= Fuaran.UI.WireLimits.MaxNodes then
        false
    else
        budget.ExpandedNodes <- budget.ExpandedNodes + 1
        true

let consumeSkeletonRows (budget: RenderBudget) (requested: int) : int * bool =
    let req = max 0 requested
    let remaining = max 0 (Fuaran.UI.WireLimits.MaxSkeletonRows - budget.SkeletonRows)

    if req <= remaining then
        budget.SkeletonRows <- budget.SkeletonRows + req
        req, false
    else
        budget.SkeletonRows <- Fuaran.UI.WireLimits.MaxSkeletonRows
        remaining, true
