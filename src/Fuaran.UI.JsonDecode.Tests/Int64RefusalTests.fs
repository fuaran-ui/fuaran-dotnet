module Fuaran.UI.JsonDecode.Tests.Int64Refusal

// The 64-bit integer column is Fuaran.Core's (0.48.0): a `ColumnType` tagged
// `int64` and a cell `{"$type":"Int64","value":"<digits>"}`. The UI wire does
// not define it, so a document that embeds either is refused BY NAME, at the
// member the column codec would have refused it at before Core knew the type,
// and with the same code. Every reading refuses it: strict, lenient, and an
// admission policy. The spellings below are what Core's and Compute's own
// encoders write, so the refusal is of the real shape, not an approximation.

open Expecto
open Fuaran.UI.KindPolicy
open Fuaran.UI.Ops
open Fuaran.UI.Ops.JsonDecode

let private int64Table =
    """{"columns":{"n":{"validity":[true,true],"values":["9007199254740993","-9223372036854775808"]}},"schema":[{"name":"n","type":"int64"}]}"""

let private intTable =
    """{"columns":{"n":{"validity":[true,true],"values":[1,2]}},"schema":[{"name":"n","type":"int"}]}"""

/// A count-badge node whose label is a Transform over `source` through `pipeline`.
let private transform (source: string) (pipeline: string) =
    sprintf
        """{"id":"b","kind":{"$type":"Badge","label":{"$type":"Bound","binding":{"$type":"Transform","pipeline":%s,"source":%s}}}}"""
        pipeline
        source

/// A Markdown node whose text is an Expr binding over `expr`.
let private expr (e: string) =
    sprintf """{"id":"m","kind":{"$type":"Markdown","text":{"$type":"Bound","binding":{"$type":"Expr","expr":%s}}}}""" e

let private castToInt64 =
    """[{"$type":"derive","expr":{"$type":"cast","expr":{"$type":"lit","cell":{"$type":"Int","value":1}},"type":"int64"},"name":"m"}]"""

let private filterOnInt64Literal =
    """[{"$type":"filter","pred":{"$type":"binary","left":{"$type":"col","name":"n"},"op":"gt","right":{"$type":"lit","cell":{"$type":"Int64","value":"9007199254740993"}}}}]"""

let private joinOnInt64Table =
    sprintf """[{"$type":"join","how":"inner","on":[{"a":"n","b":"n"}],"source":%s}]""" int64Table

let private lenient =
    DecodePolicy.admitAll |> DecodePolicy.withRecovery Recovery.Lenient

let private admission =
    Policy.excluding "int64-refusal" [ "Text"; "Custom"; "Mount" ]

/// The one refusal every reading must give: WRONG_TYPE, at the member whose
/// suffix is `member`, naming `int64` and saying the UI wire has no such type.
let private expectRefused (label: string) (memberSuffix: string) (json: string) =
    let check (reading: string) (r: Result<'a, DecodeError>) =
        match r with
        | Ok _ -> failtestf "%s (%s): decoded, but the UI wire defines no 64-bit integer" label reading
        | Error e ->
            Expect.equal e.Code "WRONG_TYPE" (sprintf "%s (%s): the code" label reading)

            Expect.isTrue
                (e.Path.EndsWith memberSuffix)
                (sprintf "%s (%s): the path %s ends at %s" label reading e.Path memberSuffix)

            Expect.stringContains e.Message "int64" (sprintf "%s (%s): the refusal names int64" label reading)

            Expect.stringContains
                e.Message
                "not a UI wire"
                (sprintf "%s (%s): the refusal says the UI wire has no such type" label reading)

    check "strict" (JsonDecode.decodeNodeObj json)
    check "lenient" (JsonDecode.decodeNodeObjWithPolicy lenient json)

    match JsonDecode.decodeNodeObjWithDefects admission json with
    | Ok _ -> failtestf "%s (admission): decoded" label
    | Error defects ->
        Expect.exists
            defects
            (fun d -> d.Code = "WRONG_TYPE" && d.Message.Contains "int64")
            (sprintf "%s (admission): one defect names int64" label)

let private expectDecodes (label: string) (json: string) =
    match JsonDecode.decodeNodeObj json with
    | Ok _ -> ()
    | Error e -> failtestf "%s: the control must decode, got %A" label e

[<Tests>]
let tests =
    testList
        "Fuaran.UI.Ops.JsonDecode — an embedded 64-bit integer is refused by name"
        [ test "an int64 column in an embedded Transform source" {
              expectRefused "embedded source" ".source" (transform int64Table "[]")
              expectDecodes "the same table at int" (transform intTable "[]")
          }

          test "an int64 column in a live State source's carried table" {
              let live = sprintf """{"$type":"State","defaultValue":%s,"key":"k"}""" int64Table

              expectRefused "live source" ".source" (transform live "[]")
          }

          test "a cast to int64 in a pipeline step" {
              expectRefused "cast" ".pipeline" (transform intTable castToInt64)
              expectDecodes "the same cast to int" (transform intTable (castToInt64.Replace("\"int64\"", "\"int\"")))
          }

          test "an Int64 literal cell in a pipeline predicate" {
              expectRefused "literal" ".pipeline" (transform intTable filterOnInt64Literal)
          }

          test "an int64 column in a join operand's embedded table" {
              expectRefused "join operand" ".pipeline" (transform intTable joinOnInt64Table)
          }

          test "an Int64 literal cell in an Expr binding" {
              expectRefused
                  "Expr literal"
                  ".expr"
                  (expr """{"$type":"lit","cell":{"$type":"Int64","value":"-9223372036854775808"}}""")

              expectDecodes "the same Expr at Int" (expr """{"$type":"lit","cell":{"$type":"Int","value":1}}""")
          }

          test "a cast to int64 inside an Expr binding" {
              expectRefused
                  "Expr cast"
                  ".expr"
                  (expr """{"$type":"cast","expr":{"$type":"lit","cell":{"$type":"Int","value":1}},"type":"int64"}""")
          }

          test "the refusal names the site inside the member, from the member's own name" {
              let siteOf (json: string) =
                  match JsonDecode.decodeNodeObj json with
                  | Error e -> e.Message
                  | Ok _ -> failtest "decoded"

              Expect.stringContains
                  (siteOf (transform int64Table "[]"))
                  "int64 at source.schema[0].type "
                  "the schema entry"

              Expect.stringContains
                  (siteOf (transform intTable castToInt64))
                  "int64 at pipeline[0].expr.type "
                  "the cast's target"

              Expect.stringContains
                  (siteOf (transform intTable filterOnInt64Literal))
                  "int64 at pipeline[0].pred.right.cell (an Int64 cell) "
                  "the literal cell"
          }

          test "an int64 table in a live Selection source's default is refused by name" {
              let selection =
                  sprintf """{"$type":"Selection","defaultValue":%s,"field":"n","nodeId":"g"}""" int64Table

              expectRefused "Selection default" ".source" (transform selection "[]")

              Expect.stringContains
                  (match JsonDecode.decodeNodeObj (transform selection "[]") with
                   | Error e -> e.Message
                   | Ok _ -> "decoded")
                  "int64 at source.defaultValue.schema[0].type "
                  "the default's schema entry"
          } ]

// A type tag counts only where the column model puts one: a table's schema
// entry, or a cast's target. A value in a document's data is never a type, so a
// string column called `type` holding the text `int64` is ordinary data, and an
// object shaped like an Int64 cell in a table's values is the codec's to judge.
let private rowMajor =
    """[{"name":"id","type":"int64"},{"name":"n","type":"int"}]"""

let private singleRow = """{"name":"id","type":"int64"}"""

let private columnar =
    """{"columns":{"name":["id"],"type":["int64"]},"schema":[{"name":"name","type":"string"},{"name":"type","type":"string"}]}"""

let private selectionOver (data: string) =
    transform (sprintf """{"$type":"Selection","defaultValue":%s,"field":"name","nodeId":"g"}""" data) "[]"

let private stateOver (data: string) =
    transform (sprintf """{"$type":"State","defaultValue":%s,"key":"k"}""" data) "[]"

let private expectNotRefusedByName (label: string) (json: string) =
    let check (reading: string) (r: Result<'a, DecodeError>) =
        match r with
        | Ok _ -> ()
        | Error e ->
            Expect.isFalse
                (e.Message.Contains "not a UI wire")
                (sprintf "%s (%s): data is not a type, but it was refused as one: %s" label reading e.Message)

    check "strict" (JsonDecode.decodeNodeObj json)
    check "lenient" (JsonDecode.decodeNodeObjWithPolicy lenient json)

[<Tests>]
let dataIsNotATypeTests =
    testList
        "Fuaran.UI.Ops.JsonDecode — data spelling int64 is data, not a type"
        [ test "row-major rows with a string column called type decode under a Selection default" {
              expectDecodes "Selection, row-major" (selectionOver rowMajor)
          }

          test "a single row with a string member called type decodes under a Selection default" {
              expectDecodes "Selection, single row" (selectionOver singleRow)
          }

          test "a scalar Selection default spelling int64 decodes" {
              expectDecodes "Selection, scalar" (selectionOver "\"int64\"")
          }

          test "the same rows decode under a State source" { expectDecodes "State, row-major" (stateOver rowMajor) }

          test "the same rows decode as an embedded source" {
              expectDecodes "Data, row-major" (transform rowMajor "[]")
              expectDecodes "Data, columnar" (transform columnar "[]")
          }

          test "the same rows decode as a join operand" {
              let join =
                  sprintf """[{"$type":"join","how":"inner","on":[{"a":"n","b":"n"}],"source":%s}]""" columnar

              expectDecodes "join operand, columnar" (transform intTable join)
          }

          test "a row-major join operand is the codec's refusal, not an int64 one" {
              let join =
                  sprintf """[{"$type":"join","how":"inner","on":[{"a":"n","b":"n"}],"source":%s}]""" rowMajor

              expectNotRefusedByName "join operand, row-major" (transform intTable join)
          }

          test "an object shaped like an Int64 cell in a table's values is not a cell" {
              let cellShaped = """[{"name":{"$type":"Int64","value":"5"}}]"""

              expectNotRefusedByName "Selection, cell-shaped value" (selectionOver cellShaped)
              expectNotRefusedByName "Data, cell-shaped value" (transform cellShaped "[]")

              let join =
                  sprintf
                      """[{"$type":"join","how":"inner","on":[{"a":"n","b":"n"}],"source":%s}]"""
                      """{"columns":{"n":[{"$type":"Int64","value":"5"}]},"schema":[{"name":"n","type":"string"}]}"""

              expectNotRefusedByName "join operand, cell-shaped value" (transform intTable join)
          }

          test "a string literal spelling int64 in a pipeline is data" {
              let filter =
                  """[{"$type":"filter","pred":{"$type":"binary","left":{"$type":"col","name":"n"},"op":"eq","right":{"$type":"lit","cell":{"$type":"Str","value":"int64"}}}}]"""

              expectNotRefusedByName "Str literal" (transform intTable filter)
          } ]
