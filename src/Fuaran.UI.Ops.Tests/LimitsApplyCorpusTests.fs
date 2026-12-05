module Fuaran.UI.Tests.LimitsApplyCorpus

// ============================================================================
//  Certifies this host against the shared `apply/limits-apply.json` family
//  (Phase 2141): every op that can grow a tree is checked on its result, and
//  one that takes the tree past WireLimits is refused with `LimitExceeded`;
//  and against `apply/duplicate-ids-apply.json` (Phase 2172): an op that
//  leaves an id it installed held twice is refused with `DuplicateNodeId`;
//  and against `apply/style-normalise-apply.json` (Phase 2313): a style result
//  equal to the default record is stored as the absent slot, so the applied
//  tree encodes with no `style` member; and against `apply/update-prop-apply.json`
//  (Phase 1925): an `UpdateProp` value is read by the field's own decode rule,
//  bound and declared default included; and against `apply/slot-reach-apply.json`
//  (Phase 2942): `ReplaceBinding` reaches every binding-typed field of a kind and
//  refuses any other name with `SlotNotFound`; and against
//  `apply/replace-binding-value-apply.json` (Phase 2943): a `ReplaceBinding`'s `Static`
//  value the slot cannot read is refused with `KindMismatch`, one it can read is
//  written as the typed value it reads (Phase 2955), and an unreadable default is
//  carried; and against `apply/update-prop-reach-apply.json` (Phase 2965):
//  a top-level `UpdateProp` reaches every declared member but a closure-typed one and
//  one that holds a node, and refuses with the code each refusing vector names. A
//  vector that pins `expected.tree` also requires the applied tree to re-encode to
//  exactly those bytes.
//
//  `corpus-producers.json` may name, per family, the vectors this host does not pass
//  yet (WIRE_FORMAT 27.8.1, `proposed`): those are skipped by id and named on the
//  console, and the rest run. A named id the family does not have is a failure.
//
//  Each vector's tree and op are decoded by this host's own wire decoder and
//  applied. An absent corpus is a FAILURE, not a skip: a suite that certified
//  against nothing would read green.
// ============================================================================

open System.IO
open System.Text.Json
open Expecto
open Fuaran.UI
open Fuaran.UI.Ops
open Fuaran.UI.Ops.Types
open Fuaran.UI.OpStream.Abstractions

/// A JSON string member, refusing a null rather than carrying one.
let private str (e: JsonElement) : string =
    match e.GetString() with
    | null -> failwith "expected a JSON string"
    | s -> s

type private Vector =
    { Id: string
      Tree: string
      Op: string
      Verdict: string
      Code: string option
      ExpectedTree: string option }

/// The ids of `familyId`'s vectors `corpus-producers.json` names as not yet passed by this host.
let private proposedHere (root: string) (familyId: string) : Set<string> =
    let producers =
        JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "corpus-producers.json")))

    match producers.RootElement.GetProperty("families").TryGetProperty("apply/" + familyId) with
    | true, record ->
        match record.TryGetProperty("proposed") with
        | true, proposed ->
            match proposed.TryGetProperty("fuaran-dotnet") with
            | true, ids -> ids.EnumerateArray() |> Seq.map str |> Set.ofSeq
            | _ -> Set.empty
        | _ -> Set.empty
    | _ -> Set.empty

let private loadVectors (familyId: string) : Vector list =
    let root = Fuaran.Tests.CorpusRoot.find ()

    let manifest =
        JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "apply", "manifest.json")))

    let declared =
        manifest.RootElement.GetProperty("families").EnumerateArray()
        |> Seq.find (fun f -> str (f.GetProperty("id")) = familyId)

    let file = str (declared.GetProperty("file"))
    let count = declared.GetProperty("vectors").GetInt32()
    let doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "apply", file)))

    let vectors =
        doc.RootElement.GetProperty("vectors").EnumerateArray()
        |> Seq.map (fun v ->
            let input = v.GetProperty("input")
            let expected = v.GetProperty("expected")

            { Id = str (v.GetProperty("id"))
              Tree = str (input.GetProperty("tree"))
              Op = str (input.GetProperty("op"))
              Verdict = str (expected.GetProperty("verdict"))
              Code =
                match expected.TryGetProperty("code") with
                | true, c -> Some(str c)
                | _ -> None
              ExpectedTree =
                match expected.TryGetProperty("tree") with
                | true, t -> Some(str t)
                | _ -> None })
        |> List.ofSeq

    Expect.equal (List.length vectors) count "the manifest's vector count matches the family file"
    let skipped = proposedHere root familyId
    let unknown = skipped - (vectors |> List.map _.Id |> Set.ofList)

    if not unknown.IsEmpty then
        failtestf "corpus-producers.json names vectors %s has not got: %A" familyId (Set.toList unknown)

    if not skipped.IsEmpty then
        printfn
            "%s: %d vector(s) proposed for this host, skipped: %s"
            familyId
            skipped.Count
            (String.concat ", " skipped)

    vectors |> List.filter (fun v -> not (skipped.Contains v.Id))

/// Every vector of `familyId` holds on this host. Every vector is run, and the failures are
/// reported together.
let private certify (familyId: string) =
    let failure (v: Vector) : string option =
        match JsonDecode.decodeNodeObj v.Tree, JsonDecode.decodeOp v.Op with
        | Error e, _ -> Some(sprintf "%s: the tree did not decode: %A" v.Id e)
        | _, Error e -> Some(sprintf "%s: the op did not decode: %A" v.Id e)
        | Ok tree, Ok op ->
            match v.Verdict, Apply.apply op tree with
            | "accept", Ok applied ->
                match v.ExpectedTree with
                | Some bytes when CanonicalJson.encodeNode applied <> bytes ->
                    Some(
                        sprintf "%s: the applied tree's canonical bytes are %s" v.Id (CanonicalJson.encodeNode applied)
                    )
                | _ -> None
            | "accept", Error err -> Some(sprintf "%s: expected accept, refused with %A" v.Id err.Code)
            | "reject", Error err when v.Code.IsNone || Some(ApplyErrorCode.name err.Code) = v.Code -> None
            | "reject", Error err -> Some(sprintf "%s: refused with %A, expected %A" v.Id err.Code v.Code)
            | "reject", Ok _ -> Some(sprintf "%s: expected a %A refusal, the op applied" v.Id v.Code)
            | other, _ -> Some(sprintf "%s: unknown verdict %s" v.Id other)

    match loadVectors familyId |> List.choose failure with
    | [] -> ()
    | failures ->
        failtestf "%d vector(s) of %s fail on this host:\n%s" failures.Length familyId (String.concat "\n" failures)

[<Tests>]
let tests =
    testList
        "Fuaran.UI.Ops apply/ corpus families"
        [ test "every limitsApply vector holds on this host" { certify "limitsApply" }
          test "every duplicateIdsApply vector holds on this host" { certify "duplicateIdsApply" }
          test "every styleNormaliseApply vector holds on this host" { certify "styleNormaliseApply" }
          test "every updatePropApply vector holds on this host" { certify "updatePropApply" }
          test "every slotReachApply vector holds on this host" { certify "slotReachApply" }
          test "every replaceBindingValueApply vector holds on this host" { certify "replaceBindingValueApply" }
          test "every updatePropReachApply vector holds on this host" { certify "updatePropReachApply" } ]
