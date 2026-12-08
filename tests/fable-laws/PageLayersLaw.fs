module FableLaws.PageLayersLaw

// ============================================================================
//  Law 16 (Phase 2551) — the page layers fold, byte-stable on both pipelines.
//
//  `PageDocument.foldLayers` folds platform, team and individual layers over a
//  stored page; a browser that folds them must arrive at the same bytes. Every
//  vector of the specification's `page-layers/` family is decoded, its layers
//  re-encoded, and folded here, and the verdict held to the vector: the folded
//  document's canonical bytes and the held conflicts for an accept or conflict
//  vector, the refusal for a reject vector. A disagreement is a violation on
//  either pipeline, and each line prints the SHA-256 of the bytes the fold
//  produced, so the runner's line comparison is the cross-pipeline claim.
//
//  The corpus is located as law 10 locates it (`AttestationLaw.corpusRoot`);
//  an absent family is a violation, never a skip.
// ============================================================================

open Fuaran.Core
open Fuaran.UI
open Fuaran.UI.OpStream.Abstractions

/// The law's printed lines and its violation count.
type PageLayersOutcome = { Lines: string list; Violations: int }

let private canonical (v: JVal) : string = Canonical.write Rendering.CrossHost v

let private digest (text: string) : string = Hash.sha256Hex text

let private memberOf (name: string) (fields: (string * JVal) list) : JVal option =
    fields |> List.tryPick (fun (k, v) -> if k = name then Some v else None)

/// One vector's printed line and whether it held.
let private run (section: string) (vector: JVal) : string * int =
    match vector with
    | JObj fields ->
        let id =
            match memberOf "id" fields with
            | Some(JStr s) -> s
            | _ -> "?"

        match memberOf "base" fields, memberOf "layers" fields, memberOf "expected" fields with
        | Some(JStr baseText), Some(JStr layersText), Some expected ->
            match PageDocument.decode baseText, PageLayers.decode layersText with
            | Ok page, Ok layers when PageLayers.encode layers = layersText ->
                match PageDocument.foldLayers layers page, section, expected with
                | Ok folded, ("accept" | "conflict"), JStr expectedText ->
                    let bytes = PageDocument.encode folded.Document

                    let conflicts =
                        canonical (JArr(folded.Conflicts |> List.map PageLayers.conflictJson))

                    let held =
                        match memberOf "conflicts" fields with
                        | Some c -> bytes = expectedText && conflicts = canonical c
                        | None -> false

                    let verdict = if held then "HELD" else "DIVERGED"

                    sprintf
                        "PAGE-LAYERS %s %s %s conflicts=%d %s"
                        section
                        id
                        verdict
                        (List.length folded.Conflicts)
                        (digest bytes),
                    (if held then 0 else 1)
                | Error refusal, "reject", _ ->
                    let bytes = canonical (PageLayers.refusalJson refusal)
                    let held = bytes = canonical expected
                    let verdict = if held then "HELD" else "DIVERGED"
                    sprintf "PAGE-LAYERS %s %s %s %s" section id verdict (digest bytes), (if held then 0 else 1)
                | Ok _, _, _ -> sprintf "PAGE-LAYERS %s %s FOLDED-UNEXPECTEDLY" section id, 1
                | Error refusal, _, _ ->
                    sprintf
                        "PAGE-LAYERS %s %s REFUSED-UNEXPECTEDLY %s"
                        section
                        id
                        (digest (canonical (PageLayers.refusalJson refusal))),
                    1
            | Ok _, Ok _ -> sprintf "PAGE-LAYERS %s %s LAYERS-NOT-CANONICAL" section id, 1
            | _ -> sprintf "PAGE-LAYERS %s %s UNDECODABLE" section id, 1
        | _ -> sprintf "PAGE-LAYERS %s %s MALFORMED" section id, 1
    | _ -> sprintf "PAGE-LAYERS %s MALFORMED" section, 1

/// Every vector of the `page-layers/` family, folded and held to its verdict.
let pageLayersLaw () : PageLayersOutcome =
    try
        match AttestationLaw.corpusRoot () with
        | Error why ->
            { Lines = [ "PAGE-LAYERS corpus ABSENT " + why ]
              Violations = 1 }
        | Ok root ->
            let path =
                AttestationLaw.combine (AttestationLaw.combine root "page-layers") "page-layers-vectors.json"

            if not (AttestationLaw.exists path) then
                { Lines = [ "PAGE-LAYERS family ABSENT" ]
                  Violations = 1 }
            else
                match Canonical.read (AttestationLaw.read path) with
                | Ok(JObj fields) ->
                    let results =
                        [ "accept"; "conflict"; "reject" ]
                        |> List.collect (fun section ->
                            match memberOf section fields with
                            | Some(JArr vectors) -> vectors |> List.map (run section)
                            | _ -> [ sprintf "PAGE-LAYERS %s SECTION-ABSENT" section, 1 ])

                    let empty = if List.length results < 3 then 1 else 0

                    { Lines =
                        sprintf "PAGE-LAYERS vectors=%d" (List.length results)
                        :: (results |> List.map fst)
                      Violations = (results |> List.sumBy snd) + empty }
                | _ ->
                    { Lines = [ "PAGE-LAYERS family UNREADABLE" ]
                      Violations = 1 }
    with e ->
        { Lines = [ "PAGE-LAYERS FAILED " + TestSupport.sanitise e.Message ]
          Violations = 1 }
