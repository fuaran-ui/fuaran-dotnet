namespace Fuaran.UI.ColourDesigner

open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.ThemeManifest

/// Baseline `FuaranReference` design-language constitution and default `ChromaticBrief`,
/// reproducing `Fuaran.UI.Defaults.theme` and `fuaran-reference.css` metrics when compiled.
module FuaranReference =

    /// Canonical identifier of the baseline `FuaranReference` design language.
    [<Literal>]
    let Id = "fuaran-reference"

    /// Canonical version of the baseline `FuaranReference` design language.
    [<Literal>]
    let Version = "1.0.0"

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
          PreferredSurface = oklchOfHex { L = 0.99; C = 0.0; H = 250.0 } prefHex
          UsesIdentityHue = false
          SurfaceLightness = { Min = lMin; Max = lMax }
          SurfaceChroma = { Min = 0.0; Max = cMax }
          PrimaryInkLightness = { Min = 0.12; Max = 0.28 }
          PrimaryInkChroma = { Min = 0.0; Max = 0.025 }
          MinPrimaryInkContrast = 7.0
          SecondaryInkLightness = { Min = 0.35; Max = 0.56 }
          SecondaryInkChroma = { Min = 0.0; Max = 0.025 }
          MinSecondaryInkContrast = 4.5
          MutedInkLightness = { Min = 0.42; Max = 0.58 }
          MutedInkChroma = { Min = 0.0; Max = 0.02 }
          MinMutedInkContrast = 4.5
          ToneFgLightness = { Min = 0.24; Max = 0.55 }
          ToneFgChroma = { Min = 0.06; Max = 0.24 }
          MinToneFgContrast = 4.5
          SolidBgLightness = { Min = 0.32; Max = 0.56 }
          SolidBgChroma = { Min = 0.08; Max = 0.24 }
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
          ToneFgLightness = { Min = 0.70; Max = 0.90 }
          ToneFgChroma = { Min = 0.06; Max = 0.20 }
          MinToneFgContrast = 4.5
          SolidBgLightness = { Min = 0.44; Max = 0.64 }
          SolidBgChroma = { Min = 0.08; Max = 0.22 }
          MinOnSolidContrast = 4.5
          SubtleTintDeltaL = 0.065
          SubtleChromaScale = 0.24
          ControlBorderMinContrast = 3.0
          HoverLightnessShift = 0.040
          ActiveLightnessShift = 0.075 }

    let private mkToneSpec
        (tracksIdentity: bool)
        (bg: string)
        (fg: string)
        (border: string)
        (hovBg: string)
        (hovFg: string)
        (hovBorder: string)
        (actBg: string)
        (actFg: string)
        (actBorder: string)
        : ToneGrammarSpec =
        { PreferredOklch = oklchOfHex { L = 0.48; C = 0.16; H = 260.0 } fg
          TracksIdentityHue = tracksIdentity
          BaselineCanvasSubtleBgHex = Some bg
          BaselineCanvasSubtleBorderHex = Some border
          BaselineCanvasFgHex = Some fg
          BaselineCanvasOutlineBorderHex = Some border
          BaselineCanvasSolidBgHex = Some fg
          BaselineCanvasOnSolidHex = Some "#ffffff"
          BaselineHoverSubtleBgHex = Some hovBg
          BaselineActiveSubtleBgHex = Some actBg
          BaselineHoverFgHex = Some hovFg
          BaselineActiveFgHex = Some actFg
          BaselineFocusBorderHex = Some "#93c5fd"
          BaselineHoverBorderHex = Some hovBorder
          BaselineActiveBorderHex = Some actBorder
          BaselineDisabledBgHex = Some "#f3f4f6"
          BaselineDisabledFgHex = Some "#6b7280"
          BaselineDisabledBorderHex = Some "#d1d5db" }

    /// Pure-data `DesignLanguageSpec` representing the baseline Fuaran Reference design language.
    let spec: DesignLanguageSpec =
        { Id = Id
          Version = Version
          Name = "Fuaran Reference"
          Description =
            "Baseline Fuaran UI reference design language reproducing Defaults.theme and fuaran-reference.css."
          LightSurfaces =
            { Canvas = lightEnvelope "#ffffff" 0.96 1.0 0.02 -0.028
              Region = lightEnvelope "#ffffff" 0.96 1.0 0.02 -0.028
              Sunken = lightEnvelope "#f3f4f6" 0.92 0.98 0.025 -0.032
              Chrome = lightEnvelope "#f9fafb" 0.94 0.99 0.025 -0.030
              Overlay = lightEnvelope "#ffffff" 0.97 1.0 0.02 -0.028 }
          DarkSurfaces =
            { Canvas = darkEnvelope { L = 0.17; C = 0.012; H = 255.0 } false 0.12 0.22 0.025
              Region = darkEnvelope { L = 0.21; C = 0.014; H = 255.0 } false 0.16 0.26 0.028
              Sunken = darkEnvelope { L = 0.14; C = 0.010; H = 255.0 } false 0.10 0.18 0.022
              Chrome = darkEnvelope { L = 0.19; C = 0.018; H = 258.0 } true 0.14 0.26 0.045
              Overlay = darkEnvelope { L = 0.23; C = 0.015; H = 255.0 } false 0.18 0.28 0.030 }
          Tones =
            { Default =
                mkToneSpec
                    false
                    "#ffffff"
                    "#1f2937"
                    "#e5e7eb"
                    "#f9fafb"
                    "#111827"
                    "#d1d5db"
                    "#f3f4f6"
                    "#111827"
                    "#9ca3af"
              // The subdued ink is darker than its solid fill: #6b7280 on the subdued
              // tint reads 4.39:1, so the ink alone moves to #636b79 (4.88:1), and the
              // solid, the preferred colour and every state stay where they were.
              Subdued =
                { mkToneSpec
                      false
                      "#f3f4f6"
                      "#6b7280"
                      "#d1d5db"
                      "#e5e7eb"
                      "#4b5563"
                      "#9ca3af"
                      "#d1d5db"
                      "#374151"
                      "#6b7280" with
                    BaselineCanvasFgHex = Some "#636b79" }
              Brand =
                mkToneSpec
                    true
                    "#eff6ff"
                    "#1d4ed8"
                    "#93c5fd"
                    "#dbeafe"
                    "#1e40af"
                    "#60a5fa"
                    "#bfdbfe"
                    "#1e3a8a"
                    "#3b82f6"
              Success =
                mkToneSpec
                    false
                    "#ecfdf5"
                    "#047857"
                    "#6ee7b7"
                    "#d1fae5"
                    "#065f46"
                    "#34d399"
                    "#a7f3d0"
                    "#064e3b"
                    "#10b981"
              Warning =
                mkToneSpec
                    false
                    "#fffbeb"
                    "#b45309"
                    "#fcd34d"
                    "#fef3c7"
                    "#92400e"
                    "#fbbf24"
                    "#fde68a"
                    "#78350f"
                    "#f59e0b"
              Critical =
                mkToneSpec
                    false
                    "#fef2f2"
                    "#b91c1c"
                    "#fca5a5"
                    "#fee2e2"
                    "#991b1b"
                    "#f87171"
                    "#fecaca"
                    "#7f1d1d"
                    "#ef4444"
              Info =
                mkToneSpec
                    false
                    "#eff6ff"
                    "#1e40af"
                    "#93c5fd"
                    "#dbeafe"
                    "#1e3a8a"
                    "#60a5fa"
                    "#bfdbfe"
                    "#172554"
                    "#3b82f6" }
          BoxSurfaceRules =
            [ { BoxRole = DesignerBoxRole.Main
                Surface = ConcreteSurface.Canvas }
              { BoxRole = DesignerBoxRole.Section
                Surface = ConcreteSurface.Region }
              { BoxRole = DesignerBoxRole.Navigation
                Surface = ConcreteSurface.Region }
              { BoxRole = DesignerBoxRole.Header
                Surface = ConcreteSurface.Region } ]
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
              { NodeKind = Some "badge"
                BoxRole = None
                Tone = None
                Surface = None
                Appearance = ConcreteAppearance.Subtle }
              { NodeKind = Some "callout"
                BoxRole = None
                Tone = None
                Surface = None
                Appearance = ConcreteAppearance.Subtle }
              { NodeKind = Some "toast"
                BoxRole = None
                Tone = None
                Surface = None
                Appearance = ConcreteAppearance.Subtle }
              { NodeKind = Some "box"
                BoxRole = Some DesignerBoxRole.Section
                Tone = None
                Surface = None
                Appearance = ConcreteAppearance.Outline }
              { NodeKind = Some "link"
                BoxRole = None
                Tone = None
                Surface = None
                Appearance = ConcreteAppearance.Plain } ]
          DefaultAppearance = ConcreteAppearance.Plain
          DefaultAccentOklch = None
          DefaultChromaticDistribution = ChromaticDistribution.Balanced
          DefaultTonalDepth = 0.5
          Typography =
            { DisplayFontFamily = "system-ui, -apple-system, BlinkMacSystemFont, \"Segoe UI\", Roboto, sans-serif"
              ReadingFontFamily = "system-ui, -apple-system, BlinkMacSystemFont, \"Segoe UI\", Roboto, sans-serif"
              SansFontFamily = "system-ui, -apple-system, BlinkMacSystemFont, \"Segoe UI\", Roboto, sans-serif"
              MonoFontFamily = "ui-monospace, \"SF Mono\", Menlo, Consolas, monospace"
              BaseSizePx = 14.0
              ScaleRatio = 1.20
              LineHeightBias = 0.0
              TrackingBiasEm = 0.0
              FontScale = Defaults.fontScale
              FontWeight = Defaults.fontWeight
              LineHeight = Defaults.lineHeight }
          Geometry =
            { SpacingCompact =
                { Xs = "2px"
                  Sm = "6px"
                  Md = "8px"
                  Lg = "12px"
                  Xl = "16px" }
              SpacingStandard = Defaults.spacing
              SpacingSpacious =
                { Xs = "6px"
                  Sm = "10px"
                  Md = "16px"
                  Lg = "24px"
                  Xl = "32px" }
              Radius = Defaults.radius
              BorderWidth = "1px"
              ButtonSizeCompact =
                { PadY = "var(--fuaran-space-xs, 4px)"
                  PadX = "var(--fuaran-space-sm, 8px)"
                  FontSize = "var(--fuaran-text-sm, 13px)" }
              ButtonSizeStandard = Defaults.buttonSize
              ButtonSizeSpacious =
                { PadY = "var(--fuaran-space-md, 12px)"
                  PadX = "var(--fuaran-space-lg, 16px)"
                  FontSize = "var(--fuaran-text-base, 14px)" }
              FocusRingWidth = Defaults.focusRing.Width
              FocusRingOffset = Defaults.focusRing.Offset
              FocusRingStyle = Defaults.focusRing.Style
              BaselineFocusRingColorHex = Some "#93c5fd"
              TabPaddingY = Defaults.tabBar.PaddingY
              TabPaddingX = Defaults.tabBar.PaddingX
              TabIndicatorHeight = Defaults.tabBar.IndicatorHeight
              Breakpoints = Defaults.breakpoints
              DefaultSeparation = SeparationStrategy.Rules
              SecondarySeparationMix = None
              ReadingMeasureRem = 54.0
              GutterCompact = "clamp(0.75rem, 2vw, 1.25rem)"
              GutterStandard = "clamp(1rem, 3vw, 2rem)"
              GutterSpacious = "clamp(1.25rem, 4vw, 2.75rem)"
              ElevationShadowSm = "0 1px 2px rgba(0, 0, 0, 0.06)"
              ElevationShadowMd = "0 4px 12px rgba(0, 0, 0, 0.08)" }
          Charts =
            { DefaultSeriesHex = Defaults.chartSeriesHex
              PositiveHex = "#21a766"
              NegativeHex = "#d3241b"
              NeutralHex = "#999999"
              SequentialStops = 5
              SequentialStartHue = 228.0
              SequentialEndHue = 248.0
              DivergingStops = 5
              DivergingLowHue = 245.0
              DivergingHighHue = 28.0
              AllPairsDeltaEFloor = AnalyticalPalettes.DefaultAllPairsDeltaEFloor }
          ManifestInvariants =
            [ Invariant.create (InvariantKind.ContrastFloor("body-text", 4.5))
              Invariant.create InvariantKind.ChartSeriesDistinct
              Invariant.createWeighted
                  0.5
                  (InvariantKind.MotionVoice
                      { MaxDurationMs = 200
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

    /// F# witness alias for `FuaranReference.spec`.
    let witness: DesignLanguageWitness = spec

    /// Default `ChromaticBrief` targeting `FuaranReference.spec` (preserving the corpus-pinned Phase 875 chart series slot order).
    let defaultBrief: ChromaticBrief =
        { ChromaticBrief.defaults Id with
            Name = "Fuaran Reference"
            Version = Version
            Description = Some "Default chromatic brief reproducing Fuaran.UI.Defaults.theme."
            ChartPreset =
                { ChromaticBrief.defaultChartPreset with
                    OptimisePermutation = false } }
