namespace Fuaran.UI.ColourDesigner

#nowarn "3261"

open Fuaran.Core
open Fuaran.UI
open Fuaran.UI.Types

/// Typed AI tool definition pairing a canonical tool name and description with a JSON Schema parameter descriptor.
type AiToolDefinition =
    { Name: string
      Description: string
      ParametersSchema: JVal }

/// Pure Fable-portable JSON tool definitions and deterministic dispatchers over
/// `DesignLanguageSpec`, `ChromaticBrief`, `ThemeSpecification`, `ResolvedTheme`, and `AnalyticalPalettes`.
module AiTools =

    open JsonCodec

    let private sObj (props: (string * JVal) list) (required: string list) : JVal =
        JObj
            [ "additionalProperties", JBool false
              "properties", JObj props
              "required", JArr(required |> List.map JStr)
              "type", JStr "object" ]

    let private sStr (desc: string) : JVal =
        JObj [ "description", JStr desc; "type", JStr "string" ]

    let private sBool (desc: string) : JVal =
        JObj [ "description", JStr desc; "type", JStr "boolean" ]

    let private sNum (desc: string) : JVal =
        JObj [ "description", JStr desc; "type", JStr "number" ]

    let private sObjOrStr (desc: string) : JVal =
        JObj
            [ "description", JStr desc
              "oneOf", JArr [ JObj [ "type", JStr "object" ]; JObj [ "type", JStr "string" ] ] ]

    /// Canonical JSON Schema definitions for all six `Fuaran.UI.ColourDesigner` AI tools.
    let definitions: AiToolDefinition list =
        [ { Name = "compile_chromatic_brief"
            Description =
              "Compile a ChromaticBrief against a pure-data DesignLanguageSpec grammar (defaulting to FuaranReference) into a ThemeSpecification, 1,220-value ResolvedTheme summary, compiler diagnostics, and verification report."
            ParametersSchema =
              sObj
                  [ "brief", sObjOrStr "ChromaticBrief JSON object or canonical JSON string."
                    "grammar",
                    sObjOrStr "Optional DesignLanguageSpec JSON object or JSON string (defaults to FuaranReference)."
                    "includeCss", sBool "When true, include emitted :root and sparse .fuaran-surface-* CSS."
                    "includeResolvedTheme", sBool "When true, include the full 1,220-value ResolvedTheme JSON." ]
                  [ "brief" ] }
          { Name = "patch_theme_spec"
            Description =
              "Apply targeted token, override, auto-surface, or designer-invariant patches to a ThemeSpecification and return the updated ThemeSpecification, SemanticDiffSummary with OKLab DeltaE * 100, and verification report."
            ParametersSchema =
              sObj
                  [ "grammar",
                    sObjOrStr "Optional DesignLanguageSpec JSON object or JSON string (defaults to FuaranReference)."
                    "patches",
                    JObj
                        [ "description",
                          JStr
                              "Array of patch objects with 'op' in {setToken, removeToken, setComponentOverride, clearComponentOverrides, setAutoBoxSurface, setDesignerInvariant}."
                          "items",
                          JObj
                              [ "properties",
                                JObj
                                    [ "appearance", sStr "Optional ConcreteAppearance."
                                      "borderHex", sStr "Optional override #rrggbb border hex."
                                      "boxRole", sStr "DesignerBoxRole for setAutoBoxSurface."
                                      "description", sStr "Optional token description."
                                      "fillHex", sStr "Optional override #rrggbb fill hex."
                                      "iconInkHex", sStr "Optional override #rrggbb icon ink hex."
                                      "inkHex", sStr "Optional override #rrggbb ink hex."
                                      "invariant", JObj [ "type", JStr "object" ]
                                      "mode", sStr "Optional ThemeMode (Light or Dark)."
                                      "name", sStr "Token name for setToken / removeToken."
                                      "nodeKind", sStr "NodeKind for component override operations."
                                      "op",
                                      JObj
                                          [ "enum",
                                            JArr
                                                [ JStr "setToken"
                                                  JStr "removeToken"
                                                  JStr "setComponentOverride"
                                                  JStr "clearComponentOverrides"
                                                  JStr "setAutoBoxSurface"
                                                  JStr "setDesignerInvariant" ]
                                            "type", JStr "string" ]
                                      "surface", sStr "Optional ConcreteSurface."
                                      "tone", sStr "Optional ToneVariant."
                                      "type", sStr "Optional DTCG token type (default 'color')."
                                      "value", sStr "Token value or {token.path} alias." ]
                                "required", JArr [ JStr "op" ]
                                "type", JStr "object" ]
                          "type", JStr "array" ]
                    "spec", sObjOrStr "ThemeSpecification JSON object or canonical JSON string." ]
                  [ "spec"; "patches" ] }
          { Name = "audit_theme_contrast_and_cvd"
            Description =
              "Audit a ResolvedTheme or ThemeSpecification for WCAG contrast across all 10 surface contexts, Machado (2009) CVD Brand-vs-Critical perceptual separation, and analytical ChartPalette / ramp checks."
            ParametersSchema =
              sObj
                  [ "brandCriticalMinDeltaE",
                    sNum "Optional OKLab DeltaE * 100 floor between Brand and Critical ink (default 18.0)."
                    "grammar",
                    sObjOrStr "Optional DesignLanguageSpec JSON object or JSON string (used when resolving 'spec')."
                    "resolvedTheme", sObjOrStr "ResolvedTheme JSON object or canonical JSON string."
                    "spec",
                    sObjOrStr
                        "ThemeSpecification JSON object or canonical JSON string (used if resolvedTheme is omitted)." ]
                  [] }
          { Name = "optimise_chart_palette"
            Description =
              "Run the exhaustive k! (up to 8! = 40,320) series-order permutation optimiser over OKLab normal and Machado CVD distance matrices, returning the optimal ordering, before/after DeltaE * 100 metrics, and ChartPalette findings."
            ParametersSchema =
              sObj
                  [ "allPairsFloor", sNum "Optional all-pairs OKLab DeltaE * 100 diagnostic floor (default 10.0)."
                    "mode",
                    JObj
                        [ "description",
                          JStr
                              "Vision modes for optimisation: protan-deutan (default), all-cvd, protanopia, deuteranopia, or tritanopia."
                          "enum",
                          JArr
                              [ JStr "protan-deutan"
                                JStr "all-cvd"
                                JStr "protanopia"
                                JStr "deuteranopia"
                                JStr "tritanopia" ]
                          "type", JStr "string" ]
                    "series",
                    JObj
                        [ "description", JStr "Array of 1 to 8 #rrggbb hex series colours."
                          "items", JObj [ "type", JStr "string" ]
                          "maxItems", JInt AnalyticalPalettes.MaxCategoricalSeries
                          "minItems", JInt 1
                          "type", JStr "array" ] ]
                  [ "series" ] }
          { Name = "list_scientific_modernism_presets"
            Description =
              "List the ScientificModernism design language specification, all 6 curated solver-certified DesignRecipe presets (with shareable ?studio= delta fragments and resolved colour/font summaries), and the 6 approved OFL FontCatalogue families."
            ParametersSchema = sObj [] [] }
          { Name = "compile_design_recipe"
            Description =
              "Compile and verify a DesignRecipe v1 JSON document, shareable ?studio=v1.<preset>.<delta> fragment, or curated ScientificModernism presetId under WIRE_FORMAT §21.1 limits, optionally emitting canonical light+dark CSS and DTCG ThemeManifest with $extensions.fuaran.recipe."
            ParametersSchema =
              sObj
                  [ "grammar",
                    sObjOrStr
                        "Optional DesignLanguageSpec JSON object, JSON string, or built-in id ('scientific-modernism' | 'fuaran-reference')."
                    "includeCss", sBool "When true, include the canonical light+dark brand CSS stylesheet."
                    "includeManifest",
                    sBool "When true, include DTCG ThemeManifest JSON with $extensions.fuaran.recipe."
                    "includeResolvedTheme", sBool "When true, include the full ResolvedTheme JSON."
                    "presetId", sStr "Optional curated preset slug (e.g. 'mineral-and-copper', 'oxide-and-slate')."
                    "recipe", sObjOrStr "Optional DesignRecipe v1 JSON object or canonical JSON string."
                    "studioFragment", sStr "Optional shareable ?studio=v1.<preset>.<delta> URL fragment or token." ]
                  [] } ]

    /// Look up a tool definition by name.
    let tryFindTool (name: string) : AiToolDefinition option =
        if isNull name then
            None
        else
            let trimmed = name.Trim()
            definitions |> List.tryFind (fun d -> d.Name = trimmed)

    /// Encode an `AiToolDefinition` to a canonical `JVal` descriptor.
    let definitionToJson (def: AiToolDefinition) : JVal =
        JObj
            [ "description", JStr def.Description
              "name", JStr def.Name
              "parameters", def.ParametersSchema ]

    /// Canonical `JVal` array of all `Fuaran.UI.ColourDesigner` AI tool definitions.
    let definitionsJVal: JVal = JArr(definitions |> List.map definitionToJson)

    /// Canonical JSON string of all `Fuaran.UI.ColourDesigner` AI tool definitions.
    let definitionsJson: string = writeCanonical definitionsJVal

    let private severityStr (s: DiagnosticSeverity) : string =
        match s with
        | DiagnosticSeverity.Info -> "info"
        | DiagnosticSeverity.Warning -> "warning"
        | DiagnosticSeverity.Error -> "error"

    let private encodeDiagnostic (d: CompileDiagnostic) : JVal =
        JObj
            [ "code", JStr d.Code
              "message", JStr d.Message
              "severity", JStr(severityStr d.Severity)
              "subject", JStr d.Subject ]

    let private encodeVerificationReport (diags: CompileDiagnostic list) : JVal =
        let errCount =
            diags
            |> List.filter (fun d -> d.Severity = DiagnosticSeverity.Error)
            |> List.length

        let warnCount =
            diags
            |> List.filter (fun d -> d.Severity = DiagnosticSeverity.Warning)
            |> List.length

        let infoCount =
            diags
            |> List.filter (fun d -> d.Severity = DiagnosticSeverity.Info)
            |> List.length

        JObj
            [ "errorCount", JInt errCount
              "findings", JArr(diags |> List.map encodeDiagnostic)
              "infoCount", JInt infoCount
              "passed", JBool(errCount = 0)
              "warningCount", JInt warnCount ]

    let private encodeResolvedSummary (theme: ResolvedTheme) : JVal =
        let lc = theme.Light.Canvas
        let dc = theme.Dark.Canvas
        let lch = theme.Light.Chrome

        JObj
            [ "chartSeriesHex", JArr(theme.Scale.ChartSeriesHex |> List.map JStr)
              "colourValueCount", JInt(ResolvedTheme.colourValueCount theme)
              "cssVariableCount", JInt ResolvedTheme.TotalCssVariableCount
              "darkCanvas",
              JObj
                  [ "brandFg", JStr dc.Tones.Brand.Fg
                    "brandOnSolid", JStr dc.Tones.Brand.OnSolid
                    "brandSolidBg", JStr dc.Tones.Brand.SolidBg
                    "focusRingColor", JStr dc.Baselines.FocusRingColor
                    "primaryInk", JStr dc.Baselines.PrimaryInk
                    "surfaceBg", JStr dc.Baselines.SurfaceBg ]
              "designLanguageId", JStr theme.DesignLanguageId
              "designLanguageVersion", JStr theme.DesignLanguageVersion
              "lightCanvas",
              JObj
                  [ "brandFg", JStr lc.Tones.Brand.Fg
                    "brandOnSolid", JStr lc.Tones.Brand.OnSolid
                    "brandSolidBg", JStr lc.Tones.Brand.SolidBg
                    "criticalFg", JStr lc.Tones.Critical.Fg
                    "criticalOnSolid", JStr lc.Tones.Critical.OnSolid
                    "focusRingColor", JStr lc.Baselines.FocusRingColor
                    "mutedInk", JStr lc.Baselines.MutedInk
                    "primaryInk", JStr lc.Baselines.PrimaryInk
                    "secondaryInk", JStr lc.Baselines.SecondaryInk
                    "surfaceBg", JStr lc.Baselines.SurfaceBg ]
              "lightChrome",
              JObj
                  [ "polarity", JStr(SurfacePolarity.toString lch.Polarity)
                    "primaryInk", JStr lch.Baselines.PrimaryInk
                    "selectionBg", JStr lch.Baselines.SelectionBg
                    "selectionIndicator", JStr lch.Baselines.SelectionIndicator
                    "surfaceBg", JStr lch.Baselines.SurfaceBg ]
              "scaleTokenCount", JInt(ResolvedTheme.scaleTokenCount theme) ]

    let private encodeSeparation (sep: PerceptualSeparationResult) : JVal =
        JObj(
            [ Some("brandInRedBurgundyZone", JBool sep.BrandInRedBurgundyZone)
              sep.Diagnostic |> Option.map (fun d -> "diagnostic", JStr d)
              Some("minRequiredDeltaE", JFloat sep.MinRequiredDeltaE)
              Some("normalDeltaE", JFloat sep.NormalDeltaE)
              Some("passed", JBool sep.Passed)
              Some("requiresNonColourRedundancy", JBool sep.RequiresNonColourRedundancy)
              Some("worstDeltaE", JFloat sep.WorstDeltaE)
              Some("worstVisionMode", JStr(Cvd.modeName sep.WorstVisionMode)) ]
            |> List.choose id
        )

    let private decodeEmbedded
        (limits: JsonLimits)
        (path: string)
        (decodeObj: JVal -> Result<'T, CodecError>)
        (v: JVal)
        : Result<'T, string> =
        match v with
        | JObj _ -> decodeObj v |> Result.mapError renderError
        | JStr raw -> readBounded limits raw |> Result.bind decodeObj |> Result.mapError renderError
        | _ -> Error(sprintf "[WrongType at %s] Expected a JSON object or JSON string." path)

    let private decodeOptionalGrammar
        (limits: JsonLimits)
        (defaultGrammar: DesignLanguageSpec)
        (fields: (string * JVal) list)
        : Result<DesignLanguageSpec, string> =
        match tryField "grammar" fields with
        | None -> Ok defaultGrammar
        | Some(JStr idOrJson) ->
            match ScientificModernism.tryFindGrammar idOrJson with
            | Some builtIn -> Ok builtIn
            | None -> decodeEmbedded limits "$.grammar" DesignLanguageSpec.ofJson (JStr idOrJson)
        | Some gv -> decodeEmbedded limits "$.grammar" DesignLanguageSpec.ofJson gv

    let private parsePatchOp (path: string) (v: JVal) : Result<SpecPatchOp, string> =
        asObj path v
        |> Result.mapError renderError
        |> Result.bind (fun f ->
            reqField path "op" f asNonEmptyStr
            |> Result.mapError renderError
            |> Result.bind (fun opName ->
                match opName.Trim() with
                | "setToken" ->
                    codecResult {
                        let! name = reqField path "name" f asNonEmptyStr
                        let! value = reqField path "value" f asStr
                        let! typ = dfltField path "type" "color" f asStr
                        let! desc = optField path "description" f asStr
                        return SpecPatchOp.SetToken(name, typ, value, desc)
                    }
                    |> Result.mapError renderError
                | "removeToken" ->
                    reqField path "name" f asNonEmptyStr
                    |> Result.map SpecPatchOp.RemoveToken
                    |> Result.mapError renderError
                | "setComponentOverride" ->
                    ThemeSpecification.decodeComponentOverride path v
                    |> Result.map SpecPatchOp.SetComponentOverride
                    |> Result.mapError renderError
                | "clearComponentOverrides" ->
                    optField path "nodeKind" f asNonEmptyStr
                    |> Result.map SpecPatchOp.ClearComponentOverrides
                    |> Result.mapError renderError
                | "setAutoBoxSurface" ->
                    reqField path "boxRole" f (fun p j ->
                        asStr p j
                        |> Result.bind (fun s ->
                            match DesignerBoxRole.tryParse s with
                            | Some r -> Ok r
                            | None -> fail CodecErrorCode.UnknownToken p (sprintf "Unknown DesignerBoxRole '%s'." s)))
                    |> Result.bind (fun role ->
                        optField path "surface" f (fun p j ->
                            asStr p j
                            |> Result.bind (fun s ->
                                if s.Trim() = "" then
                                    Ok ""
                                else
                                    match ConcreteSurface.tryParse s with
                                    | Some _ -> Ok s
                                    | None ->
                                        fail
                                            CodecErrorCode.UnknownToken
                                            p
                                            (sprintf "Unknown ConcreteSurface '%s'." s)))
                        |> Result.map (fun surfOpt ->
                            let parsedSurf = surfOpt |> Option.bind ConcreteSurface.tryParse
                            SpecPatchOp.SetAutoBoxSurface(role, parsedSurf)))
                    |> Result.mapError renderError
                | "setDesignerInvariant" ->
                    reqField path "invariant" f (fun p j ->
                        DesignLanguageSpec.decodeCombinedInvariants p (JArr [ j ])
                        |> Result.bind (fun (_, dInvs) ->
                            match dInvs with
                            | [ single ] -> Ok(SpecPatchOp.SetDesignerInvariant single)
                            | _ ->
                                fail
                                    CodecErrorCode.OutOfRange
                                    p
                                    "Expected a single valid DesignerInvariant object in 'invariant'."))
                    |> Result.mapError renderError
                | unknown -> Error(sprintf "[UnknownToken at %s.op] Unsupported patch op '%s'." path unknown)))

    let private parsePatchList (fields: (string * JVal) list) : Result<SpecPatchOp list, string> =
        match tryField "patches" fields with
        | None -> Error "[MissingField at $.patches] Missing required array 'patches'."
        | Some(JArr items) ->
            let mutable err: string option = None
            let acc = ResizeArray<SpecPatchOp>(items.Length)
            let arr = items |> List.toArray
            let last = arr.Length - 1

            for i = 0 to last do
                if err.IsNone then
                    match parsePatchOp (sprintf "$.patches[%d]" i) arr[i] with
                    | Ok op -> acc.Add op
                    | Error msg -> err <- Some msg

            match err with
            | Some msg -> Error msg
            | None ->
                let lastAcc = acc.Count - 1

                Ok
                    [ for i = 0 to lastAcc do
                          yield acc[i] ]
        | Some _ -> Error "[WrongType at $.patches] Expected a JSON array."

    let private computeSeriesMetrics (cvdModes: VisionMode list) (seriesHex: string list) : float * float * float =
        let parsed = seriesHex |> List.choose Oklch.tryParseHex |> List.toArray
        let modes = if cvdModes.IsEmpty then Cvd.protanDeutanModes else cvdModes

        if parsed.Length < 2 then
            100.0, 100.0, 100.0
        else
            let mutable minNorm = infinity
            let mutable minCvd = infinity
            let last = parsed.Length - 2

            for i = 0 to last do
                let dn = Cvd.deltaE VisionMode.Normal parsed[i] parsed[i + 1]
                let _, dc = Cvd.worstVisionDeltaE modes parsed[i] parsed[i + 1]

                if dn < minNorm then
                    minNorm <- dn

                if dc < minCvd then
                    minCvd <- dc

            minNorm, minCvd, min minNorm minCvd

    let private asBoolOpt =
        function
        | JBool b -> Some b
        | _ -> None

    let private runCompileBrief (limits: JsonLimits) (fields: (string * JVal) list) : Result<JVal, string> =
        match tryField "brief" fields with
        | None -> Error "[MissingField at $.brief] Missing required parameter 'brief'."
        | Some briefVal ->
            match
                decodeOptionalGrammar limits FuaranReference.spec fields,
                decodeEmbedded limits "$.brief" ChromaticBrief.ofJson briefVal
            with
            | Error e, _
            | _, Error e -> Error e
            | Ok grammar, Ok brief ->
                let includeCss =
                    tryField "includeCss" fields
                    |> Option.bind asBoolOpt
                    |> Option.defaultValue false

                let includeResolved =
                    tryField "includeResolvedTheme" fields
                    |> Option.bind asBoolOpt
                    |> Option.defaultValue false

                match Compiler.compileBrief grammar brief with
                | Error ce -> Error(Compiler.describeError ce)
                | Ok(spec, resolved, diags) ->
                    let verification = Compiler.verifyResolvedTheme resolved

                    let cssOpt =
                        if includeCss then
                            match Compiler.tryEmitCss resolved with
                            | Ok css -> Ok(Some css)
                            | Error ce -> Error(Compiler.describeError ce)
                        else
                            Ok None

                    match cssOpt with
                    | Error e -> Error e
                    | Ok cssMaybe ->
                        let pairs =
                            [ Some("tool", JStr "compile_chromatic_brief")
                              Some("ok", JBool true)
                              Some(
                                  "designLanguage",
                                  JObj
                                      [ "id", JStr grammar.Id
                                        "name", JStr grammar.Name
                                        "version", JStr grammar.Version ]
                              )
                              Some("themeSpecification", ThemeSpecification.toJson spec)
                              Some("resolvedThemeSummary", encodeResolvedSummary resolved)
                              Some("diagnostics", JArr(diags |> List.map encodeDiagnostic))
                              Some("verificationReport", encodeVerificationReport verification)
                              (if includeResolved then
                                   Some("resolvedTheme", ResolvedTheme.toJson resolved)
                               else
                                   None)
                              cssMaybe |> Option.map (fun c -> "css", JStr c) ]
                            |> List.choose id

                        Ok(JObj pairs)

    let private runPatchSpec (limits: JsonLimits) (fields: (string * JVal) list) : Result<JVal, string> =
        match tryField "spec" fields with
        | None -> Error "[MissingField at $.spec] Missing required parameter 'spec'."
        | Some specVal ->
            match
                decodeOptionalGrammar limits FuaranReference.spec fields,
                decodeEmbedded limits "$.spec" ThemeSpecification.ofJson specVal,
                parsePatchList fields
            with
            | Error e, _, _
            | _, Error e, _
            | _, _, Error e -> Error e
            | Ok grammar, Ok spec, Ok ops ->
                match Compiler.patchSpecification grammar spec ops with
                | Error ce -> Error(Compiler.describeError ce)
                | Ok(afterSpec, _, diff, diags) ->
                    let tokenChangesJson =
                        diff.TokenChanges
                        |> List.map (fun tc ->
                            JObj(
                                [ tc.CurrentValue |> Option.map (fun v -> "currentValue", JStr v)
                                  tc.PreviousValue |> Option.map (fun v -> "previousValue", JStr v)
                                  Some("tokenName", JStr tc.TokenName) ]
                                |> List.choose id
                            ))

                    let colourChangesJson =
                        diff.ResolvedColourChanges
                        |> List.map (fun cc ->
                            JObj
                                [ "afterHex", JStr cc.AfterHex
                                  "beforeHex", JStr cc.BeforeHex
                                  "cssVar", JStr cc.CssVar
                                  "deltaE", JFloat cc.DeltaE
                                  "mode", JStr(ThemeMode.toString cc.Mode)
                                  "surface", JStr(ConcreteSurface.toString cc.Surface) ])

                    let scaleChangesJson =
                        diff.ScaleChanges
                        |> List.map (fun (k, beforeV, afterV) ->
                            JObj [ "after", JStr afterV; "before", JStr beforeV; "cssVar", JStr k ])

                    let surfacesJson =
                        diff.AffectedSurfaces
                        |> List.map (fun (m, s) ->
                            JObj
                                [ "mode", JStr(ThemeMode.toString m)
                                  "surface", JStr(ConcreteSurface.toString s) ])

                    Ok(
                        JObj
                            [ "diff",
                              JObj
                                  [ "affectedFamilies", JArr(diff.AffectedFamilies |> List.map JStr)
                                    "affectedSurfaces", JArr surfacesJson
                                    "maxDeltaE", JFloat diff.MaxDeltaE
                                    "resolvedColourChanges", JArr colourChangesJson
                                    "scaleChanges", JArr scaleChangesJson
                                    "summaryText", JStr diff.SummaryText
                                    "tokenChanges", JArr tokenChangesJson ]
                              "ok", JBool true
                              "themeSpecification", ThemeSpecification.toJson afterSpec
                              "tool", JStr "patch_theme_spec"
                              "verificationReport", encodeVerificationReport diags ]
                    )

    let private runAuditTheme (limits: JsonLimits) (fields: (string * JVal) list) : Result<JVal, string> =
        let minDeResult =
            dfltField "$" "brandCriticalMinDeltaE" Cvd.DefaultBrandCriticalMinDeltaE fields asFloatVal
            |> Result.mapError renderError

        let resolvedResult =
            match tryField "resolvedTheme" fields, tryField "spec" fields with
            | Some rtVal, _ -> decodeEmbedded limits "$.resolvedTheme" ResolvedTheme.ofJson rtVal
            | None, Some specVal ->
                match
                    decodeOptionalGrammar limits FuaranReference.spec fields,
                    decodeEmbedded limits "$.spec" ThemeSpecification.ofJson specVal
                with
                | Error e, _
                | _, Error e -> Error e
                | Ok grammar, Ok spec ->
                    Compiler.resolveSpecification grammar spec
                    |> Result.map fst
                    |> Result.mapError Compiler.describeError
            | None, None ->
                Error "[MissingField at $] Supply either 'resolvedTheme' or 'spec' to audit_theme_contrast_and_cvd."

        match minDeResult, resolvedResult with
        | Error e, _
        | _, Error e -> Error e
        | Ok minDe, Ok resolved ->
            if minDe < 0.0 then
                Error "[OutOfRange at $.brandCriticalMinDeltaE] brandCriticalMinDeltaE must be >= 0.0."
            else
                let diags = Compiler.verifyResolvedTheme resolved

                let lightSep =
                    Cvd.tryCheckBrandCriticalSeparationHex
                        minDe
                        resolved.Light.Canvas.Tones.Brand.Fg
                        resolved.Light.Canvas.Tones.Critical.Fg

                let darkSep =
                    Cvd.tryCheckBrandCriticalSeparationHex
                        minDe
                        resolved.Dark.Canvas.Tones.Brand.Fg
                        resolved.Dark.Canvas.Tones.Critical.Fg

                match lightSep, darkSep with
                | Error e, _
                | _, Error e -> Error e
                | Ok lSep, Ok dSep ->
                    let seriesFindings =
                        resolved.Scale.ChartSeriesHex
                        |> List.map ColorVar.Hex
                        |> ChartPalette.validateSeries
                        |> List.map ChartPalette.describe

                    let curNorm, curCvd, curWorst =
                        computeSeriesMetrics Cvd.protanDeutanModes resolved.Scale.ChartSeriesHex

                    let allPairsViolations =
                        match AnalyticalPalettes.optimiseSeriesOrder resolved.Scale.ChartSeriesHex with
                        | Ok optRes -> optRes.AllPairsViolations
                        | Error _ -> []

                    let surfaceSummaries =
                        [ for mode in ThemeMode.all do
                              for surf in ConcreteSurface.all do
                                  let pal = ResolvedTheme.surfacePalette mode surf resolved

                                  let inkRatio =
                                      Oklch.tryContrastRatioHex pal.Baselines.PrimaryInk pal.Baselines.SurfaceBg
                                      |> Option.defaultValue 1.0

                                  let brandOnSolidRatio =
                                      Oklch.tryContrastRatioHex pal.Tones.Brand.OnSolid pal.Tones.Brand.SolidBg
                                      |> Option.defaultValue 1.0

                                  let criticalOnSolidRatio =
                                      Oklch.tryContrastRatioHex pal.Tones.Critical.OnSolid pal.Tones.Critical.SolidBg
                                      |> Option.defaultValue 1.0

                                  JObj
                                      [ "brandOnSolidContrast", JFloat brandOnSolidRatio
                                        "criticalOnSolidContrast", JFloat criticalOnSolidRatio
                                        "mode", JStr(ThemeMode.toString mode)
                                        "polarity", JStr(SurfacePolarity.toString pal.Polarity)
                                        "primaryInkContrast", JFloat inkRatio
                                        "surface", JStr(ConcreteSurface.toString surf) ] ]

                    let errorCount =
                        diags
                        |> List.filter (fun d -> d.Severity = DiagnosticSeverity.Error)
                        |> List.length

                    let overallPassed = errorCount = 0 && lSep.Passed && seriesFindings.IsEmpty

                    Ok(
                        JObj
                            [ "brandCriticalSeparation",
                              JObj [ "darkCanvas", encodeSeparation dSep; "lightCanvas", encodeSeparation lSep ]
                              "chartAudit",
                              JObj
                                  [ "allPairsViolations",
                                    JArr(
                                        allPairsViolations
                                        |> List.map (fun v ->
                                            JObj
                                                [ "hexA", JStr v.HexA
                                                  "hexB", JStr v.HexB
                                                  "normalDeltaE", JFloat v.NormalDeltaE
                                                  "slotA", JInt v.SlotA
                                                  "slotB", JInt v.SlotB
                                                  "worstVisionDeltaE", JFloat v.WorstVisionDeltaE ])
                                    )
                                    "findings", JArr(seriesFindings |> List.map JStr)
                                    "minAdjacentCvdDeltaE", JFloat curCvd
                                    "minAdjacentNormalDeltaE", JFloat curNorm
                                    "minAdjacentWorstVisionDeltaE", JFloat curWorst
                                    "seriesHex", JArr(resolved.Scale.ChartSeriesHex |> List.map JStr) ]
                              "ok", JBool true
                              "passed", JBool overallPassed
                              "surfaceContrastSummary", JArr surfaceSummaries
                              "tool", JStr "audit_theme_contrast_and_cvd"
                              "verificationReport", encodeVerificationReport diags ]
                    )

    let private runOptimiseChartPalette (fields: (string * JVal) list) : Result<JVal, string> =
        let seriesRes =
            reqField "$" "series" fields (fun p j -> decodeList p asNonEmptyStr j)
            |> Result.mapError renderError

        let modeRes =
            dfltField "$" "mode" "protan-deutan" fields asStr
            |> Result.mapError renderError
            |> Result.bind (fun m ->
                match m.Trim().ToLowerInvariant() with
                | "protan-deutan" -> Ok Cvd.protanDeutanModes
                | "all-cvd" -> Ok Cvd.deficiencyModes
                | "protanopia" -> Ok [ VisionMode.Protanopia ]
                | "deuteranopia" -> Ok [ VisionMode.Deuteranopia ]
                | "tritanopia" -> Ok [ VisionMode.Tritanopia ]
                | other -> Error(sprintf "[UnknownToken at $.mode] Unknown CVD mode '%s'." other))

        let floorRes =
            dfltField "$" "allPairsFloor" AnalyticalPalettes.DefaultAllPairsDeltaEFloor fields asFloatVal
            |> Result.mapError renderError

        match seriesRes, modeRes, floorRes with
        | Error e, _, _
        | _, Error e, _
        | _, _, Error e -> Error e
        | Ok series, Ok cvdModes, Ok floorDe ->
            let opts: SeriesOptimiserOptions =
                { AnalyticalPalettes.defaultSeriesOptimiserOptions with
                    AllPairsFloor = floorDe
                    CvdModes = cvdModes }

            match AnalyticalPalettes.optimiseSeriesOrderWith opts series with
            | Error e -> Error e
            | Ok res ->
                let canonicalInput = series |> List.choose ChromaticBrief.tryNormalizeHex

                let beforeNorm, beforeCvd, beforeWorst =
                    computeSeriesMetrics cvdModes canonicalInput

                let beforeFindings =
                    canonicalInput
                    |> List.map ColorVar.Hex
                    |> ChartPalette.validateSeries
                    |> List.map ChartPalette.describe

                let afterFindings = res.ChartPaletteFindings |> List.map ChartPalette.describe

                Ok(
                    JObj
                        [ "after",
                          JObj
                              [ "chartPaletteFindings", JArr(afterFindings |> List.map JStr)
                                "meanAdjacentNormalDeltaE", JFloat res.MeanAdjacentNormalDeltaE
                                "minAdjacentCvdDeltaE", JFloat res.MinAdjacentCvdDeltaE
                                "minAdjacentNormalDeltaE", JFloat res.MinAdjacentNormalDeltaE
                                "minAdjacentWorstVisionDeltaE", JFloat res.MinAdjacentWorstVisionDeltaE ]
                          "allPairs",
                          JObj
                              [ "floor", JFloat floorDe
                                "minAllPairsNormalDeltaE", JFloat res.MinAllPairsNormalDeltaE
                                "minAllPairsWorstVisionDeltaE", JFloat res.MinAllPairsWorstVisionDeltaE
                                "passed", JBool res.AllPairsFloorPassed
                                "violations",
                                JArr(
                                    res.AllPairsViolations
                                    |> List.map (fun v ->
                                        JObj
                                            [ "hexA", JStr v.HexA
                                              "hexB", JStr v.HexB
                                              "normalDeltaE", JFloat v.NormalDeltaE
                                              "slotA", JInt v.SlotA
                                              "slotB", JInt v.SlotB
                                              "worstVisionDeltaE", JFloat v.WorstVisionDeltaE ])
                                ) ]
                          "before",
                          JObj
                              [ "chartPaletteFindings", JArr(beforeFindings |> List.map JStr)
                                "minAdjacentCvdDeltaE", JFloat beforeCvd
                                "minAdjacentNormalDeltaE", JFloat beforeNorm
                                "minAdjacentWorstVisionDeltaE", JFloat beforeWorst ]
                          "inputSeries", JArr(canonicalInput |> List.map JStr)
                          "ok", JBool true
                          "optimisedSeries", JArr(res.OrderedHex |> List.map JStr)
                          "orderedIndices", JArr(res.OrderedIndices |> List.map JInt)
                          "permutationsEvaluated", JInt res.PermutationsEvaluated
                          "tool", JStr "optimise_chart_palette" ]
                )

    let private runListPresets () : Result<JVal, string> =
        let fontsJson =
            FontCatalogue.all
            |> List.map (fun fm ->
                JObj
                    [ "category", JStr(sprintf "%A" fm.Category)
                      "displayName", JStr fm.DisplayName
                      "familyId", JStr fm.FamilyId
                      "licence", JStr fm.Licence
                      "supportsItalic", JBool fm.SupportsItalic ])
            |> JArr

        let mutable err: string option = None
        let items = ResizeArray<JVal>()

        for desc in ScientificModernism.presetDescriptors do
            if err.IsNone then
                match
                    ScientificModernism.compileRecipe desc.Recipe, ScientificModernism.encodeStudioFragment desc.Recipe
                with
                | Error r, _ -> err <- Some(RecipeRefusal.describe r)
                | _, Error r -> err <- Some(RecipeRefusal.describe r)
                | Ok(_, resolved, _), Ok frag ->
                    items.Add(
                        JObj
                            [ "id", JStr desc.Id
                              "name", JStr desc.Name
                              "recipe", DesignRecipe.toJson desc.Recipe
                              "resolvedThemeSummary", encodeResolvedSummary resolved
                              "studioFragment", JStr frag
                              "summary", JStr desc.Summary ]
                    )

        match err with
        | Some msg -> Error msg
        | None ->
            Ok(
                JObj
                    [ "designLanguage",
                      JObj
                          [ "id", JStr ScientificModernism.Id
                            "name", JStr ScientificModernism.spec.Name
                            "version", JStr ScientificModernism.Version ]
                      "fontCatalogue", fontsJson
                      "ok", JBool true
                      "presets", JArr(items |> List.ofSeq)
                      "tool", JStr "list_scientific_modernism_presets" ]
            )

    let private runCompileDesignRecipe (limits: JsonLimits) (fields: (string * JVal) list) : Result<JVal, string> =
        let recipeRes =
            match tryField "recipe" fields, tryField "studioFragment" fields, tryField "presetId" fields with
            | Some(JObj _ as rv), _, _ ->
                let canonicalBytes = Hash.utf8ByteCount (JsonCodec.writeCanonical rv)

                if canonicalBytes > DesignRecipe.MaxPayloadBytes then
                    Error(
                        RecipeRefusal.describe (
                            RecipeRefusal.make
                                RecipeRefusalCode.PayloadTooLarge
                                "$.recipe"
                                (sprintf
                                    "Recipe JSON (%d bytes) exceeds %d-byte limit."
                                    canonicalBytes
                                    DesignRecipe.MaxPayloadBytes)
                        )
                    )
                else
                    DesignRecipe.decodeJson "$.recipe" rv |> Result.mapError RecipeRefusal.describe
            | Some(JStr rJson), _, _ ->
                if Hash.utf8ByteCount rJson > DesignRecipe.MaxPayloadBytes then
                    Error(
                        RecipeRefusal.describe (
                            RecipeRefusal.make
                                RecipeRefusalCode.PayloadTooLarge
                                "$.recipe"
                                (sprintf "Recipe JSON exceeds %d bytes." DesignRecipe.MaxPayloadBytes)
                        )
                    )
                else
                    DesignRecipe.decode rJson |> Result.mapError RecipeRefusal.describe
            | Some _, _, _ -> Error "[malformed-json at $.recipe] Expected DesignRecipe JSON object or string."
            | None, Some(JStr frag), _ ->
                ScientificModernism.decodeStudioFragment frag
                |> Result.mapError RecipeRefusal.describe
            | None, Some _, _ -> Error "[malformed-studio-fragment at $.studioFragment] Expected studio URL string."
            | None, None, Some(JStr pId) ->
                match ScientificModernism.tryFindPreset pId with
                | Some p -> Ok p
                | None ->
                    Error(
                        RecipeRefusal.describe (
                            RecipeRefusal.make
                                RecipeRefusalCode.UnknownPreset
                                "$.presetId"
                                (sprintf "Unknown preset '%s'." pId)
                        )
                    )
            | None, None, Some _ -> Error "[unknown-preset at $.presetId] Expected preset id string."
            | None, None, None -> Ok ScientificModernism.defaultPreset

        match recipeRes with
        | Error e -> Error e
        | Ok recipe ->
            let defaultLang =
                ScientificModernism.tryFindGrammar recipe.DesignLanguageId
                |> Option.defaultValue ScientificModernism.spec

            match decodeOptionalGrammar limits defaultLang fields with
            | Error e -> Error e
            | Ok grammar ->
                let includeCss =
                    tryField "includeCss" fields
                    |> Option.bind asBoolOpt
                    |> Option.defaultValue false

                let includeManifest =
                    tryField "includeManifest" fields
                    |> Option.bind asBoolOpt
                    |> Option.defaultValue false

                let includeResolved =
                    tryField "includeResolvedTheme" fields
                    |> Option.bind asBoolOpt
                    |> Option.defaultValue false

                match DesignRecipe.compileWithSpec grammar recipe with
                | Error r -> Error(RecipeRefusal.describe r)
                | Ok(specRes, resolved, diags) ->
                    let verification = Compiler.verifyResolvedTheme resolved

                    let fragRes =
                        ScientificModernism.encodeStudioFragment recipe
                        |> Result.mapError RecipeRefusal.describe

                    let cssRes =
                        if includeCss then
                            match Compiler.tryEmitCss resolved with
                            | Ok css -> Ok(Some css)
                            | Error ce -> Error(Compiler.describeError ce)
                        else
                            Ok None

                    let manifestRes =
                        if includeManifest then
                            let m = Compiler.toThemeManifest resolved

                            DesignRecipe.embedInThemeManifestJson recipe m
                            |> Result.mapError RecipeRefusal.describe
                            |> Result.map Some
                        else
                            Ok None

                    match fragRes, cssRes, manifestRes with
                    | Error e, _, _
                    | _, Error e, _
                    | _, _, Error e -> Error e
                    | Ok frag, Ok cssMaybe, Ok manifestJsonOpt ->
                        let allClean =
                            verification |> List.forall (fun d -> d.Severity <> DiagnosticSeverity.Error)

                        let pairs =
                            [ Some("tool", JStr "compile_design_recipe")
                              Some("ok", JBool true)
                              Some("passed", JBool allClean)
                              Some("recipe", DesignRecipe.toJson recipe)
                              Some("studioFragment", JStr frag)
                              Some(
                                  "designLanguage",
                                  JObj
                                      [ "id", JStr grammar.Id
                                        "name", JStr grammar.Name
                                        "version", JStr grammar.Version ]
                              )
                              Some("themeSpecification", ThemeSpecification.toJson specRes)
                              Some("resolvedThemeSummary", encodeResolvedSummary resolved)
                              Some("diagnostics", JArr(diags |> List.map encodeDiagnostic))
                              Some("verificationReport", encodeVerificationReport verification)
                              (if includeResolved then
                                   Some("resolvedTheme", ResolvedTheme.toJson resolved)
                               else
                                   None)
                              cssMaybe |> Option.map (fun c -> "css", JStr c)
                              manifestJsonOpt |> Option.map (fun mj -> "themeManifestJson", JStr mj) ]
                            |> List.choose id

                        Ok(JObj pairs)

    /// Dispatch a tool invocation using an already-bounded `JVal` argument object under `limits`.
    let dispatchJValWithLimits (limits: JsonLimits) (toolName: string) (args: JVal) : Result<JVal, string> =
        if isNull toolName || toolName.Trim() = "" then
            Error "Tool name must be a non-empty string."
        else
            match asObj "$" args with
            | Error err -> Error(renderError err)
            | Ok fields ->
                match toolName.Trim() with
                | "compile_chromatic_brief" -> runCompileBrief limits fields
                | "patch_theme_spec" -> runPatchSpec limits fields
                | "audit_theme_contrast_and_cvd" -> runAuditTheme limits fields
                | "optimise_chart_palette" -> runOptimiseChartPalette fields
                | "list_scientific_modernism_presets" -> runListPresets ()
                | "compile_design_recipe" -> runCompileDesignRecipe limits fields
                | unknown -> Error(sprintf "Unknown ColourDesigner AI tool '%s'." unknown)

    /// Dispatch a tool invocation over raw JSON argument text under explicit `JsonLimits`,
    /// returning canonical JSON output or a structured refusal message.
    let dispatchWithLimits (limits: JsonLimits) (toolName: string) (argsJson: string) : Result<string, string> =
        match readBounded limits argsJson with
        | Error err -> Error(renderError err)
        | Ok root -> dispatchJValWithLimits limits toolName root |> Result.map writeCanonical

    /// Dispatch a tool invocation over raw JSON argument text under `WIRE_FORMAT §21.1` limits,
    /// returning canonical JSON output or a structured refusal message.
    let dispatch (toolName: string) (argsJson: string) : Result<string, string> =
        dispatchWithLimits defaultLimits toolName argsJson
