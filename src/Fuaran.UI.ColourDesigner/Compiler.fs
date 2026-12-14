namespace Fuaran.UI.ColourDesigner

#nowarn "3261"

open Fuaran.Core
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.ThemeManifest

/// Severity classification of a compiler or invariant diagnostic.
[<RequireQualifiedAccess>]
type DiagnosticSeverity =
    | Info
    | Warning
    | Error

/// Structured compiler or perceptual-verification diagnostic.
type CompileDiagnostic =
    { Code: string
      Severity: DiagnosticSeverity
      Subject: string
      Message: string }

/// Typed failure returned by `Compiler.compileBrief`, `resolveSpecification`, or `patchSpecification`.
[<RequireQualifiedAccess>]
type CompileError =
    | DesignLanguageMismatch of expectedId: string * actualId: string
    | InvalidBrief of string
    | AliasFailure of AliasError
    | UnsatisfiableColour of slot: string * details: UnsatisfiableConstraint
    | MalformedSpecification of string
    | UnsafeStylesheetToken of slot: string * reason: string

/// Targeted edit operation applied to a `ThemeSpecification` by AI tools or the interactive Studio.
[<RequireQualifiedAccess>]
type SpecPatchOp =
    | SetToken of name: string * tokenType: string * value: string * description: string option
    | RemoveToken of name: string
    | SetComponentOverride of ComponentStyleOverride
    | ClearComponentOverrides of nodeKind: string option
    | SetAutoBoxSurface of boxRole: DesignerBoxRole * surface: ConcreteSurface option
    | SetDesignerInvariant of WeightedDesignerInvariant

/// One token-level change inside a `ThemeSpecification` diff.
type TokenDiffEntry =
    { TokenName: string
      PreviousValue: string option
      CurrentValue: string option }

/// One concrete colour change on a resolved `(ThemeMode, ConcreteSurface)` CSS slot, including OKLab `DeltaE * 100`.
type ResolvedSlotChange =
    { Mode: ThemeMode
      Surface: ConcreteSurface
      CssVar: string
      BeforeHex: string
      AfterHex: string
      DeltaE: float }

/// Structured semantic diff report produced by `Compiler.patchSpecification` for inspectable AI and Studio edits.
type SemanticDiffSummary =
    { TokenChanges: TokenDiffEntry list
      ResolvedColourChanges: ResolvedSlotChange list
      ScaleChanges: (string * string * string) list
      AffectedSurfaces: (ThemeMode * ConcreteSurface) list
      AffectedFamilies: string list
      MaxDeltaE: float
      SummaryText: string }

/// Options controlling v1 `ThemeManifest` projection from a `ResolvedTheme`.
type ManifestProjectionOptions =
    {
        /// When `true`, includes `tone.brand.on-solid` and `tone.critical.on-solid` (§1.4b hooks consumed by `ThemeBridge`,
        /// bringing total contract stems to 162). Defaults to `false` (160 `Theme.toCssVariables` stems) so downstream
        /// strict stem-snapshot validators accept the manifest without stray-token refusals.
        IncludeOnSolidHooks: bool
        /// When `true`, includes `typography.voice.{display,sans,mono}` font-family tokens outside the `font-weight` family.
        IncludeTypographyVoices: bool
    }

/// Options controlling sparse `.fuaran-surface-*` and dark-mode CSS custom-property emission.
type CssEmitOptions =
    { IncludeDarkModeSelector: bool
      IncludePrefersColorSchemeMedia: bool
      IncludeExplicitCanvasScope: bool }

/// Deterministic `ChromaticBrief -> ThemeSpecification -> ResolvedTheme` compiler, verifier, patcher, and projector.
module Compiler =

    /// Default v1 `ThemeManifest` projection options (160 strict `Theme.toCssVariables` stems + typography voices).
    let defaultManifestOptions: ManifestProjectionOptions =
        { IncludeOnSolidHooks = false
          IncludeTypographyVoices = true }

    /// Default CSS emission options (`:root` + sparse `.fuaran-surface-*` scopes + `.dark` and `@media (prefers-color-scheme: dark)`).
    let defaultCssOptions: CssEmitOptions =
        { IncludeDarkModeSelector = true
          IncludePrefersColorSchemeMedia = true
          IncludeExplicitCanvasScope = false }

    /// Format a `CompileError` as a human-readable diagnostic sentence.
    let describeError (err: CompileError) : string =
        match err with
        | CompileError.DesignLanguageMismatch(expected, actual) ->
            sprintf "Brief targets design language '%s', but compiler received '%s'." actual expected
        | CompileError.InvalidBrief msg -> sprintf "Invalid chromatic brief: %s" msg
        | CompileError.AliasFailure ae -> AliasError.describe ae
        | CompileError.UnsatisfiableColour(slot, u) -> sprintf "Unsatisfiable colour slot '%s': %s" slot u.Reason
        | CompileError.MalformedSpecification msg -> sprintf "Malformed theme specification: %s" msg
        | CompileError.UnsafeStylesheetToken(slot, reason) -> sprintf "Unsafe stylesheet value on '%s': %s" slot reason

    let private clamp01 (x: float) : float = max 0.0 (min 1.0 x)

    let private parseSrgbOrBlack (hex: string) : Srgb =
        Oklch.tryParseHex hex |> Option.defaultValue { R = 0.0; G = 0.0; B = 0.0 }

    let private shiftLightness (deltaL: float) (chromaScale: float) (hex: string) : string =
        match Oklch.tryFromHex hex with
        | None -> hex
        | Some lch ->
            Gamut.toHex
                { L = clamp01 (lch.L + deltaL)
                  C = max 0.0 (lch.C * chromaScale)
                  H = lch.H }

    let private solveWithRelaxation
        (diagnostics: ResizeArray<CompileDiagnostic>)
        (slotName: string)
        (preferred: Oklch)
        (lEnv: LightnessEnvelope)
        (cEnv: ChromaEnvelope)
        (targets: ContrastTarget list)
        : Result<string, CompileError> =
        match ContrastSolver.solve preferred lEnv cEnv targets with
        | Ok solved -> Ok solved.Hex
        | Error _ ->
            let wideL: LightnessEnvelope = { Min = 0.0; Max = 1.0 }
            let wideC: ChromaEnvelope = { Min = 0.0; Max = max 0.35 cEnv.Max }

            match ContrastSolver.solve preferred wideL wideC targets with
            | Ok solved ->
                diagnostics.Add
                    { Code = "ENVELOPE_RELAXED"
                      Severity = DiagnosticSeverity.Info
                      Subject = slotName
                      Message =
                        sprintf
                            "Relaxed perceptual envelope on '%s' to %s so all WCAG contrast targets pass."
                            slotName
                            solved.Hex }

                Ok solved.Hex
            | Error unsat -> Error(CompileError.UnsatisfiableColour(slotName, unsat))

    let private solveBestEffortHex
        (preferred: Oklch)
        (lEnv: LightnessEnvelope)
        (cEnv: ChromaEnvelope)
        (targets: ContrastTarget list)
        : string =
        match ContrastSolver.solve preferred lEnv cEnv targets with
        | Ok solved -> solved.Hex
        | Error fb ->
            match
                ContrastSolver.solve preferred { Min = 0.0; Max = 1.0 } { Min = 0.0; Max = max 0.35 cEnv.Max } targets
            with
            | Ok solved -> solved.Hex
            | Error wideFb ->
                if wideFb.BestWorstRatio >= fb.BestWorstRatio then
                    wideFb.BestCandidateHex
                else
                    fb.BestCandidateHex

    let private solveOnSolidHex
        (diagnostics: ResizeArray<CompileDiagnostic>)
        (slotName: string)
        (paperTemp: float)
        (solidBgHex: string)
        (requiredRatio: float)
        : Result<string, CompileError> =
        let solidLch =
            Oklch.tryFromHex solidBgHex
            |> Option.defaultValue { L = 0.45; C = 0.12; H = 250.0 }

        let warmChroma = if paperTemp > 0.1 then 0.006 else 0.0
        let lightPref = { L = 1.0; C = warmChroma; H = 85.0 }
        let darkPref = { L = 0.10; C = 0.006; H = solidLch.H }

        let target =
            [ { BackgroundHex = solidBgHex
                MinRatio = requiredRatio } ]

        let lightAttempt =
            ContrastSolver.solve lightPref { Min = 0.90; Max = 1.0 } { Min = 0.0; Max = 0.015 } target

        let darkAttempt =
            ContrastSolver.solve darkPref { Min = 0.0; Max = 0.22 } { Min = 0.0; Max = 0.02 } target

        match lightAttempt, darkAttempt with
        | Ok l, Ok d ->
            let lRatio = Oklch.tryContrastRatioHex l.Hex solidBgHex |> Option.defaultValue 1.0
            let dRatio = Oklch.tryContrastRatioHex d.Hex solidBgHex |> Option.defaultValue 1.0

            if solidLch.L <= 0.62 && lRatio >= requiredRatio then
                Ok l.Hex
            elif dRatio >= lRatio then
                Ok d.Hex
            else
                Ok l.Hex
        | Ok l, Error _ -> Ok l.Hex
        | Error _, Ok d -> Ok d.Hex
        | Error _, Error _ ->
            // Fall back to pure white or pure black if either satisfies requiredRatio.
            let whiteRatio =
                Oklch.tryContrastRatioHex "#ffffff" solidBgHex |> Option.defaultValue 1.0

            let blackRatio =
                Oklch.tryContrastRatioHex "#000000" solidBgHex |> Option.defaultValue 1.0

            if whiteRatio >= requiredRatio && whiteRatio >= blackRatio then
                diagnostics.Add
                    { Code = "ONSOLID_EXTREME_POLE"
                      Severity = DiagnosticSeverity.Info
                      Subject = slotName
                      Message =
                        sprintf
                            "Used pure #ffffff on '%s' (%s) to satisfy %.2f:1 contrast."
                            slotName
                            solidBgHex
                            requiredRatio }

                Ok "#ffffff"
            elif blackRatio >= requiredRatio then
                diagnostics.Add
                    { Code = "ONSOLID_EXTREME_POLE"
                      Severity = DiagnosticSeverity.Info
                      Subject = slotName
                      Message =
                        sprintf
                            "Used pure #000000 on '%s' (%s) to satisfy %.2f:1 contrast."
                            slotName
                            solidBgHex
                            requiredRatio }

                Ok "#000000"
            else
                solveWithRelaxation
                    diagnostics
                    slotName
                    (if whiteRatio >= blackRatio then lightPref else darkPref)
                    { Min = 0.0; Max = 1.0 }
                    { Min = 0.0; Max = 0.02 }
                    target

    // Token naming helpers inside ThemeSpecification.
    let private surfacePrefix (mode: ThemeMode) (surface: ConcreteSurface) : string =
        sprintf "%s.%s" (ThemeMode.slug mode) (ConcreteSurface.cssSlug surface)

    /// Verify a `ResolvedTheme` against all built-in contrast/chart gates, `ManifestInvariants`, and `DesignerInvariants`.
    let verifyResolvedTheme (theme: ResolvedTheme) : CompileDiagnostic list =
        let diags = ResizeArray<CompileDiagnostic>()

        // 1. Check OnSolid >= 4.5:1 and FocusRing >= 3.0:1 across all 2 modes * 5 surfaces.
        for mode in ThemeMode.all do
            let modeMap =
                match mode with
                | ThemeMode.Light -> theme.Light
                | ThemeMode.Dark -> theme.Dark

            for surf, pal in SurfaceMap.toList modeMap do
                let ctx = sprintf "%s.%s" (ThemeMode.slug mode) (ConcreteSurface.cssSlug surf)

                match Oklch.tryContrastRatioHex pal.Baselines.PrimaryInk pal.Baselines.SurfaceBg with
                | Some r when r < 4.5 - 1e-3 ->
                    diags.Add
                        { Code = "SURFACE_PRIMARY_INK_CONTRAST"
                          Severity = DiagnosticSeverity.Error
                          Subject = ctx + ".surface.primary-ink"
                          Message =
                            sprintf
                                "Primary ink %s against %s achieves %.2f:1 (below 4.50:1)."
                                pal.Baselines.PrimaryInk
                                pal.Baselines.SurfaceBg
                                r }
                | _ -> ()

                match Oklch.tryContrastRatioHex pal.Baselines.FocusRingColor pal.Baselines.SurfaceBg with
                | Some r when r < 3.0 - 1e-3 ->
                    diags.Add
                        { Code = "FOCUS_RING_CONTRAST"
                          Severity = DiagnosticSeverity.Warning
                          Subject = ctx + ".surface.focus-ring-color"
                          Message =
                            sprintf
                                "Focus ring %s against %s achieves %.2f:1 (below 3.00:1 non-text floor)."
                                pal.Baselines.FocusRingColor
                                pal.Baselines.SurfaceBg
                                r }
                | _ -> ()

                for tone, idle in ToneMap.toList pal.Tones do
                    let tSlug = ToneMap.toneSlug tone

                    match Oklch.tryContrastRatioHex idle.OnSolid idle.SolidBg with
                    | Some r when r < 4.5 - 1e-3 ->
                        diags.Add
                            { Code = "ONSOLID_CONTRAST_BREACH"
                              Severity = DiagnosticSeverity.Error
                              Subject = sprintf "%s.tone.%s.on-solid" ctx tSlug
                              Message =
                                sprintf
                                    "OnSolid %s against SolidBg %s achieves %.2f:1 (below 4.50:1)."
                                    idle.OnSolid
                                    idle.SolidBg
                                    r }
                    | _ -> ()

                // Check secondary Accent token contrast floors on this surface.
                match Oklch.tryContrastRatioHex pal.Accent.Fg pal.Baselines.SurfaceBg with
                | Some r when r < 4.5 - 1e-3 ->
                    diags.Add
                        { Code = "ACCENT_FG_CONTRAST_BREACH"
                          Severity = DiagnosticSeverity.Error
                          Subject = ctx + ".accent.fg"
                          Message =
                            sprintf
                                "Accent Fg %s against SurfaceBg %s achieves %.2f:1 (below 4.50:1)."
                                pal.Accent.Fg
                                pal.Baselines.SurfaceBg
                                r }
                | _ -> ()

                match Oklch.tryContrastRatioHex pal.Accent.Fg pal.Accent.SubtleBg with
                | Some r when r < 4.5 - 1e-3 ->
                    diags.Add
                        { Code = "ACCENT_FG_CONTRAST_BREACH"
                          Severity = DiagnosticSeverity.Error
                          Subject = ctx + ".accent.fg"
                          Message =
                            sprintf
                                "Accent Fg %s against SubtleBg %s achieves %.2f:1 (below 4.50:1)."
                                pal.Accent.Fg
                                pal.Accent.SubtleBg
                                r }
                | _ -> ()

                match Oklch.tryContrastRatioHex pal.Accent.OnSolid pal.Accent.SolidBg with
                | Some r when r < 4.5 - 1e-3 ->
                    diags.Add
                        { Code = "ACCENT_ONSOLID_CONTRAST_BREACH"
                          Severity = DiagnosticSeverity.Error
                          Subject = ctx + ".accent.on-solid"
                          Message =
                            sprintf
                                "Accent OnSolid %s against SolidBg %s achieves %.2f:1 (below 4.50:1)."
                                pal.Accent.OnSolid
                                pal.Accent.SolidBg
                                r }
                | _ -> ()

                match Oklch.tryContrastRatioHex pal.Accent.Graphical pal.Baselines.SurfaceBg with
                | Some r when r < 3.0 - 1e-3 ->
                    diags.Add
                        { Code = "ACCENT_GRAPHICAL_CONTRAST_BREACH"
                          Severity = DiagnosticSeverity.Error
                          Subject = ctx + ".accent.graphical"
                          Message =
                            sprintf
                                "Accent Graphical %s against SurfaceBg %s achieves %.2f:1 (below 3.00:1)."
                                pal.Accent.Graphical
                                pal.Baselines.SurfaceBg
                                r }
                | _ -> ()

                match Oklch.tryContrastRatioHex pal.Accent.OutlineBorder pal.Baselines.SurfaceBg with
                | Some r when r < 3.0 - 1e-3 ->
                    diags.Add
                        { Code = "ACCENT_BORDER_CONTRAST_BREACH"
                          Severity = DiagnosticSeverity.Error
                          Subject = ctx + ".accent.outline-border"
                          Message =
                            sprintf
                                "Accent OutlineBorder %s against SurfaceBg %s achieves %.2f:1 (below 3.00:1)."
                                pal.Accent.OutlineBorder
                                pal.Baselines.SurfaceBg
                                r }
                | _ -> ()

        // 1b. Check 7 CodeSyntax foreground tokens >= 4.5:1 against CodeSyntax.Bg in Light and Dark.
        for mode in ThemeMode.all do
            let syn = ResolvedTheme.codeSyntax mode theme
            let mSlug = ThemeMode.slug mode

            let codeSlots =
                [ "fg", syn.Fg
                  "keyword", syn.Keyword
                  "string", syn.String
                  "number", syn.Number
                  "comment", syn.Comment
                  "type", syn.Type
                  "punctuation", syn.Punctuation ]

            for slotName, slotHex in codeSlots do
                match Oklch.tryContrastRatioHex slotHex syn.Bg with
                | Some r when r < 4.5 - 1e-3 ->
                    diags.Add
                        { Code = "CODE_SYNTAX_CONTRAST_BREACH"
                          Severity = DiagnosticSeverity.Error
                          Subject = sprintf "%s.code.%s" mSlug slotName
                          Message =
                            sprintf
                                "Code syntax token %s (%s) against code-bg %s achieves %.2f:1 (below 4.50:1)."
                                slotName
                                slotHex
                                syn.Bg
                                r }
                | _ -> ()

        // 2. Check categorical chart palette and sequential/diverging heatmap ramps.
        let chartTokens: ChartTokens =
            { Series = theme.Scale.ChartSeriesHex |> List.map ColorVar.Hex
              Positive = ColorVar.Hex theme.Scale.ChartPositiveHex
              Negative = ColorVar.Hex theme.Scale.ChartNegativeHex
              Neutral = ColorVar.Hex theme.Scale.ChartNeutralHex }

        for f in ChartPalette.validate chartTokens do
            diags.Add
                { Code = "CHART_PALETTE_GATE"
                  Severity = DiagnosticSeverity.Error
                  Subject = "chart.series"
                  Message = ChartPalette.describe f }

        if not theme.SequentialRampHex.IsEmpty then
            for f in ChartPalette.validateRamp "sequential" false theme.SequentialRampHex theme.RampLabelHex do
                diags.Add
                    { Code = "CHART_SEQUENTIAL_RAMP"
                      Severity = DiagnosticSeverity.Warning
                      Subject = "chart.ramp.sequential"
                      Message = ChartPalette.describe f }

        if not theme.DivergingRampHex.IsEmpty then
            for f in ChartPalette.validateRamp "diverging" true theme.DivergingRampHex theme.RampLabelHex do
                diags.Add
                    { Code = "CHART_DIVERGING_RAMP"
                      Severity = DiagnosticSeverity.Warning
                      Subject = "chart.ramp.diverging"
                      Message = ChartPalette.describe f }

        // 3. Evaluate DesignerInvariants against Light.Canvas (and named token paths).
        let canvas = theme.Light.Canvas

        let resolveRoleHex (role: string) : string option =
            match role.Trim().ToLowerInvariant() with
            | "surface-bg"
            | "page-surface"
            | "surface" -> Some canvas.Baselines.SurfaceBg
            | "primary-ink"
            | "body-text"
            | "text" -> Some canvas.Baselines.PrimaryInk
            | "secondary-ink" -> Some canvas.Baselines.SecondaryInk
            | "muted-ink"
            | "muted-text" -> Some canvas.Baselines.MutedInk
            | "decorative-rule"
            | "rule" -> Some canvas.Baselines.DecorativeRule
            | "control-border"
            | "border" -> Some canvas.Baselines.ControlBorder
            | "focus-ring"
            | "focus-ring-color" -> Some canvas.Baselines.FocusRingColor
            | "selection-bg" -> Some canvas.Baselines.SelectionBg
            | "selection-ink" -> Some canvas.Baselines.SelectionInk
            | "selection-indicator" -> Some canvas.Baselines.SelectionIndicator
            | "tone.brand"
            | "brand" -> Some canvas.Tones.Brand.Fg
            | "tone.critical"
            | "critical" -> Some canvas.Tones.Critical.Fg
            | "tone.warning"
            | "warning" -> Some canvas.Tones.Warning.Fg
            | "tone.success"
            | "success" -> Some canvas.Tones.Success.Fg
            | "tone.info"
            | "info" -> Some canvas.Tones.Info.Fg
            | "tone.default"
            | "default" -> Some canvas.Tones.Default.Fg
            | "tone.subdued"
            | "subdued" -> Some canvas.Tones.Subdued.Fg
            | other ->
                let cssCandidate =
                    if other.StartsWith "--fuaran-" then
                        other
                    else
                        "--fuaran-" + other.Replace('.', '-')

                ResolvedTheme.surfaceCssVariables canvas
                |> List.tryPick (fun (k, v) -> if k = cssCandidate then Some v else None)

        for w in theme.DesignerInvariants do
            match w.Invariant with
            | DesignerInvariant.NonTextContrastFloor(role, against, minRatio) ->
                match resolveRoleHex role, resolveRoleHex against with
                | Some fg, Some bg ->
                    match Oklch.tryContrastRatioHex fg bg with
                    | Some r when r + 1e-3 < minRatio ->
                        diags.Add
                            { Code = "NON_TEXT_CONTRAST_FLOOR"
                              Severity = DiagnosticSeverity.Warning
                              Subject = role
                              Message =
                                sprintf
                                    "Non-text contrast of '%s' (%s) against '%s' (%s) is %.2f:1, below floor %.2f:1."
                                    role
                                    fg
                                    against
                                    bg
                                    r
                                    minRatio }
                    | _ -> ()
                | _ -> ()
            | DesignerInvariant.LightnessEnvelope(tok, env) ->
                match resolveRoleHex tok |> Option.bind Oklch.tryFromHex with
                | Some lch when lch.L < env.Min - 1e-3 || lch.L > env.Max + 1e-3 ->
                    diags.Add
                        { Code = "LIGHTNESS_ENVELOPE"
                          Severity = DiagnosticSeverity.Warning
                          Subject = tok
                          Message =
                            sprintf
                                "Token '%s' OKLCH lightness %.3f falls outside envelope [%.3f, %.3f]."
                                tok
                                lch.L
                                env.Min
                                env.Max }
                | _ -> ()
            | DesignerInvariant.ChromaEnvelope(tok, env) ->
                match resolveRoleHex tok |> Option.bind Oklch.tryFromHex with
                | Some lch when lch.C < env.Min - 1e-3 || lch.C > env.Max + 1e-3 ->
                    diags.Add
                        { Code = "CHROMA_ENVELOPE"
                          Severity = DiagnosticSeverity.Warning
                          Subject = tok
                          Message =
                            sprintf
                                "Token '%s' OKLCH chroma %.3f falls outside envelope [%.3f, %.3f]."
                                tok
                                lch.C
                                env.Min
                                env.Max }
                | _ -> ()
            | DesignerInvariant.PerceptualSeparation(roleA, roleB, minDe, includeCvd) ->
                match
                    resolveRoleHex roleA |> Option.bind Oklch.tryParseHex,
                    resolveRoleHex roleB |> Option.bind Oklch.tryParseHex
                with
                | Some colA, Some colB ->
                    let sep = Cvd.checkPerceptualSeparation minDe includeCvd roleA colA roleB colB

                    if not sep.Passed then
                        diags.Add
                            { Code = "PERCEPTUAL_SEPARATION"
                              Severity = DiagnosticSeverity.Warning
                              Subject = sprintf "%s vs %s" roleA roleB
                              Message =
                                sep.Diagnostic
                                |> Option.defaultValue (
                                    sprintf
                                        "Perceptual separation between '%s' and '%s' (%.1f) is below %.1f."
                                        roleA
                                        roleB
                                        sep.WorstDeltaE
                                        minDe
                                ) }
                | _ -> ()
            | DesignerInvariant.RampValid(rampTok, kind, _) ->
                let stops =
                    match kind with
                    | RampKind.Sequential -> theme.SequentialRampHex
                    | RampKind.Diverging -> theme.DivergingRampHex

                if not stops.IsEmpty then
                    let isDiv = (kind = RampKind.Diverging)

                    for f in ChartPalette.validateRamp rampTok isDiv stops theme.RampLabelHex do
                        diags.Add
                            { Code = "RAMP_VALID"
                              Severity = DiagnosticSeverity.Warning
                              Subject = rampTok
                              Message = ChartPalette.describe f }

        let last = diags.Count - 1

        [ for i = 0 to last do
              yield diags[i] ]

    /// Resolve a `ThemeSpecification` (expanding all `{token.path}` aliases, refusing cycles and unsafe CSS strings)
    /// into a dense `ResolvedTheme` and its verification diagnostics.
    let resolveSpecification
        (grammar: DesignLanguageSpec)
        (themeSpec: ThemeSpecification)
        : Result<ResolvedTheme * CompileDiagnostic list, CompileError> =
        if themeSpec.DesignLanguageId <> "" && themeSpec.DesignLanguageId <> grammar.Id then
            Error(CompileError.DesignLanguageMismatch(grammar.Id, themeSpec.DesignLanguageId))
        else
            match ThemeSpecification.resolveAliases themeSpec with
            | Error ae -> Error(CompileError.AliasFailure ae)
            | Ok resolvedMap ->
                let mutable missingOrBad: CompileError option = None

                let reqHex (key: string) : string =
                    match Map.tryFind key resolvedMap with
                    | None ->
                        if missingOrBad.IsNone then
                            missingOrBad <-
                                Some(
                                    CompileError.MalformedSpecification(
                                        sprintf "Missing required colour token '%s'." key
                                    )
                                )

                        "#000000"
                    | Some raw ->
                        match ChromaticBrief.tryNormalizeHex raw with
                        | Some h -> h
                        | None ->
                            if missingOrBad.IsNone then
                                missingOrBad <-
                                    Some(
                                        CompileError.MalformedSpecification(
                                            sprintf
                                                "Token '%s' resolved to '%s', which is not a valid hex colour."
                                                key
                                                raw
                                        )
                                    )

                            "#000000"

                let reqSafeStr (key: string) (fallback: string) : string =
                    let v = Map.tryFind key resolvedMap |> Option.defaultValue fallback

                    if not (EmissionGrammar.isSafeStylesheetValue v) then
                        if missingOrBad.IsNone then
                            missingOrBad <-
                                Some(
                                    CompileError.UnsafeStylesheetToken(
                                        key,
                                        "Value failed EmissionGrammar.isSafeStylesheetValue."
                                    )
                                )

                        ""
                    else
                        v

                let parseIntOr (fallback: int) (s: string) : int =
                    let trimmed = s.Trim()

                    if trimmed.Length > 0 && trimmed |> Seq.forall (fun c -> c >= '0' && c <= '9') then
                        int trimmed
                    else
                        fallback

                let parseFloatOr (fallback: float) (s: string) : float =
                    match Json.parse (s.Trim()) with
                    | Ok j -> JVal.asFloat j |> Option.defaultValue fallback
                    | Error _ -> fallback

                let readSurface (mode: ThemeMode) (surface: ConcreteSurface) : SurfacePalette =
                    let pfx = surfacePrefix mode surface
                    let envPolarity = (DesignLanguageSpec.surfaceEnvelope mode surface grammar).Polarity

                    let polarity =
                        match Map.tryFind (pfx + ".surface.polarity") resolvedMap with
                        | Some s -> SurfacePolarity.tryParse s |> Option.defaultValue envPolarity
                        | None -> envPolarity

                    let baselines: Fuaran.UI.ColourDesigner.SurfaceBaselines =
                        { SurfaceBg = reqHex (pfx + ".surface.bg")
                          PrimaryInk = reqHex (pfx + ".surface.primary-ink")
                          SecondaryInk = reqHex (pfx + ".surface.secondary-ink")
                          MutedInk = reqHex (pfx + ".surface.muted-ink")
                          DecorativeRule = reqHex (pfx + ".surface.decorative-rule")
                          ControlBorder = reqHex (pfx + ".surface.control-border")
                          FocusRingColor = reqHex (pfx + ".surface.focus-ring-color")
                          SelectionBg = reqHex (pfx + ".surface.selection-bg")
                          SelectionInk = reqHex (pfx + ".surface.selection-ink")
                          SelectionIndicator = reqHex (pfx + ".surface.selection-indicator") }

                    let tones =
                        ToneMap.init (fun tone ->
                            let tp = sprintf "%s.tone.%s" pfx (ToneMap.toneSlug tone)

                            { SubtleBg = reqHex (tp + ".subtle-bg")
                              SubtleBorder = reqHex (tp + ".subtle-border")
                              Fg = reqHex (tp + ".fg")
                              OutlineBorder = reqHex (tp + ".outline-border")
                              SolidBg = reqHex (tp + ".solid-bg")
                              OnSolid = reqHex (tp + ".on-solid") })

                    let states =
                        ToneMap.init (fun tone ->
                            let sp = sprintf "%s.state.%s" pfx (ToneMap.toneSlug tone)

                            { HoverSubtleBg = reqHex (sp + ".hover-subtle-bg")
                              ActiveSubtleBg = reqHex (sp + ".active-subtle-bg")
                              HoverFg = reqHex (sp + ".hover-fg")
                              ActiveFg = reqHex (sp + ".active-fg")
                              FocusBorder = reqHex (sp + ".focus-border")
                              HoverSolidBg = reqHex (sp + ".hover-solid-bg")
                              ActiveSolidBg = reqHex (sp + ".active-solid-bg")
                              DisabledBg = reqHex (sp + ".disabled-bg")
                              DisabledFg = reqHex (sp + ".disabled-fg")
                              DisabledBorder = reqHex (sp + ".disabled-border") })

                    let ap = pfx + ".accent."

                    let accent: ResolvedAccent =
                        match Map.tryFind (ap + "fg") resolvedMap with
                        | Some _ ->
                            let fgH = reqHex (ap + "fg")

                            { SubtleBg = reqHex (ap + "subtle-bg")
                              Fg = fgH
                              Graphical =
                                match Map.tryFind (ap + "graphical") resolvedMap with
                                | Some _ -> reqHex (ap + "graphical")
                                | None -> fgH
                              OutlineBorder = reqHex (ap + "outline-border")
                              SolidBg = reqHex (ap + "solid-bg")
                              OnSolid = reqHex (ap + "on-solid") }
                        | None ->
                            let b = tones.Brand

                            let gfx =
                                match Oklch.tryContrastRatioHex b.OutlineBorder baselines.SurfaceBg with
                                | Some r when r >= 3.0 -> b.OutlineBorder
                                | _ -> b.Fg

                            { SubtleBg = b.SubtleBg
                              Fg = b.Fg
                              Graphical = gfx
                              OutlineBorder = gfx
                              SolidBg = b.SolidBg
                              OnSolid = b.OnSolid }

                    { Polarity = polarity
                      Baselines = baselines
                      Tones = tones
                      States = states
                      Accent = accent }

                let lightMap = SurfaceMap.init (readSurface ThemeMode.Light)
                let darkMap = SurfaceMap.init (readSurface ThemeMode.Dark)

                let readIndexedHexPrefix (prefix: string) (fallback: string list) : string list =
                    let items =
                        resolvedMap
                        |> Map.toList
                        |> List.choose (fun (k, v) ->
                            if k.StartsWith prefix then
                                let suffix = k.Substring prefix.Length

                                if suffix.Length > 0 && suffix |> Seq.forall (fun c -> c >= '0' && c <= '9') then
                                    let idx = int suffix

                                    if idx > 0 then
                                        match ChromaticBrief.tryNormalizeHex v with
                                        | Some h -> Some(idx, h)
                                        | None ->
                                            if missingOrBad.IsNone then
                                                missingOrBad <-
                                                    Some(
                                                        CompileError.MalformedSpecification(
                                                            sprintf "Token '%s' has invalid hex '%s'." k v
                                                        )
                                                    )

                                            None
                                    else
                                        None
                                else
                                    None
                            else
                                None)
                        |> List.sortBy fst
                        |> List.map snd

                    if items.IsEmpty then fallback else items

                let gTypo = grammar.Typography
                let gGeom = grammar.Geometry

                let scale: ResolvedScaleTokens =
                    { FontDisplay = reqSafeStr "scale.font.display" gTypo.DisplayFontFamily
                      FontSans = reqSafeStr "scale.font.sans" gTypo.SansFontFamily
                      FontMono = reqSafeStr "scale.font.mono" gTypo.MonoFontFamily
                      FontScale =
                        { Xs = reqSafeStr "scale.text.xs" gTypo.FontScale.Xs
                          Sm = reqSafeStr "scale.text.sm" gTypo.FontScale.Sm
                          Base = reqSafeStr "scale.text.base" gTypo.FontScale.Base
                          Lg = reqSafeStr "scale.text.lg" gTypo.FontScale.Lg
                          Xl = reqSafeStr "scale.text.xl" gTypo.FontScale.Xl
                          XXl = reqSafeStr "scale.text.2xl" gTypo.FontScale.XXl
                          XXXl = reqSafeStr "scale.text.3xl" gTypo.FontScale.XXXl }
                      FontWeight =
                        { Regular =
                            parseIntOr
                                gTypo.FontWeight.Regular
                                (reqSafeStr "scale.font-weight.regular" (string gTypo.FontWeight.Regular))
                          Medium =
                            parseIntOr
                                gTypo.FontWeight.Medium
                                (reqSafeStr "scale.font-weight.medium" (string gTypo.FontWeight.Medium))
                          Semibold =
                            parseIntOr
                                gTypo.FontWeight.Semibold
                                (reqSafeStr "scale.font-weight.semibold" (string gTypo.FontWeight.Semibold))
                          Bold =
                            parseIntOr
                                gTypo.FontWeight.Bold
                                (reqSafeStr "scale.font-weight.bold" (string gTypo.FontWeight.Bold)) }
                      LineHeight =
                        { Tight =
                            parseFloatOr
                                gTypo.LineHeight.Tight
                                (reqSafeStr "scale.line-height.tight" (string gTypo.LineHeight.Tight))
                          Normal =
                            parseFloatOr
                                gTypo.LineHeight.Normal
                                (reqSafeStr "scale.line-height.normal" (string gTypo.LineHeight.Normal))
                          Relaxed =
                            parseFloatOr
                                gTypo.LineHeight.Relaxed
                                (reqSafeStr "scale.line-height.relaxed" (string gTypo.LineHeight.Relaxed)) }
                      Spacing =
                        { Xs = reqSafeStr "scale.space.xs" gGeom.SpacingStandard.Xs
                          Sm = reqSafeStr "scale.space.sm" gGeom.SpacingStandard.Sm
                          Md = reqSafeStr "scale.space.md" gGeom.SpacingStandard.Md
                          Lg = reqSafeStr "scale.space.lg" gGeom.SpacingStandard.Lg
                          Xl = reqSafeStr "scale.space.xl" gGeom.SpacingStandard.Xl }
                      Radius =
                        { Sm = reqSafeStr "scale.radius.sm" gGeom.Radius.Sm
                          Md = reqSafeStr "scale.radius.md" gGeom.Radius.Md
                          Lg = reqSafeStr "scale.radius.lg" gGeom.Radius.Lg
                          Full = reqSafeStr "scale.radius.full" gGeom.Radius.Full }
                      BorderWidth = reqSafeStr "scale.border.width" gGeom.BorderWidth
                      ButtonPadY = reqSafeStr "scale.button.pad-y" gGeom.ButtonSizeStandard.PadY
                      ButtonPadX = reqSafeStr "scale.button.pad-x" gGeom.ButtonSizeStandard.PadX
                      FocusRingWidth = reqSafeStr "scale.focus-ring.width" gGeom.FocusRingWidth
                      FocusRingOffset = reqSafeStr "scale.focus-ring.offset" gGeom.FocusRingOffset
                      ChartSeriesHex = readIndexedHexPrefix "chart.series." grammar.Charts.DefaultSeriesHex
                      ChartPositiveHex =
                        match Map.tryFind "chart.positive" resolvedMap with
                        | Some _ -> reqHex "chart.positive"
                        | None -> grammar.Charts.PositiveHex
                      ChartNegativeHex =
                        match Map.tryFind "chart.negative" resolvedMap with
                        | Some _ -> reqHex "chart.negative"
                        | None -> grammar.Charts.NegativeHex
                      ChartNeutralHex =
                        match Map.tryFind "chart.neutral" resolvedMap with
                        | Some _ -> reqHex "chart.neutral"
                        | None -> grammar.Charts.NeutralHex }

                let hoverBorders =
                    ToneMap.init (fun tone ->
                        let key = "legacy.hover-border." + ToneMap.toneSlug tone

                        match Map.tryFind key resolvedMap with
                        | Some _ -> reqHex key
                        | None -> (ToneMap.get tone lightMap.Canvas.Tones).OutlineBorder)

                let activeBorders =
                    ToneMap.init (fun tone ->
                        let key = "legacy.active-border." + ToneMap.toneSlug tone

                        match Map.tryFind key resolvedMap with
                        | Some _ -> reqHex key
                        | None -> (ToneMap.get tone lightMap.Canvas.States).ActiveSolidBg)

                let seqRamp = readIndexedHexPrefix "chart.ramp.sequential." []
                let divRamp = readIndexedHexPrefix "chart.ramp.diverging." []

                let rampLabel =
                    match Map.tryFind "chart.ramp.label-ink" resolvedMap with
                    | Some _ -> reqHex "chart.ramp.label-ink"
                    | None -> "#000000"

                let readCodeSyntax (mode: ThemeMode) : ResolvedCodeSyntax =
                    let cp = sprintf "%s.code." (ThemeMode.slug mode)

                    let dBg, dFg, dKw, dStr, dNum, dCom, dTy, dPun =
                        if mode = ThemeMode.Light then
                            "#1a1d26", "#e5e9f0", "#93c5fd", "#fcd34d", "#fca5a5", "#9ca3af", "#6ee7b7", "#93c5fd"
                        else
                            "#11141c", "#e5e9f0", "#93c5fd", "#fcd34d", "#fca5a5", "#9ca3af", "#6ee7b7", "#93c5fd"

                    let getC suffix fallback =
                        match Map.tryFind (cp + suffix) resolvedMap with
                        | Some _ -> reqHex (cp + suffix)
                        | None -> fallback

                    { Bg = getC "bg" dBg
                      Fg = getC "fg" dFg
                      Keyword = getC "keyword" dKw
                      String = getC "string" dStr
                      Number = getC "number" dNum
                      Comment = getC "comment" dCom
                      Type = getC "type" dTy
                      Punctuation = getC "punctuation" dPun }

                let lightCodeSyntax = readCodeSyntax ThemeMode.Light
                let darkCodeSyntax = readCodeSyntax ThemeMode.Dark

                let parsePxOr (fallback: float) (raw: string) : float =
                    let t = raw.Trim().ToLowerInvariant()

                    let stripped =
                        if t.EndsWith "px" then
                            t.Substring(0, t.Length - 2).Trim()
                        else
                            t

                    parseFloatOr fallback stripped

                let buttonFontSize =
                    reqSafeStr "scale.button.font-size" gGeom.ButtonSizeStandard.FontSize

                let borderPx = parsePxOr 1.0 scale.BorderWidth

                let resolvedTypoBase =
                    FontDesigner.derive grammar.Typography themeSpec.Typography DensityProfile.Standard borderPx

                let resolvedControlHeight: ControlHeightTokens =
                    let smStr = reqSafeStr "scale.control-height.sm" resolvedTypoBase.ControlHeight.Sm
                    let mdStr = reqSafeStr "scale.control-height.md" resolvedTypoBase.ControlHeight.Md
                    let lgStr = reqSafeStr "scale.control-height.lg" resolvedTypoBase.ControlHeight.Lg

                    let parseRemOr (fallback: float) (s: string) =
                        let t = s.Trim().ToLowerInvariant()

                        let num =
                            if t.EndsWith "rem" then
                                t.Substring(0, t.Length - 3).Trim()
                            else
                                t

                        parseFloatOr fallback num

                    { Sm = smStr
                      Md = mdStr
                      Lg = lgStr
                      SmRem = parseRemOr resolvedTypoBase.ControlHeight.SmRem smStr
                      MdRem = parseRemOr resolvedTypoBase.ControlHeight.MdRem mdStr
                      LgRem = parseRemOr resolvedTypoBase.ControlHeight.LgRem lgStr }

                let readingStack = reqSafeStr "scale.font.reading" resolvedTypoBase.ReadingStack

                let resolvedTypography: ResolvedTypography =
                    { resolvedTypoBase with
                        DisplayStack = scale.FontDisplay
                        ReadingStack = readingStack
                        SansStack = scale.FontSans
                        MonoStack = scale.FontMono
                        FontScale = scale.FontScale
                        FontWeight = scale.FontWeight
                        LineHeight = scale.LineHeight
                        ControlHeight = resolvedControlHeight }

                let resolvedBoxRules =
                    if themeSpec.BoxSurfaceRules.IsEmpty then
                        grammar.BoxSurfaceRules
                    else
                        themeSpec.BoxSurfaceRules

                let resolvedAppRules =
                    if themeSpec.AppearanceRules.IsEmpty then
                        grammar.AppearanceRules
                    else
                        themeSpec.AppearanceRules

                let resolvedSpatialBase =
                    SpatialDesigner.derive
                        grammar.Geometry
                        DensityProfile.Standard
                        themeSpec.Spatial
                        lightMap.Region.Baselines.SurfaceBg
                        darkMap.Region.Baselines.SurfaceBg
                        resolvedBoxRules
                        resolvedAppRules

                let readSectionAuto
                    (mode: ThemeMode)
                    (fallback: Fuaran.UI.ColourDesigner.SectionAutoTokens)
                    : Fuaran.UI.ColourDesigner.SectionAutoTokens =
                    let sp = sprintf "%s.spatial." (ThemeMode.slug mode)

                    { SectionAutoBg = reqSafeStr (sp + "section-auto-bg") fallback.SectionAutoBg
                      SectionAutoBorderWidth =
                        reqSafeStr (sp + "section-auto-border-width") fallback.SectionAutoBorderWidth
                      SectionAutoBorderColor =
                        reqSafeStr (sp + "section-auto-border-color") fallback.SectionAutoBorderColor
                      SectionAutoRuleTop = reqSafeStr (sp + "section-auto-rule-top") fallback.SectionAutoRuleTop
                      SectionAutoShadow = reqSafeStr (sp + "section-auto-shadow") fallback.SectionAutoShadow
                      SectionAutoRadius = reqSafeStr (sp + "section-auto-radius") fallback.SectionAutoRadius
                      SectionAutoPadding = reqSafeStr (sp + "section-auto-padding") fallback.SectionAutoPadding
                      AsideAutoRuleStart = reqSafeStr (sp + "aside-auto-rule-start") fallback.AsideAutoRuleStart }

                let resolvedSpatial: ResolvedSpatial =
                    { resolvedSpatialBase with
                        Measure = reqSafeStr "scale.measure" resolvedSpatialBase.Measure
                        Gutter = reqSafeStr "scale.gutter" resolvedSpatialBase.Gutter
                        Spacing = scale.Spacing
                        Radius = scale.Radius
                        BorderWidth = scale.BorderWidth
                        ButtonSize =
                            { PadY = scale.ButtonPadY
                              PadX = scale.ButtonPadX
                              FontSize = buttonFontSize }
                        LightSectionAuto = readSectionAuto ThemeMode.Light resolvedSpatialBase.LightSectionAuto
                        DarkSectionAuto = readSectionAuto ThemeMode.Dark resolvedSpatialBase.DarkSectionAuto }

                let resolved: ResolvedTheme =
                    { Meta = themeSpec.Meta
                      DesignLanguageId = grammar.Id
                      DesignLanguageVersion = grammar.Version
                      ChromaticDistribution = themeSpec.ChromaticDistribution
                      TonalDepth = themeSpec.TonalDepth
                      Light = lightMap
                      Dark = darkMap
                      LightCodeSyntax = lightCodeSyntax
                      DarkCodeSyntax = darkCodeSyntax
                      Typography = resolvedTypography
                      Spatial = resolvedSpatial
                      Scale = scale
                      ButtonFontSize = buttonFontSize
                      FocusRingStyle = reqSafeStr "scale.focus-ring.style" gGeom.FocusRingStyle
                      TabPaddingY = reqSafeStr "scale.tab.padding-y" gGeom.TabPaddingY
                      TabPaddingX = reqSafeStr "scale.tab.padding-x" gGeom.TabPaddingX
                      TabIndicatorHeight = reqSafeStr "scale.tab.indicator-height" gGeom.TabIndicatorHeight
                      Breakpoints =
                        { Sm = reqSafeStr "scale.breakpoint.sm" gGeom.Breakpoints.Sm
                          Md = reqSafeStr "scale.breakpoint.md" gGeom.Breakpoints.Md
                          Lg = reqSafeStr "scale.breakpoint.lg" gGeom.Breakpoints.Lg }
                      LegacyHoverBorders = hoverBorders
                      LegacyActiveBorders = activeBorders
                      SequentialRampHex = seqRamp
                      DivergingRampHex = divRamp
                      RampLabelHex = rampLabel
                      BoxSurfaceRules = resolvedBoxRules
                      AppearanceRules = resolvedAppRules
                      DefaultAppearance = themeSpec.DefaultAppearance
                      ComponentOverrides = themeSpec.ComponentOverrides
                      ManifestInvariants = themeSpec.ManifestInvariants
                      DesignerInvariants = themeSpec.DesignerInvariants }

                match missingOrBad with
                | Some err -> Error err
                | None ->
                    let verificationDiags = verifyResolvedTheme resolved
                    Ok(resolved, verificationDiags)

    /// Deterministically compile a `ChromaticBrief` under a `DesignLanguageSpec` into an alias-structured
    /// `ThemeSpecification`, a dense 1,220-colour / 42-scale `ResolvedTheme`, and verification diagnostics.
    let compileBrief
        (grammar: DesignLanguageSpec)
        (brief: ChromaticBrief)
        : Result<ThemeSpecification * ResolvedTheme * CompileDiagnostic list, CompileError> =
        if brief.DesignLanguageId <> "" && brief.DesignLanguageId <> grammar.Id then
            Error(CompileError.DesignLanguageMismatch(grammar.Id, brief.DesignLanguageId))
        elif
            brief.ContrastFloors.TextContrastFloor < 1.0
            || brief.ContrastFloors.TextContrastFloor > 21.0
            || brief.ContrastFloors.PreferredTextContrast < 1.0
            || brief.ContrastFloors.PreferredTextContrast > 21.0
            || brief.ContrastFloors.ControlContrastFloor < 1.0
            || brief.ContrastFloors.ControlContrastFloor > 21.0
        then
            Error(CompileError.InvalidBrief "Contrast floors must lie within [1.0, 21.0].")
        elif brief.PaperTemperature < -1.0 || brief.PaperTemperature > 1.0 then
            Error(CompileError.InvalidBrief "PaperTemperature must lie within [-1.0, 1.0].")
        elif brief.TonalDepth < 0.0 || brief.TonalDepth > 1.0 then
            Error(CompileError.InvalidBrief "TonalDepth must lie within [0.0, 1.0].")
        else
            let compileDiags = ResizeArray<CompileDiagnostic>()
            let mutable fatalError: CompileError option = None

            let recordFatal (res: Result<string, CompileError>) : string =
                match res with
                | Ok h -> h
                | Error e ->
                    if fatalError.IsNone then
                        fatalError <- Some e

                    "#000000"

            let isUnmodifiedBaseline =
                brief.IdentityHue.IsNone
                && brief.IdentityChroma.IsNone
                && abs brief.PaperTemperature < 1e-6
                && abs (brief.TonalDepth - grammar.DefaultTonalDepth) < 1e-6
                && brief.ChromaticDistribution = grammar.DefaultChromaticDistribution
                && brief.LockedAnchors = ChromaticBrief.emptyLockedAnchors
                && brief.ContrastFloors = ChromaticBrief.defaultContrastFloors

            let lockedBrand =
                Map.tryFind ToneVariant.Brand brief.LockedAnchors.ToneAnchors
                |> Option.defaultValue ChromaticBrief.emptyLockedToneAnchor

            let lockedBrandLch =
                lockedBrand.FgHex
                |> Option.orElse lockedBrand.SolidBgHex
                |> Option.orElse lockedBrand.BorderHex
                |> Option.bind Oklch.tryFromHex

            let identityHue =
                brief.IdentityHue
                |> Option.orElse (lockedBrandLch |> Option.map _.H)
                |> Option.defaultValue grammar.Tones.Brand.PreferredOklch.H
                |> Oklch.normalizeHue

            let identityChroma =
                brief.IdentityChroma
                |> Option.orElse (lockedBrandLch |> Option.map _.C)
                |> Option.defaultValue grammar.Tones.Brand.PreferredOklch.C
                |> max 0.0

            let tonalScale = 0.25 + 1.5 * brief.TonalDepth

            let distroSurfaceScale, distroWashScale, distroSolidScale =
                match brief.ChromaticDistribution with
                | ChromaticDistribution.Restrained -> 0.55, 0.72, 0.85
                | ChromaticDistribution.Balanced -> 1.00, 1.00, 1.00
                | ChromaticDistribution.Expressive -> 1.40, 1.24, 1.15

            let lockedAccentLch =
                brief.LockedAnchors.AccentGraphicalHex
                |> Option.orElse brief.LockedAnchors.AccentFgHex
                |> Option.bind Oklch.tryFromHex

            let defaultAccentLch =
                grammar.DefaultAccentOklch
                |> Option.defaultValue
                    { L = 0.56
                      C = max 0.09 (min 0.16 identityChroma)
                      H = Oklch.normalizeHue (identityHue + 35.0) }

            let accentHue =
                brief.AccentHue
                |> Option.orElse (lockedAccentLch |> Option.map _.H)
                |> Option.defaultValue defaultAccentLch.H
                |> Oklch.normalizeHue

            let accentChroma =
                brief.AccentChroma
                |> Option.orElse (lockedAccentLch |> Option.map _.C)
                |> Option.defaultValue (defaultAccentLch.C * distroSolidScale)
                |> max 0.02

            let accentPrefLightL =
                lockedAccentLch |> Option.map _.L |> Option.defaultValue defaultAccentLch.L

            let solveOneSurface (mode: ThemeMode) (surface: ConcreteSurface) : SurfacePalette =
                let env = DesignLanguageSpec.surfaceEnvelope mode surface grammar

                let canvasEnv =
                    DesignLanguageSpec.surfaceEnvelope mode ConcreteSurface.Canvas grammar

                let isLightCanvas = (mode = ThemeMode.Light && surface = ConcreteSurface.Canvas)

                let useExactBaseline =
                    isUnmodifiedBaseline
                    && isLightCanvas
                    && env.Polarity = SurfacePolarity.LightSurface

                // 1. SurfaceBg
                let lockedSurfaceBg =
                    match mode, surface with
                    | ThemeMode.Light, ConcreteSurface.Canvas -> brief.LockedAnchors.PaperHex
                    | ThemeMode.Light, ConcreteSurface.Sunken -> brief.LockedAnchors.SecondarySurfaceHex
                    | ThemeMode.Light, ConcreteSurface.Chrome -> brief.LockedAnchors.StructuralChromeHex
                    | ThemeMode.Dark, ConcreteSurface.Chrome ->
                        brief.LockedAnchors.StructuralChromeHex
                        |> Option.filter (fun h ->
                            match Oklch.tryFromHex h with
                            | Some lch -> lch.L <= 0.38
                            | None -> false)
                    | _ -> None

                let surfaceBg =
                    match lockedSurfaceBg with
                    | Some h -> h
                    | None when useExactBaseline && grammar.Tones.Default.BaselineCanvasSubtleBgHex.IsSome ->
                        grammar.Tones.Default.BaselineCanvasSubtleBgHex.Value
                    | None ->
                        let basePref = env.PreferredSurface

                        let targetPrefL =
                            if
                                isUnmodifiedBaseline
                                || surface = ConcreteSurface.Canvas
                                || env.Polarity <> canvasEnv.Polarity
                            then
                                basePref.L
                            else
                                clamp01 (
                                    canvasEnv.PreferredSurface.L
                                    + (basePref.L - canvasEnv.PreferredSurface.L) * tonalScale
                                )

                        let h, c =
                            if env.UsesIdentityHue then
                                let scaledC =
                                    if identityChroma < 0.01 then
                                        min basePref.C 0.008
                                    else
                                        max
                                            env.SurfaceChroma.Min
                                            (min env.SurfaceChroma.Max (basePref.C * distroSurfaceScale))

                                identityHue, scaledC
                            elif abs brief.PaperTemperature > 1e-6 then
                                if brief.PaperTemperature > 0.0 then
                                    let addC =
                                        if env.Polarity = SurfacePolarity.LightSurface then
                                            0.010 * brief.PaperTemperature * distroSurfaceScale
                                        else
                                            0.008 * brief.PaperTemperature * distroSurfaceScale

                                    85.0, min env.SurfaceChroma.Max (basePref.C + addC)
                                else
                                    let addC = 0.008 * abs brief.PaperTemperature * distroSurfaceScale
                                    250.0, min env.SurfaceChroma.Max (basePref.C + addC)
                            elif
                                not isUnmodifiedBaseline
                                && surface <> ConcreteSurface.Canvas
                                && brief.ChromaticDistribution = ChromaticDistribution.Expressive
                                && identityChroma >= 0.01
                            then
                                identityHue, min env.SurfaceChroma.Max (max basePref.C 0.009)
                            else
                                basePref.H, basePref.C * distroSurfaceScale

                        let clampedL =
                            max env.SurfaceLightness.Min (min env.SurfaceLightness.Max targetPrefL)

                        let clampedC = max env.SurfaceChroma.Min (min env.SurfaceChroma.Max c)
                        Gamut.toHex { L = clampedL; C = clampedC; H = h }

                let surfLch =
                    Oklch.tryFromHex surfaceBg |> Option.defaultValue { L = 0.98; C = 0.0; H = 0.0 }

                let ctxName = surfacePrefix mode surface

                // 2. Primary, Secondary, Muted inks & Decorative / Control borders
                let reqPrimaryRatio =
                    max env.MinPrimaryInkContrast brief.ContrastFloors.TextContrastFloor

                let prefPrimaryRatio =
                    max reqPrimaryRatio brief.ContrastFloors.PreferredTextContrast

                let primaryInk =
                    match
                        (if isLightCanvas then
                             brief.LockedAnchors.PrimaryInkHex
                         else
                             None)
                    with
                    | Some lockedInk ->
                        match Oklch.tryContrastRatioHex lockedInk surfaceBg with
                        | Some r when r + 1e-3 < brief.ContrastFloors.TextContrastFloor ->
                            compileDiags.Add
                                { Code = "LOCKED_ANCHOR_CONTRAST_LOW"
                                  Severity = DiagnosticSeverity.Warning
                                  Subject = ctxName + ".surface.primary-ink"
                                  Message =
                                    sprintf
                                        "Locked primary ink %s against %s achieves %.2f:1 (below requested %.2f:1)."
                                        lockedInk
                                        surfaceBg
                                        r
                                        brief.ContrastFloors.TextContrastFloor }
                        | _ -> ()

                        lockedInk
                    | None when useExactBaseline && grammar.Tones.Default.BaselineCanvasFgHex.IsSome ->
                        grammar.Tones.Default.BaselineCanvasFgHex.Value
                    | None ->
                        let inkHue = if surfLch.C > 0.004 then surfLch.H else identityHue

                        let prefInkL =
                            match env.Polarity with
                            | SurfacePolarity.LightSurface -> 0.20
                            | SurfacePolarity.DarkSurface -> 0.95

                        let prefInk =
                            { L = prefInkL
                              C = min env.PrimaryInkChroma.Max 0.012
                              H = inkHue }

                        // Prefer PreferredTextContrast (7.0) inside envelope if achievable; otherwise require reqPrimaryRatio.
                        match
                            ContrastSolver.solve
                                prefInk
                                env.PrimaryInkLightness
                                env.PrimaryInkChroma
                                [ { BackgroundHex = surfaceBg
                                    MinRatio = prefPrimaryRatio } ]
                        with
                        | Ok solved -> solved.Hex
                        | Error _ ->
                            solveWithRelaxation
                                compileDiags
                                (ctxName + ".surface.primary-ink")
                                prefInk
                                env.PrimaryInkLightness
                                env.PrimaryInkChroma
                                [ { BackgroundHex = surfaceBg
                                    MinRatio = reqPrimaryRatio } ]
                            |> recordFatal

                let secondaryInk =
                    match
                        (if isLightCanvas then
                             brief.LockedAnchors.SecondaryInkHex
                         else
                             None)
                    with
                    | Some h -> h
                    | None when useExactBaseline && grammar.Tones.Subdued.BaselineCanvasFgHex.IsSome ->
                        grammar.Tones.Subdued.BaselineCanvasFgHex.Value
                    | None ->
                        let prefL =
                            match env.Polarity with
                            | SurfacePolarity.LightSurface -> 0.42
                            | SurfacePolarity.DarkSurface -> 0.80

                        let pref =
                            { L = prefL
                              C = min env.SecondaryInkChroma.Max 0.014
                              H = surfLch.H }

                        solveWithRelaxation
                            compileDiags
                            (ctxName + ".surface.secondary-ink")
                            pref
                            env.SecondaryInkLightness
                            env.SecondaryInkChroma
                            [ { BackgroundHex = surfaceBg
                                MinRatio = max env.MinSecondaryInkContrast brief.ContrastFloors.TextContrastFloor } ]
                        |> recordFatal

                let mutedInk =
                    if useExactBaseline && grammar.Tones.Subdued.BaselineCanvasFgHex.IsSome then
                        grammar.Tones.Subdued.BaselineCanvasFgHex.Value
                    else
                        let prefL =
                            match env.Polarity with
                            | SurfacePolarity.LightSurface -> 0.52
                            | SurfacePolarity.DarkSurface -> 0.68

                        let pref =
                            { L = prefL
                              C = min env.MutedInkChroma.Max 0.012
                              H = surfLch.H }

                        solveBestEffortHex
                            pref
                            env.MutedInkLightness
                            env.MutedInkChroma
                            [ { BackgroundHex = surfaceBg
                                MinRatio = max env.MinMutedInkContrast brief.ContrastFloors.TextContrastFloor } ]

                let decorativeRule =
                    match
                        (if isLightCanvas then
                             brief.LockedAnchors.BorderRuleHex
                         else
                             None)
                    with
                    | Some h -> h
                    | None when useExactBaseline && grammar.Tones.Default.BaselineCanvasSubtleBorderHex.IsSome ->
                        grammar.Tones.Default.BaselineCanvasSubtleBorderHex.Value
                    | None ->
                        let deltaL =
                            match env.Polarity with
                            | SurfacePolarity.LightSurface -> -0.08
                            | SurfacePolarity.DarkSurface -> 0.11

                        Gamut.toHex
                            { L = clamp01 (surfLch.L + deltaL)
                              C = min 0.015 (surfLch.C + 0.004)
                              H = surfLch.H }

                let controlBorder =
                    if useExactBaseline && grammar.Tones.Subdued.BaselineCanvasSubtleBorderHex.IsSome then
                        grammar.Tones.Subdued.BaselineCanvasSubtleBorderHex.Value
                    else
                        let prefL =
                            match env.Polarity with
                            | SurfacePolarity.LightSurface -> clamp01 (surfLch.L - 0.36)
                            | SurfacePolarity.DarkSurface -> clamp01 (surfLch.L + 0.38)

                        solveBestEffortHex
                            { L = prefL
                              C = min 0.025 (surfLch.C + 0.008)
                              H = surfLch.H }
                            { Min = 0.10; Max = 0.92 }
                            { Min = 0.0; Max = 0.04 }
                            [ { BackgroundHex = surfaceBg
                                MinRatio = max env.ControlBorderMinContrast brief.ContrastFloors.ControlContrastFloor } ]

                // 3. Disabled subdued triplet on this surface
                let disabledBgDefault =
                    if useExactBaseline && grammar.Tones.Default.BaselineDisabledBgHex.IsSome then
                        grammar.Tones.Default.BaselineDisabledBgHex.Value
                    else
                        let dl =
                            match env.Polarity with
                            | SurfacePolarity.LightSurface -> -0.035
                            | SurfacePolarity.DarkSurface -> 0.045

                        Gamut.toHex
                            { L = clamp01 (surfLch.L + dl)
                              C = min 0.008 surfLch.C
                              H = surfLch.H }

                let disabledFgDefault =
                    if useExactBaseline && grammar.Tones.Default.BaselineDisabledFgHex.IsSome then
                        grammar.Tones.Default.BaselineDisabledFgHex.Value
                    else
                        mutedInk

                let disabledBorderDefault =
                    if useExactBaseline && grammar.Tones.Default.BaselineDisabledBorderHex.IsSome then
                        grammar.Tones.Default.BaselineDisabledBorderHex.Value
                    else
                        decorativeRule

                // 4. Solve all 7 tones (6 idle + 10 state slots each)
                let solveTone (tone: ToneVariant) : ResolvedToneIdle * ResolvedToneStates =
                    let tSpec = ToneMap.get tone grammar.Tones
                    let tSlug = ToneMap.toneSlug tone

                    let locked =
                        if isLightCanvas then
                            Map.tryFind tone brief.LockedAnchors.ToneAnchors
                            |> Option.defaultValue ChromaticBrief.emptyLockedToneAnchor
                        else
                            ChromaticBrief.emptyLockedToneAnchor

                    let baseHue, baseChroma =
                        if tSpec.TracksIdentityHue then
                            identityHue, identityChroma
                        elif tone = ToneVariant.Default || tone = ToneVariant.Subdued then
                            (if surfLch.C > 0.003 then
                                 surfLch.H
                             else
                                 tSpec.PreferredOklch.H),
                            max tSpec.PreferredOklch.C surfLch.C
                        else
                            tSpec.PreferredOklch.H, tSpec.PreferredOklch.C

                    // If Brand sits in red/burgundy hazard zone and Critical is unlocked, nudge Critical toward vivid vermilion/scarlet.
                    let adjustedHue, adjustedChroma =
                        if
                            tone = ToneVariant.Critical
                            && locked.FgHex.IsNone
                            && Cvd.isInRedBurgundyZone
                                { L = 0.48
                                  C = identityChroma
                                  H = identityHue }
                        then
                            let distToLow = Oklch.hueDifference identityHue 32.0
                            let distToHigh = Oklch.hueDifference identityHue 16.0

                            let nudgedH = if distToLow >= distToHigh then 34.0 else 16.0
                            nudgedH, max baseChroma 0.19
                        else
                            baseHue, baseChroma

                    let isNeutralTone = (tone = ToneVariant.Default || tone = ToneVariant.Subdued)

                    let subtleBg =
                        match locked.SubtleBgHex with
                        | Some h -> h
                        | None when useExactBaseline && tSpec.BaselineCanvasSubtleBgHex.IsSome ->
                            tSpec.BaselineCanvasSubtleBgHex.Value
                        | None ->
                            if tone = ToneVariant.Default then
                                surfaceBg
                            elif
                                tone = ToneVariant.Subdued
                                && isLightCanvas
                                && brief.LockedAnchors.SecondarySurfaceHex.IsSome
                            then
                                brief.LockedAnchors.SecondarySurfaceHex.Value
                            else
                                let targetL = clamp01 (surfLch.L + env.SubtleTintDeltaL * tonalScale)

                                let targetC =
                                    if isNeutralTone then
                                        min 0.014 (surfLch.C + 0.004)
                                    else
                                        max 0.014 (adjustedChroma * env.SubtleChromaScale * distroWashScale)

                                Gamut.toHex
                                    { L = targetL
                                      C = targetC
                                      H = adjustedHue }

                    let fg =
                        match locked.FgHex with
                        | Some h -> h
                        | None when useExactBaseline && tSpec.BaselineCanvasFgHex.IsSome ->
                            tSpec.BaselineCanvasFgHex.Value
                        | None ->
                            if tone = ToneVariant.Default then
                                primaryInk
                            elif tone = ToneVariant.Subdued then
                                secondaryInk
                            else
                                let prefL =
                                    match env.Polarity with
                                    | SurfacePolarity.LightSurface -> tSpec.PreferredOklch.L
                                    | SurfacePolarity.DarkSurface -> max 0.74 (1.0 - tSpec.PreferredOklch.L * 0.45)

                                let prefC =
                                    if isNeutralTone then
                                        min 0.02 adjustedChroma
                                    else
                                        max env.ToneFgChroma.Min (min env.ToneFgChroma.Max adjustedChroma)

                                let targets =
                                    if subtleBg = surfaceBg then
                                        [ { BackgroundHex = surfaceBg
                                            MinRatio = max env.MinToneFgContrast brief.ContrastFloors.TextContrastFloor } ]
                                    else
                                        [ { BackgroundHex = surfaceBg
                                            MinRatio = max env.MinToneFgContrast brief.ContrastFloors.TextContrastFloor }
                                          { BackgroundHex = subtleBg
                                            MinRatio = max env.MinToneFgContrast brief.ContrastFloors.TextContrastFloor } ]

                                solveWithRelaxation
                                    compileDiags
                                    (sprintf "%s.tone.%s.fg" ctxName tSlug)
                                    { L = prefL
                                      C = prefC
                                      H = adjustedHue }
                                    env.ToneFgLightness
                                    env.ToneFgChroma
                                    targets
                                |> recordFatal

                    let subtleBorder =
                        match locked.BorderHex with
                        | Some h -> h
                        | None when useExactBaseline && tSpec.BaselineCanvasSubtleBorderHex.IsSome ->
                            tSpec.BaselineCanvasSubtleBorderHex.Value
                        | None ->
                            if tone = ToneVariant.Default then
                                decorativeRule
                            elif tone = ToneVariant.Subdued then
                                controlBorder
                            else
                                let bL =
                                    match env.Polarity with
                                    | SurfacePolarity.LightSurface -> clamp01 (surfLch.L - 0.16)
                                    | SurfacePolarity.DarkSurface -> clamp01 (surfLch.L + 0.22)

                                Gamut.toHex
                                    { L = bL
                                      C = max 0.045 (adjustedChroma * 0.55)
                                      H = adjustedHue }

                    let outlineBorder =
                        match locked.BorderHex with
                        | Some h when
                            (Oklch.tryContrastRatioHex h surfaceBg |> Option.defaultValue 0.0)
                            >= brief.ContrastFloors.ControlContrastFloor
                            ->
                            h
                        | _ when useExactBaseline && tSpec.BaselineCanvasOutlineBorderHex.IsSome ->
                            tSpec.BaselineCanvasOutlineBorderHex.Value
                        | _ ->
                            if tone = ToneVariant.Default || tone = ToneVariant.Subdued then
                                controlBorder
                            else
                                let prefL =
                                    match env.Polarity with
                                    | SurfacePolarity.LightSurface -> clamp01 (surfLch.L - 0.34)
                                    | SurfacePolarity.DarkSurface -> clamp01 (surfLch.L + 0.38)

                                solveBestEffortHex
                                    { L = prefL
                                      C = max 0.05 (adjustedChroma * 0.65)
                                      H = adjustedHue }
                                    { Min = 0.14; Max = 0.88 }
                                    { Min = 0.0; Max = 0.22 }
                                    [ { BackgroundHex = surfaceBg
                                        MinRatio =
                                          max env.ControlBorderMinContrast brief.ContrastFloors.ControlContrastFloor } ]

                    let solidBg =
                        match locked.SolidBgHex with
                        | Some h -> h
                        | None when locked.FgHex.IsSome -> locked.FgHex.Value
                        | None when useExactBaseline && tSpec.BaselineCanvasSolidBgHex.IsSome ->
                            tSpec.BaselineCanvasSolidBgHex.Value
                        | None ->
                            if tone = ToneVariant.Default then
                                primaryInk
                            elif tone = ToneVariant.Subdued then
                                secondaryInk
                            else
                                let prefL =
                                    match env.Polarity with
                                    | SurfacePolarity.LightSurface ->
                                        max
                                            env.SolidBgLightness.Min
                                            (min env.SolidBgLightness.Max tSpec.PreferredOklch.L)
                                    | SurfacePolarity.DarkSurface ->
                                        max env.SolidBgLightness.Min (min env.SolidBgLightness.Max 0.58)

                                Gamut.toHex
                                    { L = prefL
                                      C = max env.SolidBgChroma.Min (min env.SolidBgChroma.Max adjustedChroma)
                                      H = adjustedHue }

                    let reqOnSolid = max env.MinOnSolidContrast brief.ContrastFloors.TextContrastFloor

                    let onSolid =
                        match locked.OnSolidHex with
                        | Some h -> h
                        | None when useExactBaseline && tSpec.BaselineCanvasOnSolidHex.IsSome ->
                            tSpec.BaselineCanvasOnSolidHex.Value
                        | None ->
                            solveOnSolidHex
                                compileDiags
                                (sprintf "%s.tone.%s.on-solid" ctxName tSlug)
                                brief.PaperTemperature
                                solidBg
                                reqOnSolid
                            |> recordFatal

                    // Interaction states (10 slots)
                    let hoverShift = env.HoverLightnessShift
                    let activeShift = env.ActiveLightnessShift

                    let hoverSubtleBg =
                        if useExactBaseline && tSpec.BaselineHoverSubtleBgHex.IsSome then
                            tSpec.BaselineHoverSubtleBgHex.Value
                        else
                            shiftLightness hoverShift 1.08 subtleBg

                    let activeSubtleBg =
                        if useExactBaseline && tSpec.BaselineActiveSubtleBgHex.IsSome then
                            tSpec.BaselineActiveSubtleBgHex.Value
                        else
                            shiftLightness activeShift 1.15 subtleBg

                    let hoverFg =
                        if useExactBaseline && tSpec.BaselineHoverFgHex.IsSome then
                            tSpec.BaselineHoverFgHex.Value
                        else
                            let candidate = shiftLightness hoverShift 1.05 fg

                            match Oklch.tryContrastRatioHex candidate hoverSubtleBg with
                            | Some r when r >= brief.ContrastFloors.TextContrastFloor -> candidate
                            | _ ->
                                solveBestEffortHex
                                    (Oklch.tryFromHex candidate
                                     |> Option.defaultValue { L = 0.2; C = 0.05; H = adjustedHue })
                                    { Min = 0.04; Max = 0.98 }
                                    { Min = 0.0; Max = 0.25 }
                                    [ { BackgroundHex = hoverSubtleBg
                                        MinRatio = brief.ContrastFloors.TextContrastFloor } ]

                    let activeFg =
                        if useExactBaseline && tSpec.BaselineActiveFgHex.IsSome then
                            tSpec.BaselineActiveFgHex.Value
                        else
                            let candidate = shiftLightness activeShift 1.08 fg

                            match Oklch.tryContrastRatioHex candidate activeSubtleBg with
                            | Some r when r >= brief.ContrastFloors.TextContrastFloor -> candidate
                            | _ ->
                                solveBestEffortHex
                                    (Oklch.tryFromHex candidate
                                     |> Option.defaultValue { L = 0.16; C = 0.05; H = adjustedHue })
                                    { Min = 0.02; Max = 0.99 }
                                    { Min = 0.0; Max = 0.25 }
                                    [ { BackgroundHex = activeSubtleBg
                                        MinRatio = brief.ContrastFloors.TextContrastFloor } ]

                    let hoverSolidBg =
                        let candidate = shiftLightness hoverShift 1.04 solidBg

                        match Oklch.tryContrastRatioHex onSolid candidate with
                        | Some r when r >= reqOnSolid -> candidate
                        | _ ->
                            // Shift away from onSolid so hover preserves >= 4.5:1 OnSolid contrast.
                            let reverseShift = -hoverShift
                            let revCand = shiftLightness reverseShift 1.0 solidBg

                            match Oklch.tryContrastRatioHex onSolid revCand with
                            | Some r when r >= reqOnSolid -> revCand
                            | _ -> solidBg

                    let activeSolidBg =
                        let candidate = shiftLightness activeShift 1.06 solidBg

                        match Oklch.tryContrastRatioHex onSolid candidate with
                        | Some r when r >= reqOnSolid -> candidate
                        | _ ->
                            let reverseShift = -activeShift
                            let revCand = shiftLightness reverseShift 1.0 solidBg

                            match Oklch.tryContrastRatioHex onSolid revCand with
                            | Some r when r >= reqOnSolid -> revCand
                            | _ -> hoverSolidBg

                    // Focus border uses Brand accent border on this surface (settled after Brand tone solves, or computed directly).
                    let focusBorder =
                        if useExactBaseline && tSpec.BaselineFocusBorderHex.IsSome then
                            tSpec.BaselineFocusBorderHex.Value
                        else
                            let prefFocusL =
                                match env.Polarity with
                                | SurfacePolarity.LightSurface -> 0.56
                                | SurfacePolarity.DarkSurface -> 0.74

                            solveBestEffortHex
                                { L = prefFocusL
                                  C = max 0.08 (identityChroma * 0.85)
                                  H = identityHue }
                                { Min = 0.20; Max = 0.90 }
                                { Min = 0.0; Max = 0.22 }
                                [ { BackgroundHex = surfaceBg
                                    MinRatio = brief.ContrastFloors.ControlContrastFloor } ]

                    let idle: ResolvedToneIdle =
                        { SubtleBg = subtleBg
                          SubtleBorder = subtleBorder
                          Fg = fg
                          OutlineBorder = outlineBorder
                          SolidBg = solidBg
                          OnSolid = onSolid }

                    let states: ResolvedToneStates =
                        { HoverSubtleBg = hoverSubtleBg
                          ActiveSubtleBg = activeSubtleBg
                          HoverFg = hoverFg
                          ActiveFg = activeFg
                          FocusBorder = focusBorder
                          HoverSolidBg = hoverSolidBg
                          ActiveSolidBg = activeSolidBg
                          DisabledBg = disabledBgDefault
                          DisabledFg = disabledFgDefault
                          DisabledBorder = disabledBorderDefault }

                    idle, states

                let tonePairs = ToneMap.init solveTone
                let idleMap = ToneMap.map (fun _ (i, _) -> i) tonePairs
                let stateMap = ToneMap.map (fun _ (_, s) -> s) tonePairs

                // Focus ring & selection tokens for this surface
                let focusRingColor =
                    if useExactBaseline && grammar.Geometry.BaselineFocusRingColorHex.IsSome then
                        grammar.Geometry.BaselineFocusRingColorHex.Value
                    else
                        // On a DarkSurface (such as an inverted Chrome rail), if a locked light brand border clears >= ControlContrastFloor, honour it!
                        match env.Polarity, lockedBrand.BorderHex with
                        | SurfacePolarity.DarkSurface, Some lockedAccent when
                            (Oklch.tryContrastRatioHex lockedAccent surfaceBg |> Option.defaultValue 0.0)
                            >= brief.ContrastFloors.ControlContrastFloor
                            ->
                            lockedAccent
                        | _ -> stateMap.Brand.FocusBorder

                let selectionBg = idleMap.Brand.SubtleBg

                let selectionInk =
                    match Oklch.tryContrastRatioHex idleMap.Brand.Fg selectionBg with
                    | Some r when r >= brief.ContrastFloors.TextContrastFloor -> idleMap.Brand.Fg
                    | _ -> primaryInk

                let selectionIndicator =
                    match env.Polarity, lockedBrand.BorderHex with
                    | SurfacePolarity.DarkSurface, Some lockedAccent when
                        (Oklch.tryContrastRatioHex lockedAccent surfaceBg |> Option.defaultValue 0.0)
                        >= brief.ContrastFloors.ControlContrastFloor
                        ->
                        lockedAccent
                    | _ ->
                        match Oklch.tryContrastRatioHex idleMap.Brand.Fg surfaceBg with
                        | Some r when r >= brief.ContrastFloors.ControlContrastFloor -> idleMap.Brand.Fg
                        | _ -> focusRingColor

                // 5. Secondary Accent family (6 slots)
                let accent: ResolvedAccent =
                    let reqAccentText = max 4.5 brief.ContrastFloors.TextContrastFloor
                    let reqAccentCtrl = max 3.0 brief.ContrastFloors.ControlContrastFloor

                    let accentSubtleBg =
                        let targetL = clamp01 (surfLch.L + env.SubtleTintDeltaL * tonalScale)
                        let targetC = max 0.014 (accentChroma * env.SubtleChromaScale * distroWashScale)

                        Gamut.toHex
                            { L = targetL
                              C = targetC
                              H = accentHue }

                    let accentFg =
                        match
                            (if isLightCanvas then
                                 brief.LockedAnchors.AccentFgHex
                             else
                                 None)
                        with
                        | Some lockedFg ->
                            match Oklch.tryContrastRatioHex lockedFg surfaceBg with
                            | Some r when r + 1e-3 < reqAccentText ->
                                compileDiags.Add
                                    { Code = "LOCKED_ANCHOR_CONTRAST_LOW"
                                      Severity = DiagnosticSeverity.Warning
                                      Subject = ctxName + ".accent.fg"
                                      Message =
                                        sprintf
                                            "Locked accent fg %s against %s achieves %.2f:1 (below requested %.2f:1)."
                                            lockedFg
                                            surfaceBg
                                            r
                                            reqAccentText }
                            | _ -> ()

                            lockedFg
                        | None ->
                            let prefL =
                                match env.Polarity with
                                | SurfacePolarity.LightSurface -> min 0.48 accentPrefLightL
                                | SurfacePolarity.DarkSurface -> max 0.74 accentPrefLightL

                            solveWithRelaxation
                                compileDiags
                                (ctxName + ".accent.fg")
                                { L = prefL
                                  C = max env.ToneFgChroma.Min (min env.ToneFgChroma.Max accentChroma)
                                  H = accentHue }
                                env.ToneFgLightness
                                env.ToneFgChroma
                                [ { BackgroundHex = surfaceBg
                                    MinRatio = reqAccentText }
                                  { BackgroundHex = accentSubtleBg
                                    MinRatio = reqAccentText } ]
                            |> recordFatal

                    let accentGraphical =
                        match
                            (if isLightCanvas then
                                 brief.LockedAnchors.AccentGraphicalHex
                             else
                                 None)
                        with
                        | Some lockedGfx ->
                            match Oklch.tryContrastRatioHex lockedGfx surfaceBg with
                            | Some r when r + 1e-3 < reqAccentCtrl ->
                                compileDiags.Add
                                    { Code = "LOCKED_ANCHOR_CONTRAST_LOW"
                                      Severity = DiagnosticSeverity.Warning
                                      Subject = ctxName + ".accent.graphical"
                                      Message =
                                        sprintf
                                            "Locked accent graphical %s against %s achieves %.2f:1 (below requested %.2f:1)."
                                            lockedGfx
                                            surfaceBg
                                            r
                                            reqAccentCtrl }
                            | _ -> ()

                            lockedGfx
                        | None ->
                            let prefGfxL =
                                match env.Polarity with
                                | SurfacePolarity.LightSurface -> accentPrefLightL
                                | SurfacePolarity.DarkSurface -> max 0.66 accentPrefLightL

                            let lRangeGfx: LightnessEnvelope =
                                match env.Polarity with
                                | SurfacePolarity.LightSurface -> { Min = 0.20; Max = 0.72 }
                                | SurfacePolarity.DarkSurface -> { Min = 0.56; Max = 0.90 }

                            let cRangeGfx: ChromaEnvelope = { Min = 0.03; Max = 0.25 }

                            solveWithRelaxation
                                compileDiags
                                (ctxName + ".accent.graphical")
                                { L = prefGfxL
                                  C = max 0.05 (min 0.24 accentChroma)
                                  H = accentHue }
                                lRangeGfx
                                cRangeGfx
                                [ { BackgroundHex = surfaceBg
                                    MinRatio = reqAccentCtrl } ]
                            |> recordFatal

                    let accentOutlineBorder =
                        match brief.LockedAnchors.AccentGraphicalHex with
                        | Some lockedGfx when
                            isLightCanvas
                            && (Oklch.tryContrastRatioHex lockedGfx surfaceBg |> Option.defaultValue 0.0)
                               >= reqAccentCtrl
                            ->
                            lockedGfx
                        | _ ->
                            let lRangeBorder: LightnessEnvelope =
                                match env.Polarity with
                                | SurfacePolarity.LightSurface -> { Min = 0.18; Max = 0.72 }
                                | SurfacePolarity.DarkSurface -> { Min = 0.56; Max = 0.90 }

                            let cRangeBorder: ChromaEnvelope = { Min = 0.03; Max = 0.25 }

                            solveWithRelaxation
                                compileDiags
                                (ctxName + ".accent.outline-border")
                                { L =
                                    match env.Polarity with
                                    | SurfacePolarity.LightSurface -> accentPrefLightL
                                    | SurfacePolarity.DarkSurface -> max 0.66 accentPrefLightL
                                  C = max 0.05 (min 0.24 accentChroma)
                                  H = accentHue }
                                lRangeBorder
                                cRangeBorder
                                [ { BackgroundHex = surfaceBg
                                    MinRatio = reqAccentCtrl } ]
                            |> recordFatal

                    // Step around warm-orange/copper dead-zone: solve SolidBg against white ink vs dark ink,
                    // keeping white ink unless the accent is genuinely high-luminance (L >= 0.72).
                    let solidBg, onSolid =
                        let whitePole = "#ffffff"
                        let darkPole = "#111827"

                        let prefSolidL =
                            if accentPrefLightL >= 0.72 then
                                min 0.84 accentPrefLightL
                            else
                                min env.SolidBgLightness.Max (max env.SolidBgLightness.Min accentPrefLightL)

                        let whiteSol =
                            ContrastSolver.solve
                                { L = min 0.54 prefSolidL
                                  C = max 0.06 (min 0.24 accentChroma)
                                  H = accentHue }
                                { Min = 0.18; Max = 0.62 }
                                { Min = 0.04; Max = 0.26 }
                                [ { BackgroundHex = whitePole
                                    MinRatio = reqAccentText } ]

                        let darkSol =
                            ContrastSolver.solve
                                { L = max 0.72 prefSolidL
                                  C = max 0.06 (min 0.24 accentChroma)
                                  H = accentHue }
                                { Min = 0.66; Max = 0.90 }
                                { Min = 0.04; Max = 0.26 }
                                [ { BackgroundHex = darkPole
                                    MinRatio = reqAccentText } ]

                        let chosenSolid, chosenOnPole, onMinL, onMaxL, prefOnL =
                            match accentPrefLightL >= 0.72, darkSol, whiteSol with
                            | true, Ok d, _ -> d.Hex, darkPole, 0.08, 0.25, 0.15
                            | _, _, Ok w -> w.Hex, whitePole, 0.90, 1.00, 0.99
                            | false, Ok d, Error _ -> d.Hex, darkPole, 0.08, 0.25, 0.15
                            | _, Error _, Error _ ->
                                let relaxedSolid =
                                    solveWithRelaxation
                                        compileDiags
                                        (ctxName + ".accent.solid-bg")
                                        { L = prefSolidL
                                          C = accentChroma
                                          H = accentHue }
                                        env.SolidBgLightness
                                        env.SolidBgChroma
                                        [ { BackgroundHex = whitePole
                                            MinRatio = reqAccentText } ]
                                    |> recordFatal

                                relaxedSolid, whitePole, 0.90, 1.00, 0.99

                        match Oklch.tryContrastRatioHex chosenOnPole chosenSolid with
                        | Some r when r >= reqAccentText -> chosenSolid, chosenOnPole
                        | _ ->
                            let solvedOn =
                                solveWithRelaxation
                                    compileDiags
                                    (ctxName + ".accent.on-solid")
                                    { L = prefOnL; C = 0.01; H = accentHue }
                                    { Min = onMinL; Max = onMaxL }
                                    { Min = 0.0; Max = 0.02 }
                                    [ { BackgroundHex = chosenSolid
                                        MinRatio = reqAccentText } ]
                                |> recordFatal

                            chosenSolid, solvedOn

                    { SubtleBg = accentSubtleBg
                      Fg = accentFg
                      Graphical = accentGraphical
                      OutlineBorder = accentOutlineBorder
                      SolidBg = solidBg
                      OnSolid = onSolid }

                { Polarity = env.Polarity
                  Baselines =
                    { SurfaceBg = surfaceBg
                      PrimaryInk = primaryInk
                      SecondaryInk = secondaryInk
                      MutedInk = mutedInk
                      DecorativeRule = decorativeRule
                      ControlBorder = controlBorder
                      FocusRingColor = focusRingColor
                      SelectionBg = selectionBg
                      SelectionInk = selectionInk
                      SelectionIndicator = selectionIndicator }
                  Tones = idleMap
                  States = stateMap
                  Accent = accent }

            let lightPalettes = SurfaceMap.init (solveOneSurface ThemeMode.Light)
            let darkPalettes = SurfaceMap.init (solveOneSurface ThemeMode.Dark)

            match fatalError with
            | Some err -> Error err
            | None ->
                // Check Brand vs Critical perceptual separation on Light.Canvas and record diagnostic if below floor.
                let brandSrgb = parseSrgbOrBlack lightPalettes.Canvas.Tones.Brand.Fg
                let critSrgb = parseSrgbOrBlack lightPalettes.Canvas.Tones.Critical.Fg

                let bcSep =
                    Cvd.checkBrandCriticalSeparation brief.ContrastFloors.BrandCriticalMinDeltaE brandSrgb critSrgb

                if not bcSep.Passed then
                    compileDiags.Add
                        { Code = "BRAND_CRITICAL_SEPARATION"
                          Severity = DiagnosticSeverity.Warning
                          Subject = "tone.brand vs tone.critical"
                          Message =
                            bcSep.Diagnostic
                            |> Option.defaultValue
                                "Brand and Critical inks fall below minimum perceptual separation; pair status with icons/labels (WCAG 1.4.1)." }

                // Analytical charts (independent of brand hue per Ruling D10)
                let baseSeries =
                    match brief.ChartPreset.LockedSeriesHex with
                    | Some custom when not custom.IsEmpty -> custom
                    | _ -> grammar.Charts.DefaultSeriesHex

                let shouldOptimise =
                    match brief.ChartPreset.LockedSeriesHex with
                    | Some _ -> brief.ChartPreset.OptimisePermutation
                    | None -> brief.ChartPreset.OptimisePermutation && not isUnmodifiedBaseline

                let finalSeries =
                    if shouldOptimise && baseSeries.Length >= 2 then
                        let opts =
                            { AnalyticalPalettes.defaultSeriesOptimiserOptions with
                                AllPairsFloor = grammar.Charts.AllPairsDeltaEFloor }

                        match AnalyticalPalettes.optimiseSeriesOrderWith opts baseSeries with
                        | Ok res -> res.OrderedHex
                        | Error _ -> baseSeries
                    else
                        baseSeries

                let posHex =
                    brief.ChartPreset.PositiveHex |> Option.defaultValue grammar.Charts.PositiveHex

                let negHex =
                    brief.ChartPreset.NegativeHex |> Option.defaultValue grammar.Charts.NegativeHex

                let neuHex =
                    brief.ChartPreset.NeutralHex |> Option.defaultValue grammar.Charts.NeutralHex

                let seqSpec =
                    AnalyticalPalettes.defaultLightSequentialSpec
                        grammar.Charts.SequentialStops
                        grammar.Charts.SequentialStartHue
                        grammar.Charts.SequentialEndHue

                let seqRampHex, seqLabelHex =
                    match AnalyticalPalettes.generateSequentialRamp seqSpec with
                    | Ok r -> r.StopsHex, r.LabelHex
                    | Error _ -> [ "#f0f9ff"; "#bae6fd"; "#38bdf8"; "#0284c7"; "#075985" ], "#000000"

                let divSpec =
                    { (AnalyticalPalettes.defaultLightDivergingSpec
                          grammar.Charts.DivergingStops
                          grammar.Charts.DivergingLowHue
                          grammar.Charts.DivergingHighHue) with
                        LabelHex = seqLabelHex }

                let divRampHex, _ =
                    match AnalyticalPalettes.generateDivergingRamp divSpec with
                    | Ok r -> r.StopsHex, r.LabelHex
                    | Error _ -> [ "#3b82f6"; "#93c5fd"; "#f5f5f4"; "#fca5a5"; "#dc2626" ], seqLabelHex

                let rampLabelHex = seqLabelHex

                // Solve 8-slot CodeSyntax for Light and Dark modes (>= 4.5:1 post-gamut against Bg).
                let solveCodeSyntax (mode: ThemeMode) : ResolvedCodeSyntax =
                    let reqCode = max 4.5 brief.ContrastFloors.TextContrastFloor
                    let mSlug = ThemeMode.slug mode

                    let bgLch =
                        { L = if mode = ThemeMode.Light then 0.23 else 0.165
                          C = min 0.025 (0.015 * distroSurfaceScale)
                          H = identityHue }

                    let bgHex = Gamut.toHex bgLch

                    let solveCodeSlot
                        (slotName: string)
                        (pref: Oklch)
                        (lRange: LightnessEnvelope)
                        (cRange: ChromaEnvelope)
                        =
                        solveWithRelaxation
                            compileDiags
                            (sprintf "%s.code.%s" mSlug slotName)
                            pref
                            lRange
                            cRange
                            [ { BackgroundHex = bgHex
                                MinRatio = reqCode } ]
                        |> recordFatal

                    let fgHex =
                        solveCodeSlot
                            "fg"
                            { L = 0.90
                              C = 0.012 * distroWashScale
                              H = identityHue }
                            { Min = 0.72; Max = 0.98 }
                            { Min = 0.0; Max = 0.04 }

                    let kwHex =
                        solveCodeSlot
                            "keyword"
                            { L = 0.80
                              C = min 0.14 (0.115 * distroSolidScale)
                              H = 264.0 }
                            { Min = 0.65; Max = 0.94 }
                            { Min = 0.04; Max = 0.18 }

                    let strHex =
                        solveCodeSlot
                            "string"
                            { L = 0.85
                              C = min 0.14 (0.110 * distroSolidScale)
                              H = 92.0 }
                            { Min = 0.68; Max = 0.95 }
                            { Min = 0.04; Max = 0.18 }

                    let numHex =
                        solveCodeSlot
                            "number"
                            { L = 0.79
                              C = min 0.14 (0.115 * distroSolidScale)
                              H = 28.0 }
                            { Min = 0.65; Max = 0.94 }
                            { Min = 0.04; Max = 0.18 }

                    let comHex =
                        solveCodeSlot
                            "comment"
                            { L = 0.70
                              C = min 0.03 (0.016 * distroWashScale)
                              H = identityHue }
                            { Min = 0.56; Max = 0.90 }
                            { Min = 0.0; Max = 0.04 }

                    let typeHex =
                        solveCodeSlot
                            "type"
                            { L = 0.83
                              C = min 0.14 (0.110 * distroSolidScale)
                              H = 165.0 }
                            { Min = 0.68; Max = 0.95 }
                            { Min = 0.04; Max = 0.18 }

                    let puncHex =
                        solveCodeSlot
                            "punctuation"
                            { L = 0.77
                              C = min 0.12 (0.085 * distroSolidScale)
                              H = accentHue }
                            { Min = 0.62; Max = 0.94 }
                            { Min = 0.02; Max = 0.16 }

                    { Bg = bgHex
                      Fg = fgHex
                      Keyword = kwHex
                      String = strHex
                      Number = numHex
                      Comment = comHex
                      Type = typeHex
                      Punctuation = puncHex }

                let lightCodeSyntax = solveCodeSyntax ThemeMode.Light
                let darkCodeSyntax = solveCodeSyntax ThemeMode.Dark

                let parsePxBorder (raw: string) : float =
                    let t = raw.Trim().ToLowerInvariant()

                    let stripped =
                        if t.EndsWith "px" then
                            t.Substring(0, t.Length - 2).Trim()
                        else
                            t

                    match Json.parse stripped with
                    | Ok j -> JVal.asFloat j |> Option.defaultValue 1.0
                    | Error _ -> 1.0

                let resolvedBorderPx =
                    brief.Spatial.BorderWeightPx
                    |> Option.defaultWith (fun () -> parsePxBorder grammar.Geometry.BorderWidth)
                    |> max 0.5
                    |> min 4.0

                let resolvedTypo =
                    FontDesigner.derive grammar.Typography brief.Typography brief.Density resolvedBorderPx

                let resolvedSpatial =
                    SpatialDesigner.derive
                        grammar.Geometry
                        brief.Density
                        brief.Spatial
                        lightPalettes.Region.Baselines.SurfaceBg
                        darkPalettes.Region.Baselines.SurfaceBg
                        grammar.BoxSurfaceRules
                        grammar.AppearanceRules

                // Density-dependent spacing and button sizing
                let baseSpacing, activeButtonSize =
                    match brief.Density with
                    | DensityProfile.Compact -> grammar.Geometry.SpacingCompact, grammar.Geometry.ButtonSizeCompact
                    | DensityProfile.Standard -> grammar.Geometry.SpacingStandard, grammar.Geometry.ButtonSizeStandard
                    | DensityProfile.Spacious -> grammar.Geometry.SpacingSpacious, grammar.Geometry.ButtonSizeSpacious

                let activeSpacing = baseSpacing

                let activeRadius =
                    if brief.Spatial.CornerRadiusPx.IsSome then
                        resolvedSpatial.Radius
                    else
                        grammar.Geometry.Radius

                let activeBorderWidth =
                    if brief.Spatial.BorderWeightPx.IsSome then
                        resolvedSpatial.BorderWidth
                    else
                        grammar.Geometry.BorderWidth

                let displayFont = resolvedTypo.DisplayStack
                let readingFont = resolvedTypo.ReadingStack
                let sansFont = resolvedTypo.SansStack
                let monoFont = resolvedTypo.MonoStack

                let hasTypoScaleOverride =
                    brief.Typography.BaseSizePx.IsSome
                    || brief.Typography.ScaleRatio.IsSome
                    || brief.Typography.DisplayFontFamily.IsSome
                    || brief.Typography.ReadingFontFamily.IsSome
                    || brief.Typography.SansFontFamily.IsSome
                    || brief.Typography.MonoFontFamily.IsSome

                let activeFontScale =
                    if hasTypoScaleOverride then
                        resolvedTypo.FontScale
                    else
                        grammar.Typography.FontScale

                let activeLineHeight =
                    if
                        abs brief.Typography.LineHeightBias > 1e-6
                        || abs grammar.Typography.LineHeightBias > 1e-6
                    then
                        resolvedTypo.LineHeight
                    else
                        grammar.Typography.LineHeight

                // Legacy hover/active borders on Light.Canvas
                let legacyHoverBorders =
                    ToneMap.init (fun tone ->
                        let tSpec = ToneMap.get tone grammar.Tones

                        if isUnmodifiedBaseline && tSpec.BaselineHoverBorderHex.IsSome then
                            tSpec.BaselineHoverBorderHex.Value
                        else
                            let baseB = (ToneMap.get tone lightPalettes.Canvas.Tones).SubtleBorder
                            shiftLightness grammar.LightSurfaces.Canvas.HoverLightnessShift 1.08 baseB)

                let legacyActiveBorders =
                    ToneMap.init (fun tone ->
                        let tSpec = ToneMap.get tone grammar.Tones

                        if isUnmodifiedBaseline && tSpec.BaselineActiveBorderHex.IsSome then
                            tSpec.BaselineActiveBorderHex.Value
                        else
                            let baseB = (ToneMap.get tone lightPalettes.Canvas.Tones).SubtleBorder
                            shiftLightness grammar.LightSurfaces.Canvas.ActiveLightnessShift 1.15 baseB)

                // Build ThemeSpecification with DTCG `{token.path}` aliases for foundational anchors and shared surface slots!
                let specTokens = ResizeArray<SpecToken>()

                let addTok (name: string) (typ: string) (value: string) (desc: string option) =
                    specTokens.Add
                        { Name = name
                          Type = typ
                          Value = value
                          Description = desc }

                // Foundational palette anchors
                addTok
                    "palette.paper.light"
                    "color"
                    lightPalettes.Canvas.Baselines.SurfaceBg
                    (Some "Primary light canvas working surface.")

                addTok
                    "palette.ink.light"
                    "color"
                    lightPalettes.Canvas.Baselines.PrimaryInk
                    (Some "Primary light canvas body ink.")

                addTok
                    "palette.paper.dark"
                    "color"
                    darkPalettes.Canvas.Baselines.SurfaceBg
                    (Some "Primary dark canvas working surface.")

                addTok
                    "palette.ink.dark"
                    "color"
                    darkPalettes.Canvas.Baselines.PrimaryInk
                    (Some "Primary dark canvas body ink.")

                addTok
                    "palette.brand.primary"
                    "color"
                    lightPalettes.Canvas.Tones.Brand.Fg
                    (Some "Primary brand identity foreground accent.")

                addTok
                    "palette.brand.on-solid"
                    "color"
                    lightPalettes.Canvas.Tones.Brand.OnSolid
                    (Some "Contrast-verified foreground ink over solid brand actions.")

                addTok
                    "palette.critical.primary"
                    "color"
                    lightPalettes.Canvas.Tones.Critical.Fg
                    (Some "Critical status foreground ink.")

                let emitModeTokens (mode: ThemeMode) (surfaces: SurfaceMap<SurfacePalette>) =
                    let canvasPal = surfaces.Canvas
                    let canvasPfx = surfacePrefix mode ConcreteSurface.Canvas

                    for surf, pal in SurfaceMap.toList surfaces do
                        let pfx = surfacePrefix mode surf
                        let isCanvas = (surf = ConcreteSurface.Canvas)

                        let aliasOrLiteral (canvasField: string) (canvasVal: string) (curVal: string) =
                            if not isCanvas && curVal = canvasVal then
                                sprintf "{%s.%s}" canvasPfx canvasField
                            else
                                curVal

                        addTok (pfx + ".surface.polarity") "string" (SurfacePolarity.toString pal.Polarity) None

                        let bgValue =
                            if isCanvas then
                                (if mode = ThemeMode.Light then
                                     "{palette.paper.light}"
                                 else
                                     "{palette.paper.dark}")
                            else
                                aliasOrLiteral "surface.bg" canvasPal.Baselines.SurfaceBg pal.Baselines.SurfaceBg

                        let pInkValue =
                            if isCanvas then
                                (if mode = ThemeMode.Light then
                                     "{palette.ink.light}"
                                 else
                                     "{palette.ink.dark}")
                            else
                                aliasOrLiteral
                                    "surface.primary-ink"
                                    canvasPal.Baselines.PrimaryInk
                                    pal.Baselines.PrimaryInk

                        addTok (pfx + ".surface.bg") "color" bgValue None
                        addTok (pfx + ".surface.primary-ink") "color" pInkValue None

                        addTok
                            (pfx + ".surface.secondary-ink")
                            "color"
                            (aliasOrLiteral
                                "surface.secondary-ink"
                                canvasPal.Baselines.SecondaryInk
                                pal.Baselines.SecondaryInk)
                            None

                        addTok
                            (pfx + ".surface.muted-ink")
                            "color"
                            (aliasOrLiteral "surface.muted-ink" canvasPal.Baselines.MutedInk pal.Baselines.MutedInk)
                            None

                        addTok
                            (pfx + ".surface.decorative-rule")
                            "color"
                            (aliasOrLiteral
                                "surface.decorative-rule"
                                canvasPal.Baselines.DecorativeRule
                                pal.Baselines.DecorativeRule)
                            None

                        addTok
                            (pfx + ".surface.control-border")
                            "color"
                            (aliasOrLiteral
                                "surface.control-border"
                                canvasPal.Baselines.ControlBorder
                                pal.Baselines.ControlBorder)
                            None

                        addTok
                            (pfx + ".surface.focus-ring-color")
                            "color"
                            (aliasOrLiteral
                                "surface.focus-ring-color"
                                canvasPal.Baselines.FocusRingColor
                                pal.Baselines.FocusRingColor)
                            None

                        addTok
                            (pfx + ".surface.selection-bg")
                            "color"
                            (aliasOrLiteral
                                "surface.selection-bg"
                                canvasPal.Baselines.SelectionBg
                                pal.Baselines.SelectionBg)
                            None

                        addTok
                            (pfx + ".surface.selection-ink")
                            "color"
                            (aliasOrLiteral
                                "surface.selection-ink"
                                canvasPal.Baselines.SelectionInk
                                pal.Baselines.SelectionInk)
                            None

                        addTok
                            (pfx + ".surface.selection-indicator")
                            "color"
                            (aliasOrLiteral
                                "surface.selection-indicator"
                                canvasPal.Baselines.SelectionIndicator
                                pal.Baselines.SelectionIndicator)
                            None

                        for tone, idle in ToneMap.toList pal.Tones do
                            let tSlug = ToneMap.toneSlug tone
                            let cIdle = ToneMap.get tone canvasPal.Tones
                            let tf fName = sprintf "tone.%s.%s" tSlug fName

                            addTok
                                (pfx + "." + tf "subtle-bg")
                                "color"
                                (aliasOrLiteral (tf "subtle-bg") cIdle.SubtleBg idle.SubtleBg)
                                None

                            addTok
                                (pfx + "." + tf "subtle-border")
                                "color"
                                (aliasOrLiteral (tf "subtle-border") cIdle.SubtleBorder idle.SubtleBorder)
                                None

                            let fgVal =
                                if isCanvas && mode = ThemeMode.Light && tone = ToneVariant.Brand then
                                    "{palette.brand.primary}"
                                elif isCanvas && mode = ThemeMode.Light && tone = ToneVariant.Critical then
                                    "{palette.critical.primary}"
                                else
                                    aliasOrLiteral (tf "fg") cIdle.Fg idle.Fg

                            addTok (pfx + "." + tf "fg") "color" fgVal None

                            addTok
                                (pfx + "." + tf "outline-border")
                                "color"
                                (aliasOrLiteral (tf "outline-border") cIdle.OutlineBorder idle.OutlineBorder)
                                None

                            addTok
                                (pfx + "." + tf "solid-bg")
                                "color"
                                (aliasOrLiteral (tf "solid-bg") cIdle.SolidBg idle.SolidBg)
                                None

                            let onSolidVal =
                                if isCanvas && mode = ThemeMode.Light && tone = ToneVariant.Brand then
                                    "{palette.brand.on-solid}"
                                else
                                    aliasOrLiteral (tf "on-solid") cIdle.OnSolid idle.OnSolid

                            addTok (pfx + "." + tf "on-solid") "color" onSolidVal None

                        addTok
                            (pfx + ".accent.subtle-bg")
                            "color"
                            (aliasOrLiteral "accent.subtle-bg" canvasPal.Accent.SubtleBg pal.Accent.SubtleBg)
                            None

                        addTok
                            (pfx + ".accent.fg")
                            "color"
                            (aliasOrLiteral "accent.fg" canvasPal.Accent.Fg pal.Accent.Fg)
                            None

                        addTok
                            (pfx + ".accent.graphical")
                            "color"
                            (aliasOrLiteral "accent.graphical" canvasPal.Accent.Graphical pal.Accent.Graphical)
                            None

                        addTok
                            (pfx + ".accent.outline-border")
                            "color"
                            (aliasOrLiteral
                                "accent.outline-border"
                                canvasPal.Accent.OutlineBorder
                                pal.Accent.OutlineBorder)
                            None

                        addTok
                            (pfx + ".accent.solid-bg")
                            "color"
                            (aliasOrLiteral "accent.solid-bg" canvasPal.Accent.SolidBg pal.Accent.SolidBg)
                            None

                        addTok
                            (pfx + ".accent.on-solid")
                            "color"
                            (aliasOrLiteral "accent.on-solid" canvasPal.Accent.OnSolid pal.Accent.OnSolid)
                            None

                        for tone, st in ToneMap.toList pal.States do
                            let tSlug = ToneMap.toneSlug tone
                            let cSt = ToneMap.get tone canvasPal.States
                            let sf fName = sprintf "state.%s.%s" tSlug fName

                            addTok
                                (pfx + "." + sf "hover-subtle-bg")
                                "color"
                                (aliasOrLiteral (sf "hover-subtle-bg") cSt.HoverSubtleBg st.HoverSubtleBg)
                                None

                            addTok
                                (pfx + "." + sf "active-subtle-bg")
                                "color"
                                (aliasOrLiteral (sf "active-subtle-bg") cSt.ActiveSubtleBg st.ActiveSubtleBg)
                                None

                            addTok
                                (pfx + "." + sf "hover-fg")
                                "color"
                                (aliasOrLiteral (sf "hover-fg") cSt.HoverFg st.HoverFg)
                                None

                            addTok
                                (pfx + "." + sf "active-fg")
                                "color"
                                (aliasOrLiteral (sf "active-fg") cSt.ActiveFg st.ActiveFg)
                                None

                            addTok
                                (pfx + "." + sf "focus-border")
                                "color"
                                (aliasOrLiteral (sf "focus-border") cSt.FocusBorder st.FocusBorder)
                                None

                            addTok
                                (pfx + "." + sf "hover-solid-bg")
                                "color"
                                (aliasOrLiteral (sf "hover-solid-bg") cSt.HoverSolidBg st.HoverSolidBg)
                                None

                            addTok
                                (pfx + "." + sf "active-solid-bg")
                                "color"
                                (aliasOrLiteral (sf "active-solid-bg") cSt.ActiveSolidBg st.ActiveSolidBg)
                                None

                            addTok
                                (pfx + "." + sf "disabled-bg")
                                "color"
                                (aliasOrLiteral (sf "disabled-bg") cSt.DisabledBg st.DisabledBg)
                                None

                            addTok
                                (pfx + "." + sf "disabled-fg")
                                "color"
                                (aliasOrLiteral (sf "disabled-fg") cSt.DisabledFg st.DisabledFg)
                                None

                            addTok
                                (pfx + "." + sf "disabled-border")
                                "color"
                                (aliasOrLiteral (sf "disabled-border") cSt.DisabledBorder st.DisabledBorder)
                                None

                emitModeTokens ThemeMode.Light lightPalettes
                emitModeTokens ThemeMode.Dark darkPalettes

                let emitCodeTokens (mode: ThemeMode) (syn: ResolvedCodeSyntax) =
                    let cp = sprintf "%s.code." (ThemeMode.slug mode)
                    addTok (cp + "bg") "color" syn.Bg None
                    addTok (cp + "fg") "color" syn.Fg None
                    addTok (cp + "keyword") "color" syn.Keyword None
                    addTok (cp + "string") "color" syn.String None
                    addTok (cp + "number") "color" syn.Number None
                    addTok (cp + "comment") "color" syn.Comment None
                    addTok (cp + "type") "color" syn.Type None
                    addTok (cp + "punctuation") "color" syn.Punctuation None

                emitCodeTokens ThemeMode.Light lightCodeSyntax
                emitCodeTokens ThemeMode.Dark darkCodeSyntax

                // Scale & geometry tokens
                addTok "scale.font.display" "fontFamily" displayFont None
                addTok "scale.font.reading" "fontFamily" readingFont None
                addTok "scale.font.sans" "fontFamily" sansFont None
                addTok "scale.font.mono" "fontFamily" monoFont None

                addTok "scale.text.xs" "dimension" activeFontScale.Xs None
                addTok "scale.text.sm" "dimension" activeFontScale.Sm None
                addTok "scale.text.base" "dimension" activeFontScale.Base None
                addTok "scale.text.lg" "dimension" activeFontScale.Lg None
                addTok "scale.text.xl" "dimension" activeFontScale.Xl None
                addTok "scale.text.2xl" "dimension" activeFontScale.XXl None
                addTok "scale.text.3xl" "dimension" activeFontScale.XXXl None

                addTok "scale.font-weight.regular" "fontWeight" (string grammar.Typography.FontWeight.Regular) None
                addTok "scale.font-weight.medium" "fontWeight" (string grammar.Typography.FontWeight.Medium) None
                addTok "scale.font-weight.semibold" "fontWeight" (string grammar.Typography.FontWeight.Semibold) None
                addTok "scale.font-weight.bold" "fontWeight" (string grammar.Typography.FontWeight.Bold) None

                addTok "scale.line-height.tight" "number" (string activeLineHeight.Tight) None
                addTok "scale.line-height.normal" "number" (string activeLineHeight.Normal) None
                addTok "scale.line-height.relaxed" "number" (string activeLineHeight.Relaxed) None

                addTok "scale.control-height.sm" "dimension" resolvedTypo.ControlHeight.Sm None
                addTok "scale.control-height.md" "dimension" resolvedTypo.ControlHeight.Md None
                addTok "scale.control-height.lg" "dimension" resolvedTypo.ControlHeight.Lg None

                addTok "scale.measure" "dimension" resolvedSpatial.Measure None
                addTok "scale.gutter" "dimension" resolvedSpatial.Gutter None

                let emitSpatialAutoTokens (mode: ThemeMode) (sec: Fuaran.UI.ColourDesigner.SectionAutoTokens) =
                    let sp = sprintf "%s.spatial." (ThemeMode.slug mode)
                    addTok (sp + "section-auto-bg") "color" sec.SectionAutoBg None
                    addTok (sp + "section-auto-border-width") "dimension" sec.SectionAutoBorderWidth None
                    addTok (sp + "section-auto-border-color") "color" sec.SectionAutoBorderColor None
                    addTok (sp + "section-auto-rule-top") "string" sec.SectionAutoRuleTop None
                    addTok (sp + "section-auto-shadow") "string" sec.SectionAutoShadow None
                    addTok (sp + "section-auto-radius") "dimension" sec.SectionAutoRadius None
                    addTok (sp + "section-auto-padding") "dimension" sec.SectionAutoPadding None
                    addTok (sp + "aside-auto-rule-start") "string" sec.AsideAutoRuleStart None

                emitSpatialAutoTokens ThemeMode.Light resolvedSpatial.LightSectionAuto
                emitSpatialAutoTokens ThemeMode.Dark resolvedSpatial.DarkSectionAuto

                addTok "scale.space.xs" "dimension" activeSpacing.Xs None
                addTok "scale.space.sm" "dimension" activeSpacing.Sm None
                addTok "scale.space.md" "dimension" activeSpacing.Md None
                addTok "scale.space.lg" "dimension" activeSpacing.Lg None
                addTok "scale.space.xl" "dimension" activeSpacing.Xl None

                addTok "scale.radius.sm" "dimension" activeRadius.Sm None
                addTok "scale.radius.md" "dimension" activeRadius.Md None
                addTok "scale.radius.lg" "dimension" activeRadius.Lg None
                addTok "scale.radius.full" "dimension" activeRadius.Full None
                addTok "scale.border.width" "dimension" activeBorderWidth None

                addTok "scale.button.pad-y" "dimension" activeButtonSize.PadY None
                addTok "scale.button.pad-x" "dimension" activeButtonSize.PadX None
                addTok "scale.button.font-size" "dimension" activeButtonSize.FontSize None

                addTok "scale.focus-ring.width" "dimension" grammar.Geometry.FocusRingWidth None
                addTok "scale.focus-ring.offset" "dimension" grammar.Geometry.FocusRingOffset None
                addTok "scale.focus-ring.style" "string" grammar.Geometry.FocusRingStyle None

                addTok "scale.tab.padding-y" "dimension" grammar.Geometry.TabPaddingY None
                addTok "scale.tab.padding-x" "dimension" grammar.Geometry.TabPaddingX None
                addTok "scale.tab.indicator-height" "dimension" grammar.Geometry.TabIndicatorHeight None

                addTok "scale.breakpoint.sm" "dimension" grammar.Geometry.Breakpoints.Sm None
                addTok "scale.breakpoint.md" "dimension" grammar.Geometry.Breakpoints.Md None
                addTok "scale.breakpoint.lg" "dimension" grammar.Geometry.Breakpoints.Lg None

                for tone, hb in ToneMap.toList legacyHoverBorders do
                    addTok ("legacy.hover-border." + ToneMap.toneSlug tone) "color" hb None

                for tone, ab in ToneMap.toList legacyActiveBorders do
                    addTok ("legacy.active-border." + ToneMap.toneSlug tone) "color" ab None

                // Chart tokens
                for idx, hex in List.indexed finalSeries do
                    addTok (sprintf "chart.series.%d" (idx + 1)) "color" hex None

                addTok "chart.positive" "color" posHex None
                addTok "chart.negative" "color" negHex None
                addTok "chart.neutral" "color" neuHex None

                for idx, hex in List.indexed seqRampHex do
                    addTok (sprintf "chart.ramp.sequential.%d" (idx + 1)) "color" hex None

                for idx, hex in List.indexed divRampHex do
                    addTok (sprintf "chart.ramp.diverging.%d" (idx + 1)) "color" hex None

                addTok "chart.ramp.label-ink" "color" rampLabelHex None

                // Merge carried manifest invariants (separating any promoted perceptual DesignerInvariants)
                let extraManifestInvs = ResizeArray<Invariant>()
                let extraDesignerInvs = ResizeArray<WeightedDesignerInvariant>()

                for inv in brief.CarriedInvariants do
                    match DesignerInvariant.tryFromManifestInvariant inv with
                    | Ok(Some dInv) -> extraDesignerInvs.Add dInv
                    | _ -> extraManifestInvs.Add inv

                let lastSpecTok = specTokens.Count - 1

                let tokenList =
                    [ for i = 0 to lastSpecTok do
                          yield specTokens[i] ]

                let mergedManifestInvs =
                    let extraList =
                        let lastE = extraManifestInvs.Count - 1

                        [ for i = 0 to lastE do
                              yield extraManifestInvs[i] ]

                    (grammar.ManifestInvariants @ extraList) |> List.distinct

                let mergedDesignerInvs =
                    let extraList =
                        let lastD = extraDesignerInvs.Count - 1

                        [ for i = 0 to lastD do
                              yield extraDesignerInvs[i] ]

                    (grammar.DesignerInvariants @ extraList) |> List.distinct

                let themeSpec: ThemeSpecification =
                    { Meta =
                        { Name = brief.Name
                          Version = brief.Version
                          Description = brief.Description }
                      DesignLanguageId = grammar.Id
                      DesignLanguageVersion = grammar.Version
                      ChromaticDistribution = brief.ChromaticDistribution
                      TonalDepth = brief.TonalDepth
                      Typography = brief.Typography
                      Spatial = brief.Spatial
                      Tokens = tokenList
                      BoxSurfaceRules = resolvedSpatial.BoxSurfaceRules
                      AppearanceRules = resolvedSpatial.AppearanceRules
                      DefaultAppearance = grammar.DefaultAppearance
                      ComponentOverrides = []
                      ManifestInvariants = mergedManifestInvs
                      DesignerInvariants = mergedDesignerInvs }

                match resolveSpecification grammar themeSpec with
                | Error e -> Error e
                | Ok(resolved, verifyDiags) ->
                    let lastC = compileDiags.Count - 1

                    let allDiags =
                        [ for i = 0 to lastC do
                              yield compileDiags[i]
                          yield! verifyDiags ]

                    Ok(themeSpec, resolved, allDiags)

    /// Apply a sequence of targeted `SpecPatchOp` edits to a `ThemeSpecification`, re-resolve it under `grammar`,
    /// and compute a structured `SemanticDiffSummary` reporting token diffs, resolved colour changes (with OKLab `DeltaE * 100`),
    /// and affected surfaces and token families.
    let patchSpecification
        (grammar: DesignLanguageSpec)
        (beforeSpec: ThemeSpecification)
        (ops: SpecPatchOp list)
        : Result<ThemeSpecification * ResolvedTheme * SemanticDiffSummary * CompileDiagnostic list, CompileError> =
        match resolveSpecification grammar beforeSpec with
        | Error e -> Error e
        | Ok(beforeResolved, _) ->
            let applyOne (spec: ThemeSpecification) (op: SpecPatchOp) : ThemeSpecification =
                match op with
                | SpecPatchOp.SetToken(name, typ, value, desc) ->
                    let exists = spec.Tokens |> List.exists (fun t -> t.Name = name)

                    let updatedTokens =
                        if exists then
                            spec.Tokens
                            |> List.map (fun t ->
                                if t.Name = name then
                                    { Name = name
                                      Type = if typ = "" then t.Type else typ
                                      Value = value
                                      Description = desc |> Option.orElse t.Description }
                                else
                                    t)
                        else
                            spec.Tokens
                            @ [ { Name = name
                                  Type = if typ = "" then "color" else typ
                                  Value = value
                                  Description = desc } ]

                    { spec with Tokens = updatedTokens }
                | SpecPatchOp.RemoveToken name ->
                    { spec with
                        Tokens = spec.Tokens |> List.filter (fun t -> t.Name <> name) }
                | SpecPatchOp.SetComponentOverride ov ->
                    let filtered =
                        spec.ComponentOverrides
                        |> List.filter (fun existing ->
                            not (
                                existing.NodeKind.ToLowerInvariant() = ov.NodeKind.ToLowerInvariant()
                                && existing.Mode = ov.Mode
                                && existing.Surface = ov.Surface
                                && existing.Tone = ov.Tone
                                && existing.Appearance = ov.Appearance
                            ))

                    { spec with
                        ComponentOverrides = filtered @ [ ov ] }
                | SpecPatchOp.ClearComponentOverrides kindOpt ->
                    let remaining =
                        match kindOpt with
                        | None -> []
                        | Some k ->
                            let kl = k.Trim().ToLowerInvariant()

                            spec.ComponentOverrides
                            |> List.filter (fun ov -> ov.NodeKind.Trim().ToLowerInvariant() <> kl)

                    { spec with
                        ComponentOverrides = remaining }
                | SpecPatchOp.SetAutoBoxSurface(role, surfOpt) ->
                    let withoutRole = spec.BoxSurfaceRules |> List.filter (fun r -> r.BoxRole <> role)

                    let nextRules =
                        match surfOpt with
                        | None -> withoutRole
                        | Some s -> { BoxRole = role; Surface = s } :: withoutRole

                    { spec with
                        BoxSurfaceRules = nextRules }
                | SpecPatchOp.SetDesignerInvariant wInv ->
                    let k = DesignerInvariant.kind wInv.Invariant

                    let filtered =
                        spec.DesignerInvariants
                        |> List.filter (fun existing -> DesignerInvariant.kind existing.Invariant <> k)

                    { spec with
                        DesignerInvariants = filtered @ [ wInv ] }

            let afterSpec = ops |> List.fold applyOne beforeSpec

            match resolveSpecification grammar afterSpec with
            | Error e -> Error e
            | Ok(afterResolved, afterDiags) ->
                // 1. Token-level diffs
                let beforeTokMap =
                    beforeSpec.Tokens
                    |> List.fold (fun acc t -> Map.add t.Name t.Value acc) Map.empty

                let afterTokMap =
                    afterSpec.Tokens
                    |> List.fold (fun acc t -> Map.add t.Name t.Value acc) Map.empty

                let allNames =
                    (beforeSpec.Tokens |> List.map _.Name) @ (afterSpec.Tokens |> List.map _.Name)
                    |> List.distinct
                    |> List.sort

                let tokenChanges =
                    allNames
                    |> List.choose (fun n ->
                        let b = Map.tryFind n beforeTokMap
                        let a = Map.tryFind n afterTokMap

                        if b <> a then
                            Some
                                { TokenName = n
                                  PreviousValue = b
                                  CurrentValue = a }
                        else
                            None)

                // 2. Resolved colour slot diffs across 2 modes * 5 surfaces * 122 slots
                let colourChanges = ResizeArray<ResolvedSlotChange>()
                let mutable maxDe = 0.0

                for mode in ThemeMode.all do
                    for surf in ConcreteSurface.all do
                        let bPal = ResolvedTheme.surfacePalette mode surf beforeResolved
                        let aPal = ResolvedTheme.surfacePalette mode surf afterResolved

                        let bVars =
                            (ResolvedTheme.surfaceCssVariables bPal
                             @ ResolvedTheme.accentCssVariables bPal.Accent)
                            |> List.toArray

                        let aVars =
                            (ResolvedTheme.surfaceCssVariables aPal
                             @ ResolvedTheme.accentCssVariables aPal.Accent)
                            |> List.toArray

                        let len = min bVars.Length aVars.Length
                        let last = len - 1

                        for i = 0 to last do
                            let varName, bHex = bVars[i]
                            let _, aHex = aVars[i]

                            if bHex <> aHex then
                                let de = Cvd.tryDeltaEHex VisionMode.Normal bHex aHex |> Option.defaultValue 0.0

                                if de > maxDe then
                                    maxDe <- de

                                colourChanges.Add
                                    { Mode = mode
                                      Surface = surf
                                      CssVar = varName
                                      BeforeHex = bHex
                                      AfterHex = aHex
                                      DeltaE = de }

                    let bSyn =
                        ResolvedTheme.codeSyntax mode beforeResolved
                        |> ResolvedTheme.codeSyntaxCssVariables
                        |> List.toArray

                    let aSyn =
                        ResolvedTheme.codeSyntax mode afterResolved
                        |> ResolvedTheme.codeSyntaxCssVariables
                        |> List.toArray

                    let synLen = min bSyn.Length aSyn.Length
                    let synLast = synLen - 1

                    for i = 0 to synLast do
                        let varName, bHex = bSyn[i]
                        let _, aHex = aSyn[i]

                        if bHex <> aHex then
                            let de = Cvd.tryDeltaEHex VisionMode.Normal bHex aHex |> Option.defaultValue 0.0

                            if de > maxDe then
                                maxDe <- de

                            colourChanges.Add
                                { Mode = mode
                                  Surface = ConcreteSurface.Canvas
                                  CssVar = varName
                                  BeforeHex = bHex
                                  AfterHex = aHex
                                  DeltaE = de }

                let lastCol = colourChanges.Count - 1

                let colourChangeList =
                    [ for i = 0 to lastCol do
                          yield colourChanges[i] ]

                // 3. Scale & Design Studio structural token diffs
                let bScale =
                    (ResolvedTheme.scaleCssVariables beforeResolved.Scale
                     @ FontDesigner.controlHeightCssVariables beforeResolved.Typography
                     @ SpatialDesigner.spatialCssVariables ThemeMode.Light beforeResolved.Spatial)
                    |> Map.ofList

                let aScale =
                    ResolvedTheme.scaleCssVariables afterResolved.Scale
                    @ FontDesigner.controlHeightCssVariables afterResolved.Typography
                    @ SpatialDesigner.spatialCssVariables ThemeMode.Light afterResolved.Spatial

                let scaleChanges =
                    aScale
                    |> List.choose (fun (k, aVal) ->
                        match Map.tryFind k bScale with
                        | Some bVal when bVal <> aVal -> Some(k, bVal, aVal)
                        | _ -> None)

                let affectedSurfaces =
                    colourChangeList |> List.map (fun c -> c.Mode, c.Surface) |> List.distinct

                let affectedFamilies =
                    (tokenChanges |> List.map (fun tc -> tc.TokenName.Split('.')[0]))
                    @ (scaleChanges |> List.map (fun (k, _, _) -> k.TrimStart('-').Split('-')[1]))
                    |> List.distinct
                    |> List.sort

                let summaryText =
                    sprintf
                        "%d token edit(s) updated %d resolved colour slot(s) across %d surface context(s) and %d scale token(s) (max OKLab DeltaE = %.1f)."
                        tokenChanges.Length
                        colourChangeList.Length
                        affectedSurfaces.Length
                        scaleChanges.Length
                        maxDe

                let summary: SemanticDiffSummary =
                    { TokenChanges = tokenChanges
                      ResolvedColourChanges = colourChangeList
                      ScaleChanges = scaleChanges
                      AffectedSurfaces = affectedSurfaces
                      AffectedFamilies = affectedFamilies
                      MaxDeltaE = maxDe
                      SummaryText = summaryText }

                Ok(afterSpec, afterResolved, summary, afterDiags)

    /// Project a `ResolvedTheme`'s chart tokens to `Fuaran.UI.Types.ChartTokens`.
    let toChartTokens (theme: ResolvedTheme) : ChartTokens =
        { Series = theme.Scale.ChartSeriesHex |> List.map ColorVar.Hex
          Positive = ColorVar.Hex theme.Scale.ChartPositiveHex
          Negative = ColorVar.Hex theme.Scale.ChartNegativeHex
          Neutral = ColorVar.Hex theme.Scale.ChartNeutralHex }

    /// Project a `ResolvedTheme` to a self-contained Fable-portable `ResolvedChartStyle`
    /// (categorical series, status triple, sequential and diverging heatmap ramps, ramp label ink, and sans font stack).
    let toChartStyle (theme: ResolvedTheme) : ResolvedChartStyle =
        { SeriesHex = theme.Scale.ChartSeriesHex
          PositiveHex = theme.Scale.ChartPositiveHex
          NegativeHex = theme.Scale.ChartNegativeHex
          NeutralHex = theme.Scale.ChartNeutralHex
          SequentialRampHex = theme.SequentialRampHex
          DivergingRampHex = theme.DivergingRampHex
          RampLabelHex = theme.RampLabelHex
          FontFamily = theme.Scale.FontSans }

    /// Project `ResolvedTheme.Light.Canvas` and `ResolvedTheme.Scale` deterministically to a legacy `Fuaran.UI.Types.Theme`
    /// Project a `ResolvedTheme` onto `Fuaran.UI.Types.Theme` covering all 191 `:root` tokens
    /// (reproducing `Fuaran.UI.Defaults.theme` field-for-field when compiled from `FuaranReference`).
    let toLegacyTheme (theme: ResolvedTheme) : Theme =
        let canvas = theme.Light.Canvas

        let toStops (t: ResolvedToneIdle) : ToneStops =
            { Background = ColorVar.Hex t.SubtleBg
              Foreground = ColorVar.Hex t.Fg
              Border = ColorVar.Hex t.SubtleBorder
              OutlineBorder = ColorVar.Hex t.OutlineBorder
              SolidBackground = ColorVar.Hex t.SolidBg
              OnSolid = ColorVar.Hex t.OnSolid }

        let idleStops (tone: ToneVariant) : ToneStops = toStops (ToneMap.get tone canvas.Tones)

        let stateStops (tone: ToneVariant) : ToneStateStops =
            let s = ToneMap.get tone canvas.States

            { HoverBg = ColorVar.Hex s.HoverSubtleBg
              ActiveBg = ColorVar.Hex s.ActiveSubtleBg
              HoverFg = ColorVar.Hex s.HoverFg
              ActiveFg = ColorVar.Hex s.ActiveFg
              FocusBorder = ColorVar.Hex s.FocusBorder
              HoverSolidBg = ColorVar.Hex s.HoverSolidBg
              ActiveSolidBg = ColorVar.Hex s.ActiveSolidBg
              DisabledBg = ColorVar.Hex s.DisabledBg
              DisabledFg = ColorVar.Hex s.DisabledFg
              DisabledBorder = ColorVar.Hex s.DisabledBorder }

        let brandFg = canvas.Tones.Brand.Fg
        let brandHoverFg = canvas.States.Brand.HoverFg
        let subduedFg = canvas.Tones.Subdued.Fg
        let subduedBg = canvas.Tones.Subdued.SubtleBg
        let defaultBg = canvas.Tones.Default.SubtleBg
        let defaultBorder = canvas.Tones.Default.SubtleBorder
        let b = canvas.Baselines
        let ac = canvas.Accent
        let cs = theme.LightCodeSyntax

        { Surfaces =
            { SurfaceBg = ColorVar.Hex b.SurfaceBg
              SurfaceInk = ColorVar.Hex b.PrimaryInk
              SurfaceSecondaryInk = ColorVar.Hex b.SecondaryInk
              SurfaceMutedInk = ColorVar.Hex b.MutedInk
              SurfaceRule = ColorVar.Hex b.DecorativeRule
              SurfaceControlBorder = ColorVar.Hex b.ControlBorder
              FocusRingColor = ColorVar.Hex b.FocusRingColor
              SelectionBg = ColorVar.Hex b.SelectionBg
              SelectionFg = ColorVar.Hex b.SelectionInk
              SelectionIndicator = ColorVar.Hex b.SelectionIndicator }
          Tones =
            { Default = idleStops ToneVariant.Default
              Subdued = idleStops ToneVariant.Subdued
              Brand = idleStops ToneVariant.Brand
              Success = idleStops ToneVariant.Success
              Warning = idleStops ToneVariant.Warning
              Critical = idleStops ToneVariant.Critical
              Info = idleStops ToneVariant.Info }
          ToneStates =
            { Default = stateStops ToneVariant.Default
              Subdued = stateStops ToneVariant.Subdued
              Brand = stateStops ToneVariant.Brand
              Success = stateStops ToneVariant.Success
              Warning = stateStops ToneVariant.Warning
              Critical = stateStops ToneVariant.Critical
              Info = stateStops ToneVariant.Info }
          Fonts =
            { Display = theme.Scale.FontDisplay
              Sans = theme.Scale.FontSans
              Mono = theme.Scale.FontMono }
          Spacing = theme.Scale.Spacing
          FontScale = theme.Scale.FontScale
          FontWeight = theme.Scale.FontWeight
          LineHeight = theme.Scale.LineHeight
          Radius = theme.Scale.Radius
          ButtonSize =
            { PadY = theme.Scale.ButtonPadY
              PadX = theme.Scale.ButtonPadX
              FontSize = theme.ButtonFontSize }
          BorderWidth = theme.Scale.BorderWidth
          FocusRing =
            { Width = theme.Scale.FocusRingWidth
              Offset = theme.Scale.FocusRingOffset
              Style = theme.FocusRingStyle }
          Accent =
            { SubtleBg = ColorVar.Hex ac.SubtleBg
              Fg = ColorVar.Hex ac.Fg
              Graphical = ColorVar.Hex ac.Graphical
              OutlineBorder = ColorVar.Hex ac.OutlineBorder
              SolidBg = ColorVar.Hex ac.SolidBg
              OnSolid = ColorVar.Hex ac.OnSolid }
          CodeSyntax =
            { Bg = ColorVar.Hex cs.Bg
              Fg = ColorVar.Hex cs.Fg
              Keyword = ColorVar.Hex cs.Keyword
              String = ColorVar.Hex cs.String
              Number = ColorVar.Hex cs.Number
              Comment = ColorVar.Hex cs.Comment
              Type = ColorVar.Hex cs.Type
              Punctuation = ColorVar.Hex cs.Punctuation }
          ControlHeight =
            { Sm = theme.Typography.ControlHeight.Sm
              Md = theme.Typography.ControlHeight.Md
              Lg = theme.Typography.ControlHeight.Lg }
          Measure = theme.Spatial.Measure
          Gutter = theme.Spatial.Gutter
          SectionAuto =
            { SectionAutoBg = theme.Spatial.LightSectionAuto.SectionAutoBg
              SectionAutoBorderWidth = theme.Spatial.LightSectionAuto.SectionAutoBorderWidth
              SectionAutoBorderColor = theme.Spatial.LightSectionAuto.SectionAutoBorderColor
              SectionAutoRuleTop = theme.Spatial.LightSectionAuto.SectionAutoRuleTop
              SectionAutoShadow = theme.Spatial.LightSectionAuto.SectionAutoShadow
              SectionAutoRadius = theme.Spatial.LightSectionAuto.SectionAutoRadius
              SectionAutoPadding = theme.Spatial.LightSectionAuto.SectionAutoPadding
              AsideAutoRuleStart = theme.Spatial.LightSectionAuto.AsideAutoRuleStart }
          TabBar =
            { PaddingY = theme.TabPaddingY
              PaddingX = theme.TabPaddingX
              IndicatorColor = ColorVar.CssRaw(sprintf "var(--fuaran-tone-brand-fg, %s)" brandFg)
              IndicatorHeight = theme.TabIndicatorHeight
              TextColor = ColorVar.CssRaw(sprintf "var(--fuaran-tone-subdued-fg, %s)" subduedFg)
              TextActiveColor = ColorVar.CssRaw(sprintf "var(--fuaran-tone-brand-fg, %s)" brandFg)
              TextHoverColor = ColorVar.CssRaw(sprintf "var(--fuaran-tone-brand-hover-fg, %s)" brandHoverFg) }
          Segmented =
            { Background = ColorVar.CssRaw(sprintf "var(--fuaran-tone-subdued-bg, %s)" subduedBg)
              ActiveBackground = ColorVar.CssRaw(sprintf "var(--fuaran-tone-default-bg, %s)" defaultBg)
              ActiveForeground = ColorVar.CssRaw(sprintf "var(--fuaran-tone-brand-fg, %s)" brandFg)
              DividerColor = ColorVar.CssRaw(sprintf "var(--fuaran-tone-default-border, %s)" defaultBorder) }
          Breakpoints = theme.Breakpoints
          Charts = toChartTokens theme }

    /// Project a `ResolvedTheme` to a v1 `Fuaran.UI.ThemeManifest.ThemeManifest` under `options`,
    /// preserving all brownfield `ThemeBridge` contract stems and promoted `InvariantKind` constraints.
    let toThemeManifestWith (options: ManifestProjectionOptions) (theme: ResolvedTheme) : ThemeManifest =
        let legacy = toLegacyTheme theme
        let canvas = theme.Light.Canvas

        let jsNum (x: float) = if x = 0.0 then "0" else string x

        let cvStr (c: ColorVar) =
            match c with
            | ColorVar.Hex h -> h
            | ColorVar.CssRaw s -> s
            | ColorVar.OKLCH(l, ch, h, a) -> sprintf "oklch(%s %s %s / %s)" (jsNum l) (jsNum ch) (jsNum h) (jsNum a)

        let mkTok name typ value role =
            { Name = name
              Type = typ
              Value = value
              Description = None
              Role = role }

        let toneList (tones: Tones) =
            [ "default", tones.Default
              "subdued", tones.Subdued
              "brand", tones.Brand
              "success", tones.Success
              "warning", tones.Warning
              "critical", tones.Critical
              "info", tones.Info ]

        let stateList (states: ToneStates) =
            [ "default", states.Default
              "subdued", states.Subdued
              "brand", states.Brand
              "success", states.Success
              "warning", states.Warning
              "critical", states.Critical
              "info", states.Info ]

        let tokens =
            [ // 1. 21 idle tone stems (`tone.{t}.{bg|fg|border}`)
              for tName, stops in toneList legacy.Tones do
                  mkTok (sprintf "tone.%s.bg" tName) "color" (cvStr stops.Background) None
                  mkTok (sprintf "tone.%s.fg" tName) "color" (cvStr stops.Foreground) None
                  mkTok (sprintf "tone.%s.border" tName) "color" (cvStr stops.Border) None

              if options.IncludeOnSolidHooks then
                  mkTok "tone.brand.on-solid" "color" canvas.Tones.Brand.OnSolid None
                  mkTok "tone.critical.on-solid" "color" canvas.Tones.Critical.OnSolid None

              // 2. 5 spacing stems (`space.{xs..xl}`)
              mkTok "space.xs" "dimension" legacy.Spacing.Xs None
              mkTok "space.sm" "dimension" legacy.Spacing.Sm None
              mkTok "space.md" "dimension" legacy.Spacing.Md None
              mkTok "space.lg" "dimension" legacy.Spacing.Lg None
              mkTok "space.xl" "dimension" legacy.Spacing.Xl None

              // 3. 7 font-scale stems (`text.{xs..3xl}`)
              mkTok "text.xs" "dimension" legacy.FontScale.Xs None
              mkTok "text.sm" "dimension" legacy.FontScale.Sm None
              mkTok "text.base" "dimension" legacy.FontScale.Base None
              mkTok "text.lg" "dimension" legacy.FontScale.Lg None
              mkTok "text.xl" "dimension" legacy.FontScale.Xl None
              mkTok "text.2xl" "dimension" legacy.FontScale.XXl None
              mkTok "text.3xl" "dimension" legacy.FontScale.XXXl None

              // 4. 4 font-weight stems (`font.weight.{regular..bold}`)
              mkTok "font.weight.regular" "fontWeight" (string legacy.FontWeight.Regular) None
              mkTok "font.weight.medium" "fontWeight" (string legacy.FontWeight.Medium) None
              mkTok "font.weight.semibold" "fontWeight" (string legacy.FontWeight.Semibold) None
              mkTok "font.weight.bold" "fontWeight" (string legacy.FontWeight.Bold) None

              // 5. 3 line-height stems (`line.height.{tight..relaxed}`)
              mkTok "line.height.tight" "number" (jsNum legacy.LineHeight.Tight) None
              mkTok "line.height.normal" "number" (jsNum legacy.LineHeight.Normal) None
              mkTok "line.height.relaxed" "number" (jsNum legacy.LineHeight.Relaxed) None

              // 6. 2 button-pad + 4 radius + 1 border-width + 3 breakpoint stems
              mkTok "button.pad-y" "dimension" legacy.ButtonSize.PadY None
              mkTok "button.pad-x" "dimension" legacy.ButtonSize.PadX None
              mkTok "radius.sm" "dimension" legacy.Radius.Sm None
              mkTok "radius.md" "dimension" legacy.Radius.Md None
              mkTok "radius.lg" "dimension" legacy.Radius.Lg None
              mkTok "radius.full" "dimension" legacy.Radius.Full None
              mkTok "border.width" "dimension" legacy.BorderWidth None
              mkTok "breakpoint.sm" "dimension" legacy.Breakpoints.Sm None
              mkTok "breakpoint.md" "dimension" legacy.Breakpoints.Md None
              mkTok "breakpoint.lg" "dimension" legacy.Breakpoints.Lg None

              // 7. 84 brownfield interaction-state stems (`tone.{t}.{state}.{bg|fg|border}`)
              for tName, st in stateList legacy.ToneStates do
                  let tVariant =
                      match tName with
                      | "default" -> ToneVariant.Default
                      | "subdued" -> ToneVariant.Subdued
                      | "brand" -> ToneVariant.Brand
                      | "success" -> ToneVariant.Success
                      | "warning" -> ToneVariant.Warning
                      | "critical" -> ToneVariant.Critical
                      | _ -> ToneVariant.Info

                  let idle =
                      match tVariant with
                      | ToneVariant.Default -> legacy.Tones.Default
                      | ToneVariant.Subdued -> legacy.Tones.Subdued
                      | ToneVariant.Brand -> legacy.Tones.Brand
                      | ToneVariant.Success -> legacy.Tones.Success
                      | ToneVariant.Warning -> legacy.Tones.Warning
                      | ToneVariant.Critical -> legacy.Tones.Critical
                      | ToneVariant.Info -> legacy.Tones.Info

                  let hb = ToneMap.get tVariant theme.LegacyHoverBorders
                  let ab = ToneMap.get tVariant theme.LegacyActiveBorders
                  mkTok (sprintf "tone.%s.hover.bg" tName) "color" (cvStr st.HoverBg) None
                  mkTok (sprintf "tone.%s.hover.fg" tName) "color" (cvStr st.HoverFg) None
                  mkTok (sprintf "tone.%s.hover.border" tName) "color" hb None
                  mkTok (sprintf "tone.%s.focus.bg" tName) "color" (cvStr idle.Background) None
                  mkTok (sprintf "tone.%s.focus.fg" tName) "color" (cvStr idle.Foreground) None
                  mkTok (sprintf "tone.%s.focus.border" tName) "color" (cvStr st.FocusBorder) None
                  mkTok (sprintf "tone.%s.active.bg" tName) "color" (cvStr st.ActiveBg) None
                  mkTok (sprintf "tone.%s.active.fg" tName) "color" (cvStr st.ActiveFg) None
                  mkTok (sprintf "tone.%s.active.border" tName) "color" ab None
                  mkTok (sprintf "tone.%s.disabled.bg" tName) "color" (cvStr st.DisabledBg) None
                  mkTok (sprintf "tone.%s.disabled.fg" tName) "color" (cvStr st.DisabledFg) None
                  mkTok (sprintf "tone.%s.disabled.border" tName) "color" (cvStr st.DisabledBorder) None

              // 8. 4 focus-ring + 7 tab-bar + 4 segmented stems
              mkTok "focus.ring.color" "color" (cvStr legacy.Surfaces.FocusRingColor) None
              mkTok "focus.ring.width" "dimension" legacy.FocusRing.Width None
              mkTok "focus.ring.offset" "dimension" legacy.FocusRing.Offset None
              mkTok "focus.ring.style" "string" legacy.FocusRing.Style None

              mkTok "tab.padding-y" "dimension" legacy.TabBar.PaddingY None
              mkTok "tab.padding-x" "dimension" legacy.TabBar.PaddingX None
              mkTok "tab.indicator-color" "color" (cvStr legacy.TabBar.IndicatorColor) None
              mkTok "tab.indicator-height" "dimension" legacy.TabBar.IndicatorHeight None
              mkTok "tab.text-color" "color" (cvStr legacy.TabBar.TextColor) None
              mkTok "tab.text-active-color" "color" (cvStr legacy.TabBar.TextActiveColor) None
              mkTok "tab.text-hover-color" "color" (cvStr legacy.TabBar.TextHoverColor) None

              mkTok "segmented.bg" "color" (cvStr legacy.Segmented.Background) None
              mkTok "segmented.active-bg" "color" (cvStr legacy.Segmented.ActiveBackground) None
              mkTok "segmented.active-fg" "color" (cvStr legacy.Segmented.ActiveForeground) None
              mkTok "segmented.divider-color" "color" (cvStr legacy.Segmented.DividerColor) None

              // 9. 11 chart stems (`chart.series.{1..k}`, `chart.{positive|negative|neutral}`)
              for idx, cv in List.indexed legacy.Charts.Series do
                  mkTok (sprintf "chart.series.%d" (idx + 1)) "color" (cvStr cv) None
              mkTok "chart.positive" "color" (cvStr legacy.Charts.Positive) None
              mkTok "chart.negative" "color" (cvStr legacy.Charts.Negative) None
              mkTok "chart.neutral" "color" (cvStr legacy.Charts.Neutral) None

              // 10. Optional typography voice tokens (outside `font.*` stem family)
              if options.IncludeTypographyVoices then
                  mkTok "typography.voice.display" "fontFamily" theme.Scale.FontDisplay None
                  mkTok "typography.voice.sans" "fontFamily" theme.Scale.FontSans None
                  mkTok "typography.voice.mono" "fontFamily" theme.Scale.FontMono None ]

        let roles: RoleBinding list =
            [ { Role = ManifestRole.Tone ToneVariant.Default
                TokenName = "tone.default.fg" }
              { Role = ManifestRole.Tone ToneVariant.Subdued
                TokenName = "tone.subdued.fg" }
              { Role = ManifestRole.Tone ToneVariant.Brand
                TokenName = "tone.brand.fg" }
              { Role = ManifestRole.Tone ToneVariant.Success
                TokenName = "tone.success.fg" }
              { Role = ManifestRole.Tone ToneVariant.Warning
                TokenName = "tone.warning.fg" }
              { Role = ManifestRole.Tone ToneVariant.Critical
                TokenName = "tone.critical.fg" }
              { Role = ManifestRole.Tone ToneVariant.Info
                TokenName = "tone.info.fg" }
              { Role = ManifestRole.Named "page-surface"
                TokenName = "tone.default.bg" }
              { Role = ManifestRole.Named "body-text"
                TokenName = "tone.default.fg" }
              { Role = ManifestRole.Named "muted-surface"
                TokenName = "tone.subdued.bg" }
              { Role = ManifestRole.Named "muted-text"
                TokenName = "tone.subdued.fg" }
              { Role = ManifestRole.Named "border"
                TokenName = "tone.default.border" } ]

        let combinedInvariants =
            theme.ManifestInvariants
            @ (theme.DesignerInvariants
               |> List.map DesignerInvariant.weightedToManifestInvariant)

        { Meta = theme.Meta
          Tokens = tokens
          Roles = roles
          Invariants = combinedInvariants }

    /// Project a `ResolvedTheme` to a v1 `ThemeManifest` under `defaultManifestOptions`.
    let toThemeManifest (theme: ResolvedTheme) : ThemeManifest =
        toThemeManifestWith defaultManifestOptions theme

    let private sanitizeToken (name: string) (value: string) : Result<string * string, CompileError> =
        if
            not (isNull value)
            && value <> ""
            && EmissionGrammar.isSafeStylesheetValue value
            && not (value.Contains "/*")
        then
            Ok(name, value)
        else
            Error(
                CompileError.UnsafeStylesheetToken(
                    name,
                    "Stylesheet variable value is empty, contains a comment opener, or failed EmissionGrammar.isSafeStylesheetValue."
                )
            )

    /// Compute the exact 191 `:root` CSS custom-property `(name, value)` pairs for `theme`
    /// (`Light.Canvas` 122 + `Scale` 42 + `DesignStudio` 27), validating every value against
    /// `EmissionGrammar.isSafeStylesheetValue`.
    let rootCssVariables (theme: ResolvedTheme) : Result<(string * string) list, CompileError> =
        let raw =
            ResolvedTheme.surfaceCssVariables theme.Light.Canvas
            @ ResolvedTheme.scaleCssVariables theme.Scale
            @ ResolvedTheme.designStudioCssVariables ThemeMode.Light ConcreteSurface.Canvas theme

        let arr = raw |> List.toArray
        let acc = ResizeArray<string * string>(arr.Length)
        let mutable err: CompileError option = None
        let last = arr.Length - 1

        for i = 0 to last do
            if err.IsNone then
                let k, v = arr[i]

                match sanitizeToken k v with
                | Ok pair -> acc.Add pair
                | Error e -> err <- Some e

        match err with
        | Some e -> Error e
        | None ->
            let lastOut = acc.Count - 1

            Ok
                [ for i = 0 to lastOut do
                      yield acc[i] ]

    /// Compute the sparse `(name, value)` CSS custom-property re-bindings for `(mode, surface)` relative to `(mode, Canvas)`,
    /// returning ONLY variables whose value differs from the enclosing canvas (and validating each through `EmissionGrammar.isSafeStylesheetValue`).
    let surfaceDiffVariables
        (theme: ResolvedTheme)
        (mode: ThemeMode)
        (surface: ConcreteSurface)
        : Result<(string * string) list, CompileError> =
        let canvasPal = ResolvedTheme.surfacePalette mode ConcreteSurface.Canvas theme
        let targetPal = ResolvedTheme.surfacePalette mode surface theme

        let canvasVars =
            (ResolvedTheme.surfaceCssVariables canvasPal
             @ ResolvedTheme.accentCssVariables canvasPal.Accent)
            |> Map.ofList

        let targetVars =
            (ResolvedTheme.surfaceCssVariables targetPal
             @ ResolvedTheme.accentCssVariables targetPal.Accent)
            |> List.filter (fun (k, v) -> Map.tryFind k canvasVars <> Some v)
            |> List.toArray

        let acc = ResizeArray<string * string>(targetVars.Length)
        let mutable err: CompileError option = None
        let last = targetVars.Length - 1

        for i = 0 to last do
            if err.IsNone then
                let k, v = targetVars[i]

                match sanitizeToken k v with
                | Ok pair -> acc.Add pair
                | Error e -> err <- Some e

        match err with
        | Some e -> Error e
        | None ->
            let lastOut = acc.Count - 1

            Ok
                [ for i = 0 to lastOut do
                      yield acc[i] ]

    /// Compute the sparse `(name, value)` CSS custom-property re-bindings for `Dark.Canvas` relative to `Light.Canvas`
    /// (including dark accent, dark code syntax, and dark live separation rules).
    let darkCanvasDiffVariables (theme: ResolvedTheme) : Result<(string * string) list, CompileError> =
        let lightCanvas =
            (ResolvedTheme.surfaceCssVariables theme.Light.Canvas
             @ ResolvedTheme.accentCssVariables theme.Light.Canvas.Accent
             @ ResolvedTheme.codeSyntaxCssVariables theme.LightCodeSyntax
             @ SpatialDesigner.spatialCssVariables ThemeMode.Light theme.Spatial)
            |> Map.ofList

        let darkDiff =
            (ResolvedTheme.surfaceCssVariables theme.Dark.Canvas
             @ ResolvedTheme.accentCssVariables theme.Dark.Canvas.Accent
             @ ResolvedTheme.codeSyntaxCssVariables theme.DarkCodeSyntax
             @ SpatialDesigner.spatialCssVariables ThemeMode.Dark theme.Spatial)
            |> List.filter (fun (k, v) -> Map.tryFind k lightCanvas <> Some v)
            |> List.toArray

        let acc = ResizeArray<string * string>(darkDiff.Length)
        let mutable err: CompileError option = None
        let last = darkDiff.Length - 1

        for i = 0 to last do
            if err.IsNone then
                let k, v = darkDiff[i]

                match sanitizeToken k v with
                | Ok pair -> acc.Add pair
                | Error e -> err <- Some e

        match err with
        | Some e -> Error e
        | None ->
            let lastOut = acc.Count - 1

            Ok
                [ for i = 0 to lastOut do
                      yield acc[i] ]

    let private formatRuleBlock (indent: string) (selector: string) (pairs: (string * string) list) : string =
        let decls =
            pairs
            |> List.map (fun (k, v) -> sprintf "%s  %s: %s;" indent k v)
            |> String.concat "\n"

        sprintf "%s%s {\n%s\n%s}" indent selector decls indent

    /// Emit the complete `:root` + sparse `.fuaran-surface-{region|sunken|chrome|overlay}` + dark-mode CSS stylesheet
    /// under `options`, gating every emitted value through `Fuaran.UI.EmissionGrammar.isSafeStylesheetValue`.
    let tryEmitCssWith (options: CssEmitOptions) (theme: ResolvedTheme) : Result<string, CompileError> =
        let nonCanvasSurfaces =
            [ ConcreteSurface.Region
              ConcreteSurface.Sunken
              ConcreteSurface.Chrome
              ConcreteSurface.Overlay ]

        match rootCssVariables theme, darkCanvasDiffVariables theme with
        | Error e, _ -> Error e
        | _, Error e -> Error e
        | Ok rootVars, Ok darkCanvasVars ->
            let blocks = ResizeArray<string>()
            let mutable err: CompileError option = None

            blocks.Add(formatRuleBlock "" ":root" rootVars)

            if options.IncludeExplicitCanvasScope then
                let canvasColourVars = ResolvedTheme.surfaceCssVariables theme.Light.Canvas

                blocks.Add(
                    formatRuleBlock "" ".fuaran-surface-canvas, [data-fuaran-surface=\"canvas\"]" canvasColourVars
                )

            // Light non-canvas sparse surface scopes
            for surf in nonCanvasSurfaces do
                if err.IsNone then
                    match surfaceDiffVariables theme ThemeMode.Light surf with
                    | Error e -> err <- Some e
                    | Ok [] -> ()
                    | Ok diffVars ->
                        let slug = ConcreteSurface.cssSlug surf
                        let sel = sprintf ".fuaran-surface-%s, [data-fuaran-surface=\"%s\"]" slug slug
                        blocks.Add(formatRuleBlock "" sel diffVars)

            // Dark mode explicit selector scopes (`.dark`, `[data-fuaran-theme="dark"]`)
            let darkSurfaceBlocks = ResizeArray<ConcreteSurface * (string * string) list>()

            for surf in nonCanvasSurfaces do
                if err.IsNone then
                    match surfaceDiffVariables theme ThemeMode.Dark surf with
                    | Error e -> err <- Some e
                    | Ok [] -> ()
                    | Ok diffVars -> darkSurfaceBlocks.Add(surf, diffVars)

            if err.IsNone && options.IncludeDarkModeSelector then
                if not darkCanvasVars.IsEmpty then
                    blocks.Add(formatRuleBlock "" ".dark, [data-fuaran-theme=\"dark\"]" darkCanvasVars)

                let lastDs = darkSurfaceBlocks.Count - 1

                for i = 0 to lastDs do
                    let surf, diffVars = darkSurfaceBlocks[i]
                    let slug = ConcreteSurface.cssSlug surf

                    let sel =
                        sprintf
                            ".dark .fuaran-surface-%s, .dark [data-fuaran-surface=\"%s\"], [data-fuaran-theme=\"dark\"] .fuaran-surface-%s, [data-fuaran-theme=\"dark\"] [data-fuaran-surface=\"%s\"]"
                            slug
                            slug
                            slug
                            slug

                    blocks.Add(formatRuleBlock "" sel diffVars)

            if err.IsNone && options.IncludePrefersColorSchemeMedia then
                let mediaInner = ResizeArray<string>()

                if not darkCanvasVars.IsEmpty then
                    mediaInner.Add(formatRuleBlock "  " ":root:not([data-fuaran-theme=\"light\"])" darkCanvasVars)

                let lastDs = darkSurfaceBlocks.Count - 1

                for i = 0 to lastDs do
                    let surf, diffVars = darkSurfaceBlocks[i]
                    let slug = ConcreteSurface.cssSlug surf

                    let sel =
                        sprintf
                            ":root:not([data-fuaran-theme=\"light\"]) .fuaran-surface-%s, :root:not([data-fuaran-theme=\"light\"]) [data-fuaran-surface=\"%s\"]"
                            slug
                            slug

                    mediaInner.Add(formatRuleBlock "  " sel diffVars)

                if mediaInner.Count > 0 then
                    let lastM = mediaInner.Count - 1

                    let innerJoined =
                        [ for i = 0 to lastM do
                              yield mediaInner[i] ]
                        |> String.concat "\n\n"

                    blocks.Add(sprintf "@media (prefers-color-scheme: dark) {\n%s\n}" innerJoined)

            match err with
            | Some e -> Error e
            | None ->
                let lastB = blocks.Count - 1

                let sheet =
                    [ for i = 0 to lastB do
                          yield blocks[i] ]
                    |> String.concat "\n\n"

                Ok(sheet.Replace("<", "\\3c ").Replace(">", "\\3e "))

    /// Emit the complete `:root` + sparse `.fuaran-surface-*` + dark-mode CSS stylesheet under `defaultCssOptions`,
    /// validating every token value through `Fuaran.UI.EmissionGrammar.isSafeStylesheetValue`.
    let tryEmitCss (theme: ResolvedTheme) : Result<string, CompileError> = tryEmitCssWith defaultCssOptions theme

    /// Emit the `:root` + sparse `.fuaran-surface-*` + dark-mode CSS stylesheet under `defaultCssOptions`,
    /// omitting any unsafe stylesheet declaration if encountered.
    let emitCss (theme: ResolvedTheme) : string =
        match tryEmitCss theme with
        | Ok css -> css
        | Error _ -> ""
