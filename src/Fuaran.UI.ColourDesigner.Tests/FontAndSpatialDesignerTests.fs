module Fuaran.UI.ColourDesigner.Tests.FontAndSpatialDesignerTests

open System
open System.Text.RegularExpressions
open Expecto
open Fuaran.UI.ColourDesigner

let private unwrapOk label res =
    match res with
    | Ok x -> x
    | Error e -> failtestf "%s failed unexpectedly: %A" label e

[<Tests>]
let fontAndSpatialDesignerTests =
    testList
        "FontDesigner and SpatialDesigner"
        [ test "Curated 6-family OFL catalogue has valid OpenType metrics, allowlist, and fallback declarations" {
              Expect.equal FontCatalogue.all.Length 6 "Exactly 6 curated OFL families exist"

              let expectedIds =
                  [ "ibm-plex-sans"
                    "ibm-plex-mono"
                    "source-serif-4"
                    "inter"
                    "space-grotesk"
                    "eb-garamond" ]

              Expect.equal FontCatalogue.allIds expectedIds "Canonical 6 OFL family IDs match specification"

              for m in FontCatalogue.all do
                  Expect.stringStarts m.Licence "OFL" (sprintf "%s carries OFL licence" m.FamilyId)

                  Expect.isTrue
                      (m.XHeightRatio >= 0.35 && m.XHeightRatio <= 0.65)
                      (sprintf "%s x-height valid" m.FamilyId)

                  Expect.isTrue (m.CapHeightRatio > m.XHeightRatio) (sprintf "%s capHeight > xHeight" m.FamilyId)
                  Expect.isTrue (FontCatalogue.isApprovedFamily m.FamilyId) (sprintf "%s is allowlisted" m.FamilyId)

                  Expect.isTrue
                      (FontCatalogue.isApprovedFamily m.DisplayName)
                      (sprintf "%s display name allowlisted" m.FamilyId)

                  Expect.isTrue
                      (FontCatalogue.isApprovedFamily m.CssStack)
                      (sprintf "%s CSS stack head allowlisted" m.FamilyId)

                  let decls = FontCatalogue.fallbackDescriptorDeclarations m |> Map.ofList
                  Expect.isTrue (Map.containsKey "size-adjust" decls) "fallback size-adjust emitted"
                  Expect.isTrue (Map.containsKey "ascent-override" decls) "fallback ascent-override emitted"
                  Expect.isTrue (Map.containsKey "descent-override" decls) "fallback descent-override emitted"
                  Expect.isTrue (Map.containsKey "line-gap-override" decls) "fallback line-gap-override emitted"

              Expect.isFalse
                  (FontCatalogue.isApprovedFamily "'Evil Remote Font', sans-serif")
                  "Unapproved external font family rejected by curated allowlist"
          }

          test "x-height normalisation compensates optical size against IBM Plex Sans (0.528)" {
              let plex = FontCatalogue.ibmPlexSans
              let inter = FontCatalogue.inter
              let garamond = FontCatalogue.ebGaramond

              Expect.floatClose
                  Accuracy.veryHigh
                  (FontDesigner.xHeightNormalisationFactor plex)
                  1.0
                  "IBM Plex Sans normalises cleanly at factor 1.0"

              Expect.isLessThan
                  (FontDesigner.xHeightNormalisationFactor inter)
                  1.0
                  "Tall x-height Inter scales down slightly relative to IBM Plex Sans"

              Expect.isGreaterThan
                  (FontDesigner.xHeightNormalisationFactor garamond)
                  1.15
                  "Low x-height EB Garamond scales up smoothly to match perceived body size"

              let bodyGaramond =
                  FontDesigner.deriveRoleSizeRem 15.0 1.25 garamond TypographyRole.Body

              let bodyInter = FontDesigner.deriveRoleSizeRem 15.0 1.25 inter TypographyRole.Body

              Expect.isGreaterThan
                  bodyGaramond
                  bodyInter
                  "EB Garamond Body rem > Inter Body rem at identical BaseSizePx"
          }

          test "12 semantic typography roles maintain Eyebrow >= 0.75rem floor and tabular-nums on Data and Code" {
              let typoBrief =
                  { TypographyBrief.empty with
                      DisplayFontFamily = Some "eb-garamond"
                      ReadingFontFamily = Some "source-serif-4"
                      SansFontFamily = Some "ibm-plex-sans"
                      MonoFontFamily = Some "ibm-plex-mono"
                      BaseSizePx = Some 13.0
                      ScaleRatio = Some 1.333 }

              let resolved =
                  FontDesigner.derive FuaranReference.spec.Typography typoBrief DensityProfile.Compact 1.0

              Expect.equal resolved.Roles.Length 12 "All 12 semantic typography roles resolved"

              for r in resolved.Roles do
                  Expect.isGreaterThanOrEqual
                      r.FontSizeRem
                      0.75
                      (sprintf "Role %A obeys >= 0.75rem floor even at 13px compact scale" r.Role)

              let eyebrow = FontDesigner.roleStyle TypographyRole.Eyebrow resolved
              Expect.isGreaterThanOrEqual eyebrow.FontSizeRem 0.75 "Eyebrow >= 0.75rem legibility floor"

              let dataStyle = FontDesigner.roleStyle TypographyRole.Data resolved
              let codeStyle = FontDesigner.roleStyle TypographyRole.Code resolved
              let bodyStyle = FontDesigner.roleStyle TypographyRole.Body resolved

              Expect.equal dataStyle.FontVariantNumeric (Some "tabular-nums") "Data role carries tabular-nums"
              Expect.equal codeStyle.FontVariantNumeric (Some "tabular-nums") "Code role carries tabular-nums"
              Expect.isTrue (dataStyle.FontFeatureSettings = Some "\"tnum\" 1") "Data role sets tnum feature"
              Expect.isNone bodyStyle.FontVariantNumeric "Prose Body does not force tabular-nums"

              let display = FontDesigner.roleStyle TypographyRole.Display resolved
              Expect.isGreaterThan display.FontSizeRem bodyStyle.FontSizeRem "Display exceeds Body size"
          }

          test "Metric-coupled control heights scale smoothly across base font sizes 13px..19px and densities" {
              let deriveAt px density =
                  FontDesigner.derive
                      FuaranReference.spec.Typography
                      { TypographyBrief.empty with
                          SansFontFamily = Some "inter"
                          BaseSizePx = Some px }
                      density
                      1.0

              let smallCompact = deriveAt 13.0 DensityProfile.Compact
              let midStandard = deriveAt 15.0 DensityProfile.Standard
              let largeSpacious = deriveAt 19.0 DensityProfile.Spacious

              Expect.isLessThan smallCompact.ControlHeight.SmRem smallCompact.ControlHeight.MdRem "Sm < Md"
              Expect.isLessThan smallCompact.ControlHeight.MdRem smallCompact.ControlHeight.LgRem "Md < Lg"

              Expect.isGreaterThan
                  largeSpacious.ControlHeight.MdRem
                  midStandard.ControlHeight.MdRem
                  "19px Spacious > 15px Standard"

              Expect.isGreaterThan
                  midStandard.ControlHeight.MdRem
                  smallCompact.ControlHeight.MdRem
                  "15px Standard > 13px Compact"

              let cssVars = FontDesigner.controlHeightCssVariables midStandard |> Map.ofList
              Expect.equal cssVars.Count 3 "ControlHeight emits exact 3 --fuaran-control-height-* vars"
              Expect.isTrue (Map.containsKey "--fuaran-control-height-sm" cssVars) "sm var present"
              Expect.isTrue (Map.containsKey "--fuaran-control-height-md" cssVars) "md var present"
              Expect.isTrue (Map.containsKey "--fuaran-control-height-lg" cssVars) "lg var present"
          }

          test "SpatialDesigner derives all 5 separation strategies, composable mixes, radius clamping, and Auto tables" {
              let flatRad = SpatialDesigner.deriveRadius -5.0
              Expect.equal flatRad.Sm "0px" "Negative radius clamps cleanly to 0px"
              Expect.equal flatRad.Full "9999px" "Full pill radius preserved"

              let bigRad = SpatialDesigner.deriveRadius 99.0
              Expect.equal bigRad.Md "16px" "CornerRadiusPx clamps upper bound at 16px"

              // Check all 5 separation strategies emit distinct live --fuaran-section-auto-* profiles
              let evalStrategy prim mix =
                  let b =
                      { SpatialBrief.empty with
                          Separation = Some prim
                          SecondarySeparationMix = mix
                          ReadingMeasureRem = Some 100.0 }

                  SpatialDesigner.derive
                      FuaranReference.spec.Geometry
                      DensityProfile.Standard
                      b
                      "#f5f7f8"
                      "#191e24"
                      FuaranReference.spec.BoxSurfaceRules
                      FuaranReference.spec.AppearanceRules

              let sWhite = evalStrategy SeparationStrategy.Whitespace None
              let sRules = evalStrategy SeparationStrategy.Rules None
              let sTonal = evalStrategy SeparationStrategy.TonalSurfaces None
              let sBorder = evalStrategy SeparationStrategy.Borders None
              let sElev = evalStrategy SeparationStrategy.Elevation None

              let sElevRules =
                  evalStrategy SeparationStrategy.Elevation (Some SeparationStrategy.Rules)

              Expect.equal sWhite.Measure "68rem" "ReadingMeasureRem clamps at upper 68rem"
              Expect.equal sWhite.LightSectionAuto.SectionAutoBg "transparent" "Whitespace bg is transparent"
              Expect.equal sWhite.LightSectionAuto.SectionAutoBorderWidth "0px" "Whitespace border width is 0px"

              Expect.equal
                  sRules.LightSectionAuto.SectionAutoRuleTop
                  "1px solid var(--fuaran-surface-rule)"
                  "Rules emits hairline rule-top"

              Expect.equal
                  sTonal.LightSectionAuto.SectionAutoBg
                  "#f5f7f8"
                  "TonalSurfaces fills section-auto-bg with Light.Region"

              Expect.equal
                  sTonal.DarkSectionAuto.SectionAutoBg
                  "#191e24"
                  "TonalSurfaces fills Dark section-auto-bg with Dark.Region"

              Expect.equal
                  sBorder.LightSectionAuto.SectionAutoBorderWidth
                  "var(--fuaran-border-width)"
                  "Borders sets auto border width"

              Expect.isTrue
                  (sElev.LightSectionAuto.SectionAutoShadow.Contains "var(--fuaran-shadow-sm")
                  "Elevation sets section-auto-shadow"

              Expect.isTrue
                  (sElevRules.LightSectionAuto.SectionAutoShadow.Contains "var(--fuaran-shadow-sm"
                   && sElevRules.LightSectionAuto.SectionAutoRuleTop.Contains "solid var(--fuaran-surface-rule)")
                  "SecondarySeparationMix composes Elevation shadow with Rules hairline rule"

              let sectionBoxRule (sp: ResolvedSpatial) =
                  sp.BoxSurfaceRules
                  |> List.find (fun r -> r.BoxRole = DesignerBoxRole.Section)
                  |> _.Surface

              Expect.equal (sectionBoxRule sWhite) ConcreteSurface.Canvas "Whitespace lowers Section to Canvas"
              Expect.equal (sectionBoxRule sTonal) ConcreteSurface.Region "TonalSurfaces lowers Section to Region"

              let spatialVars = SpatialDesigner.spatialCssVariables ThemeMode.Light sElevRules
              Expect.equal spatialVars.Length 10 "SpatialDesigner emits 10 spatial + separation CSS variables"
          }

          test "End-to-end compile with curated OFL fonts + Rules/Whitespace emits safe 191-variable stylesheet" {
              let brief =
                  { FuaranReference.defaultBrief with
                      IdentityHue = Some 212.0
                      AccentHue = Some 38.0
                      Typography =
                          { TypographyBrief.empty with
                              DisplayFontFamily = Some "eb-garamond"
                              ReadingFontFamily = Some "source-serif-4"
                              SansFontFamily = Some "inter"
                              MonoFontFamily = Some "ibm-plex-mono"
                              BaseSizePx = Some 16.0
                              ScaleRatio = Some 1.25 }
                      Spatial =
                          { SpatialBrief.empty with
                              Separation = Some SeparationStrategy.Rules
                              CornerRadiusPx = Some 2.0
                              ReadingMeasureRem = Some 60.0 } }

              let spec, resolved, diags =
                  Compiler.compileBrief FuaranReference.spec brief
                  |> unwrapOk "compile curated OFL brief"

              let errors = diags |> List.filter (fun d -> d.Severity = DiagnosticSeverity.Error)
              Expect.isEmpty errors (sprintf "Zero errors expected, got %A" errors)

              Expect.stringContains
                  resolved.Scale.FontDisplay
                  "EB Garamond"
                  "Display stack resolves curated EB Garamond"

              Expect.stringContains
                  resolved.Typography.ReadingStack
                  "Source Serif 4"
                  "Reading stack resolves Source Serif 4"

              Expect.stringContains resolved.Scale.FontMono "IBM Plex Mono" "Mono stack resolves IBM Plex Mono"
              Expect.equal resolved.Spatial.Measure "60rem" "Measure reflected on ResolvedSpatial"
              Expect.equal resolved.Scale.Radius.Md "2px" "CornerRadius reflected on ResolvedTheme.Scale"

              let rootVars = Compiler.rootCssVariables resolved |> unwrapOk "191 root vars"
              Expect.equal rootVars.Length 191 "Root CSS variable list has exact length 191"

              let css = Compiler.tryEmitCss resolved |> unwrapOk "tryEmitCss"
              Expect.stringContains css "--fuaran-code-keyword:" "CSS contains CodeSyntax variables"
              Expect.stringContains css "--fuaran-accent-solid-bg:" "CSS contains Accent variables"
              Expect.stringContains css "--fuaran-control-height-md:" "CSS contains ControlHeight variables"
              Expect.stringContains css "--fuaran-measure:" "CSS contains Measure variables"
              Expect.stringContains css "--fuaran-section-auto-rule-top:" "CSS contains SectionAuto variables"

              let specRound: ThemeSpecification =
                  spec
                  |> ThemeSpecification.encode
                  |> ThemeSpecification.decode
                  |> unwrapOk "ThemeSpecification roundtrip"

              Expect.equal specRound.Typography brief.Typography "ThemeSpecification preserves TypographyBrief"
              Expect.equal specRound.Spatial brief.Spatial "ThemeSpecification preserves SpatialBrief"
          }

          test
              "Studio.viewWithIdPrefix: two copies with different prefixes share no id, and no prefix renders view's ids" {
              // Phase 3220. The ids are read off the wire encoding, node and form field alike.
              let idsOf (node: Fuaran.UI.Types.Node<StudioMsg>) =
                  Regex.Matches(Fuaran.UI.Generated.encodeNode node, "\"id\":\"([^\"]*)\"")
                  |> Seq.map (fun m -> m.Groups[1].Value)
                  |> List.ofSeq

              let model = Studio.init ()
              let plain = idsOf (Studio.view model)

              Expect.isGreaterThan plain.Length 50 "the workbench carries its ids"
              Expect.contains plain "studio-root" "the root keeps its id"
              Expect.contains plain "studio-spec-json-input" "a form field keeps its id"

              Expect.isTrue
                  (plain |> List.forall (fun id -> id.StartsWith "studio-"))
                  "every unprefixed id is a studio id"

              Expect.equal
                  (idsOf (Studio.viewWithIdPrefix "" model))
                  plain
                  "an empty prefix renders exactly the ids view renders"

              Expect.equal
                  (idsOf (Studio.viewWithIdPrefix "left-" model))
                  (plain |> List.map (fun id -> "left-" + id))
                  "a prefix goes in front of every id and changes nothing else"

              let page (a: Fuaran.UI.Types.Node<StudioMsg>) (b: Fuaran.UI.Types.Node<StudioMsg>) =
                  Fuaran.UI.Fuaran.box
                      "page"
                      { Fuaran.UI.Defaults.box with
                          Children = [ a; b ] }

              let shared =
                  Set.intersect
                      (Set.ofList (idsOf (Studio.viewWithIdPrefix "left-" model)))
                      (Set.ofList (idsOf (Studio.viewWithIdPrefix "right-" model)))

              Expect.isEmpty shared "two prefixed copies share no id"

              let duplicateIds (tree: Fuaran.UI.Types.Node<StudioMsg>) =
                  match Fuaran.UI.PreEmitValidate.validate tree with
                  | Ok() -> []
                  | Error defects ->
                      defects
                      |> List.choose (function
                          | Fuaran.UI.PreEmitValidate.PreEmitDefect.DuplicateNodeId(id, _) -> Some id
                          | _ -> None)

              Expect.isEmpty
                  (duplicateIds (page (Studio.viewWithIdPrefix "left-" model) (Studio.viewWithIdPrefix "right-" model)))
                  "the validator finds no duplicate id on a page holding both"

              Expect.isNonEmpty
                  (duplicateIds (page (Studio.view model) (Studio.view model)))
                  "two unprefixed copies do share ids: the check can fail"
          } ]
