namespace Fuaran.UI.ColourDesigner

/// Linear-light sRGB colour channels (`1.0` corresponds to D65 reference white).
type LinearRgb = { R: float; G: float; B: float }

/// Gamma-encoded sRGB colour channels, nominally in `[0.0, 1.0]`.
/// Unclipped conversions from wide-gamut perceptual spaces may yield channel
/// values outside `[0.0, 1.0]` until mapped via `Gamut.mapToSrgb` or clamped
/// via `Gamut.clampSrgb`.
type Srgb = { R: float; G: float; B: float }

/// Bjorn Ottosson's OKLab perceptual Cartesian colour coordinates (`L` in `[0.0, 1.0]`,
/// green-red axis `A`, blue-yellow axis `B`).
type Oklab = { L: float; A: float; B: float }

/// Cylindrical OKLCH perceptual colour coordinates (`L` lightness in `[0.0, 1.0]`,
/// `C >= 0.0` chroma, `H` hue angle in degrees `[0.0, 360.0)`).
type Oklch = { L: float; C: float; H: float }

/// Single-source Fable-portable sRGB <-> Linear RGB <-> OKLab <-> OKLCH conversions,
/// `#rrggbb` / `#rrggbbaa` hex codecs, and WCAG 2.x relative luminance and contrast ratio.
module Oklch =

    let private pi = 3.14159265358979323846
    let private degToRad = pi / 180.0
    let private radToDeg = 180.0 / pi

    let private hexLut =
        [| "0"
           "1"
           "2"
           "3"
           "4"
           "5"
           "6"
           "7"
           "8"
           "9"
           "a"
           "b"
           "c"
           "d"
           "e"
           "f" |]

    let private clamp01 (x: float) : float = max 0.0 (min 1.0 x)

    let private cbrt (x: float) : float =
        if x >= 0.0 then
            x ** (1.0 / 3.0)
        else
            -((-x) ** (1.0 / 3.0))

    let private nibble (c: char) : int option =
        if c >= '0' && c <= '9' then Some(int c - int '0')
        elif c >= 'a' && c <= 'f' then Some(int c - int 'a' + 10)
        elif c >= 'A' && c <= 'F' then Some(int c - int 'A' + 10)
        else None

    let private tryParseByte (s: string) (offset: int) : int option =
        match nibble s[offset], nibble s[offset + 1] with
        | Some hi, Some lo -> Some(hi * 16 + lo)
        | _ -> None

    /// Normalise a hue angle in degrees into `[0.0, 360.0)`.
    let normalizeHue (degrees: float) : float =
        let m = degrees % 360.0
        let shifted = if m < 0.0 then m + 360.0 else m
        if shifted >= 360.0 then 0.0 else shifted

    /// Shortest angular distance in degrees (`[0.0, 180.0]`) between two hue angles.
    let hueDifference (hueA: float) (hueB: float) : float =
        let diff = abs (normalizeHue hueA - normalizeHue hueB)
        if diff > 180.0 then 360.0 - diff else diff

    /// Parse a `#rrggbb` or `#rrggbbaa` hex string (case-insensitive, leading `#` required
    /// after trimming surrounding whitespace) into `(Srgb, alpha)` in `[0.0, 1.0]`.
    let tryParseHexWithAlpha (hex: string) : (Srgb * float) option =
        if isNull (box hex) then
            None
        else
            let s = hex.Trim()

            if s.Length = 7 && s[0] = '#' then
                match tryParseByte s 1, tryParseByte s 3, tryParseByte s 5 with
                | Some r, Some g, Some b ->
                    Some(
                        { R = float r / 255.0
                          G = float g / 255.0
                          B = float b / 255.0 },
                        1.0
                    )
                | _ -> None
            elif s.Length = 9 && s[0] = '#' then
                match tryParseByte s 1, tryParseByte s 3, tryParseByte s 5, tryParseByte s 7 with
                | Some r, Some g, Some b, Some a ->
                    Some(
                        { R = float r / 255.0
                          G = float g / 255.0
                          B = float b / 255.0 },
                        float a / 255.0
                    )
                | _ -> None
            else
                None

    /// Parse a `#rrggbb` or `#rrggbbaa` hex string into an opaque `Srgb` record
    /// (validating and ignoring the trailing alpha byte when 8 hex digits are supplied).
    let tryParseHex (hex: string) : Srgb option =
        tryParseHexWithAlpha hex |> Option.map fst

    /// Format an `Srgb` colour as a canonical lowercase `#rrggbb` string,
    /// clamping each channel to `[0.0, 1.0]` and rounding to the nearest 8-bit integer.
    let toHex (srgb: Srgb) : string =
        let toByte (c: float) =
            let scaled = int (floor (clamp01 c * 255.0 + 0.5))
            max 0 (min 255 scaled)

        let r = toByte srgb.R
        let g = toByte srgb.G
        let b = toByte srgb.B

        "#"
        + hexLut[r >>> 4]
        + hexLut[r &&& 15]
        + hexLut[g >>> 4]
        + hexLut[g &&& 15]
        + hexLut[b >>> 4]
        + hexLut[b &&& 15]

    /// Convert a single gamma-encoded sRGB channel to linear light (IEC 61966-2-1,
    /// sign-extended outside `[0.0, 1.0]` so unclipped round-trips never produce `NaN`).
    let channelToLinear (c: float) : float =
        if c >= 0.0 then
            if c <= 0.04045 then
                c / 12.92
            else
                ((c + 0.055) / 1.055) ** 2.4
        elif c >= -0.04045 then
            c / 12.92
        else
            -(((-c + 0.055) / 1.055) ** 2.4)

    /// Convert a single linear-light channel to gamma-encoded sRGB (IEC 61966-2-1,
    /// sign-extended outside `[0.0, 1.0]` so out-of-gamut excursions remain inspectable).
    let channelFromLinear (c: float) : float =
        let cutoff = 0.04045 / 12.92

        if c >= 0.0 then
            if c <= cutoff then
                12.92 * c
            else
                1.055 * (c ** (1.0 / 2.4)) - 0.055
        elif c >= -cutoff then
            12.92 * c
        else
            -(1.055 * ((-c) ** (1.0 / 2.4)) - 0.055)

    /// Convert gamma-encoded `Srgb` to `LinearRgb`.
    let srgbToLinear (srgb: Srgb) : LinearRgb =
        { R = channelToLinear srgb.R
          G = channelToLinear srgb.G
          B = channelToLinear srgb.B }

    /// Convert `LinearRgb` to unclipped gamma-encoded `Srgb`.
    let linearToSrgb (lin: LinearRgb) : Srgb =
        { R = channelFromLinear lin.R
          G = channelFromLinear lin.G
          B = channelFromLinear lin.B }

    /// Convert `LinearRgb` to `Oklab` using Bjorn Ottosson's reference matrices
    /// (bit-identical to `Fuaran.UI.ChartPalette`).
    let linearToOklab (lin: LinearRgb) : Oklab =
        let l = cbrt (0.4122214708 * lin.R + 0.5363325363 * lin.G + 0.0514459929 * lin.B)
        let m = cbrt (0.2119034982 * lin.R + 0.6806995451 * lin.G + 0.1073969566 * lin.B)
        let s = cbrt (0.0883024619 * lin.R + 0.2817188376 * lin.G + 0.6299787005 * lin.B)

        { L = 0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s
          A = 1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s
          B = 0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s }

    /// Convert `Oklab` to `LinearRgb` using Bjorn Ottosson's inverse matrices.
    let oklabToLinear (lab: Oklab) : LinearRgb =
        let lRoot = lab.L + 0.3963377774 * lab.A + 0.2158037573 * lab.B
        let mRoot = lab.L - 0.1055613458 * lab.A - 0.0638541728 * lab.B
        let sRoot = lab.L - 0.0894841775 * lab.A - 1.2914855480 * lab.B

        let l = lRoot * lRoot * lRoot
        let m = mRoot * mRoot * mRoot
        let s = sRoot * sRoot * sRoot

        { R = 4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s
          G = -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s
          B = -0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s }

    /// Convert Cartesian `Oklab` to cylindrical `Oklch` (`H = 0.0` when achromatic `C < 1e-7`).
    let oklabToOklch (lab: Oklab) : Oklch =
        let c = sqrt (lab.A * lab.A + lab.B * lab.B)

        let h =
            if c < 1e-7 then
                0.0
            else
                normalizeHue (atan2 lab.B lab.A * radToDeg)

        { L = lab.L; C = c; H = h }

    /// Convert cylindrical `Oklch` to Cartesian `Oklab`.
    let oklchToOklab (lch: Oklch) : Oklab =
        let c = max 0.0 lch.C
        let rad = lch.H * degToRad

        { L = lch.L
          A = c * cos rad
          B = c * sin rad }

    /// Convert `Srgb` directly to `Oklab`.
    let srgbToOklab (srgb: Srgb) : Oklab = srgb |> srgbToLinear |> linearToOklab

    /// Convert `Oklab` directly to unclipped `Srgb`.
    let oklabToUnclippedSrgb (lab: Oklab) : Srgb = lab |> oklabToLinear |> linearToSrgb

    /// Convert `Srgb` to `Oklch`.
    let fromSrgb (srgb: Srgb) : Oklch = srgb |> srgbToOklab |> oklabToOklch

    /// Convert `Oklch` to unclipped `Srgb` (use `Gamut.mapToSrgb` to gamut-map out-of-gamut colours
    /// without hue shift).
    let toUnclippedSrgb (lch: Oklch) : Srgb =
        lch |> oklchToOklab |> oklabToUnclippedSrgb

    /// Parse `#rrggbb` or `#rrggbbaa` directly into `Oklch`.
    let tryFromHex (hex: string) : Oklch option = tryParseHex hex |> Option.map fromSrgb

    /// WCAG 2.x relative luminance of an `Srgb` colour (clamped to `[0.0, 1.0]`),
    /// delegating to `Fuaran.UI.ChartPalette.relativeLuminance`.
    let relativeLuminance (srgb: Srgb) : float =
        Fuaran.UI.ChartPalette.relativeLuminance (clamp01 srgb.R, clamp01 srgb.G, clamp01 srgb.B)

    /// WCAG 2.x contrast ratio (`[1.0, 21.0]`) between two `Srgb` colours,
    /// delegating to `Fuaran.UI.ChartPalette.contrastRatio`.
    let contrastRatio (foreground: Srgb) (background: Srgb) : float =
        Fuaran.UI.ChartPalette.contrastRatio
            (clamp01 foreground.R, clamp01 foreground.G, clamp01 foreground.B)
            (clamp01 background.R, clamp01 background.G, clamp01 background.B)

    /// WCAG 2.x contrast ratio between two `#rrggbb` / `#rrggbbaa` hex strings, or `None`
    /// if either string is not valid hex.
    let tryContrastRatioHex (foregroundHex: string) (backgroundHex: string) : float option =
        match tryParseHex foregroundHex, tryParseHex backgroundHex with
        | Some fg, Some bg -> Some(contrastRatio fg bg)
        | _ -> None
