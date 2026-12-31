module Fuaran.UI.Tests.PreparedSourceParity

// ============================================================================
//  Phase 1890 — one prepared source per render.
//
//  The resolver now prepares each Transform source ONCE per render
//  (`PreparedSources`) and evaluates every site bound to it through
//  `DataFrame.evalPrepared`, where it used to hand each site's table to
//  `evalPipelineInEnv`. Three claims, each stated against the corpus or the
//  scope rather than against the implementation:
//
//   1. Every Transform vector in the corpus (`laws/transform-laws.json`)
//      answers through the resolver's route exactly as the reference
//      evaluator answers it: the same table, byte for byte as the corpus pins
//      it (a host-rounded column within the vector's stated bound, Phase 559:
//      `log10` differs in its last digit between platforms), the same rows at a
//      rendered site, and the same refusal.
//   2. Sharing changes no answer: every corpus pipeline evaluated as a site
//      over every corpus source, all in ONE render — embedded, and live through
//      a state key each — renders the rows it renders alone in a render of its
//      own.
//   3. The scope is the render: one build per source object per render, a
//      fresh one for another render or another object, and a refusal kept as
//      a refusal.
// ============================================================================

open System.IO
open System.Text.Json
open Expecto
open Fuaran.Core
open Fuaran.Compute
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer

type private Vector =
    {
        Id: string
        Source: Table
        Pipeline: Transform list
        /// The corpus's canonical table text for an `ok` vector; `None` for an
        /// `error` vector, whose refusal is deliberately unnamed.
        Expected: string option
        /// The vector's `expected.tolerance`: each host-rounded column with its
        /// bound in ulps, empty where the vector carries none.
        Tolerance: (string * int) list
    }

/// A string member of a corpus vector; the corpus never writes one as null.
let private text (e: JsonElement) (name: string) : string =
    match e.GetProperty(name).GetString() with
    | null -> failwithf "corpus member '%s' is null" name
    | s -> s

let private vectors () : Vector list option =
    Fuaran.Tests.CorpusRoot.tryFind ()
    |> Option.map (fun root ->
        use doc =
            JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "laws", "transform-laws.json")))

        [ for v in doc.RootElement.GetProperty("vectors").EnumerateArray() do
              if text v "case" = "evalPipeline" then
                  let id = text v "id"
                  let input = v.GetProperty "input"
                  let expected = v.GetProperty "expected"

                  let source =
                      match ColumnCodec.decode (text input "source") with
                      | Ok(Embedded t) -> t
                      | other -> failwithf "%s: the source is not an embedded table: %A" id other

                  let pipeline =
                      match DataFrameCodec.decodePipeline (text input "pipeline") with
                      | Ok p -> p
                      | Error e -> failwithf "%s: the pipeline did not decode: %A" id e

                  { Id = id
                    Source = source
                    Pipeline = pipeline
                    Expected =
                      match text expected "verdict" with
                      | "ok" -> Some(text expected "table")
                      | _ -> None
                    Tolerance =
                      match expected.TryGetProperty "tolerance" with
                      | true, bounds -> [ for b in bounds.EnumerateObject() -> b.Name, b.Value.GetInt32() ]
                      | _ -> [] } ])

let private withVectors (f: Vector list -> unit) () =
    match vectors () with
    | None -> skiptest Fuaran.Tests.CorpusRoot.AbsentSkipReason
    | Some [] -> failtest "transform-laws.json holds no evalPipeline vector: the parity certified nothing"
    | Some vs -> f vs

/// A render: one `BindingSources` value, as a context builder makes one.
let private render (state: Map<string, obj>) : BindingSources =
    { BindingSources.empty with
        State = state }

/// The rows a site renders, or its refusal, as one comparable value.
let private site (sources: BindingSources) (source: TransformSource) (pipeline: Transform list) =
    match BindingResolver.resolve<Row seq> sources (Binding.Transform(source, pipeline, None)) with
    | BindingResolver.Resolved rows -> Ok(List.ofSeq rows)
    | BindingResolver.Errored m -> Error m
    | other -> failwithf "a Transform site resolved to neither rows nor a refusal: %A" other

let private emptyInitial = Embedded { Schema = []; Columns = [] }

[<Tests>]
let tests =
    testList
        "Phase 1890 — one prepared source per render"
        [ testCase "every corpus Transform vector answers through the shared-prepared route as the reference does"
          <| withVectors (fun vs ->
              for v in vs do
                  let reference = DataFrame.evalPipelineInEnv Map.empty v.Pipeline v.Source
                  let prepared = DataFrame.prepare v.Source

                  let viaPrepared =
                      DataFrame.evalPrepared DataFrame.noResolve Map.empty v.Pipeline prepared

                  match v.Expected, reference, viaPrepared with
                  | Some pinned, Ok r, Ok p ->
                      let agrees (table: Table) (what: string) =
                          Expect.isNone
                              (VectorTolerance.tableAgrees v.Tolerance pinned (ColumnCodec.encode (Embedded table)))
                              (v.Id + ": " + what)

                      agrees r "the reference is the corpus's"
                      agrees p "evalPrepared is the corpus's"
                  | None, Error r, Error p ->
                      Expect.equal (DataFrame.errorString p) (DataFrame.errorString r) (v.Id + ": the same refusal")
                  | _ -> failtestf "%s: the verdicts disagree (reference %A, prepared %A)" v.Id reference viaPrepared

                  // At a rendered site: the rows the reference table renders as, or
                  // the refusal the resolver has always worded.
                  let expectedSite =
                      match reference with
                      | Ok r -> site (render Map.empty) (TransformSource.Data(Embedded r)) []
                      | Error e -> Error("Transform evaluation failed: " + DataFrame.errorString e)

                  Expect.equal
                      (site (render Map.empty) (TransformSource.Data(Embedded v.Source)) v.Pipeline)
                      expectedSite
                      (v.Id + ": the rendered site is the reference's"))

          testCase "sharing sources across every corpus pipeline in one render changes no site's answer"
          <| withVectors (fun vs ->
              let pipelines = vs |> List.map _.Pipeline
              let key (i: int) = sprintf "rows-%d" i

              // ONE render holding EVERY corpus source — embedded, and live under a
              // state key each — so a cache that confused two sources, or a site's
              // source with its neighbour's, answers some site with the wrong rows.
              let shared =
                  render (
                      vs
                      |> List.mapi (fun i v -> key i, (ColumnCodec.encodeJson (Embedded v.Source) :> obj))
                      |> Map.ofList
                  )

              let mutable sites = 0

              for i, v in List.indexed vs do
                  for p in pipelines do
                      // The site alone, in a render of its own: nothing shares its source.
                      let alone = site (render Map.empty) (TransformSource.Data(Embedded v.Source)) p
                      let embedded = site shared (TransformSource.Data(Embedded v.Source)) p

                      let live =
                          site shared (TransformSource.Live(Binding.State(key i, None), emptyInitial)) p

                      Expect.equal embedded alone (v.Id + ": the shared embedded source answers as the site alone")
                      Expect.equal live alone (v.Id + ": the shared live source answers as the site alone")
                      sites <- sites + 2

              Expect.equal sites (2 * List.length vs * List.length pipelines) "every shared site was compared")

          testList
              "the key is the source object itself (Phase 1890 / Phase 3060)"
              [ let mkTable () =
                    { Schema = [ Field.create "n" IntType ]
                      Columns = [ Column.ofInts "n" (Vector.ofList [ 1; 2; 3 ]) AllValid ] }

                let counting (table: Table) =
                    let mutable builds = 0

                    (fun () ->
                        builds <- builds + 1
                        Ok table),
                    (fun () -> builds)

                test "two sites over one source object build it once and share it" {
                    let table = mkTable ()
                    let build, builds = counting table
                    let first = PreparedSources.prepare (table :> obj) build
                    let second = PreparedSources.prepare (table :> obj) build
                    Expect.equal (builds ()) 1 "the second site reuses the first site's preparation"

                    match first, second with
                    | Ok a, Ok b -> Expect.isTrue (obj.ReferenceEquals(a, b)) "both sites hold the same prepared source"
                    | _ -> failtest "a table source refused"
                }

                test "cloned BindingSources records over the same source object preserve its cached Prepared table" {
                    let rows: Row list =
                        [ Map.ofList [ "region", ("North" :> obj); "units", (10 :> obj) ]
                          Map.ofList [ "region", ("South" :> obj); "units", (25 :> obj) ] ]

                    let baseSources =
                        { BindingSources.empty with
                            State = Map.ofList [ "orders", (rows :> obj) ]
                            Filters = Map.ofList [ "region", ("North" :> obj) ] }

                    let clonedLocale = { baseSources with Locale = "fr-FR" }

                    let clonedFilter =
                        { baseSources with
                            Locale = "en-GB"
                            Filters = Map.ofList [ "region", ("South" :> obj) ] }

                    let param =
                        [ ({ Name = "reg"
                             From = Binding.Filter("region", None)
                             Field = None }
                          : TransformParam) ]

                    let pipeline = [ Filter(Binary(Eq, Col "region", Param "reg")) ]

                    let liveBinding =
                        Binding.Transform(
                            TransformSource.Live(Binding.State("orders", None), emptyInitial),
                            pipeline,
                            Some param
                        )

                    // Prime through the resolver, then verify PreparedSources hits on the exact `rows` object
                    let r1 = BindingResolver.resolve<Row seq> baseSources liveBinding
                    let r2 = BindingResolver.resolve<Row seq> clonedLocale liveBinding
                    let r3 = BindingResolver.resolve<Row seq> clonedFilter liveBinding

                    match r1, r2, r3 with
                    | BindingResolver.Resolved a, BindingResolver.Resolved b, BindingResolver.Resolved c ->
                        Expect.equal (Seq.length a) 1 "North row matched"
                        Expect.equal (Seq.length b) 1 "Locale clone resolved identically"

                        Expect.equal
                            (Seq.toList c |> List.head |> Map.find "units")
                            (25 :> obj)
                            "South filter clone evaluated over cached table"
                    | other -> failtestf "unexpected resolutions: %A" other

                    let mutable fallbackBuilds = 0

                    let cached =
                        PreparedSources.prepare (rows :> obj) (fun () ->
                            fallbackBuilds <- fallbackBuilds + 1
                            Error "should not rebuild already-prepared rows")

                    Expect.equal
                        fallbackBuilds
                        0
                        "cloned BindingSources reused the prepared table keyed on rows identity"

                    Expect.isOk cached "cached Prepared table was returned"
                }

                test "another source object is another source, whatever its content" {
                    let table = mkTable ()
                    let twin = { table with Columns = table.Columns }
                    let build1, builds1 = counting table
                    let build2, builds2 = counting twin
                    PreparedSources.prepare (table :> obj) build1 |> ignore
                    PreparedSources.prepare (twin :> obj) build2 |> ignore
                    Expect.equal (builds1 () + builds2 ()) 2 "the key is the object, never its content"
                }

                test "a refusal is kept as the refusal, not retried per site" {
                    let mutable builds = 0
                    let source = [ "not"; "a"; "table" ] :> obj

                    let refuse () =
                        builds <- builds + 1
                        Error "not a table"

                    let first = PreparedSources.prepare source refuse
                    let second = PreparedSources.prepare source refuse
                    Expect.equal builds 1 "the failed conversion ran once"

                    match first, second with
                    | Error a, Error b -> Expect.equal b a "with the same words"
                    | _ -> failtest "a refusal became an answer"
                }

                test "null and boxed value types bypass ConditionalWeakTable safely without throwing" {
                    let mutable calls = 0

                    let refuse () =
                        calls <- calls + 1
                        Error "scalar or null"

                    Expect.isError (PreparedSources.prepare (42 :> obj) refuse) "boxed int refuses cleanly"
                    Expect.isError (PreparedSources.prepare (true :> obj) refuse) "boxed bool refuses cleanly"
                    Expect.isError (PreparedSources.prepare (Unchecked.defaultof<obj>) refuse) "null refuses cleanly"
                    Expect.equal calls 3 "non-reference keys run make() directly without throwing"
                }

                test
                    "TransformLive.normaliseData O(R·C) column-indexed transpose preserves key order, duplicate keys, ragged rows, and non-object row skipping" {
                    let input =
                        JArr
                            [ JObj [ "z", JInt 1; "a", JStr "x"; "z", JInt 99 ]
                              JInt 404
                              JObj [ "a", JStr "y1"; "a", JStr "y2"; "extra", JBool true ]
                              JObj [ "z", JInt 3; "a", JStr "w" ] ]

                    let actual = Fuaran.UI.HostPrelude.TransformLive.normaliseData input

                    let expected =
                        JObj
                            [ "columns",
                              JObj
                                  [ "z", JArr [ JInt 1; JInt 3 ]
                                    "a", JArr [ JStr "x"; JStr "y1"; JStr "w" ]
                                    "z", JArr [ JInt 1; JInt 3 ] ] ]

                    Expect.equal
                        actual
                        expected
                        "exact parity with first-row key order, first-occurrence duplicate lookup, ragged omission, and non-JObj skip"

                    Expect.equal
                        (Fuaran.UI.HostPrelude.TransformLive.normaliseData (JArr [ JObj [] ]))
                        (JObj [ "columns", JObj [] ])
                        "empty row object yields empty columns object"
                } ] ]
