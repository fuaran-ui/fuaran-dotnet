// The host prelude — the small set of HOST types the IDL's `THosted` slots name
// (Accessibility.role, StateBehaviour.onError's arg), compiled AHEAD
// of `Generated.fs` so the generated code can reference them and their wire codecs.
// `Fuaran.UI.Types` re-exposes each as an alias, so consumers are unaffected.
//
// There is NO second copy of this file (Phase 1647). It used to say a
// byte-identical stub lived in Fuaran-Core's test assembly at
// `tests/Fuaran.Core.Tests/UiHostPrelude.fs`, which was true while Core carried
// a byte-pin over the UI's generated snapshot; Core deleted that pin, and the
// stub with it, and the sentence outlived the file it named. Nothing here needs
// keeping in sync with Core — the wire bytes are pinned by the shared corpus,
// which is where a cross-host disagreement surfaces.
module Fuaran.UI.HostPrelude

open Fuaran.Core

/// Wire-adjacent error taxonomy for `StateBehaviour.onError` payloads.
type ErrorKind =
    | NotFound
    | Forbidden
    | Server
    | Network
    | Timeout
    /// Client-side: the renderer encountered a `Binding` it could not
    /// resolve (accessor threw, value did not unbox to expected type,
    /// computed binding threw). Distinct from `Server` — the failure
    /// did not cross the wire. Downstream observability filters keyed
    /// on `Server` should NOT fire for these.
    | BindingResolution

/// The payload handed to a `StateBehaviour.OnError` fallback closure.
type ErrorPayload =
    { Kind: ErrorKind
      Message: string
      CorrelationId: string }

/// Opaque handle to a selected file's blob (`Id` is the only wire-visible part;
/// `Handle` carries the boxed browser `File` on browser hosts — a sanctioned
/// host-blob boundary, unboxed by the renderer's `FileReader` arm).
type FileRef = { Id: string; Handle: obj option }

/// Browser file metadata handed to `FileUpload.onSelect` (closure arg — never
/// serialises, so no codec). `Ref` carries the opaque blob handle so `OnSelect`
/// can chain `Action.ReadFileBody` to ingest the body.
type FileSelection =
    { Name: string
      Size: int64
      MimeType: string
      Ref: FileRef }

/// An exact decimal as a ROW carries it (Phase 2006): the boxed value a typed
/// row-producing path (a `Binding.Transform` over a decimal column) puts in a
/// `Row`'s cell, so the row projection can tell an exact number from text.
/// `Text` is Core's canonical decimal text (`Fuaran.Core.DecimalText`), the same
/// text the cell crosses the wire as: the row codec writes it as that string, and
/// its string form (`ToString`, and so `String(v)` under Fable) IS that text, so a
/// reader that only wants the cell's text reads exactly what it read before.
type DecimalCell =
    { Text: string }

    override this.ToString() = this.Text

/// What a single cell of grid data is, after a column's `Value` projection runs
/// (closure interior — never serialises, so no codec). Pre-formatted strings
/// break numeric sort; use `Numeric` + a `CellFormat` instead.
///
/// `Decimal` (Phase 2006) is an EXACT number carried as Core's canonical decimal
/// text, never a float: it sorts by numeric order (`DecimalText.compare`), formats
/// from its digits, and becomes a float only where a chart maps it to a screen
/// coordinate.
[<RequireQualifiedAccess>]
type CellValue =
    | Numeric of float
    | Text of string
    | Bool of bool
    | Date of System.DateTimeOffset
    | Decimal of string
    | Empty

/// ARIA role — a closed convenience list plus `Custom` verbatim passthrough
/// (the wire position admits any string; canonical cases emit lower-case).
[<RequireQualifiedAccess>]
type AriaRole =
    | Button
    | Link
    | Dialog
    | Alert
    | Status
    | Banner
    | Navigation
    | Main
    | Form
    | Region
    | Heading
    | Progressbar
    | Tab
    | Tablist
    | Tabpanel
    | Custom of role: string

let encAriaRole (r: AriaRole) : JVal =
    JStr(
        match r with
        | AriaRole.Button -> "button"
        | AriaRole.Link -> "link"
        | AriaRole.Dialog -> "dialog"
        | AriaRole.Alert -> "alert"
        | AriaRole.Status -> "status"
        | AriaRole.Banner -> "banner"
        | AriaRole.Navigation -> "navigation"
        | AriaRole.Main -> "main"
        | AriaRole.Form -> "form"
        | AriaRole.Region -> "region"
        | AriaRole.Heading -> "heading"
        | AriaRole.Progressbar -> "progressbar"
        | AriaRole.Tab -> "tab"
        | AriaRole.Tablist -> "tablist"
        | AriaRole.Tabpanel -> "tabpanel"
        | AriaRole.Custom raw -> raw
    )

let decAriaRole (j: JVal) : Result<AriaRole, string> =
    match j with
    | JStr "button" -> Ok AriaRole.Button
    | JStr "link" -> Ok AriaRole.Link
    | JStr "dialog" -> Ok AriaRole.Dialog
    | JStr "alert" -> Ok AriaRole.Alert
    | JStr "status" -> Ok AriaRole.Status
    | JStr "banner" -> Ok AriaRole.Banner
    | JStr "navigation" -> Ok AriaRole.Navigation
    | JStr "main" -> Ok AriaRole.Main
    | JStr "form" -> Ok AriaRole.Form
    | JStr "region" -> Ok AriaRole.Region
    | JStr "heading" -> Ok AriaRole.Heading
    | JStr "progressbar" -> Ok AriaRole.Progressbar
    | JStr "tab" -> Ok AriaRole.Tab
    | JStr "tablist" -> Ok AriaRole.Tablist
    | JStr "tabpanel" -> Ok AriaRole.Tabpanel
    | JStr other -> Ok(AriaRole.Custom other)
    | _ -> Error "expected JSON string for aria role"

// ─── Live Transform-source helpers (Phase 818 — the reactive-derivation
//     first cut). Compiled ahead of `Generated.fs` so the generated decoder's
//     Transform arm (which now preserves a binding-shaped source as
//     `TransformSource.Live`) can derive the SSR/diagnostic initial snapshot
//     from the binding's carried data. Mirrors the host bridge's Phase-815
//     Json-level row-major transpose at the JVal level — same first-row key
//     set, same canonical columnar target — so the decode-time snapshot and a
//     runtime re-evaluation of the same data produce the same table. ─────────

[<RequireQualifiedAccess>]
module TransformLive =

    /// Normalise a live source's carried JVal data toward the canonical
    /// columnar shape `{"columns": {...}}`: ROW-MAJOR data (an array of row
    /// objects) transposes by the first row's key set; canonical columnar (and
    /// anything else) passes through untouched. A ragged row set is NOT
    /// silently patched — the missing cell surfaces as Core's schema-inference
    /// didactic downstream, matching the Phase-815 Json-level behaviour
    /// (`JVal` has no null to fill with, and a quiet wrong column is worse
    /// than a loud teachable error).
    let normaliseData (j: JVal) : JVal =
        match j with
        | JArr(JObj first :: _ as rows) ->
            match first with
            | [] -> JObj [ "columns", JObj [] ]
            | _ ->
                let keyToSlot = System.Collections.Generic.Dictionary<string, int>()
                let keySlots = ResizeArray<string * int>()

                for k, _ in first do
                    let slot =
                        match keyToSlot.TryGetValue k with
                        | true, existing -> existing
                        | false, _ ->
                            let next = keyToSlot.Count
                            keyToSlot.[k] <- next
                            next

                    keySlots.Add(k, slot)

                let slotCount = keyToSlot.Count
                let rowCount = List.length rows
                let acc = Array.init slotCount (fun _ -> ResizeArray<JVal>(rowCount))
                let seenRow = Array.create slotCount -1
                let mutable rIdx = 0

                for row in rows do
                    match row with
                    | JObj rf ->
                        for rk, rv in rf do
                            match keyToSlot.TryGetValue rk with
                            | true, slot when seenRow.[slot] <> rIdx ->
                                seenRow.[slot] <- rIdx
                                acc.[slot].Add rv
                            | _ -> ()
                    | _ -> ()

                    rIdx <- rIdx + 1

                let colArrays =
                    Array.init slotCount (fun s ->
                        let buf = acc.[s]
                        let mutable xs = []

                        for i = buf.Count - 1 downto 0 do
                            xs <- buf.[i] :: xs

                        JArr xs)

                let mutable cols = []

                for i = keySlots.Count - 1 downto 0 do
                    let k, slot = keySlots.[i]
                    cols <- (k, colArrays.[slot]) :: cols

                JObj [ "columns", JObj cols ]
        | _ -> j

    /// The empty embedded table — the initial snapshot of a live source that
    /// carries no data yet (a `Selection` with no default, a `Query`): the
    /// pipeline evaluates over zero rows and the node renders its empty state.
    let emptySource: DataSource = Embedded { Schema = []; Columns = [] }

    /// Decode a live source's carried JVal data to the initial snapshot
    /// `DataSource` (normalise, then Core's columnar codec). This is the
    /// decode-time half of the Phase-815 snapshot semantics: SSR / diagnostic
    /// evaluation reads this table, byte-identical to what the 0.20.0 snapshot
    /// unwrap produced for the same input.
    ///
    /// 0.23.1 — an EMPTY array default (`"defaultValue": []`) is the empty
    /// table, exactly as a Query/Selection live source starts: an
    /// initially-empty live collection ("count the requests in an empty log")
    /// is a correct, complete intent with zero rows and no columns to infer —
    /// observed organically (terra, the Tier-D cohort r0 count badge), where
    /// the columnar codec's "expected object, got array" didactic was refusing
    /// a shape with nothing wrong in it.
    let initialSource (data: JVal) : Result<DataSource, ColumnError> =
        match data with
        | JArr [] -> Ok emptySource
        | _ -> ColumnCodec.decodeJson (normaliseData data)

// ─── The 64-bit integer the UI wire does not define. Fuaran.Core's column model
//     has one, so the codecs a document's data and pipelines decode through
//     accept it. Every reader of a UI document asks this module instead, so one
//     host does not read what the others refuse. The column model names the type
//     in exactly three places, and only those count: a table's schema entry, a
//     cast's target, and the `{"$type": "Int64"}` cell of a pipeline or
//     expression. A value in a table's data is never a type: schema inference
//     never yields `int64`, so a string column holding the text `int64`, or an
//     object in a column shaped like a cell, is data for the codec to judge. ───

[<RequireQualifiedAccess>]
module WireInt64 =

    let private first (key: string) (members: (string * JVal) list) =
        members |> List.tryFind (fun (k, _) -> k = key) |> Option.map snd

    /// A table as the column codec reads one: a `schema` array or a `columns`
    /// object (a pipeline step's `columns` is an array, and is not a table).
    let private isTable (members: (string * JVal) list) =
        match first "schema" members, first "columns" members with
        | Some(JArr _), _
        | _, Some(JObj _) -> true
        | _ -> false

    /// The first schema entry of a table under `at` whose type is `int64`; the
    /// table's values are not read.
    let private schemaSite (at: string) (members: (string * JVal) list) : string option =
        match first "schema" members with
        | Some(JArr entries) ->
            entries
            |> List.indexed
            |> List.tryPick (fun (i, entry) ->
                match entry with
                | JObj fields when first "type" fields = Some(JStr "int64") -> Some(sprintf "%s.schema[%d].type" at i)
                | _ -> None)
        | _ -> None

    /// The first place under `at` where a pipeline or an expression `v` names a
    /// 64-bit integer: an object whose `$type` is `Int64` (a cell), a `cast`
    /// whose `type` is `int64`, or a schema entry of a table it embeds (a join
    /// or set operand, a model's source). A repeated key is read at its first
    /// member, as every reader reads it.
    let rec site (at: string) (v: JVal) : string option =
        match v with
        | JObj members ->
            match first "$type" members with
            | Some(JStr "Int64") -> Some(at + " (an Int64 cell)")
            | Some(JStr "cast") when first "type" members = Some(JStr "int64") -> Some(at + ".type")
            | _ when isTable members -> schemaSite at members
            | _ -> members |> List.tryPick (fun (k, m) -> site (at + "." + k) m)
        | JArr items ->
            items
            |> List.indexed
            |> List.tryPick (fun (i, m) -> site (sprintf "%s[%d]" at i) m)
        | JStr _
        | JInt _
        | JBool _
        | JFloat _ -> None

    /// The schema entry under `at` where a source's DATA `v` declares a 64-bit
    /// integer column: `v` is read as the table it normalises to (row-major rows
    /// transpose first), and a value that is not a table names no type.
    let dataSite (at: string) (v: JVal) : string option =
        match TransformLive.normaliseData v with
        | JObj members when isTable members -> schemaSite at members
        | _ -> None

    /// The refusal's text, naming the type and the site.
    let refusal (site: string) : string =
        sprintf
            "int64 at %s is not a UI wire column type: the wire carries no 64-bit integer column, cast or cell. An exact integer past 2^53 is a `decimal` column"
            site

    /// The shape a refusal names as expected.
    let expected =
        "a column type the UI wire defines: int, float, bool, string, date, timestamp or decimal"

    /// A Core refusal as a UI document's reader states it: an unknown column type
    /// lists the types the UI wire defines, which do not include `int64`.
    let ofCoreError (e: ColumnError) : ColumnError =
        match e with
        | UnknownType(got, types) -> UnknownType(got, types |> List.filter (fun t -> t <> Int64Type))
        | other -> other

// ─── Hex-colour recognition (Phase 1130 — the `FormFieldKind.Color` control).
//     Compiled ahead of `Generated.fs` so the generated decoder's Color arm can
//     refuse a `Static` literal that `<input type="color">` could never hold,
//     and public so the renderers, the pre-emit validator and the server-driven
//     submission floor read the SAME predicate. Four copies of "is this a hex
//     colour" is exactly how one of them ends up admitting `#FFF`. ───────────

[<RequireQualifiedAccess>]
module HexColor =

    /// `true` for the canonical `#rrggbb` form and nothing else — six hex
    /// digits after a `#`, either case.
    ///
    /// It is deliberately STRICT. `<input type="color">` holds exactly this
    /// form: it cannot carry `#fff`, `rebeccapurple`, `rgb(0 0 0)` or an alpha
    /// channel, and a control that silently narrowed one of those to something
    /// else would be answering a question the author did not ask. Widening is
    /// additive and reversible; a lenient normalisation that guessed wrong is
    /// not.
    ///
    /// Case is accepted and never rewritten — `#FFFFFF` is a hex colour, and
    /// the codec preserves the author's bytes. The browser lower-cases on its
    /// own, at the DOM, where that is its business.
    let isValid (text: string) : bool =
        text.Length = 7
        && text[0] = '#'
        && (let mutable ok = true

            for i in 1..6 do
                let c = text[i]

                if not ((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F')) then
                    ok <- false

            ok)

    /// The canonical spelling of "no colour chosen" — black, the value
    /// `<input type="color">` itself reports when nothing has been picked. It
    /// is the auto-bind placeholder for a `Color` field (`Defaults`), so decode,
    /// encode and the resolver all name the same literal once.
    let unset: string = "#000000"

// ─── The knot rule a `Curve` form field's value is held to (Phase 2755). A
//     curve value is the knot list an `Interpolate` expression reads, so the one
//     rule it answers to is that expression's: the decoder (a `Static` literal),
//     the pre-emit validator (an author's value) and the server-driven floor (a
//     submission) all ask here, and each refusal names the knot the way the
//     compute layer's `InvalidKnots` does, word for word. ────────────────────

[<RequireQualifiedAccess>]
module Knots =

    let private finite (v: float) =
        not (System.Double.IsNaN v || System.Double.IsInfinity v)

    let private number (j: JVal) : float option =
        match j with
        | JInt i -> Some(float i)
        | JFloat f -> Some f
        | _ -> None

    /// The knots of a wire value — an array of `[x, y]` pairs, each coordinate a
    /// JSON number — or the sentence saying which member is not one. The pairs
    /// are read, not judged: `check` applies the rule.
    let read (j: JVal) : Result<(float * float) list, string> =
        match j with
        | JArr items ->
            let rec go k acc rest =
                match rest with
                | [] -> Ok(List.rev acc)
                | JArr [ a; b ] :: tail ->
                    match number a, number b with
                    | Some x, Some y -> go (k + 1) ((x, y) :: acc) tail
                    | _ -> Error(sprintf "knot %d is not an [x, y] pair of numbers" k)
                | _ :: _ -> Error(sprintf "knot %d is not an [x, y] pair of numbers" k)

            go 0 [] items
        | _ -> Error "a knot list is an array of [x, y] pairs"

    /// The compute layer's knot rule (`Interpolation.validate`): at least two
    /// knots, every coordinate finite, `x` strictly increasing, and every gap,
    /// rise and secant finite. `None` when the knots pass; otherwise the detail
    /// `InvalidKnots` carries, after its `interpolate: ` prefix.
    let check (knots: (float * float) list) : string option =
        let xs = knots |> List.map fst |> Array.ofList
        let ys = knots |> List.map snd |> Array.ofList
        let n = xs.Length

        if n < 2 then
            Some(string n + " knot(s); a curve needs at least two")
        else
            let rec at k =
                if k = n then
                    None
                elif not (finite xs[k] && finite ys[k]) then
                    Some("knot " + string k + " is not finite")
                elif k > 0 && not (xs[k] > xs[k - 1]) then
                    Some(
                        "knot "
                        + string k
                        + "'s x does not strictly increase on knot "
                        + string (k - 1)
                        + "'s"
                    )
                elif
                    k > 0
                    && not (
                        finite (xs[k] - xs[k - 1])
                        && finite (ys[k] - ys[k - 1])
                        && finite ((ys[k] - ys[k - 1]) / (xs[k] - xs[k - 1]))
                    )
                then
                    Some(
                        "the segment from knot "
                        + string (k - 1)
                        + " to knot "
                        + string k
                        + " overflows"
                    )
                else
                    at (k + 1)

            at 0

    /// A declared scale a curve can be drawn in: both ends finite, `min` below
    /// `max`. A scale that is not one has nothing to draw between.
    let isScale (mn: float) (mx: float) : bool = finite mn && finite mx && mn < mx

    /// `read` then `check`: `None` for a wire value an `Interpolate` accepts as
    /// its knots, otherwise why it does not.
    let refusal (j: JVal) : string option =
        match read j with
        | Error why -> Some why
        | Ok knots -> check knots

    /// The first knot outside a declared `[min, max]` domain and range, as the
    /// sentence a validator reports, or `None` when every knot is inside both.
    let outside (xMin: float, xMax: float) (yMin: float, yMax: float) (knots: (float * float) list) : string option =
        knots
        |> List.indexed
        |> List.tryPick (fun (k, (x, y)) ->
            if x < xMin || x > xMax then
                Some(sprintf "knot %d's x lies outside the domain [%g, %g]" k xMin xMax)
            elif y < yMin || y > yMax then
                Some(sprintf "knot %d's y lies outside the range [%g, %g]" k yMin yMax)
            else
                None)

// ─── Canonical ISO-8601 DATE recognition (Phase 1491 — the event marker's date
//     address). Promoted here, ahead of `Generated.fs`, so the wire decoder, the
//     pre-emit validator and the chart lowering's temporal calendar read ONE
//     definition of "is this string a date". Before this, only the lowering
//     could answer — and the lowering is TOTAL by design (an unparseable cell
//     reads as the epoch), so a decoder or a validator that wanted to REFUSE one
//     had nowhere to ask. ────────────────────────────────────────────────────

[<RequireQualifiedAccess>]
module IsoDate =

    /// Gregorian leap year (proleptic — the rule applies to every year admitted
    /// below, with no historical exception).
    let isLeapYear (y: int) : bool =
        (y % 4 = 0 && y % 100 <> 0) || y % 400 = 0

    /// Days in a month — the one place the calendar's irregularity is written
    /// down, so `2026-02-30` is refused for the calendar reason rather than
    /// admitted on shape alone.
    let daysInMonth (y: int) (m: int) : int =
        if m = 2 then (if isLeapYear y then 29 else 28)
        elif m = 4 || m = 6 || m = 9 || m = 11 then 30
        else 31

    /// `(year, month, day)` for a canonical ISO-8601 date — `YYYY-MM-DD`,
    /// optionally followed by `T…`, whose time-of-day is DISCARDED. `None` for
    /// everything else.
    ///
    /// STRICT by shape AND by calendar: four digits, two, two, both hyphens, a
    /// month in 1–12 and a day the month actually has. A locale spelling
    /// (`15/01/2026`) and a bare year are both refused — admitting either would
    /// be the string-sniffing the temporal axis exists to avoid, and a date
    /// address that quietly read as something else would move a whole axis.
    let tryParts (text: string) : (int * int * int) option =
        let digits (start: int) (len: int) : int option =
            let mutable ok = start + len <= text.Length
            let mutable acc = 0

            if ok then
                for k in start .. start + len - 1 do
                    let c = text[k]

                    if c >= '0' && c <= '9' then
                        acc <- acc * 10 + (int c - int '0')
                    else
                        ok <- false

            if ok then Some acc else None

        if text.Length < 10 then
            None
        elif text[4] <> '-' || text[7] <> '-' then
            None
        elif text.Length > 10 && text[10] <> 'T' then
            None
        else
            match digits 0 4, digits 5 2, digits 8 2 with
            | Some y, Some m, Some d when m >= 1 && m <= 12 && d >= 1 && d <= daysInMonth y m -> Some(y, m, d)
            | _ -> None

    /// `true` when `text` is a canonical ISO-8601 date the temporal axis can
    /// place. The predicate half of `tryParts`, for the callers that only refuse.
    let isValid (text: string) : bool = (tryParts text).IsSome

    /// `(y, m, d)` → days since 1970-01-01. Hinnant's `days_from_civil`: exact
    /// for every proleptic-Gregorian date, no leap table, integer-only.
    /// Division truncates toward zero — the operands are biased so that is the
    /// only convention needed.
    let daysFromCivil (year: int) (month: int) (day: int) : int =
        let y = if month <= 2 then year - 1 else year
        let era = (if y >= 0 then y else y - 399) / 400
        let yoe = y - era * 400 // [0, 399]
        let mp = if month > 2 then month - 3 else month + 9 // March-based month
        let doy = (153 * mp + 2) / 5 + day - 1 // [0, 365]
        let doe = yoe * 365 + yoe / 4 - yoe / 100 + doy // [0, 146096]
        era * 146097 + doe - 719468

    /// Days since 1970-01-01 → `(y, m, d)`. Hinnant's `civil_from_days`, the
    /// exact inverse of `daysFromCivil`.
    let civilFromDays (days: int) : int * int * int =
        let z = days + 719468
        let era = (if z >= 0 then z else z - 146096) / 146097
        let doe = z - era * 146097 // [0, 146096]
        let yoe = (doe - doe / 1460 + doe / 36524 - doe / 146096) / 365 // [0, 399]
        let y = yoe + era * 400
        let doy = doe - (365 * yoe + yoe / 4 - yoe / 100) // [0, 365]
        let mp = (5 * doy + 2) / 153 // [0, 11], March-based
        let d = doy - (153 * mp + 2) / 5 + 1 // [1, 31]
        let m = if mp < 10 then mp + 3 else mp - 9 // [1, 12]
        ((if m <= 2 then y + 1 else y), m, d)

    /// The milliseconds in a day.
    let dayMs = 86400000.0

    /// The instant a timestamp names, as whole milliseconds since 1970-01-01 UTC
    /// (Phase 3127, D91). `YYYY-MM-DD`, or that and `THH:MM`, with seconds, a
    /// fraction of a second (cut to the millisecond) and an offset (`Z`, `±HH:MM`)
    /// each optional. An offset is converted; without one the time is read as UTC,
    /// and a bare date is that day's midnight. `None` for everything else: no locale
    /// spelling, no `24:00`, no sixty-first second.
    ///
    /// Plain arithmetic, so every host reads one text as one instant. The result is
    /// a whole number in a `float`, exact over every year the date part admits.
    let tryInstant (text: string) : float option =
        let n = text.Length

        let digitAt (i: int) =
            i < n && text[i] >= '0' && text[i] <= '9'

        let two (start: int) (most: int) : int option =
            if digitAt start && digitAt (start + 1) then
                let v = (int text[start] - int '0') * 10 + (int text[start + 1] - int '0')
                if v <= most then Some v else None
            else
                None

        let isAt (i: int) (c: char) = i < n && text[i] = c

        match tryParts text with
        | None -> None
        | Some(y, m, d) ->
            let midnight = float (daysFromCivil y m d) * dayMs

            if n = 10 then
                Some midnight
            else
                match two 11 23, isAt 13 ':', two 14 59 with
                | Some hour, true, Some minute ->
                    let second, afterSecond = if isAt 16 ':' then two 17 59, 19 else Some 0, 16

                    let mutable at = afterSecond
                    let mutable millis = 0
                    let mutable ok = true

                    if afterSecond = 19 && isAt 19 '.' then
                        at <- 20
                        ok <- digitAt 20
                        let mutable place = 100

                        while digitAt at do
                            millis <- millis + (int text[at] - int '0') * place
                            place <- place / 10
                            at <- at + 1

                    // Minutes east of UTC.
                    let offset =
                        if at = n then
                            Some 0
                        elif isAt at 'Z' && at + 1 = n then
                            Some 0
                        elif (isAt at '+' || isAt at '-') && at + 6 = n && isAt (at + 3) ':' then
                            match two (at + 1) 23, two (at + 4) 59 with
                            | Some hh, Some mm ->
                                let minutes = hh * 60 + mm
                                Some(if text[at] = '-' then -minutes else minutes)
                            | _ -> None
                        else
                            None

                    match second, offset with
                    | Some second, Some offset when ok ->
                        Some(
                            midnight
                            + float ((hour * 60 + minute - offset) * 60000 + second * 1000 + millis)
                        )
                    | _ -> None
                | _ -> None

// ─── Row-field projection (promoted by Phase 1491). The row-key / band-label
//     floor: what STRING a named field of a `Row` presents as. It lived in the
//     renderer's binding resolver, which is downstream of the pre-emit
//     validator — so a validator rule that has to ground an authored key against
//     the labels the lowering will draw could not reach it. Promoted rather than
//     re-derived, on `MediaCapture`'s reasoning: two definitions of "what does
//     this cell read as" is exactly how a grounding rule ends up refusing a key
//     the picture goes on to draw. The resolver now delegates here. ───────────

[<RequireQualifiedAccess>]
module RowProjection =

    /// Classify a boxed row cell. An unrecognised type is `Empty` rather than a
    /// failure: the projection is TOTAL, and the language's grounding rules —
    /// not this function — are what make a wrong column loud.
    ///
    /// `int` / `float` collapse to `Numeric` (cross-host-deterministic — JS
    /// erases the int/float distinction). An `int64` is the exact `Decimal` of its
    /// digits: a double rounds one past 2^53, and a row is never read through one.
    /// A null cell is `Empty`, and it is spelled with `ReferenceEquals` rather
    /// than a `| null ->` arm: this file compiles under F# 10 nullness, where
    /// `obj` does not admit `null` (FS3261), and the alternative is a file-wide
    /// `#nowarn` on a SHIPPED source file to state something one call can say.
    ///
    /// A `DecimalCell` is `Decimal` (Phase 2006): the typed path put it there, so
    /// the exact text is kept. A bare string stays `Text` — a decimal that reached
    /// the row untyped (a host-fed feed, a decoded wire row) is not guessed at.
    let ofObj (v: obj) : CellValue =
        if System.Object.ReferenceEquals(v, null) then
            CellValue.Empty
        else

            match v with
            | :? DecimalCell as d -> CellValue.Decimal d.Text
            | :? string as s -> CellValue.Text s
            | :? bool as b -> CellValue.Bool b
            | :? float as f -> CellValue.Numeric f
            | :? int as i -> CellValue.Numeric(float i)
            | :? int64 as i -> CellValue.Decimal(string i)
            | :? System.DateTimeOffset as d -> CellValue.Date d
            | _ -> CellValue.Empty

    /// Project a named field off a `Row` to a `CellValue`; a missing key is
    /// `CellValue.Empty`.
    let value (row: Map<string, obj>) (field: string) : CellValue =
        match Map.tryFind field row with
        | Some v -> ofObj v
        | None -> CellValue.Empty

    /// Project a named field off a `Row` to a string. Empty string when the
    /// field is missing (the caller may fall back to the row index).
    let string_ (row: Map<string, obj>) (field: string) : string =
        match value row field with
        | CellValue.Text s -> s
        | CellValue.Numeric f -> string f
        | CellValue.Bool b -> (if b then "true" else "false")
        | CellValue.Date d -> d.ToString("o")
        | CellValue.Decimal s -> s
        | CellValue.Empty -> ""

    /// A cell as the number a chart draws, or `None` when it is MISSING (Phase 2809, D38):
    /// a finite number, an exact decimal the float range holds, or a boolean (1/0). It is
    /// the one place an exact decimal becomes a float, for a screen coordinate is a
    /// display of the number and not the number. Phase 3130: here, so that the validator
    /// and the lowering read a cell alike.
    let number (cell: CellValue) : float option =
        match cell with
        | CellValue.Numeric n when System.Double.IsNaN n || System.Double.IsInfinity n -> None
        | CellValue.Numeric n -> Some n
        | CellValue.Decimal s -> Fuaran.Core.DecimalText.tryToFloat s
        | CellValue.Bool b -> Some(if b then 1.0 else 0.0)
        | _ -> None

/// The wire-survivability failure a DECODED host-only projection raises when a
/// reader tries to run it. It exists because the alternative — returning a
/// default — is indistinguishable from a real answer at the slot: a decoded
/// `Binding.Computed` used to hand back `0` / `""` / `false` and render it as
/// though the computation had run. Raised by the decoded stand-in, caught by the
/// binding resolver, and surfaced as the slot's error rendition with the remedy
/// named. `WireSurvivability.fs` is the build-time table of the same fact; this
/// is its runtime twin.
exception WireSurvivabilityError of string

/// The one message a decoded `Binding.Computed` carries. A constant rather than
/// a `sprintf` at each site so the resolver can recognise it, the corpus can pin
/// it, and every host can render the same sentence.
let decodedComputedMessage =
    "Binding.Computed has no wire projection (decoded from a '<closure>' sentinel) — use Binding.Expr / Transform / State"

/// The decoded stand-in for `Binding.Computed.fn`. Typed at the slot's own `'T`
/// so it drops into the generated arm unchanged, and total in the only sense
/// available to it: it never returns.
let decodedComputed<'T> (_: obj) : 'T =
    raise (WireSurvivabilityError decodedComputedMessage)

/// The locale-free edit-buffer codec a `Binding.Local` uses to move a value
/// between its typed slot and the text a reader edits.
///
/// **It is not a display formatter, and the distinction is the whole design.**
/// `Binding.Format` carries a `LocaleSource` because it renders for READING —
/// grouping separators, a locale decimal mark, a currency symbol. A `Local`
/// codec carries none, because whatever it renders it must also PARSE BACK: a
/// buffer that writes `1,234.5` and is handed `1.234,5` by a reader in another
/// locale is exactly the round-trip hole this codec exists to close. So the
/// admitted set is the cases with a total, locale-independent inverse, and every
/// other `Format` case is a decode refusal rather than a silently one-way codec.
[<RequireQualifiedAccess>]
module LocalCodec =

    /// The identity text rendition of a boxed buffered value. `string` is
    /// deliberately not used for the numeric and boolean cases: .NET spells
    /// `true` as `True` and `1e21` as `1E+21` where JavaScript spells them
    /// `true` and `1e+21`, and the hosts have to agree. `Canonical.write Rendering.CrossHost` is the
    /// renderer the corpus bytes already go through, so a number reads here
    /// exactly as it reads on the wire.
    /// The parameter is `objnull` rather than `obj` because every caller reaches
    /// it through `box`, and a boxed value of a nullable slot type IS null when
    /// the slot is empty — an empty text buffer is the ordinary case, not a
    /// defect, so refusing it at the type level would only push the check to
    /// each call site.
    let identityFormat (v: objnull) : string =
        match v with
        | null -> ""
        | :? string as s -> s
        | :? bool as b -> (if b then "true" else "false")
        | :? float as f ->
            // §7's three quoted sentinels have no number spelling; the
            // buffer shows the sentinel rather than a host-chosen word.
            if System.Double.IsNaN f then "NaN"
            elif System.Double.IsPositiveInfinity f then "Infinity"
            elif System.Double.IsNegativeInfinity f then "-Infinity"
            else Canonical.write Rendering.CrossHost (JFloat f)
        | :? int as i -> Canonical.write Rendering.CrossHost (JInt i)
        | :? int64 as i -> Canonical.write Rendering.CrossHost (JInt(int i))
        | other -> string other

    /// The JSON number grammar, and nothing wider. Surrounding ASCII whitespace
    /// is trimmed first — a reader's trailing space is not a type error — but a
    /// leading `+`, a bare `.5`, a hex literal and a thousands separator are all
    /// refused, because a grammar each host guesses at is a grammar each host
    /// guesses at differently.
    let tryNumberText (text: string) : float option =
        let s = text.Trim([| ' '; '\t'; '\n'; '\r' |])
        let isDigit (c: char) = c >= '0' && c <= '9'

        let rec digits (i: int) (seen: bool) =
            if i < s.Length && isDigit s[i] then
                digits (i + 1) true
            else
                (i, seen)

        let ok =
            if s.Length = 0 then
                false
            else
                let i0 = if s[0] = '-' then 1 else 0
                let i1, anyInt = digits i0 false

                if not anyInt then
                    false
                else
                    // A leading zero may only be the whole integer part.
                    let leadingZeroOk = not (s[i0] = '0' && i1 - i0 > 1)

                    let i2, fracOk =
                        if i1 < s.Length && s[i1] = '.' then
                            digits (i1 + 1) false
                        else
                            i1, true

                    let i3, expOk =
                        if i2 < s.Length && (s[i2] = 'e' || s[i2] = 'E') then
                            let k =
                                if i2 + 1 < s.Length && (s[i2 + 1] = '+' || s[i2 + 1] = '-') then
                                    i2 + 2
                                else
                                    i2 + 1

                            digits k false
                        else
                            i2, true

                    leadingZeroOk && fracOk && expOk && i3 = s.Length

        if not ok then
            None
        else
            // `float` on a string, NOT `Double.TryParse` with a NumberStyles and
            // a culture: Fable refuses both of those arguments outright (it
            // reports "NumberStyle 167 is ignored" as an ERROR, not a warning),
            // and this file compiles on both pipelines. F#'s own conversion is
            // invariant-culture on .NET and `parseFloat` under Fable, and it
            // cannot throw here because the grammar above has already accepted
            // the text.
            //
            // The finite check is the same one the TypeScript tier applies: the
            // JSON grammar admits `1e400`, which every IEEE host reads as
            // infinity, and a buffer whose parse answers infinity has not read
            // what the reader typed.
            let v = float s

            if System.Double.IsNaN v || System.Double.IsInfinity v then
                None
            else
                Some v

    /// The scalar a piece of buffer text denotes, when it denotes one. `true` /
    /// `false` and the JSON number grammar only — an empty string is NOT `null`
    /// here, because a cleared text field is an empty string and reading it as
    /// "no value" would make the buffer lie about what the reader did.
    let scalarOfText (text: string) : JVal option =
        match text with
        | "true" -> Some(JBool true)
        | "false" -> Some(JBool false)
        | _ -> tryNumberText text |> Option.map JFloat

    /// The identity `parse`: the text the reader typed, read back at the slot's
    /// own `'T` through the slot's OWN decoder. Type-directed with no reflection
    /// — `decT` is the function the surrounding decode already carries, so a
    /// text slot accepts the string verbatim and a numeric slot accepts the
    /// number the text denotes, with no host-side type dispatch to diverge on.
    let identityParse (decT: JVal -> Result<'T, string>) (text: string) : Result<'T, string> =
        match decT (JStr text) with
        | Ok v -> Ok v
        | Error _ ->
            let refusal = sprintf "Binding.Local: '%s' is not a value this field accepts" text

            match scalarOfText text with
            | Some j -> decT j |> Result.mapError (fun _ -> refusal)
            | None -> Error refusal

    /// Fixed-point text: sign, integer part, and EXACTLY `decimals` fraction
    /// digits, `.` as the point, no grouping. Rounding is half-away-from-zero,
    /// spelled as `floor (x + 0.5)` on the absolute value rather than as
    /// `Math.Round(_, MidpointRounding)` — the overload is not available on
    /// every host, and a rounding mode each host picks a default for is a
    /// divergence waiting to be found by a fixture.
    let fixedText (decimals: int) (v: float) : string =
        if System.Double.IsNaN v || System.Double.IsInfinity v then
            identityFormat (box v)
        else
            let d = if decimals < 0 then 0 else decimals
            let neg = v < 0.0
            let scale = pown 10.0 d
            let scaled = floor (abs v * scale + 0.5)
            let whole = Canonical.write Rendering.CrossHost (JFloat scaled)

            let body =
                if d = 0 then
                    whole
                else
                    let padded =
                        if whole.Length <= d then
                            String.replicate (d + 1 - whole.Length) "0" + whole
                        else
                            whole

                    padded.Substring(0, padded.Length - d)
                    + "."
                    + padded.Substring(padded.Length - d)

            // `-0` is not a number a reader typed; a negative that rounds to
            // zero shows as zero.
            if neg && scaled <> 0.0 then "-" + body else body

    /// The float a boxed buffered value holds, when it holds one.
    let tryFloat (v: objnull) : float option =
        match v with
        | null -> None
        | :? float as f -> Some f
        | :? int as i -> Some(float i)
        | :? int64 as i -> Some(float i)
        | _ -> None

    /// The JSON scalar a parsed buffer value IS. Used where a flush has to be
    /// expressed as data rather than run as a closure — the server-driven tier
    /// turns a declared commit into an `Action.SetState`, and a state write is
    /// a JSON value everywhere in this language.
    ///
    /// An unrecognised runtime shape becomes its identity TEXT: the buffer is a
    /// text control, so the text is the thing that was actually observed, and
    /// discarding a value the reader typed on the strength of a type test this
    /// function got wrong would be the worse answer. There is no null arm to
    /// reach for in any case — `JVal` is a no-null wire model — so a null
    /// buffered value is the empty text it was typed as.
    let jvalOf (v: objnull) : JVal =
        match v with
        | null -> JStr ""
        | :? string as s -> JStr s
        | :? bool as b -> JBool b
        | :? float as f -> JFloat f
        | :? int as i -> JInt i
        | :? int64 as i -> JInt(int i)
        | other -> JStr(identityFormat other)

    /// The `Format.Number` codec's rendition: fixed-point at the declared
    /// decimals, or the identity when the codec declares none.
    ///
    /// A NON-numeric buffered value falls back to the identity text rather than
    /// failing. The codec is a declaration about presentation, and a value of
    /// the wrong shape underneath it is the slot's problem, reported by the
    /// slot — a format function that threw here would take out the render of a
    /// tree whose only defect is a mistyped binding.
    let numberText (decimals: int option) (v: objnull) : string =
        match decimals, tryFloat v with
        | Some d, Some f -> fixedText d f
        | _ -> identityFormat v

/// The members a node's JSON carried that its shape does not declare (WIRE_FORMAT §15.8,
/// Phase 2880): the node's one host-only slot, never read, kept on re-encode.
///
/// Each entry is keyed by the member's path inside the node (`kind.zzz`,
/// `kind.fields[2].zzz`, `accessibility.zzz`, or `zzz` on the envelope) and stops at a
/// child node, which holds its own. The value is the member's canonical rule-12 payload; a
/// value holding a null is never an entry (§15.8 rule 3).
///
/// There is no public way to add an entry: only the decoder fills one, and the apply engine
/// moves entries as §15.8 rules. An author can write only `KeptMembers.empty`, which every
/// smart constructor writes for them, so no constructor produces a kept member.
[<CustomEquality; NoComparison>]
type KeptMembers =
    private
    | KeptMembers of Map<PathSegment list, JVal>

    override this.Equals(other: obj) =
        match other with
        | :? KeptMembers as o ->
            let (KeptMembers a) = this
            let (KeptMembers b) = o
            a = b
        | _ -> false

    override this.GetHashCode() =
        let (KeptMembers m) = this
        hash (Map.toList m)

/// Reading a node's kept members, and the internal writes the decoder and apply engine use.
[<RequireQualifiedAccess>]
module KeptMembers =
    /// No kept member: what every constructor writes.
    let empty: KeptMembers = KeptMembers Map.empty

    /// Every entry, in path order.
    let entries (KeptMembers m) : (PathSegment list * JVal) list = Map.toList m

    let isEmpty (KeptMembers m) : bool = Map.isEmpty m

    /// The entries whose path starts with `prefix`, with the prefix removed.
    let under (prefix: PathSegment list) (KeptMembers m) : (PathSegment list * JVal) list =
        let n = List.length prefix

        m
        |> Map.toList
        |> List.choose (fun (p, v) ->
            if List.length p > n && List.truncate n p = prefix then
                Some(List.skip n p, v)
            else
                None)

    /// Build from entries. Internal: only the decoder and the apply engine fill a slot.
    let internal ofEntries (es: (PathSegment list * JVal) seq) : KeptMembers = KeptMembers(Map.ofSeq es)

    /// Drop every entry under `prefix` (the prefix itself included), and install
    /// `replacement` beneath it: the write of a declared member replaces its whole value.
    let internal replaceUnder
        (prefix: PathSegment list)
        (replacement: (PathSegment list * JVal) list)
        (KeptMembers m)
        : KeptMembers =
        let n = List.length prefix

        let kept =
            m
            |> Map.filter (fun p _ -> not (List.length p >= n && List.truncate n p = prefix))

        replacement
        |> List.fold (fun acc (rest, v) -> Map.add (prefix @ rest) v acc) kept
        |> KeptMembers
