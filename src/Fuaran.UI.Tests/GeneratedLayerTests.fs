module Fuaran.UI.Tests.GeneratedLayer

#nowarn "3261" // DirectoryInfo.Parent + JsonElement.GetString() are legitimately nullable here.

// ============================================================================
//  Phase 671 step 2 — the tier-side byte-diff.
//
//  Core already proves the generated encoder equals the *corpus bytes*
//  (`IdlUiGenTests`), and the corpus is the hand-written host's own gate, so
//  generated == hand-written holds transitively. The migration recipe asks for
//  the comparison to be made **direct** on the tier side, which is what this is:
//  for one fixture, build BOTH the generated structural value and the equivalent
//  hand-written `Node<'Msg>`, encode each with its own encoder, and assert all
//  three byte-strings agree.
//
//  What this pins beyond Core's own gate:
//   - the generated module COMPILES and RUNS inside the tier, against the
//     tier's pinned `Fuaran.Core.*` packages (not Core's own project refs);
//   - `Generated.encodeNode` renders through the shared `Fuaran.Core.Canon`, so
//     it inherits the tier's key ordering / escaping / float rules rather than
//     re-implementing them;
//   - the `'Msg`-erasure boundary is real: the generated `Node` carries no
//     message type at all, and still reproduces the wire exactly.
//
//  Scaling this harness to the full 84-fixture corpus is the remainder of step 2.
// ============================================================================

open System.IO
open System.Text.Json
open Expecto

open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.OpStream.Abstractions
open Fuaran.UI.Ops
open Fuaran.Core.Idl.Codegen.Types

/// Locate one family of the workspace-root shared corpus by climbing from the
/// test binary — the same idiom `MarkdownCorpusTests` uses.
let private familyDir (family: string) : string option =
    Fuaran.Tests.CorpusRoot.tryFind ()
    |> Option.map (fun r -> Path.Combine(r, family))
    |> Option.filter Directory.Exists

let private corpusDir () : string option = familyDir "nodes"

let private fixture (name: string) : string option =
    corpusDir ()
    |> Option.map (fun d -> Path.Combine(d, name + ".json"))
    |> Option.filter File.Exists
    |> Option.map (File.ReadAllText >> fun s -> s.Trim())

/// Every `<family>/<pattern>` fixture as (file name, trimmed contents).
let private familyFixtures (family: string) (pattern: string) : (string * string) list =
    match familyDir family with
    | None -> []
    | Some d ->
        // `Path.GetFileName` is `string | null` under F# 10 nullness; a path from
        // `GetFiles` always has one, so fall back to the whole path rather than
        // threading an option no caller can act on.
        let fileName (p: string) =
            Path.GetFileName p |> Option.ofObj |> Option.defaultValue p

        Directory.GetFiles(d, pattern)
        |> Array.toList
        |> List.sortBy fileName
        |> List.map (fun p -> fileName p, (File.ReadAllText p).Trim())

/// The corpus root — the directory holding `manifest.json`.
let private corpusRoot () : string option = Fuaran.Tests.CorpusRoot.tryFind () // Phase 1647 — the ONE corpus-root resolver (tests/corpus-root/CorpusRoot.fs)

/// How many fixtures of one `kind` the corpus MANIFEST enumerates.
///
/// The size pins below derive from this rather than naming a literal, because a
/// literal is a forward-coupling trap in the one direction this repo cannot
/// control. The corpus is a SEPARATE repo (`fuaran-ui/fuaran-ui-specification`,
/// cloned to `../wire-format-fixtures/`), so a fixture lands there with no commit
/// in this one — and the pin then goes red in whatever session next runs the
/// gate, not the session that moved the corpus. That is exactly what happened at
/// `wire-format-fixtures@d427a9a`: one new node fixture, 87 -> 88, three tests in
/// this list red, and because they are `testList`-level failures they aborted the
/// whole FAKE `Test` target, so every later suite stopped running too.
/// `manifest.json` is the corpus's own authoritative enumeration and it moves
/// WITH the fixture, in the same corpus commit.
///
/// The pin keeps its original teeth. It exists (per Phase 673, which removed five
/// fixtures while every bucket held steady) to notice the corpus changing size
/// silently — and directory-vs-manifest is a strictly STRONGER form of that check
/// than directory-vs-literal, since it also catches a fixture file added or
/// deleted without the manifest following.
///
/// Deliberately fails loudly rather than returning 0: with the corpus clone
/// absent, both sides of the comparison would be 0 and the assertion would pass
/// while measuring nothing.
let private manifestFamilySize (kind: string) : int =
    match corpusRoot () with
    | None -> failtest "wire-format-fixtures/manifest.json not found — the corpus clone is missing"
    | Some root ->
        use manifest =
            JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "manifest.json")))

        let count =
            manifest.RootElement.GetProperty("fixtures").EnumerateArray()
            |> Seq.filter (fun entry ->
                match entry.TryGetProperty "kind" with
                | true, value -> value.GetString() = kind
                | _ -> false)
            |> Seq.length

        if count = 0 then
            failtestf "manifest.json enumerates no '%s' fixtures — the corpus or the family name is wrong" kind

        count

[<Tests>]
let generatedLayerTests =
    testList
        "Phase 671 — the IDL-generated structural layer, tier-side"
        [ test "Phase 2535 — a Fact's reference crosses the canonical wire, and no reference is no member" {
              let cited: Node<obj> =
                  Fuaran.fact "f" "Revenue" "£412k" |> Fact.withReference "fact:revenue-q3"

              let encoded = CanonicalJson.encodeNode cited

              Expect.equal
                  encoded
                  "{\"id\":\"f\",\"kind\":{\"$type\":\"Fact\",\"label\":\"Revenue\",\"reference\":\"fact:revenue-q3\",\"value\":\"£412k\"}}"
                  "the member sits in its canonical place"

              match JsonDecode.decodeNodeObj encoded with
              | Error e -> failtestf "decode refused the cited Fact: %A" e
              | Ok decoded ->
                  Expect.equal (CanonicalJson.encodeNode decoded) encoded "the round trip is byte-identical"

                  match decoded.Kind with
                  | NodeKind.Fact spec -> Expect.equal spec.Reference (Some "fact:revenue-q3") "the field is read back"
                  | other -> failtestf "decoded to %A" other

              Expect.isFalse
                  ((CanonicalJson.encodeNode (Fuaran.fact "f" "Revenue" "£412k": Node<obj>)).Contains "reference")
                  "an uncited Fact is byte-unchanged"

              Expect.throws
                  (fun () -> (Fuaran.markdown "m" "x": Node<obj>) |> Fact.withReference "r" |> ignore)
                  "a reference on any other kind is refused rather than dropped"
          }

          test "Phase 2591 — a Markdown's citations cross the canonical wire, and none is no member" {
              let cited: Node<obj> =
                  Fuaran.markdown "m" "It took [23%](cite:share)."
                  |> Markdown.withCitation "share" "fact:share-q3" (Some "Online share")

              let encoded = CanonicalJson.encodeNode cited

              Expect.equal
                  encoded
                  "{\"id\":\"m\",\"kind\":{\"$type\":\"Markdown\",\"citations\":[{\"label\":\"Online share\",\"name\":\"share\",\"reference\":\"fact:share-q3\"}],\"text\":\"It took [23%](cite:share).\"}}"
                  "the member sits in its canonical place"

              match JsonDecode.decodeNodeObj encoded with
              | Error e -> failtestf "decode refused the cited Markdown: %A" e
              | Ok decoded -> Expect.equal (CanonicalJson.encodeNode decoded) encoded "the round trip is byte-identical"

              Expect.equal
                  (CanonicalJson.encodeNode (Fuaran.markdown "m" "x": Node<obj>))
                  "{\"id\":\"m\",\"kind\":{\"$type\":\"Markdown\",\"text\":\"x\"}}"
                  "a Markdown citing nothing is byte-unchanged"

              Expect.throws
                  (fun () ->
                      (Fuaran.fact "f" "Revenue" "£412k": Node<obj>)
                      |> Markdown.withCitation "a" "r" None
                      |> ignore)
                  "a citation on any other kind is refused rather than dropped"
          }

          test "Phase 2592 — a table's citations cross the canonical wire, and none is no member" {
              let spec: TableSpec<obj> =
                  { Defaults.table<obj> with
                      Headers = [ TextSource.Literal "A"; TextSource.Literal "B" ]
                      Rows = [ [ TextSource.Literal "x"; TextSource.Literal "1" ] ] }

              let cited: Node<obj> =
                  Fuaran.table "t" spec |> Table.withCitation 0 1 "fact:one" (Some "One")

              let encoded = CanonicalJson.encodeNode cited

              Expect.stringContains
                  encoded
                  "\"staticRows\":{\"citations\":[{\"column\":1,\"label\":\"One\",\"reference\":\"fact:one\",\"row\":0}],\"headers\":[\"A\",\"B\"]"
                  "the member sits in its canonical place"

              match JsonDecode.decodeNodeObj encoded with
              | Error e -> failtestf "decode refused the cited table: %A" e
              | Ok decoded -> Expect.equal (CanonicalJson.encodeNode decoded) encoded "the round trip is byte-identical"

              Expect.isFalse
                  ((CanonicalJson.encodeNode (Fuaran.table "t" spec)).Contains "citations")
                  "a table citing nothing is byte-unchanged"

              Expect.throws
                  (fun () -> Fuaran.table "t" spec |> Table.withCitation 1 0 "r" None |> ignore)
                  "a row naming no cell is refused where the table is built"

              Expect.throws
                  (fun () -> Fuaran.table "t" spec |> Table.withCitation 0 2 "r" None |> ignore)
                  "a column naming no cell is refused where the table is built"

              Expect.throws
                  (fun () -> cited |> Table.withCitation 0 1 "r" None |> ignore)
                  "two citations for one cell are refused where the table is built"

              Expect.throws
                  (fun () ->
                      (Fuaran.markdown "m" "x": Node<obj>)
                      |> Table.withCitation 0 0 "r" None
                      |> ignore)
                  "a citation on any other kind is refused rather than dropped"
          }

          test "the generated encoder reproduces a corpus fixture byte-for-byte" {
              match fixture "heading-1" with
              | None -> skiptest "wire-format-fixtures/nodes/heading-1.json not found"
              | Some expected ->
                  let generated: Generated.Node<unit> =
                      Generated.mkHeading "heading-1" 2 (Generated.TextSource.Literal "Channel performance")

                  Expect.equal (Generated.encodeNode generated) expected "generated encoder == corpus bytes"
          }

          test "the generated and canonical encoders agree DIRECTLY on the same fixture" {
              // The migration recipe's step 2, made direct rather than transitive.
              match fixture "heading-1" with
              | None -> skiptest "wire-format-fixtures/nodes/heading-1.json not found"
              | Some expected ->
                  let generated: Generated.Node<unit> =
                      Generated.mkHeading "heading-1" 2 (Generated.TextSource.Literal "Channel performance")

                  let handWritten: Node<unit> =
                      Fuaran.heading
                          "heading-1"
                          { Defaults.heading with
                              Text = TextSource.Literal "Channel performance" }

                  let fromGenerated = Generated.encodeNode generated
                  let fromHandWritten = CanonicalJson.encodeNode handWritten

                  Expect.equal fromGenerated expected "generated == corpus"
                  Expect.equal fromHandWritten expected "hand-written == corpus"
                  Expect.equal fromGenerated fromHandWritten "generated == hand-written (the direct diff)"
          }

          test "the generated value carries 'Msg where the tier does, and nowhere else" {
              // This test asserted the opposite until Phase 691: that `Generated.Node`
              // took no type parameter, so there was no message type to lose. That
              // erasure was a convenience of the first generator, not a property of the
              // wire — the encoder emits `"<closure>"` without reading the slot, so the
              // slot's HOST type was always free to declare (D2).
              //
              // What replaces it is the sharper claim: `'Msg` reaches exactly the types
              // that genuinely dispatch. `Binding<'T>` is the guard — it holds closures
              // (`Computed`, `Local`'s format/parse) but none of them produce a message,
              // so it must stay msg-free, matching the hand-written tier, which
              // obj-erases in the same places for the same reason.
              let value: Generated.Node<unit> =
                  Generated.mkHeading "b" 2 (Generated.TextSource.Literal "x")

              Expect.equal value.Id "b" "the tree is generic in 'Msg and still constructs plainly"

              // A `Binding<float>` with no `'Msg` in sight — if the fixpoint over-reached,
              // this line stops compiling.
              let binding: Generated.Binding<float> = Generated.Binding.Static(Some 1.0)

              Expect.equal
                  (Generated.encodeNode value)
                  (Generated.encodeNode { value with Style = None })
                  "the envelope is absent either way"

              match binding with
              | Generated.Binding.Static v -> Expect.equal v (Some 1.0) "Binding<'T> carries no message type"
              | _ -> failtest "expected a Static binding"
          }

          // ================================================================
          //  Phase 671 step 2 — the byte-diff, scaled to the whole corpus.
          //
          //  The step was written when the generated layer was ENCODER-ONLY, so
          //  its note says each fixture "needs its equivalent hand-written `Node`
          //  constructed" — 84 of them, by hand. Phase 672 shipped the generated
          //  DECODER and that cost collapsed: each side can now build its own
          //  value from the same corpus bytes, so the comparison is a loop.
          //
          //   hand-written:  JsonDecode.decodeNodeObj  >> CanonicalJson.encodeNode
          //   generated:     Generated.decodeNode      >> Generated.encodeNode
          //
          //  Both are asserted against the corpus AND against each other, so a
          //  compensating decode+encode bug on either side cannot hide: it would
          //  have to reproduce the corpus bytes exactly to pass.
          // ================================================================

          test "the canonical encoder reproduces every corpus fixture" {
              // The control leg. It needs no generated layer, so it covers the
              // whole corpus even where the IDL does not yet model a fixture —
              // which is what makes the generated leg's shortfall attributable
              // rather than ambiguous.
              let corpus = familyFixtures "nodes" "*.json"

              Expect.equal
                  corpus.Length
                  (manifestFamilySize "node-round-trip")
                  "the nodes/ directory and the corpus manifest enumerate the same fixture set"

              let failures =
                  corpus
                  |> List.choose (fun (name, json) ->
                      match JsonDecode.decodeNodeObj json with
                      | Error e -> Some(name, sprintf "hand-written decode failed: %s at %s" e.Code e.Path)
                      | Ok node when CanonicalJson.encodeNode node <> json -> Some(name, "canonical re-encode differs")
                      | Ok _ -> None)

              Expect.isEmpty failures (sprintf "hand-written round-trip is not the identity for: %A" failures)
          }

          test "the generated and canonical encoders agree byte-for-byte across the corpus" {
              // Phase 671 step 2 proper: the DIRECT diff, every fixture the
              // generated layer can express. Three-way — each side against the
              // corpus, and the two against each other.
              let corpus = familyFixtures "nodes" "*.json"

              let compared, disagreed =
                  corpus
                  |> List.fold
                      (fun (n, bad) (name, json) ->
                          match Generated.decodeNode json, JsonDecode.decodeNodeObj json with
                          | Ok g, Ok h ->
                              let fromGenerated = Generated.encodeNode g
                              let fromHandWritten = CanonicalJson.encodeNode h

                              if
                                  fromGenerated = json
                                  && fromHandWritten = json
                                  && fromGenerated = fromHandWritten
                              then
                                  (n + 1, bad)
                              else
                                  (n + 1, (name, fromGenerated, fromHandWritten) :: bad)
                          // Not comparable: the generated layer cannot express this
                          // fixture yet. Counted by the coverage test below, which
                          // names the causes; not a failure of the diff itself.
                          | _ -> (n, bad))
                      (0, [])

              // The residue is NAMED, not merely counted. Every disagreement here is
              // the generated layer decoding a fixture and then losing information
              // on the way back out — a different and more actionable set than
              // "cannot decode", and the reason this step earns its place over the
              // transitive argument (generated == corpus == hand-written).
              //
              // It found five real IDL defects, four of them silent drops and one
              // actively wrong: `Binding.Query` declared an `accessor` the wire
              // dropped at 0.2.0, so the generated encoder emitted a field that
              // does not exist. Also missing: `Query.dependsOn`, `Tabs.onSelectTag`,
              // `Disclosure.onToggle`, `Select.onChangeMulti`.
              //
              // The node envelope was the last one, and Phase 690 closed it: the IDL
              // now declares `state` / `style` / `accessibility`, so the generated
              // encoder no longer drops `style-role-voice-1`'s `{role,voice}` on the
              // way back out. **Empty** is the interesting state for this list — the
              // generated encoder now agrees with the hand-written one on every one
              // of the fixtures it can decode.
              Expect.equal
                  (disagreed |> List.map (fun (n, _, _) -> n))
                  []
                  "the generated and canonical encoders now agree on every decodable fixture"

              // The claim is "no residue" — EVERY fixture is directly comparable —
              // so it is stated against the corpus size, not a literal. That keeps
              // the assertion's teeth exactly where they were: a new fixture the
              // generated layer cannot decode leaves `compared` short and fails
              // here, naming both numbers. What it stops doing is failing when the
              // generated layer handles the new fixture perfectly well and only the
              // literal was stale.
              //
              // History the number used to carry: 85 → 87 at the 692–694 landing,
              // when the two `DateRange` node fixtures became comparable as
              // `FormFieldKind.DateTimeRange` landed in the IDL (Fuaran-Core `5ddf06d`)
              // and the generated layer was re-synced. Phase 725's dip to 85 was
              // exactly the "a UI vocabulary addition lands here first, the
              // generated layer follows" lag it documented, and it closed the way it
              // said it would — by re-sync, not by weakening the diff.
              Expect.equal
                  compared
                  corpus.Length
                  (sprintf "the directly-compared set is not the whole corpus (%d of %d)" compared corpus.Length)
          }

          // ================================================================
          //  Phase 672 task 3 — the policy layer is a SEAM, not a rewrite.
          //
          //  The generated decoder covers structure only. Diagnostics (six
          //  `DecodeErrorCode`s with `$`-rooted paths), §16 lenient-accept and
          //  the reject set are judgement rather than shape, and stay
          //  hand-written ABOVE the generated layer. These two tests state what
          //  "above" has to mean for that composition to actually hold.
          // ================================================================

          test "§16 normalisation output lands in the generated decoder's domain" {
              // Each `lenient/*.expected.json` is what the hand-written policy
              // layer produces AFTER normalising its shorthand input. Round-tripping
              // those through the generated structural decoder is the seam claim:
              // policy normalises, then hands off to generated structure.
              //
              // It holds for the vocabulary the IDL models — and measuring it is how
              // we learned the IDL does NOT yet model all of it. The residue below is
              // classified by cause and pinned, because the interesting regression is
              // a fixture MOVING between buckets, which a bare pass/fail hides.
              // Feeds Phase 672 task 5 / Phase 671 step 5.
              //
              // NOT a case for retired vocabulary. Every fixture here is a `.expected`
              // file — the CANONICAL form §16 normalises *to* — so the retired kind
              // names (`Card` / `Dashboard` / `GridLayout` / `Stack` / `Table`) appear
              // only in the shorthand inputs, never in one of these. The IDL is right
              // not to model them. The residue is entirely CURRENT vocabulary (`Fact`,
              // `Action.Call`, `Action.Navigate`) plus two already-filed deferrals.
              let expected = familyFixtures "lenient" "*.expected.json"

              // Pin the SIZE too, not just the buckets. Phase 673 removed five
              // fixtures that were in the round-tripping set, so every bucket held
              // steady and this test passed without noticing the corpus had shrunk.
              // A count that only tracks failures is blind to the corpus itself.
              //
              // Against the MANIFEST rather than a literal — see `manifestFamilySize`.
              // This pin is the reason: it read 47 → 52 at Phase 719 (the five
              // compact authoring twins) and 52 → 54 at Phase 725 (the two
              // `DateRange` pair shorthands), and the 719 bump was never applied
              // here, so the pin sat red against the published corpus until 725
              // corrected it — a size pin caught one release late by the very
              // hand-maintenance it exists to replace.
              Expect.equal
                  expected.Length
                  (manifestFamilySize "lenient-accept")
                  "the lenient/ canonical fixtures and the corpus manifest enumerate the same set"

              // A node-envelope key present on the input but dropped on re-encode is
              // its own cause, not generic field drift: the IDL models no envelope.
              let carriesEnvelope (json: string) =
                  [ "\"state\":"; "\"style\":"; "\"accessibility\":" ]
                  |> List.exists json.Contains

              let classify (name: string, json: string) =
                  match Generated.decodeNode json |> Result.mapError Fuaran.Core.DecodeError.describe with
                  | Ok node when Generated.encodeNode node = json -> None
                  | Ok node when carriesEnvelope json && not (carriesEnvelope (Generated.encodeNode node)) ->
                      // Phase 671 scoped the envelope out on the stated grounds that
                      // "no corpus Node fixture carries it". This fixture does, so that
                      // rationale is falsified — the exclusion may still be right, but
                      // it needs a better reason. Fed back to 671.
                      Some("node envelope (unmodelled)", name)
                  | Ok _ -> Some("field-set drift", name)
                  | Error e when e.Contains "unknown Binding case: Transform" ->
                      // Phase 692 modelled Transform (THosted → Core's own codecs), so
                      // this can no longer fire. Kept as a tripwire, like "wire null":
                      // if it ever does, the Transform case has fallen out of the IDL.
                      Some("Binding.Transform (REGRESSION — case lost)", name)
                  | Error e when e.Contains "null is not representable" ->
                      // Phase 677 removed null from the wire entirely, so this can no
                      // longer fire. Kept as a tripwire: if it ever does, a null has
                      // crept back into a canonical fixture.
                      Some("wire null (REGRESSION — null is back)", name)
                  | Error e when e.Contains "unknown node kind" -> Some("node kind absent from the IDL", name)
                  | Error e when e.Contains "unknown Action case" -> Some("Action case absent from the IDL", name)
                  | Error e when e.Contains "missing required field" -> Some("optionality drift", name)
                  | Error e -> Some("unclassified: " + e, name)

              let buckets =
                  expected
                  |> List.choose classify
                  |> List.groupBy fst
                  |> List.map (fun (cause, xs) -> cause, List.length xs)
                  |> List.sortBy fst

              let roundTripped = expected.Length - (buckets |> List.sumBy snd)

              // The residue is EMPTY as of the Phase 692 gap-closure. The three
              // buckets it last held all resolved by modelling, not by loosening:
              //  - "Binding.Transform (out of scope)" ×12 — Transform is modelled via
              //    THosted slots delegating to Core's own codecs;
              //  - "field-set drift" ×2 — the Phase 425 declarative grid vocabulary
              //    (`ColumnErased.field`, optional `value`, `rowKeyField`);
              //  - "optionality drift" ×4 — Phase 596 auto-bind: every control `value`
              //    slot is Optional (absence is legal canonical wire), and the
              //    context-dependent SYNTHESIS stays policy above this layer, so the
              //    earlier "no local OmitDefault can express it" note stands — absence
              //    just no longer needs expressing to round-trip.
              //
              // Phase 725 reopened it with ONE bucket of two: the `DateRange` pair
              // shorthands, whose canonical output the IDL could not yet decode
              // (`unknown FormFieldKind case: DateRange`). That bucket is CLOSED as of
              // the 692–694 landing — `DateRange` is in the IDL (Fuaran-Core
              // `5ddf06d`) and the generated layer is re-synced — so the residue is
              // empty again, closed by modelling exactly like the three before it.
              Expect.equal
                  buckets
                  []
                  (sprintf
                      "the IDL-coverage residue moved (%d of %d lenient-expected fixtures round-trip)"
                      roundTripped
                      expected.Length)
          }

          // ---- Phase 672 task 5: what the generator actually owns, measured ----
          test "the generated layer's coverage of the node corpus is measured, not asserted" {
              // Task 5 exists because "the tax collapsed" is worthless unspecified.
              // This is the number: how much of the real node corpus the generated
              // structural layer can currently decode AND re-encode byte-for-byte,
              // entirely on its own.
              let corpus = familyFixtures "nodes" "*.json"

              Expect.equal
                  corpus.Length
                  (manifestFamilySize "node-round-trip")
                  "the nodes/ directory and the corpus manifest enumerate the same fixture set"

              let isCovered (json: string) =
                  match Generated.decodeNode json with
                  | Ok node -> Generated.encodeNode node = json
                  | Error _ -> false

              let uncovered, coveredFixtures =
                  corpus |> List.partition (fun (_, json) -> not (isCovered json))

              let covered = List.length coveredFixtures

              // The count says how far; the NAMES say what is left, which is what a
              // later phase needs. Printed rather than pinned: pinning both a count
              // and a list makes every change fail twice with the same information.
              printfn "── generated-layer residue: %d of %d uncovered ──" uncovered.Length corpus.Length

              for name, _ in uncovered do
                  printfn "   %s" name

              // The assertion is NO UNCOVERED RESIDUE, so it is stated against the
              // corpus size rather than a literal. It keeps every tooth it had: a
              // fixture the IDL cannot yet express fails here, with the residue
              // NAMED by the printout above. It is precisely the shape a literal
              // could not hold — the corpus is a separate repo, so the number is not
              // this repo's to keep current, and the figure quoted in
              // `WIRE_FORMAT.md` §11 and Phase 671 step 5 has a checked-in SOURCE
              // (the manifest) rather than a remembered one.
              //
              // History the number used to carry: 75 → 76 at Phase 690 (the node
              // envelope; the gain was `style-role-voice-1`). 76 → 85 at the Phase
              // 692 gap-closure, where the 9-fixture residue fell to
              // Binding.Transform/Selection (THosted + host-only accessors), the
              // Phase 596 optional `value` slots, the Phase 425 grid
              // `field`/`rowKeyField` vocabulary, and Modal's Phase 426 optional
              // `onDismiss`. 85 of 87 at Phase 725 — the residue was exactly the two
              // `DateRange` node fixtures, the honest reading of a UI vocabulary
              // addition landing here before the IDL — then 85 → 87 at the 692–694
              // landing when `DateRange` reached the IDL (Fuaran-Core `5ddf06d`) and
              // the generated layer was re-synced. The whole node corpus has
              // round-tripped through the generated layer alone ever since.
              Expect.equal
                  covered
                  corpus.Length
                  (sprintf
                      "generated-layer coverage is not the whole corpus (%d of %d fixtures decode+re-encode byte-identically)"
                      covered
                      corpus.Length)
          }

          test "the generated structural decoder does not widen the accept set" {
              // Every reject fixture must still be refused SOMEWHERE. Structure
              // catches the malformed ones; the rest are refused by policy the
              // generated layer deliberately does not model (empty node ids, the
              // node envelope, validator-level constraints). Both counts are
              // pinned: if a future generator change makes the structural layer
              // start ACCEPTING something the corpus says must be refused, the
              // split moves and this fails.
              let rejects = familyFixtures "reject" "*.json"

              Expect.equal
                  rejects.Length
                  (manifestFamilySize "reject")
                  "the reject/ directory and the corpus manifest enumerate the same fixture set"

              let refusedByStructure, acceptedByStructure =
                  rejects
                  |> List.partition (fun (_, json) ->
                      match Generated.decodeNode json with
                      | Error _ -> true
                      | Ok _ -> false)

              // Named, not just counted — a change of *which* fixture falls on
              // which side is the interesting regression, and a bare count hides it.
              let policyOwned = acceptedByStructure |> List.map fst

              Expect.equal
                  (List.length refusedByStructure + List.length policyOwned)
                  rejects.Length
                  "every reject fixture is accounted for on one side of the seam"

              // Three became one at Phase 690, and the two that moved did so for the
              // right reason: `reject-unknown-tone` and `reject-wrongtype-style-tone`
              // are both *inside* the node envelope, which the IDL now models — so the
              // generated decoder reads `style` and refuses a bad `tone` on structure
              // alone, where before it never looked at the key.
              //
              // What is left are the refusals structure genuinely cannot make:
              //  - an empty-but-well-typed node id is a validator rule, not a shape;
              //  - a `DateRange` pair whose `from` sorts after its `to` is a RELATION
              //    between two well-typed sibling values (Phase 725). It joined this
              //    list at the 692–694 landing, when the generated decoder learned to
              //    decode `DateRange` at all — the same reason Phase 725 could not
              //    express the rule in JSON Schema either (Draft 2020-12 has no
              //    keyword relating two sibling property values), which is why
              //    `schemaInexpressibleRejects` pins it as schema-VALID.
              //  - a `staticRows.defaultSort.column` of -1 is a VALUE BOUND on a
              //    well-typed integer (Phase 801). The IDL has no refined-integer
              //    type, so the generated decoder reads it as an ordinary `int` and
              //    accepts; the policy decoder refuses it. Note this one differs from
              //    the two above in that the SCHEMA *can* express it (`minimum: 0`),
              //    so it is schema-invalid and stays out of `schemaInexpressibleRejects`
              //    — structure-inexpressible and schema-inexpressible are not the
              //    same set, and this fixture is the first to show the difference.
              //  - a grid `pageSize` of 0 is the SAME class as the one above
              //    (Phase 862): a value bound on a well-typed integer, which the
              //    IDL cannot refine, so the generated decoder reads a plain
              //    `int` and accepts while the policy decoder refuses. The
              //    schema expresses it as `minimum: 1`, so it too is
              //    schema-invalid and stays out of `schemaInexpressibleRejects`.
              //    That it lands here was predicted rather than discovered: 862
              //    mirrored 801's split deliberately, and this guard is what
              //    confirms the mirror held.
              //  - a bound-grid `defaultSort.column` of -1 is the SAME defect as
              //    the `staticRows` one two entries up, because Phase 861 reuses
              //    that record rather than minting a twin. Its landing here is
              //    the clearest evidence the reuse is real: a twin record would
              //    have needed its own entry for its own reason.
              //  - the four `nearmiss` fixtures (Phase 863) are a THIRD class,
              //    distinct from both of the above. They are not a value bound
              //    and not a sibling relation: they are an ENUMERATED refusal of
              //    particular property NAMES, and the generated layer has no
              //    notion of a name it should refuse — it decodes by field
              //    lookup and an unread key is simply invisible to it. The
              //    policy decoder refuses them didactically, naming the
              //    canonical field. Note they are NOT schema-inexpressible: the
              //    published schema forbids each name with
              //    `not: { required: [...] }`, so they stay out of
              //    `schemaInexpressibleRejects` — which is why this list and
              //    that one keep drifting apart, and why both are named rather
              //    than counted.
              //  - a `srcSet` entry `width` of 0 (Phase 1080) is the SAME class
              //    as the `pageSize` and `defaultSort.column` entries above: a
              //    value bound on a well-typed integer the IDL cannot refine, so
              //    the generated decoder reads a plain `int` and accepts while
              //    the policy decoder refuses. The schema expresses it as
              //    `minimum: 1`, so it stays out of
              //    `schemaInexpressibleRejects` too — a third instance of the
              //    same split, and like `pageSize` its landing here was
              //    predicted rather than discovered.
              //    Note its SIBLING, `reject-image-srcset-null`, is deliberately
              //    NOT here: `srcSet: null` is a shape failure the generated
              //    list decoder catches unaided, so the two fixtures land on
              //    opposite sides of this line. That they split is what shows
              //    the missing-list-field rule has a structural half and a
              //    policy half rather than being one rule.
              //  - a node tree nested past the §21 node-depth ceiling
              //    (`reject-limit-node-depth`, corpus bc5fcc0) is a GLOBAL
              //    bound over the whole tree, not a property of any node the
              //    generated decoder reads: each level is individually
              //    well-shaped, and the generated layer has no depth counter.
              //    The policy decoder's §21 shape-limit enforcement refuses
              //    it. (Its sibling `reject-limit-json-depth*` fixtures stay
              //    on the structural side — they exceed the JSON reader's own
              //    depth ceiling, so the parse itself fails.)
              //    Its two Phase 2328 twins, whose deep path runs through a
              //    Switch case and an ErrorBoundary fallback, are the same
              //    global bound and land beside it.
              //  - the three `FieldRule` fixtures (Phase 864) land here for
              //    reasons ALREADY on this list, which is the interesting part:
              //    the rule slot minted no new class of policy defect. An
              //    inverted `minLength`/`maxLength` pair is the `DateRange`
              //    sibling-relation class, and `validation` on a `FormField` is
              //    the `nearmiss` enumerated-name class. Only
              //    `reject-fieldrule-empty` is a shade of its own — "at least
              //    one of these six keys is present" is a relation over the
              //    ABSENCE of siblings rather than their values — and note the
              //    SCHEMA can state it (`anyOf` over the five constraint slots),
              //    so like the near misses it is structure-inexpressible and
              //    schema-expressible, and stays out of
              //    `schemaInexpressibleRejects`. Its length-pair sibling goes
              //    the other way and joins that list beside `DateRange`, which
              //    is the two sets pulling apart on one phase's three fixtures.
              //  - the four `nearmiss-a11y` fixtures (Phase 959) are the SAME
              //    enumerated-name class as the grid's, at the §3.1
              //    accessibility trait. Their landing here was predicted rather
              //    than discovered, for the reason the class was named in the
              //    first place: the generated layer decodes by field lookup, so
              //    an unread key is invisible to it whatever record it sits on.
              //    Like the grid's they are schema-EXPRESSIBLE
              //    (`not: { required: [...] }` on `Accessibility`) and so stay
              //    out of `schemaInexpressibleRejects`.
              //  - a tree nesting `TreeItem` rows past the §21 bound
              //    (`reject-limit-tree-item-depth`, Phase 1120) is the SAME
              //    class as the node-depth fixture above, on a third axis, and
              //    its landing here was predicted rather than discovered. Every
              //    row is individually well-shaped, the generated layer has no
              //    depth counter on ANY axis, and the recursion is nominal
              //    (`TreeItem` referencing `TreeItem`), so structure has nothing
              //    to judge. The policy decoder counts item nesting on its own
              //    axis and refuses. It is likewise schema-INEXPRESSIBLE for the
              //    node-depth fixture's exact reason — Draft 2020-12 recurses
              //    through `$ref` and has no keyword bounding how many times —
              //    so unlike the value-bound class below it also joins
              //    `schemaInexpressibleRejects`.
              //  - a `Masonry` layout's `cols` of 0 (Phase 1082) is the FOURTH
              //    instance of the value-bound class, after `defaultSort.column`,
              //    `pageSize` and the `srcSet` width. Same mechanism exactly: the
              //    IDL declares `cols` as `TInt` and has no refined-integer type,
              //    so the generated decoder reads a plain `int` and accepts,
              //    while the policy decoder applies the positive floor. The
              //    schema states it as `minimum: 1`, so it is schema-INVALID and
              //    stays out of `schemaInexpressibleRejects` like the other three.
              //    Its landing here was predicted rather than discovered — the
              //    phase chose the `srcSet` precedent deliberately — and this
              //    guard is what confirms the precedent transferred to a LAYOUT
              //    slot rather than only to the image record it was written for.
              //  - a `Print` action carrying a member (Phase 1124) is a class of
              //    its own on this list, and the only one about what the
              //    generated decoder does NOT read rather than what it cannot
              //    judge. `Action.Print` declares no fields, so the structural
              //    decoder looks up nothing, finds the discriminator and
              //    succeeds — an unread key being invisible to it is the same
              //    mechanism as the `nearmiss` class, reached from the opposite
              //    direction: those fixtures misspell a key the IDL DOES declare,
              //    where this one supplies a key the IDL declares nowhere. The
              //    policy decoder refuses it, because on this one arm an
              //    unrecognised member is not a member a reader has yet to learn
              //    — there is nothing to learn, so accepting it would leave an
              //    emitter believing it had constrained a printing it had not.
              //    It is schema-EXPRESSIBLE (`additionalProperties: false` on the
              //    `Print` branch, the only branch of the `Action` union that
              //    closes) and so stays out of `schemaInexpressibleRejects`.
              //  - an empty `FileUpload.destination` (Phase 1117) is the FIFTH
              //    instance of the value-bound class, and the first of them over
              //    a STRING rather than a number. Same mechanism as the four
              //    above: the IDL declares the member as `TStr` and has no
              //    refined-string type, so the generated decoder reads a plain
              //    string and accepts, while the policy decoder applies the
              //    non-empty floor. The floor is not decoration — the member
              //    names a host-registered destination, `""` names none, and
              //    reading it as absence would silently turn a streaming upload
              //    into a client-only one. The schema states it as
              //    `minLength: 1`, so it is schema-INVALID and stays out of
              //    `schemaInexpressibleRejects` exactly like the numeric four.
              //    Its landing here was predicted rather than discovered: the
              //    phase chose the `pageSize` precedent deliberately, and this
              //    guard is what confirms the precedent transferred from a
              //    numeric bound to a string one.
              //  - a chart annotation carrying a §7 non-finite sentinel
              //    (Phase 1490) is a class of its own, and the only entry here
              //    where structure accepts because the IDL's float slot has a
              //    SPECIFIED WIDER accept set rather than because it lacks a
              //    refinement. §7 admits `"NaN"` / `"Infinity"` / `"-Infinity"`
              //    at every float slot and three accept fixtures pin that, so
              //    the generated `dFloat` reads the sentinel and succeeds —
              //    correctly, for a float slot in general. The policy decoder
              //    NARROWS this one slot, because an annotation's value
              //    addresses a place on the value axis and a non-finite number
              //    names none. So the split here is not structure-cannot-judge
              //    but two different accept sets over the same JSON, which is
              //    why it reads as a fifth class rather than a sixth instance of
              //    the value bound. It is schema-EXPRESSIBLE — the published
              //    schema gives this slot a bare `type: number` where every
              //    other float slot gets the sentinel-widened `anyOf` — so like
              //    the near misses it stays out of `schemaInexpressibleRejects`.
              //  - an event marker's unreadable DATE (Phase 1491) is the SIXTH
              //    instance of the value-bound class and the second over a
              //    string, after the empty upload destination. Same mechanism:
              //    the IDL declares `iso` as `TStr` and has no refined-string
              //    type, so the generated decoder reads a plain string and
              //    accepts, while the policy decoder applies the calendar. It is
              //    the first of the class whose floor is not expressible as a
              //    LENGTH or a RANGE, and that is why it joins
              //    `schemaInexpressibleRejects` where the other five do not: the
              //    published schema gives the slot a bare `type: string`
              //    deliberately, because a `pattern` that admitted `2026-02-30`
              //    would make the schema disagree with the decoder, and a schema
              //    that says LESS than the decoder is honest where one that says
              //    something DIFFERENT is not.
              //  - a range band's BACKWARDS pair (Phase 1492) is the second
              //    ORDERED-PAIR instance, after `reject-daterange-unordered`,
              //    and it is that class rather than the value-bound one: neither
              //    end is out of range, and what the generated layer cannot
              //    judge is a RELATION between two members. The IDL has no
              //    vocabulary for a cross-field constraint at all, which is also
              //    precisely why the published schema cannot state it — so this
              //    is the one class where the structural gap and the schema gap
              //    are the same gap, and it joins `schemaInexpressibleRejects`
              //    alongside its 725 predecessor for that shared reason.
              //  - the SIXTH class, §20.2's rows, is CLOSED (Phase 2286, 2026-10-22).
              //    It was the only class not about the generated decoder: rows the
              //    generated layer accepted because it read its JSON through a
              //    different parser from the policy decoder's, which is the
              //    situation §20.1 was written for, and this list was where the
              //    reference host DECLARED it (§20.1 rule 2). Its entries left one
              //    by one as the substrate's grammar tightened (rows 3 and 6 at the
              //    Core 0.34.0 pin, rows 1 and 5 at 0.38.1), and the class closed
              //    when the policy decoder stopped carrying a parser: both entry
              //    points now parse through Core's reader. `parseAgreementTests`
              //    at the end of this file states the agreement that replaced the
              //    declaration, and fails if a second parser ever returns.
              //  - the two Phase-1535 `SwitchCase` selector fixtures are the
              //    SIBLING-ABSENCE class `reject-fieldrule-empty` opened, now
              //    reached from both ends: `neither` is that class exactly (a
              //    relation over the ABSENCE of two siblings), and
              //    `match-and-when` is its mirror (a relation over their joint
              //    PRESENCE). The IDL declares both members Optional and has no
              //    vocabulary for a cross-field constraint, so the generated
              //    decoder reads whichever is there and accepts either count.
              //    Both are schema-EXPRESSIBLE and expressed — `anyOf` over the
              //    two `required` for one, `not: { required: [both] }` for the
              //    other — so like the near misses they stay OUT of
              //    `schemaInexpressibleRejects`. That is the discriminator worth
              //    noting: this pair is structure-inexpressible and
              //    schema-expressible, where 725's ordered pair was neither.
              //  - the Phase-1962 `Select` fixture is the same SIBLING class keyed
              //    on a VALUE rather than a presence: `value` is required unless
              //    `multiple` is `true`. The IDL can only declare `value`
              //    Optional, so the generated decoder accepts its absence;
              //    `schema.json` states the relation with `if`/`else`, so it too
              //    stays out of `schemaInexpressibleRejects`.
              Expect.equal
                  policyOwned
                  [ "reject-1962-select-missing-value.json"
                    // Fuaran-UI Phase 2571 — the option-group refusals relate a
                    // group's value to its siblings (every other group's values;
                    // the static `source`'s option values). The IDL declares
                    // `groups` a plain list of records, so the generated decoder
                    // reads either document whole.
                    "reject-2571-select-group-value-twice.json"
                    "reject-2571-select-group-value-unknown.json"
                    // Fuaran-UI Phase 2956 — `Switch.on` is a `Binding<string>`, and a
                    // `Static` there with NO value is refused (as at `Link.href`). The
                    // generated decoder reads a `Static`'s value as optional, so it
                    // accepts the absence; that a string slot demands one is the policy
                    // decoder's rule (`schema.json` states it as `required`). Its five
                    // siblings (a number, a boolean, an object, an array, `null`) are
                    // wrong-TYPED values, which structure judges, so they stay off it.
                    "reject-2956-switch-on-static-no-value.json"
                    // Fuaran-UI Phase 3076 — `Drawing.manipulation` semantic/relational
                    // constraints (non-empty channel set, non-empty/non-host stateKey,
                    // finite bounds/params, ordered bounds, positive zoom bounds, non-zero
                    // sensitivity, positive step, unique stateKey across channels) are
                    // enforced by the policy decoder; the IDL structural decoder reads
                    // plain records.
                    "reject-3076-drawing-manipulation-duplicate-state-key.json"
                    "reject-3076-drawing-manipulation-empty-state-key.json"
                    "reject-3076-drawing-manipulation-empty.json"
                    "reject-3076-drawing-manipulation-host-state-key.json"
                    "reject-3076-drawing-manipulation-initial-out-of-bounds.json"
                    "reject-3076-drawing-manipulation-inverted-bounds.json"
                    "reject-3076-drawing-manipulation-nonfinite-min.json"
                    "reject-3076-drawing-manipulation-nonpositive-step.json"
                    "reject-3076-drawing-manipulation-zero-sensitivity.json"
                    "reject-3076-drawing-manipulation-zoom-effective-inverted.json"
                    "reject-3076-drawing-manipulation-zoom-nonpositive-min.json"
                    // Fuaran-UI Phase 3077 — `Drawing.handles` semantic/relational
                    // constraints (non-empty/unique id, at least one bound axis,
                    // non-empty/non-host stateKey, finite coords/bounds, ordered
                    // bounds containing x/y, positive step/hitRadius, MaxHandles=64,
                    // unique stateKey within handles & across manipulation+handles)
                    // are enforced by the policy decoder; the IDL structural decoder
                    // reads plain records.
                    "reject-3077-drawing-handles-coord-out-of-bounds.json"
                    "reject-3077-drawing-handles-cross-slot-state-key.json"
                    "reject-3077-drawing-handles-duplicate-id.json"
                    "reject-3077-drawing-handles-duplicate-state-key.json"
                    "reject-3077-drawing-handles-empty-id.json"
                    "reject-3077-drawing-handles-empty-state-key.json"
                    "reject-3077-drawing-handles-host-state-key.json"
                    "reject-3077-drawing-handles-inverted-bounds.json"
                    "reject-3077-drawing-handles-no-bound-axis.json"
                    "reject-3077-drawing-handles-nonfinite-x.json"
                    "reject-3077-drawing-handles-nonpositive-hit-radius.json"
                    "reject-3077-drawing-handles-nonpositive-step.json"
                    "reject-3077-drawing-handles-same-axis-state-key.json"
                    "reject-3077-drawing-handles-too-many.json"
                    // Fuaran-UI Phase 3160 (D79) — retired per-spec visual fields rejected
                    // with §16 invalid-case / wrong-type policy checks in JsonDecode; the pure
                    // structural IDL decoder ignores undeclared members per §2 rule 2 while
                    // schema.json enforces forbidding constraints.
                    "reject-3160-badge-unknown-variant.json"
                    "reject-3160-button-unknown-variant.json"
                    "reject-3160-callout-unknown-tone.json"
                    "reject-3160-fact-invalid-emphasis.json"
                    "reject-3160-heading-unknown-variant.json"
                    // Fuaran-UI Phase 3179 (D80) — Box.themeScope key/value grammar rules
                    // and Embed src XOR srcDoc exclusion are policy rules enforced in
                    // JsonDecode; the pure structural IDL decoder checks wire shapes only.
                    "reject-3179-box-themescope-empty-value.json"
                    "reject-3179-box-themescope-invalid-key.json"
                    "reject-3179-box-themescope-unsafe-angle.json"
                    "reject-3179-box-themescope-unsafe-semicolon.json"
                    "reject-3179-box-themescope-unsafe-url.json"
                    "reject-3179-box-themescope-uppercase-key.json"
                    "reject-3179-embed-both-src-and-srcdoc.json"
                    "reject-3179-embed-missing-source.json"
                    // Fuaran-UI Phase 3180 (D81) — unique BoxKey keys across Box.keyBindings
                    // and finite min < max / positive step bounds on Slider are policy rules
                    // enforced in JsonDecode and PreEmitValidate (FUARAN204/FUARAN205);
                    // the pure structural IDL decoder checks wire shapes only.
                    "reject-3180-box-keybinding-dup-key.json"
                    "reject-3180-slider-min-ge-max.json"
                    "reject-3180-slider-nonfinite-max.json"
                    "reject-3180-slider-step-nonpositive.json"
                    "reject-action-print-with-payload.json"
                    "reject-box-masonry-nonpositive-cols.json"
                    // Phase 3341 (D118) — non-blank ButtonMenuItem label/icon, non-empty menu when
                    // onClick is omitted, and MaxButtonMenuItems = 32 (§21.13) are policy invariants;
                    // the structural IDL decoder checks wire shapes only.
                    "reject-button-menu-blank-icon.json"
                    "reject-button-menu-blank-label.json"
                    "reject-button-menu-empty-without-onclick.json"
                    "reject-button-menu-over-cap.json"
                    "reject-chart-annotation-date-unparseable.json"
                    "reject-chart-annotation-nonfinite.json"
                    "reject-chart-annotation-range-unordered.json"
                    "reject-chart-handle-date-invalid.json"
                    // Fuaran-UI Phase 1537 — Confirm's depth-one bound. The
                    // `reject-expr-col-reference` class exactly, one union over:
                    // an unbounded existential over a recursive structure, since
                    // `Chain` lets a nested `Confirm` sit at any depth inside a
                    // continuation. The generated decoder decodes the whole
                    // shape correctly and has nowhere to state that one arm may
                    // not appear beneath another. Note its SIBLING
                    // `reject-confirm-missing-onconfirm` is deliberately NOT
                    // here: a required member is exactly what structure judges,
                    // so the two fixtures of one phase land on opposite sides of
                    // this line — which is the clearest evidence the seam is
                    // about the KIND of rule and not about the case that carries
                    // it. It joins `schemaInexpressibleRejects` for the same
                    // shared reason the ordered-pair class does.
                    // Phase 2107 — the same bound, reached through a `Choose` arm.
                    "reject-confirm-nested-in-choose.json"
                    "reject-confirm-nested.json"
                    // Phase 3340 (D117) — non-blank / non-`host.` treegrid fields and
                    // `parentKeyField` requiring and differing from `rowKeyField` are policy
                    // invariants; the structural IDL decoder checks wire types only.
                    "reject-datagrid-treegrid-blank-expanded-key.json"
                    "reject-datagrid-treegrid-blank-parent-key.json"
                    "reject-datagrid-treegrid-host-expanded-key.json"
                    "reject-datagrid-treegrid-no-row-key.json"
                    "reject-datagrid-treegrid-same-parent-row-key.json"
                    "reject-daterange-unordered.json"
                    "reject-emptynodeid.json"
                    // Fuaran-UI Phase 1534 — `Binding.Expr`'s two refusals. Both
                    // are shapes structure cannot judge, for a sharper reason
                    // than most entries here: the `col` rule is an unbounded
                    // existential over a recursive expression, and the
                    // unbound-param rule is a cross-field constraint relating
                    // `expr` to this binding's own `params`. No refinement to the
                    // IDL's type language reaches either — `expr` is a `THosted`
                    // slot whose content the generated layer hands to
                    // `Fuaran.Core`'s codec and never decomposes.
                    "reject-expr-col-reference.json"
                    "reject-expr-unbound-param.json"
                    "reject-fieldrule-empty.json"
                    "reject-fieldrule-length-unordered.json"
                    "reject-formfield-near-miss-validation.json"
                    // Phase 3363 (D107) — non-blank field names and `whenEquals` requiring `whenField`
                    // on `CellKindErased.Button` / `ButtonGroupItem` are policy invariants; the
                    // structural IDL decoder validates wire types only.
                    "reject-grid-button-empty-when-field.json"
                    "reject-grid-button-group-blank-disabled-field.json"
                    "reject-grid-button-group-blank-label-field.json"
                    "reject-grid-button-group-when-equals-without-field.json"
                    "reject-grid-button-when-equals-without-field.json"
                    "reject-image-srcset-nonpositive-width.json"
                    // §20.2 rows 1 and 5 (a repeated member, a raw control
                    // character) left this list at the Core 0.38.1 pin (Phase
                    // 2226): Core's parser refuses both itself (fuaran-core
                    // Phase 462 and its raw-control-character rule), so the
                    // structural decoder refuses them before any policy runs —
                    // as rows 3's leading zero and 6 closed at the 0.34.0 pin.
                    // §21.11–§21.12 — Binding and Shape.Group nesting depth bounds.
                    "reject-limit-binding-depth.json"
                    // Fuaran-UI Phase 1662 — §21.8's node bound on the PIPELINE
                    // surface. The `reject-limit-node-depth` class on the
                    // expression axis: a COUNT over a recursive structure,
                    // where the generated layer has no counter and each level
                    // is individually well-shaped. Sharper here than for node
                    // depth, in fact — `expr` / `pred` are `THosted` slots the
                    // generated layer hands to `Fuaran.Core`'s codec whole and
                    // never decomposes, so there is not even a level for it to
                    // count.
                    "reject-limit-expr-nodes-derive.json"
                    "reject-limit-expr-nodes-filter.json"
                    "reject-limit-expr-nodes-transform-bypass.json"
                    "reject-limit-node-depth-errorboundary-fallback.json"
                    "reject-limit-node-depth-switch-case.json"
                    "reject-limit-node-depth.json"
                    // Fuaran-UI Phase 1666 — §21.9's row ceiling, and it lands
                    // beside the two depth bounds for the same reason: §21 is
                    // policy the structural layer deliberately does not model.
                    // The DIFFERENCE worth noting is which of the two lists it
                    // joins. The depth bounds are properties of the walk and so
                    // are also schema-inexpressible; a scalar ceiling is exactly
                    // what Draft 2020-12's `maximum` says, and `schema.json`
                    // carries it — so this fixture is structure-inexpressible and
                    // schema-EXPRESSIBLE, which is the split `staticRows`'
                    // negative column index first drew.
                    "reject-limit-shape-group-depth.json"
                    "reject-limit-skeleton-rows.json"
                    "reject-limit-tree-item-depth.json"
                    // Fuaran-UI Phase 1538 — `Binding.Local`'s two refusals, and
                    // both are the CROSS-FIELD / CASE-RESTRICTION shape rather
                    // than the value-bound one. The generated layer reads
                    // `codec` as a well-typed `Format` and `commitTo` as a
                    // well-typed string, which each is; what it cannot judge is
                    // that only ONE `Format` case has an inverse, and that a
                    // declared commit key and a closure sentinel are
                    // alternatives. Neither is a refinement the IDL's type
                    // language could carry — the first is a restriction on a
                    // shared union reference, the second a relation between two
                    // sibling members — so both land where the `DateRange` pair
                    // and the near misses do.
                    "reject-local-codec-no-inverse.json"
                    "reject-local-oncommit-and-committo.json"
                    // Phase 2591 — the IDL has no refined string type and no list floor, so the
                    // generated decoder reads these well-typed members and the policy decoder
                    // refuses them.
                    "reject-markdown-citation-name-empty.json"
                    "reject-markdown-citation-name-grammar.json"
                    "reject-markdown-citation-name-repeated.json"
                    "reject-markdown-citations-empty.json"
                    "reject-nearmiss-a11y-aria-hidden.json"
                    "reject-nearmiss-a11y-arialabel.json"
                    "reject-nearmiss-a11y-live.json"
                    "reject-nearmiss-a11y-liveregion-case.json"
                    "reject-nearmiss-column-readonly.json"
                    "reject-nearmiss-grid-behaviour-record.json"
                    "reject-nearmiss-grid-current-page.json"
                    // Phase 2902 — the export affordance's near misses: a well-typed boolean
                    // member the generated decoder reads, refused by name by the policy decoder.
                    "reject-nearmiss-grid-downloadable.json"
                    "reject-nearmiss-grid-export.json"
                    "reject-nearmiss-grid-exportable-csv.json"
                    "reject-nearmiss-grid-sortable.json"
                    // Phase 3342 (D119) — non-blank / non-`host.` state keys and
                    // [0.05, 0.95] / `minWeight <= maxWeight` SplitPanel invariants are
                    // policy invariants; the structural IDL decoder checks wire shapes only.
                    "reject-splitpanel-blank-weight-key.json"
                    "reject-splitpanel-bounds-out-of-range.json"
                    "reject-splitpanel-host-collapsed-key.json"
                    "reject-splitpanel-host-weight-key.json"
                    "reject-splitpanel-min-gt-max.json"
                    "reject-switch-case-match-and-when.json"
                    "reject-switch-case-neither.json"
                    // Phase 2592 — likewise: the generated decoder reads a well-typed coordinate
                    // and the policy decoder reads it against the rows.
                    "reject-table-citation-cell-repeated.json"
                    "reject-table-citation-column-jagged.json"
                    "reject-table-citation-column-negative.json"
                    "reject-table-citation-column-range.json"
                    "reject-table-citation-row-negative.json"
                    "reject-table-citation-row-range.json"
                    "reject-table-citations-empty.json"
                    // Phase 2549 (D105) — `rowAction` length is checked against sibling `rows.length`
                    // in the policy decoder; the pure structural IDL decoder checks wire shapes only.
                    "reject-table-row-action-length-mismatch.json"
                    // Phase 3255 — a param's `field` is non-empty, a constraint on a
                    // string's content the structure does not state.
                    "reject-transform-param-empty-field.json"
                    "reject-upload-destination-empty.json"
                    // Fuaran-UI Phase 1548 — the two upload ceilings' POSITIVE
                    // floor, and the value-bound class exactly: the IDL declares
                    // both members `TInt` and has no refined-integer type, so
                    // the generated decoder reads a well-typed integer and
                    // accepts `0`, while the policy decoder applies the floor.
                    // Their WRONG-TYPE siblings are absent from this list on
                    // purpose — a non-integer IS structurally judgeable, and the
                    // generated layer refuses both. Schema-EXPRESSIBLE and
                    // expressed (`minimum: 1` on each slot), so like the srcset
                    // width they stay OUT of `schemaInexpressibleRejects`.
                    "reject-upload-maxbytes-nonpositive.json"
                    "reject-upload-maxfiles-nonpositive.json"
                    "reject-wrongtype-grid-default-sort-column.json"
                    "reject-wrongtype-grid-page-size-zero.json"
                    "reject-wrongtype-static-sort-column.json" ]
                  "the policy-owned residue is exactly the shapes structure cannot judge"
          } ]

// ============================================================================
//  The two decoders' BINDING VOCABULARY, guarded (Phase 1085 dispatch finding).
//
//  `Fuaran.UI.Ops.JsonDecode` is the second decoder in this repo: the
//  hand-written POLICY layer that owns diagnostics, §16 lenient-accept and the
//  reject set, sitting above the IDL-generated structural one. Its binding
//  `$type` dispatch is a hand-maintained arm list, and so is the `expected`
//  vocabulary its unknown-case error advertises. The generated layer's is
//  derived from the IDL. Nothing tied the two together, so a `Binding` case
//  landing in the IDL and not in the hand-written arms — or the reverse — was a
//  change-twice hazard with no guard at all.
//
//  The byte-diff above already compares the two decoders over the `nodes/`
//  family by decoding and RE-ENCODING each fixture. That catches a case the
//  hand-written decoder gets WRONG on a fixture that exercises it. It cannot
//  catch a case no fixture exercises, which is the state every newly-modelled
//  case is in on the day it lands. These probe the vocabulary directly, so no
//  fixture has to exist first.
//
//  Behavioural probes, not source reading: each feeds the hand-written decoder
//  a binding slot carrying the tag and asks what it says. `bindingDispatches`
//  deliberately treats ANY error other than `UNKNOWN_DU_CASE` as "dispatched" —
//  a bare `{"$type":"State"}` is missing its required `key`, and that is the
//  arm answering, which is exactly what is being asked.
// ============================================================================

/// One binding tag in the plainest bare-Binding slot the wire has: a `Metric`'s
/// `value`. No payload fields, so a dispatched arm answers with its own
/// complaint about what is missing and an undispatched one answers
/// `UNKNOWN_DU_CASE`.
let private bindingProbe (typeTag: string) : Result<Node<obj>, JsonDecode.DecodeError> =
    JsonDecode.decodeNodeObj (
        sprintf """{"id":"m","kind":{"$type":"Metric","label":"L","value":{"$type":"%s"}}}""" typeTag
    )

let private unknownDuCase =
    JsonDecode.DecodeErrorCode.toString JsonDecode.DecodeErrorCode.UNKNOWN_DU_CASE

let private bindingDispatches (typeTag: string) : bool =
    match bindingProbe typeTag with
    | Ok _ -> true
    | Error e -> e.Code <> unknownDuCase

/// Every `Binding` case the IDL-generated layer models, by reflection over the
/// generated DU — so a case added to the IDL enters this guard with no edit
/// here, which is the whole point of the guard.
let private generatedBindingCases: string list =
    FSharp.Reflection.FSharpType.GetUnionCases(typeof<Generated.Binding<obj>>)
    |> Array.map _.Name
    |> Array.toList
    |> List.sort

/// The decode-only tags the policy layer adds ABOVE the generated vocabulary —
/// §16 leniencies with no canonical case behind them, so reflection cannot find
/// them. Listed because they must appear in the advertised vocabulary too: a
/// tag the decoder accepts and does not admit to accepting is the same defect
/// as one it advertises and does not accept.
let private lenientOnlyBindingTags = [ "Bound" ]

[<Tests>]
let bindingVocabularyTests =
    testList
        "the two decoders agree about the Binding vocabulary"
        [ test "the probe discriminates — an invented tag IS an unknown DU case" {
              // The control. Every assertion below reads a NEGATIVE result off
              // this probe, so a probe that could never report `UNKNOWN_DU_CASE`
              // would make all of them vacuously green.
              match bindingProbe "NoSuchBindingCaseXyzzy" with
              | Ok _ -> failtest "the hand-written decoder accepted an invented binding tag"
              | Error e ->
                  Expect.equal e.Code unknownDuCase "an invented tag is an unknown DU case"

                  Expect.stringContains
                      e.Path
                      "$type"
                      "the unknown-case error points at the discriminator it could not read"
          }

          test "every Binding case the generated layer models is DISPATCHED by the hand-written decoder" {
              // The change-twice hazard, in the direction it actually runs: a
              // case lands in the IDL, the generated layer re-syncs, and the
              // hand-written policy decoder above it never learns the tag. Until
              // some fixture happened to use it, nothing said so.
              Expect.isNonEmpty generatedBindingCases "reflection found the generated Binding cases"

              let undispatched = generatedBindingCases |> List.filter (bindingDispatches >> not)

              Expect.equal
                  undispatched
                  []
                  "the hand-written decoder has no arm for these Binding cases, which the generated layer models"
          }

          test "the advertised Binding vocabulary names every tag the decoder dispatches" {
              // The other half, and the one that was WRONG when this guard was
              // written. `unknownDuCase`'s `expected` string is hand-maintained
              // beside the arms it describes, so it drifts the moment an arm is
              // added without touching it: `Now` (Phase 765) and `Bound` (the
              // Pilot-5 lenient wave) were both dispatched and both unadvertised.
              //
              // That string is not decoration. It is `ExpectedShape` on the
              // error a host reads when its emission is refused, and the wire
              // spec's conformance harness compares it — so a stale list tells
              // an author their perfectly valid `Now` binding is outside the
              // vocabulary, on the one code path that exists to teach them what
              // the vocabulary is.
              match bindingProbe "NoSuchBindingCaseXyzzy" with
              | Ok _ -> failtest "the hand-written decoder accepted an invented binding tag"
              | Error e ->
                  let advertised = defaultArg e.ExpectedShape ""

                  let dispatchedButUnadvertised =
                      (generatedBindingCases @ lenientOnlyBindingTags)
                      |> List.filter bindingDispatches
                      |> List.filter (fun tag -> not (advertised.Contains tag))
                      |> List.sort

                  Expect.equal
                      dispatchedButUnadvertised
                      []
                      (sprintf "these tags are accepted but absent from the advertised vocabulary '%s'" advertised)
          } ]

// ============================================================================
//  Phase 2040 — the generated decoder as a STRUCTURAL SUBSTRATE.
//
//  The plan was for `JsonDecode` to become a policy layer over the generated
//  `dec*` set: structure from the IDL, judgement (aliases, the §3.6 static
//  unwrap, near-miss sets, limits, didactic sentences) by hand above it. The
//  Phase 672 tests above prove the ACCEPT half of that seam — every `nodes/`
//  fixture and every `lenient/*.expected` fixture round-trips through
//  `Generated.decodeNode` byte-identically. These tests measure the REFUSE
//  half, and it does not hold yet, for two reasons that are facts about the
//  generated layer rather than about the hand-written one:
//
//    1. The generated decoders are `Result.bind` chains — the first defect ends
//       the decode. WIRE_FORMAT §29 asks the node decoder for EVERY independent
//       defect in canonical order, and the corpus pins that list on the
//       `expectedDefects` fixtures below. A substrate that stops at the first
//       defect cannot feed a layer that must report the fifth; the layer above
//       never sees the rest of the document's structure.
//    2. The generated module exposes ONE decode entry, `decodeNode`, over the
//       whole node; every per-spec decoder is `private`, and the file is
//       generated ("do not edit by hand"). Layering family by family needs
//       per-spec entries, which is a generator change, not a change here.
//
//  Both are therefore pinned, so that the moment the generator starts emitting
//  defect-collecting or per-spec decoders these tests go RED and the layering
//  is re-opened on evidence rather than rediscovered.
// ============================================================================

/// The hand-written decoder's spelling of a Core path — `$.kind.fields[0].kind.value`,
/// the corpus's `expectedPath` form — so the two decoders' refusals compare on one axis.
let private dottedPath (path: Fuaran.Core.PathSegment list) : string =
    path
    |> List.fold
        (fun acc segment ->
            match segment with
            | Fuaran.Core.PathSegment.Key key -> acc + "." + key
            | Fuaran.Core.PathSegment.Index i -> acc + "[" + string i + "]")
        "$"

/// Every reject fixture whose manifest entry lists MORE THAN ONE §29 defect —
/// the documents that tell a defect-collecting decoder from a fail-fast one.
/// `(id, input document, expected (code, path) list)`.
let private multiDefectRejectFixtures () : (string * string * (string * string) list) list =
    match corpusRoot () with
    | None -> failtest "wire-format-fixtures/manifest.json not found — the corpus clone is missing"
    | Some root ->
        use manifest =
            JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "manifest.json")))

        manifest.RootElement.GetProperty("fixtures").EnumerateArray()
        |> Seq.choose (fun entry ->
            match entry.TryGetProperty "expectedDefects" with
            | true, defects when defects.GetArrayLength() > 1 ->
                let expected =
                    defects.EnumerateArray()
                    |> Seq.map (fun d -> d.GetProperty("code").GetString(), d.GetProperty("path").GetString())
                    |> Seq.toList

                let input = Path.Combine(root, entry.GetProperty("inputFile").GetString())
                Some(entry.GetProperty("id").GetString(), (File.ReadAllText input).Trim(), expected)
            | _ -> None)
        |> Seq.toList

[<Tests>]
let decoderSubstrateTests =
    testList
        "the generated decoder as a structural substrate (Phase 2040)"
        [ test "the generated module exposes a collecting entry per kind spec, which the policy decoder layers over" {
              // Precondition 2, re-pointed by Phase 2639. F# `private` module
              // bindings compile to non-public methods, so the public static
              // surface of the module is exactly the set a policy layer in another
              // assembly can compose over. Phase 2040 found it was `decodeNode`
              // alone, so no layer could delegate ONE family's structure and keep
              // the rest by hand. Since Phase 2639 the vocabulary requests
              // `SpecDecoders` (Support.fs), so every kind spec has its
              // `decode<Tag>SpecAllWith`, read through a host's
              // `CollectingDecoders`, and `JsonDecode` moves onto them a family at
              // a time. Losing an entry would strand the family that reads it.
              let generatedModule = typeof<Generated.Binding<obj>>.DeclaringType

              Expect.isNotNull generatedModule "the generated types are declared inside the Fuaran.UI.Generated module"

              let publicDecoders =
                  generatedModule.GetMethods(
                      System.Reflection.BindingFlags.Public ||| System.Reflection.BindingFlags.Static
                  )
                  |> Array.map _.Name
                  |> Set.ofArray

              let specs =
                  typeof<Generated.CollectingDecoders>.GetProperties()
                  |> Array.map _.Name
                  // `FilterSpec` (Filters' chips) and `ChartSeriesSpec` (a Chart's
                  // series) are records a kind holds, not kind specs, so neither
                  // has a per-kind entry.
                  |> Array.filter (fun name ->
                      name.EndsWith "Spec" && name <> "FilterSpec" && name <> "ChartSeriesSpec")

              Expect.isNonEmpty specs "the collecting record holds a field per kind spec"

              for spec in specs do
                  Expect.contains
                      publicDecoders
                      ("decode" + spec + "AllWith")
                      (sprintf "the generated layer exposes %s's collecting entry over a host's record" spec)

              Expect.contains publicDecoders "decodeNodeJsonAllWith" "the whole node's collecting entry"
          }

          test "the generated decoder stops at the first defect where §29 asks for every one" {
              // Precondition 1. The hand-written decoder reports the whole canonical
              // list (the control leg — `Corpus.fs` asserts the same list, so a
              // disagreement here is a corpus or manifest problem, not a seam one);
              // the generated decoder's refusal is a single `DecodeError` by type,
              // so on every one of these documents it can name at most one of the
              // defects the corpus requires. The fixture set is read from the
              // manifest, not listed here, so a new multi-defect fixture joins the
              // measurement without an edit.
              let fixtures = multiDefectRejectFixtures ()

              Expect.isGreaterThan
                  fixtures.Length
                  1
                  "the corpus carries multi-defect reject fixtures — the §29 contract has teeth only through them"

              let handShortfalls =
                  fixtures
                  |> List.choose (fun (id, json, expected) ->
                      match JsonDecode.decodeNodeObjWithDefects Fuaran.UI.KindPolicy.DecodePolicy.admitAll json with
                      | Ok _ -> Some(id, "hand-written decoder ACCEPTED a reject fixture")
                      | Error defects ->
                          let reported = defects |> List.map (fun d -> d.Code, d.Path)

                          if reported = expected then
                              None
                          else
                              Some(
                                  id,
                                  sprintf "hand-written defects %A differ from the manifest's %A" reported expected
                              ))

              Expect.isEmpty
                  handShortfalls
                  "the hand-written decoder reports the §29 list on every multi-defect fixture"

              let generatedAccepted =
                  fixtures
                  |> List.choose (fun (id, json, _) ->
                      match Generated.decodeNode json with
                      | Ok _ -> Some id
                      | Error _ -> None)

              Expect.isEmpty generatedAccepted "the generated decoder refuses every multi-defect reject fixture"

              // What the single defect IS matters for the layering too: were the
              // generated refusal always the §29 HEAD, a layer could at least keep
              // `expectedPath` (the first entry) while losing the tail. Measured,
              // it is not, on four of the eleven: three are VALUE judgements the
              // hand decoder makes one member deeper than any structural decoder
              // can (a colour literal that is not `#rrggbb`, a rating `max` of zero,
              // a closed token set with no suggestions — refused at the member,
              // where the generated decoder refuses the whole field kind), and one
              // is ORDER (`map` keys visited in document order where §29 sorts them
              // ordinally). The residue is NAMED, not counted, so a fixture moving
              // between buckets — or the generated head starting to agree — is
              // visible rather than absorbed.
              let headDiffers =
                  fixtures
                  |> List.choose (fun (id, json, expected) ->
                      match Generated.decodeNode json with
                      | Error e when dottedPath e.Path <> snd (List.head expected) ->
                          Some(id, dottedPath e.Path, snd (List.head expected))
                      | _ -> None)
                  |> List.sortBy (fun (id, _, _) -> id)

              Expect.equal
                  (headDiffers |> List.map (fun (id, _, _) -> id))
                  [ "reject-color-value-not-hex"
                    "reject-multi-map-key-order"
                    "reject-rating-max-zero"
                    "reject-tokens-closed-without-suggestions" ]
                  (sprintf "generated first defect vs §29 head moved (id, generated, expected): %A" headDiffers)
          } ]

// ============================================================================
//  Phase 2127 — the collecting derivation, requested against THIS vocabulary.
//
//  fuaran-core#377 made the generator emit public, per-spec, defect-COLLECTING
//  decoders (`Derivation.SpecDecoders`, opt-in), and the pinned Core carries
//  it. Requested here, the emission does not COMPILE, so the layering 2040
//  deferred stays blocked one step later than 2040 measured.
//
//  The cause is the vocabulary's `TFn` placeholder for `Binding.Local.parse`
//  (`Vocabulary.fs`, and through it `idl.json`, which the specification
//  repository publishes): it is a text snippet naming `decT`, the parameter the
//  SHORT-CIRCUITING emitter gives the type-parameter decoder of
//  `decBinding<'T>`. The collecting emitter names that parameter `colT` and binds
//  no `decT`, so the snippet is unbound in `colBinding`'s `Local` arm (FS0039).
//  The two remedies are both outside this repository's own act: the generator
//  binds the short-circuiting name in a collecting decoder (fuaran-core#460, the
//  route taken), or the placeholder stops naming an emitter local, which changes
//  the published `idl.json`.
//
//  Measured with that one token patched by hand (never committed), over every
//  node-decoder corpus fixture: all 248 `nodes/` fixtures decode byte-identically;
//  107 of 165 `reject/` fixtures give the hand decoder's exact path list with the
//  codes mapping one to one; 40 rejects are ACCEPTED by the structural decoder
//  (relational and value checks, near-miss sets, limits — the policy's work);
//  16 report a different head, six of them because `JVal` has no null and Core's
//  parser refuses the whole document at `$`; 42 of 79 `lenient/` documents are
//  refused (aliases — the policy's work). So the substrate is close enough to
//  layer on, once it compiles here.
//
//  The test went RED when the blocker cleared — the collecting section started
//  binding `decT` — which was the signal to re-open the layering (2040.t3/t4)
//  on this evidence.
//
//  Phase 2255 (2026-10-17) re-checked the blocker and found it cleared in Core
//  but not here. fuaran-core#460 shipped (Core commit 3cbed31): the collecting
//  emitter now binds `let dec<V> (__j: JVal) = cFirst (col<V> __j)` per type
//  parameter, so the placeholder compiles unchanged. The first Core release
//  carrying it is v0.38.1, and this tier pins 0.36.0 under a recorded
//  `cohort-lag(0.38.1)` (`Directory.Packages.props`; `docs/DECISIONS.md` D19:
//  the raise is not a pin edit). So this test is GREEN on purpose until that
//  raise lands; the raise turns it red, and the red is fuaran#2255's start
//  signal. Do not raise the pin to make it red, and do not delete it to land
//  the layering: replace it with the layering's parity tests (2255's last task).
//
//  Phase 2226 (2026-10-18) raised the pin to Core 0.38.1 and the test went red
//  exactly as designed. It now pins the CLEARED state: the placeholder still
//  names `decT` and the collecting decoders bind it, so fuaran#2255 can start;
//  a Core that stopped binding it would red here again.
//
//  Phase 2255 (2026-10-19) started and found the layering blocked one step
//  further (the list below this one), so this test is KEPT: the binding it pins
//  is still a precondition of any layering. It is replaced by parity tests when
//  the layered decoder exists, not before.
// ============================================================================

/// The generated module with `extra` requested beside the vocabulary's own
/// derivations, emitted in-process from the vocabulary: what `Generated.fs`
/// would become if the request were made, without making it.
let private emitWith (extra: Derivation list) : string =
    let idl = Fuaran.Core.Idl.Artifact.canonicalise Fuaran.UI.Vocabulary.uiIdl

    let checkedIdl =
        match Fuaran.Core.Idl.Declare.check idl with
        | Ok checkedIdl -> checkedIdl
        | Error faults -> failtestf "the declaration check refused the vocabulary: %A" faults

    match
        Fuaran.Core.Idl.Gen.fsharpModuleDerived
            Fuaran.UI.VocabularySupport.support
            (Fuaran.UI.VocabularySupport.derivations @ extra)
            "Fuaran.UI.Generated"
            checkedIdl
            (idl.Kinds |> List.map _.Tag)
    with
    | Ok text -> text
    | Error e -> failtestf "the generator refused %A for this vocabulary: %A" extra e

/// The collecting section of the module emitted with `SpecDecoders` requested.
let private collectingSection () : string =
    let emitted = emitWith [ Derivation.SpecDecoders ]
    let banner = emitted.IndexOf "COLLECTING DECODERS"
    Expect.isGreaterThan banner 0 "the collecting section is emitted when SpecDecoders is requested"
    // Since Core 0.41.0 the record of overridable decoders is declared ahead of the banner.
    let record = emitted.IndexOf "type CollectingDecoders ="
    emitted.Substring(if record > 0 then min record banner else banner)

[<Tests>]
let collectingDerivationTests =
    testList
        "the collecting derivation against this vocabulary (Phase 2127)"
        [ test "the collecting decoders name a short-circuiting local the vocabulary's placeholder needs" {
              let collecting = collectingSection ()

              Expect.stringContains
                  collecting
                  "identityParse (decT"
                  "the Local.parse placeholder no longer names `decT` inside the collecting decoders — re-open the layering (the pin now carries fuaran-core#460, Core >= 0.38.1)"

              Expect.isTrue
                  (collecting.Contains "let decT")
                  "the collecting decoders no longer bind `decT` (fuaran-core#460's binding, Core >= 0.38.1) — the placeholder is unbound again, so the layering fuaran#2255 builds does not compile"
          } ]

// ============================================================================
//  Phase 2255 — the collecting decoders are CLOSED over the types a host
//  overrides, so the layering the phase was cut for cannot start.
//
//  With fuaran-core#460 in the pin, the collecting derivation compiles here
//  unpatched (requested, regenerated and built on 2026-10-19; `idl.json`
//  unchanged). Measured then over the corpus's node-decoder fixtures,
//  `Generated.decodeNodeAll` against `JsonDecode.decodeNodeObjWithDefects`:
//  `nodes/` 249 of 249 decode to the same canonical bytes; `lenient/` 40 of 83
//  agree and 43 are refused (aliases and readings that are policy); `reject/`
//  109 of 166 give the same path list, 1 the same head, 1 the same set in
//  another order, 16 a different head, and 39 are ACCEPTED (relational and
//  value checks, limits, near-miss sets). The substrate is close.
//
//  It is not layerable, and the reason is the shape of the emission rather than
//  any count. A public collecting entry (`decode<Spec>All`) takes the value and
//  nothing else, and decodes every type nested in it through the generator's
//  own PRIVATE decoders: a container's children through `colNode`, a text
//  through `colTextSource`, a handler through `colAction`, a binding through
//  `colBinding`. So the hand decoder cannot delegate one family's structure:
//  every subtree beneath that family would be decoded with none of the policy
//  (aliases, the null reading, the §3.6 unwrap, the relational checks, the
//  sentences), and 24 of the 100 divergences above sit in a NESTED node, where
//  no family-level wrapper can reach them. A pre-pass that rewrote the
//  document first would have to know each position's type to apply a
//  position-dependent rule, which is a second structural decoder.
//
//  The remedy is the generator's: collecting decoders open at the types a host
//  overrides (a host-supplied decoder at each position of an overridden type,
//  as the TypeScript host's table-driven decoder takes one override entry per
//  member). These tests go RED when the emission changes shape at either
//  point, which is the signal to re-open the layering (fuaran#2255's deferred
//  tasks) on the measurement above.
//
//  RE-OPENED at the Core 0.40.2 raise (Phase 2286, 2026-10-22): the second test
//  went red as designed. Core Phase 541 reads every node, non-generic union,
//  record and kind spec through ONE record of decoders, `CollectingDecoders`,
//  threaded to every depth (`cList (__ov.Node __ov)` for a container's
//  children), so a host's decoder at a type applies wherever that type nests.
//  Each public entry has a `decode<Spec>AllWith` twin that takes a host's
//  record, so the first test here (every entry takes the value alone) was
//  retired by Phase 2420 as obsolete. The test left pins the OPEN shape.
//  Phase 2344 took up the layering on it and found the next closed positions
//  (the list below this one), which Core 0.41.0 opened.
// ============================================================================

[<Tests>]
let closedCollectingDecoderTests =
    testList
        "the collecting decoders and the types a host overrides (Phase 2255; open since the Core 0.40.2 raise, Phase 2286)"
        [ test "a container's collecting decoder reads its nested types through the CollectingDecoders record" {
              let collecting = collectingSection ()

              for opened in
                  [ "type CollectingDecoders ="
                    "and private colNode (__ov: CollectingDecoders) (j: JVal)"
                    "let __c0 = cReqAt __ov __holder j \"children\" __fs (cList (__ov.Node __ov))"
                    "let collectingDecoders: CollectingDecoders =" ] do
                  Expect.stringContains
                      collecting
                      opened
                      "the collecting decoders no longer thread a host-replaceable record of decoders to every depth (Core Phase 541), so a host's decoder at a nested type is unreachable again: the layering fuaran#2255 can build on is closed"

              Expect.isFalse
                  (collecting.Contains "(cList colNode)")
                  "a container's children are read through a private decoder again, past any host override"
          }

          // The AiTools binding-slot table waits on the same generator, for a
          // different request: `SlotsOf "Binding"` (see `VocabularySupport.derivations`)
          // still emits an unannotated `ofKind`, which this tier's nullness
          // checking refuses (FS3261), at the pinned Core 0.38.1 as at Core's
          // main on 2026-10-19. When the emission changes, request it, build,
          // and read the slot table from `slotsOfBinding`.
          test "the binding-slot enumeration is still emitted with an unannotated ofKind" {
              let emitted = emitWith [ Derivation.SlotsOf "Binding" ]

              let at =
                  emitted.IndexOf "let slotsOfBinding (n: Node<'Msg>) : (string * obj) list ="

              Expect.isGreaterThan at 0 "the binding-slot enumeration is emitted when SlotsOf is requested"

              Expect.stringContains
                  (emitted.Substring at)
                  "\n    let ofKind =\n"
                  "the generator changed the binding-slot enumeration: request SlotsOf \"Binding\", build with nullness checking on, and read the AiTools slot table from slotsOfBinding (fuaran#2255's deferred task)"
          } ]

// ============================================================================
//  Phase 2344 found the record closed at the positions this decoder applies
//  policy per TYPE; Phase 2420 (Core 0.41.0, fuaran-core#562, Core D230) found
//  them open, and these tests pin the OPEN shape.
//
//  At Core 0.40.2 `CollectingDecoders` had a field per node, non-generic union,
//  record and kind spec only. Every kind spec read its enumeration, JSON scalar
//  and `Binding` members past the record, through the generator's private
//  `dec<Enum>`, `dStr` / `dInt` / `dFloat` / `dBool` and `colBinding`, and the
//  collecting decoders' `JVal` input had no null. Those are where this decoder
//  applies its policy per type: the §3.6 static unwrap in every scalar read (the
//  integer slot also admits an integral float), each enumeration's lenient
//  aliases, the `Binding` readings and checks, and the position-dependent null
//  reading. fuaran#2344 pinned that closure in three tests, which went red at the
//  0.41.0 raise as designed.
//
//  At Core 0.41.0 the record holds one field per enumeration the selection
//  reaches, `String` / `Int` / `Float` / `Bool`, the generic seam `Binding`
//  (one object whose `Decode<'T>` takes the record and the argument decoder, so
//  one host decoder covers every instantiation at every depth), and `Absent`,
//  asked at every declared member an object does not carry, with the holder's F#
//  name and the member's key; a host that reads member nulls itself (through
//  Core's token reader) answers each one there by its position. Every member is
//  read through the record.
//
//  Measured on 2026-11-08 at 0.41.0 over every node-decoder corpus fixture (589),
//  `Generated.decodeNodeAll` against `JsonDecode.decodeNodeObjWithDefects`:
//  `nodes/` 279 of 279 identical bytes; `lenient/` 43 of 91 identical, 1 with
//  other bytes, 47 refused; `reject/` 146 of 219 the same path list, 1 the same
//  head, 1 the same set, 17 another head, 54 accepted. With a first policy at the
//  new fields alone (the static unwrap at the four scalars, the integral float at
//  `Int`, member nulls read as absent) the divergences fall from 121 to 116. What
//  remains is the policy this decoder carries by hand at those hooks and at the
//  records (aliases, relational and value checks, limits, near-miss member sets,
//  the sentences), which the layering moves onto the record family by family.
//
//  These tests go RED if a Core release closes one of those positions again.
// ============================================================================

/// The field names of the emitted `CollectingDecoders` record.
let private collectingRecordFields () : string list =
    let collecting = collectingSection ()
    let at = collecting.IndexOf "type CollectingDecoders ="
    Expect.isGreaterThanOrEqual at 0 "the collecting decoders' record is emitted"

    collecting.Substring(at).Split '\n'
    |> Array.skip 1
    |> Array.takeWhile (fun line -> line.Trim() <> "")
    |> Array.choose (fun line ->
        let m =
            System.Text.RegularExpressions.Regex.Match(line, @"^\s*\{?\s*(\w+): (CollectingDecoders ->|Collecting\w+)")

        if m.Success then Some m.Groups.[1].Value else None)
    |> List.ofArray

[<Tests>]
let policyPositionTests =
    testList
        "the collecting decoders and the positions this decoder's policy needs (Phase 2344; open since the Core 0.41.0 raise, Phase 2420)"
        [ test "the record reaches nodes, records and the non-generic unions" {
              let fields = collectingRecordFields ()

              for reached in
                  [ "Node"
                    "Action"
                    "TextSource"
                    "FormFieldKind"
                    "Accessibility"
                    "MetricSpec" ] do
                  Expect.contains fields reached "the record no longer reaches a type the layering needs it to reach"
          }

          test "the record holds a field at every enumeration, each JSON scalar, the generic Binding and Absent" {
              let fields = collectingRecordFields () |> Set.ofList

              let enums = Fuaran.UI.Vocabulary.uiIdl.Enums |> List.map _.Name |> Set.ofList

              Expect.isGreaterThan enums.Count 40 "the vocabulary's enumerations are read"

              let closed =
                  Set.difference
                      (Set.union enums (set [ "String"; "Int"; "Float"; "Bool"; "Binding"; "Absent" ]))
                      fields

              Expect.isEmpty
                  closed
                  (sprintf
                      "the collecting decoders no longer take a host decoder at %A, a position where this decoder's per-type policy sits (fuaran#2344's finding, opened by Core D230): the layering cannot keep its verdict there"
                      closed)
          }

          test "a kind spec reads its enumeration, scalar and Binding members through the record" {
              let collecting = collectingSection ()

              let at =
                  collecting.IndexOf "and private colMetricSpec (__ov: CollectingDecoders) (j: JVal)"

              Expect.isGreaterThan at 0 "the Metric spec's collecting decoder is emitted"
              let metric = collecting.Substring(at, collecting.IndexOf("\n\n", at) - at)

              for read in
                  // Since Core 0.43.0 (Phase 635) a generic seam's Decode takes each argument's
                  // instantiation witness after its decoder.
                  [ "cReqAt __ov __holder j \"value\" __fs (fun __j -> __ov.Binding.Decode(__ov, (__ov.Float __ov), Instantiation.Float(id, id), __j))"
                    "cDefAt __ov __holder j \"trendPolarity\" __fs (__ov.TrendPolarity __ov) (TrendPolarity.HigherIsBetter)"
                    "cOptAt __ov __holder j \"icon\" __fs (__ov.String __ov)" ] do
                  Expect.stringContains
                      metric
                      read
                      "a kind spec's Binding, enumeration or scalar member is read past the record again, so a host's policy there is unreachable (fuaran#2344's finding)"

              for privateRead in [ "colBinding __ov"; "decTrendPolarity"; "dStr" ] do
                  Expect.isFalse
                      (metric.Contains privateRead)
                      (sprintf "the Metric spec reads a member through the private %s again" privateRead)
          } ]

// ============================================================================
//  WIRE_FORMAT §20.1, CLOSED (Phase 2286): the two entry points are one parser.
//
//  Until Phase 2286 the policy decoder carried a JSON parser of its own and the
//  generated structural layer read through the substrate's, with a different
//  accept set; `policyOwned` above was where this host DECLARED the divergence,
//  per §20.1 rule 2. The policy decoder now parses through Core's token reader
//  (`Reader.read`) under the wire's limits, so the declaration is retired and
//  these tests state what replaced it: the two entry points AGREE.
//
//   - on every §20.2 row the corpus pins as a refusal (`reject/reject-json-*`,
//     rows 1-7, and the §2 rule 5 integer past 2^53), both refuse as malformed;
//   - on each §21 JSON-level bound at and past its value, the policy parse under
//     a limits record answers exactly as Core's own parse does under it: the
//     same code and the same path. The vectors are Core's `conformance/decode/`
//     `limit-*` family, which declare their limits record, restated here by name
//     because no package carries the family's file.
//
//  A second parser returning to the policy decoder would have to reproduce every
//  one of these answers to stay green; one that does not fails here by name.
// ============================================================================

/// Core's answer for a text under a limits record: `None` when it reads, else the
/// refusal's code (in this decoder's spelling) and path.
let private coreParse (limits: Fuaran.Core.JsonLimits) (text: string) : (string * string) option =
    match
        Fuaran.Core.Decoder.parse
            { Fuaran.Core.ReadOptions.strict with
                Limits = limits }
            text
    with
    | Ok _ -> None
    | Error e ->
        let code =
            match e.Code with
            | Fuaran.Core.DecodeCode.InvalidJson -> "INVALID_JSON"
            | Fuaran.Core.DecodeCode.LimitExceeded -> "LIMIT_EXCEEDED"
            | other -> sprintf "%A" other

        Some(code, dottedPath e.Path)

/// The policy decoder's parse under the same record.
let private policyParse (limits: Fuaran.Core.JsonLimits) (text: string) : (string * string) option =
    match JsonDecode.tryParseUnder limits text with
    | Ok() -> None
    | Error(code, path, _) -> Some(JsonDecode.DecodeErrorCode.toString code, path)

let private limitsOf (depth: int) (stringLength: int) (arrayLength: int) (objectMembers: int) (documentBytes: int) =
    ({ MaxDepth = depth
       MaxStringLength = stringLength
       MaxArrayLength = arrayLength
       MaxObjectMembers = objectMembers
       MaxDocumentBytes = documentBytes }
    : Fuaran.Core.JsonLimits)

/// Core's `limit-*` decode vectors: (name, limits, input).
let private coreLimitVectors: (string * Fuaran.Core.JsonLimits * string) list =
    [ "limit-depth-at-max", limitsOf 2 1024 1024 1024 65536, "[[1]]"
      "limit-depth-past", limitsOf 2 1024 1024 1024 65536, "[[[1]]]"
      "limit-string-length-at-max", limitsOf 512 3 1024 1024 65536, "\"abc\""
      "limit-string-length-past", limitsOf 512 3 1024 1024 65536, "\"abcd\""
      "limit-string-length-astral-at-max", limitsOf 512 3 1024 1024 65536, "\"\U0001F600\U0001F600\U0001F600\""
      "limit-string-length-astral-past", limitsOf 512 3 1024 1024 65536, "\"\U0001F600\U0001F600\U0001F600\U0001F600\""
      "limit-string-length-in-a-key", limitsOf 512 3 1024 1024 65536, "{\"abcd\":1}"
      "limit-string-length-nested", limitsOf 512 3 1024 1024 65536, "{\"a\":[\"abcd\"]}"
      "limit-array-length-at-max", limitsOf 512 1024 2 1024 65536, "[1,2]"
      "limit-array-length-past", limitsOf 512 1024 2 1024 65536, "[1,2,3]"
      "limit-array-length-nested", limitsOf 512 1024 2 1024 65536, "{\"a\":[1,2,3]}"
      "limit-object-members-at-max", limitsOf 512 1024 1024 2 65536, "{\"a\":1,\"b\":2}"
      "limit-object-members-past", limitsOf 512 1024 1024 2 65536, "{\"a\":1,\"b\":2,\"c\":3}"
      "limit-document-bytes-at-max", limitsOf 512 1024 1024 1024 5, "\"\u65e5\""
      "limit-document-bytes-past", limitsOf 512 1024 1024 1024 4, "\"\u65e5\""
      "limit-breach-before-malformed-text", limitsOf 512 1024 2 1024 65536, "[1,2,3"
      "limit-malformed-text-before-breach", limitsOf 512 1024 2 1024 65536, "[1,%,3,4]" ]

[<Tests>]
let parseAgreementTests =
    testList
        "WIRE_FORMAT §20.1 closed - the policy decoder and the structural layer are one parser (Phase 2286)"
        [ test "every §20.2 row the corpus pins as a refusal is refused as malformed by BOTH entry points" {
              let rows = familyFixtures "reject" "reject-json-*.json"

              Expect.isGreaterThanOrEqual
                  rows.Length
                  12
                  "the corpus carries the §20.2 row fixtures (reject/reject-json-*) — is the corpus clone present?"

              for (name, json) in rows do
                  match JsonDecode.decodeNode json with
                  | Ok _ -> failtestf "%s: the policy decoder accepted a §20.2 refusal" name
                  | Error e -> Expect.equal e.Code "INVALID_JSON" (sprintf "%s: the policy decoder's class" name)

                  match Generated.decodeNode json with
                  | Ok _ -> failtestf "%s: the structural layer accepted a §20.2 refusal" name
                  | Error e ->
                      Expect.equal
                          e.Code
                          Fuaran.Core.DecodeCode.InvalidJson
                          (sprintf "%s: the structural layer's class" name)
          }

          test "each §21 JSON-level bound, at and past its value, is answered identically by both parses" {
              for (name, limits, input) in coreLimitVectors do
                  Expect.equal
                      (policyParse limits input)
                      (coreParse limits input)
                      (sprintf "%s: the policy parse and Core's parse disagree" name)
          }

          test "under the wire's own limits the two parses agree at and past MaxJsonDepth" {
              let wire =
                  limitsOf
                      WireLimits.MaxJsonDepth
                      WireLimits.MaxStringLength
                      WireLimits.MaxArrayLength
                      WireLimits.MaxArrayLength
                      WireLimits.MaxDocumentBytes

              for depth in [ WireLimits.MaxJsonDepth; WireLimits.MaxJsonDepth + 1 ] do
                  let text = String.replicate depth "[" + String.replicate depth "]"

                  Expect.equal
                      (policyParse wire text)
                      (coreParse wire text)
                      (sprintf "%d nested arrays: the two parses disagree" depth)

              let past = WireLimits.MaxJsonDepth + 1

              Expect.equal
                  (policyParse wire (String.replicate past "[" + String.replicate past "]"))
                  (Some("LIMIT_EXCEEDED", "$" + String.replicate WireLimits.MaxJsonDepth "[0]"))
                  "a depth breach is LIMIT_EXCEEDED at the breach's path (§21.2 rule 2)"
          } ]

// ============================================================================
//  Phase 2640 — the generated witness pair, certified against the hand pair.
//
//  The vocabulary declares its keyed node slots (`IdlField.Keyed`, Core Phase
//  494): `ErrorBoundary.child` / `.fallback` and `Switch.default` are ARMS the
//  kind holds by name, never an ordered child list the structural ops edit. With
//  `Derivation.KeyedPositions` requested, the generator emits `keyedChildren` /
//  `keyedWitness` over every position the vocabulary declares outside
//  `children` — those arms, each `Switch` case's child, slot arguments, and the
//  envelope's `fallback` and `state` alternatives.
//
//  Two things are pinned here:
//   - Core's `witnessPairLawsAt` holds the generated pair (`Generated.nodeWitness`
//     / `keyedWitness`) to `Introspect`'s hand pair: the same structural children
//     at every node, and the same ids over the keyed walk. The hand pair is the
//     PRODUCTION one; only its id type is re-spelt (`NodeId` -> the wire string),
//     because the generated layer keys nodes by the bare string.
//   - the declaration agrees with the hand walk: every kind slot the hand walk
//     visits as an arm is declared `Keyed`, and every one it visits as an ordered
//     child is not. Read off the corpus, so a new kind's slot is reached without
//     a list here to update; each direction has its own falsifier.
// ============================================================================

module private WitnessPair =

    module CoreConf = Fuaran.Core.Conformance
    module CoreRng = Fuaran.Core.ConfRng

    let family = "Conformance.witnessPairLawsAt"

    /// The id witness over the wire string the generated layer keys nodes by.
    let idw: Fuaran.Core.IdWitness<string> =
        { ToString = id
          OfString = id
          Equals = (=) }

    /// `Introspect.nodeWitness`, its id re-spelt as the wire string. Every lens is the production one.
    let handNodes: Fuaran.Core.NodeWitness<Node<obj>, string> =
        { Id = fun n -> n.Id
          KindTag = Introspect.nodeWitness.KindTag
          Children = Introspect.nodeWitness.Children
          ReplaceChildren = Introspect.nodeWitness.ReplaceChildren }

    /// `Introspect.keyedWitness`, its id re-spelt as the wire string. Every lens is the production one.
    let handKeyed: Fuaran.Core.KeyedWitness<Node<obj>, string> =
        let k: Fuaran.Core.KeyedWitness<Node<obj>, NodeId> = Introspect.keyedWitness

        { Surface = k.Surface
          KeyedChildren = k.KeyedChildren
          ReplaceKeyedChildren = k.ReplaceKeyedChildren
          PlaceKeyedChild = fun n id -> k.PlaceKeyedChild n (NodeId id)
          IdsUnique = k.IdsUnique }

    let private md (id: string) : Node<obj> = Fuaran.markdown id "x"

    /// Trees holding every position class the hand walk distinguishes: ordered containers and a
    /// fragment body (structural), error-boundary and switch arms and slot arguments (keyed by the
    /// kind), and the envelope's `fallback` / `state` alternatives (keyed by the envelope). Ids are
    /// fresh across the whole tree, so a drawn tree is lawful.
    let private genTree (rng: CoreRng.T) : Node<obj> * CoreRng.T =
        let mutable counter = 0
        let mutable r = rng

        let fresh () =
            counter <- counter + 1
            sprintf "w%d" counter

        let roll n =
            let v, r' = CoreRng.intBelow n r
            r <- r'
            v

        let dress (node: Node<obj>) =
            match roll 5 with
            | 0
            | 1 -> node
            | 2 -> node |> Node.onEmpty (md (fresh ()))
            | 3 -> node |> Node.onLoading (md (fresh ())) |> Node.onEmpty (md (fresh ()))
            | _ ->
                { node with
                    Fallback = Some(md (fresh ())) }

        /// A slot-argument bag of 0..2 entries, one value argument among them.
        let args (sub: unit -> Node<obj>) =
            let bag =
                Map.ofList
                    [ for i in 1 .. roll 3 ->
                          sprintf "s%d" i,
                          (if i = 2 then
                               FragmentArg.Int i
                           else
                               FragmentArg.SlotArg(sub ())) ]

            if Map.isEmpty bag then None else Some bag

        let rec build depth : Node<obj> =
            let nid = fresh ()
            let sub () = build (depth - 1)

            let node =
                match roll (if depth <= 0 then 1 else 7) with
                | 0 -> md nid
                | 1 -> Generated.mkBox nid [ for _ in 1 .. roll 3 -> sub () ] BoxLayout.Auto
                | 2 -> Generated.mkErrorBoundary nid (sub ()) (sub ())
                | 3 ->
                    let cases =
                        [ for i in 1 .. roll 3 ->
                              ({ Child = sub ()
                                 Match = Some(string i)
                                 When = None }
                              : SwitchCase<obj>) ]

                    Generated.mkSwitch nid cases (sub ()) "tab"
                | 4 -> Generated.mkFragmentDecl nid (sub ()) "frag"
                | 5 ->
                    let n: Node<obj> = Generated.mkFragmentRef nid "frag"

                    match n.Kind with
                    | NodeKind.FragmentRef s ->
                        { n with
                            Kind = NodeKind.FragmentRef { s with Args = args sub } }
                    | _ -> n
                | _ ->
                    let n: Node<obj> =
                        Generated.mkMount
                            nid
                            []
                            { Direction = ChannelDirection.OutOnly
                              MessageShape = None }
                            "guest"

                    match n.Kind with
                    | NodeKind.Mount s ->
                        { n with
                            Kind = NodeKind.Mount { s with Inputs = args sub } }
                    | _ -> n

            dress node

        let rootId = fresh ()

        let root =
            Generated.mkBox rootId [ for _ in 1 .. 1 + roll 3 -> build 3 ] BoxLayout.Auto

        root, r

    let private genFresh (existing: Set<string>) (rng: CoreRng.T) : Node<obj> * CoreRng.T =
        let mutable r = rng

        let rec pick () =
            let v, r' = CoreRng.next r
            r <- r'
            let id = sprintf "f%d" (v % 100000)
            if existing.Contains id then pick () else id

        md (pick ()), r

    let opGen: Fuaran.Core.OpGen<Node<obj>, string> =
        { Tree = genTree
          FreshNode = genFresh
          CanHold = Some(fun n -> Introspect.getChildren n.Kind |> Option.isSome) }

    let seed = 20261110
    let iterations = 200

    /// The family over the generated pair and a hand pair.
    let run
        (hNodes: Fuaran.Core.NodeWitness<Node<obj>, string>)
        (hKeyed: Fuaran.Core.KeyedWitness<Node<obj>, string>)
        (n: int)
        =
        CoreConf.witnessPairLawsAt Generated.nodeWitness Generated.keyedWitness hNodes hKeyed idw opGen seed n

    /// The enumeration the declaration retires on the generated side: the arms listed as ORDERED
    /// children, as the generated `children` listed them before the vocabulary declared them keyed.
    let staleNodes: Fuaran.Core.NodeWitness<Node<obj>, string> =
        { handNodes with
            Children =
                fun n ->
                    match n.Kind with
                    | NodeKind.ErrorBoundary s -> [ s.Child; s.Fallback ]
                    | NodeKind.Switch s -> [ s.Default ]
                    | _ -> handNodes.Children n }

    /// The keyed walk with those arms taken out, so the pair still reaches every id once.
    let staleKeyed: Fuaran.Core.KeyedWitness<Node<obj>, string> =
        { handKeyed with
            KeyedChildren =
                fun n ->
                    let moved = staleNodes.Children n |> List.map _.Id |> Set.ofList
                    handKeyed.KeyedChildren n |> List.filter (fun k -> not (moved.Contains k.Id)) }

    let failed (results: Fuaran.Core.LawResult list) =
        results
        |> List.filter (fun r -> not r.Passed)
        |> List.map (fun r -> r.Law, r.Counterexample)

    // ---- the declaration against the hand walk ----

    /// Every (kind, field) a kind declares as a node or node list it always carries — the slots
    /// `Keyed` may mark (Core's `Declare.errors` refuses it anywhere else) — with its marker.
    let declaredSlots (idl: Fuaran.Core.Idl.Idl) : Map<string * string, bool> =
        idl.Kinds
        |> List.collect (fun k ->
            k.Fields
            |> List.choose (fun f ->
                match f.Type, f.Opt with
                | Fuaran.Core.Idl.TNode, Fuaran.Core.Idl.Required
                | Fuaran.Core.Idl.TList Fuaran.Core.Idl.TNode, Fuaran.Core.Idl.Required ->
                    Some((k.Tag, f.Name), f.Keyed)
                | _ -> None))
        |> Map.ofList

    /// What the hand walk says of each kind slot it visits under `roots`: `true` where it holds the
    /// slot keyed (an arm), `false` where it holds it as an ordered child. A label names a kind's
    /// own field when it is `<Kind>.<field>`, optionally indexed (`Box.children[0]`); a nested
    /// record's slot (`Switch.cases[0].child`) and a map entry (`FragmentRef.args[k]`) name no
    /// field the kind declares as a node, and `keyedMismatches` reads only declared keys.
    let observedSlots (roots: Node<obj> list) : Map<string * string, bool> =
        let label = System.Text.RegularExpressions.Regex(@"^([A-Z]\w*)\.(\w+)(\[\d+\])?$")

        let rec walk (acc: Map<string * string, bool>) (n: Node<obj>) =
            let here =
                NodeChildren.slotsIn NodeChildren.Reach.keyed n
                |> List.fold
                    (fun (m: Map<string * string, bool>) (s: NodeChildren.Slot<obj>) ->
                        let g = label.Match s.Label

                        if g.Success then
                            Map.add
                                (g.Groups[1].Value, g.Groups[2].Value)
                                (s.Position <> NodeChildren.Position.Ordered)
                                m
                        else
                            m)
                    acc

            NodeChildren.children NodeChildren.Reach.keyed n |> List.fold walk here

        roots |> List.fold walk Map.empty

    /// Every disagreement between the declaration and the hand walk, as a sentence; empty when they
    /// agree on every slot the vocabulary declares.
    let keyedMismatches (declared: Map<string * string, bool>) (observed: Map<string * string, bool>) : string list =
        declared
        |> Map.toList
        |> List.choose (fun ((kind, field), keyed) ->
            match Map.tryFind (kind, field) observed with
            | None ->
                Some(sprintf "%s.%s: the hand walk never visited it — the sample does not reach the slot" kind field)
            | Some arm when arm <> keyed ->
                Some(
                    sprintf
                        "%s.%s: the hand walk holds it %s but the vocabulary declares it %s"
                        kind
                        field
                        (if arm then "as a keyed arm" else "as an ordered child")
                        (if keyed then "Keyed" else "not Keyed")
                )
            | Some _ -> None)

    /// Every corpus node fixture the policy decoder accepts.
    let corpusRoots () : Node<obj> list =
        familyFixtures "nodes" "*.json"
        |> List.choose (fun (_, json) ->
            match JsonDecode.decodeNodeObj json with
            | Ok n -> Some n
            | Error _ -> None)

    /// The vocabulary with the marker on one kind field set to `keyed`.
    let withMarker (kind: string) (field: string) (keyed: bool) (idl: Fuaran.Core.Idl.Idl) : Fuaran.Core.Idl.Idl =
        { idl with
            Kinds =
                idl.Kinds
                |> List.map (fun k ->
                    if k.Tag <> kind then
                        k
                    else
                        { k with
                            Fields =
                                k.Fields
                                |> List.map (fun f -> if f.Name = field then { f with Keyed = keyed } else f) }) }

    // Registered at module initialisation (LawCases.fs's header says why).
    let witnessPairRun =
        Fuaran.UI.Tests.LawCases.adopt [ family ] iterations (run handNodes handKeyed)

[<Tests>]
let witnessPairTests =
    testList
        "Phase 2640 - the generated witness pair against Introspect's hand pair"
        [ test "the generated witness pair certifies against Introspect's hand pair under Core's witnessPairLawsAt" {
              let results = WitnessPair.witnessPairRun.Force()
              Expect.isEmpty (WitnessPair.failed results) "every pair law holds, and the sample reached a keyed holder"

              Expect.isFalse
                  (results |> List.exists (fun r -> r.Law.Contains "BY DECLARATION"))
                  "the run is MEASURED: the sample held keyed positions, so it is not vacuous by declaration"
          }

          test "RED: a hand pair listing the arms as ordered children fails, at the holding kind" {
              let failed =
                  WitnessPair.run WitnessPair.staleNodes WitnessPair.staleKeyed WitnessPair.iterations
                  |> WitnessPair.failed

              Expect.hasLength failed 1 "only the structural law reds — both pairs reach the same ids"
              let law, counterexample = List.head failed
              Expect.stringContains law "structural children" "the structural law"
              let at = Option.defaultValue "" counterexample

              Expect.isTrue
                  (at.Contains "kind ErrorBoundary" || at.Contains "kind Switch")
                  (sprintf "localised to a node holding an arm: %s" at)
          }

          test "every kind slot the hand walk holds as an arm is declared Keyed, and every ordered one is not" {
              let roots = WitnessPair.corpusRoots ()

              Expect.isGreaterThan roots.Length 100 "the corpus's node fixtures are read — is the corpus clone present?"

              let declared = WitnessPair.declaredSlots Fuaran.UI.Vocabulary.uiIdl

              let keyed =
                  declared
                  |> Map.filter (fun _ k -> k)
                  |> Map.toList
                  |> List.map fst
                  |> Set.ofList

              Expect.equal
                  keyed
                  (set [ "ErrorBoundary", "child"; "ErrorBoundary", "fallback"; "Switch", "default" ])
                  "the vocabulary's keyed slots"

              Expect.isEmpty
                  (WitnessPair.keyedMismatches declared (WitnessPair.observedSlots roots))
                  "the declaration and the hand walk agree on every slot"
          }

          test
              "FALSIFIER: an arm declared unkeyed, and an ordered list declared keyed, each disagree with the hand walk" {
              let observed = WitnessPair.observedSlots (WitnessPair.corpusRoots ())

              let mismatchesWith kind field keyed =
                  let declared =
                      Fuaran.UI.Vocabulary.uiIdl
                      |> WitnessPair.withMarker kind field keyed
                      |> WitnessPair.declaredSlots

                  WitnessPair.keyedMismatches declared observed

              let unkeyedArm = mismatchesWith "Switch" "default" false
              Expect.hasLength unkeyedArm 1 "an arm declared unkeyed is one disagreement"
              Expect.stringContains unkeyedArm.Head "Switch.default" "named at the slot"

              let keyedList = mismatchesWith "Box" "children" true
              Expect.hasLength keyedList 1 "an ordered list declared keyed is one disagreement"
              Expect.stringContains keyedList.Head "Box.children" "named at the slot"
          } ]

// ============================================================================
//  Phase 2664 — the first per-kind behaviour family read from the vocabulary.
//
//  The kind category is a table in disguise: a constant per kind, with no logic.
//  The vocabulary already declares it (each IDL kind's `category`) and the
//  generator already emits it (`Generated.kindCategories`, the
//  `VocabularyConstants` derivation), so `Kind.category`'s hand match was a
//  second copy of a declared table. The certification is 2640's method: the
//  generated table and the hand match it replaces were run over every node of
//  every corpus fixture, with the sample required to reach every kind the
//  vocabulary declares so the agreement was total, and only then was the hand
//  match deleted (the certifying commit carries both). `Kind.category` now
//  reads the table, so the second test below pins that reading: the host's
//  spelling of each category against the declaration, at every kind.
//
//  The first test is the forward-coupling guard. A new kind cannot be declared
//  without a category (the IDL record requires one), and a category name the
//  host has no case for reds here rather than at a caller.
// ============================================================================

module private KindCategoryFamily =

    /// The vocabulary's spelling of a host category. The host's `Structural` is the
    /// vocabulary's `Meta`; every other case is spelt alike.
    let declaredName (category: NodeCategory) : string =
        match category with
        | NodeCategory.Layout -> "Layout"
        | NodeCategory.Display -> "Display"
        | NodeCategory.Input -> "Input"
        | NodeCategory.Visualisation -> "Visualisation"
        | NodeCategory.Structural -> "Meta"

    /// Every category the generated table declares for one wire tag (one, when the table is sound).
    let generated (tag: string) : string list =
        Generated.kindCategories
        |> Map.toList
        |> List.filter (fun (_, tags) -> Set.contains tag tags)
        |> List.map fst

    /// Every node of every corpus fixture, structural and keyed positions alike.
    let corpusNodes () : Node<obj> list =
        let rec all (n: Node<obj>) =
            n :: List.collect all (Generated.children n @ Generated.keyedChildren n)

        WitnessPair.corpusRoots () |> List.collect all

[<Tests>]
let kindCategoryFamilyTests =
    testList
        "Phase 2664 - the kind category is read from the vocabulary's declared table"
        [ test "every declared kind has exactly one declared category, and every category name is a host category" {
              for tag in Generated.allWireTags do
                  Expect.hasLength (KindCategoryFamily.generated tag) 1 (sprintf "%s declares one category" tag)

              Expect.equal
                  (Generated.kindCategories |> Map.toList |> List.map fst |> Set.ofList)
                  (set [ "Display"; "Input"; "Layout"; "Meta"; "Visualisation" ])
                  "the declared category names are exactly the host's five"
          }

          test "Kind.category reads the declared category on every corpus node, and the sample reaches every kind" {
              let nodes = KindCategoryFamily.corpusNodes ()
              Expect.isGreaterThan nodes.Length 100 "the corpus's node fixtures are read — is the corpus clone present?"

              let disagreements =
                  nodes
                  |> List.choose (fun n ->
                      let tag = Kind.wireTag n.Kind
                      let host = KindCategoryFamily.declaredName (Kind.category n.Kind)

                      match KindCategoryFamily.generated tag with
                      | [ declared ] when declared = host -> None
                      | declared -> Some(sprintf "%s: Kind.category %s, declared %A" tag host declared))
                  |> List.distinct

              Expect.isEmpty disagreements "Kind.category and the declared table agree"

              let reached = nodes |> List.map (fun n -> Kind.wireTag n.Kind) |> Set.ofList

              Expect.isEmpty
                  (Set.difference (Set.ofList Generated.allWireTags) reached)
                  "the sample reaches every declared kind, so the agreement is total"
          } ]

// ─── Phase 2880 — no constructor produces a kept member (WIRE_FORMAT §15.8) ───

module private KeptMemberSurface =
    open System.Reflection

    /// Invoke every public static function of `t` that returns a `Node<'Msg>`, at `obj` and
    /// with every argument its type's default, keeping the nodes that build.
    let builtNodes (t: System.Type) : (string * Node<obj>) list =
        [ for m in t.GetMethods(BindingFlags.Public ||| BindingFlags.Static) do
              let m =
                  if m.IsGenericMethodDefinition && m.GetGenericArguments().Length = 1 then
                      m.MakeGenericMethod(typeof<obj>)
                  else
                      m

              if not m.ContainsGenericParameters && m.ReturnType = typeof<Node<obj>> then
                  let args =
                      m.GetParameters()
                      |> Array.map (fun p ->
                          if p.ParameterType.IsValueType then
                              System.Activator.CreateInstance p.ParameterType
                          else
                              null)

                  match
                      (try
                          Some(m.Invoke(null, args))
                       with _ ->
                           None)
                  with
                  | Some(:? Node<obj> as n) -> yield m.Name, n
                  | _ -> () ]

[<Tests>]
let keptMemberSurfaceTests =
    testList
        "Phase 2880 - no constructor or smart constructor produces a kept member"
        [ test "the slot's type has no public way to add an entry" {
              let t = typeof<Fuaran.UI.HostPrelude.KeptMembers>
              Expect.isEmpty (t.GetConstructors()) "no public constructor"

              let producers =
                  [ for a in [ t.Assembly; typeof<Fuaran.UI.Ops.Types.KeptOp<obj>>.Assembly ] do
                        for ty in a.GetExportedTypes() do
                            for m in
                                ty.GetMethods(
                                    System.Reflection.BindingFlags.Public ||| System.Reflection.BindingFlags.Static
                                ) do
                                if m.ReturnType = t then
                                    yield ty.Name + "." + m.Name ]

              Expect.equal producers [ "KeptMembersModule.get_empty" ] "the one public producer is the empty slot"
          }

          test "every generated smart constructor and every authoring builder writes the empty slot" {
              let built =
                  [ yield!
                        KeptMemberSurface.builtNodes (
                            typeof<Fuaran.UI.HostPrelude.KeptMembers>.Assembly.GetType("Fuaran.UI.Generated")
                            |> nonNull
                        )
                    yield!
                        KeptMemberSurface.builtNodes (
                            typeof<Fuaran.UI.HostPrelude.KeptMembers>.Assembly.GetType("Fuaran.UI.FuaranModule")
                            |> Option.ofObj
                            |> Option.defaultWith (fun () ->
                                typeof<Fuaran.UI.HostPrelude.KeptMembers>.Assembly.GetType("Fuaran.UI.Fuaran")
                                |> nonNull)
                        ) ]

              Expect.isGreaterThan built.Length 60 "the sweep reaches the smart constructors and the builders"

              for name, n in built do
                  Expect.isTrue
                      (Fuaran.UI.HostPrelude.KeptMembers.isEmpty n.KeptMembers)
                      $"{name} writes no kept member"
          } ]

// ─── Phase 2343 — Generated.slotsOfBinding over the wire-format corpus ──────

module private SlotsOfBindingCorpus =
    open System.Reflection
    open Microsoft.FSharp.Reflection

    let private bindingTypeDef = typedefof<Binding<_>>
    let private optionTypeDef = typedefof<option<_>>

    let private toCamel (s: string) : string =
        if System.String.IsNullOrEmpty s then
            s
        else
            string (System.Char.ToLowerInvariant s.[0]) + s.Substring 1

    let private toPascal (s: string) : string =
        if System.String.IsNullOrEmpty s then
            s
        else
            string (System.Char.ToUpperInvariant s.[0]) + s.Substring 1

    /// Independently reflects every present Binding-typed field on a node's spec record
    /// and envelope (`Visible`), returning `(wireName, boxedBinding)` pairs.
    let expectedBindings (node: Node<obj>) : (string * obj) list =
        let readRecord (recordObj: obj) : (string * obj) list =
            let t = recordObj.GetType()

            [ for p in t.GetProperties(BindingFlags.Public ||| BindingFlags.Instance) do
                  let pt = p.PropertyType

                  if pt.IsGenericType && pt.GetGenericTypeDefinition() = bindingTypeDef then
                      let v = p.GetValue(recordObj) |> nonNull
                      yield toCamel p.Name, v
                  elif pt.IsGenericType && pt.GetGenericTypeDefinition() = optionTypeDef then
                      let inner = pt.GetGenericArguments().[0]

                      if inner.IsGenericType && inner.GetGenericTypeDefinition() = bindingTypeDef then
                          match p.GetValue(recordObj) with
                          | null -> ()
                          | someObj ->
                              let valProp = pt.GetProperty("Value") |> nonNull
                              let v = valProp.GetValue(someObj) |> nonNull
                              yield toCamel p.Name, v ]

        let _, unionFields = FSharpValue.GetUnionFields(node.Kind, typeof<NodeKind<obj>>)

        let kindBindings =
            unionFields
            |> Array.toList
            |> List.collect (function
                | null -> []
                | specObj -> readRecord specObj)

        let envelopeBindings =
            match node.Visible with
            | Some v -> [ "visible", (v :> obj) ]
            | None -> []

        kindBindings @ envelopeBindings

    let toPascalName = toPascal

[<Tests>]
let slotsOfBindingTests =
    testList
        "Phase 2343 — Generated.slotsOfBinding enumerates every binding slot in the corpus"
        [ test "slotsOfBinding lists every binding slot carried by every node in the wire-format corpus" {
              let nodes = KindCategoryFamily.corpusNodes ()
              Expect.isGreaterThan nodes.Length 100 "the corpus's node fixtures are read — is the corpus clone present?"

              let mutable totalSlots = 0
              let mutable kindsWithBindings = Set.empty

              for n in nodes do
                  let expected = SlotsOfBindingCorpus.expectedBindings n
                  let actual = Generated.slotsOfBinding n
                  let tag = Kind.wireTag n.Kind

                  if not (List.isEmpty expected) then
                      totalSlots <- totalSlots + expected.Length
                      kindsWithBindings <- Set.add tag kindsWithBindings

                  Expect.equal
                      (actual |> List.map fst |> Set.ofList)
                      (expected |> List.map fst |> Set.ofList)
                      (sprintf "%s (%s): Generated.slotsOfBinding names match reflected bindings" tag n.Id)

                  let actualMap = Map.ofList actual

                  for name, expVal in expected do
                      let actVal = Map.find name actualMap

                      Expect.isTrue
                          (System.Object.ReferenceEquals(expVal, actVal))
                          (sprintf
                              "%s (%s).%s: Generated.slotsOfBinding returns the exact binding instance"
                              tag
                              n.Id
                              name)

              Expect.isGreaterThan totalSlots 100 "the corpus sample exercises >100 binding slot instances"

              Expect.isGreaterThanOrEqual
                  kindsWithBindings.Count
                  15
                  "the corpus sample spans at least 15 binding-carrying kinds"
          }

          test "AiTools.Tools.getNodeState and getBindingValue agree with Generated.slotsOfBinding across the corpus" {
              let nodes = KindCategoryFamily.corpusNodes ()
              Expect.isGreaterThan nodes.Length 100 "the corpus's node fixtures are read"

              let ctx = Fuaran.UI.AiTools.Seams.emptyContext

              for n in nodes do
                  let slots =
                      Generated.slotsOfBinding n
                      |> List.map (fst >> SlotsOfBindingCorpus.toPascalName)

                  match
                      Fuaran.UI.AiTools.Tools.getNodeState
                          ctx
                          [ Fuaran.UI.AiTools.Types.IncludeKey.Bindings ]
                          n
                          (NodeId n.Id)
                  with
                  | Error e -> failtestf "getNodeState on %s (%s) failed: %A" (Kind.wireTag n.Kind) n.Id e
                  | Ok state ->
                      let bindings = state.Bindings |> Option.defaultValue Map.empty

                      Expect.equal
                          (bindings |> Map.toList |> List.map fst |> Set.ofList)
                          (Set.ofList slots)
                          (sprintf
                              "%s (%s): getNodeState.Bindings keys equal Generated.slotsOfBinding"
                              (Kind.wireTag n.Kind)
                              n.Id)

                  for slot in slots do
                      match Fuaran.UI.AiTools.Tools.getBindingValue ctx n (NodeId n.Id) slot with
                      | Ok _ -> ()
                      | Error e ->
                          failtestf "getBindingValue on %s (%s).%s failed: %A" (Kind.wireTag n.Kind) n.Id slot e
          }

          test "Phase 2538 (D104): Callout.OnDismiss renders inert without action and attaches behaviour with action" {
              let inertNode: Node<obj> =
                  Fuaran.callout
                      "c-inert"
                      { Defaults.callout<obj> with
                          Body = TextSource.Literal "Info"
                          Dismissable = true
                          OnDismiss = None }

              let wiredNode: Node<obj> =
                  Fuaran.callout
                      "c-wired"
                      { Defaults.callout<obj> with
                          Body = TextSource.Literal "Info"
                          Dismissable = true
                          OnDismiss = Some(Action.Call("alerts.dismiss", None, None)) }

              let nonDismissable: Node<obj> =
                  Fuaran.callout
                      "c-nodismiss"
                      { Defaults.callout<obj> with
                          Body = TextSource.Literal "Info"
                          Dismissable = false
                          OnDismiss = Some(Action.Call("alerts.dismiss", None, None)) }

              let inertPlan =
                  Fuaran.UI.Renderer.ElementPlan.DisplayPlan.callout
                      Fuaran.UI.Renderer.BindingResolver.empty
                      Defaults.style
                      (match inertNode.Kind with
                       | NodeKind.Callout s -> s
                       | _ -> failwith "expected Callout")

              let wiredPlan =
                  Fuaran.UI.Renderer.ElementPlan.DisplayPlan.callout
                      Fuaran.UI.Renderer.BindingResolver.empty
                      Defaults.style
                      (match wiredNode.Kind with
                       | NodeKind.Callout s -> s
                       | _ -> failwith "expected Callout")

              let inertHtml = Fuaran.UI.Renderer.Server.Render.renderStatic inertNode
              let wiredHtml = Fuaran.UI.Renderer.Server.Render.renderStatic wiredNode
              let noDismissHtml = Fuaran.UI.Renderer.Server.Render.renderStatic nonDismissable

              Expect.isTrue
                  (inertHtml.Contains("""<button class="fuaran-callout-dismiss" aria-label="Dismiss">×</button>"""))
                  "inert dismissable callout renders exact pre-2538 dismiss button"

              Expect.isTrue
                  (wiredHtml.Contains("""<button class="fuaran-callout-dismiss" aria-label="Dismiss">×</button>"""))
                  "wired dismissable callout renders matching SSR dismiss button"

              Expect.isFalse
                  (noDismissHtml.Contains("fuaran-callout-dismiss"))
                  "non-dismissable callout omits dismiss button even if OnDismiss is set"

              let rec hasBehaviour (point: string) (plan: Fuaran.UI.Renderer.ElementPlan.Plan<unit>) =
                  match plan with
                  | Fuaran.UI.Renderer.ElementPlan.Plan.Element el ->
                      let here =
                          el.Props
                          |> List.exists (function
                              | Fuaran.UI.Renderer.ElementPlan.Prop.Behaviour(p, _) -> p = point
                              | _ -> false)

                      here
                      || (match el.Content with
                          | Fuaran.UI.Renderer.ElementPlan.Content.Children cs -> cs |> List.exists (hasBehaviour point)
                          | _ -> false)
                  | _ -> false

              Expect.isFalse (hasBehaviour "callout-dismiss" inertPlan) "inert callout attaches no behaviour"
              Expect.isTrue (hasBehaviour "callout-dismiss" wiredPlan) "wired callout attaches callout-dismiss"
          }

          test "Phase 2538 (D104) a11y harness: standalone Toggle Switch vs Checkbox role outside Form" {
              let switchNode: Node<obj> =
                  Fuaran.toggle
                      "tog-sw"
                      { Defaults.toggle<obj> with
                          Label = TextSource.Literal "Enable alerts"
                          Value = Binding.Static(Some true) }

              let checkboxNode: Node<obj> =
                  Fuaran.checkbox
                      "tog-cb"
                      { Defaults.toggle<obj> with
                          Label = TextSource.Literal "Include archived rows"
                          Value = Binding.Static(Some false) }

              let switchHtml = Fuaran.UI.Renderer.Server.Render.renderStatic switchNode
              let checkboxHtml = Fuaran.UI.Renderer.Server.Render.renderStatic checkboxNode

              Expect.isTrue (switchHtml.Contains("fuaran-kind-toggle")) "switch wrapper has fuaran-kind-toggle"
              Expect.isTrue (switchHtml.Contains("fuaran-toggle fuaran-toggle-switch")) "switch label class"
              Expect.isTrue (switchHtml.Contains("role=\"switch\"")) "switch appearance emits role=switch"

              Expect.isTrue
                  (switchHtml.Contains("aria-checked=\"true\""))
                  "switch appearance emits resolved aria-checked"

              Expect.isTrue (checkboxHtml.Contains("fuaran-kind-toggle")) "checkbox wrapper has fuaran-kind-toggle"
              Expect.isTrue (checkboxHtml.Contains("fuaran-toggle fuaran-toggle-checkbox")) "checkbox label class"
              Expect.isTrue (checkboxHtml.Contains("type=\"checkbox\"")) "checkbox renders native input type=checkbox"

              Expect.isFalse
                  (checkboxHtml.Contains("role=\"switch\""))
                  "checkbox appearance omits role=switch for native checkbox role"

              Expect.isFalse (checkboxHtml.Contains("<form")) "standalone checkbox renders outside any Form"
              Expect.isTrue (checkboxHtml.Contains("Include archived rows")) "checkbox label provides accessible name"
          }

          test "Phase 2549 (D105): StaticRows.RowAction round-trip, byte-identity, CommitLocal, and walks" {
              let plain: Node<obj> =
                  Fuaran.table
                      "t-plain"
                      { Defaults.table<obj> with
                          Headers = [ TextSource.Literal "Item"; TextSource.Literal "Qty" ]
                          Rows =
                              [ [ TextSource.Literal "Apples"; TextSource.Literal "4" ]
                                [ TextSource.Literal "Pears"; TextSource.Literal "7" ] ] }

              let withActions: Node<obj> =
                  Fuaran.table
                      "t-act"
                      { Defaults.table<obj> with
                          Headers = [ TextSource.Literal "Item"; TextSource.Literal "Qty" ]
                          Rows =
                              [ [ TextSource.Literal "Apples"; TextSource.Literal "4" ]
                                [ TextSource.Literal "Pears"; TextSource.Literal "7" ] ]
                          RowAction =
                              Some
                                  [ { Label = TextSource.Literal "Inspect"
                                      Action = Action.Print }
                                    { Label = TextSource.Literal "Commit"
                                      Action = Action.CommitLocal "qty-field" } ] }

              let plainWire = Generated.encodeNode plain
              Expect.isFalse (plainWire.Contains("\"rowAction\"")) "omitted RowAction writes no rowAction key"

              let typedWithCallback: Node<string> =
                  Fuaran.table
                      "t-map"
                      { Defaults.table<string> with
                          Headers = [ TextSource.Literal "Item" ]
                          Rows = [ [ TextSource.Literal "Apples" ] ]
                          RowAction =
                              Some
                                  [ { Label = TextSource.Literal "Inspect"
                                      Action =
                                        Action.ReadFileBody(
                                            "f1",
                                            None,
                                            FileReadEncoding.Text,
                                            Some(fun _ -> "open-apples")
                                        ) } ] }

              let mapped: Node<int> = Node.mapMsg String.length typedWithCallback

              match mapped.Kind with
              | NodeKind.DataGrid { StaticRows = Some sr } ->
                  match sr.RowAction with
                  | Some [ r0 ] ->
                      match r0.Action with
                      | Action.ReadFileBody(_, _, _, Some onRead) ->
                          Expect.equal (onRead "ok") 11 "Node.mapMsg maps RowAction.Action"
                      | other -> failtestf "expected Action.ReadFileBody with mapped callback, got %A" other
                  | other -> failtestf "expected one RowAction, got %A" other
              | other -> failtestf "expected DataGrid, got %A" other

              let html = Fuaran.UI.Renderer.Server.Render.renderStatic withActions

              Expect.isTrue
                  (html.Contains(
                      """<thead><tr><th class="fuaran-table-header">Item</th><th class="fuaran-table-header">Qty</th><th class="fuaran-table-header"></th></tr></thead>"""
                  ))
                  "appends trailing empty header cell"

              Expect.isTrue
                  (html.Contains(
                      """<td class="fuaran-table-cell"><button class="fuaran-grid-cell-button" type="button">Inspect</button></td>"""
                  ))
                  "renders trailing button cell"

              Expect.isTrue
                  (html.Contains(
                      """<td class="fuaran-table-cell"><button class="fuaran-grid-cell-button" type="button" data-fuaran-commit="qty-field">Commit</button></td>"""
                  ))
                  "renders data-fuaran-commit on CommitLocal RowAction"

              Expect.throws
                  (fun () ->
                      Fuaran.table
                          "t-bad"
                          { Defaults.table<obj> with
                              Headers = [ TextSource.Literal "Item" ]
                              Rows = [ [ TextSource.Literal "A" ]; [ TextSource.Literal "B" ] ]
                              RowAction =
                                  Some
                                      [ { Label = TextSource.Literal "OnlyOne"
                                          Action = Action.Print } ] }
                      |> ignore)
                  "Fuaran.table refuses mismatched RowAction length"

              let plainHtml = Fuaran.UI.Renderer.Server.Render.renderStatic plain

              Expect.isFalse
                  (plainHtml.Contains("fuaran-grid-cell-button"))
                  "plain static table renders no action button"

              let withCall: Node<obj> =
                  Fuaran.table
                      "t-call"
                      { Defaults.table<obj> with
                          Headers = [ TextSource.Literal "Item" ]
                          Rows = [ [ TextSource.Literal "Apples" ] ]
                          RowAction =
                              Some
                                  [ { Label = TextSource.Bound(Binding.State("btnLabel", Some "Go"))
                                      Action = Action.Call("items.inspect", None, None) } ] }

              let facts = BindingWalk.collect withCall

              Expect.isTrue
                  (facts.Calls |> List.exists (fun c -> c.Endpoint = "items.inspect"))
                  "BindingWalk records Action.Call inside StaticRows.RowAction"

              let queryRes =
                  StructuralQuery.evaluate
                      (StructuralQuery.Predicate.Dispatches(StructuralQuery.Act.Call "items.inspect"))
                      withCall

              Expect.equal queryRes.Matched (Set.singleton "t-call") "StructuralQuery finds Action inside RowAction"
          } ]
