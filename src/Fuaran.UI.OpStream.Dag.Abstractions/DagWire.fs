namespace Fuaran.UI.OpStream.Dag.Abstractions

open System.Globalization
open System.Text
open Fuaran.UI.Ops.Types
open Fuaran.UI.OpStream.Abstractions

// ============================================================================
//  DagWire — the canonical wire form of a `DagOpRecord`.
//
//  The DagOpRecord wire shape is an ADDITIVE wire artifact: the *linear*
//  `OpRecord` + the Node/TreeOp corpus are untouched. A DAG record serialises
//  as a canonical-JSON object (Ordinal-sorted keys, no whitespace — the same
//  discipline as `CanonicalJson`) carrying the multi-parent links + the nested
//  canonical `TreeOp`:
//
//      {"actor":{…canonical Actor…},"hash":"…","op":{…canonical TreeOp…},
//       "parents":["…","…"],"promptId":"…"?,"resultEnvelope":{…},
//       "streamId":"…","timestamp":<unixSeconds>}
//
//  `promptId` is omitted when `None` (algorithm rule 4). Phase 2645 (the cut)
//  retired `outcomeHash` (a merge node is an ordinary node whose op is its
//  script) and `tombstoned` (a pruned node leaves the live set for the sink's
//  skeleton); `hash` is Core's `Dag.nodeId` (`DagOpRecord.nodeId`). Every other
//  key is kept, so the record's wire shape is the pre-cut one less two members,
//  and a pre-cut envelope — which carries `tombstoned` always — is refused by
//  name, because its address does not recompute under the cut.
//  `op` nests the HOST CODEC's op encoding verbatim, and `actor` nests
//  `Actor.encode` verbatim, so the DAG envelope reuses the TreeOp and actor
//  wire contracts rather than re-specifying either.
//
//  Phase 1587 made that first clause true in both directions. `decodeRecord`
//  has always taken the host codec's `DecodeOp` for the nested `op`; the
//  encoder hardwired the tier's own, so the envelope had a host-owned path one
//  way and a tier-owned path the other, and there was a second op-encoding site
//  beside the codec seam. `encodeRecord` now takes the codec's `EncodeOp` as a
//  parameter (the content fingerprint that took it too is retired: a sink's
//  admission recomputes the address instead, Phase 1937). The default a caller wants is
//  `OpJsonCodec.canonical`'s encode, which is the same function this file used
//  to name — so the bytes an existing store holds are unchanged.
//
//  Phase 1144 replaced the trailing `"userId":"…"` member with the leading
//  `"actor":{…}` — the typed `Human | Agent` the linear chain has carried since
//  Phase 320. Top-level keys stay Ordinal-sorted, which is why `actor` moves to
//  the FRONT of the envelope. It is a MAJOR wire event on the same axis as the
//  content-address change it accompanies (`DagOpRecord`): the actor is inside
//  the address, so a record cannot be re-encoded under the new key while
//  keeping its old hash. `decodeRecord` therefore REFUSES a `userId` envelope by
//  name rather than lifting it — see `docs/migrations/1144-typed-actor-dag-fold.md`.
//
//  Two conformant hosts (F# + the TS reference implementation) encode the same
//  record to byte-identical JSON, and the `parents` array + nested `op` are the
//  pre-image the content hash folds over — so the wire form, the hash, and the
//  corpus all move together (the additive forward-coupling for this artifact).
// ============================================================================

/// A DAG record whose op keeps the members its JSON carried that its shape does not declare
/// (WIRE_FORMAT §15.8, Phase 2888): `Record` as `DagOpRecord` holds it, and the op's one
/// host-only slot beside it, exactly as `KeptOp` holds it beside a `TreeOp`. Read by
/// `DagWire.decodeRecordKept`, written by `DagWire.encodeRecordKept`, so a replicated record
/// re-encodes to its producer's bytes. `DagOpRecord` keeps its shape; its address
/// (`DagOpRecord.recomputeHash`) is over the plain envelope and does not read this slot.
type KeptDagOpRecord<'Msg> =
    { Record: DagOpRecord<'Msg>
      KeptMembers: Fuaran.UI.HostPrelude.KeptMembers }

module DagWire =

    /// A string as a JSON string literal, through Core's canonical escape (Phase 2026).
    let private escapeInto (sb: StringBuilder) (s: string) : unit =
        sb.Append '"' |> ignore
        Fuaran.Core.Json.escapeInto sb s
        sb.Append '"' |> ignore

    let private encodeEnvelope (sb: StringBuilder) (envelope: OpResultEnvelope) : unit =
        match envelope with
        | OpResultEnvelope.Success -> sb.Append "{\"$type\":\"Success\"}" |> ignore
        | OpResultEnvelope.Failure(code, message) ->
            sb.Append "{\"$type\":\"Failure\",\"code\":" |> ignore
            escapeInto sb code
            sb.Append ",\"message\":" |> ignore
            escapeInto sb message
            sb.Append '}' |> ignore

    /// The record's envelope around an op already encoded: the one body `encodeRecord` and
    /// `encodeRecordKept` share.
    let private encodeWith<'Msg> (opJson: string) (record: DagOpRecord<'Msg>) : string =
        let sb = StringBuilder()
        sb.Append '{' |> ignore

        // Ordinal key order: actor < hash < op < parents < promptId <
        // resultEnvelope < streamId < timestamp.
        sb.Append "\"actor\":" |> ignore
        sb.Append(Actor.encode record.Actor) |> ignore

        sb.Append ",\"hash\":" |> ignore
        escapeInto sb record.Hash

        sb.Append ",\"op\":" |> ignore
        sb.Append opJson |> ignore

        sb.Append ",\"parents\":[" |> ignore

        record.Parents
        |> List.iteri (fun i p ->
            if i > 0 then
                sb.Append ',' |> ignore

            escapeInto sb p)

        sb.Append ']' |> ignore

        match record.PromptId with
        | Some p ->
            sb.Append ",\"promptId\":" |> ignore
            escapeInto sb p
        | None -> ()

        sb.Append ",\"resultEnvelope\":" |> ignore
        encodeEnvelope sb record.ResultEnvelope

        sb.Append ",\"streamId\":" |> ignore
        escapeInto sb record.StreamId

        sb.Append ",\"timestamp\":" |> ignore

        sb.Append(record.Timestamp.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture))
        |> ignore

        sb.Append '}' |> ignore
        sb.ToString()

    /// Encode a `DagOpRecord` to its canonical JSON wire form. Keys are emitted
    /// in Ordinal-sorted order; `promptId` is omitted when
    /// `None`. `op` nests `encodeOp`'s output verbatim and `actor` nests
    /// `Actor.encode` verbatim (both pinned encodings, embedded as-is).
    ///
    /// **`encodeOp` is the host's — the codec's `EncodeOp`, exactly as
    /// `decodeRecord` below takes the codec's `DecodeOp`** (Phase 1587). This
    /// function used to hardwire the tier's own canonical op encoder while its
    /// inverse was parameterised, so the DAG wire had a host-owned path in one
    /// direction and a tier-owned one in the other, and a host whose codec
    /// encoded anything else could not round-trip its own records through this
    /// envelope. `OpJsonCodec.canonical`'s encode IS that same function, so a
    /// caller that wants what this always did passes it and nothing changes.
    let encodeRecord<'Msg> (encodeOp: TreeOp<'Msg> -> string) (record: DagOpRecord<'Msg>) : string =
        encodeWith (encodeOp record.Op) record

    /// `encodeRecord` with the op's kept members: `encodeOp` is the host's kept op encoder
    /// (`CanonicalJson.encodeOpKept`), so a record `decodeRecordKept` read is written back to
    /// the bytes it was read from (§15.8, Phase 2888).
    let encodeRecordKept<'Msg> (encodeOp: KeptOp<'Msg> -> string) (record: KeptDagOpRecord<'Msg>) : string =
        encodeWith
            (encodeOp
                { Op = record.Record.Op
                  KeptMembers = record.KeptMembers })
            record.Record

    // ── Decode ────────────────────────────────────────────────────────────
    //
    // A focused scanner over the canonical envelope. It walks only TOP-LEVEL
    // keys (skipping nested values wholesale via string-aware brace matching),
    // so a `"hash"` / `"op"` key appearing INSIDE the nested op is never
    // mistaken for a top-level field. The nested `op` raw substring is handed
    // to the host `IOpJsonCodec<'Msg>` (the `'Msg` shape is host-owned, exactly
    // as for the linear sink).

    /// Scan one JSON value starting at `s[i]`; return the index just past it.
    let rec private scanValue (s: string) (i: int) : int =
        match s[i] with
        | '"' -> scanString s i
        | '{' -> scanBracketed s i '{' '}'
        | '[' -> scanBracketed s i '[' ']'
        | _ ->
            // number / true / false / null — read until a structural char.
            let mutable j = i

            while j < s.Length && s[j] <> ',' && s[j] <> '}' && s[j] <> ']' do
                j <- j + 1

            j

    /// Index just past a string starting at the opening quote `s[i]`.
    and private scanString (s: string) (i: int) : int =
        let mutable j = i + 1
        let mutable fin = false

        while not fin && j < s.Length do
            match s[j] with
            | '\\' -> j <- j + 2
            | '"' ->
                fin <- true
                j <- j + 1
            | _ -> j <- j + 1

        j

    /// Index just past a `{…}` / `[…]` starting at `s[i] = open`, respecting
    /// strings (braces inside strings don't count).
    and private scanBracketed (s: string) (i: int) (openCh: char) (closeCh: char) : int =
        let mutable j = i + 1
        let mutable depth = 1

        while depth > 0 && j < s.Length do
            match s[j] with
            | '"' -> j <- scanString s j
            | c when c = openCh ->
                depth <- depth + 1
                j <- j + 1
            | c when c = closeCh ->
                depth <- depth - 1
                j <- j + 1
            | _ -> j <- j + 1

        j

    /// Unescape a raw JSON string substring (including its surrounding quotes).
    ///
    /// A string with no backslash, nearly every stored one, comes back as the inner
    /// substring itself (Phase 2028); otherwise the runs between escapes are copied
    /// whole. Each escape reads as before, and a bad `\u` still throws from
    /// `Convert.ToInt32`, so a caller catching it reports the same message.
    let private unquote (raw: string) : string =
        let inner = raw.Substring(1, raw.Length - 2)
        let firstEscape = inner.IndexOf '\\'

        if firstEscape < 0 then
            inner
        else
            let sb = StringBuilder(inner.Length)
            sb.Append(inner, 0, firstEscape) |> ignore
            let mutable i = firstEscape

            while i < inner.Length do
                if inner[i] = '\\' && i + 1 < inner.Length then
                    match inner[i + 1] with
                    | '"' ->
                        sb.Append '"' |> ignore
                        i <- i + 2
                    | '\\' ->
                        sb.Append '\\' |> ignore
                        i <- i + 2
                    | 'n' ->
                        sb.Append '\n' |> ignore
                        i <- i + 2
                    | 't' ->
                        sb.Append '\t' |> ignore
                        i <- i + 2
                    | 'u' when i + 5 < inner.Length ->
                        let code = System.Convert.ToInt32(inner.Substring(i + 2, 4), 16)
                        sb.Append(char code) |> ignore
                        i <- i + 6
                    | other ->
                        sb.Append other |> ignore
                        i <- i + 2
                else
                    // The run up to the next backslash, copied whole. `inner[i]` is an
                    // ordinary character or a trailing lone backslash; both stand as is.
                    let next = inner.IndexOf('\\', i + 1)
                    let stop = if next < 0 then inner.Length else next
                    sb.Append(inner, i, stop - i) |> ignore
                    i <- stop

            sb.ToString()

    /// Map of top-level key → raw value substring for a canonical envelope.
    let private topLevelFields (json: string) : Map<string, string> =
        let s = json.Trim()
        let mutable i = 1 // past '{'
        let mutable fields = Map.empty

        while i < s.Length && s[i] <> '}' do
            // key (a string)
            let keyEnd = scanString s i
            let key = unquote (s.Substring(i, keyEnd - i))
            // ':' then value
            let valStart = keyEnd + 1
            let valEnd = scanValue s valStart
            fields <- Map.add key (s.Substring(valStart, valEnd - valStart)) fields
            // skip a trailing comma
            i <-
                if valEnd < s.Length && s[valEnd] = ',' then
                    valEnd + 1
                else
                    valEnd

        fields

    let private parseStringArray (raw: string) : string list =
        let inner = raw.Trim().Trim('[', ']')

        if inner = "" then
            []
        else
            // Each element is a quoted string; reuse the scanner.
            let result = ResizeArray<string>()
            let mutable i = 0

            while i < inner.Length do
                if inner[i] = '"' then
                    let e = scanString inner i
                    result.Add(unquote (inner.Substring(i, e - i)))
                    i <- e
                else
                    i <- i + 1

            List.ofSeq result

    /// Decode a `resultEnvelope` value BY FIELD (Phase 1525).
    ///
    /// It used to decide the case by asking whether the raw text CONTAINED the
    /// substring `"Success"` — a property of the whole envelope rather than of
    /// its discriminator, so
    /// `{"$type":"Failure","code":"E","message":"the \"Success\" branch was not
    /// taken"}` decoded as a SUCCESS. A failure that merely mentions the word is
    /// not an exotic payload: an apply error's message routinely quotes the op,
    /// the field or the variant it refused. The discriminator is now read from
    /// the `$type` member alone, through the same top-level scanner the record
    /// envelope uses, so a nested value can never be mistaken for it.
    ///
    /// An unrecognised `$type` — or a value that is not an object at all — is a
    /// typed `Error` rather than a silent coercion to `Success`. That is the
    /// whole reason the defect was worth fixing: the wrong answer here is
    /// indistinguishable from the right one everywhere downstream.
    let private parseEnvelope (raw: string) : Result<OpResultEnvelope, string> =
        let trimmed = raw.Trim()

        if trimmed.Length = 0 || trimmed[0] <> '{' then
            Error(sprintf "'resultEnvelope' is not an object: %s" trimmed)
        else
            let f = topLevelFields trimmed

            let get k =
                f |> Map.tryFind k |> Option.map unquote |> Option.defaultValue ""

            match f |> Map.tryFind "$type" |> Option.map unquote with
            | Some "Success" -> Ok OpResultEnvelope.Success
            | Some "Failure" -> Ok(OpResultEnvelope.Failure(get "code", get "message"))
            | Some other -> Error(sprintf "'resultEnvelope' has an unrecognised $type '%s'" other)
            | None -> Error(sprintf "'resultEnvelope' carries no '$type' discriminator: %s" trimmed)

    /// The envelope's one reading, over the op decoder's own result type: the decoded op beside
    /// the record built from `opOf` of it. `decodeRecord` and `decodeRecordKept` differ only in
    /// what the op decodes to.
    let private decodeWith<'Op, 'Msg>
        (decodeOp: string -> Result<'Op, string>)
        (opOf: 'Op -> TreeOp<'Msg>)
        (json: string)
        : Result<'Op * DagOpRecord<'Msg>, string> =
        try
            let f = topLevelFields json
            let req k = Map.tryFind k f

            if Map.containsKey "tombstoned" f || Map.containsKey "outcomeHash" f then
                // A pre-2645 envelope. Refused BY NAME: its address folded a merge outcome
                // or a pre-cut pre-image, so it cannot recompute under `Dag.nodeId`.
                Error
                    "DagWire.decodeRecord: pre-2645 envelope — 'tombstoned' / 'outcomeHash' were retired at the cut, and DAG content addresses do not carry forward (re-mint the store)"
            else

                match req "hash", req "op", req "parents", req "streamId", req "timestamp", req "actor" with
                | Some hashRaw, Some opRaw, Some parentsRaw, Some streamRaw, Some tsRaw, Some actorRaw ->
                    match Actor.tryDecode actorRaw, decodeOp opRaw with
                    | None, _ ->
                        Error(
                            sprintf
                                "DagWire.decodeRecord: malformed 'actor' — not a canonical Actor.encode object: %s"
                                actorRaw
                        )
                    | _, Error e -> Error(sprintf "DagWire.decodeRecord: op decode failed: %s" e)
                    | Some actor, Ok decoded ->
                        // An ABSENT `resultEnvelope` still defaults to `Success` — the
                        // member is optional in the sense that a hand-written envelope
                        // may omit it, and "not stated" has always meant success here.
                        // A PRESENT but unrecognised one is refused: that is a shape
                        // the writer meant something by, and guessing at it is exactly
                        // the substring-sniffing this replaced.
                        let envelopeResult =
                            match Map.tryFind "resultEnvelope" f with
                            | None -> Ok OpResultEnvelope.Success
                            | Some raw -> parseEnvelope raw

                        match envelopeResult with
                        | Error e -> Error("DagWire.decodeRecord: " + e)
                        | Ok envelope ->
                            Ok(
                                decoded,
                                { StreamId = unquote streamRaw
                                  Node =
                                    { Id = unquote hashRaw
                                      Parents = parseStringArray parentsRaw
                                      Actor = actor
                                      Op =
                                        { Op = opOf decoded
                                          PromptId = f |> Map.tryFind "promptId" |> Option.map unquote
                                          // `int64 (s: string)` is FSharp.Core's invariant-culture
                                          // parse and is Fable-supported; the explicit
                                          // `Int64.Parse(s, provider)` overload is not (Fable
                                          // errors "provider argument is ignored"), and this file
                                          // ships in the Fable-packed abstractions.
                                          Timestamp = System.DateTimeOffset.FromUnixTimeSeconds(int64 tsRaw)
                                          ResultEnvelope = envelope } } }
                            )
                | _ when (Map.containsKey "userId" f) && not (Map.containsKey "actor" f) ->
                    // A pre-1144 envelope. Refused BY NAME rather than lifted: the actor
                    // is inside the content address, so a lifted record would carry a
                    // stored `hash` that `DagOpRecord.recomputeHash` cannot reproduce —
                    // a silent verification failure downstream instead of a clear one here.
                    Error
                        "DagWire.decodeRecord: pre-1144 envelope — 'userId' was replaced by the typed 'actor', and DAG content addresses do not carry forward (docs/migrations/1144-typed-actor-dag-fold.md)"
                | _ ->
                    Error
                        "DagWire.decodeRecord: missing one of the required fields (hash/op/parents/streamId/timestamp/actor)"
        with ex ->
            Error(sprintf "DagWire.decodeRecord: %s" ex.Message)

    /// Decode a canonical DAG-record envelope. `decodeOp` is the host's op
    /// decoder for the nested `op` object (the `'Msg` shape is host-owned).
    /// Returns the reconstructed `DagOpRecord<'Msg>` or a parse error string.
    let decodeRecord<'Msg>
        (decodeOp: string -> Result<TreeOp<'Msg>, string>)
        (json: string)
        : Result<DagOpRecord<'Msg>, string> =
        decodeWith decodeOp id json |> Result.map snd

    /// `decodeRecord` with the op's kept members (§15.8, Phase 2888): `decodeOp` is the host's
    /// kept op decoder (`JsonDecode.decodeOpKept`, or `OpJsonCodec.decodeOpKept` for a host's
    /// `'Msg`), and `encodeRecordKept` writes the result back to the bytes it was read from.
    /// Refuses exactly what `decodeRecord` refuses.
    let decodeRecordKept<'Msg>
        (decodeOp: string -> Result<KeptOp<'Msg>, string>)
        (json: string)
        : Result<KeptDagOpRecord<'Msg>, string> =
        decodeWith decodeOp (fun (kept: KeptOp<'Msg>) -> kept.Op) json
        |> Result.map (fun (kept, record) ->
            { Record = record
              KeptMembers = kept.KeptMembers })
