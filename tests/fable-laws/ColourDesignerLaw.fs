module FableLaws.ColourDesignerLaw

// ============================================================================
//  Law 21 (Phase 3182): ScientificModernism + DesignRecipe v1 compile, encode,
//  embed in DTCG ThemeManifest, emit canonical light+dark CSS, and refuse
//  hostile payloads identically on .NET and Fable / Node.
// ============================================================================

open System
open Fuaran.UI.Types
open Fuaran.UI.ColourDesigner

type ColourDesignerLaw = { Lines: string list; Violations: int }

let private mul32 (a: uint32) (b: uint32) : uint32 =
    let lo = (a &&& 0xFFFFu) * b
    let hi = ((a >>> 16) * (b &&& 0xFFFFu)) <<< 16
    lo + hi

let private toHex8 (v: uint32) : string =
    let digits = "0123456789abcdef"
    let chars = Array.zeroCreate<char> 8

    for i = 0 to 7 do
        let shift = (7 - i) * 4
        let nib = int ((v >>> shift) &&& 0xFu)
        chars[i] <- digits[nib]

    String chars

/// Deterministic Fable-portable 64-bit digest (dual 32-bit FNV-1a streams using IEEE-754 exact 16-bit products).
let private digestText (text: string) : string =
    let mutable h1 = 2166136261u
    let mutable h2 = 3359036149u

    if not (isNull text) then
        let bytes = System.Text.Encoding.UTF8.GetBytes text
        let last = bytes.Length - 1

        for i = 0 to last do
            let b = uint32 bytes[i]
            h1 <- mul32 (h1 ^^^ b) 16777619u
            h2 <- mul32 (h2 ^^^ (b + 17u)) 16777619u

    toHex8 h1 + toHex8 h2

let private formatTenths (x: float) : string =
    let t = int (Math.Round(x * 10.0))
    let absT = abs t
    let sign = if t < 0 then "-" else ""
    sprintf "%s%d.%d" sign (absT / 10) (absT % 10)

let private countRootVars (css: string) : int =
    css.Split '\n'
    |> Array.filter (fun line -> line.TrimStart().StartsWith "--fuaran-")
    |> Array.distinctBy (fun line ->
        let idx = line.IndexOf ':'

        if idx > 0 then
            line.Substring(0, idx).Trim()
        else
            line.Trim())
    |> Array.length

let colourDesignerLaw () : ColourDesignerLaw =
    let lines = ResizeArray<string>()
    let mutable violations = 0

    for desc in ScientificModernism.presetDescriptors do
        match ScientificModernism.compileRecipe desc.Recipe, ScientificModernism.encodeStudioFragment desc.Recipe with
        | Error r, _ ->
            violations <- violations + 1

            lines.Add(
                sprintf "law colour-designer-preset %s fail=compile code=%s" desc.Id (RecipeRefusal.codeSlug r.Code)
            )
        | _, Error r ->
            violations <- violations + 1

            lines.Add(
                sprintf "law colour-designer-preset %s fail=fragment code=%s" desc.Id (RecipeRefusal.codeSlug r.Code)
            )
        | Ok(_, resolved, diags), Ok frag ->
            let allDiags = diags @ Compiler.verifyResolvedTheme resolved |> List.distinct

            let errors =
                allDiags |> List.filter (fun d -> d.Severity = DiagnosticSeverity.Error)

            let encodedJson = DesignRecipe.encode desc.Recipe
            let jsonOk = DesignRecipe.decode encodedJson = Ok desc.Recipe
            let fragOk = ScientificModernism.decodeStudioFragment frag = Ok desc.Recipe
            let manifest = Compiler.toThemeManifest resolved

            let manifestOk =
                match DesignRecipe.embedInThemeManifestJson desc.Recipe manifest with
                | Error _ -> false
                | Ok mj ->
                    match DesignRecipe.tryExtractFromThemeManifestJson mj with
                    | Ok(Some extracted, _) -> extracted = desc.Recipe
                    | _ -> false

            let lc = SurfaceMap.get ConcreteSurface.Canvas resolved.Light
            let dc = SurfaceMap.get ConcreteSurface.Canvas resolved.Dark

            let lSepOk, lDe =
                match
                    Cvd.tryCheckBrandCriticalSeparationHex
                        Cvd.DefaultBrandCriticalMinDeltaE
                        (ToneMap.get ToneVariant.Brand lc.Tones).Fg
                        (ToneMap.get ToneVariant.Critical lc.Tones).Fg
                with
                | Ok r -> r.Passed, r.WorstDeltaE
                | Error _ -> false, 0.0

            let dSepOk, dDe =
                match
                    Cvd.tryCheckBrandCriticalSeparationHex
                        Cvd.DefaultBrandCriticalMinDeltaE
                        (ToneMap.get ToneVariant.Brand dc.Tones).Fg
                        (ToneMap.get ToneVariant.Critical dc.Tones).Fg
                with
                | Ok r -> r.Passed, r.WorstDeltaE
                | Error _ -> false, 0.0

            match Compiler.tryEmitCss resolved with
            | Error _ ->
                violations <- violations + 1
                lines.Add(sprintf "law colour-designer-preset %s fail=css" desc.Id)
            | Ok css ->
                let varsCount = countRootVars css

                let allOk =
                    errors.IsEmpty
                    && jsonOk
                    && fragOk
                    && manifestOk
                    && lSepOk
                    && dSepOk
                    && varsCount = 191

                if not allOk then
                    violations <- violations + 1

                lines.Add(
                    sprintf
                        "law colour-designer-preset %s ok=%b vars=%d ldE=%s ddE=%s frag=%s json=%s css=%s"
                        desc.Id
                        allOk
                        varsCount
                        (formatTenths lDe)
                        (formatTenths dDe)
                        frag
                        (digestText encodedJson)
                        (digestText css)
                )

    // Edited non-preset delta round-trip
    let customRecipe =
        { ScientificModernism.mineralAndCopper with
            PresetId = None
            Mode = ThemeMode.Dark
            Colour =
                { ScientificModernism.mineralAndCopper.Colour with
                    IdentityHue = 198.0
                    AccentHue = Some 78.0 }
            Typography =
                { ScientificModernism.mineralAndCopper.Typography with
                    DisplayFamily = "eb-garamond" }
            Spatial =
                { ScientificModernism.mineralAndCopper.Spatial with
                    Separation = SeparationStrategy.Elevation
                    CornerRadiusPx = 6.0 } }

    match
        ScientificModernism.encodeStudioFragment customRecipe
        |> Result.bind (fun frag ->
            ScientificModernism.decodeStudioFragment frag
            |> Result.bind (fun back ->
                ScientificModernism.emitBrandCss back
                |> Result.map (fun css -> frag, back = customRecipe, css)))
    with
    | Error r ->
        violations <- violations + 1
        lines.Add(sprintf "law colour-designer-custom fail=%s" (RecipeRefusal.codeSlug r.Code))
    | Ok(frag, eqOk, css) ->
        if not eqOk then
            violations <- violations + 1

        lines.Add(
            sprintf
                "law colour-designer-custom ok=%b fragLen=%d fragDigest=%s css=%s"
                eqOk
                frag.Length
                (digestText frag)
                (digestText css)
        )

    // Adversarial refusals must return identical codes across .NET and Fable/Node
    let refusalChecks: (string * RecipeRefusalCode * (unit -> Result<unit, RecipeRefusal>)) list =
        [ "css-url",
          RecipeRefusalCode.UnsafeStylesheetValue,
          (fun () ->
              DesignRecipe.validate
                  { ScientificModernism.mineralAndCopper with
                      Overrides = Map.ofList [ "light.canvas.tone.brand.solid-bg", "url(https://evil.example)" ] }
              |> Result.map ignore)
          "style-breakout",
          RecipeRefusalCode.UnsafeStylesheetValue,
          (fun () ->
              DesignRecipe.validate
                  { ScientificModernism.mineralAndCopper with
                      Overrides = Map.ofList [ "light.canvas.surface.bg", "</style><script>" ] }
              |> Result.map ignore)
          "unknown-font",
          RecipeRefusalCode.UnapprovedFontFamily,
          (fun () ->
              DesignRecipe.validate
                  { ScientificModernism.mineralAndCopper with
                      Typography =
                          { ScientificModernism.mineralAndCopper.Typography with
                              DisplayFamily = "Comic Sans MS" } }
              |> Result.map ignore)
          "schema-99",
          RecipeRefusalCode.UnsupportedSchemaVersion,
          (fun () ->
              DesignRecipe.decode (
                  DesignRecipe.encode ScientificModernism.mineralAndCopper
                  |> fun s -> s.Replace("\"schemaVersion\":1", "\"schemaVersion\":99")
              )
              |> Result.map ignore)
          "oversized-16kb",
          RecipeRefusalCode.PayloadTooLarge,
          (fun () ->
              DesignRecipe.decode (sprintf "{\"schemaVersion\":1,\"pad\":\"%s\"}" (String.replicate 17000 "a"))
              |> Result.map ignore)
          "floor-22",
          RecipeRefusalCode.ContrastFloorOutOfRange,
          (fun () ->
              DesignRecipe.validate
                  { ScientificModernism.mineralAndCopper with
                      Colour =
                          { ScientificModernism.mineralAndCopper.Colour with
                              TextContrastFloor = 22.0 } }
              |> Result.map ignore)
          "floor-21",
          RecipeRefusalCode.UnsatisfiableOverride,
          (fun () ->
              ScientificModernism.compileRecipe
                  { ScientificModernism.mineralAndCopper with
                      Colour =
                          { ScientificModernism.mineralAndCopper.Colour with
                              TextContrastFloor = 21.0 } }
              |> Result.map ignore) ]

    for label, expectedCode, runCheck in refusalChecks do
        match runCheck () with
        | Ok() ->
            violations <- violations + 1
            lines.Add(sprintf "law colour-designer-refusal %s ok=false code=unexpected-ok" label)
        | Error r ->
            let matched = (r.Code = expectedCode)

            if not matched then
                violations <- violations + 1

            lines.Add(
                sprintf "law colour-designer-refusal %s ok=%b code=%s" label matched (RecipeRefusal.codeSlug r.Code)
            )

    { Lines = lines |> List.ofSeq
      Violations = violations }
