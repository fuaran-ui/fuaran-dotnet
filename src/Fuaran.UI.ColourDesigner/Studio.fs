namespace Fuaran.UI.ColourDesigner

#nowarn "3261"

open System
open Fuaran.UI
open Fuaran.UI.Types

/// Active section tab in the interactive `Fuaran.UI.ColourDesigner` Studio workbench.
[<RequireQualifiedAccess>]
type StudioTab =
    | IdentityAndBrief
    | SurfacesAndTokens
    | ContrastAndCvd
    | ChartOptimiser
    | Specimens
    | JsonImportExport

/// Functions over `StudioTab`.
module StudioTab =

    /// All six Studio tabs in display order.
    let all: StudioTab list =
        [ StudioTab.IdentityAndBrief
          StudioTab.SurfacesAndTokens
          StudioTab.ContrastAndCvd
          StudioTab.ChartOptimiser
          StudioTab.Specimens
          StudioTab.JsonImportExport ]

    /// Human-readable tab label.
    let label (tab: StudioTab) : string =
        match tab with
        | StudioTab.IdentityAndBrief -> "Identity & Brief"
        | StudioTab.SurfacesAndTokens -> "Surfaces & Tokens"
        | StudioTab.ContrastAndCvd -> "Contrast & CVD"
        | StudioTab.ChartOptimiser -> "Chart Optimiser"
        | StudioTab.Specimens -> "Specimens"
        | StudioTab.JsonImportExport -> "JSON Import / Export"

    /// Zero-based index of `tab` in `StudioTab.all`.
    let toIndex (tab: StudioTab) : int =
        match tab with
        | StudioTab.IdentityAndBrief -> 0
        | StudioTab.SurfacesAndTokens -> 1
        | StudioTab.ContrastAndCvd -> 2
        | StudioTab.ChartOptimiser -> 3
        | StudioTab.Specimens -> 4
        | StudioTab.JsonImportExport -> 5

    /// Resolve a zero-based index back to `StudioTab`.
    let ofIndex (idx: int) : StudioTab =
        match idx with
        | 1 -> StudioTab.SurfacesAndTokens
        | 2 -> StudioTab.ContrastAndCvd
        | 3 -> StudioTab.ChartOptimiser
        | 4 -> StudioTab.Specimens
        | 5 -> StudioTab.JsonImportExport
        | _ -> StudioTab.IdentityAndBrief

/// Messages driving the pure Fable-portable `Studio` MVU workbench.
[<RequireQualifiedAccess>]
type StudioMsg =
    | SelectTab of StudioTab
    | SelectTabIndex of int
    | SelectGrammar of string
    | SelectPreset of string
    | SetIdentityHue of float
    | SetIdentityChroma of float
    | SetAccentHue of float option
    | SetAccentChroma of float option
    | SetPaperTemperature of float
    | SetChromaticDistribution of ChromaticDistribution
    | SetTextContrastFloor of float
    | SetPreferredTextContrast of float
    | SetControlContrastFloor of float
    | SetDensity of DensityProfile
    | SetDisplayFamily of string
    | SetInterfaceFamily of string
    | SetMonoFamily of string
    | SetBaseSizePx of float
    | SetScaleRatio of float
    | SetSeparationStrategy of SeparationStrategy
    | SetSecondarySeparationMix of SeparationStrategy option
    | SetCornerRadiusPx of float
    | SetReadingMeasureRem of float
    | SetPreviewMode of ThemeMode
    | SetInspectedSurface of ConcreteSurface
    | SetCvdMode of VisionMode
    | OptimiseChartOrder
    | ResetChartOrder
    | UpdateGrammarImportText of string
    | ImportGrammarJson
    | UpdateBriefImportText of string
    | ImportBriefJson
    | UpdateSpecImportText of string
    | ImportSpecJson
    | UpdateRecipeImportText of string
    | ImportRecipeJson
    | UpdateStudioFragmentImportText of string
    | ImportStudioFragment
    | ResetToGrammarDefaults
    | NoOp

/// Pure MVU state for the interactive `Fuaran.UI.ColourDesigner` Studio workbench.
type StudioModel =
    { Grammars: DesignLanguageSpec list
      SelectedGrammarId: string
      SelectedPresetId: string option
      Brief: ChromaticBrief
      Recipe: DesignRecipe
      Spec: ThemeSpecification
      Resolved: ResolvedTheme
      Diagnostics: CompileDiagnostic list
      CompileError: string option
      ActiveTab: StudioTab
      PreviewMode: ThemeMode
      InspectedSurface: ConcreteSurface
      CvdMode: VisionMode
      ChartInputHex: string list
      ChartOptimisation: SeriesOptimisationResult option
      ChartBaselineNormalDeltaE: float
      ChartBaselineCvdDeltaE: float
      StudioUrlFragment: string
      GrammarImportText: string
      BriefImportText: string
      SpecImportText: string
      RecipeImportText: string
      StudioFragmentImportText: string
      ImportStatus: string option
      ExtraSpecimens: (string * (StudioModel -> Node<StudioMsg>)) list
      StaticSpecimens: (string * Node<unit>) list }

/// Configuration for `Studio.initWithConfig`, allowing hosts to inject grammars, initial briefs, and domain specimens.
type StudioConfig =
    { Grammars: DesignLanguageSpec list
      InitialGrammarId: string option
      InitialBrief: ChromaticBrief option
      ExtraSpecimens: (string * (StudioModel -> Node<StudioMsg>)) list
      StaticSpecimens: (string * Node<unit>) list }

/// Functions over `StudioConfig`.
module StudioConfig =

    /// Public Apache-2.0 synthetic second grammar (`fuaran-warm-paper`) contrasting warm paper and an
    /// inverted dark structural `Chrome` navigation rail against `FuaranReference`.
    let warmPaperContrastGrammar: DesignLanguageSpec =
        let inverted = DesignLanguageSpec.withInvertedLightChrome FuaranReference.spec

        { inverted with
            Id = "fuaran-warm-paper"
            Version = "1.0.0"
            Name = "Fuaran Warm Paper"
            Description =
                "Public synthetic multi-grammar baseline: warm neutral paper canvas paired with an inverted dark Chrome rail."
            LightSurfaces =
                { inverted.LightSurfaces with
                    Canvas =
                        { inverted.LightSurfaces.Canvas with
                            PreferredSurface = { L = 0.985; C = 0.008; H = 85.0 }
                            SurfaceLightness = { Min = 0.95; Max = 1.0 }
                            SurfaceChroma = { Min = 0.0; Max = 0.025 } } }
            Tones =
                { inverted.Tones with
                    Default =
                        { inverted.Tones.Default with
                            BaselineCanvasSubtleBgHex = Some "#fcfaf5"
                            BaselineCanvasFgHex = Some "#1d1b18"
                            BaselineCanvasSubtleBorderHex = Some "#ddd6ca"
                            BaselineCanvasOutlineBorderHex = Some "#cdc4b6" }
                    Subdued =
                        { inverted.Tones.Subdued with
                            BaselineCanvasSubtleBgHex = Some "#f1ece3"
                            BaselineCanvasFgHex = Some "#524c44"
                            BaselineCanvasSubtleBorderHex = Some "#d8cfc1" } }
            AppearanceRules =
                [ { NodeKind = Some "button"
                    BoxRole = None
                    Tone = Some ToneVariant.Brand
                    Surface = None
                    Appearance = ConcreteAppearance.Solid }
                  { NodeKind = Some "button"
                    BoxRole = None
                    Tone = Some ToneVariant.Critical
                    Surface = None
                    Appearance = ConcreteAppearance.Solid }
                  { NodeKind = Some "button"
                    BoxRole = None
                    Tone = None
                    Surface = None
                    Appearance = ConcreteAppearance.Outline }
                  { NodeKind = Some "box"
                    BoxRole = Some DesignerBoxRole.Section
                    Tone = None
                    Surface = None
                    Appearance = ConcreteAppearance.Plain }
                  { NodeKind = Some "callout"
                    BoxRole = None
                    Tone = None
                    Surface = None
                    Appearance = ConcreteAppearance.Subtle } ] }

    /// Default public `StudioConfig` shipping `ScientificModernism`, `FuaranReference`, and `warmPaperContrastGrammar`.
    let defaults: StudioConfig =
        { Grammars = [ ScientificModernism.spec; FuaranReference.spec; warmPaperContrastGrammar ]
          InitialGrammarId = Some ScientificModernism.Id
          InitialBrief = Some ScientificModernism.defaultBrief
          ExtraSpecimens = []
          StaticSpecimens = [] }

/// Reusable Fable-portable Fuaran-UI MVU workbench for designing, auditing, and previewing themes.
module Studio =

    let private activeGrammar (model: StudioModel) : DesignLanguageSpec =
        model.Grammars
        |> List.tryFind (fun g -> g.Id = model.SelectedGrammarId)
        |> Option.defaultWith (fun () -> model.Grammars |> List.tryHead |> Option.defaultValue FuaranReference.spec)

    let private computeChartBaselines (seriesHex: string list) : float * float =
        let parsed = seriesHex |> List.choose Oklch.tryParseHex |> List.toArray

        if parsed.Length < 2 then
            100.0, 100.0
        else
            let mutable minNorm = infinity
            let mutable minCvd = infinity
            let last = parsed.Length - 2

            for i = 0 to last do
                let dn = Cvd.deltaE VisionMode.Normal parsed[i] parsed[i + 1]
                let _, dc = Cvd.worstVisionDeltaE Cvd.protanDeutanModes parsed[i] parsed[i + 1]

                if dn < minNorm then
                    minNorm <- dn

                if dc < minCvd then
                    minCvd <- dc

            minNorm, minCvd

    let private defaultBriefFor (grammar: DesignLanguageSpec) : ChromaticBrief * string option =
        if grammar.Id = ScientificModernism.Id then
            ScientificModernism.defaultBrief, Some ScientificModernism.DefaultPresetId
        elif grammar.Id = FuaranReference.Id then
            FuaranReference.defaultBrief, None
        else
            { ChromaticBrief.defaults grammar.Id with
                Name = grammar.Name + " Default"
                Version = grammar.Version },
            None

    let private syncRecipeState
        (mode: ThemeMode)
        (presetId: string option)
        (brief: ChromaticBrief)
        (fallback: DesignRecipe)
        : DesignRecipe * string * string =
        let recipe =
            match DesignRecipe.fromChromaticBrief mode presetId brief with
            | Ok r -> r
            | Error _ -> fallback

        let recipeJson = DesignRecipe.encode recipe

        let frag =
            ScientificModernism.encodeStudioFragment recipe
            |> Result.defaultValue ("?studio=v1." + ScientificModernism.DefaultPresetId + ".e30")

        recipe, recipeJson, frag

    let private compileIntoModelWithPreset
        (grammar: DesignLanguageSpec)
        (presetId: string option)
        (brief: ChromaticBrief)
        (model: StudioModel)
        : StudioModel =
        let recipe, recipeJson, frag =
            syncRecipeState model.PreviewMode presetId brief model.Recipe

        match Compiler.compileBrief grammar brief with
        | Ok(spec, resolved, diags) ->
            let verification = Compiler.verifyResolvedTheme resolved
            let allDiags = diags @ verification |> List.distinct
            let seriesHex = resolved.Scale.ChartSeriesHex
            let baseNorm, baseCvd = computeChartBaselines seriesHex

            let optRes =
                match AnalyticalPalettes.optimiseSeriesOrder seriesHex with
                | Ok r -> Some r
                | Error _ -> None

            { model with
                SelectedGrammarId = grammar.Id
                SelectedPresetId = presetId
                Brief = brief
                Recipe = recipe
                Spec = spec
                Resolved = resolved
                Diagnostics = allDiags
                CompileError = None
                ChartInputHex = seriesHex
                ChartOptimisation = optRes
                ChartBaselineNormalDeltaE = baseNorm
                ChartBaselineCvdDeltaE = baseCvd
                StudioUrlFragment = frag
                GrammarImportText = DesignLanguageSpec.encode grammar
                BriefImportText = ChromaticBrief.encode brief
                SpecImportText = ThemeSpecification.encode spec
                RecipeImportText = recipeJson
                StudioFragmentImportText = frag }
        | Error err ->
            { model with
                SelectedGrammarId = grammar.Id
                SelectedPresetId = presetId
                Brief = brief
                Recipe = recipe
                CompileError = Some(Compiler.describeError err)
                StudioUrlFragment = frag
                BriefImportText = ChromaticBrief.encode brief
                RecipeImportText = recipeJson
                StudioFragmentImportText = frag }

    let private compileIntoModel
        (grammar: DesignLanguageSpec)
        (brief: ChromaticBrief)
        (model: StudioModel)
        : StudioModel =
        compileIntoModelWithPreset grammar None brief model

    let private compileRecipeIntoModel
        (grammar: DesignLanguageSpec)
        (recipe: DesignRecipe)
        (model: StudioModel)
        : StudioModel =
        match DesignRecipe.compileWithSpec grammar recipe with
        | Error refusal ->
            { model with
                ImportStatus = Some("DesignRecipe refused: " + RecipeRefusal.describe refusal) }
        | Ok(spec, resolved, diags) ->
            let verification = Compiler.verifyResolvedTheme resolved
            let allDiags = diags @ verification |> List.distinct
            let seriesHex = resolved.Scale.ChartSeriesHex
            let baseNorm, baseCvd = computeChartBaselines seriesHex

            let optRes =
                match AnalyticalPalettes.optimiseSeriesOrder seriesHex with
                | Ok r -> Some r
                | Error _ -> None

            let brief = DesignRecipe.toChromaticBrief recipe
            let recipeJson = DesignRecipe.encode recipe

            let frag =
                ScientificModernism.encodeStudioFragment recipe
                |> Result.defaultValue ("?studio=v1." + ScientificModernism.DefaultPresetId + ".e30")

            let updatedGrammars =
                if model.Grammars |> List.exists (fun g -> g.Id = grammar.Id) then
                    model.Grammars
                else
                    grammar :: model.Grammars

            { model with
                Grammars = updatedGrammars
                SelectedGrammarId = grammar.Id
                SelectedPresetId = recipe.PresetId
                PreviewMode = recipe.Mode
                Brief = brief
                Recipe = recipe
                Spec = spec
                Resolved = resolved
                Diagnostics = allDiags
                CompileError = None
                ChartInputHex = seriesHex
                ChartOptimisation = optRes
                ChartBaselineNormalDeltaE = baseNorm
                ChartBaselineCvdDeltaE = baseCvd
                StudioUrlFragment = frag
                GrammarImportText = DesignLanguageSpec.encode grammar
                BriefImportText = ChromaticBrief.encode brief
                SpecImportText = ThemeSpecification.encode spec
                RecipeImportText = recipeJson
                StudioFragmentImportText = frag }

    /// Initialise a `StudioModel` from an explicit `StudioConfig`.
    let initWithConfig (config: StudioConfig) : StudioModel =
        let grammars =
            if config.Grammars.IsEmpty then
                [ ScientificModernism.spec; FuaranReference.spec ]
            else
                config.Grammars

        let initialGrammar =
            match config.InitialGrammarId with
            | Some gid ->
                grammars
                |> List.tryFind (fun g -> g.Id = gid)
                |> Option.defaultValue grammars.Head
            | None -> grammars.Head

        let initialBrief, initialPresetId =
            match config.InitialBrief with
            | Some b ->
                let resolvedBrief =
                    if grammars |> List.exists (fun g -> g.Id = b.DesignLanguageId) then
                        b
                    else
                        { b with
                            DesignLanguageId = initialGrammar.Id }

                let pOpt =
                    if
                        resolvedBrief.DesignLanguageId = ScientificModernism.Id
                        && config.InitialBrief = Some ScientificModernism.defaultBrief
                    then
                        Some ScientificModernism.DefaultPresetId
                    else
                        None

                resolvedBrief, pOpt
            | None -> defaultBriefFor initialGrammar

        let targetGrammar =
            grammars
            |> List.tryFind (fun g -> g.Id = initialBrief.DesignLanguageId)
            |> Option.defaultValue initialGrammar

        let fallbackSpec, fallbackResolved, fallbackDiags =
            match Compiler.compileBrief targetGrammar initialBrief with
            | Ok res -> res
            | Error _ ->
                match Compiler.compileBrief FuaranReference.spec FuaranReference.defaultBrief with
                | Ok res -> res
                | Error err ->
                    failwithf "Studio failed to compile baseline FuaranReference: %s" (Compiler.describeError err)

        let seriesHex = fallbackResolved.Scale.ChartSeriesHex
        let baseNorm, baseCvd = computeChartBaselines seriesHex

        let optRes =
            match AnalyticalPalettes.optimiseSeriesOrder seriesHex with
            | Ok r -> Some r
            | Error _ -> None

        let initialRecipe, initialRecipeJson, initialFrag =
            syncRecipeState ThemeMode.Light initialPresetId initialBrief ScientificModernism.defaultPreset

        { Grammars = grammars
          SelectedGrammarId = targetGrammar.Id
          SelectedPresetId = initialPresetId
          Brief = initialBrief
          Recipe = initialRecipe
          Spec = fallbackSpec
          Resolved = fallbackResolved
          Diagnostics = fallbackDiags @ Compiler.verifyResolvedTheme fallbackResolved |> List.distinct
          CompileError = None
          ActiveTab = StudioTab.IdentityAndBrief
          PreviewMode = initialRecipe.Mode
          InspectedSurface = ConcreteSurface.Canvas
          CvdMode = VisionMode.Normal
          ChartInputHex = seriesHex
          ChartOptimisation = optRes
          ChartBaselineNormalDeltaE = baseNorm
          ChartBaselineCvdDeltaE = baseCvd
          StudioUrlFragment = initialFrag
          GrammarImportText = DesignLanguageSpec.encode targetGrammar
          BriefImportText = ChromaticBrief.encode initialBrief
          SpecImportText = ThemeSpecification.encode fallbackSpec
          RecipeImportText = initialRecipeJson
          StudioFragmentImportText = initialFrag
          ImportStatus = None
          ExtraSpecimens = config.ExtraSpecimens
          StaticSpecimens = config.StaticSpecimens }

    /// Initialise a `StudioModel` with `StudioConfig.defaults`.
    let init () : StudioModel = initWithConfig StudioConfig.defaults

    /// Pure MVU transition function over `StudioModel` and `StudioMsg`.
    let update (msg: StudioMsg) (model: StudioModel) : StudioModel =
        let grammar = activeGrammar model

        match msg with
        | StudioMsg.NoOp -> model
        | StudioMsg.SelectTab tab -> { model with ActiveTab = tab }
        | StudioMsg.SelectTabIndex idx ->
            { model with
                ActiveTab = StudioTab.ofIndex idx }
        | StudioMsg.SelectGrammar gid ->
            match model.Grammars |> List.tryFind (fun g -> g.Id = gid) with
            | None ->
                { model with
                    ImportStatus = Some(sprintf "Unknown grammar id '%s'." gid) }
            | Some nextGrammar ->
                let nextBrief =
                    { model.Brief with
                        DesignLanguageId = nextGrammar.Id
                        ChartPreset =
                            { model.Brief.ChartPreset with
                                LockedSeriesHex = None } }

                compileIntoModel nextGrammar nextBrief { model with ImportStatus = None }
        | StudioMsg.SelectPreset presetId ->
            match ScientificModernism.tryFindDescriptor presetId with
            | None ->
                { model with
                    ImportStatus = Some(sprintf "Unknown preset id '%s'." presetId) }
            | Some desc ->
                let targetGrammar =
                    model.Grammars
                    |> List.tryFind (fun g -> g.Id = ScientificModernism.Id)
                    |> Option.defaultValue ScientificModernism.spec

                let compiled = compileRecipeIntoModel targetGrammar desc.Recipe model

                { compiled with
                    ImportStatus = Some(sprintf "Applied preset '%s' (%s)." desc.Name desc.Id) }
        | StudioMsg.SetIdentityHue hue ->
            let normHue = Oklch.normalizeHue hue

            let nextBrief =
                { model.Brief with
                    IdentityHue = Some normHue
                    LockedAnchors =
                        { model.Brief.LockedAnchors with
                            ToneAnchors = Map.remove ToneVariant.Brand model.Brief.LockedAnchors.ToneAnchors } }

            compileIntoModel grammar nextBrief model
        | StudioMsg.SetIdentityChroma chroma ->
            let clamped = max 0.0 (min 0.30 chroma)

            let nextBrief =
                { model.Brief with
                    IdentityChroma = Some clamped
                    LockedAnchors =
                        { model.Brief.LockedAnchors with
                            ToneAnchors = Map.remove ToneVariant.Brand model.Brief.LockedAnchors.ToneAnchors } }

            compileIntoModel grammar nextBrief model
        | StudioMsg.SetAccentHue hueOpt ->
            let nextBrief =
                { model.Brief with
                    AccentHue = hueOpt |> Option.map Oklch.normalizeHue
                    LockedAnchors =
                        { model.Brief.LockedAnchors with
                            AccentGraphicalHex = None
                            AccentFgHex = None } }

            compileIntoModel grammar nextBrief model
        | StudioMsg.SetAccentChroma chromaOpt ->
            let nextBrief =
                { model.Brief with
                    AccentChroma = chromaOpt |> Option.map (max 0.0 >> min 0.25)
                    LockedAnchors =
                        { model.Brief.LockedAnchors with
                            AccentGraphicalHex = None
                            AccentFgHex = None } }

            compileIntoModel grammar nextBrief model
        | StudioMsg.SetChromaticDistribution distro ->
            compileIntoModel
                grammar
                { model.Brief with
                    ChromaticDistribution = distro }
                model
        | StudioMsg.SetPaperTemperature temp ->
            let clamped = max -1.0 (min 1.0 temp)

            let nextBrief =
                { model.Brief with
                    PaperTemperature = clamped
                    LockedAnchors =
                        { model.Brief.LockedAnchors with
                            PaperHex = None
                            SecondarySurfaceHex = None
                            ToneAnchors =
                                model.Brief.LockedAnchors.ToneAnchors
                                |> Map.remove ToneVariant.Default
                                |> Map.remove ToneVariant.Subdued } }

            compileIntoModel grammar nextBrief model
        | StudioMsg.SetTextContrastFloor ratio ->
            let clamped = max 3.0 (min 12.0 ratio)

            let nextBrief =
                { model.Brief with
                    ContrastFloors =
                        { model.Brief.ContrastFloors with
                            TextContrastFloor = clamped
                            PreferredTextContrast = max clamped model.Brief.ContrastFloors.PreferredTextContrast } }

            compileIntoModel grammar nextBrief model
        | StudioMsg.SetPreferredTextContrast ratio ->
            let clamped = max model.Brief.ContrastFloors.TextContrastFloor (min 14.0 ratio)

            let nextBrief =
                { model.Brief with
                    ContrastFloors =
                        { model.Brief.ContrastFloors with
                            PreferredTextContrast = clamped } }

            compileIntoModel grammar nextBrief model
        | StudioMsg.SetControlContrastFloor ratio ->
            let clamped = max 1.5 (min 7.0 ratio)

            let nextBrief =
                { model.Brief with
                    ContrastFloors =
                        { model.Brief.ContrastFloors with
                            ControlContrastFloor = clamped } }

            compileIntoModel grammar nextBrief model
        | StudioMsg.SetDensity density -> compileIntoModel grammar { model.Brief with Density = density } model
        | StudioMsg.SetDisplayFamily fam ->
            match FontCatalogue.tryFind fam with
            | None ->
                { model with
                    ImportStatus = Some(sprintf "Unknown FontCatalogue display family '%s'." fam) }
            | Some fm ->
                let nextBrief =
                    { model.Brief with
                        Typography =
                            { model.Brief.Typography with
                                DisplayFontFamily = Some fm.FamilyId } }

                compileIntoModel grammar nextBrief model
        | StudioMsg.SetInterfaceFamily fam ->
            match FontCatalogue.tryFind fam with
            | None ->
                { model with
                    ImportStatus = Some(sprintf "Unknown FontCatalogue interface family '%s'." fam) }
            | Some fm ->
                let nextBrief =
                    { model.Brief with
                        Typography =
                            { model.Brief.Typography with
                                ReadingFontFamily = Some fm.FamilyId
                                SansFontFamily = Some fm.FamilyId } }

                compileIntoModel grammar nextBrief model
        | StudioMsg.SetMonoFamily fam ->
            match FontCatalogue.tryFind fam with
            | None ->
                { model with
                    ImportStatus = Some(sprintf "Unknown FontCatalogue mono family '%s'." fam) }
            | Some fm ->
                let nextBrief =
                    { model.Brief with
                        Typography =
                            { model.Brief.Typography with
                                MonoFontFamily = Some fm.FamilyId } }

                compileIntoModel grammar nextBrief model
        | StudioMsg.SetBaseSizePx px ->
            let clamped = max 13.0 (min 20.0 px)

            let nextBrief =
                { model.Brief with
                    Typography =
                        { model.Brief.Typography with
                            BaseSizePx = Some clamped } }

            compileIntoModel grammar nextBrief model
        | StudioMsg.SetScaleRatio ratio ->
            let clamped = max 1.125 (min 1.333 ratio)

            let nextBrief =
                { model.Brief with
                    Typography =
                        { model.Brief.Typography with
                            ScaleRatio = Some clamped } }

            compileIntoModel grammar nextBrief model
        | StudioMsg.SetSeparationStrategy sep ->
            let nextBrief =
                { model.Brief with
                    Spatial =
                        { model.Brief.Spatial with
                            Separation = Some sep } }

            compileIntoModel grammar nextBrief model
        | StudioMsg.SetSecondarySeparationMix mixOpt ->
            let nextBrief =
                { model.Brief with
                    Spatial =
                        { model.Brief.Spatial with
                            SecondarySeparationMix = mixOpt } }

            compileIntoModel grammar nextBrief model
        | StudioMsg.SetCornerRadiusPx px ->
            let clamped = max 0.0 (min 16.0 px)

            let nextBrief =
                { model.Brief with
                    Spatial =
                        { model.Brief.Spatial with
                            CornerRadiusPx = Some clamped } }

            compileIntoModel grammar nextBrief model
        | StudioMsg.SetReadingMeasureRem measure ->
            let clamped = max 42.0 (min 68.0 measure)

            let nextBrief =
                { model.Brief with
                    Spatial =
                        { model.Brief.Spatial with
                            ReadingMeasureRem = Some clamped } }

            compileIntoModel grammar nextBrief model
        | StudioMsg.SetPreviewMode mode ->
            let nextRecipe = { model.Recipe with Mode = mode }

            let nextFrag =
                ScientificModernism.encodeStudioFragment nextRecipe
                |> Result.defaultValue model.StudioUrlFragment

            { model with
                PreviewMode = mode
                Recipe = nextRecipe
                StudioUrlFragment = nextFrag
                RecipeImportText = DesignRecipe.encode nextRecipe
                StudioFragmentImportText = nextFrag }
        | StudioMsg.SetInspectedSurface surf -> { model with InspectedSurface = surf }
        | StudioMsg.SetCvdMode mode -> { model with CvdMode = mode }
        | StudioMsg.OptimiseChartOrder ->
            match AnalyticalPalettes.optimiseSeriesOrder model.ChartInputHex with
            | Error err -> { model with CompileError = Some err }
            | Ok optRes ->
                let nextBrief =
                    { model.Brief with
                        ChartPreset =
                            { model.Brief.ChartPreset with
                                LockedSeriesHex = Some optRes.OrderedHex
                                OptimisePermutation = false } }

                let compiled = compileIntoModel grammar nextBrief model

                { compiled with
                    ChartInputHex = model.ChartInputHex
                    ChartOptimisation = Some optRes }
        | StudioMsg.ResetChartOrder ->
            let nextBrief =
                { model.Brief with
                    ChartPreset =
                        { model.Brief.ChartPreset with
                            LockedSeriesHex = None } }

            compileIntoModel grammar nextBrief model
        | StudioMsg.UpdateGrammarImportText txt -> { model with GrammarImportText = txt }
        | StudioMsg.ImportGrammarJson ->
            match DesignLanguageSpec.decode model.GrammarImportText with
            | Error err ->
                { model with
                    ImportStatus = Some("Grammar decode refused: " + JsonCodec.renderError err) }
            | Ok imported ->
                let updatedGrammars =
                    if model.Grammars |> List.exists (fun g -> g.Id = imported.Id) then
                        model.Grammars |> List.map (fun g -> if g.Id = imported.Id then imported else g)
                    else
                        model.Grammars @ [ imported ]

                let nextBrief =
                    { model.Brief with
                        DesignLanguageId = imported.Id
                        ChartPreset =
                            { model.Brief.ChartPreset with
                                LockedSeriesHex = None } }

                let compiled =
                    compileIntoModel
                        imported
                        nextBrief
                        { model with
                            Grammars = updatedGrammars }

                { compiled with
                    ImportStatus = Some(sprintf "Imported grammar '%s' (%s)." imported.Name imported.Id) }
        | StudioMsg.UpdateBriefImportText txt -> { model with BriefImportText = txt }
        | StudioMsg.ImportBriefJson ->
            match ChromaticBrief.decode model.BriefImportText with
            | Error err ->
                { model with
                    ImportStatus = Some("Brief decode refused: " + JsonCodec.renderError err) }
            | Ok importedBrief ->
                let targetGrammar =
                    model.Grammars
                    |> List.tryFind (fun g -> g.Id = importedBrief.DesignLanguageId)
                    |> Option.defaultValue grammar

                let compiled =
                    compileIntoModel
                        targetGrammar
                        { importedBrief with
                            DesignLanguageId = targetGrammar.Id }
                        model

                { compiled with
                    ImportStatus = Some(sprintf "Imported brief '%s'." importedBrief.Name) }
        | StudioMsg.UpdateSpecImportText txt -> { model with SpecImportText = txt }
        | StudioMsg.ImportSpecJson ->
            match ThemeSpecification.decode model.SpecImportText with
            | Error err ->
                { model with
                    ImportStatus = Some("ThemeSpecification decode refused: " + JsonCodec.renderError err) }
            | Ok importedSpec ->
                let targetGrammar =
                    model.Grammars
                    |> List.tryFind (fun g -> g.Id = importedSpec.DesignLanguageId)
                    |> Option.defaultValue grammar

                match Compiler.resolveSpecification targetGrammar importedSpec with
                | Error ce ->
                    { model with
                        ImportStatus = Some("ThemeSpecification resolve refused: " + Compiler.describeError ce) }
                | Ok(resolved, diags) ->
                    let seriesHex = resolved.Scale.ChartSeriesHex
                    let baseNorm, baseCvd = computeChartBaselines seriesHex

                    let optRes =
                        match AnalyticalPalettes.optimiseSeriesOrder seriesHex with
                        | Ok r -> Some r
                        | Error _ -> None

                    { model with
                        SelectedGrammarId = targetGrammar.Id
                        Spec = importedSpec
                        Resolved = resolved
                        Diagnostics = diags
                        CompileError = None
                        ChartInputHex = seriesHex
                        ChartOptimisation = optRes
                        ChartBaselineNormalDeltaE = baseNorm
                        ChartBaselineCvdDeltaE = baseCvd
                        SpecImportText = ThemeSpecification.encode importedSpec
                        ImportStatus = Some(sprintf "Resolved ThemeSpecification '%s'." importedSpec.Meta.Name) }
        | StudioMsg.UpdateRecipeImportText txt -> { model with RecipeImportText = txt }
        | StudioMsg.ImportRecipeJson ->
            let decodeRes =
                if model.RecipeImportText.Contains "$extensions" then
                    DesignRecipe.extractFromThemeManifestJson model.RecipeImportText
                    |> Result.map fst
                else
                    DesignRecipe.decode model.RecipeImportText

            match decodeRes with
            | Error refusal ->
                { model with
                    ImportStatus = Some("DesignRecipe decode refused: " + RecipeRefusal.describe refusal) }
            | Ok importedRecipe ->
                let targetGrammar =
                    model.Grammars
                    |> List.tryFind (fun g -> g.Id = importedRecipe.DesignLanguageId)
                    |> Option.orElse (ScientificModernism.tryFindGrammar importedRecipe.DesignLanguageId)
                    |> Option.defaultValue grammar

                let compiled =
                    compileRecipeIntoModel
                        targetGrammar
                        { importedRecipe with
                            DesignLanguageId = targetGrammar.Id }
                        model

                match compiled.CompileError with
                | Some _ -> compiled
                | None ->
                    { compiled with
                        ImportStatus =
                            Some(
                                sprintf
                                    "Imported DesignRecipe v%d (%s)."
                                    importedRecipe.SchemaVersion
                                    (importedRecipe.PresetId |> Option.defaultValue "custom")
                            ) }
        | StudioMsg.UpdateStudioFragmentImportText txt ->
            { model with
                StudioFragmentImportText = txt }
        | StudioMsg.ImportStudioFragment ->
            match ScientificModernism.decodeStudioFragment model.StudioFragmentImportText with
            | Error refusal ->
                { model with
                    ImportStatus = Some("?studio= fragment refused: " + RecipeRefusal.describe refusal) }
            | Ok sharedRecipe ->
                let targetGrammar =
                    model.Grammars
                    |> List.tryFind (fun g -> g.Id = sharedRecipe.DesignLanguageId)
                    |> Option.orElse (ScientificModernism.tryFindGrammar sharedRecipe.DesignLanguageId)
                    |> Option.defaultValue grammar

                let compiled = compileRecipeIntoModel targetGrammar sharedRecipe model

                match compiled.CompileError with
                | Some _ -> compiled
                | None ->
                    { compiled with
                        ImportStatus =
                            Some(
                                sprintf
                                    "Loaded shared ?studio= session recipe (%s)."
                                    (sharedRecipe.PresetId |> Option.defaultValue "custom")
                            ) }
        | StudioMsg.ResetToGrammarDefaults ->
            let resetBrief, resetPresetId = defaultBriefFor grammar

            compileIntoModelWithPreset
                grammar
                resetPresetId
                resetBrief
                { model with
                    ImportStatus = Some "Reset to grammar defaults." }

    let private opt (value: string) (label: string) : SelectOption =
        { Value = value
          Label = TextSource.Literal label }

    let private fmtRatio (fgHex: string) (bgHex: string) : string =
        match Oklch.tryContrastRatioHex fgHex bgHex with
        | Some r -> sprintf "%.2f:1" r
        | None -> "n/a"

    let private simHex (mode: VisionMode) (hex: string) : string =
        Cvd.trySimulateHex mode hex |> Option.defaultValue hex

    let private currentHue (model: StudioModel) (grammar: DesignLanguageSpec) : float =
        model.Brief.IdentityHue
        |> Option.defaultValue grammar.Tones.Brand.PreferredOklch.H

    let private currentChroma (model: StudioModel) (grammar: DesignLanguageSpec) : float =
        model.Brief.IdentityChroma
        |> Option.defaultValue grammar.Tones.Brand.PreferredOklch.C

    let private viewIdentityTab
        (idPrefix: string)
        (model: StudioModel)
        (grammar: DesignLanguageSpec)
        : Node<StudioMsg> =
        let grammarOpts =
            model.Grammars |> List.map (fun g -> opt g.Id (sprintf "%s (%s)" g.Name g.Id))

        let presetOpts =
            opt "__custom__" "Custom (unsaved recipe edits)"
            :: (ScientificModernism.presetDescriptors
                |> List.map (fun p -> opt p.Id (sprintf "%s (%s)" p.Name p.Id)))

        let selectedPresetValue = model.SelectedPresetId |> Option.defaultValue "__custom__"

        let densityOpts =
            [ opt "Compact" "Compact"
              opt "Standard" "Standard"
              opt "Spacious" "Spacious" ]

        let distroOpts =
            [ opt "Restrained" "Restrained"
              opt "Balanced" "Balanced"
              opt "Expressive" "Expressive" ]

        let separationOpts =
            SeparationStrategy.all
            |> List.map (fun s -> opt (SeparationStrategy.toString s) (SeparationStrategy.toString s))

        let separationMixOpts = opt "None" "None (single strategy)" :: separationOpts

        let fontOpts =
            FontCatalogue.all
            |> List.map (fun fm -> opt fm.FamilyId (sprintf "%s (%s)" fm.DisplayName fm.Licence))

        let monoFontOpts =
            FontCatalogue.all
            |> List.filter (fun fm ->
                fm.Category = FontCategory.Mono
                || fm.FamilyId = FontCatalogue.ibmPlexMono.FamilyId)
            |> List.map (fun fm -> opt fm.FamilyId (sprintf "%s (%s)" fm.DisplayName fm.Licence))

        let floorOpts =
            [ opt "4.5" "4.5:1 (AA Body)"
              opt "7.0" "7.0:1 (AAA Body)"
              opt "9.0" "9.0:1 (High)" ]

        let floorValue =
            if model.Brief.ContrastFloors.PreferredTextContrast >= 8.5 then
                "9.0"
            elif model.Brief.ContrastFloors.PreferredTextContrast >= 6.5 then
                "7.0"
            else
                "4.5"

        let hue = currentHue model grammar
        let chroma = currentChroma model grammar
        let accentHue = model.Recipe.Colour.AccentHue |> Option.defaultValue 47.8
        let accentChroma = model.Recipe.Colour.AccentChroma |> Option.defaultValue 0.1060

        let activeSepStr = SeparationStrategy.toString model.Recipe.Spatial.Separation

        let activeSepMixStr =
            model.Recipe.Spatial.SecondarySeparationMix
            |> Option.map SeparationStrategy.toString
            |> Option.defaultValue "None"

        let canvas = model.Resolved.Light.Canvas

        Fuaran.box
            (idPrefix + "studio-tab-identity")
            { Defaults.box with
                Layout = BoxLayout.Flex(Orientation.Vertical, false, None)
                Children =
                    [ Fuaran.heading
                          (idPrefix + "studio-identity-heading")
                          { Defaults.heading with
                              Level = 2
                              Text = TextSource.Literal "Design Language, Curated Presets, Typography & Spatial Policy" }
                      Fuaran.form
                          (idPrefix + "studio-identity-form")
                          { Defaults.form with
                              SubmitLabel = TextSource.Literal "Reset brief to grammar defaults"
                              OnSubmit = Action.dispatch StudioMsg.ResetToGrammarDefaults
                              Fields =
                                  [ { Defaults.formField with
                                        Id = (idPrefix + "studio-preset-select")
                                        Label = TextSource.Literal "ScientificModernism curated preset"
                                        Kind =
                                            FormFieldKind.choiceControl (
                                                Binding.Static(Some presetOpts),
                                                Binding.Static(Some selectedPresetValue),
                                                (fun vOpt ->
                                                    match vOpt with
                                                    | Some p when p <> "__custom__" ->
                                                        Action.dispatch (StudioMsg.SelectPreset p)
                                                    | _ -> Action.dispatch StudioMsg.NoOp)
                                            ) }
                                    { Defaults.formField with
                                        Id = (idPrefix + "studio-grammar-select")
                                        Label = TextSource.Literal "Design language grammar"
                                        Kind =
                                            FormFieldKind.choiceControl (
                                                Binding.Static(Some grammarOpts),
                                                Binding.Static(Some grammar.Id),
                                                (fun vOpt ->
                                                    vOpt
                                                    |> Option.defaultValue grammar.Id
                                                    |> StudioMsg.SelectGrammar
                                                    |> Action.dispatch)
                                            ) }
                                    { Defaults.formField with
                                        Id = (idPrefix + "studio-identity-hue")
                                        Label = TextSource.Literal "Identity OKLCH hue (0-360 deg)"
                                        Kind =
                                            FormFieldKind.rangedNumberControl (
                                                Binding.Static(Some hue),
                                                (StudioMsg.SetIdentityHue >> Action.dispatch),
                                                min = 0.0,
                                                max = 360.0,
                                                step = 1.0
                                            ) }
                                    { Defaults.formField with
                                        Id = (idPrefix + "studio-identity-chroma")
                                        Label = TextSource.Literal "Identity OKLCH chroma (0.00-0.30)"
                                        Kind =
                                            FormFieldKind.rangedNumberControl (
                                                Binding.Static(Some chroma),
                                                (StudioMsg.SetIdentityChroma >> Action.dispatch),
                                                min = 0.0,
                                                max = 0.30,
                                                step = 0.01
                                            ) }
                                    { Defaults.formField with
                                        Id = (idPrefix + "studio-accent-hue")
                                        Label = TextSource.Literal "Secondary accent OKLCH hue (0-360 deg)"
                                        Kind =
                                            FormFieldKind.rangedNumberControl (
                                                Binding.Static(Some accentHue),
                                                (Some >> StudioMsg.SetAccentHue >> Action.dispatch),
                                                min = 0.0,
                                                max = 360.0,
                                                step = 1.0
                                            ) }
                                    { Defaults.formField with
                                        Id = (idPrefix + "studio-accent-chroma")
                                        Label = TextSource.Literal "Secondary accent OKLCH chroma (0.00-0.25)"
                                        Kind =
                                            FormFieldKind.rangedNumberControl (
                                                Binding.Static(Some accentChroma),
                                                (Some >> StudioMsg.SetAccentChroma >> Action.dispatch),
                                                min = 0.0,
                                                max = 0.25,
                                                step = 0.005
                                            ) }
                                    { Defaults.formField with
                                        Id = (idPrefix + "studio-paper-temp")
                                        Label = TextSource.Literal "Paper temperature (-1.0 cool to +1.0 warm)"
                                        Kind =
                                            FormFieldKind.rangedNumberControl (
                                                Binding.Static(Some model.Brief.PaperTemperature),
                                                (StudioMsg.SetPaperTemperature >> Action.dispatch),
                                                min = -1.0,
                                                max = 1.0,
                                                step = 0.05
                                            ) }
                                    { Defaults.formField with
                                        Id = (idPrefix + "studio-distro-select")
                                        Label = TextSource.Literal "Chromatic distribution"
                                        Kind =
                                            FormFieldKind.segmentedChoiceControl (
                                                Binding.Static(Some distroOpts),
                                                Binding.Static(
                                                    Some(
                                                        ChromaticDistribution.toString model.Brief.ChromaticDistribution
                                                    )
                                                ),
                                                (fun vOpt ->
                                                    let d =
                                                        vOpt
                                                        |> Option.bind ChromaticDistribution.tryParse
                                                        |> Option.defaultValue ChromaticDistribution.Restrained

                                                    Action.dispatch (StudioMsg.SetChromaticDistribution d)),
                                                Orientation.Horizontal
                                            ) }
                                    { Defaults.formField with
                                        Id = (idPrefix + "studio-contrast-floor")
                                        Label = TextSource.Literal "Preferred body text contrast"
                                        Kind =
                                            FormFieldKind.segmentedChoiceControl (
                                                Binding.Static(Some floorOpts),
                                                Binding.Static(Some floorValue),
                                                (fun vOpt ->
                                                    let ratio =
                                                        match vOpt with
                                                        | Some "9.0" -> 9.0
                                                        | Some "7.0" -> 7.0
                                                        | _ -> 4.5

                                                    Action.dispatch (StudioMsg.SetPreferredTextContrast ratio)),
                                                Orientation.Horizontal
                                            ) }
                                    { Defaults.formField with
                                        Id = (idPrefix + "studio-density")
                                        Label = TextSource.Literal "Density profile"
                                        Kind =
                                            FormFieldKind.segmentedChoiceControl (
                                                Binding.Static(Some densityOpts),
                                                Binding.Static(Some(DensityProfile.toString model.Brief.Density)),
                                                (fun vOpt ->
                                                    let d =
                                                        vOpt
                                                        |> Option.bind DensityProfile.tryParse
                                                        |> Option.defaultValue DensityProfile.Standard

                                                    Action.dispatch (StudioMsg.SetDensity d)),
                                                Orientation.Horizontal
                                            ) }
                                    { Defaults.formField with
                                        Id = (idPrefix + "studio-display-font")
                                        Label = TextSource.Literal "Display font family (FontCatalogue)"
                                        Kind =
                                            FormFieldKind.choiceControl (
                                                Binding.Static(Some fontOpts),
                                                Binding.Static(Some model.Recipe.Typography.DisplayFamily),
                                                (fun vOpt ->
                                                    vOpt
                                                    |> Option.defaultValue model.Recipe.Typography.DisplayFamily
                                                    |> StudioMsg.SetDisplayFamily
                                                    |> Action.dispatch)
                                            ) }
                                    { Defaults.formField with
                                        Id = (idPrefix + "studio-interface-font")
                                        Label = TextSource.Literal "Interface & body font family (FontCatalogue)"
                                        Kind =
                                            FormFieldKind.choiceControl (
                                                Binding.Static(Some fontOpts),
                                                Binding.Static(Some model.Recipe.Typography.InterfaceFamily),
                                                (fun vOpt ->
                                                    vOpt
                                                    |> Option.defaultValue model.Recipe.Typography.InterfaceFamily
                                                    |> StudioMsg.SetInterfaceFamily
                                                    |> Action.dispatch)
                                            ) }
                                    { Defaults.formField with
                                        Id = (idPrefix + "studio-mono-font")
                                        Label = TextSource.Literal "Monospace code font family (FontCatalogue)"
                                        Kind =
                                            FormFieldKind.choiceControl (
                                                Binding.Static(Some monoFontOpts),
                                                Binding.Static(Some model.Recipe.Typography.MonoFamily),
                                                (fun vOpt ->
                                                    vOpt
                                                    |> Option.defaultValue model.Recipe.Typography.MonoFamily
                                                    |> StudioMsg.SetMonoFamily
                                                    |> Action.dispatch)
                                            ) }
                                    { Defaults.formField with
                                        Id = (idPrefix + "studio-base-size-px")
                                        Label = TextSource.Literal "Base font size (13-20 px)"
                                        Kind =
                                            FormFieldKind.rangedNumberControl (
                                                Binding.Static(Some model.Recipe.Typography.BaseSizePx),
                                                (StudioMsg.SetBaseSizePx >> Action.dispatch),
                                                min = 13.0,
                                                max = 20.0,
                                                step = 0.5
                                            ) }
                                    { Defaults.formField with
                                        Id = (idPrefix + "studio-scale-ratio")
                                        Label = TextSource.Literal "Modular type scale ratio (1.125-1.333)"
                                        Kind =
                                            FormFieldKind.rangedNumberControl (
                                                Binding.Static(Some model.Recipe.Typography.ScaleRatio),
                                                (StudioMsg.SetScaleRatio >> Action.dispatch),
                                                min = 1.125,
                                                max = 1.333,
                                                step = 0.025
                                            ) }
                                    { Defaults.formField with
                                        Id = (idPrefix + "studio-separation-strategy")
                                        Label = TextSource.Literal "Section separation strategy"
                                        Kind =
                                            FormFieldKind.choiceControl (
                                                Binding.Static(Some separationOpts),
                                                Binding.Static(Some activeSepStr),
                                                (fun vOpt ->
                                                    let sep =
                                                        vOpt
                                                        |> Option.bind SeparationStrategy.tryParse
                                                        |> Option.defaultValue SeparationStrategy.Rules

                                                    Action.dispatch (StudioMsg.SetSeparationStrategy sep))
                                            ) }
                                    { Defaults.formField with
                                        Id = (idPrefix + "studio-separation-mix")
                                        Label = TextSource.Literal "Secondary separation mix"
                                        Kind =
                                            FormFieldKind.choiceControl (
                                                Binding.Static(Some separationMixOpts),
                                                Binding.Static(Some activeSepMixStr),
                                                (fun vOpt ->
                                                    let mixOpt =
                                                        match vOpt with
                                                        | Some "None"
                                                        | None -> None
                                                        | Some s -> SeparationStrategy.tryParse s

                                                    Action.dispatch (StudioMsg.SetSecondarySeparationMix mixOpt))
                                            ) }
                                    { Defaults.formField with
                                        Id = (idPrefix + "studio-corner-radius-px")
                                        Label = TextSource.Literal "Corner radius (0-16 px)"
                                        Kind =
                                            FormFieldKind.rangedNumberControl (
                                                Binding.Static(Some model.Recipe.Spatial.CornerRadiusPx),
                                                (StudioMsg.SetCornerRadiusPx >> Action.dispatch),
                                                min = 0.0,
                                                max = 16.0,
                                                step = 1.0
                                            ) }
                                    { Defaults.formField with
                                        Id = (idPrefix + "studio-measure-rem")
                                        Label = TextSource.Literal "Reading measure (42-68 rem)"
                                        Kind =
                                            FormFieldKind.rangedNumberControl (
                                                Binding.Static(Some model.Recipe.Spatial.ReadingMeasureRem),
                                                (StudioMsg.SetReadingMeasureRem >> Action.dispatch),
                                                min = 42.0,
                                                max = 68.0,
                                                step = 2.0
                                            ) } ] }
                      Fuaran.box
                          (idPrefix + "studio-identity-readout")
                          { Defaults.box with
                              Layout = BoxLayout.Grid(3, None, None)
                              Children =
                                  [ Fuaran.factSpec
                                        (idPrefix + "studio-fact-brand")
                                        { Defaults.fact with
                                            Label = TextSource.Literal "Brand fg / solid / on-solid"
                                            Value =
                                                TextSource.Literal(
                                                    sprintf
                                                        "%s / %s / %s"
                                                        canvas.Tones.Brand.Fg
                                                        canvas.Tones.Brand.SolidBg
                                                        canvas.Tones.Brand.OnSolid
                                                ) }
                                    Fuaran.factSpec
                                        (idPrefix + "studio-fact-paper")
                                        { Defaults.fact with
                                            Label = TextSource.Literal "Paper & primary ink"
                                            Value =
                                                TextSource.Literal(
                                                    sprintf
                                                        "%s / %s (%s)"
                                                        canvas.Baselines.SurfaceBg
                                                        canvas.Baselines.PrimaryInk
                                                        (fmtRatio canvas.Baselines.PrimaryInk canvas.Baselines.SurfaceBg)
                                                ) }
                                    Fuaran.factSpec
                                        (idPrefix + "studio-fact-counts")
                                        { Defaults.fact with
                                            Label = TextSource.Literal "Resolved slots & CSS vars"
                                            Value =
                                                TextSource.Literal(
                                                    sprintf
                                                        "%d values / %d :root vars"
                                                        (ResolvedTheme.colourValueCount model.Resolved)
                                                        ResolvedTheme.TotalCssVariableCount
                                                ) }
                                    Fuaran.factSpec
                                        (idPrefix + "studio-fact-accent")
                                        { Defaults.fact with
                                            Label = TextSource.Literal "Accent gfx / fg / solid"
                                            Value =
                                                TextSource.Literal(
                                                    sprintf
                                                        "%s / %s / %s"
                                                        canvas.Accent.Graphical
                                                        canvas.Accent.Fg
                                                        canvas.Accent.SolidBg
                                                ) }
                                    Fuaran.factSpec
                                        (idPrefix + "studio-fact-typo")
                                        { Defaults.fact with
                                            Label = TextSource.Literal "Typography & separation"
                                            Value =
                                                TextSource.Literal(
                                                    sprintf
                                                        "%s + %s (%.1fpx) · %s"
                                                        model.Recipe.Typography.DisplayFamily
                                                        model.Recipe.Typography.MonoFamily
                                                        model.Recipe.Typography.BaseSizePx
                                                        activeSepStr
                                                ) }
                                    Fuaran.factSpec
                                        (idPrefix + "studio-fact-studio-frag")
                                        { Defaults.fact with
                                            Label = TextSource.Literal "Shareable ?studio= fragment"
                                            Value = TextSource.Literal model.StudioUrlFragment } ] } ] }

    let private viewSurfacesTab (idPrefix: string) (model: StudioModel) : Node<StudioMsg> =
        let modeOpts = [ opt "Light" "Light Mode"; opt "Dark" "Dark Mode" ]

        let surfOpts =
            [ opt "Canvas" "Canvas"
              opt "Region" "Region"
              opt "Sunken" "Sunken"
              opt "Chrome" "Chrome"
              opt "Overlay" "Overlay" ]

        let palette =
            ResolvedTheme.surfacePalette model.PreviewMode model.InspectedSurface model.Resolved

        let baselineRows =
            [ [ TextSource.Literal "SurfaceBg"
                TextSource.Literal palette.Baselines.SurfaceBg
                TextSource.Literal(simHex model.CvdMode palette.Baselines.SurfaceBg)
                TextSource.Literal "1.00:1" ]
              [ TextSource.Literal "PrimaryInk"
                TextSource.Literal palette.Baselines.PrimaryInk
                TextSource.Literal(simHex model.CvdMode palette.Baselines.PrimaryInk)
                TextSource.Literal(fmtRatio palette.Baselines.PrimaryInk palette.Baselines.SurfaceBg) ]
              [ TextSource.Literal "SecondaryInk"
                TextSource.Literal palette.Baselines.SecondaryInk
                TextSource.Literal(simHex model.CvdMode palette.Baselines.SecondaryInk)
                TextSource.Literal(fmtRatio palette.Baselines.SecondaryInk palette.Baselines.SurfaceBg) ]
              [ TextSource.Literal "MutedInk"
                TextSource.Literal palette.Baselines.MutedInk
                TextSource.Literal(simHex model.CvdMode palette.Baselines.MutedInk)
                TextSource.Literal(fmtRatio palette.Baselines.MutedInk palette.Baselines.SurfaceBg) ]
              [ TextSource.Literal "ControlBorder"
                TextSource.Literal palette.Baselines.ControlBorder
                TextSource.Literal(simHex model.CvdMode palette.Baselines.ControlBorder)
                TextSource.Literal(fmtRatio palette.Baselines.ControlBorder palette.Baselines.SurfaceBg) ]
              [ TextSource.Literal "FocusRingColor"
                TextSource.Literal palette.Baselines.FocusRingColor
                TextSource.Literal(simHex model.CvdMode palette.Baselines.FocusRingColor)
                TextSource.Literal(fmtRatio palette.Baselines.FocusRingColor palette.Baselines.SurfaceBg) ]
              [ TextSource.Literal "SelectionBg / Ink"
                TextSource.Literal(sprintf "%s / %s" palette.Baselines.SelectionBg palette.Baselines.SelectionInk)
                TextSource.Literal(simHex model.CvdMode palette.Baselines.SelectionIndicator)
                TextSource.Literal(fmtRatio palette.Baselines.SelectionInk palette.Baselines.SelectionBg) ] ]

        let toneRows =
            [ for tone, idle in ToneMap.toList palette.Tones do
                  [ TextSource.Literal(ToneMap.toneSlug tone)
                    TextSource.Literal idle.SubtleBg
                    TextSource.Literal idle.Fg
                    TextSource.Literal(fmtRatio idle.Fg palette.Baselines.SurfaceBg)
                    TextSource.Literal idle.SolidBg
                    TextSource.Literal idle.OnSolid
                    TextSource.Literal(fmtRatio idle.OnSolid idle.SolidBg) ] ]

        Fuaran.box
            (idPrefix + "studio-tab-surfaces")
            { Defaults.box with
                Layout = BoxLayout.Flex(Orientation.Vertical, false, None)
                Children =
                    [ Fuaran.heading
                          (idPrefix + "studio-surfaces-heading")
                          { Defaults.heading with
                              Level = 2
                              Text = TextSource.Literal "Surface & Token Inspector" }
                      Fuaran.form
                          (idPrefix + "studio-surface-controls")
                          { Defaults.form with
                              SubmitLabel = TextSource.Literal "Inspect Light Canvas"
                              OnSubmit = Action.dispatch (StudioMsg.SetInspectedSurface ConcreteSurface.Canvas)
                              Fields =
                                  [ { Defaults.formField with
                                        Id = (idPrefix + "studio-preview-mode")
                                        Label = TextSource.Literal "Theme mode"
                                        Kind =
                                            FormFieldKind.segmentedChoiceControl (
                                                Binding.Static(Some modeOpts),
                                                Binding.Static(Some(ThemeMode.toString model.PreviewMode)),
                                                (fun vOpt ->
                                                    let m =
                                                        vOpt
                                                        |> Option.bind ThemeMode.tryParse
                                                        |> Option.defaultValue ThemeMode.Light

                                                    Action.dispatch (StudioMsg.SetPreviewMode m)),
                                                Orientation.Horizontal
                                            ) }
                                    { Defaults.formField with
                                        Id = (idPrefix + "studio-inspected-surface")
                                        Label = TextSource.Literal "Concrete surface layer"
                                        Kind =
                                            FormFieldKind.segmentedChoiceControl (
                                                Binding.Static(Some surfOpts),
                                                Binding.Static(Some(ConcreteSurface.toString model.InspectedSurface)),
                                                (fun vOpt ->
                                                    let s =
                                                        vOpt
                                                        |> Option.bind ConcreteSurface.tryParse
                                                        |> Option.defaultValue ConcreteSurface.Canvas

                                                    Action.dispatch (StudioMsg.SetInspectedSurface s)),
                                                Orientation.Horizontal
                                            ) } ] }
                      Fuaran.badge
                          (idPrefix + "studio-surface-polarity-badge")
                          { Defaults.badge with
                              Label =
                                  TextSource.Literal(
                                      sprintf
                                          "%s.%s — %s"
                                          (ThemeMode.toString model.PreviewMode)
                                          (ConcreteSurface.toString model.InspectedSurface)
                                          (SurfacePolarity.toString palette.Polarity)
                                  ) }
                      |> Node.withTone ToneVariant.Info
                      Fuaran.table
                          (idPrefix + "studio-baselines-table")
                          { Defaults.table with
                              Headers =
                                  [ TextSource.Literal "Baseline slot"
                                    TextSource.Literal "Resolved hex"
                                    TextSource.Literal "Simulated"
                                    TextSource.Literal "Contrast vs surface" ]
                              Rows = baselineRows }
                      Fuaran.table
                          (idPrefix + "studio-tones-table")
                          { Defaults.table with
                              Headers =
                                  [ TextSource.Literal "Tone"
                                    TextSource.Literal "SubtleBg"
                                    TextSource.Literal "Fg"
                                    TextSource.Literal "Fg vs Bg"
                                    TextSource.Literal "SolidBg"
                                    TextSource.Literal "OnSolid"
                                    TextSource.Literal "OnSolid ratio" ]
                              Rows = toneRows } ] }

    let private viewContrastAndCvdTab (idPrefix: string) (model: StudioModel) : Node<StudioMsg> =
        let cvdOpts =
            [ opt "Normal" "Normal"
              opt "Protanopia" "Protanopia"
              opt "Deuteranopia" "Deuteranopia"
              opt "Tritanopia" "Tritanopia" ]

        let cvdValue =
            match model.CvdMode with
            | VisionMode.Normal -> "Normal"
            | VisionMode.Protanopia -> "Protanopia"
            | VisionMode.Deuteranopia -> "Deuteranopia"
            | VisionMode.Tritanopia -> "Tritanopia"

        let parseCvd =
            function
            | Some "Protanopia" -> VisionMode.Protanopia
            | Some "Deuteranopia" -> VisionMode.Deuteranopia
            | Some "Tritanopia" -> VisionMode.Tritanopia
            | _ -> VisionMode.Normal

        let canvas = model.Resolved.Light.Canvas

        let sepResult =
            Cvd.tryCheckBrandCriticalSeparationHex
                model.Brief.ContrastFloors.BrandCriticalMinDeltaE
                canvas.Tones.Brand.Fg
                canvas.Tones.Critical.Fg

        let sepCallout =
            match sepResult with
            | Ok sep when sep.Passed ->
                Fuaran.callout
                    (idPrefix + "studio-cvd-sep-callout")
                    { Defaults.callout with
                        Heading = Some(TextSource.Literal "Brand vs Critical separation passed")
                        Body =
                            TextSource.Literal(
                                sprintf
                                    "Normal DeltaE = %.1f, worst (%s) = %.1f >= %.1f."
                                    sep.NormalDeltaE
                                    (Cvd.modeName sep.WorstVisionMode)
                                    sep.WorstDeltaE
                                    sep.MinRequiredDeltaE
                            ) }
                |> Node.withTone ToneVariant.Success
            | Ok sep ->
                Fuaran.callout
                    (idPrefix + "studio-cvd-sep-callout")
                    { Defaults.callout with
                        Heading = Some(TextSource.Literal "Brand vs Critical perceptual warning")
                        Body =
                            TextSource.Literal(
                                sep.Diagnostic
                                |> Option.defaultValue "Brand and Critical fall below required separation."
                            ) }
                |> Node.withTone ToneVariant.Warning
            | Error e ->
                Fuaran.callout
                    (idPrefix + "studio-cvd-sep-callout")
                    { Defaults.callout with
                        Heading = Some(TextSource.Literal "Brand vs Critical audit error")
                        Body = TextSource.Literal e }
                |> Node.withTone ToneVariant.Critical

        let diagRows =
            if model.Diagnostics.IsEmpty then
                [ [ TextSource.Literal "ALL_GATES"
                    TextSource.Literal "Info"
                    TextSource.Literal "ResolvedTheme"
                    TextSource.Literal "All contrast, CVD, and chart checks passed with zero findings." ] ]
            else
                model.Diagnostics
                |> List.map (fun d ->
                    [ TextSource.Literal d.Code
                      TextSource.Literal(sprintf "%A" d.Severity)
                      TextSource.Literal d.Subject
                      TextSource.Literal d.Message ])

        let surfaceAuditRows =
            [ for mode in ThemeMode.all do
                  for surf in ConcreteSurface.all do
                      let p = ResolvedTheme.surfacePalette mode surf model.Resolved

                      [ TextSource.Literal(sprintf "%s.%s" (ThemeMode.toString mode) (ConcreteSurface.toString surf))
                        TextSource.Literal(fmtRatio p.Baselines.PrimaryInk p.Baselines.SurfaceBg)
                        TextSource.Literal(fmtRatio p.Tones.Brand.OnSolid p.Tones.Brand.SolidBg)
                        TextSource.Literal(fmtRatio p.Tones.Critical.OnSolid p.Tones.Critical.SolidBg)
                        TextSource.Literal(fmtRatio p.Baselines.FocusRingColor p.Baselines.SurfaceBg) ] ]

        Fuaran.box
            (idPrefix + "studio-tab-cvd")
            { Defaults.box with
                Layout = BoxLayout.Flex(Orientation.Vertical, false, None)
                Children =
                    [ Fuaran.heading
                          (idPrefix + "studio-cvd-heading")
                          { Defaults.heading with
                              Level = 2
                              Text = TextSource.Literal "Contrast & Machado (2009) CVD Audit" }
                      Fuaran.form
                          (idPrefix + "studio-cvd-form")
                          { Defaults.form with
                              SubmitLabel = TextSource.Literal "Reset to Normal vision"
                              OnSubmit = Action.dispatch (StudioMsg.SetCvdMode VisionMode.Normal)
                              Fields =
                                  [ { Defaults.formField with
                                        Id = (idPrefix + "studio-cvd-mode")
                                        Label = TextSource.Literal "Simulated colour vision"
                                        Kind =
                                            FormFieldKind.segmentedChoiceControl (
                                                Binding.Static(Some cvdOpts),
                                                Binding.Static(Some cvdValue),
                                                (parseCvd >> StudioMsg.SetCvdMode >> Action.dispatch),
                                                Orientation.Horizontal
                                            ) } ] }
                      sepCallout
                      Fuaran.table
                          (idPrefix + "studio-surface-audit-table")
                          { Defaults.table with
                              Headers =
                                  [ TextSource.Literal "Context"
                                    TextSource.Literal "PrimaryInk"
                                    TextSource.Literal "Brand OnSolid"
                                    TextSource.Literal "Critical OnSolid"
                                    TextSource.Literal "FocusRing" ]
                              Rows = surfaceAuditRows }
                      Fuaran.table
                          (idPrefix + "studio-diagnostics-table")
                          { Defaults.table with
                              Headers =
                                  [ TextSource.Literal "Code"
                                    TextSource.Literal "Severity"
                                    TextSource.Literal "Subject"
                                    TextSource.Literal "Message" ]
                              Rows = diagRows } ] }

    let private viewChartOptimiserTab (idPrefix: string) (model: StudioModel) : Node<StudioMsg> =
        let afterNorm, afterCvd, afterWorst, perms =
            match model.ChartOptimisation with
            | Some r ->
                r.MinAdjacentNormalDeltaE,
                r.MinAdjacentCvdDeltaE,
                r.MinAdjacentWorstVisionDeltaE,
                r.PermutationsEvaluated
            | None ->
                model.ChartBaselineNormalDeltaE,
                model.ChartBaselineCvdDeltaE,
                min model.ChartBaselineNormalDeltaE model.ChartBaselineCvdDeltaE,
                0

        let optimisedHex =
            model.ChartOptimisation
            |> Option.map _.OrderedHex
            |> Option.defaultValue model.ChartInputHex

        let comparisonRows =
            let len = min model.ChartInputHex.Length optimisedHex.Length
            let last = len - 1

            [ for i = 0 to last do
                  let bHex = model.ChartInputHex[i]
                  let aHex = optimisedHex[i]

                  [ TextSource.Literal(sprintf "S%d" (i + 1))
                    TextSource.Literal bHex
                    TextSource.Literal(simHex model.CvdMode bHex)
                    TextSource.Literal aHex
                    TextSource.Literal(simHex model.CvdMode aHex) ] ]

        let chartRows: Fuaran.UI.Types.Row list =
            [ Map.ofList [ "order", box "Input"; "minDeltaE", box model.ChartBaselineCvdDeltaE ]
              Map.ofList [ "order", box "Optimised"; "minDeltaE", box afterCvd ] ]

        Fuaran.box
            (idPrefix + "studio-tab-chart")
            { Defaults.box with
                Layout = BoxLayout.Flex(Orientation.Vertical, false, None)
                Children =
                    [ Fuaran.heading
                          (idPrefix + "studio-chart-heading")
                          { Defaults.heading with
                              Level = 2
                              Text = TextSource.Literal "8! Categorical Chart Order Optimiser" }
                      Fuaran.box
                          (idPrefix + "studio-chart-actions")
                          { Defaults.box with
                              Layout = BoxLayout.Flex(Orientation.Horizontal, true, None)
                              Children =
                                  [ Fuaran.primaryButton
                                        (idPrefix + "studio-chart-optimise-btn")
                                        { Defaults.button with
                                            Label = TextSource.Literal "Apply 8! Optimal Order"
                                            OnClick = Some(Action.dispatch StudioMsg.OptimiseChartOrder) }
                                    Fuaran.secondaryButton
                                        (idPrefix + "studio-chart-reset-btn")
                                        { Defaults.button with
                                            Label = TextSource.Literal "Reset Grammar Order"
                                            OnClick = Some(Action.dispatch StudioMsg.ResetChartOrder) } ] }
                      Fuaran.box
                          (idPrefix + "studio-chart-metrics")
                          { Defaults.box with
                              Layout = BoxLayout.Grid(3, None, None)
                              Children =
                                  [ Fuaran.metric
                                        (idPrefix + "studio-chart-before-cvd")
                                        { Defaults.metric with
                                            Label = TextSource.Literal "Before min adj CVD DeltaE"
                                            Value = Binding.Static(Some model.ChartBaselineCvdDeltaE)
                                            Format = CellFormat.Number(Some 1, None) }
                                    Fuaran.metric
                                        (idPrefix + "studio-chart-after-cvd")
                                        { Defaults.metric with
                                            Label = TextSource.Literal "Optimal min adj CVD DeltaE"
                                            Value = Binding.Static(Some afterCvd)
                                            Format = CellFormat.Number(Some 1, None) }
                                    Fuaran.metric
                                        (idPrefix + "studio-chart-perms")
                                        { Defaults.metric with
                                            Label = TextSource.Literal "Permutations evaluated"
                                            Value = Binding.Static(Some(float perms))
                                            Format = CellFormat.Number(Some 0, None) } ] }
                      Fuaran.factSpec
                          (idPrefix + "studio-chart-normal-summary")
                          { Defaults.fact with
                              Label = TextSource.Literal "Normal adjacent min DeltaE (before -> optimal)"
                              Value =
                                  TextSource.Literal(
                                      sprintf
                                          "%.1f -> %.1f (worst vision %.1f)"
                                          model.ChartBaselineNormalDeltaE
                                          afterNorm
                                          afterWorst
                                  ) }
                      Fuaran.chart
                          (idPrefix + "studio-chart-comparison-bar")
                          { Defaults.chart with
                              Kind = ChartKind.Bar
                              Source = Binding.Static(Some(List.toSeq chartRows))
                              XField = "order"
                              YFields = [ "minDeltaE" ]
                              Title = Some(TextSource.Literal "Minimum adjacent CVD DeltaE * 100") }
                      Fuaran.table
                          (idPrefix + "studio-chart-slots-table")
                          { Defaults.table with
                              Headers =
                                  [ TextSource.Literal "Slot"
                                    TextSource.Literal "Before hex"
                                    TextSource.Literal "Before CVD"
                                    TextSource.Literal "Optimal hex"
                                    TextSource.Literal "Optimal CVD" ]
                              Rows = comparisonRows } ] }

    let private viewSpecimensTab (idPrefix: string) (model: StudioModel) : Node<StudioMsg> =
        let sampleSeriesRows: Fuaran.UI.Types.Row list =
            [ Map.ofList [ "quarter", box "Q1"; "revenue", box 118.4; "margin", box 24.1 ]
              Map.ofList [ "quarter", box "Q2"; "revenue", box 131.0; "margin", box 26.3 ]
              Map.ofList [ "quarter", box "Q3"; "revenue", box 126.7; "margin", box 25.4 ]
              Map.ofList [ "quarter", box "Q4"; "revenue", box 149.2; "margin", box 28.8 ] ]

        let extraPanels =
            model.ExtraSpecimens
            |> List.mapi (fun idx (title, buildNode) ->
                Fuaran.box
                    (idPrefix + sprintf "studio-extra-specimen-%d" idx)
                    { Defaults.box with
                        Layout = BoxLayout.Flex(Orientation.Vertical, false, None)
                        Heading = Some(TextSource.Literal title)
                        Children = [ buildNode model ] })

        let staticPanels =
            model.StaticSpecimens
            |> List.mapi (fun idx (title, staticNode) ->
                Fuaran.box
                    (idPrefix + sprintf "studio-static-specimen-%d" idx)
                    { Defaults.box with
                        Layout = BoxLayout.Flex(Orientation.Vertical, false, None)
                        Heading = Some(TextSource.Literal title)
                        Children = [ Node.mapMsg (fun () -> StudioMsg.NoOp) staticNode ] })

        Fuaran.box
            (idPrefix + "studio-tab-specimens")
            { Defaults.box with
                Layout = BoxLayout.Flex(Orientation.Vertical, false, None)
                Children =
                    [ Fuaran.heading
                          (idPrefix + "studio-specimens-heading")
                          { Defaults.heading with
                              Level = 2
                              Text = TextSource.Literal "Analytical Specimen Preview" }
                      Fuaran.box
                          (idPrefix + "studio-specimen-actions")
                          { Defaults.box with
                              Layout = BoxLayout.Flex(Orientation.Horizontal, true, None)
                              Children =
                                  [ Fuaran.primaryButton
                                        (idPrefix + "studio-specimen-primary-btn")
                                        { Defaults.button with
                                            Label = TextSource.Literal "Primary action"
                                            OnClick = Some(Action.dispatch StudioMsg.NoOp) }
                                    Fuaran.secondaryButton
                                        (idPrefix + "studio-specimen-secondary-btn")
                                        { Defaults.button with
                                            Label = TextSource.Literal "Secondary action"
                                            OnClick = Some(Action.dispatch StudioMsg.NoOp) }
                                    Fuaran.destructiveButton
                                        (idPrefix + "studio-specimen-critical-btn")
                                        { Defaults.button with
                                            Label = TextSource.Literal "Destructive action"
                                            OnClick = Some(Action.dispatch StudioMsg.NoOp) } ] }
                      Fuaran.box
                          (idPrefix + "studio-specimen-kpis")
                          { Defaults.box with
                              Layout = BoxLayout.Grid(3, None, None)
                              Children =
                                  [ Fuaran.metric
                                        (idPrefix + "studio-specimen-metric-rev")
                                        { Defaults.metric with
                                            Label = TextSource.Literal "Net Revenue"
                                            Value = Binding.Static(Some 149.2)
                                            Format = CellFormat.Currency("GBP", Some 1, None) }
                                    Fuaran.metric
                                        (idPrefix + "studio-specimen-metric-margin")
                                        { Defaults.metric with
                                            Label = TextSource.Literal "Operating Margin"
                                            Value = Binding.Static(Some 0.288)
                                            Format = CellFormat.Percent(Some 1, None) }
                                    Fuaran.factSpec
                                        (idPrefix + "studio-specimen-fact-sample")
                                        { Defaults.fact with
                                            Label = TextSource.Literal "Sample window"
                                            Value = TextSource.Literal "156 ISO weeks (verified)" } ] }
                      Fuaran.callout
                          (idPrefix + "studio-specimen-callout")
                          { Defaults.callout with
                              Heading = Some(TextSource.Literal "Diagnostic Notice")
                              Body =
                                  TextSource.Literal
                                      "Specimen surface contrasts and OnSolid inks follow the active compiled theme." }
                      |> Node.withTone ToneVariant.Warning
                      Fuaran.chart
                          (idPrefix + "studio-specimen-chart")
                          { Defaults.chart with
                              Kind = ChartKind.Line
                              Source = Binding.Static(Some(List.toSeq sampleSeriesRows))
                              XField = "quarter"
                              YFields = [ "revenue"; "margin" ]
                              Title = Some(TextSource.Literal "Quarterly Revenue & Margin") }
                      Fuaran.table
                          (idPrefix + "studio-specimen-table")
                          { Defaults.table with
                              Headers =
                                  [ TextSource.Literal "Quarter"
                                    TextSource.Literal "Revenue"
                                    TextSource.Literal "Margin" ]
                              Rows =
                                  [ [ TextSource.Literal "Q1"
                                      TextSource.Literal "118.4"
                                      TextSource.Literal "24.1%" ]
                                    [ TextSource.Literal "Q2"
                                      TextSource.Literal "131.0"
                                      TextSource.Literal "26.3%" ]
                                    [ TextSource.Literal "Q3"
                                      TextSource.Literal "126.7"
                                      TextSource.Literal "25.4%" ]
                                    [ TextSource.Literal "Q4"
                                      TextSource.Literal "149.2"
                                      TextSource.Literal "28.8%" ] ] }
                      yield! extraPanels
                      yield! staticPanels ] }

    let private viewJsonTab (idPrefix: string) (model: StudioModel) : Node<StudioMsg> =
        let cssPreview = Compiler.emitCss model.Resolved

        let statusTone, statusHeading, statusBody =
            match model.ImportStatus with
            | Some status -> ToneVariant.Info, "JSON Import / Export", status
            | None ->
                ToneVariant.Default,
                "Data-only JSON boundary",
                "All DesignLanguageSpec, ChromaticBrief, and ThemeSpecification JSON payloads are validated under WIRE_FORMAT section 21.1 limits."

        Fuaran.box
            (idPrefix + "studio-tab-json")
            { Defaults.box with
                Layout = BoxLayout.Flex(Orientation.Vertical, false, None)
                Children =
                    [ Fuaran.heading
                          (idPrefix + "studio-json-heading")
                          { Defaults.heading with
                              Level = 2
                              Text = TextSource.Literal "Data-only Grammar, Brief & ThemeSpecification JSON" }
                      (Fuaran.callout
                          (idPrefix + "studio-import-status-callout")
                          { Defaults.callout with
                              Heading = Some(TextSource.Literal statusHeading)
                              Body = TextSource.Literal statusBody }
                       |> Node.withTone statusTone)
                      Fuaran.form
                          (idPrefix + "studio-json-recipe-form")
                          { Defaults.form with
                              SubmitLabel = TextSource.Literal "Import DesignRecipe JSON (or DTCG $extensions)"
                              OnSubmit = Action.dispatch StudioMsg.ImportRecipeJson
                              Fields =
                                  [ { Defaults.formField with
                                        Id = (idPrefix + "studio-recipe-json-input")
                                        Label = TextSource.Literal "DesignRecipe v1 JSON (WIRE_FORMAT §21.1 <= 16 KB)"
                                        Kind =
                                            FormFieldKind.textAreaControl (
                                                Binding.Static(Some model.RecipeImportText),
                                                6,
                                                (StudioMsg.UpdateRecipeImportText >> Action.dispatch)
                                            ) } ] }
                      Fuaran.form
                          (idPrefix + "studio-studio-fragment-form")
                          { Defaults.form with
                              SubmitLabel = TextSource.Literal "Load ?studio= session URL fragment"
                              OnSubmit = Action.dispatch StudioMsg.ImportStudioFragment
                              Fields =
                                  [ { Defaults.formField with
                                        Id = (idPrefix + "studio-fragment-input")
                                        Label = TextSource.Literal "Shareable ?studio=v1.<preset>.<delta> URL fragment"
                                        Kind =
                                            FormFieldKind.textAreaControl (
                                                Binding.Static(Some model.StudioFragmentImportText),
                                                2,
                                                (StudioMsg.UpdateStudioFragmentImportText >> Action.dispatch)
                                            ) } ] }
                      Fuaran.form
                          (idPrefix + "studio-json-grammar-form")
                          { Defaults.form with
                              SubmitLabel = TextSource.Literal "Import DesignLanguageSpec JSON"
                              OnSubmit = Action.dispatch StudioMsg.ImportGrammarJson
                              Fields =
                                  [ { Defaults.formField with
                                        Id = (idPrefix + "studio-grammar-json-input")
                                        Label = TextSource.Literal "DesignLanguageSpec JSON (*.design-language.json)"
                                        Kind =
                                            FormFieldKind.textAreaControl (
                                                Binding.Static(Some model.GrammarImportText),
                                                6,
                                                (StudioMsg.UpdateGrammarImportText >> Action.dispatch)
                                            ) } ] }
                      Fuaran.form
                          (idPrefix + "studio-json-brief-form")
                          { Defaults.form with
                              SubmitLabel = TextSource.Literal "Import ChromaticBrief JSON"
                              OnSubmit = Action.dispatch StudioMsg.ImportBriefJson
                              Fields =
                                  [ { Defaults.formField with
                                        Id = (idPrefix + "studio-brief-json-input")
                                        Label = TextSource.Literal "ChromaticBrief JSON (*.brief.json)"
                                        Kind =
                                            FormFieldKind.textAreaControl (
                                                Binding.Static(Some model.BriefImportText),
                                                6,
                                                (StudioMsg.UpdateBriefImportText >> Action.dispatch)
                                            ) } ] }
                      Fuaran.form
                          (idPrefix + "studio-json-spec-form")
                          { Defaults.form with
                              SubmitLabel = TextSource.Literal "Resolve ThemeSpecification JSON"
                              OnSubmit = Action.dispatch StudioMsg.ImportSpecJson
                              Fields =
                                  [ { Defaults.formField with
                                        Id = (idPrefix + "studio-spec-json-input")
                                        Label = TextSource.Literal "ThemeSpecification JSON (*.theme-spec.json)"
                                        Kind =
                                            FormFieldKind.textAreaControl (
                                                Binding.Static(Some model.SpecImportText),
                                                6,
                                                (StudioMsg.UpdateSpecImportText >> Action.dispatch)
                                            ) } ] }
                      Fuaran.codeBlock (idPrefix + "studio-css-export-block") "css" cssPreview ] }

    /// Render the workbench tree for `model` with `idPrefix` in front of every id in it,
    /// node and form field alike, so two copies on one page share none. An empty prefix
    /// renders exactly the ids `view` does.
    let viewWithIdPrefix (idPrefix: string) (model: StudioModel) : Node<StudioMsg> =
        let grammar = activeGrammar model

        let tabHeaders =
            StudioTab.all
            |> List.map (fun t ->
                { Defaults.tabHeader with
                    Label = TextSource.Literal(StudioTab.label t) })

        let errorBannerOpt =
            model.CompileError
            |> Option.map (fun err ->
                Fuaran.callout
                    (idPrefix + "studio-compile-error")
                    { Defaults.callout with
                        Heading = Some(TextSource.Literal "Compilation Error")
                        Body = TextSource.Literal err }
                |> Node.withTone ToneVariant.Critical)

        Fuaran.box
            (idPrefix + "studio-root")
            { Defaults.box with
                Layout = BoxLayout.Flex(Orientation.Vertical, false, None)
                Children =
                    [ Fuaran.box
                          (idPrefix + "studio-header")
                          { Defaults.box with
                              Layout = BoxLayout.Flex(Orientation.Vertical, false, None)
                              Children =
                                  [ Fuaran.heading
                                        (idPrefix + "studio-title")
                                        { Defaults.heading with
                                            Level = 1
                                            Text = TextSource.Literal "Fuaran UI Design Studio" }
                                    |> Node.withVoice FontVoice.Display
                                    Fuaran.text
                                        (idPrefix + "studio-subtitle")
                                        (sprintf
                                            "Active grammar: %s (%s v%s) · Preset: %s · Brief: %s"
                                            grammar.Name
                                            grammar.Id
                                            grammar.Version
                                            (model.SelectedPresetId |> Option.defaultValue "custom")
                                            model.Brief.Name)
                                    |> Node.withTone ToneVariant.Subdued ] }
                      yield! Option.toList errorBannerOpt
                      Fuaran.tabs
                          (idPrefix + "studio-tabs")
                          { Defaults.tabs with
                              ActiveIndex = Binding.Static(Some(StudioTab.toIndex model.ActiveTab))
                              OnSelect = Some(StudioMsg.SelectTabIndex >> Action.dispatch)
                              TabHeaders = Some tabHeaders
                              Children =
                                  [ viewIdentityTab idPrefix model grammar
                                    viewSurfacesTab idPrefix model
                                    viewContrastAndCvdTab idPrefix model
                                    viewChartOptimiserTab idPrefix model
                                    viewSpecimensTab idPrefix model
                                    viewJsonTab idPrefix model ] } ] }

    /// Render the pure Fuaran-UI MVU workbench tree for `model`. Its ids are fixed, so a
    /// page holding two copies uses `viewWithIdPrefix` with a different prefix for each.
    let view (model: StudioModel) : Node<StudioMsg> = viewWithIdPrefix "" model
