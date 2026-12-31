module Fuaran.UI.Ops.Streaming

// ============================================================================
//  Streaming / progressive partial-tree decode + apply (Phase 104).
//
//  LLMs stream tokens, but the established path decodes + renders only once a
//  complete wire-JSON tree has arrived. This module adds the substrate for
//  *progressive* emission — establish a skeleton (the root shell), then fill
//  subtrees as their wire JSON completes — while preserving the op-stream
//  replay invariant (FGP 5): a streamed emission must replay byte-identically
//  to the same emission applied as one batch.
//
//  The load-bearing design decision that makes FGP 5 hold *by construction*:
//
//    Streaming changes WHEN the UI repaints, not WHAT ops are emitted.
//
//  Both the batch path and the streaming path lower the decoded tree to the
//  SAME ordered `TreeOp.InsertChild` sequence via `lowerTree`. The streaming
//  consumer reveals those ops as each subtree's wire frame arrives (rendering
//  between them); the batch consumer reveals them all at once. Identical ops in
//  identical order ⇒ identical `OpRecord` hash chain (same sequence + timestamp
//  per record) ⇒ byte-identical op-stream + final tree. The
//  `Fuaran.UI.JsonDecode.Tests` `StreamingProperties` suite proves this over
//  the corpus + generated trees.
//
//  This module is PURELY ADDITIVE — it introduces new functions and touches no
//  existing decoder / apply code, so the established batch decode + apply path
//  is provably unchanged (Phase 104 Task 5 "no regression"). The streaming wire
//  frame (`StreamFrame`) is a transport envelope, NOT a wire-format addition:
//  its `NodeJson` payload is canonical `Node` wire, so no `WIRE_FORMAT.md` /
//  corpus / cross-host forward-coupling is incurred.
//
//  Lowering is Fuaran.Core's (`Ops.lower`) over the tier's structural witness
//  — the SAME shape every structural op traverses — so `lowerTree`'s
//  `InsertChild` ops are exactly what `Apply.apply` consumes, closing the loop
//  within one consistent introspection surface.
// ============================================================================

open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Ops.Types

// ─── Streaming capability flag (Task 5) ─────────────────────────────────────
//
// A host / provider selects the decode path. `Batch` is the default and leaves
// the established whole-tree decode path untouched; `Progressive` consumes the
// frame stream. Non-streaming providers + hosts stay on `Batch`, so there is no
// behaviour change for them — the flag IS the no-regression guarantee.
[<RequireQualifiedAccess>]
type StreamingMode =
    | Batch
    | Progressive

/// The batch decode path — identical to the established whole-tree decode.
/// Surfaced here so the streaming module is the single seam a host consults for
/// either mode; `decodeBatch` is literally `JsonDecode.decodeNode`, so a host
/// that picks `StreamingMode.Batch` gets the same wire-marked `WireTree` a
/// direct `decodeNode` yields.
let decodeBatch (wire: string) : Result<WireTree, JsonDecode.DecodeError> = JsonDecode.decodeNode wire

// ─── Shell of a node ────────────────────────────────────────────────────────
//
// A node is "decomposable" (streamable into) iff its kind accepts an
// empty-children shell — i.e. `Introspect.withChildren kind []` succeeds. That
// is exactly the layout kinds. Every other kind (Display / Input /
// Visualisation leaves, plus `Custom` / `ErrorBoundary` / `FragmentDecl`, whose
// interior subtrees are not structurally addressable as positional children) is
// a streaming leaf: inserted whole, never filled further. This rule keeps
// lowering and the apply engine in lock-step — `Apply.InsertChild` rejects a
// childless parent with `ChildlessKind`, and `lowerTree` never targets one.

/// True when `node`'s kind accepts an empty-children shell (the layout kinds).
let isDecomposable (node: Node<'Msg>) : bool =
    Introspect.withChildren node.Kind [] |> Option.isSome

/// The streaming lowering's witness: the tier's structural `NodeWitness`, with
/// a kept-whole node's children read as EMPTY. A `FragmentDecl` holds an ordered
/// list of exactly one body, so `getChildren` answers `Some [ body ]` while its
/// shell cannot be emptied; read through the structural witness, Core's
/// lowering would leave the decl whole AND stream its body into it (Phase 2064
/// checked this; the `StreamingProperties` suite pins it). Through this one a
/// node is filled exactly when it is decomposable.
let private keptWhole<'Msg> : Fuaran.Core.NodeWitness<Node<'Msg>, NodeId> =
    { Introspect.nodeWitness with
        Children =
            fun node ->
                if isDecomposable node then
                    Introspect.nodeWitness.Children node
                else
                    [] }

/// The shell of `node`: a decomposable node with its children emptied; any
/// other node unchanged (inserted whole as a streaming leaf). Core's
/// `Ops.shellOf` over `keptWhole` (Phase 2060).
let shellOf (node: Node<'Msg>) : Node<'Msg> = Fuaran.Core.Ops.shellOf keptWhole node

// ─── Canonical lowering (Task 1 contract + the shared batch/stream plan) ─────
//
// Fuaran.Core's lowering (`Ops.skeletonRoot` / `Ops.lower`, which the UI's
// own lowering became when it moved there), over `keptWhole`. What stays here
// is the witness and the frame protocol.

/// The skeleton root for a tree: the root with its children emptied (a
/// decomposable root), or the whole root unchanged (a leaf / kept-whole root).
/// This is the genesis tree both the batch and streaming op-streams build from.
let skeletonRoot (root: Node<'Msg>) : Node<'Msg> =
    Fuaran.Core.Ops.skeletonRoot keptWhole root

/// The canonical lowering as data: each `(parent, shell)` an `InsertChild`
/// carries, in pre-order. `lowerTree` states them as ops and `framesOf` as
/// frames — one plan, so neither has to recover the other's shape. Core's
/// `Ops.lower` emits only inserts.
let private lowerInserts (root: Node<'Msg>) : (NodeId * Node<'Msg>) list =
    Fuaran.Core.Ops.lower keptWhole root
    |> List.choose (fun op ->
        match op with
        | Fuaran.Core.SkeletonOp.InsertChild(parentId, shell) -> Some(parentId, shell)
        | _ -> None)

/// Lower a fully-decoded tree into the canonical, deterministic
/// `TreeOp.InsertChild` sequence that reconstructs it from its own
/// `skeletonRoot`. Pre-order: each child is inserted at its position as its OWN
/// shell, then recursively filled. Applying the result to `skeletonRoot root`
/// yields `root` exactly.
///
/// This single lowering is the shared plan: the batch path emits these ops at
/// once; the streaming path emits the same ops as each subtree frame arrives.
/// Their op-streams are therefore byte-identical (FGP 5).
let lowerTree (root: Node<'Msg>) : TreeOp<'Msg> list =
    lowerInserts root
    |> List.map (fun (parentId, shell) -> TreeOp.InsertChild(parentId, shell))

// ─── Wire frame protocol (Task 1) ───────────────────────────────────────────
//
// The streaming contract: a streamed emission is an ordered sequence of frames,
// each carrying the canonical wire of ONE shell node (whole-subtree boundaries,
// never arbitrary byte splits — every frame's payload is a valid `Node`). The
// first frame (ParentId = None) is the skeleton root; each subsequent frame
// (ParentId = Some pid) is an `InsertChild(pid, Position, decode NodeJson)` op,
// delivered in `lowerTree` pre-order.

/// One streaming frame — the canonical wire of a single shell node plus its
/// insertion target. `ParentId = None` marks the skeleton-root frame;
/// `ParentId = Some pid` is an `InsertChild` op.
type StreamFrame =
    {
        ParentId: NodeId option
        /// RESERVED — always 0, and read by nothing. The frame protocol kept an
        /// ordinal when `InsertChild` stopped carrying one; frames stream in
        /// document order and each op appends, so no position is needed. The
        /// field stays until the next frame-protocol version, which drops it:
        /// removing it now would change the frame shape under every consumer
        /// for no behaviour (Phase 2064).
        Position: int
        NodeJson: string
    }

/// Emitter side: lower `root` to the ordered frame sequence a streaming
/// transport ships. `encodeNode` is injected (the canonical encoder lives in
/// `Fuaran.UI.OpStream.Abstractions`, above this package, so it is passed in
/// rather than referenced — keeping this module dependency-clean and
/// Fable-portable). Frame 0 is the skeleton root; frames 1..n mirror
/// `lowerTree root` one-for-one.
let framesOf (encodeNode: Node<'Msg> -> string) (root: Node<'Msg>) : StreamFrame list =
    let skeletonFrame =
        { ParentId = None
          Position = 0
          NodeJson = encodeNode (skeletonRoot root) }

    let childFrames =
        lowerInserts root
        |> List.map (fun (parentId, shell) ->
            { ParentId = Some parentId
              // Reserved: every frame carries 0 (see `StreamFrame.Position`).
              // Reconstruction ignores it, because the op appends and the
              // frames are already in document order.
              Position = 0
              NodeJson = encodeNode shell })

    skeletonFrame :: childFrames

// ─── Incremental decode (Task 2): frames → (skeleton, ops) ───────────────────

/// The result of decoding a streamed frame sequence: the genesis skeleton tree
/// plus the ordered `InsertChild` ops that fill it.
/// `applyFold Ops (WireTree.reify Skeleton)` rebuilds the full tree; the ops
/// feed the op-stream byte-identically to the batch path. The skeleton is a
/// `WireTree` — the SAME wire-origin marker `decodeBatch` returns — because the
/// incremental path is the one a progressive-render consumer is most likely to
/// hand straight to a renderer, exactly the "decode then render live" mistake
/// the marker exists to make un-writable (its closures are inert placeholders).
type StreamDecode =
    { Skeleton: WireTree
      Ops: TreeOp<obj> list }

/// A frame-protocol refusal. Its code is one of `DecodeErrorCode`'s `STREAM_*`
/// cases (Phase 2065), so a stream refusal speaks the decoder's vocabulary.
let private streamError (code: JsonDecode.DecodeErrorCode) (message: string) : JsonDecode.DecodeError =
    JsonDecode.DecodeError.create code "$" message None

/// Consumer side: decode an ordered frame sequence into the genesis skeleton +
/// the fill ops. Each frame's `NodeJson` is decoded with the established
/// `JsonDecode.decodeNode` (whole-subtree boundaries guarantee each is a valid
/// `Node`). The first frame must be the skeleton root (`ParentId = None`); every
/// later frame must carry a parent. Returns the structured `DecodeError` on a
/// malformed frame or a protocol violation.
let decodeStream (frames: StreamFrame list) : Result<StreamDecode, JsonDecode.DecodeError> =
    match frames with
    | [] ->
        Error(
            streamError
                JsonDecode.DecodeErrorCode.STREAM_EMPTY
                "A streamed emission must carry at least the skeleton-root frame."
        )
    | skeletonFrame :: childFrames ->
        match skeletonFrame.ParentId with
        | Some _ ->
            Error(
                streamError
                    JsonDecode.DecodeErrorCode.STREAM_NO_SKELETON
                    "The first streamed frame must be the skeleton root (ParentId = None)."
            )
        | None ->
            match JsonDecode.decodeNodeObj skeletonFrame.NodeJson with
            | Error e -> Error e
            | Ok skeleton ->
                let rec loop acc remaining =
                    match remaining with
                    | [] -> Ok(List.rev acc)
                    | (frame: StreamFrame) :: rest ->
                        match frame.ParentId with
                        | None ->
                            Error(
                                streamError
                                    JsonDecode.DecodeErrorCode.STREAM_ORPHAN_SKELETON
                                    "Only the first streamed frame may omit a ParentId; a later frame did."
                            )
                        | Some parentId ->
                            match JsonDecode.decodeNodeObj frame.NodeJson with
                            | Error e -> Error e
                            | Ok child -> loop (TreeOp.InsertChild(parentId, child) :: acc) rest

                match loop [] childFrames with
                | Error e -> Error e
                | Ok ops ->
                    Ok
                        { Skeleton = WireTree.ofDecoded skeleton
                          Ops = ops }

/// Fold an ordered op list against an initial tree, stopping at the first
/// apply failure. The streaming + batch replay paths both fold their ops this
/// way; a `lowerTree`-derived sequence never fails (pre-order guarantees each
/// parent exists before its child is inserted), so the `Error` arm is the
/// honest surface for a corrupted stream.
///
/// Threads Core's `IndexedTree` across the fold (`Apply.applyFold`, Phase
/// 2621) so a progressive build of N nodes costs O(N log N) instead of O(N²).
let applyFold (ops: TreeOp<'Msg> list) (initial: Node<'Msg>) : Result<Node<'Msg>, ApplyError> =
    Apply.applyFold ops initial

// ─── Skeleton placeholders for pending subtrees (Task 4) ─────────────────────
//
// While a subtree is in flight, the renderer shows a skeleton placeholder in
// its slot. The placeholder reuses the canonical `NodeKind.Skeleton` loading
// primitive under a render-time `ErrorBoundary` (Phase 60 graceful
// degradation), with the `Motion.PulseDuringLoad` hook (Phase 12.F) signalling
// "filling". Placeholders are a PURE RENDER concern: they never enter the op
// stream (which builds the real tree), so they cannot perturb the FGP 5 replay
// invariant.

/// A render-time skeleton placeholder for a not-yet-arrived subtree, carrying
/// the pending node's id so a `withSkeletons` pass can substitute it in/out.
let pendingPlaceholder<'Msg> (nodeId: NodeId) : Node<'Msg> =
    let (NodeId raw) = nodeId

    let pulsing =
        { Fuaran.skeleton (raw + "::loading") 2 with
            Motion = Some Motion.PulseDuringLoad }

    let fallback = Fuaran.skeleton (raw + "::loading-fallback") 1
    Fuaran.errorBoundary raw { Child = pulsing; Fallback = fallback }

/// Render-prep: substitute every node whose id is in `pending` with a
/// `pendingPlaceholder`, recursing through the structural children of the
/// rest. Hosts maintain the `pending` set as frames arrive and re-render the
/// substituted tree; once a subtree's frame lands, its id leaves the set and
/// the real node renders. This never touches the op stream.
///
/// Core's `Tree.map` over the structural witness (Phase 2060): a pending node is
/// replaced whole, so what its subtree held never reaches the render.
let withSkeletons (pending: Set<NodeId>) (node: Node<'Msg>) : Node<'Msg> =
    node
    |> Fuaran.Core.Tree.map Introspect.nodeWitness (fun n ->
        if Set.contains (NodeId n.Id) pending then
            pendingPlaceholder (NodeId n.Id)
        else
            n)
