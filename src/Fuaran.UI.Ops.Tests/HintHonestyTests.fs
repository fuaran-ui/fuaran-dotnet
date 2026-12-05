module Fuaran.UI.Tests.HintHonesty

// ============================================================================
//  The standing guard: every field the UpdateProp hint advertises must be
//  reachable by some op.
//
//  WHY THIS EXISTS. `Introspect.availableFields` is documented as the UpdateProp
//  surface and is what the §4d error hint shows an author after a refused edit.
//  When it names a field no op can reach, the author believes it, retries the
//  path, and reads the second refusal as a fault in their own emission. Two
//  independent model families did exactly that against `Button.Label` — the hint
//  said `Label` was available and the whole `NodeKind.Input` family returned
//  `NotSupportedYet` for every path.
//
//  WHY IT IS A GUARD AND NOT A ONE-OFF FIX. The gap propagated by citation. Each
//  newly-added kind quoted the previous omission as precedent — the source
//  comments said so in as many words — and the chain traced back to `Sparkline`,
//  whose omission was CORRECT (its only field is a Binding slot). A valid
//  special case became a general licence and ran for roughly 250 phase numbers,
//  because every individual instance looked reasonable beside the one before it.
//  A checklist would have been quoted the same way. This test cannot be quoted:
//  it re-derives each answer from the tree.
//
//  THE THREE ROUTES. A name may appear in `availableFields` only if:
//    1. `UpdateProp` sets it (`Ok`, or `TypeMismatch` on our deliberately
//       ill-typed probe value — both prove the path resolves);
//    2. it is a `Binding` slot, so `ReplaceBinding` sets it, and it therefore
//       also appears in `availableBindingSlots`;
//    3. it is reached structurally — the literal `Children` (InsertChild /
//       RemoveNode / MoveNode / ReorderChildren), or a prefix of an
//       `availableNestedPaths` entry (`Columns` ⇒ `Columns[i].Label`).
//  Anything else is advertised and unreachable, and fails.
//
//  SAMPLES COME FROM THE CANONICAL CORPUS, not from hand-written fixtures, so
//  the guard inherits the corpus's own completeness guarantee: WIRE_FORMAT.md
//  §11's forward-coupling rule already requires a fixture for every new
//  NodeKind. A kind cannot be added to the language without arriving here.
// ============================================================================

open System.IO
open Expecto
open Fuaran.UI.Types
open Fuaran.UI.Ops
open Fuaran.UI.Ops.Types

/// The corpus's `nodes/` family, via the ONE corpus-root resolver (Phase 1647).
/// The root and the family are separate statements: a root that is present but
/// carries no `nodes/` is a corpus defect, not an absent checkout, so the
/// family's own existence check stays here.
let private corpusNodesDir () : string option =
    Fuaran.Tests.CorpusRoot.tryFind ()
    |> Option.map (fun root -> Path.Combine(root, "nodes"))
    |> Option.filter Directory.Exists

/// Every node of every decodable corpus fixture, grouped by kind name. One
/// sample per kind is enough — `availableFields` dispatches on the kind, and for
/// `Box` it also dispatches on the layout mode, so all encountered variants are
/// kept and each is checked.
let private samplesByKind () : (string * Node<obj> * Node<obj>) list =
    match corpusNodesDir () with
    | None -> []
    | Some dir ->
        Directory.GetFiles(dir, "*.json")
        |> Array.toList
        |> List.collect (fun path ->
            match JsonDecode.decodeNodeObj (File.ReadAllText path) with
            // A fixture that does not decode is a real problem, but it is the
            // decoder suite's problem, not this one's. Skipped, and the
            // non-vacuity test below catches a wholesale failure.
            | Error _ -> []
            | Ok root ->
                Introspect.allNodeIds root
                |> List.choose (fun id -> Introspect.findNode id root)
                // Carry the root so the probe can be applied in situ.
                |> List.map (fun node -> Introspect.kindName node.Kind, node, root))
        |> List.distinctBy (fun (kindName, node, _) ->
            // Keep one sample per (kind, advertised-field-set): Box's surface
            // varies by layout mode, so a single Box sample would under-test it.
            kindName, Introspect.availableFields node.Kind)

let private nn (value: 'T) : obj = box value |> Unchecked.nonNull

/// Is `field` reachable by any of the three declared routes?
let private routeFor (root: Node<obj>) (node: Node<obj>) (field: string) : Result<string, string> =
    let bindingSlots = Introspect.availableBindingSlots node.Kind
    let nestedPaths = Introspect.availableNestedPaths node.Kind

    let op = TreeOp.UpdateProp(NodeId node.Id, field, PropValue.Native(nn "probe"))

    match Apply.apply op root with
    | Ok _ -> Ok "UpdateProp"
    | Error err ->
        match err.Code with
        // The path resolved; only the probe value was the wrong shape.
        | ApplyErrorCode.KindMismatch -> Ok "UpdateProp (type-checked)"
        | _ when List.contains field bindingSlots -> Ok "ReplaceBinding"
        | _ when field = "Children" -> Ok "structural ops"
        | _ when nestedPaths |> List.exists (fun p -> p.StartsWith(field + "[")) -> Ok "nested path"
        | code -> Error $"{code}: {err.Message}"

[<Tests>]
let hintHonestyTests =
    testList
        "UpdateProp hint honesty"
        [ test "the corpus is actually being read (guard against a vacuous pass)" {
              // Without this, a wrong corpus path turns every assertion below
              // into a loop over zero items, and the suite goes green whilst
              // testing nothing at all.
              let samples = samplesByKind ()

              Expect.isSome (corpusNodesDir ()) "wire-format-fixtures/nodes must be locatable from the test assembly"

              Expect.isGreaterThan
                  (List.length samples)
                  20
                  "expected samples from the corpus covering at least 20 distinct kind surfaces"
          }

          test "every advertised field is reachable by a declared route" {
              let failures =
                  samplesByKind ()
                  |> List.collect (fun (kindName, node, root) ->
                      Introspect.availableFields node.Kind
                      |> List.choose (fun field ->
                          match routeFor root node field with
                          | Ok _ -> None
                          | Error reason -> Some $"  {kindName}.{field} — advertised but unreachable ({reason})"))
                  |> List.distinct

              if not failures.IsEmpty then
                  let detail = String.concat "\n" failures

                  failtestf
                      "availableFields advertises %d field(s) no op can reach.\n\
                       Either wire the field, or remove it from the UpdateProp surface — an\n\
                       unreachable entry sends the author into a retry loop against a hint\n\
                       that cannot be satisfied:\n%s"
                      (List.length failures)
                      detail
          }

          test "every declared binding slot is a real slot" {
              // The mirror obligation. `availableBindingSlots` is the second
              // route the test above trusts, so an entry there that
              // `ReplaceBinding` refuses would launder an unreachable field
              // into a pass.
              let failures =
                  samplesByKind ()
                  |> List.collect (fun (kindName, node, root) ->
                      Introspect.availableBindingSlots node.Kind
                      |> List.choose (fun slot ->
                          let op =
                              TreeOp.ReplaceBinding(NodeId node.Id, slot, Binding.Static(Some(nn "probe")))

                          match Apply.apply op root with
                          | Ok _ -> None
                          | Error err ->
                              match err.Code with
                              // The slot exists; the probe binding is the wrong
                              // payload type, which is what we expect.
                              | ApplyErrorCode.KindMismatch -> None
                              | ApplyErrorCode.SlotNotFound ->
                                  Some $"  {kindName}.{slot} — declared slot does not exist"
                              | code -> Some $"  {kindName}.{slot} — {code}: {err.Message}"))
                  |> List.distinct

              if not failures.IsEmpty then
                  failtestf
                      "availableBindingSlots declares slot(s) ReplaceBinding cannot reach:\n%s"
                      (String.concat "\n" failures)
          }

          test "every member the generated reach table writes is advertised" {
              // The forward obligation (Phase 2967 finding F3). The test above
              // keeps the hint from naming a field no op reaches; this one keeps
              // it from hiding a field the generated table `UpdatePropReach`
              // writes. The table's members are read from the table itself, and
              // a member is "written" when its typed write claims it, so a
              // member a regeneration adds is checked without editing this test.
              let refuse =
                  { new UpdatePropReach.IRead with
                      member _.Read<'T>(_read: obj -> Result<'T, JsonDecode.DecodeError>, _value: obj) = Error "probe" }

              let checkedMembers, failures =
                  samplesByKind ()
                  |> List.collect (fun (kindName, node, _) ->
                      let advertised = Introspect.availableFields node.Kind

                      UpdatePropReach.members
                      |> Map.tryFind (Fuaran.UI.KindPolicy.wireKindName node.Kind)
                      |> Option.map Map.toList
                      |> Option.defaultValue []
                      |> List.filter (fun (name, _) ->
                          (UpdatePropReach.write refuse name (nn "probe") node.Kind).IsSome)
                      |> List.map (fun (name, _) ->
                          $"{kindName}.{name}",
                          if List.contains name advertised then
                              None
                          else
                              Some $"  {kindName}.{name} — written by the reach table, absent from the hint"))
                  |> List.distinct
                  |> List.unzip

              // Non-vacuity: the corpus must reach a good share of the table's
              // typed writes, or the loop above proves nothing.
              Expect.isGreaterThan
                  (List.length (List.distinct checkedMembers))
                  40
                  "expected the corpus samples to reach at least 40 of the reach table's typed writes"

              let failures = List.choose id failures |> List.distinct

              if not failures.IsEmpty then
                  failtestf
                      "availableFields omits %d member(s) the generated reach table writes:
%s"
                      (List.length failures)
                      (String.concat
                          "
"
                          failures)
          }

          test "every member an UpdateProp sets is advertised" {
              // The forward obligation for the hand dispatch (Phase 2967 finding
              // F7). The test above reads the reach table; this one asks `Apply`
              // itself, so a member a per-kind hand arm sets is checked too. Every
              // member the reach table declares as `Reached` is probed with the
              // same ill-typed value the reverse check uses: `Ok`, or
              // `KindMismatch`, proves the path resolves, and the member must
              // then be in the hint.
              let checkedMembers, failures =
                  samplesByKind ()
                  |> List.collect (fun (kindName, node, root) ->
                      let advertised = Introspect.availableFields node.Kind

                      UpdatePropReach.members
                      |> Map.tryFind (Fuaran.UI.KindPolicy.wireKindName node.Kind)
                      |> Option.map Map.toList
                      |> Option.defaultValue []
                      |> List.filter (fun (_, reach) -> reach = UpdatePropReach.Reach.Reached)
                      |> List.filter (fun (name, _) ->
                          let op = TreeOp.UpdateProp(NodeId node.Id, name, PropValue.Native(nn "probe"))

                          match Apply.apply op root with
                          | Ok _ -> true
                          | Error err -> err.Code = ApplyErrorCode.KindMismatch)
                      |> List.map (fun (name, _) ->
                          $"{kindName}.{name}",
                          if List.contains name advertised then
                              None
                          else
                              Some $"  {kindName}.{name} — UpdateProp sets it, absent from the hint"))
                  |> List.distinct
                  |> List.unzip

              Expect.isGreaterThan
                  (List.length (List.distinct checkedMembers))
                  100
                  "expected the corpus samples to reach at least 100 settable members"

              let failures = List.choose id failures |> List.distinct

              if not failures.IsEmpty then
                  failtestf
                      "availableFields omits %d member(s) an UpdateProp sets:\n%s"
                      (List.length failures)
                      (String.concat "\n" failures)
          }

          test "the hand list names only what the hand dispatch sets, never a table member" {
              // Phase 2968 finding F10. `availableFields` is the hand list plus the
              // members the generated reach table writes, and `Apply` asks the
              // table first, so a hand entry the table also writes is a stale
              // copy: the hand arm that once set it is gone. The hint still reads
              // right (the union dedupes), which is why nothing else catches it.
              let failures =
                  samplesByKind ()
                  |> List.collect (fun (kindName, node, _) ->
                      let table = Introspect.tableFields node.Kind

                      Introspect.handFields node.Kind
                      |> List.filter (fun name -> List.contains name table)
                      |> List.map (fun name -> $"  {kindName}.{name}"))
                  |> List.distinct

              if not failures.IsEmpty then
                  failtestf
                      "handFields names %d member(s) the reach table writes:\n%s"
                      (List.length failures)
                      (String.concat "\n" failures)
          }

          test "coverage report — which kinds the corpus exercises" {
              // Not an assertion, a visible inventory. The count is the thing a
              // reader should sanity-check when a new kind lands: if the corpus
              // gained a fixture and this number did not move, the fixture is
              // not reaching the decoder.
              let kinds =
                  samplesByKind () |> List.map (fun (k, _, _) -> k) |> List.distinct |> List.sort

              printfn "  kinds covered by the corpus (%d): %s" (List.length kinds) (String.concat ", " kinds)
              Expect.isGreaterThan (List.length kinds) 15 "corpus should exercise a broad kind set"
          } ]
