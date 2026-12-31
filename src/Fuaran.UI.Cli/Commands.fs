// Fuaran.UI.Cli — the command core.
//
// Each command returns (exitCode, output) so the same core drives the `fuaran`
// bin AND the tests (no process spawning). `generate` / `validate` run over the
// public F# surfaces (Fuaran.UI.Client / Fuaran.UI.Ops), sharing the wire
// substrate with the npm @fuaran-ui/cli so both front-ends behave identically.

module Fuaran.UI.Cli.Commands

#nowarn "3261"

open System
open System.IO
open System.Text
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Client
open Fuaran.UI.Ops
open Fuaran.UI.ThemeManifest
open Fuaran.UI.ColourDesigner

let usage =
    """fuaran — the Fuaran generative-UI CLI (dotnet tool)

Usage:
  fuaran generate <prompt> [--tree <file>] [--mock [url]]   Prompt -> a canonical tree
  fuaran validate <file>                                    Wire JSON -> pass/fail + diagnostics
  fuaran verify <recipe.json> [--spec-hash <sha256:...>] [--tree <tree.json> [--node <id>]]
                                                            Recipe JSON -> re-evaluate pipeline + verify result & stamp
  fuaran scaffold --target ts|fsharp                        Integration boilerplate
  fuaran scaffold form --schema <file> [--form-id <id>] [--submit-label <text>]
                                                            JSON Schema -> a canonical Form tree
  fuaran recipe <query>                                     (served by @fuaran-ui/cli / the MCP)
  fuaran refusal-report --corpus <dir>                      Conformance corpus -> this host's refusal report (JSON)
  fuaran design-system export --theme <manifest.json | default | dark | high-contrast> --out <dir> [--brand <css>] [--locale <bcp47>]
                                                            The language as a design-system bundle; prints its hash
  fuaran colour-designer compile [--recipe <recipe.json|?studio=...> | --preset <id> | --brief <brief.json> | --seed-manifest <theme.json> | --default-brief] [--grammar <design-language.json|id>] [--emit-brand-css] [--out <dir>]
                                                            Compile recipe/preset/brief under pure-JSON grammar -> theme bundle + CSS
  fuaran colour-designer verify (--spec <theme-spec.json> | --recipe <recipe.json|?studio=...> | --preset <id>) [--grammar <design-language.json|id>]
                                                            Verify contrast, CVD, and chart invariants on a ThemeSpecification or DesignRecipe
  fuaran colour-designer preview [--recipe <recipe.json|?studio=...> | --preset <id> | --brief <brief.json> | --seed-manifest <theme.json> | --spec <theme-spec.json> | --default-brief] [--grammar <design-language.json|id>] [--emit-brand-css] --out <dir> [--locale <bcp47>]
                                                            Render @dsCard design-system bundle + analytical screen HTML preview

Secrets: FUARAN_ENDPOINT / FUARAN_ACCESS_TOKEN / FUARAN_PROVIDER_KEY are read from
the environment (never a flag, never printed). --mock needs no secret."""

/// Value of `--name value`, or None.
let flagValue (name: string) (args: string list) : string option =
    let rec loop =
        function
        | a :: v :: _ when a = name -> Some v
        | _ :: rest -> loop rest
        | [] -> None

    loop args

let hasFlag (name: string) (args: string list) = List.contains name args

/// Positionals: args that are not a flag or a flag's value.
let positionals (flagsWithValue: string list) (args: string list) : string list =
    let rec loop acc (items: string list) =
        match items with
        | (a: string) :: rest when a.StartsWith "--" ->
            if List.contains a flagsWithValue then
                match rest with
                | _ :: more -> loop acc more // skip the flag's value
                | [] -> List.rev acc
            else
                loop acc rest
        | a :: rest -> loop (a :: acc) rest
        | [] -> List.rev acc

    loop [] args

let private envOpt (name: string) =
    match Environment.GetEnvironmentVariable name with
    | null -> None
    | "" -> None
    | v -> Some v

let generate (args: string list) : int * string =
    let prompt =
        positionals [ "--tree"; "--mock" ] args
        |> String.concat " "
        |> (fun s -> s.Trim())

    if prompt = "" then
        2, "generate: a prompt is required.\n"
    else
        let currentTreeJson = flagValue "--tree" args |> Option.map File.ReadAllText

        let args' =
            { GenerateArgs.prompt prompt with
                CurrentTreeJson = currentTreeJson }

        let client =
            if hasFlag "--mock" args then
                let url = flagValue "--mock" args |> Option.defaultValue "http://127.0.0.1:8123"
                Ok(FuaranClient(FuaranClientConfig.create url))
            else
                match envOpt "FUARAN_ENDPOINT" with
                | None -> Error "not configured — set FUARAN_ENDPOINT (or use --mock for offline)\n"
                | Some endpoint ->
                    Ok(
                        FuaranClient(
                            { FuaranClientConfig.create endpoint with
                                AccessToken = envOpt "FUARAN_ACCESS_TOKEN"
                                ProviderKey = envOpt "FUARAN_PROVIDER_KEY" }
                        )
                    )

        match client with
        | Error msg -> 2, msg
        | Ok c ->
            match c.Generate args' |> Async.RunSynchronously with
            | TurnResult.Produced(treeJson, _, _) -> 0, treeJson + "\n"
            | TurnResult.AccessDenied reason -> 1, $"access denied: {reason}\n"
            | TurnResult.TurnFailed err -> 1, $"turn failed [{TurnStage.label err.Stage}/{err.Code}]: {err.Message}\n"

let validate (args: string list) : int * string =
    match positionals [] args with
    | [] -> 2, "validate: a file is required.\n"
    | file :: _ ->
        let json = File.ReadAllText file

        match JsonDecode.decodeNode json with
        | Ok _ -> 0, "valid (node)\n"
        | Error e -> 1, $"invalid (node):\n  {e.Code} at {e.Path}: {e.Message}\n"

let scaffold (args: string list) : int * string =
    match flagValue "--target" args with
    | Some "fsharp"
    | Some "fsharp-fable" ->
        0,
        $"# scaffold: fsharp-fable (server-proxied)\n\n// ==== src/FuaranPanel.fs ====\n{Scaffold.fsharpFablePanel}\nNotes:\n  - {Scaffold.proxyNote}\n"
    | Some "ts"
    | Some "ts-react" ->
        0,
        "The ts-react scaffold is served by the npm CLI (single-sourced with the MCP):\n  npx @fuaran-ui/cli scaffold --target ts\n"
    | _ -> 2, "scaffold: --target ts|fsharp is required.\n"

/// Phase 1816 — `fuaran scaffold form --schema <file>`: JSON Schema -> Form
/// (see `Scaffold.form`). `args` are what follows `scaffold form`.
let scaffoldForm (args: string list) : int * string =
    match flagValue "--schema" args with
    | Some file when File.Exists file ->
        Scaffold.form (flagValue "--form-id" args) (flagValue "--submit-label" args) (File.ReadAllText file)
    | Some file -> 2, $"scaffold form: schema file not found: {file}\n"
    | None -> 2, "scaffold form: --schema <file> is required.\n"

/// The generic refusal-report entry point the cross-host comparison drives. See
/// `RefusalReport.fs` for what it answers and what it deliberately does not.
let refusalReport (args: string list) : int * string =
    match flagValue "--corpus" args with
    | Some dir -> RefusalReport.run dir
    | None -> 2, "refusal-report: --corpus <dir> is required (the wire-format corpus root).\n"

/// Phase 2294 — `fuaran design-system export`: the language described as a
/// design-system bundle (see `Fuaran.UI.Design.Bundle`). The bundle's own checks
/// run before anything is written; a failing bundle is reported and not written.
let designSystemExport (args: string list) : int * string =
    let theme =
        match flagValue "--theme" args with
        | None -> Error "--theme <manifest.json | default | dark | high-contrast> is required."
        | Some "default" -> Ok(Fuaran.UI.Defaults.theme, None)
        | Some "dark" -> Ok(Fuaran.Samples.Themes.Dark.theme, None)
        | Some "high-contrast" -> Ok(Fuaran.Samples.Themes.HighContrast.theme, None)
        | Some file when File.Exists file ->
            match Fuaran.UI.ThemeManifest.Decode.decode (File.ReadAllText file) with
            | Ok manifest -> Ok(Fuaran.UI.Defaults.theme, Some manifest)
            | Error e -> Error $"{file} is not a theme manifest: {e}"
        | Some other -> Error $"--theme {other} is neither a manifest file nor one of default | dark | high-contrast."

    let brand =
        match flagValue "--brand" args with
        | None -> Ok None
        | Some file when File.Exists file -> Ok(Some(File.ReadAllText file))
        | Some file -> Error $"brand stylesheet not found: {file}"

    let usageError (msg: string) = 2, $"design-system export: {msg}\n"

    match theme, brand, flagValue "--out" args with
    | Error msg, _, _
    | _, Error msg, _ -> usageError msg
    | _, _, None -> usageError "--out <dir> is required."
    | Ok(theme, manifest), Ok brand, Some out ->
        try
            let bundle =
                Fuaran.UI.Design.Bundle.build
                    theme
                    manifest
                    { Fuaran.UI.Design.Bundle.BundleOptions.defaults () with
                        Brand = brand
                        Locale = flagValue "--locale" args }

            match Fuaran.UI.Design.Bundle.check bundle with
            | [] ->
                Fuaran.UI.Design.Bundle.write bundle out
                0, $"design-system bundle: {bundle.Cards.Length} cards -> {out}\n{bundle.ContentHash}\n"
            | findings ->
                let lines = findings |> List.map (fun f -> $"  {f}\n") |> String.concat ""
                1, "design-system export: the bundle fails its checks; nothing written.\n" + lines
        with
        | :? ArgumentException as e -> usageError e.Message
        | :? InvalidOperationException as e -> usageError e.Message

let recipe (_args: string list) : int * string =
    0,
    "The recipe bank is single-sourced in the TS tier (shared with the MCP recipe tool):\n  npx @fuaran-ui/cli recipe <query>\n"

let private colourDesignerUsage =
    """Usage:
  fuaran colour-designer compile [--recipe <recipe.json|?studio=...> | --preset <id> | --brief <brief.json> | --seed-manifest <theme.json> | --default-brief] [--grammar <design-language.json|id>] [--emit-brand-css] [--out <dir>]
  fuaran colour-designer verify (--spec <theme-spec.json> | --recipe <recipe.json|?studio=...> | --preset <id>) [--grammar <design-language.json|id>]
  fuaran colour-designer preview [--recipe <recipe.json|?studio=...> | --preset <id> | --brief <brief.json> | --seed-manifest <theme.json> | --spec <theme-spec.json> | --default-brief] [--grammar <design-language.json|id>] [--emit-brand-css] --out <dir> [--locale <bcp47>]"""

let private isAssemblyPath (path: string) : bool =
    let p = path.Trim().ToLowerInvariant()

    p.EndsWith ".dll"
    || p.EndsWith ".exe"
    || p.EndsWith ".so"
    || p.EndsWith ".dylib"

let private rejectDynamicAssemblyArgs (cmd: string) (args: string list) : (int * string) option =
    if
        args
        |> List.exists (fun a -> a = "--language-pack" || a.StartsWith "--language-pack=")
    then
        Some(
            2,
            $"{cmd}: --language-pack is not supported; --grammar <file.design-language.json> is strictly data-only (zero dynamic .dll loading).\n"
        )
    else
        match flagValue "--grammar" args with
        | Some g when isAssemblyPath g ->
            Some(
                2,
                $"{cmd}: --grammar is strictly data-only (*.design-language.json bounded by WIRE_FORMAT §21.1); refusing dynamic assembly path '{g}'.\n"
            )
        | _ -> None

let private readBoundedJsonFile (cmd: string) (label: string) (path: string) : Result<string, int * string> =
    if not (File.Exists path) then
        Error(2, $"{cmd}: {label} file not found: {path}\n")
    else
        let info = FileInfo path

        if info.Length > int64 Fuaran.UI.WireLimits.MaxDocumentBytes then
            Error(
                2,
                $"{cmd}: {label} file '{path}' ({info.Length} bytes) exceeds WIRE_FORMAT §21.1 MaxDocumentBytes ({Fuaran.UI.WireLimits.MaxDocumentBytes}).\n"
            )
        else
            Ok(File.ReadAllText path)

let private loadGrammarWithDefault
    (cmd: string)
    (defaultGrammar: DesignLanguageSpec)
    (args: string list)
    : Result<DesignLanguageSpec, int * string> =
    match flagValue "--grammar" args with
    | None -> Ok defaultGrammar
    | Some idOrPath ->
        match ScientificModernism.tryFindGrammar idOrPath with
        | Some builtIn -> Ok builtIn
        | None ->
            readBoundedJsonFile cmd "--grammar" idOrPath
            |> Result.bind (fun json ->
                DesignLanguageSpec.decode json
                |> Result.mapError (fun err ->
                    2, $"{cmd}: malformed or over-limit --grammar JSON in '{idOrPath}': {JsonCodec.renderError err}\n"))

let private loadRecipeFromCli (cmd: string) (args: string list) : Result<DesignRecipe, int * string> =
    match flagValue "--recipe" args, flagValue "--preset" args with
    | Some _, Some _ -> Error(2, $"{cmd}: specify at most one of --recipe or --preset.\n")
    | None, None -> Error(2, $"{cmd}: --recipe or --preset is required.\n")
    | None, Some presetId ->
        match ScientificModernism.tryFindPreset presetId with
        | Some recipe -> Ok recipe
        | None ->
            let refusal =
                RecipeRefusal.make
                    RecipeRefusalCode.UnknownPreset
                    "--preset"
                    (sprintf "Unknown ScientificModernism preset '%s'." presetId)

            Error(1, $"{cmd}: {RecipeRefusal.describe refusal}\n")
    | Some specOrPath, None ->
        let trimmed = specOrPath.Trim()

        if
            trimmed.StartsWith "?studio="
            || trimmed.StartsWith "studio="
            || trimmed.StartsWith "v1."
        then
            ScientificModernism.decodeStudioFragment trimmed
            |> Result.mapError (fun r -> 1, $"{cmd}: {RecipeRefusal.describe r}\n")
        elif not (File.Exists specOrPath) then
            Error(2, $"{cmd}: --recipe file not found: {specOrPath}\n")
        else
            let info = FileInfo specOrPath

            if info.Length > int64 DesignRecipe.MaxPayloadBytes then
                let refusal =
                    RecipeRefusal.make
                        RecipeRefusalCode.PayloadTooLarge
                        "--recipe"
                        (sprintf
                            "Recipe file '%s' (%d bytes) exceeds %d-byte limit."
                            specOrPath
                            info.Length
                            DesignRecipe.MaxPayloadBytes)

                Error(1, $"{cmd}: {RecipeRefusal.describe refusal}\n")
            else
                DesignRecipe.decode (File.ReadAllText specOrPath)
                |> Result.mapError (fun r -> 1, $"{cmd}: {RecipeRefusal.describe r}\n")

let private compileRecipeForCli
    (cmd: string)
    (args: string list)
    : Result<
          DesignLanguageSpec * DesignRecipe * ThemeSpecification * ResolvedTheme * CompileDiagnostic list,
          int * string
       >
    =
    loadRecipeFromCli cmd args
    |> Result.bind (fun recipe ->
        let defaultLang =
            ScientificModernism.tryFindGrammar recipe.DesignLanguageId
            |> Option.defaultValue ScientificModernism.spec

        loadGrammarWithDefault cmd defaultLang args
        |> Result.bind (fun grammar ->
            DesignRecipe.compileWithSpec grammar recipe
            |> Result.map (fun (spec, resolved, diags) -> grammar, recipe, spec, resolved, diags)
            |> Result.mapError (fun r -> 1, $"{cmd}: {RecipeRefusal.describe r}\n")))

let private writeUtf8 (path: string) (content: string) : unit =
    let utf8NoBom = UTF8Encoding(false)
    let normalized = if content.EndsWith "\n" then content else content + "\n"
    File.WriteAllText(path, normalized, utf8NoBom)

let private writeRecipeBundleExtras
    (outDir: string)
    (recipe: DesignRecipe)
    (resolved: ResolvedTheme)
    : Result<string option, string> =
    writeUtf8 (Path.Combine(outDir, "design-recipe.json")) (DesignRecipe.encode recipe)

    let fragRes =
        match ScientificModernism.encodeStudioFragment recipe with
        | Ok frag ->
            writeUtf8 (Path.Combine(outDir, "studio-fragment.txt")) frag
            Ok(Some frag)
        | Error _ -> Ok None

    let manifest = Compiler.toThemeManifest resolved

    match DesignRecipe.embedInThemeManifestJson recipe manifest with
    | Error r -> Error(RecipeRefusal.describe r)
    | Ok manifestJson ->
        writeUtf8 (Path.Combine(outDir, "theme.manifest.json")) manifestJson
        fragRes

let private loadBriefOrSeed
    (cmd: string)
    (grammar: DesignLanguageSpec)
    (args: string list)
    : Result<ChromaticBrief, int * string> =
    let briefOpt = flagValue "--brief" args
    let seedOpt = flagValue "--seed-manifest" args
    let useDefault = hasFlag "--default-brief" args

    let count =
        (if briefOpt.IsSome then 1 else 0)
        + (if seedOpt.IsSome then 1 else 0)
        + (if useDefault then 1 else 0)

    if count > 1 then
        Error(2, $"{cmd}: specify at most one of --brief, --seed-manifest, or --default-brief.\n")
    elif count = 0 then
        Error(2, $"{cmd}: one of --brief <file>, --seed-manifest <file>, or --default-brief is required.\n")
    else
        match briefOpt, seedOpt with
        | Some briefPath, _ ->
            readBoundedJsonFile cmd "--brief" briefPath
            |> Result.bind (fun json ->
                ChromaticBrief.decode json
                |> Result.mapError (fun err ->
                    2, $"{cmd}: malformed or over-limit --brief JSON in '{briefPath}': {JsonCodec.renderError err}\n"))
        | None, Some seedPath ->
            readBoundedJsonFile cmd "--seed-manifest" seedPath
            |> Result.bind (fun json ->
                Brief.fromThemeManifestJson grammar.Id json
                |> Result.mapError (fun err ->
                    2,
                    $"{cmd}: malformed or over-limit --seed-manifest JSON in '{seedPath}': {JsonCodec.renderError err}\n"))
        | None, None ->
            if grammar.Id = FuaranReference.Id then
                Ok FuaranReference.defaultBrief
            else
                Ok
                    { ChromaticBrief.defaults grammar.Id with
                        Name = grammar.Name + " Default"
                        Version = grammar.Version }

let private formatDiagnostics (diags: CompileDiagnostic list) : string =
    diags
    |> List.map (fun d -> $"  [{d.Severity}/{d.Code}] {d.Subject}: {d.Message}\n")
    |> String.concat ""

let private analyticalPreviewScreen (resolved: ResolvedTheme) : Node<unit> =
    let chartRows: Fuaran.UI.Types.Row list =
        [ Map.ofList [ "period", box "Q1"; "revenue", box 118.4; "cost", box 74.2 ]
          Map.ofList [ "period", box "Q2"; "revenue", box 131.0; "cost", box 78.8 ]
          Map.ofList [ "period", box "Q3"; "revenue", box 126.7; "cost", box 77.1 ]
          Map.ofList [ "period", box "Q4"; "revenue", box 149.2; "cost", box 83.5 ] ]

    Fuaran.box
        "cd-preview-root"
        { Defaults.box with
            Layout = BoxLayout.Flex(Orientation.Vertical, false, None)
            Children =
                [ Fuaran.heading
                      "cd-preview-title"
                      { Defaults.heading with
                          Level = 1
                          Text = TextSource.Literal(sprintf "%s — Analytical Specimen" resolved.Meta.Name) }
                  |> Node.withVoice FontVoice.Display
                  Fuaran.text
                      "cd-preview-subtitle"
                      (sprintf
                          "Grammar %s v%s · %d resolved colours across 10 surface contexts"
                          resolved.DesignLanguageId
                          resolved.DesignLanguageVersion
                          (ResolvedTheme.colourValueCount resolved))
                  |> Node.withTone ToneVariant.Subdued
                  Fuaran.box
                      "cd-preview-actions"
                      { Defaults.box with
                          Layout = BoxLayout.Flex(Orientation.Horizontal, true, None)
                          Children =
                              [ Fuaran.primaryButton
                                    "cd-preview-primary"
                                    { Defaults.button with
                                        Label = TextSource.Literal "Run Analysis" }
                                Fuaran.secondaryButton
                                    "cd-preview-secondary"
                                    { Defaults.button with
                                        Label = TextSource.Literal "Export Bundle" }
                                Fuaran.destructiveButton
                                    "cd-preview-critical"
                                    { Defaults.button with
                                        Label = TextSource.Literal "Reset" } ] }
                  Fuaran.box
                      "cd-preview-kpis"
                      { Defaults.box with
                          Layout = BoxLayout.Grid(3, None, None)
                          Children =
                              [ Fuaran.metric
                                    "cd-preview-rev"
                                    { Defaults.metric with
                                        Label = TextSource.Literal "Quarterly Revenue"
                                        Value = Binding.Static(Some 149.2)
                                        Format = CellFormat.Currency("GBP", Some 1, None) }
                                Fuaran.metric
                                    "cd-preview-margin"
                                    { Defaults.metric with
                                        Label = TextSource.Literal "Net Margin"
                                        Value = Binding.Static(Some 0.440)
                                        Format = CellFormat.Percent(Some 1, None) }
                                Fuaran.factSpec
                                    "cd-preview-window"
                                    { Defaults.fact with
                                        Label = TextSource.Literal "Sample Window"
                                        Value = TextSource.Literal "156 ISO weeks" } ] }
                  Fuaran.callout
                      "cd-preview-callout"
                      { Defaults.callout with
                          Heading = Some(TextSource.Literal "Theme Verification")
                          Body =
                              TextSource.Literal(
                                  sprintf
                                      "Light canvas %s / %s · Dark chrome %s"
                                      resolved.Light.Canvas.Baselines.SurfaceBg
                                      resolved.Light.Canvas.Baselines.PrimaryInk
                                      resolved.Light.Chrome.Baselines.SurfaceBg
                              ) }
                  |> Node.withTone ToneVariant.Info
                  Fuaran.chart
                      "cd-preview-chart"
                      { Defaults.chart with
                          Kind = ChartKind.Line
                          Source = Binding.Static(Some(List.toSeq chartRows))
                          XField = "period"
                          YFields = [ "revenue"; "cost" ]
                          Title = Some(TextSource.Literal "Revenue vs Operating Cost") }
                  Fuaran.table
                      "cd-preview-table"
                      { Defaults.table with
                          Headers =
                              [ TextSource.Literal "Period"
                                TextSource.Literal "Revenue"
                                TextSource.Literal "Cost" ]
                          Rows =
                              [ [ TextSource.Literal "Q1"
                                  TextSource.Literal "118.4"
                                  TextSource.Literal "74.2" ]
                                [ TextSource.Literal "Q2"
                                  TextSource.Literal "131.0"
                                  TextSource.Literal "78.8" ]
                                [ TextSource.Literal "Q3"
                                  TextSource.Literal "126.7"
                                  TextSource.Literal "77.1" ]
                                [ TextSource.Literal "Q4"
                                  TextSource.Literal "149.2"
                                  TextSource.Literal "83.5" ] ] } ] }

/// Phase 3156 / 3182 — `fuaran colour-designer compile` (recipe/preset/brief/seed-manifest under pure-JSON grammar).
let colourDesignerCompile (args: string list) : int * string =
    let cmd = "colour-designer compile"

    match rejectDynamicAssemblyArgs cmd args with
    | Some err -> err
    | None ->
        let recipeOpt = flagValue "--recipe" args
        let presetOpt = flagValue "--preset" args
        let briefOpt = flagValue "--brief" args
        let seedOpt = flagValue "--seed-manifest" args
        let useDefault = hasFlag "--default-brief" args
        let emitBrandCss = hasFlag "--emit-brand-css" args

        let inputCount =
            (if recipeOpt.IsSome then 1 else 0)
            + (if presetOpt.IsSome then 1 else 0)
            + (if briefOpt.IsSome then 1 else 0)
            + (if seedOpt.IsSome then 1 else 0)
            + (if useDefault then 1 else 0)

        if inputCount > 1 then
            2, $"{cmd}: specify at most one of --recipe, --preset, --brief, --seed-manifest, or --default-brief.\n"
        elif inputCount = 0 then
            2, $"{cmd}: one of --recipe, --preset, --brief, --seed-manifest, or --default-brief is required.\n"
        else
            let compileInputs () =
                if recipeOpt.IsSome || presetOpt.IsSome then
                    compileRecipeForCli cmd args
                    |> Result.map (fun (g, r, s, res, d) -> g, Some r, s, res, d)
                else
                    loadGrammarWithDefault cmd FuaranReference.spec args
                    |> Result.bind (fun grammar ->
                        loadBriefOrSeed cmd grammar args
                        |> Result.bind (fun brief ->
                            Compiler.compileBrief grammar brief
                            |> Result.map (fun (s, res, d) -> grammar, None, s, res, d)
                            |> Result.mapError (fun ce -> 1, $"{cmd}: {Compiler.describeError ce}\n")))

            match flagValue "--out" args with
            | None when emitBrandCss ->
                match compileInputs () with
                | Error err -> err
                | Ok(_, _, _, resolved, _) -> 0, Compiler.emitCss resolved
            | None -> 2, $"{cmd}: --out <dir> is required (or pass --emit-brand-css to stream CSS to stdout).\n"
            | Some outDir ->
                match compileInputs () with
                | Error err -> err
                | Ok(grammar, recipeUsed, spec, resolved, compileDiags) ->
                    let allDiags = compileDiags @ Compiler.verifyResolvedTheme resolved |> List.distinct

                    let errors =
                        allDiags |> List.filter (fun d -> d.Severity = DiagnosticSeverity.Error)

                    let warnings =
                        allDiags |> List.filter (fun d -> d.Severity = DiagnosticSeverity.Warning)

                    Directory.CreateDirectory outDir |> ignore
                    writeUtf8 (Path.Combine(outDir, "theme-spec.json")) (ThemeSpecification.encode spec)
                    writeUtf8 (Path.Combine(outDir, "resolved-theme.json")) (ResolvedTheme.encode resolved)

                    let brandCss = Compiler.emitCss resolved
                    writeUtf8 (Path.Combine(outDir, "theme.css")) brandCss

                    if emitBrandCss then
                        writeUtf8 (Path.Combine(outDir, "fuaran-brand.css")) brandCss

                    let manifestWriteResult =
                        match recipeUsed with
                        | Some recipe -> writeRecipeBundleExtras outDir recipe resolved
                        | None ->
                            writeUtf8
                                (Path.Combine(outDir, "theme.manifest.json"))
                                (Fuaran.UI.ThemeManifest.Encode.encode (Compiler.toThemeManifest resolved))

                            Ok None

                    match manifestWriteResult with
                    | Error msg -> 1, $"{cmd}: {msg}\n"
                    | Ok _ ->
                        let header =
                            sprintf
                                "colour-designer compile: grammar=%s (%s) -> %s (%d colours, %d scale tokens, %d error(s), %d warning(s))\n"
                                grammar.Id
                                grammar.Version
                                outDir
                                (ResolvedTheme.colourValueCount resolved)
                                (ResolvedTheme.scaleTokenCount resolved)
                                errors.Length
                                warnings.Length

                        if errors.IsEmpty then
                            0, header + formatDiagnostics warnings
                        else
                            1, header + formatDiagnostics allDiags

/// Phase 3156 / 3182 — `fuaran colour-designer verify` (verify `ThemeSpecification` or `DesignRecipe`/preset under pure-JSON grammar).
let colourDesignerVerify (args: string list) : int * string =
    let cmd = "colour-designer verify"

    match rejectDynamicAssemblyArgs cmd args with
    | Some err -> err
    | None ->
        let specOpt = flagValue "--spec" args
        let recipeOpt = flagValue "--recipe" args
        let presetOpt = flagValue "--preset" args

        let count =
            (if specOpt.IsSome then 1 else 0)
            + (if recipeOpt.IsSome then 1 else 0)
            + (if presetOpt.IsSome then 1 else 0)

        if count > 1 then
            2, $"{cmd}: specify at most one of --spec, --recipe, or --preset.\n"
        elif count = 0 then
            2, $"{cmd}: one of --spec <theme-spec.json>, --recipe <file|?studio=...>, or --preset <id> is required.\n"
        else
            let resolvedResult =
                match specOpt with
                | Some specPath ->
                    match
                        loadGrammarWithDefault cmd FuaranReference.spec args, readBoundedJsonFile cmd "--spec" specPath
                    with
                    | Error err, _
                    | _, Error err -> Error err
                    | Ok grammar, Ok specJson ->
                        match ThemeSpecification.decode specJson with
                        | Error ce ->
                            Error(
                                2,
                                $"{cmd}: malformed or over-limit --spec JSON in '{specPath}': {JsonCodec.renderError ce}\n"
                            )
                        | Ok spec ->
                            match Compiler.resolveSpecification grammar spec with
                            | Error ce -> Error(1, $"{cmd}: {Compiler.describeError ce}\n")
                            | Ok(resolved, diags) -> Ok(grammar, resolved, diags)
                | None ->
                    compileRecipeForCli cmd args
                    |> Result.map (fun (grammar, _, _, resolved, diags) -> grammar, resolved, diags)

            match resolvedResult with
            | Error err -> err
            | Ok(grammar, resolved, resolveDiags) ->
                let allDiags = resolveDiags @ Compiler.verifyResolvedTheme resolved |> List.distinct

                let errors =
                    allDiags |> List.filter (fun d -> d.Severity = DiagnosticSeverity.Error)

                let warnings =
                    allDiags |> List.filter (fun d -> d.Severity = DiagnosticSeverity.Warning)

                let manifestCheck = ThemeBridge.verify (Compiler.toThemeManifest resolved)

                let violatedManifestChecks =
                    ThemeBridge.VerificationResult.violations manifestCheck
                    |> List.map (fun c ->
                        sprintf "  [ManifestContrast] role '%s' ratio %A < %.2f:1\n" c.Role c.Ratio c.Floor)

                let chartViolation =
                    manifestCheck.ChartPalette
                    |> List.map (fun f -> sprintf "  [ManifestChart] %s\n" (ChartPalette.describe f))

                let allViolations = violatedManifestChecks @ chartViolation

                if errors.IsEmpty && allViolations.IsEmpty then
                    0,
                    sprintf
                        "colour-designer verify: PASSED (grammar=%s, %d warning(s), 0 errors)\n%s"
                        grammar.Id
                        warnings.Length
                        (formatDiagnostics warnings)
                else
                    1,
                    sprintf
                        "colour-designer verify: FAILED (grammar=%s, %d error(s), %d manifest violation(s), %d warning(s))\n%s%s"
                        grammar.Id
                        errors.Length
                        allViolations.Length
                        warnings.Length
                        (formatDiagnostics allDiags)
                        (String.concat "" allViolations)

/// Phase 3156 / 3182 — `fuaran colour-designer preview` (render `@dsCard` design-system bundle + analytical preview screen).
let colourDesignerPreview (args: string list) : int * string =
    let cmd = "colour-designer preview"

    match rejectDynamicAssemblyArgs cmd args with
    | Some err -> err
    | None ->
        match flagValue "--out" args with
        | None -> 2, $"{cmd}: --out <dir> is required.\n"
        | Some outDir ->
            let recipeOpt = flagValue "--recipe" args
            let presetOpt = flagValue "--preset" args
            let specOpt = flagValue "--spec" args
            let briefOpt = flagValue "--brief" args
            let seedOpt = flagValue "--seed-manifest" args
            let useDefault = hasFlag "--default-brief" args
            let emitBrandCss = hasFlag "--emit-brand-css" args

            let inputCount =
                (if recipeOpt.IsSome then 1 else 0)
                + (if presetOpt.IsSome then 1 else 0)
                + (if specOpt.IsSome then 1 else 0)
                + (if briefOpt.IsSome then 1 else 0)
                + (if seedOpt.IsSome then 1 else 0)
                + (if useDefault then 1 else 0)

            if inputCount > 1 then
                2,
                $"{cmd}: specify at most one of --recipe, --preset, --brief, --seed-manifest, --spec, or --default-brief.\n"
            elif inputCount = 0 then
                2,
                $"{cmd}: one of --recipe, --preset, --brief, --seed-manifest, --spec, or --default-brief is required.\n"
            else
                let resolvedResult =
                    if recipeOpt.IsSome || presetOpt.IsSome then
                        compileRecipeForCli cmd args
                        |> Result.map (fun (_, recipe, spec, res, _) -> Some recipe, Some spec, res)
                    else
                        loadGrammarWithDefault cmd FuaranReference.spec args
                        |> Result.bind (fun grammar ->
                            match specOpt with
                            | Some specPath ->
                                readBoundedJsonFile cmd "--spec" specPath
                                |> Result.bind (fun json ->
                                    ThemeSpecification.decode json
                                    |> Result.mapError (fun err ->
                                        2,
                                        $"{cmd}: malformed or over-limit --spec JSON in '{specPath}': {JsonCodec.renderError err}\n"))
                                |> Result.bind (fun spec ->
                                    Compiler.resolveSpecification grammar spec
                                    |> Result.map (fun (res, _) -> None, Some spec, res)
                                    |> Result.mapError (fun ce -> 1, $"{cmd}: {Compiler.describeError ce}\n"))
                            | None ->
                                loadBriefOrSeed cmd grammar args
                                |> Result.bind (fun brief ->
                                    Compiler.compileBrief grammar brief
                                    |> Result.map (fun (spec, res, _) -> None, Some spec, res)
                                    |> Result.mapError (fun ce -> 1, $"{cmd}: {Compiler.describeError ce}\n")))

                match resolvedResult with
                | Error err -> err
                | Ok(recipeUsed, compiledSpecOpt, resolved) ->
                    let legacyTheme = Compiler.toLegacyTheme resolved
                    let manifest = Compiler.toThemeManifest resolved
                    let brandCss = Compiler.emitCss resolved

                    try
                        let bundle =
                            Fuaran.UI.Design.Bundle.build
                                legacyTheme
                                (Some manifest)
                                { Fuaran.UI.Design.Bundle.BundleOptions.defaults () with
                                    Brand = Some brandCss
                                    Locale = flagValue "--locale" args }

                        match Fuaran.UI.Design.Bundle.check bundle with
                        | [] ->
                            Fuaran.UI.Design.Bundle.write bundle outDir
                            writeUtf8 (Path.Combine(outDir, "resolved-theme.json")) (ResolvedTheme.encode resolved)
                            writeUtf8 (Path.Combine(outDir, "theme.css")) brandCss

                            if emitBrandCss then
                                writeUtf8 (Path.Combine(outDir, "fuaran-brand.css")) brandCss

                            compiledSpecOpt
                            |> Option.iter (fun s ->
                                writeUtf8 (Path.Combine(outDir, "theme-spec.json")) (ThemeSpecification.encode s))

                            let recipeWriteResult =
                                match recipeUsed with
                                | Some recipe -> writeRecipeBundleExtras outDir recipe resolved
                                | None -> Ok None

                            match recipeWriteResult with
                            | Error msg -> 1, $"{cmd}: {msg}\n"
                            | Ok _ ->
                                let screensDir = Path.Combine(outDir, "screens")
                                Directory.CreateDirectory screensDir |> ignore

                                let previewHtml =
                                    Fuaran.UI.Design.Bundle.renderPreviewDocument
                                        $"{resolved.Meta.Name} — Analytical Preview"
                                        legacyTheme
                                        (Some manifest)
                                        brandCss
                                        "../fuaran-reference.css"
                                        (analyticalPreviewScreen resolved)

                                writeUtf8 (Path.Combine(screensDir, "analytical-preview.html")) previewHtml

                                0,
                                $"colour-designer preview: {bundle.Cards.Length} cards + analytical screen -> {outDir}\n{bundle.ContentHash}\n"
                        | findings ->
                            let lines = findings |> List.map (fun f -> $"  {f}\n") |> String.concat ""

                            1,
                            "colour-designer preview: the bundle fails its checks; nothing written.\n"
                            + lines
                    with
                    | :? ArgumentException as e -> 2, $"{cmd}: {e.Message}\n"
                    | :? InvalidOperationException as e -> 2, $"{cmd}: {e.Message}\n"

/// Phase 2778 (D103) — `fuaran verify <recipe.json>` (also reachable as
/// `fuaran recipe verify <recipe.json>`): decode a `FuaranRecipeV1` document,
/// re-evaluate its pipeline over its disclosed source rows with the reference
/// evaluator, and report typed failures naming `source`, `pipeline`, `result`,
/// or `stamp` (plus `undisclosed-source` and `invalid-format`).
let verify (args: string list) : int * string =
    let cmd = "verify"
    let knownFlagsWithValue = [ "--spec-hash"; "--tree"; "--node" ]

    if hasFlag "--help" args || hasFlag "-h" args then
        0, "Usage:\n  fuaran verify <recipe.json> [--spec-hash <sha256:...>] [--tree <tree.json> [--node <id>]]\n"
    else
        let rec unknownFlag (items: string list) =
            match items with
            | [] -> None
            | a :: v :: rest when List.contains a knownFlagsWithValue ->
                if (v: string).StartsWith "--" then
                    Some $"flag '{a}' requires a value."
                else
                    unknownFlag rest
            | a :: [] when List.contains a knownFlagsWithValue -> Some $"flag '{a}' requires a value."
            | a :: _ when a.StartsWith "-" -> Some $"unknown option '{a}'."
            | _ :: rest -> unknownFlag rest

        match unknownFlag args with
        | Some msg -> 2, $"{cmd}: {msg}\n"
        | None ->
            match positionals knownFlagsWithValue args with
            | [] -> 2, $"{cmd}: a recipe file is required.\n"
            | _ :: _ :: _ -> 2, $"{cmd}: expected one recipe file path.\n"
            | [ recipePath ] ->
                let specHashOpt = flagValue "--spec-hash" args
                let treeOpt = flagValue "--tree" args
                let nodeOpt = flagValue "--node" args

                if specHashOpt.IsSome && treeOpt.IsSome then
                    2, $"{cmd}: specify at most one of --spec-hash or --tree.\n"
                elif nodeOpt.IsSome && treeOpt.IsNone then
                    2, $"{cmd}: --node requires --tree <tree.json>.\n"
                else
                    let expectedSpecHashResult =
                        match specHashOpt, treeOpt with
                        | Some h, None -> Ok(Some h)
                        | None, None -> Ok None
                        | _, Some treePath ->
                            readBoundedJsonFile cmd "--tree" treePath
                            |> Result.bind (fun treeJson ->
                                match JsonDecode.decodeNodeObj treeJson with
                                | Error e ->
                                    Error(2, $"{cmd}: invalid --tree JSON ({e.Code} at {e.Path}: {e.Message})\n")
                                | Ok root ->
                                    let rec allNodes (n: Node<obj>) =
                                        n :: (NodeChildren.slots n |> List.collect (fun s -> allNodes s.Node))

                                    let nodes = allNodes root

                                    let isFigure (n: Node<obj>) =
                                        match n.Kind with
                                        | NodeKind.Chart _
                                        | NodeKind.DataGrid _ -> true
                                        | _ -> false

                                    match nodeOpt with
                                    | Some targetId ->
                                        match nodes |> List.tryFind (fun n -> n.Id = targetId) with
                                        | None ->
                                            Error(2, $"{cmd}: node '{targetId}' was not found in '{treePath}'.\n")
                                        | Some found when not (isFigure found) ->
                                            Error(2, $"{cmd}: node '{targetId}' is not a Chart or DataGrid figure.\n")
                                        | Some found -> Ok(Some(Recipe.nodeKindSpecHash found.Kind))
                                    | None ->
                                        match nodes |> List.filter isFigure with
                                        | [ single ] -> Ok(Some(Recipe.nodeKindSpecHash single.Kind))
                                        | [] -> Error(2, $"{cmd}: '{treePath}' holds no Chart or DataGrid figure.\n")
                                        | many ->
                                            let ids = many |> List.map _.Id |> String.concat ", "

                                            Error(
                                                2,
                                                $"{cmd}: '{treePath}' holds multiple figures ({ids}); pass --node <id>.\n"
                                            ))

                    match expectedSpecHashResult, readBoundedJsonFile cmd "recipe" recipePath with
                    | Error err, _
                    | _, Error err -> err
                    | Ok expectedSpecHash, Ok recipeJson ->
                        match RecipeEval.verifyTextAgainst expectedSpecHash recipeJson with
                        | Ok verified ->
                            let rows = Fuaran.Core.Table.rowCount verified.Result

                            0,
                            $"verified ({Recipe.documentType}): {verified.Pipeline.Length} step(s), {rows} result row(s), specHash={verified.Stamp.SpecHash}\n"
                        | Error failure ->
                            1,
                            $"verify failed [{Recipe.RecipeFailure.kind failure}]: {Recipe.RecipeFailure.describe failure}\n"

/// Dispatch an argv list to (exitCode, output).
let dispatch (argv: string list) : int * string =
    match argv with
    | "generate" :: rest -> generate rest
    | "validate" :: rest -> validate rest
    | "verify" :: rest -> verify rest
    | "scaffold" :: "form" :: rest -> scaffoldForm rest
    | "scaffold" :: rest -> scaffold rest
    | "recipe" :: "verify" :: rest -> verify rest
    | "recipe" :: rest -> recipe rest
    | "refusal-report" :: rest -> refusalReport rest
    | "design-system" :: "export" :: rest -> designSystemExport rest
    | "colour-designer" :: "compile" :: rest -> colourDesignerCompile rest
    | "colour-designer" :: "verify" :: rest -> colourDesignerVerify rest
    | "colour-designer" :: "preview" :: rest -> colourDesignerPreview rest
    | "colour-designer" :: []
    | "colour-designer" :: "help" :: _
    | "colour-designer" :: "--help" :: _
    | "colour-designer" :: "-h" :: _ -> 0, colourDesignerUsage + "\n"
    | "colour-designer" :: other :: _ ->
        2, $"unknown colour-designer subcommand \"{other}\".\n\n{colourDesignerUsage}\n"
    | []
    | "help" :: _
    | "--help" :: _
    | "-h" :: _ -> 0, usage + "\n"
    | other :: _ -> 2, $"unknown command \"{other}\".\n\n{usage}\n"
