namespace Fuaran.UI.ColourDesigner

#nowarn "3261"

open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.ThemeManifest

/// Pure-data `ScientificModernism` public design language (`Id = "scientific-modernism"`, Apache-2.0)
/// and six solver-certified curated `DesignRecipe` presets sharing one compiler pipeline.
module ScientificModernism =

    /// Canonical identifier of the `ScientificModernism` house design language.
    [<Literal>]
    let Id = "scientific-modernism"

    /// Canonical version of the `ScientificModernism` design language specification.
    [<Literal>]
    let Version = "1.0.0"

    /// Default curated preset identifier (`mineral-and-copper`).
    [<Literal>]
    let DefaultPresetId = "mineral-and-copper"

    /// Descriptor binding a curated public preset id, display label, architectural summary, and `DesignRecipe`.
    type PresetDescriptor =
        { Id: string
          Name: string
          Summary: string
          Recipe: DesignRecipe }

    let private oklchOfHex (fallback: Oklch) (hex: string) : Oklch =
        Oklch.tryFromHex hex |> Option.defaultValue fallback

    let private lightEnvelope
        (prefHex: string)
        (lMin: float)
        (lMax: float)
        (cMax: float)
        (subtleDeltaL: float)
        : SurfaceEnvelopeSpec =
        { Polarity = SurfacePolarity.LightSurface
          PreferredSurface = oklchOfHex { L = 0.985; C = 0.008; H = 95.0 } prefHex
          UsesIdentityHue = false
          SurfaceLightness = { Min = lMin; Max = lMax }
          SurfaceChroma = { Min = 0.0; Max = cMax }
          PrimaryInkLightness = { Min = 0.10; Max = 0.28 }
          PrimaryInkChroma = { Min = 0.0; Max = 0.025 }
          MinPrimaryInkContrast = 7.0
          SecondaryInkLightness = { Min = 0.35; Max = 0.56 }
          SecondaryInkChroma = { Min = 0.0; Max = 0.025 }
          MinSecondaryInkContrast = 4.5
          MutedInkLightness = { Min = 0.42; Max = 0.58 }
          MutedInkChroma = { Min = 0.0; Max = 0.02 }
          MinMutedInkContrast = 4.5
          ToneFgLightness = { Min = 0.12; Max = 0.58 }
          ToneFgChroma = { Min = 0.005; Max = 0.24 }
          MinToneFgContrast = 4.5
          SolidBgLightness = { Min = 0.34; Max = 0.56 }
          SolidBgChroma = { Min = 0.005; Max = 0.24 }
          MinOnSolidContrast = 4.5
          SubtleTintDeltaL = subtleDeltaL
          SubtleChromaScale = 0.16
          ControlBorderMinContrast = 3.0
          HoverLightnessShift = -0.035
          ActiveLightnessShift = -0.070 }

    let private darkEnvelope
        (prefLch: Oklch)
        (usesIdHue: bool)
        (lMin: float)
        (lMax: float)
        (cMax: float)
        : SurfaceEnvelopeSpec =
        { Polarity = SurfacePolarity.DarkSurface
          PreferredSurface = prefLch
          UsesIdentityHue = usesIdHue
          SurfaceLightness = { Min = lMin; Max = lMax }
          SurfaceChroma = { Min = 0.0; Max = cMax }
          PrimaryInkLightness = { Min = 0.90; Max = 0.99 }
          PrimaryInkChroma = { Min = 0.0; Max = 0.018 }
          MinPrimaryInkContrast = 7.0
          SecondaryInkLightness = { Min = 0.72; Max = 0.88 }
          SecondaryInkChroma = { Min = 0.0; Max = 0.02 }
          MinSecondaryInkContrast = 4.5
          MutedInkLightness = { Min = 0.62; Max = 0.78 }
          MutedInkChroma = { Min = 0.0; Max = 0.018 }
          MinMutedInkContrast = 4.5
          ToneFgLightness = { Min = 0.66; Max = 0.96 }
          ToneFgChroma = { Min = 0.005; Max = 0.22 }
          MinToneFgContrast = 4.5
          SolidBgLightness = { Min = 0.42; Max = 0.64 }
          SolidBgChroma = { Min = 0.005; Max = 0.22 }
          MinOnSolidContrast = 4.5
          SubtleTintDeltaL = 0.065
          SubtleChromaScale = 0.24
          ControlBorderMinContrast = 3.0
          HoverLightnessShift = 0.040
          ActiveLightnessShift = 0.075 }

    let private mkToneSpec (tracksIdentity: bool) (prefOklch: Oklch) (solidHexOpt: string option) : ToneGrammarSpec =
        { PreferredOklch = prefOklch
          TracksIdentityHue = tracksIdentity
          BaselineCanvasSubtleBgHex = None
          BaselineCanvasSubtleBorderHex = None
          BaselineCanvasFgHex = None
          BaselineCanvasOutlineBorderHex = None
          BaselineCanvasSolidBgHex = solidHexOpt
          BaselineCanvasOnSolidHex = Some "#ffffff"
          BaselineHoverSubtleBgHex = None
          BaselineActiveSubtleBgHex = None
          BaselineHoverFgHex = None
          BaselineActiveFgHex = None
          BaselineFocusBorderHex = None
          BaselineHoverBorderHex = None
          BaselineActiveBorderHex = None
          BaselineDisabledBgHex = None
          BaselineDisabledFgHex = None
          BaselineDisabledBorderHex = None }

    /// Pure-data `DesignLanguageSpec` defining `ScientificModernism`.
    let spec: DesignLanguageSpec =
        let refSpec = FuaranReference.spec

        { Id = Id
          Version = Version
          Name = "Scientific Modernism"
          Description =
            "Architectural, typographically disciplined public house design language pairing restrained surfaces with verifiable high-contrast ink and independent secondary accents."
          LightSurfaces =
            { Canvas = lightEnvelope "#faf9f5" 0.95 1.0 0.025 -0.028
              Region = lightEnvelope "#f0f3f1" 0.93 0.99 0.028 -0.028
              Sunken = lightEnvelope "#e7edea" 0.90 0.97 0.030 -0.032
              Chrome = lightEnvelope "#e7edea" 0.91 0.98 0.030 -0.030
              Overlay = lightEnvelope "#faf9f5" 0.96 1.0 0.025 -0.028 }
          DarkSurfaces =
            { Canvas = darkEnvelope { L = 0.16; C = 0.014; H = 216.0 } false 0.11 0.22 0.025
              Region = darkEnvelope { L = 0.20; C = 0.016; H = 216.0 } false 0.15 0.25 0.028
              Sunken = darkEnvelope { L = 0.13; C = 0.012; H = 216.0 } false 0.09 0.18 0.022
              Chrome = darkEnvelope { L = 0.18; C = 0.020; H = 216.0 } true 0.14 0.26 0.045
              Overlay = darkEnvelope { L = 0.22; C = 0.016; H = 216.0 } false 0.17 0.28 0.030 }
          Tones =
            { Default = mkToneSpec false { L = 0.20; C = 0.012; H = 216.0 } None
              Subdued = mkToneSpec false { L = 0.42; C = 0.014; H = 216.0 } None
              Brand = mkToneSpec true { L = 0.14; C = 0.0447; H = 216.0 } (Some "#193e47")
              Success = mkToneSpec false (oklchOfHex { L = 0.49; C = 0.12; H = 160.0 } "#047857") None
              Warning = mkToneSpec false (oklchOfHex { L = 0.56; C = 0.15; H = 60.0 } "#b45309") None
              Critical = mkToneSpec false { L = 0.56; C = 0.22; H = 28.0 } None
              Info = mkToneSpec false (oklchOfHex { L = 0.46; C = 0.16; H = 260.0 } "#1e40af") None }
          BoxSurfaceRules = refSpec.BoxSurfaceRules
          AppearanceRules = refSpec.AppearanceRules
          DefaultAppearance = ConcreteAppearance.Plain
          DefaultAccentOklch = Some { L = 0.52; C = 0.1060; H = 47.8 }
          DefaultChromaticDistribution = ChromaticDistribution.Restrained
          DefaultTonalDepth = 0.5
          Typography =
            { refSpec.Typography with
                DisplayFontFamily = FontCatalogue.ibmPlexSans.CssStack
                ReadingFontFamily = FontCatalogue.ibmPlexSans.CssStack
                SansFontFamily = FontCatalogue.ibmPlexSans.CssStack
                MonoFontFamily = FontCatalogue.ibmPlexMono.CssStack
                BaseSizePx = 15.0
                ScaleRatio = 1.25 }
          Geometry =
            { refSpec.Geometry with
                Radius =
                    { Sm = "2px"
                      Md = "2px"
                      Lg = "4px"
                      Full = "9999px" }
                BorderWidth = "1px"
                DefaultSeparation = SeparationStrategy.Rules
                SecondarySeparationMix = Some SeparationStrategy.TonalSurfaces
                ReadingMeasureRem = 56.0 }
          Charts = refSpec.Charts
          ManifestInvariants =
            [ Invariant.create (InvariantKind.ContrastFloor("body-text", 4.5))
              Invariant.create InvariantKind.ChartSeriesDistinct
              Invariant.createWeighted
                  0.5
                  (InvariantKind.MotionVoice
                      { MaxDurationMs = 180
                        Easing = Some "ease-out" }) ]
          DesignerInvariants =
            [ DesignerInvariant.create (
                  DesignerInvariant.PerceptualSeparation(
                      "tone.brand",
                      "tone.critical",
                      Cvd.DefaultBrandCriticalMinDeltaE,
                      true
                  )
              )
              DesignerInvariant.create (DesignerInvariant.LightnessEnvelope("surface-bg", { Min = 0.94; Max = 1.0 }))
              DesignerInvariant.create (DesignerInvariant.ChromaEnvelope("surface-bg", { Min = 0.0; Max = 0.03 }))
              DesignerInvariant.create (
                  DesignerInvariant.RampValid("sequential", RampKind.Sequential, "chart.ramp.label-ink")
              )
              DesignerInvariant.create (
                  DesignerInvariant.RampValid("diverging", RampKind.Diverging, "chart.ramp.label-ink")
              ) ] }

    /// F# witness alias for `ScientificModernism.spec`.
    let witness: DesignLanguageWitness = spec

    /// Preset 1 (`mineral-and-copper`, default): Petrol (`#193e47`, H=216.0 deg) with Copper (`#b46c46` graphical / `#965432` text), warm paper `#faf9f5`, mineral `#e7edea`, IBM Plex Sans + Mono.
    let mineralAndCopper: DesignRecipe =
        { SchemaVersion = DesignRecipe.SchemaVersion
          DesignLanguageId = Id
          CompilerVersion = DesignRecipe.CurrentCompilerVersion
          PresetId = Some "mineral-and-copper"
          Mode = ThemeMode.Light
          Colour =
            { IdentityHue = 216.0
              IdentityChroma = 0.0447
              AccentHue = Some 47.8
              AccentChroma = Some 0.1060
              NeutralTemperature = NeutralTemperature.Warm
              TonalDepth = 0.50
              ChromaticDistribution = ChromaticDistribution.Restrained
              TextContrastFloor = 4.5
              LockedAnchors =
                Some
                    { ChromaticBrief.emptyLockedAnchors with
                        PaperHex = Some "#faf9f5"
                        SecondarySurfaceHex = Some "#e7edea"
                        AccentGraphicalHex = Some "#b46c46"
                        AccentFgHex = Some "#965432"
                        ToneAnchors =
                            Map.ofList
                                [ ToneVariant.Brand,
                                  { ChromaticBrief.emptyLockedToneAnchor with
                                      SolidBgHex = Some "#193e47" } ] } }
          Typography =
            { DisplayFamily = FontCatalogue.ibmPlexSans.FamilyId
              ReadingFamily = FontCatalogue.ibmPlexSans.FamilyId
              InterfaceFamily = FontCatalogue.ibmPlexSans.FamilyId
              MonoFamily = FontCatalogue.ibmPlexMono.FamilyId
              BaseSizePx = 15.0
              ScaleRatio = 1.25
              LineHeightBias = 0.0
              TrackingBiasEm = 0.0 }
          Spatial =
            { Density = DensityProfile.Standard
              Separation = SeparationStrategy.Rules
              SecondarySeparationMix = Some SeparationStrategy.TonalSurfaces
              CornerRadiusPx = 2.0
              BorderWeightPx = 1.0
              ReadingMeasureRem = 56.0 }
          Overrides = Map.empty }

    /// Preset 2 (`source-loch-and-paper`): Classic Loch (`#1e4754`, H=221.5 deg) & Peat (`#7a5236`), paper `#fcfaf4` / `#efe9dc`, EB Garamond display + IBM Plex Sans/Mono.
    let sourceLochAndPaper: DesignRecipe =
        { SchemaVersion = DesignRecipe.SchemaVersion
          DesignLanguageId = Id
          CompilerVersion = DesignRecipe.CurrentCompilerVersion
          PresetId = Some "source-loch-and-paper"
          Mode = ThemeMode.Light
          Colour =
            { IdentityHue = 221.5
              IdentityChroma = 0.0506
              AccentHue = Some 55.3
              AccentChroma = Some 0.068
              NeutralTemperature = NeutralTemperature.Warm
              TonalDepth = 0.50
              ChromaticDistribution = ChromaticDistribution.Restrained
              TextContrastFloor = 4.5
              LockedAnchors =
                Some
                    { ChromaticBrief.emptyLockedAnchors with
                        PaperHex = Some "#fcfaf4"
                        SecondarySurfaceHex = Some "#efe9dc"
                        AccentFgHex = Some "#7a5236"
                        ToneAnchors =
                            Map.ofList
                                [ ToneVariant.Brand,
                                  { ChromaticBrief.emptyLockedToneAnchor with
                                      SolidBgHex = Some "#1e4754" } ] } }
          Typography =
            { DisplayFamily = FontCatalogue.ebGaramond.FamilyId
              ReadingFamily = FontCatalogue.ibmPlexSans.FamilyId
              InterfaceFamily = FontCatalogue.ibmPlexSans.FamilyId
              MonoFamily = FontCatalogue.ibmPlexMono.FamilyId
              BaseSizePx = 15.0
              ScaleRatio = 1.25
              LineHeightBias = 0.0
              TrackingBiasEm = 0.0 }
          Spatial =
            { Density = DensityProfile.Standard
              Separation = SeparationStrategy.Rules
              SecondarySeparationMix = Some SeparationStrategy.Whitespace
              CornerRadiusPx = 4.0
              BorderWeightPx = 1.0
              ReadingMeasureRem = 56.0 }
          Overrides = Map.empty }

    /// Preset 3 (`deep-water-and-citron`): Deep marine teal (H=212.0 deg) with luminous citron secondary accents on cool mineral surfaces.
    let deepWaterAndCitron: DesignRecipe =
        { SchemaVersion = DesignRecipe.SchemaVersion
          DesignLanguageId = Id
          CompilerVersion = DesignRecipe.CurrentCompilerVersion
          PresetId = Some "deep-water-and-citron"
          Mode = ThemeMode.Light
          Colour =
            { IdentityHue = 212.0
              IdentityChroma = 0.065
              AccentHue = Some 102.0
              AccentChroma = Some 0.170
              NeutralTemperature = NeutralTemperature.Cool
              TonalDepth = 0.55
              ChromaticDistribution = ChromaticDistribution.Balanced
              TextContrastFloor = 4.5
              LockedAnchors = None }
          Typography =
            { DisplayFamily = FontCatalogue.ibmPlexSans.FamilyId
              ReadingFamily = FontCatalogue.ibmPlexSans.FamilyId
              InterfaceFamily = FontCatalogue.ibmPlexSans.FamilyId
              MonoFamily = FontCatalogue.ibmPlexMono.FamilyId
              BaseSizePx = 15.0
              ScaleRatio = 1.25
              LineHeightBias = 0.0
              TrackingBiasEm = 0.0 }
          Spatial =
            { Density = DensityProfile.Standard
              Separation = SeparationStrategy.TonalSurfaces
              SecondarySeparationMix = Some SeparationStrategy.Rules
              CornerRadiusPx = 4.0
              BorderWeightPx = 1.0
              ReadingMeasureRem = 56.0 }
          Overrides = Map.empty }

    /// Preset 4 (`carbon-and-citron`): Neutral graphite chrome (C=0.008) with crisp Borders + Rules and Space Grotesk + IBM Plex Sans/Mono.
    let carbonAndCitron: DesignRecipe =
        { SchemaVersion = DesignRecipe.SchemaVersion
          DesignLanguageId = Id
          CompilerVersion = DesignRecipe.CurrentCompilerVersion
          PresetId = Some "carbon-and-citron"
          Mode = ThemeMode.Light
          Colour =
            { IdentityHue = 215.0
              IdentityChroma = 0.008
              AccentHue = Some 102.0
              AccentChroma = Some 0.180
              NeutralTemperature = NeutralTemperature.Neutral
              TonalDepth = 0.60
              ChromaticDistribution = ChromaticDistribution.Restrained
              TextContrastFloor = 4.5
              LockedAnchors = None }
          Typography =
            { DisplayFamily = FontCatalogue.spaceGrotesk.FamilyId
              ReadingFamily = FontCatalogue.ibmPlexSans.FamilyId
              InterfaceFamily = FontCatalogue.ibmPlexSans.FamilyId
              MonoFamily = FontCatalogue.ibmPlexMono.FamilyId
              BaseSizePx = 14.5
              ScaleRatio = 1.25
              LineHeightBias = 0.0
              TrackingBiasEm = 0.0 }
          Spatial =
            { Density = DensityProfile.Compact
              Separation = SeparationStrategy.Borders
              SecondarySeparationMix = Some SeparationStrategy.Rules
              CornerRadiusPx = 2.0
              BorderWeightPx = 1.0
              ReadingMeasureRem = 54.0 }
          Overrides = Map.empty }

    /// Preset 5 (`oxide-and-slate`): Geological burnt iron-oxide (H=28.0 deg, exercising the 345-35 deg Brand vs Critical CVD guard) + cool slate accent, Source Serif 4 + IBM Plex Sans.
    let oxideAndSlate: DesignRecipe =
        { SchemaVersion = DesignRecipe.SchemaVersion
          DesignLanguageId = Id
          CompilerVersion = DesignRecipe.CurrentCompilerVersion
          PresetId = Some "oxide-and-slate"
          Mode = ThemeMode.Light
          Colour =
            { IdentityHue = 28.0
              IdentityChroma = 0.120
              AccentHue = Some 216.0
              AccentChroma = Some 0.035
              NeutralTemperature = NeutralTemperature.Warm
              TonalDepth = 0.50
              ChromaticDistribution = ChromaticDistribution.Restrained
              TextContrastFloor = 4.5
              LockedAnchors = None }
          Typography =
            { DisplayFamily = FontCatalogue.sourceSerif4.FamilyId
              ReadingFamily = FontCatalogue.sourceSerif4.FamilyId
              InterfaceFamily = FontCatalogue.ibmPlexSans.FamilyId
              MonoFamily = FontCatalogue.ibmPlexMono.FamilyId
              BaseSizePx = 15.5
              ScaleRatio = 1.25
              LineHeightBias = 0.02
              TrackingBiasEm = 0.0 }
          Spatial =
            { Density = DensityProfile.Spacious
              Separation = SeparationStrategy.Whitespace
              SecondarySeparationMix = Some SeparationStrategy.Rules
              CornerRadiusPx = 2.0
              BorderWeightPx = 1.0
              ReadingMeasureRem = 58.0 }
          Overrides = Map.empty }

    /// Preset 6 (`ultramarine`): Swiss modernist ultramarine (H=262.0 deg, C=0.14), Inter + IBM Plex Mono, crisp Rules geometry.
    let ultramarine: DesignRecipe =
        { SchemaVersion = DesignRecipe.SchemaVersion
          DesignLanguageId = Id
          CompilerVersion = DesignRecipe.CurrentCompilerVersion
          PresetId = Some "ultramarine"
          Mode = ThemeMode.Light
          Colour =
            { IdentityHue = 262.0
              IdentityChroma = 0.140
              AccentHue = Some 262.0
              AccentChroma = Some 0.140
              NeutralTemperature = NeutralTemperature.Cool
              TonalDepth = 0.50
              ChromaticDistribution = ChromaticDistribution.Balanced
              TextContrastFloor = 4.5
              LockedAnchors = None }
          Typography =
            { DisplayFamily = FontCatalogue.inter.FamilyId
              ReadingFamily = FontCatalogue.inter.FamilyId
              InterfaceFamily = FontCatalogue.inter.FamilyId
              MonoFamily = FontCatalogue.ibmPlexMono.FamilyId
              BaseSizePx = 14.5
              ScaleRatio = 1.20
              LineHeightBias = 0.0
              TrackingBiasEm = 0.0 }
          Spatial =
            { Density = DensityProfile.Standard
              Separation = SeparationStrategy.Rules
              SecondarySeparationMix = None
              CornerRadiusPx = 0.0
              BorderWeightPx = 1.0
              ReadingMeasureRem = 56.0 }
          Overrides = Map.empty }

    /// Ordered metadata and `DesignRecipe` descriptors for all 6 curated public `ScientificModernism` presets.
    let presetDescriptors: PresetDescriptor list =
        [ { Id = "mineral-and-copper"
            Name = "Mineral & Copper"
            Summary =
              "Petrol #193e47, copper #b46c46/#965432, warm paper #faf9f5, mineral #e7edea, IBM Plex Sans + Mono."
            Recipe = mineralAndCopper }
          { Id = "source-loch-and-paper"
            Name = "Source (Loch & Paper)"
            Summary = "Loch #1e4754, peat #7a5236, paper #fcfaf4/#efe9dc, EB Garamond display + IBM Plex Sans/Mono."
            Recipe = sourceLochAndPaper }
          { Id = "deep-water-and-citron"
            Name = "Deep Water & Citron"
            Summary = "Deep marine teal H=212 deg paired with citron accents on cool mineral surfaces."
            Recipe = deepWaterAndCitron }
          { Id = "carbon-and-citron"
            Name = "Carbon & Citron"
            Summary = "Neutral graphite chrome with crisp bordered rules, citron accents, Space Grotesk + IBM Plex."
            Recipe = carbonAndCitron }
          { Id = "oxide-and-slate"
            Name = "Oxide & Slate"
            Summary = "Burnt iron-oxide H=28 deg exercising the Brand/Critical CVD guard + cool slate, Source Serif 4."
            Recipe = oxideAndSlate }
          { Id = "ultramarine"
            Name = "Ultramarine"
            Summary = "Swiss modernist ultramarine H=262 deg, crisp ruled geometry, Inter + IBM Plex Mono."
            Recipe = ultramarine } ]

    /// All 6 curated public `DesignRecipe` presets in canonical order.
    let presets: DesignRecipe list = presetDescriptors |> List.map _.Recipe

    /// All 6 curated preset ids in canonical order.
    let presetIds: string list = presetDescriptors |> List.map _.Id

    /// Default curated `DesignRecipe` (`mineral-and-copper`).
    let defaultPreset: DesignRecipe = mineralAndCopper

    /// Default `ChromaticBrief` lowered from `mineralAndCopper`.
    let defaultBrief: ChromaticBrief = DesignRecipe.toChromaticBrief mineralAndCopper

    /// Built-in public `DesignLanguageSpec` grammars (`scientific-modernism`, `fuaran-reference`).
    let knownLanguages: DesignLanguageSpec list = [ spec; FuaranReference.spec ]

    /// Look up one of the built-in public `DesignLanguageSpec` grammars by id.
    let tryFindGrammar (id: string) : DesignLanguageSpec option =
        if isNull id then
            None
        else
            let norm = id.Trim().ToLowerInvariant()
            knownLanguages |> List.tryFind (fun g -> g.Id = norm)

    /// Look up a curated `PresetDescriptor` by slug or display name.
    let tryFindDescriptor (idOrName: string) : PresetDescriptor option =
        if isNull idOrName then
            None
        else
            let norm = idOrName.Trim().ToLowerInvariant()

            presetDescriptors
            |> List.tryFind (fun p -> p.Id = norm || p.Name.ToLowerInvariant() = norm)

    /// Look up a curated `DesignRecipe` preset by slug or display name.
    let tryFindPreset (idOrName: string) : DesignRecipe option =
        tryFindDescriptor idOrName |> Option.map _.Recipe

    /// Compile any `DesignRecipe` targeting a built-in grammar (`scientific-modernism` or `fuaran-reference`).
    let compileRecipe
        (recipe: DesignRecipe)
        : Result<ThemeSpecification * ResolvedTheme * CompileDiagnostic list, RecipeRefusal> =
        match tryFindGrammar recipe.DesignLanguageId with
        | Some grammar -> DesignRecipe.compileWithSpec grammar recipe
        | None ->
            Error(
                RecipeRefusal.make
                    RecipeRefusalCode.UnknownDesignLanguage
                    "$.designLanguageId"
                    (sprintf "Unknown DesignLanguageId '%s'." recipe.DesignLanguageId)
            )

    /// Look up a curated preset by id/name and compile it deterministically.
    let compilePreset
        (idOrName: string)
        : Result<DesignRecipe * ThemeSpecification * ResolvedTheme * CompileDiagnostic list, RecipeRefusal> =
        match tryFindPreset idOrName with
        | None ->
            Error(
                RecipeRefusal.make
                    RecipeRefusalCode.UnknownPreset
                    "$.presetId"
                    (sprintf
                        "Unknown ScientificModernism preset '%s'. Available: %s."
                        idOrName
                        (String.concat ", " presetIds))
            )
        | Some recipe ->
            compileRecipe recipe
            |> Result.map (fun (specRes, resolved, diags) -> recipe, specRes, resolved, diags)

    /// Encode a `DesignRecipe` as a compact `v1.<preset>.<delta>` token against `ScientificModernism.presets`.
    let encodeStudioToken (recipe: DesignRecipe) : Result<string, RecipeRefusal> =
        DesignRecipe.encodeStudioTokenWith DefaultPresetId tryFindPreset recipe

    /// Encode a `DesignRecipe` as a shareable `?studio=v1.<preset>.<delta>` URL fragment against `ScientificModernism.presets`.
    let encodeStudioFragment (recipe: DesignRecipe) : Result<string, RecipeRefusal> =
        DesignRecipe.encodeStudioFragmentWith DefaultPresetId tryFindPreset recipe

    /// Decode a shareable `?studio=v1.<preset>.<delta>` URL fragment (or bare token) against `ScientificModernism.presets`.
    let decodeStudioFragment (fragmentOrToken: string) : Result<DesignRecipe, RecipeRefusal> =
        DesignRecipe.decodeStudioFragmentWith tryFindPreset fragmentOrToken

    /// Compile a `DesignRecipe` and emit its canonical light+dark CSS stylesheet.
    let emitBrandCss (recipe: DesignRecipe) : Result<string, RecipeRefusal> =
        match tryFindGrammar recipe.DesignLanguageId with
        | Some grammar -> DesignRecipe.emitBrandCssWith grammar recipe
        | None ->
            Error(
                RecipeRefusal.make
                    RecipeRefusalCode.UnknownDesignLanguage
                    "$.designLanguageId"
                    (sprintf "Unknown DesignLanguageId '%s'." recipe.DesignLanguageId)
            )
