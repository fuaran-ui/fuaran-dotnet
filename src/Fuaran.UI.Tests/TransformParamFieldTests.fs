module Fuaran.UI.Tests.TransformParamField

// ============================================================================
//  Phase 3255 (D93) — a parameter takes one member of its source's value, and a
//  range control keeps one pair with the ends a reader has given.
//
//  The corpus family `transform-params/` says what `field` takes; every codec host
//  runs it. The rest is this host's own: the pair a control stores and shows, its
//  record in the store, and the walks, which name the source's key and nothing else.
// ============================================================================

open System.IO
open System.Text.Json
open Expecto
open Fuaran.Core
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer

let private vectors () : JsonElement list option =
    Fuaran.Tests.CorpusRoot.tryFind ()
    |> Option.map (fun r -> Path.Combine(r, "transform-params", "transform-params-vectors.json"))
    |> Option.filter File.Exists
    |> Option.map (fun path ->
        use doc = JsonDocument.Parse(File.ReadAllText path)
        [ for v in doc.RootElement.GetProperty("vectors").EnumerateArray() -> v.Clone() ])

let private nn (v: 'T) : obj = box v |> Unchecked.nonNull

/// A store value as the server store holds it: maps, lists and scalars.
let rec private stored (e: JsonElement) : obj =
    match e.ValueKind with
    | JsonValueKind.Object -> nn (Map.ofList [ for p in e.EnumerateObject() -> p.Name, stored p.Value ])
    | JsonValueKind.Array -> nn [ for x in e.EnumerateArray() -> stored x ]
    | JsonValueKind.String -> nn (nonNull (e.GetString()))
    | JsonValueKind.Number -> nn (e.GetDouble())
    | JsonValueKind.True -> nn true
    | JsonValueKind.False -> nn false
    | _ -> Unchecked.defaultof<obj>

let private storeOf (v: JsonElement) (name: string) : Map<string, obj> =
    match v.TryGetProperty name with
    | true, entries -> Map.ofList [ for p in entries.EnumerateObject() -> p.Name, stored p.Value ]
    | _ -> Map.empty

let private decoded (input: string) : Node<obj> =
    match Fuaran.UI.Ops.JsonDecode.decodeNodeObj input with
    | Ok node -> node
    | Error e -> failtestf "refused %s at %s" e.Code e.Path

let private words (resolution: BindingResolver.Resolution<'T>) (read: 'T -> string) : string =
    match resolution with
    | BindingResolver.Resolved v -> read v
    | BindingResolver.NotResolved -> "unresolved"
    | BindingResolver.Errored m -> "error " + m
    | BindingResolver.I18nUnresolved k -> "i18n " + k

let private resolved (sources: BindingResolver.BindingSources) (node: Node<obj>) : string =
    match node.Kind with
    | NodeKind.DataGrid g ->
        words (BindingResolver.resolve sources g.Source) (fun rows ->
            rows |> Seq.map (fun row -> string (Map.find "day" row)) |> String.concat " ")
    | NodeKind.Metric m -> words (BindingResolver.resolve sources m.Value) string
    | other -> failtestf "no binding to resolve in %A" other

let private check (v: JsonElement) : string option =
    let got =
        decoded (v.GetProperty("input").GetString() |> nonNull)
        |> resolved
            { BindingResolver.empty with
                State = storeOf v "state"
                Filters = storeOf v "filters" }

    let expected = v.GetProperty "expected"

    let want, holds =
        match expected.EnumerateObject() |> Seq.head with
        | p when p.Name = "days" ->
            let days =
                p.Value.EnumerateArray()
                |> Seq.map (fun d -> nonNull (d.GetString()))
                |> String.concat " "

            days, got = days
        | p when p.Name = "value" -> string (p.Value.GetDouble()), got = string (p.Value.GetDouble())
        | p ->
            let error = p.Value.GetString() |> nonNull
            "error " + error, got.StartsWith "error " && got.Contains error

    if holds then
        None
    else
        Some(sprintf "%s: %s, not %s" (v.GetProperty("id").GetString() |> nonNull) got want)

let private gridOver (param: string) : string =
    sprintf
        """{"id":"g","kind":{"$type":"DataGrid","columns":[],"rowKey":"<closure>","source":{"$type":"Transform","params":[%s],"pipeline":[{"$type":"filter","pred":{"$type":"binary","left":{"$type":"col","name":"day"},"op":"ge","right":{"$type":"param","name":"since"}}}],"source":{"columns":{"day":{"validity":[true,true],"values":["2026-01-01","2026-01-05"]}},"schema":[{"name":"day","type":"string"}]}}}}"""
        param

let private since =
    """{"field":"from","from":{"$type":"State","key":"range"},"name":"since"}"""

let private daysUnder (value: obj) : string =
    decoded (gridOver since)
    |> resolved
        { BindingResolver.empty with
            State = Map.ofList [ "range", value ] }

let private dates (from: string) (till: string) : DateTimeRangePair = { From = from; To = till }

[<Tests>]
let tests =
    testList
        "Phase 3255 - a parameter's field"
        [ test "the corpus vectors resolve as they say" {
              match vectors () with
              | None -> skiptest Fuaran.Tests.CorpusRoot.AbsentSkipReason
              | Some vs ->
                  Expect.isNonEmpty vs "the transform-params family holds no vectors"
                  let failures = vs |> List.choose check
                  Expect.isEmpty failures (String.concat "\n" failures)
          }

          test "it is written back, and a document without one has the bytes it had" {
              for param in [ since; """{"from":{"$type":"State","key":"range"},"name":"since"}""" ] do
                  let document = gridOver param

                  Expect.equal
                      (Fuaran.UI.OpStream.Abstractions.CanonicalJson.encodeNode (decoded document))
                      document
                      "a round trip"
          }

          test "a name that is empty, or no text, is refused where it stands" {
              for bad in [ "\"\""; "3"; "[\"from\"]" ] do
                  let document =
                      gridOver (sprintf """{"field":%s,"from":{"$type":"State","key":"range"},"name":"since"}""" bad)

                  match Fuaran.UI.Ops.JsonDecode.decodeNodeObj document with
                  | Ok _ -> failtestf "%s was taken" bad
                  | Error e ->
                      Expect.equal e.Code "WRONG_TYPE" bad
                      Expect.stringEnds e.Path "params[0].field" bad
          }

          test "the control's own record is read as the object it stands for" {
              Expect.equal (daysUnder (nn (dates "2026-01-02" "2026-01-09"))) "2026-01-05" "its end"

              Expect.equal
                  (daysUnder (nn (dates "" "2026-01-09")))
                  "2026-01-01 2026-01-05"
                  "a blank end is never compared with a day"
          }

          test "the walks name the source's key, never a member of it" {
              let edges = WiringGraph.project (decoded (gridOver since))
              Expect.stringContains (sprintf "%A" edges) "\"range\"" "the source"
              Expect.isFalse ((sprintf "%A" edges).Contains "range.from") "and no key made from it"
          }

          test "a control shows the ends its slot holds, whoever wrote them" {
              let held (value: obj) =
                  BindingResolver.dateRangeHeld
                      { BindingResolver.empty with
                          State = Map.ofList [ "range", value ] }
                      (Binding.State("range", None))

              let from = dates "2026-01-02" ""
              Expect.equal (held (nn from)) from "its own record"
              Expect.equal (held (JObj [ "from", JStr "2026-01-02" ])) from "a wire object with one end"
              Expect.equal (held (Map.ofList [ "from", nn "2026-01-02"; "to", nn 5 ])) from "a store's own object"
              Expect.equal (held (JObj [ "min", JFloat 1.0; "max", JFloat 2.0 ])) (dates "" "") "another pair"

              for other in [ nn "2026-01-02"; nn 5; JArr [ JStr "a"; JStr "b" ]; Unchecked.defaultof<obj> ] do
                  Expect.equal (held other) (dates "" "") "and nothing it cannot read, without an error"

              let numbers =
                  BindingResolver.rangeHeld
                      { BindingResolver.empty with
                          State = Map.ofList [ "range", nn (JObj [ "min", JFloat 2.5 ]) ] }
                      (Binding.State("range", None))

              Expect.equal numbers.Min 2.5 "the end it holds"
              Expect.isTrue (System.Double.IsNaN numbers.Max) "and no zero for the other"
          } ]
