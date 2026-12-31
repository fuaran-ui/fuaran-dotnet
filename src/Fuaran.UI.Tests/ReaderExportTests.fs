module Fuaran.UI.Tests.ReaderExport

// ============================================================================
//  The reader's export of a chart, the host's say over it, and the server's
//  no-script link (Phase 2768).
//
//  A chart's file is the values its marks were drawn from, in canonical text
//  (`GridExport`'s header records the decision). Every claim here is a claim
//  about BYTES: the expected strings are the ones the TypeScript twin
//  (`@fuaran-ui/renderer`'s `readerExport.ts`) is held to by its own suite, for
//  the same tree and data, which is what keeps the two renderers' files
//  byte-identical.
// ============================================================================

open Expecto
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer

/// A cell, boxed as non-null.
let private o (x: 'T) : obj = x :> obj

let private row (cells: (string * obj) list) : Map<string, obj> = Map.ofList cells

let private chartOf (kind: ChartKind) (x: string) (ys: string list) (rows: Map<string, obj> list) : ChartSpec<obj> =
    { Defaults.chart<obj> with
        Kind = kind
        Source = Binding.Static(Some(Seq.ofList rows))
        XField = x
        YFields = ys
        Exportable = true }

/// The file the client's control hands over for a chart over these rows.
let private chartFile (spec: ChartSpec<obj>) (rows: Map<string, obj> list) : string option =
    GridExport.chartRecords spec (Charts.tableModel spec rows) (Charts.sortedRows spec rows)
    |> Option.map (fun (headers, records) -> GridExport.document headers records)

let private bom = GridExport.byteOrderMark

let private serverRender (policy: RenderPolicy) (node: Node<obj>) : string =
    Fuaran.UI.Renderer.Server.Render.renderWithPolicy
        policy
        Fuaran.UI.Renderer.Server.Registry.empty
        BindingResolver.empty
        node

/// A static grid node: the chart constructor's node, holding a grid.
let private staticGrid (id: string) (headers: string list) (rows: string list list) : Node<obj> =
    { Fuaran.chart id Defaults.chart<obj> with
        Kind =
            NodeKind.DataGrid
                { Defaults.dataGrid<obj> with
                    Exportable = true
                    StaticRows =
                        Some
                            { Citations = []
                              Headers = headers |> List.map TextSource.Literal
                              RowAction = None
                              Rows = rows |> List.map (List.map TextSource.Literal)
                              Sortable = None
                              DefaultSort = None } } }

let private contains (needle: string) (haystack: string) = haystack.Contains needle

/// The CSV a server link carries, decoded from its `href`.
let private linkFile (html: string) : string option =
    let marker = "href=\"data:text/csv;charset=utf-8,"
    let at = html.IndexOf marker

    if at < 0 then
        None
    else
        let start = at + marker.Length
        let stop = html.IndexOf('"', start)
        Some(System.Uri.UnescapeDataString(html.Substring(start, stop - start)))

let private refused =
    { RenderPolicy.defaults with
        ReaderExport = ReaderExportPolicy.Refuse }

[<Tests>]
let tests =
    testList
        "reader export (Phase 2768)"
        [ testList
              "canonicalCell — the value, never its display"
              [ test "a number is spelled as JavaScript's String(x) spells it" {
                    Expect.equal (GridExport.canonicalCell (CellValue.Numeric 1250.5)) "1250.5" "plain"
                    Expect.equal (GridExport.canonicalCell (CellValue.Numeric -3.0)) "-3" "an integral double"

                    Expect.equal
                        (GridExport.canonicalCell (CellValue.Numeric(0.1 + 0.2)))
                        "0.30000000000000004"
                        "the shortest round-trip digits, not a rounding"

                    Expect.equal (GridExport.canonicalCell (CellValue.Numeric 1e21)) "1e+21" "exponent form from 1e21"

                    Expect.equal
                        (GridExport.canonicalCell (CellValue.Numeric 1e16))
                        "10000000000000000"
                        "positional below 1e21"
                }
                test "a decimal keeps its digits, a date its UTC instant, a bool its word, a null nothing" {
                    Expect.equal (GridExport.canonicalCell (CellValue.Decimal "12.50")) "12.50" "exact digits"

                    Expect.equal
                        (GridExport.canonicalCell (
                            CellValue.Date(System.DateTimeOffset(2026, 1, 2, 0, 30, 0, System.TimeSpan.FromHours 1.0))
                        ))
                        "2026-01-01T23:30:00.000Z"
                        "toISOString's spelling"

                    Expect.equal (GridExport.canonicalCell (CellValue.Bool true)) "true" "bool"
                    Expect.equal (GridExport.canonicalCell CellValue.Empty) "" "a null is an empty field, never a zero"
                } ]

          testList
              "chartRecords — the plotted columns, every plotted row, in drawing order"
              [ test "delimiter, quote and line break in a value; a missing value; a negative" {
                    let rows =
                        [ row [ "q", o "Q1, East"; "rev", o 1250.5 ]
                          row [ "q", o "Say \"hi\""; "rev", o -3.0 ]
                          row [ "q", o "line\nbreak" ] ]

                    Expect.equal
                        (chartFile (chartOf ChartKind.Bar "q" [ "rev" ] rows) rows)
                        (Some(
                            bom
                            + "q,rev\r\n\"Q1, East\",1250.5\r\n\"Say \"\"hi\"\"\",-3\r\n\"line\nbreak\","
                        ))
                        "RFC 4180 quoting, canonical numbers, an empty cell for the missing value"
                }
                test "a date column exports as its instant" {
                    let rows =
                        [ row
                              [ "day", o (System.DateTimeOffset(2026, 3, 1, 9, 0, 0, System.TimeSpan.Zero))
                                "n", o 2.0 ] ]

                    Expect.equal
                        (chartFile (chartOf ChartKind.Line "day" [ "n" ] rows) rows)
                        (Some(bom + "day,n\r\n2026-03-01T09:00:00.000Z,2"))
                        "ISO 8601 UTC"
                }
                test "the rows follow SortBy, and a withheld row's values say withheld" {
                    let rows =
                        [ row [ "k", o "a"; "v", o 1.0; "w", o false ]
                          row [ "k", o "b"; "v", o 3.0; "w", o true ]
                          row [ "k", o "c"; "v", o 2.0; "w", o false ] ]

                    let spec =
                        { chartOf ChartKind.Bar "k" [ "v" ] rows with
                            SortBy =
                                Some
                                    { Field = "v"
                                      Direction = SortDirection.Desc }
                            WithheldField = Some "w" }

                    Expect.equal
                        (chartFile spec rows)
                        (Some(bom + "k,v\r\nc,2\r\na,1\r\nb,withheld"))
                        "descending by the present values, the withheld row after them, its number never written"
                }
                test "a histogram's withheld bin keeps both its bounds and loses its count" {
                    let rows =
                        [ row [ "from", o 0.0; "to", o 10.0; "n", o 4.0; "w", o false ]
                          row [ "from", o 10.0; "to", o 20.0; "n", o 5.0; "w", o true ] ]

                    let spec =
                        { chartOf ChartKind.Histogram "from" [ "n" ] rows with
                            BinEndField = Some "to"
                            WithheldField = Some "w" }

                    Expect.equal
                        (chartFile spec rows)
                        (Some(bom + "from,to,n\r\n0,10,4\r\n10,20,withheld"))
                        "where the bin stands is no secret; what is in it is"
                }
                test "a heatmap exports one record per drawn cell" {
                    let rows =
                        [ row [ "x", o "a"; "y", o "r1"; "v", o 1.0 ]
                          row [ "x", o "a"; "y", o "r1"; "v", o 9.0 ]
                          row [ "x", o "b"; "y", o "r1"; "v", o 2.0 ] ]

                    Expect.equal
                        (chartFile (chartOf ChartKind.Heatmap "x" [ "y"; "v" ] rows) rows)
                        (Some(bom + "x,y,v\r\na,r1,1\r\nb,r1,2"))
                        "the first row of each (x, row) pair, which is the row its cell draws"
                }
                test "a chart with no rows offers no file" {
                    Expect.isNone (chartFile (chartOf ChartKind.Bar "q" [ "rev" ] []) []) "no table, no export"
                } ]

          test "gridRecords — a bound grid's file cuts action columns and formats each cell as shown" {
              let amount: ColumnErased<obj> =
                  { Defaults.columnErased with
                      Label = "Amount"
                      Field = Some "amount"
                      Format = CellFormat.Number(Some 2, None)
                      Kind = CellKindErased.Numeric }

              let action: ColumnErased<obj> =
                  { Defaults.columnErased with
                      Label = "Act"
                      Field = Some "amount"
                      Kind = CellKindErased.Button(TextSource.Literal "Go", None, None, None, None, None) }

              Expect.equal
                  (GridExport.gridRecords "" [ amount; action ] [ row [ "amount", o 1.5 ] ])
                  ([ "Amount" ], [ [ "1.50" ] ])
                  "the action column carries no data, so the file carries no column for it"
          }

          testList
              "the server's no-script link"
              [ test "a declared chart carries its file inline, a pipeline-produced column included" {
                    let table: Fuaran.Core.Table =
                        { Schema =
                            [ Fuaran.Core.Field.create "quarter" Fuaran.Core.ColumnType.StringType
                              Fuaran.Core.Field.create "revenue" Fuaran.Core.ColumnType.FloatType ]
                          Columns =
                            [ Fuaran.Core.Column.ofStrs
                                  "quarter"
                                  (Fuaran.Core.Vector.ofList [ "Q1"; "Q2" ])
                                  Fuaran.Core.AllValid
                              Fuaran.Core.Column.ofFloats
                                  "revenue"
                                  (Fuaran.Core.Vector.ofList [ 10.0; 12.5 ])
                                  Fuaran.Core.AllValid ] }

                    let chart =
                        Fuaran.chart
                            "takings"
                            { Defaults.chart<obj> with
                                Kind = ChartKind.Bar
                                Source =
                                    Binding.Transform(
                                        TransformSource.Data(Fuaran.Core.DataSource.Embedded table),
                                        [ Fuaran.Compute.Transform.Derive(
                                              "variance",
                                              Fuaran.Compute.ColExpr.Col "revenue"
                                          ) ],
                                        None
                                    )
                                XField = "quarter"
                                YFields = [ "variance" ]
                                Exportable = true }

                    let html = serverRender RenderPolicy.defaults chart

                    Expect.isTrue (contains "download=\"takings.csv\"" html) html

                    Expect.equal
                        (linkFile html)
                        (Some(bom + "quarter,variance\r\nQ1,10\r\nQ2,12.5"))
                        "the derived column, as the pipeline produced it"
                }
                test "a declared static grid's link replaces the inert button" {
                    let grid = staticGrid "g" [ "H" ] [ [ "c" ]; [ "=1+1" ] ]

                    let html = serverRender RenderPolicy.defaults grid

                    Expect.isFalse (contains "<button class=\"fuaran-grid-export\"" html) html

                    Expect.isTrue
                        (contains "<a class=\"fuaran-grid-export\" href=\"data:text/csv;charset=utf-8," html)
                        html

                    Expect.equal
                        (linkFile html)
                        (Some(bom + "H\r\nc\r\n\"'=1+1\""))
                        "the formula guard applies inline too"

                    // The exact href the TypeScript twin's suite states: .NET's
                    // escaping, which encodes the five characters
                    // `encodeURIComponent` leaves alone.
                    Expect.isTrue
                        (contains
                            "href=\"data:text/csv;charset=utf-8,%EF%BB%BFH%0D%0Ac%0D%0A%22%27%3D1%2B1%22\" download=\"g.csv\""
                            html)
                        html
                }
                test "a refusing policy draws no control and writes no inline data" {
                    let rows = [ row [ "q", o "Q1"; "rev", o 1.0 ] ]

                    let chart = Fuaran.chart "c" (chartOf ChartKind.Bar "q" [ "rev" ] rows)

                    let grid = staticGrid "g" [ "H" ] [ [ "c" ] ]

                    for node in [ chart; grid ] do
                        let html = serverRender refused node
                        Expect.isFalse (contains "fuaran-grid-export" html) html
                        Expect.isFalse (contains "data:text/csv" html) html
                }
                test "a chart that declares nothing renders as it did" {
                    let rows = [ row [ "q", o "Q1"; "rev", o 1.0 ] ]
                    let declared = chartOf ChartKind.Bar "q" [ "rev" ] rows

                    Expect.equal
                        (serverRender RenderPolicy.defaults (Fuaran.chart "c" { declared with Exportable = false }))
                        (serverRender refused (Fuaran.chart "c" declared))
                        "undeclared is the same bytes as refused, which is the bytes without the member"
                }
                test "over the inline limit the control is omitted" {
                    let big = System.String('x', GridExport.inlineByteLimit + 1)

                    Expect.isNone (GridExport.inlineHref big) "over the limit"
                    Expect.isSome (GridExport.inlineHref "small") "under it"
                }
                test "the byte count is UTF-8's, a surrogate pair four" {
                    Expect.equal (GridExport.utf8Length "a\u00e9\u20ac\U0001F600") 10 "1 + 2 + 3 + 4"
                } ] ]
