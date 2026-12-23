module Fuaran.UI.Tests.ChartTableTests

#nowarn "3261" // `box` and `JsonElement.GetString` are legitimately nullable here.

// ============================================================================
//  Phase 2776 — a chart's data-table alternative: the lowering's table model.
//
//  `Charts.tableModel` yields, beside the drawing, the values a chart's marks
//  were drawn from. It is pinned for every host by the
//  `wire-format-fixtures/chart-lowering/table-model/` subfamily: each case is
//  a BYTE COPY of an existing chart-lowering input (`<name>.input.json`) and a
//  sidecar golden (`<name>.table.json`) holding the table model in canonical
//  JSON, or `null` where the lowering's cost caps refuse the chart. The
//  existing `*.expected.json` goldens are not touched: the hosts that read the
//  top-level family compare those bytes, and they do not read a subdirectory.
//
//  The inputs are DECODED here from the neutral input contract, as a second
//  host will decode them, rather than rebuilt from the lowering suite's own
//  case records: the copy and the golden are then a pair any host can certify
//  against with nothing but the corpus.
//
//  Regenerate with `FUARAN_EMIT_CHART_LOWERING=1` (copies the inputs, writes the
//  goldens), then commit them.
// ============================================================================

open System
open System.IO
open System.Text.Json
open Expecto
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer

/// The cases: the family directory under `chart-lowering/` ("" for the
/// top level) and the input's stem, which is also the case's name.
let private tableCases: (string * string) list =
    [ "", "bar-single"
      "", "bar-multi"
      "", "bar-stacked"
      "", "bar-currency"
      "", "bar-currency-millions"
      "", "bar-summary-hostile-text"
      "", "line-multi"
      "", "line-percent"
      "", "line-decimals"
      "", "line-temporal-daily"
      "", "area-stacked"
      "", "pie-quarters"
      "", "scatter-single"
      "derived-series", "derived-mixed-columns"
      "derived-series", "derived-over-series-cap"
      "heatmap", "heatmap-missing-cells"
      "heatmap", "heatmap-refusal-cell-cap"
      "withheld", "bar-withheld"
      "withheld", "line-missing"
      "withheld", "pie-withheld"
      "withheld", "scatter-withheld"
      "channels", "bar-sort-desc"
      "channels", "bar-interval"
      "channels", "scatter-all-channels"
      "channels", "line-sort-temporal-neutralised" ]

// ── The neutral input contract, decoded ──────────────────────────────────────
//
// Only the members a table reads: what is plotted and how a value reads. The
// members that change the PICTURE but not the values (legend, labels, axis
// titles, annotations, the heatmap's scale, the axis-unit mode) are read past.

let private str (e: JsonElement) (name: string) : string option =
    match e.TryGetProperty name with
    | true, v when v.ValueKind = JsonValueKind.String -> Some(v.GetString())
    | _ -> None

let private kindOf (name: string) : ChartKind =
    match name with
    | "Bar" -> ChartKind.Bar
    | "Line" -> ChartKind.Line
    | "Area" -> ChartKind.Area
    | "Pie" -> ChartKind.Pie
    | "Scatter" -> ChartKind.Scatter
    | "Heatmap" -> ChartKind.Heatmap
    | other -> failwithf "unknown chart kind %s" other

let private decimalsOf (e: JsonElement) : int option =
    match e.TryGetProperty "decimals" with
    | true, d -> Some(d.GetInt32())
    | _ -> None

let private formatOf (e: JsonElement) : Format =
    match str e "$type" with
    | Some "Number" -> Format.Number(decimalsOf e)
    | Some "Percent" -> Format.Percent(decimalsOf e)
    | Some "Currency" -> Format.Currency((str e "isoCode").Value, decimalsOf e)
    | other -> failwithf "valueFormat %A is not read by this harness" other

let private cellOf (v: JsonElement) : obj option =
    match v.ValueKind with
    | JsonValueKind.String -> Some(box (v.GetString()))
    | JsonValueKind.Number -> Some(box (v.GetDouble()))
    | JsonValueKind.True -> Some(box true)
    | JsonValueKind.False -> Some(box false)
    | _ -> None

/// A neutral input → the spec and rows it lowers.
let private decodeInput (json: string) : ChartSpec<obj> * Map<string, obj> list =
    use doc = JsonDocument.Parse json
    let e = doc.RootElement

    let rows =
        [ for r in e.GetProperty("data").EnumerateArray() ->
              r.EnumerateObject()
              |> Seq.choose (fun p -> cellOf p.Value |> Option.map (fun v -> p.Name, v))
              |> Map.ofSeq ]

    let spec =
        { Defaults.chart<obj> with
            Kind = kindOf (str e "kind").Value
            XField = (str e "xField").Value
            YFields = [ for f in e.GetProperty("yFields").EnumerateArray() -> f.GetString() ]
            Stacked = e.GetProperty("stacked").GetBoolean()
            Title =
                match e.TryGetProperty "title" with
                | true, t when t.ValueKind = JsonValueKind.String -> Some(TextSource.Literal(t.GetString()))
                | true, t -> failwithf "a %A title is not read by this harness" t.ValueKind
                | _ -> None
            ValueFormat =
                match e.TryGetProperty "valueFormat" with
                | true, f -> Some(formatOf f)
                | _ -> None
            XScale =
                match str e "xScale" with
                | Some "Temporal" -> Some ChartXScale.Temporal
                | Some _ -> Some ChartXScale.Category
                | None -> None
            WithheldField = str e "withheldField"
            Interval =
                match e.TryGetProperty "interval" with
                | true, iv ->
                    Some
                        { Low = (str iv "low").Value
                          High = (str iv "high").Value }
                | _ -> None
            SizeField = str e "sizeField"
            PathField = str e "pathField"
            SortBy =
                match e.TryGetProperty "sortBy" with
                | true, s ->
                    Some
                        { Field = (str s "field").Value
                          Direction =
                            match str s "direction" with
                            | Some "desc" -> SortDirection.Desc
                            | _ -> SortDirection.Asc }
                | _ -> None
            Source = Binding.Static None }

    spec, rows

// ── The table model, encoded ─────────────────────────────────────────────────

/// A table model in canonical JSON (`caption` as a `TextSource`'s canonical
/// wire form, the bare string for a `Literal`), or `null` for no table.
let tableJson (table: Accessibility.ChartTable option) : string =
    match table with
    | None -> "null"
    | Some t ->
        Fuaran.Core.Canonical.write
            Fuaran.Core.Rendering.CrossHost
            (Fuaran.Core.JObj
                [ "caption", Generated.encodeTextSourceJson t.Caption
                  "columns", Fuaran.Core.JArr(t.Columns |> List.map Fuaran.Core.JStr)
                  "rowCount", Fuaran.Core.JInt t.RowCount
                  "rows", Fuaran.Core.JArr(t.Rows |> List.map (List.map Fuaran.Core.JStr >> Fuaran.Core.JArr)) ])

let private tableOfInput (json: string) : string =
    let spec, rows = decodeInput json
    tableJson (Charts.tableModel spec rows)

// ── Readers of a drawing, for "the values equal the values plotted" ──────────

/// Every tip in a drawing ("Series · Category · value …" on a per-datum mark).
let rec private tipsOf (shape: Shape) : string list =
    let style: DrawStyle =
        match shape with
        | Shape.Group(_, s)
        | Shape.Rectangle(_, _, _, _, _, s)
        | Shape.Line(_, _, _, _, s)
        | Shape.Polyline(_, s)
        | Shape.Polygon(_, s)
        | Shape.Curve(_, s)
        | Shape.Circle(_, _, _, s)
        | Shape.Ellipse(_, _, _, _, s)
        | Shape.Label(_, _, _, s) -> s

    let here =
        match style.Tip with
        | Some(TextSource.Literal t) -> [ t ]
        | _ -> []

    match shape with
    | Shape.Group(children, _) -> here @ List.collect tipsOf children
    | _ -> here

let private tryFindFixtures () : string option = Fuaran.Tests.CorpusRoot.tryFind ()

[<Tests>]
let chartTableTests =
    let fixtureTests =
        match tryFindFixtures () with
        | None ->
            [ test "table-model fixtures absent — skipped (standalone checkout)" {
                  Expect.isTrue true "wire-format-fixtures/ not found"
              } ]
        | Some fixturesRoot ->
            let lowering = Path.Combine(fixturesRoot, "chart-lowering")
            let dir = Path.Combine(lowering, "table-model")

            let sourceOf (family: string, name: string) =
                Path.Combine(lowering, family, name + ".input.json")

            if Environment.GetEnvironmentVariable "FUARAN_EMIT_CHART_LOWERING" = "1" then
                Directory.CreateDirectory dir |> ignore

                for case in tableCases do
                    let name = snd case
                    File.Copy(sourceOf case, Path.Combine(dir, name + ".input.json"), true)

                    File.WriteAllText(
                        Path.Combine(dir, name + ".table.json"),
                        tableOfInput (File.ReadAllText(sourceOf case))
                    )

            [ test "every table-model input is a byte copy of the chart-lowering input it names" {
                  for case in tableCases do
                      let name = snd case

                      Expect.equal
                          (File.ReadAllBytes(Path.Combine(dir, name + ".input.json")))
                          (File.ReadAllBytes(sourceOf case))
                          (name
                           + ": the copy drifted from its source (regenerate with FUARAN_EMIT_CHART_LOWERING=1)")
              }

              test "every table-model case yields its committed golden, byte for byte" {
                  for _, name in tableCases do
                      let golden = Path.Combine(dir, name + ".table.json")
                      Expect.isTrue (File.Exists golden) (name + ": golden missing")

                      Expect.equal
                          (tableOfInput (File.ReadAllText(Path.Combine(dir, name + ".input.json"))))
                          (File.ReadAllText golden)
                          (name + ": the table model drifted from its golden")
              }

              test "the subfamily is exactly the declared cases, and holds nothing else" {
                  let expected =
                      [ for _, name in tableCases do
                            yield name + ".input.json"
                            yield name + ".table.json" ]
                      |> Set.ofList

                  let actual = Directory.GetFiles dir |> Array.map Path.GetFileName |> Set.ofArray

                  Expect.equal actual expected "table-model/ holds the declared pairs"
              }

              test "a chart too large to read offers no table, and every other case one row per plotted row" {
                  for case in tableCases do
                      let spec, rows = decodeInput (File.ReadAllText(sourceOf case))

                      match Charts.tryLower spec rows, Charts.tableModel spec rows with
                      | Error _, None -> ()
                      // A grid of too many cells is not drawn, and its rows read as well as ever.
                      | Error _, Some table when spec.Kind = ChartKind.Heatmap ->
                          Expect.equal table.RowCount rows.Length (snd case)
                      | Ok _, Some table when spec.Kind <> ChartKind.Heatmap ->
                          Expect.equal table.RowCount rows.Length (snd case + ": one row per row")
                          Expect.equal table.Rows.Length rows.Length (snd case + ": every row shown")
                      | Ok _, Some _ -> ()
                      | drawn, table -> failtestf "%s: drawing %A but table %A" (snd case) drawn table
              }

              test "every per-datum mark's readout is the table's cell for that row and series" {
                  for case in tableCases do
                      let spec, rows = decodeInput (File.ReadAllText(sourceOf case))

                      match Charts.tryLower spec rows, Charts.tableModel spec rows with
                      | Ok drawing, Some table when spec.Kind <> ChartKind.Heatmap ->
                          let cells =
                              [ for row in table.Rows do
                                    for j in 1 .. table.Columns.Length - 1 -> table.Columns[j], row[0], row[j] ]

                          for tip in drawing.Shapes |> List.collect tipsOf do
                              match tip.Split " · " |> List.ofArray with
                              // An interval's readout is its two ends ("low – high"),
                              // which are two cells, and a withheld mark reads no value.
                              | series :: category :: value :: _ when value <> "withheld" && not (value.Contains " – ") ->
                                  Expect.contains
                                      cells
                                      (series, category, value)
                                      (sprintf "%s: the mark %s reads a value the table does not hold" (snd case) tip)
                              | _ -> ()
                      | _ -> ()
              } ]

    testList
        "Chart lowering — the data-table alternative (Phase 2776)"
        (fixtureTests
         @ [ test "the caption is the title, carried unresolved, or minted from the kind" {
                 let spec =
                     { Defaults.chart<obj> with
                         Kind = ChartKind.Area
                         Stacked = true
                         XField = "x"
                         YFields = [ "a"; "b" ] }

                 let rows = [ Map.ofList [ "x", box "p"; "a", box 1.0; "b", box 2.0 ] ]
                 let bound = TextSource.Bound(Binding.State("title", None))

                 match Charts.tableModel spec rows |> Option.map _.Caption with
                 | Some(TextSource.Literal minted) ->
                     Expect.equal minted "Stacked area chart data" "minted from the kind"
                 | other -> failtestf "the minted caption is %A" other

                 match Charts.tableModel { spec with Title = Some bound } rows |> Option.map _.Caption with
                 | Some(TextSource.Bound(Binding.State("title", None))) -> ()
                 | other -> failtestf "a bound title crosses unresolved, not as %A" other
             }

             test "a missing value is an empty cell and a withheld one says so, never a zero" {
                 let spec =
                     { Defaults.chart<obj> with
                         Kind = ChartKind.Bar
                         XField = "x"
                         YFields = [ "v" ]
                         WithheldField = Some "w" }

                 let rows =
                     [ Map.ofList [ "x", box "a"; "v", box 1.5; "w", box false ]
                       Map.ofList [ "x", box "b"; "w", box false ]
                       Map.ofList [ "x", box "c"; "v", box 9.0; "w", box true ] ]

                 Expect.equal
                     (Charts.tableModel spec rows |> Option.map _.Rows)
                     (Some [ [ "a"; "1.5" ]; [ "b"; "" ]; [ "c"; "withheld" ] ])
                     "the three cells"
             }

             test "a chart with no rows, or over the caps, offers no table" {
                 let spec =
                     { Defaults.chart<obj> with
                         Kind = ChartKind.Line
                         XField = "x"
                         YFields = [ "v" ] }

                 Expect.isNone (Charts.tableModel spec []) "no rows"

                 let many =
                     [ for i in 0..10 -> Map.ofList [ "x", box (string i); "v", box (float i) ] ]

                 let limits =
                     { Charts.ChartLimits.defaults with
                         MaxPointsPerSeries = 10 }

                 Expect.isNone (Charts.tableModelWith limits spec many) "over the point cap"
                 Expect.isSome (Charts.tableModelWith limits spec (List.truncate 10 many)) "at the point cap"
             }

             test "past the row limit the table holds the limit and counts every row" {
                 let spec =
                     { Defaults.chart<obj> with
                         Kind = ChartKind.Line
                         XField = "x"
                         YFields = [ "v" ] }

                 let rows =
                     [ for i in 1 .. Charts.tableRowLimit * 2 -> Map.ofList [ "x", box (string i); "v", box (float i) ] ]

                 let table = (Charts.tableModel spec rows).Value
                 Expect.equal table.Rows.Length Charts.tableRowLimit "the limit"
                 Expect.equal table.RowCount (Charts.tableRowLimit * 2) "the count"
                 Expect.equal (List.head table.Rows) [ "1"; "1" ] "the first rows, in order"
             } ])

// ── Phase 3059 — one reading per chart, and the columnar read ────────────────
//
// A renderer draws a chart in each layout, offers its table and, when it is
// exportable, its file, all from ONE reading of the rows (`Charts.stage`). Rows
// read off a table are read off its columns. Neither may move a byte: the corpus
// below is every chart-lowering input this harness decodes, each drawn as the
// separate passes draw it, as one reading draws it, and as one reading of the
// same rows held as a table draws it.

/// `rows` as a table, each column typed by the cells it holds; `None` when a
/// column mixes types, which no table holds.
let private tableOfDecoded (rows: Map<string, obj> list) : Fuaran.Core.Table option =
    let names =
        rows |> List.collect (Map.toList >> List.map fst) |> List.distinct |> List.sort

    let column (name: string) =
        let cells = rows |> List.map (Map.tryFind name)

        let ty =
            cells
            |> List.choose id
            |> List.map (fun (v: obj) ->
                match v with
                | :? float -> Some Fuaran.Core.FloatType
                | :? string -> Some Fuaran.Core.StringType
                | :? bool -> Some Fuaran.Core.BoolType
                | _ -> None)
            |> List.distinct

        match ty with
        | [] -> Some(Fuaran.Core.FloatType, cells |> List.map (fun _ -> Fuaran.Core.Cell.Null))
        | [ Some ty ] ->
            let cell (v: obj option) =
                match v with
                | Some(:? float as f) -> Fuaran.Core.Float f
                | Some(:? string as t) -> Fuaran.Core.Str t
                | Some(:? bool as b) -> Fuaran.Core.Cell.Bool b
                | _ -> Fuaran.Core.Cell.Null

            Some(ty, cells |> List.map cell)
        | _ -> None

    let columns = names |> List.map (fun n -> n, column n)

    if columns |> List.exists (snd >> Option.isNone) then
        None
    else
        Some
            { Schema = [ for n, c in columns -> Fuaran.Core.Field.create n (fst c.Value) ]
              Columns =
                [ for n, c in columns ->
                      Fuaran.Core.Column.ofCells n (fst c.Value) (snd c.Value)
                      |> Result.defaultWith (fun e -> failwithf "column %s must build: %A" n e) ] }

let private literalText (t: TextSource) : string =
    match t with
    | TextSource.Literal s -> s
    | other -> sprintf "%A" other

/// Everything a renderer reads off one chart: both layouts, the table and the
/// export's records.
let private readout (spec: ChartSpec<obj>) (staged: Charts.StagedChart<obj>) : string list =
    [ for layout in [ Charts.ChartLayout.Wide; Charts.ChartLayout.Compact ] ->
          Charts.renderStagedSvgAt layout Charts.ChartProvenance.Off BindingResolver.empty literalText staged
      yield tableJson staged.Table
      yield sprintf "%A" (GridExport.chartRecords spec staged.Table staged.DrawnRows) ]

/// What the separate passes read off the same chart, before the phase.
let private separately (spec: ChartSpec<obj>) (rows: Row seq) : string list =
    [ for layout in [ Charts.ChartLayout.Wide; Charts.ChartLayout.Compact ] ->
          Charts.renderSvgWithAt layout Charts.ChartProvenance.Off BindingResolver.empty literalText spec rows
      yield tableJson (Charts.tableModel spec rows)
      yield
          sprintf
              "%A"
              (match Charts.tableModel spec rows with
               | Some table -> GridExport.chartRecords spec (Some table) (Charts.sortedRows spec (List.ofSeq rows))
               | None -> GridExport.chartRecords spec None []) ]

/// A row source that counts how often it is read.
let private counted (rows: Row list) : Row seq * int ref =
    let reads = ref 0

    { new System.Collections.Generic.IEnumerable<Row> with
        member _.GetEnumerator() : System.Collections.Generic.IEnumerator<Row> =
            reads.Value <- reads.Value + 1
            (Seq.ofList rows).GetEnumerator()
      interface System.Collections.IEnumerable with
          member _.GetEnumerator() : System.Collections.IEnumerator =
              reads.Value <- reads.Value + 1
              (Seq.ofList rows :> System.Collections.IEnumerable).GetEnumerator() },
    reads

[<Tests>]
let oneReadingTests =
    let corpus =
        match tryFindFixtures () with
        | None -> []
        | Some fixturesRoot ->
            let lowering = Path.Combine(fixturesRoot, "chart-lowering")

            [ for path in Directory.GetFiles(lowering, "*.input.json", SearchOption.AllDirectories) do
                  if Path.GetFileName(Path.GetDirectoryName path) <> "table-model" then
                      match
                          (try
                              Some(decodeInput (File.ReadAllText path))
                           with _ ->
                               None)
                      with
                      | Some(spec, rows) -> yield Path.GetRelativePath(lowering, path), spec, rows
                      | None -> () ]

    // Phase 2107 — the drawings read the one process-wide chart style, which
    // other suites install; the group runs them apart.
    testSequencedGroup "process-wide chart style"
    <| testList
        "Chart lowering — one reading per chart, and the columnar read (Phase 3059)"
        [ test "the corpus is read" {
              if tryFindFixtures () = None then
                  skiptest "wire-format-fixtures/ not found"

              Expect.isGreaterThanOrEqual corpus.Length tableCases.Length "every table-model case and more"
          }

          test "one reading draws, tabulates and exports every corpus chart as the separate passes do" {
              for name, spec, rows in corpus do
                  Expect.equal (readout spec (Charts.stage spec rows)) (separately spec rows) name
          }

          test "rows read off a table give every corpus chart's bytes, as its rows do" {
              let mutable read = 0

              for name, spec, rows in corpus do
                  match tableOfDecoded rows with
                  | None -> ()
                  | Some table ->
                      read <- read + 1
                      let columnar = BindingResolver.TableRows.OfTable table
                      // The same carrier and stated columns, with no table to read.
                      let listed = BindingResolver.TableRows(table.Schema, columnar.Rows)
                      Expect.isNone (BindingResolver.tableOfRows listed) "the listed carrier holds no table"

                      Expect.equal (readout spec (Charts.stage spec columnar)) (separately spec listed) name

                      for derived in [ { spec with YFields = [] } ] do
                          Expect.equal
                              (readout derived (Charts.stage derived columnar))
                              (separately derived listed)
                              (name + ", its series derived")

              Expect.isGreaterThan read 0 "some corpus chart is read as a table"
          }

          test "a table's integer, 64-bit, decimal and empty cells derive and draw as their rows do" {
              let ofCells name ty cells =
                  Fuaran.Core.Column.ofCells name ty cells
                  |> Result.defaultWith (fun e -> failwithf "column %s must build: %A" name e)

              let table: Fuaran.Core.Table =
                  { Schema =
                      [ Fuaran.Core.Field.create "month" Fuaran.Core.StringType
                        Fuaran.Core.Field.create "orders" Fuaran.Core.IntType
                        Fuaran.Core.Field.create "volume" Fuaran.Core.Int64Type
                        Fuaran.Core.Field.create "margin" Fuaran.Core.DecimalType
                        Fuaran.Core.Field.create "empty" Fuaran.Core.FloatType
                        Fuaran.Core.Field.create "flagged" Fuaran.Core.BoolType
                        Fuaran.Core.Field.create "gaps" Fuaran.Core.FloatType ]
                    Columns =
                      [ ofCells
                            "month"
                            Fuaran.Core.StringType
                            [ Fuaran.Core.Str "Jan"; Fuaran.Core.Str "Feb"; Fuaran.Core.Str "Mar" ]
                        ofCells
                            "orders"
                            Fuaran.Core.IntType
                            [ Fuaran.Core.Int 12; Fuaran.Core.Cell.Null; Fuaran.Core.Int 9 ]
                        ofCells
                            "volume"
                            Fuaran.Core.Int64Type
                            [ Fuaran.Core.Cell.Int64 4000000000L
                              Fuaran.Core.Cell.Int64 4100000000L
                              Fuaran.Core.Cell.Null ]
                        ofCells
                            "margin"
                            Fuaran.Core.DecimalType
                            [ Fuaran.Core.Cell.Decimal "0.25"
                              Fuaran.Core.Cell.Decimal "0.5"
                              Fuaran.Core.Cell.Decimal "0.125" ]
                        ofCells
                            "empty"
                            Fuaran.Core.FloatType
                            [ Fuaran.Core.Cell.Null; Fuaran.Core.Cell.Null; Fuaran.Core.Cell.Null ]
                        ofCells
                            "flagged"
                            Fuaran.Core.BoolType
                            [ Fuaran.Core.Cell.Bool false
                              Fuaran.Core.Cell.Bool true
                              Fuaran.Core.Cell.Bool false ]
                        ofCells
                            "gaps"
                            Fuaran.Core.FloatType
                            [ Fuaran.Core.Cell.Null; Fuaran.Core.Float 2.5; Fuaran.Core.Cell.Null ] ] }

              let columnar = BindingResolver.TableRows.OfTable table
              let listed = BindingResolver.TableRows(table.Schema, columnar.Rows)

              Expect.equal
                  (BindingResolver.numericColumnsOf "month" table)
                  [ "orders"; "volume"; "margin"; "gaps" ]
                  "the numeric columns with a value, in the table's order"

              for kind in [ ChartKind.Bar; ChartKind.Line; ChartKind.Area ] do
                  let spec =
                      { Defaults.chart<obj> with
                          Kind = kind
                          XField = "month"
                          YFields = []
                          WithheldField = Some "flagged" }

                  Expect.equal (readout spec (Charts.stage spec columnar)) (separately spec listed) (sprintf "%A" kind)

                  let named =
                      { spec with
                          YFields = [ "margin"; "volume" ] }

                  Expect.equal
                      (readout named (Charts.stage named columnar))
                      (separately named listed)
                      (sprintf "%A, named series" kind)

              // The caps refuse as they refuse the rows: the points first, then the series.
              let limits =
                  { Charts.ChartLimits.defaults with
                      MaxPointsPerSeries = 2
                      MaxSeries = 1 }

              let spec =
                  { Defaults.chart<obj> with
                      Kind = ChartKind.Bar
                      XField = "month"
                      YFields = [] }

              let refusal (rows: Row seq) =
                  match Charts.tryLowerWithStyle limits Charts.ChartStyle.defaults spec rows with
                  | Error r -> sprintf "%A" r
                  | Ok _ -> "drawn"

              Expect.equal (refusal columnar) (refusal listed) "over both caps"

              let wide = { limits with MaxPointsPerSeries = 3 }

              Expect.equal
                  (sprintf
                      "%A"
                      (Charts.tryLowerWithStyle wide Charts.ChartStyle.defaults spec columnar
                       |> Result.isOk))
                  (sprintf
                      "%A"
                      (Charts.tryLowerWithStyle wide Charts.ChartStyle.defaults spec listed
                       |> Result.isOk))
                  "over the series cap alone"
          }

          test "a reading lowers each style once, and reads nothing until it is asked" {
              let spec =
                  { Defaults.chart<obj> with
                      Kind = ChartKind.Bar
                      XField = "x"
                      YFields = [ "v" ] }

              let rows, reads =
                  counted [ for i in 1..5 -> Map.ofList [ "x", box (string i); "v", box (float i) ] ]

              let staged = Charts.stage spec rows
              Expect.equal reads.Value 0 "nothing is read when the chart is staged"
              let style = Charts.ChartStyle.defaults
              let compact = Charts.ChartStyle.forLayout Charts.ChartLayout.Compact style

              for _ in 1..3 do
                  staged.Lower style |> ignore
                  staged.Lower compact |> ignore
                  staged.Table |> ignore
                  staged.DrawnRows |> ignore

              Expect.equal reads.Value 1 "the rows are read once"
              Expect.equal staged.Lowerings 2 "each style is lowered once"
          }

          test "benchmark: one reading against the separate passes, and the columnar read against listed rows" {
              // What a render pays per chart under `ChartTablePolicy.Offer` with both layouts drawn:
              // before, two lowerings and the table, each reading the rows (`separately`); now one
              // reading (`readout`). Printed, never asserted: the bytes are what is asserted.
              let median (work: unit -> unit) =
                  for _ in 1..5 do
                      work ()

                  let times =
                      [| for _ in 1..31 ->
                             let clock = Diagnostics.Stopwatch.StartNew()
                             work ()
                             clock.Elapsed.TotalMilliseconds |]

                  Array.sortInPlace times
                  times[15]

              let column name ty cells =
                  Fuaran.Core.Column.ofCells name ty cells
                  |> Result.defaultWith (fun e -> failwithf "column %s must build: %A" name e)

              // A wide table: 2,000 rows, an x column, 12 numeric and 11 text columns.
              let rowsN = 2000
              let numeric = [ for j in 1..12 -> sprintf "m%02d" j ]
              let text = [ for j in 1..11 -> sprintf "t%02d" j ]

              let wide: Fuaran.Core.Table =
                  { Schema =
                      [ yield Fuaran.Core.Field.create "x" Fuaran.Core.StringType
                        for n in numeric -> Fuaran.Core.Field.create n Fuaran.Core.FloatType
                        for n in text -> Fuaran.Core.Field.create n Fuaran.Core.StringType ]
                    Columns =
                      [ yield
                            column
                                "x"
                                Fuaran.Core.StringType
                                [ for i in 1..rowsN -> Fuaran.Core.Str(sprintf "r%04d" i) ]
                        for j, n in List.indexed numeric ->
                            column
                                n
                                Fuaran.Core.FloatType
                                [ for i in 1..rowsN -> Fuaran.Core.Float(float ((i * (j + 3)) % 97)) ]
                        for n in text ->
                            column
                                n
                                Fuaran.Core.StringType
                                [ for i in 1..rowsN -> Fuaran.Core.Str(sprintf "%s-%d" n i) ] ] }

              let small =
                  [ for i in 1..12 -> Map.ofList [ "x", box (sprintf "p%d" i); "y", box (float ((i * 7) % 13)) ] ]

              let line fields =
                  { Defaults.chart<obj> with
                      Kind = ChartKind.Line
                      XField = "x"
                      YFields = fields }

              let report (name: string) (spec: ChartSpec<obj>) (before: unit -> Row seq) (after: unit -> Row seq) =
                  Expect.equal (readout spec (Charts.stage spec (after ()))) (separately spec (before ())) name
                  let separate = median (fun () -> separately spec (before ()) |> ignore)

                  let staged =
                      median (fun () -> readout spec (Charts.stage spec (after ())) |> ignore)

                  let reads = median (fun () -> (Charts.stage spec (after ())).DrawnRows |> ignore)

                  printfn
                      "chart-reading benchmark (%s): separate passes %.3f ms, one reading %.3f ms (%.2fx); the reading alone %.3f ms"
                      name
                      separate
                      staged
                      (separate / staged)
                      reads

              report "12 rows, one series" (line [ "y" ]) (fun () -> small) (fun () -> small)

              let listed () =
                  BindingResolver.TableRows(wide.Schema, BindingResolver.TableRows.OfTable(wide).Rows) :> Row seq

              let columnar () =
                  BindingResolver.TableRows.OfTable wide :> Row seq

              report "2,000 x 24 table, two series" (line [ "m01"; "m02" ]) listed columnar
              report "2,000 x 24 table, derived series" (line []) listed columnar
          }

          test "the server draws an exportable chart's two layouts, table and file from one reading" {
              let rows, reads =
                  counted [ for i in 1..6 -> Map.ofList [ "x", box (sprintf "q%d" i); "v", box (float i * 3.0) ] ]

              let spec =
                  { Defaults.chart<obj> with
                      Kind = ChartKind.Bar
                      XField = "x"
                      YFields = [ "v" ]
                      Exportable = true
                      Source = Binding.Static(Some rows) }

              let node: Node<obj> = Fuaran.chart "one-reading" spec

              let html =
                  Fuaran.UI.Renderer.Server.Render.renderWithPolicy
                      RenderPolicy.defaults
                      Fuaran.UI.Renderer.Server.Registry.empty
                      BindingResolver.empty
                      node

              Expect.stringContains html "fuaran-chart-table-host" "the table is offered"
              Expect.stringContains html "download=" "the file is offered"
              Expect.equal reads.Value 1 "the rows are read once for the chart, its table and its file"

              // The probe can fail: the separate passes read the same source once each.
              reads.Value <- 0
              separately spec rows |> ignore
              Expect.isGreaterThan reads.Value 1 "the separate passes read it again for each"
          } ]
