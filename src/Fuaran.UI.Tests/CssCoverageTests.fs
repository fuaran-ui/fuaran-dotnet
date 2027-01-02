module Fuaran.UI.Tests.CssCoverageTests

#nowarn "3261" // DirectoryInfo.Parent is legitimately nullable here (the climb's terminator).

// ============================================================================
//  Phase 431 — CSS class-vocabulary <-> stylesheet coverage conformance.
//
//  Class-NAME parity between the F# and TypeScript renderers is corpus-locked,
//  and the wire format's forward-coupling rule makes a new kind update encoder,
//  decoder and corpus in one commit. The class -> CSS-*rule* axis had no such
//  enforcement: a class could be emitted with no matching rule and only a prose
//  note in HOST-STYLING-CHECKLIST caught it. Two families had already slipped
//  through that way, and one of them — `fuaran-field-range*`, the Range and
//  DateRange pair control — was a shipped control rendering as bare browser
//  inputs on every host serving the packaged sheet.
//
//  This module turns the prose contract into an executable one. It enumerates
//  every class the renderer can emit and fails when one has no rule in
//  `content/fuaran-reference.css`.
//
//  THE ENUMERATION HAS TWO SOURCES, because the vocabulary is built two ways.
//
//   (1) PROJECTED — the suffix families are BUILT by concatenation
//       (`"fuaran-tone-" + toneVar tone`), so no literal in the tree spells the
//       finished class. These are enumerated by RUNNING the real Theme.fs
//       projections over every case of every DU they range over, with the cases
//       obtained by reflection: a case added to `ToneVariant` or `Motion`
//       enters this enumeration with no edit here.
//
//   (2) SCANNED — the structural per-spec vocabulary (`fuaran-field-range`,
//       `fuaran-card-body`, …) is written as string literals at the emission
//       site. These are read out of the renderer sources themselves, so a class
//       added to a renderer enters the enumeration with no edit here either.
//       Scanning the SOURCE rather than a hand-transcribed list is the whole
//       point: a list would have to be remembered, and the gap this phase
//       exists to close is exactly what happens when it is not.
//
//  WHAT COUNTS AS COVERED is "the stylesheet carries a selector naming this
//  class", including inside a compound or descendant selector — that is how the
//  sheet legitimately styles most of the vocabulary.
//
//  A class the sheet deliberately leaves bare is DECLARED below with a reason,
//  and the declaration is falsifiable rather than a mute-list: a `CoveredBy`
//  entry names the class that carries the chrome instead and the suite asserts
//  THAT class has a rule, and every declared entry must still be emitted, so an
//  exemption outliving its class fails rather than accumulating.
//
//  SOURCE (2) IS A SHAPE HEURISTIC, and the second declared list exists because
//  of it. `classTokenShape` cannot tell a class name from any other
//  `fuaran-`-shaped literal in the same file — a window-level DOM event name, a
//  storage key, the suffix of a data attribute. Today the near misses dodge it
//  by naming convention alone (`"data-fuaran-provenance"` is spelled with the
//  `data-` prefix inside the literal, so the anchored shape rejects it), which
//  is luck rather than a rule: the same attribute written as two concatenated
//  fragments would be scanned as an emittable class and then reported as
//  unstyled. `declaredNonClassTokens` is where such a literal is named, with
//  the same falsifiability the absences carry — an entry the scan no longer
//  matches FAILS, so the list cannot outlive the literal it describes.
// ============================================================================

open System
open System.IO
open System.Text.RegularExpressions
open FSharp.Reflection
open Expecto
open Fuaran.UI.Types
open Fuaran.UI
open Fuaran.UI.Renderer

// ─── Inputs ────────────────────────────────────────────────────────────────

/// The packaged reference stylesheet, copied into the test bin by the fsproj
/// (the `ThemeTests.fs` precedent).
let private mechanicsCssPath: string =
    Path.Combine(AppContext.BaseDirectory, "fuaran-mechanics.css")

let private skinCssPath: string =
    Path.Combine(AppContext.BaseDirectory, "fuaran-reference-skin.css")

let private referenceCssPath: string =
    Path.Combine(AppContext.BaseDirectory, "fuaran-reference.css")

/// The renderer sources, copied into the test bin by the fsproj under
/// `renderer-sources/{core,client,server}/`. Copied rather than resolved by
/// walking up to the repo root so the scan cannot silently read a different
/// checkout's sources than the ones this build compiled.
let private rendererSourceDir: string =
    Path.Combine(AppContext.BaseDirectory, "renderer-sources")

let private tryFindTsSiblingCssCopy (fileName: string) : string option =
    // A worktree gate names its sibling: `FUARAN_TS_ROOT` beats the climb, which would find the
    // primary clone and judge a change-set's stylesheet against the tree before it.
    let declared =
        match Environment.GetEnvironmentVariable "FUARAN_TS_ROOT" with
        | null
        | "" -> None
        | root ->
            let candidate = Path.Combine(root, "packages", "renderer", "css", fileName)
            if File.Exists candidate then Some candidate else None

    let rec climb (dir: DirectoryInfo) =
        if isNull (box dir) then
            None
        else
            let candidate =
                Path.Combine(dir.FullName, "fuaran-ts", "packages", "renderer", "css", fileName)

            if File.Exists candidate then
                Some candidate
            else
                climb dir.Parent

    declared
    |> Option.orElseWith (fun () -> climb (DirectoryInfo(AppContext.BaseDirectory)))

/// The TypeScript tier's byte-copy of the reference stylesheet. Present in a
/// workspace checkout, absent in a bare single-repo one (the `Build.fs`
/// wire-corpus precedent) — found by climbing rather than pinned, since its
/// depth above this repo is a checkout layout, not a contract.
let private tryFindTsCssCopy () : string option = tryFindTsSiblingCssCopy "fuaran.css"

let private tryFindTsMechanicsCssCopy () : string option =
    tryFindTsSiblingCssCopy "fuaran-mechanics.css"

// ─── The stylesheet side ───────────────────────────────────────────────────

/// Every class name the reference stylesheet names in a selector — compound
/// (`.fuaran-callout.fuaran-tone-success`) and descendant selectors included,
/// because that is how most of the vocabulary is legitimately styled.
///
/// COMMENTS ARE STRIPPED FIRST, and that is load-bearing rather than tidy:
/// `.fuaran-tone-brand` occurs in this file only inside a comment recording
/// that the outer-scoped tone shape was RETIRED. A scan that counted it would
/// report a tone class as styled on the strength of a note saying it is not.
let private strippedCss () : string =
    Regex.Replace(File.ReadAllText referenceCssPath, @"/\*[\s\S]*?\*/", "")

let private styledClasses () : Set<string> =
    Regex.Matches(strippedCss (), @"\.(fuaran-[a-zA-Z0-9_-]+)")
    |> Seq.cast<Match>
    |> Seq.map (fun m -> m.Groups[1].Value)
    |> Set.ofSeq

// ─── Source (1): the projected suffix families ─────────────────────────────

/// Every case of a DU whose cases are all nullary, by reflection. Asserts the
/// all-nullary property rather than filtering for it: silently skipping a case
/// that gained a payload would narrow the enumeration invisibly, which is the
/// failure mode this whole module exists to prevent.
let private nullaryCases<'T> () : 'T list =
    let cases = FSharpType.GetUnionCases typeof<'T>

    let payloaded =
        cases |> Array.filter (fun c -> c.GetFields().Length > 0) |> Array.map _.Name

    if payloaded.Length > 0 then
        failwithf
            "%s has non-nullary case(s) %s — the class enumeration reflects over its cases and can no longer construct them. Enumerate them explicitly here."
            typeof<'T>.Name
            (String.Join(", ", payloaded))

    cases
    |> Array.toList
    |> List.map (fun c -> FSharpValue.MakeUnion(c, [||]) :?> 'T)

/// The classes the Theme projections BUILD by concatenation, obtained by
/// running them rather than by restating their prefixes.
let private projectedClasses () : Set<string> =
    // `Theme.className` over the full cross-product of the SemanticStyle axes.
    // The record is built field-by-field rather than by copy-and-update on
    // `Defaults.style` deliberately: a new style axis then fails to compile
    // HERE, which is the forward coupling this module is for.
    let styleClasses =
        [ for tone in nullaryCases<ToneVariant> () do
              for weight in nullaryCases<StyleWeight> () do
                  for emphasis in nullaryCases<Emphasis> () do
                      for role in nullaryCases<StyleRole> () do
                          for voice in nullaryCases<FontVoice> () do
                              for appearance in nullaryCases<Appearance> () do
                                  for surface in nullaryCases<SurfaceRole> () do
                                      let style: SemanticStyle =
                                          { Defaults.style with
                                              Tone = tone
                                              Weight = weight
                                              Emphasis = emphasis
                                              Role = role
                                              Voice = voice
                                              Appearance = appearance
                                              Surface = surface }

                                      yield! (Theme.className style).Split(' ') ]

    // The remaining families are composed at their emission site rather than in
    // Theme.fs, so the PREFIX is written here and only the suffix is derived.
    // The scan below sees each prefix as a bare trailing-dash fragment, which
    // is why it cannot supply these itself.
    let motionClasses =
        nullaryCases<Motion> ()
        |> List.map (fun m -> "fuaran-motion-" + Theme.motionVar m)

    let iconSizeClasses =
        nullaryCases<IconSize> ()
        |> List.map (fun s -> "fuaran-icon--" + Theme.iconSizeClass s)

    // Sentiment is sign(trend) x polarity, so both polarities over a positive,
    // negative and zero trend reach every sentiment the renderer can emit.
    let trendClasses =
        [ for polarity in nullaryCases<TrendPolarity> () do
              for trend in [ 1.0; -1.0; 0.0 ] do
                  "fuaran-metric-trend-" + fst (Theme.trendSentiment polarity trend) ]

    styleClasses @ motionClasses @ iconSizeClasses @ trendClasses
    |> List.filter (fun s -> s <> "")
    |> Set.ofList

// ─── Source (2): the structural vocabulary, scanned from the sources ───────

/// A finished class name: lower-case segments joined by single hyphens. The
/// shape deliberately rejects a trailing-hyphen fragment (`"fuaran-tone-"`, a
/// concatenation root whose completions come from source (1)) and anything
/// carrying a format specifier (`"fuaran-custom-%s-%s"`, an author-supplied
/// fragment that is not a fixed vocabulary member at all).
let private classTokenShape =
    Regex(@"^fuaran-[a-z0-9]+(-[a-z0-9]+)*$", RegexOptions.Compiled)

let private stringLiteral =
    Regex("\"((?:[^\"\\\\\r\n]|\\\\.)*)\"", RegexOptions.Compiled)

let private scannedClasses () : Set<string> =
    if not (Directory.Exists rendererSourceDir) then
        failwithf
            "Renderer sources absent at %s — the fsproj copies them into the test bin. A coverage scan with no sources to scan reports everything as covered."
            rendererSourceDir

    Directory.EnumerateFiles(rendererSourceDir, "*.fs", SearchOption.AllDirectories)
    |> Seq.collect (fun path ->
        // Line comments go first: they carry worked HTML examples naming
        // classes that no code path emits.
        let source = Regex.Replace(File.ReadAllText path, @"(?m)//.*$", "")

        stringLiteral.Matches source
        |> Seq.cast<Match>
        |> Seq.collect (fun m -> m.Groups[1].Value.Split([| ' '; '\t' |], StringSplitOptions.RemoveEmptyEntries))
        |> Seq.filter classTokenShape.IsMatch)
    |> Set.ofSeq

// ─── Source (3): classes retained for the other tiers (Phase 2897) ─────────
//
//  The reference sheet is ONE vocabulary every host tier ships byte-identical,
//  so a class stays in it while any tier emits it, not only while these
//  renderers do. Phase 2897 moved both F# renderers' unregistered-`Custom`
//  placeholder onto `fuaran-kind-custom-placeholder`; the TypeScript tier (the
//  bundle `Fuaran.UI.Renderer.Web` embeds among them) and the Rust tier still
//  emit `fuaran-custom-placeholder`, and the sheet keeps its rule for them. Left
//  out of the enumeration, the class would read as having left the vocabulary,
//  and the fingerprint every tier copy is stamped with would move while every
//  tier still emits what it emitted. It leaves once, when the last tier stops
//  and its rule goes with it.
//
//  Declared rather than inferred, and falsifiable both ways: an entry these
//  renderers emit again is redundant and fails, and so does one the sheet no
//  longer styles.

type private RetainedClass = { Token: string; Why: string }

let private retainedForOtherTiers: RetainedClass list =
    [ { Token = "fuaran-custom-placeholder"
        Why =
          "the unregistered-Custom placeholder of the TypeScript and Rust tiers; the F# renderers emit fuaran-kind-custom-placeholder" } ]

let private emittedClasses () : Set<string> =
    Set.unionMany
        [ projectedClasses ()
          scannedClasses ()
          retainedForOtherTiers |> List.map _.Token |> Set.ofList ]

/// Phase 2070 — the `Css.Class.*` constants in core's `Css.fs`, by name: the
/// fixed class strings both renderers emit, defined once and referenced by
/// each tier. Fails when none are found, because a tier scan resolving its
/// references against an empty table would report every shared class missing
/// for the wrong reason.
let private sharedClassConstants () : Map<string, string> =
    let path = Path.Combine(rendererSourceDir, "core", "Css.fs")

    let constants =
        Regex.Matches(File.ReadAllText path, "\\[<Literal>\\]\\s*let\\s+([A-Za-z0-9_]+)\\s*=\\s*\"([^\"]*)\"")
        |> Seq.cast<Match>
        |> Seq.map (fun m -> m.Groups[1].Value, m.Groups[2].Value)
        |> Map.ofSeq

    if Map.isEmpty constants then
        failwithf "No Css.Class constants found in %s — the tier scan would resolve nothing." path

    constants

let private sharedClassReference =
    Regex(@"\bCss\.Class\.([A-Za-z0-9_]+)", RegexOptions.Compiled)

/// The same scan, narrowed to ONE tier's sources (`client` / `server` / `core`).
/// Used only by the Lock A mirror below — the coverage assertions above are about
/// the vocabulary as a whole and must never be narrowed to a tier, or a class the
/// server emits would read as uncovered because the client does not.
let private scannedClassesInTier (tier: string) : Set<string> =
    let dir = Path.Combine(rendererSourceDir, tier)

    if not (Directory.Exists dir) then
        failwithf
            "Renderer sources for tier '%s' absent at %s — the fsproj copies them into the test bin. A tier scan with no sources to scan reports every divergence as closed."
            tier
            dir

    let constants = sharedClassConstants ()

    // Phase 2290 — the input and visualisation kinds are planned in core's
    // `ElementPlan.fs`, which BOTH tiers emit, so it is part of each tier's
    // scan. Its served-only floor — the writable rating's native radios, the
    // one floor whose classes the client never emits (it renders
    // `RatingControl` instead) — is cut from the client's view of the file, at
    // the boundaries `ElementPlan.InputPlan.ratingFloor` declares.
    let planPath = Path.Combine(rendererSourceDir, "core", "ElementPlan.fs")

    let planFor (text: string) : string =
        if tier = "client" then
            let a = text.IndexOf("let private ratingFloor", StringComparison.Ordinal)

            let b =
                text.IndexOf("/// The control of one `Form` field", StringComparison.Ordinal)

            if a < 0 || b < a then
                failwithf "the served-only rating floor's boundaries were not found in %s" planPath

            text.Substring(0, a) + text.Substring(b)
        else
            text

    Seq.append (Directory.EnumerateFiles(dir, "*.fs", SearchOption.AllDirectories)) [ planPath ]
    |> Seq.collect (fun path ->
        let raw = File.ReadAllText path
        let raw = if path = planPath then planFor raw else raw
        let source = Regex.Replace(raw, @"(?m)//.*$", "")

        let literals =
            stringLiteral.Matches source
            |> Seq.cast<Match>
            |> Seq.map (fun m -> m.Groups[1].Value)

        // Phase 2070 — a class both renderers emit is a `Css.Class.*` constant
        // in core, so a tier EMITS it by referencing the constant. The reference
        // stands in for the literal it replaced; a name with no constant behind
        // it fails rather than reading as "this tier emits nothing".
        let referenced =
            sharedClassReference.Matches source
            |> Seq.cast<Match>
            |> Seq.map (fun m ->
                let name = m.Groups[1].Value

                match Map.tryFind name constants with
                | Some value -> value
                | None -> failwithf "%s references Css.Class.%s, which core/Css.fs does not define" path name)

        Seq.append literals referenced
        |> Seq.collect (fun s -> s.Split([| ' '; '\t' |], StringSplitOptions.RemoveEmptyEntries))
        |> Seq.filter classTokenShape.IsMatch)
    |> Set.ofSeq

// ─── Phase 1674 — the mirror of fuaran-ts's Lock A divergence allowance ────
//
//  fuaran-ts Lock A asserts class-set EQUALITY between its two renderers, with a
//  closed, spec-cited exception list for the controls whose static floor is
//  deliberately a DIFFERENT control. Phase 1652 settled that the equality premise
//  is worth keeping and recorded why (containment is satisfied by a server
//  renderer that paints nothing, which is the regression class the two grid
//  families actually were), and it asked for the same allowance, in the same
//  shape, in the reference tier — "so that the two tiers cannot declare different
//  exceptions". This is that half.
//
//  WHAT IT CANNOT MIRROR, said plainly rather than implied by its absence. The F#
//  client renderer is React and cannot render to an HTML string on .NET, so
//  there is no per-fixture render to compare and the EQUALITY half of Lock A is
//  not available here. A source-level equality was measured before this shape was
//  chosen and rejected on the evidence: 60 tokens appear in the client sources
//  alone and 11 in the server's, and almost all of them are legitimate — the
//  interaction vocabulary of a hydrated control against the placeholders of an
//  inert one, which `render-fidelity.json` already declares tier by tier. A
//  71-entry list restating that would not be an exception list; it would be a
//  second copy of the fidelity roster, drifting.
//
//  So what is mirrored is the EXCEPTION LIST itself — the same fourteen tokens,
//  the same four controls, the same section citations — with the assertion that
//  carries across instruments: each declared token appears on exactly the tier
//  that claims it and NOT on the other. That is fuaran-ts's own staleness
//  assertion (an entry whose token no longer appears on the tier it claims is
//  recording a divergence that has since closed) plus its converse (a token that
//  has appeared on BOTH tiers means the substitution was closed by one renderer
//  adopting the other's markup, and the entry now exempts a real drift).
//
//  Adding an entry here is a DELIBERATE act with a spec citation, and it is added
//  to BOTH tiers' lists or to neither. That is the whole point of the mirror.

type private TierDivergence =
    {
        Token: string
        /// The tier that emits it. The other must not.
        Tier: string
        Why: string
    }

let private declaredTierDivergences: TierDivergence list =
    // 3.6.9 - the combobox's static floor is `<input list>` + `<datalist>`; the
    // client draws the full listbox popup.
    [ { Token = "fuaran-combobox-list"
        Tier = "client"
        Why = "WIRE_FORMAT.md 3.6.9" }
      { Token = "fuaran-combobox-option"
        Tier = "client"
        Why = "WIRE_FORMAT.md 3.6.9" }
      // 3.6.19 - the token field's static floor is ONE TEXT INPUT carrying the
      // tokens comma-separated. A row of static chips with dead remove buttons
      // would be an affordance inert markup cannot honour.
      { Token = "fuaran-tokens-list"
        Tier = "client"
        Why = "WIRE_FORMAT.md 3.6.19" }
      { Token = "fuaran-tokens-chip"
        Tier = "client"
        Why = "WIRE_FORMAT.md 3.6.19" }
      { Token = "fuaran-tokens-chip-label"
        Tier = "client"
        Why = "WIRE_FORMAT.md 3.6.19" }
      { Token = "fuaran-tokens-chip-remove"
        Tier = "client"
        Why = "WIRE_FORMAT.md 3.6.19" }
      { Token = "fuaran-tokens-suggestions"
        Tier = "client"
        Why = "WIRE_FORMAT.md 3.6.19" }
      { Token = "fuaran-tokens-option"
        Tier = "client"
        Why = "WIRE_FORMAT.md 3.6.19" }
      { Token = "fuaran-tokens-status"
        Tier = "client"
        Why = "WIRE_FORMAT.md 3.6.19" }
      // 3.6.17 - a writable rating floors on native radios and hydrates to a
      // slider. The one family named BOTH ways: the floor emits something the
      // client does not, and the client emits something the floor does not.
      { Token = "fuaran-rating-choice"
        Tier = "server"
        Why = "WIRE_FORMAT.md 3.6.17" }
      { Token = "fuaran-rating-choice-label"
        Tier = "server"
        Why = "WIRE_FORMAT.md 3.6.17" }
      { Token = "fuaran-rating-hits"
        Tier = "client"
        Why = "WIRE_FORMAT.md 3.6.17" }
      { Token = "fuaran-rating-hit"
        Tier = "client"
        Why = "WIRE_FORMAT.md 3.6.17" } ]

// ─── Phase 433 — the vocabulary fingerprint ────────────────────────────────
//
//  `Theme.vocabularyFingerprint` is a PINNED constant a served stylesheet is
//  stamped with, so an SSR host can refuse a sheet written against a different
//  class vocabulary. It cannot be computed inside the shipping library: half the
//  enumeration above is read out of the renderer SOURCES, which a package has no
//  access to at runtime. So the truth is computed HERE — over exactly the union
//  the coverage assertions run on, never a narrower restatement of it — and the
//  constant is checked against it. A vocabulary change therefore fails with the
//  value to paste, rather than leaving hosts asserting a fingerprint that no
//  longer describes what the renderer emits.

/// The digest scheme named by the `fv1:` tag on the constant: SHA-256 over the
/// class names sorted ORDINALLY and joined with `\n`, UTF-8, first 16 hex digits.
/// The sort is spelled out rather than left to `Set`'s ordering because the
/// bytes are a cross-tier contract — a stamped sheet is read by hosts that do
/// not share F#'s comparer.
let private fingerprintOf (classes: Set<string>) : string =
    let ordered =
        classes |> Set.toList |> List.sortWith (fun a b -> String.CompareOrdinal(a, b))

    let bytes = Text.Encoding.UTF8.GetBytes(String.Join("\n", ordered))
    let digest = System.Security.Cryptography.SHA256.HashData bytes
    "fv1:" + Convert.ToHexString(digest).Substring(0, 16).ToLowerInvariant()

/// The fingerprint the packaged stylesheet is stamped with, read back out of the
/// header comment. `None` when the stamp is absent — which is a finding, not a
/// pass: an unstamped sheet is one no host can check.
let private stampedFingerprint () : string option =
    let m =
        Regex.Match(File.ReadAllText referenceCssPath, Regex.Escape Theme.vocabularyFingerprintMarker + @"\s*(\S+)")

    if m.Success then Some m.Groups[1].Value else None

// ─── Declared absences ─────────────────────────────────────────────────────

/// Why the reference stylesheet carries no rule for a class it can emit.
type private Absence =
    /// Another class in the same emission carries the chrome. The suite asserts
    /// the named class DOES have a rule, so the excuse is checkable rather than
    /// a mute-list entry that only has to be plausible.
    | CoveredBy of covering: string * note: string
    /// A deliberate bare hook: the reference sheet holds no opinion here and
    /// the class exists for consumer selectors and dev tooling.
    | BareHook of note: string

/// Whole prefix families the reference sheet leaves bare by contract. A family
/// entry rather than one entry per member because the reason is the same for
/// every member and always will be — these are the three axes documented as
/// consumer hooks in HOST-STYLING-CHECKLIST §2.0/§2.1.
let private unstyledFamilies: (string * string) list =
    [ "fuaran-kind-",
      "§2.1 per-NodeKind base hook. The kind class says WHAT a node is; the inner per-kind class \
       (`.fuaran-box-section`, `.fuaran-callout`, `.fuaran-metric`) carries the chrome. Styling the kind \
       class instead would put a rule on every node of that kind including ones a host has replaced."

      "fuaran-tone-",
      "§2.0 wrapper tone hook. Tone reaches the pixels through the per-component suffix classes \
       (`fuaran-callout-success`, `fuaran-metric-default`); the outer-scoped `.fuaran-tone-X .fuaran-Y` \
       shape was deliberately retired (see the comment above the per-tone Metric rules). A bare rule \
       here would tint every node carrying the tone, which is what that retirement was avoiding." ]

/// Individual classes the reference stylesheet leaves bare, each with the
/// reason. Ordered as the coverage failure prints them.
let private declaredAbsences: (string * Absence) list =
    [ "fuaran-callout-body", CoveredBy("fuaran-callout", "structural body wrapper; the callout carries the chrome")
      "fuaran-card-body",
      CoveredBy("fuaran-box-section", "structural body wrapper; the box / surface carries the chrome")
      "fuaran-modal-body", CoveredBy("fuaran-modal-dialog", "structural body wrapper; the dialog carries the chrome")
      "fuaran-stepper-body", CoveredBy("fuaran-stepper-step", "structural body wrapper; the steps carry the chrome")
      "fuaran-link-protected-wrap",
      CoveredBy("fuaran-link", "zero-paint wrapper around the anchor and its interstitial")
      "fuaran-link-protected", CoveredBy("fuaran-link", "modifier on the anchor; the link rule styles it")
      "fuaran-form-date", CoveredBy("fuaran-form-input", "per-kind modifier; emitted alongside the input class")
      // Phase 1113 — the combobox's text input carries no chrome of its own. It is
      // emitted ALONGSIDE `fuaran-form-field-control` (form) or `fuaran-filter-input`
      // (chip), both of which the sheet's shared input rule already styles; giving it
      // rules too would mean two places to keep a text field looking like a text field.
      "fuaran-combobox-input",
      CoveredBy("fuaran-form-field-control", "identity hook; emitted alongside the styled field/filter input class")
      "fuaran-grid-cell-link", CoveredBy("fuaran-grid-cell", "anchor inside a styled cell")
      "fuaran-map-marker", CoveredBy("fuaran-map-marker-list", "list item; the list carries the layout")
      "fuaran-math", CoveredBy("fuaran-math-block", "grouping hook; the -block / -inline pair carries the chrome")
      "fuaran-progress", CoveredBy("fuaran-progress-bar", "grouping hook; bar / fill / label carry the chrome")
      "fuaran-sparkline-empty", CoveredBy("fuaran-sparkline", "empty-state modifier on the styled sparkline")
      "fuaran-split-pane-left", CoveredBy("fuaran-split-pane", "§3.1 — the base class styles both panes")
      "fuaran-split-pane-right", CoveredBy("fuaran-split-pane", "§3.1 — the base class styles both panes")
      "fuaran-list-ordered", CoveredBy("fuaran-list", "<ol> native numbering; `.fuaran-list` keeps list-style")
      "fuaran-list-unordered", CoveredBy("fuaran-list", "<ul> native markers; `.fuaran-list` keeps list-style")
      "fuaran-tabs-horizontal",
      CoveredBy("fuaran-tabs-vertical", "§3.1 — horizontal is the default axis; only the vertical one needs rules")
      "fuaran-custom-decode-error",
      CoveredBy("fuaran-kind-custom-placeholder", "refusal marker on an element the placeholder rule styles")

      "fuaran-form-checkbox",
      BareHook "native checkbox chrome, deliberately not restyled — the reference sheet restyles no native control"
      "fuaran-form-toggle", BareHook "native checkbox in switch role; same posture as the checkbox above"
      "fuaran-filter-checkbox", BareHook "the filter twin of the form checkbox; same posture"
      "fuaran-filter-toggle", BareHook "the filter twin of the form toggle; same posture"
      "fuaran-file-upload-input", BareHook "native file-input chrome, deliberately not restyled"
      "fuaran-island", BareHook "hydration boundary, zero-paint by construction — a rule here would shift layout"
      "fuaran-custom-wrapper",
      BareHook
          "wraps a HOST-registered custom renderer. Deliberately bare for the reason the custom-placeholder \
           comment gives: a host that registers a renderer must not inherit our visuals."
      "fuaran-custom-hash-mismatch",
      BareHook
          "strict-mode refusal marker on a wrapper that renders no body — there is nothing to paint, and the \
           fact is carried on the data attribute beside it" ]

/// Literals the SOURCE SCAN matches that are not CSS classes at all — the shape
/// heuristic's known misses, named rather than left to be mistaken for classes
/// the sheet forgot.
///
/// This is a different claim from a declared absence, which is why it is a
/// different list: an absence says "this class is emitted and the sheet leaves
/// it bare, here is what carries the chrome"; an entry here says "no element
/// ever carries this string in a `class` attribute, so asking the stylesheet
/// for a rule is the wrong question". Filing one as the other reads, to the
/// next person, as a styling gap nobody got round to.
///
/// FALSIFIABLE ON BOTH SIDES, and that is the whole reason it is a list of
/// pairs rather than a mute-set. The suite asserts every entry is still matched
/// by the scan — so a renamed or deleted literal fails here instead of leaving
/// a permanent exemption behind — and that the reference sheet does NOT style
/// it, since a rule for a token declared "never a class" means one of the two
/// is wrong.
///
/// These tokens stay INSIDE the fingerprinted enumeration deliberately. The
/// fingerprint is a pinned cross-tier constant over everything the sources and
/// projections yield; narrowing it to "only the real classes" would re-pin a
/// four-copy stamp in exchange for detecting strictly LESS renderer change,
/// which is the opposite of what it is for.
let private declaredNonClassTokens: (string * string) list =
    [ "fuaran-form-commit",
      "a window-level DOM EVENT name (the LocalBindings.fs OnSubmit flush), dispatched and listened for — \
       never written into a className"
      "fuaran-renderer",
      "the TRUSTED TYPES POLICY name (TrustedTypes.fs, Phase 1546): passed to `createPolicy` and \
       written by a host into its `Content-Security-Policy: trusted-types` directive — never written \
       into a className" ]

let private absenceMap = Map.ofList declaredAbsences

let private nonClassTokens = declaredNonClassTokens |> List.map fst |> Set.ofList

let private familyReason (cls: string) : string option =
    unstyledFamilies
    |> List.tryPick (fun (prefix, note) ->
        if cls.StartsWith(prefix, StringComparison.Ordinal) then
            Some note
        else
            None)

let private isDeclared (cls: string) =
    (familyReason cls).IsSome
    || absenceMap.ContainsKey cls
    || nonClassTokens.Contains cls

let private parsedCssRules () : (string list * string) list =
    Regex.Matches(strippedCss (), @"([^{}]+)\{([^{}]*)\}")
    |> Seq.map (fun m ->
        let selectors =
            m.Groups[1].Value.Split(',')
            |> Array.map (fun s -> Regex.Replace(s.Trim(), @"\s+", " "))
            |> Array.toList

        selectors, m.Groups[2].Value)
    |> Seq.toList

let private declaredCssProperty (prop: string) (body: string) : string option =
    let m = Regex.Match(body, @"(?:^|[;\s])" + Regex.Escape prop + @"\s*:\s*([^;]+)")

    if m.Success then
        Some(Regex.Replace(m.Groups[1].Value.Trim(), @"\s+", " "))
    else
        None

// ─── Tests ─────────────────────────────────────────────────────────────────

[<Tests>]
let tests =
    testList
        "CssCoverage"
        [
          // The probe before the verdict: a scan that matched nothing would
          // report perfect coverage, and a green result is exactly what it
          // would look like. Pin the floor and the two classes this phase was
          // filed over, so the enumeration cannot quietly stop enumerating.
          test "the enumeration actually enumerates" {
              let emitted = emittedClasses ()

              Expect.isGreaterThan
                  (Set.count emitted)
                  150
                  "the emitted-class enumeration collapsed — a scan matching nothing reports full coverage"

              Expect.isTrue
                  (emitted.Contains "fuaran-field-range")
                  "the scanned structural vocabulary is missing `fuaran-field-range` — source (2) is not reading the renderers"

              Expect.isTrue
                  (emitted.Contains "fuaran-weight-compact")
                  "the projected suffix families are missing `fuaran-weight-compact` — source (1) is not running the Theme projections"

              Expect.isGreaterThan
                  (Set.count (styledClasses ()))
                  150
                  "the reference-CSS selector scan collapsed — every class would then read as unstyled"
          }

          test "every emittable class has a reference-CSS rule or a declared absence" {
              let styled = styledClasses ()

              let uncovered =
                  emittedClasses ()
                  |> Set.filter (fun cls -> not (styled.Contains cls) && not (isDeclared cls))
                  |> Set.toList

              if not uncovered.IsEmpty then
                  failwithf
                      "%d emitted class(es) have no rule in fuaran-reference.css and no declared absence:\n  %s\n\nThree remedies, and which one applies is a question about the token, not about the sheet:\n  * it IS a class and should be styled -> add a rule to content/fuaran-reference.css;\n  * it IS a class the sheet deliberately leaves bare -> declare it in `declaredAbsences` in this file, naming either the class that carries the chrome instead (`CoveredBy`) or the reason there is no reference opinion (`BareHook`);\n  * it is NOT a class at all — a DOM event name, a storage key, a data-attribute fragment the source scan's shape heuristic cannot distinguish -> declare it in `declaredNonClassTokens` in this file with the role it really plays.\nA class emitted with no rule renders unstyled in every host serving the packaged sheet, and nothing else in the build says so."
                      uncovered.Length
                      (String.Join("\n  ", uncovered))
          }

          test "every declared absence names a class that is still emitted" {
              let emitted = emittedClasses ()

              let stale =
                  declaredAbsences
                  |> List.map fst
                  |> List.filter (fun cls -> not (emitted.Contains cls))

              Expect.isEmpty
                  stale
                  (sprintf
                      "declared absence(s) for class(es) the renderers no longer emit: %s — remove the entries. An exemption that outlives its class is how a mute-list starts."
                      (String.Join(", ", stale)))
          }

          test "every declared absence names a class the stylesheet does not already style" {
              let styled = styledClasses ()

              let redundant = declaredAbsences |> List.map fst |> List.filter styled.Contains

              Expect.isEmpty
                  redundant
                  (sprintf
                      "class(es) declared as deliberately unstyled that the stylesheet DOES style: %s — remove the entries, they now describe the opposite of what the sheet does."
                      (String.Join(", ", redundant)))
          }

          // The declared non-class tokens carry the same two falsifiers the
          // absences do, for the same reason: an exemption nothing checks is a
          // mute-list with a comment on it.
          test "every declared non-class token is still matched by the source scan" {
              let scanned = scannedClasses ()

              let stale =
                  declaredNonClassTokens
                  |> List.map fst
                  |> List.filter (fun tok -> not (scanned.Contains tok))

              Expect.isEmpty
                  stale
                  (sprintf
                      "declared non-class token(s) the renderer sources no longer yield: %s — remove the entries. The literal was renamed or deleted, and the declaration now exempts nothing while still reading as a live exception."
                      (String.Join(", ", stale)))
          }

          test "no declared non-class token is styled, or declared as an absence" {
              let styled = styledClasses ()

              let contradicted =
                  declaredNonClassTokens |> List.map fst |> List.filter styled.Contains

              Expect.isEmpty
                  contradicted
                  (sprintf
                      "token(s) declared as never-a-class that the reference stylesheet DOES style: %s — one of the two is wrong. Either the sheet carries a rule matching nothing, or the token really is emitted as a class and belongs in `declaredAbsences` (or simply covered)."
                      (String.Join(", ", contradicted)))

              let bothLists =
                  declaredNonClassTokens |> List.map fst |> List.filter absenceMap.ContainsKey

              Expect.isEmpty
                  bothLists
                  (sprintf
                      "token(s) declared BOTH as a bare class and as never-a-class: %s — the two lists make contradictory claims about the same literal. Keep the one that is true."
                      (String.Join(", ", bothLists)))
          }

          test "every CoveredBy excuse names a class that really is styled" {
              let styled = styledClasses ()

              let broken =
                  declaredAbsences
                  |> List.choose (fun (cls, absence) ->
                      match absence with
                      | CoveredBy(covering, _) when not (styled.Contains covering) -> Some(cls, covering)
                      | _ -> None)

              Expect.isEmpty
                  broken
                  (sprintf
                      "CoveredBy absence(s) whose covering class has no rule either: %s — the class is unstyled and so is its stated cover, which makes the exemption false rather than deliberate."
                      (String.Join(", ", broken |> List.map (fun (cls, covering) -> sprintf "%s -> %s" cls covering))))
          }

          // Phase 2897 — the two falsifiers of a retained class.
          test "every class retained for the other tiers is one these renderers no longer emit" {
              let scanned = scannedClasses ()

              let redundant =
                  retainedForOtherTiers
                  |> List.filter (fun r -> scanned.Contains r.Token)
                  |> List.map _.Token

              Expect.isEmpty
                  redundant
                  (sprintf
                      "retained class(es) the F# renderers emit again: %s — the scan enumerates them, so the entry is redundant. Remove it."
                      (String.Join(", ", redundant)))
          }

          test "every class retained for the other tiers is still styled" {
              let styled = styledClasses ()

              let unstyled =
                  retainedForOtherTiers
                  |> List.filter (fun r -> not (styled.Contains r.Token))
                  |> List.map _.Token

              Expect.isEmpty
                  unstyled
                  (sprintf
                      "retained class(es) the reference sheet no longer styles: %s — the rule left with the last tier that emitted it, so the class has left the vocabulary. Remove the entry and re-pin the fingerprint."
                      (String.Join(", ", unstyled)))
          }

          // Phase 433. Two links in one place, because they fail for different
          // reasons and the remedy differs: the constant going stale means the
          // vocabulary moved and nobody re-pinned it, while the stamp going stale
          // means the constant moved and `-- Css` was not re-run.
          test "the pinned vocabulary fingerprint still describes the live vocabulary" {
              let live = fingerprintOf (emittedClasses ())

              Expect.equal
                  Theme.vocabularyFingerprint
                  live
                  (sprintf
                      "the emitted class vocabulary has changed, so `Theme.vocabularyFingerprint` no longer identifies it. Set it to `%s` in src/Fuaran.UI.Renderer.Core/Theme.fs, then run `dotnet run --project Build.fsproj -- Css` to restamp the stylesheet and its tier copies, in this change-set. A host asserting the old value would accept a sheet written against the old vocabulary."
                      live)
          }

          test "the reference stylesheet is stamped with the pinned fingerprint" {
              match stampedFingerprint () with
              | None ->
                  failwithf
                      "content/fuaran-reference.css carries no `%s` stamp — a served sheet with no fingerprint is one no host can check, which is the silent skew this phase closed. Run `dotnet run --project Build.fsproj -- Css`."
                      Theme.vocabularyFingerprintMarker
              | Some stamped ->
                  Expect.equal
                      stamped
                      Theme.vocabularyFingerprint
                      "the stylesheet's stamped fingerprint and `Theme.vocabularyFingerprint` disagree — a host would refuse the very sheet this renderer ships with. Run `dotnet run --project Build.fsproj -- Css` to restamp, and commit the tier copies with it."
          }

          // Phase 431 task 3. The TS tier ships a BYTE-COPY of this stylesheet,
          // so the cheapest way to extend the coverage floor across the tier is
          // to make the copy's identity executable: identical bytes means the
          // coverage proved above holds there unchanged. Skipped, loudly, in a
          // bare single-repo checkout where the sibling is not on disk.
          //
          // Phase 432 gave the copy a GENERATOR (`Build.fsproj -- Css`) and an
          // authoring-side drift gate (`-- CssCheck`, wired into `Check`), which
          // retired the hand-copy discipline this assertion originally stood in
          // for. It is KEPT rather than deleted because the two answer different
          // questions: the build target asks whether the four copies agree, while
          // this one carries the COVERAGE claim across the tier — the assertions
          // above prove the vocabulary is styled in the canonical sheet, and this
          // is what makes that proof transfer to the TypeScript one. Deleting it
          // would leave the coverage floor canonical-only, which is not what the
          // build target replaced.
          test "every declared tier divergence is still observed on the tier that claims it, and only there" {
              let client = scannedClassesInTier "client"
              let server = scannedClassesInTier "server"

              let tierSet t = if t = "client" then client else server
              let otherSet t = if t = "client" then server else client

              let vanished =
                  declaredTierDivergences
                  |> List.filter (fun d -> not ((tierSet d.Tier).Contains d.Token))

              Expect.isEmpty
                  (vanished |> List.map _.Token)
                  (sprintf
                      "declared tier divergence(s) whose token no longer appears in the %s sources: %s. The substitution closed, or the class was renamed; either way the entry now records a divergence that is not there and would silently permit a real drift on that token. Remove it HERE and in fuaran-ts's DECLARED_TIER_DIVERGENCES - the two lists are one declaration."
                      "claiming tier"
                      (String.Join(", ", vanished |> List.map _.Token)))

              let converged =
                  declaredTierDivergences
                  |> List.filter (fun d -> (otherSet d.Tier).Contains d.Token)

              Expect.isEmpty
                  (converged |> List.map _.Token)
                  (sprintf
                      "declared tier divergence(s) now emitted by BOTH renderers: %s. That is good news and a stale declaration at once - one tier adopted the other's markup, so the exception is spent and is now exempting a token both tiers are supposed to agree about. Remove it HERE and in fuaran-ts."
                      (String.Join(", ", converged |> List.map _.Token)))
          }

          // Phase 1674 - the pin for the file-input class, and the reason it is a
          // TEST rather than a stylesheet rule or a coverage declaration.
          //
          // Until this phase the client renderer emitted `fuaran-file-upload-input`
          // on a FileUpload's `<input type="file">` and the server emitted
          // `fuaran-file-upload-control` on the same element. Neither instrument in
          // this file could see it: the byte comparison below compares STYLESHEETS
          // and neither name is styled (native file-input chrome is deliberately not
          // restyled), and the coverage assertions above see both names present and
          // both declared as bare hooks. A name that is in the vocabulary and
          // unstyled is invisible from either side - which is exactly how it
          // survived long enough for two more hosts to copy the server's spelling.
          //
          // So the claim is made where it can be checked: the two tiers name the
          // same element the same way. It is deliberately NOT in
          // `declaredTierDivergences` above - that list is for substitutions the
          // spec SANCTIONS, and this was never sanctioned.
          test "both F# renderers name the file input with the same class" {
              let client = scannedClassesInTier "client"
              let server = scannedClassesInTier "server"

              let uploadClasses (set: Set<string>) =
                  set
                  |> Set.filter (fun c -> c.StartsWith("fuaran-file-upload", StringComparison.Ordinal))

              let onlyClient = Set.difference (uploadClasses client) (uploadClasses server)
              let onlyServer = Set.difference (uploadClasses server) (uploadClasses client)

              Expect.isTrue
                  ((uploadClasses client).Contains "fuaran-file-upload-input")
                  "the client renderer emits `fuaran-file-upload-input` on the file input"

              Expect.isTrue
                  ((uploadClasses server).Contains "fuaran-file-upload-input")
                  "the server renderer emits `fuaran-file-upload-input` on the file input - the two SSR tiers must name one element one way, or a host selector and a static-vs-client DOM comparison written against either is wrong about the other"

              Expect.isEmpty (Set.toList onlyClient) "file-upload class(es) the client emits and the server does not"

              Expect.isEmpty (Set.toList onlyServer) "file-upload class(es) the server emits and the client does not"
          }

          test "the TypeScript tier's stylesheet copy is byte-identical" {
              match tryFindTsCssCopy () with
              | None -> skiptest "fuaran-ts sibling not present in this checkout — byte-copy parity not checked here"
              | Some tsPath ->
                  let reference = File.ReadAllBytes referenceCssPath
                  let copy = File.ReadAllBytes tsPath

                  Expect.equal
                      (Convert.ToHexString(System.Security.Cryptography.SHA256.HashData copy))
                      (Convert.ToHexString(System.Security.Cryptography.SHA256.HashData reference))
                      (sprintf
                          "%s has drifted from the reference stylesheet, so the class coverage proved above does not carry to the TypeScript tier. The copy is generated: run `dotnet run --project Build.fsproj -- Css` and commit the result in the same change-set as the canonical edit."
                          tsPath)
          }

          test "solid action controls read §1.4b on-solid fallback hooks and carry no bare white literal" {
              let stripped = strippedCss ()
              let rules = parsedCssRules ()

              let colorFor (selector: string) =
                  rules
                  |> List.filter (fun (sels, _) -> List.contains selector sels)
                  |> List.choose (fun (_, body) -> declaredCssProperty "color" body)

              Expect.isFalse
                  (Regex.IsMatch(stripped, @"(?:^|[;\s{])color\s*:\s*(?:white|#fff(?:fff)?)\b", RegexOptions.IgnoreCase))
                  "fuaran-reference.css must not hardcode bare `color: white` or `color: #fff`/`#ffffff` on solid controls"

              Expect.equal
                  (colorFor ".fuaran-button-primary")
                  [ "var(--fuaran-tone-brand-on-solid, #ffffff)" ]
                  ".fuaran-button-primary must read --fuaran-tone-brand-on-solid with #ffffff fallback"

              Expect.equal
                  (colorFor ".fuaran-button-destructive")
                  [ "var(--fuaran-tone-critical-on-solid, #ffffff)" ]
                  ".fuaran-button-destructive must read --fuaran-tone-critical-on-solid with #ffffff fallback"

              Expect.equal
                  (colorFor ".fuaran-form-submit")
                  [ "var(--fuaran-tone-brand-on-solid, #ffffff)" ]
                  ".fuaran-form-submit must read --fuaran-tone-brand-on-solid with #ffffff fallback"
          }

          test "every ToneVariant has a styled .fuaran-toast-{tone} border-color rule" {
              let styled = styledClasses ()
              let stripped = strippedCss ()

              for tone in nullaryCases<ToneVariant> () do
                  let suffix = Theme.toneVar tone
                  let cls = "fuaran-toast-" + suffix

                  Expect.isTrue (styled.Contains cls) (sprintf "missing .%s rule in fuaran-reference.css" cls)

                  let pattern =
                      @"\."
                      + Regex.Escape cls
                      + @"\s*\{[^}]*border-color\s*:\s*var\(--fuaran-tone-"
                      + Regex.Escape suffix
                      + @"-border,\s*#[0-9a-fA-F]{6}\)"

                  Expect.isTrue
                      (Regex.IsMatch(stripped, pattern))
                      (sprintf ".%s must bind border-color to var(--fuaran-tone-%s-border, <hex fallback>)" cls suffix)
          }

          test ".fuaran-split-pane neutralises forced card chrome when a child owns its landmark surface" {
              let rules = parsedCssRules ()

              let baseBodies =
                  rules
                  |> List.filter (fun (sels, _) -> List.contains ".fuaran-split-pane" sels)
                  |> List.map snd

              Expect.equal
                  (baseBodies |> List.choose (declaredCssProperty "background"))
                  [ "var(--fuaran-tone-default-bg, #ffffff)" ]
                  "plain .fuaran-split-pane keeps its default card background"

              let optOutSelectors =
                  [ ".fuaran-split-pane:has(> [role=\"navigation\"])"
                    ".fuaran-split-pane:has(> [role=\"main\"])"
                    ".fuaran-split-pane:has(> [role=\"complementary\"])"
                    ".fuaran-split-pane:has(> [role=\"region\"])"
                    ".fuaran-split-pane:has(> nav)"
                    ".fuaran-split-pane:has(> main)"
                    ".fuaran-split-pane:has(> aside)"
                    ".fuaran-split-pane:has(> .fuaran-node > nav)"
                    ".fuaran-split-pane:has(> .fuaran-node > main)"
                    ".fuaran-split-pane:has(> .fuaran-node > aside)" ]

              for sel in optOutSelectors do
                  let bodies =
                      rules |> List.filter (fun (sels, _) -> List.contains sel sels) |> List.map snd

                  Expect.isNonEmpty bodies (sprintf "missing split-pane surface opt-out rule for `%s`" sel)

                  for prop, expected in
                      [ "background", "transparent"
                        "border", "none"
                        "border-radius", "0"
                        "padding", "0" ] do
                      Expect.equal
                          (bodies |> List.choose (declaredCssProperty prop))
                          [ expected ]
                          (sprintf "`%s` must neutralise `%s` to `%s`" sel prop expected)
          }

          test "inline horizontal stacks align children on the text baseline while block rows keep default alignment" {
              let stripped = strippedCss ()
              let rules = parsedCssRules ()

              let baseBodies =
                  rules
                  |> List.filter (fun (sels, _) -> List.contains ".fuaran-stack-horizontal" sels)
                  |> List.map snd

              Expect.isNonEmpty baseBodies "missing base .fuaran-stack-horizontal rule"

              for body in baseBodies do
                  Expect.isNone
                      (declaredCssProperty "align-items" body)
                      ".fuaran-stack-horizontal base rule must not set align-items unconditionally (cards of unequal height top-align/stretch)"

              let expectedSel =
                  ".fuaran-stack-horizontal:has(> :is(.fuaran-kind-badge, .fuaran-kind-text, .fuaran-kind-button, .fuaran-kind-link, .fuaran-kind-icon, .fuaran-kind-heading)):not(:has(> :not(.fuaran-kind-badge, .fuaran-kind-text, .fuaran-kind-button, .fuaran-kind-link, .fuaran-kind-icon, .fuaran-kind-heading)))"

              let m = Regex.Match(stripped, Regex.Escape expectedSel + @"\s*\{([^}]*)\}")
              Expect.isTrue m.Success "missing baseline-alignment rule for inline-only horizontal stacks"

              Expect.equal
                  (declaredCssProperty "align-items" m.Groups[1].Value)
                  (Some "baseline")
                  "inline horizontal stack rule must declare align-items: baseline"
          }

          test
              "table and grid cells baseline-align, zero nested node margins, and wrap unbroken tokens inside fixed columns" {
              let rules = parsedCssRules ()

              for tbl in [ ".fuaran-grid"; ".fuaran-table" ] do
                  let bodies =
                      rules |> List.filter (fun (sels, _) -> List.contains tbl sels) |> List.map snd

                  Expect.equal
                      (bodies |> List.choose (declaredCssProperty "table-layout"))
                      [ "fixed" ]
                      (sprintf "%s must set table-layout: fixed so unbroken tokens wrap within columns" tbl)

              for cell in [ ".fuaran-grid-cell"; ".fuaran-table-cell" ] do
                  let bodies =
                      rules |> List.filter (fun (sels, _) -> List.contains cell sels) |> List.map snd

                  Expect.equal
                      (bodies |> List.choose (declaredCssProperty "vertical-align"))
                      [ "baseline" ]
                      (sprintf "%s must set vertical-align: baseline" cell)

                  Expect.equal
                      (bodies |> List.choose (declaredCssProperty "overflow-wrap"))
                      [ "anywhere" ]
                      (sprintf "%s must set overflow-wrap: anywhere" cell)

                  let nodeChild = cell + " > .fuaran-node"

                  let childBodies =
                      rules
                      |> List.filter (fun (sels, _) -> List.contains nodeChild sels)
                      |> List.map snd

                  Expect.equal
                      (childBodies |> List.choose (declaredCssProperty "margin-bottom"))
                      [ "0" ]
                      (sprintf "%s must zero node bottom margin inside cells" nodeChild)

              for atom in
                  [ ".fuaran-badge"
                    ".fuaran-button"
                    ".fuaran-grid-cell-button"
                    ".fuaran-grid-cell-pill" ] do
                  let bodies =
                      rules |> List.filter (fun (sels, _) -> List.contains atom sels) |> List.map snd

                  Expect.equal
                      (bodies |> List.choose (declaredCssProperty "overflow-wrap"))
                      [ "normal" ]
                      (sprintf "%s must keep overflow-wrap: normal so badges and buttons do not split mid-word" atom)

              for reorder in [ ".fuaran-grid-reorder-header"; ".fuaran-grid-reorder-cell" ] do
                  let bodies =
                      rules
                      |> List.filter (fun (sels, _) -> List.contains reorder sels)
                      |> List.map snd

                  Expect.equal
                      (bodies |> List.choose (declaredCssProperty "width"))
                      [ "2.25rem" ]
                      (sprintf "%s must use explicit 2.25rem width under table-layout: fixed" reorder)
          }

          test "all labelled control families share one label rule reading theme tokens" {
              let rules = parsedCssRules ()

              let expectedLabels =
                  [ ".fuaran-form-label"
                    ".fuaran-select-label"
                    ".fuaran-filter-label"
                    ".fuaran-file-upload-label" ]

              let sharedRules =
                  rules
                  |> List.filter (fun (sels, _) -> expectedLabels |> List.forall (fun l -> List.contains l sels))

              Expect.hasLength
                  sharedRules
                  1
                  "exactly one shared CSS rule must cover form, select, filter chip, and file-upload labels"

              let _, body = List.head sharedRules

              Expect.equal
                  (declaredCssProperty "font-size" body)
                  (Some "var(--fuaran-text-sm, 13px)")
                  "shared label rule must read --fuaran-text-sm"

              Expect.equal
                  (declaredCssProperty "font-weight" body)
                  (Some "var(--fuaran-font-weight-medium, 500)")
                  "shared label rule must read --fuaran-font-weight-medium"

              Expect.equal
                  (declaredCssProperty "color" body)
                  (Some "var(--fuaran-tone-subdued-fg, #636b79)")
                  "shared label rule must read --fuaran-tone-subdued-fg"

              for lbl in expectedLabels do
                  let matches = rules |> List.filter (fun (sels, _) -> List.contains lbl sels)

                  Expect.hasLength
                      matches
                      1
                      (sprintf "%s must have no separate override rule outside the shared control-label rule" lbl)
          }

          test "every StyleWeight and Emphasis modifier class has a reference-CSS rule" {
              let styled = styledClasses ()

              for cls in
                  [ "fuaran-weight-compact"
                    "fuaran-weight-standard"
                    "fuaran-weight-spacious"
                    "fuaran-emphasis-quiet"
                    "fuaran-emphasis-normal"
                    "fuaran-emphasis-loud" ] do
                  Expect.isTrue (styled.Contains cls) (sprintf "missing reference-CSS rule for .%s" cls)
          }

          test "5-layer runtime state cascade preserves selection fill and indicator under hover and disabled" {
              let rules = parsedCssRules ()

              let hasPropWith (selector: string) (prop: string) (needle: string) =
                  rules
                  |> List.filter (fun (sels, _) -> List.contains selector sels)
                  |> List.choose (fun (_, body) -> declaredCssProperty prop body)
                  |> List.exists (fun v -> v.Contains(needle, StringComparison.Ordinal))

              Expect.isTrue
                  (hasPropWith
                      ".fuaran-grid-row-selected:hover:not([aria-disabled=\"true\"])"
                      "background"
                      "--fuaran-selection-bg")
                  "selected+hovered grid row must preserve --fuaran-selection-bg"

              Expect.isTrue
                  (hasPropWith
                      ".fuaran-grid-row-selected:hover:not([aria-disabled=\"true\"])"
                      "border-inline-start"
                      "--fuaran-selection-indicator")
                  "selected+hovered grid row must preserve --fuaran-selection-indicator"

              Expect.isTrue
                  (hasPropWith ".fuaran-grid-row-selected[aria-disabled=\"true\"]" "background" "--fuaran-selection-bg")
                  "selected+disabled grid row must preserve --fuaran-selection-bg"

              Expect.isTrue
                  (hasPropWith
                      ".fuaran-grid-row-selected[aria-disabled=\"true\"]"
                      "border-inline-start"
                      "--fuaran-selection-indicator")
                  "selected+disabled grid row must preserve --fuaran-selection-indicator"

              Expect.isTrue
                  (hasPropWith
                      ".fuaran-segmented-horizontal .fuaran-segmented-option[aria-checked=\"true\"]:disabled"
                      "background"
                      "--fuaran-selection-bg")
                  "selected+disabled segmented option must preserve --fuaran-selection-bg"

              Expect.isTrue
                  (hasPropWith
                      ".fuaran-segmented-horizontal .fuaran-segmented-option[aria-checked=\"true\"]:disabled"
                      "border-color"
                      "--fuaran-selection-indicator")
                  "selected+disabled segmented option must preserve --fuaran-selection-indicator"

              Expect.isTrue
                  (hasPropWith ".fuaran-button[aria-pressed=\"true\"]:disabled" "background" "--fuaran-selection-bg")
                  "selected+disabled pressed button must preserve --fuaran-selection-bg"

              Expect.isTrue
                  (hasPropWith
                      ".fuaran-button[aria-pressed=\"true\"]:disabled"
                      "border-color"
                      "--fuaran-selection-indicator")
                  "selected+disabled pressed button must preserve --fuaran-selection-indicator"

              Expect.isTrue
                  (hasPropWith
                      ".fuaran-tab-active.fuaran-tab-disabled::after"
                      "background"
                      "--fuaran-selection-indicator")
                  "selected+disabled tab indicator must preserve --fuaran-selection-indicator"
          }

          test "a writable rating contains its click layer, is sized to its stars, and insets the layer by its padding" {
              // The rules that put each click cell over the half star it stands for. What they add up to on a laid-out
              // page is tests/content-js/rating-geometry.mjs's claim, in a real browser; this names the rule that moved.
              let rules = parsedCssRules ()

              let declared (selector: string) (prop: string) =
                  rules
                  |> List.filter (fun (sels, _) -> List.contains selector sels)
                  |> List.choose (snd >> declaredCssProperty prop)

              Expect.equal
                  (declared ".fuaran-rating" "position")
                  [ "relative" ]
                  "the control must be its click layer's containing block, or the layer covers the form around it"

              Expect.equal
                  (declared ".fuaran-rating" "width")
                  [ "fit-content" ]
                  "a form must not stretch the control, or the cells spread away from the stars"

              Expect.equal (declared ".fuaran-rating-hits" "position") [ "absolute" ] "the layer lies over the stars"
              Expect.equal (declared ".fuaran-rating-hits" "inset") [ "0" ] "a bare rating's layer is its star row"

              let fieldPadding = declared ".fuaran-form-field-control" "padding"

              Expect.equal
                  fieldPadding
                  [ "6px var(--fuaran-space-sm, 8px) 6px var(--fuaran-space-sm, 8px)" ]
                  "a form field control's inline padding is --fuaran-space-sm on both sides"

              Expect.equal
                  (declared ".fuaran-form-field-control.fuaran-rating > .fuaran-rating-hits" "inset-inline")
                  [ "var(--fuaran-space-sm, 8px)" ]
                  "in a form the layer stops short of that same padding"
          }

          test "one painter per kind: a kind that paints its own element leaves its wrapper unpainted" {
              // Phase 3205. A node's appearance classes sit on its wrapper, and the generic
              // `.fuaran-appearance-*` rules paint the wrapper. A kind with ELEMENT painters
              // (`.fuaran-kind-<k>.fuaran-appearance-* > ...`) must be in the sheet's one list
              // of self-painting kinds, whose wrappers draw nothing, or the appearance is
              // drawn twice; and a listed kind must have element painters, or it draws none.
              let skin =
                  Regex.Replace((File.ReadAllText skinCssPath).Replace("\r\n", "\n"), @"/\*[\s\S]*?\*/", "")

              let elementPainters =
                  Regex.Matches(skin, @"\.fuaran-kind-([a-z-]+)\.fuaran-appearance-[a-z]+(?:\.fuaran-tone-[a-z]+)?\s*>")
                  |> Seq.map (fun m -> m.Groups[1].Value)
                  |> Set.ofSeq

              let neutraliser =
                  Regex.Matches(skin, @"\.fuaran-node:is\(([^)]*)\)\[class\*=""fuaran-appearance-""\]\s*\{([^}]*)\}")
                  |> Seq.toList

              Expect.equal neutraliser.Length 1 "the sheet states the self-painting kinds in exactly one rule"

              let listed =
                  neutraliser.Head.Groups[1].Value.Split(',')
                  |> Array.map (fun s -> s.Trim().Replace(".fuaran-kind-", ""))
                  |> Set.ofArray

              let body = neutraliser.Head.Groups[2].Value

              for decl in [ "background: transparent"; "border-color: transparent"; "border-width: 0" ] do
                  Expect.stringContains body decl (sprintf "the self-painting kinds' wrapper rule must set %s" decl)

              Expect.isNonEmpty (Set.toList elementPainters) "the sheet has element painters"

              Expect.equal
                  listed
                  elementPainters
                  "the kinds whose wrapper draws no appearance are exactly the kinds that paint their own element"
          }

          test
              "fuaran-mechanics.css is free of aesthetic colour literals and :root declarations, and concatenates cleanly with fuaran-reference-skin.css" {
              Expect.isTrue (File.Exists mechanicsCssPath) "fuaran-mechanics.css must be packaged into test output"
              Expect.isTrue (File.Exists skinCssPath) "fuaran-reference-skin.css must be packaged into test output"

              let mechanicsText = (File.ReadAllText mechanicsCssPath).Replace("\r\n", "\n")
              let skinText = (File.ReadAllText skinCssPath).Replace("\r\n", "\n")
              let referenceText = (File.ReadAllText referenceCssPath).Replace("\r\n", "\n")

              let expectedConcat =
                  mechanicsText.TrimEnd('\n')
                  + "\n\n"
                  + skinText.TrimStart('\n').TrimEnd('\n')
                  + "\n"

              Expect.equal
                  referenceText
                  expectedConcat
                  "fuaran-reference.css must equal deterministic concatenation of fuaran-mechanics.css + fuaran-reference-skin.css"

              let strippedMechanics = Regex.Replace(mechanicsText, @"/\*[\s\S]*?\*/", "")

              Expect.stringContains
                  strippedMechanics
                  "@layer fuaran.mechanics"
                  "fuaran-mechanics.css must declare @layer fuaran.mechanics"

              let colorMatch =
                  Regex.Match(strippedMechanics, @"#[0-9a-fA-F]{3,8}\b|oklch\(|rgba?\(|hsla?\(")

              Expect.isFalse
                  colorMatch.Success
                  (sprintf
                      "fuaran-mechanics.css must contain zero aesthetic colour literals (found %s)"
                      colorMatch.Value)

              Expect.isFalse
                  (Regex.IsMatch(strippedMechanics, @":root\b"))
                  "fuaran-mechanics.css must declare zero :root theme variable blocks"

              let strippedSkin = Regex.Replace(skinText, @"/\*[\s\S]*?\*/", "")

              for layer in [ "fuaran.surfaces"; "fuaran.components"; "fuaran.utilities" ] do
                  Expect.stringContains
                      strippedSkin
                      layer
                      (sprintf "fuaran-reference-skin.css must declare @layer %s" layer)

              let skinRules =
                  Regex.Matches(strippedSkin, @"([^{}]+)\{([^{}]*)\}")
                  |> Seq.map (fun m ->
                      let sels =
                          m.Groups[1].Value.Split(',')
                          |> Array.map (fun s -> Regex.Replace(s.Trim(), @"\s+", " "))
                          |> Array.toList

                      sels, m.Groups[2].Value)
                  |> Seq.toList

              let hasSkinToken (selector: string) (needle: string) =
                  skinRules
                  |> List.filter (fun (sels, _) -> List.contains selector sels)
                  |> List.exists (fun (_, body) -> body.Contains(needle, StringComparison.Ordinal))

              // The automatic treatment reads the node's wrapper (where the style
              // classes sit) and styles the landmark inside it; a declared appearance
              // or a separating surface on the wrapper suppresses it.
              let undeclared =
                  ".fuaran-node:not([class*=\"fuaran-appearance-\"]):not(.fuaran-surface-region):not(.fuaran-surface-sunken):not(.fuaran-surface-chrome):not(.fuaran-surface-overlay)"

              let section = undeclared + " > .fuaran-box-section"
              let aside = undeclared + " > .fuaran-box-aside"

              for tok in
                  [ "--fuaran-section-auto-bg"
                    "--fuaran-section-auto-border-width"
                    "--fuaran-section-auto-border-color"
                    "--fuaran-section-auto-shadow"
                    "--fuaran-section-auto-radius"
                    "--fuaran-section-auto-padding" ] do
                  Expect.isTrue (hasSkinToken section tok) (sprintf "%s must consume %s" section tok)

              Expect.isTrue
                  (hasSkinToken (section + "::before") "--fuaran-section-auto-rule-top")
                  (sprintf "%s::before must consume --fuaran-section-auto-rule-top" section)

              Expect.isTrue
                  (hasSkinToken aside "--fuaran-aside-auto-rule-start")
                  (sprintf "%s must consume --fuaran-aside-auto-rule-start" aside)

              // No rule may style a landmark by a style class on the landmark itself:
              // the renderer never puts one there, so such a rule cannot match.
              let deadLandmark =
                  Regex.Match(
                      strippedSkin,
                      @"\.fuaran-box-[a-z]+(?:\.fuaran-(?:surface|appearance)-|:not\(\[class\*=""fuaran-appearance-)"
                  )

              Expect.isFalse
                  deadLandmark.Success
                  (sprintf
                      "a selector reads a style class on a landmark element, which never carries one: %s"
                      deadLandmark.Value)

              match tryFindTsMechanicsCssCopy () with
              | None -> ()
              | Some tsMechPath ->
                  let expected = File.ReadAllBytes mechanicsCssPath
                  let actual = File.ReadAllBytes tsMechPath

                  Expect.equal
                      (Convert.ToHexString(System.Security.Cryptography.SHA256.HashData actual))
                      (Convert.ToHexString(System.Security.Cryptography.SHA256.HashData expected))
                      (sprintf "%s must stay byte-identical to fuaran-mechanics.css" tsMechPath)
          }

          test
              "Phase 3343 — mount-boundary isolation rule in mechanics and 191-token re-anchor rule in skin/reference CSS" {
              let strippedMech =
                  Regex.Replace(File.ReadAllText mechanicsCssPath, @"/\*[\s\S]*?\*/", "")

              let strippedSkin =
                  Regex.Replace(File.ReadAllText skinCssPath, @"/\*[\s\S]*?\*/", "")

              let strippedRef = strippedCss ()

              Expect.isTrue
                  (Regex.IsMatch(strippedMech, @"\.fuaran-mount-boundary\s*\{[^}]*isolation\s*:\s*isolate\s*;"))
                  "fuaran-mechanics.css must declare .fuaran-mount-boundary { isolation: isolate; }"

              let mountRulePattern =
                  @"\.fuaran-mount-boundary:not\(\[data-fuaran-theme-inherit=""true""\]\)\s*,\s*\.fuaran-mount-placeholder:not\(\[data-fuaran-theme-inherit=""true""\]\)\s*\{([\s\S]*?)\}"

              let skinMatch = Regex.Match(strippedSkin, mountRulePattern)
              let refMatch = Regex.Match(strippedRef, mountRulePattern)

              Expect.isTrue
                  skinMatch.Success
                  "fuaran-reference-skin.css must declare the unconsenting mount-boundary re-anchor rule"

              Expect.isTrue
                  refMatch.Success
                  "fuaran-reference.css must carry the concatenated mount-boundary re-anchor rule"

              let decls =
                  Regex.Matches(
                      skinMatch.Groups[1].Value,
                      @"(--fuaran-[a-z0-9-]+)\s*:\s*var\(--fuaran-root-([a-z0-9-]+)\s*,\s*([^;]+)\);"
                  )

              Expect.equal
                  decls.Count
                  191
                  "mount-boundary re-anchor rule must reset all 191 typed --fuaran-* tokens via --fuaran-root-* anchors"
          } ]
