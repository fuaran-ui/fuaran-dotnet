module Fuaran.UI.ColourDesigner.Tests.CliAiToolsAndStudioTests

open System
open System.IO
open Expecto
open Fuaran.Core
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.ThemeManifest
open Fuaran.UI.ColourDesigner
open Fuaran.UI.Cli
open Fuaran.UI.Testing

let private unwrapOk (label: string) (res: Result<'T, 'E>) : 'T =
    match res with
    | Ok v -> v
    | Error e -> failtestf "%s failed unexpectedly: %A" label e

let private withTempDir (fn: string -> unit) = TempDir.withTempDir "cd-test" fn

let private sampleSeedManifestJson =
    """{
  "$schema": "https://fuaran.dev/schemas/theme-manifest.v1.json",
  "meta": {
    "name": "Sample House Identity",
    "version": "1.0.0",
    "description": "Locked house colours and typefaces for seed-manifest tests."
  },
  "tokens": {
    "tone": {
      "default": {
        "bg": { "$type": "color", "$value": "#ffffff" },
        "fg": { "$type": "color", "$value": "#000000" },
        "border": { "$type": "color", "$value": "#d2d2d2" }
      },
      "subdued": {
        "bg": { "$type": "color", "$value": "#eee8e0" },
        "fg": { "$type": "color", "$value": "#4d4d4d" },
        "border": { "$type": "color", "$value": "#d8cfc3" }
      },
      "brand": {
        "bg": { "$type": "color", "$value": "#edf8f6" },
        "fg": { "$type": "color", "$value": "#007373" },
        "border": { "$type": "color", "$value": "#64c5b7" }
      },
      "success": {
        "bg": { "$type": "color", "$value": "#edf7f1" },
        "fg": { "$type": "color", "$value": "#1e6b43" },
        "border": { "$type": "color", "$value": "#a4d4b8" }
      },
      "warning": {
        "bg": { "$type": "color", "$value": "#fdf6ea" },
        "fg": { "$type": "color", "$value": "#8a5300" },
        "border": { "$type": "color", "$value": "#e2bf85" }
      },
      "critical": {
        "bg": { "$type": "color", "$value": "#fcedef" },
        "fg": { "$type": "color", "$value": "#9e1b2b" },
        "border": { "$type": "color", "$value": "#e2a2aa" }
      },
      "info": {
        "bg": { "$type": "color", "$value": "#eef4fa" },
        "fg": { "$type": "color", "$value": "#1f4e79" },
        "border": { "$type": "color", "$value": "#adc7df" }
      }
    }
  },
  "roles": {
    "page-surface": "tone.default.bg",
    "body-text": "tone.default.fg",
    "muted-surface": "tone.subdued.bg",
    "muted-text": "tone.subdued.fg",
    "border": "tone.default.border"
  },
  "typography": {
    "faces": [
      { "family": "Libre Caslon Text" },
      { "family": "Lato" }
    ]
  },
  "invariants": [
    { "kind": "ContrastFloor", "weight": 1.0, "role": "body-text", "minRatio": 7.0 }
  ]
}"""

[<Tests>]
let cliColourDesignerTests =
    testList
        "Fuaran.UI.Cli colour-designer subcommands"
        [ test "colour-designer compile --default-brief writes spec, resolved theme, manifest, and CSS" {
              withTempDir (fun dir ->
                  let outDir = Path.Combine(dir, "out")

                  let code, out =
                      Commands.dispatch [ "colour-designer"; "compile"; "--default-brief"; "--out"; outDir ]

                  Expect.equal code 0 (sprintf "expected exit 0, got: %s" out)
                  Expect.stringContains out "1220 colours" "prints resolved colour count"
                  Expect.isTrue (File.Exists(Path.Combine(outDir, "theme-spec.json"))) "wrote theme-spec.json"
                  Expect.isTrue (File.Exists(Path.Combine(outDir, "resolved-theme.json"))) "wrote resolved-theme.json"
                  Expect.isTrue (File.Exists(Path.Combine(outDir, "theme.manifest.json"))) "wrote theme.manifest.json"
                  Expect.isTrue (File.Exists(Path.Combine(outDir, "theme.css"))) "wrote theme.css"

                  let spec =
                      File.ReadAllText(Path.Combine(outDir, "theme-spec.json"))
                      |> ThemeSpecification.decode
                      |> unwrapOk "decode theme-spec.json"

                  Expect.equal spec.DesignLanguageId FuaranReference.Id "default grammar id"

                  let resolved =
                      File.ReadAllText(Path.Combine(outDir, "resolved-theme.json"))
                      |> ResolvedTheme.decode
                      |> unwrapOk "decode resolved-theme.json"

                  Expect.equal (ResolvedTheme.colourValueCount resolved) 1220 "1,220 concrete colour values"

                  let manifest =
                      File.ReadAllText(Path.Combine(outDir, "theme.manifest.json"))
                      |> Fuaran.UI.ThemeManifest.Decode.decode
                      |> unwrapOk "decode theme.manifest.json"

                  Expect.isNonEmpty manifest.Tokens "manifest contains tokens")
          }

          test "colour-designer compile --seed-manifest --grammar preserves locked anchors and dark Chrome" {
              withTempDir (fun dir ->
                  let grammarPath = Path.Combine(dir, "custom.design-language.json")
                  let seedPath = Path.Combine(dir, "house.theme.json")
                  let outDir = Path.Combine(dir, "seeded-out")

                  let customGrammar =
                      { DesignLanguageSpec.withInvertedLightChrome FuaranReference.spec with
                          Id = "custom-house-grammar"
                          Name = "Custom House Grammar" }

                  File.WriteAllText(grammarPath, DesignLanguageSpec.encode customGrammar)
                  File.WriteAllText(seedPath, sampleSeedManifestJson)

                  let code, out =
                      Commands.dispatch
                          [ "colour-designer"
                            "compile"
                            "--seed-manifest"
                            seedPath
                            "--grammar"
                            grammarPath
                            "--out"
                            outDir ]

                  Expect.equal code 0 (sprintf "compile seeded manifest failed: %s" out)

                  let resolved =
                      File.ReadAllText(Path.Combine(outDir, "resolved-theme.json"))
                      |> ResolvedTheme.decode
                      |> unwrapOk "decode seeded resolved-theme.json"

                  Expect.equal resolved.DesignLanguageId "custom-house-grammar" "uses custom grammar id"
                  Expect.equal resolved.Light.Canvas.Baselines.SurfaceBg "#ffffff" "preserves locked #ffffff paper"
                  Expect.equal resolved.Light.Canvas.Baselines.PrimaryInk "#000000" "preserves locked #000000 ink"
                  Expect.equal resolved.Light.Canvas.Tones.Brand.Fg "#007373" "preserves locked #007373 brand fg"

                  Expect.equal
                      resolved.Light.Canvas.Tones.Brand.SubtleBorder
                      "#64c5b7"
                      "preserves locked #64c5b7 border"

                  Expect.equal resolved.Light.Canvas.Tones.Subdued.SubtleBg "#eee8e0" "preserves locked #eee8e0 stone"
                  Expect.equal resolved.Light.Chrome.Polarity SurfacePolarity.DarkSurface "inverted light Chrome"
                  Expect.stringContains resolved.Scale.FontDisplay "Libre Caslon Text" "captured display face"
                  Expect.stringContains resolved.Scale.FontSans "Lato" "captured sans face")
          }

          test "colour-designer verify passes valid specs and fails contrast breaches" {
              withTempDir (fun dir ->
                  let outDir = Path.Combine(dir, "compiled")

                  let cCode, _ =
                      Commands.dispatch [ "colour-designer"; "compile"; "--default-brief"; "--out"; outDir ]

                  Expect.equal cCode 0 "compile baseline"
                  let specPath = Path.Combine(outDir, "theme-spec.json")

                  let vCode, vOut =
                      Commands.dispatch [ "colour-designer"; "verify"; "--spec"; specPath ]

                  Expect.equal vCode 0 (sprintf "verify should pass: %s" vOut)
                  Expect.stringContains vOut "PASSED" "prints PASSED"

                  // Patch primary-ink to low-contrast #d8d8d8 against #ffffff
                  let spec0 =
                      File.ReadAllText specPath |> ThemeSpecification.decode |> unwrapOk "decode spec"

                  let badSpec, _, _, _ =
                      Compiler.patchSpecification
                          FuaranReference.spec
                          spec0
                          [ SpecPatchOp.SetToken("light.canvas.surface.primary-ink", "color", "#d8d8d8", None) ]
                      |> unwrapOk "patch low-contrast primary ink"

                  let badSpecPath = Path.Combine(dir, "bad-spec.json")
                  File.WriteAllText(badSpecPath, ThemeSpecification.encode badSpec)

                  let fCode, fOut =
                      Commands.dispatch [ "colour-designer"; "verify"; "--spec"; badSpecPath ]

                  Expect.equal fCode 1 (sprintf "verify should exit 1 on contrast breach: %s" fOut)
                  Expect.stringContains fOut "FAILED" "prints FAILED"
                  Expect.stringContains fOut "SURFACE_PRIMARY_INK_CONTRAST" "names contrast breach")
          }

          test "colour-designer preview builds valid @dsCard bundle and analytical screen HTML" {
              withTempDir (fun dir ->
                  let seedPath = Path.Combine(dir, "house.theme.json")
                  let outDir = Path.Combine(dir, "preview-out")
                  File.WriteAllText(seedPath, sampleSeedManifestJson)

                  let code, out =
                      Commands.dispatch
                          [ "colour-designer"
                            "preview"
                            "--seed-manifest"
                            seedPath
                            "--locale"
                            "en-GB"
                            "--out"
                            outDir ]

                  Expect.equal code 0 (sprintf "preview failed: %s" out)
                  Expect.stringContains out "sha256:" "prints bundle content hash"
                  Expect.isTrue (File.Exists(Path.Combine(outDir, "manifest.json"))) "wrote bundle manifest.json"
                  Expect.isTrue (File.Exists(Path.Combine(outDir, "theme.tokens.json"))) "wrote theme.tokens.json"
                  Expect.isTrue (File.Exists(Path.Combine(outDir, "theme.css"))) "wrote theme.css"
                  Expect.isTrue (File.Exists(Path.Combine(outDir, "resolved-theme.json"))) "wrote resolved-theme.json"

                  let screenHtmlPath = Path.Combine(outDir, "screens", "analytical-preview.html")
                  Expect.isTrue (File.Exists screenHtmlPath) "wrote analytical-preview.html"
                  let screenHtml = File.ReadAllText screenHtmlPath
                  Expect.stringContains screenHtml "Quarterly Revenue" "analytical screen rendered metric"
                  Expect.stringContains screenHtml "--fuaran-tone-brand-fg" "embedded theme CSS"

                  let colorsCard =
                      File.ReadAllText(Path.Combine(outDir, "cards", "colors", "colors.html"))

                  Expect.stringContains colorsCard "<!-- @dsCard group=\"Colors\" -->" "valid @dsCard marker")
          }

          test "colour-designer refuses .dll --grammar, --language-pack, malformed JSON, and oversized JSON" {
              withTempDir (fun dir ->
                  let badJsonPath = Path.Combine(dir, "bad.design-language.json")
                  File.WriteAllText(badJsonPath, "{ not-valid-json")

                  let dllCode, dllOut =
                      Commands.dispatch
                          [ "colour-designer"
                            "compile"
                            "--default-brief"
                            "--grammar"
                            "Custom.DesignLanguage.dll"
                            "--out"
                            dir ]

                  Expect.equal dllCode 2 "refuse .dll grammar"
                  Expect.stringContains dllOut "data-only" "explains data-only boundary"

                  let lpCode, lpOut =
                      Commands.dispatch
                          [ "colour-designer"
                            "compile"
                            "--default-brief"
                            "--language-pack"
                            "Custom.dll"
                            "--out"
                            dir ]

                  Expect.equal lpCode 2 "refuse --language-pack"
                  Expect.stringContains lpOut "data-only" "explains data-only boundary"

                  let badCode, badOut =
                      Commands.dispatch
                          [ "colour-designer"
                            "compile"
                            "--default-brief"
                            "--grammar"
                            badJsonPath
                            "--out"
                            dir ]

                  Expect.equal badCode 2 "refuse malformed --grammar JSON"
                  Expect.stringContains badOut "malformed" "reports malformed JSON"

                  // Oversized grammar > MaxJsonDepth (256)
                  let deepJson = String.replicate 270 "{\"a\":" + "1" + String.replicate 270 "}"
                  let deepPath = Path.Combine(dir, "deep.design-language.json")
                  File.WriteAllText(deepPath, deepJson)

                  let deepCode, deepOut =
                      Commands.dispatch
                          [ "colour-designer"
                            "compile"
                            "--default-brief"
                            "--grammar"
                            deepPath
                            "--out"
                            dir ]

                  Expect.equal deepCode 2 "refuse over-depth --grammar JSON"
                  Expect.stringContains deepOut "LimitExceeded" "reports §21.1 depth limit")
          }

          test
              "colour-designer compile/verify/preview handle --preset, --recipe, --emit-brand-css, and adversarial refusals" {
              withTempDir (fun dir ->
                  let compileDir = Path.Combine(dir, "compiled-preset")

                  let compileCode, compileOut =
                      Commands.dispatch
                          [ "colour-designer"
                            "compile"
                            "--preset"
                            "mineral-and-copper"
                            "--emit-brand-css"
                            "--out"
                            compileDir ]

                  Expect.equal compileCode 0 ("preset compile succeeded: " + compileOut)

                  Expect.stringContains
                      compileOut
                      "grammar=scientific-modernism"
                      "auto-selects scientific-modernism grammar"

                  Expect.stringContains compileOut "0 error(s)" "preset compile reports zero errors"
                  Expect.stringContains compileOut "0 warning(s)" "preset compile reports zero warnings"

                  let brandCssPath = Path.Combine(compileDir, "fuaran-brand.css")
                  let recipeJsonPath = Path.Combine(compileDir, "design-recipe.json")
                  let fragPath = Path.Combine(compileDir, "studio-fragment.txt")
                  let manifestPath = Path.Combine(compileDir, "theme.manifest.json")

                  Expect.isTrue (File.Exists brandCssPath) "wrote fuaran-brand.css"
                  Expect.isTrue (File.Exists recipeJsonPath) "wrote design-recipe.json"
                  Expect.isTrue (File.Exists fragPath) "wrote studio-fragment.txt"
                  Expect.isTrue (File.Exists manifestPath) "wrote theme.manifest.json"

                  let manifestExtracted, _ =
                      DesignRecipe.tryExtractFromThemeManifestJson (File.ReadAllText manifestPath)
                      |> unwrapOk "extract manifest recipe"

                  Expect.equal
                      manifestExtracted
                      (Some ScientificModernism.mineralAndCopper)
                      "manifest embeds $extensions.fuaran.recipe"

                  let frag = (File.ReadAllText fragPath).Trim()

                  let streamCode, streamCss =
                      Commands.dispatch [ "colour-designer"; "compile"; "--recipe"; frag; "--emit-brand-css" ]

                  Expect.equal streamCode 0 "stream CSS from ?studio= fragment"

                  Expect.equal
                      (streamCss.TrimEnd())
                      ((File.ReadAllText brandCssPath).TrimEnd())
                      "streamed CSS matches fuaran-brand.css"

                  let verifyPresetCode, verifyPresetOut =
                      Commands.dispatch [ "colour-designer"; "verify"; "--preset"; "oxide-and-slate" ]

                  Expect.equal verifyPresetCode 0 ("verify --preset passed: " + verifyPresetOut)
                  Expect.stringContains verifyPresetOut "PASSED" "preset verify passes"

                  let verifyRecipeCode, verifyRecipeOut =
                      Commands.dispatch [ "colour-designer"; "verify"; "--recipe"; recipeJsonPath ]

                  Expect.equal verifyRecipeCode 0 ("verify --recipe passed: " + verifyRecipeOut)
                  Expect.stringContains verifyRecipeOut "PASSED" "recipe file verify passes"

                  let previewDir = Path.Combine(dir, "preview-ultramarine")

                  let prevCode, prevOut =
                      Commands.dispatch
                          [ "colour-designer"
                            "preview"
                            "--preset"
                            "ultramarine"
                            "--emit-brand-css"
                            "--out"
                            previewDir ]

                  Expect.equal prevCode 0 ("preview --preset succeeded: " + prevOut)

                  Expect.isTrue
                      (File.Exists(Path.Combine(previewDir, "fuaran-brand.css")))
                      "preview emitted fuaran-brand.css"

                  let prevManifestOpt, _ =
                      DesignRecipe.tryExtractFromThemeManifestJson (
                          File.ReadAllText(Path.Combine(previewDir, "theme.manifest.json"))
                      )
                      |> unwrapOk "extract preview manifest recipe"

                  Expect.equal prevManifestOpt (Some ScientificModernism.ultramarine) "preview manifest embeds recipe"

                  let hostilePath = Path.Combine(dir, "hostile.recipe.json")

                  let hostileRecipe =
                      { ScientificModernism.mineralAndCopper with
                          Overrides = Map.ofList [ "palette.brand.solidBg", "url(https://evil.example/leak.svg)" ] }

                  File.WriteAllText(hostilePath, DesignRecipe.encode hostileRecipe)

                  let hCode, hOut =
                      Commands.dispatch [ "colour-designer"; "verify"; "--recipe"; hostilePath ]

                  Expect.equal hCode 1 "refuse hostile CSS recipe with exit 1"
                  Expect.stringContains hOut "unsafe-stylesheet-value" "reports UnsafeStylesheetValue code"

                  let hugePath = Path.Combine(dir, "huge.recipe.json")
                  File.WriteAllText(hugePath, String.replicate 17000 "x")

                  let bigCode, bigOut =
                      Commands.dispatch [ "colour-designer"; "verify"; "--recipe"; hugePath ]

                  Expect.equal bigCode 1 "refuse >16 KB recipe file with exit 1"
                  Expect.stringContains bigOut "payload-too-large" "reports PayloadTooLarge code")
          } ]

[<Tests>]
let aiToolsTests =
    testList
        "Fuaran.UI.ColourDesigner.AiTools"
        [ test "definitions expose all six tools with JSON Schema parameters" {
              Expect.equal AiTools.definitions.Length 6 "six AI tools defined"

              for name in
                  [ "compile_chromatic_brief"
                    "patch_theme_spec"
                    "audit_theme_contrast_and_cvd"
                    "optimise_chart_palette"
                    "list_scientific_modernism_presets"
                    "compile_design_recipe" ] do
                  Expect.isSome (AiTools.tryFindTool name) (sprintf "tool %s is registered" name)

              let parsedDefs =
                  Json.parse AiTools.definitionsJson |> unwrapOk "parse definitionsJson"

              match parsedDefs with
              | JArr items -> Expect.equal items.Length 6 "definitionsJson serialises 6 tool schemas"
              | _ -> failtest "expected JSON array of tool definitions"
          }

          test "compile_chromatic_brief and patch_theme_spec round-trip deterministically and report DeltaE" {
              let compileArgs =
                  JObj
                      [ "brief", ChromaticBrief.toJson FuaranReference.defaultBrief
                        "includeCss", JBool true ]
                  |> Canonical.write Rendering.CrossHost

              let compileOutJson =
                  AiTools.dispatch "compile_chromatic_brief" compileArgs
                  |> unwrapOk "compile_chromatic_brief"

              let compileRoot = Json.parse compileOutJson |> unwrapOk "parse compile output"

              match compileRoot with
              | JObj fields ->
                  let specVal =
                      fields
                      |> List.pick (fun (k, v) -> if k = "themeSpecification" then Some v else None)

                  let patchArgs =
                      JObj
                          [ "spec", specVal
                            "patches",
                            JArr
                                [ JObj
                                      [ "op", JStr "setToken"
                                        "name", JStr "palette.paper.light"
                                        "type", JStr "color"
                                        "value", JStr "#faf6ef" ] ] ]
                      |> Canonical.write Rendering.CrossHost

                  let patchOutJson =
                      AiTools.dispatch "patch_theme_spec" patchArgs |> unwrapOk "patch_theme_spec"

                  let patchRoot = Json.parse patchOutJson |> unwrapOk "parse patch output"

                  match patchRoot with
                  | JObj pFields ->
                      let diffObj =
                          pFields |> List.pick (fun (k, v) -> if k = "diff" then Some v else None)

                      match diffObj with
                      | JObj dFields ->
                          let maxDe =
                              dFields
                              |> List.pick (fun (k, v) -> if k = "maxDeltaE" then JVal.asFloat v else None)

                          Expect.isTrue (maxDe > 0.5) "patch_theme_spec reports positive OKLab DeltaE"
                      | _ -> failtest "expected diff object"
                  | _ -> failtest "expected patch output object"
              | _ -> failtest "expected compile output object"
          }

          test "audit_theme_contrast_and_cvd flags Brand vs Critical collision and verifies clean themes" {
              let _, resolvedOk, _ =
                  Compiler.compileBrief FuaranReference.spec FuaranReference.defaultBrief
                  |> unwrapOk "compile default"

              let auditArgsOk =
                  JObj [ "resolvedTheme", ResolvedTheme.toJson resolvedOk ]
                  |> Canonical.write Rendering.CrossHost

              let auditOutOk =
                  AiTools.dispatch "audit_theme_contrast_and_cvd" auditArgsOk
                  |> unwrapOk "audit clean theme"

              let okRoot = Json.parse auditOutOk |> unwrapOk "parse audit output"

              match okRoot with
              | JObj fields ->
                  let passed =
                      fields |> List.tryPick (fun (k, v) -> if k = "passed" then Some v else None)

                  Expect.equal passed (Some(JBool true)) "default theme passes contrast & CVD audit"
              | _ -> failtest "expected audit object"

              // Force Brand Fg == Critical Fg to trigger Machado CVD separation failure
              let collidedSpec0, _, _ =
                  Compiler.compileBrief FuaranReference.spec FuaranReference.defaultBrief
                  |> unwrapOk "compile baseline"

              let collidedSpec, _, _, _ =
                  Compiler.patchSpecification
                      FuaranReference.spec
                      collidedSpec0
                      [ SpecPatchOp.SetToken("light.canvas.tone.brand.fg", "color", "#b91c1c", None) ]
                  |> unwrapOk "patch brand fg to critical"

              let auditArgsBad =
                  JObj [ "spec", ThemeSpecification.toJson collidedSpec ]
                  |> Canonical.write Rendering.CrossHost

              let auditOutBad =
                  AiTools.dispatch "audit_theme_contrast_and_cvd" auditArgsBad
                  |> unwrapOk "audit collided theme"

              Expect.stringContains auditOutBad "\"passed\":false" "collision fails audit"
              Expect.stringContains auditOutBad "\"brandInRedBurgundyZone\":true" "flags red/burgundy zone"
          }

          test "optimise_chart_palette runs 8! permutations and enforces §21.1 argument limits" {
              let argsJson =
                  JObj [ "series", JArr(Defaults.chartSeriesHex |> List.map JStr) ]
                  |> Canonical.write Rendering.CrossHost

              let outJson =
                  AiTools.dispatch "optimise_chart_palette" argsJson
                  |> unwrapOk "optimise_chart_palette"

              Expect.stringContains outJson "\"permutationsEvaluated\":40320" "evaluated all 8! = 40,320 permutations"
              Expect.stringContains outJson "\"optimisedSeries\":" "returns optimal permutation"

              // §21.1 tight byte limit refusal
              let tightLimits: JsonLimits =
                  { JsonCodec.defaultLimits with
                      MaxDocumentBytes = 64 }

              match AiTools.dispatchWithLimits tightLimits "optimise_chart_palette" argsJson with
              | Error msg -> Expect.stringContains msg "LimitExceeded" "enforces §21.1 MaxDocumentBytes"
              | Ok _ -> failtest "expected LimitExceeded refusal"

              match AiTools.dispatch "optimise_chart_palette" "{bad" with
              | Error msg -> Expect.stringContains msg "MalformedJson" "refuses malformed JSON"
              | Ok _ -> failtest "expected MalformedJson refusal"
          }

          test
              "list_scientific_modernism_presets and compile_design_recipe validate presets, fragments, and hostile refusals" {
              let listOutJson =
                  AiTools.dispatch "list_scientific_modernism_presets" "{}"
                  |> unwrapOk "list_scientific_modernism_presets"

              let listRoot = Json.parse listOutJson |> unwrapOk "parse preset list"

              match listRoot with
              | JObj fields ->
                  let presetsVal =
                      fields |> List.pick (fun (k, v) -> if k = "presets" then Some v else None)

                  let catalogueVal =
                      fields |> List.pick (fun (k, v) -> if k = "fontCatalogue" then Some v else None)

                  match presetsVal, catalogueVal with
                  | JArr pItems, JArr fItems ->
                      Expect.equal pItems.Length 6 "lists 6 ScientificModernism presets"
                      Expect.equal fItems.Length 6 "lists 6 curated OFL fonts"
                  | _ -> failtest "expected presets and fontCatalogue arrays"
              | _ -> failtest "expected list_scientific_modernism_presets JSON object"

              let compileArgs =
                  JObj
                      [ "presetId", JStr "deep-water-and-citron"
                        "includeCss", JBool true
                        "includeManifest", JBool true ]
                  |> Canonical.write Rendering.CrossHost

              let compiledOut =
                  AiTools.dispatch "compile_design_recipe" compileArgs
                  |> unwrapOk "compile_design_recipe preset"

              let compiledRoot = Json.parse compiledOut |> unwrapOk "parse compiled design recipe"

              match compiledRoot with
              | JObj cFields ->
                  let passed =
                      cFields |> List.tryPick (fun (k, v) -> if k = "passed" then Some v else None)

                  let fragStr =
                      cFields
                      |> List.pick (fun (k, v) ->
                          match k, v with
                          | "studioFragment", JStr s -> Some s
                          | _ -> None)

                  let manifestStr =
                      cFields
                      |> List.pick (fun (k, v) ->
                          match k, v with
                          | "themeManifestJson", JStr s -> Some s
                          | _ -> None)

                  Expect.equal passed (Some(JBool true)) "preset passes contrast & CVD checks"
                  Expect.stringStarts fragStr "?studio=v1.deep-water-and-citron." "returns studio fragment"

                  let extractedOpt, _ =
                      DesignRecipe.tryExtractFromThemeManifestJson manifestStr
                      |> unwrapOk "extract manifest from tool"

                  Expect.equal
                      extractedOpt
                      (Some ScientificModernism.deepWaterAndCitron)
                      "tool embeds recipe in manifest"

                  // Recompile via studioFragment
                  let fragArgs =
                      JObj [ "studioFragment", JStr fragStr ] |> Canonical.write Rendering.CrossHost

                  let fragOut =
                      AiTools.dispatch "compile_design_recipe" fragArgs
                      |> unwrapOk "compile_design_recipe studioFragment"

                  Expect.stringContains fragOut "\"passed\":true" "fragment compilation passes"
              | _ -> failtest "expected compile_design_recipe JSON object"

              // Refuse hostile recipe payload
              let badRecipeArgs =
                  JObj
                      [ "recipe",
                        DesignRecipe.toJson
                            { ScientificModernism.mineralAndCopper with
                                Overrides = Map.ofList [ "palette.brand.solidBg", "url(https://evil.example)" ] } ]
                  |> Canonical.write Rendering.CrossHost

              match AiTools.dispatch "compile_design_recipe" badRecipeArgs with
              | Error msg -> Expect.stringContains msg "unsafe-stylesheet-value" "tool refuses CSS injection"
              | Ok _ -> failtest "expected CSS injection refusal"
          } ]

[<Tests>]
let studioMvuTests =
    testList
        "Fuaran.UI.ColourDesigner.Studio MVU"
        [ test "Studio.initWithConfig, all tabs, controls, CVD modes, and custom specimens pass PreEmitValidate" {
              let extraPanel (_m: StudioModel) =
                  Fuaran.text "custom-extra-node" "Domain specimen readout"

              let staticPanel =
                  Fuaran.badge
                      "custom-static-badge"
                      { Defaults.badge with
                          Label = TextSource.Literal "Certified" }

              let customGrammar =
                  { StudioConfig.warmPaperContrastGrammar with
                      Id = "custom-enterprise-grammar"
                      Name = "Custom Enterprise Grammar" }

              let config: StudioConfig =
                  { StudioConfig.defaults with
                      Grammars = [ FuaranReference.spec; customGrammar ]
                      InitialGrammarId = Some FuaranReference.Id
                      ExtraSpecimens = [ "Dynamic domain specimen", extraPanel ]
                      StaticSpecimens = [ "Static specimen", staticPanel ] }

              let mutable model = Studio.initWithConfig config

              let assertTreeClean (label: string) (m: StudioModel) =
                  let tree = Studio.view m

                  match PreEmitValidate.validate tree with
                  | Ok() -> ()
                  | Error defects ->
                      let msg =
                          defects
                          |> List.map (fun d -> (PreEmitValidate.findingOf d).Message)
                          |> String.concat "; "

                      failtestf "PreEmitValidate failed on '%s': %s" label msg

              assertTreeClean "initial" model

              // Switch grammar, tune OKLCH hue/chroma/paper temperature/floor/density
              model <-
                  model
                  |> Studio.update (StudioMsg.SelectGrammar "custom-enterprise-grammar")
                  |> Studio.update (StudioMsg.SetIdentityHue 195.0)
                  |> Studio.update (StudioMsg.SetIdentityChroma 0.12)
                  |> Studio.update (StudioMsg.SetPaperTemperature 0.4)
                  |> Studio.update (StudioMsg.SetPreferredTextContrast 7.0)
                  |> Studio.update (StudioMsg.SetDensity DensityProfile.Compact)
                  |> Studio.update StudioMsg.OptimiseChartOrder

              Expect.equal model.SelectedGrammarId "custom-enterprise-grammar" "switched grammar"
              Expect.equal model.Brief.IdentityHue (Some 195.0) "updated hue"
              Expect.equal model.Brief.Density DensityProfile.Compact "updated density"
              Expect.isNone model.CompileError "compiled cleanly"

              // Sweep every tab, preview mode, surface, and CVD mode
              for tab in StudioTab.all do
                  model <- Studio.update (StudioMsg.SelectTab tab) model
                  assertTreeClean (sprintf "tab=%A" tab) model

              for mode in ThemeMode.all do
                  for surf in ConcreteSurface.all do
                      model <-
                          model
                          |> Studio.update (StudioMsg.SetPreviewMode mode)
                          |> Studio.update (StudioMsg.SetInspectedSurface surf)

                      assertTreeClean (sprintf "surface=%A.%A" mode surf) model

              for cvd in Cvd.allVisionModes do
                  model <- Studio.update (StudioMsg.SetCvdMode cvd) model
                  assertTreeClean (sprintf "cvd=%A" cvd) model

              // Data-only JSON import & malformed JSON refusal
              let badImport =
                  model
                  |> Studio.update (StudioMsg.UpdateGrammarImportText "{not-json")
                  |> Studio.update StudioMsg.ImportGrammarJson

              Expect.isTrue
                  (badImport.ImportStatus |> Option.exists (fun s -> s.Contains "refused"))
                  "malformed grammar JSON import sets refusal status"

              let validGrammarJson =
                  DesignLanguageSpec.encode StudioConfig.warmPaperContrastGrammar

              let goodImport =
                  model
                  |> Studio.update (StudioMsg.UpdateGrammarImportText validGrammarJson)
                  |> Studio.update StudioMsg.ImportGrammarJson

              Expect.equal
                  goodImport.SelectedGrammarId
                  StudioConfig.warmPaperContrastGrammar.Id
                  "imported grammar selected"

              assertTreeClean "after-import" goodImport
          }

          test
              "Studio defaults to ScientificModernism and handles preset switching, typography/spatial controls, and DesignRecipe/%studio= import" {
              let assertClean (label: string) (m: StudioModel) =
                  match PreEmitValidate.validate (Studio.view m) with
                  | Ok() -> ()
                  | Error defects ->
                      let msg =
                          defects
                          |> List.map (fun d -> (PreEmitValidate.findingOf d).Message)
                          |> String.concat "; "

                      failtestf "PreEmitValidate failed on '%s': %s" label msg

              let initial = Studio.init ()
              Expect.equal initial.SelectedGrammarId ScientificModernism.Id "defaults to ScientificModernism"
              Expect.equal initial.SelectedPresetId (Some "mineral-and-copper") "defaults to mineral-and-copper"

              Expect.stringStarts
                  initial.StudioUrlFragment
                  "?studio=v1.mineral-and-copper."
                  "builds curated ?studio= fragment"

              assertClean "default-scientific-modernism" initial

              let switched = initial |> Studio.update (StudioMsg.SelectPreset "carbon-and-citron")

              Expect.equal switched.SelectedPresetId (Some "carbon-and-citron") "switched to carbon-and-citron preset"
              Expect.stringStarts switched.StudioUrlFragment "?studio=v1.carbon-and-citron." "updated studio fragment"
              assertClean "switched-carbon-and-citron" switched

              let customised =
                  switched
                  |> Studio.update (StudioMsg.SetDisplayFamily "eb-garamond")
                  |> Studio.update (StudioMsg.SetInterfaceFamily "inter")
                  |> Studio.update (StudioMsg.SetMonoFamily "ibm-plex-mono")
                  |> Studio.update (StudioMsg.SetSeparationStrategy SeparationStrategy.Elevation)
                  |> Studio.update (StudioMsg.SetCornerRadiusPx 6.0)
                  |> Studio.update (StudioMsg.SetReadingMeasureRem 64.0)

              Expect.equal customised.SelectedPresetId None "manual edit detaches curated presetId"
              Expect.equal customised.Recipe.Typography.DisplayFamily "eb-garamond" "updated display family"

              Expect.equal
                  customised.Recipe.Spatial.Separation
                  SeparationStrategy.Elevation
                  "updated separation strategy"

              Expect.equal customised.Recipe.Spatial.CornerRadiusPx 6.0 "updated corner radius"

              Expect.stringStarts
                  customised.StudioUrlFragment
                  "?studio=v1.mineral-and-copper."
                  "customised recipe encodes compact delta with cleared presetId"

              Expect.stringContains customised.StudioUrlFragment "ey" "carries base64url delta payload"
              assertClean "customised-studio" customised

              // Round-trip ?studio= fragment import into fresh model
              let reimported =
                  initial
                  |> Studio.update (StudioMsg.UpdateStudioFragmentImportText customised.StudioUrlFragment)
                  |> Studio.update StudioMsg.ImportStudioFragment

              Expect.equal reimported.Recipe customised.Recipe "studio fragment import reconstructs custom recipe"
              assertClean "reimported-fragment" reimported

              // Invalid/hostile recipe import sets refusal status cleanly without clobbering last good ResolvedTheme
              let hostileJson =
                  DesignRecipe.encode
                      { ScientificModernism.mineralAndCopper with
                          Typography =
                              { ScientificModernism.mineralAndCopper.Typography with
                                  DisplayFamily = "Comic Sans MS" } }

              let refused =
                  reimported
                  |> Studio.update (StudioMsg.UpdateRecipeImportText hostileJson)
                  |> Studio.update StudioMsg.ImportRecipeJson

              Expect.isTrue
                  (refused.ImportStatus |> Option.exists (fun s -> s.Contains "refused"))
                  "hostile recipe import sets refusal status"

              Expect.equal refused.Resolved reimported.Resolved "refused import retains prior valid ResolvedTheme"
              assertClean "after-refused-recipe-import" refused
          } ]
