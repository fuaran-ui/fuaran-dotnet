namespace Fuaran.UI.OpStream.Abstractions

open Fuaran.UI.Ops.Types

// ============================================================================
//  IOpStreamSink — the durable-append interface every concrete sink ships.
//
//  Concrete sinks live in companion packages:
//   - Fuaran.UI.OpStream.InMemory  — Dictionary-backed, ephemeral
//   - Fuaran.UI.OpStream.Sqlite    — Microsoft.Data.Sqlite-backed
//
//  Both implement the same interface; the v1 acceptance set exercises
//  them via interface-targeted Expecto so any future companion sink
//  (Postgres / Kafka / Event Store) wires into the same suite.
// ============================================================================

/// Why a codec could not read a stored document back (Phase 2065). The seams
/// that persist and replay — `IOpJsonCodec.DecodeOp`, `INodeJsonCodec.DecodeNode`
/// — return this typed value rather than a flattened string, so a refusal that
/// reaches a sink or a checkpoint still carries the decoder's code and path.
[<RequireQualifiedAccess>]
type CodecError =
    /// The decoder refused the document; its `DecodeError` intact.
    | Decode of Fuaran.UI.Ops.JsonDecode.DecodeError
    /// The document decoded, and the host's message mapper declined a payload
    /// in it (`TreeOp.mapMsg`).
    | Unmapped of Fuaran.UI.Ops.TreeOpMap.MapRefusal
    /// The codec does not read at all — an encode-only codec, named with the
    /// member it does not implement.
    | DecodeUnsupported of codec: string * mem: string

module CodecError =
    /// The one-line text of a refusal — byte-identical to the string each seam
    /// returned before it was typed: `CODE at 'path': message` for a decode
    /// refusal, `MapRefusal.render` for a mapper refusal, and
    /// `<codec> does not implement <member>` for an encode-only codec.
    let render (error: CodecError) : string =
        match error with
        | CodecError.Decode e -> Fuaran.UI.Ops.JsonDecode.DecodeError.render e
        | CodecError.Unmapped r -> Fuaran.UI.Ops.TreeOpMap.MapRefusal.render r
        | CodecError.DecodeUnsupported(codec, mem) -> sprintf "%s does not implement %s" codec mem

/// Raised by a sink whose codec refused a STORED document on read-back — the
/// sink cannot return a `Result` through its `Async<_>` contract, so the typed
/// refusal rides the exception (`Error`) beside the sink's own account of where
/// it was reading (`Context`). `Message` is `<context>: <rendered refusal>`.
exception CodecDecodeFailed of Context: string * Error: CodecError with
    override this.Message = sprintf "%s: %s" this.Context (CodecError.render this.Error)

/// Host-provided codec for `TreeOp<'Msg>` JSON serialisation. Sinks that
/// persist to text storage (Sqlite, future Postgres, etc.) take a codec
/// because closure-bearing typed ops cannot round-trip generically — the
/// `'Msg` shape is host-owned. Hosts that need integrity verification only
/// (no read-back) can use the `defaultEncodeOnly` factory and accept that
/// `Replay` will return decoder errors.
type IOpJsonCodec<'Msg> =
    abstract member EncodeOp: TreeOp<'Msg> -> string
    abstract member DecodeOp: string -> Result<TreeOp<'Msg>, CodecError>

module OpJsonCodec =
    /// Codec that encodes via `CanonicalJson.encodeOp` and rejects every
    /// decode. Useful for hosts that need durable hash-chain verification
    /// but never invoke `Replay`.
    let encodeOnly<'Msg> () : IOpJsonCodec<'Msg> =
        { new IOpJsonCodec<'Msg> with
            member _.EncodeOp op = CanonicalJson.encodeOp op

            member _.DecodeOp _ =
                Error(CodecError.DecodeUnsupported("OpJsonCodec.encodeOnly", "DecodeOp")) }

    // ── The reference codec (Phase 1587) ────────────────────────────────────
    //
    // `encodeOnly` above is the only codec this tier shipped, and it fails
    // every read — so a host that wanted a DURABLE, readable stream had to
    // write its own, and the decode half of that is the same structural
    // retyping of `TreeOp<obj>` onto its `'Msg` for every host. That retyping
    // is `TreeOp.mapMsg`, so the codec composing it belongs here too: a host
    // supplies ONE mapper and gets a round-tripping codec, instead of a copy
    // of the tier's own encoder/decoder pair.
    //
    // This pair was already written by hand twice in this repo's own test code
    // (the DAG and persistence law suites) before it was written anywhere a
    // consumer could reach it. Promoting it is the point.

    /// The reference codec: the tier's canonical encoder, and the tier's own
    /// decoder composed with `TreeOp.mapMsg mapper`.
    ///
    /// `mapper` answers, for one erased payload the decoder produced, which
    /// host message it is — or `None`, which refuses the decode BY NAME rather
    /// than putting a default message on the tree. `JsonDecode` replaces every
    /// closure it cannot carry with a constant returning the same `"<closure>"`
    /// sentinel it puts in `Action.Dispatch`, so a mapper total on that one
    /// value is total over every op this codec will ever be handed.
    ///
    /// Encoding is `'Msg`-invariant (`Action.Dispatch` emits `{"$type":
    /// "Dispatch"}` and nothing else — a message never reaches the wire), so
    /// the mapper affects only what a REPLAY hands back.
    let canonical<'Msg> (mapper: obj -> 'Msg option) : IOpJsonCodec<'Msg> =
        { new IOpJsonCodec<'Msg> with
            member _.EncodeOp op = CanonicalJson.encodeOp op

            member _.DecodeOp json =
                Fuaran.UI.Ops.JsonDecode.decodeOp json
                |> Result.mapError CodecError.Decode
                |> Result.bind (
                    Fuaran.UI.Ops.TreeOpMap.TreeOp.mapMsg mapper
                    >> Result.mapError CodecError.Unmapped
                ) }

    /// The ERASED reference codec — `canonical` at `'Msg = obj`, where the
    /// mapper is the identity and can never refuse. This is the pair a
    /// law suite or a `'Msg`-agnostic tool wants, and the one that was
    /// duplicated in test code.
    let canonicalObj () : IOpJsonCodec<obj> = canonical<obj> Some

    /// `canonical mapper`'s decode with the op's kept members (WIRE_FORMAT §15.8, Phase 2888):
    /// the tier's `JsonDecode.decodeOpKept`, its op retyped by `TreeOp.mapMsg mapper` and its
    /// slot carried as read. The encoding twin is `CanonicalJson.encodeOpKept`, which is
    /// `'Msg`-invariant as `EncodeOp` is. This is the op decoder the kept envelope paths
    /// (`StreamEntry.decodeKept`, `DagWire.decodeRecordKept`) take for a host's `'Msg`; the
    /// sinks persist `OpRecord`, whose op holds no slot, and keep `IOpJsonCodec`.
    let decodeOpKept<'Msg> (mapper: obj -> 'Msg option) (json: string) : Result<KeptOp<'Msg>, CodecError> =
        Fuaran.UI.Ops.JsonDecode.decodeOpKept json
        |> Result.mapError CodecError.Decode
        |> Result.bind (fun kept ->
            Fuaran.UI.Ops.TreeOpMap.TreeOp.mapMsg mapper kept.Op
            |> Result.mapError CodecError.Unmapped
            |> Result.map (fun op ->
                { Op = op
                  KeptMembers = kept.KeptMembers }))

/// The durable sink contract. All methods are `Async`; concrete sinks
/// implement either truly asynchronously (Sqlite I/O) or synchronously
/// inside `async { ... }` (InMemory). Sinks reject duplicate
/// `(StreamId, Sequence)` pairs as structural defects — the host should
/// query `LatestSequence` before assigning a new record's sequence.
type IOpStreamSink<'Msg> =
    /// Append `record` to its stream. Throws on duplicate
    /// `(StreamId, Sequence)`; otherwise returns when durability for the
    /// underlying sink has been achieved (in-process for InMemory; flushed
    /// for Sqlite).
    abstract member Append: record: OpRecord<'Msg> -> Async<unit>

    /// Return records for `streamId` whose sequence is in
    /// `[fromSequence, toSequence]` (inclusive on both ends), in ascending
    /// sequence order. Empty list if no records in range.
    abstract member Replay: streamId: string * fromSequence: int * toSequence: int -> Async<OpRecord<'Msg> list>

    /// Highest sequence number observed in `streamId`; `0` if the stream
    /// has no records yet. (Sequences begin at `1`.) A stream compacted through
    /// its head still reports the head's sequence, read from the checkpoint the
    /// compaction kept there (Phase 1937, D30) — never `0`.
    abstract member LatestSequence: streamId: string -> Async<int>

    /// Distinct stream ids the sink currently holds records for. Order
    /// unspecified.
    abstract member Streams: unit -> Async<string list>

// ============================================================================
//  Phase 1485 — the two contracts a durable port owes a consumer, as OPTIONAL
//  extension interfaces rather than as members on `IOpStreamSink<'Msg>`.
//
//  Why extensions. `IOpStreamSink<'Msg>` is a shipped public interface with
//  implementors outside this repo; adding an abstract member to it breaks every
//  one of them at compile time. `IOpStreamCheckpointSink<'Msg>` (Checkpoint.fs)
//  already established the shape here — inherit the base, add the members, let
//  a consumer type-test for the capability — and it is what makes this an
//  additive minor rather than a major.
//
//  Why two interfaces and not one. A compare-and-append and a keyed append are
//  independently implementable: a store that can compare a head cheaply may
//  carry no key index, and vice versa. Both sinks that ship here implement
//  both; a third-party sink is not made to claim what it does not do.
// ============================================================================

/// What an accepted append yields to the caller: the address of the record now
/// in the stream, and its chain hash. Deliberately NOT the whole `OpRecord` —
/// a receipt is what a retry compares against, and the record it names is
/// already recoverable by `Replay` at this address.
type AppendReceipt =
    { StreamId: string
      Sequence: int
      Hash: string }

/// The outcome of a compare-and-append. `StaleHead` NAMES the head the store
/// actually holds, which is the part `IOpStreamSink.Append`'s throwing
/// duplicate-sequence guard could never give a caller: a retry loop can rebuild
/// its record against `actual` without a second round trip, and a conflict is a
/// value rather than an exception.
[<RequireQualifiedAccess>]
type CasAppendOutcome =
    | Appended of receipt: AppendReceipt
    | StaleHead of expected: string * actual: string

/// The outcome of a keyed append. Both cases carry the SAME receipt for one
/// invocation key — that is the contract — and the discriminator says whether
/// this call is what persisted it. A caller that only wants the address can
/// ignore the discriminator; a caller that wants to know whether it was the
/// writer has it without inspecting the store.
[<RequireQualifiedAccess>]
type KeyedAppendOutcome =
    | Appended of receipt: AppendReceipt
    | Duplicate of receipt: AppendReceipt

/// Extension of `IOpStreamSink<'Msg>` adding a typed compare-and-append.
/// Existing `IOpStreamSink<'Msg>` consumers and implementors are unaffected
/// (Stability impact = additive minor bump).
type IOpStreamCasSink<'Msg> =
    inherit IOpStreamSink<'Msg>

    /// The chain hash of the record at `LatestSequence`, or
    /// `HashChain.genesisPreviousHash` when the stream is empty. A stream
    /// compacted through its head reports the hash that record had, read from
    /// the checkpoint the compaction kept at the head (Phase 1937, D30). This is the
    /// value a caller passes as `expectedHead` below, and the value
    /// `CasAppendOutcome.StaleHead` reports as `actual`.
    abstract member Head: streamId: string -> Async<string>

    /// Append `record` ONLY IF the stream's current head is `expectedHead`.
    ///
    /// At the true head this is exactly `Append` plus a receipt. At a stale head
    /// NOTHING is persisted and `StaleHead (expectedHead, actual)` is returned.
    /// The head compared is the one `Head` reports, so a well-formed caller
    /// passes the same value it put in `record.PreviousHash`.
    ///
    /// The no-expectation path is unchanged: `Append` still takes no head and
    /// still THROWS on a duplicate `(StreamId, Sequence)`. A duplicate sequence
    /// reached through `AppendIf` at a matching head is the same structural
    /// defect and throws for the same reason — it is not a stale head, and
    /// reporting it as one would tell the caller to retry a record that is
    /// already there.
    abstract member AppendIf: record: OpRecord<'Msg> * expectedHead: string -> Async<CasAppendOutcome>

/// Extension of `IOpStreamSink<'Msg>` adding a keyed, receipt-returning append —
/// the retry contract. Existing consumers and implementors are unaffected
/// (Stability impact = additive minor bump).
type IOpStreamKeyedSink<'Msg> =
    inherit IOpStreamSink<'Msg>

    /// Append `record` under `invocationKey`, scoped to `record.StreamId`.
    ///
    /// The FIRST call for a key persists the record and returns
    /// `Appended receipt`. Every later call for the same `(StreamId,
    /// invocationKey)` persists NOTHING and returns `Duplicate receipt` — the
    /// same receipt, naming the record the first call produced, whatever the
    /// second call's `record` says. That asymmetry is deliberate: a retry is
    /// recognised by its key, and a caller that rebuilt the record after a lost
    /// acknowledgement (a fresh timestamp, a re-derived sequence) must still be
    /// told about the record it already has, not given a second one.
    ///
    /// The key is opaque to the sink. Choosing one that separates genuinely
    /// distinct invocations is the caller's contract, exactly as it is for
    /// Core's `keyOf` projection.
    abstract member AppendKeyed: record: OpRecord<'Msg> * invocationKey: string -> Async<KeyedAppendOutcome>

// ============================================================================
//  Phase 1525 — two further OPTIONAL extension interfaces, on exactly the
//  reasoning Phase 1485 recorded above: `IOpStreamSink<'Msg>` is shipped and
//  implemented outside this repo, so a new abstract member on it breaks every
//  implementor at compile time. A sink claims what it can do; nothing is made
//  to claim what it does not.
// ============================================================================

/// Extension of `IOpStreamSink<'Msg>` adding an ATOMIC multi-record append.
///
/// The shape a segment import needs. Appending a bundle record-by-record leaves
/// a partial stream behind when the tenth of twenty appends fails — and the
/// import's own collision guard ("refuse a scope whose stream already holds
/// records") then makes the retry impossible, so a transient failure becomes a
/// permanently unimportable bundle. One transaction removes the state that
/// causes that: either every record is in the stream or none is.
///
/// `AppendAll` is `Append`'s contract over a list: the records must be
/// contiguous and chain-linked from the stream's current head, the same
/// admission the sink applies to a single append applies to each in turn, and a
/// refusal of ANY record leaves the stream exactly as it was.
type IOpStreamBatchSink<'Msg> =
    inherit IOpStreamSink<'Msg>

    /// Append every record in `records`, in list order, atomically. An empty
    /// list is a no-op. Throws — leaving the stream untouched — if any record is
    /// refused.
    abstract member AppendAll: records: OpRecord<'Msg> list -> Async<unit>

/// Extension of `IOpStreamSink<'Msg>` adding an ATOMIC retention step.
///
/// Compaction is two deletions — the ops at or below a retained checkpoint, and
/// the checkpoints before it — and running them as two independent statements
/// has a window between them in which the ops are gone and the checkpoints that
/// justified removing them are not yet. A reader in that window sees a stream
/// whose surviving records begin above a checkpoint that still claims to cover
/// them. One call closes it.
type IOpStreamCompactSink<'Msg> =
    inherit IOpStreamSink<'Msg>

    /// Remove the ops with `Sequence <= throughSequence` AND the checkpoints
    /// with `Sequence < throughSequence`, in one atomic step. Returns
    /// `(opsRemoved, checkpointsRemoved)`.
    ///
    /// The invocation keys of the removed records are KEPT (Phase 1937, D30,
    /// reversing Phase 1525 L-A15): a retried keyed append whose first attempt
    /// landed below the boundary answers `Duplicate` with that attempt's receipt
    /// rather than writing the op twice. Removing the head record is refused
    /// unless a checkpoint at the head holds the boundary.
    abstract member Compact: streamId: string * throughSequence: int -> Async<int * int>

// ============================================================================
//  SinkCapabilities — the ONE place a sink is asked what it can do.
//
//  Every extension interface above is optional, so a consumer that wants one
//  has to ask a concrete sink whether it implements it. On .NET that is a type
//  test. **Under Fable it is not**: `:? ISomeInterface` does not compile —
//  `error FABLE: Cannot type test (evals to false)` — because the JS runtime
//  carries no interface identity to test against.
//
//  So the probe lives here, fenced ONCE, rather than at each of the three call
//  sites that need it. Under Fable every probe answers `None`, and the callers
//  take their non-extension path. That is a real reduction in what a Fable host
//  gets from the convenience wrappers, and it is stated rather than hidden:
//  a Fable host that HOLDS a capable sink reaches the contract by naming it —
//  the `*With` entry points take the extension interface directly and work
//  identically on both pipelines, because passing a value of an interface type
//  is not a type test.
// ============================================================================

module SinkCapabilities =

    /// The sink's compare-and-append, if it has one. `None` under Fable —
    /// always, whatever the sink is. See the note above.
    let tryCas<'Msg> (sink: IOpStreamSink<'Msg>) : IOpStreamCasSink<'Msg> option =
#if FABLE_COMPILER
        ignore sink
        None
#else
        match sink with
        | :? IOpStreamCasSink<'Msg> as cas -> Some cas
        | _ -> None
#endif

    /// The sink's atomic batch append, if it has one. `None` under Fable.
    let tryBatch<'Msg> (sink: IOpStreamSink<'Msg>) : IOpStreamBatchSink<'Msg> option =
#if FABLE_COMPILER
        ignore sink
        None
#else
        match sink with
        | :? IOpStreamBatchSink<'Msg> as batch -> Some batch
        | _ -> None
#endif

    /// The sink's atomic retention step, if it has one. `None` under Fable.
    let tryCompact<'Msg> (sink: IOpStreamSink<'Msg>) : IOpStreamCompactSink<'Msg> option =
#if FABLE_COMPILER
        ignore sink
        None
#else
        match sink with
        | :? IOpStreamCompactSink<'Msg> as compactable -> Some compactable
        | _ -> None
#endif
