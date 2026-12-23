module Fuaran.UI.OpStream.Dag.Tests.CoreDagLawTests

// ============================================================================
//  Phase 1476 — the Core conformance kit's MULTI-WRITER families, instantiated
//  over this tier's own op algebra, tree witness and footprint projection.
//
//  The tier's branching op-stream ships two ports and a real three-way merge,
//  and its confluence claims were demonstrated by example rather than
//  certified: `Conformance.dagLaws`, `FoldConfluence.laneFoldLawsAt`,
//  `Conformance.mergeConflictLaws`, `reconcileLaws`, `concurrencyLaws`,
//  `arbitrationLaws` and `footprintLaws` all ran only in Core's own suite, over
//  Core's own fixtures. Here they run over `Fuaran.UI`'s `Node` / `NodeId` /
//  `TreeOp` / canonical codec, so a defect in THIS tier — a reducer that is not
//  total, an encoder that is not injective, a footprint that understates what an
//  op touches — refutes a law rather than surfacing later as a divergence
//  between two replicas that both believe they agreed.
//
//  ---- what each family can and cannot see ---------------------------------
//
//  Two shapes, and the difference decides what a green verdict means.
//
//  `dagLaws` and `laneFoldLawsAt` are parameterised by a `StreamWitness` — this
//  tier's `Ops.Apply.apply` reducer and its canonical op codec — and run that
//  witness through CORE's `Dag` (`Dag.append` / `merge` / `verifyDag` /
//  `reconcileMany`). No `IDagOpStreamSink` enters their construction, and
//  neither does `Fuaran.UI.OpStream.Dag.Merge`. So they certify the tier's
//  reducer, codec and footprint under multi-writer folding; they say nothing
//  about the tier's own merge policy, which `DagMergeTests` / `FoldReconcileTests`
//  cover directly. The two-port question they CAN answer is the codec seam —
//  the Sqlite sink round-trips every op through a host `IOpJsonCodec` and the
//  in-memory sink's export path calls the same canonical pair — and the port
//  leg at the bottom of this file answers it against the real sinks.
//
//  The five skeleton-op families (`footprintLaws`, `mergeConflictLaws`,
//  `reconcileLaws`, `concurrencyLaws*`, `arbitrationLaws`) are parameterised by
//  a `NodeWitness` / `IdWitness` / `OpGen` and run over Core's skeleton-op
//  algebra against this tier's trees. They are port-independent by construction
//  — no persistence appears anywhere in them — so each is run ONCE. The one
//  place the tier's own code is genuinely the subject is
//  `concurrencyLawsWith`, which takes the footprint projection as a parameter:
//  it is instantiated with `CoreLawSupport.uiFootprintOfSkeleton`, the tier's
//  own `TreeOp` address-set function, so the confluence claim is made about the
//  function the lane fold actually relies on.
// ============================================================================

open System
open System.IO
open Expecto
open Fuaran.UI.Types
open Fuaran.UI.Ops.Types
open Fuaran.UI.OpStream.Abstractions
open Fuaran.UI.OpStream.Dag.Abstractions
open Fuaran.UI.OpStream.Dag.Tests.CoreLawSupport
open Fuaran.UI.Testing

module CoreConf = Fuaran.Core.Conformance
module FoldConfluence = Fuaran.Core.FoldConfluence
module UiApply = Fuaran.UI.Ops.Apply
module JsonDecode = Fuaran.UI.Ops.JsonDecode

/// One seed for the whole phase, so a refutation names a run anyone can reproduce.
let private seed = 20260904

// ---------------------------------------------------------------------------
//  the port leg — the codec seam both DAG sinks persist ops through
// ---------------------------------------------------------------------------

/// The canonical op codec a host supplies to the DAG sinks. `dagLaws`' JSONL round-trip law
/// runs over exactly this pair (as `StreamWitness.Encode` / `Decode`); here it is handed to a
/// real `SqliteDagSink`, so the same ops make the same trip through a database file.
/// Phase 1587 — this pair was written by hand here and again in the linear
/// persistence suite before it existed anywhere a CONSUMER could reach it. It
/// is `OpJsonCodec.canonicalObj` now: the shipped reference codec at the erased
/// `'Msg`, so this leg exercises what a host actually gets rather than a
/// test-local reconstruction of it.
let private canonicalCodec: IOpJsonCodec<obj> = OpJsonCodec.canonicalObj ()

/// A deterministic script of law-generated ops that all APPLY against the base tree — the
/// rejection cases `genStreamOp` mixes in are dropped here, because this leg is about
/// persistence, not reducer totality.
let private applyableScript (n: int) =
    let mutable rng = Fuaran.Core.ConfRng.ofSeed seed
    let mutable state = baseTree
    let mutable ops = []

    while List.length ops < n do
        let op, r = genStreamOp rng
        rng <- r

        match UiApply.apply op.Op state.Node with
        | Ok t ->
            state <- wrap t
            ops <- ops @ [ op.Op ]
        | Error _ -> ()

    ops, state

/// Replay a sink head through the production fold — Core's closure fold over the sink's
/// live records (`DagFold.replayRecords`) — with the error rendered for the law's message.
let private replayFromSink (sink: IDagOpStreamSink<obj>) (streamId: string) (head: string) =
    Fuaran.UI.OpStream.Dag.Merge.DagFold.replayRecords
        baseTree.Node
        (sink.Records streamId |> Async.RunSynchronously)
        head
    |> Result.mapError (sprintf "%A")

/// `ops` as a fork+merge DAG — genesis, two branches off it, and a two-parent node over the
/// branch heads — with the head that closes it.
let private forkMergeOf (ops: TreeOp<obj> list) : DagOpRecord<obj> list * string =
    let ts (i: int) =
        DateTimeOffset.FromUnixTimeSeconds(1_700_000_000L + int64 i)

    let step (parents: string list) (i: int) (op: TreeOp<obj>) =
        DagOpRecord.create "laws" parents op None (Actor.Human "law") (ts i) OpResultEnvelope.Success

    match ops with
    | genesis :: rest when List.length rest >= 3 ->
        let g = step [] 0 genesis
        let a = step [ g.Hash ] 1 rest[0]
        let b = step [ g.Hash ] 2 rest[1]
        let m = step [ a.Hash; b.Hash ] 3 rest[2]
        [ g; a; b; m ], m.Hash
    | _ -> failtest "forkMergeOf needs at least four applyable ops"

/// Write the fork+merge DAG into `sink`, then replay its head back out of the sink.
let private roundTripThroughPort (sink: IDagOpStreamSink<obj>) (ops: TreeOp<obj> list) =
    let records, head = forkMergeOf ops

    for r in records do
        sink.Add r |> Async.RunSynchronously
    // Every read path re-verifies (LoadVerification.Full is the default), so a record that
    // no longer hashes to its address is refused here rather than replayed.
    replayFromSink sink "laws" head

// ---------------------------------------------------------------------------
//  Phase 2004 — a vertical edit beside a concurrent removal of its ancestor
// ---------------------------------------------------------------------------

/// `root → g → p → [n; m]`, with `s` beside `g`: the edited node `n` has a parent and a
/// grandparent, and both can be removed.
let private ancestryTree =
    mkBox "root" [ mkBox "g" [ mkBox "p" [ mkMetric "n"; mkMetric "m" ] ]; mkMetric "s" ]

/// Every pair the phase names: each of the vertical ops on `n`, beside a `RemoveNode` of
/// `n`'s parent and of its grandparent.
let private ancestorPairs =
    [ for name, edit in verticalOps (NodeId "n") do
          for ancestor in [ "p"; "g" ] do
              sprintf "%s(n) || RemoveNode(%s)" name ancestor, edit, TreeOp.RemoveNode(NodeId ancestor) ]

/// `first` then `second` from the ancestry tree, through the tier's own reducer.
let private applyInOrder (first: TreeOp<obj>) (second: TreeOp<obj>) =
    UiApply.apply first ancestryTree.Node
    |> Result.bind (UiApply.apply second)
    |> Result.map CanonicalJson.encodeNode

/// Both orders apply, and reach one state.
let private commutes (a: TreeOp<obj>) (b: TreeOp<obj>) =
    match applyInOrder a b, applyInOrder b a with
    | Ok x, Ok y -> x = y
    | _ -> false

/// The pairs `fp` declares INDEPENDENT although their two orders do not reach one state — exactly
/// what an understated footprint lets a reconciler compose.
let private unsoundUnder (fp: TreeOp<obj> -> Fuaran.Core.Footprint) =
    ancestorPairs
    |> List.filter (fun (_, edit, removal) ->
        Fuaran.Core.Ops.independent (fp edit) (fp removal)
        && not (commutes edit removal))
    |> List.map (fun (name, _, _) -> name)

/// The two arrival orders of a two-lane fold, one lane per op, through Core's reconciler and the
/// tier's footprint projection.
let private foldBothOrders (a: TreeOp<obj>) (b: TreeOp<obj>) =
    let fold lanes =
        FoldConfluence.foldOnce
            coreSw
            footprintOfEqOp
            uiHashFn
            hashState
            ancestryTree
            (wrapOp (TreeOp.Batch []))
            (lanes |> List.map (List.map wrapOp))

    fold [ [ a ]; [ b ] ], fold [ [ b ]; [ a ] ]

// ---------------------------------------------------------------------------
//  the law lists
// ---------------------------------------------------------------------------

[<Tests>]
let tests =
    testList
        "Core multi-writer laws (Fuaran.UI DAG)"
        [

          // ---- the op-DAG family ------------------------------------------
          testCase "the UI op-stream witness certifies under Core's dagLaws"
          <| fun _ ->
              // verifyDag accepts an intact DAG; replayTo is deterministic under a permuted
              // construction order; a tampered node is detected; the JSONL round-trip preserves
              // the DAG. Run over the tier's SHIPPED SHA-256 rather than the kit's FNV-1a
              // default — that is the hash the op-stream's chain actually uses.
              CoreConf.dagLaws coreSw streamGen uiHashFn seed 100
              |> assertAllPassed "dagLaws over the Fuaran.UI op-stream witness"

          // ---- the DAG checkpoint, reach index and stored-identity families (Phase 2645) ----
          // The cut made the UI DAG Core's: its checkpoints are Core's `Dag.Checkpoint`
          // (`DagFold.checkpointAt` / `replayFrom`), its retention reads Core's reach index
          // (`Dag.prunable` over `Dag.Reach.ofDag`), and its sinks persist Core node ids.
          testCase "the UI DAG checkpoints certify under Core's checkpointLaws"
          <| fun _ ->
              CoreConf.checkpointLaws coreSw streamGen encodeNode uiHashFn seed 100
              |> assertAllPassed "checkpointLaws over the Fuaran.UI op-stream witness"

          testCase "the UI DAG reach index certifies under Core's reachLaws"
          <| fun _ ->
              CoreConf.reachLaws coreSw streamGen uiHashFn seed 100
              |> assertAllPassed "reachLaws over the Fuaran.UI op-stream witness"

          testCase "the stored DAG corpus's node ids recompute under StoredIdentity.dagLaws"
          <| fun _ ->
              // The committed `dag/` records are the tier's stored corpus: every id recomputes
              // under the profile the tier declares, and survives the two-witness rehash.
              let records = DagCorpus.fixtures |> List.map (fun (_, _, r) -> r)
              let w = Fuaran.UI.OpStream.Dag.Merge.DagFold.witness<obj> ()

              Fuaran.Core.StoredIdentity.dagLaws
                  (Fuaran.Core.EncodingProfile.name Fuaran.Core.EncodingProfile.current)
                  Fuaran.UI.OpStream.Abstractions.StreamEntry.hashFn
                  w
                  w
                  (DagOpRecord.toDag records)
              |> assertAllPassed "StoredIdentity.dagLaws over the committed DAG corpus"

          // ---- the fold-confluence family ---------------------------------
          testCase "N-lane folding is arrival-order-invariant under Core's laneFoldLawsAt"
          <| fun _ ->
              // Three lanes off one base (`laneBase`, deep enough that a lane can remove an ancestor
              // of a node another lane edits — Phase 2004), folded under all 3! = 6 arrival orders
              // per trial.
              // The lane generator reaches both adequacy classes the pack demands (a lane set
              // that folds AND one that halts); a run that reached only one fails its coverage
              // guard rather than reporting a hollow green.
              FoldConfluence.laneFoldLawsAt coreSw footprintOfEqOp hashState laneGen 3 seed 100
              |> assertAllPassed "laneFoldLawsAt over the Fuaran.UI lane generator"

          testCase "lane folding survives the host hash swap under laneFoldLawsWith"
          <| fun _ ->
              // The `With` form's parameter is the `HashFn`: the defaulted family above pins
              // the kit's FNV-1a, this one supplies the tier's shipped SHA-256. Node ids are
              // content hashes of (parents, actor, op), so the hash is what decides whether two
              // lanes carrying the same ops stay distinct chains — not a formality.
              FoldConfluence.laneFoldLawsWith coreSw footprintOfEqOp hashState laneGen 3 uiHashFn seed 60
              |> assertAllPassed "laneFoldLawsWith over the tier's SHA-256"

          testCase
              "the lane generator sees an ancestor removal beside a vertical edit (an understated footprint is red)"
          <| fun _ ->
              // Phase 2004's teeth for the family above. `laneBase` gives every edited leaf a
              // removable ancestor, so a lane removing it lands beside a lane editing the leaf.
              // Over the projection with the vertical arm's unknown-parent write erased, the fold
              // composes that pair, the composed script applies in one arrival order and is refused
              // in the other, and the family must say so. Before the generator was widened its base
              // was a root over three leaves, and this same erased projection passed.
              let failures =
                  FoldConfluence.laneFoldLawsAt
                      coreSw
                      (fun e -> footprintErasingVerticalTerm e.Op)
                      hashState
                      laneGen
                      3
                      seed
                      100
                  |> List.filter (fun r -> not r.Passed)

              Expect.isNonEmpty failures "an understated vertical footprint refutes the lane-fold family"

              Expect.isTrue
                  (failures
                   |> List.exists (fun r -> (sprintf "%A" r.Counterexample).Contains "RemoveNode"))
                  "the refutation's shrunk lanes name the ancestor removal"

          // ---- Phase 2004: vertical edits beside ancestor removals ---------
          testCase "a vertical edit and a concurrent removal of its ancestor are ordered, never composed"
          <| fun _ ->
              // Core's Phase 250 found this pair unsound for its own `UpdateNode`: removing an
              // ancestor takes the edited node with it, so the edit lands in one order and is
              // refused in the other, while the two footprints share no address. Probed in BOTH
              // directions first, so the pin is about a real non-commuting pair.
              for name, edit, removal in ancestorPairs do
                  Expect.isOk (applyInOrder edit removal) (sprintf "%s: the edit then the removal applies" name)

                  Expect.isError
                      (applyInOrder removal edit)
                      (sprintf "%s: the removal then the edit is refused — the edited node is gone" name)

              // The footprints must therefore call every pair dependent.
              Expect.isEmpty
                  (unsoundUnder footprintOfTreeOp)
                  "the tier's projection declares no non-commuting ancestor pair independent"

              // And dependence is what the reconciler acts on: the lane fold HALTS on each pair,
              // with one canonical report under both arrival orders, instead of composing a script
              // that applies in one order only.
              for name, edit, removal in ancestorPairs do
                  match foldBothOrders edit removal with
                  | (Fuaran.Core.LaneHalted r1), (Fuaran.Core.LaneHalted r2) ->
                      Expect.equal r1 r2 (sprintf "%s: one report under both arrival orders" name)
                  | o1, o2 -> failtestf "%s: expected the fold to halt under both orders, got %A / %A" name o1 o2

              // The erased-term falsifier: without the vertical arm's unknown-parent write every
              // one of the pairs reads as independent, which is the defect the term closes.
              Expect.equal
                  (unsoundUnder footprintErasingVerticalTerm)
                  (ancestorPairs |> List.map (fun (name, _, _) -> name))
                  "erasing the unknown-parent term frees every ancestor pair"

          testCase "the merge policy refuses a vertical edit beside its ancestor's removal, even under precedence"
          <| fun _ ->
              // The same pair through the tier's merge policy (`DagReconcile`). Branch A restyles
              // `n`, then restyles `s`; branch B removes `n`'s parent `p`. The merge must refuse:
              // a precedence side cannot settle it either, because the edit cannot apply after the
              // removal, so one fold order faults.
              let styled (id: string) (tone: ToneVariant) =
                  TreeOp.UpdateStyle(
                      NodeId id,
                      { Fuaran.UI.Defaults.style with
                          Tone = tone }
                  )

              let deltaA = [ styled "n" ToneVariant.Success; styled "s" ToneVariant.Critical ]
              let deltaB = [ TreeOp.RemoveNode(NodeId "p") ]
              let reconcile = Fuaran.UI.OpStream.Dag.Merge.DagReconcile.reconcile

              match reconcile ancestryTree.Node deltaA deltaB with
              | Error(Fuaran.UI.OpStream.Dag.Merge.ReconcileFault.Refused refusals) ->
                  Expect.isTrue
                      (refusals
                       |> List.exists (fun r -> r.Class = Fuaran.UI.OpStream.Dag.Merge.RefusalClass.DeleteModify))
                      "the pair is refused as a delete/modify"
              | other -> failtestf "expected a refusal, got %A" other

              for side in
                  [ Fuaran.UI.OpStream.Dag.Merge.ReconcileSide.A
                    Fuaran.UI.OpStream.Dag.Merge.ReconcileSide.B ] do
                  match
                      Fuaran.UI.OpStream.Dag.Merge.DagReconcile.reconcileWith
                          (Some side)
                          ancestryTree.Node
                          deltaA
                          deltaB
                  with
                  | Ok merged ->
                      failtestf "precedence %A composed the pair: %s" side (CanonicalJson.encodeNode merged.Tree)
                  | Error _ -> ()

          // ---- the skeleton-op families -----------------------------------
          testCase "the tier's tree footprints are sound, monotone and deterministic (footprintLaws)"
          <| fun _ ->
              // Reassigned here from Phase 1479 by driver direction: this is a TREE-op law over
              // exactly the NodeWitness / IdWitness / OpGen built above, where 1479's subject is
              // the incremental (DataFrame) footprint. Soundness only fires on an INDEPENDENT
              // pair, so the adequacy guard is what keeps a green verdict from meaning "the
              // generator never produced one".
              CoreConf.footprintLaws nodew idw opGen encodeNode seed 100
              |> assertAllPassed "footprintLaws over the Fuaran.UI tree witness"

          testCase "the SHIPPED footprint projection is sound at the tier's own ops (footprintLawsAt)"
          <| fun _ ->
              // Phase 2292. `footprintLaws` above is Core's skeleton family and takes no projection;
              // this is its domain-witness form, run over `TreeOpFootprint.ofOp` (through
              // `footprintOfEqOp`), the tier's reducer and a generator that draws every op kind the
              // projection has an arm for. An independent pair must commute under `Apply.apply`,
              // and the adequacy guard demands both an independent and an interfering pair. The
              // projection declares no slot access, so the kit's slot arms are vacuous by
              // declaration, and say so.
              CoreConf.footprintLawsAt coreSw footprintOfEqOp hashState footprintGen seed 300
              |> assertAllPassed "footprintLawsAt over the shipped TreeOp footprint"

          testCase "the BASE-AWARE footprint is sound and refines the pure one (footprintInLawsAt)"
          <| fun _ ->
              // Phase 2327, over fuaran-core Phase 500's family. A pair `Dag.conflictsIn` reports
              // clean at the state both scripts were drawn from must commute under `Apply.apply`;
              // every pair the pure projection frees, the base-aware one frees; and the guard
              // demands a FREED pair — refused by the pure footprint, admitted by the base-aware —
              // so a green run has certified the precision the form exists for.
              CoreConf.footprintInLawsAt coreSw footprintOfEqOp footprintInOfEqOp hashState footprintGen seed 300
              |> assertAllPassed "footprintInLawsAt over the shipped base-aware TreeOp footprint"

          testCase "the base-aware family sees an understated removal (its falsifier is red)"
          <| fun _ ->
              // The removal arm's destroyed set taken out and nothing else changed: the in-place
              // edit of a removed node then reads as independent of the removal. A family that
              // stayed green over this would not be measuring the pair the form must still halt.
              let erased (st: EqNode) (e: EqOp) =
                  match e.Op with
                  | TreeOp.RemoveNode _ ->
                      { footprintInOfEqOp st e with
                          ContentWrites = Set.empty }
                  | _ -> footprintInOfEqOp st e

              let failures =
                  CoreConf.footprintInLawsAt coreSw footprintOfEqOp erased hashState footprintGen seed 300
                  |> List.filter (fun r -> not r.Passed)

              Expect.isNonEmpty failures "an understated removal refutes the base-aware family"

          testCase "the base-aware fold frees the vertical pairs and still halts an ancestor removal"
          <| fun _ ->
              // The acceptance of Phase 2327, at `laneBase`: each pair through `Dag.conflictsIn`, the
              // entry `reconcileIn` reads, and each freed pair confirmed to commute both ways.
              let ops name =
                  verticalOps (NodeId name)
                  |> List.map (fun (k, op) -> k, wrapOp op)
                  |> Map.ofList

              let a0 = ops "a0"
              let b0 = ops "b0"
              let ab0 = ops "ab0"

              let clean (x: EqOp) (y: EqOp) =
                  List.isEmpty (Fuaran.Core.Dag.conflictsIn footprintInOfEqOp coreSw.Apply laneBase [ x ] [ y ])

              let commutesAt (x: EqOp) (y: EqOp) =
                  let run p q =
                      coreSw.Apply p laneBase |> Result.bind (coreSw.Apply q) |> Result.map hashState

                  match run x y, run y x with
                  | Ok l, Ok r -> l = r
                  | _ -> false

              for name, x, y in
                  [ "a kind edit beside a restyle of one node", a0["EditNode"], a0["UpdateStyle"]
                    "a state edit beside a prop edit of one node", a0["UpdateState"], a0["UpdateProp"]
                    "a binding beside a restyle of one node", a0["ReplaceBinding"], a0["UpdateStyle"]
                    "two edits under different parents", a0["UpdateProp"], b0["EditNode"]
                    "a node's and its cousin's edits", a0["UpdateStyle"], ab0["UpdateState"] ] do
                  Expect.isTrue (clean x y) (name + ": the base-aware fold composes it")
                  Expect.isTrue (commutesAt x y) (name + ": and both orders reach one tree")

                  Expect.isNonEmpty
                      (Fuaran.Core.Dag.conflicts footprintOfEqOp [ x ] [ y ])
                      (name + ": which the pure form refuses")

              let removeA = wrapOp (TreeOp.RemoveNode(NodeId "a"))

              for edit in [ a0["EditNode"]; ab0["UpdateProp"]; a0["UpdateStyle"] ] do
                  Expect.isFalse (clean removeA edit) "an in-place edit beside the removal of its ancestor halts"

              Expect.isFalse (clean a0["UpdateProp"] a0["ReplaceBinding"]) "two kind-slot edits of one node halt"

          testCase "a base-aware partial accept keeps only what the selection depends on, and applies"
          <| fun _ ->
              // Phase 2327 — `BatchAccept.partialAcceptIn`. Under the pure form a selected restyle
              // keeps every earlier non-empty op (Phase 2292's recorded behaviour change); at the
              // base it keeps only the ops it interferes with, and the kept batch applies.
              let ops: TreeOp<obj> list =
                  [ TreeOp.InsertChild(NodeId "b", unwrap (mkLeaf "fresh"))
                    snd (verticalOps (NodeId "b0") |> List.head)
                    TreeOp.RemoveNode(NodeId "ab")
                    styleOp (NodeId "a0") ToneVariant.Success ]

              let selected = Set.singleton 3

              Expect.equal
                  (Fuaran.UI.OpStream.Dag.Merge.BatchAccept.dependencyClosure ops selected)
                  (Set.ofList [ 0; 1; 2; 3 ])
                  "the pure form keeps every earlier op"

              let kept, evt =
                  Fuaran.UI.OpStream.Dag.Merge.BatchAccept.partialAcceptIn (unwrap laneBase) ops selected false

              Expect.equal evt.Kept [ 3 ] "the base-aware form keeps the restyle alone"
              Expect.isOk (UiApply.apply (TreeOp.Batch kept) (unwrap laneBase)) "and the kept batch applies"

              // a selection that needs an earlier op still pulls it in
              let insertThenStyle =
                  [ TreeOp.InsertChild(NodeId "b", unwrap (mkLeaf "n"))
                    styleOp (NodeId "n") ToneVariant.Brand ]

              Expect.equal
                  (Fuaran.UI.OpStream.Dag.Merge.BatchAccept.dependencyClosureIn
                      (unwrap laneBase)
                      insertThenStyle
                      (Set.singleton 1))
                  (Set.ofList [ 0; 1 ])
                  "a restyle of an inserted node keeps the insert"

          testCase "merge-conflict reporting is symmetric, deterministic and complete (mergeConflictLaws)"
          <| fun _ ->
              CoreConf.mergeConflictLaws nodew idw opGen seed 100
              |> assertAllPassed "mergeConflictLaws over the Fuaran.UI tree witness"

          testCase "two-branch reconciliation is order-pinned and conflict-honest (reconcileLaws)"
          <| fun _ ->
              CoreConf.reconcileLaws nodew idw opGen encodeNode seed 100
              |> assertAllPassed "reconcileLaws over the Fuaran.UI tree witness"

          testCase "independent op pairs interleave confluently (concurrencyLaws)"
          <| fun _ ->
              // The defaulted form, pinned to Core's own `Ops.footprint`. 300 iterations, Core's own
              // suite's figure for this family: from Core 0.33.0 the kit refuses a run that reached no
              // independent pair (sample adequacy), and under `Ops.footprint` — where a remove, a move
              // and an in-place update each write an unknown parent — a pair of four-op scripts is
              // independent only rarely, so the run is sized to reach enough of them.
              CoreConf.concurrencyLaws nodew idw opGen encodeNode seed 300
              |> assertAllPassed "concurrencyLaws over the Fuaran.UI tree witness"

          testCase "the TIER's own footprint projection is confluent (concurrencyLawsWith)"
          <| fun _ ->
              // The `With` form's parameter is the footprint projection, so this run routes the
              // law through `uiFootprintOfSkeleton` — the tier's own `TreeOp` address-set
              // function, the same one `laneFoldLawsAt` folds through — rather than Core's.
              //
              // Stated precisely, because the difference matters: the law's generator emits
              // SKELETON ops, so what this certifies is the STRUCTURAL half of the tier's
              // projection (the five ops the runtime apply already delegates to Core), and a
              // change to that half's mapping would refute here. The VERTICAL half
              // (`UpdateStyle` / `UpdateProp` / `EditNode` / `UpdateState` / `ReplaceBinding`,
              // which Core's algebra has no case for) is unreachable from this generator and is
              // certified by `laneFoldLawsAt` above, which folds real `TreeOp` lanes — understating
              // a vertical op's footprint turns that family red, and only that family.
              CoreConf.concurrencyLawsWith nodew idw opGen encodeNode uiFootprintOfSkeleton seed 300
              |> assertAllPassed "concurrencyLawsWith over the tier's own footprint projection"

          testCase "proposal arbitration partitions totally and confluently (arbitrationLaws)"
          <| fun _ ->
              CoreConf.arbitrationLaws nodew idw opGen encodeNode seed 100
              |> assertAllPassed "arbitrationLaws over the Fuaran.UI tree witness"

          // ---- the port leg -----------------------------------------------
          testCase "the law-generated ops survive both DAG ports and replay identically"
          <| fun _ ->
              // What the law families structurally cannot reach: the ops they generate, written
              // into each real `IDagOpStreamSink` as a fork+merge DAG and read back. The
              // in-memory sink holds the op; the Sqlite sink round-trips it through the host
              // `IOpJsonCodec` into a database file — the same encode/decode pair `dagLaws`
              // certifies above, now crossing a process-durable boundary.
              let ops, _ = applyableScript 4

              // The reference is Core's closure fold over the same records held in process; the
              // sinks must reproduce it exactly.
              let referenceFold =
                  let records, head = forkMergeOf ops

                  Fuaran.UI.OpStream.Dag.Merge.DagFold.replayRecords baseTree.Node records head
                  |> Result.mapError (sprintf "%A")

              let inMemory = Fuaran.UI.OpStream.Dag.InMemory.InMemoryDagSink.create<obj> ()

              let fromMemory = roundTripThroughPort inMemory ops

              let fromSqlite =
                  TempDb.withTempDb "dag-laws" (fun dbPath ->
                      let sqlite =
                          Fuaran.UI.OpStream.Dag.Sqlite.SqliteDagSink.create<obj>
                              (sprintf "Data Source=%s" dbPath)
                              canonicalCodec

                      roundTripThroughPort sqlite ops)

              match referenceFold, fromMemory, fromSqlite with
              | Ok reference, Ok mem, Ok sql ->
                  Expect.equal
                      (CanonicalJson.encodeNode mem)
                      (CanonicalJson.encodeNode reference)
                      "InMemoryDagSink replays the fork+merge DAG to the in-process fold"

                  Expect.equal
                      (CanonicalJson.encodeNode sql)
                      (CanonicalJson.encodeNode reference)
                      "SqliteDagSink replays the same DAG through the host op codec on disk"
              | r, m, s -> failtestf "a port leg failed to replay: reference=%A memory=%A sqlite=%A" r m s ]
