module Fuaran.UI.Renderer.SelectionStore

// ============================================================================
//  Reactive backing for Fuaran's app-level Selection channel (Phase 427).
//
//  The third instantiation of the `StateStore` machinery (Phase 106; the
//  Filter twin is Phase 423), kept in a DISTINCT `$selection` namespace keyed
//  by the selection-producing node's `NodeId` (unwrapped to its raw string —
//  the `BindingSources.Selections` map re-wraps at the merge seam).
//
//    - WRITE: a data-bearing grid whose `OnRowClick` is `None` (the
//      declarative / AI-authored shape) writes the clicked row here under its
//      own `NodeId` — zero host code. A `Some` closure dispatches exactly as
//      before and never touches this store.
//    - READ:  `Binding.Selection (nodeId, accessor)` reads
//      `BindingSources.Selections`; the renderer merges
//      `SelectionStore.snapshot ()` over that map per render (store wins).
//    - REACT: `useSelectionKeys` subscribes a rendered surface so every
//      `Binding.Selection` reader re-paints when a row is clicked — mirroring
//      `StateStore.useStateKeys` / `FilterStore.useFilterKeys`.
//
//  Selections are session-local UI state, so the persist prefix exists only to
//  keep the namespace disjoint — rows are non-string values and the shared
//  machinery persists strings only (a selection never survives a reload).
//  Same single-process / single-threaded assumption as `StateStore` (see its
//  header); .NET tests use distinct node ids + `reset ()` between cases.
// ============================================================================

open Fuaran.UI.Renderer.StateStore

[<Literal>]
let private SelectionPersistPrefix = "fuaran.selection."

let private defaultInstance = StateStoreInstance(SelectionPersistPrefix)

/// Current selection for the node id, if any.
let get (nodeId: string) : obj option = defaultInstance.Get nodeId

/// Write the selected row for `nodeId` and notify subscribers unless `nodeId`
/// already holds an equal scalar value (Phase 3041).
let set (nodeId: string) (row: obj) : unit = defaultInstance.Set(nodeId, row)

/// Explicitly notify subscribers of `nodeId` and advance the write generation
/// without changing the stored value (Phase 3041).
let notify (nodeId: string) : unit = defaultInstance.Notify nodeId

/// Remove a node's selection, then notify its watchers so `Binding.Selection`
/// readers fall back to `BindingSources.Selections` (or the not-resolved state).
let clear (nodeId: string) : unit = defaultInstance.Remove nodeId

/// Subscribe to any selection change; returns an unsubscribe thunk.
let subscribe (callback: unit -> unit) : unit -> unit = defaultInstance.Subscribe callback

/// Subscribe to changes of a specific set of node ids only; the callback fires
/// when `set` writes a node id in the set and stays silent otherwise. The
/// selection twin of `StateStore.subscribeKeys`.
let subscribeKeys (nodeIds: Set<string>) (callback: unit -> unit) : unit -> unit =
    defaultInstance.SubscribeKeys(nodeIds, callback)

/// O(1) selector subscription for `(nodeId, rowKey)` (Phase 3041, clause F9).
let subscribeSelector (nodeId: string) (rowKey: string) (callback: unit -> unit) : unit -> unit =
    defaultInstance.SubscribeSelector(nodeId, rowKey, callback)

/// Snapshot the live selection store, keyed by raw node-id string (the caller
/// re-wraps `NodeId` when merging into `BindingSources.Selections`).
let snapshot () : Map<string, obj> = defaultInstance.Snapshot()

/// `true` when the default selection store holds no selections.
let isEmpty () : bool = defaultInstance.IsEmpty

/// Overlay the default selection store's live values onto `target` (store wins),
/// re-keying each raw node-id string through `keyOf` — the per-render read view
/// `withLiveState` uses, with the intermediate snapshot `Map` removed. Takes the
/// key mapper because `BindingSources.Selections` is keyed by the wrapped
/// `NodeId`, not the raw string this store holds. See
/// `StateStoreInstance.OverlayOnto`.
let overlayOntoBy (keyOf: string -> 'K) (target: Map<'K, obj>) : Map<'K, obj> =
    defaultInstance.OverlayOnto(target, keyOf)

/// Clear the process-global default selection store and subscriber list.
/// Test-isolation seam mirroring `StateStore.reset` / `FilterStore.reset`.
let reset () : unit = defaultInstance.Reset()

#if FABLE_COMPILER
/// React hook: `StateStore.useKeys` over this channel, so a write re-paints every
/// reader in the rendered surface.
let useSelectionKeys (nodeIds: Set<string>) : int = useKeys subscribeKeys nodeIds
#endif
