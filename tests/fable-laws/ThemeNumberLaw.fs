module FableLaws.ThemeNumberLaw

// ============================================================================
//  Law 20 (Phase 2683): a theme's number is spelled by ECMA-262
//  Number::toString on both pipelines, across the exponent range.
//
//  The theme writes its floats into CSS (`oklch(...)`, line heights) and into
//  its JSON. Under Fable that is JavaScript's own `String(x)`; on .NET it was
//  the invariant `ToString`, which agrees only inside the positional range and
//  spells `1e-7` as `1E-07` and `1e21` as `1E+21`. Each case states the ECMA
//  text, so either pipeline that strays is a violation on its own, and the
//  harness compares the two legs' lines besides.
// ============================================================================

open Fuaran.UI.Types
open Fuaran.UI.Renderer

type ThemeNumberLaw = { Lines: string list; Violations: int }

let private cases: (float * string) list =
    [ 1e-7, "1e-7"
      1.5e-7, "1.5e-7"
      -2.5e-8, "-2.5e-8"
      5e-324, "5e-324"
      1e-6, "0.000001"
      0.000123, "0.000123"
      0.1 + 0.2, "0.30000000000000004"
      123.456, "123.456"
      -0.0, "0"
      1e20, "100000000000000000000"
      1e21, "1e+21"
      1.5e300, "1.5e+300" ]

let themeNumberLaw () : ThemeNumberLaw =
    let rows =
        cases
        |> List.map (fun (value, expected) ->
            let got = Theme.colorVarToCss (ColorVar.OKLCH(value, 0.0, 0.0, 1.0))
            let want = "oklch(" + expected + " 0 0 / 1)"

            if got = want then
                "THEME-NUMBER ok " + expected, 0
            else
                "THEME-NUMBER FAIL " + expected + " got " + got, 1)

    { Lines = rows |> List.map fst
      Violations = rows |> List.sumBy snd }
