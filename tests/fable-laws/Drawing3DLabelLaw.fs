module FableLaws.Drawing3DLabelLaw

// ============================================================================
//  Law 23 (Phase 3195, D83): a 3D label that would cross the drawing's edge
//  is placed the same way on both pipelines.
//
//  The edge rule measures a literal label with `Fuaran.UI.TextMetrics` and
//  moves or flips it to keep it inside the view box. Each case lowers a scene
//  from `Drawing3DLabelCases.fs` (linked from the .NET suite, which pins the
//  same lines) and prints every label's placement; a line that differs from the
//  pinned one is a violation on its own, and the harness compares the two
//  legs' lines besides.
// ============================================================================

open Fuaran.UI.Tests

type Drawing3DLabelLaw = { Lines: string list; Violations: int }

let drawing3DLabelLaw () : Drawing3DLabelLaw =
    let actual = Drawing3DLabelCases.placementLines ()
    let expected = Drawing3DLabelCases.expected

    let violations =
        if List.length actual <> List.length expected then
            max (List.length actual) (List.length expected)
        else
            List.zip actual expected |> List.filter (fun (a, e) -> a <> e) |> List.length

    { Lines = actual
      Violations = violations }
