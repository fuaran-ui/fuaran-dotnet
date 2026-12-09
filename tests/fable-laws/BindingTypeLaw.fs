module FableLaws.BindingTypeLaw

// ============================================================================
//  Law 17 (Phase 2683): a `ReplaceBinding` whose inner value is not the slot's
//  type is refused with the same code and message on both pipelines, and a
//  value of the slot's type is written to the same tree.
//
//  The cases are `Fuaran.UI.Ops.Tests/BindingTypeCases.fs`, linked rather than
//  restated, so the .NET suite and this law judge the same outcomes. Each line
//  carries the case's verdict against its stated outcome and the digest of the
//  outcome itself (the refusal text, or the written tree's canonical JSON), so
//  the runner's line comparison is the cross-pipeline claim. Before this phase
//  the refusal was an `InvalidCastException` .NET raised and Fable did not, and
//  these lines differed: `refused` on .NET, `applied` under Node.
// ============================================================================

open Fuaran.Core
open Fuaran.UI.Ops.Tests

type BindingTypeLaw = { Lines: string list; Violations: int }

let bindingTypeLaw () : BindingTypeLaw =
    let rows =
        BindingTypeCases.cases
        |> List.map (fun case ->
            let got = BindingTypeCases.outcome case
            let held = BindingTypeCases.holds case got
            let verb = if got.StartsWith "applied " then "applied" else "refused"

            let line =
                sprintf
                    "BINDING-TYPE %s %s %s %s"
                    (if held then "ok" else "FAIL")
                    (TestSupport.sanitise case.Name |> fun s -> s.Replace(' ', '-'))
                    verb
                    (Hash.sha256Hex got)

            let detail =
                if held then
                    []
                else
                    [ "BINDING-TYPE   got: " + TestSupport.sanitise got ]

            line :: detail, (if held then 0 else 1))

    { Lines = rows |> List.collect fst
      Violations = rows |> List.sumBy snd }
