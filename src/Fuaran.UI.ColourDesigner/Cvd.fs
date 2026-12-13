namespace Fuaran.UI.ColourDesigner

/// Colour-vision mode for perceptual distance and accessibility evaluation.
[<RequireQualifiedAccess>]
type VisionMode =
    | Normal
    | Protanopia
    | Deuteranopia
    | Tritanopia

/// Measured OKLab `DeltaE * 100` between two palette indices under a specific `VisionMode`.
type PairDistance =
    { IndexA: int
      IndexB: int
      Mode: VisionMode
      DeltaE: float }

/// Diagnostic report for perceptual separation between two semantic colour roles
/// (such as application `Brand` identity ink versus `Critical` status ink).
type PerceptualSeparationResult =
    { Passed: bool
      MinRequiredDeltaE: float
      NormalDeltaE: float
      WorstVisionMode: VisionMode
      WorstDeltaE: float
      BrandInRedBurgundyZone: bool
      RequiresNonColourRedundancy: bool
      Diagnostic: string option }

/// Machado, Oliveira & Fernandes (2009) severity-1.0 linear-RGB colour-vision-deficiency
/// simulation and pairwise OKLab `DeltaE * 100` perceptual distance evaluation.
module Cvd =

    /// Default minimum perceptual separation (`OKLab DeltaE * 100 >= 18.0`) required between
    /// `Brand` identity ink and `Critical` error/status ink across normal and simulated vision.
    [<Literal>]
    let DefaultBrandCriticalMinDeltaE = 18.0

    /// Minimum OKLCH chroma at which a brand colour is treated as chromatic for hue-zone checks.
    [<Literal>]
    let RedBurgundyChromaThreshold = 0.03

    /// All four vision modes (`Normal`, `Protanopia`, `Deuteranopia`, `Tritanopia`).
    let allVisionModes: VisionMode list =
        [ VisionMode.Normal
          VisionMode.Protanopia
          VisionMode.Deuteranopia
          VisionMode.Tritanopia ]

    /// The three simulated colour-vision deficiencies.
    let deficiencyModes: VisionMode list =
        [ VisionMode.Protanopia; VisionMode.Deuteranopia; VisionMode.Tritanopia ]

    /// Red-green colour-vision deficiencies (`Protanopia` and `Deuteranopia`), matching
    /// `Fuaran.UI.ChartPalette`'s calibrated CVD pair.
    let protanDeutanModes: VisionMode list =
        [ VisionMode.Protanopia; VisionMode.Deuteranopia ]

    let private clamp01 (x: float) : float = max 0.0 (min 1.0 x)

    /// Human-readable lowercase name of a `VisionMode`.
    let modeName (mode: VisionMode) : string =
        match mode with
        | VisionMode.Normal -> "normal vision"
        | VisionMode.Protanopia -> "protanopia"
        | VisionMode.Deuteranopia -> "deuteranopia"
        | VisionMode.Tritanopia -> "tritanopia"

    /// Simulate a `VisionMode` in linear-light sRGB using Machado, Oliveira & Fernandes (2009)
    /// severity-1.0 matrices (`Protanopia` and `Deuteranopia` bit-identical to `Fuaran.UI.ChartPalette`).
    let simulateLinear (mode: VisionMode) (lin: LinearRgb) : LinearRgb =
        let row (m0: float, m1: float, m2: float) =
            clamp01 (m0 * lin.R + m1 * lin.G + m2 * lin.B)

        match mode with
        | VisionMode.Normal ->
            { R = clamp01 lin.R
              G = clamp01 lin.G
              B = clamp01 lin.B }
        | VisionMode.Protanopia ->
            { R = row (0.152286, 1.052583, -0.204868)
              G = row (0.114503, 0.786281, 0.099216)
              B = row (-0.003882, -0.048116, 1.051998) }
        | VisionMode.Deuteranopia ->
            { R = row (0.367322, 0.860646, -0.227968)
              G = row (0.280085, 0.672501, 0.047413)
              B = row (-0.011820, 0.042940, 0.968881) }
        | VisionMode.Tritanopia ->
            { R = row (1.255528, -0.076749, -0.178779)
              G = row (-0.078411, 0.930809, 0.147602)
              B = row (0.004733, 0.691367, 0.303900) }

    /// Simulate how an `Srgb` colour appears under `mode`, returning clamped `Srgb`.
    let simulate (mode: VisionMode) (srgb: Srgb) : Srgb =
        srgb
        |> Oklch.srgbToLinear
        |> simulateLinear mode
        |> Oklch.linearToSrgb
        |> Gamut.clampSrgb

    /// Project an `Srgb` colour directly into simulated `Oklab` without intermediate
    /// gamma re-encoding, matching `Fuaran.UI.ChartPalette.deltaE` to IEEE-754 precision.
    let simulateOklab (mode: VisionMode) (srgb: Srgb) : Oklab =
        let lin = Oklch.srgbToLinear srgb

        let simLin =
            match mode with
            | VisionMode.Normal -> lin
            | _ -> simulateLinear mode lin

        Oklch.linearToOklab simLin

    /// Simulate `#rrggbb` / `#rrggbbaa` under `mode` and format as canonical `#rrggbb`.
    let trySimulateHex (mode: VisionMode) (hex: string) : string option =
        Oklch.tryParseHex hex |> Option.map (simulate mode >> Oklch.toHex)

    /// Euclidean OKLab perceptual distance scaled by `100.0` (`OKLab DeltaE * 100`).
    let deltaEOklab (a: Oklab) (b: Oklab) : float =
        let dl = a.L - b.L
        let da = a.A - b.A
        let db = a.B - b.B
        100.0 * sqrt (dl * dl + da * da + db * db)

    /// OKLab `DeltaE * 100` between two `Srgb` colours under `mode`.
    let deltaE (mode: VisionMode) (a: Srgb) (b: Srgb) : float =
        deltaEOklab (simulateOklab mode a) (simulateOklab mode b)

    /// OKLab `DeltaE * 100` between two `#rrggbb` / `#rrggbbaa` hex strings under `mode`.
    let tryDeltaEHex (mode: VisionMode) (hexA: string) (hexB: string) : float option =
        match Oklch.tryParseHex hexA, Oklch.tryParseHex hexB with
        | Some a, Some b -> Some(deltaE mode a b)
        | _ -> None

    /// Minimum `(VisionMode, DeltaE)` between two `Srgb` colours across `modes`
    /// (defaults to `allVisionModes` when `modes` is empty).
    let worstVisionDeltaE (modes: VisionMode list) (a: Srgb) (b: Srgb) : VisionMode * float =
        let activeModes =
            if modes.IsEmpty then
                allVisionModes |> List.toArray
            else
                modes |> List.toArray

        let mutable worstMode = activeModes[0]
        let mutable worstDist = deltaE worstMode a b
        let lastMode = activeModes.Length - 1

        for i = 1 to lastMode do
            let m = activeModes[i]
            let d = deltaE m a b

            if d < worstDist then
                worstDist <- d
                worstMode <- m

        worstMode, worstDist

    /// Find the closest pair `(IndexA, IndexB)` (`0 <= IndexA < IndexB < n`) across `colours`
    /// and `modes` (`None` when fewer than two colours are supplied).
    let worstPairwiseDeltaE (modes: VisionMode list) (colours: Srgb list) : PairDistance option =
        let arr = colours |> List.toArray
        let n = arr.Length

        if n < 2 then
            None
        else
            let activeModes =
                if modes.IsEmpty then
                    allVisionModes |> List.toArray
                else
                    modes |> List.toArray

            let lastMode = activeModes.Length - 1
            // Precompute simulated OKLab per (mode, colour) once so pairwise distance is pure arithmetic.
            let labs = Array.zeroCreate<Oklab> (activeModes.Length * n)
            let lastIdx = n - 1

            for mi = 0 to lastMode do
                let m = activeModes[mi]
                let rowOffset = mi * n

                for ci = 0 to lastIdx do
                    labs[rowOffset + ci] <- simulateOklab m arr[ci]

            let mutable best: PairDistance option = None
            let lastOuter = n - 2

            for i = 0 to lastOuter do
                for j = i + 1 to lastIdx do
                    for mi = 0 to lastMode do
                        let rowOffset = mi * n
                        let d = deltaEOklab labs[rowOffset + i] labs[rowOffset + j]

                        match best with
                        | None ->
                            best <-
                                Some
                                    { IndexA = i
                                      IndexB = j
                                      Mode = activeModes[mi]
                                      DeltaE = d }
                        | Some current when d < current.DeltaE ->
                            best <-
                                Some
                                    { IndexA = i
                                      IndexB = j
                                      Mode = activeModes[mi]
                                      DeltaE = d }
                        | _ -> ()

            best

    /// Test whether an `Oklch` colour sits inside the red/burgundy hue collision band
    /// (`H in [345, 360) U [0, 35]` with chroma `C >= 0.03`).
    let isInRedBurgundyZone (lch: Oklch) : bool =
        if lch.C < RedBurgundyChromaThreshold then
            false
        else
            let h = Oklch.normalizeHue lch.H
            h >= 345.0 || h <= 35.0

    /// Evaluate perceptual separation between two named colour roles (`roleA` and `roleB`),
    /// optionally including all CVD simulations alongside normal vision.
    let checkPerceptualSeparation
        (minDeltaE: float)
        (includeCvd: bool)
        (roleA: string)
        (colourA: Srgb)
        (roleB: string)
        (colourB: Srgb)
        : PerceptualSeparationResult =
        let normalD = deltaE VisionMode.Normal colourA colourB
        let modes = if includeCvd then allVisionModes else [ VisionMode.Normal ]
        let worstMode, worstD = worstVisionDeltaE modes colourA colourB
        let lchA = Oklch.fromSrgb colourA
        let inRedZone = isInRedBurgundyZone lchA
        let passed = worstD >= minDeltaE
        let requiresRedundancy = inRedZone || not passed

        let diagnostic =
            if passed then
                None
            else
                let zoneNote =
                    if inRedZone then
                        sprintf " (%s hue %.1f deg lies in the 345-35 deg red/burgundy hazard band)" roleA lchA.H
                    else
                        ""

                Some(
                    sprintf
                        "Perceptual separation between %s and %s is %.1f under %s (normal %.1f), below required floor %.1f%s."
                        roleA
                        roleB
                        worstD
                        (modeName worstMode)
                        normalD
                        minDeltaE
                        zoneNote
                )

        { Passed = passed
          MinRequiredDeltaE = minDeltaE
          NormalDeltaE = normalD
          WorstVisionMode = worstMode
          WorstDeltaE = worstD
          BrandInRedBurgundyZone = inRedZone
          RequiresNonColourRedundancy = requiresRedundancy
          Diagnostic = diagnostic }

    /// Check perceptual separation between application `Brand` identity ink and `Critical`
    /// status ink across normal vision, protanopia, deuteranopia, and tritanopia, flagging
    /// red/burgundy hue collisions (`345-35 deg`) and WCAG 1.4.1 non-colour redundancy requirements.
    let checkBrandCriticalSeparation (minDeltaE: float) (brand: Srgb) (critical: Srgb) : PerceptualSeparationResult =
        checkPerceptualSeparation minDeltaE true "tone.brand" brand "tone.critical" critical

    /// Hex convenience wrapper around `checkBrandCriticalSeparation`.
    let tryCheckBrandCriticalSeparationHex
        (minDeltaE: float)
        (brandHex: string)
        (criticalHex: string)
        : Result<PerceptualSeparationResult, string> =
        match Oklch.tryParseHex brandHex, Oklch.tryParseHex criticalHex with
        | None, _ -> Error(sprintf "Brand colour '%s' is not a valid #rrggbb or #rrggbbaa hex colour." brandHex)
        | _, None -> Error(sprintf "Critical colour '%s' is not a valid #rrggbb or #rrggbbaa hex colour." criticalHex)
        | Some brand, Some critical -> Ok(checkBrandCriticalSeparation minDeltaE brand critical)
