module Fuaran.UI.ColourDesigner.Tests.DesignRecipeAndPresetsTests

open System
open System.IO
open Expecto
open Fuaran.Core
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.ThemeManifest
open Fuaran.UI.ColourDesigner

let private unwrapOk msg =
    function
    | Ok v -> v
    | Error e -> failtestf "%s: expected Ok, got Error: %A" msg e

let private unwrapErr msg =
    function
    | Error e -> e
    | Ok v -> failtestf "%s: expected Error, got Ok: %A" msg v

let private assertBrandCriticalCvdAbove (floor: float) (modeLabel: string) (modeMap: SurfaceMap<SurfacePalette>) =
    for surf in ConcreteSurface.all do
        let pal = SurfaceMap.get surf modeMap
        let brandFg = (ToneMap.get ToneVariant.Brand pal.Tones).Fg
        let critFg = (ToneMap.get ToneVariant.Critical pal.Tones).Fg

        let sep =
            Cvd.tryCheckBrandCriticalSeparationHex floor brandFg critFg
            |> unwrapOk (sprintf "%s.%A brand/critical hex" modeLabel surf)

        Expect.isTrue
            sep.Passed
            (sprintf
                "%s.%A Brand (%s) vs Critical (%s) CVD DeltaE = %.2f < %.2f (%A)"
                modeLabel
                surf
                brandFg
                critFg
                sep.WorstDeltaE
                floor
                sep.WorstVisionMode)

let private assertWcagSlots (modeLabel: string) (modeMap: SurfaceMap<SurfacePalette>) (codeSyntax: ResolvedCodeSyntax) =
    for surf in ConcreteSurface.all do
        let pal = SurfaceMap.get surf modeMap
        let bg = pal.Baselines.SurfaceBg

        let checkMin role minRatio fg =
            let r = Oklch.tryContrastRatioHex fg bg |> Option.defaultValue 0.0

            Expect.isTrue
                (r >= minRatio - 0.01)
                (sprintf "%s.%A %s (%s on %s) ratio %.2f < %.2f" modeLabel surf role fg bg r minRatio)

        checkMin "PrimaryInk" 4.5 pal.Baselines.PrimaryInk
        checkMin "SecondaryInk" 4.5 pal.Baselines.SecondaryInk
        checkMin "MutedInk" 4.5 pal.Baselines.MutedInk
        checkMin "ControlBorder" 3.0 pal.Baselines.ControlBorder

        for tone in ToneMap.allTones do
            let idle: ResolvedToneIdle = ToneMap.get tone pal.Tones
            checkMin (sprintf "Tone.%A.Fg" tone) 4.5 idle.Fg

            let onSolidR =
                Oklch.tryContrastRatioHex idle.OnSolid idle.SolidBg |> Option.defaultValue 0.0

            Expect.isTrue
                (onSolidR >= 4.5 - 0.01)
                (sprintf "%s.%A Tone.%A OnSolid ratio %.2f < 4.5" modeLabel surf tone onSolidR)

    for label, tokHex in
        [ "Keyword", codeSyntax.Keyword
          "String", codeSyntax.String
          "Number", codeSyntax.Number
          "Type", codeSyntax.Type
          "Punctuation", codeSyntax.Punctuation
          "Comment", codeSyntax.Comment ] do
        let r = Oklch.tryContrastRatioHex tokHex codeSyntax.Bg |> Option.defaultValue 0.0

        Expect.isTrue
            (r >= 4.5 - 0.01)
            (sprintf "%s code syntax %s (%s on %s) ratio %.2f < 4.5" modeLabel label tokHex codeSyntax.Bg r)

let private countCustomPropsInRoot (css: string) : int =
    css.Split '\n'
    |> Array.filter (fun line ->
        let t = line.TrimStart()
        t.StartsWith "--fuaran-")
    |> Array.distinctBy (fun line ->
        let idx = line.IndexOf ':'

        if idx > 0 then
            line.Substring(0, idx).Trim()
        else
            line.Trim())
    |> Array.length

[<Tests>]
let scientificModernismAndRecipeTests =
    testList
        "ScientificModernism presets and DesignRecipe v1"
        [ test
              "all six curated ScientificModernism presets compile cleanly and pass Light/Dark WCAG, Machado CVD >= 18, and chart invariants" {
              let expectedIds =
                  [ "mineral-and-copper"
                    "source-loch-and-paper"
                    "deep-water-and-citron"
                    "carbon-and-citron"
                    "oxide-and-slate"
                    "ultramarine" ]

              Expect.equal ScientificModernism.presetIds expectedIds "exact six curated preset slugs"
              Expect.equal ScientificModernism.presets.Length 6 "six curated recipes"

              for desc in ScientificModernism.presetDescriptors do
                  let validated = DesignRecipe.validate desc.Recipe |> unwrapOk desc.Id
                  Expect.equal validated.SchemaVersion 1 "schemaVersion = 1"
                  Expect.equal validated.DesignLanguageId ScientificModernism.Id "targets scientific-modernism"
                  Expect.equal validated.PresetId (Some desc.Id) "carries curated presetId"

                  let spec, resolved, compileDiags =
                      ScientificModernism.compileRecipe validated |> unwrapOk ("compile " + desc.Id)

                  let verifyDiags = Compiler.verifyResolvedTheme resolved
                  let allDiags = compileDiags @ verifyDiags |> List.distinct

                  Expect.isEmpty
                      (allDiags |> List.filter (fun d -> d.Severity = DiagnosticSeverity.Error))
                      (sprintf "%s has zero compiler/verify errors: %A" desc.Id allDiags)

                  Expect.isEmpty
                      (allDiags |> List.filter (fun d -> d.Severity = DiagnosticSeverity.Warning))
                      (sprintf "%s has zero warnings: %A" desc.Id allDiags)

                  Expect.equal (ResolvedTheme.colourValueCount resolved) 1220 "canonical 1,220 colour slots"
                  Expect.isTrue (ResolvedTheme.scaleTokenCount resolved >= 42) "canonical typography + spatial scales"
                  Expect.isGreaterThan spec.Tokens.Length 0 "compiled spec carries tokens"

                  assertBrandCriticalCvdAbove Cvd.DefaultBrandCriticalMinDeltaE (desc.Id + ".light") resolved.Light
                  assertBrandCriticalCvdAbove Cvd.DefaultBrandCriticalMinDeltaE (desc.Id + ".dark") resolved.Dark
                  assertWcagSlots (desc.Id + ".light") resolved.Light resolved.LightCodeSyntax
                  assertWcagSlots (desc.Id + ".dark") resolved.Dark resolved.DarkCodeSyntax

                  let manifest = Compiler.toThemeManifest resolved
                  let manifestCheck = ThemeBridge.verify manifest

                  Expect.isEmpty
                      (ThemeBridge.VerificationResult.violations manifestCheck)
                      (sprintf "%s ThemeBridge contrast checks pass" desc.Id)

                  Expect.isEmpty manifestCheck.ChartPalette (sprintf "%s chart palette checks pass" desc.Id)

                  let css = Compiler.tryEmitCss resolved |> unwrapOk (sprintf "%s tryEmitCss" desc.Id)

                  Expect.stringContains css ".dark" (sprintf "%s emits Light + Dark CSS" desc.Id)
                  Expect.isFalse (css.Contains "</style>") "no style break-out"
                  Expect.equal (countCustomPropsInRoot css) 191 (sprintf "%s emits 191 --fuaran-* vars" desc.Id)
          }

          test
              "curated preset signature characteristics: mineral-and-copper locks, carbon neutrality, oxide CVD safety, and distinct typography" {
              let _, _, mineralRes, _ =
                  ScientificModernism.compilePreset "mineral-and-copper"
                  |> unwrapOk "mineral-and-copper"

              let mineralLightCanvas = SurfaceMap.get ConcreteSurface.Canvas mineralRes.Light
              Expect.equal mineralLightCanvas.Baselines.SurfaceBg "#faf9f5" "mineral-and-copper warm ivory canvas"

              Expect.equal
                  (ToneMap.get ToneVariant.Brand mineralLightCanvas.Tones).SolidBg
                  "#193e47"
                  "mineral-and-copper deep slate-teal solid"

              Expect.equal mineralLightCanvas.Accent.Fg "#965432" "mineral-and-copper copper accent text"

              Expect.equal
                  mineralLightCanvas.Accent.Graphical
                  "#b46c46"
                  "mineral-and-copper burnished copper graphical lock"

              let accentSolidOnRatio =
                  Oklch.tryContrastRatioHex mineralLightCanvas.Accent.OnSolid mineralLightCanvas.Accent.SolidBg
                  |> Option.defaultValue 0.0

              Expect.isGreaterThanOrEqual
                  accentSolidOnRatio
                  4.5
                  "solved copper SolidBg guarantees >= 4.5:1 OnSolid contrast"

              Expect.stringContains mineralRes.Scale.FontSans "IBM Plex Sans" "IBM Plex Sans interface font"
              Expect.stringContains mineralRes.Scale.FontMono "IBM Plex Mono" "IBM Plex Mono monospace font"

              let _, _, lochRes, _ =
                  ScientificModernism.compilePreset "source-loch-and-paper"
                  |> unwrapOk "source-loch-and-paper"

              Expect.stringContains lochRes.Scale.FontDisplay "EB Garamond" "loch & paper EB Garamond display"

              let _, _, carbonRes, _ =
                  ScientificModernism.compilePreset "carbon-and-citron"
                  |> unwrapOk "carbon-and-citron"

              let carbonCanvas = SurfaceMap.get ConcreteSurface.Canvas carbonRes.Light
              let carbonBrandFg = (ToneMap.get ToneVariant.Brand carbonCanvas.Tones).Fg
              let brandLch = Oklch.tryFromHex carbonBrandFg |> Option.get
              Expect.isLessThan brandLch.C 0.02 "carbon-and-citron preserves near-neutral ink instead of saturated cyan"
              Expect.stringContains carbonRes.Scale.FontDisplay "Space Grotesk" "carbon Space Grotesk display"

              let _, _, oxideRes, _ =
                  ScientificModernism.compilePreset "oxide-and-slate"
                  |> unwrapOk "oxide-and-slate"

              let oxideCanvasLight = SurfaceMap.get ConcreteSurface.Canvas oxideRes.Light
              let oxideCanvasDark = SurfaceMap.get ConcreteSurface.Canvas oxideRes.Dark

              let oxideSepLight =
                  Cvd.tryCheckBrandCriticalSeparationHex
                      Cvd.DefaultBrandCriticalMinDeltaE
                      (ToneMap.get ToneVariant.Brand oxideCanvasLight.Tones).Fg
                      (ToneMap.get ToneVariant.Critical oxideCanvasLight.Tones).Fg
                  |> unwrapOk "oxide light sep"

              let oxideSepDark =
                  Cvd.tryCheckBrandCriticalSeparationHex
                      Cvd.DefaultBrandCriticalMinDeltaE
                      (ToneMap.get ToneVariant.Brand oxideCanvasDark.Tones).Fg
                      (ToneMap.get ToneVariant.Critical oxideCanvasDark.Tones).Fg
                  |> unwrapOk "oxide dark sep"

              Expect.isTrue oxideSepLight.Passed "oxide-and-slate preserves CVD Brand vs Critical in Light"
              Expect.isTrue oxideSepDark.Passed "oxide-and-slate preserves CVD Brand vs Critical in Dark"
              Expect.stringContains oxideRes.Scale.FontDisplay "Source Serif 4" "oxide Source Serif 4 display"

              let _, _, ultraRes, _ =
                  ScientificModernism.compilePreset "ultramarine" |> unwrapOk "ultramarine"

              Expect.stringContains ultraRes.Scale.FontDisplay "Inter" "ultramarine Inter display"
              Expect.equal ultraRes.Scale.Radius.Md "0px" "ultramarine sharp Rules corner radius = 0px"
          }

          test
              "DesignRecipe canonical JSON, ?studio= delta URL, and ThemeManifest $extensions.fuaran.recipe round-trip losslessly" {
              for desc in ScientificModernism.presetDescriptors do
                  let encoded = DesignRecipe.encode desc.Recipe
                  let decoded = DesignRecipe.decode encoded |> unwrapOk ("decode " + desc.Id)
                  Expect.equal decoded desc.Recipe ("JSON round-trip for " + desc.Id)
                  Expect.isLessThan (Hash.utf8ByteCount encoded) DesignRecipe.MaxPayloadBytes "within 16 KB cap"

                  let frag =
                      ScientificModernism.encodeStudioFragment desc.Recipe
                      |> unwrapOk ("encode frag " + desc.Id)

                  Expect.stringStarts frag ("?studio=v1." + desc.Id + ".") "compact curated studio fragment"
                  Expect.isLessThanOrEqual frag.Length 48 "curated studio fragment is compact"

                  let fromFrag =
                      ScientificModernism.decodeStudioFragment frag
                      |> unwrapOk ("decode frag " + desc.Id)

                  Expect.equal fromFrag desc.Recipe ("studio fragment round-trip for " + desc.Id)

                  let wrappedUrl = "https://example.test/studio" + frag + "&tab=contrast"

                  let fromUrl =
                      ScientificModernism.decodeStudioFragment wrappedUrl
                      |> unwrapOk ("decode wrapped url " + desc.Id)

                  Expect.equal fromUrl desc.Recipe ("wrapped query URL extraction for " + desc.Id)

                  let _, resolved, _ =
                      ScientificModernism.compileRecipe desc.Recipe |> unwrapOk ("compile " + desc.Id)

                  let manifest = Compiler.toThemeManifest resolved

                  let manifestJson =
                      DesignRecipe.embedInThemeManifestJson desc.Recipe manifest
                      |> unwrapOk ("embed manifest " + desc.Id)

                  let extractedOpt, decodedManifest =
                      DesignRecipe.tryExtractFromThemeManifestJson manifestJson
                      |> unwrapOk ("extract manifest " + desc.Id)

                  Expect.equal extractedOpt (Some desc.Recipe) "extracted recipe equals original"
                  Expect.equal decodedManifest.Meta.Name manifest.Meta.Name "host ThemeManifest preserved"

              // Modified recipe with delta, custom fonts, spatial mix, and custom override
              let customRecipe =
                  { ScientificModernism.mineralAndCopper with
                      PresetId = None
                      Mode = ThemeMode.Dark
                      Colour =
                          { ScientificModernism.mineralAndCopper.Colour with
                              IdentityHue = 198.0
                              AccentHue = Some 78.0
                              AccentChroma = Some 0.14
                              NeutralTemperature = NeutralTemperature.Cool
                              ChromaticDistribution = ChromaticDistribution.Expressive }
                      Typography =
                          { ScientificModernism.mineralAndCopper.Typography with
                              DisplayFamily = "source-serif-4"
                              InterfaceFamily = "inter"
                              MonoFamily = "ibm-plex-mono"
                              BaseSizePx = 16.0 }
                      Spatial =
                          { ScientificModernism.mineralAndCopper.Spatial with
                              Separation = SeparationStrategy.Elevation
                              SecondarySeparationMix = Some SeparationStrategy.TonalSurfaces
                              CornerRadiusPx = 6.0 }
                      Overrides = Map.ofList [ "light.canvas.surface.bg", "#fbf9f5" ] }

              let customFrag =
                  ScientificModernism.encodeStudioFragment customRecipe
                  |> unwrapOk "encode customized studio fragment"

              Expect.stringStarts
                  customFrag
                  "?studio=v1.mineral-and-copper."
                  "PresetId = None anchors delta on default base with clear:[presetId]"

              let decodedCustom =
                  ScientificModernism.decodeStudioFragment customFrag
                  |> unwrapOk "decode customized studio fragment"

              Expect.equal decodedCustom.PresetId None "delta decode preserves PresetId = None"

              Expect.equal decodedCustom customRecipe "customized delta round-trip preserves all edits and clears"

              let cssA =
                  ScientificModernism.emitBrandCss customRecipe |> unwrapOk "emit custom CSS A"

              let cssB =
                  ScientificModernism.emitBrandCss decodedCustom |> unwrapOk "emit custom CSS B"

              Expect.equal cssA cssB "round-tripped recipe produces byte-identical CSS"
          }

          test
              "DesignRecipe adversarial refusal matrix rejects CSS/HTML injection, unknown fonts, over-limit payloads, and unsatisfiable constraints" {
              // 1. Unsafe CSS / HTML injection payloads inside overrides
              let hostileValues =
                  [ "https://evil", "url(https://evil.example/track.svg)"
                    "xss-style", "</style><script>alert(1)</script>"
                    "expr", "expression(alert(1))"
                    "proto", "javascript:alert(1)"
                    "css-semi", "#193e47; --leak: red" ]

              for label, badVal in hostileValues do
                  let hostileRecipe =
                      { ScientificModernism.mineralAndCopper with
                          Overrides = Map.ofList [ "light.canvas.tone.brand.solid-bg", badVal ] }

                  let refusal =
                      DesignRecipe.validate hostileRecipe |> unwrapErr ("reject hostile " + label)

                  Expect.equal refusal.Code RecipeRefusalCode.UnsafeStylesheetValue ("refusal code for " + label)

              // 2. Closed FontCatalogue allowlist rejects unlisted fonts & CSS injection syntax
              for badFont, expectedCode in
                  [ "Comic Sans MS", RecipeRefusalCode.UnapprovedFontFamily
                    "ibm-plex-sans, url(http://evil.invalid)", RecipeRefusalCode.UnsafeStylesheetValue ] do
                  let badFontRecipe =
                      { ScientificModernism.mineralAndCopper with
                          Typography =
                              { ScientificModernism.mineralAndCopper.Typography with
                                  DisplayFamily = badFont } }

                  let r = DesignRecipe.validate badFontRecipe |> unwrapErr badFont
                  Expect.equal r.Code expectedCode ("refuses bad font: " + badFont)

              // 3. Unknown DesignLanguageId, invalid language characters, UnknownPreset, UnsupportedSchemaVersion, PayloadTooLarge, DepthLimitExceeded
              let badLangChars =
                  { ScientificModernism.mineralAndCopper with
                      DesignLanguageId = "Bad Lang!" }

              Expect.equal
                  (DesignRecipe.validate badLangChars |> unwrapErr "bad lang chars").Code
                  RecipeRefusalCode.UnsafeStylesheetValue
                  "unsafe characters in DesignLanguageId refused"

              let emptyLang =
                  { ScientificModernism.mineralAndCopper with
                      DesignLanguageId = "" }

              Expect.equal
                  (DesignRecipe.validate emptyLang |> unwrapErr "empty lang").Code
                  RecipeRefusalCode.MalformedJson
                  "empty DesignLanguageId refused"

              let unknownLang =
                  { ScientificModernism.mineralAndCopper with
                      DesignLanguageId = "nonexistent-language" }

              let unknownLangCompile =
                  ScientificModernism.compileRecipe unknownLang
                  |> unwrapErr "compile unknown lang"

              Expect.equal
                  unknownLangCompile.Code
                  RecipeRefusalCode.UnknownDesignLanguage
                  "compile enforces language id"

              let badFrag =
                  ScientificModernism.decodeStudioFragment "?studio=v1.unknown-preset.e30"
                  |> unwrapErr "unknown preset frag"

              Expect.equal badFrag.Code RecipeRefusalCode.UnknownPreset "UnknownPreset from studio fragment"

              let futureVerJson =
                  DesignRecipe.encode ScientificModernism.mineralAndCopper
                  |> fun s -> s.Replace("\"schemaVersion\":1", "\"schemaVersion\":99")

              Expect.equal
                  (DesignRecipe.decode futureVerJson |> unwrapErr "schemaVersion=99").Code
                  RecipeRefusalCode.UnsupportedSchemaVersion
                  "UnsupportedSchemaVersion refusal"

              let oversizedJson =
                  sprintf "{\"schemaVersion\":1,\"padding\":\"%s\"}" (String.replicate 17000 "a")

              Expect.equal
                  (DesignRecipe.decode oversizedJson |> unwrapErr "oversized recipe").Code
                  RecipeRefusalCode.PayloadTooLarge
                  "16 KB payload limit enforced"

              let deepJson = String.replicate 20 "{\"a\":" + "1" + String.replicate 20 "}"

              Expect.equal
                  (DesignRecipe.decode deepJson |> unwrapErr "deep recipe").Code
                  RecipeRefusalCode.DepthLimitExceeded
                  "depth 16 nesting limit enforced"

              // 4. Out-of-range contrast floor (>21.0), unsatisfiable 21.0 floor, unsatisfiable contrast override, & unknown token override
              let outOfRangeFloor =
                  { ScientificModernism.mineralAndCopper with
                      Colour =
                          { ScientificModernism.mineralAndCopper.Colour with
                              TextContrastFloor = 22.0 } }

              Expect.equal
                  (DesignRecipe.validate outOfRangeFloor |> unwrapErr "floor 22").Code
                  RecipeRefusalCode.ContrastFloorOutOfRange
                  "contrast floor > 21.0 fails ContrastFloorOutOfRange"

              let impossibleFloor =
                  { ScientificModernism.mineralAndCopper with
                      Colour =
                          { ScientificModernism.mineralAndCopper.Colour with
                              TextContrastFloor = 21.0 } }

              let rFloor =
                  ScientificModernism.compileRecipe impossibleFloor
                  |> unwrapErr "impossible floor"

              Expect.equal
                  rFloor.Code
                  RecipeRefusalCode.UnsatisfiableOverride
                  "21:1 text contrast floor is mathematically unsatisfiable on warm paper"

              let lowContrastOverride =
                  { ScientificModernism.mineralAndCopper with
                      Overrides = Map.ofList [ "light.canvas.surface.primary-ink", "#eae8e2" ] }

              let rContrastOv =
                  ScientificModernism.compileRecipe lowContrastOverride
                  |> unwrapErr "unsatisfiable contrast override"

              Expect.equal
                  rContrastOv.Code
                  RecipeRefusalCode.UnsatisfiableOverride
                  "low-contrast ink override fails ContrastFloor check"

              let badOverride =
                  { ScientificModernism.mineralAndCopper with
                      Overrides = Map.ofList [ "nonexistent.token.slot", "#ffffff" ] }

              let rOv =
                  ScientificModernism.compileRecipe badOverride
                  |> unwrapErr "unknown token override"

              Expect.equal rOv.Code RecipeRefusalCode.UnsatisfiableOverride "unknown token override rejected explicitly"
          }

          test "OSS boundary purity: zero private domain/site names exist in ColourDesigner or Cli sources" {
              let bannedTerms =
                  [ "analytical" + "editorial"
                    "tool" + "up"
                    "diametr" + "ical"
                    "fortnum" + "insights" ]

              let repoSrc = Path.GetFullPath(Path.Combine(__SOURCE_DIRECTORY__, ".."))

              let targetDirs =
                  [ Path.Combine(repoSrc, "Fuaran.UI.ColourDesigner")
                    Path.Combine(repoSrc, "Fuaran.UI.ColourDesigner.Tests")
                    Path.Combine(repoSrc, "Fuaran.UI.Cli") ]

              for dir in targetDirs do
                  for path in Directory.GetFiles(dir, "*.fs") do
                      let lower = File.ReadAllText(path).ToLowerInvariant()

                      for term in bannedTerms do
                          Expect.isFalse
                              (lower.Contains term)
                              (sprintf "Private term '%s' leaked into OSS source '%s'" term (Path.GetFileName path))
          } ]
