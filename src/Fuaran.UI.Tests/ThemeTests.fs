module Fuaran.UI.Tests.ThemeTests

// ============================================================================
//  Theme record + Theme.toCss byte-for-byte regression +
//  Theme.toJson / fromJson round-trip.
//
//  Two test categories:
//
//   (1) Regression: `Defaults.theme |> Theme.toCss` emits every CSS
//       variable declaration in `fuaran-reference.css` `:root` block with
//       the same value. Reads the reference CSS at runtime (copied to
//       the test bin via fsproj `<Content Link=...>`) so a stray edit
//       on either side fails immediately.
//
//   (2) Round-trip: a hand-authored "exotic" Theme (every Theme field
//       overridden, every `ColorVar` case represented) survives
//       `toJson |> fromJson` with structural equality.
// ============================================================================

open System.IO
open System.Text.RegularExpressions
open Expecto
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer

let private mechanicsCssPath: string =
    Path.Combine(System.AppContext.BaseDirectory, "fuaran-mechanics.css")

let private skinCssPath: string =
    Path.Combine(System.AppContext.BaseDirectory, "fuaran-reference-skin.css")

let private referenceCssPath: string =
    // The fsproj copies `fuaran-reference.css` into the test bin via a
    // <Content Link=...> entry. AppContext.BaseDirectory is the test
    // executable's directory.
    Path.Combine(System.AppContext.BaseDirectory, "fuaran-reference.css")

/// Pull `(name, value)` pairs for every `--fuaran-X: value;` declaration
/// inside a stylesheet's `:root { ... }` block. Whitespace-tolerant.
let private rootCssVariablesFrom (cssPath: string) : Map<string, string> =
    let text = File.ReadAllText cssPath

    // Match the first `:root { ... }` block — there's only one in the
    // reference CSS, but the regex is non-greedy + scoped to that
    // pattern so future blocks don't bleed in.
    let rootBlockMatch =
        Regex.Match(text, @":root\s*\{([\s\S]*?)\}", RegexOptions.Compiled)

    if not rootBlockMatch.Success then
        failwithf "Could not locate :root { ... } block in %s" cssPath

    let body = rootBlockMatch.Groups[1].Value

    // Strip block comments — the reference CSS has `/* ... */` section
    // dividers inside `:root` that must not be confused with declarations.
    let stripped = Regex.Replace(body, @"/\*[\s\S]*?\*/", "")

    // Extract `--fuaran-XYZ: value;` pairs. Value runs up to the
    // terminating semicolon (excluding it). Whitespace around either side
    // is trimmed. Non-`--fuaran-*` declarations (font-family, color-scheme)
    // are deliberately ignored — they're not part of the Theme record's
    // surface (the migration doc explains why).
    let declRegex =
        Regex(@"(--fuaran-[a-zA-Z0-9_-]+)\s*:\s*([^;]+);", RegexOptions.Compiled)

    declRegex.Matches(stripped)
    |> Seq.cast<Match>
    |> Seq.map (fun m -> m.Groups[1].Value.Trim(), m.Groups[2].Value.Trim())
    |> Map.ofSeq

let private referenceCssVariables () : Map<string, string> = rootCssVariablesFrom referenceCssPath

let private themeVariables (theme: Theme) : Map<string, string> =
    Theme.toCssVariables theme |> Map.ofList

// ─── An exotic Theme that exercises every field + every ColorVar case ─────
//
// `OKLCH` colours use representative L/C/H values rather than exact
// translations of the reference defaults — the round-trip test asserts
// faithful preservation, not equivalence to the reference.

let private exoticTheme: Theme =
    let toneStop
        (bg: ColorVar)
        (fg: ColorVar)
        (border: ColorVar)
        (outlineBorder: ColorVar)
        (solidBg: ColorVar)
        (onSolid: ColorVar)
        : ToneStops =
        { Background = bg
          Foreground = fg
          Border = border
          OutlineBorder = outlineBorder
          SolidBackground = solidBg
          OnSolid = onSolid }

    let stateStop
        (hb: ColorVar)
        (ab: ColorVar)
        (hf: ColorVar)
        (af: ColorVar)
        (fb: ColorVar)
        (hsb: ColorVar)
        (asb: ColorVar)
        (db: ColorVar)
        (df: ColorVar)
        (dbo: ColorVar)
        : ToneStateStops =
        { HoverBg = hb
          ActiveBg = ab
          HoverFg = hf
          ActiveFg = af
          FocusBorder = fb
          HoverSolidBg = hsb
          ActiveSolidBg = asb
          DisabledBg = db
          DisabledFg = df
          DisabledBorder = dbo }

    { Surfaces =
        { SurfaceBg = ColorVar.Hex "#fbfbfb"
          SurfaceInk = ColorVar.OKLCH(0.2, 0.01, 250.0, 1.0)
          SurfaceSecondaryInk = ColorVar.Hex "#555555"
          SurfaceMutedInk = ColorVar.CssRaw "color-mix(in oklch, #444 70%, white)"
          SurfaceRule = ColorVar.Hex "#dddddd"
          SurfaceControlBorder = ColorVar.Hex "#cccccc"
          FocusRingColor = ColorVar.OKLCH(0.62, 0.22, 28.0, 0.85)
          SelectionBg = ColorVar.Hex "#e0ecff"
          SelectionFg = ColorVar.Hex "#103090"
          SelectionIndicator = ColorVar.Hex "#2050c0" }
      Tones =
        { Default =
            toneStop
                (ColorVar.Hex "#fafafa")
                (ColorVar.OKLCH(0.2, 0.01, 250.0, 1.0))
                (ColorVar.CssRaw "color-mix(in oklch, currentColor 20%, transparent)")
                (ColorVar.Hex "#dcdcdc")
                (ColorVar.Hex "#111111")
                (ColorVar.Hex "#fafafa")
          Subdued =
            toneStop
                (ColorVar.Hex "#eeeeee")
                (ColorVar.OKLCH(0.5, 0.02, 250.0, 0.9))
                (ColorVar.Hex "#cccccc")
                (ColorVar.Hex "#bbbbbb")
                (ColorVar.Hex "#555555")
                (ColorVar.Hex "#ffffff")
          Brand =
            toneStop
                (ColorVar.OKLCH(0.95, 0.05, 230.0, 1.0))
                (ColorVar.OKLCH(0.4, 0.18, 230.0, 1.0))
                (ColorVar.Hex "#3060c0")
                (ColorVar.Hex "#2050b0")
                (ColorVar.OKLCH(0.45, 0.2, 230.0, 1.0))
                (ColorVar.Hex "#fefefe")
          Success =
            toneStop
                (ColorVar.Hex "#e6fff0")
                (ColorVar.OKLCH(0.45, 0.16, 150.0, 1.0))
                (ColorVar.CssRaw "rgb(110 220 160 / 0.7)")
                (ColorVar.Hex "#40b080")
                (ColorVar.Hex "#047857")
                (ColorVar.Hex "#ffffff")
          Warning =
            toneStop
                (ColorVar.Hex "#fff8e1")
                (ColorVar.Hex "#a05000")
                (ColorVar.OKLCH(0.75, 0.13, 80.0, 1.0))
                (ColorVar.Hex "#d0a030")
                (ColorVar.Hex "#b45309")
                (ColorVar.Hex "#ffffff")
          Critical =
            toneStop
                (ColorVar.CssRaw "linear-gradient(180deg, #ffeaea, #ffd0d0)")
                (ColorVar.Hex "#a01010")
                (ColorVar.Hex "#e08080")
                (ColorVar.Hex "#c04040")
                (ColorVar.Hex "#b91c1c")
                (ColorVar.Hex "#ffffff")
          Info =
            toneStop
                (ColorVar.Hex "#eaf2ff")
                (ColorVar.OKLCH(0.35, 0.18, 250.0, 1.0))
                (ColorVar.Hex "#80b0e0")
                (ColorVar.Hex "#6090d0")
                (ColorVar.Hex "#1e40af")
                (ColorVar.Hex "#ffffff") }
      ToneStates =
        { Default =
            stateStop
                (ColorVar.Hex "#ededed")
                (ColorVar.Hex "#dedede")
                (ColorVar.OKLCH(0.3, 0.02, 240.0, 1.0))
                (ColorVar.Hex "#0a0a0a")
                (ColorVar.OKLCH(0.7, 0.18, 30.0, 1.0))
                (ColorVar.Hex "#222222")
                (ColorVar.Hex "#000000")
                (ColorVar.Hex "#f5f5f5")
                (ColorVar.Hex "#888888")
                (ColorVar.Hex "#cccccc")
          Subdued =
            stateStop
                (ColorVar.Hex "#dfdfdf")
                (ColorVar.Hex "#bbbbbb")
                (ColorVar.OKLCH(0.4, 0.03, 240.0, 1.0))
                (ColorVar.Hex "#1a1a1a")
                (ColorVar.Hex "#aaaaaa")
                (ColorVar.Hex "#444444")
                (ColorVar.Hex "#333333")
                (ColorVar.Hex "#f5f5f5")
                (ColorVar.Hex "#888888")
                (ColorVar.Hex "#cccccc")
          Brand =
            stateStop
                (ColorVar.OKLCH(0.9, 0.06, 230.0, 1.0))
                (ColorVar.Hex "#a8c8f0")
                (ColorVar.OKLCH(0.35, 0.2, 230.0, 1.0))
                (ColorVar.OKLCH(0.25, 0.22, 230.0, 1.0))
                (ColorVar.Hex "#2050a0")
                (ColorVar.Hex "#1040c0")
                (ColorVar.Hex "#0830a0")
                (ColorVar.Hex "#f5f5f5")
                (ColorVar.Hex "#888888")
                (ColorVar.Hex "#cccccc")
          Success =
            stateStop
                (ColorVar.Hex "#d4f7e0")
                (ColorVar.Hex "#90e0b0")
                (ColorVar.OKLCH(0.4, 0.17, 150.0, 1.0))
                (ColorVar.Hex "#024028")
                (ColorVar.CssRaw "rgb(80 200 130 / 0.75)")
                (ColorVar.Hex "#005838")
                (ColorVar.Hex "#004028")
                (ColorVar.Hex "#f5f5f5")
                (ColorVar.Hex "#888888")
                (ColorVar.Hex "#cccccc")
          Warning =
            stateStop
                (ColorVar.Hex "#fff0c0")
                (ColorVar.Hex "#fcd070")
                (ColorVar.Hex "#804000")
                (ColorVar.Hex "#502800")
                (ColorVar.OKLCH(0.7, 0.14, 80.0, 1.0))
                (ColorVar.Hex "#984400")
                (ColorVar.Hex "#783400")
                (ColorVar.Hex "#f5f5f5")
                (ColorVar.Hex "#888888")
                (ColorVar.Hex "#cccccc")
          Critical =
            stateStop
                (ColorVar.CssRaw "linear-gradient(180deg, #ffd6d6, #ffb6b6)")
                (ColorVar.Hex "#fab0b0")
                (ColorVar.Hex "#800808")
                (ColorVar.Hex "#600808")
                (ColorVar.Hex "#c06060")
                (ColorVar.Hex "#a00000")
                (ColorVar.Hex "#800000")
                (ColorVar.Hex "#f5f5f5")
                (ColorVar.Hex "#888888")
                (ColorVar.Hex "#cccccc")
          Info =
            stateStop
                (ColorVar.Hex "#d6e6ff")
                (ColorVar.Hex "#a8c8f0")
                (ColorVar.OKLCH(0.3, 0.19, 250.0, 1.0))
                (ColorVar.Hex "#101840")
                (ColorVar.Hex "#6090c8")
                (ColorVar.Hex "#143090")
                (ColorVar.Hex "#0d2070")
                (ColorVar.Hex "#f5f5f5")
                (ColorVar.Hex "#888888")
                (ColorVar.Hex "#cccccc") }
      Fonts =
        { Display = "\"Georgia\", serif"
          Sans = "\"Lato\", sans-serif"
          Mono = "\"JetBrains Mono\", monospace" }
      Spacing =
        { Xs = "2px"
          Sm = "6px"
          Md = "10px"
          Lg = "14px"
          Xl = "22px" }
      FontScale =
        { Xs = "11px"
          Sm = "12.5px"
          Base = "15px"
          Lg = "17px"
          Xl = "21px"
          XXl = "25px"
          XXXl = "30px" }
      FontWeight =
        { Regular = 350
          Medium = 450
          Semibold = 550
          Bold = 750 }
      LineHeight =
        { Tight = 1.1
          Normal = 1.6
          Relaxed = 1.9 }
      Radius =
        { Sm = "3px"
          Md = "5px"
          Lg = "9px"
          Full = "12345px" }
      ButtonSize =
        { PadY = "var(--fuaran-space-xs, 2px)"
          PadX = "var(--fuaran-space-sm, 6px)"
          FontSize = "var(--fuaran-text-sm, 12.5px)" }
      BorderWidth = "2px"
      FocusRing =
        { Width = "3px"
          Offset = "1px"
          Style = "dashed" }
      Accent =
        { SubtleBg = ColorVar.Hex "#f3edff"
          Fg = ColorVar.OKLCH(0.45, 0.18, 290.0, 1.0)
          Graphical = ColorVar.Hex "#7a4cc0"
          OutlineBorder = ColorVar.CssRaw "var(--accent-border)"
          SolidBg = ColorVar.Hex "#6b3eb5"
          OnSolid = ColorVar.Hex "#ffffff" }
      CodeSyntax =
        { Bg = ColorVar.Hex "#151920"
          Fg = ColorVar.Hex "#e0e4ec"
          Keyword = ColorVar.Hex "#8ab4ff"
          String = ColorVar.Hex "#ebd080"
          Number = ColorVar.Hex "#ff9b8e"
          Comment = ColorVar.Hex "#939aa5"
          Type = ColorVar.Hex "#74dfb5"
          Punctuation = ColorVar.Hex "#bfa8e8" }
      ControlHeight =
        { Sm = "1.75rem"
          Md = "2.25rem"
          Lg = "2.75rem" }
      Measure = "56rem"
      Gutter = "clamp(1rem, 2.5vw, 2.25rem)"
      SectionAuto =
        { SectionAutoBg = "#ffffff"
          SectionAutoBorderWidth = "1px"
          SectionAutoBorderColor = "#e5e7eb"
          SectionAutoRuleTop = "1px solid #e5e7eb"
          SectionAutoShadow = "0 1px 2px rgba(0, 0, 0, 0.06)"
          SectionAutoRadius = "6px"
          SectionAutoPadding = "16px"
          AsideAutoRuleStart = "1px solid #d1d5db" }
      TabBar =
        { PaddingY = "10px"
          PaddingX = "30px"
          IndicatorColor = ColorVar.OKLCH(0.55, 0.18, 250.0, 1.0)
          IndicatorHeight = "3px"
          TextColor = ColorVar.Hex "#6b7280"
          TextActiveColor = ColorVar.CssRaw "color-mix(in oklch, #1d4ed8 80%, white)"
          TextHoverColor = ColorVar.Hex "#1e40af" }
      Segmented =
        { Background = ColorVar.Hex "#e8e8e8"
          ActiveBackground = ColorVar.Hex "#ffffff"
          ActiveForeground = ColorVar.OKLCH(0.45, 0.2, 230.0, 1.0)
          DividerColor = ColorVar.CssRaw "color-mix(in oklch, currentColor 15%, transparent)" }
      Breakpoints =
        { Sm = "600px"
          Md = "820px"
          Lg = "1200px" }
      Charts =
        { Series =
            [ ColorVar.Hex "#0a7e8c"
              ColorVar.OKLCH(0.55, 0.15, 30.0, 1.0)
              ColorVar.CssRaw "var(--house-series-3)" ]
          Positive = ColorVar.Hex "#2e8540"
          Negative = ColorVar.OKLCH(0.5, 0.18, 25.0, 1.0)
          Neutral = ColorVar.CssRaw "var(--house-neutral)" } }

/// Phase 2482 — the chart variables `Theme.toCss` emits that the reference
/// stylesheet deliberately does not declare: a read-only projection for the
/// host page, which no reference rule reads (overriding one in CSS recolours no
/// chart, so declaring them there would advertise an override that does nothing).
let private chartVariableNames (theme: Theme) : Set<string> =
    Theme.chartCssVariables theme.Charts |> List.map fst |> Set.ofList

[<Tests>]
let tests =
    testList
        "Theme as API"
        [
          // ── Two-way 191-variable bijection against fuaran-reference.css ───
          test "Defaults.theme |> Theme.toCss is an exact 191-variable bijection with fuaran-reference.css :root" {
              let referenceVars = referenceCssVariables ()
              let defaultsVars = themeVariables Defaults.theme

              let referenceNames = referenceVars |> Map.toList |> List.map fst |> Set.ofList
              let defaultsNames = defaultsVars |> Map.toList |> List.map fst |> Set.ofList

              let missingFromTheme = Set.difference referenceNames defaultsNames
              let extraInTheme = Set.difference defaultsNames referenceNames

              Expect.isEmpty
                  missingFromTheme
                  (sprintf "Variables in reference CSS but not emitted by Theme.toCss: %A" missingFromTheme)

              Expect.isEmpty
                  extraInTheme
                  (sprintf "Variables emitted by Theme.toCss but absent from reference CSS: %A" extraInTheme)

              Expect.equal defaultsNames.Count 191 "Theme.toCss emits exact 191 :root variables"
              Expect.equal referenceNames.Count 191 "fuaran-reference.css :root declares exact 191 variables"
          }

          test "Defaults.theme values match fuaran-reference.css byte-for-byte" {
              let referenceVars = referenceCssVariables ()
              let defaultsVars = themeVariables Defaults.theme

              let mismatches =
                  defaultsVars
                  |> Map.toList
                  |> List.choose (fun (name, value) ->
                      match Map.tryFind name referenceVars with
                      | Some refValue when refValue = value -> None
                      | Some refValue -> Some(name, value, refValue)
                      | None -> None)

              Expect.isEmpty
                  mismatches
                  (sprintf
                      "Theme.toCss values diverge from fuaran-reference.css. Triples are (variable, theme-value, reference-value): %A"
                      mismatches)
          }

          test
              "Phase 2482 / 3161 — Defaults.theme |> Theme.toCss includes the chart variables in :root at the Phase 875 values" {
              let referenceVars = referenceCssVariables ()
              let chart = Theme.chartCssVariables Defaults.theme.Charts

              Expect.equal
                  chart
                  [ "--fuaran-chart-series-1", "#1a86ac"
                    "--fuaran-chart-series-2", "#bf831c"
                    "--fuaran-chart-series-3", "#a51574"
                    "--fuaran-chart-series-4", "#21a766"
                    "--fuaran-chart-series-5", "#6454e5"
                    "--fuaran-chart-series-6", "#af153d"
                    "--fuaran-chart-series-7", "#21a2b2"
                    "--fuaran-chart-series-8", "#d3241b"
                    "--fuaran-chart-positive", "#21a766"
                    "--fuaran-chart-negative", "#d3241b"
                    "--fuaran-chart-neutral", "#999999" ]
                  "the chart variables carry the shipped palette in assignment order"

              for name, value in chart do
                  Expect.equal
                      (Map.tryFind name referenceVars)
                      (Some value)
                      (sprintf "%s matches fuaran-reference.css :root" name)
          }

          test "Phase 2482 — a theme serialised before the chart group decodes to the default chart tokens" {
              let json = Theme.toJson Defaults.theme
              let charts = json.IndexOf ",\"charts\":"

              Expect.isGreaterThan charts 0 "the encoder writes the charts group"

              // Drop the trailing group: the result is exactly the pre-2482 wire shape.
              let legacy = json.Substring(0, charts) + "}"

              match Theme.fromJson legacy with
              | Ok parsed -> Expect.equal parsed Defaults.theme "an absent charts group is the default"
              | Error e -> failtestf "a pre-2482 theme JSON must still decode: %s" e
          }

          test "Phase 2482 — a gapped series key set is refused by name" {
              let json = (Theme.toJson Defaults.theme).Replace("\"2\":{", "\"9\":{")

              match Theme.fromJson json with
              | Ok _ -> failtest "a series object missing slot 2 must not decode"
              | Error e -> Expect.stringContains e "\"2\" is missing" "the refusal names the missing slot"
          }

          test "Theme.toCss emits a :root { ... } block with every variable on its own line" {
              let css = Theme.toCss Defaults.theme

              Expect.isTrue (css.StartsWith ":root {") "starts with :root {"
              Expect.isTrue (css.TrimEnd().EndsWith "}") "ends with closing brace"
              Expect.stringContains css "--fuaran-tone-default-bg" "contains the default-bg variable"
              Expect.stringContains css "--fuaran-border-width" "contains the border-width variable"
          }

          // ── Round-trip: every field × every ColorVar case ─────────────
          test "Defaults.theme round-trips through toJson / fromJson" {
              let json = Theme.toJson Defaults.theme

              match Theme.fromJson json with
              | Ok parsed ->
                  // Theme is a deep record of records — structural equality
                  // works because every leaf is a comparable primitive
                  // (string / int / float / Hex<string> / CssRaw<string> /
                  // OKLCH of primitives).
                  Expect.equal parsed Defaults.theme "Defaults.theme round-trip preserves every field"
              | Error e -> failtestf "Defaults.theme failed to round-trip: %s" e
          }

          test "Exotic theme (every field overridden, every ColorVar case used) round-trips" {
              let json = Theme.toJson exoticTheme

              match Theme.fromJson json with
              | Ok parsed ->
                  Expect.equal parsed exoticTheme "Exotic theme round-trip preserves every field × every ColorVar"
              | Error e -> failtestf "Exotic theme failed to round-trip: %s" e
          }

          test "ColorVar.Hex round-trips" {
              let theme =
                  { Defaults.theme with
                      Tones =
                          { Defaults.theme.Tones with
                              Brand =
                                  { Defaults.theme.Tones.Brand with
                                      Background = ColorVar.Hex "#abcdef" } } }

              match Theme.fromJson (Theme.toJson theme) with
              | Ok p -> Expect.equal p.Tones.Brand.Background (ColorVar.Hex "#abcdef") "Hex preserved"
              | Error e -> failtestf "Hex round-trip failed: %s" e
          }

          test "ColorVar.OKLCH round-trips with all four components" {
              let original = ColorVar.OKLCH(0.42, 0.13, 247.5, 0.85)

              let theme =
                  { Defaults.theme with
                      Tones =
                          { Defaults.theme.Tones with
                              Brand =
                                  { Defaults.theme.Tones.Brand with
                                      Foreground = original } } }

              match Theme.fromJson (Theme.toJson theme) with
              | Ok p -> Expect.equal p.Tones.Brand.Foreground original "OKLCH (l, c, h, alpha) preserved"
              | Error e -> failtestf "OKLCH round-trip failed: %s" e
          }

          test "ColorVar.CssRaw round-trips with escape-needing characters" {
              let raw = "color-mix(in oklch, var(--brand) 60%, white)"

              let theme =
                  { Defaults.theme with
                      Tones =
                          { Defaults.theme.Tones with
                              Brand =
                                  { Defaults.theme.Tones.Brand with
                                      Border = ColorVar.CssRaw raw } } }

              match Theme.fromJson (Theme.toJson theme) with
              | Ok p -> Expect.equal p.Tones.Brand.Border (ColorVar.CssRaw raw) "CssRaw preserved verbatim"
              | Error e -> failtestf "CssRaw round-trip failed: %s" e
          }

          test "Theme.colorVarToCss emits the documented CSS form for each ColorVar case" {
              Expect.equal (Theme.colorVarToCss (ColorVar.Hex "#1d4ed8")) "#1d4ed8" "Hex emits the value verbatim"

              Expect.equal
                  (Theme.colorVarToCss (ColorVar.OKLCH(0.5, 0.15, 240.0, 1.0)))
                  "oklch(0.5 0.15 240 / 1)"
                  "OKLCH emits the oklch() function form"

              Expect.equal
                  (Theme.colorVarToCss (ColorVar.CssRaw "currentColor"))
                  "currentColor"
                  "CssRaw passes through unchanged"
          }

          test "Theme.fromJson returns Error on malformed input rather than throwing" {
              match Theme.fromJson "{ not json" with
              | Ok _ -> failtest "Expected Error for malformed JSON"
              | Error _ -> ()
          }

          test "Theme.fromJson returns Error on missing field" {
              let partialJson = """{"tones":{}}"""

              match Theme.fromJson partialJson with
              | Ok _ -> failtest "Expected Error for missing Theme field"
              | Error _ -> ()
          }

          // ── Sample themes (Fuaran/samples/themes/) compile + round-trip ──
          test "Fuaran.Samples.Themes.Default mirrors Defaults.theme" {
              Expect.equal Fuaran.Samples.Themes.Default.theme Defaults.theme "Default sample is exactly Defaults.theme"
          }

          test "Fuaran.Samples.Themes.Dark round-trips through toJson / fromJson" {
              let dark = Fuaran.Samples.Themes.Dark.theme
              let json = Theme.toJson dark

              match Theme.fromJson json with
              | Ok parsed -> Expect.equal parsed dark "Dark theme round-trip preserves every field"
              | Error e -> failtestf "Dark theme failed to round-trip: %s" e
          }

          test "Fuaran.Samples.Themes.HighContrast round-trips through toJson / fromJson" {
              let hc = Fuaran.Samples.Themes.HighContrast.theme
              let json = Theme.toJson hc

              match Theme.fromJson json with
              | Ok parsed -> Expect.equal parsed hc "HighContrast theme round-trip preserves every field"
              | Error e -> failtestf "HighContrast theme failed to round-trip: %s" e
          }

          test "Sample themes project to a CSS-variable bundle with the expected variable count" {
              // Surface = 122 (10 surface baselines + 7×6 idle tones + 7×10 tone states);
              // Scale + charts = 42 (3 fonts + 7 text + 4 weights + 3 line-heights + 5 space +
              // 4 radius + 1 border + 2 button-pad + 2 focus-ring-geom + 11 charts);
              // Design Studio = 27 (6 accent + 8 code syntax + 3 control heights + 2 measure/gutter +
              // 8 section/aside auto-box separation tokens). Total = 191.
              let expectedCount = 191

              Expect.equal
                  (Theme.toCssVariables Fuaran.Samples.Themes.Default.theme |> List.length)
                  expectedCount
                  "Default sample emits 191 variables"

              Expect.equal
                  (Theme.toCssVariables Fuaran.Samples.Themes.Dark.theme |> List.length)
                  expectedCount
                  "Dark sample emits 191 variables"

              Expect.equal
                  (Theme.toCssVariables Fuaran.Samples.Themes.HighContrast.theme |> List.length)
                  expectedCount
                  "HighContrast sample emits 191 variables"
          }

          // ── Surface baselines & ToneStates round-trip ─────────────
          test "Defaults.theme.Surfaces and ToneStates are preserved through toJson / fromJson" {
              let json = Theme.toJson Defaults.theme

              match Theme.fromJson json with
              | Ok parsed ->
                  Expect.equal parsed.Surfaces Defaults.theme.Surfaces "SurfaceBaselines record round-trips"

                  Expect.equal
                      parsed.ToneStates
                      Defaults.theme.ToneStates
                      "ToneStates record (7 tones × 10 stops) round-trips"

                  Expect.equal parsed.Accent Defaults.theme.Accent "AccentTokens round-trips"
                  Expect.equal parsed.CodeSyntax Defaults.theme.CodeSyntax "CodeSyntaxTokens round-trips"
                  Expect.equal parsed.SectionAuto Defaults.theme.SectionAuto "SectionAutoTokens round-trips"
              | Error e -> failtestf "Defaults.theme round-trip failed: %s" e
          }

          test "Theme.toCss emits all 70 tone-state variables and focus-ring geometry/color" {
              let pairs = Theme.toCssVariables Defaults.theme
              let names = pairs |> List.map fst |> Set.ofList

              let expectedToneStateSlot =
                  [ for tone in [ "default"; "subdued"; "brand"; "success"; "warning"; "critical"; "info" ] do
                        for slot in
                            [ "hover-bg"
                              "active-bg"
                              "hover-fg"
                              "active-fg"
                              "focus-border"
                              "hover-solid-bg"
                              "active-solid-bg"
                              "disabled-bg"
                              "disabled-fg"
                              "disabled-border" ] do
                            sprintf "--fuaran-tone-%s-%s" tone slot ]
                  |> Set.ofList

              let missing = Set.difference expectedToneStateSlot names

              Expect.isEmpty missing (sprintf "tone-state vars missing from Theme.toCss: %A" missing)

              for ringField in [ "color"; "width"; "offset" ] do
                  let name = sprintf "--fuaran-focus-ring-%s" ringField

                  Expect.isTrue
                      (Set.contains name names)
                      (sprintf "focus-ring var %s present in Theme.toCss output" name)
          }

          test "Surfaces.FocusRingColor round-trips for all three ColorVar cases" {
              for color in
                  [ ColorVar.Hex "#abcdef"
                    ColorVar.OKLCH(0.45, 0.22, 18.0, 0.7)
                    ColorVar.CssRaw "color-mix(in oklch, var(--brand) 50%, transparent)" ] do
                  let theme =
                      { Defaults.theme with
                          Surfaces =
                              { Defaults.theme.Surfaces with
                                  FocusRingColor = color } }

                  match Theme.fromJson (Theme.toJson theme) with
                  | Ok p ->
                      Expect.equal
                          p.Surfaces.FocusRingColor
                          color
                          (sprintf "Surfaces.FocusRingColor preserved for %A" color)
                  | Error e -> failtestf "Surfaces.FocusRingColor round-trip failed for %A: %s" color e
          }

          test "ToneStates Brand slot edit round-trips and surfaces in Theme.toCss" {
              let theme =
                  { Defaults.theme with
                      ToneStates =
                          { Defaults.theme.ToneStates with
                              Brand =
                                  { Defaults.theme.ToneStates.Brand with
                                      HoverBg = ColorVar.Hex "#112233"
                                      HoverFg = ColorVar.Hex "#445566"
                                      FocusBorder = ColorVar.Hex "#778899"
                                      HoverSolidBg = ColorVar.Hex "#003388" } } }

              match Theme.fromJson (Theme.toJson theme) with
              | Ok p ->
                  Expect.equal
                      p.ToneStates.Brand.HoverBg
                      (ColorVar.Hex "#112233")
                      "ToneStates.Brand.HoverBg preserved across round-trip"
              | Error e -> failtestf "ToneStates edit round-trip failed: %s" e

              let pairs = Theme.toCssVariables theme |> Map.ofList

              Expect.equal
                  (Map.tryFind "--fuaran-tone-brand-hover-bg" pairs)
                  (Some "#112233")
                  "brand-hover-bg in CSS-variable list reflects typed override"

              Expect.equal
                  (Map.tryFind "--fuaran-tone-brand-hover-fg" pairs)
                  (Some "#445566")
                  "brand-hover-fg in CSS-variable list reflects typed override"

              Expect.equal
                  (Map.tryFind "--fuaran-tone-brand-focus-border" pairs)
                  (Some "#778899")
                  "brand-focus-border in CSS-variable list reflects typed override"

              Expect.equal
                  (Map.tryFind "--fuaran-tone-brand-hover-solid-bg" pairs)
                  (Some "#003388")
                  "brand-hover-solid-bg in CSS-variable list reflects typed override"
          }

          test
              "Phase 3152 / 3161 — tone-*-on-solid tokens are promoted into :root (191 bijection) and referenced at solid control sites" {
              let referenceVars = referenceCssVariables ()

              let stripped =
                  Regex.Replace(File.ReadAllText referenceCssPath, @"/\*[\s\S]*?\*/", "")

              for tone in [ "default"; "subdued"; "brand"; "success"; "warning"; "critical"; "info" ] do
                  let name = sprintf "--fuaran-tone-%s-on-solid" tone
                  Expect.isTrue (Map.containsKey name referenceVars) (sprintf "%s declared in :root" name)

              let brandMatches =
                  Regex.Matches(stripped, @"var\(--fuaran-tone-brand-on-solid,\s*#ffffff\)").Count

              let criticalMatches =
                  Regex.Matches(stripped, @"var\(--fuaran-tone-critical-on-solid,\s*#ffffff\)").Count

              Expect.isGreaterThanOrEqual
                  brandMatches
                  4
                  "fuaran-reference.css references var(--fuaran-tone-brand-on-solid, #ffffff) at solid brand controls"

              Expect.isGreaterThanOrEqual
                  criticalMatches
                  3
                  "fuaran-reference.css references var(--fuaran-tone-critical-on-solid, #ffffff) at solid critical controls"
          }

          test "Phase 3033 — stylesheet floor refuses unbalanced brackets alongside comments and exfil functions" {
              for bad in
                  [ "calc(1px"
                    "1px)"
                    "[col-start 1fr"
                    "col-end] 1fr"
                    "([1fr)]"
                    "red /* unclosed"
                    "image-set(\"https://evil/x\")"
                    "src(\"https://evil/x\")"
                    "cross-fade(50% #fff, #000)" ] do
                  Expect.isFalse
                      (EmissionGrammar.isSafeStylesheetValue bad)
                      (sprintf "stylesheet floor must refuse %A" bad)

              for good in
                  [ "calc(1rem + 2px)"
                    "[col-start] 1fr [col-end]"
                    "var(--fuaran-tone-brand-bg, #3730a3)" ] do
                  Expect.isTrue
                      (EmissionGrammar.isSafeStylesheetValue good)
                      (sprintf "stylesheet floor allow twin %A must pass" good)
          }

          test "Phase 3035 — Theme.fromJson caps JSON depth at MaxJsonDepth and parses numbers culture-invariantly" {
              let tooDeep =
                  String.replicate (WireLimits.MaxJsonDepth + 1) "{\"a\":"
                  + "\"#000000\""
                  + String.replicate (WireLimits.MaxJsonDepth + 1) "}"

              match Theme.fromJson tooDeep with
              | Ok _ -> failtest "Theme.fromJson must refuse nesting deeper than MaxJsonDepth"
              | Error msg -> Expect.stringContains msg "MaxJsonDepth" "error names MaxJsonDepth"

              match Fuaran.Tests.CorpusRoot.tryFind () with
              | None -> ()
              | Some root ->
                  let payload =
                      File.ReadAllText(Path.Combine(root, "limits", "theme-json-over-max-depth.json"))

                  match Theme.fromJson payload with
                  | Ok _ -> failtest "limits/theme-json-over-max-depth.json must be refused"
                  | Error msg -> Expect.stringContains msg "MaxJsonDepth" "corpus refusal names MaxJsonDepth"

              let savedCulture = System.Globalization.CultureInfo.CurrentCulture

              try
                  System.Globalization.CultureInfo.CurrentCulture <- System.Globalization.CultureInfo("de-DE")
                  let encoded = Theme.toJson Defaults.theme

                  match Theme.fromJson encoded with
                  | Error e -> failtestf "Theme.fromJson failed under comma-decimal culture de-DE: %s" e
                  | Ok decoded ->
                      Expect.equal
                          decoded.LineHeight
                          Defaults.theme.LineHeight
                          "LineHeight floats parse invariantly under de-DE"

                      Expect.equal decoded Defaults.theme "full Theme round-trips cleanly under de-DE"
              finally
                  System.Globalization.CultureInfo.CurrentCulture <- savedCulture
          }

          test
              "fuaran-reference-skin.css carries the exact 191 :root bijection while fuaran-mechanics.css carries zero :root declarations" {
              let skinVars = rootCssVariablesFrom skinCssPath
              let refVars = referenceCssVariables ()
              let defaultsVars = themeVariables Defaults.theme

              Expect.equal
                  skinVars
                  refVars
                  "fuaran-reference-skin.css :root must match concatenated fuaran-reference.css :root"

              Expect.equal
                  skinVars
                  defaultsVars
                  "fuaran-reference-skin.css :root must maintain exact 191-variable bijection with Theme.toCssVariables"

              let mechanicsStripped =
                  Regex.Replace(File.ReadAllText mechanicsCssPath, @"/\*[\s\S]*?\*/", "")

              Expect.isFalse
                  (Regex.IsMatch(mechanicsStripped, @":root\b"))
                  "fuaran-mechanics.css must not declare :root"
          }

          test "Phase 3343 — Theme.toCss emits both 191 :root variables and 191 --fuaran-root-* anchor variables" {
              let customTheme =
                  { Defaults.theme with
                      Surfaces =
                          { Defaults.theme.Surfaces with
                              SurfaceBg = ColorVar.Hex "#0f172a" } }

              let css = Theme.toCss customTheme

              Expect.stringContains css "--fuaran-surface-bg: #0f172a;" "emits custom :root surface-bg"
              Expect.stringContains css "--fuaran-root-surface-bg: #0f172a;" "emits matching --fuaran-root-* anchor"

              let rootBlocks = Regex.Matches(css, @":root\s*\{([\s\S]*?)\}")
              Expect.equal rootBlocks.Count 2 "Theme.toCss emits two :root blocks (primary + root anchors)"

              let anchorDecls =
                  Regex.Matches(rootBlocks[1].Groups[1].Value, @"--fuaran-root-[a-z0-9-]+\s*:\s*[^;]+;")

              Expect.equal anchorDecls.Count 191 "second :root block carries all 191 --fuaran-root-* anchor tokens"
          }

          test
              "Phase 3343 — mountBoundaryReanchorDeclarations isolates typed and arbitrary tokens, supports guest theme, and stays empty when no scope is active" {
              // Standalone mount with no enclosing Box.themeScope and no guest theme emits nothing.
              Expect.isEmpty
                  (Theme.mountBoundaryReanchorDeclarations None None Map.empty)
                  "standalone mount emits zero re-anchor declarations"

              let ancestorScope =
                  Map.ofList [ "--fuaran-surface-bg", "#111827"; "--fuaran-color-primary", "#0f766e" ]

              let isolated = Theme.mountBoundaryReanchorDeclarations None None ancestorScope

              Expect.equal
                  isolated
                  [ "--fuaran-color-primary", "initial"
                    "--fuaran-surface-bg", "var(--fuaran-root-surface-bg, #ffffff)" ]
                  "typed token re-anchors to --fuaran-root-* fallback; arbitrary token resets to initial"

              let customRoot =
                  { Defaults.theme with
                      Surfaces =
                          { Defaults.theme.Surfaces with
                              SurfaceBg = ColorVar.Hex "#0b1120" } }

              let isolatedWithRoot =
                  Theme.mountBoundaryReanchorDeclarations None (Some customRoot) ancestorScope

              Expect.equal
                  isolatedWithRoot
                  [ "--fuaran-color-primary", "initial"; "--fuaran-surface-bg", "#0b1120" ]
                  "explicit rootTheme supplies concrete root values for typed tokens"

              let guestTheme =
                  { Defaults.theme with
                      Surfaces =
                          { Defaults.theme.Surfaces with
                              SurfaceBg = ColorVar.Hex "#fef3c7" } }

              let withGuest =
                  Theme.mountBoundaryReanchorDeclarations (Some guestTheme) None ancestorScope
                  |> Map.ofList

              Expect.equal
                  (Map.tryFind "--fuaran-surface-bg" withGuest)
                  (Some "#fef3c7")
                  "guestTheme re-anchors typed tokens to the guest theme"

              Expect.equal
                  (Map.tryFind "--fuaran-color-primary" withGuest)
                  (Some "initial")
                  "ancestor custom tokens outside guestTheme still reset to initial"
          }

          test "Phase 3343 — resolveGuestThemePolicy handles Isolate, UseTheme, and Inherit opt-in" {
              let scope = Map.ofList [ "--fuaran-surface-bg", "#111827" ]

              let iso = Theme.resolveGuestThemePolicy Theme.GuestThemePolicy.Isolate None scope
              Expect.isFalse iso.InheritTheme "Isolate does not opt into inheritance"
              Expect.isEmpty iso.GuestScope "Isolate resets guest lexical scope"
              Expect.isNonEmpty iso.ReanchorDecls "Isolate emits re-anchor declarations"

              let inh = Theme.resolveGuestThemePolicy Theme.GuestThemePolicy.Inherit None scope
              Expect.isTrue inh.InheritTheme "Inherit emits opt-in marker"
              Expect.isEmpty inh.ReanchorDecls "Inherit suppresses re-anchor declarations"
              Expect.equal inh.GuestScope scope "Inherit forwards enclosing lexical scope to guest overlays"
          }

          test
              "Phase 3343 — ElementPlan modalWithThemeScope, popoverThemeStyle, and mountBoundaryWithTheme honour Permissive and Strict CSP" {
              let scope =
                  Theme.mergeThemeScope
                      (Map.ofList [ "--fuaran-surface-bg", "#111827"; "--fuaran-color-primary", "#0f766e" ])
                      [ "--fuaran-color-primary", "#be123c" ]

              let modalSpec: ModalSpec<obj> =
                  { Defaults.modal with
                      Open = Binding.Static(Some true)
                      Heading = Some(TextSource.Literal "Scoped Dialog") }

              let permissivePc: ElementPlan.PlanContext<obj, string> =
                  { Sources = BindingResolver.empty
                    Csp = Csp.Permissive
                    Collector = None
                    Egress = Sanitize.denyNonLocalEgress
                    NodeId = "m-1"
                    Child = fun _ -> ElementPlan.Plan.Nothing }

              let permissivePlan =
                  ElementPlan.LayoutPlan.modalWithThemeScope permissivePc modalSpec [] scope

              match permissivePlan with
              | ElementPlan.Plan.Element el ->
                  let styleDecls =
                      el.Props
                      |> List.collect (function
                          | ElementPlan.Prop.Style pairs -> pairs
                          | _ -> [])

                  Expect.equal
                      styleDecls
                      [ "--fuaran-color-primary", "#be123c"; "--fuaran-surface-bg", "#111827" ]
                      "inner Box.themeScope overrides outer and forwards sorted pairs onto overlay root"
              | other -> failtestf "expected Plan.Element, got %A" other

              let collector = Csp.StyleCollector()

              let popClass, popDecls =
                  ElementPlan.LayoutPlan.popoverThemeStyle (Csp.Strict "n1") (Some collector) "p-1" scope

              Expect.stringStarts (popClass.Trim()) Csp.classRoot "Strict CSP emits generated class on popover"
              Expect.isEmpty popDecls "Strict CSP emits zero inline declarations on popover"
              Expect.isFalse collector.IsEmpty "Strict CSP collects popover theme rule"

              let mountCollector = Csp.StyleCollector()
              let mountReanchor = Theme.mountBoundaryReanchorDeclarations None None scope

              let mountPlan =
                  ElementPlan.StructuralPlan.mountBoundaryWithTheme
                      (Csp.Strict "n1")
                      (Some mountCollector)
                      "mnt-1"
                      "guest-a"
                      false
                      mountReanchor
                      (ElementPlan.StructuralPlan.mountPlaceholder "guest-a")

              match mountPlan with
              | ElementPlan.Plan.Element el ->
                  let hasStyleProp =
                      el.Props
                      |> List.exists (function
                          | ElementPlan.Prop.Style _ -> true
                          | _ -> false)

                  Expect.isFalse hasStyleProp "Strict CSP mount boundary emits zero inline style props"
                  Expect.isFalse mountCollector.IsEmpty "Strict CSP collects mount re-anchor rule"
              | other -> failtestf "expected Plan.Element, got %A" other
          } ]
