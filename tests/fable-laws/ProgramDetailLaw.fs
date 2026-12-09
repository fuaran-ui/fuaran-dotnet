module FableLaws.ProgramDetailLaw

// ============================================================================
//  Law 19 (Phase 2683): the client placement says the same thing about each
//  step on both pipelines — which refusal, in its code and message, and which
//  diagnostics — over the driver-semantics seeds the corpus's scenarios are
//  emitted from.
//
//  The program parity leg under Fable compares a run against the corpus, which
//  records each step's refusal flag and not its reason, so a refusal for a
//  different reason under Fable passed it. The harness compares these lines
//  between the two legs byte for byte.
// ============================================================================

open Fuaran.UI.Program.Parity
open Fuaran.UI.Program.Parity.Runner

type ProgramDetailLaw = { Lines: string list; Violations: int }

let private line (name: string) (step: int) (s: StepObservation) : string =
    let detail =
        match s.Detail with
        | None -> "unobserved"
        | Some d ->
            let refusal = defaultArg d.Refusal "-"

            let diagnostics =
                if List.isEmpty d.Diagnostics then
                    "-"
                else
                    String.concat " | " d.Diagnostics

            sprintf "refusal=%s diagnostics=%s" refusal diagnostics

    sprintf "PROGRAM-DETAIL %s %d refused=%b %s" name step s.Refused detail

let programDetailLaw () : ProgramDetailLaw =
    let rows =
        Seeds.all
        |> List.collect (fun seed ->
            match runClientPlacement seed with
            | Error e -> [ sprintf "PROGRAM-DETAIL FAIL %s %s" seed.Name e, 1 ]
            | Ok steps ->
                // A placement that observed no detail would compare vacuously.
                let unobserved = steps |> List.exists (fun s -> s.Detail.IsNone)
                let lines = steps |> List.mapi (fun i s -> line seed.Name i s, 0)

                if unobserved then
                    lines
                    @ [ sprintf "PROGRAM-DETAIL FAIL %s a step observed no detail" seed.Name, 1 ]
                else
                    lines)

    // The law is about refusals, so a seed set that refuses nothing states nothing.
    let refusals =
        rows |> List.filter (fun (l, _) -> l.Contains "refused=true") |> List.length

    let rows =
        if refusals = 0 then
            rows @ [ "PROGRAM-DETAIL FAIL no seed refuses an event", 1 ]
        else
            rows

    { Lines = rows |> List.map fst
      Violations = rows |> List.sumBy snd }
