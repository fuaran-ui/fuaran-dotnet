module FableLaws.Charts3DLaw

// ============================================================================
//  Law 25 (Phase 3131, D97): a chart with three real axes is the same picture
//  on both pipelines from the same camera.
//
//  Each case of `Charts3DCases.fs` (linked from the .NET suite, which pins the
//  same lines) is drawn from five angles that are not round. .NET and a browser
//  may differ in the last bit of a sine; every number drawn is rounded to two
//  decimals and every choice of side is made on a rounded eye, which is what
//  this holds. A line that differs from the pinned one is a violation on its
//  own, and the harness compares the two legs' lines besides.
// ============================================================================

open Fuaran.UI.Tests

type Charts3DLaw = { Lines: string list; Violations: int }

let charts3DLaw () : Charts3DLaw =
    let actual = Charts3DCases.lines ()
    let expected = Charts3DCases.expected

    let violations =
        if List.length actual <> List.length expected then
            max (List.length actual) (List.length expected)
        else
            List.zip actual expected |> List.filter (fun (a, e) -> a <> e) |> List.length

    { Lines = actual
      Violations = violations }
