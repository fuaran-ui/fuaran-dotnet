module Fuaran.UI.ServerDriven.Tests.LiveTransformCorpusTests

open System
open System.IO
open Expecto
open Fuaran.Core
open Fuaran.Compute
open Fuaran.UI.ServerDriven

// ============================================================================
//  Phase 1179 — the live-Transform incremental seam, measured against the
//  `incremental-recompute` conformance family's own edit streams.
//
//  The tier promises ONE thing: what it returns after a state edit is what a
//  full evaluation over the changed source produces. That equivalence is a
//  certified property of the substrate's seam rather than something asserted
//  here — which is exactly why it is measured here. A consumer that took a
//  certified property on trust would not notice the day it stopped holding, and
//  this tier is the estate's first consumer of that seam outside the
//  substrate's own tests.
//
//  ── WHAT IS ASSERTED, AND WHAT DELIBERATELY IS NOT ────────────────────────
//  The RESULT is asserted on every vector with no allowance, including the ones
//  whose recorded refresh declines: a decline that answered differently would be
//  a defect the footprint would not reveal.
//
//  The recorded COUNTS are NOT asserted equal. They are the corpus's reference
//  boundary, and the substrate has already widened its own restricted walk past
//  it in two places, so asserting them would make an improvement upstream read
//  as a regression here. What IS asserted about the work is one-directional and
//  survives any widening: where the vector's own recorded refresh restricts, the
//  refresh this tier performs must evaluate strictly fewer rows than the full
//  evaluation beside it. An evaluator that recomputed everything and reported it
//  as restricted would satisfy every other clause.
//
//  ── THE READER REFUSES WHAT IT DOES NOT MODEL, BY NAME ────────────────────
//  Per MEMBER, not per verb: `lag` is modelled and every other window function
//  refused, `semi` modelled and every other join kind refused. A vector whose
//  `cumulSum` were silently read as a `lag` would certify a frame the corpus did
//  not write, which is worse than a vector nobody ran. A missing fixture
//  directory is a failure and never a skip, for the same reason.
// ============================================================================

let private fixturesDir =
    Path.Combine(AppContext.BaseDirectory, "fixtures", "incremental-recompute")

let private refuse (what: string) (name: string) : 'a =
    failwithf "§12.7 reader: unregistered %s \"%s\" — the corpus uses a member this reader does not model" what name

// ─── the vector, read ─────────────────────────────────────────────────────────

let private field (name: string) (j: JVal) : JVal =
    match j with
    | JObj members ->
        match members |> List.tryFind (fun (k, _) -> k = name) with
        | Some(_, v) -> v
        | None -> failwithf "§12.7 reader: no member \"%s\"" name
    | _ -> failwithf "§12.7 reader: expected an object to read \"%s\" from" name

let private tryField (name: string) (j: JVal) : JVal option =
    match j with
    | JObj members -> members |> List.tryFind (fun (k, _) -> k = name) |> Option.map snd
    | _ -> None

let private asStr (j: JVal) : string =
    match j with
    | JStr s -> s
    | _ -> failwith "§12.7 reader: expected a string"

let private asInt (j: JVal) : int =
    match j with
    | JInt n -> n
    | _ -> failwith "§12.7 reader: expected an integer"

let private asArr (j: JVal) : JVal list =
    match j with
    | JArr items -> items
    | _ -> failwith "§12.7 reader: expected an array"

/// A cell is an integer, a string, or the null a bounded frame's partition-leading
/// row produces. The null's boolean rides as a STRING — §4.5 of the specification
/// admits no JSON `true` anywhere — so a raw JSON boolean here is a fixture that
/// was written against a different format, and is refused rather than coerced.
let private cellOf (j: JVal) : Cell =
    match tryField "int" j, tryField "string" j, tryField "null" j with
    | Some v, _, _ -> Int(asInt v)
    | _, Some v, _ -> Str(asStr v)
    | _, _, Some(JStr "true") -> Null
    | _, _, Some _ -> failwith "§12.7 reader: a null cell whose marker is not the string \"true\""
    | _ -> failwith "§12.7 reader: a cell that is neither an int, a string nor a null"

let private columnTypeOf (name: string) : ColumnType =
    match name with
    | "int" -> IntType
    | "string" -> StringType
    | other -> refuse "column type" other

/// Read a table as its schema and its rows, keeping the corpus's column order.
let private tableOf (j: JVal) : Schema * Cell list list =
    let schema =
        j
        |> field "columns"
        |> asArr
        |> List.map (fun c -> Field.create (asStr (field "name" c)) (columnTypeOf (asStr (field "type" c))))

    let rows =
        j
        |> field "rows"
        |> asArr
        |> List.map (fun r -> r |> field "cells" |> asArr |> List.map cellOf)

    schema, rows

let private toTable (schema: Schema, rows: Cell list list) : Table =
    { Schema = schema
      Columns =
        schema
        |> List.mapi (fun i f ->
            match Column.ofCells f.Name f.Type (rows |> List.map (fun r -> List.item i r)) with
            | Ok c -> c
            | Error e -> failwithf "§12.7 reader: column %s holds a cell its type cannot: %A" f.Name e) }

let private sortDirOf (s: string) : SortDir =
    match s with
    | "ascending" -> Asc
    | "descending" -> Desc
    | other -> refuse "sort direction" other

let rec private exprOf (j: JVal) : ColExpr =
    match asStr (field "expr" j) with
    | "column" -> Col(asStr (field "name" j))
    | "literal" -> Lit(Int(asInt (field "int" j)))
    | "binary" ->
        let op =
            match asStr (field "op" j) with
            | "greaterThan" -> Gt
            | "multiply" -> Mul
            | other -> refuse "operator" other

        Binary(op, exprOf (field "left" j), exprOf (field "right" j))
    | other -> refuse "expression" other

let private aggOf (j: JVal) : Agg =
    let fn =
        match asStr (field "fn" j) with
        | "count" -> Count
        | "sum" -> Sum
        | "first" -> First
        | other -> refuse "aggregate" other

    { Name = asStr (field "name" j)
      Fn = fn
      Of = asStr (field "of" j)
      Weight = None }

let private stepOf (j: JVal) : Transform =
    match asStr (field "verb" j) with
    | "filter" -> Filter(exprOf (field "where" j))
    | "derive" -> Derive(asStr (field "column" j), exprOf (field "value" j))
    | "groupBy" ->
        GroupBy(j |> field "keys" |> asArr |> List.map asStr, j |> field "aggregates" |> asArr |> List.map aggOf)
    | "sort" ->
        Sort(
            j
            |> field "by"
            |> asArr
            |> List.map (fun b ->
                Fuaran.Compute.Slot.Lit(asStr (field "column" b)), sortDirOf (asStr (field "direction" b)))
        )
    | "window" ->
        let fn =
            match asStr (field "fn" j) with
            | "lag" -> Lag
            | other -> refuse "window function" other

        Window
            { PartitionBy = j |> field "partitionBy" |> asArr |> List.map asStr
              OrderBy =
                j
                |> field "orderBy"
                |> asArr
                |> List.map (fun b -> asStr (field "column" b), sortDirOf (asStr (field "direction" b)))
              Fn = fn
              Of = asStr (field "of" j)
              As = asStr (field "as" j) }
    | "join" ->
        let how =
            match asStr (field "how" j) with
            | "semi" -> Semi
            | other -> refuse "join kind" other

        Join(
            Embedded(toTable (tableOf (field "source" j))),
            j
            |> field "on"
            |> asArr
            |> List.map (fun p -> asStr (field "left" p), asStr (field "right" p)),
            how
        )
    | other -> refuse "verb" other

// ─── the edit stream, applied ─────────────────────────────────────────────────

type private EditOp =
    | SetCell of row: string * column: string * value: Cell
    | AppendRow of Cell list
    | RemoveRow of row: string

type private Edits =
    { Scheme: string
      Key: string option
      Ops: EditOp list }

let private editsOf (j: JVal) : Edits =
    { Scheme = asStr (field "scheme" j)
      Key = tryField "key" j |> Option.map asStr
      Ops =
        j
        |> field "ops"
        |> asArr
        |> List.map (fun o ->
            match asStr (field "op" o) with
            | "setCell" -> SetCell(asStr (field "row" o), asStr (field "column" o), cellOf (field "value" o))
            | "appendRow" -> AppendRow(o |> field "cells" |> asArr |> List.map cellOf)
            | "removeRow" -> RemoveRow(asStr (field "row" o))
            | other -> refuse "edit op" other) }

/// Apply the stream to the source, in order, against the table as it stands.
/// An `ordinal` stream addresses a row by its POSITION and an `identity` one by
/// its key column's value; collapsing the two would lose the whole of §12.7's
/// re-addressing pair, so they are read as the two different things they are.
/// The stream's rendering of a key cell — the cell's own value, which is what an
/// `identity` op's `row` names. NOT the substrate's canonical row token: that is
/// type-tagged, so matching against it would find nothing and read as "the source
/// does not carry this row".
let private keyText (c: Cell) : string =
    match c with
    | Str s -> s
    | Int n -> string n
    | other -> failwithf "§12.7 reader: a key cell that is neither a string nor an integer (%A)" other

let private applyEdits (schema: Schema) (rows: Cell list list) (edits: Edits) : Cell list list =
    let columnIndex name =
        match schema |> List.tryFindIndex (fun f -> f.Name = name) with
        | Some i -> i
        | None -> failwithf "§12.7 reader: no column \"%s\"" name

    let locate (current: Cell list list) (ref: string) =
        match edits.Scheme, edits.Key with
        | "ordinal", _ -> int ref
        | "identity", Some key ->
            let k = columnIndex key

            match current |> List.tryFindIndex (fun r -> keyText (List.item k r) = ref) with
            | Some i -> i
            | None -> failwithf "§12.7 reader: the stream names row \"%s\", which the source does not carry" ref
        | scheme, _ -> refuse "addressing scheme" scheme

    edits.Ops
    |> List.fold
        (fun current op ->
            match op with
            | SetCell(row, column, value) ->
                let i = locate current row
                let j = columnIndex column

                current
                |> List.mapi (fun ri r ->
                    if ri = i then
                        r |> List.mapi (fun ci c -> if ci = j then value else c)
                    else
                        r)
            | AppendRow cells ->
                if List.length cells <> List.length schema then
                    failwith
                        "§12.7 reader: an appended row carries a different number of cells from the source's columns"

                current @ [ cells ]
            | RemoveRow row ->
                let i = locate current row

                current
                |> List.mapi (fun ri r -> ri, r)
                |> List.filter (fun (ri, _) -> ri <> i)
                |> List.map snd)
        rows

// ─── the vectors ──────────────────────────────────────────────────────────────

type private Vector =
    {
        Name: string
        Pipeline: Transform list
        Source: Table
        Changed: Table
        Edits: Edits
        Recorded: Table
        /// The refresh class the corpus recorded, and what a full evaluation cost
        /// on its instrument. Read as evidence, never asserted equal — see the
        /// header.
        RecordedRefreshKind: string
        RecordedFullRows: int
    }

/// The vector's own name, which is its file's. Read through a total lift rather
/// than trusted: the framework's answer is nullable and a test whose subject is
/// silently the empty string reports on nothing.
let private vectorName (path: string) : string =
    match Path.GetFileNameWithoutExtension path with
    | null -> failwithf "§12.7 reader: %s has no readable file name" path
    | name -> name

let private readVector (path: string) : Vector =
    let doc =
        match Json.parse (File.ReadAllText path) with
        | Ok j -> j
        | Error e -> failwithf "§12.7 reader: %s did not parse — %s" (Path.GetFileName path) e

    let schema, rows = tableOf (field "source" doc)
    let edits = editsOf (field "edits" doc)
    let expect = field "expect" doc

    { Name = vectorName path
      Pipeline = doc |> field "pipeline" |> asArr |> List.map stepOf
      Source = toTable (schema, rows)
      Changed = toTable (schema, applyEdits schema rows edits)
      Edits = edits
      Recorded = toTable (tableOf (field "result" expect))
      RecordedRefreshKind = asStr (field "kind" (field "recompute" (field "refresh" expect)))
      RecordedFullRows =
        expect
        |> field "full"
        |> field "recompute"
        |> tryField "rowsEvaluated"
        |> Option.map asInt
        |> Option.defaultValue 0 }

let private vectors () : Vector list =
    if not (Directory.Exists fixturesDir) then
        failwithf
            "the incremental-recompute fixtures are not at %s — a conformance check that goes green without its oracle is worse than no check"
            fixturesDir

    Directory.GetFiles(fixturesDir, "*.json")
    |> Array.toList
    |> List.sort
    |> List.map readVector

/// Phase 1479 — the recorded vectors as fixed cases for the footprint laws beside this file,
/// flattened to plain tuples rather than the `Vector` record. The reader's own shapes stay private
/// deliberately: they model §12.7's document and nothing else, and a second file depending on them
/// would make every future change to the reader a change to two files. What a law list needs from a
/// vector is only what it drives the seam with.
let corpusCases () : (string * Transform list * Table * Table * string) list =
    vectors ()
    |> List.map (fun v -> v.Name, v.Pipeline, v.Source, v.Changed, v.Edits.Key |> Option.defaultValue "id")

// ─── the assertions ───────────────────────────────────────────────────────────

/// The site key a live grid would use. One key throughout: each vector gets a
/// fresh store, so the first evaluation primes and the second advances, which is
/// exactly the render-then-edit sequence the tier is built for.
let private site = "grid:orders"

let private ok (r: Result<'a, string>) : 'a =
    match r with
    | Ok v -> v
    | Error e -> failwithf "the seam refused: %s" e

let private expectSameTable (context: string) (expected: Table) (actual: Table) =
    Expect.equal (Table.columnNames actual) (Table.columnNames expected) (context + ": column names")
    Expect.equal actual.Schema expected.Schema (context + ": schema")

    Expect.equal
        (actual.Columns |> List.map Column.toCells)
        (expected.Columns |> List.map Column.toCells)
        (context + ": cells")

[<Tests>]
let tests =
    testList
        "LiveTransform — the incremental seam over the incremental-recompute corpus"
        [ test "the corpus is present and every vector is readable" {
              let vs = vectors ()
              Expect.isGreaterThan (List.length vs) 0 "the fixtures directory carries vectors"
          }

          testList
              "prime then refresh answers what a full evaluation answers"
              (vectors ()
               |> List.map (fun v ->
                   test v.Name {
                       // The identity column is the caller's declaration. An
                       // ordinal-addressed stream has none, and the seam must
                       // decline a positional delta rather than treat it as an
                       // identity one — so the ordinal vector deliberately hands
                       // the reserved scheme's own witness column and relies on
                       // the DIFF, not on the vector's scheme, to be honest about
                       // what moved.
                       let key = v.Edits.Key |> Option.defaultValue "id"
                       let store = LiveTransformStore()

                       let primed = ok (store.Evaluate(site, key, v.Pipeline, v.Source))
                       Expect.isTrue primed.Primed "the first evaluation of a site primes"

                       let refreshed = ok (store.Evaluate(site, key, v.Pipeline, v.Changed))
                       Expect.isFalse refreshed.Primed "the second evaluation of a site advances the primed state"

                       // The pass criterion, with no allowance: the refreshed
                       // table is the table a full evaluation over the changed
                       // source produces, and it is the table the corpus records.
                       let reference = ok (LiveTransform.reference v.Pipeline v.Changed)
                       expectSameTable "refresh vs full evaluation" reference refreshed.Result
                       expectSameTable "full evaluation vs the recorded result" v.Recorded reference
                   }))

          testList
              "a restricted refresh evaluates strictly fewer rows than the full evaluation"
              (vectors ()
               |> List.filter (fun v -> v.RecordedRefreshKind <> "fullRecompute")
               |> List.map (fun v ->
                   test v.Name {
                       let key = v.Edits.Key |> Option.defaultValue "id"
                       let store = LiveTransformStore()
                       store.Evaluate(site, key, v.Pipeline, v.Source) |> ok |> ignore
                       let refreshed = ok (store.Evaluate(site, key, v.Pipeline, v.Changed))

                       // One-directional, and so it survives any widening of the
                       // restricted walk upstream: an evaluator that recomputed
                       // everything and reported it as restricted would satisfy
                       // every other clause in this file.
                       Expect.isLessThan
                           (Incremental.rowsEvaluated refreshed.Footprint)
                           v.RecordedFullRows
                           "the refresh does less work than the full evaluation it is measured against"
                   }))

          test "a site primed under one pipeline and refreshed under another still answers correctly" {
              // The seam notices and re-primes rather than advancing caches that
              // answer a different question. It is asserted here because the store
              // keys by SITE, so a grid whose pipeline changes between renders
              // reaches exactly this path.
              let vs = vectors ()

              let rowLocal = vs |> List.find (fun v -> v.Name = "point-edit-row-local")
              let grouping = vs |> List.find (fun v -> v.Name = "chain-edit-group-local")

              let store = LiveTransformStore()
              store.Evaluate(site, "id", rowLocal.Pipeline, rowLocal.Source) |> ok |> ignore

              let crossed = ok (store.Evaluate(site, "id", grouping.Pipeline, grouping.Changed))
              let reference = ok (LiveTransform.reference grouping.Pipeline grouping.Changed)
              expectSameTable "a pipeline swap under one site" reference crossed.Result
          }

          test "an unkeyable identity column answers in full rather than reusing a cache" {
              // A witness that cannot key the source cannot describe what moved.
              // The honest delta for that is the top element, and the table must
              // still be right — which is the property that makes the fall-back
              // safe rather than merely quiet.
              let v = vectors () |> List.find (fun x -> x.Name = "point-edit-row-local")
              let store = LiveTransformStore()
              store.Evaluate(site, "no-such-column", v.Pipeline, v.Source) |> ok |> ignore
              let refreshed = ok (store.Evaluate(site, "no-such-column", v.Pipeline, v.Changed))
              let reference = ok (LiveTransform.reference v.Pipeline v.Changed)
              expectSameTable "an unkeyable source" reference refreshed.Result
          }

          test "the reader refuses a member it does not model rather than reading it as a neighbour" {
              // The go-red proof for the refusal itself. Without it, "every vector
              // was read" and "every vector was read AS WRITTEN" are the same
              // sentence, and only one of them is worth anything.
              let unmodelled =
                  JObj
                      [ "verb", JStr "window"
                        "partitionBy", JArr [ JStr "b" ]
                        "orderBy", JArr [ JObj [ "column", JStr "a"; "direction", JStr "ascending" ] ]
                        "fn", JStr "cumulSum"
                        "of", JStr "a"
                        "as", JStr "running" ]

              Expect.throws (fun () -> stepOf unmodelled |> ignore) "an unmodelled window function is refused by name"
          } ]

// ============================================================================
//  Phase 1586 — the RENDERER's live-Transform path through the same store.
//
//  Phase 1179 put the incremental seam behind a session-held store and wired it
//  in this tier only, so the renderer's own `TransformSource.Live` arm still
//  evaluated every pipeline in full on every render. 1586 gives `BindingSources`
//  a `LiveTransforms` slot over the `ILiveTransformStore` seam and has that arm
//  consult it. These legs live HERE, beside the corpus reader, because the
//  question they ask is the corpus's own — does the renderer answer what a full
//  evaluation answers — and the fixtures that can ask it are already read above.
//
//  ── WHAT MAKES THIS A PARITY TEST AND NOT A CACHE TEST ────────────────────
//  Every leg renders the SAME tree twice: once with the slot `None` (today's
//  path, unchanged) and once with a store furnished. The two row lists must be
//  equal element for element. A store that quietly served a stale table would
//  fail that comparison; a store that evaluated everything on every call would
//  pass it, which is why the consultation legs below measure the work as well.
//
//  ── AND THE ONE THAT IS NEITHER ───────────────────────────────────────────
//  The bound-param leg is the load-bearing one. The seam evaluates in the
//  EMPTY environment, so handing it a pipeline whose scalar param still stands
//  would answer a different question — and it would not answer it quietly:
//  Core's strict `UnboundParam` would surface as a resolver error. Until Phase
//  1761 the renderer avoided that by not consulting the store at all under a
//  bound param; since 1761 it hands the store the pipeline CLOSED over its
//  params. Either way the leg goes red by construction if the store is ever
//  handed the unclosed pipeline, rather than needing an assertion about which
//  branch ran.
// ============================================================================

open Fuaran.UI.Types
open Fuaran.UI.Renderer

/// The state key the live source reads. One key for every leg: the site
/// discrimination that matters here is the PIPELINE's, which is what a store
/// keyed only by channel would get wrong.
let private liveStateKey = "orders"

/// The store value a live source reads. Canonical columnar is one of the two
/// shapes `liveValueToTable` normalises, and the one that survives a round trip
/// with no host-shaped ambiguity about how a row was spelled.
let private liveState (t: Table) : Map<string, obj> =
    Map.ofList [ liveStateKey, (ColumnCodec.encodeJson (Embedded t) :> obj) ]

/// A live-`Transform` binding over the state key, with an empty initial
/// snapshot: the state is always present in these legs, so the snapshot is
/// never the answer and cannot mask one.
let private liveBinding (pipeline: Transform list) (parameters: TransformParam list option) =
    Binding.Transform(
        TransformSource.Live(Binding.State(liveStateKey, None), Embedded { Schema = []; Columns = [] }),
        pipeline,
        parameters
    )

/// Render the binding through the resolver and take its rows. An unresolved or
/// errored resolution FAILS by name rather than reading as an empty table — the
/// two are the same list otherwise, and only one of them is a pass.
let private renderRows
    (store: Fuaran.UI.ILiveTransformStore option)
    (parameters: TransformParam list option)
    (pipeline: Transform list)
    (table: Table)
    : Row list =
    let sources =
        { Fuaran.UI.BindingSources.empty with
            State = liveState table
            LiveTransforms = store }

    match BindingResolver.resolve<Row seq> sources (liveBinding pipeline parameters) with
    | BindingResolver.Resolved rows -> List.ofSeq rows
    | BindingResolver.NotResolved -> failwith "the renderer left the live Transform unresolved"
    | BindingResolver.Errored m -> failwithf "the renderer refused the live Transform: %s" m
    | BindingResolver.I18nUnresolved k -> failwithf "the renderer read the live Transform as an i18n key '%s'" k

/// A store that keeps every evaluation it performed, so a leg can measure the
/// work as well as the answer. It delegates to the real `LiveTransformStore`
/// rather than reimplementing one: what is under test is the renderer's
/// consultation, not a second incremental evaluator.
type private RecordingStore(identityColumn: string) =
    let inner = LiveTransformStore(64, identityColumn)
    let seen = ResizeArray<LiveTransformEvaluation>()

    member _.Evaluations = List.ofSeq seen

    interface Fuaran.UI.ILiveTransformStore with
        member _.Evaluate(site: string, pipeline: Transform list, source: Table) =
            inner.Evaluate(site, identityColumn, pipeline, source)
            |> Result.map (fun e ->
                seen.Add e
                e.Result)

[<Tests>]
let rendererLiveStoreTests =
    testList
        "Phase 1586 — the renderer's live Transform path through a session-held store"
        [ testList
              "the rendered rows are the same with the store and without it"
              (vectors ()
               |> List.map (fun v ->
                   test v.Name {
                       let key = v.Edits.Key |> Option.defaultValue "id"
                       let store = LiveTransformStore(64, key) :> Fuaran.UI.ILiveTransformStore

                       // Both renders, in the same order, against one store —
                       // the second is the one that reaches the primed state.
                       let storedFirst = renderRows (Some store) None v.Pipeline v.Source
                       let storedSecond = renderRows (Some store) None v.Pipeline v.Changed

                       let plainFirst = renderRows None None v.Pipeline v.Source
                       let plainSecond = renderRows None None v.Pipeline v.Changed

                       Expect.equal
                           storedFirst
                           plainFirst
                           "the first render through the store is the render without one"

                       Expect.equal
                           storedSecond
                           plainSecond
                           "the render that advances the primed state is the render without one"
                   }))

          test "the renderer consults the store, and the second render advances rather than re-primes" {
              // The counter is the store's own — a hit that never arrives is a
              // site key that is not stable across renders, which is precisely
              // the caller defect the counts exist to surface.
              let v = vectors () |> List.find (fun x -> x.Name = "point-edit-row-local")
              let store = LiveTransformStore(64, "id")
              let seam = store :> Fuaran.UI.ILiveTransformStore

              renderRows (Some seam) None v.Pipeline v.Source |> ignore
              Expect.equal store.Misses 1 "the first render primes the site"
              Expect.equal store.Hits 0 "nothing is primed before the first render"

              renderRows (Some seam) None v.Pipeline v.Changed |> ignore
              Expect.equal store.Hits 1 "the second render finds the site the first one primed"
              Expect.equal store.Misses 1 "and does not prime a second site under a second key"
          }

          test "the advancing render evaluates strictly fewer rows than a full evaluation" {
              // The recompute counter, read off the seam's own footprint. Stated
              // one-directionally for the reason the corpus legs above state it
              // so: an evaluator that recomputed everything and reported it as
              // restricted would satisfy every other clause in this file.
              let v = vectors () |> List.find (fun x -> x.Name = "point-edit-row-local")
              Expect.notEqual v.RecordedRefreshKind "fullRecompute" "the chosen vector's own refresh restricts"

              let store = RecordingStore("id")
              let seam = store :> Fuaran.UI.ILiveTransformStore

              renderRows (Some seam) None v.Pipeline v.Source |> ignore
              renderRows (Some seam) None v.Pipeline v.Changed |> ignore

              match store.Evaluations with
              | [ primed; advanced ] ->
                  Expect.isTrue primed.Primed "the first consultation primes"
                  Expect.isFalse advanced.Primed "the second consultation advances the primed state"

                  Expect.isLessThan
                      (Incremental.rowsEvaluated advanced.Footprint)
                      v.RecordedFullRows
                      "the advancing render does less work than the full evaluation it replaces"
              | other -> failwithf "expected two consultations, one per render — got %d" (List.length other)
          }

          test "a site keyed to one pipeline is not reused for another under the same source" {
              // Two grids over ONE state key running DIFFERENT pipelines are two
              // sites. Keyed by channel alone they would be one, and each render
              // would advance a state primed for the other question — which the
              // seam would notice and answer correctly, at full price, forever.
              let rowLocal = vectors () |> List.find (fun v -> v.Name = "point-edit-row-local")
              let grouping = vectors () |> List.find (fun v -> v.Name = "chain-edit-group-local")

              let store = LiveTransformStore(64, "id")
              let seam = store :> Fuaran.UI.ILiveTransformStore

              renderRows (Some seam) None rowLocal.Pipeline rowLocal.Source |> ignore
              renderRows (Some seam) None grouping.Pipeline grouping.Source |> ignore

              Expect.equal store.Misses 2 "two pipelines over one state key prime two sites"
              Expect.equal store.Hits 0 "neither pipeline reads the other's primed state"

              // And each keeps its own across a later edit.
              let rowLocalAgain = renderRows (Some seam) None rowLocal.Pipeline rowLocal.Changed
              Expect.equal store.Hits 1 "the first grid finds its own site again"

              Expect.equal
                  rowLocalAgain
                  (renderRows None None rowLocal.Pipeline rowLocal.Changed)
                  "and answers what a full evaluation answers"
          }

          test "a live source under a BOUND scalar param answers through the store what it answers without one" {
              // The closure guard, and the go-red proof for it. `Incremental.primeOn`
              // / `refreshOn` evaluate at `Map.empty`, so a store handed the
              // pipeline with its param still standing would meet Core's strict
              // `UnboundParam` and the resolver would return `Errored` —
              // `renderRows` fails by name on exactly that. Since Phase 1761 the
              // store is handed the pipeline CLOSED over its bound params
              // (`Transform.substitute`, Core's certified substitution law), so
              // the leg now exercises the store path; it still breaks if the
              // store is ever handed the unclosed pipeline, with no assertion
              // about which branch ran.
              let v = vectors () |> List.find (fun x -> x.Name = "point-edit-row-local")

              let parameters: TransformParam list option =
                  Some
                      [ { Name = "floor"
                          From = Binding.Static(Some(JInt 1_000_000))
                          Field = None } ]

              let pipeline = v.Pipeline @ [ Filter(Binary(Ge, Col "a", Param "floor")) ]

              let store = LiveTransformStore(64, "id") :> Fuaran.UI.ILiveTransformStore
              let stored = renderRows (Some store) parameters pipeline v.Source
              let plain = renderRows None parameters pipeline v.Source

              Expect.equal stored plain "a bound param answers the same rows with a store furnished as without one"

              // And the param is not vacuous: it excludes every row the
              // paramless pipeline keeps, so a leg that quietly dropped the
              // param — or the filter step with it — could not pass this.
              Expect.isEmpty stored "the bound floor excludes every row"

              Expect.isNonEmpty
                  (renderRows None None v.Pipeline v.Source)
                  "the same pipeline without the param keeps rows, so the filter did the excluding"
          } ]

// ============================================================================
//  Phase 1604 — a SESSION holds the store, and every render it serves has it.
//
//  1179 built the store; 1586 gave the renderer a seam that consults one. What
//  neither did was CONSTRUCT one and thread it through a session, so
//  `BindingSources.LiveTransforms` was `None` on every path this tier served
//  and a live source paid full evaluation in practice. These legs are about
//  that wiring, and they ask three questions the 1586 legs above cannot:
//
//   1. Does a SESSION's render carry the store — including a render the DRIVER
//      serves through the lowering, not only one a test calls directly?
//   2. Does N renders cost one prime plus N-1 advances, so the work tracks
//      INPUT CHANGES rather than render count?
//   3. Is the store the session's ALONE — two sessions, one site key, two
//      answers, neither reading the other's primed state?
//
//  ── WHY THE RENDERER HERE IS A STAND-IN AND THAT IS NOT A WEAKNESS ────────
//  `DriverServices.RenderFragment` is `Node -> string` and the host wires the
//  real HTML renderer into it; this tier deliberately depends on no renderer.
//  What the stand-in below reproduces is the only part that matters to the
//  question: it RESOLVES a live binding out of the `BindingSources` it is
//  handed, exactly as a real renderer does while rendering. A session that
//  failed to set the slot would hand it `None`, and the counts below would read
//  zero rather than one.
// ============================================================================

open Fuaran.UI
open Fuaran.UI.ServerDriven.Driver

type private SessionMsg = Bump

let private sessionUpdate (_: SessionMsg) (m: int) : int = m + 1

/// One markdown node whose text moves with the model — so a driver step
/// produces a content op, and the lowering renders a fragment through the
/// session's own `RenderFragment`. That is the render this phase is about.
let private sessionView (m: int) : Node<SessionMsg> = Fuaran.markdown "live" (string m)

/// The host's renderer, stood in for: it resolves the live binding out of the
/// sources it is handed and records what it resolved, so a leg can compare the
/// session's answer against the store-less path above.
let private recordingRender (pipeline: Transform list) =
    let rendered = ResizeArray<Row list>()

    let render (sources: Fuaran.UI.BindingSources) (node: Node<SessionMsg>) : string =
        match BindingResolver.resolve<Row seq> sources (liveBinding pipeline None) with
        | BindingResolver.Resolved rows ->
            let rows = List.ofSeq rows
            rendered.Add rows
            sprintf "<f id='%s'>%d</f>" node.Id (List.length rows)
        | BindingResolver.NotResolved -> failwith "the session's render left the live Transform unresolved"
        | BindingResolver.Errored m -> failwithf "the session's render refused the live Transform: %s" m
        | BindingResolver.I18nUnresolved k ->
            failwithf "the session's render read the live Transform as an i18n key '%s'" k

    render, (fun () -> List.ofSeq rendered)

/// Compose one session over `current` — the host's own state cell, read per
/// render through the sources thunk, which is what a host with moving state
/// actually holds.
let private composeSession
    (pipeline: Transform list)
    (identity: string)
    (current: Table ref)
    (servicesFrom: (Node<SessionMsg> -> string) -> DriverServices<SessionMsg>)
    =
    let render, rendered = recordingRender pipeline

    let session, store =
        LiveTransform.initSession
            (LiveTransformOptions.identifiedBy identity)
            (fun () ->
                { Fuaran.UI.BindingSources.empty with
                    State = liveState current.Value })
            render
            servicesFrom
            sessionUpdate
            sessionView
            0

    session, store, rendered

let private rowLocalVector () =
    vectors () |> List.find (fun x -> x.Name = "point-edit-row-local")

[<Tests>]
let sessionHeldStoreTests =
    testList
        "Phase 1604 — a session-held live-Transform store, threaded through the composition"
        [ test "N renders of a live source cost one prime and then one advance apiece" {
              // The recompute counter is the store's own. `Misses` counts PRIMES,
              // so the claim "recompute once per input change" is the claim that
              // this number does not move with the render count.
              let v = rowLocalVector ()
              let current = ref v.Source

              let session, store, rendered =
                  composeSession v.Pipeline "id" current DriverServices.createPermissive

              Expect.equal store.Count 0 "a freshly composed session holds nothing primed"

              for _ in 1..5 do
                  session.Services.RenderFragment session.Tree |> ignore

              Expect.equal store.Misses 1 "the session primes the site once, however many renders it serves"
              Expect.equal store.Hits 4 "every later render advances the primed state rather than re-priming"

              // One input change, then five more renders of it.
              current.Value <- v.Changed

              for _ in 1..5 do
                  session.Services.RenderFragment session.Tree |> ignore

              Expect.equal store.Misses 1 "an input change advances the primed site — it does not prime a second"
              Expect.equal store.Hits 9 "and every render after the change advances it too"

              // The answer is the one a full evaluation gives, at both inputs —
              // a counter with a wrong table under it would be worse than no
              // counter at all.
              let seen = rendered ()
              Expect.hasLength seen 10 "every render resolved the binding"

              Expect.equal
                  (List.head seen)
                  (renderRows None None v.Pipeline v.Source)
                  "the session's first render is the render without a store"

              Expect.equal
                  (List.last seen)
                  (renderRows None None v.Pipeline v.Changed)
                  "and so is the render that follows the input change"
          }

          test "the store reaches a render the DRIVER serves, not only one the test calls" {
              // `initSession` puts the store in the render closure inside the
              // session's own `DriverServices`, so the lowering's fragment
              // render carries it. A wiring that only worked when a test called
              // `RenderFragment` by hand would pass every other leg here.
              let v = rowLocalVector ()
              let current = ref v.Source

              let session, store, rendered =
                  composeSession v.Pipeline "id" current (fun render ->
                      { DriverServices.createPermissive render with
                          InterpretHostEffect = fun _ -> Some Bump })

              let _, out = applyResolvedActions session "live" [ Action.Notify("bump", JObj []) ]

              Expect.isNonEmpty out.Patches "the step changed the tree, so the lowering rendered a fragment"
              Expect.equal store.Misses 1 "the render the driver served consulted the session's own store"

              Expect.equal
                  (List.last (rendered ()))
                  (renderRows None None v.Pipeline v.Source)
                  "and answered what a full evaluation answers"
          }

          test "two sessions never observe each other's cached results" {
              // Same site key — same channel, same pipeline — over two different
              // sources. Sharing one store would let the second session read a
              // table primed for the first one's data, which is the cross-tenant
              // failure the per-session construction exists to make impossible.
              let v = rowLocalVector ()
              let a = ref v.Source
              let b = ref v.Changed

              let aSession, aStore, aRendered =
                  composeSession v.Pipeline "id" a DriverServices.createPermissive

              let bSession, bStore, bRendered =
                  composeSession v.Pipeline "id" b DriverServices.createPermissive

              Expect.isFalse (System.Object.ReferenceEquals(aStore, bStore)) "each composition minted its own store"

              aSession.Services.RenderFragment aSession.Tree |> ignore
              bSession.Services.RenderFragment bSession.Tree |> ignore

              Expect.equal aStore.Misses 1 "the first session primed its own site"
              Expect.equal bStore.Misses 1 "the second primed its own rather than finding the first's"
              Expect.equal bStore.Hits 0 "and read nothing the first session had primed"
              Expect.equal aStore.Count 1 "each store holds exactly the one site its own session rendered"
              Expect.equal bStore.Count 1 "and neither holds the other's"

              let aRows = List.last (aRendered ())
              let bRows = List.last (bRendered ())

              Expect.equal aRows (renderRows None None v.Pipeline v.Source) "the first session rendered ITS source"
              Expect.equal bRows (renderRows None None v.Pipeline v.Changed) "the second rendered ITS source"

              // Without this the isolation claim would be vacuous: two sessions
              // rendering identical tables agree whether they are isolated or not.
              Expect.notEqual aRows bRows "the two sources render differently, so the isolation is measurable"
          }

          test "an explicit session end releases the primed tables, and the next render re-primes" {
              // The store holds no unmanaged resource, so it is not disposable —
              // `Clear` is what an explicit session end has, and it is
              // correctness-neutral by the store's own contract. This is the leg
              // that says so rather than the comment claiming it.
              let v = rowLocalVector ()
              let current = ref v.Source

              let session, store, rendered =
                  composeSession v.Pipeline "id" current DriverServices.createPermissive

              session.Services.RenderFragment session.Tree |> ignore
              Expect.equal store.Count 1 "the render primed one site"

              store.Clear()
              Expect.equal store.Count 0 "the explicit release forgot it"

              session.Services.RenderFragment session.Tree |> ignore
              Expect.equal store.Count 1 "the next render primed the site again"

              // `Clear` resets the hit/miss counters with the entries — its own
              // documented contract — so the re-prime reads as a FIRST miss
              // rather than a second. What says it re-primed rather than read a
              // released state is that no hit was recorded at all.
              Expect.equal store.Hits 0 "it read nothing the release had dropped"
              Expect.equal store.Misses 1 "and primed afresh"

              Expect.equal
                  (List.last (rendered ()))
                  (renderRows None None v.Pipeline v.Source)
                  "and answers the same table, having paid for it"
          }

          test "the composed store carries the options the host declared" {
              // `capacity` and `identityColumn` are the two things the store
              // cannot derive for itself, so a composition that dropped either
              // would be a store that is merely correct — full price, forever,
              // or unbounded.
              let v = rowLocalVector ()
              let current = ref v.Source
              let render, _ = recordingRender v.Pipeline

              let _, store =
                  LiveTransform.initSession
                      { Capacity = 7; IdentityColumn = "id" }
                      (fun () ->
                          { Fuaran.UI.BindingSources.empty with
                              State = liveState current.Value })
                      render
                      DriverServices.createPermissive
                      sessionUpdate
                      sessionView
                      0

              Expect.equal store.Capacity 7 "the declared bound reached the store"
              Expect.equal store.IdentityColumn "id" "and so did the declared row identity"

              Expect.equal
                  LiveTransformOptions.defaults.Capacity
                  LiveTransformDefaults.Capacity
                  "the documented default is the store's own"

              Expect.equal
                  LiveTransformOptions.defaults.IdentityColumn
                  ""
                  "and declaring nothing means no row identity, which restricts nothing and is still correct"
          } ]

// ============================================================================
//  Phase 2820 — shared-source diffing, boundedness, Prepared seam, and
//  GridEditLog.chain.
// ============================================================================

let private sharedOrdersTable (rows: int) (editedRow: int option) (newValue: float) : Table =
    let valueOf i = float ((i * 7919) % 10000) / 10.0

    { Schema =
        [ Field.create "id" IntType
          Field.create "site" IntType
          Field.create "value" FloatType ]
      Columns =
        [ Column.ofInts "id" (Vector.init rows id) AllValid
          Column.ofInts "site" (Vector.init rows (fun i -> i % 24)) AllValid
          Column.ofFloats
              "value"
              (Vector.init rows (fun i ->
                  match editedRow with
                  | Some r when r = i -> newValue
                  | _ -> valueOf i))
              AllValid ] }

let private siteTopPipeline (site: int) : Transform list =
    [ Filter(Binary(Eq, Col "site", Lit(Int site)))
      Sort [ Slot.Lit "value", Desc ]
      Limit(Slot.Lit 10, Slot.Lit 0) ]

[<Tests>]
let sharedSourceDiffTests =
    testList
        "Phase 2820 — shared-source diffing in LiveTransformStore"
        [ test "N sites sharing one source compute Delta.diff once per source version, not N times" {
              let siteCount = 24
              let t0 = sharedOrdersTable 240 None 0.0
              let t1 = sharedOrdersTable 240 (Some 5) 99999.0
              let t2 = sharedOrdersTable 240 (Some 5) 100000.0
              let store = LiveTransformStore(64, "id")

              // Prime all 24 sites on t0.
              for s in 0 .. siteCount - 1 do
                  let e = store.Evaluate(sprintf "site-%02d" s, "id", siteTopPipeline s, t0) |> ok
                  Expect.isTrue e.Primed "first sight primes"

              Expect.equal store.DiffComputations 0 "priming runs no diff"
              Expect.equal store.CachedDiffs 0 "no diff cached after priming"

              // Advance site 0 to t1: one diff is computed and cached while sites 1..23 still hold t0.
              let e0 = store.Evaluate("site-00", "id", siteTopPipeline 0, t1) |> ok
              Expect.isTrue e0.Delta.IsDiffed "whole-table change takes the diffed path"
              Expect.equal store.DiffComputations 1 "site 0 computes the diff once"
              Expect.equal store.CachedDiffs 1 "shared diff stays cached while sibling sites still hold t0"

              // Advance sites 1..23 to t1: all reuse the shared diff; zero extra Delta.diff calls.
              for s in 1 .. siteCount - 1 do
                  let pipe = siteTopPipeline s
                  let e = store.Evaluate(sprintf "site-%02d" s, "id", pipe, t1) |> ok
                  Expect.isTrue e.Delta.IsDiffed (sprintf "site %d takes the diffed path" s)
                  let reference = LiveTransform.reference pipe t1 |> ok
                  expectSameTable (sprintf "site %d matches reference" s) reference e.Result

              // Non-vacuity: site 5 actually moved from t0 to t1.
              let ref0 = LiveTransform.reference (siteTopPipeline 5) t0 |> ok
              let ref1 = LiveTransform.reference (siteTopPipeline 5) t1 |> ok
              Expect.notEqual ref0 ref1 "site 5 top-10 genuinely moved on t1"

              Expect.equal store.DiffComputations 1 "24 sites advancing from t0 to t1 compute Delta.diff exactly once"

              Expect.equal
                  store.CachedDiffs
                  0
                  "once the last site leaves t0, the shared diff is evicted and no unreferenced table is held"

              // Falsifier: advancing to a second version t2 increments DiffComputations to 2 (not stuck at 1).
              for s in 0 .. siteCount - 1 do
                  store.Evaluate(sprintf "site-%02d" s, "id", siteTopPipeline s, t2)
                  |> ok
                  |> ignore

              Expect.equal store.DiffComputations 2 "a second source version computes one more diff"
              Expect.equal store.CachedDiffs 0 "and evicts again once all sites reach t2"
          }

          test "a single-site store caches no diff, and LRU eviction releases any table no site holds" {
              let t0 = sharedOrdersTable 48 None 0.0
              let t1 = sharedOrdersTable 48 (Some 5) 99999.0
              let t2 = sharedOrdersTable 48 (Some 6) 88888.0

              // Single site: no sibling holds t0 after s0 leaves, so nothing is cached.
              let solo = LiveTransformStore(8, "id")
              solo.Evaluate("only", "id", siteTopPipeline 0, t0) |> ok |> ignore
              solo.Evaluate("only", "id", siteTopPipeline 0, t1) |> ok |> ignore
              Expect.equal solo.DiffComputations 1 "solo site computed one diff"
              Expect.equal solo.CachedDiffs 0 "solo site leaves no cached diff behind"

              // Capacity-2 store: s1 and s2 prime on t0; s1 advances to t1 (cached because s2 holds t0);
              // s3 primes on t2, evicting s2 (LRU) -> t0 has no remaining site, so cached diff is pruned.
              let bounded = LiveTransformStore(2, "id")
              bounded.Evaluate("s2", "id", siteTopPipeline 2, t0) |> ok |> ignore
              bounded.Evaluate("s1", "id", siteTopPipeline 1, t0) |> ok |> ignore
              bounded.Evaluate("s1", "id", siteTopPipeline 1, t1) |> ok |> ignore
              Expect.equal bounded.CachedDiffs 1 "diff (t0 -> t1) is cached while s2 still holds t0"

              bounded.Evaluate("s3", "id", siteTopPipeline 3, t2) |> ok |> ignore
              Expect.equal bounded.CachedDiffs 0 "evicting s2 drops the last site holding t0 and prunes the cached diff"

              bounded.Clear()
              Expect.equal bounded.DiffComputations 0 "Clear resets DiffComputations"
              Expect.equal bounded.CachedDiffs 0 "Clear empties CachedDiffs"
          }

          test "PreparedLiveTransformStore preserves PreparedSources and PreparedEdit through BindingResolver" {
              // 1. Spy subclass verifies BindingResolver routes to TryEvaluatePrepared with the
              //    exact Prepared instance from State (no DataFrame.toTable downgrade).
              let t0 = sharedOrdersTable 120 None 0.0
              let p0 = DataFrame.prepare t0
              let pipe = siteTopPipeline 5
              let mutable preparedCalls = 0
              let mutable tableCalls = 0
              let mutable sawExactPrepared = false
              let inner = LiveTransformStore(16, "id")

              let spyStore =
                  { new Fuaran.UI.PreparedLiveTransformStore() with
                      override _.TryEvaluatePrepared(site, p, src) =
                          preparedCalls <- preparedCalls + 1
                          sawExactPrepared <- obj.ReferenceEquals(src, p0)
                          Some(inner.EvaluatePrepared(site, "id", p, src) |> Result.map _.Result)
                    interface Fuaran.UI.ILiveTransformStore with
                        member _.Evaluate(site, p, src) =
                            tableCalls <- tableCalls + 1
                            inner.Evaluate(site, "id", p, src) |> Result.map _.Result }

              let sourcesWith (store: Fuaran.UI.ILiveTransformStore option) (prep: Prepared) =
                  { Fuaran.UI.BindingSources.empty with
                      State = Map.ofList [ liveStateKey, Unchecked.nonNull (box prep) ]
                      LiveTransforms = store }

              let resolveRows (sources: Fuaran.UI.BindingSources) (p: Transform list) =
                  match BindingResolver.resolve<Row seq> sources (liveBinding p None) with
                  | BindingResolver.Resolved rows -> List.ofSeq rows
                  | other -> failtestf "unexpected resolution: %A" other

              let spySeam = (spyStore :> obj) :?> Fuaran.UI.ILiveTransformStore
              let viaSpy = resolveRows (sourcesWith (Some spySeam) p0) pipe
              let viaPlain = resolveRows (sourcesWith None p0) pipe
              Expect.equal viaSpy viaPlain "PreparedLiveTransformStore matches reference evaluation"
              Expect.equal preparedCalls 1 "BindingResolver dispatched to TryEvaluatePrepared"
              Expect.equal tableCalls 0 "and did not drop to ILiveTransformStore.Evaluate"
              Expect.isTrue sawExactPrepared "the exact Prepared instance from State arrived untouched"

              // 2. Fallback compatibility: a plain ILiveTransformStore (not subclassing
              //    PreparedLiveTransformStore) still works through BindingResolver.
              let mutable fallbackCalls = 0

              let plainStore =
                  { new Fuaran.UI.ILiveTransformStore with
                      member _.Evaluate(site, p, src) =
                          fallbackCalls <- fallbackCalls + 1
                          LiveTransform.reference p src }

              let viaFallback = resolveRows (sourcesWith (Some plainStore) p0) pipe
              Expect.equal viaFallback viaPlain "plain ILiveTransformStore still resolves identically"
              Expect.equal fallbackCalls 1 "plain ILiveTransformStore took the Evaluate fallback"

              // 3. Real LiveTransformStore through BindingResolver over a 4,096-row Derive-only
              //    pipeline: priming and refreshing through TryEvaluatePrepared preserves Prepared
              //    chunk sharing (<= 1,024 rows evaluated on a 1-cell edit, not 4,096).
              let bigN = 4096
              let big = sharedOrdersTable bigN None 0.0
              let derivePipe = [ Derive("doubled", Binary(Mul, Col "value", Lit(Float 2.0))) ]
              let log0 = GridEditLog.create (Actor.Human "phase-2820") 10 big
              let store = LiveTransformStore(16, "id")
              let seam = store :> Fuaran.UI.ILiveTransformStore

              // Prime via BindingResolver against log0 (no recorded edit yet).
              let r0 = resolveRows (sourcesWith (Some seam) (GridEditLog.current log0)) derivePipe
              Expect.equal r0.Length bigN "primed all rows"

              // Apply a single-cell edit via LiveTransform.applyEdit and resolve again.
              let edit: GridEdit =
                  { Key = liveStateKey
                    RowKeyField = Some "id"
                    Op = ColumnOp.SetCell("value", 2000, Float 12345.0) }

              let log1, _ =
                  match LiveTransform.applyEdit store edit log0 with
                  | Ok x -> x
                  | Error e -> failtestf "applyEdit refused: %A" e

              let r1 = resolveRows (sourcesWith (Some seam) (GridEditLog.current log1)) derivePipe
              let ref1 = resolveRows (sourcesWith None (GridEditLog.current log1)) derivePipe
              Expect.equal r1 ref1 "edited Prepared through LiveTransformStore matches reference"
              Expect.equal store.DiffComputations 0 "op-derived Prepared refresh runs zero diffs"
              Expect.equal store.Hits 1 "advanced the primed site rather than re-priming"

              // Verify chunked refresh directly through EvaluatePrepared too (one chunk of 1024, not 4096).
              let direct = LiveTransformStore(16, "id")

              direct.EvaluatePrepared("d", "id", derivePipe, GridEditLog.current log0)
              |> ok
              |> ignore

              let logDirect, _ =
                  LiveTransform.applyEdit direct edit log0 |> Result.mapError (sprintf "%A") |> ok

              let evalDirect =
                  direct.EvaluatePrepared("d", "id", derivePipe, GridEditLog.current logDirect)
                  |> ok

              Expect.isTrue evalDirect.Delta.IsOpDerived "direct EvaluatePrepared took OpDerived"

              Expect.isLessThanOrEqual
                  (Incremental.rowsEvaluated evalDirect.Footprint)
                  1024
                  "Prepared chunk sharing evaluated at most one 1024-row chunk of the 4096-row table"
          }

          test "distinct Table instances with equal cells reuse prior on both keyed and unkeyed stores" {
              let a = sharedOrdersTable 60 None 0.0
              let b = sharedOrdersTable 60 None 0.0
              Expect.isFalse (obj.ReferenceEquals(a, b)) "distinct Table instances"

              // Keyed store: goes through shared Delta.diff (unboxed) once across sites -> ReusedPrior.
              let keyed = LiveTransformStore(16, "id")

              for s in 0..3 do
                  keyed.Evaluate(sprintf "s%d" s, "id", siteTopPipeline s, a) |> ok |> ignore

              for s in 0..3 do
                  let e = keyed.Evaluate(sprintf "s%d" s, "id", siteTopPipeline s, b) |> ok
                  Expect.equal e.Footprint.Recompute ReusedPrior "identical cells yield ReusedPrior"

              Expect.equal keyed.DiffComputations 1 "4 sites diffed the identical pair once"
              Expect.equal keyed.CachedDiffs 0 "and evicted the cached diff once all 4 sites moved"

              // Unkeyed store: checks via Delta.diffByOrdinal (unboxed) -> SameSource + ReusedPrior.
              let unkeyed = LiveTransformStore(16, "")
              unkeyed.Evaluate("u", "", siteTopPipeline 0, a) |> ok |> ignore
              let eu = unkeyed.Evaluate("u", "", siteTopPipeline 0, b) |> ok
              Expect.equal eu.Delta SameSource "unkeyed identical tables report SameSource"
              Expect.equal eu.Footprint.Recompute ReusedPrior "and reuse prior without evaluating"
          }

          test "GridEditLog.chain folds oldest versions in exact FIFO order across capacities" {
              let actor = Actor.Human "phase-2820-fifo"
              let initial = sharedOrdersTable 12 None 0.0

              for cap in [ 1; 3; 7 ] do
                  let mutable log = GridEditLog.create actor cap initial

                  for i in 0..29 do
                      let op = ColumnOp.SetCell("value", i % 12, Float(float (1000 + i)))

                      let next, _ =
                          match GridEditLog.apply op log with
                          | Ok x -> x
                          | Error e -> failtestf "cap=%d i=%d apply refused: %A" cap i e

                      log <- next
                      Expect.isNone (GridEditLog.verify log) (sprintf "cap=%d i=%d chain verifies" cap i)

                      Expect.isLessThanOrEqual
                          (List.length (GridEditLog.records log))
                          cap
                          (sprintf "cap=%d i=%d records stay within bound" cap i)

                      let replayed =
                          match GridEditLog.replay log with
                          | Ok t -> t
                          | Error e -> failtestf "cap=%d i=%d replay failed: %A" cap i e

                      expectSameTable
                          (sprintf "cap=%d i=%d replay equals live table" cap i)
                          (GridEditLog.table log)
                          replayed

                  Expect.equal
                      (GridEditLog.anchor log).Seq
                      (30 - cap)
                      (sprintf "cap=%d anchor seq matches folded count" cap)
          } ]
