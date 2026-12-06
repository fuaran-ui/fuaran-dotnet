module Fuaran.UI.Tests.DefaultResolutionCorpus

// ─── Phase 2945: a default its slot cannot read seeds nothing ────────────────
//
// WIRE_FORMAT §24.9 (ruled 2026-12-02). This suite certifies the reference host
// against the corpus family `default-resolution/`, which
// `host-capability-manifest.json` declares covered: each vector's `input` is
// decoded, the seeding pass (`BindingWalk.stateSeeds`) runs over the whole
// tree, and the seeded map must equal the vector's `seeds`, key for key, each
// value by its canonical bytes.

open System.IO
open System.Text.Json
open Expecto
open Fuaran.Core
open Fuaran.UI
open Fuaran.UI.Types

let private vectors () : JsonElement list option =
    Fuaran.Tests.CorpusRoot.tryFind ()
    |> Option.map (fun r -> Path.Combine(r, "default-resolution", "default-resolution-vectors.json"))
    |> Option.filter File.Exists
    |> Option.map (fun path ->
        use doc = JsonDocument.Parse(File.ReadAllText path)
        [ for v in doc.RootElement.GetProperty("seeds").EnumerateArray() -> v.Clone() ])

/// A value's canonical bytes: a seed and an expected value are both made a
/// `JVal`, so both sides are rendered by the same writer.
let private canonical (v: JVal) : string = Json.render v

let private expected (e: JsonElement) : string =
    match Json.parse (e.GetRawText()) with
    | Ok v -> canonical v
    | Error why -> failtestf "an expected seed does not parse: %s" why

/// A seed is the declared default as the decoder holds it: a `JVal`, a boxed
/// scalar at a slot the decoder types, or an option list at the options slot
/// (Phase 2960), written as the option objects the encoder writes.
let private seedBytes (seed: obj) : string =
    match seed with
    | :? JVal as v -> canonical v
    | :? string as text -> canonical (JStr text)
    | :? bool as flag -> canonical (JBool flag)
    | :? int as n -> canonical (JFloat(float n))
    | :? int64 as n -> canonical (JFloat(float n))
    | :? float as n -> canonical (JFloat n)
    | :? (SelectOption list) as options ->
        canonical (
            JArr [ for o in options -> JObj [ "label", Generated.encodeTextSourceJson o.Label; "value", JStr o.Value ] ]
        )
    | other -> sprintf "<not a JSON scalar: %A>" other

let private check (v: JsonElement) : string option =
    let id = v.GetProperty("id").GetString() |> nonNull

    match Fuaran.UI.Ops.JsonDecode.decodeNodeObj (v.GetProperty("input").GetString() |> nonNull) with
    | Error e -> Some(sprintf "%s: refused %s at %s" id e.Code e.Path)
    | Ok tree ->
        let got = BindingWalk.stateSeeds tree |> Map.map (fun _ seed -> seedBytes seed)

        let want =
            [ for p in v.GetProperty("seeds").EnumerateObject() -> p.Name, expected p.Value ]
            |> Map.ofList

        if got = want then
            None
        else
            Some(sprintf "%s: seeded %A, the vector seeds %A" id got want)

[<Tests>]
let tests =
    testList
        "Phase 2945 — a default its slot cannot read seeds nothing (corpus default-resolution)"
        [ test "every vector seeds its map" {
              match vectors () with
              | None -> skiptest Fuaran.Tests.CorpusRoot.AbsentSkipReason
              | Some vs ->
                  Expect.isNonEmpty vs "the default-resolution family holds no vectors"
                  let failures = vs |> List.choose check
                  Expect.isEmpty failures (String.concat "\n" failures)
          } ]
