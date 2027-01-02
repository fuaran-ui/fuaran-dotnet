module Fuaran.UI.Ops.JsonDecode

// ============================================================================
//  Structural decoder for the canonical-JSON wire form
//  produced by `Fuaran.UI.OpStream.Abstractions.CanonicalJson.encodeNode` /
//  `encodeOp`. Reverses the algorithm pinned in
//  `docs/migrations/12-E-0-json-decoder.md` (algorithm mirrors the encoder
//  pinned in `docs/migrations/12-Z-op-stream.md`).
//
//  Strategic position. Three downstream consumers:
//   - AI-emission Gate 1 entry point: parse the
//     AI's emitted JSON via `decodeNode`; failure flows to the eval's
//     `parse-failed` outcome carrying the structured `DecodeError`.
//   - Visual catalog AI-eval-input mode: backing decoder
//     for the `?ai-eval=1` JSON paste mode.
//   - Downstream AI-driving-the-UI consumer (in a separate sibling tier):
//     decode + apply + replay round-trip against the persistent op stream.
//
//  Module placement specified `Fuaran/src/Fuaran.UI/JsonDecode.fs`,
//  but `decodeOp` consumes `TreeOp<'Msg>` which lives in this package
//  (`Fuaran.UI.Ops`), which already depends on `Fuaran.UI`. Co-locating the
//  decoder in `Fuaran.UI` would close a project-reference cycle. Placing it
//  here mirrors where the encoder sits relative to both packages:
//  `Fuaran.UI.OpStream.Abstractions` sits above both `Fuaran.UI` and
//  `Fuaran.UI.Ops`, owns `encodeNode` + `encodeOp`; the decoder is the
//  inverse and needs the same access. The §4l down-shift portability
//  story is preserved — Fable-only consumers who only need typed-tree
//  construction don't pull the decoder; consumers who already consume
//  `Fuaran.UI.Ops` for `Apply.apply` get the decoder at the same tier they
//  already pay for. See `docs/migrations/12-E-0-json-decoder.md` "Module
//  placement" for the discarded alternatives.
//
//  Storage-shape erasure. Produces `Node<obj>` / `TreeOp<obj>` — the
//  storage-shape direction pinned in `docs/migrations/12-Z-op-stream.md`.
//  Typed callers (downstream AI consumer + module) re-attach a real `'Msg`
//  via their `moduleMsgDecoder: JVal -> 'Msg`.
//
//  Closure / opaque sentinels. Fields the encoder rendered as
//  `"<closure>"` decode to placeholder closures returning the sentinel
//  string (or `Action.Chain []` for callback slots that expect an
//  `Action<obj>`); `"<opaque>"` payloads decode to `box "<opaque>"`. The
//  decoder MUST NOT attempt to reconstruct the original CLR type.
//
//  Object-key order tolerance. The encoder Ordinal-sorts keys; this
//  decoder accepts any source order — the structural shape is what
//  matters, not the bytes. Symmetric: encoder enforces order, decoder
//  accepts any order.
//
//  Number-edge handling. `"NaN"` / `"Infinity"` / `"-Infinity"` string
//  sentinels decode back to the IEEE-754 special values for float fields.
//  Fable.SimpleJson surfaces every number as `JNumber float`; integer
//  slots truncate via `int` and the round-trip is exact for the int-range
//  subset.
//
//  Forward-coupling rule (load-bearing). Adding a new `NodeKind` / `Spec`
//  / `TreeOp` case MUST update this decoder in the
//  same commit — a missing case becomes an `UNKNOWN_DU_CASE` defect at
//  runtime rather than a compile-time error (the decoder consumes JSON,
//  not the F# DU). Same forward-coupling the canonical-JSON encoder
//  carries; both move together.
//
//  Fable-compatible. No reflection, no `System.Text.Json` (server-only),
//  no `Newtonsoft.Json`. The JSON-syntax parser is this file's own (see
//  "JSON AST + parser" below for why it is not the substrate's).
// ============================================================================

// F# 10 nullness (FS3261) fires throughout the obj-erasure seam: every
// `box`ed primitive flows through `obj | null` and the decoder's return
// shapes (`Node<obj>`, `TreeOp<obj>`) erase nullability at the boundary
// the way `Fuaran.fs`'s `Column.erase` does. The whole file IS the
// type-erasure surface — `decodeObj` / `decodeJVal` /
// `bindingGeneric<obj>` all box arbitrary JSON shapes into typed obj
// slots. Scope-localising `#nowarn "3261"` would require ~15 paired
// brackets across mutually-recursive groups; the renderer takes
// `<Nullable>disable</Nullable>` for similar pre-nullness library reasons.
// File-scope suppression here, justified by the seam.
#nowarn "3261"

open System
open Fuaran.Core
open Fuaran.Compute
open Fuaran.UI.Types
open Fuaran.UI.KindPolicy
open Fuaran.UI.Ops.Types

// The agreement test (`Fuaran.UI.Tests/GeneratedLayerTests.fs`, WIRE_FORMAT §20.1)
// reads `tryParseUnder`, the one internal member of this module (Phase 2286).
[<assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Fuaran.UI.Tests")>]
// The canonical writer reads `Coerce.staticValue` to write a `ReplaceBinding`'s `Static` value
// as carried (Phase 2944), and to drop its `State` default still holding a null (Phase 2953).
[<assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Fuaran.UI.OpStream.Abstractions")>]
do ()

// ─── DecodeError surface ─────────────────────────────────────────────────

/// Stable AI-friendly discriminator for decode-time failures. The string
/// form (rendered via `DecodeErrorCode.toString`) lands in `DecodeError.Code`
/// and is what Gate 1 pattern-matches on.
[<RequireQualifiedAccess>]
type DecodeErrorCode =
    /// JSON syntax violation (surfaced by the underlying parser).
    | INVALID_JSON
    /// Required object key absent.
    | MISSING_FIELD
    /// Object value present but wrong JSON kind under the key
    /// (e.g. string where object expected, array where string expected).
    | WRONG_TYPE
    /// `"$type"` discriminator value not recognised for the DU position.
    | UNKNOWN_DU_CASE
    /// Top-level `"kind"` discriminator not a recognised node kind — i.e. not
    /// one of the flat Layout / Display / Input / Visualisation primitives nor
    /// one of the structural kinds (WIRE_FORMAT §3.2). `knownNodeKinds` below
    /// is the enumeration; this comment deliberately does not restate it.
    | WRONG_NODE_KIND
    /// `"id"` field present but empty — same defect
    /// `PreEmitValidate.EmptyNodeId` catches downstream after apply.
    | EMPTY_NODE_ID
    /// A `Fuaran.UI.WireLimits` resource limit was exceeded (WIRE_FORMAT §21):
    /// node nesting past `MaxDepth`, JSON nesting past `MaxJsonDepth`, a string
    /// past `MaxStringLength`, or an array / object past `MaxArrayLength`.
    ///
    /// Phase 781. Its whole purpose is that this is an ERROR rather than a
    /// `StackOverflowException` — which .NET cannot catch, so past that point
    /// no envelope of any code can be returned at all. The `Message` names the
    /// limit and the observed value so a repairing author knows which bound to
    /// come back under.
    | LIMIT_EXCEEDED
    /// The document names a kind the HOST'S DECLARED decode policy does not
    /// admit (WIRE_FORMAT §23). Phase 1020.
    ///
    /// Deliberately distinct from `WRONG_NODE_KIND`, which says the vocabulary
    /// has no such kind. This one says the kind exists and THIS DEPLOYMENT does
    /// not take it — a different fact with a different remedy, and conflating
    /// them would send a repairing author to invent a spelling that is already
    /// correct. It is also the reason the code exists at all rather than reusing
    /// the older one: a refusal that cannot be told apart from a malformed
    /// emission is not an auditable event.
    ///
    /// Raised ONLY when a host supplied a narrowing policy. With no policy the
    /// code is unreachable, which is what keeps §22's "a decoder owes nothing"
    /// true of the default decoder.
    | KIND_NOT_ADMITTED
    /// A streamed emission (`Streaming.decodeStream`) carried no frames at all —
    /// not even the skeleton root. Phase 2065: the frame-protocol refusals
    /// join this vocabulary rather than riding ad-hoc strings beside it.
    | STREAM_EMPTY
    /// The first streamed frame carried a `ParentId`; it must be the skeleton
    /// root.
    | STREAM_NO_SKELETON
    /// A streamed frame after the first omitted its `ParentId`; only the
    /// skeleton root may.
    | STREAM_ORPHAN_SKELETON

module DecodeErrorCode =
    let toString (code: DecodeErrorCode) : string =
        match code with
        | DecodeErrorCode.INVALID_JSON -> "INVALID_JSON"
        | DecodeErrorCode.MISSING_FIELD -> "MISSING_FIELD"
        | DecodeErrorCode.WRONG_TYPE -> "WRONG_TYPE"
        | DecodeErrorCode.UNKNOWN_DU_CASE -> "UNKNOWN_DU_CASE"
        | DecodeErrorCode.WRONG_NODE_KIND -> "WRONG_NODE_KIND"
        | DecodeErrorCode.EMPTY_NODE_ID -> "EMPTY_NODE_ID"
        | DecodeErrorCode.LIMIT_EXCEEDED -> "LIMIT_EXCEEDED"
        | DecodeErrorCode.KIND_NOT_ADMITTED -> "KIND_NOT_ADMITTED"
        | DecodeErrorCode.STREAM_EMPTY -> "STREAM_EMPTY"
        | DecodeErrorCode.STREAM_NO_SKELETON -> "STREAM_NO_SKELETON"
        | DecodeErrorCode.STREAM_ORPHAN_SKELETON -> "STREAM_ORPHAN_SKELETON"

/// AI-recoverable decode-time failure. Mirrors the §4d AI-recovery JSON
/// envelope vocabulary from `Fuaran.UI.Ops.ErrorRender` so eval gate-1
/// failures stay in the same shape downstream consumers (gates 2/3/4 +
/// AI-driving-the-UI consumer) read.
type DecodeError =
    { Code: string
      Path: string
      Message: string
      ExpectedShape: string option }

/// The defect sink (WIRE_FORMAT §29; Phase 1935). While a node decode is in
/// flight, every `DecodeError` this module constructs is appended here, and the
/// entry point turns what the walk collected into the canonically ordered defect
/// list. That is why the node decoder can report EVERY independent defect without
/// a second decoder: its member decodes already run independently of one another
/// (each member of an object is decoded on its own, and the first error is only
/// PICKED at the combine), so the errors a walk constructs are exactly the
/// defects it can establish — provided a decode that is tried and abandoned
/// (a speculative parse whose error is swallowed) does not leave its error
/// behind, which `quietly` below guarantees at every such site.
///
/// Per THREAD on .NET: a server decodes concurrently, and a document's defects
/// must never land in another document's list. Null when no collecting decode is
/// in flight, which is every call outside the node entry points — constructing
/// an error then costs nothing extra.
///
/// This sink is also why this module is not (yet) a policy layer over the
/// generated `Fuaran.UI.Generated.dec*` decoders, which was the plan (Phase 672's
/// seam; Phase 2040 measured it). The generated decoders are `Result.bind`
/// chains that stop at the first defect and expose one whole-node entry, so a
/// layer above them could keep the sentences and the aliases but not the §29
/// list, nor the first entry of it on every document. The generator now emits
/// defect-collecting, per-spec decoders on request (fuaran-core#377), and since
/// the Core pin carries fuaran-core#460 they compile against this vocabulary.
/// Since fuaran-core#541 (Core 0.39.0) they read every node, non-generic union,
/// record and kind spec through one overridable record, `CollectingDecoders`,
/// so a host decoder at one of those types applies at every depth. Phase 2344
/// found the record closed where most of this module's policy is applied per
/// type (the §3.6 static unwrap in every scalar reader, each enumeration's
/// lenient aliases, the binding readings and checks, the null reading). Since
/// fuaran-core#562 (Core 0.41.0, Core D230) the record holds those positions
/// too: a field per enumeration, one per JSON scalar, a generic seam for
/// `Binding`, and `Absent`, asked at every declared member an object does not
/// carry, which is where a member null this module reads is answered by its
/// position. So every position is now reachable, and since Phase 2639 this
/// module moves onto it a family of kind specs at a time (the policy record,
/// `policy`, beside `decodeDisplayKind`), each family's hand structure deleted as
/// it moves. The sink is unchanged by it: a moved spec's refusals are constructed
/// at the call site, at their full path, by `Bridge.decodeAt`. The tests pinning
/// these facts are in `GeneratedLayerTests` ("structural substrate", "collecting
/// derivation", "the types a host overrides", "the positions this decoder's
/// policy needs"), and every verdict is held by the parity harness
/// (`tests/decoder-parity/`).
//
// Under Fable the slot is a plain static: a JS host runs one decode at a time on
// its one thread, so a plain static IS per-thread there (Phase 2064 checked it).
#if FABLE_COMPILER
type private DefectSink() =
    static let mutable current: ResizeArray<DecodeError> = null

    static member Current
        with get () = current
        and set (v: ResizeArray<DecodeError>) = current <- v
#else
type private DefectSink =
    [<System.ThreadStatic; DefaultValue>]
    static val mutable private current: ResizeArray<DecodeError>

    static member Current
        with get () = DefectSink.current
        and set (v: ResizeArray<DecodeError>) = DefectSink.current <- v
#endif

module DecodeError =
    /// Construct a `DecodeError` from the typed code + path + message.
    let create (code: DecodeErrorCode) (path: string) (message: string) (expectedShape: string option) : DecodeError =
        let e =
            { Code = DecodeErrorCode.toString code
              Path = path
              Message = message
              ExpectedShape = expectedShape }

        let sink = DefectSink.Current

        if not (isNull sink) then
            sink.Add e

        e

    /// The one-line rendering a codec seam prints for a refusal —
    /// `CODE at 'path': message`. Phase 2065: the seams keep the typed
    /// `DecodeError` and render it only where text is wanted, through this one
    /// function, rather than flattening it to this string at the boundary.
    let render (error: DecodeError) : string =
        sprintf "%s at '%s': %s" error.Code error.Path error.Message

// ─── The work meter (Phase 2328) ─────────────────────────────────────────
//
// What one decode COST, read off the parser rather than off a clock. A
// wall-clock reading of a decode measures the machine as much as the decoder: a
// slow-but-correct refusal on a loaded host and a genuinely runaway one look the
// same on a stopwatch. The parser's own counts do not: the same input parses the
// same values, scans the same units and reaches the same depth on every machine,
// so a bound stated over them is a verdict two machines agree on. The decoder
// fuzz bounds each input by this meter (its time reading is advisory only).
//
// The meter is OFF unless a caller asks: `DecodeWork.measure` installs a counter
// for the duration of one call, and each parse adds its own totals to it once,
// at its end, so an unmetered decode pays one null test per parse and nothing per
// value. Same per-thread slot as the defect sink above, for the same reason.

/// The work the decodes inside one `DecodeWork.measure` call did, summed over
/// every parse they ran — a recovery gate that re-parses candidate documents adds
/// each candidate's parse.
type DecodeWork =
    {
        /// JSON values the parser read (every object, array, string, number,
        /// literal and member value).
        Steps: int64
        /// UTF-16 units handed to the parser — the document's length, once per
        /// parse.
        Units: int64
        /// The deepest composite nesting at which any parse read a value (the
        /// number of `{` and `[` enclosing it, WIRE_FORMAT §21.1's count).
        MaxNesting: int
        /// How many documents were parsed.
        Parses: int
    }

[<AllowNullLiteral>]
type private WorkCounter() =
    member val Steps = 0L with get, set
    member val Units = 0L with get, set
    member val MaxNesting = 0 with get, set
    member val Parses = 0 with get, set

#if FABLE_COMPILER
type private WorkMeter() =
    static let mutable current: WorkCounter = null

    static member Current
        with get () = current
        and set (v: WorkCounter) = current <- v
#else
type private WorkMeter =
    [<System.ThreadStatic; DefaultValue>]
    static val mutable private current: WorkCounter

    static member Current
        with get () = WorkMeter.current
        and set (v: WorkCounter) = WorkMeter.current <- v
#endif

module DecodeWork =
    /// Run `f` with the meter on and return its result with the work every
    /// decode inside it did. A nested `measure` meters its own call only, and
    /// the outer one resumes afterwards without the inner call's work.
    let measure (f: unit -> 'a) : 'a * DecodeWork =
        let outer = WorkMeter.Current
        let counter = WorkCounter()
        WorkMeter.Current <- counter

        let result =
            try
                f ()
            finally
                WorkMeter.Current <- outer

        result,
        { Steps = counter.Steps
          Units = counter.Units
          MaxNesting = counter.MaxNesting
          Parses = counter.Parses }

// ─── JSON AST + the parse through Core ───────────────────────────────────
//
// This decoder reads wire text through the substrate's parser, Core's token
// reader (`Fuaran.Core.Reader`, fuaran-core#467), under this host's own §21
// values — and carries no JSON parser of its own (Phase 2286, closing the
// WIRE_FORMAT §20.1 declaration this host carried as its worked example).
//
//  1. §21 stays this host's to enforce, with its own numbers. Core states no
//     wire's limits (Core DECISIONS D84, refined by D159); it takes a limits
//     record and enforces it ON THE WAY DOWN, before the recursion or the
//     allocation each bound guards, and reports a breach as a typed
//     `LimitExceeded` at the breach's path, never as malformed JSON. The values
//     passed are `Fuaran.UI.WireLimits`', so the protocol numbers are unchanged.
//  2. §20.2 has one answer per row: the reading is Core's grammar, proved to
//     rebuild Core's strict parse (`proofs/JsonParse.fst`,
//     `reader_rebuilds_the_parse`), so every entry point of this host — the
//     policy decoder here and the IDL-generated structural layer — answers each
//     row the same way (fuaran-dotnet DECISIONS D19 and D21 record row 7 and the
//     non-canonical integer past 2^53, both Core's refusals).
//  3. `JVal` has no null, and this decoder's answer to a null depends on where
//     it stands: read-compat at some slots (a `Static` value, a pre-429 list),
//     `WRONG_TYPE` at the null's own path in a rule-12 payload — both pinned by
//     the corpus (`lenient/`, `reject/reject-null-*`). So the reading meets each
//     `null` token through `Reader.peek`, reads it on this host's rule
//     (`Reader.readNull`) and builds `JNull`, and the decoder above keeps
//     choosing the answer by position. No null is refused or erased by the parse.
//
// A caller that already holds a `JVal` enters through the `JVal` entry points
// (`decodeNodeJVal` / `decodeNodeObjJVal` / `decodeOpJVal`), which lower the
// value into this AST without a render.

type private Json =
    | JNull
    | JBool of bool
    | JNumber of float
    | JString of string
    | JArray of Json list
    | JObject of Map<string, Json>

// ─── Phase 2880 — the read log: which members a decode read (WIRE_FORMAT §15.8) ───
//
// A member a decoder never reads is undeclared, and it is KEPT. Every closed-table object
// the decoder opens goes through `requireObject` or a field helper below, and every member
// it reads goes through those helpers, so the log holds, per opened object (by reference),
// the names read. When a node has decoded, `keptMembersOf` walks the node's own JSON: an
// unread member of an opened object is kept at its path inside the node. A map-typed
// object (`requireMap`) holds entries, never members, so all of its keys count as read; an
// object no helper opened (a rule-12 payload, carried whole by its own slot) is not walked;
// and a child node's object is the child's, with its own slot.
//
// Under Fable the slot is a plain static, as `DefectSink`'s is.
[<AllowNullLiteral>]
type private ReadLog() =
    member val Opened =
        System.Collections.Generic.Dictionary<obj, System.Collections.Generic.HashSet<string>>(HashIdentity.Reference)

    member val Nodes = System.Collections.Generic.HashSet<obj>(HashIdentity.Reference)

    /// Phase 2911 — each binding object whose `defaultValue` its slot's parser could not read,
    /// by VALUE: a reader inside the generated walk reads a copy of the document's object, so
    /// identity cannot name it. `keptEntriesUnder` confirms each candidate against the typed
    /// decode (WIRE_FORMAT §5, ruled 2026-11-30: the default is carried as written).
    member val Carried = ResizeArray<Map<string, Json>>()

#if FABLE_COMPILER
type private ReadTracker() =
    static let mutable current: ReadLog = null

    static member Current
        with get () = current
        and set (v: ReadLog) = current <- v
#else
type private ReadTracker =
    [<System.ThreadStatic; DefaultValue>]
    static val mutable private current: ReadLog

    static member Current
        with get () = ReadTracker.current
        and set (v: ReadLog) = ReadTracker.current <- v
#endif

/// Run `f` with a read log on: a fresh one at the outermost decode, the caller's when one
/// is already on (a node decoded inside an op shares the op's document).
let private withReadLog (f: unit -> 'a) : 'a =
    if isNull ReadTracker.Current then
        ReadTracker.Current <- ReadLog()

        try
            f ()
        finally
            ReadTracker.Current <- null
    else
        f ()

/// The read set of an object, opening it on first use.
let private readSetOf (m: Map<string, Json>) : System.Collections.Generic.HashSet<string> =
    let log = ReadTracker.Current

    if isNull log then
        null
    else
        match log.Opened.TryGetValue(box m) with
        | true, set -> set
        | _ ->
            let set = System.Collections.Generic.HashSet<string>()
            log.Opened.[box m] <- set
            set

let private logOpened (m: Map<string, Json>) : unit = readSetOf m |> ignore

let private logRead (m: Map<string, Json>) (key: string) : unit =
    match readSetOf m with
    | null -> ()
    | set -> set.Add key |> ignore

let private logNode (m: Map<string, Json>) : unit =
    match ReadTracker.Current with
    | null -> ()
    | log -> log.Nodes.Add(box m) |> ignore

/// Phase 2911 — a binding object whose `defaultValue` the slot's parser could not read
/// (WIRE_FORMAT §5, ruled 2026-11-30): the binding decodes with no default, and the object is
/// logged so the kept-member walk carries the member into the node's slot at its own path,
/// written back as the document carried it.
let private logCarried (m: Map<string, Json>) : unit =
    match ReadTracker.Current with
    | null -> ()
    | log -> log.Carried.Add m

/// The §21 JSON-level bounds as Core's limits record: this host's values, one
/// count (`MaxArrayLength`) for both an array's items and an object's members.
let private wireJsonLimits: JsonLimits =
    { MaxDepth = Fuaran.UI.WireLimits.MaxJsonDepth
      MaxStringLength = Fuaran.UI.WireLimits.MaxStringLength
      MaxArrayLength = Fuaran.UI.WireLimits.MaxArrayLength
      MaxObjectMembers = Fuaran.UI.WireLimits.MaxArrayLength
      MaxDocumentBytes = Fuaran.UI.WireLimits.MaxDocumentBytes }

/// The read this decoder parses under: every `null` the reading does not read
/// itself refused (it reads every one, see `readJson`), and the given limits —
/// the wire's, on every decode entry point.
let private readOptionsUnder (limits: JsonLimits) : ReadOptions = { Null = RejectNull; Limits = limits }

/// Values read and the deepest composite nesting reached, for the work meter
/// (Phase 2328): one per value the reading builds, so `Steps` counts every
/// object, array, string, number, literal and member value.
type private ReadCount() =
    member val Steps = 0L with get, set
    member val MaxNesting = 0 with get, set

/// A scalar `Reader.value` built, in this host's AST.
let private lowerScalar (v: JVal) : Json =
    match v with
    | JStr s -> JString s
    | JInt i -> JNumber(float i)
    | JFloat f -> JNumber f
    | JVal.JBool b -> JBool b
    | other -> invalidOp (sprintf "Reader.value answered %A for a scalar token" other)

/// The reading over Core's token surface: `null` is read on this host's rule
/// and becomes `JNull` (the one place `JNull` is built from wire text); an array
/// and an object are read item by item and member by member; every other token
/// is the value Core's grammar builds, lowered.
let private readJson (count: ReadCount) : Reader -> Json =
    let rec read (depth: int) (r: Reader) : Json =
        count.Steps <- count.Steps + 1L

        if depth > count.MaxNesting then
            count.MaxNesting <- depth

        match Reader.peek r with
        | JsonToken.Null ->
            Reader.readNull r
            JNull
        | JsonToken.Array ->
            let items = ResizeArray<Json>()
            Reader.items (fun item -> items.Add(read (depth + 1) item)) r
            JArray(List.ofSeq items)
        | JsonToken.Object ->
            let mutable members = Map.empty
            Reader.members (fun key m -> members <- Map.add key (read (depth + 1) m) members) r
            JObject members
        | JsonToken.Bool
        | JsonToken.Number
        | JsonToken.String -> lowerScalar (Reader.value r)

    read 0

/// Core's path, in this decoder's spelling (`$`, `.key`, `[i]`).
let private renderCorePath (path: Fuaran.Core.PathSegment list) : string =
    path
    |> List.fold
        (fun acc seg ->
            match seg with
            | Fuaran.Core.PathSegment.Key k -> acc + "." + k
            | Fuaran.Core.PathSegment.Index i -> acc + "[" + string i + "]")
        "$"

/// The one didactic-free error class, closed (2026-08-09). A syntax failure
/// carries only an offset, so a model repairing from the envelope has no cause
/// to act on — and the emission class that hides behind it is inline
/// arithmetic (`"value": 178 / 180`): the model computes a fraction and writes
/// the division, which is not JSON. The parser halts exactly on the operator
/// (a complete number was parsed, then `,`/`}`/`]` was expected), so sniff the
/// failure site for `<number> <op> <number>` and, on a hit, name the cause the
/// way every other didactic in this decoder does. Purely additive to the
/// message — never fires on a payload that parses, and a miss changes nothing.
let private sniffArithmeticExpression (text: string) (pos: int) : string option =
    let isDigit c = c >= '0' && c <= '9'

    let isNumChar c =
        isDigit c || c = '.' || c = 'e' || c = 'E' || c = '+' || c = '-'

    let isWs c = c = ' ' || c = '\t'

    if pos < 0 || pos >= text.Length then
        None
    else
        let op = text[pos]

        if op <> '/' && op <> '*' && op <> '+' && op <> '-' then
            None
        else
            // Left operand: skip inline whitespace backwards; a JSON number
            // always ends in a digit, then extend through the number run.
            let mutable i = pos - 1

            while i >= 0 && isWs text[i] do
                i <- i - 1

            let leftEnd = i

            if leftEnd < 0 || not (isDigit text[leftEnd]) then
                None
            else
                while i >= 0 && isNumChar text[i] do
                    i <- i - 1

                let leftStart = i + 1

                // Right operand: skip inline whitespace forwards; accept an
                // optional leading '-' then require a digit.
                let mutable j = pos + 1

                while j < text.Length && isWs text[j] do
                    j <- j + 1

                let rightStart = j

                let rightLooksNumeric =
                    (j < text.Length && isDigit text[j])
                    || (j + 1 < text.Length && text[j] = '-' && isDigit text[j + 1])

                if not rightLooksNumeric then
                    None
                else
                    while j < text.Length && isNumChar text[j] do
                        j <- j + 1

                    Some(text.Substring(leftStart, j - leftStart))


/// Add one parse's totals to the work meter, when one is on (Phase 2328).
let private meterParse (units: int) (steps: int64) (maxDepth: int) : unit =
    let counter = WorkMeter.Current

    if not (isNull counter) then
        counter.Parses <- counter.Parses + 1
        counter.Units <- counter.Units + int64 units
        counter.Steps <- counter.Steps + steps

        if maxDepth > counter.MaxNesting then
            counter.MaxNesting <- maxDepth

/// The bound a `LimitExceeded` names, read back from the refusal's `Expected`
/// against the record this decoder passed (`DecodeError.ofJsonRefusal` writes
/// "within the <limit> bound of <value>"), or `None` when no bound matches.
let private breachedLimit (limits: JsonLimits) (e: Fuaran.Core.DecodeError) : JsonLimit option =
    [ JsonLimit.Depth
      JsonLimit.StringLength
      JsonLimit.ArrayLength
      JsonLimit.ObjectMembers
      JsonLimit.DocumentBytes ]
    |> List.tryFind (fun l ->
        e.Expected = "within the "
                     + JsonLimit.name l
                     + " bound of "
                     + string (JsonLimit.declared limits l))

/// The §21.2 rule-2 message for a breach: the wire limit by this host's name
/// and its value, and for the document bound the observed size as well. Under
/// limits other than the wire's (the agreement test's), Core's own sentence.
let private limitMessage (limits: JsonLimits) (input: string) (e: Fuaran.Core.DecodeError) : string =
    match
        (if limits = wireJsonLimits then
             breachedLimit limits e
         else
             None)
    with
    | Some JsonLimit.Depth ->
        sprintf "JSON nesting deeper than the wire limit MaxJsonDepth = %d" Fuaran.UI.WireLimits.MaxJsonDepth
    | Some JsonLimit.StringLength ->
        sprintf
            "a string of more code points than the wire limit MaxStringLength = %d"
            Fuaran.UI.WireLimits.MaxStringLength
    | Some JsonLimit.ArrayLength ->
        sprintf "array longer than the wire limit MaxArrayLength = %d" Fuaran.UI.WireLimits.MaxArrayLength
    | Some JsonLimit.ObjectMembers ->
        sprintf "object with more than the wire limit MaxArrayLength = %d members" Fuaran.UI.WireLimits.MaxArrayLength
    | Some JsonLimit.DocumentBytes ->
        sprintf
            "document of %d UTF-8 bytes exceeds the wire limit MaxDocumentBytes = %d"
            (Hash.utf8ByteCount input)
            Fuaran.UI.WireLimits.MaxDocumentBytes
    | None -> e.Message

/// Core's account of malformed text and the position it stopped at, from the
/// sentence `DecodeError.ofJsonRefusal` writes for `InvalidJson`
/// ("not valid JSON: <message> at position <n>"); the position is `-1` when the
/// sentence carries none.
let private malformedAt (e: Fuaran.Core.DecodeError) : string * int =
    let detail =
        if e.Message.StartsWith "not valid JSON: " then
            e.Message.Substring "not valid JSON: ".Length
        else
            e.Message

    let marker = " at position "
    let at = detail.LastIndexOf marker

    if at < 0 then
        detail, -1
    else
        match System.Int32.TryParse(detail.Substring(at + marker.Length)) with
        | true, pos -> detail.Substring(0, at), pos
        | false, _ -> detail, -1

/// Parse through Core's reader under the wire's limits, classifying the
/// failure: `LIMIT_EXCEEDED` at the breach's path when a `WireLimits` bound was
/// passed, and `INVALID_JSON` at `$` for every other failure — the two are
/// different repairs, and only one of them means "the input was structurally
/// hostile rather than malformed". The error is `(code, path, message)`.
/// `limits` is the wire's on every decode entry point (`tryParse`); the test
/// that holds this parse to the structural layer's (`GeneratedLayerTests`,
/// WIRE_FORMAT §20.1) passes the limits records of Core's `limit-*` vectors.
let private tryParseWith (limits: JsonLimits) (input: string) : Result<Json, DecodeErrorCode * string * string> =
    if isNull input then
        Error(DecodeErrorCode.INVALID_JSON, "$", "input is null")
    else
        let count = ReadCount()
        let outcome = Reader.read (readOptionsUnder limits) (readJson count) input
        meterParse input.Length count.Steps count.MaxNesting

        match outcome with
        | Ok j -> Ok j
        | Error e ->
            match e.Code with
            | DecodeCode.LimitExceeded ->
                Error(DecodeErrorCode.LIMIT_EXCEEDED, renderCorePath e.Path, limitMessage limits input e)
            | DecodeCode.InvalidJson ->
                let detail, pos = malformedAt e

                let message =
                    match sniffArithmeticExpression input pos with
                    | Some expr ->
                        sprintf "parse error at offset %d: %s" pos detail
                        + sprintf
                            " — cause: '%s' is an arithmetic expression in a value position. JSON has no expressions; compute the value yourself and emit only the resulting number"
                            expr
                    | None when pos >= 0 -> sprintf "parse error at offset %d: %s" pos detail
                    | None -> detail

                Error(DecodeErrorCode.INVALID_JSON, "$", message)
            // A reading that reads every token meets no shape it did not ask for, so
            // any other code is a defect of the reading, not an answer about the input.
            | other -> invalidOp (sprintf "Reader.read answered %A for a reading that reads every token" other)

/// The parse every decode entry point makes: under the wire's limits.
let private tryParse (input: string) : Result<Json, DecodeErrorCode * string * string> =
    tryParseWith wireJsonLimits input

/// The same parse under another limits record, the refusal only: the hook the
/// agreement test (`GeneratedLayerTests`, WIRE_FORMAT §20.1) holds to Core's
/// own parse on the `limit-*` vectors, which declare their limits record.
let internal tryParseUnder (limits: JsonLimits) (input: string) : Result<unit, DecodeErrorCode * string * string> =
    tryParseWith limits input |> Result.map ignore


// ─── The `JVal` entry: lowering a parsed Core value (Phase 2059) ─────────
//
// A secondary reader — a teleport bundle, an elicitation envelope, an attested
// document — already holds its tree or op as a `Fuaran.Core.JVal`, parsed by the
// substrate's parser along with the envelope around it. Until Phase 2059 the
// only way in was text: `Canonical.write Rendering.CrossHost` the value, then decode the string, which
// paid for a canonical render and a second parse of bytes that were already a
// value. `lowerJVal` takes the value into this decoder's AST directly.
//
// The contract is that the `JVal` entry decides EXACTLY what the text entry
// decides over `Canonical.write Rendering.CrossHost jv`: the same tree, or the same refusal with the
// same code, path and message. Lowering is therefore only the FAST PATH, taken
// when the walk can prove the canonical text would parse cleanly here; every
// value it cannot prove that for goes down the text path, and the text path's
// own refusal is the answer. What it proves, each a condition `tryParse` checks:
//
//   - no repeated member in any object (WIRE_FORMAT §20.2 row 1 — a `JVal` can
//     carry one, and the parse refuses the text that spells it);
//   - every string, key or value, is well-formed UTF-16 (§20.2 row 6) and at
//     most `MaxStringLength` code points (§21.6);
//   - no composite nests past `MaxJsonDepth`, and none holds more than
//     `MaxArrayLength` items or members (§21.1);
//   - the canonical rendering is at most a third of `MaxDocumentBytes` UTF-16
//     units (§21.7), so it is within the document-bytes bound however it encodes
//     (a UTF-16 unit costs at most three UTF-8 bytes).
//
// The number policy is `FloatLayout.canonical`'s, so the lowered number is the
// one the re-parse would have read: a `JInt` is its integer, a negative zero is
// zero, a non-finite float is its quoted sentinel (`"NaN"` / `"Infinity"` /
// `"-Infinity"`, §7), and every other float is itself, because the layout
// round-trips. A raw control character needs no check: the render escapes it.

/// The canonical-rendering length, in UTF-16 units, of one string — its two
/// quotes, plus each unit as `Canonical.write Rendering.CrossHost` escapes it (`"` and `\` take two, a
/// C0 control six, every other unit one) — or `None` when its canonical text
/// would not re-parse here: a lone or ill-ordered surrogate (§20.2 row 6), or
/// more than `MaxStringLength` code points (§21.6). The surrogate and count rules
/// are the parse's (Core's reader under `wireJsonLimits`), unit for unit.
let private lowerableStringUnits (s: string) : int option =
    let mutable units = 2
    let mutable codePoints = 0
    let mutable pendingHigh = false
    let mutable ok = true
    let mutable i = 0

    while ok && i < s.Length do
        let c = s[i]
        let code = int c

        if code >= 0xD800 && code <= 0xDBFF then
            if pendingHigh then
                ok <- false
            else
                pendingHigh <- true
                codePoints <- codePoints + 1
        elif code >= 0xDC00 && code <= 0xDFFF then
            if pendingHigh then pendingHigh <- false else ok <- false
        elif pendingHigh then
            ok <- false
        else
            codePoints <- codePoints + 1

        units <-
            units
            + (if c = '"' || c = '\\' then 2
               elif code < 0x20 then 6
               else 1)

        if codePoints > Fuaran.UI.WireLimits.MaxStringLength then
            ok <- false

        i <- i + 1

    if ok && not pendingHigh then Some units else None

/// The longest canonical number text: a finite double's round-trip layout is at
/// most 24 characters (`-1.7976931348623157E+308`), a quoted sentinel at most 11
/// (`"-Infinity"`), an `Int32` at most 11. An upper bound is all the §21.7
/// short-circuit needs.
[<Literal>]
let private MaxNumberUnits = 26

/// Lower a Core `JVal` into this decoder's AST when its canonical text would
/// parse cleanly here; `None` when it would not, or when that cannot be decided
/// without the text (see the section note). The walk's recursion is bounded by
/// `MaxJsonDepth`: a value nested deeper is `None` at that depth.
let private lowerJVal (jv: JVal) : Json option =
    let mutable ok = true
    // An upper bound on the canonical rendering's UTF-16 length.
    let mutable units = 0

    let rec go (depth: int) (v: JVal) : Json =
        if not ok then
            JNull
        else
            match v with
            | Fuaran.Core.JStr s ->
                match lowerableStringUnits s with
                | Some n ->
                    units <- units + n
                    JString s
                | None ->
                    ok <- false
                    JNull
            | Fuaran.Core.JBool b ->
                units <- units + 5
                JBool b
            | Fuaran.Core.JInt i ->
                units <- units + MaxNumberUnits
                JNumber(float i)
            | Fuaran.Core.JFloat f ->
                units <- units + MaxNumberUnits

                match JVal.nonFiniteToken f with
                | Some token -> JString token
                | None -> JNumber(if f = 0.0 then 0.0 else f)
            | Fuaran.Core.JArr items ->
                if depth >= Fuaran.UI.WireLimits.MaxJsonDepth then
                    ok <- false
                    JNull
                else
                    units <- units + 2
                    let mutable count = 0

                    let lowered =
                        items
                        |> List.map (fun item ->
                            count <- count + 1
                            units <- units + 1
                            go (depth + 1) item)

                    if count > Fuaran.UI.WireLimits.MaxArrayLength then
                        ok <- false

                    JArray lowered
            | Fuaran.Core.JObj members ->
                if depth >= Fuaran.UI.WireLimits.MaxJsonDepth then
                    ok <- false
                    JNull
                else
                    units <- units + 2
                    // The default string equality is ordinal: the comparison `tryParse` makes.
                    let seen = System.Collections.Generic.HashSet<string>()
                    let mutable count = 0

                    let lowered =
                        members
                        |> List.map (fun (key, value) ->
                            count <- count + 1

                            match lowerableStringUnits key with
                            | Some n when seen.Add key ->
                                units <- units + n + 2
                                key, go (depth + 1) value
                            | _ ->
                                ok <- false
                                key, JNull)

                    if count > Fuaran.UI.WireLimits.MaxArrayLength then
                        ok <- false

                    JObject(Map.ofList lowered)

    let lowered = go 0 jv

    if ok && units <= Fuaran.UI.WireLimits.MaxDocumentBytes / 3 then
        Some lowered
    else
        None

/// Parse a Core `JVal` as this host parses `Canonical.write Rendering.CrossHost jv`: the lowered value
/// when `lowerJVal` can prove the text would parse cleanly, otherwise
/// `tryParse` over the rendering, whose refusal — code, path and message — is
/// then the answer. `rendered` is the same rendering the lenient decode repairs.
let private parseJVal (jv: JVal) (rendered: Lazy<string>) : Result<Json, DecodeErrorCode * string * string> =
    match lowerJVal jv with
    | Some j -> Ok j
    | None -> tryParse rendered.Value

// ─── Decode-time recovery -> deliberate repair (fuaran#850 / #855) ────────
//
// The two recoveries that used to run inside this decoder live in
// `Repair.fs` now (WIRE_FORMAT.md §28, Phase 1923). This decoder is strict by
// default (`Recovery.Off`); `Recovery.Lenient` is `repair` followed by the
// strict decode — one implementation, entered from two places. The
// `Reliance` ids stay here because only the lenient decode path reports
// them: `repair` itself is pure.

/// Reliance accounting for decode-time recoveries — the read side of the
/// "recover WITH the coercion counted" posture. A recovery that fired is a
/// document that was malformed and was repaired at the boundary; consumers
/// measuring how much a cohort of emissions leans on the lenient decoder count
/// these events beside the §16 structural-divergence measurement.
///
/// The events are RETURNED, per document, in `DecodeOutcome` — `Recovered` for
/// a recovery that fired, `Refused` for one the gate declined — under the ids
/// below (Phase 2064). A process-wide counter used to be kept here instead; a
/// consumer that wants the cohort total sums the outcomes it already holds,
/// and an event can no longer be separated from the document it was about.
module Reliance =
    /// Event id for the implied-node-close recovery (fuaran#850): a node
    /// wrapper's dropped closing brace at a `children[]`/`cases[]`/root
    /// boundary, repaired by ancestor-legal-token auto-close.
    [<Literal>]
    let ImpliedNodeClose = Repair.RepairId.ImpliedNodeClose

    /// Event id for an ACCEPTED uniqueness-gated over-close recovery
    /// (fuaran#855): an over-closed document whose surplus closer admitted
    /// exactly one deletion repair that decoded clean through the canonical
    /// decoder. Distinct from the refusal id below — the two are separate
    /// measurements, not two readings of one.
    [<Literal>]
    let OverCloseUnique = Repair.RepairId.OverCloseUnique

    /// Event id for a REFUSED over-close repair (fuaran#855): the document
    /// matched the over-closed profile and the gate declined — zero clean
    /// candidates, two or more, or an enumeration past the bounds. The refusal
    /// is counted for the same reason the recovery is: a class that is
    /// silently recovered stops generating demand signal, and a class that is
    /// silently refused stops generating it too. A refused cell must stay
    /// visible.
    [<Literal>]
    let OverCloseRefused = "over-close-refused"

// ─── The recognised NodeKind vocabulary (WIRE_FORMAT.md §3.2) ──────────────
//
// ONE enumeration, grouped by the four behavioural categories plus the
// structural kinds. `decodeNodeKind` dispatches the four family decoders off
// these lists, and `wrongNodeKindHint` is PROJECTED from them — so a kind the
// decoder recognises can never be missing from the hint a repair path forwards
// to the model, which is exactly the drift three hand-maintained hint strings
// had accumulated across the hosts.
//
// Pinned against the generated `wire-format-fixtures` manifest `kinds`
// enumeration by the JsonDecode test suite (beside the Phase 548 cross-host
// kind-set attestation), so the §11 forward-coupling discipline is enforced by
// a failing test rather than by a prose reminder.

/// The flat Layout primitives.
let layoutNodeKinds =
    [ "Box"
      "SplitPanel"
      "Tabs"
      "Stepper"
      "SummaryList"
      "Disclosure"
      "Modal"
      "ScrollArea" ]

/// The flat Display primitives.
let displayNodeKinds =
    [ "Heading"
      "Markdown"
      "Text"
      "Metric"
      "Badge"
      "Sparkline"
      "Callout"
      "Progress"
      "Skeleton"
      "Icon"
      "LabelValueRow"
      "Fact"
      "Link"
      "Image"
      "Media"
      "Embed"
      "List"
      "Tree"
      "Toast"
      "CodeBlock"
      "Math"
      "Drawing"
      "Divider" ]

/// The flat Input primitives.
let inputNodeKinds =
    [ "Form"; "Filters"; "Button"; "Toggle"; "FileUpload"; "Select" ]

/// The flat Visualisation primitives.
let visNodeKinds = [ "DataGrid"; "Chart"; "Map" ]

/// The structural kinds — each carries its own decoder arm in `decodeNodeKind`
/// rather than routing to a family decoder.
let structuralNodeKinds =
    [ "Custom"; "ErrorBoundary"; "Switch"; "FragmentDecl"; "FragmentRef"; "Mount" ]

/// The vocabulary as labelled groups — the single enumeration `knownNodeKinds`
/// flattens and `wrongNodeKindHint` is projected from. `Structural` is the one
/// group the hint lists bare; every other group is a named primitive family.
///
/// Each family decoder's own `unknownDuCase` fallback is projected from its list
/// too, rather than re-typed: the hand-written copies drifted (the Visualisation
/// fallback still advertised the retired `Table` kind long after it was removed),
/// and an error message that names a kind the decoder rejects is worse than none.
let nodeKindGroups =
    [ "Layout", layoutNodeKinds
      "Display", displayNodeKinds
      "Input", inputNodeKinds
      "Visualisation", visNodeKinds
      "Structural", structuralNodeKinds ]

/// Every recognised `kind.$type` discriminator, in wire-documentation order.
/// A discriminator outside this set is `WRONG_NODE_KIND`.
let knownNodeKinds = nodeKindGroups |> List.collect snd

/// The `ExpectedShape` hint carried by every `WRONG_NODE_KIND` error, projected
/// from the vocabulary above. Byte-identical to the sibling hosts' hint (the
/// group order is the shared contract), so a model repairing against one host's
/// error sees the same vocabulary it would from any other. Written as a fold
/// over the groups rather than five hardcoded lookups, so a NEW primitive family
/// also reaches the hint for free.
let wrongNodeKindHint =
    let primitives =
        nodeKindGroups
        |> List.filter (fun (label, _) -> label <> "Structural")
        |> List.map (fun (label, kinds) ->
            let article =
                if List.contains label[0] [ 'A'; 'E'; 'I'; 'O'; 'U' ] then
                    "an"
                else
                    "a"

            sprintf "%s %s primitive (%s)" article label (String.concat " | " kinds))
        |> String.concat ", "

    let structural =
        nodeKindGroups
        |> List.tryFind (fun (label, _) -> label = "Structural")
        |> Option.map snd
        |> Option.defaultValue []

    primitives + ", or " + String.concat " | " structural

/// The node-kind NEAR-MISS table (Phase 1772) — the `accessibilityNearMisses` /
/// `formFieldNearMisses` discipline applied to the `kind` discriminator itself.
///
/// `wrongNodeKindHint` above already rides every `WRONG_NODE_KIND`, so the
/// refusal was never silent about the vocabulary; what it could not say is which
/// of forty-two kinds an author who wrote `Split` meant. A list of everything is
/// the right answer for an arbitrary unknown token and the wrong one for a token
/// whose repair is known, and a repair turn handed the whole vocabulary has to
/// re-derive the answer somebody has already written down.
///
/// Every entry is a token the 2026-09-03 corpus triage RECORDED in an authored
/// acceptance block, with the repair that triage named, and nothing else. A
/// speculative entry would teach a spelling nobody reaches for and would state a
/// repair nobody measured — and a refusal that confidently names the wrong repair
/// is worse than one that names none.
///
/// The triage found four sub-shapes and all four are here, because the repair
/// differs by SHAPE rather than by token:
///   - near-miss spelling of a shipped kind — `Split`, `Upload`
///   - foreign-vocabulary leak              — `Card`
///   - category-versus-leaf                 — `TextInput`, `Checkbox`
///   - mode-versus-kind                     — `MultiSelect`
///
/// Two of those shapes have no shipped KIND to name: a checkbox is a control
/// inside a `Form`, not a node, and multi-selection is a slot on `Select` rather
/// than a kind of its own. So an entry carries a repair CLAUSE, not a bare kind
/// name — writing all six as "the shipped kind is X" would have made three false.
///
/// IT STAYS A REFUSAL. The table is read ONLY on the path that has already
/// decided the discriminator is unknown, so it changes what the refusal SAYS and
/// never whether it refuses. No alias is admitted and no lenient vector exists: a
/// silent alias is a vocabulary admission, and those are the charter's to gate.
///
/// `KindNearMissTests` pins both directions of the table's integrity — every
/// LEFT-hand token absent from `knownNodeKinds` (an entry that became a real kind
/// would be unreachable, and the table would then advertise a repair for a
/// spelling that decodes) and every kind named on the RIGHT present in it.
let nodeKindNearMisses =
    [ "Split", "the shipped kind is 'SplitPanel'"
      "Upload", "the shipped kind is 'FileUpload'"
      "Card", "the shipped kind is 'Box'"
      "TextInput", "not a node kind — a single-line text field is a 'Form' field with kind 'Text'"
      "Checkbox", "not a node kind — a checkbox is a 'Form' field with kind 'Checkbox'"
      "MultiSelect", "not a node kind — multi-selection is the 'Select' kind with 'multiple' set" ]

/// Walked in declaration order, so which repair surfaces is deterministic across
/// the five hosts — the `accessibilityNearMiss` rule, for the same reason.
///
/// `None` for a token the table does not carry, and that is the load-bearing
/// half: it is what keeps every other token's refusal byte-identical to the
/// pre-1772 message.
let nodeKindNearMiss (discriminator: string) : string option =
    nodeKindNearMisses
    |> List.tryPick (fun (token, repair) -> if token = discriminator then Some repair else None)

// ─── The TreeOp vocabulary, as a DECLARATION ────────────────────────────────
//
// Phase 1104. `knownNodeKinds` above gave the node half of the wire vocabulary a
// declaration a consumer can read; the op half had none. Its enumeration lived
// inside ONE error-message string in `decodeTreeOpAstCore`'s fallback arm, which
// is not a surface: a consumer wanting the op vocabulary had to either re-type it
// (a second copy — the defect `nodeKindGroups` exists to remove) or reflect over
// `TreeOp`'s union cases, which yields the CASE NAMES and nothing else. The case
// names are the `$type` discriminators, so reflection answers "which ops exist";
// it cannot answer "what fields does one carry", because the DU's own field
// labels are not the wire keys (`EditNode of NodeId * NodeKind<'Msg>` carries no
// label at all, and the wire calls those two `target` and `newKind`).
//
// So the declaration below carries both halves, and the error string is projected
// from it rather than restating it.

/// Every recognised `TreeOp` `$type` discriminator with its WIRE field set, in
/// the order `decodeTreeOpAstCore` matches them. Each field is `(name, required)`;
/// the one optional op field is `UpdateTooltip.tooltip`, whose absence clears the trait.
///
/// This is the vocabulary, not a description of it: `unknownOpKindHint` below is
/// projected from it, and a test pins it field-for-field against the corpus's
/// `idl.json` — the artefact the structural layer is generated from — so it
/// cannot drift from the vocabulary the codecs were generated for.
let opWireFields: (string * (string * bool) list) list =
    [ "EditNode", [ "target", true; "newKind", true ]
      "UpdateProp", [ "target", true; "path", true; "value", true ]
      "ReplaceBinding", [ "target", true; "slot", true; "binding", true ]
      "UpdateStyle", [ "target", true; "style", true ]
      "PatchStyle", [ "target", true; "style", true ]
      "UpdateState", [ "target", true; "state", true ]
      "UpdateAccessibility", [ "target", true; "accessibility", true ]
      "UpdateTooltip", [ "target", true; "tooltip", false ]
      "AppendText", [ "target", true; "delta", true ]
      "InsertChild", [ "parentId", true; "child", true ]
      "RemoveNode", [ "target", true ]
      "MoveNode", [ "target", true; "newParentId", true ]
      "ReorderChildren", [ "parentId", true; "newOrder", true ]
      "ReplaceRoot", [ "node", true ]
      "Batch", [ "ops", true ] ]

/// Every recognised `TreeOp` `$type` discriminator, in wire-documentation order.
/// A discriminator outside this set is `UNKNOWN_DU_CASE`. The op-side twin of
/// `knownNodeKinds`.
let knownOpKinds = opWireFields |> List.map fst

/// The fields a conformant decoder REFUSES BY NAME rather than ignoring — the
/// positional pair the 681–687 wave removed from the wire (`WRONG_TYPE`, see
/// `retiredPositionalField`). Carried in the vocabulary because "this field is
/// gone" is something a consumer teaching the format has to be able to say: a
/// surface that merely omits them leaves a reader who has seen them elsewhere to
/// infer the removal from silence.
let retiredOpFields: (string * string) list =
    [ "InsertChild", "position"; "MoveNode", "newPosition" ]

/// The `ExpectedShape` hint carried by every unknown-op `UNKNOWN_DU_CASE`,
/// projected from the vocabulary above rather than restating it — the op-side
/// twin of `wrongNodeKindHint`.
let unknownOpKindHint = String.concat " | " knownOpKinds

/// Every recognised `FormFieldKind` discriminator (WIRE_FORMAT §11) — the ONE
/// control vocabulary shared by a `Form`'s fields and a `Filters` strip's chips,
/// in the same order the sibling hosts advertise it. A discriminator outside this
/// set is `UNKNOWN_DU_CASE`.
///
/// Phase 746 — this list exists so the control vocabulary has a *declaration* to
/// attest against the corpus, exactly as `knownNodeKinds` does for `NodeKind`.
/// Its first act was to catch its own predecessor: the hand-typed
/// `decodeFormFieldKind` fallback below had silently omitted `Range`, so a model
/// that emitted a malformed range chip was told the case did not exist.
let knownFormFieldKinds =
    [ "Text"
      "Number"
      "Checkbox"
      // Phase 766 — the switch affordance. Listing it here is what makes the
      // UNKNOWN_DU_CASE hint name it, which is the model-facing half: the
      // pilot-4 census recorded models reaching for `Toggle` x3 when it did not
      // exist, so the spelling was already the one the intent produces.
      "Toggle"
      "Choice"
      "Range"
      "RangedNumber"
      "SegmentedChoice"
      "TextArea"
      // Phase 1811 — `DateTime` / `DateTimeRange` (were `Date` / `DateRange`):
      // the names now say the fields take a date, a time of day or both. The
      // old spellings, and the invented `Time` / `TimeRange`, are §16 lenient
      // aliases in `decodeFormFieldKind` and are deliberately NOT listed here —
      // this list is the CANONICAL vocabulary the corpus attests.
      "DateTime"
      "DateTimeRange"
      // Phase 1113 — the typeahead control. Listed here so the UNKNOWN_DU_CASE
      // hint names it: an emitter reaching for a searchable select has to be
      // told the spelling exists, since the alternative it settles for
      // (`Choice` over two hundred options) is VALID and therefore reported by
      // nothing.
      "Combobox"
      // Phase 1130 — the star scale and the colour swatch. Listed here for the
      // reason every entry below `Toggle` is: the hint an UNKNOWN_DU_CASE
      // carries is projected from this list, so a spelling absent from it is a
      // spelling an emitter is never told about — and the shapes these two
      // replace (a `RangedNumber` wearing stars, a `Text` field holding a hex
      // string) are both VALID documents and are therefore reported by nothing.
      "Rating"
      "Color"
      // Phase 1121 — the multi-token input, and it belongs here for the sharpest
      // instance of this list's reason. The shape it replaces is a `Select` with
      // `multiple` over a closed set, or — worse and commoner — a `Combobox` per
      // item: both are VALID documents that decode, validate and render, so no
      // sighting channel can report the emitter that reached for one. A spelling
      // absent from this list is a spelling an emitter is never told about.
      "Tokens"
      // Phase 2755 — the curve input. The shape it replaces is one
      // `RangedNumber` per knot beside a `Chart`: VALID documents that decode,
      // validate and render, so no sighting channel reports the emitter that
      // reached for them.
      "Curve"
      // Phase 3180 (D81) — single-thumb continuous or stepped slider with
      // required finite bounds (`min < max`).
      "Slider" ]

/// The `ExpectedShape` hint carried by every `UNKNOWN_DU_CASE` a control
/// discriminator raises, projected from the vocabulary above rather than
/// re-typed — the same discipline `wrongNodeKindHint` follows, and for the same
/// reason (a hand-written copy drifts, and a hint that names the wrong set is
/// worse than none).
let wrongFormFieldKindHint = String.concat " | " knownFormFieldKinds

// ─── Named decode policies (WIRE_FORMAT §23) ──────────────────────────────

/// The kinds through which host-supplied behaviour enters a rendered tree — the
/// guest boundary, and the only part of that boundary a KIND gate can reach.
///
/// `Custom` selects a host-registered renderer by a name taken off the wire;
/// `Mount` composes a guest tree under its own scope through a host-side loader.
/// Neither carries the behaviour itself — wire decoding constructs no closures —
/// which is exactly why omission alone does not close them: the tree still
/// SELECTS, and the selection becomes live the moment something registers.
///
/// Declared here, beside the vocabulary it is a subset of, so that classifying a
/// new kind as a hatch and adding it to the wire vocabulary happen in one file.
/// A test pins it as a subset of `knownNodeKinds` — a misspelt entry is a set
/// difference that removes nothing, and so would silently admit the very kind it
/// names — and a second pins the resulting profile against the corpus.
let hatchNodeKinds = [ "Custom"; "Mount" ]

/// Named policies over the vocabulary above. Separate from the generic
/// combinators in `Fuaran.UI.KindPolicy` because a NAMED profile is only
/// meaningful against a vocabulary, and the vocabulary lives here.
module Policy =

    /// The recommended profile for an application that uses no escape hatches:
    /// every recognised kind except `Custom` and `Mount`.
    ///
    /// **What it closes, precisely.** The guest boundary, and nothing else. A
    /// decoded tree under this profile cannot name a host-registered renderer
    /// and cannot compose a guest. That is one of the inventory's hatches; the
    /// others are out of a kind gate's reach BY CONSTRUCTION and this profile
    /// must not be read as touching them — the host-call / effect seam is
    /// reached by actions rather than kinds, native surfaces sit under companion
    /// packages, code generation and host composition extension points never
    /// appear in a tree at all, and a declared field rule is a slot on `Form` /
    /// `Filters`, which this profile admits. Closing those is a different
    /// mechanism at a different seam.
    let closedProfile: DecodePolicy =
        DecodePolicy.excludingFrom "closed-no-escape-hatches" knownNodeKinds hatchNodeKinds

    /// Admit everything the decoder recognises EXCEPT the named kinds. The
    /// exclusion is resolved against `knownNodeKinds` at construction, so a kind
    /// added to the language later is not admitted by a policy declared today.
    let excluding (identity: string) (kinds: string seq) : DecodePolicy =
        DecodePolicy.excludingFrom identity knownNodeKinds kinds

// ─── Internal helpers ─────────────────────────────────────────────────────

let private closureSentinel = "<closure>"
let private opaqueSentinel = "<opaque>"

let private err code path message expected : Result<'a, DecodeError> =
    Error(DecodeError.create code path message expected)

/// Run a decode that is TRIED and may be abandoned — a speculative parse whose
/// error the caller swallows or replaces — without leaving its errors in the
/// defect sink (WIRE_FORMAT §29.1: an abandoned attempt is not a defect of the
/// document). Every site that discards an `Error` it did not construct itself
/// goes through here; a site that forgets is a defect list naming a phantom.
let private quietly (f: unit -> 'a) : 'a =
    let sink = DefectSink.Current

    if isNull sink then
        f ()
    else
        let mark = sink.Count
        let r = f ()

        if sink.Count > mark then
            sink.RemoveRange(mark, sink.Count - mark)

        r

/// Replace a collected defect with a rewritten copy of itself (a record-copy
/// `{ e with Message = … }` constructs nothing, so the sink would otherwise keep
/// the text the rewrite improved on). Returns the rewrite.
let private amendDefect (original: DecodeError) (rewritten: DecodeError) : DecodeError =
    let sink = DefectSink.Current

    if not (isNull sink) then
        // A backwards scan rather than `LastIndexOf`, which Fable does not lower.
        let mutable i = sink.Count - 1

        while i >= 0 && not (sink.[i] = original) do
            i <- i - 1

        if i >= 0 then sink.[i] <- rewritten else sink.Add rewritten

    rewritten

/// Two sibling members, each decoded whatever the other holds (WIRE_FORMAT
/// §29.1): both results are in hand before either error is returned, so each
/// member's defects are collected.
let private both (a: Result<'a, DecodeError>) (b: Result<'b, DecodeError>) : Result<'a * 'b, DecodeError> =
    match a, b with
    | Ok x, Ok y -> Ok(x, y)
    | Error e, _
    | _, Error e -> Error e

/// Every element's result, then the first error — never fail-fast over sibling
/// elements (WIRE_FORMAT §29.1: sibling elements of one array are independent,
/// so each is decoded and each defect it carries is collected).
let private sequenceAll (rs: Result<'b, DecodeError> list) : Result<'b list, DecodeError> =
    match
        rs
        |> List.tryPick (function
            | Error e -> Some e
            | Ok _ -> None)
    with
    | Some e -> Error e
    | None ->
        Ok(
            rs
            |> List.map (function
                | Ok v -> v
                | Error _ -> failwith "unreachable")
        )

let private missingField (path: string) (key: string) (expected: string) : Result<'a, DecodeError> =
    err DecodeErrorCode.MISSING_FIELD (path + "." + key) (sprintf "missing required field '%s'" key) (Some expected)

let private wrongType (path: string) (expected: string) : Result<'a, DecodeError> =
    err DecodeErrorCode.WRONG_TYPE path (sprintf "expected %s" expected) (Some expected)

/// An unrecognised case at a `$type`-DISCRIMINATED position: the document carries
/// a literal `"$type"` member and its value is not a known case. WIRE_FORMAT.md §6
/// — "`$type` appears literally in the path when the discriminator is at fault" —
/// so the reported path names that member.
let private unknownDuCase (path: string) (got: string) (expected: string) : Result<'a, DecodeError> =
    err DecodeErrorCode.UNKNOWN_DU_CASE (path + ".$type") (sprintf "unknown discriminator '%s'" got) (Some expected)

/// An unrecognised case at a BARE ENUM position: a plain JSON string in a named
/// field, with no `$type` member anywhere in the document (`style.tone`,
/// `kind.trendPolarity`, `accessibility.liveRegion`, …). Same code — §6's
/// `UNKNOWN_DU_CASE` covers "a `$type` discriminator (or bare-enum string)" —
/// but the path is the FIELD's own, with no suffix.
///
/// Phase 1073: this helper did not exist, so every bare enum reported
/// `$.style.tone.$type`, naming a JSON member the document does not contain and
/// cannot be repaired at. It went unnoticed because the conformance harness
/// prefix-matches `expectedPath`, so the corpus's (correct) bare expectation
/// matched the (wrong) suffixed emission. Do not route a bare enum through
/// `unknownDuCase` — the two positions are different and the corpus distinguishes
/// them.
let private unknownEnumCase (path: string) (got: string) (expected: string) : Result<'a, DecodeError> =
    err DecodeErrorCode.UNKNOWN_DU_CASE path (sprintf "unknown discriminator '%s'" got) (Some expected)

/// The depth breach shared by both `Json` -> `JVal` bridges. Phase 781: these
/// walk a STRUCTURED PAYLOAD position (`Custom` props, an action payload, a
/// `Transform` pipeline), which nests freely inside a single node and so is not
/// covered by the node-level `MaxDepth` at all — only by the parser's
/// `MaxJsonDepth`. The guard is repeated here rather than relied on from the
/// parser because a `Json` value reaching these is only *currently* guaranteed
/// to have come from `tryParse`; that is an invariant of this file's privacy,
/// not of the functions themselves.
let private jvalTooDeep (path: string) (depth: int) : Result<'a, DecodeError> =
    err
        DecodeErrorCode.LIMIT_EXCEEDED
        path
        (sprintf
            "JSON payload nesting depth %d exceeds the wire limit MaxJsonDepth = %d"
            depth
            Fuaran.UI.WireLimits.MaxJsonDepth)
        (Some(sprintf "a payload nesting no more than %d levels deep" Fuaran.UI.WireLimits.MaxJsonDepth))

/// Bridge the decoder's `Json` AST to `Fuaran.Core.JVal` so a `Binding.Transform`'s columnar
/// source + pipeline decode through the shared `Fuaran.Core` codecs (Phase 282 — the Compute
/// layer). Both ASTs already share the canonical `$type` discipline; the only impedance is Core's
/// `JInt`/`JFloat` split — an integral-valued JSON number bridges to `JInt` (Core's decoders widen
/// `JInt`→`JFloat` where a float is expected, but require `JInt` where an int is). The compute wire
/// carries no `null` (Column uses a validity mask), so `JNull` is unreachable here.
///
/// `depth` is this value's nesting level (the outermost value being 1); past
/// `MaxJsonDepth` the bridge refuses rather than recursing (Phase 781). The
/// return type became a `Result` for exactly that reason — it was total before,
/// which is precisely why it could only fail by killing the process.
/// Phase 815 — organic-demand leniencies for the Transform `source` slot, both
/// observed cross-family (claude, gemini, kimi — the Tier-D pilot, 2026-08-13):
/// models bind a derived value to a Transform whose source is
/// `{"$type":"State","defaultValue":[{row},…]}`. Two universal priors,
/// accommodated as typed data at THIS host bridge, before `Fuaran.Core`'s
/// `ColumnCodec` sees the value (the fuaran#633 `Bound`-unwrap precedent — no
/// Core change, no wire-spec change, no new key):
///   1. a `State`/`Static`/`Bound` binding WRAPPER around the data unwraps to
///      its `defaultValue`/`value` (initial-snapshot semantics — a LIVE
///      state-sourced Transform is the 032/c6 charter, deliberately not this);
///   2. ROW-MAJOR data (an array of row objects) transposes to the canonical
///      columnar `{"columns": …}` shape — first-row key set, absent cells
///      null. Canonical columnar and `ref` sources pass through untouched, so
///      existing fixtures stay byte-identical.
let private normaliseTransformSource (j: Json) : Json =
    let unwrapped =
        match j with
        | JObject fields ->
            match Map.tryFind "$type" fields with
            | Some(JString("State" | "Static" | "Bound")) ->
                match Map.tryFind "defaultValue" fields, Map.tryFind "value" fields with
                | Some inner, _
                | None, Some inner -> inner
                | None, None -> j
            | _ -> j
        | _ -> j

    match unwrapped with
    | JArray(JObject first :: _ as rows) ->
        let keys = first |> Map.toList |> List.map fst

        let cols =
            keys
            |> List.map (fun k ->
                let cells =
                    rows
                    |> List.map (function
                        | JObject rf -> Map.tryFind k rf |> Option.defaultValue JNull
                        | _ -> JNull)

                k, JArray cells)

        JObject(Map.ofList [ "columns", JObject(Map.ofList cols) ])
    | _ -> unwrapped

let rec private jsonToJVal (depth: int) (path: string) (j: Json) : Result<Fuaran.Core.JVal, DecodeError> =
    if depth > Fuaran.UI.WireLimits.MaxJsonDepth then
        jvalTooDeep path depth
    else
        match j with
        | JNull -> Ok(Fuaran.Core.JStr "")
        | JBool b -> Ok(Fuaran.Core.JBool b)
        | JNumber n ->
            if
                not (System.Double.IsNaN n)
                && not (System.Double.IsInfinity n)
                && floor n = n
                && n >= -2147483648.0
                && n <= 2147483647.0
            then
                Ok(Fuaran.Core.JInt(int n))
            else
                Ok(Fuaran.Core.JFloat n)
        | JString s -> Ok(Fuaran.Core.JStr s)
        | JArray xs ->
            // Every element, then the first error (WIRE_FORMAT §29.1).
            xs
            |> List.mapi (fun i x -> jsonToJVal (depth + 1) (path + "[" + string i + "]") x)
            |> sequenceAll
            |> Result.map Fuaran.Core.JArr
        | JObject m ->
            // Every member, then the first error (WIRE_FORMAT §29.1).
            m
            |> Map.toList
            |> List.map (fun (k, v) -> jsonToJVal (depth + 1) (path + "." + k) v |> Result.map (fun jv -> k, jv))
            |> sequenceAll
            |> Result.map Fuaran.Core.JObj

/// The same AST bridge for the JSON-valued PAYLOAD positions (Custom props,
/// Action.Notify / SetState / AiTool payloads, I18n args, a wire-form
/// `UpdateProp` value): identical number policy, but `null` is REJECTED at any
/// depth — the Fuaran wire model has no null (omit the field instead), and
/// `JVal` makes that unrepresentable by construction. The error names the rule
/// so an AI author recovers by omission, not by retrying encodings of null.
///
/// Depth-bounded on the same terms as `jsonToJVal` (Phase 781).
let rec private jsonToJValStrict (depth: int) (path: string) (j: Json) : Result<Fuaran.Core.JVal, DecodeError> =
    if depth > Fuaran.UI.WireLimits.MaxJsonDepth then
        jvalTooDeep path depth
    else
        match j with
        | JNull ->
            Error(
                DecodeError.create
                    DecodeErrorCode.WRONG_TYPE
                    path
                    "null is not representable in the Fuaran wire model — omit the field instead"
                    (Some
                        "any JSON value except null (rule 12: the wire model has no null; omit the field to mean absent)")
            )
        | JBool b -> Ok(Fuaran.Core.JBool b)
        | JNumber n ->
            if
                not (System.Double.IsNaN n)
                && not (System.Double.IsInfinity n)
                && floor n = n
                && n >= -2147483648.0
                && n <= 2147483647.0
            then
                Ok(Fuaran.Core.JInt(int n))
            else
                Ok(Fuaran.Core.JFloat n)
        | JString s -> Ok(Fuaran.Core.JStr s)
        | JArray xs ->
            // Every element, then the first error (WIRE_FORMAT §29.1).
            xs
            |> List.mapi (fun i x -> jsonToJValStrict (depth + 1) (path + "[" + string i + "]") x)
            |> sequenceAll
            |> Result.map Fuaran.Core.JArr
        | JObject m ->
            // Every member, then the first error (WIRE_FORMAT §29.1).
            m
            |> Map.toList
            |> List.map (fun (k, v) -> jsonToJValStrict (depth + 1) (path + "." + k) v |> Result.map (fun jv -> k, jv))
            |> sequenceAll
            |> Result.map Fuaran.Core.JObj

/// Phase 2893 — what a `hosted` position that `idl.json` carries as `json` holds, as this host's
/// own codec reads it. The declared-member table knows such a position only as a payload; these
/// are the ones whose objects are UI-owned and decoded against closed tables, so an undeclared
/// member inside them is kept (WIRE_FORMAT §15.8, ruled 2026-11-29).
[<RequireQualifiedAccess>]
type private HostedJson =
    /// A pair record written bare (`{"max":…,"min":…}`), or a `Binding` whose value is that record.
    | PairOrBinding of pair: string
    /// A map whose every entry is a literal or a `Binding` (a `TextSource.I18n` argument).
    | LiteralOrBindingMap

/// The `json`-carried hosted positions, by (union, case, member). The others stay payloads: the
/// column codec's `Transform` and `Expr` (§3.6.26, the hosted slot), a chart's and a grid's data
/// rows (maps, whose keys are entries) and the ARIA role (a token).
let private hostedJsonShapes: Map<string * string * string, HostedJson> =
    Map.ofList
        [ ("FormFieldKind", "Range", "value"), HostedJson.PairOrBinding "RangePair"
          ("FormFieldKind", "DateTimeRange", "value"), HostedJson.PairOrBinding "DateTimeRangePair"
          ("TextSource", "I18n", "args"), HostedJson.LiteralOrBindingMap ]

/// §15.8 rule 3: a value that is or holds a null.
let rec private holdsNull (j: Json) =
    match j with
    | JNull -> true
    | JArray xs -> List.exists holdsNull xs
    | JObject m -> m |> Map.exists (fun _ v -> holdsNull v)
    | _ -> false

/// §15.8 rule 3 inside a value: a member that is or holds a null goes, at any depth.
let rec private pruneNull (j: Json) =
    match j with
    | JObject m -> JObject(m |> Map.filter (fun _ v -> not (holdsNull v)))
    | JArray xs -> JArray(List.map pruneNull xs)
    | other -> other

/// Phase 2911 — a carried `defaultValue` as the slot holds it (WIRE_FORMAT §5, ruled
/// 2026-11-30): rule 3 applied inside it as to a kept value, so a member that is or holds a
/// null goes, and a default still holding a null is not carried.
let private carriedValue (j: Json) : Fuaran.Core.JVal option =
    let pruned = pruneNull j

    if holdsNull pruned then
        None
    else
        jsonToJValStrict 0 "$" pruned |> Result.toOption

/// The value at `path` inside `j`, when every step names a member or an item there.
let rec internal jvalAt (path: Fuaran.Core.PathSegment list) (j: Fuaran.Core.JVal) : Fuaran.Core.JVal option =
    match path, j with
    | [], _ -> Some j
    | Fuaran.Core.PathSegment.Key k :: rest, Fuaran.Core.JObj members ->
        members
        |> List.tryFind (fst >> (=) k)
        |> Option.bind (fun (_, c) -> jvalAt rest c)
    | Fuaran.Core.PathSegment.Index i :: rest, Fuaran.Core.JArr items when i < List.length items ->
        jvalAt rest (List.item i items)
    | _ -> None

/// Phase 2946 — the binding the generated encoding `typed` wrote at `rev` (reversed) in a compact
/// spelling, as that spelling stands for it: a `Switch` writes its `on` State with no default as
/// `stateKey` (§3.2), so a default carried there has no binding object to sit in, and the
/// canonical writer writes the binding in full around it. Phase 2956 — the apply engine reads the
/// member a `ReplaceBinding` or an `UpdateProp` writes at `Switch.On` through it too.
let internal compactBindingAt (rev: Fuaran.Core.PathSegment list) (typed: Fuaran.Core.JVal) : Fuaran.Core.JVal option =
    match rev with
    | Fuaran.Core.PathSegment.Key "on" :: parent ->
        match jvalAt (List.rev parent) typed with
        | Some(Fuaran.Core.JObj members) when List.contains ("$type", Fuaran.Core.JStr "Switch") members ->
            members
            |> List.tryPick (function
                | "stateKey", (Fuaran.Core.JStr _ as key) ->
                    Some(Fuaran.Core.JObj [ "$type", Fuaran.Core.JStr "State"; "key", key ])
                | _ -> None)
        | _ -> None
    | _ -> None

/// Phase 2880 — the members of an object's JSON (a node, a decoded op, a value an op writes)
/// that its shape does not declare (WIRE_FORMAT §15.8), by path inside that object. A member is undeclared when the declared-member table
/// (`WireShapes`, rendered from `idl.json`) does not name it for its object's shape AND no
/// decoder read it: the table speaks for the positions the generated layer decodes, and the
/// read log for this decoder's own lenient spellings (an alias, a shorthand), which the IDL
/// does not list. The walk follows declared and read members only; it stops at a child node
/// (its own slot holds its kept members), at a value whose shape it cannot name and that no
/// helper opened (a payload its own slot carries whole), and at a scalar. A member whose value
/// holds a null at any depth is not kept (§15.8 rule 3); a kept value is the rule-12 payload
/// of its JSON, so it re-encodes canonically.
///
/// `rootShape` is the declared shape of `root`: the node envelope for a node, the op table's
/// `$type`-chosen entry for a decoded op, and a field's own shape for a value an op writes.
///
/// Phase 2911 — an unreadable `defaultValue` is recorded too, at the binding's `defaultValue`
/// path and flagged: a DECLARED member the slot holds, not a kept one (WIRE_FORMAT §5, ruled
/// 2026-11-30). It is the default of a binding object the decoder logged (`logCarried`) whose
/// typed decode, `typed` (the root's generated encoding), holds no default at that path.
/// Inside it rule 3 applies as to a kept value: a member that is or holds a null goes, and a
/// default still holding a null is not recorded.
///
/// Phase 2958 — a lenient `Bound` wrapper at a binding position (§16) re-encodes as its
/// binding, so the binding is walked at the wrapper's own path: a default it carries is
/// recorded where the encoder writes it, as for the same binding written strictly.
let private keptEntriesUnder
    (log: ReadLog)
    (typed: Lazy<Fuaran.Core.JVal> option)
    (root: Map<string, Json>)
    (rootShape: (string * WireShapes.Shape) list option)
    : (Fuaran.Core.PathSegment list * Fuaran.Core.JVal * bool) list =
    let byTag (table: Map<string, (string * WireShapes.Shape) list>) (m: Map<string, Json>) =
        match Map.tryFind "$type" m with
        | Some(JString tag) -> Map.tryFind tag table
        | _ -> None

    let kept = ResizeArray<Fuaran.Core.PathSegment list * Fuaran.Core.JVal * bool>()

    let rec object
        (rev: Fuaran.Core.PathSegment list)
        (m: Map<string, Json>)
        (owner: (string * string) option)
        (shape: (string * WireShapes.Shape) list option)
        =
        let read =
            match log.Opened.TryGetValue(box m) with
            | true, set -> set
            | _ -> null

        if shape.IsSome || not (isNull read) then
            let declared = shape |> Option.map Map.ofList

            let carried =
                // By the object's own tag: a binding a lenient spelling reached is walked unowned.
                match Map.tryFind "$type" m, typed with
                | Some(JString("State" | "Filter" | "Selection" as tag)), Some t when log.Carried.Contains m ->
                    // The member the decoder read the default from: State reads its aliases too.
                    let name =
                        if tag = "State" then
                            [ "defaultValue"; "initialValue"; "default" ]
                            |> List.tryFind (fun n -> Map.containsKey n m)
                        else
                            Some "defaultValue"

                    match name, jvalAt (List.rev rev) t.Value with
                    | Some n, Some(Fuaran.Core.JObj members) when
                        Map.tryFind n m <> Some JNull
                        && List.contains ("$type", Fuaran.Core.JStr tag) members
                        && not (List.exists (fst >> (=) "defaultValue") members)
                        ->
                        n
                    | Some n, None when
                        tag = "State"
                        && Map.tryFind n m <> Some JNull
                        && (compactBindingAt rev t.Value).IsSome
                        ->
                        n
                    | _ -> null
                | _ -> null

            for KeyValue(k, v) in m do
                let at = Fuaran.Core.PathSegment.Key k :: rev

                if k = carried then
                    match carriedValue v with
                    | Some jv -> kept.Add(List.rev (Fuaran.Core.PathSegment.Key "defaultValue" :: rev), jv, true)
                    | None -> ()
                elif k = "binding" && owner = Some("Binding", "Bound") then
                    // Phase 2958 — the lenient `Bound` wrapper at a binding position (§16) is not
                    // written: its binding is, at the wrapper's own path, so it is walked there.
                    value rev (WireShapes.Shape.Union "Binding") v
                else
                    match owner |> Option.bind (fun (u, tag) -> Map.tryFind (u, tag, k) hostedJsonShapes) with
                    | Some h -> hosted at h v
                    | None ->
                        match declared |> Option.bind (Map.tryFind k) with
                        | Some s -> value at s v
                        | None when not (isNull read) && read.Contains k -> unnamed at v
                        | None ->
                            if not (holdsNull v) then
                                match jsonToJValStrict 0 "$" v with
                                | Ok jv -> kept.Add(List.rev at, jv, false)
                                | Error _ -> ()

    // A `json`-carried hosted position this host's codec reads as a declared shape.
    and hosted (rev: Fuaran.Core.PathSegment list) (h: HostedJson) (j: Json) =
        match h, j with
        | HostedJson.PairOrBinding pair, JObject m when not (Map.containsKey "$type" m) ->
            value rev (WireShapes.Shape.Record pair) j
        | HostedJson.PairOrBinding pair, JObject m ->
            match Map.tryFind "$type" m, Map.tryFind "Binding" WireShapes.unions with
            | Some(JString tag), Some cases ->
                Map.tryFind tag cases
                |> Option.map (
                    List.map (fun (n, s) ->
                        match n, s with
                        | ("value" | "defaultValue"), WireShapes.Shape.Leaf -> n, WireShapes.Shape.Record pair
                        | _ -> n, s)
                )
                |> object rev m (Some("Binding", tag))
            | _ -> object rev m None None
        | HostedJson.LiteralOrBindingMap, JObject entries ->
            for KeyValue(k, v) in entries do
                match v with
                | JObject arg when Map.containsKey "$type" arg ->
                    value (Fuaran.Core.PathSegment.Key k :: rev) (WireShapes.Shape.Union "Binding") v
                | _ -> ()
        | _ -> ()

    and value (rev: Fuaran.Core.PathSegment list) (s: WireShapes.Shape) (j: Json) =
        match s, j with
        | _, JObject m when log.Nodes.Contains(box m) -> ()
        | WireShapes.Shape.Kind, JObject m -> object rev m None (byTag WireShapes.kinds m)
        | WireShapes.Shape.Op, JObject m -> object rev m None (byTag WireShapes.ops m)
        | WireShapes.Shape.Record r, JObject m -> object rev m None (Map.tryFind r WireShapes.records)
        | WireShapes.Shape.Union u, JObject m ->
            let owner =
                match Map.tryFind "$type" m with
                | Some(JString tag) -> Some(u, tag)
                | _ -> None

            object rev m owner (Map.tryFind u WireShapes.unions |> Option.bind (fun cases -> byTag cases m))
        | WireShapes.Shape.List item, JArray xs ->
            xs
            |> List.iteri (fun i x -> value (Fuaran.Core.PathSegment.Index i :: rev) item x)
        | WireShapes.Shape.Map entry, JObject m ->
            for KeyValue(k, v) in m do
                value (Fuaran.Core.PathSegment.Key k :: rev) entry v
        // A node, a scalar, or a value in a lenient spelling of its shape: nothing to walk.
        | _ -> ()

    // A member read under a name the table does not carry (a lenient alias): its value's
    // shape is unknown here, so only what a helper opened inside it is walked.
    and unnamed (rev: Fuaran.Core.PathSegment list) (j: Json) =
        match j with
        | JObject m when not (log.Nodes.Contains(box m)) -> object rev m None None
        | JArray xs -> xs |> List.iteri (fun i x -> unnamed (Fuaran.Core.PathSegment.Index i :: rev) x)
        | _ -> ()

    object [] root None rootShape
    List.ofSeq kept

/// The slot of a walk's entries. `undeclaredOnly` leaves out a carried default (§5): the
/// narrow-policy refusal of §15.8 reads undeclared members, and the default is a declared one.
let private keptOf (undeclaredOnly: bool) (entries: (Fuaran.Core.PathSegment list * Fuaran.Core.JVal * bool) list) =
    let entries =
        entries
        |> List.choose (fun (p, v, carried) -> if undeclaredOnly && carried then None else Some(p, v))

    if entries.IsEmpty then
        Fuaran.UI.HostPrelude.KeptMembers.empty
    else
        Fuaran.UI.HostPrelude.KeptMembers.ofEntries entries

let private keptMembersOf (typed: Lazy<Fuaran.Core.JVal>) (node: Map<string, Json>) =
    match ReadTracker.Current with
    | null -> []
    | log -> keptEntriesUnder log (Some typed) node (Some WireShapes.node)

/// The kept members of a decoded op's own JSON (§15.8: one slot per decoded op). The walk
/// stops at the nodes the op carries, which hold their own.
let private keptMembersOfOp (typed: Lazy<Fuaran.Core.JVal> option) (op: Map<string, Json>) =
    match ReadTracker.Current with
    | null -> []
    | log ->
        let shape =
            match Map.tryFind "$type" op with
            | Some(JString tag) -> Map.tryFind tag WireShapes.ops
            | _ -> None

        keptEntriesUnder log typed op shape

/// Map a `Fuaran.Core.ColumnError` (the compute codecs' six-code envelope) into this host's
/// `DecodeError` at `path` — surfaced as `WRONG_TYPE` (the closest host code for a
/// structurally-parsed but invalid compute sub-tree), with the Core failure as the message.
///
/// An unknown column type lists the types THIS wire defines: Core's list includes its
/// 64-bit integer, which a UI document may not name (`refuseInt64`).
let private coreError (path: string) (ce: Fuaran.Core.ColumnError) : DecodeError =
    DecodeError.create
        DecodeErrorCode.WRONG_TYPE
        path
        (Fuaran.Core.ColumnCodec.errorString (Fuaran.UI.HostPrelude.WireInt64.ofCoreError ce))
        None

/// Refuse, by name, a compute sub-tree that declares a 64-bit integer where the
/// column model puts one (`HostPrelude.WireInt64`): `findSite` is `WireInt64.site`
/// for a pipeline or an expression, and `WireInt64.dataSite` for a source's data,
/// which is judged by its schema alone. The codecs beneath accept the type, because
/// Core's column model has it, and the UI wire does not define it. The refusal is
/// the one the codec gave before Core knew the type: `WRONG_TYPE`, at the member
/// being decoded (`path`), with the site inside it, from the member's own name, in
/// the message.
let private refuseInt64
    (findSite: string -> Fuaran.Core.JVal -> string option)
    (path: string)
    (memberName: string)
    (v: Fuaran.Core.JVal)
    : Result<Fuaran.Core.JVal, DecodeError> =
    match findSite memberName v with
    | None -> Ok v
    | Some site ->
        Error(
            DecodeError.create
                DecodeErrorCode.WRONG_TYPE
                path
                (Fuaran.UI.HostPrelude.WireInt64.refusal site)
                (Some Fuaran.UI.HostPrelude.WireInt64.expected)
        )

let private requireObject (path: string) (j: Json) : Result<Map<string, Json>, DecodeError> =
    match j with
    | JObject fields ->
        logOpened fields
        Ok fields
    | _ -> wrongType path "JSON object"

/// An object whose members are ENTRIES of a map type (`Custom.props`, `FragmentRef.args`, an
/// I18n argument bag): every key is the map's, so none is undeclared (§15.8).
let private requireMap (path: string) (j: Json) : Result<Map<string, Json>, DecodeError> =
    match j with
    | JObject fields ->
        for KeyValue(k, _) in fields do
            logRead fields k

        Ok fields
    | _ -> wrongType path "JSON object"

/// Lenient AI-ingest (WIRE_FORMAT.md §3.6, generalised 2026-07-18): a Static
/// envelope wrapped around a PLAIN scalar unwraps before the scalar readers —
/// the inverse of the bare-scalar-in-Binding-slot confusion, applied at every
/// plain-scalar position in one place (the 0.1.6 pilot found `emphasis`
/// wrapped after `indeterminate` was fixed site-locally; the confusion is
/// generic, so the unwrap is too). Unambiguous: at a plain-scalar position
/// the envelope has exactly one reading. Objects that are NOT a well-formed
/// Static envelope pass through untouched and fail with the normal error.
let private unwrapStaticEnvelope (j: Json) : Json =
    match j with
    | JObject fields ->
        match Map.tryFind "$type" fields, Map.tryFind "value" fields with
        | Some(JString "Static"), Some inner -> inner
        | _ -> j
    | _ -> j

let private requireString (path: string) (j: Json) : Result<string, DecodeError> =
    match unwrapStaticEnvelope j with
    | JString s -> Ok s
    | _ -> wrongType path "JSON string"

let private requireBool (path: string) (j: Json) : Result<bool, DecodeError> =
    match unwrapStaticEnvelope j with
    | JBool b -> Ok b
    | _ -> wrongType path "JSON boolean"

let private requireFloat (path: string) (j: Json) : Result<float, DecodeError> =
    match unwrapStaticEnvelope j with
    | JNumber n -> Ok n
    | JString "NaN" -> Ok Double.NaN
    | JString "Infinity" -> Ok Double.PositiveInfinity
    | JString "-Infinity" -> Ok Double.NegativeInfinity
    | _ -> wrongType path "JSON number (or 'NaN' / 'Infinity' / '-Infinity' sentinel string)"

/// WIRE_FORMAT §7.1. A typed integer slot admits a finite number with no
/// fractional part inside the signed 32-bit range, and nothing else.
///
/// Two behaviours are retired here and both were silent. `int n` TRUNCATED, so
/// `2.5` at an integer slot decoded as `2` — the author's value discarded at a
/// slot the author typed. And `int n` on an out-of-range double is
/// implementation-defined: `1e10` became `Int32.MinValue` on .NET and
/// `1410065408` under Fable, so the same bytes produced two different trees on
/// the same host in two build configurations. §20's defect, one layer up from
/// the syntax.
let private requireInt (path: string) (j: Json) : Result<int, DecodeError> =
    match unwrapStaticEnvelope j with
    | JNumber n when
        not (System.Double.IsNaN n)
        && not (System.Double.IsInfinity n)
        && n = floor n
        && n >= -2147483648.0
        && n <= 2147483647.0
        ->
        Ok(int n)
    | JNumber n when System.Double.IsNaN n || System.Double.IsInfinity n ->
        wrongType
            path
            "JSON number (a finite 32-bit integer; the non-finite sentinels are a float slot's, not an integer slot's)"
    | JNumber n when n <> floor n ->
        wrongType path "JSON number (a 32-bit integer; a fractional value is not truncated at an integer slot)"
    | JNumber _ -> wrongType path "JSON number (a 32-bit integer; the value is outside the range this slot can hold)"
    | _ -> wrongType path "JSON number (integer)"

let private requireArray (path: string) (j: Json) : Result<Json list, DecodeError> =
    match j with
    | JArray xs -> Ok xs
    | _ -> wrongType path "JSON array"

let private tryField (fields: Map<string, Json>) (key: string) : Json option =
    logRead fields key
    Map.tryFind key fields

/// Phase 2300 — the declared-default rule (WIRE_FORMAT.md §3.6): a field the
/// IDL declares `omitDefault` is ABSENT from the canonical form at its default,
/// and a present explicit default keeps decoding (the lenient half). One
/// helper, applied at every such field in place of the `requireField` the rule
/// retired, so the policy decoder's tolerance of absence is the IDL's
/// declaration and not a per-kind accident.
let private fieldOrDefault
    (fields: Map<string, Json>)
    (key: string)
    (dflt: 'T)
    (dec: Json -> Result<'T, DecodeError>)
    : Result<'T, DecodeError> =
    match tryField fields key with
    | None -> Ok dflt
    | Some v -> dec v

let private requireField
    (path: string)
    (fields: Map<string, Json>)
    (key: string)
    (expected: string)
    : Result<Json, DecodeError> =
    match tryField fields key with
    | Some j -> Ok j
    | None -> missingField path key expected

// ─── Lenient-ingest FIELD-NAME aliases (decode-only; 2026-07-17) ───────────
// Phase 460 aliased enum VALUES (Positive→Success, Strong→Loud — see the
// variant decoders below); the 2026-07-16 Kimi smokes showed the same
// web-prior guessing on FIELD NAMES — `Navigate` emitted with `href` for the
// required `route`, twice, identically. Same contract as the value aliases:
// decode-only (the canonical encoder never emits an alias; re-encode
// normalises), and faithful same-concept mappings only — a foreign name for
// the SAME concept is aliased (href→route), a name betraying a DIFFERENT
// concept is NOT (Progress `value`/`percent` vs `fraction`: the 0–100 prior
// would silently mis-scale by 100×). The canonical name always wins when both
// are present. The full alias table + rationale live in WIRE_FORMAT.md's
// lenient-ingest section; the corpus's lenient-accept fixtures pin every
// host to the same set.
let private requireFieldAliased
    (path: string)
    (fields: Map<string, Json>)
    (canonical: string)
    (aliases: string list)
    (expected: string)
    : Result<Json, DecodeError> =
    // Every alias is a declared spelling, read whether or not the canonical one won.
    aliases |> List.iter (logRead fields)

    match tryField fields canonical with
    | Some j -> Ok j
    | None ->
        match aliases |> List.tryPick (fun a -> Map.tryFind a fields) with
        | Some j -> Ok j
        | None -> missingField path canonical expected

let private optFieldAliased (fields: Map<string, Json>) (canonical: string) (aliases: string list) : Json option =
    aliases |> List.iter (logRead fields)

    match tryField fields canonical with
    | Some j -> Some j
    | None -> aliases |> List.tryPick (fun a -> Map.tryFind a fields)

let private requireDiscriminator (path: string) (fields: Map<string, Json>) : Result<string, DecodeError> =
    match tryField fields "$type" with
    | Some(JString s) -> Ok s
    | Some _ -> wrongType (path + ".$type") "JSON string discriminator"
    | None -> missingField path "$type" "DU object must carry a '$type' discriminator string"

/// Result-list traverse over a typed mapper. Every element is decoded — the first
/// error is returned, but a failing element does not stop its siblings from being
/// decoded, so each one's defects are collected (WIRE_FORMAT §29.1; Phase 1935).
let private traverse (f: 'a -> Result<'b, DecodeError>) (xs: 'a list) : Result<'b list, DecodeError> =
    xs |> List.map f |> sequenceAll

let private traverseIndexed (f: int -> 'a -> Result<'b, DecodeError>) (xs: 'a list) : Result<'b list, DecodeError> =
    xs |> List.mapi f |> sequenceAll

/// Decode the `args` array of a `Binding.Invoke` / `Action.Invoke` (Phase 283) — `[{"addr","value"}]`
/// scalar pairs. Shared by both decoders.
let private decodeInvokeArgs (path: string) (j: Json) : Result<(string * string) list, DecodeError> =
    match j with
    | JArray items ->
        items
        |> traverseIndexed (fun i el ->
            let p = sprintf "%s[%d]" path i

            match requireObject p el with
            | Error e -> Error e
            | Ok m ->
                both
                    (requireField p m "addr" "invoke arg addr string"
                     |> Result.bind (requireString (p + ".addr")))
                    (requireField p m "value" "invoke arg value string"
                     |> Result.bind (requireString (p + ".value"))))
    | _ -> wrongType path "JSON array of invoke args"

// ─── Placeholder Node for OnError slot (encoder emits sentinel only) ────

let private placeholderClosureNode<'Msg> : Node<'Msg> =
    { Id = closureSentinel
      Kind =
        NodeKind.Markdown(
            { Citations = []
              Text = TextSource.Literal closureSentinel }
        )
      State = None
      Style = None
      Accessibility = None
      Motion = None
      Fallback = None
      ExtraAttributes = None
      KeptMembers = Fuaran.UI.HostPrelude.KeptMembers.empty
      Tooltip = None
      Visible = None }

// ─── Variant DU decoders ─────────────────────────────────────────────────

let private decodeOrientation (path: string) (j: Json) : Result<Orientation, DecodeError> =
    match j with
    | JString "Vertical" -> Ok Orientation.Vertical
    | JString "Horizontal" -> Ok Orientation.Horizontal
    // Lenient-ingest aliases (decode-only) — the CSS flex-direction prior:
    // a row lays out horizontally, a column vertically. Same-concept mapping.
    | JString "Row"
    | JString "row" -> Ok Orientation.Horizontal
    | JString "Column"
    | JString "column" -> Ok Orientation.Vertical
    | JString s -> unknownEnumCase path s "Vertical | Horizontal"
    | _ -> wrongType path "JSON string (Orientation)"

let private decodeFileReadEncoding (path: string) (j: Json) : Result<FileReadEncoding, DecodeError> =
    match j with
    | JString "Text" -> Ok FileReadEncoding.Text
    | JString "Base64" -> Ok FileReadEncoding.Base64
    | JString "DataUrl" -> Ok FileReadEncoding.DataUrl
    | JString s -> unknownEnumCase path s "Text | Base64 | DataUrl"
    | _ -> wrongType path "JSON string (FileReadEncoding)"

let private decodeBadgeVariant (path: string) (j: Json) : Result<ToneVariant, DecodeError> =
    match j with
    | JString "Neutral" -> Ok ToneVariant.Subdued
    | JString "Brand" -> Ok ToneVariant.Brand
    | JString "Success" -> Ok ToneVariant.Success
    | JString "Warning" -> Ok ToneVariant.Warning
    | JString "Critical" -> Ok ToneVariant.Critical
    | JString "Info" -> Ok ToneVariant.Info
    // Lenient-ingest aliases (decode-only; D79 §16): 'Default' maps to Subdued
    // (BadgeVariant's former Neutral default), 'Danger' maps to Critical.
    | JString "Default" -> Ok ToneVariant.Subdued
    | JString "Danger" -> Ok ToneVariant.Critical
    | JString s -> unknownEnumCase path s "Neutral | Brand | Success | Warning | Critical | Info"
    | _ -> wrongType path "JSON string (BadgeVariant)"

let private decodeButtonVariant (path: string) (j: Json) : Result<ToneVariant * Appearance, DecodeError> =
    match j with
    | JString "Primary" -> Ok(ToneVariant.Brand, Appearance.Solid)
    | JString "Secondary" -> Ok(ToneVariant.Default, Appearance.Outline)
    | JString "Tertiary" -> Ok(ToneVariant.Brand, Appearance.Plain)
    | JString "Destructive" -> Ok(ToneVariant.Critical, Appearance.Solid)
    // Lenient-ingest alias (decode-only): Bootstrap's 'Danger' names the same
    // concept as Destructive.
    | JString "Danger" -> Ok(ToneVariant.Critical, Appearance.Solid)
    | JString s -> unknownEnumCase path s "Primary | Secondary | Tertiary | Destructive"
    | _ -> wrongType path "JSON string (ButtonVariant)"

let private decodeImageVariant (path: string) (j: Json) : Result<ImageVariant, DecodeError> =
    match j with
    | JString "Default" -> Ok ImageVariant.Default
    | JString "Avatar" -> Ok ImageVariant.Avatar
    | JString "Rounded" -> Ok ImageVariant.Rounded
    | JString s -> unknownEnumCase path s "Default | Avatar | Rounded"
    | _ -> wrongType path "JSON string (ImageVariant)"

// Phase 1077 — the three `Image` presentation vocabularies. Each is a BARE
// enum: a plain JSON string in a named field with no `$type` member, so an
// unrecognised case reports at the field's own path with no suffix (§6).
let private decodeImageFit (path: string) (j: Json) : Result<ImageFit, DecodeError> =
    match j with
    | JString "Natural" -> Ok ImageFit.Natural
    | JString "Cover" -> Ok ImageFit.Cover
    | JString "Contain" -> Ok ImageFit.Contain
    | JString s -> unknownEnumCase path s "Natural | Cover | Contain"
    | _ -> wrongType path "JSON string (ImageFit)"

let private decodeImageAspect (path: string) (j: Json) : Result<ImageAspect, DecodeError> =
    match j with
    | JString "Natural" -> Ok ImageAspect.Natural
    | JString "Square" -> Ok ImageAspect.Square
    | JString "FourThree" -> Ok ImageAspect.FourThree
    | JString "ThreeTwo" -> Ok ImageAspect.ThreeTwo
    | JString "SixteenNine" -> Ok ImageAspect.SixteenNine
    | JString s -> unknownEnumCase path s "Natural | Square | FourThree | ThreeTwo | SixteenNine"
    | _ -> wrongType path "JSON string (ImageAspect)"

/// Phase 1119 — `ModalSpec.modality`. Two cases and no lenient spelling: the
/// member decides whether the surface BLOCKS the page, so a value the emitter
/// did not mean must not be coerced into one of the two answers. Absence is
/// already the safe answer (`Modal`, the pre-1119 behaviour), which is why an
/// unknown discriminator is `UNKNOWN_DU_CASE` rather than a silent fallback.
let private decodeModalityKind (path: string) (j: Json) : Result<ModalityKind, DecodeError> =
    match j with
    | JString "Modal" -> Ok ModalityKind.Modal
    | JString "Popover" -> Ok ModalityKind.Popover
    | JString s -> unknownEnumCase path s "Modal | Popover"
    | _ -> wrongType path "JSON string (ModalityKind)"

/// Phase 1536 — `Action.Navigate.target`. A BARE enum (§3.5), so an unrecognised
/// token reports at the field's own path with no `.$type` suffix (§6). Two
/// cases, closed, and no lenient spelling: the HTML tokens a web author reaches
/// for — `_self` / `_blank` / `_parent` / `_top` / a named frame — are NOT
/// accepted as aliases. Two of them (`_parent`, `_top`) are frame-busting
/// gestures a hosted tree must not be able to ask for at all, and accepting the
/// two harmless ones would teach an emitter that the HTML vocabulary is the one
/// in force here. Absence is `Self`, which is the pre-1536 behaviour and the
/// safe answer, so an unknown token is `UNKNOWN_DU_CASE` and never a fallback.
let private decodeNavigateTarget (path: string) (j: Json) : Result<NavigateTarget, DecodeError> =
    match j with
    | JString "Self" -> Ok NavigateTarget.Self
    | JString "Blank" -> Ok NavigateTarget.Blank
    | JString s -> unknownEnumCase path s "Self | Blank"
    | _ -> wrongType path "JSON string (NavigateTarget)"

/// Phase 1116 — `FileUploadSpec.capture`. A BARE enum, so an unrecognised token
/// reports at the field's own path with no `.$type` suffix (§6). The set is
/// closed at the two devices a file picker can stand in front of; a screen, a
/// facing-mode or a live stream is an ADMISSION rather than a spelling a decoder
/// may guess at, so an unknown token is `UNKNOWN_DU_CASE` and never a fallback
/// to one of the two. Absence is the ordinary picker, which is what every
/// document written before this release says.
let private decodeCaptureSource (path: string) (j: Json) : Result<CaptureSource, DecodeError> =
    match j with
    | JString "Camera" -> Ok CaptureSource.Camera
    | JString "Microphone" -> Ok CaptureSource.Microphone
    | JString s -> unknownEnumCase path s "Camera | Microphone"
    | _ -> wrongType path "JSON string (CaptureSource)"

let private decodeImageLoading (path: string) (j: Json) : Result<ImageLoading, DecodeError> =
    match j with
    | JString "Eager" -> Ok ImageLoading.Eager
    | JString "Lazy" -> Ok ImageLoading.Lazy
    | JString s -> unknownEnumCase path s "Eager | Lazy"
    | _ -> wrongType path "JSON string (ImageLoading)"

let private decodeScrollOrientation (path: string) (j: Json) : Result<ScrollOrientation, DecodeError> =
    match j with
    | JString "Vertical" -> Ok ScrollOrientation.Vertical
    | JString "Horizontal" -> Ok ScrollOrientation.Horizontal
    | JString "Both" -> Ok ScrollOrientation.Both
    | JString s -> unknownEnumCase path s "Vertical | Horizontal | Both"
    | _ -> wrongType path "JSON string (ScrollOrientation)"

/// Phase 2755 — a `Curve` field's method, spelled as `Interpolate`'s own `kind`
/// tags (a non-identity mapping: the host case is `MonotoneCubic`, the token
/// `monotoneCubic`).
let private decodeCurveMethod (path: string) (j: Json) : Result<CurveMethod, DecodeError> =
    match j with
    | JString "linear" -> Ok CurveMethod.Linear
    | JString "step" -> Ok CurveMethod.Step
    | JString "monotoneCubic" -> Ok CurveMethod.MonotoneCubic
    | JString s -> unknownEnumCase path s "linear | step | monotoneCubic"
    | _ -> wrongType path "JSON string (CurveMethod)"

let private decodeDateTimeVariant (path: string) (j: Json) : Result<DateTimeVariant, DecodeError> =
    match j with
    | JString "Date" -> Ok DateTimeVariant.Date
    | JString "Time" -> Ok DateTimeVariant.Time
    | JString "DateTime" -> Ok DateTimeVariant.DateTime
    | JString s -> unknownEnumCase path s "Date | Time | DateTime"
    | _ -> wrongType path "JSON string (DateTimeVariant)"

let private decodeMathDisplay (path: string) (j: Json) : Result<MathDisplay, DecodeError> =
    match j with
    | JString "Inline" -> Ok MathDisplay.Inline
    | JString "Block" -> Ok MathDisplay.Block
    | JString s -> unknownEnumCase path s "Inline | Block"
    | _ -> wrongType path "JSON string (MathDisplay)"

let private decodeHeadingVariant (path: string) (j: Json) : Result<StyleRole, DecodeError> =
    match j with
    | JString "Standard" -> Ok StyleRole.None
    | JString "Eyebrow" -> Ok StyleRole.Eyebrow
    | JString "Caption" -> Ok StyleRole.Caption
    | JString "Lead" -> Ok StyleRole.Lede
    // Lenient-ingest alias (decode-only): 'Default' → Standard (StyleRole.None).
    | JString "Default" -> Ok StyleRole.None
    | JString s -> unknownEnumCase path s "Standard | Eyebrow | Caption | Lead"
    | _ -> wrongType path "JSON string (HeadingVariant)"

/// The legal `ToneVariant` names, in one place because two positions now teach them
/// — a `tone` field and (Phase 750) a `TonedPill` tone-map value. A second inline
/// copy is exactly how one of them comes to name six tones.
let private toneVariantNames =
    "Default | Subdued | Brand | Success | Warning | Critical | Info"

let private decodeTone (path: string) (j: Json) : Result<ToneVariant, DecodeError> =
    match j with
    | JString "Default" -> Ok ToneVariant.Default
    | JString "Subdued" -> Ok ToneVariant.Subdued
    | JString "Brand" -> Ok ToneVariant.Brand
    | JString "Success" -> Ok ToneVariant.Success
    | JString "Warning" -> Ok ToneVariant.Warning
    | JString "Critical" -> Ok ToneVariant.Critical
    | JString "Info" -> Ok ToneVariant.Info
    // Phase 460 — lenient-ingest aliases (decode-only; never encoded — canonical
    // re-encode normalises to the DU case names). Faithful semantic mappings only:
    // Positive→Success, Danger/Negative→Critical, Neutral→Default. Documented in
    // WIRE_FORMAT.md's lenient-ingest table; `SchemaGen` stays strict-canonical.
    | JString "Positive" -> Ok ToneVariant.Success
    | JString "Danger"
    | JString "Negative" -> Ok ToneVariant.Critical
    | JString "Neutral" -> Ok ToneVariant.Default
    | JString s -> unknownEnumCase path s toneVariantNames
    | _ -> wrongType path "JSON string (ToneVariant)"

/// Phase 867 — `Metric.trendPolarity`. `Neutral` is RESERVED, not admitted:
/// it is refused here like any other unknown case, so a document using it is a
/// decode error rather than a silent `HigherIsBetter`.
let private trendPolarityNames = "HigherIsBetter | LowerIsBetter"

let private decodeTrendPolarity (path: string) (j: Json) : Result<TrendPolarity, DecodeError> =
    match j with
    | JString "HigherIsBetter" -> Ok TrendPolarity.HigherIsBetter
    | JString "LowerIsBetter" -> Ok TrendPolarity.LowerIsBetter
    | JString s -> unknownEnumCase path s trendPolarityNames
    | _ -> wrongType path "JSON string (TrendPolarity)"

let private decodeWeight (path: string) (j: Json) : Result<StyleWeight, DecodeError> =
    match j with
    | JString "Compact" -> Ok StyleWeight.Compact
    | JString "Standard" -> Ok StyleWeight.Standard
    | JString "Spacious" -> Ok StyleWeight.Spacious
    | JString s -> unknownEnumCase path s "Compact | Standard | Spacious"
    | _ -> wrongType path "JSON string (StyleWeight)"

let private decodeEmphasis (path: string) (j: Json) : Result<Emphasis, DecodeError> =
    match j with
    | JString "Quiet" -> Ok Emphasis.Quiet
    | JString "Normal" -> Ok Emphasis.Normal
    | JString "Loud" -> Ok Emphasis.Loud
    // Phase 460 — lenient-ingest aliases (decode-only; never encoded). Prominence
    // intent survives: Strong/Bold→Loud, Subtle/Muted→Quiet. `StyleWeight` is
    // deliberately NOT aliased (Bold/Heavy is font-weight intent, but the language
    // means density Compact|Standard|Spacious — a mapping would misread the author).
    | JString "Strong"
    | JString "Bold" -> Ok Emphasis.Loud
    | JString "Subtle"
    | JString "Muted" -> Ok Emphasis.Quiet
    // 2026-07-19 collision sweep — `emphasis` is a same-name cross-vocabulary
    // collision (style ENUM here vs behavioural BOOL on Fact/LabelValueRow);
    // models cross it in both directions. A bool in the enum slot projects
    // one-to-one: true ⇒ Loud, false ⇒ Normal. The bool sites' direction
    // lives in `decodeEmphasisFlag`.
    | JBool true -> Ok Emphasis.Loud
    | JBool false -> Ok Emphasis.Normal
    | JString s -> unknownEnumCase path s "Quiet | Normal | Loud"
    | _ -> wrongType path "JSON string (Emphasis)"

/// The behavioural `emphasis` BOOL (Fact / LabelValueRow) — the other half of
/// the same-name collision with the `Emphasis` style enum. ONE shared reader
/// for every bool site (the 0.2.2 coercion lived only on LabelValueRow and
/// only for the exact enum spellings — Fact hard-failed, and the Phase-460
/// alias set never carried over; the 2026-07-19 sweep closed the asymmetry):
/// booleans pass through; the enum AND its aliases project one-to-one
/// (Loud/Strong/Bold ⇒ true, Normal/Quiet/Subtle/Muted ⇒ false); any other
/// string is the didactic reject naming both vocabularies.
let private decodeEmphasisFlag (path: string) (j: Json) : Result<bool, DecodeError> =
    match j with
    | JBool b -> Ok b
    | JString("Loud" | "Strong" | "Bold") -> Ok true
    | JString("Normal" | "Quiet" | "Subtle" | "Muted") -> Ok false
    | JString other ->
        err
            DecodeErrorCode.WRONG_TYPE
            path
            (sprintf
                "expected JSON boolean, got '%s' — this `emphasis` is a BOOL (is this an emphasised row/fact?); the Emphasis style enum (Quiet|Normal|Loud) lives on style/Metric.emphasis. Write true or false"
                other)
            (Some "JSON boolean")
    | _ -> requireBool path j

// Phase 3158 — orthogonal visual appearance and hierarchical surface role.
// Optional on the wire (omitted at `Auto`); semantic decoder restores `Auto`.
let private decodeAppearance (path: string) (j: Json) : Result<Appearance, DecodeError> =
    match j with
    | JString "Auto" -> Ok Appearance.Auto
    | JString "Plain" -> Ok Appearance.Plain
    | JString "Subtle" -> Ok Appearance.Subtle
    | JString "Outline" -> Ok Appearance.Outline
    | JString "Solid" -> Ok Appearance.Solid
    | JString s -> unknownEnumCase path s "Auto | Plain | Subtle | Outline | Solid"
    | _ -> wrongType path "JSON string (Appearance)"

let private decodeSurfaceRole (path: string) (j: Json) : Result<SurfaceRole, DecodeError> =
    match j with
    | JString "Auto" -> Ok SurfaceRole.Auto
    | JString "Canvas" -> Ok SurfaceRole.Canvas
    | JString "Region" -> Ok SurfaceRole.Region
    | JString "Sunken" -> Ok SurfaceRole.Sunken
    | JString "Chrome" -> Ok SurfaceRole.Chrome
    | JString "Overlay" -> Ok SurfaceRole.Overlay
    | JString s -> unknownEnumCase path s "Auto | Canvas | Region | Sunken | Chrome | Overlay"
    | _ -> wrongType path "JSON string (SurfaceRole)"

// Phase 147 — the additive style-role / font-voice DUs. Optional on the wire
// (omitted at default); the style decoder restores the default on absence.
let private decodeStyleRole (path: string) (j: Json) : Result<StyleRole, DecodeError> =
    match j with
    | JString "None" -> Ok StyleRole.None
    | JString "Eyebrow" -> Ok StyleRole.Eyebrow
    | JString "Data" -> Ok StyleRole.Data
    | JString "Lede" -> Ok StyleRole.Lede
    | JString "Caption" -> Ok StyleRole.Caption
    | JString s -> unknownEnumCase path s "None | Eyebrow | Data | Lede | Caption"
    | _ -> wrongType path "JSON string (StyleRole)"

let private decodeFontVoice (path: string) (j: Json) : Result<FontVoice, DecodeError> =
    match j with
    | JString "Default" -> Ok FontVoice.Default
    | JString "Display" -> Ok FontVoice.Display
    | JString "Structural" -> Ok FontVoice.Structural
    | JString s -> unknownEnumCase path s "Default | Display | Structural"
    | _ -> wrongType path "JSON string (FontVoice)"

/// Phase 1472 — the base direction of one authored value. Lower-case on the
/// wire (`auto` / `ltr` / `rtl`), matching the values the isolation is
/// ultimately expressed in and the `LiveRegionKind` / `SortDirection`
/// precedent. An unrecognised token is REFUSED here rather than coerced to
/// `Auto`: a document that meant `rtl` and misspelled it would otherwise
/// render as jumbled digits with nothing said, which is the failure this slot
/// exists to prevent.
let private decodeTextDirection (path: string) (j: Json) : Result<TextDirection, DecodeError> =
    match j with
    | JString "auto" -> Ok TextDirection.Auto
    | JString "ltr" -> Ok TextDirection.Ltr
    | JString "rtl" -> Ok TextDirection.Rtl
    | JString s -> unknownEnumCase path s "auto | ltr | rtl"
    | _ -> wrongType path "JSON string (TextDirection)"

let private decodeColumnWidth (path: string) (j: Json) : Result<ColumnWidth, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        match requireDiscriminator path fields with
        | Error e -> Error e
        | Ok "Auto" -> Ok ColumnWidth.Auto
        | Ok "Fixed" ->
            match requireField path fields "pixels" "integer pixel count" with
            | Error e -> Error e
            | Ok v -> requireInt (path + ".pixels") v |> Result.map ColumnWidth.Fixed
        | Ok "Flex" ->
            match requireField path fields "weight" "float weight" with
            | Error e -> Error e
            | Ok v -> requireFloat (path + ".weight") v |> Result.map ColumnWidth.Flex
        | Ok s -> unknownDuCase path s "Auto | Fixed | Flex"

let private decodeChartKind (path: string) (j: Json) : Result<ChartKind, DecodeError> =
    match j with
    | JString "Line" -> Ok ChartKind.Line
    | JString "Bar" -> Ok ChartKind.Bar
    | JString "Area" -> Ok ChartKind.Area
    | JString "Pie" -> Ok ChartKind.Pie
    | JString "Scatter" -> Ok ChartKind.Scatter
    | JString "Heatmap" -> Ok ChartKind.Heatmap
    | JString "Donut" -> Ok ChartKind.Donut
    | JString "Histogram" -> Ok ChartKind.Histogram
    | JString "BoxPlot" -> Ok ChartKind.BoxPlot
    | JString "RangeBar" -> Ok ChartKind.RangeBar
    | JString "Treemap" -> Ok ChartKind.Treemap
    | JString "Sankey" -> Ok ChartKind.Sankey
    | JString "Choropleth" -> Ok ChartKind.Choropleth
    | JString "Fan" -> Ok ChartKind.Fan
    | JString "NestedFunnel" -> Ok ChartKind.NestedFunnel
    | JString "Dumbbell" -> Ok ChartKind.Dumbbell
    | JString "Waterfall" -> Ok ChartKind.Waterfall
    | JString "Slope" -> Ok ChartKind.Slope
    | JString "CorrespondenceMap" -> Ok ChartKind.CorrespondenceMap
    | JString s ->
        unknownEnumCase
            path
            s
            "Line | Bar | Area | Pie | Scatter | Heatmap | Donut | Histogram | BoxPlot | RangeBar | Treemap | Sankey | Choropleth | Fan | NestedFunnel | Dumbbell | Waterfall | Slope | CorrespondenceMap"
    | _ -> wrongType path "JSON string (ChartKind)"

/// A `DataGrid`'s `pageSize`: an integer of 1 or more (Phase 2965: one rule, read by the grid
/// decoder and its `UpdateProp` twin).
let private decodePageSize (path: string) (j: Json) : Result<int, DecodeError> =
    match j with
    | JNumber n when n >= 1.0 && n = floor n -> Ok(int n)
    | _ -> wrongType path "JSON number (integer page size of 1 or more)"

/// A `Switch`'s `autoAdvanceMs`: a positive integer (Phase 2965: one rule, read by the switch
/// decoder and its `UpdateProp` twin).
let private decodeAutoAdvanceMs (path: string) (j: Json) : Result<int, DecodeError> =
    match j with
    | JNumber n when n > 0.0 && n = floor n -> Ok(int n)
    | _ -> wrongType path "JSON number (positive integer milliseconds)"

/// A `Box`'s `role` (Phase 2965 / Phase 3159 D78: strict 7-case landmark enum;
/// legacy `"Dashboard" | "Card" | "Separator"` lowering lives on `"Box"` decode).
let private decodeBoxRole (path: string) (j: Json) : Result<BoxRole, DecodeError> =
    requireString path j
    |> Result.bind (fun s ->
        match s with
        | "Group" -> Ok BoxRole.Group
        | "Section" -> Ok BoxRole.Section
        | "Main" -> Ok BoxRole.Main
        | "Navigation" -> Ok BoxRole.Navigation
        | "Aside" -> Ok BoxRole.Aside
        | "Header" -> Ok BoxRole.Header
        | "Footer" -> Ok BoxRole.Footer
        | other -> unknownEnumCase path other "Group | Section | Main | Navigation | Aside | Header | Footer")

/// Bounded keyboard navigation / command key for a focusable `Box` (Phase 3180, D81).
let private decodeBoxKey (path: string) (j: Json) : Result<BoxKey, DecodeError> =
    requireString path j
    |> Result.bind (fun s ->
        match s with
        | "ArrowUp" -> Ok BoxKey.ArrowUp
        | "ArrowDown" -> Ok BoxKey.ArrowDown
        | "ArrowLeft" -> Ok BoxKey.ArrowLeft
        | "ArrowRight" -> Ok BoxKey.ArrowRight
        | "Enter" -> Ok BoxKey.Enter
        | "Escape" -> Ok BoxKey.Escape
        | "Home" -> Ok BoxKey.Home
        | "End" -> Ok BoxKey.End
        | other ->
            unknownEnumCase path other "ArrowUp | ArrowDown | ArrowLeft | ArrowRight | Enter | Escape | Home | End")

/// A `Link`'s `protection`, whose one wire token is `email` (Phase 2965: one rule, read by the
/// Link decoder and its `UpdateProp` twin).
let private decodeLinkProtection (path: string) (j: Json) : Result<LinkProtection, DecodeError> =
    requireString path j
    |> Result.bind (function
        | "email" -> Ok LinkProtection.Email
        | other ->
            Error(
                DecodeError.create
                    DecodeErrorCode.UNKNOWN_DU_CASE
                    path
                    ("unknown LinkProtection case: " + other)
                    (Some "\"email\"")
            ))

let private decodeChartLegendPosition (path: string) (j: Json) : Result<ChartLegendPosition, DecodeError> =
    match j with
    | JString "Top" -> Ok ChartLegendPosition.Top
    | JString "Right" -> Ok ChartLegendPosition.Right
    | JString "Bottom" -> Ok ChartLegendPosition.Bottom
    | JString "None" -> Ok ChartLegendPosition.None
    | JString "EndsWithSeries" -> Ok ChartLegendPosition.EndsWithSeries
    | JString s -> unknownEnumCase path s "Top | Right | Bottom | None | EndsWithSeries"
    | _ -> wrongType path "JSON string (ChartLegendPosition)"

let private decodeChartDataLabels (path: string) (j: Json) : Result<ChartDataLabels, DecodeError> =
    match j with
    | JString "Off" -> Ok ChartDataLabels.Off
    | JString "Ends" -> Ok ChartDataLabels.Ends
    | JString s -> unknownEnumCase path s "Off | Ends"
    | _ -> wrongType path "JSON string (ChartDataLabels)"

let private decodeChartXScale (path: string) (j: Json) : Result<ChartXScale, DecodeError> =
    match j with
    | JString "Category" -> Ok ChartXScale.Category
    | JString "Temporal" -> Ok ChartXScale.Temporal
    | JString "Instant" -> Ok ChartXScale.Instant
    | JString s -> unknownEnumCase path s "Category | Temporal | Instant"
    | _ -> wrongType path "JSON string (ChartXScale)"

let private decodeChartSeriesKind (path: string) (j: Json) : Result<ChartSeriesKind, DecodeError> =
    match j with
    | JString "Bar" -> Ok ChartSeriesKind.Bar
    | JString "Line" -> Ok ChartSeriesKind.Line
    | JString "Area" -> Ok ChartSeriesKind.Area
    | JString s -> unknownEnumCase path s "Bar | Line | Area"
    | _ -> wrongType path "JSON string (ChartSeriesKind)"

let private decodeChartSeriesAxis (path: string) (j: Json) : Result<ChartSeriesAxis, DecodeError> =
    match j with
    | JString "Primary" -> Ok ChartSeriesAxis.Primary
    | JString "Secondary" -> Ok ChartSeriesAxis.Secondary
    | JString s -> unknownEnumCase path s "Primary | Secondary"
    | _ -> wrongType path "JSON string (ChartSeriesAxis)"

let private decodeChartSeriesRole (path: string) (j: Json) : Result<ChartSeriesRole, DecodeError> =
    match j with
    | JString "Actual" -> Ok ChartSeriesRole.Actual
    | JString "Forecast" -> Ok ChartSeriesRole.Forecast
    | JString "Comparison" -> Ok ChartSeriesRole.Comparison
    | JString s -> unknownEnumCase path s "Actual | Forecast | Comparison"
    | _ -> wrongType path "JSON string (ChartSeriesRole)"

let private decodeAriaRole (path: string) (j: Json) : Result<AriaRole, DecodeError> =
    match j with
    | JString "button" -> Ok AriaRole.Button
    | JString "link" -> Ok AriaRole.Link
    | JString "dialog" -> Ok AriaRole.Dialog
    | JString "alert" -> Ok AriaRole.Alert
    | JString "status" -> Ok AriaRole.Status
    | JString "banner" -> Ok AriaRole.Banner
    | JString "navigation" -> Ok AriaRole.Navigation
    | JString "main" -> Ok AriaRole.Main
    | JString "form" -> Ok AriaRole.Form
    | JString "region" -> Ok AriaRole.Region
    | JString "heading" -> Ok AriaRole.Heading
    | JString "progressbar" -> Ok AriaRole.Progressbar
    | JString "tab" -> Ok AriaRole.Tab
    | JString "tablist" -> Ok AriaRole.Tablist
    | JString "tabpanel" -> Ok AriaRole.Tabpanel
    // Any other string is treated as AriaRole.Custom — the encoder
    // emits Custom roles as the raw string, indistinguishable on the
    // wire from the named cases. v1 limitation: a future encoder
    // refinement that tags Custom explicitly would let the decoder
    // recover the original case shape; today, decode is best-effort.
    | JString s -> Ok(AriaRole.Custom s)
    | _ -> wrongType path "JSON string (ARIA role)"

let private decodeLiveRegion (path: string) (j: Json) : Result<LiveRegionKind, DecodeError> =
    match j with
    | JString "polite" -> Ok LiveRegionKind.Polite
    | JString "assertive" -> Ok LiveRegionKind.Assertive
    | JString "off" -> Ok LiveRegionKind.Off
    | JString s -> unknownEnumCase path s "polite | assertive | off"
    | _ -> wrongType path "JSON string (LiveRegionKind)"

/// Phase 959 — the `Accessibility` trait's near-miss set (the Phase 863
/// discipline applied to the §3.1 trait).
///
/// Rule 2's tolerance of unknown keys is right for a slot a future profile may
/// add and wrong for a near miss of one that exists: the tree decodes,
/// validates and renders while the declaration does nothing. That silence is
/// sharper here than anywhere else in the vocabulary, and for a reason peculiar
/// to this trait — the trait has **no visible output**. A mislabelled column is
/// on screen; an ignored `ariaLabel` is invisible to the author in both
/// directions, so the refusal is the only feedback that will ever arrive. An
/// author's accessibility intent would otherwise simply vanish.
///
/// **Refused rather than aliased**, deliberately, and note the argument differs
/// from the grid's. There the names were not synonyms; here `ariaLabel` IS an
/// unambiguous synonym, so §16's admission test turns on the other half of its
/// rule — a shorthand earns its place by being a *genuine assist* to the
/// emitting model, and a six-character key rename is not that. Aliasing would
/// buy nothing and spend the one channel that teaches the vocabulary. `live` is
/// the sharpest case: it is not merely a rename, because the HTML idiom it
/// comes from also spells a BOOLEAN (`aria-live` on/off), so an alias would
/// bind a possibly-boolean prior onto a closed three-token set. Refusing names
/// the key AND the tokens.
///
/// Three families, grouped by the slot each points at:
///   - the ARIA ATTRIBUTE name where the wire wants the slot name (`aria-*`),
///   - its camelCase JSX/React spelling (`aria*`),
///   - the un-prefixed or un-cased slot name (`live`, `labelledby`, …).
///
/// Two entries are named by MEASURED evidence rather than derived: across
/// 12,722 language-tier emissions in the evaluation corpora, `live` appears 6
/// times against `liveRegion`'s 12 — a third of all live-region declarations
/// were being dropped on the floor — and `ariaLabel` once against `label`'s 44.
/// The rest of each family rides in with them: a set that refused only the two
/// spellings we happened to observe would teach nothing about the third.
///
/// The `liveRegion` TOKENS need no entry here and that is not an omission: an
/// unknown bare-enum token already raises `UNKNOWN_DU_CASE` naming the closed
/// set (§3.5), and `role` is deliberately open to any role NAME. Only the KEYS
/// were silent, because only unknown keys are tolerated.
let private accessibilityNearMisses =
    [ "aria-label", "label — the accessible name, a Binding<string> (a bare string is the §3.6 shorthand)"
      "ariaLabel", "label — the accessible name, a Binding<string> (a bare string is the §3.6 shorthand)"
      "aria-labelledby", "labelledBy — the id of a sibling node whose text carries the name"
      "ariaLabelledBy", "labelledBy — the id of a sibling node whose text carries the name"
      "labelledby", "labelledBy — the slot name is camelCase on the wire, not the ARIA attribute spelling"
      "aria-describedby", "describedBy — the id of a sibling node whose text carries the description"
      "ariaDescribedBy", "describedBy — the id of a sibling node whose text carries the description"
      "describedby", "describedBy — the slot name is camelCase on the wire, not the ARIA attribute spelling"
      "aria-role", "role — the ARIA role NAME as a bare string"
      "ariaRole", "role — the ARIA role NAME as a bare string"
      "aria-live", "liveRegion — the closed token set \"polite\" / \"assertive\" / \"off\""
      "ariaLive", "liveRegion — the closed token set \"polite\" / \"assertive\" / \"off\""
      "live", "liveRegion — the closed token set \"polite\" / \"assertive\" / \"off\""
      "liveregion", "liveRegion — the closed token set \"polite\" / \"assertive\" / \"off\""
      "aria-hidden", "hidden — a Binding<bool> (a bare bool is the §3.6 shorthand)"
      "ariaHidden", "hidden — a Binding<bool> (a bare bool is the §3.6 shorthand)" ]

/// Walked in declaration order, so which defect surfaces first is deterministic
/// across the five hosts.
let private accessibilityNearMiss (path: string) (fields: Map<string, Json>) : Result<unit, DecodeError> =
    accessibilityNearMisses
    |> List.choose (fun (name, canonical) ->
        match tryField fields name with
        | Some _ ->
            Some(
                err
                    DecodeErrorCode.WRONG_TYPE
                    (path + "." + name)
                    (sprintf
                        "'%s' is not part of the accessibility vocabulary — it would be ignored, not honoured, and the intent would reach assistive technology as nothing at all"
                        name)
                    (Some canonical)
            )
        | None -> None)
    // Every near miss present is its own defect (WIRE_FORMAT §29.1), so each
    // is constructed (`List.choose` is eager); the first is returned.
    |> List.tryHead
    |> Option.defaultValue (Ok())

// ─── CellFormat ──────────────────────────────────────────────────────────

// Phase 819 — the Duration / RelativeTime format enums. Defined ahead of
// `decodeCellFormat` (which references them); `decodeFormat` below shares
// them (`decodeRelativeTimeUnit` moved up from the Format section for the
// same reason).
let private decodeDurationUnit (path: string) (j: Json) : Result<DurationUnit, DecodeError> =
    match j with
    | JString "Seconds" -> Ok DurationUnit.Seconds
    | JString "Minutes" -> Ok DurationUnit.Minutes
    | JString "Hours" -> Ok DurationUnit.Hours
    | JString s -> unknownEnumCase path s "Seconds | Minutes | Hours"
    | _ -> wrongType path "JSON string (DurationUnit)"

let private decodeDurationStyle (path: string) (j: Json) : Result<DurationStyle, DecodeError> =
    match j with
    | JString "Compact" -> Ok DurationStyle.Compact
    | JString "Clock" -> Ok DurationStyle.Clock
    | JString "Long" -> Ok DurationStyle.Long
    | JString s -> unknownEnumCase path s "Compact | Clock | Long"
    | _ -> wrongType path "JSON string (DurationStyle)"

let private decodeRelativeTimeUnit (path: string) (j: Json) : Result<RelativeTimeUnit, DecodeError> =
    match j with
    | JString "Second" -> Ok RelativeTimeUnit.Second
    | JString "Minute" -> Ok RelativeTimeUnit.Minute
    | JString "Hour" -> Ok RelativeTimeUnit.Hour
    | JString "Day" -> Ok RelativeTimeUnit.Day
    | JString "Week" -> Ok RelativeTimeUnit.Week
    | JString "Month" -> Ok RelativeTimeUnit.Month
    | JString "Year" -> Ok RelativeTimeUnit.Year
    | JString s -> unknownEnumCase path s "Second | Minute | Hour | Day | Week | Month | Year"
    | _ -> wrongType path "JSON string (RelativeTimeUnit)"

/// Phase 1533 — the resolution a `Binding.Now` declares for the host instant.
/// FOUR members, a strict subset of `RelativeTimeUnit`'s seven: `Week` /
/// `Month` / `Year` are REFUSED here rather than quietly accepted, because this
/// is a truncation of a calendar instant and those three have no truncation
/// five hosts agree on (which weekday starts a week; which calendar).
let private decodeTimeGrain (path: string) (j: Json) : Result<TimeGrain, DecodeError> =
    match j with
    | JString "Second" -> Ok TimeGrain.Second
    | JString "Minute" -> Ok TimeGrain.Minute
    | JString "Hour" -> Ok TimeGrain.Hour
    | JString "Day" -> Ok TimeGrain.Day
    | JString s -> unknownEnumCase path s "Second | Minute | Hour | Day"
    | _ -> wrongType path "JSON string (TimeGrain)"

let private decodeLocaleSource (path: string) (j: Json) : Result<LocaleSource, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        match requireDiscriminator path fields with
        | Error e -> Error e
        | Ok "Ambient" -> Ok LocaleSource.Ambient
        | Ok "Explicit" ->
            match requireField path fields "tag" "BCP-47 locale tag string" with
            | Error e -> Error e
            | Ok j -> requireString (path + ".tag") j |> Result.map LocaleSource.Explicit
        | Ok s -> unknownDuCase path s "Ambient | Explicit"

let private decodeCellFormat (path: string) (j: Json) : Result<CellFormat, DecodeError> =
    // Phase 2490 — a figure case's optional `locale`; absent decodes `None`.
    // Phase 2499 — `Currency` carries the optional `decimals` the other two do.
    let optionalDecimals fields =
        match tryField fields "decimals" with
        | None -> Ok None
        | Some j -> requireInt (path + ".decimals") j |> Result.map Some

    let optionalLocale fields =
        match tryField fields "locale" with
        | None -> Ok None
        | Some j -> decodeLocaleSource (path + ".locale") j |> Result.map Some

    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        match requireDiscriminator path fields with
        | Error e -> Error e
        | Ok "None" -> Ok CellFormat.None
        | Ok "Number" ->
            both (optionalDecimals fields) (optionalLocale fields)
            |> Result.map CellFormat.Number
        | Ok "Currency" ->
            match requireField path fields "code" "ISO currency code string" with
            | Error e -> Error e
            | Ok j ->
                both (requireString (path + ".code") j) (both (optionalDecimals fields) (optionalLocale fields))
                |> Result.map (fun (code, (decimals, locale)) -> CellFormat.Currency(code, decimals, locale))
        | Ok "Percent" ->
            both (optionalDecimals fields) (optionalLocale fields)
            |> Result.map CellFormat.Percent
        | Ok "SignificantDigits" ->
            match requireField path fields "digits" "integer digit count" with
            | Error e -> Error e
            | Ok j -> requireInt (path + ".digits") j |> Result.map CellFormat.SignificantDigits
        // Phase 1811 — `DateTime` is canonical; `Date` is its §16 lenient alias
        // (the pre-rename spelling), decoded to the same value and re-encoded
        // canonical. Never emitted.
        | Ok "DateTime"
        | Ok "Date" ->
            match requireField path fields "format" "format string" with
            | Error e -> Error e
            | Ok j -> requireString (path + ".format") j |> Result.map CellFormat.DateTime
        | Ok "Duration" ->
            // Phase 819 — trendable duration cells: raw float counts `unit`s,
            // rendered per `style`.
            both
                (requireField path fields "unit" "DurationUnit string"
                 |> Result.bind (decodeDurationUnit (path + ".unit")))
                (requireField path fields "style" "DurationStyle string"
                 |> Result.bind (decodeDurationStyle (path + ".style")))
            |> Result.map (fun (unit, style) -> CellFormat.Duration(unit, style))
        | Ok "RelativeTime" ->
            // Phase 819 — cell-vocabulary parity with `Format.RelativeTime`.
            match requireField path fields "unit" "RelativeTimeUnit string" with
            | Error e -> Error e
            | Ok j -> decodeRelativeTimeUnit (path + ".unit") j |> Result.map CellFormat.RelativeTime
        | Ok "Custom" ->
            // Encoder writes the fn as `<closure>`; decode to a placeholder
            // that returns the sentinel for any CellValue input.
            Ok(CellFormat.Custom(fun _ -> closureSentinel))
        | Ok s ->
            unknownDuCase
                path
                s
                "None | Number | Currency | Percent | SignificantDigits | DateTime | Duration | RelativeTime | Custom"

// ─── Format / LocaleSource (Phase 102) ───────────────────────────────────

let private decodeDateStyle (path: string) (j: Json) : Result<DateStyle, DecodeError> =
    match j with
    | JString "Short" -> Ok DateStyle.Short
    | JString "Medium" -> Ok DateStyle.Medium
    | JString "Long" -> Ok DateStyle.Long
    | JString "Full" -> Ok DateStyle.Full
    | JString s -> unknownEnumCase path s "Short | Medium | Long | Full"
    | _ -> wrongType path "JSON string (DateStyle)"

/// Phase 1810 — the time-of-day half of the style pair. A separate closed set
/// from `DateStyle` with the same four spellings.
let private decodeTimeStyle (path: string) (j: Json) : Result<TimeStyle, DecodeError> =
    match j with
    | JString "Short" -> Ok TimeStyle.Short
    | JString "Medium" -> Ok TimeStyle.Medium
    | JString "Long" -> Ok TimeStyle.Long
    | JString "Full" -> Ok TimeStyle.Full
    | JString s -> unknownEnumCase path s "Short | Medium | Long | Full"
    | _ -> wrongType path "JSON string (TimeStyle)"

// (`decodeRelativeTimeUnit` lives beside `decodeCellFormat` above since
// Phase 819 — both format vocabularies reference it.)

let private decodeFormat (path: string) (j: Json) : Result<Format, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        match requireDiscriminator path fields with
        | Error e -> Error e
        | Ok "Number" ->
            match tryField fields "decimals" with
            | None -> Ok(Format.Number None)
            | Some j -> requireInt (path + ".decimals") j |> Result.map (fun d -> Format.Number(Some d))
        | Ok "Currency" ->
            match requireField path fields "isoCode" "ISO-4217 currency code string" with
            | Error e -> Error e
            | Ok j ->
                // Phase 2499 — an optional `decimals`, the formatter's fraction digits.
                let decimals =
                    match tryField fields "decimals" with
                    | None -> Ok None
                    | Some j -> requireInt (path + ".decimals") j |> Result.map Some

                both (requireString (path + ".isoCode") j) decimals
                |> Result.map Format.Currency
        | Ok "Percent" ->
            match tryField fields "decimals" with
            | None -> Ok(Format.Percent None)
            | Some j ->
                requireInt (path + ".decimals") j
                |> Result.map (fun d -> Format.Percent(Some d))
        // Phase 1811 — `DateTime` is canonical (an honest name once 1810 made
        // the formatter render a time of day); `Date` is its §16 lenient alias,
        // decoded to the same value and re-encoded canonical. Never emitted.
        | Ok "DateTime"
        | Ok "Date" ->
            // Phase 1810 — BOTH style slots are optional: `timeStyle` alone is
            // a time of day, both together a date-time, `dateStyle` alone the
            // shape every pre-1810 document carries. Neither present decodes
            // structurally and is refused by the validator (FUARAN155), not
            // here — the rule is semantic, and a decode refusal would hide it
            // behind a shape error.
            let dateStyle =
                match tryField fields "dateStyle" with
                | None -> Ok None
                | Some j -> decodeDateStyle (path + ".dateStyle") j |> Result.map Some

            let timeStyle =
                match tryField fields "timeStyle" with
                | None -> Ok None
                | Some j -> decodeTimeStyle (path + ".timeStyle") j |> Result.map Some

            match dateStyle, timeStyle with
            | Error e, _
            | _, Error e -> Error e
            | Ok d, Ok t -> Ok(Format.DateTime(d, t))
        | Ok "RelativeTime" ->
            match requireField path fields "unit" "RelativeTimeUnit string" with
            | Error e -> Error e
            | Ok j -> decodeRelativeTimeUnit (path + ".unit") j |> Result.map Format.RelativeTime
        | Ok "Duration" ->
            // Phase 819 — locale-independent duration formatting.
            both
                (requireField path fields "unit" "DurationUnit string"
                 |> Result.bind (decodeDurationUnit (path + ".unit")))
                (requireField path fields "style" "DurationStyle string"
                 |> Result.bind (decodeDurationStyle (path + ".style")))
            |> Result.map (fun (unit, style) -> Format.Duration(unit, style))
        | Ok "Since" ->
            // Phase 1533 — the INSTANT-reading twin of `RelativeTime`. `unit` is
            // OPTIONAL, and its absence is not a default: it is the
            // auto-selection request, resolved from the fixed threshold table in
            // WIRE_FORMAT 4b. Present-but-unreadable is still a refusal.
            match tryField fields "unit" with
            | None -> Ok(Format.Since None)
            | Some j ->
                decodeRelativeTimeUnit (path + ".unit") j
                |> Result.map (fun u -> Format.Since(Some u))
        | Ok s -> unknownDuCase path s "Number | Currency | Percent | DateTime | RelativeTime | Duration | Since"

// ─── obj best-effort decoder (Binding<obj> static seam ONLY) ─────────────
//
// Symmetric with `CanonicalJson.appendObj`: the encoder writes recognised
// primitives as JSON natively + everything else as the `"<opaque>"`
// sentinel. The decoder rebuilds the obj structurally from the JSON AST;
// `"<opaque>"` stays as the sentinel string (the encoder explicitly threw
// away the original CLR type, so the decoder doesn't try to reconstruct).
// The JSON-valued payload positions (Custom props / action payloads / I18n
// args / UpdateProp wire values) decode via `decodeJVal` below instead —
// structured, null-rejecting, faithfully re-encodable.
//
// Number caveat: Fable.SimpleJson surfaces every number as float (no
// int/float distinction in the AST). An int written by the encoder
// round-trips back as float — exact for the int53 range; consumers that
// need the int re-cast at the call site.

let rec private decodeObj (j: Json) : obj =
    match j with
    | JNull -> box null
    | JString s when s = opaqueSentinel -> box opaqueSentinel
    | JString s -> box s
    | JBool b -> box b
    | JNumber n -> box n
    | JArray xs -> box (xs |> List.map decodeObj)
    | JObject fields -> box (fields |> Map.map (fun _ v -> decodeObj v))

/// Decode a JSON-valued payload position to the structured `JVal` AST —
/// null-rejecting per the no-null wire model (see `jsonToJValStrict`).
let private decodeJVal (path: string) (j: Json) : Result<JVal, DecodeError> = jsonToJValStrict 1 path j

let private decodeJValMap (path: string) (j: Json) : Result<Map<string, JVal>, DecodeError> =
    match requireMap path j with
    | Error e -> Error e
    | Ok fields ->
        // Every member, then the first error (WIRE_FORMAT §29.1).
        fields
        |> Map.toList
        |> List.map (fun (k, v) -> decodeJVal (path + "." + k) v |> Result.map (fun jv -> k, jv))
        |> sequenceAll
        |> Result.map Map.ofList

/// Phase 3179 (D80) — decode a `Box.themeScope` map. Keys must match the
/// closed custom-property prefix `^--fuaran-[a-z0-9-]+$` and values must be
/// non-empty stylesheet-safe CSS strings (`isSafeThemeScopeValue`). Invalid
/// entries fail at decode with `WRONG_TYPE` rather than silently leaking or
/// dropping tokens on decode.
let private decodeThemeScopeMap (path: string) (j: Json) : Result<Map<string, string>, DecodeError> =
    match requireMap path j with
    | Error e -> Error e
    | Ok fields ->
        fields
        |> Map.toList
        |> traverse (fun (k, v) ->
            let ep = path + "." + k

            if not (Fuaran.UI.EmissionGrammar.isFuaranCustomPropertyName k) then
                wrongType ep "custom property name matching '^--fuaran-[a-z0-9-]+$'"
            else
                requireString ep v
                |> Result.bind (fun value ->
                    if Fuaran.UI.EmissionGrammar.isSafeThemeScopeValue value then
                        Ok(k, value)
                    else
                        wrongType
                            ep
                            "non-empty safe CSS custom property value (no ';', '{', '}', '\\', '<', '>', control chars, '/*', 'url(', or 'expression(')"))
        |> Result.map Map.ofList

// ─── IconSource ─────────────────────────────────────────────────────────

let private decodeIconSource (path: string) (j: Json) : Result<IconSource, DecodeError> =
    requireString path j |> Result.map IconSource

// ─── Binding decoders — typed per slot ──────────────────────────────────
//
// The decoder is `Node<obj>`-shaped (storage-shape erasure), but
// individual Spec records carry typed Bindings — `MetricSpec.Source :
// Binding<float>`, `StepperSpec.ActiveStep : Binding<int>`, etc. Each
// typed Binding decoder:
//   - Decodes the wire-form discriminator object.
//   - For `Static`, runs the slot-typed value parser.
//   - For `Query` (Phase 421) / `Selection` (Phase 427), returns an
//     IDENTITY accessor (`unbox<'T>`) — the typed closure was lost to the
//     `<closure>` sentinel on encode, but the host-fed / store-written
//     value must still flow to decoded readers.
//   - For `Computed`, returns a placeholder computed.
//   - For `I18n`, decodes the optional args map (always `Binding<obj>`).
//
// `decodeBindingObj` is the obj-typed flavour used by `TreeOp.ReplaceBinding`
// and `Binding.I18n` args; the typed flavours dispatch to a parametric
// generator below.

/// Fuaran-UI Phase 1534 / 1662 — one walk over a `ColExpr`, answering both
/// questions this wire asks of an expression: how many nodes it carries, and
/// whether it names a `col`.
///
/// The walk is written here rather than taken from `Fuaran.Core` because Core
/// has no reason to hold either question: `Col` is perfectly ordinary in a
/// pipeline expression, and the node ceiling is this WIRE's limit, not the
/// algebra's. One traversal answers both, so a pathological expression is
/// counted while it is being scanned rather than twice.
///
/// The count is CAPPED — the walk stops descending once it passes
/// `WireLimits.MaxExprNodes` — so a returned count above the ceiling means
/// "over it" and is not a true total. Neither caller wants the true figure, and
/// a hostile expression is exactly the input that must not be walked to the end.
///
/// Phase 1662 split this out of `exprAdmissible` because §21.8's node bound now
/// covers the expressions a `Transform` pipeline embeds as well, and there a
/// `col` is perfectly ordinary: the two verdicts have two callers now, and only
/// one of them wants the second. That is also why the walk no longer stops on
/// `sawCol` — short-circuiting on it would UNDER-count, which on the pipeline
/// caller would silently admit a bypass vector rather than refuse it.
let private scanExpr (expr: Fuaran.Compute.ColExpr) : struct (int * bool) =
    let mutable count = 0
    let mutable sawCol = false

    let rec walk (e: Fuaran.Compute.ColExpr) =
        count <- count + 1

        if count <= Fuaran.UI.WireLimits.MaxExprNodes then
            match e with
            | Fuaran.Compute.Col _ -> sawCol <- true
            | Fuaran.Compute.ColExpr.Lit _
            | Fuaran.Compute.ColExpr.Param _
            // A `now` literal at a grain (Core 0.23.0) is a leaf: no column, no children.
            | Fuaran.Compute.Now _
            // A function body's read of its parameter (Fuaran.Compute 0.43.0) is a leaf too: it names a
            // parameter, not a column, and the evaluator refuses one outside a definition by name.
            | Fuaran.Compute.Arg _ -> ()
            | Fuaran.Compute.Binary(_, l, r) ->
                walk l
                walk r
            | Fuaran.Compute.Not x
            | Fuaran.Compute.Cast(_, x)
            // A unit conversion (Fuaran.Compute 0.40.0): its operand is the one child, and the target
            // unit is a declaration, not a node.
            | Fuaran.Compute.Convert(x, _)
            // A curve read (Fuaran.Compute 0.43.0): the operand is the one child; the knots, the kind
            // and the outside rule are declarations, not nodes.
            | Fuaran.Compute.Interpolate(x, _, _, _)
            // The same curve with its knots read from a named list parameter (Fuaran.Compute
            // 0.49.0), unbound or bound by substitution (0.50.0): the operand is still the one
            // child, and the parameter's name and value are declarations, not nodes.
            | Fuaran.Compute.InterpolateParam(x, _, _, _)
            | Fuaran.Compute.InterpolateBound(x, _, _, _, _)
            | Fuaran.Compute.IsNull x -> walk x
            | Fuaran.Compute.Coalesce xs
            | Fuaran.Compute.ApplyFn(_, xs)
            // A call of a pipeline-defined function (Fuaran.Compute 0.43.0): its arguments are the
            // children. The expansion's own size is bounded by the evaluator (`FnDef.expand`).
            | Fuaran.Compute.Call(_, xs) -> List.iter walk xs
            | Fuaran.Compute.Case(cases, elseExpr) ->
                cases
                |> List.iter (fun (w, t) ->
                    walk w
                    walk t)

                walk elseExpr
            | Fuaran.Compute.InList(x, items) ->
                walk x
                List.iter walk items
            | Fuaran.Compute.InParam(x, _) -> walk x
            // The exact-decimal nodes (Fuaran.Compute 0.36.0): both operands are children, and the
            // rounding's scale is a slot on the wire — a literal or a param — counted as the one
            // leaf it is, exactly as a `Lit` / `Param` operand is.
            | Fuaran.Compute.Quotient(dividend, divisor, rounding) ->
                walk dividend
                walk divisor
                walkScale rounding.Scale
            | Fuaran.Compute.Rounded(x, rounding) ->
                walk x
                walkScale rounding.Scale

    and walkScale (scale: Fuaran.Compute.Slot<int>) =
        match scale with
        | Fuaran.Compute.Slot.Lit _
        | Fuaran.Compute.Slot.Param _ -> count <- count + 1

    walk expr
    struct (count, sawCol)

/// Fuaran-UI Phase 1534 — the two structural rules a `Binding.Expr`'s
/// expression must satisfy, checked once at decode over the whole tree.
let private exprAdmissible (path: string) (expr: Fuaran.Compute.ColExpr) : Result<unit, DecodeError> =
    let struct (count, sawCol) = scanExpr expr

    if sawCol then
        Error(
            DecodeError.create
                DecodeErrorCode.WRONG_TYPE
                path
                "a `col` reference is not admitted inside an Expr binding — an Expr evaluates against its params alone and has no row for a column name to read. Use `Binding.Transform`, whose source supplies the frame, and put the column expression in a `derive` step"
                (Some "a ColExpr over `param` / `lit` / operators only (no `col`)")
        )
    elif count > Fuaran.UI.WireLimits.MaxExprNodes then
        Error(
            DecodeError.create
                DecodeErrorCode.LIMIT_EXCEEDED
                path
                (sprintf
                    "expression exceeds the maximum of %d expression nodes (WIRE_FORMAT 21)"
                    Fuaran.UI.WireLimits.MaxExprNodes)
                (Some(sprintf "at most %d ColExpr nodes in one Expr binding" Fuaran.UI.WireLimits.MaxExprNodes))
        )
    else
        Ok()

/// Fuaran-UI Phase 1662 — §21.8's node bound over the expressions a
/// `Binding.Transform` PIPELINE embeds. `MaxExprNodes` bounded `Binding.Expr`
/// alone until now, which made it bypassable by wrapping the expression in a
/// Transform: a `derive`'s expression and a `filter`'s predicate reach the same
/// evaluator and carried no ceiling on any host.
///
/// The steps carrying a `ColExpr` are `Filter` and `Derive`, and from
/// Fuaran.Compute 0.43.0 `Define` (its body), `Fit` (each predictor and the
/// offset) and `Predict` (the same, inside its `fit` document). The match below
/// names every step, so a step a later release adds stops this compiling rather
/// than passing unbounded. A `join` / `union` / `intersect` / `except` operand,
/// and a `predict` model's source, is a `DataSource` (embedded table or named
/// ref), never another pipeline, so there is no recursive axis to descend.
///
/// Counted per EMBEDDED EXPRESSION and against the SAME budget, per §21.8: the
/// thing bounded is one evaluation either way. The refusal is `LIMIT_EXCEEDED`
/// at the path of the offending `pred` / `expr` member, so an author repairing
/// the document is told which step to come back under; the FIRST breach wins,
/// on the ordinary "one error, named precisely" discipline.
let private pipelineExprsAdmissible
    (path: string)
    (pipeline: Fuaran.Compute.Transform list)
    : Result<unit, DecodeError> =
    let breach (slot: string) (i: int) (expr: Fuaran.Compute.ColExpr) =
        let struct (count, _) = scanExpr expr

        if count > Fuaran.UI.WireLimits.MaxExprNodes then
            Some(
                DecodeError.create
                    DecodeErrorCode.LIMIT_EXCEEDED
                    (sprintf "%s.pipeline[%d].%s" path i slot)
                    (sprintf
                        "expression exceeds the maximum of %d expression nodes (WIRE_FORMAT 21.8)"
                        Fuaran.UI.WireLimits.MaxExprNodes)
                    (Some(
                        sprintf "at most %d ColExpr nodes in one pipeline expression" Fuaran.UI.WireLimits.MaxExprNodes
                    ))
            )
        else
            None

    // A fit document's expressions, at their wire members under `prefix`: each
    // predictor's `expr`, then the `offset`.
    let fitBreach (prefix: string) (i: int) (spec: Fuaran.Compute.FitSpec) =
        spec.Predictors
        |> List.indexed
        |> List.tryPick (fun (k, (_, expr)) -> breach (sprintf "%spredictors[%d].expr" prefix k) i expr)
        |> Option.orElse (spec.Offset |> Option.bind (breach (prefix + "offset") i))

    pipeline
    |> List.indexed
    |> List.tryPick (fun (i, step) ->
        match step with
        | Fuaran.Compute.Filter pred -> breach "pred" i pred
        | Fuaran.Compute.Derive(_, expr) -> breach "expr" i expr
        | Fuaran.Compute.Define fd -> breach "body" i fd.Body
        | Fuaran.Compute.Fit spec -> fitBreach "" i spec
        | Fuaran.Compute.Predict spec -> fitBreach "fit." i spec.Fit
        // Compute 0.45.0 (fuaran#2703): each k-means feature is an expression
        // the evaluator reads, at `features[k].expr`. A bootstrap step carries
        // aggregates only, which the bound does not count (as for `groupBy`).
        | Fuaran.Compute.KMeans spec ->
            spec.Features
            |> List.indexed
            |> List.tryPick (fun (k, (_, expr)) -> breach (sprintf "features[%d].expr" k) i expr)
        // Compute 0.55.0 (fuaran-core#852): the two downsamplings name columns and a count, and
        // carry no expression.
        | Fuaran.Compute.Lttb _
        | Fuaran.Compute.EnvelopeBin _
        | Fuaran.Compute.Bootstrap _
        | Fuaran.Compute.Project _
        | Fuaran.Compute.GroupBy _
        | Fuaran.Compute.Join _
        | Fuaran.Compute.Window _
        | Fuaran.Compute.Pivot _
        | Fuaran.Compute.Unpivot _
        | Fuaran.Compute.Sort _
        | Fuaran.Compute.Distinct
        | Fuaran.Compute.Limit _
        | Fuaran.Compute.Union _
        | Fuaran.Compute.Intersect _
        | Fuaran.Compute.Except _ -> None)
    |> Option.map Error
    |> Option.defaultValue (Ok())

let rec private decodeBindingObjAt (depth: int) (path: string) (j: Json) : Result<Binding<obj>, DecodeError> =
    bindingGenericAt<obj>
        depth
        path
        (fun _ v -> Ok(decodeObj v))
        Fuaran.UI.Types.Binding.projectSelectionField<obj>
        (box closureSentinel)
        j

/// Fuaran-UI Phase 1534 — the optional `params` slot, shared by `Transform`
/// (Phase 424, where it started) and `Expr`. Absent → `[]`, which is
/// byte-identical to the Phase-282 shape; the §3.6 name→binding MAP coercion
/// rides along, so the leniency an author gets on one case they get on the
/// other.
and private decodeExprParamsAt
    (depth: int)
    (path: string)
    (fields: Map<string, Json>)
    : Result<TransformParam list, DecodeError> =
    // Each element's path carries its index (WIRE_FORMAT §29.3: two elements'
    // defects are two entries, so each must name its own element).
    let decodeParam (i: int) (el: Json) : Result<TransformParam, DecodeError> =
        let ep = sprintf "%s.params[%d]" path i

        match requireObject ep el with
        | Error e -> Error e
        | Ok pf ->
            let nameR =
                requireField ep pf "name" "param name string"
                |> Result.bind (requireString (ep + ".name"))

            // Field alias: value — the observed repair-attempt shape
            // ({name, value}); only two fields exist, so the concept is
            // unambiguous. Its PRESENCE is checked whatever `name` holds (a
            // missing member is independent of its siblings, WIRE_FORMAT §29.1
            // rule 3); its VALUE is decoded only under a good name (rule 6: a
            // param's binding is read in the context of its `name`). It is
            // located by the entry's index, below the entry as at it
            // (`params[i].from`, §29.3), never by the name.
            let fromJR = requireFieldAliased ep pf "from" [ "value" ] "param source Binding"

            // Phase 3255 — a member's name, so never empty; nothing splits it on a dot.
            let fieldR =
                match tryField pf "field" with
                | None -> Ok None
                | Some v ->
                    match requireString (ep + ".field") v with
                    | Ok "" -> wrongType (ep + ".field") "a non-empty member name"
                    | Ok field -> Ok(Some field)
                    | Error e -> Error e

            match nameR, fromJR, fieldR with
            | Ok name, Ok fromJ, Ok field ->
                decodeBindingJValAt depth (ep + ".from") fromJ
                |> Result.map (fun fromB ->
                    { From = fromB
                      Name = name
                      Field = field })
            | Error e, _, _
            | _, Error e, _
            | _, _, Error e -> Error e

    match tryField fields "params" with
    | None -> Ok []
    // Lenient AI-ingest shape coercion (WIRE_FORMAT.md §3.6, 2026-07-17):
    // the name→binding MAP form (`"params": {"status": <Binding>}`) coerces
    // to the canonical `[{name, from}]` array. Params are a NAME-KEYED SET
    // (ColExpr.Param lookup), so object key order carries no meaning —
    // unlike the options map, which is refused. Observed as every
    // provider's first guess (21/31 launch-eval failures repair-proof).
    | Some(JObject _ as pJ) ->
        match requireMap (path + ".params") pJ with
        | Error e -> Error e
        | Ok pf ->
            pf
            |> Map.toList
            |> traverse (fun (name, v) ->
                decodeBindingJValAt depth (path + ".params." + name + ".from") v
                |> Result.map (fun b -> { From = b; Name = name; Field = None }))
    | Some pJ -> requireArray (path + ".params") pJ |> Result.bind (traverseIndexed decodeParam)

/// The `Binding<JVal>` flavour (the swap's typed verbatim carrier, D3) —
/// `Binding.I18n` args and `Binding.Transform` param sources since the swap.
and private decodeBindingJValAt (depth: int) (path: string) (j: Json) : Result<Binding<JVal>, DecodeError> =
    bindingGenericAt<JVal>
        depth
        path
        (fun p v -> jsonToJVal 1 p v)
        Fuaran.UI.Types.Binding.projectSelectionField<JVal>
        (JStr closureSentinel)
        j

/// Phase 2959 — an I18n argument (either form) as a binding. A `State` argument's default
/// is read by WIRE_FORMAT §5 rule 4 before the slot's parser sees it: a member that is or
/// holds a null goes, and a default still holding a null (an array element) is no default
/// and is not written. The `Binding<JVal>` parser alone reads such a null as `""`, so `[null]`
/// seeded and wrote `[""]`, a value the author never wrote. Nothing else about a null moves.
and private decodeI18nArgBindingAt (depth: int) (path: string) (j: Json) : Result<Binding<JVal>, DecodeError> =
    let arg =
        match j with
        | JObject fields when Map.tryFind "$type" fields = Some(JString "State") ->
            [ "defaultValue"; "initialValue"; "default" ]
            |> List.fold
                (fun (acc: Map<string, Json>) name ->
                    match Map.tryFind name acc with
                    | Some JNull -> acc
                    | Some dv when holdsNull dv ->
                        let pruned = pruneNull dv

                        if holdsNull pruned then
                            Map.remove name acc
                        else
                            Map.add name pruned acc
                    | _ -> acc)
                fields
            |> JObject
        | other -> other

    decodeBindingJValAt depth path arg

/// Fuaran-UI Phase 1661 — a `TextSource.I18n` argument bag, discriminated BY
/// INSPECTION (WIRE_FORMAT.md §5).
///
/// An object carrying a `$type` member is a BINDING and decodes as one; every
/// other JSON value is the LITERAL argument and decodes to `Static` carrying it.
/// Two things follow, and both are stated in §5 rather than left to be inferred:
/// a literal that is itself an object carrying `$type` is not expressible, and an
/// unrecognised `$type` REFUSES rather than falling back to the literal reading —
/// a document naming a binding case this host does not know is one it cannot
/// honour, and reading it as an object would substitute the discriminator's own
/// text into a caption.
///
/// The literal arm keeps `decodeJVal`'s path and code exactly (`$.….args.<name>`),
/// which is what `reject/reject-null-i18n-arg` pins: the null refusal is rule 12's
/// and the widening does not touch it. The TAGGED spelling of a literal —
/// `{"$type":"Static","value":v}` — takes the same strict decoder on the same
/// grounds: it is one payload position under two spellings, so rule 12 must
/// govern both identically, and routing it through the generic binding decoder
/// instead would map a nested `null` to the empty string here while every other
/// conformant host refused it — a cross-host divergence with no fixture to catch
/// it, manufactured by this phase.
and private decodeI18nArgMap (path: string) (j: Json) : Result<Map<string, Binding<JVal>>, DecodeError> =
    match requireMap path j with
    | Error e -> Error e
    | Ok fields ->
        // Every argument, then the first error (WIRE_FORMAT §29.1).
        fields
        |> Map.toList
        |> List.map (fun (k, v) ->
            let argPath = path + "." + k

            let decoded =
                match v with
                | JObject argFields when Map.containsKey "$type" argFields ->
                    match Map.tryFind "$type" argFields, Map.tryFind "value" argFields with
                    // A `Static` argument carrying no readable value is
                    // Phase 677's STRUCTURAL absence, and it re-encodes as
                    // `{"$type":"Static"}` — not as a bare empty string.
                    //
                    // Read here rather than left to `decodeBindingJVal`,
                    // whose absent-payload path routes through the SLOT's
                    // own parser and yields that slot's placeholder value.
                    // That is right where the placeholder is a resolution
                    // value nobody sees (a `Metric.value` of `0`) and wrong
                    // at an argument, where it would be substituted into a
                    // sentence a reader reads — and it would put this
                    // decoder at odds with the generated structural layer,
                    // whose `Static` arm reads the payload as an option and
                    // yields `Static None` here.
                    | Some(JString "Static"), (None | Some JNull) -> Ok(Binding.Static None)
                    // The tagged spelling of a LITERAL — rule 12's strict
                    // decoder, at the value's own path, exactly as the bare
                    // spelling below.
                    | Some(JString "Static"), Some raw ->
                        decodeJVal (argPath + ".value") raw |> Result.map (Some >> Binding.Static)
                    | _ -> decodeI18nArgBindingAt 1 argPath v
                | literal -> decodeJVal argPath literal |> Result.map (Some >> Binding.Static)

            decoded |> Result.map (fun b -> k, b))
        |> sequenceAll
        |> Result.map Map.ofList

and private decodeLocalFlushTrigger (path: string) (j: Json) : Result<LocalFlushTrigger, DecodeError> =
    // 4-case DU; one carries a `milliseconds: int` payload.
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        match requireDiscriminator path fields with
        | Error e -> Error e
        | Ok "OnBlur" -> Ok LocalFlushTrigger.OnBlur
        | Ok "OnSubmit" -> Ok LocalFlushTrigger.OnSubmit
        | Ok "OnCommitAction" -> Ok LocalFlushTrigger.OnCommitAction
        | Ok "OnDebounce" ->
            match requireField path fields "milliseconds" "debounce milliseconds integer" with
            | Error e -> Error e
            | Ok v -> requireInt (path + ".milliseconds") v |> Result.map LocalFlushTrigger.OnDebounce
        | Ok s -> unknownDuCase path s "OnBlur | OnSubmit | OnDebounce | OnCommitAction"

and private bindingGenericAt<'T>
    (depth: int)
    (path: string)
    (parseStatic: string -> Json -> Result<'T, DecodeError>)
    (projectField: string -> obj -> 'T)
    (placeholder: 'T)
    (j: Json)
    : Result<Binding<'T>, DecodeError> =
    if depth > Fuaran.UI.WireLimits.MaxDepth then
        err
            DecodeErrorCode.LIMIT_EXCEEDED
            path
            (sprintf "binding nesting depth %d exceeds the wire limit MaxDepth = %d" depth Fuaran.UI.WireLimits.MaxDepth)
            (Some(sprintf "a binding nesting no more than %d levels deep" Fuaran.UI.WireLimits.MaxDepth))
    else
        bindingGenericAtCore<'T> depth path parseStatic projectField placeholder j

and private bindingGenericAtCore<'T>
    (depth: int)
    (path: string)
    (parseStatic: string -> Json -> Result<'T, DecodeError>)
    // Phase 2174 - the `Selection` arm's row-field projection, supplied at each concrete
    // instantiation (`projectSelectionField<float>` and so on). It cannot be built here:
    // `projectSelectionField` reads `typeof<'T>` under Fable, which erases this function's
    // generic parameter, so the cell coercion silently never fired on the Fable leg and
    // `fable --watch` reported "Cannot get type info of generic parameter T".
    (projectField: string -> obj -> 'T)
    (placeholder: 'T)
    (j: Json)
    : Result<Binding<'T>, DecodeError> =
    match j with
    // Lenient AI-ingest shape coercion (WIRE_FORMAT.md §3.6): a bare JSON
    // array where a Binding is expected is accepted as `Static` with the
    // array as its value — `options: ["A","B"]` (the HTML select prior,
    // 2/2 observed eval emission failures) and `data: [1,2,3]` (the
    // Chart.js prior). Unambiguous: every Binding case is a
    // `$type`-discriminated object, so an array can only mean Static.
    // Decode-only — the canonical encoder still emits the envelope. Extended
    // 2026-07-17 (launch-eval evidence) from arrays to bare SCALARS: models
    // emit `fraction: 0.9` / `activeStep: 1` where a Binding is expected —
    // same law, same unambiguity (a scalar can only mean Static). Objects
    // stay strict: an object without `$type` is more plausibly a mistyped
    // binding than a Static value; `null` stays strict (ambiguous with
    // absent).
    | JArray _
    | JString _
    | JNumber _
    | JBool _ -> parseStatic path j |> Result.map (Some >> Binding.Static)
    | _ ->

        match requireObject path j with
        | Error e -> Error e
        | Ok fields ->
            match requireDiscriminator path fields with
            | Error e -> Error e
            | Ok "Static" ->
                // Phase 677 — absence is structural: a MISSING `value` (and the
                // legacy `"value": null` §16 shorthand) routes through the SLOT'S
                // own parser exactly as before the swap — the slot decides what
                // null means (an options slot normalises to `[]`, an option-typed
                // slot to its inner `None`, a scalar slot rejects). The parsed
                // payload wraps in the generated `Some`; a null-ish parsed
                // representation still omits its key at encode (the encoder's
                // inner `isAbsentPayload` check), so the two spellings cannot
                // disagree on the wire.
                let v =
                    match tryField fields "value" with
                    | Some v -> v
                    | None -> JNull

                parseStatic (path + ".value") v |> Result.map (Some >> Binding.Static)
            | Ok "Query" ->
                let nameR =
                    requireField path fields "name" "query name string"
                    |> Result.bind (requireString (path + ".name"))

                // Phase 421 — optional `dependsOn` string array (the declared filter
                // edge); absent → `None` (the swap's typed absence; an explicit empty
                // array normalises to `None` so re-encode stays canonical-minimal).
                // A sibling of `name`, decoded whatever `name` holds (§29.1).
                let dependsOnR =
                    // Field aliases: deps/dependencies — the React-hooks prior.
                    match optFieldAliased fields "dependsOn" [ "deps"; "dependencies" ] with
                    | None -> Ok None
                    | Some dJ ->
                        requireArray (path + ".dependsOn") dJ
                        |> Result.bind (traverseIndexed (fun i -> requireString (sprintf "%s.dependsOn[%d]" path i)))
                        |> Result.map (fun l -> if List.isEmpty l then None else Some l)

                both nameR dependsOnR
                |> Result.bind (fun (name, dependsOn) ->
                    Ok(
                        // Phase 421 identity-accessor fix: a decoded `Query` projects the host's
                        // `queryResults.<name>` value straight through (`unbox<'T>`) instead of a
                        // value-discarding sentinel, so host-fed data flows through decoded trees. A
                        // type mismatch surfaces as the resolver's `Errored` (loud), not a silent wrong value.
                        Binding.Query(name, (fun (raw: obj) -> unbox raw), dependsOn)
                    ))
            | Ok "Filter" ->
                match requireField path fields "name" "filter name string" with
                | Error e -> Error e
                | Ok v ->
                    requireString (path + ".name") v
                    |> Result.map (fun name ->
                        // 0.2.0 — optional `defaultValue`: the value the resolver
                        // yields (and the renderer seeds the store with) before the
                        // filter is first written. Decoded through the slot's typed
                        // static parser, mirroring `State.defaultValue`.
                        let defaultV =
                            match tryField fields "defaultValue" with
                            | Some dv ->
                                match quietly (fun () -> parseStatic (path + ".defaultValue") dv) with
                                | Ok parsed -> Some parsed
                                | Error _ ->
                                    logCarried fields
                                    None
                            | None -> None

                        Binding.Filter(name, defaultV))
            | Ok "Selection" ->
                match requireField path fields "nodeId" "selection NodeId string" with
                | Error e -> Error e
                | Ok v ->
                    requireString (path + ".nodeId") v
                    |> Result.map (fun id ->
                        // 0.2.9 (Phase 629) — optional `defaultValue`, the
                        // `Filter.defaultValue` convention: yielded until the
                        // user first selects a row on `nodeId`.
                        let defaultV =
                            match tryField fields "defaultValue" with
                            | Some dv ->
                                match quietly (fun () -> parseStatic (path + ".defaultValue") dv) with
                                | Ok parsed -> Some parsed
                                | Error _ ->
                                    logCarried fields
                                    None
                            | None -> None

                        // Phase 427 identity-accessor fix (the 421 `Query` fix replayed for the second
                        // accessor-bearing binding): a decoded `Selection` projects the stored row
                        // straight through (`unbox<'T>`) instead of a value-discarding placeholder, so
                        // a written selection flows to decoded readers. A type mismatch surfaces as
                        // the resolver's `Errored` (loud), not a silent wrong value.
                        //
                        // 0.2.10 (Phase 632) — optional `field`: the declarative row-field
                        // projection. Present ⇒ the accessor projects that field off the
                        // clicked row (the grid writes the FULL row), so the binding stays
                        // scalar after a real click; absent ⇒ the 427 identity, pre-632
                        // behaviour byte-for-byte. A missing field / non-row value throws
                        // in the accessor — the resolver's loud path, never silent.
                        let fieldV =
                            match tryField fields "field" with
                            | Some fv ->
                                match quietly (fun () -> requireString (path + ".field") fv) with
                                | Ok f -> Some f
                                | Error _ -> None
                            | None -> None

                        let accessor: obj -> 'T =
                            match fieldV with
                            | Some f -> projectField f
                            | None -> fun (raw: obj) -> unbox raw

                        Binding.Selection(id, accessor, defaultV, fieldV))
            | Ok "State" ->
                match requireField path fields "key" "state key string" with
                | Error e -> Error e
                | Ok v ->
                    requireString (path + ".key") v
                    |> Result.map (fun key ->
                        // Decode the carried `defaultValue` through the typed
                        // static parser when it parses (Phase 426 — the write-back
                        // default reads a decoded field's own State default, and
                        // the TS decoder already carries it). Since the swap an
                        // absent / null / unparseable default is the OUTER `None`
                        // of the generated `defaultValue: 'T option` — the typed
                        // absence the encoder omits, so the round-trip is exact
                        // without a placeholder standing in.
                        let defaultV =
                            // Field aliases: initialValue/default — the React useState prior.
                            match optFieldAliased fields "defaultValue" [ "initialValue"; "default" ] with
                            | Some JNull
                            | None -> None
                            | Some dv ->
                                // Phase 2960 — a `Static` envelope the slot cannot read as written
                                // is read as the value it wraps, as the slot reads that value
                                // written bare (§24.9, ruled 2026-12-03). The scalar readers already
                                // unwrap one; this reaches the slots whose parser reads a list.
                                let readAt (j: Json) =
                                    quietly (fun () -> parseStatic (path + ".defaultValue") j)

                                match readAt dv with
                                | Ok parsed -> Some parsed
                                | Error _ ->
                                    let wrapped = unwrapStaticEnvelope dv

                                    match
                                        (if obj.ReferenceEquals(wrapped, dv) then
                                             None
                                         else
                                             readAt wrapped |> Result.toOption)
                                    with
                                    | Some parsed -> Some parsed
                                    | None ->
                                        // Phase 2911 — an unreadable default is a VALUE (§5, ruled
                                        // 2026-11-30): no default here, written back as carried.
                                        logCarried fields
                                        None

                        Binding.State(key, defaultV))
            | Ok "Computed" ->
                // The encoder writes the fn as `<closure>`, and there is nothing
                // else in the case — so a decoded `Computed` cannot compute.
                //
                // Fuaran-UI Phase 1538 — it used to decode to `placeholder`, the
                // slot's zero: a decoded `Computed` in a text slot rendered `""`,
                // in a numeric slot `0`, in a boolean slot `false`, and no host
                // said anything. That is the worst available answer, because it
                // is indistinguishable at the slot from a computation that ran
                // and produced that value. The stand-in now RAISES, the resolver
                // catches it into an `Errored` naming the cases that do cross,
                // and the reader sees the slot's error surface instead of a
                // plausible wrong number. The decode itself still SUCCEEDS: the
                // document is well-formed, and refusing the whole tree for a
                // binding nothing may ever read would be a different and larger
                // claim than the evidence supports.
                Ok(Binding.Computed Fuaran.UI.HostPrelude.decodedComputed)
            | Ok "Now" ->
                // Phase 765 — the host-furnished current instant. The VALUE is
                // supplied by the runtime at resolve time (the `Query`
                // precedent), never carried on the wire, so a tree stays a pure
                // value and a replayed op-stream re-supplies the recorded instant
                // rather than re-reading a clock.
                //
                // Identity accessor, not a placeholder (the 427 Selection fix
                // replayed): the instant is already the wire-shaped string.
                //
                // Phase 1533 — `grain` is the ONE wire field, optional, and
                // absent means `Second`. Absence is the default; PRESENT and
                // unreadable is a refusal, never a silent fallback to the
                // default, because a document that names a grain the host cannot
                // honour would otherwise render at a resolution it did not ask
                // for and say nothing about it.
                match tryField fields "grain" with
                | None -> Ok(Binding.Now((fun (raw: obj) -> unbox raw), None))
                | Some j ->
                    decodeTimeGrain (path + ".grain") j
                    |> Result.map (fun g -> Binding.Now((fun (raw: obj) -> unbox raw), Some g))
            | Ok "I18n" ->
                both
                    (requireField path fields "key" "i18n key string"
                     |> Result.bind (requireString (path + ".key")))
                    (match tryField fields "args" with
                     | None -> Ok None
                     | Some argsJ -> decodeBindingObjArgsAt (depth + 1) (path + ".args") argsJ |> Result.map Some)
                |> Result.map Binding.I18n
            | Ok "Local" ->
                // Local-binding decode. `initialFrom` recurses through the same
                // `bindingGeneric` machinery; `flushOn` decodes the trigger DU.
                //
                // Fuaran-UI Phase 1538 — the three closure slots stop being holes.
                //
                // Before: `format` decoded to `string<'T>`, `parse` to a function
                // that ALWAYS returned `Error "<closure>"`, and `onCommit` to a
                // closure returning the sentinel object — so a wire-authored
                // debounced input could not round-trip a single value. The fixture
                // said so verbatim: three `"<closure>"` sentinels beside a `flushOn`
                // and an `initialFrom` that survived perfectly.
                //
                // After, in three parts:
                //
                //  1. `format` / `parse` restore to the IDENTITY. `parse` reads the
                //     reader's text back through `parseStatic` — the slot's OWN
                //     decoder, which this function already carries — so a text slot
                //     takes the string verbatim and a numeric slot takes the number
                //     the text denotes, with no host-side type dispatch to diverge
                //     on. The identity is what a controlled input does when nobody
                //     asked for anything else; the old placeholder was not a
                //     conservative default, it was a broken one.
                //  2. `codec`, when declared, REPLACES both. This is the
                //     context-dependent restoration the structural decoder
                //     deliberately does not attempt (the `Selection.field`
                //     precedent) — it needs the whole field set in view and a
                //     `$`-rooted path to refuse on.
                //  3. `commitTo` is the State-key alternative to the `onCommit`
                //     closure. Declaring both is refused rather than resolved by a
                //     precedence rule: the wire cannot carry the closure, so a host
                //     that honoured `onCommit` and a host that honoured `commitTo`
                //     would write to different places from identical bytes.
                let codecR =
                    match tryField fields "codec" with
                    | None -> Ok None
                    | Some cJ ->
                        decodeFormat (path + ".codec") cJ
                        |> Result.bind (fun fmt ->
                            match fmt with
                            // The admitted set is the cases with a TOTAL,
                            // LOCALE-INDEPENDENT inverse, and today that is
                            // `Number` alone.
                            //
                            // `Binding.Format` carries a `LocaleSource` because it
                            // renders for reading; a `Local` codec carries none,
                            // because whatever it renders it must also parse back —
                            // and a buffer that writes `1,234.5` where the reader
                            // types `1.234,5` is the round-trip hole this codec
                            // exists to close. So `Currency` (a locale-chosen
                            // symbol), `Date` (whose four `DateStyle` cases are all
                            // locale renditions), `RelativeTime`, `Since` and
                            // `Duration` (whose text is a phrase, not a number) have
                            // no inverse to be had.
                            //
                            // `Percent` is refused for a different and narrower
                            // reason, and it is worth stating because the phase text
                            // expected it: its inverse needs a ×100 / ÷100 scale
                            // whose IEEE round-trip is not exact (0.42 × 100 is
                            // 42.000000000000004), so specifying it would mean
                            // specifying a rounding to the bit across every host —
                            // a spec liability bought for one formatting convenience.
                            | Format.Number _ -> Ok(Some fmt)
                            | _ ->
                                err
                                    DecodeErrorCode.WRONG_TYPE
                                    (path + ".codec")
                                    "Binding.Local 'codec' must be a Format case with a total, locale-independent inverse — only 'Number' has one"
                                    (Some
                                        "use {\"$type\":\"Number\",\"decimals\":2}, or drop 'codec' and let the buffer use the identity; a locale-rendered format (Currency / Date / RelativeTime / Since / Duration) cannot be parsed back from what the reader typed"))

                let onCommitPresent = (tryField fields "onCommit").IsSome
                let commitToJ = tryField fields "commitTo"

                let commitToR =
                    match onCommitPresent, commitToJ with
                    | true, Some _ ->
                        err
                            DecodeErrorCode.WRONG_TYPE
                            (path + ".commitTo")
                            "Binding.Local carries both 'onCommit' and 'commitTo' — exactly one commit destination is allowed"
                            (Some
                                "either 'onCommit' (a host closure, which crosses the wire only as the \"<closure>\" sentinel) or 'commitTo' (the State key the flush writes); a decoding host can honour only the second, so keeping both makes the same document commit to two different places depending on who read it")
                    | _, None -> Ok None
                    | false, Some cJ -> requireString (path + ".commitTo") cJ |> Result.map Some

                // `codec`, `commitTo`, `initialFrom` and `flushOn` are sibling
                // members: every one is decoded before any error is returned, so
                // each one's defects are collected (WIRE_FORMAT §29.1).
                let initialFromR =
                    requireField path fields "initialFrom" "Local InitialFrom Binding<'T>"
                    |> Result.bind (
                        bindingGenericAt<'T> (depth + 1) (path + ".initialFrom") parseStatic projectField placeholder
                    )

                let flushR =
                    match tryField fields "flushOn" with
                    | None -> Ok LocalFlushTrigger.OnBlur
                    | Some fJ -> decodeLocalFlushTrigger (path + ".flushOn") fJ

                match codecR with
                | Error e -> Error e
                | Ok codec ->
                    match commitToR with
                    | Error e -> Error e
                    | Ok commitTo ->
                        match initialFromR with
                        | Error e -> Error e
                        | Ok initialFrom ->
                            match flushR with
                            | Error e -> Error e
                            | Ok flushOn ->
                                // The text a piece of buffer content denotes, in
                                // the decoder's own `Json` DU. The grammar itself
                                // is `HostPrelude`'s, so the identity parse and
                                // the codec parse cannot drift apart, and neither
                                // can this host and the others.
                                let jsonScalarOfText (s: string) : Json option =
                                    match s with
                                    | "true" -> Some(JBool true)
                                    | "false" -> Some(JBool false)
                                    | _ -> Fuaran.UI.HostPrelude.LocalCodec.tryNumberText s |> Option.map JNumber

                                let refusalOf (s: string) =
                                    sprintf "Binding.Local: '%s' is not a value this field accepts" s

                                let identityParse (s: string) : Result<'T, string> =
                                    match quietly (fun () -> parseStatic (path + ".parse") (JString s)) with
                                    | Ok v -> Ok v
                                    | Error _ ->
                                        match jsonScalarOfText s with
                                        | Some j ->
                                            quietly (fun () -> parseStatic (path + ".parse") j)
                                            |> Result.mapError (fun _ -> refusalOf s)
                                        | None -> Error(refusalOf s)

                                let format, parse =
                                    match codec with
                                    | Some(Format.Number decimals) ->
                                        (fun (v: 'T) -> Fuaran.UI.HostPrelude.LocalCodec.numberText decimals (box v)),
                                        (fun (s: string) ->
                                            match Fuaran.UI.HostPrelude.LocalCodec.tryNumberText s with
                                            | Some f ->
                                                quietly (fun () -> parseStatic (path + ".parse") (JNumber f))
                                                |> Result.mapError (fun _ -> refusalOf s)
                                            | None -> Error(refusalOf s))
                                    | _ ->
                                        (fun (v: 'T) -> Fuaran.UI.HostPrelude.LocalCodec.identityFormat (box v)),
                                        identityParse

                                Ok(
                                    Binding.Local(
                                        flushOn,
                                        format,
                                        initialFrom,
                                        // Presence, not a constant: the slot used
                                        // to be `Some` unconditionally, which
                                        // re-encoded an `onCommit` a document had
                                        // never written.
                                        (if onCommitPresent then
                                             Some(fun _ -> box closureSentinel)
                                         else
                                             None),
                                        parse,
                                        codec,
                                        commitTo
                                    )
                                )
            | Ok "Format" ->
                // Locale-aware formatted binding (Phase 102). `source`
                // is always a `Binding<float>` regardless of the slot's `'T`;
                // `format` / `locale` are the bounded DUs. The resulting
                // `Binding.Format(...)` types as `Binding<'T>` for any `'T` (the
                // case doesn't constrain `'T`), so it decodes uniformly in every
                // typed slot — semantically it only resolves cleanly in a
                // `Binding<string>` slot (the formatter returns a string).
                // `source`, `format` and `locale` are sibling members, each decoded
                // whatever the others hold (WIRE_FORMAT §29.1).
                let sourceR =
                    requireField path fields "source" "Binding<float> source object"
                    |> Result.bind (
                        bindingGenericAt<float>
                            (depth + 1)
                            (path + ".source")
                            requireFloat
                            Fuaran.UI.Types.Binding.projectSelectionField<float>
                            0.0
                    )

                let formatR =
                    requireField path fields "format" "Format DU object"
                    |> Result.bind (decodeFormat (path + ".format"))

                let localeR =
                    requireField path fields "locale" "LocaleSource DU object"
                    |> Result.bind (decodeLocaleSource (path + ".locale"))

                both sourceR (both formatR localeR)
                |> Result.map (fun (source, (format, locale)) -> Binding.Format(source, format, locale))
            | Ok "Transform" ->
                // Phase 282 — the Compute layer. `source` (a `Fuaran.Core.DataSource`) and `pipeline`
                // (a `Fuaran.Compute.DataFrame` `Transform list`) decode through the `Fuaran.Core` codecs,
                // which share this host's `Canon` `$type` discipline. Bridge the parsed `Json` sub-tree
                // to `Fuaran.Core.JVal` and hand it to Core's JVal decoders. Types as `Binding<'T>` for
                // any `'T` (the case doesn't constrain it); semantically resolves in a `Binding<obj seq>`
                // slot at a data-bearing node.
                // `source`, `pipeline` and `params` are sibling members, each decoded
                // whatever the others hold (WIRE_FORMAT §29.1).
                let srcJR = requireField path fields "source" "Transform DataSource object"
                let pipeJR = requireField path fields "pipeline" "Transform pipeline array"

                let sourceR: Result<TransformSource, DecodeError> =
                    match srcJR with
                    | Error e -> Error e
                    | Ok srcJ ->
                        // Phase 815 — normalise the two observed organic
                        // shapes (State/Static wrapper; row-major rows)
                        // to canonical columnar before Core decodes.
                        // Phase 818 — a binding-shaped source (State /
                        // Selection / Query `$type`) is now PRESERVED as
                        // `TransformSource.Live` so a runtime re-evaluates
                        // the pipeline when the binding's channel changes.
                        // The initial snapshot still derives through the
                        // same 815 normalisation, so SSR output and the
                        // ragged-rows didactic are byte-identical to the
                        // snapshot era. Phase 1085 retired the OTHER
                        // didactic: a State wrapper carrying no data is a
                        // live source over the empty snapshot now, as
                        // Selection / Query always were.
                        let snapshot () =
                            jsonToJVal 1 (path + ".source") (normaliseTransformSource srcJ)
                            |> Result.bind (
                                refuseInt64 Fuaran.UI.HostPrelude.WireInt64.dataSite (path + ".source") "source"
                            )
                            |> Result.bind (fun v ->
                                Fuaran.Core.ColumnCodec.decodeJson v
                                |> Result.mapError (coreError (path + ".source")))

                        let liveTag =
                            match srcJ with
                            | JObject sf ->
                                (match Map.tryFind "$type" sf with
                                 | Some(JString(("State" | "Selection" | "Query") as t)) -> Some t
                                 | _ -> None)
                            | _ -> None

                        match liveTag with
                        | None -> snapshot () |> Result.map TransformSource.Data
                        | Some tag ->
                            decodeBindingJValAt (depth + 1) (path + ".source") srcJ
                            |> Result.bind (fun b ->
                                let carried =
                                    match b with
                                    | Binding.State(_, dv) -> dv
                                    | Binding.Selection(_, _, dv, _) -> dv
                                    | _ -> None

                                match carried, tag with
                                | Some(Fuaran.Core.JArr []), "State" ->
                                    // 0.23.1 — an EMPTY array default is the
                                    // empty table, exactly as Query/Selection
                                    // start: an initially-empty live collection
                                    // ("count the requests in an empty log")
                                    // has zero rows and no columns to infer;
                                    // the codec's refusal had nothing wrong to
                                    // name. Observed organically (terra, the
                                    // Tier-D cohort r0 count badge).
                                    Ok(TransformSource.Live(b, Fuaran.UI.HostPrelude.TransformLive.emptySource))
                                | Some _, "State" ->
                                    // The carried data IS the initial snapshot;
                                    // the Json-level 815 path keeps the ragged-
                                    // rows didactic byte-identical.
                                    snapshot () |> Result.map (fun initial -> TransformSource.Live(b, initial))
                                | Some data, _ ->
                                    // A Selection default may be scalar / row
                                    // shaped; a non-table default starts from
                                    // the empty snapshot (runtime evaluation
                                    // stays loud on a non-tabular value).
                                    refuseInt64
                                        Fuaran.UI.HostPrelude.WireInt64.dataSite
                                        (path + ".source")
                                        "source.defaultValue"
                                        data
                                    |> Result.map (fun data ->
                                        match Fuaran.UI.HostPrelude.TransformLive.initialSource data with
                                        | Ok initial -> TransformSource.Live(b, initial)
                                        | Error _ ->
                                            TransformSource.Live(b, Fuaran.UI.HostPrelude.TransformLive.emptySource))
                                // Phase 1085 — no carried data, on ANY of the
                                // three tags: the binding is preserved live
                                // over the empty initial snapshot. The State
                                // arm used to fall through to the columnar
                                // codec's missing-field didactic (the 815
                                // posture), which was correct while nothing
                                // else could fill the slot; under Phase
                                // 1075's seeding rule a SIBLING reader's
                                // declaration fills it, so the refusal was
                                // rejecting the most direct spelling of "I
                                // read this key and carry no data of my own"
                                // — the one FUARAN106's own remedy text tells
                                // an author to write.
                                | None, _ ->
                                    Ok(TransformSource.Live(b, Fuaran.UI.HostPrelude.TransformLive.emptySource)))

                // Fuaran-UI Phase 1662 — §21.8's expression-node bound over the
                // pipeline's own embedded expressions, at DECODE and not at
                // validation: a document that decodes must not be able to name
                // an unbounded evaluation. It is the pipeline's own check.
                let pipelineR =
                    pipeJR
                    |> Result.bind (jsonToJVal 1 (path + ".pipeline"))
                    |> Result.bind (refuseInt64 Fuaran.UI.HostPrelude.WireInt64.site (path + ".pipeline") "pipeline")
                    |> Result.bind (fun v ->
                        Fuaran.Compute.DataFrameCodec.decodePipelineJson v
                        |> Result.mapError (coreError (path + ".pipeline")))
                    |> Result.bind (fun pipeline ->
                        pipelineExprsAdmissible path pipeline |> Result.map (fun () -> pipeline))

                let paramsR = decodeExprParamsAt (depth + 1) path fields

                both sourceR (both pipelineR paramsR)
                |> Result.map (fun (source, (pipeline, ps)) ->
                    Binding.Transform(source, pipeline, (if List.isEmpty ps then None else Some ps)))
            // Fuaran-UI Phase 1534 — the scalar expression binding. `expr` is one
            // `Fuaran.Compute.ColExpr` in Core's own encoding, `params` the same
            // name→binding list `Transform` carries and in the same shape (the
            // §3.6 map coercion included), so an author who knows one knows the
            // other and there is one param concept rather than two.
            //
            // Three refusals, all here rather than in the structural decoder
            // because each wants a `$`-rooted path and a code:
            //
            //  1. a `Col` reference — an `Expr` has no row, so `col` names
            //     nothing. The message names `Binding.Transform` as the remedy,
            //     because that IS the case with a frame to read from, and an
            //     author reaching for `col` here has picked the wrong binding
            //     rather than made a typo.
            //  2. a `Param` this binding's own `params` does not bind. Decidable
            //     here where it is NOT for `Transform`, whose unbound filter
            //     params are pruned under the deliberate "unset chip ⇒ no
            //     constraint" leniency; an `Expr` has no step to prune, so an
            //     unbound param is only ever an error and the decode is the
            //     cheapest place to say so.
            //  3. more than `WireLimits.MaxExprNodes` expression nodes —
            //     `LIMIT_EXCEEDED`, so a pathological expression is refused
            //     identically on every host instead of being a budget each
            //     host's evaluator discovers differently.
            | Ok "Expr" ->
                // `expr` (with its own admissibility) and `params` are sibling
                // members, each decoded whatever the other holds; the unbound-param
                // rule relates the two and is applied only when both are clean
                // (WIRE_FORMAT §29.1).
                let exprR =
                    requireField path fields "expr" "ColExpr object"
                    |> Result.bind (jsonToJVal 1 (path + ".expr"))
                    |> Result.bind (refuseInt64 Fuaran.UI.HostPrelude.WireInt64.site (path + ".expr") "expr")
                    |> Result.bind (fun v ->
                        Fuaran.Compute.DataFrameCodec.decodeExpr v
                        |> Result.mapError (coreError (path + ".expr")))
                    |> Result.bind (fun expr -> exprAdmissible (path + ".expr") expr |> Result.map (fun () -> expr))

                match both exprR (decodeExprParamsAt (depth + 1) path fields) with
                | Error e -> Error e
                | Ok(expr, ps) ->
                    Ok ps
                    |> Result.bind (fun ps ->
                        let bound = ps |> List.map (fun p -> p.Name) |> Set.ofList

                        match
                            Fuaran.Compute.ColExpr.paramsOf expr
                            |> List.filter (fun n -> not (Set.contains n bound))
                        with
                        | [] -> Ok(Binding.Expr(expr, (if List.isEmpty ps then None else Some ps)))
                        | missing ->
                            Error(
                                DecodeError.create
                                    DecodeErrorCode.WRONG_TYPE
                                    (path + ".expr")
                                    (sprintf
                                        "the expression reads param(s) %s that this binding's `params` does not bind — an Expr has no rows and no filter to prune, so an unbound param has no value to take; add a params entry naming each, or drop the reference"
                                        (missing |> List.map (sprintf "'%s'") |> String.concat ", "))
                                    (Some
                                        "{\"$type\":\"Expr\",\"expr\":{…},\"params\":[{\"name\":\"<name>\",\"from\":<Binding>}]}")
                            ))
            | Ok "Invoke" ->
                // Phase 283 — invoke a host-registered capability for a value. `capabilityId` + scalar
                // `(addr, value)` args; the body is never on the wire. Types as `Binding<'T>` for any
                // `'T`; resolves to a `Deferred<'T>` at a data-bearing node.
                both
                    (requireField path fields "capabilityId" "capability id string"
                     |> Result.bind (requireString (path + ".capabilityId")))
                    (requireField path fields "args" "invoke args array"
                     |> Result.bind (decodeInvokeArgs (path + ".args")))
                |> Result.map (fun (capabilityId, args) ->
                    Binding.Invoke(
                        capabilityId,
                        args |> List.map (fun (addr, v) -> ({ Addr = addr; Value = v }: InvokeArg))
                    ))
            // Pilot-5 lenient wave 2 — the `TextSource.Bound` wrapper convention
            // transferred to a bare-Binding slot: models emit
            // {"$type":"Bound","binding":X} in Metric.value / LabelValueRow etc.
            // (claude-family, ×7 across the cohort — gate fired at the n=3
            // review). `Bound` carries exactly one payload field, so the unwrap
            // is one-to-one: decode the inner binding in place. Decode-only —
            // the canonical encoder never wraps bare-Binding slots.
            | Ok "Bound" ->
                match requireField path fields "binding" "the wrapped Binding object" with
                | Error e -> Error e
                | Ok inner ->
                    bindingGenericAt<'T> (depth + 1) (path + ".binding") parseStatic projectField placeholder inner
            | Ok s ->
                // The vocabulary this arm advertises is `ExpectedShape` on the
                // error a refused host reads, so a stale list tells an author
                // their perfectly valid binding is outside the vocabulary — on
                // the one code path that exists to teach them what it is. `Now`
                // (Phase 765) and `Bound` (the Pilot-5 lenient wave) were both
                // dispatched above and both unadvertised here for as long as
                // they had existed. `GeneratedLayerTests`' binding-vocabulary
                // guard now fails when this list and the arms above it disagree,
                // so the next omission is caught in the commit that makes it.
                unknownDuCase
                    path
                    s
                    "Static | Query | Filter | Selection | State | Now | Computed | I18n | Local | Format | Transform | Expr | Invoke | Bound"

and private decodeBindingObjArgsAt
    (depth: int)
    (path: string)
    (j: Json)
    : Result<Map<string, Binding<JVal>>, DecodeError> =
    match requireMap path j with
    | Error e -> Error e
    | Ok fields ->
        let entries = fields |> Map.toList

        let mapped =
            traverse
                (fun (k, v) -> decodeI18nArgBindingAt depth (path + "." + k) v |> Result.map (fun b -> k, b))
                entries

        mapped |> Result.map Map.ofList

let private bindingGeneric<'T>
    (path: string)
    (parseStatic: string -> Json -> Result<'T, DecodeError>)
    (projectField: string -> obj -> 'T)
    (placeholder: 'T)
    (j: Json)
    : Result<Binding<'T>, DecodeError> =
    bindingGenericAt<'T> 1 path parseStatic projectField placeholder j

let private decodeBindingObj (path: string) (j: Json) : Result<Binding<obj>, DecodeError> = decodeBindingObjAt 1 path j

let private decodeExprParams (path: string) (fields: Map<string, Json>) : Result<TransformParam list, DecodeError> =
    decodeExprParamsAt 1 path fields

let private decodeBindingJVal (path: string) (j: Json) : Result<Binding<JVal>, DecodeError> =
    decodeBindingJValAt 1 path j

let private decodeI18nArgBinding (path: string) (j: Json) : Result<Binding<JVal>, DecodeError> =
    decodeI18nArgBindingAt 1 path j

let private decodeBindingObjArgs (path: string) (j: Json) : Result<Map<string, Binding<JVal>>, DecodeError> =
    decodeBindingObjArgsAt 1 path j

let private decodeBindingFloat (path: string) (j: Json) : Result<Binding<float>, DecodeError> =
    bindingGeneric<float> path requireFloat Fuaran.UI.Types.Binding.projectSelectionField<float> 0.0 j

let private decodeBindingInt (path: string) (j: Json) : Result<Binding<int>, DecodeError> =
    bindingGeneric<int> path requireInt Fuaran.UI.Types.Binding.projectSelectionField<int> 0 j

let private decodeBindingString (path: string) (j: Json) : Result<Binding<string>, DecodeError> =
    bindingGeneric<string> path requireString Fuaran.UI.Types.Binding.projectSelectionField<string> "" j

/// A Choice/SegmentedChoice value slot — `Binding<string>` where "no
/// selection" is the ABSENT `Static` payload (`{"$type":"Static"}`, or the
/// legacy `"value": null` §16 shorthand), decoded to `Static None` directly.
/// A scalar string slot rejects that shape (Phase 677 routing); a choice slot
/// is where the generated `Static of 'T option` makes absence first-class.
let private decodeBindingChoiceValue (path: string) (j: Json) : Result<Binding<string>, DecodeError> =
    let isAbsentStatic =
        match j with
        | JObject fields ->
            (match tryField fields "$type" with
             | Some(JString "Static") ->
                 match tryField fields "value" with
                 | None
                 | Some JNull -> true
                 | Some _ -> false
             | _ -> false)
        | _ -> false

    if isAbsentStatic then
        Ok(Binding.Static None)
    else
        decodeBindingString path j

let private decodeBindingBool (path: string) (j: Json) : Result<Binding<bool>, DecodeError> =
    bindingGeneric<bool> path requireBool Fuaran.UI.Types.Binding.projectSelectionField<bool> false j

let rec private decodeSelectOption (path: string) (j: Json) : Result<SelectOption, DecodeError> =
    match j with
    // Lenient AI-ingest shape coercion (WIRE_FORMAT.md §3.6): a bare JSON
    // string element is accepted as `{value: s, label: Literal s}` — the HTML
    // `<select>` prior (`options: ["A","B"]`), observed as an emission shape
    // on two independent models. Same family as the TextSource string
    // shorthand below: decode-only, the canonical encoder still emits the
    // object form. The value→label map form (`{"A":"A"}`) is deliberately NOT
    // coerced — JSON object key order is not contractual, so coercing it
    // could silently reorder visible options.
    | JString s ->
        Ok
            { Value = s
              Label = TextSource.Literal s }
    | _ ->

        match requireObject path j with
        | Error e -> Error e
        | Ok fields ->
            // `value` and `label` are sibling members, decoded independently so
            // an option missing both reports both (WIRE_FORMAT §29.1).
            let valueR =
                requireField path fields "value" "option value string"
                |> Result.bind (requireString (path + ".value"))

            // The label is a `TextSource` (WIRE_FORMAT §5, Phase 2811): all
            // three arms ride it, the bare string is the Literal form, and the
            // `{"$type":"Literal",…}` envelope normalises to it on re-encode.
            let labelR =
                requireField path fields "label" "option label TextSource"
                |> Result.bind (decodeTextSource (path + ".label"))

            match valueR, labelR with
            | Ok value, Ok label -> Ok { Value = value; Label = label }
            | Error e, _
            | _, Error e -> Error e

and private decodeTextSource (path: string) (j: Json) : Result<TextSource, DecodeError> =
    match j with
    // Lenient AI-ingest shorthand (WIRE_FORMAT.md §16): a bare JSON string is
    // accepted as `TextSource.Literal`, so an author can write `"Revenue"`
    // instead of `{"$type":"Literal","text":"Revenue"}` — the single biggest
    // token saver, since labels / headings / help text are everywhere.
    //
    // And it is the CANONICAL form, not merely an accepted one: §3.6 makes
    // `TextSource.Literal` the bare string on the way out as well as in, so the
    // shorthand round-trips byte-identically and the explicit
    // `{"$type":"Literal","text":…}` envelope is what normalises (§16). That
    // direction is load-bearing for Phase 1126 — it is why widening
    // `Action.WriteToClipboard`'s payload from `string` to `TextSource` moved
    // no document's bytes.
    | JString s -> Ok(TextSource.Literal s)
    | _ ->
        match requireObject path j with
        | Error e -> Error e
        | Ok fields ->
            match requireDiscriminator path fields with
            | Error e -> Error e
            | Ok "Literal" ->
                match requireField path fields "text" "literal text string" with
                | Error e -> Error e
                | Ok v -> requireString (path + ".text") v |> Result.map TextSource.Literal
            | Ok "Bound" ->
                match requireField path fields "binding" "Binding<string> object" with
                | Error e -> Error e
                | Ok v -> decodeBindingString (path + ".binding") v |> Result.map TextSource.Bound
            | Ok "I18n" ->
                both
                    (requireField path fields "key" "i18n key string"
                     |> Result.bind (requireString (path + ".key")))
                    (match tryField fields "args" with
                     | None -> Ok Map.empty
                     | Some aJ -> decodeI18nArgMap (path + ".args") aJ)
                |> Result.map TextSource.I18n
            | Ok s -> unknownDuCase path s "Literal | Bound | I18n"

// Slot-typed `Binding.Static` payloads round-trip TYPED since Phase 429:
// the encoder's `encodeBindingWith` emits the same shapes these decoders
// parse (options as `{"label":…,"value":…}` arrays, values as string
// arrays, series as float arrays, markers as `{label,latitude,longitude}`
// arrays), so encode∘decode is byte-stable AND value-faithful for the
// enumerated shapes. Read-compat is retained indefinitely for the two
// legacy wire forms the pre-429 encoder produced: the `"<opaque>"`
// sentinel (any non-primitive payload — decodes to a tagged placeholder
// whose re-encode is the typed placeholder form) and JSON `null` (the
// F# boxes-to-`null` asymmetry: `box ([] : 'a list)` / `box None` are
// null references — decodes to the typed empty form). Only genuinely
// host-typed payloads (`obj seq` grid/table rows) remain opaque by
// design; the orchestrator's typed re-attachment (`moduleMsgDecoder`)
// re-hydrates those downstream from the per-app schema.

let private decodeBindingSelectOptions (path: string) (j: Json) : Result<Binding<SelectOption list>, DecodeError> =
    // Typed form preferred (Phase 429 — the encoder now emits it); the
    // legacy `"<opaque>"` sentinel and `null` (the pre-429 boxes-to-null
    // empty-list form) stay decode-accepted indefinitely. The opaque
    // placeholder element is a tagged-empty SelectOption so the
    // orchestrator's typed re-attachment can recognise + replace it; its
    // re-encode is the typed one-element placeholder array (stable across
    // both hosts).
    let parseStatic (p: string) (v: Json) : Result<SelectOption list, DecodeError> =
        match v with
        | JNull -> Ok [] // pre-429 read-compat: `box ([] : SelectOption list)` encoded as `null`
        | JString s when s = opaqueSentinel ->
            Ok
                [ { Value = opaqueSentinel
                    Label = (TextSource.Literal opaqueSentinel) } ]
        | _ ->
            match requireArray p v with
            | Error e -> Error e
            | Ok xs -> traverseIndexed (fun i item -> decodeSelectOption (sprintf "%s[%d]" p i) item) xs

    bindingGeneric<SelectOption list>
        path
        parseStatic
        Fuaran.UI.Types.Binding.projectSelectionField<SelectOption list>
        [ { Value = opaqueSentinel
            Label = (TextSource.Literal opaqueSentinel) } ]
        j

let private decodeBindingStringList (path: string) (j: Json) : Result<Binding<string list>, DecodeError> =
    // Phase 291 — the multi-select `Values` binding. Typed form preferred
    // (Phase 429 — a plain string array); `null` (the pre-429 boxes-to-null
    // empty-list form) and the `"<opaque>"` sentinel stay decode-accepted,
    // the latter as a tagged one-element placeholder list.
    let parseStatic (p: string) (v: Json) : Result<string list, DecodeError> =
        match v with
        | JNull -> Ok []
        | JString s when s = opaqueSentinel -> Ok [ opaqueSentinel ]
        | _ ->
            match requireArray p v with
            | Error e -> Error e
            | Ok xs -> traverseIndexed (fun i item -> requireString (sprintf "%s[%d]" p i) item) xs

    bindingGeneric<string list>
        path
        parseStatic
        Fuaran.UI.Types.Binding.projectSelectionField<string list>
        [ opaqueSentinel ]
        j

let private decodeBindingFloatSeq (path: string) (j: Json) : Result<Binding<float list>, DecodeError> =
    let parseStatic (p: string) (v: Json) : Result<float list, DecodeError> =
        match v with
        | JNull -> Ok [] // pre-429 read-compat: an empty-list-backed seq boxed to `null`
        | JString s when s = opaqueSentinel -> Ok []
        | _ ->
            match requireArray p v with
            | Error e -> Error e
            | Ok xs -> traverseIndexed (fun i item -> requireFloat (sprintf "%s[%d]" p i) item) xs

    bindingGeneric<float list> path parseStatic Fuaran.UI.Types.Binding.projectSelectionField<float list> [] j

/// Phase 2755 — a `Curve` field's knot list: an array of `[x, y]` pairs, the
/// `Interpolate` literal's own `knots` spelling. A `Static` literal is held to
/// the compute layer's knot rule HERE, with every refusal reported at the value
/// slot and the rule's own sentence: a member that is not a pair of numbers is
/// the same mistake as two knots out of order (a value no `Interpolate` reads),
/// so it is one refusal at one path rather than a type error at an element.
let private decodeBindingKnots (path: string) (j: Json) : Result<Binding<(float * float) list>, DecodeError> =
    let parseStatic (p: string) (v: Json) : Result<(float * float) list, DecodeError> =
        let refused (why: string) =
            wrongType p (sprintf "a knot list an Interpolate accepts (%s)" why)

        match v with
        | JArray items ->
            let pairs =
                items
                |> List.mapi (fun k item ->
                    match item with
                    | JArray [ a; b ] ->
                        match requireFloat p a, requireFloat p b with
                        | Ok x, Ok y -> Ok(x, y)
                        | _ -> Error(sprintf "knot %d is not an [x, y] pair of numbers" k)
                    | _ -> Error(sprintf "knot %d is not an [x, y] pair of numbers" k))

            match
                pairs
                |> List.tryPick (fun r ->
                    match r with
                    | Error why -> Some why
                    | Ok _ -> None)
            with
            | Some why -> refused why
            | None ->
                let knots =
                    pairs
                    |> List.choose (fun r ->
                        match r with
                        | Ok p -> Some p
                        | Error _ -> None)

                match Fuaran.UI.HostPrelude.Knots.check knots with
                | Some why -> refused why
                | None -> Ok knots
        | _ -> refused "a knot list is an array of [x, y] pairs"

    bindingGeneric<(float * float) list>
        path
        parseStatic
        Fuaran.UI.Types.Binding.projectSelectionField<(float * float) list>
        []
        j

let private decodeBindingRangePair (path: string) (j: Json) : Result<Binding<RangePair>, DecodeError> =
    // 0.2.0 — the dual-thumb Range control's (min, max) pair, the `RangePair`
    // record since the swap. Static forms: the object `{min, max}` (canonical)
    // or a two-element array (lenient).
    let parseStatic (p: string) (v: Json) : Result<RangePair, DecodeError> =
        match v with
        | JObject pf ->
            match tryField pf "min", tryField pf "max" with
            | Some mn, Some mx ->
                match requireFloat (p + ".min") mn, requireFloat (p + ".max") mx with
                | Ok a, Ok b -> Ok { Min = a; Max = b }
                | Error e, _
                | _, Error e -> Error e
            | _ -> wrongType p "object with min and max numbers"
        | JArray [ a; b ] ->
            match requireFloat (p + "[0]") a, requireFloat (p + "[1]") b with
            | Ok x, Ok y -> Ok { Min = x; Max = y }
            | Error e, _
            | _, Error e -> Error e
        | _ -> wrongType p "range pair ({min, max} object or [min, max] array)"

    // The canonical Static pair rides as the BARE `{min, max}` object (the
    // Phase-423 range shape, no envelope) — accept it before the generic
    // binding dispatch, which would otherwise demand a `$type`.
    match j with
    | JObject pf when
        (tryField pf "$type").IsNone
        && (tryField pf "min").IsSome
        && (tryField pf "max").IsSome
        ->
        parseStatic path j |> Result.map (Some >> Binding.Static)
    | _ ->
        bindingGeneric<RangePair>
            path
            parseStatic
            Fuaran.UI.Types.Binding.projectSelectionField<RangePair>
            { Min = 0.0; Max = 0.0 }
            j

let private decodeBindingStringPair (path: string) (j: Json) : Result<Binding<DateTimeRangePair>, DecodeError> =
    // Phase 725 — the DateRange control's (from, to) ISO-8601 pair. Mirrors
    // `decodeBindingFloatPair`: the bare `{from, to}` object is canonical, a
    // two-element `[from, to]` array is the lenient coercion, and the
    // `Static`-enveloped form stays accepted through the generic dispatch.
    let ordered (p: string) (a: string, b: string) : Result<DateTimeRangePair, DecodeError> =
        // Didactic domain rule: a LITERAL pair must be ordered. Same-variant
        // ISO-8601 strings sort lexicographically in chronological order, so an
        // ordinal compare is total here — no date parsing, no locale. Only a
        // literal pair is checked; a bound pair's ordering is a runtime concern.
        if String.CompareOrdinal(a, b) > 0 then
            err
                DecodeErrorCode.WRONG_TYPE
                p
                (sprintf
                    "date-range start '%s' is after end '%s' — a DateRange pair is ordered (from <= to); ISO-8601 strings of one variant compare lexicographically, so swap the two values"
                    a
                    b)
                (Some "ordered ISO-8601 pair ({\"from\": <iso>, \"to\": <iso>} with from <= to)")
        else
            Ok { From = a; To = b }

    let parseStatic (p: string) (v: Json) : Result<DateTimeRangePair, DecodeError> =
        match v with
        | JObject pf ->
            match tryField pf "from", tryField pf "to" with
            | Some f, Some t ->
                match requireString (p + ".from") f, requireString (p + ".to") t with
                | Ok a, Ok b -> ordered p (a, b)
                | Error e, _
                | _, Error e -> Error e
            | _ -> wrongType p "object with from and to ISO-8601 strings"
        | JArray [ a; b ] ->
            match requireString (p + "[0]") a, requireString (p + "[1]") b with
            | Ok x, Ok y -> ordered p (x, y)
            | Error e, _
            | _, Error e -> Error e
        | _ -> wrongType p "date-range pair ({from, to} object or [from, to] array)"

    // The canonical Static pair rides as the BARE `{from, to}` object (the
    // Range precedent, no envelope) — accept it before the generic binding
    // dispatch, which would otherwise demand a `$type`.
    match j with
    | JObject pf when
        (tryField pf "$type").IsNone
        && (tryField pf "from").IsSome
        && (tryField pf "to").IsSome
        ->
        parseStatic path j |> Result.map (Some >> Binding.Static)
    | _ ->
        bindingGeneric<DateTimeRangePair>
            path
            parseStatic
            Fuaran.UI.Types.Binding.projectSelectionField<DateTimeRangePair>
            { From = ""; To = "" }
            j

// fuaran#665 — the typed rows decoder: a rows payload is an array of row
// objects (each decoding to a `Row = Map<string, obj>` with `decodeObj` cell
// shapes), with the legacy `"<opaque>"` sentinel accepted indefinitely
// (read-compat → the empty feed, exactly the pre-typed behaviour). A non-object
// row element is a named decode error.
let private decodeRowSeq (path: string) (j: Json) : Result<Binding<Row seq>, DecodeError> =
    let parseRow (p: string) (v: Json) : Result<Row, DecodeError> =
        match v with
        | JObject fields -> Ok(fields |> Map.map (fun _ cell -> decodeObj cell))
        | _ -> wrongType p "row object"

    let parseStatic (p: string) (v: Json) : Result<Row seq, DecodeError> =
        match v with
        | JNull -> Ok Seq.empty // lenient shorthand for absence (rule 4 decode-accept)
        | JString s when s = opaqueSentinel -> Ok Seq.empty
        | _ ->
            match requireArray p v with
            | Error e -> Error e
            | Ok xs ->
                xs
                |> traverseIndexed (fun i item -> parseRow (sprintf "%s[%d]" p i) item)
                |> Result.map Seq.ofList

    bindingGeneric<Row seq> path parseStatic Fuaran.UI.Types.Binding.projectSelectionField<Row seq> Seq.empty j

let private decodeMapMarker (path: string) (j: Json) : Result<MapMarker, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let labelR =
            // A `TextSource`, as the SelectOption label is (Phase 2811).
            requireField path fields "label" "marker label TextSource"
            |> Result.bind (decodeTextSource (path + ".label"))

        let latR =
            match requireField path fields "latitude" "marker latitude float" with
            | Error e -> Error e
            | Ok v -> requireFloat (path + ".latitude") v

        let lonR =
            match requireField path fields "longitude" "marker longitude float" with
            | Error e -> Error e
            | Ok v -> requireFloat (path + ".longitude") v

        match labelR, latR, lonR with
        | Ok label, Ok lat, Ok lon ->
            Ok
                { Label = label
                  Latitude = lat
                  Longitude = lon }
        | Error e, _, _
        | _, Error e, _
        | _, _, Error e -> Error e

let private decodeBindingMarkerSeq (path: string) (j: Json) : Result<Binding<MapMarker list>, DecodeError> =
    let parseStatic (p: string) (v: Json) : Result<MapMarker list, DecodeError> =
        match v with
        | JNull -> Ok [] // pre-429 read-compat: an empty-list-backed seq boxed to `null`
        | JString s when s = opaqueSentinel -> Ok []
        | _ ->
            match requireArray p v with
            | Error e -> Error e
            | Ok xs -> traverseIndexed (fun i m -> decodeMapMarker (sprintf "%s[%d]" p i) m) xs

    bindingGeneric<MapMarker list> path parseStatic Fuaran.UI.Types.Binding.projectSelectionField<MapMarker list> [] j

// ─── Action decoder ─────────────────────────────────────────────────────
//
// Storage-shape erasure: every `Action<'Msg>` decodes to `Action<obj>`.
// Closure-bearing slots (`Dispatch msg`, `Call onResult`, `ReadFileBody onRead`)
// substitute a `box closureSentinel` placeholder; non-closure slots decode fully.
// The rule is one function, generic in the message type (`decodeActionAs`), so
// an `UpdateProp` into a typed tree reads an action by the same rule and names
// what a message position becomes there (Phase 2968, D57).
//
// Phase 1152 — `Action.Dispatch` is marked in-process-only by the IDL
// annotation, which renders as `[<Obsolete(…, false)>]`: FS0044 at every
// mention, and an error here under `TreatWarningsAsErrors`. Scoped off for this
// ONE declaration and reopened after it. This decoder is the very mechanism the
// marking DESCRIBES — its `"Dispatch"` arm is where the sentinel replaces the
// lost closure — so it is the last place the warning could tell anyone
// something they did not already know.
#nowarn "44"

/// `Action.Call`'s optional `into` target.
let private decodeCallInto (path: string) (intoJ: Json) : Result<CallResultTarget, DecodeError> =
    match requireObject path intoJ with
    | Error e -> Error e
    | Ok intoFields ->
        match requireDiscriminator path intoFields with
        | Error e -> Error e
        | Ok "State" ->
            requireField path intoFields "key" "state key string"
            |> Result.bind (requireString (path + ".key"))
            |> Result.map CallResultTarget.State
        | Ok "Query" ->
            requireField path intoFields "name" "query name string"
            |> Result.bind (requireString (path + ".name"))
            |> Result.map CallResultTarget.Query
        | Ok s -> unknownDuCase path s "State | Query"

let rec private decodeActionAs<'Msg>
    (message: string -> Result<'Msg, DecodeError>)
    (path: string)
    (j: Json)
    : Result<Action<'Msg>, DecodeError> =
    // 0.2.2 DIDACTIC — a bare string in an Action slot (pilot-3: gemini wrote
    // the "<closure>" sentinel as the VALUE 9×). Never coerced — a sentinel
    // action would be a dead control passing the gate — but the error names
    // the fix so the repair channel converts.
    match j with
    | JString s ->
        err
            DecodeErrorCode.WRONG_TYPE
            path
            (sprintf
                "expected JSON object, got the string '%s' — an action is a $type-discriminated object (SetState | Navigate | Call | Notify | Chain | AiTool | WriteToClipboard | Invoke); \"<closure>\" is not authorable. Pick a real action, e.g. {\"$type\":\"SetState\",\"key\":…,\"value\":…}"
                (if s.Length > 24 then s.Substring(0, 24) + "…" else s))
            (Some "Action object")
    | _ ->

        match requireObject path j with
        | Error e -> Error e
        | Ok fields ->
            match requireDiscriminator path fields with
            | Error e -> Error e
            | Ok "Dispatch" -> message path |> Result.map Action.Dispatch
            | Ok "Call" ->
                // Field alias: url — the fetch prior for the same concept.
                let endpointR =
                    requireFieldAliased path fields "endpoint" [ "url" ] "ApiEndpoint string"
                    |> Result.bind (requireString (path + ".endpoint"))

                let onResultR =
                    match tryField fields "onResult" with
                    | Some _ -> message (path + ".onResult") |> Result.map (fun m -> Some(fun (_: obj) -> m))
                    | None -> Ok None

                // `into` is a sibling of `endpoint`, decoded whatever it holds (WIRE_FORMAT §29.1).
                let intoR =
                    match tryField fields "into" with
                    | None -> Ok None
                    | Some intoJ -> decodeCallInto (path + ".into") intoJ |> Result.map Some

                both endpointR (both onResultR intoR)
                |> Result.map (fun (ep, (onResult, into)) -> Action.Call(ep, onResult, into))
            | Ok "Notify" ->
                both
                    (requireField path fields "channel" "notification channel string"
                     |> Result.bind (requireString (path + ".channel")))
                    (requireField path fields "payload" "JSON value payload"
                     |> Result.bind (decodeJVal (path + ".payload")))
                |> Result.map Action.Notify
            | Ok "Navigate" ->
                // Field aliases: href/url/to — the HTML / React-Router prior for the
                // same concept (observed 2/2 in the 2026-07-16 Kimi smokes).
                //
                // Phase 1536 — the route is a `TextSource`, so a route may be
                // computed from what the reader is looking at rather than only
                // typed by the author. `decodeTextSource` is the whole
                // decode-upgrade and it needs no lenient special case: it
                // ALREADY accepts a bare JSON string as `TextSource.Literal`
                // (the §16 shorthand every text slot in the language shares),
                // so every document written against the pre-1536 spelling —
                // including one using an alias — decodes here unchanged and
                // re-encodes to the same bytes. The aliases keep working
                // because they are resolved BEFORE the value is decoded, so
                // there is still exactly one canonical field a router can be
                // reached through.
                //
                // `target` is omitted at `Self`, so absence is the pre-1536
                // behaviour.
                both
                    (requireFieldAliased path fields "route" [ "href"; "url"; "to" ] "route TextSource"
                     |> Result.bind (decodeTextSource (path + ".route")))
                    (match tryField fields "target" with
                     | None -> Ok NavigateTarget.Self
                     | Some t -> decodeNavigateTarget (path + ".target") t)
                |> Result.map Action.Navigate
            | Ok "SetState" ->
                // Phase 818 — `value` (a literal JSON value) XOR `valueFrom`
                // (a Binding evaluated at dispatch time inside the existing
                // gate). Exactly one must be present; both / neither error
                // didactically naming both fields.
                let keyR =
                    requireField path fields "key" "state key string"
                    |> Result.bind (requireString (path + ".key"))

                // The written value is a sibling of `key`, decoded whatever the key
                // holds (WIRE_FORMAT §29.1).
                let valueR =
                    match tryField fields "value", tryField fields "valueFrom" with
                    | Some _, Some _ ->
                        err
                            DecodeErrorCode.WRONG_TYPE
                            (path + ".valueFrom")
                            "SetState carries both 'value' and 'valueFrom' — exactly one is allowed"
                            (Some
                                "either 'value' (a literal JSON value written verbatim) or 'valueFrom' (a Binding — State / Selection / Query / Transform — evaluated at dispatch time); remove one")
                    | None, None ->
                        missingField
                            path
                            "value"
                            "a literal JSON value under 'value', or a Binding under 'valueFrom' (evaluated at dispatch time)"
                    | Some vJ, None -> decodeJVal (path + ".value") vJ |> Result.map (fun v -> Some v, None)
                    | None, Some bJ -> decodeBindingJVal (path + ".valueFrom") bJ |> Result.map (fun b -> None, Some b)

                both keyR valueR |> Result.map (fun (key, (v, b)) -> Action.SetState(key, v, b))
            | Ok "AiTool" ->
                both
                    (requireField path fields "toolName" "AI tool name string"
                     |> Result.bind (requireString (path + ".toolName")))
                    (requireField path fields "args" "JSON value args"
                     |> Result.bind (decodeJVal (path + ".args")))
                |> Result.map Action.AiTool
            | Ok "Chain" ->
                match requireField path fields "ops" "Action list (Chain)" with
                | Error e -> Error e
                | Ok oJ ->
                    match requireArray (path + ".ops") oJ with
                    | Error e -> Error e
                    | Ok xs ->
                        traverseIndexed (fun i item -> decodeActionAs message (sprintf "%s.ops[%d]" path i) item) xs
                        |> Result.map Action.Chain
            | Ok "CommitLocal" ->
                // Targets a Local-bound input by NodeId; the
                // renderer dispatches a DOM custom event keyed on the id.
                match requireField path fields "nodeId" "Local-bound input NodeId string" with
                | Error e -> Error e
                | Ok v -> requireString (path + ".nodeId") v |> Result.map Action.CommitLocal
            | Ok "WriteToClipboard" ->
                // Phase 1126 — the clipboard payload is a `TextSource`, so a
                // reader can copy a bound value rather than only a literal the
                // author typed.
                //
                // `decodeTextSource` is the whole decode-upgrade, and it needs
                // no lenient special case: it ALREADY accepts a bare JSON
                // string as `TextSource.Literal` (the §16 shorthand every text
                // slot in the language shares), so every document written
                // against the pre-1126 spelling decodes here unchanged, and to
                // the same bytes on re-encode. What it additionally accepts now
                // is the `{"$type":"Bound",…}` / `{"$type":"I18n",…}` object,
                // and the explicit `{"$type":"Literal","text":…}` envelope that
                // normalises back down to the bare string.
                match requireField path fields "text" "clipboard payload TextSource" with
                | Error e -> Error e
                | Ok v -> decodeTextSource (path + ".text") v |> Result.map Action.WriteToClipboard
            | Ok "Confirm" ->
                // Phase 1537 — ask, then act. `prompt` is a `TextSource` (so the
                // question can name what the reader selected), `onConfirm` is
                // required and `onCancel` optional — an author who declares no
                // cancel branch means "nothing happens", which is exactly what
                // an absent action expresses.
                //
                // THE DEPTH-ONE REFUSAL is the substance of this arm. A
                // `Confirm` reachable from either continuation is refused, and
                // the check runs on the DECODED continuation rather than on its
                // JSON, so `Chain [ …, Confirm … ]` is caught by the same line
                // that catches a bare nested one. A dialogue that answers a
                // dialogue is a modal stack a reader cannot escape, and it
                // expresses no intent one question does not.
                //
                // `WRONG_TYPE` follows the `SetState` value/valueFrom and
                // `Print`-with-payload precedents: a decoder POLICY refusal
                // reuses it, where a code of its own would be a wire-visible
                // widening every host in the §11.0 roster would owe an adoption
                // for, to name a refusal that already has a home.
                //
                // `Dispatch` inside a continuation is NOT refused here, and that
                // is deliberate rather than an omission: it decodes to the
                // closure sentinel exactly as it does anywhere else, and the
                // transport refusal (FUARAN112) is what stops it from being
                // SENT. One rule, one place.
                let rec nestedConfirmPath (p: string) (a: Action<'Msg>) : string option =
                    match a with
                    | Action.Confirm _ -> Some p
                    | Action.Chain ops ->
                        ops
                        |> List.mapi (fun i o -> nestedConfirmPath (sprintf "%s.ops[%d]" p i) o)
                        |> List.tryPick id
                    // Phase 2107 — a selection's arms are reachable from the
                    // continuation too, so a confirm inside one is as nested.
                    | Action.Choose(_, whenTrue, whenFalse, _) ->
                        match nestedConfirmPath (p + ".whenTrue") whenTrue with
                        | Some found -> Some found
                        | None -> whenFalse |> Option.bind (nestedConfirmPath (p + ".whenFalse"))
                    | _ -> None

                let refuseNested (p: string) (a: Action<'Msg>) : Result<Action<'Msg>, DecodeError> =
                    match nestedConfirmPath p a with
                    | Some found ->
                        err
                            DecodeErrorCode.WRONG_TYPE
                            found
                            "a Confirm may not appear inside another Confirm's continuation — confirmation is bounded at one question. A dialogue that answers a dialogue is a modal stack the reader cannot escape, and it says nothing a single question does not."
                            (Some "any action but Confirm")
                    | None -> Ok a

                // `prompt`, `onConfirm` and `onCancel` are sibling members, each
                // decoded whatever the others hold (WIRE_FORMAT §29.1).
                let promptR =
                    requireField path fields "prompt" "confirm prompt TextSource"
                    |> Result.bind (decodeTextSource (path + ".prompt"))

                let onConfirmR =
                    requireField path fields "onConfirm" "Action to dispatch on acceptance"
                    |> Result.bind (decodeActionAs message (path + ".onConfirm"))
                    |> Result.bind (refuseNested (path + ".onConfirm"))

                let onCancelR =
                    match tryField fields "onCancel" with
                    | None -> Ok None
                    | Some cancelJ ->
                        decodeActionAs message (path + ".onCancel") cancelJ
                        |> Result.bind (refuseNested (path + ".onCancel"))
                        |> Result.map Some

                both promptR (both onConfirmR onCancelR)
                |> Result.map (fun (prompt, (onConfirm, onCancel)) -> Action.Confirm(prompt, onConfirm, onCancel))
            | Ok "Choose" ->
                // Phase 2107 — the bounded core's SELECTION, spelled with its
                // own name (WIRE_FORMAT §3.6.34). `condition` and `exit` are
                // Bindings evaluated at dispatch time (the `SetState.valueFrom`
                // decoder); `whenTrue` is required, and an absent `whenFalse`
                // means nothing runs — the `Confirm.onCancel` shape. The four
                // members are siblings, each decoded whatever the others hold
                // (WIRE_FORMAT §29.1).
                let conditionR =
                    requireField path fields "condition" "Binding evaluated at dispatch time"
                    |> Result.bind (decodeBindingJVal (path + ".condition"))

                let whenTrueR =
                    requireField path fields "whenTrue" "Action run when the condition is true"
                    |> Result.bind (decodeActionAs message (path + ".whenTrue"))

                let whenFalseR =
                    match tryField fields "whenFalse" with
                    | None -> Ok None
                    | Some j -> decodeActionAs message (path + ".whenFalse") j |> Result.map Some

                let exitR =
                    match tryField fields "exit" with
                    | None -> Ok None
                    | Some j -> decodeBindingJVal (path + ".exit") j |> Result.map Some

                both (both conditionR whenTrueR) (both whenFalseR exitR)
                |> Result.map (fun ((condition, whenTrue), (whenFalse, exit)) ->
                    Action.Choose(condition, whenTrue, whenFalse, exit))
            | Ok "Require" ->
                // Phase 2107 — the bounded core's halting GUARD: one Binding,
                // evaluated at dispatch time.
                requireField path fields "condition" "Binding that must resolve to true"
                |> Result.bind (decodeBindingJVal (path + ".condition"))
                |> Result.map Action.Require
            | Ok "Focus" ->
                // Phase 1537 — a bare node id, the `CommitLocal` shape. It
                // addresses a node in THIS document, so there is nothing for a
                // binding to compute and no `TextSource` here.
                match requireField path fields "nodeId" "NodeId string of the node to focus" with
                | Error e -> Error e
                | Ok v -> requireString (path + ".nodeId") v |> Result.map Action.Focus
            | Ok "Print" ->
                // Phase 1124 — payload-free. `{"$type":"Print"}` and nothing else.
                //
                // A member beside the discriminator is REFUSED rather than
                // ignored, and this is the one Action arm that is strict about
                // it. Everywhere else an unrecognised member is a member the
                // decoder has not learned yet, and dropping it costs nothing.
                // Here there is no member to learn: the ruling is that a
                // document may say *print now* and nothing about how, because
                // the paged medium is the host's and the dialogue is the
                // reader's. So `{"$type":"Print","pages":"1-3"}` is not a
                // forward-compatible emission — it is an emitter believing it
                // constrained a printing it did not constrain, and silently
                // dropping the member would leave that belief intact.
                //
                // `WRONG_TYPE` follows the `SetState` value/valueFrom precedent
                // (a decoder POLICY refusal reuses it); a code of its own would
                // be a wire-visible widening every host in the §11.0 roster
                // would owe an adoption for, to name a refusal that already has
                // a home.
                // `fields` is a Map, so the keys arrive sorted — the message
                // names them in a stable order whatever the emission's order was.
                let extras =
                    fields |> Map.toList |> List.map fst |> List.filter (fun k -> k <> "$type")

                match extras with
                | [] -> Ok Action.Print
                | k :: _ ->
                    err
                        DecodeErrorCode.WRONG_TYPE
                        (path + "." + k)
                        (sprintf
                            "Print carries no members — found %s. Printing has no wire parameters at all: page size, margins, sheet range and copies belong to the host's page setup and to the dialogue the reader operates, so there is nothing here to declare. Emit {\"$type\":\"Print\"} exactly."
                            (extras |> List.map (sprintf "'%s'") |> String.concat ", "))
                        (Some "no members")
            | Ok "ReadFileBody" ->
                // Phase 136 — only `fileRef` (the opaque id) + `encoding` cross
                // the wire. The decoded `FileRef` carries `Handle = None` (no
                // browser blob on a decoded tree); `onRead` reconstructs as a
                // no-op closure that re-encodes to the `"<closure>"` sentinel.
                both
                    (requireField path fields "fileRef" "FileRef id string"
                     |> Result.bind (requireString (path + ".fileRef")))
                    (requireField path fields "encoding" "FileReadEncoding"
                     |> Result.bind (decodeFileReadEncoding (path + ".encoding")))
                |> Result.bind (fun (fileId, encoding) ->
                    // Positional since the swap: wire id + host-only
                    // handle (always None on a decoded tree) + the
                    // sentinel-restored onRead.
                    message (path + ".onRead")
                    |> Result.map (fun m -> Action.ReadFileBody(fileId, None, encoding, Some(fun _ -> m))))
            | Ok "Invoke" ->
                // Phase 283 — invoke a host-registered capability as an effect. `capabilityId` + scalar
                // `(addr, value)` args; the body is never on the wire.
                both
                    (requireField path fields "capabilityId" "capability id string"
                     |> Result.bind (requireString (path + ".capabilityId")))
                    (requireField path fields "args" "invoke args array"
                     |> Result.bind (decodeInvokeArgs (path + ".args")))
                // qualified — `Action.Invoke` alone resolves to `System.Action.Invoke` (a method).
                |> Result.map (fun (capabilityId, args) ->
                    Fuaran.UI.Types.Action.Invoke(
                        capabilityId,
                        args |> List.map (fun (addr, v) -> ({ Addr = addr; Value = v }: InvokeArg))
                    ))
            | Ok s ->
                unknownDuCase
                    path
                    s
                    "Dispatch | Call | Notify | Navigate | SetState | AiTool | Chain | CommitLocal | WriteToClipboard | ReadFileBody | Invoke | Print | Confirm | Focus | Choose | Require"

/// The node decoder's reading of an action: an in-process message position (`Dispatch`, `Call.onResult`,
/// `ReadFileBody.onRead`) holds the `"<closure>"` placeholder, the one value the wire carries there.
let private decodeAction (path: string) (j: Json) : Result<Action<obj>, DecodeError> =
    decodeActionAs (fun _ -> Ok(box closureSentinel)) path j

let private decodeKeyBindingAs<'Msg>
    (message: string -> Result<'Msg, DecodeError>)
    (path: string)
    (j: Json)
    : Result<KeyBinding<'Msg>, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let keyR =
            requireField path fields "key" "BoxKey"
            |> Result.bind (decodeBoxKey (path + ".key"))

        let actionR =
            requireField path fields "action" "Action"
            |> Result.bind (decodeActionAs message (path + ".action"))

        match keyR, actionR with
        | Ok key, Ok action -> Ok { Action = action; Key = key }
        | Error e, _
        | _, Error e -> Error e

let private decodeKeyBindingsAs<'Msg>
    (message: string -> Result<'Msg, DecodeError>)
    (path: string)
    (j: Json)
    : Result<KeyBinding<'Msg> list, DecodeError> =
    requireArray path j
    |> Result.bind (fun items ->
        let seen = System.Collections.Generic.HashSet<BoxKey>()

        let rec loop i acc =
            function
            | [] -> Ok(List.rev acc)
            | item :: rest ->
                let itemPath = sprintf "%s[%d]" path i

                match decodeKeyBindingAs message itemPath item with
                | Error e -> Error e
                | Ok kb ->
                    if not (seen.Add kb.Key) then
                        wrongType (itemPath + ".key") "unique BoxKey (duplicate key binding on Box)"
                    else
                        loop (i + 1) (kb :: acc) rest

        loop 0 [] items)

let private decodeKeyBindings (path: string) (j: Json) : Result<KeyBinding<obj> list, DecodeError> =
    decodeKeyBindingsAs (fun _ -> Ok(box closureSentinel)) path j

let private decodeButtonMenuItemAs<'Msg>
    (message: string -> Result<'Msg, DecodeError>)
    (path: string)
    (j: Json)
    : Result<ButtonMenuItem<'Msg>, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let actionR =
            requireField path fields "action" "menu item Action"
            |> Result.bind (decodeActionAs message (path + ".action"))

        let labelR =
            requireField path fields "label" "menu item TextSource label"
            |> Result.bind (decodeTextSource (path + ".label"))
            |> Result.bind (fun ts ->
                match ts with
                | TextSource.Literal s when String.IsNullOrWhiteSpace s ->
                    wrongType (path + ".label") "a non-empty menu item label"
                | _ -> Ok ts)

        let iconR =
            match tryField fields "icon" with
            | None -> Ok None
            | Some v ->
                requireString (path + ".icon") v
                |> Result.bind (fun s ->
                    if String.IsNullOrWhiteSpace s then
                        wrongType (path + ".icon") "a non-empty icon name"
                    else
                        Ok(Some s))

        let disabledR =
            fieldOrDefault fields "disabled" false (requireBool (path + ".disabled"))

        let toneR =
            fieldOrDefault fields "tone" ToneVariant.Default (decodeTone (path + ".tone"))

        match actionR, labelR, iconR, disabledR, toneR with
        | Ok action, Ok label, Ok icon, Ok disabled, Ok tone ->
            Ok
                { Action = action
                  Disabled = disabled
                  Icon = icon
                  Label = label
                  Tone = tone }
        | Error e, _, _, _, _
        | _, Error e, _, _, _
        | _, _, Error e, _, _
        | _, _, _, Error e, _
        | _, _, _, _, Error e -> Error e

let private decodeButtonMenuItemsAs<'Msg>
    (message: string -> Result<'Msg, DecodeError>)
    (path: string)
    (j: Json)
    : Result<ButtonMenuItem<'Msg> list, DecodeError> =
    requireArray path j
    |> Result.bind (fun items ->
        if items.Length > Fuaran.UI.WireLimits.MaxButtonMenuItems then
            err
                DecodeErrorCode.LIMIT_EXCEEDED
                path
                (sprintf
                    "button menu length %d exceeds the maximum of %d (WIRE_FORMAT 21.13)"
                    items.Length
                    Fuaran.UI.WireLimits.MaxButtonMenuItems)
                (Some(sprintf "at most %d menu items on one Button" Fuaran.UI.WireLimits.MaxButtonMenuItems))
        else
            traverseIndexed (fun i item -> decodeButtonMenuItemAs message (sprintf "%s[%d]" path i) item) items)

let private decodeButtonMenuItems (path: string) (j: Json) : Result<ButtonMenuItem<obj> list, DecodeError> =
    decodeButtonMenuItemsAs (fun _ -> Ok(box closureSentinel)) path j

#warnon "44"

// ─── Spec decoders ───────────────────────────────────────────────────────

/// Phase 2472 — one further comparison on a `Metric`. `label` and `value` are
/// required; `format` and `polarity` omit at their identity defaults, exactly as
/// the tile's own `format` and `trendPolarity` do.
let private decodeMetricComparison (path: string) (j: Json) : Result<MetricComparison, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let labelR =
            requireField path fields "label" "comparison label TextSource"
            |> Result.bind (decodeTextSource (path + ".label"))

        let valueR =
            requireField path fields "value" "comparison value binding"
            |> Result.bind (decodeBindingFloat (path + ".value"))

        let formatR =
            fieldOrDefault fields "format" CellFormat.None (decodeCellFormat (path + ".format"))

        let polarityR =
            fieldOrDefault fields "polarity" TrendPolarity.HigherIsBetter (decodeTrendPolarity (path + ".polarity"))

        match labelR, valueR, formatR, polarityR with
        | Ok label, Ok value, Ok format, Ok polarity ->
            Ok
                { Label = label
                  Value = value
                  Format = format
                  Polarity = polarity }
        | Error e, _, _, _
        | _, Error e, _, _
        | _, _, Error e, _
        | _, _, _, Error e -> Error e

let private decodeMetricSpec (path: string) (j: Json) : Result<MetricSpec, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let labelR =
            requireField path fields "label" "Metric label TextSource"
            |> Result.bind (decodeTextSource (path + ".label"))

        let sourceR =
            // Field aliases: value (the universal KPI-card prior) / data.
            // DIDACTIC ERROR (2026-07-17): a text value here is the single
            // biggest observed emission error (~130 launch-eval cells, every
            // provider) — the error names the right kind so the structured
            // repair channel self-corrects instead of dead-ending.
            // 0.2.0 rename (clean break): the scalar displayed value is `value`;
            // `source` is NOT accepted (pre-launch, no legacy alias). `data` stays
            // as a web-prior alias.
            requireFieldAliased path fields "value" [ "data" ] "Metric value binding"
            |> Result.bind (decodeBindingFloat (path + ".value"))
            |> Result.mapError (fun e ->
                if e.Message.Contains "expected JSON number" then
                    amendDefect
                        e
                        { e with
                            Message =
                                e.Message
                                + " — Metric is numeric-only (trendable KPI); a labeled TEXT fact belongs in Fact: {\"$type\":\"Fact\",\"label\":…,\"value\":…}" }
                else
                    e)

        // Phase 460 — the stylistic fields are omitted-when-default on the wire;
        // restore the identity default on absence (`CellFormat.None` /
        // `ToneVariant.Default` / `StyleWeight.Standard` / `Emphasis.Normal`).
        // Explicit values keep decoding (read-compat). Mirrors the Phase 147
        // `role`/`voice` decode in `decodeSemanticStyle`.
        let formatR =
            match tryField fields "format" with
            | None -> Ok CellFormat.None
            | Some v -> decodeCellFormat (path + ".format") v

        let toneR =
            match tryField fields "tone" with
            | None -> Ok()
            | Some v -> decodeTone (path + ".tone") v |> Result.map ignore

        let weightR =
            match tryField fields "weight" with
            | None -> Ok()
            | Some v -> decodeWeight (path + ".weight") v |> Result.map ignore

        let emphasisR =
            match tryField fields "emphasis" with
            | None -> Ok()
            | Some v -> decodeEmphasis (path + ".emphasis") v |> Result.map ignore

        let trendR =
            match tryField fields "trend" with
            | None -> Ok None
            | Some v -> decodeBindingFloat (path + ".trend") v |> Result.map Some

        let trendFormatR =
            match tryField fields "trendFormat" with
            | None -> Ok None
            | Some v -> decodeCellFormat (path + ".trendFormat") v |> Result.map Some

        // Phase 867 - omitted-when-default, so absence IS `HigherIsBetter`; a
        // pre-867 document decodes to exactly the reading it always had.
        let trendPolarityR =
            match tryField fields "trendPolarity" with
            | None -> Ok TrendPolarity.HigherIsBetter
            | Some v -> decodeTrendPolarity (path + ".trendPolarity") v

        // Phase 2472 - omitted when empty, so a document without it decodes to
        // exactly the single-trend tile it always was.
        let comparisonsR =
            match tryField fields "comparisons" with
            | None -> Ok []
            | Some v ->
                requireArray (path + ".comparisons") v
                |> Result.bind (
                    traverseIndexed (fun i el -> decodeMetricComparison (sprintf "%s.comparisons[%d]" path i) el)
                )

        let iconR =
            match tryField fields "icon" with
            | None -> Ok None
            | Some v -> requireString (path + ".icon") v |> Result.map Some

        let subtextR =
            match tryField fields "subtext" with
            | None -> Ok None
            | Some v -> decodeTextSource (path + ".subtext") v |> Result.map Some

        match
            labelR,
            sourceR,
            formatR,
            toneR,
            weightR,
            emphasisR,
            trendR,
            trendFormatR,
            trendPolarityR,
            comparisonsR,
            iconR,
            subtextR
        with
        | Ok label,
          Ok source,
          Ok format,
          Ok(),
          Ok(),
          Ok(),
          Ok trend,
          Ok trendFormat,
          Ok trendPolarity,
          Ok comparisons,
          Ok icon,
          Ok subtext ->
            Ok
                { Label = label
                  Value = source
                  Format = format
                  Trend = trend
                  TrendFormat = trendFormat
                  TrendPolarity = trendPolarity
                  Comparisons = comparisons
                  Icon = icon
                  Subtext = subtext }
        | Error e, _, _, _, _, _, _, _, _, _, _, _
        | _, Error e, _, _, _, _, _, _, _, _, _, _
        | _, _, Error e, _, _, _, _, _, _, _, _, _
        | _, _, _, Error e, _, _, _, _, _, _, _, _
        | _, _, _, _, Error e, _, _, _, _, _, _, _
        | _, _, _, _, _, Error e, _, _, _, _, _, _
        | _, _, _, _, _, _, Error e, _, _, _, _, _
        | _, _, _, _, _, _, _, Error e, _, _, _, _
        | _, _, _, _, _, _, _, _, Error e, _, _, _
        | _, _, _, _, _, _, _, _, _, Error e, _, _
        | _, _, _, _, _, _, _, _, _, _, Error e, _
        | _, _, _, _, _, _, _, _, _, _, _, Error e -> Error e

let private decodeLabelValueRowSpec (path: string) (j: Json) : Result<LabelValueRowSpec, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let labelR =
            requireField path fields "label" "row TextSource label"
            |> Result.bind (decodeTextSource (path + ".label"))

        let sourceR =
            requireFieldAliased path fields "value" [ "data" ] "row Binding<float> value"
            |> Result.bind (decodeBindingFloat (path + ".value"))

        // Phase 460 — `format` omitted-when-default (`CellFormat.None`) on the
        // wire. The `emphasis` bool here is behavioural, not the `Emphasis` style
        // DU — out of this phase's stylistic scope, stays required.
        let formatR =
            match tryField fields "format" with
            | None -> Ok CellFormat.None
            | Some v -> decodeCellFormat (path + ".format") v

        // 0.2.2 — `emphasis` is omitted-when-false (aligning with Fact's
        // identical flag); the cross-vocabulary coercion moved to the shared
        // `decodeEmphasisFlag` (2026-07-19 sweep: the 0.2.2 site-local version
        // missed the Phase-460 aliases — pilot-4 saw 'Strong' hard-fail here —
        // and Fact's identical flag had no coercion at all).
        let emphasisR =
            match tryField fields "emphasis" with
            | None -> Ok()
            | Some v -> decodeEmphasisFlag (path + ".emphasis") v |> Result.map ignore

        let helpR =
            match tryField fields "help" with
            | None -> Ok None
            | Some v -> decodeTextSource (path + ".help") v |> Result.map Some

        match labelR, sourceR, formatR, emphasisR, helpR with
        | Ok label, Ok source, Ok format, Ok(), Ok help ->
            Ok
                { Label = label
                  Value = source
                  Format = format
                  Help = help }
        | Error e, _, _, _, _
        | _, Error e, _, _, _
        | _, _, Error e, _, _
        | _, _, _, Error e, _
        | _, _, _, _, Error e -> Error e

/// Phase 2591 — a citation's name is what a `cite:<name>` link destination says, so it is a
/// token no Markdown destination needs escaping for (WIRE_FORMAT.md §3.6.32).
let private isCitationName (name: string) : bool =
    name <> ""
    && name
       |> Seq.forall (fun c ->
           (c >= 'a' && c <= 'z')
           || (c >= 'A' && c <= 'Z')
           || (c >= '0' && c <= '9')
           || c = '-'
           || c = '_')

let private decodeLinkSpec (path: string) (j: Json) : Result<LinkSpec, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let hrefR =
            requireField path fields "href" "link Binding<string> Href"
            |> Result.bind (decodeBindingString (path + ".href"))

        let labelR =
            requireField path fields "label" "link label TextSource"
            |> Result.bind (decodeTextSource (path + ".label"))

        let downloadR =
            fieldOrDefault fields "download" false (requireBool (path + ".download"))

        let relR =
            match tryField fields "rel" with
            | None -> Ok None
            | Some v -> requireString (path + ".rel") v |> Result.map Some

        let targetR =
            match tryField fields "target" with
            | None -> Ok None
            | Some v -> requireString (path + ".target") v |> Result.map Some

        let protectionR =
            match tryField fields "protection" with
            | None -> Ok None
            | Some v -> decodeLinkProtection (path + ".protection") v |> Result.map Some

        match hrefR, labelR, downloadR, relR, targetR, protectionR with
        | Ok href, Ok label, Ok download, Ok rel, Ok target, Ok protection ->
            Ok
                { Href = href
                  Label = label
                  Rel = rel
                  Target = target
                  Download = download
                  Protection = protection }
        | Error e, _, _, _, _, _
        | _, Error e, _, _, _, _
        | _, _, Error e, _, _, _
        | _, _, _, Error e, _, _
        | _, _, _, _, Error e, _
        | _, _, _, _, _, Error e -> Error e

/// Phase 2517 — what an affordance's SET patterns must say about the slot,
/// decided by the kind that carries it (WIRE_FORMAT §31.2). A `Button` is a
/// click: there is no value for a slot to name, so a pattern carrying one is
/// refused. A `Select` or a `Form` field is a set: the instruction's value must
/// go somewhere, so a pattern naming no slot is refused.
[<RequireQualifiedAccess>]
type AffordanceSlotRule =
    | Forbidden
    | Required

/// The one slot token (§31.2). A pattern is literal text with at most one
/// `{value}`; any other brace is refused, so the pattern grammar stays closed.
[<Literal>]
let private AffordanceSlotToken = "{value}"

let private affordanceSlotCount (pattern: string) : int option =
    let stripped = pattern.Replace(AffordanceSlotToken, "")

    if stripped.Contains "{" || stripped.Contains "}" then
        None
    else
        Some((pattern.Length - stripped.Length) / AffordanceSlotToken.Length)

let private decodeAffordancePatterns
    (path: string)
    (fields: Map<string, Json>)
    (key: string)
    (slotsAllowed: int)
    (expected: string)
    : Result<string list, DecodeError> =
    match tryField fields key with
    | None -> Ok []
    | Some v ->
        requireArray (path + "." + key) v
        |> Result.bind (
            traverseIndexed (fun i el ->
                let at = sprintf "%s.%s[%d]" path key i

                requireString at el
                |> Result.bind (fun pattern ->
                    match affordanceSlotCount pattern with
                    | Some n when n = slotsAllowed && pattern.Trim() <> "" -> Ok pattern
                    | _ -> wrongType at expected))
        )

/// Phase 2517 — the `affordance` record on a field-bearing node (WIRE_FORMAT
/// §31). Every member is omit-at-default, so `{}` decodes to the empty
/// affordance. The slot rule is the carrying kind's (`AffordanceSlotRule`);
/// `readPatterns` are questions and never carry a slot.
let private decodeAffordance (slotRule: AffordanceSlotRule) (path: string) (j: Json) : Result<Affordance, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let patternsR =
            match slotRule with
            | AffordanceSlotRule.Required ->
                decodeAffordancePatterns path fields "patterns" 1 "a set pattern naming exactly one {value} slot"
            | AffordanceSlotRule.Forbidden ->
                decodeAffordancePatterns path fields "patterns" 0 "a click pattern naming no slot"

        let readPatternsR =
            decodeAffordancePatterns path fields "readPatterns" 0 "a read pattern naming no slot"

        let aliasesR =
            match tryField fields "aliases" with
            | None -> Ok []
            | Some v ->
                requireArray (path + ".aliases") v
                |> Result.bind (
                    traverseIndexed (fun i el ->
                        let at = sprintf "%s.aliases[%d]" path i

                        match requireObject at el with
                        | Error e -> Error e
                        | Ok alias ->
                            let aliasR =
                                requireField at alias "alias" "string alias"
                                |> Result.bind (requireString (at + ".alias"))

                            let valueR =
                                requireField at alias "value" "string option value"
                                |> Result.bind (requireString (at + ".value"))

                            match aliasR, valueR with
                            | Ok a, Ok v -> Ok({ Alias = a; Value = v }: AffordanceAlias)
                            | Error e, _
                            | _, Error e -> Error e)
                )

        let descriptionR =
            match tryField fields "description" with
            | None -> Ok None
            | Some v -> requireString (path + ".description") v |> Result.map Some

        let boolOf key =
            match tryField fields key with
            | None -> Ok false
            | Some v -> requireBool (path + "." + key) v

        match patternsR, readPatternsR, aliasesR, descriptionR, boolOf "clearable", boolOf "neverControllable" with
        | Ok patterns, Ok readPatterns, Ok aliases, Ok description, Ok clearable, Ok neverControllable ->
            Ok
                { Patterns = patterns
                  ReadPatterns = readPatterns
                  Aliases = aliases
                  Description = description
                  Clearable = clearable
                  NeverControllable = neverControllable }
        | Error e, _, _, _, _, _
        | _, Error e, _, _, _, _
        | _, _, Error e, _, _, _
        | _, _, _, Error e, _, _
        | _, _, _, _, Error e, _
        | _, _, _, _, _, Error e -> Error e

let private decodeOptionalAffordance
    (slotRule: AffordanceSlotRule)
    (path: string)
    (fields: Map<string, Json>)
    : Result<Affordance option, DecodeError> =
    match tryField fields "affordance" with
    | None -> Ok None
    | Some v -> decodeAffordance slotRule (path + ".affordance") v |> Result.map Some

/// Phase 1080 — one `srcSet` candidate. `width` is the intrinsic pixel width of
/// this rendition and must be a POSITIVE integer; zero and negative values are a
/// `WRONG_TYPE` at `<path>.width`, which is also what the published schema's
/// `minimum: 1` says, so the two expressions of the contract agree. The floor
/// lives here rather than in the type system for the same reason
/// `DefaultSort.column`'s does: there is no refined-integer type on the wire, so
/// a numeric bound is a decode rule or it is nothing.
///
/// Zero is refused as firmly as a negative, and deliberately: a `0w` descriptor
/// is not a small image, it is a candidate a browser can never select, so
/// admitting it would let the wire carry a rendition no host can use.
let private decodeSrcSetEntry (path: string) (j: Json) : Result<SrcSetEntry, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let srcR =
            requireField path fields "src" "srcSet entry Binding<string> src"
            |> Result.bind (decodeBindingString (path + ".src"))

        let widthR =
            match requireField path fields "width" "positive intrinsic pixel width" with
            | Error e -> Error e
            | Ok v ->
                match v with
                | JNumber n when n > 0.0 && n = floor n -> Ok(int n)
                | _ -> wrongType (path + ".width") "JSON number (positive integer pixel width)"

        match srcR, widthR with
        | Ok src, Ok width -> Ok { Src = src; Width = width }
        | Error e, _
        | _, Error e -> Error e

let private decodeImageSpec (path: string) (j: Json) : Result<ImageSpec, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let srcR =
            requireField path fields "src" "image Binding<string> Src"
            |> Result.bind (decodeBindingString (path + ".src"))

        let altR =
            requireField path fields "alt" "image alt TextSource"
            |> Result.bind (decodeTextSource (path + ".alt"))

        let variantR =
            fieldOrDefault fields "variant" ImageVariant.Default (decodeImageVariant (path + ".variant"))

        // Phase 1077 — the presentation slots, omitted-when-default (the
        // Phase 460 discipline). Absent restores today's behaviour exactly,
        // which is what keeps every pre-phase document decoding unchanged.
        let fitR =
            match tryField fields "fit" with
            | None -> Ok ImageFit.Natural
            | Some v -> decodeImageFit (path + ".fit") v

        let aspectR =
            match tryField fields "aspectRatio" with
            | None -> Ok ImageAspect.Natural
            | Some v -> decodeImageAspect (path + ".aspectRatio") v

        let loadingR =
            match tryField fields "loading" with
            | None -> Ok ImageLoading.Eager
            | Some v -> decodeImageLoading (path + ".loading") v

        // Phase 1078 — `caption` is optional CONTENT, so it is absent-means-
        // `None` (rule 4), not absent-means-a-default. The bare-string
        // TextSource shorthand applies to it exactly as it does to `alt`,
        // because `decodeTextSource` is the same function.
        let captionR =
            match tryField fields "caption" with
            | None -> Ok None
            | Some v -> decodeTextSource (path + ".caption") v |> Result.map Some

        // Phase 1080 — the MISSING-LIST-FIELD decode class, stated rather than
        // inferred. An absent `srcSet` is the EMPTY LIST, never a null and never
        // an error: an image with no alternate renditions and an image whose
        // list is empty are the same document, so the two spellings must decode
        // to the same value. A present-but-`null` is refused, because that is a
        // host emitting an absence it had a spelling for.
        let srcSetR =
            match tryField fields "srcSet" with
            | None -> Ok []
            | Some v ->
                match requireArray (path + ".srcSet") v with
                | Error e -> Error e
                | Ok xs ->
                    xs
                    |> traverseIndexed (fun i el -> decodeSrcSetEntry (sprintf "%s.srcSet[%d]" path i) el)

        // Phase 1079 — `expandable` is an ordinary omit-at-default bool, so an
        // absent key is `false` and the pre-phase document is unaffected. A
        // present non-boolean is a `WRONG_TYPE`, not a truthiness coercion:
        // `"expandable":"true"` is a host guessing, and a slot that guessed
        // back would let two conformant hosts disagree about whether a document
        // declares an affordance.
        let expandableR =
            match tryField fields "expandable" with
            | None -> Ok false
            | Some v -> requireBool (path + ".expandable") v

        match srcR, altR, variantR, fitR, aspectR, loadingR, srcSetR, expandableR, captionR with
        | Ok src, Ok alt, Ok variant, Ok fit, Ok aspect, Ok loading, Ok srcSet, Ok expandable, Ok caption ->
            Ok
                { Src = src
                  Alt = alt
                  Variant = variant
                  Fit = fit
                  AspectRatio = aspect
                  Loading = loading
                  SrcSet = srcSet
                  Expandable = expandable
                  Caption = caption }
        | Error e, _, _, _, _, _, _, _, _
        | _, Error e, _, _, _, _, _, _, _
        | _, _, Error e, _, _, _, _, _, _
        | _, _, _, Error e, _, _, _, _, _
        | _, _, _, _, Error e, _, _, _, _
        | _, _, _, _, _, Error e, _, _, _
        | _, _, _, _, _, _, Error e, _, _
        | _, _, _, _, _, _, _, Error e, _
        | _, _, _, _, _, _, _, _, Error e -> Error e

/// Phase 1110 — a `Media` timed-text track's kind. A BARE enum (§6): a plain
/// JSON string in a named field with no `$type` member, so an unrecognised case
/// reports at the field's own path with no suffix — the `ImageFit` position, not
/// the `MediaKind` one.
///
/// The set is closed at four. `"metadata"` is refused exactly as a name nobody
/// has proposed would be: its cues are rendered by no user agent, so admitting
/// it would let the wire state an intent no host can honour.
let private decodeTrackKind (path: string) (j: Json) : Result<TrackKind, DecodeError> =
    match j with
    | JString "Subtitles" -> Ok TrackKind.Subtitles
    | JString "Captions" -> Ok TrackKind.Captions
    | JString "Descriptions" -> Ok TrackKind.Descriptions
    | JString "Chapters" -> Ok TrackKind.Chapters
    | JString s -> unknownEnumCase path s "Subtitles | Captions | Descriptions | Chapters"
    | _ -> wrongType path "JSON string (TrackKind)"

/// Phase 1110 — one timed-text track. Four of its five slots are REQUIRED, which
/// makes this the strictest record on the wire, and the strictness is the point:
/// every one of them is a value a user agent needs before it can offer the track
/// at all.
///
/// `srcLang` in particular is required for EVERY kind, where HTML makes
/// `srclang` mandatory only on subtitles. A missing one is a `MISSING_FIELD`
/// here rather than a silently unlabelled menu entry downstream — the language
/// is what orders the menu, drives pronunciation, and lets a reader tell two
/// caption tracks apart.
///
/// `default` is the ordinary omit-at-false bool and a present non-boolean is a
/// `WRONG_TYPE` rather than a truthiness coercion — the `Image.expandable` and
/// `MediaKind.Video.autoplay` ruling, and it matters for the same reason: two
/// hosts disagreeing about which track opens is a difference a reader sees.
let private decodeTrackEntry (path: string) (j: Json) : Result<TrackEntry, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let defaultR =
            match tryField fields "default" with
            | None -> Ok false
            | Some v -> requireBool (path + ".default") v

        let kindR =
            requireField path fields "kind" "TrackKind (Subtitles | Captions | Descriptions | Chapters)"
            |> Result.bind (decodeTrackKind (path + ".kind"))

        let labelR =
            requireField path fields "label" "track menu label TextSource"
            |> Result.bind (decodeTextSource (path + ".label"))

        let srcR =
            requireField path fields "src" "track Binding<string> src"
            |> Result.bind (decodeBindingString (path + ".src"))

        let srcLangR =
            requireField path fields "srcLang" "BCP 47 language tag of the track"
            |> Result.bind (requireString (path + ".srcLang"))

        match defaultR, kindR, labelR, srcR, srcLangR with
        | Ok dflt, Ok kind, Ok label, Ok src, Ok srcLang ->
            Ok
                { Default = dflt
                  Kind = kind
                  Label = label
                  Src = src
                  SrcLang = srcLang }
        | Error e, _, _, _, _
        | _, Error e, _, _, _
        | _, _, Error e, _, _
        | _, _, _, Error e, _
        | _, _, _, _, Error e -> Error e

/// Phase 1076 — which media surface this is. A `$type`-DISCRIMINATED union, so
/// an unknown case reports at `<path>.$type` (the `Binding` / `TextSource`
/// position), not at the bare slot — the Phase 1073 distinction.
///
/// `Video`'s two slots take the two ordinary shapes and nothing more:
/// `autoplay` is omit-at-default, so absent is `false` and a present
/// non-boolean is a `WRONG_TYPE` rather than a truthiness coercion (the
/// `Image.expandable` ruling, and it matters more here — a host that read
/// `"autoplay":"false"` as true would start playing a video the document says
/// not to); `poster` is an ordinary optional binding.
///
/// `Audio` reads NO fields, and it does not refuse the extra ones either —
/// unknown-member tolerance is a decoder-wide posture, not this case's business.
/// What matters is that there is no autoplay slot to read: a document carrying
/// `{"$type":"Audio","autoplay":true}` decodes to an audio surface that does
/// not autoplay, because the value has nowhere to land.
let private decodeMediaKind (path: string) (j: Json) : Result<MediaKind, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        match requireDiscriminator path fields with
        | Error e -> Error e
        | Ok "Video" ->
            let autoplayR =
                match tryField fields "autoplay" with
                | None -> Ok false
                | Some v -> requireBool (path + ".autoplay") v

            let posterR =
                match tryField fields "poster" with
                | None -> Ok None
                | Some v -> decodeBindingString (path + ".poster") v |> Result.map Some

            match autoplayR, posterR with
            | Ok autoplay, Ok poster -> Ok(MediaKind.Video(autoplay, poster))
            | Error e, _
            | _, Error e -> Error e
        | Ok "Audio" -> Ok MediaKind.Audio
        | Ok other -> unknownDuCase path other "Video | Audio"

/// Phase 1076 — the media spec. `label` is REQUIRED, which is the a11y floor
/// expressed where it can actually be enforced: a `MISSING_FIELD` here is the
/// decode-side twin of FUARAN108 at the authoring end, and between them there
/// is no route by which an unnamed media element reaches a renderer.
///
/// `controls` is the estate's second omit-at-TRUE slot (`Toast.dismissable` was
/// the first), so an absent key is `true` — the accessible value — and the
/// document only spends a key to take the transport away.
let private decodeMediaSpec (path: string) (j: Json) : Result<MediaSpec, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let controlsR =
            match tryField fields "controls" with
            | None -> Ok true
            | Some v -> requireBool (path + ".controls") v

        let kindR =
            requireField path fields "kind" "MediaKind (Video | Audio)"
            |> Result.bind (decodeMediaKind (path + ".kind"))

        let labelR =
            requireField path fields "label" "media accessible label TextSource"
            |> Result.bind (decodeTextSource (path + ".label"))

        let loopR =
            match tryField fields "loop" with
            | None -> Ok false
            | Some v -> requireBool (path + ".loop") v

        let srcR =
            requireField path fields "src" "media Binding<string> Src"
            |> Result.bind (decodeBindingString (path + ".src"))

        // Phase 1110 — the missing-list-field decode class, the `Image.srcSet`
        // rule verbatim: an ABSENT `tracks` is the EMPTY LIST, never a null and
        // never an undefined, because an absent list and an empty one denote the
        // same document. A present non-array is a `WRONG_TYPE` at the slot.
        let tracksR =
            match tryField fields "tracks" with
            | None -> Ok []
            | Some v ->
                match requireArray (path + ".tracks") v with
                | Error e -> Error e
                | Ok items ->
                    items
                    |> traverseIndexed (fun i el -> decodeTrackEntry (sprintf "%s.tracks[%d]" path i) el)

        // `transcript` is an ordinary optional, NOT an omit-at-default: it is
        // content, so an absent transcript (the document offers none) and an
        // empty one (the document offers an empty transcript) are different
        // statements, and only an optional can tell them apart.
        let transcriptR =
            match tryField fields "transcript" with
            | None -> Ok None
            | Some v -> decodeTextSource (path + ".transcript") v |> Result.map Some

        match controlsR, kindR, labelR, loopR, srcR, tracksR, transcriptR with
        | Ok controls, Ok kind, Ok label, Ok loop, Ok src, Ok tracks, Ok transcript ->
            Ok
                { Controls = controls
                  Kind = kind
                  Label = label
                  Loop = loop
                  Src = src
                  Tracks = tracks
                  Transcript = transcript }
        | Error e, _, _, _, _, _, _
        | _, Error e, _, _, _, _, _
        | _, _, Error e, _, _, _, _
        | _, _, _, Error e, _, _, _
        | _, _, _, _, Error e, _, _
        | _, _, _, _, _, Error e, _
        | _, _, _, _, _, _, Error e -> Error e

/// Phase 1111 — one `Embed` sandbox relaxation. A BARE enum (§6), so an
/// unrecognised case reports at the ELEMENT's own path with no `$type` suffix
/// (`$.kind.permissions[0]`), the `TrackKind` position rather than the
/// `MediaKind` one.
///
/// The set is closed at four, and the refusal is doing real work here rather
/// than merely being consistent: a decoder that silently dropped an unrecognised
/// permission would turn a document asking for something this vocabulary has no
/// name for into a document asking for less, which reads as success. A decoder
/// that guessed would be worse. Refusing names the token and stops.
let private decodeEmbedPermission (path: string) (j: Json) : Result<EmbedPermission, DecodeError> =
    match j with
    | JString "AllowScripts" -> Ok EmbedPermission.AllowScripts
    | JString "AllowSameOrigin" -> Ok EmbedPermission.AllowSameOrigin
    | JString "AllowForms" -> Ok EmbedPermission.AllowForms
    | JString "AllowFullscreen" -> Ok EmbedPermission.AllowFullscreen
    | JString s -> unknownEnumCase path s "AllowScripts | AllowSameOrigin | AllowForms | AllowFullscreen"
    | _ -> wrongType path "JSON string (EmbedPermission)"

/// Phase 1111 — the embed spec. `title` is REQUIRED, which is the frame a11y
/// floor expressed where it can be enforced: a `MISSING_FIELD` here is the
/// decode-side twin of FUARAN115 at the authoring end, exactly as
/// `MediaSpec.label`'s is of FUARAN108.
///
/// `permissions` takes the `Image.srcSet` missing-list class — an ABSENT list is
/// the EMPTY list, never a null — and here that rule carries a second meaning
/// worth naming: the empty list is TOTAL DENIAL, so the document that says
/// nothing grants nothing. A present non-array is a `WRONG_TYPE` at the slot.
///
/// Nothing in this decoder inspects the `src` STRING. The `embed` egress class
/// is a RENDER-time obligation, as every §19-class rule is: a document naming an
/// `http` URL is a valid wire document that no conformant host will fetch.
let private decodeEmbedSpec (path: string) (j: Json) : Result<EmbedSpec, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let aspectR =
            match tryField fields "aspectRatio" with
            | None -> Ok ImageAspect.Natural
            | Some v -> decodeImageAspect (path + ".aspectRatio") v

        let permissionsR =
            match tryField fields "permissions" with
            | None -> Ok []
            | Some v ->
                match requireArray (path + ".permissions") v with
                | Error e -> Error e
                | Ok items ->
                    items
                    |> traverseIndexed (fun i el -> decodeEmbedPermission (sprintf "%s.permissions[%d]" path i) el)

        let srcR, srcDocR =
            match tryField fields "src", tryField fields "srcDoc" with
            | Some _, Some _ ->
                err
                    DecodeErrorCode.WRONG_TYPE
                    (path + ".srcDoc")
                    "Embed carries both 'src' and 'srcDoc' — exactly one is allowed"
                    (Some
                        "remove either 'src' or 'srcDoc'; external embeds use 'src', sandboxed inline-document embeds use 'srcDoc'"),
                Ok None
            | None, None ->
                missingField path "src" "either 'src' (embed Binding<string>) or 'srcDoc' (inline HTML string)", Ok None
            | Some sJ, None -> (decodeBindingString (path + ".src") sJ |> Result.map Some), Ok None
            | None, Some sdJ -> Ok None, (requireString (path + ".srcDoc") sdJ |> Result.map Some)

        let titleR =
            requireField path fields "title" "embed accessible title TextSource"
            |> Result.bind (decodeTextSource (path + ".title"))

        match aspectR, permissionsR, srcR, srcDocR, titleR with
        | Ok aspectRatio, Ok permissions, Ok src, Ok srcDoc, Ok title ->
            Ok
                { AspectRatio = aspectRatio
                  Permissions = permissions
                  Src = src
                  SrcDoc = srcDoc
                  Title = title }
        | Error e, _, _, _, _
        | _, Error e, _, _, _
        | _, _, Error e, _, _
        | _, _, _, Error e, _
        | _, _, _, _, Error e -> Error e

let private decodeToastSpec (path: string) (j: Json) : Result<ToastSpec, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let messageR =
            requireField path fields "message" "toast message TextSource"
            |> Result.bind (decodeTextSource (path + ".message"))

        // Phase 460 / D79 — retired `tone` validates and lowers onto `Node.Style`.
        let toneR =
            match tryField fields "tone" with
            | None -> Ok()
            | Some v -> decodeTone (path + ".tone") v |> Result.map ignore

        let openR =
            requireField path fields "open" "toast Binding<bool> Open"
            |> Result.bind (decodeBindingBool (path + ".open"))

        let dismissableR =
            match tryField fields "dismissable" with // 0.2.0 omitted-when-TRUE
            | None -> Ok true
            | Some v -> requireBool (path + ".dismissable") v

        match messageR, toneR, openR, dismissableR with
        | Ok message, Ok(), Ok openB, Ok dismissable ->
            Ok
                { Message = message
                  Open = openB
                  Dismissable = dismissable }
        | Error e, _, _, _
        | _, Error e, _, _
        | _, _, Error e, _
        | _, _, _, Error e -> Error e

let private decodeSparklineSpec (path: string) (j: Json) : Result<SparklineSpec, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        requireFieldAliased path fields "source" [ "data" ] "sparkline Binding<float seq>"
        |> Result.bind (decodeBindingFloatSeq (path + ".source"))
        |> Result.map (fun source -> { Source = source })

// Phase 1925 - the WIRE_FORMAT 21.9 `Skeleton.rows` bound is ONE function,
// because two writers fill the same slot: the decoder's spec reader
// (`skeletonRowsBound`, below) and `UpdateProp`'s coercion (`Coerce`). An apply
// that set `rows` without it built a tree no host decodes. It builds the
// refusal without registering it in the defect sink; each caller decides where
// the refusal goes.
let private skeletonRowsPastBound (path: string) (rows: int) : DecodeError option =
    if rows > Fuaran.UI.WireLimits.MaxSkeletonRows then
        Some
            { Code = DecodeErrorCode.toString DecodeErrorCode.LIMIT_EXCEEDED
              Path = path
              Message =
                sprintf
                    "skeleton rows %d exceeds the maximum of %d (WIRE_FORMAT 21.9)"
                    rows
                    Fuaran.UI.WireLimits.MaxSkeletonRows
              ExpectedShape = Some(sprintf "at most %d rows on one Skeleton" Fuaran.UI.WireLimits.MaxSkeletonRows) }
    else
        None

// Phase 821 — the standalone icon-only display kind.
let private decodeIconSize (path: string) (j: Json) : Result<IconSize, DecodeError> =
    match j with
    | JString "Small" -> Ok IconSize.Small
    | JString "Medium" -> Ok IconSize.Medium
    | JString "Large" -> Ok IconSize.Large
    | JString s -> unknownEnumCase path s "Small | Medium | Large"
    | _ -> wrongType path "JSON string (IconSize)"

let private decodeProgressSpec (path: string) (j: Json) : Result<ProgressSpec, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let fractionR =
            requireField path fields "fraction" "Binding<float> fraction"
            |> Result.bind (decodeBindingFloat (path + ".fraction"))

        let indeterminateR =
            // 0.2.0 — omitted-when-false on both boundaries.
            match tryField fields "indeterminate" with
            | None -> Ok false
            | Some v -> requireBool (path + ".indeterminate") v

        // Phase 460 / D79 — retired `tone` validates and lowers onto `Node.Style`.
        let toneR =
            match tryField fields "tone" with
            | None -> Ok()
            | Some v -> decodeTone (path + ".tone") v |> Result.map ignore

        let labelR =
            match tryField fields "label" with
            | None -> Ok None
            | Some v -> decodeTextSource (path + ".label") v |> Result.map Some

        let caveatR =
            match tryField fields "caveat" with
            | None -> Ok None
            | Some v -> decodeTextSource (path + ".caveat") v |> Result.map Some

        match fractionR, indeterminateR, toneR, labelR, caveatR with
        | Ok fraction, Ok indeterminate, Ok(), Ok label, Ok caveat ->
            Ok
                { Fraction = fraction
                  Label = label
                  Caveat = caveat
                  Indeterminate = indeterminate }
        | Error e, _, _, _, _
        | _, Error e, _, _, _
        | _, _, Error e, _, _
        | _, _, _, Error e, _
        | _, _, _, _, Error e -> Error e

// ─── Drawing (Phase 524) ────────────────────────────────────────────────────

let private emptyDrawStyle: DrawStyle = Fuaran.UI.Defaults.drawStyle

let private decodeDrawPoint (path: string) (j: Json) : Result<DrawPoint, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let xR =
            requireField path fields "x" "DrawPoint x float"
            |> Result.bind (requireFloat (path + ".x"))

        let yR =
            requireField path fields "y" "DrawPoint y float"
            |> Result.bind (requireFloat (path + ".y"))

        match xR, yR with
        | Ok x, Ok y -> Ok { X = x; Y = y }
        | Error e, _
        | _, Error e -> Error e

let private decodeViewBox (path: string) (j: Json) : Result<ViewBox, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let minXR =
            requireField path fields "minX" "ViewBox minX float"
            |> Result.bind (requireFloat (path + ".minX"))

        let minYR =
            requireField path fields "minY" "ViewBox minY float"
            |> Result.bind (requireFloat (path + ".minY"))

        let widthR =
            requireField path fields "width" "ViewBox width float"
            |> Result.bind (requireFloat (path + ".width"))

        let heightR =
            requireField path fields "height" "ViewBox height float"
            |> Result.bind (requireFloat (path + ".height"))

        match minXR, minYR, widthR, heightR with
        | Ok minX, Ok minY, Ok width, Ok height ->
            Ok
                { MinX = minX
                  MinY = minY
                  Width = width
                  Height = height }
        | Error e, _, _, _
        | _, Error e, _, _
        | _, _, Error e, _
        | _, _, _, Error e -> Error e

let private decodeTextAnchor (path: string) (j: Json) : Result<TextAnchor, DecodeError> =
    match requireString path j with
    | Error e -> Error e
    | Ok "Start" -> Ok TextAnchor.Start
    | Ok "Middle" -> Ok TextAnchor.Middle
    | Ok "End" -> Ok TextAnchor.End
    | Ok s -> unknownEnumCase path s "Start | Middle | End"

let private decodeDrawStyle (path: string) (j: Json) : Result<DrawStyle, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let fillR =
            match tryField fields "fill" with
            | None -> Ok None
            | Some v -> decodeBindingString (path + ".fill") v |> Result.map Some

        let strokeR =
            match tryField fields "stroke" with
            | None -> Ok None
            | Some v -> decodeBindingString (path + ".stroke") v |> Result.map Some

        let strokeWidthR =
            match tryField fields "strokeWidth" with
            | None -> Ok None
            | Some v -> decodeBindingFloat (path + ".strokeWidth") v |> Result.map Some

        let opacityR =
            match tryField fields "opacity" with
            | None -> Ok None
            | Some v -> decodeBindingFloat (path + ".opacity") v |> Result.map Some

        // Text-only fields (Phase 528.1) — all optional.
        let textAnchorR =
            match tryField fields "textAnchor" with
            | None -> Ok None
            | Some v -> decodeTextAnchor (path + ".textAnchor") v |> Result.map Some

        let fontSizeR =
            match tryField fields "fontSize" with
            | None -> Ok None
            | Some v -> requireFloat (path + ".fontSize") v |> Result.map Some

        let emphasisR =
            match tryField fields "emphasis" with
            | None -> Ok None
            | Some v -> decodeEmphasis (path + ".emphasis") v |> Result.map Some

        let fontFamilyR =
            match tryField fields "fontFamily" with
            | None -> Ok None
            | Some v -> requireString (path + ".fontFamily") v |> Result.map Some

        // Phase 642 — keyed mark identity; optional.
        let markIdR =
            match tryField fields "markId" with
            | None -> Ok None
            | Some v -> requireString (path + ".markId") v |> Result.map Some

        // Phase 3126 (D90) — the drawn fact's identity, and the stroke's dash.
        // A list of any numbers decodes; which lists are a dash is the
        // validator's (FUARAN211), and a host draws any other list solid.
        let factIdR =
            match tryField fields "factId" with
            | None -> Ok None
            | Some v -> requireString (path + ".factId") v |> Result.map Some

        let strokeDashR =
            match tryField fields "strokeDash" with
            | None -> Ok None
            | Some v ->
                requireArray (path + ".strokeDash") v
                |> Result.bind (traverseIndexed (fun i -> requireFloat (sprintf "%s.strokeDash[%d]" path i)))
                |> Result.map Some

        // Phase 877 — `Label` text rotation in degrees; optional, no default
        // (absent = upright), so every pre-877 drawing decodes byte-unchanged.
        let rotationR =
            match tryField fields "rotation" with
            | None -> Ok None
            | Some v -> requireFloat (path + ".rotation") v |> Result.map Some

        // Phase 883 — the hover readout, a `TextSource` like `DrawingSpec.Title`;
        // optional, no default (absent = untipped), so every pre-883 drawing
        // decodes byte-unchanged and keeps its self-closing shape elements.
        let tipR =
            match tryField fields "tip" with
            | None -> Ok None
            | Some v -> decodeTextSource (path + ".tip") v |> Result.map Some

        match
            fillR,
            strokeR,
            strokeWidthR,
            opacityR,
            textAnchorR,
            fontSizeR,
            emphasisR,
            fontFamilyR,
            markIdR,
            rotationR,
            tipR,
            factIdR,
            strokeDashR
        with
        | Ok fill,
          Ok stroke,
          Ok strokeWidth,
          Ok opacity,
          Ok textAnchor,
          Ok fontSize,
          Ok emphasis,
          Ok fontFamily,
          Ok markId,
          Ok rotation,
          Ok tip,
          Ok factId,
          Ok strokeDash ->
            Ok
                { Fill = fill
                  Stroke = stroke
                  StrokeWidth = strokeWidth
                  Opacity = opacity
                  TextAnchor = textAnchor
                  FontSize = fontSize
                  Emphasis = emphasis
                  FontFamily = fontFamily
                  MarkId = markId
                  FactId = factId
                  Rotation = rotation
                  StrokeDash = strokeDash
                  Tip = tip }
        | Error e, _, _, _, _, _, _, _, _, _, _, _, _
        | _, Error e, _, _, _, _, _, _, _, _, _, _, _
        | _, _, Error e, _, _, _, _, _, _, _, _, _, _
        | _, _, _, Error e, _, _, _, _, _, _, _, _, _
        | _, _, _, _, Error e, _, _, _, _, _, _, _, _
        | _, _, _, _, _, Error e, _, _, _, _, _, _, _
        | _, _, _, _, _, _, Error e, _, _, _, _, _, _
        | _, _, _, _, _, _, _, Error e, _, _, _, _, _
        | _, _, _, _, _, _, _, _, Error e, _, _, _, _
        | _, _, _, _, _, _, _, _, _, Error e, _, _, _
        | _, _, _, _, _, _, _, _, _, _, Error e, _, _
        | _, _, _, _, _, _, _, _, _, _, _, Error e, _
        | _, _, _, _, _, _, _, _, _, _, _, _, Error e -> Error e

let private decodeCurveCommand (path: string) (j: Json) : Result<CurveCommand, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        match requireDiscriminator path fields with
        | Error e -> Error e
        | Ok disc ->
            let pointField key =
                requireField path fields key ("DrawPoint " + key)
                |> Result.bind (decodeDrawPoint (path + "." + key))

            match disc with
            | "MoveTo" -> pointField "to" |> Result.map CurveCommand.MoveTo
            | "LineTo" -> pointField "to" |> Result.map CurveCommand.LineTo
            | "CubicTo" ->
                match pointField "control1", pointField "control2", pointField "to" with
                | Ok c1, Ok c2, Ok e -> Ok(CurveCommand.CubicTo(c1, c2, e))
                | Error e, _, _
                | _, Error e, _
                | _, _, Error e -> Error e
            | "QuadraticTo" ->
                match pointField "control", pointField "to" with
                | Ok ctrl, Ok e -> Ok(CurveCommand.QuadraticTo(ctrl, e))
                | Error e, _
                | _, Error e -> Error e
            | "Close" -> Ok CurveCommand.Close
            // Default-deny (WIRE_FORMAT §11 / Phase 524): an unrecognised curve
            // command is a typed defect, not a pass-through.
            | s -> unknownDuCase path s "MoveTo | LineTo | CubicTo | QuadraticTo | Close"

let rec private decodeShapeAt (depth: int) (path: string) (j: Json) : Result<Shape, DecodeError> =
    if depth > Fuaran.UI.WireLimits.MaxDepth then
        err
            DecodeErrorCode.LIMIT_EXCEEDED
            path
            (sprintf
                "shape group nesting depth %d exceeds the wire limit MaxDepth = %d"
                depth
                Fuaran.UI.WireLimits.MaxDepth)
            (Some(sprintf "shapes nesting Group nodes no more than %d levels deep" Fuaran.UI.WireLimits.MaxDepth))
    else
        match requireObject path j with
        | Error e -> Error e
        | Ok fields ->
            match requireDiscriminator path fields with
            | Error e -> Error e
            | Ok disc ->
                let floatField key =
                    requireField path fields key ("Shape " + key + " float")
                    |> Result.bind (requireFloat (path + "." + key))

                let styleR =
                    match tryField fields "style" with
                    | None -> Ok emptyDrawStyle
                    | Some v -> decodeDrawStyle (path + ".style") v

                let pointArray key =
                    requireField path fields key ("Shape " + key + " DrawPoint array")
                    |> Result.bind (requireArray (path + "." + key))
                    |> Result.bind (
                        traverseIndexed (fun i item -> decodeDrawPoint (sprintf "%s.%s[%d]" path key i) item)
                    )

                match disc with
                | "Group" ->
                    let childrenR =
                        requireField path fields "children" "Shape children array"
                        |> Result.bind (requireArray (path + ".children"))
                        |> Result.bind (
                            traverseIndexed (fun i item ->
                                decodeShapeAt (depth + 1) (sprintf "%s.children[%d]" path i) item)
                        )

                    match childrenR, styleR with
                    | Ok children, Ok style -> Ok(Shape.Group(children, style))
                    | Error e, _
                    | _, Error e -> Error e
                | "Rectangle" ->
                    let cornerRadiusR =
                        match tryField fields "cornerRadius" with
                        | None -> Ok None
                        | Some v -> requireFloat (path + ".cornerRadius") v |> Result.map Some

                    match
                        floatField "x", floatField "y", floatField "width", floatField "height", cornerRadiusR, styleR
                    with
                    | Ok x, Ok y, Ok w, Ok h, Ok cornerRadius, Ok style ->
                        Ok(Shape.Rectangle(x, y, w, h, cornerRadius, style))
                    | Error e, _, _, _, _, _
                    | _, Error e, _, _, _, _
                    | _, _, Error e, _, _, _
                    | _, _, _, Error e, _, _
                    | _, _, _, _, Error e, _
                    | _, _, _, _, _, Error e -> Error e
                | "Line" ->
                    match floatField "x1", floatField "y1", floatField "x2", floatField "y2", styleR with
                    | Ok x1, Ok y1, Ok x2, Ok y2, Ok style -> Ok(Shape.Line(x1, y1, x2, y2, style))
                    | Error e, _, _, _, _
                    | _, Error e, _, _, _
                    | _, _, Error e, _, _
                    | _, _, _, Error e, _
                    | _, _, _, _, Error e -> Error e
                | "Polyline" ->
                    match pointArray "points", styleR with
                    | Ok points, Ok style -> Ok(Shape.Polyline(points, style))
                    | Error e, _
                    | _, Error e -> Error e
                | "Polygon" ->
                    match pointArray "points", styleR with
                    | Ok points, Ok style -> Ok(Shape.Polygon(points, style))
                    | Error e, _
                    | _, Error e -> Error e
                | "Curve" ->
                    let commandsR =
                        requireField path fields "commands" "Shape Curve commands array"
                        |> Result.bind (requireArray (path + ".commands"))
                        |> Result.bind (
                            traverseIndexed (fun i item -> decodeCurveCommand (sprintf "%s.commands[%d]" path i) item)
                        )

                    match commandsR, styleR with
                    | Ok commands, Ok style -> Ok(Shape.Curve(commands, style))
                    | Error e, _
                    | _, Error e -> Error e
                | "Circle" ->
                    match floatField "cx", floatField "cy", floatField "r", styleR with
                    | Ok cx, Ok cy, Ok r, Ok style -> Ok(Shape.Circle(cx, cy, r, style))
                    | Error e, _, _, _
                    | _, Error e, _, _
                    | _, _, Error e, _
                    | _, _, _, Error e -> Error e
                | "Ellipse" ->
                    match floatField "cx", floatField "cy", floatField "rx", floatField "ry", styleR with
                    | Ok cx, Ok cy, Ok rx, Ok ry, Ok style -> Ok(Shape.Ellipse(cx, cy, rx, ry, style))
                    | Error e, _, _, _, _
                    | _, Error e, _, _, _
                    | _, _, Error e, _, _
                    | _, _, _, Error e, _
                    | _, _, _, _, Error e -> Error e
                | "Label" ->
                    let textR =
                        requireField path fields "text" "Shape Label text TextSource"
                        |> Result.bind (decodeTextSource (path + ".text"))

                    match floatField "x", floatField "y", textR, styleR with
                    | Ok x, Ok y, Ok text, Ok style -> Ok(Shape.Label(x, y, text, style))
                    | Error e, _, _, _
                    | _, Error e, _, _
                    | _, _, Error e, _
                    | _, _, _, Error e -> Error e
                // Default-deny (WIRE_FORMAT §11 / Phase 524 typed-surface guard): an
                // unrecognised shape is a typed defect, not a pass-through.
                | s ->
                    unknownDuCase
                        path
                        s
                        "Group | Rectangle | Line | Polyline | Polygon | Curve | Circle | Ellipse | Label"

let private decodeShape (path: string) (j: Json) : Result<Shape, DecodeError> = decodeShapeAt 1 path j

let private decodeDrawingAxisBinding (isZoom: bool) (path: string) (j: Json) : Result<DrawingAxisBinding, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let stateKeyR =
            requireField path fields "stateKey" "DrawingAxisBinding stateKey string"
            |> Result.bind (requireString (path + ".stateKey"))
            |> Result.bind (fun key ->
                if String.IsNullOrWhiteSpace key then
                    wrongType (path + ".stateKey") "a non-empty stateKey string"
                elif Fuaran.UI.StateKeyPolicy.isHostReserved key then
                    wrongType (path + ".stateKey") "a stateKey outside the host-reserved 'host.' prefix"
                else
                    Ok key)

        let optFinite (name: string) : Result<float option, DecodeError> =
            match tryField fields name with
            | None -> Ok None
            | Some v ->
                match requireFloat (path + "." + name) v with
                | Error e -> Error e
                | Ok f when Double.IsNaN f || Double.IsInfinity f ->
                    wrongType
                        (path + "." + name)
                        "a finite JSON number (NaN and Infinity are not valid manipulation parameters)"
                | Ok f -> Ok(Some f)

        let initialR = optFinite "initial"
        let minR = optFinite "min"
        let maxR = optFinite "max"

        let sensitivityR =
            optFinite "sensitivity"
            |> Result.bind (function
                | Some s when s = 0.0 -> wrongType (path + ".sensitivity") "a finite non-zero sensitivity factor"
                | ok -> Ok ok)

        let stepR =
            optFinite "step"
            |> Result.bind (function
                | Some st when st <= 0.0 -> wrongType (path + ".step") "a finite strictly-positive step (> 0)"
                | ok -> Ok ok)

        match stateKeyR, initialR, minR, maxR, sensitivityR, stepR with
        | Ok stateKey, Ok initial, Ok minVal, Ok maxVal, Ok sensitivity, Ok step ->
            let boundsCheck =
                if isZoom then
                    match minVal, maxVal with
                    | Some lo, _ when lo <= 0.0 -> wrongType (path + ".min") "a strictly-positive zoom minimum (> 0)"
                    | _, Some hi when hi <= 0.0 -> wrongType (path + ".max") "a strictly-positive zoom maximum (> 0)"
                    | _ ->
                        let effMin = minVal |> Option.defaultValue 0.25
                        let effMax = maxVal |> Option.defaultValue 4.0

                        if effMin > effMax then
                            wrongType
                                path
                                (sprintf
                                    "ordered effective zoom bounds (min <= max; defaults are [0.25, 4.0], got [%g, %g])"
                                    effMin
                                    effMax)
                        else
                            match initial with
                            | Some init when init < effMin || init > effMax ->
                                wrongType
                                    (path + ".initial")
                                    (sprintf "a zoom initial value inside effective bounds [%g, %g]" effMin effMax)
                            | _ -> Ok()
                else
                    match minVal, maxVal with
                    | Some lo, Some hi when lo > hi ->
                        wrongType path (sprintf "ordered bounds (min <= max; got [%g, %g])" lo hi)
                    | _ ->
                        match initial with
                        | Some init ->
                            let belowMin = minVal |> Option.exists (fun lo -> init < lo)
                            let aboveMax = maxVal |> Option.exists (fun hi -> init > hi)

                            if belowMin || aboveMax then
                                wrongType (path + ".initial") "an initial value within declared [min, max] bounds"
                            else
                                Ok()
                        | None -> Ok()

            boundsCheck
            |> Result.map (fun () ->
                { Initial = initial
                  Max = maxVal
                  Min = minVal
                  Sensitivity = sensitivity
                  StateKey = stateKey
                  Step = step })
        | Error e, _, _, _, _, _
        | _, Error e, _, _, _, _
        | _, _, Error e, _, _, _
        | _, _, _, Error e, _, _
        | _, _, _, _, Error e, _
        | _, _, _, _, _, Error e -> Error e

let private decodeDrawingManipulation (path: string) (j: Json) : Result<DrawingManipulation, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let optAxis (name: string) (isZoom: bool) : Result<DrawingAxisBinding option, DecodeError> =
            match tryField fields name with
            | None -> Ok None
            | Some v -> decodeDrawingAxisBinding isZoom (path + "." + name) v |> Result.map Some

        let xR = optAxis "x" false
        let yR = optAxis "y" false
        let panXR = optAxis "panX" false
        let panYR = optAxis "panY" false
        let zoomR = optAxis "zoom" true

        let resetR =
            match tryField fields "reset" with
            | None -> Ok false
            | Some v -> requireBool (path + ".reset") v

        match xR, yR, panXR, panYR, zoomR, resetR with
        | Ok x, Ok y, Ok panX, Ok panY, Ok zoom, Ok reset ->
            let declared =
                [ "x", x; "y", y; "panX", panX; "panY", panY; "zoom", zoom ]
                |> List.choose (fun (name, opt) -> opt |> Option.map (fun b -> name, b))

            if List.isEmpty declared then
                wrongType
                    path
                    "at least one manipulation channel ('x', 'y', 'panX', 'panY', or 'zoom') — an empty manipulation object is rejected"
            else
                let seen = System.Collections.Generic.Dictionary<string, string>()

                let duplicate =
                    declared
                    |> List.tryPick (fun (name, b) ->
                        match seen.TryGetValue b.StateKey with
                        | true, first -> Some(b.StateKey, first, name)
                        | false, _ ->
                            seen[b.StateKey] <- name
                            None)

                match duplicate with
                | Some(key, first, second) ->
                    wrongType
                        (path + "." + second + ".stateKey")
                        (sprintf
                            "a unique stateKey across manipulation channels ('%s' is already bound by '%s')"
                            key
                            first)
                | None ->
                    Ok
                        { PanX = panX
                          PanY = panY
                          Reset = reset
                          X = x
                          Y = y
                          Zoom = zoom }
        | Error e, _, _, _, _, _
        | _, Error e, _, _, _, _
        | _, _, Error e, _, _, _
        | _, _, _, Error e, _, _
        | _, _, _, _, Error e, _
        | _, _, _, _, _, Error e -> Error e

let private decodeRangePairFinite (path: string) (j: Json) : Result<RangePair, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let reqFinite (name: string) : Result<float, DecodeError> =
            requireField path fields name (sprintf "RangePair %s number" name)
            |> Result.bind (requireFloat (path + "." + name))
            |> Result.bind (fun f ->
                if Double.IsNaN f || Double.IsInfinity f then
                    wrongType (path + "." + name) "a finite JSON number (NaN and Infinity are not valid handle bounds)"
                else
                    Ok f)

        match reqFinite "min", reqFinite "max" with
        | Ok minVal, Ok maxVal ->
            if minVal > maxVal then
                wrongType path (sprintf "ordered bounds (min <= max, got [%g, %g])" minVal maxVal)
            else
                Ok { Min = minVal; Max = maxVal }
        | Error e, _
        | _, Error e -> Error e

/// A required member that is a finite JSON number.
let private requireFinite
    (path: string)
    (fields: Map<string, Json>)
    (name: string)
    (what: string)
    : Result<float, DecodeError> =
    requireField path fields name what
    |> Result.bind (requireFloat (path + "." + name))
    |> Result.bind (fun f ->
        if Double.IsNaN f || Double.IsInfinity f then
            wrongType (path + "." + name) (sprintf "a finite JSON number (%s)" what)
        else
            Ok f)

/// Phase 3129 (D94) — a handle axis's scale: its shape, and numbers a place can be read
/// from. Whether it can be turned back into a value is the validator's (FUARAN216).
let private decodeDrawingScale (path: string) (j: Json) : Result<DrawingScale, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let number name = requireFinite path fields name

        let kindR =
            requireField path fields "kind" "drawing scale kind (a DrawingScaleKind)"
            |> Result.bind (fun v ->
                let path = path + ".kind"

                match requireObject path v with
                | Error e -> Error e
                | Ok fields ->
                    match requireDiscriminator path fields with
                    | Error e -> Error e
                    | Ok "Linear" -> Ok DrawingScaleKind.Linear
                    | Ok "Log10" -> Ok DrawingScaleKind.Log10
                    | Ok "SymLog" ->
                        requireFinite path fields "linearThreshold" "symmetric-log threshold"
                        |> Result.map DrawingScaleKind.SymLog
                    | Ok "Day" -> Ok DrawingScaleKind.Day
                    | Ok "Instant" ->
                        fieldOrDefault fields "zoned" false (requireBool (path + ".zoned"))
                        |> Result.map DrawingScaleKind.Instant
                    | Ok other -> unknownDuCase path other "Linear | Log10 | SymLog | Day | Instant")

        match
            kindR,
            number "placeFrom" "where valueFrom stands",
            number "placeTo" "where valueTo stands",
            number "valueFrom" "the value at placeFrom",
            number "valueTo" "the value at placeTo"
        with
        | Ok kind, Ok placeFrom, Ok placeTo, Ok valueFrom, Ok valueTo ->
            Ok
                { Kind = kind
                  PlaceFrom = placeFrom
                  PlaceTo = placeTo
                  ValueFrom = valueFrom
                  ValueTo = valueTo }
        | Error e, _, _, _, _
        | _, Error e, _, _, _
        | _, _, Error e, _, _
        | _, _, _, Error e, _
        | _, _, _, _, Error e -> Error e

let private decodeDrawingHandle (path: string) (j: Json) : Result<DrawingHandle, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let idR =
            requireField path fields "id" "DrawingHandle id string"
            |> Result.bind (requireString (path + ".id"))
            |> Result.bind (fun s ->
                if String.IsNullOrWhiteSpace s then
                    wrongType (path + ".id") "a non-empty handle id string"
                else
                    Ok s)

        let labelR =
            requireField path fields "label" "DrawingHandle label TextSource"
            |> Result.bind (decodeTextSource (path + ".label"))

        let optStateKey (name: string) : Result<string option, DecodeError> =
            match tryField fields name with
            | None -> Ok None
            | Some v ->
                requireString (path + "." + name) v
                |> Result.bind (fun key ->
                    if String.IsNullOrWhiteSpace key then
                        wrongType (path + "." + name) "a non-empty stateKey string"
                    elif Fuaran.UI.StateKeyPolicy.isHostReserved key then
                        wrongType (path + "." + name) "a stateKey outside the host-reserved 'host.' prefix"
                    else
                        Ok(Some key))

        let optFinite (name: string) : Result<float option, DecodeError> =
            match tryField fields name with
            | None -> Ok None
            | Some v ->
                match requireFloat (path + "." + name) v with
                | Error e -> Error e
                | Ok f when Double.IsNaN f || Double.IsInfinity f ->
                    wrongType
                        (path + "." + name)
                        "a finite JSON number (NaN and Infinity are not valid handle parameters)"
                | Ok f -> Ok(Some f)

        let optPosFinite (name: string) : Result<float option, DecodeError> =
            optFinite name
            |> Result.bind (function
                | Some v when v <= 0.0 ->
                    wrongType (path + "." + name) (sprintf "a finite strictly-positive %s (> 0)" name)
                | ok -> Ok ok)

        let optRangePair (name: string) : Result<RangePair option, DecodeError> =
            match tryField fields name with
            | None -> Ok None
            | Some v -> decodeRangePairFinite (path + "." + name) v |> Result.map Some

        let xStateKeyR = optStateKey "xStateKey"
        let yStateKeyR = optStateKey "yStateKey"
        let xR = optFinite "x"
        let yR = optFinite "y"
        let xBoundsR = optRangePair "xBounds"
        let yBoundsR = optRangePair "yBounds"
        let stepR = optPosFinite "step"
        let hitRadiusR = optPosFinite "hitRadius"

        let optScale (name: string) : Result<DrawingScale option, DecodeError> =
            match tryField fields name with
            | None -> Ok None
            | Some v -> decodeDrawingScale (path + "." + name) v |> Result.map Some

        let scalesR =
            match optScale "xScale", optScale "yScale" with
            | Ok x, Ok y -> Ok(x, y)
            | Error e, _
            | _, Error e -> Error e

        match idR, labelR, xStateKeyR, yStateKeyR, xR, yR, xBoundsR, yBoundsR, stepR, hitRadiusR, scalesR with
        | Ok id,
          Ok label,
          Ok xStateKey,
          Ok yStateKey,
          Ok x,
          Ok y,
          Ok xBounds,
          Ok yBounds,
          Ok step,
          Ok hitRadius,
          Ok(xScale, yScale) ->
            if xStateKey.IsNone && yStateKey.IsNone then
                wrongType path "at least one bound axis ('xStateKey' or 'yStateKey')"
            else
                match xStateKey, yStateKey with
                | Some xk, Some yk when xk = yk ->
                    wrongType
                        (path + ".yStateKey")
                        (sprintf "a unique stateKey ('%s' is already bound by 'xStateKey')" yk)
                | _ ->
                    match x, xBounds with
                    | Some xv, Some xb when xv < xb.Min || xv > xb.Max ->
                        wrongType (path + ".x") (sprintf "x (%g) within xBounds [%g, %g]" xv xb.Min xb.Max)
                    | _ ->
                        match y, yBounds with
                        | Some yv, Some yb when yv < yb.Min || yv > yb.Max ->
                            wrongType (path + ".y") (sprintf "y (%g) within yBounds [%g, %g]" yv yb.Min yb.Max)
                        | _ ->
                            Ok
                                { HitRadius = hitRadius
                                  Id = id
                                  Label = label
                                  Step = step
                                  X = x
                                  XBounds = xBounds
                                  XScale = xScale
                                  XStateKey = xStateKey
                                  Y = y
                                  YBounds = yBounds
                                  YScale = yScale
                                  YStateKey = yStateKey }
        | Error e, _, _, _, _, _, _, _, _, _, _
        | _, Error e, _, _, _, _, _, _, _, _, _
        | _, _, Error e, _, _, _, _, _, _, _, _
        | _, _, _, Error e, _, _, _, _, _, _, _
        | _, _, _, _, Error e, _, _, _, _, _, _
        | _, _, _, _, _, Error e, _, _, _, _, _
        | _, _, _, _, _, _, Error e, _, _, _, _
        | _, _, _, _, _, _, _, Error e, _, _, _
        | _, _, _, _, _, _, _, _, Error e, _, _
        | _, _, _, _, _, _, _, _, _, Error e, _
        | _, _, _, _, _, _, _, _, _, _, Error e -> Error e

let private decodeDrawingHandles (path: string) (j: Json) : Result<DrawingHandle list, DecodeError> =
    match requireArray path j with
    | Error e -> Error e
    | Ok items ->
        if items.Length > Fuaran.UI.Defaults.maxDrawingHandles then
            wrongType
                path
                (sprintf "at most %d drawing handles (got %d)" Fuaran.UI.Defaults.maxDrawingHandles items.Length)
        else
            traverseIndexed (fun i item -> decodeDrawingHandle (sprintf "%s[%d]" path i) item) items
            |> Result.bind (fun handles ->
                let seenIds = System.Collections.Generic.Dictionary<string, int>()
                let seenKeys = System.Collections.Generic.Dictionary<string, string>()

                let rec check (idx: int) (rest: DrawingHandle list) : Result<DrawingHandle list, DecodeError> =
                    match rest with
                    | [] -> Ok handles
                    | h :: tl ->
                        match seenIds.TryGetValue h.Id with
                        | true, firstIdx ->
                            wrongType
                                (sprintf "%s[%d].id" path idx)
                                (sprintf "a unique handle id ('%s' is already declared at handles[%d])" h.Id firstIdx)
                        | false, _ ->
                            seenIds[h.Id] <- idx

                            let checkKey (axisField: string) (keyOpt: string option) : Result<unit, DecodeError> =
                                match keyOpt with
                                | None -> Ok()
                                | Some k ->
                                    match seenKeys.TryGetValue k with
                                    | true, firstOwner ->
                                        wrongType
                                            (sprintf "%s[%d].%s" path idx axisField)
                                            (sprintf
                                                "a unique stateKey across handles ('%s' is already bound by '%s')"
                                                k
                                                firstOwner)
                                    | false, _ ->
                                        seenKeys[k] <- sprintf "handles[%d].%s" idx axisField
                                        Ok()

                            match checkKey "xStateKey" h.XStateKey with
                            | Error e -> Error e
                            | Ok() ->
                                match checkKey "yStateKey" h.YStateKey with
                                | Error e -> Error e
                                | Ok() -> check (idx + 1) tl

                check 0 handles)

let private decodeDrawingSpec (path: string) (j: Json) : Result<DrawingSpec, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let viewBoxR =
            requireField path fields "viewBox" "Drawing ViewBox"
            |> Result.bind (decodeViewBox (path + ".viewBox"))

        let shapesR =
            requireField path fields "shapes" "Drawing shapes array"
            |> Result.bind (requireArray (path + ".shapes"))
            |> Result.bind (traverseIndexed (fun i item -> decodeShape (sprintf "%s.shapes[%d]" path i) item))

        // `style` is required (idl.json, no default): an empty style is
        // written `{}`, and an absent one is MISSING_FIELD (Phase 2961).
        let styleR =
            requireField path fields "style" "Drawing DrawStyle object"
            |> Result.bind (decodeDrawStyle (path + ".style"))

        let titleR =
            match tryField fields "title" with
            | None -> Ok None
            | Some v -> decodeTextSource (path + ".title") v |> Result.map Some

        let descriptionR =
            match tryField fields "description" with
            | None -> Ok None
            | Some v -> decodeTextSource (path + ".description") v |> Result.map Some

        let manipulationR =
            match tryField fields "manipulation" with
            | None -> Ok None
            | Some v -> decodeDrawingManipulation (path + ".manipulation") v |> Result.map Some

        let handlesR =
            match tryField fields "handles" with
            | None -> Ok []
            | Some v -> decodeDrawingHandles (path + ".handles") v

        match viewBoxR, shapesR, styleR, titleR, descriptionR, manipulationR, handlesR with
        | Ok viewBox, Ok shapes, Ok style, Ok title, Ok description, Ok manipulation, Ok handles ->
            let crossSlotError =
                match manipulation with
                | None -> None
                | Some m ->
                    let manipKeys =
                        [ "manipulation.x", m.X
                          "manipulation.y", m.Y
                          "manipulation.panX", m.PanX
                          "manipulation.panY", m.PanY
                          "manipulation.zoom", m.Zoom ]
                        |> List.choose (fun (owner, opt) -> opt |> Option.map (fun b -> b.StateKey, owner))
                        |> Map.ofList

                    handles
                    |> List.indexed
                    |> List.tryPick (fun (idx, h) ->
                        let tryAxis (axisField: string) (keyOpt: string option) =
                            keyOpt
                            |> Option.bind (fun k ->
                                Map.tryFind k manipKeys |> Option.map (fun owner -> idx, axisField, k, owner))

                        match tryAxis "xStateKey" h.XStateKey with
                        | Some hit -> Some hit
                        | None -> tryAxis "yStateKey" h.YStateKey)

            match crossSlotError with
            | Some(idx, axisField, key, owner) ->
                wrongType
                    (sprintf "%s.handles[%d].%s" path idx axisField)
                    (sprintf
                        "a unique stateKey across manipulation and handles ('%s' is already bound by '%s')"
                        key
                        owner)
            | None ->
                Ok
                    { ViewBox = viewBox
                      Shapes = shapes
                      Style = style
                      Title = title
                      Description = description
                      Handles = handles
                      Manipulation = manipulation }
        | Error e, _, _, _, _, _, _
        | _, Error e, _, _, _, _, _
        | _, _, Error e, _, _, _, _
        | _, _, _, Error e, _, _, _
        | _, _, _, _, Error e, _, _
        | _, _, _, _, _, Error e, _
        | _, _, _, _, _, _, Error e -> Error e

// ─── The policy record over the generated collecting decoders (Phase 2639) ──
//
// This decoder is becoming a POLICY over the IDL-generated collecting decoders
// (`Fuaran.UI.Generated.CollectingDecoders`, Core D175 / D230): the structure —
// which members a spec has, which are required, which default, in what order a
// list is walked — is the vocabulary's, emitted from `idl.json`; what stays
// here is what the vocabulary cannot say — the sentences, the lenient readings
// (the §3.6 static unwrap, the enumeration aliases, the integral float at an
// integer slot), the relational and limit checks. It moves one family of kind
// specs at a time, each landing deleting the hand structure it replaces, gated
// by the parity harness (`tests/decoder-parity/`), which holds every verdict of
// this decoder to the one the hand decoder gave before the first family moved.
//
// Three things make a generated decode answer exactly what the hand one did:
//
//  1. The record's fields at the leaves are THIS decoder's readers. A scalar,
//     an enumeration or a `TextSource` is read by the reader the hand structure
//     called, so its sentence, its aliases and its leniency are unchanged.
//  2. A refusal a reader makes travels through the generated walk as a Core
//     `DecodeError` CARRYING this decoder's error (`Bridge.carry`), and the
//     walk prefixes its path on the way out; `Bridge.decodeAt` turns it back at
//     the call site, at the call site's path, into this decoder's `DecodeError`
//     — constructed there, so the §29 defect sink collects it exactly once. A
//     refusal the generated STRUCTURE makes (a member that should be an array)
//     is spelled the way the hand structure spelled it.
//  3. `Json` has `null` and `JVal` does not (Core D230.3). A member null rides
//     the walk as a sentinel value no document can spell, and every reader
//     lowers it back to `JNull` before reading — so a null is answered by the
//     reader at its position, as the hand structure answered it. A required
//     member that is absent is answered by `Absent`, from the table of what the
//     hand structure said each one expected.

module private Bridge =
    /// The value a `null` rides the generated walk as. Compared by reference: a
    /// document's own `{"\u0000null":true}` is a different instance.
    let nullSentinel: JVal = JVal.JObj [ "\u0000null", JVal.JBool true ]

    let isNullSentinel (j: JVal) : bool =
        LanguagePrimitives.PhysicalEquality j nullSentinel

    /// This decoder's value, for the generated walk. Every number rides as a
    /// float — the generated structure reads none itself (each is read by this
    /// decoder's own reader, below), so nothing is lost on the way back.
    let rec toJVal (j: Json) : JVal =
        match j with
        | Json.JNull -> nullSentinel
        | Json.JBool b -> JVal.JBool b
        | Json.JNumber n -> JVal.JFloat n
        | Json.JString s -> JVal.JStr s
        | Json.JArray xs -> JVal.JArr(xs |> List.map toJVal)
        | Json.JObject m -> JVal.JObj(m |> Map.toList |> List.map (fun (k, v) -> k, toJVal v))

    /// The value back, for one of this decoder's readers.
    let rec toJson (j: JVal) : Json =
        if isNullSentinel j then
            Json.JNull
        else
            match j with
            | JVal.JBool b -> Json.JBool b
            | JVal.JInt i -> Json.JNumber(float i)
            | JVal.JFloat f -> Json.JNumber f
            | JVal.JStr s -> Json.JString s
            | JVal.JArr xs -> Json.JArray(xs |> List.map toJson)
            | JVal.JObj fs -> Json.JObject(fs |> List.map (fun (k, v) -> k, toJson v) |> Map.ofList)

    [<Literal>]
    let private Mark = "\u0000"

    /// One of this decoder's errors, carried through the generated walk. Its
    /// path is relative to the value the reader was handed; the walk adds the
    /// steps above it.
    let carry (e: DecodeError) : Fuaran.Core.DecodeError =
        { Code = Fuaran.Core.DecodeCode.SchemaFault
          Path = []
          Expected =
            String.concat
                Mark
                [ ""
                  e.Code
                  e.Path
                  (match e.ExpectedShape with
                   | Some s -> "+" + s
                   | None -> "-") ]
          Message = e.Message }

    /// Run one of this decoder's readers inside the generated walk: every error
    /// it constructs is collected (not into the document's defect sink, whose
    /// paths it does not know yet) and carried out.
    let run (read: unit -> Result<'T, DecodeError>) : Result<'T, Fuaran.Core.DecodeError list> =
        let outer = DefectSink.Current
        let local = ResizeArray<DecodeError>()
        DefectSink.Current <- local

        let r =
            try
                read ()
            finally
                DefectSink.Current <- outer

        match r with
        | Ok v -> Ok v
        | Error e when local.Count = 0 -> Error [ carry e ]
        | Error _ -> Error [ for e in local -> carry e ]

    /// A reader of this decoder as a field of the record.
    let field
        (read: string -> Json -> Result<'T, DecodeError>)
        : Fuaran.UI.Generated.CollectingDecoders -> JVal -> Result<'T, Fuaran.Core.DecodeError list> =
        fun _ j -> run (fun () -> read "" (toJson j))

    /// A required member's absence, as the hand structure reported it.
    let missing (name: string) (expected: string) : Fuaran.Core.DecodeError =
        carry
            { Code = DecodeErrorCode.toString DecodeErrorCode.MISSING_FIELD
              Path = ""
              Message = sprintf "missing required field '%s'" name
              ExpectedShape = Some expected }

    let private suffix (path: Fuaran.Core.PathSegment list) : string =
        path
        |> List.map (function
            | Fuaran.Core.PathSegment.Key k -> "." + k
            | Fuaran.Core.PathSegment.Index i -> "[" + string i + "]")
        |> String.concat ""

    /// A generated refusal, or a carried one, as this decoder's error at `path`.
    let private settle (path: string) (e: Fuaran.Core.DecodeError) : DecodeError =
        let at = path + suffix e.Path

        match e.Expected.Split([| Mark |], StringSplitOptions.None) with
        | [| ""; code; rel; shape |] ->
            { Code = code
              Path = at + rel
              Message = e.Message
              ExpectedShape =
                if shape.StartsWith "+" then
                    Some(shape.Substring 1)
                else
                    None }
        | _ ->
            // The generated structure's own refusal: the only one it can make at a
            // member a reader of this decoder does not read is a container of
            // the wrong kind, spelled as the hand structure spelled it.
            let expected =
                match e.Expected with
                | "object" -> "JSON object"
                | "array" -> "JSON array"
                | other -> other

            { Code = DecodeErrorCode.toString DecodeErrorCode.WRONG_TYPE
              Path = at
              Message = "expected " + expected
              ExpectedShape = Some expected }

    /// Decode `j` at `path` through a generated collecting decoder, answering as
    /// this decoder answers: the first error, every error into the defect sink.
    let decodeAt
        (path: string)
        (decode: JVal -> Result<'T, Fuaran.Core.DecodeError list>)
        (j: Json)
        : Result<'T, DecodeError> =
        match decode (toJVal j) with
        | Ok v -> Ok v
        | Error es ->
            let landed = es |> List.map (settle path)
            let sink = DefectSink.Current

            if not (obj.ReferenceEquals(sink, null)) then
                sink.AddRange landed

            Error(List.head landed)

    /// A record position the generated structure reads. A member `null` rides
    /// the walk as an object (the sentinel), so it is refused here as the hand
    /// structure's `requireObject` refused it, before the walk reads it as one.
    let record
        (decode: Fuaran.UI.Generated.CollectingDecoders -> JVal -> Result<'T, Fuaran.Core.DecodeError list>)
        : Fuaran.UI.Generated.CollectingDecoders -> JVal -> Result<'T, Fuaran.Core.DecodeError list> =
        fun ov j ->
            if isNullSentinel j then
                Error
                    [ carry
                          { Code = DecodeErrorCode.toString DecodeErrorCode.WRONG_TYPE
                            Path = ""
                            Message = "expected JSON object"
                            ExpectedShape = Some "JSON object" } ]
            else
                decode ov j

    /// A list position the generated structure reads, read as its own `cList` reads one: every
    /// item is read, and each item's refusals are carried under its index (Phase 2967).
    let list
        (item: JVal -> Result<'T, Fuaran.Core.DecodeError list>)
        (j: JVal)
        : Result<'T list, Fuaran.Core.DecodeError list> =
        match j with
        | JVal.JArr xs ->
            let results =
                xs
                |> List.mapi (fun i x ->
                    item x
                    |> Result.mapError (
                        List.map (fun e ->
                            { e with
                                Path = Fuaran.Core.PathSegment.Index i :: e.Path })
                    ))

            match
                results
                |> List.collect (function
                    | Error es -> es
                    | Ok _ -> [])
            with
            | [] ->
                Ok(
                    results
                    |> List.choose (function
                        | Ok v -> Some v
                        | Error _ -> None)
                )
            | errors -> Error errors
        | _ -> run (fun () -> wrongType "" "JSON array")

/// What each required member of a moved spec expected, in the words the hand
/// structure used — keyed by the holder's F# name and the member's key. The
/// generated structure knows the member is required; only this decoder knows
/// how its absence is said.
let private requiredMembers: Map<string * string, string> =
    Map.ofList
        [ ("HeadingSpec", "level"), "heading level integer"
          ("HeadingSpec", "text"), "heading TextSource"
          ("MathSpec", "source"), "math LaTeX source string"
          ("MathSpec", "display"), "MathDisplay"
          ("IconSpec", "icon"), "icon name string"
          ("CodeBlockSpec", "code"), "code-block code string"
          ("CodeBlockSpec", "language"), "code-block language string"
          ("BadgeSpec", "label"), "badge label TextSource"
          ("CalloutSpec", "body"), "callout body TextSource"
          ("ListSpec", "items"), "list items array"
          ("SkeletonSpec", "rows"), "skeleton row count integer"
          ("FactSpec", "label"), "fact TextSource label"
          ("FactSpec", "value"), "fact TextSource value"
          ("MarkdownSpec", "text"), "markdown TextSource"
          // Phase 2536 — the tag `Text` also names the text-input form field, read
          // in a Form's `fields[]` (WIRE_FORMAT 11.4); a node-position `Text` with no
          // `text` is most often that input written outside its Form.
          ("TextSpec", "text"),
          "text TextSource (a Text node is running text; a text input is the Text form field, which belongs in a Form's fields[])"
          ("MarkdownCitation", "name"), "citation name"
          ("MarkdownCitation", "reference"), "citation reference"
          ("TreeSpec", "items"), "tree items array"
          ("TreeItem", "id"), "tree item id string"
          ("TreeItem", "label"), "tree item label TextSource"
          ("CustomSpec", "moduleId"), "Custom moduleId string"
          ("CustomSpec", "componentId"), "Custom componentId string"
          ("CustomSpec", "props"), "Custom props JSON object"
          ("ContentHash", "algorithm"), "ContentHash algorithm string"
          ("ContentHash", "hash"), "ContentHash hash hex string"
          ("ContentHash", "strictness"), "ContentHash strictness 'StrictReplay' | 'AdvisoryWarning' | 'Enforced'" ]

/// The lenient field-name aliases of a moved spec's members (decode-only, see
/// `requireFieldAliased`): read when the canonical member is absent, the
/// canonical name winning when both are present.
let private memberAliases: Map<string * string, string list> =
    Map.ofList [ ("CalloutSpec", "heading"), [ "title" ] ]

// Phase 1666 — `Skeleton.rows` is bounded by WIRE_FORMAT §21.9.
//
// The integer reader decides FIRST, so §7.1's slot rule is untouched: a
// fractional, non-finite or out-of-32-bit value is still a `WRONG_TYPE` and
// never a limit breach. The bound then refuses a value the slot CAN hold but the
// format will not carry the work of — the renderer emits one placeholder row per
// count, so `{"rows":100000000}` names 10^8 rendered rows in a handful of bytes.
// The two codes answer different questions and the ORDER is what keeps them
// apart.
//
// Upper bound only, deliberately: a negative count is an authoring defect, not a
// resource breach, and `PreEmitValidate`'s `SkeletonRowsOutOfRange` (FUARAN152)
// is where it belongs.
let private skeletonRowsBound (spec: SkeletonSpec) : Result<SkeletonSpec, Fuaran.Core.DecodeError list> =
    match skeletonRowsPastBound ".rows" spec.Rows with
    | Some e -> Error [ Bridge.carry e ]
    | None -> Ok spec

// Phase 2659 — the Binding-free display specs that carry a rule of their own
// (2639 finding 4): each is a HOLDER-level override that hands the generated
// structure the reader the member needs, or checks what the structure cannot.

/// Phase 2591 — a citation's name is a `cite:<name>` token (WIRE_FORMAT.md §3.6.32).
let private markdownCitation =
    Bridge.record (fun ov j ->
        Fuaran.UI.Generated.collectingDecoders.MarkdownCitation ov j
        |> Result.bind (fun c ->
            Bridge.run (fun () ->
                if isCitationName c.Name then
                    Ok c
                else
                    wrongType ".name" "a citation name of letters, digits, '-' and '_'")))

let private isCitationsStep (e: Fuaran.Core.DecodeError) : bool =
    match e.Path with
    | Fuaran.Core.PathSegment.Key "citations" :: _ -> true
    | _ -> false

/// `Markdown.citations`' two list rules, at the list's path `at` below the value the walk was
/// handed: a present list is non-empty, and its names are unique. The Markdown decoder and an
/// `UpdateProp` at `Citations` (Phase 2967) read both.
let private emptyCitations (at: string) =
    Bridge.run (fun () -> wrongType at "a non-empty citation list, or no member at all")

let private uniqueCitationNames (at: string) (citations: MarkdownCitation list) =
    let names = citations |> List.map (fun c -> c.Name)

    match names |> List.countBy id |> List.tryFind (fun (_, n) -> n > 1) with
    | Some(name, _) ->
        let i = names |> List.findIndexBack ((=) name)

        Bridge.run (fun () ->
            wrongType (sprintf "%s[%d].name" at i) "a citation name no other citation in this list uses")
    | None -> Ok citations

/// `Markdown.citations`: present, the list is non-empty and its names are
/// unique; a defect in it is answered before `text` is read, as the hand
/// structure answered it.
let private markdownSpec (ov: Fuaran.UI.Generated.CollectingDecoders) (j: JVal) =
    let citations =
        match j with
        | JVal.JObj fs -> fs |> List.tryFind (fun (k, _) -> k = "citations") |> Option.map snd
        | _ -> None

    match citations with
    | Some(JVal.JArr []) -> emptyCitations ".citations"
    | _ ->
        match Fuaran.UI.Generated.collectingDecoders.MarkdownSpec ov j with
        | Error es when List.exists isCitationsStep es -> Error(List.filter isCitationsStep es)
        | Error es -> Error es
        | Ok spec -> uniqueCitationNames ".citations" spec.Citations |> Result.map (fun _ -> spec)

/// Phase 1120 — one `Tree` row at item depth `depth`. Item nesting consumes no
/// NODE depth (a whole hierarchy lives inside one node), so it is bounded on its
/// own axis, on the way down, before the recursion it exists to refuse — the
/// `TreeOp.Batch` lesson of `WIRE_FORMAT.md` §21.5. The figure is `MaxDepth`,
/// reused rather than minted, on that section's `Batch` precedent. The root row
/// list starts the count at 1, as the node walk counts its root.
let rec private treeItemAt
    (depth: int)
    : Fuaran.UI.Generated.CollectingDecoders -> JVal -> Result<TreeItem, Fuaran.Core.DecodeError list> =
    fun ov j ->
        if depth > Fuaran.UI.WireLimits.MaxDepth then
            Error
                [ Bridge.carry
                      { Code = DecodeErrorCode.toString DecodeErrorCode.LIMIT_EXCEEDED
                        Path = ""
                        Message =
                          sprintf
                              "tree item nesting depth %d exceeds the wire limit MaxDepth = %d"
                              depth
                              Fuaran.UI.WireLimits.MaxDepth
                        ExpectedShape =
                          Some(sprintf "a tree nesting items no more than %d levels deep" Fuaran.UI.WireLimits.MaxDepth) } ]
        else
            Bridge.record
                (fun ov j ->
                    Fuaran.UI.Generated.collectingDecoders.TreeItem
                        { ov with
                            TreeItem = treeItemAt (depth + 1) }
                        j)
                ov
                j

/// `Tree.onSelect` is the closure sentinel on `Tabs`' shape: ANY present value
/// reconstructs a no-op `Some` that re-encodes to the sentinel, an absent one
/// decodes `None`. The holder reads it by presence and hands the rest to the walk.
let private treeSpec (ov: Fuaran.UI.Generated.CollectingDecoders) (j: JVal) =
    let onSelect, rest =
        match j with
        | JVal.JObj fs ->
            List.exists (fun (k, _) -> k = "onSelect") fs, JVal.JObj(fs |> List.filter (fun (k, _) -> k <> "onSelect"))
        | _ -> false, j

    Fuaran.UI.Generated.collectingDecoders.TreeSpec { ov with TreeItem = treeItemAt 1 } rest
    |> Result.map (fun spec ->
        if onSelect then
            { spec with
                OnSelect = Some(fun (_: string) -> Action.Chain []) }
        else
            spec)

let private decodeHashStrictness (path: string) (j: Json) : Result<HashStrictness, DecodeError> =
    requireString path j
    |> Result.bind (fun s ->
        match s with
        | "StrictReplay" -> Ok HashStrictness.StrictReplay
        | "AdvisoryWarning" -> Ok HashStrictness.AdvisoryWarning
        | "Enforced" -> Ok HashStrictness.Enforced
        | other -> unknownEnumCase path other "StrictReplay | AdvisoryWarning | Enforced")

/// `Custom.props` is verbatim JSON, which the generated structure reads past the
/// record (no field reaches it) and so cannot be handed a `null`: the holder
/// reads it with this decoder's own reader (`decodeJValMap`) and hands the walk
/// an empty object in its place. Its defects land in declaration order, after
/// `moduleId` and `componentId`. An absent or empty `exposedNodeIds` is `None`,
/// omitted on the wire.
let private customSpec (ov: Fuaran.UI.Generated.CollectingDecoders) (j: JVal) =
    let props, rest =
        match j with
        | JVal.JObj fs when List.exists (fun (k, _) -> k = "props") fs ->
            fs |> List.tryPick (fun (k, v) -> if k = "props" then Some v else None),
            JVal.JObj(fs |> List.map (fun (k, v) -> if k = "props" then k, JVal.JObj [] else k, v))
        | _ -> None, j

    let propsR =
        match props with
        | Some v -> Bridge.run (fun () -> decodeJValMap ".props" (Bridge.toJson v))
        | None -> Ok Map.empty

    match Fuaran.UI.Generated.collectingDecoders.CustomSpec ov rest, propsR with
    | Ok spec, Ok props ->
        Ok
            { spec with
                Props = props
                ExposedNodeIds =
                    match spec.ExposedNodeIds with
                    | Some [] -> None
                    | ids -> ids }
    | spec, props ->
        let errors =
            function
            | Ok _ -> []
            | Error es -> es

        let before, after =
            errors spec
            |> List.partition (fun e ->
                match e.Path with
                | Fuaran.Core.PathSegment.Key("moduleId" | "componentId") :: _ -> true
                | _ -> false)

        Error(before @ errors props @ after)

/// This decoder's policy, as the generated record with its readers in place.
/// Every field a moved spec reaches is overridden by the reader the hand
/// structure called there; a field no moved spec reaches keeps its generated
/// value, which nothing reads.
let private policy: Fuaran.UI.Generated.CollectingDecoders =
    { Fuaran.UI.Generated.collectingDecoders with
        String = Bridge.field requireString
        Int = Bridge.field requireInt
        Float = Bridge.field requireFloat
        Bool = Bridge.field requireBool
        TextSource = Bridge.field decodeTextSource
        MathDisplay = Bridge.field decodeMathDisplay
        IconSize = Bridge.field decodeIconSize
        ToneVariant = Bridge.field decodeTone
        CustomSpec = customSpec
        ContentHash = Bridge.record Fuaran.UI.Generated.collectingDecoders.ContentHash
        HashStrictness = Bridge.field decodeHashStrictness
        MarkdownSpec = markdownSpec
        MarkdownCitation = markdownCitation
        TreeSpec = treeSpec
        SkeletonSpec =
            fun ov j ->
                Fuaran.UI.Generated.collectingDecoders.SkeletonSpec ov j
                |> Result.bind skeletonRowsBound
        Absent =
            fun _ holder name j ->
                let alias =
                    match memberAliases.TryFind(holder, name), j with
                    | Some aliases, JVal.JObj fields ->
                        aliases
                        |> List.tryPick (fun a -> fields |> List.tryFind (fun (k, _) -> k = a) |> Option.map snd)
                    | _ -> None

                match alias, requiredMembers.TryFind(holder, name) with
                | Some v, _ -> Ok(Some v)
                | None, Some expected -> Error [ Bridge.missing name expected ]
                | None, None -> Ok None }

let private decodeDisplayKind (path: string) (j: Json) : Result<NodeKind<obj>, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        match requireDiscriminator path fields with
        | Error e -> Error e
        | Ok disc ->
            // Flat wire (WIRE_FORMAT §3.2): spec fields are hoisted directly
            // into the kind object, so the spec decoders read from `j` at
            // `path` (the extra `$type` key is ignored — decoders tolerate
            // unknown fields per rule 2).
            let specPath = path

            let getSpec () = Ok j

            let optLegacy path dec key =
                match tryField fields key with
                | None -> Ok()
                | Some v -> dec (path + "." + key) v |> Result.map ignore

            match disc with
            | "Heading" ->
                let specR =
                    Bridge.decodeAt specPath (Fuaran.UI.Generated.decodeHeadingSpecAllWith policy) j

                let variantR = optLegacy specPath decodeHeadingVariant "variant"

                match specR, variantR with
                | Ok spec, Ok() -> Ok(NodeKind.Heading spec)
                | Error e, _
                | _, Error e -> Error e
            | "Markdown" ->
                Bridge.decodeAt specPath (Fuaran.UI.Generated.decodeMarkdownSpecAllWith policy) j
                |> Result.map NodeKind.Markdown
            | "Text" ->
                Bridge.decodeAt specPath (Fuaran.UI.Generated.decodeTextSpecAllWith policy) j
                |> Result.map NodeKind.Text
            | "Metric" ->
                getSpec ()
                |> Result.bind (decodeMetricSpec specPath)
                |> Result.map NodeKind.Metric
            | "Badge" ->
                let specR =
                    Bridge.decodeAt specPath (Fuaran.UI.Generated.decodeBadgeSpecAllWith policy) j

                let variantR = optLegacy specPath decodeBadgeVariant "variant"

                match specR, variantR with
                | Ok spec, Ok() -> Ok(NodeKind.Badge spec)
                | Error e, _
                | _, Error e -> Error e
            | "Sparkline" ->
                getSpec ()
                |> Result.bind (decodeSparklineSpec specPath)
                |> Result.map NodeKind.Sparkline
            | "Callout" ->
                let specR =
                    Bridge.decodeAt specPath (Fuaran.UI.Generated.decodeCalloutSpecAllWith policy) j

                let toneR = optLegacy specPath decodeTone "tone"

                match specR, toneR with
                | Ok spec, Ok() -> Ok(NodeKind.Callout spec)
                | Error e, _
                | _, Error e -> Error e
            | "Progress" ->
                getSpec ()
                |> Result.bind (decodeProgressSpec specPath)
                |> Result.map NodeKind.Progress
            | "Skeleton" ->
                Bridge.decodeAt specPath (Fuaran.UI.Generated.decodeSkeletonSpecAllWith policy) j
                |> Result.map NodeKind.Skeleton
            | "Icon" ->
                let specR =
                    Bridge.decodeAt specPath (Fuaran.UI.Generated.decodeIconSpecAllWith policy) j

                let toneR = optLegacy specPath decodeTone "tone"

                match specR, toneR with
                | Ok spec, Ok() -> Ok(NodeKind.Icon spec)
                | Error e, _
                | _, Error e -> Error e
            | "LabelValueRow" ->
                getSpec ()
                |> Result.bind (decodeLabelValueRowSpec specPath)
                |> Result.map NodeKind.LabelValueRow
            | "Fact" ->
                let specR =
                    Bridge.decodeAt specPath (Fuaran.UI.Generated.decodeFactSpecAllWith policy) j

                let toneR = optLegacy specPath decodeTone "tone"
                let emphasisR = optLegacy specPath decodeEmphasisFlag "emphasis"

                match specR, toneR, emphasisR with
                | Ok spec, Ok(), Ok() -> Ok(NodeKind.Fact spec)
                | Error e, _, _
                | _, Error e, _
                | _, _, Error e -> Error e
            | "Link" -> getSpec () |> Result.bind (decodeLinkSpec specPath) |> Result.map NodeKind.Link
            | "Image" ->
                getSpec ()
                |> Result.bind (decodeImageSpec specPath)
                |> Result.map NodeKind.Image
            | "Media" ->
                getSpec ()
                |> Result.bind (decodeMediaSpec specPath)
                |> Result.map NodeKind.Media
            | "Embed" ->
                getSpec ()
                |> Result.bind (decodeEmbedSpec specPath)
                |> Result.map NodeKind.Embed
            | "Tree" ->
                Bridge.decodeAt specPath (Fuaran.UI.Generated.decodeTreeSpecAllWith policy) j
                |> Result.map NodeKind.Tree
            | "List" ->
                Bridge.decodeAt specPath (Fuaran.UI.Generated.decodeListSpecAllWith policy) j
                |> Result.map NodeKind.List
            | "Toast" ->
                getSpec ()
                |> Result.bind (decodeToastSpec specPath)
                |> Result.map NodeKind.Toast
            | "CodeBlock" ->
                Bridge.decodeAt specPath (Fuaran.UI.Generated.decodeCodeBlockSpecAllWith policy) j
                |> Result.map NodeKind.CodeBlock
            | "Math" ->
                Bridge.decodeAt specPath (Fuaran.UI.Generated.decodeMathSpecAllWith policy) j
                |> Result.map NodeKind.Math
            | "Drawing" ->
                getSpec ()
                |> Result.bind (decodeDrawingSpec specPath)
                |> Result.map NodeKind.Drawing
            | "Divider" ->
                Bridge.decodeAt specPath (Fuaran.UI.Generated.decodeDividerSpecAllWith policy) j
                |> Result.map NodeKind.Divider
            | s -> unknownDuCase path s (String.concat " | " displayNodeKinds)

// ─── Input ───────────────────────────────────────────────────────────────

/// Phase 596 — the auto-bind context for a control's ABSENT `value` slot.
/// One rule across the whole control vocabulary: every control may omit
/// `value`; a filter chip auto-binds `$filters.<name>` and a form field
/// auto-binds `$state.<field id>` (with the slot's typed placeholder from
/// `Defaults.ControlValueDefaults` as the State default). `NoAutoBind` (an
/// erased/unknown context) keeps `value` required — MISSING_FIELD.
type internal ControlAutoBind =
    | NoAutoBind
    | FilterChip of name: string
    | FormFieldId of id: string

/// Phase 1811 — the `variant` of a `DateTime` / `DateTimeRange` field, read
/// through the §16 `Time` / `TimeRange` alias rule. Under the canonical tag
/// (or the pre-rename alias) `variant` is required as it always was. Under the
/// time-alias tag the alias SUPPLIES `Time` when the member is absent, and an
/// explicit member beside it must agree — a `$type` of `Time` carrying
/// `variant: "Date"` is refused as ambiguous rather than resolved to either,
/// the same posture the 0.28.0 column-member aliases take.
let private decodeTemporalVariant
    (tag: string)
    (timeAlias: string)
    (path: string)
    (fields: Map<string, Json>)
    : Result<DateTimeVariant, DecodeError> =
    if tag = timeAlias then
        match tryField fields "variant" with
        | None -> Ok DateTimeVariant.Time
        | Some vj ->
            match decodeDateTimeVariant (path + ".variant") vj with
            | Ok DateTimeVariant.Time -> Ok DateTimeVariant.Time
            | Ok _ ->
                wrongType
                    (path + ".variant")
                    ("the variant Time, or no variant at all — a $type of "
                     + timeAlias
                     + " already fixes the variant to Time, and a different one beside it is ambiguous")
            | Error e -> Error e
    else
        requireField path fields "variant" "DateTimeVariant"
        |> Result.bind (decodeDateTimeVariant (path + ".variant"))

let private decodeFormFieldKind
    (autoBind: ControlAutoBind)
    (path: string)
    (j: Json)
    : Result<FormFieldKind<'Msg>, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        // Handlers are optional (Phase 426, the Phase 423 filter-chip
        // mechanics generalised): a present `"<closure>"` decodes to the inert
        // placeholder (`Some (fun _ -> Chain [])` — a decoded F# closure never
        // dispatches, same dead behaviour as before); an absent field decodes
        // to `None`, the shape that arms the renderer's write-back default.
        let inline handlerOpt (name: string) : ('v -> Action<'Msg>) option =
            match tryField fields name with
            | Some _ -> Some(fun _ -> Action.Chain [])
            | None -> None

        // Value slot: present ⇒ typed decode; absent ⇒ `None` in an auto-bind
        // context (Phase 596) — else MISSING_FIELD.
        //
        // Phase 694: absence stays STRUCTURAL. Decode no longer synthesises the
        // auto-binding into the tree — `None` IS the canonical decoded shape
        // (matching the generated decoder), and the renderers substitute the
        // exact synthesised binding at render time (the stage-3 mirror). An
        // EXPLICIT value decodes as written — the §16 collapse to the omitted
        // canonical form happens at encode time (`Introspect.canonicalForm`,
        // where the retired hand encoder used to perform it), keeping the hand
        // and generated decoders tree-convergent. `autoBind` still gates
        // required-vs-optional: a NoAutoBind (erased/unknown) context keeps the
        // pre-596 contract.
        let valueOr
            (dec: string -> Json -> Result<Binding<'v>, DecodeError>)
            (_autoDefault: 'v option)
            (expected: string)
            : Result<Binding<'v> option, DecodeError> =
            match tryField fields "value" with
            | Some v -> dec (path + ".value") v |> Result.map Some
            | None ->
                match autoBind with
                | FilterChip _
                | FormFieldId _ -> Ok None
                | NoAutoBind -> missingField path "value" expected

        match requireDiscriminator path fields with
        | Error e -> Error e
        | Ok "Text" ->
            valueOr decodeBindingString (Some Fuaran.UI.Defaults.ControlValueDefaults.text) "Binding<string> value"
            |> Result.map (fun value ->
                FormFieldKind.Text((value |> Option.map FieldValue.ofText), handlerOpt "onChange"))
        | Ok "Number" ->
            valueOr decodeBindingFloat (Some Fuaran.UI.Defaults.ControlValueDefaults.number) "Binding<float> value"
            |> Result.map (fun value ->
                FormFieldKind.Number((value |> Option.map FieldValue.ofNumber), handlerOpt "onChange"))
        | Ok "Checkbox" ->
            valueOr decodeBindingBool (Some Fuaran.UI.Defaults.ControlValueDefaults.checkbox) "Binding<bool> value"
            |> Result.map (fun value ->
                FormFieldKind.Checkbox((value |> Option.map FieldValue.ofBool), handlerOpt "onChange"))
        // Phase 766 — same payload as Checkbox; the DIFFERENCE is presentation
        // and the a11y contract (role="switch"), not the data.
        | Ok "Toggle" ->
            valueOr decodeBindingBool (Some Fuaran.UI.Defaults.ControlValueDefaults.checkbox) "Binding<bool> value"
            |> Result.map (fun value ->
                FormFieldKind.Toggle((value |> Option.map FieldValue.ofBool), handlerOpt "onChange"))
        | Ok "Choice" ->
            let optionsR =
                requireField path fields "options" "Binding<SelectOption list>"
                |> Result.bind (decodeBindingSelectOptions (path + ".options"))

            let valueR =
                // The choice value is `Binding<string>` since the swap ("no
                // selection" is the absent Static payload); the auto-bind
                // synthesis is a default-less State (choice = None).
                valueOr decodeBindingChoiceValue Fuaran.UI.Defaults.ControlValueDefaults.choice "Binding<string> value"

            match optionsR, valueR with
            | Ok options, Ok value ->
                Ok(FormFieldKind.Choice(options, (value |> Option.map FieldValue.ofText), handlerOpt "onChange"))
            | Error e, _
            | _, Error e -> Error e
        | Ok "Combobox" ->
            // Phase 1113 — the typeahead / autocomplete control. Wire shape is
            // `Choice`'s (same option source, same value slot, same handler
            // contract) plus `allowFreeText`, which OMITS at `false` — so the
            // shortest document is the constrained one and admitting off-list
            // values is what an emitter has to ask for.
            let optionsR =
                requireField path fields "options" "Binding<SelectOption list>"
                |> Result.bind (decodeBindingSelectOptions (path + ".options"))

            let valueR =
                // The combobox value slot IS the choice value slot — a
                // `Binding<string>` whose absent `Static` payload is "no
                // selection" — so the same decoder and the same placeholder.
                valueOr
                    decodeBindingChoiceValue
                    Fuaran.UI.Defaults.ControlValueDefaults.combobox
                    "Binding<string> value"

            let allowFreeTextR =
                match tryField fields "allowFreeText" with
                | None -> Ok false
                | Some v -> requireBool (path + ".allowFreeText") v

            match optionsR, valueR, allowFreeTextR with
            | Ok options, Ok value, Ok allowFreeText ->
                Ok(
                    FormFieldKind.Combobox(
                        allowFreeText,
                        handlerOpt "onChange",
                        options,
                        (value |> Option.map FieldValue.ofText)
                    )
                )
            | Error e, _, _
            | _, Error e, _
            | _, _, Error e -> Error e
        | Ok "Rating" ->
            // Phase 1130 — the star scale. `max` is REQUIRED and must be at
            // least 1, refused here and not merely reported: a scale with no
            // positions has no control to draw, no `aria-valuemax` to announce
            // and no keystroke that could change anything, so the document is
            // refused where it is read (the `Switch.autoAdvanceMs` line, and the
            // generated decoder's own refinement — one rule, two decoders).
            //
            // The VALUE's own bounds are deliberately not checked here: a bound
            // value is invisible to a decoder, and a rule enforced only on
            // literals would be two rules wearing one name. FUARAN132 holds the
            // static half and the server-driven floor holds the submitted half.
            let valueR =
                valueOr decodeBindingFloat (Some Fuaran.UI.Defaults.ControlValueDefaults.rating) "Binding<float> value"

            let maxR =
                requireField path fields "max" "int max"
                |> Result.bind (requireInt (path + ".max"))
                |> Result.bind (fun m ->
                    if m < 1 then
                        wrongType
                            (path + ".max")
                            "an integer of at least 1 (a scale with no positions cannot be rendered or announced)"
                    else
                        Ok m)

            let allowHalfR =
                match tryField fields "allowHalf" with
                | None -> Ok false
                | Some v -> requireBool (path + ".allowHalf") v

            match valueR, maxR, allowHalfR with
            | Ok value, Ok max, Ok allowHalf ->
                Ok(
                    FormFieldKind.Rating(
                        allowHalf,
                        max,
                        handlerOpt "onChange",
                        (value |> Option.map FieldValue.ofNumber)
                    )
                )
            | Error e, _, _
            | _, Error e, _
            | _, _, Error e -> Error e
        | Ok "Color" ->
            // Phase 1130 — the colour control. A `Static` literal must be the
            // canonical `#rrggbb`, which is the one shape a native colour input
            // can hold; anything else names a colour this control could never
            // carry, so it is refused at the earliest point that can see it.
            //
            // RECORDED SPLIT — only a `Static` literal is checked, because it is
            // the only text a decoder HAS. Every other binding carries its value
            // from outside the document; FUARAN133 re-states the rule for an
            // author and `FormValidation` enforces it on submission, which is
            // the trust boundary that actually matters. One rule, checked
            // wherever the value becomes visible — never a coercion, at any of
            // the three.
            valueOr decodeBindingString (Some Fuaran.UI.Defaults.ControlValueDefaults.color) "Binding<string> value"
            |> Result.bind (fun value ->
                match value with
                | Some(Binding.Static(Some text)) when not (Fuaran.UI.HostPrelude.HexColor.isValid text) ->
                    wrongType (path + ".value") "a '#rrggbb' hex colour (the one shape a native colour input can hold)"
                | _ -> Ok(FormFieldKind.Color(handlerOpt "onChange", (value |> Option.map FieldValue.ofText))))
        | Ok "Tokens" ->
            // Phase 1121 — the multi-token input. The value slot is the SAME
            // `Binding<string list>` the multi-select `values` slot has carried
            // since Phase 291, through the same decoder: the ordered list is the
            // wire form, and nothing here sorts or de-duplicates it, because a
            // codec that rewrote the reader's own chip order would be rewriting
            // a fact the reader can see.
            //
            // `suggestions` is OPTIONAL — unlike `Combobox.options`, which is
            // required — and that optionality is what sets this case's default
            // polarity: `allowFreeText` omits at TRUE, so the shortest document
            // `{"$type":"Tokens"}` is the plain open token box rather than a
            // control that admits nothing.
            //
            // THE ONE REFUSAL, and it is a cross-member rule rather than a
            // member's own: `allowFreeText` false WITH no suggestion source at
            // all. No gesture could add a token to that field — it is the
            // `Rating.max < 1` line, a document naming a control that cannot
            // exist rather than a control with a bad value in it — and under
            // this polarity it is reachable only deliberately, which is what
            // makes refusing it right. The generated decoder carries the same
            // refinement: one rule, two decoders.
            //
            // What is NOT refused here: duplicate tokens, and membership of a
            // token in the suggestion set. Both are properties of the VALUE,
            // invisible whenever the slot is bound, so a rule enforced only on
            // literals would be two rules wearing one name. FUARAN136 /
            // FUARAN135 hold the static half for an author and the
            // server-driven floor holds the submitted half for a client, which
            // is the only one that is a trust boundary.
            let valueR =
                valueOr
                    decodeBindingStringList
                    (Some Fuaran.UI.Defaults.ControlValueDefaults.tokens)
                    "Binding<string list> value"

            let suggestionsR =
                match tryField fields "suggestions" with
                | None -> Ok None
                | Some v -> decodeBindingSelectOptions (path + ".suggestions") v |> Result.map Some

            let allowFreeTextR =
                match tryField fields "allowFreeText" with
                | None -> Ok true
                | Some v -> requireBool (path + ".allowFreeText") v

            match valueR, suggestionsR, allowFreeTextR with
            | Ok value, Ok suggestions, Ok allowFreeText ->
                if not allowFreeText && Option.isNone suggestions then
                    wrongType
                        (path + ".allowFreeText")
                        "true, or a 'suggestions' source alongside it (a token field admitting no free text and offering no suggestions could hold no token by any gesture)"
                else
                    Ok(
                        FormFieldKind.Tokens(
                            allowFreeText,
                            handlerOpt "onChange",
                            suggestions,
                            (value |> Option.map FieldValue.ofTokens)
                        )
                    )
            | Error e, _, _
            | _, Error e, _
            | _, _, Error e -> Error e
        | Ok "Curve" ->
            // Phase 2755 — the curve input. `x` and `y` are REQUIRED and must
            // each be a scale (finite ends, `min` below `max`), refused here
            // rather than reported: a control with no extent has nothing to draw
            // the knots between — the `Rating.max < 1` line. A `Static` value is
            // held to `Interpolate`'s knot rule by `decodeBindingKnots` — the
            // `Color` line. A knot OUTSIDE the declared scales is a property of
            // the value, left to FUARAN180 and the server-driven floor. The
            // generated decoder carries the same refinement: one rule, two
            // decoders.
            let scaleR (name: string) =
                requireField path fields name "RangePair scale"
                |> Result.bind (fun j ->
                    match j with
                    | JObject pf ->
                        match tryField pf "min", tryField pf "max" with
                        | Some mn, Some mx ->
                            match
                                requireFloat (path + "." + name + ".min") mn,
                                requireFloat (path + "." + name + ".max") mx
                            with
                            | Ok a, Ok b ->
                                if Fuaran.UI.HostPrelude.Knots.isScale a b then
                                    Ok({ Min = a; Max = b }: RangePair)
                                else
                                    wrongType
                                        (path + "." + name)
                                        "a scale {max, min} with finite ends and min below max (a curve needs an extent to draw its knots in)"
                            | Error e, _
                            | _, Error e -> Error e
                        | None, _ -> missingField (path + "." + name) "min" "float min"
                        | _, None -> missingField (path + "." + name) "max" "float max"
                    | _ -> wrongType (path + "." + name) "object {max, min}")

            let methodR =
                match tryField fields "method" with
                | None -> Ok CurveMethod.Linear
                | Some j -> decodeCurveMethod (path + ".method") j

            let valueR =
                match tryField fields "value" with
                | Some v -> decodeBindingKnots (path + ".value") v |> Result.map Some
                | None ->
                    match autoBind with
                    | FilterChip _
                    | FormFieldId _ -> Ok None
                    | NoAutoBind -> missingField path "value" "Binding<knot list> value"

            match methodR, valueR, scaleR "x", scaleR "y" with
            | Ok method, Ok value, Ok x, Ok y ->
                Ok(FormFieldKind.Curve(method, handlerOpt "onChange", (value |> Option.map FieldValue.ofKnots), x, y))
            | Error e, _, _, _
            | _, Error e, _, _
            | _, _, Error e, _
            | _, _, _, Error e -> Error e
        | Ok "Range" ->
            // 0.2.0 — dual-thumb numeric range (absorbed FilterKind.RangeFilter).
            let valueR =
                // Phase 694 — absence stays structural (`None`); see `valueOr`.
                match tryField fields "value" with
                | Some v -> decodeBindingRangePair (path + ".value") v |> Result.map Some
                | None ->
                    match autoBind with
                    | FilterChip _
                    | FormFieldId _ -> Ok None
                    | NoAutoBind -> missingField path "value" "Binding<RangePair> value"

            // Phase 2811 — the optional bounds are read exactly as `RangedNumber`'s
            // are. They were dropped here, so a `Range` carrying `min` / `max` /
            // `step` re-encoded without them; no vector carried a bounded `Range`
            // until `form-unvalued-textarea-ranges`.
            let boundR (name: string) =
                match tryField fields name with
                | None -> Ok None
                | Some j -> requireFloat (path + "." + name) j |> Result.map Some

            match valueR, boundR "min", boundR "max", boundR "step" with
            | Ok value, Ok min, Ok max, Ok step ->
                Ok(FormFieldKind.Range((value |> Option.map FieldValue.ofRange), handlerOpt "onChange", min, max, step))
            | Error e, _, _, _
            | _, Error e, _, _
            | _, _, Error e, _
            | _, _, _, Error e -> Error e
        | Ok "RangedNumber" ->
            // Parallel-additive Number case carrying optional
            // Min / Max / Step bounds at the field level. Absent keys
            // decode as `None` (mirrors the encoder's omit-when-None
            // discipline). Wire shape:
            //   { "$type": "RangedNumber", "value": <Binding>, "onChange":
            //     "<closure>", "min": <float|absent>, "max": <float|absent>,
            //     "step": <float|absent> }
            let valueR =
                valueOr decodeBindingFloat (Some Fuaran.UI.Defaults.ControlValueDefaults.number) "Binding<float> value"

            let minR =
                match tryField fields "min" with
                | None -> Ok None
                | Some j -> requireFloat (path + ".min") j |> Result.map Some

            let maxR =
                match tryField fields "max" with
                | None -> Ok None
                | Some j -> requireFloat (path + ".max") j |> Result.map Some

            let stepR =
                match tryField fields "step" with
                | None -> Ok None
                | Some j -> requireFloat (path + ".step") j |> Result.map Some

            match valueR, minR, maxR, stepR with
            | Ok value, Ok min, Ok max, Ok step ->
                Ok(
                    FormFieldKind.RangedNumber(
                        (value |> Option.map FieldValue.ofNumber),
                        handlerOpt "onChange",
                        min,
                        max,
                        step
                    )
                )
            | Error e, _, _, _
            | _, Error e, _, _
            | _, _, Error e, _
            | _, _, _, Error e -> Error e
        | Ok "Slider" ->
            // Phase 3180 (D81) — single-thumb slider with required finite min < max,
            // optional positive finite step, optional unit, optional Binding<float> value.
            let isFiniteFloat x =
                not (System.Double.IsNaN x) && not (System.Double.IsInfinity x)

            let maxR =
                requireField path fields "max" "max float"
                |> Result.bind (requireFloat (path + ".max"))
                |> Result.bind (fun mx ->
                    if isFiniteFloat mx then
                        Ok mx
                    else
                        wrongType (path + ".max") "a finite JSON number (NaN and Infinity are not valid slider bounds)")

            let minR =
                requireField path fields "min" "min float"
                |> Result.bind (requireFloat (path + ".min"))
                |> Result.bind (fun mn ->
                    if isFiniteFloat mn then
                        Ok mn
                    else
                        wrongType (path + ".min") "a finite JSON number (NaN and Infinity are not valid slider bounds)")

            let stepR =
                match tryField fields "step" with
                | None -> Ok None
                | Some j ->
                    requireFloat (path + ".step") j
                    |> Result.bind (fun st ->
                        if isFiniteFloat st && st > 0.0 then
                            Ok(Some st)
                        else
                            wrongType (path + ".step") "a finite strictly-positive step (> 0)")

            let unitR =
                match tryField fields "unit" with
                | None -> Ok None
                | Some j -> requireString (path + ".unit") j |> Result.map Some

            let valueR =
                valueOr decodeBindingFloat (Some Fuaran.UI.Defaults.ControlValueDefaults.number) "Binding<float> value"

            match maxR, minR, stepR, unitR, valueR with
            | Ok mx, Ok mn, Ok step, Ok unit, Ok value ->
                if mn < mx then
                    Ok(
                        FormFieldKind.Slider(
                            mx,
                            mn,
                            handlerOpt "onChange",
                            step,
                            unit,
                            (value |> Option.map FieldValue.ofNumber)
                        )
                    )
                else
                    wrongType path "a Slider with finite min below max"
            | Error e, _, _, _, _
            | _, Error e, _, _, _
            | _, _, Error e, _, _
            | _, _, _, Error e, _
            | _, _, _, _, Error e -> Error e
        | Ok "TextArea" ->
            let valueR =
                valueOr decodeBindingString (Some Fuaran.UI.Defaults.ControlValueDefaults.text) "Binding<string> value"

            let rowsR =
                requireField path fields "rows" "rows integer"
                |> Result.bind (requireInt (path + ".rows"))

            match valueR, rowsR with
            | Ok value, Ok rows ->
                Ok(FormFieldKind.TextArea((value |> Option.map FieldValue.ofText), handlerOpt "onChange", rows))
            | Error e, _
            | _, Error e -> Error e
        | Ok "SegmentedChoice" ->
            // Parallel-additive Choice case with an `orientation`
            // field. Wire shape mirrors `Choice` plus the orientation
            // string ("Horizontal" / "Vertical" — canonical Orientation
            // discriminator).
            let optionsR =
                requireField path fields "options" "Binding<SelectOption list>"
                |> Result.bind (decodeBindingSelectOptions (path + ".options"))

            let valueR =
                // The choice value is `Binding<string>` since the swap ("no
                // selection" is the absent Static payload); the auto-bind
                // synthesis is a default-less State (choice = None).
                valueOr decodeBindingChoiceValue Fuaran.UI.Defaults.ControlValueDefaults.choice "Binding<string> value"

            let orientationR =
                // Omit-at-default `Horizontal` (WIRE_FORMAT.md §3.6) — declared
                // in the IDL since Phase 2300, so the encoder omits it too.
                fieldOrDefault fields "orientation" Orientation.Horizontal (decodeOrientation (path + ".orientation"))

            match optionsR, valueR, orientationR with
            | Ok options, Ok value, Ok orientation ->
                Ok(
                    FormFieldKind.SegmentedChoice(
                        options,
                        (value |> Option.map FieldValue.ofText),
                        handlerOpt "onChange",
                        orientation
                    )
                )
            | Error e, _, _
            | _, Error e, _
            | _, _, Error e -> Error e
        // Phase 1811 — `DateTime` is canonical. `Date` is the pre-rename
        // spelling, kept as a §16 lenient alias by the D8 ruling; `Time` is the
        // invented spelling the rename exists to make findable — it is a
        // `DateTime{variant:"Time"}` an emitter reached for by intent, so the
        // alias SUPPLIES the variant when absent and REFUSES a disagreeing one
        // beside it (ambiguous, never resolved). All three re-encode canonical.
        | Ok(("DateTime" | "Date" | "Time") as tag) ->
            // Phase 288 — date/time field. `value` is a Binding<string> ISO
            // value; `variant` selects the control; optional min/max (ISO
            // strings) + step (seconds) decode to None when absent.
            let valueR =
                valueOr
                    decodeBindingString
                    (Some Fuaran.UI.Defaults.ControlValueDefaults.dateTime)
                    "Binding<string> value"

            let variantR = decodeTemporalVariant tag "Time" path fields

            let minR =
                match tryField fields "min" with
                | None -> Ok None
                | Some j -> requireString (path + ".min") j |> Result.map Some

            let maxR =
                match tryField fields "max" with
                | None -> Ok None
                | Some j -> requireString (path + ".max") j |> Result.map Some

            let stepR =
                match tryField fields "step" with
                | None -> Ok None
                | Some j -> requireFloat (path + ".step") j |> Result.map Some

            match valueR, variantR, minR, maxR, stepR with
            | Ok value, Ok variant, Ok min, Ok max, Ok step ->
                Ok(
                    FormFieldKind.DateTime(
                        (value |> Option.map FieldValue.ofText),
                        handlerOpt "onChange",
                        variant,
                        min,
                        max,
                        step
                    )
                )
            | Error e, _, _, _, _
            | _, Error e, _, _, _
            | _, _, Error e, _, _
            | _, _, _, Error e, _
            | _, _, _, _, Error e -> Error e
        // Phase 1811 — `DateTimeRange` is canonical; `DateRange` (pre-rename)
        // and `TimeRange` (invented, fixes `variant` to `Time`) are its §16
        // lenient aliases on exactly the `DateTime` rule above.
        | Ok(("DateTimeRange" | "DateRange" | "TimeRange") as tag) ->
            // Phase 725 — single-control date range. `value` is a
            // `Binding<string * string>` carrying the ordered ISO-8601 pair
            // (canonically the bare `{from, to}` object); `variant` selects the
            // control for both ends; optional min/max (ISO strings) + step
            // (seconds) bound both ends and decode to None when absent.
            // Phase 694 — absence stays structural (`None`); the ONE filter
            // param that carries the whole pair (the case's reason to exist)
            // is synthesised at render time, never here. See `valueOr`.
            let valueR =
                valueOr
                    decodeBindingStringPair
                    (Some Fuaran.UI.Defaults.ControlValueDefaults.dateTimeRange)
                    "Binding<DateTimeRangePair> value"

            let variantR = decodeTemporalVariant tag "TimeRange" path fields

            let minR =
                match tryField fields "min" with
                | None -> Ok None
                | Some j -> requireString (path + ".min") j |> Result.map Some

            let maxR =
                match tryField fields "max" with
                | None -> Ok None
                | Some j -> requireString (path + ".max") j |> Result.map Some

            let stepR =
                match tryField fields "step" with
                | None -> Ok None
                | Some j -> requireFloat (path + ".step") j |> Result.map Some

            match valueR, variantR, minR, maxR, stepR with
            | Ok value, Ok variant, Ok min, Ok max, Ok step ->
                Ok(
                    FormFieldKind.DateTimeRange(
                        (value |> Option.map FieldValue.ofDateRange),
                        handlerOpt "onChange",
                        variant,
                        min,
                        max,
                        step
                    )
                )
            | Error e, _, _, _, _
            | _, Error e, _, _, _
            | _, _, Error e, _, _
            | _, _, _, Error e, _
            | _, _, _, _, Error e -> Error e
        | Ok s -> unknownDuCase path s wrongFormFieldKindHint

// ─── Phase 864 — the declared per-field constraint ───────────────────────────
//
// `FormFieldKind` names the CONTROL; `FormField.rule` names the ACCEPTED SET.
// Everything here is the POLICY layer above the generated structural decoder:
// the enum didactics, the two well-formedness refusals, and the near-miss set.

let private decodeTextFormat (path: string) (j: Json) : Result<TextFormat, DecodeError> =
    match j with
    | JString "email" -> Ok TextFormat.Email
    | JString "url" -> Ok TextFormat.Url
    | JString "tel" -> Ok TextFormat.Tel
    | JString "password" -> Ok TextFormat.Password
    | JString s -> unknownEnumCase path s "email | url | tel | password"
    | _ -> wrongType path "JSON string (TextFormat)"

let private decodeCompareOp (path: string) (j: Json) : Result<CompareOp, DecodeError> =
    match j with
    | JString "eq" -> Ok CompareOp.Eq
    | JString "neq" -> Ok CompareOp.Neq
    | JString "lt" -> Ok CompareOp.Lt
    | JString "lte" -> Ok CompareOp.Lte
    | JString "gt" -> Ok CompareOp.Gt
    | JString "gte" -> Ok CompareOp.Gte
    | JString s -> unknownEnumCase path s "eq | neq | lt | lte | gt | gte"
    | _ -> wrongType path "JSON string (CompareOp)"

/// The cross-field operand. `against` is a `Binding` — that is the entire
/// cross-field mechanism rather than an accident of typing: the reactive-
/// derivation rule says any read slot may take a Binding, and the Phase 596
/// auto-bind already puts every form field's value in State under the field's
/// own id, so `{"$type":"State","key":"<sibling id>"}` reads the sibling with no
/// coordination vocabulary at all.
let private decodeCompareRule (path: string) (j: Json) : Result<CompareRule, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let opR =
            requireField path fields "op" "CompareOp"
            |> Result.bind (decodeCompareOp (path + ".op"))

        let againstR =
            requireField path fields "against" "Binding"
            |> Result.bind (decodeBindingJVal (path + ".against"))

        match opR, againstR with
        | Ok op, Ok against -> Ok({ Op = op; Against = against }: CompareRule)
        | Error e, _
        | _, Error e -> Error e

/// A field's declared constraint. Every slot is optional at the STRUCTURAL
/// level, and two shapes are refused here as POLICY:
///
///  - a rule with every slot absent. A rule that constrains nothing is a
///    defect, not a no-op: it decodes, validates and renders while declaring
///    nothing, which is exactly the fake-affordance shape the near-miss rule
///    also forecloses — arriving through an empty object instead of a wrong key.
///  - `minLength` above `maxLength`. This is the `DateTimeRangePair` ordered-pair
///    rule applied to a length pair: an inverted bound admits no value at all,
///    so the field can never be submitted and the form is dead on arrival.
///
/// Neither is expressible in the IDL (both are relations between slots, not
/// shapes), which is why they live here beside the `from <= to` check rather
/// than in the structural layer.
let private decodeFieldRule (path: string) (j: Json) : Result<FieldRule, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let formatR =
            match tryField fields "format" with
            | None -> Ok None
            | Some v -> decodeTextFormat (path + ".format") v |> Result.map Some

        let patternR =
            match tryField fields "pattern" with
            | None -> Ok None
            | Some v -> requireString (path + ".pattern") v |> Result.map Some

        let minLengthR =
            match tryField fields "minLength" with
            | None -> Ok None
            | Some v -> requireInt (path + ".minLength") v |> Result.map Some

        let maxLengthR =
            match tryField fields "maxLength" with
            | None -> Ok None
            | Some v -> requireInt (path + ".maxLength") v |> Result.map Some

        let compareR =
            match tryField fields "compare" with
            | None -> Ok None
            | Some v -> decodeCompareRule (path + ".compare") v |> Result.map Some

        let messageR =
            match tryField fields "message" with
            | None -> Ok None
            | Some v -> decodeTextSource (path + ".message") v |> Result.map Some

        match formatR, patternR, minLengthR, maxLengthR, compareR, messageR with
        | Ok format, Ok pattern, Ok minLength, Ok maxLength, Ok compare, Ok message ->
            let rule: FieldRule =
                { Compare = compare
                  Format = format
                  MaxLength = maxLength
                  Message = message
                  MinLength = minLength
                  Pattern = pattern }

            // `message` alone does NOT make a rule: it is the prose shown when
            // some other slot is unmet, so a rule carrying only a message is the
            // help-text failure wearing the new vocabulary's clothes.
            let constrains =
                format.IsSome
                || pattern.IsSome
                || minLength.IsSome
                || maxLength.IsSome
                || compare.IsSome

            if not constrains then
                err
                    DecodeErrorCode.WRONG_TYPE
                    path
                    "a rule that constrains nothing is a defect, not a no-op — declare at least one of format / pattern / minLength / maxLength / compare, or omit 'rule' entirely"
                    (Some "FieldRule with at least one constraint slot")
            else
                match minLength, maxLength with
                | Some lo, Some hi when lo > hi ->
                    err
                        DecodeErrorCode.WRONG_TYPE
                        path
                        (sprintf
                            "minLength %d is above maxLength %d — an inverted length bound admits no value at all, so the field could never be submitted"
                            lo
                            hi)
                        (Some "minLength <= maxLength")
                | _ -> Ok rule
        | Error e, _, _, _, _, _
        | _, Error e, _, _, _, _
        | _, _, Error e, _, _, _
        | _, _, _, Error e, _, _
        | _, _, _, _, Error e, _
        | _, _, _, _, _, Error e -> Error e

/// The `FormField` near-miss set (Phase 864, the Phase 863 discipline applied to
/// the rule slot). Small and enumerated for the same reason the grid's is: rule
/// 2's tolerance of unknown keys is right for a field a future profile may add
/// and wrong for a near miss of one that exists, because the tree then decodes
/// and renders while the constraint does nothing. That silence is worse here
/// than anywhere else in the vocabulary — the failure this phase exists to fix
/// is authors putting the rule in help text, and a guessed key that no-ops is a
/// direct route back to it.
let private formFieldNearMisses =
    [ "validation", "rule"; "constraints", "rule"; "validate", "rule" ]

let private formFieldNearMiss (path: string) (fields: Map<string, Json>) : Result<unit, DecodeError> =
    formFieldNearMisses
    |> List.choose (fun (name, canonical) ->
        match tryField fields name with
        | Some _ ->
            Some(
                err
                    DecodeErrorCode.WRONG_TYPE
                    (path + "." + name)
                    (sprintf
                        "'%s' is not part of the form vocabulary — it would be ignored, not honoured, and the field would accept anything"
                        name)
                    (Some canonical)
            )
        | None -> None)
    // Every near miss present is its own defect (WIRE_FORMAT §29.1), so each
    // is constructed (`List.choose` is eager); the first is returned.
    |> List.tryHead
    |> Option.defaultValue (Ok())

let private decodeFormField (path: string) (j: Json) : Result<FormField<'Msg>, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let idR =
            // Field alias: name — the HTML-forms prior for the field's identity.
            requireFieldAliased path fields "id" [ "name" ] "form-field id string"
            |> Result.bind (requireString (path + ".id"))

        // Phase 596 — id decodes first so the form context's auto-bind can
        // use it (the chip-name-first precedent from the filters unification).
        // The kind's PRESENCE is checked whatever the id holds (WIRE_FORMAT
        // §29.1); its value is decoded only under a good id, in whose context
        // it is read.
        let kindR =
            match idR, requireField path fields "kind" "FormFieldKind" with
            | Ok id, Ok kJ -> decodeFormFieldKind (FormFieldId id) (path + ".kind") kJ
            | Error e, _
            | _, Error e -> Error e

        let labelR =
            requireField path fields "label" "form-field TextSource label"
            |> Result.bind (decodeTextSource (path + ".label"))

        let requiredR =
            fieldOrDefault fields "required" false (requireBool (path + ".required"))

        let helpR =
            match tryField fields "help" with
            | None -> Ok None
            | Some v -> decodeTextSource (path + ".help") v |> Result.map Some

        // Phase 864 — the near-miss check runs BEFORE the rule decode, so a
        // field carrying both `validation` and a well-formed `rule` still names
        // the ignored key rather than passing silently.
        // The near miss and `rule` are sibling members, so both are decoded
        // (WIRE_FORMAT §29.1); the near miss still refuses the field whenever
        // it is present.
        let nearMissR = formFieldNearMiss path fields

        let ruleR =
            match tryField fields "rule" with
            | None -> Ok None
            | Some v -> decodeFieldRule (path + ".rule") v |> Result.map Some

        let ruleR =
            match nearMissR, ruleR with
            | Error e, _ -> Error e
            | Ok(), r -> r

        // Phase 2517 — the field's affordance; a form field is a SET, so a
        // declared set pattern must name its slot (WIRE_FORMAT §31.2).
        let affordanceR = decodeOptionalAffordance AffordanceSlotRule.Required path fields

        // Phase 3364 (D108) — optional reactive disabled binding on individual form fields.
        let disabledR =
            match tryField fields "disabled" with
            | None -> Ok None
            | Some v -> decodeBindingBool (path + ".disabled") v |> Result.map Some

        match idR, kindR, labelR, requiredR, helpR, ruleR, affordanceR, disabledR with
        | Ok id, Ok kind, Ok label, Ok required, Ok help, Ok rule, Ok affordance, Ok disabled ->
            Ok
                { Id = id
                  Label = label
                  Kind = kind
                  Required = required
                  Help = help
                  Rule = rule
                  Affordance = affordance
                  Disabled = disabled }
        | Error e, _, _, _, _, _, _, _
        | _, Error e, _, _, _, _, _, _
        | _, _, Error e, _, _, _, _, _
        | _, _, _, Error e, _, _, _, _
        | _, _, _, _, Error e, _, _, _
        | _, _, _, _, _, Error e, _, _
        | _, _, _, _, _, _, Error e, _
        | _, _, _, _, _, _, _, Error e -> Error e

let private decodeFormSpec (path: string) (j: Json) : Result<FormSpec<obj>, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let fieldsR =
            match requireField path fields "fields" "form-field list" with
            | Error e -> Error e
            | Ok v ->
                match requireArray (path + ".fields") v with
                | Error e -> Error e
                | Ok xs -> traverseIndexed (fun i item -> decodeFormField (sprintf "%s.fields[%d]" path i) item) xs

        let onSubmitR =
            requireField path fields "onSubmit" "submit Action"
            |> Result.bind (decodeAction (path + ".onSubmit"))

        let submitLabelR =
            requireField path fields "submitLabel" "submit-label TextSource"
            |> Result.bind (decodeTextSource (path + ".submitLabel"))

        let disabledR =
            match tryField fields "disabled" with
            | None -> Ok None
            | Some v -> decodeBindingBool (path + ".disabled") v |> Result.map Some

        match fieldsR, onSubmitR, submitLabelR, disabledR with
        | Ok formFields, Ok onSubmit, Ok submitLabel, Ok disabled ->
            Ok
                { Fields = formFields
                  OnSubmit = onSubmit
                  SubmitLabel = submitLabel
                  Disabled = disabled }
        | Error e, _, _, _
        | _, Error e, _, _
        | _, _, Error e, _
        | _, _, _, Error e -> Error e

let private decodeFilterSpec (path: string) (j: Json) : Result<FilterSpec<'Msg>, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let nameR =
            requireField path fields "name" "filter name string"
            |> Result.bind (requireString (path + ".name"))

        let labelR =
            requireField path fields "label" "filter TextSource label"
            |> Result.bind (decodeTextSource (path + ".label"))

        // 0.2.0 filters-unification: the chip's control is an ordinary
        // FormFieldKind; its absent `value` auto-binds Filter(name) (see
        // decodeFormFieldKind). Name decodes first so the synthesis can use it.
        // Presence checked whatever the name holds; the value decoded only under
        // a good name, in whose context it is read (WIRE_FORMAT §29.1).
        let kindR =
            match nameR, requireField path fields "kind" "FormFieldKind control" with
            | Ok name, Ok kJ -> decodeFormFieldKind (FilterChip name) (path + ".kind") kJ
            | Error e, _
            | _, Error e -> Error e

        // Phase 3364 (D108) — optional reactive disabled binding on individual filter chips.
        let disabledR =
            match tryField fields "disabled" with
            | None -> Ok None
            | Some v -> decodeBindingBool (path + ".disabled") v |> Result.map Some

        match nameR, labelR, kindR, disabledR with
        | Ok name, Ok label, Ok field, Ok disabled ->
            Ok
                { Name = name
                  Label = label
                  Kind = field
                  Disabled = disabled }
        | Error e, _, _, _
        | _, Error e, _, _
        | _, _, Error e, _
        | _, _, _, Error e -> Error e

let private decodeButtonSpec (path: string) (j: Json) : Result<ButtonSpec<obj>, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let labelR =
            requireField path fields "label" "button TextSource label"
            |> Result.bind (decodeTextSource (path + ".label"))

        let onClickOpt = tryField fields "onClick"
        let menuOpt = tryField fields "menu"

        let onClickR =
            match onClickOpt, menuOpt with
            | None, None ->
                requireField path fields "onClick" "click Action"
                |> Result.bind (decodeAction (path + ".onClick"))
                |> Result.map Some
            | Some v, _ -> decodeAction (path + ".onClick") v |> Result.map Some
            | None, Some _ -> Ok None

        let menuR =
            match menuOpt with
            | None -> Ok []
            | Some v ->
                decodeButtonMenuItems (path + ".menu") v
                |> Result.bind (fun items ->
                    if onClickOpt.IsNone && List.isEmpty items then
                        wrongType (path + ".menu") "a non-empty ButtonMenuItem list when 'onClick' is omitted"
                    else
                        Ok items)

        let variantR =
            match tryField fields "variant" with
            | None -> Ok()
            | Some v -> decodeButtonVariant (path + ".variant") v |> Result.map ignore

        let iconR =
            match tryField fields "icon" with
            | None -> Ok None
            | Some v -> requireString (path + ".icon") v |> Result.map Some

        let disabledR =
            match tryField fields "disabled" with
            | None -> Ok None
            | Some v -> decodeBindingBool (path + ".disabled") v |> Result.map Some

        // Phase 2517 — a button is a CLICK: a declared pattern names no slot
        // (WIRE_FORMAT §31.2).
        let affordanceR = decodeOptionalAffordance AffordanceSlotRule.Forbidden path fields

        match labelR, onClickR, menuR, variantR, iconR, disabledR, affordanceR with
        | Ok label, Ok onClick, Ok menu, Ok(), Ok icon, Ok disabled, Ok affordance ->
            // Tooltip is currently not emitted by the encoder; decode to
            // None. See `docs/migrations/12-E-0-json-decoder.md` "Encoder
            // gaps" for the tracked follow-up.
            Ok
                { Label = label
                  OnClick = onClick
                  Icon = icon
                  Tooltip = None
                  Disabled = disabled
                  Affordance = affordance
                  Menu = menu }
        | Error e, _, _, _, _, _, _
        | _, Error e, _, _, _, _, _
        | _, _, Error e, _, _, _, _
        | _, _, _, Error e, _, _, _
        | _, _, _, _, Error e, _, _
        | _, _, _, _, _, Error e, _
        | _, _, _, _, _, _, Error e -> Error e

/// Phase 2571 — `Select.groups` (WIRE_FORMAT §3.6.30): an ordered list of
/// `{label, values}`, omit-at-default (absent and `[]` are one fact). Two
/// refusals, both `WRONG_TYPE` at the offending `values` element: a value named
/// more than once (by two groups, or twice by one), and — over STATIC options
/// only — a value naming no option. A bound source resolves at render, where a
/// value its rows do not hold is reported, never here.
///
/// `gp` is the list's own path, so an `UpdateProp` at `Groups` (Phase 2967) reads a present
/// value by this rule, against the Select's source, exactly as the Select decoder does.
let private decodeSelectOptionGroups
    (gp: string)
    (source: Result<Binding<SelectOption list>, DecodeError>)
    (v: Json)
    : Result<SelectOptionGroup list, DecodeError> =
    let decodeGroup (p: string) (g: Json) : Result<SelectOptionGroup, DecodeError> =
        match requireObject p g with
        | Error e -> Error e
        | Ok gf ->
            both
                (requireField p gf "label" "group label string"
                 |> Result.bind (requireString (p + ".label")))
                (requireField p gf "values" "array of option values"
                 |> Result.bind (requireArray (p + ".values"))
                 |> Result.bind (traverseIndexed (fun i v -> requireString (sprintf "%s.values[%d]" p i) v)))
            |> Result.map (fun (label, values) -> { Label = label; Values = values })

    match
        requireArray gp v
        |> Result.bind (traverseIndexed (fun i g -> decodeGroup (sprintf "%s[%d]" gp i) g))
    with
    | Error e -> Error e
    | Ok groups ->
        // Static options only: a bound source's rows are not in the document.
        let known =
            match source with
            | Ok(Binding.Static(Some opts)) when not (opts |> List.exists (fun o -> o.Value = opaqueSentinel)) ->
                Some(opts |> List.map (fun o -> o.Value) |> Set.ofList)
            | Ok(Binding.Static None) -> Some Set.empty
            | _ -> None

        let named =
            groups
            |> List.mapi (fun gi g -> g.Values |> List.mapi (fun vi value -> gi, vi, value))
            |> List.concat

        let rec check (seen: Map<string, int * string>) rest =
            match rest with
            | [] -> Ok groups
            | (gi, vi, value) :: tail ->
                let at = sprintf "%s[%d].values[%d]" gp gi vi

                match Map.tryFind value seen with
                | Some(firstGroup, firstLabel) ->
                    err
                        DecodeErrorCode.WRONG_TYPE
                        at
                        (sprintf
                            "option value '%s' is already named by group %d ('%s'): an option belongs to at most one group"
                            value
                            firstGroup
                            firstLabel)
                        (Some "a value no other group (and no earlier entry of this group) names")
                | None ->
                    match known with
                    | Some values when not (Set.contains value values) ->
                        err
                            DecodeErrorCode.WRONG_TYPE
                            at
                            (sprintf
                                "option value '%s' names no option of this Select: a group can only gather the options its Select carries"
                                value)
                            (Some(
                                "the value of one of this Select's options: "
                                + (values |> Set.toList |> List.map (sprintf "'%s'") |> String.concat ", ")
                            ))
                    | _ -> check (Map.add value (gi, groups.[gi].Label) seen) tail

        check Map.empty named

let private decodeSelectSpec (path: string) (j: Json) : Result<SelectSpec<obj>, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let labelR =
            requireField path fields "label" "select TextSource label"
            |> Result.bind (decodeTextSource (path + ".label"))

        let sourceR =
            requireFieldAliased path fields "source" [ "options"; "data" ] "Binding<SelectOption list>"
            |> Result.bind (decodeBindingSelectOptions (path + ".source"))

        let placeholderR =
            match tryField fields "placeholder" with
            | None -> Ok None
            | Some v -> decodeTextSource (path + ".placeholder") v |> Result.map Some

        let disabledR =
            match tryField fields "disabled" with
            | None -> Ok None
            | Some v -> decodeBindingBool (path + ".disabled") v |> Result.map Some

        // Phase 291 — multi-select. `multiple` absent ⇒ false (single-select);
        // `values` absent ⇒ None. Phase 2413 — `multiple` is omit-at-default,
        // so an explicit `false` decodes to the same `false` and re-encodes
        // without the member (a §16 lenient accept).
        let multipleR =
            match tryField fields "multiple" with
            | None -> Ok false
            | Some v -> requireBool (path + ".multiple") v

        // Phase 1962 — `value` is the SINGLE-select binding (WIRE_FORMAT §3.2).
        // A single-select requires it. A multi-select carries `values` and no
        // `value`: one that still carries a `value` — the empty-`Static`
        // placeholder every pre-1962 multi-select carried, or a binding a model
        // wrote beside its `values` — is a §16 lenient accept that normalises to
        // the absent slot, because a multi-select never reads it. The `value` is
        // still decoded first, so a MALFORMED one refuses exactly as before. The
        // pre-emit validator names a constructed multi-select carrying one
        // (FUARAN164). An unreadable `multiple` is its own defect, so the
        // presence rule is not applied on top of it.
        let valueR =
            let decodeValue v =
                decodeBindingChoiceValue (path + ".value") v

            match multipleR with
            | Ok true ->
                match tryField fields "value" with
                | None -> Ok Option.None
                | Some v -> decodeValue v |> Result.map (fun _ -> Option.None)
            | Ok _ ->
                requireField path fields "value" "Binding<string>"
                |> Result.bind decodeValue
                |> Result.map Some
            | Error _ ->
                match tryField fields "value" with
                | None -> Ok Option.None
                | Some v -> decodeValue v |> Result.map Some

        let valuesR =
            match tryField fields "values" with
            | None -> Ok Option.None
            | Some v -> decodeBindingStringList (path + ".values") v |> Result.map Some

        // Phase 2517 — a select is a SET: a declared set pattern must name its
        // slot (WIRE_FORMAT §31.2).
        let affordanceR = decodeOptionalAffordance AffordanceSlotRule.Required path fields

        // Phase 2571 — the option groups, checked against the static options.
        let groupsR =
            match tryField fields "groups" with
            | None -> Ok []
            | Some v -> decodeSelectOptionGroups (path + ".groups") sourceR v

        match labelR, sourceR, valueR, placeholderR, disabledR, multipleR, valuesR, both affordanceR groupsR with
        | Ok label, Ok source, Ok value, Ok placeholder, Ok disabled, Ok multiple, Ok values, Ok(affordance, groups) ->
            // Handlers are optional (Phase 426): a present `"<closure>"`
            // sentinel decodes to the inert placeholder `Some`; an absent key
            // decodes to `None`, arming the renderer's write-back default
            // against `value` / `values`.
            Ok
                { Label = label
                  Source = source
                  Value = value
                  OnChange =
                    (match tryField fields "onChange" with
                     | Some _ -> Some(fun _ -> Action.Chain [])
                     | None -> Option.None)
                  Placeholder = placeholder
                  Disabled = disabled
                  Multiple = multiple
                  Values = values
                  OnChangeMulti =
                    (match tryField fields "onChangeMulti" with
                     | Some _ -> Some(fun _ -> Action.Chain [])
                     | None -> Option.None)
                  Affordance = affordance
                  Groups = groups }
        | Error e, _, _, _, _, _, _, _
        | _, Error e, _, _, _, _, _, _
        | _, _, Error e, _, _, _, _, _
        | _, _, _, Error e, _, _, _, _
        | _, _, _, _, Error e, _, _, _
        | _, _, _, _, _, Error e, _, _
        | _, _, _, _, _, _, Error e, _
        | _, _, _, _, _, _, _, Error e -> Error e

let private decodeFileUploadSpec (path: string) (j: Json) : Result<FileUploadSpec<obj>, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let acceptR =
            match requireField path fields "accept" "accept MIME list" with
            | Error e -> Error e
            | Ok v ->
                match requireArray (path + ".accept") v with
                | Error e -> Error e
                | Ok xs -> traverseIndexed (fun i item -> requireString (sprintf "%s.accept[%d]" path i) item) xs

        let labelR =
            requireField path fields "label" "upload TextSource label"
            |> Result.bind (decodeTextSource (path + ".label"))

        let multipleR =
            fieldOrDefault fields "multiple" false (requireBool (path + ".multiple"))

        let disabledR =
            match tryField fields "disabled" with
            | None -> Ok None
            | Some v -> decodeBindingBool (path + ".disabled") v |> Result.map Some

        // Phase 1115 — the two ingress gestures, both omit-at-`false`. Absent
        // reads as `false` (the plain picker, which is what every document
        // written before this phase says); present-and-not-boolean is
        // `WRONG_TYPE` and is NOT coerced, on the `allowFreeText` reasoning: the
        // slot decides whether a whole ingress path exists, absence already
        // spells the safe answer, so a present wrong-typed value can only mean
        // the emitter meant something it did not say — and a lenient truthiness
        // read would open a drop target on `"no"` and `"false"` alike.
        let dropTargetR =
            match tryField fields "dropTarget" with
            | None -> Ok false
            | Some v -> requireBool (path + ".dropTarget") v

        let acceptPasteR =
            match tryField fields "acceptPaste" with
            | None -> Ok false
            | Some v -> requireBool (path + ".acceptPaste") v

        // Phase 1116 — the capture device. Absent is `None`, the ordinary
        // picker; present-and-unrecognised is `UNKNOWN_DU_CASE` at the bare
        // slot's own path, never a fallback onto one of the two devices.
        let captureR =
            match tryField fields "capture" with
            | None -> Ok Option.None
            | Some v -> decodeCaptureSource (path + ".capture") v |> Result.map Some

        // Phase 1117 — the host-registered upload destination. Absent is `None`
        // (the pre-1117 control: the selection reaches the handler and nothing
        // leaves the client). Present-and-not-a-string is `WRONG_TYPE`.
        //
        // The EMPTY STRING is refused rather than read as absence, and that is
        // the one judgement in this member. A destination is resolved against
        // the host sink's registered set, and `""` is a name no host registers,
        // so the document describes an upload that can never stream — the
        // `Rating.max < 1` / `Tokens` closed-without-suggestions line: a control
        // that cannot exist, not a control with a bad value in it. Reading it as
        // absence would be the dangerous coercion, because it silently converts
        // an upload the author intended to stream into one that quietly does
        // not, which is the failure mode with no symptom.
        //
        // NOT refused here: an unregistered non-empty id. That is a fact about
        // the HOST, not about the document — the same id is registered on one
        // deployment and not another — so it is refused at dispatch, loudly,
        // where the registry is (`IFuaranUploadSink.Destinations`). A decoder
        // that refused it would make the same bytes valid or invalid depending
        // on who was reading them.
        let destinationR =
            match tryField fields "destination" with
            | None -> Ok Option.None
            | Some v ->
                requireString (path + ".destination") v
                |> Result.bind (fun s ->
                    if s = "" then
                        wrongType (path + ".destination") "non-empty registered upload destination id"
                    else
                        Ok(Some s))

        // Phase 1548 — the two declared ceilings. Absent is `None`, the
        // pre-1548 control: the document states no limit and whatever the host
        // already enforces is the only bound there is.
        //
        // POSITIVE-ONLY, on the `SrcSetEntry.width` precedent and for its
        // reason: the wire has no refined-integer type, so a numeric bound is a
        // decode rule or it is nothing. Zero is refused as firmly as a
        // negative, and deliberately — a ceiling of `0` is not a small ceiling,
        // it is a control that can accept nothing, which is the `Rating.max < 1`
        // and closed-`Tokens`-without-suggestions line at a third slot: a
        // control that cannot exist, not a control with a bad value in it.
        //
        // Routed through `requireInt` FIRST, so §7.1's slot rule decides the
        // shape before this floor decides the sign. That is what makes a
        // ceiling beyond the 32-bit slot — a request for a >2 GiB upload —
        // a plain `WRONG_TYPE` naming the slot's width, rather than a value
        // silently wrapped into something the author never wrote.
        let ceiling (name: string) =
            match tryField fields name with
            | None -> Ok Option.None
            | Some v ->
                requireInt (path + "." + name) v
                |> Result.bind (fun n ->
                    if n > 0 then
                        Ok(Some n)
                    else
                        wrongType (path + "." + name) "JSON number (a positive integer ceiling)")

        let maxBytesR = ceiling "maxBytes"
        let maxFilesR = ceiling "maxFiles"

        match
            acceptR,
            labelR,
            multipleR,
            disabledR,
            dropTargetR,
            acceptPasteR,
            captureR,
            destinationR,
            maxBytesR,
            maxFilesR
        with
        | Ok accept,
          Ok label,
          Ok multiple,
          Ok disabled,
          Ok dropTarget,
          Ok acceptPaste,
          Ok capture,
          Ok destination,
          Ok maxBytes,
          Ok maxFiles ->
            Ok
                { Label = label
                  Accept = accept
                  Multiple = multiple
                  OnSelect =
                    (match tryField fields "onSelect" with
                     | Some _ -> Some(fun _ -> Action.Chain [])
                     | None -> Option.None)
                  Disabled = disabled
                  AcceptPaste = acceptPaste
                  DropTarget = dropTarget
                  Capture = capture
                  Destination = destination
                  MaxBytes = maxBytes
                  MaxFiles = maxFiles }
        | Error e, _, _, _, _, _, _, _, _, _
        | _, Error e, _, _, _, _, _, _, _, _
        | _, _, Error e, _, _, _, _, _, _, _
        | _, _, _, Error e, _, _, _, _, _, _
        | _, _, _, _, Error e, _, _, _, _, _
        | _, _, _, _, _, Error e, _, _, _, _
        | _, _, _, _, _, _, Error e, _, _, _
        | _, _, _, _, _, _, _, Error e, _, _
        | _, _, _, _, _, _, _, _, Error e, _
        | _, _, _, _, _, _, _, _, _, Error e -> Error e

let private decodeToggleAppearance (path: string) (j: Json) : Result<ToggleAppearance, DecodeError> =
    match j with
    | JString "Switch" -> Ok ToggleAppearance.Switch
    | JString "Checkbox" -> Ok ToggleAppearance.Checkbox
    | JString s -> unknownEnumCase path s "Switch | Checkbox"
    | _ -> wrongType path "ToggleAppearance ('Switch' | 'Checkbox')"

let private decodeToggleSpec (path: string) (j: Json) : Result<ToggleSpec<obj>, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let labelR =
            requireField path fields "label" "toggle TextSource label"
            |> Result.bind (decodeTextSource (path + ".label"))

        let valueR =
            requireField path fields "value" "Binding<bool>"
            |> Result.bind (decodeBindingBool (path + ".value"))

        let disabledR =
            match tryField fields "disabled" with
            | None -> Ok Option.None
            | Some v -> decodeBindingBool (path + ".disabled") v |> Result.map Some

        let appearanceR =
            match tryField fields "appearance" with
            | None -> Ok ToggleAppearance.Switch
            | Some v -> decodeToggleAppearance (path + ".appearance") v

        // Phase 2538 — a standalone Toggle sets a boolean slot (WIRE_FORMAT §31.2).
        let affordanceR = decodeOptionalAffordance AffordanceSlotRule.Required path fields

        match labelR, valueR, disabledR, appearanceR, affordanceR with
        | Ok label, Ok value, Ok disabled, Ok appearance, Ok affordance ->
            Ok
                { Label = label
                  Value = value
                  OnChange =
                    (match tryField fields "onChange" with
                     | Some _ -> Some(fun _ -> Action.Chain [])
                     | None -> Option.None)
                  Disabled = disabled
                  Appearance = appearance
                  Affordance = affordance }
        | Error e, _, _, _, _
        | _, Error e, _, _, _
        | _, _, Error e, _, _
        | _, _, _, Error e, _
        | _, _, _, _, Error e -> Error e

let private decodeInputKind (path: string) (j: Json) : Result<NodeKind<obj>, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        match requireDiscriminator path fields with
        | Error e -> Error e
        | Ok "Form" -> decodeFormSpec path j |> Result.map NodeKind.Form
        | Ok "Filters" ->
            requireField path fields "items" "FilterSpec list"
            |> Result.bind (fun v -> requireArray (path + ".items") v)
            |> Result.bind (fun xs ->
                traverseIndexed (fun i item -> decodeFilterSpec (sprintf "%s.items[%d]" path i) item) xs)
            |> Result.map (fun items -> NodeKind.Filters { Items = items })
        | Ok "Button" -> decodeButtonSpec path j |> Result.map NodeKind.Button
        | Ok "Toggle" -> decodeToggleSpec path j |> Result.map NodeKind.Toggle
        | Ok "FileUpload" -> decodeFileUploadSpec path j |> Result.map NodeKind.FileUpload
        | Ok "Select" -> decodeSelectSpec path j |> Result.map NodeKind.Select
        | Ok s -> unknownDuCase path s (String.concat " | " inputNodeKinds)

// ─── Visualisation ──────────────────────────────────────────────────────

/// Phase 750 — a `TonedPill`'s `map`: a string-keyed object whose VALUES are
/// `ToneVariant`s. Routed through `decodeTone` per entry, which buys two things
/// deliberately rather than by accident: the Phase 460 tone aliases work inside the
/// map exactly as they do in a `tone` field, and an unrecognised value's message
/// enumerates the seven legal tone names. The path names the offending KEY
/// (`…map.Delayed`), because "one of your tones is wrong" is not an actionable
/// report when the map has nine entries.
let private decodeToneMap (path: string) (j: Json) : Result<Map<string, ToneVariant>, DecodeError> =
    match requireMap path j with
    | Error e -> Error e
    | Ok fields ->
        // `decodeTone` is reused for the VALUE vocabulary + the Phase 460 aliases,
        // but its refusal is re-issued here rather than passed through: it reports at
        // `<path>.$type` with "unknown discriminator", and a map value is neither a
        // discriminator nor at a `$type` key, so the raw error points at a path the
        // document does not contain. The re-issue keeps the code and the legal-name
        // list, and names the offending key and value in the terms the author wrote
        // them — which is the whole reason this fixture is in the corpus.
        let entryTone (key: string) (v: Json) : Result<string * ToneVariant, DecodeError> =
            let entryPath = path + "." + key

            match decodeTone entryPath v with
            | Ok t -> Ok(key, t)
            | Error e when e.Code = DecodeErrorCode.toString DecodeErrorCode.UNKNOWN_DU_CASE ->
                let got =
                    match v with
                    | JString s -> s
                    | _ -> ""

                err
                    DecodeErrorCode.UNKNOWN_DU_CASE
                    entryPath
                    (sprintf "tone-map value '%s' for '%s' is not a ToneVariant" got key)
                    (Some toneVariantNames)
            // A non-string value (a number, an object) is a WRONG_TYPE from
            // `decodeTone` and already reports at the right path.
            | Error e -> Error e

        fields
        |> Map.toList
        |> traverse (fun (k, v) -> entryTone k v)
        |> Result.map Map.ofList

/// The shared body of the canonical `TonedPill` case and the `Pill`-tagged §16
/// shorthand below — one reader, so the two spellings cannot drift apart in what
/// they accept.
let private decodeTonedPill (path: string) (fields: Map<string, Json>) : Result<CellKindErased<'Msg>, DecodeError> =
    let fieldR =
        requireField path fields "field" "TonedPill row-field name (drives the label and the map key)"
        |> Result.bind (requireString (path + ".field"))

    let mapR =
        // Field aliases: `toneMap` / `tones` — `map` is the shortest honest name for
        // a value→tone dictionary and the least descriptive one.
        requireFieldAliased path fields "map" [ "toneMap"; "tones" ] "TonedPill value→ToneVariant map"
        |> Result.bind (decodeToneMap (path + ".map"))

    // `default` is omitted-when-`ToneVariant.Default` (Phase 460); restore the
    // identity on absence.
    let defaultR =
        match tryField fields "default" with
        | None -> Ok ToneVariant.Default
        | Some v -> decodeTone (path + ".default") v

    match fieldR, mapR, defaultR with
    | Ok field, Ok toneMap, Ok defaultTone -> Ok(CellKindErased.TonedPill(field, toneMap, defaultTone))
    | Error e, _, _
    | _, Error e, _
    | _, _, Error e -> Error e

/// Phase 3363 (D107) — shared decoder for the four optional row-field predicate
/// members on `CellKindErased.Button` and `ButtonGroupItem`. Refuses empty or
/// whitespace-only field names (`whenField`, `disabledField`, `labelField`) and
/// refuses `whenEquals` when `whenField` is absent (`whenEquals: ""` with a valid
/// `whenField` is permitted).
let private decodeRowButtonPredicates
    (path: string)
    (fields: Map<string, Json>)
    : Result<string option * string option * string option * string option, DecodeError> =
    let decodeOptNonBlank (name: string) =
        match tryField fields name with
        | None -> Ok None
        | Some v ->
            requireString (path + "." + name) v
            |> Result.bind (fun s ->
                if String.IsNullOrWhiteSpace s then
                    wrongType (path + "." + name) "a non-empty field name string"
                else
                    Ok(Some s))

    let wfR = decodeOptNonBlank "whenField"

    let weR =
        match tryField fields "whenEquals" with
        | None -> Ok None
        | Some v -> requireString (path + ".whenEquals") v |> Result.map Some

    let dfR = decodeOptNonBlank "disabledField"
    let lfR = decodeOptNonBlank "labelField"

    match wfR, weR, dfR, lfR with
    | Error e, _, _, _ -> Error e
    | _, Error e, _, _ -> Error e
    | _, _, Error e, _ -> Error e
    | _, _, _, Error e -> Error e
    | Ok wf, Ok we, Ok df, Ok lf ->
        if we.IsSome && wf.IsNone then
            wrongType (path + ".whenEquals") "whenField to be present alongside whenEquals"
        else
            Ok(wf, we, df, lf)

let private decodeCellKindErased
    (columnField: string option)
    (path: string)
    (j: Json)
    : Result<CellKindErased<'Msg>, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        match requireDiscriminator path fields with
        | Error e -> Error e
        | Ok "Text" -> Ok CellKindErased.Text
        | Ok "Numeric" -> Ok CellKindErased.Numeric
        | Ok "Date" -> Ok CellKindErased.Date
        // The interactive closure slots are OPTIONS since the swap — decode
        // maps wire presence (the `"<closure>"` sentinel) to `Some` no-op so
        // re-encode stays byte-identical, and absence to `None`.
        | Ok "Editable" ->
            Ok(CellKindErased.Editable(tryField fields "onEdit" |> Option.map (fun _ -> fun _ -> Action.Chain [])))
        | Ok "Checkbox" ->
            Ok(
                CellKindErased.Checkbox(
                    (fun _ -> false),
                    tryField fields "onToggle" |> Option.map (fun _ -> fun _ -> Action.Chain [])
                )
            )
        | Ok "Button" ->
            requireField path fields "label" "button TextSource label"
            |> Result.bind (decodeTextSource (path + ".label"))
            |> Result.bind (fun label ->
                decodeRowButtonPredicates path fields
                |> Result.map (fun (wf, we, df, lf) ->
                    CellKindErased.Button(
                        label,
                        tryField fields "onClick" |> Option.map (fun _ -> fun _ -> Action.Chain []),
                        wf,
                        we,
                        df,
                        lf
                    )))
        | Ok "ButtonGroup" ->
            requireField path fields "buttons" "button-group list"
            |> Result.bind (fun v -> requireArray (path + ".buttons") v)
            |> Result.bind (fun xs ->
                traverseIndexed
                    (fun i item ->
                        let p = sprintf "%s.buttons[%d]" path i

                        match requireObject p item with
                        | Error e -> Error e
                        | Ok bf ->
                            requireField p bf "label" "button TextSource label"
                            |> Result.bind (decodeTextSource (p + ".label"))
                            |> Result.bind (fun label ->
                                decodeRowButtonPredicates p bf
                                |> Result.map (fun (wf, we, df, lf) ->
                                    { Label = label
                                      OnClick =
                                        tryField bf "onClick"
                                        |> Option.map (fun _ -> fun (_: Row) -> Action.Chain [])
                                      WhenField = wf
                                      WhenEquals = we
                                      DisabledField = df
                                      LabelField = lf }
                                    : ButtonGroupItem<'Msg>)))
                    xs)
            |> Result.map CellKindErased.ButtonGroup
        | Ok "Link" ->
            Ok(CellKindErased.Link((fun _ -> closureSentinel), (fun _ -> TextSource.Literal closureSentinel)))
        // Lenient-ingest (WIRE_FORMAT.md §16, Phase 750): `Pill` is the WORD for the
        // thing, so a declarative tone rule arrives tagged `Pill` more often than
        // tagged `TonedPill`. Before this phase that document decoded as a closure
        // pill and threw `field`/`map` on the floor — the author's whole intent gone,
        // silently, with no error to notice. Presence of a tone map is the
        // unambiguous tell (a closure `Pill` has no such key), so route it.
        | Ok "Pill" when
            [ "map"; "toneMap"; "tones" ]
            |> List.exists (fun k -> (tryField fields k).IsSome)
            ->
            decodeTonedPill path fields
        | Ok "Pill" ->
            Ok(CellKindErased.Pill((fun _ -> TextSource.Literal closureSentinel), (fun _ -> ToneVariant.Default)))
        | Ok "TonedPill" -> decodeTonedPill path fields
        | Ok "Progress" ->
            // Phase 425 / cat:Fuaran.UI.ProgressFieldCell (2026-08-10) — the
            // field-driven fraction. A decoded `Progress` cell in a column that
            // carries `field` derives its per-row fill from that row property
            // (clamped to 0..1; missing / non-numeric → 0, never a throw),
            // ending the silent zero-fill class: before this, EVERY wire
            // `Progress` cell rendered an empty bar regardless of the data —
            // rubric-demanded + repair-proof evidence in the eval suite's
            // 627-repair-escalation-20260809.md. No new wire key: the driver
            // is the column-level `field` the Phase 425 core shipped. A
            // columnless (node-context) or fieldless `Progress` keeps the
            // inert placeholder; native-host closures never pass through
            // decode, so closure-authored grids are untouched.
            let fraction: Row -> float =
                match columnField with
                | Some field ->
                    fun row ->
                        match Map.tryFind field row with
                        | Some v ->
                            let f =
                                match v with
                                | :? float as x -> x
                                | :? int as i -> float i
                                | _ -> 0.0

                            max 0.0 (min 1.0 f)
                        | None -> 0.0
                | None -> fun _ -> 0.0

            Ok(
                CellKindErased.Progress(
                    fraction,
                    tryField fields "labelFn"
                    |> Option.map (fun _ -> fun _ -> TextSource.Literal closureSentinel)
                )
            )
        | Ok "Custom" -> Ok(CellKindErased.Custom(fun _ -> placeholderClosureNode))
        | Ok s ->
            unknownDuCase
                path
                s
                "Text | Numeric | Date | Editable | Checkbox | Button | ButtonGroup | Link | Pill | TonedPill | Progress | Custom"

/// Phase 863 — decode-time didactics for the grid-behaviour family's NEAR
/// MISSES (Phase 860's charter, its rejected-spellings deliverable).
///
/// Every shape below decoded SILENTLY before this: rule 2 tolerates unknown
/// keys, so a model that reached for the wrong name got a tree that decoded,
/// validated and rendered while the declaration did nothing. That is the
/// fake-affordance failure in a new guise — the very class the charter's rule
/// exists to foreclose — and tolerance is what hid it.
///
/// The narrowing is deliberate and bounded: an ENUMERATED set of names, each
/// with an unambiguous canonical form to name. Rule 2's tolerance is preserved
/// for everything else, which is what keeps it a didactic rather than a
/// tightening. A name is only admitted here when accepting it would require
/// GUESSING (`currentPage` as a literal position is not something the
/// vocabulary can express at all) or when it is a rejected charter spelling.
let private nearMiss (path: string) (found: string) (canonical: string) : Result<'a, DecodeError> =
    err
        DecodeErrorCode.WRONG_TYPE
        (path + "." + found)
        (sprintf "'%s' is not part of the grid vocabulary — it would be ignored, not honoured" found)
        (Some canonical)

/// Check an enumerated near-miss set, returning the first hit's didactic.
let private checkNearMisses
    (path: string)
    (fields: Map<string, Json>)
    (candidates: (string * string) list)
    : Result<unit, DecodeError> =
    candidates
    |> List.choose (fun (name, canonical) ->
        match tryField fields name with
        | Some _ -> Some(nearMiss path name canonical)
        | None -> None)
    // Every near miss present is its own defect (WIRE_FORMAT §29.1), so each
    // is constructed (`List.choose` is eager); the first is returned.
    |> List.tryHead
    |> Option.defaultValue (Ok())

let private decodeColumnErased (path: string) (j: Json) : Result<ColumnErased<'Msg>, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        // Phase 460 — `format` / `width` omitted-when-default (`CellFormat.None` /
        // `ColumnWidth.Auto`); restore the identity default on absence (read-compat
        // for explicit values). The `width` seam was masked in the 422 data because
        // decode stops at the first error — same seam, swept here.
        let formatR =
            match tryField fields "format" with
            | None -> Ok CellFormat.None
            | Some v -> decodeCellFormat (path + ".format") v

        let fieldR =
            match tryField fields "field" with
            | None -> Ok None
            | Some fJ -> requireString (path + ".field") fJ |> Result.map Some

        let kindR =
            // Field alias: type — the universal JSON prior for a column's kind.
            // The column-level `field` rides into the kind decode so field-driven
            // cell kinds (Phase 425 / cat:Fuaran.UI.ProgressFieldCell — `Progress`
            // first) can synthesize their row projection at decode time.
            requireFieldAliased path fields "kind" [ "type" ] "CellKindErased"
            |> Result.bind (fun kJ ->
                let columnField =
                    match fieldR with
                    | Ok f -> f
                    | Error _ -> None

                decodeCellKindErased columnField (path + ".kind") kJ)

        let labelR =
            // Field aliases: header/title — the react-table / antd prior.
            requireFieldAliased path fields "label" [ "header"; "title" ] "column label string"
            |> Result.bind (requireString (path + ".label"))

        // Phase 861 — per-column sort narrowing (Phase 860's charter rule: a
        // column flag narrows a behaviour, never widens it). Absent = inherit.
        let sortableR =
            match tryField fields "sortable" with
            | None -> Ok None
            | Some sJ -> requireBool (path + ".sortable") sJ |> Result.map Some

        // Phase 863 — the column's one near miss. `readOnly` is what a model
        // reaches for when it means the opposite of editable, and the census
        // row named it directly ("no explicit `readOnly`/`editable:false` is
        // declared"). It is NOT aliased to `editable: false`: an inverting
        // alias silently flips a boolean's sense, and a wrong guess there makes
        // a read-only column editable.
        let colNearMissR =
            checkNearMisses
                path
                fields
                [ "readOnly", "editable: false — the column flag NARROWS the grid's editable capability" ]

        // Phase 863 — per-column editability narrowing; absent inherits the
        // grid-level flag.
        let colEditableR =
            match tryField fields "editable" with
            | None -> Ok None
            | Some eJ -> requireBool (path + ".editable") eJ |> Result.map Some

        let widthR =
            match tryField fields "width" with
            | None -> Ok ColumnWidth.Auto
            | Some v -> decodeColumnWidth (path + ".width") v

        // Phase 425 — `value` (closure) and `field` (declarative) are sibling optional slots. A present
        // `"value":"<closure>"` decodes to `Some` placeholder (the closure "wins" — renders Empty, same
        // dead behaviour as before); an absent value → `None`, and `field` (if present) drives the
        // row-field projection so the cell renders data with zero host code.
        let value =
            match tryField fields "value" with
            | Some _ -> Some(fun (_: Row) -> CellValue.Empty)
            | None -> None

        match formatR, kindR, labelR, widthR, fieldR, sortableR, colEditableR, colNearMissR with
        | Ok format, Ok kind, Ok label, Ok width, Ok field, Ok sortable, Ok colEditable, Ok() ->
            Ok
                { Label = label
                  Value = value
                  Field = field
                  Sortable = sortable
                  Editable = colEditable
                  Format = format
                  Kind = kind
                  Width = width }
        | Error e, _, _, _, _, _, _, _
        | _, Error e, _, _, _, _, _, _
        | _, _, Error e, _, _, _, _, _
        | _, _, _, Error e, _, _, _, _
        | _, _, _, _, Error e, _, _, _
        | _, _, _, _, _, Error e, _, _
        | _, _, _, _, _, _, Error e, _
        | _, _, _, _, _, _, _, Error e -> Error e

/// Phase 801 — `"asc"` / `"desc"`, closed. A value outside the pair is an
/// `UNKNOWN_DU_CASE` (the bare-string-enum convention `decodeLiveRegion` sets),
/// never a silent fallback to ascending: an unrecognised direction is an emitter
/// defect the author can fix, and quietly picking one hides it.
let private decodeSortDirection (path: string) (j: Json) : Result<SortDirection, DecodeError> =
    match j with
    | JString "asc" -> Ok SortDirection.Asc
    | JString "desc" -> Ok SortDirection.Desc
    | JString s -> unknownEnumCase path s "asc | desc"
    | _ -> wrongType path "JSON string (SortDirection)"

/// Phase 801 — the `{column, direction}` initial-order declaration. `column` is a
/// NON-NEGATIVE index into `headers`; a negative (or non-numeric) index is a
/// `WRONG_TYPE`, which is also what the published schema's `minimum: 0` says, so
/// the two expressions of the contract agree.
///
/// An index PAST the end of `headers` is deliberately NOT rejected here: the
/// decoder validates one object at a time and the header list is a sibling field,
/// so the cross-field check belongs to the pre-emit validator, not the codec. A
/// host that cannot resolve the column renders the authored order.
let private decodeDefaultSort (path: string) (j: Json) : Result<DefaultSort, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let columnR =
            match requireField path fields "column" "non-negative header index" with
            | Error e -> Error e
            | Ok v ->
                match v with
                | JNumber n when n >= 0.0 && n = floor n -> Ok(int n)
                | _ -> wrongType (path + ".column") "JSON number (non-negative integer header index)"

        let directionR =
            match requireField path fields "direction" "asc | desc" with
            | Error e -> Error e
            | Ok v -> decodeSortDirection (path + ".direction") v

        match columnR, directionR with
        | Ok column, Ok direction ->
            Ok
                { Column = column
                  Direction = direction }
        | Error e, _
        | _, Error e -> Error e

/// Phase 2592 — one cited cell. The coordinates are read as the header index is, and a row
/// or column naming no cell is refused against the rows they address (WIRE_FORMAT.md §3.6.33).
let private decodeTableCitation
    (rows: TextSource list list)
    (path: string)
    (j: Json)
    : Result<TableCitation, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let coordinate (name: string) (expected: string) =
            requireField path fields name expected
            |> Result.bind (fun v ->
                match v with
                | JNumber n when n >= 0.0 && n = floor n -> Ok(int n)
                | _ -> wrongType (path + "." + name) ("JSON number (" + expected + ")"))

        let rowR =
            coordinate "row" "non-negative row index"
            |> Result.bind (fun row ->
                if row < List.length rows then
                    Ok row
                else
                    wrongType (path + ".row") "a row index this table has")

        let columnR =
            coordinate "column" "non-negative column index"
            |> Result.bind (fun column ->
                match rowR with
                | Ok row when column >= List.length (List.item row rows) ->
                    wrongType (path + ".column") "a column index the cited row has"
                | _ -> Ok column)

        let referenceR =
            requireField path fields "reference" "citation reference"
            |> Result.bind (requireString (path + ".reference"))

        let labelR =
            match tryField fields "label" with
            | None -> Ok None
            | Some v -> decodeTextSource (path + ".label") v |> Result.map Some

        match rowR, columnR, referenceR, labelR with
        | Error e, _, _, _
        | _, Error e, _, _
        | _, _, Error e, _
        | _, _, _, Error e -> Error e
        | Ok row, Ok column, Ok reference, Ok label ->
            Ok
                { Column = column
                  Label = label
                  Reference = reference
                  Row = row }

let private decodeTableCitations
    (rows: TextSource list list)
    (path: string)
    (j: Json)
    : Result<TableCitation list, DecodeError> =
    requireArray path j
    |> Result.bind (fun els ->
        if List.isEmpty els then
            wrongType path "a non-empty citation list, or no member at all"
        else
            traverseIndexed (fun i el -> decodeTableCitation rows (sprintf "%s[%d]" path i) el) els)
    |> Result.bind (fun citations ->
        let cells = citations |> List.map (fun c -> c.Row, c.Column)

        match cells |> List.countBy id |> List.tryFind (fun (_, n) -> n > 1) with
        | Some(cell, _) ->
            let at = cells |> List.findIndexBack ((=) cell)
            wrongType (sprintf "%s[%d]" path at) "a cell no other citation in this list names"
        | None -> Ok citations)

/// Phase 2549 (D105) — decode one `RowAction` (`label` + `action`).
let private decodeRowActionAs<'Msg>
    (message: string -> Result<'Msg, DecodeError>)
    (path: string)
    (j: Json)
    : Result<RowAction<'Msg>, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let labelR =
            requireField path fields "label" "TextSource"
            |> Result.bind (decodeTextSource (path + ".label"))

        let actionR =
            requireField path fields "action" "Action"
            |> Result.bind (decodeActionAs message (path + ".action"))

        match labelR, actionR with
        | Ok label, Ok action -> Ok { Action = action; Label = label }
        | Error e, _
        | _, Error e -> Error e

let private decodeRowActionsAs<'Msg>
    (message: string -> Result<'Msg, DecodeError>)
    (rows: TextSource list list)
    (path: string)
    (j: Json)
    : Result<RowAction<'Msg> list, DecodeError> =
    requireArray path j
    |> Result.bind (fun els ->
        if List.length els <> List.length rows then
            wrongType path "one rowAction entry per row in staticRows.rows"
        else
            traverseIndexed (fun i el -> decodeRowActionAs message (sprintf "%s[%d]" path i) el) els)

/// Phase 393 — decode the `{headers, rows}` static-rows object of a read-only grid
/// (also the shape the legacy `Table` decode-upgrade reads). Cells are `TextSource`.
///
/// Phase 801 — plus the two optional sort-intent slots. Both absent ⇒ the returned
/// record is the pre-801 shape and re-encodes byte-identically.
///
/// Phase 2549 (D105) — plus optional `rowAction` (one `RowAction` per row in `rows`).
let private decodeStaticRowsAs<'Msg>
    (message: string -> Result<'Msg, DecodeError>)
    (path: string)
    (j: Json)
    : Result<StaticRows<'Msg>, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let headersR =
            match requireField path fields "headers" "header TextSource list" with
            | Error e -> Error e
            | Ok v ->
                match requireArray (path + ".headers") v with
                | Error e -> Error e
                | Ok xs -> traverseIndexed (fun i item -> decodeTextSource (sprintf "%s.headers[%d]" path i) item) xs

        let rowsR =
            match requireField path fields "rows" "row list" with
            | Error e -> Error e
            | Ok v ->
                match requireArray (path + ".rows") v with
                | Error e -> Error e
                | Ok rows ->
                    traverseIndexed
                        (fun i row ->
                            let p = sprintf "%s.rows[%d]" path i

                            match requireArray p row with
                            | Error e -> Error e
                            | Ok cells ->
                                traverseIndexed (fun j cell -> decodeTextSource (sprintf "%s[%d]" p j) cell) cells)
                        rows

        let sortableR =
            match tryField fields "sortable" with
            | None -> Ok None
            | Some v -> requireBool (path + ".sortable") v |> Result.map Some

        let defaultSortR =
            match tryField fields "defaultSort" with
            | None -> Ok None
            | Some v -> decodeDefaultSort (path + ".defaultSort") v |> Result.map Some

        // Phase 2592 — read against the rows, so a bad row list is reported first.
        let citationsR =
            match tryField fields "citations", rowsR with
            | None, _ -> Ok []
            | Some v, Ok rows -> decodeTableCitations rows (path + ".citations") v
            | Some _, Error e -> Error e

        // Phase 2549 (D105) — read against the rows, so a bad row list is reported first.
        let rowActionR =
            match tryField fields "rowAction", rowsR with
            | None, _ -> Ok None
            | Some v, Ok rows -> decodeRowActionsAs message rows (path + ".rowAction") v |> Result.map Some
            | Some _, Error e -> Error e

        match citationsR, headersR, rowActionR, rowsR, sortableR, defaultSortR with
        | Ok citations, Ok headers, Ok rowAction, Ok rows, Ok sortable, Ok defaultSort ->
            Ok
                { Citations = citations
                  DefaultSort = defaultSort
                  Headers = headers
                  RowAction = rowAction
                  Rows = rows
                  Sortable = sortable }
        | Error e, _, _, _, _, _
        | _, Error e, _, _, _, _
        | _, _, Error e, _, _, _
        | _, _, _, Error e, _, _
        | _, _, _, _, Error e, _
        | _, _, _, _, _, Error e -> Error e

let private decodeStaticRows (path: string) (j: Json) : Result<StaticRows<obj>, DecodeError> =
    decodeStaticRowsAs (fun _ -> Ok(box closureSentinel)) path j

let private decodeGridSpec (path: string) (j: Json) : Result<GridSpec<obj>, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let columnsR =
            match requireField path fields "columns" "column list" with
            | Error e -> Error e
            | Ok v ->
                match requireArray (path + ".columns") v with
                | Error e -> Error e
                | Ok xs -> traverseIndexed (fun i item -> decodeColumnErased (sprintf "%s.columns[%d]" path i) item) xs

        let editableR =
            match tryField fields "editable" with // 0.2.0 omitted-when-false
            | None -> Ok false
            | Some v -> requireBool (path + ".editable") v

        // Phase 934 — `reorderable`, the same omitted-when-false convention as
        // `editable` directly above (and the same IDL spelling: omit-at-false).
        let reorderableR =
            match tryField fields "reorderable" with
            | None -> Ok false
            | Some v -> requireBool (path + ".reorderable") v

        // Phase 1473 — the two print-break declarations, the same
        // omitted-when-false convention again. A wrong-typed flag is REFUSED
        // here, exactly as it is on the generated arm — never coerced.
        let keepRowsTogetherR =
            match tryField fields "keepRowsTogether" with
            | None -> Ok false
            | Some v -> requireBool (path + ".keepRowsTogether") v

        let repeatHeaderR =
            match tryField fields "repeatHeader" with
            | None -> Ok false
            | Some v -> requireBool (path + ".repeatHeader") v

        // Phase 1125 — the export affordance, the same omitted-when-false
        // convention once more, and refused rather than coerced for the same
        // reason: absence is the only spelling of "not declared", so a
        // wrong-typed flag is an emitter saying something it cannot mean.
        let exportableR =
            match tryField fields "exportable" with
            | None -> Ok false
            | Some v -> requireBool (path + ".exportable") v

        let sourceR =
            requireFieldAliased path fields "source" [ "data"; "rows" ] "Binding<Row seq> Source"
            |> Result.bind (decodeRowSeq (path + ".source"))

        let onRowClickR: Result<(Row -> Action<obj>) option, DecodeError> =
            match tryField fields "onRowClick" with
            | None -> Ok None
            | Some _ -> Ok(Some(fun _ -> Action.Chain []))

        // Phase 425 — `rowKey` (closure) + `rowKeyField` (declarative) are sibling optional slots.
        let rowKey =
            match tryField fields "rowKey" with
            | Some _ -> Some(fun (_: Row) -> closureSentinel)
            | None -> None

        let rowKeyFieldR =
            match tryField fields "rowKeyField" with
            | None -> Ok None
            | Some fJ -> requireString (path + ".rowKeyField") fJ |> Result.map Some

        // Phase 818 — the grid-sort header affordance: `sortStateKey` names the
        // State key carrying the sort descriptor `{column, direction}` a
        // data-bound grid's runtime sorts by (and whose headers write it).
        let sortStateKeyR =
            match tryField fields "sortStateKey" with
            | None -> Ok None
            | Some fJ -> requireString (path + ".sortStateKey") fJ |> Result.map Some

        // Phase 862 — declarative pagination, the same rule applied to the page
        // position: `pageStateKey` names the State key carrying `{"page": N}`
        // (1-based) and `pageSize` how many rows a page holds. The pager that
        // writes the key is renderer-owned, so nothing here decodes a control.
        // A page of zero or fewer rows names no page at all, and the slice it
        // implies is either empty or divergent. Refused here and by the schema's
        // `minimum: 1`, mirroring how 801's `defaultSort.column` is refused in
        // both places at once.
        let pageSizeR =
            match tryField fields "pageSize" with
            | None -> Ok None
            | Some fJ -> decodePageSize (path + ".pageSize") fJ |> Result.map Some

        // Phase 861 — the bound path's declared INITIAL order, reusing the
        // `DefaultSort` record and field name `staticRows` already carries
        // (Phase 801). Same behaviour, same spelling — no twin record.
        let defaultSortR =
            match tryField fields "defaultSort" with
            | None -> Ok None
            | Some v -> decodeDefaultSort (path + ".defaultSort") v |> Result.map Some

        // Phase 863 — the grid's near misses, each naming the canonical form.
        // Four shapes: three the census recorded models reaching for, and one
        // the charter rejected by design (O1-C, the nested `behaviour` record).
        //
        // `currentPage` / `page` / `pageIndex` are the sharpest of them. The
        // census row reads "the DataGrid's source Query carries no
        // page/currentPage reference", and a model emitting a LITERAL page
        // number is asking for something the vocabulary cannot express at all —
        // the position lives in state so a control can move it. Accepting it
        // would mean guessing; ignoring it is what produced the ×11
        // fake-affordance cluster.
        let gridNearMissR =
            checkNearMisses
                path
                fields
                [ "currentPage",
                  "pageStateKey — the page POSITION lives in State as {\"page\": N} so the pager can move it; a literal page number is not expressible"
                  "page",
                  "pageStateKey — the page POSITION lives in State as {\"page\": N} so the pager can move it; a literal page number is not expressible"
                  "pageIndex",
                  "pageStateKey — the page POSITION lives in State as {\"page\": N}, 1-based (not a zero-based index)"
                  "sortable",
                  "sortStateKey on the grid + sortable on each COLUMN — grid-wide sortable is the staticRows spelling; a data-bound grid narrows per column"
                  "onEdit",
                  "editStateKey — the edit DESTINATION is a State key on the grid; onEdit is a per-cell host closure and carries no destination across the wire"
                  "behaviour",
                  "sibling fields on the grid (sortStateKey / pageStateKey / pageSize / editStateKey / defaultSort) — grid behaviour is not a nested record"
                  "behavior",
                  "sibling fields on the grid (sortStateKey / pageStateKey / pageSize / editStateKey / defaultSort) — grid behaviour is not a nested record"
                  // Phase 1125 — the export affordance's own near miss. `export`
                  // is the spelling a model reaches for, and naming the
                  // canonical one is cheaper than letting the flag be dropped:
                  // a silently ignored `export: true` is the fake-affordance
                  // shape arriving through the decoder instead of the tree.
                  "export", "exportable — the grid's export affordance is a boolean named exportable"
                  "exportable_csv",
                  "exportable — the format is the renderer's, not the document's; the flag names the affordance only"
                  "downloadable", "exportable — the grid's export affordance is a boolean named exportable" ]

        // Phase 863 — the declared edit destination. Absent keeps Phase 663's
        // shipped write-back-to-source behaviour exactly.
        let editStateKeyR =
            match tryField fields "editStateKey" with
            | None -> Ok None
            | Some eJ -> requireString (path + ".editStateKey") eJ |> Result.map Some

        // Phase 2750 — the edit record key. A per-object codec judges no relation
        // between siblings, so whether it names the destination, or whether the
        // destination is the grid's own `State` source, is pre-emit validation's
        // (FUARAN-allocated Error and Warning), exactly as `transferInKey` is.
        let editOpKeyR =
            match tryField fields "editOpKey" with
            | None -> Ok None
            | Some eJ -> requireString (path + ".editOpKey") eJ |> Result.map Some

        let pageStateKeyR =
            match tryField fields "pageStateKey" with
            | None -> Ok None
            | Some fJ -> requireString (path + ".pageStateKey") fJ |> Result.map Some

        // Phase 1123 — the cross-container transfer pair. Both name the SAME
        // State key from the two sides: `transferOutKey` says this grid may
        // release rows onto it, `transferInKey` that it accepts rows arriving
        // on it. Two independent optional strings here, because a per-object
        // codec judges no relation between siblings — whether any grid in the
        // tree declares the other end is a whole-tree question and belongs to
        // pre-emit validation (FUARAN129), exactly as `pageSize` without
        // `pageStateKey` does.
        let transferInKeyR =
            match tryField fields "transferInKey" with
            | None -> Ok None
            | Some fJ -> requireString (path + ".transferInKey") fJ |> Result.map Some

        let transferOutKeyR =
            match tryField fields "transferOutKey" with
            | None -> Ok None
            | Some fJ -> requireString (path + ".transferOutKey") fJ |> Result.map Some

        // Phase 1892 — the row window and the declared total. `windowStateKey`
        // names the State key carrying `{"offset": N, "count": M}`; the
        // descriptor itself is State, validated by the reader and never by the
        // codec (a malformed one is "no window", §3.6 grid behaviour). `rowTotal`
        // is a `Binding<int>` — whether it is READ depends on the source shape,
        // a relation between siblings a per-object codec does not judge.
        let windowStateKeyR =
            match tryField fields "windowStateKey" with
            | None -> Ok None
            | Some fJ -> requireString (path + ".windowStateKey") fJ |> Result.map Some

        let rowTotalR =
            match tryField fields "rowTotal" with
            | None -> Ok None
            | Some tJ -> decodeBindingInt (path + ".rowTotal") tJ |> Result.map Some

        // Phase 393 — the static read-only mode. `staticRows` (optional, omitted for a
        // data-bound grid so existing fixtures stay byte-identical) carries the retired
        // `Table`'s `TextSource` header/row matrix; when present the renderer emits static
        // `<table>` markup from it. `decodeStaticRows` reads the `{headers, rows}` object.
        let staticRowsR: Result<StaticRows<obj> option, DecodeError> =
            match tryField fields "staticRows" with
            | None -> Ok None
            | Some sJ -> decodeStaticRows (path + ".staticRows") sJ |> Result.map Some

        // Phase 3340 (D117) — hierarchical expandable multi-column treegrid fields.
        // `parentKeyField` must be a non-blank string, requires a non-blank `rowKeyField`,
        // and must differ from `rowKeyField`. `expandedStateKey` must be a non-blank
        // string outside the host-reserved `host.` prefix.
        let parentKeyFieldR =
            match tryField fields "parentKeyField" with
            | None -> Ok None
            | Some pJ ->
                requireString (path + ".parentKeyField") pJ
                |> Result.bind (fun s ->
                    if String.IsNullOrWhiteSpace s then
                        wrongType (path + ".parentKeyField") "non-empty JSON string"
                    else
                        Ok(Some s))

        let expandedStateKeyR =
            match tryField fields "expandedStateKey" with
            | None -> Ok None
            | Some kJ ->
                requireString (path + ".expandedStateKey") kJ
                |> Result.bind (fun key ->
                    if String.IsNullOrWhiteSpace key then
                        wrongType (path + ".expandedStateKey") "a non-empty stateKey string"
                    elif Fuaran.UI.StateKeyPolicy.isHostReserved key then
                        wrongType (path + ".expandedStateKey") "a stateKey outside the host-reserved 'host.' prefix"
                    else
                        Ok(Some key))

        match
            columnsR,
            editableR,
            sourceR,
            onRowClickR,
            rowKeyFieldR,
            sortStateKeyR,
            pageSizeR,
            pageStateKeyR,
            defaultSortR,
            editStateKeyR,
            staticRowsR,
            gridNearMissR
        with
        | Ok columns,
          Ok editable,
          Ok source,
          Ok onRowClick,
          Ok rowKeyField,
          Ok sortStateKey,
          Ok pageSize,
          Ok pageStateKey,
          Ok defaultSort,
          Ok editStateKey,
          Ok staticRows,
          Ok() ->
            // Phase 1473 — the print-break pair joins `reorderable`'s trailing
            // bind rather than the twelve-way tuple above, which is already at
            // the limit an F# tuple pattern stays readable at. The order is the
            // declaration order, so the FIRST wrong-typed flag is the one
            // reported, matching the generated arm exactly.
            editOpKeyR
            |> Result.bind (fun editOpKey ->
                reorderableR
                |> Result.bind (fun reorderable ->
                    transferInKeyR
                    |> Result.bind (fun transferInKey ->
                        transferOutKeyR
                        |> Result.bind (fun transferOutKey ->
                            keepRowsTogetherR
                            |> Result.bind (fun keepRowsTogether ->
                                repeatHeaderR
                                |> Result.bind (fun repeatHeader ->
                                    exportableR
                                    |> Result.bind (fun exportable ->
                                        windowStateKeyR
                                        |> Result.bind (fun windowStateKey ->
                                            rowTotalR
                                            |> Result.bind (fun rowTotal ->
                                                parentKeyFieldR
                                                |> Result.bind (fun parentKeyField ->
                                                    expandedStateKeyR
                                                    |> Result.bind (fun expandedStateKey ->
                                                        match parentKeyField, rowKeyField with
                                                        | Some _, None ->
                                                            wrongType
                                                                (path + ".parentKeyField")
                                                                "DataGrid 'parentKeyField' requires a non-empty 'rowKeyField'"
                                                        | Some _, Some rk when String.IsNullOrWhiteSpace rk ->
                                                            wrongType
                                                                (path + ".parentKeyField")
                                                                "DataGrid 'parentKeyField' requires a non-empty 'rowKeyField'"
                                                        | Some pk, Some rk when pk = rk ->
                                                            wrongType
                                                                (path + ".parentKeyField")
                                                                "DataGrid 'parentKeyField' must differ from 'rowKeyField'"
                                                        | _ ->
                                                            Ok
                                                                { Source = source
                                                                  RowKey = rowKey
                                                                  RowKeyField = rowKeyField
                                                                  SortStateKey = sortStateKey
                                                                  PageSize = pageSize
                                                                  PageStateKey = pageStateKey
                                                                  DefaultSort = defaultSort
                                                                  EditStateKey = editStateKey
                                                                  Columns = columns
                                                                  OnRowClick = onRowClick
                                                                  Editable = editable
                                                                  EditOpKey = editOpKey
                                                                  Reorderable = reorderable
                                                                  TransferInKey = transferInKey
                                                                  TransferOutKey = transferOutKey
                                                                  KeepRowsTogether = keepRowsTogether
                                                                  RepeatHeader = repeatHeader
                                                                  Exportable = exportable
                                                                  WindowStateKey = windowStateKey
                                                                  RowTotal = rowTotal
                                                                  StaticRows = staticRows
                                                                  ParentKeyField = parentKeyField
                                                                  ExpandedStateKey = expandedStateKey })))))))))))
        | Error e, _, _, _, _, _, _, _, _, _, _, _
        | _, Error e, _, _, _, _, _, _, _, _, _, _
        | _, _, Error e, _, _, _, _, _, _, _, _, _
        | _, _, _, Error e, _, _, _, _, _, _, _, _
        | _, _, _, _, Error e, _, _, _, _, _, _, _
        | _, _, _, _, _, Error e, _, _, _, _, _, _
        | _, _, _, _, _, _, Error e, _, _, _, _, _
        | _, _, _, _, _, _, _, Error e, _, _, _, _
        | _, _, _, _, _, _, _, _, Error e, _, _, _
        | _, _, _, _, _, _, _, _, _, Error e, _, _
        | _, _, _, _, _, _, _, _, _, _, Error e, _
        | _, _, _, _, _, _, _, _, _, _, _, Error e -> Error e

/// A chart's data-addressed annotation (Phase 1490, §4l of
/// `docs/CHARTS-DRAWING-PRIMITIVE-DESIGN.md`). One closed `$type`-discriminated
/// union: `ReferenceLine` today, further members as further cases.
///
/// THE VALUE MUST BE FINITE, and that is a slot-specific NARROWING of §7 rather
/// than a disagreement with it. §7 admits the quoted `"NaN"` / `"Infinity"` /
/// `"-Infinity"` sentinels at every float slot, and `requireFloat` reads them —
/// the widening is deliberate and stays. But a reference line addresses a place
/// on the VALUE AXIS, and a non-finite value names no such place: it would enter
/// the domain computation, take `niceDomain` to NaN, and put every gridline,
/// tick and mark on the chart at a NaN coordinate. So the picture is not merely
/// wrong at the annotation, it is wrong everywhere, and nothing downstream can
/// recover it. Refusing at the wire boundary is the same posture Core's columnar
/// codec already takes for a non-finite `Float` cell, and the same shape
/// `reject-daterange-unordered` takes for the ordered-pair rule: `WRONG_TYPE` at
/// the offending slot, with the message naming the rule and the fix.
/// An annotation's X ADDRESS (Phase 1491, §4l "The three addressing forms").
/// Two cases, matching the two forms the x axis already distinguishes: a
/// `Category` key on a band axis, an ISO-8601 `Date` under `XScale = Temporal`.
///
/// THE DATE MUST BE A DATE, and this refusal is the twin of `ReferenceLine`'s
/// finite-value narrowing rather than a new posture. The lowering's calendar is
/// deliberately TOTAL — an unparseable x CELL reads as 1970-01-01, because
/// FUARAN097 makes a non-date COLUMN loud upstream and refusing per-cell would
/// be worse. An annotation has no column to be loud about: the string is
/// authored directly, so nothing upstream can catch it. And because §4l rule 3
/// has a temporal address ENTER the axis extent before the ticks are chosen, a
/// typo does not misplace one marker — it drags the domain back to the epoch and
/// rescales the whole picture. `WRONG_TYPE` at the address's own slot, on
/// `reject-daterange-unordered`'s shape, with the canonical spelling named.
let private decodeChartAnnotationX (path: string) (j: Json) : Result<ChartAnnotationX, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        match requireDiscriminator path fields with
        | Error e -> Error e
        | Ok "Category" ->
            match requireField path fields "key" "category key (the band's own label)" with
            | Error e -> Error e
            | Ok v -> requireString (path + ".key") v |> Result.map ChartAnnotationX.Category
        | Ok "Date" ->
            match requireField path fields "iso" "ISO-8601 date (YYYY-MM-DD)" with
            | Error e -> Error e
            | Ok v ->
                match requireString (path + ".iso") v with
                | Error e -> Error e
                | Ok s when not (Fuaran.UI.HostPrelude.IsoDate.isValid s) ->
                    wrongType
                        (path + ".iso")
                        "a canonical ISO-8601 date (YYYY-MM-DD, optionally followed by a time) naming a real calendar day — an event marker's date is the address it is drawn at, and an unreadable one would place the marker at 1970-01-01 and drag the axis back with it"
                | Ok s -> Ok(ChartAnnotationX.Date s)
        | Ok s -> unknownDuCase path s "Category, Date"

/// A range band's PAIR (Phase 1492, §4l "The three addressing forms"). The case
/// carries the AXIS as well as the pair, so a value axis addressed by category
/// keys is not a document this decoder has to refuse — it is one no encoder can
/// write.
///
/// TWO REFUSALS, and they are the pair rules the WIRE can decide by itself. A
/// non-finite endpoint is `ReferenceLine`'s narrowing at two slots instead of
/// one, for its reason exactly: §4l rule 3 has both ends enter the value domain,
/// so a NaN takes `niceDomain`, every gridline and every mark with it. An
/// UNORDERED pair is refused on `reject-daterange-unordered`'s shape — reported
/// at the pair's own slot, because the defect is the pair's and not either
/// end's — rather than silently swapped: a band written backwards is a mistake
/// about the author's own data, and normalising it would draw a picture nobody
/// described.
///
/// A CATEGORY pair's order is NOT decided here, and that is the same line
/// `decodeChartAnnotationX` already draws for grounding: the order of two band
/// keys is the ROWS' order, which is a cross-reference and not a local property
/// of the address. Pre-emit owns it (FUARAN141) under the closed static window,
/// exactly as it owns grounding (FUARAN138).
let private decodeChartAnnotationRange (path: string) (j: Json) : Result<ChartAnnotationRange, DecodeError> =
    let finite (slot: string) (v: Json) : Result<float, DecodeError> =
        match requireFloat (path + "." + slot) v with
        | Error e -> Error e
        | Ok f when Double.IsNaN f || Double.IsInfinity f ->
            wrongType
                (path + "." + slot)
                "a FINITE JSON number — a range band's end names a place on the value axis, and NaN / Infinity names none; give the value in the axis's own units, or drop the annotation"
        | Ok f -> Ok f

    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        match requireDiscriminator path fields with
        | Error e -> Error e
        | Ok "ValueRange" ->
            let fromR =
                requireField path fields "from" "range-band lower value (a finite JSON number)"
                |> Result.bind (finite "from")

            let toR =
                requireField path fields "to" "range-band upper value (a finite JSON number)"
                |> Result.bind (finite "to")

            match fromR, toR with
            | Ok f, Ok t when f > t ->
                wrongType
                    path
                    "an ORDERED pair — a range band runs from its lower value to its upper one, and this pair runs backwards; swapping the ends silently would draw a band the author did not describe"
            | Ok f, Ok t -> Ok(ChartAnnotationRange.ValueRange(f, t))
            | Error e, _
            | _, Error e -> Error e
        | Ok "XRange" ->
            let fromR =
                requireField path fields "from" "range-band lower x address (a ChartAnnotationX)"
                |> Result.bind (decodeChartAnnotationX (path + ".from"))

            let toR =
                requireField path fields "to" "range-band upper x address (a ChartAnnotationX)"
                |> Result.bind (decodeChartAnnotationX (path + ".to"))

            match fromR, toR with
            | Ok(ChartAnnotationX.Date a), Ok(ChartAnnotationX.Date b) when String.CompareOrdinal(a, b) > 0 ->
                // Both dates are already known canonical and calendar-valid
                // (`decodeChartAnnotationX` refused anything else), and a
                // canonical `YYYY-MM-DD` sorts lexicographically exactly as it
                // sorts chronologically — so no calendar arithmetic is needed to
                // decide the order at this boundary.
                wrongType
                    path
                    "an ORDERED pair — a range band runs from its earlier date to its later one, and this pair runs backwards; swapping the ends silently would draw a band the author did not describe"
            | Ok f, Ok t -> Ok(ChartAnnotationRange.XRange(f, t))
            | Error e, _
            | _, Error e -> Error e
        | Ok s -> unknownDuCase path s "ValueRange, XRange"

/// Phase 2655 — a chart's declared colour scale (`ChartSpec.scale`). Every bound
/// is an optional JSON number; absence means the data's own extent (and, for
/// `Diverging`'s `midpoint`, zero). The decoder carries the declaration as
/// written: what the bounds MEAN against the rows is the lowering's, and whether
/// the kind admits a scale at all is the validator's (FUARAN169).
let private decodeChartScale (path: string) (j: Json) : Result<ChartScale, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let optFloat (name: string) : Result<float option, DecodeError> =
            match tryField fields name with
            | None -> Ok None
            | Some v -> requireFloat (path + "." + name) v |> Result.map Some

        match requireDiscriminator path fields with
        | Error e -> Error e
        | Ok "Sequential" ->
            match optFloat "min", optFloat "max" with
            | Ok min, Ok max -> Ok(ChartScale.Sequential(min, max))
            | Error e, _
            | _, Error e -> Error e
        | Ok "Diverging" ->
            match optFloat "midpoint", optFloat "min", optFloat "max" with
            | Ok midpoint, Ok min, Ok max -> Ok(ChartScale.Diverging(midpoint, min, max))
            | Error e, _, _
            | _, Error e, _
            | _, _, Error e -> Error e
        | Ok other -> unknownDuCase path other "Sequential | Diverging"

/// Phase 3127 (D91) — how a value axis is scaled. Whether the chart admits the
/// scale, and whether a threshold is one, is the validator's (FUARAN212).
let private decodeChartYScale (path: string) (j: Json) : Result<ChartYScale, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        match requireDiscriminator path fields with
        | Error e -> Error e
        | Ok "IncludeZero" -> Ok ChartYScale.IncludeZero
        | Ok "FitData" -> Ok ChartYScale.FitData
        | Ok "Log10" -> Ok ChartYScale.Log10
        | Ok "SymLog" ->
            requireField path fields "linearThreshold" "symmetric-log threshold (a JSON number)"
            |> Result.bind (requireFloat (path + ".linearThreshold"))
            |> Result.map ChartYScale.SymLog
        | Ok "Temporal" -> Ok ChartYScale.Temporal
        | Ok "Instant" -> Ok ChartYScale.Instant
        | Ok other -> unknownDuCase path other "IncludeZero | FitData | Log10 | SymLog | Temporal | Instant"

/// Phase 3131 (D96) — one region of a map: its shape. What an outline must be to be drawn
/// is the validator's (FUARAN218).
let private decodeChartRegion (path: string) (j: Json) : Result<ChartRegion, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let keyR =
            requireField path fields "key" "the region's key"
            |> Result.bind (requireString (path + ".key"))

        let outlineR =
            requireField path fields "outline" "the region's rings, each a list of numbers"
            |> Result.bind (requireArray (path + ".outline"))
            |> Result.bind (
                traverseIndexed (fun ring points ->
                    let path = sprintf "%s.outline[%d]" path ring

                    requireArray path points
                    |> Result.bind (traverseIndexed (fun i -> requireFloat (sprintf "%s[%d]" path i))))
            )

        let labelR =
            match tryField fields "label" with
            | None -> Ok None
            | Some v -> decodeTextSource (path + ".label") v |> Result.map Some

        let labelAtR =
            match tryField fields "labelAt" with
            | None -> Ok None
            | Some v -> decodeDrawPoint (path + ".labelAt") v |> Result.map Some

        match keyR, outlineR, labelR, labelAtR with
        | Ok key, Ok outline, Ok label, Ok labelAt ->
            Ok
                { Key = key
                  Outline = outline
                  Label = label
                  LabelAt = labelAt }
        | Error e, _, _, _
        | _, Error e, _, _
        | _, _, Error e, _
        | _, _, _, Error e -> Error e

/// Phase 2656 (D106) — `NestedFunnel` denominator mode (`Reach` or `Conversion`).
let private decodeFunnelBase (path: string) (j: Json) : Result<FunnelBase, DecodeError> =
    match j with
    | JString "Reach" -> Ok FunnelBase.Reach
    | JString "Conversion" -> Ok FunnelBase.Conversion
    | JString s -> unknownEnumCase path s "Reach | Conversion"
    | _ -> wrongType path "JSON string (FunnelBase)"

/// Phase 2656 (D106) — `Waterfall` step role (`Start`, `Delta`, `Subtotal`, `Total`).
let private decodeWaterfallStepKind (path: string) (j: Json) : Result<WaterfallStepKind, DecodeError> =
    match j with
    | JString "Start" -> Ok WaterfallStepKind.Start
    | JString "Delta" -> Ok WaterfallStepKind.Delta
    | JString "Subtotal" -> Ok WaterfallStepKind.Subtotal
    | JString "Total" -> Ok WaterfallStepKind.Total
    | JString s -> unknownEnumCase path s "Start | Delta | Subtotal | Total"
    | _ -> wrongType path "JSON string (WaterfallStepKind)"

/// Phase 2656 (D106) — one step role declaration of a `Waterfall` bridge.
let private decodeWaterfallStep (path: string) (j: Json) : Result<WaterfallStep, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let keyR =
            requireField path fields "key" "the step's key"
            |> Result.bind (requireString (path + ".key"))

        let kindR =
            requireField path fields "kind" "the step's kind (Start | Delta | Subtotal | Total)"
            |> Result.bind (decodeWaterfallStepKind (path + ".kind"))

        match keyR, kindR with
        | Ok key, Ok kind -> Ok { Key = key; Kind = kind }
        | Error e, _
        | _, Error e -> Error e

/// Phase 3129 (D94) — one thing a reader may drag on a chart: its shape, finite numbers,
/// and dates that name a day. What each needs beside it is the validator's (FUARAN217).
let private decodeChartHandle (path: string) (j: Json) : Result<ChartHandle, DecodeError> =
    let movesR (j: Json) : Result<ChartHandleMove, DecodeError> =
        let path = path + ".moves"

        match requireObject path j with
        | Error e -> Error e
        | Ok fields ->
            let number (name: string) =
                requireFinite path fields name (sprintf "a handle's %s" name)

            let text (name: string) =
                requireField path fields name (sprintf "a handle's %s" name)
                |> Result.bind (requireString (path + "." + name))

            let date (name: string) =
                text name
                |> Result.bind (fun s ->
                    if Fuaran.UI.HostPrelude.IsoDate.isValid s then
                        Ok s
                    else
                        wrongType
                            (path + "." + name)
                            "a canonical ISO-8601 date (YYYY-MM-DD, optionally followed by a time) naming a real calendar day")

            let three (make: 'a -> 'a -> 'b -> ChartHandleMove) max min last =
                match max, min, last with
                | Ok max, Ok min, Ok last -> Ok(make max min last)
                | Error e, _, _
                | _, Error e, _
                | _, _, Error e -> Error e

            match requireDiscriminator path fields with
            | Error e -> Error e
            | Ok "ReferenceLine" ->
                three
                    (fun max min value -> ChartHandleMove.ReferenceLine(max, min, value))
                    (number "max")
                    (number "min")
                    (number "value")
            | Ok "ReferenceLineX" ->
                three
                    (fun max min value -> ChartHandleMove.ReferenceLineX(max, min, value))
                    (number "max")
                    (number "min")
                    (number "value")
            | Ok "EventMarker" ->
                three
                    (fun max min at -> ChartHandleMove.EventMarker(at, max, min))
                    (date "max")
                    (date "min")
                    (date "at")
            | Ok "Point" ->
                let row =
                    match text "series", text "x" with
                    | Ok series, Ok x -> Ok(series, x)
                    | Error e, _
                    | _, Error e -> Error e

                three
                    (fun max min (series, x) -> ChartHandleMove.Point(max, min, series, x))
                    (number "max")
                    (number "min")
                    row
            | Ok other -> unknownDuCase path other "ReferenceLine | ReferenceLineX | EventMarker | Point"

    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let labelR =
            requireField path fields "label" "a handle's label (a TextSource)"
            |> Result.bind (decodeTextSource (path + ".label"))

        let movesR =
            requireField path fields "moves" "what the handle moves (a ChartHandleMove)"
            |> Result.bind movesR

        let stateKeyR =
            requireField path fields "stateKey" "the State key the moved value is held under"
            |> Result.bind (requireString (path + ".stateKey"))

        let stepR =
            match tryField fields "step" with
            | None -> Ok None
            | Some _ -> requireFinite path fields "step" "a handle's step" |> Result.map Some

        match labelR, movesR, stateKeyR, stepR with
        | Ok label, Ok moves, Ok stateKey, Ok step ->
            Ok
                { Label = label
                  Moves = moves
                  StateKey = stateKey
                  Step = step }
        | Error e, _, _, _
        | _, Error e, _, _
        | _, _, Error e, _
        | _, _, _, Error e -> Error e

let private decodeChartAnnotation (path: string) (j: Json) : Result<ChartAnnotation, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        match requireDiscriminator path fields with
        | Error e -> Error e
        | Ok "EventMarker" ->
            let atR =
                match requireField path fields "at" "event-marker x address (a ChartAnnotationX)" with
                | Error e -> Error e
                | Ok v -> decodeChartAnnotationX (path + ".at") v

            let labelR =
                match tryField fields "label" with
                | None -> Ok None
                | Some v -> decodeTextSource (path + ".label") v |> Result.map Some

            match atR, labelR with
            | Ok at, Ok label -> Ok(ChartAnnotation.EventMarker(at, label))
            | Error e, _
            | _, Error e -> Error e
        | Ok("ReferenceLine" | "ReferenceLineX" as case) ->
            // Phase 2654 — `ReferenceLineX` is the same line on the continuous x
            // axis, so the two cases share one finite-value rule.
            let axis = if case = "ReferenceLine" then "value" else "x"

            let valueR =
                match requireField path fields "value" "reference-line value (a finite JSON number)" with
                | Error e -> Error e
                | Ok v ->
                    match requireFloat (path + ".value") v with
                    | Error e -> Error e
                    | Ok f when Double.IsNaN f || Double.IsInfinity f ->
                        wrongType
                            (path + ".value")
                            (sprintf
                                "a FINITE JSON number — a reference line names a place on the %s axis, and NaN / Infinity names none; give the value in the axis's own units, or drop the annotation"
                                axis)
                    | Ok f -> Ok f

            let labelR =
                match tryField fields "label" with
                | None -> Ok None
                | Some v -> decodeTextSource (path + ".label") v |> Result.map Some

            match valueR, labelR with
            | Ok value, Ok label when case = "ReferenceLine" -> Ok(ChartAnnotation.ReferenceLine(value, label))
            | Ok value, Ok label -> Ok(ChartAnnotation.ReferenceLineX(value, label))
            | Error e, _
            | _, Error e -> Error e
        | Ok "RangeBand" ->
            let rangeR =
                match requireField path fields "range" "range-band pair (a ChartAnnotationRange)" with
                | Error e -> Error e
                | Ok v -> decodeChartAnnotationRange (path + ".range") v

            let labelR =
                match tryField fields "label" with
                | None -> Ok None
                | Some v -> decodeTextSource (path + ".label") v |> Result.map Some

            match rangeR, labelR with
            | Ok range, Ok label -> Ok(ChartAnnotation.RangeBand(range, label))
            | Error e, _
            | _, Error e -> Error e
        | Ok s -> unknownDuCase path s "ReferenceLine, EventMarker, RangeBand, ReferenceLineX"

/// A required column-name member of one of `Chart`'s mark-channel records (Phase 2654, D39).
let private requiredColumn (at: string) (recordFields: Map<string, Json>) (name: string) (what: string) =
    requireField at recordFields name what
    |> Result.bind (requireString (at + "." + name))

/// `Chart.interval`, read by the Chart decoder and by an `UpdateProp` at `Interval` (Phase 2967).
let private decodeChartInterval (at: string) (v: Json) : Result<ChartInterval, DecodeError> =
    requireObject at v
    |> Result.bind (fun rf ->
        match
            requiredColumn at rf "low" "the low-end column name",
            requiredColumn at rf "high" "the high-end column name"
        with
        | Ok low, Ok high -> Ok { Low = low; High = high }
        | Error e, _
        | _, Error e -> Error e)

/// `Chart.sortBy`, read by the Chart decoder and by an `UpdateProp` at `SortBy` (Phase 2967).
let private decodeChartSort (at: string) (v: Json) : Result<ChartSort, DecodeError> =
    requireObject at v
    |> Result.bind (fun rf ->
        let directionR =
            requireField at rf "direction" "asc | desc"
            |> Result.bind (decodeSortDirection (at + ".direction"))

        match requiredColumn at rf "field" "the column to order by", directionR with
        | Ok field, Ok direction -> Ok { Field = field; Direction = direction }
        | Error e, _
        | _, Error e -> Error e)

/// One entry of `Chart.series` (Phase 3126, D90). Only `field` is required; what a
/// series may say beside the chart's kind and its siblings is the validator's.
let private decodeChartSeriesSpec (at: string) (v: Json) : Result<ChartSeriesSpec, DecodeError> =
    requireObject at v
    |> Result.bind (fun rf ->
        let optional name decode =
            match tryField rf name with
            | None -> Ok None
            | Some value -> decode (at + "." + name) value |> Result.map Some

        match
            requiredColumn at rf "field" "the series' column name",
            optional "label" decodeTextSource,
            optional "kind" decodeChartSeriesKind,
            optional "axis" decodeChartSeriesAxis,
            optional "stackGroup" requireString,
            optional "interval" decodeChartInterval,
            optional "role" decodeChartSeriesRole,
            optional "factField" requireString
        with
        | Ok field, Ok label, Ok kind, Ok axis, Ok stackGroup, Ok interval, Ok role, Ok factField ->
            Ok
                { Field = field
                  Label = label
                  Kind = kind
                  Axis = axis
                  StackGroup = stackGroup
                  Interval = interval
                  Role = role
                  FactField = factField }
        | Error e, _, _, _, _, _, _, _
        | _, Error e, _, _, _, _, _, _
        | _, _, Error e, _, _, _, _, _
        | _, _, _, Error e, _, _, _, _
        | _, _, _, _, Error e, _, _, _
        | _, _, _, _, _, Error e, _, _
        | _, _, _, _, _, _, Error e, _
        | _, _, _, _, _, _, _, Error e -> Error e)

let private decodeChartSpec (path: string) (j: Json) : Result<ChartSpec<obj>, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let kindR =
            requireField path fields "kind" "ChartKind"
            |> Result.bind (decodeChartKind (path + ".kind"))

        let sourceR =
            requireFieldAliased path fields "source" [ "data" ] "Binding<Row seq> source"
            |> Result.bind (decodeRowSeq (path + ".source"))

        let xFieldR =
            requireField path fields "xField" "xField string"
            |> Result.bind (requireString (path + ".xField"))

        let yFieldsR =
            match requireField path fields "yFields" "yFields string list" with
            | Error e -> Error e
            | Ok v ->
                match requireArray (path + ".yFields") v with
                | Error e -> Error e
                | Ok xs -> traverseIndexed (fun i item -> requireString (sprintf "%s.yFields[%d]" path i) item) xs

        let titleR =
            match tryField fields "title" with
            | None -> Ok None
            | Some v -> decodeTextSource (path + ".title") v |> Result.map Some

        let onPointClickR: Result<(Row -> Action<obj>) option, DecodeError> =
            match tryField fields "onPointClick" with
            | None -> Ok None
            | Some _ -> Ok(Some(fun _ -> Action.Chain []))

        // `valueFormat` (Phase 876): the VALUE axis's number format, reusing the
        // existing `Format` vocabulary. Absent is the ordinary shape — the
        // lowering's canonical default rendering still applies (thousands
        // separators + step-derived decimals), which is lowering behaviour
        // rather than wire state.
        let valueFormatR: Result<Format option, DecodeError> =
            match tryField fields "valueFormat" with
            | None -> Ok None
            | Some v -> decodeFormat (path + ".valueFormat") v |> Result.map Some

        // `xTitle` / `yTitle` / `subtitle` (Phase 878): the two axis NAMES and
        // the muted line under the visible title. Absent is the ordinary shape
        // — the lowering falls back to the capitalised field name on each axis,
        // so an axis is never nameless, and the subtitle simply does not draw.
        //
        // Decoded as ONE triple rather than three more arms on the tuple match
        // below: nine arms already sit at the edge of readability and three
        // more would buy no precision, since each field still reports its own
        // `path` in the error it raises.
        let optTextSourceR (name: string) : Result<TextSource option, DecodeError> =
            match tryField fields name with
            | None -> Ok None
            | Some v -> decodeTextSource (path + "." + name) v |> Result.map Some

        let titlesR: Result<TextSource option * TextSource option * TextSource option, DecodeError> =
            match optTextSourceR "xTitle", optTextSourceR "yTitle", optTextSourceR "subtitle" with
            | Ok xTitle, Ok yTitle, Ok subtitle -> Ok(xTitle, yTitle, subtitle)
            | Error e, _, _
            | _, Error e, _
            | _, _, Error e -> Error e

        // `legendPosition` (Phase 880): WHERE the legend goes, or `None` to
        // suppress it. Absent means the host style's default (`Right`) — NOT
        // "no legend" — so the ordinary wire shape omits the key entirely and
        // suppression has to be said out loud.
        let legendPositionR: Result<ChartLegendPosition option, DecodeError> =
            match tryField fields "legendPosition" with
            | None -> Ok None
            | Some v -> decodeChartLegendPosition (path + ".legendPosition") v |> Result.map Some

        // `dataLabels` (Phase 881): whether the values are written onto the
        // picture. Absent means `Off` — which is also the default — so the
        // ordinary wire shape omits the key and lowers to the pre-881 picture
        // byte-for-byte. `Ends` is the only other value there is: no shape of
        // this vocabulary can request a label on every interior point.
        let dataLabelsR: Result<ChartDataLabels option, DecodeError> =
            match tryField fields "dataLabels" with
            | None -> Ok None
            | Some v -> decodeChartDataLabels (path + ".dataLabels") v |> Result.map Some

        // `xScale` (Phase 882): what the x column MEANS — discrete `Category`
        // bands or `Temporal` dates on a continuous day-scale. Absent means
        // `Category`, which is also the default, so the ordinary wire shape
        // omits the key and lowers to the pre-882 picture byte-for-byte. A
        // `Temporal` declaration is GROUNDED pre-emit (FUARAN097) rather than
        // inferred here: the decoder's job is to carry the author's claim
        // faithfully, not to second-guess it against the rows.
        let xScaleR: Result<ChartXScale option, DecodeError> =
            match tryField fields "xScale" with
            | None -> Ok None
            | Some v -> decodeChartXScale (path + ".xScale") v |> Result.map Some

        // `annotations` (Phase 1490, §4l): the data-addressed attachments —
        // reference lines today, one closed union so a further member is a case
        // rather than a fourth widening of this record. Absent OMITS on the
        // wire, so every pre-1490 document decodes and lowers byte-for-byte as
        // it did. An EMPTY list is a different document from an absent field and
        // is carried as such: it round-trips to `"annotations":[]`, which is what
        // an author who declared a list and then removed its last member wrote.
        let annotationsR: Result<ChartAnnotation list option, DecodeError> =
            match tryField fields "annotations" with
            | None -> Ok None
            | Some v ->
                match requireArray (path + ".annotations") v with
                | Error e -> Error e
                | Ok xs ->
                    traverseIndexed (fun i item -> decodeChartAnnotation (sprintf "%s.annotations[%d]" path i) item) xs
                    |> Result.map Some

        // `scale` (Phase 2655): a heatmap's declared colour scale. Absent OMITS
        // on the wire, so every pre-2655 document decodes byte-for-byte as it did.
        let scaleR: Result<ChartScale option, DecodeError> =
            match tryField fields "scale" with
            | None -> Ok None
            | Some v -> decodeChartScale (path + ".scale") v |> Result.map Some

        // `withheldField` (Phase 2809, D38): the column whose boolean `true`
        // marks a row's values as withheld by a disclosure gate. Absent OMITS on
        // the wire, so every pre-2809 document decodes byte-for-byte as it did.
        let withheldFieldR: Result<string option, DecodeError> =
            match tryField fields "withheldField" with
            | None -> Ok None
            | Some v -> requireString (path + ".withheldField") v |> Result.map Some

        // The mark channels (Phase 2654, D39): `interval`, `sizeField`,
        // `sortBy` and `pathField`, each naming columns of the bound rows. All
        // four are absent by default and OMIT on the wire, so every pre-2654
        // document decodes byte-for-byte as it did. Which kinds admit each is
        // the validator's (FUARAN172-FUARAN174), not the decoder's.
        let optString (name: string) : Result<string option, DecodeError> =
            match tryField fields name with
            | None -> Ok None
            | Some v -> requireString (path + "." + name) v |> Result.map Some

        let intervalR: Result<ChartInterval option, DecodeError> =
            match tryField fields "interval" with
            | None -> Ok None
            | Some v -> decodeChartInterval (path + ".interval") v |> Result.map Some

        let sortByR: Result<ChartSort option, DecodeError> =
            match tryField fields "sortBy" with
            | None -> Ok None
            | Some v -> decodeChartSort (path + ".sortBy") v |> Result.map Some

        // The layout members (Phase 2843, D86) ride the same result:
        // `orientation` omits at `Vertical`, so absence decodes to it, and
        // `facetField` names a column. Which kinds admit each is the
        // validator's (FUARAN172, FUARAN207).
        let orientationR: Result<Orientation, DecodeError> =
            fieldOrDefault fields "orientation" Orientation.Vertical (decodeOrientation (path + ".orientation"))

        let channelsR =
            match
                intervalR, optString "sizeField", sortByR, optString "pathField", orientationR, optString "facetField"
            with
            | Ok interval, Ok size, Ok sortBy, Ok pathField, Ok orientation, Ok facetField ->
                Ok(interval, size, sortBy, pathField, orientation, facetField)
            | Error e, _, _, _, _, _
            | _, Error e, _, _, _, _
            | _, _, Error e, _, _, _
            | _, _, _, Error e, _, _
            | _, _, _, _, Error e, _
            | _, _, _, _, _, Error e -> Error e

        // The stated series and what reads them (Phase 3126, D90). Each is
        // absent by default and OMITS on the wire, so every pre-3126 document
        // decodes byte-for-byte as it did; which of them a chart may carry
        // together is the validator's (FUARAN172, FUARAN207-FUARAN210).
        let seriesR: Result<ChartSeriesSpec list option, DecodeError> =
            match tryField fields "series" with
            | None -> Ok None
            | Some v ->
                requireArray (path + ".series") v
                |> Result.bind (traverseIndexed (fun i -> decodeChartSeriesSpec (sprintf "%s.series[%d]" path i)))
                |> Result.map Some

        let y2FormatR: Result<Format option, DecodeError> =
            match tryField fields "y2Format" with
            | None -> Ok None
            | Some v -> decodeFormat (path + ".y2Format") v |> Result.map Some

        let combinationR =
            match
                seriesR,
                fieldOrDefault fields "normalized" false (requireBool (path + ".normalized")),
                optTextSourceR "y2Title",
                y2FormatR,
                optString "factField"
            with
            | Ok series, Ok normalized, Ok y2Title, Ok y2Format, Ok factField ->
                Ok(series, normalized, y2Title, y2Format, factField)
            | Error e, _, _, _, _
            | _, Error e, _, _, _
            | _, _, Error e, _, _
            | _, _, _, Error e, _
            | _, _, _, _, Error e -> Error e

        // The value scales, the line's shape, a donut's hole and a histogram's
        // second column (Phase 3127, D91). Each is absent by default and OMITS on
        // the wire; what each needs beside it is the validator's (FUARAN172,
        // FUARAN209, FUARAN212-FUARAN214).
        let optional
            (name: string)
            (decode: string -> Json -> Result<'v, DecodeError>)
            : Result<'v option, DecodeError> =
            match tryField fields name with
            | None -> Ok None
            | Some v -> decode (path + "." + name) v |> Result.map Some

        let scalesR: Result<ChartYScale option * ChartYScale option, DecodeError> =
            match optional "yScale" decodeChartYScale, optional "y2Scale" decodeChartYScale with
            | Ok yScale, Ok y2Scale -> Ok(yScale, y2Scale)
            | Error e, _
            | _, Error e -> Error e

        let formR =
            match
                scalesR,
                optional "curve" decodeCurveMethod,
                fieldOrDefault fields "markers" false (requireBool (path + ".markers")),
                optional "innerRadius" requireFloat,
                optTextSourceR "centreLabel",
                optString "binEndField"
            with
            | Ok scales, Ok curve, Ok markers, Ok innerRadius, Ok centreLabel, Ok binEndField ->
                Ok(scales, curve, markers, innerRadius, centreLabel, binEndField)
            | Error e, _, _, _, _, _
            | _, Error e, _, _, _, _
            | _, _, Error e, _, _, _
            | _, _, _, Error e, _, _
            | _, _, _, _, Error e, _
            | _, _, _, _, _, Error e -> Error e

        // The reader's window, selection and navigator (Phase 3128, D92): absent by
        // default, and which chart may carry them is the validator's (FUARAN172,
        // FUARAN207, FUARAN215).
        let explorationR =
            match
                optString "viewportStateKey",
                optString "brushStateKey",
                fieldOrDefault fields "showNavigator" false (requireBool (path + ".showNavigator")),
                // What a reader may drag (Phase 3129, D94): an empty list is an absent one.
                fieldOrDefault fields "handles" [] (fun v ->
                    requireArray (path + ".handles") v
                    |> Result.bind (traverseIndexed (fun i -> decodeChartHandle (sprintf "%s.handles[%d]" path i))))
            with
            | Ok viewport, Ok brush, Ok navigator, Ok handles -> Ok(viewport, brush, navigator, handles)
            | Error e, _, _, _
            | _, Error e, _, _
            | _, _, Error e, _
            | _, _, _, Error e -> Error e

        // A box plot's outliers and a treemap's groups (Phase 3130, D95), a map's
        // regions (Phase 3131, D96), and Phase 2656's promoted statistical and
        // comparison members (D106).
        let promotedR =
            match
                optString "series2",
                optional "stages" (fun subPath v ->
                    requireArray subPath v
                    |> Result.bind (traverseIndexed (fun i -> requireString (sprintf "%s[%d]" subPath i)))),
                optional "funnelBase" decodeFunnelBase,
                optional "steps" (fun subPath v ->
                    requireArray subPath v
                    |> Result.bind (traverseIndexed (fun i -> decodeWaterfallStep (sprintf "%s[%d]" subPath i)))),
                optional "moverThreshold" requireFloat,
                optString "rowField",
                optString "columnField",
                optional "inertia" (fun subPath v ->
                    requireArray subPath v
                    |> Result.bind (traverseIndexed (fun i -> requireFloat (sprintf "%s[%d]" subPath i))))
            with
            | Ok series2, Ok stages, Ok funnelBase, Ok steps, Ok moverThreshold, Ok rowField, Ok columnField, Ok inertia ->
                Ok(series2, stages, funnelBase, steps, moverThreshold, rowField, columnField, inertia)
            | Error e, _, _, _, _, _, _, _
            | _, Error e, _, _, _, _, _, _
            | _, _, Error e, _, _, _, _, _
            | _, _, _, Error e, _, _, _, _
            | _, _, _, _, Error e, _, _, _
            | _, _, _, _, _, Error e, _, _
            | _, _, _, _, _, _, Error e, _
            | _, _, _, _, _, _, _, Error e -> Error e

        let marksR =
            match
                optString "outlierField",
                optString "groupField",
                fieldOrDefault fields "regions" [] (fun v ->
                    requireArray (path + ".regions") v
                    |> Result.bind (traverseIndexed (fun i -> decodeChartRegion (sprintf "%s.regions[%d]" path i)))),
                promotedR
            with
            | Ok outlierField, Ok groupField, Ok regions, Ok promoted -> Ok(outlierField, groupField, regions, promoted)
            | Error e, _, _, _
            | _, Error e, _, _
            | _, _, Error e, _
            | _, _, _, Error e -> Error e

        // `stacked` (Phase 126, restated Phase 1585): OMIT-AT-DEFAULT. The IDL
        // declares it `omitDefault false`, so the encoder emits it only when it
        // is `true` and absence means `false` BY CONTRACT — not, as this note
        // read until 1585, by tolerance of legacy wire predating the field.
        let stackedR: Result<bool, DecodeError> =
            match tryField fields "stacked" with
            | None -> Ok false
            | Some v -> requireBool (path + ".stacked") v

        // Phase 2768 — the grid's export affordance on a chart, decoded as the
        // grid's is: omitted at `false`, a wrong-typed flag refused. It rides
        // `stacked`'s result, the other omitted-at-false flag here.
        let flagsR: Result<bool * bool, DecodeError> =
            match
                stackedR,
                (match tryField fields "exportable" with
                 | None -> Ok false
                 | Some v -> requireBool (path + ".exportable") v)
            with
            | Ok stacked, Ok exportable -> Ok(stacked, exportable)
            | Error e, _
            | _, Error e -> Error e

        match
            kindR,
            sourceR,
            xFieldR,
            yFieldsR,
            titleR,
            onPointClickR,
            flagsR,
            valueFormatR,
            titlesR,
            legendPositionR,
            dataLabelsR,
            xScaleR,
            annotationsR,
            scaleR,
            withheldFieldR,
            channelsR,
            combinationR,
            formR,
            explorationR,
            marksR
        with
        | Ok kind,
          Ok source,
          Ok xField,
          Ok yFields,
          Ok title,
          Ok onPointClick,
          Ok(stacked, exportable),
          Ok valueFormat,
          Ok(xTitle, yTitle, subtitle),
          Ok legendPosition,
          Ok dataLabels,
          Ok xScale,
          Ok annotations,
          Ok scale,
          Ok withheldField,
          Ok(interval, sizeField, sortBy, pathField, orientation, facetField),
          Ok(series, normalized, y2Title, y2Format, factField),
          Ok((yScale, y2Scale), curve, markers, innerRadius, centreLabel, binEndField),
          Ok(viewportStateKey, brushStateKey, showNavigator, handles),
          Ok(outlierField,
             groupField,
             regions,
             (series2, stages, funnelBase, steps, moverThreshold, rowField, columnField, inertia)) ->
            Ok
                { Source = source
                  Kind = kind
                  XField = xField
                  YFields = yFields
                  Title = title
                  ValueFormat = valueFormat
                  XTitle = xTitle
                  YTitle = yTitle
                  Subtitle = subtitle
                  LegendPosition = legendPosition
                  DataLabels = dataLabels
                  XScale = xScale
                  Annotations = annotations
                  Scale = scale
                  WithheldField = withheldField
                  Interval = interval
                  SizeField = sizeField
                  SortBy = sortBy
                  PathField = pathField
                  Orientation = orientation
                  FacetField = facetField
                  Exportable = exportable
                  Series = series
                  Normalized = normalized
                  Y2Title = y2Title
                  Y2Format = y2Format
                  FactField = factField
                  YScale = yScale
                  Y2Scale = y2Scale
                  Curve = curve
                  Markers = markers
                  InnerRadius = innerRadius
                  CentreLabel = centreLabel
                  BinEndField = binEndField
                  ViewportStateKey = viewportStateKey
                  BrushStateKey = brushStateKey
                  ShowNavigator = showNavigator
                  Handles = handles
                  OutlierField = outlierField
                  GroupField = groupField
                  Regions = regions
                  Series2 = series2
                  Stages = stages
                  FunnelBase = funnelBase
                  Steps = steps
                  MoverThreshold = moverThreshold
                  RowField = rowField
                  ColumnField = columnField
                  Inertia = inertia
                  OnPointClick = onPointClick
                  Stacked = stacked }
        | Error e, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _
        | _, Error e, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _
        | _, _, Error e, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _
        | _, _, _, Error e, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _
        | _, _, _, _, Error e, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _
        | _, _, _, _, _, Error e, _, _, _, _, _, _, _, _, _, _, _, _, _, _
        | _, _, _, _, _, _, Error e, _, _, _, _, _, _, _, _, _, _, _, _, _
        | _, _, _, _, _, _, _, Error e, _, _, _, _, _, _, _, _, _, _, _, _
        | _, _, _, _, _, _, _, _, Error e, _, _, _, _, _, _, _, _, _, _, _
        | _, _, _, _, _, _, _, _, _, Error e, _, _, _, _, _, _, _, _, _, _
        | _, _, _, _, _, _, _, _, _, _, Error e, _, _, _, _, _, _, _, _, _
        | _, _, _, _, _, _, _, _, _, _, _, Error e, _, _, _, _, _, _, _, _
        | _, _, _, _, _, _, _, _, _, _, _, _, Error e, _, _, _, _, _, _, _
        | _, _, _, _, _, _, _, _, _, _, _, _, _, Error e, _, _, _, _, _, _
        | _, _, _, _, _, _, _, _, _, _, _, _, _, _, Error e, _, _, _, _, _
        | _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, Error e, _, _, _, _
        | _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, Error e, _, _, _
        | _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, Error e, _, _
        | _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, Error e, _
        | _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, _, Error e -> Error e

let private decodeMapSpec (path: string) (j: Json) : Result<MapSpec<obj>, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let centreLatR =
            requireField path fields "centreLatitude" "centre latitude float"
            |> Result.bind (requireFloat (path + ".centreLatitude"))

        let centreLonR =
            requireField path fields "centreLongitude" "centre longitude float"
            |> Result.bind (requireFloat (path + ".centreLongitude"))

        let sourceR =
            requireFieldAliased path fields "source" [ "data"; "markers" ] "Binding<MapMarker seq> source"
            |> Result.bind (decodeBindingMarkerSeq (path + ".source"))

        let zoomR =
            requireField path fields "zoom" "zoom integer"
            |> Result.bind (requireInt (path + ".zoom"))

        let onMarkerClickR: Result<(MapMarker -> Action<obj>) option, DecodeError> =
            match tryField fields "onMarkerClick" with
            | None -> Ok None
            | Some _ -> Ok(Some(fun _ -> Action.Chain []))

        match centreLatR, centreLonR, sourceR, zoomR, onMarkerClickR with
        | Ok lat, Ok lon, Ok source, Ok zoom, Ok onMarkerClick ->
            Ok
                { Source = source
                  CentreLatitude = lat
                  CentreLongitude = lon
                  Zoom = zoom
                  OnMarkerClick = onMarkerClick }
        | Error e, _, _, _, _
        | _, Error e, _, _, _
        | _, _, Error e, _, _
        | _, _, _, Error e, _
        | _, _, _, _, Error e -> Error e

let private decodeVisKind (path: string) (j: Json) : Result<NodeKind<obj>, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        match requireDiscriminator path fields with
        | Error e -> Error e
        | Ok "DataGrid" -> decodeGridSpec path j |> Result.map NodeKind.DataGrid
        | Ok "Chart" -> decodeChartSpec path j |> Result.map NodeKind.Chart
        | Ok "Map" -> decodeMapSpec path j |> Result.map NodeKind.Map
        | Ok s -> unknownDuCase path s (String.concat " | " visNodeKinds)

// ─── Parameterised-fragment hole / effect / scalar decoders (Phase 180) ─────
//
// Mirror the CanonicalJson encoders. None reference `Node`, so they sit ahead of
// the recursive node group; the slot-argument subtree (the only `Node`-bearing
// arg shape) is decoded inline in the `FragmentRef` arm via `decodeNodeAst`.

let private decodeHoleValueSpace (path: string) (j: Json) : Result<HoleValueSpace, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        match requireDiscriminator path fields with
        | Error e -> Error e
        | Ok disc ->
            match disc with
            | "IntRange" ->
                match
                    requireField path fields "min" "IntRange min"
                    |> Result.bind (requireInt (path + ".min")),
                    requireField path fields "max" "IntRange max"
                    |> Result.bind (requireInt (path + ".max"))
                with
                | Ok lo, Ok hi -> Ok(HoleValueSpace.IntRange(lo, hi))
                | Error e, _
                | _, Error e -> Error e
            | "FloatRange" ->
                match
                    requireField path fields "min" "FloatRange min"
                    |> Result.bind (requireFloat (path + ".min")),
                    requireField path fields "max" "FloatRange max"
                    |> Result.bind (requireFloat (path + ".max"))
                with
                | Ok lo, Ok hi -> Ok(HoleValueSpace.FloatRange(lo, hi))
                | Error e, _
                | _, Error e -> Error e
            | "StringLen" ->
                match
                    requireField path fields "minLen" "StringLen minLen"
                    |> Result.bind (requireInt (path + ".minLen")),
                    requireField path fields "maxLen" "StringLen maxLen"
                    |> Result.bind (requireInt (path + ".maxLen"))
                with
                | Ok lo, Ok hi -> Ok(HoleValueSpace.StringLen(lo, hi))
                | Error e, _
                | _, Error e -> Error e
            | "Enum" ->
                requireField path fields "choices" "Enum choices"
                |> Result.bind (requireArray (path + ".choices"))
                |> Result.bind (traverseIndexed (fun i -> requireString (sprintf "%s.choices[%d]" path i)))
                |> Result.map HoleValueSpace.Enum
            | "AnyString" -> Ok HoleValueSpace.AnyString
            | s -> unknownDuCase path s "IntRange | FloatRange | StringLen | Enum | AnyString"

/// A self-describing boxed scalar (a value default or value argument). The
/// `$type` tag pins the CLR shape so no hole value-space is consulted.
/// The typed `Scalar` twin (a `HoleDecl.Value` default since the swap).
let private decodeScalarTyped (path: string) (j: Json) : Result<Scalar, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        match requireDiscriminator path fields with
        | Error e -> Error e
        | Ok "Int" ->
            requireField path fields "value" "Int value"
            |> Result.bind (requireInt (path + ".value"))
            |> Result.map Scalar.Int
        | Ok "Float" ->
            requireField path fields "value" "Float value"
            |> Result.bind (requireFloat (path + ".value"))
            |> Result.map Scalar.Float
        | Ok "Bool" ->
            requireField path fields "value" "Bool value"
            |> Result.bind (requireBool (path + ".value"))
            |> Result.map Scalar.Bool
        | Ok "Str" ->
            requireField path fields "value" "Str value"
            |> Result.bind (requireString (path + ".value"))
            |> Result.map Scalar.Str
        | Ok s -> unknownDuCase path s "Int | Float | Bool | Str"

let private decodeHoleDecl (path: string) (j: Json) : Result<HoleDecl, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        match requireDiscriminator path fields with
        | Error e -> Error e
        | Ok disc ->
            match disc with
            | "Value" ->
                let nameR =
                    requireField path fields "name" "Value hole name"
                    |> Result.bind (requireString (path + ".name"))

                let spaceR =
                    requireField path fields "space" "Value hole space"
                    |> Result.bind (decodeHoleValueSpace (path + ".space"))

                let defR =
                    match tryField fields "default" with
                    | None -> Ok None
                    | Some d -> decodeScalarTyped (path + ".default") d |> Result.map Some

                match nameR, spaceR, defR with
                | Ok name, Ok space, Ok def -> Ok(HoleDecl.Value(name, space, def))
                | Error e, _, _
                | _, Error e, _
                | _, _, Error e -> Error e
            | "Slot" ->
                let nameR =
                    requireField path fields "name" "Slot hole name"
                    |> Result.bind (requireString (path + ".name"))

                let kcR =
                    match tryField fields "kindConstraint" with
                    | None -> Ok None
                    | Some k -> requireString (path + ".kindConstraint") k |> Result.map Some

                match nameR, kcR with
                | Ok name, Ok kc -> Ok(HoleDecl.Slot(name, kc))
                | Error e, _
                | _, Error e -> Error e
            | "Repeat" ->
                let nameR =
                    requireField path fields "name" "Repeat hole name"
                    |> Result.bind (requireString (path + ".name"))

                let spaceR =
                    requireField path fields "countSpace" "Repeat hole countSpace"
                    |> Result.bind (decodeHoleValueSpace (path + ".countSpace"))

                match nameR, spaceR with
                | Ok name, Ok space -> Ok(HoleDecl.Repeat(name, space))
                | Error e, _
                | _, Error e -> Error e
            | s -> unknownDuCase path s "Value | Slot | Repeat"

let private decodeEffectClass (path: string) (j: Json) : Result<EffectClass, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let hostR =
            requireField path fields "hostEffect" "EffectClass hostEffect"
            |> Result.bind (requireString (path + ".hostEffect"))
            |> Result.bind (fun s ->
                match s with
                | "Pure" -> Ok HostEffect.Pure
                | "ReadsHost" -> Ok HostEffect.ReadsHost
                | "WritesHost" -> Ok HostEffect.WritesHost
                | other -> unknownEnumCase (path + ".hostEffect") other "Pure | ReadsHost | WritesHost")

        let detR =
            requireField path fields "determinism" "EffectClass determinism"
            |> Result.bind (requireString (path + ".determinism"))
            |> Result.bind (fun s ->
                match s with
                | "Deterministic" -> Ok DeterminismSource.Deterministic
                | "Clock" -> Ok DeterminismSource.Clock
                | "Random" -> Ok DeterminismSource.Random
                | "Network" -> Ok DeterminismSource.Network
                | other -> unknownEnumCase (path + ".determinism") other "Deterministic | Clock | Random | Network")

        match hostR, detR with
        | Ok host, Ok det -> Ok { HostEffect = host; Determinism = det }
        | Error e, _
        | _, Error e -> Error e

// ─── Layout (mutually recursive with Node) ──────────────────────────────

/// The structural walk's budget state (Phase 781): this node's own nesting
/// level, plus the number of nodes decoded so far across the WHOLE document.
///
/// One value rather than two parameters because the structural decode threads it
/// through some twenty-five recursion sites, and `Depth` is per-position while
/// `Nodes` is per-document — `descend` copies the record (advancing the level)
/// but the `ref` cell inside is shared by reference, so every position sees the
/// same running total. A plain mutable field would NOT work here: `{ w with … }`
/// copies it, and each branch would then count only its own subtree.
///
/// Phase 1020 adds the host's declared admission policy to the same record, for
/// the same reason the two budget fields share it: the policy is needed at ONE
/// site (`decodeNodeKind`, at the discriminator) that sits twenty-five recursion
/// levels below the entry point, and `descend` / `atRoot` copy the record, so it
/// reaches that site with no new parameter on any of them. It is per-document
/// and immutable, unlike either budget field.
type private Walk =
    { Depth: int
      Nodes: int ref
      Policy: DecodePolicy }

/// A fresh budget for one document, under `policy`. Depth 1 is the root node.
let private walkRoot (policy: DecodePolicy) : Walk =
    { Depth = 1
      Nodes = ref 0
      Policy = policy }

/// One level further down, same document-wide node budget.
let private descend (w: Walk) : Walk = { w with Depth = w.Depth + 1 }

/// `$`-rooted text of a kept member's path inside its object (`.kind.zzz`, `.ops[1].zzz`).
let private keptPathText (segments: Fuaran.Core.PathSegment list) : string =
    segments
    |> List.map (fun s ->
        match s with
        | Fuaran.Core.PathSegment.Key k -> "." + k
        | Fuaran.Core.PathSegment.Index i -> sprintf "[%d]" i)
    |> String.concat ""

/// Phase 2880 — the policy refusal of WIRE_FORMAT §15.8 (D45 q4 (ii)). Under a policy
/// narrower than admit-all, a kept member whose value holds a `$type`-discriminated object
/// at any depth is refused with `KIND_NOT_ADMITTED` at the MEMBER's path: the policy never
/// decoded what the member holds, so it cannot vouch for it. Plain values are kept, and a
/// decoder given no policy keeps everything. `path` is the object's own path (`$` for the
/// root, `$.kind.children[0]` for a child).
let private refuseKeptUnderPolicy
    (w: Walk)
    (path: string)
    (kept: Fuaran.UI.HostPrelude.KeptMembers)
    : Result<unit, DecodeError> =
    if not (DecodePolicy.narrows w.Policy) then
        Ok()
    else
        let rec discriminated (v: Fuaran.Core.JVal) =
            match v with
            | Fuaran.Core.JObj members -> members |> List.exists (fun (k, inner) -> k = "$type" || discriminated inner)
            | Fuaran.Core.JArr items -> List.exists discriminated items
            | _ -> false

        match
            Fuaran.UI.HostPrelude.KeptMembers.entries kept
            |> List.tryFind (snd >> discriminated)
        with
        | None -> Ok()
        | Some(at, _) ->
            err
                DecodeErrorCode.KIND_NOT_ADMITTED
                (path + keptPathText at)
                (sprintf
                    "the member '%s' is not declared here and holds a '$type' value, which decode policy '%s' cannot inspect: a policy narrower than admit-all refuses it (WIRE_FORMAT 15.8)"
                    (keptPathText at |> fun t -> t.TrimStart '.')
                    w.Policy.Identity)
                (Some(DecodePolicy.hint w.Policy))

/// `Box.layout` - the `Flex | Grid | Masonry | Auto` union - read by the Box decoder and by an
/// `UpdateProp` at `Layout` (Phase 2967), so the two read one rule.
let private decodeBoxLayout (lpath: string) (j: Json) : Result<BoxLayout, DecodeError> =
    requireObject lpath j
    |> Result.bind (fun lfields ->
        requireDiscriminator lpath lfields
        |> Result.bind (fun ldisc ->
            match ldisc with
            | "Flex" ->
                let dirR =
                    requireField lpath lfields "direction" "Orientation"
                    |> Result.bind (decodeOrientation (lpath + ".direction"))

                let wrapR = fieldOrDefault lfields "wrap" false (requireBool (lpath + ".wrap"))

                let gapR =
                    match tryField lfields "gap" with
                    | None -> Ok Option.None
                    | Some v -> requireInt (lpath + ".gap") v |> Result.map Some

                match dirR, wrapR, gapR with
                | Ok d, Ok w, Ok g -> Ok(BoxLayout.Flex(d, w, g))
                | Error e, _, _
                | _, Error e, _
                | _, _, Error e -> Error e
            | "Grid" when
                tryField lfields "cols" |> Option.isNone
                && tryField lfields "columns" |> Option.isNone
                && tryField lfields "templateColumns" |> Option.isNone
                ->
                // Lenient AI-ingest (WIRE_FORMAT.md §3.6, 2026-07-17): a
                // Grid with NO column spec is the CSS auto-grid prior
                // (35 launch-eval cells, 8 tasks, every provider) — the
                // language already has the concept the author meant:
                // `Auto` (responsive auto-tile). Accept-and-canonicalise;
                // re-encode emits {"$type":"Auto"}.
                Ok BoxLayout.Auto
            | "Grid" ->
                let colsR =
                    // `TemplateColumns` present ⇒ `Cols` is documented-ignored,
                    // so an absent cols defaults to 1 rather than MISSING_FIELD
                    // (the 0.1.6 pilot's residual Grid failure shape).
                    match tryField lfields "cols", tryField lfields "columns" with
                    | None, None when (tryField lfields "templateColumns").IsSome -> Ok 1
                    | _ ->
                        requireFieldAliased lpath lfields "cols" [ "columns" ] "cols integer"
                        |> Result.bind (requireInt (lpath + ".cols"))

                let tcR =
                    match tryField lfields "templateColumns" with
                    | None -> Ok Option.None
                    | Some v -> requireString (lpath + ".templateColumns") v |> Result.map Some

                let gapR =
                    match tryField lfields "gap" with
                    | None -> Ok Option.None
                    | Some v -> requireInt (lpath + ".gap") v |> Result.map Some

                match colsR, tcR, gapR with
                | Ok c, Ok tc, Ok g -> Ok(BoxLayout.Grid(c, tc, g))
                | Error e, _, _
                | _, Error e, _
                | _, _, Error e -> Error e
            | "Masonry" ->
                // Phase 1082 — column-FILL. `cols` is REQUIRED
                // and must be a POSITIVE integer, following the
                // `srcSet` width floor: a masonry container with
                // zero or negative columns names a layout no
                // renderer can realise, and `0` reads as
                // "unspecified" to anyone who has not read the
                // spec, which is exactly why it must not decode.
                //
                // There is deliberately NO auto-column leniency
                // here of the kind `Grid` carries: a `Grid` with
                // no column spec canonicalises to `Auto` because
                // the language already owns that concept, whereas
                // a masonry with no column count has no existing
                // case to mean — silently rewriting it to `Auto`
                // would discard the author's whole intent.
                let colsR =
                    requireFieldAliased lpath lfields "cols" [ "columns" ] "positive integer column count"
                    |> Result.bind (fun v ->
                        match v with
                        | JNumber n when n > 0.0 && n = floor n -> Ok(int n)
                        | _ -> wrongType (lpath + ".cols") "JSON number (positive integer column count)")

                let gapR =
                    match tryField lfields "gap" with
                    | None -> Ok Option.None
                    | Some v -> requireInt (lpath + ".gap") v |> Result.map Some

                match colsR, gapR with
                | Ok c, Ok g -> Ok(BoxLayout.Masonry(c, g))
                | Error e, _
                | _, Error e -> Error e
            | "Auto" -> Ok BoxLayout.Auto
            | other -> unknownDuCase lpath other "Flex | Grid | Masonry | Auto"))

/// One `Tabs.tabHeaders` entry (§29.1), read by the Tabs decoder and by an `UpdateProp` at
/// `TabHeaders` (Phase 2967).
let private decodeTabHeader (path: string) (j: Json) : Result<TabHeader, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok hFields ->
        // `label`, `icon` and `disabled` are sibling members (§29.1).
        let labelR =
            requireField path hFields "label" "TabHeader.label TextSource"
            |> Result.bind (decodeTextSource (path + ".label"))

        let iconR =
            // Bare string since the swap (the IconSource wrapper
            // unwraps at this boundary).
            match tryField hFields "icon" with
            | None -> Ok Option.None
            | Some v -> decodeIconSource (path + ".icon") v |> Result.map (fun (IconSource s) -> Some s)

        let disabledR =
            match tryField hFields "disabled" with
            | None -> Ok Option.None
            | Some v -> decodeBindingBool (path + ".disabled") v |> Result.map Some

        match labelR, iconR, disabledR with
        | Error e, _, _ -> Error e
        | Ok label, Ok icon, Ok disabled ->
            Ok(
                { Label = label
                  Icon = icon
                  Disabled = disabled }
                : TabHeader
            )
        | _, Error e, _
        | _, _, Error e -> Error e

/// `Mount.channel`, read by the Mount decoder and by an `UpdateProp` at `Channel` (Phase 2967).
let private decodeGuestChannel (path: string) (j: Json) : Result<GuestChannel, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok chanFields ->
        let directionR =
            requireField path chanFields "direction" "channel direction string"
            |> Result.bind (requireString (path + ".direction"))
            |> Result.bind (fun s ->
                match s with
                | "OutOnly" -> Ok ChannelDirection.OutOnly
                | "TwoWay" -> Ok ChannelDirection.TwoWay
                | other ->
                    err
                        DecodeErrorCode.UNKNOWN_DU_CASE
                        (path + ".direction")
                        (sprintf "unknown ChannelDirection '%s'" other)
                        (Some "OutOnly | TwoWay"))

        let messageShapeR =
            match tryField chanFields "messageShape" with
            | None -> Ok None
            | Some v -> requireString (path + ".messageShape") v |> Result.map Some

        match directionR, messageShapeR with
        | Ok direction, Ok messageShape ->
            Ok(
                { Direction = direction
                  MessageShape = messageShape }
                : GuestChannel
            )
        | Error e, _
        | _, Error e -> Error e

let rec private decodeChildren
    (w: Walk)
    (path: string)
    (fields: Map<string, Json>)
    : Result<Node<obj> list, DecodeError> =
    match requireField path fields "children" "children Node list" with
    | Error e -> Error e
    | Ok v ->
        match requireArray (path + ".children") v with
        | Error e -> Error e
        | Ok xs -> traverseIndexed (fun i item -> decodeNodeAst (descend w) (sprintf "%s.children[%d]" path i) item) xs

and private decodeLayoutKind (w: Walk) (path: string) (j: Json) : Result<NodeKind<obj>, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        match requireDiscriminator path fields with
        | Error e -> Error e
        | Ok disc ->
            // Flat wire (WIRE_FORMAT §3.2): the layout spec fields are hoisted
            // directly into the kind object, so we read them from the kind
            // object's own `fields` at `path` (the `$type` key is ignored).
            let specPath = path
            let specFields = fields

            match disc with
            | "Box" ->
                let headingR =
                    match optFieldAliased specFields "heading" [ "title" ] with
                    | None -> Ok Option.None
                    | Some v -> decodeTextSource (specPath + ".heading") v |> Result.map Some

                let keepTogetherR =
                    match tryField specFields "keepTogether" with
                    | None -> Ok false
                    | Some v -> requireBool (specPath + ".keepTogether") v

                let breakBeforeR =
                    match tryField specFields "breakBefore" with
                    | None -> Ok false
                    | Some v -> requireBool (specPath + ".breakBefore") v

                let themeScopeR =
                    match tryField specFields "themeScope" with
                    | None -> Ok None
                    | Some v -> decodeThemeScopeMap (specPath + ".themeScope") v |> Result.map Some

                let keyBindingsR =
                    match tryField specFields "keyBindings" with
                    | None -> Ok []
                    | Some v -> decodeKeyBindings (specPath + ".keyBindings") v

                let rawRoleOpt = tryField specFields "role"

                match rawRoleOpt with
                | Some(JString "Separator") ->
                    // WIRE_FORMAT §16 lenient lowering (Phase 3159): a childless Box with
                    // legacy role `"Separator"` lowers to `NodeKind.Divider`. Non-empty
                    // children are refused cleanly as WRONG_TYPE.
                    let childrenEmptyR =
                        match tryField specFields "children" with
                        | None -> Ok()
                        | Some chV ->
                            requireArray (specPath + ".children") chV
                            |> Result.bind (fun items ->
                                if List.isEmpty items then
                                    Ok()
                                else
                                    wrongType
                                        (specPath + ".children")
                                        "empty array (legacy Separator Box cannot hold children)")

                    let orientationR =
                        match tryField specFields "layout" with
                        | None -> Ok Orientation.Horizontal
                        | Some lv ->
                            decodeBoxLayout (specPath + ".layout") lv
                            |> Result.map (function
                                | BoxLayout.Flex(Orientation.Vertical, _, _) -> Orientation.Vertical
                                | _ -> Orientation.Horizontal)

                    match
                        childrenEmptyR, orientationR, headingR, keepTogetherR, breakBeforeR, themeScopeR, keyBindingsR
                    with
                    | Ok(), Ok orientation, Ok heading, Ok _, Ok _, Ok _, Ok _ ->
                        Ok(
                            NodeKind.Divider
                                { Label = heading
                                  Orientation = orientation }
                        )
                    | Error e, _, _, _, _, _, _
                    | _, Error e, _, _, _, _, _
                    | _, _, Error e, _, _, _, _
                    | _, _, _, Error e, _, _, _
                    | _, _, _, _, Error e, _, _
                    | _, _, _, _, _, Error e, _
                    | _, _, _, _, _, _, Error e -> Error e
                | Some(JString "Dashboard") ->
                    // WIRE_FORMAT §16 lenient lowering (Phase 3159): legacy `"Dashboard"`
                    // lowers to `BoxRole.Section` + `BoxLayout.Auto` (never `Main`).
                    let childrenR = decodeChildren w specPath specFields

                    let layoutR =
                        match tryField specFields "layout" with
                        | None -> Ok BoxLayout.Auto
                        | Some lv ->
                            decodeBoxLayout (specPath + ".layout") lv
                            |> Result.map (fun _ -> BoxLayout.Auto)

                    match childrenR, headingR, layoutR, keepTogetherR, breakBeforeR, themeScopeR, keyBindingsR with
                    | Ok children, Ok heading, Ok layout, Ok keepTogether, Ok breakBefore, Ok themeScope, Ok keyBindings ->
                        Ok(
                            NodeKind.Box
                                { Layout = layout
                                  Role = BoxRole.Section
                                  Heading = heading
                                  Children = children
                                  KeepTogether = keepTogether
                                  BreakBefore = breakBefore
                                  ThemeScope = themeScope
                                  KeyBindings = keyBindings }
                        )
                    | Error e, _, _, _, _, _, _
                    | _, Error e, _, _, _, _, _
                    | _, _, Error e, _, _, _, _
                    | _, _, _, Error e, _, _, _
                    | _, _, _, _, Error e, _, _
                    | _, _, _, _, _, Error e, _
                    | _, _, _, _, _, _, Error e -> Error e
                | _ ->
                    let childrenR = decodeChildren w specPath specFields

                    let roleR =
                        match rawRoleOpt with
                        | None -> Ok BoxRole.Group
                        | Some(JString "Card") -> Ok BoxRole.Section
                        | Some v -> decodeBoxRole (specPath + ".role") v

                    let layoutR =
                        requireField specPath specFields "layout" "layout object"
                        |> Result.bind (decodeBoxLayout (specPath + ".layout"))

                    match
                        childrenR, headingR, roleR, layoutR, keepTogetherR, breakBeforeR, themeScopeR, keyBindingsR
                    with
                    | Ok children,
                      Ok heading,
                      Ok role,
                      Ok layout,
                      Ok keepTogether,
                      Ok breakBefore,
                      Ok themeScope,
                      Ok keyBindings ->
                        Ok(
                            NodeKind.Box
                                { Layout = layout
                                  Role = role
                                  Heading = heading
                                  Children = children
                                  KeepTogether = keepTogether
                                  BreakBefore = breakBefore
                                  ThemeScope = themeScope
                                  KeyBindings = keyBindings }
                        )
                    | Error e, _, _, _, _, _, _, _
                    | _, Error e, _, _, _, _, _, _
                    | _, _, Error e, _, _, _, _, _
                    | _, _, _, Error e, _, _, _, _
                    | _, _, _, _, Error e, _, _, _
                    | _, _, _, _, _, Error e, _, _
                    | _, _, _, _, _, _, Error e, _
                    | _, _, _, _, _, _, _, Error e -> Error e
            | "SplitPanel" ->
                let childrenR = decodeChildren w specPath specFields

                let weightR =
                    requireField specPath specFields "weight" "weight float"
                    |> Result.bind (requireFloat (specPath + ".weight"))

                // Phase 3342 (D119) — interactive resizable and collapsible SplitPanel fields.
                // `weightStateKey` and `collapsedStateKey` must be non-blank strings outside
                // the host-reserved `host.` prefix; `minWeight` and `maxWeight` must be finite
                // numbers satisfying `0.05 <= effectiveMin <= effectiveMax <= 0.95`.
                let decodeSplitStateKey (fieldName: string) =
                    let fieldPath = specPath + "." + fieldName

                    match tryField specFields fieldName with
                    | None -> Ok None
                    | Some kJ ->
                        requireString fieldPath kJ
                        |> Result.bind (fun key ->
                            if String.IsNullOrWhiteSpace key then
                                wrongType fieldPath "a non-empty stateKey string"
                            elif Fuaran.UI.StateKeyPolicy.isHostReserved key then
                                wrongType fieldPath "a stateKey outside the host-reserved 'host.' prefix"
                            else
                                Ok(Some key))

                let decodeSplitBound (fieldName: string) =
                    let fieldPath = specPath + "." + fieldName

                    match tryField specFields fieldName with
                    | None -> Ok None
                    | Some bJ ->
                        requireFloat fieldPath bJ
                        |> Result.bind (fun v ->
                            if Double.IsNaN v || Double.IsInfinity v || v < 0.05 || v > 0.95 then
                                wrongType fieldPath "a finite number in [0.05, 0.95]"
                            else
                                Ok(Some v))

                let weightStateKeyR = decodeSplitStateKey "weightStateKey"
                let collapsedStateKeyR = decodeSplitStateKey "collapsedStateKey"
                let minWeightR = decodeSplitBound "minWeight"
                let maxWeightR = decodeSplitBound "maxWeight"

                match childrenR, weightR, weightStateKeyR, collapsedStateKeyR, minWeightR, maxWeightR with
                | Ok children, Ok weight, Ok weightStateKey, Ok collapsedStateKey, Ok minWeight, Ok maxWeight ->
                    let effMin = minWeight |> Option.defaultValue 0.05
                    let effMax = maxWeight |> Option.defaultValue 0.95

                    if effMin > effMax then
                        wrongType (specPath + ".maxWeight") "a bound >= minWeight"
                    else
                        Ok(
                            NodeKind.SplitPanel
                                { Weight = weight
                                  Children = children
                                  WeightStateKey = weightStateKey
                                  CollapsedStateKey = collapsedStateKey
                                  MinWeight = minWeight
                                  MaxWeight = maxWeight }
                        )
                | Error e, _, _, _, _, _
                | _, Error e, _, _, _, _
                | _, _, Error e, _, _, _
                | _, _, _, Error e, _, _
                | _, _, _, _, Error e, _
                | _, _, _, _, _, Error e -> Error e
            | "Tabs" ->
                let childrenR = decodeChildren w specPath specFields

                let orientationR =
                    // 0.2.0 — omitted-when-Horizontal on both boundaries.
                    match tryField specFields "orientation" with
                    | None -> Ok Orientation.Horizontal
                    | Some v -> decodeOrientation (specPath + ".orientation") v

                // Additive optional decoders.
                // `activeIndex` (Phase 126, restated Phase 1585):
                // OMIT-AT-DEFAULT. The IDL declares it
                // `omitDefault (Binding.Static (Some 0))`, so the encoder
                // emits it only when it differs from that identity and
                // absence means `Binding.Static (Some 0)` BY CONTRACT —
                // not, as this note read until 1585, by tolerance of legacy
                // wire predating the field. `onSelect` /
                // `onSelectTag` (Phase 426): a present `"<closure>"`
                // sentinel decodes to the inert placeholder `Some`; an
                // absent key decodes to `None` — the shape that arms the
                // renderer's ActiveIndex/ActiveTag write-back default.
                let tabHeadersR =
                    match tryField specFields "tabHeaders" with
                    | None -> Ok Option.None
                    | Some v ->
                        requireArray (specPath + ".tabHeaders") v
                        |> Result.bind (fun items ->
                            items
                            |> List.mapi (fun i it -> i, it)
                            |> traverse (fun (i, it) -> decodeTabHeader (sprintf "%s.tabHeaders[%d]" specPath i) it))
                        |> Result.map Some

                let tabTagsR =
                    match tryField specFields "tabTags" with
                    | None -> Ok Option.None
                    | Some v ->
                        requireArray (specPath + ".tabTags") v
                        |> Result.bind (fun items ->
                            items
                            |> List.mapi (fun i it -> i, it)
                            |> traverse (fun (i, it) -> requireString (sprintf "%s.tabTags[%d]" specPath i) it))
                        |> Result.map Some

                let activeTagR =
                    match tryField specFields "activeTag" with
                    | None -> Ok Option.None
                    | Some v -> decodeBindingString (specPath + ".activeTag") v |> Result.map Some

                let activeIndexR =
                    match tryField specFields "activeIndex" with
                    | None -> Ok(Binding.Static(Some 0))
                    | Some v -> decodeBindingInt (specPath + ".activeIndex") v

                match childrenR, orientationR, tabHeadersR, tabTagsR, activeTagR, activeIndexR with
                | Ok children, Ok orientation, Ok tabHeaders, Ok tabTags, Ok activeTag, Ok activeIndex ->
                    Ok(
                        NodeKind.Tabs
                            { Orientation = orientation
                              Children = children
                              ActiveIndex = activeIndex
                              OnSelect =
                                (match tryField specFields "onSelect" with
                                 | Some _ -> Some(fun _ -> Action.Chain [])
                                 | None -> Option.None)
                              TabHeaders = tabHeaders
                              TabTags = tabTags
                              ActiveTag = activeTag
                              OnSelectTag =
                                (match tryField specFields "onSelectTag" with
                                 | Some _ -> Some(fun _ -> Action.Chain [])
                                 | None -> Option.None) }
                    )
                | Error e, _, _, _, _, _
                | _, Error e, _, _, _, _
                | _, _, Error e, _, _, _
                | _, _, _, Error e, _, _
                | _, _, _, _, Error e, _
                | _, _, _, _, _, Error e -> Error e
            | "Stepper" ->
                let childrenR = decodeChildren w specPath specFields

                let activeR =
                    fieldOrDefault
                        specFields
                        "activeStep"
                        (Binding.Static(Some 0))
                        (decodeBindingInt (specPath + ".activeStep"))

                // `onSelect` is a closure → a present sentinel reconstructs
                // a no-op `Some` (re-encodes to the same sentinel; behaviour
                // can't round-trip); an absent key decodes `None` — mirrors
                // Tabs. The slot is an option since the swap.
                match childrenR, activeR with
                | Ok children, Ok active ->
                    Ok(
                        NodeKind.Stepper
                            { ActiveStep = active
                              Children = children
                              OnSelect =
                                (match tryField specFields "onSelect" with
                                 | Some _ -> Some(fun _ -> Action.Chain [])
                                 | None -> Option.None) }
                    )
                | Error e, _
                | _, Error e -> Error e
            | "SummaryList" ->
                let childrenR = decodeChildren w specPath specFields

                let headingR =
                    match optFieldAliased specFields "heading" [ "title" ] with
                    | None -> Ok None
                    | Some v -> decodeTextSource (specPath + ".heading") v |> Result.map Some

                match childrenR, headingR with
                | Ok children, Ok heading ->
                    Ok(
                        NodeKind.SummaryList
                            { Heading = heading
                              Children = children }
                    )
                | Error e, _
                | _, Error e -> Error e
            | "Disclosure" ->
                // Additive typed accordion. `heading` is required
                // (TextSource); `open` (a `Binding<bool>`) and `defaultOpen`
                // (a bool) are required too: idl.json declares both with no
                // default, so an absent one is MISSING_FIELD at its own path,
                // as on every other host (Phase 2961, ruled 2026-12-03);
                // `onToggle` (Phase 426): a present `"<closure>"` sentinel
                // decodes to the inert placeholder `Some`; an absent key
                // decodes to `None`, arming the `Open` write-back default.
                let childrenR = decodeChildren w specPath specFields

                let headingR =
                    requireFieldAliased specPath specFields "heading" [ "title" ] "TextSource heading"
                    |> Result.bind (decodeTextSource (specPath + ".heading"))

                let openR =
                    requireField specPath specFields "open" "Binding<bool> open"
                    |> Result.bind (decodeBindingBool (specPath + ".open"))

                let defaultOpenR =
                    requireField specPath specFields "defaultOpen" "bool defaultOpen"
                    |> Result.bind (requireBool (specPath + ".defaultOpen"))

                match childrenR, headingR, openR, defaultOpenR with
                | Ok children, Ok heading, Ok openB, Ok defOpen ->
                    Ok(
                        NodeKind.Disclosure
                            { Heading = heading
                              Open = openB
                              OnToggle =
                                (match tryField specFields "onToggle" with
                                 | Some _ -> Some(fun _ -> Action.Chain [])
                                 | None -> Option.None)
                              Children = children
                              DefaultOpen = defOpen }
                    )
                | Error e, _, _, _
                | _, Error e, _, _
                | _, _, Error e, _
                | _, _, _, Error e -> Error e
            | "Modal" ->
                // Phase 289 — overlay dialog. `open` is required (visibility
                // binding); `dismissable` required bool; `onDismiss` is a
                // wire-survivable Action (decoded via decodeAction, like
                // Form.OnSubmit) — optional since Phase 426: absent ⇒ `None`,
                // arming the `Open` write-back default; `heading` optional.
                let childrenR = decodeChildren w specPath specFields

                let openR =
                    requireField specPath specFields "open" "Binding<bool> open"
                    |> Result.bind (decodeBindingBool (specPath + ".open"))

                let dismissableR =
                    // Phase 2300 — omit-at-default `true`: a modal is dismissable
                    // unless it says otherwise (every corpus modal carried `true`).
                    fieldOrDefault specFields "dismissable" true (requireBool (specPath + ".dismissable"))

                let onDismissR =
                    match tryField specFields "onDismiss" with
                    | None -> Ok Option.None
                    | Some v -> decodeAction (specPath + ".onDismiss") v |> Result.map Some

                let headingR =
                    match optFieldAliased specFields "heading" [ "title" ] with
                    | None -> Ok None
                    | Some v -> decodeTextSource (specPath + ".heading") v |> Result.map Some

                // Phase 1119 — `modality` is omitted at `Modal`, so absence
                // restores the pre-1119 blocking dialog. A present value
                // outside the pair is UNKNOWN_DU_CASE and a present
                // non-string is WRONG_TYPE: two decoder arms, two falsifiers.
                let modalityR =
                    match tryField specFields "modality" with
                    | None -> Ok ModalityKind.Modal
                    | Some v -> decodeModalityKind (specPath + ".modality") v

                // `anchor` is a NodeId. Decode admits ANY string — whether it
                // names a node in this tree is a question about the whole
                // tree, which a per-node decoder cannot answer and which the
                // pre-emit validator answers (FUARAN122). A dangling anchor
                // is therefore a validator finding, never a decode refusal.
                let anchorR =
                    match tryField specFields "anchor" with
                    | None -> Ok None
                    | Some v -> requireString (specPath + ".anchor") v |> Result.map Some

                match childrenR, openR, dismissableR, onDismissR, headingR, modalityR, anchorR with
                | Ok children, Ok openB, Ok dismissable, Ok onDismiss, Ok heading, Ok modality, Ok anchor ->
                    Ok(
                        NodeKind.Modal
                            { Open = openB
                              Heading = heading
                              Dismissable = dismissable
                              Children = children
                              OnDismiss = onDismiss
                              Modality = modality
                              Anchor = anchor }
                    )
                | Error e, _, _, _, _, _, _
                | _, Error e, _, _, _, _, _
                | _, _, Error e, _, _, _, _
                | _, _, _, Error e, _, _, _
                | _, _, _, _, Error e, _, _
                | _, _, _, _, _, Error e, _
                | _, _, _, _, _, _, Error e -> Error e
            | "ScrollArea" ->
                // Phase 289 — overflow/scroll container. `orientation` required
                // (scroll axis); optional maxHeight/maxWidth (pixels) decode to
                // None when absent.
                let childrenR = decodeChildren w specPath specFields

                let orientationR =
                    requireField specPath specFields "orientation" "ScrollOrientation"
                    |> Result.bind (decodeScrollOrientation (specPath + ".orientation"))

                let maxHeightR =
                    match tryField specFields "maxHeight" with
                    | None -> Ok Option.None
                    | Some v -> requireInt (specPath + ".maxHeight") v |> Result.map Some

                let maxWidthR =
                    match tryField specFields "maxWidth" with
                    | None -> Ok Option.None
                    | Some v -> requireInt (specPath + ".maxWidth") v |> Result.map Some

                let followEndR =
                    match tryField specFields "followEnd" with
                    | None -> Ok false
                    | Some v -> requireBool (specPath + ".followEnd") v

                match childrenR, orientationR, maxHeightR, maxWidthR, followEndR with
                | Ok children, Ok orientation, Ok maxHeight, Ok maxWidth, Ok followEnd ->
                    Ok(
                        NodeKind.ScrollArea
                            { Orientation = orientation
                              Children = children
                              MaxHeight = maxHeight
                              MaxWidth = maxWidth
                              FollowEnd = followEnd }
                    )
                | Error e, _, _, _, _
                | _, Error e, _, _, _
                | _, _, Error e, _, _
                | _, _, _, Error e, _
                | _, _, _, _, Error e -> Error e
            | s -> unknownDuCase path s (String.concat " | " layoutNodeKinds)

and private decodeNodeKind (w: Walk) (path: string) (j: Json) : Result<NodeKind<obj>, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        match requireDiscriminator path fields with
        | Error e -> Error e
        // The four behavioural categories are flat on the wire (WIRE_FORMAT
        // §3.2): the `kind` object carries the primitive discriminator
        // directly, so we route each primitive to its inner decoder and
        // recover the category here. The name-sets are the module-level
        // `layoutNodeKinds` / `displayNodeKinds` / `inputNodeKinds` /
        // `visNodeKinds` — the SAME lists `wrongNodeKindHint` is projected
        // from, so dispatch and hint cannot drift apart. They MUST stay in
        // sync with the four inner decoders, the encoder, and SchemaGen — the
        // §11 forward-coupling surface. An unrecognised discriminator falls
        // through to WRONG_NODE_KIND below.
        //
        // Phase 1020 — the host's declared admission policy is consulted FIRST,
        // before any family decoder runs, which is the whole economy of the
        // mechanism: a refused kind costs the discriminator read and nothing
        // else. The guard is narrowed to kinds the vocabulary RECOGNISES so an
        // unknown discriminator still reports WRONG_NODE_KIND — under a policy
        // as without one — because "no such kind" and "not admitted here" are
        // different facts and the author repairs them differently.
        | Ok s when List.contains s knownNodeKinds && not (DecodePolicy.admits w.Policy s) ->
            err
                DecodeErrorCode.KIND_NOT_ADMITTED
                (path + ".$type")
                (sprintf "node kind '%s' is not admitted by decode policy '%s'" s w.Policy.Identity)
                (Some(DecodePolicy.hint w.Policy))
        | Ok s when List.contains s layoutNodeKinds ->
            // Phase 692 — the family decoders now build flat NodeKind cases
            // directly; the category wrappers they used to re-wrap into are gone.
            decodeLayoutKind w path j
        | Ok s when List.contains s displayNodeKinds -> decodeDisplayKind path j
        | Ok s when List.contains s inputNodeKinds -> decodeInputKind path j
        | Ok s when List.contains s visNodeKinds -> decodeVisKind path j
        | Ok "Custom" ->
            Bridge.decodeAt path (Fuaran.UI.Generated.decodeCustomSpecAllWith policy) j
            |> Result.map NodeKind.Custom
        | Ok "ErrorBoundary" ->
            // Mirror the encoder's `child` +
            // `fallback` field pair back into the typed
            // `ErrorBoundarySpec<obj>`. Both fields are required (the
            // boundary is meaningless without either half).
            let childR =
                requireField path fields "child" "ErrorBoundary child Node"
                |> Result.bind (decodeNodeAst (descend w) (path + ".child"))

            let fallbackR =
                requireField path fields "fallback" "ErrorBoundary fallback Node"
                |> Result.bind (decodeNodeAst (descend w) (path + ".fallback"))

            match childR, fallbackR with
            | Ok child, Ok fallback -> Ok(NodeKind.ErrorBoundary { Child = child; Fallback = fallback })
            | Error e, _
            | _, Error e -> Error e
        | Ok "Switch" ->
            // Mirror the encoder (Phase 392): `stateKey` (string), `cases`
            // (array of `{child,match}` objects), `default` (Node). All three
            // required. Duplicate `match` values are NOT a decode error —
            // first-match-wins keeps decode structural; the validator
            // (FUARAN082) flags them, mirroring FragmentDecl name-collision
            // handling (§WIRE_FORMAT decoder is structural, six codes only).
            // Phase 768 — the selector is `on` (any Binding) or the compact
            // `stateKey` (the State form's canonical spelling). Both absent
            // keeps the stateKey MISSING_FIELD, so the existing reject
            // fixture's error is byte-identical.
            let stateKeyR =
                match tryField fields "on" with
                | Some onJ -> decodeBindingString (path + ".on") onJ
                | None ->
                    requireField path fields "stateKey" "Switch stateKey string"
                    |> Result.bind (requireString (path + ".stateKey"))
                    |> Result.map (fun key -> Binding.State(key, None))

            let casesR =
                match requireField path fields "cases" "Switch cases array" with
                | Error e -> Error e
                | Ok v ->
                    match requireArray (path + ".cases") v with
                    | Error e -> Error e
                    | Ok xs ->
                        xs
                        |> traverseIndexed (fun i item ->
                            let casePath = sprintf "%s.cases[%d]" path i

                            match requireObject casePath item with
                            | Error e -> Error e
                            | Ok caseFields ->
                                // Fuaran-UI Phase 1535 — a case selects on a string
                                // `match` XOR a predicate `when` (a `Binding<bool>`
                                // evaluated at render time). Exactly one; both and
                                // neither are refused, naming both fields, on the
                                // Phase 818 `value` / `valueFrom` precedent.
                                //
                                // The refusal is here rather than left to the
                                // renderer because "neither" has no rendering: a case
                                // that names no condition is not a case that never
                                // matches, it is a document whose author meant
                                // something the wire cannot say.
                                let selectorR: Result<string option * Binding<bool> option, DecodeError> =
                                    match tryField caseFields "match", tryField caseFields "when" with
                                    | Some _, Some _ ->
                                        err
                                            DecodeErrorCode.WRONG_TYPE
                                            (casePath + ".when")
                                            "Switch case carries both 'match' and 'when' — exactly one is allowed"
                                            (Some
                                                "either 'match' (a literal string compared against the switch's `on` selector) or 'when' (a Binding<bool> predicate evaluated at render time, needing no selector); remove one")
                                    | None, None ->
                                        missingField
                                            casePath
                                            "match"
                                            "a literal string under 'match' (compared against the switch's `on` selector), or a Binding<bool> under 'when' (a predicate evaluated at render time)"
                                    | Some mJ, None ->
                                        requireString (casePath + ".match") mJ |> Result.map (fun m -> Some m, None)
                                    | None, Some wJ ->
                                        decodeBindingBool (casePath + ".when") wJ |> Result.map (fun b -> None, Some b)

                                let childR =
                                    requireField casePath caseFields "child" "Switch case child Node"
                                    |> Result.bind (decodeNodeAst (descend w) (casePath + ".child"))

                                match selectorR, childR with
                                | Ok(m, w'), Ok child -> Ok({ Match = m; When = w'; Child = child }: SwitchCase<obj>)
                                | Error e, _
                                | _, Error e -> Error e)

            let defaultR =
                requireField path fields "default" "Switch default Node"
                |> Result.bind (decodeNodeAst (descend w) (path + ".default"))

            // Phase 1122 — the timed-advance interval. OPTIONAL, and a present
            // value must be a POSITIVE integer, following the `Masonry.cols`
            // floor exactly: `0` reads as "off" to an emitter that has not read
            // the spec, the language already HAS a spelling for off (an absent
            // key), and canonicalising the two together would make one document
            // shape mean two things while telling the emitter nothing. So it is
            // refused, and the message names the bound a repairing author has to
            // come back under.
            //
            // WRONG_TYPE rather than a code of its own: this is the same class
            // as `Masonry.cols` and `srcSet`'s width floor — a number outside
            // the slot's value space, with no legal set to name back.
            let autoAdvanceR =
                match tryField fields "autoAdvanceMs" with
                | None -> Ok Option.None
                | Some v -> decodeAutoAdvanceMs (path + ".autoAdvanceMs") v |> Result.map Some

            match stateKeyR, casesR, defaultR, autoAdvanceR with
            | Ok on, Ok cases, Ok defaultNode, Ok autoAdvanceMs ->
                Ok(
                    NodeKind.Switch
                        { On = on
                          Cases = cases
                          Default = defaultNode
                          AutoAdvanceMs = autoAdvanceMs }
                )
            | Error e, _, _, _
            | _, Error e, _, _
            | _, _, Error e, _
            | _, _, _, Error e -> Error e
        | Ok "FragmentDecl" ->
            // Mirror the encoder's `name` +
            // `body` field pair. Both required — a decl without a name
            // is unresolvable and a decl without a body has nothing to
            // expand. The body decodes via the recursive `decodeNodeAst`
            // so nested fragment declarations / refs round-trip cleanly.
            let nameR =
                requireField path fields "name" "FragmentDecl name string"
                |> Result.bind (requireString (path + ".name"))

            let bodyR =
                requireField path fields "body" "FragmentDecl body Node"
                |> Result.bind (decodeNodeAst (descend w) (path + ".body"))

            // Phase 180 — `holes` + `effect` are additive; absent ⇒ degenerate
            // fixed-body (zero holes, pure-deterministic). Phase 1670 — both are
            // OMIT-AT-DEFAULT slots now, so absence RESTORES the degenerate value
            // rather than producing a second spelling of it, and the encoder omits
            // that value again on the way out. This mirrors the generated
            // decoder's `dDef`, which is the contract this hand-written decoder
            // exists to reproduce.
            let holesR =
                match tryField fields "holes" with
                | None -> Ok []
                | Some h ->
                    requireArray (path + ".holes") h
                    |> Result.bind (traverseIndexed (fun i -> decodeHoleDecl (sprintf "%s.holes[%d]" path i)))

            let effectR =
                match tryField fields "effect" with
                | None -> Ok EffectClass.pureDeterministic
                | Some e -> decodeEffectClass (path + ".effect") e

            match nameR, bodyR, holesR, effectR with
            | Ok name, Ok body, Ok holes, Ok effect ->
                Ok(
                    NodeKind.FragmentDecl
                        { Name = name
                          Body = body
                          Holes = holes
                          Effect = effect }
                )
            | Error e, _, _, _
            | _, Error e, _, _
            | _, _, Error e, _
            | _, _, _, Error e -> Error e
        | Ok "FragmentRef" ->
            // Mirror the encoder's `name` + optional `args` shape. The referenced
            // fragment's body lives at its decl site, not duplicated here; `args`
            // (Phase 180) is additive — absent ⇒ degenerate zero-arg ref.
            let nameR =
                requireField path fields "name" "FragmentRef name string"
                |> Result.bind (requireString (path + ".name"))

            let argR (argPath: string) (j: Json) : Result<FragmentArg<obj>, DecodeError> =
                match requireObject argPath j with
                | Error e -> Error e
                | Ok argFields ->
                    match requireDiscriminator argPath argFields with
                    | Error e -> Error e
                    | Ok "SlotArg" ->
                        requireField argPath argFields "tree" "SlotArg tree Node"
                        |> Result.bind (decodeNodeAst (descend w) (argPath + ".tree"))
                        |> Result.map FragmentArg.SlotArg
                    | Ok _ ->
                        // Int | Float | Bool | Str — a value argument (the
                        // FragmentArg cases are typed since the swap).
                        decodeScalarTyped argPath j
                        |> Result.map (fun s ->
                            match s with
                            | Scalar.Int v -> FragmentArg.Int v
                            | Scalar.Float v -> FragmentArg.Float v
                            | Scalar.Bool v -> FragmentArg.Bool v
                            | Scalar.Str v -> FragmentArg.Str v)

            let argsR =
                match tryField fields "args" with
                | None -> Ok None
                | Some a ->
                    match requireMap (path + ".args") a with
                    | Error e -> Error e
                    | Ok argFields ->
                        argFields
                        |> Map.toList
                        |> traverse (fun (k, v) ->
                            argR (path + ".args." + k) v |> Result.map (fun decoded -> k, decoded))
                        |> Result.map (Map.ofList >> Some)

            match nameR, argsR with
            | Ok name, Ok args -> Ok(NodeKind.FragmentRef { Name = name; Args = args })
            | Error e, _
            | _, Error e -> Error e
        | Ok "Mount" ->
            // Isolation/embedding boundary (Phase 265, §4o). Mirror the encoder:
            // required `scopeId` + `channel` + `capabilities`; optional `inputs`
            // (additive, absent ⇒ empty), reusing the FragmentArg scalar/slot
            // decode. `onBubble` is a closure sentinel on the wire and decodes to
            // the canonical no-op action (`Action.Chain []`). A malformed Mount
            // surfaces a structured DecodeError, never a throw (default-deny).
            let scopeIdR =
                requireField path fields "scopeId" "Mount scopeId string"
                |> Result.bind (requireString (path + ".scopeId"))

            let channelR =
                requireField path fields "channel" "Mount channel object"
                |> Result.bind (decodeGuestChannel (path + ".channel"))

            let capabilitiesR =
                match requireField path fields "capabilities" "Mount capabilities array" with
                | Error e -> Error e
                | Ok capsJson ->
                    requireArray (path + ".capabilities") capsJson
                    |> Result.bind (traverseIndexed (fun i j -> requireString (sprintf "%s.capabilities[%d]" path i) j))

            let inputsR =
                match tryField fields "inputs" with
                | None -> Ok None
                | Some a ->
                    match requireMap (path + ".inputs") a with
                    | Error e -> Error e
                    | Ok argFields ->
                        argFields
                        |> Map.toList
                        |> traverse (fun (k, v) ->
                            let argPath = path + ".inputs." + k

                            (match requireObject argPath v with
                             | Error e -> Error e
                             | Ok af ->
                                 match requireDiscriminator argPath af with
                                 | Error e -> Error e
                                 | Ok "SlotArg" ->
                                     requireField argPath af "tree" "SlotArg tree Node"
                                     |> Result.bind (decodeNodeAst (descend w) (argPath + ".tree"))
                                     |> Result.map FragmentArg.SlotArg
                                 | Ok _ ->
                                     decodeScalarTyped argPath v
                                     |> Result.map (fun s ->
                                         match s with
                                         | Scalar.Int sv -> FragmentArg.Int sv
                                         | Scalar.Float sv -> FragmentArg.Float sv
                                         | Scalar.Bool sv -> FragmentArg.Bool sv
                                         | Scalar.Str sv -> FragmentArg.Str sv))
                            |> Result.map (fun decoded -> k, decoded))
                        |> Result.map (Map.ofList >> Some)

            match scopeIdR, channelR, capabilitiesR, inputsR with
            | Ok scopeId, Ok channel, Ok capabilities, Ok inputs ->
                Ok(
                    NodeKind.Mount
                        { ScopeId = scopeId
                          Inputs = inputs
                          Channel = channel
                          // Wire `onBubble` is a sentinel; presence decodes to a
                          // no-op `Some` so re-encode stays byte-identical.
                          OnBubble =
                            (match tryField fields "onBubble" with
                             | Some _ -> Some(fun _ -> Action.Chain [])
                             | None -> Option.None)
                          Capabilities = capabilities }
                )
            | Error e, _, _, _
            | _, Error e, _, _
            | _, _, Error e, _
            | _, _, _, Error e -> Error e
        | Ok s ->
            // Phase 1772 — a RECORDED near-miss token is answered with the repair
            // the 2026-09-03 triage named; every other token keeps the pre-1772
            // message byte for byte, which is the acceptance and is why the repair
            // is APPENDED to that message rather than replacing it.
            //
            // The hint is `wrongNodeKindHint` in both cases. A near-miss author
            // gets the specific repair AND the whole vocabulary: narrowing the hint
            // to the one kind would trade a true statement about the vocabulary for
            // a guess about the intent, and the guess is the half that can be wrong.
            let message =
                match nodeKindNearMiss s with
                | Some repair -> sprintf "unknown NodeKind discriminator '%s' — %s" s repair
                | None -> sprintf "unknown NodeKind discriminator '%s'" s

            err DecodeErrorCode.WRONG_NODE_KIND (path + ".$type") message (Some wrongNodeKindHint)

and private decodeAccessibility (path: string) (j: Json) : Result<Accessibility, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        // Phase 959 — the near-miss check runs BEFORE the slot reads, matching
        // the `FormField` ordering, so a trait carrying both `ariaLabel` and a
        // well-formed `label` still names the ignored key rather than decoding
        // half the author's intent in silence.
        let nearMissR = accessibilityNearMiss path fields

        let labelR =
            match tryField fields "label" with
            | None -> Ok None
            | Some v -> decodeBindingString (path + ".label") v |> Result.map Some

        let labelledByR =
            match tryField fields "labelledBy" with
            | None -> Ok None
            | Some v -> requireString (path + ".labelledBy") v |> Result.map Some

        let describedByR =
            match tryField fields "describedBy" with
            | None -> Ok None
            | Some v -> requireString (path + ".describedBy") v |> Result.map Some

        let roleR =
            match tryField fields "role" with
            | None -> Ok None
            | Some v -> decodeAriaRole (path + ".role") v |> Result.map Some

        let liveR =
            match tryField fields "liveRegion" with
            | None -> Ok None
            | Some v -> decodeLiveRegion (path + ".liveRegion") v |> Result.map Some

        let hiddenR =
            match tryField fields "hidden" with
            | None -> Ok None
            | Some v -> decodeBindingBool (path + ".hidden") v |> Result.map Some

        // Phase 1812 — `speak`: the node's spoken rendering for a voice
        // surface, a `TextSource` exactly as `tooltip` is (authored, translated
        // content). Decoded and preserved here; inert to every visual renderer
        // and never a source for `aria-label`.
        let speakR =
            match tryField fields "speak" with
            | None -> Ok None
            | Some v -> decodeTextSource (path + ".speak") v |> Result.map Some

        match nearMissR, labelR, labelledByR, describedByR, roleR, liveR, hiddenR, speakR with
        | Ok(), Ok label, Ok labelledBy, Ok describedBy, Ok role, Ok liveRegion, Ok hidden, Ok speak ->
            Ok
                { Label = label
                  LabelledBy = labelledBy
                  DescribedBy = describedBy
                  Role = role
                  Speak = speak
                  LiveRegion = liveRegion
                  Hidden = hidden }
        | Error e, _, _, _, _, _, _, _
        | _, Error e, _, _, _, _, _, _
        | _, _, Error e, _, _, _, _, _
        | _, _, _, Error e, _, _, _, _
        | _, _, _, _, Error e, _, _, _
        | _, _, _, _, _, Error e, _, _
        | _, _, _, _, _, _, Error e, _
        | _, _, _, _, _, _, _, Error e -> Error e

and private decodeStateBehaviour (w: Walk) (path: string) (j: Json) : Result<StateBehaviour<obj>, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let onLoadingR =
            match tryField fields "onLoading" with
            | None -> Ok None
            | Some v -> decodeNodeAst (descend w) (path + ".onLoading") v |> Result.map Some

        let onEmptyR =
            match tryField fields "onEmpty" with
            | None -> Ok None
            | Some v -> decodeNodeAst (descend w) (path + ".onEmpty") v |> Result.map Some

        // The encoder writes OnError as a `<closure>` sentinel string when
        // present (the rendering closure is opaque). Decode `<closure>`
        // back to Some (fun _ -> placeholderClosureNode); decode missing
        // to None.
        let onErrorR: Result<(ErrorPayload -> Node<obj>) option, DecodeError> =
            match tryField fields "onError" with
            | None -> Ok None
            | Some _ -> Ok(Some(fun _ -> placeholderClosureNode))

        match onLoadingR, onEmptyR, onErrorR with
        | Ok onLoading, Ok onEmpty, Ok onError ->
            Ok
                { OnLoading = onLoading
                  OnEmpty = onEmpty
                  OnError = onError }
        | Error e, _, _
        | _, Error e, _
        | _, _, Error e -> Error e

and private decodeSemanticStyle (path: string) (j: Json) : Result<SemanticStyle, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        // Phase 460 — `tone` / `weight` / `emphasis` join `role` / `voice` as
        // omitted-when-default on the wire; restore the identity default on
        // absence (`ToneVariant.Default` / `StyleWeight.Standard` /
        // `Emphasis.Normal`). Explicit values keep decoding (read-compat).
        let toneR =
            match tryField fields "tone" with
            | None -> Ok ToneVariant.Default
            | Some v -> decodeTone (path + ".tone") v

        let weightR =
            match tryField fields "weight" with
            | None -> Ok StyleWeight.Standard
            | Some v -> decodeWeight (path + ".weight") v

        let emphasisR =
            match tryField fields "emphasis" with
            | None -> Ok Emphasis.Normal
            | Some v -> decodeEmphasis (path + ".emphasis") v

        // `role` / `voice` (Phase 147) are optional on the wire — omitted at
        // their defaults (`StyleRole.None` / `FontVoice.Default`); restore the
        // default on absence.
        let roleR =
            match tryField fields "role" with
            | None -> Ok StyleRole.None
            | Some v -> decodeStyleRole (path + ".role") v

        let voiceR =
            match tryField fields "voice" with
            | None -> Ok FontVoice.Default
            | Some v -> decodeFontVoice (path + ".voice") v

        // `direction` (Phase 1472) is optional on the wire — omitted at
        // `TextDirection.Auto`, which is what every pre-1472 document says by
        // saying nothing — so absence restores the default and a present token
        // is decoded strictly.
        let directionR =
            match tryField fields "direction" with
            | None -> Ok TextDirection.Auto
            | Some v -> decodeTextDirection (path + ".direction") v

        // `appearance` / `surface` (Phase 3158) are optional on the wire —
        // omitted at `Auto`; restore the identity default on absence.
        let appearanceR =
            match tryField fields "appearance" with
            | None -> Ok Appearance.Auto
            | Some v -> decodeAppearance (path + ".appearance") v

        let surfaceR =
            match tryField fields "surface" with
            | None -> Ok SurfaceRole.Auto
            | Some v -> decodeSurfaceRole (path + ".surface") v

        match toneR, weightR, emphasisR, roleR, voiceR, directionR with
        | Ok tone, Ok weight, Ok emphasis, Ok role, Ok voice, Ok direction ->
            match appearanceR, surfaceR with
            | Ok appearance, Ok surface ->
                Ok
                    { Appearance = appearance
                      Direction = direction
                      Emphasis = emphasis
                      Role = role
                      Surface = surface
                      Tone = tone
                      Voice = voice
                      Weight = weight }
            | Error e, _
            | _, Error e -> Error e
        | Error e, _, _, _, _, _
        | _, Error e, _, _, _, _
        | _, _, Error e, _, _, _
        | _, _, _, Error e, _, _
        | _, _, _, _, Error e, _
        | _, _, _, _, _, Error e -> Error e

/// Phase 2291 — the `PatchStyle` payload. The same eight members, the same closed
/// token sets and the same per-field decoders as `decodeSemanticStyle`; the one
/// difference is what ABSENCE means: here it is "leave this field as it is", so
/// an absent member decodes to `None` rather than to the field's default, and a
/// present default token (`"tone":"Default"`) is a real edit. A delta naming no
/// field is not an edit and is refused, `WRONG_TYPE` at the record — the
/// `reject-fieldrule-empty` precedent (a record declaring nothing).
and private decodeStyleDelta (path: string) (j: Json) : Result<StyleDelta, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        let optional (key: string) (decode: string -> Json -> Result<'T, DecodeError>) =
            match tryField fields key with
            | None -> Ok None
            | Some v -> decode (path + "." + key) v |> Result.map Some

        match
            optional "appearance" decodeAppearance,
            optional "direction" decodeTextDirection,
            optional "emphasis" decodeEmphasis,
            optional "role" decodeStyleRole,
            optional "surface" decodeSurfaceRole,
            optional "tone" decodeTone,
            optional "voice" decodeFontVoice,
            optional "weight" decodeWeight
        with
        | Ok appearance, Ok direction, Ok emphasis, Ok role, Ok surface, Ok tone, Ok voice, Ok weight ->
            let delta: StyleDelta =
                { Appearance = appearance
                  Direction = direction
                  Emphasis = emphasis
                  Role = role
                  Surface = surface
                  Tone = tone
                  Voice = voice
                  Weight = weight }

            if StyleDelta.isEmpty delta then
                wrongType
                    path
                    "StyleDelta naming at least one field (appearance | direction | emphasis | role | surface | tone | voice | weight)"
            else
                Ok delta
        | Error e, _, _, _, _, _, _, _
        | _, Error e, _, _, _, _, _, _
        | _, _, Error e, _, _, _, _, _
        | _, _, _, Error e, _, _, _, _
        | _, _, _, _, Error e, _, _, _
        | _, _, _, _, _, Error e, _, _
        | _, _, _, _, _, _, Error e, _
        | _, _, _, _, _, _, _, Error e -> Error e

/// The single gate every node in the document passes through — both structural
/// bounds are enforced here, on the way DOWN (Phase 781; WIRE_FORMAT §21).
///
/// `w.Depth` is this node's own nesting level, the root being 1. The DEPTH guard
/// is here and not only in the parser because the two bounds are different
/// quantities. The parser bounds SYNTACTIC nesting (`MaxJsonDepth`), which a
/// tree consumes several levels of per node and which a structured payload
/// position consumes freely within a single node; this bounds NODE nesting
/// (`MaxDepth`). The structural decoder's frames are also far heavier than the
/// parser's — measured, it overflows roughly an order of magnitude shallower —
/// so the parser's bound could never have stood in for this one.
///
/// The NODE-COUNT guard closes the remaining cost channel once depth is bounded.
/// Depth, string length and array length together still admit a tree that is
/// merely WIDE — 24 levels of 100 000 siblings — whose cost is linear in the
/// input but whose constant is not: the decoded tree is far larger in memory
/// than the bytes that produced it. Counting on the way down means an oversized
/// document stops being decoded at the ceiling rather than after the whole tree
/// has been allocated.
///
/// It does NOT bound the parse that precedes it — `tryParse` has already built a
/// `Json` AST for the entire input by the time the first node is decoded — and
/// this comment says so rather than implying a stronger guarantee. Bounding
/// total payload SIZE is a transport concern the host owns (a request body
/// limit); what these limits bound is structure, which is the part a size limit
/// cannot express.
and private decodeNodeAst (w: Walk) (path: string) (j: Json) : Result<Node<obj>, DecodeError> =
    if w.Depth > Fuaran.UI.WireLimits.MaxDepth then
        err
            DecodeErrorCode.LIMIT_EXCEEDED
            path
            (sprintf "node nesting depth %d exceeds the wire limit MaxDepth = %d" w.Depth Fuaran.UI.WireLimits.MaxDepth)
            (Some(sprintf "a tree nesting nodes no more than %d levels deep" Fuaran.UI.WireLimits.MaxDepth))
    else
        w.Nodes.Value <- w.Nodes.Value + 1

        if w.Nodes.Value > Fuaran.UI.WireLimits.MaxNodes then
            err
                DecodeErrorCode.LIMIT_EXCEEDED
                path
                (sprintf "the document holds more than the wire limit MaxNodes = %d nodes" Fuaran.UI.WireLimits.MaxNodes)
                (Some(sprintf "a tree of no more than %d nodes in total" Fuaran.UI.WireLimits.MaxNodes))
        else
            withReadLog (fun () -> decodeNodeAstCore w path j)

/// The node decode proper. Reached only through `decodeNodeAst`, which is what
/// enforces `MaxDepth` — split out purely so the guard is a two-line function
/// rather than a wrapper around sixty indented lines.
and private decodeNodeAstCore (w: Walk) (path: string) (j: Json) : Result<Node<obj>, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        logNode fields

        let idR =
            match requireField path fields "id" "Node id string" with
            | Error e -> Error e
            | Ok v ->
                match requireString (path + ".id") v with
                | Error e -> Error e
                | Ok s when s = "" ->
                    err DecodeErrorCode.EMPTY_NODE_ID (path + ".id") "Node id is empty" (Some "non-empty string")
                | Ok s -> Ok s

        let kindR =
            requireField path fields "kind" "NodeKind discriminator object"
            |> Result.bind (decodeNodeKind w (path + ".kind"))

        // `state` and `style` are optional on the flat wire (omitted when empty
        // / all-default, WIRE_FORMAT §3.1). The envelope slots are OPTIONS since
        // the swap — absence decodes to `None` (the canonical default form),
        // presence to `Some`, so re-encode reproduces the incoming shape.
        let stateR: Result<StateBehaviour<obj> option, DecodeError> =
            match tryField fields "state" with
            | None -> Ok None
            | Some v -> decodeStateBehaviour w (path + ".state") v |> Result.map Some

        let styleR: Result<SemanticStyle option, DecodeError> =
            match tryField fields "style" with
            | None -> Ok None
            | Some v -> decodeSemanticStyle (path + ".style") v |> Result.map Some

        let accessibilityR =
            match tryField fields "accessibility" with
            | None -> Ok None
            | Some v -> decodeAccessibility (path + ".accessibility") v |> Result.map Some

        // Phase 1112 — the node-level tooltip trait. An ordinary optional
        // `TextSource`, decoded by the shared decoder rather than by anything
        // this position invents — which is the whole of the rule, and the one
        // time a host read a node-envelope slot as its own narrower thing (the
        // `accessibility` Binding slots, fuaran#957) it took two hosts and a
        // ruling to unwind.
        //
        // Note the CANONICAL form of a literal hint is a BARE STRING, not an
        // object: `Literal` is `TextSource`'s transparent case, so
        // `"tooltip":"Updated nightly."` is the encoder's own output and not a
        // lenient shorthand. The `{"$type":"Literal","text":…}` spelling is
        // decode-accepted and re-encodes to the bare form; `Bound` and `I18n`
        // are the arms that carry an envelope.
        let tooltipR =
            match tryField fields "tooltip" with
            | None -> Ok None
            | Some v -> decodeTextSource (path + ".tooltip") v |> Result.map Some

        // Fuaran-UI Phase 1535 — the node-level visibility predicate. An
        // ordinary optional `Binding<bool>`, decoded by the shared binding
        // decoder for the reason the tooltip above states: the one time a host
        // read a node-envelope slot as its own narrower thing it took two hosts
        // and a ruling to unwind.
        let visibleR =
            match tryField fields "visible" with
            | None -> Ok None
            | Some v -> decodeBindingBool (path + ".visible") v |> Result.map Some

        // Fuaran-UI Phase 1812 — the author-declared `fallback`: a full node a
        // reader BEHIND this node's kind renders in place of its placeholder
        // (WIRE_FORMAT §3.1 / §15.3). A CURRENT reader — this decoder, which
        // knows the kind — decodes it, preserves it and never renders it. It
        // descends through `decodeNodeAst` like `state.onEmpty` does, so the
        // depth and node-count bounds of §21 cover the subtree, and the
        // validator's walk (FUARAN156 / FUARAN157, §8.1 uniqueness) sees it.
        let fallbackR =
            match tryField fields "fallback" with
            | None -> Ok None
            | Some v -> decodeNodeAst (descend w) (path + ".fallback") v |> Result.map Some

        match idR, kindR, stateR, styleR, accessibilityR, tooltipR, visibleR, fallbackR with
        | Ok id, Ok kind, Ok state, Ok style, Ok accessibility, Ok tooltip, Ok visible, Ok fallback ->
            let withLegacyStyle (update: SemanticStyle -> SemanticStyle) =
                let baseStyle = Option.defaultValue Fuaran.UI.Defaults.style style
                let next = update baseStyle

                if style.IsNone && next = Fuaran.UI.Defaults.style then
                    None
                else
                    Some next

            let setTone t (s: SemanticStyle) =
                if s.Tone = ToneVariant.Default then
                    { s with Tone = t }
                else
                    s

            let setWeight w (s: SemanticStyle) =
                if s.Weight = StyleWeight.Standard then
                    { s with Weight = w }
                else
                    s

            let setEmphasis e (s: SemanticStyle) =
                if s.Emphasis = Emphasis.Normal then
                    { s with Emphasis = e }
                else
                    s

            let setRole r (s: SemanticStyle) =
                if s.Role = StyleRole.None then { s with Role = r } else s

            let setAppearance a (s: SemanticStyle) =
                if s.Appearance = Appearance.Auto then
                    { s with Appearance = a }
                else
                    s

            let setSurface sf (s: SemanticStyle) =
                if s.Surface = SurfaceRole.Auto then
                    { s with Surface = sf }
                else
                    s

            let effectiveStyle =
                match Map.tryFind "kind" fields with
                | Some(JObject kfields) ->
                    let tryLegacyTone s =
                        match Map.tryFind "tone" kfields with
                        | Some v ->
                            match quietly (fun () -> decodeTone "" v) with
                            | Ok t -> setTone t s
                            | Error _ -> s
                        | None -> s

                    match kind with
                    | NodeKind.Box _ ->
                        match Map.tryFind "$type" kfields, Map.tryFind "role" kfields with
                        | Some(JString "Box"), Some(JString "Card") ->
                            withLegacyStyle (setSurface SurfaceRole.Region >> setAppearance Appearance.Outline)
                        | _ -> style
                    | NodeKind.Heading _ ->
                        match Map.tryFind "variant" kfields with
                        | Some v ->
                            match quietly (fun () -> decodeHeadingVariant "" v) with
                            | Ok role -> withLegacyStyle (setRole role)
                            | Error _ -> style
                        | None -> style
                    | NodeKind.Badge _ ->
                        match Map.tryFind "variant" kfields with
                        | Some v ->
                            match quietly (fun () -> decodeBadgeVariant "" v) with
                            | Ok tone -> withLegacyStyle (setTone tone)
                            | Error _ -> style
                        | None -> style
                    | NodeKind.Button _ ->
                        match Map.tryFind "variant" kfields with
                        | Some v ->
                            match quietly (fun () -> decodeButtonVariant "" v) with
                            | Ok(tone, app) -> withLegacyStyle (setTone tone >> setAppearance app)
                            | Error _ -> style
                        | None -> style
                    | NodeKind.Callout _
                    | NodeKind.Toast _
                    | NodeKind.Progress _
                    | NodeKind.Icon _ -> withLegacyStyle tryLegacyTone
                    | NodeKind.Metric _ ->
                        withLegacyStyle (fun s ->
                            let s = tryLegacyTone s

                            let s =
                                match Map.tryFind "weight" kfields with
                                | Some v ->
                                    match quietly (fun () -> decodeWeight "" v) with
                                    | Ok w -> setWeight w s
                                    | Error _ -> s
                                | None -> s

                            match Map.tryFind "emphasis" kfields with
                            | Some v ->
                                match quietly (fun () -> decodeEmphasis "" v) with
                                | Ok e -> setEmphasis e s
                                | Error _ -> s
                            | None -> s)
                    | NodeKind.Fact _ ->
                        withLegacyStyle (fun s ->
                            let s = tryLegacyTone s

                            match Map.tryFind "emphasis" kfields with
                            | Some v ->
                                match quietly (fun () -> decodeEmphasisFlag "" v) with
                                | Ok true -> setEmphasis Emphasis.Loud s
                                | _ -> s
                            | None -> s)
                    | NodeKind.LabelValueRow _ ->
                        match Map.tryFind "emphasis" kfields with
                        | Some v ->
                            match quietly (fun () -> decodeEmphasisFlag "" v) with
                            | Ok true -> withLegacyStyle (setEmphasis Emphasis.Loud)
                            | _ -> style
                        | None -> style
                    | _ -> style
                | _ -> style

            // Motion / ExtraAttributes are not emitted by the encoder
            // (see Types.fs lines 213-218 — ExtraAttributes is "the §4d
            // JSON wire shape omits it on emit"; Motion follows the same
            // convention). Decode to None.
            let node: Node<obj> =
                { Id = id
                  Kind = kind
                  State = state
                  Style = effectiveStyle
                  Accessibility = accessibility
                  Motion = None
                  Fallback = fallback
                  ExtraAttributes = None
                  KeptMembers = Fuaran.UI.HostPrelude.KeptMembers.empty
                  Tooltip = tooltip
                  Visible = visible }

            let entries = keptMembersOf (lazy (Fuaran.UI.Generated.encodeNodeJson node)) fields

            refuseKeptUnderPolicy w path (keptOf true entries)
            |> Result.map (fun () ->
                { node with
                    KeptMembers = keptOf false entries })
        | Error e, _, _, _, _, _, _, _
        | _, Error e, _, _, _, _, _, _
        | _, _, Error e, _, _, _, _, _
        | _, _, _, Error e, _, _, _, _
        | _, _, _, _, Error e, _, _, _
        | _, _, _, _, _, Error e, _, _
        | _, _, _, _, _, _, Error e, _
        | _, _, _, _, _, _, _, Error e -> Error e

// ─── TreeOp decoder ─────────────────────────────────────────────────────

/// The op decoder is bounded on the SAME two axes as the node decoder, and for a
/// reason that was measured rather than assumed (Phase 781).
///
/// `TreeOp.Batch` carries a list of ops, so `decodeTreeOpAst` is recursive in
/// itself, and it was left unguarded on the first pass at this phase because the
/// phase's own defect list did not name it. The parser's `MaxJsonDepth` looked
/// like sufficient cover — a Batch level costs two JSON levels, so 256 admits
/// only about 127 of them. It is not sufficient: a 2.6 KB payload of 100 nested
/// Batches kills the process outright, because these frames are as heavy as the
/// node decoder's. That is the original defect exactly, reached through the other
/// public entry point.
///
/// `w.Depth` therefore bounds BATCH nesting here. The node-bearing arms restart
/// the depth count with `atRoot` rather than continuing it: op nesting and node
/// nesting are different axes, and charging a node tree for the depth of the
/// Batch that carries it would refuse legitimate ops. The node COUNT is
/// deliberately not restarted — `atRoot` keeps the same `Nodes` cell — because a
/// Batch is one wire artefact, and a per-op budget would let a thousand-op batch
/// smuggle a thousand times the ceiling.
let private atRoot (w: Walk) : Walk = { w with Depth = 1 }

/// The RETIRED positional slot on `InsertChild` / `MoveNode` (Phase 687, closing
/// the window Phase 681 opened).
///
/// Phase 681 removed the field and 681–686 left every decoder ACCEPTING AND
/// IGNORING it, so a stored v1 emission still applied while the hosts adopted
/// independently. Silence was the whole mechanism: these decoders read named
/// fields and ignore the rest, so *not reading it* was the tolerance. That is
/// also why closing the window cannot be done by deletion — removing a read that
/// never existed changes nothing, and the field would go on decoding silently
/// forever. The close is therefore an explicit refusal BY NAME, on the
/// `checkNearMisses` pattern and for its reason: a key that no-ops is worse than
/// one that fails, because the op decodes, applies, and puts the node somewhere
/// other than where the ordinal asked.
///
/// The check runs BEFORE the required-field decode, mirroring the Phase 864
/// FormField ordering, so an op carrying both a retired ordinal and some other
/// defect names the ordinal rather than reporting a defect the author would fix
/// without ever learning the field is gone. That ordering is fixed across all
/// five hosts, so which defect surfaces first is deterministic.
let private retiredPositionalField
    (path: string)
    (fields: Map<string, Json>)
    (name: string)
    (opKind: string)
    : Result<unit, DecodeError> =
    match tryField fields name with
    | Some _ ->
        err
            DecodeErrorCode.WRONG_TYPE
            (path + "." + name)
            (sprintf
                "'%s' was removed from the wire format — %s appends, and order is stated by naming ids with ReorderChildren"
                name
                opKind)
            (Some "a Batch of the structural op followed by ReorderChildren")
    | None -> Ok()

let rec private decodeTreeOpAst (w: Walk) (path: string) (j: Json) : Result<TreeOp<obj>, DecodeError> =
    if w.Depth > Fuaran.UI.WireLimits.MaxDepth then
        err
            DecodeErrorCode.LIMIT_EXCEEDED
            path
            (sprintf "op nesting depth %d exceeds the wire limit MaxDepth = %d" w.Depth Fuaran.UI.WireLimits.MaxDepth)
            (Some(sprintf "a Batch nesting ops no more than %d levels deep" Fuaran.UI.WireLimits.MaxDepth))
    else
        decodeTreeOpAstCore w path j

/// The op decode proper. Reached only through `decodeTreeOpAst`, which is what
/// enforces the bound — split out so the guard is a few lines rather than a
/// wrapper around two hundred indented ones.
and private decodeTreeOpAstCore (w: Walk) (path: string) (j: Json) : Result<TreeOp<obj>, DecodeError> =
    match requireObject path j with
    | Error e -> Error e
    | Ok fields ->
        match requireDiscriminator path fields with
        | Error e -> Error e
        | Ok "EditNode" ->
            let targetR =
                requireField path fields "target" "target NodeId"
                |> Result.bind (requireString (path + ".target"))
                |> Result.map NodeId

            let newKindR =
                requireField path fields "newKind" "NodeKind object"
                |> Result.bind (decodeNodeKind (atRoot w) (path + ".newKind"))

            match targetR, newKindR with
            | Ok target, Ok newKind -> Ok(TreeOp.EditNode(target, newKind))
            | Error e, _
            | _, Error e -> Error e
        | Ok "UpdateProp" ->
            let targetR =
                requireField path fields "target" "target NodeId"
                |> Result.bind (requireString (path + ".target"))
                |> Result.map NodeId

            let pathFieldR =
                requireField path fields "path" "dot-separated path string"
                |> Result.bind (requireString (path + ".path"))

            let valueR =
                requireField path fields "value" "JSON value payload"
                |> Result.bind (decodeJVal (path + ".value"))
                // Sentinel gate: a top-level `"<opaque>"` / `"<closure>"` value is
                // the canonical-encoder's marker for an in-process-only `Native`
                // payload that was never wire-representable — replaying it would
                // apply the SENTINEL TEXT as live data (the §16 bare-string rule
                // would happily read it as a `TextSource.Literal`), silently
                // corrupting the tree where the pre-lenient decoder failed loudly.
                // The sentinels are reserved wire vocabulary (WIRE_FORMAT §4);
                // reject by name so a logged Native op is a loud replay error, not
                // a corruption. Only the TOP-LEVEL value is gated — a nested
                // occurrence inside a structured JSON payload is user data.
                |> Result.bind (fun j ->
                    match j with
                    | JStr s when s = opaqueSentinel || s = closureSentinel ->
                        err
                            DecodeErrorCode.WRONG_TYPE
                            (path + ".value")
                            (sprintf
                                "'%s' is the reserved in-process-only sentinel, not a wire value — the op was logged from a Native payload that cannot replay"
                                s)
                            (Some "a wire-representable JSON value (the sentinels are reserved vocabulary)")
                    | _ -> Ok j)
                |> Result.map PropValue.Wire

            match targetR, pathFieldR, valueR with
            | Ok target, Ok pathField, Ok value -> Ok(TreeOp.UpdateProp(target, pathField, value))
            | Error e, _, _
            | _, Error e, _
            | _, _, Error e -> Error e
        | Ok "ReplaceBinding" ->
            let targetR =
                requireField path fields "target" "target NodeId"
                |> Result.bind (requireString (path + ".target"))
                |> Result.map NodeId

            let slotR =
                requireField path fields "slot" "slot name string"
                |> Result.bind (requireString (path + ".slot"))

            let bindingR =
                requireField path fields "binding" "Binding<obj> object"
                |> Result.bind (decodeBindingObj (path + ".binding"))

            match targetR, slotR, bindingR with
            | Ok target, Ok slot, Ok binding -> Ok(TreeOp.ReplaceBinding(target, slot, binding))
            | Error e, _, _
            | _, Error e, _
            | _, _, Error e -> Error e
        | Ok "UpdateStyle" ->
            let targetR =
                requireField path fields "target" "target NodeId"
                |> Result.bind (requireString (path + ".target"))
                |> Result.map NodeId

            let styleR =
                requireField path fields "style" "SemanticStyle object"
                |> Result.bind (decodeSemanticStyle (path + ".style"))

            match targetR, styleR with
            | Ok target, Ok style -> Ok(TreeOp.UpdateStyle(target, style))
            | Error e, _
            | _, Error e -> Error e
        | Ok "PatchStyle" ->
            let targetR =
                requireField path fields "target" "target NodeId"
                |> Result.bind (requireString (path + ".target"))
                |> Result.map NodeId

            let styleR =
                requireField path fields "style" "StyleDelta object"
                |> Result.bind (decodeStyleDelta (path + ".style"))

            match targetR, styleR with
            | Ok target, Ok style -> Ok(TreeOp.PatchStyle(target, style))
            | Error e, _
            | _, Error e -> Error e
        | Ok "UpdateState" ->
            let targetR =
                requireField path fields "target" "target NodeId"
                |> Result.bind (requireString (path + ".target"))
                |> Result.map NodeId

            let stateR =
                requireField path fields "state" "StateBehaviour object"
                |> Result.bind (decodeStateBehaviour (atRoot w) (path + ".state"))

            match targetR, stateR with
            | Ok target, Ok state -> Ok(TreeOp.UpdateState(target, state))
            | Error e, _
            | _, Error e -> Error e
        | Ok "UpdateAccessibility" ->
            let targetR =
                requireField path fields "target" "target NodeId"
                |> Result.bind (requireString (path + ".target"))
                |> Result.map NodeId

            let accessibilityR =
                requireField path fields "accessibility" "Accessibility object"
                |> Result.bind (decodeAccessibility (path + ".accessibility"))

            match targetR, accessibilityR with
            | Ok target, Ok accessibility -> Ok(TreeOp.UpdateAccessibility(target, accessibility))
            | Error e, _
            | _, Error e -> Error e
        | Ok "UpdateTooltip" ->
            let targetR =
                requireField path fields "target" "target NodeId"
                |> Result.bind (requireString (path + ".target"))
                |> Result.map NodeId

            // The node envelope's own slot and the same shared decoder (see
            // `tooltipR` in the node decoder); an absent member clears the trait.
            let tooltipR =
                match tryField fields "tooltip" with
                | None -> Ok None
                | Some v -> decodeTextSource (path + ".tooltip") v |> Result.map Some

            match targetR, tooltipR with
            | Ok target, Ok tooltip -> Ok(TreeOp.UpdateTooltip(target, tooltip))
            | Error e, _
            | _, Error e -> Error e
        | Ok "AppendText" ->
            let targetR =
                requireField path fields "target" "target NodeId"
                |> Result.bind (requireString (path + ".target"))
                |> Result.map NodeId

            let deltaR =
                requireField path fields "delta" "string delta"
                |> Result.bind (requireString (path + ".delta"))

            match targetR, deltaR with
            | Ok target, Ok delta -> Ok(TreeOp.AppendText(target, delta))
            | Error e, _
            | _, Error e -> Error e
        | Ok "InsertChild" ->
            // Phase 687 CLOSED the migration window Phase 681 opened: a legacy
            // `position` is now a decode error rather than an ignored field.
            // See `retiredPositionalField` for why the close is a refusal by
            // name, and why it is bound ahead of the field decodes below rather
            // than evaluated beside them.
            retiredPositionalField path fields "position" "InsertChild"
            |> Result.bind (fun () ->
                let parentR =
                    requireField path fields "parentId" "parent NodeId"
                    |> Result.bind (requireString (path + ".parentId"))
                    |> Result.map NodeId

                let childR =
                    requireField path fields "child" "child Node object"
                    |> Result.bind (decodeNodeAst (atRoot w) (path + ".child"))

                match parentR, childR with
                | Ok parent, Ok child -> Ok(TreeOp.InsertChild(parent, child))
                | Error e, _
                | _, Error e -> Error e)
        | Ok "RemoveNode" ->
            requireField path fields "target" "target NodeId"
            |> Result.bind (requireString (path + ".target"))
            |> Result.map (fun s -> TreeOp.RemoveNode(NodeId s))
        | Ok "MoveNode" ->
            // Legacy `newPosition` is a decode error — see the InsertChild note.
            retiredPositionalField path fields "newPosition" "MoveNode"
            |> Result.bind (fun () ->
                let targetR =
                    requireField path fields "target" "target NodeId"
                    |> Result.bind (requireString (path + ".target"))
                    |> Result.map NodeId

                let newParentR =
                    requireField path fields "newParentId" "new parent NodeId"
                    |> Result.bind (requireString (path + ".newParentId"))
                    |> Result.map NodeId

                match targetR, newParentR with
                | Ok target, Ok newParent -> Ok(TreeOp.MoveNode(target, newParent))
                | Error e, _
                | _, Error e -> Error e)
        | Ok "ReorderChildren" ->
            let parentR =
                requireField path fields "parentId" "parent NodeId"
                |> Result.bind (requireString (path + ".parentId"))
                |> Result.map NodeId

            let newOrderR =
                match requireField path fields "newOrder" "NodeId list" with
                | Error e -> Error e
                | Ok v ->
                    match requireArray (path + ".newOrder") v with
                    | Error e -> Error e
                    | Ok xs ->
                        traverseIndexed
                            (fun i item -> requireString (sprintf "%s.newOrder[%d]" path i) item |> Result.map NodeId)
                            xs

            match parentR, newOrderR with
            | Ok parent, Ok newOrder -> Ok(TreeOp.ReorderChildren(parent, newOrder))
            | Error e, _
            | _, Error e -> Error e
        | Ok "ReplaceRoot" ->
            requireField path fields "node" "root Node object"
            |> Result.bind (decodeNodeAst (atRoot w) (path + ".node"))
            |> Result.map TreeOp.ReplaceRoot
        | Ok "Batch" ->
            requireField path fields "ops" "Batch inner-op list"
            |> Result.bind (fun v -> requireArray (path + ".ops") v)
            |> Result.bind (fun xs ->
                traverseIndexed (fun i item -> decodeTreeOpAst (descend w) (sprintf "%s.ops[%d]" path i) item) xs)
            |> Result.map TreeOp.Batch
        | Ok s ->
            // Phase 1104 — projected from `knownOpKinds`, not restated. The
            // enumeration used to be this literal, which made it the only place
            // the op vocabulary was written down and left every consumer to
            // re-type it.
            unknownDuCase path s unknownOpKindHint

// ─── Apply-engine structural coercion bridge ─────────────────────────────
//
// `decodeOp` for `UpdateProp` produces a `PropValue.Wire` (a structured
// `JVal`); the apply engine lowers it at the `applyOne` entry via
// `PropValue.toObj` to the structural obj shapes this bridge parses — F#
// primitives (string / bool / float) boxed natively, JSON *objects*
// (TextSource discriminator records, Binding<T> discriminator records,
// CellFormat records, IconSource single-case DUs, etc.) as recursive
// `Map<string, obj>`. The apply engine's per-spec `dispatchUpdateField`
// wants strongly-typed values it can pour into the record field —
// `TextSource.Literal "..."`, `Binding.Static -125.0`,
// `Some (IconSource "...")`. A direct `unbox<TextSource>` against the
// Map<string,obj> fails with `InvalidCastException`, which the engine
// surfaces as the `KindMismatch` errors the baseline run captured for
// `op-002` / `err-002` / `err-009`.
//
// `Coerce` is the bridge. Each `try*` helper accepts the lowered obj
// shape, rebuilds the matching `Json` AST via the `objToJson` inverse, and
// delegates to the file's existing per-type Json decoders. Apply.fs's
// fast path still `unbox`es a `PropValue.Native`'s typed value directly
// (`Action.CommitLocal` tests, etc.), so this is purely additive on the
// failure path.

module Coerce =
    /// Inverse of the `PropValue.toObj` lowering — convert the lowered obj
    /// shape (`bool` / `string` / `float` / `Map<string,obj>` / `obj list`)
    /// back into the `Json` AST so the existing typed decoders can consume
    /// it. The lowering's emission rules are total over JSON inputs (every
    /// JVal case lowers to one of those CLR shapes). Any OTHER value - a
    /// `Native` payload of a type no wire decoder reads - is refused with
    /// `WRONG_TYPE` (Phase 1925). It used to become `JString(string v)`, so a
    /// mistyped native value reached a string field as its `ToString()`.
    let private unreadable (v: obj) : DecodeError =
        DecodeError.create DecodeErrorCode.WRONG_TYPE "$value" (sprintf "a value no wire decoder reads (got %A)" v) None

#if FABLE_COMPILER
    // Fable refuses *every* generic type-test (`:? Map<string,obj>` and even
    // `:? IDictionary<string,obj>` are hard compile errors:
    // "Cannot type test (evals to false)"). `decodeObj` produces a
    // `Map<string,obj>` for every JSON object and an `obj list` for every JSON
    // array — both surface as `System.Collections.IEnumerable`, so the
    // non-generic enumerable test alone can't tell them apart. Distinguish by
    // comparing the JS *constructor reference* against a known-empty F# map:
    // every `FSharpMap` shares one constructor object, distinct from
    // `FSharpList`'s. Comparing references (not `constructor.name` strings) is
    // robust under production minification and free of any Fable-internal
    // field-name assumption. The `.NET` branch keeps the direct `Map` test —
    // behaviour is byte-identical across pipelines. (Phase 191.)
    [<Fable.Core.Emit("$0 != null && $1 != null && $0.constructor === $1.constructor")>]
    let internal sameCtor (_a: obj) (_b: obj) : bool = Fable.Core.Util.jsNative

    /// Internal: the apply engine's binding type check tests a row by the same constructor (Phase 2683).
    let internal emptyStringMap: obj = box (Map.empty<string, obj>)

    let rec private objToJson (v: obj) : Result<Json, DecodeError> =
        match v with
        | null -> Ok JNull
        | :? bool as b -> Ok(JBool b)
        | :? string as s -> Ok(JString s)
        | :? float as f -> Ok(JNumber f)
        | :? int as i -> Ok(JNumber(float i))
        | _ when sameCtor v emptyStringMap -> objectToJson (v :?> Map<string, obj>)
        | :? System.Collections.IEnumerable as e -> arrayToJson e
        | _ -> Error(unreadable v)
#else
    let rec private objToJson (v: obj) : Result<Json, DecodeError> =
        match v with
        | null -> Ok JNull
        | :? bool as b -> Ok(JBool b)
        | :? string as s -> Ok(JString s)
        | :? float as f -> Ok(JNumber f)
        | :? int as i -> Ok(JNumber(float i))
        | :? Map<string, obj> as m -> objectToJson m
        | :? System.Collections.IEnumerable as e -> arrayToJson e
        | _ -> Error(unreadable v)
#endif

    /// Internal: whether a value is one of the shapes a wire value lowers to, so the apply engine can
    /// tell a wire value a decoder refused from an in-process value no decoder reads (Phase 2683).
    and internal readsAsWire (v: obj) : bool = Result.isOk (objToJson v)

    and private objectToJson (m: Map<string, obj>) : Result<Json, DecodeError> =
        Map.foldBack
            (fun k vv acc ->
                match objToJson vv, acc with
                | Ok j, Ok fields -> Ok(Map.add k j fields)
                | Error e, _
                | _, Error e -> Error e)
            m
            (Ok Map.empty)
        |> Result.map JObject

    and private arrayToJson (e: System.Collections.IEnumerable) : Result<Json, DecodeError> =
        [ for item in e -> item ]
        |> traverseIndexed (fun _ item -> objToJson item)
        |> Result.map JArray

    /// Wrap a Json-AST typed decoder so it consumes the obj shape
    /// `decodeObj` produces. Path is a fixed sentinel — Apply re-frames
    /// the error message into its own `KindMismatch` shape with the real
    /// field path attached at the call site.
    ///
    /// The refusal is the decoder's own typed `DecodeError` (Phase 2065) — code,
    /// path and expected shape intact; a caller that wants text reads `Message`.
    let private viaJson (decoder: string -> Json -> Result<'T, DecodeError>) (v: obj) : Result<'T, DecodeError> =
        objToJson v |> Result.bind (decoder "$value")

    /// Optional flavour: a JSON `null` (or CLR `null`) decodes to `None`;
    /// anything else is decoded as `'T` and wrapped in `Some`.
    let private viaJsonOpt
        (decoder: string -> Json -> Result<'T, DecodeError>)
        (v: obj)
        : Result<'T option, DecodeError> =
        match v with
        | null -> Ok None
        | _ -> viaJson decoder v |> Result.map Some

    /// Phase 2926 — a `ReplaceBinding` default its slot's cast cannot take, read by the slot's
    /// own decode rule (§3.4): the default of a `State` binding that decoder reads. `None` is a
    /// default that rule cannot read, which the slot carries as written (§5, `carriedDefault`).
    let private readDefault (decoder: string -> Json -> Result<Binding<'T>, DecodeError>) (v: obj) : 'T option =
        match objToJson v with
        | Error _ -> None
        | Ok j ->
            let probe =
                JObject(Map.ofList [ "$type", JString "State"; "defaultValue", j; "key", JString "_" ])

            match quietly (fun () -> decoder "$value" probe) with
            | Ok(Binding.State(_, d)) -> d
            | _ -> None

    let internal defaultFloat (v: obj) : float option = readDefault decodeBindingFloat v
    let internal defaultInt (v: obj) : int option = readDefault decodeBindingInt v
    let internal defaultBool (v: obj) : bool option = readDefault decodeBindingBool v
    let internal defaultString (v: obj) : string option = readDefault decodeBindingString v
    let internal defaultFloatList (v: obj) : float list option = readDefault decodeBindingFloatSeq v
    let internal defaultStringList (v: obj) : string list option = readDefault decodeBindingStringList v
    let internal defaultMarkers (v: obj) : MapMarker list option = readDefault decodeBindingMarkerSeq v
    let internal defaultRows (v: obj) : Row seq option = readDefault decodeRowSeq v

    let internal defaultSelectOptions (v: obj) : SelectOption list option =
        readDefault decodeBindingSelectOptions v

    /// Phase 2944 — a value the op does not type, as the canonical writer writes it (§5, ruled
    /// 2026-12-02): `None` is a value the wire cannot decompose (a host's own in-process object,
    /// written `"<opaque>"`, rule 11); `Some None` a value still holding a null after rule 3,
    /// which is not written; `Some(Some j)` the value as carried, rule 3 inside it.
    let internal staticValue (v: obj) : Fuaran.Core.JVal option option =
        match objToJson v with
        | Error _ -> None
        | Ok j -> Some(carriedValue j)

    /// A default no slot rule read, as the slot carries it (§5): its JSON, rule 3 inside it.
    let internal carriedDefault (v: obj) : Fuaran.Core.JVal option = staticValue v |> Option.flatten

    let tryTextSource (v: obj) : Result<TextSource, DecodeError> = viaJson decodeTextSource v

    let tryTextSourceOption (v: obj) : Result<TextSource option, DecodeError> = viaJsonOpt decodeTextSource v

    let tryBindingFloat (v: obj) : Result<Binding<float>, DecodeError> = viaJson decodeBindingFloat v

    let tryBindingFloatOption (v: obj) : Result<Binding<float> option, DecodeError> = viaJsonOpt decodeBindingFloat v

    let tryBindingInt (v: obj) : Result<Binding<int>, DecodeError> = viaJson decodeBindingInt v

    /// Phase 2966 - an `UpdateProp` value at a binding-typed member, read as the `Binding<obj>` the
    /// wire decoder reads a `ReplaceBinding`'s `binding` with: a bare scalar or array is a `Static`.
    let internal tryBindingObj (v: obj) : Result<Binding<obj>, DecodeError> = viaJson decodeBindingObj v
    let tryBindingBool (v: obj) : Result<Binding<bool>, DecodeError> = viaJson decodeBindingBool v

    /// `Anchor.Href : Binding<string>` — wire shape is a Binding discriminator
    /// object (`{ "$type": "Static", "value": "…" }` etc.), which `decodeObj`
    /// surfaces as a `Map<string,obj>`. Previously this call site relied on the
    /// .NET-only `unbox` fast path (no Coerce arm); naming the decoder makes the
    /// coercion run under Fable too (Phase 191).
    let tryBindingString (v: obj) : Result<Binding<string>, DecodeError> = viaJson decodeBindingString v

    /// Bare-string fields (`FragmentDecl.Name` / `FragmentRef.Name`, the
    /// `GridLayout.TemplateColumns` raw-string sugar). The wire value is a JSON
    /// string, which `decodeObj` boxes as a CLR `string`. `requireString` over
    /// `objToJson v` validates it uniformly with the other coercers (Phase 191).
    let tryString (v: obj) : Result<string, DecodeError> = viaJson requireString v

    /// Optional bare-string fields (`Anchor.Rel` / `Anchor.Target` /
    /// `GridLayout.TemplateColumns`). The encoder writes `Some s` as the bare
    /// string and omits / nulls `None`; `viaJsonOpt` maps a CLR `null` to `None`
    /// and decodes anything else as the string (Phase 191).
    let tryStringOption (v: obj) : Result<string option, DecodeError> = viaJsonOpt requireString v

    /// Phase 3340 (D117) — optional non-blank string (`DataGrid.parentKeyField`).
    let tryNonBlankStringOption (v: obj) : Result<string option, DecodeError> =
        viaJsonOpt
            (fun path j ->
                requireString path j
                |> Result.bind (fun s ->
                    if String.IsNullOrWhiteSpace s then
                        wrongType path "non-empty JSON string"
                    else
                        Ok s))
            v

    /// Phase 3340 (D117) — optional non-blank state key outside the reserved `host.` prefix (`DataGrid.expandedStateKey`, `SplitPanel.weightStateKey`, `SplitPanel.collapsedStateKey`).
    let tryNonHostStateKeyOption (v: obj) : Result<string option, DecodeError> =
        viaJsonOpt
            (fun path j ->
                requireString path j
                |> Result.bind (fun key ->
                    if String.IsNullOrWhiteSpace key then
                        wrongType path "a non-empty stateKey string"
                    elif Fuaran.UI.StateKeyPolicy.isHostReserved key then
                        wrongType path "a stateKey outside the host-reserved 'host.' prefix"
                    else
                        Ok key))
            v

    /// Phase 3342 (D119) — optional finite `SplitPanel` clamp bound in `[0.05, 0.95]` (`minWeight` / `maxWeight`).
    let trySplitWeightBoundOption (v: obj) : Result<float option, DecodeError> =
        viaJsonOpt
            (fun path j ->
                requireFloat path j
                |> Result.bind (fun x ->
                    if Double.IsNaN x || Double.IsInfinity x || x < 0.05 || x > 0.95 then
                        wrongType path "a finite number in [0.05, 0.95]"
                    else
                        Ok x))
            v

    let tryCellFormat (v: obj) : Result<CellFormat, DecodeError> = viaJson decodeCellFormat v

    let tryCellFormatOption (v: obj) : Result<CellFormat option, DecodeError> = viaJsonOpt decodeCellFormat v

    /// `Column.Width : ColumnWidth` — wire shape is a `$type` object
    /// (`{"$type":"Fixed","pixels":120}` etc.). Added for the Phase 364 nested
    /// UpdateProp surface (`Columns[i].Width`).
    let tryColumnWidth (v: obj) : Result<ColumnWidth, DecodeError> = viaJson decodeColumnWidth v

    let tryIconSourceOption (v: obj) : Result<IconSource option, DecodeError> = viaJsonOpt decodeIconSource v

    let tryOrientation (v: obj) : Result<Orientation, DecodeError> = viaJson decodeOrientation v
    let tryToggleAppearance (v: obj) : Result<ToggleAppearance, DecodeError> = viaJson decodeToggleAppearance v
    let tryTone (v: obj) : Result<ToneVariant, DecodeError> = viaJson decodeTone v

    /// `Icon.Size : IconSize` (Phase 821) — the UpdateProp twin of
    /// `decodeIconSize`, added with the standalone Icon display kind.
    let tryIconSize (v: obj) : Result<IconSize, DecodeError> = viaJson decodeIconSize v
    let tryStyleWeight (v: obj) : Result<StyleWeight, DecodeError> = viaJson decodeWeight v
    let tryEmphasis (v: obj) : Result<Emphasis, DecodeError> = viaJson decodeEmphasis v

    /// Phase 867 - `Metric.trendPolarity`.
    let tryTrendPolarity (v: obj) : Result<TrendPolarity, DecodeError> = viaJson decodeTrendPolarity v

    /// A JSON array, each element read by `item` at its index, as the node decoder reads a list.
    let private listOf (item: string -> Json -> Result<'T, DecodeError>) (path: string) (j: Json) =
        requireArray path j
        |> Result.bind (traverseIndexed (fun i x -> item (sprintf "%s[%d]" path i) x))

    /// A value the generated structure reads, read through it under this decoder's policy.
    let private viaWalk (decode: JVal -> Result<'T, Fuaran.Core.DecodeError list>) (path: string) (j: Json) =
        Bridge.decodeAt path decode j

    /// `FileUpload.Accept : string list` / `Chart.YFields : string list` — a
    /// JSON array of strings.
    let tryStringList (v: obj) : Result<string list, DecodeError> = viaJson (listOf requireString) v

    /// `CodeBlock.HighlightLines : int list`.
    let tryIntList (v: obj) : Result<int list, DecodeError> = viaJson (listOf requireInt) v

    /// `List.Items : TextSource list`.
    let tryTextSourceList (v: obj) : Result<TextSource list, DecodeError> = viaJson (listOf decodeTextSource) v

    // The remaining closed-enum twins, added with the Display / Layout /
    // Visualisation field-level UpdateProp surface.
    let tryImageVariant (v: obj) : Result<ImageVariant, DecodeError> = viaJson decodeImageVariant v

    // Phase 1077 — the `Image` presentation twins.
    let tryImageFit (v: obj) : Result<ImageFit, DecodeError> = viaJson decodeImageFit v

    let tryImageAspect (v: obj) : Result<ImageAspect, DecodeError> = viaJson decodeImageAspect v

    let tryImageLoading (v: obj) : Result<ImageLoading, DecodeError> = viaJson decodeImageLoading v

    let tryMathDisplay (v: obj) : Result<MathDisplay, DecodeError> = viaJson decodeMathDisplay v

    let tryScrollOrientation (v: obj) : Result<ScrollOrientation, DecodeError> = viaJson decodeScrollOrientation v

    /// Phase 1119 — `ModalSpec.Modality`. Coerced like any other wire enum, so an
    /// `UpdateProp` switches a surface between blocking and anchored exactly as
    /// one switches a scroll axis.
    let tryModalityKind (v: obj) : Result<ModalityKind, DecodeError> = viaJson decodeModalityKind v

    /// Phase 1116 — `FileUploadSpec.Capture`. An OPTION coercion, so a `null`
    /// clears the declaration back to the ordinary picker and a string names a
    /// device; an unrecognised string is the decoder's own refusal rather than a
    /// silent clear, which is the difference between "no device" and "a device I
    /// could not read".
    let tryCaptureSourceOption (v: obj) : Result<CaptureSource option, DecodeError> = viaJsonOpt decodeCaptureSource v

    let tryChartKind (v: obj) : Result<ChartKind, DecodeError> = viaJson decodeChartKind v

    /// `ScrollArea.MaxHeight` / `MaxWidth : int option`.
    let tryIntOption (v: obj) : Result<int option, DecodeError> = viaJsonOpt requireInt v

    /// An integer slot (`Heading.Level`, `Grid.Cols`, ...) reads its value
    /// through the decoder's own `requireInt` (WIRE_FORMAT 7.1), so an
    /// `UpdateProp` admits exactly what a decode admits (Phase 1925). It used to
    /// narrow with `int f`, which TRUNCATED `2.5` to `2` and wrapped `1e10` -
    /// the defects `requireInt` retired at decode, alive on the write path.
    let tryInt (v: obj) : Result<int, DecodeError> = viaJson requireInt v

    /// The 21.9 bound on a `Skeleton.Rows` value that 7.1 has ALREADY read as an
    /// int (`tryInt`, or a `Native` payload the .NET fast path unboxed without
    /// consulting the decoder): the decoder's own two rules, in its order.
    let boundSkeletonRows (rows: int) : Result<int, DecodeError> =
        match skeletonRowsPastBound "$value" rows with
        | Some e -> Error e
        | None -> Ok rows

    let tryFloat (v: obj) : Result<float, DecodeError> = viaJson requireFloat v

    let tryBool (v: obj) : Result<bool, DecodeError> = viaJson requireBool v

    // Phase 2965 - the readers the generated UpdateProp table (`UpdatePropReach.fs`) names that
    // no hand arm did: each the twin of the member's own decode rule. Internal, so the
    // package's public surface does not move.
    let internal tryBoxRole (v: obj) : Result<BoxRole, DecodeError> = viaJson decodeBoxRole v

    let internal tryLinkProtectionOption (v: obj) : Result<LinkProtection option, DecodeError> =
        viaJsonOpt decodeLinkProtection v

    let internal tryChartLegendPositionOption (v: obj) : Result<ChartLegendPosition option, DecodeError> =
        viaJsonOpt decodeChartLegendPosition v

    let internal tryChartDataLabelsOption (v: obj) : Result<ChartDataLabels option, DecodeError> =
        viaJsonOpt decodeChartDataLabels v

    let internal tryChartXScaleOption (v: obj) : Result<ChartXScale option, DecodeError> =
        viaJsonOpt decodeChartXScale v

    let internal tryEmbedPermissionList (v: obj) : Result<EmbedPermission list, DecodeError> =
        viaJson (listOf decodeEmbedPermission) v

    let internal tryStringListOption (v: obj) : Result<string list option, DecodeError> =
        match v with
        | null -> Ok None
        | _ -> tryStringList v |> Result.map Some

    /// Phase 3179 — `Box.ThemeScope : Map<string, string> option`.
    let internal tryStringMapOption (v: obj) : Result<Map<string, string> option, DecodeError> =
        viaJsonOpt decodeThemeScopeMap v

    /// The member rules a member's type does not carry: a page of 1 or more rows, a positive
    /// interval, and `Custom.exposedNodeIds`, whose empty list is its absence.
    let internal tryPageSizeOption (v: obj) : Result<int option, DecodeError> = viaJsonOpt decodePageSize v

    let internal tryAutoAdvanceMsOption (v: obj) : Result<int option, DecodeError> = viaJsonOpt decodeAutoAdvanceMs v

    let internal tryExposedNodeIdsOption (v: obj) : Result<string list option, DecodeError> =
        tryStringListOption v
        |> Result.map (function
            | Some [] -> None
            | ids -> ids)

    // Phase 2967 - the structured members' readers the generated table names (group 3 of
    // DECISIONS.md D56): each is the reader the node decoder applies to that member, so an
    // `UpdateProp` admits exactly what a decode admits there. Internal, as 2965's are.
    let internal tryBoxLayout (v: obj) : Result<BoxLayout, DecodeError> = viaJson decodeBoxLayout v

    let internal tryButtonAffordanceOption (v: obj) : Result<Affordance option, DecodeError> =
        viaJsonOpt (decodeAffordance AffordanceSlotRule.Forbidden) v

    let internal trySelectAffordanceOption (v: obj) : Result<Affordance option, DecodeError> =
        viaJsonOpt (decodeAffordance AffordanceSlotRule.Required) v

    let internal tryFormatOption (v: obj) : Result<Format option, DecodeError> = viaJsonOpt decodeFormat v

    let internal tryChartAnnotationListOption (v: obj) : Result<ChartAnnotation list option, DecodeError> =
        viaJsonOpt (listOf decodeChartAnnotation) v

    let internal tryChartScaleOption (v: obj) : Result<ChartScale option, DecodeError> = viaJsonOpt decodeChartScale v

    let internal tryChartYScaleOption (v: obj) : Result<ChartYScale option, DecodeError> =
        viaJsonOpt decodeChartYScale v

    let internal tryCurveMethodOption (v: obj) : Result<CurveMethod option, DecodeError> =
        viaJsonOpt decodeCurveMethod v

    let internal tryChartIntervalOption (v: obj) : Result<ChartInterval option, DecodeError> =
        viaJsonOpt decodeChartInterval v

    let internal tryChartSortOption (v: obj) : Result<ChartSort option, DecodeError> = viaJsonOpt decodeChartSort v

    let internal tryChartSeriesSpecListOption (v: obj) : Result<ChartSeriesSpec list option, DecodeError> =
        viaJsonOpt (listOf decodeChartSeriesSpec) v

    let internal tryJValMap (v: obj) : Result<Map<string, JVal>, DecodeError> = viaJson decodeJValMap v

    let internal tryContentHashOption (v: obj) : Result<ContentHash option, DecodeError> =
        viaJsonOpt (viaWalk (policy.ContentHash policy)) v

    let internal tryDefaultSortOption (v: obj) : Result<DefaultSort option, DecodeError> =
        viaJsonOpt decodeDefaultSort v

    let internal tryShapeList (v: obj) : Result<Shape list, DecodeError> = viaJson (listOf decodeShape) v

    let internal tryDrawStyle (v: obj) : Result<DrawStyle, DecodeError> = viaJson decodeDrawStyle v

    let internal tryViewBox (v: obj) : Result<ViewBox, DecodeError> = viaJson decodeViewBox v

    let internal tryHoleDeclList (v: obj) : Result<HoleDecl list, DecodeError> = viaJson (listOf decodeHoleDecl) v

    let internal tryEffectClass (v: obj) : Result<EffectClass, DecodeError> = viaJson decodeEffectClass v

    let internal trySrcSetEntryList (v: obj) : Result<SrcSetEntry list, DecodeError> =
        viaJson (listOf decodeSrcSetEntry) v

    /// The Markdown decoder's two list rules hold here too: a present list is non-empty, and
    /// its names are unique.
    let internal tryMarkdownCitationList (v: obj) : Result<MarkdownCitation list, DecodeError> =
        let citations (j: JVal) =
            match j with
            | JVal.JArr [] -> emptyCitations ""
            | _ -> Bridge.list (markdownCitation policy) j |> Result.bind (uniqueCitationNames "")

        viaJson (viaWalk citations) v

    let internal tryMediaKind (v: obj) : Result<MediaKind, DecodeError> = viaJson decodeMediaKind v

    let internal tryTrackEntryList (v: obj) : Result<TrackEntry list, DecodeError> = viaJson (listOf decodeTrackEntry) v

    let internal tryMetricComparisonList (v: obj) : Result<MetricComparison list, DecodeError> =
        viaJson (listOf decodeMetricComparison) v

    let internal tryGuestChannel (v: obj) : Result<GuestChannel, DecodeError> = viaJson decodeGuestChannel v

    let internal tryDrawingHandleList (v: obj) : Result<DrawingHandle list, DecodeError> =
        viaJson decodeDrawingHandles v

    let internal tryDrawingManipulationOption (v: obj) : Result<DrawingManipulation option, DecodeError> =
        viaJsonOpt decodeDrawingManipulation v

    /// Read against the Select's source, as the Select decoder reads `groups`: a value naming
    /// no static option is refused.
    let internal trySelectOptionGroupListOf
        (source: Binding<SelectOption list>)
        (v: obj)
        : Result<SelectOptionGroup list, DecodeError> =
        viaJson (fun path j -> decodeSelectOptionGroups path (Ok source) j) v

    let internal tryTabHeaderListOption (v: obj) : Result<TabHeader list option, DecodeError> =
        viaJsonOpt (listOf decodeTabHeader) v

    /// Each row under the Tree decoder's nesting bound, the root list counting as depth 1.
    let internal tryTreeItemList (v: obj) : Result<TreeItem list, DecodeError> =
        viaJson (viaWalk (Bridge.list (treeItemAt 1 policy))) v

    // The members typed by the host's message type (Phase 2968, D57), read by the node decoder's own rules at the
    // tree's message type. The three list members' decoded forms hold no message: each handler slot is read as
    // presence, an inert closure returning `Action.Chain []`. Only an action can hold one.

    /// A message position of a decoded action (`Dispatch`, `Call.onResult`, `ReadFileBody.onRead`), on the tree an
    /// `UpdateProp` writes into. The wire holds only the `"<closure>"` placeholder there, so it is written where the
    /// tree's message type can hold the placeholder (the wire-decoded tree, at `obj`) and refused where it cannot (a
    /// typed tree). Under Fable, which erases the message type, the two trees are one runtime type and the
    /// placeholder is written, as a cast-guarded binding payload is (Phase 191).
    let private messageOnTree<'Msg> (path: string) : Result<'Msg, DecodeError> =
#if FABLE_COMPILER
        Ok(unbox<'Msg> (box closureSentinel))
#else
        try
            Ok(unbox<'Msg> (box closureSentinel))
        with :? System.InvalidCastException ->
            err
                DecodeErrorCode.WRONG_TYPE
                path
                "the action holds an in-process message (a Dispatch, a Call's onResult or a ReadFileBody's onRead), which the wire carries only as the \"<closure>\" placeholder, and this tree's message type cannot hold the placeholder. Write an action that holds no message, or set the typed action in process"
                (Some "an action holding no in-process message")
#endif

    let internal tryAction<'Msg> (v: obj) : Result<Action<'Msg>, DecodeError> =
        viaJson (decodeActionAs messageOnTree) v

    let internal tryActionOption<'Msg> (v: obj) : Result<Action<'Msg> option, DecodeError> =
        viaJsonOpt (decodeActionAs messageOnTree) v

    let internal tryColumnErasedList<'Msg> (v: obj) : Result<ColumnErased<'Msg> list, DecodeError> =
        viaJson (listOf decodeColumnErased) v

    let internal tryFormFieldList<'Msg> (v: obj) : Result<FormField<'Msg> list, DecodeError> =
        viaJson (listOf decodeFormField) v

    let internal tryFilterSpecList<'Msg> (v: obj) : Result<FilterSpec<'Msg> list, DecodeError> =
        viaJson (listOf decodeFilterSpec) v

    let internal tryKeyBindingList<'Msg> (v: obj) : Result<KeyBinding<'Msg> list, DecodeError> =
        viaJson (decodeKeyBindingsAs messageOnTree) v

    let internal tryButtonMenuItemList<'Msg> (v: obj) : Result<ButtonMenuItem<'Msg> list, DecodeError> =
        viaJson (decodeButtonMenuItemsAs messageOnTree) v

    let internal tryStaticRowsOption<'Msg> (v: obj) : Result<StaticRows<'Msg> option, DecodeError> =
        viaJsonOpt (decodeStaticRowsAs messageOnTree) v

// ─── Public surface ─────────────────────────────────────────────────────

/// Map a `tryParse` failure onto the `DecodeError` envelope. `LIMIT_EXCEEDED`
/// keeps the parser's own message — it already names the limit and the observed
/// value — because "input is not valid JSON" would be an actively wrong
/// diagnosis: the input was perfectly well-formed and simply too big to walk.
let private parseFailure (code: DecodeErrorCode, path: string, message: string) : Result<'a, DecodeError> =
    match code with
    | DecodeErrorCode.LIMIT_EXCEEDED ->
        err
            code
            path
            message
            (Some
                "a payload within the WIRE_FORMAT §21 resource limits (node depth, JSON depth, string length, array length)")
    | _ ->
        err
            code
            "$"
            (sprintf "input is not valid JSON: %s" message)
            (Some "well-formed JSON object per the canonical-JSON shape")


/// The strict parser, in the shape `Repair.repairWith` asks for.
let private repairParse (text: string) : Repair.Parse<Json> =
    match tryParse text with
    | Ok j -> Repair.Parse.Parsed j
    | Error(DecodeErrorCode.LIMIT_EXCEEDED, _, _) -> Repair.Parse.OverLimit
    | Error _ -> Repair.Parse.Malformed

/// Repair a malformed canonical-JSON NODE document, deliberately (WIRE_FORMAT.md
/// §28; Phase 1923). Pure: text in, text out, nothing counted.
///
/// `Repaired(text, applied)` names every catalogue repair it performed
/// (`Repair.RepairId`); a document that already parses comes back unchanged
/// with `applied = []`. `NotRepairable reason` carries a `Repair.Refusal` token.
///
/// The repaired text is NOT a decoded tree and is not trusted: decode it
/// strictly (`decodeNode`) and validate the result, exactly as for text that
/// needed no repair. The `over-close-unique` uniqueness gate decodes each
/// candidate under the UNNARROWED decoder — repair is a property of the text,
/// and a §23 admission policy applies at the decode that follows, so a policy
/// can refuse a repaired document but never makes one repairable.
let repair (text: string) : Repair.RepairOutcome =
    Repair.repairWith repairParse (fun j -> Result.isOk (decodeNodeAst (walkRoot DecodePolicy.admitAll) "$" j)) text

// ─── The defect list (WIRE_FORMAT §29; Phase 1935) ──────────────────────

/// One segment of a §6 `Path`: a member name or an array index.
[<RequireQualifiedAccess>]
type private PathSegment =
    | Index of string
    | Name of string

/// Split a `$`-rooted §6 path into its segments (§29.3). `.name` runs to the next
/// `.` or `[`; `[digits]` is an index; anything else in brackets is read as a
/// name, so every string splits the same way on every host.
let private pathSegments (path: string) : PathSegment list =
    let n = path.Length
    let segs = ResizeArray<PathSegment>()
    let mutable i = if n > 0 && path.[0] = '$' then 1 else 0

    let readName (start: int) =
        let mutable k = start

        while k < n && path.[k] <> '.' && path.[k] <> '[' do
            k <- k + 1

        k

    let isDigits (t: string) =
        t.Length > 0 && t |> Seq.forall (fun c -> c >= '0' && c <= '9')

    while i < n do
        match path.[i] with
        | '.' ->
            let e = readName (i + 1)
            segs.Add(PathSegment.Name(path.Substring(i + 1, e - i - 1)))
            i <- e
        | '[' ->
            let close = path.IndexOf(']', i + 1)

            if close >= 0 && isDigits (path.Substring(i + 1, close - i - 1)) then
                segs.Add(PathSegment.Index(path.Substring(i + 1, close - i - 1)))
                i <- close + 1
            else
                let e = readName (i + 1)
                segs.Add(PathSegment.Name(path.Substring(i, e - i)))
                i <- e
        | _ ->
            let e = readName i
            segs.Add(PathSegment.Name(path.Substring(i, e - i)))
            i <- e

    List.ofSeq segs

let private compareSegment (a: PathSegment) (b: PathSegment) : int =
    match a, b with
    | PathSegment.Index x, PathSegment.Index y ->
        // Numeric order without overflow: strip leading zeros, then the shorter
        // run of digits is the smaller number.
        let x' = x.TrimStart '0'
        let y' = y.TrimStart '0'

        if x'.Length <> y'.Length then
            compare x'.Length y'.Length
        else
            System.String.CompareOrdinal(x', y')
    | PathSegment.Index _, PathSegment.Name _ -> -1
    | PathSegment.Name _, PathSegment.Index _ -> 1
    | PathSegment.Name x, PathSegment.Name y -> System.String.CompareOrdinal(x, y)

/// The §29.3 canonical order over defect paths: segment by segment, an index
/// numerically, a member name Ordinally (the §2 rule-2 member order, the order
/// the canonical encoder writes members in), an ancestor before its descendants.
let private compareDefectPaths (a: string) (b: string) : int =
    let rec go (xs: PathSegment list) (ys: PathSegment list) =
        match xs, ys with
        | [], [] -> 0
        | [], _ -> -1
        | _, [] -> 1
        | x :: xs', y :: ys' ->
            match compareSegment x y with
            | 0 -> go xs' ys'
            | c -> c

    go (pathSegments a) (pathSegments b)

/// A defect list in the §29.3 canonical order: by path, then by code (Ordinal),
/// one entry per (code, path). Where one walk constructed two errors with the
/// same code and path (a rewrite of a defect that constructs a fresh error), the
/// LAST constructed is the one kept. Public so a consumer holding defects from
/// elsewhere orders them exactly as the decoder does.
let orderDefects (defects: DecodeError list) : DecodeError list =
    let latest = System.Collections.Generic.Dictionary<string, DecodeError>()

    for d in defects do
        latest.[d.Code + "\u0000" + d.Path] <- d

    latest.Values
    |> List.ofSeq
    |> List.sortWith (fun a b ->
        match compareDefectPaths a.Path b.Path with
        | 0 -> System.String.CompareOrdinal(a.Code, b.Code)
        | c -> c)

/// Run one node walk with the defect sink installed, and turn a refusal into its
/// §29 defect list. An accepted document is accepted whatever the sink holds: an
/// error constructed and legitimately discarded by an accepting walk is not a
/// defect. A §21 breach ends the walk and is reported ALONE (§29.1) — the first
/// one the walk reached.
let private collectDefects (walk: unit -> Result<'a, DecodeError>) : Result<'a, DecodeError list> =
    let outer = DefectSink.Current
    let sink = ResizeArray<DecodeError>()
    DefectSink.Current <- sink

    try
        match walk () with
        | Ok v -> Ok v
        | Error returned ->
            let collected = List.ofSeq sink
            let limit = DecodeErrorCode.toString DecodeErrorCode.LIMIT_EXCEEDED

            match collected |> List.tryFind (fun d -> d.Code = limit) with
            | Some breach -> Error [ breach ]
            | None ->
                // The error the walk returned is always one of its defects; a
                // record-copy rewrite that did not go through `amendDefect` would
                // otherwise be missing from the list.
                let all =
                    if
                        collected
                        |> List.exists (fun d -> d.Code = returned.Code && d.Path = returned.Path)
                    then
                        collected
                    else
                        collected @ [ returned ]

                Error(orderDefects all)
    finally
        DefectSink.Current <- outer

/// The reliance events of one decode (Phase 2064): the recoveries applied to
/// the document, and the recoveries the gate examined and declined, under the
/// `Reliance` ids.
type private RelianceEvents =
    { Applied: string list
      Declined: string list }

let private noReliance = { Applied = []; Declined = [] }

/// The shared node-decode spine (Phase 1923). A document that parses is decoded
/// under `policy`. A parse failure is the answer under `Recovery.Off` — the
/// default. Under the opt-in `Recovery.Lenient` an `INVALID_JSON` failure is
/// handed to `repair`, and a repaired text is decoded strictly under `policy`:
/// the lenient decoder IS `repair` then strict decode, one implementation.
/// Only this path produces reliance events, and it RETURNS them beside the
/// result rather than recording them anywhere.
///
/// `parsed` is the document already parsed (by `tryParse`, or by `parseJVal` for
/// a `JVal` entry), and `text` the bytes it was parsed from, read only when the
/// lenient path repairs a refusal.
let private decodeParsedNodeWith
    (policy: DecodePolicy)
    (parsed: Result<Json, DecodeErrorCode * string * string>)
    (text: Lazy<string>)
    : Result<Node<obj>, DecodeError list> * RelianceEvents =
    let parseFailure failure =
        parseFailure failure |> Result.mapError List.singleton

    match parsed with
    | Ok j -> collectDefects (fun () -> decodeNodeAst (walkRoot policy) "$" j), noReliance
    | Error((DecodeErrorCode.INVALID_JSON, _, _) as failure) when DecodePolicy.recovers policy ->
        match repair text.Value with
        | Repair.RepairOutcome.Repaired(repaired, applied) when not applied.IsEmpty ->
            match tryParse repaired with
            | Ok j ->
                collectDefects (fun () -> decodeNodeAst (walkRoot policy) "$" j), { noReliance with Applied = applied }
            | Error _ -> parseFailure failure, noReliance
        | Repair.RepairOutcome.NotRepairable reason when
            reason = Repair.Refusal.OverCloseAmbiguous
            || reason = Repair.Refusal.OverCloseNoCleanCandidate
            || reason = Repair.Refusal.OverCloseBounds
            ->
            // The over-close gate examined the document and declined — an
            // event, because a class that is silently refused stops generating
            // demand signal exactly as one silently recovered does.
            parseFailure failure,
            { noReliance with
                Declined = [ Reliance.OverCloseRefused ] }
        | _ -> parseFailure failure, noReliance
    | Error failure -> parseFailure failure, noReliance

let private decodeNodeCoreWith
    (policy: DecodePolicy)
    (json: string)
    : Result<Node<obj>, DecodeError list> * RelianceEvents =
    decodeParsedNodeWith policy (tryParse json) (lazy json)

/// The single-error form: the FIRST entry of the §29 defect list, so which of
/// several defects a refusal names is fixed by the specification rather than by
/// the order this host happens to decode members in.
let private firstDefect (r: Result<'a, DecodeError list>) : Result<'a, DecodeError> = r |> Result.mapError List.head

let private decodeNodeCore (policy: DecodePolicy) (json: string) : Result<Node<obj>, DecodeError> =
    fst (decodeNodeCoreWith policy json) |> firstDefect

/// `decodeNodeCore` over a Core `JVal` — what `decodeNodeCore policy (Canonical.write Rendering.CrossHost jv)`
/// decides, without the render and re-parse on the path that accepts.
let private decodeNodeCoreJVal (policy: DecodePolicy) (jv: JVal) : Result<Node<obj>, DecodeError> =
    let rendered = lazy (Canonical.write Rendering.CrossHost jv)

    fst (decodeParsedNodeWith policy (parseJVal jv rendered) rendered)
    |> firstDefect

/// Decode a canonical-JSON encoded `Node<'Msg>` payload into a `WireTree` —
/// the storage-shape `Node<obj>` marked as wire-originated. The wire format is
/// the output of `Fuaran.UI.OpStream.Abstractions.CanonicalJson.encodeNode`.
/// Closure-bearing slots decode to inert placeholders carrying the `"<closure>"`
/// sentinel, so the result is safe to persist / diff / apply ops to / drive
/// through a bounded program loop (`Fuaran.Program.Bounded`'s driver takes a
/// `WireTree` directly) but NOT to
/// render through the live client renderer (its handlers are gone) — see
/// `WireTree`. The orchestrator's typed re-attachment happens downstream
/// (`moduleMsgDecoder: JVal -> 'Msg`). Use `decodeNodeObj` for the raw
/// `Node<obj>` when you are the reattachment / persistence boundary.
let decodeNode (json: string) : Result<WireTree, DecodeError> =
    decodeNodeCore DecodePolicy.admitAll json |> Result.map WireTree.ofDecoded

/// Raw `Node<obj>` decode — the escape hatch for reattachment / persistence
/// boundaries that need the unmarked tree (equivalent to
/// `decodeNode json |> Result.map WireTree.reify`). Prefer `decodeNode`; this
/// exists so those boundaries don't wrap-then-immediately-reify.
let decodeNodeObj (json: string) : Result<Node<obj>, DecodeError> =
    decodeNodeCore DecodePolicy.admitAll json

/// Decode a canonical-JSON encoded `TreeOp<'Msg>` payload into the
/// storage-shape `TreeOp<obj>`. Symmetric with
/// `Fuaran.UI.OpStream.Abstractions.CanonicalJson.encodeOp`.
let decodeOp (json: string) : Result<TreeOp<obj>, DecodeError> =
    match tryParse json with
    | Error failure -> parseFailure failure
    | Ok j -> decodeTreeOpAst (walkRoot DecodePolicy.admitAll) "$" j

// ─── `JVal` entry points (Phase 2059) ────────────────────────────────────
//
// For a caller that already holds the payload as a Core `JVal` — parsed out of
// an envelope by the substrate's parser — and would otherwise `Canonical.write Rendering.CrossHost` it
// only to hand this decoder the text. Each decides exactly what its text twin
// decides over `Canonical.write Rendering.CrossHost jv`: the same value, or the same refusal, code,
// path and message alike (see `lowerJVal`). Only the work differs.

/// `decodeNode` over a Core `JVal`: what `decodeNode (Canonical.write Rendering.CrossHost jv)` returns.
let decodeNodeJVal (jv: JVal) : Result<WireTree, DecodeError> =
    decodeNodeCoreJVal DecodePolicy.admitAll jv |> Result.map WireTree.ofDecoded

/// `decodeNodeObj` over a Core `JVal`: what `decodeNodeObj (Canonical.write Rendering.CrossHost jv)` returns.
let decodeNodeObjJVal (jv: JVal) : Result<Node<obj>, DecodeError> =
    decodeNodeCoreJVal DecodePolicy.admitAll jv

/// `decodeOp` over a Core `JVal`: what `decodeOp (Canonical.write Rendering.CrossHost jv)` returns.
let decodeOpJVal (jv: JVal) : Result<TreeOp<obj>, DecodeError> =
    match parseJVal jv (lazy (Canonical.write Rendering.CrossHost jv)) with
    | Error failure -> parseFailure failure
    | Ok j -> decodeTreeOpAst (walkRoot DecodePolicy.admitAll) "$" j

// ─── Policy-bearing entry points (WIRE_FORMAT §23) ────────────────────────
//
// Sibling entry points rather than an optional parameter on the three above,
// and the reason is a language constraint rather than a preference: F# optional
// parameters exist only on TYPE MEMBERS, so defaulting `decodeNode` in place
// would mean converting this module's public functions into members of a class
// — a breaking reshape of the entire decoder surface, on every host that
// consumes it, to buy syntactic sugar. The TS host, whose language does have
// the construct, takes the optional-argument form there; what the two hosts owe
// each other is the same BEHAVIOUR on the same bytes, not the same arity.
//
// The three above are exactly these three at `DecodePolicy.admitAll`, which is
// what keeps "the default is unchanged" a property of the code rather than a
// claim about it: there is one decode path, entered at two arities.

/// `decodeNode` under a host-declared admission policy: a tree naming a kind
/// outside `policy` is refused with `KIND_NOT_ADMITTED` at the offending
/// `kind.$type`, naming the kind and the policy. Every other outcome — success,
/// and every other refusal — is byte-for-byte what `decodeNode` produces.
let decodeNodeWithPolicy (policy: DecodePolicy) (json: string) : Result<WireTree, DecodeError> =
    decodeNodeCore policy json |> Result.map WireTree.ofDecoded

/// `decodeNodeObj` under a host-declared admission policy.
let decodeNodeObjWithPolicy (policy: DecodePolicy) (json: string) : Result<Node<obj>, DecodeError> =
    decodeNodeCore policy json

/// The outcome of one decode: its result, and the reliance events of THIS
/// document — which decode-time recoveries were applied to it (Phase 1532),
/// and which the gate examined and declined (Phase 2064).
///
/// A repaired decode is indistinguishable from a clean one in a plain
/// `Result`, so a boundary that wants to log it, refuse it, or mark the tree
/// provenance-suspect had nothing to read. `Recovered` names the applied
/// recoveries and `Refused` the declined ones, under the `Reliance` ids
/// (`Reliance.ImpliedNodeClose`, `Reliance.OverCloseUnique`,
/// `Reliance.OverCloseRefused`). These are the only reading: there is no
/// process-wide counter (Phase 2064 removed it), so a cohort total is the sum
/// of the outcomes a consumer holds.
///
/// `Recovered` is empty on every clean decode and on every document that was
/// not repaired; `Refused` is empty unless the over-close gate declined.
type DecodeOutcome<'T> =
    { Result: Result<'T, DecodeError>
      Recovered: string list
      Refused: string list }

/// `decodeNodeWithPolicy`, plus the per-document reliance record. The `Result`
/// field is byte-for-byte what `decodeNodeWithPolicy` returns for the same
/// inputs — this entry point observes the decode, it does not change it.
let decodeNodeWithOutcome (policy: DecodePolicy) (json: string) : DecodeOutcome<WireTree> =
    let result, events = decodeNodeCoreWith policy json

    { Result = result |> firstDefect |> Result.map WireTree.ofDecoded
      Recovered = events.Applied
      Refused = events.Declined }

/// `decodeNodeObjWithPolicy`, plus the per-document reliance record.
let decodeNodeObjWithOutcome (policy: DecodePolicy) (json: string) : DecodeOutcome<Node<obj>> =
    let result, events = decodeNodeCoreWith policy json

    { Result = result |> firstDefect
      Recovered = events.Applied
      Refused = events.Declined }

/// `decodeNodeWithPolicy`, reporting EVERY independent defect (WIRE_FORMAT §29;
/// Phase 1935). A refusal carries the defect list in the §29.3 canonical order:
/// never empty, and its head is exactly the error `decodeNodeWithPolicy` returns
/// for the same inputs. `INVALID_JSON` and a §21 breach are one-entry lists, the
/// walk stopping there. An accepted document is `Ok` exactly as from
/// `decodeNodeWithPolicy`: this entry point shows more of a refusal, and decides
/// nothing differently.
let decodeNodeWithDefects (policy: DecodePolicy) (json: string) : Result<WireTree, DecodeError list> =
    fst (decodeNodeCoreWith policy json) |> Result.map WireTree.ofDecoded

/// `decodeNodeObjWithPolicy`, reporting every independent defect (§29).
let decodeNodeObjWithDefects (policy: DecodePolicy) (json: string) : Result<Node<obj>, DecodeError list> =
    fst (decodeNodeCoreWith policy json)

/// `decodeOp` under a host-declared admission policy. An op carries node kinds
/// two ways — a node-bearing arm's tree, and `EditNode`'s replacement kind — and
/// both are gated, because an op stream that could introduce a refused kind into
/// an admitted tree would make the policy a property of the first decode only.
let decodeOpWithPolicy (policy: DecodePolicy) (json: string) : Result<TreeOp<obj>, DecodeError> =
    match tryParse json with
    | Error failure -> parseFailure failure
    | Ok j -> decodeTreeOpAst (walkRoot policy) "$" j

// ─── The op's kept members (WIRE_FORMAT §15.8, Phase 2880) ──────────────────

/// The op decode with the op's own host-only slot filled: every member the op's JSON
/// carried that its shape does not declare, by path inside the op. The op itself is exactly
/// `decodeOp`'s; the nodes it carries hold their own kept members either way.
let private decodeOpKeptAst (w: Walk) (j: Json) : Result<KeptOp<obj>, DecodeError> =
    withReadLog (fun () ->
        decodeTreeOpAst w "$" j
        |> Result.bind (fun op ->
            // The typed values an op holds outside a node, where an unreadable default is told
            // from a read one (§5, inside an op since Phase 2926): an `EditNode`'s new kind, an
            // `UpdateAccessibility` record, an `UpdateTooltip` text, and a `Batch`'s members'.
            let rec typedOf (op: TreeOp<obj>) : Fuaran.Core.JVal =
                match op with
                | TreeOp.EditNode(_, kind) ->
                    Fuaran.Core.JObj [ "newKind", Fuaran.UI.Generated.encodeNodeKindJson kind ]
                | TreeOp.UpdateAccessibility(_, a) ->
                    Fuaran.Core.JObj [ "accessibility", Fuaran.UI.Generated.encodeAccessibilityJson a ]
                | TreeOp.UpdateTooltip(_, Some t) ->
                    Fuaran.Core.JObj [ "tooltip", Fuaran.UI.Generated.encodeTextSourceJson t ]
                | TreeOp.Batch ops -> Fuaran.Core.JObj [ "ops", Fuaran.Core.JArr(List.map typedOf ops) ]
                | _ -> Fuaran.Core.JObj []

            let typed = Some(lazy (typedOf op))

            // A `ReplaceBinding`'s binding is a position the op does not type (§5, inside an op
            // since Phase 2926): a structured default is held as the JSON it decoded to, which the
            // encoder cannot spell, so the slot carries it as written at its own path.
            let rec structuredDefaults (prefix: Fuaran.Core.PathSegment list) (op: TreeOp<obj>) (j: Json) =
                match op, j with
                | TreeOp.ReplaceBinding(_, _, b), JObject fields ->
                    let names =
                        match b with
                        | Binding.State _ -> [ "defaultValue"; "initialValue"; "default" ]
                        | Binding.Filter _
                        | Binding.Selection _ -> [ "defaultValue" ]
                        | _ -> []

                    match Map.tryFind "binding" fields with
                    | Some(JObject binding) ->
                        match names |> List.tryPick (fun n -> Map.tryFind n binding) with
                        | Some(JObject _ | JArray _ as dv) ->
                            carriedValue dv
                            |> Option.map (fun jv ->
                                prefix
                                @ [ Fuaran.Core.PathSegment.Key "binding"
                                    Fuaran.Core.PathSegment.Key "defaultValue" ],
                                jv,
                                true)
                            |> Option.toList
                        | _ -> []
                    | _ -> []
                | TreeOp.Batch ops, JObject fields ->
                    match Map.tryFind "ops" fields with
                    | Some(JArray items) when List.length items = List.length ops ->
                        List.zip ops items
                        |> List.mapi (fun i (op, item) ->
                            structuredDefaults
                                (prefix @ [ Fuaran.Core.PathSegment.Key "ops"; Fuaran.Core.PathSegment.Index i ])
                                op
                                item)
                        |> List.concat
                    | _ -> []
                | _ -> []

            let entries =
                match j with
                | JObject fields -> keptMembersOfOp typed fields @ structuredDefaults [] op j
                | _ -> []

            let kept = keptOf false entries

            refuseKeptUnderPolicy w "$" (keptOf true entries)
            |> Result.map (fun () -> { Op = op; KeptMembers = kept })))

/// `decodeOp`, keeping the members the op's JSON carried that its shape does not declare
/// (§15.8: one slot per decoded op). `CanonicalJson.encodeOpKept` writes them back, so a
/// replicated op re-encodes to its producer's bytes; `Apply.applyKept` installs the ones
/// its value brings into the tree.
let decodeOpKept (json: string) : Result<KeptOp<obj>, DecodeError> =
    match tryParse json with
    | Error failure -> parseFailure failure
    | Ok j -> decodeOpKeptAst (walkRoot DecodePolicy.admitAll) j

/// `decodeOpKept` under a host-declared admission policy: a kept member holding a `$type`
/// value is refused with `KIND_NOT_ADMITTED` at its path, as on a node.
let decodeOpKeptWithPolicy (policy: DecodePolicy) (json: string) : Result<KeptOp<obj>, DecodeError> =
    match tryParse json with
    | Error failure -> parseFailure failure
    | Ok j -> decodeOpKeptAst (walkRoot policy) j

/// The kept members inside a value an op writes, judged against the declared shape of the
/// member it is written to (`Apply.applyKept`, for an `UpdateProp` carrying a structured
/// wire value). Table-only: no decoder read the value, so only `idl.json`'s declared members
/// count as declared.
///
/// Phase 2926 — and its carried defaults (§5): the field's own decode rule read the value
/// (§3.4), and `typed` is the member as it was written, so a binding's `defaultValue` the
/// written member does not hold is one that rule could not read, carried as written.
let internal keptInValue
    (shape: WireShapes.Shape)
    (typed: Lazy<Fuaran.Core.JVal option>)
    (value: JVal)
    : (Fuaran.Core.PathSegment list * Fuaran.Core.JVal) list =
    match parseJVal value (lazy (Canonical.write Rendering.CrossHost value)) with
    | Error _ -> []
    | Ok j ->
        // Every binding object is a candidate; the typed member confirms which defaults went.
        let log = ReadLog()

        let rec candidates (j: Json) =
            match j with
            | JObject m ->
                match Map.tryFind "$type" m with
                | Some(JString("State" | "Filter" | "Selection")) -> log.Carried.Add m
                | _ -> ()

                m |> Map.iter (fun _ v -> candidates v)
            | JArray xs -> List.iter candidates xs
            | _ -> ()

        candidates j

        let typed =
            lazy
                (match typed.Value with
                 | Some t -> Fuaran.Core.JObj [ "v", t ]
                 | None -> Fuaran.Core.JObj [])

        // Wrap the value as the one member of a synthetic object whose shape names it.
        keptEntriesUnder log (Some typed) (Map.ofList [ "v", j ]) (Some [ "v", shape ])
        |> List.choose (fun (p, v, _) ->
            match p with
            | Fuaran.Core.PathSegment.Key "v" :: rest -> Some(rest, v)
            | _ -> None)

// ─── Behind reader — tolerant decode + the lifted `fallback` (Phase 1812) ────

/// The reference host's BEHIND-reader composition of `Fuaran.Core.Versioning`
/// (the §15 substrate: negotiate, transport-only `Unknown`, must-ignore-but-
/// preserve) with this host's own policy-gated node decoder — the seam every §15
/// host performs, here in the library rather than only in the corpus emitter's
/// test bridge, because Phase 1812 gives a behind reader something to RENDER.
///
/// Three facts hold by construction and are what the escape-hatch inventory
/// asked to be shown:
///
///  1. `decodeTolerant` is Core's and is still the SOLE producer of `Unknown`;
///     nothing here constructs one, and `reencode` of the preserved payload is
///     byte-for-byte the producer's bytes (`fallback` included).
///  2. `liftFallback` reads the `fallback` key off the preserved payload and hands
///     the value to the SAME policy-gated decoder a top-level node meets, through
///     its `JVal` entry, which decides what `decodeNodeObjWithPolicy` decides over
///     the value's canonical bytes. A `DecodePolicy` that refuses a kind refuses it
///     inside a fallback exactly as it does at the root; the §21 bounds apply; the
///     preserved payload is never edited.
///  3. A fallback that fails to decode is a `Placeholder`, never a partial render
///     and never a crash — the three honest responses of §15.3 are unchanged.
module BehindReader =

    /// Whether this host's decoder knows a node kind — probed against the
    /// decoder itself so the answer is zero-drift with its kind set: an unknown
    /// top-level kind fails with `WRONG_NODE_KIND`; a known kind (even one
    /// missing required fields) fails with some other code, or succeeds.
    let isKnownKind (tag: string) : bool =
        let probe = "{\"id\":\"_probe_kind\",\"kind\":{\"$type\":\"" + tag + "\"}}"

        match decodeNodeObj probe with
        | Ok _ -> true
        | Error e -> e.Code <> "WRONG_NODE_KIND"

    /// A node payload's `kind.$type` discriminator, off the parsed Core value.
    let private nodeTagOf (jv: JVal) : Result<string, string> =
        Decoder.describing (Decoder.field "kind" Decoder.json) jv
        |> Result.bind (Decoder.describing (Decoder.field "$type" Decoder.json))
        |> Result.bind (Decoder.describing Decoder.str)

    let private decodeKnownWith (policy: DecodePolicy) (jv: JVal) : Result<Node<obj>, string> =
        match decodeNodeCoreJVal policy jv with
        | Ok n -> Ok n
        | Error e -> Error(e.Code + " at " + e.Path)

    /// Tolerantly decode ONE node object under a policy: a known kind through the
    /// ordinary decoder, an unknown one as Core's transport-only `Unknown` with
    /// its payload preserved verbatim. A genuinely malformed object (no
    /// discriminator) is a decode error, as §15.3 requires.
    let decodeNodeTolerantWithPolicy (policy: DecodePolicy) (jv: JVal) : Result<Versioning.Decoded<Node<obj>>, string> =
        Versioning.decodeTolerant nodeTagOf isKnownKind (decodeKnownWith policy) jv

    /// `decodeNodeTolerantWithPolicy` under the default policy.
    let decodeNodeTolerant (jv: JVal) : Result<Versioning.Decoded<Node<obj>>, string> =
        decodeNodeTolerantWithPolicy DecodePolicy.admitAll jv

    /// Lift the author-declared `fallback` out of an `Unknown`'s preserved payload
    /// WITHOUT removing it from the bytes: `Ok None` when the producer authored
    /// none, `Ok (Some node)` when it decodes under `policy`, `Error` when it was
    /// authored and does not — which the view below turns into the placeholder.
    let liftFallbackWithPolicy
        (policy: DecodePolicy)
        (u: Versioning.UnknownKind)
        : Result<Node<obj> option, DecodeError> =
        match Decoder.describing (Decoder.field "fallback" Decoder.json) u.Payload with
        | Error _ -> Ok None
        | Ok fb -> decodeNodeCoreJVal policy fb |> Result.map Some

    /// `liftFallbackWithPolicy` under the default policy.
    let liftFallback (u: Versioning.UnknownKind) : Result<Node<obj> option, DecodeError> =
        liftFallbackWithPolicy DecodePolicy.admitAll u

    /// What this reader SHOWS for a tolerant decode: the node, the lifted
    /// fallback, or the labelled placeholder (§15.3) — "needs `<profile>`" when
    /// the artifact declared one, else the unknown kind by name.
    let viewWithPolicy (policy: DecodePolicy) (d: Versioning.Decoded<Node<obj>>) : BehindView<obj> =
        match d with
        | Versioning.Known n -> BehindView.Rendered n
        | Versioning.Unknown u ->
            match liftFallbackWithPolicy policy u with
            | Ok(Some fb) -> BehindView.Rendered fb
            | Ok None
            | Error _ -> BehindView.Placeholder(u.Kind, u.RequiredProfile |> Option.map Versioning.Capability.render)

    /// `viewWithPolicy` under the default policy.
    let view (d: Versioning.Decoded<Node<obj>>) : BehindView<obj> = viewWithPolicy DecodePolicy.admitAll d
