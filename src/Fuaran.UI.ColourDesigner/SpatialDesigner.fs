namespace Fuaran.UI.ColourDesigner

#nowarn "3261"

open System
open Fuaran.Core
open Fuaran.UI.Types

/// The 8 live container-auto CSS custom-property values for `Section` and `Aside` elements at `Appearance = Auto`,
/// allowing all five separation strategies to restyle live without mutating `Node` trees or DOM classes.
type SectionAutoTokens =
    { SectionAutoBg: string
      SectionAutoBorderWidth: string
      SectionAutoBorderColor: string
      SectionAutoRuleTop: string
      SectionAutoShadow: string
      SectionAutoRadius: string
      SectionAutoPadding: string
      AsideAutoRuleStart: string }

/// Authoring-side spatial and separation inputs carried on `ChromaticBrief` and `ThemeSpecification`.
type SpatialBrief =
    { Separation: SeparationStrategy option
      SecondarySeparationMix: SeparationStrategy option
      CornerRadiusPx: float option
      BorderWeightPx: float option
      ReadingMeasureRem: float option }

/// Complete Fable-portable output of `SpatialDesigner.derive`.
type ResolvedSpatial =
    { Density: DensityProfile
      Separation: SeparationStrategy
      SecondarySeparationMix: SeparationStrategy option
      CornerRadiusPx: float
      BorderWeightPx: float
      ReadingMeasureRem: float
      Measure: string
      Gutter: string
      Spacing: Spacing
      Radius: Radius
      BorderWidth: string
      ButtonSize: ButtonSize
      LightSectionAuto: SectionAutoTokens
      DarkSectionAuto: SectionAutoTokens
      BoxSurfaceRules: BoxSurfaceRule list
      AppearanceRules: AutoAppearanceRule list }

/// Functions and `WIRE_FORMAT §21.1`-bounded JSON codec for `SpatialBrief`.
module SpatialBrief =

    open JsonCodec

    /// Empty `SpatialBrief` delegating every spatial axis to the active `DesignLanguageSpec`.
    let empty: SpatialBrief =
        { Separation = None
          SecondarySeparationMix = None
          CornerRadiusPx = None
          BorderWeightPx = None
          ReadingMeasureRem = None }

    /// Build the canonical `JVal` AST for a `SpatialBrief`.
    let toJson (b: SpatialBrief) : JVal =
        JObj(
            [ b.BorderWeightPx |> Option.map (fun v -> "borderWeightPx", JFloat v)
              b.CornerRadiusPx |> Option.map (fun v -> "cornerRadiusPx", JFloat v)
              b.ReadingMeasureRem |> Option.map (fun v -> "readingMeasureRem", JFloat v)
              b.SecondarySeparationMix
              |> Option.map (fun s -> "secondarySeparationMix", JStr(SeparationStrategy.toString s))
              b.Separation
              |> Option.map (fun s -> "separation", JStr(SeparationStrategy.toString s)) ]
            |> List.choose id
        )

    /// Decode a `SpatialBrief` from a parsed `JVal` object.
    let decode (path: string) (v: JVal) : Result<SpatialBrief, CodecError> =
        let decodeSep p j =
            asStr p j
            |> Result.bind (fun s ->
                match SeparationStrategy.tryParse s with
                | Some sep -> Ok sep
                | None -> fail CodecErrorCode.UnknownToken p (sprintf "Unknown SeparationStrategy '%s'." s))

        codecResult {
            let! f = asObj path v
            let! sep = optField path "separation" f decodeSep
            let! mix = optField path "secondarySeparationMix" f decodeSep
            let! radius = optField path "cornerRadiusPx" f asFloatVal
            let! border = optField path "borderWeightPx" f asFloatVal
            let! measure = optField path "readingMeasureRem" f asFloatVal

            match radius with
            | Some r when r < 0.0 || r > 16.0 ->
                return!
                    fail CodecErrorCode.OutOfRange (path + ".cornerRadiusPx") "cornerRadiusPx must lie in [0.0, 16.0]."
            | _ ->
                match border with
                | Some bw when bw < 0.5 || bw > 4.0 ->
                    return!
                        fail
                            CodecErrorCode.OutOfRange
                            (path + ".borderWeightPx")
                            "borderWeightPx must lie in [0.5, 4.0]."
                | _ ->
                    match measure with
                    | Some m when m < 42.0 || m > 68.0 ->
                        return!
                            fail
                                CodecErrorCode.OutOfRange
                                (path + ".readingMeasureRem")
                                "readingMeasureRem must lie in [42.0, 68.0]."
                    | _ ->
                        return
                            { Separation = sep
                              SecondarySeparationMix = mix
                              CornerRadiusPx = radius
                              BorderWeightPx = border
                              ReadingMeasureRem = measure }
        }

/// Fable-portable spatial system generator deriving spacing, measure/gutter, radii,
/// `DesignLanguageSpec` `Auto` tables, and the 8 live `--fuaran-section-auto-*` / `--fuaran-aside-auto-rule-start` vars.
module SpatialDesigner =

    open JsonCodec

    let private clamp (lo: float) (hi: float) (v: float) : float = max lo (min hi v)

    let private parsePxOrDefault (fallback: float) (s: string) : float =
        if isNull s then
            fallback
        else
            let trimmed = s.Trim().ToLowerInvariant()

            if trimmed.EndsWith "px" then
                let numPart = trimmed.Substring(0, trimmed.Length - 2).Trim()

                match Json.parse numPart with
                | Ok j -> JVal.asFloat j |> Option.defaultValue fallback
                | Error _ -> fallback
            else
                fallback

    let private fmtPx (x: float) : string = formatDecimal x + "px"

    let private fmtRem (x: float) : string = formatDecimal x + "rem"

    /// Derive a monotonic `Radius` scale (`sm`, `md`, `lg`, `full`) from a clamped `cornerRadiusPx` in `[0.0 .. 16.0]`.
    let deriveRadius (cornerRadiusPx: float) : Radius =
        let r = clamp 0.0 16.0 cornerRadiusPx

        if r <= 0.0 then
            { Sm = "0px"
              Md = "0px"
              Lg = "0px"
              Full = "9999px" }
        else
            let sm = max 1.0 (Math.Round(r * 0.67))
            let md = max sm (Math.Round r)
            let lg = max md (min 24.0 (Math.Round(r * 1.5)))

            { Sm = fmtPx sm
              Md = fmtPx md
              Lg = fmtPx lg
              Full = "9999px" }

    /// Derive the 8 `--fuaran-section-auto-*` and `--fuaran-aside-auto-rule-start` CSS custom-property values
    /// for one `(primary, secondaryMix)` separation strategy against the resolved `Region` surface background
    /// and elevation shadow string.
    let deriveSectionAutoTokens
        (primary: SeparationStrategy)
        (secondaryMix: SeparationStrategy option)
        (regionBgHex: string)
        (elevationShadow: string)
        (borderWeightPx: float)
        : SectionAutoTokens =
        let hasStrategy (target: SeparationStrategy) =
            primary = target || secondaryMix = Some target

        let usesTonalFill =
            hasStrategy SeparationStrategy.TonalSurfaces
            || hasStrategy SeparationStrategy.Elevation

        let usesBorders = hasStrategy SeparationStrategy.Borders
        let usesRules = hasStrategy SeparationStrategy.Rules
        let usesElevation = hasStrategy SeparationStrategy.Elevation

        let bg = if usesTonalFill then regionBgHex else "transparent"

        let borderWidth = if usesBorders then "var(--fuaran-border-width)" else "0px"

        let borderColor =
            if usesBorders then
                "var(--fuaran-surface-control-border)"
            else
                "transparent"

        let ruleWeight = fmtPx (clamp 1.0 2.0 (Math.Round borderWeightPx))

        let ruleTop =
            if usesRules then
                sprintf "%s solid var(--fuaran-surface-rule)" ruleWeight
            else
                "0px solid transparent"

        let shadow = if usesElevation then elevationShadow else "none"

        let radius =
            if usesTonalFill then "var(--fuaran-radius-md)"
            elif usesBorders then "var(--fuaran-radius-sm)"
            else "0px"

        let padding =
            if usesTonalFill || usesBorders then
                "var(--fuaran-space-lg)"
            elif usesRules then
                "var(--fuaran-space-lg) 0 0"
            else
                "0px"

        let asideRule =
            if usesBorders then
                sprintf "%s solid var(--fuaran-surface-control-border)" ruleWeight
            elif usesRules then
                sprintf "%s solid var(--fuaran-surface-rule)" ruleWeight
            else
                "0px solid transparent"

        { SectionAutoBg = bg
          SectionAutoBorderWidth = borderWidth
          SectionAutoBorderColor = borderColor
          SectionAutoRuleTop = ruleTop
          SectionAutoShadow = shadow
          SectionAutoRadius = radius
          SectionAutoPadding = padding
          AsideAutoRuleStart = asideRule }

    /// Derive separation-aligned `DesignLanguageSpec` `Auto` lowering tables (`BoxSurfaceRule list` and
    /// `AutoAppearanceRule list`), updating `Section` and `Aside` rules while preserving non-container rules.
    let deriveAutoTables
        (primary: SeparationStrategy)
        (secondaryMix: SeparationStrategy option)
        (baseBoxRules: BoxSurfaceRule list)
        (baseAppRules: AutoAppearanceRule list)
        : BoxSurfaceRule list * AutoAppearanceRule list =
        let hasStrategy (target: SeparationStrategy) =
            primary = target || secondaryMix = Some target

        let usesTonalFill =
            hasStrategy SeparationStrategy.TonalSurfaces
            || hasStrategy SeparationStrategy.Elevation

        let usesBorders = hasStrategy SeparationStrategy.Borders

        let sectionSurface =
            if usesTonalFill then
                ConcreteSurface.Region
            else
                ConcreteSurface.Canvas

        let asideSurface =
            if usesTonalFill then
                ConcreteSurface.Region
            else
                ConcreteSurface.Canvas

        let sectionAppearance =
            if usesBorders then ConcreteAppearance.Outline
            elif usesTonalFill then ConcreteAppearance.Subtle
            else ConcreteAppearance.Plain

        let filteredBoxRules =
            baseBoxRules
            |> List.filter (fun r -> r.BoxRole <> DesignerBoxRole.Section && r.BoxRole <> DesignerBoxRole.Aside)

        let nextBoxRules =
            [ { BoxRole = DesignerBoxRole.Section
                Surface = sectionSurface }
              { BoxRole = DesignerBoxRole.Aside
                Surface = asideSurface } ]
            @ filteredBoxRules

        let isSectionOrAsideRule (r: AutoAppearanceRule) =
            r.NodeKind = Some "box"
            && (r.BoxRole = Some DesignerBoxRole.Section
                || r.BoxRole = Some DesignerBoxRole.Aside)

        let filteredAppRules = baseAppRules |> List.filter (not << isSectionOrAsideRule)

        let nextAppRules =
            filteredAppRules
            @ [ { NodeKind = Some "box"
                  BoxRole = Some DesignerBoxRole.Section
                  Tone = None
                  Surface = None
                  Appearance = sectionAppearance }
                { NodeKind = Some "box"
                  BoxRole = Some DesignerBoxRole.Aside
                  Tone = None
                  Surface = None
                  Appearance = ConcreteAppearance.Plain } ]

        nextBoxRules, nextAppRules

    /// Deterministically derive `ResolvedSpatial` from `grammarGeom`, `density`, `brief`, resolved `Region`
    /// backgrounds, and baseline `Auto` tables.
    let derive
        (grammarGeom: GeometryGrammarSpec)
        (density: DensityProfile)
        (brief: SpatialBrief)
        (lightRegionBgHex: string)
        (darkRegionBgHex: string)
        (baseBoxRules: BoxSurfaceRule list)
        (baseAppRules: AutoAppearanceRule list)
        : ResolvedSpatial =
        let separation =
            brief.Separation |> Option.defaultValue grammarGeom.DefaultSeparation

        let secondaryMix =
            match brief.Separation, brief.SecondarySeparationMix with
            | Some _, m -> m
            | None, Some m -> Some m
            | None, None -> grammarGeom.SecondarySeparationMix

        let spacing, buttonSize, gutterRaw =
            match density with
            | DensityProfile.Compact ->
                grammarGeom.SpacingCompact, grammarGeom.ButtonSizeCompact, grammarGeom.GutterCompact
            | DensityProfile.Standard ->
                grammarGeom.SpacingStandard, grammarGeom.ButtonSizeStandard, grammarGeom.GutterStandard
            | DensityProfile.Spacious ->
                grammarGeom.SpacingSpacious, grammarGeom.ButtonSizeSpacious, grammarGeom.GutterSpacious

        let gutter =
            if isNull gutterRaw || gutterRaw.Trim() = "" then
                "clamp(1rem, 3vw, 2rem)"
            else
                gutterRaw.Trim()

        let radius, cornerPx =
            match brief.CornerRadiusPx with
            | Some px ->
                let c = clamp 0.0 16.0 px
                deriveRadius c, c
            | None -> grammarGeom.Radius, parsePxOrDefault 4.0 grammarGeom.Radius.Md

        let borderWidth, borderPx =
            match brief.BorderWeightPx with
            | Some bw ->
                let c = clamp 0.5 4.0 bw
                fmtPx c, c
            | None -> grammarGeom.BorderWidth, parsePxOrDefault 1.0 grammarGeom.BorderWidth

        let measureRem =
            brief.ReadingMeasureRem
            |> Option.defaultValue grammarGeom.ReadingMeasureRem
            |> clamp 42.0 68.0

        let measure = fmtRem measureRem

        let lightShadow =
            sprintf "var(--fuaran-shadow-sm, %s)" grammarGeom.ElevationShadowSm

        let darkShadow = "var(--fuaran-shadow-sm, 0 1px 3px rgba(0, 0, 0, 0.35))"

        let lightSection =
            deriveSectionAutoTokens separation secondaryMix lightRegionBgHex lightShadow borderPx

        let darkSection =
            deriveSectionAutoTokens separation secondaryMix darkRegionBgHex darkShadow borderPx

        let boxRules, appRules =
            if brief.Separation.IsSome || brief.SecondarySeparationMix.IsSome then
                deriveAutoTables separation secondaryMix baseBoxRules baseAppRules
            else
                baseBoxRules, baseAppRules

        { Density = density
          Separation = separation
          SecondarySeparationMix = secondaryMix
          CornerRadiusPx = cornerPx
          BorderWeightPx = borderPx
          ReadingMeasureRem = measureRem
          Measure = measure
          Gutter = gutter
          Spacing = spacing
          Radius = radius
          BorderWidth = borderWidth
          ButtonSize = buttonSize
          LightSectionAuto = lightSection
          DarkSectionAuto = darkSection
          BoxSurfaceRules = boxRules
          AppearanceRules = appRules }

    /// Project the 10 spatial + live separation CSS custom-property pairs (`--fuaran-measure`, `--fuaran-gutter`,
    /// `--fuaran-section-auto-*` [7], and `--fuaran-aside-auto-rule-start`) for `mode`.
    let spatialCssVariables (mode: ThemeMode) (spatial: ResolvedSpatial) : (string * string) list =
        let sec =
            match mode with
            | ThemeMode.Light -> spatial.LightSectionAuto
            | ThemeMode.Dark -> spatial.DarkSectionAuto

        [ "--fuaran-measure", spatial.Measure
          "--fuaran-gutter", spatial.Gutter
          "--fuaran-section-auto-bg", sec.SectionAutoBg
          "--fuaran-section-auto-border-width", sec.SectionAutoBorderWidth
          "--fuaran-section-auto-border-color", sec.SectionAutoBorderColor
          "--fuaran-section-auto-rule-top", sec.SectionAutoRuleTop
          "--fuaran-section-auto-shadow", sec.SectionAutoShadow
          "--fuaran-section-auto-radius", sec.SectionAutoRadius
          "--fuaran-section-auto-padding", sec.SectionAutoPadding
          "--fuaran-aside-auto-rule-start", sec.AsideAutoRuleStart ]

    /// Canonical `JVal` encoding of `SectionAutoTokens`.
    let sectionAutoToJson (s: SectionAutoTokens) : JVal =
        JObj
            [ "asideAutoRuleStart", JStr s.AsideAutoRuleStart
              "sectionAutoBg", JStr s.SectionAutoBg
              "sectionAutoBorderColor", JStr s.SectionAutoBorderColor
              "sectionAutoBorderWidth", JStr s.SectionAutoBorderWidth
              "sectionAutoPadding", JStr s.SectionAutoPadding
              "sectionAutoRadius", JStr s.SectionAutoRadius
              "sectionAutoRuleTop", JStr s.SectionAutoRuleTop
              "sectionAutoShadow", JStr s.SectionAutoShadow ]

    /// Decode `SectionAutoTokens` from a parsed `JVal` AST.
    let sectionAutoOfJson (path: string) (v: JVal) : Result<SectionAutoTokens, CodecError> =
        codecResult {
            let! f = asObj path v
            let! bg = reqField path "sectionAutoBg" f asNonEmptyStr
            let! bw = reqField path "sectionAutoBorderWidth" f asNonEmptyStr
            let! bc = reqField path "sectionAutoBorderColor" f asNonEmptyStr
            let! rt = reqField path "sectionAutoRuleTop" f asNonEmptyStr
            let! sh = reqField path "sectionAutoShadow" f asNonEmptyStr
            let! rad = reqField path "sectionAutoRadius" f asNonEmptyStr
            let! pad = reqField path "sectionAutoPadding" f asNonEmptyStr
            let! aside = reqField path "asideAutoRuleStart" f asNonEmptyStr

            return
                { SectionAutoBg = bg
                  SectionAutoBorderWidth = bw
                  SectionAutoBorderColor = bc
                  SectionAutoRuleTop = rt
                  SectionAutoShadow = sh
                  SectionAutoRadius = rad
                  SectionAutoPadding = pad
                  AsideAutoRuleStart = aside }
        }

    /// Canonical `JVal` encoding of `ResolvedSpatial`.
    let resolvedToJson (sp: ResolvedSpatial) : JVal =
        JObj(
            [ Some("appearanceRules", JArr(sp.AppearanceRules |> List.map DesignLanguageSpec.encodeAutoAppearanceRule))
              Some("borderWeightPx", JFloat sp.BorderWeightPx)
              Some("borderWidth", JStr sp.BorderWidth)
              Some("boxSurfaceRules", JArr(sp.BoxSurfaceRules |> List.map DesignLanguageSpec.encodeBoxSurfaceRule))
              Some("buttonSize", encodeButtonSize sp.ButtonSize)
              Some("cornerRadiusPx", JFloat sp.CornerRadiusPx)
              Some("darkSectionAuto", sectionAutoToJson sp.DarkSectionAuto)
              Some("density", JStr(DensityProfile.toString sp.Density))
              Some("gutter", JStr sp.Gutter)
              Some("lightSectionAuto", sectionAutoToJson sp.LightSectionAuto)
              Some("measure", JStr sp.Measure)
              Some("radius", encodeRadius sp.Radius)
              Some("readingMeasureRem", JFloat sp.ReadingMeasureRem)
              sp.SecondarySeparationMix
              |> Option.map (fun s -> "secondarySeparationMix", JStr(SeparationStrategy.toString s))
              Some("separation", JStr(SeparationStrategy.toString sp.Separation))
              Some("spacing", encodeSpacing sp.Spacing) ]
            |> List.choose id
        )

    /// Decode `ResolvedSpatial` from a parsed `JVal` AST.
    let resolvedOfJson (path: string) (v: JVal) : Result<ResolvedSpatial, CodecError> =
        let decodeSep p j =
            asStr p j
            |> Result.bind (fun s ->
                match SeparationStrategy.tryParse s with
                | Some sep -> Ok sep
                | None -> fail CodecErrorCode.UnknownToken p (sprintf "Unknown SeparationStrategy '%s'." s))

        codecResult {
            let! f = asObj path v

            let! density =
                dfltField path "density" DensityProfile.Standard f (fun p j ->
                    asStr p j
                    |> Result.bind (fun s ->
                        match DensityProfile.tryParse s with
                        | Some d -> Ok d
                        | None -> fail CodecErrorCode.UnknownToken p (sprintf "Unknown DensityProfile '%s'." s)))

            let! sep = dfltField path "separation" SeparationStrategy.Rules f decodeSep
            let! mix = optField path "secondarySeparationMix" f decodeSep
            let! cornerPx = dfltField path "cornerRadiusPx" 4.0 f asFloatVal
            let! borderPx = dfltField path "borderWeightPx" 1.0 f asFloatVal
            let! measureRem = dfltField path "readingMeasureRem" 56.0 f asFloatVal
            let! measure = dfltField path "measure" (fmtRem measureRem) f asNonEmptyStr
            let! gutter = dfltField path "gutter" "clamp(1rem, 3vw, 2rem)" f asNonEmptyStr
            let! spacing = reqField path "spacing" f decodeSpacing
            let! radius = reqField path "radius" f decodeRadius
            let! bw = dfltField path "borderWidth" (fmtPx borderPx) f asNonEmptyStr
            let! bs = reqField path "buttonSize" f decodeButtonSize
            let! lightSec = reqField path "lightSectionAuto" f sectionAutoOfJson
            let! darkSec = reqField path "darkSectionAuto" f sectionAutoOfJson

            let! boxRules =
                dfltField path "boxSurfaceRules" [] f (fun p j ->
                    decodeList p DesignLanguageSpec.decodeBoxSurfaceRule j)

            let! appRules =
                dfltField path "appearanceRules" [] f (fun p j ->
                    decodeList p DesignLanguageSpec.decodeAutoAppearanceRule j)

            return
                { Density = density
                  Separation = sep
                  SecondarySeparationMix = mix
                  CornerRadiusPx = cornerPx
                  BorderWeightPx = borderPx
                  ReadingMeasureRem = measureRem
                  Measure = measure
                  Gutter = gutter
                  Spacing = spacing
                  Radius = radius
                  BorderWidth = bw
                  ButtonSize = bs
                  LightSectionAuto = lightSec
                  DarkSectionAuto = darkSec
                  BoxSurfaceRules = boxRules
                  AppearanceRules = appRules }
        }
