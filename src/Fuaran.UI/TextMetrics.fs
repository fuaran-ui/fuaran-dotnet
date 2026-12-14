/// Deterministic text metrics — the one measure of a text's extent the language
/// tier owns. Moved here from `Fuaran.UI.Charts` (Phase 3195, D83) so the chart
/// lowering and the 3D projection measure a label with the same table, without a
/// second copy of it and without either package referencing the other.
[<RequireQualifiedAccess>]
module Fuaran.UI.TextMetrics

// ─── Deterministic text metrics (Phase 879) ──────────────────────────────────
//
// NORMATIVE CROSS-HOST SPEC (R2). Every conformant host reproduces this table
// and these functions EXACTLY, byte-for-byte; the `chart-lowering/*` goldens pin
// them through the margins, the legend pitch and the label rotations they
// decide. `docs/CHARTS-DRAWING-PRIMITIVE-DESIGN.md` §4d carries the same table
// as the language-neutral statement of it.
//
// THE APPROXIMATION IS THE SPEC. No host measures text: a headless Python or Go
// emitter has no font engine, a browser's measurement depends on which of the
// `FontFamily` stack's fonts actually resolved, and a lowering whose margins
// depended on either would stop being deterministic — the one property (R2) the
// whole corpus rests on. So the widths come from a FIXED table of per-character
// advance widths expressed as a fraction of the font size (em factors), chosen
// to approximate a typical sans-serif (the shipped `FontFamily`'s members all
// sit near Helvetica's metrics). A real font will differ by a few percent; that
// is accepted, and the padding constants absorb it.
//
//   1. FIVE WIDTH CLASSES, listed below. A character not named in a class takes
//      the DEFAULT — which is also what every non-ASCII character takes, so the
//      table is total over every string without enumerating Unicode.
//   2. A STRING'S WIDTH is `fontSize · Σ advanceEm(ch)`, summed LEFT TO RIGHT
//      (the order is part of the spec: float addition is not associative, and
//      two hosts summing differently could round to different pixels), then
//      `r2`-rounded exactly once at the end.
//   3. A LINE'S HEIGHT is `fontSize · ChartStyle.TextLineHeightFactor`.
//   4. TRUNCATION is deterministic: the longest character prefix whose width
//      plus the ellipsis's still fits, then `…`. When not even one character
//      fits, the result is the bare `…` (never the empty string — an empty
//      label is indistinguishable from a missing one).


/// Round half up to two decimals: the rounding rules 2 and 3 end with.
let private r2 (x: float) : float = floor (x * 100.0 + 0.5) / 100.0


/// `' . , : ; ! i j l I |` and the space — the stems and the punctuation.
[<Literal>]
let ThinEm = 0.28

/// `" ( ) * - / \ [ ] { } f r t` — narrow but not a bare stem.
[<Literal>]
let NarrowEm = 0.33

/// Digits, most lowercase, `J`, `L`, everything unlisted, and every
/// non-ASCII character.
[<Literal>]
let DefaultEm = 0.55

/// Uppercase (bar `I J L M W`) and lowercase `w`.
[<Literal>]
let WideEm = 0.70

/// `m M W % @` — the widest glyphs in a sans-serif.
[<Literal>]
let ExtraWideEm = 0.90

/// The truncation marker. One character, `DefaultEm` wide by the table's
/// own non-ASCII rule.
[<Literal>]
let Ellipsis = "…"

/// One character's advance width as a fraction of the font size. Total: an
/// unlisted character — punctuation, an accented letter, a CJK ideograph —
/// takes `DefaultEm`, so the table never has to enumerate Unicode.
let advanceEm (ch: char) : float =
    match ch with
    | ' '
    | '!'
    | '\''
    | ','
    | '.'
    | ':'
    | ';'
    | 'I'
    | 'i'
    | 'j'
    | 'l'
    | '|' -> ThinEm
    | '"'
    | '('
    | ')'
    | '*'
    | '-'
    | '/'
    | '\\'
    | '['
    | ']'
    | '{'
    | '}'
    | 'f'
    | 'r'
    | 't' -> NarrowEm
    | '%'
    | '@'
    | 'M'
    | 'W'
    | 'm' -> ExtraWideEm
    | 'J'
    | 'L' -> DefaultEm
    | c when c >= 'A' && c <= 'Z' -> WideEm
    | 'w' -> WideEm
    | _ -> DefaultEm

/// A string's advance width in em — summed LEFT TO RIGHT (rule 2).
let advanceEmOf (text: string) : float =
    let mutable acc = 0.0

    for ch in text do
        acc <- acc + advanceEm ch

    acc

/// The estimated rendered width of `text` at `fontSize`, in drawing-space
/// px. `r2`-rounded once, at the end (rule 2).
let width (fontSize: float) (text: string) : float = r2 (fontSize * advanceEmOf text)

/// The estimated line height at `fontSize` (rule 3).
let lineHeight (fontSize: float) (lineHeightFactor: float) : float = r2 (fontSize * lineHeightFactor)

/// Does `text` fit a box `maxWidth` × `maxHeight` at `fontSize`? The
/// predicate Phase 881's data labels gate inside/outside/suppress on — a
/// single place the fit question is answered, so a label never disagrees
/// with the margin that made room for it.
let fitsBox (fontSize: float) (lineHeightFactor: float) (maxWidth: float) (maxHeight: float) (text: string) : bool =
    width fontSize text <= maxWidth
    && lineHeight fontSize lineHeightFactor <= maxHeight

/// The longest character prefix of `text` whose width stays within
/// `budget` at `fontSize` (rule 4's inner loop).
let rec private prefixWithin (fontSize: float) (budget: float) (text: string) (i: int) (accEm: float) : int =
    if i >= text.Length then
        i
    else
        let next = accEm + advanceEm text.[i]

        if r2 (fontSize * next) <= budget then
            prefixWithin fontSize budget text (i + 1) next
        else
            i

/// Deterministic ellipsis truncation to `maxWidth` (rule 4). A string that
/// already fits is returned unchanged — so a host that never hits a bound
/// never sees a `…`, and the goldens for such a chart are untouched.
let truncateToWidth (fontSize: float) (maxWidth: float) (text: string) : string =
    if width fontSize text <= maxWidth then
        text
    else
        let budget = maxWidth - width fontSize Ellipsis

        if budget < 0.0 then
            Ellipsis
        else
            let take = prefixWithin fontSize budget text 0 0.0
            text.Substring(0, take) + Ellipsis
