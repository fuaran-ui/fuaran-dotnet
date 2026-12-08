module Fuaran.UI.Tests.BindingReadSet

// ============================================================================
//  Phase 2007 — a tree's binding read-set against a table schema
//  (`Fuaran.UI.BindingReadSet`).
//
//  Four things are under test:
//
//   1. WHAT THE READ-SET SAYS over the corpus node fixtures that bind to named
//      tables: a grid over a query, a chart over a `ref` pipeline beside a grid
//      over a query of the same name, a grid and a badge sharing one state key,
//      a fragment's grid over a `ref`, and a `Custom` node reported opaque.
//   2. LINEAGE through a pipeline: a column read only inside a `Derive`, one
//      read only inside a predicate, a join's other table read through a
//      projection's rename, a computed column NOT attributed to the table, a
//      dangling read under a closed walk and none under an open one, a sort key
//      a param names reported as unnamed.
//   3. THE COMPARISON: each of the four verdicts, with the column and the type
//      behind it, and the opaque bindings carried beside the verdicts.
//   4. A SWEEP over the whole `nodes/` family: total, deterministic, and every
//      reported column belongs to a table the tree names.
// ============================================================================

open System.IO
open Expecto
open Fuaran.Core
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.BindingReadSet

// ── decoding ────────────────────────────────────────────────────────────────

let private nodesDir () : string option =
    Fuaran.Tests.CorpusRoot.tryFind ()
    |> Option.map (fun r -> Path.Combine(r, "nodes"))
    |> Option.filter Directory.Exists

let private decodeJson (what: string) (json: string) : Node<obj> =
    match Fuaran.UI.Ops.JsonDecode.decodeNodeObj json with
    | Ok node -> node
    | Error e -> failtestf "%s failed to decode: %s at %s" what e.Code e.Path

let private fixture (dir: string) (stem: string) : Node<obj> =
    decodeJson stem (File.ReadAllText(Path.Combine(dir, stem + ".json")))

let private withCorpus (f: string -> unit) =
    match nodesDir () with
    | None -> skiptest Fuaran.Tests.CorpusRoot.AbsentSkipReason
    | Some d -> f d

// ── schemas and readings ────────────────────────────────────────────────────

let private schema (fields: (string * ColumnType) list) : Schema =
    fields |> List.map (fun (n, t) -> Field.create n t)

let private col (source: TableSource) (name: string) (ty: ColumnType) : ColumnRead =
    { Source = source
      Column = name
      Type = ty }

/// (node, slot, columns) for every binding read, in read-set order.
let private reads (rs: ReadSet) : (string * string option * ColumnRead list) list =
    rs.Reads |> List.map (fun r -> r.NodeId, r.Slot, r.Columns)

let private readOf (rs: ReadSet) (nodeId: string) : BindingRead =
    match rs.Reads |> List.filter (fun r -> r.NodeId = nodeId) with
    | [ r ] -> r
    | other -> failtestf "expected one read for '%s', found %d" nodeId (List.length other)

let private box' (children: string list) : string =
    """{"id":"root","kind":{"$type":"Box","children":["""
    + String.concat "," children
    + """],"layout":{"$type":"Auto"},"role":"Dashboard"}}"""

let private textColumn (field: string) : string =
    """{"field":"""
    + "\""
    + field
    + "\""
    + ""","kind":{"$type":"Text"},"label":"""
    + "\""
    + field
    + "\"}"

let private grid (id: string) (fields: string list) (source: string) : string =
    """{"id":"""
    + "\""
    + id
    + "\""
    + ""","kind":{"$type":"DataGrid","columns":["""
    + String.concat "," (fields |> List.map textColumn)
    + """],"source":"""
    + source
    + "}}"

let private colRef (name: string) : string =
    """{"$type":"col","name":""" + "\"" + name + "\"}"

// ── the corpus fixtures that bind to named tables ───────────────────────────

let private settlements = TableSource.Query "settlements"

let private corpusTests =
    testList
        "the corpus fixtures that bind to named tables"
        [ test "a grid over a query reads its column fields and its row key, at the declared types" {
              withCorpus (fun d ->
                  let tree = fixture d "grid-exportable-1"

                  let declared =
                      schema [ "reference", StringType; "amount", DecimalType; "settled", BoolType ]

                  let rs = BindingReadSet.ofTable settlements declared tree

                  Expect.equal
                      (reads rs)
                      [ "grid-exportable-1",
                        Some "source",
                        [ col settlements "reference" StringType; col settlements "amount" DecimalType ] ]
                      "the grid reads reference and amount; the row key is reference again; settled is unread"

                  Expect.equal (readOf rs "grid-exportable-1").Kind "DataGrid" "the reader's wire kind"
                  Expect.isEmpty rs.Opaque "nothing in the grid is opaque")
          }

          test "a chart over a ref pipeline and a grid over a query of the same name read two tables" {
              withCorpus (fun d ->
                  let tree = fixture d "binding-check-unchecked"
                  let spendRef = TableSource.Ref "spend"
                  let spendQuery = TableSource.Query "spend"

                  let schemas =
                      Map.ofList
                          [ spendRef, schema [ "region", StringType; "revenue", FloatType; "amount", IntType ]
                            spendQuery, schema [ "region", StringType; "revenue", FloatType ] ]

                  let rs = BindingReadSet.ofTree schemas tree

                  Expect.equal
                      (reads rs)
                      [ "spend-chart",
                        Some "source",
                        [ col spendRef "amount" IntType
                          col spendRef "region" StringType
                          col spendRef "revenue" FloatType ]
                        "spend-grid",
                        Some "source",
                        [ col spendQuery "region" StringType; col spendQuery "revenue" FloatType ] ]
                      "the chart's filter reads amount (a predicate-only read), then its x and its series; the grid reads its fields from the query"

                  Expect.equal
                      (BindingReadSet.sourcesOf tree)
                      [ spendQuery; spendRef ]
                      "the tree names both tables, the direct row feed first")
          }

          test "a grid over a state key and a badge counting the same key both read the shared column" {
              withCorpus (fun d ->
                  let tree = fixture d "shared-source-seeded-pair"
                  let members = TableSource.State "members"

                  let rs =
                      BindingReadSet.ofTable members (schema [ "team", StringType; "lead", StringType ]) tree

                  Expect.equal
                      (reads rs)
                      [ "member-grid", Some "source", [ col members "team" StringType ]
                        "member-count", None, [ col members "team" StringType ] ]
                      "the grid shows team; the badge's count reads team inside its groupBy"

                  Expect.equal (readOf rs "member-count").Kind "Badge" "a Transform in a badge's label")
          }

          test "a fragment's grid over a ref reads through an empty pipeline" {
              withCorpus (fun d ->
                  let tree = fixture d "frag-stdlib-refinable-table"
                  let rows = TableSource.Ref "table-rows"

                  let rs =
                      BindingReadSet.ofTable rows (schema [ "id", StringType; "column-1", StringType ]) tree

                  Expect.equal
                      (reads rs)
                      [ "refinable-table-grid",
                        Some "source",
                        [ col rows "column-1" StringType; col rows "id" StringType ] ]
                      "the column field, then the row key")
          }

          test "a Custom node is reported opaque, never as reading nothing" {
              withCorpus (fun d ->
                  let tree = fixture d "custom-1"
                  let rs = BindingReadSet.ofTree Map.empty tree

                  Expect.equal
                      (rs.Opaque |> List.map (fun o -> o.NodeId, o.Kind))
                      [ tree.Id, "Custom" ]
                      "the Custom node is opaque"

                  Expect.isEmpty rs.Reads "and it is not a read of nothing")
          } ]

// ── lineage through a pipeline ──────────────────────────────────────────────

let private orders = TableSource.State "orders"

let private ordersSchema: Schema =
    schema
        [ "region", StringType
          "price", IntType
          "qty", IntType
          "status", StringType
          "note", StringType ]

/// A grid over `orders` whose `total` column exists only as a `Derive` of price
/// and qty, behind a filter on status that the projection then drops.
let private deriveTree: Node<obj> =
    let pipeline =
        """[{"$type":"derive","name":"total","expr":{"$type":"binary","left":"""
        + colRef "price"
        + ""","op":"mul","right":"""
        + colRef "qty"
        + """}},{"$type":"filter","pred":{"$type":"binary","left":"""
        + colRef "status"
        + ""","op":"eq","right":{"$type":"lit","cell":{"$type":"Str","value":"open"}}}},"""
        + """{"$type":"project","columns":[{"a":"region","b":"region"},{"a":"total","b":"total"}]}]"""

    decodeJson
        "derive tree"
        (box'
            [ grid
                  "order-grid"
                  [ "region"; "total" ]
                  ("""{"$type":"Transform","pipeline":"""
                   + pipeline
                   + ""","source":{"$type":"State","key":"orders"}}""") ])

let private lineageTests =
    testList
        "lineage through a pipeline"
        [ test "a column reached only through a Derive is read; the derived column is not the table's" {
              let rs = BindingReadSet.ofTable orders ordersSchema deriveTree
              let r = readOf rs "order-grid"

              Expect.equal
                  r.Columns
                  [ col orders "price" IntType
                    col orders "qty" IntType
                    col orders "status" StringType
                    col orders "region" StringType ]
                  "price and qty through the derive, status inside the predicate alone, region at the grid; total is computed and note is unread"

              Expect.isEmpty r.Dangling "every name the binding reads is provided"
              Expect.equal r.Slot (Some "source") "the grid's row feed"
          }

          test "a join's other table is read through a projection's rename" {
              let ordersRef = TableSource.Ref "orders"
              let customers = TableSource.Ref "customers"

              let pipeline =
                  """[{"$type":"join","source":{"ref":"customers","schema":[]},"on":[{"a":"cid","b":"id"}],"how":"left"},"""
                  + """{"$type":"project","columns":[{"a":"name","b":"customer"},{"a":"amount","b":"amount"}]}]"""

              let tree =
                  decodeJson
                      "join tree"
                      (box'
                          [ grid
                                "joined"
                                [ "customer"; "amount" ]
                                ("""{"$type":"Transform","pipeline":"""
                                 + pipeline
                                 + ""","source":{"ref":"orders","schema":[]}}""") ])

              let schemas =
                  Map.ofList
                      [ ordersRef, schema [ "cid", IntType; "amount", FloatType ]
                        customers, schema [ "id", IntType; "name", StringType; "email", StringType ] ]

              let rs = BindingReadSet.ofTree schemas tree

              Expect.equal
                  (readOf rs "joined").Columns
                  [ col ordersRef "cid" IntType
                    col customers "id" IntType
                    col customers "name" StringType
                    col ordersRef "amount" FloatType ]
                  "the join's keys on both sides, then the projection's sources in its order; customer is the customers table's name, renamed"
          }

          test "a name nothing provides is dangling under a closed walk, and an ignorance under an open one" {
              let closed =
                  decodeJson "closed" (box' [ grid "g" [ "region"; "missing" ] """{"$type":"State","key":"orders"}""" ])

              Expect.equal
                  (readOf (BindingReadSet.ofTable orders ordersSchema closed) "g").Dangling
                  [ "missing" ]
                  "the declared table is closed, so its absence is a fact"

              // A join to an undeclared table opens the walk: 'missing' may be one of its columns.
              let opened =
                  decodeJson
                      "open"
                      (box'
                          [ grid
                                "g"
                                [ "region"; "missing" ]
                                ("""{"$type":"Transform","pipeline":[{"$type":"join","source":{"ref":"elsewhere","schema":[]},"on":[{"a":"region","b":"region"}],"how":"left"}],"""
                                 + """"source":{"$type":"State","key":"orders"}}""") ])

              let r = readOf (BindingReadSet.ofTable orders ordersSchema opened) "g"
              Expect.isEmpty r.Dangling "under an open walk nothing is concluded from an absence"
              Expect.equal r.Columns [ col orders "region" StringType ] "the visible read still counts"
          }

          test "a sort key a param names is an unnamed read" {
              let tree =
                  decodeJson
                      "sort by param"
                      (box'
                          [ grid
                                "g"
                                [ "region" ]
                                ("""{"$type":"Transform","params":[{"name":"by","from":{"$type":"State","key":"sort-column"}}],"""
                                 + """"pipeline":[{"$type":"sort","by":[{"column":{"$param":"by"},"dir":"asc"}]}],"""
                                 + """"source":{"$type":"State","key":"orders"}}""") ])

              let r = readOf (BindingReadSet.ofTable orders ordersSchema tree) "g"

              Expect.equal
                  r.Unnamed
                  [ "step 0 (sort) orders by the column the param 'by' names at run time" ]
                  "the key is chosen at run time"
          }

          test "an empty yFields over a query reads every numeric column but x" {
              let sales = TableSource.Query "sales"

              let tree =
                  decodeJson
                      "chart"
                      (box'
                          [ """{"id":"c","kind":{"$type":"Chart","kind":"Line","source":{"$type":"Query","name":"sales"},"xField":"month","yFields":[]}}""" ])

              let declared =
                  schema
                      [ "month", DateType
                        "north", IntType
                        "label", StringType
                        "south", DecimalType
                        "flag", BoolType ]

              Expect.equal
                  (readOf (BindingReadSet.ofTable sales declared tree) "c").Columns
                  [ col sales "month" DateType
                    col sales "north" IntType
                    col sales "south" DecimalType ]
                  "x, then the numeric series in schema order; text and boolean columns are not series"
          } ]

// ── opaque bindings ─────────────────────────────────────────────────────────

let private opaqueTests =
    testList
        "bindings the analysis cannot see into"
        [ test "a capability row feed, a closure-computed column and row key, and an unnamed live source" {
              let tree =
                  decodeJson
                      "opaque"
                      (box'
                          [ grid
                                "by-capability"
                                [ "region" ]
                                """{"$type":"Invoke","capabilityId":"rows.fetch","args":[]}"""
                            """{"id":"closures","kind":{"$type":"DataGrid","rowKey":"<closure>","columns":[{"kind":{"$type":"Text"},"label":"Computed","value":"<closure>"}],"source":{"$type":"State","key":"orders"}}}"""
                            grid
                                "by-selection"
                                [ "region" ]
                                """{"$type":"Transform","pipeline":[],"source":{"$type":"Selection","nodeId":"closures"}}""" ])

              let rs = BindingReadSet.ofTable orders ordersSchema tree

              Expect.equal
                  (rs.Opaque |> List.map (fun o -> o.NodeId, o.Reason))
                  [ "by-capability", "its rows come from the host capability 'rows.fetch'"
                    "closures", "grid column 'Computed' computes its cell from the row with a host closure"
                    "closures", "the grid computes its row key from the row with a host closure"
                    "by-selection", "a live Transform whose source is not a named table (a State, Query or ref source)" ]
                  "each is reported with its reason"

              Expect.equal
                  (reads rs)
                  [ "closures", Some "source", [] ]
                  "the closure grid still reads the declared table, through columns no field names"
          } ]

// ── the comparison ──────────────────────────────────────────────────────────

let private verdictOf (candidate: Schema) : SchemaVerdict =
    let rs = BindingReadSet.ofTable orders ordersSchema deriveTree

    match (BindingReadSet.against (Map.ofList [ orders, candidate ]) rs).Verdicts with
    | [ v ] -> v.Verdict
    | other -> failtestf "expected one verdict, found %d" (List.length other)

let private without (name: string) (s: Schema) : Schema =
    s |> List.filter (fun f -> f.Name <> name)

let private comparisonTests =
    testList
        "the comparison against a candidate schema"
        [ test "an unread column dropped or retyped leaves the binding unaffected" {
              Expect.equal (verdictOf (without "note" ordersSchema)) SchemaVerdict.Unaffected "note is unread"

              Expect.equal
                  (verdictOf (
                      ordersSchema
                      |> List.map (fun f -> if f.Name = "note" then Field.create "note" IntType else f)
                  ))
                  SchemaVerdict.Unaffected
                  "a type change nobody reads"
          }

          test "a column added is a widening, with the column and its type" {
              Expect.equal
                  (verdictOf (ordersSchema @ [ Field.create "discount" FloatType ]))
                  (SchemaVerdict.Widened
                      [ { Source = orders
                          Column = "discount"
                          Type = FloatType } ])
                  "the binding reads none of what was added"
          }

          test "a column read only through the Derive changing type is a type change" {
              Expect.equal
                  (verdictOf (
                      ordersSchema
                      |> List.map (fun f ->
                          if f.Name = "price" then
                              Field.create "price" FloatType
                          else
                              f)
                  ))
                  (SchemaVerdict.TypeChanged
                      [ { Read = col orders "price" IntType
                          Candidate = FloatType } ])
                  "price is read inside the derive"
          }

          test "a column read only through the Derive or the predicate removed or renamed breaks the binding" {
              Expect.equal
                  (verdictOf (without "qty" ordersSchema))
                  (SchemaVerdict.Broken [ col orders "qty" IntType ])
                  "qty is gone"

              Expect.equal
                  (verdictOf (
                      ordersSchema
                      |> List.map (fun f ->
                          if f.Name = "status" then
                              Field.create "state" StringType
                          else
                              f)
                  ))
                  (SchemaVerdict.Broken [ col orders "status" StringType ])
                  "a rename is a removal"
          }

          test "a removal outranks a type change, and the opaque bindings ride beside the verdicts" {
              let candidate =
                  ordersSchema
                  |> without "qty"
                  |> List.map (fun f ->
                      if f.Name = "price" then
                          Field.create "price" FloatType
                      else
                          f)

              Expect.equal
                  (verdictOf candidate)
                  (SchemaVerdict.Broken [ col orders "qty" IntType ])
                  "broken is the stronger verdict"

              let tree =
                  decodeJson
                      "mixed"
                      (box'
                          [ grid "plain" [ "region" ] """{"$type":"State","key":"orders"}"""
                            grid
                                "by-capability"
                                [ "region" ]
                                """{"$type":"Invoke","capabilityId":"rows.fetch","args":[]}""" ])

              let comparison =
                  BindingReadSet.ofTable orders ordersSchema tree
                  |> BindingReadSet.against (Map.ofList [ orders, without "region" ordersSchema ])

              Expect.equal
                  (comparison.Verdicts |> List.map (fun v -> v.Read.NodeId, v.Verdict))
                  [ "plain", SchemaVerdict.Broken [ col orders "region" StringType ] ]
                  "the readable grid is classified"

              Expect.equal
                  (comparison.Opaque |> List.map _.NodeId)
                  [ "by-capability" ]
                  "the capability grid is carried as opaque, not as unaffected"
          }

          test "a table the candidates do not name is unchanged" {
              let rs = BindingReadSet.ofTable orders ordersSchema deriveTree

              Expect.equal
                  ((BindingReadSet.against (Map.ofList [ TableSource.State "elsewhere", [] ]) rs).Verdicts
                   |> List.map _.Verdict)
                  [ SchemaVerdict.Unaffected ]
                  "nothing the binding reads was replaced"
          } ]

// ── the sweep ───────────────────────────────────────────────────────────────

let private sweepTests =
    testList
        "every node fixture"
        [ test "the read-set is total and deterministic, and reads only tables the tree names" {
              withCorpus (fun d ->
                  let files =
                      Directory.GetFiles(d, "*.json")
                      |> Array.map (fun p -> Path.GetFileNameWithoutExtension p |> string)
                      |> Array.sort
                      |> List.ofArray

                  let mutable readers = 0

                  for stem in files do
                      match
                          Fuaran.UI.Ops.JsonDecode.decodeNodeObj (File.ReadAllText(Path.Combine(d, stem + ".json")))
                      with
                      | Error _ -> () // a refusal fixture: the decoder's subject, not this one
                      | Ok tree ->
                          let sources = BindingReadSet.sourcesOf tree
                          // Every named table declared with no columns: every read the tree makes of one is then dangling.
                          let schemas = sources |> List.map (fun s -> s, []) |> Map.ofList
                          let first = BindingReadSet.ofTree schemas tree

                          let again =
                              BindingReadSet.ofTree
                                  schemas
                                  (decodeJson stem (File.ReadAllText(Path.Combine(d, stem + ".json"))))

                          Expect.equal again first (sprintf "%s: the read-set is deterministic" stem)

                          for r in first.Reads do
                              Expect.isEmpty r.Columns (sprintf "%s: no column of an empty table is read" stem)

                          // Declared again with every name the tree read and nothing provided: each column
                          // read is then of a table the tree names, under a name the tree reads.
                          let names = first.Reads |> List.collect _.Dangling |> List.distinct

                          let second =
                              BindingReadSet.ofTree
                                  (sources
                                   |> List.map (fun s -> s, names |> List.map (fun n -> Field.create n StringType))
                                   |> Map.ofList)
                                  tree

                          for r in second.Reads do
                              for c in r.Columns do
                                  Expect.contains
                                      sources
                                      c.Source
                                      (sprintf "%s: %s reads a table the tree names" stem r.NodeId)

                                  Expect.contains
                                      names
                                      c.Column
                                      (sprintf "%s: %s reads a name the tree reads" stem r.NodeId)

                          readers <- readers + List.length first.Reads

                  Expect.isGreaterThan readers 10 "the sweep reaches the corpus's table readers")
          } ]

[<Tests>]
let tests =
    testList
        "Phase 2007 — a tree's binding read-set against a table schema"
        [ corpusTests; lineageTests; opaqueTests; comparisonTests; sweepTests ]
