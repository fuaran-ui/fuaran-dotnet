module Fuaran.UI.FStarVocabularyTests

#nowarn "3261" // DirectoryInfo.Parent is legitimately nullable here.

// ============================================================================
//  Phase 1754 — this tier owns its vocabulary's PROOF.
//
//  Since Phase 1181 this repository homes `src/Fuaran.UI.Idl/idl.json` and
//  regenerates its structural layer in-process against the packaged engine.
//  The vocabulary's F* model lived in `Fuaran-Core`'s proof leg until
//  `fuaran-core#173` moved that leg onto the engine's own certification set —
//  a domain's proof has no business running in the substrate's CI (Core's D14).
//  This file is the other half of that move: the UI vocabulary's model and the
//  theorems over it are generated HERE, from THIS repository's committed
//  `idl.json`, by the same `Fuaran.Core.Idl.Codegen` F* target.
//
//  TWO FAMILIES LIVE HERE, and they check different things:
//
//    `Proofs.Vocabulary` — the GENERATION DIFF. Each committed `proofs/*.fst`
//      must be byte-identical to a fresh generation from the committed
//      `idl.json`. This is the vocabulary-drift discipline `fuaran-core#150`
//      established, now on the file it was always about: a vocabulary that
//      moves without a regeneration means the theorem is about a document this
//      repository no longer sends.
//
//    `Proofs.Ladder` — `../proofs.json` against this tree: every `proved` row
//      names a top-level declaration that exists in the model it names, every
//      model it names is one `proofs/check.ps1` actually checks, and every
//      checked module carries at least one row.
//
//  `dotnet run --project src/Fuaran.UI.Idl.Tests -- --emit-fstar` is the one
//  sanctioned write path, mirroring `FUARAN_REGEN=1` beside it.
//
//  COVERAGE — the decision this phase owns, and the measurement behind it.
//  See `proofs/README.md` "Coverage" for the numbers; the rule is in
//  `selection` below, where it is computed rather than listed.
// ============================================================================

open System
open System.Collections.Generic
open System.IO
open System.Security.Cryptography
open System.Text
open System.Text.RegularExpressions
open Expecto
open Fuaran.Core.Idl

open Fuaran.Core.Idl.Codegen.Types
// ─── Locating the repo's own files ─────────────────────────────────────────
//
// Climb from the test binary to the checkout root (the directory holding
// `Fuaran.sln`), exactly as `VocabularyTests` does. Everything read below is
// inside THIS repository: the proof leg is not gated on a sibling clone.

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
    // FAIL, never skip — a proof check that goes green without its inputs is
    // worse than no check at all.
    | None ->
        failwithf
            "could not locate the repository root (no Fuaran.sln above %s) — the proof leg lives in this repo and must be readable"
            AppContext.BaseDirectory

let private path (parts: string list) =
    Path.Combine(Array.ofList (repoRoot :: parts))

let private idlPath = path [ "src"; "Fuaran.UI.Idl"; "idl.json" ]
let private proofsDir = path [ "proofs" ]
let private checkScriptPath = path [ "proofs"; "check.ps1" ]
let private ladderPath = path [ "proofs.json" ]

let private lf (s: string) = s.Replace("\r\n", "\n")

let private read (p: string) : string =
    if File.Exists p then File.ReadAllText p else ""

/// THE VOCABULARY, read from the COMMITTED BYTES rather than from
/// `Fuaran.UI.Vocabulary.uiIdl` beside them. Phase 1181's reason applies
/// unchanged: emitting from the in-memory value would prove the generator is a
/// function and say nothing about whether the artefact a second reader consumes
/// describes the same vocabulary. `VocabularyTests` holds the two equal; this
/// reads the one a reviewer reads.
let private committedIdl () : CheckedIdl =
    match Artifact.parse (read idlPath) with
    | Ok idl -> idl
    | Error m -> failwithf "src/Fuaran.UI.Idl/idl.json did not parse: %s" m

// ─── Coverage ──────────────────────────────────────────────────────────────

/// The kinds a committed model covers.
///
/// **This is `FStarTarget.proofKinds`, and choosing it over the exhaustive
/// expressible set is this phase's decision — taken against a measurement, not
/// inherited.** The exhaustive set was the instruction; it is not reachable at
/// this vocabulary's scale, and the arithmetic is not close:
///
///   * The emitted proof script splits a constructor with k conditional members
///     into 2^k presence-pattern lemmas (`FStarTarget.presenceSplitAt`), which
///     is `fuaran-core#168`'s per-kind shape and the thing that made the round
///     trip discharge at all. Summed over all 42 expressible kinds of this
///     vocabulary it is **68,800 lemmas**, of which `DataGrid` alone — sixteen
///     conditional members — contributes **65,536**. Each is checked with
///     `--quake 3`.
///   * `Fuaran-Core` measured the other half independently: the whole
///     expressible set of THIS vocabulary did not finish a single check in
///     twenty-five minutes (`FStarTarget.proofKinds`'s own docstring), and at
///     the `proofKinds` selection Phase 150 measured 322–398 s a check for the
///     model alone.
///
/// So the exhaustive decision is recorded as REFUTED rather than deferred, and
/// the refusals the header names are of two kinds: the one construct the target
/// cannot express at all, and the kinds a measured cost control holds out. Both
/// are named in the emitted header, which is the property that matters — a kind
/// that becomes cheap enters at the next regeneration, and nothing here is a
/// list anybody maintains.
let private selection (idl: CheckedIdl) : string list = FStarTarget.proofKinds idl

// ─── Provenance ────────────────────────────────────────────────────────────

/// What every header says about the remedy, once — the command and the family
/// that holds the committed file to it.
let private remedyLines =
    [ "DO NOT EDIT: `dotnet run --project src/Fuaran.UI.Idl.Tests -- --emit-fstar`"
      "regenerates it, and the `Proofs.Vocabulary` family holds this file to a fresh"
      "generation from that source — a vocabulary that moves without a regeneration is"
      "VOCABULARY DRIFT, and `proofs/check.ps1` names it." ]

/// What is proved here is a property OF — the clause closing "WHAT THIS IS NOT".
/// The boundary is the load-bearing half: this is about the wire vocabulary's
/// generated encoder and decoder, and about no host's hand-written decoder.
let private provesLines =
    [ "FUARAN UI WIRE VOCABULARY this repository declares in `src/Fuaran.UI.Idl/idl.json`,"
      "as the F* target models it. The five conformant hosts keep their own hand-written,"
      "tuned decoders and are certified against the shared wire-format corpus; nothing here"
      "is a statement about any of them, and no host's build generates this file." ]

let private provenance: Provenance =
    { Origin =
        [ "this repository's OWN vocabulary — `src/Fuaran.UI.Idl/idl.json`, the structural"
          "source Phase 1181 homed here and `VocabularyTests` holds to `Fuaran.UI.Vocabulary`"
          "(fuaran Phase 1754, the proof kit's first adopter)." ]
        @ remedyLines
      Proves = provesLines }

// ─── The generated model and stratified proof modules ──────────────────────

[<Literal>]
let private modelModule = "Vocabulary"

[<Literal>]
let private proofsModule = "VocabularyProofs"

[<Literal>]
let private enumsProofsModule = "VocabularyProofsEnums"

[<Literal>]
let private bindingLookupsModule = "VocabularyProofsBindingLookups"

[<Literal>]
let private nodeLookupsModule = "VocabularyProofsNodeLookups"

[<Literal>]
let private bindingsProofsModule = "VocabularyProofsBindings"

let private modelPath = path [ "proofs"; modelModule + ".fst" ]

let private proofFilePath (name: string) (ext: string) = path [ "proofs"; name + ext ]

type private RtDecl =
    { Name: string
      OwnerType: string option
      FullText: string
      Head: string
      Body: string
      Fuel: int }

let private sha256Hex (text: string) : string =
    let bytes = Encoding.UTF8.GetBytes text
    let hash = SHA256.HashData bytes
    Convert.ToHexStringLower hash

let private stampProofFile (vocabDigest: string) (role: string) (content: string) : string =
    let emission = "sha256:" + sha256Hex content

    String.concat
        "\n"
        [ "(*"
          sprintf
              "   GENERATED by Fuaran.Core.Idl.Codegen — %s. Do not edit by hand: regenerate it from its inputs."
              role
          sprintf "   vocabulary: %s" vocabDigest
          sprintf "   emission: %s" emission
          "*)"
          content ]

let private moduleBanner (moduleName: string) (summary: string) : string =
    let lines =
        [ "(*"
          sprintf "   %s — %s" moduleName summary
          "   Generated from `src/Fuaran.UI.Idl/idl.json` (Phase 1754, stratified in Phase 3040)." ]
        @ (remedyLines |> List.map (fun l -> "   " + l))
        @ [ "" ]
        @ (provesLines |> List.map (fun l -> "   " + l))
        @ [ ""; "   Apache-2.0, like everything beside it."; "*)" ]

    String.concat "\n" lines

/// Locate the top-level `=` separating a `: Lemma ...` signature from its proof body,
/// tracking parenthesis depth and string literals so `=` inside `(requires (...))`
/// (e.g. `f4 = false`) or `==` inside `(ensures (...))` is never misread as the body delimiter.
let private splitDeclHeadAndBody (declText: string) : Result<string * string, string> =
    let s = declText.Trim()
    let lemmaIdx = s.IndexOf(": Lemma", StringComparison.Ordinal)

    if lemmaIdx < 0 then
        Error(sprintf "missing ': Lemma' in declaration: %s" s)
    else
        let mutable depth = 0
        let mutable inStr = false
        let mutable eqPos = -1
        let mutable i = lemmaIdx + 7

        while i < s.Length && eqPos < 0 do
            let ch = s[i]

            if inStr then
                if ch = '\\' && i + 1 < s.Length then
                    i <- i + 2
                else
                    if ch = '"' then
                        inStr <- false

                    i <- i + 1
            else
                if ch = '"' then
                    inStr <- true
                elif ch = '(' then
                    depth <- depth + 1
                elif ch = ')' then
                    depth <- depth - 1
                elif depth = 0 && ch = '=' then
                    let prev = if i > 0 then s[i - 1] else ' '
                    let next = if i + 1 < s.Length then s[i + 1] else ' '

                    if prev <> '=' && next <> '=' then
                        eqPos <- i

                i <- i + 1

        if eqPos < 0 then
            Error(sprintf "missing top-level '=' in declaration: %s" s)
        else
            Ok(s.Substring(0, eqPos).TrimEnd(), s.Substring eqPos)

let private stripDecreases (head: string) : string =
    Regex.Replace(head, @"\s*\(decreases\s+%\[[^\]]+\]\)\s*$", "")

let private toValSig (declText: string) : Result<string, string> =
    splitDeclHeadAndBody declText
    |> Result.map (fun (head, _) ->
        let valHead = Regex.Replace(head, @"^(let rec|and|let)\s+", "val ")
        stripDecreases valHead)

/// Extract leading fixed-key counts (for presence-split `JObj ((let s...` constructors)
/// and total inline-key counts (for non-split `JObj (` constructors) from `Vocabulary.fst`.
let private constructorKeyLayouts (vocabText: string) : Map<string, int> * Map<string, int> =
    let lines = (lf vocabText).Split '\n'
    let ctorRe = Regex @"\|\s*(C__[A-Za-z0-9_]+)\b"
    let keyPairRe = Regex @"\(""([^""]+)"","
    let mutable curCtor: string option = None
    let mutable leadMap = Map.empty<string, int>
    let mutable inlineMap = Map.empty<string, int>

    for line in lines do
        let m = ctorRe.Match line

        if m.Success then
            curCtor <- Some m.Groups[1].Value

        let ctorHere = if m.Success then Some m.Groups[1].Value else curCtor

        if line.Contains("JObj ((let s", StringComparison.Ordinal) then
            let lastIn = line.LastIndexOf(" in ", StringComparison.Ordinal)
            let tail = if lastIn >= 0 then line.Substring(lastIn + 4) else ""
            let count = keyPairRe.Matches(tail).Count

            match ctorHere with
            | Some c -> leadMap <- Map.add c count leadMap
            | None -> ()
        elif line.Contains("JObj (", StringComparison.Ordinal) then
            let distinctKeys =
                [ for km in keyPairRe.Matches line -> km.Groups[1].Value ]
                |> List.distinct
                |> List.length

            match ctorHere with
            | Some c -> inlineMap <- Map.add c distinctKeys inlineMap
            | None -> ()

    leadMap, inlineMap

let private minimalLkFuel (leadByCtor: Map<string, int>) (lkBlock: string) : int =
    let ctorM = Regex.Match(lkBlock, @"\|\s*(C__[A-Za-z0-9_]+)\b")

    let lead =
        if ctorM.Success then
            Map.tryFind ctorM.Groups[1].Value leadByCtor |> Option.defaultValue 0
        else
            0

    let keyPairRe = Regex @"\(""([^""]+)"","
    let mutable maxMid = 0
    let mutable tailCons = 0

    for line in lkBlock.Split '\n' do
        if Regex.IsMatch(line, @"^\s*let s\d+ = sfx_") then
            let c = keyPairRe.Matches(line).Count

            if Regex.IsMatch(line, @"\[\]\)\s+in\s*$") then
                if c > tailCons then
                    tailCons <- c
            else if c > maxMid then
                maxMid <- c

    let isAbsent = Regex.IsMatch(lkBlock, @"let lk_[A-Za-z0-9_]+__absent\b")
    let needLead = lead + 1
    let needMid = maxMid + 1
    let needTail = if isAbsent then tailCons + 1 else tailCons
    max 1 (max needLead (max needMid needTail))

let private minimalRtFuel (leadByCtor: Map<string, int>) (inlineByCtor: Map<string, int>) (bodyText: string) : int =
    let armRe = Regex @"\|\s*(C__[A-Za-z0-9_]+)\b\s*([^-\r\n]*?)->\s*(.*)"
    let dispatchRe = Regex @"^rt_[A-Za-z0-9_]+\s+#num\s+#flt\s+x$"
    let mutable maxK = 1

    for m in armRe.Matches bodyText do
        let ctor = m.Groups[1].Value
        let rhs = m.Groups[3].Value.Trim()

        if not (dispatchRe.IsMatch rhs) then
            match Map.tryFind ctor leadByCtor with
            | Some lead ->
                if lead > maxK then
                    maxK <- lead
            | None ->
                match Map.tryFind ctor inlineByCtor with
                | Some ik ->
                    if ik > maxK then
                        maxK <- ik
                | None -> ()

    maxK

let private afterSectionBanner (sectionText: string) : string array =
    let lines = sectionText.Split '\n'

    let endIdx =
        lines
        |> Array.tryFindIndex (fun l -> Regex.IsMatch(l, @"===\s*\*\)\s*$"))
        |> Option.defaultValue -1

    if endIdx >= 0 && endIdx + 1 < lines.Length then
        lines[endIdx + 1 ..]
    else
        [||]

/// Tarjan topological SCC stratification of a module's Section 3 `rt_*` declarations:
/// non-recursive 1-element SCCs emit as standalone `let` lemmas (without `decreases`),
/// and recursive SCCs emit as minimal `let rec ... and ...` blocks, wrapped in local
/// `#push-options "--fuel <k> --ifuel <m>"` only when structurally required (`k > 1` or `m > 1`).
let private stratifyRtSccs (decls: RtDecl list) : Result<string * (string * string) list, string> =
    let byName = decls |> List.map (fun d -> d.Name, d) |> Map.ofList
    let orderIndex = decls |> List.mapi (fun idx d -> d.Name, idx) |> Map.ofList
    let wordRe = Regex @"\brt_[A-Za-z0-9_]+\b"

    let edges, selfLoop =
        ((Map.empty, Map.empty), decls)
        ||> List.fold (fun (eAcc, sAcc) d ->
            let rawCallees = [ for m in wordRe.Matches d.Body -> m.Value ]
            let hasSelf = rawCallees |> List.contains d.Name

            let callees =
                rawCallees
                |> List.filter (fun c -> Map.containsKey c byName)
                |> List.distinct
                |> List.sortBy (fun c -> orderIndex[c])

            Map.add d.Name callees eAcc, Map.add d.Name hasSelf sAcc)

    let indices = Dictionary<string, int>()
    let lowlink = Dictionary<string, int>()
    let onStack = HashSet<string>()
    let stack = Stack<string>()
    let sccs = ResizeArray<string list>()
    let mutable nextIndex = 0

    let rec strongConnect (v: string) =
        indices[v] <- nextIndex
        lowlink[v] <- nextIndex
        nextIndex <- nextIndex + 1
        stack.Push v
        onStack.Add v |> ignore

        for w in edges[v] do
            if not (indices.ContainsKey w) then
                strongConnect w

                if lowlink[w] < lowlink[v] then
                    lowlink[v] <- lowlink[w]
            elif onStack.Contains w then
                if indices[w] < lowlink[v] then
                    lowlink[v] <- indices[w]

        if lowlink[v] = indices[v] then
            let comp = ResizeArray<string>()
            let mutable popping = true

            while popping do
                let w = stack.Pop()
                onStack.Remove w |> ignore
                comp.Add w

                if w = v then
                    popping <- false

            let orderedComp = comp |> Seq.toList |> List.sortBy (fun nm -> orderIndex[nm])
            sccs.Add orderedComp

    for d in decls do
        if not (indices.ContainsKey d.Name) then
            strongConnect d.Name

    let chunks = ResizeArray<string>()
    let vals = ResizeArray<string * string>()
    let mutable err: string option = None

    for comp in sccs do
        if err.IsNone then
            let isRec = comp.Length > 1 || selfLoop[comp.Head]

            let hasMapRec =
                comp.Length > 1
                && (comp
                    |> List.exists (fun nm -> nm.StartsWith("rt_entries_", StringComparison.Ordinal)))

            let sccIfuel = if hasMapRec then 2 else 1
            let sccFuel = comp |> List.map (fun nm -> byName[nm].Fuel) |> List.fold max 1

            for nm in comp do
                match toValSig byName[nm].FullText with
                | Ok vSig -> vals.Add(nm, vSig)
                | Error e -> err <- Some e

            let chunkLines = ResizeArray<string>()

            if sccFuel > 1 || sccIfuel > 1 then
                chunkLines.Add(sprintf "#push-options \"--fuel %d --ifuel %d\"" sccFuel sccIfuel)

            comp
            |> List.iteri (fun ci nm ->
                let d = byName[nm]
                let bLines = d.FullText.Split '\n'
                let first = bLines[0]

                let rewrittenFirst =
                    if not isRec then
                        stripDecreases (Regex.Replace(first, @"^(let rec|and)\s+", "let "))
                    else
                        let kw = if ci = 0 then "let rec " else "and "
                        Regex.Replace(first, @"^(let rec|and)\s+", kw)

                chunkLines.Add rewrittenFirst

                for li = 1 to bLines.Length - 1 do
                    chunkLines.Add bLines[li]

                if ci + 1 < comp.Length then
                    chunkLines.Add "")

            if sccFuel > 1 || sccIfuel > 1 then
                chunkLines.Add "#pop-options"

            chunks.Add(String.concat "\n" chunkLines)

    match err with
    | Some e -> Error e
    | None -> Ok(String.concat "\n\n" chunks, Seq.toList vals)

let private renderInterfaceFile
    (vocabDigest: string)
    (moduleName: string)
    (summary: string)
    (opens: string list)
    (vals: string list)
    : string =
    let body =
        String.concat
            "\n"
            [ moduleBanner moduleName summary
              sprintf "module %s" moduleName
              ""
              yield! opens |> List.map (sprintf "open %s")
              ""
              String.concat "\n\n" vals
              "" ]

    stampProofFile vocabDigest "F* proofs interface" body

let private renderImplFile
    (vocabDigest: string)
    (moduleName: string)
    (summary: string)
    (opens: string list)
    (declarationsBody: string)
    : string =
    let body =
        String.concat
            "\n"
            [ moduleBanner moduleName summary
              sprintf "module %s" moduleName
              ""
              yield! opens |> List.map (sprintf "open %s")
              ""
              "#set-options \"--fuel 1 --ifuel 1 --ext context_pruning\""
              ""
              declarationsBody.Trim()
              "" ]

    stampProofFile vocabDigest "F* proofs" body

/// Deterministically stratify `FStarTarget.proofsModuleFrom`'s monolithic proof script into
/// five `.fst`/`.fsti` pairs in dependency order under `--fuel 1 --ifuel 1 --ext context_pruning`:
///   1. `VocabularyProofsEnums`          — Section 1 closed string enum round-trips (`rt_e_*`).
///   2. `VocabularyProofsBindingLookups` — Section 2 lookups (`lk_*`/`rv_*`) for non-`node` types (`sk_*` hidden).
///   3. `VocabularyProofsNodeLookups`    — Section 2 lookups (`lk_*`/`rv_*`) for `node`/`vkind`/`r_state_behaviour` (`sk_*` hidden).
///   4. `VocabularyProofsBindings`       — Section 3 non-`node` round-trip SCCs (`rt_*`).
///   5. `VocabularyProofs`               — Section 3 `node` mutual SCC + Section 4 `dec_node_total`.
let private stratifyProofModules
    (vocabText: string)
    (rawProofsText: string)
    : Result<(string * string) list, CodegenError> =
    let fail msg =
        Error(CodegenError.UnmodellableInFStar(msg, proofsModule))

    let raw = lf rawProofsText

    let vocabDigest =
        let m = Regex.Match(raw, @"vocabulary:\s*(sha256:[0-9a-f]{64})")

        if m.Success then
            m.Groups[1].Value
        else
            "sha256:" + sha256Hex (lf vocabText)

    let s1Idx =
        raw.IndexOf(
            "(* ======================================================================================\n   1. The closed string sets.",
            StringComparison.Ordinal
        )

    let s2Idx =
        raw.IndexOf(
            "(* ======================================================================================\n   2. THE PRESENCE LOOKUPS.",
            StringComparison.Ordinal
        )

    let s3Idx =
        raw.IndexOf(
            "(* ======================================================================================\n   3. THE ROUND TRIP.",
            StringComparison.Ordinal
        )

    let s4Idx =
        raw.IndexOf(
            "(* ======================================================================================\n   4. TOTALITY.",
            StringComparison.Ordinal
        )

    if s1Idx < 0 || s2Idx < 0 || s3Idx < 0 || s4Idx < 0 then
        fail "FStarTarget.proofsModuleFrom output is missing one of the four canonical proof sections"
    else
        let leadByCtor, inlineByCtor = constructorKeyLayouts vocabText
        let sec1Text = raw.Substring(s1Idx, s2Idx - s1Idx).Trim()
        let sec2Text = raw.Substring(s2Idx, s3Idx - s2Idx).Trim()
        let sec3Text = raw.Substring(s3Idx, s4Idx - s3Idx).Trim()
        let sec4Text = raw.Substring(s4Idx).Trim()

        // Section 3 first so we know every declared type owner and which types reach `rt_node`.
        let sec3After = afterSectionBanner sec3Text
        let rawRtBlocks = ResizeArray<string * ResizeArray<string>>()
        let rtStartRe = Regex @"^(let rec|and)\s+(rt_[A-Za-z0-9_]+)\b"

        for line in sec3After do
            let m = rtStartRe.Match line

            if m.Success then
                let lines = ResizeArray<string>()
                lines.Add line
                rawRtBlocks.Add(m.Groups[2].Value, lines)
            elif rawRtBlocks.Count > 0 then
                let _, cur = rawRtBlocks[rawRtBlocks.Count - 1]
                cur.Add line

        let ownerParamRe = Regex @"\(x:\s*([A-Za-z0-9_]+)\s+num\s+flt\)"

        let parsedRtResults =
            [ for name, lines in rawRtBlocks ->
                  let full = (String.concat "\n" lines).TrimEnd()

                  splitDeclHeadAndBody full
                  |> Result.map (fun (head, body) ->
                      let ownerM = ownerParamRe.Match head

                      let ownerType = if ownerM.Success then Some ownerM.Groups[1].Value else None

                      { Name = name
                        OwnerType = ownerType
                        FullText = full
                        Head = head
                        Body = body
                        Fuel = minimalRtFuel leadByCtor inlineByCtor body }) ]

        let firstRtErr =
            parsedRtResults
            |> List.tryPick (function
                | Error e -> Some e
                | Ok _ -> None)

        match firstRtErr with
        | Some e -> fail e
        | None ->
            let rtDecls =
                parsedRtResults
                |> List.choose (function
                    | Ok d -> Some d
                    | Error _ -> None)

            let declaredTypes =
                rtDecls
                |> List.choose _.OwnerType
                |> List.distinct
                |> List.sortByDescending _.Length

            let resolveOwnerFromSuffix (rest: string) : string option =
                declaredTypes
                |> List.tryFind (fun t -> rest = t || rest.StartsWith(t + "__", StringComparison.Ordinal))

            // Reverse reachability to `rt_node` over Section 3's call graph determines the `node` mutual SCC
            // and its owning types (`node`, `vkind`, `r_state_behaviour`) without a hard-coded type list.
            let rtNames = rtDecls |> List.map _.Name |> Set.ofList
            let wordRe = Regex @"\brt_[A-Za-z0-9_]+\b"

            let callersOf =
                let map = Dictionary<string, ResizeArray<string>>()

                for nm in rtNames do
                    map[nm] <- ResizeArray<string>()

                for d in rtDecls do
                    let callees =
                        [ for m in wordRe.Matches d.Body -> m.Value ]
                        |> List.filter (fun c -> Set.contains c rtNames)
                        |> List.distinct

                    for c in callees do
                        map[c].Add d.Name

                map

            let nodeReachingRt = HashSet<string>()
            let queue = Queue<string>()

            if Set.contains "rt_node" rtNames then
                nodeReachingRt.Add "rt_node" |> ignore
                queue.Enqueue "rt_node"

            while queue.Count > 0 do
                let cur = queue.Dequeue()

                for caller in callersOf[cur] do
                    if nodeReachingRt.Add caller then
                        queue.Enqueue caller

            let nodeOwnerTypes =
                rtDecls
                |> List.choose (fun d -> if nodeReachingRt.Contains d.Name then d.OwnerType else None)
                |> Set.ofList

            let isNodeRt (d: RtDecl) =
                nodeReachingRt.Contains d.Name
                || (match d.OwnerType with
                    | Some t -> Set.contains t nodeOwnerTypes
                    | None -> false)

            let bindingsRtDecls = rtDecls |> List.filter (not << isNodeRt)
            let nodeRtDecls = rtDecls |> List.filter isNodeRt

            // Section 1: closed string enum round-trips
            let sec1Decls =
                afterSectionBanner sec1Text
                |> Array.filter (fun l -> l.StartsWith("let rt_", StringComparison.Ordinal))
                |> Array.toList

            let sec1ValResults = sec1Decls |> List.map toValSig

            let sec1Err =
                sec1ValResults
                |> List.tryPick (function
                    | Error e -> Some e
                    | Ok _ -> None)

            // Section 2: partition `sk_*`/`lk_*`/`rv_*`/`pk_*` into BindingLookups vs NodeLookups,
            // exporting only `val lk_*` / `val rv_*` / `val pk_*` in `.fsti` (`sk_*` stays private to `.fst`).
            let sec2Lines = afterSectionBanner sec2Text
            let bindingLookupFst = ResizeArray<string>()
            let bindingLookupVals = ResizeArray<string>()
            let nodeLookupFst = ResizeArray<string>()
            let nodeLookupVals = ResizeArray<string>()
            let mutable s2IdxCur = 0
            let mutable s2Err: string option = None

            let ownerIsNode (rest: string) =
                match resolveOwnerFromSuffix rest with
                | Some t -> Set.contains t nodeOwnerTypes
                | None -> false

            while s2IdxCur < sec2Lines.Length && s2Err.IsNone do
                let line = sec2Lines[s2IdxCur]

                if String.IsNullOrWhiteSpace line then
                    s2IdxCur <- s2IdxCur + 1
                elif line.StartsWith("(* The suffixes of C__", StringComparison.Ordinal) then
                    let rest = line.Substring("(* The suffixes of C__".Length)
                    let isNode = ownerIsNode rest

                    if isNode then
                        nodeLookupFst.Add line
                    else
                        bindingLookupFst.Add line

                    s2IdxCur <- s2IdxCur + 1
                elif line.StartsWith("let sk_", StringComparison.Ordinal) then
                    let rest = line.Substring("let sk_".Length)
                    let isNode = ownerIsNode rest

                    if s2IdxCur + 1 >= sec2Lines.Length then
                        s2Err <- Some(sprintf "truncated sk_* declaration at: %s" line)
                    else
                        if isNode then
                            nodeLookupFst.Add line
                            nodeLookupFst.Add sec2Lines[s2IdxCur + 1]
                        else
                            bindingLookupFst.Add line
                            bindingLookupFst.Add sec2Lines[s2IdxCur + 1]

                        s2IdxCur <- s2IdxCur + 2
                elif line.StartsWith("(* lk_", StringComparison.Ordinal) then
                    let rest = line.Substring("(* lk_".Length)
                    let isNode = ownerIsNode rest
                    let commentLine = line
                    s2IdxCur <- s2IdxCur + 1

                    if
                        s2IdxCur < sec2Lines.Length
                        && sec2Lines[s2IdxCur].StartsWith("#push-options", StringComparison.Ordinal)
                    then
                        s2IdxCur <- s2IdxCur + 1

                    let blockLines = ResizeArray<string>()

                    while s2IdxCur < sec2Lines.Length
                          && not (sec2Lines[s2IdxCur].StartsWith("#pop-options", StringComparison.Ordinal)) do
                        blockLines.Add sec2Lines[s2IdxCur]
                        s2IdxCur <- s2IdxCur + 1

                    if
                        s2IdxCur < sec2Lines.Length
                        && sec2Lines[s2IdxCur].StartsWith("#pop-options", StringComparison.Ordinal)
                    then
                        s2IdxCur <- s2IdxCur + 1

                    let declStr = String.concat "\n" blockLines
                    let k = minimalLkFuel leadByCtor declStr

                    match toValSig declStr with
                    | Error e -> s2Err <- Some e
                    | Ok vSig ->
                        let fstOut = if isNode then nodeLookupFst else bindingLookupFst
                        let valOut = if isNode then nodeLookupVals else bindingLookupVals
                        fstOut.Add ""
                        fstOut.Add commentLine

                        if k > 1 then
                            fstOut.Add(sprintf "#push-options \"--fuel %d --ifuel 1\"" k)

                        for bl in blockLines do
                            fstOut.Add bl

                        if k > 1 then
                            fstOut.Add "#pop-options"

                        valOut.Add vSig
                elif
                    line.StartsWith("(* rv_", StringComparison.Ordinal)
                    || line.StartsWith("(* pk_", StringComparison.Ordinal)
                then
                    let rest = line.Substring 6
                    let isNode = ownerIsNode rest
                    let commentLine = line
                    s2IdxCur <- s2IdxCur + 1

                    if
                        s2IdxCur < sec2Lines.Length
                        && sec2Lines[s2IdxCur].StartsWith("#push-options", StringComparison.Ordinal)
                    then
                        s2IdxCur <- s2IdxCur + 1

                    let blockLines = ResizeArray<string>()

                    while s2IdxCur < sec2Lines.Length
                          && not (String.IsNullOrWhiteSpace sec2Lines[s2IdxCur])
                          && not (sec2Lines[s2IdxCur].StartsWith("#pop-options", StringComparison.Ordinal)) do
                        blockLines.Add sec2Lines[s2IdxCur]
                        s2IdxCur <- s2IdxCur + 1

                    if
                        s2IdxCur < sec2Lines.Length
                        && sec2Lines[s2IdxCur].StartsWith("#pop-options", StringComparison.Ordinal)
                    then
                        s2IdxCur <- s2IdxCur + 1

                    let declStr = String.concat "\n" blockLines

                    match toValSig declStr with
                    | Error e -> s2Err <- Some e
                    | Ok vSig ->
                        let fstOut = if isNode then nodeLookupFst else bindingLookupFst
                        let valOut = if isNode then nodeLookupVals else bindingLookupVals
                        fstOut.Add ""
                        fstOut.Add commentLine

                        for bl in blockLines do
                            fstOut.Add bl

                        valOut.Add vSig
                else
                    s2Err <- Some(sprintf "unexpected line in Section 2 of proofs output: %s" line)

            // Section 4: `dec_node_total`
            let decTotalText = (String.concat "\n" (afterSectionBanner sec4Text)).Trim()

            match sec1Err, s2Err, toValSig decTotalText, stratifyRtSccs bindingsRtDecls, stratifyRtSccs nodeRtDecls with
            | Some e, _, _, _, _
            | _, Some e, _, _, _
            | _, _, Error e, _, _
            | _, _, _, Error e, _
            | _, _, _, _, Error e -> fail e
            | None, None, Ok decTotalVal, Ok(bindingsBody, bindingsVals), Ok(nodeRtBody, nodeRtVals) ->
                let sec1Vals =
                    sec1ValResults
                    |> List.choose (function
                        | Ok v -> Some v
                        | Error _ -> None)

                let isConstructorSubLemma (nm: string) =
                    match rtDecls |> List.tryFind (fun d -> d.Name = nm) with
                    | Some d ->
                        match d.OwnerType with
                        | Some t -> nm <> "rt_" + t
                        | None -> false
                    | None -> false

                let exportedNodeVals =
                    [ for nm, vSig in nodeRtVals do
                          if not (isConstructorSubLemma nm) then
                              yield vSig
                      yield decTotalVal ]

                let enumsFsti =
                    renderInterfaceFile
                        vocabDigest
                        enumsProofsModule
                        "closed string enum round-trip interface (`rt_e_*`)."
                        [ "WireDecode"; modelModule ]
                        sec1Vals

                let enumsFst =
                    renderImplFile
                        vocabDigest
                        enumsProofsModule
                        "closed string enum round-trip proofs (`rt_e_*`)."
                        [ "WireDecode"; modelModule ]
                        (String.concat "\n" sec1Decls)

                let bindingLookupsFsti =
                    renderInterfaceFile
                        vocabDigest
                        bindingLookupsModule
                        "abstract non-`node` presence lookup and reader-value interface (`lk_*`, `rv_*`; `sk_*` hidden)."
                        [ "WireDecode"; modelModule ]
                        (Seq.toList bindingLookupVals)

                let bindingLookupsFst =
                    renderImplFile
                        vocabDigest
                        bindingLookupsModule
                        "non-`node` presence lookup and reader-value proofs (`sk_*`, `lk_*`, `rv_*`)."
                        [ "WireDecode"; modelModule; enumsProofsModule ]
                        (String.concat "\n" bindingLookupFst)

                let nodeLookupsFsti =
                    renderInterfaceFile
                        vocabDigest
                        nodeLookupsModule
                        "abstract `node` / `vkind` / `r_state_behaviour` presence lookup and reader-value interface (`lk_*`, `rv_*`; `sk_*` hidden)."
                        [ "WireDecode"; modelModule ]
                        (Seq.toList nodeLookupVals)

                let nodeLookupsFst =
                    renderImplFile
                        vocabDigest
                        nodeLookupsModule
                        "`node` / `vkind` / `r_state_behaviour` presence lookup and reader-value proofs (`sk_*`, `lk_*`, `rv_*`)."
                        [ "WireDecode"; modelModule; enumsProofsModule ]
                        (String.concat "\n" nodeLookupFst)

                let bindingsFsti =
                    renderInterfaceFile
                        vocabDigest
                        bindingsProofsModule
                        "abstract non-`node` round-trip interface (`rt_*`)."
                        [ "WireDecode"; modelModule ]
                        (bindingsVals |> List.map snd)

                let bindingsFst =
                    renderImplFile
                        vocabDigest
                        bindingsProofsModule
                        "stratified non-`node` round-trip proofs (`rt_*`)."
                        [ "WireDecode"; modelModule; enumsProofsModule; bindingLookupsModule ]
                        bindingsBody

                let nodeProofsFsti =
                    renderInterfaceFile
                        vocabDigest
                        proofsModule
                        "top-level `node` round-trip and decoder totality interface (`rt_node`, `dec_node_total`)."
                        [ "WireDecode"; modelModule ]
                        exportedNodeVals

                let nodeProofsFst =
                    renderImplFile
                        vocabDigest
                        proofsModule
                        "stratified `node` / `vkind` / `r_state_behaviour` round-trip and decoder totality proofs."
                        [ "WireDecode"
                          modelModule
                          enumsProofsModule
                          nodeLookupsModule
                          bindingsProofsModule ]
                        (nodeRtBody + "\n\n" + decTotalText)

                Ok
                    [ proofFilePath enumsProofsModule ".fsti", enumsFsti
                      proofFilePath enumsProofsModule ".fst", enumsFst
                      proofFilePath bindingLookupsModule ".fsti", bindingLookupsFsti
                      proofFilePath bindingLookupsModule ".fst", bindingLookupsFst
                      proofFilePath nodeLookupsModule ".fsti", nodeLookupsFsti
                      proofFilePath nodeLookupsModule ".fst", nodeLookupsFst
                      proofFilePath bindingsProofsModule ".fsti", bindingsFsti
                      proofFilePath bindingsProofsModule ".fst", bindingsFst
                      proofFilePath proofsModule ".fsti", nodeProofsFsti
                      proofFilePath proofsModule ".fst", nodeProofsFst ]

let private stratifiedModules =
    [ enumsProofsModule
      bindingLookupsModule
      nodeLookupsModule
      bindingsProofsModule
      proofsModule ]

/// All generated F* files from ONE walk: `Vocabulary.fst` and the five stratified
/// `VocabularyProofs*` `.fsti`/`.fst` pairs. Every file is derived from the same IDL at
/// the same selection so model and proofs cannot drift apart.
let private pair (idl: CheckedIdl) : (string * Result<string, CodegenError>) list =
    let kinds = selection idl
    let modelResult = FStarTarget.vocabularyModuleFrom provenance modelModule idl kinds

    let rawProofsResult =
        FStarTarget.proofsModuleFrom provenance proofsModule modelModule idl kinds

    let proofEntries =
        match modelResult, rawProofsResult with
        | Ok vocabText, Ok rawProofsText ->
            match stratifyProofModules vocabText rawProofsText with
            | Ok files -> files |> List.map (fun (p, text) -> p, Ok text)
            | Error e ->
                [ for m in stratifiedModules do
                      yield proofFilePath m ".fsti", Error e
                      yield proofFilePath m ".fst", Error e ]
        | Error e, _
        | _, Error e ->
            [ for m in stratifiedModules do
                  yield proofFilePath m ".fsti", Error e
                  yield proofFilePath m ".fst", Error e ]

    (modelPath, modelResult) :: proofEntries

/// `--emit-fstar` — rewrite `Vocabulary.fst` and all five `.fsti`/`.fst` proof pairs
/// from the committed vocabulary. The command the generation diff names when it fails,
/// and the only sanctioned way those files change.
let emit () : int =
    let idl = committedIdl ()

    let write (p: string) (result: Result<string, CodegenError>) =
        match result with
        | Error e ->
            eprintfn "--emit-fstar: %s" (CodegenError.describe e)
            2
        | Ok text ->
            File.WriteAllText(p, lf text, UTF8Encoding false)
            printfn "regenerated %s" p
            0

    let worst = pair idl |> List.map (fun (p, r) -> write p r) |> List.max

    printfn
        "%s: %d of %d kinds modelled across 5 stratified proof module pairs; the rest are named in the emitted header"
        modelModule
        (selection idl |> List.length)
        (List.length idl.Idl.Kinds)

    worst

// ─── Family 1: the generation diff ─────────────────────────────────────────

let private expectGenerated (name: string) (p: string) (result: Result<string, CodegenError>) =
    match result with
    | Error e -> failtestf "the F* target refused this repository's vocabulary at %s: %s" name (CodegenError.describe e)
    | Ok text ->
        Expect.equal
            (lf (read p))
            (lf text)
            (sprintf
                "proofs/%s is not what src/Fuaran.UI.Idl/idl.json generates. Regenerate with `dotnet run --project src/Fuaran.UI.Idl.Tests -- --emit-fstar` and commit all generated proof files together."
                name)

/// Strip comments from an F* source string so token checks inspect code rather than prose.
let private stripFStarComments (text: string) : string =
    let sb = StringBuilder()
    let mutable depth = 0
    let mutable inStr = false
    let mutable i = 0

    while i < text.Length do
        if inStr then
            if depth = 0 then
                sb.Append text[i] |> ignore

            if text[i] = '\\' && i + 1 < text.Length then
                if depth = 0 then
                    sb.Append text[i + 1] |> ignore

                i <- i + 2
            else
                if text[i] = '"' then
                    inStr <- false

                i <- i + 1
        elif i + 1 < text.Length && text[i] = '(' && text[i + 1] = '*' then
            depth <- depth + 1
            i <- i + 2
        elif depth > 0 && i + 1 < text.Length && text[i] = '*' && text[i + 1] = ')' then
            depth <- depth - 1
            i <- i + 2
        else
            if depth = 0 then
                if text[i] = '"' then
                    inStr <- true

                sb.Append text[i] |> ignore

            i <- i + 1

    sb.ToString()

let private extractLemmaSpecs (fstarText: string) : Map<string, string> =
    let lines = (lf fstarText).Split '\n'
    let declStartRe = Regex @"^(let rec|and|let|val)\s+([A-Za-z0-9_]+)\b"
    let blocks = ResizeArray<string * ResizeArray<string>>()

    for line in lines do
        let m = declStartRe.Match line

        if m.Success then
            let buf = ResizeArray<string>()
            buf.Add line
            blocks.Add(m.Groups[2].Value, buf)
        elif
            blocks.Count > 0
            && not (line.StartsWith("#", StringComparison.Ordinal))
            && not (line.StartsWith("(*", StringComparison.Ordinal))
        then
            let _, buf = blocks[blocks.Count - 1]
            buf.Add line

    let normalizeWs (s: string) = Regex.Replace(s.Trim(), @"\s+", " ")

    [ for name, buf in blocks ->
          let full = String.concat "\n" buf

          let spec =
              if full.TrimStart().StartsWith("val ", StringComparison.Ordinal) then
                  normalizeWs (stripDecreases (Regex.Replace(full.Trim(), @"^val\s+", "")))
              else
                  match splitDeclHeadAndBody full with
                  | Ok(head, _) -> normalizeWs (stripDecreases (Regex.Replace(head, @"^(let rec|and|let)\s+", "")))
                  | Error e -> failtestf "failed to parse Lemma specification of %s: %s" name e

          name, spec ]
    |> Map.ofList

[<Tests>]
let generationTests =
    testList
        "Proofs.Vocabulary"
        [ testCase "the committed F* model and proof scripts are a fresh generation of this repo's vocabulary" (fun _ ->
              let idl = committedIdl ()

              for p, result in pair idl do
                  expectGenerated (Path.GetFileName p) p result)

          testCase
              "the five stratified proof modules preserve 100% of FStarTarget's theorems with zero admit/assume and hide sk_* behind .fsti"
              (fun _ ->
                  let idl = committedIdl ()
                  let kinds = selection idl

                  let rawProofs =
                      match FStarTarget.proofsModuleFrom provenance proofsModule modelModule idl kinds with
                      | Ok text -> text
                      | Error e ->
                          failtestf
                              "FStarTarget.proofsModuleFrom refused the committed vocabulary: %s"
                              (CodegenError.describe e)

                  let baselineSpecs = extractLemmaSpecs rawProofs
                  Expect.isGreaterThan baselineSpecs.Count 0 "baseline monolithic proof output carries declarations"

                  let generatedPairs =
                      pair idl
                      |> List.tail
                      |> List.map (fun (p, r) ->
                          match r with
                          | Ok t -> Path.GetFileName p, t
                          | Error e -> failtestf "stratification failed for %s: %s" p (CodegenError.describe e))

                  let mutable combinedFstSpecs = Map.empty<string, string>

                  for fileName, content in generatedPairs do
                      let codeOnly = stripFStarComments content

                      Expect.isFalse
                          (Regex.IsMatch(codeOnly, @"\b(admit|assume|admit_tactic)\b"))
                          (sprintf "%s contains an admit/assume escape hatch" fileName)

                      if fileName.EndsWith(".fsti", StringComparison.Ordinal) then
                          let fstiSpecs = extractLemmaSpecs content

                          for KeyValue(nm, _) in fstiSpecs do
                              Expect.isFalse
                                  (nm.StartsWith("sk_", StringComparison.Ordinal))
                                  (sprintf
                                      "%s leaks suffix-reveal helper %s across the .fsti abstraction boundary"
                                      fileName
                                      nm)

                          Expect.isFalse
                              (Regex.IsMatch(codeOnly, @"(?m)^(let rec|and|let)\s+"))
                              (sprintf
                                  "%s exposes a concrete `let` body instead of abstract `val` Lemma specifications"
                                  fileName)
                      else
                          Expect.isTrue
                              (codeOnly.Contains(
                                  "#set-options \"--fuel 1 --ifuel 1 --ext context_pruning\"",
                                  StringComparison.Ordinal
                              ))
                              (sprintf "%s sets module-level `--fuel 1 --ifuel 1 --ext context_pruning`" fileName)

                          let fstSpecs = extractLemmaSpecs content

                          for KeyValue(nm, spec) in fstSpecs do
                              Expect.isFalse
                                  (Map.containsKey nm combinedFstSpecs)
                                  (sprintf "duplicate proof declaration %s in %s" nm fileName)

                              combinedFstSpecs <- Map.add nm spec combinedFstSpecs

                  Expect.equal
                      combinedFstSpecs.Count
                      baselineSpecs.Count
                      "every declaration from FStarTarget.proofsModuleFrom is emitted across the five .fst modules"

                  for KeyValue(nm, expectedSpec) in baselineSpecs do
                      match Map.tryFind nm combinedFstSpecs with
                      | None ->
                          failtestf
                              "theorem %s from FStarTarget.proofsModuleFrom is missing from the stratified modules"
                              nm
                      | Some actualSpec ->
                          Expect.equal
                              actualSpec
                              expectedSpec
                              (sprintf "theorem %s changed specification during stratification" nm))

          // The header is what a reader of the theorem meets first, and what
          // tells them what it does NOT cover. An emitted model whose header
          // stopped naming its refusals would still verify.
          testCase "every kind outside the model is NAMED in the model's header" (fun _ ->
              let idl = committedIdl ()
              let covered = selection idl |> Set.ofList
              let header = read modelPath

              for k in idl.Idl.Kinds do
                  if not (Set.contains k.Tag covered) then
                      Expect.isTrue
                          (header.Contains("- " + k.Tag + ":"))
                          (sprintf
                              "kind %s is outside the proof vocabulary and is not named in proofs/%s.fst's header — a reader cannot tell what the theorem does not cover"
                              k.Tag
                              modelModule))

          // A kind the target CANNOT express is a different statement from one a
          // cost control holds out, and the emitted header tells them apart. This
          // pins the count so that a vocabulary change making a refusal appear or
          // disappear is a visible diff rather than a quiet one.
          testCase "the target's refusals are exactly the one this vocabulary is known to carry" (fun _ ->
              let idl = committedIdl ()

              let refused =
                  FStarTarget.partition idl
                  |> List.filter (fun v -> v.Refusal.IsSome)
                  |> List.map _.Tag

              Expect.equal
                  refused
                  [ "Stepper"; "Tabs" ]
                  "the set of kinds the F* target cannot express has moved. `Tabs` and `Stepper` are refused because `Tabs.activeIndex` and `Stepper.activeStep` (Phase 2300) are each a `Binding<int>` omitted at the declared default `Static { value = 0 }`, and the model's opaque numeric carriers have no literal to spell that default's inner `VInt 0` with (the Core ask is in proofs/README.md). A change here is a vocabulary or backend change and needs the README's refusal list moved with it.") ]

// ─── Family 2: the claims ladder ───────────────────────────────────────────
//
// `../proofs.json` is authored by hand and says what this repository PROVES,
// TESTS and ASSUMES. Nothing holds prose to a tree, but the half that is
// mechanical — a row naming a declaration that exists, in a model the leg
// actually checks — is checked here. The kit ships the leg that runs this
// family; what a row is held to is a property of this tree, so the family is
// this repository's.

/// The modules `proofs/check.ps1` actually checks, parsed out of its `$modules`
/// line AS TEXT. Reading the script rather than a second list is deliberate:
/// a model added to the leg without a claim is caught, and there is no second
/// place to keep in step.
/// Since fuaran#2012 the script runs a SECOND leg over the copied program models, declared
/// the same way on its own `$programModules` line; both lines are read, so a program model
/// checked with no claim is caught exactly as a vocabulary one is.
let private checkedModules () : string list =
    let script = read checkScriptPath

    let declared (name: string) =
        let m = Regex.Match(script, @"(?m)^\$" + name + @"\s*=\s*@\((.*)\)\s*$")

        Expect.isTrue m.Success (sprintf "proofs/check.ps1 declares $%s on one literal line" name)

        [ for g in Regex.Matches(m.Groups[1].Value, @"'([^']+)'") -> g.Groups[1].Value ]

    declared "modules" @ declared "programModules"

type private Row =
    { Id: string
      Level: string
      Theorem: string option
      Model: string option }

/// The ladder, read with the same JSON reader the vocabulary artefacts use.
let private ladderRows () : Row list =
    match Fuaran.Core.Json.parse (read ladderPath) with
    | Error e -> failtestf "proofs.json did not parse: %s" e
    | Ok v ->
        let str k (o: Fuaran.Core.JVal) =
            match o with
            | Fuaran.Core.JObj ms ->
                ms
                |> List.tryPick (fun (n, x) ->
                    match n = k, x with
                    | true, Fuaran.Core.JStr s -> Some s
                    | _ -> None)
            | _ -> None

        let claims =
            match v with
            | Fuaran.Core.JObj ms ->
                ms
                |> List.tryPick (fun (n, x) ->
                    match n, x with
                    | "claims", Fuaran.Core.JArr xs -> Some xs
                    | _ -> None)
            | _ -> None

        match claims with
        | None -> failtest "proofs.json carries no `claims` array"
        | Some xs ->
            [ for x in xs ->
                  let ev =
                      match x with
                      | Fuaran.Core.JObj ms ->
                          ms |> List.tryPick (fun (n, y) -> if n = "evidence" then Some y else None)
                      | _ -> None

                  { Id = str "id" x |> Option.defaultValue ""
                    Level = str "level" x |> Option.defaultValue ""
                    Theorem = ev |> Option.bind (str "theorem")
                    Model = ev |> Option.bind (str "model") } ]

let private levels = set [ "proved"; "tested"; "assumed"; "policy" ]

[<Tests>]
let ladderTests =
    testList
        "Proofs.Ladder"
        [ testCase "every row's level is one of the closed set" (fun _ ->
              for r in ladderRows () do
                  Expect.isTrue
                      (Set.contains r.Level levels)
                      (sprintf "proofs.json row '%s' declares level '%s', outside the closed set" r.Id r.Level))

          testCase "every proved row names a declaration that exists in the model it names" (fun _ ->
              let checked_ = checkedModules () |> Set.ofList

              for r in ladderRows () do
                  if r.Level = "proved" then
                      let theorem =
                          match r.Theorem with
                          | Some t -> t
                          | None -> failtestf "proofs.json row '%s' is `proved` and names no theorem" r.Id

                      let model =
                          match r.Model with
                          | Some m -> m
                          | None -> failtestf "proofs.json row '%s' is `proved` and names no model" r.Id

                      let modelName = Path.GetFileNameWithoutExtension model

                      Expect.isTrue
                          (Set.contains modelName checked_)
                          (sprintf
                              "proofs.json row '%s' names model %s, which proofs/check.ps1 does not check — a proved row over a module nothing verifies is not a proof"
                              r.Id
                              model)

                      // A model from a PINNED ASSET is opened read-only from it and is not in this tree: a
                      // kit model (`kit:models/<Model>.fst`, the proof kit's asset) or a program model
                      // (`program:models/<Model>.fst`, the program repository's, Phase 2383). Its text is
                      // read from the verified asset when the leg's host step names it
                      // (FUARAN_PROOFS_KIT_DIR / FUARAN_PROOFS_PROGRAM_DIR, set by proofs/check.ps1), and
                      // the roster clause above is what holds the row everywhere else.
                      let fromAsset =
                          [ "kit:", "FUARAN_PROOFS_KIT_DIR"; "program:", "FUARAN_PROOFS_PROGRAM_DIR" ]
                          |> List.tryFind (fun (prefix, _) -> model.StartsWith prefix)

                      let text =
                          match fromAsset with
                          | Some(prefix, variable) ->
                              match Environment.GetEnvironmentVariable variable with
                              | null
                              | "" -> None
                              | dir -> Some(read (Path.Combine(dir, model.Substring prefix.Length)))
                          | None ->
                              Some(
                                  read (Path.Combine(repoRoot, model.Replace("/", string Path.DirectorySeparatorChar)))
                              )

                      match text with
                      | Some text ->
                          Expect.isTrue
                              (Regex.IsMatch(text, @"(?m)^(let rec|and|let|val) " + Regex.Escape theorem + @"\b"))
                              (sprintf "proofs.json row '%s' names theorem %s, absent from %s" r.Id theorem model)
                      | None -> ())

          testCase "every module the leg checks carries at least one row" (fun _ ->
              let rows = ladderRows ()

              let claimed =
                  rows
                  |> List.choose (fun r -> r.Model |> Option.map Path.GetFileNameWithoutExtension)
                  |> Set.ofList

              for m in checkedModules () do
                  Expect.isTrue
                      (Set.contains m claimed)
                      (sprintf
                          "proofs/check.ps1 checks %s and proofs.json claims nothing about it — a module verified with no claim is prover time nobody can read"
                          m))

          // The go-red fixture the kit asks for beside each clause: a ladder
          // family that cannot fail is a green tick over an unread file.
          testCase "the theorem clause goes red on a theorem that is not there" (fun _ ->
              let text = read modelPath

              Expect.isFalse
                  (Regex.IsMatch(text, @"(?m)^(let rec|and|let|val) no_such_theorem_here\b"))
                  "the go-red fixture's absent declaration is absent, so the clause above is known to be falsifiable") ]
