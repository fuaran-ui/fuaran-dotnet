module Fuaran.UI.Renderer.BindingResolver

// ============================================================================
//  Fuaran — binding resolution (§4b Binding<'T>, §4c idioms lines 591–602)
//
//  Resolves a typed `Binding<'T>` to its current `'T` value.  Authors write
//  `binding.query "totalRevenue" _.amount` and the renderer must produce a
//  current `float` to feed the Metric.  This file is the typed surface; the
//  data sources (query result cache, module state store, filter / selection
//  registry) live consumer-side and are passed in via `BindingSources`.
//
//  Session 3a scope: `Static`, `State`, and a stub `Query` that pulls from a
//  caller-supplied `Map<string, obj>`.  `Selection` and `Filter` need the
//  renderer to track which nodes have selections / filters active — that's
//  session 3b once the renderer has a runtime registry.  `Computed` is the
//  F#-only escape that doesn't serialise; sessions 3+ leave it best-effort.
//
//  Per-Defect (2) note: `Binding.Query` / `Binding.Selection` carry obj-erased
//  accessors at the tree level.  The resolver unboxes the captured value back
//  to `'T` via the stored closure.  Authors never see the obj boundary.
// ============================================================================

open Fuaran.UI.Types
open Fuaran.Core
open Fuaran.Compute

// This module lives at the typed-tree's obj-erasure boundary: a `Binding<'T>`
// resolves through boxed `obj` cells, and `null` is a first-class value there
// (an absent query result, a `Cell.Null`, a JSON null). The `isNull` tests and
// `null` match arms below are therefore load-bearing, and F# 10's nullness
// checker rejects them on a bare `obj` (FS3261). The project-wide
// `<Nullable>disable</Nullable>` does not travel under Fable — there the ENTRY
// project's setting governs the whole source graph — so the suppression is
// file-scoped here, per the obj-erasure `#nowarn` precedents in
// Fuaran.UI/Types.fs (`module Binding`) and Fuaran.fs. See `Sanitize.fs`.
#nowarn "3261"

/// The default `II18nResolver`. Pass-through identity:
/// returns the debug placeholder `[i18n:<key>]` for every key so missing
/// translations stay visually loud in dev. Apps wire a real resolver
/// (a platform host's i18n resolver, or a hand-rolled
/// gettext / ICU / template-string resolver) by replacing
/// `BindingSources.I18nResolver`.
///
/// Phase 213: the value itself moved to `Fuaran.UI.BindingSources` alongside
/// the record whose default it is; this is a re-export so
/// `BindingResolver.passthroughI18nResolver` keeps resolving for every
/// consumer that names it.
let passthroughI18nResolver: II18nResolver =
    Fuaran.UI.BindingSources.passthroughI18nResolver

// ─── Pure Fable-portable i18n template formatting & pseudo-localisation (Phase 3351) ───

let private isAsciiWs (c: char) : bool =
    c = ' ' || c = '\t' || c = '\r' || c = '\n'

let private findMatchingBrace (s: string) (openIdx: int) : int =
    let len = s.Length
    let mutable depth = 0
    let mutable i = openIdx
    let mutable found = -1

    while i < len && found < 0 do
        let c = s.[i]

        if c = '{' then
            depth <- depth + 1
        elif c = '}' then
            depth <- depth - 1

            if depth = 0 then
                found <- i

        i <- i + 1

    found

let private tryParseAsciiNumber (raw: string) : float option =
    let len = raw.Length
    let mutable startIdx = 0
    let mutable endIdx = len

    while startIdx < endIdx && isAsciiWs raw.[startIdx] do
        startIdx <- startIdx + 1

    while endIdx > startIdx && isAsciiWs raw.[endIdx - 1] do
        endIdx <- endIdx - 1

    if startIdx >= endIdx then
        None
    else
        let mutable i = startIdx

        if raw.[i] = '+' || raw.[i] = '-' then
            i <- i + 1

        let intStart = i

        while i < endIdx && raw.[i] >= '0' && raw.[i] <= '9' do
            i <- i + 1

        if i = intStart then
            None
        else
            let mutable ok = true

            if i < endIdx then
                if raw.[i] = '.' then
                    i <- i + 1
                    let fracStart = i

                    while i < endIdx && raw.[i] >= '0' && raw.[i] <= '9' do
                        i <- i + 1

                    if i = fracStart || i <> endIdx then
                        ok <- false
                else
                    ok <- false

            if not ok then
                None
            else
                let slice = raw.Substring(startIdx, endIdx - startIdx)
#if FABLE_COMPILER
                let v = float slice
#else
                let v =
                    System.Double.Parse(slice, System.Globalization.CultureInfo.InvariantCulture)
#endif
                if System.Double.IsNaN v || System.Double.IsInfinity v then
                    None
                else
                    Some(if v = 0.0 then 0.0 else v)

let private formatNumberInvariant (n: float) : string =
    let v = if n = 0.0 then 0.0 else n
#if FABLE_COMPILER
    if System.Double.IsNaN v || System.Double.IsInfinity v then
        ""
    else
        string v
#else
    if System.Double.IsNaN v || System.Double.IsInfinity v then
        ""
    else
        v.ToString("G15", System.Globalization.CultureInfo.InvariantCulture)
#endif

let private i18nArgObjToString (v: obj) : string =
    if isNull v then
        ""
    else
        match v with
        | :? string as s -> s
        | :? bool as b -> if b then "true" else "false"
        | :? int as i -> string i
        | :? int64 as i -> string i
        | :? float as f -> formatNumberInvariant f
        | :? float32 as f -> formatNumberInvariant (float f)
#if !FABLE_COMPILER
        | :? decimal as d -> d.ToString(System.Globalization.CultureInfo.InvariantCulture)
#endif
        | other -> string other

let private tryExtractPluralNumber (v: obj) : float option =
    if isNull v then
        None
    else
        match v with
        | :? int as i -> Some(float i)
        | :? int64 as i -> Some(float i)
        | :? float as f ->
            if System.Double.IsNaN f || System.Double.IsInfinity f then
                None
            else
                Some(if f = 0.0 then 0.0 else f)
        | :? float32 as f ->
            let d = float f

            if System.Double.IsNaN d || System.Double.IsInfinity d then
                None
            else
                Some(if d = 0.0 then 0.0 else d)
#if !FABLE_COMPILER
        | :? decimal as d -> Some(float d)
#endif
        | :? string as s -> tryParseAsciiNumber s
        | _ -> None

let private tryParseStructuredBlock (inner: string) : (string * string * (string * string) list) option =
    let len = inner.Length
    let mutable comma1 = -1
    let mutable comma2 = -1
    let mutable depth = 0
    let mutable i = 0

    while i < len && comma2 < 0 do
        let c = inner.[i]

        if c = '{' then
            depth <- depth + 1
        elif c = '}' then
            depth <- depth - 1
        elif c = ',' && depth = 0 then
            if comma1 < 0 then comma1 <- i else comma2 <- i

        i <- i + 1

    if comma1 < 0 || comma2 < 0 then
        None
    else
        let argName = inner.Substring(0, comma1).Trim()
        let kind = inner.Substring(comma1 + 1, comma2 - comma1 - 1).Trim()

        if argName.Length = 0 || (kind <> "plural" && kind <> "select") then
            None
        else
            let rest = inner.Substring(comma2 + 1)
            let rlen = rest.Length
            let mutable p = 0
            let mutable malformed = false
            let branches = ResizeArray<string * string>()

            while p < rlen && not malformed do
                while p < rlen && isAsciiWs rest.[p] do
                    p <- p + 1

                if p < rlen then
                    let selStart = p

                    while p < rlen && not (isAsciiWs rest.[p]) && rest.[p] <> '{' && rest.[p] <> '}' do
                        p <- p + 1

                    let selector = rest.Substring(selStart, p - selStart)

                    while p < rlen && isAsciiWs rest.[p] do
                        p <- p + 1

                    if selector.Length = 0 || p >= rlen || rest.[p] <> '{' then
                        malformed <- true
                    else
                        let closeIdx = findMatchingBrace rest p

                        if closeIdx < 0 then
                            malformed <- true
                        else
                            let body = rest.Substring(p + 1, closeIdx - p - 1)
                            branches.Add(selector, body)
                            p <- closeIdx + 1

            if malformed || branches.Count = 0 then
                None
            else
                Some(argName, kind, branches |> Seq.toList)

let private selectPluralBranch (nOpt: float option) (branches: (string * string) list) : string =
    let tryFindSelector (target: string) =
        branches |> List.tryFind (fun (sel, _) -> sel = target) |> Option.map snd

    let exactMatch =
        match nOpt with
        | Some n ->
            branches
            |> List.tryFind (fun (sel, _) ->
                if sel.Length > 1 && sel.[0] = '=' then
                    match tryParseAsciiNumber (sel.Substring(1)) with
                    | Some k -> k = n
                    | None -> false
                else
                    false)
            |> Option.map snd
        | None -> None

    match exactMatch with
    | Some body -> body
    | None ->
        let candidates =
            match nOpt with
            | Some n ->
                let absN = abs n

                if System.Math.Floor absN = absN then
                    if absN = 0.0 then [ "zero"; "other" ]
                    elif absN = 1.0 then [ "one"; "other" ]
                    elif absN = 2.0 then [ "two"; "few"; "other" ]
                    elif absN >= 3.0 && absN <= 4.0 then [ "few"; "other" ]
                    else [ "many"; "other" ]
                else
                    [ "other" ]
            | None -> [ "other" ]

        match candidates |> List.tryPick tryFindSelector with
        | Some body -> body
        | None ->
            match List.tryLast branches with
            | Some(_, body) -> body
            | None -> ""

let private selectChoiceBranch (sel: string) (branches: (string * string) list) : string =
    match branches |> List.tryFind (fun (k, _) -> k = sel) with
    | Some(_, body) -> body
    | None ->
        match branches |> List.tryFind (fun (k, _) -> k = "other") with
        | Some(_, body) -> body
        | None ->
            match List.tryLast branches with
            | Some(_, body) -> body
            | None -> ""

let rec private formatI18nTemplateInner
    (template: string)
    (argsOpt: Map<string, obj> option)
    (pluralNumberOpt: string option)
    : string =
    let sb = System.Text.StringBuilder(template.Length)
    let len = template.Length
    let mutable i = 0

    while i < len do
        let c = template.[i]

        if c = '#' then
            match pluralNumberOpt with
            | Some numStr -> sb.Append(numStr) |> ignore
            | None -> sb.Append('#') |> ignore

            i <- i + 1
        elif c = '{' then
            let closeIdx = findMatchingBrace template i

            if closeIdx < 0 then
                sb.Append('{') |> ignore
                i <- i + 1
            else
                let inner = template.Substring(i + 1, closeIdx - i - 1)

                match tryParseStructuredBlock inner with
                | Some(argName, "plural", branches) ->
                    let rawOpt = argsOpt |> Option.bind (Map.tryFind argName)
                    let nOpt = rawOpt |> Option.bind tryExtractPluralNumber

                    let numStr =
                        match nOpt with
                        | Some n -> formatNumberInvariant n
                        | None -> rawOpt |> Option.map i18nArgObjToString |> Option.defaultValue ""

                    let chosen = selectPluralBranch nOpt branches
                    sb.Append(formatI18nTemplateInner chosen argsOpt (Some numStr)) |> ignore
                | Some(argName, "select", branches) ->
                    let rawOpt = argsOpt |> Option.bind (Map.tryFind argName)
                    let sel = rawOpt |> Option.map i18nArgObjToString |> Option.defaultValue ""
                    let chosen = selectChoiceBranch sel branches
                    sb.Append(formatI18nTemplateInner chosen argsOpt pluralNumberOpt) |> ignore
                | Some _
                | None ->
                    let rawOpt =
                        if inner.IndexOf(',') < 0 then
                            argsOpt |> Option.bind (Map.tryFind inner)
                        else
                            None

                    match rawOpt with
                    | Some v -> sb.Append(i18nArgObjToString v) |> ignore
                    | None ->
                        sb.Append('{') |> ignore
                        sb.Append(inner) |> ignore
                        sb.Append('}') |> ignore

                i <- closeIdx + 1
        else
            sb.Append(c) |> ignore
            i <- i + 1

    sb.ToString()

/// Format an i18n template string with flat `{argName}` placeholders,
/// lightweight ICU-subset `{arg, plural, =0 {...} zero {...} one {...} two {...} few {...} many {...} other {...}}`
/// (with `#` number substitution), and `{arg, select, case {...} other {...}}`
/// blocks. Pure and Fable-portable; 100% backward-compatible with flat `{argName}` templates.
let formatI18nTemplate (template: string) (argsOpt: Map<string, obj> option) : string =
    formatI18nTemplateInner template argsOpt None

let private accentChar (c: char) : char =
    match c with
    | 'A' -> '\u00C5'
    | 'B' -> '\u00DF'
    | 'C' -> '\u00C7'
    | 'D' -> '\u00D0'
    | 'E' -> '\u00C9'
    | 'F' -> '\u0191'
    | 'G' -> '\u011C'
    | 'H' -> '\u0124'
    | 'I' -> '\u00CE'
    | 'J' -> '\u0134'
    | 'K' -> '\u0136'
    | 'L' -> '\u013B'
    | 'M' -> '\u1E40'
    | 'N' -> '\u00D1'
    | 'O' -> '\u00D6'
    | 'P' -> '\u00DE'
    | 'Q' -> '\u01EA'
    | 'R' -> '\u0154'
    | 'S' -> '\u0160'
    | 'T' -> '\u0162'
    | 'U' -> '\u00DB'
    | 'V' -> '\u1E7C'
    | 'W' -> '\u0174'
    | 'X' -> '\u1E8C'
    | 'Y' -> '\u00DD'
    | 'Z' -> '\u017D'
    | 'a' -> '\u00E5'
    | 'b' -> '\u0180'
    | 'c' -> '\u00E7'
    | 'd' -> '\u00F0'
    | 'e' -> '\u00E9'
    | 'f' -> '\u0192'
    | 'g' -> '\u011D'
    | 'h' -> '\u0125'
    | 'i' -> '\u00EE'
    | 'j' -> '\u0135'
    | 'k' -> '\u0137'
    | 'l' -> '\u013C'
    | 'm' -> '\u1E41'
    | 'n' -> '\u00F1'
    | 'o' -> '\u00F6'
    | 'p' -> '\u00FE'
    | 'q' -> '\u01EB'
    | 'r' -> '\u0155'
    | 's' -> '\u0161'
    | 't' -> '\u0163'
    | 'u' -> '\u00FB'
    | 'v' -> '\u1E7D'
    | 'w' -> '\u0175'
    | 'x' -> '\u1E8D'
    | 'y' -> '\u00FD'
    | 'z' -> '\u017E'
    | other -> other

let private makeExpansionFiller (padLen: int) : string =
    let sb = System.Text.StringBuilder(padLen)

    for k = 0 to padLen - 1 do
        if k > 0 && k < padLen - 1 && k % 5 = 0 then
            sb.Append(' ') |> ignore
        else
            sb.Append('~') |> ignore

    sb.ToString()

let rec private pseudoLocalizeInner (inPlural: bool) (s: string) : string * int =
    let sb = System.Text.StringBuilder(s.Length)
    let len = s.Length
    let mutable litLen = 0
    let mutable i = 0

    while i < len do
        let c = s.[i]

        if c = '{' then
            let closeIdx = findMatchingBrace s i

            if closeIdx < 0 then
                sb.Append('{') |> ignore
                litLen <- litLen + 1
                i <- i + 1
            else
                let inner = s.Substring(i + 1, closeIdx - i - 1)

                match tryParseStructuredBlock inner with
                | Some(argName, kind, branches) ->
                    sb.Append('{') |> ignore
                    sb.Append(argName) |> ignore
                    sb.Append(", ") |> ignore
                    sb.Append(kind) |> ignore
                    sb.Append(',') |> ignore
                    let mutable maxBranchLen = 0
                    let childInPlural = kind = "plural"

                    for (sel, body) in branches do
                        let bText, bLen = pseudoLocalizeInner childInPlural body

                        if bLen > maxBranchLen then
                            maxBranchLen <- bLen

                        sb.Append(' ') |> ignore
                        sb.Append(sel) |> ignore
                        sb.Append(" {") |> ignore
                        sb.Append(bText) |> ignore
                        sb.Append('}') |> ignore

                    sb.Append('}') |> ignore
                    litLen <- litLen + maxBranchLen
                | None ->
                    sb.Append('{') |> ignore
                    sb.Append(inner) |> ignore
                    sb.Append('}') |> ignore

                i <- closeIdx + 1
        elif inPlural && c = '#' then
            sb.Append('#') |> ignore
            litLen <- litLen + 1
            i <- i + 1
        else
            sb.Append(accentChar c) |> ignore
            litLen <- litLen + 1
            i <- i + 1

    sb.ToString(), litLen

/// Pseudo-localise a template string with accented Latin characters, ~35% length
/// expansion, and `[... !]` truncation/clipping markers while preserving `{arg}`,
/// `#`, and `{arg, plural/select, ...}` placeholder syntax intact.
let pseudoLocalize (text: string) : string =
    let accented, litLen = pseudoLocalizeInner false text

    if litLen = 0 then
        "[" + accented + " !]"
    else
        let padLen = max 1 ((litLen * 35 + 99) / 100)
        "[" + accented + " " + makeExpansionFiller padLen + " !]"

/// Pseudo-RTL localise a template string by wrapping the expanded pseudo-localised
/// segment in Unicode bidirectional RTL isolate markers (`U+2067` RLI ... `U+2069` PDI).
let pseudoLocalizeRtl (text: string) : string =
    "\u2067" + pseudoLocalize text + "\u2069"

/// Build an `II18nResolver` that consults a `Map<string, string>` catalog
/// and formats `{argName}`, `{arg, plural, ...}`, and `{arg, select, ...}`
/// templates with values from the args map. Missing keys fall through
/// to the `[i18n:<key>]` debug shape.
let makeI18nResolver (catalog: Map<string, string>) : II18nResolver =
    { new II18nResolver with
        member _.Resolve(key, argsOpt) =
            match Map.tryFind key catalog with
            | Some template -> formatI18nTemplate template argsOpt
            | None -> sprintf "[i18n:%s]" key }

/// Build a pure Fable-portable pseudo-localisation `II18nResolver` over a catalog.
/// Accents literal text, applies ~35% length expansion, and wraps each segment in
/// `[... !]` markers while preserving `{arg}` and plural/select placeholders intact
/// before argument substitution. Missing keys fall through to `[i18n:<key>]`.
let pseudoI18nResolver (catalog: Map<string, string>) : II18nResolver =
    { new II18nResolver with
        member _.Resolve(key, argsOpt) =
            match Map.tryFind key catalog with
            | Some template -> formatI18nTemplate (pseudoLocalize template) argsOpt
            | None -> sprintf "[i18n:%s]" key }

/// Build a pure Fable-portable pseudo-RTL `II18nResolver` over a catalog.
/// Wraps each pseudo-localised expanded segment in Unicode RTL directional isolates
/// (`U+2067` RLI ... `U+2069` PDI) while preserving placeholders intact. Missing
/// keys fall through to `[i18n:<key>]`.
let pseudoRtlI18nResolver (catalog: Map<string, string>) : II18nResolver =
    { new II18nResolver with
        member _.Resolve(key, argsOpt) =
            match Map.tryFind key catalog with
            | Some template -> formatI18nTemplate (pseudoLocalizeRtl template) argsOpt
            | None -> sprintf "[i18n:%s]" key }

/// Data sources the renderer consults when it encounters a binding.
/// Consumers (consumer apps, a future AI consumer) provide
/// their own implementation; session 3a ships only the in-memory variant.
///
/// Phase 213: the record itself was PROMOTED to `Fuaran.UI` (data-only,
/// FSharp.Core only) so the renderer and `Fuaran.UI.AiTools` reference one
/// field set rather than two hand-duplicated ones — the duplication that had
/// already dropped `Locale` from the introspection probe. This abbreviation is
/// deliberate rather than a rename: `BindingResolver.BindingSources` is the
/// spelling every consumer annotates with, so the promotion is source- and
/// binary-compatible. Resolver logic stays here; ADD A FIELD in `Fuaran.UI`.
type BindingSources = Fuaran.UI.BindingSources

/// The empty `BindingSources` — useful for tests and for the renderer
/// scaffolding before consumer data plumbing lands. Re-exported from
/// `Fuaran.UI.BindingSources.empty` (Phase 213) so every
/// `BindingResolver.empty` call site is untouched.
let empty: BindingSources = Fuaran.UI.BindingSources.empty

// ─── Phase 3359 (D110) — injectable compute-evaluator seam ─────────────────────
//
// `Fuaran.UI.Renderer.Core` depends only on `Fuaran.UI` and the Compute algebra
// and delta types kept by Phase 2539. Direct calls to `Fuaran.Compute.DataFrame`
// evaluator entry points (`prepare`, `toTable`, `evalPrepared`,
// `evalPipelineWithInEnv`) are routed through `IComputeEvaluator` so Fable
// client entry chunks that evaluate no `Binding.Transform` or `Binding.Expr`
// carry zero evaluator bytes.
//
// Resolution order for a `BindingSources` value:
//   1. Per-`BindingSources` override installed via `withComputeEvaluator`
//      (held in a weak table keyed on `BindingSources` object identity and
//      propagated across internal record clones).
//   2. Process-default evaluator installed via `registerComputeEvaluator`
//      (pre-wired synchronously on `.NET` under `#if !FABLE_COMPILER`, and
//      installed on demand by `Fuaran.UI.Renderer.ComputeHost` under Fable).

/// Injectable compute-evaluator witness (Phase 3359, D110).
type IComputeEvaluator =
    /// Prepare a `Table` once for repeated pipeline evaluations (`DataFrame.prepare`).
    abstract Prepare: table: Fuaran.Core.Table -> Fuaran.Compute.Prepared
    /// Project a `Prepared` source back to its underlying `Table` (`DataFrame.toTable`).
    abstract ToTable: prepared: Fuaran.Compute.Prepared -> Fuaran.Core.Table

    /// Evaluate `pipeline` over a `Prepared` source with `resolve` and scalar `env`.
    abstract EvalPrepared:
        resolve: (string -> Result<Fuaran.Core.Table, Fuaran.Compute.EvalError>) *
        env: Map<string, Fuaran.Core.Cell> *
        pipeline: Fuaran.Compute.Transform list *
        prepared: Fuaran.Compute.Prepared ->
            Result<Fuaran.Core.Table, Fuaran.Compute.EvalError>

    /// Evaluate `pipeline` over a `Table` with `resolve` and scalar `env`.
    abstract EvalPipeline:
        resolve: (string -> Result<Fuaran.Core.Table, Fuaran.Compute.EvalError>) *
        env: Map<string, Fuaran.Core.Cell> *
        pipeline: Fuaran.Compute.Transform list *
        input: Fuaran.Core.Table ->
            Result<Fuaran.Core.Table, Fuaran.Compute.EvalError>

    /// Format an `EvalError` identically to `DataFrame.errorString`.
    abstract FormatError: error: Fuaran.Compute.EvalError -> string

/// Adapt an [[IComputeEvaluator]] to `Fuaran.UI.Derivation.PipelineEvaluator`
/// for `Derivation.traceWith` and `Recipe.*With`.
let pipelineEvaluatorOf (evaluator: IComputeEvaluator) : Fuaran.UI.Derivation.PipelineEvaluator =
    fun resolve env pipeline input ->
        evaluator.EvalPipeline(resolve, env, pipeline, input)
        |> Result.mapError evaluator.FormatError

[<Literal>]
let private noComputeEvaluatorMessage =
    "No compute evaluator is registered (install one via BindingResolver.registerComputeEvaluator, BindingResolver.withComputeEvaluator, or Fuaran.UI.Renderer.ComputeHost)"

#if !FABLE_COMPILER
/// The synchronous reference compute evaluator on `.NET`, backed by
/// `Fuaran.Compute.DataFrame` (Phase 3359). Excluded under `#if FABLE_COMPILER`
/// so browser client bundles emit zero static `DataFrame.fs.js` imports.
let defaultComputeEvaluator: IComputeEvaluator =
    { new IComputeEvaluator with
        member _.Prepare(table) = Fuaran.Compute.DataFrame.prepare table

        member _.ToTable(prepared) =
            Fuaran.Compute.DataFrame.toTable prepared

        member _.EvalPrepared(resolve, env, pipeline, prepared) =
            Fuaran.Compute.DataFrame.evalPrepared resolve env pipeline prepared

        member _.EvalPipeline(resolve, env, pipeline, input) =
            Fuaran.Compute.DataFrame.evalPipelineWithInEnv resolve env pipeline input

        member _.FormatError(error) =
            Fuaran.Compute.DataFrame.errorString error }

let mutable private processComputeEvaluator: IComputeEvaluator option =
    Some defaultComputeEvaluator

let private sourcesEvaluators =
    System.Runtime.CompilerServices.ConditionalWeakTable<BindingSources, IComputeEvaluator>()

let private trySourcesEvaluator (sources: BindingSources) : IComputeEvaluator option =
    match sourcesEvaluators.TryGetValue sources with
    | true, evaluator -> Some evaluator
    | _ -> None

let private setSourcesEvaluator (sources: BindingSources) (evaluator: IComputeEvaluator) : unit =
    sourcesEvaluators.AddOrUpdate(sources, evaluator)
#else
let mutable private processComputeEvaluator: IComputeEvaluator option = None

[<Fable.Core.Emit("new WeakMap()")>]
let private newEvalWeakMap () : obj = Fable.Core.Util.jsNative

[<Fable.Core.Emit("($0.get($1) ?? null)")>]
let private evalWeakGet (_map: obj) (_key: obj) : obj = Fable.Core.Util.jsNative

[<Fable.Core.Emit("$0.set($1, $2)")>]
let private evalWeakSet (_map: obj) (_key: obj) (_value: obj) : unit = Fable.Core.Util.jsNative

let private sourcesEvaluators: obj = newEvalWeakMap ()

let private trySourcesEvaluator (sources: BindingSources) : IComputeEvaluator option =
    let held = evalWeakGet sourcesEvaluators (box sources)

    if isNull held then
        None
    else
        Some(unbox<IComputeEvaluator> held)

let private setSourcesEvaluator (sources: BindingSources) (evaluator: IComputeEvaluator) : unit =
    evalWeakSet sourcesEvaluators (box sources) (box evaluator)
#endif

/// Register the process-default [[IComputeEvaluator]] (Phase 3359).
let registerComputeEvaluator (evaluator: IComputeEvaluator) : unit =
    processComputeEvaluator <- Some evaluator

/// Clear the process-default [[IComputeEvaluator]] (Phase 3359). Primarily for
/// tests verifying absent-evaluator behaviour or browser lazy loading.
let clearComputeEvaluator () : unit = processComputeEvaluator <- None

/// Inspect the currently registered process-default [[IComputeEvaluator]].
let currentComputeEvaluator () : IComputeEvaluator option = processComputeEvaluator

#if !FABLE_COMPILER
/// Restore the `.NET` synchronous default [[IComputeEvaluator]].
let resetComputeEvaluator () : unit =
    processComputeEvaluator <- Some defaultComputeEvaluator
#endif

/// Return a `BindingSources` clone bound to a specific [[IComputeEvaluator]],
/// overriding the process default for resolutions over those sources (Phase 3359).
let withComputeEvaluator (evaluator: IComputeEvaluator) (sources: BindingSources) : BindingSources =
    let cloned = { sources with State = sources.State }
    setSourcesEvaluator cloned evaluator
    cloned

/// Resolve the active [[IComputeEvaluator]] for `sources` (per-`BindingSources`
/// override first, then process default).
let tryComputeEvaluatorOf (sources: BindingSources) : IComputeEvaluator option =
    match trySourcesEvaluator sources with
    | Some _ as overridden -> overridden
    | None -> processComputeEvaluator

/// Propagate any per-`BindingSources` evaluator override from `from` onto
/// `into` when an internal pass clones the record.
let internal propagateComputeEvaluator (from: BindingSources) (into: BindingSources) : BindingSources =
    if not (obj.ReferenceEquals(from, into)) then
        match trySourcesEvaluator from with
        | Some evaluator -> setSourcesEvaluator into evaluator
        | None -> ()

    into

// Demand tracking between `BindingResolver` and `Fuaran.UI.Renderer.ComputeHost`:
// when a browser host has armed the lazy dynamic-import loader and a render
// encounters a `Binding.Transform` or `Binding.Expr` with no evaluator available,
// resolution reports `NotResolved` (preventing false `RenderFailureTelemetry`)
// and records demand so `Render.fs` wraps that node in a pending boundary that
// triggers the dynamic `import()` once and re-renders on arrival.
let mutable private asyncComputeLoaderAvailable = false
let mutable private computeDemandHit = false

let internal setAsyncComputeLoaderAvailable (available: bool) : unit =
    asyncComputeLoaderAvailable <- available

let internal isAsyncComputeLoaderAvailable () : bool = asyncComputeLoaderAvailable

let internal beginComputeDemandScope () : bool =
    let saved = computeDemandHit
    computeDemandHit <- false
    saved

let internal endComputeDemandScope (saved: bool) : bool =
    let hit = computeDemandHit
    computeDemandHit <- saved
    hit

let private markComputeEvaluatorNeeded () : unit = computeDemandHit <- true

/// Phase 3368 — the `Fuaran.UI.Derivation.PipelineEvaluator` a host hands to
/// `PageDocument.project` and `PageDocument.reResolve` alongside [[resultRows]]
/// when evaluating over `sources`. Routes through the active [[IComputeEvaluator]]
/// (`tryComputeEvaluatorOf`: per-`BindingSources` override first, then process
/// default — pre-wired synchronously on `.NET` and SSR, and installed via
/// `ComputeHost.preload` or `ComputeHost.register` under Fable), keeping zero
/// static evaluator imports in `Fuaran.UI` and `Fuaran.UI.Renderer.Core`.
let pagePipelineEvaluatorFor (sources: BindingSources) : Fuaran.UI.Derivation.PipelineEvaluator =
    fun resolve env pipeline input ->
        match tryComputeEvaluatorOf sources with
        | Some evaluator -> pipelineEvaluatorOf evaluator resolve env pipeline input
        | None ->
            markComputeEvaluatorNeeded ()
            Error noComputeEvaluatorMessage

/// Phase 3368 — process-default `Fuaran.UI.Derivation.PipelineEvaluator` for
/// `PageDocument.project` and `PageDocument.reResolve` callers not holding a
/// per-`BindingSources` evaluator override.
let pagePipelineEvaluator: Fuaran.UI.Derivation.PipelineEvaluator =
    fun resolve env pipeline input ->
        match currentComputeEvaluator () with
        | Some evaluator -> pipelineEvaluatorOf evaluator resolve env pipeline input
        | None ->
            markComputeEvaluatorNeeded ()
            Error noComputeEvaluatorMessage

type private ComputeEvalOutcome<'T> =
    | ComputeOk of 'T
    | ComputePending
    | ComputeFailed of string

// ─── Phase 2751 — the row delta of a live refresh, as a render hint ──────────
//
//  A session store's refresh of a live site is computed AGAINST a typed row
//  delta (`Fuaran.Compute.TableDelta`): the edits' own deltas composed, or the
//  store's diff of the held table against the new one. The store used it to
//  advance the primed state and handed the renderer the table alone, through
//  `ILiveTransformStore`, whose contract is the table and nothing else.
//
//  These marks are that delta read against the table the refresh PRODUCED, so
//  a renderer can mark what changed for one refresh. They are renderer-owned
//  semantics: no kind, field or wire byte, read only under
//  `RenderPolicy.RefreshMarking`.
//
//  Only a refresh the incremental seam RESTRICTED (`RowsRecomputed`,
//  `GroupsRecomputed`) carries marks. A refresh it declined (`FullRecompute`),
//  a reference-path one (no row identity, an unkeyable source), a first prime
//  and a reuse carry none: the delta did not decide what was recomputed, so it
//  is not evidence of what changed, and nothing here diffs to make up for it.

/// What one restricted live refresh changed, read against the table it produced.
type RefreshMarks =
    {
        /// The result rows, by POSITION in the produced table, the delta names as
        /// added or changed: a row is located by its identity column's key, so a
        /// result that does not carry that column locates none. A one-row result
        /// whose single group the refresh recomputed (`GroupsRecomputed`) is row 0.
        Rows: Set<int>
        /// The result columns the delta invalidates without naming rows.
        Columns: Set<string>
        /// How many source rows the delta names added, changed and removed — the
        /// counts the live region says.
        Added: int
        Changed: int
        Removed: int
    }

/// Builders over [[RefreshMarks]].
[<RequireQualifiedAccess>]
module RefreshMarks =

    /// The marks of one refresh: `None` unless the seam restricted it
    /// (`recompute`) against a row-set delta that names something.
    /// `identityColumn` is the column the delta's keys were minted over (the
    /// store's declaration); `result` is the table the refresh produced.
    let ofRefresh
        (identityColumn: string)
        (delta: Fuaran.Compute.TableDelta)
        (recompute: Fuaran.Compute.Recompute)
        (result: Fuaran.Core.Table)
        : RefreshMarks option =
        let restricted =
            match recompute with
            | Fuaran.Compute.RowsRecomputed _
            | Fuaran.Compute.GroupsRecomputed _ -> true
            | _ -> false

        match delta with
        | Fuaran.Compute.RowSet rs when restricted && identityColumn <> "" ->
            let count change =
                rs.Rows |> List.filter (fun (_, c) -> c = change) |> List.length

            let named =
                rs.Rows
                |> List.choose (fun (r, c) ->
                    match r, c with
                    | Fuaran.Compute.ByKey k, (Fuaran.Compute.RowAdded | Fuaran.Compute.RowChanged) -> Some k
                    | _ -> None)
                |> Set.ofList

            let resultRows = Fuaran.Core.Table.rowCount result
            let names = Fuaran.Core.Table.columnNames result

            let rows =
                if Set.isEmpty named then
                    Set.empty
                elif List.contains identityColumn names then
                    let idw = Fuaran.Compute.RowIdentity.byColumn identityColumn

                    [ 0 .. resultRows - 1 ]
                    |> List.filter (fun i ->
                        match idw.KeyOf result i with
                        | Some id -> Set.contains (idw.KeyString id) named
                        | None -> false)
                    |> Set.ofList
                else
                    match recompute with
                    | Fuaran.Compute.GroupsRecomputed(_, groups) when groups > 0 && resultRows = 1 -> Set.singleton 0
                    | _ -> Set.empty

            let marks =
                { Rows = rows
                  Columns =
                    rs.InvalidatedColumns
                    |> List.filter (fun c -> List.contains c names)
                    |> Set.ofList
                  Added = count Fuaran.Compute.RowAdded
                  Changed = count Fuaran.Compute.RowChanged
                  Removed = count Fuaran.Compute.RowRemoved }

            if marks.Added + marks.Changed + marks.Removed = 0 && Set.isEmpty marks.Columns then
                None
            else
                Some marks
        | _ -> None

    /// The sentence the live region says for a grid's refresh: the counts the
    /// delta names, or the invalidated columns when it names no rows.
    let describe (marks: RefreshMarks) : string =
        let part (n: int) (verb: string) =
            if n = 0 then None
            elif n = 1 then Some("1 row " + verb)
            else Some(string n + " rows " + verb)

        match
            [ part marks.Changed "changed"
              part marks.Added "added"
              part marks.Removed "removed" ]
            |> List.choose id
        with
        | [] -> "Updated: " + String.concat ", " (Set.toList marks.Columns)
        | parts -> "Updated: " + String.concat ", " parts

/// The optional half of a session-held live-Transform store that reports what
/// its last refresh of a site changed (Phase 2751). Declared here rather than on
/// `Fuaran.UI.ILiveTransformStore`, whose contract is the table alone and whose
/// every implementation would otherwise have to mint an account of work it may
/// not have done: a store that does not derive from this marks nothing.
///
/// An abstract CLASS rather than a second interface on purpose: the resolver
/// finds it by a type test on the store it was handed, and a type test against
/// an interface does not survive Fable, where it is a class test or nothing.
[<AbstractClass>]
type RefreshMarksStore() =
    inherit Fuaran.UI.PreparedLiveTransformStore()

    /// The marks of the most recent evaluation of `site`: `None` when it primed,
    /// reused, declined, or ran through the reference path.
    abstract LastRefresh: site: string -> RefreshMarks option

/// The evaluation budget one `Binding.Transform` / `Binding.Expr` may spend
/// (Phase 1532).
///
/// A decoded tree declares its own pipeline: `Join`, `Window`, `Pivot`, an
/// arbitrary chain of steps, over a source the tree also names. On the client
/// that pipeline is evaluated in the reader's browser on every render AND on
/// every store notification that touches its channel keys — so a tree that
/// arrived over the wire decided how much work the reader's machine does, per
/// keystroke, with nothing between the declaration and the evaluator.
///
/// A budget is the thing between them. It is deliberately measured in the two
/// quantities a tree DECLARES — rows in, steps in the pipeline — rather than in
/// wall-clock time: elapsed time is a property of the machine, so a
/// time-budgeted evaluator refuses different trees on a phone and a workstation
/// and no author can predict which. Rows and steps are the same numbers
/// everywhere, so a refusal is reproducible and an author can act on it.
type TransformBudget =
    {
        /// Rows admitted into the pipeline.
        MaxRows: int
        /// Steps in the pipeline.
        MaxSteps: int
        /// `rows x steps` — the product, which is what actually bounds the work
        /// a chain does. Two limits alone would admit 100,000 rows through 64
        /// steps; the product is what refuses that while still admitting both a
        /// wide-and-shallow and a narrow-and-deep pipeline.
        MaxRowSteps: int
    }

[<RequireQualifiedAccess>]
module TransformBudget =

    /// The marker every budget refusal message begins with, so a host can
    /// recognise one without parsing prose. Named here rather than spelled at
    /// the raise site, because a message a caller matches on is a contract.
    [<Literal>]
    let RefusalMarker = "Transform evaluation budget exceeded"

    /// The shipped budget.
    ///
    /// Sized against what a UI can usefully SHOW rather than against what an
    /// evaluator can survive: a grid a reader scrolls is thousands of rows, not
    /// hundreds of thousands, and a declared pipeline in a rendered tree is a
    /// handful of steps. Every fixture in the estate's own corpus is orders of
    /// magnitude inside it, which is the property that matters — a budget that
    /// refuses real trees is one a host turns off.
    let defaults: TransformBudget =
        { MaxRows = 50_000
          MaxSteps = 64
          MaxRowSteps = 500_000 }

    /// A budget that admits everything — the pre-Phase-1532 behaviour, for a
    /// host evaluating trees it authored itself. Reached BY NAME, so a grep
    /// finds every host that opted out.
    let unbounded: TransformBudget =
        { MaxRows = System.Int32.MaxValue
          MaxSteps = System.Int32.MaxValue
          MaxRowSteps = System.Int32.MaxValue }

    /// Refuse, naming the quantity that overran and the limit it overran —
    /// `Ok ()` when the work is within budget.
    ///
    /// Total and pure over its three arguments, so every combination is
    /// pinnable without an evaluator.
    let check (budget: TransformBudget) (rows: int) (steps: int) : Result<unit, string> =
        let refuse (what: string) (observed: int) (limit: int) =
            Error(sprintf "%s: %s %d exceeds the limit of %d" RefusalMarker what observed limit)

        if rows > budget.MaxRows then
            refuse "input rows" rows budget.MaxRows
        elif steps > budget.MaxSteps then
            refuse "pipeline steps" steps budget.MaxSteps
        // The product is computed in int64 because the operands are ints a tree
        // supplies: `50_000 * 50_000` overflows `int` to a NEGATIVE number, and a
        // negative product passes every `>` comparison. A bound that overflows is
        // an absent bound with the shape of a present one.
        elif int64 rows * int64 steps > int64 budget.MaxRowSteps then
            Error(
                sprintf
                    "%s: %d input rows through %d pipeline steps is %d row-steps, over the limit of %d"
                    RefusalMarker
                    rows
                    steps
                    (int64 rows * int64 steps)
                    budget.MaxRowSteps
            )
        else
            Ok()

/// Resolution result.  Renderer code treats `NotResolved` as the trigger for
/// the `OnLoading` state behaviour; `Resolved` flows into the component body;
/// `Error` flows into `OnError`.
type Resolution<'T> =
    | Resolved of 'T
    | NotResolved
    | Errored of message: string
    /// `Binding.I18n` resolution returned the debug-placeholder
    /// shape (`[i18n:<key>]`), signalling the resolver had no translation for
    /// the key. Distinct from `NotResolved` (a data-source absence) so the
    /// renderer + Catalog can surface missing translations specifically.
    | I18nUnresolved of key: string

let private unresolvedCompute<'T> () : Resolution<'T> =
    if asyncComputeLoaderAvailable then
        NotResolved
    else
        Errored noComputeEvaluatorMessage

// ─── Transform cell bridging (Phase 282/424; module-level since Phase 632 so the
//     rows path and the scalar path share one vocabulary) ─────────────────────

/// Unbox a `Fuaran.Core.Cell` to the boxed row-cell `obj` shape rows carry.
let private cellToObj (c: Fuaran.Core.Cell) : obj =
    match c with
    | Fuaran.Core.Int i -> box i
    | Fuaran.Core.Float f -> box f
    | Fuaran.Core.Cell.Bool b -> box b
    | Fuaran.Core.Str s -> box s
    | Fuaran.Core.Cell.Date s -> box s
    | Fuaran.Core.Cell.Timestamp s -> box s
    | Fuaran.Core.Cell.Null -> null
    // Fuaran.Core 0.33.0 (D72): a decimal cell carries canonical decimal text, which is
    // also its wire form (a JSON string). A slot with no coercion of its own takes that
    // text; a ROW keeps the type (`cellToRowObj`).
    | Fuaran.Core.Cell.Decimal s -> box s
    // Fuaran.Core 0.48.0: a 64-bit integer cell takes its canonical digits, as a decimal
    // does, so a slot never reads it through a float (or, under Fable, a JavaScript number).
    | Fuaran.Core.Cell.Int64 i -> box (string i)

/// A result cell as a `Row` carries it. Phase 2006: the Transform schema typed this column
/// decimal, so the row keeps that type as a `DecimalCell` rather than a bare string, and the
/// grid, the formatter and the chart read an exact number where they used to read text.
/// Every other cell is `cellToObj`'s.
let private cellToRowObj (c: Fuaran.Core.Cell) : obj =
    match c with
    | Fuaran.Core.Cell.Decimal s -> box ({ Text = s }: Fuaran.UI.HostPrelude.DecimalCell)
    // A 64-bit integer reaches a row as the exact decimal it widens to (Fuaran.Core 0.48.0), so
    // the grid shows, sorts and formats its digits and no row reader takes it through a float.
    | Fuaran.Core.Cell.Int64 i -> box ({ Text = string i }: Fuaran.UI.HostPrelude.DecimalCell)
    | other -> cellToObj other

/// A table's rows as a `Row` list — each row the `Map<string,obj>` keyed by column name, each
/// cell through [[cellToRowObj]]. The ONE materialisation: a Transform's result surfaces as rows
/// through it, and so (Phase 1891) does a prepared version a host wrote to State, so a grid
/// reading the key and a Transform reading it see the same rows.
///
/// Each column is looked up ONCE by name, and each cell read through `Column.cell`, which is O(1)
/// over the typed vectors (Core 0.37.0) and answers `Null` for an absent row and past a short
/// column's end, so the rows cost O(rows × columns). (Phase 1761 read each cell list into an array
/// first, because `cell` used to walk the list from its head.)
let private rowsOfTable (table: Fuaran.Core.Table) : Row list =
    let names = Fuaran.Core.Table.columnNames table
    let rowCount = Fuaran.Core.Table.rowCount table
    let columns = names |> List.map (fun n -> n, Fuaran.Core.Table.tryColumn n table)

    [ for i in 0 .. rowCount - 1 ->
          columns
          |> List.map (fun (n, column) ->
              let cell =
                  match column with
                  | Some c -> Fuaran.Core.Column.cell i c
                  | None -> Fuaran.Core.Cell.Null

              n, cellToRowObj cell)
          |> Map.ofList ]

/// Phase 2976 — rows read off a table, which keep the table's schema: its column order and each
/// column's field.
///
/// A `Row` is a map, so a row holds no column order of its own (WIRE_FORMAT §3.6.29); a table
/// does, in its schema. Rows read off a table — a `Transform` result, or a `Query` result a host
/// supplies as a table (`TableRows.OfTable`) — are this carrier, a plain `Row seq` to every reader
/// that only enumerates them. A chart that derives its series from its rows draws them in the
/// schema's order (`statedColumns`), and a slot that shows a bound field's label or unit
/// (§3.6.27) reads the schema as it does a `Transform`'s. What a reader does with a column that is
/// not one of its series is the reader's rule, not this type's.
///
/// Phase 3059 — rows read off a table keep the TABLE too (`Table`), and are read as rows only when
/// a reader asks for them (`Rows`, or enumerating the carrier), once. A reader that can read the
/// columns (`Charts`, which reads only the fields a chart plots) never materialises a row of the
/// rest. `TableRows(schema, rows)` is unchanged: rows a caller already holds, with no table.
[<Sealed>]
type TableRows private (schema: Fuaran.Core.Field list, rows: Lazy<Row list>, table: Fuaran.Core.Table option) =
    /// Rows a caller holds, over the schema that orders them: a carrier with no table.
    new(schema: Fuaran.Core.Field list, rows: Row list) = TableRows(schema, lazy rows, None)

    /// The table's schema, in column order.
    member _.Schema = schema
    /// The column order the source states: the schema's names.
    member _.Columns = schema |> List.map (fun (f: Fuaran.Core.Field) -> f.Name)
    /// The rows, in source order, read off the table on first use.
    member _.Rows = rows.Force()
    /// Phase 3059 — the table the rows are read off, when they are (`OfTable`); `None` for rows a
    /// caller handed over as rows.
    member _.Table = table

    /// A table's rows over its schema — the form a host gives a `Query` result whose column order
    /// it states.
    static member OfTable(table: Fuaran.Core.Table) : TableRows =
        TableRows(table.Schema, lazy (rowsOfTable table), Some table)

    interface System.Collections.Generic.IEnumerable<Row> with
        member _.GetEnumerator() =
            (rows.Force() :> Row seq).GetEnumerator()

    interface System.Collections.IEnumerable with
        member _.GetEnumerator() =
            (rows.Force() :> System.Collections.IEnumerable).GetEnumerator()

/// Phase 3059 — the table a row source was read off, when it is a `TableRows` carrier that holds
/// one; `None` for every other sequence.
let tableOfRows (rows: Row seq) : Fuaran.Core.Table option =
    match box rows with
    | :? TableRows as stated -> stated.Table
    | _ -> None

/// Phase 3059 — `table`'s rows read for `fields` alone: each row the `Map` `rowsOfTable` reads,
/// keeping only the named fields the table holds, each cell through the same `cellToRowObj`. A
/// reader that reads nothing but those fields reads exactly what it reads off the full rows, so
/// a chart reads its plotted fields without materialising the table's other columns. A name the
/// table does not hold is absent from the row, as it is from a full row.
let rowsOfTableFor (fields: string list) (table: Fuaran.Core.Table) : Row list =
    let rowCount = Fuaran.Core.Table.rowCount table

    let columns =
        fields
        |> List.distinct
        |> List.choose (fun n -> Fuaran.Core.Table.tryColumn n table |> Option.map (fun c -> n, c))

    [ for i in 0 .. rowCount - 1 ->
          columns
          |> List.map (fun (n, column) -> n, cellToRowObj (Fuaran.Core.Column.cell i column))
          |> Map.ofList ]

/// Phase 3059 — the columns of `table` other than `xField` that a row read off it carries as a
/// number in at least one row, read off the column types in O(columns): a column's cells are of
/// its type, so an integer, float, decimal or 64-bit integer column with a present row is numeric
/// (`cellToRowObj` gives a number or a `DecimalCell`) and every other column holds no number. This
/// is the set `ChartSeries.derivedIn` reads off the table's rows, in the table's column order.
let numericColumnsOf (xField: string) (table: Fuaran.Core.Table) : string list =
    let rowCount = Fuaran.Core.Table.rowCount table

    let present (column: Fuaran.Core.Column) =
        let last = min rowCount (Fuaran.Core.Column.length column) - 1
        let mutable i = 0
        let mutable found = false

        while not found && i <= last do
            found <- Fuaran.Core.Column.isPresent i column
            i <- i + 1

        found

    let numeric (column: Fuaran.Core.Column) =
        match column.Type with
        | Fuaran.Core.IntType
        | Fuaran.Core.FloatType
        | Fuaran.Core.DecimalType
        | Fuaran.Core.Int64Type -> true
        | _ -> false

    Fuaran.Core.Table.columnNames table
    |> List.filter (fun n ->
        n <> xField
        && (match Fuaran.Core.Table.tryColumn n table with
            | Some column -> numeric column && present column
            | None -> false))

/// The column order a row source states: a `TableRows` carrier's columns, and none for every other
/// sequence (row objects state no order).
let statedColumns (rows: Row seq) : string list =
    match box rows with
    | :? TableRows as stated -> stated.Columns
    | _ -> []

/// The schema a row source carries: a `TableRows` carrier's, and none for every other sequence.
let private carriedSchema (rows: Row seq) : Fuaran.Core.Field list =
    match box rows with
    | :? TableRows as stated -> stated.Schema
    | _ -> []

/// The first `count` rows of `rows`, keeping the schema it carries: a capped copy of a
/// `TableRows` carrier is a carrier over the same schema, so capping never drops the order.
let truncateRows (count: int) (rows: Row seq) : Row seq =
    let capped = rows |> Seq.truncate count |> List.ofSeq

    match carriedSchema rows with
    | [] -> Seq.ofList capped
    | schema -> TableRows(schema, capped) :> Row seq

/// Phase 1891 — a State value as the resolver reads it: a prepared version (an edited grid's
/// live table, written whole by a host's edit log) reads as its rows, the shape every other
/// writer of a grid's key stores; every other value is itself.
let private stateValue (sources: BindingSources) (raw: obj) : obj =
    match raw with
    | :? Fuaran.Compute.Prepared as version ->
        match tryComputeEvaluatorOf sources with
        | Some evaluator -> box (Seq.ofList (rowsOfTable (evaluator.ToTable version)))
        | None ->
            markComputeEvaluatorNeeded ()
            raw
    | other -> other

/// Coerce a resolved scalar to a `Cell`. Every numeric arm yields `Float` (int/float are
/// indistinguishable under Fable, so this stays cross-host-deterministic); DataFrame
/// comparison treats `Int`/`Float` as numbers, so a float-carried param compares correctly.
/// A `DecimalCell` (a decimal field of a selected Transform row) goes back as the exact
/// `Decimal` it came from (Phase 2006), never through a float. A host's `int64` is the one
/// numeric arm that does not yield `Float`: it is the exact `Int64` cell (Fuaran.Core 0.48.0),
/// which the evaluator compares with an int or a decimal and refuses to compare with a float.
let private objToCell (v: obj) : Fuaran.Core.Cell option =
    match v with
    | :? Fuaran.UI.HostPrelude.DecimalCell as d -> Some(Fuaran.Core.Cell.Decimal d.Text)
    | :? string as s -> Some(Fuaran.Core.Str s)
    | :? bool as b -> Some(Fuaran.Core.Cell.Bool b)
    | :? float as f -> Some(Fuaran.Core.Float f)
    | :? int as i -> Some(Fuaran.Core.Float(float i))
    | :? int64 as i -> Some(Fuaran.Core.Cell.Int64 i)
    | null -> Some Fuaran.Core.Cell.Null
    | _ -> None

/// The `JVal` twin of [[objToCell]] — a Transform param's `from` source is
/// `Binding<JVal>` since the swap. Same numeric policy (every number yields
/// `Float`); an array / object is non-scalar (`None`).
let private jvalToCell (v: JVal) : Fuaran.Core.Cell option =
    // `JVal` has no null case (D1 — absence is structural, never a value).
    match v with
    | JStr s -> Some(Fuaran.Core.Str s)
    | JBool b -> Some(Fuaran.Core.Cell.Bool b)
    | JFloat f -> Some(Fuaran.Core.Float f)
    | JInt i -> Some(Fuaran.Core.Float(float i))
    | JArr _
    | JObj _ -> None

/// Project a resolved i18n arg's `JVal` to the `obj` shape the
/// `II18nResolver` contract carries (scalars box; structures stringify
/// canonically — the resolver's template substitution stringifies anyway).
let private jvalToArgObj (v: JVal) : obj =
    match v with
    | JStr s -> box s
    | JBool b -> box b
    | JFloat f -> box f
    | JInt i -> box i
    | other -> box (Fuaran.Core.Canonical.write Fuaran.Core.Rendering.CrossHost other)

// ─── The Binding<JVal> → Binding<obj> erasure for STORE-READING sources ──────
//
// A `Transform` param / `I18n` arg source is `Binding<JVal>` since the swap
// (the typed verbatim carrier, D3) — but the Filter / State / Selection stores
// hold RAW host values (a chip write stores `box "eng"`, a grid click the raw
// row), exactly as before the swap. Resolving such a source AT `JVal` would
// unbox-cast a raw primitive to a union — a throw on .NET and, worse, a silent
// mis-match under Fable erasure. So these paths resolve at `obj` through this
// erasure and COERCE afterwards: a genuine `JVal` payload (an authored Static,
// a decoded defaultValue) passes through as itself; a raw store value stays raw.
let rec private objOfJValBindingAt (depth: int) (b: Binding<JVal>) : Binding<obj> =
    if depth > Fuaran.UI.WireLimits.MaxDepth then
        Binding.Computed(fun _ ->
            raise (
                Fuaran.UI.HostPrelude.WireSurvivabilityError(
                    sprintf "Binding nesting depth %d exceeds MaxDepth = %d" depth Fuaran.UI.WireLimits.MaxDepth
                )
            ))
    else
        match b with
        | Binding.Static v -> Binding.Static(v |> Option.map box)
        | Binding.Query(name, accessor, dependsOn) -> Binding.Query(name, accessor >> box, dependsOn)
        | Binding.Filter(name, dv) -> Binding.Filter(name, dv |> Option.map box)
        | Binding.Selection(nodeId, _, dv, fld) ->
            // The JVal-typed accessor is bypassed on this path: project the RAW
            // row field (the store holds raw cells), matching the pre-swap
            // `Binding<obj>` param behaviour byte-for-byte at resolution time.
            let accessor: obj -> obj =
                match fld with
                | Some f -> Binding.projectSelectionField<obj> f
                | None -> id

            Binding.Selection(nodeId, accessor, dv |> Option.map box, fld)
        | Binding.State(key, dv) -> Binding.State(key, dv |> Option.map box)
        | Binding.Computed f -> Binding.Computed(f >> box)
        // Phase 765 — the JVal-typed accessor is bypassed here for the same
        // reason `Selection`'s is: the host furnishes a RAW string, not a
        // `JVal`, so resolving at `JVal` would unbox-cast a primitive to a
        // union (a throw on .NET, a silent mismatch under Fable erasure).
        // Phase 1533 — the GRAIN is carried through: it is a property of the
        // document, not of the slot type it is being erased to, and dropping it here
        // would make the same `Now` resolve at two resolutions depending on which
        // slot read it.
        | Binding.Now(_, grain) -> Binding.Now(id, grain)
        | Binding.I18n(key, args) -> Binding.I18n(key, args)
        // Fuaran-UI Phase 1538 — wire data, preserved across the erasure.
        | Binding.Local(flushOn, format, initialFrom, onCommit, parse, codec, commitTo) ->
            Binding.Local(
                flushOn,
                (fun (o: obj) -> format (unbox<JVal> o)),
                objOfJValBindingAt (depth + 1) initialFrom,
                onCommit |> Option.map (fun oc -> fun (o: obj) -> oc (unbox<JVal> o)),
                (fun s -> parse s |> Result.map box),
                codec,
                commitTo
            )
        | Binding.Format(source, format, locale) -> Binding.Format(source, format, locale)
        | Binding.Transform(source, pipeline, parameters) -> Binding.Transform(source, pipeline, parameters)
        // Fuaran-UI Phase 1534 — the expression and its params carry no 'T payload of
        // their own (the params are themselves `Binding<JVal>` sources, like I18n's
        // args), so the case passes through the erasure unchanged.
        | Binding.Expr(expr, parameters) -> Binding.Expr(expr, parameters)
        | Binding.Invoke(capabilityId, args) -> Binding.Invoke(capabilityId, args)

let private objOfJValBinding (b: Binding<JVal>) : Binding<obj> = objOfJValBindingAt 1 b

/// Coerce a param source's resolved `obj` to a `Cell`: a genuine `JVal`
/// (authored/decoded payload) via [[jvalToCell]]; anything else raw via
/// [[objToCell]].
let private resolvedToCell (v: obj) : Fuaran.Core.Cell option =
    match v with
    | :? JVal as jv -> jvalToCell jv
    | other -> objToCell other

// ─── Store-value → JVal lift (Phase 818 — the reactive-derivation first cut) ─
//
// A LIVE Transform source and a `SetState.valueFrom` both read a store value
// and need it as structured data. What a store actually holds differs by host:
// the browser StateStore holds PLAIN JS values (the runtime lowers a SetState
// JVal through the JSON bridge before storing); the bounded server store holds
// the `JValObj` lowering (numbers as floats, objects as `Map<string, obj>`,
// arrays as `obj list`); a decoded binding's carried defaultValue resolves as
// a genuine `JVal` instance on both. The lift re-raises each to `JVal`
// structurally; a value with no faithful lift is `None` — every caller
// surfaces that LOUDLY (the Phase-427 mismatch posture, never a silent wrong
// value). Number policy matches the wire bridge (`jsonToJVal`): an integral
// in-int32-range number lifts to `JInt`, everything else to `JFloat`.

#if FABLE_COMPILER
module private JsLift =
    open Fable.Core

    [<Emit("typeof $0")>]
    let jsTypeof (_: obj) : string = jsNative

    [<Emit("Array.isArray($0)")>]
    let jsIsArray (_: obj) : bool = jsNative

    [<Emit("$0 !== null && typeof $0 === 'object' && ($0.constructor === Object || Object.getPrototypeOf($0) === null)")>]
    let jsIsPlainObject (_: obj) : bool = jsNative

    [<Emit("Object.keys($0)")>]
    let jsKeys (_: obj) : string[] = jsNative

    [<Emit("$0[$1]")>]
    let jsGet (_: obj) (_: string) : obj = jsNative

    // Phase 1085 — the F# COLLECTION shapes, discriminated STRUCTURALLY.
    //
    // An F# `Map` and an F# `list` compile to library classes, not to a JS
    // object or array, so neither the `typeof` dispatch nor `jsIsPlainObject`
    // sees them and the lift returned `None` for both. A TYPE TEST is not the
    // way back: `:? Map<string, obj>` is refused outright by the compiler
    // ("Cannot type test (evals to false)"), which is how this was found.
    //
    // `Symbol.toStringTag` is the map's own declared tag — a string literal the
    // library returns, so it survives minification where a constructor name
    // does not. The iterable check is deliberately BROADER than a list: it
    // covers a lazily-built sequence too, which the .NET branch's `seq<Row>`
    // arm reads and no earlier Fable arm could. Native `Map`/`Set` are excluded
    // because `Array.from` on them yields entry PAIRS, which would lift as an
    // array of two-element arrays — a plausible-looking wrong answer, and the
    // one thing `None` exists to prevent.
    [<Emit("Object.prototype.toString.call($0) === '[object FSharpMap]'")>]
    let jsIsFSharpMap (_: obj) : bool = jsNative

    [<Emit("Array.from($0)")>]
    let jsEntries (_: obj) : obj[][] = jsNative

    [<Emit("$0 != null && typeof $0[Symbol.iterator] === 'function' && !($0 instanceof Map) && !($0 instanceof Set)")>]
    let jsIsPlainIterable (_: obj) : bool = jsNative

    [<Emit("Array.from($0)")>]
    let jsToArray (_: obj) : obj[] = jsNative
#endif

let private liftNumber (f: float) : JVal =
    if
        not (System.Double.IsNaN f)
        && not (System.Double.IsInfinity f)
        && floor f = f
        && f >= -2147483648.0
        && f <= 2147483647.0
    then
        JInt(int f)
    else
        JFloat f

/// An array lifts only when EVERY element does — a partial lift would be a
/// silently truncated table, which is the failure `None` exists to prevent.
let private liftArrayWith (lift: 'a -> JVal option) (items: 'a[]) : JVal option =
    let n = items.Length
    let buf = Array.zeroCreate<JVal> n
    let mutable i = 0
    let mutable ok = true

    while ok && i < n do
        match lift items.[i] with
        | Some jv ->
            buf.[i] <- jv
            i <- i + 1
        | None -> ok <- false

    if not ok then
        None
    else
        let mutable xs = []

        for k = n - 1 downto 0 do
            xs <- buf.[k] :: xs

        Some(JArr xs)

let private liftListWith (lift: 'a -> JVal option) (items: 'a list) : JVal option =
    let buf = ResizeArray<JVal>()
    let mutable cur = items
    let mutable ok = true

    while ok && not cur.IsEmpty do
        match lift cur.Head with
        | Some jv ->
            buf.Add jv
            cur <- cur.Tail
        | None -> ok <- false

    if not ok then
        None
    else
        let mutable xs = []

        for k = buf.Count - 1 downto 0 do
            xs <- buf.[k] :: xs

        Some(JArr xs)

/// Lift a store-resolved value to a `JVal` (see the section note above).
/// `None` when the value has no faithful structural lift — callers surface
/// that loudly, never silently.
let rec jvalOfResolved (v: obj) : JVal option =
#if FABLE_COMPILER
    match v with
    | :? JVal as jv -> Some jv
    // Phase 2006: a Transform row's decimal cell lifts as the canonical text it crosses the wire as.
    | :? Fuaran.UI.HostPrelude.DecimalCell as d -> Some(JStr d.Text)
    | :? RangePair as pair -> Some(FieldValue.writeRange pair)
    | :? DateTimeRangePair as pair -> Some(FieldValue.writeDateRange pair)
    | _ when isNull v -> None
    // Phase 1085 — the F# COLLECTION shapes, on the Fable pipeline too.
    //
    // MEASURED, not reasoned: a Fable build of the Phase-1075 charter pair (a
    // grid seeding `$state.members` beside a badge deriving a count over it)
    // rendered the count on .NET and rendered NOTHING in the browser, because
    // an F# list compiles to `FSharpList` and a `Map` to `FSharpMap` and
    // neither is a JS array or a plain object — so the `typeof` dispatch below
    // returned `None` for exactly the value the seeding pass puts in the store.
    // The .NET branch has carried these arms since 818; this is the same lift
    // on the other pipeline, not a new leniency, and the parity it restores is
    // the point (a store holds typed F# values on BOTH hosts — a host-furnished
    // `Row seq` and an editable grid's write-back are the standing examples).
    //
    // The arms themselves are in `JsLift` below the `typeof` dispatch, because a
    // TYPE TEST cannot express them here — see the note on `jsIsFSharpMap`.
    | _ ->
        match JsLift.jsTypeof v with
        | "string" -> Some(JStr(unbox<string> v))
        | "boolean" -> Some(JBool(unbox<bool> v))
        | "number" -> Some(liftNumber (unbox<float> v))
        | _ ->
            if JsLift.jsIsArray v then
                liftArrayWith jvalOfResolved (unbox<obj[]> v)
            elif JsLift.jsIsPlainObject v then
                let keys =
                    JsLift.jsKeys v
                    |> Array.sortWith (fun a b -> System.String.CompareOrdinal(a, b))

                let n = keys.Length
                let buf = Array.zeroCreate<string * JVal> n
                let mutable i = 0
                let mutable ok = true

                while ok && i < n do
                    let k = keys.[i]

                    match jvalOfResolved (JsLift.jsGet v k) with
                    | Some jv ->
                        buf.[i] <- (k, jv)
                        i <- i + 1
                    | None -> ok <- false

                if not ok then
                    None
                else
                    let mutable fields = []

                    for idx = n - 1 downto 0 do
                        fields <- buf.[idx] :: fields

                    Some(JObj fields)
            elif JsLift.jsIsFSharpMap v then
                // The `Row` / `JValObj`-object shape. Sorted ordinally like the
                // plain-object arm above rather than trusting the map's own
                // comparer, so one wire value cannot depend on which host lifted it.
                let entries =
                    JsLift.jsEntries v
                    |> Array.sortWith (fun (a: obj[]) (b: obj[]) ->
                        System.String.CompareOrdinal(unbox<string> a.[0], unbox<string> b.[0]))

                let n = entries.Length
                let buf = Array.zeroCreate<string * JVal> n
                let mutable i = 0
                let mutable ok = true

                while ok && i < n do
                    let kv = entries.[i]

                    match jvalOfResolved kv.[1] with
                    | Some jv ->
                        buf.[i] <- (unbox<string> kv.[0], jv)
                        i <- i + 1
                    | None -> ok <- false

                if not ok then
                    None
                else
                    let mutable fields = []

                    for idx = n - 1 downto 0 do
                        fields <- buf.[idx] :: fields

                    Some(JObj fields)
            elif JsLift.jsIsPlainIterable v then
                // An F# `list` or `seq` — the `Row seq` a Phase-1075 seed and an
                // editable grid's write-back both carry.
                liftArrayWith jvalOfResolved (JsLift.jsToArray v)
            else
                None
#else
    match v with
    | :? JVal as jv -> Some jv
    | :? Fuaran.UI.HostPrelude.DecimalCell as d -> Some(JStr d.Text)
    | :? RangePair as pair -> Some(FieldValue.writeRange pair)
    | :? DateTimeRangePair as pair -> Some(FieldValue.writeDateRange pair)
    | :? string as s -> Some(JStr s)
    | :? bool as b -> Some(JBool b)
    | :? int as i -> Some(JInt i)
    // A host's int64 lifts as the JSON number it is while a double holds it exactly (|i| <= 2^53),
    // and past that has no faithful lift: never a rounded number.
    | :? int64 as i when i >= -9007199254740992L && i <= 9007199254740992L -> Some(liftNumber (float i))
    | :? int64 -> None
    | :? float as f -> Some(liftNumber f)
    | :? (obj list) as xs ->
        // The `JValObj` array lowering (the bounded server store's shape).
        liftListWith jvalOfResolved xs
    | :? (string list) as ss -> Some(JArr(ss |> List.map JStr))
    | :? (string[]) as ss -> Some(JArr(ss |> Array.toList |> List.map JStr))
    | :? (obj[]) as xs -> liftArrayWith jvalOfResolved xs
    | :? Map<string, obj> as m ->
        // The `JValObj` object lowering / a single `Row`.
        let buf = ResizeArray<string * JVal>(m.Count)
        use e = (m :> System.Collections.Generic.IEnumerable<_>).GetEnumerator()
        let mutable ok = true

        while ok && e.MoveNext() do
            let kv = e.Current

            match jvalOfResolved kv.Value with
            | Some jv -> buf.Add(kv.Key, jv)
            | None -> ok <- false

        if not ok then
            None
        else
            let mutable fields = []

            for idx = buf.Count - 1 downto 0 do
                fields <- buf.[idx] :: fields

            Some(JObj fields)
    | :? seq<Row> as rows ->
        // The editable-grid write-back shape: a `Row seq` written whole to a
        // State key. Rows lift element-wise (each `Row` is the Map arm above).
        let buf = ResizeArray<JVal>()
        use e = rows.GetEnumerator()
        let mutable ok = true

        while ok && e.MoveNext() do
            match jvalOfResolved (box e.Current) with
            | Some jv -> buf.Add jv
            | None -> ok <- false

        if not ok then
            None
        else
            let mutable xs = []

            for idx = buf.Count - 1 downto 0 do
                xs <- buf.[idx] :: xs

            Some(JArr xs)
    | _ -> None
#endif

/// Phase 3255 (D93) — a store-resolved value's members, by name, or `None` where it is no
/// object. A member that is absent or null is `None`; the others are not lifted for it, so
/// one a host stored in a form of its own does not hide the rest.
let membersOfResolved (v: obj) : (string -> obj option) option =
    let held (x: obj) = if isNull x then None else Some x

    let ofWire (value: JVal option) =
        match value with
        | Some(JObj members) ->
            Some(fun name -> members |> List.tryFind (fun (k, _) -> k = name) |> Option.map (snd >> box))
        | _ -> None

    match v with
    | :? JVal
    | :? RangePair
    | :? DateTimeRangePair -> ofWire (jvalOfResolved v)
#if FABLE_COMPILER
    | _ when isNull v || JsLift.jsIsArray v -> None
    | _ when JsLift.jsIsPlainObject v -> Some(fun name -> held (JsLift.jsGet v name))
    | _ when JsLift.jsIsFSharpMap v ->
        Some(fun name ->
            JsLift.jsEntries v
            |> Array.tryFind (fun kv -> unbox<string> kv[0] = name)
            |> Option.bind (fun kv -> held kv[1]))
#else
    | :? Map<string, obj> as m -> Some(fun name -> Map.tryFind name m |> Option.bind held)
#endif
    | _ -> None

/// Phase 3236 — a result a host stored, read as the rows a page projection is computed over
/// (`PageDocument.project`, `PageDocument.reResolve`): the rows in source order, and the column
/// order the result states. It is the reading a chart takes of the same result — the rows its
/// source binding resolves to, ordered by `statedColumns` — so a projection's series position and
/// the series the chart draws come from one reading. A `TableRows` carrier (a table's rows, Phase
/// 2976) states its schema's order; any other sequence of rows states none (`[]`), and its series
/// are Ordinal (`ChartSeries.derivedIn`).
///
/// A result that is not rows is refused with the reason, never read as empty: no value, a table
/// not yet read as rows (`TableRows.OfTable` reads it), a scalar or text, or a sequence holding a
/// member that is not a row. An empty sequence is rows: none.
let resultRows (raw: obj) : Result<Row list * string list, string> =
    match raw with
    | :? TableRows as stated -> Ok(stated.Rows, stated.Columns)
    | :? Fuaran.Core.Table -> Error "it is a table, not its rows (a host stores TableRows.OfTable of it)"
    | _ when isNull raw -> Error "it holds no value"
    | _ ->
#if FABLE_COMPILER
        if JsLift.jsTypeof raw = "string" || not (JsLift.jsIsPlainIterable raw) then
            Error "it is not a sequence of rows"
        else
            let members = JsLift.jsToArray raw |> Array.toList

            match members |> List.tryFindIndex (fun m -> not (JsLift.jsIsFSharpMap m)) with
            | Some index -> Error(sprintf "its member %d is not a row" index)
            | None -> Ok(members |> List.map unbox<Row>, [])
#else
        match raw with
        | :? seq<Row> as rows ->
            let rows = List.ofSeq rows

            match rows |> List.tryFindIndex (box >> isNull) with
            | Some index -> Error(sprintf "its member %d is not a row" index)
            | None -> Ok(rows, [])
        | other -> Error(sprintf "it is a %s, not a sequence of rows" (other.GetType().Name))
#endif

/// Phase 818 — materialise a LIVE Transform source's resolved store value as
/// the input table: lift to `JVal`, normalise (row-major rows transpose to
/// canonical columnar — the same rule the decode-time snapshot applies), then
/// decode through Core's columnar codec. Loud on every unliftable /
/// non-tabular value.
let private liveValueToTable (v: obj) : Result<Fuaran.Core.Table, string> =
    match jvalOfResolved v with
    | None ->
        Error
            "Transform live source resolved to a value that cannot be read as data — expected rows (an array of row objects) or canonical columnar data"
    // Fuaran-UI Phase 1534 — a SCALAR store value stays LOUD, and the message
    // now names where a scalar belongs.
    //
    // This phase was written to LIFT a scalar live source to a 1×1 frame, so a
    // `State`-sourced number could feed a pipeline without an array wrapper.
    // Implementing that falsified Phase 818's own guarantee — "a live source
    // resolving to a NON-tabular value errors loudly (never a silent wrong
    // value)" — because a lifted scalar makes a trailing `groupBy [] [count]`
    // answer 1 where it used to refuse, and a count of 1 over a slot holding a
    // scalar is precisely the silently-wrong answer that rule exists to prevent.
    //
    // The lift was dropped rather than the rule weakened, and the reason is this
    // phase's own subject: a scalar bound value belongs in `Binding.Expr`, whose
    // params take any binding and are scalar by construction. Lifting a scalar
    // into a frame so a DATAFRAME pipeline can consume it is the detour `Expr`
    // exists to remove — building it here would have added the detour in the
    // same change that replaced it. What survives of the intent is the remedy
    // text: an author who reached for `Transform` holding a scalar is told which
    // case to reach for instead.
    | Some(JStr _ | JInt _ | JFloat _ | JBool _) ->
        Error
            "Transform live source resolved to a SCALAR value, and a Transform reads rows — use Binding.Expr, whose params bind a scalar source (State / Selection / Query / Filter) directly; or, if this really is a one-row feed, store it as an array of row objects"
    | Some jv ->
        match Fuaran.UI.HostPrelude.TransformLive.initialSource jv with
        | Ok(Fuaran.Core.Embedded t) -> Ok t
        | Ok(Fuaran.Core.Ref name) ->
            Error(sprintf "Transform live source resolved to a 'ref' source ('%s'), which is not host-resolved" name)
        | Error e -> Error("Transform live source: " + Fuaran.Core.ColumnCodec.errorString e)

/// Phase 2750 — the TABLE a grid's own `State` source holds, which is what a
/// declared grid's edit record addresses (`GridEdit.ofCellEdit`). A slot holding
/// a prepared version (a host's edit log writes one) is that version; any other
/// value is the grid's resolved rows, in source order, read as data by the rule
/// a live `Transform` source uses — so the op's row is the row's index there.
let tableOfGridSource
    (sources: BindingSources)
    (key: string)
    (resolvedRows: Row list)
    : Result<Fuaran.Core.Table, string> =
    match Map.tryFind key sources.State with
    | Some(:? Fuaran.Compute.Prepared as version) ->
        match tryComputeEvaluatorOf sources with
        | Some evaluator -> Ok(evaluator.ToTable version)
        | None ->
            markComputeEvaluatorNeeded ()
            Error noComputeEvaluatorMessage
    | _ -> liveValueToTable (box (Seq.ofList resolvedRows))

/// A Transform-path message reworded for an `Expr` binding: the shared
/// evaluation's messages say "Transform", and an author looking at an `Expr`
/// binding has no Transform to look for.
let private exprMessage (m: string) : string =
    m.Replace("Transform ", "Expr ").Replace("Transform evaluation", "Expr evaluation")

/// The effective pipeline CLOSED over its environment (Phase 1761): every bound
/// scalar param substituted as a literal, and whether any param still stands
/// after it. Shared by the slot's evaluation and the refresh-marks lookup
/// (Phase 2751), so the site the store is asked about is the site it evaluated.
let private closeOver
    (env: Map<string, Fuaran.Core.Cell>)
    (pipeline: Fuaran.Compute.Transform list)
    : Fuaran.Compute.Transform list * bool =
    let closedPipeline =
        if Map.isEmpty env then
            pipeline
        else
            Fuaran.Compute.Transform.substitute env pipeline

    closedPipeline, List.isEmpty (Fuaran.Compute.Transform.paramsOf closedPipeline)

/// Resolve a typed `Binding<'T>` against the supplied sources.
///
/// Per-Defect (2) note: `Query` / `Selection` accessors are obj-typed at the
/// tree level.  The resolver hands the obj-typed source value straight to
/// the captured accessor; the accessor closure was built by `binding.query` /
/// `binding.selection` and knows how to unbox internally.  No reflection.
let rec private resolveAt<'T> (depth: int) (sources: BindingSources) (binding: Binding<'T>) : Resolution<'T> =
    if depth > Fuaran.UI.WireLimits.MaxDepth then
        Errored(sprintf "Binding nesting depth %d exceeds MaxDepth = %d" depth Fuaran.UI.WireLimits.MaxDepth)
    else
        match binding with
        // Since the swap the payload is `'T option`; the absent form resolves to
        // the slot's default representation — exactly the value the pre-swap
        // `Static` carried in the absent case (`null` / inner `None`), so an
        // option-typed slot still reads "no selection" and renders its placeholder.
        | Binding.Static(Some value) -> Resolved value
        | Binding.Static None -> Resolved Unchecked.defaultof<'T>
        | Binding.Query(name, _, _) when name = Fuaran.UI.Defaults.NotProvidedSentinel ->
            // `Defaults.noBinding<'T>` encodes "Source = is mandatory but the
            // author hasn't overridden the default yet" as a Query against this
            // sentinel name. Short-circuit before the accessor closure
            // (which would return `Unchecked.defaultof<'T>`) is ever called.
            NotResolved
        // `dependsOn` (Phase 421) is a re-render/invalidation edge, not a resolution input — the accessor
        // still owns the predicate. The renderer subscribes on those filter keys (Render.fs `keysOfBinding`),
        // so a filter-store change re-resolves this Query; resolution itself is unchanged.
        | Binding.Query(name, accessor, _) ->
            match Map.tryFind name sources.QueryResults with
            // Phase 2523 — a source its resolver refused holds the refusal in place of
            // a value, so the stale result cannot be read; the error names the source.
            | Some(:? Fuaran.UI.SourceRefusal as refusal) ->
                Errored(sprintf "Query '%s' refused: %s" name refusal.Reason)
            // Phase 3368 — an empty scalar `pipeline` projection stores `Cell.Null` so
            // `applyOutcomes` overwrites any prior value while scalar slots read absence.
            | Some(:? Fuaran.Core.Cell as cell) when cell = Fuaran.Core.Cell.Null -> NotResolved
            | Some raw when isNull raw -> NotResolved
            | Some raw ->
                try
                    Resolved(accessor raw)
                with ex ->
                    Errored(sprintf "Query '%s' accessor threw: %s" name ex.Message)
            | None -> NotResolved
        | Binding.Filter(name, defaultValue) ->
            match Map.tryFind name sources.Filters with
            | Some raw ->
                try
                    Resolved(unbox<'T> raw)
                with ex ->
                    // Fable erases generic type info at runtime so we can't quote
                    // `typeof<'T>.Name` here — keep the message Fable-compatible.
                    Errored(sprintf "Filter '%s' value did not unbox to expected type: %s" name ex.Message)
            | None ->
                // 0.2.0 — the pre-selected-filter gap: an unwritten filter key
                // resolves to the binding's declared default (the renderer also
                // seeds the store from it on first write-back).
                match defaultValue with
                | Some d -> Resolved d
                | None -> NotResolved
        | Binding.Selection(nodeId, accessor, defaultValue, _) ->
            match Map.tryFind (NodeId nodeId) sources.Selections with
            | Some raw ->
                try
                    Resolved(accessor raw)
                with ex ->
                    Errored(sprintf "Selection on %A accessor threw: %s" nodeId ex.Message)
            | None ->
                // 0.2.9 (Phase 629) — the pre-selected-row gap, the Filter law
                // replayed for the selection channel: no row selected yet resolves
                // to the binding's declared default; the first real selection
                // (a SelectionStore write) takes over and the default never
                // reapplies while the entry exists.
                match defaultValue with
                | Some d -> Resolved d
                | None -> NotResolved
        | Binding.State(key, defaultValue) ->
            match Map.tryFind key sources.State with
            | Some raw ->
                try
                    Resolved(unbox<'T> (stateValue sources raw))
                with ex ->
                    Errored(sprintf "State '%s' value did not unbox to expected type: %s" key ex.Message)
            | None ->
                // `Binding.State` declares its own default, so an unwritten slot is
                // not a `NotResolved` condition when a default is DECLARED — it is
                // the "no override yet" steady state and resolves to the default.
                //
                // Phase 1690 — a BARE `State` (no declared default) at an unwritten,
                // unseeded slot is UNRESOLVED, at every slot type. This arm used to
                // answer `Resolved Unchecked.defaultof<'T>`, which is not a decision
                // but a CLR artefact: it means `null` at a reference-typed slot (and
                // the `Transform` live arm below reads that very null back as
                // ABSENCE) and a fabricated `0` / `false` at a value-typed one. A
                // `Metric` labelled "Revenue" then reads `0` where the truth is that
                // no figure was furnished, and a reader cannot tell the two apart.
                //
                // `Filter` and `Selection` — the two arms §24.1 calls this one's
                // mirrors — already answer `NotResolved` for exactly this case, so
                // the format's own mirror argument (§24.2) runs in this direction
                // too. WIRE_FORMAT.md §24.8 is the normative statement.
                match defaultValue with
                | Some d -> Resolved d
                | None -> NotResolved
        | Binding.Now(accessor, grain) ->
            // Phase 765 — the host-furnished instant. The clock is NOT read here:
            // `sources.Now` was resolved once, host-side, for the whole render pass,
            // which is what makes a replayed op-stream reproduce its original render
            // instead of drifting to replay-time "now".
            //
            // An unset instant is `NotResolved`, so the node shows its
            // `onLoading`/placeholder surface. That is deliberately loud — a host
            // that forgets to furnish the clock must not silently render a
            // plausible wrong date, which is exactly the failure the models were
            // producing by hardcoding one.
            //
            // Phase 1533 — the declared GRAIN truncates the instant BEFORE the
            // accessor sees it. Before, not after: the accessor is the document's
            // projection onto its slot type, and a `Transform` param projecting to
            // `JStr` would otherwise carry a full datetime into `DateDiffDays`,
            // which reads only the leading `YYYY-MM-DD` — so the truncation has to
            // be upstream of every projection or it is not the document's
            // declaration at all. Absent grain is `Second`, which is the identity.
            if System.String.IsNullOrEmpty sources.Now then
                NotResolved
            else
                let instant =
                    match grain with
                    | Some g -> Formatting.truncateToGrain g sources.Now
                    | None -> sources.Now

                Resolved(accessor (box instant))
        | Binding.Computed f ->
            // Phase 137: hand the closure a context with typed read access to the
            // live module-state bag. `sources.State` is authoritative (the same map
            // `Binding.State` resolves against); any keys explicitly injected via
            // `ComputedContext` are merged underneath, live state winning on a clash.
            let ctx =
                let injected = sources.ComputedContext.State

                let merged =
                    if Map.isEmpty injected then
                        sources.State
                    else
                        sources.State |> Map.fold (fun acc k v -> Map.add k v acc) injected

                { sources.ComputedContext with
                    State = merged }

            try
                Resolved(f ctx)
            with
            // Fuaran-UI Phase 1538 — the DECODED `Computed`. Its `fn` is the whole
            // payload of the case and it encodes as `"<closure>"`, so a decoded
            // `Computed` has nothing to compute with; the stand-in raises this
            // instead of returning the slot's zero, and the message is surfaced
            // VERBATIM rather than wrapped in "Computed binding threw" — the reader
            // needs the remedy, not the mechanism, and the sentence already names
            // the cases that do cross the wire.
            | Fuaran.UI.HostPrelude.WireSurvivabilityError msg -> Errored msg
            | ex -> Errored(sprintf "Computed binding threw: %s" ex.Message)
        | Binding.Local(_, _, initialFrom, _, _, _, _) ->
            // A `Binding.Local` is structurally a re-sync source +
            // local-buffer overlay. Pure resolution returns the InitialFrom-
            // side value — the per-NodeId React.useState slot is mounted by
            // the renderer's `LocalBindings` module and overrides this read
            // at the form-field render layer. Bindings used outside that
            // context (e.g. accidentally placed on a Metric Source) resolve to
            // the underlying source, which is the principled behaviour: the
            // validator's FUARAN044 catches the misplacement at build time,
            // but if it slips to runtime the read is still meaningful.
            resolveAt<'T> (depth + 1) sources initialFrom
        | Binding.I18n(key, argsOpt) ->
            // Resolve args (each `Binding<obj>`) into a `Map<string, obj>`
            // for the resolver. Failed arg resolutions substitute an empty string;
            // the resolver still gets called so the key-level template substitution
            // proceeds. Depth exhaustion inside an arg propagates loudly as `Errored`.
            let mutable depthErr: string option = None

            let resolvedArgs =
                argsOpt
                |> Option.map (fun args ->
                    args
                    |> Map.map (fun _ b ->
                        // Resolve at obj through the store-reading erasure (see
                        // objOfJValBinding); a genuine JVal payload projects to the
                        // resolver-contract obj shape, a raw store value stays raw.
                        match resolveAt<obj> (depth + 1) sources (objOfJValBindingAt (depth + 1) b) with
                        | Resolved v ->
                            (match v with
                             | :? JVal as jv -> jvalToArgObj jv
                             | other -> other)
                        | Errored m when m.StartsWith("Binding nesting depth") ->
                            if depthErr.IsNone then
                                depthErr <- Some m

                            box ""
                        | NotResolved
                        | Errored _
                        | I18nUnresolved _ -> box ""))

            match depthErr with
            | Some m -> Errored m
            | None ->
                let resolved = sources.I18nResolver.Resolve(key, resolvedArgs)
                // Detect debug-placeholder shape (the passthrough resolver's
                // `[i18n:<key>]` and the map-backed resolver's miss-fallback)
                // so the renderer can branch on `I18nUnresolved` for missing
                // translations. A real resolver that genuinely returns a string
                // that happens to match this shape is technically conflated; the
                // signal is intentional (an i18n catalog should never contain a
                // translation of the form `[i18n:something-else]`).
                let placeholderShape = sprintf "[i18n:%s]" key

                if resolved = placeholderShape then
                    I18nUnresolved key
                else
                    try
                        Resolved(unbox<'T> (box resolved))
                    with ex ->
                        Errored(
                            sprintf
                                "I18n '%s' resolved string did not unbox to expected type (Binding.I18n is constrained to Binding<string>): %s"
                                key
                                ex.Message
                        )
        | Binding.Format(source, fmt, localeSource) ->
            // Resolve the numeric source, then project to a localised
            // string via the Intl (Fable) / Globalization (.NET) formatter. The
            // resolved string is cast to 'T via unbox — only valid when 'T =
            // string (same constraint + failure shape as Binding.I18n).
            match resolveAt<float> (depth + 1) sources source with
            | Resolved n ->
                let localeTag =
                    match localeSource with
                    | LocaleSource.Explicit tag -> tag
                    | LocaleSource.Ambient -> sources.Locale

                // Phase 1533 — `Since` is the one `Format` case whose rendering is a
                // function of the HOST instant as well as of its source, so the
                // delta is taken here, where the instant lives, and `Formatting`
                // stays a pure projection of its arguments. The source is read as an
                // instant in whole Unix-epoch seconds (`Date`'s convention) and the
                // sign follows `Intl.RelativeTimeFormat`'s: negative is the past.
                //
                // An unset or unreadable host instant is `NotResolved`, for exactly
                // the reason `Binding.Now` gives above: a relative time computed
                // against an invented "now" is a plausible wrong answer, which is
                // worse than a visible placeholder.
                let projected =
                    match fmt with
                    | Format.Since _ ->
                        match Formatting.epochSecondsOfInstant sources.Now with
                        | Some nowEpoch -> Ok(Formatting.format localeTag fmt (n - nowEpoch))
                        | None -> Error()
                    | _ -> Ok(Formatting.format localeTag fmt n)

                match projected with
                | Error() -> NotResolved
                | Ok formatted ->

                    try
                        Resolved(unbox<'T> (box formatted))
                    with ex ->
                        Errored(
                            sprintf
                                "Format binding produced a string that did not unbox to the expected type (Binding.Format is constrained to Binding<string>): %s"
                                ex.Message
                        )
            | NotResolved -> NotResolved
            | Errored m -> Errored m
            | I18nUnresolved k -> I18nUnresolved k
        | Binding.Transform(source, pipeline, parameters) ->
            // Phase 282 / Phase 3359 — the declarative Compute layer. Evaluate the serialisable
            // dataframe pipeline through the injected `IComputeEvaluator` (synchronous on .NET
            // and SSR; lazy dynamic-import on Fable browsers when unpreloaded), then surface
            // the result rows as `Row seq`.
            match evalTransformFrameAt (depth + 1) sources source pipeline (defaultArg parameters []) with
            | ComputePending -> unresolvedCompute ()
            | ComputeFailed m -> Errored m
            | ComputeOk result ->
                // Phase 2976 — the rows keep the result's column order (`TableRows`).
                try
                    Resolved(unbox<'T> (box (TableRows.OfTable result)))
                with ex ->
                    Errored(
                        sprintf
                            "Transform binding produced rows that did not unbox to the expected type (Binding.Transform is constrained to Binding<Row seq>): %s"
                            ex.Message
                    )
        // Fuaran-UI Phase 1534 — the scalar expression. This is the GENERIC arm, for
        // a slot that reached the resolver without a coercion (`Binding<string>`
        // read directly, a `Query`'s accessor path): the cell is unboxed to `'T` the
        // way `Binding.Transform`'s rows are, and a mismatch is loud. A slot that
        // has a coercion — every text and numeric slot — goes through
        // `resolveScalarWith` below and gets `cellToText` / `cellToFloat` /
        // `cellToBool` instead, which is where the string/float/bool conversions
        // live. A NULL result is `NotResolved`, matching what the scalar Transform
        // path already does with a null cell: the slot's empty state, not an error.
        | Binding.Expr(expr, parameters) ->
            match evalExprCellAt (depth + 1) sources expr (defaultArg parameters []) with
            | ComputePending -> unresolvedCompute ()
            | ComputeFailed m -> Errored m
            | ComputeOk Fuaran.Core.Cell.Null -> NotResolved
            | ComputeOk cell ->
                try
                    Resolved(unbox<'T> (cellToObj cell))
                with ex ->
                    Errored(
                        sprintf
                            "Expr binding produced a %s cell that did not unbox to this slot's type — an Expr resolves through the slot's own coercion in a text or numeric slot; here the value is taken as-is: %s"
                            (match cell with
                             | Fuaran.Core.Int _ -> "int"
                             | Fuaran.Core.Float _ -> "float"
                             | Fuaran.Core.Cell.Bool _ -> "bool"
                             | Fuaran.Core.Str _ -> "string"
                             | Fuaran.Core.Cell.Date _ -> "date"
                             | Fuaran.Core.Cell.Timestamp _ -> "timestamp"
                             | Fuaran.Core.Cell.Null -> "null"
                             | Fuaran.Core.Cell.Decimal _ -> "decimal"
                             | Fuaran.Core.Cell.Int64 _ -> "int64")
                            ex.Message
                    )
        | Binding.Invoke(capabilityId, args) ->
            // Phase 283 — dispatch a host-registered capability for a value. The host invoker resolves
            // (capabilityId, args) to a `Deferred<obj>`; map `Pending` → `NotResolved` (the node's
            // `onLoading`), `Ready` → `Resolved`, `Error` → `Errored` (its `onError`) — reusing the
            // `StateBehaviour` surface, no new node. The default invoker is `Pending` until a host
            // (the AiTools registry) wires real dispatch + Phase-27 replay.
            match sources.CapabilityInvoker capabilityId (args |> List.map (fun (a: InvokeArg) -> a.Addr, a.Value)) with
            | Fuaran.UI.Types.Deferred.Pending -> NotResolved
            | Fuaran.UI.Types.Deferred.Error m -> Errored m
            | Fuaran.UI.Types.Deferred.Ready v ->
                try
                    Resolved(unbox<'T> v)
                with ex ->
                    Errored(sprintf "Invoke '%s' result did not unbox to the expected type: %s" capabilityId ex.Message)

/// The shared Transform evaluation (Phase 282/424 machinery, extracted in Phase 632 so the
/// rows path and the scalar path evaluate identically): resolve each `parameters` entry's
/// scalar `from` binding to a `Cell` and build the evaluation env; a param whose source is
/// `NotResolved` (an unset choice filter) is *unbound* — every `filter` step referencing an
/// unbound param is PRUNED (the one lenient "unset filter ⇒ no constraint" rule — Core stays
/// strict), while a *non-filter* step referencing an unbound param surfaces Core's
/// `UnboundParam` loudly (never silent). A non-scalar or `Errored` param source, a `Ref`
/// source (deferred — Phase 282 evaluates Embedded), and an evaluator error are all `Error`.
///
/// Phase 610 — a param source that resolves to a LIST (a multi-select chip's selection) is a
/// LIST param. It never enters the scalar env: it resolves by SUBSTITUTION through
/// `Transform.substituteListParams` (`InParam(x, n)` -> `InList(x, <items as literals>)`) before
/// the prune below, which is how Core specifies a list param (fuaran-core#91) rather than a second
/// evaluation env. An EMPTY selection is treated as UNBOUND rather than substituted to
/// `InList(x, [])`: "nothing selected" is the absence of a constraint, not a constraint no row
/// satisfies — the same lenient rule an unset scalar chip already gets, so deselecting everything
/// shows the unfiltered table rather than an empty one. A list bound to a name the pipeline reads
/// as a SCALAR `param` (or a scalar bound to one it reads as an `in`/`param`) substitutes nothing
/// and reaches Core's strict `UnboundParam` — loud, never a silent wrong scoping.
and private evalTransformFrameAt
    (depth: int)
    (sources: BindingSources)
    (source: TransformSource)
    (pipeline: Fuaran.Compute.Transform list)
    (parameters: TransformParam list)
    : ComputeEvalOutcome<Fuaran.Core.Table> =
    evalTransformFrameWithinAt depth TransformBudget.defaults sources source pipeline parameters

/// `evalTransformFrame` under an EXPLICIT budget (Phase 1532). The budgeted form
/// is the real one; the arity above is it at `TransformBudget.defaults`, which
/// is what keeps "the default is a real limit" a property of the code rather
/// than a claim about it — there is one evaluation path, entered at two arities.
and private evalTransformFrameWithinAt
    (depth: int)
    (budget: TransformBudget)
    (sources: BindingSources)
    (source: TransformSource)
    (pipeline: Fuaran.Compute.Transform list)
    (parameters: TransformParam list)
    : ComputeEvalOutcome<Fuaran.Core.Table> =
    match tryComputeEvaluatorOf sources with
    | None ->
        markComputeEvaluatorNeeded ()
        ComputePending
    | Some evaluator ->
        match transformParamsAt depth sources parameters with
        | Error m -> ComputeFailed m
        | Ok(env, listEnv, unbound) ->

            // Phase 610 — bound LIST params resolve by substitution BEFORE the prune. A substituted
            // `InParam` becomes an `InList` and so names no param at all, while an unbound one
            // survives as `InParam` and is caught by the prune under its own name — which is
            // why one `paramsOf`-driven prune covers both param kinds with no second rule. Then
            // every `filter` step whose params include an unbound name is pruned (unset filter ⇒ no
            // constraint). Phase 2749 — the rule is `Derivation.effectivePipeline`, the one the
            // derivation trace reports step by step, so the two cannot disagree about what ran.
            let pipeline = Fuaran.UI.Derivation.effectivePipeline listEnv unbound pipeline

            // Phase 1532 — the budget is checked HERE, between the resolved input and
            // the evaluator, because that is the only place both quantities are
            // known: the pipeline has been pruned (an unbound filter is gone, so the
            // step count is the one that will actually run) and the input table has
            // been resolved (so the row count is the real one, not the tree's claim
            // about it). Checking earlier would measure a pipeline that is not the
            // one evaluated; checking inside the evaluator is not available, because
            // the evaluator is a separately published package this tier consumes.
            //
            // Phase 1890 — the input arrives PREPARED, once per source per render
            // (`PreparedSources`), and evaluates through `evalPrepared`: the same
            // resolver, env and pipeline as `evalPipelineInEnv` over the table it
            // stands for, the same cells and the same errors (Compute's own
            // contract, and this tier's corpus parity suite). Its row count is the
            // table's, so the budget reads exactly what it read before.
            let evalTable (input: Fuaran.Compute.Prepared) : Result<Fuaran.Core.Table, string> =
                let inputTable = evaluator.ToTable input

                match TransformBudget.check budget (Fuaran.Core.Table.rowCount inputTable) (List.length pipeline) with
                | Error refusal -> Error refusal
                | Ok() ->
                    match evaluator.EvalPrepared(Fuaran.UI.Derivation.noResolve, env, pipeline, input) with
                    | Error e -> Error("Transform evaluation failed: " + evaluator.FormatError e)
                    | Ok result -> Ok result

            // Phase 1761 — the effective pipeline CLOSED over its environment: every
            // bound scalar param substituted as a literal.
            let closedPipeline, closed = closeOver env pipeline

            // The store path, shared by both source arms (Phase 1586 for `Live`,
            // Phase 1761 for `Data`).
            let evalSite (siteKey: string) (input: Fuaran.Compute.Prepared) : Result<Fuaran.Core.Table, string> =
                match sources.LiveTransforms with
                | Some store when closed ->
                    let inputTable = evaluator.ToTable input

                    match
                        TransformBudget.check budget (Fuaran.Core.Table.rowCount inputTable) (List.length pipeline)
                    with
                    | Error refusal -> Error refusal
                    | Ok() ->
                        let evaluated =
                            match store with
                            | :? Fuaran.UI.PreparedLiveTransformStore as preparedStore ->
                                match preparedStore.TryEvaluatePrepared(siteKey, closedPipeline, input) with
                                | Some res -> res
                                | None -> store.Evaluate(siteKey, closedPipeline, inputTable)
                            | _ -> store.Evaluate(siteKey, closedPipeline, inputTable)

                        evaluated |> Result.mapError (fun e -> "Transform evaluation failed: " + e)
                | _ -> evalTable input

            match
                transformInputAt depth evaluator sources source
                |> Result.bind (fun (input, siteKeyOf) -> evalSite (siteKeyOf closedPipeline) input)
            with
            | Ok result -> ComputeOk result
            | Error m -> ComputeFailed m

/// A Transform's `parameters` resolved to the evaluation environment (Phase 282/424/610, extracted
/// in Phase 2749 so the derivation trace reads exactly the environment the slot evaluates under):
/// the bound scalar params, the bound LIST params, and the names left unbound.
and private transformParamsAt
    (depth: int)
    (sources: BindingSources)
    (parameters: TransformParam list)
    : Result<Map<string, Fuaran.Core.Cell> * Map<string, Fuaran.Core.Cell list> * Set<string>, string> =
    // Phase 610 — coerce a resolved LIST source to `Cell list`. Routed through
    // [[jvalOfResolved]], the total store-value lift both pipelines already share (Phase
    // 818/1085), so a browser array, an F# list under Fable, the server store's `obj list`
    // lowering and a genuine `JArr` all land on one shape rather than on four type tests that
    // would drift apart per host. A non-array, or an array holding a non-scalar item, is `None`
    // and keeps the pre-existing loud "non-scalar value" error.
    //
    // Phase 2755 — a KNOT LIST (a `Curve` field's value, an array of `[x, y]` pairs) is the one
    // array of arrays admitted: its pairs are flattened, in order, to the `x0, y0, x1, y1, …`
    // cells the compute layer reads a knot parameter from (`InterpolateParam`). It is the same
    // list environment and the same substitution `InParam` uses, so no second mechanism; any
    // other nested array keeps the error.
    let resolvedToCells (v: obj) : Fuaran.Core.Cell list option =
        let scalars (items: JVal list) =
            let cells = items |> List.map jvalToCell

            if cells |> List.forall Option.isSome then
                Some(cells |> List.map Option.get)
            else
                None

        match jvalOfResolved v with
        | Some(JArr items) when
            not items.IsEmpty
            && items
               |> List.forall (fun item ->
                   match item with
                   | JArr [ _; _ ] -> true
                   | _ -> false)
            ->
            items
            |> List.collect (fun item ->
                match item with
                | JArr pair -> pair
                | _ -> [])
            |> scalars
        | Some(JArr items) -> scalars items
        | _ -> None

    let rec resolveParams
        (env: Map<string, Fuaran.Core.Cell>)
        (listEnv: Map<string, Fuaran.Core.Cell list>)
        (unbound: Set<string>)
        remaining
        =
        match remaining with
        | [] -> Ok(env, listEnv, unbound)
        | (p: TransformParam) :: rest ->
            let name = p.Name

            let taken =
                match resolveAt<obj> depth sources (objOfJValBindingAt depth p.From), p.Field with
                // Phase 3255 (D93) — one member of the value. A value or a member that is
                // null is one nothing has set.
                | Resolved v, Some _ when isNull v -> NotResolved
                | Resolved v, Some field ->
                    match membersOfResolved v with
                    | Some at ->
                        match at field with
                        | Some held -> Resolved held
                        | None -> NotResolved
                    | None ->
                        Errored(
                            sprintf "Transform param '%s' field '%s' reads a value that is not an object" name field
                        )
                | Errored m, _ -> Errored(sprintf "Transform param '%s' source errored: %s" name m)
                | other, _ -> other

            match taken with
            | Resolved v ->
                match resolvedToCell v with
                | Some cell -> resolveParams (Map.add name cell env) listEnv unbound rest
                | None ->
                    match resolvedToCells v with
                    // The empty selection is UNBOUND, not an empty membership set (see above).
                    | Some [] -> resolveParams env listEnv (Set.add name unbound) rest
                    | Some cells -> resolveParams env (Map.add name cells listEnv) unbound rest
                    | None ->
                        let whose =
                            match p.Field with
                            | Some field -> sprintf "Transform param '%s' field '%s'" name field
                            | None -> sprintf "Transform param '%s'" name

                        Error(whose + " resolved to a non-scalar value")
            | NotResolved -> resolveParams env listEnv (Set.add name unbound) rest
            | Errored m -> Error m
            | I18nUnresolved k -> Error(sprintf "Transform param '%s' source is an unresolved i18n key '%s'" name k)

    resolveParams Map.empty Map.empty Set.empty parameters

/// A Transform's source resolved to the PREPARED table its pipeline reads, with the rule that
/// names its store site over a pipeline (Phase 1586 / 1761). Extracted in Phase 2749 so the
/// derivation trace reads exactly the input the slot evaluates over.
and private transformInputAt
    (depth: int)
    (evaluator: IComputeEvaluator)
    (sources: BindingSources)
    (source: TransformSource)
    : Result<Fuaran.Compute.Prepared * (Fuaran.Compute.Transform list -> string), string> =
    // Phase 1890 / Phase 3060 / Phase 3359 — every site over one source object
    // shares one prepared input keyed directly on `from` object identity
    // (`PreparedSources`), prepared through the injected `IComputeEvaluator`.
    let prepared (from: obj) (toTable: unit -> Result<Fuaran.Core.Table, string>) =
        PreparedSources.prepareWith evaluator.Prepare from toTable

    match source with
    | TransformSource.Data(Fuaran.Core.Ref name) ->
        Error(
            sprintf "Transform 'Ref' source '%s' is not host-resolved yet (Phase 282 evaluates Embedded sources)" name
        )
    // Phase 1761 — a STATIC source consults the store too. Its rows never
    // change, so what moves between renders is the environment, and the
    // closed pipeline above is what carries it: an unchanged key over an
    // unchanged table is the store's `ReusedPrior`, evaluating nothing.
    | TransformSource.Data(Fuaran.Core.Embedded inputTable) ->
        prepared (box inputTable) (fun () -> Ok inputTable)
        |> Result.map (fun input -> input, Fuaran.UI.BindingWalk.dataSiteKey inputTable)
    // Phase 818 — the LIVE source: resolve the preserved binding against
    // the reactive stores (through the store-reading erasure, so raw store
    // values stay raw) and evaluate over the CURRENT data; an unwritten
    // store falls back to the decode-time initial snapshot, which is what
    // makes SSR byte-identical to the Phase-815 snapshot semantics. The
    // renderer's reactive key walk subscribes the source binding's channel
    // keys, so a store write re-evaluates every reader.
    | TransformSource.Live(binding, initial) ->
        let fromInitial () =
            match initial with
            | Fuaran.Core.Embedded t -> prepared (box t) (fun () -> Ok t)
            | Fuaran.Core.Ref name ->
                Error(sprintf "Transform live source initial snapshot is a non-host-resolved 'ref' ('%s')" name)

        // Phase 1891 — a State slot holding a prepared VERSION (an edited
        // grid's live table, written whole by a host's edit log) is the input
        // itself, read before the resolver lifts it to rows for every other
        // reader of the key: nothing to lift, and no second preparation that
        // would lose the chunks the version shares with the one before it,
        // which is what lets a session store refresh the site from the edit
        // rather than by diffing.
        let heldVersion =
            match binding with
            | Binding.State(key, _) ->
                match Map.tryFind key sources.State with
                | Some(:? Fuaran.Compute.Prepared as version) -> Some version
                | _ -> None
            | _ -> None

        let inputR =
            match heldVersion with
            | Some version -> Ok version
            | None ->
                match resolveAt<obj> depth sources (objOfJValBindingAt depth binding) with
                // Phase 1085 — an ABSENT resolved value is the initial snapshot,
                // not an error. `Binding.State(key, None)` on a slot nothing has
                // seeded or written resolves to the slot's default
                // representation (`null`) rather than to `NotResolved`, so
                // without this arm the bare wire spelling
                // `{"$type":"State","key":k}` — the one this phase makes
                // decodable, and the one FUARAN106's own remedy tells an author
                // to write — would refuse where `"defaultValue": []` renders the
                // empty table. Two spellings of "I read this key and carry no
                // data of my own" must resolve alike.
                //
                // DELIBERATELY the quiet arm, and the choice is FUARAN105's:
                // that rule's own contract already says a default-less source
                // "decodes to `TransformLive.emptySource`" and names the
                // resulting zero as a pre-emit WARNING. Making the resolver loud
                // instead would put the resolver and the shipped validator in
                // flat contradiction inside one binary — the exact defect class
                // 1075 closed when it widened FUARAN105 rather than leaving it.
                // The loudness lives at authoring time, where it can name the
                // key and the remedy; a raw `null` at render time can name
                // neither.
                | Resolved v when isNull v -> fromInitial ()
                | Resolved v -> prepared v (fun () -> liveValueToTable v)
                | NotResolved -> fromInitial ()
                | Errored m -> Error(sprintf "Transform live source errored: %s" m)
                | I18nUnresolved k -> Error(sprintf "Transform live source is an unresolved i18n key '%s'" k)

        // Phase 1586 — the live path consults the session-held store before
        // it evaluates. Phase 1179 shipped the incremental seam behind a
        // store but wired it only in the server-driven tier, so a
        // client-rendered tree with a live source still paid the whole
        // pipeline on every render — the cost 1179 was built to remove.
        //
        // TWO CONDITIONS, and the second is the load-bearing one.
        //
        // A store must be furnished: absence is not a degraded mode, it is
        // today's path unchanged, which is what makes the slot additive in
        // behaviour and not only in shape.
        //
        // And the pipeline must be CLOSED. The seam evaluates in the empty
        // environment (`Incremental.primeOn` / `refreshOn` are `prime` /
        // `refresh` at `Map.empty`), so handed the pipeline with its scalar
        // params still standing it would answer a different question from
        // the one `evalTable` asks. Until Phase 1761 a live source under a
        // bound param therefore evaluated in full whether a store was
        // furnished or not; since 1761 the store is handed the CLOSED
        // pipeline (`closedPipeline` above — every bound scalar substituted
        // under Core's certified substitution law), which is the same
        // question asked in the seam's own environment. LIST params resolve
        // by substitution INTO the pipeline before either, as they always
        // did.
        //
        // The site key is the renderer's ONE rule (Phase 1586) over that
        // closed pipeline; the store's own key rule is the `site` string it
        // is handed, exactly as the server-driven tier hands it. With no
        // params bound the closed pipeline IS the effective one, so every
        // unparameterised site keeps the key it had.
        inputR
        |> Result.map (fun input -> input, Fuaran.UI.BindingWalk.liveSiteKey binding)

/// Fuaran-UI Phase 1534 — evaluate a `Binding.Expr` to ONE cell.
///
/// It is `evalTransformFrame` over a one-row frame and a two-step pipeline, and
/// that is the whole implementation on purpose: param resolution, the list-param
/// substitution, the unbound-name handling and the evaluator are then literally
/// the same code the pipeline runs, so an expression cannot mean one thing
/// inside a `derive` and another inside an `Expr`. A second evaluator here would
/// be a second thing to specify, certify on five hosts, and keep in step.
///
/// The frame carries one column of one row so `derive` has a row to produce; the
/// expression never reads it (a `Col` reference is refused at decode), and the
/// trailing `project` drops it so what comes back is 1×1 by construction rather
/// than by inspection.
and private evalExprCellAt
    (depth: int)
    (sources: BindingSources)
    (expr: Fuaran.Compute.ColExpr)
    (parameters: TransformParam list)
    : ComputeEvalOutcome<Fuaran.Core.Cell> =
    // Phase 2749 — the pipeline and the frame are `Derivation`'s, the ones the
    // derivation trace reports for an `Expr`.
    let pipeline = Fuaran.UI.Derivation.exprPipeline expr

    // Phase 1761 — the one-row frame is not a SITE, and is kept out of the
    // store the `Data` arm now consults: a 1x1 evaluation costs less than the
    // key that would name it, and a session's bounded store is for the tables
    // that are worth keeping.
    //
    // Phase 1890 / Phase 3060 — `Derivation.exprFrame` is one value for the process, so
    // every `Expr` shares one prepared input keyed directly on `exprFrame`'s object identity.
    let narrowed =
        propagateComputeEvaluator sources { sources with LiveTransforms = None }

    match
        evalTransformFrameWithinAt
            depth
            TransformBudget.defaults
            narrowed
            (TransformSource.Data(Fuaran.Core.Embedded Fuaran.UI.Derivation.exprFrame))
            pipeline
            parameters
    with
    | ComputePending -> ComputePending
    | ComputeFailed m -> ComputeFailed(exprMessage m)
    | ComputeOk result ->
        // The column is there by construction — `derive` writes it and `project`
        // keeps only it — so its ABSENCE is a broken invariant in this function,
        // never a null result. Defaulting to `Null` here would render the
        // invariant break as the slot's ordinary empty state and hide it
        // completely; it is exactly the kind of quiet default that surfaces
        // months later as a different bug.
        match Fuaran.Core.Table.tryColumn "__value" result with
        | Some col -> ComputeOk(Fuaran.Core.Column.cell 0 col)
        | None ->
            ComputeFailed(
                sprintf
                    "Expr evaluation produced no result column (columns present: %s) — a host defect, not a document one"
                    (Fuaran.Core.Table.columnNames result |> String.concat ", ")
            )

let resolve<'T> (sources: BindingSources) (binding: Binding<'T>) : Resolution<'T> = resolveAt 1 sources binding

let private evalTransformFrame
    (sources: BindingSources)
    (source: TransformSource)
    (pipeline: Fuaran.Compute.Transform list)
    (parameters: TransformParam list)
    : ComputeEvalOutcome<Fuaran.Core.Table> =
    evalTransformFrameAt 1 sources source pipeline parameters

let private transformParams
    (sources: BindingSources)
    (parameters: TransformParam list)
    : Result<Map<string, Fuaran.Core.Cell> * Map<string, Fuaran.Core.Cell list> * Set<string>, string> =
    transformParamsAt 1 sources parameters

let private transformInput
    (evaluator: IComputeEvaluator)
    (sources: BindingSources)
    (source: TransformSource)
    : Result<Fuaran.Compute.Prepared * (Fuaran.Compute.Transform list -> string), string> =
    transformInputAt 1 evaluator sources source

let private evalExprCell
    (sources: BindingSources)
    (expr: Fuaran.Compute.ColExpr)
    (parameters: TransformParam list)
    : ComputeEvalOutcome<Fuaran.Core.Cell> =
    evalExprCellAt 1 sources expr parameters

/// Phase 2749 — the RESOLVED sources a pipeline binding's derivation trace
/// reads: the input table and the parameter environment, through the same
/// parameter resolution and the same source resolution (prepared once per
/// render) the slot's own evaluation uses, so the trace's last step is the
/// value the slot shows. An `Expr` reads `Derivation.exprFrame`. A binding
/// with no pipeline, a param whose source errored and a `Ref` source are
/// `Error`, worded as the slot's own resolution words them.
let derivationSources
    (sources: BindingSources)
    (binding: Binding<'T>)
    : Result<Fuaran.UI.Derivation.DerivationSources, string> =
    let over (source: TransformSource) (parameters: TransformParam list option) =
        match tryComputeEvaluatorOf sources with
        | None ->
            markComputeEvaluatorNeeded ()
            Error noComputeEvaluatorMessage
        | Some evaluator ->
            transformParams sources (defaultArg parameters [])
            |> Result.bind (fun (env, lists, unbound) ->
                transformInput evaluator sources source
                |> Result.map (fun (input, _) ->
                    ({ Input = evaluator.ToTable input
                       Env = env
                       Lists = lists
                       Unbound = unbound
                       Resolve = Fuaran.UI.Derivation.noResolve }
                    : Fuaran.UI.Derivation.DerivationSources)))

    match binding with
    | Binding.Transform(source, _, parameters) -> over source parameters
    | Binding.Expr(_, parameters) ->
        over (TransformSource.Data(Fuaran.Core.Embedded Fuaran.UI.Derivation.exprFrame)) parameters
        |> Result.mapError exprMessage
    | other ->
        match Fuaran.UI.Derivation.pipelineOf other with
        | Error refusal -> Error(Fuaran.UI.Derivation.DerivationRefusal.describe refusal)
        | Ok _ -> Error "a pipeline binding reached the non-pipeline arm"

/// Phase 2749 — how a binding's value was computed, as this resolver resolves
/// it: `Derivation.trace` over `derivationSources`. `rows` asks for the table
/// after each step, at most that many rows of it (`None`: the schema half alone,
/// evaluating nothing). The evaluation is held to `TransformBudget.defaults`,
/// exactly as the slot's own is; a trace over the budget is `Unresolved` with
/// the budget's refusal.
let derivationTrace
    (rows: int option)
    (sources: BindingSources)
    (binding: Binding<'T>)
    : Result<Fuaran.UI.Derivation.DerivationTrace, Fuaran.UI.Derivation.DerivationRefusal> =
    match Fuaran.UI.Derivation.pipelineOf binding with
    | Error refusal -> Error refusal
    | Ok(_, pipeline) ->
        match derivationSources sources binding with
        | Error m -> Error(Fuaran.UI.Derivation.DerivationRefusal.Unresolved m)
        | Ok resolved ->
            match rows with
            | None -> Fuaran.UI.Derivation.traceSchema resolved binding
            | Some _ ->
                let budget =
                    TransformBudget.check
                        TransformBudget.defaults
                        (Fuaran.Core.Table.rowCount resolved.Input)
                        (List.length (Fuaran.UI.Derivation.effectivePipeline resolved.Lists resolved.Unbound pipeline))

                match budget with
                | Error refusal -> Error(Fuaran.UI.Derivation.DerivationRefusal.Unresolved refusal)
                | Ok() ->
                    match tryComputeEvaluatorOf sources with
                    | Some evaluator ->
                        Fuaran.UI.Derivation.traceWith (pipelineEvaluatorOf evaluator) rows resolved binding
                    | None ->
                        markComputeEvaluatorNeeded ()
                        Error(Fuaran.UI.Derivation.DerivationRefusal.Unresolved noComputeEvaluatorMessage)

/// Phase 2751 — the marks of the live refresh that produced `binding`'s value:
/// the site the slot's own evaluation asked the store about (the same param
/// resolution, the same closed pipeline, the same site key), looked up on a
/// store that reports them ([[RefreshMarksStore]]). The outer `None` says the
/// binding reads no reporting site — no pipeline, a pipeline that does not
/// close, or a store that does not report; `Some None` is a reporting site
/// whose last refresh marked nothing. Reads the store's record of its last
/// evaluation and evaluates nothing, so call it after the slot has resolved in
/// the same render.
let refreshMarks (sources: BindingSources) (binding: Binding<'T>) : RefreshMarks option option =
    match sources.LiveTransforms, binding with
    | Some store, Binding.Transform(source, pipeline, parameters) ->
        match box store, tryComputeEvaluatorOf sources with
        | (:? RefreshMarksStore as reporting), Some evaluator ->
            match transformParams sources (defaultArg parameters []) with
            | Error _ -> None
            | Ok(env, listEnv, unbound) ->
                let closedPipeline, closed =
                    closeOver env (Fuaran.UI.Derivation.effectivePipeline listEnv unbound pipeline)

                if not closed then
                    None
                else
                    match transformInput evaluator sources source with
                    | Ok(_, siteKeyOf) -> Some(reporting.LastRefresh(siteKeyOf closedPipeline))
                    | Error _ -> None
        | _ -> None
    | _ -> None

/// Phase 818 — resolve a `Binding<JVal>` (a `SetState.valueFrom` source) against
/// the stores at `obj` through the store-reading erasure, lifting the resolved
/// raw store value back to `JVal`. An unliftable value is `Errored` — loud, the
/// Phase-427 mismatch posture — never a silent wrong write.
let resolveJVal (sources: BindingSources) (binding: Binding<JVal>) : Resolution<JVal> =
    match resolve<obj> sources (objOfJValBinding binding) with
    | Resolved v ->
        (match jvalOfResolved v with
         | Some jv -> Resolved jv
         | None ->
             Errored
                 "the binding resolved to a value with no wire representation (a host object) — it cannot be written as a derived state value")
    | NotResolved -> NotResolved
    | Errored m -> Errored m
    | I18nUnresolved k -> I18nUnresolved k

/// Best-effort `tryResolve` — returns `Some` for `Resolved`, otherwise `None`.
/// Convenience for renderer call sites that treat NotResolved + Errored
/// identically (e.g. simple fall-through to the empty-state placeholder).
let tryResolve<'T> (sources: BindingSources) (binding: Binding<'T>) : 'T option =
    match resolve<'T> sources binding with
    | Resolved value -> Some value
    | NotResolved
    | Errored _
    | I18nUnresolved _ -> None

/// A form control's value, read through the typed VIEW of the field's
/// `Binding<JVal>` (`FieldValue.text` / `number` / `bool` …). The view's State
/// arm carries no decoder, but the key it reads holds a wire value when the
/// field's seed or an `Action.SetState` wrote it (`JStr "INC-4471"`) and the raw
/// payload when the client's own edit did (`"INC-4471"`). The generic unbox
/// cannot read the first: on .NET it throws and the control shows nothing, and
/// under Fable it is erased, so the union object itself became the control's
/// value. A stored `JVal` reads through the field's own payload `decode`, and
/// one it cannot read (a composite in a scalar field) is an error rather than
/// an object handed to the control; every other value and binding resolves as
/// `resolve` does. Public because the client renderer's own widget reads
/// (`Fuaran.UI.Renderer`) take the same route as the shared control plans.
let resolveFieldValue<'T>
    (decode: JVal -> 'T option)
    (sources: BindingSources)
    (binding: Binding<'T>)
    : Resolution<'T> =
    match binding with
    | Binding.State(key, _) ->
        match Map.tryFind key sources.State with
        | Some(:? JVal as stored) ->
            match decode stored with
            | Some v -> Resolved v
            | None -> Errored(sprintf "State '%s' holds a wire value this control's payload cannot read" key)
        | _ -> resolve<'T> sources binding
    | other -> resolve<'T> sources other

/// `resolveFieldValue` as an option, the shape the control plans read.
let tryResolveFieldValue<'T> (decode: JVal -> 'T option) (sources: BindingSources) (binding: Binding<'T>) =
    match resolveFieldValue decode sources binding with
    | Resolved value -> Some value
    | NotResolved
    | Errored _
    | I18nUnresolved _ -> None

/// Phase 3255 (D93) — the pair a range control's slot holds, read end by end: an end it
/// does not hold is NaN, or the empty text, and a value that is no pair holds neither.
/// The slot may hold the control's own record, the object a chart wrote, or what a
/// browser made of either.
let private pairHeld (sources: BindingSources) (binding: Binding<JVal>) (name: string) : JVal option =
    match resolve<obj> sources (objOfJValBinding binding) with
    | Resolved v when not (isNull v) ->
        membersOfResolved v
        |> Option.bind (fun at -> at name)
        |> Option.bind jvalOfResolved
    | _ -> None

let rangeHeld (sources: BindingSources) (binding: Binding<RangePair>) : RangePair =
    let held name =
        pairHeld sources (FieldValue.ofRange binding) name
        |> Option.bind FieldValue.decodeNumber
        |> Option.defaultValue System.Double.NaN

    { Max = held "max"; Min = held "min" }

let dateRangeHeld (sources: BindingSources) (binding: Binding<DateTimeRangePair>) : DateTimeRangePair =
    let held name =
        pairHeld sources (FieldValue.ofDateRange binding) name
        |> Option.bind FieldValue.decodeText
        |> Option.defaultValue ""

    { From = held "from"; To = held "to" }

/// Phase 2755 — a `Curve` field's knot list, resolved from its value slot. The store may hold the
/// value as a browser array, an F# list or a `JArr` (a control commits a `float list list`, a
/// seed arrives as JSON), so the value is lifted through `jvalOfResolved` — the one total lift the
/// list parameters use — and read with the wire's own knot codec. `None` when the slot resolves to
/// nothing a knot codec reads.
let tryResolveKnots (sources: BindingSources) (binding: Binding<JVal>) : (float * float) list option =
    match resolve<obj> sources (objOfJValBinding binding) with
    | Resolved v -> jvalOfResolved v |> Option.bind FieldValue.decodeKnots
    | NotResolved
    | Errored _
    | I18nUnresolved _ -> None

// ─── Scalar-slot resolution (Phase 632) ──────────────────────────────────────
//
// A `Binding.Transform` in a SCALAR slot (a `TextSource.Bound`, a Metric /
// LabelValueRow value) resolves to the lone cell of an exactly-1×1 pipeline
// result — the r42 shape (`filter → project [col] → limit 1`) and the global
// aggregate (`groupBy(keys: [], aggs: [one agg])`) are the two canonical
// terminals; no new wire vocabulary. The rule is LOUD on ambiguity (Phase-427
// posture — never a silent first cell) and renders absence for an empty
// result, except a trailing global single-`count` groupBy which resolves 0
// (the count of nothing is 0 — the host completes the SQL global-aggregate
// semantic Core's strict fold leaves empty).
//
// This is a DISTINCT entry point wired at the scalar call sites rather than a
// `typeof<'T>` dispatch inside `resolve` — type-directed detection does not
// survive Fable erasure (an `unbox<'T>` of the rows list would "succeed" for
// every 'T on Fable and silently render the rows array in a text slot).

/// Coerce a result cell to a text-slot string. Numbers format invariantly
/// (F# `string` is invariant-culture for IFormattable on .NET and the JS
/// number-to-string on Fable — the same digits for the wire-legal cell range).
let cellToText (c: Fuaran.Core.Cell) : Result<string, string> =
    match c with
    | Fuaran.Core.Str s -> Ok s
    | Fuaran.Core.Int i -> Ok(string i)
    | Fuaran.Core.Float f -> Ok(string f)
    | Fuaran.Core.Cell.Bool b -> Ok(if b then "true" else "false")
    | Fuaran.Core.Cell.Date s -> Ok s
    | Fuaran.Core.Cell.Timestamp s -> Ok s
    | Fuaran.Core.Cell.Decimal s -> Ok s
    | Fuaran.Core.Cell.Int64 i -> Ok(string i)
    | Fuaran.Core.Cell.Null -> Error "Transform yielded a null cell in a text slot"

/// Coerce a result cell to a numeric-slot float.
let cellToFloat (c: Fuaran.Core.Cell) : Result<float, string> =
    match c with
    | Fuaran.Core.Int i -> Ok(float i)
    | Fuaran.Core.Float f -> Ok f
    | Fuaran.Core.Str s ->
        Error(
            sprintf
                "Transform yielded a text cell ('%s') in a numeric slot — project a numeric column, or aggregate with count / sum / mean"
                s
        )
    | Fuaran.Core.Cell.Bool _ -> Error "Transform yielded a bool cell in a numeric slot"
    | Fuaran.Core.Cell.Date s
    | Fuaran.Core.Cell.Timestamp s ->
        Error(
            sprintf
                "Transform yielded a date cell ('%s') in a numeric slot — project a numeric column, or aggregate with count / sum / mean"
                s
        )
    | Fuaran.Core.Cell.Null -> Error "Transform yielded a null cell in a numeric slot"
    // Fuaran.Core 0.33.0 (D72): a decimal column is numeric; a numeric slot reads it at its
    // nearest float, as Core's own float readings of a decimal do.
    | Fuaran.Core.Cell.Decimal s ->
        match Fuaran.Core.DecimalText.tryToFloat s with
        | Some f -> Ok f
        | None -> Error(sprintf "Transform yielded a decimal cell ('%s') outside the float range in a numeric slot" s)
    // Fuaran.Core 0.48.0: a 64-bit integer is not read through a float, which would round it
    // past 2^53. A numeric slot reads one only after the pipeline casts it.
    | Fuaran.Core.Cell.Int64 i ->
        Error(
            sprintf
                "Transform yielded an int64 cell ('%d') in a numeric slot, which reads a float — cast it to float in the pipeline, or bind a text slot, which shows its exact digits"
                i
        )

/// Fuaran-UI Phase 1534 — the BOOLEAN coercion, the third of the trio beside
/// `cellToText` / `cellToFloat`. Strict: only a `Bool` cell is a boolean.
///
/// No truthiness. `0`, `""` and `"false"` are all refused rather than read as
/// `false`, because every language that has guessed at this has guessed
/// differently, and five hosts agreeing on a rendering is the whole point of the
/// corpus. The vocabulary already has the total spellings — `isNull` for
/// presence, a `=` comparison for a value, `not` for negation — so refusing here
/// costs an author nothing but the explicit operator.
let cellToBool (c: Fuaran.Core.Cell) : Result<bool, string> =
    match c with
    | Fuaran.Core.Cell.Bool b -> Ok b
    | Fuaran.Core.Int _
    | Fuaran.Core.Float _
    | Fuaran.Core.Cell.Decimal _
    | Fuaran.Core.Cell.Int64 _ ->
        Error
            "a numeric cell is not a boolean — compare it (`=`, `>`, `isNull`) rather than relying on a truthiness rule the hosts do not share"
    | Fuaran.Core.Str s ->
        Error(
            sprintf
                "a text cell ('%s') is not a boolean — compare it (`=`, `isNull`) rather than relying on a truthiness rule the hosts do not share"
                s
        )
    | Fuaran.Core.Cell.Date s
    | Fuaran.Core.Cell.Timestamp s -> Error(sprintf "a date cell ('%s') is not a boolean" s)
    | Fuaran.Core.Cell.Null -> Error "a null cell is not a boolean — test presence with `isNull`"

/// Coerce a resolved raw or wire scalar value through a scalar slot's coercion
/// (`cellToText` / `cellToFloat` / `cellToBool`) so neither .NET unboxing nor
/// Fable type erasure can drop a scalar or leak a non-scalar/wrong-typed runtime
/// value (Phase 2397).
let private coerceResolvedValue<'T>
    (sources: BindingSources)
    (label: string)
    (coerce: Fuaran.Core.Cell -> Result<'T, string>)
    (raw: obj)
    : Resolution<'T> =
    match resolvedToCell (stateValue sources raw) with
    | Some Fuaran.Core.Cell.Null -> NotResolved
    | Some cell ->
        match coerce cell with
        | Ok v -> Resolved v
        | Error m -> Errored(sprintf "%s: %s" label m)
    | None -> Errored(sprintf "%s holds a composite value, which a scalar slot cannot show" label)

/// Resolve a binding in a SCALAR slot, and name the field the value was read
/// from: `Binding.Transform` evaluates through the shared frame machinery and
/// interprets the result as one cell (see the section note above), and its
/// result's one schema entry is the BOUND FIELD (Phase 2209, WIRE_FORMAT
/// §3.6.27) — read from the same evaluation, so a slot that shows the field's
/// unit evaluates the pipeline once. Every other binding case resolves its
/// value through `coerceResolvedValue` (Phase 2397) so raw and wire scalars
/// project identically on .NET and Fable and composites are refused.
let rec resolveScalarWithField<'T>
    (coerce: Fuaran.Core.Cell -> Result<'T, string>)
    (sources: BindingSources)
    (binding: Binding<'T>)
    : Resolution<'T> * Fuaran.Core.Field option =
    match binding with
    // Fuaran-UI Phase 1534 — the scalar expression in a slot that has a
    // coercion. `Null` is `NotResolved` (the slot's empty state, exactly as a
    // null cell out of a scalar `Transform` is); an unbound param or a type
    // error is `Errored`, never a substituted default — a wrong number rendered
    // confidently is worse than a slot that says it could not be computed.
    | Binding.Expr(expr, parameters) ->
        let resolution =
            match evalExprCell sources expr (defaultArg parameters []) with
            | ComputePending -> unresolvedCompute ()
            | ComputeFailed m -> Errored m
            | ComputeOk Fuaran.Core.Cell.Null -> NotResolved
            | ComputeOk cell ->
                match coerce cell with
                | Ok v -> Resolved v
                | Error m -> Errored m

        resolution, None
    | Binding.Transform(source, pipeline, parameters) ->
        match evalTransformFrame sources source pipeline (defaultArg parameters []) with
        | ComputePending -> unresolvedCompute (), None
        | ComputeFailed m -> Errored m, None
        | ComputeOk result ->
            let names = Fuaran.Core.Table.columnNames result
            let rowCount = Fuaran.Core.Table.rowCount result
            let colCount = List.length names

            let field =
                match result.Schema with
                | [ only ] -> Some only
                | _ -> None

            let resolution =
                if rowCount = 1 && colCount = 1 then
                    let cell =
                        Fuaran.Core.Table.tryColumn (List.head names) result
                        |> Option.map (Fuaran.Core.Column.cell 0)
                        |> Option.defaultValue Fuaran.Core.Cell.Null

                    match cell with
                    | Fuaran.Core.Cell.Null -> NotResolved
                    | c ->
                        match coerce c with
                        | Ok v -> Resolved v
                        | Error m -> Errored m
                elif rowCount = 0 then
                    // The count of nothing is 0: Core's strict groupBy fold yields zero
                    // groups over an empty frame; a trailing global single-`count`
                    // aggregate completes to 0 here. Every other empty result is the
                    // slot's empty state ("filter matched nothing" renders as absence).
                    match List.tryLast pipeline with
                    | Some(Fuaran.Compute.GroupBy([], [ agg ])) when agg.Fn = Fuaran.Core.AggFn.Count ->
                        match coerce (Fuaran.Core.Int 0) with
                        | Ok v -> Resolved v
                        | Error m -> Errored m
                    | _ -> NotResolved
                else
                    Errored(
                        sprintf
                            "Transform in a scalar slot must yield exactly one row × one column (got %d×%d) — end the pipeline with `project` to one column + `limit` 1 (a row-field lookup), or aggregate with `groupBy` keys [] + one agg (count / sum / mean / first)"
                            rowCount
                            colCount
                    )

            resolution, field
    // Phase 2397 — a scalar slot resolves State, Filter, Local, and every other
    // binding through `coerceResolvedValue` rather than generic `unbox<'T>`.
    // Under Fable, `unbox<'T>` is erased, so a raw number or wire `JVal` stored
    // in State/Filter previously leaked into text slots and controls as a JS
    // number/union object and crashed string methods (`toLowerCase` / `trim` is
    // not a function); on .NET it threw and silently dropped the value.
    | Binding.State(key, defaultValue) ->
        let resolution =
            match Map.tryFind key sources.State with
            | Some raw -> coerceResolvedValue sources (sprintf "State '%s'" key) coerce raw
            | None ->
                match defaultValue with
                | Some d -> coerceResolvedValue sources (sprintf "State '%s' default" key) coerce (box d)
                | None -> NotResolved

        resolution, None
    | Binding.Filter(name, defaultValue) ->
        let resolution =
            match Map.tryFind name sources.Filters with
            | Some raw -> coerceResolvedValue sources (sprintf "Filter '%s'" name) coerce raw
            | None ->
                match defaultValue with
                | Some d -> coerceResolvedValue sources (sprintf "Filter '%s' default" name) coerce (box d)
                | None -> NotResolved

        resolution, None
    | Binding.Local(_, _, initialFrom, _, _, _, _) -> resolveScalarWithField coerce sources initialFrom
    | other ->
        let resolution =
            match resolve<'T> sources other with
            | Resolved v -> coerceResolvedValue sources "Binding" coerce (box v)
            | unresolved -> unresolved

        resolution, None

/// Resolve a binding in a SCALAR slot: `Binding.Transform` evaluates through the
/// shared frame machinery and interprets the result as one cell (see the section
/// note above); every other binding case resolves exactly as `resolve` does.
let resolveScalarWith<'T>
    (coerce: Fuaran.Core.Cell -> Result<'T, string>)
    (sources: BindingSources)
    (binding: Binding<'T>)
    : Resolution<'T> =
    fst (resolveScalarWithField coerce sources binding)

/// Scalar-slot resolution for a text slot (`TextSource.Bound` and friends).
let resolveScalarText (sources: BindingSources) (binding: Binding<string>) : Resolution<string> =
    resolveScalarWith cellToText sources binding

/// Scalar-slot resolution for a numeric slot (Metric / LabelValueRow values).
let resolveScalarFloat (sources: BindingSources) (binding: Binding<float>) : Resolution<float> =
    resolveScalarWith cellToFloat sources binding

/// Fuaran-UI Phase 1534 — scalar-slot resolution for a BOOLEAN slot. Completes
/// the trio so an `Expr` reaches a boolean slot through the same coercion seam a
/// text or numeric one does, rather than through the generic unbox.
let resolveScalarBool (sources: BindingSources) (binding: Binding<bool>) : Resolution<bool> =
    resolveScalarWith cellToBool sources binding

/// Resolve a ROWS slot (a `DataGrid` / `Chart` `source`) together with the
/// result schema its columns are read from (Phase 2209). A `Binding.Transform`
/// evaluates ONCE, through the same frame machinery `resolve` uses, and its
/// result's schema rides beside the rows; every other binding case resolves
/// exactly as `resolve` does, and has fields only where its value is rows read
/// off a table (`TableRows`, Phase 2976) — so a slot whose source resolves to
/// row objects has no bound field and renders as before.
let resolveRowsWithFields
    (sources: BindingSources)
    (binding: Binding<Row seq>)
    : Resolution<Row seq> * Fuaran.Core.Field list =
    match binding with
    | Binding.Transform(source, pipeline, parameters) ->
        match evalTransformFrame sources source pipeline (defaultArg parameters []) with
        | ComputePending -> unresolvedCompute (), []
        | ComputeFailed m -> Errored m, []
        | ComputeOk result -> Resolved(TableRows.OfTable result :> Row seq), result.Schema
    // Phase 2976 — a `Query` (or any other source) whose value is rows read off a table carries
    // that table's schema, as a `Transform`'s result does.
    | other ->
        match resolve<Row seq> sources other with
        | Resolved rows as resolved -> resolved, carriedSchema rows
        | unresolved -> unresolved, []

/// Merge any dynamic chart marks carried on `sources.SourceAccounts` for a
/// query-bound `ChartSpec` after its authored `Annotations` (D113). When
/// `spec.Source` is not a `Binding.Query` or the source carries `Marks = []`,
/// `spec` is returned reference-identically.
let withSourceMarks<'Msg> (sources: BindingSources) (spec: ChartSpec<'Msg>) : ChartSpec<'Msg> =
    match spec.Source with
    | Binding.Query(name, _, _) when name <> Fuaran.UI.Defaults.NotProvidedSentinel ->
        match (Fuaran.UI.BindingSources.accountOf name sources).Marks with
        | [] -> spec
        | marks ->
            let existing = spec.Annotations |> Option.defaultValue []

            { spec with
                Annotations = Some(existing @ marks) }
    | _ -> spec

// ─── A bound field's metadata at the read sites (Phase 2209) ─────────────────
//
// WIRE_FORMAT §3.6.27, stated once for both renderers and both tiers of each:
// where a slot reads a value from a field that states a `label` or a `unit`
// (§3.6.26), the renderer shows them — a header reads "Payload mass (kg)", an
// axis names its unit, a KPI value carries it, and an accessible name says it.
// The tree's own text always wins; the field supplies only what the tree left
// unstated. Every clause fires only on a STATED label or unit, so a document
// whose fields state none renders byte-for-byte as it did before.
//
// These are pure functions over a resolved schema. Resolution itself stays in
// `resolveRowsWithFields` / `resolveScalarWithField`, which read the field from
// the evaluation the slot already performs.
module FieldDisplay =

    /// The unit text a renderer shows: the field's canonical unit text, unless
    /// it states none or states the dimensionless `1` — a pure number, where
    /// "(1)" beside it would tell a reader nothing.
    ///
    /// The canonical text is `UnitOfMeasure`'s own rendering — the value Core's
    /// `Unit.render` returns, which is defined as exactly this override. It is
    /// called directly because under Fable the module path `Fuaran.Core.Unit`
    /// resolves to the union case `FieldChange.Unit` instead of the module.
    let unitText (field: Fuaran.Core.Field) : string option =
        field.Unit
        |> Option.map (fun (u: Fuaran.Core.UnitOfMeasure) -> u.ToString())
        |> Option.filter (fun u -> u <> "1")

    /// The label when stated and non-empty, else the column name.
    let displayName (field: Fuaran.Core.Field) : string =
        match field.Label with
        | Some label when label <> "" -> label
        | _ -> field.Name

    /// The column title — `Payload mass (kg)` — which EXISTS only when the
    /// field states a non-empty label or has a unit text. `None` is the
    /// renderer's cue to draw exactly what it drew before §3.6.27.
    let columnTitle (field: Fuaran.Core.Field) : string option =
        match unitText field, field.Label with
        | Some unit, _ -> Some(displayName field + " (" + unit + ")")
        | None, Some label when label <> "" -> Some label
        | None, _ -> None

    let private titleOf (fields: Fuaran.Core.Field list) (name: string) : string option =
        fields |> List.tryFind (fun f -> f.Name = name) |> Option.bind columnTitle

    /// A `DataGrid` with each EMPTY header of a data column replaced by its bound
    /// field's column title. A non-empty `label` is the author's header and is
    /// kept verbatim; an action column reads no field (`GridColumn.dataField`).
    /// With no fields — a source that is not a `Transform` — the spec is
    /// returned unchanged.
    let withColumnHeaders (fields: Fuaran.Core.Field list) (spec: DataGridSpec<'Msg>) : DataGridSpec<'Msg> =
        if List.isEmpty fields then
            spec
        else
            let header (col: ColumnErased<'Msg>) =
                if col.Label <> "" then
                    col
                else
                    match Fuaran.UI.GridColumn.dataField col |> Option.bind (titleOf fields) with
                    | Some title -> { col with Label = title }
                    | None -> col

            { spec with
                Columns = List.map header spec.Columns }

    /// A `Chart` with each ABSENT axis title filled from its bound field's
    /// column title: x from `XField`, y from the first of `YFields` (the field
    /// the capitalised fallback names). A filled title is a STATED one, so it
    /// draws on a temporal x axis too. A declared title, whatever its arm, wins.
    ///
    /// Phase 3126 — where the series are stated one by one, each value axis is
    /// named from the first series read against it, whose own label wins as a
    /// title does. An axis of shares measures no column, so none names it.
    let withAxisTitles (fields: Fuaran.Core.Field list) (spec: ChartSpec<'Msg>) : ChartSpec<'Msg> =
        if List.isEmpty fields then
            spec
        else
            let fill (declared: TextSource option) (field: string option) =
                match declared with
                | Some _ -> declared
                | None -> field |> Option.bind (titleOf fields) |> Option.map TextSource.Literal

            let firstOn (secondary: bool) : string option =
                match spec.Series with
                | None when secondary -> None
                | None -> List.tryHead spec.YFields
                | Some series ->
                    series
                    |> List.tryFind (fun s -> Fuaran.UI.ChartColumns.isSecondary s = secondary)
                    |> Option.filter (fun s -> s.Label.IsNone)
                    |> Option.map _.Field

            { spec with
                XTitle = fill spec.XTitle (Some spec.XField)
                YTitle = fill spec.YTitle (if spec.Normalized then None else firstOn false)
                Y2Title = fill spec.Y2Title (firstOn true) }

    /// The unit a read VALUE carries: the bound field's unit text, where the
    /// slot's format does not state a unit of its own. `Currency`, `Percent`,
    /// `Duration`, `RelativeTime` and `DateTime` already say what the figure
    /// is, and `Custom` is the host's — a second unit would contradict or repeat.
    let valueUnit (format: CellFormat) (field: Fuaran.Core.Field option) : string option =
        match format with
        | CellFormat.None
        | CellFormat.Number _
        | CellFormat.SignificantDigits _ -> field |> Option.bind unitText
        | CellFormat.Currency _
        | CellFormat.Percent _
        | CellFormat.DateTime _
        | CellFormat.Duration _
        | CellFormat.RelativeTime _
        | CellFormat.Custom _ -> None

    /// `text` followed by a space and `unit`, when there is one.
    let withUnit (unit: string option) (text: string) : string =
        match unit with
        | Some u -> text + " " + u
        | None -> text

    /// A caption the tree left EMPTY, filled with the bound field's display
    /// name when the field states metadata (it has a column title). A non-empty
    /// caption is the author's and is returned unchanged.
    let caption (field: Fuaran.Core.Field option) (explicitCaption: string) : string =
        if explicitCaption <> "" then
            explicitCaption
        else
            match field with
            | Some f when Option.isSome (columnTitle f) -> displayName f
            | _ -> explicitCaption

// ─── Conditional presence and predicate branching (Phase 1535) ───────────────
//
// Two decisions a renderer takes BEFORE it draws anything, and both are here
// rather than in either renderer because the two renderers must agree
// byte-for-byte on them: a node the client draws and the server omits is a
// hydration mismatch, and the whole point of SSR parity is that neither host
// gets to have its own opinion.

/// Fuaran-UI Phase 1535 — the resolution of a node's `visible` predicate, or
/// `None` when the node declares none.
///
/// `None` is NOT the same as an unresolved predicate. A node with no `visible`
/// slot has nothing to say and nothing to warn about; a node whose predicate
/// could not be resolved has a broken document behind it, and a host may want to
/// say so.
let nodeVisibility<'Msg> (sources: BindingSources) (node: Node<'Msg>) : Resolution<bool> option =
    node.Visible |> Option.map (resolveScalarBool sources)

/// Fuaran-UI Phase 1535 — THE rule for whether a node reaches the output at all.
///
/// A node is removed ONLY on a resolved `false`. Absent, `NotResolved`,
/// `Errored` and `I18nUnresolved` all render, and that asymmetry is the whole
/// design rather than a leniency:
///
///   - A `false` is an author saying "not now", and removal is what they asked
///     for — no element, no placeholder, no `aria-hidden`, nothing in the layout
///     and nothing in the accessibility tree. (That is what makes `visible`
///     different from `accessibility.hidden`, which is `aria-hidden` over a node
///     that IS drawn and DOES occupy space.)
///   - Every other outcome is the renderer failing to answer the question, and
///     content that vanishes because a source was missing is the one failure a
///     reader cannot see, cannot report and cannot work around. Rendering the
///     node leaves the failure visible to somebody.
let isNodeVisible<'Msg> (sources: BindingSources) (node: Node<'Msg>) : bool =
    match nodeVisibility sources node with
    | Some(Resolved v) -> v
    | Some NotResolved
    | Some(Errored _)
    | Some(I18nUnresolved _)
    | None -> true

/// Fuaran-UI Phase 1535 — first-match-wins case selection for a `Switch`,
/// over BOTH kinds of case: a literal `match` compared against the already
/// resolved selector, and a `when` predicate evaluated here.
///
/// `selector` is the switch's resolved `on` value (`None` when it did not
/// resolve). A predicate case ignores it entirely — which is why a switch whose
/// cases are all predicates needs no selector at all.
///
/// A predicate case is taken ONLY on a resolved `true`; `false`, `NotResolved`
/// and `Errored` all fall through to the next case and ultimately to `default`.
/// Note this is the OPPOSITE default from `isNodeVisible` above, and deliberately
/// so: falling through here lands on a `default` branch the author wrote, so no
/// content disappears — whereas a node with no `visible` verdict has no fallback
/// to land on.
///
/// A case carrying neither `match` nor `when` can never be selected. The decoder
/// refuses that shape and FUARAN142 reports it pre-emit, so it is unreachable
/// from the wire; it is handled here rather than asserted away because a tree
/// built in-process can still hold one and a renderer is total by signature.
let selectSwitchCase<'Msg>
    (sources: BindingSources)
    (selector: string option)
    (cases: SwitchCase<'Msg> list)
    : Node<'Msg> option =
    cases
    |> List.tryPick (fun c ->
        match c.Match, c.When with
        | Some m, _ -> (if selector = Some m then Some c.Child else None)
        | None, Some predicate ->
            match resolveScalarBool sources predicate with
            | Resolved true -> Some c.Child
            | Resolved false
            | NotResolved
            | Errored _
            | I18nUnresolved _ -> None
        | None, None -> None)

/// Best-effort scalar text resolution — the `tryResolve` twin for text slots.
let tryResolveScalarText (sources: BindingSources) (binding: Binding<string>) : string option =
    match resolveScalarText sources binding with
    | Resolved value -> Some value
    | NotResolved
    | Errored _
    | I18nUnresolved _ -> None

/// Fuaran-UI Phase 1661 — the display string ONE `TextSource.I18n` argument
/// substitutes into its template.
///
/// A LITERAL argument — `Binding.Static (Some v)`, which is what the bare wire
/// form decodes to and what every pre-1661 document carries — projects through
/// exactly the scalar/composite rule the slot used before it was widened, so no
/// existing caption changes a character. Any other arm resolves through the same
/// store-reading erasure `Binding.I18n`'s own args take (`objOfJValBinding` and
/// `resolve<obj>`), and an unresolvable one substitutes the empty string rather
/// than leaving `{name}` visible in the sentence — the `Bound` arm's degradation
/// one level down.
///
/// `bool` is projected explicitly rather than through `string`, because `string`
/// disagrees with itself across the two pipelines (`"True"` on .NET, `"true"`
/// under Fable) and this slot's own literal arm has always spelled it lower-case.
let private i18nArgText (sources: BindingSources) (arg: Binding<JVal>) : string =
    let display (v: JVal) =
        match v with
        | JStr s -> s
        | JInt i -> string i
        | JFloat f -> string f
        | JBool b -> (if b then "true" else "false")
        | composite -> Json.render composite

    match arg with
    | Binding.Static(Some v) -> display v
    | other ->
        match resolve<obj> sources (objOfJValBinding other) with
        | Resolved v ->
            match v with
            | :? JVal as jv -> display jv
            | :? string as s -> s
            | :? bool as b -> (if b then "true" else "false")
            | raw -> string raw
        | NotResolved
        | Errored _
        | I18nUnresolved _ -> ""

/// Resolve a whole `TextSource` to the string a reader sees — THE one
/// definition of that dispatch in the estate.
///
/// Phase 1126 put a `TextSource` in a third place (`Action.WriteToClipboard`'s
/// payload, resolved at dispatch time rather than at render time), and the
/// dispatch had until then been written out twice: once in the client renderer's
/// `renderText` and once, byte-identically by hand, in the SSR renderer's. A
/// third hand-written copy is how the two would eventually disagree about what a
/// bound label says — which is precisely the divergence `ScalarSsrParityTests`
/// exists to catch, and it should not need to catch a copy nobody had to write.
/// Both renderers now call this; so does the server-driven driver.
///
/// The three arms are the pre-existing semantics, unchanged: a literal is
/// itself; a `Bound` binding resolves through the SCALAR path (so a
/// `Binding.Transform` yields its 1x1 result cell, never the rows list) and an
/// unresolvable one reads as the empty string; an `I18n` key missing from the
/// catalogue reads as the loud `[i18n:<key>]` sentinel rather than as nothing,
/// so an unregistered key is caught at sight. Args substitute `{name}`
/// placeholders — scalars as their display string, a composite as compact
/// canonical JSON. Full ICU-shape interpolation remains an ergonomic upgrade.
///
/// Fuaran-UI Phase 1661 — an arg is a `Binding<JVal>`, so a placeholder can take
/// its value from the same slot the surrounding page reads; `i18nArgText` above
/// is the per-argument projection and keeps the literal arm's characters
/// unchanged.
let resolveTextSource (sources: BindingSources) (text: TextSource) : string =
    match text with
    | TextSource.Literal s -> s
    | TextSource.Bound binding -> tryResolveScalarText sources binding |> Option.defaultValue ""
    | TextSource.I18n(key, args) ->
        match Map.tryFind key sources.I18n with
        | Some template ->
            if Map.isEmpty args then
                formatI18nTemplate template None
            else
                let resolvedArgs = args |> Map.map (fun _ arg -> box (i18nArgText sources arg))
                formatI18nTemplate template (Some resolvedArgs)
        | None -> sprintf "[i18n:%s]" key

/// Phase 1536 — resolve a `TextSource` for a slot where an UNRESOLVED source
/// must not degrade into a value.
///
/// `resolveTextSource` above is the RENDERING dispatch, and its degradations are
/// right for rendering: a bound source that does not resolve renders as the
/// empty string (an empty label, not a broken page), and a missing translation
/// renders as the loud `[i18n:<key>]` sentinel so it is visible in the UI rather
/// than silently blank. Both are the wrong answer for a DESTINATION. Navigating
/// to `""` is navigating to the current document with its query and fragment
/// stripped — a real navigation the author never asked for — and `[i18n:route]`
/// is a relative path that would resolve against the host's origin and, on a
/// permissive policy, actually be fetched.
///
/// So this returns `None` for exactly those two cases and `Some` otherwise,
/// leaving the caller to warn and do nothing. It deliberately does NOT judge the
/// resolved string: whether a destination is permitted is `Sanitize.checkDestination`'s
/// question, asked after this one and never instead of it.
let tryResolveTextSource (sources: BindingSources) (text: TextSource) : string option =
    match text with
    | TextSource.Literal s -> Some s
    | TextSource.Bound binding -> tryResolveScalarText sources binding
    | TextSource.I18n(key, _) ->
        if Map.containsKey key sources.I18n then
            Some(resolveTextSource sources text)
        else
            None

/// Best-effort scalar float resolution — the `tryResolve` twin for numeric slots.
let tryResolveScalarFloat (sources: BindingSources) (binding: Binding<float>) : float option =
    match resolveScalarFloat sources binding with
    | Resolved value -> Some value
    | NotResolved
    | Errored _
    | I18nUnresolved _ -> None

// ─── Row-field projection contract (Phase 425) ───────────────────────────────
//
// The declarative-grid floor: a decoded `DataGrid` column names a row property
// (`Field`) / the spec names a row-key property (`RowKeyField`) instead of a
// host closure. The projection reads that property off a row `obj` and coerces
// it to a `CellValue`. A `Binding.Transform` produces rows as `Map<string,obj>`
// (each cell scalar boxed), the canonical embedded-data shape; a `Static obj
// seq` may carry any boxed row. Missing field ⇒ `CellValue.Empty` (never a
// throw). Parity-locked with the TS renderer's `projectRowField`.

/// Coerce a boxed row-cell value to a `CellValue`. Numeric int/float both map to
/// `Numeric` (cross-host-deterministic — JS erases the int/float distinction).
///
/// Phase 1491 — the body moved to `Fuaran.UI.HostPrelude.RowProjection`, which compiles
/// ahead of the pre-emit validator; this stays as the name every caller here
/// already uses. One definition, two readers: a validator rule that grounds an
/// authored key against the labels a chart will draw must classify a cell
/// exactly as the renderer does, or it refuses keys the picture goes on to draw.
let objToCellValue (v: obj) : CellValue =
    Fuaran.UI.HostPrelude.RowProjection.ofObj v

/// Project a named field off a `Row` to a `CellValue`; a missing key is
/// `CellValue.Empty`. The row-field display floor for a decoded grid column.
///
/// fuaran#665 — the rows slot is statically `Row = Map<string,obj>` end to end
/// (typed wire payload, typed `Transform` output, typed facade projection), so
/// the old Fable `#if`-split unbox hack — needed when the slot was `obj` and a
/// `:? Map<string,obj>` type-test evaluated false under Fable — is gone: no
/// runtime test exists to get wrong.
let projectRowFieldValue (row: Row) (field: string) : CellValue =
    Fuaran.UI.HostPrelude.RowProjection.value row field

/// Project a named field off a `Row` to a string (the row-key floor). Empty
/// string when the field is missing (the caller may fall back to the row index).
let projectRowFieldString (row: Row) (field: string) : string =
    Fuaran.UI.HostPrelude.RowProjection.string_ row field

// ─── Grid and tree: the State reads, and the names that moved (Phase 2070) ───
//
// The grid and tree MODELS — sort order, pages, the row window and its
// viewport writer, the toned pill, the write destinations, the row move, tree
// expansion and focus — are `GridModel` and `TreeModel`: none of it is binding
// resolution, so none of it lives here. What stays is the part that IS: the
// reads of a `State` key (and of a declared `rowTotal` binding) that feed those
// models, each validating what it read through the model's own decoder.
//
// The names that moved are not re-exported: callers use `GridModel` / `TreeModel`
// directly (Phase 2235).

/// The `JVal` a `State` key holds, or `None` when the key is unset or its value
/// is not a JSON value.
let stateJVal (sources: BindingSources) (key: string) : JVal option =
    Map.tryFind key sources.State |> Option.bind jvalOfResolved

/// Phase 818 — read the sort descriptor carried at `key` in the State store,
/// validated by `GridModel.sortDescriptorOfJVal`: a malformed descriptor reads
/// as "no sort", so the authored order stands (never an arbitrary one).
let readSortDescriptor (sources: BindingSources) (key: string) : (int * Fuaran.UI.Types.SortDirection) option =
    stateJVal sources key |> Option.bind GridModel.sortDescriptorOfJVal

/// Phase 861 — what the sort state key is SAYING, as three cases rather than
/// two. `readSortDescriptor` above collapses "nothing written" and "written but
/// not a sort" into `None`, which was right while the only alternative to a
/// sort was the authored order. It stops being right once a grid can declare an
/// initial order: the declared order applies when the user has not sorted, and
/// the AUTHORED order must still be reachable by cycling past descending
/// (Phase 801's ascending → descending → authored cycle, adopted for the bound
/// path by operator decision 2026-08-16). Those are different states and the
/// wire already distinguishes them — an absent key versus a key holding an
/// object with no usable descriptor.
type SortSlot =
    /// The key holds nothing — the user has not sorted, so a declared
    /// `defaultSort` applies.
    | NotSorted
    /// The key holds a usable descriptor.
    | SortedBy of column: int * direction: Fuaran.UI.Types.SortDirection
    /// The key holds something that is not a usable descriptor — which the
    /// header cycle writes deliberately (an empty object) to mean "back to the
    /// order the emitter wrote". A malformed value a host seeded lands here
    /// too, and reading it as the authored order is the same
    /// validate-rather-than-trust posture: never an arbitrary order.
    | Cleared

/// Read the sort state key as a three-way slot. Kept beside
/// `readSortDescriptor` rather than replacing it: that function is the
/// shipped 818 surface and other callers read it, so this widens the
/// vocabulary without moving anyone's floor.
let readSortSlot (sources: BindingSources) (key: string) : SortSlot =
    match Map.tryFind key sources.State with
    | None -> NotSorted
    | Some _ ->
        match readSortDescriptor sources key with
        | Some(c, d) -> SortedBy(c, d)
        | None -> Cleared

/// The effective sort for a bound grid: the state slot decides, and a declared
/// initial order fills only the not-yet-sorted case. A grid with no sort state
/// key at all still honours its declared order — an initial presentation order
/// without interactive re-sorting is a legitimate shape, exactly as it is for a
/// static table.
let effectiveSortDescriptor
    (sortStateKey: string option)
    (defaultSort: DefaultSort option)
    (sources: BindingSources)
    : (int * Fuaran.UI.Types.SortDirection) option =
    let declared = defaultSort |> Option.map (fun d -> d.Column, d.Direction)

    match sortStateKey with
    | None -> declared
    | Some key ->
        match readSortSlot sources key with
        | NotSorted -> declared
        | SortedBy(c, d) -> Some(c, d)
        | Cleared -> None

/// Phase 1120 — the rows a `Tree` currently has OPEN, read off the named State
/// key and decoded by `TreeModel.expandedOfJVal` (every non-conforming shape is
/// the EMPTY SET). No key named, or an unset key, is the empty set too.
let readExpandedItems (sources: BindingSources) (key: string option) : Set<string> =
    key
    |> Option.bind (stateJVal sources)
    |> Option.map TreeModel.expandedOfJVal
    |> Option.defaultValue Set.empty

/// Phase 3340 (D117) — read the explicit open-parent-keys override for a
/// hierarchical `DataGrid`'s `expandedStateKey`: `Some openSet` when `key` is
/// declared AND present in `sources.State`, or `None` when `key` is absent OR
/// unset in `sources.State` (the deterministic static-expanded SSR floor).
let readTreeGridExpandedOverride (sources: BindingSources) (key: string option) : Set<string> option =
    match key with
    | None -> None
    | Some k ->
        match Map.tryFind k sources.State with
        | None -> None
        | Some raw ->
            Some(
                match jvalOfResolved raw with
                | Some jv -> TreeModel.expandedOfJVal jv
                | None -> Set.empty
            )

/// Phase 3342 (D119) — read a finite numeric weight stored under an interactive
/// `SplitPanel`'s `weightStateKey`, or `None` when unset or non-numeric.
let readSplitPanelWeight (sources: BindingSources) (key: string option) : float option =
    match key with
    | None -> None
    | Some k ->
        match stateJVal sources k with
        | Some(JFloat f) when not (System.Double.IsNaN f) && not (System.Double.IsInfinity f) -> Some f
        | Some(JInt i) -> Some(float i)
        | _ -> None

/// Phase 3342 (D119) — read a boolean collapsed flag stored under an interactive
/// `SplitPanel`'s `collapsedStateKey`, or `None` when unset or non-boolean.
let readSplitPanelCollapsed (sources: BindingSources) (key: string option) : bool option =
    match key with
    | None -> None
    | Some k ->
        match stateJVal sources k with
        | Some(JBool b) -> Some b
        | _ -> None

/// Phase 1120 — the row a `Tree` currently has SELECTED, read off the named
/// State key and decoded by `TreeModel.selectedOfJVal` (a bare, non-empty row-id
/// string; anything else is `None`).
let readSelectedItem (sources: BindingSources) (key: string option) : string option =
    key |> Option.bind (stateJVal sources) |> Option.bind TreeModel.selectedOfJVal

/// Phase 862 — read the page descriptor carried at `key` in the State store:
/// `{"page": N}`, 1-based, validated by `GridModel.pageOfJVal`. A malformed or
/// absent descriptor reads as page 1, which is the honest default (never an
/// arbitrary offset).
let readPageDescriptor (sources: BindingSources) (key: string) : int =
    stateJVal sources key
    |> Option.bind GridModel.pageOfJVal
    |> Option.defaultValue 1

/// Phase 1892 — read the window descriptor carried at `key` in the State store,
/// validated by `GridModel.windowOfJVal`.
let readWindowDescriptor (sources: BindingSources) (key: string) : GridModel.RowWindow option =
    stateJVal sources key |> Option.bind GridModel.windowOfJVal

/// Resolve a declared `rowTotal`: an integer >= 0, or `None` — no declared total,
/// so the total is unknown rather than guessed. Every store-held spelling goes
/// through [[jvalOfResolved]] and `GridModel.jvalInt`, so a total written as
/// `120.0`, as an `int64` or as a JSON element reads the same, and a fractional
/// or negative one is refused on every host — including under Fable, where an
/// `unbox<int>` of `2.5` would succeed and smuggle a fraction into a count. A
/// `Transform` / `Expr` total resolves through the scalar-slot path and must
/// yield an integral cell.
let resolveRowTotal (sources: BindingSources) (rowTotal: Binding<int> option) : int option =
    let lifted (raw: obj) : int option =
        jvalOfResolved raw |> Option.bind GridModel.jvalInt

    let integralCell (c: Fuaran.Core.Cell) : Result<int, string> =
        match cellToFloat c with
        | Ok f when
            floor f = f
            && f <= float System.Int32.MaxValue
            && f >= float System.Int32.MinValue
            ->
            Ok(int f)
        | Ok f -> Error(sprintf "a row total must be an integer (got %g)" f)
        | Error m -> Error m

    rowTotal
    |> Option.bind (fun binding ->
        match binding with
        | Binding.Static(Some n) -> Some n
        | Binding.Static None -> None
        | Binding.State(key, fallback) ->
            match Map.tryFind key sources.State with
            | Some raw -> lifted raw
            | None -> fallback
        | Binding.Query(name, _, _) ->
            // The accessor first — a host-authored Query may project the total out
            // of a richer response — then the raw value, which is what the decoded
            // identity accessor would have handed back anyway.
            match resolve sources binding with
            | Resolved v -> lifted (box v)
            | _ -> Map.tryFind name sources.QueryResults |> Option.bind lifted
        | Binding.Filter(name, fallback) ->
            match Map.tryFind name sources.Filters with
            | Some raw -> lifted raw
            | None -> fallback
        | other ->
            match resolveScalarWith integralCell sources other with
            | Resolved n -> Some n
            | _ -> None)
    |> Option.filter (fun n -> n >= 0)

/// Phase 1892 — the page a paged grid shows and the last page it can name, off
/// the page rule plus the declared total. A client-paged grid counts its own
/// rows; a HOST-paged grid clamps and states a page count only when the document
/// declares `rowTotal`, and otherwise keeps to "page N" with previous/next —
/// which is what it did before 1892. `None` for a grid that does not page.
/// Returns `(pageKey, pageSize, page, hostPages, lastPage)`.
let gridPage
    (sources: BindingSources)
    (spec: DataGridSpec<'Msg>)
    (rowCount: int)
    : (string * int * int * bool * int option) option =
    match spec.PageStateKey, spec.PageSize with
    | Some key, Some size when size > 0 ->
        let hostPages = GridModel.sourceHostPagesOn spec.Source key
        let requested = readPageDescriptor sources key

        let lastPage =
            if hostPages then
                GridModel.declaredPageCount size (resolveRowTotal sources spec.RowTotal)
            else
                Some(GridModel.pageCountOf size rowCount)

        let page =
            match lastPage with
            | Some last -> min (max 1 requested) last
            | None -> max 1 requested

        Some(key, size, page, hostPages, lastPage)
    | _ -> None

/// Phase 1892 — the window a grid presents over `range` (the rows it holds after
/// sort and page), or `None` for a grid naming no window key, which renders
/// exactly as it did before 1892. The declared total is read only where the host
/// windows; everywhere else the range is the grid's own and counts itself.
let gridWindow
    (sources: BindingSources)
    (spec: DataGridSpec<'Msg>)
    (range: 'row list)
    : GridModel.PresentedWindow<'row> option =
    spec.WindowStateKey
    |> Option.map (fun key ->
        let hostWindows = GridModel.sourceHostWindowsOn spec.Source key

        let declared =
            if hostWindows then
                resolveRowTotal sources spec.RowTotal
            else
                None

        GridModel.presentWindow hostWindows declared (readWindowDescriptor sources key) range)

// ─── Options resolution + the `<opaque>` non-array source contract ─────────
//
// Phase 131: a non-array `Static` options source the encoder could not
// serialise round-trips to the `"<opaque>"` sentinel (WIRE_FORMAT.md §5). The
// decoder rebuilds it as a single-element placeholder whose value and label are
// both the sentinel — a NON-NULL ref, so re-encode stays byte-stable. That
// placeholder must NOT reach the DOM: it is an erased source, not a real
// option. The cross-host contract is **render no concrete options** for an
// opaque / non-array options source (the TS renderer's `asArray` coercion), so
// every options-bearing control on both .NET renderers strips it here
// (Phase 2108: one definition where each renderer carried a copy).

let private opaqueOptionsSentinel = "<opaque>"

let private isOpaqueOptionPlaceholder (option: SelectOption) : bool =
    option.Value = opaqueOptionsSentinel
    && (match option.Label with
        | TextSource.Literal label -> label = opaqueOptionsSentinel
        | _ -> false)

/// The concrete options an options source resolves to, the opaque placeholder
/// removed.
let resolveOptions (sources: BindingSources) (binding: Binding<SelectOption list>) : SelectOption list =
    let resolved = tryResolve sources binding |> Option.defaultValue []

    // Per-render hot path (Phase 207): `List.filter` allocates a fresh list even
    // when it removes nothing, and the placeholder is a decode-time rarity. Ask
    // first, copy only when there is something to drop. Result-identical; do
    // NOT "simplify" back to a bare `List.filter`.
    if resolved |> List.exists isOpaqueOptionPlaceholder then
        resolved |> List.filter (isOpaqueOptionPlaceholder >> not)
    else
        resolved
