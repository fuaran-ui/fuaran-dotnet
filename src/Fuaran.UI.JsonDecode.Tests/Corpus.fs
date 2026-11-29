module Fuaran.UI.JsonDecode.Tests.Corpus

// ============================================================================
//  Language-neutral wire-format conformance corpus.
//
//  The canonical wire-format artefact is the spec (`WIRE_FORMAT.md` at the corpus
//  root; it MOVED there from `fuaran-dotnet/docs/` on 2026-07-15, and a stub
//  remains at the old path)
//  + this corpus (`wire-format-fixtures/` at the WORKSPACE ROOT — a sibling of
//  the `fuaran-dotnet/` repo, shared with the Wave 9 TypeScript host and any future
//  conformant host). F# is one conformant host of that contract.
//
//  Two halves:
//    - `emit outputDir` writes the corpus from the F# fixture values
//      (`Fixtures.allNodes` / `allOps` run through the canonical encoder, and
//      `RejectFixtures.all` written verbatim). This is the GENERATOR — re-run
//      it whenever a fixture is added (the forward-coupling rule). Invoked via
//      `dotnet run --project <thisproject> -- --emit-corpus <dir>`.
//    - `load ()` reads `manifest.json` at test time and returns the fixture
//      index. The round-trip + reject suites drive off this — they read the
//      JSON payloads, never the F# fixture values, so the assertions a second
//      host (the TS decoder) runs are byte-identical to the F# ones.
//
//  Cross-repo note: the corpus lives at workspace root, OUTSIDE the `fuaran-dotnet/`
//  git repo. `findRoot` walks up from the test binary to find it. This binds
//  the JsonDecode test suite to the Fuaran *workspace* checkout (siblings
//  cloned together) rather than a standalone `fuaran-dotnet/` clone — which is the
//  intended posture: the corpus is a workspace-level shared artefact.
// ============================================================================

open System
open System.IO
open System.Text.Json
open System.Text.Encodings.Web
open Fuaran.UI.Types
open Fuaran.UI.Ops.JsonDecode
open Fuaran.UI.OpStream.Abstractions

[<Literal>]
let corpusDirName = "wire-format-fixtures"

/// The corpus directories `emit` DELETES and rewrites wholesale — declared here
/// so the emit and the guard that watches it read one list (Phase 1647).
///
/// The distinction is load-bearing and was invisible before: `validator/` is
/// WRITTEN INTO but never cleared (it also holds hand-authored cross-host
/// tooling that no emit produces), while these seven are emptied first. Only
/// these can lose a payload to a regen, so only these are what
/// `CorpusOnlyPayloadTests` compares — a guard over the written-into set would
/// report the corpus's own tooling as about to be deleted, which is the
/// opposite of true.
let wholesaleDirectories =
    [ "nodes"
      "ops"
      "reject"
      "lenient"
      "envelope"
      "elicitation"
      "cards"
      DesignSeamFixtures.directory ]

/// `JsonDocument` options that admit exactly what the wire format's SYNTACTIC
/// bound admits (`WireLimits.MaxJsonDepth`).
///
/// `System.Text.Json` defaults to a maximum nesting of 64, which is far inside
/// that bound and — the part that bites — below what a single `MaxDepth`-deep
/// TREE costs: one node level is several JSON levels, so the §21 accept fixture
/// at exactly 24 node levels is 72 JSON levels. A harness left on the default
/// throws on a payload the decoder accepts, and then reports a conformance
/// failure whose only out-of-contract party is the harness's own parser. Every
/// corpus-reading parse in this suite uses these options; `JsonDecode` itself
/// enforces the real bound and refuses `MaxJsonDepth + 1` with LIMIT_EXCEEDED.
let wireJsonOptions =
    JsonDocumentOptions(MaxDepth = Fuaran.UI.WireLimits.MaxJsonDepth)

/// One row of `manifest.json`. Round-trip fixtures carry `ExpectedFile`
/// (identical to `InputFile` — the conformance assertion is
/// `encode(decode(inputFile)) = expectedFile`); reject fixtures carry
/// `ExpectedErrorCode` + `ExpectedPath`.
type FixtureEntry =
    {
        Id: string
        Kind: string
        InputFile: string
        ExpectedFile: string option
        ExpectedErrorCode: string option
        ExpectedPath: string option
        /// Which decoder entry point a conformant host invokes for this fixture:
        /// `"node"` ⇒ `decodeNode`, `"op"` ⇒ `decodeOp`. Present on every entry.
        Decoder: string
        Description: string
    }

let private nodeIdStr (n: Node<obj>) : string = n.Id

let private opId (name: string) : string = "op-" + name.ToLowerInvariant()

/// Phase 746 — every `FormFieldKind` discriminator carried by an encoded node.
///
/// The control vocabulary rides in exactly TWO wire positions (WIRE_FORMAT §11:
/// one vocabulary, two carriers): a `Form` spec's `fields[]` and a `Filters`
/// spec's `items[]`. Both are matched by the PARENT discriminator rather than by
/// property name, because `DataGrid.columns[].kind.$type` is a `CellKindErased`
/// and shares the token `Text` with `FormFieldKind` — a property-name sweep
/// silently attests the wrong family.
let private controlKindsOf (root: JsonElement) : string list =
    let acc = ResizeArray<string>()

    let controlTag (el: JsonElement) : unit =
        if el.ValueKind = JsonValueKind.Object then
            match el.TryGetProperty "kind" with
            | true, k when k.ValueKind = JsonValueKind.Object ->
                match k.TryGetProperty "$type" with
                | true, t ->
                    match t.GetString() with
                    | null -> ()
                    | s -> acc.Add s
                | _ -> ()
            | _ -> ()

    let rec walk (el: JsonElement) : unit =
        match el.ValueKind with
        | JsonValueKind.Object ->
            let carrier =
                match el.TryGetProperty "$type" with
                | true, t ->
                    match t.GetString() with
                    | "Form" -> Some "fields"
                    | "Filters" -> Some "items"
                    | _ -> None
                | _ -> None

            match carrier with
            | Some prop ->
                match el.TryGetProperty prop with
                | true, arr when arr.ValueKind = JsonValueKind.Array -> Seq.iter controlTag (arr.EnumerateArray())
                | _ -> ()
            | None -> ()

            for p in el.EnumerateObject() do
                walk p.Value
        | JsonValueKind.Array ->
            for v in el.EnumerateArray() do
                walk v
        | _ -> ()

    walk root
    List.ofSeq acc

// ─── Emit (generator) ───────────────────────────────────────────────────────

/// One row of the manifest as it will be WRITTEN: either a row this run
/// authored, or a row read back verbatim from the manifest already at
/// `outputDir` because this run authors no fixture of its `kind`.
///
/// The second case is what makes `--emit-corpus` a MERGE rather than a
/// wholesale rewrite. The corpus is a shared repo with more authors than this
/// emitter: a family may be hand-maintained (the `teleport-*` vectors, whose
/// bundles are produced by the reference encoder and checked in) or emitted by
/// some other tool entirely, and a rewrite drops every one of them in passing
/// — silently, leaving the payload directory orphaned on disk and every host
/// that certifies against that family quietly un-certified. It happened twice
/// on 2026-09-07 to the nine `teleport-*` entries. So a `kind` this run did not
/// author is not the emitter's to delete.
///
/// `Preserved` carries the row's ORIGINAL TEXT, not a re-serialisation of the
/// six fields `FixtureEntry` models. A foreign row may carry properties this
/// type has never heard of, in an order this writer would not choose, and the
/// promise is that a regeneration leaves it exactly as it found it — which only
/// raw text can keep. (LF-normalised: the corpus pins `eol=lf` and
/// `CorpusEmitEolTests` holds the writer to it, so copying a CRLF working-tree
/// row through would defeat a guard this file already carries.)
type private ManifestRow =
    | Authored of FixtureEntry
    | Preserved of kind: string * id: string * rawText: string

/// The rows of an existing `manifest.json` at `outputDir` whose `kind` is not
/// in `authoredKinds`. Empty when there is no manifest yet (a first emit into
/// an empty directory), which is the only case in which having nothing to
/// preserve is correct rather than suspicious.
let private preservedRows (outputDir: string) (authoredKinds: Set<string>) : ManifestRow list =
    let path = Path.Combine(outputDir, "manifest.json")

    if not (File.Exists path) then
        []
    else
        use doc = JsonDocument.Parse(File.ReadAllText path, wireJsonOptions)

        match doc.RootElement.TryGetProperty "fixtures" with
        | true, fixtures when fixtures.ValueKind = JsonValueKind.Array ->
            fixtures.EnumerateArray()
            |> Seq.choose (fun row ->
                let str (name: string) : string | null =
                    match row.TryGetProperty name with
                    | true, v when v.ValueKind = JsonValueKind.String -> v.GetString()
                    | _ -> null

                match str "kind", str "id" with
                | null, _
                | _, null ->
                    // A row carrying neither cannot be classified, so it cannot
                    // be shown NOT to be ours — and a row silently dropped is
                    // exactly what this whole change exists to stop. Loud.
                    failwithf
                        "manifest.json at %s carries a fixture row with no 'kind'/'id' string — refusing to guess whether it is ours to rewrite"
                        outputDir
                | kind, _ when authoredKinds.Contains kind -> None
                | kind, id ->
                    // LF-normalised: the corpus pins `eol=lf` and
                    // `CorpusEmitEolTests` holds this writer to it, so copying a
                    // CRLF working-tree row through would defeat a guard this
                    // file already carries.
                    let raw = row.GetRawText().Replace("\r\n", "\n")
                    Some(Preserved(kind, id, raw)))
            |> List.ofSeq
        | _ -> []

/// Phase 2301 (absorbing 1883) — the reference tier version this emitter writes as a NEW row's
/// `since`: the `Fuaran.UI` release line (`<Version>` in `Directory.Build.props`), read from the
/// assembly the fixtures are encoded by. WIRE_FORMAT §11.3 states what the grade means.
let currentTierVersion: string =
    let v = typedefof<Fuaran.UI.Types.Node<_>>.Assembly.GetName().Version

    match v with
    | null -> failwith "the Fuaran.UI assembly carries no version - `since` cannot be stamped"
    | (v: Version) -> sprintf "%d.%d.%d" v.Major v.Minor v.Build

/// The `since` every row of the existing manifest at `outputDir` already carries, by
/// `(kind, id)`. A row keeps the version that first specified it across every later emit; only
/// a row this emit adds for the first time takes `currentTierVersion`.
let private priorSince (outputDir: string) : Map<string * string, string> =
    let path = Path.Combine(outputDir, "manifest.json")

    if not (File.Exists path) then
        Map.empty
    else
        use doc = JsonDocument.Parse(File.ReadAllText path, wireJsonOptions)

        match doc.RootElement.TryGetProperty "fixtures" with
        | true, fixtures when fixtures.ValueKind = JsonValueKind.Array ->
            fixtures.EnumerateArray()
            |> Seq.choose (fun row ->
                match row.TryGetProperty "kind", row.TryGetProperty "id", row.TryGetProperty "since" with
                | (true, k), (true, i), (true, s) when s.ValueKind = JsonValueKind.String ->
                    Some((string (k.GetString()), string (i.GetString())), string (s.GetString()))
                | _ -> None)
            |> Map.ofSeq
        | _ -> Map.empty

// ─── Constrained-emitter profiles (Phase 2451, WIRE_FORMAT §11.4 / §15.6) ────

/// One revision of a declared emitter profile: what an emitter claiming it writes.
type EmitterRevision =
    { RevisionId: string
      WireProfile: string
      Axes: string list
      Kinds: string list
      FormFieldKinds: string list
      Ops: string list
      Vectors: string list
      Summary: string }

/// A declared emitter-profile lineage: its revisions oldest first, and per codec
/// host the oldest revision that host still accepts (§15.6).
type EmitterLineage =
    { Name: string
      Summary: string
      OldestAccepted: (string * string) list
      Revisions: EmitterRevision list }

/// The manifest's `emitterProfiles` member, written by this emitter so a
/// regeneration cannot drop it. A vector id names a row this emit authors, of a
/// family every codec host already reads; `writeManifest` refuses one that does
/// not.
let emitterProfiles: EmitterLineage list =
    let subset = [ "Badge"; "Box"; "Button"; "Callout"; "Form"; "Heading"; "Metric" ]

    let frameOps =
        [ "InsertChild"; "RemoveNode"; "ReplaceBinding"; "ReplaceRoot"; "UpdateProp" ]

    let unchangedFrames =
        [ "op-emitter-insertchild"
          "op-emitter-removenode"
          "op-emitter-replacebinding"
          "op-emitter-updateprop" ]

    [ { Name = "panel"
        Summary =
          "A status-and-control panel: a heading, readings, a status badge, a command button, a schedule form and an alarm row that comes and goes. The corpus's declared lineage (WIRE_FORMAT 11.4), and the one whose old revision exercises the producer-support shim (15.6)."
        OldestAccepted =
          [ "fuaran", "panel@1.0"
            "fuaran-go", "panel@1.0"
            "fuaran-py", "panel@1.0"
            "fuaran-rs", "panel@1.0"
            "fuaran-ts", "panel@1.0" ]
        Revisions =
          [ { RevisionId = "panel@1.0"
              WireProfile = "core@1.0"
              Axes = [ "canonical-bytes"; "integer-only" ]
              Kinds = subset
              FormFieldKinds = [ "Date"; "Number" ]
              Ops = frameOps
              Vectors =
                [ "lenient-2451-panel-1-0"; "lenient-2451-panel-schedule-1-0" ]
                @ unchangedFrames
              Summary =
                "The panel as written before Phase 1811 renamed the form-field Date to DateTime. Its documents carrying the renamed tag are alias-shim vectors (lenient-accept); its frames carrying none are canonical today and are the same bytes as the current revision's." }
            { RevisionId = "panel@1.1"
              WireProfile = "core@1.0"
              Axes = [ "canonical-bytes"; "integer-only" ]
              Kinds = subset
              FormFieldKinds = [ "DateTime"; "Number" ]
              Ops = frameOps
              Vectors = [ "emitter-panel"; "op-emitter-replaceroot" ] @ unchangedFrames
              Summary =
                "The panel in the current spelling: the first frame (the panel document, and the ReplaceRoot that carries it) and the four frames that follow it." } ] } ]

/// The kinds of manifest row an emitter-profile vector may name: the families
/// every codec host already certifies (WIRE_FORMAT §11.4).
let emitterVectorKinds =
    set [ "node-round-trip"; "op-round-trip"; "lenient-accept" ]

let private writeEmitterProfiles (w: Utf8JsonWriter) (authored: Map<string, string>) : unit =
    w.WriteStartObject("emitterProfiles")

    for lineage in emitterProfiles do
        w.WriteStartObject(lineage.Name)
        w.WriteString("description", lineage.Summary)
        w.WriteStartObject("oldestAccepted")

        for (host, revision) in lineage.OldestAccepted do
            if not (lineage.Revisions |> List.exists (fun r -> r.RevisionId = revision)) then
                failwithf
                    "emitter profile '%s': oldestAccepted[%s] names '%s', no revision of it"
                    lineage.Name
                    host
                    revision

            w.WriteString(host, revision)

        w.WriteEndObject()
        w.WriteStartArray("revisions")

        for r in lineage.Revisions do
            for v in r.Vectors do
                match Map.tryFind v authored with
                | Some kind when emitterVectorKinds.Contains kind -> ()
                | Some kind ->
                    failwithf
                        "emitter profile %s names vector '%s', a %s row — not a family every codec host reads"
                        r.RevisionId
                        v
                        kind
                | None ->
                    failwithf "emitter profile %s names vector '%s', which this emit does not author" r.RevisionId v

            w.WriteStartObject()
            w.WriteString("id", r.RevisionId)
            w.WriteString("wire", r.WireProfile)
            w.WriteStartArray("axes")
            r.Axes |> List.iter w.WriteStringValue
            w.WriteEndArray()
            w.WriteStartObject("subset")

            for (family, tags) in [ "kinds", r.Kinds; "formFieldKinds", r.FormFieldKinds; "ops", r.Ops ] do
                w.WriteStartArray(family)
                tags |> List.iter w.WriteStringValue
                w.WriteEndArray()

            w.WriteEndObject()
            w.WriteStartArray("vectors")
            r.Vectors |> List.iter w.WriteStringValue
            w.WriteEndArray()
            w.WriteString("description", r.Summary)
            w.WriteEndObject()

        w.WriteEndArray()
        w.WriteEndObject()

    w.WriteEndObject()

let private writeManifest
    (outputDir: string)
    (kinds: string list)
    (formFieldKinds: string list)
    (ops: string list)
    (entries: FixtureEntry list)
    : unit =
    let authoredKinds = entries |> List.map (fun e -> e.Kind) |> Set.ofList
    let since = priorSince outputDir

    let sorted =
        (entries |> List.map Authored) @ preservedRows outputDir authoredKinds
        |> List.sortBy (function
            | Authored e -> e.Kind, e.Id
            | Preserved(kind, id, _) -> kind, id)
    // Relaxed escaping keeps the human-readable descriptions clean (no
    // + / — noise) — this is a spec artefact a human reads.
    //
    // `NewLine = "\n"` is load-bearing on Windows. `Utf8JsonWriter` indents with
    // `Environment.NewLine`, so a regen there wrote CRLF into the one corpus file
    // that has newlines at all (every fixture is a single line). The corpus
    // `.gitattributes` pins `eol=lf`, so git normalised it on commit and `git
    // status` stayed clean — while consumers that byte-compare the WORKING TREE
    // saw drift they could not fix: `fuaran-ts`'s bundled snapshot check reported
    // "identical content, different line endings" and re-running its sync could
    // not clear it, because the authority itself was the CRLF copy.
    let opts =
        JsonWriterOptions(Indented = true, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping)

    use stream = File.Create(Path.Combine(outputDir, "manifest.json"))
    use w = new Utf8JsonWriter(stream, opts)
    w.WriteStartObject()
    w.WriteNumber("version", 1)
    // Pointer to the generated Draft 2020-12 JSON Schema (Phase 96) so a host
    // can discover it from the manifest. Co-emitted by `emit` below.
    w.WriteString("schema", "schema.json")

    // Pointer to the canonical IDL vocabulary artifact (Phase 696) — the same
    // discovery affordance as `schema` above, for the artifact that answers the
    // OTHER question: `schema.json` is the validation surface ("is this payload
    // legal?"), `idl.json` the structural source ("what IS the vocabulary?" —
    // field tables, optionality classes, omit-at-default VALUES and enum
    // vocabularies, none of which survive a JSON Schema projection).
    //
    // Unlike `schema.json` this artifact is NOT co-emitted here: its encoder and
    // the vocabulary it renders both live in Fuaran.Core's test project, which
    // ships in no package and so is unreachable from this repo. It is emitted and
    // drift-guarded on that side; this manifest only points at it. A conformant
    // host reads the pointer, never the emitter. See WIRE_FORMAT.md §13.
    w.WriteString("idl", "idl.json")

    // Phase 1647 — the third discovery pointer, and the one Phase 442 left out
    // when it added the artefact. `render-fidelity.json` (WIRE_FORMAT.md §13)
    // answers a question neither of the two above does: not "is this payload
    // legal?" nor "what IS the vocabulary?" but "what does a conformant host owe
    // the reader for each kind — what does the wire carry, what does the
    // parity-checked fallback render pin, and what is declared client-only
    // rich?". A host that discovers artefacts through this manifest could reach
    // the schema and the IDL and not the fidelity table, which is the one of the
    // three a RENDERING host most needs. Co-emitted by `emit` below, like the
    // schema and unlike the IDL.
    w.WriteString("renderFidelity", "render-fidelity.json")

    // Phase 1663 — the FOURTH discovery pointer, and the first that names an
    // artefact a machine can EVALUATE rather than merely read. `render-text.json`
    // (WIRE_FORMAT.md §13) carries the render-TEXT family: `(fixture, pinned
    // sources, expected text)` vectors over committed node fixtures, so "N
    // renderers agree on the text" is a check rather than a claim. It gets a
    // pointer for the reason the fidelity table above finally did — a host that
    // discovers artefacts through this manifest must not have to know the
    // filename — and because the precedent it follows, `markdown/corpus.json`,
    // has no pointer and is therefore reachable only by a host that was told.
    // Co-emitted by `emit` below.
    w.WriteString("renderText", "render-text.json")

    // Phase 1691 — the FIFTH discovery pointer. `enum-tokens.json` answers the
    // question the four above leave to a reading: for each closed bare-string
    // enum, which HOST CASE does each wire token belong to? `idl.json` carries
    // it inside the full structural model, and WIRE_FORMAT.md 3.5 publishes the
    // token sets without the pairing — so an emitter looking for "what string
    // do I write for this case" has, until now, had nowhere flat to look and
    // has repeatedly derived it from the case name instead. Co-emitted by
    // `emit` below, beside the copy it is derived from.
    w.WriteString("enumTokens", "enum-tokens.json")

    w.WriteString(
        "description",
        "Fuaran canonical wire-format conformance corpus. node-round-trip / op-round-trip "
        + "fixtures: decode inputFile, re-encode, assert byte-equal to expectedFile. reject "
        + "fixtures: decode inputFile, assert DecodeError.Code = expectedErrorCode and "
        + "DecodeError.Path starts with expectedPath. A reject fixture carrying expectedDefects "
        + "(WIRE_FORMAT 29) also lists EVERY independent defect the document holds, as {code, path} "
        + "in canonical order: a host that reports defect lists asserts exactly that list; the "
        + "single-error assertion holds for every host. lenient-accept fixtures (WIRE_FORMAT "
        + "16): decode the SHORTHAND inputFile, re-encode, assert byte-equal to expectedFile "
        + "(the verbose canonical form) — a conformant host MUST accept the shorthand and "
        + "normalise it; rejecting it, or decoding it to different bytes, is non-conformant. "
        + "envelope-round-trip / envelope-reject fixtures (WIRE_FORMAT 15): read the $profile/"
        + "$payload envelope, negotiate the authored profile against the host's own core@1.0, "
        + "then either re-render byte-equal to expectedFile (Current/Behind — unknown kinds "
        + "preserved verbatim, must-ignore-but-preserve) or refuse a Foreign profile with "
        + "expectedErrorCode FOREIGN_PROFILE at expectedPath. "
        + "elicitation-round-trip / elicitation-reject fixtures (WIRE_FORMAT 18): decode with the "
        + "decoder-named entry point (elicitation = the envelope codec, elicitation-outcome = the "
        + "outcome codec), then either re-encode byte-equal to expectedFile or assert the structured "
        + "refusal (expectedErrorCode at a path starting with expectedPath). elicitation-answer-accept / "
        + "elicitation-answer-reject fixtures (WIRE_FORMAT 18.4): the inputFile pairs {answer, contract}; "
        + "run the host's answer-conformance validation and assert acceptance or the expected refusal. "
        + "contract-card-round-trip / contract-card-reject fixtures (WIRE_FORMAT 25): decode with the "
        + "decoder-named entry point (contract-card = the single-card codec, contract-card-bundle = the "
        + "bundle codec), then either re-encode byte-equal to expectedFile or assert the structured "
        + "refusal (expectedErrorCode at a path starting with expectedPath). A card is NOT a node — it "
        + "is the description a host reads to label and prop-validate a Custom node it has no renderer "
        + "for — so it is its own family and never appears in nodes/. "
        + "teleport-decode / teleport-reject fixtures (WIRE_FORMAT 17): read the inputFile document "
        + "({encoded, limits?}), decode the encoded teleport bundle with the teleport entry point under "
        + "the limits the document names (its own defaults when it names none), then either re-render the "
        + "verified envelope — with its payload NORMALISED by the ordinary node decoder, so expectedFile "
        + "is the decode expectation and not the carried bytes — byte-equal to expectedFile, or assert "
        + "the structured refusal (expectedErrorCode at a path starting with expectedPath). The refusal "
        + "vocabulary is the one WIRE_FORMAT 17.4 names (InvalidFormat / InvalidJson / InvalidEnvelope / "
        + "UnsupportedVersion / DigestMismatch / Oversize / TreeDecode / HistoryDecode / TreeInvalid), NOT "
        + "the eight DecodeError codes: a bundle is a container the node decoder runs inside. "
        + "style-observer fixtures (Phase 1752): resolved-style FACTS in, encoded StyleFlag / "
        + "StyleObservation bytes out. Nothing here is a decoded document, so the inputFile carries "
        + "the evidence AND the expectations rather than pairing with an expectedFile, and each names "
        + "a tier. observation: build a StyleInput from `input` under `options`, derive the "
        + "manifest-free flags and encode each, assert equal to expectedFlags, then encode the whole "
        + "observation for `nodeId` and assert equal to expectedObservation. per-node-manifest: decode "
        + "`manifest` — a JSON STRING, fed to the host's own theme-manifest decoder verbatim so no host "
        + "re-serialises it — run the manifest-aware per-node derivation over `observation`, assert the "
        + "encoded flags equal expectedManifestFlags. usage-budget: decode `manifest`, pair each "
        + "nodeAreas entry's observation with its area, run the tree-level budget verification, assert "
        + "the encoded flags equal expectedBudgetFlags. manifest-validation (Phase 2133): decode "
        + "`manifest` with the host's tolerant decoder, run the manifest validation pass, assert the "
        + "encoded defects ({code, index, subject}, canonical JSON) equal expectedManifestDefects, in "
        + "order. A tier or flag kind outside a host's vocabulary "
        + "is REPORTED by name with the vector id, never skipped. "
        + "Palette attribution (Phase 1727): wherever a manifest-aware derivation attributes a rendered "
        + "fill to ONE token — the usage-budget arm's area share — it iterates the manifest's colour "
        + "tokens in canonical token-path order and the first token whose value matches wins. Canonical "
        + "token-path order compares paths segment by segment, a shorter prefix first, each segment by "
        + "Unicode code point (the order a depth-first walk of the DTCG tree yields when it visits every "
        + "group's members in ascending key order); DOCUMENT order plays no part, and two same-valued "
        + "tokens are LEGAL, not a defect. A host may satisfy this by yielding tokens from its walk in "
        + "that order or by ordering the palette at the attribution site — the attribution is the "
        + "contract, the mechanism is not — and the budget-same-valued-tokens-* vectors pin it. "
        + "design-seam-round-trip / design-seam-reject fixtures (DESIGN_SEAM.md): the design-provider "
        + "seam's records; decode with the decoder-named entry point (design-system-ref, design-brief, "
        + "design-request, design-result, design-exchange), then either re-encode byte-equal to "
        + "expectedFile or assert the structured refusal (expectedErrorCode exactly at expectedPath). "
        + "emitterProfiles (WIRE_FORMAT 11.4, 15.6): the declared constrained-emitter profiles, one lineage "
        + "per name, revisions oldest first. A revision's vectors are rows of the families above "
        + "(node-round-trip / op-round-trip / lenient-accept), so every codec host certifies them through "
        + "the legs it already runs; a host's emitter-acceptance leg reads every revision from its own "
        + "oldestAccepted entry onward and asserts each vector integer-only (when the revision claims it), "
        + "inside the revision's declared subset, and accepted. "
        + "See WIRE_FORMAT.md at this corpus root."
    )

    // Phase 548 — the canonical NodeKind enumeration: the emittable `kind.$type`
    // vocabulary the corpus exercises (the distinct kind names over the node
    // round-trip fixtures — canonical only; legacy decode-upgrade tags never
    // appear in a canonical node fixture). Generated here so it regenerates with
    // the corpus and cannot drift from the F# reference; every conformant host
    // pins its decoder's kind set against this (WIRE_FORMAT §11 cross-host
    // attestation guard). A host missing a kind fails its pin with the kind named.
    w.WriteStartArray("kinds")

    for k in kinds do
        w.WriteStringValue(k)

    w.WriteEndArray()

    // Phase 746 — the canonical FormFieldKind enumeration: the CONTROL
    // `kind.$type` vocabulary the corpus exercises, derived exactly the way
    // `kinds` is (from the encoded node round-trip fixtures, never a hand list).
    // `kinds` attests the NodeKind family; this attests the control family the
    // Go comment at `conformance_test.go` explicitly excluded from the node
    // sweep — the exclusion that let `DateRange` sit unadopted in four hosts.
    // Every conformant host pins its control vocabulary against this list.
    w.WriteStartArray("formFieldKinds")

    for k in formFieldKinds do
        w.WriteStringValue(k)

    w.WriteEndArray()

    // The canonical TreeOp enumeration: the `$type` discriminators `decodeOp`
    // accepts, derived the same way `kinds` is — from the ENCODED op round-trip
    // fixtures, never a hand list. The third attested family (WIRE_FORMAT §11.2).
    //
    // The op vocabulary already had a stronger pin than this one: `idl.json`'s
    // `ops` array carries the tags AND each op's wire field names AND their
    // optionality, and `JsonDecode.opWireFields` is held to it field-for-field.
    // What it did not have is the MANIFEST leg — and the two artefacts answer to
    // different readers. `idl.json` is the vocabulary the generated structural
    // layer is built from; `manifest.json` is what a conformant host's harness
    // loads, which is why every cross-host attestation reads it and none of them
    // reads the IDL. So a host with no op decode arm at all could pin nothing:
    // the node and control families named the gap for it and the op family had
    // no list for it to fail against. The asymmetry was the defect, not a
    // missing check.
    w.WriteStartArray("ops")

    for o in ops do
        w.WriteStringValue(o)

    w.WriteEndArray()

    // Phase 2451 — the declared emitter profiles (WIRE_FORMAT §11.4). Every vector
    // a revision names must be a row this emit authors, of a family every codec
    // host reads; a preserved row is not this emitter's to vouch for.
    let authored = entries |> List.map (fun e -> e.Id, e.Kind) |> Map.ofList

    writeEmitterProfiles w authored

    w.WriteStartArray("fixtures")

    for row in sorted do
        match row with
        | Authored e ->
            w.WriteStartObject()
            w.WriteString("id", e.Id)
            w.WriteString("kind", e.Kind)

            w.WriteString("since", Map.tryFind (e.Kind, e.Id) since |> Option.defaultValue currentTierVersion)

            w.WriteString("decoder", e.Decoder)
            w.WriteString("inputFile", e.InputFile)
            e.ExpectedFile |> Option.iter (fun f -> w.WriteString("expectedFile", f))

            e.ExpectedErrorCode
            |> Option.iter (fun c -> w.WriteString("expectedErrorCode", c))

            e.ExpectedPath |> Option.iter (fun p -> w.WriteString("expectedPath", p))

            // Phase 1935 — a multi-defect reject fixture's FULL defect list
            // (WIRE_FORMAT §29), in canonical order.
            if e.Kind = "reject" then
                match Map.tryFind e.Id RejectFixtures.expectedDefects with
                | Some defects ->
                    w.WriteStartArray("expectedDefects")

                    for (code, path) in defects do
                        w.WriteStartObject()
                        w.WriteString("code", DecodeErrorCode.toString code)
                        w.WriteString("path", path)
                        w.WriteEndObject()

                    w.WriteEndArray()
                | None -> ()

            w.WriteString("description", e.Description)
            w.WriteEndObject()
        // Verbatim, so a property this emitter does not model — or an order it
        // would not choose — survives untouched. The row keeps the internal
        // indentation it was written at, at this same depth, so the bytes land
        // back where they were.
        //
        // The leading break and indent are OURS to supply: WriteRawValue writes
        // the separating comma and then the bytes, and no pending indentation at
        // all — so without this the merged array reads `},{` and every preserved
        // row lands on the previous row. Two spaces per level is
        // JsonWriterOptions' own default, which `opts` above does not override.
        | Preserved(_, _, rawText) ->
            w.WriteRawValue("\n" + String.replicate (2 * w.CurrentDepth) " " + rawText, skipInputValidation = false)

    w.WriteEndArray()
    w.WriteEndObject()
    w.Flush()

/// Regenerate the corpus at `outputDir` from the F# fixture values. Deletes
/// and rewrites the three payload subdirectories so stale fixtures don't
/// linger after a rename.
let emit (outputDir: string) : unit =
    let nodesDir = Path.Combine(outputDir, "nodes")
    let opsDir = Path.Combine(outputDir, "ops")
    let rejectDir = Path.Combine(outputDir, "reject")
    let lenientDir = Path.Combine(outputDir, "lenient")
    let envelopeDir = Path.Combine(outputDir, "envelope")
    let elicitationDir = Path.Combine(outputDir, "elicitation")
    let cardsDir = Path.Combine(outputDir, "cards")

    for name in wholesaleDirectories do
        let d = Path.Combine(outputDir, name)

        if Directory.Exists d then
            Directory.Delete(d, true)

        Directory.CreateDirectory d |> ignore

    let entries = ResizeArray<FixtureEntry>()

    for (desc, node) in Fixtures.allNodes do
        let id = nodeIdStr node
        let rel = "nodes/" + id + ".json"
        File.WriteAllText(Path.Combine(nodesDir, id + ".json"), CanonicalJson.encodeNode node)

        entries.Add
            { Id = id
              Kind = "node-round-trip"
              InputFile = rel
              ExpectedFile = Some rel
              ExpectedErrorCode = None
              ExpectedPath = None
              Decoder = "node"
              Description = desc }

    // Node fixtures whose payload is a stored wire string keyed by an explicit
    // corpus id (the §21 shape-limit family — see `Fixtures.storedNodes` for why
    // they cannot be `Node` values, and why they are declared rather than
    // hand-authored into the corpus).
    for (id, desc, payload) in Fixtures.storedNodes do
        let rel = "nodes/" + id + ".json"
        File.WriteAllText(Path.Combine(nodesDir, id + ".json"), payload)

        entries.Add
            { Id = id
              Kind = "node-round-trip"
              InputFile = rel
              ExpectedFile = Some rel
              ExpectedErrorCode = None
              ExpectedPath = None
              Decoder = "node"
              Description = desc }

    for (name, op) in Fixtures.allOps do
        let id = opId name
        let rel = "ops/" + id + ".json"
        File.WriteAllText(Path.Combine(opsDir, id + ".json"), CanonicalJson.encodeOp op)

        entries.Add
            { Id = id
              Kind = "op-round-trip"
              InputFile = rel
              ExpectedFile = Some rel
              ExpectedErrorCode = None
              ExpectedPath = None
              Decoder = "op"
              Description = name }

    // Lenient-accept family (WIRE_FORMAT §16). The emitter itself PROVES the
    // §16 normalization law before writing anything: the shorthand and its
    // verbose twin must decode to byte-identical canonical re-encodings —
    // `encode(decode(shorthand)) == encode(decode(verbose))`. The proven bytes
    // become the fixture's expectedFile, so every conformant host is held to
    // exactly the law the F# reference just demonstrated.
    for lf in LenientFixtures.all do
        let decodeOrFail (label: string) (json: string) : string =
            match decodeNodeObj json with
            | Ok node -> CanonicalJson.encodeNode node
            | Error e -> failwithf "lenient fixture '%s': %s form failed to decode — %s" lf.Id label e.Message

        let fromShorthand = decodeOrFail "shorthand" lf.LenientJson
        let fromVerbose = decodeOrFail "verbose" lf.VerboseJson

        if fromShorthand <> fromVerbose then
            failwithf
                "lenient fixture '%s' violates the §16 normalization law:\n  shorthand → %s\n  verbose   → %s"
                lf.Id
                fromShorthand
                fromVerbose

        let inputRel = "lenient/" + lf.Id + ".json"
        let expectedRel = "lenient/" + lf.Id + ".expected.json"
        File.WriteAllText(Path.Combine(lenientDir, lf.Id + ".json"), lf.LenientJson)
        File.WriteAllText(Path.Combine(lenientDir, lf.Id + ".expected.json"), fromVerbose)

        entries.Add
            { Id = lf.Id
              Kind = "lenient-accept"
              InputFile = inputRel
              ExpectedFile = Some expectedRel
              ExpectedErrorCode = None
              ExpectedPath = None
              Decoder = "node"
              Description = lf.Description }

    // Envelope / tolerance family (WIRE_FORMAT §15). Like the lenient family, the
    // emitter PROVES the §15 law before writing: a round-trip fixture must
    // negotiate (Current/Behind) → tolerantly decode (unknown kinds preserved)
    // → re-render byte-identical to the input; a Foreign fixture must refuse with
    // FOREIGN_PROFILE at $.$profile. The proof runs the reference F# host's
    // `negotiateReencode` (Fuaran.Core.Wire.Versioning bridged to the UI codec),
    // so every conformant host is held to exactly the law the F# reference
    // demonstrated. Round-trip fixtures carry expectedFile = inputFile (the
    // re-render equals the canonical input); Foreign fixtures carry
    // expectedErrorCode + expectedPath like a reject.
    for ef in EnvelopeFixtures.all do
        let rel = "envelope/" + ef.Id + ".json"
        File.WriteAllText(Path.Combine(envelopeDir, ef.Id + ".json"), ef.Enveloped)

        match ef.Expect with
        | EnvelopeFixtures.RoundTrip ->
            match EnvelopeFixtures.negotiateReencode ef.Enveloped with
            | Ok reRendered when reRendered = ef.Enveloped -> ()
            | Ok other ->
                failwithf
                    "envelope fixture '%s' violates the §15 round-trip law:\n  in  → %s\n  out → %s"
                    ef.Id
                    ef.Enveloped
                    other
            | Error(code, path) ->
                failwithf "envelope fixture '%s' expected a round-trip but negotiate refused (%s at %s)" ef.Id code path

            entries.Add
                { Id = ef.Id
                  Kind = "envelope-round-trip"
                  InputFile = rel
                  ExpectedFile = Some rel
                  ExpectedErrorCode = None
                  ExpectedPath = None
                  Decoder = "node"
                  Description = ef.Description }
        | EnvelopeFixtures.ForeignRefuse ->
            match EnvelopeFixtures.negotiateReencode ef.Enveloped with
            | Error("FOREIGN_PROFILE", _) -> ()
            | Error(code, path) ->
                failwithf "envelope fixture '%s' expected FOREIGN_PROFILE, got %s at %s" ef.Id code path
            | Ok _ -> failwithf "envelope fixture '%s' expected a Foreign refusal but negotiate accepted it" ef.Id

            entries.Add
                { Id = ef.Id
                  Kind = "envelope-reject"
                  InputFile = rel
                  ExpectedFile = None
                  ExpectedErrorCode = Some "FOREIGN_PROFILE"
                  ExpectedPath = Some "$.$profile"
                  Decoder = "node"
                  Description = ef.Description }

    // Elicitation family (WIRE_FORMAT §18). Like the lenient/envelope families,
    // the emitter PROVES each law before writing: a round-trip fixture must
    // decode + re-encode byte-identically through its `decoder`-named entry
    // point; a reject must fail with exactly the expected code at the expected
    // path; an answer-conformance document must validate / refuse as declared.
    for ef in ElicitationFixtures.roundTrips do
        let rel = "elicitation/" + ef.Id + ".json"
        File.WriteAllText(Path.Combine(elicitationDir, ef.Id + ".json"), ef.Wire)

        match ElicitationFixtures.decodeReencode ef.Decoder ef.Wire with
        | Ok reencoded when reencoded = ef.Wire -> ()
        | Ok other ->
            failwithf
                "elicitation fixture '%s' violates the §18 round-trip law:\n  in  → %s\n  out → %s"
                ef.Id
                ef.Wire
                other
        | Error e ->
            failwithf "elicitation fixture '%s' expected a round-trip but decode refused (%s at %s)" ef.Id e.Code e.Path

        entries.Add
            { Id = ef.Id
              Kind = "elicitation-round-trip"
              InputFile = rel
              ExpectedFile = Some rel
              ExpectedErrorCode = None
              ExpectedPath = None
              Decoder = ef.Decoder
              Description = ef.Description }

    for ef in ElicitationFixtures.rejects do
        let rel = "elicitation/" + ef.Id + ".json"
        File.WriteAllText(Path.Combine(elicitationDir, ef.Id + ".json"), ef.Wire)

        match ef.Expect with
        | ElicitationFixtures.RoundTrip ->
            failwithf "elicitation fixture '%s' is in the reject list but expects a round-trip" ef.Id
        | ElicitationFixtures.Refuse(code, path) ->
            match ElicitationFixtures.decodeReencode ef.Decoder ef.Wire with
            | Error e when e.Code = code && Fuaran.Tests.ExpectedPath.extends e.Path path -> ()
            | Error e ->
                failwithf "elicitation fixture '%s' expected %s at %s, got %s at %s" ef.Id code path e.Code e.Path
            | Ok _ -> failwithf "elicitation fixture '%s' expected a refusal but decode accepted it" ef.Id

            entries.Add
                { Id = ef.Id
                  Kind = "elicitation-reject"
                  InputFile = rel
                  ExpectedFile = None
                  ExpectedErrorCode = Some code
                  ExpectedPath = Some path
                  Decoder = ef.Decoder
                  Description = ef.Description }

    for af in ElicitationFixtures.answerDocs do
        let rel = "elicitation/" + af.Id + ".json"
        File.WriteAllText(Path.Combine(elicitationDir, af.Id + ".json"), af.Wire)

        match af.Expect with
        | ElicitationFixtures.Accept ->
            match Fuaran.UI.OpStream.Abstractions.Elicitation.validateAnswerDocument af.Wire with
            | Ok() -> ()
            | Error e ->
                failwithf "elicitation answer fixture '%s' expected acceptance, got %s at %s" af.Id e.Code e.Path

            entries.Add
                { Id = af.Id
                  Kind = "elicitation-answer-accept"
                  InputFile = rel
                  ExpectedFile = Some rel
                  ExpectedErrorCode = None
                  ExpectedPath = None
                  Decoder = "elicitation-answer"
                  Description = af.Description }
        | ElicitationFixtures.RefuseAnswer(code, path) ->
            match Fuaran.UI.OpStream.Abstractions.Elicitation.validateAnswerDocument af.Wire with
            | Error e when e.Code = code && Fuaran.Tests.ExpectedPath.extends e.Path path -> ()
            | Error e ->
                failwithf
                    "elicitation answer fixture '%s' expected %s at %s, got %s at %s"
                    af.Id
                    code
                    path
                    e.Code
                    e.Path
            | Ok() -> failwithf "elicitation answer fixture '%s' expected a refusal but validation accepted it" af.Id

            entries.Add
                { Id = af.Id
                  Kind = "elicitation-answer-reject"
                  InputFile = rel
                  ExpectedFile = None
                  ExpectedErrorCode = Some code
                  ExpectedPath = Some path
                  Decoder = "elicitation-answer"
                  Description = af.Description }

    // Contract-card family (WIRE_FORMAT §25). Its own family and its own
    // directory: a card is not a node, so the node family's round-trip law —
    // stated over `CanonicalJson.encodeNode` — has nothing to say about it, and
    // folding these in would have changed what every host's node-corpus leg was
    // asserting. Same emitter-proves-the-law discipline as the families above.
    for cf in CardFixtures.roundTrips do
        let rel = "cards/" + cf.Id + ".json"
        File.WriteAllText(Path.Combine(cardsDir, cf.Id + ".json"), cf.Wire)

        match CardFixtures.decodeReencode cf.Decoder cf.Wire with
        | Ok reencoded when reencoded = cf.Wire -> ()
        | Ok other ->
            failwithf "card fixture '%s' violates the §25 round-trip law:\n  in  → %s\n  out → %s" cf.Id cf.Wire other
        | Error e ->
            failwithf "card fixture '%s' expected a round-trip but decode refused (%s at %s)" cf.Id e.Code e.Path

        entries.Add
            { Id = cf.Id
              Kind = "contract-card-round-trip"
              InputFile = rel
              ExpectedFile = Some rel
              ExpectedErrorCode = None
              ExpectedPath = None
              Decoder = cf.Decoder
              Description = cf.Description }

    for cf in CardFixtures.rejects do
        let rel = "cards/" + cf.Id + ".json"
        File.WriteAllText(Path.Combine(cardsDir, cf.Id + ".json"), cf.Wire)

        match cf.Expect with
        | CardFixtures.RoundTrip -> failwithf "card fixture '%s' is in the reject list but expects a round-trip" cf.Id
        | CardFixtures.Refuse(code, path) ->
            match CardFixtures.decodeReencode cf.Decoder cf.Wire with
            | Error e when e.Code = code && Fuaran.Tests.ExpectedPath.extends e.Path path -> ()
            | Error e -> failwithf "card fixture '%s' expected %s at %s, got %s at %s" cf.Id code path e.Code e.Path
            | Ok _ -> failwithf "card fixture '%s' expected a refusal but decode accepted it" cf.Id

            entries.Add
                { Id = cf.Id
                  Kind = "contract-card-reject"
                  InputFile = rel
                  ExpectedFile = None
                  ExpectedErrorCode = Some code
                  ExpectedPath = Some path
                  Decoder = cf.Decoder
                  Description = cf.Description }

    // Phase 2295 — the design-provider seam family (DESIGN_SEAM.md). Its own
    // directory and kinds: the records are not nodes, and a provider is
    // certified by these vectors alone. Same emitter-proves-the-law discipline
    // as the card family above.
    let designDir = Path.Combine(outputDir, DesignSeamFixtures.directory)

    let designRel (id: string) =
        DesignSeamFixtures.directory + "/" + id + ".json"

    let designReencode (v: DesignSeamFixtures.DesignVector) =
        match Fuaran.UI.Design.SeamCodec.reencode v.Decoder v.Wire with
        | Some r -> r
        | None -> failwithf "design fixture '%s' names decoder '%s', which the codec does not have" v.Id v.Decoder

    for v in DesignSeamFixtures.roundTrips do
        File.WriteAllText(Path.Combine(designDir, v.Id + ".json"), v.Wire)

        match designReencode v with
        | Ok reencoded when reencoded = v.Wire -> ()
        | Ok other ->
            failwithf "design fixture '%s' violates the round-trip law:\n  in  → %s\n  out → %s" v.Id v.Wire other
        | Error e ->
            failwithf "design fixture '%s' expected a round-trip but decode refused (%s at %s)" v.Id e.Message e.Path

        entries.Add
            { Id = v.Id
              Kind = "design-seam-round-trip"
              InputFile = designRel v.Id
              ExpectedFile = Some(designRel v.Id)
              ExpectedErrorCode = None
              ExpectedPath = None
              Decoder = v.Decoder
              Description = v.Description }

    let lenient, lenientExpected = DesignSeamFixtures.lenientAnnotation
    File.WriteAllText(Path.Combine(designDir, lenient.Id + ".json"), lenient.Wire)

    match designReencode lenient with
    | Ok reencoded when
        reencoded = File.ReadAllText(Path.Combine(designDir, lenientExpected + ".json"))
        && reencoded <> lenient.Wire
        ->
        ()
    | Ok other ->
        failwithf "design fixture '%s' did not normalise to '%s':\n  out → %s" lenient.Id lenientExpected other
    | Error e ->
        failwithf "design fixture '%s' expected leniency but decode refused (%s at %s)" lenient.Id e.Message e.Path

    entries.Add
        { Id = lenient.Id
          Kind = "design-seam-round-trip"
          InputFile = designRel lenient.Id
          ExpectedFile = Some(designRel lenientExpected)
          ExpectedErrorCode = None
          ExpectedPath = None
          Decoder = lenient.Decoder
          Description = lenient.Description }

    for v in DesignSeamFixtures.rejects do
        File.WriteAllText(Path.Combine(designDir, v.Id + ".json"), v.Wire)

        match v.Expect with
        | DesignSeamFixtures.RoundTrip ->
            failwithf "design fixture '%s' is in the reject list but expects a round-trip" v.Id
        | DesignSeamFixtures.Refuse(code, path) ->
            match designReencode v with
            | Error e when Fuaran.UI.Design.SeamCodec.SeamErrorCode.name e.Code = code && e.Path = path -> ()
            | Error e ->
                failwithf
                    "design fixture '%s' expected %s at %s, got %s at %s"
                    v.Id
                    code
                    path
                    (Fuaran.UI.Design.SeamCodec.SeamErrorCode.name e.Code)
                    e.Path
            | Ok _ -> failwithf "design fixture '%s' expected a refusal but decode accepted it" v.Id

            entries.Add
                { Id = v.Id
                  Kind = "design-seam-reject"
                  InputFile = designRel v.Id
                  ExpectedFile = None
                  ExpectedErrorCode = Some code
                  ExpectedPath = Some path
                  Decoder = v.Decoder
                  Description = v.Description }

    for rf in RejectFixtures.all do
        let rel = "reject/" + rf.Id + ".json"
        File.WriteAllText(Path.Combine(rejectDir, rf.Id + ".json"), rf.Json)

        entries.Add
            { Id = rf.Id
              Kind = "reject"
              InputFile = rel
              ExpectedFile = None
              ExpectedErrorCode = Some(DecodeErrorCode.toString rf.ExpectedCode)
              ExpectedPath = Some rf.ExpectedPath
              Decoder = (if rf.IsOp then "op" else "node")
              Description = rf.Description }

    // Co-emit the canonical wire-format JSON Schema (Phase 96) as the
    // published `schema.json` artefact. Generated from the same type contract
    // the corpus exercises (Fuaran.UI.Ops.SchemaGen); the stale-schema guard
    // test asserts byte-equality between this file and SchemaGen.wireFormatSchema.
    File.WriteAllText(Path.Combine(outputDir, "schema.json"), Fuaran.UI.Ops.SchemaGen.wireFormatSchema)

    // Phase 1647 — co-emit the IDL vocabulary copy, which was HAND-CARRIED.
    //
    // The manifest has pointed at `idl.json` since Phase 696, and nothing wrote
    // it: a human copied `src/Fuaran.UI.Idl/idl.json` across whenever they
    // remembered. The failure that makes is not a stale file, it is a stale
    // file NOBODY CAN SEE — the Phase 699 projection test compares
    // `WIRE_FORMAT.md` against the CORPUS copy, so when the copy is behind, the
    // spec and the copy are CONSISTENTLY behind and `--check-spec` goes green.
    // Phase 1122 watched the §11 Motion enum line keep eight cases that way.
    //
    // Copying it here (rather than hand-carrying, or leaving the guard alone to
    // catch it) is what makes the pointer honest: the artefact the manifest
    // names is now written by the same command that writes everything else the
    // manifest names. `IdlCopyTests` beside this is the authoring-side guard,
    // for the case where someone regenerates the vocabulary and not the corpus.
    match Fuaran.Tests.CorpusRoot.tryRepoRoot () with
    | Some repoRoot ->
        let authored = Path.Combine(repoRoot, "src", "Fuaran.UI.Idl", "idl.json")

        if File.Exists authored then
            let idlText = File.ReadAllText(authored).Replace("\r\n", "\n")

            // LF on every platform, matching every other emitted artefact — a
            // CR here is invisible to `git status` under the repo's eol=lf
            // normalisation and visible only to a byte-comparing consumer.
            File.WriteAllText(Path.Combine(outputDir, "idl.json"), idlText)

            // Phase 1691 — co-emit the ENUM CASE-TO-WIRE-TOKEN table, from the
            // same bytes, in the same act.
            //
            // A seventh question, and it is not answered by the artefact it is
            // derived from. `idl.json` carries the mapping, but a consumer has
            // to understand the whole IDL model to find it; `WIRE_FORMAT.md`
            // 3.5 publishes the closed sets from the same source but states the
            // WIRE side only, with no host-case column. Six of this
            // vocabulary's enums do NOT encode as their bare case name, so an
            // emitter that derives the token from the case name compiles
            // perfectly and emits `"polite"` where the fixture says
            // `"assertive"` — wrong in the direction that still builds, and the
            // defect Phase 1657 found by perturbation rather than by any gate.
            // This is the pairing, flat, per case, for any host to check
            // against.
            //
            // Derived here rather than hand-authored for the reason the copy
            // above is copied here rather than hand-carried: the artefact the
            // manifest names is written by the same command that writes
            // everything else the manifest names.
            Fuaran.Tests.EnumTokens.write outputDir (Fuaran.Tests.EnumTokens.ofIdlJson idlText)
        else
            failwithf "the authored IDL vocabulary is absent at %s — the corpus copy cannot be emitted." authored
    | None ->
        // Loud rather than silent: an emit that skipped this would leave the
        // hand-carry in place while looking like it had ended it.
        failwith
            "could not locate the repo root (Fuaran.sln) from the emitting assembly, so idl.json was not co-emitted."

    // Co-emit the canonical pre-emit DEFECT VOCABULARY (Phase 669). Distinct
    // from `schema.json`, which answers "is this payload legal on the wire?" —
    // this answers "what may a conformant host's pre-emit validator refuse?",
    // an AUTHORING-contract question the byte-parity legs are structurally blind
    // to. It is generated by reflecting over the defect DU and asking
    // `PreEmitValidate.describe`, so a new defect case lands here with no edit.
    Directory.CreateDirectory(Path.Combine(outputDir, "validator")) |> ignore

    File.WriteAllText(Path.Combine(outputDir, "validator", "defect-vocabulary.json"), DefectVocabulary.toJson ())

    // Co-emit the per-NodeKind RENDER-FIDELITY manifest (Phase 442). A fourth
    // question again: `schema.json` asks what is legal, `idl.json` what the
    // vocabulary is, `defect-vocabulary.json` what a validator may refuse — and
    // this one, for a given kind, which render tiers exist, what the
    // parity-checked fallback pins, and what is declared client-only rich. It
    // is generated from the `Fuaran.UI.RenderFidelity` declaration and changes
    // no wire byte. `--emit-fidelity <dir>` writes only this file, for the case
    // where the fixtures are not being regenerated.
    RenderFidelityArtifact.write outputDir

    // Co-emit the render-TEXT conformance family (Phase 1663). A fifth question,
    // and the first with an executable answer: for this slot, under these pinned
    // host sources, what TEXT does a conformant host read? It is written LAST of
    // the co-emitted artefacts on purpose — its vectors READ the node fixtures
    // this emit has just rewritten, and the writer refuses to publish a vector
    // whose expectation the reference resolver does not meet, so a fixture edit
    // that changes a pinned slot fails the emit rather than shipping a stale
    // claim. `--emit-render-text <dir>` writes only this file.
    RenderTextArtifact.write outputDir

    // Co-emit the number-FORMATTING family (Phase 1941): (value, CellFormat) →
    // text, proved against the shared formatter through the reference decoder.
    // A self-enumerated family in its own directory, so it is outside
    // `wholesaleDirectories` and this emit rewrites only its one file.
    // `--emit-formatting [<dir>]` writes only it.
    FormattingArtifact.write outputDir |> ignore

    // Co-emit the BINDING-PROPAGATION family (Phase 1764): (tree, write) -> the
    // stale readers, proved against `BindingGraph` through the reference
    // decoder. Self-enumerated in its own directory, outside
    // `wholesaleDirectories`. `--emit-binding-propagation [<dir>]` writes only it.
    BindingPropagationArtifact.write outputDir |> ignore

    // Co-emit the pre-emit VALIDATE family and the four host-tree APPLY
    // families (Phase 2381): each vector's expectation is the reference
    // validator's or apply path's own verdict. Both are self-enumerated
    // directories outside `wholesaleDirectories`, so this rewrites only their
    // files (never `apply/manifest.json`, which also carries Core's row).
    // `--emit-validate [<dir>]` and `--emit-apply [<dir>]` write only them.
    ValidateArtifact.write outputDir |> ignore
    ApplyArtifact.write outputDir |> ignore

    // The canonical NodeKind enumeration is the set of true wire `kind.$type`
    // discriminators over the node round-trip fixtures — extracted from the
    // *encoded* bytes, NOT `Kind.name` (which is a display tag that diverges from
    // the wire name for DataGrid: `Kind.name` → "Grid", wire `$type` → "DataGrid").
    //
    // Parsed at `wireJsonOptions`, not the reader default, in both this
    // enumeration and the form-field one below. The default 64 holds TODAY only
    // because every payload deep enough to exceed it is authored as a
    // `storedNodes` raw string rather than an `allNodes` typed value — a
    // property of the fixture partition, not of this code. A deep fixture
    // authored as a typed `Node` would throw the emitter here at 64 levels.
    let kinds =
        Fixtures.allNodes
        |> List.map (fun (_, n) ->
            use doc = JsonDocument.Parse(CanonicalJson.encodeNode n, wireJsonOptions)

            match doc.RootElement.GetProperty("kind").GetProperty("$type").GetString() with
            | null -> failwithf "node fixture '%s' has no kind.$type discriminator" (nodeIdStr n)
            | s -> s)
        |> List.distinct
        |> List.sortWith (fun a b -> String.CompareOrdinal(a, b))

    // The canonical FormFieldKind enumeration — same derivation, same source
    // bytes, one wire position deeper (see `controlKindsOf`).
    let formFieldKinds =
        Fixtures.allNodes
        |> List.collect (fun (_, n) ->
            use doc = JsonDocument.Parse(CanonicalJson.encodeNode n, wireJsonOptions)
            controlKindsOf doc.RootElement)
        |> List.distinct
        |> List.sortWith (fun a b -> String.CompareOrdinal(a, b))

    // The canonical TreeOp enumeration — same derivation as `kinds`, over the OP
    // fixtures rather than the node ones. Read off the encoded bytes for the same
    // reason: the union case name is a host-side display tag, `$type` is the wire.
    let ops =
        Fixtures.allOps
        |> List.map (fun (name, op) ->
            use doc = JsonDocument.Parse(CanonicalJson.encodeOp op, wireJsonOptions)

            match doc.RootElement.GetProperty("$type").GetString() with
            | null -> failwithf "op fixture '%s' has no $type discriminator" name
            | s -> s)
        |> List.distinct
        |> List.sortWith (fun a b -> String.CompareOrdinal(a, b))

    writeManifest outputDir kinds formFieldKinds ops (List.ofSeq entries)

    printfn
        "Emitted %d fixtures + %d kinds + %d form-field kinds + %d ops + schema.json to %s"
        entries.Count
        kinds.Length
        formFieldKinds.Length
        ops.Length
        outputDir

// ─── Load (test-time index) ──────────────────────────────────────────────────

/// The corpus root. Delegates to the ONE resolver (Phase 1647) —
/// `FUARAN_WIRE_FIXTURES` first, then the historical upward walk from the test
/// binary — and fails loudly if absent.
let findRoot () : string = Fuaran.Tests.CorpusRoot.find ()

let private requireStr (el: JsonElement) (name: string) : string =
    match el.TryGetProperty name with
    | true, v ->
        match v.GetString() with
        | null -> failwithf "manifest fixture property '%s' is null" name
        | s -> s
    | _ -> failwithf "manifest fixture missing required property '%s'" name

let private optStr (el: JsonElement) (name: string) : string option =
    match el.TryGetProperty name with
    | true, v ->
        match v.GetString() with
        | null -> None
        | s -> Some s
    | _ -> None

/// Phase 1935 — each reject fixture's `expectedDefects` (WIRE_FORMAT §29), as
/// (code, path) pairs in manifest order, keyed by fixture id. A fixture without
/// the property is absent from the map.
let expectedDefects () : Map<string, (string * string) list> =
    let root = findRoot ()
    use doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "manifest.json")))

    doc.RootElement.GetProperty("fixtures").EnumerateArray()
    |> Seq.choose (fun el ->
        match el.TryGetProperty "expectedDefects" with
        | true, ds ->
            let pairs =
                ds.EnumerateArray()
                |> Seq.map (fun d -> requireStr d "code", requireStr d "path")
                |> List.ofSeq

            Some(requireStr el "id", pairs)
        | _ -> None)
    |> Map.ofSeq

/// Parse `manifest.json` into the fixture index.
let load () : string * FixtureEntry list =
    let root = findRoot ()
    let manifestText = File.ReadAllText(Path.Combine(root, "manifest.json"))
    use doc = JsonDocument.Parse manifestText

    let entries =
        doc.RootElement.GetProperty("fixtures").EnumerateArray()
        |> Seq.map (fun el ->
            { Id = requireStr el "id"
              Kind = requireStr el "kind"
              InputFile = requireStr el "inputFile"
              ExpectedFile = optStr el "expectedFile"
              ExpectedErrorCode = optStr el "expectedErrorCode"
              ExpectedPath = optStr el "expectedPath"
              Decoder = requireStr el "decoder"
              Description = requireStr el "description" })
        |> List.ofSeq

    root, entries

/// Read a fixture payload by its manifest-relative path (e.g. "nodes/metric-1.json").
let readPayload (root: string) (relativePath: string) : string =
    let native = relativePath.Replace('/', Path.DirectorySeparatorChar)
    File.ReadAllText(Path.Combine(root, native))

let private loadStringArray (property: string) : string list =
    let root = findRoot ()
    let manifestText = File.ReadAllText(Path.Combine(root, "manifest.json"))
    use doc = JsonDocument.Parse manifestText

    match doc.RootElement.TryGetProperty property with
    | true, arr ->
        arr.EnumerateArray()
        |> Seq.map (fun el ->
            match el.GetString() with
            | null -> failwithf "manifest '%s' entry is null" property
            | s -> s)
        |> List.ofSeq
    | _ -> failwithf "manifest.json has no '%s' array — regenerate with --emit-corpus" property

/// The canonical NodeKind enumeration (the `kinds` array) from manifest.json —
/// the Phase 548 cross-host kind-set attestation anchor. Every conformant host
/// pins its decoder's recognised kind set against this generated list.
let loadKinds () : string list = loadStringArray "kinds"

/// The canonical FormFieldKind enumeration (the `formFieldKinds` array) from
/// manifest.json — the Phase 746 cross-host CONTROL-vocabulary attestation
/// anchor, the second discriminator family to gain one.
let loadFormFieldKinds () : string list = loadStringArray "formFieldKinds"

/// The canonical `TreeOp` enumeration (the `ops` array) from manifest.json — the
/// third discriminator family to gain a manifest leg, and the one whose absence
/// meant a host could certify every op fixture it happened to carry while
/// declaring nothing at all about the op vocabulary as a SET.
let loadOps () : string list = loadStringArray "ops"

/// Every `FormFieldKind` discriminator a corpus payload carries, in its two wire
/// carriers (`Form.fields[]` / `Filters.items[]`). Shared by the emitter's
/// derivation and the host attestation's fixture sweep, so the two cannot
/// disagree about where the control vocabulary lives.
let controlKindsIn (wire: string) : string list =
    use doc = JsonDocument.Parse(wire, wireJsonOptions)
    controlKindsOf doc.RootElement
