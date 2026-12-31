module Fuaran.UI.AiTools.Tests.AiWireTests

// Phase 2780 — the AI wire's parser and writer on .NET. The cases are shared with the Fable law
// harness (`AiWireCases.fs`); the differential against System.Text.Json runs here alone.

open System
open System.Numerics
open System.Text.Json
open Expecto
open Fuaran.UI.AiWire

/// What System.Text.Json reads the text as, in this package's model, or `None` where it refuses.
let private oracle (text: string) : JsonValue option =
    let rec read (element: JsonElement) : JsonValue =
        match element.ValueKind with
        | JsonValueKind.True -> JsonValue.Bool true
        | JsonValueKind.False -> JsonValue.Bool false
        | JsonValueKind.Number -> JsonValue.Number(element.GetRawText())
        | JsonValueKind.String -> jstr (string (element.GetString()))
        | JsonValueKind.Array -> JsonValue.Array [| for item in element.EnumerateArray() -> read item |]
        | JsonValueKind.Object ->
            JsonValue.Object [| for member' in element.EnumerateObject() -> member'.Name, read member'.Value |]
        | _ -> JsonValue.Null

    try
        use document = JsonDocument.Parse text
        Some(read document.RootElement)
    with
    | :? JsonException
    | :? InvalidOperationException -> None

/// Seeds covering the grammar. A mutation of one lands near a syntax edge, where random text rarely does.
let private seeds =
    [| "{\"a\":[1,-2.5e+3,true,false,null],\"b\":{\"c\":\"x\"}}"
       "[0,-0,1.0,1E-7,9007199254740993,0.10000000000000000555]"
       "[\"\\u00e9\\uD83D\\uDE00\",\"\\\"\\\\\\/\\b\\f\\n\\r\\t\"]"
       " { \"k\" : [ ] , \"k\" : { } } " |]

let private alphabet = "{}[]\":,.-+eE0123456789tfnrul \\/bDdCc\t\n"

let private mutate (random: Random) (text: string) : string =
    let at = random.Next(0, text.Length)
    let ch = string alphabet[random.Next alphabet.Length]

    match random.Next 4 with
    | 0 -> text.Remove(at, 1)
    | 1 -> text.Insert(at, ch)
    | 2 -> text.Remove(at, 1).Insert(at, ch)
    | _ -> text.Substring(0, at)

/// A number token around the exact readers' limits: runs of zeros, of nines and of digits, about a point
/// and an exponent.
let private numberToken (random: Random) : string =
    let run () =
        let length = random.Next(1, 36)

        match random.Next 3 with
        | 0 -> String('0', length)
        | 1 -> String('9', length)
        | _ -> String.init length (fun _ -> string (random.Next 10))

    let whole = run().TrimStart '0'

    (if random.Next 3 = 0 then "-" else "")
    + (if whole = "" then "0" else whole)
    + (if random.Next 4 = 0 then "" else "." + run () + run ())
    + (if random.Next 2 = 0 then
           ""
       else
           "e" + string (random.Next(-70, 40)))

/// The token's exact value as a whole number of 1e-200ths, which is finer than any `numberToken` writes.
let private exact (token: string) : BigInteger =
    let parts = token.Split 'e'
    let point = parts[0].IndexOf '.'
    let places = if point < 0 then 0 else parts[0].Length - point - 1
    let exponent = if parts.Length = 1 then 0 else int parts[1]

    BigInteger.Parse(parts[0].Replace(".", ""))
    * BigInteger.Pow(BigInteger 10, 200 + exponent - places)

[<Tests>]
let tests =
    testList
        "Phase 2780 — the AI wire keeps a number's digits and refuses malformed input"
        [ for case in AiWireCases.cases do
              test case.Name { Expect.equal (AiWireCases.outcome case) case.Expected "the stated outcome" }

          test "every mutated text reads as System.Text.Json reads it, or is refused by both" {
              let random = Random 2780
              let mutable accepted = 0
              let mutable refused = 0

              for _ in 1..40000 do
                  let mutable text = seeds[random.Next seeds.Length]

                  for _ in 0 .. random.Next 3 do
                      if text.Length > 0 then
                          text <- mutate random text

                  let expected = oracle text

                  if expected.IsSome then
                      accepted <- accepted + 1
                  else
                      refused <- refused + 1

                  Expect.equal (JsonHost.parse text) expected text

              // Both arms must be reached, or the differential says nothing about one of them.
              Expect.isGreaterThan accepted 2000 "texts both read"
              Expect.isGreaterThan refused 2000 "texts both refuse"
          }

          test "the exact readers agree with exact arithmetic over every token" {
              let random = Random 2780
              let one = BigInteger.Pow(BigInteger 10, 200)
              let step = BigInteger.Pow(BigInteger 10, 172)
              let limit = BigInteger Decimal.MaxValue * one + one / BigInteger 2
              let mutable whole = 0
              let mutable belowStep = 0

              for _ in 1..40000 do
                  let token = numberToken random
                  let value = exact token
                  let number = JsonValue.Number token

                  let expected =
                      if
                          (value % one).IsZero
                          && value / one >= BigInteger Int64.MinValue
                          && value / one <= BigInteger Int64.MaxValue
                      then
                          Some(int64 (value / one))
                      else
                          None

                  let small = not value.IsZero && BigInteger.Abs value < step

                  if expected.IsSome then
                      whole <- whole + 1

                  if small then
                      belowStep <- belowStep + 1

                  Expect.equal (JsonValue.asInt64 number) expected ("asInt64 " + token)

                  match JsonValue.asDecimal number with
                  | None -> Expect.isTrue (small || BigInteger.Abs value >= limit) ("asDecimal refused " + token)
                  | Some d ->
                      Expect.isFalse (small || BigInteger.Abs value >= limit) ("asDecimal read " + token)
                      Expect.equal (d = 0m) value.IsZero ("asDecimal is zero only for a zero: " + token)

              Expect.isGreaterThan whole 1000 "tokens with a whole value"
              Expect.isGreaterThan belowStep 1000 "tokens below a decimal's step"
          }

          test "a null text is a refusal, and escapes to nothing" {
              let absent: string = Unchecked.defaultof<string>
              Expect.isNone (JsonHost.parse absent) "parse"
              Expect.isError (JsonText.tryParse absent) "tryParse"
              Expect.equal (JsonHost.escape absent) "" "escape"
              Expect.equal (jstr absent) JsonValue.Null "jstr"
          } ]
