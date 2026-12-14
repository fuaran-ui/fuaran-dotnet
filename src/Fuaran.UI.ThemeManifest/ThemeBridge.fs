module Fuaran.UI.ThemeManifest.ThemeBridge

// ─── ThemeManifest → host-styling bridge emitter (Phase 165) ────
//
// The return leg of the Phase 149 projectors. Where `Project.*` lowers
// an existing brand stylesheet *into* a `ThemeManifest`, this module
// emits the host-styling **bridge stylesheet** back *out* — the
// `--fuaran-tone-*` (+ spacing / typography) contract surface (Phase
// 12.H) re-bound to the host's own tokens. Combined with 149 (ingest)
// and the StyleObserver's invariant verification (Phase 146), a
// brownfield consumer gets a mechanical, verified adoption path with no
// hand-authored mapping file — the single most pervasive friction in
// adopting Fuaran chrome page-by-page inside an existing product.
//
// Three surfaces:
//   - `emitCss` — the bridge stylesheet + a coverage report (`tryEmitCss`
//     returns the scope refusal as a typed error rather than raising it).
//   - `verify` — the deterministic half of the Phase 146 composition:
//     resolve the manifest's declared contrast floors against the
//     *emitted* values (no browser needed). Usage-budget / motion
//     invariants need rendered area / a runtime, so they are reported
//     as observer-assisted rather than pass/fail here.
//   - `emitAndVerify` — the one-call composition.
//
// **`var()` references, not copied literals (the default).** Each bound
// contract variable is emitted as `--fuaran-tone-brand-fg:
// var(--brand-accent)` — a reference to the host's own token — so the
// host stylesheet stays the single source of truth and the host's
// dark-mode / theming variants flow through automatically. `Literal`
// mode (copy the resolved value) is available for snapshotting and is
// what the ingest→emit→re-project round-trip exercises.
//
// **Caller-supplied strings meet a floor (Phase 3091).** The bridge writes
// three strings it does not own into a stylesheet a host mounts in a
// `<style>` element: a token's value (literal mode), a token's name
// (reference mode) and the scope selector. The value and the scope meet
// `EmissionGrammar.isSafeStylesheetValue`, the rule the theme stylesheet
// reads; the name must be a custom-property name. A refused value or name is
// omitted and named in the coverage report; a refused scope emits nothing.
//
// **Targets the 12.H contract, does not extend it.** The emitter only
// ever writes variables already in the host-styling contract; it never
// invents per-component variables (the §6 anti-pattern). `FSharp.Core`-
// only (FGP 2) — the WCAG contrast helpers below are a deliberate small
// re-implementation of the `Fuaran.UI.StyleObserver` formula, because
// that package depends on *this* one (no upward reference is possible).

open Fuaran.UI.Types
open Fuaran.UI.ThemeManifest

// ─── Options ────────────────────────────────────────────────────

/// The 12.H contract families the bridge can emit. A consumer scopes
/// output to the families they actually want to re-brand (a host that
/// only owns colour tokens emits `Tones` alone). `Motion` is carried
/// for completeness — 12.F motion is keyframe-class-based, so there is
/// no motion *variable* surface to bridge yet; selecting it emits
/// nothing and is a no-op until a future phase adds motion variables.
[<RequireQualifiedAccess>]
type ContractFamily =
    | Tones
    | Fonts
    | Spacing
    | Motion

/// How a bound contract variable's right-hand side is written.
[<RequireQualifiedAccess>]
type EmitMode =
    /// `--fuaran-tone-brand-fg: var(--brand-accent)` — a reference to the
    /// host's own token (the default; host stays canonical, dark-mode
    /// inherits).
    | Reference
    /// `--fuaran-tone-brand-fg: #1d4ed8` — the resolved value copied in
    /// (snapshot; exercised by the round-trip golden).
    | Literal

/// Emission options. `Scope` is the selector the `:root`-layer block is
/// written under (`":root"` or a container selector for a scoped page);
/// `Mode` picks reference-vs-literal; `Families` selects which 12.H
/// contract families to emit.
///
/// `Scope` meets the stylesheet floor (`EmissionGrammar.isSafeStylesheetValue`),
/// must not contain a CSS block-comment closing delimiter (so it cannot close the header comment early), and
/// must not be blank; one that does not is refused and nothing is emitted
/// (Phase 3091, Phase 3103). The floor refuses `<` and `>`, so a child
/// combinator is refused with them: a descendant, class or attribute selector
/// scopes the same block.
type BridgeOptions =
    { Scope: string
      Mode: EmitMode
      Families: Set<ContractFamily> }

module BridgeOptions =
    /// `:root`, reference mode, all families — the recommended default.
    let defaults: BridgeOptions =
        { Scope = ":root"
          Mode = EmitMode.Reference
          Families =
            Set.ofList
                [ ContractFamily.Tones
                  ContractFamily.Fonts
                  ContractFamily.Spacing
                  ContractFamily.Motion ] }

    /// Tones only — the common brownfield case (the host owns brand
    /// colours but not Fuaran's spacing / type scale).
    let tonesOnly: BridgeOptions =
        { defaults with
            Families = Set.singleton ContractFamily.Tones }

// ─── Coverage report ────────────────────────────────────────────

/// One contract variable that resolved to a host token and was emitted.
type MappedEntry =
    {
        /// The Fuaran contract variable, e.g. `--fuaran-tone-brand-fg`.
        FuaranVar: string
        /// The host token the variable bound to (a `ManifestToken.Name`).
        HostToken: string
        /// The emitted right-hand side (`var(--…)` or the literal value).
        Rhs: string
        Family: ContractFamily
    }

/// One contract variable that bound to no host token and therefore
/// falls back to the reference stylesheet's default (via the cascade —
/// no declaration is emitted for it). The default value is named so an
/// operator knows exactly what the un-bridged surface will render as.
type FallbackEntry =
    { FuaranVar: string
      ReferenceDefault: string
      Family: ContractFamily }

/// Why a contract variable that resolved to a host token was not emitted
/// (Phase 3091).
[<RequireQualifiedAccess>]
type RefusalReason =
    /// Literal mode: the token's value fails the stylesheet floor
    /// (`EmissionGrammar.isSafeStylesheetValue`).
    | UnsafeValue
    /// Reference mode: the token's name, normalised, is not a custom-property
    /// name the bridge can write as `var(--name)` without an escape.
    | InvalidName

/// One contract variable that resolved to a host token the bridge refused to
/// write. No declaration is emitted for it, so — like a fallback — it inherits
/// its reference default through the cascade. The entry names the host token
/// and why it was refused, never the refused value, because the refused value
/// is the payload.
type RefusedEntry =
    { FuaranVar: string
      HostToken: string
      Reason: RefusalReason
      ReferenceDefault: string
      Family: ContractFamily }

/// What the bridge did, in full: which contract variables resolved to a
/// host token, which fell back to a reference default, which host tokens
/// were ingested but never bound to any contract variable, and which
/// resolved to a host token the bridge refused to write (Phase 3091).
type CoverageReport =
    { Mapped: MappedEntry list
      Fallbacks: FallbackEntry list
      UnusedHostTokens: string list
      Refused: RefusedEntry list }

/// The emitted bridge stylesheet + its coverage report.
type BridgeResult =
    { Css: string
      Coverage: CoverageReport }

/// Why the bridge emitted nothing (Phase 3091).
[<RequireQualifiedAccess>]
type BridgeError =
    /// `BridgeOptions.Scope` is blank or fails the stylesheet floor.
    | UnsafeScope

/// Raised by `emitCss` and `emitAndVerify` where `tryEmitCss` returns `Error`.
exception BridgeRefused of BridgeError

// ─── Contract-variable catalogue (mirrors Theme.toCssVariables) ─
//
// The 12.H / 12.N / TabBar / Segmented / Breakpoint / Chart contract surface
// + its reference-default values (all 160 `Theme.toCssVariables Defaults.theme`
// stems plus Phase 3152's two §1.4b `on-solid` fallback hooks).
//
// The 47 original v1 12.H entries (21 idle tones + 14 typography + 12 spacing)
// always appear in `CoverageReport.Fallbacks` when unmapped; the 115 extended
// entries are sparse/opt-in in coverage reporting (emitted in `Mapped` or
// `Refused` when matched by a host token, and omitted from `Fallbacks` when
// unbound) so existing 21-tone manifests keep byte-identical stylesheets and
// coverage reports.

let private toneCss (t: ToneVariant) : string =
    (ManifestRole.toneToString t).ToLowerInvariant()

let private defaultColorText (c: ColorVar) : string =
    match c with
    | ColorVar.Hex h -> h
    | ColorVar.CssRaw s -> s
    | ColorVar.OKLCH(l, ch, h, a) -> $"oklch({l} {ch} {h} / {a})"

/// `--fuaran-tone-{tone}-{slot}` reference defaults (21 entries).
let private toneDefaults: (string * string) list =
    [ "tone-default-bg", "#ffffff"
      "tone-default-fg", "#1f2937"
      "tone-default-border", "#e5e7eb"
      "tone-subdued-bg", "#f3f4f6"
      "tone-subdued-fg", "#6b7280"
      "tone-subdued-border", "#d1d5db"
      "tone-brand-bg", "#eff6ff"
      "tone-brand-fg", "#1d4ed8"
      "tone-brand-border", "#93c5fd"
      "tone-success-bg", "#ecfdf5"
      "tone-success-fg", "#047857"
      "tone-success-border", "#6ee7b7"
      "tone-warning-bg", "#fffbeb"
      "tone-warning-fg", "#b45309"
      "tone-warning-border", "#fcd34d"
      "tone-critical-bg", "#fef2f2"
      "tone-critical-fg", "#b91c1c"
      "tone-critical-border", "#fca5a5"
      "tone-info-bg", "#eff6ff"
      "tone-info-fg", "#1e40af"
      "tone-info-border", "#93c5fd" ]

/// Typography scale reference defaults (the `Fonts` family — 14 entries).
let private fontDefaults: (string * string) list =
    [ "text-xs", "12px"
      "text-sm", "13px"
      "text-base", "14px"
      "text-lg", "16px"
      "text-xl", "20px"
      "text-2xl", "24px"
      "text-3xl", "28px"
      "font-weight-regular", "400"
      "font-weight-medium", "500"
      "font-weight-semibold", "600"
      "font-weight-bold", "700"
      "line-height-tight", "1.25"
      "line-height-normal", "1.5"
      "line-height-relaxed", "1.75" ]

/// Spacing + component-dimension reference defaults (the `Spacing`
/// family — 12 entries).
let private spacingDefaults: (string * string) list =
    [ "space-xs", "4px"
      "space-sm", "8px"
      "space-md", "12px"
      "space-lg", "16px"
      "space-xl", "24px"
      "radius-sm", "4px"
      "radius-md", "6px"
      "radius-lg", "8px"
      "radius-full", "9999px"
      "border-width", "1px"
      "button-pad-y", "8px"
      "button-pad-x", "12px" ]

/// Responsive breakpoint thresholds (3 entries, `Spacing` family).
let private breakpointDefaults: (string * string) list =
    let bp = Fuaran.UI.Defaults.breakpoints

    [ "breakpoint-sm", bp.Sm; "breakpoint-md", bp.Md; "breakpoint-lg", bp.Lg ]

/// Interaction-state matrix reference defaults (7 tones × 4 states × 3 slots = 84 entries).
let private interactionDefaults: (string * string) list =
    let ts = Fuaran.UI.Defaults.toneStates
    let tn = Fuaran.UI.Defaults.tones

    let tonePairs =
        [ "default", tn.Default, ts.Default, "#d1d5db", "#9ca3af"
          "subdued", tn.Subdued, ts.Subdued, "#9ca3af", "#6b7280"
          "brand", tn.Brand, ts.Brand, "#60a5fa", "#3b82f6"
          "success", tn.Success, ts.Success, "#34d399", "#10b981"
          "warning", tn.Warning, ts.Warning, "#fbbf24", "#f59e0b"
          "critical", tn.Critical, ts.Critical, "#f87171", "#ef4444"
          "info", tn.Info, ts.Info, "#60a5fa", "#3b82f6" ]

    [ for toneName, _, st, hb, _ in tonePairs do
          $"tone-{toneName}-hover-bg", defaultColorText st.HoverBg
          $"tone-{toneName}-hover-fg", defaultColorText st.HoverFg
          $"tone-{toneName}-hover-border", hb
      for toneName, idle, st, _, _ in tonePairs do
          $"tone-{toneName}-focus-bg", defaultColorText idle.Background
          $"tone-{toneName}-focus-fg", defaultColorText idle.Foreground
          $"tone-{toneName}-focus-border", defaultColorText st.FocusBorder
      for toneName, _, st, _, ab in tonePairs do
          $"tone-{toneName}-active-bg", defaultColorText st.ActiveBg
          $"tone-{toneName}-active-fg", defaultColorText st.ActiveFg
          $"tone-{toneName}-active-border", ab
      for toneName, _, st, _, _ in tonePairs do
          $"tone-{toneName}-disabled-bg", defaultColorText st.DisabledBg
          $"tone-{toneName}-disabled-fg", defaultColorText st.DisabledFg
          $"tone-{toneName}-disabled-border", defaultColorText st.DisabledBorder ]

/// Focus-ring reference defaults (4 entries).
let private focusRingDefaults: (string * string) list =
    let fr = Fuaran.UI.Defaults.focusRing

    [ "focus-ring-color", defaultColorText Fuaran.UI.Defaults.surfaces.FocusRingColor
      "focus-ring-width", fr.Width
      "focus-ring-offset", fr.Offset
      "focus-ring-style", fr.Style ]

/// Tab-bar reference defaults (7 entries).
let private tabBarDefaults: (string * string) list =
    let tb = Fuaran.UI.Defaults.tabBar

    [ "tab-padding-y", tb.PaddingY
      "tab-padding-x", tb.PaddingX
      "tab-indicator-color", defaultColorText tb.IndicatorColor
      "tab-indicator-height", tb.IndicatorHeight
      "tab-text-color", defaultColorText tb.TextColor
      "tab-text-active-color", defaultColorText tb.TextActiveColor
      "tab-text-hover-color", defaultColorText tb.TextHoverColor ]

/// Segmented-control reference defaults (4 entries).
let private segmentedDefaults: (string * string) list =
    let sg = Fuaran.UI.Defaults.segmented

    [ "segmented-bg", defaultColorText sg.Background
      "segmented-active-bg", defaultColorText sg.ActiveBackground
      "segmented-active-fg", defaultColorText sg.ActiveForeground
      "segmented-divider-color", defaultColorText sg.DividerColor ]

/// Chart token reference defaults (8 series + 3 status = 11 entries).
let private chartDefaults: (string * string) list =
    let ch = Fuaran.UI.Defaults.charts

    [ for i, color in List.indexed ch.Series do
          $"chart-series-{i + 1}", defaultColorText color
      "chart-positive", defaultColorText ch.Positive
      "chart-negative", defaultColorText ch.Negative
      "chart-neutral", defaultColorText ch.Neutral ]

/// Phase 3152 §1.4b fallback-only `on-solid` foreground ink hooks (2 entries).
let private onSolidDefaults: (string * string) list =
    [ "tone-brand-on-solid", "#ffffff"; "tone-critical-on-solid", "#ffffff" ]

type private CatalogueEntry =
    { Family: ContractFamily
      Stem: string
      Default: string
      ReportFallback: bool }

/// Every catalogued contract variable, paired with its family, its
/// reference default, and whether an unmapped variable is enumerated in
/// `CoverageReport.Fallbacks`. The `Stem` is the variable name minus the
/// `--fuaran-` prefix (e.g. `tone-brand-fg`); the emitted variable is
/// `--fuaran-{Stem}`. Order here is the emission order.
let private catalogue: CatalogueEntry list =
    let mk reportFallback family (stem, dflt) =
        { Family = family
          Stem = stem
          Default = dflt
          ReportFallback = reportFallback }

    [ yield! toneDefaults |> List.map (mk true ContractFamily.Tones)
      yield! fontDefaults |> List.map (mk true ContractFamily.Fonts)
      yield! spacingDefaults |> List.map (mk true ContractFamily.Spacing)
      yield! breakpointDefaults |> List.map (mk false ContractFamily.Spacing)
      yield! interactionDefaults |> List.map (mk false ContractFamily.Tones)
      yield! focusRingDefaults |> List.map (mk false ContractFamily.Tones)
      yield! tabBarDefaults |> List.map (mk false ContractFamily.Tones)
      yield! segmentedDefaults |> List.map (mk false ContractFamily.Tones)
      yield! chartDefaults |> List.map (mk false ContractFamily.Tones)
      yield! onSolidDefaults |> List.map (mk false ContractFamily.Tones) ]

/// The named-role → contract-stem table. A `ManifestRole.Named` role
/// whose name (case-insensitively) matches one of these is bridged to
/// the corresponding contract variable. Bespoke names not in the table
/// are reported as unused rather than guessed (Phase 149's "don't
/// over-claim" posture).
let private namedRoleStems: Map<string, string> =
    Map.ofList
        [ "page-surface", "tone-default-bg"
          "surface", "tone-default-bg"
          "body-text", "tone-default-fg"
          "text", "tone-default-fg"
          "border", "tone-default-border"
          "divider", "tone-default-border"
          "muted", "tone-subdued-bg"
          "muted-surface", "tone-subdued-bg"
          "muted-text", "tone-subdued-fg" ]

// ─── Resolution (manifest → contract stem) ──────────────────────

/// Normalise a token name to dash-form so a structured token name
/// (`tone.brand.bg` or `tone-brand-bg`) matches a contract stem.
let private normaliseName (name: string) : string =
    name.TrimStart('-').Replace('.', '-').ToLowerInvariant()

/// Build the resolution maps once per emit/verify:
///   - `structured` — contract stem → token, from any token whose
///     normalised name *is* a contract stem (the `--fuaran-tone-*`
///     round-trip + conventionally-named spacing/type tokens).
///   - `byRole` — contract stem → token, from the role bindings: a
///     `Tone t` binding fills the tone's `fg` slot (its accent colour);
///     a recognised `Named` role fills its tabled stem.
/// Structured wins over role bindings (so a manifest that already
/// carries `tone.brand.fg` re-emits it verbatim rather than the
/// role-derived accent).
type private Resolver =
    {
        Structured: Map<string, ManifestToken>
        ByRole: Map<string, ManifestToken>
        /// Token names consumed by a binding/structured match, for the
        /// unused-token report.
        Used: Set<string>
    }

let private buildResolver (manifest: ThemeManifest) : Resolver =
    let stems = catalogue |> List.map _.Stem |> Set.ofList

    let structured =
        manifest.Tokens
        |> List.choose (fun t ->
            let n = normaliseName t.Name

            if Set.contains n stems then Some(n, t) else None)
        // last-write-wins on stem collision, deterministic.
        |> List.fold (fun acc (n, t) -> Map.add n t acc) Map.empty

    // A binding whose bound token is *itself* a structured contract
    // token is already covered by the structured path in its own slot;
    // re-mapping it to a different slot would double-emit (and break the
    // ingest→emit→re-project round-trip). Role synthesis only fires for
    // bespoke host tokens (`--color-brand` and the like).
    let resolveBespokeToken (name: string) : ManifestToken option =
        manifest.Tokens
        |> List.tryFind (fun t -> t.Name = name)
        |> Option.filter (fun t -> not (Set.contains (normaliseName t.Name) stems))

    let byRole =
        manifest.Roles
        |> List.choose (fun b ->
            match b.Role with
            | ManifestRole.Tone t ->
                resolveBespokeToken b.TokenName
                |> Option.map (fun tok -> $"tone-{toneCss t}-fg", tok)
            | ManifestRole.Named n ->
                match Map.tryFind (n.ToLowerInvariant()) namedRoleStems with
                | Some stem -> resolveBespokeToken b.TokenName |> Option.map (fun tok -> stem, tok)
                | None -> None)
        |> List.fold (fun acc (stem, tok) -> Map.add stem tok acc) Map.empty

    let used =
        [ yield! structured |> Map.toList |> List.map (fun (_, t) -> t.Name)
          yield! byRole |> Map.toList |> List.map (fun (_, t) -> t.Name) ]
        |> Set.ofList

    { Structured = structured
      ByRole = byRole
      Used = used }

/// The host token a contract stem binds to (structured wins over role),
/// or `None` when the stem falls back to its reference default.
let private resolveToken (resolver: Resolver) (stem: string) : ManifestToken option =
    match Map.tryFind stem resolver.Structured with
    | Some t -> Some t
    | None -> Map.tryFind stem resolver.ByRole

// ─── Emission ───────────────────────────────────────────────────

let private referenceRhs (token: ManifestToken) : string = $"var(--{normaliseName token.Name})"

let private rhsFor (mode: EmitMode) (token: ManifestToken) : string =
    match mode with
    | EmitMode.Reference -> referenceRhs token
    | EmitMode.Literal -> token.Value

/// `true` when `ident` — a normalised token name, the part after `--` — is a
/// custom-property name the bridge can write as `var(--ident)` with no escape:
/// non-empty, and every character an ident code point (an ASCII letter or
/// digit, `-`, `_`, or a non-ASCII character, U+0080 and above).
let private isCustomPropertyIdent (ident: string) : bool =
    ident.Length > 0
    && ident
       |> Seq.forall (fun c ->
           (c >= 'a' && c <= 'z')
           || (c >= 'A' && c <= 'Z')
           || (c >= '0' && c <= '9')
           || c = '-'
           || c = '_'
           || c >= '\u0080')

/// Phase 3091 — the one caller-supplied string each mode writes meets its
/// floor: the value in literal mode, the name in reference mode.
let private refusalFor (mode: EmitMode) (token: ManifestToken) : RefusalReason option =
    match mode with
    | EmitMode.Reference ->
        if isCustomPropertyIdent (normaliseName token.Name) then
            None
        else
            Some RefusalReason.InvalidName
    | EmitMode.Literal ->
        if Fuaran.UI.EmissionGrammar.isSafeStylesheetValue token.Value then
            None
        else
            Some RefusalReason.UnsafeValue

let private isSafeScope (scope: string) : bool =
    not (System.String.IsNullOrWhiteSpace scope)
    && Fuaran.UI.EmissionGrammar.isSafeStylesheetValue scope
    && not (scope.Contains "*/")

/// The bridge under a scope that has met its floor. A token value (literal
/// mode) or name (reference mode) that fails its floor is omitted, so the
/// reference default applies, and named in `CoverageReport.Refused`.
let private emitUnderSafeScope (manifest: ThemeManifest) (options: BridgeOptions) : BridgeResult =
    let resolver = buildResolver manifest

    let entries =
        catalogue
        |> List.filter (fun entry -> Set.contains entry.Family options.Families)
        |> List.choose (fun entry ->
            let fuaranVar = $"--fuaran-{entry.Stem}"

            match resolveToken resolver entry.Stem with
            | Some token ->
                match refusalFor options.Mode token with
                | None ->
                    Some(
                        Choice1Of3(
                            { FuaranVar = fuaranVar
                              HostToken = token.Name
                              Rhs = rhsFor options.Mode token
                              Family = entry.Family }
                            : MappedEntry
                        )
                    )
                | Some reason ->
                    Some(
                        Choice2Of3(
                            { FuaranVar = fuaranVar
                              HostToken = token.Name
                              Reason = reason
                              ReferenceDefault = entry.Default
                              Family = entry.Family }
                            : RefusedEntry
                        )
                    )
            | None ->
                if entry.ReportFallback then
                    Some(
                        Choice3Of3(
                            { FuaranVar = fuaranVar
                              ReferenceDefault = entry.Default
                              Family = entry.Family }
                            : FallbackEntry
                        )
                    )
                else
                    None)

    let mapped =
        entries
        |> List.choose (function
            | Choice1Of3 m -> Some m
            | _ -> None)

    let refused =
        entries
        |> List.choose (function
            | Choice2Of3 r -> Some r
            | _ -> None)

    let fallbacks =
        entries
        |> List.choose (function
            | Choice3Of3 f -> Some f
            | _ -> None)

    let unused =
        manifest.Tokens
        |> List.map _.Name
        |> List.filter (fun name -> not (Set.contains name resolver.Used))
        |> List.distinct

    let css =
        let lines =
            mapped |> List.map (fun m -> $"  {m.FuaranVar}: {m.Rhs};") |> String.concat "\n"

        let body =
            if List.isEmpty mapped then
                "  /* No contract variable resolved to a host token — see the coverage report. */"
            else
                lines

        [ "/* Fuaran host-styling bridge — generated from a ThemeManifest (Phase 165)."
          $"   Load AFTER fuaran-reference.css so this {options.Scope} block overrides the defaults."
          "   Unmapped contract variables inherit their reference defaults via the cascade. */"
          $"{options.Scope} {{"
          body
          "}" ]
        |> String.concat "\n"

    { Css = css
      Coverage =
        { Mapped = mapped
          Fallbacks = fallbacks
          UnusedHostTokens = unused
          Refused = refused } }

/// Emit the bridge stylesheet + coverage report for a manifest, or
/// `BridgeError.UnsafeScope` — with nothing emitted — when the scope selector
/// is blank, contains a CSS block-comment closing delimiter, or fails the stylesheet floor. A token value (literal
/// mode) or name (reference mode) that fails its floor is omitted, so the reference
/// default applies, and named in `CoverageReport.Refused` (Phase 3091).
let tryEmitCss (manifest: ThemeManifest) (options: BridgeOptions) : Result<BridgeResult, BridgeError> =
    if isSafeScope options.Scope then
        Ok(emitUnderSafeScope manifest options)
    else
        Error BridgeError.UnsafeScope

/// Emit the bridge stylesheet + coverage report for a manifest. Raises
/// `BridgeRefused` where `tryEmitCss` returns `Error` — an unsafe scope
/// selector — so nothing is emitted.
let emitCss (manifest: ThemeManifest) (options: BridgeOptions) : BridgeResult =
    match tryEmitCss manifest options with
    | Ok result -> result
    | Error e -> raise (BridgeRefused e)

// ─── Coverage rendering ─────────────────────────────────────────

module CoverageReport =

    let private reasonText (reason: RefusalReason) : string =
        match reason with
        | RefusalReason.UnsafeValue -> "unsafe value"
        | RefusalReason.InvalidName -> "invalid name"

    /// A caller-supplied string on one line: every C0 control character
    /// (CR and LF among them) and DEL becomes a space.
    let private oneLine (s: string) : string =
        s |> String.map (fun c -> if c < ' ' || c = '\u007f' then ' ' else c)

    /// A caller-supplied string as one Markdown table-cell code span that
    /// cannot close early: on one line, each `|` escaped, fenced by a backtick
    /// run longer than any inside it, and padded where it starts or ends with a
    /// backtick. Ordinary text renders as `` `text` ``; an empty string, as an
    /// empty cell.
    let private codeCell (s: string) : string =
        if s = "" then
            ""
        else
            let text = (oneLine s).Replace("|", "\\|")

            let longestRun =
                text
                |> Seq.fold
                    (fun (longest, run) c ->
                        if c = '`' then
                            max longest (run + 1), run + 1
                        else
                            longest, 0)
                    (0, 0)
                |> fst

            let fence = String.replicate (longestRun + 1) "`"

            let pad = if text.StartsWith "`" || text.EndsWith "`" then " " else ""

            $"{fence}{pad}{text}{pad}{fence}"

    /// A compact, plain-text summary for a console / log line. A report with
    /// no refused entry renders as it did before Phase 3091.
    let toConsole (report: CoverageReport) : string =
        let mappedLines =
            report.Mapped
            |> List.map (fun m -> $"  mapped    {m.FuaranVar} -> {oneLine m.HostToken}")

        let refusedCount =
            if List.isEmpty report.Refused then
                ""
            else
                $" {List.length report.Refused} refused,"

        let refusedLines =
            report.Refused
            |> List.map (fun r ->
                $"  refused   {r.FuaranVar} -> {oneLine r.HostToken} ({reasonText r.Reason}; reference default {r.ReferenceDefault})")

        let fallbackLines =
            report.Fallbacks
            |> List.map (fun f -> $"  fallback  {f.FuaranVar} (reference default {f.ReferenceDefault})")

        let unusedLines =
            report.UnusedHostTokens |> List.map (fun t -> $"  unused    {oneLine t}")

        [ $"Theme-bridge coverage: {List.length report.Mapped} mapped,{refusedCount} {List.length report.Fallbacks} fell back to reference defaults, {List.length report.UnusedHostTokens} host tokens unused."
          yield! mappedLines
          yield! refusedLines
          yield! fallbackLines
          yield! unusedLines ]
        |> String.concat "\n"

    /// A Markdown report — three tables, CI-artefact friendly, and a fourth
    /// naming the refused entries when there are any. A report with no refused
    /// entry renders as it did before Phase 3091.
    let toMarkdown (report: CoverageReport) : string =
        let mappedTable =
            [ "### Mapped contract variables"
              ""
              "| Contract variable | Host token | Right-hand side |"
              "| --- | --- | --- |"
              yield!
                  report.Mapped
                  |> List.map (fun m -> $"| `{m.FuaranVar}` | {codeCell m.HostToken} | {codeCell m.Rhs} |") ]

        let refusedTable =
            if List.isEmpty report.Refused then
                []
            else
                [ ""
                  "### Refused host tokens"
                  ""
                  "| Contract variable | Host token | Reason | Reference default |"
                  "| --- | --- | --- | --- |"
                  yield!
                      report.Refused
                      |> List.map (fun r ->
                          $"| `{r.FuaranVar}` | {codeCell r.HostToken} | {reasonText r.Reason} | `{r.ReferenceDefault}` |") ]

        let fallbackTable =
            [ "### Fell back to reference defaults"
              ""
              "| Contract variable | Reference default |"
              "| --- | --- |"
              yield!
                  report.Fallbacks
                  |> List.map (fun f -> $"| `{f.FuaranVar}` | `{f.ReferenceDefault}` |") ]

        let unusedTable =
            [ "### Unused host tokens"
              ""
              "| Host token |"
              "| --- |"
              yield! report.UnusedHostTokens |> List.map (fun t -> $"| {codeCell t} |") ]

        [ "## Theme-bridge coverage"
          ""
          $"- **{List.length report.Mapped}** contract variables mapped to host tokens"
          if not (List.isEmpty report.Refused) then
              $"- **{List.length report.Refused}** refused: the host token's value or name fails the bridge's floor"
          $"- **{List.length report.Fallbacks}** fell back to reference defaults"
          $"- **{List.length report.UnusedHostTokens}** host tokens ingested but unbound"
          ""
          yield! mappedTable
          yield! refusedTable
          ""
          yield! fallbackTable
          ""
          yield! unusedTable ]
        |> String.concat "\n"

// ─── WCAG contrast (hex parsing + ChartPalette delegation) ──────
//
// Manifest tokens carry 3-, 6-, or 8-digit CSS hex strings (resolved manifest
// colours are opaque, so any 8-digit alpha suffix is validated and ignored).
// Once parsed to normalised [0, 1] sRGB channels, WCAG 2.x relative luminance
// and contrast ratio delegate directly to `Fuaran.UI.ChartPalette.contrastRatio`
// so Layer-0 `Fuaran.UI` owns the single formula.

/// `Int32.TryParse(s, NumberStyles.HexNumber, InvariantCulture)` hand-rolled —
/// the same helper `Color.tryParseHexDigits` carries, for the same reason: Fable
/// cannot honour the `IFormatProvider` overload and says so, which under this
/// repo's `TreatWarningsAsErrors` stops the transpile of every Fable consumer of
/// this package. The provider is semantically inert for hex, so the contract
/// reproduced here is the BCL's: `AllowLeadingWhite ||| AllowTrailingWhite`
/// (hence the `Trim()`), then one or more case-insensitive hex digits and nothing
/// else. Callers pass 1- or 2-char slices, so the accumulator cannot overflow.
///
/// Differentially tested against the BCL overload across every 1- and 2-char ASCII
/// input and a 4-char hex/whitespace/sign alphabet. **One divergence class exists
/// and is deliberate:** the BCL silently accepts a single TRAILING NUL (`"f\000"`
/// -> 15, a legacy quirk of the number parser); this rejects it. A NUL cannot occur
/// in a CSS hex token, and rejecting is the stricter reading. Nothing else differs.
let private tryParseHexDigits (raw: string) : int option =
    let s = raw.Trim()

    if s.Length = 0 then
        None
    else
        let mutable acc = 0
        let mutable ok = true

        for c in s do
            if c >= '0' && c <= '9' then
                acc <- acc * 16 + (int c - int '0')
            elif c >= 'a' && c <= 'f' then
                acc <- acc * 16 + (int c - int 'a' + 10)
            elif c >= 'A' && c <= 'F' then
                acc <- acc * 16 + (int c - int 'A' + 10)
            else
                ok <- false

        if ok then Some acc else None

let private tryParseHex (raw: string) : (float * float * float) option =
    if isNull (box raw) then
        None
    else
        let s = raw.Trim().TrimStart('#')

        let hex2 (i: int) =
            tryParseHexDigits (s.Substring(i, 2)) |> Option.map (fun v -> float v / 255.0)

        let hex1 (i: int) =
            tryParseHexDigits (string s[i])
            |> Option.map (fun v -> float (v * 16 + v) / 255.0)

        match s.Length with
        | 3 ->
            match hex1 0, hex1 1, hex1 2 with
            | Some r, Some g, Some b -> Some(r, g, b)
            | _ -> None
        | 6 ->
            match hex2 0, hex2 2, hex2 4 with
            | Some r, Some g, Some b -> Some(r, g, b)
            | _ -> None
        | 8 ->
            match hex2 0, hex2 2, hex2 4, hex2 6 with
            | Some r, Some g, Some b, Some _ -> Some(r, g, b)
            | _ -> None
        | _ -> None

// ─── Verification (the deterministic Phase 146 half) ────────────

/// The outcome of checking one declared invariant against the emitted
/// values.
[<RequireQualifiedAccess>]
type CheckStatus =
    /// The invariant resolved to concrete values and holds.
    | Passed
    /// The invariant resolved to concrete values and is breached.
    | Violated
    /// The invariant could not be resolved to concrete values from the
    /// manifest alone (an unbound role, an unparseable colour) — no
    /// verdict either way.
    | Indeterminate of reason: string

/// One verified contrast floor. `Foreground` / `Background` are the
/// resolved values the ratio was computed from (named so a failure is
/// self-explaining); `Ratio` is `None` when indeterminate.
type ContrastCheck =
    { Role: string
      Floor: float
      Foreground: string option
      Background: string option
      Ratio: float option
      Status: CheckStatus }

/// An invariant that cannot be settled deterministically from the
/// manifest — it needs the StyleObserver (Phase 146) with rendered area
/// (usage budgets) or a runtime (motion). Carried so the verification
/// result is exhaustive over the manifest's invariants.
type DeferredCheck = { Description: string; Reason: string }

/// The result of running the manifest's declared invariants against the
/// emitted bridge values. `Violations` is the breached subset of
/// `ContrastChecks`, surfaced for a quick `isEmpty` gate.
type VerificationResult =
    {
        ContrastChecks: ContrastCheck list
        Deferred: DeferredCheck list
        /// Phase 2482 — the `ChartSeriesDistinct` invariant's findings: each
        /// chart series slot or adjacent pair that fails a palette gate, named.
        /// `[]` when the palette passes or the manifest declares no chart series.
        /// A host installing this palette has it refused for the same findings.
        ChartPalette: Fuaran.UI.ChartPalette.PaletteFinding list
    }

module VerificationResult =
    /// The breached contrast checks — a non-empty list is a build-time
    /// failure.
    let violations (result: VerificationResult) : ContrastCheck list =
        result.ContrastChecks |> List.filter (fun c -> c.Status = CheckStatus.Violated)

    /// `true` when every resolvable invariant holds (indeterminate +
    /// deferred checks do not fail the gate) and the chart palette, if the
    /// manifest declares one, clears every gate.
    let passed (result: VerificationResult) : bool =
        List.isEmpty (violations result) && List.isEmpty result.ChartPalette

let private isSafeTokenValue (token: ManifestToken) : bool =
    Fuaran.UI.EmissionGrammar.isSafeStylesheetValue token.Value

let private catalogueDefaults: Map<string, string> =
    catalogue |> List.map (fun entry -> entry.Stem, entry.Default) |> Map.ofList

let private catalogueDefaultFor (stem: string) : string option = Map.tryFind stem catalogueDefaults

/// Resolve the value a contract stem renders as: the bound host token's
/// value if mapped and safe to emit, else the reference default (which is
/// what the emitted sheet leaves in place when a token value is refused).
let private resolvedValueOf (resolver: Resolver) (stem: string) : string option =
    match resolveToken resolver stem with
    | Some t when isSafeTokenValue t -> Some t.Value
    | _ -> catalogueDefaultFor stem

let private safeNamedRoleValue (manifest: ThemeManifest) (resolver: Resolver) (role: string) : string option =
    match ThemeManifest.resolveNamedRole role manifest with
    | Some t when isSafeTokenValue t -> Some t.Value
    | Some _ ->
        // The bound token's value fails the stylesheet floor: if this named
        // role bridges to a contract stem, the emitted sheet leaves that
        // stem's resolved/reference-default value in place; an unbound named
        // role has no fallback and stays Indeterminate.
        Map.tryFind (role.ToLowerInvariant()) namedRoleStems
        |> Option.bind (resolvedValueOf resolver)
    | None -> None

/// Resolve the (foreground, background) pair a contrast floor is
/// measured over. A tone role measures its `fg` slot over its `bg`
/// slot; a named role measures its bound value over the page surface
/// (`page-surface` / `surface` / the Default tone's background, else
/// white). Token values refused by the stylesheet floor are skipped so
/// contract stems fall back to their reference defaults and unbound
/// named roles resolve to `None` (`Indeterminate`).
let private contrastPairFor
    (manifest: ThemeManifest)
    (resolver: Resolver)
    (role: string)
    : (string option * string option) =
    match ManifestRole.toneOfString role with
    | Some tone ->
        let tc = toneCss tone
        resolvedValueOf resolver $"tone-{tc}-fg", resolvedValueOf resolver $"tone-{tc}-bg"
    | None ->
        let fg = safeNamedRoleValue manifest resolver role

        let bg =
            [ ThemeManifest.resolveNamedRole "page-surface" manifest
              ThemeManifest.resolveNamedRole "surface" manifest ]
            |> List.tryPick (Option.filter isSafeTokenValue)
            |> Option.map _.Value
            |> Option.orElse (resolvedValueOf resolver "tone-default-bg")

        fg, bg

/// Run the manifest's declared invariants against the emitted values.
/// Deterministic: contrast floors are resolved from the manifest's
/// resolved token values (no browser). Usage-budget + motion invariants
/// are returned as `Deferred` — they need the StyleObserver's
/// area-weighted pass / a runtime (observer-assisted).
let verify (manifest: ThemeManifest) : VerificationResult =
    let resolver = buildResolver manifest

    let contrastChecks =
        manifest.Invariants
        |> List.choose (fun inv ->
            match inv.Kind with
            | InvariantKind.ContrastFloor(role, floor) ->
                let fg, bg = contrastPairFor manifest resolver role

                let check =
                    match fg, bg with
                    | Some fgVal, Some bgVal ->
                        match tryParseHex fgVal, tryParseHex bgVal with
                        | Some fgc, Some bgc ->
                            let ratio = Fuaran.UI.ChartPalette.contrastRatio fgc bgc

                            { Role = role
                              Floor = floor
                              Foreground = Some fgVal
                              Background = Some bgVal
                              Ratio = Some ratio
                              Status =
                                (if ratio >= floor then
                                     CheckStatus.Passed
                                 else
                                     CheckStatus.Violated) }
                        | _ ->
                            { Role = role
                              Floor = floor
                              Foreground = Some fgVal
                              Background = Some bgVal
                              Ratio = None
                              Status =
                                CheckStatus.Indeterminate "foreground or background is not a parseable hex colour" }
                    | _ ->
                        { Role = role
                          Floor = floor
                          Foreground = fg
                          Background = bg
                          Ratio = None
                          Status =
                            CheckStatus.Indeterminate "role does not resolve to both a foreground and a background" }

                Some check
            | _ -> None)

    let deferred =
        manifest.Invariants
        |> List.choose (fun inv ->
            match inv.Kind with
            | InvariantKind.UsageBudget(token, target, tol) ->
                Some
                    { Description = $"UsageBudget {token} {target}±{tol}%%"
                      Reason = "needs rendered area — verify via the StyleObserver (Phase 146) area-weighted pass" }
            | InvariantKind.MotionVoice mb ->
                Some
                    { Description = $"MotionVoice maxDurationMs={mb.MaxDurationMs}"
                      Reason = "needs a runtime — motion is keyframe-class-based, not a bridged variable" }
            | InvariantKind.NonTextContrastFloor(role, againstRole, floor) ->
                Some
                    { Description = $"NonTextContrastFloor {role} vs {againstRole} >= {floor:F1}:1"
                      Reason = "needs perceptual/UI surface context — verify via ColourDesigner / StyleObserver" }
            | InvariantKind.LightnessEnvelope(token, minL, maxL) ->
                Some
                    { Description = $"LightnessEnvelope {token} [{minL:F3}, {maxL:F3}]"
                      Reason = "needs OKLCH measurement — verify via ColourDesigner" }
            | InvariantKind.ChromaEnvelope(token, minC, maxC) ->
                Some
                    { Description = $"ChromaEnvelope {token} [{minC:F3}, {maxC:F3}]"
                      Reason = "needs OKLCH measurement — verify via ColourDesigner" }
            | InvariantKind.PerceptualSeparation(roleA, roleB, minDe, includeCvd) ->
                Some
                    { Description = $"PerceptualSeparation {roleA} vs {roleB} dE>={minDe:F1} (cvd={includeCvd})"
                      Reason = "needs OKLab/CVD distance check — verify via ColourDesigner" }
            | InvariantKind.RampValid(rampToken, rampKind, labelToken) ->
                Some
                    { Description = $"RampValid {rampToken} ({rampKind}) / {labelToken}"
                      Reason = "needs analytical ramp verification — verify via ColourDesigner" }
            | InvariantKind.Unknown(kind, _) ->
                Some
                    { Description = $"{kind} (an invariant kind this host does not know)"
                      Reason = "unenforced — kept from the manifest and reported, never dropped (Phase 2133)" }
            | InvariantKind.ContrastFloor _
            | InvariantKind.ChartSeriesDistinct -> None)

    { ContrastChecks = contrastChecks
      Deferred = deferred
      ChartPalette = ThemeManifest.verifyChartPalette manifest }

// ─── One-call composition ───────────────────────────────────────

/// Emit the bridge AND verify the manifest's invariants against the
/// emitted values in one call — the mechanical "project → emit → verify"
/// close-out. The bridge's mapped values and the verification's resolved
/// values come from the same resolver, so a contrast violation names the
/// exact role + values the emitted bridge would render. Raises
/// `BridgeRefused` on an unsafe scope selector, as `emitCss` does.
let emitAndVerify (manifest: ThemeManifest) (options: BridgeOptions) : BridgeResult * VerificationResult =
    emitCss manifest options, verify manifest
