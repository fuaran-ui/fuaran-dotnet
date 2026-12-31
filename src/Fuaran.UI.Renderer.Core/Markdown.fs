module Fuaran.UI.Renderer.Markdown

// ============================================================================
//  Fuaran — deterministic GFM markdown renderer (Phase 292).
//
//  ONE renderer, shared by every Fuaran host. This module lives in
//  `Fuaran.UI.Renderer.Core` (the FSharp.Core-only spine, Phase 138) so the
//  Fable client renderer (`Fuaran.UI.Renderer`) and the .NET server renderer
//  (`Fuaran.UI.Renderer.Server`) run *the same code* — F#-side SSR↔CSR parity
//  is therefore by construction, not by spec-matching. It replaces the old
//  split where the client used the npm `marked` library and the server used
//  Markdig (two different renders of the same node → hydration-mismatch risk).
//
//  TARGET: the GFM spec (github.github.com/gfm). Pragmatic bar — implement the
//  GFM feature set common-case correct; pathological CommonMark edge cases fall
//  to the escaped-literal fallback (nothing renders *wrong*, just plainly).
//
//  THE THREE BUCKETS (the contract — also pinned in fuaran-dotnet/docs/WIRE_FORMAT.md
//  §12 and fuaran-dotnet/docs/MARKDOWN.md):
//
//    IN  — CommonMark core: ATX + setext headings, paragraphs, emphasis/strong,
//          inline + fenced + indented code, blockquotes, ordered/unordered
//          lists, thematic breaks, inline AND reference links, images, `<url>`
//          autolinks, hard/soft breaks, HTML entities, backslash escapes; PLUS
//          GFM: tables, strikethrough, task-list items, bare-URL autolinks.
//
//    OUT — raw/inline HTML is ESCAPED, never passed through (consistent with
//          GFM's tagfilter; a security win — no raw-HTML injection surface).
//          Engine-dependent extensions — math (`$…$`/KaTeX), Mermaid — would
//          need host-specific render engines → different DOM per host → they
//          would BREAK the byte-parity this renderer exists to guarantee, so
//          they live as a `Custom` node / client-only post-hydration pass
//          (math: Phase 293), permanently. Not a TODO.
//
//    DEFERRED — demand-gated, escaped-literal until then: emoji shortcodes,
//          footnotes, heading auto-anchors, sub/superscript, definition lists.
//          The full named-HTML-entity table (only the common subset decodes
//          today). Adding any later is a graceful upgrade, not a break.
//
//  CANONICAL OUTPUT FORMAT (the cross-host byte-parity contract — TS + Python
//  reproduce this exactly; the §11.1-style gate diffs against it):
//    * Text escaping: `&` `<` `>` `"` only (cmark's set); `'` is left literal.
//    * Every top-level block emits its element followed by a single `\n`.
//    * Container blocks (blockquote, list, list item) wrap their rendered
//      children, each child already carrying its trailing `\n`.
//    * Fenced/indented code: `<pre><code[ class="language-LANG"]>` + escaped
//      content (always ending in `\n`) + `</code></pre>` — identical to the
//      Phase 290 `CodeBlock` node's deterministic `<pre><code>` shape.
//    * Tables route to the `fuaran-table` / `fuaran-table-header` /
//      `fuaran-table-row` / `fuaran-table-cell` class vocabulary — identical
//      to the `Table` NodeKind render (so a markdown table and a `Table` node
//      look the same and share its parity coverage).
//    * No regex anywhere (engine semantics differ across hosts → a parity
//      hazard); manual scanning only.
//
//  SANITIZATION: the renderer escapes by construction — every text run is
//  HTML-escaped, raw HTML never passes through, and every link/image URL goes
//  through the scheme floor. The `Sanitize.sanitizeMarkdownHtml`
//  contract (SANITIZATION.md) is still applied as defence-in-depth, but its
//  surface is now far smaller (no library output to police). See SANITIZATION.md.
//
//  DESTINATION POLICY (Phase 1032). The scheme floor answers "is this URL safe
//  to have"; it does not answer "is this destination one the composition
//  declared". `toHtmlWithEgress` consults a `Sanitize.EgressPolicy` for every
//  link (`EgressClass.Hyperlink`) and image (`EgressClass.Media`) destination,
//  and a refused one renders the Phase 1026 refusal shape — the inert
//  `about:blank#fuaran-egress-refused` href plus a `data-fuaran-egress-refused`
//  marker naming the class and the host, never the path or the query.
//
//  `toHtml` SURVIVES AS THE PERMISSIVE CASE — `toHtmlWithEgress
//  Sanitize.permissiveEgress`, byte-for-byte. Three reasons, and they are the
//  same reasons every other posture inversion here is reached BY NAME:
//    * the corpus is a cross-host byte-parity contract, so flipping the pure
//      function's default would rewrite existing fixtures in five hosts in one
//      act — a mass churn is exactly where a real divergence hides;
//    * `toHtml` is published surface on an Apache-2.0 package, and a host
//      author who wants the pure function should reach it deliberately rather
//      than meet a silent behaviour swap;
//    * keeping it named makes an unpolicied markdown render greppable, which is
//      the property the refusal shape exists to give.
//  What makes the guarantee AMBIENT is not this function's default but the
//  renderer call sites: the client tier, the SSR tier and the email projection
//  all pass their context's `EgressPolicy`, whose own default denies.
//
//  CITATIONS (Phase 2591, WIRE_FORMAT.md §3.6.32). `toHtmlCited` takes the figures a
//  text declares. A link whose destination is `cite:<a declared name>` draws a span
//  carrying `data-fact`, in the line of text, and asks no egress question because it
//  has no destination. Anything else, an undeclared name included, is the link it
//  always was, so the number stays in the sentence and nothing is invented.
//
//  THE SCHEME FLOOR'S OWN ANSWER IS UNCHANGED. A URL the floor rejects
//  (`javascript:`, an unknown scheme, a protocol-relative reference) still
//  renders the bare `about:blank` it has rendered since Phase 292, with no
//  marker — see `markdownDestination` for why that is a decision rather than an
//  inconsistency.
// ============================================================================

open System
open System.Text

// `escapeHtml` / `toHtml` open with an `isNull` test on their `string` input —
// the same defence-in-depth floor `Sanitize.fs` documents (a hand-built or
// wire-decoded record can carry a null the type says cannot exist), which F# 10's
// nullness checker rejects on a non-nullable `string` (FS3261). The project-wide
// `<Nullable>disable</Nullable>` does not travel under Fable — there the ENTRY
// project's setting governs the whole source graph — so the suppression is
// file-scoped here. See the note in `Sanitize.fs`.
#nowarn "3261"

// ─── Fable-safe primitives ──────────────────────────────────────────────────
// (Avoid BCL surface Fable doesn't reliably cover — `String(char,int)` and
//  `Char.ConvertFromUtf32` — so the renderer transpiles cleanly to JS.)

/// `n` copies of char `c` as a string.
let private repeatChar (c: char) (n: int) : string =
    if n <= 0 then "" else String.replicate n (string c)

/// A Unicode code point as a string (UTF-16, surrogate-paired above the BMP).
let private fromCodePoint (cp: int) : string =
    if cp <= 0xFFFF then
        string (char cp)
    else
        let c = cp - 0x10000
        string (char (0xD800 + (c >>> 10))) + string (char (0xDC00 + (c &&& 0x3FF)))

// ─── HTML escaping ──────────────────────────────────────────────────────────

/// Escape a text run for HTML body / attribute context. Matches cmark's set:
/// `&` `<` `>` `"`. `'` is intentionally left literal (cmark does the same),
/// which keeps the output deterministic and minimal.
let escapeHtml (s: string) : string =
    if isNull s || s = "" then
        ""
    else
        let sb = StringBuilder(s.Length + 16)

        for ch in s do
            match ch with
            | '&' -> sb.Append "&amp;" |> ignore
            | '<' -> sb.Append "&lt;" |> ignore
            | '>' -> sb.Append "&gt;" |> ignore
            | '"' -> sb.Append "&quot;" |> ignore
            | c -> sb.Append c |> ignore

        sb.ToString()

// ─── Destination policy at the link / image seam ────────────────────────────

/// The `href` / `src` a markdown destination emits under `policy`, plus the
/// refusal markers to splice in as trailing attributes.
///
/// Three verdict groups, and the middle one is a deliberate decision rather
/// than an oversight:
///
///   * ALLOWED — the normalised URL, no marker. Identical to what
///     `Sanitize.sanitizeUrlOrBlank` returned before this seam existed, so a
///     permissive render is byte-for-byte what it always was.
///   * UNSAFE (the SCHEME FLOOR refused) — the bare `about:blank`, no marker.
///     The floor's answer is a different fact from a policy refusal: it says
///     "this URL is not safe to render at all", it has said it in that exact
///     spelling in every conformant host since Phase 292, and it is pinned by
///     the shared sanitization corpus. Re-spelling it here would churn that
///     corpus inside a change about EGRESS — mixing two decisions into one set
///     of bytes, which is where a genuine divergence hides. The floor is
///     unchanged; only the questions it never asked get the new shape.
///   * REFUSED BY POLICY — the Phase 1026 refusal: the inert
///     `about:blank#fuaran-egress-refused` plus a marker naming the class and,
///     where there is one, the host. Never the path or the query: the query
///     string of a refused exfiltration attempt is the payload itself.
let private markdownDestination
    (policy: Sanitize.EgressPolicy)
    (cls: Sanitize.EgressClass)
    (url: string)
    : string * (string * string) list =
    match Sanitize.checkDestination policy cls url with
    | Sanitize.EgressVerdict.Allowed safe -> safe, []
    | Sanitize.EgressVerdict.UnsafeUrl -> "about:blank", []
    | refused ->
        Sanitize.egressRefusalUrl,
        (match Sanitize.egressRefusalMarker refused with
         | Some kv -> [ kv ]
         | None -> [])

/// Render refusal markers as trailing HTML attributes. Emitted LAST on the
/// element so an adopting host's diff against the pre-1032 bytes is a pure
/// suffix — every attribute that was there is still where it was.
let private egressAttrs (markers: (string * string) list) : string =
    let sb = StringBuilder()

    for (k, v) in markers do
        sb.Append(' ').Append(k).Append("=\"").Append(escapeHtml v).Append('"')
        |> ignore

    sb.ToString()

// ─── Entity decoding (common subset; the rest is DEFERRED) ──────────────────

/// The common named-entity subset we decode to their characters before
/// re-escaping. GFM decodes the full HTML5 named-entity table (~2000 names);
/// that table is DEFERRED — names outside this set pass through literally
/// (and so render escaped, e.g. `&copyright;` → `&amp;copyright;`).
let private namedEntities =
    [ "amp", "&"
      "lt", "<"
      "gt", ">"
      "quot", "\""
      "apos", "'"
      "nbsp", " "
      "copy", "©"
      "reg", "®"
      "trade", "™"
      "hellip", "…"
      "mdash", "—"
      "ndash", "–"
      "lsquo", "‘"
      "rsquo", "’"
      "ldquo", "“"
      "rdquo", "”"
      "deg", "°"
      "plusmn", "±"
      "times", "×"
      "divide", "÷"
      "frac12", "½"
      "frac14", "¼"
      "frac34", "¾"
      "sup2", "²"
      "sup3", "³"
      "middot", "·"
      "bull", "•"
      "dagger", "†"
      "euro", "€"
      "pound", "£"
      "cent", "¢"
      "yen", "¥"
      "sect", "§"
      "para", "¶" ]
    |> Map.ofList

/// Check whether `c` can appear inside an entity reference body (`#`, hex/dec digits, ASCII letters).
let private isEntityChar (c: char) : bool =
    (c >= 'a' && c <= 'z')
    || (c >= 'A' && c <= 'Z')
    || (c >= '0' && c <= '9')
    || c = '#'

/// Try to decode an entity reference starting at `text[i]` (which is `&`).
/// Returns `Some (decodedChars, nextIndex)` or `None` (leave the `&` literal).
/// Scans strictly linearly: stops at the first non-entity char (`'&'`, space, etc.)
/// so malformed inputs never re-scan shared tails.
let private tryDecodeEntity (text: string) (i: int) : (string * int) option =
    let n = text.Length
    let mutable k = i + 1

    while k < n && isEntityChar text[k] do
        k <- k + 1

    if k >= n || text[k] <> ';' || k = i + 1 then
        None
    else
        let body = text.Substring(i + 1, k - i - 1)

        if body.StartsWith "#" then
            // Numeric: &#NN; (decimal) or &#xHH; / &#XHH; (hex).
            let isHex = body.Length > 1 && (body[1] = 'x' || body[1] = 'X')
            let digits = if isHex then body.Substring 2 else body.Substring 1

            if digits = "" then
                None
            else
                let mutable code = 0
                let mutable overflow = false
                let mutable ok = true

                for c in digits do
                    if isHex then
                        if c >= '0' && c <= '9' then
                            if not overflow then
                                code <- code * 16 + int c - int '0'

                                if code > 0x10FFFF then
                                    overflow <- true
                        elif c >= 'a' && c <= 'f' then
                            if not overflow then
                                code <- code * 16 + int c - int 'a' + 10

                                if code > 0x10FFFF then
                                    overflow <- true
                        elif c >= 'A' && c <= 'F' then
                            if not overflow then
                                code <- code * 16 + int c - int 'A' + 10

                                if code > 0x10FFFF then
                                    overflow <- true
                        else
                            ok <- false
                    else if c >= '0' && c <= '9' then
                        if not overflow then
                            code <- code * 10 + int c - int '0'

                            if code > 0x10FFFF then
                                overflow <- true
                    else
                        ok <- false

                if not ok then
                    None
                else
                    // CommonMark: invalid / null / overflowing code points map to U+FFFD.
                    let cp =
                        if overflow || code = 0 || code > 0x10FFFF then
                            0xFFFD
                        else
                            code

                    Some(fromCodePoint cp, k + 1)
        else
            match Map.tryFind body namedEntities with
            | Some s -> Some(s, k + 1)
            | None -> None

// ─── Inline AST ─────────────────────────────────────────────────────────────

/// Phase 2591 — one figure a text cites, its label already resolved to a string.
type Citation =
    { Name: string
      Reference: string
      Label: string option }

/// The span a cited figure draws. The label is visually hidden by the reference stylesheet,
/// so it reaches a screen reader without being printed in the sentence.
let private citedSpan (citation: Citation) (titleAttr: string) (inner: string) : string =
    let label =
        match citation.Label with
        | Some l when l <> "" -> "<span class=\"fuaran-cited-label\">" + escapeHtml l + " </span>"
        | _ -> ""

    "<span class=\"fuaran-cited\" data-fact=\""
    + escapeHtml citation.Reference
    + "\""
    + titleAttr
    + ">"
    + label
    + inner
    + "</span>"

type private Inline =
    | Text of string // literal text — escaped on render
    | Raw of string // verbatim HTML — already safe / escaped, emitted as-is
    | Emphasis of Inline list
    | Strong of Inline list
    | Strikethrough of Inline list
    | SoftBreak
    | HardBreak

let private isAsciiPunct (c: char) : bool =
    (c >= '!' && c <= '/')
    || (c >= ':' && c <= '@')
    || (c >= '[' && c <= '`')
    || (c >= '{' && c <= '~')

// Explicit whitespace/digit classes (NOT Char.IsWhiteSpace / Char.IsDigit) so
// F#, TS, and Python classify identically — the BCL/JS/Python Unicode sets
// differ at the edges (NEL, BOM, Unicode digits), which would be a parity
// hazard. This fixed set is the cross-host contract.
let private isUnicodeWhitespace (c: char) : bool =
    // space (32) + tab/LF/VT/FF/CR (9-13) — the cross-host whitespace set.
    let n = int c in
    c = ' ' || (n >= 9 && n <= 13)

let private isDigit (c: char) : bool = c >= '0' && c <= '9'

// ASCII-only case fold (NOT Char.ToLowerInvariant) so F#, TS, and Python case-fold
// reference labels identically — the BCL invariant-culture table and JS
// String.toLowerCase disagree at edge code points (Turkish-İ-class, certain
// Greek/Cyrillic), which would resolve a reference link on one host and not
// another → divergent HTML. ASCII A–Z → a–z is the cross-host contract (Phase 299).
let private asciiLower (c: char) : char =
    if c >= 'A' && c <= 'Z' then char (int c + 32) else c

// ─── Reference-link definitions ─────────────────────────────────────────────

/// Normalise a link label for matching: trim, collapse internal whitespace,
/// lowercase (case-insensitive, per CommonMark).
let private normLabel (s: string) : string =
    let sb = StringBuilder(s.Length)
    let mutable inWs = false

    for ch in s.Trim() do
        if isUnicodeWhitespace ch then
            inWs <- true
        else
            if inWs then
                sb.Append ' ' |> ignore

            inWs <- false
            sb.Append(asciiLower ch) |> ignore

    sb.ToString()

// ─── Inline tokenizer + delimiter stack ─────────────────────────────────────

type private Delim =
    { Char: char
      mutable Count: int
      CanOpen: bool
      CanClose: bool
      mutable Active: bool
      Seq: int }

type private Tok =
    | TNode of Inline
    | TDelim of Delim

/// Count consecutive backticks starting at `text[i]`.
let private countBackticks (text: string) (i: int) : int =
    let n = text.Length
    let mutable j = i

    while j < n && text[j] = '`' do
        j <- j + 1

    j - i

/// Lazy O(N) pre-computed indices over one inline string (`text`), built on demand
/// so short strings without special tokens allocate nothing and pathological strings
/// never re-scan unmatched tails quadratically.
type private InlineIndex(text: string) =
    let n = text.Length
    let mutable backtickIndexBuilt = false
    let runsByLen = System.Collections.Generic.Dictionary<int, ResizeArray<int>>()
    let bracketCursors = System.Collections.Generic.Dictionary<int, int>()
    let tokCursors = System.Collections.Generic.Dictionary<int, int>()

    let mutable bracketsBuilt = false
    let mutable closeBracket: int[] = Array.empty

    let mutable parensBuilt = false
    let mutable nextWs: int[] = Array.empty
    let mutable closeParen: int[] = Array.empty
    let mutable nextUnmatchedClose: int[] = Array.empty

    let mutable noDoubleQuoteAfter = n
    let mutable noSingleQuoteAfter = n

    let wsTailCache =
        System.Collections.Generic.Dictionary<int, (string option * int) option>()

    let buildBackticks () =
        if not backtickIndexBuilt then
            backtickIndexBuilt <- true
            let mutable k = 0

            while k < n do
                if text[k] = '`' then
                    let mutable m = k

                    while m < n && text[m] = '`' do
                        m <- m + 1

                    let len = m - k

                    let bucket =
                        match runsByLen.TryGetValue len with
                        | true, b -> b
                        | false, _ ->
                            let b = ResizeArray<int>()
                            runsByLen[len] <- b
                            b

                    bucket.Add k
                    k <- m
                else
                    k <- k + 1

    /// Find the start of the first backtick run of exact length `openLen` at >= `minPos`,
    /// advancing the monotonic `cursors` table so total lookup across a monotonic pass is O(N).
    let findClosingBacktickRun
        (cursors: System.Collections.Generic.Dictionary<int, int>)
        (openLen: int)
        (minPos: int)
        : int =
        buildBackticks ()

        match runsByLen.TryGetValue openLen with
        | false, _ -> -1
        | true, runs ->
            let mutable ptr =
                match cursors.TryGetValue openLen with
                | true, c -> c
                | false, _ -> 0

            while ptr < runs.Count && runs[ptr] < minPos do
                ptr <- ptr + 1

            cursors[openLen] <- ptr
            if ptr < runs.Count then runs[ptr] else -1

    let buildBrackets () =
        if not bracketsBuilt then
            bracketsBuilt <- true
            closeBracket <- Array.create n -1
            let stack = ResizeArray<int>()
            let mutable k = 0

            while k < n do
                let c = text[k]

                if c = '\\' && k + 1 < n then
                    k <- k + 2
                elif c = '`' then
                    let openLen = countBackticks text k
                    let afterOpen = k + openLen
                    let closeStart = findClosingBacktickRun bracketCursors openLen afterOpen

                    if closeStart >= 0 then
                        k <- closeStart + openLen
                    else
                        k <- afterOpen
                elif c = '[' then
                    stack.Add k
                    k <- k + 1
                elif c = ']' then
                    if stack.Count > 0 then
                        let topIdx = stack.Count - 1
                        let openPos = stack[topIdx]
                        stack.RemoveAt topIdx
                        closeBracket[openPos] <- k

                    k <- k + 1
                else
                    k <- k + 1

    let buildParens () =
        if not parensBuilt then
            parensBuilt <- true
            nextWs <- Array.create (n + 1) n
            closeParen <- Array.create n -1
            nextUnmatchedClose <- Array.create n -1

            let mutable curWs = n

            for k in n - 1 .. -1 .. 0 do
                let c = text[k]

                if c = ' ' || c = '\t' || c = '\n' then
                    curWs <- k

                nextWs[k] <- curWs

            let stack = ResizeArray<int>()
            let unmatched = ResizeArray<int>()
            let mutable p = 0

            while p < n do
                let c = text[p]

                if c = ' ' || c = '\t' || c = '\n' then
                    p <- p + 1
                else
                    let segStart = p
                    let segEnd = nextWs[p]
                    stack.Clear()
                    unmatched.Clear()

                    while p < segEnd do
                        let ch = text[p]

                        if ch = '\\' && p + 1 < segEnd && isAsciiPunct text[p + 1] then
                            p <- p + 2
                        elif ch = '(' then
                            stack.Add p
                            p <- p + 1
                        elif ch = ')' then
                            if stack.Count > 0 then
                                let topIdx = stack.Count - 1
                                let openP = stack[topIdx]
                                stack.RemoveAt topIdx
                                closeParen[openP] <- p
                            else
                                unmatched.Add p

                            p <- p + 1
                        else
                            p <- p + 1

                    let mutable uPtr = 0

                    for pos in segStart .. segEnd - 1 do
                        while uPtr < unmatched.Count && unmatched[uPtr] < pos do
                            uPtr <- uPtr + 1

                        if uPtr < unmatched.Count then
                            nextUnmatchedClose[pos] <- unmatched[uPtr]

    let findQuoteClose (q: char) (fromPos: int) : int =
        let watermark = if q = '"' then noDoubleQuoteAfter else noSingleQuoteAfter

        if fromPos >= watermark then
            -1
        else
            let found = text.IndexOf(q, fromPos)

            if found < 0 then
                if q = '"' then
                    if fromPos < noDoubleQuoteAfter then
                        noDoubleQuoteAfter <- fromPos
                else if fromPos < noSingleQuoteAfter then
                    noSingleQuoteAfter <- fromPos

            found

    /// Cached check of trailing optional whitespace + optional title + `')'` at a whitespace offset `ws`.
    let checkWsTail (ws: int) : (string option * int) option =
        match wsTailCache.TryGetValue ws with
        | true, cached -> cached
        | false, _ ->
            let mutable j = ws

            while j < n && (text[j] = ' ' || text[j] = '\t' || text[j] = '\n') do
                j <- j + 1

            let mutable title = None

            if j < n && (text[j] = '"' || text[j] = '\'') then
                let q = text[j]
                let tClose = findQuoteClose q (j + 1)

                if tClose >= 0 then
                    title <- Some(text.Substring(j + 1, tClose - j - 1))
                    j <- tClose + 1

                    while j < n && (text[j] = ' ' || text[j] = '\t' || text[j] = '\n') do
                        j <- j + 1

            let res = if j < n && text[j] = ')' then Some(title, j + 1) else None

            wsTailCache[ws] <- res
            res

    member _.MatchBracket(openPos: int) : int =
        buildBrackets ()

        if openPos >= 0 && openPos < n then
            closeBracket[openPos]
        else
            -1

    member _.ScanCodeSpan(i: int) : Result<Inline * int, int> =
        let openLen = countBackticks text i
        let afterOpen = i + openLen
        let closeStart = findClosingBacktickRun tokCursors openLen afterOpen

        if closeStart < 0 then
            // Unmatched maximal backtick run: consume the entire run as literal text so
            // repeated backticks (e.g. ` * 5000) cannot trigger quadratic suffix retries.
            Error afterOpen
        else
            let raw = text.Substring(afterOpen, closeStart - afterOpen)
            // CommonMark code-span content normalisation: line endings → space,
            // and a single leading+trailing space is stripped iff the content is
            // not all spaces and has both.
            let collapsed = raw.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ')

            let trimmed =
                if
                    collapsed.Length >= 2
                    && collapsed[0] = ' '
                    && collapsed[collapsed.Length - 1] = ' '
                    && collapsed.Trim() <> ""
                then
                    collapsed.Substring(1, collapsed.Length - 2)
                else
                    collapsed

            Ok(Raw("<code>" + escapeHtml trimmed + "</code>"), closeStart + openLen)

    member _.ScanInlineDestination(openParenPos: int) : (string * string option * int) option =
        let start = openParenPos + 1
        let mutable i = start

        while i < n && (text[i] = ' ' || text[i] = '\n' || text[i] = '\t') do
            i <- i + 1

        if i < n && text[i] = '<' then
            // `<url>` destination: scan forward up to `>` (disallowing unescaped `<` and line endings).
            let mutable k = i + 1
            let mutable closeGt = -1
            let mutable aborted = false

            while k < n && closeGt < 0 && not aborted do
                let ch = text[k]

                if ch = '\\' && k + 1 < n then k <- k + 2
                elif ch = '>' then closeGt <- k
                elif ch = '<' || ch = '\n' || ch = '\r' then aborted <- true
                else k <- k + 1

            if closeGt < 0 then
                None
            else
                match checkWsTail (closeGt + 1) with
                | Some(title, after) -> Some(text.Substring(i + 1, closeGt - i - 1), title, after)
                | None -> None
        else
            buildParens ()
            let ws = nextWs[i]

            let closePos =
                if i = start then
                    closeParen[openParenPos]
                else
                    nextUnmatchedClose[i]

            if closePos >= 0 then
                // Balanced destination ending before any whitespace (no title possible).
                let sb = StringBuilder()
                let mutable k = i

                while k < closePos do
                    let c = text[k]

                    if c = '\\' && k + 1 < closePos && isAsciiPunct text[k + 1] then
                        sb.Append text[k + 1] |> ignore
                        k <- k + 2
                    else
                        sb.Append c |> ignore
                        k <- k + 1

                Some(sb.ToString(), None, closePos + 1)
            elif ws = n then
                None
            else
                match checkWsTail ws with
                | None -> None
                | Some(title, after) ->
                    let sb = StringBuilder()
                    let mutable k = i

                    while k < ws do
                        let c = text[k]

                        if c = '\\' && k + 1 < ws && isAsciiPunct text[k + 1] then
                            sb.Append text[k + 1] |> ignore
                            k <- k + 2
                        else
                            sb.Append c |> ignore
                            k <- k + 1

                    Some(sb.ToString(), title, after)

/// Is `c` a URL-ish scheme char?
let private isSchemeChar (c: char) : bool =
    (c >= 'a' && c <= 'z')
    || (c >= 'A' && c <= 'Z')
    || (c >= '0' && c <= '9')
    || c = '+'
    || c = '.'
    || c = '-'

/// Try an autolink `<scheme:...>` or `<email>` at `text[i]` (`<`).
/// Scans strictly linearly: stops at `<` or whitespace so failing `<` scans never overlap.
let private scanAutolink (policy: Sanitize.EgressPolicy) (text: string) (i: int) : (Inline * int) option =
    let n = text.Length
    let mutable k = i + 1
    let mutable close = -1
    let mutable aborted = false

    while k < n && close < 0 && not aborted do
        let ch = text[k]

        if ch = '>' then
            close <- k
        elif ch = '<' || ch = ' ' || ch = '\t' || ch = '\n' || ch = '\r' then
            aborted <- true
        else
            k <- k + 1

    if close < 0 || close = i + 1 then
        None
    else
        let body = text.Substring(i + 1, close - i - 1)
        // URI autolink: scheme:rest where scheme is 2..32 chars.
        let colon = body.IndexOf ':'

        let looksUri =
            colon >= 2
            && colon <= 32
            && (let mutable ok = true

                for idx in 0 .. colon - 1 do
                    if not (isSchemeChar body[idx]) then
                        ok <- false

                ok && (let c0 = body[0] in (c0 >= 'a' && c0 <= 'z') || (c0 >= 'A' && c0 <= 'Z')))

        let looksEmail =
            not looksUri
            && body.Contains "@"
            && not (body.Contains ":")
            && body.IndexOf '@' > 0

        if looksUri then
            let safe, markers = markdownDestination policy Sanitize.EgressClass.Hyperlink body

            Some(
                Raw(
                    "<a href=\""
                    + escapeHtml safe
                    + "\""
                    + egressAttrs markers
                    + ">"
                    + escapeHtml body
                    + "</a>"
                ),
                close + 1
            )
        elif looksEmail then
            // An email autolink has no URL of its own — the `mailto:` is
            // the renderer's, so the policy is asked about the destination
            // the renderer is about to emit. On acceptance the ORIGINAL
            // bytes are emitted rather than the normalised form, so a
            // permissive render is unchanged to the byte.
            match Sanitize.checkDestination policy Sanitize.EgressClass.Hyperlink ("mailto:" + body) with
            | Sanitize.EgressVerdict.Allowed _ ->
                Some(Raw("<a href=\"mailto:" + escapeHtml body + "\">" + escapeHtml body + "</a>"), close + 1)
            | refused ->
                let markers =
                    match Sanitize.egressRefusalMarker refused with
                    | Some kv -> [ kv ]
                    | None -> []

                Some(
                    Raw(
                        "<a href=\""
                        + escapeHtml Sanitize.egressRefusalUrl
                        + "\""
                        + egressAttrs markers
                        + ">"
                        + escapeHtml body
                        + "</a>"
                    ),
                    close + 1
                )
        else
            None

// Forward reference: parseInlines is recursive (link text is parsed as inlines,
// bounded at `WireLimits.MaxMarkdownDepth`).
let mutable private parseInlinesRef
    : (int -> Sanitize.EgressPolicy -> Citation list -> Map<string, string * string option> -> string -> Inline list) =
    fun _ _ _ _ _ -> []

/// Iteratively render an `Inline list` to HTML without growing the call stack.
let private renderInlinesImpl (nodes: Inline list) : string =
    let sb = StringBuilder()
    let frames = ResizeArray<Inline list * string>()
    let mutable cur = nodes
    let mutable running = true

    while running do
        match cur with
        | [] ->
            if frames.Count = 0 then
                running <- false
            else
                let top = frames.Count - 1
                let nextSiblings, closeTag = frames[top]
                frames.RemoveAt top
                sb.Append closeTag |> ignore
                cur <- nextSiblings
        | head :: tail ->
            match head with
            | Text t ->
                sb.Append(escapeHtml t) |> ignore
                cur <- tail
            | Raw h ->
                sb.Append h |> ignore
                cur <- tail
            | SoftBreak ->
                sb.Append "\n" |> ignore
                cur <- tail
            | HardBreak ->
                sb.Append "<br />\n" |> ignore
                cur <- tail
            | Emphasis inner ->
                sb.Append "<em>" |> ignore
                frames.Add(tail, "</em>")
                cur <- inner
            | Strong inner ->
                sb.Append "<strong>" |> ignore
                frames.Add(tail, "</strong>")
                cur <- inner
            | Strikethrough inner ->
                sb.Append "<del>" |> ignore
                frames.Add(tail, "</del>")
                cur <- inner

    sb.ToString()

/// Iteratively flatten inlines to plain text (for image alt attributes).
let private plainText (nodes: Inline list) : string =
    let sb = StringBuilder()
    let stack = ResizeArray<Inline list>()
    let mutable cur = nodes
    let mutable running = true

    while running do
        match cur with
        | [] ->
            if stack.Count = 0 then
                running <- false
            else
                let top = stack.Count - 1
                cur <- stack[top]
                stack.RemoveAt top
        | head :: tail ->
            match head with
            | Text t ->
                sb.Append t |> ignore
                cur <- tail
            | Raw _ -> cur <- tail // code spans / nested anchors contribute no alt text here
            | Emphasis inner
            | Strong inner
            | Strikethrough inner ->
                stack.Add tail
                cur <- inner
            | SoftBreak
            | HardBreak ->
                sb.Append " " |> ignore
                cur <- tail

    sb.ToString()

let private startsWithAt (text: string) (i: int) (prefix: string) : bool =
    if i + prefix.Length > text.Length then
        false
    else
        let mutable ok = true
        let mutable k = 0

        while ok && k < prefix.Length do
            if text[i + k] <> prefix[k] then
                ok <- false

            k <- k + 1

        ok

/// Detect a GFM bare-URL autolink (`http://`, `https://`, `www.`) at a word
/// boundary starting at `i`. Returns `Some (Inline, nextIndex)` or None.
let private scanBareAutolink (policy: Sanitize.EgressPolicy) (text: string) (i: int) : (Inline * int) option =
    let n = text.Length

    let hasPrefix =
        startsWithAt text i "https://"
        || startsWithAt text i "http://"
        || startsWithAt text i "www."

    if not hasPrefix then
        None
    else
        // Consume until whitespace or a `<`.
        let mutable j = i

        while j < n && not (isUnicodeWhitespace text[j]) && text[j] <> '<' do
            j <- j + 1

        // Trim trailing punctuation that is unlikely to be part of the URL.
        let isTrailingPunct c =
            c = '.'
            || c = ','
            || c = ';'
            || c = ':'
            || c = '!'
            || c = '?'
            || c = ')'
            || c = '"'
            || c = '\''

        while j > i && isTrailingPunct text[j - 1] do
            j <- j - 1

        if j <= i + 4 then
            None
        else
            let raw = text.Substring(i, j - i)
            let href = if raw.StartsWith "www." then "http://" + raw else raw
            let safe, markers = markdownDestination policy Sanitize.EgressClass.Hyperlink href

            Some(
                Raw(
                    "<a href=\""
                    + escapeHtml safe
                    + "\""
                    + egressAttrs markers
                    + ">"
                    + escapeHtml raw
                    + "</a>"
                ),
                j
            )

/// Tokenize an inline string into a token list, resolving code spans,
/// autolinks, links, images, escapes, entities, and breaks; delimiter runs
/// of `* _ ~` become `TDelim` for the emphasis pass.
let private tokenize
    (depth: int)
    (policy: Sanitize.EgressPolicy)
    (citations: Citation list)
    (refs: Map<string, string * string option>)
    (text: string)
    : ResizeArray<Tok> =
    let toks = ResizeArray<Tok>()
    let n = text.Length
    let idx = InlineIndex text
    let hasRefs = not (Map.isEmpty refs)
    let mutable i = 0
    let mutable delimSeq = 1
    // Accumulate literal text; flush as a Text node when we hit a special char.
    let pending = StringBuilder()

    let flush () =
        if pending.Length > 0 then
            toks.Add(TNode(Text(pending.ToString())))
            pending.Clear() |> ignore

    let prevChar () = if i = 0 then ' ' else text[i - 1]

    while i < n do
        let c = text[i]

        match c with
        | '\\' when i + 1 < n && text[i + 1] = '\n' ->
            // Backslash at line end → hard break.
            flush ()
            toks.Add(TNode HardBreak)
            i <- i + 2
        | '\\' when i + 1 < n && isAsciiPunct text[i + 1] ->
            pending.Append text[i + 1] |> ignore
            i <- i + 2
        | '`' ->
            match idx.ScanCodeSpan i with
            | Ok(node, nxt) ->
                flush ()
                toks.Add(TNode node)
                i <- nxt
            | Error nxt ->
                pending.Append(repeatChar '`' (nxt - i)) |> ignore
                i <- nxt
        | '&' ->
            match tryDecodeEntity text i with
            | Some(s, nxt) ->
                pending.Append s |> ignore
                i <- nxt
            | None ->
                pending.Append c |> ignore
                i <- i + 1
        | '<' when depth < Fuaran.UI.WireLimits.MaxMarkdownDepth ->
            match scanAutolink policy text i with
            | Some(node, nxt) ->
                flush ()
                toks.Add(TNode node)
                i <- nxt
            | None ->
                // Raw inline HTML is OUT — escape the `<` and move on.
                pending.Append c |> ignore
                i <- i + 1
        | '!' when depth < Fuaran.UI.WireLimits.MaxMarkdownDepth && i + 1 < n && text[i + 1] = '[' ->
            // Image.
            let close = idx.MatchBracket(i + 1)

            match close with
            | -1 ->
                pending.Append c |> ignore
                i <- i + 1
            | _ ->
                if close + 1 < n && text[close + 1] = '(' then
                    match idx.ScanInlineDestination(close + 1) with
                    | Some(url, titleOpt, after) ->
                        flush ()
                        let labelText = text.Substring(i + 2, close - (i + 2))
                        let alt = plainText (parseInlinesRef (depth + 1) policy citations refs labelText)
                        let safe, markers = markdownDestination policy Sanitize.EgressClass.Media url

                        let titleAttr =
                            match titleOpt with
                            | Some t -> " title=\"" + escapeHtml t + "\""
                            | None -> ""

                        toks.Add(
                            TNode(
                                Raw(
                                    "<img src=\""
                                    + escapeHtml safe
                                    + "\" alt=\""
                                    + escapeHtml alt
                                    + "\""
                                    + titleAttr
                                    + egressAttrs markers
                                    + " />"
                                )
                            )
                        )

                        i <- after
                    | None ->
                        pending.Append c |> ignore
                        i <- i + 1
                elif hasRefs then
                    // Reference image: ![alt][ref] or ![ref].
                    let r2 =
                        if close + 1 < n && text[close + 1] = '[' then
                            idx.MatchBracket(close + 1)
                        else
                            -1

                    let refLen = if r2 > 0 then r2 - (close + 2) else close - (i + 2)
                    let labelLen = close - (i + 2)

                    if refLen > 1000 && labelLen > 1000 then
                        pending.Append c |> ignore
                        i <- i + 1
                    else
                        let labelText = text.Substring(i + 2, labelLen)

                        let refLabel, consumedTo =
                            if r2 > 0 then
                                let inner = text.Substring(close + 2, r2 - (close + 2))
                                (if inner.Trim() = "" then labelText else inner), r2 + 1
                            else
                                labelText, close + 1

                        match Map.tryFind (normLabel refLabel) refs with
                        | Some(url, titleOpt) ->
                            flush ()
                            let alt = plainText (parseInlinesRef (depth + 1) policy citations refs labelText)
                            let safe, markers = markdownDestination policy Sanitize.EgressClass.Media url

                            let titleAttr =
                                match titleOpt with
                                | Some t -> " title=\"" + escapeHtml t + "\""
                                | None -> ""

                            toks.Add(
                                TNode(
                                    Raw(
                                        "<img src=\""
                                        + escapeHtml safe
                                        + "\" alt=\""
                                        + escapeHtml alt
                                        + "\""
                                        + titleAttr
                                        + egressAttrs markers
                                        + " />"
                                    )
                                )
                            )

                            i <- consumedTo
                        | None ->
                            pending.Append c |> ignore
                            i <- i + 1
                else
                    pending.Append c |> ignore
                    i <- i + 1
        | '[' when depth < Fuaran.UI.WireLimits.MaxMarkdownDepth ->
            let close = idx.MatchBracket i

            match close with
            | -1 ->
                pending.Append c |> ignore
                i <- i + 1
            | _ ->
                let makeLink labelText url titleOpt =
                    flush ()

                    let inner =
                        renderInlinesImpl (parseInlinesRef (depth + 1) policy citations refs labelText)

                    let titleAttr =
                        match titleOpt with
                        | Some t -> " title=\"" + escapeHtml t + "\""
                        | None -> ""

                    match citations |> List.tryFind (fun c -> "cite:" + c.Name = url) with
                    | Some citation -> toks.Add(TNode(Raw(citedSpan citation titleAttr inner)))
                    | None ->
                        let safe, markers = markdownDestination policy Sanitize.EgressClass.Hyperlink url

                        toks.Add(
                            TNode(
                                Raw(
                                    "<a href=\""
                                    + escapeHtml safe
                                    + "\""
                                    + titleAttr
                                    + egressAttrs markers
                                    + ">"
                                    + inner
                                    + "</a>"
                                )
                            )
                        )

                if close + 1 < n && text[close + 1] = '(' then
                    match idx.ScanInlineDestination(close + 1) with
                    | Some(url, titleOpt, after) ->
                        let labelText = text.Substring(i + 1, close - (i + 1))
                        makeLink labelText url titleOpt
                        i <- after
                    | None ->
                        pending.Append c |> ignore
                        i <- i + 1
                elif hasRefs then
                    // Reference link: [text][ref], [text][], or [ref].
                    let r2 =
                        if close + 1 < n && text[close + 1] = '[' then
                            idx.MatchBracket(close + 1)
                        else
                            -1

                    let refLen = if r2 > 0 then r2 - (close + 2) else close - (i + 1)
                    let labelLen = close - (i + 1)

                    if refLen > 1000 && labelLen > 1000 then
                        pending.Append c |> ignore
                        i <- i + 1
                    else
                        let labelText = text.Substring(i + 1, labelLen)

                        let refLabel, consumedTo =
                            if r2 > 0 then
                                let inner = text.Substring(close + 2, r2 - (close + 2))
                                (if inner.Trim() = "" then labelText else inner), r2 + 1
                            else
                                labelText, close + 1

                        match Map.tryFind (normLabel refLabel) refs with
                        | Some(url, titleOpt) ->
                            makeLink labelText url titleOpt
                            i <- consumedTo
                        | None ->
                            pending.Append c |> ignore
                            i <- i + 1
                else
                    pending.Append c |> ignore
                    i <- i + 1
        | '*'
        | '_'
        | '~' ->
            // Build a delimiter run.
            let mutable j = i

            while j < n && text[j] = c do
                j <- j + 1

            let runLen = j - i
            let before = prevChar ()
            let after = if j < n then text[j] else ' '
            let beforeWs = isUnicodeWhitespace before
            let afterWs = isUnicodeWhitespace after
            let beforePunct = isAsciiPunct before
            let afterPunct = isAsciiPunct after
            let leftFlank = not afterWs && (not afterPunct || beforeWs || beforePunct)
            let rightFlank = not beforeWs && (not beforePunct || afterWs || afterPunct)

            let canOpen, canClose =
                if c = '_' then
                    (leftFlank && (not rightFlank || beforePunct)), (rightFlank && (not leftFlank || afterPunct))
                else
                    leftFlank, rightFlank

            flush ()

            if c = '~' && runLen <> 2 then
                // Only `~~` participates in strikethrough; other runs literal.
                toks.Add(TNode(Text(repeatChar c runLen)))
            else
                toks.Add(
                    TDelim
                        { Char = c
                          Count = runLen
                          CanOpen = canOpen
                          CanClose = canClose
                          Active = true
                          Seq = delimSeq }
                )

                delimSeq <- delimSeq + 1

            i <- j
        | '\n' ->
            // Hard break if the line ended with ≥2 spaces; else soft break.
            // Either way the trailing spaces are stripped (CommonMark).
            let s = pending.ToString()
            let trimmedEnd = s.TrimEnd ' '
            let hard = s.Length - trimmedEnd.Length >= 2
            pending.Clear().Append trimmedEnd |> ignore
            flush ()
            toks.Add(TNode(if hard then HardBreak else SoftBreak))
            i <- i + 1
        | ('h' | 'w') when
            depth < Fuaran.UI.WireLimits.MaxMarkdownDepth
            && (let p = prevChar () in i = 0 || isUnicodeWhitespace p || p = '(' || p = '*' || p = '_' || p = '~')
            ->
            // GFM bare-URL autolink (http(s):// / www.) at a word boundary.
            match scanBareAutolink policy text i with
            | Some(node, nxt) ->
                flush ()
                toks.Add(TNode node)
                i <- nxt
            | None ->
                pending.Append c |> ignore
                i <- i + 1
        | _ ->
            pending.Append c |> ignore
            i <- i + 1

    flush ()
    toks

type private EmphNode =
    { mutable Inline: Inline option
      mutable Delim: Delim option
      mutable Prev: int
      mutable Next: int
      mutable DPrev: int
      mutable DNext: int }

/// Run the CommonMark emphasis algorithm in O(N) using doubly-linked nodes and
/// `openersBottom` floors, collapsing matched runs into Emphasis, Strong, or
/// Strikethrough nodes. Unmatched delimiters degrade to literal text.
let private processEmphasis (toks: ResizeArray<Tok>) : Inline list =
    if toks.Count = 0 then
        []
    else
        let nodes = ResizeArray<EmphNode>(toks.Count + 4)
        let mutable headNode = -1
        let mutable tailNode = -1
        let mutable delimHead = -1
        let mutable delimTail = -1

        for tok in toks do
            let idx = nodes.Count

            let node =
                match tok with
                | TNode nd ->
                    { Inline = Some nd
                      Delim = None
                      Prev = tailNode
                      Next = -1
                      DPrev = -1
                      DNext = -1 }
                | TDelim d ->
                    { Inline = None
                      Delim = Some d
                      Prev = tailNode
                      Next = -1
                      DPrev = delimTail
                      DNext = -1 }

            nodes.Add node

            if tailNode >= 0 then
                nodes[tailNode].Next <- idx
            else
                headNode <- idx

            tailNode <- idx

            if node.Delim.IsSome then
                if delimTail >= 0 then
                    nodes[delimTail].DNext <- idx
                else
                    delimHead <- idx

                delimTail <- idx

        let unlinkDelim (idx: int) =
            let dp = nodes[idx].DPrev
            let dn = nodes[idx].DNext

            if dp >= 0 then nodes[dp].DNext <- dn else delimHead <- dn

            if dn >= 0 then nodes[dn].DPrev <- dp else delimTail <- dp

            nodes[idx].DPrev <- -1
            nodes[idx].DNext <- -1

        // 13 buckets: 6 for '*' (CanOpen * (Count % 3)), 6 for '_', 1 for '~'.
        let openersBottom = Array.create 13 0
        let mutable curCloser = delimHead

        while curCloser >= 0 do
            match nodes[curCloser].Delim with
            | Some closer when closer.CanClose && closer.Active && closer.Count > 0 ->
                let charIdx =
                    if closer.Char = '*' then 0
                    elif closer.Char = '_' then 1
                    else 2

                let bucket =
                    if charIdx = 2 then
                        12
                    else
                        charIdx * 6 + (if closer.CanOpen then 3 else 0) + (closer.Count % 3)

                let bottomSeq = openersBottom[bucket]
                let mutable cand = nodes[curCloser].DPrev
                let mutable found = -1

                while cand >= 0 && found < 0 do
                    let opener = nodes[cand].Delim.Value

                    if opener.Seq <= bottomSeq then
                        cand <- -1
                    elif opener.Char = closer.Char && opener.CanOpen && opener.Active && opener.Count > 0 then
                        let sumOk =
                            if (opener.CanClose || closer.CanOpen) && closer.Char <> '~' then
                                not ((opener.Count + closer.Count) % 3 = 0)
                                || (opener.Count % 3 = 0 && closer.Count % 3 = 0)
                            else
                                true

                        if sumOk then found <- cand else cand <- nodes[cand].DPrev
                    else
                        cand <- nodes[cand].DPrev

                if found < 0 then
                    let nextCloser = nodes[curCloser].DNext
                    let dp = nodes[curCloser].DPrev

                    if dp >= 0 then
                        let prevSeq = nodes[dp].Delim.Value.Seq

                        if prevSeq > openersBottom[bucket] then
                            openersBottom[bucket] <- prevSeq

                    if not closer.CanOpen then
                        closer.Active <- false
                        nodes[curCloser].Inline <- Some(Text(repeatChar closer.Char closer.Count))
                        nodes[curCloser].Delim <- None
                        unlinkDelim curCloser

                    curCloser <- nextCloser
                else
                    let opener = nodes[found].Delim.Value

                    let useCount =
                        if closer.Char = '~' then 2
                        elif opener.Count >= 2 && closer.Count >= 2 then 2
                        else 1

                    let inner = ResizeArray<Inline>()
                    let mutable k = nodes[found].Next

                    while k >= 0 && k <> curCloser do
                        match nodes[k].Inline with
                        | Some nd -> inner.Add nd
                        | None ->
                            match nodes[k].Delim with
                            | Some d when d.Count > 0 -> inner.Add(Text(repeatChar d.Char d.Count))
                            | _ -> ()

                        k <- nodes[k].Next

                    let wrapped =
                        if closer.Char = '~' then Strikethrough(List.ofSeq inner)
                        elif useCount = 2 then Strong(List.ofSeq inner)
                        else Emphasis(List.ofSeq inner)

                    opener.Count <- opener.Count - useCount
                    closer.Count <- closer.Count - useCount

                    // Unlink [found .. curCloser] from the active delimiter chain in O(1).
                    let prevDelim = nodes[found].DPrev
                    let nextDelim = nodes[curCloser].DNext

                    if prevDelim >= 0 then
                        nodes[prevDelim].DNext <- nextDelim
                    else
                        delimHead <- nextDelim

                    if nextDelim >= 0 then
                        nodes[nextDelim].DPrev <- prevDelim
                    else
                        delimTail <- prevDelim

                    // Splice [(opener remainder?); wrapped; (closer remainder?)] between leftAnchor and rightAnchor.
                    let leftAnchor = nodes[found].Prev
                    let rightAnchor = nodes[curCloser].Next
                    let mutable segHead = -1
                    let mutable segTail = -1

                    let appendSeg (nd: Inline) =
                        let nIdx = nodes.Count

                        nodes.Add
                            { Inline = Some nd
                              Delim = None
                              Prev = segTail
                              Next = -1
                              DPrev = -1
                              DNext = -1 }

                        if segTail >= 0 then
                            nodes[segTail].Next <- nIdx
                        else
                            segHead <- nIdx

                        segTail <- nIdx

                    if opener.Count > 0 then
                        appendSeg (Text(repeatChar opener.Char opener.Count))

                    appendSeg wrapped

                    if closer.Count > 0 then
                        closer.Active <- true
                        appendSeg (Text(repeatChar closer.Char closer.Count))

                    nodes[segHead].Prev <- leftAnchor

                    if leftAnchor >= 0 then
                        nodes[leftAnchor].Next <- segHead
                    else
                        headNode <- segHead

                    nodes[segTail].Next <- rightAnchor

                    if rightAnchor >= 0 then
                        nodes[rightAnchor].Prev <- segTail
                    else
                        tailNode <- segTail

                    curCloser <- nextDelim
            | _ -> curCloser <- nodes[curCloser].DNext

        let out = ResizeArray<Inline>()
        let mutable cur = headNode

        while cur >= 0 do
            match nodes[cur].Inline with
            | Some nd -> out.Add nd
            | None ->
                match nodes[cur].Delim with
                | Some d when d.Count > 0 -> out.Add(Text(repeatChar d.Char d.Count))
                | _ -> ()

            cur <- nodes[cur].Next

        List.ofSeq out

/// Public inline parser: string → Inline list. Used recursively for link text,
/// capped at `WireLimits.MaxMarkdownDepth`.
let private parseInlines
    (depth: int)
    (policy: Sanitize.EgressPolicy)
    (citations: Citation list)
    (refs: Map<string, string * string option>)
    (text: string)
    : Inline list =
    text |> tokenize depth policy citations refs |> processEmphasis

// Wire the forward reference now that parseInlines exists.
parseInlinesRef <- parseInlines

let private renderInline
    (policy: Sanitize.EgressPolicy)
    (citations: Citation list)
    (refs: Map<string, string * string option>)
    (text: string)
    : string =
    parseInlines 0 policy citations refs text |> renderInlinesImpl

// ─── Block parsing ──────────────────────────────────────────────────────────

type private Align =
    | None_
    | Left
    | Center
    | Right

type private Block =
    | Heading of level: int * text: string
    | Paragraph of text: string
    | ThematicBreak
    | FencedCode of lang: string * content: string
    | IndentedCode of content: string
    | BlockQuote of Block list
    | BulletList of tight: bool * items: ListItem list
    | OrderedList of start: int * tight: bool * items: ListItem list
    | Table of headers: string list * aligns: Align list * rows: string list list

and private ListItem =
    { Task: bool option // None = not a task item; Some checked
      Blocks: Block list }

/// Count leading spaces (tabs expand to 4).
let private leadingIndent (s: string) : int =
    let mutable n = 0
    let mutable i = 0
    let mutable go = true

    while go && i < s.Length do
        if s[i] = ' ' then
            n <- n + 1
            i <- i + 1
        elif s[i] = '\t' then
            n <- n + (4 - (n % 4))
            i <- i + 1
        else
            go <- false

    n

let private isBlank (s: string) : bool = s.Trim() = ""

/// Is this line a thematic break? (≥3 of `-`, `*`, or `_`, optionally spaced.)
let private isThematicBreak (line: string) : bool =
    let t = line.Trim().Replace(" ", "").Replace("\t", "")

    t.Length >= 3
    && (t |> Seq.forall (fun c -> c = '-')
        || t |> Seq.forall (fun c -> c = '*')
        || t |> Seq.forall (fun c -> c = '_'))

/// Try to parse an ATX heading. Returns Some (level, text).
let private tryAtxHeading (line: string) : (int * string) option =
    let t = line.TrimStart([| ' ' |])

    if leadingIndent line >= 4 then
        None
    else
        let mutable lvl = 0

        while lvl < t.Length && lvl < 7 && t[lvl] = '#' do
            lvl <- lvl + 1

        if lvl = 0 || lvl > 6 then
            None
        elif lvl < t.Length && t[lvl] <> ' ' && t[lvl] <> '\t' then
            None
        else
            // Strip optional closing run of #.
            let body = t.Substring(lvl).Trim()
            let stripped = body.TrimEnd('#').TrimEnd([| ' '; '\t' |])

            let final =
                if body <> "" && body |> Seq.forall (fun c -> c = '#') then
                    ""
                else
                    stripped

            Some(lvl, final)

/// A GFM table delimiter row: cells of `:?-+:?` separated by `|`.
let private parseAlignRow (line: string) : Align list option =
    let trimmed = line.Trim()

    if not (trimmed.Contains "-") then
        None
    else
        let body = trimmed.Trim('|')
        let cells = body.Split('|') |> Array.map (fun s -> s.Trim())

        if cells.Length = 0 then
            None
        else
            let mutable ok = true
            let aligns = ResizeArray<Align>()

            for cell in cells do
                let core = cell

                if core = "" then
                    ok <- false
                else
                    let left = core.StartsWith ":"
                    let right = core.EndsWith ":"
                    let dashes = core.Trim(':')

                    if dashes = "" || not (dashes |> Seq.forall (fun c -> c = '-')) then
                        ok <- false
                    else
                        aligns.Add(
                            match left, right with
                            | true, true -> Center
                            | true, false -> Left
                            | false, true -> Right
                            | false, false -> None_
                        )

            if ok then Some(List.ofSeq aligns) else None

/// Split a table row into cells on unescaped `|`, honouring `\|`.
let private splitTableRow (line: string) : string list =
    let t = line.Trim()
    let body = if t.StartsWith "|" then t.Substring 1 else t

    let body2 =
        if body.EndsWith "|" && not (body.EndsWith "\\|") then
            body.Substring(0, body.Length - 1)
        else
            body

    let cells = ResizeArray<string>()
    let sb = StringBuilder()
    let mutable i = 0

    while i < body2.Length do
        let c = body2[i]

        if c = '\\' && i + 1 < body2.Length && body2[i + 1] = '|' then
            sb.Append '|' |> ignore
            i <- i + 2
        elif c = '|' then
            cells.Add(sb.ToString().Trim())
            sb.Clear() |> ignore
            i <- i + 1
        else
            sb.Append c |> ignore
            i <- i + 1

    cells.Add(sb.ToString().Trim())
    List.ofSeq cells

/// Extract reference-link definitions from the line array, returning the map
/// and the residual lines (definitions removed). A definition is
/// `[label]: destination "optional title"` possibly spanning the title onto
/// the next line — we handle the single-line common case.
let private extractRefDefs (lines: string[]) : Map<string, string * string option> * string[] =
    let refs = System.Collections.Generic.Dictionary<string, string * string option>()
    let kept = ResizeArray<string>()

    for line in lines do
        let t = line.Trim()
        let mutable handled = false

        if t.StartsWith "[" && leadingIndent line < 4 then
            let close = t.IndexOf ']'

            if close > 1 && close + 1 < t.Length && t[close + 1] = ':' then
                let label = t.Substring(1, close - 1)
                let rest = t.Substring(close + 2).Trim()

                if rest <> "" && not (label.Contains "]") then
                    // destination = first token; optional title in quotes after.
                    let spaceIdx = rest.IndexOfAny([| ' '; '\t' |])

                    let url, titlePart =
                        if spaceIdx < 0 then
                            rest, ""
                        else
                            rest.Substring(0, spaceIdx), rest.Substring(spaceIdx).Trim()

                    let urlClean =
                        if url.StartsWith "<" && url.EndsWith ">" then
                            url.Substring(1, url.Length - 2)
                        else
                            url

                    let title =
                        if titlePart.Length >= 2 && (titlePart[0] = '"' || titlePart[0] = '\'') then
                            let q = titlePart[0]
                            let tc = titlePart.IndexOf(q, 1)

                            if tc > 0 then
                                Some(titlePart.Substring(1, tc - 1))
                            else
                                None
                        else
                            None

                    refs[normLabel label] <- (urlClean, title)
                    handled <- true

        if not handled then
            kept.Add line

    let map = refs |> Seq.map (fun kv -> kv.Key, kv.Value) |> Map.ofSeq
    map, kept.ToArray()

/// Parse a sequence of lines into blocks. Container nesting (`>` / lists)
/// is capped at `WireLimits.MaxMarkdownDepth`.
let rec private parseBlocks (depth: int) (lines: string[]) : Block list =
    let blocks = ResizeArray<Block>()
    let n = lines.Length
    let mutable i = 0

    while i < n do
        let line = lines[i]

        if isBlank line then
            i <- i + 1
        elif isThematicBreak line && (tryAtxHeading line).IsNone then
            blocks.Add ThematicBreak
            i <- i + 1
        else
            match tryAtxHeading line with
            | Some(lvl, txt) ->
                blocks.Add(Heading(lvl, txt))
                i <- i + 1
            | None ->
                let indent = leadingIndent line
                let trimmedStart = line.TrimStart([| ' '; '\t' |])

                // Fenced code block.
                if trimmedStart.StartsWith "```" || trimmedStart.StartsWith "~~~" then
                    let fence = if trimmedStart.StartsWith "```" then "```" else "~~~"
                    let info = trimmedStart.Substring(3).Trim()
                    let lang = if info = "" then "" else info.Split([| ' '; '\t' |])[0]
                    let content = ResizeArray<string>()
                    let mutable j = i + 1
                    let mutable closed = false

                    while j < n && not closed do
                        let l = lines[j]

                        if l.TrimStart([| ' '; '\t' |]).StartsWith fence && l.Trim().TrimEnd(fence[0]) = "" then
                            closed <- true
                            j <- j + 1
                        else
                            // Strip up to `indent` leading spaces from content.
                            content.Add(l)
                            j <- j + 1

                    blocks.Add(FencedCode(lang, String.concat "\n" (List.ofSeq content)))
                    i <- j

                // Indented code block (≥4 spaces).
                elif indent >= 4 then
                    let content = ResizeArray<string>()
                    let mutable j = i

                    while j < n && (leadingIndent lines[j] >= 4 || isBlank lines[j]) do
                        let l = lines[j]
                        content.Add(if isBlank l then "" else l.Substring(min 4 (l.Length)))
                        j <- j + 1

                    // Trim trailing blank lines.
                    while content.Count > 0 && content[content.Count - 1] = "" do
                        content.RemoveAt(content.Count - 1)

                    blocks.Add(IndentedCode(String.concat "\n" (List.ofSeq content)))
                    i <- j

                // Blockquote (stops recursing at MaxMarkdownDepth; excess `>` stay literal).
                elif depth < Fuaran.UI.WireLimits.MaxMarkdownDepth && trimmedStart.StartsWith ">" then
                    let inner = ResizeArray<string>()
                    let mutable j = i

                    while j < n && lines[j].TrimStart([| ' '; '\t' |]).StartsWith ">" do
                        let l = lines[j].TrimStart([| ' '; '\t' |]).Substring 1
                        inner.Add(if l.StartsWith " " then l.Substring 1 else l)
                        j <- j + 1

                    blocks.Add(BlockQuote(parseBlocks (depth + 1) (inner.ToArray())))
                    i <- j

                // GFM table: current line has `|` and the NEXT line is an
                // alignment row with matching column count.
                elif
                    line.Contains "|"
                    && i + 1 < n
                    && (parseAlignRow lines[i + 1]).IsSome
                    && (let a = (parseAlignRow lines[i + 1]).Value
                        a.Length = (splitTableRow line).Length)
                then
                    let headers = splitTableRow line
                    let aligns = (parseAlignRow lines[i + 1]).Value
                    let rows = ResizeArray<string list>()
                    let mutable j = i + 2

                    while j < n && not (isBlank lines[j]) && lines[j].Contains "|" do
                        rows.Add(splitTableRow lines[j])
                        j <- j + 1

                    blocks.Add(Table(headers, aligns, List.ofSeq rows))
                    i <- j

                // List (ordered or unordered), capped at MaxMarkdownDepth.
                elif depth < Fuaran.UI.WireLimits.MaxMarkdownDepth && isListMarker trimmedStart then
                    let listBlock, next = parseList depth lines i
                    blocks.Add listBlock
                    i <- next

                // Setext heading: a paragraph line followed by `===` / `---`.
                else
                    let para = ResizeArray<string>()
                    let mutable j = i
                    let mutable stop = false
                    let mutable setext = 0

                    while j < n && not stop do
                        let l = lines[j]

                        if isBlank l then
                            stop <- true
                        elif
                            j > i
                            && leadingIndent l < 4
                            && (let tt = l.Trim() in

                                tt <> ""
                                && (tt |> Seq.forall (fun c -> c = '=') || tt |> Seq.forall (fun c -> c = '-')))
                        then
                            setext <- (if l.Trim()[0] = '=' then 1 else 2)
                            stop <- true
                            j <- j + 1
                        elif
                            j > i
                            && (isThematicBreak l
                                || (tryAtxHeading l).IsSome
                                || (depth < Fuaran.UI.WireLimits.MaxMarkdownDepth
                                    && (l.TrimStart([| ' ' |]).StartsWith ">"
                                        || isListMarker (l.TrimStart([| ' '; '\t' |])))))
                        then
                            // Interrupting construct ends the paragraph.
                            stop <- true
                        else
                            // Keep trailing spaces (significant for hard breaks);
                            // strip only leading indentation.
                            para.Add(l.TrimStart([| ' '; '\t' |]))
                            j <- j + 1

                    let text = (String.concat "\n" (List.ofSeq para)).TrimEnd([| ' '; '\t'; '\n' |])

                    if setext > 0 && text <> "" then
                        blocks.Add(Heading(setext, text))
                    elif text <> "" then
                        blocks.Add(Paragraph text)

                    i <- j

    List.ofSeq blocks

and private isListMarker (s: string) : bool =
    if s = "" then
        false
    elif
        (s[0] = '-' || s[0] = '*' || s[0] = '+')
        && s.Length >= 2
        && (s[1] = ' ' || s[1] = '\t')
    then
        true
    else
        // ordered: digits then '.' or ')' then space
        let mutable k = 0

        while k < s.Length && k < 9 && isDigit s[k] do
            k <- k + 1

        k > 0
        && k + 1 < s.Length
        && (s[k] = '.' || s[k] = ')')
        && (s[k + 1] = ' ' || s[k + 1] = '\t')

and private parseList (depth: int) (lines: string[]) (start: int) : Block * int =
    let n = lines.Length
    // Determine ordered vs bullet from the first marker.
    let first = lines[start].TrimStart([| ' '; '\t' |])
    let ordered = isDigit first[0]

    let startNum =
        if ordered then
            let mutable k = 0

            while k < first.Length && isDigit first[k] do
                k <- k + 1

            match Int32.TryParse(first.Substring(0, k)) with
            | true, v -> v
            | _ -> 1
        else
            1

    let items = ResizeArray<ListItem>()
    let mutable i = start
    let mutable tight = true
    let mutable sawBlankBetween = false

    let markerWidth (s: string) : int =
        // returns the content offset after the marker + its trailing space
        if not ordered then
            2
        else
            let mutable k = 0

            while k < s.Length && isDigit s[k] do
                k <- k + 1

            k + 2 // digits + delimiter + one space

    let mutable go = true

    while go && i < n do
        let raw = lines[i]
        let trimmed = raw.TrimStart([| ' '; '\t' |])
        let baseIndent = leadingIndent raw

        if isBlank raw then
            // Blank line: could be between items (loose) or end of list.
            // Look ahead: if the next non-blank continues the list, mark loose.
            sawBlankBetween <- true
            i <- i + 1
        elif isListMarker trimmed && (ordered = isDigit trimmed[0]) && baseIndent < 4 then
            if sawBlankBetween && items.Count > 0 then
                tight <- false

            sawBlankBetween <- false
            // Gather this item's lines: the marker line + subsequent lines
            // indented past the marker, until the next sibling marker or a
            // blank-then-dedent.
            let contentOffset = baseIndent + markerWidth trimmed
            let itemLines = ResizeArray<string>()
            // First line content after marker.
            let afterMarker =
                let mw = markerWidth trimmed
                if trimmed.Length > mw then trimmed.Substring mw else ""

            // Task-list check on the first content.
            let task, firstContent =
                if afterMarker.StartsWith "[ ]" then
                    Some false, afterMarker.Substring(3).TrimStart([| ' ' |])
                elif afterMarker.StartsWith "[x]" || afterMarker.StartsWith "[X]" then
                    Some true, afterMarker.Substring(3).TrimStart([| ' ' |])
                else
                    Option.None, afterMarker

            itemLines.Add firstContent
            i <- i + 1
            let mutable inItem = true

            while inItem && i < n do
                let l = lines[i]

                if isBlank l then
                    // tentatively part of item; decide when we see next content
                    itemLines.Add ""
                    i <- i + 1
                elif leadingIndent l >= contentOffset then
                    itemLines.Add(l.Substring(min contentOffset l.Length))
                    i <- i + 1
                elif isListMarker (l.TrimStart([| ' '; '\t' |])) && leadingIndent l < 4 then
                    inItem <- false
                elif leadingIndent l > 0 && not (isListMarker (l.TrimStart([| ' '; '\t' |]))) then
                    // lazy continuation
                    itemLines.Add(l.Trim())
                    i <- i + 1
                else
                    inItem <- false

            // Trim trailing blanks within the item.
            while itemLines.Count > 0 && itemLines[itemLines.Count - 1] = "" do
                itemLines.RemoveAt(itemLines.Count - 1)
                sawBlankBetween <- true

            // A blank line *inside* an item also makes the list loose.
            if itemLines |> Seq.exists (fun l -> l = "") then
                tight <- false

            let itemBlocks = parseBlocks (depth + 1) (itemLines.ToArray())
            items.Add { Task = task; Blocks = itemBlocks }
        else
            go <- false

    let block =
        if ordered then
            OrderedList(startNum, tight, List.ofSeq items)
        else
            BulletList(tight, List.ofSeq items)

    block, i

// ─── Block rendering ────────────────────────────────────────────────────────

let private alignAttr (a: Align) : string =
    match a with
    | None_ -> ""
    | Left -> " align=\"left\""
    | Center -> " align=\"center\""
    | Right -> " align=\"right\""

let rec private renderBlocks
    (policy: Sanitize.EgressPolicy)
    (citations: Citation list)
    (refs: Map<string, string * string option>)
    (blocks: Block list)
    : string =
    let sb = StringBuilder()

    for b in blocks do
        sb.Append(renderBlock policy citations refs b) |> ignore

    sb.ToString()

and private renderBlock
    (policy: Sanitize.EgressPolicy)
    (citations: Citation list)
    (refs: Map<string, string * string option>)
    (b: Block)
    : string =
    match b with
    | ThematicBreak -> "<hr />\n"
    | Heading(lvl, txt) ->
        "<h"
        + string lvl
        + ">"
        + renderInline policy citations refs txt
        + "</h"
        + string lvl
        + ">\n"
    | Paragraph txt -> "<p>" + renderInline policy citations refs txt + "</p>\n"
    | FencedCode(lang, content) ->
        let cls =
            if lang = "" then
                ""
            else
                " class=\"language-" + escapeHtml lang + "\""

        "<pre><code" + cls + ">" + escapeHtml content + "\n</code></pre>\n"
    | IndentedCode content -> "<pre><code>" + escapeHtml content + "\n</code></pre>\n"
    | BlockQuote inner -> "<blockquote>\n" + renderBlocks policy citations refs inner + "</blockquote>\n"
    | Table(headers, aligns, rows) ->
        let sb = StringBuilder()
        sb.Append "<table class=\"fuaran-table\"><thead><tr>" |> ignore

        headers
        |> List.iteri (fun idx h ->
            let a = if idx < aligns.Length then aligns[idx] else None_

            sb
                .Append("<th class=\"fuaran-table-header\"")
                .Append(alignAttr a)
                .Append(">")
                .Append(renderInline policy citations refs h)
                .Append("</th>")
            |> ignore)

        sb.Append "</tr></thead><tbody>" |> ignore

        for row in rows do
            sb.Append "<tr class=\"fuaran-table-row\">" |> ignore

            for idx in 0 .. headers.Length - 1 do
                let cell = if idx < row.Length then row[idx] else ""
                let a = if idx < aligns.Length then aligns[idx] else None_

                sb
                    .Append("<td class=\"fuaran-table-cell\"")
                    .Append(alignAttr a)
                    .Append(">")
                    .Append(renderInline policy citations refs cell)
                    .Append("</td>")
                |> ignore

            sb.Append "</tr>" |> ignore

        sb.Append "</tbody></table>\n" |> ignore
        sb.ToString()
    | BulletList(tight, items) -> "<ul>\n" + renderItems policy citations refs tight items + "</ul>\n"
    | OrderedList(startNum, tight, items) ->
        let startAttr =
            if startNum = 1 then
                ""
            else
                " start=\"" + string startNum + "\""

        "<ol"
        + startAttr
        + ">\n"
        + renderItems policy citations refs tight items
        + "</ol>\n"

and private renderItems
    (policy: Sanitize.EgressPolicy)
    (citations: Citation list)
    (refs: Map<string, string * string option>)
    (tight: bool)
    (items: ListItem list)
    : string =
    let sb = StringBuilder()

    for item in items do
        let checkbox =
            match item.Task with
            | Option.None -> ""
            | Some false -> "<input class=\"fuaran-task-checkbox\" disabled=\"\" type=\"checkbox\" /> "
            | Some true -> "<input class=\"fuaran-task-checkbox\" checked=\"\" disabled=\"\" type=\"checkbox\" /> "

        let liClass =
            if item.Task.IsSome then
                " class=\"fuaran-task-item\""
            else
                ""

        if tight then
            // Tight: render block contents inline (paragraphs unwrapped).
            let inner =
                item.Blocks
                |> List.map (fun blk ->
                    match blk with
                    | Paragraph txt -> renderInline policy citations refs txt
                    | other -> "\n" + renderBlock policy citations refs other)
                |> String.concat ""

            sb.Append("<li" + liClass + ">" + checkbox + inner + "</li>\n") |> ignore
        else
            sb.Append(
                "<li"
                + liClass
                + ">\n"
                + checkbox
                + renderBlocks policy citations refs item.Blocks
                + "</li>\n"
            )
            |> ignore

    sb.ToString()

// ─── Streaming-tail stabilisation (WIRE_FORMAT §14.2, Phase 3349) ────────────

type private StreamEmphEntry =
    { Char: char
      mutable Count: int
      OrigCount: int
      CanClose: bool
      mutable Pos: int }

type private StreamBracketEntry =
    { IsImage: bool
      OpenPos: int
      LabelStart: int }

let private streamLineIndent (s: string) (lineStart: int) (contentEnd: int) : int * int =
    let mutable indent = 0
    let mutable k = lineStart

    while k < contentEnd && (s[k] = ' ' || s[k] = '\t') do
        indent <- indent + (if s[k] = '\t' then 4 else 1)
        k <- k + 1

    indent, k

let private streamTrimEndWs (s: string) (start: int) (endIdx: int) : int =
    let mutable k = endIdx

    while k > start && (s[k - 1] = ' ' || s[k - 1] = '\t') do
        k <- k - 1

    k

let private streamTryFenceOpener (s: string) (firstNonWs: int) (trimmedEnd: int) : (char * int) option =
    if firstNonWs >= trimmedEnd then
        None
    else
        let c = s[firstNonWs]

        if c <> '`' && c <> '~' then
            None
        else
            let mutable j = firstNonWs

            while j < trimmedEnd && s[j] = c do
                j <- j + 1

            let runLen = j - firstNonWs

            if runLen < 3 then
                None
            elif c = '`' then
                let mutable hasTick = false
                let mutable k = j

                while k < trimmedEnd && not hasTick do
                    if s[k] = '`' then
                        hasTick <- true

                    k <- k + 1

                if hasTick then None else Some(c, runLen)
            else
                Some(c, runLen)

let private streamIsFenceCloser
    (s: string)
    (firstNonWs: int)
    (trimmedEnd: int)
    (fenceChar: char)
    (fenceLen: int)
    : bool =
    let count = trimmedEnd - firstNonWs

    if count < fenceLen then
        false
    else
        let mutable ok = true
        let mutable k = firstNonWs

        while k < trimmedEnd && ok do
            if s[k] <> fenceChar then
                ok <- false

            k <- k + 1

        ok

let private streamIsPartialFenceCloser
    (s: string)
    (firstNonWs: int)
    (trimmedEnd: int)
    (fenceChar: char)
    (fenceLen: int)
    : bool =
    let count = trimmedEnd - firstNonWs

    if count < 1 || count >= fenceLen then
        false
    else
        let mutable ok = true
        let mutable k = firstNonWs

        while k < trimmedEnd && ok do
            if s[k] <> fenceChar then
                ok <- false

            k <- k + 1

        ok

let private streamIsCompleteAtxHeading (s: string) (firstNonWs: int) (trimmedEnd: int) : bool =
    let mutable j = firstNonWs

    while j < trimmedEnd && s[j] = '#' do
        j <- j + 1

    let lvl = j - firstNonWs
    lvl >= 1 && lvl <= 6 && (j = trimmedEnd || s[j] = ' ' || s[j] = '\t')

let private streamIsCompleteThematicBreak (s: string) (firstNonWs: int) (trimmedEnd: int) : bool =
    if firstNonWs >= trimmedEnd then
        false
    else
        let c = s[firstNonWs]

        if c <> '-' && c <> '*' && c <> '_' then
            false
        else
            let mutable count = 0
            let mutable ok = true
            let mutable k = firstNonWs

            while k < trimmedEnd && ok do
                let ch = s[k]

                if ch = c then
                    count <- count + 1
                elif ch <> ' ' && ch <> '\t' then
                    ok <- false

                k <- k + 1

            ok && count >= 3

let private streamIsAmbiguousTrailingBlockOpener (s: string) (firstNonWs: int) (trimmedEnd: int) : bool =
    let tLen = trimmedEnd - firstNonWs

    if tLen <= 0 then
        false
    else
        let first = s[firstNonWs]

        // 1. Lone ATX heading opener: 1..6 '#' only.
        if first = '#' then
            if tLen > 6 then
                false
            else
                let mutable allHash = true
                let mutable k = firstNonWs

                while k < trimmedEnd && allHash do
                    if s[k] <> '#' then
                        allHash <- false

                    k <- k + 1

                allHash
        // 2. Lone unordered list / thematic / bold / blockquote marker.
        elif tLen = 1 && (first = '-' || first = '*' || first = '+' || first = '>') then
            true
        elif
            tLen = 2
            && ((first = '-' && s[firstNonWs + 1] = '-')
                || (first = '*' && s[firstNonWs + 1] = '*'))
        then
            true
        // 3. Lone ordered list opener: 1..9 ASCII digits followed by '.' or ')'.
        elif isDigit first then
            let last = s[trimmedEnd - 1]

            if tLen >= 2 && tLen <= 10 && (last = '.' || last = ')') then
                let mutable allDigits = true
                let mutable k = firstNonWs

                while k < trimmedEnd - 1 && allDigits do
                    if not (isDigit s[k]) then
                        allDigits <- false

                    k <- k + 1

                allDigits
            else
                false
        // 4. Partial fence opener: 1..2 backticks/tildes, or 3+ fence opener before newline.
        elif first = '`' || first = '~' then
            if tLen = 1 || (tLen = 2 && s[firstNonWs + 1] = first) then
                true
            else
                (streamTryFenceOpener s firstNonWs trimmedEnd).IsSome
        else
            false

let private stabiliseInlineTail (tail: string) : string =
    let n = tail.Length
    let mutable openCodeTicks = 0
    let mutable codeSpanStart = 0
    let mutable codeSpanContentStart = 0
    let emphStack = ResizeArray<StreamEmphEntry>()
    let bracketStack = ResizeArray<StreamBracketEntry>()
    let mutable unclosedLink: (bool * int * int * int) option = None
    let mutable trailingBareOpenerStart = -1
    let mutable trailingLoneBackslash = false
    let mutable i = 0

    while i < n do
        let c = tail[i]

        if openCodeTicks > 0 then
            if c = '`' then
                let mutable j = i

                while j < n && tail[j] = '`' do
                    j <- j + 1

                let runLen = j - i
                i <- j

                if runLen = openCodeTicks then
                    openCodeTicks <- 0
            else
                i <- i + 1
        elif c = '\\' then
            if i + 1 < n && isAsciiPunct tail[i + 1] then
                i <- i + 2
            elif i + 1 = n then
                trailingLoneBackslash <- true
                i <- i + 1
            else
                i <- i + 1
        elif c = '`' then
            let mutable j = i

            while j < n && tail[j] = '`' do
                j <- j + 1

            openCodeTicks <- j - i
            codeSpanStart <- i
            codeSpanContentStart <- j
            i <- j
        elif c = '!' && i + 1 < n && tail[i + 1] = '[' then
            bracketStack.Add
                { IsImage = true
                  OpenPos = i
                  LabelStart = i + 2 }

            i <- i + 2
        elif c = '[' then
            bracketStack.Add
                { IsImage = false
                  OpenPos = i
                  LabelStart = i + 1 }

            i <- i + 1
        elif c = ']' then
            if bracketStack.Count > 0 then
                let b = bracketStack[bracketStack.Count - 1]
                bracketStack.RemoveAt(bracketStack.Count - 1)

                if i + 1 < n && tail[i + 1] = '(' then
                    let mutable j = i + 2
                    let mutable parenDepth = 1

                    while j < n && parenDepth > 0 do
                        let dc = tail[j]

                        if dc = '\\' && j + 1 < n && isAsciiPunct tail[j + 1] then
                            j <- j + 2
                        elif dc = '(' then
                            parenDepth <- parenDepth + 1
                            j <- j + 1
                        elif dc = ')' then
                            parenDepth <- parenDepth - 1
                            j <- j + 1
                        else
                            j <- j + 1

                    if parenDepth = 0 then
                        while emphStack.Count > 0 && emphStack[emphStack.Count - 1].Pos >= b.OpenPos do
                            emphStack.RemoveAt(emphStack.Count - 1)

                        i <- j
                    else
                        unclosedLink <- Some(b.IsImage, b.OpenPos, b.LabelStart, i)
                        i <- n
                else
                    i <- i + 1
            else
                i <- i + 1
        elif c = '*' || c = '_' || c = '~' then
            let runStart = i
            let mutable j = i

            while j < n && tail[j] = c do
                j <- j + 1

            let runEnd = j
            let origRunLen = runEnd - runStart
            let before = if runStart > 0 then tail[runStart - 1] else ' '
            let after = if runEnd < n then tail[runEnd] else ' '
            let beforeWs = isUnicodeWhitespace before
            let afterWs = isUnicodeWhitespace after
            let beforePunct = isAsciiPunct before
            let afterPunct = isAsciiPunct after
            let leftFlank = not afterWs && (not afterPunct || beforeWs || beforePunct)
            let rightFlank = not beforeWs && (not beforePunct || afterWs || afterPunct)

            let canOpen, canClose =
                if c = '_' then
                    (leftFlank && (not rightFlank || beforePunct)), (rightFlank && (not leftFlank || afterPunct))
                else
                    leftFlank, rightFlank

            if c = '~' then
                if origRunLen = 2 then
                    let mutable matched = false

                    if canClose then
                        let mutable k = emphStack.Count - 1

                        while k >= 0 && not matched do
                            if emphStack[k].Char = '~' then
                                while emphStack.Count > k do
                                    emphStack.RemoveAt(emphStack.Count - 1)

                                matched <- true
                            else
                                k <- k - 1

                    if not matched then
                        if canOpen then
                            emphStack.Add
                                { Char = '~'
                                  Count = 2
                                  OrigCount = 2
                                  CanClose = canClose
                                  Pos = runStart }
                        elif runEnd = n && (beforeWs || beforePunct) then
                            trailingBareOpenerStart <- runStart
                elif origRunLen = 1 && runEnd = n then
                    if rightFlank then
                        let mutable k = emphStack.Count - 1
                        let mutable found = false

                        while k >= 0 && not found do
                            if emphStack[k].Char = '~' then
                                while emphStack.Count > k + 1 do
                                    emphStack.RemoveAt(emphStack.Count - 1)

                                emphStack[k].Count <- 1
                                found <- true
                            else
                                k <- k - 1
                    elif beforeWs || beforePunct then
                        trailingBareOpenerStart <- runStart
            else
                let mutable rem = origRunLen

                if canClose then
                    let mutable searching = true

                    while rem > 0 && searching do
                        let mutable k = emphStack.Count - 1
                        let mutable found = -1

                        while k >= 0 && found < 0 do
                            let opener = emphStack[k]

                            if opener.Char = c then
                                let sumOk =
                                    if opener.CanClose || canOpen then
                                        not ((opener.OrigCount + origRunLen) % 3 = 0)
                                        || (opener.OrigCount % 3 = 0 && origRunLen % 3 = 0)
                                    else
                                        true

                                if sumOk then found <- k else k <- k - 1
                            else
                                k <- k - 1

                        if found >= 0 then
                            while emphStack.Count > found + 1 do
                                emphStack.RemoveAt(emphStack.Count - 1)

                            let opener = emphStack[found]
                            let useCount = min rem opener.Count
                            opener.Count <- opener.Count - useCount
                            rem <- rem - useCount

                            if opener.Count = 0 then
                                emphStack.RemoveAt(found)
                        else
                            searching <- false

                if rem > 0 then
                    if canOpen then
                        emphStack.Add
                            { Char = c
                              Count = rem
                              OrigCount = origRunLen
                              CanClose = canClose
                              Pos = runStart }
                    elif runEnd = n && not canClose && (beforeWs || beforePunct) && rem <= 3 then
                        trailingBareOpenerStart <- runStart

            i <- runEnd
        else
            i <- i + 1

    let mutable baseTail =
        match unclosedLink with
        | Some(true, openPos, _, _) ->
            while emphStack.Count > 0 && emphStack[emphStack.Count - 1].Pos >= openPos do
                emphStack.RemoveAt(emphStack.Count - 1)

            tail.Substring(0, openPos)
        | Some(false, openPos, labelStart, closeBracketPos) ->
            for idx = 0 to emphStack.Count - 1 do
                if emphStack[idx].Pos > openPos then
                    emphStack[idx].Pos <- emphStack[idx].Pos - 1

            tail.Substring(0, openPos)
            + tail.Substring(labelStart, closeBracketPos - labelStart)
        | None -> tail

    let mutable closedCodeSpan = false

    if openCodeTicks > 0 then
        if codeSpanContentStart = baseTail.Length then
            baseTail <- baseTail.Substring(0, codeSpanStart)
        else
            let pad =
                if baseTail.Length > 0 && baseTail[baseTail.Length - 1] = '`' then
                    " "
                else
                    ""

            baseTail <- baseTail + pad + repeatChar '`' openCodeTicks
            closedCodeSpan <- true
    elif trailingBareOpenerStart >= 0 then
        baseTail <- baseTail.Substring(0, trailingBareOpenerStart)

    if emphStack.Count = 0 then
        baseTail
    elif closedCodeSpan then
        let sb = StringBuilder(baseTail.Length + 16)
        sb.Append(baseTail) |> ignore

        for k = emphStack.Count - 1 downto 0 do
            let e = emphStack[k]
            sb.Append(repeatChar e.Char e.Count) |> ignore

        sb.ToString()
    else
        let mutable wsStart = baseTail.Length

        while wsStart > 0 && isUnicodeWhitespace baseTail[wsStart - 1] do
            wsStart <- wsStart - 1

        let mutable cutEnd = wsStart
        let mutable keepWs = true

        if trailingLoneBackslash && cutEnd = baseTail.Length && cutEnd > 0 then
            cutEnd <- cutEnd - 1
            keepWs <- false

        while emphStack.Count > 0
              && emphStack[emphStack.Count - 1].Pos + emphStack[emphStack.Count - 1].OrigCount
                 >= cutEnd do
            let popped = emphStack[emphStack.Count - 1]
            emphStack.RemoveAt(emphStack.Count - 1)
            cutEnd <- popped.Pos
            keepWs <- false

            while cutEnd > 0 && isUnicodeWhitespace baseTail[cutEnd - 1] do
                cutEnd <- cutEnd - 1

        if emphStack.Count = 0 then
            if keepWs then
                baseTail.Substring(0, cutEnd) + baseTail.Substring(wsStart)
            else
                baseTail.Substring(0, cutEnd)
        else
            let sb = StringBuilder(baseTail.Length + 16)
            sb.Append(baseTail, 0, cutEnd) |> ignore

            for k = emphStack.Count - 1 downto 0 do
                let e = emphStack[k]
                sb.Append(repeatChar e.Char e.Count) |> ignore

            if keepWs && wsStart < baseTail.Length then
                sb.Append(baseTail, wsStart, baseTail.Length - wsStart) |> ignore

            sb.ToString()

/// Pure, regex-free, linear single-pass streaming-tail normaliser
/// (WIRE_FORMAT §14.2, Phase 3349).
///
/// When `streamOpen = false`, returns `markdown` verbatim (settled identity
/// law). When `streamOpen = true`, leaves all preceding closed blocks untouched,
/// holds back ambiguous trailing block openers on the final incomplete line, and
/// synthesises temporary closing delimiters on the active trailing block so
/// mid-stream renders avoid raw delimiter flicker and layout jumps while keeping
/// the wire `TextSource`, op-stream hashes, and settled HTML invariant.
let stabiliseStreamingTail (markdown: string) (streamOpen: bool) : string =
    if not streamOpen then
        markdown
    elif isNull markdown || markdown.Length = 0 then
        ""
    else
        let len = markdown.Length
        let mutable pos = 0
        let mutable activeBlockStart = 0
        let mutable inFence = false
        let mutable fenceChar = ' '
        let mutable fenceLen = 0
        let mutable lastLineStart = 0
        let mutable lastLineHasNewline = true
        let mutable lastLineIndent = 0
        let mutable lastLineFirstNonWs = 0
        let mutable lastLineTrimmedEnd = 0
        let mutable lastLineClosedFence = false

        while pos < len do
            let lineStart = pos
            let mutable lineEnd = pos

            while lineEnd < len && markdown[lineEnd] <> '\n' do
                lineEnd <- lineEnd + 1

            let hasNewline = lineEnd < len

            let contentEnd =
                if lineEnd > lineStart && markdown[lineEnd - 1] = '\r' then
                    lineEnd - 1
                else
                    lineEnd

            let indent, firstNonWs = streamLineIndent markdown lineStart contentEnd
            let trimmedEnd = streamTrimEndWs markdown firstNonWs contentEnd

            lastLineStart <- lineStart
            lastLineHasNewline <- hasNewline
            lastLineIndent <- indent
            lastLineFirstNonWs <- firstNonWs
            lastLineTrimmedEnd <- trimmedEnd
            lastLineClosedFence <- false

            if inFence then
                if
                    indent < 4
                    && streamIsFenceCloser markdown firstNonWs trimmedEnd fenceChar fenceLen
                then
                    inFence <- false
                    lastLineClosedFence <- true
                    activeBlockStart <- if hasNewline then lineEnd + 1 else len
            elif firstNonWs = trimmedEnd then
                if hasNewline then
                    activeBlockStart <- lineEnd + 1
            elif indent < 4 then
                match streamTryFenceOpener markdown firstNonWs trimmedEnd with
                | Some(fc, fl) ->
                    if hasNewline then
                        inFence <- true
                        fenceChar <- fc
                        fenceLen <- fl
                        activeBlockStart <- lineStart
                | None ->
                    if
                        hasNewline
                        && (streamIsCompleteAtxHeading markdown firstNonWs trimmedEnd
                            || streamIsCompleteThematicBreak markdown firstNonWs trimmedEnd)
                    then
                        activeBlockStart <- lineEnd + 1

            pos <- if hasNewline then lineEnd + 1 else len

        if inFence then
            let closingFence = repeatChar fenceChar fenceLen

            if
                not lastLineHasNewline
                && lastLineIndent < 4
                && streamIsPartialFenceCloser markdown lastLineFirstNonWs lastLineTrimmedEnd fenceChar fenceLen
            then
                markdown.Substring(0, lastLineStart) + closingFence
            elif markdown[len - 1] = '\n' then
                markdown + closingFence
            else
                markdown + "\n" + closingFence
        else
            let holdBackLastLine =
                not lastLineHasNewline
                && not lastLineClosedFence
                && lastLineIndent < 4
                && streamIsAmbiguousTrailingBlockOpener markdown lastLineFirstNonWs lastLineTrimmedEnd

            if holdBackLastLine && lastLineStart = 0 then
                ""
            else
                let effectiveEnd =
                    if holdBackLastLine then
                        let breakPos = lastLineStart - 1

                        if breakPos > 0 && markdown[breakPos - 1] = '\r' then
                            breakPos - 1
                        else
                            breakPos
                    else
                        len

                let effective =
                    if effectiveEnd = len then
                        markdown
                    else
                        markdown.Substring(0, effectiveEnd)

                if activeBlockStart >= effective.Length then
                    effective
                else
                    let tail = effective.Substring(activeBlockStart)
                    let mutable firstNl = 0

                    while firstNl < tail.Length && tail[firstNl] <> '\n' do
                        firstNl <- firstNl + 1

                    let firstContentEnd =
                        if firstNl > 0 && tail[firstNl - 1] = '\r' then
                            firstNl - 1
                        else
                            firstNl

                    let tailIndent, _ = streamLineIndent tail 0 firstContentEnd

                    if tailIndent >= 4 then
                        effective
                    else
                        let stabilised = stabiliseInlineTail tail

                        if activeBlockStart = 0 then
                            stabilised
                        else
                            effective.Substring(0, activeBlockStart) + stabilised

// ─── Public entry point ─────────────────────────────────────────────────────

/// Render a GFM markdown `source` string to deterministic HTML, consulting
/// `policy` for every link (`Hyperlink`) and image (`Media`) destination.
///
/// The output is the cross-host byte-parity contract — every Fuaran host
/// (F#/Fable, `Renderer.Server`, TS, Go, Rust, Python) reproduces it exactly,
/// under the same policy. Safe to feed to `dangerouslySetInnerHTML` / a
/// raw-HTML sink: escaped by construction, raw HTML never passes through, URLs
/// pass the scheme floor. The result still passes through
/// `Sanitize.sanitizeMarkdownHtml` as defence-in-depth (now a near-no-op).
///
/// **This is the entry point a host rendering a DECODED tree wants**, with
/// `Sanitize.denyNonLocalEgress` or its own declaration. The renderer tiers
/// call it with their context's `EgressPolicy`, so a decoded markdown body no
/// longer reaches an undeclared origin without any caller opt-in on the path.
let toHtmlCited (policy: Sanitize.EgressPolicy) (citations: Citation list) (source: string) : string =
    if isNull source || source = "" then
        ""
    else
        // Normalise line endings; split into lines.
        let normalized = source.Replace("\r\n", "\n").Replace('\r', '\n')
        // Convert trailing-≥2-space line ends to hard breaks by marking them:
        // the tokenizer turns `\n` into SoftBreak; we pre-insert a HardBreak
        // signal by replacing "  \n" runs. Simpler: handle per-line in blocks —
        // here we keep it line-based and let inline soft/hard breaks be decided
        // by trailing spaces preserved in paragraph text.
        let rawLines = normalized.Split('\n')
        let refs, lines = extractRefDefs rawLines
        let blocks = parseBlocks 0 lines
        let html = renderBlocks policy citations refs blocks
        Sanitize.sanitizeMarkdownHtml html

/// `toHtmlCited` for a text that declares no citation: every link is a link.
let toHtmlWithEgress (policy: Sanitize.EgressPolicy) (source: string) : string = toHtmlCited policy [] source

/// Render a GFM markdown `source` string to deterministic HTML under the
/// PERMISSIVE destination policy — every destination the scheme floor accepts
/// is emitted as authored.
///
/// This is the pure `string -> string` form the corpus has pinned since Phase
/// 292, and it is unchanged to the byte. It is the correct entry point for a
/// HAND-AUTHORED body, where the author is the trust boundary. For a DECODED
/// body it is not: reach `toHtmlWithEgress` with a policy. Naming the
/// permissive posture rather than defaulting to it is the same inversion
/// `Sanitize.permissiveEgress` and `Runtime.permissive` take — an unpolicied
/// render should be visible in the host's own source.
let toHtml (source: string) : string =
    toHtmlWithEgress Sanitize.permissiveEgress source
