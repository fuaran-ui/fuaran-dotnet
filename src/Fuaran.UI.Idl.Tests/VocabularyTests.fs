module Fuaran.UI.VocabularyTests

#nowarn "3261" // DirectoryInfo.Parent is legitimately nullable here.

// ============================================================================
//  Phase 1181 — the regeneration triple, in-process.
//
//  This repo owns its wire vocabulary now (Fuaran-Core DECISIONS D14, this
//  repo's docs/DECISIONS.md D5: a domain's vocabulary lives in the domain's own
//  repo). What that ownership has to MEAN, to be worth anything, is that the
//  domain can regenerate its structural layer from its own files against the
//  packaged engine — no sibling checkout, no hand-run byte-copy, nothing read
//  from outside this repository.
//
//  The triple is three files this repo holds:
//
//    1. the VOCABULARY     — `src/Fuaran.UI.Idl/idl.json`
//    2. the SUPPORT record — `src/Fuaran.UI.Idl/support.json`
//    3. the HOST PRELUDE   — `src/Fuaran.UI/HostPrelude.fs`, NAMED by (2) rather
//                            than inlined into it: the generator never reads the
//                            prelude's text, and a copy of compiled source inside
//                            a JSON document would be a drift hazard manufactured
//                            to satisfy the word "data".
//
//  and the emission is `src/Fuaran.UI/Generated.fs`.
//
//  THE LOAD-BEARING DETAIL: the check reads (1) and (2) FROM THE COMMITTED BYTES,
//  not from the F# values beside them. Emitting from the in-memory `uiIdl` would
//  prove only that the generator is a function; it would say nothing about whether
//  the artifacts a second implementation (or a second language, or a reviewer
//  reading a diff) would consume actually describe the same vocabulary. Rendering
//  and parsing are asserted to be an inverse pair over the real ~41-kind
//  vocabulary here, which is the scale at which a gap would show.
//
//  `FUARAN_REGEN=1` rewrites all three artifacts instead of asserting, so a
//  deliberate vocabulary change is one command rather than a hand-edit of
//  generated code.
// ============================================================================

open System
open System.IO
open Expecto
open Fuaran.Core.Idl

open Fuaran.Core.Idl.Codegen.Types
// ─── Locating the repo's own files ─────────────────────────────────────────
//
// Climb from the test binary to the checkout root (the directory holding
// `Fuaran.sln`). Everything read below is inside THIS repository, which is the
// whole point of the phase — the previous guard resolved a sibling checkout at
// `../../../Fuaran-Core` and was silently a no-op wherever that was absent.

let private repoRoot: string =
    let rec climb (dir: DirectoryInfo option) =
        match dir with
        | None -> None
        | Some d ->
            if File.Exists(Path.Combine(d.FullName, "Fuaran.sln")) then
                Some d.FullName
            else
                climb (Option.ofObj d.Parent)

    match climb (Some(DirectoryInfo AppContext.BaseDirectory)) with
    | Some root -> root
    // FAIL, never skip. A conformance check that goes green without its inputs is
    // worse than no check — that is exactly how the retired byte-copy guard could
    // report success on a machine where it compared nothing at all.
    | None ->
        failwithf
            "could not locate the repository root (no Fuaran.sln above %s) — the regeneration triple lives in this repo and must be readable"
            AppContext.BaseDirectory

let private path (parts: string list) =
    Path.Combine(Array.ofList (repoRoot :: parts))

let private idlPath = path [ "src"; "Fuaran.UI.Idl"; "idl.json" ]
let private supportPath = path [ "src"; "Fuaran.UI.Idl"; "support.json" ]
let private generatedPath = path [ "src"; "Fuaran.UI"; "Generated.fs" ]

// Phase 2241 — the two authoring mirrors generated from the same vocabulary.
let private analyzerVocabularyPath =
    path [ "src"; "Fuaran.UI.Analyzers"; "VisualBasic"; "Vocabulary.Generated.cs" ]

// Phase 2880 — the declared-member table the decoder keeps undeclared members against.
let private wireShapesPath = path [ "src"; "Fuaran.UI.Ops"; "WireShapes.fs" ]

// Phase 2965 — the UpdateProp reach table and the typed writes it owns.
let private updatePropReachPath =
    path [ "src"; "Fuaran.UI.Ops"; "UpdatePropReach.fs" ]

let private enumMapPath =
    path [ "src"; "Fuaran.UI.CSharp"; "Facade"; "EnumMap.Generated.cs" ]

let private regenerating = Environment.GetEnvironmentVariable "FUARAN_REGEN" = "1"

/// Read a committed artifact exactly as it sits on disk. No trimming and no
/// newline normalisation: these are byte comparisons, and `.gitattributes` pins
/// LF in the working tree, so what is read is what is committed.
let private read (p: string) : string =
    if File.Exists p then File.ReadAllText p else ""

/// The one write path. Deliberately the only one — a check that can repair what
/// it is checking, without being asked, is the failure mode the retired sync
/// script's own header records (a bare run once erased 292 lines).
let private regenerate (p: string) (content: string) =
    File.WriteAllText(p, content)
    printfn "FUARAN_REGEN=1 — rewrote %s" p

let private expectArtifact (name: string) (p: string) (rendered: string) =
    if regenerating then
        regenerate p rendered
    else
        Expect.equal
            (read p)
            rendered
            (sprintf
                "%s is not what this repo's vocabulary sources render. Regenerate with FUARAN_REGEN=1 dotnet run --project src/Fuaran.UI.Idl.Tests"
                name)

// ─── The §15.4 classification (Phase 1670) ─────────────────────────────────
//
// `WIRE_FORMAT.md` §15.4 says the classification of a vocabulary change is
// "derivable, not hand-disciplined" via an IDL diff. The machinery to derive it
// has existed since Phase 700 and was wired to nothing, so the claim was true of
// the tool and false of the practice.
//
// This is the wiring, and it sits HERE rather than in a target of its own for the
// same reason the regeneration does: a deliberate vocabulary change goes through
// exactly one command, so that command is where the change can report its own
// class without anyone remembering to ask. It prints in BOTH modes — under
// `FUARAN_REGEN=1` it is the report; on the check path it is extra diagnosis
// attached to an assertion that is already failing.
//
// It never fails a run. §15.4's classification is advisory by design (the
// substrate's own diff says so in its header): a classifier that gated would make
// the hand-declared classification unfalsifiable, and the whole value of deriving
// it independently is that the two can disagree out loud.
let private reportProfileStep (committed: string) (rendered: string) =
    if committed <> rendered then
        match Fuaran.UI.WireProfile.reportBetween committed rendered with
        | Ok report -> printfn "%s%s%s" System.Environment.NewLine report System.Environment.NewLine
        | Error e ->
            // A malformed artifact is not a classification, and saying so is not
            // the same as saying "no change". The artifact assertion beside this
            // is the one that decides the run.
            printfn
                "%sWIRE_FORMAT.md 15.4 — could not classify this delta: %s%s"
                System.Environment.NewLine
                e
                System.Environment.NewLine

// ─── The emission ──────────────────────────────────────────────────────────

/// The generated module's name is a generator PARAMETER, which is why the tier's
/// copy and Core's certification snapshot were ever byte-identical modulo one
/// line. Here it is simply the name this repo compiles.
[<Literal>]
let private generatedModule = "Fuaran.UI.Generated"

let private emit (support: GenSupport) (idl: CheckedIdl) =
    // Phase 2039 — with the declared structural derivations appended
    // (`VocabularySupport.derivations`); an empty list is `fsharpModuleWith`
    // byte for byte.
    match
        Gen.fsharpModuleDerived
            support
            Fuaran.UI.VocabularySupport.derivations
            generatedModule
            idl
            (idl.Idl.Kinds |> List.map _.Tag)
    with
    | Ok s -> s
    | Error e -> failtestf "codegen rejected the UI vocabulary: %A" e

// SEQUENCED, and not as a default: the cases below share the three artifact files,
// and under `FUARAN_REGEN=1` the later ones READ what the earlier ones WRITE. Run in
// parallel, the regeneration of `Generated.fs` raced the write of `idl.json` and read
// an empty file — a failure that only ever appears on the regeneration path, i.e. the
// path taken by whoever is least able to tell it from a real vocabulary error.
[<Tests>]
let tests =
    testSequenced
    <| testList
        "Phase 1181 — the vocabulary regenerates in-process"
        [ testCase "idl.json is what this repo's vocabulary renders" (fun _ ->
              let rendered =
                  Artifact.renderWith Fuaran.UI.Vocabulary.uiIdlIdentity Fuaran.UI.Vocabulary.uiIdl
              // BEFORE the write, so the regeneration path classifies the delta it
              // is about to erase rather than a delta of nothing.
              reportProfileStep (read idlPath) rendered
              expectArtifact "src/Fuaran.UI.Idl/idl.json" idlPath rendered)

          testCase "support.json is what this repo's support document renders" (fun _ ->
              expectArtifact
                  "src/Fuaran.UI.Idl/support.json"
                  supportPath
                  (SupportArtifact.render Fuaran.UI.VocabularySupport.document))

          // The round-trip law, stated over the real vocabulary rather than a
          // reference one. It is asserted separately from the emission below
          // because the two failures mean different things: a parse that loses a
          // field is a codec defect, while an emission mismatch with a clean
          // round-trip is a generator or vocabulary change.
          testCase "the committed artifacts parse back to the canonical vocabulary" (fun _ ->
              match Artifact.parse (read idlPath) with
              | Error m -> failtestf "idl.json did not parse: %s" m
              | Ok parsed ->
                  Expect.equal
                      (Artifact.render parsed.Idl)
                      (Artifact.render (Artifact.canonicalise Fuaran.UI.Vocabulary.uiIdl))
                      "idl.json does not round-trip to the canonicalised vocabulary"

              match SupportArtifact.parse (read supportPath) with
              | Error m -> failtestf "support.json did not parse: %s" m
              | Ok doc ->
                  Expect.equal
                      (SupportArtifact.render doc)
                      (SupportArtifact.render Fuaran.UI.VocabularySupport.document)
                      "support.json does not round-trip")

          testCase "Generated.fs is what the committed triple regenerates" (fun _ ->
              // FROM BYTES — see the header. The parsed vocabulary is canonicalised
              // by the artifact's ordering contract, so the emission declares its
              // kinds in Ordinal order; that ordering is what this repo commits, and
              // adopting it was the one-time reordering Phase 1181 absorbed.
              let idl =
                  match Artifact.parse (read idlPath) with
                  | Ok v -> v
                  | Error m -> failtestf "idl.json did not parse: %s" m

              let support =
                  match SupportArtifact.parse (read supportPath) with
                  | Ok doc -> doc.Support
                  | Error m -> failtestf "support.json did not parse: %s" m

              let generated = emit support idl

              if regenerating then
                  regenerate generatedPath generated
              else
                  Expect.equal
                      (read generatedPath)
                      generated
                      "src/Fuaran.UI/Generated.fs is not what src/Fuaran.UI.Idl/{idl,support}.json regenerate. If the vocabulary changed deliberately: FUARAN_REGEN=1 dotnet run --project src/Fuaran.UI.Idl.Tests. If it did not, the generated file was hand-edited — it is generated output, and content it needs belongs in the support document beside the vocabulary.")

          // Phase 2241 — the authoring mirrors, FROM BYTES like `Generated.fs`. The
          // VB analyzer's vocabulary and the C# veneer's enum seam used to be hand
          // mirrors that test pins compared against the vocabulary after the fact;
          // they are emitted now, and the dialect's divergences are generator input
          // (`AuthoringDialect.fs`). A refusal lists every declaration to fix.
          // Phase 2880 — the declared-member table, FROM BYTES like `Generated.fs`.
          testCase "WireShapes.fs is what the committed idl.json renders" (fun _ ->
              expectArtifact
                  "src/Fuaran.UI.Ops/WireShapes.fs"
                  wireShapesPath
                  (Fuaran.UI.WireShapes.render (read idlPath)))

          // Phase 2965 — the UpdateProp reach table, FROM BYTES like `WireShapes.fs`.
          testCase "UpdatePropReach.fs is what the committed idl.json renders" (fun _ ->
              expectArtifact
                  "src/Fuaran.UI.Ops/UpdatePropReach.fs"
                  updatePropReachPath
                  (Fuaran.UI.WireShapes.renderUpdatePropReach (read idlPath)))

          testCase "the authoring mirrors are what the committed vocabulary regenerates" (fun _ ->
              let idl =
                  match Artifact.parse (read idlPath) with
                  | Ok v -> v
                  | Error m -> failtestf "idl.json did not parse: %s" m

              let emitted name (r: Result<string, string list>) =
                  match r with
                  | Ok s -> s
                  | Error es -> failtestf "%s: the generator refused:%s" name (String.concat "\n  " ("" :: es))

              let mirrors =
                  [ ("src/Fuaran.UI.Analyzers/VisualBasic/Vocabulary.Generated.cs",
                     analyzerVocabularyPath,
                     emitted "analyzer vocabulary" (Fuaran.UI.AuthoringMirrors.analyzerVocabulary idl.Idl))
                    ("src/Fuaran.UI.CSharp/Facade/EnumMap.Generated.cs",
                     enumMapPath,
                     emitted "C# enum seam" (Fuaran.UI.AuthoringMirrors.csharpEnumMap idl.Idl)) ]

              for (name, p, rendered) in mirrors do
                  if regenerating then
                      regenerate p rendered
                  else
                      Expect.equal
                          (read p)
                          rendered
                          (sprintf
                              "%s is not what src/Fuaran.UI.Idl/{idl.json,AuthoringDialect.fs} regenerate. If the vocabulary or the dialect changed deliberately: FUARAN_REGEN=1 dotnet run --project src/Fuaran.UI.Idl.Tests. If it did not, the generated file was hand-edited — a divergence belongs in AuthoringDialect.fs."
                              name))

          // The generator's refusals are the pin now, so they must be able to go
          // red. Each perturbation is one a session could plausibly make; the
          // generator has to name it rather than emit around it.
          testCase "the authoring-mirror generator refuses a stale or missing declaration" (fun _ ->
              let idl = Fuaran.UI.Vocabulary.uiIdl

              let refused (label: string) (idl': Idl) (needle: string) =
                  match Fuaran.UI.AuthoringMirrors.analyzerVocabulary idl' with
                  | Ok _ -> failtestf "%s: the generator emitted instead of refusing" label
                  | Error es ->
                      Expect.isTrue
                          (es |> List.exists (fun e -> e.Contains(needle: string)))
                          (sprintf "%s: no refusal names %s; got %A" label needle es)

              let mapKind tag f (v: Idl) =
                  { v with
                      Kinds = v.Kinds |> List.map (fun k -> if k.Tag = tag then f k else k) }

              // A new STRUCTURED field with no child element and no declaration.
              let probeField =
                  { (List.head (List.head idl.Kinds).Fields) with
                      Name = "probeRows"
                      Type = TList(TRecord("StaticRows", [])) }

              refused
                  "undeclared structured field"
                  (idl
                   |> mapKind "Heading" (fun k ->
                       { k with
                           Fields = k.Fields @ [ probeField ] }))
                  "Heading.probeRows"

              // A declared GAP whose field has gone: the declaration is stale.
              refused
                  "orphaned unspelled declaration"
                  (idl
                   |> mapKind "Button" (fun k ->
                       { k with
                           Fields = k.Fields |> List.filter (fun f -> f.Name <> "icon") }))
                  "Button.icon"

              // A dialect convenience that has become a wire kind.
              refused
                  "convenience shadowing a kind"
                  { idl with
                      Kinds =
                          idl.Kinds
                          @ [ { (List.head idl.Kinds) with
                                  Tag = "Stack" } ] }
                  "<Stack>"

              // And the unperturbed vocabulary emits, so the cases above are red
              // for their perturbation rather than for everything.
              match Fuaran.UI.AuthoringMirrors.analyzerVocabulary idl with
              | Ok _ -> ()
              | Error es -> failtestf "the real vocabulary was refused: %A" es)

          // Phase 1152 — the `Action.Dispatch` in-process-only marking, pinned at
          // all three of its stations.
          //
          // Deliberately NOT covered by the two artifact tests above, and the
          // distinction is the reason this case exists: those assert that the
          // committed bytes are what the SOURCES render, so deleting
          // `InProcessOnly = true` from `Vocabulary.fs` and regenerating leaves
          // them perfectly green. They pin agreement; this pins the CLAIM.
          //
          // The claim has three parts because it can be lost in three places —
          // the declaration (someone edits the vocabulary), the artifact (the
          // annotation stops being projected, which is what every other host
          // reads), and the emission (the F# backend stops rendering it, which is
          // what a .NET author sees). `Fuaran.Core.Idl.Codegen` owns the exact
          // attribute text, so this asserts the parts that are THIS repo's claim
          // — that a member is marked, and that the mark reaches the generated
          // declaration of this case — rather than restating the engine's wording.
          testCase "Action.Dispatch is declared, projected and emitted as in-process-only" (fun _ ->
              let dispatchCase =
                  Fuaran.UI.Vocabulary.uiIdl.Unions
                  |> List.tryFind (fun u -> u.Name = "Action")
                  |> Option.bind (fun u -> u.Cases |> List.tryFind (fun c -> c.Tag = "Dispatch"))

              match dispatchCase with
              | None -> failtest "the vocabulary declares no `Action.Dispatch` case"
              | Some c ->
                  Expect.isTrue
                      c.Annotations.InProcessOnly
                      "the vocabulary no longer declares `Action.Dispatch` in-process-only — the `msg` payload has no wire projection, so the marking is the only thing telling an author its value is lost across a wire boundary"

              Expect.stringContains
                  (read idlPath)
                  "\"inProcessOnly\": true"
                  "idl.json carries no `inProcessOnly` annotation — every non-.NET host reads the marking from this artifact, not from the F# sources"

              // The emitted line for this case, located by its declaration rather
              // than by a whole-file substring: an `Obsolete` attribute anywhere in
              // a 3000-line module would satisfy a bare `stringContains` even if it
              // sat on some other member entirely.
              let dispatchLine =
                  (read generatedPath).Split('\n')
                  |> Array.tryFind (fun l -> l.Contains "| " && l.Contains "Dispatch of msg:")

              match dispatchLine with
              | None -> failtest "Generated.fs declares no `Dispatch of msg:` case"
              | Some l ->
                  Expect.stringContains
                      l
                      "System.Obsolete"
                      "the generated `Action.Dispatch` case carries no `Obsolete` attribute — an author reaching for the case gets no compiler signal that its payload does not survive the wire")

          // The prelude the support document NAMES has to be there, or the
          // regenerated module does not compile — a failure that would otherwise
          // surface as an unrelated build break in Fuaran.UI.
          testCase "the named host prelude exists and declares the named module" (fun _ ->
              match Fuaran.UI.VocabularySupport.document.HostPrelude with
              | None -> failtest "the support document names no host prelude, but the vocabulary has hosted slots"
              | Some prelude ->
                  let resolved =
                      Path.GetFullPath(Path.Combine(Path.GetDirectoryName supportPath, prelude.Path))

                  Expect.isTrue
                      (File.Exists resolved)
                      (sprintf
                          "the support document names a host prelude at '%s', which resolves to %s"
                          prelude.Path
                          resolved)

                  Expect.stringContains
                      (File.ReadAllText resolved)
                      ("module " + prelude.Module)
                      "the named host prelude does not declare the module the support document names") ]

// ─── Phase 1869 — the vocabulary documents itself, once ────────────────────
//
// The doc table in `Vocabulary.fs` is the ONE source of the vocabulary's docs: every kind,
// field, union, case, enum, enum case, record and op carries an authored `doc` annotation,
// which `idl.json` carries and `Generated.fs` prints as its `///` summaries. The table is keyed
// by declaration, so these three checks are what keep it true: a declaration with no entry, an
// entry naming no declaration (a renamed or removed member), and a key written twice.
[<Tests>]
let docTests =
    testList
        "Phase 1869 — every vocabulary declaration is documented in the IDL"
        [ testCase "every declaration has a doc entry" (fun _ ->
              let documented = Set.ofList Fuaran.UI.Vocabulary.docTableKeys

              let missing =
                  Fuaran.UI.Vocabulary.docKeys Fuaran.UI.Vocabulary.uiIdl
                  |> List.filter (fun k -> not (documented.Contains k))

              Expect.isEmpty
                  missing
                  "these declarations have no entry in Vocabulary.fs's doc table — add one line each, what the member IS, for an author hovering over it")

          testCase "every doc entry names a declaration" (fun _ ->
              let declared = Set.ofList (Fuaran.UI.Vocabulary.docKeys Fuaran.UI.Vocabulary.uiIdl)

              let stale =
                  Fuaran.UI.Vocabulary.docTableKeys
                  |> List.filter (fun k -> not (declared.Contains k))

              Expect.isEmpty
                  stale
                  "these doc entries in Vocabulary.fs name no declaration — the member was renamed or removed; move or delete the entry")

          testCase "no doc key is written twice" (fun _ ->
              let twice =
                  Fuaran.UI.Vocabulary.docTableKeys
                  |> List.countBy id
                  |> List.filter (fun (_, n) -> n > 1)
                  |> List.map fst

              Expect.isEmpty twice "these keys appear more than once in Vocabulary.fs's doc table")

          testCase "the docs ride the published artifact" (fun _ ->
              // A doc is a declaration's annotation, so the artifact carries it; this is the claim
              // the other hosts read it from. One per declaration kind is enough to fail when the
              // table stops being laid over the vocabulary.
              let idl = Fuaran.UI.Vocabulary.uiIdl
              let undocumented (a: Annotations) = a.Doc.IsNone

              Expect.isFalse
                  (idl.Kinds |> List.exists (fun k -> undocumented k.Annotations))
                  "a kind carries no doc annotation"

              Expect.isFalse
                  (idl.Unions |> List.exists (fun u -> undocumented u.Annotations))
                  "a union carries no doc annotation"

              Expect.isFalse
                  (idl.Enums
                   |> List.exists (fun e -> e.Cases |> List.exists (fun c -> undocumented (e.AnnotationsOf c))))
                  "an enum case carries no doc annotation") ]
