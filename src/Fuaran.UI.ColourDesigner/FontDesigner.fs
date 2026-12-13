namespace Fuaran.UI.ColourDesigner

#nowarn "3261"

open System
open Fuaran.Core
open Fuaran.UI.Types

/// Weight-axis support declared by a bundled or fallback typeface.
[<RequireQualifiedAccess>]
type FontWeightSupport =
    | Variable of minWeight: int * maxWeight: int
    | Static of weights: int list

/// Broad structural classification of a typeface for fallback metric resolution.
[<RequireQualifiedAccess>]
type FontCategory =
    | Sans
    | Serif
    | Mono

/// CSS `@font-face` metric-matched fallback overrides (`size-adjust`, `ascent-override`,
/// `descent-override`, `line-gap-override`) preventing layout shift before or without webfont paint.
type FallbackMetrics =
    { SizeAdjustPct: float
      AscentOverridePct: float
      DescentOverridePct: float
      LineGapOverridePct: float }

/// Compile-time OpenType font metrics and metadata for a curated OFL family or fallback stack.
type FontMetrics =
    { FamilyId: string
      DisplayName: string
      CssStack: string
      Category: FontCategory
      Licence: string
      XHeightRatio: float
      CapHeightRatio: float
      AscenderRatio: float
      DescenderRatio: float
      WeightAxes: FontWeightSupport
      OpticalSizeRange: (float * float) option
      HasTabularNumerals: bool
      SupportsItalic: bool
      FallbackOverrides: FallbackMetrics }

/// Semantic typographic hierarchy roles derived by `FontDesigner`.
[<RequireQualifiedAccess>]
type TypographyRole =
    | Display
    | PageTitle
    | Section
    | Subsection
    | MinorHeading
    | Lede
    | Body
    | Control
    | Data
    | Caption
    | Eyebrow
    | Code

/// Functions over `TypographyRole`.
module TypographyRole =

    /// All semantic typographic roles in descending hierarchy order.
    let all: TypographyRole list =
        [ TypographyRole.Display
          TypographyRole.PageTitle
          TypographyRole.Section
          TypographyRole.Subsection
          TypographyRole.MinorHeading
          TypographyRole.Lede
          TypographyRole.Body
          TypographyRole.Control
          TypographyRole.Data
          TypographyRole.Caption
          TypographyRole.Eyebrow
          TypographyRole.Code ]

    /// Wire and JSON token for `TypographyRole`.
    let toString (role: TypographyRole) : string =
        match role with
        | TypographyRole.Display -> "Display"
        | TypographyRole.PageTitle -> "PageTitle"
        | TypographyRole.Section -> "Section"
        | TypographyRole.Subsection -> "Subsection"
        | TypographyRole.MinorHeading -> "MinorHeading"
        | TypographyRole.Lede -> "Lede"
        | TypographyRole.Body -> "Body"
        | TypographyRole.Control -> "Control"
        | TypographyRole.Data -> "Data"
        | TypographyRole.Caption -> "Caption"
        | TypographyRole.Eyebrow -> "Eyebrow"
        | TypographyRole.Code -> "Code"

    /// Lowercase CSS slug for `TypographyRole`.
    let slug (role: TypographyRole) : string =
        match role with
        | TypographyRole.Display -> "display"
        | TypographyRole.PageTitle -> "page-title"
        | TypographyRole.Section -> "section"
        | TypographyRole.Subsection -> "subsection"
        | TypographyRole.MinorHeading -> "minor-heading"
        | TypographyRole.Lede -> "lede"
        | TypographyRole.Body -> "body"
        | TypographyRole.Control -> "control"
        | TypographyRole.Data -> "data"
        | TypographyRole.Caption -> "caption"
        | TypographyRole.Eyebrow -> "eyebrow"
        | TypographyRole.Code -> "code"

    /// Parse a `TypographyRole` case-insensitively.
    let tryParse (s: string) : TypographyRole option =
        if isNull s then
            None
        else
            match s.Trim().ToLowerInvariant() with
            | "display" -> Some TypographyRole.Display
            | "pagetitle"
            | "page-title"
            | "page_title" -> Some TypographyRole.PageTitle
            | "section" -> Some TypographyRole.Section
            | "subsection" -> Some TypographyRole.Subsection
            | "minorheading"
            | "minor-heading"
            | "minor_heading" -> Some TypographyRole.MinorHeading
            | "lede" -> Some TypographyRole.Lede
            | "body" -> Some TypographyRole.Body
            | "control" -> Some TypographyRole.Control
            | "data" -> Some TypographyRole.Data
            | "caption" -> Some TypographyRole.Caption
            | "eyebrow" -> Some TypographyRole.Eyebrow
            | "code" -> Some TypographyRole.Code
            | _ -> None

/// Resolved CSS typography specification for one semantic `TypographyRole`.
type ResolvedRoleStyle =
    { Role: TypographyRole
      FontStack: string
      FontFamilyId: string
      FontSizeRem: float
      FontSizeCss: string
      LineHeight: float
      FontWeight: int
      TrackingEm: float
      TrackingCss: string
      OpticalSizePt: float option
      FontVariantNumeric: string option
      FontFeatureSettings: string option }

/// Metric-coupled control heights (`--fuaran-control-height-{sm,md,lg}`) derived so glyph ascenders,
/// descenders, and interactive padding never clip at any base font size or density profile.
type ControlHeightTokens =
    { Sm: string
      Md: string
      Lg: string
      SmRem: float
      MdRem: float
      LgRem: float }

/// Authoring-side typographic inputs carried on `ChromaticBrief` and `ThemeSpecification`.
type TypographyBrief =
    { DisplayFontFamily: string option
      ReadingFontFamily: string option
      SansFontFamily: string option
      MonoFontFamily: string option
      BaseSizePx: float option
      ScaleRatio: float option
      LineHeightBias: float
      TrackingBiasEm: float }

/// Complete Fable-portable output of `FontDesigner.derive`.
type ResolvedTypography =
    { DisplayStack: string
      ReadingStack: string
      SansStack: string
      MonoStack: string
      DisplayMetrics: FontMetrics
      ReadingMetrics: FontMetrics
      SansMetrics: FontMetrics
      MonoMetrics: FontMetrics
      BaseSizePx: float
      ScaleRatio: float
      LineHeightBias: float
      TrackingBiasEm: float
      FontScale: FontScale
      FontWeight: FontWeight
      LineHeight: LineHeight
      ControlHeight: ControlHeightTokens
      Roles: ResolvedRoleStyle list }

/// Curated 6-family locally bundled OFL font catalogue with pre-extracted OpenType metrics.
module FontCatalogue =

    /// Reference x-height ratio of *IBM Plex Sans* (`0.528`) against which apparent body sizes normalise.
    [<Literal>]
    let ReferenceXHeightRatio = 0.528

    /// Curated *IBM Plex Sans* (`ibm-plex-sans`, variable `wght 100..700`, OFL-1.1).
    let ibmPlexSans: FontMetrics =
        { FamilyId = "ibm-plex-sans"
          DisplayName = "IBM Plex Sans"
          CssStack = "'IBM Plex Sans', system-ui, -apple-system, 'Segoe UI', Roboto, sans-serif"
          Category = FontCategory.Sans
          Licence = "OFL-1.1"
          XHeightRatio = 0.528
          CapHeightRatio = 0.698
          AscenderRatio = 1.025
          DescenderRatio = 0.275
          WeightAxes = FontWeightSupport.Variable(100, 700)
          OpticalSizeRange = None
          HasTabularNumerals = true
          SupportsItalic = true
          FallbackOverrides =
            { SizeAdjustPct = 101.73
              AscentOverridePct = 100.76
              DescentOverridePct = 27.03
              LineGapOverridePct = 0.0 } }

    /// Curated *IBM Plex Mono* (`ibm-plex-mono`, static `400/500/600` with `tnum` and `zero`, OFL-1.1).
    let ibmPlexMono: FontMetrics =
        { FamilyId = "ibm-plex-mono"
          DisplayName = "IBM Plex Mono"
          CssStack = "'IBM Plex Mono', ui-monospace, 'SFMono-Regular', Menlo, Consolas, monospace"
          Category = FontCategory.Mono
          Licence = "OFL-1.1"
          XHeightRatio = 0.528
          CapHeightRatio = 0.698
          AscenderRatio = 1.025
          DescenderRatio = 0.275
          WeightAxes = FontWeightSupport.Static [ 400; 500; 600 ]
          OpticalSizeRange = None
          HasTabularNumerals = true
          SupportsItalic = false
          FallbackOverrides =
            { SizeAdjustPct = 100.0
              AscentOverridePct = 102.5
              DescentOverridePct = 27.5
              LineGapOverridePct = 0.0 } }

    /// Curated *Source Serif 4* (`source-serif-4`, variable `opsz 8..60`, `wght 300..700`, OFL-1.1).
    let sourceSerif4: FontMetrics =
        { FamilyId = "source-serif-4"
          DisplayName = "Source Serif 4"
          CssStack = "'Source Serif 4', Georgia, 'Times New Roman', serif"
          Category = FontCategory.Serif
          Licence = "OFL-1.1"
          XHeightRatio = 0.475
          CapHeightRatio = 0.660
          AscenderRatio = 0.918
          DescenderRatio = 0.270
          WeightAxes = FontWeightSupport.Variable(300, 700)
          OpticalSizeRange = Some(8.0, 60.0)
          HasTabularNumerals = true
          SupportsItalic = true
          FallbackOverrides =
            { SizeAdjustPct = 98.55
              AscentOverridePct = 93.15
              DescentOverridePct = 27.40
              LineGapOverridePct = 0.0 } }

    /// Curated *Inter* (`inter`, variable `wght 300..700` with `tnum` and `cv05`, OFL-1.1).
    let inter: FontMetrics =
        { FamilyId = "inter"
          DisplayName = "Inter"
          CssStack = "'Inter', system-ui, -apple-system, 'Segoe UI', Roboto, sans-serif"
          Category = FontCategory.Sans
          Licence = "OFL-1.1"
          XHeightRatio = 0.545
          CapHeightRatio = 0.727
          AscenderRatio = 0.969
          DescenderRatio = 0.242
          WeightAxes = FontWeightSupport.Variable(300, 700)
          OpticalSizeRange = None
          HasTabularNumerals = true
          SupportsItalic = false
          FallbackOverrides =
            { SizeAdjustPct = 105.01
              AscentOverridePct = 92.28
              DescentOverridePct = 23.05
              LineGapOverridePct = 0.0 } }

    /// Curated *Space Grotesk* (`space-grotesk`, variable `wght 400..700`, OFL-1.1).
    let spaceGrotesk: FontMetrics =
        { FamilyId = "space-grotesk"
          DisplayName = "Space Grotesk"
          CssStack = "'Space Grotesk', system-ui, -apple-system, 'Segoe UI', Roboto, sans-serif"
          Category = FontCategory.Sans
          Licence = "OFL-1.1"
          XHeightRatio = 0.510
          CapHeightRatio = 0.700
          AscenderRatio = 0.960
          DescenderRatio = 0.260
          WeightAxes = FontWeightSupport.Variable(400, 700)
          OpticalSizeRange = None
          HasTabularNumerals = true
          SupportsItalic = false
          FallbackOverrides =
            { SizeAdjustPct = 98.27
              AscentOverridePct = 97.69
              DescentOverridePct = 26.46
              LineGapOverridePct = 0.0 } }

    /// Curated *EB Garamond* (`eb-garamond`, static `500` italic wordmark / Source cut, OFL-1.1).
    let ebGaramond: FontMetrics =
        { FamilyId = "eb-garamond"
          DisplayName = "EB Garamond"
          CssStack = "'EB Garamond', Garamond, 'Times New Roman', serif"
          Category = FontCategory.Serif
          Licence = "OFL-1.1"
          XHeightRatio = 0.405
          CapHeightRatio = 0.630
          AscenderRatio = 0.900
          DescenderRatio = 0.300
          WeightAxes = FontWeightSupport.Static [ 500 ]
          OpticalSizeRange = None
          HasTabularNumerals = true
          SupportsItalic = true
          FallbackOverrides =
            { SizeAdjustPct = 84.02
              AscentOverridePct = 107.12
              DescentOverridePct = 35.71
              LineGapOverridePct = 0.0 } }

    /// All six curated locally bundled OFL families in canonical order.
    let all: FontMetrics list =
        [ ibmPlexSans; ibmPlexMono; sourceSerif4; inter; spaceGrotesk; ebGaramond ]

    /// All curated family slugs in canonical order.
    let allIds: string list = all |> List.map _.FamilyId

    let private stripQuotes (s: string) : string =
        s.Trim().Trim('\'', '"').Trim().ToLowerInvariant()

    /// Resolve a curated OFL family by slug (`"ibm-plex-sans"`), display name (`"IBM Plex Sans"`),
    /// or leading CSS stack family token.
    let tryFind (familyOrStack: string) : FontMetrics option =
        if isNull familyOrStack || familyOrStack.Trim() = "" then
            None
        else
            let rawLower = familyOrStack.Trim().ToLowerInvariant()

            let headToken =
                match rawLower.IndexOf ',' with
                | -1 -> stripQuotes rawLower
                | idx -> stripQuotes (rawLower.Substring(0, idx))

            all
            |> List.tryFind (fun m ->
                m.FamilyId = rawLower
                || m.FamilyId = headToken
                || m.DisplayName.ToLowerInvariant() = rawLower
                || m.DisplayName.ToLowerInvariant() = headToken)

    /// True when `familyOrStack` names one of the 6 curated OFL families (allowlisted for untrusted recipes).
    let isApprovedFamily (familyOrStack: string) : bool = (tryFind familyOrStack).IsSome

    /// Emit a `@font-face` fallback descriptor block (`size-adjust`, `ascent-override`,
    /// `descent-override`, `line-gap-override`) for a curated family.
    let fallbackDescriptorDeclarations (metrics: FontMetrics) : (string * string) list =
        let fmtPct p = JsonCodec.formatDecimal p + "%"

        [ "size-adjust", fmtPct metrics.FallbackOverrides.SizeAdjustPct
          "ascent-override", fmtPct metrics.FallbackOverrides.AscentOverridePct
          "descent-override", fmtPct metrics.FallbackOverrides.DescentOverridePct
          "line-gap-override", fmtPct metrics.FallbackOverrides.LineGapOverridePct ]

/// Functions and `WIRE_FORMAT §21.1`-bounded JSON codec for `TypographyBrief`.
module TypographyBrief =

    open JsonCodec

    /// Empty `TypographyBrief` delegating every axis to the active `DesignLanguageSpec`.
    let empty: TypographyBrief =
        { DisplayFontFamily = None
          ReadingFontFamily = None
          SansFontFamily = None
          MonoFontFamily = None
          BaseSizePx = None
          ScaleRatio = None
          LineHeightBias = 0.0
          TrackingBiasEm = 0.0 }

    /// Build the canonical `JVal` AST for a `TypographyBrief`.
    let toJson (b: TypographyBrief) : JVal =
        JObj(
            [ b.BaseSizePx |> Option.map (fun v -> "baseSizePx", JFloat v)
              b.DisplayFontFamily |> Option.map (fun s -> "displayFontFamily", JStr s)
              (if abs b.LineHeightBias > 1e-9 then
                   Some("lineHeightBias", JFloat b.LineHeightBias)
               else
                   None)
              b.MonoFontFamily |> Option.map (fun s -> "monoFontFamily", JStr s)
              b.ReadingFontFamily |> Option.map (fun s -> "readingFontFamily", JStr s)
              b.SansFontFamily |> Option.map (fun s -> "sansFontFamily", JStr s)
              b.ScaleRatio |> Option.map (fun v -> "scaleRatio", JFloat v)
              (if abs b.TrackingBiasEm > 1e-9 then
                   Some("trackingBiasEm", JFloat b.TrackingBiasEm)
               else
                   None) ]
            |> List.choose id
        )

    /// Decode a `TypographyBrief` from a parsed `JVal` object (backward-compatible with v1 `BriefTypographyOverrides`).
    let decode (path: string) (v: JVal) : Result<TypographyBrief, CodecError> =
        codecResult {
            let! tf = asObj path v
            let! disp = optField path "displayFontFamily" tf asNonEmptyStr
            let! reading = optField path "readingFontFamily" tf asNonEmptyStr
            let! sans = optField path "sansFontFamily" tf asNonEmptyStr
            let! mono = optField path "monoFontFamily" tf asNonEmptyStr
            let! basePx = optField path "baseSizePx" tf asFloatVal
            let! ratio = optField path "scaleRatio" tf asFloatVal
            let! lhBias = dfltField path "lineHeightBias" 0.0 tf asFloatVal
            let! trBias = dfltField path "trackingBiasEm" 0.0 tf asFloatVal

            match basePx with
            | Some px when px < 13.0 || px > 20.0 ->
                return! fail CodecErrorCode.OutOfRange (path + ".baseSizePx") "baseSizePx must lie in [13.0, 20.0]."
            | _ ->
                match ratio with
                | Some r when r < 1.125 || r > 1.333 ->
                    return!
                        fail CodecErrorCode.OutOfRange (path + ".scaleRatio") "scaleRatio must lie in [1.125, 1.333]."
                | _ ->
                    if lhBias < -0.25 || lhBias > 0.50 then
                        return!
                            fail
                                CodecErrorCode.OutOfRange
                                (path + ".lineHeightBias")
                                "lineHeightBias must lie in [-0.25, 0.50]."
                    elif trBias < -0.05 || trBias > 0.10 then
                        return!
                            fail
                                CodecErrorCode.OutOfRange
                                (path + ".trackingBiasEm")
                                "trackingBiasEm must lie in [-0.05, 0.10]."
                    else
                        return
                            { DisplayFontFamily = disp
                              ReadingFontFamily = reading
                              SansFontFamily = sans
                              MonoFontFamily = mono
                              BaseSizePx = basePx
                              ScaleRatio = ratio
                              LineHeightBias = lhBias
                              TrackingBiasEm = trBias }
        }

/// Fable-portable x-height-normalised typographic system generator and control-height coupler.
module FontDesigner =

    open JsonCodec

    /// Minimum legible CSS `rem` size (`12px` at standard `16px` root) enforced on `Eyebrow`, `Caption`, `Data`, and `Code`.
    [<Literal>]
    let MinLegibleRoleRem = 0.75

    let private fallbackSystemSans: FontMetrics =
        { FamilyId = "system-sans"
          DisplayName = "System Sans"
          CssStack = "system-ui, -apple-system, BlinkMacSystemFont, \"Segoe UI\", Roboto, sans-serif"
          Category = FontCategory.Sans
          Licence = "System"
          XHeightRatio = FontCatalogue.ReferenceXHeightRatio
          CapHeightRatio = 0.700
          AscenderRatio = 0.980
          DescenderRatio = 0.250
          WeightAxes = FontWeightSupport.Variable(400, 700)
          OpticalSizeRange = None
          HasTabularNumerals = false
          SupportsItalic = true
          FallbackOverrides =
            { SizeAdjustPct = 100.0
              AscentOverridePct = 98.0
              DescentOverridePct = 25.0
              LineGapOverridePct = 0.0 } }

    let private fallbackSystemSerif: FontMetrics =
        { fallbackSystemSans with
            FamilyId = "system-serif"
            DisplayName = "System Serif"
            CssStack = "Georgia, 'Times New Roman', serif"
            Category = FontCategory.Serif
            XHeightRatio = 0.480
            CapHeightRatio = 0.670
            AscenderRatio = 0.920
            DescenderRatio = 0.260 }

    let private fallbackSystemMono: FontMetrics =
        { fallbackSystemSans with
            FamilyId = "system-mono"
            DisplayName = "System Mono"
            CssStack = "ui-monospace, \"SF Mono\", Menlo, Consolas, monospace"
            Category = FontCategory.Mono
            XHeightRatio = FontCatalogue.ReferenceXHeightRatio
            CapHeightRatio = 0.690
            AscenderRatio = 0.980
            DescenderRatio = 0.250
            HasTabularNumerals = true }

    /// Resolve a family slug, display name, or safe CSS stack into `(FontMetrics, cssStack)`.
    let resolveMetrics (category: FontCategory) (familyOrStack: string) : FontMetrics * string =
        match FontCatalogue.tryFind familyOrStack with
        | Some curated -> curated, curated.CssStack
        | None ->
            let baseFallback =
                match category with
                | FontCategory.Sans -> fallbackSystemSans
                | FontCategory.Serif -> fallbackSystemSerif
                | FontCategory.Mono -> fallbackSystemMono

            let trimmed = if isNull familyOrStack then "" else familyOrStack.Trim()

            if trimmed = "" then
                baseFallback, baseFallback.CssStack
            else
                { baseFallback with
                    FamilyId = trimmed.ToLowerInvariant()
                    DisplayName = trimmed
                    CssStack = trimmed },
                trimmed

    let private clamp (lo: float) (hi: float) (v: float) : float = max lo (min hi v)

    let private fmtRem (r: float) : string = formatDecimal r + "rem"

    let private fmtEm (e: float) : string = formatDecimal e + "em"

    /// Compute the bounded x-height normalisation multiplier relative to *IBM Plex Sans* (`0.528`),
    /// preserving readable optical parity across tall (`Inter` `0.545`) and low (`EB Garamond` `0.405`) x-height faces.
    let xHeightNormalisationFactor (metrics: FontMetrics) : float =
        let safeX = max 0.30 metrics.XHeightRatio
        clamp 0.85 1.24 (FontCatalogue.ReferenceXHeightRatio / safeX)

    /// Compute the CSS `rem` size for a `TypographyRole` given base size, modular scale ratio, and role metrics.
    let deriveRoleSizeRem
        (baseSizePx: float)
        (scaleRatio: float)
        (metrics: FontMetrics)
        (role: TypographyRole)
        : float =
        let clampedPx = clamp 13.0 20.0 baseSizePx
        let clampedRatio = clamp 1.125 1.333 scaleRatio
        let nominalRem = clampedPx / 16.0
        let xFactor = xHeightNormalisationFactor metrics

        // Damp positive scale steps gently so extreme ratios (1.333) remain proportioned at Display/PageTitle.
        let stepExponent =
            match role with
            | TypographyRole.Display -> 3.15
            | TypographyRole.PageTitle -> 2.35
            | TypographyRole.Section -> 1.55
            | TypographyRole.Subsection -> 1.15
            | TypographyRole.MinorHeading -> 0.75
            | TypographyRole.Lede -> 0.55
            | TypographyRole.Body -> 0.0
            | TypographyRole.Control -> -0.30
            | TypographyRole.Data -> -0.35
            | TypographyRole.Code -> -0.45
            | TypographyRole.Caption -> -0.75
            | TypographyRole.Eyebrow -> -1.05

        let dampFactor =
            if stepExponent > 1.5 then
                // Gentle log compression on large heading jumps at wide scale ratios.
                1.0 + (stepExponent - 1.5) * 0.82
            else
                1.0

        let rawScale =
            if stepExponent > 1.5 then
                (clampedRatio ** 1.5)
                * ((1.0 + (clampedRatio - 1.0) * 0.85) ** (stepExponent - 1.5) * dampFactor
                   / dampFactor)
            else
                clampedRatio ** stepExponent

        let normalised = nominalRem * rawScale * xFactor

        let floorRem =
            match role with
            | TypographyRole.Eyebrow
            | TypographyRole.Caption
            | TypographyRole.Data
            | TypographyRole.Code -> MinLegibleRoleRem
            | TypographyRole.Control -> 0.78
            | _ -> MinLegibleRoleRem

        let rounded = Math.Round(max floorRem normalised * 10000.0) / 10000.0
        max floorRem rounded

    /// Clamp a requested weight to the closest weight supported by `metrics`.
    let resolveWeightForMetrics (metrics: FontMetrics) (targetWeight: int) : int =
        match metrics.WeightAxes with
        | FontWeightSupport.Variable(lo, hi) -> max lo (min hi targetWeight)
        | FontWeightSupport.Static weights ->
            if weights.IsEmpty then
                targetWeight
            else
                weights |> List.minBy (fun w -> abs (w - targetWeight))

    /// Derive metric-coupled control heights (`--fuaran-control-height-{sm,md,lg}`) from interface
    /// font metrics (`AscenderRatio + DescenderRatio`), normalised control text size, and density.
    let deriveControlHeights
        (interfaceMetrics: FontMetrics)
        (controlSizeRem: float)
        (density: DensityProfile)
        (borderWeightPx: float)
        : ControlHeightTokens =
        let ascDescSpan =
            max 1.15 (interfaceMetrics.AscenderRatio + interfaceMetrics.DescenderRatio)

        let glyphHeightRem = controlSizeRem * ascDescSpan
        let borderRem = clamp 0.0 0.25 ((borderWeightPx * 2.0) / 16.0)

        let floorSm, floorMd, floorLg, padSm, padMd, padLg =
            match density with
            | DensityProfile.Compact -> 1.625, 2.00, 2.50, 0.56, 0.92, 1.28
            | DensityProfile.Standard -> 1.75, 2.25, 2.75, 0.74, 1.15, 1.54
            | DensityProfile.Spacious -> 2.00, 2.50, 3.00, 0.92, 1.38, 1.82

        let smRaw = max floorSm (glyphHeightRem * 0.92 + padSm + borderRem)

        let mdRaw =
            max (max floorMd (smRaw + 0.30)) (glyphHeightRem * 1.00 + padMd + borderRem)

        let lgRaw =
            max (max floorLg (mdRaw + 0.35)) (glyphHeightRem * 1.08 + padLg + borderRem)

        let round4 x = Math.Round(x * 10000.0) / 10000.0
        let sm = round4 smRaw
        let md = round4 mdRaw
        let lg = round4 lgRaw

        { Sm = fmtRem sm
          Md = fmtRem md
          Lg = fmtRem lg
          SmRem = sm
          MdRem = md
          LgRem = lg }

    /// Deterministically derive the complete `ResolvedTypography` from `grammar.Typography`, `brief`,
    /// `density`, and `borderWeightPx`.
    let derive
        (grammarTypo: TypographyGrammarSpec)
        (brief: TypographyBrief)
        (density: DensityProfile)
        (borderWeightPx: float)
        : ResolvedTypography =
        let displayInput =
            brief.DisplayFontFamily |> Option.defaultValue grammarTypo.DisplayFontFamily

        let readingInput =
            brief.ReadingFontFamily
            |> Option.orElse brief.SansFontFamily
            |> Option.defaultValue grammarTypo.ReadingFontFamily

        let sansInput =
            brief.SansFontFamily |> Option.defaultValue grammarTypo.SansFontFamily

        let monoInput =
            brief.MonoFontFamily |> Option.defaultValue grammarTypo.MonoFontFamily

        let displayMetrics, displayStack = resolveMetrics FontCategory.Serif displayInput
        let readingMetrics, readingStack = resolveMetrics FontCategory.Serif readingInput
        let sansMetrics, sansStack = resolveMetrics FontCategory.Sans sansInput
        let monoMetrics, monoStack = resolveMetrics FontCategory.Mono monoInput

        let baseSizePx =
            brief.BaseSizePx
            |> Option.defaultValue grammarTypo.BaseSizePx
            |> clamp 13.0 20.0

        let scaleRatio =
            brief.ScaleRatio
            |> Option.defaultValue grammarTypo.ScaleRatio
            |> clamp 1.125 1.333

        let lhBias = clamp -0.25 0.50 (grammarTypo.LineHeightBias + brief.LineHeightBias)
        let trBias = clamp -0.05 0.10 (grammarTypo.TrackingBiasEm + brief.TrackingBiasEm)

        let buildRole (role: TypographyRole) : ResolvedRoleStyle =
            let metrics, stack =
                match role with
                | TypographyRole.Display
                | TypographyRole.PageTitle -> displayMetrics, displayStack
                | TypographyRole.Lede
                | TypographyRole.Body -> readingMetrics, readingStack
                | TypographyRole.Code -> monoMetrics, monoStack
                | TypographyRole.Section
                | TypographyRole.Subsection
                | TypographyRole.MinorHeading
                | TypographyRole.Control
                | TypographyRole.Data
                | TypographyRole.Caption
                | TypographyRole.Eyebrow -> sansMetrics, sansStack

            let sizeRem = deriveRoleSizeRem baseSizePx scaleRatio metrics role

            let baseLh =
                match role with
                | TypographyRole.Display -> 1.12
                | TypographyRole.PageTitle -> 1.18
                | TypographyRole.Section -> 1.24
                | TypographyRole.Subsection
                | TypographyRole.MinorHeading -> 1.30
                | TypographyRole.Lede -> 1.45
                | TypographyRole.Body -> 1.55
                | TypographyRole.Control -> 1.25
                | TypographyRole.Data -> 1.35
                | TypographyRole.Caption -> 1.40
                | TypographyRole.Eyebrow -> 1.25
                | TypographyRole.Code -> 1.45

            let spanAdj =
                max 0.0 ((metrics.AscenderRatio + metrics.DescenderRatio - 1.25) * 0.25)

            let lineHeight =
                Math.Round((clamp 1.05 2.10 (baseLh + spanAdj + lhBias)) * 1000.0) / 1000.0

            let targetWeight =
                match role with
                | TypographyRole.Display
                | TypographyRole.PageTitle
                | TypographyRole.Section -> grammarTypo.FontWeight.Bold
                | TypographyRole.Subsection
                | TypographyRole.MinorHeading
                | TypographyRole.Eyebrow -> grammarTypo.FontWeight.Semibold
                | TypographyRole.Control
                | TypographyRole.Data -> grammarTypo.FontWeight.Medium
                | TypographyRole.Lede
                | TypographyRole.Body
                | TypographyRole.Caption
                | TypographyRole.Code -> grammarTypo.FontWeight.Regular

            let resolvedWeight = resolveWeightForMetrics metrics targetWeight

            let baseTracking =
                match role with
                | TypographyRole.Display -> -0.020
                | TypographyRole.PageTitle -> -0.015
                | TypographyRole.Section -> -0.010
                | TypographyRole.Eyebrow -> 0.060
                | _ -> 0.0

            let tracking =
                Math.Round((clamp -0.06 0.14 (baseTracking + trBias)) * 10000.0) / 10000.0

            let opszOpt =
                metrics.OpticalSizeRange
                |> Option.map (fun (lo, hi) ->
                    let pt = clamp lo hi (sizeRem * 16.0)
                    Math.Round(pt * 10.0) / 10.0)

            let variantNumeric, featureSettings =
                match role with
                | TypographyRole.Data -> Some "tabular-nums", Some "\"tnum\" 1"
                | TypographyRole.Code ->
                    let feats =
                        if metrics.FamilyId = "ibm-plex-mono" then
                            "\"tnum\" 1, \"zero\" 1"
                        else
                            "\"tnum\" 1"

                    Some "tabular-nums", Some feats
                | _ -> None, None

            { Role = role
              FontStack = stack
              FontFamilyId = metrics.FamilyId
              FontSizeRem = sizeRem
              FontSizeCss = fmtRem sizeRem
              LineHeight = lineHeight
              FontWeight = resolvedWeight
              TrackingEm = tracking
              TrackingCss = fmtEm tracking
              OpticalSizePt = opszOpt
              FontVariantNumeric = variantNumeric
              FontFeatureSettings = featureSettings }

        let roles = TypographyRole.all |> List.map buildRole

        let findRoleCss (role: TypographyRole) =
            roles |> List.find (fun r -> r.Role = role)

        let controlRole = findRoleCss TypographyRole.Control

        let controlHeights =
            deriveControlHeights sansMetrics controlRole.FontSizeRem density borderWeightPx

        let derivedScale: FontScale =
            { Xs = (findRoleCss TypographyRole.Caption).FontSizeCss
              Sm = controlRole.FontSizeCss
              Base = (findRoleCss TypographyRole.Body).FontSizeCss
              Lg = (findRoleCss TypographyRole.Lede).FontSizeCss
              Xl = (findRoleCss TypographyRole.Subsection).FontSizeCss
              XXl = (findRoleCss TypographyRole.Section).FontSizeCss
              XXXl = (findRoleCss TypographyRole.PageTitle).FontSizeCss }

        let derivedWeights: FontWeight =
            { Regular = resolveWeightForMetrics sansMetrics grammarTypo.FontWeight.Regular
              Medium = resolveWeightForMetrics sansMetrics grammarTypo.FontWeight.Medium
              Semibold = resolveWeightForMetrics sansMetrics grammarTypo.FontWeight.Semibold
              Bold = resolveWeightForMetrics sansMetrics grammarTypo.FontWeight.Bold }

        let round3 x = Math.Round(x * 1000.0) / 1000.0

        let derivedLineHeight: LineHeight =
            { Tight = round3 (clamp 1.05 1.80 (grammarTypo.LineHeight.Tight + lhBias * 0.5))
              Normal = round3 (clamp 1.15 2.00 (grammarTypo.LineHeight.Normal + lhBias))
              Relaxed = round3 (clamp 1.30 2.25 (grammarTypo.LineHeight.Relaxed + lhBias)) }

        { DisplayStack = displayStack
          ReadingStack = readingStack
          SansStack = sansStack
          MonoStack = monoStack
          DisplayMetrics = displayMetrics
          ReadingMetrics = readingMetrics
          SansMetrics = sansMetrics
          MonoMetrics = monoMetrics
          BaseSizePx = baseSizePx
          ScaleRatio = scaleRatio
          LineHeightBias = lhBias
          TrackingBiasEm = trBias
          FontScale = derivedScale
          FontWeight = derivedWeights
          LineHeight = derivedLineHeight
          ControlHeight = controlHeights
          Roles = roles }

    /// Look up the resolved style for `role`.
    let roleStyle (role: TypographyRole) (typo: ResolvedTypography) : ResolvedRoleStyle =
        typo.Roles |> List.find (fun r -> r.Role = role)

    /// Project the 3 control-height `--fuaran-control-height-{sm,md,lg}` CSS variable pairs.
    let controlHeightCssVariables (typo: ResolvedTypography) : (string * string) list =
        [ "--fuaran-control-height-sm", typo.ControlHeight.Sm
          "--fuaran-control-height-md", typo.ControlHeight.Md
          "--fuaran-control-height-lg", typo.ControlHeight.Lg ]

    /// Canonical `JVal` encoding of `ResolvedTypography`.
    let resolvedToJson (typo: ResolvedTypography) : JVal =
        let encRole (r: ResolvedRoleStyle) =
            JObj(
                [ r.FontFeatureSettings |> Option.map (fun fs -> "fontFeatureSettings", JStr fs)
                  Some("fontFamilyId", JStr r.FontFamilyId)
                  Some("fontSizeCss", JStr r.FontSizeCss)
                  Some("fontSizeRem", JFloat r.FontSizeRem)
                  Some("fontStack", JStr r.FontStack)
                  r.FontVariantNumeric |> Option.map (fun vn -> "fontVariantNumeric", JStr vn)
                  Some("fontWeight", JInt r.FontWeight)
                  Some("lineHeight", JFloat r.LineHeight)
                  r.OpticalSizePt |> Option.map (fun pt -> "opticalSizePt", JFloat pt)
                  Some("role", JStr(TypographyRole.toString r.Role))
                  Some("trackingCss", JStr r.TrackingCss)
                  Some("trackingEm", JFloat r.TrackingEm) ]
                |> List.choose id
            )

        JObj
            [ "baseSizePx", JFloat typo.BaseSizePx
              "controlHeight",
              JObj
                  [ "lg", JStr typo.ControlHeight.Lg
                    "lgRem", JFloat typo.ControlHeight.LgRem
                    "md", JStr typo.ControlHeight.Md
                    "mdRem", JFloat typo.ControlHeight.MdRem
                    "sm", JStr typo.ControlHeight.Sm
                    "smRem", JFloat typo.ControlHeight.SmRem ]
              "displayFamilyId", JStr typo.DisplayMetrics.FamilyId
              "displayStack", JStr typo.DisplayStack
              "fontScale", encodeFontScale typo.FontScale
              "fontWeight", encodeFontWeight typo.FontWeight
              "lineHeight", encodeLineHeight typo.LineHeight
              "lineHeightBias", JFloat typo.LineHeightBias
              "monoFamilyId", JStr typo.MonoMetrics.FamilyId
              "monoStack", JStr typo.MonoStack
              "readingFamilyId", JStr typo.ReadingMetrics.FamilyId
              "readingStack", JStr typo.ReadingStack
              "roles", JArr(typo.Roles |> List.map encRole)
              "sansFamilyId", JStr typo.SansMetrics.FamilyId
              "sansStack", JStr typo.SansStack
              "scaleRatio", JFloat typo.ScaleRatio
              "trackingBiasEm", JFloat typo.TrackingBiasEm ]

    /// Decode `ResolvedTypography` from a parsed `JVal` AST.
    let resolvedOfJson (path: string) (v: JVal) : Result<ResolvedTypography, CodecError> =
        let decodeRole p j =
            codecResult {
                let! rf = asObj p j

                let! role =
                    reqField p "role" rf (fun rp rj ->
                        asStr rp rj
                        |> Result.bind (fun s ->
                            match TypographyRole.tryParse s with
                            | Some r -> Ok r
                            | None -> fail CodecErrorCode.UnknownToken rp (sprintf "Unknown TypographyRole '%s'." s)))

                let! famId = reqField p "fontFamilyId" rf asNonEmptyStr
                let! stack = reqField p "fontStack" rf asNonEmptyStr
                let! sizeRem = reqField p "fontSizeRem" rf asFloatVal
                let! sizeCss = reqField p "fontSizeCss" rf asNonEmptyStr
                let! lh = reqField p "lineHeight" rf asFloatVal
                let! fw = reqField p "fontWeight" rf asIntVal
                let! trEm = reqField p "trackingEm" rf asFloatVal
                let! trCss = reqField p "trackingCss" rf asNonEmptyStr
                let! opsz = optField p "opticalSizePt" rf asFloatVal
                let! fvn = optField p "fontVariantNumeric" rf asNonEmptyStr
                let! ffs = optField p "fontFeatureSettings" rf asNonEmptyStr

                return
                    { Role = role
                      FontStack = stack
                      FontFamilyId = famId
                      FontSizeRem = sizeRem
                      FontSizeCss = sizeCss
                      LineHeight = lh
                      FontWeight = fw
                      TrackingEm = trEm
                      TrackingCss = trCss
                      OpticalSizePt = opsz
                      FontVariantNumeric = fvn
                      FontFeatureSettings = ffs }
            }

        codecResult {
            let! f = asObj path v
            let! dispStack = reqField path "displayStack" f asNonEmptyStr
            let! readStack = dfltField path "readingStack" dispStack f asNonEmptyStr
            let! sansStack = reqField path "sansStack" f asNonEmptyStr
            let! monoStack = reqField path "monoStack" f asNonEmptyStr
            let! dispId = dfltField path "displayFamilyId" dispStack f asNonEmptyStr
            let! readId = dfltField path "readingFamilyId" readStack f asNonEmptyStr
            let! sansId = dfltField path "sansFamilyId" sansStack f asNonEmptyStr
            let! monoId = dfltField path "monoFamilyId" monoStack f asNonEmptyStr
            let! basePx = dfltField path "baseSizePx" 14.0 f asFloatVal
            let! ratio = dfltField path "scaleRatio" 1.20 f asFloatVal
            let! lhBias = dfltField path "lineHeightBias" 0.0 f asFloatVal
            let! trBias = dfltField path "trackingBiasEm" 0.0 f asFloatVal
            let! fScale = reqField path "fontScale" f decodeFontScale
            let! fWeight = reqField path "fontWeight" f decodeFontWeight
            let! lh = reqField path "lineHeight" f decodeLineHeight

            let! ch =
                reqField path "controlHeight" f (fun cp cj ->
                    codecResult {
                        let! cf = asObj cp cj
                        let! sm = reqField cp "sm" cf asNonEmptyStr
                        let! md = reqField cp "md" cf asNonEmptyStr
                        let! lg = reqField cp "lg" cf asNonEmptyStr
                        let! smR = dfltField cp "smRem" 1.75 cf asFloatVal
                        let! mdR = dfltField cp "mdRem" 2.25 cf asFloatVal
                        let! lgR = dfltField cp "lgRem" 2.75 cf asFloatVal

                        return
                            { Sm = sm
                              Md = md
                              Lg = lg
                              SmRem = smR
                              MdRem = mdR
                              LgRem = lgR }
                    })

            let! roles = dfltField path "roles" [] f (fun rp rj -> decodeList rp decodeRole rj)

            let decodeFamilyMetrics (cat: FontCategory) (famId: string) (stack: string) : FontMetrics =
                let m, _ =
                    match FontCatalogue.tryFind famId with
                    | Some curated -> curated, curated.CssStack
                    | None -> resolveMetrics cat stack

                let m = if famId <> "" then { m with FamilyId = famId } else m

                if m.CssStack = stack then
                    m
                else
                    { m with CssStack = stack }

            let dispMetrics = decodeFamilyMetrics FontCategory.Serif dispId dispStack
            let readMetrics = decodeFamilyMetrics FontCategory.Serif readId readStack
            let sansMetrics = decodeFamilyMetrics FontCategory.Sans sansId sansStack
            let monoMetrics = decodeFamilyMetrics FontCategory.Mono monoId monoStack

            return
                { DisplayStack = dispStack
                  ReadingStack = readStack
                  SansStack = sansStack
                  MonoStack = monoStack
                  DisplayMetrics = dispMetrics
                  ReadingMetrics = readMetrics
                  SansMetrics = sansMetrics
                  MonoMetrics = monoMetrics
                  BaseSizePx = basePx
                  ScaleRatio = ratio
                  LineHeightBias = lhBias
                  TrackingBiasEm = trBias
                  FontScale = fScale
                  FontWeight = fWeight
                  LineHeight = lh
                  ControlHeight = ch
                  Roles = roles }
        }
