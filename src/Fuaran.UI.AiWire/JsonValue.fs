// SPDX-License-Identifier: Apache-2.0
// Copyright (c) Andrew J. Willshire / Diametrical Ltd

namespace Fuaran.UI.AiWire

open System
open System.Globalization

// ─── The JSON value model ────────────────────────────────────────────
//
// A provider wire mapping builds a request body from it and reads a
// response through it, on .NET and under Fable alike. Four properties are
// load-bearing:
//
//   * **Closed.** Six cases, no extension point, so a match is exhaustive.
//   * **No null.** The absent value is `Null`, a case.
//   * **A number carries its LEXICAL FORM**, the digits as written. A
//     double rounds an integer past 2^53, makes a decimal approximate and
//     loses how the token was spelled, so a large id or a money amount in
//     a tool call would arrive altered. Every numeric reader reads the width
//     it needs from the text instead.
//   * **Members keep insertion order.** An ordered array, never a `Map`: a
//     request body serialises byte-stably in build order on both hosts, and
//     a duplicate key stays visible to the reader.
//
// Deliberately its own type rather than a reuse of `Fuaran.Core.Wire.JVal`,
// which has no null case (provider bodies use one) and splits integers from
// floats where JSON has a single numeric type.

/// One JSON value, as the wire can carry it.
///
/// `[<RequireQualifiedAccess>]` deliberately: `String`, `Array` and
/// `Bool` would otherwise shadow FSharp.Core names in every file that
/// opens this namespace.
[<RequireQualifiedAccess>]
type JsonValue =
    /// The JSON `null` literal. A CASE, never `null`.
    | Null
    /// A JSON boolean.
    | Bool of bool
    /// A JSON number, as WRITTEN: the token text, validated against the
    /// JSON number grammar by whoever produced this value and never
    /// parsed to a `float` on the way in. `JsonHost.serialize` emits it as it
    /// stands, so build one with `jint`, `jint64`, `jdecimal` or `jnum`; a
    /// token built by hand is the caller's to have checked
    /// (`JsonValue.isNumberToken`).
    | Number of lexical: string
    /// A JSON string, unescaped.
    | String of string
    /// A JSON array's elements, in wire order. An array for positional
    /// access; treated as immutable once built.
    | Array of JsonValue[]
    /// An object's members in wire order, duplicates included.
    /// `JsonValue.tryMember` resolves a name to its first member.
    | Object of members: (string * JsonValue)[]

/// The measure, the description, the lexical-number readers and the total
/// accessors over `JsonValue`.
[<RequireQualifiedAccess>]
module JsonValue =

    /// The structural size: 1 for a leaf, 1 + the sizes of its children
    /// for a container. Strictly smaller for every subterm than for its
    /// container, so recursion over a value terminates by it.
    let rec size (value: JsonValue) : int =
        match value with
        | JsonValue.Null
        | JsonValue.Bool _
        | JsonValue.Number _
        | JsonValue.String _ -> 1
        | JsonValue.Array items -> items |> Array.fold (fun total item -> total + size item) 1
        | JsonValue.Object members -> members |> Array.fold (fun total (_, member') -> total + size member') 1

    /// What a refusal's `Found` field says about this value: the shape,
    /// and for a number its text — never a deep rendering of a container.
    let describe (value: JsonValue) : string =
        match value with
        | JsonValue.Null -> "null"
        | JsonValue.Bool true -> "bool true"
        | JsonValue.Bool false -> "bool false"
        | JsonValue.Number text -> sprintf "number %s" text
        | JsonValue.String text -> sprintf "string of %d character(s)" text.Length
        | JsonValue.Array items -> sprintf "array of %d element(s)" items.Length
        | JsonValue.Object members -> sprintf "object of %d member(s)" members.Length

    // ─── A member by name, in constant time ──────────────────────────
    //
    // A mapper reads an object one member at a time, and a scan per lookup
    // makes reading an n-member object quadratic in n. So on .NET a WIDE
    // object's name -> position index is built at its first lookup and
    // memoised against the members array's identity, in a table that lets
    // it go with the value. The index keeps each name's FIRST position and a
    // hit is re-checked against the member it names, so it answers exactly
    // what the scan answers. The browser host keeps the scan:
    // `ConditionalWeakTable` has no Fable mapping.

    /// The member count above which `tryMember` reads a name through the
    /// memoised index. The two costs were measured to cross near 32.
    [<Literal>]
    let private IndexedLookupThreshold = 32

    let private scanMember (name: string) (members: (string * JsonValue)[]) : JsonValue option =
        let mutable found = None
        let mutable i = 0

        while found.IsNone && i < members.Length do
            let k, v = members[i]

            if k = name then
                found <- Some v

            i <- i + 1

        found

#if !FABLE_COMPILER
    let private memberIndexes =
        System.Runtime.CompilerServices.ConditionalWeakTable<
            (string * JsonValue)[],
            System.Collections.Generic.Dictionary<string, int>
         >()

    let private buildMemberIndex (members: (string * JsonValue)[]) =
        let index =
            System.Collections.Generic.Dictionary<string, int>(members.Length, StringComparer.Ordinal)

        for i in 0 .. members.Length - 1 do
            // First write wins: a duplicate name keeps its FIRST position.
            index.TryAdd(fst members[i], i) |> ignore

        index
#endif

    /// The FIRST member named `name`, or `None`. First rather than last
    /// because that is what a reader sees first; a reader that must
    /// refuse a duplicate reads `asObject` itself. Constant time on a wide
    /// object after its first lookup (see the note above).
    let tryMember (name: string) (value: JsonValue) : JsonValue option =
        match value with
        | JsonValue.Object members ->
#if FABLE_COMPILER
            scanMember name members
#else
            if members.Length <= IndexedLookupThreshold then
                scanMember name members
            else
                let index =
                    memberIndexes.GetValue(
                        members,
                        System.Runtime.CompilerServices.ConditionalWeakTable.CreateValueCallback buildMemberIndex
                    )

                match index.TryGetValue name with
                | true, position when position < members.Length && fst members[position] = name ->
                    Some(snd members[position])
                | true, _ -> scanMember name members
                | _ -> None
#endif
        | _ -> None

    // ─── The number grammar, and the widths read from it ─────────────
    //
    // RFC 8259 §6: `-? int frac? exp?` with `int = 0 | [1-9][0-9]*`,
    // `frac = . [0-9]+`, `exp = [eE] [+-]? [0-9]+`. Checked by hand
    // rather than by a regex so both hosts run the same code and the
    // check allocates nothing.

    let private isDigit (c: char) = c >= '0' && c <= '9'

    /// Whether `text` is a JSON number token. The parser has checked every
    /// `Number` it builds; the readers below check again, because one built
    /// by hand is a legitimate value.
    let isNumberToken (text: string) : bool =
        let n = text.Length

        // The index after a run of digits starting at `i` (possibly `i`).
        let digits (i: int) =
            let mutable j = i

            while j < n && isDigit text.[j] do
                j <- j + 1

            j

        let i = if n > 0 && text.[0] = '-' then 1 else 0

        let afterInt =
            if i >= n then -1
            elif text.[i] = '0' then i + 1
            elif isDigit text.[i] then digits i
            else -1

        if afterInt < 0 then
            false
        else
            let afterFrac =
                if afterInt < n && text.[afterInt] = '.' then
                    let j = digits (afterInt + 1)
                    if j > afterInt + 1 then j else -1
                else
                    afterInt

            if afterFrac < 0 then
                false
            else
                let afterExp =
                    if afterFrac < n && (text.[afterFrac] = 'e' || text.[afterFrac] = 'E') then
                        let signed =
                            afterFrac + 1 < n && (text.[afterFrac + 1] = '+' || text.[afterFrac + 1] = '-')

                        let start = if signed then afterFrac + 2 else afterFrac + 1
                        let j = digits start
                        if j > start then j else -1
                    else
                        afterFrac

                afterExp = n

    /// Whether the token is written as an INTEGER: no fraction, no
    /// exponent. `1.0` and `1e0` are integral in value and not in form.
    let isIntegralToken (text: string) : bool =
        isNumberToken text
        && not (text.Contains "." || text.Contains "e" || text.Contains "E")

    /// The host's parse of a token, as an option — the one place the numeric
    /// readers differ by host. .NET parses with the styles the token grammar
    /// admits and the invariant culture; Fable's readers are culture-free and
    /// take the text alone (a style or a provider would be ignored, with a
    /// warning), so each host constrains only the parse it calls.
#if FABLE_COMPILER
    let inline private tryParse< ^n when ^n: (static member TryParse: string * byref< ^n > -> bool)>
        (_: NumberStyles)
        (text: string)
        : ^n option =
        let mutable n = Unchecked.defaultof< ^n>

        if (^n: (static member TryParse: string * byref< ^n > -> bool) (text, &n)) then
            Some n
        else
            None
#else
    let inline private tryParse< ^n
        when ^n: (static member TryParse: string * NumberStyles * IFormatProvider * byref< ^n > -> bool)>
        (styles: NumberStyles)
        (text: string)
        : ^n option =
        let mutable n = Unchecked.defaultof< ^n>

        if
            (^n: (static member TryParse: string * NumberStyles * IFormatProvider * byref< ^n > -> bool) (text,
                                                                                                          styles,
                                                                                                          CultureInfo.InvariantCulture,
                                                                                                          &n))
        then
            Some n
        else
            None
#endif

    /// The token as an `int64`, or `None` when it is not an integral
    /// token or does not fit. Exact: no `float` on the way.
    let tryInt64 (text: string) : int64 option =
        if isIntegralToken text then
            tryParse NumberStyles.AllowLeadingSign text
        else
            None

    /// The token as a `uint64`, or `None`. A leading `-` is refused
    /// outright rather than parsed and range-checked.
    let tryUInt64 (text: string) : uint64 option =
        if isIntegralToken text && not (text.StartsWith "-") then
            tryParse NumberStyles.None text
        else
            None

    /// What a number token denotes, whatever its layout: `Digits` scaled by
    /// ten to the `Power`. `Digits` runs from the first nonzero digit to the
    /// last, so it is empty for a zero, and `Power` is negative exactly when
    /// the number is not whole.
    [<Struct>]
    type private Denoted =
        { Negative: bool
          Digits: string
          Power: int64 }

    /// The size of a token's exponent digits. More than eighteen of them
    /// outrun any text's own length, so they are held at a bound that decides
    /// every comparison the same way and cannot overflow one.
    let private exponentSize (digits: string) : int64 =
        match digits.TrimStart '0' with
        | "" -> 0L
        | size when size.Length > 18 -> 1_000_000_000_000_000_000L
        | size -> tryParse NumberStyles.None size |> Option.defaultValue 0L

    /// Read a number token's digits, or `None` when `text` is not one. The
    /// exact readers decide range, zero and wholeness from this, before a
    /// host's parse can round any of them away.
    let private tryDenoted (text: string) : Denoted option =
        if not (isNumberToken text) then
            None
        else
            let negative = text.[0] = '-'
            let exponentAt = text.IndexOfAny [| 'e'; 'E' |]
            let mantissaEnd = if exponentAt < 0 then text.Length else exponentAt
            let mantissaStart = if negative then 1 else 0
            let mantissa = text.Substring(mantissaStart, mantissaEnd - mantissaStart)

            let exponent =
                if exponentAt < 0 then
                    0L
                else
                    match text.[exponentAt + 1] with
                    | '-' -> -(exponentSize (text.Substring(exponentAt + 2)))
                    | '+' -> exponentSize (text.Substring(exponentAt + 2))
                    | _ -> exponentSize (text.Substring(exponentAt + 1))

            let point = mantissa.IndexOf '.'
            let places = if point < 0 then 0 else mantissa.Length - point - 1
            let written = mantissa.Replace(".", "")

            // Trimmed by hand: Fable's `TrimEnd` is a regular expression that
            // takes quadratic time over a run of zeros with a digit after it,
            // and the text is untrusted.
            let mutable digitsEnd = written.Length

            while digitsEnd > 0 && written.[digitsEnd - 1] = '0' do
                digitsEnd <- digitsEnd - 1

            Some
                { Negative = negative
                  Digits = written.Substring(0, digitsEnd).TrimStart '0'
                  Power = exponent - int64 places + int64 (written.Length - digitsEnd) }

    /// The parse of a token already known to be in `decimal`'s range or
    /// within a digit of it. A token past 28 characters is parsed as its
    /// digits alone and a shorter one as written, which keeps its scale.
    /// Both hosts parse the same token.
    let private parseDecimal (text: string) (number: Denoted) : decimal option =
        // Fable's decimal parser never returns from 29 leading zeros with more
        // digits after them, and 28 characters cannot hold those.
        let token =
            if text.Length <= 28 then
                text
            elif number.Digits = "" then
                "0"
            else
                (if number.Negative then "-" else "")
                + number.Digits
                + "e"
                + string number.Power

        // Always true on .NET. Fable's `decimal` has no range of its own.
        tryParse NumberStyles.Float token
        |> Option.filter (fun d -> abs d <= Decimal.MaxValue)
        // Fable's parser keeps the zero in front of a small fraction as a digit,
        // so the number prints without its sign and does not round. Its `abs`
        // drops that zero and keeps the scale. The same number on .NET. A zero
        // is left as read: its zeros are its scale.
        |> Option.map (fun d ->
            if number.Digits = "" then d
            elif number.Negative then -(abs d)
            else abs d)

    /// The token as a `decimal`, to the 28 significant digits `decimal`
    /// carries, read from the digits as written. `None` when the token is
    /// not a number, exceeds `decimal`'s range, or is nonzero and smaller
    /// than `decimal`'s smallest step, 1e-28: a nonzero number never reads
    /// as zero.
    let tryDecimal (text: string) : decimal option =
        match tryDenoted text with
        | None -> None
        | Some number ->
            // The power of ten the first digit stands at.
            let highest = number.Power + int64 number.Digits.Length - 1L

            if number.Digits <> "" && (highest < -28L || highest > 28L) then
                None
            else
                parseDecimal text number

    /// The token as a `float`. The one convenience that IS a `float`,
    /// for a target that is one; correctly rounded, which is what
    /// "declared float" means on a text wire.
    let tryFloat (text: string) : float option =
        if isNumberToken text then
            tryParse NumberStyles.Float text
        else
            None

    // ─── The accessors a provider mapper reads a response through ─────
    //
    // Total: every one returns `option` and never throws, so a mapper can
    // navigate a third-party response without defensive guards. They read
    // by VALUE, where the `try*` readers above read by FORM: a provider may
    // write a count as `7.0`, and `asInt` reads it as 7. Every numeric
    // accessor parses the token on demand; none goes through a
    // `float` unless a `float` is what it returns.

    /// The string payload, or `None` when the value is not a string.
    let asString (value: JsonValue) : string option =
        match value with
        | JsonValue.String text -> Some text
        | _ -> None

    /// The boolean payload, or `None` when the value is not a boolean.
    let asBool (value: JsonValue) : bool option =
        match value with
        | JsonValue.Bool flag -> Some flag
        | _ -> None

    /// The number's token as written, or `None` when the value is not a
    /// number. The lossless read: carry it on, or parse the width you need.
    let asNumberText (value: JsonValue) : string option =
        match value with
        | JsonValue.Number text -> Some text
        | _ -> None

    /// The number as a `float`, correctly rounded from its token, or `None`
    /// when the value is not a number.
    let asFloat (value: JsonValue) : float option =
        match value with
        | JsonValue.Number text -> tryFloat text
        | _ -> None

    /// The number as a `decimal`, as written (to `decimal`'s 28 significant
    /// digits), or `None` when the value is not a number or does not fit, a
    /// nonzero number below 1e-28 included.
    let asDecimal (value: JsonValue) : decimal option =
        match value with
        | JsonValue.Number text -> tryDecimal text
        | _ -> None

    /// The number as an `int64`, or `None` when the value is not a number,
    /// is not integral in value, or does not fit. Exact past 2^53: an
    /// integer token is parsed as one, and any other token (`7.0`, `1e3`) is
    /// written out as one when its digits say it is whole, so nothing is
    /// rounded on the way.
    let asInt64 (value: JsonValue) : int64 option =
        match value with
        | JsonValue.Number text ->
            match tryInt64 text with
            | Some n -> Some n
            | None when isIntegralToken text -> None
            | None ->
                match tryDenoted text with
                | Some { Digits = "" } -> Some 0L
                // An `int64` has at most nineteen digits.
                | Some number when number.Power >= 0L && int64 number.Digits.Length + number.Power <= 19L ->
                    let sign = if number.Negative then "-" else ""
                    tryInt64 (sign + number.Digits + String.replicate (int number.Power) "0")
                | _ -> None
        | _ -> None

    /// The number as an `int`, or `None` when the value is not a number, is
    /// not integral in value, or falls outside `Int32` range.
    let asInt (value: JsonValue) : int option =
        match asInt64 value with
        | Some n when n >= int64 Int32.MinValue && n <= int64 Int32.MaxValue -> Some(int n)
        | _ -> None

    /// The array's elements, or `None` when the value is not an array.
    let asArray (value: JsonValue) : JsonValue[] option =
        match value with
        | JsonValue.Array items -> Some items
        | _ -> None

    /// The object's members in wire order, or `None` when the value is not
    /// an object.
    let asObject (value: JsonValue) : (string * JsonValue)[] option =
        match value with
        | JsonValue.Object members -> Some members
        | _ -> None

    /// The array element at `index`, or `None` when the value is not an
    /// array or the index is out of range.
    let tryItem (index: int) (value: JsonValue) : JsonValue option =
        match value with
        | JsonValue.Array items when index >= 0 && index < items.Length -> Some items[index]
        | _ -> None

// ─── Why a parse was refused ─────────────────────────────────────────

/// What the parser expected, what it found, and where. `Path` is outermost
/// first and names the container that breached a bound; a syntax refusal
/// carries its offset in `Found` instead, and an empty `Path`.
[<RequireQualifiedAccess>]
type JsonRefusal =
    { Path: string list
      Expected: string
      Found: string }

[<RequireQualifiedAccess>]
module JsonRefusal =

    /// A refusal at the root: no path.
    let create (expected: string) (found: string) : JsonRefusal =
        { JsonRefusal.Path = []
          JsonRefusal.Expected = expected
          JsonRefusal.Found = found }

    /// Push one segment onto the front of the path, as a refusal unwinds
    /// through the container holding it.
    let under (segment: string) (refusal: JsonRefusal) : JsonRefusal =
        { refusal with
            JsonRefusal.Path = segment :: refusal.Path }

// ─── Text to `JsonValue`, on both hosts ──────────────────────────────
//
// One hand-written scan, the same F# on .NET and under Fable, reading an
// UNTRUSTED provider response. It reads the TEXT, so a number is carried as
// written from the first character. `JSON.parse` cannot give that back: it
// reads every number as a double, moves an array-index key (`"10"`) ahead
// of the others and keeps only the last of a duplicated key.
//
// The grammar is RFC 8259 exactly: no comments, no trailing commas, no
// leading `+`, no byte-order mark, the four whitespace characters only. An
// unpaired surrogate ESCAPE is refused. An unpaired surrogate written RAW
// passes through as written; text decoded from UTF-8 cannot carry one.
//
// Two bounds hold whatever the input: containers nest at most
// `DefaultMaxDepth` deep and carry at most `DefaultMaxMembers` entries, each
// checked BEFORE the value that would breach it is built.

/// Parse JSON text into the value model, numbers as their
/// lexical tokens, under explicit bounds. Total: every input is a value
/// or a named refusal, never an exception.
[<RequireQualifiedAccess>]
module JsonText =

    /// How deeply containers may nest: System.Text.Json's own default.
    [<Literal>]
    let DefaultMaxDepth = 64

    /// How many elements or members one container may carry.
    [<Literal>]
    let DefaultMaxMembers = 1_000_000

    let private hexDigit (c: char) : int =
        if c >= '0' && c <= '9' then int c - int '0'
        elif c >= 'a' && c <= 'f' then int c - int 'a' + 10
        elif c >= 'A' && c <= 'F' then int c - int 'A' + 10
        else -1

    let private hex4 (code: int) : string =
        let digits = "0123456789ABCDEF"

        String
            [| digits.[(code >>> 12) &&& 0xF]
               digits.[(code >>> 8) &&& 0xF]
               digits.[(code >>> 4) &&& 0xF]
               digits.[code &&& 0xF] |]

    /// One scan over one text. Mutable by design: the position and the
    /// first refusal are the scan's whole state, and threading either
    /// through a `Result` per value would allocate on every value of
    /// every response. A refusal is recorded ONCE, every frame unwinds on
    /// seeing it, and a bound refusal gains each frame's segment on the
    /// way out.
    type private Scanner(text: string, maxDepth: int, maxMembers: int) =
        let n = text.Length
        let mutable i = 0
        let mutable failure: JsonRefusal option = None
        let mutable boundFailure = false

        let describeAt (position: int) : string =
            if position >= n then
                sprintf "the end of the text at offset %d" position
            else
                let c = text.[position]

                if c < ' ' then
                    sprintf "control character U+%s at offset %d" (hex4 (int c)) position
                else
                    sprintf "`%c` at offset %d" c position

        let syntax (expected: string) : unit =
            if failure.IsNone then
                failure <-
                    Some(
                        JsonRefusal.create
                            "a JSON document"
                            (sprintf "%s, where %s was expected" (describeAt i) expected)
                    )

        let bound (expected: string) (found: string) : unit =
            if failure.IsNone then
                boundFailure <- true
                failure <- Some(JsonRefusal.create expected found)

        /// Annotate a bound refusal raised beneath this frame; a syntax
        /// refusal keeps its offset and gains no path.
        let under (segment: string) : unit =
            match failure with
            | Some error when boundFailure -> failure <- Some(JsonRefusal.under segment error)
            | _ -> ()

        let skipWhitespace () =
            let mutable scanning = true

            while scanning && i < n do
                let c = text.[i]

                if c = ' ' || c = '\t' || c = '\n' || c = '\r' then
                    i <- i + 1
                else
                    scanning <- false

        let literal (word: string) (value: JsonValue) : JsonValue =
            let mutable k = 0

            while k < word.Length && i + k < n && text.[i + k] = word.[k] do
                k <- k + 1

            i <- i + k

            if k = word.Length then
                value
            else
                syntax (sprintf "the rest of the literal `%s`" word)
                JsonValue.Null

        let number () : JsonValue =
            let start = i
            let mutable scanning = true

            while scanning && i < n do
                let c = text.[i]

                if (c >= '0' && c <= '9') || c = '-' || c = '+' || c = '.' || c = 'e' || c = 'E' then
                    i <- i + 1
                else
                    scanning <- false

            let token = text.Substring(start, i - start)

            if JsonValue.isNumberToken token then
                JsonValue.Number token
            else
                i <- start
                syntax "a number token (RFC 8259 section 6)"
                JsonValue.Null

        /// The code unit of the `\uXXXX` escape whose `u` is at `at`, or -1.
        let escapeUnit (at: int) : int =
            if at + 4 >= n then
                -1
            else
                let a = hexDigit text.[at + 1]
                let b = hexDigit text.[at + 2]
                let c = hexDigit text.[at + 3]
                let d = hexDigit text.[at + 4]

                if a < 0 || b < 0 || c < 0 || d < 0 then
                    -1
                else
                    (a <<< 12) ||| (b <<< 8) ||| (c <<< 4) ||| d

        /// The escape at `i` (a backslash), appended to `built`; `i` moves
        /// past it.
        let escape (built: System.Text.StringBuilder) : unit =
            if i + 1 >= n then
                i <- i + 1
                syntax "an escape character"
            else
                let simple =
                    match text.[i + 1] with
                    | '"' -> '"'
                    | '\\' -> '\\'
                    | '/' -> '/'
                    | 'b' -> '\b'
                    | 'f' -> '\f'
                    | 'n' -> '\n'
                    | 'r' -> '\r'
                    | 't' -> '\t'
                    | _ -> '\000'

                if simple <> '\000' then
                    built.Append(simple) |> ignore
                    i <- i + 2
                elif text.[i + 1] = 'u' then
                    let code = escapeUnit (i + 1)

                    if code < 0 then
                        i <- i + 2
                        syntax "four hexadecimal digits after the \\u"
                    elif code >= 0xD800 && code <= 0xDBFF then
                        // A high surrogate is admitted only with the low
                        // one that completes it: a string that is not
                        // valid UTF-16 is not a value.
                        let low =
                            if i + 7 < n && text.[i + 6] = '\\' && text.[i + 7] = 'u' then
                                escapeUnit (i + 7)
                            else
                                -1

                        if low >= 0xDC00 && low <= 0xDFFF then
                            built.Append(char code).Append(char low) |> ignore
                            i <- i + 12
                        else
                            syntax "a low-surrogate escape completing the high surrogate here"
                    elif code >= 0xDC00 && code <= 0xDFFF then
                        syntax "an escape that is not an unpaired low surrogate"
                    else
                        built.Append(char code) |> ignore
                        i <- i + 6
                else
                    i <- i + 1
                    syntax "an escape character (one of \" \\ / b f n r t u)"

        /// The string literal whose opening quote is at `i`, unescaped.
        let stringLiteral () : string =
            i <- i + 1
            let mutable start = i
            let mutable built: System.Text.StringBuilder | null = null
            let mutable result: string | null = null

            while isNull result && failure.IsNone do
                if i >= n then
                    syntax "a closing quote"
                else
                    let c = text.[i]

                    if c = '"' then
                        let tail = text.Substring(start, i - start)

                        result <-
                            match built with
                            | null -> tail
                            | unescaped -> unescaped.Append(tail).ToString()

                        i <- i + 1
                    elif c = '\\' then
                        let unescaped =
                            match built with
                            | null -> System.Text.StringBuilder()
                            | unescaped -> unescaped

                        built <- unescaped
                        unescaped.Append(text.Substring(start, i - start)) |> ignore
                        escape unescaped
                        start <- i
                    elif c < ' ' then
                        syntax "an escaped control character"
                    else
                        i <- i + 1

            match result with
            | null -> ""
            | literal -> literal

        member this.Value(depth: int) : JsonValue =
            skipWhitespace ()

            if i >= n then
                syntax "a JSON value"
                JsonValue.Null
            else
                let c = text.[i]

                if c = '{' then
                    this.Object depth
                elif c = '[' then
                    this.Array depth
                elif c = '"' then
                    JsonValue.String(stringLiteral ())
                elif c = 't' then
                    literal "true" (JsonValue.Bool true)
                elif c = 'f' then
                    literal "false" (JsonValue.Bool false)
                elif c = 'n' then
                    literal "null" JsonValue.Null
                elif c = '-' || (c >= '0' && c <= '9') then
                    number ()
                else
                    syntax "a JSON value"
                    JsonValue.Null

        member this.Array(depth: int) : JsonValue =
            if depth >= maxDepth then
                bound (sprintf "nesting at most %d container(s) deep" maxDepth) "an array nested deeper"
                JsonValue.Null
            else
                i <- i + 1
                skipWhitespace ()

                if i < n && text.[i] = ']' then
                    i <- i + 1
                    JsonValue.Array [||]
                else
                    let mutable acc = []
                    let mutable count = 0
                    let mutable closed = false

                    while not closed && failure.IsNone do
                        if count >= maxMembers then
                            bound (sprintf "an array of at most %d element(s)" maxMembers) "an array with more"
                        else
                            let item = this.Value(depth + 1)

                            if failure.IsSome then
                                under (sprintf "[%d]" count)
                            else
                                acc <- item :: acc
                                count <- count + 1
                                skipWhitespace ()

                                if i < n && text.[i] = ',' then
                                    i <- i + 1
                                elif i < n && text.[i] = ']' then
                                    i <- i + 1
                                    closed <- true
                                else
                                    syntax "`,` or `]`"

                    if failure.IsSome then
                        JsonValue.Null
                    else
                        JsonValue.Array(Array.ofList (List.rev acc))

        member this.Object(depth: int) : JsonValue =
            if depth >= maxDepth then
                bound (sprintf "nesting at most %d container(s) deep" maxDepth) "an object nested deeper"
                JsonValue.Null
            else
                i <- i + 1
                skipWhitespace ()

                if i < n && text.[i] = '}' then
                    i <- i + 1
                    JsonValue.Object [||]
                else
                    let mutable acc = []
                    let mutable count = 0
                    let mutable closed = false

                    while not closed && failure.IsNone do
                        skipWhitespace ()

                        if count >= maxMembers then
                            bound (sprintf "an object of at most %d member(s)" maxMembers) "an object with more"
                        elif i >= n || text.[i] <> '"' then
                            syntax "a member name"
                        else
                            let name = stringLiteral ()
                            skipWhitespace ()

                            if failure.IsNone then
                                if i < n && text.[i] = ':' then
                                    i <- i + 1
                                    let item = this.Value(depth + 1)

                                    if failure.IsSome then
                                        under name
                                    else
                                        acc <- (name, item) :: acc
                                        count <- count + 1
                                        skipWhitespace ()

                                        if i < n && text.[i] = ',' then
                                            i <- i + 1
                                        elif i < n && text.[i] = '}' then
                                            i <- i + 1
                                            closed <- true
                                        else
                                            syntax "`,` or `}`"
                                else
                                    syntax "`:`"

                    if failure.IsSome then
                        JsonValue.Null
                    else
                        JsonValue.Object(Array.ofList (List.rev acc))

        /// The whole text as ONE value: anything but whitespace after it
        /// is a refusal.
        member this.Document() : Result<JsonValue, JsonRefusal> =
            let value = this.Value 0

            if failure.IsNone then
                skipWhitespace ()

                if i < n then
                    syntax "the end of the document"

            match failure with
            | Some error -> Error error
            | None -> Ok value

    /// Parse `text` under explicit bounds.
    let tryParseWith (maxDepth: int) (maxMembers: int) (text: string) : Result<JsonValue, JsonRefusal> =
        if isNull (box text) then
            Error(JsonRefusal.create "a JSON document" "no text")
        else
            try
                Scanner(text, maxDepth, maxMembers).Document()
            with ex ->
                // Unreachable by construction — the scan reads only below
                // the text's length and recurses at most `maxDepth` deep —
                // and kept so "total" does not rest on that argument alone.
                Error(JsonRefusal.create "a JSON document" ex.Message)

    /// Parse `text` under the default bounds.
    let tryParse (text: string) : Result<JsonValue, JsonRefusal> =
        tryParseWith DefaultMaxDepth DefaultMaxMembers text


/// Ergonomic builders over the one model, auto-opened with the namespace so
/// a provider mapper writes `jobj [ "model", jstr model; "stream", jbool true ]`.
/// Each builds a `JsonValue`; `JsonHost.serialize` writes it.
[<AutoOpen>]
module JsonBuilders =

    /// The JSON `null` literal.
    let jnull: JsonValue = JsonValue.Null

    /// A JSON boolean.
    let jbool (flag: bool) : JsonValue = JsonValue.Bool flag

    /// A JSON number from an `int`.
    let jint (n: int) : JsonValue =
        JsonValue.Number(n.ToString(CultureInfo.InvariantCulture))

    /// A JSON number from an `int64`, exactly — the builder for an id past
    /// 2^53, which `jnum` would round.
    let jint64 (n: int64) : JsonValue =
        JsonValue.Number(n.ToString(CultureInfo.InvariantCulture))

    /// A JSON number from a `decimal`, exactly as the decimal holds it — the
    /// builder for a money amount.
    let jdecimal (d: decimal) : JsonValue =
        JsonValue.Number(d.ToString(CultureInfo.InvariantCulture))

    /// A JSON number from a `float`: an integral value below 1e15 without a
    /// decimal point, any other finite value in `Fuaran.Core`'s finite float
    /// layout (the shortest round-trip digits, laid out identically on both
    /// hosts), and NaN or an infinity (which JSON has no token for) as `null`,
    /// as `JSON.stringify` does.
    let jnum (f: float) : JsonValue =
        if Double.IsNaN f || Double.IsInfinity f then
            JsonValue.Null
        elif f = floor f && abs f < 1e15 then
            JsonValue.Number(string (int64 f))
        else
            JsonValue.Number(Fuaran.Core.FloatLayout.finite f)

    /// A JSON string. `null` is the JSON `null` literal.
    let jstr (text: string) : JsonValue =
        if isNull (box text) then
            JsonValue.Null
        else
            JsonValue.String text

    /// A JSON array, in the order given.
    let jarr (items: JsonValue list) : JsonValue = JsonValue.Array(List.toArray items)

    /// A JSON object. Members serialise in the order given.
    let jobj (members: (string * JsonValue) list) : JsonValue = JsonValue.Object(List.toArray members)
