module Fuaran.UI.OpStream.Tests.KeptOpEnvelopeTests

open Expecto
open Fuaran.Core
open Fuaran.UI.Types
open Fuaran.UI.Ops
open Fuaran.UI.Ops.Types
open Fuaran.UI.OpStream.Abstractions
open Fuaran.UI.OpStream.Dag.Abstractions
open Fuaran.UI.OpStream.TestSupport

// ============================================================================
//  Phase 2888 - the op-stream envelope codecs carry an op's own kept members.
//
//  An op that carries a member its shape does not declare keeps it in its one
//  host-only slot (`KeptOp`, WIRE_FORMAT §15.8, Phase 2880). The envelope codecs
//  read the op through an injected `TreeOp` decoder, so before this phase a
//  stream entry, a DAG record and a teleport bundle each dropped the member on
//  re-encode, and every hash, address and digest over the bytes moved with it.
//
//  Each producer below is written BY HAND - the kept member spliced into the
//  envelope, every hash and digest computed over the producer's bytes - so no
//  test compares a kept encoder with itself. Each kept path must give those
//  bytes back; the plain path beside it is pinned to drop the member, which is
//  what the kept path exists to fix.
// ============================================================================

/// The corpus's own op with a member of its own (`kept-member/` ops, `kept-op-member`).
let private plainRemove = "{\"$type\":\"RemoveNode\",\"target\":\"left\"}"
let private keptRemove = "{\"$type\":\"RemoveNode\",\"target\":\"left\",\"zzz\":1}"

let private keptInsert =
    "{\"$type\":\"InsertChild\",\"child\":{\"id\":\"c\",\"kind\":{\"$type\":\"Text\",\"text\":\"hi\"}},\"parentId\":\"dash\",\"zzz\":[1,{\"a\":true}]}"

/// A member holding `null` is dropped, as §15.8 rules.
let private nullRemove =
    "{\"$type\":\"RemoveNode\",\"target\":\"left\",\"zzz\":null}"

let private actor = Actor.Human "alice"

let private ok (what: string) (r: Result<'T, 'E>) : 'T =
    match r with
    | Ok v -> v
    | Error e -> failtestf "%s: %A" what e

/// The kept op decoder at the suite's `'Msg`: the shipped reference decode with its
/// refusal rendered, the shape the envelope decoders take.
let private decodeKept (json: string) : Result<KeptOp<TestMsg>, string> =
    OpJsonCodec.decodeOpKept (fun _ -> Some NoOp) json
    |> Result.mapError CodecError.render

let private decodePlain (json: string) : Result<TreeOp<TestMsg>, string> =
    OpJsonCodec.canonical(fun _ -> Some NoOp).DecodeOp json
    |> Result.mapError CodecError.render

let private entryOf (op: TreeOp<TestMsg>) (unix: int64) : StreamEntry<TestMsg> =
    { Op = op
      Timestamp = timestamp unix
      PromptId = Some "prompt-1"
      ResultEnvelope = OpResultEnvelope.Success }

/// A producer's envelope: the plain envelope with the op's text replaced by `opText`.
let private producerEnvelope (opText: string) (unix: int64) : string =
    let plain = entryOf (TreeOp.RemoveNode(NodeId "left")) unix
    (StreamEntry.encode plain).Replace(plainRemove, opText)

let private streamEntryTests =
    testList
        "stream entry"
        [ test "an entry whose op holds a member of its own re-encodes byte-identically on the kept path" {
              for opText in [ keptRemove; keptInsert ] do
                  let producer = producerEnvelope opText 1700000000L
                  let entry = ok "decodeKept" (StreamEntry.decodeKept decodeKept producer)
                  Expect.equal (StreamEntry.encodeKept entry) producer $"the producer's bytes ({opText})"
          }

          test "the plain path drops it, which is the loss the kept path fixes" {
              let producer = producerEnvelope keptRemove 1700000000L
              let entry = ok "decode" (StreamEntry.decode decodePlain producer)
              Expect.equal (StreamEntry.encode entry) (producerEnvelope plainRemove 1700000000L) "dropped"
          }

          test "the kept chain hash is the producer's hash over its own bytes" {
              let producer = producerEnvelope keptRemove 1700000000L
              let entry = ok "decodeKept" (StreamEntry.decodeKept decodeKept producer)

              let expected =
                  StreamEntry.hashFn HashChain.genesisPreviousHash (StreamConfig.canonical.Payload 0 actor producer)

              Expect.equal (StreamEntry.chainHashKept HashChain.genesisPreviousHash 0 actor entry) expected "hash"
          }

          test "an entry with no kept member reads and writes as the plain path does" {
              let producer = producerEnvelope plainRemove 1700000000L
              let kept = ok "decodeKept" (StreamEntry.decodeKept decodeKept producer)
              let plain = ok "decode" (StreamEntry.decode decodePlain producer)
              Expect.equal (StreamEntry.encode kept.Entry) (StreamEntry.encode plain) "the same entry"
              Expect.equal (StreamEntry.encodeKept kept) (StreamEntry.encode plain) "the same bytes"
              Expect.equal (StreamEntry.encodeKept kept) producer "the producer's bytes"
          }

          test "a member holding null is dropped" {
              let producer = producerEnvelope nullRemove 1700000000L
              let entry = ok "decodeKept" (StreamEntry.decodeKept decodeKept producer)
              Expect.equal (StreamEntry.encodeKept entry) (producerEnvelope plainRemove 1700000000L) "no zzz"
          }

          test "the kept decode refuses what the plain decode refuses" {
              let unknownVersion =
                  (producerEnvelope keptRemove 1L).Replace("{\"v\":2,", "{\"v\":9,")

              Expect.equal
                  (StreamEntry.decodeKept decodeKept unknownVersion |> Result.map ignore)
                  (StreamEntry.decode decodePlain unknownVersion |> Result.map ignore)
                  "the same refusal"
          } ]

/// A chain of producer entries: each record's hash is over the producer's own envelope bytes.
let private producerChain () : Fuaran.Core.OpRecord<KeptStreamEntry<TestMsg>> list * string list =
    let texts =
        [ producerEnvelope keptInsert 1700000000L
          producerEnvelope keptRemove 1700000060L
          producerEnvelope (nullRemove.Replace("left", "right")) 1700000120L ]

    let records, _ =
        texts
        |> List.indexed
        |> List.mapFold
            (fun prev (i, text) ->
                // A member holding null is no part of the producer's canonical bytes.
                let canonicalText = text.Replace(",\"zzz\":null", "")

                let hash =
                    StreamEntry.hashFn prev (StreamConfig.canonical.Payload i actor canonicalText)

                let record: Fuaran.Core.OpRecord<KeptStreamEntry<TestMsg>> =
                    { Seq = i
                      Actor = actor
                      Op = ok "decodeKept" (StreamEntry.decodeKept decodeKept text)
                      PrevHash = prev
                      Hash = hash }

                record, hash)
            HashChain.genesisPreviousHash

    records, texts

let private chainTests =
    testList
        "chain"
        [ test "a chain of kept entries verifies after a JSONL round trip and replays" {
              let witness = StreamEntry.coreWitnessKeptWith decodeKept
              let records, _ = producerChain ()
              let jsonl = Jsonl.write witness records
              let read = ok "Jsonl.read" (Jsonl.read witness jsonl)
              Expect.equal (Jsonl.write witness read) jsonl "the stream re-writes to its own bytes"

              let stream = OpStream.ofConfig HashChain.chainConfig StreamEntry.hashFn witness

              Expect.isNone (OpStream.firstChainBreak stream read) "the producer's chain verifies"

              let tree = ok "replay" (OpStream.replay witness (buildDashboard ()) read)
              Expect.isFalse ((canonical tree).Contains "\"id\":\"left\"") "the RemoveNode applied"
              Expect.isFalse ((canonical tree).Contains "\"id\":\"right\"") "the null-holding RemoveNode applied"
              Expect.isTrue ((canonical tree).Contains "\"id\":\"c\"") "the InsertChild applied"
          }

          test "read through the plain decoder, the same stream does not verify" {
              let kept = StreamEntry.coreWitnessKeptWith decodeKept
              let records, _ = producerChain ()
              let jsonl = Jsonl.write kept records
              let plain = StreamEntry.coreWitnessWith decodePlain
              let read = ok "Jsonl.read" (Jsonl.read plain jsonl)
              let stream = OpStream.ofConfig HashChain.chainConfig StreamEntry.hashFn plain
              Expect.isSome (OpStream.firstChainBreak stream read) "the dropped member breaks the chain"
          } ]

let private dagTests =
    testList
        "DAG entry"
        [ test "a DAG record whose op holds a member of its own re-encodes byte-identically on the kept path" {
              let record =
                  DagOpRecord.create
                      "s"
                      [ "p1" ]
                      (TreeOp.RemoveNode(NodeId "left"): TreeOp<TestMsg>)
                      (Some "prompt-1")
                      actor
                      (timestamp 1700000000L)
                      OpResultEnvelope.Success

              for opText in [ keptRemove; keptInsert ] do
                  let producer =
                      (DagWire.encodeRecord CanonicalJson.encodeOp record).Replace(plainRemove, opText)

                  let decoded = ok "decodeRecordKept" (DagWire.decodeRecordKept decodeKept producer)
                  Expect.equal (DagWire.encodeRecordKept CanonicalJson.encodeOpKept decoded) producer opText

                  let plain = ok "decodeRecord" (DagWire.decodeRecord decodePlain producer)

                  Expect.equal
                      (DagWire.encodeRecord CanonicalJson.encodeOp decoded.Record)
                      (DagWire.encodeRecord CanonicalJson.encodeOp plain)
                      "the record the plain decode reads"

                  Expect.notEqual
                      (DagWire.encodeRecord CanonicalJson.encodeOp plain)
                      producer
                      "the plain path drops the member"
          }

          test "a DAG record's null-holding member is dropped" {
              let record =
                  DagOpRecord.create
                      "s"
                      []
                      (TreeOp.RemoveNode(NodeId "left"): TreeOp<TestMsg>)
                      None
                      actor
                      (timestamp 1L)
                      OpResultEnvelope.Success

              let plainText = DagWire.encodeRecord CanonicalJson.encodeOp record
              let producer = plainText.Replace(plainRemove, nullRemove)
              let decoded = ok "decodeRecordKept" (DagWire.decodeRecordKept decodeKept producer)
              Expect.equal (DagWire.encodeRecordKept CanonicalJson.encodeOpKept decoded) plainText "no zzz"
          } ]

/// A producer's teleport string: the plain bundle's envelope with `history` replaced by
/// `opTexts`, re-digested over the producer's own fields and re-packed.
let private producerTeleport (tree: Node<TestMsg>) (opTexts: string list) : string =
    let plain =
        ok
            "encode"
            (Teleport.encode
                { TeleportBundle.ofTree tree with
                    ChainHead = Some(String.replicate 64 "a") })

    let fields =
        match
            plain.Substring(Teleport.FormatPrefix.Length)
            |> Base64Url.decode
            |> ok "base64url"
            |> Deflate.inflate TeleportLimits.defaults.MaxDecodedBytes
            |> ok "inflate"
            |> Utf8.decode
            |> ok "utf8"
            |> Json.parse
        with
        | Ok(JObj f) -> f
        | other -> failtestf "not an envelope: %A" other

    let core =
        ("history", JArr(opTexts |> List.map (Json.parse >> ok "op")))
        :: (fields |> List.filter (fun (k, _) -> k <> "digest"))
        |> List.sortBy fst

    let digest =
        Hash.sha256Hex ("fuaran-teleport:v1|" + Canonical.write Rendering.CrossHost (JObj core))

    Teleport.FormatPrefix
    + Base64Url.encode (
        Deflate.compress (Utf8.encode (Canonical.write Rendering.CrossHost (JObj(("digest", JStr digest) :: core))))
    )

let private teleportTests =
    testList
        "teleport envelope"
        [ test "a bundle whose history op holds a member of its own re-encodes byte-identically on the kept path" {
              let tree = buildDashboard ()
              let producer = producerTeleport tree [ keptRemove; keptInsert ]
              let d = ok "decodeKept" (Teleport.decodeKept producer)

              Expect.equal
                  (d.KeptHistory |> List.map (fun k -> CanonicalJson.encodeOp k.Op))
                  (d.Decoded.History |> List.map CanonicalJson.encodeOp)
                  "the plain view"

              let again =
                  Teleport.encodeKept
                      d.KeptHistory
                      { Tree = d.Decoded.Tree
                        State = d.Decoded.State
                        History = []
                        ChainHead = d.Decoded.ChainHead }

              Expect.equal (ok "encodeKept" again) producer "the producer's string, so its digest"

              let plain = ok "decode" (Teleport.decode producer)

              let dropped =
                  Teleport.encode
                      { Tree = plain.Tree
                        State = plain.State
                        History = plain.History
                        ChainHead = plain.ChainHead }

              Expect.notEqual (ok "encode" dropped) producer "the plain path drops the member"
          }

          // A teleport envelope is read by the wire JVal parser, which has no null, so a
          // null-holding member never reaches the history decoder: the whole bundle is refused.
          test "the kept decode refuses what the plain decode refuses" {
              let tree = buildDashboard ()

              for bad in [ producerTeleport tree [ keptRemove ] + "A"; "FT1.not-a-bundle" ] do
                  Expect.equal
                      (Teleport.decodeKept bad |> Result.map ignore)
                      (Teleport.decode bad |> Result.map ignore)
                      "the same refusal"
          } ]

[<Tests>]
let tests =
    testList "KeptOpEnvelope (Phase 2888)" [ streamEntryTests; chainTests; dagTests; teleportTests ]
