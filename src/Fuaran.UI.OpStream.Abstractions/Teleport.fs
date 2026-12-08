namespace Fuaran.UI.OpStream.Abstractions

open Fuaran.Core
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Ops.Types

// ============================================================================
//  Teleport state bundle — the whole live application as a string (Phase 437).
//
//  A teleport bundle serialises a running Fuaran app — the tree, its
//  `Binding.State` values, an optional bounded op-history window, and the
//  op-chain head hash — into one canonically-encoded, deflate-compressed,
//  base64url string small enough to ride a URL fragment or a QR code, and
//  resume exactly where it was on any device. It extends the Phase 109
//  tree-only permalink (untouched — this is a new, additive artefact) with
//  state + integrity, on the Phase 177 posture that Fuaran interactivity is
//  serialisable data, not closures.
//
//  Format (`FT1.` + base64url(deflate(canonical JSON envelope))):
//
//    { "bundle":   "teleport@1",
//      "chainHead": "<64-hex op-chain head>",     // optional
//      "digest":    "<64-hex integrity digest>",  // required
//      "history":  [ <TreeOp>, … ],               // optional bounded window
//      "state":    { "<key>": <JVal>, … },        // optional
//      "tree":     <Node> }
//
//  The inner form follows WIRE_FORMAT.md §2 (Ordinal-sorted keys, canonical
//  floats, omit-when-empty); `tree` / `history` items are the standard
//  canonical Node / TreeOp wire forms. `digest` is SHA-256 over the canonical
//  envelope *without* the digest field, so any change — including a rewritten
//  `chainHead` — fails verification as a typed error, PROVIDED the digest was
//  not recomputed with it. It is an unkeyed digest, so it catches corruption in
//  transit, not a sender who assembles a bundle it prefers (CRYPTO.md). Both
//  encode and decode
//  assemble the digest preimage through the same `Fuaran.Core.Canonical.write Fuaran.Core.Rendering.CrossHost`
//  path, so verification cannot drift from production.
//
//  FGP 3 — closures cannot exist on the wire. The bundle rides the standard
//  codec: closure-bearing slots encode as the `"<closure>"` sentinel and
//  decode to inert placeholders; only wire-survivable actions (`SetState` /
//  `Notify` / `Navigate` / `AiTool` / `Chain` / `CommitLocal` /
//  `WriteToClipboard` / `Print` / `Invoke`, + declarative `Call … into`) are live after
//  resume, and every dispatch runs through the host's standard `CanDispatch`
//  gate (Phase 119 / 159) exactly as any decoded tree does. Decode also runs
//  `PreEmitValidate` and refuses a tree whose node identity is broken
//  (duplicate / empty NodeId) — state re-seat is keyed on stable identity.
//
//  Cross-pipeline determinism (FGP 4 discipline): every stage — canonical
//  JSON, SHA-256 (`Fuaran.Core.Hash`), deflate + base64url
//  (`Compression.fs`, beside this file) — is the same pure F# on the .NET and Fable
//  pipelines, so the same bundle produces the same string everywhere.
// ============================================================================

/// A teleportable application snapshot: the live tree, the `Binding.State`
/// value map (wire-representable `JVal` values), an optional bounded
/// op-history window, and the op-chain head hash at bundle time.
type TeleportBundle<'Msg> =
    { Tree: Node<'Msg>
      State: Map<string, JVal>
      History: TreeOp<'Msg> list
      ChainHead: string option }

module TeleportBundle =
    /// A bundle carrying only the tree (no state, history, or chain binding).
    let ofTree (tree: Node<'Msg>) : TeleportBundle<'Msg> =
        { Tree = tree
          State = Map.empty
          History = []
          ChainHead = None }

/// Size ceilings the teleport surfaces are budgeted against, in encoded
/// characters (the encoded string is pure ASCII, so chars = bytes).
module TeleportBudget =

    /// QR byte-mode capacity at version 40, error-correction level L — the
    /// hard ceiling for a single QR code.
    [<Literal>]
    let QrMaxBytes = 2953

    /// Comfortable scan density (≈ version 25-L). Above this a QR code
    /// scans poorly on mid-range cameras; prefer truncating history first.
    [<Literal>]
    let QrComfortableBytes = 1273

    /// Practical URL-fragment budget. Browsers accept far more, but shared-
    /// link surfaces (chat apps, mail clients, server logs) get hostile to
    /// URLs beyond a few KB.
    [<Literal>]
    let UrlFragmentBytes = 8000

/// Decode-side resource limits for untrusted input.
type TeleportLimits =
    {
        /// Reject the encoded string before any decompression work.
        MaxEncodedChars: int
        /// Cap the inflated envelope size (the deflate-bomb guard).
        MaxDecodedBytes: int
    }

module TeleportLimits =
    /// Defaults sized generously above every legitimate budget: 64 K encoded
    /// chars (8× the URL budget), 1 MB decoded envelope.
    let defaults: TeleportLimits =
        { MaxEncodedChars = 65536
          MaxDecodedBytes = 1048576 }

/// A typed teleport decode/encode failure — the standard recoverable-envelope
/// discipline (mirrors `DecodeError` / the dispatch-gate refusal shape;
/// never a throw).
[<RequireQualifiedAccess>]
type TeleportError =
    /// The input (or requested output) exceeds a size limit/budget.
    | Oversize of limit: int * message: string
    /// Not a teleport bundle: bad prefix, bad base64url, malformed deflate
    /// stream, or invalid UTF-8.
    | InvalidFormat of message: string
    /// The inflated payload is not valid JSON.
    | InvalidJson of message: string
    /// The envelope object is structurally wrong (missing/mistyped field).
    | InvalidEnvelope of path: string * message: string
    /// The envelope's `bundle` version is not one this decoder supports.
    | UnsupportedVersion of found: string
    /// The carried digest does not match the recomputed one — the bundle
    /// (chain head included) was tampered with or corrupted in transit.
    | DigestMismatch of recomputed: string * carried: string
    /// The `tree` payload failed the standard wire decode.
    | TreeDecode of Fuaran.UI.Ops.JsonDecode.DecodeError
    /// A `history` op failed the standard wire decode.
    | HistoryDecode of index: int * Fuaran.UI.Ops.JsonDecode.DecodeError
    /// The decoded tree fails pre-emit validation on node identity
    /// (duplicate / empty NodeId) — state re-seat would be ambiguous.
    | TreeInvalid of defects: PreEmitValidate.PreEmitDefect list

/// The decoded, validated bundle. `Tree` / `History` are the storage-erased
/// wire shapes (`Node<obj>` / `TreeOp<obj>`, closures inert by design);
/// `Defects` carries any non-fatal `PreEmitValidate` findings.
type DecodedTeleport =
    { Tree: Node<obj>
      State: Map<string, JVal>
      History: TreeOp<obj> list
      ChainHead: string option
      Digest: string
      Defects: PreEmitValidate.PreEmitDefect list }

/// A decoded bundle whose history window keeps each op's own undeclared members (WIRE_FORMAT
/// §15.8, Phase 2888): `Decoded` exactly as `Teleport.decodeWith` returns it, and `KeptHistory`
/// its `History` with each op's slot, in the same order. `Teleport.encodeKept` writes the
/// window back to the bytes it was read from, so a re-teleported bundle keeps its digest.
type DecodedKeptTeleport =
    { Decoded: DecodedTeleport
      KeptHistory: KeptOp<obj> list }

module Teleport =

    module JsonDecode = Fuaran.UI.Ops.JsonDecode

    /// The self-identifying string-format tag (Fuaran Teleport, format 1:
    /// deflate + base64url). A future compression or framing change mints
    /// `FT2.`; the envelope's own `bundle` field versions the JSON shape.
    [<Literal>]
    let FormatPrefix = "FT1."

    /// The envelope version this codec produces and accepts.
    [<Literal>]
    let Version = "teleport@1"

    [<Literal>]
    let private DigestPreimageTag = "fuaran-teleport:v1|"

    // ── State conversion helpers ────────────────────────────────────────────

    /// Best-effort `StateStore` snapshot → wire state map. Follows the
    /// WIRE_FORMAT §2 rule-11 posture: the recognised primitives (string /
    /// bool / int / float, plus values already `JVal`-shaped — the decoded-
    /// path `SetState` payload) capture; anything else is host-typed content
    /// the wire cannot decompose and is dropped from the bundle.
    let captureState (snapshot: Map<string, obj>) : Map<string, JVal> =
        snapshot
        |> Map.toList
        |> List.choose (fun (k, v) ->
            match v with
            | :? JVal as jv -> Some(k, jv)
            | :? string as s -> Some(k, JStr s)
            | :? bool as b -> Some(k, JBool b)
            | :? int as i -> Some(k, JInt i)
            | :? float as f -> Some(k, JFloat f)
            | _ -> None)
        |> Map.ofList

    /// Decoded state map → the `obj` values a host seats back into its state
    /// store, via the substrate's standard structural lowering
    /// (`JValObj.toObj`: numbers as `float`, arrays as `obj list`, objects as
    /// `Map<string, obj>` — the same shapes the wire decoder's obj path and
    /// the server-driven bounded state store consume).
    let stateValues (state: Map<string, JVal>) : Map<string, obj> =
        state |> Map.map (fun _ v -> JValObj.toObj v)

    // ── Encode ──────────────────────────────────────────────────────────────

    let private reparse (context: string) (canonicalJson: string) : Result<JVal, TeleportError> =
        match Json.parse canonicalJson with
        | Ok v -> Ok v
        | Error e -> Error(TeleportError.InvalidFormat(context + " is not wire-representable: " + e))

    let private historyJVals (encodeOp: 'Op -> string) (ops: 'Op list) : Result<JVal list, TeleportError> =
        let rec go acc i rest =
            match rest with
            | [] -> Ok(List.rev acc)
            | op :: tail ->
                match reparse (sprintf "history[%d]" i) (encodeOp op) with
                | Ok jv -> go (jv :: acc) (i + 1) tail
                | Error e -> Error e

        go [] 0 ops

    let private digestOf (coreFields: (string * JVal) list) : string =
        Fuaran.Core.Hash.sha256Hex (DigestPreimageTag + Canonical.write Rendering.CrossHost (JObj coreFields))

    /// `encode` over a `history` window of any op type: `encode` and `encodeKept` differ only in
    /// what a history op is and how it is written.
    let private encodeWith
        (encodeOp: 'Op -> string)
        (history: 'Op list)
        (bundle: TeleportBundle<'Msg>)
        : Result<string, TeleportError> =
        reparse "tree" (CanonicalJson.encodeNode bundle.Tree)
        |> Result.bind (fun treeJv ->
            historyJVals encodeOp history
            |> Result.map (fun historyJv ->
                let coreFields =
                    [ yield "bundle", JStr Version

                      match bundle.ChainHead with
                      | Some head -> yield "chainHead", JStr head
                      | None -> ()

                      if not historyJv.IsEmpty then
                          yield "history", JArr historyJv

                      if not (Map.isEmpty bundle.State) then
                          yield "state", JObj(Map.toList bundle.State)

                      yield "tree", treeJv ]

                let envelope =
                    Canonical.write Rendering.CrossHost (JObj(("digest", JStr(digestOf coreFields)) :: coreFields))

                FormatPrefix + Base64Url.encode (Deflate.compress (Utf8.encode envelope))))

    /// Encode `bundle` as a teleport string: canonical envelope → deflate →
    /// base64url, prefixed `FT1.`. Deterministic — the same bundle produces
    /// the same string on every host and pipeline. Fails only when a payload
    /// is not wire-representable (e.g. an integer beyond the wire's int53
    /// range — the same boundary the canonical parser enforces).
    let encode (bundle: TeleportBundle<'Msg>) : Result<string, TeleportError> =
        encodeWith CanonicalJson.encodeOp bundle.History bundle

    /// `encode` with `history` as the window in place of `bundle.History`, each op written with
    /// its kept members (`CanonicalJson.encodeOpKept`, §15.8, Phase 2888): a bundle
    /// `decodeKeptWith` read re-encodes to its producer's string, and so to its digest. With
    /// every slot empty it writes `encode`'s string.
    let encodeKept (history: KeptOp<'Msg> list) (bundle: TeleportBundle<'Msg>) : Result<string, TeleportError> =
        encodeWith CanonicalJson.encodeOpKept history bundle

    /// `encode` under a size budget (encoded characters — see
    /// `TeleportBudget`). Over budget is a typed `Oversize` naming the
    /// overshoot, with the standard remedy: shrink or drop the `history`
    /// window first, then prune `state` keys the tree no longer reads.
    let encodeWithin (budgetChars: int) (bundle: TeleportBundle<'Msg>) : Result<string, TeleportError> =
        encode bundle
        |> Result.bind (fun s ->
            if s.Length > budgetChars then
                Error(
                    TeleportError.Oversize(
                        budgetChars,
                        sprintf
                            "encoded bundle is %d chars, %d over the %d budget — truncate the history window first, then prune unread state keys"
                            s.Length
                            (s.Length - budgetChars)
                            budgetChars
                    )
                )
            else
                Ok s)

    // ── Decode ──────────────────────────────────────────────────────────────

    let private fieldOpt (name: string) (fields: (string * JVal) list) : JVal option =
        fields |> List.tryPick (fun (k, v) -> if k = name then Some v else None)

    let private requireStr (name: string) (fields: (string * JVal) list) : Result<string, TeleportError> =
        match fieldOpt name fields with
        | Some(JStr s) -> Ok s
        | Some _ -> Error(TeleportError.InvalidEnvelope("$." + name, "expected a string"))
        | None -> Error(TeleportError.InvalidEnvelope("$." + name, "missing required field"))

    let private decodeHistory
        (decodeOp: JVal -> Result<'Op, JsonDecode.DecodeError>)
        (items: JVal list)
        : Result<'Op list, TeleportError> =
        let rec go acc i rest =
            match rest with
            | [] -> Ok(List.rev acc)
            | jv :: tail ->
                match decodeOp jv with
                | Ok op -> go (op :: acc) (i + 1) tail
                | Error e -> Error(TeleportError.HistoryDecode(i, e))

        go [] 0 items

    let private identityBroken (defect: PreEmitValidate.PreEmitDefect) : bool =
        match defect with
        | PreEmitValidate.PreEmitDefect.DuplicateNodeId _
        | PreEmitValidate.PreEmitDefect.EmptyNodeId -> true
        | _ -> false

    /// The bundle's one reading, over the history op decoder's own result type: the decoded
    /// window beside the `DecodedTeleport` whose `History` is `opOf` of it. `decodeWith` and
    /// `decodeKeptWith` differ only in what a history op decodes to.
    let private decodeCore
        (decodeOp: JVal -> Result<'Op, JsonDecode.DecodeError>)
        (opOf: 'Op -> TreeOp<obj>)
        (limits: TeleportLimits)
        (encoded: string)
        : Result<'Op list * DecodedTeleport, TeleportError> =
        if encoded.Length > limits.MaxEncodedChars then
            Error(
                TeleportError.Oversize(
                    limits.MaxEncodedChars,
                    sprintf "encoded input is %d chars (limit %d)" encoded.Length limits.MaxEncodedChars
                )
            )
        elif not (encoded.StartsWith(FormatPrefix, System.StringComparison.Ordinal)) then
            Error(TeleportError.InvalidFormat "not a Fuaran teleport bundle (missing 'FT1.' prefix)")
        else
            let payload = encoded.Substring FormatPrefix.Length

            Base64Url.decode payload
            |> Result.mapError TeleportError.InvalidFormat
            |> Result.bind (fun compressed ->
                Deflate.inflate limits.MaxDecodedBytes compressed
                |> Result.mapError (function
                    | Deflate.InflateError.OutputLimit limit ->
                        TeleportError.Oversize(limit, sprintf "decoded envelope exceeds %d bytes" limit)
                    | Deflate.InflateError.Malformed m -> TeleportError.InvalidFormat("malformed deflate stream: " + m)))
            |> Result.bind (Utf8.decode >> Result.mapError TeleportError.InvalidFormat)
            |> Result.bind (Json.parse >> Result.mapError TeleportError.InvalidJson)
            |> Result.bind (fun envelope ->
                match envelope with
                | JObj fields ->
                    requireStr "bundle" fields
                    |> Result.bind (fun version ->
                        if version <> Version then
                            Error(TeleportError.UnsupportedVersion version)
                        else
                            requireStr "digest" fields)
                    |> Result.bind (fun carried ->
                        let coreFields = fields |> List.filter (fun (k, _) -> k <> "digest")
                        let recomputed = digestOf coreFields

                        if recomputed <> carried then
                            Error(TeleportError.DigestMismatch(recomputed, carried))
                        else
                            let chainHead =
                                match fieldOpt "chainHead" fields with
                                | Some(JStr h) -> Some h
                                | _ -> None

                            let state =
                                match fieldOpt "state" fields with
                                | Some(JObj kvs) -> Map.ofList kvs
                                | _ -> Map.empty

                            let historyItems =
                                match fieldOpt "history" fields with
                                | Some(JArr items) -> items
                                | _ -> []

                            match fieldOpt "tree" fields with
                            | None -> Error(TeleportError.InvalidEnvelope("$.tree", "missing required field"))
                            | Some treeJv ->
                                match JsonDecode.decodeNodeJVal treeJv with
                                | Error e -> Error(TeleportError.TreeDecode e)
                                | Ok wire ->
                                    decodeHistory decodeOp historyItems
                                    |> Result.bind (fun history ->
                                        let tree = WireTree.reify wire

                                        let defects =
                                            match PreEmitValidate.validate tree with
                                            | Ok() -> []
                                            | Error ds -> ds

                                        if defects |> List.exists identityBroken then
                                            Error(TeleportError.TreeInvalid defects)
                                        else
                                            Ok(
                                                history,
                                                { Tree = tree
                                                  State = state
                                                  History = List.map opOf history
                                                  ChainHead = chainHead
                                                  Digest = carried
                                                  Defects = defects }
                                            )))
                | _ -> Error(TeleportError.InvalidEnvelope("$", "expected a JSON object envelope")))

    /// Decode, integrity-verify, and validate a teleport string produced by
    /// `encode`. The pipeline: size gate → base64url → bounded inflate →
    /// UTF-8 → JSON parse → envelope shape + version → digest verification
    /// (any tamper, chain head included, is `DigestMismatch`) → standard wire
    /// decode of tree + history → `PreEmitValidate` (identity defects refuse;
    /// the rest surface as `Defects`). The decoded tree's closures are inert
    /// placeholders by construction (FGP 3); dispatch of the surviving
    /// wire-survivable actions goes through the host's standard
    /// `CanDispatch` gate exactly as for any decoded tree.
    ///
    /// The `FT1.` format-prefix test is ORDINAL (Phase 1525). It is a wire-tag
    /// comparison, not a human-text one: the prefix is the four bytes the
    /// encoder emitted, and the culture-sensitive default overload can answer
    /// differently on a machine whose culture collates them differently — so a
    /// bundle that decodes here would be refused as "not a teleport bundle"
    /// there, or a non-bundle would get past the tag check into the base64url
    /// decoder. The `Substring` below then slices at that same fixed byte count,
    /// so agreement between the test and the slice is the property at stake.
    let decodeWith (limits: TeleportLimits) (encoded: string) : Result<DecodedTeleport, TeleportError> =
        decodeCore JsonDecode.decodeOpJVal id limits encoded |> Result.map snd

    /// `decodeWith`, keeping each history op's own undeclared members (§15.8, Phase 2888): the
    /// window is read with `JsonDecode.decodeOpKept` over the op's canonical text, so
    /// `encodeKept` writes it back to the producer's bytes. Refuses exactly what `decodeWith`
    /// refuses; the digest is verified over the bytes received, before any op is decoded.
    let decodeKeptWith (limits: TeleportLimits) (encoded: string) : Result<DecodedKeptTeleport, TeleportError> =
        decodeCore
            (fun jv -> JsonDecode.decodeOpKept (Canonical.write Rendering.CrossHost jv))
            (fun (kept: KeptOp<obj>) -> kept.Op)
            limits
            encoded
        |> Result.map (fun (history, decoded) ->
            { Decoded = decoded
              KeptHistory = history })

    /// `decodeWith` under `TeleportLimits.defaults`.
    let decode (encoded: string) : Result<DecodedTeleport, TeleportError> =
        decodeWith TeleportLimits.defaults encoded

    /// `decodeKeptWith` under `TeleportLimits.defaults`.
    let decodeKept (encoded: string) : Result<DecodedKeptTeleport, TeleportError> =
        decodeKeptWith TeleportLimits.defaults encoded
