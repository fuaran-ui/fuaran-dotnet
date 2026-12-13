module Fuaran.UI.ColourDesigner.Tests.ColourMathAndSolverTests

open System.Diagnostics
open Expecto
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.ColourDesigner

let private parseHexOrFail (hex: string) : Srgb =
    match Oklch.tryParseHex hex with
    | Some srgb -> srgb
    | None -> failtestf "expected '%s' to parse as valid hex" hex

[<Tests>]
let oklchRoundTripAndParityTests =
    testList
        "Oklch colour-math, hex codecs, and ChartPalette parity"
        [ test "hex codec parses #rrggbb and #rrggbbaa case-insensitively and formats lowercase #rrggbb" {
              let parsed6 = Oklch.tryParseHex "  #1A86AC  "
              let parsed8 = Oklch.tryParseHexWithAlpha "#1A86AC80"
              Expect.isSome parsed6 "6-digit uppercase hex with surrounding whitespace parses"
              Expect.isSome parsed8 "8-digit hex with alpha parses"
              let s6 = parsed6.Value
              let s8, alpha = parsed8.Value
              Expect.floatClose Accuracy.veryHigh s6.R s8.R "R matches between 6- and 8-digit hex"
              Expect.floatClose Accuracy.veryHigh s6.G s8.G "G matches between 6- and 8-digit hex"
              Expect.floatClose Accuracy.veryHigh s6.B s8.B "B matches between 6- and 8-digit hex"
              Expect.floatClose Accuracy.medium alpha (128.0 / 255.0) "alpha byte decoded accurately"
              Expect.equal (Oklch.toHex s6) "#1a86ac" "canonical output is lowercase #rrggbb"

              Expect.isNone (Oklch.tryParseHex "#abc") "3-digit shorthand rejected by strict literal parser"
              Expect.isNone (Oklch.tryParseHex "1a86ac") "missing leading # rejected"
              Expect.isNone (Oklch.tryParseHex "#1a86ag") "non-hex digit rejected"
              Expect.isNone (Oklch.tryParseHex "#1a86ac;color:red") "CSS injection suffix rejected"
          }

          test "reference landmarks black and white map to exact OKLCH poles and 21:1 contrast" {
              let black = parseHexOrFail "#000000"
              let white = parseHexOrFail "#ffffff"
              let blackLch = Oklch.fromSrgb black
              let whiteLch = Oklch.fromSrgb white

              Expect.floatClose Accuracy.high blackLch.L 0.0 "black OKLCH L = 0"
              Expect.floatClose Accuracy.high blackLch.C 0.0 "black OKLCH C = 0"
              Expect.equal blackLch.H 0.0 "achromatic black normalises hue to 0"

              Expect.floatClose Accuracy.medium whiteLch.L 1.0 "white OKLCH L = 1"
              Expect.isTrue (whiteLch.C < 1e-7) "white OKLCH C < 1e-7"
              Expect.equal whiteLch.H 0.0 "achromatic white normalises hue to 0"

              Expect.floatClose Accuracy.veryHigh (Oklch.contrastRatio white black) 21.0 "white vs black is 21:1"
              Expect.floatClose Accuracy.veryHigh (Oklch.contrastRatio black white) 21.0 "contrast ratio is symmetric"
          }

          test "512-point sRGB lattice round-trips sRGB -> OKLCH -> sRGB -> #rrggbb losslessly" {
              let steps = [| 0; 36; 73; 109; 146; 182; 219; 255 |]
              let lastStep = steps.Length - 1

              for ri = 0 to lastStep do
                  for gi = 0 to lastStep do
                      for bi = 0 to lastStep do
                          let srgb: Srgb =
                              { R = float steps[ri] / 255.0
                                G = float steps[gi] / 255.0
                                B = float steps[bi] / 255.0 }

                          let expectedHex = Oklch.toHex srgb
                          let lch = Oklch.fromSrgb srgb
                          let recovered = Oklch.toUnclippedSrgb lch

                          Expect.isTrue
                              (abs (recovered.R - srgb.R) < 1e-5
                               && abs (recovered.G - srgb.G) < 1e-5
                               && abs (recovered.B - srgb.B) < 1e-5)
                              (sprintf "channel round-trip drifted for %s: got %A" expectedHex recovered)

                          Expect.equal (Oklch.toHex recovered) expectedHex "8-bit #rrggbb round-trip is exact"
          }

          test "Oklch lightness, chroma, luminance, and contrast agree bit-for-bit with Fuaran.UI.ChartPalette" {
              let samples =
                  [ "#000000"
                    "#ffffff"
                    "#fcfcfb"
                    "#1a1a19"
                    "#1a86ac"
                    "#bf831c"
                    "#a51574"
                    "#21a766"
                    "#6454e5"
                    "#af153d"
                    "#21a2b2"
                    "#d3241b" ]

              for hex in samples do
                  let srgb = parseHexOrFail hex
                  let triple = (ChartPalette.tryParseHex hex).Value
                  let lch = Oklch.fromSrgb srgb
                  let cpL, cpC = ChartPalette.lightnessAndChroma triple

                  Expect.isTrue (abs (lch.L - cpL) < 1e-12) (sprintf "OKLCH L parity for %s" hex)
                  Expect.isTrue (abs (lch.C - cpC) < 1e-12) (sprintf "OKLCH C parity for %s" hex)

                  let lumA = Oklch.relativeLuminance srgb
                  let lumB = ChartPalette.relativeLuminance triple
                  Expect.equal lumA lumB (sprintf "relativeLuminance bit-identical for %s" hex)

              for hexA in samples do
                  for hexB in samples do
                      let a = parseHexOrFail hexA
                      let b = parseHexOrFail hexB
                      let ta = (ChartPalette.tryParseHex hexA).Value
                      let tb = (ChartPalette.tryParseHex hexB).Value

                      Expect.equal
                          (Oklch.contrastRatio a b)
                          (ChartPalette.contrastRatio ta tb)
                          "contrastRatio bit-identical"
          } ]

[<Tests>]
let gamutMapperTests =
    testList
        "Gamut binary-search chroma reduction vs naive RGB clipping"
        [ test "in-gamut colours pass through Gamut.mapToSrgbGamut unchanged and out-of-range L clamps to poles" {
              for hex in Defaults.chartSeriesHex do
                  let srgb = parseHexOrFail hex
                  let lch = Oklch.fromSrgb srgb
                  Expect.isTrue (Gamut.isInSrgbGamut srgb) "chart series sRGB is in gamut"
                  Expect.isTrue (Gamut.isOklchInSrgbGamut lch) "chart series OKLCH is in gamut"
                  let mapped = Gamut.mapToSrgbGamut lch
                  Expect.equal mapped lch "in-gamut OKLCH is untouched by gamut mapper"

              Expect.equal (Gamut.toHex { L = -0.2; C = 0.3; H = 220.0 }) "#000000" "L <= 0 maps to black"
              Expect.equal (Gamut.toHex { L = 1.25; C = 0.3; H = 85.0 }) "#ffffff" "L >= 1 maps to white"
          }

          test "high-chroma out-of-gamut sweep lands on gamut boundary within 1e-5 while preserving hue" {
              let lightnesses = [ 0.25; 0.45; 0.65; 0.82 ]

              for l in lightnesses do
                  for step = 0 to 35 do
                      let hue = float (step * 10)
                      let outOfGamut = { L = l; C = 0.40; H = hue }
                      Expect.isFalse (Gamut.isOklchInSrgbGamut outOfGamut) "C = 0.40 is outside sRGB everywhere"

                      let mappedLch = Gamut.mapToSrgbGamut outOfGamut
                      let mappedSrgb = Gamut.mapToSrgb outOfGamut
                      let roundTripped = Oklch.fromSrgb mappedSrgb

                      Expect.isTrue (Gamut.isInSrgbGamut mappedSrgb) "mapped Srgb lies inside [0, 1]^3"
                      Expect.floatClose Accuracy.veryHigh mappedLch.L l "OKLCH lightness preserved"
                      Expect.floatClose Accuracy.veryHigh mappedLch.H hue "OKLCH hue preserved"
                      Expect.isTrue (mappedLch.C > 0.01) "non-trivial chroma retained at mid-lightness"

                      // Stepping 2 * DefaultEpsilon past mappedLch.C must cross outside the strict linear gamut.
                      let nudgedOut =
                          { mappedLch with
                              C = mappedLch.C + 2.5e-5 }
                          |> Oklch.toUnclippedSrgb

                      Expect.isFalse
                          (Gamut.isInSrgbGamutWithTolerance 0.0 nudgedOut)
                          (sprintf
                              "mapped chroma %.5f sits within epsilon of gamut surface at L=%.2f H=%.0f"
                              mappedLch.C
                              l
                              hue)

                      Expect.isTrue
                          (Oklch.hueDifference roundTripped.H hue < 0.05)
                          (sprintf "round-tripped Srgb hue drift < 0.05 deg (got %.4f vs %.1f)" roundTripped.H hue)
          }

          test "binary-search chroma reduction avoids the >10 deg hue shift of naive RGB channel clipping" {
              // High-lightness cobalt blue at L = 0.82, C = 0.35, H = 264 deg is the classic sRGB clipping
              // pathology: clamping R/G/B independently clips B at 1.0 while G rises, twisting blue strongly
              // towards cyan (>20 deg shift), whereas OKLCH chroma reduction holds H = 264 deg steady.
              let vividBlue = { L = 0.82; C = 0.35; H = 264.0 }

              let naiveClipped =
                  vividBlue |> Oklch.toUnclippedSrgb |> Gamut.clampSrgb |> Oklch.fromSrgb

              let gamutMapped = vividBlue |> Gamut.mapToSrgb |> Oklch.fromSrgb

              let naiveShift = Oklch.hueDifference naiveClipped.H vividBlue.H
              let mappedShift = Oklch.hueDifference gamutMapped.H vividBlue.H

              Expect.isTrue
                  (naiveShift > 10.0)
                  (sprintf "naive RGB clipping shifts hue significantly (got %.2f deg)" naiveShift)

              Expect.isTrue
                  (mappedShift < 0.05)
                  (sprintf "chroma-reduction gamut mapper preserves hue (got %.4f deg)" mappedShift)
          } ]

[<Tests>]
let contrastSolverTests =
    testList
        "ContrastSolver satisfaction, multi-surface solving, and UnsatisfiableConstraint diagnostics"
        [ test
              "solves darker ink on warm paper and lighter OnSolid ink on medium brand fill, verified on quantized #rrggbb" {
              let warmPaper = "#fdfbf7"

              let bodySolved =
                  ContrastSolver.solve
                      { L = 0.55; C = 0.02; H = 85.0 }
                      { Min = 0.15; Max = 0.60 }
                      { Min = 0.0; Max = 0.04 }
                      [ { BackgroundHex = warmPaper
                          MinRatio = 7.0 } ]

              match bodySolved with
              | Error e -> failtestf "expected AAA body ink solution, got Error: %s" e.Reason
              | Ok solved ->
                  let exactRatio = (Oklch.tryContrastRatioHex solved.Hex warmPaper).Value

                  Expect.isTrue
                      (exactRatio >= 7.0)
                      (sprintf "quantized hex %s clears 7.0:1 (got %.3f)" solved.Hex exactRatio)

                  Expect.isTrue (solved.Oklch.L >= 0.149 && solved.Oklch.L <= 0.601) "lightness stays within envelope"
                  // Minimality: it must not overshoot all the way to 0.15 when ~0.43 already clears 7.0:1!
                  Expect.isTrue
                      (solved.Oklch.L > 0.38)
                      (sprintf "solver chose nearest valid lightness rather than pole (L=%.3f)" solved.Oklch.L)

              let mediumAccent = "#743667"

              let onSolidSolved =
                  ContrastSolver.solve
                      { L = 0.90; C = 0.01; H = 85.0 }
                      { Min = 0.85; Max = 0.99 }
                      { Min = 0.0; Max = 0.02 }
                      [ { BackgroundHex = mediumAccent
                          MinRatio = 4.5 } ]

              match onSolidSolved with
              | Error e -> failtestf "expected OnSolid solution, got Error: %s" e.Reason
              | Ok solved ->
                  let exactRatio = (Oklch.tryContrastRatioHex solved.Hex mediumAccent).Value

                  Expect.isTrue
                      (exactRatio >= 4.5)
                      (sprintf "quantized OnSolid %s clears 4.5:1 (got %.3f)" solved.Hex exactRatio)
          }

          test "solves simultaneous multi-surface targets including mid-tone between dark and light backgrounds" {
              // Mid-tone indicator clearing 3.0:1 against BOTH dark #121212 and light #fafafa simultaneously.
              let dualSolved =
                  ContrastSolver.solve
                      { L = 0.50; C = 0.11; H = 225.0 }
                      { Min = 0.35; Max = 0.78 }
                      { Min = 0.08; Max = 0.14 }
                      [ { BackgroundHex = "#121212"
                          MinRatio = 3.0 }
                        { BackgroundHex = "#fafafa"
                          MinRatio = 3.0 } ]

              match dualSolved with
              | Error e -> failtestf "expected mid-tone multi-surface solution, got Error: %s" e.Reason
              | Ok solved ->
                  let rDark = (Oklch.tryContrastRatioHex solved.Hex "#121212").Value
                  let rLight = (Oklch.tryContrastRatioHex solved.Hex "#fafafa").Value
                  Expect.isTrue (rDark >= 3.0) (sprintf "clears 3.0:1 on dark surface (got %.3f)" rDark)
                  Expect.isTrue (rLight >= 3.0) (sprintf "clears 3.0:1 on light surface (got %.3f)" rLight)
                  Expect.isTrue (solved.Oklch.C >= 0.075) "retains requested chromaticity"
          }

          test "returns typed UnsatisfiableConstraint naming conflicting backgrounds and bounds when impossible" {
              // Lightness locked to [0.72, 0.82] cannot clear 7.0:1 against white #ffffff.
              let impossible =
                  ContrastSolver.solve
                      { L = 0.76; C = 0.05; H = 250.0 }
                      { Min = 0.72; Max = 0.82 }
                      { Min = 0.02; Max = 0.08 }
                      [ { BackgroundHex = "#ffffff"
                          MinRatio = 7.0 } ]

              match impossible with
              | Ok s -> failtestf "expected unsatisfiable constraint, got %s" s.Hex
              | Error diag ->
                  Expect.equal diag.Targets.Length 1 "one target diagnostic recorded"
                  Expect.equal diag.Targets[0].BackgroundHex "#ffffff" "names target background"
                  Expect.equal diag.Targets[0].RequiredRatio 7.0 "records required ratio"

                  Expect.isTrue
                      (diag.Targets[0].BestAchievedRatio < 7.0
                       && diag.Targets[0].BestAchievedRatio > 1.0)
                      "records best achievable ratio"

                  Expect.stringContains diag.Reason "#ffffff" "reason names failing background"
                  Expect.stringContains diag.Reason "0.720" "reason names envelope lower bound"

              // Conflicting dual targets: 7.0:1 against BOTH #ffffff and #000000 is physically impossible (sqrt(21) ≈ 4.58 max).
              let dualImpossible =
                  ContrastSolver.solveHex
                      { L = 0.55; C = 0.0; H = 0.0 }
                      { Min = 0.0; Max = 1.0 }
                      { Min = 0.0; Max = 0.05 }
                      [ { BackgroundHex = "#ffffff"
                          MinRatio = 7.0 }
                        { BackgroundHex = "#000000"
                          MinRatio = 7.0 } ]

              Expect.isError dualImpossible "7:1 simultaneously against black and white is physically impossible"
          } ]

[<Tests>]
let cvdAndSeparationTests =
    testList
        "Machado (2009) CVD simulation and Brand vs Critical perceptual separation"
        [ test
              "Protanopia, Deuteranopia, and Normal deltaE match ChartPalette bit-for-bit; Tritanopia preserves neutral greys" {
              let pairs = List.pairwise Defaults.chartSeriesHex

              for hexA, hexB in pairs do
                  let a = parseHexOrFail hexA
                  let b = parseHexOrFail hexB
                  let ta = (ChartPalette.tryParseHex hexA).Value
                  let tb = (ChartPalette.tryParseHex hexB).Value

                  Expect.floatClose
                      Accuracy.veryHigh
                      (Cvd.deltaE VisionMode.Normal a b)
                      (ChartPalette.deltaE None ta tb)
                      "Normal deltaE matches ChartPalette"

                  Expect.floatClose
                      Accuracy.veryHigh
                      (Cvd.deltaE VisionMode.Protanopia a b)
                      (ChartPalette.deltaE (Some ChartPalette.CvdKind.Protan) ta tb)
                      "Protanopia deltaE matches ChartPalette"

                  Expect.floatClose
                      Accuracy.veryHigh
                      (Cvd.deltaE VisionMode.Deuteranopia a b)
                      (ChartPalette.deltaE (Some ChartPalette.CvdKind.Deutan) ta tb)
                      "Deuteranopia deltaE matches ChartPalette"

              for grey in [ "#000000"; "#808080"; "#ffffff" ] do
                  for mode in Cvd.allVisionModes do
                      Expect.equal
                          (Cvd.trySimulateHex mode grey)
                          (Some grey)
                          (sprintf "%A preserves neutral %s" mode grey)

              // Blue vs blue-green compresses under tritanopia relative to normal vision.
              let blue = parseHexOrFail "#1d4ed8"
              let teal = parseHexOrFail "#0f766e"
              let normalDist = Cvd.deltaE VisionMode.Normal blue teal
              let tritanDist = Cvd.deltaE VisionMode.Tritanopia blue teal
              Expect.isTrue (tritanDist < normalDist) "blue-teal distance compresses under Machado tritanopia"
          }

          test "Brand vs Critical separation flags burgundy/red collisions and passes distinct teal/blue identities" {
              // Warm crimson/burgundy brand (#9b1c2c) colliding with critical red (#b91c1c): DeltaE < 18.0.
              match Cvd.tryCheckBrandCriticalSeparationHex Cvd.DefaultBrandCriticalMinDeltaE "#9b1c2c" "#b91c1c" with
              | Error e -> failtest e
              | Ok report ->
                  Expect.isFalse
                      report.Passed
                      "near-red burgundy brand fails 18.0 separation floor against critical red"

                  Expect.isTrue report.BrandInRedBurgundyZone "brand hue recognised in 345-35 deg hazard zone"
                  Expect.isTrue report.RequiresNonColourRedundancy "requires WCAG 1.4.1 icon/text redundancy"
                  Expect.isSome report.Diagnostic "diagnostic message populated"
                  Expect.stringContains report.Diagnostic.Value "345-35 deg" "diagnostic cites red/burgundy hazard band"

              // Deep dark burgundy (#3a0d16) vs bright scarlet critical (#dc2626): clears 18.0 by lightness/chroma,
              // yet still flags BrandInRedBurgundyZone + RequiresNonColourRedundancy.
              match Cvd.tryCheckBrandCriticalSeparationHex Cvd.DefaultBrandCriticalMinDeltaE "#3a0d16" "#dc2626" with
              | Error e -> failtest e
              | Ok report ->
                  Expect.isTrue report.Passed "dark burgundy vs bright scarlet clears DeltaE >= 18.0"
                  Expect.isTrue report.BrandInRedBurgundyZone "still identifies red/burgundy hue zone"
                  Expect.isTrue report.RequiresNonColourRedundancy "mandates non-colour redundancy in red/burgundy zone"

              // Cobalt blue brand (#1d4ed8) vs crimson critical (#b91c1c): well-separated across all vision modes.
              match Cvd.tryCheckBrandCriticalSeparationHex Cvd.DefaultBrandCriticalMinDeltaE "#1d4ed8" "#b91c1c" with
              | Error e -> failtest e
              | Ok report ->
                  Expect.isTrue report.Passed "blue brand clears 18.0 floor against critical across all CVD modes"
                  Expect.isFalse report.BrandInRedBurgundyZone "blue is outside red/burgundy hazard band"
                  Expect.isFalse report.RequiresNonColourRedundancy "no red-zone collision redundancy warning"
                  Expect.isNone report.Diagnostic "clean report has no diagnostic error"
          } ]

[<Tests>]
let analyticalPalettesTests =
    testList
        "AnalyticalPalettes 8! series optimiser and sequential/diverging ramps"
        [ test "6! optimiser achieves exact global optimum verified against independent recursive permutation oracle" {
              let sixSeries = [ "#1a86ac"; "#af153d"; "#d3241b"; "#21a766"; "#bf831c"; "#6454e5" ]

              let rec allPerms (xs: int list) : int list list =
                  match xs with
                  | [] -> [ [] ]
                  | _ ->
                      [ for x in xs do
                            let rest = xs |> List.filter (fun y -> y <> x)
                            for p in allPerms rest -> x :: p ]

              let srgbs = sixSeries |> List.map parseHexOrFail |> List.toArray

              let worstAdjFor (perm: int list) =
                  perm
                  |> List.pairwise
                  |> List.map (fun (i, j) ->
                      let dN = Cvd.deltaE VisionMode.Normal srgbs[i] srgbs[j]
                      let _, dC = Cvd.worstVisionDeltaE Cvd.protanDeutanModes srgbs[i] srgbs[j]
                      min dN dC)
                  |> List.min

              let oracleMax = allPerms [ 0..5 ] |> List.map worstAdjFor |> List.max

              match AnalyticalPalettes.optimiseSeriesOrder sixSeries with
              | Error e -> failtest e
              | Ok res ->
                  Expect.equal res.PermutationsEvaluated 720 "evaluated all 6! = 720 permutations"

                  Expect.floatClose
                      Accuracy.veryHigh
                      res.MinAdjacentWorstVisionDeltaE
                      oracleMax
                      "matches independent oracle global optimum"

                  Expect.isEmpty res.ChartPaletteFindings "optimised 6-series order passes ChartPalette.validateSeries"
          }

          test
              "8! = 40,320 optimiser repairs scrambled adjacency, passes all-pairs >= 10.0 and ChartPalette.validateSeries, is deterministic, and runs fast" {
              // 8 distinct categorical hues in L in [0.50, 0.65], C >= 0.115 where all 28 pairs clear DeltaE >= 10.0,
              // ordered poorly on input so crimson and vermilion sit adjacent and fail ChartPalette.validateSeries.
              let scrambled =
                  [ Gamut.toHex { L = 0.52; C = 0.150; H = 16.0 }
                    Gamut.toHex { L = 0.61; C = 0.165; H = 44.0 }
                    Gamut.toHex { L = 0.65; C = 0.135; H = 84.0 }
                    Gamut.toHex { L = 0.60; C = 0.150; H = 145.0 }
                    Gamut.toHex { L = 0.63; C = 0.115; H = 194.0 }
                    Gamut.toHex { L = 0.53; C = 0.145; H = 246.0 }
                    Gamut.toHex { L = 0.50; C = 0.180; H = 288.0 }
                    Gamut.toHex { L = 0.56; C = 0.175; H = 334.0 } ]

              let initialFindings =
                  scrambled |> List.map ColorVar.Hex |> ChartPalette.validateSeries

              Expect.isNonEmpty initialFindings "scrambled ordering fails ChartPalette adjacent separation gate"

              // Warm up JIT once before timing the 8! = 40,320 exhaustive pass.
              let warm = AnalyticalPalettes.optimiseSeriesOrder scrambled
              Expect.isOk warm "warm-up succeeds"

              let sw = Stopwatch.StartNew()
              let run1 = AnalyticalPalettes.optimiseSeriesOrder scrambled
              sw.Stop()
              let run2 = AnalyticalPalettes.optimiseSeriesOrder scrambled

              match run1, run2 with
              | Ok r1, Ok r2 ->
                  Expect.equal r1.PermutationsEvaluated 40320 "visited all 8! = 40,320 permutations"
                  Expect.equal r1.OrderedHex r2.OrderedHex "8! optimisation is 100% deterministic"
                  Expect.isTrue r1.AllPairsFloorPassed "all 28 pairs clear the 10.0 all-pairs floor"

                  Expect.isEmpty
                      r1.ChartPaletteFindings
                      "re-ordered 8-series palette passes ChartPalette.validateSeries"

                  Expect.isTrue
                      (sw.Elapsed.TotalMilliseconds < 50.0)
                      (sprintf "8! = 40,320 search completed in %.2f ms (budget < 50 ms)" sw.Elapsed.TotalMilliseconds)
              | Error e, _
              | _, Error e -> failtest e
          }

          test "all-pairs floor flags near-duplicate hues even when separated in slot order" {
              let withDuplicate =
                  [ "#1a86ac"
                    "#bf831c"
                    "#1c88ae" // near-duplicate of slot 1 (#1a86ac), DeltaE < 2
                    "#21a766" ]

              match AnalyticalPalettes.optimiseSeriesOrder withDuplicate with
              | Error e -> failtest e
              | Ok res ->
                  Expect.isFalse res.AllPairsFloorPassed "near-duplicate pair fails AllPairsFloor >= 10.0"
                  Expect.equal res.AllPairsViolations.Length 1 "records exact violating pair"

                  Expect.equal
                      (res.AllPairsViolations[0].SlotA, res.AllPairsViolations[0].SlotB)
                      (1, 3)
                      "names slots 1 and 3"
          }

          test
              "sequential monotone-L Bezier ramps pass ChartPalette.validateRamp across light and dark modes (3..7 stops) and refuse over-dense 9-stop single-label slices" {
              for stops in [ 3; 5; 7 ] do
                  let lightSpec = AnalyticalPalettes.defaultLightSequentialSpec stops 102.0 255.0

                  match AnalyticalPalettes.generateSequentialRamp lightSpec with
                  | Error errs -> failtestf "light sequential (%d stops) failed: %A" stops errs
                  | Ok ramp ->
                      Expect.equal ramp.StopsHex.Length stops "exact stop count emitted"
                      Expect.isTrue ramp.IsLightnessMonotone "OKLCH lightness is strictly monotone"
                      Expect.isTrue (ramp.MinLabelContrast >= 4.5) "every stop clears 4.5:1 label contrast"

                      Expect.isEmpty
                          (ChartPalette.validateRamp "sequential" false ramp.StopsHex ramp.LabelHex)
                          "ChartPalette.validateRamp passes with zero findings"

                  let darkSpec = AnalyticalPalettes.defaultDarkSequentialSpec stops 260.0 155.0

                  match AnalyticalPalettes.generateSequentialRamp darkSpec with
                  | Error errs -> failtestf "dark sequential (%d stops) failed: %A" stops errs
                  | Ok ramp ->
                      Expect.equal ramp.StopsHex.Length stops "exact stop count emitted"
                      Expect.isTrue ramp.IsLightnessMonotone "OKLCH lightness is strictly monotone"
                      Expect.isTrue (ramp.MinLabelContrast >= 4.5) "every stop clears 4.5:1 label contrast"

                      Expect.isEmpty
                          (ChartPalette.validateRamp "sequential" false ramp.StopsHex ramp.LabelHex)
                          "ChartPalette.validateRamp passes with zero findings"

              // 9 monotone stops constrained to clear 4.5:1 against a single label tone cannot span 8 * 6.0 = 48.0
              // CVD-safe OKLab units in a half-lightness envelope, so generateSequentialRamp refuses in both modes.
              Expect.isError
                  (AnalyticalPalettes.generateSequentialRamp (
                      AnalyticalPalettes.defaultLightSequentialSpec 9 102.0 255.0
                  ))
                  "over-dense 9-stop single-label light sequential ramp is cleanly refused"

              Expect.isError
                  (AnalyticalPalettes.generateSequentialRamp (
                      AnalyticalPalettes.defaultDarkSequentialSpec 9 260.0 155.0
                  ))
                  "over-dense 9-stop single-label dark sequential ramp is cleanly refused"
          }

          test
              "diverging ramps enforce odd stop counts, neutral midpoint, wing step symmetry, and ChartPalette.validateRamp" {
              Expect.isError
                  (AnalyticalPalettes.generateDivergingRamp (AnalyticalPalettes.defaultLightDivergingSpec 6 240.0 55.0))
                  "even stop count refused for diverging ramp"

              for stops in [ 3; 5; 7; 9 ] do
                  let lightSpec = AnalyticalPalettes.defaultLightDivergingSpec stops 240.0 55.0

                  match AnalyticalPalettes.generateDivergingRamp lightSpec with
                  | Error errs -> failtestf "light diverging (%d stops) failed: %A" stops errs
                  | Ok ramp ->
                      Expect.equal ramp.StopsHex.Length stops "exact odd stop count emitted"
                      Expect.isTrue ramp.IsMidpointNeutral "centre stop is perceptually neutral"
                      Expect.isTrue (ramp.MinLabelContrast >= 4.5) "every stop clears 4.5:1 label contrast"
                      // Quantization to 8-bit #rrggbb shifts DeltaE*100 by at most ~1.0 across mirrored wings.
                      Expect.isTrue
                          (ramp.MaxWingSymmetryDrift < 1.5)
                          (sprintf
                              "left/right wing perceptual steps are symmetric within quantization tolerance (drift %.3f)"
                              ramp.MaxWingSymmetryDrift)

                      Expect.isEmpty
                          (ChartPalette.validateRamp "diverging" true ramp.StopsHex ramp.LabelHex)
                          "ChartPalette.validateRamp passes with zero findings"

                  let darkSpec = AnalyticalPalettes.defaultDarkDivergingSpec stops 230.0 60.0

                  match AnalyticalPalettes.generateDivergingRamp darkSpec with
                  | Error errs -> failtestf "dark diverging (%d stops) failed: %A" stops errs
                  | Ok ramp ->
                      Expect.equal ramp.StopsHex.Length stops "exact odd stop count emitted"
                      Expect.isTrue ramp.IsMidpointNeutral "centre stop is perceptually neutral"
                      Expect.isTrue (ramp.MinLabelContrast >= 4.5) "every stop clears 4.5:1 label contrast"
                      Expect.isTrue (ramp.MaxWingSymmetryDrift < 1.5) "dark diverging wings are perceptually symmetric"

                      Expect.isEmpty
                          (ChartPalette.validateRamp "diverging" true ramp.StopsHex ramp.LabelHex)
                          "ChartPalette.validateRamp passes with zero findings"
          } ]
