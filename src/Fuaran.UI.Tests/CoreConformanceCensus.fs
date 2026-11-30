module Fuaran.UI.Tests.CoreConformanceCensus

// Phase 1475 — the Core-conformance census in the UI tier.
//
// The 2026-09-03 sweep of the conformance kit found that most of its law families run only in
// Core's own suite: the UI tier, Core's largest consumer, reaches a handful of them and all from
// one file (`CoreAdoptionTests.fs`). That gap was unmeasured until a sweep happened to look at it,
// which is the defect this file exists to close — not the gap itself, but its INVISIBILITY.
//
// So this is a census, in the same shape as Core's own (`SampleAdequacyTests.censusTests`, from
// fuaran-core#121) and deliberately its mirror image. It enumerates every public law family the
// PINNED `Fuaran.Core.Conformance` ships — by reflection, never by a list, because a list is
// exactly what cannot notice a family nobody added to it — and resolves each to either an adopter
// in this repo or a stated reason for not adopting it. A family that is neither fails the suite.
//
// Both directions are checked, and the second one is the load-bearing half:
//
//   * roster -> census: a family the pinned kit ships with no row is red. This is what makes a
//     family Core ADDS arrive here as a failing row rather than silently.
//   * census -> roster: a row naming a family the kit no longer ships is red, because a row for a
//     renamed or removed family reads as coverage while covering nothing.
//   * census -> tests: an `Adopted` row naming a test that no longer exists is red.
//   * tests -> census: a test that runs a Core law family with no `Adopted` row is red. Enrolment
//     by NAME alone is the failure mode Core's own narrowing tripped on 2026-09-03 — a string
//     declaration and the code it describes drift apart silently — so enrolment here is by name
//     AND by reflection, and the two are cross-checked against each other.
//
// The rendered table is committed at `docs/core-conformance.md` so adoption is greppable without
// running anything. The suite regenerates that file and asserts the committed copy already
// matched, so a stale doc is red and a fresh checkout regenerates it.

open System
open System.IO
open System.Reflection
open System.Text
open System.Text.RegularExpressions
open Expecto

// Phase 1878 — the registry backing the `Cases` column; `CoreAdoptionTests.fs` registers the runs
// this module reads.
module LawCases = Fuaran.UI.Tests.LawCases

// ---------------------------------------------------------------------------
//  the closed classification
// ---------------------------------------------------------------------------

/// How this repo answers for one law family of the pinned kit. The set is CLOSED on purpose: a
/// free-text "unassigned" would let a family be filed away without anyone deciding anything, which
/// is the state this census exists to make impossible.
type Adoption =
    /// A test in this repo runs the family. `test` is the Expecto test-case name (which must still
    /// exist); `port` is the kit entry point through which it is reached — several families are
    /// reached through an aggregate (`Conformance.certify`) rather than by their own name.
    | Adopted of test: string * port: string
    /// TWO OR MORE PORTS run the same family — the same law instantiated on .NET and again on
    /// another pipeline the tier ships to. Each `(test, port)` pair is checked exactly as
    /// `Adopted` is, in the project that holds it, so a second port is a second CHECKED claim
    /// rather than a longer string in one. Added by fuaran#1488, whose Fable law harness runs
    /// `FoldConfluence.laneFoldLaws` a second time over the transpiled algebra: a row that merely
    /// mentioned the Fable run in its port text would have asserted nothing about it, and the
    /// census's own reverse check (a project that runs a family must hold the test the row names)
    /// would have refused the enrolment outright.
    | AdoptedAcross of ports: (string * string) list
    /// The tier does not use the mechanism the family certifies. The reason names the mechanism, so
    /// the next reader can CHECK the classification rather than trust it.
    | NotUsed of mechanism: string
    /// The family belongs to a sibling host of the wire format, not to this one.
    | SiblingHost of host: string
    /// A named roadmap phase carries the enrolment; it flips to `Adopted` when that phase ships.
    | CarriedBy of phase: string

// ---------------------------------------------------------------------------
//  the census
// ---------------------------------------------------------------------------

/// The three test cases in `CoreAdoptionTests.fs` that reach a law family today. Named once so a
/// row and the test it enrols cannot drift apart by a typo.
let private certifyTest =
    "the Fuaran.UI witness certifies end-to-end via the unified Conformance.certify"

let private containerTest =
    "the Fuaran.UI container predicate certifies under Core's containerLaws"

/// Phase 2304 — `TreeOpDiff.diff` is Core's contained diff, certified under its own family.
let private diffContainedTest =
    "the Fuaran.UI witness certifies under Core's diffContainedLaws (TreeOpDiff's script)"

/// Phase 1857 — the tier's whole-tree id check over the named node slots the surface walk does
/// not reach, at `Introspect.keyedWitness`.
let private keyedChildrenTest =
    "the tier's whole-tree id check certifies under Core's keyedChildrenLawsAt over the named node slots"

/// Phase 2306 — `Placement`'s verbs are Core's `TreePlacement`, certified under its own family.
let private placementTest =
    "the Fuaran.UI witness certifies under Core's placementLaws (Placement's verbs)"

/// Phase 2306 — the clone verbs rename through Core's `FreshIds`, certified under its own family.
let private freshIdTest =
    "the Fuaran.UI witness certifies under Core's freshIdLaws (the clone verbs' renaming)"

/// The stream-only aggregate's adopter, beside `certifyTest` above: `certifyStream` runs the
/// reducer laws first and the op-stream laws only if the reducer proved total, so a family folded
/// into it is reached here and nowhere else in this repo.
let private certifyStreamTest =
    "the Phase-406 StreamEntry witness certifies via Conformance.certifyStream (consumption)"

let private chainBreakReasonTest =
    "the kit's classified chain walkers never mint Unrecognised (chainBreakReasonLaws)"

let private dagBreakReasonTest =
    "the kit's classified DAG walker never mints Unrecognised (dagBreakReasonLaws)"

let private slotParamTest =
    "slotParamLaws certifies a param in a Sort / Limit slot at this pin"

let private nowTest = "nowLaws certifies the pinned evaluation clock at this pin"

let private hashFnTest =
    "the portable SHA-256 certifies under Core's hashFnLaws (the supply-your-own-crypto contract)"

/// The persistence families (fuaran#1477) are enrolled from a DIFFERENT test project —
/// `Fuaran.UI.OpStream.Tests`, where the durable ports they are about live. The census already
/// discovers every `*.Tests` project whose `.fsproj` references the kit, and checks each `Adopted`
/// row against the project that actually runs the family, so no convention needed extending for
/// this; the names are declared here beside the others so all enrolment reads from one place.
let private casTest = "casLaws certifies over the Fuaran.UI op-stream witness"

let private idempotencyTest =
    "idempotencyLaws certifies over the Fuaran.UI op-stream witness"

let private snapshotTest =
    "snapshotLaws and snapshotLawsWith certify over the Fuaran.UI op-stream witness"

/// The multi-writer families adopted by fuaran#1476, which run in
/// `Fuaran.UI.OpStream.Dag.Tests/CoreDagLawTests.fs` over that tier's own tree witness, op
/// algebra and footprint projection. Named once each, for the same reason the two above are:
/// a row and the test it enrols must not drift apart by a typo.
let private dagLawsTest = "the UI op-stream witness certifies under Core's dagLaws"

/// Phase 2645 (the cut) — the UI DAG IS Core's DAG, so the families over Core's DAG checkpoint,
/// its reach index and its stored node ids now describe what the tier runs, in the same file.
let private checkpointLawsTest =
    "the UI DAG checkpoints certify under Core's checkpointLaws"

let private reachLawsTest =
    "the UI DAG reach index certifies under Core's reachLaws"

let private storedDagTest =
    "the stored DAG corpus's node ids recompute under StoredIdentity.dagLaws"

let private laneFoldTest =
    "N-lane folding is arrival-order-invariant under Core's laneFoldLawsAt"

/// The FABLE port of that family (fuaran#1488). It runs in `tests/fable-laws`, the repo's Fable
/// law harness, over the same reducer / op codec / footprint projection the .NET run uses —
/// `TestSupport.fs` there copies the reducer and codec from `CoreLawSupport.fs` verbatim, and both
/// re-export the shipped projection (`Fuaran.UI.Ops.TreeOpFootprint`, Phase 2292), so the two ports
/// certify one witness on two pipelines rather than two witnesses. It is not an Expecto case (Expecto does
/// not transpile); the harness prints this name as its family label, so the census row, the code
/// and the gate log all name one thing.
/// The FABLE port of `footprintInLawsAt` (Phase 2327), in the same harness, over the same re-export.
let private footprintInFableTest =
    "footprintInLawsAt certifies through the Fable law harness over the tier's base-aware footprint"

let private laneFoldFableTest =
    "laneFoldLawsAt certifies through the Fable law harness over the tier's reducer and codec"

/// Phase 2010 — the renderer's sanitisation floor at Core's sanitisation family, on .NET
/// (`CoreAdoptionTests.fs`) and, over the same witness and cases, in the Fable law harness
/// (`tests/fable-laws/SanitizeLaw.fs`), which prints the second name as its family label.
let private sanitizeTest =
    "the renderer's sanitisation floor certifies under Core's sanitizeLawsAt, with its stated limit"

let private sanitizeFableTest =
    "sanitizeLawsAt certifies through the Fable law harness over the renderer's floor"

let private laneFoldWithTest =
    "lane folding survives the host hash swap under laneFoldLawsWith"

let private footprintTest =
    "the tier's tree footprints are sound, monotone and deterministic (footprintLaws)"

/// `footprintLaws`' domain-witness form (Phase 2292), over the SHIPPED `TreeOp` projection.
let private footprintAtTest =
    "the SHIPPED footprint projection is sound at the tier's own ops (footprintLawsAt)"

/// `footprintLawsAt`'s base-aware form (Phase 2327), over the shipped `TreeOpFootprint.ofOpIn`.
let private footprintInAtTest =
    "the BASE-AWARE footprint is sound and refines the pure one (footprintInLawsAt)"

/// The same family over the MOVE family (Phase 2651), in `Fuaran.UI.Ops.Tests`: moves out of a
/// container beside restyles of it, the pair the source parent's `kind` slot frees.
let private footprintInMoveTest = "footprintInLawsAt holds over the move family"

/// The same family over the INSERT family (Phase 2691), in `Fuaran.UI.Ops.Tests`: the 0.42.0 kit's
/// child-list law (Core D246) over a container's restyle beside every change of its child list, the
/// pairs the pin frees, and the kind edits, reorders and cross moves that must stay ordered.
let private footprintInInsertTest =
    "footprintInLawsAt holds over the insert family, with the child-list law"

let private mergeConflictTest =
    "merge-conflict reporting is symmetric, deterministic and complete (mergeConflictLaws)"

let private reconcileTest =
    "two-branch reconciliation is order-pinned and conflict-honest (reconcileLaws)"

let private concurrencyTest =
    "independent op pairs interleave confluently (concurrencyLaws)"

let private concurrencyWithTest =
    "the TIER's own footprint projection is confluent (concurrencyLawsWith)"

let private arbitrationTest =
    "proposal arbitration partitions totally and confluently (arbitrationLaws)"

/// The incremental / propagation families (fuaran#1479), enrolled from a THIRD test project —
/// `Fuaran.UI.ServerDriven.Tests`, where the live-Transform seam they are about lives. All four are
/// SELF-CONTAINED: each takes a `(seed, iterations)` pair and draws Core's own tables, pipelines and
/// edit streams, so a green row is evidence that the PINNED KIT's contract holds here, and says
/// nothing on its own about the tier. Each row's port therefore also names the tier-shaped test that
/// states the same property over the real live path — the two are read together or neither is worth
/// much.
let private incrementalDeltaTest =
    "IncrementalDelta.laws certifies the incremental seam at the kit's shipped row bound"

let private incrementalDeltaWithTest =
    "IncrementalDelta.lawsWith certifies at the tier's own live-grid row bound"

let private incrementalTest =
    "incrementalLaws certifies change-driven and op-driven equivalence at this pin"

let private dirtyPropagationTest =
    "dirtyPropagationLaws certifies the propagation seam's cone at this pin"

/// The artifact-function families adopted by fuaran#1478, which run in
/// `Fuaran.UI.FastPath.Tests/CoreFunctionLawTests.fs`. Named once each for the same reason the
/// rows above are: a row and the test it enrols must not drift apart by a typo.
let private capabilityTest =
    "the invocable-capability contract certifies under Core's capabilityLaws"

let private registryTest =
    "the signature-typed function registry certifies under Core's registryLaws"

let private packLoadingTest =
    "content-pack loading certifies under Core's packLoadingLaws"

let private paramTest =
    "parameterised-query binding certifies under Core's paramLaws"

let private deferredTest =
    "the Deferred value codec certifies under Core's deferredLaws"

let private compositionTest =
    "FastPath artifact-functions compose hygienically under Core's compositionLawsAt"

let private functionVerifyTest =
    "a sound and a broken FastPath pattern certify under Core's functionVerifyLawsAt"

let private verifyHonestyTest =
    "verification over FastPath patterns claims structure only (verifyHonestyLawsAt)"

let private memoTest =
    "FastPath application memoises soundly under Core's memoLawsAt"

let private memoSoundnessTest =
    "an under-declared FastPath function is never cached (memoSoundnessLawsAt)"

let private encoderInjectivityTest =
    "the FastPath memo-key encoder is collision-free (encoderInjectivityLawsAt)"

/// Phase 2308 — the memo engine's second port of the two memo families, in `CoreAdoptionTests.fs`
/// (`MemoGateConformance`), over `Fuaran.UI.Memo.MemoGate.witness` and the canonical encoder the
/// engine's structural key is built on. The engine gates on Core's predicate over that witness, and
/// the same module checks its verdict against `applyMemo`'s, so these rows certify the tier's own
/// memo rather than only the FastPath algebra.
let private uiMemoTest =
    "the memo engine's witness and key encoder certify under Core's memoLawsAt"

let private uiMemoSoundnessTest =
    "an under-declared fragment is never cached under Core's memoSoundnessLawsAt"

/// Phase 2311 - the capability invoker's dispatch and the registry's policy gate, in
/// `Fuaran.UI.AiTools.Tests/CapabilitiesTests.fs`: `Capabilities.invoke` is the `Dispatch` of a
/// `CapabilitySeamWitness`, and the policy family runs beside it.
let private capabilitySeamTest =
    "the capability invoker's dispatch certifies under Core's capabilityLawsAt (Capabilities.invoke)"

let private policyTest =
    "the registry's policy gate certifies under Core's policyLaws"

/// The attributed / attestation families (fuaran#1480), enrolled from `Fuaran.UI.OpStream.Tests`
/// beside the persistence families above and over the SAME witness those use — the attestation one
/// additionally over the tier's own claim minting and ECDSA keyring, adapted to Core's
/// `IAttestationSink`.
let private attributedTest =
    "attributedLaws certifies over the Fuaran.UI op-stream witness"

let private attestationTest =
    "attestationLawsAt certifies over the tier's claim minting and ECDSA keyring"

let private vacuityTest =
    "noAttestationVacuityLaws certifies that the un-attested default proves nothing"

/// The columnar families adopted by fuaran#1481, which run in `CoreAdoptionTests.fs` beside the
/// tree/op-stream adoption above — in the appended `Columnar` module, whose header carries the
/// self-contained-vs-tier-shaped split these rows summarise. Named once each for the same reason
/// every block above does: a row and the test it enrols must not drift apart by a typo.
let private columnarOpTest =
    "the columnar op algebra certifies under Core's columnarOpLaws"

let private columnarValidatorTest =
    "the columnar validator certifies under Core's columnarValidatorLaws"

let private aggregateParityTest =
    "aggregate parity certifies under Core's aggregateParityLaws"

let private schemaWalkTest =
    "static output-schema derivation certifies under Core's schemaWalkLaws"

/// Two more in the same `Columnar` module, from the 0.32.0 pin raise (Phase 1874): the null-skip
/// half `aggregateParityLaws` shed (fuaran-core#257), and the retyped `columnarOpLawsWith`, which
/// `columnarOpLaws` no longer delegates to and which is therefore run by its own name.
let private aggregateNullSkipTest =
    "aggregate null-skipping certifies under Core's aggregateNullSkipLaws"

let private columnarOpWithTest =
    "the columnar op algebra certifies under Core's columnarOpLawsWith at the kit's reference generator"

/// Phase 1891 — the same two columnar families at THIS tier's own table-edit generator: an editable
/// grid's edits as `ColumnOp`s (`Fuaran.UI.ServerDriven`'s `GridEditLog`), enrolled from
/// `Fuaran.UI.ServerDriven.Tests/GridEditTests.fs`, where the edit history and the op-derived
/// refresh they are about live.
let private columnarOpGridEditTest =
    "the columnar op algebra certifies under Core's columnarOpLawsWith at this tier's grid-edit generator"

let private incrementalGridEditTest =
    "incrementalLawsWith certifies op-driven equivalence at this tier's grid edits and pipelines"

/// Phase 2640 — the vocabulary declares its keyed node slots, so the generator emits
/// `keyedWitness`, and the generated pair is certified against `Introspect`'s hand pair
/// (`GeneratedLayerTests.fs`).
let private witnessPairTest =
    "the generated witness pair certifies against Introspect's hand pair under Core's witnessPairLawsAt"

/// The observer family (Phase 2307), enrolled from the two observer test projects: each in-memory
/// observer threads Core's `ObserverWitness`, and its own suite certifies the witness it is built
/// on. Named once each for the same reason every block above is.
let private layoutObserverLawsTest =
    "the in-memory layout observer's witness certifies under Core's observerLawsAt"

let private styleObserverLawsTest =
    "the in-memory style observer's witness certifies under Core's observerLawsAt, manifest-free and manifest-wired"

/// Both observer packages are a port of the one family; the obsolete `observerLaws` forward
/// delegates to the same laws and is classified the same way.
let private observerPorts =
    [ layoutObserverLawsTest, "Conformance.observerLawsAt (Fuaran.UI.LayoutObserver)"
      styleObserverLawsTest, "Conformance.observerLawsAt (Fuaran.UI.StyleObserver)" ]

/// One row per public law family of the pinned kit. Order here is authoring order (grouped by
/// classification); the report sorts by family key, so this list may be reordered freely.
let census: (string * Adoption) list =
    [
      // ---- adopted today: CoreAdoptionTests.fs ----
      // `Conformance.certify` runs witnessLaws, then (on a well-formed witness) opAlgebra, diffLaws
      // and streamLaws. Only three of those four are roster families — `opAlgebra` is not
      // `*Laws`-suffixed and so is not a family under the shared predicate.
      "Conformance.witnessLaws", Adopted(certifyTest, "Conformance.certify")
      "Conformance.diffLaws", Adopted(certifyTest, "Conformance.certify")
      "Conformance.streamLaws", Adopted(certifyTest, "Conformance.certify (also Conformance.certifyStream)")
      // ---- the 0.24.0 kit's additions (Core 0.22.0 -> 0.24.0, 2026-09-15) ----
      // The row `certify`'s stream laws assume — a content id determines its op only if the op codec
      // is injective — and the one the tier CANNOT run: the family needs `'Op : equality` to state
      // "two DISTINCT ops encode alike", and `TreeOp<obj>` is obj-erased and carries no equality.
      // Supplying equality by canonical encoding would make the collision law vacuous (distinct
      // would then MEAN differently encoded). The codec's round trip is certified byte-stably
      // against the wire corpus instead (`JsonDecode.Tests` fixtures + the fuaran-ts parity leg),
      // which is the collision-free claim in the only form this tier's op type admits.
      "Conformance.codecInjectivityLaws",
      NotUsed
          "op-codec injectivity over an `'Op : equality` witness — `TreeOp<obj>` is obj-erased and has no equality to state distinctness with; the codec round-trips byte-stably against the wire corpus (`JsonDecode.Tests`, fuaran-ts parity), which is the same claim in the form this op type admits"
      // `canHold` is declared on the generator and routed through `Ops.Apply.apply`'s
      // `applyContained`. Adopted WITH A STATED LIMIT the test asserts: the family's third arm
      // builds its offender by giving a fresh leaf a child through `ReplaceChildren`, which this
      // witness's `withChildren` refuses by design, so that arm is unreachable and the adequacy
      // guard is red for it alone.
      "Conformance.containerLaws", Adopted(containerTest, "Conformance.containerLaws")
      // Phase 2304 — `TreeOpDiff.diff` lowers `Diff.toOpsContainedWith` under the tier's container
      // predicate, so the container-aware diff's laws are this tier's script's.
      "Conformance.diffContainedLaws", Adopted(diffContainedTest, "Conformance.diffContainedLaws")
      // The two classified break walkers are self-contained over the kit's own walkers, and this
      // tier is the CONSUMER of their classification: `HashChain.ofChainBreak` projects
      // `ChainBreak.Reason` (typed since Core 0.23.0 — the Phase 1525 ask, landed) onto
      // `VerificationError`, so its honesty rests on the walkers minting only named cases.
      "Conformance.chainBreakReasonLaws", Adopted(chainBreakReasonTest, "Conformance.chainBreakReasonLaws")
      "Conformance.dagBreakReasonLaws", Adopted(dagBreakReasonTest, "Conformance.dagBreakReasonLaws")
      "Conformance.hashFnLaws", Adopted(hashFnTest, "Conformance.hashFnLaws")
      "Conformance.hashFnAdversarialLaws", Adopted(hashFnTest, "Conformance.hashFnAdversarialLaws")

      // ---- adopted by fuaran#1476: Fuaran.UI.OpStream.Dag.Tests/CoreDagLawTests.fs ----
      // Two shapes, and the difference decides what each green row means. `dagLaws` and the two
      // `laneFold` forms are parameterised by a StreamWitness — this tier's `Ops.Apply.apply`
      // reducer and its canonical op codec — driven through CORE's `Dag`; they certify the
      // tier's reducer, codec and footprint under multi-writer folding, and say nothing about
      // `Fuaran.UI.OpStream.Dag.Merge`, which `DagMergeTests` / `FoldReconcileTests` cover
      // directly. The skeleton-op families are parameterised by the tier's NodeWitness /
      // IdWitness / OpGen and carry no persistence at all, so each runs once rather than
      // per-port; the port question they can pose — does an op survive each sink's codec seam —
      // is answered against the real sinks in the same file.
      "Conformance.dagLaws", Adopted(dagLawsTest, "Conformance.dagLaws")
      // TWO PORTS since fuaran#1488, and the second one is the point of that phase rather than a
      // duplicate of the first. The tier's DAG merge ships in a package that transpiles and runs
      // in a browser, so ".NET folds these lanes confluently" was only ever half the claim; the
      // Fable port runs the same family over the same witnesses on the transpiled algebra, and
      // the harness byte-compares the two runs' output so a pipeline disagreement that leaves
      // both sides internally lawful is a failure rather than two green runs.
      "FoldConfluence.laneFoldLawsAt",
      AdoptedAcross
          [ laneFoldTest, "FoldConfluence.laneFoldLawsAt (.NET)"
            laneFoldFableTest, "FoldConfluence.laneFoldLawsAt (Fable and Node)" ]
      // The `With` form is adopted on its own terms rather than as a second spelling: its
      // parameter is the `HashFn`, and it is instantiated with the tier's shipped SHA-256 where
      // the defaulted form takes the kit's FNV-1a. Node ids are content hashes of
      // (parents, actor, op), so the hash decides whether two lanes carrying the same ops stay
      // distinct chains.
      "FoldConfluence.laneFoldLawsWith", Adopted(laneFoldWithTest, "FoldConfluence.laneFoldLawsWith")
      "Conformance.mergeConflictLaws", Adopted(mergeConflictTest, "Conformance.mergeConflictLaws")
      "Conformance.reconcileLaws", Adopted(reconcileTest, "Conformance.reconcileLaws")
      "Conformance.concurrencyLaws", Adopted(concurrencyTest, "Conformance.concurrencyLaws")
      // Likewise not a second spelling: the `With` form takes the footprint projection, and is
      // instantiated with the TIER's own `TreeOp` address-set function rather than Core's. Its
      // reach is the structural five (the law's generator emits skeleton ops); the vertical
      // half of that projection is certified by `laneFoldLaws`, which folds real `TreeOp` lanes.
      "Conformance.concurrencyLawsWith", Adopted(concurrencyWithTest, "Conformance.concurrencyLawsWith")
      "Conformance.arbitrationLaws", Adopted(arbitrationTest, "Conformance.arbitrationLaws")
      // Reassigned to 1476 from 1479 at driver direction. It is a TREE-op law over exactly the
      // NodeWitness / IdWitness / OpGen the DAG phase already constructs, where 1479's subject
      // is the incremental (DataFrame) footprint — a different thing that happens to share a
      // word.
      "Conformance.footprintLaws", Adopted(footprintTest, "Conformance.footprintLaws")

      // ---- fuaran#1477 — persistence laws over the tier's op-stream witness ----
      // All four run in `Fuaran.UI.OpStream.Tests`, beside the durable ports they are about. Note
      // what the ROW claims and what it does not: these families are parameterised over a
      // `StreamWitness` (Apply / Encode / Decode) and Core owns the append, so the adoption is over
      // the tier's reducer, op codec, chain digest and node encoder — NOT over `IOpStreamSink`.
      //
      // fuaran#1485 gave the ports the two contracts these families name (`IOpStreamCasSink` /
      // `IOpStreamKeyedSink`, both stores), so the store side is no longer a gap the same file
      // pins as negatives — it is a set of store-shaped tests, and the two ports below cite them
      // beside the reducer-level run. The distinction still holds and is why both are named: the
      // law certifies Core's append over the tier's witness, and the store-shaped test certifies
      // the tier's own durable ports through the new surface. Neither substitutes for the other.
      "Conformance.casLaws",
      Adopted(
          casTest,
          "Conformance.casLaws — beside the store-shaped 'both durable stores refuse a stale-head append with a typed StaleHead naming the actual head' and 'the store-shaped compare-and-append and keyed-append laws hold over both durable stores' (fuaran#1485)"
      )
      "Conformance.idempotencyLaws",
      Adopted(
          idempotencyTest,
          "Conformance.idempotencyLaws — beside the store-shaped 'both durable stores return the same receipt for a re-sent keyed append and persist nothing the second time' and 'the store-shaped compare-and-append and keyed-append laws hold over both durable stores' (fuaran#1485)"
      )
      "Conformance.snapshotLaws", Adopted(snapshotTest, "Conformance.snapshotLaws")
      "Conformance.snapshotLawsWith", Adopted(snapshotTest, "Conformance.snapshotLawsWith")

      // ---- adopted by fuaran#1478: Fuaran.UI.FastPath.Tests/CoreFunctionLawTests.fs ----
      // Two shapes again, and the difference decides what each green row means — the same
      // distinction the 1476 block draws, arriving here as a sharper one because five of these
      // families are SELF-CONTAINED `(seed, iterations)` entry points that run over Core's own
      // types and cannot see this tier at all.
      //
      // PARAMETERISED — `compositionLaws`, `functionVerifyLaws`, `verifyHonestyLaws`, `memoLaws`,
      // `memoSoundnessLaws` and `encoderInjectivityLaws` are instantiated over the FastPath seam's
      // own artifact algebra (`CoreLawSupport.witness`: a bank `Pattern`'s Core `HoleDecl`s, the
      // hole values bound into it, and the sub-functions composed into its slots), with the tier's
      // OWN egress gate as the validity oracle — `PreEmitValidate.validate`, the check
      // `FastPath.tryInstantiate` runs — and the tier's own memo-key encoder. A defect in the seam
      // fails these.
      //
      // SELF-CONTAINED — `registryLaws`, `capabilityLaws`, `packLoadingLaws`, `paramLaws` and
      // `deferredLaws` certify the PINNED KIT's contract on this machine at this pin, which is
      // real evidence and is not evidence about the tier. The port names each family itself, so
      // the row does not overstate what it reaches. Two of the five certify a mechanism the seam
      // genuinely uses (`FastPath.bank` mints a `Capability` per pattern and registers it in a
      // Core `FunctionRegistry`; `FastPath.find` IS `findBySignature`), and for those the same
      // project asserts the property directly over `SeedCatalogue.defaultBank` rather than
      // wrapping the law to look tier-shaped. The other three have no call site in this tier at
      // all — no content pack, no query parameter, no `Deferred` — and that is said in the test
      // bodies rather than left to be inferred from a green row.
      "Conformance.registryLaws", Adopted(registryTest, "Conformance.registryLaws")
      "Conformance.capabilityLaws", Adopted(capabilityTest, "Conformance.capabilityLaws")
      "Conformance.memoLawsAt",
      AdoptedAcross [ memoTest, "Conformance.memoLawsAt"; uiMemoTest, "Conformance.memoLawsAt" ]
      "Conformance.memoSoundnessLawsAt",
      AdoptedAcross
          [ memoSoundnessTest, "Conformance.memoSoundnessLawsAt"
            uiMemoSoundnessTest, "Conformance.memoSoundnessLawsAt" ]
      "Conformance.functionVerifyLawsAt", Adopted(functionVerifyTest, "Conformance.functionVerifyLawsAt")
      "Conformance.verifyHonestyLawsAt", Adopted(verifyHonestyTest, "Conformance.verifyHonestyLawsAt")
      "Conformance.compositionLawsAt", Adopted(compositionTest, "Conformance.compositionLawsAt")
      "Conformance.packLoadingLaws", Adopted(packLoadingTest, "Conformance.packLoadingLaws")
      "Conformance.paramLaws", Adopted(paramTest, "Conformance.paramLaws")
      // The two Phase-125 asks this tier routed to Core (cut as 0.23.0), enrolled from the
      // ServerDriven project beside the incremental families for the same reason those are.
      "Conformance.slotParamLaws", Adopted(slotParamTest, "Conformance.slotParamLaws")
      "Conformance.nowLaws", Adopted(nowTest, "Conformance.nowLaws")
      "Conformance.deferredLaws", Adopted(deferredTest, "Conformance.deferredLaws")
      // Not named by 1478's task list, assigned to it because it is the precondition of the memo
      // families that phase carries: `applyMemo`'s content-addressed key is a tree encoding, and a
      // non-injective encoder makes the cache serve the WRONG tree. Adopted over the encoder the
      // FastPath memo families here actually pass to `applyMemo`, which is the encoder whose
      // injectivity those two rows silently depend on — the same file, the same witness, so the
      // precondition and the thing it conditions cannot drift apart.
      "Conformance.encoderInjectivityLawsAt", Adopted(encoderInjectivityTest, "Conformance.encoderInjectivityLawsAt")

      // ---- fuaran#1479 — footprint and delta laws over the live-transform seam ----
      // `Conformance.footprintLaws` was listed here and is adopted by 1476 instead — see the
      // note beside it in that block.
      //
      // All four run in `Fuaran.UI.ServerDriven.Tests/CoreIncrementalLawsTests.fs`, beside the
      // live-Transform seam they are about. Read what these rows claim and what they do NOT.
      // Unlike 1476's and 1477's, these families are SELF-CONTAINED — `(seed, iterations)` and
      // nothing else, over Core's own tables and edit streams — so the green run certifies the
      // PINNED KIT on this machine, not this tier's wiring. That is why each port names a
      // tier-shaped test beside the family: those state the same three properties over the real
      // `LiveTransformStore` path (`Incremental.primeOn` / `refreshOn`), where a defect in the
      // tier is what turns them red. A row that named only the family would be honest about what
      // ran and misleading about what it proved.
      "IncrementalDelta.laws",
      Adopted(
          incrementalDeltaTest,
          "IncrementalDelta.laws — beside the tier-shaped 'the refresh answers what a full evaluation over the changed source answers'"
      )
      // Adopted on its own terms rather than as a second spelling: its parameter is the table-WIDTH
      // bound, run at 12 to span this tier's generated grids (1..12 rows) and the seven recorded
      // corpus vectors (6 rows each), where the shipped bound of 9 spans neither's top end. Its
      // go-red proof is in the same file and is the one the kit's own doc comment names — narrowing
      // the bound to 1, measured red on 30/30 seeds.
      "IncrementalDelta.lawsWith",
      Adopted(
          incrementalDeltaWithTest,
          "IncrementalDelta.lawsWith — beside the tier-shaped 'the refresh evaluates no more rows than a full evaluation, on one scale'"
      )
      // Phase 1760 re-pointed the tier-shaped half. The cone used to be an ORACLE over the walk, a
      // property of test code; since `BindingGraph` computes it in production through the same
      // `Propagation.dirtyFromChangedIds` this family certifies, the tier-shaped law is stated over
      // that module (`BindingGraphTests.fs`, this project), with a go-red proof that drops an edge.
      "Conformance.dirtyPropagationLaws",
      Adopted(
          dirtyPropagationTest,
          "Conformance.dirtyPropagationLaws — beside the tier-shaped 'BindingGraph.dirty is sound and minimal on generated binding sets' over the production BindingGraph (Fuaran.UI.Renderer.Core)"
      )
      // Not named by 1479's task list. The tier does incremental dataframe evaluation through
      // `Incremental.primeOn` / `refreshOn` (`ServerDriven/LiveTransform.fs`), which is the seam
      // 1479 certifies; this family is the equivalence claim over that evaluation, so it belongs
      // with the phase that owns the seam rather than being called unused. Adopted on that reading
      // rather than reclassified.
      "Conformance.incrementalLaws",
      Adopted(
          incrementalTest,
          "Conformance.incrementalLaws — beside the tier-shaped 'the seven corpus vectors obey the one-scale bound, declined ones included'"
      )

      // ---- fuaran#1480 — attributed and attestation laws over the attributed op-stream ----
      // All three run in `Fuaran.UI.OpStream.Tests`, over the witness fuaran#1477 built. Read what
      // each row claims. `attributedLaws` and `noAttestationVacuityLaws` are parameterised by the
      // witness and the digest alone, so they certify the tier's reducer, op codec and SHA-256
      // chain under Core's attribution lift and under the un-attested default. `attestationLaws`
      // additionally takes an `IAttestationSink`, and the one supplied is not a double: it mints the
      // tier's canonical `SegmentAttestation.claimPayload`, signs through the tier's BCL ECDSA
      // P-256 signer, and verifies through the tier's crypto verifier against its key directory.
      // What it does NOT cover is the descriptor's range / anchor fields — Core's seam signs an
      // opaque head, so those are pinned by a fixed claim shell and are covered on their own terms
      // by `AttestationTests.fs` (`RangeMismatch`, `ChainBroken` off a signed anchor).
      "Conformance.attributedLaws", Adopted(attributedTest, "Conformance.attributedLaws")
      "Conformance.attestationLawsAt", Adopted(attestationTest, "Conformance.attestationLawsAt")
      "Conformance.noAttestationVacuityLaws", Adopted(vacuityTest, "Conformance.noAttestationVacuityLaws")

      // ---- fuaran#1481 — columnar laws over the tier's Column usage ----
      // All four run in `CoreAdoptionTests.fs` (the `Columnar` module appended
      // there), and ALL FOUR ARE SELF-CONTAINED `(seed, iterations)` in the pinned
      // kit — they build their own Core tables and pipelines and take no consumer
      // witness, so each row claims exactly what the 1478 block's self-contained
      // half claims: the PINNED KIT's contract holds on this machine at this pin.
      // The port names each family itself, so no row overstates its reach.
      //
      // What the tier actually carries, since the phase text assumed otherwise:
      // there is no columnar op-algebra call site here at all and no Core columnar
      // validator registration — and the one production column authoring (typed builders)
      // surface is `RetrievalSource.Hit.toTable`. (The schema walk was the third
      // such absence until Phase 1486 gave FUARAN114 and FUARAN086 a call site in
      // `PreEmitValidate.fs`; the row below still enrols the LAW, which is about
      // the pinned kit, not about that call site.)
      // So beside each law run the same file asserts the family's property
      // DIRECTLY over the surface the tier does have, rather than wrapping the law
      // to look tier-shaped: the authoring surface's columns are well-formed
      // against the schema it declares; aggregating a column THAT surface built
      // equals the single-group GroupBy; the tier's own columnar-validation rule
      // (FUARAN114, Phase 1149/1486) is deterministic and reports exactly the
      // ungrounded names; and the schema walk agrees both with that rule's window
      // and with the schema `QueryRefine.refineLocally` produces for the pipelines
      // the rule judges. Those four are tests in their own right, not
      // second spellings of these rows — a row names the law it enrols.
      "Conformance.columnarOpLaws", Adopted(columnarOpTest, "Conformance.columnarOpLaws")
      "Conformance.columnarValidatorLaws", Adopted(columnarValidatorTest, "Conformance.columnarValidatorLaws")
      "Conformance.aggregateParityLaws", Adopted(aggregateParityTest, "Conformance.aggregateParityLaws")
      // Core 0.32.0 (fuaran-core#257) split `aggregateParityLaws`: its GroupBy parity half moved to
      // Fuaran.Core.DataFrame.Conformance under the old name, and the `Column.aggregate` null-skip
      // half stayed in the kit as this family. Adopted beside it so the tier still runs both laws.
      "Conformance.aggregateNullSkipLaws", Adopted(aggregateNullSkipTest, "Conformance.aggregateNullSkipLaws")
      "Conformance.schemaWalkLaws", Adopted(schemaWalkTest, "Conformance.schemaWalkLaws")

      // ---- the roster's own widening (Core 0.25.0 -> 0.26.0) ----
      // Three of these four were SHIPPED before this pin and simply invisible: the roster
      // predicate above reflected over name shape until 0.26.0, and `opAlgebra`, `reducer` and
      // `compositionPilot` carry none of the four shapes it matched. So they arrive here as new
      // rows without being new families, and two of them were being RUN by this tier the whole
      // time — folded into the aggregates it already certifies through, which is exactly why a
      // name-shaped roster was the wrong instrument. `columnarOpLawsWith` is the one genuinely
      // new entry point.
      "Conformance.opAlgebra", Adopted(certifyTest, "Conformance.certify")
      "Conformance.reducer", Adopted(certifyStreamTest, "Conformance.certifyStream")
      // Re-classed at the 0.32.0 pin (Phase 1874). Until then it was reached through
      // `columnarOpLaws`, the no-argument spelling that delegated here. 0.32.0 RETYPED it to take the
      // domain's `StreamGen<ColumnOp, Table>` and the two now share a runner instead, so a row
      // claiming the one reaches the other would be enrolment by a delegation that no longer exists.
      // It is run by its own name, at Core's shipped `ColumnOps.invert`, through TWO ports since
      // Phase 1891: the kit's reference generator here, and the tier's OWN generator — an editable
      // grid's edits, which the tier now records as `ColumnOp`s — in the ServerDriven project. The
      // second is the tier evidence; the first stays as the kit's baseline at this pin.
      "Conformance.columnarOpLawsWith",
      AdoptedAcross
          [ columnarOpWithTest,
            "Conformance.columnarOpLawsWith — at ColumnOps.invert and Conformance.columnarOpStreamGen, the kit's reference generator"
            columnarOpGridEditTest,
            "Conformance.columnarOpLawsWith — at ColumnOps.invert and the tier's grid-edit generator (ServerDriven/LiveTransform.fs, GridEditLog)" ]
      // Not adopted, and the mechanism is precise: the pilot needs TWO structurally-distinct
      // `ArtifactWitness`es plus an `embed` between them, and certifies `applyMemo` ACROSS that
      // boundary. This tier ships one artifact witness (FastPath patterns) — `compositionLaws`
      // above runs it against itself — and its one cross-witness use, `FunctionTool.composeIntoSlot`,
      // takes the second witness from its CALLER and memoises nothing. `Fuaran.UI.Memo` adopts the
      // applyMemo cache MODEL, not the operator, so there is no cross-witness-composed function
      // here to hand the memo half.
      "Conformance.compositionPilotAt",
      NotUsed
          "Fuaran.Core.Function's applyMemo over a cross-witness composeAcross — the tier supplies one ArtifactWitness and no memoised cross-witness composition, so the pilot has no second witness or memo key to run against"

      // ---- a sibling host's family ----
      "Conformance.captureReplayLaws", SiblingHost "fuaran-ts / fuaran-go (fuaran#1482)"

      // ---- the family this tier IS the subject of, and has not adopted yet ----
      // Not `NotUsed`: the mechanism this family certifies is the AUTHORING surface — the smart
      // constructors an author writes against — and this tier ships one, so a reasoned non-use
      // would be a false statement. The family arrived with the `0.22.0` pin raise (fuaran-core#126)
      // and reports not-adopted BY NAME until a `ConstructWitness` over those constructors is
      // supplied, which is exactly the forcing function it was built to be. What it would catch is
      // on the record rather than hypothetical: a field widening in memory to a richer carrier
      // keeps a decode/encode corpus green over thousands of vectors while breaking every program
      // that BUILDS a value — `@fuaran-ui/ui` 0.26.0, against a fully green corpus.
      "Conformance.constructThenEncodeLaws",
      CarriedBy
          "unfiled — fuaran-core#126 handed the first adoption to this tier's F# smart constructors (the codec and the Corpus.Case list already exist, so the adoption is one ConstructWitness); the row flips to Adopted when that witness is supplied"

      // ---- mechanisms this tier does not use ----
      // Phase 1760 made Renderer.Core reference Fuaran.Core.Propagation, for its DIRTY SET only
      // (`BindingGraph.dirty` over `dirtyFromChangedIds`). The three evaluator families stay
      // unused on that reading: the tier asks Core what is stale and re-renders it through its own
      // stores; it hands Core no evaluator.
      "Conformance.propagationEvalLaws",
      NotUsed
          "Fuaran.Core.Propagation's evaluator — the tier's reactivity runs on its own store and subscription channels (StateStore / FilterStore / SelectionStore / QueryStore) and never evaluates a Core propagation graph; BindingGraph asks Propagation only for the dirty set (dirtyFromChangedIds)"
      // Arrived with the 0.31.0 pin raise (Phase 1860). Its subject is an ADOPTER's evaluator — the
      // `EvaluatorWitness` a domain hands `Propagation.eval` / `evalFrom` — and nothing here hands
      // one, so there is no such evaluator to certify.
      "Conformance.propagationEvaluatorLawsAt",
      NotUsed
          "Fuaran.Core.Propagation's incremental evaluator seam (Propagation.eval / evalFrom) — Renderer.Core's BindingGraph references Fuaran.Core.Propagation for the dirty set only and hands it no evaluator; the tier's reactivity runs on its own stores (see propagationEvalLaws)"
      // Arrived with the 0.32.0 pin raise (Phase 1874): the prior-aware evaluator form
      // (`Propagation.evalWith` / `evalFromWith`), renamed from `…LawsWith` to its own stem at Core
      // 0.39 (Core Phase 507, D127) and taken under the new name at the 0.40.2 raise (Phase 2286).
      // No subject here, for the reason the row above gives.
      "Conformance.propagationPriorLawsAt",
      NotUsed
          "Fuaran.Core.Propagation's prior-aware evaluator seam (Propagation.evalWith / evalFromWith) — nothing in this tier hands Propagation an evaluator (see propagationEvaluatorLawsAt)"
      // Arrived with the 0.32.0 pin raise (Phase 1874), in Fuaran.Core.DataFrame.Conformance. Its
      // subject is `DataFrame.evalFrom` driven by `ColumnOps.changeOf` over a domain's table-edit
      // stream. NotUsed until Phase 1891, when an editable grid's edits became `ColumnOp`s: the
      // tier now has a table-edit stream and pipelines over it, so the family runs at the tier's own
      // generator and grid pipelines. The tier's own refresh is the row-delta seam beside it
      // (`ColumnOps.deltaOfPrepared` into `Incremental.refreshOnPrepared`), which the
      // `IncrementalDelta` rows above and `GridEditTests.fs` certify.
      "Conformance.incrementalLawsWith",
      Adopted(
          incrementalGridEditTest,
          "Conformance.incrementalLawsWith — at the tier's grid-edit generator and grid pipelines (ServerDriven/LiveTransform.fs, GridEditLog)"
      )
      // Arrived with the Compute 0.38.1 pin raise (the compute repository's Phases 355-358): the
      // incremental state's wire codec. `LiveTransformStore` holds its `Incremental` state in
      // process across `primeOn` / `refreshOn` and never encodes, persists or ships it, so the
      // codec has no subject here.
      "IncrementalDelta.stateLaws",
      NotUsed
          "the Incremental state's wire codec (encode / decode, attached and detached) — LiveTransformStore keeps its Incremental state in process across primeOn / refreshOn (ServerDriven/LiveTransform.fs) and never encodes, persists or ships it"
      "Conformance.aiSurfaceLawsAt",
      NotUsed
          "Fuaran.Core.AiSurface — the tier ships its own runtime introspection surface (Fuaran.UI.AiTools) and consumes no Core AI surface"
      // Arrived with the 0.32.0 pin raise (Phase 1874): the 0.31.0 form of `aiSurfaceLaws`, the kit
      // rolling the policy. 0.32.0 changed `aiSurfaceLaws`' VERDICT (it now runs the domain's own
      // `Decide`); neither form has a subject here, for the reason the row above gives.
      "Conformance.aiSurfaceKitPolicyLawsAt",
      NotUsed
          "Fuaran.Core.AiSurface's proposal plumbing — no project in this tier references Fuaran.Core.AiSurface or submits an op through its Decide (see aiSurfaceLawsAt)"
      // Arrived with the 0.45.0 pin raise (Phase 2849; Core Phase 714): the catalogue a model is shown
      // and the emission codec it is read through, at an `EmissionSurfaceWitness`. No subject here, for
      // the reason the aiSurfaceLawsAt row gives.
      "Conformance.emissionLawsAt",
      NotUsed
          "Fuaran.Core.AiSurface's emission surface (decodeEmission, kindSchemas) — no project in this tier references Fuaran.Core.AiSurface or reads an emitted op through its codec (see aiSurfaceLawsAt)"
      "Conformance.projectionLawsAt",
      NotUsed "Fuaran.Core.Projection — the tier renders a tree; it maintains no Core projection over an op stream"
      "Conformance.queryLaws",
      NotUsed
          "Fuaran.Core.Query's registry seam — QuerySource.fs is a deliberately thinner UI-facing sibling built on the Column / DataFrame types and explicitly NOT on the Core query registry, which no project here references"
      "Conformance.capabilityPipelineLaws",
      NotUsed "Fuaran.Core.Function's CapabilityPipeline — the tier composes no capability pipeline"
      // ---- the witness-taking forms Core 0.32.0 added (fuaran-core#246), arriving with Phase 1874 ----
      "Conformance.queryLawsAt",
      NotUsed
          "Fuaran.Core.Query's registry seam at a domain's QuerySeamWitness — no project here references the Core query registry or dispatches through QueryRegistry.dispatch (see queryLaws)"
      "Conformance.capabilityPipelineLawsAt",
      NotUsed
          "Fuaran.Core.Function's CapabilityPipeline at a domain's CapabilityPipelineWitness — the tier composes no capability pipeline"
      // Phase 2311: `Fuaran.UI.AiTools.Capabilities.invoke` is the host dispatch path over a Core
      // `CapabilityRegistry` (`makeInvoker` runs through it), and it IS the `Dispatch` of a
      // `CapabilitySeamWitness` built in the AiTools test project. The self-contained
      // `capabilityLaws` row above certifies the kit's registry; this one certifies the tier's path.
      "Conformance.capabilityLawsAt", Adopted(capabilitySeamTest, "Conformance.capabilityLawsAt")
      "Conformance.capabilityPipelineIncrementalLaws",
      NotUsed "Fuaran.Core.Function's CapabilityPipeline — the tier composes no capability pipeline"
      "Conformance.normalizeLaws",
      NotUsed
          "Fuaran.Core.Ops.normalize — Apply.fs delegates only the structural-five APPLY to Core (applyContained); the tier ships no op-script normaliser, so the family's subject has no call site here"
      // fuaran#1478 re-derived this classification while choosing which law families to export as
      // host-neutral vectors for fuaran#1482, and left the row where it is: exporting a parity
      // family run with the reference as its own `under` would publish Core's self-consistency
      // check under this tier's name. The corpus records the absence as a statement in
      // `laws/manifest.json` rather than leaving it a gap.
      "Conformance.transformLaws",
      NotUsed
          "a host dataframe evaluator — QueryRefine consumes Fuaran.Compute.DataFrame.evalPipeline as the pinned reference rather than shipping a second evaluator, so the parity laws have no host implementation to compare against the reference"
      // ---- the families the Compute 0.50.1 pin raise brings (Phase 2755) ----
      // Classified at the raise, on the 0.34.0 raise's rule. Both certify a host PORT of a compute
      // mechanism against the reference; this tier ports neither.
      "KnotParamConformance.laws",
      NotUsed
          "a host knot-parameter substitution — the resolver binds a Curve field's knot list to the list environment and hands it to Fuaran.Compute's own substituteListParams, so the family's subject (a second substitution held to the literal) has no implementation here; the tier's end of the route is pinned by CurveModelTests"
      "SchemaWalkReadsConformance.laws",
      NotUsed
          "a host port of SchemaWalk.readsOf / peerReadsOf — the tier asks no step which columns it requires, so the family's subject has no call site here"
      "Conformance.canonicalFloatLaws",
      NotUsed
          "Wire.FloatLayout.canonical — the tier's canonical-JSON encoder carries its own Fable-safe float formatter (CanonicalJson.formatFiniteDouble), and this family is self-contained over Core's encoder rather than taking a host one; cross-host float parity here is gated by the wire-format conformance corpus, a multi-host oracle it cannot replace"

      // ---- the families the 0.34.0 pin raise brings (Core 0.33.0 and 0.34.0) ----
      // Classified at the raise, not adopted in it. Where the family's subject exists here the row
      // is `CarriedBy` and names the witness an adoption would supply; where it does not, the row
      // names the mechanism the tier does not use, so the next reader can check it.
      "Conformance.containmentLaws",
      CarriedBy
          "unfiled — Fuaran.UI.Ops.Apply delegates the structural-five apply to Core's applyContained under the tier's container predicate (containerLaws above), so containment at the tier's own NodeWitness / OpGen has a subject here; adoption runs it at the witnesses CoreAdoptionTests already builds"
      // Phase 2292 — the tier's TreeOp projection is shipped (`Fuaran.UI.Ops.TreeOpFootprint`), and
      // this form certifies it at the tier's own reducer and ops.
      "Conformance.footprintLawsAt", Adopted(footprintAtTest, "Conformance.footprintLawsAt")
      "Conformance.reconcileLawsWith",
      CarriedBy
          "unfiled — reconcileLaws is adopted above at the kit's hash; this form pins the domain's hash, and the tier ships one (SHA-256, as laneFoldLawsWith is instantiated with)"
      "Conformance.keyedApplyLawsAt",
      CarriedBy
          "unfiled — Introspect.keyedWitness, which keyedChildrenLawsAt is adopted at (the `fallback`, `state.onEmpty` and `state.onLoading` slots among its positions), is this family's subject too"
      "Conformance.keyedArbitrationLawsAt",
      CarriedBy "unfiled — runs at the same Introspect.keyedWitness keyedChildrenLawsAt is adopted at"
      "Conformance.keyedArbitrationLawsWith",
      CarriedBy "unfiled — runs at the same Introspect.keyedWitness keyedChildrenLawsAt is adopted at"
      // Arrived with the 0.41.0 pin raise (Phase 2420; Core Phase 494). Its subject is a domain
      // holding a GENERATED witness pair beside a HAND one. Adopted by Phase 2640: the vocabulary
      // declares `ErrorBoundary.child` / `.fallback` and `Switch.default` keyed, the generator emits
      // `keyedWitness` (`Derivation.KeyedPositions`), and the pair is held to `Introspect`'s.
      "Conformance.witnessPairLawsAt",
      Adopted(
          witnessPairTest,
          "Conformance.witnessPairLawsAt — the generated nodeWitness / keyedWitness against Introspect.nodeWitness / keyedWitness, ids re-spelt as the wire string"
      )
      "Conformance.checkpointLaws",
      Adopted(
          checkpointLawsTest,
          "Conformance.checkpointLaws — the tier checkpoints its DAG through Core (DagFold.checkpointAt / replayFrom / compactAt, Phase 2645)"
      )
      "Conformance.reachLaws",
      Adopted(
          reachLawsTest,
          "Conformance.reachLaws — the tier's retention reads Core's reach index (Dag.prunable over Dag.Reach.ofDag, Phase 2645)"
      )
      "Conformance.laneLaws",
      NotUsed
          "Fuaran.Core.OpStream.Dag's lane store and whole-DAG order (Dag.loadLanes / totalOrderBy / replayAllBy, fuaran-core Phase 311) — no project here loads lanes or orders a DAG through them"
      "Conformance.placementLaws", Adopted(placementTest, "Conformance.placementLaws")
      "Conformance.loweringLaws",
      NotUsed "Fuaran.Core.Ops.lower (fuaran-core Phase 312) — no project here lowers a tree to ops through Core"
      "Conformance.freshIdLaws", Adopted(freshIdTest, "Conformance.freshIdLaws")
      "Conformance.referenceLawsAt",
      NotUsed "a Core RefWitness — the tier declares no Core reference seam (no project here builds a RefWitness)"
      "Conformance.witnessSurfaceLaws",
      NotUsed
          "the kit's own witness-record field freeze — it certifies Core's witness records and takes no domain witness, so it has no subject in a consumer"
      "WireNullTolerance.laws",
      NotUsed
          "the kit's null-tolerance vectors over Core's own Wire decoders — a fixed Core corpus with no host implementation to hand it; the tier's null handling is certified by the wire-format conformance corpus"
      // ---- the families the 0.35.1 pin raise brings (Core 0.35.0, released as 0.35.1) ----
      // Classified at the raise, not adopted in it, on the 0.34.0 raise's rule: where the family's
      // subject exists here the row is `CarriedBy` and names the witness an adoption would supply;
      // where it does not, the row names the mechanism the tier does not use.
      "Conformance.digestLaws",
      NotUsed
          "Fuaran.Core.Ops.Diff's subtree digests and change partition — the tier diffs through `Diff.toOpsContainedWith` and classifies through `Diff.changes` (Phase 2304) but computes no subtree digest (WireProfile's Diff is Fuaran.Core.Idl's IDL diff, a different module)"
      // `Conformance.changeLaws` left the kit at Core 0.39 (its checks became a unit test of
      // `Diff.changes`), and its row left here with the 0.40.2 raise (Phase 2286). The family Core
      // added in its place is keyed, and this tier's diff is not:
      "Conformance.keyedDiffLawsAt",
      NotUsed
          "`Diff.toOpsWith` under `OpScope.keyed` over a domain's keyed positions — the tier diffs under `OpScope.contained` (TreeOpDiff, Phase 2304), with no keyed-position scope, so there is no keyed diff to hold to the keyed engine"
      "Conformance.introducedLaws",
      NotUsed
          "Fuaran.Core.Validator's introduced-findings gate (introduced / verdict / gate under a GatePolicy) — RecipeCertification uses a Core Validator.RuleRegistry only as a validity oracle, and DagMerge.mergeGated gates through the tier's own validator, so nothing here calls the Core gate"
      "Conformance.writeGateLaws",
      NotUsed "Fuaran.Core.Ops.WriteGate — no project here gates an op through a Core WriteGate or calls applyGated"
      // Phase 2311: self-contained over the kit's registries, as `capabilityLaws` is - it certifies the
      // pinned gate. The registry `makeInvoker` dispatches over is that registry, and the same project
      // asserts directly that a denying or approval-parking policy stops a call before the host body.
      "Conformance.policyLaws", Adopted(policyTest, "Conformance.policyLaws")
      "Conformance.policyLawsAt",
      NotUsed
          "Fuaran.Core.AiSurface's guarded submit at a domain's GuardedSurfaceWitness — no project in this tier references Fuaran.Core.AiSurface (see aiSurfaceLawsAt)"
      "Conformance.keyedCaptureLaws",
      NotUsed
          "CapabilityRegistry.dispatchCaptured / dispatchReplayed and the keyed capture journal — no project here dispatches a capability through the capture seam"
      // Phase 2010. Two ports, because the floor ships to the browser and the index defect it was
      // measured for showed under Fable alone. Adopted WITH A STATED LIMIT both ports assert: the
      // attribute law and the markdown floor law are red for the renderer's two decided narrowings
      // (docs/DECISIONS.md D25), and every input the family draws is held to the renderer's own claim.
      "Conformance.sanitizeLawsAt",
      AdoptedAcross
          [ sanitizeTest, "Conformance.sanitizeLawsAt (.NET)"
            sanitizeFableTest, "Conformance.sanitizeLawsAt (Fable and Node)" ]
      "Conformance.streamConfigLaws",
      CarriedBy
          "unfiled — certify's stream laws run at the tier's StreamWitness under the kit's default chain parameters; this form runs them under a caller's genesis and hash (StreamConfig), and the tier pins SHA-256 (see reconcileLawsWith)"
      "StringEscapeVectors.laws",
      NotUsed
          "the kit's pinned escape table over Core's own three escapers (Wire.Json.escape, Actor.encode, Dag.toJsonl) — a fixed Core corpus with no host implementation to hand it; the tier's canonical-JSON escaping is certified by the wire-format conformance corpus"
      "EncodingProfileVectors.laws",
      NotUsed
          "the kit's pinned bytes for each EncodingProfile over Core's own renderer and pre-images — a fixed Core corpus with no host implementation to hand it; no project here declares an EncodingProfile"
      "StoredIdentity.linearLaws",
      NotUsed
          "a stored Fuaran.Core.OpStream chain under a declared EncodingProfile — the tier's chain is its own HashChain (SHA-256 over CanonicalJson) and it persists no Core-computed record id"
      "StoredIdentity.dagLaws",
      Adopted(
          storedDagTest,
          "StoredIdentity.dagLaws — the committed dag/ corpus as Core nodes, under the current profile and the tier's SHA-256 (Phase 2645: the DAG sinks persist Core node ids)"
      )
      "StoredIdentity.captureLaws",
      NotUsed
          "a stored Core effect-capture journal under a declared EncodingProfile — no project here journals a capture (see keyedCaptureLaws)"
      // ---- arriving with the Core 0.35.2 raise (Phase 2039) ----
      // Spelled `…At` since Core 0.39 (Core Phase 507), taken under that name at the 0.40.2 raise.
      "EncodingProfileVectors.storedCodecLawsAt",
      NotUsed
          "a persisted corpus of canonical texts written through a Core Codec<'T> under a declared EncodingProfile — no project here declares an EncodingProfile or keys a store on a Core codec's canonical text (see EncodingProfileVectors.laws)"
      // ---- the families the 0.36.0 pin raise brought (Core 0.36.0) ----
      // Core Phase 390 gave every witness-taking family an `…At` spelling and kept the bare name
      // as an `[<Obsolete>]` forward; Core 0.37.0 removed the forwards, and Phase 2226 raised the
      // pin past it. Each family now has ONE row, under its `…At` name: the rows below, and the
      // rows above that once carried the bare name and were renamed in place, reasons unchanged.
      // Phase 1857 — `Introspect.getChildren` (what `NodeWitness.Children` is built on) answers
      // nothing for a node's `state` alternatives or an ErrorBoundary, so the `fallback`,
      // `state.onEmpty` and `state.onLoading` slots are invisible to the surface walk `certify`
      // runs. The family certifies the tier's whole-tree id check over them, at
      // `Introspect.keyedWitness`.
      "Conformance.keyedChildrenLawsAt",
      Adopted(
          keyedChildrenTest,
          "Conformance.keyedChildrenLawsAt — at Introspect.keyedWitness, over the fallback, state.onEmpty and state.onLoading slots the surface walk does not reach"
      )
      // Phase 2307 — both in-memory observers run on Core's ObserverWitness, and each suite
      // certifies the witness its observer is built on.
      "Conformance.observerLawsAt", AdoptedAcross observerPorts
      // The vector families' caller-supplied forms (Core Phase 390): the same laws over a vector set
      // the caller hands them. Classified as their fixed-table forms are.
      "WireNullTolerance.lawsWith",
      NotUsed
          "the kit's null-tolerance laws over Core's own Wire decoders, at a caller's vector set — no host decoder or vector set to hand it; the tier's null handling is certified by the wire-format conformance corpus (see WireNullTolerance.laws)"
      "StringEscapeVectors.lawsWith",
      NotUsed
          "the kit's escape laws over Core's own three escapers, at a caller's vector set — no host escaper to hand it; the tier's canonical-JSON escaping is certified by the wire-format conformance corpus (see StringEscapeVectors.laws)"
      "EncodingProfileVectors.lawsWith",
      NotUsed
          "the kit's EncodingProfile laws over Core's own renderer, at a caller's vector set — no project here declares an EncodingProfile (see EncodingProfileVectors.laws)"
      // `ParityVectors` is a law module from Core 0.36.0: the cross-pipeline value table Core's Fable
      // gate byte-compares between .NET and node. `tests/core-fable` runs that comparison on Core's
      // behalf and is census-exempt for exactly that reason; the table is Core's own functions, so
      // the tier has no implementation of its own to hand it.
      "ParityVectors.laws",
      NotUsed
          "the kit's cross-pipeline parity table over Core's own functions — no host implementation to hand it; tests/core-fable diffs its lines between .NET and node on Core's behalf (census-exempt, Phase 217)"
      "ParityVectors.lawsWith",
      NotUsed
          "the parity table's row laws at a caller's rows — the tier renders no parity rows of its own (see ParityVectors.laws)"
      // ---- the families the 0.38.1 pin raise brings (Core 0.37.0, Phase 2226) ----
      // The typed column's storage laws (Phases 417, 418, 431) and the Codec blocks' premises (Phase
      // 442). The tier builds columns only through Core's typed builders and `ofCells`, reads them
      // through `Column.cell` / `try…`, and never borrows or adopts a vector's storage, so none of
      // them has a tier implementation to hand. `tests/core-fable` RUNS `columnOwnershipLaws` and its
      // two Fable go-reds on Core's behalf (census-exempt, as the parity rows above say).
      "Conformance.columnVectorLaws",
      NotUsed
          "Core's own Vector / Column storage and its readers — the tier has no vector implementation of its own; it builds columns through Core's typed builders and ofCells and reads them through Column.cell / try…"
      "Conformance.columnOwnershipLaws",
      NotUsed
          "a pipeline that borrows (Vector.Unsafe.borrow) or adopts (Vector.adopt) column storage — no project here does either; tests/core-fable runs the family and its two Fable go-reds on Core's behalf"
      "Conformance.columnOwnershipLawsWith",
      NotUsed
          "the ownership law over a caller's own column draw — no project here borrows or adopts column storage (see columnOwnershipLaws)"
      // Spelled `…At` since Core 0.39 (Core Phase 507), taken under that name at the 0.40.2 raise.
      "Conformance.codecLawsAt",
      NotUsed
          "the premises a domain owes the Codec blocks for a Core Codec<'T> it builds — no project here builds a Core Codec<'T>; the tier's wire codecs are its generated layer and hand encoders, certified by the wire-format conformance corpus"
      // ---- arriving with the Core 0.40.2 raise (Phase 2286) ----
      // Phase 2327 — the tier ships the base-aware projection (`TreeOpFootprint.ofOpIn`), and this
      // family certifies it against the pure one at the tier's own reducer and ops.
      "Conformance.footprintInLawsAt",
      AdoptedAcross
          [ footprintInAtTest, "Conformance.footprintInLawsAt (.NET)"
            footprintInMoveTest, "Conformance.footprintInLawsAt (.NET, move family)"
            footprintInInsertTest, "Conformance.footprintInLawsAt (.NET, insert family, child-list law)"
            footprintInFableTest, "Conformance.footprintInLawsAt (Fable and Node)" ]
      "Conformance.seamRefusalLaws",
      NotUsed
          "the capability / pipeline / query / field-change / rejection seams' refusal documents read through Core's derived seam codecs — no project here reads or writes one of those seam documents; the tier's design-provider seam has its own codec, certified by the corpus's design/ family"
      // ---- the compute kit's families from its own ids (Fuaran.Compute 0.36.0 / 0.37.0) ----
      "Conformance.plannerLaws",
      NotUsed
          "a host pipeline planner — the tier evaluates through Fuaran.Compute.DataFrame.evalPipeline, whose planner is the producer's own, and ships no planner to hold to the as-written fold"
      "PipelineQueryConformance.laws",
      NotUsed
          "Fuaran.Compute.PipelineQuery's registered pipeline query — no shipped project here references the package (the Core Fable gate compiles it only because the compute conformance kit does)"
      "DeriveTypingConformance.laws",
      NotUsed
          "a host dataframe evaluator's derived-column typing — the tier ships no evaluator of its own and consumes the producer's (see transformLaws)" ]

// ---------------------------------------------------------------------------
//  the roster — by reflection over the PINNED kit
// ---------------------------------------------------------------------------

let private conformanceAssembly = typeof<Fuaran.Core.LawResult>.Assembly

/// The kit ships its law families from TWO assemblies since Core 0.32.0 (fuaran-core#257): the
/// families that read the dataframe layer moved to `Fuaran.Compute.Conformance`, which
/// carries a same-named forwarding `Conformance` module (so every `Conformance.<family>` key is
/// unchanged) and `IncrementalDelta`. A census that reflected over the kit's assembly alone would
/// see those families vanish and read the move as a removal. The second assembly is loaded by
/// name, as Core's own suite does (`KitRoster.assemblies`): an F# module has no `typeof`. Its
/// `DataFrameConformance` module is the forwards' HOME, not a roster key, and `lawModules` below
/// does not name it — Core re-keys to it only when the forwards go (its Phase 258).
let private computeConformanceAssembly =
    Assembly.Load(AssemblyName "Fuaran.Compute.Conformance")

let private conformanceAssemblies: Assembly list =
    [ conformanceAssembly; computeConformanceAssembly ]

/// The modules the kit publishes law entry points from. Mirrors Core's own census exactly, so the
/// two agree about what a "family" is; a module the kit stops shipping fails rather than silently
/// contributing nothing.
///
/// The compute kit's two modules of its own (`PipelineQueryConformance`, `DeriveTypingConformance`)
/// are in its roster from its 0.36.0 and 0.37.0, so they are named here too.
let private lawModules =
    [ "Conformance"
      "FoldConfluence"
      "IncrementalDelta"
      "WireNullTolerance"
      "StringEscapeVectors"
      "EncodingProfileVectors"
      "StoredIdentity"
      "PipelineQueryConformance"
      "DeriveTypingConformance"
      // From Core 0.36.0: the cross-pipeline parity table's laws.
      "ParityVectors"
      // From Compute 0.48.0 / 0.49.0 (the 0.50.1 pin raise, Phase 2755): the step-reads and the
      // knot-parameter families.
      "SchemaWalkReadsConformance"
      "KnotParamConformance" ]

/// Core's roster predicate, character for character — which is over the RETURN TYPE since the
/// 0.26.0 kit, not over the name shape.
///
/// The name-shape predicate this replaced matched `Laws` / `LawsWith` / `laws` / `lawsWith`, and
/// the kit's own roster records what that missed: `opAlgebra`, `reducer` and `compositionPilot`
/// answer with `LawResult list` and end in none of those four shapes, so every reader that
/// reflected over NAMES was blind to them — including two of the three families `certify` and
/// `certifyStream` are BUILT FROM. A name shape is a convention a family can escape by being
/// named well; answering with `LawResult list` is what a law family IS, which is why the kit
/// moved its own check to this rule and why the mirror here moves with it.
///
/// Measured at the 0.26.0 pin: this predicate and the kit's own `SampleAdequacy.census` agree on
/// all 63 families, in both directions. The name-shape one found 60.
let private lawResultList =
    typedefof<list<_>>.MakeGenericType [| typeof<Fuaran.Core.LawResult> |]

let private isLawEntry (m: MethodInfo) = m.ReturnType = lawResultList

let private shippedFamilies () : string list =
    let found =
        [ for moduleName in lawModules do
              let hosts =
                  conformanceAssemblies
                  |> List.collect (fun asm ->
                      // The compute kit's modules live in the `Fuaran.Compute` namespace from its
                      // 0.36.0 (its own package ids); the substrate kit's stay in `Fuaran.Core`.
                      [ "Fuaran.Core."; "Fuaran.Compute." ]
                      |> List.choose (fun ns ->
                          match asm.GetType(ns + moduleName) with
                          | Null -> None
                          | NonNull t -> Some t))

              if List.isEmpty hosts then
                  failtestf "the pinned kit no longer ships a module named %s" moduleName

              for t in hosts do
                  for m in t.GetMethods(BindingFlags.Public ||| BindingFlags.Static ||| BindingFlags.DeclaredOnly) do
                      if isLawEntry m then
                          yield moduleName + "." + m.Name ]

    // Two assemblies may each declare a module of one name — the forwards do exactly that — so a
    // key found twice is REFUSED rather than collapsed: two families under one key is the ambiguity
    // a caller's `Conformance.<family>` would resolve by reference order. Core's own roster check
    // refuses the same thing.
    let twice =
        found |> List.countBy id |> List.filter (fun (_, n) -> n > 1) |> List.map fst

    if not (List.isEmpty twice) then
        failtestf "these roster keys are declared by more than one module of the pinned kit: %A" twice

    List.sort found

/// A pinned kit's version, read from its assembly rather than hard-coded: the version decides
/// which families exist, so a report that named it from a literal could describe a kit that is not
/// the one the suite ran against.
let private versionOf (asm: Assembly) =
    match asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>() with
    | null -> string (asm.GetName().Version)
    | attr ->
        // `0.18.0+<sha>` — the build metadata moves with every Core build, so it is dropped: the
        // committed report must be stable across rebuilds of the same pinned version.
        attr.InformationalVersion.Split('+')[0]

let private kitVersion () = versionOf conformanceAssembly

/// The compute kit moves on its own version line (0.37.0 against Core's 0.34.0), so the report
/// names each pin rather than one number for both.
let private computeKitVersion () = versionOf computeConformanceAssembly

// ---------------------------------------------------------------------------
//  locating the checkout + reading the test sources
// ---------------------------------------------------------------------------

/// The repo root, found by climbing from the test binary. Identified by two files rather than one,
/// so a directory that merely happens to hold a `run.ps1` cannot be mistaken for it.
let private repoRoot =
    lazy
        (let rec climb (dir: DirectoryInfo option) =
            match dir with
            | None -> None
            | Some d ->
                if
                    File.Exists(Path.Combine(d.FullName, "run.ps1"))
                    && File.Exists(Path.Combine(d.FullName, "Fuaran.sln"))
                then
                    Some d.FullName
                else
                    climb (Option.ofObj d.Parent)

         match climb (Some(DirectoryInfo(AppContext.BaseDirectory))) with
         | Some root -> root
         | None ->
             // Never skip. A census that cannot read the sources it quantifies over would report a
             // fully-enrolled tier, which is the one answer it must never give by accident.
             failwith
                 "CoreConformanceCensus: could not locate the repo root above the test binary — the test sources could not be read, so the enrolment check has proved nothing.")

/// This file declares every family name as a string, so scanning it would find a "reference" to
/// each one. It is the declaration, not an adopter; excluded by name.
let private censusFileName = "CoreConformanceCensus.fs"

/// `//` line comments are stripped before scanning. Prose routinely names a law family
/// (`Conformance.hashFnLaws` in a header comment) and a mention is not a run; matching on comments
/// would make a doc edit fail the suite.
let private stripLineComments (text: string) =
    text.Split('\n')
    |> Array.map (fun line ->
        match line.IndexOf("//", StringComparison.Ordinal) with
        | -1 -> line
        | i -> line.Substring(0, i))
    |> String.concat "\n"

/// A project's DECLARED opt-out from the census (Phase 217): `<CoreConformanceCensusExemption>` in
/// its OWN `.fsproj`, whose value is the reason — the `FablePortabilityExemption` convention. The
/// case it exists for is `tests/core-fable`, the Fuaran.Core Fable gate this repository runs on
/// Core's behalf: it calls Core's law families to COMPILE them under Fable, which is not this tier
/// adopting them, and enrolling those calls would misstate the tier's coverage. A declaration, not
/// a name match, so the next such project says why in its own file and no list here grows.
///
/// `Ok None` — no declaration, the project is scanned. `Ok (Some reason)` — exempted.
/// `Error` — declared with an EMPTY reason, which must fail rather than exempt: an exemption that
/// carries no reason is exactly the unrecorded excusal the census exists to refuse.
let internal censusExemption (projectXml: string) : Result<string option, string> =
    let m =
        Regex.Match(
            projectXml,
            @"<CoreConformanceCensusExemption\s*>([^<]*)</CoreConformanceCensusExemption\s*>|<CoreConformanceCensusExemption\s*/>"
        )

    if not m.Success then
        Ok None
    else
        let reason = m.Groups[1].Value.Trim()

        if reason = "" then
            Error "declares <CoreConformanceCensusExemption> with no reason — state why, or remove the element"
        else
            Ok(Some reason)

/// Splits the conformance-referencing projects `(name, dir, projectXml)` into those the census
/// scans and those it exempts `(name, reason)`. An empty-reason declaration FAILS the whole census
/// here, naming the project, rather than exempting it.
let internal partitionByExemption (projects: (string * string * string) list) =
    let decided =
        projects
        |> List.map (fun (name, dir, xml) ->
            match censusExemption xml with
            | Ok None -> Choice1Of2 dir
            | Ok(Some reason) -> Choice2Of2(name, reason)
            | Error why -> failwithf "CoreConformanceCensus: %s %s" name why)

    (decided
     |> List.choose (function
         | Choice1Of2 d -> Some d
         | _ -> None)),
    (decided
     |> List.choose (function
         | Choice2Of2 e -> Some e
         | _ -> None))

/// Every test project that references the conformance kit, as `(projectDir, [ file, source ])`.
/// Discovered from the `.fsproj` files rather than named here, so a project that adopts a law
/// family in a later phase enters this scan with no edit.
///
/// TWO ROOTS since fuaran#1488. `src/*.Tests` is where the tier's Expecto suites live and was the
/// whole scan; `tests/*` is where the repo's non-Expecto law harnesses live (`fable-laws`, and its
/// two neighbours which reference no kit and are filtered out by the same predicate as everything
/// else). Extending the scan rather than exempting the new project is the smallest change that
/// keeps the census's second direction — a project that RUNS a family must carry a row naming a
/// test in THAT project — true of the whole repo instead of true of one directory.
let private conformanceTestProjects () =
    // `Path.GetFileName` is `string | null` under F# 10 nullness; a path from `GetDirectories`
    // always has one, so falling back to the whole path is unreachable rather than lenient.
    let leaf (p: string) =
        Path.GetFileName p |> Option.ofObj |> Option.defaultValue p

    let dirsUnder (root: string) (accept: string -> bool) =
        let full = Path.Combine(repoRoot.Value, root)

        if Directory.Exists full then
            Directory.GetDirectories full |> Array.filter (leaf >> accept)
        else
            [||]

    let referencing =
        Array.append
            (dirsUnder "src" (fun name -> name.EndsWith(".Tests", StringComparison.Ordinal)))
            (dirsUnder "tests" (fun _ -> true))
        |> Array.choose (fun dir ->
            let projects =
                Directory.GetFiles(dir, "*.fsproj") |> Array.map (fun p -> File.ReadAllText p)

            if
                projects
                |> Array.exists (fun text ->
                    text.Contains "Fuaran.Core.Conformance"
                    || text.Contains "Fuaran.Compute.Conformance")
            then
                Some(leaf dir, dir, String.concat "\n" projects)
            else
                None)
        |> Array.toList

    let scanned, exempted = partitionByExemption referencing

    // Printed on EVERY run, so an exemption stays visible rather than becoming a line nobody
    // re-reads — the posture the Fable stage takes for `FablePortabilityExemption`.
    for name, reason in exempted do
        printfn "[core-conformance census] EXEMPT %s — %s" name reason

    scanned
    |> List.toArray
    |> Array.map (fun dir ->
        let sources =
            Directory.GetFiles(dir, "*.fs")
            |> Array.filter (fun p -> leaf p <> censusFileName)
            |> Array.map (fun p -> leaf p, stripLineComments (File.ReadAllText p))

        leaf dir, sources)

/// The module aliases a source binds to the kit's law modules — `module CoreConf =
/// Fuaran.Core.Conformance` — plus the plain and fully-qualified spellings. Resolving aliases is
/// what keeps the scan from depending on any one file's naming habit.
let private aliasesFor (source: string) =
    let map = System.Collections.Generic.Dictionary<string, string>()

    for m in lawModules do
        map[m] <- m
        map["Fuaran.Core." + m] <- m
        // The compute kit's namespace from its 0.36.0.
        map["Fuaran.Compute." + m] <- m

    for m in Regex.Matches(source, @"module\s+([A-Za-z_][\w']*)\s*=\s*Fuaran\.(?:Core|Compute)\.([A-Za-z_][\w']*)") do
        let alias = m.Groups[1].Value
        let target = m.Groups[2].Value

        if List.contains target lawModules then
            map[alias] <- target

    map

/// Every `Module.fn` token in a source that resolves, through that source's aliases, to a public
/// entry point of the kit. Returns the canonical `Module.fn` spelling.
let private kitReferences (source: string) : Set<string> =
    let aliases = aliasesFor source

    Regex.Matches(source, @"\b([A-Za-z_][\w']*(?:\.[A-Za-z_][\w']*)*)\.([a-z][\w']*)\b")
    |> Seq.choose (fun m ->
        let qualifier = m.Groups[1].Value
        let fn = m.Groups[2].Value

        match aliases.TryGetValue qualifier with
        | true, target -> Some(target + "." + fn)
        | _ -> None)
    |> Set.ofSeq

// ---------------------------------------------------------------------------
//  the report
// ---------------------------------------------------------------------------

let private reportPath () =
    Path.Combine(repoRoot.Value, "docs", "core-conformance.md")

let private statusOf =
    function
    | Adopted _
    | AdoptedAcross _ -> "Adopted"
    | NotUsed _ -> "Not used"
    | SiblingHost _ -> "Sibling host"
    | CarriedBy _ -> "Carried by phase"

/// Every `(test, port)` pair a row claims. One for `Adopted`, several for `AdoptedAcross`, none
/// for the rest — so both directions' checks quantify over pairs and neither has to know which
/// case it is looking at.
let private adoptedPairs =
    function
    | Adopted(test, port) -> [ test, port ]
    | AdoptedAcross ports -> ports
    | NotUsed _
    | SiblingHost _
    | CarriedBy _ -> []

let private detailOf =
    function
    | Adopted(test, port) -> sprintf "`%s` — via `%s`" test port
    | AdoptedAcross ports ->
        ports
        |> List.map (fun (test, port) -> sprintf "`%s` — via `%s`" test port)
        |> String.concat "<br>"
    | NotUsed mechanism -> mechanism
    | SiblingHost host -> host
    | CarriedBy phase -> phase

// ---------------------------------------------------------------------------
//  Phase 1878 — the `Cases` column
// ---------------------------------------------------------------------------

/// The `Adopted` family keys whose adopting test runs IN THIS PROCESS
/// (`Fuaran.UI.Tests`, `CoreAdoptionTests.fs`) — the subset `LawCases` can measure, because
/// registration happens at THAT project's module initialisation. Every other `Adopted` /
/// `AdoptedAcross` row's test lives in a DIFFERENT test project's own process
/// (`Fuaran.UI.OpStream.Tests`, `Fuaran.UI.OpStream.Dag.Tests`, `Fuaran.UI.ServerDriven.Tests`,
/// `Fuaran.UI.FastPath.Tests`) — this run never executes it, so counting its cases here would be
/// invention, not measurement. Those rows read `—`, the same mark `NotUsed` / `SiblingHost` /
/// `CarriedBy` already use for "not measured by this run". Extending `LawCases` registration into
/// the four other projects is out of this phase's declared key files (`CoreConformanceCensus.fs` +
/// `CoreAdoptionTests.fs` alone) and is left as a named follow-on rather than attempted here.
///
/// A literal set, not a derived one: deriving "which project hosts this row's test" from the
/// existing reflection scan would let a family silently drop out of measurement the moment its
/// hosting file changes, with nothing red to say so. The guard test below keeps this list honest
/// against the census instead.
let private measuredHere: Set<string> =
    set
        [ "Conformance.witnessLaws"
          "Conformance.diffLaws"
          "Conformance.streamLaws"
          "Conformance.opAlgebra"
          "Conformance.containerLaws"
          "Conformance.keyedChildrenLawsAt"
          "Conformance.chainBreakReasonLaws"
          "Conformance.dagBreakReasonLaws"
          "Conformance.hashFnLaws"
          "Conformance.hashFnAdversarialLaws"
          // Phase 2308 — the memo engine's port (the FastPath port runs in its own process).
          "Conformance.memoLawsAt"
          "Conformance.memoSoundnessLawsAt"
          "Conformance.reducer"
          "Conformance.columnarOpLaws"
          "Conformance.columnarOpLawsWith"
          "Conformance.columnarValidatorLaws"
          "Conformance.aggregateParityLaws"
          "Conformance.aggregateNullSkipLaws"
          "Conformance.schemaWalkLaws"
          // Phase 2010 — the renderer's sanitisation floor (its Fable port runs in the law harness).
          "Conformance.sanitizeLawsAt"
          // Phase 2640 — the generated witness pair against Introspect's (GeneratedLayerTests.fs).
          "Conformance.witnessPairLawsAt" ]

/// The `Cases` cell for one row (roadmap-engine#619's contract): the count `LawCases` registered
/// for a family this process measures, `—` for a row nothing in `Fuaran.UI.Tests` runs (whether
/// because the tier does not adopt it, or because its adopting test lives in a different test
/// project's own process — see `measuredHere` above).
let private casesOf (family: string) =
    function
    | Adopted _
    | AdoptedAcross _ ->
        if Set.contains family measuredHere then
            LawCases.cell family
        else
            "—"
    | NotUsed _
    | SiblingHost _
    | CarriedBy _ -> "—"

/// The committed table. Deterministic by construction: rows sorted by family key, LF endings, and
/// no timestamp — a report that changed on every run could never be a drift guard.
let render (rows: (string * Adoption) list) : string =
    let sb = StringBuilder()
    let line (s: string) = sb.Append(s).Append('\n') |> ignore

    line "# Core-conformance census — the UI tier"
    line ""
    line "<!-- GENERATED by src/Fuaran.UI.Tests/CoreConformanceCensus.fs. Do not hand-edit: the"
    line "     suite regenerates this file and fails when the committed copy has drifted. -->"
    line ""

    line (
        sprintf
            "Every public law family the pinned `Fuaran.Core.Conformance` **%s** and `Fuaran.Compute.Conformance` **%s** ship, and how this repo answers for it."
            (kitVersion ())
            (computeKitVersion ())
    )

    line ""
    line "A family with no row fails the suite, and so does a row naming a family the pinned kit no"
    line "longer ships — enrolment is by name AND by reflection, and the two are checked against"
    line "each other. `Carried by phase` is an enrolment a named roadmap phase will flip to"
    line "`Adopted` when it ships."
    line ""
    // Phase 1878 — the `Cases` column (the roadmap-engine#619 contract).
    line "`Cases` is what the run that regenerated this file measured: the subject laws an adopting"
    line "test's run reported, times the iterations it was driven over. `vacuous (<dimension>)` names"
    line "a side of the family the sample never reached (the adequacy guard went red for it) rather"
    line "than a defect — `Conformance.containerLaws` reads this way by design, per the test that"
    line "adopts it. `—` marks a row nothing in THIS test project's process ran: `NotUsed` /"
    line "`SiblingHost` / `CarriedBy` rows, and — today — every `Adopted` row whose test lives in one"
    line "of this repo's OTHER test projects (`Fuaran.UI.OpStream.Tests`, `.OpStream.Dag.Tests`,"
    line "`.ServerDriven.Tests`, `.FastPath.Tests`, `.AiTools.Tests`), which this run never executes and so cannot"
    line "count without inventing a figure. Measuring those is a named follow-on, not a silent gap:"
    line "see the `measuredHere` set in `CoreConformanceCensus.fs`."
    line ""
    line "| Family | Status | Cases | Detail |"
    line "|---|---|---|---|"

    for family, adoption in rows |> List.sortBy fst do
        line (
            sprintf "| `%s` | %s | %s | %s |" family (statusOf adoption) (casesOf family adoption) (detailOf adoption)
        )

    line ""
    line "## Summary"
    line ""
    line "| Status | Families |"
    line "|---|---|"

    for status in [ "Adopted"; "Carried by phase"; "Not used"; "Sibling host" ] do
        let n = rows |> List.filter (fun (_, a) -> statusOf a = status) |> List.length
        line (sprintf "| %s | %d |" status n)

    line (sprintf "| **Total** | **%d** |" (List.length rows))

    sb.ToString()

// ---------------------------------------------------------------------------
//  the census tests
// ---------------------------------------------------------------------------

let private normaliseEol (s: string) = s.Replace("\r\n", "\n")

[<Tests>]
let tests =
    testList
        "Core conformance census (Fuaran.UI)"
        [

          // Phase 217 — the declared opt-out, proven in both directions over synthetic project
          // text, so the live scan's "nothing unexpected is exempted" is not the only evidence.
          testCase "an undeclared project is scanned; a declared one is exempted with its reason"
          <| fun _ ->
              let plain =
                  """<Project><ItemGroup><PackageReference Include="Fuaran.Core.Conformance" /></ItemGroup></Project>"""

              let declared =
                  """<Project><PropertyGroup><CoreConformanceCensusExemption>runs on Core's behalf</CoreConformanceCensusExemption></PropertyGroup></Project>"""

              let scanned, exempted =
                  partitionByExemption [ "a", "dir-a", plain; "b", "dir-b", declared ]

              Expect.equal scanned [ "dir-a" ] "the undeclared project is still scanned"
              Expect.equal exempted [ "b", "runs on Core's behalf" ] "the declared project is exempted, reason kept"

          testCase "an exemption with an empty or whitespace reason is refused, not honoured"
          <| fun _ ->
              for xml in
                  [ "<Project><PropertyGroup><CoreConformanceCensusExemption></CoreConformanceCensusExemption></PropertyGroup></Project>"
                    "<Project><PropertyGroup><CoreConformanceCensusExemption>   </CoreConformanceCensusExemption></PropertyGroup></Project>"
                    "<Project><PropertyGroup><CoreConformanceCensusExemption /></PropertyGroup></Project>" ] do
                  Expect.isError (censusExemption xml) "a reasonless exemption is an error"

                  Expect.throws
                      (fun () -> partitionByExemption [ "c", "dir-c", xml ] |> ignore)
                      "the census fails on it rather than exempting the project"

          testCase "the Core Fable gate declares its exemption and states why"
          <| fun _ ->
              let dir = Path.Combine(repoRoot.Value, "tests", "core-fable")
              let xml = File.ReadAllText(Path.Combine(dir, "CoreFable.fsproj"))

              match censusExemption xml with
              | Ok(Some reason) -> Expect.stringContains reason "Phase 217" "the reason names its deciding phase"
              | other -> failtestf "tests/core-fable should declare a census exemption with a reason, got %A" other

          testCase "every law family the pinned kit ships has exactly one census row"
          <| fun _ ->
              // The half a declaration structurally cannot do for itself: a declaration quantifies
              // over what it names, so a family nobody enrolled produces no finding at any grade.
              // Reflection is what closes it — a family Core ADDS arrives here as a failing row.
              let declared = census |> List.map fst |> Set.ofList
              let shipped = shippedFamilies ()

              let unclassified = shipped |> List.filter (fun f -> not (Set.contains f declared))

              Expect.isEmpty
                  unclassified
                  (sprintf
                      "these law families of the pinned kit have no census row — classify each as Adopted / NotUsed / SiblingHost / CarriedBy in CoreConformanceCensus.fs: %A"
                      unclassified)

          testCase "the census names no family the pinned kit no longer ships"
          <| fun _ ->
              // The other direction, and it matters for the same reason: a row for a family that
              // was renamed or removed reads as coverage while covering nothing.
              let shipped = shippedFamilies () |> Set.ofList

              let stale =
                  census |> List.map fst |> List.filter (fun f -> not (Set.contains f shipped))

              Expect.isEmpty stale (sprintf "these census rows name no family the pinned kit ships: %A" stale)

          testCase "the census carries no duplicate row and no empty reason"
          <| fun _ ->
              let names = census |> List.map fst

              Expect.equal
                  (List.length (List.distinct names))
                  (List.length names)
                  "a family classified twice could be classified two ways"

              for family, adoption in census do
                  let reason =
                      match adoption with
                      | Adopted(test, port) -> test + port
                      | AdoptedAcross ports -> ports |> List.map (fun (t, p) -> t + p) |> String.concat ""
                      | NotUsed mechanism -> mechanism
                      | SiblingHost host -> host
                      | CarriedBy phase -> phase

                  Expect.isTrue
                      (reason.Trim().Length > 6)
                      (sprintf
                          "%s carries no usable reason — the reason is what lets the next reader CHECK the classification rather than trust it"
                          family)

          testCase "the reflected roster agrees with the kit's own SampleAdequacy census"
          <| fun _ ->
              // Two independent enumerations of the same set: this file's reflection, and the kit's
              // own shipped `(family, adequacy)` declaration. They are built by different people for
              // different purposes, so a disagreement means one of them is describing a kit that is
              // not the pinned one — a finding, never something to paper over.
              let reflected = shippedFamilies () |> Set.ofList

              // Since 0.32.0 each of the kit's two packages declares its own share of the census
              // (fuaran-core#257), and the whole is their composition — Core's suite reads it the
              // same way (`KitRoster.census`).
              // Since Core 0.39 (Core Phase 507) a family's pinned-default SPELLINGS (`reconcileLaws`
              // for `reconcileLawsWith`, …) are public entry points the census keys under the `…With`
              // id alone, so reflection meets them and the kit declares them as spellings of a row.
              let kitDeclared =
                  (Fuaran.Core.SampleAdequacy.census @ Fuaran.Compute.DataFrameFamilies.census
                   |> List.map fst)
                  @ (Fuaran.Core.Families.families |> List.collect (fun f -> f.Spellings))
                  |> Set.ofList

              // `Expect.equal` against the empty list rather than `Expect.isEmpty`, so a failure
              // NAMES the families (isEmpty reports only that the list was not empty).
              Expect.equal
                  (Set.difference reflected kitDeclared |> Set.toList)
                  []
                  "families found by reflection that the kit's own SampleAdequacy census omits"

              Expect.equal
                  (Set.difference kitDeclared reflected |> Set.toList)
                  []
                  "families the kit's own SampleAdequacy census names that reflection does not find"

          testCase "every Adopted row names a test that still exists, reached through a referenced entry point"
          <| fun _ ->
              // A row naming a retired test is the census failing quietly: it reads as coverage,
              // and nothing runs. Both halves are checked — the test name, and the kit entry point
              // the row claims reaches it (several families are reached through `certify` rather
              // than by their own name, and that claim is checkable too).
              let projects = conformanceTestProjects ()

              for family, adoption in census do
                  // Every claimed port is checked on its own, in the project that holds it — a
                  // second port that were not checked would be a sentence rather than a claim.
                  for test, port in adoptedPairs adoption do
                      let hosting =
                          projects
                          |> Array.filter (fun (_, sources) ->
                              sources |> Array.exists (fun (_, text) -> text.Contains test))

                      Expect.isNonEmpty
                          hosting
                          (sprintf
                              "%s is enrolled against a test named \"%s\", which no source in a conformance-referencing test project contains"
                              family
                              test)

                      let portEntries =
                          Regex.Matches(port, @"\b([A-Za-z_][\w']*)\.([a-z][\w']*)\b")
                          |> Seq.map (fun m -> m.Groups[1].Value + "." + m.Groups[2].Value)
                          |> Set.ofSeq

                      let reachedHere =
                          hosting
                          |> Array.exists (fun (_, sources) ->
                              sources
                              |> Array.exists (fun (_, text) ->
                                  Set.intersect (kitReferences text) portEntries |> Set.isEmpty |> not))

                      Expect.isTrue
                          reachedHere
                          (sprintf
                              "%s is enrolled as reached through %s, but no source in the project holding \"%s\" references that entry point"
                              family
                              port
                              test)

          testCase "a test that runs a Core law family has an Adopted row for it in the same project"
          <| fun _ ->
              // The second direction, done mechanically rather than by convention. Enrolling by
              // string alone is exactly the class Core's own narrowing tripped on 2026-09-03: the
              // declaration and the code it describes drift apart in silence. So the sources are
              // read, the kit aliases resolved, and every law family a test project actually
              // references must carry an `Adopted` row naming a test in THAT project.
              let familySet = shippedFamilies () |> Set.ofList

              // A family may be adopted through more than one PORT (`AdoptedAcross`), each in its
              // own project, so the map holds every test a row names and the check below asks
              // whether THIS project holds one of them. Collapsing to a single test would refuse a
              // legitimate second port for living in the second project — which is the whole point
              // of the case.
              let adoptedTests =
                  census
                  |> List.map (fun (family, adoption) -> family, adoptedPairs adoption |> List.map fst)
                  |> List.filter (snd >> List.isEmpty >> not)
                  |> Map.ofList

              for projectName, sources in conformanceTestProjects () do
                  let referenced =
                      sources
                      |> Array.map (fun (_, text) -> kitReferences text)
                      |> Array.fold Set.union Set.empty
                      |> Set.filter (fun r -> Set.contains r familySet)

                  for family in referenced do
                      match Map.tryFind family adoptedTests with
                      | None ->
                          failtestf
                              "%s runs the law family %s but the census does not classify it as Adopted — enrol it with the test name, or the census is describing a tier it has not read"
                              projectName
                              family
                      | Some tests ->
                          Expect.isTrue
                              (tests
                               |> List.exists (fun test ->
                                   sources |> Array.exists (fun (_, text) -> text.Contains test)))
                              (sprintf
                                  "%s runs %s, but the census's Adopted row(s) name only %A, none of which live in this project"
                                  projectName
                                  family
                                  tests)

          testCase "the committed docs/core-conformance.md matches the rendered census"
          <| fun _ ->
              // The report is regenerated here and the committed copy asserted to have already
              // matched, so a stale doc is red and a fresh checkout that runs the suite recovers
              // it. Regenerating BEFORE asserting is deliberate: the repair for the red is already
              // on disk by the time the failure is read.
              let path = reportPath ()
              let rendered = render census

              let committed =
                  if File.Exists path then
                      Some(normaliseEol (File.ReadAllText path))
                  else
                      None

              Path.GetDirectoryName path
              |> Option.ofObj
              |> Option.iter (Directory.CreateDirectory >> ignore)

              File.WriteAllText(path, rendered)

              match committed with
              | None ->
                  failtestf "docs/core-conformance.md did not exist and has just been generated at %s — commit it" path
              | Some prior ->
                  Expect.equal
                      prior
                      (normaliseEol rendered)
                      "docs/core-conformance.md had drifted from the census; it has been regenerated in place — review and commit it"

          // -----------------------------------------------------------------
          //  Phase 1878 — the `Cases` column: every row this process CAN measure IS measured
          // -----------------------------------------------------------------

          testCase "every `measuredHere` family names a real Adopted or AdoptedAcross row"
          <| fun _ ->
              // Keeps the literal set honest against the census it describes: a family renamed or
              // dropped from `census` would otherwise leave a stale key in `measuredHere` with
              // nothing to check it.
              let adopted =
                  census
                  |> List.choose (fun (family, adoption) ->
                      match adoption with
                      | Adopted _
                      | AdoptedAcross _ -> Some family
                      | _ -> None)
                  |> Set.ofList

              let stale = measuredHere |> Set.filter (fun f -> not (Set.contains f adopted))

              Expect.isEmpty
                  stale
                  (sprintf "measuredHere names families with no Adopted/AdoptedAcross census row: %A" (Set.toList stale))

          testCase "every `measuredHere` family is measured by a registered LawCases run"
          <| fun _ ->
              Expect.isNonEmpty measuredHere "measuredHere is empty, so this check would prove nothing"

              let unmeasured =
                  measuredHere |> Set.filter (fun f -> List.isEmpty (LawCases.runsOf f))

              Expect.isEmpty
                  unmeasured
                  (sprintf
                      "these measuredHere families have no run registered through LawCases.adopt in CoreAdoptionTests.fs, so their Cases cell reads `unmeasured`: %A"
                      (Set.toList unmeasured))

          testCase "no LawCases run is registered for a family outside `measuredHere`"
          <| fun _ ->
              // The symmetric direction: a stray or mistyped family key in a LawCases.adopt call
              // registers a run the census will never read, silently — this catches it.
              let stray =
                  LawCases.families () |> List.filter (fun f -> not (Set.contains f measuredHere))

              Expect.isEmpty stray (sprintf "LawCases has runs registered for families outside measuredHere: %A" stray)

          testCase "an unregistered family reads `unmeasured`, never a count"
          <| fun _ -> Expect.equal (LawCases.cell "Conformance.noSuchFamily") "unmeasured" "ungraded, never a pass"

          testCase "every `measuredHere` row's rendered Cases cell is a count or `vacuous`, never `unmeasured`"
          <| fun _ ->
              // `unmeasured` is the one state that must never survive to a committed row for a
              // family this process CAN measure — that is exactly what 1878.C's guard is for.
              // `vacuous` is a legitimate, understood answer (containerLaws' own adopting test
              // asserts its adequacy guard IS red, by design), so it is accepted here, not failed.
              for family in measuredHere do
                  let cell = LawCases.cell family

                  let graded =
                      cell.StartsWith("vacuous", StringComparison.Ordinal)
                      || (cell |> Seq.forall Char.IsDigit && cell <> "")

                  Expect.isTrue graded (sprintf "%s renders `%s`, which grades nothing" family cell)

          testCase "the rendered table carries a `Cases` column, and every row has exactly four cells"
          <| fun _ ->
              let rendered = render census
              let lines = rendered.Split('\n')

              Expect.exists
                  lines
                  (fun l -> l.TrimStart().StartsWith("| Family | Status | Cases | Detail |"))
                  "the header row does not name a Cases column"

              let cellCount (line: string) =
                  line.Trim().Trim('|').Split('|') |> Array.length

              for family, adoption in census do
                  let row = sprintf "| `%s` |" family

                  match lines |> Array.tryFind (fun l -> l.StartsWith(row, StringComparison.Ordinal)) with
                  | None -> failtestf "no rendered row found for %s" family
                  | Some line ->
                      Expect.equal
                          (cellCount line)
                          4
                          (sprintf
                              "%s's rendered row does not have exactly four cells (Family/Status/Cases/Detail): %s"
                              family
                              line) ]
