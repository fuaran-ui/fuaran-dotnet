namespace Fuaran.UI.ColourDesigner

/// Deterministic binary-search chroma-reduction sRGB gamut mapping in OKLCH.
/// Preserves clamped lightness `L in [0.0, 1.0]` and hue `H` rather than shifting
/// hue via naive per-channel RGB clipping.
module Gamut =

    /// Target chroma convergence precision (`1e-5`) for binary-search gamut mapping.
    [<Literal>]
    let DefaultEpsilon = 1e-5

    /// Default channel boundary tolerance (`1e-6`) for `isInSrgbGamut`, accommodating
    /// floating-point round-trip noise on exact sRGB cube faces.
    [<Literal>]
    let DefaultGamutTolerance = 1e-6

    // All sRGB colours have OKLCH chroma C < 0.33; 0.45 strictly brackets the entire
    // sRGB gamut surface across every lightness and hue.
    [<Literal>]
    let private MaxPossibleSrgbChroma = 0.45

    // 24 bisection steps shrink an initial [0, 0.45] bracket to 0.45 / 2^24 ≈ 2.68e-8 << 1e-5.
    [<Literal>]
    let private MaxBisectionSteps = 24

    let private clamp01 (x: float) : float = max 0.0 (min 1.0 x)

    /// Clamp each sRGB channel independently into `[0.0, 1.0]`.
    let clampSrgb (srgb: Srgb) : Srgb =
        { R = clamp01 srgb.R
          G = clamp01 srgb.G
          B = clamp01 srgb.B }

    /// Test whether every channel of `srgb` lies within `[-tolerance, 1.0 + tolerance]`.
    let isInSrgbGamutWithTolerance (tolerance: float) (srgb: Srgb) : bool =
        let lo = -tolerance
        let hi = 1.0 + tolerance

        srgb.R >= lo
        && srgb.R <= hi
        && srgb.G >= lo
        && srgb.G <= hi
        && srgb.B >= lo
        && srgb.B <= hi

    /// Test whether `srgb` lies inside the sRGB `[0.0, 1.0]^3` cube within `DefaultGamutTolerance`.
    let isInSrgbGamut (srgb: Srgb) : bool =
        isInSrgbGamutWithTolerance DefaultGamutTolerance srgb

    let private isLinearInGamutStrict (lin: LinearRgb) : bool =
        lin.R >= 0.0
        && lin.R <= 1.0
        && lin.G >= 0.0
        && lin.G <= 1.0
        && lin.B >= 0.0
        && lin.B <= 1.0

    let private isOklchInLinearGamutStrict (lch: Oklch) : bool =
        lch |> Oklch.oklchToOklab |> Oklch.oklabToLinear |> isLinearInGamutStrict

    /// Test whether an `Oklch` colour converts into the sRGB `[0.0, 1.0]^3` cube
    /// within `DefaultGamutTolerance`.
    let isOklchInSrgbGamut (lch: Oklch) : bool =
        lch.L >= -DefaultGamutTolerance
        && lch.L <= 1.0 + DefaultGamutTolerance
        && isInSrgbGamut (Oklch.toUnclippedSrgb lch)

    /// Maximum in-gamut sRGB chroma at a given `(lightness, hue)` pair, found via
    /// bounded binary search to `DefaultEpsilon` (`1e-5`).
    let maxChroma (lightness: float) (hue: float) : float =
        let l = clamp01 lightness
        let h = Oklch.normalizeHue hue

        if l <= 0.0 || l >= 1.0 then
            0.0
        else
            let mutable lo = 0.0
            let mutable hi = MaxPossibleSrgbChroma

            for _ = 1 to MaxBisectionSteps do
                if hi - lo > DefaultEpsilon then
                    let mid = 0.5 * (lo + hi)

                    if isOklchInLinearGamutStrict { L = l; C = mid; H = h } then
                        lo <- mid
                    else
                        hi <- mid

            lo

    /// Map an `Oklch` colour into the sRGB gamut in OKLCH space by clamping `L` to `[0.0, 1.0]`
    /// and binary-searching `C` on `[0.0, lch.C]` at constant `(L, H)` within `DefaultEpsilon` (`1e-5`).
    let mapToSrgbGamut (lch: Oklch) : Oklch =
        let l = clamp01 lch.L
        let h = Oklch.normalizeHue lch.H
        let c = max 0.0 lch.C

        if l <= 0.0 then
            { L = 0.0; C = 0.0; H = h }
        elif l >= 1.0 then
            { L = 1.0; C = 0.0; H = h }
        else
            let candidate = { L = l; C = c; H = h }

            if isInSrgbGamut (Oklch.toUnclippedSrgb candidate) then
                candidate
            else
                let mutable lo = 0.0
                let mutable hi = min c MaxPossibleSrgbChroma

                for _ = 1 to MaxBisectionSteps do
                    if hi - lo > DefaultEpsilon then
                        let mid = 0.5 * (lo + hi)

                        if isOklchInLinearGamutStrict { L = l; C = mid; H = h } then
                            lo <- mid
                        else
                            hi <- mid

                { L = l; C = lo; H = h }

    /// Map an `Oklch` colour into in-gamut `Srgb` via OKLCH chroma reduction (`mapToSrgbGamut`),
    /// returning a clamped `[0.0, 1.0]^3` `Srgb` colour with preserved hue.
    let mapToSrgb (lch: Oklch) : Srgb =
        mapToSrgbGamut lch |> Oklch.toUnclippedSrgb |> clampSrgb

    /// Gamut-map an `Oklch` colour and format it as canonical lowercase `#rrggbb`.
    let toHex (lch: Oklch) : string = mapToSrgb lch |> Oklch.toHex
