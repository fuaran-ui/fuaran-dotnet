module Fuaran.UI.Ops.Tests.BindingTypeTests

// ============================================================================
//  Phase 2683 — the .NET twin of the Fable law `BindingTypeLaw`: the SAME
//  cases (`BindingTypeCases.fs`), each held to the refusal code and message,
//  or the write, it states. The law runs them under Fable and byte-compares the
//  two pipelines' outcomes; this suite names the failing case on .NET.
// ============================================================================

open Expecto
open Fuaran.UI.Ops.Tests.BindingTypeCases

[<Tests>]
let tests =
    testList
        "Phase 2683 - a ReplaceBinding of the wrong inner type is refused by an explicit test"
        [ for case in cases ->
              test case.Name {
                  let got = outcome case

                  match case.Expect with
                  | Refused(code, message) -> Expect.equal got ("refused " + code + " " + message) "the stated refusal"
                  | Applied -> Expect.isTrue (got.StartsWith "applied ") (sprintf "written, but: %s" got)
              } ]
