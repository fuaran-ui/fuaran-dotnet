module Fuaran.UI.AiTools.Tests.AiWireCases

// ============================================================================
//  Phase 2780 — the AI wire's parser and writer, on both pipelines.
//
//  `JsonHost.parse` reads an UNTRUSTED provider response in a server and in a
//  browser. Each case states the text it must produce, so either host strays
//  alone: the .NET suite (`AiWireTests.fs`) runs one test per case, and the
//  Fable law harness (`tests/fable-laws/AiWireLaw.fs`, which links this file)
//  runs the SAME cases under Node.
//
//  A throw is recorded as its own outcome, never as a refusal: a malformed
//  input owes a refusal VALUE.
//
//  NOTHING HERE MAY USE A CONSTRUCT FABLE CANNOT LOWER: no Expecto, no
//  reflection, no `StringComparer`. Surrogates and control characters are built
//  from their code, because a literal lone surrogate does not survive the
//  F# compiler.
// ============================================================================

open Fuaran.UI.AiWire

/// One case: its name, the outcome as text, and the text it must be.
type Case =
    { Name: string
      Run: unit -> string
      Expected: string }

/// The outcome of a refused input. No JSON text spells it.
let private refused = "<refused>"

let private case name expected run =
    { Name = name
      Run = run
      Expected = expected }

let private c (code: int) = string (char code)

/// Parse then serialize: the text a value carries through the model.
let private roundTrip (text: string) : string =
    match JsonHost.parse text with
    | Some value -> JsonHost.serialize value
    | None -> refused

// ─── Numbers keep the digits they were written with ─────────────────────────
//
//  Each text sits at or past a boundary a double cannot hold.

let private numberRoundTrips: Case list =
    [ "2^53 + 1", "9007199254740993"
      "-(2^53 + 1)", "-9007199254740993"
      "int64 max", "9223372036854775807"
      "int64 min", "-9223372036854775808"
      "uint64 max", "18446744073709551615"
      "0.1 to thirty places", "0.100000000000000000000000000000"
      "pi to thirty places", "3.141592653589793238462643383279"
      "thirty-digit integer", "123456789012345678901234567890"
      "exponent past a double", "1e400"
      "exponent below a double", "1e-400"
      "integral in value, not in form", "1.0"
      "negative zero", "-0"
      "upper-case exponent", "1E+20"
      "money in a tool call",
      "{\"amount\":12345678901234567.89,\"id\":9007199254740993,\"rate\":0.100000000000000000000000000000}" ]
    |> List.map (fun (name, text) -> case ("round trip: " + name) text (fun () -> roundTrip text))

// ─── What a reader must see of a well-formed document ───────────────────────

let private structureRoundTrips: Case list =
    [ "array-index keys keep wire order", "{\"b\":1,\"10\":2,\"2\":3}", "{\"b\":1,\"10\":2,\"2\":3}"
      "a duplicate key stays visible", "{\"Ok\":1,\"Ok\":2}", "{\"Ok\":1,\"Ok\":2}"
      "literals, empty containers and the four whitespace characters",
      " \t\r\n{ \"t\" : true , \"f\":false,\"n\":null,\"a\":[ ],\"o\":{ } } \n",
      "{\"t\":true,\"f\":false,\"n\":null,\"a\":[],\"o\":{}}"
      "every escape", "\"a\\\"b\\\\c\\/d\\b\\f\\n\\r\\t\"", "\"a\\\"b\\\\c/d\\b\\f\\n\\r\\t\""
      "a \\u escape in either case", "\"\\u00e9\\u00C9\"", "\"" + c 0xE9 + c 0xC9 + "\""
      "an escaped surrogate pair", "\"\\uD83D\\uDE00\"", "\"" + c 0xD83D + c 0xDE00 + "\""
      "sixty-four nested containers",
      String.replicate 64 "[" + String.replicate 64 "]",
      String.replicate 64 "[" + String.replicate 64 "]" ]
    |> List.map (fun (name, text, expected) -> case ("read: " + name) expected (fun () -> roundTrip text))

// ─── Malformed input is a refusal, never a throw ────────────────────────────

let private malformed: Case list =
    [ "an empty text", ""
      "whitespace alone", "  "
      "a byte-order mark", c 0xFEFF + "[1]"
      "trailing content", "{\"a\":1}x"
      "two documents", "1 2"
      "an unterminated string", "\"abc"
      "an object with no close", "{\"a\":1"
      "an object cut after its colon", "{\"a\":"
      "an array cut after its comma", "[1,2,"
      "a truncated literal", "tru"
      "a misspelt literal", "nulL"
      "a trailing comma in an array", "[1,]"
      "a trailing comma in an object", "{\"a\":1,}"
      "a missing comma", "[1 2]"
      "a missing colon", "{\"a\" 1}"
      "an unquoted member name", "{a:1}"
      "a single-quoted string", "'a'"
      "a comment", "[1 /* c */]"
      "a mismatched close", "[1}"
      "a vertical tab as whitespace", c 0x0B + "1"
      "a leading plus", "+1"
      "a leading zero", "01"
      "a bare minus", "-"
      "a bare fraction point", "1."
      "a leading fraction point", ".5"
      "an exponent with no digits", "1e"
      "a signed exponent with no digits", "1e+"
      "two fraction points", "1.2.3"
      "a hexadecimal number", "0x10"
      "NaN", "NaN"
      "Infinity", "-Infinity"
      "a raw tab inside a string", "\"a\tb\""
      "a raw NUL inside a string", "\"a" + c 0 + "b\""
      "an unknown escape", "\"\\x\""
      "a NUL escape letter", "\"\\" + c 0 + "\""
      "an escape at the end of the text", "\"\\"
      "a \\u escape cut short", "\"\\u12"
      "a \\u escape closed early", "\"\\u12\""
      "a \\u escape with a non-digit", "\"\\u12G4\""
      "a lone high-surrogate escape", "\"\\uD800x\""
      "a high-surrogate escape at the end", "\"\\uD800"
      "a high surrogate followed by another", "\"\\uD800\\uD800\""
      "a high surrogate followed by a plain escape", "\"\\uD800\\u0041\""
      "a lone low-surrogate escape", "\"\\uDC00\""
      "a lone surrogate in a member name", "{\"\\uD800\":1}"
      "sixty-five nested arrays", String.replicate 65 "[" + String.replicate 65 "]"
      "sixty-five nested objects", String.replicate 65 "{\"a\":" + "1" + String.replicate 65 "}"
      "a hundred thousand open arrays", String.replicate 100000 "["
      "a hundred thousand open objects", String.replicate 100000 "{\"a\":" ]
    |> List.map (fun (name, text) -> case ("refuse: " + name) refused (fun () -> roundTrip text))

/// A document using every construct. Each proper prefix is a distinct truncation, and none is JSON.
let private everyConstruct =
    "{\"a\":[1,-2.5e+3,true,false,null],\"b\\n\\u0041\\uD83D\\uDE00\":{\"c\":\"x\"}}"

let private truncations: Case =
    case "refuse: every proper prefix of a document" "" (fun () ->
        [ for length in 0 .. everyConstruct.Length - 1 do
              if roundTrip (everyConstruct.Substring(0, length)) <> refused then
                  string length ]
        |> String.concat ",")

// ─── Why a text was refused ─────────────────────────────────────────────────

let private explain (result: Result<JsonValue, JsonRefusal>) : string =
    match result with
    | Ok _ -> "<read>"
    | Error refusal -> String.concat "/" refusal.Path + "|" + refusal.Expected + "|" + refusal.Found

let private refusals: Case list =
    [ "a syntax refusal carries its offset and no path",
      "|a JSON document|`}` at offset 10, where a JSON value was expected",
      (fun () -> JsonText.tryParse "{\"a\":[1,2,}")
      "a control character is named, never echoed",
      "|a JSON document|control character U+0009 at offset 2, where an escaped control character was expected",
      (fun () -> JsonText.tryParse "\"a\tb\"")
      "a truncated text names its end",
      "|a JSON document|the end of the text at offset 4, where a closing quote was expected",
      (fun () -> JsonText.tryParse "\"abc")
      "a container past the width bound is refused at its path",
      "rows/[1]|an array of at most 3 element(s)|an array with more",
      (fun () -> JsonText.tryParseWith 64 3 "{\"rows\":[[1],[1,2,3,4]]}")
      "an object past the width bound is refused at its path",
      "[0]|an object of at most 1 member(s)|an object with more",
      (fun () -> JsonText.tryParseWith 64 1 "[{\"a\":1,\"b\":2}]")
      "nesting past the depth bound is refused at its path",
      "a/b|nesting at most 2 container(s) deep|an object nested deeper",
      (fun () -> JsonText.tryParseWith 2 100 "{\"a\":{\"b\":{\"c\":1}}}") ]
    |> List.map (fun (name, expected, run) -> case ("refusal: " + name) expected (fun () -> explain (run ())))

// ─── The numeric readers ────────────────────────────────────────────────────

let private none = "none"

let private shown (render: 'T -> string) (value: 'T option) : string =
    value |> Option.map render |> Option.defaultValue none

/// Every reader's answer over one text, as `int int64 decimal`.
let private exactReads (text: string) : string =
    match JsonHost.parse text with
    | None -> refused
    | Some value ->
        [ shown (fun (n: int) -> string n) (JsonValue.asInt value)
          shown (fun (n: int64) -> string n) (JsonValue.asInt64 value)
          shown (fun (d: decimal) -> string d) (JsonValue.asDecimal value) ]
        |> String.concat " "

let private readerCases: Case list =
    [ "a count", "42", "42 42 42"
      "past Int32", "2147483648", "none 2147483648 2147483648"
      "2^53 + 1", "9007199254740993", "none 9007199254740993 9007199254740993"
      "int64 max", "9223372036854775807", "none 9223372036854775807 9223372036854775807"
      "past int64", "9223372036854775808", "none none 9223372036854775808"
      "a money amount", "12345678901234567.89", "none none 12345678901234567.89"
      "a count written with a fraction", "7.0", "7 7 7.0"
      "a count written with an exponent", "1e3", "1000 1000 1000"
      "a fraction", "1.5", "none none 1.5"
      "past decimal", "79228162514264337593543950336", "none none none"
      "past every host type", "1e400", "none none none"
      "an exponent no reader can expand", "1e999999999", "none none none" ]
    |> List.map (fun (name, text, expected) -> case ("exact readers: " + name) expected (fun () -> exactReads text))

/// The same readers with a decimal zero shown as `0`: the zeros it was written with are layout, and the
/// hosts keep different numbers of them.
let private exactValues (text: string) : string =
    match JsonHost.parse text with
    | None -> refused
    | Some value ->
        [ shown (fun (n: int) -> string n) (JsonValue.asInt value)
          shown (fun (n: int64) -> string n) (JsonValue.asInt64 value)
          shown (fun (d: decimal) -> if d = 0m then "0" else string d) (JsonValue.asDecimal value) ]
        |> String.concat " "

let private zeros (count: int) = String.replicate count "0"

/// A decimal has a smallest step, 1e-28. No exact reader answers zero for a number below it, and a zero is
/// zero however it was written.
let private scaleCases: Case list =
    [ "a tiny exponent", "1e-400", "none none none"
      "a tiny negative exponent", "-1e-400", "none none none"
      "an exponent past Int32", "1e-99999999999", "none none none"
      "an exponent past Int64", "1e-" + String.replicate 30 "9", "none none none"
      "a large exponent past Int64", "1e" + String.replicate 30 "9", "none none none"
      "a long fraction", "0." + zeros 31 + "1", "none none none"
      "a long negative fraction", "-0." + zeros 31 + "1", "none none none"
      "a thousand-place fraction", "0." + zeros 1000 + "1", "none none none"
      "half the smallest step", "5e-29", "none none none"
      "just under the smallest step", "9.9e-29", "none none none"
      "the smallest step", "1e-28", "none none 0.0000000000000000000000000001"
      "the smallest negative step", "-1e-28", "none none -0.0000000000000000000000000001"
      "the smallest step written out", "0." + zeros 27 + "1", "none none 0.0000000000000000000000000001"
      "a zero with a tiny exponent", "0e-400", "0 0 0"
      "a negative zero with a tiny exponent", "-0e-400", "0 0 0"
      "a zero with a large exponent", "0e400", "0 0 0"
      "a zero with an exponent past Int64", "0e" + String.replicate 30 "9", "0 0 0"
      "a zero with a fraction", "0.000", "0 0 0"
      "a negative zero with a fraction", "-0.0", "0 0 0"
      "a zero to forty places", "0." + zeros 40, "0 0 0"
      "a zero to a thousand places", "0." + zeros 1000, "0 0 0" ]
    |> List.map (fun (name, text, expected) -> case ("exact readers: " + name) expected (fun () -> exactValues text))

/// The integer readers decide whether a number is whole from its digits, not from a decimal that has
/// rounded them away. As `int int64`.
let private wholeCases: Case list =
    [ "just over one", "1." + zeros 31 + "1", "none none"
      "just over nine, at a decimal's last place", "9." + zeros 27 + "1", "none none"
      "just under one", "0." + String.replicate 31 "9", "none none"
      "just past int64 max", "9223372036854775807.00000000000001", "none none"
      "seven to forty places", "7." + zeros 40, "7 7"
      "a negative exponent", "1200e-2", "12 12"
      "leading zeros in the exponent", "12e0000000000000000000002", "1200 1200"
      "int64 max with a fraction", "9223372036854775807.0", "none 9223372036854775807"
      "int64 min with a fraction", "-9223372036854775808.0", "none -9223372036854775808"
      "one past int64 min", "-9223372036854775809.0", "none none"
      "the largest power of ten", "1e18", "none 1000000000000000000"
      "the next power of ten", "1e19", "none none" ]
    |> List.map (fun (name, text, expected) ->
        case ("whole numbers: " + name) expected (fun () ->
            match JsonHost.parse text with
            | None -> refused
            | Some value ->
                shown (fun (n: int) -> string n) (JsonValue.asInt value)
                + " "
                + shown (fun (n: int64) -> string n) (JsonValue.asInt64 value)))

/// A decimal with the zeros its layout ends in dropped: the hosts keep different numbers of them.
let private plain (d: decimal) : string =
    let written = string d

    if d = 0m then
        "0"
    elif written.Contains "." then
        written.TrimEnd('0').TrimEnd('.')
    else
        written

/// Every exact reader over one number, by value.
let private exactNumbers (text: string) : string =
    match JsonHost.parse text with
    | None -> refused
    | Some value ->
        [ shown (fun (n: int) -> string n) (JsonValue.asInt value)
          shown (fun (n: int64) -> string n) (JsonValue.asInt64 value)
          shown plain (JsonValue.asDecimal value) ]
        |> String.concat " "

/// One number however it is laid out, and the last number each side of a limit.
let private layoutCases: Case list =
    [ "a count to forty places", "7." + zeros 40, "7 7 7"
      "a negative count with a negative upper-case exponent", "-1200E-2", "-12 -12 -12"
      "a count with a signed, padded exponent", "12e+0001", "120 120 120"
      "a count whose point the exponent moves", "0." + zeros 30 + "5e31", "5 5 5"
      "a fraction with an exponent", "25e-2", "none none 0.25"
      "int64 max with a fraction", "9223372036854775807.0", "none 9223372036854775807 9223372036854775807"
      "int64 min with a fraction", "-9223372036854775808.0", "none -9223372036854775808 -9223372036854775808"
      "one past int64 max with a fraction", "9223372036854775808.0", "none none 9223372036854775808"
      "one past int64 min with a fraction", "-9223372036854775809.0", "none none -9223372036854775809"
      "ten to the 18", "1e18", "none 1000000000000000000 1000000000000000000"
      "ten to the 19", "1e19", "none none 10000000000000000000"
      "decimal max", "79228162514264337593543950335", "none none 79228162514264337593543950335"
      "one past decimal min", "-79228162514264337593543950336", "none none none"
      "ten to the 29", "1e29", "none none none"
      "a digit after 29 zeros", "0." + zeros 29 + "1", "none none none"
      "zero", "0", "0 0 0"
      "negative zero", "-0", "0 0 0"
      "a zero with an exponent no reader can expand", "0e999999999", "0 0 0"
      "a zero with a fraction and an exponent past Int64", "0.0e99999999999999999999", "0 0 0" ]
    |> List.map (fun (name, text, expected) -> case ("exact numbers: " + name) expected (fun () -> exactNumbers text))

/// A decimal's layout as it prints. A token of up to 28 characters keeps the zeros it was written with, and a
/// longer one prints its digits alone, on both hosts.
let private printedCases: Case list =
    [ "a short amount", "7.50", "none none 7.50"
      "a short fraction", "0.050", "none none 0.050"
      "a short count with an exponent", "1200e-2", "12 12 12.00"
      "a short zero", "0.000", "0 0 0.000"
      "the longest token kept as written", "7." + zeros 26, "7 7 7." + zeros 26
      "the shortest token reduced to its digits", "7." + zeros 27, "7 7 7"
      "a long count", "7." + zeros 40, "7 7 7"
      "a long negative amount", "-12.5" + zeros 40, "none none -12.5"
      "a long zero", "0." + zeros 40, "0 0 0" ]
    |> List.map (fun (name, text, expected) -> case ("printed decimal: " + name) expected (fun () -> exactReads text))

/// A decimal read, written back through the writer and read again: how it printed each time, about the text
/// that was written.
let private writtenBack (text: string) : string =
    let read text =
        JsonHost.parse text |> Option.bind JsonValue.asDecimal

    match read text with
    | None -> none
    | Some first ->
        let written = JsonHost.serialize (jdecimal first)

        string first
        + " "
        + written
        + " "
        + shown (fun (d: decimal) -> string d) (read written)

/// A small negative number keeps its sign through a read and a write, and a negative zero is a zero.
let private signCases: Case list =
    [ "a small negative amount", "-0.05", "-0.05 -0.05 -0.05"
      "a small negative amount that ends in a zero", "-0.050", "-0.050 -0.050 -0.050"
      "a small negative amount with an exponent", "-0.5e-1", "-0.05 -0.05 -0.05"
      "a negative amount as digits and an exponent", "-5e-2", "-0.05 -0.05 -0.05"
      "the longest small negative token kept as written",
      "-0." + zeros 24 + "1",
      String.concat " " (List.replicate 3 ("-0." + zeros 24 + "1"))
      "a long small negative amount", "-0.05" + zeros 40, "-0.05 -0.05 -0.05"
      "a small positive amount", "0.050", "0.050 0.050 0.050"
      "negative zero", "-0", "0 0 0"
      "negative zero with a fraction", "-0.0", "0.0 0.0 0.0"
      "negative zero with an exponent", "-0e5", "0 0 0" ]
    |> List.map (fun (name, text, expected) -> case ("written back: " + name) expected (fun () -> writtenBack text))

/// A decimal as read, then rounded to 0, 2 and 6 places, truncated, floored and ceiled.
let private roundings (text: string) : string =
    match JsonHost.parse text |> Option.bind JsonValue.asDecimal with
    | None -> none
    | Some d ->
        [ d
          System.Math.Round(d, 0)
          System.Math.Round(d, 2)
          System.Math.Round(d, 6)
          truncate d
          floor d
          ceil d ]
        |> List.map plain
        |> String.concat " "

/// A small decimal that was read rounds as the same number from arithmetic does.
let private roundingCases: Case list =
    [ "a small amount", "0.055", "0.055 0 0.06 0.055 0 0 1"
      "a small amount that ends in a zero", "0.0550", "0.055 0 0.06 0.055 0 0 1"
      "a small negative amount", "-0.055", "-0.055 0 -0.06 -0.055 0 -1 0"
      "a small negative amount that ends in a zero", "-0.0550", "-0.055 0 -0.06 -0.055 0 -1 0"
      "an amount below half a unit", "0.06", "0.06 0 0.06 0.06 0 0 1"
      "an amount below every place", "0.0000004", "0.0000004 0 0 0 0 0 1"
      "a small amount with an exponent", "0.572e-5", "0.00000572 0 0 0.000006 0 0 1"
      "an amount above one", "1.055", "1.055 1 1.06 1.055 1 1 2" ]
    |> List.map (fun (name, text, expected) -> case ("rounded: " + name) expected (fun () -> roundings text))

/// A number is read in time linear in its length. A reader that is quadratic in a run of zeros takes hours
/// over this one, so a run that stops here has found that defect.
let private longRun: Case =
    case "exact readers: a digit after four million zeros" "none none none" (fun () ->
        exactReads ("0." + String.replicate 4000 (zeros 1000) + "1"))

/// `asFloat` rounds to the nearest double, which past a double's range is an infinity.
let private floatCases: Case list =
    [ "a fraction", "0.1", "0.1"
      "2^53 + 1 rounds", "9007199254740993", "9007199254740992"
      "a tiny value", "1e-7", "1E-07"
      "a value below a double underflows to zero", "1e-400", "0"
      "past a double", "1e400", "Infinity"
      "past a negative double", "-1e400", "-Infinity" ]
    |> List.map (fun (name, text, expected) ->
        case ("asFloat: " + name) expected (fun () ->
            match JsonHost.parse text |> Option.bind JsonValue.asFloat with
            | None -> none
            | Some f when f = infinity -> "Infinity"
            | Some f when f = -infinity -> "-Infinity"
            | Some f -> JsonHost.serialize (jnum f)))

// ─── Navigation is total ────────────────────────────────────────────────────

/// Forty members, past the width at which .NET reads a name through its index, with one name twice.
let private wide: JsonValue =
    jobj [ for i in 0..39 -> (if i = 38 then "k5" else "k" + string i), jint i ]

let private navigation: Case list =
    let int = Option.bind JsonValue.asInt >> shown (fun (n: int) -> string n)
    let array = jarr [ jstr "a"; jstr "b" ]

    [ "a member of a narrow object", "36", (fun () -> jobj [ "age", jint 36 ] |> JsonValue.tryMember "age" |> int)
      "the last member of a wide object", "39", (fun () -> wide |> JsonValue.tryMember "k39" |> int)
      "a duplicated name reads its first member", "5", (fun () -> wide |> JsonValue.tryMember "k5" |> int)
      "a name a wide object lacks", none, (fun () -> wide |> JsonValue.tryMember "k38" |> int)
      "a member of a value that is no object", none, (fun () -> array |> JsonValue.tryMember "k" |> int)
      "an item in range", "b", (fun () -> array |> JsonValue.tryItem 1 |> Option.bind JsonValue.asString |> shown id)
      "an item past the end",
      none,
      (fun () -> array |> JsonValue.tryItem 2 |> Option.bind JsonValue.asString |> shown id)
      "a negative index", none, (fun () -> array |> JsonValue.tryItem -1 |> Option.bind JsonValue.asString |> shown id)
      "a reader of the wrong kind",
      "none none none none none",
      (fun () ->
          [ JsonValue.asString (jint 1) |> shown id
            JsonValue.asInt (jstr "1") |> shown (fun (n: int) -> string n)
            JsonValue.asBool jnull |> shown (fun b -> if b then "true" else "false")
            JsonValue.asArray (jobj []) |> shown (fun items -> string items.Length)
            JsonValue.asObject (jarr []) |> shown (fun members -> string members.Length) ]
          |> String.concat " ") ]
    |> List.map (fun (name, expected, run) -> case ("navigate: " + name) expected run)

// ─── The writer ─────────────────────────────────────────────────────────────

/// Numbers a double holds exactly keep the bytes the float-backed writer gave them.
let private built: Case list =
    [ "int32 max", jint 2147483647, "2147483647"
      "int32 min", jint -2147483648, "-2147483648"
      "zero", jint 0, "0"
      "integral float", jnum 42.0, "42"
      "negative integral float", jnum -7.0, "-7"
      "largest integral below 1e15", jnum 999999999999999.0, "999999999999999"
      "half", jnum 0.5, "0.5"
      "negative fraction", jnum -2.25, "-2.25"
      "shortest round-trip of 0.1", jnum 0.1, "0.1"
      "NaN", jnum nan, "null"
      "a negative infinity", jnum -infinity, "null"
      "an id past 2^53", jint64 9007199254740993L, "9007199254740993"
      "int64 min", jint64 System.Int64.MinValue, "-9223372036854775808"
      "a decimal keeps its scale", jdecimal 0.10m, "0.10"
      "a money amount", jdecimal 12345678901234567.89m, "12345678901234567.89"
      "empty containers", jarr [ jarr []; jobj [] ], "[[],{}]"
      "members keep build order", jobj [ "z", jint 1; "a", jbool true; "m", jnull ], "{\"z\":1,\"a\":true,\"m\":null}" ]
    |> List.map (fun (name, value, expected) -> case ("write: " + name) expected (fun () -> JsonHost.serialize value))

let private strings: Case list =
    [ "empty", "", ""
      "clean", "hello, world", "hello, world"
      "escape first", "\"abc", "\\\"abc"
      "escape last", "abc\\", "abc\\\\"
      "escape only", "\n", "\\n"
      "runs between escapes", "ab\"cd\\ef\ngh", "ab\\\"cd\\\\ef\\ngh"
      "adjacent escapes", "\"\"\\\\", "\\\"\\\"\\\\\\\\"
      "short forms", c 8 + c 12 + c 10 + c 13 + c 9, "\\b\\f\\n\\r\\t"
      "other controls", c 0 + "x" + c 1 + c 31, "\\u0000x\\u0001\\u001f"
      "non-ASCII passes through", "caf" + c 0xE9 + " " + c 0x2615, "caf" + c 0xE9 + " " + c 0x2615
      "a surrogate pair passes through", "a" + c 0xD83D + c 0xDE00 + "b", "a" + c 0xD83D + c 0xDE00 + "b"
      "a raw lone high surrogate passes through", "a" + c 0xD800 + "b", "a" + c 0xD800 + "b"
      "a raw lone low surrogate at the end", "a" + c 0xDC00, "a" + c 0xDC00
      "delete is not a control", "a" + c 0x7F, "a" + c 0x7F ]
    |> List.collect (fun (name, text, escaped) ->
        let literal = "\"" + escaped + "\""

        [ case ("string: " + name) literal (fun () -> JsonHost.serialize (jstr text))
          case ("escape: " + name) escaped (fun () -> JsonHost.escape text)
          case ("string round trip: " + name) literal (fun () -> roundTrip literal) ])

let cases: Case list =
    numberRoundTrips
    @ structureRoundTrips
    @ malformed
    @ [ truncations ]
    @ refusals
    @ readerCases
    @ scaleCases
    @ wholeCases
    @ layoutCases
    @ printedCases
    @ signCases
    @ roundingCases
    @ [ longRun ]
    @ floatCases
    @ navigation
    @ built
    @ strings

/// The case's outcome, a throw recorded as one.
let outcome (case: Case) : string =
    try
        case.Run()
    with ex ->
        "<threw: " + ex.Message + ">"

/// The name of every case whose outcome is not the one it states.
let refutations () : string list =
    cases
    |> List.filter (fun case -> outcome case <> case.Expected)
    |> List.map _.Name
